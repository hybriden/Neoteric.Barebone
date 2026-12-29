using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Resources;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Tests;

public sealed class QueryTests
{
    private static readonly Site Site = new Site()
        .Page("Bears", page => (page["Heading"], page["Rank"], page["Code"], page["Body"]) = ("Alloy saves the bears", 3L, "a", Site.RichText("<p>Running with <b>bears</b> in the forest</p>")))
        .Page("Forest", page => (page["Heading"], page["Rank"], page["Code"], page["Body"]) = ("The forest", 1L, "b", Site.RichText("<p>Trees, and one bear</p>")))
        .Page("Harbour", page => (page["Heading"], page["Rank"]) = ("Boats in the harbour", 2L))
        .Page("Havn", page => page["Heading"] = "Båtene i havnen", language: "no")
        .Page("Unfinished", page => page["Heading"] = "Secret bears", Site.Draft);

    [Theory]
    [InlineData("where: { Rank: { gt: 1 } }", "Bears|Harbour")]
    [InlineData("where: { Rank: { exist: false } }", "Havn")]
    [InlineData("where: { Code: { in: [\"a\", \"b\"] } }", "Bears|Forest")]
    [InlineData("where: { Code: { notEq: \"a\" } }", "Forest|Harbour|Havn")]
    [InlineData("where: { _or: [{ Rank: { eq: 3 } }, { Rank: { eq: 2 } }] }", "Bears|Harbour")]
    [InlineData("where: { _not: [{ Rank: { eq: 3 } }], Rank: { exist: true } }", "Forest|Harbour")]
    [InlineData("where: { _metadata: { displayName: { startsWith: \"Ha\" } } }", "Harbour|Havn")]
    [InlineData("where: { Code: { like: \"_\" } }", "Bears|Forest")]
    [InlineData("locale: no", "Havn")]
    [InlineData("orderBy: { Rank: DESC }", "Bears|Harbour|Forest|Havn")]
    [InlineData("orderBy: { _metadata: { displayName: ASC } }, skip: 1, limit: 2", "Forest|Harbour")]
    public void Finds_and_sorts(string arguments, string expected) => Assert.Equal(expected.Split('|'), Site.Names(arguments));

    [Theory]
    [InlineData("bear", "Bears|Forest")]
    [InlineData("run", "Bears")]
    [InlineData("zebra", "")]
    [InlineData("the", "")]
    public void Full_text_knows_the_forms_of_a_word_and_ranks_the_best_first(string phrase, string expected) =>
        Assert.Equal(expected.Split('|', StringSplitOptions.RemoveEmptyEntries), Site.Names($"locale: en, where: {{ _fulltext: {{ match: \"{phrase}\" }} }}, orderBy: {{ _ranking: RELEVANCE }}"));

    [Fact]
    public void Norwegian_has_its_own_stems() => Assert.Equal(["Havn"], Site.Names("where: { Heading: { match: \"båter\" } }"));

    [Theory]
    [InlineData("contains: \"boats in the harbour\"", "Harbour")]
    [InlineData("contains: \"harbour boats\"", "")]
    [InlineData("match: \"harbor\"", "")]
    [InlineData("match: \"harbor\", fuzzy: true", "Harbour")]
    public void Phrases_and_misspellings(string condition, string expected) =>
        Assert.Equal(expected.Split('|', StringSplitOptions.RemoveEmptyEntries), Site.Names($"locale: en, where: {{ Heading: {{ {condition} }} }}"));

    /// <summary>A text is analyzed the first time it is searched, which is when its words become known.</summary>
    [Fact]
    public void A_word_nobody_has_seen_before_is_found_the_first_time()
    {
        var word = "x" + Guid.NewGuid().ToString("N");
        Assert.Equal(["New"], new Site().Page("Old", page => page["Heading"] = "nothing").Page("New", page => page["Heading"] = word).Names($"where: {{ Heading: {{ match: \"{word}\" }} }}"));
    }

    [Fact]
    public void Drafts_are_for_those_with_the_secret()
    {
        Assert.DoesNotContain("Unfinished", Site.Names("limit: 100"));
        Assert.Contains("Unfinished", Site.Names("limit: 100", Reader.Trusted));
    }

