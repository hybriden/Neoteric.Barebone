namespace Neoteric.Barebone.Graph.Search;

/// <summary>Removes the endings of English words, by Martin Porter's algorithm of 1980.</summary>
internal static class EnglishStemmer
{
    private static readonly (string From, string To)[] Step2 =
    [
        ("ational", "ate"), ("tional", "tion"), ("enci", "ence"), ("anci", "ance"), ("izer", "ize"), ("abli", "able"), ("alli", "al"), ("entli", "ent"), ("eli", "e"), ("ousli", "ous"),
        ("ization", "ize"), ("ation", "ate"), ("ator", "ate"), ("alism", "al"), ("iveness", "ive"), ("fulness", "ful"), ("ousness", "ous"), ("aliti", "al"), ("iviti", "ive"), ("biliti", "ble"),
    ];

    private static readonly (string From, string To)[] Step3 = [("icate", "ic"), ("ative", ""), ("alize", "al"), ("iciti", "ic"), ("ical", "ic"), ("ful", ""), ("ness", "")];

    private static readonly string[] Step4 = ["ement", "ance", "ence", "able", "ible", "ment", "ant", "ent", "ism", "ate", "iti", "ous", "ive", "ize", "ion", "al", "er", "ic", "ou"];

    public static string Stem(string word)
    {
        if (word.EndsWith("'s", StringComparison.Ordinal) || word.EndsWith("\u2019s", StringComparison.Ordinal))
        {
            word = word[..^2];
        }
        if (word.Length < 3)
        {
            return word;
        }

        // Plurals.
        if (word.EndsWith("sses", StringComparison.Ordinal) || word.EndsWith("ies", StringComparison.Ordinal))
        {
            word = word[..^2];
        }
        else if (word[^1] == 's' && word[^2] != 's')
        {
            word = word[..^1];
        }

        // -ed and -ing.
        if (word.EndsWith("eed", StringComparison.Ordinal))
        {
            if (Measure(word.AsSpan(0, word.Length - 3)) > 0)
            {
                word = word[..^1];
            }
        }
        else if (Without(word, "ed") is { } stem && HasVowel(stem) || Without(word, "ing") is { } other && HasVowel(stem = other))
        {
            word = stem;
            if (word.EndsWith("at", StringComparison.Ordinal) || word.EndsWith("bl", StringComparison.Ordinal) || word.EndsWith("iz", StringComparison.Ordinal))
            {
                word += "e";
            }
            else if (EndsInDouble(word) && word[^1] is not ('l' or 's' or 'z'))
            {
                word = word[..^1];
            }
            else if (Measure(word) == 1 && EndsInShortSyllable(word))
            {
                word += "e";
            }
        }

        if (word[^1] == 'y' && HasVowel(word.AsSpan(0, word.Length - 1)))
        {
            word = word[..^1] + "i";
        }
        word = Replace(Replace(word, Step2), Step3);

        foreach (var ending in Step4)
        {
            if (Without(word, ending) is { } cut)
            {
                if (Measure(cut) > 1 && (ending != "ion" || cut.EndsWith('s') || cut.EndsWith('t')))
                {
                    word = cut;
                }
                break;
            }
        }

        if (word[^1] == 'e')
        {
            var cut = word[..^1];
            var measure = Measure(cut);
            if (measure > 1 || (measure == 1 && !EndsInShortSyllable(cut)))
            {
                word = cut;
            }
        }
        return word.Length > 1 && word[^1] == 'l' && word[^2] == 'l' && Measure(word) > 1 ? word[..^1] : word;
    }

    private static string Replace(string word, (string From, string To)[] endings)
    {
        foreach (var (from, to) in endings)
        {
            if (Without(word, from) is { } stem)
            {
                return Measure(stem) > 0 ? stem + to : word;
            }
        }
        return word;
    }

    private static string? Without(string word, string ending) => word.Length > ending.Length && word.EndsWith(ending, StringComparison.Ordinal) ? word[..^ending.Length] : null;

    private static bool IsConsonant(ReadOnlySpan<char> word, int i) => word[i] switch
    {
        'a' or 'e' or 'i' or 'o' or 'u' => false,
        'y' => i == 0 || !IsConsonant(word, i - 1),
        _ => true,
    };

    private static bool HasVowel(ReadOnlySpan<char> word)
    {
        for (var i = 0; i < word.Length; i++)
        {
            if (!IsConsonant(word, i))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>How many times a vowel is followed by a consonant.</summary>
    private static int Measure(ReadOnlySpan<char> word)
    {
        var count = 0;
        var afterVowel = false;
        for (var i = 0; i < word.Length; i++)
        {
            var consonant = IsConsonant(word, i);
            if (consonant && afterVowel)
            {
                count++;
            }
            afterVowel = !consonant;
        }
        return count;
    }

    private static bool EndsInDouble(string word) => word.Length > 1 && word[^1] == word[^2] && IsConsonant(word, word.Length - 1);

    private static bool EndsInShortSyllable(string word) => word.Length > 2 && IsConsonant(word, word.Length - 3) && !IsConsonant(word, word.Length - 2) && IsConsonant(word, word.Length - 1) && word[^1] is not ('w' or 'x' or 'y');
}
