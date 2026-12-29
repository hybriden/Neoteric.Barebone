using System.Text.Json;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Resources;

namespace Neoteric.Barebone.Graph.Tests;

public sealed class WebhookTests
{
    private static readonly Document Page = new()
    {
        Id = "1_en_Published",
        Key = Guid.NewGuid(),
        Root = new Node("ArticlePage") { ["Code"] = "a", ["_metadata"] = new Node("InstanceMetadata") { ["status"] = "Published", ["locale"] = "en" } },
        Types = [],
        Visibility = Site.Public,
        Language = "en",
        Contains = new HashSet<Guid>(),
        LinksTo = new HashSet<Guid>(),
    };

    [Theory]
    [InlineData("*.*", true)]
    [InlineData("doc.*", true)]
    [InlineData("doc.updated", true)]
    [InlineData("doc.deleted", false)]
    [InlineData("bulk.completed", false)]
    [InlineData("nonsense", false)]
    public void Hears_of_the_topics_it_asked_for(string topic, bool wants) => Assert.Equal(wants, new Webhook { Topics = [topic] }.WantsTopic("doc", "updated"));

    [Fact]
    public void Nothing_that_is_sent_as_null_stays_null()
    {
        var webhook = JsonSerializer.Deserialize<Webhook>("""{ "topics": null, "filters": null, "request": { "url": "https://a.test", "method": null, "headers": null } }""", JsonSerializerOptions.Web)!;
        Assert.Equal(2, WebhookSender.Messages(webhook, [new DocumentChange(Page, false)], "").Count());
        Assert.Equal("POST", webhook.Request.Method);
        Assert.Empty(webhook.Request.Headers);
        Assert.NotNull(JsonSerializer.Deserialize<Webhook>("""{ "request": null, "topics": [null] }""", JsonSerializerOptions.Web)!.Request);
    }

    [Theory]
    [InlineData("[]", true)]
    [InlineData("""[{ "status": { "eq": "Published" } }]""", true)]
    [InlineData("""[{ "status": { "eq": "Draft" } }]""", false)]
    [InlineData("""[{ "status": { "eq": "Draft" } }, { "locale": { "in": ["no", "en"] } }]""", true)]
    [InlineData("""[{ "status": { "eq": "Published" }, "Code": { "eq": "b" } }]""", false)]
    [InlineData("""[{ "status": { "unknown": "Published" } }]""", false)]
    public void Filters(string filters, bool accepts) => Assert.Equal(accepts, new Webhook { Filters = JsonElement.Parse(filters) }.Accepts(Page));
}
