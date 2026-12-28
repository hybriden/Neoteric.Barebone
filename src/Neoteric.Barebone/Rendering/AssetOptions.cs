namespace Neoteric.Barebone;

/// <summary>Where <c>&lt;component-assets&gt;</c> finds what Vite has built.</summary>
public sealed class AssetOptions
{
    /// <summary>The manifest, relative to the root of the site. Vite writes it when <c>build.manifest</c> is on.</summary>
    public string Manifest { get; set; } = "wwwroot/dist/.vite/manifest.json";

    /// <summary>Where the files are served from. The same as <c>base</c> in Vite.</summary>
    public string BaseUrl { get; set; } = "/dist/";

    /// <summary>
    /// The address of Vite's development server, such as <c>http://localhost:5173</c>, to use that instead of what is built.
    /// Meant for development.
    /// </summary>
    public string? DevServer { get; set; }
}
