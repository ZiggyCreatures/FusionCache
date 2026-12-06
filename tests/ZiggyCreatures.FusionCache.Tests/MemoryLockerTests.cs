using FusionCacheTests.Stuff;
using Xunit;
using ZiggyCreatures.Caching.Fusion.Locking.AsyncKeyed;

namespace FusionCacheTests;

public class MemoryLockerTests
	: AbstractTests
{
	public MemoryLockerTests(ITestOutputHelper output)
		: base(output, null)
	{
	}

	[Fact]
	public void StripedAsyncKeyedMemoryLockerDisposesUnderlyingLocker()
	{
		var locker = new StripedAsyncKeyedMemoryLocker(numberOfStripes: 16);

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
}
