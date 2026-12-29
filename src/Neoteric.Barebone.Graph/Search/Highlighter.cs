using System.Text;
using Neoteric.Barebone.Graph.Documents;

namespace Neoteric.Barebone.Graph.Search;

/// <summary>Shows the part of a text that was searched for, with the words marked.</summary>
internal static class Highlighter
{
    /// <summary>About as much as fits in two lines of a search result.</summary>
    private const int SnippetLength = 150;

    /// <summary>Null when none of the words are in the text.</summary>
    public static string? Snippet(string text, bool isHtml, IReadOnlyList<TextCondition> phrases, Document document, SearchContext context, IReadOnlyDictionary<string, object?> options)
    {
        if (phrases.Count == 0)
        {
            return null;
        }
        var plain = isHtml ? Html.ToText(text) : text;
        var hits = Words.Split(plain).Where(IsHit).ToList();
        if (hits.Count == 0)
        {
            return null;
        }

        var start = Math.Max(0, hits[0].Start - (SnippetLength / 3));
        while (start > 0 && start < hits[0].Start && !char.IsWhiteSpace(plain[start - 1]))
        {
            start++;
        }
        var end = Math.Min(plain.Length, Math.Max(start + SnippetLength, hits[0].Start + hits[0].Length));
        while (end < plain.Length && !char.IsWhiteSpace(plain[end]))
        {
            end++;
        }

        var (open, close) = (options.GetValueOrDefault("startToken") as string ?? "<em>", options.GetValueOrDefault("endToken") as string ?? "</em>");
        var snippet = new StringBuilder();
        var position = start;
        foreach (var hit in hits.TakeWhile(hit => hit.Start + hit.Length <= end))
        {
            snippet.Append(plain, position, hit.Start - position).Append(open).Append(plain, hit.Start, hit.Length).Append(close);
            position = hit.Start + hit.Length;
        }
        return snippet.Append(plain, position, end - position).ToString().Trim();

        bool IsHit(Words.Word word)
        {
            context.Cancelled.ThrowIfCancellationRequested();
            var stem = Words.Stem(plain.AsSpan(word.Start, word.Length), document.Language);
            return phrases.Any(phrase => phrase.Hits(stem, document.Language, context));
        }
    }
}
