using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Resources;

/// <summary>What has been set up besides the content: synonyms, results that always come first, and who wants to hear of changes.</summary>
internal sealed class SearchResources(Synonyms synonyms, IReadOnlyList<PinnedCollection> collections, IReadOnlyList<Webhook> webhooks)
{
    private const int MaxPinned = 5;

    public static SearchResources None { get; } = new(Synonyms.None, [], []);

    public Synonyms Synonyms { get; } = synonyms;

    public IReadOnlyList<Webhook> Webhooks { get; } = [.. webhooks.Where(webhook => !webhook.Disabled)];

    /// <summary>Puts the pinned items for the phrase first, also those the search itself did not find.</summary>
    public IReadOnlyList<Hit> Pin(IReadOnlyList<Hit> hits, SearchRequest request, Func<Document, bool> accepts, Snapshot snapshot, Reader reader)
    {
        var pinned = collections
            .Where(collection => collection.IsActive && (request.PinnedCollections is not { Count: > 0 } wanted || wanted.Contains(collection.Id, StringComparer.OrdinalIgnoreCase) || wanted.Contains(collection.Title, StringComparer.OrdinalIgnoreCase)))
            .SelectMany(collection => collection.Items)
            .Where(item => item.IsActive && item.Phrases.Any(phrase => phrase.Trim().Equals(request.PinnedPhrase!.Trim(), StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(item => item.Priority)
            .Select(item => Find(item, snapshot, reader, accepts))
            .OfType<Document>()
            .DistinctBy(document => document.Id)
            .Take(MaxPinned)
            .ToList();
        return pinned.Count == 0 ? hits : [.. pinned.Select(document => hits.FirstOrDefault(hit => hit.Document == document) is { Document: not null } hit ? hit : new Hit(document, 0)), .. hits.Where(hit => !pinned.Contains(hit.Document))];
    }

    private static Document? Find(PinnedItem item, Snapshot snapshot, Reader reader, Func<Document, bool> accepts) =>
        Guid.TryParse(item.TargetKey, out var key) && snapshot.Find(key) is { } entry
            ? (reader.SeesDrafts ? entry.All : entry.Published).FirstOrDefault(document => accepts(document) && (string.IsNullOrEmpty(item.Language) || document.Language.Length == 0 || document.Language.Equals(item.Language, StringComparison.OrdinalIgnoreCase)))
            : null;
}

/// <summary>A group of pinned results, for example one per site.</summary>
internal sealed class PinnedCollection
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    public string Title { get; set; } = "";

    public bool IsActive { get; set; } = true;

    public List<PinnedItem> Items { get; set; } = [];
}

internal sealed class PinnedItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    public List<string> Phrases { get; set; } = [];

    public string TargetKey { get; set; } = "";

    public string? Language { get; set; }

    public int Priority { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>The synonyms of one slot and language, as they were sent.</summary>
internal sealed record SynonymList(int Slot, string Language, string Text);
