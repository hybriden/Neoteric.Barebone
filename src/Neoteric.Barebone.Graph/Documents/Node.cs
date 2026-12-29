using System.Globalization;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Documents;

/// <summary>An object with named values, the way Graph sees it. A value is text, a number, true or false, a point in time, another node, or a list of those.</summary>
internal sealed class Node(string typeName)
{
    // There are many nodes with few fields each. Going through a short list is as fast as a dictionary, and takes a fraction of the memory.
    private string[] _names = [];
    private object?[] _values = [];
    private int _count;
    private AnalyzedField? _analyzed;
    private IReadOnlyList<SearchableText>? _searchable;

    /// <summary>The GraphQL object type.</summary>
    public string TypeName { get; } = typeName;

    /// <summary>Set on content that is shown inside other content but is an item in its own right, with its own publishing and access rights.</summary>
    public Visibility? Visibility { get; init; }

    public ReadOnlySpan<string> Names => _names.AsSpan(0, _count);

    public object? this[string name]
    {
        get => For(name, null);
        set
        {
            // Graph leaves empty values out altogether.
            if (value is null or DateTime { Ticks: 0 })
            {
                return;
            }
            var i = Names.IndexOf(name);
            if (i < 0)
            {
                if (_count == _names.Length)
                {
                    Array.Resize(ref _names, _count + Math.Max(2, _count / 2));
                    Array.Resize(ref _values, _names.Length);
                }
                i = _count++;
                _names[i] = name;
            }
            _values[i] = value;
        }
    }

    /// <summary>A value as this reader may see it. Without a reader, as everybody may: nothing is found by what the one who searches cannot see.</summary>
    public object? For(string name, Reader? reader)
    {
        if (Names.IndexOf(name) is not (>= 0 and var i))
        {
            return null;
        }
        var value = _values[i];
        value = value is Guarded guarded ? guarded.For(reader) : value;
        return value switch
        {
            Lazy<object?> lazy => lazy.Value,
            Deferred deferred => deferred.Value,
            _ => value,
        };
    }

    /// <summary>The value of a text field, cut into words. Kept, because the same text is searched again and again.</summary>
    public AnalyzedText? Analyzed(string name, string language)
    {
        for (var known = Volatile.Read(ref _analyzed); known is not null; known = known.Next)
        {
            if (known.Name == name)
            {
                return known.Text;
            }
        }
        if (this[name] is not { } value)
        {
            return null;
        }
        // Two at the same time do the same work, and only one of the results is kept. Rarely more than a few fields are searched by themselves.
        var field = new AnalyzedField(name, new AnalyzedText(Text(value, name), language), Volatile.Read(ref _analyzed));
        Interlocked.CompareExchange(ref _analyzed, field, field.Next);
        return field.Text;
    }

    /// <summary>All text that is part of the full-text search, that of nested nodes included.</summary>
    public IReadOnlyList<SearchableText> SearchableTexts(Schema.GraphSchema schema)
    {
        // The nodes are made anew when the schema changes, so what was found once stays right.
        if (Volatile.Read(ref _searchable) is { } known)
        {
            return known;
        }
        var found = new List<SearchableText>();
        Collect(schema, [], found);
        Volatile.Write(ref _searchable, found);
        return found;
    }

    private void Collect(Schema.GraphSchema schema, IReadOnlyList<Visibility> around, List<SearchableText> found)
    {
        if (!schema.Types.TryGetValue(TypeName, out var type))
        {
            return;
        }
        var guards = Visibility is null ? around : [.. around, Visibility];
        foreach (var name in Names)
        {
            // What the item is called is found through _metadata already.
            if (name == "_itemMetadata" || !type.Fields.TryGetValue(name, out var field))
            {
                continue;
            }
            if (field.Role == Schema.FieldRole.SearchableText)
            {
                found.Add(new SearchableText(this, name, guards));
            }
            else if (field.Type.Named.IsComposite)
            {
                foreach (var child in Each(this[name]).OfType<Node>())
                {
                    child.Collect(schema, guards, found);
                }
            }
        }
    }

    /// <summary>A list one by one, and anything else as a list of one.</summary>
    public static IEnumerable<object?> Each(object? value) => value switch
    {
        null => [],
        IReadOnlyList<object?> list => list,
        _ => [value],
    };

    private static string Text(object value, string name)
    {
        var text = value is string single ? single : string.Join('\n', Each(value).Select(item => Convert.ToString(item, CultureInfo.InvariantCulture)));
        return name == "html" ? Html.ToText(text) : text;
    }

    private sealed record AnalyzedField(string Name, AnalyzedText Text, AnalyzedField? Next);
}

/// <summary>A text that is part of the full-text search.</summary>
/// <param name="Node">The node it is in, which can be deep inside the document.</param>
/// <param name="Name">The field.</param>
/// <param name="Guards">Who may see each of the items around it. All of them have to let the reader through.</param>
internal sealed record SearchableText(Node Node, string Name, IReadOnlyList<Visibility> Guards)
{
    public bool IsOpenTo(Reader reader)
    {
        for (var i = 0; i < Guards.Count; i++)
        {
            if (!reader.CanSee(Guards[i]))
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>Who may see an item, and when.</summary>
internal sealed record Visibility(bool IsPublished, DateTime? Expires, bool IsDeleted, IReadOnlySet<string> Roles, IReadOnlySet<string> Users)
{
    public const string Everyone = "Everyone";

    /// <summary>Whether everybody can see it, now and until somebody changes it.</summary>
    public bool IsForAll => IsPublished && Expires is null && !IsDeleted && Roles.Contains(Everyone);
}

/// <summary>Points to another document, which is looked up when somebody asks for it.</summary>
internal sealed record DocumentReference(string Id);

/// <summary>A JSON value that is only ever passed on.</summary>
internal sealed record RawJson(string Text);

/// <summary>One version of an item in one language: what a query finds.</summary>
internal sealed class Document
{
    public required string Id { get; init; }

    public required Guid Key { get; init; }

    public required Node Root { get; init; }

    public required IReadOnlyList<string> Types { get; init; }

    public required Visibility Visibility { get; init; }

    /// <summary>The language, or an empty string for what has none.</summary>
    public required string Language { get; init; }

    /// <summary>Set when the document stands in for a missing translation: the language it stands in for is then <see cref="Language"/>.</summary>
    public string? OriginalLanguage { get; init; }

    public string? Variation { get; init; }

    public int Version { get; init; }

    /// <summary>The items shown inside this one. When one of them changes, so does this document.</summary>
    public required IReadOnlySet<Guid> Contains { get; init; }

    /// <summary>When something shown inside this one stops being published. Items of their own have their own time.</summary>
    public IReadOnlySet<DateTime> Expiries { get; init; } = new HashSet<DateTime>();

    /// <summary>The items this one links to. When one of them moves, so does the address in this document.</summary>
    public required IReadOnlySet<Guid> LinksTo { get; init; }
}
