using System.Buffers;
using System.Runtime.CompilerServices;
using MessagePack;

using ZiggyCreatures.Caching.Fusion.Internals;

namespace ZiggyCreatures.Caching.Fusion.Serialization.CysharpMessagePack;

/// <summary>
/// An implementation of <see cref="IFusionCacheSerializer"/> which uses Cysharp's famous MessagePack v4 serializer.
/// </summary>
public class FusionCacheCysharpMessagePackSerializer
	: IBufferFusionCacheSerializer
{
	/// <summary>
	/// The options class for the <see cref="FusionCacheCysharpMessagePackSerializer"/> class.
	/// </summary>
	public class Options
	{
		/// <summary>
		/// The optional <see cref="MessagePackSerializerOptions"/> object to use.
		/// </summary>
		public MessagePackSerializerOptions? SerializerOptions { get; set; }
	}

	/// <summary>
	/// Create a new instance of a <see cref="FusionCacheCysharpMessagePackSerializer"/> object.
	/// </summary>
	/// <param name="options">The <see cref="MessagePackSerializerOptions"/> to use: if not specified, the contract-less (from MessagePackFormatterFactory.Default.WithContractless()) options will be used.</param>
	public FusionCacheCysharpMessagePackSerializer(MessagePackSerializerOptions? options = null)
	{
		// DEFAULTS TO THE CONTRACTLESS RESOLVER
		_serializerOptions = options ?? new MessagePackSerializerOptions(MessagePackFormatterFactory.Default.WithContractless());
	}

	/// <summary>
	/// Create a new instance of a <see cref="FusionCacheCysharpMessagePackSerializer"/> object.
	/// </summary>
	/// <param name="options">The <see cref="Options"/> to use.</param>
	public FusionCacheCysharpMessagePackSerializer(Options? options)
		: this(options?.SerializerOptions)
	{
		// EMPTY
	}

	private readonly MessagePackSerializerOptions _serializerOptions;

	/// <inheritdoc />
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public byte[] Serialize<T>(T? obj)
	{
		using var writer = new ArrayPoolBufferWriter();
		MessagePackSerializer.Serialize(writer, obj, _serializerOptions);
		return writer.ToArray();
	}

	/// <inheritdoc />
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Serialize<T>(T? obj, IBufferWriter<byte> destination)
	{
		MessagePackSerializer.Serialize(destination, obj, _serializerOptions);
	}

	/// <inheritdoc />
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public T? Deserialize<T>(byte[] data)
	{
		return MessagePackSerializer.Deserialize<T?>(data, _serializerOptions);
	}

	/// <inheritdoc />
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public T? Deserialize<T>(in ReadOnlySequence<byte> data)
	{
		return MessagePackSerializer.Deserialize<T?>(data, _serializerOptions);
	}

	/// <inheritdoc />
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public ValueTask<byte[]> SerializeAsync<T>(T? obj, CancellationToken token = default)
	{
		// AVOID AWAITING ON A MEMORY STREAM
		return new ValueTask<byte[]>(Serialize(obj));
	}

	/// <inheritdoc />
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public ValueTask<T?> DeserializeAsync<T>(byte[] data, CancellationToken token = default)
	{
		// AVOID AWAITING ON A MEMORY STREAM
		return new ValueTask<T?>(Deserialize<T>(data));
	}

	/// <inheritdoc />
	public override string ToString() => $"{GetType().Name}";
}
