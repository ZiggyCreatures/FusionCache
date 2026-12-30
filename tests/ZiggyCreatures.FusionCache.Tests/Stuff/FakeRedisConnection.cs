using System.Reflection;
using StackExchange.Redis;

namespace FusionCacheTests.Stuff;

/// <summary>
/// A fake Redis connection that starts disconnected, to test what happens when Redis is not available at startup.
/// <br/>
/// Like the real client, a subscribe made while disconnected throws but keeps its handler registered, and every registered handler starts receiving messages as soon as the connection is up.
/// </summary>
public class FakeRedisConnection
	: DispatchProxy
{
	private readonly object _lock = new();
	private readonly List<Action<RedisChannel, RedisValue>> _handlers = [];
	private volatile bool _isConnected;
	private ISubscriber? _subscriber;

	public static (IConnectionMultiplexer Multiplexer, FakeRedisConnection Connection) CreateDisconnected()
	{
		var multiplexer = Create<IConnectionMultiplexer, FakeRedisConnection>();
		var connection = (FakeRedisConnection)(object)multiplexer;

		var subscriber = Create<ISubscriber, FakeRedisSubscriber>();
		((FakeRedisSubscriber)(object)subscriber).Connection = connection;
		connection._subscriber = subscriber;

		return (multiplexer, connection);
	}

	public void Connect()
	{
		_isConnected = true;
	}

	public void Deliver(RedisChannel channel, RedisValue message)
	{
		Action<RedisChannel, RedisValue>[] handlers;
		lock (_lock)
		{
			handlers = [.. _handlers];
		}

		foreach (var handler in handlers)
		{
			handler(channel, message);
		}
	}

	private void Subscribe(Action<RedisChannel, RedisValue> handler)
	{
		lock (_lock)
		{
			_handlers.Add(handler);
		}

		if (_isConnected == false)
			throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "The fake Redis is not connected");
	}

	protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
	{
		return targetMethod!.Name switch
		{
			"get_IsConnected" => _isConnected,
			nameof(IConnectionMultiplexer.GetSubscriber) => _subscriber,
			"add_ConnectionRestored" or "remove_ConnectionRestored" => null,
			_ => throw new NotSupportedException(targetMethod.Name)
		};
	}

	public class FakeRedisSubscriber
		: DispatchProxy
	{
		public FakeRedisConnection? Connection { get; set; }

		protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
		{
			switch (targetMethod!.Name)
			{
				case nameof(ISubscriber.Subscribe):
					Connection!.Subscribe((Action<RedisChannel, RedisValue>)args![1]!);
					return null;
				case nameof(ISubscriber.SubscribeAsync):
					try
					{
						Connection!.Subscribe((Action<RedisChannel, RedisValue>)args![1]!);
						return Task.CompletedTask;
					}
					catch (RedisConnectionException exc)
					{
						return Task.FromException(exc);
					}
				case nameof(ISubscriber.Unsubscribe):
					return null;
				default:
					throw new NotSupportedException(targetMethod.Name);
			}
		}
	}
}
