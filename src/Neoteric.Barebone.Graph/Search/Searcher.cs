using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Search;

internal readonly record struct Hit(Document Document, double Score);

/// <summary>Only the documents linked from another one, through these two fields.</summary>
internal sealed record LinkConstraint(string Field, IReadOnlyList<string> Keys);

/// <summary>What a search found. Totals, facets and suggestions are worked out when asked for.</summary>
internal sealed class SearchResult
{
    public required SearchRequest Request { get; init; }

    public required SearchContext Context { get; init; }

    /// <summary>The page asked for.</summary>
    public required IReadOnlyList<Hit> Items { get; init; }

    /// <summary>Everything the conditions fit, before the filters of the facets.</summary>
    public required IReadOnlyList<Hit> Matches { get; init; }

    public required int Total { get; init; }

    public required FacetSelection Facets { get; init; }

    public required string? NextCursor { get; init; }

    public required IReadOnlyList<TextCondition> Phrases { get; init; }
}

/// <summary>Finds, ranks and sorts documents.</summary>
internal static class Searcher
{
    public static SearchResult Run(Snapshot snapshot, Reader reader, SearchRequest request, FacetSelection facets, LinkConstraint? link, Budget budget)
    {
        var context = new SearchContext(snapshot.Schema, snapshot.Resources.Synonyms, reader, budget);
        var cancelled = budget.Cancelled;
        var condition = ConditionBuilder.Build(request.Where, request.WhereType, context.Synonyms, budget);
        var order = Ordering.Read(request.OrderBy);

        var matches = new List<Hit>();
        foreach (var document in snapshot.Candidates(request, reader, link))
        {
            cancelled.ThrowIfCancellationRequested();
            if (Accepts(document, request, reader, link) && (condition is null || condition.Matches(document.Root, document, context)))
            {
                matches.Add(new Hit(document, 1));
            }
        }

        if (condition is not null && order.UsesScore)
        {
            // Only now is it known how rare each word is, which is what the ranking is based on.
            for (var i = 0; i < matches.Count; i++)
            {
                cancelled.ThrowIfCancellationRequested();
                matches[i] = matches[i] with { Score = condition.Score(matches[i].Document.Root, matches[i].Document, context) };
            }
        }
        if (order.MinimumScore is { } minimum)
        {
            matches.RemoveAll(hit => hit.Score < minimum);
        }

        var found = facets.HasFilters ? [.. matches.Where(hit => facets.Accepts(hit.Document.Root, reader))] : matches;
        IReadOnlyList<Hit> ordered = found;
        var needsAll = request.Cursor is not null || request.PinnedPhrase is not null;
        var offset = request.Cursor is null ? request.Skip : Cursor.Read(request.Cursor, snapshot);
        if (request.Limit > 0)
        {
            ordered = needsAll ? order.Sort(found, reader) : order.Take(found, offset + request.Limit, reader);
        }
        if (request.PinnedPhrase is not null)
        {
            ordered = snapshot.Resources.Pin(ordered, request, document => Accepts(document, request, reader, link), snapshot, reader);
        }

        var items = request.Limit == 0 ? [] : ordered.Skip(offset).Take(request.Limit).ToList();
        return new SearchResult
        {
            Request = request,
            Context = context,
            Items = items,
            Matches = matches,
            Total = Math.Max(found.Count, needsAll ? ordered.Count : 0),
            Facets = facets,
            NextCursor = request.Cursor is null ? null : items.Count == 0 ? "" : Cursor.Write(offset + items.Count, snapshot),
            Phrases = condition?.Phrases.ToList() ?? [],
        };
    }

    private static bool Accepts(Document document, SearchRequest request, Reader reader, LinkConstraint? link) =>
        reader.CanSee(document.Visibility)
        && (request.Type == "Data" || document.Types.Contains(request.Type))
        && request.AcceptsVariation(document)
        && (request.Languages is null || request.Languages.Contains(SchemaBuilder.LocaleName(document.Language)))
        && (request.Ids is null || request.Ids.Contains(document.Id))
        && (link is null || (document.Root["_metadata"] as Node)?[link.Field] is string key && link.Keys.Contains(key));
}

/// <summary>Marks how far a reader has come. It says everything itself, so any server can take the next request.</summary>
internal static class Cursor
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public static string Write(int offset, Snapshot snapshot)
    {
        Span<byte> bytes = stackalloc byte[12];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes, offset);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(bytes[4..], DateTime.UtcNow.Ticks);
        return Convert.ToBase64String(bytes);
    }

    public static int Read(string cursor, Snapshot snapshot)
    {
        if (cursor.Length == 0)
        {
            return 0;
        }
        Span<byte> bytes = stackalloc byte[12];
        if (!Convert.TryFromBase64String(cursor, bytes, out var written) || written != bytes.Length)
        {
            throw new GraphQueryException("The cursor is not valid.", GraphError.BadInput);
        }
        var offset = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes);
        var ticks = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(bytes[4..]);
        if (offset < 0 || ticks < 0 || ticks > DateTime.MaxValue.Ticks || DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc) > Lifetime)
        {
            throw new GraphQueryException("The cursor has expired.", GraphError.BadInput);
        }
        return offset;
    }
}

/// <summary>How the results are sorted: by what is written first, and by the next where that is equal.</summary>
internal sealed class Ordering
{
    private static readonly Comparer<Hit> ByScore = Comparer<Hit>.Create((a, b) => b.Score.CompareTo(a.Score));

    private readonly List<(string[] Path, bool Descending)> _fields = [];

    /// <summary>How many of the fields come before the score.</summary>
    private int? _scoreAfter;
    private string _ranking = "RELEVANCE";

    public double? MinimumScore { get; private set; }

