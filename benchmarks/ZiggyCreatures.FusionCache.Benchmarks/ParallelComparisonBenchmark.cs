using System.Collections.Concurrent;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using CacheTower;
using CacheTower.Extensions;
using CacheTower.Providers.Memory;
using EasyCaching.Core;
using LazyCache;
using LazyCache.Providers;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ZiggyCreatures.Caching.Fusion.Locking;

namespace ZiggyCreatures.Caching.Fusion.Benchmarks;

[MemoryDiagnoser]
[Config(typeof(Config))]
public class ParallelComparisonBenchmark
{
	private class Config : ManualConfig
	{
		public Config()
		{
			AddColumn(StatisticColumn.P95);
			AddDiagnoser(MemoryDiagnoser.Default);
			//AddLogicalGroupRules(BenchmarkLogicalGroupRule.ByMethod);
			AddJob(Job.Default.WithToolchain(InProcessEmitToolchain.Instance));
			//WithOrderer(new DefaultOrderer(summaryOrderPolicy: SummaryOrderPolicy.FastestToSlowest));
			WithSummaryStyle(BenchmarkDotNet.Reports.SummaryStyle.Default.WithMaxParameterColumnWidth(50));
		}
	}

	[Params(100)]
	public int FactoryDurationMs;

	//[Params(10, 1_000)]
	[Params(10, 100)]
	public int Accessors;

	//[Params(100, 1_000)]
	[Params(1_000)]
	public int KeysCount;

	[Params(1, 10)]
	//[Params(10)]
	public int Rounds;

	private List<string> Keys = null!;
	private TimeSpan CacheDuration = TimeSpan.FromDays(10);
	private IServiceProvider ServiceProvider = null!;

	private FusionCache _FusionCache = null!;
	private FusionCache _FusionCacheInnerCacheLocker = null!;
	private CacheStack _CacheTower = null!;
	private IEasyCachingProvider _EasyCaching = null!;
	private CachingService _LazyCache = null!;
	private HybridCache _HybridCache = null!;

	[GlobalSetup]
	public void Setup()
	{
		// SETUP KEYS
		Keys = [];
		for (int i = 0; i < KeysCount; i++)
		{
			var key = Guid.NewGuid().ToString("N") + "-" + i.ToString();
			Keys.Add(key);
		}

		// SETUP DI
		var builder = Host.CreateDefaultBuilder();
		builder.ConfigureServices(services =>
		{
			services.AddEasyCaching(options => { options.UseInMemory("default"); });
			services.AddHybridCache(options =>
			{
				options.DefaultEntryOptions = new HybridCacheEntryOptions
				{
					Expiration = CacheDuration
				};
			});
		});
		var host = builder.Build();

		ServiceProvider = host.Services;

		// SETUP CACHES
		_FusionCache = new FusionCache(new FusionCacheOptions { DefaultEntryOptions = new FusionCacheEntryOptions(CacheDuration) });
		_FusionCacheInnerCacheLocker = new FusionCache(new FusionCacheOptions { DefaultEntryOptions = new FusionCacheEntryOptions(CacheDuration), DisableTagging = true }, memoryLocker: new InnerCacheMemoryLocker());
		_CacheTower = new CacheStack(null, new CacheStackOptions([new MemoryCacheLayer()]) { Extensions = [new AutoCleanupExtension(TimeSpan.FromMinutes(5))] });
		_EasyCaching = ServiceProvider.GetRequiredService<IEasyCachingProviderFactory>().GetCachingProvider("default");
		_LazyCache = new CachingService(new MemoryCacheProvider(new MemoryCache(new MemoryCacheOptions())));
		_LazyCache.DefaultCachePolicy = new CacheDefaults { DefaultCacheDurationSeconds = (int)(CacheDuration.TotalSeconds) };
		_HybridCache = ServiceProvider.GetRequiredService<HybridCache>();
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_FusionCache.Dispose();
		_FusionCacheInnerCacheLocker.Dispose();
		_CacheTower.DisposeAsync().AsTask().Wait();
	}

