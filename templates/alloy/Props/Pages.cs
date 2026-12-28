#nullable enable
using Alloy.Mvc._1.Business;
using Alloy.Mvc._1.Helpers;
using Alloy.Mvc._1.Models.Pages;
using EPiServer.Framework.Localization;
using EPiServer.Web.Mvc.Html;
using Neoteric.Barebone;

namespace Alloy.Mvc._1.Props;

// What the components need besides the properties of a page.

public class PageName : PropsExtension<SitePageData, string>
{
    public override string Name => "name";

    public override string GetValue(SitePageData page, PropsScope scope) => page.Name;
}

public class PageThemes : PropsExtension<SitePageData, string[]>
{
    public override string Name => "themes";

    public override string[] GetValue(SitePageData page, PropsScope scope) => page.GetThemeCssClassNames();
}

public record SearchForm(string? Query, string Button, string Message);

/// <summary>Alloy comes without a search service. This is the place to ask yours, and to return what it finds.</summary>
public class SearchFormOfPage(IHttpContextAccessor http, LocalizationService localization) : PropsExtension<SearchPage, SearchForm>
{
    public override string Name => "form";

    public override SearchForm GetValue(SearchPage page, PropsScope scope) => new(
        http.HttpContext?.Request.Query["q"],
        localization.GetString("/searchpagetemplate/searchbutton"),
        localization.GetString("/searchpagetemplate/disabled"));
}

public record PageTeaserProps(string PageType, string Name, string? Text, string? Image, bool HasTemplate, string? Target);

public class SitePageTeaser : PageTeaser<SitePageData, PageTeaserProps>
{
    public override PageTeaserProps Create(SitePageData page, PropsScope scope) => new(
        page.GetOriginalType().Name, page.Name, page.TeaserText, scope.UrlTo(page.PageImage), page.HasTemplate(), page.LinkTarget());
}

public record ContactTeaserProps(string PageType, string Name, string? Text, string? Image, string? Email, string? Phone);

public class ContactPageTeaser : PageTeaser<ContactPage, ContactTeaserProps>
{
    public override ContactTeaserProps Create(ContactPage page, PropsScope scope) => new(
        page.GetOriginalType().Name, page.Name, page.TeaserText, scope.UrlTo(page.PageImage), page.Email, page.Phone);
}
