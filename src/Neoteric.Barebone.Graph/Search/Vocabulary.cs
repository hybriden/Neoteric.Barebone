using System.Collections.Concurrent;

namespace Neoteric.Barebone.Graph.Search;

/// <summary>
/// Gives every word a number, so that a text can be kept as numbers instead of as thousands of small strings. The same words come back in nearly every text.
/// Only the content of the site adds to it, never what somebody searches for, so nobody can fill it up from outside.
/// </summary>
internal static class Vocabulary
{
    private static readonly ConcurrentDictionary<string, int> Numbers = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, int>> Stems = new(StringComparer.Ordinal);
    private static readonly Lock Adding = new();
    private static int s_count;
    private static volatile string[] s_terms = new string[1024];

    /// <summary>The number of a word as it is written in a text. Finding the stem is slow, so that is done once for each form of a word.</summary>
    public static int Add(ReadOnlySpan<char> word, string language)
    {
        var known = Stems.GetOrAdd(Words.Family(language), _ => new ConcurrentDictionary<string, int>(StringComparer.Ordinal));
        if (known.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(word, out var number))
        {
            return number;
        }
        return known[word.ToString()] = Add(Words.Stem(word, language));
    }

    /// <summary>How many there are. Only ever grows.</summary>
    public static int Count => Volatile.Read(ref s_count);

    /// <summary>The number of a stem, or -1 when no text has it.</summary>
    public static int Find(string term) => Numbers.TryGetValue(term, out var number) ? number : -1;

    public static string Term(int number) => s_terms[number];

    private static int Add(string term)
    {
        if (Numbers.TryGetValue(term, out var known))
        {
            return known;
        }
        lock (Adding)
        {
            if (Numbers.TryGetValue(term, out known))
            {
                return known;
            }
            var number = s_count;
            if (number == s_terms.Length)
            {
                var larger = new string[number * 2];
                s_terms.CopyTo(larger, 0);
                s_terms = larger;
            }
            // In this order: whoever finds the number has to find the word as well.
            s_terms[number] = term;
            Numbers[term] = number;
            Volatile.Write(ref s_count, number + 1);
            return number;
        }
    }
}
