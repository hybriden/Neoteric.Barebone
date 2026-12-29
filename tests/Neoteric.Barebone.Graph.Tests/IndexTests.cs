using EPiServer.Core;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Resources;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Tests;

/// <summary>Whatever changes in the CMS, the next answer has to know about it.</summary>
public sealed class IndexTests : IDisposable
{
    private readonly FakeCms _cms = new();

    public void Dispose() => _cms.Dispose();

    [Fact]
    public async Task A_block_shows_on_the_page() => Assert.Contains("block text", await _cms.Ask(), StringComparison.Ordinal);

    /// <summary>A block that the indexer may not read is not in Graph by itself, but it is on the page.</summary>
    [Fact]
    public async Task A_block_that_is_only_shown_inside_others_can_be_closed_and_deleted()
    {
        _cms.Block.Roles = ["Everyone"];
        Assert.Contains("block text", await _cms.Ask(), StringComparison.Ordinal);

        _cms.Block.Roles = ["Members"];
        _cms.Changed(_cms.Block);
        Assert.DoesNotContain("block text", await _cms.Ask(), StringComparison.Ordinal);

        _cms.Block.Roles = ["Everyone"];
        _cms.Changed(_cms.Block);
        Assert.Contains("block text", await _cms.Ask(), StringComparison.Ordinal);

        _cms.Delete(_cms.Block);
        _cms.Changed(_cms.Block);
        Assert.DoesNotContain("block text", await _cms.Ask(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_draft_shows_the_new_version_of_a_block()
    {
        _cms.Page.Status = VersionStatus.CheckedOut;
        Assert.Contains("block text", await _cms.Ask(Reader.Trusted), StringComparison.Ordinal);
        _cms.Block.Property["Title"].Value = "new text";
        _cms.Changed(_cms.Block);
        Assert.Contains("new text", await _cms.Ask(Reader.Trusted), StringComparison.Ordinal);
    }

    /// <summary>Both changes come between two queries. The draft alone would not be a reason to read the page again.</summary>
    [Fact]
    public async Task A_saved_draft_does_not_hide_that_the_folder_above_was_closed()
    {
        await _cms.Ask();
        _cms.Block.Roles = ["Members"];
        _cms.Index.Add(new Change(_cms.Block.ContentLink, WithDescendants: false, IsPublic: false));
        _cms.Index.Add(new Change(ContentReference.RootPage, WithDescendants: true, IsPublic: true));
        Assert.DoesNotContain("block text", await _cms.Ask(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_content_type_that_is_added_while_the_site_is_read_is_not_forgotten()
    {
        _cms.MayRead.Reset();
        var first = _cms.Index.Current(CancellationToken.None).AsTask();
        _cms.IsReading.Wait();
        _cms.AddType("NewPage");
        _cms.Index.Rebuild();
        _cms.MayRead.Set();
        await first;
        for (var i = 0; i < 100 && !await HasType(); i++)
        {
            await Task.Delay(50);
        }
        Assert.True(await HasType());

        async Task<bool> HasType() => (await _cms.Index.Current(CancellationToken.None)).Schema.Types.ContainsKey("NewPage");
    }

    [Fact]
    public async Task The_first_webhook_hears_of_the_next_change()
    {
        await _cms.Ask();
        Assert.False(_cms.Index.HasWebhooks);
        _cms.Resources.Change((List<Webhook> webhooks) =>
        {
            webhooks.Add(new Webhook());
            return true;
        });
        _cms.Index.ResourcesChanged();
        Assert.True(_cms.Index.HasWebhooks);
        await _cms.Ask();
        Assert.True(_cms.Index.HasWebhooks);
    }
}
