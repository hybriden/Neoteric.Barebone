using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Tests;

/// <summary>Whoever has the public key must never get to see, or even notice, what is not for everyone.</summary>
public sealed class AccessTests
{
    private static readonly Site Closed = new Site().Page("Open", page =>
    {
        page["Body"] = Site.RichText("<p>welcome</p>");
        page["Blocks"] = new object?[] { Site.Block("open block", "<p>free</p>"), Site.Block("closed block", "<p>secret plans</p>", Site.Members) };
    });

    private const string Search = "where: { _fulltext: { match: \"secret\" } }";

    [Fact]
    public void A_restricted_block_cannot_be_found_through_the_page_it_is_on() => Assert.Empty(Closed.Names(Search));

    [Fact]
    public void Someone_who_may_see_the_block_finds_the_page() =>
        Assert.Equal(["Open"], Closed.Names(Search, new Reader { Roles = new HashSet<string> { Visibility(), "Members" } }));

    [Theory]
    [InlineData("_fulltext")]
    [InlineData("_json")]
    [InlineData("Blocks { ... on TextBlock { Title Body { html } } }")]
    [InlineData("_fulltext(highlight: { enabled: true })")]
    public void A_restricted_block_is_never_shown(string field)
    {
        var answer = Closed.Ask($"{{ ArticlePage {{ items {{ {field} }} }} }}").GetRawText();
        Assert.DoesNotContain("secret", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("closed", answer, StringComparison.Ordinal);
    }

    private static string Visibility() => Documents.Visibility.Everyone;
}
