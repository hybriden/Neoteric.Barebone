using System.Collections.Frozen;
using System.Net;
using System.Text;
using System.Text.Json;
using EPiServer.Core;
using EPiServer.Core.Html.StringParsing;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Execution;

namespace Neoteric.Barebone.Graph.Cms;

/// <summary>Rich text in the two forms Graph has it: as HTML, and as a tree a front end can render without parsing HTML.</summary>
internal sealed class RichText(Addresses addresses)
{
    private static readonly FrozenDictionary<string, string> Elements = new Dictionary<string, string>
    {
        ["p"] = "paragraph",
        ["blockquote"] = "quote",
        ["h1"] = "heading-one",
        ["h2"] = "heading-two",
        ["h3"] = "heading-three",
        ["h4"] = "heading-four",
        ["h5"] = "heading-five",
        ["h6"] = "heading-six",
        ["li"] = "list-item",
        ["ol"] = "numbered-list",
        ["ul"] = "bulleted-list",
        ["pre"] = "code",
        ["a"] = "link",
        ["link"] = "link",
        ["img"] = "image",
    }.ToFrozenDictionary();

    /// <summary>These say how text looks, not what it is part of.</summary>
    private static readonly FrozenDictionary<string, string> Formats = new Dictionary<string, string>
    {
        ["b"] = "bold",
        ["strong"] = "bold",
        ["code"] = "code",
        ["em"] = "italic",
        ["i"] = "italic",
        ["u"] = "underline",
        ["del"] = "strikethrough",
        ["s"] = "strikethrough",
    }.ToFrozenDictionary();

