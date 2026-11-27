using BenchmarkDotNet.Attributes;

namespace ZiggyCreatures.Caching.Fusion.Benchmarks;

/// <summary>
/// Memory cache misses on the GetOrSet paths this branch changes: every operation uses a key the cache has not seen.
/// <br/>WithToken: a cancellable token (for example HttpContext.RequestAborted) sends the factory through the timeout runner.
/// <br/>DefaultValue: GetOrSet with a default value instead of a factory.
/// </summary>
[Config(typeof(InProcessMemoryConfig))]
[InvocationCount(OperationsPerIteration)]
public class MissPathsBenchmark
{
	const int OperationsPerIteration = 4096;
	const string Value = "test value";

	private readonly string[] _keys = [.. Enumerable.Range(0, OperationsPerIteration).Select(i => $"product:catalog:eu-west:item:{i:D11}")];
	private readonly CancellationTokenSource _cts = new();

	private FusionCache? _cache;
	private FusionCacheEntryOptions _options = null!;
	private int _next;

	[IterationSetup]
	public void IterationSetup()
	{
		// A NEW, EMPTY CACHE PER ITERATION, SO EVERY OPERATION IS A MISS
		_cache?.Dispose();
		_cache = new FusionCache(new FusionCacheOptions { DefaultEntryOptions = { Duration = TimeSpan.FromDays(1) } });
		_options = _cache.DefaultEntryOptions.Duplicate();
		_next = 0;
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_cache?.Dispose();
		_cts.Dispose();
	}

	[Benchmark]
	public ValueTask<string> GetOrSetMissWithTokenAsync() => _cache!.GetOrSetAsync<string>(_keys[_next++], static (_, _) => Task.FromResult(Value), default, _options, token: _cts.Token);

	[Benchmark]
	public ValueTask<string> GetOrSetDefaultValueMissAsync() => _cache!.GetOrSetAsync(_keys[_next++], Value, _options);

	[Benchmark]
	public string GetOrSetMissWithToken() => _cache!.GetOrSet<string>(_keys[_next++], static (_, _) => Value, default, _options, token: _cts.Token);

	[Benchmark]
	public string GetOrSetDefaultValueMiss() => _cache!.GetOrSet(_keys[_next++], Value, _options);
}