    /// <summary>The score can be asked for even when the order comes from fields.</summary>
    public bool UsesScore => _ranking != "DOC";

    public static Ordering Read(IReadOnlyDictionary<string, object?>? orderBy)
    {
        var ordering = new Ordering();
        ordering.Add(orderBy, []);
        if (ordering.MinimumScore is not null)
        {
            ordering._scoreAfter ??= 0;
        }
        return ordering;
    }

    public List<Hit> Sort(IReadOnlyList<Hit> hits, Reader reader) => [.. hits.Select((hit, index) => new Entry(hit, index, Values(hit, reader))).Order(Comparer<Entry>.Create(Compare)).Select(entry => entry.Hit)];

    /// <summary>The first few in order. Sorts no more than it has to, since most searches match far more than they show.</summary>
    public IReadOnlyList<Hit> Take(List<Hit> hits, int count, Reader reader)
    {
        if (_fields.Count == 0 && (!UsesScore || hits.TrueForAll(hit => hit.Score == hits[0].Score)))
        {
            return hits;
        }
        if (count >= hits.Count / 2)
        {
            return Sort(hits, reader);
        }
        var comparer = Comparer<Entry>.Create(Compare);
        var worstFirst = new PriorityQueue<Entry, Entry>(count + 1, Comparer<Entry>.Create((a, b) => comparer.Compare(b, a)));
        for (var i = 0; i < hits.Count; i++)
        {
            var entry = new Entry(hits[i], i, Values(hits[i], reader));
            if (worstFirst.Count < count)
            {
                worstFirst.Enqueue(entry, entry);
            }
            else if (count > 0 && comparer.Compare(entry, worstFirst.Peek()) < 0)
            {
                worstFirst.EnqueueDequeue(entry, entry);
            }
        }
        var best = new Hit[worstFirst.Count];
        for (var i = best.Length - 1; i >= 0; i--)
        {
            best[i] = worstFirst.Dequeue().Hit;
        }
        return best;
    }

    private void Add(IReadOnlyDictionary<string, object?>? orderBy, string[] path)
    {
        foreach (var (name, value) in orderBy ?? new Dictionary<string, object?>())
        {
            switch (name, value)
            {
                case ("_ranking", string ranking):
                    (_ranking, _scoreAfter) = (ranking, _fields.Count);
                    break;
                case ("_minimumScore", { } score):
                    MinimumScore = ConditionBuilder.Number(score);
                    break;
                case (_, IReadOnlyDictionary<string, object?> inner):
                    Add(inner, [.. path, name]);
                    break;
                case (_, "ASC" or "DESC"):
                    _fields.Add(([.. path, name], value is "DESC"));
                    break;
            }
        }
    }

    /// <summary>Of several values, the highest counts when the highest comes first, and otherwise the lowest.</summary>
    private object?[] Values(Hit hit, Reader reader)
    {
        if (_fields.Count == 0)
        {
            return [];
        }
        var values = new object?[_fields.Count];
        for (var i = 0; i < values.Length; i++)
        {
            var (path, descending) = _fields[i];
            if (Paths.TrySingle(hit.Document.Root, path, reader, out values[i]))
            {
                continue;
            }
            foreach (var value in Paths.Values(hit.Document.Root, path, reader))
            {
                if (values[i] is null || (ConditionBuilder.Compare(value, values[i]) is { } difference && (descending ? difference > 0 : difference < 0)))
                {
                    values[i] = value;
                }
            }
        }
        return values;
    }

    private int Compare(Entry a, Entry b)
    {
        var scoreAfter = _scoreAfter ?? _fields.Count;
        for (var i = 0; i <= _fields.Count; i++)
        {
            if (i == scoreAfter)
            {
                // DOC is the order the items were made in, where no two are equal.
                var byScore = UsesScore ? ByScore.Compare(a.Hit, b.Hit) : _scoreAfter is null ? 0 : a.Index.CompareTo(b.Index);
                if (byScore != 0)
                {
                    return byScore;
                }
            }
            if (i == _fields.Count)
            {
                break;
            }
            var (x, y) = (a.Values[i], b.Values[i]);
            var difference = (x, y) switch
            {
                (null, null) => 0,
                (null, _) => 1,
                (_, null) => -1,
                _ => (_fields[i].Descending ? -1 : 1) * (ConditionBuilder.Compare(x, y) ?? 0),
            };
            if (difference != 0)
            {
                return difference;
            }
        }
        return a.Index.CompareTo(b.Index);
    }

    private readonly record struct Entry(Hit Hit, int Index, object?[] Values);
}

internal static class Paths
{
    /// <summary>The value at a path without lists, which is most of them. Answers false when there can be several.</summary>
    public static bool TrySingle(Node node, string[] path, Reader reader, out object? value)
    {
        value = null;
        for (var i = 0; i < path.Length; i++)
        {
            switch (node[path[i]])
            {
                case IReadOnlyList<object?>:
                    return false;
                case Node child when i < path.Length - 1 && reader.CanSee(child):
                    node = child;
                    break;
                case { } found when i == path.Length - 1 && found is not Node:
                    value = found;
                    return true;
                default:
                    return true;
            }
        }
        return true;
    }

    /// <summary>All values at a path, through nested nodes and lists.</summary>
    public static IEnumerable<object> Values(Node node, string[] path, Reader reader, int from = 0)
    {
        foreach (var value in Node.Each(node[path[from]]))
        {
            if (from == path.Length - 1)
            {
                if (value is not (null or Node))
                {
                    yield return value;
                }
            }
            else if (value is Node child && reader.CanSee(child))
            {
                foreach (var inner in Values(child, path, reader, from + 1))
                {
                    yield return inner;
                }
            }
        }
    }
}
