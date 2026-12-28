using System.Security.Principal;
using System.Text.Json;
using EPiServer.Core;
using EPiServer.Security;
using EPiServer.VisualBuilder;
using EPiServer.VisualBuilder.Compositions;
using EPiServer.Web;
using Microsoft.Extensions.DependencyInjection;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.TypeScript;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public class LandingExperience : ExperienceData
{
    public virtual string? Heading { get; set; }
}

public class GridSection : SectionData
{
    public virtual string? Theme { get; set; }
}

public class FailingSection : SectionData;

public record FailingSectionView(string Title);

public class FailingSectionModel : PropsModel<FailingSection, FailingSectionView>
{
    public override FailingSectionView Create(FailingSection section, PropsScope scope) => throw new InvalidOperationException("No section");
}

public class SharedSection : GridSection, IContent
{
    public ContentReference ContentLink { get; set; } = ContentReference.EmptyReference;
    public ContentReference ParentLink { get; set; } = ContentReference.EmptyReference;
    public string Name { get; set; } = "";
    public Guid ContentGuid { get; set; }
    public bool IsDeleted { get; set; }
}

public class CompositionTests
{
    private readonly Site _site = new();

    public CompositionTests() => _site.Access.HasAccess(default!, default!, default).ReturnsForAnyArgs(true);

    private async Task<JsonElement> RenderAsync(params CompositionNode[] nodes)
    {
        var page = Site.Page<LandingExperience>(5, p => p.Heading = "Hi");
        _site.Compositions.ToComposition(page, Arg.Any<bool>()).Returns(new Composition { Key = "root", Nodes = nodes });
        return await _site.RenderAsync(page);
    }

    private static ComponentNode Component(string key, BlockData block) => new() { Key = key, LayoutType = "section", Component = block };

    private static SectionNode Section(string key, SectionData section, params CompositionNode[] nodes) =>
        new() { Key = key, SectionData = section, Nodes = nodes };

    private static IEnumerable<string?> Keys(JsonElement node) =>
        node.GetProperty("nodes").EnumerateArray().Select(child => child.GetProperty("key").GetString());

    [Fact]
    public async Task Editors_can_edit_sections_and_components_in_place()
    {
        _site.Mode.CurrentMode.Returns(ContextMode.Edit);

        var props = await RenderAsync(Section("s1", new GridSection(), Component("nesting", new NestingBlock { Inner = new SharedBlock() })));

        var section = props.GetProperty("composition").GetProperty("nodes")[0];
        AssertHas("Theme", section.GetProperty("item").GetProperty("content"));
        var component = section.GetProperty("nodes")[0].GetProperty("item").GetProperty("content");
        AssertHas("Heading", component);
        AssertHas("Inner.Title", component.GetProperty("inner"));

        static void AssertHas(string name, JsonElement content) =>
            Assert.Contains(name, content.GetProperty("ope").EnumerateArray().Select(item => item.GetString()));
    }

