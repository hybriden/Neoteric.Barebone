using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Graph.Documents;

namespace Neoteric.Barebone.Graph.Resources;

/// <param name="Document">What changed. When it is gone, what it was.</param>
/// <param name="IsGone">Whether it is no longer in Graph.</param>
internal sealed record DocumentChange(Document Document, bool IsGone);

/// <summary>Tells the webhooks what has changed, in the background.</summary>
internal sealed partial class WebhookSender(IHttpClientFactory clients, BareboneGraphOptions options, ILogger<WebhookSender> logger) : BackgroundService
{
    public const string Client = "Neoteric.Barebone.Webhooks";

    /// <summary>With more changes than this at once, only the message about all of them is sent.</summary>
    private const int MostSingleMessages = 20;
    private const int Attempts = 3;

    /// <summary>Whoever is told asks for the content at once, and may ask another server. That one needs a moment to hear of the change.</summary>
    private static readonly TimeSpan Head = TimeSpan.FromSeconds(1.5);

    private readonly Channel<(IReadOnlyList<Webhook> Webhooks, IReadOnlyList<DocumentChange> Changes)> _waiting = Channel.CreateUnbounded<(IReadOnlyList<Webhook>, IReadOnlyList<DocumentChange>)>();

    public void Tell(IReadOnlyList<Webhook> webhooks, IReadOnlyList<DocumentChange> changes)
    {
        if (webhooks.Count > 0 && !options.UsesService && changes.Count > 0)
        {
            _waiting.Writer.TryWrite((webhooks, changes));
        }
    }

    /// <summary>The messages one webhook gets about these changes.</summary>
    internal static IEnumerable<object> Messages(Webhook webhook, IReadOnlyList<DocumentChange> changes, string tenant)
    {
        var wanted = changes.Where(change => webhook.Accepts(change.Document)).DistinctBy(change => change.Document.Id).ToList();
        if (wanted.Count == 0)
        {
            yield break;
        }
        if (wanted.Count <= MostSingleMessages)
        {
            foreach (var (document, isGone) in wanted)
            {
                if (webhook.WantsTopic("doc", isGone ? "deleted" : "updated"))
                {
                    yield return Message("doc", isGone ? "deleted" : "updated", new { docId = document.Id });
                }
            }
        }
        if (webhook.WantsTopic("bulk", "completed"))
        {
            yield return Message("bulk", "completed", new { journalId = Guid.NewGuid().ToString(), items = wanted.ToDictionary(change => change.Document.Id, change => change.IsGone ? "deleted" : "indexed") });
        }

        object Message(string subject, string action, object data) => new { id = Guid.NewGuid().ToString(), timestamp = DateTime.UtcNow, tenantId = tenant, type = new { subject, action }, data };
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var sending = new ConcurrentDictionary<string, Task>();
        try
        {
            while (await _waiting.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
            {
                await Task.Delay(Head, stoppingToken).ConfigureAwait(false);
                IReadOnlyList<Webhook> webhooks = [];
                var changes = new Dictionary<string, DocumentChange>();
                while (_waiting.Reader.TryRead(out var next))
                {
                    webhooks = next.Webhooks;
                    foreach (var change in next.Changes)
                    {
                        // The last word counts, as when something is published right after it was saved.
                        changes[change.Document.Id] = change;
                    }
                }
                foreach (var webhook in webhooks)
                {
                    // Each receiver gets its messages in order, and a slow one does not hold up the others.
                    List<object> messages;
                    try
                    {
                        messages = [.. Messages(webhook, [.. changes.Values], options.AppKey ?? "")];
                    }
                    catch (Exception problem)
                    {
                        // One that is set up in a way nobody thought of must not take the others with it.
                        LogNotDelivered(problem, webhook.Request.Url);
                        continue;
                    }
                    var before = sending.GetValueOrDefault(webhook.Id, Task.CompletedTask);
                    sending[webhook.Id] = Task.Run(async () =>
                    {
                        await before.ConfigureAwait(false);
                        foreach (var message in messages)
                        {
                            await Send(webhook, message, stoppingToken).ConfigureAwait(false);
                        }
                    }, CancellationToken.None);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The site is closing.
        }
    }

    private async Task Send(Webhook webhook, object message, CancellationToken cancelled)
    {
        for (var attempt = 1; !cancelled.IsCancellationRequested; attempt++)
        {
            try
            {
                using var client = clients.CreateClient(Client);
                using var request = new HttpRequestMessage(new HttpMethod(webhook.Request.Method.ToUpperInvariant()), webhook.Request.Url) { Content = JsonContent.Create(message) };
                foreach (var (name, value) in webhook.Request.Headers)
                {
                    if (!request.Headers.TryAddWithoutValidation(name, value))
                    {
                        request.Content.Headers.Remove(name);
                        request.Content.Headers.TryAddWithoutValidation(name, value);
                    }
                }
                using var response = await client.SendAsync(request, cancelled).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return;
            }
            catch (Exception problem) when (!cancelled.IsCancellationRequested)
            {
                if (attempt == Attempts)
                {
                    LogNotDelivered(problem, webhook.Request.Url);
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }
        }
    }

    [LoggerMessage(LogLevel.Warning, "The webhook at {Address} did not take the message about changed content.")]
    private partial void LogNotDelivered(Exception problem, string address);
}
