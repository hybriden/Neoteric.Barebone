using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neoteric.Barebone.Json;

/// <summary>
/// A component's props, already serialized. A test might need to make them itself, and then vouches for their validity.
/// </summary>
/// <param name="utf8Json">The props as UTF-8 JSON.</param>
/// <remarks>
/// <see cref="JsonSerializer"/> copies it through verbatim, so it can be handed to any API that expects a props object
/// and serializes it with System.Text.Json.
/// </remarks>
[JsonConverter(typeof(Passthrough))]
public sealed class Props(ReadOnlyMemory<byte> utf8Json)
{
    /// <summary>The props as UTF-8 JSON.</summary>
    public ReadOnlyMemory<byte> Utf8Json { get; } = utf8Json;

    /// <summary>Decodes the props to a JSON string.</summary>
    /// <returns>The JSON.</returns>
    public override string ToString() => Encoding.UTF8.GetString(Utf8Json.Span);

    private sealed class Passthrough : JsonConverter<Props>
    {
        public override Props Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException("Props are write-only.");

        public override void Write(Utf8JsonWriter writer, Props value, JsonSerializerOptions options) =>
            writer.WriteRawValue(value.Utf8Json.Span, skipInputValidation: true);
    }
}
