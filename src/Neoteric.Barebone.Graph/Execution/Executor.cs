using System.Buffers;
using System.Diagnostics;
using System.Text.Json;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Schema;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Execution;

/// <summary>Runs one query and writes the answer straight to JSON, without building it in memory first.</summary>
internal sealed class Executor : IDisposable
{
    /// <summary>Searches within the results of searches multiply quickly.</summary>
    private const int MaxLinkDepth = 3;

    /// <summary>Far beyond a sensible answer, and well within what the server can take.</summary>
    private const int MaxObjects = 250_000;
    private const long MaxBytes = 32 * 1024 * 1024;

    /// <summary>From content to the content in it. The same as in Optimizely Graph, and what ends a fragment that uses itself.</summary>
    private const int MaxNesting = 10;

    /// <summary>In the query itself. Each of these can go through all content.</summary>
    private const int MaxSearches = 100;

    /// <summary>From one document to those linked to it, which are looked up. A list of a hundred pages with their children takes a hundred.</summary>
    private const int MaxLinkedSearches = 10_000;
    private const int MaxFacets = 100;

    /// <summary>For the public only. An editor's search may have to read many versions first.</summary>
    private static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(15);

    private static readonly JsonWriterOptions Options = new() { Encoder = Json.Relaxed.Encoder, SkipValidation = true };

    private readonly Snapshot _snapshot;
    private readonly GraphSchema _schema;
    private readonly Reader _reader;
    private readonly QueryDocument _document;
    private readonly IReadOnlyDictionary<string, object?> _variables;
    private readonly CancellationToken _cancelled;
    private readonly Utf8JsonWriter _json;
    private int _objects;
    private int _searches;
    private int _linkedSearches;
    private readonly Budget _budget;

    private Executor(Snapshot snapshot, Reader reader, QueryDocument document, IReadOnlyDictionary<string, object?> variables, IBufferWriter<byte> output, CancellationToken cancelled)
    {
        _snapshot = snapshot;
        _schema = snapshot.Schema;
        _reader = reader;
        _document = document;
        _variables = variables;
        _cancelled = cancelled;
        _budget = new Budget(cancelled);
        _json = new Utf8JsonWriter(output, Options);
    }

