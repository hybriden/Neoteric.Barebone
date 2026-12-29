using System.Text.Json;
using Neoteric.Barebone.Graph.Execution;
using Neoteric.Barebone.Graph.Http;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph;

/// <summary>Asks Graph from code on the site itself, without going over the network.</summary>
public interface IBareboneGraph
{
    /// <summary>Runs a query as an anonymous visitor would, and gives the whole answer: <c>{"data": …}</c>, or <c>{"errors": …}</c> when the query is wrong.</summary>
    /// <param name="query">The GraphQL query.</param>
    /// <param name="variables">An object with the variables, for example <c>new { key = "…" }</c>.</param>
    /// <param name="cancellationToken">Stops the query.</param>
    Task<JsonDocument> QueryAsync(string query, object? variables = null, CancellationToken cancellationToken = default);
}

internal sealed class BareboneGraph(GraphIndex index) : IBareboneGraph
{
    public async Task<JsonDocument> QueryAsync(string query, object? variables = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var question = new Question(query, null, variables is null ? default : JsonSerializer.SerializeToElement(variables, Json.Relaxed));
        var output = new System.Buffers.ArrayBufferWriter<byte>();
        try
        {
            Executor.Run(await index.Current(cancellationToken).ConfigureAwait(false), Reader.Public, question.Query, null, question.Variables, output, cancellationToken);
        }
        catch (Language.GraphQueryException problem)
        {
            output = new System.Buffers.ArrayBufferWriter<byte>();
            Executor.WriteErrors(problem.Errors, output);
        }
        return JsonDocument.Parse(output.WrittenMemory);
    }
}
