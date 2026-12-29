using EPiServer.Core;
using EPiServer.Core.Html.StringParsing;
using EPiServer.DataAbstraction;
using EPiServer.Framework.Localization;
using EPiServer.Security;
using EPiServer.Web;

#pragma warning disable CA1822 // Not every member needs a service in every version.

namespace Neoteric.Barebone.Conversion;

/// <summary>What has to be done differently in each version of the CMS. This is for CMS 13.</summary>
/// <remarks>
/// The CMS no longer filters anything by itself. <c>ContentArea.FilteredItems</c> is still there, but returns every item.
/// </remarks>
internal sealed class CmsBridge(
    IPrincipalAccessor principal,
    IContentAccessEvaluator access,
    LocalizationService localization,
    IEnumerable<IContentAreaItemsRenderingFilter> itemFilters,
    IEnumerable<IStringFragmentRenderingFilter> fragmentFilters)
{
    /// <summary>Gets the items the visitor may see, after access rights and personalization.</summary>
    public IEnumerable<ContentAreaItem> VisibleItems(ContentArea area, ContextMode mode)
    {
        var items = new List<ContentAreaItem>(area.Items);
        foreach (var filter in itemFilters)
            Complete(filter.FilterAsync(items, principal.Principal, mode));

        return items;
    }

    /// <summary>Gets the parts of a text the visitor may see, after access rights and personalization.</summary>
    public IList<IStringFragment> VisibleFragments(StringFragmentCollection fragments)
    {
        var visible = new List<IStringFragment>(fragments);
        foreach (var filter in fragmentFilters)
            Complete(filter.FilterAsync(visible, principal.Principal));

        return visible;
    }

    /// <summary>Whether the visitor may read a block. One without an identity of its own belongs to what it is in.</summary>
    public bool MayRead(IContentData? block) =>
        block is not IContent content || access.HasAccess(content, principal.Principal, AccessLevel.Read);

    /// <summary>Whether an editor has chosen who gets to see a block in a text.</summary>
    public static bool IsForAudience(ContentFragment fragment) => fragment.RoleIdentities?.Any() == true;

    public string? DescriptionOf(Category category) => localization.GetCategoryDescription(category);

    public string ToAbsolute(string path) => VirtualPathUtilityEx.ToAbsoluteOrSame(path);

    /// <summary>The CMS's own filters never wait for anything. Should another one do so, this waits, as the CMS does.</summary>
    private static void Complete(ValueTask filtering)
    {
        if (filtering.IsCompleted)
            filtering.GetAwaiter().GetResult();
        else
            filtering.AsTask().GetAwaiter().GetResult();
    }
}
