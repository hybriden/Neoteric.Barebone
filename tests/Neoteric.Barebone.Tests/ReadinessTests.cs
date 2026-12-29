using System.Globalization;
using EPiServer;
using EPiServer.Core;
using EPiServer.Security;
using Microsoft.Extensions.DependencyInjection;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.Conversion;
using Neoteric.Barebone.Readiness;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public class ReadinessTests
{
    private readonly Site _site = new();
    private readonly List<IContent> _content = [];
    private readonly HashSet<IContent> _restricted = [];
    private readonly HashSet<IContent> _drafts = [];

    private ReadinessReport Run()
    {
        var repository = Substitute.For<IContentRepository>();
        repository.GetDescendents(Arg.Any<ContentReference>()).Returns(_content.Select(content => content.ContentLink).Append(new(999)).Distinct());
        repository.GetLanguageBranches<IContent>(Arg.Any<ContentReference>()).Returns(call => call.Arg<ContentReference>().ID == 999
            ? throw new InvalidOperationException("It is broken")
            : _content.Where(content => content.ContentLink == call.Arg<ContentReference>()));
        var access = Substitute.For<IContentAccessEvaluator>();
        access.HasAccess(Arg.Any<IContent>(), Arg.Any<System.Security.Principal.IPrincipal>(), AccessLevel.Read).Returns(call => !_restricted.Contains(call.Arg<IContent>()));
        var published = Substitute.For<IPublishedStateAssessor>();
        published.IsPublished(Arg.Any<IContent>(), Arg.Any<PublishedStateCondition>()).Returns(call => !_drafts.Contains(call.Arg<IContent>()));

        var services = _site.Services;
        return new ReadinessCheck(repository, access, published, _site.AreaLoader, _site.Urls, services.GetRequiredService<BareboneOptions>(), services.GetRequiredService<AssemblyScan>(), services.GetRequiredService<PropsContracts>(), services.GetRequiredService<BuiltInConverters>()).Run();
    }

    private ArticlePage Page(int id, string name, Action<ArticlePage>? configure = null)
    {
        var page = Site.Page<ArticlePage>(id, page =>
        {
            page.Property.Add(new PropertyString(name) { Name = "PageName" });
            page.Property.Add(new PropertyBoolean(false) { Name = "PageDeleted" });
            configure?.Invoke(page);
        });
        _content.Add(page);
        return page;
    }

    private static void Store(ArticlePage content, string name, object value)
    {
        var property = Substitute.For<PropertyData>();
        property.Name = name;
        property.IsNull.Returns(false);
        property.Value.Returns(value);
        content.Property.Add(property);
    }

    [Fact]
    public void Says_where_content_is_for_an_audience()
    {
        var area = Site.AreaOf(
            new ContentAreaItem { ContentLink = new(50), AllowedRoles = ["vip"] },
            new ContentAreaItem { ContentLink = new(51), AllowedRoles = ["vip"] },
            new ContentAreaItem { ContentLink = new(52) });
        Page(10, "Offers", page => Store(page, "MainArea", area));

        Assert.Equal(["[Offers (ArticlePage, 10)](/url/10/): MainArea"], Run().Audiences.Places);
    }

    [Fact]
    public void Finds_audiences_in_text_that_the_CMS_did_not_understand()
    {
        Page(10, "Offers", page => Store(page, "MainBody", Site.Html(Site.Text("<div class=\"epi_pc\" data-groups=\"vip\">Hi</div>"))));
        Page(11, "Plain", page => Store(page, "MainBody", Site.Html(Site.Text("<p>Hi</p>"))));

        Assert.Equal(["[Offers (ArticlePage, 10)](/url/10/): MainBody"], Run().Audiences.Places);
    }

    [Fact]
    public void Says_which_language_it_is()
    {
        Page(10, "Same");
        Page(10, "Same", page =>
        {
            page.Property["PageLanguageBranch"].Value = "sv";
            page.Language = new CultureInfo("sv");
            Store(page, "MainBody", Site.Html(Site.Text("<div data-groups=\"vip\">Hej</div>")));
        });

        var report = Run();
        Assert.Equal(["[Same (ArticlePage, 10)](/url/10/), in sv: MainBody"], report.Audiences.Places);
        Assert.Equal(1, report.Checked);
    }

    [Fact]
    public void Lists_the_topmost_of_what_is_restricted_and_counts_them_all()
    {
        var parent = Page(10, "Members");
        var child = Page(11, "Below", page => page.ParentLink = new PageReference(10));
        var draft = Page(12, "Draft");
        _restricted.UnionWith([parent, child, draft]);
        _drafts.Add(draft);

        var restricted = Run().Restricted;
        Assert.Equal(["[Members (ArticlePage, 10)](/url/10/)"], restricted.Places);
        Assert.Equal(2, restricted.Total);
    }

    [Fact]
    public void Leaves_out_what_is_in_the_trash()
    {
        Page(10, "Gone", page =>
        {
            page.IsDeleted = true;
            Store(page, "MainBody", Site.Html(Site.Text("<div data-groups=\"vip\">Hi</div>")));
        });

        var report = Run();
        Assert.Empty(report.Audiences.Places);
        Assert.Equal(0, report.Checked);
    }

    [Fact]
    public void Goes_on_after_content_that_cannot_be_read()
    {
        Page(10, "Fine");

        var report = Run();
        Assert.Equal(["Content 999: It is broken"], report.Failed.Places);
        Assert.Equal(1, report.Checked);
    }

    [Fact]
    public void One_published_language_is_enough_to_be_restricted()
    {
        _drafts.Add(Page(10, "Members"));
        _restricted.UnionWith([_content[0], Page(10, "Members")]);

        Assert.Single(Run().Restricted.Places);
    }

    [Fact]
    public void Lists_the_props_that_only_code_makes()
    {
        var code = Run().Code.Places;
        Assert.Contains(code, place => place.StartsWith("`ArticlePage`: ", StringComparison.Ordinal) && place.Contains("`shout`", StringComparison.Ordinal));
        Assert.DoesNotContain(code, place => place.Contains("`sortOrder`", StringComparison.Ordinal));
    }

    [Fact]
    public void Names_cannot_break_the_report()
    {
        Page(10, "A [b] <i>", page => Store(page, "MainBody", Site.Html(Site.Text("<div data-groups=\"vip\">Hi</div>"))));

        Assert.Contains(@"- [A \[b\] \<i\> (ArticlePage, 10)](/url/10/): MainBody", Run().ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public void Does_not_list_everything_when_there_is_a_lot()
    {
        var report = new ReadinessReport { Checked = 60 };
        for (var i = 0; i < 60; i++)
            report.Forms.Add($"Form {i}");

        var markdown = report.ToMarkdown();
        Assert.Contains("| Forms | 60 |", markdown, StringComparison.Ordinal);
        Assert.Contains("- Form 49\n- and 10 more\n", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Says_so_when_there_is_nothing_to_do() =>
        Assert.Contains("nothing that needs work", new ReadinessReport { Checked = 3 }.ToMarkdown(), StringComparison.Ordinal);
}
