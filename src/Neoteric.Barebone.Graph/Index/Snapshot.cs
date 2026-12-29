using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Resources;
using Neoteric.Barebone.Graph.Schema;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Index;

/// <summary>The content of the site at one moment. It never changes: an update makes a new one, so a query sees the same content from start to end.</summary>
internal sealed class Snapshot
{
    private readonly Entry[] _entries;
    private readonly Dictionary<Guid, Entry> _byKey;
    private readonly Lazy<ILookup<string, Entry>> _byContainer;
    private readonly Lazy<ILookup<string, Entry>> _byOwner;
    private readonly Lazy<ILookup<string, Entry>> _byAddress;
    private readonly Lazy<Dictionary<string, List<Document>>> _byType;
    private readonly Lazy<ILookup<Guid, Entry>> _around;
    private readonly Lazy<DateTime[]> _expiries;
    private readonly Lazy<ILookup<Guid, Entry>> _linking;

    public Snapshot(GraphSchema schema, IEnumerable<Entry> entries, SearchResources resources)
    {
        Schema = schema;
        Resources = resources;
        _entries = [.. entries.OrderBy(entry => entry.Link.ProviderName, StringComparer.Ordinal).ThenBy(entry => entry.Link.ID)];
        // The CMS makes sure that keys are unique, but something moved or restored can be there twice for a moment.
        _byKey = _entries.DistinctBy(entry => entry.Key).ToDictionary(entry => entry.Key);
        _byContainer = new(() => _entries.Where(entry => entry.Container is not null).ToLookup(entry => entry.Container!, StringComparer.OrdinalIgnoreCase));
        _byOwner = new(() => _entries.Where(entry => entry.Owner is not null).ToLookup(entry => entry.Owner!, StringComparer.OrdinalIgnoreCase));
        _byAddress = new(() => _entries.SelectMany(entry => AddressesOf(entry).Select(address => (address, entry))).ToLookup(pair => pair.address, pair => pair.entry, StringComparer.OrdinalIgnoreCase));
        _byType = new(ByType);
        _expiries = new(() => [.. _entries.SelectMany(entry => entry.Published).SelectMany(document => document.Visibility.Expires is { } expires ? document.Expiries.Append(expires) : document.Expiries).Distinct().Order()]);
        _around = new(() => _entries.SelectMany(entry => entry.Published.SelectMany(document => document.Contains).Distinct().Select(key => (key, entry))).ToLookup(pair => pair.key, pair => pair.entry));
        _linking = new(() => _entries.SelectMany(entry => entry.Published.SelectMany(document => document.LinksTo).Distinct().Select(key => (key, entry))).ToLookup(pair => pair.key, pair => pair.entry));
    }

    public GraphSchema Schema { get; }

    public SearchResources Resources { get; }

    public IReadOnlyList<Entry> Entries => _entries;

    public AnswerCache Answers { get; } = new();

    /// <summary>When the next item stops being published, which changes what a query finds without anybody saving anything.</summary>
    public DateTime NextExpiry()
    {
        var at = _expiries.Value.AsSpan().BinarySearch(DateTime.UtcNow);
        at = at < 0 ? ~at : at + 1;
        return at < _expiries.Value.Length ? _expiries.Value[at] : DateTime.MaxValue;
    }

    public Entry? Find(Guid key) => _byKey.GetValueOrDefault(key);

