using System.Collections.Frozen;

namespace Neoteric.Barebone.Graph.Schema;

/// <summary>Expands <see cref="TypeModel"/>s into the complete GraphQL schema: the types themselves, and the results, filters, sorting, facets and suggestions of each.</summary>
internal sealed class SchemaBuilder
{
    private readonly Dictionary<string, GraphType> _types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeModel> _models;
    private readonly Dictionary<string, TypeModel> _byInterface;
    private readonly GraphType _string, _int, _float, _boolean, _json, _bool, _date;
    private readonly GraphType _orderBy, _queryRef, _highlight, _data, _variation, _pinned, _locales;

    private SchemaBuilder(IEnumerable<TypeModel> models, IEnumerable<string> languages)
    {
        _models = models.ToDictionary(model => model.Name, StringComparer.Ordinal);
        _byInterface = _models.Values.Where(model => model.IsAbstract).ToDictionary(model => model.InterfaceName, StringComparer.Ordinal);

        _string = Scalar("String", "Text.");
        _int = Scalar("Int", "A whole number of up to 32 bits.");
        _float = Scalar("Float", "A number with decimals.");
        _boolean = Scalar("Boolean", "True or false.");
        _json = Scalar("JSON", "Any JSON value.");
        _bool = Scalar("Bool", "True or false.");
        _date = Scalar("Date", "A point in time, as ISO 8601.");
        Scalar("DateTime", "A point in time, as ISO 8601.");

        _orderBy = Enum("OrderBy", "ASC", "DESC");
        _locales = Enum("Locales", ["ALL", "NEUTRAL", .. languages.Select(LocaleName).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
        _queryRef = Add(new GraphType(TypeKind.Object, "QueryRef"));
        _data = Add(new GraphType(TypeKind.Interface, "IData"));
        _highlight = Input("HighlightOptions", ("enabled", _boolean), ("endToken", _string), ("startToken", _string));
        _variation = Input("VariationInput", ("include", Enum("VariationIncludeMode", "ALL", "NONE", "SOME")), ("includeOriginal", _boolean), ("value", _string.List()));
        _pinned = Input("PinnedInput", ("collections", _string.List()), ("phrase", _string));
    }

    /// <summary><c>en-GB</c> is written <c>en_GB</c> in a query.</summary>
    public static string LocaleName(string language) => language.Replace('-', '_');

    public static GraphSchema Build(IEnumerable<TypeModel> contentTypes, IEnumerable<string> languages) => new SchemaBuilder(SystemTypes.All.Concat(contentTypes), languages).Build();

    private GraphSchema Build()
    {
        Enum("DateFacetUnit", "DAY", "HOUR", "MINUTE", "MONTH", "YEAR");
        Enum("LinkTypes", "ASSETS", "DEFAULT", "ITEMS", "PATH");
        Enum("OrderByFacetType", "COUNT", "VALUE");
        Enum("Ranking", "BOOST_ONLY", "DOC", "RELEVANCE", "SEMANTIC");
        Enum("SynonymSlot", "ONE", "TWO");
        Enum("system_Locales", "ALL", "NEUTRAL");
        Input("RangeFacetsInput", ("from", _int), ("to", _int));
        foreach (var facet in new[] { "StringFacet", "NumberFacet", "DateFacet" })
        {
            Add(new GraphType(TypeKind.Object, facet)).Fields = Fields(new GraphField("count", _int), new GraphField("name", _string));
        }
        Filters();

        foreach (var model in _models.Values)
        {
            Add(new GraphType(TypeKind.Object, model.Name));
            if (model.IsAbstract)
            {
                Add(new GraphType(TypeKind.Interface, model.InterfaceName));
            }
        }
        var anything = Add(new GraphType(TypeKind.Object, "Data"));
        anything.Interfaces = [_data];
        anything.Fields = _data.Fields = Fields([.. DataFields()]);

        foreach (var model in _models.Values)
        {
            Shape(model);
        }

        var roots = _models.Values.Where(model => model.IsContent).Select(Root).Append(DataRoot()).OrderBy(field => field.Name, StringComparer.Ordinal).ToArray();
        var query = Add(new GraphType(TypeKind.Object, "Query"));
        query.Fields = _queryRef.Fields = Fields(roots);

        foreach (var type in _types.Values.Where(type => type.Kind == TypeKind.Interface))
        {
            type.PossibleTypes = [.. _types.Values.Where(candidate => candidate.Kind == TypeKind.Object && candidate.Interfaces.Contains(type)).OrderBy(candidate => candidate.Name, StringComparer.Ordinal)];
        }
        Introspection();
        return new GraphSchema(query, _types.ToFrozenDictionary(StringComparer.Ordinal), Directives(), _models.ToFrozenDictionary(StringComparer.Ordinal));
    }

    private void Shape(TypeModel model)
    {
        var fields = Properties(model).Select(property => new GraphField(property.Name, Output(property))
        {
            Arguments = property is { Indexing: Indexing.Searchable, Type: "String" } ? [new GraphField("highlight", _highlight)] : [],
            Role = property is { Indexing: Indexing.Searchable, Type: "String" } ? FieldRole.SearchableText : FieldRole.Value,
        });
        var type = _types[model.Name];
        type.Fields = Fields([.. fields, .. model.IsContent ? DataFields() : []]);

        var parents = Ancestors(model).Select(parent => _types[parent.InterfaceName]).Concat(model.IsContent ? [_data] : []).ToList();
        if (model.IsAbstract)
        {
            var self = _types[model.InterfaceName];
            self.Fields = type.Fields;
            self.Interfaces = [.. parents.OrderBy(parent => parent.Name, StringComparer.Ordinal)];
            parents.Add(self);
        }
        type.Interfaces = [.. parents.OrderBy(parent => parent.Name, StringComparer.Ordinal)];
    }

    /// <summary>All properties, inherited ones included. One the type has itself wins over an inherited one with the same name.</summary>
    private IEnumerable<PropertyModel> Properties(TypeModel model) =>
        model.Properties.Concat(Ancestors(model).SelectMany(parent => parent.Properties)).DistinctBy(property => property.Name, StringComparer.Ordinal);

    private IEnumerable<TypeModel> Ancestors(TypeModel model) =>
        model.Parents.Select(parent => _models[parent]).SelectMany(parent => Ancestors(parent).Prepend(parent)).DistinctBy(parent => parent.Name, StringComparer.Ordinal);

    private GraphType Output(PropertyModel property) => property.IsList ? Resolve(property.Type).List() : Resolve(property.Type);

    /// <summary>A property can refer to a type that was left out of the schema. Its value is then out of reach, but the rest of the schema should still work.</summary>
    private GraphType Resolve(string name) => _types.TryGetValue(name, out var type) ? type : _json;

    private IEnumerable<GraphField> DataFields() =>
    [
        new GraphField("_children", _queryRef) { Deprecated = "Use `_link` field instead" },
        new GraphField("_deleted", _bool),
        new GraphField("_fulltext", _string.List()) { Arguments = [new GraphField("highlight", _highlight)] },
        new GraphField("_id", _string),
        new GraphField("_json", _json),
        new GraphField("_link", _queryRef) { Arguments = [new GraphField("type", _types["LinkTypes"])] },
        new GraphField("_modified", _date),
        new GraphField("_score", _float),
        new GraphField("_track", _string),
    ];

    private GraphField Root(TypeModel model)
    {
        var output = Add(new GraphType(TypeKind.Object, model.Name + "Output"));
        var item = _types[model.IsAbstract ? model.InterfaceName : model.Name];
        var fields = new List<GraphField>();
        if (Autocomplete(model.Name, model, isRoot: true) is { } autocomplete)
        {
            fields.Add(new GraphField("autocomplete", autocomplete));
        }
        if (Facet(model.Name, model) is { } facets)
        {
            fields.Add(new GraphField("facets", facets));
        }
        output.Fields = Fields([.. fields, .. ResultFields(item)]);
        return SearchField(model.Name, output, OrderBy(model.Name, model), Where(model.Name, model), _locales);
    }

    private GraphField DataRoot()
    {
        var output = Add(new GraphType(TypeKind.Object, "DataOutput"));
        output.Fields = Fields([.. ResultFields(_data)]);
        var none = new TypeModel("Data", true, false, [], []);
        return SearchField("Data", output, OrderBy("Data", none), Where("Data", none), _types["system_Locales"]);
    }

    private IEnumerable<GraphField> ResultFields(GraphType item) =>
    [
        new GraphField("cursor", _string),
        new GraphField("item", item),
        new GraphField("items", item.List()),
        new GraphField("total", _int) { Arguments = [new GraphField("all", _boolean)] },
    ];

    private GraphField SearchField(string name, GraphType output, GraphType orderBy, GraphType where, GraphType locales) => new(name, output)
    {
        Role = FieldRole.Search,
        Arguments =
        [
            new GraphField("cursor", _string),
            new GraphField("ids", _string.List()),
            new GraphField("limit", _int.Required()) { HasDefault = true, Default = 20L },
            new GraphField("locale", locales.List()),
            new GraphField("orderBy", orderBy),
            new GraphField("pinned", _pinned),
            new GraphField("skip", _int.Required()) { HasDefault = true, Default = 0L },
            new GraphField("track", _string),
            new GraphField("variation", _variation),
            new GraphField("where", where),
        ],
    };

    private GraphType Where(string name, TypeModel model) => _types.TryGetValue(name + "WhereInput", out var existing) ? existing : Nested(name + "WhereInput", TypeKind.InputObject, self =>
    [
        .. Filterable(model).Select(property => new GraphField(property.Name, Part(property) is { } part
            ? Where(property.Type, part)
            : _types[FilterFor(property)])),
        .. model.IsContent
            ? new[]
            {
                new GraphField("_and", self.List()),
                new GraphField("_fulltext", _types["SearchableStringFilterInput"]),
                new GraphField("_modified", _types["DateFilterInput"]),
                new GraphField("_not", self.List()),
                new GraphField("_or", self.List()),
                new GraphField("_source", _types["StringFilterInput"]),
            }
            : [],
    ]);

    private static string FilterFor(PropertyModel property) => property switch
    {
        { Type: "Int" } => "IntFilterInput",
        { Type: "Float" } => "FloatFilterInput",
        { Type: "Boolean" } => "BoolFilterInput",
        { Type: "DateTime" or "Date" } => "DateFilterInput",
        { Type: "String", Indexing: Indexing.Searchable } => "SearchableStringFilterInput",
        _ => "StringFilterInput",
    };

    private GraphType OrderBy(string name, TypeModel model) => _types.TryGetValue(name + "OrderByInput", out var existing) ? existing : Nested(name + "OrderByInput", TypeKind.InputObject, _ =>
    [
        .. Filterable(model).Select(property => new GraphField(property.Name, Part(property) is { } part ? OrderBy(property.Type, part) : _orderBy)),
        .. model.IsContent
            ? new[]
            {
                new GraphField("_minimumScore", _float),
                new GraphField("_modified", _orderBy),
                new GraphField("_ranking", _types["Ranking"]),
                new GraphField("_semanticWeight", _float),
            }
            : [],
    ]);

    private GraphType? Facet(string name, TypeModel model)
    {
        if (_types.TryGetValue(name + "Facet", out var existing))
        {
            return existing;
        }
        return Filterable(model).Any() ? Nested(name + "Facet", TypeKind.Object, _ => Filterable(model).Select(property => Part(property) is { } part
            ? new GraphField(property.Name, Facet(property.Type, part)!)
            : FacetField(property))) : null;
    }

    private GraphField FacetField(PropertyModel property)
    {
        var filters = new GraphField("filters", _string.Required().List());
        var order = _types["OrderByFacetType"];
        return property.Type switch
        {
            "DateTime" or "Date" => new GraphField(property.Name, _types["DateFacet"].List())
            {
                Role = FieldRole.DateFacet,
                Arguments = [new GraphField("unit", _types["DateFacetUnit"]) { HasDefault = true, Default = "DAY" }, new GraphField("value", _int) { HasDefault = true, Default = 1L }],
            },
            "Int" or "Float" => new GraphField(property.Name, _types["NumberFacet"].List())
            {
                Role = FieldRole.NumberFacet,
                Arguments = [filters, new GraphField("limit", _int), new GraphField("orderBy", _orderBy), new GraphField("orderType", order), new GraphField("ranges", _types["RangeFacetsInput"].List())],
            },
            _ => new GraphField(property.Name, _types["StringFacet"].List())
            {
                Role = FieldRole.TextFacet,
                Arguments =
                [
                    filters,
                    new GraphField("limit", _int.Required()) { HasDefault = true, Default = 10L },
                    new GraphField("orderBy", _orderBy) { HasDefault = true, Default = "DESC" },
                    new GraphField("orderType", order) { HasDefault = true, Default = "COUNT" },
                ],
            },
        };
    }

    private GraphType? Autocomplete(string name, TypeModel model, bool isRoot = false)
    {
        if (_types.TryGetValue(name + "Autocomplete", out var existing))
        {
            return existing;
        }
        var suggested = Suggestible(model, []).ToList();
        if (suggested.Count == 0 && !isRoot)
        {
            return null;
        }
        return suggested.Count == 0 ? null : Nested(name + "Autocomplete", TypeKind.Object, _ => suggested.Select(property => Part(property) is { } part
            ? new GraphField(property.Name, Autocomplete(property.Type, part)!)
            : new GraphField(property.Name, _string.List())
            {
                Role = FieldRole.Autocomplete,
                Arguments = [new GraphField("limit", _int.Required()) { HasDefault = true, Default = 10L }, new GraphField("value", _string.Required())],
            }));
    }

    /// <summary>Suggestions are given for plain text only: not for text that is searched, and not for what is inside a component.</summary>
    private IEnumerable<PropertyModel> Suggestible(TypeModel model, HashSet<string> seen) => Filterable(model).Where(property => Part(property) is { } part
        ? property.Type != "_IComponent" && (!seen.Add(property.Type) || Suggestible(part, seen).Any())
        : property is { Type: "String", Indexing: Indexing.Queryable });

    /// <summary>What can be filtered on, sorted by and counted.</summary>
    private IEnumerable<PropertyModel> Filterable(TypeModel model) => Properties(model).Where(property => property.Indexing != Indexing.ReadOnly && property.Type is not ("JSON" or "IData") && _types.ContainsKey(property.Type));

    /// <summary>The type behind a property, if it has parts of its own to filter on. One without any counts as text, which is what Graph makes of it too.</summary>
    private TypeModel? Part(PropertyModel property)
    {
        var part = _models.GetValueOrDefault(property.Type) ?? _byInterface.GetValueOrDefault(property.Type);
        return part is not null && Filterable(part).Any() ? part : null;
    }

    /// <summary>Registers the type before filling it in, since types can contain themselves.</summary>
    private GraphType Nested(string name, TypeKind kind, Func<GraphType, IEnumerable<GraphField>> fields)
    {
        var type = Add(new GraphType(kind, name));
        type.Fields = Fields([.. fields(type)]);
        return type;
    }

    private void Filters()
    {
        var synonyms = _types["SynonymSlot"].List();
        var decay = Add(new GraphType(TypeKind.InputObject, "Decay"));
        decay.Fields = Fields(new GraphField("origin", _date), new GraphField("rate", _float), new GraphField("scale", _int) { HasDefault = true, Default = 10L });
        var factor = Input("NumberFactor", ("modifier", Enum("FactorModifier", "LOG", "NONE", "RECIPROCAL", "SQRT", "SQUARE")), ("value", _float));

        Input("StringFilterInput",
            ("boost", _int), ("endsWith", _string), ("eq", _string), ("exist", _boolean), ("fuzzy", _boolean), ("in", _string.List()), ("like", _string), ("notEq", _string), ("notIn", _string.List()), ("startsWith", _string), ("synonyms", synonyms));
        Input("SearchableStringFilterInput",
            ("boost", _int), ("contains", _string), ("eq", _string), ("exist", _boolean), ("fuzzy", _boolean), ("in", _string.List()), ("like", _string), ("match", _string), ("notEq", _string), ("notIn", _string.List()), ("startsWith", _string), ("synonyms", synonyms));
        Input("BoolFilterInput", ("boost", _int), ("eq", _boolean), ("exist", _boolean), ("notEq", _boolean));
        Input("DateFilterInput", ("boost", _int), ("decay", decay), ("eq", _date), ("exist", _boolean), ("gt", _date), ("gte", _date), ("lt", _date), ("lte", _date), ("notEq", _date));
        foreach (var (name, number) in new[] { ("IntFilterInput", _int), ("FloatFilterInput", _float) })
        {
            Input(name,
                ("boost", number), ("eq", number), ("exist", _boolean), ("factor", factor), ("gt", number), ("gte", number), ("in", number.List()), ("lt", number), ("lte", number), ("notEq", number), ("notIn", number.List()));
        }
    }

    private List<GraphDirective> Directives() =>
    [
        new("deprecated", "Marks something that should no longer be used.", ["FIELD_DEFINITION", "ARGUMENT_DEFINITION", "INPUT_FIELD_DEFINITION", "ENUM_VALUE"], [new GraphField("reason", _string) { HasDefault = true, Default = "No longer supported" }]),
        new("include", "Includes the field or fragment only when the argument is true.", ["FIELD", "FRAGMENT_SPREAD", "INLINE_FRAGMENT"], [new GraphField("if", _boolean.Required())]),
        new("recursive", "Repeat fragment fields as children selection by `depth`", ["FIELD", "INLINE_FRAGMENT"], [new GraphField("depth", _int, "Recursion level (default: `1`, max: `10`)") { HasDefault = true, Default = 1L }]),
        new("skip", "Leaves out the field or fragment when the argument is true.", ["FIELD", "FRAGMENT_SPREAD", "INLINE_FRAGMENT"], [new GraphField("if", _boolean.Required())]),
    ];

    /// <summary>The types that describe the schema itself, so that tools can read it.</summary>
    private void Introspection()
    {
        var schema = Add(new GraphType(TypeKind.Object, "__Schema"));
        var type = Add(new GraphType(TypeKind.Object, "__Type"));
        var field = Add(new GraphType(TypeKind.Object, "__Field"));
        var input = Add(new GraphType(TypeKind.Object, "__InputValue"));
        var value = Add(new GraphType(TypeKind.Object, "__EnumValue"));
        var directive = Add(new GraphType(TypeKind.Object, "__Directive"));
        var kind = Enum("__TypeKind", "SCALAR", "OBJECT", "INTERFACE", "UNION", "ENUM", "INPUT_OBJECT", "LIST", "NON_NULL");
        var location = Enum("__DirectiveLocation", "QUERY", "MUTATION", "SUBSCRIPTION", "FIELD", "FRAGMENT_DEFINITION", "FRAGMENT_SPREAD", "INLINE_FRAGMENT", "VARIABLE_DEFINITION", "SCHEMA", "SCALAR", "OBJECT",
            "FIELD_DEFINITION", "ARGUMENT_DEFINITION", "INTERFACE", "UNION", "ENUM", "ENUM_VALUE", "INPUT_OBJECT", "INPUT_FIELD_DEFINITION");
        GraphField deprecated = new("includeDeprecated", _boolean) { HasDefault = true, Default = false };

        schema.Fields = Fields(
            new GraphField("description", _string), new GraphField("types", type.Required().List().Required()), new GraphField("queryType", type.Required()),
            new GraphField("mutationType", type), new GraphField("subscriptionType", type), new GraphField("directives", directive.Required().List().Required()));
        type.Fields = Fields(
            new GraphField("kind", kind.Required()), new GraphField("name", _string), new GraphField("description", _string), new GraphField("specifiedByURL", _string),
            new GraphField("fields", field.Required().List()) { Arguments = [deprecated] }, new GraphField("interfaces", type.Required().List()), new GraphField("possibleTypes", type.Required().List()),
            new GraphField("enumValues", value.Required().List()) { Arguments = [deprecated] }, new GraphField("inputFields", input.Required().List()) { Arguments = [deprecated] },
            new GraphField("ofType", type), new GraphField("isOneOf", _boolean));
        field.Fields = Fields(
            new GraphField("name", _string.Required()), new GraphField("description", _string), new GraphField("args", input.Required().List().Required()) { Arguments = [deprecated] },
            new GraphField("type", type.Required()), new GraphField("isDeprecated", _boolean.Required()), new GraphField("deprecationReason", _string));
        input.Fields = Fields(
            new GraphField("name", _string.Required()), new GraphField("description", _string), new GraphField("type", type.Required()), new GraphField("defaultValue", _string),
            new GraphField("isDeprecated", _boolean.Required()), new GraphField("deprecationReason", _string));
        value.Fields = Fields(
            new GraphField("name", _string.Required()), new GraphField("description", _string), new GraphField("isDeprecated", _boolean.Required()), new GraphField("deprecationReason", _string));
        directive.Fields = Fields(
            new GraphField("name", _string.Required()), new GraphField("description", _string), new GraphField("isRepeatable", _boolean.Required()), new GraphField("locations", location.Required().List().Required()),
            new GraphField("args", input.Required().List().Required()) { Arguments = [deprecated] });
    }

    private GraphType Scalar(string name, string description) => Add(new GraphType(TypeKind.Scalar, name, description));

    private GraphType Enum(string name, params string[] values)
    {
        var type = Add(new GraphType(TypeKind.Enum, name));
        type.Values = values;
        return type;
    }

    private GraphType Input(string name, params (string Name, GraphType Type)[] fields)
    {
        var type = Add(new GraphType(TypeKind.InputObject, name));
        type.Fields = Fields([.. fields.Select(field => new GraphField(field.Name, field.Type))]);
        return type;
    }

    private GraphType Add(GraphType type)
    {
        _types.Add(type.Name!, type);
        return type;
    }

    private static OrderedDictionary<string, GraphField> Fields(params GraphField[] fields)
    {
        var sorted = new OrderedDictionary<string, GraphField>(fields.Length, StringComparer.Ordinal);
        foreach (var field in fields.OrderBy(field => field.Name, StringComparer.Ordinal))
        {
            sorted.TryAdd(field.Name, field);
        }
        return sorted;
    }
}
