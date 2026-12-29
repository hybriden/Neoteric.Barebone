using System.Runtime.CompilerServices;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Execution;

/// <summary>Finds what is wrong with a query before it is run, and says so in the words GraphQL tools are used to.</summary>
internal sealed class Validator
{
    /// <summary>Enough for any real query. Fragments that use each other several times can otherwise make a short query take forever.</summary>
    private const int MaxFields = 50_000;

    private static readonly GraphField TypeName = new("__typename", new GraphType(TypeKind.Scalar, "String").Required());

    /// <summary>As deep as a query may go when all fragments are written out. What comes after this follows it down without looking.</summary>
    private const int MaxDepth = 200;

    private const int MaxOperations = 100;
    private const int MaxFragments = 1000;
    private const int MaxErrors = 100;

    private readonly QueryDocument _document;
    private readonly GraphSchema _schema;
    private readonly List<GraphError> _errors = [];
    private readonly Dictionary<string, List<VariableUse>> _usesIn = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _spreadsIn = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _directIn = new(StringComparer.Ordinal);
    private List<VariableUse> _uses = [];
    private HashSet<string> _spreads = [];
    private HashSet<string> _direct = [];
    private int _fieldsAround;
    private readonly Dictionary<ValueNode, string> _texts = new(ReferenceEqualityComparer.Instance);
    private readonly CancellationToken _cancelled;
    private int _compared;

    private Validator(QueryDocument document, GraphSchema schema, CancellationToken cancelled)
    {
        _cancelled = cancelled;
        _document = document;
        _schema = schema;
    }

    private sealed record VariableUse(VariableValue Variable, GraphType Type, bool HasDefault);

    public static IReadOnlyList<GraphError> Validate(QueryDocument document, GraphSchema schema, CancellationToken cancelled)
    {
        var validator = new Validator(document, schema, cancelled);
        validator.Size();
        try
        {
            validator.Run();
        }
        catch (EnoughErrorsException)
        {
            // Finding the rest would only cost time.
        }
        return validator._errors;
    }

    private sealed class EnoughErrorsException : Exception;

    /// <summary>Refuses what is made to exhaust the server, before anything else looks at it.</summary>
    private void Size()
    {
        if (_document.Operations.Count > MaxOperations || _document.Fragments.Count > MaxFragments)
        {
            throw new GraphQueryException($"The query is too complex. It has more than {MaxOperations} operations or {MaxFragments} fragments.", GraphError.Validation);
        }
        var heights = new Dictionary<string, int>(StringComparer.Ordinal);
        var flatHeights = new Dictionary<string, int>(StringComparer.Ordinal);
        var groups = Groups();
        int? around = null;
        foreach (var name in _document.Fragments.Keys)
        {
            OfFragment(name, 0);
            FlatFragment(name, 0);
        }
        foreach (var operation in _document.Operations)
        {
            Of(operation.Selections, 0);
            Flat(operation.Selections, 0);
        }

        int Of(SelectionSet set, int level)
        {
            Check(level);
            var height = 0;
            foreach (var selection in set.Items)
            {
                if (selection is FieldSelection { Selections: { } below })
                {
                    Flat(below, 0);
                }
                height = Math.Max(height, 1 + selection switch
                {
                    FieldSelection { Selections: { } inner } => Of(inner, level + 1),
                    InlineFragment inline => Of(inline.Selections, level + 1),
                    // Fragments that use each other go on for as long as there is content, and have no depth of their own.
                    FragmentSpread spread when around is null || groups.GetValueOrDefault(spread.Name, -1) != around => OfFragment(spread.Name, level + 1),
                    _ => 0,
                });
            }
            return height;
        }

        int OfFragment(string name, int level)
        {
            if (!heights.TryGetValue(name, out var height))
            {
                if (!_document.Fragments.TryGetValue(name, out var fragment))
                {
                    return 0;
                }
                var before = around;
                around = groups[name];
                heights[name] = height = Of(fragment.Selections, level);
                around = before;
            }
            Check(level + height);
            return height;
        }

        // What is written inside each other without a field in between is all about the same object, however the fragments use each other.
        int Flat(SelectionSet set, int level)
        {
            Check(level);
            var height = 0;
            foreach (var selection in set.Items)
            {
                height = Math.Max(height, selection switch
                {
                    InlineFragment inline => 1 + Flat(inline.Selections, level + 1),
                    FragmentSpread spread => 1 + FlatFragment(spread.Name, level + 1),
                    _ => 0,
                });
            }
            return height;
        }

        int FlatFragment(string name, int level)
        {
            if (!flatHeights.TryGetValue(name, out var height))
            {
                if (!_document.Fragments.TryGetValue(name, out var fragment))
                {
                    return 0;
                }
                flatHeights[name] = 0; // One that is in itself without a field in between is refused later on.
                flatHeights[name] = height = Flat(fragment.Selections, level);
            }
            Check(level + height);
            return height;
        }

        static void Check(int level)
        {
            if (level > MaxDepth)
            {
                throw new GraphQueryException($"The query is nested deeper than {MaxDepth} levels when all fragments are written out.", GraphError.Validation);
            }
        }
    }

