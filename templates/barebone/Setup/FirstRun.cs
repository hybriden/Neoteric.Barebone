using Company.Site.Content;
#if (!cms12)
using EPiServer.Applications;
#endif
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAccess;
using EPiServer.Framework;
using EPiServer.Framework.Initialization;
using EPiServer.Security;
#if (cms12)
using EPiServer.Web;
#endif

namespace Company.Site.Setup;

/// <summary>Gives a new database a start page to begin with, while developing. Delete this once you have content of your own.</summary>
[InitializableModule]
[ModuleDependency(typeof(EPiServer.Web.InitializationModule))]
public class FirstRun : IInitializableModule
{
    public void Initialize(InitializationEngine context)
    {
#if (cms12)
        var services = context.Locate.Advanced;
#else
        var services = context.Services;
#endif
        if (!services.GetRequiredService<IWebHostEnvironment>().IsDevelopment())
            return;

#if (cms12)
        var sites = services.GetRequiredService<ISiteDefinitionRepository>();
        if (sites.List().Any())
            return;

        sites.Save(new SiteDefinition
        {
            Name = "Company.Site",
            StartPage = CreateStartPage(services.GetRequiredService<IContentRepository>()),
            SiteUrl = new Uri("https://localhost:5000/"),
            Hosts = [new HostDefinition { Name = HostDefinition.WildcardHostName }]
        });
#else
        var applications = services.GetRequiredService<IApplicationRepository>();
        if (applications.List().Any())
            return;

        var site = new InProcessWebsite("site", CreateStartPage(services.GetRequiredService<IContentRepository>()))
        {
            DisplayName = "Company.Site",
            Hosts = { new ApplicationHost("localhost:5000") { PreferredUrlScheme = UrlScheme.Https } }
        };
        applications.SaveAsync(site).GetAwaiter().GetResult();
        applications.MakeDefaultAsync(site, true).GetAwaiter().GetResult();
#endif
    }

    public void Uninitialize(InitializationEngine context) { }

    private static ContentReference CreateStartPage(IContentRepository content)
    {
        var hero = content.GetDefault<HeroBlock>(ContentReference.GlobalBlockFolder);
        ((IContent)hero).Name = "Hero";
        hero.Heading = "It works";
        hero.Text = "This block is a React component. Change ClientApp/src/content/HeroBlock.tsx, and see it here at once.";

        var start = content.GetDefault<StartPage>(ContentReference.RootPage);
        start.Name = "Start";
        start.Heading = "Company.Site";
        start.MainArea = new ContentArea();
        start.MainArea.Items.Add(new ContentAreaItem { ContentLink = Publish((IContent)hero) });
        var startLink = Publish(start);

        var article = content.GetDefault<ArticlePage>(startLink);
        article.Name = "Your first article";
        article.Heading = "Your first article";
#if (cms12)
        article.MainIntro = "Create your user at /Util/Register, and edit this at /episerver/cms.";
#else
        article.MainIntro = "Create your user at /Util/Register, and edit this at /Optimizely/CMS.";
#endif
        article.MainBody = new XhtmlString("<p>Each content type is a C# class and a React component with the same name.</p>");
        var articleLink = Publish(article);

        start = (StartPage)content.Get<StartPage>(startLink).CreateWritableClone();
        start.MainArea!.Items.Add(new ContentAreaItem { ContentLink = articleLink });
        return Publish(start);

        ContentReference Publish(IContent item) => content.Save(item, SaveAction.Publish, AccessLevel.NoAccess).ToReferenceWithoutVersion();
    }
}
