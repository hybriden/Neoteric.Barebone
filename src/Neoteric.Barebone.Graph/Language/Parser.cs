using System.Globalization;

namespace Neoteric.Barebone.Graph.Language;

/// <summary>Turns query text into a <see cref="QueryDocument"/>. Follows the October 2021 GraphQL specification, for everything that can be executed.</summary>
internal sealed class Parser
{
    /// <summary>Deeper than any query a person writes, and shallow enough that a hostile one cannot exhaust the stack.</summary>
    private const int MaxDepth = 200;

    /// <summary>Lists in lists in lists. Every type that is made from a query is kept, so there must not be too many of them.</summary>
    private const int MaxListDepth = 5;

    private readonly Lexer _lexer;
    private readonly string _text;
    private Token _token;
    private int _depth;

    private Parser(string text)
    {
        _text = text;
        _lexer = new Lexer(text);
        _token = _lexer.Next();
    }

    public static QueryDocument Parse(string text) => new Parser(text).Document();

    private QueryDocument Document()
    {
        var operations = new List<Operation>();
        var fragments = new Dictionary<string, Fragment>(StringComparer.Ordinal);
        do
        {
            if (_token.Kind == TokenKind.Name && _token.Text == "fragment")
            {
                var fragment = FragmentDefinition();
                if (!fragments.TryAdd(fragment.Name, fragment))
                {
                    throw new GraphQueryException($"There can be only one fragment named \"{fragment.Name}\".", GraphError.Validation, fragment.Location);
                }
            }
            else
            {
                operations.Add(OperationDefinition());
            }
        }
        while (_token.Kind != TokenKind.End);
        return new QueryDocument(operations, fragments, _text);
    }

    private Operation OperationDefinition()
    {
        var location = Here();
        if (Is("{"))
        {
            return new Operation(OperationKind.Query, null, [], [], Selections(), location);
        }
        var kind = _token is { Kind: TokenKind.Name, Text: "query" } ? OperationKind.Query
            : _token is { Kind: TokenKind.Name, Text: "mutation" } ? OperationKind.Mutation
            : _token is { Kind: TokenKind.Name, Text: "subscription" } ? OperationKind.Subscription
            : throw Unexpected();
        Advance();
        var name = _token.Kind == TokenKind.Name ? Name() : null;
        var variables = new List<Variable>();
        if (Skip("("))
        {
            do
            {
                var at = Here();
                Expect("$");
                var variable = Name();
                Expect(":");
                variables.Add(new Variable(variable, Type(), Skip("=") ? Value(constant: true) : null, at));
                Directives(constant: true);
            }
            while (!Skip(")"));
        }
        return new Operation(kind, name, variables, Directives(), Selections(), location);
    }

    private Fragment FragmentDefinition()
    {
        var location = Here();
        Advance();
        if (_token.Text == "on")
        {
            throw Unexpected();
        }
        var name = Name();
        Keyword("on");
        return new Fragment(name, Name(), Directives(), Selections(), location);
    }

    private SelectionSet Selections()
    {
        Enter();
        Expect("{");
        var items = new List<Selection>();
        do
        {
            items.Add(Selection());
        }
        while (!Skip("}"));
        _depth--;
        return new SelectionSet(items);
    }

    private Selection Selection()
    {
        var location = Here();
        if (Skip("..."))
        {
            if (_token.Kind == TokenKind.Name && _token.Text != "on")
            {
                return new FragmentSpread(Name(), Directives(), location);
            }
            string? on = null;
            if (_token.Kind == TokenKind.Name)
            {
                Advance();
                on = Name();
            }
            return new InlineFragment(on, Directives(), Selections(), location);
        }

        var name = Name();
        string? alias = null;
        if (Skip(":"))
        {
            alias = name;
            name = Name();
        }
        return new FieldSelection(alias, name, Arguments(), Directives(), Is("{") ? Selections() : null, location);
    }

    private List<DirectiveUse> Directives(bool constant = false)
    {
        var directives = new List<DirectiveUse>();
        while (Is("@"))
        {
            var location = Here();
            Advance();
            directives.Add(new DirectiveUse(Name(), Arguments(constant), location));
        }
        return directives;
    }