    /// <summary>
    /// Gives fragments that use each other, directly or through others, the same number.
    /// https://en.wikipedia.org/wiki/Tarjan%27s_strongly_connected_components_algorithm
    /// </summary>
    private Dictionary<string, int> Groups()
    {
        var groups = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        var open = new Stack<string>();
        foreach (var name in _document.Fragments.Keys.Where(name => !order.ContainsKey(name)))
        {
            Visit(name);
        }
        return groups;

        int Visit(string name)
        {
            var first = order[name] = order.Count;
            var own = first;
            open.Push(name);
            foreach (var next in Spreads(_document.Fragments[name].Selections).Distinct(StringComparer.Ordinal).Where(_document.Fragments.ContainsKey))
            {
                if (!order.TryGetValue(next, out var earlier))
                {
                    first = Math.Min(first, Visit(next));
                }
                else if (!groups.ContainsKey(next))
                {
                    first = Math.Min(first, earlier);
                }
            }
            if (first == own)
            {
                string member;
                do
                {
                    member = open.Pop();
                    groups[member] = own;
                }
                while (member != name);
            }
            return first;
        }

        static IEnumerable<string> Spreads(SelectionSet set) => set.Items.SelectMany(item => item switch
        {
            FieldSelection { Selections: { } inner } => Spreads(inner),
            InlineFragment inline => Spreads(inline.Selections),
            FragmentSpread spread => [spread.Name],
            _ => [],
        });
    }

    private void Run()
    {
        foreach (var fragment in _document.Fragments.Values)
        {
            _usesIn[fragment.Name] = _uses = [];
            _spreadsIn[fragment.Name] = _spreads = [];
            _directIn[fragment.Name] = _direct = [];
            if (Condition(fragment.On, $"Fragment \"{fragment.Name}\" cannot condition on non composite type", fragment.Location) is { } type)
            {
                Directives(fragment.Directives, "FRAGMENT_DEFINITION");
                Selections(fragment.Selections, type);
            }
        }
        Cycles();

        var used = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var operation in _document.Operations)
        {
            if (operation.Name is null && _document.Operations.Count > 1)
            {
                Error("This anonymous operation must be the only defined operation.", operation.Location);
            }
            if (operation.Name is not null && !names.Add(operation.Name))
            {
                Error($"There can be only one operation named \"{operation.Name}\".", operation.Location);
            }
            if (operation.Kind != OperationKind.Query)
            {
                Error($"Schema is not configured to execute {operation.Kind.ToString().ToLowerInvariant()} operation.", operation.Location);
                continue;
            }
            _uses = [];
            _spreads = [];
            _direct = [];
            Directives(operation.Directives, "QUERY");
            Selections(operation.Selections, _schema.Query);
            var reached = Reach(_spreads);
            used.UnionWith(reached);
            Variables(operation, [.. _uses, .. reached.SelectMany(name => _usesIn.GetValueOrDefault(name) ?? [])]);
        }
        foreach (var fragment in _document.Fragments.Values.Where(fragment => !used.Contains(fragment.Name)))
        {
            Error($"Fragment \"{fragment.Name}\" is never used.", fragment.Location);
        }

