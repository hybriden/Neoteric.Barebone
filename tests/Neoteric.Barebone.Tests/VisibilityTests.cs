using System.Security.Principal;
using EPiServer;
using EPiServer.Core;
using EPiServer.Framework.Web;
using EPiServer.Security;
using EPiServer.Web;
using Neoteric.Barebone.Conversion;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public class VisibilityTests
{
    private readonly IContentLoader _loader = Substitute.For<IContentLoader>();
    private readonly IPublishedStateAssessor _published = Substitute.For<IPublishedStateAssessor>();
    private readonly IContentAccessEvaluator _access = Substitute.For<IContentAccessEvaluator>();
    private readonly SharedBlock _content = new() { ContentLink = new ContentReference(5), ParentLink = new ContentReference(4) };
    private bool _hasTemplate = true;

    public VisibilityTests()
    {
        _published.IsPublished(default!, default).ReturnsForAnyArgs(true);
        _access.HasAccess(default!, default!, default).ReturnsForAnyArgs(true);
    }

    private bool IsVisible(IContent? content = null)
    {
        var templates = Substitute.For<ITemplateResolver>();
        if (_hasTemplate)
            templates.ResolveAll(default!, default!, default, default!).ReturnsForAnyArgs([new EPiServer.DataAbstraction.TemplateModel()]);

        return new ContentVisibility(_loader, _published, _access, Substitute.For<IPrincipalAccessor>(), templates)
            .IsVisible(content ?? _content);
    }

    [Fact]
    public void Published_readable_content_with_a_template_is_visible() => Assert.True(IsVisible());

    [Fact]
    public void Unpublished_content_is_hidden()
    {
        _published.IsPublished(default!, default).ReturnsForAnyArgs(false);
        Assert.False(IsVisible());
    }

    [Fact]
    public void Content_the_visitor_may_not_read_is_hidden()
    {
        _access.HasAccess(default!, default!, default).ReturnsForAnyArgs(false);
        Assert.False(IsVisible());
    }

    [Fact]
    public void Deleted_content_is_hidden()
    {
        _content.IsDeleted = true;
        Assert.False(IsVisible());
    }

    [Fact]
    public void Content_without_a_template_is_hidden_unless_it_is_media()
    {
        _hasTemplate = false;
        Assert.False(IsVisible());

        var media = Substitute.For<IContentMedia>();
        media.ParentLink.Returns(new ContentReference(4));
        Assert.True(IsVisible(media));
    }
}