    private static readonly FrozenSet<string> Empty = new[] { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr" }.ToFrozenSet();

    /// <param name="text">What the editor wrote.</param>
    /// <param name="typeName">The Graph type to use.</param>
    /// <param name="language">The language of the content.</param>
    /// <param name="application">The site the content is on. Links to another one need its host.</param>
    /// <param name="linksTo">Gets the items that are linked to.</param>
    /// <param name="describe">Tells about a block in the text. Null when it is gone.</param>
    public Node Map(XhtmlString text, string typeName, string language, string? application, ISet<Guid> linksTo, Func<Guid, EmbeddedBlock?> describe)
    {
        var parts = new List<Part>();
        var blocks = new Dictionary<Guid, EmbeddedBlock>();
        foreach (var fragment in text.Fragments.OfType<IStringFragment>())
        {
            // What only some visitors get to see cannot be part of something that is the same for everyone.
            if (fragment is PersonalizedContentFragment || (fragment is ContentFragment { RoleIdentities: { } roles } && roles.Any()))
            {
                continue;
            }
            if (fragment is ContentFragment { ContentGuid: var key } && key != Guid.Empty)
            {
                linksTo.Add(key);
                if (describe(key) is { } block)
                {
                    blocks[key] = block;
                    parts.Add(new Part(fragment.InternalFormat, fragment.InternalFormat, block.Visibility.IsForAll ? null : block.Visibility));
                }
            }
            else if (fragment is UrlFragment url)
            {
                var address = addresses.Of(url.Url, language, linksTo);
                var target = address.Default ?? "";
                parts.Add(new Part(target.StartsWith('/') && address.Application is not null && address.Application != application ? address.Base + target : target, fragment.InternalFormat, null));
            }
            else
            {
                parts.Add(new Part(fragment is ContentFragment ? fragment.InternalFormat : fragment.GetViewFormat(), fragment.InternalFormat, null));
            }
        }

        Visibility[] guards = [.. parts.Select(part => part.Guard).OfType<Visibility>()];
        if (guards.Length > 0)
        {
            return new Node(typeName)
            {
                ["html"] = new Guarded(guards, isOpen => Join(isOpen, part => part.Html)),
                ["json"] = new Guarded(guards, isOpen => new RawJson(Structure(Join(isOpen, part => part.Source), language, blocks))),
            };
        }
        var original = Join([], part => part.Source);
        return new Node(typeName)
        {
            ["html"] = Join([], part => part.Html),
            // Most of the time only one of the two is asked for. This lives as long as the document, so it must not hold on to the content of the CMS.
            ["json"] = new Lazy<object?>(() => new RawJson(Structure(original, language, blocks))),
        };

        string Join(bool[] isOpen, Func<Part, string> form)
        {
            var text = new StringBuilder();
            var guard = 0;
            foreach (var part in parts)
            {
                if (part.Guard is null || isOpen[guard++])
                {
                    text.Append(form(part));
                }
            }
            return text.ToString();
        }
    }

    /// <summary>A piece of the text, as it is shown and as it is stored. A guard says who may see it, when that is not everyone.</summary>
    private sealed record Part(string Html, string Source, Visibility? Guard);

    private string Structure(string html, string language, Dictionary<Guid, EmbeddedBlock> blocks)
    {
        var root = new Element("richText");
        var open = new Stack<(string Name, Element Element)>([("", root)]);
        var formats = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var token in HtmlTokens.Read(html))
        {
            var format = token.Name is null ? null : Formats.GetValueOrDefault(token.Name);
            switch (token.Kind)
            {
                case HtmlTokenKind.Text:
                    if (token.Text is not ("\n" or "\r\n") && open.Peek().Element.Type != "content")
                    {
                        open.Peek().Element.Children.Add(Text(token.Text));
                    }
                    break;
                case HtmlTokenKind.Open when format is not null:
                    formats[format] = formats.GetValueOrDefault(format) + 1;
                    break;
                case HtmlTokenKind.Close when format is not null:
                    if (formats.GetValueOrDefault(format) > 0)
                    {
                        formats[format]--;
                    }
                    break;
                case HtmlTokenKind.Open:
                    var element = Create(token, language, blocks);
                    open.Peek().Element.Children.Add(element);
                    if (token.IsClosed || Empty.Contains(token.Name!))
                    {
                        element.Children.Add(Text(""));
                    }
                    else
                    {
                        open.Push((token.Name!, element));
                    }
                    break;
                case HtmlTokenKind.Close when open.Any(item => item.Name == token.Name):
                    while (open.Pop().Name != token.Name)
                    {
                        // Editors forget end tags. Whatever is still open inside ends here too.
                    }
                    break;
            }
        }

        var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = Json.Relaxed.Encoder }))
        {
            Write(json, root);
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);

        Element Text(string text)
        {
            var leaf = new Element(null) { Text = text };
            foreach (var (name, _) in formats.Where(pair => pair.Value > 0))
            {
                leaf.Attributes[name] = true;
            }
            return leaf;
        }
    }

    private Element Create(HtmlToken token, string language, Dictionary<Guid, EmbeddedBlock> blocks)
    {
        if (token.Name == "div" && token.Attributes.TryGetValue(ContentFragment.ContentGuidAttributeName, out var key))
        {
            var block = new Element("content");
            if (Guid.TryParse(key, out var guid) && blocks.GetValueOrDefault(guid) is { } embedded)
            {
                block.Attributes["contentType"] = embedded.Type;
                block.Attributes["name"] = embedded.Name;
            }
            block.Attributes["contentKey"] = key;
            block.Children.Add(new Element(null) { Text = "" });
            return block;
        }

        var element = new Element(Elements.GetValueOrDefault(token.Name!, token.Name!));
        foreach (var (name, value) in token.Attributes)
        {
            if (name == "style")
            {
                foreach (var rule in value.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(rule => rule.Split(':', StringSplitOptions.RemoveEmptyEntries)).Where(rule => rule.Length == 2))
                {
                    var property = rule[0].Trim();
                    element.Attributes.TryAdd(property.StartsWith("text-", StringComparison.OrdinalIgnoreCase) ? property[5..] : property, rule[1].Trim());
                }
            }
            else if (name is "href" or "src")
            {
                var address = addresses.Of(WebUtility.HtmlDecode(value), language, new HashSet<Guid>());
                if (address.Internal is not null)
                {
                    element.Attributes["internal"] = address.Internal;
                }
                element.Attributes["url"] = address.Default ?? "";
                if (address.Base is not null)
                {
                    element.Attributes["base"] = address.Base;
                }
            }
            else
            {
                element.Attributes.TryAdd(name, value);
            }
        }
        return element;
    }

    private static void Write(Utf8JsonWriter json, Element element)
    {
        json.WriteStartObject();
        if (element.Type is null)
        {
            json.WriteString("text", element.Text);
        }
        else
        {
            json.WriteString("type", element.Type);
        }
        foreach (var (name, value) in element.Attributes)
        {
            // "type" is taken.
            var key = name == "type" ? "_type" : name;
            if (value is string text)
            {
                json.WriteString(key, text);
            }
            else
            {
                json.WriteBoolean(key, value is true);
            }
        }
        if (element.Type is not null)
        {
            json.WriteStartArray("children");
            foreach (var child in element.Children)
            {
                Write(json, child);
            }
            json.WriteEndArray();
        }
        json.WriteEndObject();
    }

    private sealed class Element(string? type)
    {
        public string? Type { get; } = type;

        public string? Text { get; init; }

        public OrderedDictionary<string, object> Attributes { get; } = new(StringComparer.Ordinal);

        public List<Element> Children { get; } = [];
    }
}

