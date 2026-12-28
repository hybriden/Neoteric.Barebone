using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public sealed class AssetTests : IDisposable
{
    private const string Built = """
        {
          "src/main.ts": { "file": "main-1.js", "isEntry": true, "css": ["main.css"], "imports": ["_a.js", "_b.js"] },
          "_a.js": { "file": "a.js", "css": ["shared.css"], "imports": ["_b.js"] },
          "_b.js": { "file": "b.js", "css": ["b.css", "shared.css"], "imports": ["_a.js", "_gone.js"] },
          "src/content/HeroBlock.component.tsx": { "file": "hero.js", "isDynamicEntry": true, "css": ["hero.css", "b.css"], "imports": ["src/main.ts", "_b.js"] },
          "src/content/QuoteBlock/index.tsx": { "file": "quote.js", "isDynamicEntry": true },
          "src/breadcrumbs.ts": { "file": "breadcrumbs.css" }
        }
        """;

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly BareboneOptions _options = new();
    private readonly AssetManifest _manifest;

    public AssetTests()
    {
        _options.Assets.Manifest = "manifest.json";
        var environment = Substitute.For<IHostEnvironment>();
        environment.ContentRootPath.Returns(_root.FullName);
        _manifest = new AssetManifest(_options, environment, NullLogger<AssetManifest>.Instance);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private void Write(string manifest, int minute = 0)
    {
        var path = Path.Combine(_root.FullName, "manifest.json");
        File.WriteAllText(path, manifest);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1, 0, minute, 0, DateTimeKind.Utc));
    }

    private DefaultHttpContext _request = new();

    private string Render(string entry = "src/main.ts", params TagHelperAttribute[] attributes)
    {
        var output = new TagHelperOutput("component-assets", [.. attributes], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        new ComponentAssetsTagHelper(_options, _manifest) { Entry = entry, ViewContext = new ViewContext { HttpContext = _request } }
            .Process(new TagHelperContext([], new Dictionary<object, object>(), "id"), output);

        using var writer = new StringWriter();
        output.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    [Fact]
    public void Loads_everything_the_entry_needs_once()
    {
        Write(Built);

        Assert.Equal(
            """<link rel="stylesheet" href="/dist/main.css"><link rel="stylesheet" href="/dist/b.css"><link rel="stylesheet" href="/dist/shared.css">""" +
            """<link rel="modulepreload" href="/dist/b.js"><link rel="modulepreload" href="/dist/a.js"><script type="module" src="/dist/main-1.js"></script>""",
            Render());
    }

    [Fact]
    public void Loads_a_script_with_only_styles_as_a_style_sheet()
    {
        Write(Built);

        Assert.Equal("""<link rel="stylesheet" href="/dist/breadcrumbs.css">""", Render("src/breadcrumbs.ts"));
    }

    [Fact]
    public void Runs_an_entry_that_was_only_preloaded()
    {
        Write(Built);
        PageAssets.Of(_request).Components.Add("QuoteBlock");
        Render();

        Assert.Equal("""<script type="module" src="/dist/quote.js"></script>""", Render("src/content/QuoteBlock/index.tsx"));
    }

    [Fact]
    public void Loads_what_the_components_on_the_page_need_as_well()
    {
        Write(Built);
        PageAssets.Of(_request).Components.UnionWith(["HeroBlock", "QuoteBlock", "Unknown"]);

        var html = Render();

        Assert.Equal(["main.css", "b.css", "shared.css", "hero.css"], Urls("stylesheet"));
        Assert.Equal(["b.js", "a.js", "hero.js", "quote.js"], Urls("modulepreload"));
        Assert.Equal("", Render()); // Once is enough, also with more than one entry on the page

        IEnumerable<string> Urls(string rel) =>
            html.Split('<').Where(tag => tag.StartsWith($"link rel=\"{rel}\"", StringComparison.Ordinal)).Select(tag => tag.Split("/dist/")[1][..^2]);
    }

    [Fact]
    public void Notices_a_new_build()
    {
        Assert.Equal("", Render());

        Write("{ not json", 1);
        Assert.Equal("", Render());

        Write(Built, 2);
        Assert.Contains("main-1.js", Render(), StringComparison.Ordinal);

        _request = new DefaultHttpContext();
        Write(Built.Replace("main-1.js", "main-2.js", StringComparison.Ordinal), 3);
        Assert.Contains("main-2.js", Render(), StringComparison.Ordinal);
        Assert.Equal("", Render("src/unknown.ts"));
    }

    [Fact]
    public void Puts_other_attributes_on_every_element()
    {
        Write("""{ "src/main.ts": { "file": "main.js", "css": ["main.css"] } }""");
        _options.Assets.BaseUrl = "https://cdn.example.com/x";

        Assert.Equal(
            """<link rel="stylesheet" href="https://cdn.example.com/x/main.css" nonce="a&quot;b"><script type="module" src="https://cdn.example.com/x/main.js" nonce="a&quot;b"></script>""",
            Render(attributes: new TagHelperAttribute("nonce", "a\"b")));
    }

    [Fact]
    public void Uses_the_development_server_when_there_is_one()
    {
        _options.Assets.DevServer = "http://localhost:5173/";

        Assert.Equal(
            """<script type="module" src="http://localhost:5173/@vite/client"></script><script type="module" src="http://localhost:5173/src/main.ts"></script>""",
            Render());
    }
}
