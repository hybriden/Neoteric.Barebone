using EPiServer.Applications;
using EPiServer.DataAbstraction;
using EPiServer.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using Neoteric.Barebone.Graph.Cms;
using Neoteric.Barebone.Graph.Http;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Resources;

namespace Neoteric.Barebone.Graph;

/// <summary>Turns it on.</summary>
public static class BareboneGraphServiceCollectionExtensions
{
    /// <summary>Lets the site answer Graph queries itself, at <c>/content/v2</c>. Nothing else is needed: point <c>Optimizely:ContentGraph:GatewayAddress</c> at the site to use it, and back to switch.</summary>
    public static IServiceCollection AddBareboneGraph(this IServiceCollection services, Action<BareboneGraphOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<BareboneGraphOptions>().Configure<IConfiguration>((options, configuration) => configuration.GetSection(BareboneGraphOptions.ConfigurationSection).Bind(options));
        if (configure is not null)
        {
            services.Configure(configure);
        }
        if (services.Any(service => service.ServiceType == typeof(GraphIndex)))
        {
            return services;
        }

        services.AddSingleton(provider => provider.GetRequiredService<IOptions<BareboneGraphOptions>>().Value);
        services.AddSingleton<ContentRules>();
        services.AddSingleton<TypeReader>();
        services.AddSingleton<Addresses>();
        services.AddSingleton<RichText>();
        services.AddSingleton<MediaReader>();
        services.AddSingleton<DocumentMapper>();
        services.AddSingleton<VersionRoom>();
        services.AddSingleton<ContentSource>();
        services.AddSingleton<ResourceStore>();
        services.AddHttpClient(WebhookSender.Client, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<WebhookSender>();
        services.AddHostedService(provider => provider.GetRequiredService<WebhookSender>());
        services.AddSingleton<GraphIndex>();
        services.AddSingleton<Authentication>();
        services.AddSingleton<ManagementApi>();
        services.AddSingleton<IBareboneGraph, BareboneGraph>();
        services.AddSingleton<GraphEndpoint>();
        services.AddSingleton<IHttpMessageHandlerBuilderFilter, InProcessFilter>();
        services.AddSingleton<IStartupFilter, GraphStartupFilter>();

        services.AddSingleton<GraphEvents>();
        services.AddHostedService(provider => provider.GetRequiredService<GraphEvents>());
        services.AddCmsEventSubscriber<GraphChanged, GraphEvents>();
        services.AddCmsEventSubscriber<ContentTypeSavedEvent, GraphEvents>();
        services.AddCmsEventSubscriber<ContentTypeBatchSavedEvent, GraphEvents>();
        services.AddCmsEventSubscriber<ContentTypeDeletedEvent, GraphEvents>();
        services.AddCmsEventSubscriber<LanguageBranchSavedEvent, GraphEvents>();
        services.AddCmsEventSubscriber<LanguageBranchDeletedEvent, GraphEvents>();
        services.AddCmsEventSubscriber<ApplicationCreatedEvent, GraphEvents>();
        services.AddCmsEventSubscriber<ApplicationUpdatedEvent, GraphEvents>();
        services.AddCmsEventSubscriber<ApplicationDeletedEvent, GraphEvents>();
        return services;
    }

    /// <summary>Goes first, before the site looks for a page with that address or sends the caller to a login page.</summary>
    private sealed class GraphStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseMiddleware<GraphMiddleware>();
            next(app);
        };
    }
}
