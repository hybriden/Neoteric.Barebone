using System.Reflection;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.DataAnnotations;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Cms;

/// <summary>A field that is worked out from the content, instead of being a property in the CMS.</summary>
/// <param name="Model">The field in Graph.</param>
/// <param name="Content">Everything that is one of these has the field.</param>
/// <param name="Value">Works out the value.</param>
/// <param name="Object">What the value consists of, when it is an object or a list of them.</param>
internal sealed record ComputedField(PropertyModel Model, Type Content, Func<IContentData, object?> Value, ComputedObject? Object)
{
    public static ComputedField Create(string name, Type value, Indexing indexing, Type content, Func<IContentData, object?> getValue)
    {
        var (item, isList) = ItemOf(value);
        if (Scalar(item, indexing) is { } scalar)
        {
            return new ComputedField(Describe(name, scalar, isList, indexing), content, getValue, null);
        }
        return item is { IsClass: true, IsAbstract: false } && !typeof(IContentData).IsAssignableFrom(item) && ComputedObject.Of(item) is { } parts
            ? new ComputedField(new PropertyModel(name, parts.Model.Name, isList), content, getValue, parts)
            : throw new ArgumentException($"The field \"{name}\" cannot be {value.Name}. A field in Graph can be text, rich text, a number, true or false, a date, an object with those, or a list.");
    }

    internal static PropertyModel Describe(string name, string type, bool isList, Indexing indexing) => new(name, type, isList, type switch
    {
        // Rich text says with its type whether it can be searched.
        "RichText" or "SearchableRichText" => Indexing.Queryable,
        "String" => indexing,
        _ => indexing == Indexing.Searchable ? Indexing.Queryable : indexing,
    });

    internal static (Type Item, bool IsList) ItemOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        var item = type == typeof(string) || type == typeof(XhtmlString) ? null
            : type.GetInterfaces().Append(type).FirstOrDefault(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
        return item is null ? (type, false) : (Nullable.GetUnderlyingType(item) ?? item, true);
    }

    internal static string? Scalar(Type type, Indexing indexing) => type switch
    {
        _ when type == typeof(string) => "String",
        _ when type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) => "Int",
        _ when type == typeof(double) || type == typeof(float) || type == typeof(decimal) => "Float",
        _ when type == typeof(bool) => "Boolean",
        _ when type == typeof(DateTime) || type == typeof(DateTimeOffset) => "DateTime",
        _ when type == typeof(XhtmlString) => indexing == Indexing.Searchable ? "SearchableRichText" : "RichText",
        _ => null,
    };
}

/// <summary>A class of the site that is the value of a <see cref="ComputedField"/>.</summary>
internal sealed record ComputedObject(TypeModel Model, IReadOnlyList<PropertyInfo> Properties)
{
    /// <summary>Null when one of its properties cannot be part of Graph.</summary>
    public static ComputedObject? Of(Type type)
    {
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.CanRead && property.GetIndexParameters().Length == 0).ToList();
        var models = new List<PropertyModel>();
        foreach (var property in properties)
        {
            var (item, isList) = ComputedField.ItemOf(property.PropertyType);
            var indexing = IndexingOf(property.GetCustomAttribute<IndexingTypeAttribute>()?.IndexingType ?? IndexingType.Default);
            if (ComputedField.Scalar(item, indexing) is not { } scalar)
            {
                return null;
            }
            models.Add(ComputedField.Describe(property.Name, scalar, isList, indexing));
        }
        return models.Count == 0 ? null : new ComputedObject(new TypeModel(type.Name, false, false, [], models), properties);
    }

    public static Indexing IndexingOf(IndexingType type) => type switch
    {
        IndexingType.Searchable => Indexing.Searchable,
        IndexingType.Queryable => Indexing.Queryable,
        _ => Indexing.ReadOnly,
    };
}