    public Document? Find(string id) =>
        id.Length >= 36 && Guid.TryParse(id.AsSpan(0, 36), out var key) && _byKey.TryGetValue(key, out var entry)
            ? entry.Published.FirstOrDefault(document => document.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? (id.EndsWith("_Published", StringComparison.OrdinalIgnoreCase) ? null : entry.All.FirstOrDefault(document => document.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            : null;

    /// <summary>The items that show this one.</summary>
    public IEnumerable<Entry> Around(Guid key) => _around.Value[key];

    /// <summary>The items with a draft in memory that shows this one.</summary>
    public IEnumerable<Entry> DraftsAround(Guid key) => _entries.Where(entry => entry.IsReading || (entry.HasAll && entry.All.Any(document => document.Contains.Contains(key))));

    /// <summary>What is shown inside others without being in Graph itself.</summary>
    public IEnumerable<Guid> Unlisted => _around.Value.Select(group => group.Key).Where(key => !_byKey.ContainsKey(key));

    /// <summary>The items in the folder that belongs to this one, "For this page" in the CMS.</summary>
    public IEnumerable<Entry> OwnedBy(Guid key) => _byOwner.Value[key.ToString("N")];

    /// <summary>The items that link to this one.</summary>
    public IEnumerable<Entry> LinkingTo(Guid key) => _linking.Value[key];

    /// <summary>As few documents as possible that can have what is searched for. The conditions still have to be tried on them.</summary>
    public IEnumerable<Document> Candidates(SearchRequest request, Reader reader, LinkConstraint? link)
    {
        var narrowed = link is null ? null : Lookup(link.Field, link.Keys);
        if (narrowed is null && request.Ids is { } ids)
        {
            narrowed = ids.Where(id => id.Length >= 36).Select(id => Guid.TryParse(id.AsSpan(0, 36), out var key) ? _byKey.GetValueOrDefault(key) : null).OfType<Entry>();
        }
        if (Narrow(request.Where, "", reader.SeesDrafts) is { } found && (narrowed is null || found.Count < 50))
        {
            narrowed = found;
        }
        if (narrowed is not null)
        {
            return narrowed.Distinct().OrderBy(entry => entry.Link.ProviderName, StringComparer.Ordinal).ThenBy(entry => entry.Link.ID).SelectMany(Documents);
        }
        if (reader.SeesDrafts)
        {
            return Everything();
        }
        return request.Type == "Data" ? _entries.SelectMany(entry => entry.Published) : _byType.Value.GetValueOrDefault(request.Type) ?? [];

        IEnumerable<Document> Documents(Entry entry) => reader.SeesDrafts ? entry.All : entry.Published;
    }

    /// <summary>All versions of everything. What is not in memory is read many at once, which is a lot faster than one by one, but not all at once: it may be more than there is room for.</summary>
    internal IEnumerable<Document> Everything()
    {
        foreach (var some in _entries.Chunk(1000))
        {
            var documents = new IReadOnlyList<Document>[some.Length];
            int[] missing = [.. Enumerable.Range(0, some.Length).Where(i => !some[i].HasAll)];
            if (missing.Length > 0)
            {
                Detached.ForEach(missing, (_, i) => documents[i] = some[i].ReadAll());
            }
            for (var i = 0; i < some.Length; i++)
            {
                foreach (var document in documents[i] ?? some[i].All)
                {
                    yield return document;
                }
            }
        }
    }

    /// <summary>Finds a condition that can be looked up directly. Null when there is none, and everything has to be gone through.</summary>
    private List<Entry>? Narrow(IReadOnlyDictionary<string, object?>? where, string path, bool withDrafts)
    {
        List<Entry>? best = null;
        foreach (var (name, value) in where ?? new Dictionary<string, object?>())
        {
            var entries = (name, value) switch
            {
                ("_and", IReadOnlyList<object?> all) => all.OfType<IReadOnlyDictionary<string, object?>>().Select(part => Narrow(part, path, withDrafts)).Where(part => part is not null).MinBy(part => part!.Count),
                ("_or", IReadOnlyList<object?> any) => Union([.. any.OfType<IReadOnlyDictionary<string, object?>>().Where(part => part.Count > 0).Select(part => Narrow(part, path, withDrafts))]),
                (_, IReadOnlyDictionary<string, object?> inner) => $"{path}{name}" is var full && full is "_metadata" or "_itemMetadata" or "_metadata.url" ? Narrow(inner, full + ".", withDrafts) : Values(inner) is { } values ? Lookup(full, values, withDrafts)?.ToList() : null,
                _ => null,
            };
            if (entries is not null && (best is null || entries.Count < best.Count))
            {
                best = entries;
            }
        }
        return best;

        static List<Entry>? Union(List<List<Entry>?> parts) => parts.Count == 0 || parts.Contains(null) ? null : [.. parts.SelectMany(part => part!).Distinct()];
    }

    /// <summary>The values that would do, when the condition is that plain.</summary>
    private static IReadOnlyList<string>? Values(IReadOnlyDictionary<string, object?> operators) =>
        operators.GetValueOrDefault("fuzzy") is true || operators.GetValueOrDefault("synonyms") is not null ? null
            : operators.GetValueOrDefault("eq") is string single ? [single]
            : operators.GetValueOrDefault("in") is IReadOnlyList<object?> several ? [.. several.OfType<string>()]
            : null;

    private IEnumerable<Entry>? Lookup(string field, IReadOnlyList<string> values, bool withDrafts = false) => field switch
    {
        "key" or "_metadata.key" or "_itemMetadata.key" => values.Select(value => Guid.TryParseExact(value, "N", out var key) ? _byKey.GetValueOrDefault(key) : null).OfType<Entry>(),
        "container" or "_metadata.container" => values.SelectMany(value => _byContainer.Value[value]),
        "owner" or "_metadata.owner" => values.SelectMany(value => _byOwner.Value[value]),
        // A draft can have another address than the published version, and only the latter is looked up.
        "_metadata.url.default" or "_metadata.url.hierarchical" when !withDrafts => values.SelectMany(value => _byAddress.Value[value]),
        _ => null,
    };

    private static IEnumerable<string> AddressesOf(Entry entry) => entry.Published
        .Select(document => (document.Root["_metadata"] as Node)?["url"] as Node)
        .SelectMany(url => new[] { url?["default"] as string, url?["hierarchical"] as string })
        .OfType<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, List<Document>> ByType()
    {
        var byType = new Dictionary<string, List<Document>>(StringComparer.Ordinal);
        foreach (var document in _entries.SelectMany(entry => entry.Published))
        {
            foreach (var type in document.Types)
            {
                (byType.TryGetValue(type, out var documents) ? documents : byType[type] = []).Add(document);
            }
        }
        return byType;
    }
}
