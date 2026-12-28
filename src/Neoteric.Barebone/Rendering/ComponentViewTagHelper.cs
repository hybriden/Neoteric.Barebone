using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Json;

namespace Neoteric.Barebone;

/// <summary>
/// Renders a <see cref="ComponentView"/> as an element for the front end to mount in, followed by a script element with the props.
/// </summary>
/// <param name="options">The options.</param>
/// <param name="logger">The logger.</param>
/// <param name="renderer">Renders on the server, if registered.</param>
[HtmlTargetElement("component-view", Attributes = "view")]
public sealed class ComponentViewTagHelper(
    BareboneOptions options, ILogger<ComponentViewTagHelper> logger, IServerRenderer? renderer = null) : TagHelper
{
    /// <summary>The view to render.</summary>
    public required ComponentView View { get; set; }

    /// <summary>The element to render it in.</summary>
    public string Tag { get; set; } = "div";

    /// <summary>Whether to render on the server, if a renderer is registered.</summary>
    public bool Server { get; set; } = true;

    /// <summary>The current view context.</summary>
    [HtmlAttributeNotBound]
    [ViewContext]
    public ViewContext ViewContext { get; set; } = null!;

    /// <inheritdoc/>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        PageAssets.Of(ViewContext.HttpContext).Components.UnionWith([View.Component, .. View.NestedComponents]);

        var html = Server && renderer is not null ? await RenderAsync(renderer).ConfigureAwait(false) : null;

        output.TagName = Tag;
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("data-view", View.Component);

        if (View.NestedComponents.Count > 0)
            output.Attributes.SetAttribute("data-view-uses", string.Join(' ', View.NestedComponents));

        if (!string.IsNullOrEmpty(html))
        {
            output.Attributes.SetAttribute("data-view-server", "");
            output.Content.SetHtmlContent(html);
        }

        output.PostElement
            .AppendHtml("<script type=\"application/json\">")
            .AppendHtml(new PropsContent(View.Props))
            .AppendHtml("</script>");
    }

    private async Task<string?> RenderAsync(IServerRenderer renderer)
    {
        var aborted = ViewContext.HttpContext.RequestAborted;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        timeout.CancelAfter(options.ServerRenderTimeout);

        try
        {
            return await renderer.RenderAsync(View, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            Log.ServerRenderTimedOut(logger, View.Component, options.ServerRenderTimeout);
        }
        catch (Exception exception)
        {
            Log.ServerRenderFailed(logger, exception, View.Component);
        }

        return null;
    }

    /// <summary>Copies props to the response without first making a string of them.</summary>
    private sealed class PropsContent(Props props) : IHtmlContent
    {
        public void WriteTo(TextWriter writer, HtmlEncoder encoder)
        {
            var decoder = Encoding.UTF8.GetDecoder();
            var chars = ArrayPool<char>.Shared.Rent(4096);
            var remaining = props.Utf8Json.Span;

            while (!remaining.IsEmpty)
            {
                decoder.Convert(remaining, chars, flush: false, out var bytesUsed, out var charsUsed, out _);
                writer.Write(chars, 0, charsUsed);
                remaining = remaining[bytesUsed..];
            }

            ArrayPool<char>.Shared.Return(chars);
        }
    }
}
