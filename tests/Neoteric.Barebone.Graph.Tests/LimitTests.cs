using System.Diagnostics;
using System.Text.Json;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Tests;

/// <summary>Anyone can send a query. None of them may take the site down, or keep it busy.</summary>
public sealed class LimitTests
{
    private static readonly string LongText = string.Join(' ', Enumerable.Range(0, 20_000).Select(i => $"word{i}"));

    private static readonly Site Site = new Site().Page("Large", page =>
    {
        page["Heading"] = LongText;
        page["Code"] = "a";
        page["Rank"] = 1L;
    });

    [Fact]
    public void A_long_chain_of_fragments_is_refused()
    {
        var chain = Enumerable.Range(0, 900).Select(i => $" fragment F{i} on ArticlePage {{ ...F{i + 1} }}");
        Assert.Contains("nested deeper", Refused($"{{ ArticlePage {{ items {{ ...F0 }} }} }}{string.Concat(chain)} fragment F900 on ArticlePage {{ Rank }}"), StringComparison.Ordinal);
    }

    [Fact]
    public void Many_fragments_are_refused() =>
        Assert.Contains("too complex", Refused("{ ArticlePage { total } }" + string.Concat(Enumerable.Range(0, 5000).Select(i => $" fragment F{i} on ArticlePage {{ Rank }}"))), StringComparison.Ordinal);

    [Fact]
    public void A_large_answer_is_refused()
    {
        var query = $"{{ ArticlePage {{ items {{ {string.Join(' ', Enumerable.Range(0, 5000).Select(i => $"a{i}: Heading"))} }} }} }}";
        Assert.Contains("too large", Refused(query), StringComparison.Ordinal);
    }

    [Fact]
    public void Many_searches_are_refused() =>
        Assert.Contains("100 times", Refused($"{{ {string.Join(' ', Enumerable.Range(0, 500).Select(i => $"a{i}: ArticlePage {{ total }}"))} }}"), StringComparison.Ordinal);

    [Fact]
    public void Many_facets_are_refused() =>
        Assert.Contains("100 facets", Refused($"{{ ArticlePage {{ facets {{ {string.Join(' ', Enumerable.Range(0, 500).Select(i => $"a{i}: Code {{ count }}"))} }} }} }}"), StringComparison.Ordinal);

    [Fact]
    public void A_fuzzy_search_for_a_whole_book_is_refused() =>
        Assert.Contains("100 with 'fuzzy'", Refused($"{{ ArticlePage(where: {{ Heading: {{ match: \"{LongText[..5000]}\", fuzzy: true }} }}) {{ total }} }}"), StringComparison.Ordinal);

    [Fact]
    public void Questions_about_the_schema_have_a_limit_too()
    {
        var query = "name";
        for (var i = 0; i < 12; i++)
        {
            query = $"fields {{ type {{ ofType {{ name }} name {query} }} }}";
        }
        Assert.Contains("too", Refused($"{{ __schema {{ types {{ {query} }} }} }}"), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_first_errors_are_worked_out()
    {
        var started = Stopwatch.GetTimestamp();
        var problem = Assert.Throws<GraphQueryException>(() => Site.Ask($"{{ ArticlePage {{ items {{ {string.Join(' ', Enumerable.Range(0, 50_000).Select(i => $"Headin{i}"))} }} }} }}"));
        Assert.Equal(100, problem.Errors.Count);
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Repeating_the_same_field_does_not_take_longer_and_longer()
    {
        var started = Stopwatch.GetTimestamp();
        Site.Ask($"{{ ArticlePage {{ items {{ {string.Join(' ', Enumerable.Repeat("Rank", 45_000))} }} }} }}");
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(5));
    }

    /// <summary>The first two types never meet, so only the third shows that the names clash.</summary>
    [Fact]
    public void Fields_that_clash_are_still_found() =>
        Assert.Contains("different fields", Refused("{ ArticlePage { items { a: Heading ... on ArticlePage { a: Code } } } }"), StringComparison.Ordinal);

    [Fact]
    public void A_variable_that_is_used_many_times_counts_each_time()
    {
        var many = $"{{\"w\":{{\"_or\":[{string.Join(',', Enumerable.Repeat("{\"Rank\":{\"exist\":true}}", 500))}]}}}}";
        var query = $"query($w: ArticlePageWhereInput) {{ ArticlePage(where: {{ _or: [{string.Join(' ', Enumerable.Repeat("$w", 500))}] }}) {{ total }} }}";
        Assert.Contains("5000 conditions", Assert.Throws<GraphQueryException>(() => Site.Ask(query, variables: many)).Errors[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_type_with_many_lists_is_refused() =>
        Assert.Contains("lists", Refused("query($a: [[[[[[[Int]]]]]]]) { ArticlePage { total } }"), StringComparison.Ordinal);

    /// <summary>One page cannot be of both types, so the names never meet.</summary>
    [Theory]
    [InlineData("{ _Content { items { ... on ArticlePage { _metadata { n: displayName } } ... on TextBlock { _metadata { n: key } } } } }")]
    [InlineData("{ _Content { items { ... on ArticlePage { Body { html } } ... on TextBlock { Body { html(highlight: { enabled: true }) } } } } }")]
    public void Different_types_can_use_the_same_names(string query) => Assert.Equal(JsonValueKind.Object, Site.Ask(query).GetProperty("data").ValueKind);

    [Theory]
    [InlineData("{ _Content { items { _metadata { n: displayName } ... on TextBlock { _metadata { n: key } } } } }", "different fields")]
    [InlineData("{ _Content { items { ... on ArticlePage { n: Heading } ... on TextBlock { n: Body { html } } } } }", "conflicting types")]
    public void Names_that_can_meet_have_to_agree(string query, string message) => Assert.Contains(message, Refused(query), StringComparison.Ordinal);

    [Fact]
    public void An_editor_with_a_normal_query_notices_nothing() =>
        Assert.Equal(["Large"], Site.Names("where: { _fulltext: { match: \"wrd15\", fuzzy: true } }", Reader.Trusted));

    private static string Refused(string query) => Assert.Throws<GraphQueryException>(() => Site.Ask(query)).Errors[0].Message;
}
