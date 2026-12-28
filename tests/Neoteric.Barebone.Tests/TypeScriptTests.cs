using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone.Tests;

public class TypeScriptTests
{
    private readonly Site _site = new(options => options.AddTypeScriptModel<SearchResults>());

    public record SearchResults(int Total, IReadOnlyList<Teaser> Hits);

    private TypeScriptGenerator Generator => GeneratorFor(_site);

    private static TypeScriptGenerator GeneratorFor(Site site) => new(
        site.Services.GetRequiredService<BareboneOptions>(),
        site.Services.GetRequiredService<PropsContracts>(),
        site.Services.GetRequiredService<AssemblyScan>());

    [Fact]
    public void Props_that_can_be_left_out_are_optional()
    {
        var typeScript = GeneratorFor(new Site(options => options.OmitNulls = true)).Generate();

        Assert.Contains("    heading?: string;\n    sortOrder: number;\n    rating?: number;\n", typeScript, StringComparison.Ordinal);
    }

    [Fact]
    public void Interfaces_describe_the_props()
    {
        var typeScript = Generator.Generate();

        Assert.Contains("""
            export interface ArticlePage {
                heading: string | null;
                sortOrder: number;
                rating: number | null;
                theme: "Light" | "Dark";
                mainBody: string | null;
                related: string | null;
                links: Link[];
                tags: string[];
                mainArea: ContentAreaItem[];
                hero: HeroBlock | SharedBlock | null;
                image: Image | null;
                seoTitle: string | null;
                shout: string;
                stats: Stats | null;
                locale: string;
                contentLink: string;
                parentLink: string;
                startPublish: string | null;
                changed: string;
                /** The CMS properties behind these props. Only present in edit mode. */
                ope?: string[];
            }
            """.ReplaceLineEndings("\n"), typeScript, StringComparison.Ordinal);
        Assert.Contains("export interface SearchResults {", typeScript, StringComparison.Ordinal);
        Assert.Contains("texts: Record<string, string | null>;", typeScript, StringComparison.Ordinal);
    }

    [Fact]
    public void Awkward_types_still_give_valid_TypeScript()
    {
        var typeScript = Generator.Generate();

        // What the CMS stores is null until somebody fills it in, whatever the property is set to.
        Assert.Contains("""
            export interface Record2 {
                neverFilledIn: string | null;
                local: LocalPart;
                key: string | null;
                computed: string;
                map: Record<string, number>;
                lid: LidOfPoint;
                /**
            """.ReplaceLineEndings("\n"), typeScript, StringComparison.Ordinal);
        Assert.Contains("""Item<"Record", Record2>""", typeScript, StringComparison.Ordinal);
    }

    [Fact]
    public void Pages_are_listed_by_component()
    {
        var typeScript = GeneratorFor(new Site(options =>
            options.ComponentName = type => type == typeof(PlainPage) || type == typeof(OfferPage) ? "pages/Plain" : type.Name)).Generate();

        Assert.Contains("\n    \"pages/Plain\": OfferPage | PlainPage;\n", typeScript, StringComparison.Ordinal);
        Assert.Contains("\n    EventPage: EventPage;\n", typeScript, StringComparison.Ordinal);
    }

    [Fact]
    public void Teasers_that_are_the_same_are_listed_once()
    {
        var typeScript = GeneratorFor(new Site(options => options.TeaserName = _ => "PageTeaser")).Generate();

        Assert.Equal(2, typeScript.Split("""TeaserItem<"PageTeaser", Teaser>""").Length);
    }

    [Fact]
    public void Content_area_items_are_discriminated_by_component_name()
    {
        var typeScript = Generator.Generate();

        Assert.Contains("""Item<"HeroBlock", HeroBlock>""", typeScript, StringComparison.Ordinal);
        Assert.Contains("""TeaserItem<"NewsTeaser", Teaser>""", typeScript, StringComparison.Ordinal);
        Assert.Contains("""TeaserItem<"PlainTeaser", Omit<PlainPage, "mainArea">>""", typeScript, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_json_has_exactly_the_props_the_interface_declares()
    {
        var typeScript = Generator.Generate();
        var start = typeScript.IndexOf("interface ArticlePage {", StringComparison.Ordinal);
        var declared = typeScript[start..typeScript.IndexOf('}', start)].Split('\n')
            .Where(line => line.Contains(": ", StringComparison.Ordinal) && !line.Contains("?:", StringComparison.Ordinal))
            .Select(line => line.Trim().Split(':')[0]);

        var props = await _site.RenderAsync(Site.Page<ArticlePage>(5));

        Assert.Equal(declared.Append("context"), props.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task The_file_is_only_written_when_something_changed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}", "content.ts");
        try
        {
            Assert.True(await Generator.WriteFileAsync(path, default));
            await File.WriteAllTextAsync(path, (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\r\n"));
            Assert.False(await Generator.WriteFileAsync(path, default));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }
}
