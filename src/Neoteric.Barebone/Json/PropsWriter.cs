using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Neoteric.Barebone.Json;

/// <summary>
/// A forward-only JSON writer over a pooled UTF-8 buffer.
/// </summary>
/// <remarks>
/// It exists instead of <see cref="System.Text.Json.Utf8JsonWriter"/> because it can be rewound: when one property
/// fails halfway through, its partial output is discarded and the rest of the page is unaffected. Commas are placed
/// automatically. <c>&lt;</c> is always escaped, which makes the output safe inside a <c>&lt;script&gt;</c> element;
/// it is not safe in an HTML attribute without encoding.
/// </remarks>
public sealed class PropsWriter : IDisposable
{
    private const int InitialCapacity = 16 * 1024;

    private static readonly SearchValues<byte> MustEscape = SearchValues.Create(
        [.. Enumerable.Range(0, 0x20).Select(i => (byte)i), (byte)'"', (byte)'\\', (byte)'<']);

    // The full escape sequence of every byte in MustEscape, by byte.
    private static readonly byte[][] EscapeSequences = [.. Enumerable.Range(0, '\\' + 1).Select(i => EscapeSequence((char)i))];

    private byte[] _buffer = ArrayPool<byte>.Shared.Rent(InitialCapacity);
    private int _length;
    private int _depth;

    internal PropsWriter()
    {
    }

