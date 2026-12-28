using EPiServer.Core;
using EPiServer.Framework.DataAnnotations;
using EPiServer.Framework.Web;
using EPiServer.Web;
using Microsoft.AspNetCore.Mvc;
using Neoteric.Barebone;

namespace Company.Site;

/// <summary>Shows a block by itself when an editor opens it.</summary>
[TemplateDescriptor(
    Inherited = true,
    TemplateTypeCategory = TemplateTypeCategories.MvcController,
    Tags = [RenderingTags.Preview, RenderingTags.Edit],
    AvailableWithoutTag = false)]
public class BlockPreviewController(IViewFactory views) : Controller, IRenderTemplate<BlockData>
{
    public async Task<IActionResult> Index(IContent currentContent)
    {
        ViewData["Title"] = currentContent.Name;
        return View("~/Views/Component.cshtml", await views.CreateAsync(currentContent));
    }
}
