using System.Collections.Concurrent;
using System.Text.Json;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Execution;

/// <summary>What a query selects of an object, worked out once for each type the object turns out to have.</summary>
/// <param name="sets">The selection sets that apply, since a field can be selected in several places.</param>
/// <param name="path">Where in a document this is, for example <c>Body</c> or <c>Area.Heading</c>.</param>
/// <param name="enclosing">What <c>@recursive</c> repeats: the innermost named fragment, or else the whole selection.</param>
/// <param name="size">Counts what the whole query selects.</param>
/// <param name="remaining">How many more levels <c>@recursive</c> may go down, or null when it has not been met yet.</param>
internal sealed class Selected(IReadOnlyList<SelectionSet> sets, string path, IReadOnlyList<SelectionSet> enclosing, SelectedSize size, int? remaining = null)
{
    private readonly ConcurrentDictionary<GraphType, SelectedField[]> _byType = new();

    public string Path { get; } = path;

    public SelectedField[] For(GraphType type, GraphSchema schema, QueryDocument document, IReadOnlyDictionary<string, object?> variables)
    {
        if (_byType.TryGetValue(type, out var fields))
        {
            return fields;
        }
        var collected = new OrderedDictionary<string, List<(FieldSelection Field, IReadOnlyList<SelectionSet> Enclosing)>>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in sets)
        {
            Collect(set, enclosing);
        }
        size.Add(collected.Count + 1);
        return _byType.GetOrAdd(type, [.. collected.Select(pair => Create(pair.Key, pair.Value)).OfType<SelectedField>()]);

        void Collect(SelectionSet set, IReadOnlyList<SelectionSet> around)
        {
            foreach (var selection in set.Items)
            {
                if (!IsIncluded(selection.Directives, variables))
                {
                    continue;
                }
                switch (selection)
                {
                    case FieldSelection field:
                        (collected.TryGetValue(field.Key, out var same) ? same : collected[field.Key] = []).Add((field, around));
                        break;
                    case InlineFragment inline when inline.On is null || schema.Types[inline.On].Includes(type):
                        Collect(inline.Directives.Any(directive => directive.Name == "recursive") ? Repeating(inline) : inline.Selections, around);
                        break;
                    case FragmentSpread spread when document.Fragments[spread.Name] is var fragment && schema.Types[fragment.On].Includes(type) && seen.Add(spread.Name):
                        Collect(fragment.Selections, [fragment.Selections]);
                        break;
                }
            }
        }

        SelectedField? Create(string key, List<(FieldSelection Field, IReadOnlyList<SelectionSet> Enclosing)> selections)
        {
            var (first, around) = selections[0];
            var definition = Fields.Find(schema, type, first.Name);
            var inner = selections.Where(selection => selection.Field.Selections is not null).Select(selection => selection.Field.Selections!).ToList();
            var fieldPath = Path.Length == 0 ? first.Name : $"{Path}.{first.Name}";
            var recursive = first.Directives.FirstOrDefault(directive => directive.Name == "recursive");
            if (recursive is null || definition is null || !definition.Type.Named.IsComposite)
            {
                return new SelectedField(key, first, definition, inner.Count == 0 ? null : new Selected(inner, fieldPath, inner, size), fieldPath);
            }

            var depth = remaining ?? (int)Math.Clamp(InputValues.Arguments(schema.Directives.First(directive => directive.Name == "recursive").Arguments, recursive.Arguments, variables).GetValueOrDefault("depth") as long? ?? 1, 0, 10);
            return depth == 0 ? null : new SelectedField(key, first, definition, new Selected([.. inner, .. around], fieldPath, around, size, depth - 1), fieldPath);
        }
    }

    /// <summary>On a fragment, the directive counts for every field in it that says nothing about what it selects.</summary>
    private static SelectionSet Repeating(InlineFragment fragment)
    {
        var directive = fragment.Directives.First(directive => directive.Name == "recursive");
        return new SelectionSet([.. fragment.Selections.Items.Select(item => item is FieldSelection { Selections: null } field && field.Directives.All(own => own.Name != "recursive") ? field with { Directives = [.. field.Directives, directive] } : item)]);
    }

    private static bool IsIncluded(IReadOnlyList<DirectiveUse> directives, IReadOnlyDictionary<string, object?> variables)
    {
        foreach (var directive in directives)
        {
            if (directive.Name is "skip" or "include")
            {
                var argument = directive.Arguments[0].Value;
                var value = (argument is VariableValue variable ? variables.GetValueOrDefault(variable.Name) : ((LiteralValue)argument).Value)
                    ?? throw new GraphQueryException("Argument \"if\" of non-null type \"Boolean!\" must not be null.", GraphError.BadInput, directive.Location);
                if (value is true == (directive.Name == "skip"))
                {
                    return false;
                }
            }
        }
        return true;
    }
}

/// <summary>How many fields a query selects, counted once for each type of object it meets.</summary>
internal sealed class SelectedSize(QueryCache? cache)
{
    private const int Max = 500_000;

    private int _fields;

    public void Add(int fields)
    {
        if (Interlocked.Add(ref _fields, fields) > Max)
        {
            throw new GraphQueryException($"The query is too complex. It selects more than {Max} fields from all the types it finds.", GraphError.BadInput);
        }
        cache?.Grew(fields);
    }
}

/// <param name="Key">The name in the answer.</param>
/// <param name="Selection">How it is written in the query.</param>
/// <param name="Definition">Null for <c>__typename</c>.</param>
/// <param name="Inner">What is selected of the value.</param>
/// <param name="Path">Where in the document the value is.</param>
internal sealed record SelectedField(string Key, FieldSelection Selection, GraphField? Definition, Selected? Inner, string Path)
{
    public JsonEncodedText EncodedKey { get; } = JsonEncodedText.Encode(Key);

    public string Name => Selection.Name;
}
