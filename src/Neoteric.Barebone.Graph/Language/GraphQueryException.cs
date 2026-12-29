namespace Neoteric.Barebone.Graph.Language;

/// <summary>Something is wrong with the query. The message goes back to whoever asked.</summary>
internal sealed class GraphQueryException(IReadOnlyList<GraphError> errors) : Exception(errors[0].Message)
{
    public GraphQueryException(string message, string code, params Location[] locations) : this([new GraphError(message, code, locations)]) { }

    public IReadOnlyList<GraphError> Errors { get; } = errors;
}

internal sealed record GraphError(string Message, string Code, IReadOnlyList<Location> Locations, IReadOnlyList<object>? Path = null)
{
    public const string Syntax = "GRAPHQL_PARSE_FAILED";
    public const string Validation = "GRAPHQL_VALIDATION_FAILED";
    public const string BadInput = "BAD_USER_INPUT";
    public const string Unauthenticated = "UNAUTHENTICATED";
}
