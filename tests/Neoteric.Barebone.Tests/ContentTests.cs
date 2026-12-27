using System.Text.Json;
using EPiServer.Core;
using EPiServer.SpecializedProperties;
using EPiServer.Web;
using Microsoft.Extensions.DependencyInjection;
using Neoteric.Barebone.Json;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public class ContentTests
{
    private readonly Site _site = new();

    [Fact]
    public async Task A_page_is_written_with_its_properties_extensions_and_context()
    {
        _site.Add(Site.Page<PlainPage>(7));
        var page = Site.Page<ArticlePage>(5, p =>
        {
            p.Heading = "Hei <verden>";
            p.SortOrder = 3;
            p.Theme = Theme.Dark;
            p.Related = new ContentReference(7);
            p.Tags = ["a", "b"];
            p.Image = new ContentReference(7);
            p.MetaTitle = "SEO";
            p.InternalNote = "secret";
            p.NotStored = "secret";
        });

        var view = await _site.ViewAsync(page);

        Assert.Equal("ArticlePage", view.Component);
        AssertJson("""
            {
              "heading": "Hei <verden>", "sortOrder": 3, "rating": null, "theme": "Dark", "mainBody": null,
              "related": "/url/7/", "links": [], "tags": ["a", "b"], "mainArea": [], "hero": null,
              "image": { "src": "/url/7/", "alt": "An image" }, "seoTitle": "SEO", "shout": "HEI <VERDEN>",
              "stats": { "wordCount": 12, "source": "/url/7/", "parent": null },
              "locale": "nb", "contentLink": "5", "parentLink": "1", "startPublish": null, "changed": "2026-01-02T03:04:05Z",
              "context": {
                "siteName": "Site",
                "menu": [{ "text": "Home", "children": [{ "text": "Child", "children": [] }] }],
                "texts": { "readMore": "Les mer" }
              }
            }
            """, view.Props);
        Assert.True(_site.Log.Messages.Count == 0, string.Join("\n", _site.Log.Messages));
    }

    [Fact]
    public async Task Proxied_content_is_read_without_going_through_the_interceptor()
    {
        var block = Site.Proxy<HeroBlock>(p => p.Add(new PropertyString("Stored") { Name = "Title" }));

        var props = await _site.RenderAsync(block);

        Assert.Equal("Stored", props.GetProperty("title").GetString());
        Assert.Equal(0, Site.StoredValues.Reads.Value);
    }

    [Fact]
    public async Task A_getter_with_logic_is_called_even_on_proxied_content()
    {
        var page = Site.Proxy<ArticlePage>(p =>
        {
            p.Add(new PropertyString("stored") { Name = "Heading" });
            p.Add(new PropertyPageReference(new PageReference(5)) { Name = "PageLink" });
            p.Add(new PropertyPageReference(new PageReference(1)) { Name = "PageParentLink" });
        });

        Assert.Equal("STORED", (await _site.RenderAsync(page)).GetProperty("shout").GetString());
    }

    [Fact]
    public async Task An_override_with_logic_is_called_even_when_the_property_it_overrides_is_stored()
    {
        var json = await _site.RenderAsync(Site.Proxy<NewsPage>(p =>
        {
            p.Add(new PropertyString() { Name = "Heading" });
            p.Add(new PropertyPageReference(new PageReference(5)) { Name = "PageLink" });
            p.Add(new PropertyPageReference(new PageReference(1)) { Name = "PageParentLink" });
        }));

        Assert.Equal("No heading", json.GetProperty("heading").GetString());
    }

    [Fact]
    public void Props_without_a_value_can_be_left_out()
    {
        var site = new Site(options => options.OmitNulls = true);

        var props = site.Services.GetRequiredService<IReactViewFactory>()
            .Create("X", new { A = (string?)null, B = "b", C = (int?)null, D = (string[]?)null, E = new { F = (string?)null }, G = new Dictionary<string, string?> { ["h"] = null, ["i"] = "i" } }).Props;

        Assert.Equal("""{"b":"b","d":[],"e":{},"g":{"i":"i"}}""", props.ToString());
    }

    [Fact]
    public void Only_dictionaries_become_objects()
    {
        var model = new { Dictionary = new Dictionary<string, int> { ["a"] = 1 }, Pairs = new KeyValuePair<string, int>[] { new("a", 1), new("a", 2) } };

        var props = _site.Services.GetRequiredService<IReactViewFactory>().Create("X", model).Props;

        Assert.Equal("""{"dictionary":{"a":1},"pairs":[{"key":"a","value":1},{"key":"a","value":2}]}""", props.ToString());
    }

    [Fact]
    public void A_type_can_name_its_own_converter()
    {
        var props = _site.Services.GetRequiredService<IReactViewFactory>().Create("X", new { Texts = new Texts<Teaser>("t:") }).Props;

        Assert.Equal("""{"texts":{"Title":"t:Title","Kind":"t:Kind"}}""", props.ToString());
    }

    [Fact]
    public async Task Empty_stored_values_fall_back_to_the_default_of_their_type()
    {
        var page = Site.Proxy<ArticlePage>(p =>
        {
            p.Add(new PropertyNumber { Name = "SortOrder" });
            p.Add(new PropertyFloatNumber { Name = "Rating" });
        });

        var props = await _site.RenderAsync(page);

        Assert.Equal(0, props.GetProperty("sortOrder").GetInt32());
        Assert.Equal(JsonValueKind.Null, props.GetProperty("rating").ValueKind);
    }

    [Fact]
    public async Task Content_area_items_name_their_component()
    {
        var page = Site.Page<PlainPage>(5, p => p.MainArea = _site.Area("half", new HeroBlock { Title = "Hero" }));

        var view = await _site.ViewAsync(page);

        AssertJson("""[{ "componentName": "HeroBlock", "displayOption": "half", "content": { "title": "Hero", "nested": [] } }]""",
            Parse(view.Props).GetProperty("mainArea"));
        Assert.Equal(["HeroBlock"], view.NestedComponents);
    }

    [Fact]
    public async Task Pages_in_a_content_area_use_the_teaser_for_the_most_derived_type()
    {
        var article = _site.Add(Site.Page<ArticlePage>(6, p => p.Heading = "A"));
        var news = _site.Add(Site.Page<NewsPage>(7, p => p.Heading = "N"));
        var page = Site.Page<PlainPage>(5, p => p.MainArea = _site.Area(article, news));

        AssertJson("""
            [
              { "componentName": "ArticleTeaser", "contentUrl": "/url/6/", "content": { "title": "A", "kind": "article" } },
              { "componentName": "NewsTeaser", "contentUrl": "/url/7/", "content": { "title": "N", "kind": "news" } }
            ]
            """, (await _site.RenderAsync(page)).GetProperty("mainArea"));
    }

    [Fact]
    public async Task Pages_without_a_teaser_are_written_without_their_content_areas()
    {
        var inner = _site.Add(Site.Page<PlainPage>(6, p =>
        {
            p.Heading = "Inner";
            p.MainArea = _site.Area(new HeroBlock());
        }));
        var page = Site.Page<PlainPage>(5, p => p.MainArea = _site.Area(inner));

        var content = (await _site.RenderAsync(page)).GetProperty("mainArea")[0].GetProperty("content");

        Assert.Equal("Inner", content.GetProperty("heading").GetString());
        Assert.False(content.TryGetProperty("mainArea", out _));
    }

    [Fact]
    public async Task A_failing_property_is_null_and_leaves_its_neighbours_intact()
    {
        AssertJson("""{ "before": "before", "fails": [], "after": "after" }""", await _site.RenderAsync(new BrokenBlock()));
        Assert.Contains(_site.Log.Messages, message => message.Contains("fails", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_content_area_item_that_fails_to_load_is_left_out()
    {
        var area = _site.Area(new HeroBlock { Title = "1" }, new HeroBlock { Title = "2" });
        _site.AreaLoader.LoadContent(Site.ItemsIn(area)[0]).Returns(_ => throw new InvalidOperationException("Boom"));

        var items = (await _site.RenderAsync(new HeroBlock { Nested = area })).GetProperty("nested");

        Assert.Equal("2", Assert.Single(items.EnumerateArray()).GetProperty("content").GetProperty("title").GetString());
    }

    [Fact]
    public async Task Blocks_that_contain_each_other_are_cut_off()
    {
        var a = new SharedBlock { ContentLink = new ContentReference(10), Title = "a" };
        var b = new SharedBlock { ContentLink = new ContentReference(11), Title = "b" };
        var aAgain = new SharedBlock { ContentLink = new ContentReference(10, 99), Title = "a, another version" };
        b.Nested = _site.Area(aAgain, new HeroBlock { Title = "sibling" });
        a.Nested = _site.Area(b);

        var inner = (await _site.RenderAsync(a)).GetProperty("nested")[0].GetProperty("content").GetProperty("nested");

        Assert.Equal("sibling", Assert.Single(inner.EnumerateArray()).GetProperty("content").GetProperty("title").GetString());
        Assert.Single(_site.Log.Messages);
    }

    [Fact]
    public async Task The_same_block_may_appear_twice_side_by_side()
    {
        var shared = new SharedBlock { ContentLink = new ContentReference(10) };

        var props = await _site.RenderAsync(new HeroBlock { Nested = _site.Area(shared, shared) });

        Assert.Equal(2, props.GetProperty("nested").GetArrayLength());
    }

    [Fact]
    public async Task Links_to_hidden_content_are_left_out()
    {
        var secret = _site.Add(new SharedBlock { ContentLink = new ContentReference(7), ContentGuid = Guid.NewGuid() });
        _site.Visibility.IsVisible(secret).Returns(false);
        var page = Site.Page<ArticlePage>(5, p =>
        {
            p.Related = new ContentReference(7);
            p.Links =
            [
                new LinkItem { Href = $"~/link/{secret.ContentGuid:N}.aspx", Text = "Hidden" },
                new LinkItem { Href = "https://example.com/?a=1&b=2", Text = "External", Target = "_blank" }
            ];
        });

        var props = await _site.RenderAsync(page);

        Assert.True(_site.Log.Messages.Count == 0, string.Join("\n", _site.Log.Messages));
        Assert.Equal(JsonValueKind.Null, props.GetProperty("related").ValueKind);
        AssertJson("""[{ "href": "https://example.com/?a=1&b=2", "text": "External", "title": null, "target": "_blank" }]""",
            props.GetProperty("links"));
    }

    [Fact]
    public async Task Edit_mode_lists_the_stored_properties()
    {
        var block = new HeroBlock();
        Assert.False((await _site.RenderAsync(block)).TryGetProperty("ope", out _));

        _site.Mode.CurrentMode.Returns(ContextMode.Edit);
        AssertJson("""["Title", "Nested"]""", (await _site.RenderAsync(block)).GetProperty("ope"));
    }

    [Fact]
    public async Task A_model_is_written_by_its_own_type()
    {
        var props = await _site.RenderAsync(new HeroBlock(), new { Total = 2, Hits = new[] { new Teaser("A", "x") } });

        AssertJson("""{ "total": 2, "hits": [{ "title": "A", "kind": "x" }] }""", props.GetProperty("customContent"));
    }

    [Fact]
    public void A_component_can_be_rendered_from_a_plain_model()
    {
        _site.Add(Site.Page<PlainPage>(7));

        var view = _site.Services.GetRequiredService<IReactViewFactory>()
            .Create("Header", new Stats(3, new ContentReference(7)));

        Assert.Equal("Header", view.Component);
        Assert.Equal("""{"wordCount":3,"source":"/url/7/","parent":null}""", view.Props.ToString());
    }

    [Fact]
    public void Dictionary_keys_can_be_anything_with_one_obvious_text()
    {
        var props = _site.Services.GetRequiredService<IReactViewFactory>().Create("Keys", new
        {
            Ids = new Dictionary<Guid, string> { [Guid.Empty] = "a" },
            Years = new Dictionary<int, string> { [2026] = "b" },
            Themes = new Dictionary<Theme, string> { [Theme.Dark] = "c" }
        }).Props;

        Assert.Equal(
            """{"ids":{"00000000-0000-0000-0000-000000000000":"a"},"years":{"2026":"b"},"themes":{"Dark":"c"}}""",
            props.ToString());
    }

    [Fact]
    public async Task Extensions_belong_to_the_request()
    {
        var page = Site.Page<ArticlePage>(5, p => p.Heading = "Hei");
        using var other = _site.Services.CreateScope();
        _site.Services.GetRequiredService<RequestState>().Extra = 10;

        var json = await _site.RenderAsync(page);
        var view = await other.ServiceProvider.GetRequiredService<IReactViewFactory>().CreateAsync(page);

        Assert.Equal(13, json.GetProperty("stats").GetProperty("wordCount").GetInt32());
        Assert.Contains("\"wordCount\":3", view.Props.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Enums_can_be_numbers()
    {
        var json = await new Site(options => options.EnumsAsNumbers = true)
            .RenderAsync(Site.Page<ArticlePage>(5, p => p.Theme = Theme.Dark));

        Assert.Equal(1, json.GetProperty("theme").GetInt32());
    }

    [Fact]
    public async Task A_model_that_refers_to_itself_is_cut_off()
    {
        var node = new Node();
        node.Children.Add(node);

        AssertJson("""{ "children": [] }""", (await _site.RenderAsync(new HeroBlock(), node)).GetProperty("customContent"));
    }

    [Fact]
    public async Task A_page_survives_a_failing_context()
    {
        SiteContextSource.Fail.Value = true;

        var props = await _site.RenderAsync(Site.Page<PlainPage>(5, p => p.Heading = "Still here"));

        Assert.Equal("Still here", props.GetProperty("heading").GetString());
        Assert.Equal(JsonValueKind.Null, props.GetProperty("context").ValueKind);
    }

    [Fact]
    public async Task Props_pass_through_the_json_serializer_unchanged()
    {
        var view = await _site.ViewAsync(new HeroBlock { Title = "Ærlig" });

        Assert.Equal($$"""{"props":{{view.Props}}}""", JsonSerializer.Serialize(new { props = (object)view.Props }));
    }

    [Fact]
    public async Task Contracts_can_be_built_from_many_threads_at_once()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(i => Task.Run(async () =>
            (await _site.ViewAsync(new HeroBlock { Title = "x" })).Props.ToString())));

        Assert.Single(results.Distinct());
    }

    private sealed class Node
    {
        public List<Node> Children { get; } = [];
    }

    private static JsonElement Parse(ReactProps props) => JsonSerializer.Deserialize<JsonElement>(props.Utf8Json.Span);

    private static void AssertJson(string expected, ReactProps actual) => AssertJson(expected, Parse(actual));

    private static void AssertJson(string expected, JsonElement actual) =>
        Assert.True(JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(expected), actual), actual.ToString());
}
