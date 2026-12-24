using Xunit;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Internals.Memory;
using ZiggyCreatures.Caching.Fusion.Internals.Distributed;

namespace FusionCacheTests;

public class EagerRefreshThresholdTests
{
	[Fact]
	public void EagerExpirationShouldRemainConsistentAcrossCacheLayers()
	{
		// ARRANGE
		var options = new FusionCacheEntryOptions
		{
			Duration = TimeSpan.FromHours(1),
			MemoryCacheDuration = TimeSpan.FromMinutes(10),
			DistributedCacheDuration = TimeSpan.FromHours(1),
			EagerRefreshThreshold = 0.8f
		};

		var timestamp = DateTimeOffset.UtcNow.UtcTicks;

		var expectedEagerExpiration = timestamp
			+ (long)(options.DistributedCacheDuration.Value.Ticks
				* options.EagerRefreshThreshold.Value);

		// ACT: Create L1 entry
		var memoryEntry = FusionCacheMemoryEntry<int>.CreateFromOptions(
			value: 42,
			serializedValue: null,
			timestamp: timestamp,
			tags: null,
			options: options,
			isStale: false,
			lastModifiedTimestamp: null,
			etag: null,
			shouldUseDistributedCache: true
		);

		// ACT: L1 -> L2
		var distributedEntry = FusionCacheDistributedEntry<int>
			.CreateFromOtherEntry(memoryEntry, options);

		// ACT: L2 -> L1
		var restoredMemoryEntry = FusionCacheMemoryEntry<int>
			.CreateFromOtherEntry(distributedEntry, options);

		// ASSERT
		Assert.Equal(
			expectedEagerExpiration,
			memoryEntry.Metadata!.EagerExpirationTimestamp
		);

		Assert.Equal(
			expectedEagerExpiration,
			distributedEntry.Metadata!.EagerExpirationTimestamp
		);

		Assert.Equal(
			expectedEagerExpiration,
			restoredMemoryEntry.Metadata!.EagerExpirationTimestamp
		);
	}


	[Fact]
	public void EagerExpirationShouldUseMemoryDurationWhenDistributedCacheIsNotUsed()
	{
		// ARRANGE
		var options = new FusionCacheEntryOptions
		{
			Duration = TimeSpan.FromHours(1),
			MemoryCacheDuration = TimeSpan.FromMinutes(10),
			DistributedCacheDuration = TimeSpan.FromHours(1),
			EagerRefreshThreshold = 0.8f
		};

		// ACT
		var memoryEntry = FusionCacheMemoryEntry<int>.CreateFromOptions(
			value: 42,
			serializedValue: null,
			timestamp: null,
			tags: null,
			options: options,
			isStale: false,
			lastModifiedTimestamp: null,
			etag: null,
			shouldUseDistributedCache: false
		);

		var expectedEagerExpiration = memoryEntry.Timestamp
			+ (long)(options.MemoryCacheDuration.Value.Ticks
				* options.EagerRefreshThreshold.Value);

		// ASSERT
		Assert.Equal(
			expectedEagerExpiration,
			memoryEntry.Metadata!.EagerExpirationTimestamp
		);
	}

	[Fact]
	public void EagerExpirationShouldRemainNullWhenEagerRefreshIsDisabled()
	{
		// ARRANGE
		var options = new FusionCacheEntryOptions
		{
			Duration = TimeSpan.FromHours(1),
			MemoryCacheDuration = TimeSpan.FromMinutes(10),
			DistributedCacheDuration = TimeSpan.FromHours(1),
			EagerRefreshThreshold = null
		};

		// ACT
		var memoryEntry = FusionCacheMemoryEntry<int>.CreateFromOptions(
			value: 42,
			serializedValue: null,
			timestamp: null,
			tags: null,
			options: options,
			isStale: false,
			lastModifiedTimestamp: null,
			etag: null,
			shouldUseDistributedCache: true
		);

		var distributedEntry = FusionCacheDistributedEntry<int>
			.CreateFromOtherEntry(memoryEntry, options);

		var restoredMemoryEntry = FusionCacheMemoryEntry<int>
			.CreateFromOtherEntry(distributedEntry, options);

		// ASSERT
		Assert.Null(memoryEntry.Metadata?.EagerExpirationTimestamp);
		Assert.Null(distributedEntry.Metadata?.EagerExpirationTimestamp);
		Assert.Null(restoredMemoryEntry.Metadata?.EagerExpirationTimestamp);
	}

	[Fact]
	public void EagerExpirationShouldBeNullForStaleEntries()
	{
		// ARRANGE
		var options = new FusionCacheEntryOptions
		{
			Duration = TimeSpan.FromHours(1),
			MemoryCacheDuration = TimeSpan.FromMinutes(10),
			DistributedCacheDuration = TimeSpan.FromHours(1),
			EagerRefreshThreshold = 0.8f,
			IsFailSafeEnabled = true
		};

		// ACT
		var memoryEntry = FusionCacheMemoryEntry<int>.CreateFromOptions(
			value: 42,
			serializedValue: null,
			timestamp: null,
			tags: null,
			options: options,
			isStale: true,
			lastModifiedTimestamp: null,
			etag: null,
			shouldUseDistributedCache: false
		);

		// ASSERT
		Assert.NotNull(memoryEntry.Metadata);
		Assert.Null(memoryEntry.Metadata!.EagerExpirationTimestamp);
	}
}
