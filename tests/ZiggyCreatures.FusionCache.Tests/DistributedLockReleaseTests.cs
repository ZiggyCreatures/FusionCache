using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane.Memory;
using ZiggyCreatures.Caching.Fusion.Chaos;
using ZiggyCreatures.Caching.Fusion.Locking.Distributed;
using ZiggyCreatures.Caching.Fusion.Serialization;
using ZiggyCreatures.Caching.Fusion.Serialization.SystemTextJson;

namespace FusionCacheTests;

// EVERY TEST CHECKS THAT A DISTRIBUTED LOCK TAKEN FOR A FACTORY IS RELEASED EXACTLY ONCE; THE GATED WRITE TESTS ALSO CHECK THAT IT IS NEVER RELEASED WHILE ITS L2 WRITE RUNS
public class DistributedLockReleaseTests
{
	private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

	private static CancellationToken TestToken => TestContext.Current.CancellationToken;

	private static FusionCacheEntryOptions DefaultEntryOptions => new() { Duration = TimeSpan.FromMinutes(1) };

	private static MemoryDistributedCache CreateDistributedCache() => new(Options.Create(new MemoryDistributedCacheOptions()));

	private static FusionCache CreateCache(TrackingLocker locker, IDistributedCache distributedCache, FusionCacheOptions? options = null, IFusionCacheSerializer? serializer = null)
	{
		options ??= new FusionCacheOptions { DefaultEntryOptions = DefaultEntryOptions };
		options.EnableSyncEventHandlersExecution = true;
		options.WaitForInitialBackplaneSubscribe = true;

		var cache = new FusionCache(options);
		cache.SetupDistributedCache(distributedCache, serializer ?? new FusionCacheSystemTextJsonSerializer());
		cache.SetupDistributedLocker(locker);
		return cache;
	}

	private static FusionCacheOptions BackgroundOptions(bool backgroundDistributedOperations) => new() { DefaultEntryOptions = new FusionCacheEntryOptions { Duration = TimeSpan.FromMinutes(1), AllowBackgroundDistributedCacheOperations = backgroundDistributedOperations, AllowBackgroundBackplaneOperations = false } };

	private static void AssertReleasedOnce(TrackingLocker locker)
	{
		Assert.True(SpinWait.SpinUntil(() => locker.ReleaseCount >= 1, Patience));
		Assert.Equal(1, locker.AcquireCount);
		Assert.Equal(1, locker.ReleaseCount);
	}

	// CANCELLATION BEFORE PUBLICATION

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task CancellationBeforePublicationReleasesLockAsync(bool backgroundDistributedOperations)
	{
		var locker = new TrackingLocker { HonorReleaseToken = true };
		using var cache = CreateCache(locker, CreateDistributedCache(), BackgroundOptions(backgroundDistributedOperations));
		using var cts = new CancellationTokenSource();
		cache.Events.Memory.Set += (_, _) => cts.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cache.GetOrSetAsync<int>("foo", _ => Task.FromResult(42), token: cts.Token));

		AssertReleasedOnce(locker);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void CancellationBeforePublicationReleasesLock(bool backgroundDistributedOperations)
	{
		var locker = new TrackingLocker { HonorReleaseToken = true };
		using var cache = CreateCache(locker, CreateDistributedCache(), BackgroundOptions(backgroundDistributedOperations));
		using var cts = new CancellationTokenSource();
		cache.Events.Memory.Set += (_, _) => cts.Cancel();

		Assert.ThrowsAny<OperationCanceledException>(() => cache.GetOrSet<int>("foo", _ => 42, token: cts.Token));

		AssertReleasedOnce(locker);
	}

