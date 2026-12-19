using FusionCacheTests.Stuff;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Xunit;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane.Memory;
using ZiggyCreatures.Caching.Fusion.Internals;
using ZiggyCreatures.Caching.Fusion.Serialization.SystemTextJson;

namespace FusionCacheTests;

public partial class GeneralTests
	: AbstractTests
{
	public class MyEntryOptionsProvider
		: FusionCacheEntryOptionsProvider
	{
		public override FusionCacheEntryOptions? GetEntryOptions(FusionCacheEntryOptionsProviderContext ctx, string key, out bool canMutate)
		{
			if (key.Contains("foo"))
			{
				canMutate = true;
				return ctx.DuplicateDefaultEntryOptions()
					.SetFailSafe(false)
					.SetDuration(TimeSpan.FromMinutes(456))
					.SetPriority(CacheItemPriority.Low);
			}

			if (key.Contains("bar"))
			{
				canMutate = true;
				return new FusionCacheEntryOptions()
					.SetFailSafe(false)
					.SetDuration(TimeSpan.FromMinutes(789))
					.SetPriority(CacheItemPriority.High);
			}

			canMutate = true;
			return null;
		}
	}

	public GeneralTests(ITestOutputHelper output)
		: base(output, null)
	{
	}

	private static FusionCacheEntryOptions CreateEntryOptionsSample()
	{
		return new FusionCacheEntryOptions()
		{
			IsSafeForAdaptiveCaching = true,

			Duration = TimeSpan.FromSeconds(1),
			LockTimeout = TimeSpan.FromSeconds(2),
			Size = 123,
			Priority = CacheItemPriority.High,
			JitterMaxDuration = TimeSpan.FromSeconds(3),

			EagerRefreshThreshold = 0.456f,

			EnableAutoClone = !FusionCacheGlobalDefaults.EntryOptionsEnableAutoClone,

			AllowStaleOnReadOnly = true,

			IsFailSafeEnabled = !FusionCacheGlobalDefaults.EntryOptionsIsFailSafeEnabled,
			FailSafeMaxDuration = TimeSpan.FromSeconds(4),
			FailSafeThrottleDuration = TimeSpan.FromSeconds(5),

			FactorySoftTimeout = TimeSpan.FromSeconds(6),
			FactoryHardTimeout = TimeSpan.FromSeconds(7),
			AllowTimedOutFactoryBackgroundCompletion = !FusionCacheGlobalDefaults.EntryOptionsAllowTimedOutFactoryBackgroundCompletion,

			DistributedCacheDuration = TimeSpan.FromSeconds(8),
			DistributedCacheFailSafeMaxDuration = TimeSpan.FromSeconds(9),
			DistributedCacheSoftTimeout = TimeSpan.FromSeconds(10),
			DistributedCacheHardTimeout = TimeSpan.FromSeconds(11),

			ReThrowDistributedCacheExceptions = !FusionCacheGlobalDefaults.EntryOptionsReThrowDistributedCacheExceptions,
			ReThrowSerializationExceptions = !FusionCacheGlobalDefaults.EntryOptionsReThrowSerializationExceptions,
			ReThrowBackplaneExceptions = !FusionCacheGlobalDefaults.EntryOptionsReThrowBackplaneExceptions,
			ReThrowDistributedLockerExceptions = !FusionCacheGlobalDefaults.EntryOptionsReThrowDistributedLockerExceptions,

			AllowBackgroundDistributedCacheOperations = !FusionCacheGlobalDefaults.EntryOptionsAllowBackgroundDistributedCacheOperations,
			AllowBackgroundBackplaneOperations = !FusionCacheGlobalDefaults.EntryOptionsAllowBackgroundBackplaneOperations,

			SkipBackplaneNotifications = !FusionCacheGlobalDefaults.EntryOptionsSkipBackplaneNotifications,

			SkipDistributedCacheRead = !FusionCacheGlobalDefaults.EntryOptionsSkipDistributedCacheRead,
			SkipDistributedCacheWrite = !FusionCacheGlobalDefaults.EntryOptionsSkipDistributedCacheWrite,
			SkipDistributedCacheReadWhenStale = !FusionCacheGlobalDefaults.EntryOptionsSkipDistributedCacheReadWhenStale,

			SkipMemoryCacheRead = !FusionCacheGlobalDefaults.EntryOptionsSkipMemoryCacheRead,
			SkipMemoryCacheWrite = !FusionCacheGlobalDefaults.EntryOptionsSkipMemoryCacheWrite,

			DistributedLockTimeout = TimeSpan.FromSeconds(11),
			MemoryCacheDuration = TimeSpan.FromSeconds(10),
			MemoryLockTimeout = TimeSpan.FromSeconds(10),
		};
	}

	[Fact]
	public void CannotAssignNullToDefaultEntryOptions()
	{
		Assert.Throws<ArgumentNullException>(() =>
		{
			var foo = new FusionCacheOptions() { DefaultEntryOptions = null! };
		});
	}

	[Fact]
	public void CanDuplicateOptions()
	{
		var defaultState = new FusionCacheOptions();
		var original = new FusionCacheOptions()
		{
			CacheName = "Foo",
			CacheKeyPrefix = "Foo:",

			DefaultEntryOptions = CreateEntryOptionsSample(),

			TagsDefaultEntryOptions = CreateEntryOptionsSample(),

			EnableAutoRecovery = !defaultState.EnableAutoRecovery,
			AutoRecoveryDelay = TimeSpan.FromSeconds(123),
			AutoRecoveryMaxItems = 123,
			AutoRecoveryMaxRetryCount = 123,

			BackplaneChannelPrefix = "Foo",
			IgnoreIncomingBackplaneNotifications = !defaultState.IgnoreIncomingBackplaneNotifications,
			BackplaneCircuitBreakerDuration = TimeSpan.FromSeconds(123),

			DistributedCacheKeyModifierMode = CacheKeyModifierMode.Suffix,
			DistributedCacheCircuitBreakerDuration = TimeSpan.FromSeconds(123),

			EnableSyncEventHandlersExecution = !defaultState.EnableSyncEventHandlersExecution,

			ReThrowOriginalExceptions = !defaultState.ReThrowOriginalExceptions,

			PreferSyncSerialization = !defaultState.PreferSyncSerialization,

			IncludeTagsInLogs = !defaultState.IncludeTagsInLogs,
			IncludeTagsInTraces = !defaultState.IncludeTagsInTraces,
			IncludeTagsInMetrics = !defaultState.IncludeTagsInMetrics,

			DisableTagging = !defaultState.DisableTagging,

			SkipAutoCloneForImmutableObjects = !defaultState.SkipAutoCloneForImmutableObjects,

			IgnoreTimeoutsWhenDebugging = !defaultState.IgnoreTimeoutsWhenDebugging,

			// LOG LEVELS
			IncoherentOptionsNormalizationLogLevel = LogLevel.Critical,

			FailSafeActivationLogLevel = LogLevel.Critical,
			FactorySyntheticTimeoutsLogLevel = LogLevel.Critical,
			FactoryErrorsLogLevel = LogLevel.Critical,

			DistributedCacheSyntheticTimeoutsLogLevel = LogLevel.Critical,
			DistributedCacheErrorsLogLevel = LogLevel.Critical,
			SerializationErrorsLogLevel = LogLevel.Critical,

			BackplaneSyntheticTimeoutsLogLevel = LogLevel.Critical,
			BackplaneErrorsLogLevel = LogLevel.Critical,

			EventHandlingErrorsLogLevel = LogLevel.Critical,

			PluginsErrorsLogLevel = LogLevel.Critical,
			PluginsInfoLogLevel = LogLevel.Critical,

			MissingCacheKeyPrefixWarningLogLevel = LogLevel.Critical,
			DistributedLockerErrorsLogLevel = LogLevel.Critical,
			SerializationConfigIssuesLogLevel = LogLevel.Critical,
			EnableBestPracticesAdvisor = !defaultState.EnableBestPracticesAdvisor,
			RemoveByTagBehavior = RemoveByTagBehavior.Remove
		};

		var duplicated = original.Duplicate();

		Assert.Equal(
			JsonConvert.SerializeObject(original),
			JsonConvert.SerializeObject(duplicated)
		);
	}

	[Fact]
	public void CanDuplicateEntryOptions()
	{
		var original = CreateEntryOptionsSample();

		var duplicated = original.Duplicate();

		Assert.Equal(
			JsonConvert.SerializeObject(original),
			JsonConvert.SerializeObject(duplicated)
		);
	}

	[Fact]
	public void CanCacheNullValues()
	{
		var duration = TimeSpan.FromSeconds(1);
		using var cache = new FusionCache(new FusionCacheOptions()
		{
			DefaultEntryOptions = new FusionCacheEntryOptions()
			{
				Duration = duration
			}
		});

		object? foo = new object();
		int factoryCallCount = 0;

		for (int i = 0; i < 10; i++)
		{
			foo = cache.GetOrSet<object?>("foo", _ =>
				{
					factoryCallCount++;

					return null;
				}
, token: TestContext.Current.CancellationToken);
		}

		Assert.Null(foo);
		Assert.Equal(1, factoryCallCount);
	}

	[Fact]
	public void CanDisposeEvictedEntries()
	{
		var duration = TimeSpan.FromSeconds(1);
		var memoryCache = new MemoryCache(new MemoryCacheOptions()
		{
			ExpirationScanFrequency = TimeSpan.FromMilliseconds(100)
		});

		using var cache = new FusionCache(
			new FusionCacheOptions()
			{
				DefaultEntryOptions = new FusionCacheEntryOptions()
				{
					Duration = duration
				}
			},
			memoryCache
		);

		cache.Set("foo", new SimpleDisposable(), token: TestContext.Current.CancellationToken);

		var d1 = cache.GetOrDefault<SimpleDisposable>("foo", token: TestContext.Current.CancellationToken);

		Assert.NotNull(d1);
		Assert.False(d1.IsDisposed);

		Thread.Sleep(duration.PlusALittleBit());

		var d2 = cache.GetOrDefault<SimpleDisposable>("foo", token: TestContext.Current.CancellationToken);

		memoryCache.Compact(1);

		Thread.Sleep(duration.PlusALittleBit());

		Assert.Null(d2);
		Assert.False(d1.IsDisposed);

		// ADD EVENT TO AUTO-DISPOSE EVICTED ENTRIES
		cache.Events.Memory.Eviction += (sender, args) =>
		{
			((IDisposable?)args.Value)?.Dispose();
		};

		cache.Set("foo", new SimpleDisposable(), token: TestContext.Current.CancellationToken);

		var d3 = cache.GetOrDefault<SimpleDisposable>("foo", token: TestContext.Current.CancellationToken);

		Assert.NotNull(d3);
		Assert.False(d3.IsDisposed);

		Thread.Sleep(duration.PlusALittleBit());

		var d4 = cache.GetOrDefault<SimpleDisposable>("foo", token: TestContext.Current.CancellationToken);

		memoryCache.Compact(1);

		Thread.Sleep(duration.PlusALittleBit());

		Assert.Null(d4);
		Assert.True(d3.IsDisposed);
	}

	[Fact]
	public async Task CanDisposeEverythingCorrectly()
	{
		var options = new FusionCacheOptions
		{
			WaitForInitialBackplaneSubscribe = true,
			EnableSyncEventHandlersExecution = true,
			DefaultEntryOptions = {
				AllowBackgroundBackplaneOperations = false,
				AllowBackgroundDistributedCacheOperations = false,
			}
		};

		var serializer = new FusionCacheSystemTextJsonSerializer();
		var distributedCache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

		var backplaneConnectionId = Guid.NewGuid().ToString("N");
		var backplane = new MemoryBackplane(new MemoryBackplaneOptions() { ConnectionId = backplaneConnectionId }, logger: CreateXUnitLogger<MemoryBackplane>());

		using (var cache = new FusionCache(options, logger: CreateXUnitLogger<FusionCache>()))
		{
			cache.SetupSerializer(serializer);
			cache.SetupDistributedCache(distributedCache);
			cache.SetupBackplane(backplane);

			// FORCE THE INTERNAL INSTANTIATION OF THE AUTO-RECOVERY SERVICE
			_ = cache.AutoRecovery;

			await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
		}

		Assert.True(true);
	}

	[Fact]
	public void CanDisposeOwnedMemoryLocker()
	{
		var cache = new FusionCache(new FusionCacheOptions());
		var locker = TestsUtils.GetMemoryLocker(cache);
		cache.Dispose();

		Assert.NotNull(locker);
		Assert.Throws<ObjectDisposedException>(() =>
		{
			locker.AcquireLock(cache.CacheName, cache.InstanceId, "", "foo", TimeSpan.Zero, null, TestContext.Current.CancellationToken);
		});
	}

	[Fact]
	public void AvoidsDisposeNonOwnedMemoryLocker()
	{
		var locker = FusionCacheInternalUtils.CreateDefaultMemoryLocker();
		var cache = new FusionCache(new FusionCacheOptions(), memoryLocker: locker);
		cache.Dispose();

		Assert.NotNull(locker);
		Assert.True(true);

		var lockObj = locker.AcquireLock(cache.CacheName, cache.InstanceId, "", "foo", TimeSpan.Zero, null, TestContext.Current.CancellationToken);
		locker.ReleaseLock(cache.CacheName, cache.InstanceId, "", "foo", lockObj, null);
	}
}