    private List<Argument> Arguments(bool constant = false)
    {
        var arguments = new List<Argument>();
        if (Skip("("))
        {
            do
            {
                arguments.Add(Argument(constant));
            }
            while (!Skip(")"));
        }
        return arguments;
    }

    private Argument Argument(bool constant)
    {
        var location = Here();
        var name = Name();
        Expect(":");
        return new Argument(name, Value(constant), location);
    }

    private ValueNode Value(bool constant)
    {
        var location = Here();
        var token = _token;
        switch (token.Kind)
        {
            case TokenKind.String:
                Advance();
                return new LiteralValue(LiteralKind.String, token.Text, location);
            case TokenKind.Int:
                Advance();
                return long.TryParse(token.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                    ? new LiteralValue(LiteralKind.Int, number, location)
                    : new LiteralValue(LiteralKind.Float, double.Parse(token.Text, CultureInfo.InvariantCulture), location);
            case TokenKind.Float:
                Advance();
                return new LiteralValue(LiteralKind.Float, double.Parse(token.Text, CultureInfo.InvariantCulture), location);
            case TokenKind.Name:
                Advance();
                return token.Text switch
                {
                    "true" => new LiteralValue(LiteralKind.Boolean, true, location),
                    "false" => new LiteralValue(LiteralKind.Boolean, false, location),
                    "null" => new LiteralValue(LiteralKind.Null, null, location),
                    _ => new LiteralValue(LiteralKind.Enum, token.Text, location),
                };
        }

        if (!constant && Skip("$"))
        {
            return new VariableValue(Name(), location);
        }
        Enter();
        ValueNode value;
        if (Skip("["))
        {
            var items = new List<ValueNode>();
            while (!Skip("]"))
            {
                items.Add(Value(constant));
            }
            value = new ListValue(items, location);
        }
        else if (Skip("{"))
        {
            var fields = new List<Argument>();
            while (!Skip("}"))
            {
                fields.Add(Argument(constant));
            }
            value = new ObjectValue(fields, location);
        }
        else
        {
            throw Unexpected();
        }
        _depth--;
        return value;
    }

    private TypeNode Type(int lists = 0)
    {
        if (lists > MaxListDepth)
        {
            throw _lexer.Error($"Syntax Error: Type is nested deeper than {MaxListDepth} lists.", _token.Position);
        }
        TypeNode type;
        if (Skip("["))
        {
            type = new ListTypeNode(Type(lists + 1));
            Expect("]");
        }
        else
        {
            type = new NamedTypeNode(Name());
        }
        return Skip("!") ? new RequiredTypeNode(type) : type;
    }

    private void Enter()
    {
        if (++_depth > MaxDepth)
        {
            throw _lexer.Error($"Syntax Error: Document is nested deeper than {MaxDepth} levels.", _token.Position);
        }
    }

    private string Name()
    {
        if (_token.Kind != TokenKind.Name)
        {
            throw Expected("Name");
        }
        var name = _token.Text;
        Advance();
        return name;
    }

    private void Keyword(string word)
    {
        if (_token.Kind != TokenKind.Name || _token.Text != word)
        {
            throw Expected($"\"{word}\"");
        }
        Advance();
    }

    private bool Is(string punctuator) => _token.Kind == TokenKind.Punctuator && _token.Text == punctuator;

    private bool Skip(string punctuator)
    {
        if (!Is(punctuator))
        {
            return false;
        }
        Advance();
        return true;
    }

    private void Expect(string punctuator)
    {
        if (!Skip(punctuator))
        {
            throw Expected($"\"{punctuator}\"");
        }
    }

    private void Advance() => _token = _lexer.Next();

    private Location Here() => _lexer.LocationOf(_token.Position);

    private GraphQueryException Unexpected() => _lexer.Error($"Syntax Error: Unexpected {Describe()}.", _token.Position);

    private GraphQueryException Expected(string what) => _lexer.Error($"Syntax Error: Expected {what}, found {Describe()}.", _token.Position);

    private string Describe() => _token.Kind switch
    {
        TokenKind.End => "<EOF>",
        TokenKind.Punctuator => $"\"{_token.Text}\"",
        _ => $"{_token.Kind} \"{_token.Text}\"",
    };
}