	// CANCELLATION DURING THE L2 WRITE: THE CALLER STOPS WAITING, THE PUBLICATION FINISHES AND THEN RELEASES THE LOCK

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task CancellationDuringDistributedCacheWriteReleasesLockAfterTheWriteAsync(bool backgroundDistributedOperations)
	{
		using var scenario = new GatedWriteScenario(backgroundDistributedOperations);

		var call = Task.Run(async () => await scenario.Cache.GetOrSetAsync<int>("foo", _ => Task.FromResult(42), token: scenario.Cts.Token), TestToken);

		await scenario.AssertCallerOutcomeAsync(call);
		scenario.AssertPublicationCompletesAfterTheGate();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task CancellationDuringDistributedCacheWriteReleasesLockAfterTheWrite(bool backgroundDistributedOperations)
	{
		using var scenario = new GatedWriteScenario(backgroundDistributedOperations);

		var call = Task.Factory.StartNew(() => scenario.Cache.GetOrSet<int>("foo", _ => 42, token: scenario.Cts.Token), TestToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

		await scenario.AssertCallerOutcomeAsync(call);
		scenario.AssertPublicationCompletesAfterTheGate();
	}

	// THE ACTION RUNS ON A POOL THREAD, SO A CANCELLATION AFTER THE DISPATCH AND BEFORE IT STARTS MUST NOT SKIP IT (ASYNC STARTS THE ACTION INLINE)
	[Fact]
	public void CancellationAfterBackgroundDispatchReleasesLock()
	{
		for (var i = 0; i < 200; i++)
		{
			var locker = new TrackingLocker { HonorReleaseToken = true };
			using var cache = CreateCache(locker, CreateDistributedCache(), BackgroundOptions(true));
			using var cts = new CancellationTokenSource();
			cache.Events.Set += (_, _) => cts.Cancel();

			Assert.Equal(42, cache.GetOrSet<int>("foo", _ => 42, token: cts.Token));

			AssertReleasedOnce(locker);
		}
	}

	[Fact]
	public async Task FailedWriteAfterCallerCancellationIsObservedAsync()
	{
		using var scenario = new GatedWriteScenario(false, writeFails: true);

		var call = Task.Run(async () => await scenario.Cache.GetOrSetAsync<int>("foo", _ => Task.FromResult(42), token: scenario.Cts.Token), TestToken);

		await scenario.AssertCallerOutcomeAsync(call);
		scenario.AssertFailedWriteIsObserved();
	}

	[Fact]
	public async Task FailedWriteAfterCallerCancellationIsObserved()
	{
		using var scenario = new GatedWriteScenario(false, writeFails: true);

		var call = Task.Factory.StartNew(() => scenario.Cache.GetOrSet<int>("foo", _ => 42, token: scenario.Cts.Token), TestToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

		await scenario.AssertCallerOutcomeAsync(call);
		scenario.AssertFailedWriteIsObserved();
	}

	// FAILED PUBLICATION

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task FailedDistributedCacheWriteReleasesLockAsync(bool circuitBreakerOpen)
	{
		var locker = new TrackingLocker();
		using var cache = CreateCacheWithFailingDistributedCache(locker, circuitBreakerOpen);

		Assert.Equal(42, await cache.GetOrSetAsync<int>("foo", _ => Task.FromResult(42), token: TestToken));

		AssertReleasedOnce(locker);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void FailedDistributedCacheWriteReleasesLock(bool circuitBreakerOpen)
	{
		var locker = new TrackingLocker();
		using var cache = CreateCacheWithFailingDistributedCache(locker, circuitBreakerOpen);

		Assert.Equal(42, cache.GetOrSet<int>("foo", _ => 42, token: TestToken));

		AssertReleasedOnce(locker);
	}

	private static FusionCache CreateCacheWithFailingDistributedCache(TrackingLocker locker, bool circuitBreakerOpen)
	{
		var distributedCache = new ChaosDistributedCache(CreateDistributedCache());
		var cache = CreateCache(locker, distributedCache, new FusionCacheOptions { DistributedCacheCircuitBreakerDuration = circuitBreakerOpen ? TimeSpan.FromMinutes(1) : TimeSpan.Zero, DefaultEntryOptions = DefaultEntryOptions });
		distributedCache.SetAlwaysThrow();
		if (circuitBreakerOpen)
		{
			// A FAILED WRITE OF ANOTHER KEY, WHICH TAKES NO LOCK, OPENS THE CIRCUIT BREAKER
			cache.Set("bar", 1, token: TestToken);
			distributedCache.SetNeverThrow();
		}

		return cache;
	}

	[Fact]
	public async Task SerializationErrorDuringPublicationReleasesLockAsync()
	{
		var locker = new TrackingLocker();
		var serializer = new ChaosSerializer(new FusionCacheSystemTextJsonSerializer());
		using var cache = CreateCache(locker, CreateDistributedCache(), serializer: serializer);
		serializer.SetAlwaysThrow();

		await Assert.ThrowsAsync<FusionCacheSerializationException>(async () => await cache.GetOrSetAsync<int>("foo", _ => Task.FromResult(42), token: TestToken));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public void SerializationErrorDuringPublicationReleasesLock()
	{
		var locker = new TrackingLocker();
		var serializer = new ChaosSerializer(new FusionCacheSystemTextJsonSerializer());
		using var cache = CreateCache(locker, CreateDistributedCache(), serializer: serializer);
		serializer.SetAlwaysThrow();

		Assert.Throws<FusionCacheSerializationException>(() => cache.GetOrSet<int>("foo", _ => 42, token: TestToken));

		AssertReleasedOnce(locker);
	}

	// A FAILED RELEASE MUST NOT HIDE THE ERROR THAT STOPPED THE PUBLICATION

	[Fact]
	public async Task FailedReleaseKeepsTheDistributedCacheExceptionAsync()
	{
		var locker = new TrackingLocker { ThrowOnRelease = true };
		var distributedCache = new ChaosDistributedCache(CreateDistributedCache());
		using var cache = CreateCacheWithFailingRelease(locker, distributedCache);

		await Assert.ThrowsAsync<FusionCacheDistributedCacheException>(async () => await cache.GetOrSetAsync<int>("foo", _ => { distributedCache.SetAlwaysThrow(); return Task.FromResult(42); }, token: TestToken));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public void FailedReleaseKeepsTheDistributedCacheException()
	{
		var locker = new TrackingLocker { ThrowOnRelease = true };
		var distributedCache = new ChaosDistributedCache(CreateDistributedCache());
		using var cache = CreateCacheWithFailingRelease(locker, distributedCache);

		Assert.Throws<FusionCacheDistributedCacheException>(() => cache.GetOrSet<int>("foo", _ => { distributedCache.SetAlwaysThrow(); return 42; }, token: TestToken));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public async Task FailedReleaseKeepsTheCallerCancellationAsync()
	{
		var locker = new TrackingLocker { ThrowOnRelease = true };
		using var cache = CreateCacheWithFailingRelease(locker, CreateDistributedCache());
		using var cts = new CancellationTokenSource();
		cache.Events.Memory.Set += (_, _) => cts.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cache.GetOrSetAsync<int>("foo", _ => Task.FromResult(42), token: cts.Token));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public void FailedReleaseKeepsTheCallerCancellation()
	{
		var locker = new TrackingLocker { ThrowOnRelease = true };
		using var cache = CreateCacheWithFailingRelease(locker, CreateDistributedCache());
		using var cts = new CancellationTokenSource();
		cache.Events.Memory.Set += (_, _) => cts.Cancel();

		Assert.ThrowsAny<OperationCanceledException>(() => cache.GetOrSet<int>("foo", _ => 42, token: cts.Token));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public async Task FailedReleaseAfterSuccessfulPublicationIsThrownAsync()
	{
		var locker = new TrackingLocker { ThrowOnRelease = true };
		using var cache = CreateCacheWithFailingRelease(locker, CreateDistributedCache());

		await Assert.ThrowsAsync<FusionCacheDistributedLockerException>(async () => await cache.GetOrSetAsync<int>("foo", _ => Task.FromResult(42), token: TestToken));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public void FailedReleaseAfterSuccessfulPublicationIsThrown()
	{
		var locker = new TrackingLocker { ThrowOnRelease = true };
		using var cache = CreateCacheWithFailingRelease(locker, CreateDistributedCache());

		Assert.Throws<FusionCacheDistributedLockerException>(() => cache.GetOrSet<int>("foo", _ => 42, token: TestToken));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public async Task FailedReleaseKeepsTheFactoryExceptionAsync()
	{
		var locker = new TrackingLocker { ThrowOnRelease = true };
		using var cache = CreateCacheWithFailingRelease(locker, CreateDistributedCache());

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await cache.GetOrSetAsync<int>("foo", _ => throw new InvalidOperationException("Factory failed"), token: TestToken));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public void FailedReleaseKeepsTheFactoryException()
	{
		var locker = new TrackingLocker { ThrowOnRelease = true };
		using var cache = CreateCacheWithFailingRelease(locker, CreateDistributedCache());

		Assert.Throws<InvalidOperationException>(() => cache.GetOrSet<int>("foo", _ => throw new InvalidOperationException("Factory failed"), token: TestToken));

		AssertReleasedOnce(locker);
	}

	private static FusionCache CreateCacheWithFailingRelease(TrackingLocker locker, IDistributedCache distributedCache)
	{
		return CreateCache(locker, distributedCache, new FusionCacheOptions { DefaultEntryOptions = new FusionCacheEntryOptions { Duration = TimeSpan.FromMinutes(1), ReThrowDistributedCacheExceptions = true, ReThrowDistributedLockerExceptions = true } });
	}

	// NO PUBLICATION AFTER THE FACTORY

	[Fact]
	public async Task SkippingEveryDistributedOperationInTheFactoryReleasesLockAsync()
	{
		var locker = new TrackingLocker { HonorReleaseToken = true };
		using var cache = CreateCache(locker, CreateDistributedCache());
		using var cts = new CancellationTokenSource();
		cache.Events.Memory.Set += (_, _) => cts.Cancel();

		var value = await cache.GetOrSetAsync<int>("foo", (ctx, _) => { SkipEveryDistributedOperation(ctx); return Task.FromResult(42); }, token: cts.Token);

		Assert.Equal(42, value);
		AssertReleasedOnce(locker);
	}

	[Fact]
	public void SkippingEveryDistributedOperationInTheFactoryReleasesLock()
	{
		var locker = new TrackingLocker { HonorReleaseToken = true };
		using var cache = CreateCache(locker, CreateDistributedCache());
		using var cts = new CancellationTokenSource();
		cache.Events.Memory.Set += (_, _) => cts.Cancel();

		var value = cache.GetOrSet<int>("foo", (ctx, _) => { SkipEveryDistributedOperation(ctx); return 42; }, token: cts.Token);

		Assert.Equal(42, value);
		AssertReleasedOnce(locker);
	}

	// THE CALLER IS CANCELED AT THE L1 WRITE, SO A RELEASE THAT USED ITS TOKEN WOULD FAIL WITH A LOCKER THAT HONORS THE TOKEN
	private static void SkipEveryDistributedOperation(FusionCacheFactoryExecutionContext<int> ctx)
	{
		ctx.Options = ctx.Options.Duplicate().SetSkipDistributedCache(true, true).SetSkipDistributedLocker();
	}

	[Fact]
	public async Task SkippingOnlyTheDistributedCacheWriteInTheFactoryReleasesLockAsync()
	{
		var locker = new TrackingLocker();
		using var cache = CreateCache(locker, CreateDistributedCache());

		Assert.Equal(42, await cache.GetOrSetAsync<int>("foo", (ctx, _) => { ctx.Options = ctx.Options.Duplicate().SetSkipDistributedCacheWrite(true, null); return Task.FromResult(42); }, token: TestToken));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public void SkippingOnlyTheDistributedCacheWriteInTheFactoryReleasesLock()
	{
		var locker = new TrackingLocker();
		using var cache = CreateCache(locker, CreateDistributedCache());

		Assert.Equal(42, cache.GetOrSet<int>("foo", (ctx, _) => { ctx.Options = ctx.Options.Duplicate().SetSkipDistributedCacheWrite(true, null); return 42; }, token: TestToken));

		AssertReleasedOnce(locker);
	}

	// ONLY ASYNC: THE SYNC CALL OBSERVES THE CANCELLATION RIGHT AFTER THE FACTORY
	[Fact]
	public async Task FailSafeAfterCancellationInTheFactoryReleasesLockAsync()
	{
		var locker = new TrackingLocker { HonorReleaseToken = true };
		using var cache = CreateCache(locker, CreateDistributedCache());
		using var cts = new CancellationTokenSource();

		Assert.Equal(-1, await cache.GetOrSetAsync<int>("foo", _ => { cts.Cancel(); throw new InvalidOperationException("Factory failed"); }, -1, new FusionCacheEntryOptions { Duration = TimeSpan.FromMinutes(1), IsFailSafeEnabled = true }, token: cts.Token));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public async Task FailSafeAfterAutoCloneSerializationErrorReleasesLockAsync()
	{
		var locker = new TrackingLocker();
		var serializer = new ChaosSerializer(new FusionCacheSystemTextJsonSerializer());
		using var cache = CreateCache(locker, CreateDistributedCache(), new FusionCacheOptions { SkipAutoCloneForImmutableObjects = false, DefaultEntryOptions = DefaultEntryOptions }, serializer);

		Assert.Equal(-1, await cache.GetOrSetAsync<int>("foo", (ctx, _) => Task.FromResult(FailAutoClone(ctx, serializer)), -1, token: TestToken));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public void FailSafeAfterAutoCloneSerializationErrorReleasesLock()
	{
		var locker = new TrackingLocker();
		var serializer = new ChaosSerializer(new FusionCacheSystemTextJsonSerializer());
		using var cache = CreateCache(locker, CreateDistributedCache(), new FusionCacheOptions { SkipAutoCloneForImmutableObjects = false, DefaultEntryOptions = DefaultEntryOptions }, serializer);

		Assert.Equal(-1, cache.GetOrSet<int>("foo", (ctx, _) => FailAutoClone(ctx, serializer), -1, token: TestToken));

		AssertReleasedOnce(locker);
	}

	// AUTO-CLONE SERIALIZES THE NEW VALUE AFTER THE FACTORY: ITS FAILURE ACTIVATES FAIL-SAFE, SO NOTHING IS PUBLISHED
	private static int FailAutoClone(FusionCacheFactoryExecutionContext<int> ctx, ChaosSerializer serializer)
	{
		ctx.Options.IsFailSafeEnabled = true;
		ctx.Options.EnableAutoClone = true;
		serializer.SetAlwaysThrow();
		return 1;
	}

	[Fact]
	public async Task CancellationInsideTheFactoryReleasesLockAsync()
	{
		var locker = new TrackingLocker { HonorReleaseToken = true };
		using var cache = CreateCache(locker, CreateDistributedCache());
		using var cts = new CancellationTokenSource();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cache.GetOrSetAsync<int>("foo", _ => { cts.Cancel(); cts.Token.ThrowIfCancellationRequested(); return Task.FromResult(42); }, token: cts.Token));

		AssertReleasedOnce(locker);
	}

	[Fact]
	public void CancellationInsideTheFactoryReleasesLock()
	{
		var locker = new TrackingLocker { HonorReleaseToken = true };
		using var cache = CreateCache(locker, CreateDistributedCache());
		using var cts = new CancellationTokenSource();

		Assert.ThrowsAny<OperationCanceledException>(() => cache.GetOrSet<int>("foo", _ => { cts.Cancel(); cts.Token.ThrowIfCancellationRequested(); return 42; }, token: cts.Token));

		AssertReleasedOnce(locker);
	}

	// BACKGROUND COMPLETION

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TimedOutFactoryBackgroundCompletionReleasesLockAsync(bool serializationFails)
	{
		using var scenario = new TimedOutFactoryScenario(serializationFails);

		await Assert.ThrowsAsync<SyntheticTimeoutException>(async () => await scenario.Cache.GetOrSetAsync<int>("foo", async _ => { await Task.Yield(); return scenario.Factory(); }, token: TestToken));

		scenario.AssertReleasedOnceAfterTheFactory();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void TimedOutFactoryBackgroundCompletionReleasesLock(bool serializationFails)
	{
		using var scenario = new TimedOutFactoryScenario(serializationFails);

		Assert.Throws<SyntheticTimeoutException>(() => scenario.Cache.GetOrSet<int>("foo", _ => scenario.Factory(), token: TestToken));

		scenario.AssertReleasedOnceAfterTheFactory();
	}

	[Fact]
	public async Task EagerRefreshWithFailedSerializationReleasesLockAsync()
	{
		using var scenario = new EagerRefreshScenario();
		await scenario.WaitForEagerRefreshAsync();

		Assert.Equal(1, await scenario.Cache.GetOrSetAsync<int>("foo", _ => Task.FromResult(2), token: TestToken));

		scenario.AssertRefreshReleasedOnce();
	}

	[Fact]
	public async Task EagerRefreshWithFailedSerializationReleasesLock()
	{
		using var scenario = new EagerRefreshScenario();
		await scenario.WaitForEagerRefreshAsync();

		Assert.Equal(1, scenario.Cache.GetOrSet<int>("foo", _ => 2, token: TestToken));

		scenario.AssertRefreshReleasedOnce();
	}

	private sealed class GatedWriteScenario
		: IDisposable
	{
		private readonly bool _backgroundDistributedOperations;
		private readonly WriteGatedDistributedCache _distributedCache;
		private readonly TrackingLocker _locker;
		private int _publishedCount;

		public GatedWriteScenario(bool backgroundDistributedOperations, bool writeFails = false)
		{
			_backgroundDistributedOperations = backgroundDistributedOperations;
			_distributedCache = new WriteGatedDistributedCache { FailAfterGate = writeFails };
			_locker = new TrackingLocker { HonorReleaseToken = true, IsWriteInFlight = () => _distributedCache.Gate.Task.IsCompleted == false };
			var options = BackgroundOptions(backgroundDistributedOperations);
			options.DefaultEntryOptions.ReThrowDistributedCacheExceptions = writeFails;
			Cache = CreateCache(_locker, _distributedCache, options);
			Cache.SetupBackplane(new MemoryBackplane(new MemoryBackplaneOptions { ConnectionId = Guid.NewGuid().ToString("N") }));
			Cache.Events.Backplane.MessagePublished += (_, _) => Interlocked.Increment(ref _publishedCount);
			_distributedCache.WriteStarted.Task.ContinueWith(_ => Cts.Cancel(), TestToken, TaskContinuationOptions.None, TaskScheduler.Default);
		}

		public FusionCache Cache { get; }

		public CancellationTokenSource Cts { get; } = new();

		// AN AWAITING CALLER GETS ITS CANCELLATION WHILE THE WRITE IS STILL BLOCKED; A BACKGROUND ONE ALREADY HAS THE VALUE
		public async Task AssertCallerOutcomeAsync(Task<int> call)
		{
			var exception = await Record.ExceptionAsync(async () => await call.WaitAsync(Patience, TestToken));

			if (_backgroundDistributedOperations)
			{
				Assert.Null(exception);
				Assert.Equal(42, await call);
			}
			else
			{
				Assert.IsAssignableFrom<OperationCanceledException>(exception);
			}

			await _distributedCache.WriteStarted.Task.WaitAsync(Patience, TestToken);
			Assert.True(SpinWait.SpinUntil(() => Cts.IsCancellationRequested, Patience));
			Assert.Equal(0, _locker.ReleaseCount);
		}

		public void AssertPublicationCompletesAfterTheGate()
		{
			_distributedCache.Gate.SetResult();

			AssertReleasedOnce(_locker);
			Assert.Equal(0, _locker.EarlyReleaseCount);
			Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _publishedCount) == 1, Patience));
		}

		// THE CALLER ALREADY GOT ITS CANCELLATION: THE LATE WRITE ERROR MUST NOT SURFACE AS AN UNOBSERVED TASK EXCEPTION
		public void AssertFailedWriteIsObserved()
		{
			var unobservedCount = 0;
			void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
			{
				if (e.Exception.ToString().Contains(_distributedCache.ErrorMarker))
					Interlocked.Increment(ref unobservedCount);
			}

			TaskScheduler.UnobservedTaskException += OnUnobserved;
			try
			{
				_distributedCache.Gate.SetResult();
				AssertReleasedOnce(_locker);
				Assert.Equal(0, _locker.EarlyReleaseCount);

				for (var i = 0; i < 3; i++)
				{
					Thread.Sleep(100);
					GC.Collect();
					GC.WaitForPendingFinalizers();
				}

				Assert.Equal(0, Volatile.Read(ref unobservedCount));
				Assert.Equal(0, Volatile.Read(ref _publishedCount));
			}
			finally
			{
				TaskScheduler.UnobservedTaskException -= OnUnobserved;
			}
		}

		public void Dispose()
		{
			_distributedCache.Gate.TrySetResult();
			Cache.Dispose();
			Cts.Dispose();
		}
	}

	private sealed class TimedOutFactoryScenario
		: IDisposable
	{
		private readonly bool _serializationFails;
		private readonly TrackingLocker _locker = new();
		private readonly ChaosSerializer _serializer = new(new FusionCacheSystemTextJsonSerializer());
		private readonly ChaosDistributedCache _distributedCache = new(CreateDistributedCache());
		private readonly ManualResetEventSlim _factoryGate = new();

		public TimedOutFactoryScenario(bool serializationFails)
		{
			_serializationFails = serializationFails;
			Cache = CreateCache(_locker, _distributedCache, new FusionCacheOptions { DefaultEntryOptions = new FusionCacheEntryOptions { Duration = TimeSpan.FromMinutes(1), FactoryHardTimeout = TimeSpan.FromMilliseconds(100) } }, _serializer);
		}

		public FusionCache Cache { get; }

		public int Factory()
		{
			_factoryGate.Wait(TestToken);
			if (_serializationFails)
				_serializer.SetAlwaysThrow();
			else
				_distributedCache.SetAlwaysThrow();
			return 42;
		}

		public void AssertReleasedOnceAfterTheFactory()
		{
			Assert.Equal(0, _locker.ReleaseCount);
			_factoryGate.Set();
			AssertReleasedOnce(_locker);
		}

		public void Dispose()
		{
			_factoryGate.Set();
			Cache.Dispose();
			_factoryGate.Dispose();
		}
	}

	private sealed class EagerRefreshScenario
		: IDisposable
	{
		private readonly TrackingLocker _locker = new();
		private readonly WriteFailingSerializer _serializer = new();

		public EagerRefreshScenario()
		{
			Cache = CreateCache(_locker, CreateDistributedCache(), new FusionCacheOptions { DefaultEntryOptions = new FusionCacheEntryOptions { Duration = TimeSpan.FromMinutes(1), EagerRefreshThreshold = 0.01f } }, _serializer);
		}

		public FusionCache Cache { get; }

		public async Task WaitForEagerRefreshAsync()
		{
			Assert.Equal(1, await Cache.GetOrSetAsync<int>("foo", _ => Task.FromResult(1), token: TestToken));
			Assert.Equal(1, _locker.ReleaseCount);

			// 1% OF 1 MINUTE IS 600 MS
			await Task.Delay(TimeSpan.FromSeconds(1), TestToken);
			_serializer.FailWrites = true;
		}

		public void AssertRefreshReleasedOnce()
		{
			Assert.True(SpinWait.SpinUntil(() => _locker.ReleaseCount >= 2, Patience));
			Assert.Equal(2, _locker.AcquireCount);
			Assert.Equal(2, _locker.ReleaseCount);
		}

		public void Dispose() => Cache.Dispose();
	}

	private sealed class TrackingLocker
		: IFusionCacheDistributedLocker
	{
		private int _acquireCount;
		private int _releaseCount;
		private int _earlyReleaseCount;

		public bool HonorReleaseToken { get; init; }
		public bool ThrowOnRelease { get; init; }
		public Func<bool>? IsWriteInFlight { get; init; }
		public int AcquireCount => Volatile.Read(ref _acquireCount);
		public int ReleaseCount => Volatile.Read(ref _releaseCount);
		public int EarlyReleaseCount => Volatile.Read(ref _earlyReleaseCount);

		public object? AcquireLock(string cacheName, string cacheInstanceId, string operationId, string key, string lockName, TimeSpan timeout, ILogger? logger, CancellationToken token)
		{
			Interlocked.Increment(ref _acquireCount);
			return new object();
		}

		public ValueTask<object?> AcquireLockAsync(string cacheName, string cacheInstanceId, string operationId, string key, string lockName, TimeSpan timeout, ILogger? logger, CancellationToken token)
		{
			return new ValueTask<object?>(AcquireLock(cacheName, cacheInstanceId, operationId, key, lockName, timeout, logger, token));
		}

		public void ReleaseLock(string cacheName, string cacheInstanceId, string operationId, string key, string lockName, object? lockObj, ILogger? logger, CancellationToken token)
		{
			if (HonorReleaseToken)
				token.ThrowIfCancellationRequested();

			if (IsWriteInFlight?.Invoke() ?? false)
				Interlocked.Increment(ref _earlyReleaseCount);

			Interlocked.Increment(ref _releaseCount);

			if (ThrowOnRelease)
				throw new InvalidOperationException("Lock store down");
		}

		public ValueTask ReleaseLockAsync(string cacheName, string cacheInstanceId, string operationId, string key, string lockName, object? lockObj, ILogger? logger, CancellationToken token)
		{
			ReleaseLock(cacheName, cacheInstanceId, operationId, key, lockName, lockObj, logger, token);
			return default;
		}

		public void Dispose()
		{
			// EMPTY
		}
	}

	// THE WRITES WAIT FOR A GATE AND THEN OPTIONALLY FAIL; THE ASYNC WRITE ALSO ENDS WHEN ITS TOKEN IS CANCELED
	private sealed class WriteGatedDistributedCache
		: IDistributedCache
	{
		public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public bool FailAfterGate { get; init; }
		public string ErrorMarker { get; } = Guid.NewGuid().ToString("N");

		public byte[]? Get(string key) => null;
		public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult<byte[]?>(null);

		public void Refresh(string key)
		{
			// EMPTY
		}

		public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;

		public void Remove(string key)
		{
			// EMPTY
		}

		public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;

		public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
		{
			WriteStarted.TrySetResult();
			Gate.Task.Wait(TestToken);
			ThrowIfFailing();
		}

		public async Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
		{
			WriteStarted.TrySetResult();
			await Gate.Task.WaitAsync(token).ConfigureAwait(false);
			ThrowIfFailing();
		}

		private void ThrowIfFailing()
		{
			if (FailAfterGate)
				throw new InvalidOperationException(ErrorMarker);
		}
	}

	// UNLIKE ChaosSerializer IT KEEPS DESERIALIZING, SO THE EAGER REFRESH REACHES ITS FACTORY AND FAILS ONLY WHILE PUBLISHING
	private sealed class WriteFailingSerializer
		: IFusionCacheSerializer
	{
		private readonly FusionCacheSystemTextJsonSerializer _inner = new();

		public bool FailWrites { get; set; }

		public byte[] Serialize<T>(T? obj) => FailWrites ? throw new InvalidOperationException("Serialization failed") : _inner.Serialize(obj);
		public ValueTask<byte[]> SerializeAsync<T>(T? obj, CancellationToken token = default) => FailWrites ? throw new InvalidOperationException("Serialization failed") : _inner.SerializeAsync(obj, token);
		public T? Deserialize<T>(byte[] data) => _inner.Deserialize<T>(data);
		public ValueTask<T?> DeserializeAsync<T>(byte[] data, CancellationToken token = default) => _inner.DeserializeAsync<T>(data, token);
	}
}
