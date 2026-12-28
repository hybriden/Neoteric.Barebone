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
    string LogotypeTitle,
    string HomeUrl,
    IReadOnlyList<MenuItem> Menu,
    IReadOnlyList<MenuItem> SubMenu,
    IReadOnlyList<Breadcrumb> Breadcrumbs,
    IReadOnlyList<FooterColumn> Footer,
    UserLink? User,
    string? ReadOnlyMessage);

/// <param name="Target">Where the link opens, if an editor has chosen something else than the same window.</param>
/// <param name="Children">Only there for the page being shown and those above it.</param>
public record MenuItem(string Name, string Url, string? Target, bool Selected, IReadOnlyList<MenuItem> Children);

/// <param name="Url">Not there for a page that cannot be visited, or that is being shown.</param>
public record Breadcrumb(string Name, string? Url);

/// <param name="Property">The property on the start page that has the links.</param>
public record FooterColumn(string Heading, string Property, LinkItemCollection Links);

/// <summary>Where to sign in, or out.</summary>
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

        // From just below the start page and down to this one. The CMS gives the ancestors in their first language, so they are
        // loaded again in the language of the page.
        var above = loader.GetAncestors(page.ContentLink)
            .Select(ancestor => ancestor.ContentLink)
            .TakeWhile(link => !link.CompareToIgnoreWorkID(ContentReference.StartPage) && !link.CompareToIgnoreWorkID(ContentReference.RootPage))
            .Reverse();
        var path = loader.GetItems(above, new LoaderOptions { LanguageLoaderOption.FallbackWithMaster(page.Language) })
            .OfType<PageData>()
            .Append(page)
            .Where(item => item is not StartPage)
            .ToList();

        // The visitor may not be allowed to see all of them.
        var visible = path.SkipLast(1).FilterForDisplay().Concat(path.TakeLast(1));

        return new(new Site(
            start.SiteLogotype.Url,
            string.IsNullOrEmpty(start.SiteLogotype.Title) ? start.Name : start.SiteLogotype.Title,
            urls.GetUrl(ContentReference.StartPage),
            Menu(ContentReference.StartPage, path, levels: 1),
            path.Count > 0 ? Menu(path[0].ContentLink, path, levels: int.MaxValue) : [],
            [new(start.Name, urls.GetUrl(ContentReference.StartPage)), .. visible.Select(item => new Breadcrumb(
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
                    page.LinkTarget(),
                    selected,
                    selected && levels > 1 ? Menu(page.ContentLink, path, levels - 1) : []);
            })];

    private UserLink? User(PageData page)
    {
        var url = (urls.GetUrl(page.ContentLink) ?? "/").Split('?')[0];

        if (http.HttpContext?.User.Identity?.IsAuthenticated == true)
            return new(Text("/footer/logout"), $"{url.TrimEnd('/')}/Logout/");

        return database.DatabaseMode == DatabaseMode.ReadOnly
            ? null // Signing in writes to the database.
            : new(Text("/footer/login"), $"{cookies.Get(IdentityConstants.ApplicationScheme).LoginPath}?ReturnUrl={Uri.EscapeDataString(url)}");
    }

    private string Text(string key) => localization.GetString(key);
}
