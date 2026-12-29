using System.Globalization;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Search;

/// <summary>What the conditions of one search need to know, and what they learn along the way.</summary>
internal sealed class SearchContext(GraphSchema schema, Synonyms synonyms, Reader reader, Budget budget)
{
    public GraphSchema Schema { get; } = schema;

    public Synonyms Synonyms { get; } = synonyms;

    public Reader Reader { get; } = reader;

    public Budget Budget { get; } = budget;

    public CancellationToken Cancelled => Budget.Cancelled;

    /// <summary>How many documents the conditions have been tried on.</summary>
    public int Seen { get; set; }
}

/// <summary>One part of a <c>where</c>.</summary>
internal abstract class Condition
{
    public abstract bool Matches(Node node, Document document, SearchContext context);

    /// <summary>How well a node that matches does so.</summary>
    public abstract double Score(Node node, Document document, SearchContext context);

    /// <summary>The search phrases, for showing why something was found.</summary>
    public virtual IEnumerable<TextCondition> Phrases => [];
}

internal sealed class AllOf(IReadOnlyList<Condition> parts) : Condition
{
    public override IEnumerable<TextCondition> Phrases => parts.SelectMany(part => part.Phrases);

    public override bool Matches(Node node, Document document, SearchContext context)
    {
        foreach (var part in parts)
        {
            if (!part.Matches(node, document, context))
            {
                return false;
            }
        }
        return true;
    }

    public override double Score(Node node, Document document, SearchContext context) => parts.Sum(part => part.Score(node, document, context));
}

internal sealed class AnyOf(IReadOnlyList<Condition> parts) : Condition
{
    public override IEnumerable<TextCondition> Phrases => parts.SelectMany(part => part.Phrases);

    public override bool Matches(Node node, Document document, SearchContext context)
    {
        foreach (var part in parts)
        {
            if (part.Matches(node, document, context))
            {
                return true;
            }
        }
        return false;
    }

    public override double Score(Node node, Document document, SearchContext context) => parts.Where(part => part.Matches(node, document, context)).Sum(part => part.Score(node, document, context));
}

internal sealed class NoneOf(IReadOnlyList<Condition> parts) : Condition
{
    public override bool Matches(Node node, Document document, SearchContext context)
    {
        foreach (var part in parts)
        {
            if (part.Matches(node, document, context))
            {
                return false;
            }
        }
        return true;
    }

    public override double Score(Node node, Document document, SearchContext context) => 0;
}

/// <summary>Conditions on the parts of a property. In a list, one and the same item has to meet all of them.</summary>
internal sealed class Inside(string name, Condition condition, bool acceptsMissing) : Condition
{
    public override IEnumerable<TextCondition> Phrases => condition.Phrases;

    public override bool Matches(Node node, Document document, SearchContext context)
    {
        var any = false;
        foreach (var item in Node.Each(node[name]))
        {
            if (item is Node child && context.Reader.CanSee(child))
            {
                any = true;
                if (condition.Matches(child, document, context))
                {
                    return true;
                }
            }
        }
        return !any && acceptsMissing;
    }

    public override double Score(Node node, Document document, SearchContext context) => Node.Each(node[name]).OfType<Node>()
        .Where(child => context.Reader.CanSee(child) && condition.Matches(child, document, context))
        .Select(child => condition.Score(child, document, context))
        .DefaultIfEmpty()
        .Max();
}

/// <summary>A comparison with one value, such as <c>eq</c> or <c>gt</c>. For a list it is enough that one of the values fits.</summary>
internal sealed class Comparison(string name, Func<object, bool> fits, double boost, bool negative = false) : Condition
{
    public override bool Matches(Node node, Document document, SearchContext context)
    {
        foreach (var value in Node.Each(node[name]))
        {
            if (value is not null && fits(value))
            {
                return !negative;
            }
        }
        return negative;
    }

    public override double Score(Node node, Document document, SearchContext context) => negative ? 0 : boost;
}

internal sealed class Exists(string name, bool expected, double boost) : Condition
{
    public override bool Matches(Node node, Document document, SearchContext context) => Node.Each(node[name]).Any(value => value is not (null or "")) == expected;

