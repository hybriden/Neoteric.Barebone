using System.Globalization;
using EPiServer;
using EPiServer.Applications;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Web;
using EPiServer.Web.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Neoteric.Barebone.Graph.Documents;

namespace Neoteric.Barebone.Graph.Cms;

/// <summary>Where an item is, in all the ways Graph says it.</summary>
/// <param name="Default">The address to use: the page itself, or what it is a shortcut to.</param>
/// <param name="Hierarchical">The address by its place in the tree.</param>
/// <param name="Internal">The item in the CMS.</param>
/// <param name="Graph">The item in Graph.</param>
/// <param name="Base">The scheme and host.</param>
/// <param name="Type">What kind of address it is.</param>
/// <param name="Application">The site it belongs to.</param>
internal sealed record Address(string? Default, string? Hierarchical = null, string? Internal = null, string? Graph = null, string? Base = null, string Type = "EXTERNAL", string? Application = null)
{
    public Node ToNode() => new("ContentUrl")
    {
        ["type"] = Type,
        ["default"] = Default,
        ["hierarchical"] = Hierarchical,
        ["internal"] = Internal,
        ["graph"] = Graph,
        ["base"] = Base,
    };
}

/// <summary>Works out the address of content, and of links to it.</summary>
internal sealed class Addresses(IUrlResolver urlResolver, IContentLoader contentLoader, IContentTypeRepository contentTypes, IApplicationResolver applications, IPermanentLinkMapper permanentLinks)
{
    private static readonly Uri Anywhere = new("cms://nowhere");

    private static readonly VirtualPathArguments PublicPath = new() { ContextMode = ContextMode.Default, ForceHierarchical = true, ValidateTemplate = false };

    /// <summary>A link from an editor: to the site's own content, or to anywhere else.</summary>
    public Address Of(string url, string language, ISet<Guid> linksTo)
    {
        var key = PermanentLinkUtility.GetGuid(url);
        if (key == Guid.Empty || !Uri.TryCreate(Anywhere, url, out var parsed))
        {
            return new Address(url);
        }
        linksTo.Add(key);
        var query = QueryHelpers.ParseQuery(parsed.Query);
        query.Remove(RoutingConstants.LanguageQueryParameter, out var ownLanguage);
        query.Remove(RoutingConstants.RemainingPathParameter, out var remaining);
        if (ownLanguage.Count > 0)
        {
            language = ownLanguage.ToString();
        }
        if (permanentLinks.Find(key)?.ContentReference is not { } link || ContentReference.IsNullOrEmpty(link))
        {
            return new Address(Internal(key, language, 0), Type: "INTERNAL");
        }

        var address = Of(link, key, language);
        return address with { Default = Extend(address.Default), Hierarchical = Extend(address.Hierarchical) };

        string? Extend(string? target)
        {
            if (target is null)
            {
                return null;
            }
            if (remaining.Count > 0)
            {
                target = $"{target.TrimEnd('/')}/{remaining.ToString().TrimStart('/')}";
            }
            if (query.Count > 0)
            {
                target = QueryHelpers.AddQueryString(target, query);
            }
            return target.Contains('#', StringComparison.Ordinal) ? target : target + parsed.Fragment;
        }
    }

    public Address Of(ContentReference link, Guid key, string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var internalAddress = Internal(key, language, link.WorkID);
        if (!contentLoader.TryGet<IContent>(link.ToReferenceWithoutVersion(), [LanguageLoaderOption.FallbackWithMaster(culture)], out var content))
        {
            return new Address(null, null, internalAddress, null, Type: "INTERNAL");
        }

        var graph = $"graph://cms/{contentTypes.Load(content.ContentTypeID)?.Name}/{key:N}";
        var isMedia = content is IContentMedia;
        var path = content is IRoutable ? urlResolver.GetUrl(link, language, PublicPath) : null;
        var (application, host) = Host(content.ContentLink, culture, isMedia, fallbackToDefault: path is not null);
        if (path is null)
        {
            return new Address(null, null, internalAddress, graph, Origin(host), "INTERNAL", application);
        }

        var hierarchical = Relative(path);
        var address = new Address(hierarchical, hierarchical, internalAddress, graph, Origin(host), "HIERARCHICAL", application);
        return content switch
        {
            IContentMedia when host is not null => address with { Default = Origin(host) + hierarchical },
            PageData page => Shortcut(address, page),
            _ => address,
        };
    }

    /// <summary>A page can send its visitors somewhere else.</summary>
    private Address Shortcut(Address address, PageData page)
    {
        switch (page.LinkType)
        {
            case PageShortcutType.Inactive:
                return address with { Default = "", Type = "INACTIVE" };
            case PageShortcutType.External when !string.IsNullOrEmpty(page.StaticLinkURL) && !PointsToItself(page):
                return address with { Default = page.StaticLinkURL, Type = "EXTERNAL", Base = Uri.TryCreate(page.StaticLinkURL, UriKind.Absolute, out var elsewhere) ? elsewhere.GetLeftPart(UriPartial.Authority) : address.Base };
            case PageShortcutType.Shortcut when page["PageShortcutLink"] is ContentReference target && !ContentReference.IsNullOrEmpty(target) && !page.ContentLink.CompareToIgnoreWorkID(target)
                && permanentLinks.Find(target) is { } map && urlResolver.GetUrl(target, page.Language.Name, PublicPath) is { Length: > 0 } path:
                var isMedia = contentLoader.TryGet<IContent>(map.ContentReference, out var content) && content is IContentMedia;
                var (_, host) = Host(target, page.Language, isMedia, fallbackToDefault: true);
                return address with { Default = isMedia ? Origin(host) + Relative(path) : Relative(path), Type = "SHORTCUT", Base = Origin(host) ?? address.Base };
            default:
                return string.IsNullOrWhiteSpace(page.ExternalURL) ? address : address with { Default = "/" + page.ExternalURL.TrimStart('/'), Type = "SIMPLE" };
        }
    }

    private static bool PointsToItself(PageData page) => PermanentLinkUtility.GetGuid(page.StaticLinkURL) == page.ContentGuid;

    private (string? Application, ApplicationHost? Host) Host(ContentReference link, CultureInfo language, bool isMedia, bool fallbackToDefault)
    {
        var application = applications.GetByContent(link, fallbackToDefault || isMedia);
        if (application is not IRoutableApplication routable)
        {
            return (null, null);
        }
        var host = isMedia ? routable.Hosts.FirstOfType(ApplicationHostType.Media) : null;
        var ofLanguage = routable.GetHosts(language).ToList();
        host ??= ofLanguage.FirstOfType(ApplicationHostType.Primary) ?? ofLanguage.FirstOfType(ApplicationHostType.Default);
        var ofAny = routable.GetHosts().ToList();
        host ??= ofAny.FirstOfType(ApplicationHostType.Primary) ?? ofAny.FirstOfType(ApplicationHostType.Default);
        return (application.Name, host);
    }

    private static string? Origin(ApplicationHost? host) => host?.Url?.GetComponents(UriComponents.SchemeAndServer, UriFormat.Unescaped);

    private static string Relative(string url) => Uri.TryCreate(url, UriKind.Absolute, out var absolute) && !absolute.IsFile ? absolute.PathAndQuery + absolute.Fragment : url;

    private static string Internal(Guid key, string language, int version)
    {
        var address = $"cms://content/{key:N}";
        if (language.Length > 0)
        {
            address += $"?loc={language}";
        }
        return version == 0 ? address : string.Create(CultureInfo.InvariantCulture, $"{address}{(language.Length > 0 ? '&' : '?')}ver={version}");
    }
}
