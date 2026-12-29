using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EPiServer.DataAbstraction;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Graph.Cms;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Resources;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Http;

/// <summary>Synonyms, pinned results, webhooks and a description of the types, and the addresses the Optimizely packages send content to. That content is thanked for and thrown away, since the site has it already.</summary>
internal sealed partial class ManagementApi(ResourceStore store, GraphIndex index, GraphEvents events, TypeReader types, ILanguageBranchRepository languages, ILogger<ManagementApi> logger)
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [GeneratedRegex("^/(api/)?content/v[23]/(types|data|sources|source|extract)(/|$)|^/journal/|^/account(/|$)|^/api/account(/|$)|^/(extract|clientlog)(/|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SyncPath { get; }

    [GeneratedRegex("^/((api/)?content/v3/)?(_stream|_doc)(/|$)|^/api/content/v[23]/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StreamPath { get; }

    [GeneratedRegex("^/api/pinned/collections(/(?<collection>[^/]+)(/items(/(?<item>[^/]+))?)?)?/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PinnedPath { get; }

    [GeneratedRegex("^/api/webhooks(/(?<id>[^/]+))?/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebhookPath { get; }

    [GeneratedRegex("^/api/content/v3/types/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TypesPath { get; }

    public static bool IsKnown(PathString path) => path.Value is { } value && (IsSynonyms(value) || WebhookPath.IsMatch(value) || PinnedPath.IsMatch(value) || SyncPath.IsMatch(value) || StreamPath.IsMatch(value));

    /// <summary>Whether a site cannot have a page of its own there. The others are ordinary words, and only ours when the caller has the keys.</summary>
    public static bool IsOnlyOurs(PathString path) => OwnPath.IsMatch(path.Value!);

    [GeneratedRegex("^/(api/)?content/v[23]/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OwnPath { get; }

    public Task Handle(HttpContext context, PathString path, byte[] body)
    {
        var value = path.Value!;
        if (IsSynonyms(value))
        {
            return SynonymLists(context, body);
        }
        if (PinnedPath.Match(value) is { Success: true } pinned)
        {
            return Pinned(context, pinned.Groups["collection"], pinned.Groups["item"], value, body);
        }
        if (WebhookPath.Match(value) is { Success: true } webhook)
        {
            return Webhooks(context, webhook.Groups["id"], body);
        }
        if (HttpMethods.IsGet(context.Request.Method) && TypesPath.IsMatch(value))
        {
            return Types(context);
        }
        return Sync(context, value);
    }

    private static bool IsSynonyms(string path) => path.TrimEnd('/').Equals("/resources/synonyms", StringComparison.OrdinalIgnoreCase);

    private async Task SynonymLists(HttpContext context, byte[] body)
    {
        var query = context.Request.Query;
        var slot = query["synonym_slot"].ToString() is { Length: > 0 } name && (name.Equals("two", StringComparison.OrdinalIgnoreCase) || name == "2") ? 2 : 1;
        var language = query["language_routing"].ToString();
        switch (context.Request.Method.ToUpperInvariant())
        {
            case "GET":
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync(store.SynonymText(slot, language) ?? "").ConfigureAwait(false);
                return;
            case "PUT" or "POST":
                store.SetSynonyms(slot, language, Encoding.UTF8.GetString(body));
                break;
            case "DELETE":
                store.SetSynonyms(slot, language, null);
                break;
            default:
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
        }
        Changed();
        await context.Response.WriteAsJsonAsync(new { status = "ok" }).ConfigureAwait(false);
    }

    private async Task Types(HttpContext context)
    {
        // Other sources belong to other systems, and those are not here.
        if (context.Request.Query["id"].ToString() is not ("" or "default"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        // The Optimizely packages ask for this while the site starts, when the content types are ready but the content is not.
        IReadOnlyList<TypeModel> models = [.. SystemTypes.All, .. types.Read().Models];
        var output = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(output))
        {
            TypeDescriptions.Write(writer, models, languages.ListEnabled().Select(language => language.Culture.Name));
        }
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.Body.WriteAsync(output.WrittenMemory, context.RequestAborted).ConfigureAwait(false);
    }

    private async Task Webhooks(HttpContext context, Group id, byte[] body)
    {
        var method = context.Request.Method.ToUpperInvariant();
        if (method == "GET")
        {
            await Send(context, id.Success ? store.Webhooks().FirstOrDefault(webhook => webhook.Id == id.Value) : store.Webhooks()).ConfigureAwait(false);
            return;
        }
        Webhook? given = null;
        if (method is "POST" or "PUT")
        {
            try
            {
                given = JsonSerializer.Deserialize<Webhook>(body, Web);
            }
            catch (JsonException)
            {
                // Handled together with a wrong address.
            }
            if (given is null || !Uri.TryCreate(given.Request.Url, UriKind.Absolute, out var address) || (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { message = "A webhook needs a request with the full url to call." }).ConfigureAwait(false);
                return;
            }
            given.Id = id.Success ? id.Value : Guid.NewGuid().ToString();
        }
        var found = store.Change((List<Webhook> webhooks) =>
        {
            var isKnown = webhooks.RemoveAll(webhook => webhook.Id == id.Value) > 0;
            if (given is not null && (isKnown || !id.Success))
            {
                webhooks.Add(given);
            }
            return isKnown || (given is not null && !id.Success);
        });
        if (found)
        {
            Changed();
        }
        context.Response.StatusCode = found ? StatusCodes.Status204NoContent : StatusCodes.Status404NotFound;
    }

    private async Task Pinned(HttpContext context, Group collectionId, Group itemId, string path, byte[] body)
    {
        var method = context.Request.Method.ToUpperInvariant();
        var isItems = path.Contains("/items", StringComparison.OrdinalIgnoreCase);
        if (method == "GET")
        {
            var found = collectionId.Success ? store.Collections().FirstOrDefault(collection => collection.Id == collectionId.Value) : null;
            var answer = (collectionId.Success, isItems, itemId.Success) switch
            {
                (false, _, _) => (object?)store.Collections().Select(Describe),
                (_, false, _) => found is null ? null : Describe(found),
                (_, _, false) => found?.Items,
                _ => found?.Items.FirstOrDefault(item => item.Id == itemId.Value),
            };
            await Send(context, answer).ConfigureAwait(false);
            return;
        }

        JsonElement given = default;
        if (method is "POST" or "PUT")
        {
            try
            {
                using var parsed = JsonDocument.Parse(body);
                given = parsed.RootElement.Clone();
            }
            catch (JsonException)
            {
                // Handled together with JSON of another kind.
            }
            if (given.ValueKind != JsonValueKind.Object)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
        }
        var result = store.Change<object?>((List<PinnedCollection> collections) =>
        {
            var collection = collectionId.Success ? collections.Find(candidate => candidate.Id == collectionId.Value) : null;
            if (collectionId.Success && collection is null)
            {
                return null;
            }
            switch (method)
            {
                case "POST" or "PUT" when !isItems:
                    if (collection is null)
                    {
                        collection = new PinnedCollection();
                        collections.Add(collection);
                    }
                    collection.Title = Text(given, "title") ?? collection.Title;
                    collection.IsActive = Flag(given, "isActive") ?? collection.IsActive;
                    return Describe(collection);
                case "POST" or "PUT":
                    var item = itemId.Success ? collection!.Items.Find(candidate => candidate.Id == itemId.Value) : new PinnedItem();
                    if (item is null)
                    {
                        return null;
                    }
                    if (!itemId.Success)
                    {
                        collection!.Items.Add(item);
                    }
                    item.Phrases = Phrases(given) ?? item.Phrases;
                    item.TargetKey = Text(given, "targetKey") ?? item.TargetKey;
                    item.Language = Text(given, "language") ?? item.Language;
                    item.Priority = given.TryGetProperty("priority", out var priority) && priority.TryGetInt32(out var number) ? number : item.Priority;
                    item.IsActive = Flag(given, "isActive") ?? item.IsActive;
                    return item;
                case "DELETE" when collection is null:
                    collections.Clear();
                    return new { status = "ok" };
                case "DELETE" when !isItems:
                    collections.Remove(collection);
                    return new { status = "ok" };
                case "DELETE" when itemId.Success:
                    return collection.Items.RemoveAll(candidate => candidate.Id == itemId.Value) > 0 ? new { status = "ok" } : null;
                case "DELETE":
                    collection.Items.Clear();
                    return new { status = "ok" };
                default:
                    return null;
            }
        });
        if (result is not null)
        {
            Changed();
        }
        await Send(context, result).ConfigureAwait(false);
    }

    private static object Describe(PinnedCollection collection) => new { id = collection.Id, title = collection.Title, isActive = collection.IsActive };

    private static Task Send(HttpContext context, object? answer)
    {
        if (answer is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }
        return context.Response.WriteAsJsonAsync(answer, answer.GetType(), Web);
    }

    private static string? Text(JsonElement given, string name) => given.ValueKind == JsonValueKind.Object && given.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool? Flag(JsonElement given, string name) => given.ValueKind == JsonValueKind.Object && given.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;

    /// <summary>A list, or one text with a phrase on each line.</summary>
    private static List<string>? Phrases(JsonElement given) => given.ValueKind == JsonValueKind.Object && given.TryGetProperty("phrases", out var value)
        ? value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Where(phrase => phrase.ValueKind == JsonValueKind.String).Select(phrase => phrase.GetString()!)]
            : value.ValueKind == JsonValueKind.String ? [.. value.GetString()!.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)] : null
        : null;

    /// <summary>What a client that sends content needs to hear: it arrived, and all of it is in place.</summary>
    private Task Sync(HttpContext context, string path)
    {
        if (!HttpMethods.IsGet(context.Request.Method) && context.Request.Query["id"].ToString() is { Length: > 0 } source && source != "default")
        {
            LogNotKept(source);
        }
        if (path.Contains("/status", StringComparison.OrdinalIgnoreCase))
        {
            return context.Response.WriteAsJsonAsync(new { totalJournalIds = 1, succeededJournalIds = 1, queuedJournalIds = 0, failedJournalIds = 0, status = "Success" });
        }
        if (path.StartsWith("/journal", StringComparison.OrdinalIgnoreCase))
        {
            return context.Response.WriteAsJsonAsync(new { status = "COMPLETED", items = Array.Empty<object>() });
        }
        if (path.Contains("extract", StringComparison.OrdinalIgnoreCase))
        {
            return context.Response.WriteAsJsonAsync(new { content = "", contentType = "text/plain" });
        }
        if (HttpMethods.IsGet(context.Request.Method) && path.Contains("source", StringComparison.OrdinalIgnoreCase))
        {
            return context.Response.WriteAsJsonAsync(Array.Empty<object>());
        }
        return context.Response.WriteAsJsonAsync(new { journalId = Guid.NewGuid().ToString(), status = "ok" });
    }

    private void Changed()
    {
        index.ResourcesChanged();
        events.TellOthers(new GraphChanged { Resources = true });
    }

    [LoggerMessage(LogLevel.Warning, "Content from the source {Source} was not kept. This Graph only has the content of the CMS.")]
    private partial void LogNotKept(string source);
}
