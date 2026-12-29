using System.Collections.Concurrent;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Execution;

/// <summary>Remembers queries that have been read and checked. A site asks the same few over and over, with different variables.</summary>
internal sealed class QueryCache
{
    /// <summary>Someone who puts values in the query text instead of in variables makes a new query every time. Starting over is then cheaper than keeping track of age.</summary>
    private const int Capacity = 1000;

    /// <summary>In characters. What is remembered about a query takes many times the space of its text.</summary>
    private const int MaxLength = 64 * 1024;
    private const long MaxTotalLength = 2 * 1024 * 1024;

    /// <summary>Fields that have been worked out, once for each content type they were asked of. This is what takes the most space.</summary>
    private const long MaxFields = 250_000;

    private long _length;
    private long _fields;

    private readonly ConcurrentDictionary<string, PreparedQuery> _queries = new(StringComparer.Ordinal);

    public PreparedQuery Get(string text, GraphSchema schema, CancellationToken cancelled)
    {
        if (_queries.TryGetValue(text, out var known))
        {
            return known;
        }
        var document = Parser.Parse(text);
        var errors = Validator.Validate(document, schema, cancelled);
        if (errors.Count > 0)
        {
            throw new GraphQueryException(errors);
        }
        if (text.Length > MaxLength)
        {
            return new PreparedQuery(document, null);
        }
        if (Interlocked.Add(ref _length, text.Length) > MaxTotalLength || _queries.Count >= Capacity)
        {
            Clear();
            Interlocked.Exchange(ref _length, text.Length);
        }
        return _queries.GetOrAdd(text, new PreparedQuery(document, this));
    }

    /// <summary>Called when a query in here takes more space.</summary>
    public void Grew(int fields)
    {
        if (Interlocked.Add(ref _fields, fields) > MaxFields)
        {
            Clear();
        }
    }

    private void Clear()
    {
        _queries.Clear();
        Interlocked.Exchange(ref _length, 0);
        Interlocked.Exchange(ref _fields, 0);
    }
}

/// <summary>A query that is known to be right.</summary>
internal sealed class PreparedQuery(QueryDocument document, QueryCache? cache)
{
    /// <summary>Directives that depend on a variable can choose other fields the next time.</summary>
    private readonly bool _isFixed = !document.Text.Contains("@include", StringComparison.Ordinal) && !document.Text.Contains("@skip", StringComparison.Ordinal) && !document.Text.Contains("@recursive", StringComparison.Ordinal);
    private readonly ConcurrentDictionary<Operation, Selected> _roots = new();

    public QueryDocument Document { get; } = document;

    public Operation Operation(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return Document.Operations.Count switch
            {
                1 => Document.Operations[0],
                0 => throw new GraphQueryException("Must provide an operation.", GraphError.BadInput),
                _ => throw new GraphQueryException("Must provide operation name if query contains multiple operations.", GraphError.BadInput),
            };
        }
        return Document.Operations.FirstOrDefault(operation => operation.Name == name) ?? throw new GraphQueryException($"Unknown operation named \"{name}\".", GraphError.BadInput);
    }

    public Selected Root(Operation operation) => _isFixed ? _roots.GetOrAdd(operation, single => Create(single, cache)) : Create(operation, null);

    private static Selected Create(Operation operation, QueryCache? cache) => new([operation.Selections], "", [operation.Selections], new SelectedSize(cache));
}