    [Fact]
    public async Task A_section_whose_model_fails_still_has_what_is_in_it()
    {
        var props = await RenderAsync(Section("s1", new FailingSection(), Component("hero", new HeroBlock { Title = "T" })));

        var section = props.GetProperty("composition").GetProperty("nodes")[0];
        Assert.Equal(JsonValueKind.Null, section.GetProperty("item").ValueKind);
        Assert.Equal(["hero"], Keys(section));
        Assert.Contains("No section", Assert.Single(_site.Log.Messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_experience_has_its_sections_and_components_in_place()
    {
        var column = new StructureNode { Key = "col", NodeType = "column", LayoutType = "grid", Nodes = [Component("hero", new HeroBlock { Title = "T" })] };
        column.WithStyles("wide", new() { ["Gap"] = "large" });

        var props = await RenderAsync(Section("s1", new GridSection { Theme = "dark" }, column));

        Assert.Equal("Hi", props.GetProperty("heading").GetString());
        Assert.False(props.TryGetProperty("layout", out _));
        var composition = props.GetProperty("composition");
        Assert.Equal("experience", composition.GetProperty("nodeType").GetString());

        var section = composition.GetProperty("nodes")[0];
        Assert.Equal("GridSection", section.GetProperty("item").GetProperty("componentName").GetString());
        Assert.Equal("dark", section.GetProperty("item").GetProperty("content").GetProperty("theme").GetString());

        var json = section.GetProperty("nodes")[0];
        Assert.Equal("column", json.GetProperty("nodeType").GetString());
        Assert.Equal("wide", json.GetProperty("displayTemplateKey").GetString());
        Assert.Equal("large", json.GetProperty("displaySettings").GetProperty("Gap").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("item").ValueKind);
        Assert.Equal("T", json.GetProperty("nodes")[0].GetProperty("item").GetProperty("content").GetProperty("title").GetString());
    }

    [Fact]
    public async Task Shared_parts_the_visitor_may_not_read_are_left_out_with_all_that_is_in_them()
    {
        var block = new SharedBlock { ContentLink = new ContentReference(20) };
        var section = new SharedSection { ContentLink = new ContentReference(21) };
        _site.Access.HasAccess(Arg.Is<IContent>(c => c == block || c == section), Arg.Any<IPrincipal>(), AccessLevel.Read).Returns(false);

        var props = await RenderAsync(
            Component("hidden", block), Section("hiddenSection", section, Component("inner", new HeroBlock())), Component("shown", new HeroBlock()));

        Assert.Equal(["shown"], Keys(props.GetProperty("composition")));
    }

    [Fact]
    public async Task A_shared_section_is_not_written_twice_in_an_experience_but_has_its_parts_when_shown_by_itself()
    {
        var section = new SharedSection { ContentLink = new ContentReference(21) };
        _site.Compositions.ToSectionComposition(section, Arg.Any<bool>()).Returns(Section("alone", section, Component("c", new HeroBlock())));

        var within = (await RenderAsync(Section("s", section, Component("c", new HeroBlock())))).GetProperty("composition").GetProperty("nodes")[0];
        Assert.Equal(["c"], Keys(within));
        Assert.Equal(JsonValueKind.Null, within.GetProperty("item").GetProperty("content").GetProperty("composition").ValueKind);

        Assert.Equal(["c"], Keys((await _site.RenderAsync(section)).GetProperty("composition")));
    }

    [Fact]
    public async Task A_shared_section_in_a_content_area_has_its_parts_without_a_warning()
    {
        var section = new SharedSection { ContentLink = new ContentReference(21) };
        _site.Compositions.ToSectionComposition(section, Arg.Any<bool>()).Returns(Section("alone", section, Component("c", new HeroBlock())));

        var props = await _site.RenderAsync(Site.Page<PlainPage>(1, page => page.MainArea = _site.Area(section)));

        var composition = props.GetProperty("mainArea")[0].GetProperty("content").GetProperty("composition");
        Assert.Equal(JsonValueKind.Null, composition.GetProperty("item").ValueKind);
        Assert.Equal(["c"], Keys(composition));
        Assert.Empty(_site.Log.Messages);
    }

    [Theory]
    [InlineData(ContextMode.Default, true)]
    [InlineData(ContextMode.Edit, false)]
    [InlineData(ContextMode.Preview, false)]
    public async Task Only_editors_see_what_is_not_published(ContextMode mode, bool onlyPublished)
    {
        _site.Mode.CurrentMode.Returns(mode);
        await RenderAsync();
        _site.Compositions.Received().ToComposition(Arg.Any<ExperienceData>(), onlyPublished);
    }

    [Fact]
    public async Task Content_areas_are_filtered_for_the_visitor()
    {
        var area = _site.Area(new HeroBlock { Title = "hidden" }, new HeroBlock { Title = "shown" });
        _site.ItemFilter.When(f => f.FilterAsync(Arg.Any<IList<ContentAreaItem>>(), Arg.Any<IPrincipal>(), Arg.Any<ContextMode>()))
            .Do(call => call.Arg<IList<ContentAreaItem>>().RemoveAt(0));

        var items = (await _site.RenderAsync(new HeroBlock { Nested = area })).GetProperty("nested");

        Assert.Equal("shown", Assert.Single(items.EnumerateArray()).GetProperty("content").GetProperty("title").GetString());
        Assert.Equal(2, area.Items.Count);
    }

    [Fact]
    public void Compositions_are_described_and_left_out_of_teasers()
    {
        var typeScript = new TypeScriptGenerator(
            _site.Services.GetRequiredService<BareboneOptions>(),
            _site.Services.GetRequiredService<PropsContracts>(),
            _site.Services.GetRequiredService<AssemblyScan>()).Generate();

        Assert.Contains("export interface CompositionNode {", typeScript, StringComparison.Ordinal);
        Assert.Contains("    composition: CompositionNode;\n", typeScript, StringComparison.Ordinal);
        Assert.Contains("    composition: CompositionNode | null;\n", typeScript, StringComparison.Ordinal);
        Assert.Contains("""Omit<LandingExperience, "composition">""", typeScript, StringComparison.Ordinal);
    }
}
