using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Search;

/// <summary>The arguments of a search, read once.</summary>
internal sealed class SearchRequest
{
    private const int MaxLimit = 100;
    private const int MaxOffset = 10_000;

    public SearchRequest(GraphField field, IReadOnlyDictionary<string, object?> arguments)
    {
        Type = field.Name;
        Field = field;
        Where = arguments.GetValueOrDefault("where") as IReadOnlyDictionary<string, object?>;
        OrderBy = arguments.GetValueOrDefault("orderBy") as IReadOnlyDictionary<string, object?>;
        Ids = (arguments.GetValueOrDefault("ids") as IReadOnlyList<object?>)?.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        Languages = Locales(arguments.GetValueOrDefault("locale") as IReadOnlyList<object?>);
        Cursor = arguments.GetValueOrDefault("cursor") as string;
        Track = arguments.GetValueOrDefault("track") as string;
        Limit = (int)Math.Clamp((long)arguments["limit"]!, 0, MaxLimit);
        Skip = (int)Math.Clamp((long)arguments["skip"]!, 0, int.MaxValue);
        if (Cursor is null && (long)Skip + Limit > MaxOffset)
        {
            throw new GraphQueryException($"The sum of 'skip' and 'limit' cannot be more than {MaxOffset}. Use 'cursor' to go further.", GraphError.BadInput);
        }
        if (arguments.GetValueOrDefault("pinned") is IReadOnlyDictionary<string, object?> pinned && pinned.GetValueOrDefault("phrase") is string { Length: > 0 } phrase)
        {
            PinnedPhrase = phrase;
            PinnedCollections = (pinned.GetValueOrDefault("collections") as IReadOnlyList<object?>)?.OfType<string>().ToList();
        }
        if (arguments.GetValueOrDefault("variation") is IReadOnlyDictionary<string, object?> variation)
        {
            VariationMode = variation.GetValueOrDefault("include") as string ?? "NONE";
            Variations = (variation.GetValueOrDefault("value") as IReadOnlyList<object?>)?.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            IncludesOriginal = variation.GetValueOrDefault("includeOriginal") is true;
        }
    }

    /// <summary>The content type searched for, or "Data" for all.</summary>
    public string Type { get; }

    public GraphField Field { get; }

    public IReadOnlyDictionary<string, object?>? Where { get; }

    public IReadOnlyDictionary<string, object?>? OrderBy { get; }

    public IReadOnlySet<string>? Ids { get; }

    /// <summary>Written the way the query does, with underscores. Null means any language.</summary>
    public IReadOnlySet<string>? Languages { get; }

    public string? Cursor { get; }

    public string? Track { get; }

    public int Limit { get; }

    public int Skip { get; }

    public string? PinnedPhrase { get; }

    public IReadOnlyList<string>? PinnedCollections { get; }

    private string VariationMode { get; } = "NONE";

    private HashSet<string>? Variations { get; }

    private bool IncludesOriginal { get; }

    public GraphType WhereType => Field.Argument("where")!.Type;

    public GraphType OrderByType => Field.Argument("orderBy")!.Type;

    public bool AcceptsVariation(Document document) => document.Variation is null
        ? VariationMode != "SOME" || IncludesOriginal
        : VariationMode == "ALL" || (VariationMode == "SOME" && Variations?.Contains(document.Variation) == true);

    private static HashSet<string>? Locales(IReadOnlyList<object?>? locales)
    {
        var wanted = locales?.OfType<string>().Select(locale => locale == "NEUTRAL" ? "" : locale).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return wanted is null or { Count: 0 } || wanted.Contains("ALL") ? null : wanted;
    }
}
