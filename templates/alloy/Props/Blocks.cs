#nullable enable
using Alloy.Mvc._1.Business;
using Alloy.Mvc._1.Helpers;
using Alloy.Mvc._1.Models.Blocks;
using Alloy.Mvc._1.Models.Media;
using Alloy.Mvc._1.Models.Pages;
using EPiServer.Filters;
using EPiServer.Framework.Localization;
using Neoteric.Barebone;

namespace Alloy.Mvc._1.Props;

// What the components need besides the properties of a block.

public record ListedPage(string Name, string? Url, string? Target, string? Image, string[] Themes, string? Published, string? Text);

public class ListedPages(ContentLocator locator, IContentLoader loader) : PropsExtension<PageListBlock, IReadOnlyList<ListedPage>>
{
    public override string Name => "pages";

    public override IReadOnlyList<ListedPage> GetValue(PageListBlock block, PropsScope scope)
    {
        var pages = new PageDataCollection(Find(block).FilterForDisplay());
        new FilterSort(block.SortOrder).Sort(pages);

        return [.. pages.Take(block.Count > 0 ? block.Count : int.MaxValue).Select(page => new ListedPage(
            page.Name,
            scope.UrlTo(page.ContentLink),
            page.LinkTarget(),
            scope.UrlTo((page as SitePageData)?.PageImage),
            page.GetThemeCssClassNames(),
            page.StartPublish?.ToString("d MMMM yyyy", scope.Language),
            (page as SitePageData)?.TeaserText))];
    }

    private IEnumerable<PageData> Find(PageListBlock block)
    {
        if (ContentReference.IsNullOrEmpty(block.Root))
            return [];

        var type = block.PageTypeFilter?.ID;
        var pages = (block.Recursive, type) switch
        {
            (true, { } id) => locator.FindPagesByPageType(block.Root, true, id),
            (true, null) => locator.GetAll<PageData>(block.Root),
            _ => loader.GetChildren<PageData>(block.Root).Where(page => type is null || page.ContentTypeID == type)
        };

        return block.CategoryFilter is { IsEmpty: false } categories
            ? pages.Where(page => page.Category?.Intersect(categories).Any() == true)
            : pages;
    }
}

public record Contact(string Name, string? Phone, string? Email, string PhoneLabel, string EmailLabel);

public class ContactOfBlock(IContentLoader loader, LocalizationService localization) : PropsExtension<ContactBlock, Contact>
{
    public override string Name => "contact";

    public override Contact? GetValue(ContactBlock block, PropsScope scope) =>
        !ContentReference.IsNullOrEmpty(block.ContactPageLink)
        && loader.TryGet<ContactPage>(block.ContactPageLink, out var page)
        && new[] { page }.FilterForDisplay().Any() // Published, and the visitor may see it.
            ? new(page.Name, page.Phone, page.Email, localization.GetString("/contact/phone"), localization.GetString("/contact/email"))
            : null;
}

public class ImageName : PropsExtension<ImageFile, string>
{
    public override string Name => "name";

    public override string GetValue(ImageFile image, PropsScope scope) => image.Name;
}
