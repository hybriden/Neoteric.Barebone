using System.Buffers;

namespace Neoteric.Barebone.Conversion;

/// <summary>A pooled buffer to assemble HTML in, which also allows taking parts out again.</summary>
internal ref struct HtmlBuffer(int capacity)
{
    private static readonly SearchValues<char> AttributeSpecial = SearchValues.Create("&\"<>");

    private char[] _buffer = ArrayPool<char>.Shared.Rent(capacity);
    private int _length;

    public readonly ReadOnlySpan<char> Written => _buffer.AsSpan(0, _length);

    public void Append(ReadOnlySpan<char> text)
    {
        if (_buffer.Length - _length < text.Length)
            Grow(text.Length);

        text.CopyTo(_buffer.AsSpan(_length));
        _length += text.Length;
    }

    /// <summary>Appends text encoded for a double-quoted attribute.</summary>
    public void AppendAttributeValue(ReadOnlySpan<char> text)
    {
        while (text.IndexOfAny(AttributeSpecial) is >= 0 and var index)
        {
            Append(text[..index]);
            Append(text[index] switch
            {
                '&' => "&amp;",
                '"' => "&quot;",
                '<' => "&lt;",
                _ => "&gt;"
            });
            text = text[(index + 1)..];
        }

        Append(text);
    }

    public void Remove(Range range)
    {
        var (start, count) = range.GetOffsetAndLength(_length);
        _buffer.AsSpan((start + count).._length).CopyTo(_buffer.AsSpan(start));
        _length -= count;
    }

    public void Dispose()
    {
        ArrayPool<char>.Shared.Return(_buffer);
        this = default;
    }

    private void Grow(int count)
    {
        var larger = ArrayPool<char>.Shared.Rent(Math.Max(_buffer.Length * 2, checked(_length + count)));
        Written.CopyTo(larger);
        ArrayPool<char>.Shared.Return(_buffer);
        _buffer = larger;
    }
}
