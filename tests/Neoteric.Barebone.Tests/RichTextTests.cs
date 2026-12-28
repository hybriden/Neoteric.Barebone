using System.Net;
using System.Text.Json;
using EPiServer.Core;
using EPiServer.Core.Html.StringParsing;
using EPiServer.Personalization;
using EPiServer.Security;
using EPiServer.Web;
using NSubstitute;
#if CMS13
using System.Security.Principal;
#endif

namespace Neoteric.Barebone.Tests;

public class RichTextTests
{
    private static readonly Guid Visible = Guid.NewGuid();
    private static readonly Guid Hidden = Guid.NewGuid();

    private readonly Site _site = new();

    public RichTextTests() =>
        _site.Add(new SharedBlock { ContentLink = new ContentReference(20), ContentGuid = Visible });

    private async Task<string?> RenderAsync(params IStringFragment[] fragments)
    {
        var page = Site.Page<ArticlePage>(5, p => p.MainBody = Site.Html(fragments));
        return (await _site.RenderAsync(page)).GetProperty("mainBody").GetString();
    }

    [Fact]
    public async Task Links_are_resolved_with_query_and_fragment() =>
        Assert.Equal("""<p><a href="/resolved/?a=1&amp;b=2#top">x</a></p>""",
            await RenderAsync(Site.Text("<p><a href=\""), _site.Url(Visible, "?a=1&b=2#top"), Site.Text("\">x</a></p>")));

    [Theory]
    [InlineData("<p>Before <a href=\"", "\">secret</a> after</p>", "<p>Before  after</p>")]
    [InlineData("<p>One</p><p class=\"x\"> <a title=\"t\" href=\"", "\"><b>secret</b></a> </p><p>Two</p>", "<p>One</p><p>Two</p>")]
    [InlineData("<p>Text <a href=\"", "\">secret</a></p>", "<p>Text </p>")]
    [InlineData("<pre><a href=\"", "\">secret</a></pre>", "<pre></pre>")]
    [InlineData("<p><img alt=\"\" src=\"", "\" />Text</p>", "<p>Text</p>")]
    [InlineData("<article><a name=\"x\">kept</a><A HREF=\"", "\">secret</A></article>", "<article><a name=\"x\">kept</a></article>")]
    [InlineData("<p><a href=\"", "\">never closed</p><p>kept</p>", "<p><a href=\"\">never closed</p><p>kept</p>")]
    public async Task Elements_pointing_to_hidden_content_are_removed(string before, string after, string expected) =>
        Assert.Equal(expected, await RenderAsync(Site.Text(before), _site.Url(Hidden), Site.Text(after)));

    [Fact]
    public async Task A_hidden_link_takes_its_image_with_it_and_the_next_link_is_unaffected() =>
        Assert.Equal("""<a href="/resolved/">next</a>""", await RenderAsync(
            Site.Text("<a href=\""), _site.Url(Hidden), Site.Text("\"><img src=\""), _site.Url(Visible), Site.Text("\"></a><a href=\""),
            _site.Url(Visible), Site.Text("\">next</a>")));

