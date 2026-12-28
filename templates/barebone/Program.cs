using Company.Site;
using Company.Site.Setup;

var host = Host.CreateDefaultBuilder(args)
    .ConfigureCmsDefaults()
    .ConfigureWebHostDefaults(web => web.UseStartup<Startup>())
    .ConfigureServices((context, _) =>
    {
        if (context.HostingEnvironment.IsDevelopment())
            Database.CreateIfMissing(context.Configuration.GetConnectionString("EPiServerDB"));
    })
    .Build();

host.Run();
