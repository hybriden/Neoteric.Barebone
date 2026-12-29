using EPiServer.Core;
using EPiServer.Core.Html.StringParsing;
using EPiServer.DataAbstraction;
using EPiServer.Security;
using EPiServer.Web;

#pragma warning disable CA1822, IDE0060 // Not every member needs a service, or all it is given, in every version.

namespace Neoteric.Barebone.Conversion;

/// <summary>What has to be done differently in each version of the CMS. This is for CMS 12.</summary>
internal sealed class CmsBridge(IPrincipalAccessor principal, IVirtualPathResolver virtualPaths)
{
    /// <summary>Gets the items the visitor may see, after access rights and personalization.</summary>
    public IEnumerable<ContentAreaItem> VisibleItems(ContentArea area, ContextMode mode) => area.FilteredItems;

    /// <summary>Gets the parts of a text the visitor may see, after access rights and personalization.</summary>
    public IList<IStringFragment> VisibleFragments(StringFragmentCollection fragments)
    {
        // Only securable fragments are subject to it, and most texts have none.
        for (var i = 0; i < fragments.Count; i++)
        {
            if (fragments[i] is ISecurable)
                return fragments.GetFilteredFragments(principal.Principal);
        }

        return fragments;
    }

    /// <summary>Whether an editor has chosen who gets to see a block in a text.</summary>
    public static bool IsForAudience(ContentFragment fragment) => (fragment.GetSecurityDescriptor() as IRoleSecurityDescriptor)?.RoleIdentities?.Any() == true;

    public string? DescriptionOf(Category category) => category.LocalizedDescription;

    public string ToAbsolute(string path) => virtualPaths.ToAbsoluteOrSame(path);
}
