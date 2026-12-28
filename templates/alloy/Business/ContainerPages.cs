using Alloy.Mvc._1.Business.Rendering;
using EPiServer.Framework;
using EPiServer.Framework.Initialization;
using EPiServer.Web;

namespace Alloy.Mvc._1.Business;

/// <summary>Tells the CMS that container pages cannot be visited, so that nothing links to them.</summary>
[ModuleDependency(typeof(EPiServer.Web.InitializationModule))]
public class ContainerPages : IInitializableModule
{
    public void Initialize(InitializationEngine context) =>
        context.Services.GetRequiredService<ITemplateResolverEvents>().TemplateResolved += OnTemplateResolved;

    public void Uninitialize(InitializationEngine context) =>
        context.Services.GetRequiredService<ITemplateResolverEvents>().TemplateResolved -= OnTemplateResolved;

    private static void OnTemplateResolved(object sender, TemplateResolverEventArgs args)
    {
        if (args.ItemToRender is IContainerPage && args.SelectedTemplate?.TemplateType == typeof(Controllers.PageController))
            args.SelectedTemplate = null;
    }
}
