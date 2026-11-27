using BenchmarkDotNet.Attributes;

namespace ZiggyCreatures.Caching.Fusion.Benchmarks;

/// <summary>
/// Memory cache hits through the GetOrSet overloads, the most frequent call in a typical application.
/// <br/>Handlers: no Hit subscriber, a Hit subscriber run synchronously (EnableSyncEventHandlersExecution),
/// or a Hit subscriber run in the background (the default), as a metrics or logging hook would be.
/// </summary>
[Config(typeof(InProcessMemoryConfig))]
public class GetOrSetHitBenchmark
{
	public enum HitHandlers
	{
		None,
		Sync,
		Background
	}

	const string Key = "product:catalog:eu-west:item:00012345678";
	const string Value = "test value";

	[ParamsAllValues]
	public HitHandlers Handlers { get; set; }

	private FusionCache _cache = null!;
	private FusionCacheEntryOptions _options = null!;
	private long _hits;

	[GlobalSetup]
	public void Setup()
	{
		var options = new FusionCacheOptions
		{
			EnableSyncEventHandlersExecution = Handlers == HitHandlers.Sync,
			DefaultEntryOptions = { Duration = TimeSpan.FromDays(1) }
		};

		_cache = new FusionCache(options);
		_options = _cache.DefaultEntryOptions.Duplicate();

		if (Handlers != HitHandlers.None)
			_cache.Events.Hit += (_, _) => Interlocked.Increment(ref _hits);

		_cache.Set(Key, Value, _options);
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_cache.Dispose();
	}

	[Benchmark]
	public ValueTask<string> GetOrSetAsync() => _cache.GetOrSetAsync<string>(Key, static (_, _) => Task.FromResult(Value), default, _options);

	[Benchmark]
	public string GetOrSet() => _cache.GetOrSet<string>(Key, static (_, _) => Value, default, _options);

	[Benchmark]
	public ValueTask<string> GetOrSetDefaultValueAsync() => _cache.GetOrSetAsync<string>(Key, Value, _options);

	[Benchmark]
	public string GetOrSetDefaultValue() => _cache.GetOrSet<string>(Key, Value, _options);
}
