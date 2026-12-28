using System.Text.Json;
using System.Text.Json.Serialization;
using EPiServer.Core;
using EPiServer.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.TypeScript;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public interface IHasPrice : IContentData;

public interface IHasTarget : IContentData;

public class PropsModelTests
{
    private readonly Site _site = new();

    [Fact]
    public async Task A_model_replaces_the_properties_and_leaves_the_rest()
    {
        _site.Services.GetRequiredService<RequestState>().Extra = 1;
        var target = _site.Add(Site.Page<PlainPage>(5)).ContentLink;

        var props = await _site.RenderAsync(new OfferBlock { Heading = "Ski", Price = 99, Target = target, InternalNote = "secret" });

        AssertJson("""{ "title": "Ski", "priceText": "kr 100", "target": "/url/5/", "details": [], "campaign": "Summer" }""", props);
    }

    [Fact]
    public async Task Proxied_content_gets_its_model_too()
    {
        var block = Site.Proxy<OfferBlock>(properties => properties.Add(new PropertyString("Ski") { Name = "Heading" }));

        Assert.Equal("Ski", (await _site.RenderAsync(block)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Derived_types_use_the_model_for_the_most_derived_type()
    {
        Assert.Equal("Ski", (await _site.RenderAsync(new SpecialOfferBlock { Heading = "Ski" })).GetProperty("title").GetString());
        AssertJson("""{ "left": "1 left", "campaign": "Summer" }""", await _site.RenderAsync(new LastOfferBlock()));
    }

    [Fact]
    public async Task Blocks_in_a_content_area_use_their_model()
    {
        var page = Site.Page<PlainPage>(1, p => p.MainArea = _site.Area(new LastOfferBlock()));

        AssertJson(
            """[{ "componentName": "LastOfferBlock", "content": { "left": "1 left", "campaign": "Summer" } }]""",
            (await _site.RenderAsync(page)).GetProperty("mainArea"));
    }

    [Fact]
    public async Task A_page_keeps_what_every_page_has_unless_the_model_has_it()
    {
        var props = await _site.RenderAsync(Site.Page<EventPage>(5, p => p.Heading = "Concert"));

        Assert.Equal("Concert", props.GetProperty("title").GetString());
        Assert.Equal("from the model", props.GetProperty("locale").GetString());
        Assert.Equal("5", props.GetProperty("contentLink").GetString());
        Assert.Equal("Site", props.GetProperty("context").GetProperty("siteName").GetString());
        Assert.False(props.TryGetProperty("heading", out _));
    }

    [Fact]
    public async Task A_page_in_a_content_area_uses_its_model_without_the_content_areas()
    {
        var listed = Site.Page<EventPage>(6, p =>
        {
            p.Heading = "Concert";
            p.MainArea = _site.Area(new HeroBlock());
        });
        var item = (await _site.RenderAsync(Site.Page<PlainPage>(1, p => p.MainArea = _site.Area(listed)))).GetProperty("mainArea")[0];

        Assert.Equal("EventTeaser", item.GetProperty("componentName").GetString());
        Assert.Equal("Concert", item.GetProperty("content").GetProperty("title").GetString());
        Assert.Equal("6", item.GetProperty("content").GetProperty("contentLink").GetString());
        Assert.False(item.GetProperty("content").TryGetProperty("area", out _));
    }

    [Fact]
    public async Task Editors_can_still_edit_the_properties()
    {
        _site.Mode.CurrentMode.Returns(ContextMode.Edit);

        var names = (await _site.RenderAsync(new OfferBlock())).GetProperty("ope").EnumerateArray().Select(name => name.GetString());

        Assert.Equal(["Heading", "Price", "Target", "NothingConvertsThis"], names);
    }

    [Fact]
    public async Task A_failing_prop_of_a_model_leaves_its_neighbours_intact()
    {
        var props = await _site.RenderAsync(new OfferBlock { Heading = "partial" });

        AssertJson("""{ "title": "partial", "priceText": "", "target": null, "details": [], "campaign": "Summer" }""", props);
        Assert.Contains("Boom", Assert.Single(_site.Log.Messages), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("throws", "No offer")]
    [InlineData("null", "OfferModel returned null")]
    public async Task Content_whose_model_fails_is_left_out_of_a_content_area(string heading, string message)
    {
        var page = Site.Page<PlainPage>(1, p => p.MainArea = _site.Area(new OfferBlock { Heading = heading }, new LastOfferBlock()));

        var item = Assert.Single((await _site.RenderAsync(page)).GetProperty("mainArea").EnumerateArray());

        Assert.Equal("LastOfferBlock", item.GetProperty("componentName").GetString());
        Assert.Contains(message, Assert.Single(_site.Log.Messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_that_fails_in_a_list_leaves_the_others()
    {
        var page = Site.Page<OfferPage>(1, p => p.Offers = [new() { Heading = "throws" }, new() { Heading = "Ski" }]);

        var offer = Assert.Single((await _site.RenderAsync(page)).GetProperty("offers").EnumerateArray());

        Assert.Equal("Ski", offer.GetProperty("title").GetString());
        Assert.Contains("No offer", Assert.Single(_site.Log.Messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_whose_model_fails_cannot_be_shown() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => _site.RenderAsync(new OfferBlock { Heading = "throws" }));

    [Fact]
    public async Task Properties_a_model_replaces_need_no_converter()
    {
        await _site.RenderAsync(new OfferBlock());

        Assert.Empty(_site.Log.Messages);
    }

    [Fact]
    public void The_types_follow_the_model()
    {
        var typeScript = ActivatorUtilities.CreateInstance<TypeScriptGenerator>(_site.Services).Generate();

        Assert.Contains("""
            export interface OfferBlock {
                title: string | null;
                priceText: string;
                target: string | null;
                details: string[];
                campaign: string;

            """.ReplaceLineEndings("\n"), typeScript, StringComparison.Ordinal);
        Assert.Contains("""Item<"OfferBlock", OfferBlock>""", typeScript, StringComparison.Ordinal);
        Assert.Contains("""TeaserItem<"EventTeaser", Omit<EventPage, "area">>""", typeScript, StringComparison.Ordinal);
    }

    [Fact]
    public void A_model_that_contains_its_content_gives_a_warning()
    {
        ContractFor<OfferBlock>(typeof(RazorModel<int>));

        Assert.Contains("'currentBlock'", Assert.Single(_site.Log.Messages), StringComparison.Ordinal);
    }

    [Fact]
    public void Two_models_for_the_same_type_are_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ContractFor<OfferBlock>(typeof(OfferModel), typeof(OtherOfferModel<int>)));

        Assert.Contains("more than one model", error.Message, StringComparison.Ordinal);
        Assert.Contains("OtherOfferModel", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Models_for_unrelated_interfaces_are_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ContractFor<MarkedBlock<int>>(typeof(PriceModel<int>), typeof(TargetModel<int>)));

        Assert.Contains("more than one model", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_model_without_props_of_its_own_is_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ContractFor<OfferBlock>(typeof(ListModel<int>)));

        Assert.Contains("Use a class or record", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Builds a contract with only these models, which would get in the way of the other tests if they were found.</summary>
    private PropsContract ContractFor<T>(params Type[] models)
    {
        var scan = new AssemblyScan([]);
        scan.Models.AddRange(models);

        var services = new ServiceCollection();
        services.AddScoped<RequestState>();
        foreach (var model in models)
            services.AddScoped(model);

        return new PropsContracts(
            new BareboneOptions(), _site.Services.GetRequiredService<Conversion.BuiltInConverters>(), scan,
            services.BuildServiceProvider(), new Logger<PropsContracts>(new LoggerFactory([_site.Log]))).Get(typeof(T));
    }

    private static void AssertJson(string expected, JsonElement actual) =>
        Assert.True(JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(expected), actual), actual.ToString());

    // These are generic so that the scan passes them by.

    private sealed class MarkedBlock<T> : BlockData, IHasPrice, IHasTarget;

    private sealed class OtherOfferModel<T> : PropsModel<OfferBlock, Offer>
    {
        public override Offer Create(OfferBlock content, PropsScope scope) => new("", "", null, []);
    }

    public record RazorView(OfferBlock CurrentBlock, IContent? Other, [property: JsonIgnore] OfferBlock? Hidden);

    private sealed class RazorModel<T> : PropsModel<OfferBlock, RazorView>
    {
        public override RazorView Create(OfferBlock content, PropsScope scope) => new(content, null, null);
    }

    private sealed class ListModel<T> : PropsModel<OfferBlock, List<string>>
    {
        public override List<string> Create(OfferBlock content, PropsScope scope) => [];
    }

    private sealed class PriceModel<T> : PropsModel<IHasPrice, Offer>
    {
        public override Offer Create(IHasPrice content, PropsScope scope) => new("", "", null, []);
    }

    private sealed class TargetModel<T> : PropsModel<IHasTarget, Offer>
    {
        public override Offer Create(IHasTarget content, PropsScope scope) => new("", "", null, []);
    }
}
