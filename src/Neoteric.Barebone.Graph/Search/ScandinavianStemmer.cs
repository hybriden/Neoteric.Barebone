namespace Neoteric.Barebone.Graph.Search;

/// <summary>Removes the endings of Norwegian, Swedish and Danish words, by the rules of the Snowball project.</summary>
internal static class ScandinavianStemmer
{
    private const string NorwegianVowels = "aeiouyæåøêèéòóô";
    private const string SwedishVowels = "aeiouyäåö";
    private const string DanishVowels = "aeiouyæåø";

    private static readonly string[] NorwegianMain = Longest("a e ede ande ende ane ene hetene en heten ar er heter as es edes endes enes hetenes ens hetens ers ets et het ast");
    private static readonly string[] NorwegianOther = Longest("leg eleg ig eig lig elig els lov elov slov hetslov");
    private static readonly string[] SwedishMain = Longest("a arna erna heterna orna ad e ade ande arne are aste en anden aren heten ern ar er heter or as arnas ernas ornas es ades andes ens arens hetens erns at andet het ast");
    private static readonly string[] SwedishOther = Longest("lig ig els");
    private static readonly string[] DanishMain = Longest("hed ethed ered e erede ende erende ene erne ere en heden eren er heder erer heds es endes erendes enes ernes eres ens hedens erens ers ets erets et eret");
    private static readonly string[] DanishOther = Longest("ig lig elig els");

    public static string Norwegian(string word)
    {
        var region = Region(word, NorwegianVowels);
        if (region >= word.Length)
        {
            return word;
        }
        if (EndsIn(word, region, "erte") || EndsIn(word, region, "ert"))
        {
            word = word[..word.LastIndexOf("ert", StringComparison.Ordinal)] + "er";
        }
        else if (Cut(ref word, region, NorwegianMain) is null && EndsIn(word, region, "s") && word.Length > 1
            && ("bcdfghjlmnoprtvyz".Contains(word[^2], StringComparison.Ordinal) || (word[^2] == 'k' && word.Length > 2 && !NorwegianVowels.Contains(word[^3], StringComparison.Ordinal))))
        {
            word = word[..^1];
        }
        if (EndsIn(word, region, "dt") || EndsIn(word, region, "vt"))
        {
            word = word[..^1];
        }
        Cut(ref word, region, NorwegianOther);
        return word;
    }

    public static string Swedish(string word)
    {
        var region = Region(word, SwedishVowels);
        if (region >= word.Length)
        {
            return word;
        }
        if (Cut(ref word, region, SwedishMain) is null && EndsIn(word, region, "s") && word.Length > 1 && "bcdfghjklmnoprtvy".Contains(word[^2], StringComparison.Ordinal))
        {
            word = word[..^1];
        }
        if (word.Length > region && (word.EndsWith("dd", StringComparison.Ordinal) || word.EndsWith("gd", StringComparison.Ordinal) || word.EndsWith("nn", StringComparison.Ordinal)
            || word.EndsWith("dt", StringComparison.Ordinal) || word.EndsWith("gt", StringComparison.Ordinal) || word.EndsWith("kt", StringComparison.Ordinal) || word.EndsWith("tt", StringComparison.Ordinal)))
        {
            word = word[..^1];
        }
        if (EndsIn(word, region, "löst") || EndsIn(word, region, "fullt"))
        {
            word = word[..^1];
        }
        else
        {
            Cut(ref word, region, SwedishOther);
        }
        return word;
    }

    public static string Danish(string word)
    {
        var region = Region(word, DanishVowels);
        if (region >= word.Length)
        {
            return word;
        }
        if (Cut(ref word, region, DanishMain) is null && EndsIn(word, region, "s") && word.Length > 1 && "abcdfghjklmnoprtvyzå".Contains(word[^2], StringComparison.Ordinal))
        {
            word = word[..^1];
        }
        DropConsonant(ref word, region);
        if (word.EndsWith("igst", StringComparison.Ordinal))
        {
            word = word[..^2];
        }
        if (EndsIn(word, region, "løst"))
        {
            word = word[..^1];
        }
        else if (Cut(ref word, region, DanishOther) is not null)
        {
            DropConsonant(ref word, region);
        }
        if (word.Length > region && word.Length > 1 && word[^1] == word[^2] && !DanishVowels.Contains(word[^1], StringComparison.Ordinal))
        {
            word = word[..^1];
        }
        return word;
    }

    private static void DropConsonant(ref string word, int region)
    {
        if (EndsIn(word, region, "gd") || EndsIn(word, region, "dt") || EndsIn(word, region, "gt") || EndsIn(word, region, "kt"))
        {
            word = word[..^1];
        }
    }

    /// <summary>Endings are only removed after the first consonant that follows a vowel, and never within the first three letters.</summary>
    private static int Region(string word, string vowels)
    {
        var i = 0;
        while (i < word.Length && !vowels.Contains(word[i], StringComparison.Ordinal))
        {
            i++;
        }
        while (i < word.Length && vowels.Contains(word[i], StringComparison.Ordinal))
        {
            i++;
        }
        return Math.Max(i + 1, 3);
    }

    private static bool EndsIn(string word, int region, string ending) => word.Length - ending.Length >= region && word.EndsWith(ending, StringComparison.Ordinal);

    private static string? Cut(ref string word, int region, string[] endings)
    {
        foreach (var ending in endings)
        {
            if (EndsIn(word, region, ending))
            {
                word = word[..^ending.Length];
                return ending;
            }
        }
        return null;
    }

    private static string[] Longest(string endings) => [.. endings.Split(' ').OrderByDescending(ending => ending.Length)];
}
