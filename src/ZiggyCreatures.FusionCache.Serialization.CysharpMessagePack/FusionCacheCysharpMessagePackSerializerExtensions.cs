using MessagePack;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Serialization;
using ZiggyCreatures.Caching.Fusion.Serialization.CysharpMessagePack;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Extension methods for setting up FusionCache related services in an <see cref="IServiceCollection" />.
/// </summary>
public static class FusionCacheCysharpMessagePackSerializerExtensions
{
	/// <summary>
	/// Adds an implementation of <see cref="IFusionCacheSerializer"/> based on the famous Cysharp's MessagePack v4.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection" /> to add services to.</param>
	/// <param name="options">The <see cref="MessagePackSerializerOptions"/> to use: if not specified, the contract-less (from MessagePackFormatterFactory.Default.WithContractless()) options will be used.</param>
	/// <returns>The <see cref="IServiceCollection"/> so that additional calls can be chained.</returns>
	public static IServiceCollection AddFusionCacheCysharpMessagePackSerializer(this IServiceCollection services, MessagePackSerializerOptions? options = null)
	{
		if (services is null)
			throw new ArgumentNullException(nameof(services));

		services.TryAddSingleton<IFusionCacheSerializer>(_ => new FusionCacheCysharpMessagePackSerializer(options));

		return services;
	}

	/// <summary>
	/// Adds an <see cref="IFusionCacheSerializer"/> based on the famous Cysharp's MessagePack v4.
	/// </summary>
	/// <param name="builder">The <see cref="IFusionCacheBuilder" /> to add the serializer to.</param>
	/// <param name="options">The <see cref="MessagePackSerializerOptions"/> to use: if not specified, the contract-less (from MessagePackFormatterFactory.Default.WithContractless()) options will be used.</param>
	/// <returns>The <see cref="IFusionCacheBuilder"/> so that additional calls can be chained.</returns>
	public static IFusionCacheBuilder WithCysharpMessagePackSerializer(this IFusionCacheBuilder builder, MessagePackSerializerOptions? options = null)
	{
		if (builder is null)
			throw new ArgumentNullException(nameof(builder));

		return builder
			.WithSerializer(new FusionCacheCysharpMessagePackSerializer(options))
		;
	}
}