    public override double Score(Node node, Document document, SearchContext context) => expected ? boost : 0;
}

/// <summary>Lets the value itself decide how high something is ranked: a number, or how close a date is.</summary>
internal sealed class Weight(string name, Func<object, double> weight) : Condition
{
    public override bool Matches(Node node, Document document, SearchContext context) => true;

    public override double Score(Node node, Document document, SearchContext context) => node[name] is { } value ? Node.Each(value).Where(item => item is not null).Select(item => weight(item!)).DefaultIfEmpty().Max() : 0;
}

/// <summary>A search for words: <c>match</c> finds any of them, and <c>contains</c> all of them in the same order.</summary>
internal sealed class TextCondition(string? name, string phrase, bool asPhrase, bool fuzzy, IReadOnlyList<int> synonyms, double boost) : Condition
{
    // The usual constants of BM25, the formula nearly every search engine ranks text by.
    private const double Saturation = 1.2;
    private const double LengthWeight = 0.75;

    private readonly Dictionary<string, Phrase> _byLanguage = new(StringComparer.Ordinal);

    /// <summary>The field that is searched, or null for all of them.</summary>
    public string? Name { get; } = name;

    public override IEnumerable<TextCondition> Phrases => [this];

    public override bool Matches(Node node, Document document, SearchContext context)
    {
        context.Cancelled.ThrowIfCancellationRequested();
        var sought = For(document.Language, context);
        if (Name is not null)
        {
            return node.Analyzed(Name, document.Language) is { } single && Fits(single, sought);
        }
        var found = false;
        foreach (var text in node.SearchableTexts(context.Schema))
        {
            if (text.IsOpenTo(context.Reader) && text.Node.Analyzed(text.Name, document.Language) is { } analyzed)
            {
                found |= Fits(analyzed, sought);
            }
        }
        return found;
    }

    public override double Score(Node node, Document document, SearchContext context)
    {
        context.Cancelled.ThrowIfCancellationRequested();
        var sought = For(document.Language, context);
        if (Name is not null)
        {
            return node.Analyzed(Name, document.Language) is { } single ? boost * Score(single, sought) : 0;
        }
        var best = 0.0;
        foreach (var text in node.SearchableTexts(context.Schema))
        {
            if (text.IsOpenTo(context.Reader) && text.Node.Analyzed(text.Name, document.Language) is { } analyzed)
            {
                best = Math.Max(best, Score(analyzed, sought));
            }
        }
        return boost * best;
    }

