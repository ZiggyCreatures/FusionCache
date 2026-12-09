using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using ZiggyCreatures.Caching.Fusion.Chaos;
using ZiggyCreatures.Caching.Fusion.Serialization.SystemTextJson;

namespace ZiggyCreatures.Caching.Fusion.Benchmarks;

/// <summary>
/// Writes during a distributed cache outage: every L2 write fails and is queued for auto-recovery.
/// The queue is already full, so each write also evicts the queued item that expires first.
/// </summary>
[Config(typeof(InProcessMemoryConfig))]
public class AutoRecoveryOutageBenchmark
{
	const int MaxQueuedItems = 1_000;
	const string Value = "test value";

	// MORE DISTINCT KEYS THAN THE QUEUE CAN HOLD, SO EVERY WRITE IS A NEW QUEUE ITEM
	private readonly string[] _keys = [.. Enumerable.Range(0, 200_000).Select(i => $"product:catalog:eu-west:item:{i:D11}")];

	private FusionCache _cache = null!;
	private FusionCacheEntryOptions _options = null!;
	private int _next;

	[GlobalSetup]
	public void Setup()
	{
		var options = new FusionCacheOptions
		{
			EnableAutoRecovery = true,
			AutoRecoveryMaxItems = MaxQueuedItems,
			DefaultEntryOptions = { Duration = TimeSpan.FromDays(1) }
		};

		_cache = new FusionCache(options);

		var distributedCache = new ChaosDistributedCache(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
		distributedCache.SetAlwaysThrow();
		_cache.SetupDistributedCache(distributedCache, new FusionCacheSystemTextJsonSerializer());

		_options = _cache.DefaultEntryOptions.Duplicate();

		for (_next = 0; _next < MaxQueuedItems; _next++)
			_cache.Set(_keys[_next], Value, _options);
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_cache.Dispose();
	}

	[Benchmark]
	public ValueTask SetAsync() => _cache.SetAsync(_keys[_next++ % _keys.Length], Value, _options);
}
