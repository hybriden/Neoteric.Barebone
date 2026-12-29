using System.Text.RegularExpressions;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.SpecializedProperties;
using EPiServer.VisualBuilder;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Cms;

/// <summary>A content type of the site, together with the properties that are part of Graph.</summary>
internal sealed record MappedType(ContentType ContentType, IReadOnlyList<string> Types, IReadOnlyList<MappedProperty> Properties, IReadOnlyList<ComputedField> Fields);

/// <param name="Definition">The property in the CMS.</param>
/// <param name="Model">The property in Graph.</param>
internal sealed record MappedProperty(PropertyDefinition Definition, PropertyModel Model);

/// <summary>All content types that are part of Graph.</summary>
internal sealed class TypeMap(IReadOnlyDictionary<int, MappedType> byId, IReadOnlyList<TypeModel> models)
{
    public IReadOnlyList<TypeModel> Models { get; } = models;

    private readonly Dictionary<string, MappedType> _byName = byId.Values.ToDictionary(type => type.ContentType.Name, StringComparer.OrdinalIgnoreCase);

    public MappedType? Find(int contentTypeId) => byId.GetValueOrDefault(contentTypeId);

    public MappedType? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The type of a block, which can be one without a place of its own in the CMS.</summary>
    public MappedType? Find(IContentData content) => content switch
    {
        IContent item => Find(item.ContentTypeID),
        ContentData data => Find(data.ContentTypeID),
        _ => null,
    };
}

/// <summary>Reads the content types of the site.</summary>
internal sealed partial class TypeReader(IContentTypeRepository contentTypes, ContentRules rules, ILogger<TypeReader> logger)
{
    private const string BlockSuffix = "Property";

    private static readonly string[] GeneratedSuffixes = ["Output", "WhereInput", "OrderByInput", "Facet", "Autocomplete", BlockSuffix];

    /// <summary>The root, the trash, the asset folders and the catalog root are the CMS's own business.</summary>
    private static readonly HashSet<Guid> Hidden =
    [
        new("3fa7d9e7-877b-11d3-827c-00a024cacfcb"), new("4eea90cd-4210-4115-a399-6d6915554e10"), new("e9ab78a3-1bbf-48ef-a8d4-1c1f98e80d91"), new("c57885b5-c74c-4467-9ebf-4e56764dcb75"),
    ];

    /// <summary>What visual builder stores for itself. The composition shows it in a readable form.</summary>
    private static readonly HashSet<string> LayoutProperties = new(StringComparer.OrdinalIgnoreCase) { "Layout", "UnstructuredData" };

    [GeneratedRegex("^[_A-Za-z][_0-9A-Za-z]*$")]
    private static partial Regex ValidName { get; }

    public TypeMap Read()
    {
        var included = contentTypes.List().Where(IsIncluded).ToList();
        var names = included.Select(type => type.Name).ToHashSet(StringComparer.Ordinal);
        // "ArticleOutput" cannot be the name of a content type when there is one called "Article" as well.
        foreach (var clash in included.Where(type => GeneratedSuffixes.Any(suffix => type.Name.EndsWith(suffix, StringComparison.Ordinal) && names.Contains(type.Name[..^suffix.Length]))).ToList())
        {
            LogClash(clash.Name);
            included.Remove(clash);
            names.Remove(clash.Name);
        }

        var byId = new Dictionary<int, MappedType>();
        var models = new List<TypeModel>();
        foreach (var type in included)
        {
            var properties = Properties(type, names).ToList();
            var contracts = type.Contracts.Select(contract => contract.Name).Where(names.Contains).ToList();
            var fields = rules.FieldsOf(type);
            byId[type.ID] = new MappedType(type, [type.Name, .. contracts, .. BaseTypes.Of(type)], properties, fields);

            models.AddRange(fields.Select(field => field.Object?.Model).OfType<TypeModel>().Where(model => names.Add(model.Name)));
            List<PropertyModel> own = [.. properties.Select(property => property.Model), .. fields.Select(field => field.Model)];
            models.Add(new TypeModel(type.Name, true, type.IsContract, [.. contracts, BaseTypes.Of(type)[0]], own));
            if (type.Base == ContentTypeBase.Block || type.Base == VisualBuilderContentTypeBase.Section)
            {
                models.Add(new TypeModel(type.Name + BlockSuffix, false, false, [], own));
            }
        }
        return new TypeMap(byId, models);
    }

    private bool IsIncluded(ContentType type)
    {
        if (Hidden.Contains(type.GUID) || type.Source is "graph" or "globalcontract" || rules.Excludes(type))
        {
            return false;
        }
        if (SystemTypes.Reserved.Contains(type.Name) || SystemTypes.Reserved.Contains("_" + type.Name) && type.Name.StartsWith('_') || !ValidName.IsMatch(type.Name) || type.Name.StartsWith("__", StringComparison.Ordinal))
        {
            LogName(type.Name);
            return false;
        }
        return true;
    }

