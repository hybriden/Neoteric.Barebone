using System.Text.Json;
using EPiServer.Core;
using EPiServer.Web;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public class EditingTests
{
    private readonly Site _site = new();
    private readonly NestingPage _page;

    public EditingTests()
    {
        _site.Mode.CurrentMode.Returns(ContextMode.Edit);
        _page = Site.Page<NestingPage>(5, page =>
        {
            page.Outer = new NestingBlock { Inner = new SharedBlock(), List = [new()] };
            page.Offer = new OfferBlock();
            page.Area = _site.Area(new SharedBlock { ContentLink = new ContentReference(20) }, new NestingBlock { Inner = new SharedBlock() });
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Blocks_that_are_properties_say_where_they_are(bool isRouted)
    {
        if (isRouted)
            _site.Route.ContentLink.Returns(new ContentReference(5, 77));

        var props = await _site.RenderAsync(_page);

        Assert.Equal<IEnumerable<string>?>(["Heading", "Outer", "Offer", "Area"], Editable(props));
        var outer = props.GetProperty("outer");
        Assert.Equal<IEnumerable<string>?>(["Outer.Heading", "Outer.Inner", "Outer.List"], Editable(outer));
        Assert.Contains("Outer.Inner.Title", Editable(outer.GetProperty("inner"))!);
        Assert.Contains("Offer.Heading", Editable(props.GetProperty("offer"))!);
    }

    [Fact]
    public async Task Blocks_in_lists_and_content_areas_do_not_pass_for_the_page()
    {
        var props = await _site.RenderAsync(_page);

        Assert.Null(Editable(props.GetProperty("outer").GetProperty("list")[0]));
        foreach (var item in props.GetProperty("area").EnumerateArray())
            Assert.Null(Editable(item.GetProperty("content")));

        Assert.Null(Editable(props.GetProperty("area")[1].GetProperty("content").GetProperty("inner")));
    }

    [Fact]
    public async Task A_shared_block_can_be_edited_when_it_is_what_is_open()
    {
        _site.Route.ContentLink.Returns(new ContentReference(20, 99));

        var props = await _site.RenderAsync(_page);

        Assert.Null(Editable(props));
        Assert.Null(Editable(props.GetProperty("outer")));
        Assert.Contains("Title", Editable(props.GetProperty("area")[0].GetProperty("content"))!);
    }

    private static string[]? Editable(JsonElement props) =>
        props.TryGetProperty("ope", out var names) ? [.. names.EnumerateArray().Select(name => name.GetString()!)] : null;
}
