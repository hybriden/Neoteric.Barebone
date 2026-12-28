using Alloy.Mvc._1.Models.Pages;
using EPiServer.Framework.DataAnnotations;
using EPiServer.Shell.Security;
using EPiServer.Web.Mvc;
using EPiServer.Web.Routing;
using Microsoft.AspNetCore.Mvc;

namespace Alloy.Mvc._1.Controllers;

/// <summary>Shows every page, with the component that has the same name as its type.</summary>
[TemplateDescriptor(Inherited = true)]
public class PageController(UISignInManager signInManager, IUrlResolver urls) : PageController<SitePageData>
{
    public IActionResult Index(SitePageData currentPage) => View("~/Views/Page.cshtml", currentPage);

    public async Task<IActionResult> Logout(SitePageData currentPage)
    {
        await signInManager.SignOutAsync();
        return Redirect(urls.GetUrl(currentPage));
    }
}
