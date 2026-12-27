using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public class TagHelperTests
{
    private readonly IReactServerRenderer _renderer = Substitute.For<IReactServerRenderer>();

    private async Task<string> RenderAsync(CancellationToken aborted = default)
    {
        var view = await new Site().ViewAsync(new HeroBlock { Title = "</script>ø" + new string('x', 10_000) });
        var helper = new ReactViewTagHelper(
            new BareboneOptions { ServerRenderTimeout = TimeSpan.FromMilliseconds(50) }, NullLogger<ReactViewTagHelper>.Instance, _renderer)
        {
            View = view,
            Tag = "main",
            ViewContext = new ViewContext { HttpContext = new DefaultHttpContext { RequestAborted = aborted } }
        };
        var output = new TagHelperOutput("react-view", [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));

        await helper.ProcessAsync(new TagHelperContext([], new Dictionary<object, object>(), "id"), output);

        using var writer = new StringWriter();
        output.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    [Fact]
    public async Task Renders_the_mount_point_followed_by_the_props()
    {
        _renderer.RenderAsync(default!, default).ReturnsForAnyArgs("<h1>Hi</h1>");

        var html = await RenderAsync();

        Assert.StartsWith("""<main data-react-component="HeroBlock" data-react-server=""><h1>Hi</h1></main><script type="application/json">{"title":"\u003c/script>øxxx""", html, StringComparison.Ordinal);
        Assert.EndsWith("}</script>", html, StringComparison.Ordinal);
        Assert.Equal(html.LastIndexOf("</script>", StringComparison.Ordinal), html.IndexOf("</script>", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Leaves_the_component_to_the_browser_when_the_renderer_fails()
    {
        _renderer.RenderAsync(default!, default).ReturnsForAnyArgs<Task<string?>>(_ => throw new InvalidOperationException("Boom"));
        Assert.StartsWith("""<main data-react-component="HeroBlock"></main>""", await RenderAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Does_not_wait_for_a_renderer_that_ignores_the_timeout()
    {
        _renderer.RenderAsync(default!, default).ReturnsForAnyArgs(new TaskCompletionSource<string?>().Task);
        Assert.StartsWith("""<main data-react-component="HeroBlock"></main>""", await RenderAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stops_when_the_request_is_aborted()
    {
        _renderer.RenderAsync(default!, default).ReturnsForAnyArgs(new TaskCompletionSource<string?>().Task);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RenderAsync(new CancellationToken(true)));
    }
}
