namespace Neoteric.Barebone.Graph.Schema;

/// <summary>What a content type, or a type used inside content, looks like before it is turned into GraphQL types.</summary>
/// <param name="Name">The name in Graph.</param>
/// <param name="IsContent">Can be queried on its own, as opposed to only being part of something else.</param>
/// <param name="IsAbstract">Others build on it, so it gets an interface as well.</param>
/// <param name="Parents">The abstract types it builds on.</param>
/// <param name="Properties">Its own properties, without those of the parents.</param>
internal sealed record TypeModel(string Name, bool IsContent, bool IsAbstract, IReadOnlyList<string> Parents, IReadOnlyList<PropertyModel> Properties)
{
    /// <summary>The name of the interface an abstract type gets: <c>_Page</c> becomes <c>_IPage</c>, and <c>Teaser</c> becomes <c>ITeaser</c>.</summary>
    public string InterfaceName => Name.StartsWith('_') ? "_I" + Name[1..] : "I" + Name;
}

/// <param name="Name">The name in Graph.</param>
/// <param name="Type">A scalar, or the name of a type or interface.</param>
/// <param name="IsList">Holds any number of values.</param>
/// <param name="Indexing">What the property can be used for besides being read.</param>
internal sealed record PropertyModel(string Name, string Type, bool IsList = false, Indexing Indexing = Indexing.Queryable);

internal enum Indexing
{
    /// <summary>Can be read, but not filtered on.</summary>
    ReadOnly,

    /// <summary>Can be read, filtered on, sorted by and counted.</summary>
    Queryable,

    /// <summary>All that, and part of the full-text search.</summary>
    Searchable,
}
