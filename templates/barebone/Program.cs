using Company.Site;
using Company.Site.Setup;

var host = Host.CreateDefaultBuilder(args)
    .ConfigureCmsDefaults()
    .ConfigureWebHostDefaults(web => web.UseStartup<Startup>())
    .Build();

if (host.Services.GetRequiredService<IHostEnvironment>().IsDevelopment())
    Database.CreateIfMissing(host.Services.GetRequiredService<IConfiguration>().GetConnectionString("EPiServerDB"));

host.Run();
