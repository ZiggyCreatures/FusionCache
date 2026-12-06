using Xunit;
using ZiggyCreatures.Caching.Fusion;

namespace FusionCacheTests;

public class AllocationTests
{
	private const string Key = "foo";
	private const string Value = "bar";
	private const int WarmupCalls = 100;
	private const int MeasuredCalls = 1000;

	private static FusionCache CreateCacheWithEntry()
	{
		var cache = new FusionCache(new FusionCacheOptions());
		cache.Set(Key, Value);
		return cache;
	}

	// THE WARMUP ABSORBS ONE-TIME COSTS (JIT, STATIC INITIALIZATION) THAT ARE NOT PER CALL
	private static long MeasureAllocatedBytes(FusionCache cache, Action<FusionCache> call)
	{
		for (var i = 0; i < WarmupCalls; i++)
			call(cache);

		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < MeasuredCalls; i++)
			call(cache);

		return GC.GetAllocatedBytesForCurrentThread() - before;
	}

	// A HIT COMPLETES SYNCHRONOUSLY: MEASURING ON ONE THREAD IS VALID ONLY WHILE THAT HOLDS, SO IT IS ASSERTED
	private static void AssertCompletedSynchronously(ValueTask<string> task)
	{
		Assert.True(task.IsCompletedSuccessfully);
		_ = task.Result;
	}

	// DEBUG BUILDS COMPILE ASYNC STATE MACHINES AS CLASSES, SO EVERY ASYNC CALL ALLOCATES THERE
	private static void SkipAsyncInDebugBuilds()
	{
#if DEBUG
		Assert.Skip("Async allocation tests run only in Release builds");
#endif
	}

	[Fact]
	public void GetOrSetHitDoesNotAllocate()
	{
		using var cache = CreateCacheWithEntry();

		Assert.Equal(0, MeasureAllocatedBytes(cache, static c => c.GetOrSet<string>(Key, static (_, _) => Value)));
	}

	[Fact]
	public void GetOrSetWithDefaultValueHitDoesNotAllocate()
	{
		using var cache = CreateCacheWithEntry();

		Assert.Equal(0, MeasureAllocatedBytes(cache, static c => c.GetOrSet(Key, Value)));
	}

	[Fact]
	public void GetOrSetHitDoesNotAllocateAsync()
	{
		SkipAsyncInDebugBuilds();
		using var cache = CreateCacheWithEntry();

		Assert.Equal(0, MeasureAllocatedBytes(cache, static c => AssertCompletedSynchronously(c.GetOrSetAsync<string>(Key, static (_, _) => Task.FromResult(Value)))));
	}

	[Fact]
	public void GetOrSetWithDefaultValueHitDoesNotAllocateAsync()
	{
		SkipAsyncInDebugBuilds();
		using var cache = CreateCacheWithEntry();

		Assert.Equal(0, MeasureAllocatedBytes(cache, static c => AssertCompletedSynchronously(c.GetOrSetAsync(Key, Value))));
	}
}