        // Comparing fields only makes sense, and is only safe, when everything else is right.
        if (_errors.Count == 0)
        {
            foreach (var operation in _document.Operations)
            {
                IReadOnlyList<(SelectionSet Set, GraphType Type)> all = [(operation.Selections, _schema.Query)];
                _compared = 0;
                _done.Clear();
                SameFields(all);
                _compared = 0;
                _done.Clear();
                SameShapes(all);
            }
        }
    }

    private void Selections(SelectionSet set, GraphType parent)
    {
        foreach (var selection in set.Items)
        {
            _cancelled.ThrowIfCancellationRequested();
            switch (selection)
            {
                case FieldSelection field:
                    Field(field, parent);
                    break;
                case InlineFragment inline:
                    Directives(inline.Directives, "INLINE_FRAGMENT");
                    var type = inline.On is null ? parent : Condition(inline.On, "Fragment cannot condition on non composite type", inline.Location);
                    if (type is null)
                    {
                        break;
                    }
                    if (!type.Overlaps(parent))
                    {
                        Error($"Fragment cannot be spread here as objects of type \"{parent}\" can never be of type \"{type}\".", inline.Location);
                    }
                    Selections(inline.Selections, type);
                    break;
                case FragmentSpread spread:
                    Directives(spread.Directives, "FRAGMENT_SPREAD");
                    if (!_document.Fragments.TryGetValue(spread.Name, out var fragment))
                    {
                        Error($"Unknown fragment \"{spread.Name}\".", spread.Location);
                        break;
                    }
                    _spreads.Add(spread.Name);
                    if (_fieldsAround == 0)
                    {
                        _direct.Add(spread.Name);
                    }
                    if (_schema.Types.TryGetValue(fragment.On, out var on) && on.IsComposite && !on.Overlaps(parent))
                    {
                        Error($"Fragment \"{spread.Name}\" cannot be spread here as objects of type \"{parent}\" can never be of type \"{on}\".", spread.Location);
                    }
                    break;
            }
        }
    }

    private void Field(FieldSelection selection, GraphType parent)
    {
        if (Definition(parent, selection.Name) is not { } field)
        {
            var elsewhere = parent.PossibleTypes.Where(type => type.Fields.ContainsKey(selection.Name)).Select(type => $"\"{type}\"").Take(5).ToList();
            var hint = elsewhere.Count > 0 ? $" Did you mean to use an inline fragment on {string.Join(" or ", elsewhere)}?" : Suggestions.For(selection.Name, parent.Fields.Keys);
            Error($"Cannot query field \"{selection.Name}\" on type \"{parent}\".{hint}", selection.Location);
            return;
        }
        Arguments(selection.Arguments, field.Arguments, $"field \"{parent}.{field.Name}\"", $"Field \"{field.Name}\"", selection.Location);
        Directives(selection.Directives, "FIELD");

        var type = field.Type.Named;
        if (type.IsComposite)
        {
            if (selection.Selections is not null)
            {
                _fieldsAround++;
                Selections(selection.Selections, type);
                _fieldsAround--;
            }
            else if (!selection.Directives.Any(directive => directive.Name == "recursive"))
            {
                Error($"Field \"{field.Name}\" of type \"{field.Type}\" must have a selection of subfields. Did you mean \"{field.Name} {{ ... }}\"?", selection.Location);
            }
        }
        else if (selection.Selections is not null)
        {
            Error($"Field \"{field.Name}\" must not have a selection since type \"{field.Type}\" has no subfields.", selection.Location);
        }
    }

    private void Arguments(IReadOnlyList<Argument> given, IReadOnlyList<GraphField> expected, string place, string subject, Location location)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var argument in given)
        {
            if (!names.Add(argument.Name))
            {
                Error($"There can be only one argument named \"{argument.Name}\".", argument.Location);
            }
            if (expected.FirstOrDefault(candidate => candidate.Name == argument.Name) is not { } known)
            {
                Error($"Unknown argument \"{argument.Name}\" on {place}.{Suggestions.For(argument.Name, expected.Select(candidate => candidate.Name))}", argument.Location);
                continue;
            }
            if (InputValues.Problem(argument.Value, known.Type) is { } problem)
            {
                Error(problem, argument.Value.Location);
                continue;
            }
            Uses(argument.Value, known.Type, known.HasDefault);
        }
        foreach (var missing in expected.Where(argument => argument.IsRequired && !names.Contains(argument.Name)))
        {
            Error($"{subject} argument \"{missing.Name}\" of type \"{missing.Type}\" is required, but it was not provided.", location);
        }
    }

    private void Directives(IReadOnlyList<DirectiveUse> directives, string place)
    {
        foreach (var directive in directives)
        {
            if (_schema.Directives.FirstOrDefault(candidate => candidate.Name == directive.Name) is not { } known)
            {
                Error($"Unknown directive \"@{directive.Name}\".", directive.Location);
                continue;
            }
            if (!known.Locations.Contains(place))
            {
                Error($"Directive \"@{directive.Name}\" may not be used on {place}.", directive.Location);
            }
            Arguments(directive.Arguments, known.Arguments, $"directive \"@{directive.Name}\"", $"Directive \"@{directive.Name}\"", directive.Location);
        }
        if (directives.Count > 1 && directives.GroupBy(directive => directive.Name).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            Error($"The directive \"@{twice.Key}\" can only be used once at this location.", twice.Last().Location);
        }
    }

    /// <summary>Remembers where variables are used, to compare with how the operation declares them.</summary>
    private void Uses(ValueNode value, GraphType type, bool hasDefault)
    {
        var inner = type.Kind == TypeKind.NonNull ? type.Of! : type;
        switch (value)
        {
            case VariableValue variable:
                _uses.Add(new VariableUse(variable, type, hasDefault));
                break;
            case ListValue list:
                foreach (var item in list.Items)
                {
                    Uses(item, inner.Of ?? inner, false);
                }
                break;
            case ObjectValue fields:
                foreach (var field in fields.Fields)
                {
                    if (inner.Named.Fields.TryGetValue(field.Name, out var known))
                    {
                        Uses(field.Value, known.Type, known.HasDefault);
                    }
                }
                break;
        }
    }

    private void Variables(Operation operation, List<VariableUse> uses)
    {
        var declared = new Dictionary<string, (Variable Variable, GraphType? Type)>(StringComparer.Ordinal);
        foreach (var variable in operation.Variables)
        {
            var type = InputValues.Resolve(variable.Type, _schema);
            if (type is null)
            {
                var name = variable.Type.ToString()!.Trim('[', ']', '!');
                Error($"Unknown type \"{name}\".{Suggestions.For(name, _schema.Types.Values.Where(known => known.IsInput).Select(known => known.Name!))}", variable.Location);
            }
            else if (!type.IsInput)
            {
                Error($"Variable \"${variable.Name}\" cannot be non-input type \"{variable.Type}\".", variable.Location);
            }
            else if (variable.Default is not null && InputValues.Problem(variable.Default, type) is { } problem)
            {
                Error(problem, variable.Default.Location);
            }
            if (!declared.TryAdd(variable.Name, (variable, type)))
            {
                Error($"There can be only one variable named \"${variable.Name}\".", variable.Location);
            }
        }

        var of = operation.Name is null ? "" : $" by operation \"{operation.Name}\"";
        foreach (var use in uses)
        {
            if (!declared.TryGetValue(use.Variable.Name, out var declaration))
            {
                Error($"Variable \"${use.Variable.Name}\" is not defined{of}.", use.Variable.Location);
            }
            else if (declaration.Type is { } type && !Fits(type, declaration.Variable.Default is not (null or LiteralValue { Kind: LiteralKind.Null }) || use.HasDefault, use.Type))
            {
                Error($"Variable \"${use.Variable.Name}\" of type \"{type}\" used in position expecting type \"{use.Type}\".", use.Variable.Location);
            }
        }
        var used = uses.Select(use => use.Variable.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var variable in operation.Variables.Where(variable => !used.Contains(variable.Name)))
        {
            Error($"Variable \"${variable.Name}\" is never used{(operation.Name is null ? "" : $" in operation \"{operation.Name}\"")}.", variable.Location);
        }
    }

    private static bool Fits(GraphType variable, bool hasDefault, GraphType position)
    {
        if (position.Kind == TypeKind.NonNull)
        {
            return variable.Kind == TypeKind.NonNull ? Fits(variable.Of!, false, position.Of!) : hasDefault && Fits(variable, false, position.Of!);
        }
        if (variable.Kind == TypeKind.NonNull)
        {
            return Fits(variable.Of!, false, position);
        }
        return position.Kind == TypeKind.List
            ? variable.Kind == TypeKind.List && Fits(variable.Of!, false, position.Of!)
            : ReferenceEquals(variable, position);
    }

    private GraphType? Condition(string name, string message, Location location)
    {
        if (!_schema.Types.TryGetValue(name, out var type))
        {
            Error($"Unknown type \"{name}\".{Suggestions.For(name, _schema.Types.Values.Where(known => known.IsComposite).Select(known => known.Name!))}", location);
            return null;
        }
        if (!type.IsComposite)
        {
            Error($"{message} \"{type}\".", location);
            return null;
        }
        return type;
    }

    /// <summary>
    /// A fragment can use itself further down, in the content of the content. Content comes to an end, but the schema and what is asked
    /// about a search do not, and neither does a fragment that uses itself in the same place.
    /// </summary>
    private void Cycles()
    {
        Cycles(_directIn);
        if (_errors.Count == 0)
        {
            Cycles(_spreadsIn.Where(pair => !IsContent(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value.Where(name => !IsContent(name)).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal));
        }

        bool IsContent(string fragment) =>
            _document.Fragments.TryGetValue(fragment, out var known) && known.On is var on
            && !on.StartsWith("__", StringComparison.Ordinal) && !on.EndsWith("Facet", StringComparison.Ordinal) && !on.EndsWith("Autocomplete", StringComparison.Ordinal);
    }

    private void Cycles(Dictionary<string, HashSet<string>> spreadsIn)
    {
        var done = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();
        foreach (var name in spreadsIn.Keys)
        {
            Visit(name);
        }

        void Visit(string name)
        {
            var at = path.IndexOf(name);
            if (at >= 0)
            {
                var via = string.Join(", ", path.Skip(at + 1).Select(step => $"\"{step}\""));
                Error($"Cannot spread fragment \"{name}\" within itself{(via.Length > 0 ? $" via {via}" : "")}.", _document.Fragments[name].Location);
                return;
            }
            if (done.Contains(name) || !spreadsIn.TryGetValue(name, out var spreads))
            {
                return;
            }
            path.Add(name);
            foreach (var next in spreads)
            {
                Visit(next);
            }
            path.RemoveAt(path.Count - 1);
            done.Add(name);
        }
    }

    private HashSet<string> Reach(IEnumerable<string> spreads)
    {
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var next = new Stack<string>(spreads);
        while (next.TryPop(out var name))
        {
            if (reached.Add(name) && _spreadsIn.TryGetValue(name, out var further))
            {
                foreach (var spread in further)
                {
                    next.Push(spread);
                }
            }
        }
        return reached;
    }

    /// <summary>Two fields under the same name in the answer have to be the same field, unless no object can have both.</summary>
    private void SameFields(IReadOnlyList<(SelectionSet Set, GraphType Type)> sets)
    {
        if (IsDone(sets))
        {
            return;
        }
        foreach (var (key, fields) in Collect(sets))
        {
            // An object has one type, so what is selected of another object type never meets this. What is selected of an interface can meet anything.
            var general = fields.Where(field => field.Parent.Kind != TypeKind.Object).ToList();
            var groups = fields.Where(field => field.Parent.Kind == TypeKind.Object).GroupBy(field => field.Parent).Select(group => (List<CollectedField>)[.. general, .. group]).ToList();
            foreach (var group in groups.Count == 0 ? [general] : groups)
            {
                var first = group[0].Selection;
                foreach (var (selection, _, _) in group)
                {
                    if (first.Name != selection.Name)
                    {
                        Conflict(key, $"\"{first.Name}\" and \"{selection.Name}\" are different fields", first, selection);
                        return;
                    }
                    if (!ReferenceEquals(first, selection) && !SameArguments(first.Arguments, selection.Arguments))
                    {
                        Conflict(key, "they have differing arguments", first, selection);
                        return;
                    }
                }
                if (Inside(group) is { Count: > 0 } inner)
                {
                    SameFields(inner);
                }
            }
        }
    }

    /// <summary>Whatever object it is, a name in the answer always has the same kind of value.</summary>
    private void SameShapes(IReadOnlyList<(SelectionSet Set, GraphType Type)> sets)
    {
        if (IsDone(sets))
        {
            return;
        }
        foreach (var (key, fields) in Collect(sets))
        {
            var (first, definition, _) = fields[0];
            foreach (var (selection, field, _) in fields)
            {
                if (!SameShape(definition.Type, field.Type))
                {
                    Conflict(key, $"they return conflicting types \"{definition.Type}\" and \"{field.Type}\"", first, selection);
                    return;
                }
            }
            if (Inside(fields) is { Count: > 0 } inner)
            {
                SameShapes(inner);
            }
        }
    }

    private readonly HashSet<string> _done = new(StringComparer.Ordinal);
    private readonly Dictionary<object, int> _ids = [];

    /// <summary>
    /// Whether the same selections have been compared already. That is what ends it for a fragment that uses itself, and it saves much
    /// for generated queries, which select the same fragments in one content area after the other.
    /// </summary>
    private bool IsDone(IReadOnlyList<(SelectionSet Set, GraphType Type)> sets)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw new GraphQueryException("The query is too complex. Its fragments use each other in too many ways.", GraphError.Validation);
        }
        return !_done.Add(string.Join(' ', sets.Select(set => $"{Id(Content(set.Set))}:{Id(set.Type)}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)));

        int Id(object of) => _ids.TryGetValue(of, out var id) ? id : _ids[of] = _ids.Count;

        // Those with nothing but fragments are the same when the fragments are.
        static object Content(SelectionSet set) => set.Items.All(item => item is FragmentSpread or FieldSelection { Name: "__typename", Alias: null })
            ? string.Join(' ', set.Items.Select(item => (item as FragmentSpread)?.Name).Order(StringComparer.Ordinal))
            : new Same(set);
    }

    /// <summary>One selection set, whatever others look like.</summary>
    private sealed class Same(SelectionSet set)
    {
        private readonly SelectionSet _set = set;

        public override bool Equals(object? obj) => obj is Same other && ReferenceEquals(_set, other._set);

        public override int GetHashCode() => RuntimeHelpers.GetHashCode(_set);
    }

    private static List<(SelectionSet Set, GraphType Type)> Inside(List<CollectedField> fields) =>
        [.. fields.Where(field => field.Selection.Selections is not null).Select(field => (field.Selection.Selections!, field.Field.Type.Named))];

    private readonly record struct CollectedField(FieldSelection Selection, GraphField Field, GraphType Parent);

    /// <summary>All fields in these selections by their name in the answer, those in fragments included.</summary>
    private OrderedDictionary<string, List<CollectedField>> Collect(IReadOnlyList<(SelectionSet Set, GraphType Type)> sets)
    {
        var byKey = new OrderedDictionary<string, List<CollectedField>>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (set, type) in sets)
        {
            Add(set, type);
        }
        return byKey;

        void Add(SelectionSet set, GraphType type)
        {
            foreach (var selection in set.Items)
            {
                _cancelled.ThrowIfCancellationRequested();
                if (++_compared > MaxFields)
                {
                    throw new GraphQueryException($"The query is too complex. It selects more than {MaxFields} fields when all fragments are written out.", GraphError.Validation);
                }
                switch (selection)
                {
                    case FieldSelection field:
                        (byKey.TryGetValue(field.Key, out var same) ? same : byKey[field.Key] = []).Add(new CollectedField(field, Definition(type, field.Name)!, type));
                        break;
                    case InlineFragment inline:
                        Add(inline.Selections, inline.On is null ? type : _schema.Types[inline.On]);
                        break;
                    case FragmentSpread spread when seen.Add(spread.Name):
                        Add(_document.Fragments[spread.Name].Selections, _schema.Types[_document.Fragments[spread.Name].On]);
                        break;
                }
            }
        }
    }

    private void Conflict(string key, string reason, FieldSelection first, FieldSelection second) =>
        Add(new GraphError($"Fields \"{key}\" conflict because {reason}. Use different aliases on the fields to fetch both if this was intentional.", GraphError.Validation, [first.Location, second.Location]));

    private static bool SameShape(GraphType a, GraphType b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }
        if (a.Kind is TypeKind.List or TypeKind.NonNull || b.Kind is TypeKind.List or TypeKind.NonNull)
        {
            return a.Kind == b.Kind && SameShape(a.Of!, b.Of!);
        }
        return a.IsComposite && b.IsComposite;
    }

    private bool SameArguments(IReadOnlyList<Argument> a, IReadOnlyList<Argument> b) =>
        a.Count == b.Count && a.All(argument => b.Any(other => other.Name == argument.Name && Text(other.Value) == Text(argument.Value)));

    /// <summary>Remembered, because a fragment that is used many times is compared as many times.</summary>
    private string Text(ValueNode value) => _texts.TryGetValue(value, out var text) ? text : _texts[value] = InputValues.Text(value);

    private GraphField? Definition(GraphType parent, string name) => Fields.Find(_schema, parent, name) ?? (name == "__typename" ? TypeName : null);

    private void Error(string message, Location location) => Add(new GraphError(message, GraphError.Validation, [location]));

    private void Add(GraphError error)
    {
        _errors.Add(error);
        if (_errors.Count >= MaxErrors)
        {
            throw new EnoughErrorsException();
        }
    }
}

internal static class Fields
{
    /// <summary>The field of a type, including the two on the query itself that describe the schema.</summary>
    public static GraphField? Find(GraphSchema schema, GraphType parent, string name) => parent.Fields.GetValueOrDefault(name) ?? (ReferenceEquals(parent, schema.Query) ? name switch
    {
        "__schema" => new GraphField("__schema", schema.Types["__Schema"].Required()),
        "__type" => new GraphField("__type", schema.Types["__Type"]) { Arguments = [new GraphField("name", schema.Types["String"].Required())] },
        _ => null,
    } : null);
}
