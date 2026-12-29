using EPiServer.Core;
using Neoteric.Barebone.Graph.Documents;

namespace Neoteric.Barebone.Graph.Index;

/// <summary>An item with all its documents. The published ones are at hand. The other versions are read when somebody asks for them, and kept as long as there is room.</summary>
internal sealed class Entry(ContentReference link, Guid key, string? container, string? owner, IReadOnlyList<Document> published, Func<IReadOnlyList<Document>> others, VersionRoom room)
{
    private readonly Lock _lock = new();
    private volatile IReadOnlyList<Document>? _all;
    private int _kept;
    private bool _isReplaced;
    private int _reading;

    public ContentReference Link { get; } = link;

    public Guid Key { get; } = key;

    public string? Container { get; } = container;

    public string? Owner { get; } = owner;

    public IReadOnlyList<Document> Published { get; } = published;

    public bool HasAll => _all is not null;

    /// <summary>Whether somebody is reading the versions now. What they find can be older than a change that comes meanwhile.</summary>
    public bool IsReading => Volatile.Read(ref _reading) > 0;

    /// <summary>Every version in every language.</summary>
    public IReadOnlyList<Document> All => _all ?? Detached.Run(ReadAll).GetAwaiter().GetResult();

    /// <summary>Has the versions ready for when they are asked for, as far as there is room. Only for threads that are detached already.</summary>
    public IReadOnlyList<Document> ReadAll()
    {
        if (_all is { } all)
        {
            return all;
        }
        Interlocked.Increment(ref _reading);
        try
        {
            return Keep(others());
        }
        finally
        {
            Interlocked.Decrement(ref _reading);
        }
    }

    /// <summary>Changes when something else has to be updated because of this item.</summary>
    public string Address => string.Join('|', Published.Select(document => ((document.Root["_metadata"] as Node)?["url"] as Node) is { } url ? $"{document.Language}:{url["hierarchical"]}:{url["default"]}" : document.Language));

    /// <summary>Called when a newer entry has taken over.</summary>
    public void Replaced()
    {
        lock (_lock)
        {
            room.Give(_kept);
            _kept = 0;
            _isReplaced = true;
        }
    }

    private IReadOnlyList<Document> Keep(IReadOnlyList<Document> versions)
    {
        IReadOnlyList<Document> all = [.. Published, .. versions];
        lock (_lock)
        {
            if (_all is null && !_isReplaced && room.Take(versions.Count))
            {
                (_all, _kept) = (all, versions.Count);
            }
        }
        return all;
    }
}

/// <summary>How many versions that are not published can be kept in memory. A site that is years old can have hundreds of thousands.</summary>
internal sealed class VersionRoom(BareboneGraphOptions options)
{
    private int _used;

    public bool IsFull => Volatile.Read(ref _used) >= options.MaxVersionsInMemory;

    public bool Take(int count)
    {
        if (Interlocked.Add(ref _used, count) <= options.MaxVersionsInMemory)
        {
            return true;
        }
        Interlocked.Add(ref _used, -count);
        return false;
    }

    public void Give(int count) => Interlocked.Add(ref _used, -count);
}