    private static IEnumerable<MappedProperty> Properties(ContentType type, HashSet<string> names)
    {
        foreach (var definition in type.PropertyDefinitions)
        {
            if (definition.IndexingType == IndexingType.Disabled || definition.Type.DataType == PropertyDataType.Category || !ValidName.IsMatch(definition.Name) || definition.Name.StartsWith('_')
                || LayoutProperties.Contains(definition.Name) && (type.Base == VisualBuilderContentTypeBase.Experience || type.Base == VisualBuilderContentTypeBase.Section))
            {
                continue;
            }
            if (Map(definition, names) is var (name, isList, isComponent))
            {
                var indexing = definition.IndexingType switch
                {
                    IndexingType.Searchable when !isComponent => Indexing.Searchable,
                    _ when name == "JSON" => Indexing.ReadOnly,
                    IndexingType.Default when !isComponent => Indexing.ReadOnly,
                    _ => Indexing.Queryable,
                };
                yield return new MappedProperty(definition, new PropertyModel(definition.Name, name, isList, indexing));
            }
        }
    }

    /// <summary>The type a property has in Graph. Null for a block whose type is not part of it.</summary>
    private static (string Name, bool IsList, bool IsComponent)? Map(PropertyDefinition definition, HashSet<string> names)
    {
        var type = definition.Type.DefinitionType;
        var isList = definition.Kind == PropertyDefinitionKind.List;
        if (Is<PropertyContentReferenceList>())
        {
            return ("ContentReference", true, true);
        }
        if (Is<PropertyStringList>() || Is<PropertyCheckBoxList>() || Is<PropertyAppSettingsMultiple>())
        {
            return ("String", true, false);
        }
        if (Is<PropertyIntegerList>())
        {
            return ("Int", true, false);
        }
        if (Is<PropertyDateList>())
        {
            return ("DateTime", true, false);
        }
        if (Is<PropertyDoubleList>())
        {
            return ("Float", true, false);
        }
        if (Is<PropertyLinkCollection>())
        {
            return ("Link", true, true);
        }
        if (Is<PropertyContentArea>())
        {
            return ("_IContent", true, true);
        }
        if (Is<PropertyContentAreaItem>())
        {
            return ("_IContent", isList, true);
        }
        if (Is<PropertyLinkItem>())
        {
            return ("Link", isList, true);
        }
        if (Is<PropertyUrl>())
        {
            return ("ContentUrl", isList, true);
        }
        if (Is<PropertyXhtmlString>())
        {
            return (definition.IndexingType == IndexingType.Searchable ? "SearchableRichText" : "RichText", isList, true);
        }
        return definition.Type.DataType switch
        {
            PropertyDataType.Block => definition.ItemTypeReference is { Name: { } block } && names.Contains(block) ? (block + BlockSuffix, isList, true) : null,
            PropertyDataType.Boolean => ("Boolean", isList, false),
            PropertyDataType.Number => ("Int", isList, false),
            PropertyDataType.FloatNumber => ("Float", isList, false),
            PropertyDataType.Date => ("DateTime", isList, false),
            PropertyDataType.PageReference or PropertyDataType.ContentReference => ("ContentReference", isList, true),
            PropertyDataType.LinkCollection => ("Link", true, true),
            PropertyDataType.Json => ("JSON", isList, false),
            _ => ("String", isList, false),
        };

        bool Is<T>() => typeof(T).IsAssignableFrom(type);
    }

    [LoggerMessage(LogLevel.Warning, "The content type '{Name}' is left out of Graph, because Graph does not allow that name.")]
    private partial void LogName(string name);

    [LoggerMessage(LogLevel.Warning, "The content type '{Name}' is left out of Graph, because Graph makes a type with that name for another content type.")]
    private partial void LogClash(string name);
}

/// <summary>The types Graph itself has, for each kind of content.</summary>
internal static class BaseTypes
{
    private static readonly string[] Content = [SystemTypes.Content, SystemTypes.ChangesetItem, SystemTypes.Item];
    private static readonly string[] Page = [SystemTypes.Page, .. Content];
    private static readonly string[] Component = [SystemTypes.Component, .. Content];
    private static readonly string[] Media = [SystemTypes.Media, SystemTypes.Content, SystemTypes.ChangesetItem, SystemTypes.AssetItem, SystemTypes.Item];

    private static readonly Dictionary<ContentTypeBase, string[]> ByBase = new()
    {
        [ContentTypeBase.Page] = Page,
        [ContentTypeBase.Block] = Component,
        [ContentTypeBase.Folder] = [SystemTypes.Folder, .. Content],
        [ContentTypeBase.Media] = Media,
        [ContentTypeBase.Image] = [SystemTypes.Image, SystemTypes.Media, SystemTypes.Content, SystemTypes.ChangesetItem, SystemTypes.ImageItem, SystemTypes.AssetItem, SystemTypes.Item],
        [ContentTypeBase.Video] = [SystemTypes.Video, .. Media],
        [VisualBuilderContentTypeBase.Experience] = [SystemTypes.Experience, .. Page],
        [VisualBuilderContentTypeBase.Section] = [SystemTypes.Section, .. Component],
    };

    public static IReadOnlyList<string> Of(ContentType type) => ByBase.GetValueOrDefault(type.Base, Content);
}
