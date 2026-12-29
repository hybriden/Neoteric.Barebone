using System.Text;
using EPiServer.Core;
using EPiServer.Core.Html.StringParsing;
using Neoteric.Barebone.Json;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone.Conversion;

/// <summary>
/// Writes rich text as an HTML string: URLs are resolved, links to hidden content are taken out, and blocks become
/// <c>&lt;component-island data-component data-props&gt;</c> elements for the front end to render.
/// </summary>
internal sealed class XhtmlConverter : PropsConverter<XhtmlString>
{
    internal override GraphShape? GraphShape { get; } = new("html");

    public override string TypeScript(TypeScriptTypes types) => "string";

    public override void Write(PropsWriter writer, XhtmlString value, PropsScope scope)
    {
        var html = new HtmlBuffer(4096);
        try
        {
            HiddenElement? hidden = null;

            var fragments = VisibleFragments(value.Fragments, scope);
            for (var i = 0; i < fragments.Count; i++)
            {
                var fragment = fragments[i];
                var start = html.Written.Length;

                switch (fragment)
                {
                    case UrlFragment link when scope.UrlTo(link.Url) is { } url:
                        html.AppendAttributeValue(url);
                        break;

                    case UrlFragment:
                        hidden ??= HiddenElement.At(html.Written);
                        break;

                    case ContentFragment block:
                        AppendIsland(ref html, block, scope);
                        break;

                    default:
                        html.Append(fragment.GetViewFormat());
                        break;
                }

                if (hidden is { } element && element.TryRemove(ref html, start))
                    hidden = null;
            }

            writer.WriteString(html.Written);
        }
        finally
        {
            html.Dispose();
        }
    }

    /// <summary>
    /// Applies access rights and personalization, and opens up personalized parts, since the links and blocks in those
    /// need the same treatment as any other.
    /// </summary>
    private static IList<IStringFragment> VisibleFragments(StringFragmentCollection fragments, PropsScope scope)
    {
        var visible = scope.Cms.VisibleFragments(fragments);
        if (!visible.Any(fragment => fragment is PersonalizedContentFragment))
            return visible;

        return [.. visible.SelectMany(fragment =>
            fragment is PersonalizedContentFragment part ? VisibleFragments(part.Fragments, scope) : [fragment])];
    }

    private static void AppendIsland(ref HtmlBuffer html, ContentFragment fragment, PropsScope scope)
    {
        if (fragment.GetContent() is not { } content || !scope.TryEnter(content))
            return;

        var contract = scope.ContractFor(content);
        var component = contract.Teaser?.Component ?? contract.Component;
        scope.AddComponent(component);

        using var props = new PropsWriter();
        var checkpoint = scope.Mark(props);
        try
        {
            if (contract.Teaser is { } teaser)
                teaser.Write(props, content, scope);
            else
                contract.Write(props, content, scope);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.ContentFailed(scope.Logger, exception, contract.Type.Name);
            scope.Rewind(props, checkpoint);
            scope.Leave();
            return;
        }

        scope.Leave();

        html.Append("<component-island data-component=\"");
        html.AppendAttributeValue(component);
        html.Append("\" data-props=\"");
        html.AppendAttributeValue(Encoding.UTF8.GetString(props.Written));
        html.Append("\"></component-island>");
    }

    /// <summary>
    /// An element whose URL is hidden. It stays in the buffer until its end is found, so markup that never closes it
    /// costs nothing but a dead link.
    /// </summary>
    private readonly record struct HiddenElement(int Start, string End)
    {
        public static HiddenElement? At(ReadOnlySpan<char> html)
        {
            var start = html.LastIndexOf('<');
            if (start < 0)
                return null;

            var isAnchor = html[start..] is ['<', 'a' or 'A', var next, ..] && char.IsWhiteSpace(next);
            return new HiddenElement(start, isAnchor ? "</a>" : ">");
        }

        public bool TryRemove(ref HtmlBuffer html, int searchFrom)
        {
            var offset = html.Written[searchFrom..].IndexOf(End, StringComparison.OrdinalIgnoreCase);
            if (offset < 0)
                return false;

            var (from, to) = IncludeEmptyParagraph(html.Written, Start, searchFrom + offset + End.Length);
            html.Remove(from..to);
            return true;
        }

        /// <summary>Widens the range to the surrounding paragraph if nothing else is in it.</summary>
        private static (int From, int To) IncludeEmptyParagraph(ReadOnlySpan<char> html, int from, int to)
        {
            var before = html[..from].TrimEnd();
            var after = html[to..].TrimStart();
            var paragraph = before.LastIndexOf("<p", StringComparison.OrdinalIgnoreCase);

            var isAlone = paragraph >= 0
                && before[(paragraph + 2)..] is ['>'] or [' ', .., '>']
                && before[paragraph..].IndexOf('>') == before.Length - paragraph - 1
                && after.StartsWith("</p>", StringComparison.OrdinalIgnoreCase);

            return isAlone ? (paragraph, html.Length - after.Length + "</p>".Length) : (from, to);
        }
    }
}
