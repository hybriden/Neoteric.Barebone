using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using EPiServer.Core;
using EPiServer.DataAnnotations;
using Neoteric.Barebone.Contracts;

namespace Neoteric.Barebone.TypeScript;

/// <summary>
/// Compares the props of each content type with what Optimizely Graph has of it. A front end of its own can make the first from the
/// second, except for what only the C# code knows.
/// </summary>
/// <param name="contracts">The contracts of the site.</param>
/// <param name="plain">The same, without the site's own converters.</param>
/// <param name="scan">What there is in the site.</param>
internal sealed class GraphMap(PropsContracts contracts, PropsContracts plain, AssemblyScan scan)
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>A property as Graph has it.</summary>
    /// <param name="Name">The name of the prop.</param>
    /// <param name="StoredName">The name in the CMS, which is also the one in Graph.</param>
    /// <param name="Shape">What it looks like in Graph.</param>
    /// <param name="Converter">What it becomes without any code of the site's own.</param>
    /// <param name="Nullable">Whether it is null when nobody has filled it in, rather than a default value.</param>
    private sealed record Field(string Name, string StoredName, GraphShape Shape, PropsConverter Converter, bool Nullable);

    /// <param name="Component">The component that needs them.</param>
    /// <param name="Type">The content type.</param>
    /// <param name="Members">The props that Graph does not have. Null when a model replaces them all.</param>
    /// <param name="Model">The model of the teaser, if that is what they are for.</param>
    internal sealed record Gap(string Component, Type Type, IReadOnlyList<string>? Members, Type? Model);

    /// <summary>What a front end that gets its content from Graph has to make by itself for a content type.</summary>
    public IEnumerable<Gap> Gaps(Type type)
    {
        if (!IsContentType(type))
            yield break;

        var contract = contracts.Get(type);
        var missing = Missing(contract, contract.AllMembers);
        if (missing.Count > 0)
            yield return new(contract.Component, type, missing, null);

        if (contract.Teaser is not { } teaser)
            yield break;

        if (teaser.Model is { } model)
            yield return new(teaser.Component, type, null, model.Type);
        else if (Missing(contract, teaser.AllMembers) is { Count: > 0 } missingInTeaser)
            yield return new(teaser.Component, type, missingInTeaser, null);
    }

    public void Append(StringBuilder output, TypeScriptTypes types, bool omitNulls)
    {
        var contentTypes = ContentTypes();

        // Several types can have the same component, and then its function gets any of those that need it.
        var gaps = contentTypes.SelectMany(Gaps).ToLookup(gap => gap.Component);

        output.Append("\n/** What Graph has of the content types in `FromCode`, by the names of the props. */\nexport interface FromGraph {\n");
        foreach (var type in gaps.SelectMany(gap => gap).Select(gap => gap.Type).Distinct())
            AppendContent(output, type, types, omitNulls);

        output.Append("}\n\n/** What only the C# code knows, by the component that needs it: the content to go by, and the props to make from it. */\nexport interface FromCode {\n");
        foreach (var gap in gaps)
        {
            var content = gap.Select(gap => $"FromGraph[{Quote(types.Declare(gap.Type))}]").Distinct();
            var props = gap.Select(gap => PropsOf(gap, types)).Distinct();
            output.Append(Invariant, $"    {Name(gap.Key)}: {{\n        content: {string.Join(" | ", content)};\n        props: {string.Join(" | ", props)};\n    }};\n");
        }

        if (scan.ContextType is not null)
            output.Append("    PageContext: {\n        content: { url: string | null; locale: string };\n        props: PageContext;\n    };\n");

        output.Append("}\n\n/** Where the props are in Optimizely Graph. */\nexport const contentMap = {\n");
        output.Append(Invariant, $"    omitNulls: {(omitNulls ? "true" : "false")},\n    types: {{\n");
        foreach (var type in contentTypes.DistinctBy(type => type.Name))
            AppendType(output, type);

        output.Append("    },\n} as const satisfies ContentMap;\n");
    }

    /// <summary>What the site has, along with the blocks in them that come from somewhere else.</summary>
    private List<Type> ContentTypes()
    {
        var found = scan.ContentTypes.FindAll(IsContentType);
        var known = found.ToHashSet();

        // Grows along the way, as those blocks can have others in them.
        for (var i = 0; i < found.Count; i++)
            found.AddRange(FieldsOf(contracts.Get(found[i])).Select(field => field.Shape.Block).OfType<Type>().Where(known.Add));

        return found;
    }

    /// <summary>Whether the CMS knows it, and with that Graph. It does not look for the attribute on a base class either.</summary>
    private static bool IsContentType(Type type) => type.IsDefined(typeof(ContentTypeAttribute), inherit: false);

    private void AppendType(StringBuilder output, Type type)
    {
        var contract = contracts.Get(type);
        output.Append(Invariant, $"        {Name(type.Name)}: {{\n            kind: {Quote(KindOf(type))},\n            component: {Quote(contract.Component)},\n");
        if (contract.Teaser is { } teaser)
            output.Append(Invariant, $"            teaser: {Quote(teaser.Component)},\n");

        AppendCode("code", contract.Model is not null, contract.AllMembers);
        AppendCode("teaserCode", contract.Teaser?.Model is not null, contract.Teaser?.AllMembers ?? []);

        output.Append("            fields: {\n");
        foreach (var field in FieldsOf(contract))
            output.Append(Invariant, $"                {Name(field.Name)}: [{Quote(field.StoredName)}, {Quote(field.Shape.Kind + (field.Nullable ? "" : "!"))}{(field.Shape.Detail is { } detail ? $", {detail}" : "")}],\n");

        output.Append("            },\n        },\n");

        void AppendCode(string name, bool all, IEnumerable<PropsMember> members)
        {
            if (all || Missing(contract, members).Count > 0)
                output.Append(Invariant, $"            {name}: {(all ? "\"all\"" : "\"some\"")},\n");
        }
    }

    private List<Field> FieldsOf(PropsContract contract) =>
    [
        .. from stored in contract.Stored
           where IsInGraph(stored.Property)
           let converter = plain.GetConverter(stored.Property.PropertyType)
           let shape = converter?.GraphShape
           where shape is not null && (shape.Block is null || IsContentType(shape.Block))
           select new Field(stored.Name, stored.Property.Name, shape, converter!, IsNullable(stored.Property.PropertyType, converter!))
    ];

    private List<string> Missing(PropsContract contract, IEnumerable<PropsMember> members)
    {
        var fields = FieldsOf(contract).ToDictionary(field => field.StoredName, field => field.Shape.Kind);
        return [.. members.Where(member => !member.IsStandard && !(member.StoredName is { } stored && member.Converter.GraphShape is { } shape && fields.GetValueOrDefault(stored) == shape.Kind)).Select(member => member.Name)];
    }

    /// <summary>What there is to go by: the properties by the names they have as props, and what the CMS knows about every item.</summary>
    private void AppendContent(StringBuilder output, Type type, TypeScriptTypes types, bool omitNulls)
    {
        var contract = contracts.Get(type);
        output.Append(Invariant, $"    {Name(types.Declare(type))}: {{\n");
        foreach (var field in FieldsOf(contract))
            AppendProp(field.Name, field.Converter, field.Nullable);

        foreach (var member in contract.AllMembers.Where(member => member.IsStandard))
            AppendProp(member.Name, member.Converter, member.Nullable);

        output.Append("    };\n");

        void AppendProp(string name, PropsConverter converter, bool nullable) =>
            output.Append(Invariant, $"        {Name(name)}{(nullable && omitNulls ? "?" : "")}: {converter.TypeScript(types)}{(nullable && !omitNulls ? " | null" : "")};\n");
    }

    private static bool IsNullable(Type type, PropsConverter converter) =>
        !converter.HidesNull && !typeof(BlockData).IsAssignableFrom(type) && (!type.IsValueType || System.Nullable.GetUnderlyingType(type) is not null);

    private static string PropsOf(Gap gap, TypeScriptTypes types) => gap.Members is null
        ? types.Of(gap.Model!)
        : $"Pick<{types.Declare(gap.Type)}, {string.Join(" | ", gap.Members.Select(Quote))}>";

    private static string KindOf(Type type) =>
#if CMS13
        typeof(EPiServer.VisualBuilder.ExperienceData).IsAssignableFrom(type) ? "experience" :
        typeof(EPiServer.VisualBuilder.SectionData).IsAssignableFrom(type) ? "section" :
#endif
        typeof(PageData).IsAssignableFrom(type) ? "page" : typeof(BlockData).IsAssignableFrom(type) ? "block" : typeof(ImageData).IsAssignableFrom(type) ? "image" : typeof(VideoData).IsAssignableFrom(type) ? "video" : typeof(IContentMedia).IsAssignableFrom(type) ? "media" : "other";

    private static bool IsInGraph(PropertyInfo property) =>
#if CMS13
        property.GetCustomAttribute<IndexingTypeAttribute>() is not { IndexingType: EPiServer.DataAbstraction.IndexingType.Disabled };
#else
        !property.Name.StartsWith('_');
#endif

    private static string Name(string name) => TypeScriptGenerator.PropertyName(name);

    private static string Quote(string value) => JsonSerializer.Serialize(value);
}