    /// <summary>Whether a word in the text is one of those searched for.</summary>
    public bool Hits(string term, string language, SearchContext context)
    {
        foreach (var alternative in For(language, context).Alternatives)
        {
            foreach (var wanted in alternative.Words)
            {
                if (wanted == term || (fuzzy && EditDistance.IsClose(wanted, term)))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private bool Fits(AnalyzedText text, Phrase sought)
    {
        sought.Texts++;
        sought.Length += text.Length;
        var fits = false;
        foreach (var terms in sought.Alternatives)
        {
            terms.LookUp();
            if (asPhrase)
            {
                fits |= text.HasPhrase(terms.Numbers) || (fuzzy && HasAll(text, terms));
                continue;
            }
            for (var i = 0; i < terms.Numbers.Length; i++)
            {
                if (Count(text, terms, i) > 0)
                {
                    terms.Frequency[i]++;
                    fits = true;
                }
            }
        }
        return fits;
    }

    private bool HasAll(AnalyzedText text, Terms terms)
    {
        for (var i = 0; i < terms.Numbers.Length; i++)
        {
            if (Count(text, terms, i) == 0)
            {
                return false;
            }
        }
        return terms.Numbers.Length > 0;
    }

    private int Count(AnalyzedText text, Terms terms, int i)
    {
        var count = text.Count(terms.Numbers[i]);
        if (count > 0 || !fuzzy)
        {
            return count;
        }
        foreach (var other in text.Terms)
        {
            if (terms.IsClose(i, other))
            {
                count = Math.Max(count, text.Count(other));
            }
        }
        return count;
    }

    private double Score(AnalyzedText text, Phrase sought)
    {
        var average = Math.Max(1, (double)sought.Length / Math.Max(1, sought.Texts));
        var best = 0.0;
        foreach (var terms in sought.Alternatives)
        {
            var score = 0.0;
            var found = 0;
            for (var i = 0; i < terms.Numbers.Length; i++)
            {
                var count = Count(text, terms, i);
                if (count == 0)
                {
                    continue;
                }
                found++;
                var frequency = Math.Max(1, terms.Frequency[i]);
                var rarity = Math.Log(1 + ((sought.Texts - frequency + 0.5) / (frequency + 0.5)));
                score += Math.Max(rarity, 0.01) * count * (Saturation + 1) / (count + (Saturation * (1 - LengthWeight + (LengthWeight * text.Length / average))));
            }
            if (found == 0)
            {
                continue;
            }
            var isTogether = found == terms.Numbers.Length && text.HasPhrase(terms.Numbers);
            if (asPhrase && !isTogether && !fuzzy)
            {
                continue;
            }
            // The whole text is better than the phrase in it, which is better than all the words, which is better than some.
            if (found == terms.Numbers.Length)
            {
                score *= !isTogether ? 1.5 : text.Length == terms.Numbers.Length ? 4 : terms.Numbers.Length > 1 ? 2.5 : 1.5;
            }
            best = Math.Max(best, score);
        }
        return best;
    }

    /// <summary>The phrase, cut into the stems that the language of the document has.</summary>
    private Phrase For(string language, SearchContext context)
    {
        if (!_byLanguage.TryGetValue(language, out var sought))
        {
            _byLanguage[language] = sought = new Phrase(
                [.. context.Synonyms.Expand(phrase, synonyms, language).Select(alternative => Words.Terms(alternative, language, keepStopWords: asPhrase)).Where(words => words.Count > 0).Select(words => new Terms(words, context.Cancelled))]);
        }
        return sought;
    }

    private sealed class Phrase(IReadOnlyList<Terms> alternatives)
    {
        public IReadOnlyList<Terms> Alternatives { get; } = alternatives;

        /// <summary>How many texts were looked at.</summary>
        public int Texts { get; set; }

        /// <summary>How many words those have in all.</summary>
        public long Length { get; set; }
    }

    /// <summary>One way to say what is searched for.</summary>
    private sealed class Terms(IReadOnlyList<string> words, CancellationToken cancelled)
    {
        /// <summary>For each word, what is known about all the others: nothing yet, close, or not.</summary>
        private readonly byte[]?[] _close = new byte[]?[words.Count];
        private int _known;

        public IReadOnlyList<string> Words { get; } = words;

        /// <summary>The numbers of the words, or -1 for one that no text has so far.</summary>
        public int[] Numbers { get; } = [.. words.Select(_ => -1)];

        /// <summary>How many texts each word is in.</summary>
        public int[] Frequency { get; } = new int[words.Count];

        /// <summary>A text is not analyzed until it is searched, so words can turn up along the way.</summary>
        public void LookUp()
        {
            if (Vocabulary.Count is var count && count == _known)
            {
                return;
            }
            _known = count;
            for (var i = 0; i < Numbers.Length; i++)
            {
                if (Numbers[i] < 0)
                {
                    Numbers[i] = Vocabulary.Find(Words[i]);
                }
            }
        }

        /// <summary>Whether another word is nearly this one. Remembered, because the texts share most of their words.</summary>
        public bool IsClose(int wanted, int other)
        {
            ref var known = ref _close[wanted];
            if (known is null || other >= known.Length)
            {
                Array.Resize(ref known, Math.Max(other + 1, Vocabulary.Count));
            }
            if (known[other] == 0)
            {
                cancelled.ThrowIfCancellationRequested();
                known[other] = EditDistance.IsClose(Words[wanted], Vocabulary.Term(other)) ? (byte)1 : (byte)2;
            }
            return known[other] == 1;
        }
    }
}

/// <summary>Turns a <c>where</c> argument into conditions.</summary>
internal static class ConditionBuilder
{
    private const int MaxPatternLength = 1000;

    public static Condition? Build(IReadOnlyDictionary<string, object?>? where, GraphType input, Synonyms synonyms, Budget budget) => Parts(where, input, synonyms, budget) switch
    {
        [] => null,
        [var single] => single,
        var several => new AllOf(several),
    };

    private static List<Condition> Parts(IReadOnlyDictionary<string, object?>? where, GraphType input, Synonyms synonyms, Budget budget)
    {
        var parts = new List<Condition>();
        foreach (var (name, value) in where ?? new Dictionary<string, object?>())
        {
            budget.Condition((value as IReadOnlyList<object?>)?.Count ?? 0);
            switch (name, value)
            {
                case (_, null):
                    break;
                case ("_and", IReadOnlyList<object?> all):
                    parts.AddRange(Each(all, input, synonyms, budget));
                    break;
                case ("_or", IReadOnlyList<object?> any) when Each(any, input, synonyms, budget) is { Count: > 0 } alternatives:
                    parts.Add(new AnyOf(alternatives));
                    break;
                case ("_not", IReadOnlyList<object?> none) when Each(none, input, synonyms, budget) is { Count: > 0 } unwanted:
                    parts.Add(new NoneOf(unwanted));
                    break;
                case (_, IReadOnlyDictionary<string, object?> operators):
                    var type = input.Fields[name].Type.Named;
                    if (IsFilter(type))
                    {
                        parts.AddRange(Operators(name == "_fulltext" ? null : name, type, operators, synonyms, budget));
                    }
                    else if (Parts(operators, type, synonyms, budget) is { Count: > 0 } inner)
                    {
                        parts.Add(new Inside(name, inner.Count == 1 ? inner[0] : new AllOf(inner), OnlyRulesOut(operators)));
                    }
                    break;
            }
        }
        return parts;
    }

    private static List<Condition> Each(IReadOnlyList<object?> items, GraphType input, Synonyms synonyms, Budget budget) =>
        [.. items.OfType<IReadOnlyDictionary<string, object?>>().Select(item => Build(item, input, synonyms, budget)).OfType<Condition>()];

    private static bool IsFilter(GraphType type) => type.Name is "StringFilterInput" or "SearchableStringFilterInput" or "IntFilterInput" or "FloatFilterInput" or "BoolFilterInput" or "DateFilterInput";

    /// <summary>Something that is not there cannot be equal to anything, so it passes when all that is asked is to rule out values.</summary>
    private static bool OnlyRulesOut(IReadOnlyDictionary<string, object?> operators) => operators.Where(pair => pair.Value is not null).All(pair => pair switch
    {
        { Key: "notEq" or "notIn" or "_not" } => true,
        { Key: "exist", Value: false } => true,
        { Value: IReadOnlyDictionary<string, object?> inner } => OnlyRulesOut(inner),
        _ => false,
    });

    private static IEnumerable<Condition> Operators(string? name, GraphType type, IReadOnlyDictionary<string, object?> operators, Synonyms synonyms, Budget budget)
    {
        var boost = Number(operators.GetValueOrDefault("boost")) ?? 1;
        var fuzzy = operators.GetValueOrDefault("fuzzy") is true;
        var slots = operators.GetValueOrDefault("synonyms") is IReadOnlyList<object?> named ? named.Select(slot => slot is "TWO" ? 2 : 1).Distinct().ToList() : [];
        foreach (var (operation, value) in operators)
        {
            if (value is null || operation is "boost" or "fuzzy" or "synonyms")
            {
                continue;
            }
            budget.Condition((value as IReadOnlyList<object?>)?.Count ?? 0);
            if (operation is "match" or "contains")
            {
                budget.Text((string)value, fuzzy);
                yield return new TextCondition(name, (string)value, operation == "contains", fuzzy, slots, boost);
                continue;
            }
            // Searching everything for a word is the only sensible thing the other operators can mean without a field.
            if (name is null)
            {
                if (value is string phrase && operation is "eq" or "like" or "startsWith")
                {
                    budget.Text(phrase, fuzzy);
                    yield return new TextCondition(null, phrase.Replace("%", "", StringComparison.Ordinal), operation == "eq", fuzzy, slots, boost);
                }
                continue;
            }
            if (operation is "eq" or "in" && (fuzzy || slots.Count > 0))
            {
                foreach (var text in Node.Each(value).OfType<string>())
                {
                    budget.Text(text, fuzzy);
                }
            }
            yield return operation switch
            {
                "exist" => new Exists(name, (bool)value, boost),
                "factor" => new Weight(name, Factor((IReadOnlyDictionary<string, object?>)value)),
                "decay" => new Weight(name, Decay((IReadOnlyDictionary<string, object?>)value)),
                "notEq" => new Comparison(name, Equal(value), boost, negative: true),
                "notIn" => new Comparison(name, In(value), boost, negative: true),
                "in" => new Comparison(name, fuzzy || slots.Count > 0 ? AnyEqual(((IReadOnlyList<object?>)value).OfType<string>().SelectMany(item => synonyms.Expand(item, slots, ""))) : In(value), boost),
                "eq" => new Comparison(name, value is string text && (fuzzy || slots.Count > 0) ? AnyEqual(synonyms.Expand(text, slots, "")) : Equal(value), boost),
                "startsWith" => new Comparison(name, actual => actual is string text && text.StartsWith((string)value, StringComparison.OrdinalIgnoreCase), boost),
                "endsWith" => new Comparison(name, actual => actual is string text && text.EndsWith((string)value, StringComparison.OrdinalIgnoreCase), boost),
                "like" => new Comparison(name, Like((string)value, type.Name == "SearchableStringFilterInput", budget.Cancelled), boost),
                "gt" => new Comparison(name, actual => Compare(actual, value) > 0, boost),
                "gte" => new Comparison(name, actual => Compare(actual, value) >= 0, boost),
                "lt" => new Comparison(name, actual => Compare(actual, value) < 0, boost),
                "lte" => new Comparison(name, actual => Compare(actual, value) <= 0, boost),
                _ => throw new InvalidOperationException($"The operator {operation} is in the schema, but nothing answers it."),
            };
        }

        Func<object, bool> AnyEqual(IEnumerable<string> accepted)
        {
            var values = accepted.ToList();
            return actual => actual is string text && values.Any(wanted => string.Equals(wanted, text, StringComparison.OrdinalIgnoreCase) || (fuzzy && EditDistance.IsClose(wanted.ToLowerInvariant(), text.ToLowerInvariant())));
        }
    }

    private static Func<object, bool> Equal(object wanted) => wanted is string text
        ? actual => actual is string other && string.Equals(text, other, StringComparison.OrdinalIgnoreCase)
        : actual => wanted is bool ? wanted.Equals(actual) : Compare(actual, wanted) == 0;

    private static Func<object, bool> In(object value)
    {
        var items = (IReadOnlyList<object?>)value;
        var texts = items.OfType<string>().ToHashSet(StringComparer.Ordinal);
        var numbers = items.Select(Number).OfType<double>().ToHashSet();
        return actual => actual is string text ? texts.Contains(text) : Number(actual) is { } number && numbers.Contains(number);
    }

    /// <summary>Null when the two cannot be compared.</summary>
    public static int? Compare(object? left, object? right) => (left, right) switch
    {
        (DateTime a, DateTime b) => a.CompareTo(b),
        (string a, string b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase),
        (bool a, bool b) => a.CompareTo(b),
        _ => Number(left) is { } x && Number(right) is { } y ? x.CompareTo(y) : null,
    };

    public static double? Number(object? value) => value switch
    {
        double number => number,
        long number => number,
        int number => number,
        decimal number => (double)number,
        _ => null,
    };

    /// <summary><c>%</c> stands for any text, and <c>_</c> for any character. In text that is searched, the start of a word will do.</summary>
    private static Func<object, bool> Like(string pattern, bool inWords, CancellationToken cancelled)
    {
        if (pattern.Length > MaxPatternLength)
        {
            throw new GraphQueryException($"The pattern for 'like' is longer than {MaxPatternLength} characters.", GraphError.BadInput);
        }
        if (inWords && pattern.StartsWith('%'))
        {
            throw new GraphQueryException($"The operator 'like' cannot start with a wildcard on a searchable field: \"{pattern}\".", GraphError.BadInput);
        }
        return actual =>
        {
            if (actual is not string text)
            {
                return false;
            }
            return Wildcard(text, pattern, cancelled) || (inWords && Words.Split(text).Any(word => Wildcard(text.AsSpan(word.Start, word.Length), pattern, cancelled)));
        };
    }

    /// <summary>Goes back to the last <c>%</c> when the rest does not fit, which keeps it fast for any pattern.</summary>
    private static bool Wildcard(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, CancellationToken cancelled)
    {
        int t = 0, p = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '%')
            {
                star = p++;
                mark = t;
            }
            else if (p < pattern.Length && (pattern[p] == '_' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(text[t])))
            {
                p++;
                t++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
                if (mark % 1024 == 0)
                {
                    cancelled.ThrowIfCancellationRequested();
                }
            }
            else
            {
                return false;
            }
        }
        return pattern[p..].Trim('%').IsEmpty;
    }

    private static Func<object, double> Factor(IReadOnlyDictionary<string, object?> factor)
    {
        var multiplier = Number(factor.GetValueOrDefault("value")) ?? 1;
        var modifier = factor.GetValueOrDefault("modifier") as string;
        return actual =>
        {
            var number = (Number(actual) ?? 0) * multiplier;
            var weight = modifier switch
            {
                "LOG" => Math.Log10(1 + Math.Max(0, number)),
                "SQUARE" => number * number,
                "SQRT" => Math.Sqrt(Math.Max(0, number)),
                "RECIPROCAL" => number == 0 ? 0 : 1 / number,
                _ => number,
            };
            return double.IsFinite(weight) ? weight : 0;
        };
    }

    /// <summary>One at the origin, and <c>rate</c> when the date is <c>scale</c> days away from it.</summary>
    private static Func<object, double> Decay(IReadOnlyDictionary<string, object?> decay)
    {
        var origin = decay.GetValueOrDefault("origin") as DateTime? ?? DateTime.UtcNow;
        var scale = Math.Max(1, Number(decay.GetValueOrDefault("scale")) ?? 10);
        var rate = Number(decay.GetValueOrDefault("rate")) is { } given and > 0 and < 1 ? given : 0.5;
        return actual => actual is DateTime date ? Math.Exp(Math.Log(rate) * Math.Pow((date - origin).TotalDays / scale, 2)) : 0;
    }
}

/// <summary>How many letters have to be added, removed, changed or swapped to get from one word to another.</summary>
internal static class EditDistance
{
    /// <summary>Short words have to be spelled right, words of three to five letters may have one mistake, and longer ones two.</summary>
    public static bool IsClose(string wanted, string actual)
    {
        // Longer than that is not a word, and comparing two of those takes long.
        var allowed = wanted.Length is < 3 or > 200 ? 0 : wanted.Length < 6 ? 1 : 2;
        return Math.Abs(wanted.Length - actual.Length) <= allowed && (wanted == actual || (allowed > 0 && Between(wanted, actual) <= allowed));
    }

    private static int Between(string a, string b)
    {
        var (before, last, next) = (new int[b.Length + 1], new int[b.Length + 1], new int[b.Length + 1]);
        for (var j = 0; j <= b.Length; j++)
        {
            last[j] = j;
        }
        for (var i = 1; i <= a.Length; i++)
        {
            next[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                next[j] = Math.Min(Math.Min(next[j - 1] + 1, last[j] + 1), last[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    next[j] = Math.Min(next[j], before[j - 2] + 1);
                }
            }
            (before, last, next) = (last, next, before);
        }
        return last[b.Length];
    }
}

/// <summary>How dates are written, everywhere.</summary>
internal static class Dates
{
    public static string Write(DateTime date) => date.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
