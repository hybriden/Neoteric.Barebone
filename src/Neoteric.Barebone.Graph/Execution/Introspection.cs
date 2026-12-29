using System.Globalization;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Execution;

/// <summary>Describes the schema, for editors, code generators and other tools.</summary>
internal static class Introspection
{
    public static object? Answer(object subject, string field, IReadOnlyDictionary<string, object?> arguments, GraphSchema schema) => subject switch
    {
        GraphSchema => field switch
        {
            "types" => schema.Types.Values.OrderBy(type => type.Name, StringComparer.Ordinal),
            "queryType" => schema.Query,
            "directives" => schema.Directives,
            _ => null,
        },
        GraphType type => Type(type, field, arguments.GetValueOrDefault("includeDeprecated") is true),
        GraphField part => field switch
        {
            "name" => part.Name,
            "description" => part.Description,
            "args" => part.Arguments,
            "type" => part.Type,
            "defaultValue" => part.HasDefault ? Default(part) : null,
            "isDeprecated" => part.Deprecated is not null,
            "deprecationReason" => part.Deprecated,
            _ => null,
        },
        GraphDirective directive => field switch
        {
            "name" => directive.Name,
            "description" => directive.Description,
            "locations" => directive.Locations,
            "args" => directive.Arguments,
            "isRepeatable" => false,
            _ => null,
        },
        // The value of an enum is only its name.
        EnumValue value => field switch
        {
            "name" => value.Name,
            "isDeprecated" => false,
            _ => null,
        },
        _ => null,
    };

    private static object? Type(GraphType type, string field, bool includeDeprecated) => field switch
    {
        "kind" => type.Kind switch
        {
            TypeKind.InputObject => "INPUT_OBJECT",
            TypeKind.NonNull => "NON_NULL",
            _ => type.Kind.ToString().ToUpperInvariant(),
        },
        "name" => type.Name,
        "description" => type.Description,
        "fields" => type.IsComposite ? type.Fields.Values.Where(part => includeDeprecated || part.Deprecated is null) : null,
        "inputFields" => type.Kind == TypeKind.InputObject ? type.Fields.Values : null,
        "interfaces" => type.IsComposite ? type.Interfaces : null,
        "possibleTypes" => type.Kind == TypeKind.Interface ? type.PossibleTypes : null,
        "enumValues" => type.Kind == TypeKind.Enum ? type.Values.Select(value => new EnumValue(value)) : null,
        "ofType" => type.Of,
        "isOneOf" => type.Kind == TypeKind.InputObject ? false : null,
        _ => null,
    };

    private static string Default(GraphField field) => field.Default switch
    {
        bool flag => flag ? "true" : "false",
        string text when field.Type.Named.Kind != TypeKind.Enum => $"\"{text}\"",
        var value => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "null",
    };

    private sealed record EnumValue(string Name);
}
