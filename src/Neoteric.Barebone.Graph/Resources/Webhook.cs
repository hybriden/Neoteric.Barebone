using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Neoteric.Barebone.Graph.Documents;

namespace Neoteric.Barebone.Graph.Resources;

/// <summary>Somebody who wants to hear when content changes, such as a front end that keeps finished pages. Comes from outside as JSON, where anything can be null.</summary>
internal sealed class Webhook
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    public bool Disabled { get; set; }

    public WebhookRequest Request { get; set => field = value ?? new(); } = new();

    public List<string> Topics { get; set => field = [.. (value ?? ["*.*"]).Where(topic => topic is not null)]; } = ["*.*"];

    /// <summary>One of these has to fit, as in <c>[{ "status": { "eq": "Published" } }]</c>. Everything does when there are none.</summary>
    public JsonElement? Filters { get; set; }

    [JsonIgnore]
    public bool HasFilters => Filters is { ValueKind: JsonValueKind.Array } filters && filters.GetArrayLength() > 0;

    public bool WantsTopic(string subject, string action) => Topics.Count == 0 || Topics.Exists(topic =>
        topic.Split('.') is [var wantedSubject, var wantedAction] && (wantedSubject == "*" || wantedSubject.Equals(subject, StringComparison.OrdinalIgnoreCase)) && (wantedAction == "*" || wantedAction.Equals(action, StringComparison.OrdinalIgnoreCase)));

    public bool Accepts(Document document) =>
        !HasFilters || Filters!.Value.EnumerateArray().Any(filter => filter.ValueKind == JsonValueKind.Object && filter.EnumerateObject().All(condition => Fits(document, condition)));

    private static bool Fits(Document document, JsonProperty condition)
    {
        var value = condition.Name.ToLowerInvariant() switch
        {
            "status" => (document.Root["_metadata"] as Node)?["status"],
            "id" => document.Id,
            _ => document.Root[condition.Name] ?? (document.Root["_metadata"] as Node)?[condition.Name],
        };
        var text = Convert.ToString(value, CultureInfo.InvariantCulture);
        return condition.Value.ValueKind == JsonValueKind.Object && condition.Value.EnumerateObject().All(comparison => comparison.Name.ToLowerInvariant() switch
        {
            "eq" => Is(comparison.Value, text),
            "in" => comparison.Value.ValueKind == JsonValueKind.Array && comparison.Value.EnumerateArray().Any(wanted => Is(wanted, text)),
            _ => false,
        });
    }

    private static bool Is(JsonElement wanted, string? text) => string.Equals(wanted.ToString(), text, StringComparison.OrdinalIgnoreCase);
}

internal sealed class WebhookRequest
{
    public string Url { get; set => field = value ?? ""; } = "";

    public string Method { get; set => field = string.IsNullOrWhiteSpace(value) ? "POST" : value; } = "POST";

    public Dictionary<string, string> Headers { get; set => field = value ?? []; } = [];
}
