using System.Text.Json;
using EPiServer.Data;
using EPiServer.Data.Dynamic;
using Neoteric.Barebone.Graph.Execution;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Resources;

/// <summary>Keeps synonyms, pinned results and webhooks in the database of the site.</summary>
internal sealed class ResourceStore(DynamicDataStoreFactory stores)
{
    private const string Pinned = "pinned";
    private const string Hooks = "webhooks";
    private const string SynonymPrefix = "synonyms:";

    private readonly Lock _lock = new();

    public SearchResources Read() => new(
        new Synonyms([.. SynonymLists().SelectMany(list => Synonyms.Parse(list.Text, list.Slot, list.Language))]),
        Collections(),
        Webhooks());

    public IReadOnlyList<PinnedCollection> Collections() => List<PinnedCollection>(Pinned);

    public IReadOnlyList<Webhook> Webhooks() => List<Webhook>(Hooks);

    /// <summary>Changes the pinned results. Returns what the change returns.</summary>
    public T Change<T>(Func<List<PinnedCollection>, T> change) => Change(Pinned, change);

    /// <summary>Changes the webhooks. Returns what the change returns.</summary>
    public T Change<T>(Func<List<Webhook>, T> change) => Change(Hooks, change);

    public string? SynonymText(int slot, string language) => SynonymLists().FirstOrDefault(list => list.Slot == slot && list.Language.Equals(language, StringComparison.OrdinalIgnoreCase))?.Text;

    /// <summary>Replaces the synonyms of a slot and language. Null removes them.</summary>
    public void SetSynonyms(int slot, string language, string? text) => Save($"{SynonymPrefix}{slot}:{language.ToLowerInvariant()}", text);

    private List<SynonymList> SynonymLists() =>
    [
        .. Store().Items<StoredResource>().ToList()
            .Where(item => item.Name.StartsWith(SynonymPrefix, StringComparison.Ordinal))
            .Select(item => (Parts: item.Name.Split(':'), item.Value))
            .Select(item => new SynonymList(int.Parse(item.Parts[1], System.Globalization.CultureInfo.InvariantCulture), item.Parts[2], item.Value)),
    ];

    private List<TItem> List<TItem>(string name) =>
        Store().Items<StoredResource>().Where(item => item.Name == name).ToList().Select(item => JsonSerializer.Deserialize<List<TItem>>(item.Value, Json.Relaxed)).FirstOrDefault() ?? [];

    private T Change<TItem, T>(string name, Func<List<TItem>, T> change)
    {
        lock (_lock)
        {
            var items = List<TItem>(name);
            var result = change(items);
            Save(name, JsonSerializer.Serialize(items, Json.Relaxed));
            return result;
        }
    }

    private void Save(string name, string? value)
    {
        var store = Store();
        var stored = store.Items<StoredResource>().Where(item => item.Name == name).ToList().FirstOrDefault();
        if (value is null)
        {
            if (stored is not null)
            {
                store.Delete(stored.Id);
            }
            return;
        }
        stored ??= new StoredResource { Name = name };
        stored.Value = value;
        store.Save(stored);
    }

    private DynamicDataStore Store() => stores.GetStore(typeof(StoredResource)) ?? stores.CreateStore(typeof(StoredResource));
}

/// <summary>One row in the database. Public only because the CMS has to be able to create it.</summary>
[EPiServerDataStore(StoreName = "BareboneGraphResources", AutomaticallyCreateStore = true, AutomaticallyRemapStore = true)]
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public class StoredResource : IDynamicData
{
    /// <summary>Set by the store.</summary>
    public Identity Id { get; set; } = Identity.NewIdentity();

    /// <summary>What it is.</summary>
    public string Name { get; set; } = "";

    /// <summary>The content, as JSON or text.</summary>
    public string Value { get; set; } = "";
}
