using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.Conversion;

namespace Neoteric.Barebone;

/// <summary>Registers Barebone.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="IViewFactory"/>, along with the extensions, models, teasers and page context found in
    /// <see cref="BareboneOptions.Assemblies"/>.
    /// </summary>
    /// <param name="services">The services to add to.</param>
    /// <param name="configure">Configures the options.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddBarebone(this IServiceCollection services, Action<BareboneOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new BareboneOptions();
        configure?.Invoke(options);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.ServerRenderTimeout, TimeSpan.Zero);

        var scan = new AssemblyScan(options.Assemblies);

        foreach (var extension in scan.Extensions)
            services.TryAddScoped(extension);

        foreach (var model in scan.Models)
            services.TryAddScoped(model);

        foreach (var teaser in scan.Teasers)
            services.TryAddScoped(teaser);

        if (scan.Context is not null)
            services.TryAddScoped(typeof(PageContext), scan.Context);

        services.TryAddSingleton(options);
        services.TryAddSingleton(scan);
        services.TryAddSingleton<BuiltInConverters>();
        services.TryAddSingleton<PropsContracts>();
        services.TryAddSingleton<AssetManifest>();
        services.TryAddScoped<CmsBridge>();
        services.TryAddScoped<LinkResolver>();
        services.TryAddScoped<IContentVisibility, ContentVisibility>();
        services.TryAddScoped<IViewFactory, ViewFactory>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, BareboneStartup>());

        return services;
    }
}
