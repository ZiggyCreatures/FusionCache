using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Xunit;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane;
using ZiggyCreatures.Caching.Fusion.Backplane.Memory;
using ZiggyCreatures.Caching.Fusion.Internals.Memory;
using ZiggyCreatures.Caching.Fusion.Serialization.SystemTextJson;

namespace FusionCacheTests;

public class BackplaneTagRaceTests
{
	[Theory]
	[InlineData(false, "")]
	[InlineData(true, "")]
	[InlineData(false, "prefix:")]
	[InlineData(true, "prefix:")]
	public async Task TagCheckDoesNotOverwriteBackplaneInvalidation(bool asyncRead, string prefix)
	{
		var connectionId = Guid.NewGuid().ToString("N");
		using var memory = new HookedMemoryCache();
		using var sender = new FusionCache(new FusionCacheOptions { WaitForInitialBackplaneSubscribe = true, CacheKeyPrefix = prefix });
		using var receiver = new FusionCache(new FusionCacheOptions { WaitForInitialBackplaneSubscribe = true, CacheKeyPrefix = prefix }, memory);
		sender.SetupBackplane(new MemoryBackplane(new MemoryBackplaneOptions { ConnectionId = connectionId }));
		receiver.SetupBackplane(new MemoryBackplane(new MemoryBackplaneOptions { ConnectionId = connectionId }));
		await receiver.SetAsync("key", 42, new FusionCacheEntryOptions { SkipBackplaneNotifications = true }, tags: ["tag"], token: TestContext.Current.CancellationToken);

		Task? invalidation = null;
		var misses = 0;
		memory.OnMiss = key =>
		{
			if (Equals(key, prefix + "__fc:t:tag") && ++misses == 2)
				invalidation = sender.RemoveByTagAsync("tag", new FusionCacheEntryOptions { AllowBackgroundBackplaneOperations = false }, TestContext.Current.CancellationToken).AsTask();
		};
		if (asyncRead)
			await receiver.TryGetAsync<int>("key", token: TestContext.Current.CancellationToken);
		else
			receiver.TryGet<int>("key", token: TestContext.Current.CancellationToken);
		memory.OnMiss = null;

		Assert.NotNull(invalidation);
		await invalidation.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
		Assert.False((await receiver.TryGetAsync<int>("key", token: TestContext.Current.CancellationToken)).HasValue);
	}

	[Theory]
	[InlineData(false, false, false)]
	[InlineData(false, true, false)]
	[InlineData(true, false, false)]
	[InlineData(true, true, false)]
	[InlineData(false, false, true)]
	[InlineData(false, true, true)]
	[InlineData(true, false, true)]
	[InlineData(true, true, true)]
	public async Task ConcurrentNodesDoNotDeadlockOrRestoreOlderMarkers(bool firstSync, bool secondSync, bool useDistributedCache)
	{
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		deadline.CancelAfter(TimeSpan.FromSeconds(15));
		var connectionId = Guid.NewGuid().ToString("N");
		const string markerKey = "prefix:__fc:t:tag";
		using var memory1 = new MemoryCache(new MemoryCacheOptions());
		using var memory2 = new MemoryCache(new MemoryCacheOptions());
		using var cache1 = new FusionCache(new FusionCacheOptions { WaitForInitialBackplaneSubscribe = true, CacheKeyPrefix = "prefix:" }, memory1);
		using var cache2 = new FusionCache(new FusionCacheOptions { WaitForInitialBackplaneSubscribe = true, CacheKeyPrefix = "prefix:" }, memory2);
		var gate = new PublicationGate(deadline.Token);
		cache1.SetupBackplane(new GatedBackplane(connectionId, gate));
		cache2.SetupBackplane(new GatedBackplane(connectionId, gate));
		if (useDistributedCache)
		{
			var distributed = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
			cache1.SetupDistributedCache(distributed, new FusionCacheSystemTextJsonSerializer());
			cache2.SetupDistributedCache(distributed, new FusionCacheSystemTextJsonSerializer());
		}
		var options = new FusionCacheEntryOptions { AllowBackgroundBackplaneOperations = false, AllowBackgroundDistributedCacheOperations = false };
		var setupOptions = options.Duplicate();
		setupOptions.SkipBackplaneNotifications = true;
		await cache1.SetAsync("key", 42, setupOptions, tags: ["tag"], token: deadline.Token);
		await cache2.SetAsync("key", 42, setupOptions, tags: ["tag"], token: deadline.Token);

		Task Invalidate(FusionCache cache, bool sync) => Task.Run(async () =>
		{
			if (sync)
				cache.RemoveByTag("tag", options, deadline.Token);
			else
				await cache.RemoveByTagAsync("tag", options, deadline.Token);
		}, deadline.Token);

		var first = Invalidate(cache1, firstSync);
		await gate.FirstStarted.Task.WaitAsync(deadline.Token);
		await Task.Delay(10, deadline.Token);
		var second = Invalidate(cache2, secondSync);
		await Task.WhenAll(first, second).WaitAsync(deadline.Token);

		Assert.True(memory1.Get<IFusionCacheMemoryEntry>(markerKey)!.GetValue<long>() >= gate.SecondTimestamp);
		Assert.True(memory2.Get<IFusionCacheMemoryEntry>(markerKey)!.GetValue<long>() > gate.FirstTimestamp);
		Assert.False((await cache1.TryGetAsync<int>("key", token: deadline.Token)).HasValue);
		Assert.False((await cache2.TryGetAsync<int>("key", token: deadline.Token)).HasValue);
	}

