namespace Neoteric.Barebone.TypeScript;

/// <summary>What the value of a property looks like in Optimizely Graph, in the words of neoteric-barebone-react/graph.</summary>
/// <param name="Kind">The kind of value, with <c>[]</c> at the end for a list.</param>
/// <param name="Detail">What else there is to know about it, in TypeScript.</param>
internal sealed record GraphShape(string Kind, string? Detail = null)
{
    public GraphShape? ToList() => Kind is "area" or "composition" || Kind.EndsWith("[]", StringComparison.Ordinal) ? null : this with { Kind = Kind + "[]" };
}