/// <summary>A block that stands in the middle of a text.</summary>
internal sealed record EmbeddedBlock(string Type, string Name, Visibility Visibility);

internal enum HtmlTokenKind { Text, Open, Close }

internal sealed record HtmlToken(HtmlTokenKind Kind, string? Name, string Text, bool IsClosed, IReadOnlyDictionary<string, string> Attributes)
{
    public static IReadOnlyDictionary<string, string> NoAttributes { get; } = new Dictionary<string, string>();
}

/// <summary>Cuts HTML into tags and text. Forgiving, since people paste anything into an editor.</summary>
internal static class HtmlTokens
{
    public static IEnumerable<HtmlToken> Read(string html)
    {
        var position = 0;
        while (position < html.Length)
        {
            var start = NextTag(html, position);
            if (start > position)
            {
                yield return new HtmlToken(HtmlTokenKind.Text, null, html[position..start], false, HtmlToken.NoAttributes);
            }
            if (start == html.Length)
            {
                yield break;
            }
            if (html.AsSpan(start).StartsWith("<!--"))
            {
                var end = html.IndexOf("-->", start, StringComparison.Ordinal);
                position = end < 0 ? html.Length : end + 3;
                continue;
            }
            var tag = Tag(html, start, out position);
            if (tag is not null)
            {
                yield return tag;
                if (tag is { Kind: HtmlTokenKind.Open, Name: "script" or "style" })
                {
                    // Nothing in here is HTML until the end tag.
                    var end = html.IndexOf("</" + tag.Name, position, StringComparison.OrdinalIgnoreCase);
                    end = end < 0 ? html.Length : end;
                    if (end > position)
                    {
                        yield return new HtmlToken(HtmlTokenKind.Text, null, html[position..end], false, HtmlToken.NoAttributes);
                    }
                    position = end;
                }
            }
        }
    }

    private static int NextTag(string html, int from)
    {
        for (var i = html.IndexOf('<', from); i >= 0; i = html.IndexOf('<', i + 1))
        {
            if (i + 1 < html.Length && (char.IsAsciiLetter(html[i + 1]) || html[i + 1] is '/' or '!'))
            {
                return i;
            }
        }
        return html.Length;
    }

    private static HtmlToken? Tag(string html, int start, out int position)
    {
        position = start + 1;
        var isEnd = html[position] == '/';
        if (isEnd || html[position] == '!')
        {
            var end = html.IndexOf('>', position);
            var name = html[(position + 1)..(end < 0 ? html.Length : end)].Trim().ToLowerInvariant();
            position = end < 0 ? html.Length : end + 1;
            return isEnd ? new HtmlToken(HtmlTokenKind.Close, name, "", false, HtmlToken.NoAttributes) : null;
        }

        var first = position;
        while (position < html.Length && !char.IsWhiteSpace(html[position]) && html[position] is not ('>' or '/'))
        {
            position++;
        }
        var element = html[first..position].ToLowerInvariant();
        var attributes = new OrderedDictionary<string, string>(StringComparer.Ordinal);
        var isClosed = false;
        while (position < html.Length && html[position] != '>')
        {
            if (char.IsWhiteSpace(html[position]) || html[position] == '/')
            {
                isClosed = html[position] == '/' || (isClosed && char.IsWhiteSpace(html[position]));
                position++;
                continue;
            }
            isClosed = false;
            first = position;
            while (position < html.Length && !char.IsWhiteSpace(html[position]) && html[position] is not ('=' or '>' or '/'))
            {
                position++;
            }
            if (position == first)
            {
                position++;
                continue;
            }
            var attribute = html[first..position].ToLowerInvariant();
            while (position < html.Length && char.IsWhiteSpace(html[position]))
            {
                position++;
            }
            attributes.TryAdd(attribute, position < html.Length && html[position] == '=' ? Value(html, ref position) : "");
        }
        position = Math.Min(html.Length, position + 1);
        return new HtmlToken(HtmlTokenKind.Open, element, "", isClosed, attributes);
    }

    private static string Value(string html, ref int position)
    {
        position++;
        while (position < html.Length && char.IsWhiteSpace(html[position]))
        {
            position++;
        }
        if (position >= html.Length)
        {
            return "";
        }
        int first;
        if (html[position] is '"' or '\'')
        {
            var quote = html[position++];
            first = position;
            var end = html.IndexOf(quote, position);
            position = end < 0 ? html.Length : end + 1;
            return html[first..(end < 0 ? html.Length : end)];
        }
        first = position;
        while (position < html.Length && !char.IsWhiteSpace(html[position]) && html[position] != '>')
        {
            position++;
        }
        return html[first..position];
    }
}
