using System.Collections.Frozen;

namespace Neoteric.Barebone.Graph.Search;

/// <summary>A text as the search sees it: which words it has, and where.</summary>
internal sealed class AnalyzedText
{
    /// <summary>The number of the word in the upper half and its place in the text in the lower, sorted. That keeps every place of a word together.</summary>
    private readonly long[] _places;

    public AnalyzedText(string text, string language)
    {
        var places = new List<long>(text.Length / 6);
        foreach (var word in Words.Split(text))
        {
            places.Add(Place(Vocabulary.Add(text.AsSpan(word.Start, word.Length), language), places.Count));
        }
        places.Sort();
        _places = [.. places];
    }

    /// <summary>The number of words.</summary>
    public int Length => _places.Length;

    /// <summary>The different words, by number.</summary>
    public IEnumerable<int> Terms
    {
        get
        {
            var last = -1;
            foreach (var place in _places)
            {
                var term = (int)(place >> 32);
                if (term != last)
                {
                    yield return last = term;
                }
            }
        }
    }

    public int Count(int term) => term < 0 ? 0 : First(term + 1) - First(term);

    /// <summary>Whether the terms follow each other, in this order.</summary>
    public bool HasPhrase(ReadOnlySpan<int> terms)
    {
        if (terms.IsEmpty || terms.Contains(-1))
        {
            return false;
        }
        for (var i = First(terms[0]); i < _places.Length && (int)(_places[i] >> 32) == terms[0]; i++)
        {
            var next = 1;
            while (next < terms.Length && Array.BinarySearch(_places, Place(terms[next], (int)_places[i] + next)) >= 0)
            {
                next++;
            }
            if (next == terms.Length)
            {
                return true;
            }
        }
        return false;
    }

    private static long Place(int term, int position) => ((long)term << 32) | (uint)position;

    /// <summary>Where the places of a word begin, or would have been.</summary>
    private int First(int term)
    {
        var index = Array.BinarySearch(_places, Place(term, 0));
        return index < 0 ? ~index : index;
    }
}

/// <summary>Finds the words in a text, and the common stem of a word's different forms.</summary>
internal static class Words
{
    private static readonly FrozenDictionary<string, FrozenSet<string>> StopWords = new Dictionary<string, FrozenSet<string>>
    {
        ["en"] = Set("a an and are as at be but by for if in into is it no not of on or such that the their then there these they this to was will with"),
        ["no"] = Set("og i jeg det at en et den til er som på de med han av ikke der så var meg seg men ett har om vi min mitt ha hadde hun nå over da ved fra du ut sin dem oss opp man kan hans hvor eller hva skal selv sjøl her alle vil bli ble blitt kunne inn når være kom noen noe ville dere"),
        ["sv"] = Set("och det att i en jag hon som han på den med var sig för så till är men ett om hade de av icke mig du henne då sin nu har inte hans honom skulle hennes där min man ej vid kunde något från ut när efter upp vi dem vara vad över än dig kan sina här ha mot alla under någon eller allt mycket sedan"),
        ["da"] = Set("og i jeg det at en den til er som på de med han af for ikke der var mig sig men et har om vi min havde ham hun nu over da fra du ud sin dem os op man hans hvor eller hvad skal selv her alle vil blev kunne ind når"),
        ["de"] = Set("der die das und in den von zu mit sich des auf für ist im dem nicht ein eine als auch es an werden aus er hat dass sie nach wird bei einer um am sind noch wie einem über einen so zum war haben nur oder aber vor zur bis mehr durch man sein"),
        ["fr"] = Set("le la les de des du un une et en à au aux ce ces dans il elle je mais ne nous on ou par pas pour que qui sa se ses son sur ta te tu vos votre vous est sont été"),
        ["nl"] = Set("de en van ik te dat die in een hij het niet zijn is was op aan met als voor had er maar om hem dan zou of wat mijn men dit zo door over ze zich bij ook tot je mij uit der daar haar naar"),
        ["es"] = Set("de la que el en y a los del se las por un para con no una su al lo como más pero sus le ya o este sí porque esta entre cuando muy sin sobre también me hasta hay donde quien"),
    }.ToFrozenDictionary();

    public readonly record struct Word(int Start, int Length);

    public static IEnumerable<Word> Split(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isPart = i < text.Length && (char.IsLetterOrDigit(text[i]) || char.IsSurrogate(text[i]) || text[i] == '_' || (start >= 0 && IsInsideWord(text, i)));
            if (isPart && start < 0)
            {
                start = i;
            }
            else if (!isPart && start >= 0)
            {
                yield return new Word(start, i - start);
                start = -1;
            }
        }
    }

    public static bool IsStopWord(string word, string language) => StopWords.TryGetValue(Family(language), out var words) && words.Contains(word.ToLowerInvariant());

    /// <summary>The words of a search phrase, without those that are in every text anyway.</summary>
    public static List<string> Terms(string phrase, string language, bool keepStopWords = false) =>
        [.. Split(phrase).Select(word => phrase.Substring(word.Start, word.Length)).Where(word => keepStopWords || !IsStopWord(word, language)).Select(word => Stem(word, language))];

    public static string Stem(ReadOnlySpan<char> word, string language)
    {
        var lower = word.ToString().ToLowerInvariant();
        return Family(language) switch
        {
            "en" => EnglishStemmer.Stem(lower),
            "no" => ScandinavianStemmer.Norwegian(lower),
            "sv" => ScandinavianStemmer.Swedish(lower),
            "da" => ScandinavianStemmer.Danish(lower),
            _ => lower,
        };
    }

    /// <summary>"en-GB" is English, and both forms of Norwegian are Norwegian.</summary>
    public static string Family(string language)
    {
        var dash = language.IndexOf('-', StringComparison.Ordinal);
        var family = dash < 0 ? language : language[..dash];
        return family is "nb" or "nn" ? "no" : family;
    }

    /// <summary>The apostrophe in "don't" and the dot in "3.5" do not end the word.</summary>
    private static bool IsInsideWord(string text, int i) => i + 1 < text.Length && i > 0
        && ((text[i] is '\'' or '\u2019' && char.IsLetter(text[i - 1]) && char.IsLetter(text[i + 1]))
            || (text[i] is '.' or ',' && char.IsDigit(text[i - 1]) && char.IsDigit(text[i + 1]))
            || (char.GetUnicodeCategory(text[i]) is System.Globalization.UnicodeCategory.NonSpacingMark));

    private static FrozenSet<string> Set(string words) => words.Split(' ').ToFrozenSet(StringComparer.Ordinal);
}
