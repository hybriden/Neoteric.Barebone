using System.Globalization;
using System.Text.Json;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Execution;

/// <summary>Turns what a query or its variables say into values of the right type.</summary>
internal static class InputValues
{
    /// <summary>Reads the variables of an operation. Throws when one is missing or has the wrong type.</summary>
    public static IReadOnlyDictionary<string, object?> Variables(Operation operation, JsonElement given, GraphSchema schema)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var errors = new List<GraphError>();
        foreach (var variable in operation.Variables)
        {
            var type = Resolve(variable.Type, schema)!;
            if (given.ValueKind == JsonValueKind.Object && given.TryGetProperty(variable.Name, out var value))
            {
                try
                {
                    values[variable.Name] = FromJson(value, type, "");
                }
                catch (FormatException problem)
                {
                    errors.Add(new GraphError($"Variable \"${variable.Name}\" got invalid value {Shorten(value.GetRawText())}; {problem.Message}", GraphError.BadInput, [variable.Location]));
                }
            }
            else if (variable.Default is not null)
            {
                values[variable.Name] = FromLiteral(variable.Default, type, values);
            }
            else if (type.Kind == TypeKind.NonNull)
            {
                errors.Add(new GraphError($"Variable \"${variable.Name}\" of required type \"{type}\" was not provided.", GraphError.BadInput, [variable.Location]));
            }
        }
        return errors.Count == 0 ? values : throw new GraphQueryException(errors);
    }

    /// <summary>The values for a list of arguments, with defaults filled in. An argument whose variable was not given counts as not given itself.</summary>
    public static IReadOnlyDictionary<string, object?> Arguments(IReadOnlyList<GraphField> expected, IReadOnlyList<Argument> given, IReadOnlyDictionary<string, object?> variables)
    {
        if (expected.Count == 0)
        {
            return System.Collections.Frozen.FrozenDictionary<string, object?>.Empty;
        }
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var argument in given)
        {
            var field = expected.First(candidate => candidate.Name == argument.Name);
            if (argument.Value is VariableValue variable)
            {
                if (!variables.TryGetValue(variable.Name, out var value))
                {
                    if (field.IsRequired)
                    {
                        throw new GraphQueryException($"Argument \"{field.Name}\" of required type \"{field.Type}\" was provided the variable \"${variable.Name}\" which was not provided a runtime value.", GraphError.BadInput, argument.Location);
                    }
                    continue;
                }
                if (value is null && field.Type.Kind == TypeKind.NonNull)
                {
                    throw new GraphQueryException($"Argument \"{field.Name}\" of non-null type \"{field.Type}\" must not be null.", GraphError.BadInput, argument.Location);
                }
                values[field.Name] = AsList(value, field.Type);
                continue;
            }
            values[field.Name] = FromLiteral(argument.Value, field.Type, variables);
        }
        foreach (var field in expected)
        {
            if (field.HasDefault)
            {
                values.TryAdd(field.Name, field.Default);
            }
        }
        return values;
    }

    public static GraphType? Resolve(TypeNode node, GraphSchema schema) => node switch
    {
        NamedTypeNode named => schema.Types.GetValueOrDefault(named.Name),
        ListTypeNode list => Resolve(list.Of, schema)?.List(),
        RequiredTypeNode required => Resolve(required.Of, schema)?.Required(),
        _ => null,
    };

    /// <summary>What is wrong with a value written in the query, or null when nothing is.</summary>
    public static string? Problem(ValueNode node, GraphType type)
    {
        if (node is VariableValue)
        {
            return null;
        }
        if (type.Kind == TypeKind.NonNull)
        {
            return node is LiteralValue { Kind: LiteralKind.Null } ? $"Expected value of type \"{type}\", found null." : Problem(node, type.Of!);
        }
        if (node is LiteralValue { Kind: LiteralKind.Null })
        {
            return null;
        }
        if (type.Kind == TypeKind.List)
        {
            return node is ListValue list ? list.Items.Select(item => Problem(item, type.Of!)).FirstOrDefault(problem => problem is not null) : Problem(node, type.Of!);
        }
        if (type.Kind == TypeKind.InputObject)
        {
            if (node is not ObjectValue value)
            {
                return $"Expected value of type \"{type}\", found {Text(node)}.";
            }
            foreach (var field in value.Fields)
            {
                if (!type.Fields.TryGetValue(field.Name, out var known))
                {
                    return $"Field \"{field.Name}\" is not defined by type \"{type}\".{Suggestions.For(field.Name, type.Fields.Keys)}";
                }
                if (Problem(field.Value, known.Type) is { } problem)
                {
                    return problem;
                }
            }
            return null;
        }
        if (node is not LiteralValue literal)
        {
            return type.Name == "JSON" ? null : type.Kind == TypeKind.Enum ? $"Enum \"{type}\" cannot represent non-enum value: {Text(node)}." : $"{type} cannot represent value: {Text(node)}";
        }
        if (type.Kind == TypeKind.Enum)
        {
            return literal.Kind != LiteralKind.Enum ? $"Enum \"{type}\" cannot represent non-enum value: {Text(node)}.{Suggestions.For(literal.Value?.ToString() ?? "", type.Values, "the enum value ")}"
                : type.Values.Contains((string)literal.Value!) ? null
                : $"Value \"{literal.Value}\" does not exist in \"{type}\" enum.{Suggestions.For((string)literal.Value!, type.Values, "the enum value ")}";
        }
        return type.Name switch
        {
            "String" => literal.Kind == LiteralKind.String ? null : $"String cannot represent a non string value: {Text(node)}",
            "Int" => literal is { Kind: LiteralKind.Int, Value: long and >= int.MinValue and <= int.MaxValue } ? null
                : literal.Kind == LiteralKind.Int ? $"Int cannot represent non 32-bit signed integer value: {Text(node)}" : $"Int cannot represent non-integer value: {Text(node)}",
            "Float" => literal.Kind is LiteralKind.Int or LiteralKind.Float ? null : $"Float cannot represent non numeric value: {Text(node)}",
            "Boolean" or "Bool" => literal.Kind == LiteralKind.Boolean ? null : $"Boolean cannot represent a non boolean value: {Text(node)}",
            "Date" or "DateTime" => literal.Kind == LiteralKind.String && Date((string)literal.Value!) is not null ? null : $"{type} cannot represent an invalid date-time-string {literal.Value}.",
            _ => null,
        };
    }

    /// <summary>For the introspection of default values, and for error messages.</summary>
    public static string Text(ValueNode node) => node switch
    {
        VariableValue variable => "$" + variable.Name,
        LiteralValue { Kind: LiteralKind.String } literal => JsonSerializer.Serialize((string)literal.Value!, Json.Relaxed),
        LiteralValue { Kind: LiteralKind.Null } => "null",
        LiteralValue { Value: bool flag } => flag ? "true" : "false",
        LiteralValue literal => Convert.ToString(literal.Value, CultureInfo.InvariantCulture)!,
        ListValue list => $"[{string.Join(", ", list.Items.Select(Text))}]",
        ObjectValue value => $"{{{string.Join(", ", value.Fields.Select(field => $"{field.Name}: {Text(field.Value)}"))}}}",
        _ => "",
    };

    private static object? FromLiteral(ValueNode node, GraphType type, IReadOnlyDictionary<string, object?> variables)
    {
        type = type.Kind == TypeKind.NonNull ? type.Of! : type;
        switch (node)
        {
            case VariableValue variable:
                return variables.GetValueOrDefault(variable.Name);
            case LiteralValue { Kind: LiteralKind.Null }:
                return null;
            case ListValue list:
                var item = type.Of ?? type;
                return list.Items.Select(value => FromLiteral(value, item, variables)).ToList();
            case ObjectValue value when type.Kind != TypeKind.List:
                var fields = new OrderedDictionary<string, object?>(StringComparer.Ordinal);
                foreach (var field in value.Fields)
                {
                    if (field.Value is VariableValue inner && !variables.ContainsKey(inner.Name))
                    {
                        continue;
                    }
                    var known = type.Fields.GetValueOrDefault(field.Name)?.Type ?? type;
                    fields[field.Name] = field.Value is VariableValue ? AsList(FromLiteral(field.Value, known, variables), known) : FromLiteral(field.Value, known, variables);
                }
                return WithDefaults(fields, type);
        }
        if (type.Kind == TypeKind.List)
        {
            return new List<object?> { FromLiteral(node, type.Of!, variables) };
        }
        var literal = (LiteralValue)node;
        return type.Name switch
        {
            "Float" => Convert.ToDouble(literal.Value, CultureInfo.InvariantCulture),
            "Date" or "DateTime" => Date((string)literal.Value!),
            _ => literal.Value,
        };
    }

    private static object? FromJson(JsonElement value, GraphType type, string path)
    {
        if (type.Kind == TypeKind.NonNull)
        {
            return value.ValueKind == JsonValueKind.Null ? throw new FormatException($"Expected non-nullable type \"{type}\" not to be null{At(path)}.") : FromJson(value, type.Of!, path);
        }
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (type.Kind == TypeKind.List)
        {
            return value.ValueKind == JsonValueKind.Array
                ? [.. value.EnumerateArray().Select((item, i) => FromJson(item, type.Of!, $"{path}[{i}]"))]
                : (List<object?>)[FromJson(value, type.Of!, path)];
        }
        if (type.Kind == TypeKind.InputObject)
        {
            if (value.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException($"Expected type \"{type}\" to be an object{At(path)}.");
            }
            var fields = new OrderedDictionary<string, object?>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                fields[property.Name] = type.Fields.TryGetValue(property.Name, out var field)
                    ? FromJson(property.Value, field.Type, path.Length == 0 ? "." + property.Name : $"{path}.{property.Name}")
                    : throw new FormatException($"Field \"{property.Name}\" is not defined by type \"{type}\"{At(path)}.{Suggestions.For(property.Name, type.Fields.Keys)}");
            }
            return WithDefaults(fields, type);
        }
        if (type.Kind == TypeKind.Enum)
        {
            return value.ValueKind == JsonValueKind.String && type.Values.Contains(value.GetString()!) ? value.GetString()
                : throw new FormatException(value.ValueKind == JsonValueKind.String
                    ? $"Value {value.GetRawText()} does not exist in \"{type}\" enum{At(path)}.{Suggestions.For(value.GetString()!, type.Values, "the enum value ")}"
                    : $"Enum \"{type}\" cannot represent non-string value: {value.GetRawText()}{At(path)}.");
        }
        return type.Name switch
        {
            "String" when value.ValueKind == JsonValueKind.String => value.GetString(),
            "String" => throw new FormatException($"String cannot represent a non string value: {value.GetRawText()}{At(path)}"),
            "Int" when value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsInteger(number) && number is >= int.MinValue and <= int.MaxValue => (long)number,
            "Int" => throw new FormatException($"Int cannot represent non-integer value: {value.GetRawText()}{At(path)}"),
            "Float" when value.ValueKind == JsonValueKind.Number => value.GetDouble(),
            "Float" => throw new FormatException($"Float cannot represent non numeric value: {value.GetRawText()}{At(path)}"),
            "Boolean" or "Bool" when value.ValueKind is JsonValueKind.True or JsonValueKind.False => value.GetBoolean(),
            "Boolean" or "Bool" => throw new FormatException($"Boolean cannot represent a non boolean value: {value.GetRawText()}{At(path)}"),
            "Date" or "DateTime" when value.ValueKind == JsonValueKind.String && Date(value.GetString()!) is { } date => date,
            "Date" or "DateTime" => throw new FormatException($"{type} cannot represent an invalid date-time-string {value.GetRawText()}{At(path)}."),
            _ => value.GetRawText(),
        };
    }

    private static OrderedDictionary<string, object?> WithDefaults(OrderedDictionary<string, object?> fields, GraphType type)
    {
        foreach (var field in type.Fields.Values)
        {
            if (field.HasDefault)
            {
                fields.TryAdd(field.Name, field.Default);
            }
        }
        return fields;
    }

    /// <summary>A variable may hold a single value where a list is expected.</summary>
    private static object? AsList(object? value, GraphType type) =>
        value is not null and not IReadOnlyList<object?> && (type.Kind == TypeKind.List || type.Of?.Kind == TypeKind.List) ? new List<object?> { value } : value;

    private static DateTime? Date(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date.UtcDateTime : null;

    private static string At(string path) => path.Length == 0 ? "" : $" at \"value{path}\"";

    private static string Shorten(string text) => text.Length <= 200 ? text : text[..200] + "…";
}

internal static class Json
{
    /// <summary>For text that is never put straight into a web page, so there is no need to escape more than JSON asks for.</summary>
    public static JsonSerializerOptions Relaxed { get; } = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}

internal static class Suggestions
{
    public static string For(string wrong, IEnumerable<string> known, string kind = "")
    {
        if (wrong.Length > 100)
        {
            return "";
        }
        var threshold = (wrong.Length * 0.4) + 1;
        var close = known.Select(name => (Name: name, Distance: Distance(wrong, name))).Where(pair => pair.Distance <= threshold).OrderBy(pair => pair.Distance).ThenBy(pair => pair.Name, StringComparer.Ordinal).Take(5).Select(pair => $"\"{pair.Name}\"").ToList();
        return close.Count switch
        {
            0 => "",
            1 => $" Did you mean {kind}{close[0]}?",
            2 => $" Did you mean {kind}{close[0]} or {close[1]}?",
            _ => $" Did you mean {kind}{string.Join(", ", close[..^1])}, or {close[^1]}?",
        };
    }

    private static int Distance(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return a == b ? 0 : 1;
        }
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0]++;
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, corner + (char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1));
                corner = above;
            }
        }
        return row[b.Length];
    }
}
