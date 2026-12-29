namespace Neoteric.Barebone.Graph.Search;

/// <summary>Words that mean the same. Written one rule per line: <c>car, automobile</c> goes both ways, and <c>js => javascript</c> only one.</summary>
internal sealed class Synonyms(IReadOnlyList<SynonymRule> rules)
{
    public static Synonyms None { get; } = new([]);

    public static IEnumerable<SynonymRule> Parse(string text, int slot, string language)
    {
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(line => !line.StartsWith('#')))
        {
            var sides = line.Split("=>", 2);
            var from = List(sides[0]);
            var to = sides.Length > 1 ? List(sides[1]) : from;
            if (from.Count > 0 && to.Count > 0)
            {
                yield return new SynonymRule(from, to, sides.Length > 1, slot, language);
            }
        }

        static List<string> List(string side) => [.. side.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];
    }

    /// <summary>The phrase, and every way to say the same that the rules in these slots give.</summary>
    public IReadOnlyList<string> Expand(string phrase, IReadOnlyList<int> slots, string language)
    {
        if (slots.Count == 0 || rules.Count == 0)
        {
            return [phrase];
        }
        var all = new List<string> { phrase };
        var padded = $" {phrase.Trim()} ";
        foreach (var rule in rules)
        {
            if (!slots.Contains(rule.Slot) || (rule.Language.Length > 0 && language.Length > 0 && !rule.Language.Equals(language, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            foreach (var from in rule.From.Where(from => padded.Contains($" {from} ", StringComparison.OrdinalIgnoreCase)))
            {
                all.AddRange(rule.To.Where(to => !to.Equals(from, StringComparison.OrdinalIgnoreCase)).Select(to => padded.Replace($" {from} ", $" {to} ", StringComparison.OrdinalIgnoreCase).Trim()));
                if (rule.Replaces)
                {
                    all.Remove(phrase);
                }
            }
        }
        return all;
    }
}

/// <param name="From">What is searched for.</param>
/// <param name="To">What is also found then.</param>
/// <param name="Replaces">Whether <paramref name="From"/> itself is no longer searched for.</param>
/// <param name="Slot">One or two: a query says which it wants to use.</param>
/// <param name="Language">The language it applies to, or an empty string for all.</param>
internal sealed record SynonymRule(IReadOnlyList<string> From, IReadOnlyList<string> To, bool Replaces, int Slot, string Language);
