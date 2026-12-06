using BenchmarkDotNet.Attributes;

namespace ZiggyCreatures.Caching.Fusion.Benchmarks;

/// <summary>
/// Memory cache hits that start an eager refresh: every operation hits a different entry that is past its eager refresh threshold.
/// <br/>The last operation of each iteration waits until every background refresh has run its factory, so Allocated includes the refreshes.
/// <br/>Read Allocated only: Mean includes that wait.
/// </summary>
[Config(typeof(InProcessMemoryConfig))]
[InvocationCount(OperationsPerIteration)]
public class EagerRefreshBenchmark
{
	const int OperationsPerIteration = 4096;
	const string Value = "test value";

	private static int _factoryRuns;

	private readonly string[] _keys = [.. Enumerable.Range(0, OperationsPerIteration).Select(i => $"product:catalog:eu-west:item:{i:D11}")];

	private FusionCache _cache = null!;
	private FusionCacheEntryOptions _options = null!;
	private int _next;

	[GlobalSetup]
	public void Setup()
	{
		// EAGER REFRESH AFTER ABOUT 86 MS (0.0001% OF 1 DAY)
		_cache = new FusionCache(new FusionCacheOptions { DefaultEntryOptions = { Duration = TimeSpan.FromDays(1), EagerRefreshThreshold = 0.000001f } });
		_options = _cache.DefaultEntryOptions.Duplicate();
	}

	[IterationSetup]
	public void IterationSetup()
	{
		foreach (var key in _keys)
			_cache.Set(key, Value, _options);
		Thread.Sleep(200);
		_factoryRuns = 0;
		_next = 0;
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_cache.Dispose();
	}

	// ALLOCATION-FREE WAIT: A SHORT PAUSE AFTER THE LAST FACTORY RUN LETS THAT REFRESH SAVE ITS ENTRY
	private void WaitForRefreshesAfterLastOperation()
	{
		if (_next < OperationsPerIteration)
			return;

		for (var i = 0; i < 5000 && Volatile.Read(ref _factoryRuns) < OperationsPerIteration; i++)
			Thread.Sleep(1);

		// FEWER REFRESHES THAN OPERATIONS WOULD SILENTLY UNDERCOUNT Allocated
		if (Volatile.Read(ref _factoryRuns) < OperationsPerIteration)
			throw new InvalidOperationException($"Only {_factoryRuns} of {OperationsPerIteration} eager refreshes ran");

		Thread.Sleep(20);
	}

	[Benchmark]
	public async ValueTask<string> GetOrSetAsync()
	{
		var value = await _cache.GetOrSetAsync<string>(_keys[_next++], static (_, _) =>
		{
			Interlocked.Increment(ref _factoryRuns);
			return Task.FromResult(Value);
		}, default, _options);
		WaitForRefreshesAfterLastOperation();
		return value;
	}

	[Benchmark]
	public string GetOrSet()
	{
		var value = _cache.GetOrSet<string>(_keys[_next++], static (_, _) =>
		{
			Interlocked.Increment(ref _factoryRuns);
			return Value;
		}, default, _options);
		WaitForRefreshesAfterLastOperation();
		return value;
	}
}
