using EPiServer;
using EPiServer.Applications;
using EPiServer.Core;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public class FrontEndPreviewTests
{
    private static readonly ContentReference Article = new(1), Start = new(2), Missing = new(3);

    private readonly IApplicationPreviewResolver _cms = Substitute.For<IApplicationPreviewResolver>();
    private readonly IContentLoader _content = Substitute.For<IContentLoader>();

    private static ApplicationPreview Preview(string application, ApplicationPreviewRelevance relevance = ApplicationPreviewRelevance.None) =>
        new() { ApplicationName = application, Url = "/" + application, Relevance = relevance };

    /// <summary>What the editor shows, which is the first with any relevance.</summary>
    private async Task<string> Shown(ContentReference link, params ApplicationPreview[] previews)
    {
        _cms.GetPreviewsAsync(null!, null!, default).ReturnsForAnyArgs(previews);
        _content.TryGet<IContent>(Article, out Arg.Any<IContent>()).Returns(call => (call[1] = new ArticlePage()) is not null);
        _content.TryGet<IContent>(Start, out Arg.Any<IContent>()).Returns(call => (call[1] = new PlainPage()) is not null);

        var services = new ServiceCollection().AddSingleton(_content).AddSingleton(_cms);
        services.AddFrontEndPreview("frontend", type => type == typeof(ArticlePage));
        var resolver = services.BuildServiceProvider().GetRequiredService<IApplicationPreviewResolver>();
        return (await resolver.GetPreviewsAsync(link, ApplicationPreviewContext.Empty)).First(preview => preview.Relevance != ApplicationPreviewRelevance.None).Url;
    }

    [Fact]
    public async Task Content_that_has_moved_is_shown_in_the_front_end()
    {
        var site = Preview("site", ApplicationPreviewRelevance.MatchesApplication);

        Assert.Equal("/FrontEnd", await Shown(Article, site, Preview("other"), Preview("FrontEnd")));
        Assert.Equal("/site", await Shown(Start, site, Preview("FrontEnd")));
        Assert.Equal("/site", await Shown(Missing, site, Preview("FrontEnd")));
    }

    [Fact]
    public async Task The_site_shows_it_when_the_front_end_cannot() =>
        Assert.Equal("/site", await Shown(Article, Preview("site", ApplicationPreviewRelevance.MatchesApplication), Preview("other")));

    [Fact]
    public async Task The_site_shows_it_when_the_preview_of_the_front_end_is_off() =>
        Assert.Equal("/site", await Shown(Article, Preview("site", ApplicationPreviewRelevance.MatchesApplication), Preview("frontend") with { Url = "" }));

    [Fact]
    public void Says_so_when_there_is_no_CMS_yet() =>
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddFrontEndPreview("frontend", _ => true));
}
