using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.Conversion;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone.Tests;

public partial class GraphMapTests
{
    private static readonly string TypeScript = Generate();

    private static string Generate(Action<BareboneOptions>? configure = null, Type? fromElsewhere = null)
    {
        var services = new Site(configure).Services;
        var contracts = services.GetRequiredService<PropsContracts>();
        var scan = services.GetRequiredService<AssemblyScan>();
        if (fromElsewhere is not null)
            scan.ContentTypes.Remove(fromElsewhere);

        var map = new GraphMap(contracts, contracts.WithoutConverters(services.GetRequiredService<BuiltInConverters>(), scan), scan);
        return new TypeScriptGenerator(services.GetRequiredService<BareboneOptions>(), contracts, scan, map).Generate();
    }

    /// <summary>What is said of a type, on one line.</summary>
    private static string Of(string section, string name, string? typeScript = null)
    {
        var after = (typeScript ?? TypeScript).Split(section)[1];
        var match = Regex.Match(after, $@"^( +){Regex.Escape(name)}: \{{\n(.*?)^\1\}}", RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.True(match.Success, $"There is no {name} in {section}");
        return Spaces().Replace(match.Groups[2].Value, " ").Trim();
    }

    [Theory]
    [InlineData("heading: [\"Heading\", \"text\"]")]
    [InlineData("sortOrder: [\"SortOrder\", \"int!\"]")]
    [InlineData("rating: [\"Rating\", \"float\"]")]
    [InlineData("theme: [\"Theme\", \"enum!\", { \"0\": \"Light\", \"1\": \"Dark\" }]")]
    [InlineData("mainBody: [\"MainBody\", \"html\"]")]
    [InlineData("related: [\"Related\", \"reference\"]")]
    [InlineData("links: [\"Links\", \"link[]!\"]")]
    [InlineData("tags: [\"Tags\", \"text[]!\"]")]
    [InlineData("mainArea: [\"MainArea\", \"area!\"]")]
    [InlineData("hero: [\"Hero\", \"block!\", \"HeroBlock\"]")]
    [InlineData("seoTitle: [\"MetaTitle\", \"text\"]")] // Another name as a prop
    [InlineData("image: [\"Image\", \"reference\"]")] // Has a converter, which gets this
    public void Says_where_a_property_is(string field) => Assert.Contains(field, Of("export const contentMap", "ArticlePage"), StringComparison.Ordinal);

    [Theory]
    [InlineData("shout")]
    [InlineData("internalNote")]
    [InlineData("notStored")]
    [InlineData("stats")]
    public void Leaves_out_what_is_not_there(string prop) => Assert.DoesNotContain(prop + ":", Of("export const contentMap", "ArticlePage"), StringComparison.Ordinal);

    [Fact]
    public void A_property_with_code_in_it_is_still_in_the_CMS()
    {
        Assert.Contains("heading: [\"Heading\", \"text\"]", Of("export const contentMap", "NewsPage"), StringComparison.Ordinal);
        Assert.Contains("\"heading\"", Of("export interface FromCode", "NewsPage"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ArticlePage", "content: FromGraph[\"ArticlePage\"]; props: Pick<ArticlePage, \"image\" | \"shout\" | \"stats\">;")]
    [InlineData("ArticleTeaser", "content: FromGraph[\"ArticlePage\"]; props: Teaser;")]
    [InlineData("OfferBlock", "content: FromGraph[\"OfferBlock\"]; props: Pick<OfferBlock, \"title\" | \"priceText\" | \"target\" | \"details\" | \"campaign\">;")]
    [InlineData("PageContext", "content: { url: string | null; locale: string }; props: PageContext;")]
    public void Lists_what_only_the_code_knows(string component, string expected) => Assert.Equal(expected, Of("export interface FromCode", component));

    [Fact]
    public void Says_nothing_of_a_component_that_only_needs_its_properties() =>
        Assert.DoesNotContain("PlainPage", TypeScript.Split("export interface FromGraph")[1].Split("export const contentMap")[0], StringComparison.Ordinal);

    [Fact]
    public void Says_what_a_model_replaces()
    {
        Assert.Contains("code: \"all\"", Of("export const contentMap", "OfferBlock"), StringComparison.Ordinal);
        Assert.Contains(" code: \"some\", teaserCode: \"all\"", Of("export const contentMap", "ArticlePage"), StringComparison.Ordinal);
        Assert.DoesNotContain("ode:", Of("export const contentMap", "PlainPage"), StringComparison.Ordinal);
    }

    [Fact]
    public void Leaves_out_what_the_CMS_does_not_know()
    {
        Assert.DoesNotContain("NotAContentType: {", TypeScript, StringComparison.Ordinal);
        Assert.DoesNotContain("odd:", Of("export const contentMap", "OddPage"), StringComparison.Ordinal);
        Assert.Contains("Pick<OddPage, \"odd\">", Of("export interface FromCode", "OddPage"), StringComparison.Ordinal);
    }

    [Fact]
    public void Has_the_blocks_that_come_from_elsewhere()
    {
        var typeScript = Generate(fromElsewhere: typeof(HeroBlock));
        Assert.Contains("title: [\"Title\", \"text\"]", Of("export const contentMap", "HeroBlock", typeScript), StringComparison.Ordinal);
    }

    [Fact]
    public void Types_that_share_a_component_share_its_code()
    {
        var typeScript = Generate(options => options.ComponentName = type => type.IsAssignableTo(typeof(OfferBlock)) ? "Offer" : type.Name);
        Assert.StartsWith("content: FromGraph[\"LastOfferBlock\"] | FromGraph[\"OfferBlock\"] |", Of("export interface FromCode", "Offer", typeScript), StringComparison.Ordinal);
    }

    [Fact]
    public void Follows_the_options()
    {
        var typeScript = Generate(options =>
        {
            options.EnumsAsNumbers = true;
            options.OmitNulls = true;
        });
        Assert.Contains("theme: [\"Theme\", \"int!\"]", Of("export const contentMap", "ArticlePage", typeScript), StringComparison.Ordinal);
        Assert.Contains("omitNulls: true", typeScript, StringComparison.Ordinal);
        Assert.Contains("heading?: string; sortOrder: number;", Of("export interface FromGraph", "ArticlePage", typeScript), StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