	private sealed class PublicationGate(CancellationToken token)
	{
		private int _count;
		private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public long FirstTimestamp { get; private set; }
		public long SecondTimestamp { get; private set; }

		public async Task<int> Enter(BackplaneMessage message)
		{
			var order = Interlocked.Increment(ref _count);
			if (order == 1)
			{
				FirstTimestamp = message.Timestamp;
				FirstStarted.TrySetResult();
				await _release.Task.WaitAsync(token);
			}
			else
			{
				SecondTimestamp = message.Timestamp;
			}
			return order;
		}

		public void Exit(int order)
		{
			if (order == 2)
				_release.TrySetResult();
		}
	}

	private sealed class GatedBackplane(string connectionId, PublicationGate gate) : IFusionCacheBackplane
	{
		private readonly MemoryBackplane _inner = new(new MemoryBackplaneOptions { ConnectionId = connectionId });
		public void Subscribe(BackplaneSubscriptionOptions options) => _inner.Subscribe(options);
		public ValueTask SubscribeAsync(BackplaneSubscriptionOptions options) => _inner.SubscribeAsync(options);
		public void Unsubscribe() => _inner.Unsubscribe();
		public ValueTask UnsubscribeAsync() => _inner.UnsubscribeAsync();

		public void Publish(BackplaneMessage message, FusionCacheEntryOptions options, CancellationToken token = default)
		{
			var order = gate.Enter(message).GetAwaiter().GetResult();
			try
			{
				_inner.Publish(message, options, token);
			}
			finally
			{
				gate.Exit(order);
			}
		}

		public async ValueTask PublishAsync(BackplaneMessage message, FusionCacheEntryOptions options, CancellationToken token = default)
		{
			var order = await gate.Enter(message);
			try
			{
				await _inner.PublishAsync(message, options, token);
			}
			finally
			{
				gate.Exit(order);
			}
		}
	}

	private sealed class HookedMemoryCache : IMemoryCache
	{
		private readonly MemoryCache _inner = new(Options.Create(new MemoryCacheOptions()));
		public Action<object>? OnMiss { get; set; }

		public bool TryGetValue(object key, out object? value)
		{
			if (_inner.TryGetValue(key, out value))
				return true;
			OnMiss?.Invoke(key);
			return false;
		}

		public ICacheEntry CreateEntry(object key) => _inner.CreateEntry(key);
		public void Remove(object key) => _inner.Remove(key);
		public void Dispose() => _inner.Dispose();
	}
}
