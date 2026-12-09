using BenchmarkDotNet.Attributes;
using ZiggyCreatures.Caching.Fusion.Backplane.Memory;

namespace ZiggyCreatures.Caching.Fusion.Benchmarks;

/// <summary>
/// Two nodes of the same cache connected by a memory backplane: every SetAsync on node A publishes a
/// notification that node B receives and handles.
/// <br/>BackgroundPublish: true is the default (AllowBackgroundBackplaneOperations), false publishes in the foreground.
/// </summary>
[Config(typeof(InProcessMemoryConfig))]
public class BackplanePublishBenchmark
{
	const string CacheName = "catalog";
	const string Key = "product:catalog:eu-west:item:00012345678";
	const string Value = "test value";

	[Params(true, false)]
	public bool BackgroundPublish { get; set; }

	private FusionCache _nodeA = null!;
	private FusionCache _nodeB = null!;
	private FusionCacheEntryOptions _options = null!;

	private static FusionCache CreateNode(string connectionId)
	{
		var options = new FusionCacheOptions
		{
			CacheName = CacheName,
			WaitForInitialBackplaneSubscribe = true,
			DefaultEntryOptions = { Duration = TimeSpan.FromDays(1) }
		};

		var cache = new FusionCache(options);
		cache.SetupBackplane(new MemoryBackplane(new MemoryBackplaneOptions { ConnectionId = connectionId }));
		return cache;
	}

	[GlobalSetup]
	public void Setup()
	{
		var connectionId = Guid.NewGuid().ToString("N");
		_nodeA = CreateNode(connectionId);
		_nodeB = CreateNode(connectionId);

		_options = _nodeA.DefaultEntryOptions.Duplicate();
		_options.AllowBackgroundBackplaneOperations = BackgroundPublish;

		_nodeA.Set(Key, Value, _options);
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_nodeA.Dispose();
		_nodeB.Dispose();
	}

	[Benchmark]
	public ValueTask SetAsync() => _nodeA.SetAsync(Key, Value, _options);
}
