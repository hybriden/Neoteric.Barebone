#nullable enable
using System.Globalization;
using EPiServer.Framework.DataAnnotations;
using EPiServer.Framework.Localization;
using EPiServer.Framework.Web;
using EPiServer.Framework.Web.Mvc;
using EPiServer.Web;
using EPiServer.Web.Mvc;
using Microsoft.AspNetCore.Mvc;
using Neoteric.Barebone;

namespace Alloy.Mvc._1.Controllers;

public record BlockPreview(IReadOnlyList<string> Headings, ContentArea Blocks);

/// <summary>Shows a block by itself when an editor opens it, once for each of the widths it can have.</summary>
[TemplateDescriptor(
    Inherited = true,
    TemplateTypeCategory = TemplateTypeCategories.MvcController,
    Tags = [RenderingTags.Preview, RenderingTags.Edit],
    AvailableWithoutTag = false)]
[RequireClientResources] // Connects the preview to the editor.
[VisitorGroupImpersonation]
public class BlockPreviewController(IViewFactory views, DisplayOptions widths, LocalizationService localization)
    : Controller, IRenderTemplate<BlockData>
{
    public IActionResult Index(IContent currentContent)
    {
        var headings = new List<string>();
        var blocks = new ContentArea();

        foreach (var width in widths)
        {
            headings.Add(string.Format(CultureInfo.CurrentCulture, localization.GetString("/preview/heading"), currentContent.Name, localization.GetString(width.Name)));
            blocks.Items.Add(new ContentAreaItem
            {
                ContentLink = currentContent.ContentLink,
#if (cms12)
                RenderSettings = new Dictionary<string, object> { ["data-epi-content-display-option"] = width.Id }
#else
                RenderSettings = new Dictionary<string, string> { ["data-epi-content-display-option"] = width.Id }
#endif
            });
        }

        return View("~/Views/BlockPreview.cshtml", views.Create("BlockPreview", new BlockPreview(headings, blocks)));
    }
}