    internal ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _length);

    internal Checkpoint Mark() => new(_length, _depth);

    internal void Rewind(Checkpoint checkpoint) => (_length, _depth) = (checkpoint.Length, checkpoint.Depth);

    /// <summary>Whether the one value written since then is <c>null</c>.</summary>
    internal bool IsNullSince(Checkpoint checkpoint) => Written[checkpoint.Length..] is [.., _, _, _, _] value
        && value.EndsWith("null"u8)
        && (value.Length == 4 || (value.Length == 5 && value[0] == ','));

    /// <summary>Starts an object. Must be matched by <see cref="WriteEndObject"/>.</summary>
    public void WriteStartObject() => Open((byte)'{');

    /// <summary>Ends the current object.</summary>
    public void WriteEndObject() => Close((byte)'}');

    /// <summary>Starts an array. Must be matched by <see cref="WriteEndArray"/>.</summary>
    public void WriteStartArray() => Open((byte)'[');

    /// <summary>Ends the current array.</summary>
    public void WriteEndArray() => Close((byte)']');

    /// <summary>Writes a property name. Exactly one value must follow.</summary>
    /// <param name="name">The name, written as given.</param>
    public void WriteName(string name)
    {
        WriteString(name);
        Append((byte)':');
    }

    internal void WriteName(JsonName name) => WriteRaw(name.Encoded);

    /// <summary>Writes a JSON <c>null</c>.</summary>
    public void WriteNull() => WriteRaw("null"u8);

    /// <summary>Writes a boolean.</summary>
    /// <param name="value">The value.</param>
    public void WriteBoolean(bool value) => WriteRaw(value ? "true"u8 : "false"u8);

    /// <summary>Writes a number. Values JSON cannot represent (NaN and infinities) become <c>null</c>.</summary>
    /// <typeparam name="T">A numeric type.</typeparam>
    /// <param name="value">The value.</param>
    public void WriteNumber<T>(T value) where T : struct, System.Numerics.INumberBase<T>
    {
        if (!T.IsFinite(value))
        {
            WriteNull();
            return;
        }

        WriteSeparator();
        AppendFormatted(value, default);
    }

    /// <summary>Writes a string, escaping it as needed.</summary>
    /// <param name="value">The value; <c>null</c> is written as a JSON <c>null</c>.</param>
    public void WriteString(string? value)
    {
        if (value is null)
            WriteNull();
        else
            WriteString(value.AsSpan());
    }

    /// <summary>Writes a string, escaping it as needed.</summary>
    /// <param name="value">The characters to write.</param>
    public void WriteString(ReadOnlySpan<char> value)
    {
        WriteSeparator();
        Append((byte)'"');

        // Transcode in place first. Most strings need no escaping, and then the work is already done.
        var destination = Reserve(Encoding.UTF8.GetMaxByteCount(value.Length));
        var start = _length;
        _length += Encoding.UTF8.GetBytes(value, destination);

        var firstEscape = Written[start..].IndexOfAny(MustEscape);
        if (firstEscape >= 0)
            EscapeFrom(start + firstEscape);

        Append((byte)'"');
    }

    /// <summary>Writes a formattable value, such as a date or a GUID, as a string.</summary>
    /// <typeparam name="T">The value's type. Its formatted output must not need escaping.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="format">The format to use.</param>
    internal void WriteFormatted<T>(T value, ReadOnlySpan<char> format) where T : IUtf8SpanFormattable
    {
        WriteSeparator();
        Append((byte)'"');
        AppendFormatted(value, format);
        Append((byte)'"');
    }

    /// <summary>Writes JSON that is already encoded. The caller vouches for its validity.</summary>
    /// <param name="json">One complete JSON value.</param>
    public void WriteRaw(ReadOnlySpan<byte> json)
    {
        WriteSeparator();
        json.CopyTo(Reserve(json.Length));
        _length += json.Length;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, []);
        _length = 0;

        if (buffer.Length > 0)
            ArrayPool<byte>.Shared.Return(buffer);
    }

    private void Open(byte token)
    {
        WriteSeparator();
        Append(token);
        _depth++;
    }

    private void Close(byte token)
    {
        Debug.Assert(_depth > 0, "Closed more objects or arrays than were opened.");
        Append(token);
        _depth--;
    }

    /// <summary>
    /// The previous byte says whether a comma is needed: every complete value ends in something other than these.
    /// </summary>
    private void WriteSeparator()
    {
        if (_length > 0 && _buffer[_length - 1] is not ((byte)'{' or (byte)'[' or (byte)':'))
            Append((byte)',');
    }

    private void AppendFormatted<T>(T value, ReadOnlySpan<char> format) where T : IUtf8SpanFormattable
    {
        var size = 64;
        int written;

        while (!value.TryFormat(Reserve(size), out written, format, CultureInfo.InvariantCulture))
            size *= 2;

        _length += written;
    }

    private void EscapeFrom(int position)
    {
        var tailLength = _length - position;
        var rented = ArrayPool<byte>.Shared.Rent(tailLength);
        Written[position..].CopyTo(rented);
        _length = position;

        ReadOnlySpan<byte> tail = rented.AsSpan(0, tailLength);
        while (!tail.IsEmpty)
        {
            var run = tail.IndexOfAny(MustEscape);
            var clean = run < 0 ? tail : tail[..run];
            clean.CopyTo(Reserve(clean.Length));
            _length += clean.Length;

            if (run < 0)
                break;

            var escaped = EscapeSequences[tail[run]];
            escaped.CopyTo(Reserve(escaped.Length));
            _length += escaped.Length;
            tail = tail[(run + 1)..];
        }

        ArrayPool<byte>.Shared.Return(rented);
    }

    private static byte[] EscapeSequence(char value) => Encoding.UTF8.GetBytes(value switch
    {
        '"' => "\\\"",
        '\\' => @"\\",
        '\n' => @"\n",
        '\r' => @"\r",
        '\t' => @"\t",
        _ => $@"\u{(int)value:x4}"
    });

    private void Append(byte value)
    {
        Reserve(1)[0] = value;
        _length++;
    }

    private Span<byte> Reserve(int count)
    {
        if (_buffer.Length - _length < count)
            Grow(count);

        return _buffer.AsSpan(_length);
    }

    private void Grow(int count)
    {
        ObjectDisposedException.ThrowIf(_buffer.Length == 0, this);

        var larger = ArrayPool<byte>.Shared.Rent(Math.Max(_buffer.Length * 2, checked(_length + count)));
        Written.CopyTo(larger);
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = larger;
    }

    internal readonly record struct Checkpoint(int Length, int Depth);
}