    [Fact]
    public async Task Blocks_become_islands_whose_props_survive_the_attribute()
    {
        var block = new SharedBlock { ContentLink = new ContentReference(21), Title = "\"Quotes\" & <b>tags</b> 'ø'" };

        var html = await RenderAsync(Site.Text("<p>a</p>"), Fragment(block), Site.Text("<p>b</p>"));

        const string Start = "<p>a</p><component-island data-component=\"SharedBlock\" data-props=\"";
        const string End = "\"></component-island><p>b</p>";
        Assert.StartsWith(Start, html, StringComparison.Ordinal);
        Assert.EndsWith(End, html, StringComparison.Ordinal);

        var attribute = html![Start.Length..^End.Length];
        Assert.DoesNotContain('"', attribute);
        var props = JsonSerializer.Deserialize<JsonElement>(WebUtility.HtmlDecode(attribute));
        Assert.Equal(block.Title, props.GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_block_whose_model_fails_leaves_the_text_around_it()
    {
        var block = new SharedOfferBlock { ContentLink = new ContentReference(21), Heading = "throws" };

        Assert.Equal("<p>a</p><p>b</p>", await RenderAsync(Site.Text("<p>a</p>"), Fragment(block), Site.Text("<p>b</p>")));
        Assert.Contains("No offer", Assert.Single(_site.Log.Messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Blocks_the_visitor_may_not_read_are_left_out()
    {
        var block = new SharedBlock { ContentLink = new ContentReference(21), Title = "secret" };

        Assert.Equal("<p>a</p><p>b</p>",
            await RenderAsync(Site.Text("<p>a</p>"), Fragment(block, mayRead: false), Site.Text("<p>b</p>")));
    }

    [Fact]
    public async Task Links_and_blocks_in_personalized_parts_are_treated_like_any_other()
    {
        var block = new SharedBlock { ContentLink = new ContentReference(21), Title = "secret" };
        var part = Personalized(
            Site.Text("<p><a href=\""), _site.Url(Hidden), Site.Text("\">secret</a>for you</p>"), Fragment(block, mayRead: false),
            Personalized(Site.Text("<img src=\""), _site.Url(Visible), Site.Text("\">")));

        Assert.Equal("""<p>a</p><p>for you</p><img src="/resolved/"><p>b</p>""",
            await RenderAsync(Site.Text("<p>a</p>"), part, Site.Text("<p>b</p>")));
    }

    [Fact]
    public async Task Personalized_parts_for_others_are_left_out() =>
        Assert.Equal("<p>a</p>",
            await RenderAsync(Site.Text("<p>a</p>"), Personalized(isForVisitor: false, Site.Text("<p>not for you</p>"))));

    private PersonalizedContentFragment Personalized(params IStringFragment[] fragments) => Personalized(true, fragments);

#if CMS13
    private PersonalizedContentFragment Personalized(bool isForVisitor, params IStringFragment[] fragments)
    {
        var part = new PersonalizedContentFragment(
            Substitute.For<IPersonalizedContentFactory>(), Substitute.For<IPersonalizedFragmentMarkupGenerator>());
        foreach (var fragment in fragments)
            part.Fragments.Add(fragment);

        if (!isForVisitor)
        {
            _site.FragmentFilter.When(filter => filter.FilterAsync(Arg.Any<IList<IStringFragment>>(), Arg.Any<IPrincipal>()))
                .Do(call => call.Arg<IList<IStringFragment>>().Remove(part));
        }

        return part;
    }

    /// <summary>A block in a text, along with the CMS's own filter to decide who sees it.</summary>
    private ContentFragment Fragment(IContent content, bool mayRead = true)
    {
        var loader = Substitute.For<EPiServer.IContentLoader>();
        loader.TryGet(Arg.Any<ContentReference>(), Arg.Any<LoaderOptions>(), out Arg.Any<IContent>()!)
            .Returns(call => { call[2] = content; return true; });
        var published = Substitute.For<IPublishedStateAssessor>();
        published.IsPublished(default!, default).ReturnsForAnyArgs(true);
        var access = Substitute.For<IContentAccessEvaluator>();
        access.HasAccess(default!, default!, default).ReturnsForAnyArgs(mayRead);

        var type = typeof(IStringFragmentRenderingFilter).Assembly.GetType("EPiServer.Web.Internal.ContentFragmentAccessFilter", throwOnError: true)!;
        var actual = (IStringFragmentRenderingFilter)Activator.CreateInstance(type, loader, published, access, _site.Mode)!;
        _site.FragmentFilter.FilterAsync(default!, default!)
            .ReturnsForAnyArgs(call => actual.FilterAsync(call.Arg<IList<IStringFragment>>(), new GenericPrincipal(new GenericIdentity(""), null)));

        return new ContentFragment(loader, Substitute.For<IPersonalizedFragmentMarkupGenerator>(), [],
            _site.Mode, new Dictionary<string, object>())
        {
            ContentLink = content.ContentLink
        };
    }
}
#else
    private static PersonalizedContentFragment Personalized(bool isForVisitor, params IStringFragment[] fragments)
    {
        var roles = Substitute.For<IRoleSecurityDescriptor>();
        roles.HasAccess(default!, default).ReturnsForAnyArgs(isForVisitor);
        var markup = Substitute.For<ISecuredFragmentMarkupGenerator>();
        markup.RoleSecurityDescriptor.Returns(roles);

        var part = new PersonalizedContentFragment(Substitute.For<IPersonalizedContentFactory>(), markup);
        foreach (var fragment in fragments)
            part.Fragments.Add(fragment);
        return part;
    }

    private static ContentFragment Fragment(IContent content, bool mayRead = true)
    {
        var loader = Substitute.For<EPiServer.IContentLoader>();
        loader.TryGet(Arg.Any<ContentReference>(), Arg.Any<LoaderOptions>(), out Arg.Any<IContent>()!)
            .Returns(call => { call[2] = content; return true; });
        var published = Substitute.For<IPublishedStateAssessor>();
        published.IsPublished(default!, default).ReturnsForAnyArgs(true);
        var access = Substitute.For<IContentAccessEvaluator>();
        access.HasAccess(default!, default!, default).ReturnsForAnyArgs(mayRead);

        return new ContentFragment(loader, null, [], published,
            Substitute.For<IContextModeResolver>(), access, new Dictionary<string, object>())
        {
            ContentLink = content.ContentLink
        };
    }
}
#endif
