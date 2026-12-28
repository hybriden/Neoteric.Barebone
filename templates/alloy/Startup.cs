using Alloy.Mvc._1.Models.Pages;
#if (cms12)
using EPiServer.Cms.Shell;
#endif
using EPiServer.Cms.Shell.UI;
using EPiServer.Cms.UI.AspNetIdentity;
using EPiServer.Data;
#if (!cms12)
using EPiServer.DependencyInjection;
#endif
using EPiServer.Scheduler;
using EPiServer.Web;
using EPiServer.Web.Routing;
using Neoteric.Barebone;
using Neoteric.Barebone.Node;

namespace Alloy.Mvc._1;

public class Startup(IWebHostEnvironment environment)
{
    /// <summary>The widths an editor can give a block. ClientApp/src/parts/Area.tsx has the styles for them.</summary>
    private static readonly string[] Widths = ["full", "wide", "half", "narrow"];

    public void ConfigureServices(IServiceCollection services)
    {
        services
            .AddCmsAspNetIdentity<ApplicationUser>()
            .AddCms()
            // While developing, the first user is created at /Util/Register.
            .AddAdminUserRegistration(options => options.Behavior = environment.IsDevelopment()
                ? RegisterAdminUserBehaviors.Enabled | RegisterAdminUserBehaviors.LocalRequestsOnly | RegisterAdminUserBehaviors.SingleUserOnly
                : RegisterAdminUserBehaviors.Disabled)
            .AddEmbeddedLocalization<Startup>();

        services.Configure<DisplayOptions>(options =>
        {
            foreach (var width in Widths)
                options.Add(width, $"/displayoptions/{width}", width, string.Empty, $"epi-icon__layout--{width}");
        });

        services.AddBarebone(options =>
        {
            // The component for a page in a content area. For one of its own, add the type here, and a teaser in Props/Pages.cs.
            var byName = options.TeaserName;
            options.TeaserName = type =>
                type.IsAssignableTo(typeof(ContactPage)) ? "ContactTeaser"
                : type.IsAssignableTo(typeof(SitePageData)) ? "PageTeaser"
                : byName(type);
            options.AddTypeScriptModel<Controllers.BlockPreview>();

            if (environment.IsDevelopment())
                options.Assets.DevServer = "http://localhost:5173";
        });

        services.AddBareboneNode(options =>
        {
            options.Entry = "ClientApp/dist/entry-server.js";

            if (environment.IsDevelopment())
            {
                options.Entry = "ClientApp/ssr.dev.mjs"; // Renders your source, and serves it to the browser.
                options.Processes = 1;
                options.RenderTimeout = TimeSpan.FromMinutes(1);
            }
        });

        if (environment.IsDevelopment())
        {
            services.Configure<DataAccessOptions>(options => options.CreateDatabaseSchema = options.UpdateDatabaseSchema = true);
            services.Configure<SchedulerOptions>(options => options.Enabled = false);
        }
    }

    public void Configure(IApplicationBuilder app)
    {
        if (environment.IsDevelopment())
            app.UseDeveloperExceptionPage();

        app.UseStaticFiles();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseEndpoints(endpoints => endpoints.MapContent());
    }
}
