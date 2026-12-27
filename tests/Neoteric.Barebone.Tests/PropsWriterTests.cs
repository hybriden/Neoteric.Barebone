using System.Text;
using System.Text.Json;
using Neoteric.Barebone.Json;

namespace Neoteric.Barebone.Tests;

public class PropsWriterTests
{
    private static string Write(Action<PropsWriter> write)
    {
        using var writer = new PropsWriter();
        write(writer);
        return Encoding.UTF8.GetString(writer.Written);
    }

    [Fact]
    public void Commas_are_placed_between_values_and_nowhere_else()
    {
        var json = Write(w =>
        {
            w.WriteStartObject();
            w.WriteName("a");
            w.WriteStartArray();
            w.WriteStartArray();
            w.WriteEndArray();
            w.WriteStartObject();
            w.WriteEndObject();
            w.WriteNumber(1);
            w.WriteString("x,[");
            w.WriteNull();
            w.WriteEndArray();
            w.WriteName("b");
            w.WriteBoolean(true);
            w.WriteEndObject();
        });

        Assert.Equal("""{"a":[[],{},1,"x,[",null],"b":true}""", json);
    }

    [Theory]
    [InlineData("")]
    [InlineData("plain")]
    [InlineData("quote \" backslash \\ slash /")]
    [InlineData("\0\u0001\b\t\n\f\r\u001f")]
    [InlineData("blåbærsyltetøy 日本語 🎉 \u2028")]
    [InlineData("\"")]
    [InlineData("<p class=\"a\">Hei &amp; hå</p>")]
    public void Strings_survive_a_round_trip(string value) =>
        Assert.Equal(value, JsonSerializer.Deserialize<string>(Write(w => w.WriteString(value))));

    [Fact]
    public void Strings_larger_than_the_buffer_survive_a_round_trip()
    {
        var value = string.Concat(Enumerable.Repeat("<p>\"ø\"</p>\n", 20_000));
        Assert.Equal(value, JsonSerializer.Deserialize<string>(Write(w => w.WriteString(value))));
    }

    [Fact]
    public void Lone_surrogates_do_not_break_the_output() =>
        Assert.Equal("a\ufffdb", JsonSerializer.Deserialize<string>(Write(w => w.WriteString("a\ud800b"))));

    [Fact]
    public void Output_cannot_close_the_script_element_around_it() =>
        Assert.DoesNotContain('<', Write(w => w.WriteString("</script><!--")));

    [Fact]
    public void Numbers_ignore_the_current_culture_and_reject_what_json_cannot_hold()
    {
        Thread.CurrentThread.CurrentCulture = new("nb-NO");
        Assert.Equal("[-1.5,19.95,null,null]", Write(w =>
        {
            w.WriteStartArray();
            w.WriteNumber(-1.5);
            w.WriteNumber(19.95m);
            w.WriteNumber(double.NaN);
            w.WriteNumber(double.PositiveInfinity);
            w.WriteEndArray();
        }));
    }

    [Fact]
    public void Rewinding_discards_what_was_written_since()
    {
        var json = Write(w =>
        {
            w.WriteStartArray();
            w.WriteNumber(1);
            var mark = w.Mark();
            w.WriteStartObject();
            w.WriteName("half");
            w.Rewind(mark);
            w.WriteNumber(2);
            w.WriteEndArray();
        });

        Assert.Equal("[1,2]", json);
    }
}
