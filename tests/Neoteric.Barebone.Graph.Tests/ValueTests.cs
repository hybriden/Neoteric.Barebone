using System.Text.Json;
using EPiServer.Core;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Resources;
using Neoteric.Barebone.Graph.Schema;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Tests;

/// <summary>Values that depend on who asks, or on when.</summary>
public sealed class ValueTests
{
    private static readonly Site Guarded = new Site().Page("Page", page => page["Body"] = new Node("SearchableRichText")
    {
        ["html"] = new Guarded([Site.Members], isOpen => isOpen[0] ? "<p>welcome</p><div>secret block</div>" : "<p>welcome</p>"),
        ["json"] = new Guarded([Site.Members], isOpen => new RawJson(isOpen[0] ? "{\"name\":\"secret block\"}" : "{}")),
    });

    [Theory]
    [InlineData("Body { html json }")]
    [InlineData("Body { html(highlight: { enabled: true }) }")]
    [InlineData("_fulltext")]
    [InlineData("_json")]
    public void A_block_in_a_text_is_only_shown_to_those_who_may_see_it(string field) =>
        Assert.DoesNotContain("secret", Guarded.Ask($"{{ ArticlePage {{ items {{ {field} }} }} }}").GetRawText(), StringComparison.Ordinal);

    [Fact]
    public void Those_who_may_see_the_block_get_it()
    {
        var answer = Guarded.Ask("{ ArticlePage { items { Body { html json } } } }", new Reader { Roles = new HashSet<string> { Visibility.Everyone, "Members" } }).GetRawText();
        Assert.Contains("<div>secret block</div>", JsonElement.Parse(answer).GetProperty("data").GetProperty("ArticlePage").GetProperty("items")[0].GetProperty("Body").GetProperty("html").GetString(), StringComparison.Ordinal);
        Assert.Contains("{\"name\":\"secret block\"}", answer, StringComparison.Ordinal);
    }

    [Fact]
    public void Nobody_finds_a_page_by_a_block_they_cannot_see()
    {
        Assert.Empty(Guarded.Names("where: { _fulltext: { match: \"secret\" } }"));
        Assert.Equal(["Page"], Guarded.Names("where: { _fulltext: { match: \"welcome\" } }"));
    }

    [Fact]
    public void A_value_that_could_not_be_read_is_not_remembered_as_missing()
    {
        var reads = 0;
        var value = new Deferred(() => ++reads == 1 ? throw new NotAvailableException("away") : "text");
        Assert.Null(value.Value);
        Assert.Throws<NotAvailableException>(value.Get);
        Assert.Equal(1, reads);

        var fine = new Deferred(() => { reads++; return "text"; });
        Assert.Equal(["text", "text"], [fine.Value, fine.Value]);
        Assert.Equal(2, reads);
    }

    [Fact]
    public void A_file_that_cannot_be_read_does_not_stop_a_search()
    {
        var site = new Site().Page("File", page => page["Heading"] = new Deferred(() => throw new NotAvailableException("away")));
        Assert.Empty(site.Names("where: { _fulltext: { match: \"anything\" } }"));
        Assert.Equal(JsonValueKind.Null, site.Ask("{ ArticlePage { items { Heading } } }").GetProperty("data").GetProperty("ArticlePage").GetProperty("items")[0].GetProperty("Heading").ValueKind);
    }

    [Fact]
    public void Facets_after_one_with_a_filter_are_narrowed_by_it()
    {
        var site = new Site().Page("One", page => (page["Code"], page["Rank"]) = ("a", 1L)).Page("Two", page => (page["Code"], page["Rank"]) = ("b", 2L));
        var facets = site.Ask("{ ArticlePage { facets { Code(filters: [\"a\"]) { name } Rank { name count } } } }").GetProperty("data").GetProperty("ArticlePage").GetProperty("facets");
        Assert.Equal(1, facets.GetProperty("Rank").GetArrayLength());
        Assert.Equal(2, facets.GetProperty("Code").GetArrayLength());
    }

    [Fact]
    public void Answers_end_when_something_inside_an_item_expires()
    {
        var soon = DateTime.UtcNow.AddHours(1);
        var document = Document(new HashSet<DateTime> { DateTime.UtcNow.AddHours(-1), soon });
        Assert.Equal(soon, new Snapshot(SchemaBuilder.Build([], ["en"]), [Entry(1, document.Key, [document], () => [])], SearchResources.None).NextExpiry());
    }

    [Fact]
    public void The_same_key_twice_is_no_reason_to_stop()
    {
        var key = Guid.NewGuid();
        Assert.NotNull(new Snapshot(SchemaBuilder.Build([], ["en"]), [Entry(1, key, [], () => []), Entry(2, key, [], () => [])], SearchResources.None).Find(key));
    }

    [Fact]
    public void Versions_are_read_once_for_a_search_even_when_there_is_no_room_for_them()
    {
        var reads = 0;
        var entry = Entry(1, Guid.NewGuid(), [], () => { Interlocked.Increment(ref reads); return [Document()]; }, room: 0);
        var request = new Snapshot(SchemaBuilder.Build([], ["en"]), [entry], SearchResources.None);
        Assert.Single(request.Everything());
        Assert.Equal(1, reads);
    }

    [Fact]
    public void An_entry_that_was_replaced_takes_no_room()
    {
        var room = new VersionRoom(new BareboneGraphOptions { MaxVersionsInMemory = 1 });
        var old = new Entry(new ContentReference(1), Guid.NewGuid(), null, null, [], () => [Document()], room);
        old.Replaced();
        Assert.Single(old.All);
        Assert.False(room.IsFull);
    }

    private static Entry Entry(int id, Guid key, IReadOnlyList<Document> published, Func<IReadOnlyList<Document>> others, int room = 10) =>
        new(new ContentReference(id), key, null, null, published, others, new VersionRoom(new BareboneGraphOptions { MaxVersionsInMemory = room }));

    private static Document Document(IReadOnlySet<DateTime>? expiries = null) => new()
    {
        Id = "x",
        Key = Guid.NewGuid(),
        Root = new Node("ArticlePage"),
        Types = [],
        Visibility = Site.Public,
        Language = "en",
        Contains = new HashSet<Guid>(),
        LinksTo = new HashSet<Guid>(),
        Expiries = expiries ?? new HashSet<DateTime>(),
    };
}
