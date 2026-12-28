#nullable enable
using Alloy.Mvc._1.Business;
using Alloy.Mvc._1.Models.Pages;
using EPiServer.Data;
using EPiServer.Framework.Localization;
using EPiServer.SpecializedProperties;
using EPiServer.Web.Mvc.Html;
using EPiServer.Web.Routing;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Neoteric.Barebone;

namespace Alloy.Mvc._1.Props;

/// <summary>What goes around every page. Components get it as <c>context</c>.</summary>
public record Site(
    Url Logotype,
    string? LogotypeTitle,
    string HomeUrl,
    IReadOnlyList<MenuItem> Menu,
    IReadOnlyList<MenuItem> SubMenu,
    IReadOnlyList<Breadcrumb> Breadcrumbs,
    IReadOnlyList<FooterColumn> Footer,
    UserLink User,
    string? ReadOnlyMessage);

/// <param name="Children">Only there for the page being shown and those above it.</param>
public record MenuItem(string Name, string Url, bool Selected, IReadOnlyList<MenuItem> Children);

/// <param name="Url">Not there for a page that cannot be visited, or that is being shown.</param>
public record Breadcrumb(string Name, string? Url);

/// <param name="Property">The property on the start page that has the links.</param>
public record FooterColumn(string Heading, string Property, LinkItemCollection Links);

public record UserLink(string Text, string Url);

public class SiteSource(
    IContentLoader loader,
    IUrlResolver urls,
    IDatabaseMode database,
    IHttpContextAccessor http,
    IOptionsMonitor<CookieAuthenticationOptions> cookies,
    LocalizationService localization) : PageContext<Site>
{
    public override ValueTask<Site?> CreateAsync(PageData page, CancellationToken cancellationToken)
    {
        // An editor may be looking at another version of the start page than the published one.
        var start = page as StartPage ?? loader.Get<StartPage>(ContentReference.StartPage);

        // From just below the start page and down to this one.
        var path = loader.GetAncestors(page.ContentLink)
            .OfType<PageData>()
            .TakeWhile(ancestor => !ancestor.ContentLink.CompareToIgnoreWorkID(ContentReference.StartPage))
            .Reverse()
            .Append(page)
            .Where(item => item is not StartPage)
            .ToList();

        return new(new Site(
            start.SiteLogotype.Url,
            start.SiteLogotype.Title,
            urls.GetUrl(ContentReference.StartPage),
            Menu(ContentReference.StartPage, path, levels: 1),
            path.Count > 0 ? Menu(path[0].ContentLink, path, levels: int.MaxValue) : [],
            [new(start.Name, urls.GetUrl(ContentReference.StartPage)), .. path.Select(item => new Breadcrumb(
                item.Name, item != page && item.HasTemplate() ? urls.GetUrl(item.ContentLink) : null))],
            [
                new(Text("/footer/products"), nameof(StartPage.ProductPageLinks), start.ProductPageLinks),
                new(Text("/footer/company"), nameof(StartPage.CompanyInformationPageLinks), start.CompanyInformationPageLinks),
                new(Text("/footer/news"), nameof(StartPage.NewsPageLinks), start.NewsPageLinks),
                new(Text("/footer/customerzone"), nameof(StartPage.CustomerZonePageLinks), start.CustomerZonePageLinks)
            ],
            User(page),
            database.DatabaseMode == DatabaseMode.ReadOnly ? Text("/Readonly/Message") : null));
    }

    private List<MenuItem> Menu(ContentReference parent, List<PageData> path, int levels) =>
        [.. loader.GetChildren<PageData>(parent)
            .FilterForDisplay(requirePageTemplate: true, requireVisibleInMenu: true)
            .Select(page =>
            {
                var selected = path.Exists(item => item.ContentLink.CompareToIgnoreWorkID(page.ContentLink));
                return new MenuItem(
                    page.Name,
                    urls.GetUrl(page.ContentLink),
                    selected,
                    selected && levels > 1 ? Menu(page.ContentLink, path, levels - 1) : []);
            })];

    private UserLink User(PageData page)
    {
        var url = urls.GetUrl(page.ContentLink);

        return http.HttpContext?.User.Identity?.IsAuthenticated == true
            ? new(Text("/footer/logout"), $"{url}Logout/")
            : new(Text("/footer/login"), $"{cookies.Get(IdentityConstants.ApplicationScheme).LoginPath}?ReturnUrl={url}");
    }

    private string Text(string key) => localization.GetString(key);
}
