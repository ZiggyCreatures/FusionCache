using FusionCacheTests.Stuff;
using Xunit;
using ZiggyCreatures.Caching.Fusion.Locking;

namespace FusionCacheTests;

public class MemoryLockerTests
	: AbstractTests
{
	public MemoryLockerTests(ITestOutputHelper output)
		: base(output, null)
	{
	}

	[Theory]
	[ClassData(typeof(MemoryLockerTypesClassData))]
	public void MemoryLockerDisposesCorrectly(MemoryLockerType memoryLockerType)
	{
		var locker = TestsUtils.GetMemoryLocker(memoryLockerType);

		var lockObj = locker.AcquireLock("cache", "instance", "op", "key", TimeSpan.FromSeconds(1), null, TestContext.Current.CancellationToken);
		Assert.NotNull(lockObj);
		locker.ReleaseLock("cache", "instance", "op", "key", lockObj, null);

		locker.Dispose();
		// Disposing a second time should be a safe no-op
		locker.Dispose();

		Assert.Throws<ObjectDisposedException>(() =>
		{
			locker.AcquireLock("cache", "instance", "op", "key", TimeSpan.FromSeconds(1), null, TestContext.Current.CancellationToken);
		});
	}

	[Fact]
	public void RefCountedLockerGoesBackToEmpty()
	{
		var keysCount = 100;
		using var locker = new RefCountedMemoryLocker(10);

		List<object?> lockObjects = new List<object?>();

		for (var i = 0; i < keysCount; i++)
		{
			var lockObj = locker.AcquireLock("cache", "instance", "op", $"key-{i}", TimeSpan.FromSeconds(1), null, TestContext.Current.CancellationToken);
			Assert.NotNull(lockObj);
			lockObjects.Add(lockObj);
		}

		for (var i = 0; i < keysCount; i++)
		{
			var lockObj = locker.AcquireLock("cache", "instance", "op", $"key-{i}", TimeSpan.Zero, null, TestContext.Current.CancellationToken);
			Assert.Null(lockObj);
		}

		Assert.Equal(keysCount, locker.Count);

		for (var i = 0; i < keysCount; i++)
		{
			locker.ReleaseLock("cache", "instance", "op", $"key-{i}", lockObjects[i], null);
		}

		Assert.Equal(0, locker.Count);
	}
}
