using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neoteric.Barebone.Json;

/// <summary>
/// A component's props, already serialized.
/// </summary>
/// <remarks>
/// <see cref="JsonSerializer"/> copies it through verbatim, so it can be handed to any API that expects a props object
/// and serializes it with System.Text.Json.
/// </remarks>
[JsonConverter(typeof(Passthrough))]
public sealed class ReactProps
{
    /// <summary>Wraps props that are already serialized, as a test might need to. The caller vouches for their validity.</summary>
    /// <param name="utf8Json">The props as UTF-8 JSON.</param>
    public ReactProps(ReadOnlyMemory<byte> utf8Json) => Utf8Json = utf8Json;

    /// <summary>The props as UTF-8 JSON.</summary>
    public ReadOnlyMemory<byte> Utf8Json { get; }

    /// <summary>Decodes the props to a JSON string.</summary>
    /// <returns>The JSON.</returns>
    public override string ToString() => Encoding.UTF8.GetString(Utf8Json.Span);

    private sealed class Passthrough : JsonConverter<ReactProps>
    {
        public override ReactProps Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException("Props are write-only.");

        public override void Write(Utf8JsonWriter writer, ReactProps value, JsonSerializerOptions options) =>
            writer.WriteRawValue(value.Utf8Json.Span, skipInputValidation: true);
    }
}
