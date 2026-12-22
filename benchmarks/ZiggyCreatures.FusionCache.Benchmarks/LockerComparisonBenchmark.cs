using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using ZiggyCreatures.Caching.Fusion.Locking;
using ZiggyCreatures.Caching.Fusion.Locking.AsyncKeyed;

namespace ZiggyCreatures.Caching.Fusion.Benchmarks;

[MemoryDiagnoser]
[Config(typeof(Config))]
public class LockerComparisonBenchmark
{
	private class Config : ManualConfig
	{
		public Config()
		{
			AddColumn(StatisticColumn.P95);
			AddDiagnoser(MemoryDiagnoser.Default);
			AddJob(Job.Default.WithToolchain(InProcessEmitToolchain.Instance));
			WithSummaryStyle(BenchmarkDotNet.Reports.SummaryStyle.Default.WithMaxParameterColumnWidth(50));
		}
	}


	[ParamsSource(nameof(Configurations))]
	public (int NumberOfLocks, int Contention) Setting { get; set; }
	public (int NumberOfLocks, int Contention)[] Configurations { get; } =
	[
		(200, 100),
		(200, 10_000),
		(10_000, 100)
	];

	[Params(0, 1, 5)]
	public int GuidReversals { get; set; }

	private InnerCacheMemoryLocker _InnerCacheMemoryLocker = null!;
	private ParallelQuery<Task> _InnerCacheMemoryLockerTasks = null!;

	private RefCountedMemoryLocker _RefCountedMemoryLocker = null!;
	private ParallelQuery<Task> _RefCountedMemoryLockerTasks = null!;

	private AsyncKeyedMemoryLocker _AsyncKeyedMemoryLocker = null!;
	private ParallelQuery<Task> _AsyncKeyedMemoryLockerTasks = null!;

	private StripedAsyncKeyedMemoryLocker _StripedAsyncKeyedMemoryLocker = null!;
	private ParallelQuery<Task> _StripedAsyncKeyedMemoryLockerTasks = null!;

	private const int StandardPoolSize = 210;
	private const int StripedPoolSize = 8440;

	[GlobalSetup]
	public void Setup()
	{
		_InnerCacheMemoryLocker = new InnerCacheMemoryLocker(StandardPoolSize);
		_RefCountedMemoryLocker = new RefCountedMemoryLocker();
		_AsyncKeyedMemoryLocker = new AsyncKeyedMemoryLocker(new AsyncKeyedLock.AsyncKeyedLockOptions(poolSize: StandardPoolSize, poolInitialFill: StandardPoolSize));
		_StripedAsyncKeyedMemoryLocker = new StripedAsyncKeyedMemoryLocker(StripedPoolSize);
	}

	[IterationSetup]
	public void IterationSetup()
	{
		List<int> _shuffledIntegerList = [.. Enumerable.Range(0, Setting.Contention * Setting.NumberOfLocks)];
		Shuffle(_shuffledIntegerList);

		_InnerCacheMemoryLockerTasks = _shuffledIntegerList
			.Select(async i =>
			{
				var key = (i % Setting.NumberOfLocks).ToString();

				var mylock = await _InnerCacheMemoryLocker.AcquireLockAsync(null!, null!, null!, key, TimeSpan.FromSeconds(5), null, default).ConfigureAwait(false);
				Operation();
				_InnerCacheMemoryLocker.ReleaseLock(null!, null!, null!, key, mylock, null);
			}).ToList().AsParallel();

		_RefCountedMemoryLockerTasks = _shuffledIntegerList
			.Select(async i =>
			{
				var key = (i % Setting.NumberOfLocks).ToString();

				var mylock = await _RefCountedMemoryLocker.AcquireLockAsync(null!, null!, null!, key, TimeSpan.FromSeconds(5), null, default).ConfigureAwait(false);
				Operation();
				_RefCountedMemoryLocker.ReleaseLock(null!, null!, null!, key, mylock, null);
			}).ToList().AsParallel();

		_AsyncKeyedMemoryLockerTasks = _shuffledIntegerList
			.Select(async i =>
			{
				var key = (i % Setting.NumberOfLocks).ToString();

				var mylock = await _AsyncKeyedMemoryLocker.AcquireLockAsync(null!, null!, null!, key, TimeSpan.FromSeconds(5), null, default).ConfigureAwait(false);
				Operation();
				_AsyncKeyedMemoryLocker.ReleaseLock(null!, null!, null!, key, mylock, null);
			}).ToList().AsParallel();

		_StripedAsyncKeyedMemoryLockerTasks = _shuffledIntegerList
			.Select(async i =>
			{
				var key = (i % Setting.NumberOfLocks).ToString();

				var mylock = await _StripedAsyncKeyedMemoryLocker.AcquireLockAsync(null!, null!, null!, key, TimeSpan.FromSeconds(5), null, default).ConfigureAwait(false);
				Operation();
				_StripedAsyncKeyedMemoryLocker.ReleaseLock(null!, null!, null!, key, mylock, null);
			}).ToList().AsParallel();
	}

	private async Task RunTests(ParallelQuery<Task> tasks)
	{
		await Task.WhenAll(tasks).ConfigureAwait(false);
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_InnerCacheMemoryLocker.Dispose();
		_RefCountedMemoryLocker.Dispose();
		_AsyncKeyedMemoryLocker.Dispose();
		_StripedAsyncKeyedMemoryLocker.Dispose();
	}

	[IterationCleanup]
	public void CleanupMemoryLockers()
	{
		_InnerCacheMemoryLockerTasks = null!;
		_RefCountedMemoryLockerTasks = null!;
		_AsyncKeyedMemoryLockerTasks = null!;
		_StripedAsyncKeyedMemoryLockerTasks = null!;
	}

	private static void Shuffle<T>(IList<T> list)
	{
		int n = list.Count;
		while (n > 1)
		{
			n--;
			int k = Random.Shared.Next(n + 1);
			T value = list[k];
			list[k] = list[n];
			list[n] = value;
		}
	}

	private void Operation()
	{
		for (int i = 0; i < GuidReversals; i++)
		{
			Guid guid = Guid.NewGuid();
			var guidString = guid.ToString();
			guidString = guidString.Reverse().ToString();
#pragma warning disable CS8602 // Dereference of a possibly null reference.
			if (guidString.Length != 53)
			{
				throw new Exception($"Not 53 but {guidString?.Length}");
			}
#pragma warning restore CS8602 // Dereference of a possibly null reference.
		}
	}

	[Benchmark(Baseline = true)]
	public async Task TestLockOldStandard()
	{
		await RunTests(_InnerCacheMemoryLockerTasks).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task TestLockRefCounted()
	{
		await RunTests(_RefCountedMemoryLockerTasks).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task TestLockAsyncKeyedLock()
	{
		await RunTests(_AsyncKeyedMemoryLockerTasks).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task TestLockStripedAsyncKeyedLock()
	{
		await RunTests(_StripedAsyncKeyedMemoryLockerTasks).ConfigureAwait(false);
	}
}
