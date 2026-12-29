using System.Collections.Frozen;

namespace Neoteric.Barebone.Graph.Schema;

internal enum TypeKind { Scalar, Object, Interface, Enum, InputObject, List, NonNull }

/// <summary>A GraphQL type.</summary>
internal sealed class GraphType(TypeKind kind, string? name, string? description = null)
{
    private static readonly FrozenDictionary<string, GraphField> NoFields = FrozenDictionary<string, GraphField>.Empty;

    private GraphType? _list;
    private GraphType? _required;

    public TypeKind Kind { get; } = kind;

    public string? Name { get; } = name;

    public string? Description { get; } = description;

    /// <summary>What a list or non-null type is around.</summary>
    public GraphType? Of { get; private init; }

    /// <summary>The fields of an object or interface, or the values an input object takes.</summary>
    public IReadOnlyDictionary<string, GraphField> Fields { get; set; } = NoFields;

    public IReadOnlyList<GraphType> Interfaces { get; set; } = [];

    /// <summary>The object types that implement this interface.</summary>
    public IReadOnlyList<GraphType> PossibleTypes { get; set; } = [];

    public IReadOnlyList<string> Values { get; set; } = [];

    /// <summary>The type without lists and exclamation marks.</summary>
    public GraphType Named => Of?.Named ?? this;

    public bool IsComposite => Kind is TypeKind.Object or TypeKind.Interface;

    public bool IsInput => Named.Kind is TypeKind.Scalar or TypeKind.Enum or TypeKind.InputObject;

    public GraphType List() => _list ??= new GraphType(TypeKind.List, null) { Of = this };

    public GraphType Required() => _required ??= new GraphType(TypeKind.NonNull, null) { Of = this };

    /// <summary>Whether something of the concrete type <paramref name="type"/> is also of this type.</summary>
    public bool Includes(GraphType type) => ReferenceEquals(this, type) || (Kind == TypeKind.Interface && type.Interfaces.Contains(this));

    /// <summary>Whether anything can be of both types at once.</summary>
    public bool Overlaps(GraphType other) => Includes(other) || other.Includes(this) || PossibleTypes.Any(other.PossibleTypes.Contains);

    public override string ToString() => Kind switch
    {
        TypeKind.List => $"[{Of}]",
        TypeKind.NonNull => $"{Of}!",
        _ => Name!,
    };
}

/// <summary>A field of an object, an argument of a field, or a value in an input object.</summary>
internal sealed class GraphField(string name, GraphType type, string? description = null)
{
    public string Name { get; } = name;

    public GraphType Type { get; } = type;

    public string? Description { get; } = description;

    public IReadOnlyList<GraphField> Arguments { get; init; } = [];

    public string? Deprecated { get; init; }

    public bool HasDefault { get; init; }

    public object? Default { get; init; }

    /// <summary>What the field stands for, where that is not simply the value with the same name.</summary>
    public FieldRole Role { get; init; }

    public bool IsRequired => Type.Kind == TypeKind.NonNull && !HasDefault;

    public GraphField? Argument(string argument)
    {
        foreach (var candidate in Arguments)
        {
            if (candidate.Name == argument)
            {
                return candidate;
            }
        }
        return null;
    }
}

internal enum FieldRole
{
    Value,
    /// <summary>Starts a search for a content type.</summary>
    Search,
    SearchableText,
    TextFacet,
    NumberFacet,
    DateFacet,
    Autocomplete,
}

internal sealed record GraphDirective(string Name, string? Description, IReadOnlyList<string> Locations, IReadOnlyList<GraphField> Arguments);

/// <summary>Everything that can be asked for.</summary>
internal sealed class GraphSchema(GraphType query, IReadOnlyDictionary<string, GraphType> types, IReadOnlyList<GraphDirective> directives, IReadOnlyDictionary<string, TypeModel> models)
{
    public GraphType Query { get; } = query;

    public IReadOnlyDictionary<string, GraphType> Types { get; } = types;

    public IReadOnlyList<GraphDirective> Directives { get; } = directives;

    public IReadOnlyDictionary<string, TypeModel> Models { get; } = models;

    /// <summary>Queries that have been read and checked against this schema.</summary>
    public Execution.QueryCache Queries { get; } = new();
}