    /// <summary>Writes <c>{"data": …}</c>. Throws <see cref="GraphQueryException"/> when the query is wrong, and what has been written then has no value.</summary>
    public static void Run(Snapshot snapshot, Reader reader, string query, string? operationName, JsonElement variables, IBufferWriter<byte> output, CancellationToken cancelled)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancelled);
        if (!reader.SeesDrafts)
        {
            limit.CancelAfter(MaxTime);
        }
        try
        {
            var prepared = snapshot.Schema.Queries.Get(query, snapshot.Schema, limit.Token);
            var operation = prepared.Operation(operationName);
            using var executor = new Executor(snapshot, reader, prepared.Document, InputValues.Variables(operation, variables, snapshot.Schema), output, limit.Token);
            executor.Write(prepared.Root(operation));
        }
        catch (OperationCanceledException) when (!cancelled.IsCancellationRequested)
        {
            throw new GraphQueryException($"The query took more than {MaxTime.TotalSeconds:0} seconds. Ask for less at a time.", GraphError.BadInput);
        }
    }

    public void Dispose() => _json.Dispose();

    /// <summary>Writes an answer that only says what is wrong.</summary>
    public static void WriteErrors(IReadOnlyList<GraphError> errors, IBufferWriter<byte> output)
    {
        using var json = new Utf8JsonWriter(output, Options);
        json.WriteStartObject();
        json.WriteStartArray("errors");
        foreach (var error in errors)
        {
            json.WriteStartObject();
            json.WriteString("message", error.Message);
            if (error.Locations.Count > 0)
            {
                json.WriteStartArray("locations");
                foreach (var location in error.Locations)
                {
                    json.WriteStartObject();
                    json.WriteNumber("line", location.Line);
                    json.WriteNumber("column", location.Column);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            }
            if (error.Path is not null)
            {
                json.WriteStartArray("path");
                foreach (var step in error.Path)
                {
                    json.WriteStringValue(step.ToString());
                }
                json.WriteEndArray();
            }
            json.WriteStartObject("extensions");
            json.WriteString("code", error.Code);
            json.WriteEndObject();
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteNull("data");
        json.WriteEndObject();
    }

    /// <summary>Called for each field, since a short query can select the same large text any number of times.</summary>
    private void Limit()
    {
        _cancelled.ThrowIfCancellationRequested();
        if (_json.BytesCommitted + _json.BytesPending > MaxBytes)
        {
            throw new GraphQueryException($"The answer is too large. It has more than {MaxBytes / 1024 / 1024} MB.", GraphError.BadInput);
        }
    }

    private void Write(Selected root)
    {
        using (_json)
        {
            _json.WriteStartObject();
            _json.WriteStartObject("data");
            Query(root, _schema.Query, null, 0);
            // What ran out of time can have stopped halfway, and must not pass for an answer.
            Limit();
            _json.WriteEndObject();
            _json.WriteStartObject("extensions");
            _json.WriteString("correlationId", Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N"));
            _json.WriteNumber("cost", _searches);
            _json.WriteStartArray("costSummary");
            _json.WriteStringValue($"Query({_searches}) = {_searches}");
            _json.WriteEndArray();
            _json.WriteEndObject();
            _json.WriteEndObject();
        }
    }

    /// <summary>The fields of the query itself, or of a link from a document to others.</summary>
    private void Query(Selected selected, GraphType type, Node? from, int depth)
    {
        foreach (var field in selected.For(type, _schema, _document, _variables))
        {
            _json.WritePropertyName(field.EncodedKey);
            switch (field.Definition)
            {
                case null:
                    _json.WriteStringValue(type.Name);
                    break;
                case { Role: FieldRole.Search } definition:
                    Search(field, definition, Link(from), depth);
                    break;
                case { Name: "__schema" }:
                    Describe(_schema, field.Inner!, _schema.Types["__Schema"]);
                    break;
                default:
                    var arguments = Arguments(field);
                    Describe(_schema.Types.GetValueOrDefault((string)arguments["name"]!), field.Inner!, _schema.Types["__Type"]);
                    break;
            }
        }

        LinkConstraint? Link(Node? node) => node is null ? null : Links.From(node, _link);
    }

    private string _link = "DEFAULT";

    private void Search(SelectedField field, GraphField definition, LinkConstraint? link, int depth)
    {
        _cancelled.ThrowIfCancellationRequested();
        _searches++;
        _linkedSearches += link is null ? 0 : 1;
        if (_linkedSearches > MaxLinkedSearches || _searches - _linkedSearches > MaxSearches)
        {
            throw new GraphQueryException($"A query cannot search more than {MaxSearches} times, or follow more than {MaxLinkedSearches} links.", GraphError.BadInput);
        }
        var request = new SearchRequest(definition, Arguments(field));
        var output = definition.Type.Named;
        var selected = field.Inner!.For(output, _schema, _document, _variables);
        var facets = selected.Where(inner => inner.Name == "facets").SelectMany(inner => Facets(inner.Inner!, inner.Definition!.Type.Named, [])).Take(MaxFacets + 1).ToList();
        if (facets.Count > MaxFacets)
        {
            throw new GraphQueryException($"A search cannot have more than {MaxFacets} facets.", GraphError.BadInput);
        }
        var result = Searcher.Run(_snapshot, _reader, request, facets.Count == 0 ? FacetSelection.None : new FacetSelection(facets), link, _budget);
        var facetsLeft = new Queue<FacetRequest>(facets);

        _json.WriteStartObject();
        foreach (var inner in selected)
        {
            _json.WritePropertyName(inner.EncodedKey);
            switch (inner.Name)
            {
                case "__typename":
                    _json.WriteStringValue(output.Name);
                    break;
                case "items":
                    _json.WriteStartArray();
                    foreach (var hit in result.Items)
                    {
                        Item(hit, inner, result, depth);
                    }
                    _json.WriteEndArray();
                    break;
                case "item" when result.Items.Count > 0:
                    Item(result.Items[0], inner, result, depth);
                    break;
                case "total":
                    // Counting further is something the caller has to ask for.
                    _json.WriteNumberValue(result.Total > 10_000 && Arguments(inner).GetValueOrDefault("all") is not true ? -1 : result.Total);
                    break;
                case "cursor" when result.NextCursor is not null:
                    _json.WriteStringValue(result.NextCursor);
                    break;
                case "facets":
                    FacetValues(inner.Inner!, inner.Definition!.Type.Named, [], result, facetsLeft);
                    break;
                case "autocomplete":
                    Suggestions(inner.Inner!, inner.Definition!.Type.Named, [], result);
                    break;
                default:
                    _json.WriteNullValue();
                    break;
            }
        }
        _json.WriteEndObject();
    }

    private void Item(Hit hit, SelectedField field, SearchResult result, int depth) =>
        Object(hit.Document.Root, field.Inner!, "", new Position(hit.Document, hit.Score, result, depth));

    /// <summary>The document being written, and the search that found it.</summary>
    private readonly record struct Position(Document Document, double Score, SearchResult Result, int Depth, int Nesting = 0);

    private void Object(Node node, Selected selected, string path, Position at)
    {
        if (!_schema.Types.TryGetValue(node.TypeName, out var type))
        {
            _json.WriteNullValue();
            return;
        }
        if (++_objects > MaxObjects)
        {
            throw new GraphQueryException($"The answer is too large. It has more than {MaxObjects} objects.", GraphError.BadInput);
        }

        _json.WriteStartObject();
        foreach (var field in selected.For(type, _schema, _document, _variables))
        {
            Limit();
            _json.WritePropertyName(field.EncodedKey);
            var fieldPath = path.Length == 0 ? field.Name : $"{path}.{field.Name}";
            if (field.Definition is null)
            {
                _json.WriteStringValue(type.Name);
            }
            else if (!field.Name.StartsWith('_') || !System(node, field, path.Length == 0, at))
            {
                var value = node.For(field.Name, _reader);
                if (field.Definition.Role == FieldRole.SearchableText && field.Selection.Arguments.Count > 0 && value is string text && Highlight(field) is { } options)
                {
                    _json.WriteStringValue(Highlighted(text, field.Name, fieldPath, options, at) ?? text);
                }
                else
                {
                    Value(value, field.Definition.Type, field, fieldPath, at);
                }
            }
        }
        _json.WriteEndObject();
    }

    private void Value(object? value, GraphType type, SelectedField field, string path, Position at)
    {
        switch (value)
        {
            case null:
                _json.WriteNullValue();
                break;
            case IReadOnlyList<object?> list when type.Kind == TypeKind.List:
                _json.WriteStartArray();
                foreach (var item in list)
                {
                    if (item is not Node child || _reader.CanSee(child))
                    {
                        Value(item, type.Of!, field, path, at);
                    }
                }
                _json.WriteEndArray();
                break;
            case IReadOnlyList<object?> list:
                Value(list.Count > 0 ? list[0] : null, type, field, path, at);
                break;
            case not null when type.Kind == TypeKind.List:
                _json.WriteStartArray();
                Value(value, type.Of!, field, path, at);
                _json.WriteEndArray();
                break;
            case Node node when type.IsComposite && _reader.CanSee(node):
                Object(node, field.Inner!, path, at);
                break;
            case DocumentReference reference when type.IsComposite && at.Nesting < MaxNesting && _snapshot.Find(reference.Id) is { } document && _reader.CanSee(document.Visibility):
                Object(document.Root, field.Inner!, "", at with { Document = document, Nesting = at.Nesting + 1 });
                break;
            case Node or DocumentReference:
                _json.WriteNullValue();
                break;
            case RawJson raw:
                _json.WriteRawValue(raw.Text, skipInputValidation: true);
                break;
            default:
                Scalar(value);
                break;
        }
    }

    private void Scalar(object value)
    {
        switch (value)
        {
            case string text:
                _json.WriteStringValue(text);
                break;
            case bool flag:
                _json.WriteBooleanValue(flag);
                break;
            case DateTime date:
                _json.WriteStringValue(Dates.Write(date));
                break;
            case int number:
                _json.WriteNumberValue(number);
                break;
            case long number:
                _json.WriteNumberValue(number);
                break;
            case double number:
                _json.WriteNumberValue(number);
                break;
            default:
                throw new InvalidOperationException($"A {value.GetType().Name} cannot be written.");
        }
    }

    /// <summary>The fields every document has, whatever its type. Answers false for one that is simply a value.</summary>
    private bool System(Node node, SelectedField field, bool isDocument, Position at)
    {
        switch (field.Name)
        {
            case "_id" when isDocument:
                _json.WriteStringValue(at.Document.Id);
                return true;
            case "_score" when isDocument:
                _json.WriteNumberValue(at.Score);
                return true;
            case "_deleted" when isDocument:
                _json.WriteBooleanValue(at.Document.Visibility.IsDeleted);
                return true;
            case "_track" when isDocument && at.Result.Request.Track is not null:
                _json.WriteStringValue(at.Document.Id);
                return true;
            case "_fulltext":
                Fulltext(node, field, at);
                return true;
            case "_json":
                Raw(node);
                return true;
            case "_link" or "_children":
                if (at.Depth >= MaxLinkDepth)
                {
                    throw new GraphQueryException($"'{field.Name}' cannot be nested deeper than {MaxLinkDepth} levels.", GraphError.Validation, field.Selection.Location);
                }
                var before = _link;
                _link = Arguments(field).GetValueOrDefault("type") as string ?? "DEFAULT";
                _json.WriteStartObject();
                Query(field.Inner!, field.Definition!.Type.Named, node, at.Depth + 1);
                _json.WriteEndObject();
                _link = before;
                return true;
            default:
                return false;
        }
    }

    private void Fulltext(Node node, SelectedField field, Position at)
    {
        var options = Highlight(field);
        _json.WriteStartArray();
        foreach (var found in node.SearchableTexts(_schema))
        {
            Limit();
            if (!found.IsOpenTo(_reader) || found.Node[found.Name] is not string { Length: > 0 } text)
            {
                continue;
            }
            if (options is null)
            {
                _json.WriteStringValue(text);
            }
            else if (Highlighter.Snippet(text, found.Name == "html", at.Result.Phrases, at.Document, at.Result.Context, options) is { } snippet)
            {
                _json.WriteStringValue(snippet);
            }
        }
        _json.WriteEndArray();
    }

    private IReadOnlyDictionary<string, object?>? Highlight(SelectedField field) =>
        Arguments(field).GetValueOrDefault("highlight") is IReadOnlyDictionary<string, object?> options && options.GetValueOrDefault("enabled") is true ? options : null;

    /// <summary>Only for a field that was searched. Anything else is shown as it is.</summary>
    private static string? Highlighted(string text, string name, string path, IReadOnlyDictionary<string, object?> options, Position at)
    {
        var phrases = at.Result.Phrases.Where(phrase => phrase.Name is null || path == phrase.Name || path.EndsWith("." + phrase.Name, StringComparison.Ordinal)).ToList();
        return Highlighter.Snippet(text, name == "html", phrases, at.Document, at.Result.Context, options);
    }

    private void Raw(Node node)
    {
        _json.WriteStartObject();
        _json.WriteString("__typename", node.TypeName);
        foreach (var name in node.Names)
        {
            Limit();
            _json.WritePropertyName(name);
            RawValue(node.For(name, _reader));
        }
        _json.WriteEndObject();
    }

    private void RawValue(object? value)
    {
        switch (value)
        {
            case Node node when _reader.CanSee(node):
                Raw(node);
                break;
            case null or Node:
                _json.WriteNullValue();
                break;
            case RawJson raw:
                _json.WriteRawValue(raw.Text, skipInputValidation: true);
                break;
            case DocumentReference reference:
                _json.WriteStringValue(reference.Id);
                break;
            case IReadOnlyList<object?> list:
                _json.WriteStartArray();
                foreach (var item in list.Where(item => item is not Node child || _reader.CanSee(child)))
                {
                    RawValue(item);
                }
                _json.WriteEndArray();
                break;
            default:
                Scalar(value);
                break;
        }
    }

    private IEnumerable<FacetRequest> Facets(Selected selected, GraphType type, string[] path)
    {
        foreach (var field in selected.For(type, _schema, _document, _variables))
        {
            string[] inner = [.. path, field.Name];
            switch (field.Definition)
            {
                case null:
                    break;
                case { Role: FieldRole.TextFacet or FieldRole.NumberFacet or FieldRole.DateFacet } facet:
                    yield return new FacetRequest(inner, facet.Role, Arguments(field));
                    break;
                default:
                    foreach (var nested in Facets(field.Inner!, field.Definition.Type.Named, inner))
                    {
                        yield return nested;
                    }
                    break;
            }
        }
    }

    /// <summary>Goes through the selection in the same order as <see cref="Facets"/> did, so the first request that is left is the right one.</summary>
    private void FacetValues(Selected selected, GraphType type, string[] path, SearchResult result, Queue<FacetRequest> requests)
    {
        _json.WriteStartObject();
        foreach (var field in selected.For(type, _schema, _document, _variables))
        {
            string[] inner = [.. path, field.Name];
            _json.WritePropertyName(field.EncodedKey);
            if (field.Definition is null)
            {
                _json.WriteStringValue(type.Name);
            }
            else if (field.Definition.Role == FieldRole.Value)
            {
                FacetValues(field.Inner!, field.Definition.Type.Named, inner, result, requests);
            }
            else
            {
                Limit();
                var request = requests.Dequeue();
                var values = field.Definition.Type.Named;
                _json.WriteStartArray();
                foreach (var (name, count) in result.Facets.Count(request, result.Matches, _reader, _cancelled))
                {
                    _json.WriteStartObject();
                    foreach (var part in field.Inner!.For(values, _schema, _document, _variables))
                    {
                        Limit();
                        _json.WritePropertyName(part.EncodedKey);
                        if (part.Name == "count")
                        {
                            _json.WriteNumberValue(count);
                        }
                        else
                        {
                            _json.WriteStringValue(part.Name == "name" ? name : values.Name);
                        }
                    }
                    _json.WriteEndObject();
                }
                _json.WriteEndArray();
            }
        }
        _json.WriteEndObject();
    }

    private void Suggestions(Selected selected, GraphType type, string[] path, SearchResult result)
    {
        _json.WriteStartObject();
        foreach (var field in selected.For(type, _schema, _document, _variables))
        {
            string[] inner = [.. path, field.Name];
            _json.WritePropertyName(field.EncodedKey);
            switch (field.Definition)
            {
                case null:
                    _json.WriteStringValue(type.Name);
                    break;
                case { Role: FieldRole.Autocomplete }:
                    Limit();
                    var arguments = Arguments(field);
                    _json.WriteStartArray();
                    foreach (var suggestion in Autocomplete.Suggest(result.Matches, inner, (string)arguments["value"]!, (int)Math.Clamp((long)arguments["limit"]!, 0, 1000), _reader, _cancelled))
                    {
                        Limit();
                        _json.WriteStringValue(suggestion);
                    }
                    _json.WriteEndArray();
                    break;
                default:
                    Suggestions(field.Inner!, field.Definition.Type.Named, inner, result);
                    break;
            }
        }
        _json.WriteEndObject();
    }

    /// <summary>Answers questions about the schema itself.</summary>
    private void Describe(object? subject, Selected selected, GraphType type)
    {
        if (subject is null)
        {
            _json.WriteNullValue();
            return;
        }
        _json.WriteStartObject();
        foreach (var field in selected.For(type, _schema, _document, _variables))
        {
            Limit();
            _json.WritePropertyName(field.EncodedKey);
            if (field.Definition is null)
            {
                _json.WriteStringValue(type.Name);
                continue;
            }
            var value = Introspection.Answer(subject, field.Name, Arguments(field), _schema);
            if (value is IEnumerable<object> list)
            {
                _json.WriteStartArray();
                foreach (var item in list)
                {
                    if (item is string text)
                    {
                        _json.WriteStringValue(text);
                    }
                    else
                    {
                        Describe(item, field.Inner!, field.Definition.Type.Named);
                    }
                }
                _json.WriteEndArray();
            }
            else if (value is null or string or bool)
            {
                Value(value, field.Definition.Type.Named, field, "", default);
            }
            else
            {
                Describe(value, field.Inner!, field.Definition.Type.Named);
            }
        }
        _json.WriteEndObject();
    }

    private IReadOnlyDictionary<string, object?> Arguments(SelectedField field) => InputValues.Arguments(field.Definition!.Arguments, field.Selection.Arguments, _variables);
}

/// <summary>How documents are linked to each other.</summary>
internal static class Links
{
    public static LinkConstraint From(Node node, string type)
    {
        var metadata = node["_metadata"] as Node;
        return type switch
        {
            "ASSETS" => new LinkConstraint("owner", Keys("key")),
            "PATH" => new LinkConstraint("key", Keys("path")),
            _ => new LinkConstraint("container", Keys("key")),
        };

        IReadOnlyList<string> Keys(string name) => [.. Node.Each(metadata?[name]).OfType<string>()];
    }
}
