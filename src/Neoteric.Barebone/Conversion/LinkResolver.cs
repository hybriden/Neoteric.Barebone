using EPiServer;
using EPiServer.Core;
using EPiServer.Web;
using EPiServer.Web.Routing;

namespace Neoteric.Barebone.Conversion;

/// <summary>Resolves the URLs of content the visitor may see, remembering them for the rest of the request.</summary>
internal sealed class LinkResolver(
    IContentLoader contentLoader,
    IUrlResolver urlResolver,
    IContentVisibility visibility,
    CmsBridge cms)
{
    // Sized for an ordinary page, which spares most requests from growing them step by step.
    private readonly Dictionary<ContentReference, string?> _urls = new(16);
    private readonly Dictionary<string, string?> _storedUrls = new(16);

    public string? Resolve(ContentReference? reference)
    {
        if (ContentReference.IsNullOrEmpty(reference))
            return null;

        if (!_urls.TryGetValue(reference!, out var url))
        {
            url = contentLoader.TryGet<IContent>(reference, out var content) && visibility.IsVisible(content)
                ? NullIfEmpty(urlResolver.GetUrl(reference, null, new UrlResolverArguments()))
                : null;
            _urls.Add(reference!, url);
        }

        return url;
    }

    /// <summary>
    /// Resolves a URL as stored by the CMS. Permanent links are checked and mapped, keeping query and fragment;
    /// anything else is not the CMS's to judge and is passed through.
    /// </summary>
    public string? Resolve(string? storedUrl)
    {
        if (string.IsNullOrWhiteSpace(storedUrl))
            return null;

        var target = PermanentLinkUtility.GetGuid(storedUrl);
        if (target == Guid.Empty)
            return storedUrl.StartsWith('~') ? cms.ToAbsolute(storedUrl) : storedUrl;

        if (!_storedUrls.TryGetValue(storedUrl, out var url))
        {
            url = contentLoader.TryGet<IContent>(target, out var content) && visibility.IsVisible(content)
                ? NullIfEmpty(urlResolver.GetUrl(new UrlBuilder(storedUrl), new UrlResolverArguments()))
                : null;
            _storedUrls.Add(storedUrl, url);
        }

        return url;
    }

    private static string? NullIfEmpty(string? url) => string.IsNullOrEmpty(url) ? null : url;
}
