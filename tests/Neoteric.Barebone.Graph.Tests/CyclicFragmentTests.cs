using System.Diagnostics;
using System.Text.Json;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Language;

namespace Neoteric.Barebone.Graph.Tests;

/// <summary>Optimizely's SDK writes fragments that use themselves, for content that can hold its own type.</summary>
public sealed class CyclicFragmentTests
{
    private const string Cyclic = "fragment A on ArticlePage { Heading Blocks { ...A ...B } } fragment B on TextBlock { Title }";

    /// <summary>A chain of pages, each in the content area of the one before.</summary>
    private static Site Chain(int length, bool closed = false)
    {
        var site = new Site();
        for (var i = 0; i < length; i++)
        {
            var (number, next) = (i, i + 1 < length ? i + 1 : closed ? 0 : -1);
            site.Page($"P{i}", page =>
            {
                page["Heading"] = $"P{number}";
                page["Blocks"] = next < 0 ? new object?[] { Site.Block("End", "") } : [new DocumentReference(Site.IdOf(next))];
            }, key: Site.KeyOf(i));
        }
        return site;
    }

    [Fact]
    public void A_fragment_can_go_on_for_as_long_as_there_is_content()
    {
        var page = First(Chain(4).Ask($"{{ ArticlePage {{ items {{ ...A }} }} }} {Cyclic}"));
        Assert.Equal("""{"Heading":"P0","Blocks":[{"Heading":"P1","Blocks":[{"Heading":"P2","Blocks":[{"Heading":"P3","Blocks":[{"Title":"End"}]}]}]}]}""", page.GetRawText());
    }

    [Fact]
    public void Content_that_holds_itself_ends_after_ten_levels()
    {
        var page = First(Chain(2, closed: true).Ask($"{{ ArticlePage {{ items {{ ...A }} }} }} {Cyclic}"));
        var levels = 0;
        while (page.GetProperty("Blocks") is { ValueKind: JsonValueKind.Array } blocks && blocks[0].ValueKind == JsonValueKind.Object)
        {
            page = blocks[0];
            levels++;
        }
        Assert.Equal(10, levels);
    }

    [Theory]
    [InlineData("{ ...A } fragment A on Query { ...B } fragment B on Query { ...A }")]
    [InlineData("{ __schema { types { ...T } } } fragment T on __Type { name ofType { ...T } }")]
    [InlineData("{ ArticlePage { items { ...A } } } fragment A on ArticlePage { Rank ... on ArticlePage { ...A } }")]
    public void One_that_never_ends_is_refused(string query) =>
        Assert.Contains("within itself", Assert.Throws<GraphQueryException>(() => new Site().Ask(query)).Errors[0].Message, StringComparison.Ordinal);

    [Fact]
    public void Fields_that_clash_further_down_are_still_found() =>
        Assert.Contains("different fields", Assert.Throws<GraphQueryException>(() => new Site().Ask(
            "{ ArticlePage { items { ...A } } } fragment A on ArticlePage { x: Heading Blocks { ...C ...A } } fragment C on ArticlePage { x: Code }")).Errors[0].Message, StringComparison.Ordinal);

    /// <summary>What the SDK writes for a site with many types, where any of them can be in the content area of any other.</summary>
    [Fact]
    public void Many_that_use_each_other_are_no_problem()
    {
        var all = string.Join(' ', Enumerable.Range(0, 150).Select(i => $"...F{i}"));
        var fragments = string.Concat(Enumerable.Range(0, 150).Select(i => $" fragment F{i} on ArticlePage {{ {string.Join(' ', Enumerable.Range(0, 12).Select(field => $"f{i}_{field}: Heading"))} b{i}: Blocks {{ __typename {all} }} }}"));
        var started = Stopwatch.GetTimestamp();
        Assert.Equal(JsonValueKind.Object, new Site().Ask($"{{ ArticlePage {{ items {{ {all} }} }} }}{fragments}").GetProperty("data").ValueKind);
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(2));
    }

    /// <summary>Each field selects another mix of the fragments, so that there is always something new to compare.</summary>
    [Theory]
    [InlineData(900, 2)]
    [InlineData(300, 8)]
    [InlineData(40, 30)]
    public void Those_made_to_keep_the_site_busy_are_over_quickly(int count, int fields)
    {
        var random = new Random(1);
        var fragments = string.Concat(Enumerable.Range(0, count).Select(i =>
            $" fragment F{i} on ArticlePage {{ {string.Join(' ', Enumerable.Range(0, fields).Select(field => $"b{random.Next(fields * 3)}: Blocks {{ ...F{(i + field + 1) % count} {(random.Next(4) == 0 ? $"...F{random.Next(count)}" : "")} }}"))} }}"));
        var started = Stopwatch.GetTimestamp();
        var problem = Record.Exception(() => new Site().Ask($"{{ ArticlePage {{ items {{ ...F0 }} }} }}{fragments}"));
        Assert.True(problem is null || problem is GraphQueryException refused && refused.Errors[0].Message.Contains("too complex", StringComparison.Ordinal), problem?.ToString());
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(5));
    }

    /// <summary>Fragments in a circle, each deep in the one before. Too deep a query ends the process, so this has to be refused.</summary>
    [Theory]
    [InlineData(20, 190, true)]
    [InlineData(20, 190, false)]
    [InlineData(900, 0, true)]
    [InlineData(900, 0, false)]
    public void Those_made_to_exhaust_the_stack_are_refused(int count, int depth, bool backwards)
    {
        var fragments = Enumerable.Range(0, count).Select(i => i == count - 1
            ? $" fragment F{i} on ArticlePage {{ Blocks {{ ...F0 }} }}"
            : $" fragment F{i} on ArticlePage {{ {string.Concat(Enumerable.Repeat("... { ", depth))} ...F{i + 1} {new string('}', depth)} }}");
        var query = $"{{ ArticlePage {{ items {{ ...F0 }} }} }}{string.Concat(backwards ? fragments.Reverse() : fragments)}";
        Assert.Contains("nested deeper", Assert.Throws<GraphQueryException>(() => new Site().Ask(query)).Errors[0].Message, StringComparison.Ordinal);
    }

    private static JsonElement First(JsonElement answer) =>
        answer.GetProperty("data").GetProperty("ArticlePage").GetProperty("items").EnumerateArray().First(item => item.GetProperty("Heading").GetString() == "P0");
}
