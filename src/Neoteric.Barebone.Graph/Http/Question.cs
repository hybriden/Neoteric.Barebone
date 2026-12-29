using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Neoteric.Barebone.Graph.Language;

namespace Neoteric.Barebone.Graph.Http;

/// <summary>A query as it comes in.</summary>
internal sealed record Question(string Query, string? OperationName, JsonElement Variables)
{
    /// <summary>Whether the same question has another answer a moment later, although the content is the same.</summary>
    public bool DependsOnTime { get; } = Query.Contains("cursor", StringComparison.Ordinal) || Query.Contains("decay", StringComparison.Ordinal) || (Variables.ValueKind == JsonValueKind.Object && Variables.GetRawText().Contains("decay", StringComparison.Ordinal));

    public static Question Read(HttpRequest request, ReadOnlyMemory<byte> body)
    {
        try
        {
            if (HttpMethods.IsGet(request.Method))
            {
                var query = request.Query["query"].ToString();
                return Create(query, request.Query["operationName"], request.Query["variables"].ToString() is { Length: > 0 } text ? JsonElement.Parse(text) : default);
            }
            var root = JsonElement.Parse(body.Span);
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new GraphQueryException("The body has to be a JSON object with a \"query\".", GraphError.BadInput);
            }
            return Create(Text(root, "query"), Text(root, "operationName"), root.TryGetProperty("variables", out var variables) ? variables : default);
        }
        catch (JsonException problem)
        {
            throw new GraphQueryException($"The request is not valid JSON: {problem.Message}", GraphError.BadInput);
        }
    }

    public override string ToString() => $"{OperationName}\n{(Variables.ValueKind is JsonValueKind.Undefined ? "" : Variables.GetRawText())}\n{Query}";

    private static Question Create(string? query, string? operationName, JsonElement variables)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new GraphQueryException("Must provide query string.", GraphError.BadInput);
        }
        if (variables.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.Object))
        {
            throw new GraphQueryException("Variables must be provided as an Object where each property is a variable value.", GraphError.BadInput);
        }
        return new Question(query, operationName, variables);
    }

    private static string? Text(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
