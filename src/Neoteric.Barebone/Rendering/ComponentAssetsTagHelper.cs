using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Neoteric.Barebone;

/// <summary>
/// Loads the scripts and style sheets Vite has built, or those on its development server. Belongs in <c>&lt;head&gt;</c> of
/// the layout. Components with files of their own have those loaded too, if the page uses them.
/// Other attributes, such as <c>nonce</c>, are put on each of the elements.
/// </summary>
/// <param name="options">The options.</param>
/// <param name="manifest">Knows what has been built.</param>
[HtmlTargetElement("component-assets", Attributes = "entry", TagStructure = TagStructure.NormalOrSelfClosing)]
public sealed class ComponentAssetsTagHelper(BareboneOptions options, AssetManifest manifest) : TagHelper
{
    /// <summary>The entry, as it is written in Vite's configuration, such as <c>src/main.ts</c>.</summary>
    public required string Entry { get; set; }

    /// <summary>The current view context.</summary>
    [HtmlAttributeNotBound]
    [ViewContext]
    public ViewContext ViewContext { get; set; } = null!;

    /// <inheritdoc/>
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        output.TagName = null;
        output.Content.Clear();

        var page = PageAssets.Of(ViewContext.HttpContext);
        if (options.Assets.DevServer?.TrimEnd('/') is { Length: > 0 } server)
        {
            Add("<script type=\"module\" src=\"", $"{server}/@vite/client", "></script>");
            Add("<script type=\"module\" src=\"", $"{server}/{Entry}", "></script>");
        }
        else if (manifest.Find(Entry, page.Components) is { } assets)
        {
            foreach (var style in assets.Styles)
                Add("<link rel=\"stylesheet\" href=\"", style, ">");

            foreach (var module in assets.Modules)
                Add("<link rel=\"modulepreload\" href=\"", module, ">");

            if (assets.Script is not null)
                Add("<script type=\"module\" src=\"", assets.Script, "></script>");
        }

        void Add(string start, string url, string end)
        {
            if (!page.Loaded.Add(start + url))
                return;

            output.Content.AppendHtml(start).Append(url).AppendHtml("\"");

            foreach (var attribute in output.Attributes)
                output.Content.AppendHtml(" ").AppendHtml(attribute);

            output.Content.AppendHtml(end);
        }
    }
}
