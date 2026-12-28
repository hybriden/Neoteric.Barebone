using EPiServer.Core;
using EPiServer.Framework.DataAnnotations;
using EPiServer.Web.Mvc;
using Microsoft.AspNetCore.Mvc;
using Neoteric.Barebone;

namespace Company.Site;

/// <summary>Shows every page, with the component that has the same name as its type.</summary>
[TemplateDescriptor(Inherited = true)]
public class DefaultPageController(IViewFactory views) : PageController<PageData>
{
    public async Task<IActionResult> Index(PageData currentPage)
    {
        ViewData["Title"] = currentPage.Name;
        return View("~/Views/Component.cshtml", await views.CreateAsync(currentPage));
    }
}
