namespace Neoteric.Barebone.Graph.Language;

/// <summary>Where something is in the query text. Both start at one.</summary>
internal readonly record struct Location(int Line, int Column);

internal sealed record QueryDocument(IReadOnlyList<Operation> Operations, IReadOnlyDictionary<string, Fragment> Fragments, string Text);

internal enum OperationKind { Query, Mutation, Subscription }

internal sealed record Operation(OperationKind Kind, string? Name, IReadOnlyList<Variable> Variables, IReadOnlyList<DirectiveUse> Directives, SelectionSet Selections, Location Location);

internal sealed record Variable(string Name, TypeNode Type, ValueNode? Default, Location Location);

internal sealed record Fragment(string Name, string On, IReadOnlyList<DirectiveUse> Directives, SelectionSet Selections, Location Location);

internal sealed record DirectiveUse(string Name, IReadOnlyList<Argument> Arguments, Location Location);

internal sealed record Argument(string Name, ValueNode Value, Location Location);

internal sealed record SelectionSet(IReadOnlyList<Selection> Items);

internal abstract record Selection(IReadOnlyList<DirectiveUse> Directives, Location Location);

internal sealed record FieldSelection(string? Alias, string Name, IReadOnlyList<Argument> Arguments, IReadOnlyList<DirectiveUse> Directives, SelectionSet? Selections, Location Location)
    : Selection(Directives, Location)
{
    public string Key => Alias ?? Name;
}

internal sealed record FragmentSpread(string Name, IReadOnlyList<DirectiveUse> Directives, Location Location) : Selection(Directives, Location);

internal sealed record InlineFragment(string? On, IReadOnlyList<DirectiveUse> Directives, SelectionSet Selections, Location Location) : Selection(Directives, Location);

/// <summary>A type as written in a query: a name, optionally in lists and with exclamation marks.</summary>
internal abstract record TypeNode;

internal sealed record NamedTypeNode(string Name) : TypeNode
{
    public override string ToString() => Name;
}

internal sealed record ListTypeNode(TypeNode Of) : TypeNode
{
    public override string ToString() => $"[{Of}]";
}

internal sealed record RequiredTypeNode(TypeNode Of) : TypeNode
{
    public override string ToString() => $"{Of}!";
}

internal abstract record ValueNode(Location Location);

internal sealed record VariableValue(string Name, Location Location) : ValueNode(Location);

/// <summary>A string, number, boolean, null or enum name written in the query.</summary>
internal sealed record LiteralValue(LiteralKind Kind, object? Value, Location Location) : ValueNode(Location);

internal enum LiteralKind { String, Int, Float, Boolean, Null, Enum }

internal sealed record ListValue(IReadOnlyList<ValueNode> Items, Location Location) : ValueNode(Location);

internal sealed record ObjectValue(IReadOnlyList<Argument> Fields, Location Location) : ValueNode(Location);
