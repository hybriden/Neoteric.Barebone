using EPiServer;
using EPiServer.Core;
using EPiServer.Framework.Web;
using EPiServer.Security;
using EPiServer.Web;

namespace Neoteric.Barebone.Conversion;

/// <summary>
/// Shows content that is published, readable by the visitor, outside the recycle bin and, unless it is media,
/// has a template to render it.
/// </summary>
internal sealed class ContentVisibility(
    IContentLoader contentLoader,
    IPublishedStateAssessor publishedState,
    IContentAccessEvaluator access,
    IPrincipalAccessor principal,
    ITemplateResolver templates) : IContentVisibility
{
    // Links on a page tend to share parents, so the walk up the tree is only done once for each.
    private readonly Dictionary<ContentReference, bool> _trashedParents = [];

    public bool IsVisible(IContent content) =>
        !content.IsDeleted
        && publishedState.IsPublished(content, PublishedStateCondition.None)
        && access.HasAccess(content, principal.Principal, AccessLevel.Read)
        && (content is IContentMedia || templates.HasTemplate(content, TemplateTypeCategories.Request, (string?)null))
        && !IsTrashed(content.ParentLink);

    private bool IsTrashed(ContentReference? parent)
    {
        if (ContentReference.IsNullOrEmpty(parent) || ContentReference.IsNullOrEmpty(ContentReference.WasteBasket))
            return false;

        if (!_trashedParents.TryGetValue(parent!, out var trashed))
        {
            trashed = IsWasteBasket(parent!)
                || contentLoader.GetAncestors(parent!).Any(ancestor => IsWasteBasket(ancestor.ContentLink));
            _trashedParents.Add(parent!, trashed);
        }

        return trashed;
    }

    private static bool IsWasteBasket(ContentReference reference) =>
        reference.CompareToIgnoreWorkID(ContentReference.WasteBasket);
}