	[Benchmark(Baseline = true)]
	public async Task FusionCache()
	{
		for (int i = 0; i < Rounds; i++)
		{
			var tasks = new ConcurrentBag<Task>();

			Parallel.ForEach(Keys, key =>
			{
				Parallel.For(0, Accessors, _ =>
				{
					var t = _FusionCache.GetOrSetAsync<SamplePayload>(
						key,
						async (ctx, ct) =>
						{
							await Task.Delay(FactoryDurationMs).ConfigureAwait(false);
							return new SamplePayload();
						},
						default,
						null,
						null,
						default
					);
					tasks.Add(t.AsTask());
				});
			});

			await Task.WhenAll(tasks).ConfigureAwait(false);
		}
	}

	[Benchmark]
	public async Task FusionCache_InnerCacheLocker()
	{
		for (int i = 0; i < Rounds; i++)
		{
			var tasks = new ConcurrentBag<Task>();

			Parallel.ForEach(Keys, key =>
			{
				Parallel.For(0, Accessors, _ =>
				{
					var t = _FusionCacheInnerCacheLocker.GetOrSetAsync<SamplePayload>(
						key,
						async (ctx, ct) =>
						{
							await Task.Delay(FactoryDurationMs).ConfigureAwait(false);
							return new SamplePayload();
						},
						default,
						null,
						null,
						default
					);
					tasks.Add(t.AsTask());
				});
			});

			await Task.WhenAll(tasks).ConfigureAwait(false);
		}
	}

	[Benchmark]
	public async Task CacheTower()
	{
		var cacheSettings = new CacheSettings(CacheDuration, CacheDuration);

		for (int i = 0; i < Rounds; i++)
		{
			var tasks = new ConcurrentBag<Task>();

			Parallel.ForEach(Keys, key =>
			{
				Parallel.For(0, Accessors, _ =>
				{
					var t = _CacheTower.GetOrSetAsync<SamplePayload>(
						key,
						async (old) =>
						{
							await Task.Delay(FactoryDurationMs).ConfigureAwait(false);
							return new SamplePayload();
						},
						cacheSettings
					);
					tasks.Add(t.AsTask());
				});
			});

			await Task.WhenAll(tasks).ConfigureAwait(false);
		}
	}

	[Benchmark]
	public async Task EasyCaching()
	{
		for (int i = 0; i < Rounds; i++)
		{
			var tasks = new ConcurrentBag<Task>();

			Parallel.ForEach(Keys, key =>
			{
				Parallel.For(0, Accessors, _ =>
				{
					var t = _EasyCaching.GetAsync<SamplePayload>(
						key,
						async () =>
						{
							await Task.Delay(FactoryDurationMs).ConfigureAwait(false);
							return new SamplePayload();
						},
						CacheDuration
					);
					tasks.Add(t);
				});
			});

			await Task.WhenAll(tasks).ConfigureAwait(false);
		}
	}

	[Benchmark]
	public async Task LazyCache()
	{
		for (int i = 0; i < Rounds; i++)
		{
			var tasks = new ConcurrentBag<Task>();

			Parallel.ForEach(Keys, key =>
			{
				Parallel.For(0, Accessors, _ =>
				{
					var t = _LazyCache.GetOrAddAsync<SamplePayload>(
						key,
						async () =>
						{
							await Task.Delay(FactoryDurationMs).ConfigureAwait(false);
							return new SamplePayload();
						}
					);
					tasks.Add(t);
				});
			});

			await Task.WhenAll(tasks).ConfigureAwait(false);
		}
	}

	[Benchmark]
	public async Task HybridCache()
	{
		for (int i = 0; i < Rounds; i++)
		{
			var tasks = new ConcurrentBag<Task>();

			Parallel.ForEach(Keys, key =>
			{
				Parallel.For(0, Accessors, _ =>
				{
					var t = _HybridCache.GetOrCreateAsync<SamplePayload>(
						key,
						async _ =>
						{
							await Task.Delay(FactoryDurationMs).ConfigureAwait(false);
							return new SamplePayload();
						}
					);
					tasks.Add(t.AsTask());
				});
			});

			await Task.WhenAll(tasks).ConfigureAwait(false);
		}
	}
}
