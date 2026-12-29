using EPiServer;
using EPiServer.Applications;
using EPiServer.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Neoteric.Barebone;

/// <summary>For a site that is moving to a front end of its own, one content type at a time.</summary>
public static class FrontEndPreviewExtensions
{
    /// <summary>
    /// Shows editors some of the content in another application than the one it belongs to. Two applications cannot share a start page, and
    /// editors cannot choose between them, so without this, every page of the site is previewed in the site itself. Call it after
    /// <c>AddCms</c>.
    /// </summary>
    /// <param name="services">The services of the site.</param>
    /// <param name="application">The API ID of the headless application in the CMS, such as <c>frontend</c>.</param>
    /// <param name="hasMoved">Whether the front end has a component for this content type.</param>
    public static IServiceCollection AddFrontEndPreview(this IServiceCollection services, string application, Func<Type, bool> hasMoved)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(application);
        ArgumentNullException.ThrowIfNull(hasMoved);

        var original = services.LastOrDefault(service => service.ServiceType == typeof(IApplicationPreviewResolver) && !service.IsKeyedService)
            ?? throw new InvalidOperationException($"Call {nameof(AddFrontEndPreview)} after AddCms.");

        return services.AddSingleton<IApplicationPreviewResolver>(provider => new FrontEndPreviewResolver(
            Create(original, provider), provider.GetRequiredService<IContentLoader>(), application, hasMoved));
    }

    private static IApplicationPreviewResolver Create(ServiceDescriptor service, IServiceProvider provider) =>
        (IApplicationPreviewResolver)(service.ImplementationInstance
            ?? service.ImplementationFactory?.Invoke(provider)
            ?? ActivatorUtilities.CreateInstance(provider, service.ImplementationType!));
}

/// <summary>Puts the preview from one application first, for the content types that have moved to it.</summary>
internal sealed class FrontEndPreviewResolver(IApplicationPreviewResolver inner, IContentLoader content, string application, Func<Type, bool> hasMoved)
    : IApplicationPreviewResolver
{
    public async Task<IEnumerable<ApplicationPreview>> GetPreviewsAsync(
        ContentReference contentReference, ApplicationPreviewContext context, CancellationToken cancellationToken = default)
    {
        var previews = await inner.GetPreviewsAsync(contentReference, context, cancellationToken).ConfigureAwait(false);
        return content.TryGet<IContent>(contentReference, out var item) && hasMoved(item.GetOriginalType())
            ? [.. previews
                .Select(preview => IsFrontEnd(preview) ? preview with { Relevance = ApplicationPreviewRelevance.MatchesApplication } : preview)
                .OrderByDescending(IsFrontEnd)]
            : previews;
    }

    public Task<IReadOnlyDictionary<UrlFormatKey, string>> GetPreviewableTypesAsync(CancellationToken cancellationToken = default) =>
        inner.GetPreviewableTypesAsync(cancellationToken);

    /// <summary>One without a URL has been turned off in the CMS.</summary>
    private bool IsFrontEnd(ApplicationPreview preview) => !string.IsNullOrEmpty(preview.Url) && string.Equals(preview.ApplicationName, application, StringComparison.OrdinalIgnoreCase);
}
