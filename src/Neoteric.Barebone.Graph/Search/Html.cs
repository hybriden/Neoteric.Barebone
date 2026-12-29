using System.Net;
using System.Text;

namespace Neoteric.Barebone.Graph.Search;

internal static class Html
{
    /// <summary>Only the text. Tags become spaces when they separate words, so that two paragraphs do not run together.</summary>
    public static string ToText(string html)
    {
        if (html.AsSpan().IndexOfAny('<', '&') < 0)
        {
            return html;
        }
        var text = new StringBuilder(html.Length);
        for (var i = 0; i < html.Length; i++)
        {
            if (html[i] != '<' || i + 1 >= html.Length || !(char.IsAsciiLetter(html[i + 1]) || html[i + 1] is '/' or '!'))
            {
                text.Append(html[i]);
                continue;
            }
            var end = html.IndexOf('>', i);
            if (end < 0)
            {
                break;
            }
            if (!IsInline(html.AsSpan(i + 1, end - i - 1)) && text.Length > 0 && !char.IsWhiteSpace(text[^1]))
            {
                text.Append(' ');
            }
            i = end;
        }
        return WebUtility.HtmlDecode(text.ToString()).Trim();
    }

    private static bool IsInline(ReadOnlySpan<char> tag)
    {
        tag = tag.TrimStart('/');
        var end = tag.IndexOfAny(" \t\r\n/");
        return (end < 0 ? tag : tag[..end]) is "a" or "abbr" or "b" or "code" or "em" or "i" or "mark" or "s" or "small" or "span" or "strong" or "sub" or "sup" or "u" or "del" or "ins";
    }
}
