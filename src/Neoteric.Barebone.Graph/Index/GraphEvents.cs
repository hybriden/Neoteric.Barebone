using EPiServer;
using EPiServer.Applications;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Events;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Neoteric.Barebone.Graph.Index;

/// <summary>Sent to the other servers of the site when something changed on this one.</summary>
[EventData("6b1c5f0e-6d0f-4a57-9a53-0c1f8f1a7c52", Broadcast = true)]
public sealed record GraphChanged : IEventData
{
    /// <summary>The server that sent it.</summary>
    public Guid Sender { get; init; }

    /// <summary>The items that changed.</summary>
    public string[] Items { get; init; } = [];

    /// <summary>Whether what is below them changed too.</summary>
    public bool WithDescendants { get; init; }

    /// <summary>Whether visitors can notice.</summary>
    public bool IsPublic { get; init; }

    /// <summary>Whether synonyms or pinned results changed.</summary>
    public bool Resources { get; init; }

    /// <summary>Whether content types, languages or sites changed.</summary>
    public bool Everything { get; init; }
}

/// <summary>Listens for changes, and passes them on to the index and to the other servers.</summary>
internal sealed partial class GraphEvents(
    IContentEvents content,
    IContentSecurityEvents security,
    IEventPublisher publisher,
    GraphIndex index,
    BareboneGraphOptions options,
    IHostApplicationLifetime lifetime,
    ILogger<GraphEvents> logger) : IHostedService,
    IEventSubscriber<GraphChanged>,
    IEventSubscriber<ContentTypeSavedEvent>,
    IEventSubscriber<ContentTypeBatchSavedEvent>,
    IEventSubscriber<ContentTypeDeletedEvent>,
    IEventSubscriber<LanguageBranchSavedEvent>,
    IEventSubscriber<LanguageBranchDeletedEvent>,
    IEventSubscriber<ApplicationCreatedEvent>,
    IEventSubscriber<ApplicationUpdatedEvent>,
    IEventSubscriber<ApplicationDeletedEvent>
{
    /// <summary>The caches of the CMS hear about a change at the same time as we do. This lets them go first.</summary>
    private static readonly TimeSpan Head = TimeSpan.FromSeconds(1);

    private static readonly Guid ThisServer = Guid.NewGuid();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        content.PublishedContent += Published;
        content.CreatedContent += Drafted;
        content.SavedContent += Drafted;
        content.CheckedInContent += Drafted;
        content.CheckedOutContent += Drafted;
        content.RequestedApproval += Drafted;
        content.RejectedContent += Drafted;
        content.ScheduledContent += Drafted;
        content.CreatedContentLanguage += Drafted;
        content.DeletedContentVersion += Drafted;
        content.DeletedContentLanguage += Published;
        content.ConvertedContentLanguage += Published;
        content.MovedContent += Moved;
        content.DeletedContent += Deleted;
        security.ContentSecuritySaved += Secured;
        lifetime.ApplicationStarted.Register(WarmUp);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        content.PublishedContent -= Published;
        content.CreatedContent -= Drafted;
        content.SavedContent -= Drafted;
        content.CheckedInContent -= Drafted;
        content.CheckedOutContent -= Drafted;
        content.RequestedApproval -= Drafted;
        content.RejectedContent -= Drafted;
        content.ScheduledContent -= Drafted;
        content.CreatedContentLanguage -= Drafted;
        content.DeletedContentVersion -= Drafted;
        content.DeletedContentLanguage -= Published;
        content.ConvertedContentLanguage -= Published;
        content.MovedContent -= Moved;
        content.DeletedContent -= Deleted;
        security.ContentSecuritySaved -= Secured;
        return Task.CompletedTask;
    }

    public async Task HandleAsync(GraphChanged eventData, EventContext context, CancellationToken cancellationToken = default)
    {
        if (eventData.Sender == ThisServer)
        {
            return;
        }
        await Task.Delay(Head, cancellationToken).ConfigureAwait(false);
        if (eventData.Everything)
        {
            index.Rebuild();
        }
        if (eventData.Resources)
        {
            index.ResourcesChanged();
        }
        foreach (var item in eventData.Items)
        {
            if (ContentReference.TryParse(item, out var link))
            {
                index.Add(new Change(link, eventData.WithDescendants, eventData.IsPublic, IsOurs: false));
            }
        }
    }

    public Task HandleAsync(ContentTypeSavedEvent eventData, EventContext context, CancellationToken cancellationToken = default) => Everything();

    public Task HandleAsync(ContentTypeBatchSavedEvent eventData, EventContext context, CancellationToken cancellationToken = default) => Everything();

    public Task HandleAsync(ContentTypeDeletedEvent eventData, EventContext context, CancellationToken cancellationToken = default) => Everything();

    public Task HandleAsync(LanguageBranchSavedEvent eventData, EventContext context, CancellationToken cancellationToken = default) => Everything();

    public Task HandleAsync(LanguageBranchDeletedEvent eventData, EventContext context, CancellationToken cancellationToken = default) => Everything();

    public Task HandleAsync(ApplicationCreatedEvent eventData, EventContext context, CancellationToken cancellationToken = default) => Everything();

    public Task HandleAsync(ApplicationUpdatedEvent eventData, EventContext context, CancellationToken cancellationToken = default) => Everything();

    public Task HandleAsync(ApplicationDeletedEvent eventData, EventContext context, CancellationToken cancellationToken = default) => Everything();

    /// <summary>Does not wait for the other servers, and does not fail because of them.</summary>
    public void TellOthers(GraphChanged change) => _ = Task.Run(async () =>
    {
        try
        {
            await publisher.PublishAsync(change with { Sender = ThisServer }).ConfigureAwait(false);
        }
        catch (Exception problem)
        {
            LogNotSent(problem);
        }
    });

    private Task Everything()
    {
        index.Rebuild();
        TellOthers(new GraphChanged { Everything = true });
        return Task.CompletedTask;
    }

    private void Published(object? sender, ContentEventArgs change) => Changed([change.ContentLink], false, true);

    private void Drafted(object? sender, ContentEventArgs change) => Changed([change.ContentLink], false, false);

    private void Moved(object? sender, ContentEventArgs change) => Changed([change.ContentLink], true, true);

    private void Deleted(object? sender, DeleteContentEventArgs change) => Changed([change.ContentLink, .. change.DeletedDescendents ?? []], false, true);

    private void Secured(object? sender, ContentSecurityEventArg change) => Changed([change.ContentLink], true, true);

    private void Changed(IReadOnlyList<ContentReference> links, bool withDescendants, bool isPublic)
    {
        links = [.. links.Where(link => !ContentReference.IsNullOrEmpty(link)).Select(link => link.ToReferenceWithoutVersion()).Distinct()];
        foreach (var link in links)
        {
            index.Add(new Change(link, withDescendants, isPublic));
        }
        if (index.HasWebhooks && !options.UsesService)
        {
            _ = Detached.Run(ReadChanges);
        }
        TellOthers(new GraphChanged { Items = [.. links.Select(link => link.ToString())], WithDescendants = withDescendants, IsPublic = isPublic });
    }

    /// <summary>Otherwise the next query does it, but those who wait for a webhook may not ask before they hear something.</summary>
    private async Task ReadChanges()
    {
        try
        {
            await index.Current(lifetime.ApplicationStopping).ConfigureAwait(false);
        }
        catch (Exception problem)
        {
            LogNotReady(problem);
        }
    }

    /// <summary>Reads the site before the first visitor comes. Not when the site uses the Graph service: then this one may never be asked.</summary>
    private void WarmUp()
    {
        if (options.UsesService)
        {
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await index.ReadVersions(lifetime.ApplicationStopping).ConfigureAwait(false);
            }
            // It cannot be finished once the site has begun to stop.
            catch (Exception problem) when (!lifetime.ApplicationStopping.IsCancellationRequested)
            {
                LogNotReady(problem);
            }
        });
    }

    [LoggerMessage(LogLevel.Error, "Graph could not read the content of the site. It tries again when somebody asks.")]
    private partial void LogNotReady(Exception problem);

    [LoggerMessage(LogLevel.Warning, "The other servers of the site could not be told about a change, so their Graph can be behind.")]
    private partial void LogNotSent(Exception problem);
}
