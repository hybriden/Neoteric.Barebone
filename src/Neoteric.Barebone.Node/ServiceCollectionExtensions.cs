using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Neoteric.Barebone.Node;

/// <summary>Registers the Node renderer.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Renders React components on the server, in Node.</summary>
    /// <param name="services">The services to add to.</param>
    /// <param name="configure">Sets at least <see cref="NodeOptions.Entry"/>.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddBareboneNode(this IServiceCollection services, Action<NodeOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new NodeOptions();
        configure(options);
        options.Validate();

        services.TryAddSingleton(options);
        services.TryAddSingleton<NodePool>();
        services.TryAddSingleton<IReactServerRenderer, NodeRenderer>();
        services.AddHostedService(provider => provider.GetRequiredService<NodePool>());

        return services;
    }
}
