using FusionCacheTests.Stuff;
using StackExchange.Redis;
using Xunit;
using ZiggyCreatures.Caching.Fusion.Backplane;
using ZiggyCreatures.Caching.Fusion.Backplane.StackExchangeRedis;

namespace FusionCacheTests;

public class RedisBackplaneTests
	: AbstractTests
{
	private const string ChannelName = "MyCache.Backplane";

	public RedisBackplaneTests(ITestOutputHelper output)
		: base(output, "MyCache:")
	{
	}

	private RedisBackplane CreateBackplane(IConnectionMultiplexer multiplexer)
	{
		return new RedisBackplane(
			new RedisBackplaneOptions { ConnectionMultiplexerFactory = () => Task.FromResult(multiplexer) },
			logger: CreateXUnitLogger<RedisBackplane>()
		);
	}

	private static BackplaneSubscriptionOptions CreateSubscriptionOptions(Action<BackplaneMessage> onMessage)
	{
		return new BackplaneSubscriptionOptions(
			"MyCache",
			"local",
			ChannelName,
			_ => { },
			onMessage,
			_ => default,
			message =>
			{
				onMessage(message);
				return default;
			}
		);
	}

	private static void DeliverMessage(FakeRedisConnection connection)
	{
		var message = BackplaneMessage.CreateForEntrySet("remote", "foo", DateTimeOffset.UtcNow.Ticks);
		connection.Deliver(RedisChannel.Literal(ChannelName), BackplaneMessage.ToByteArray(message));
	}

	// THE SAME BackplaneSubscriptionOptions INSTANCE IS NEVER REUSED BY FUSIONCACHE WHEN RETRYING, SO THE TESTS DO THE SAME
	[Theory]
	[InlineData(1)]
	[InlineData(3)]
	public async Task ReceivesMessagesOnceWhenRedisWasDownWhileSubscribingAsync(int subscribeAttempts)
	{
		var (multiplexer, connection) = FakeRedisConnection.CreateDisconnected();
		var backplane = CreateBackplane(multiplexer);
		var received = 0;

		for (var i = 0; i < subscribeAttempts; i++)
		{
			await Assert.ThrowsAnyAsync<Exception>(async () => await backplane.SubscribeAsync(CreateSubscriptionOptions(_ => Interlocked.Increment(ref received))));
		}

		connection.Connect();
		DeliverMessage(connection);
		SpinWait.SpinUntil(() => Volatile.Read(ref received) > 0, TimeSpan.FromSeconds(5));
		// GIVE POTENTIAL DUPLICATES THE TIME TO ARRIVE
		await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);

		Assert.Equal(1, Volatile.Read(ref received));
	}

	[Theory]
	[InlineData(1)]
	[InlineData(3)]
	public void ReceivesMessagesOnceWhenRedisWasDownWhileSubscribing(int subscribeAttempts)
	{
		var (multiplexer, connection) = FakeRedisConnection.CreateDisconnected();
		var backplane = CreateBackplane(multiplexer);
		var received = 0;

		for (var i = 0; i < subscribeAttempts; i++)
		{
			Assert.ThrowsAny<Exception>(() => backplane.Subscribe(CreateSubscriptionOptions(_ => Interlocked.Increment(ref received))));
		}

		connection.Connect();
		DeliverMessage(connection);
		SpinWait.SpinUntil(() => Volatile.Read(ref received) > 0, TimeSpan.FromSeconds(5));
		// GIVE POTENTIAL DUPLICATES THE TIME TO ARRIVE
		Thread.Sleep(TimeSpan.FromMilliseconds(300));

		Assert.Equal(1, Volatile.Read(ref received));
	}
}
