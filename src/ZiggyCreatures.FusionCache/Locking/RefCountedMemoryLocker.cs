using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.ObjectPool;
using ZiggyCreatures.Caching.Fusion.Internals;

namespace ZiggyCreatures.Caching.Fusion.Locking;

/// <summary>
/// An implementation of <see cref="IFusionCacheMemoryLocker"/> that internally uses a pool of semaphores to minimize allocations and a reference-counted approach.
/// </summary>
internal sealed class RefCountedMemoryLocker
	: IFusionCacheMemoryLocker
{
	private sealed class Entry
	{
		// VERY NEGATIVE ON PURPOSE: LATE OPTIMISTIC INCREMENTS ON A RETIRED ENTRY KEEP IT NEGATIVE
		private const int Retired = int.MinValue;

		// HOLDERS + WAITERS, OR NEGATIVE WHEN RETIRED
		private int _users = 1;

		public Entry(SemaphoreSlim semaphore)
		{
			Semaphore = semaphore;
		}

		public SemaphoreSlim Semaphore { get; }

		// SUCCEEDS ONLY IF THE ENTRY IS NOT RETIRED
		public bool TryEnter()
		{
			if (Interlocked.Increment(ref _users) > 0)
				return true;

			// RETIRED: UNDO THE OPTIMISTIC INCREMENT
			Interlocked.Decrement(ref _users);
			return false;
		}

		// TRUE ONLY FOR THE SINGLE CALLER THAT LEFT LAST AND MANAGED TO RETIRE THE ENTRY
		public bool TryLeaveAndRetire()
		{
			return
				Interlocked.Decrement(ref _users) == 0
				&& Interlocked.CompareExchange(ref _users, Retired, 0) == 0;
		}
	}

	private sealed class SemaphorePolicy : PooledObjectPolicy<SemaphoreSlim>
	{
		public override SemaphoreSlim Create()
		{
			return new SemaphoreSlim(1, 1);
		}

		// SAFETY NET: A SEMAPHORE THAT IS NOT FULLY RELEASED NEVER GOES BACK TO THE POOL
		public override bool Return(SemaphoreSlim semaphore)
		{
			return semaphore.CurrentCount == 1;
		}
	}

	private readonly ConcurrentDictionary<string, Entry> _entries = [];
	private readonly ObjectPool<SemaphoreSlim> _pool;

	/// <summary>
	/// Initializes a new instance of the <see cref="RefCountedMemoryLocker"/> class.
	/// </summary>
	/// <param name="maxPooledSemaphores">The maximum number of semaphores in the pool.</param>
	public RefCountedMemoryLocker(int maxPooledSemaphores = 4_096)
	{
		_pool = new DefaultObjectPool<SemaphoreSlim>(new SemaphorePolicy(), maxPooledSemaphores);
	}

	public int Count
	{
		get { return _entries.Count; }
	}

	private Entry Enter(string key)
	{
		while (true)
		{
			if (_entries.TryGetValue(key, out var existing))
			{
				if (existing.TryEnter())
					return existing;

				// THE ENTRY WAS RETIRED: HELP REMOVING IT, THEN RETRY WITH A FRESH LOOKUP
				_entries.TryRemove(key, existing);
				continue;
			}

			// THE NEW ENTRY STARTS WITH ONE USER (THE CALLER), SO IT CANNOT BE RETIRED BEFORE WE USE IT
			var created = new Entry(_pool.Get());
			if (_entries.TryAdd(key, created))
				return created;

			// LOST THE RACE TO ANOTHER THREAD: THE ENTRY WAS NEVER VISIBLE, SO GIVE THE SEMAPHORE BACK
			_pool.Return(created.Semaphore);
		}
	}

	private void Leave(string key, Entry entry)
	{
		if (!entry.TryLeaveAndRetire())
			return;

		_entries.TryRemove(key, entry);
		_pool.Return(entry.Semaphore);
	}

	/// <inheritdoc/>
	public async ValueTask<object?> AcquireLockAsync(string cacheName, string cacheInstanceId, string operationId, string key, TimeSpan timeout, ILogger? logger, CancellationToken token)
	{
		CheckDisposed();

		var entry = Enter(key);
		var acquired = false;
		try
		{
			acquired = await entry.Semaphore.WaitAsync(timeout, token).ConfigureAwait(false);
			return acquired ? entry : null;
		}
		finally
		{
			// TIMEOUT OR CANCELLATION: THE SEMAPHORE WAS NEVER HELD, SO ONLY LEAVE THE ENTRY
			if (!acquired)
				Leave(key, entry);
		}
	}

	/// <inheritdoc/>
	public object? AcquireLock(string cacheName, string cacheInstanceId, string operationId, string key, TimeSpan timeout, ILogger? logger, CancellationToken token)
	{
		CheckDisposed();

		var entry = Enter(key);
		var acquired = false;
		try
		{
			acquired = entry.Semaphore.Wait(timeout, token);
			return acquired ? entry : null;
		}
		finally
		{
			// TIMEOUT OR CANCELLATION: THE SEMAPHORE WAS NEVER HELD, SO ONLY LEAVE THE ENTRY
			if (!acquired)
				Leave(key, entry);
		}
	}

	/// <inheritdoc/>
	public void ReleaseLock(string cacheName, string cacheInstanceId, string operationId, string key, object? lockObj, ILogger? logger)
	{
		CheckDisposed();

		if (lockObj is not Entry entry)
			return;

		// ALWAYS RELEASE THE SEMAPHORE BEFORE LEAVING THE ENTRY
		entry.Semaphore.Release();
		Leave(key, entry);
	}

	private void CheckDisposed()
	{
		if (_disposedValue)
			throw new ObjectDisposedException(nameof(RefCountedMemoryLocker));
	}

	// IDISPOSABLE
	private bool _disposedValue;

	/// <inheritdoc/>
	public void Dispose()
	{
		if (_disposedValue)
		{
			return;
		}

		_disposedValue = true;
	}
}