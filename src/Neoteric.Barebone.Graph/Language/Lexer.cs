using System.Globalization;
using System.Text;

namespace Neoteric.Barebone.Graph.Language;

internal enum TokenKind { End, Punctuator, Name, Int, Float, String }

internal readonly record struct Token(TokenKind Kind, string Text, int Position);

/// <summary>Cuts the query text into tokens, one at a time.</summary>
internal sealed class Lexer(string text)
{
    private int _position;
    private int _counted;
    private int _line = 1;
    private int _lineStart;

    public Token Next()
    {
        SkipIgnored();
        if (_position >= text.Length)
        {
            return new Token(TokenKind.End, "<EOF>", _position);
        }

        var start = _position;
        var current = text[_position];
        if (IsNameStart(current))
        {
            while (_position < text.Length && (IsNameStart(text[_position]) || char.IsAsciiDigit(text[_position])))
            {
                _position++;
            }
            return new Token(TokenKind.Name, text[start.._position], start);
        }
        if (current == '-' || char.IsAsciiDigit(current))
        {
            return Number(start);
        }
        if (current == '"')
        {
            return text.AsSpan(_position).StartsWith("\"\"\"") ? BlockString(start) : String(start);
        }
        if (current == '.')
        {
            if (!text.AsSpan(_position).StartsWith("..."))
            {
                throw Error("Syntax Error: Unexpected character: \".\".", start);
            }
            _position += 3;
            return new Token(TokenKind.Punctuator, "...", start);
        }
        if ("!$&()=:@[]{}|".Contains(current, StringComparison.Ordinal))
        {
            _position++;
            return new Token(TokenKind.Punctuator, current.ToString(), start);
        }
        throw Error($"Syntax Error: Unexpected character: \"{current}\".", start);
    }

    /// <summary>Counts on from the last answer, since positions are nearly always asked for in order.</summary>
    public Location LocationOf(int position)
    {
        if (position < _counted)
        {
            (_counted, _line, _lineStart) = (0, 1, 0);
        }
        for (; _counted < position && _counted < text.Length; _counted++)
        {
            if (text[_counted] == '\n' || (text[_counted] == '\r' && (_counted + 1 >= text.Length || text[_counted + 1] != '\n')))
            {
                _line++;
                _lineStart = _counted + 1;
            }
        }
        return new Location(_line, position - _lineStart + 1);
    }

    public GraphQueryException Error(string message, int position) => new(message, GraphError.Syntax, LocationOf(position));

    private static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c == '_';

    private void SkipIgnored()
    {
        while (_position < text.Length)
        {
            var c = text[_position];
            if (c is ' ' or '\t' or '\n' or '\r' or ',' or '\uFEFF')
            {
                _position++;
            }
            else if (c == '#')
            {
                while (_position < text.Length && text[_position] is not ('\n' or '\r'))
                {
                    _position++;
                }
            }
            else
            {
                return;
            }
        }
    }

    private Token Number(int start)
    {
        var isFloat = false;
        if (text[_position] == '-')
        {
            _position++;
        }
        var digits = _position;
        Digits(start);
        if (text[digits] == '0' && _position - digits > 1)
        {
            throw Error("Syntax Error: Invalid number, unexpected digit after 0.", start);
        }
        if (Peek() == '.')
        {
            isFloat = true;
            _position++;
            Digits(start);
        }
        if (Peek() is 'e' or 'E')
        {
            isFloat = true;
            _position++;
            if (Peek() is '+' or '-')
            {
                _position++;
            }
            Digits(start);
        }
        if (IsNameStart(Peek()) || Peek() == '.')
        {
            throw Error($"Syntax Error: Invalid number, expected digit but got: \"{Peek()}\".", _position);
        }
        return new Token(isFloat ? TokenKind.Float : TokenKind.Int, text[start.._position], start);
    }

    private char Peek() => _position < text.Length ? text[_position] : '\0';

    private void Digits(int start)
    {
        var first = _position;
        while (char.IsAsciiDigit(Peek()))
        {
            _position++;
        }
        if (_position == first)
        {
            throw Error("Syntax Error: Invalid number, expected digit.", start);
        }
    }

    private Token String(int start)
    {
        _position++;
        var value = new StringBuilder();
        while (true)
        {
            var c = Peek();
            if (_position >= text.Length || c is '\n' or '\r')
            {
                throw Error("Syntax Error: Unterminated string.", start);
            }
            _position++;
            if (c == '"')
            {
                return new Token(TokenKind.String, value.ToString(), start);
            }
            value.Append(c == '\\' ? Escaped(start) : c);
        }
    }

    private string Escaped(int start)
    {
        var c = Peek();
        _position++;
        switch (c)
        {
            case '"' or '\\' or '/':
                return c.ToString();
            case 'b':
                return "\b";
            case 'f':
                return "\f";
            case 'n':
                return "\n";
            case 'r':
                return "\r";
            case 't':
                return "\t";
            case 'u':
                var braces = Peek() == '{';
                var end = braces ? text.IndexOf('}', _position) : _position + 4;
                var first = braces ? _position + 1 : _position;
                if (end > first && end <= text.Length && int.TryParse(text.AsSpan(first, end - first), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) && code <= 0x10FFFF)
                {
                    _position = braces ? end + 1 : end;
                    // The two halves of a surrogate pair arrive one by one.
                    return code is >= 0xD800 and <= 0xDFFF ? ((char)code).ToString() : char.ConvertFromUtf32(code);
                }
                break;
        }
        throw Error("Syntax Error: Invalid character escape sequence.", start);
    }

    private Token BlockString(int start)
    {
        _position += 3;
        var raw = new StringBuilder();
        while (true)
        {
            if (_position >= text.Length)
            {
                throw Error("Syntax Error: Unterminated string.", start);
            }
            var rest = text.AsSpan(_position);
            if (rest.StartsWith("\"\"\""))
            {
                _position += 3;
                return new Token(TokenKind.String, Dedent(raw.ToString()), start);
            }
            if (rest.StartsWith("\\\"\"\""))
            {
                raw.Append("\"\"\"");
                _position += 4;
                continue;
            }
            raw.Append(text[_position++]);
        }
    }

    private static string Dedent(string raw)
    {
        var lines = raw.ReplaceLineEndings("\n").Split('\n');
        var indents = lines.Skip(1).Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Length - line.TrimStart(' ', '\t').Length).ToList();
        var indent = indents.Count == 0 ? 0 : indents.Min();
        for (var i = 1; i < lines.Length; i++)
        {
            lines[i] = lines[i][Math.Min(indent, lines[i].Length)..];
        }
        var first = Array.FindIndex(lines, line => !string.IsNullOrWhiteSpace(line));
        var last = Array.FindLastIndex(lines, line => !string.IsNullOrWhiteSpace(line));
        return first < 0 ? "" : string.Join('\n', lines[first..(last + 1)]);
    }
}
