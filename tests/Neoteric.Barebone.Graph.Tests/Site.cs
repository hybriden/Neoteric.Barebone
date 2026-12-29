using System.Buffers;
using System.Text.Json;
using EPiServer.Core;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Execution;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Resources;
using Neoteric.Barebone.Graph.Schema;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Tests;

/// <summary>A small site in memory, made without a CMS.</summary>
internal sealed class Site
{
    public static readonly Visibility Public = new(true, null, false, new HashSet<string> { Visibility.Everyone }, new HashSet<string>());

    public static readonly Visibility Members = Public with { Roles = new HashSet<string> { "Members" } };

    public static readonly Visibility Draft = Public with { IsPublished = false };

    private static readonly GraphSchema Schema = SchemaBuilder.Build(
        [
            new TypeModel("ArticlePage", true, false, ["_Page"],
            [
                new PropertyModel("Heading", "String", Indexing: Indexing.Searchable),
                new PropertyModel("Code", "String"),
                new PropertyModel("Rank", "Int"),
                new PropertyModel("Body", "SearchableRichText"),
                new PropertyModel("Blocks", "_IContent", IsList: true),
            ]),
            new TypeModel("TextBlock", true, false, ["_Component"], [new PropertyModel("Body", "SearchableRichText"), new PropertyModel("Title", "String", Indexing: Indexing.Searchable)]),
        ],
        ["en", "no"]);

    private readonly List<Entry> _entries = [];

    public Site Page(string name, Action<Node>? fill = null, Visibility? visibility = null, string language = "en", Guid? key = null)
    {
        key ??= Guid.NewGuid();
        var number = _entries.Count + 1;
        var root = new Node("ArticlePage")
        {
            ["_metadata"] = new Node("InstanceMetadata") { ["key"] = key.Value.ToString("N"), ["displayName"] = name, ["locale"] = language, ["status"] = "Published", ["types"] = new object?[] { "ArticlePage", "_Page", "_Content" } },
        };
        fill?.Invoke(root);
        var document = new Document
        {
            Id = $"{key}_{language}_Published",
            Key = key.Value,
            Root = root,
            Types = ["ArticlePage", "_Page", "_Content", "_Item"],
            Visibility = visibility ?? Public,
            Language = language,
            Contains = new HashSet<Guid>(),
            LinksTo = new HashSet<Guid>(),
        };
        IReadOnlyList<Document> published = document.Visibility.IsPublished ? [document] : [];
        IReadOnlyList<Document> others = document.Visibility.IsPublished ? [] : [document];
        _entries.Add(new Entry(new ContentReference(number), key.Value, null, null, published, () => others, new VersionRoom(new BareboneGraphOptions())));
        return this;
    }

    public static Guid KeyOf(int page) => new(page + 1, 0, 0, new byte[8]);

    public static string IdOf(int page) => $"{KeyOf(page)}_en_Published";

    public static Node Block(string title, string html, Visibility? visibility = null) => new("TextBlock") { Visibility = visibility, ["Title"] = title, ["Body"] = RichText(html) };

    public static Node RichText(string html) => new("SearchableRichText") { ["html"] = html };

    public JsonElement Ask(string query, Reader? reader = null, SearchResources? resources = null, string? variables = null)
    {
        var output = new ArrayBufferWriter<byte>();
        var given = variables is null ? default : JsonElement.Parse(variables);
        Executor.Run(new Snapshot(Schema, _entries, resources ?? SearchResources.None), reader ?? Reader.Public, query, null, given, output, CancellationToken.None);
        using var answer = JsonDocument.Parse(output.WrittenMemory);
        return answer.RootElement.Clone();
    }

    /// <summary>The names of the pages a query finds, in order.</summary>
    public string[] Names(string arguments, Reader? reader = null, SearchResources? resources = null) =>
        [.. Ask($"{{ ArticlePage({arguments}) {{ items {{ _metadata {{ displayName }} }} }} }}", reader, resources).GetProperty("data").GetProperty("ArticlePage").GetProperty("items").EnumerateArray().Select(item => item.GetProperty("_metadata").GetProperty("displayName").GetString()!)];
}
