using System.Globalization;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Search;

/// <summary>One facet asked for: which field, and what to do with it.</summary>
internal sealed record FacetRequest(string[] Path, FieldRole Role, IReadOnlyDictionary<string, object?> Arguments)
{
    public IReadOnlySet<string>? Filters { get; } = (Arguments.GetValueOrDefault("filters") as IReadOnlyList<object?>)?.OfType<string>().ToHashSet(StringComparer.Ordinal) is { Count: > 0 } filters ? filters : null;
}

/// <summary>All facets of a search. A filter on one narrows the results and the other facets, but not that facet itself, so the reader can still choose something else.</summary>
internal sealed class FacetSelection(IReadOnlyList<FacetRequest> facets)
{
    private const int MaxLimit = 1000;
    private const int MaxRanges = 1000;

    public static FacetSelection None { get; } = new([]);

    public bool HasFilters { get; } = facets.Any(facet => facet.Filters is not null);

    public bool Accepts(Node node, Reader reader, FacetRequest? except = null) =>
        facets.All(facet => facet == except || facet.Filters is null || Paths.Values(node, facet.Path, reader).Any(value => facet.Filters.Contains(Name(value))));

    public IReadOnlyList<(string Name, int Count)> Count(FacetRequest facet, IReadOnlyList<Hit> matches, Reader reader, CancellationToken cancelled)
    {
        var documents = matches.Select(hit => hit.Document.Root).Where(node => !HasFilters || Accepts(node, reader, facet)).TakeWhile(_ => !cancelled.IsCancellationRequested);
        if (facet.Arguments.GetValueOrDefault("ranges") is IReadOnlyList<object?> { Count: > 0 } ranges)
        {
            if (ranges.Count > MaxRanges)
            {
                throw new GraphQueryException($"A facet cannot have more than {MaxRanges} ranges.", GraphError.BadInput);
            }
            return Ranges(documents, facet, ranges, reader);
        }

        var counts = new Dictionary<object, int>();
        var seen = new HashSet<object>();
        foreach (var node in documents)
        {
            seen.Clear();
            foreach (var value in Paths.Values(node, facet.Path, reader))
            {
                var bucket = value is DateTime date ? Round(date, facet.Arguments) : value;
                if (seen.Add(bucket))
                {
                    counts[bucket] = counts.GetValueOrDefault(bucket) + 1;
                }
            }
        }

        if (facet.Role == FieldRole.DateFacet)
        {
            return [.. counts.OrderBy(pair => (DateTime)pair.Key).Select(pair => (Name(pair.Key), pair.Value))];
        }
        var descending = facet.Arguments.GetValueOrDefault("orderBy") is not "ASC";
        var byValue = facet.Arguments.GetValueOrDefault("orderType") is "VALUE";
        var values = Comparer<object>.Create((a, b) => a is string x && b is string y ? string.CompareOrdinal(x, y) : ConditionBuilder.Compare(a, b) ?? 0);
        var ordered = (byValue, descending) switch
        {
            (true, true) => counts.OrderByDescending(pair => pair.Key, values),
            (true, false) => counts.OrderBy(pair => pair.Key, values),
            (false, true) => counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, values),
            (false, false) => counts.OrderBy(pair => pair.Value).ThenBy(pair => pair.Key, values),
        };
        var limit = (int)Math.Clamp(facet.Arguments.GetValueOrDefault("limit") as long? ?? 10, 0, MaxLimit);
        return [.. ordered.Take(limit).Select(pair => (Name(pair.Key), pair.Value))];
    }

    private static List<(string Name, int Count)> Ranges(IEnumerable<Node> documents, FacetRequest facet, IReadOnlyList<object?> ranges, Reader reader)
    {
        var limits = ranges.OfType<IReadOnlyDictionary<string, object?>>().Select(range => (From: ConditionBuilder.Number(range.GetValueOrDefault("from")), To: ConditionBuilder.Number(range.GetValueOrDefault("to")))).ToList();
        var counts = new int[limits.Count];
        foreach (var node in documents)
        {
            var numbers = Paths.Values(node, facet.Path, reader).Select(ConditionBuilder.Number).OfType<double>().ToList();
            for (var i = 0; i < counts.Length; i++)
            {
                if (numbers.Any(number => (limits[i].From is not { } from || number >= from) && (limits[i].To is not { } to || number < to)))
                {
                    counts[i]++;
                }
            }
        }
        return [.. limits.Select((limit, i) => ($"[{Edge(limit.From)},{Edge(limit.To)})", counts[i]))];

        static string Edge(double? edge) => edge?.ToString(CultureInfo.InvariantCulture) ?? "";
    }

    private static DateTime Round(DateTime date, IReadOnlyDictionary<string, object?> arguments)
    {
        var step = Math.Max(1, arguments.GetValueOrDefault("value") as long? ?? 1);
        switch (arguments.GetValueOrDefault("unit") as string)
        {
            case "YEAR":
                return new DateTime(Math.Max(1, date.Year - (int)(date.Year % step)), 1, 1, 0, 0, 0, DateTimeKind.Utc);
            case "MONTH":
                var months = (date.Year * 12L) + date.Month - 1;
                months = Math.Max(12, months - (months % step));
                return new DateTime((int)(months / 12), (int)(months % 12) + 1, 1, 0, 0, 0, DateTimeKind.Utc);
            case var unit:
                var size = unit switch { "HOUR" => TimeSpan.TicksPerHour, "MINUTE" => TimeSpan.TicksPerMinute, _ => TimeSpan.TicksPerDay };
                step = Math.Min(step, long.MaxValue / size);
                var since = date.Ticks - DateTime.UnixEpoch.Ticks;
                var start = since - (((since % (size * step)) + (size * step)) % (size * step));
                return new DateTime(Math.Max(0, DateTime.UnixEpoch.Ticks + start), DateTimeKind.Utc);
        }
    }

    private static string Name(object value) => value switch
    {
        string text => text,
        bool flag => flag ? "true" : "false",
        DateTime date => date.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };
}

/// <summary>Suggests values that begin with what the reader has typed so far, or have a word that does.</summary>
internal static class Autocomplete
{
    public static IReadOnlyList<string> Suggest(IReadOnlyList<Hit> matches, string[] path, string typed, int limit, Reader reader, CancellationToken cancelled)
    {
        if (typed.Length == 0)
        {
            return [];
        }
        return
        [
            .. matches.TakeWhile(_ => !cancelled.IsCancellationRequested).SelectMany(hit => Paths.Values(hit.Document.Root, path, reader)).OfType<string>()
                .Where(value => value.StartsWith(typed, StringComparison.OrdinalIgnoreCase) || Words.Split(value).Any(word => value.AsSpan(word.Start).StartsWith(typed, StringComparison.OrdinalIgnoreCase)))
                .GroupBy(value => value, StringComparer.Ordinal)
                .OrderByDescending(group => group.Key.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ThenByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal)
                .Take(Math.Clamp(limit, 0, 1000))
                .Select(group => group.Key),
        ];
    }
}