    [Fact]
    public void Facets_count_and_filter()
    {
        var answer = Site.Ask("{ ArticlePage { total facets { Code(filters: [\"a\"]) { name count } } } }").GetProperty("data").GetProperty("ArticlePage");
        Assert.Equal(1, answer.GetProperty("total").GetInt32());
        // A filter does not take away the other choices.
        Assert.Equal(["a", "b"], answer.GetProperty("facets").GetProperty("Code").EnumerateArray().Select(facet => facet.GetProperty("name").GetString()!).Order());
    }

    [Fact]
    public void A_cursor_gets_through_everything_once()
    {
        var site = new Site();
        for (var i = 0; i < 25; i++)
        {
            site.Page($"Page {i}");
        }
        var (seen, cursor) = (new List<string>(), "");
        do
        {
            var page = site.Ask($"{{ ArticlePage(limit: 10, cursor: \"{cursor}\") {{ cursor items {{ _metadata {{ displayName }} }} }} }}").GetProperty("data").GetProperty("ArticlePage");
            seen.AddRange(page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("_metadata").GetProperty("displayName").GetString()!));
            cursor = page.GetProperty("cursor").GetString()!;
        }
        while (cursor.Length > 0);
        Assert.Equal(25, seen.Count);
        Assert.Equal(25, seen.Distinct().Count());
    }

    [Fact]
    public void Synonyms_only_apply_in_the_slot_that_is_asked_for()
    {
        var resources = new SearchResources(new Synonyms([.. Synonyms.Parse("grizzly, bears", 1, "en")]), [], []);
        Assert.Contains("Bears", Site.Names("locale: en, where: { Heading: { match: \"grizzly\", synonyms: ONE } }", resources: resources));
        Assert.Empty(Site.Names("locale: en, where: { Heading: { match: \"grizzly\", synonyms: TWO } }", resources: resources));
        Assert.Empty(Site.Names("locale: en, where: { Heading: { match: \"grizzly\" } }", resources: resources));
    }

    [Fact]
    public void Variables_fragments_aliases_and_directives()
    {
        var answer = Site.Ask(
            "query Q($rank: Int!, $more: Boolean = false) { found: ArticlePage(where: { Rank: { eq: $rank } }) { items { ...Page Heading @include(if: $more) } } } fragment Page on ArticlePage { __typename Rank }",
            variables: "{\"rank\": 2}").GetProperty("data").GetProperty("found").GetProperty("items")[0];
        Assert.Equal("ArticlePage", answer.GetProperty("__typename").GetString());
        Assert.Equal(2, answer.GetProperty("Rank").GetInt32());
        Assert.False(answer.TryGetProperty("Heading", out _));
    }

    [Theory]
    [InlineData("{ Nope { total } }", "Cannot query field \"Nope\" on type \"Query\".")]
    [InlineData("{ ArticlePage { total ", "Syntax Error: Expected Name, found <EOF>.")]
    [InlineData("query($a: Int!) { ArticlePage(limit: $a) { total } }", "Variable \"$a\" of required type \"Int!\" was not provided.")]
    [InlineData("{ ArticlePage(limit: 100, skip: 9950) { total } }", "The sum of 'skip' and 'limit' cannot be more than 10000. Use 'cursor' to go further.")]
    [InlineData("{ ...A } fragment A on Query { ...A }", "Cannot spread fragment \"A\" within itself.")]
    public void Says_what_is_wrong_with_a_query(string query, string message) =>
        Assert.Contains(message, Assert.Throws<GraphQueryException>(() => Site.Ask(query)).Errors.Select(error => error.Message));

    [Fact]
    public void A_query_nested_to_exhaust_the_stack_is_refused() =>
        Assert.Throws<GraphQueryException>(() => Site.Ask(string.Concat(Enumerable.Repeat("{ a", 100_000))));

    [Fact]
    public void A_field_can_get_a_new_value()
    {
        var node = new Node("ArticlePage") { ["Rank"] = 1L, ["Code"] = null };
        node["Rank"] = 2L;
        Assert.Equal(2L, node["Rank"]);
        Assert.Equal(["Rank"], node.Names.ToArray());
    }
}
