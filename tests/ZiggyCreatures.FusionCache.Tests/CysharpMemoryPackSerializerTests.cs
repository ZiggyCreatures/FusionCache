using MemoryPack;
using Xunit;
using ZiggyCreatures.Caching.Fusion.Serialization.CysharpMemoryPack;

namespace FusionCacheTests;

public class CysharpMemoryPackSerializerTests
{
	private sealed class Inner
	{
		public string? Text { get; init; }
	}

	private sealed class Envelope
	{
		public string? Head { get; init; }
		public Inner? Payload { get; init; }
		public string? Tail { get; init; }
	}

	private sealed class InnerFormatter
		: MemoryPackFormatter<Inner>
	{
		public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref Inner? value)
		{
			writer.WriteString(value?.Text);
		}

		public override void Deserialize(ref MemoryPackReader reader, scoped ref Inner? value)
		{
			value = new Inner { Text = reader.ReadString() };
		}
	}

	// SERIALIZES THE PAYLOAD WITH A NESTED TOP-LEVEL CALL, AS A COMPRESSING OR ENCRYPTING FORMATTER WOULD
	private sealed class EnvelopeFormatter
		: MemoryPackFormatter<Envelope>
	{
		public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref Envelope? value)
		{
			writer.WriteString(value!.Head);
			writer.WriteUnmanagedArray(MemoryPackSerializer.Serialize(value.Payload));
			writer.WriteString(value.Tail);
		}

		public override void Deserialize(ref MemoryPackReader reader, scoped ref Envelope? value)
		{
			var head = reader.ReadString();
			var payload = reader.ReadUnmanagedArray<byte>();
			var tail = reader.ReadString();
			value = new Envelope { Head = head, Payload = MemoryPackSerializer.Deserialize<Inner>(payload!), Tail = tail };
		}
	}

	static CysharpMemoryPackSerializerTests()
	{
		MemoryPackFormatterProvider.Register(new InnerFormatter());
		MemoryPackFormatterProvider.Register(new EnvelopeFormatter());
	}

	[Fact]
	public void SerializeSupportsFormattersThatSerializeNestedValues()
	{
		var serializer = new FusionCacheCysharpMemoryPackSerializer();
		var envelope = new Envelope { Head = "head", Payload = new Inner { Text = "payload" }, Tail = "tail" };

		for (var i = 0; i < 3; i++)
		{
			var result = serializer.Deserialize<Envelope>(serializer.Serialize(envelope));

			Assert.NotNull(result);
			Assert.Equal("head", result.Head);
			Assert.Equal("payload", result.Payload?.Text);
			Assert.Equal("tail", result.Tail);
		}
	}
}
