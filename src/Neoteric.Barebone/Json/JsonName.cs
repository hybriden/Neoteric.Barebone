using System.Text;
using System.Text.Json;

namespace Neoteric.Barebone.Json;

/// <summary>A property name encoded once, as <c>"name":</c>, so writing it is a single copy.</summary>
internal readonly struct JsonName
{
    private readonly byte[] _encoded;

    public JsonName(string value) =>
        _encoded = Encoding.UTF8.GetBytes($"\"{JsonEncodedText.Encode(value)}\":");

    public ReadOnlySpan<byte> Encoded => _encoded;
}
