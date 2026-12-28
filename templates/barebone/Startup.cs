using EPiServer.Cms.Shell;
using EPiServer.Cms.Shell.UI;
using EPiServer.Cms.UI.AspNetIdentity;
using EPiServer.Data;
#if (!cms12)
using EPiServer.DependencyInjection;
#endif
using EPiServer.Scheduler;
using EPiServer.Web.Routing;
using Neoteric.Barebone;
using Neoteric.Barebone.Node;

namespace Company.Site;

public class Startup(IWebHostEnvironment environment)
{
    public void ConfigureServices(IServiceCollection services)
    {
        services
            .AddCmsAspNetIdentity<ApplicationUser>()
            .AddCms()
            // While developing, the first user is created at /Util/Register.
            .AddAdminUserRegistration(options => options.Behavior = environment.IsDevelopment()
                ? RegisterAdminUserBehaviors.Enabled | RegisterAdminUserBehaviors.LocalRequestsOnly | RegisterAdminUserBehaviors.SingleUserOnly
                : RegisterAdminUserBehaviors.Disabled);

        services.AddBarebone(options =>
        {
            if (environment.IsDevelopment())
            {
                options.TypeScriptPath = "ClientApp/src/content.ts";
                options.Assets.DevServer = "http://localhost:5173";
            }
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
