using System.Globalization;
using System.Numerics;
using System.Text.Json;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.SpecializedProperties;
using EPiServer.Web;
using Neoteric.Barebone.Json;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone.Conversion;

/// <summary>The converters for simple values and for the CMS's own types.</summary>
internal sealed class BuiltInConverters(IContentAreaLoader contentAreaLoader, CategoryRepository categories)
{
    public PropsConverter[] All { get; } =
    [
        new StringConverter(),
        new BooleanConverter(),
        new NumberConverter<byte>(),
        new NumberConverter<short>(),
        new NumberConverter<int>(),
        new NumberConverter<uint>(),
        new NumberConverter<long>(),
        new NumberConverter<ulong>(),
        new NumberConverter<float>(),
        new NumberConverter<double>(),
        new NumberConverter<decimal>(),
        new DateTimeConverter(),
        new FormattedConverter<DateTimeOffset>("O"),
        new FormattedConverter<DateOnly>("O"),
        new FormattedConverter<TimeOnly>("O"),
        new FormattedConverter<TimeSpan>("c"),
        new FormattedConverter<Guid>("D"),
        new TextConverter<CultureInfo>(static culture => culture.Name),
        new TextConverter<Uri>(static uri => uri.ToString()),
        new JsonElementConverter(),
        new UrlConverter(),
        new ContentReferenceConverter(),
        new LinkItemConverter(),
        new XhtmlConverter(),
        new CategoryListConverter(categories),
        new ContentAreaConverter(contentAreaLoader),
        new ContentAreaItemConverter(contentAreaLoader),
#if CMS13
        new CompositionConverter(),
#endif
    ];
}

internal sealed class StringConverter : PropsConverter<string>
{
    internal override GraphShape? GraphShape { get; } = new("text");

    public override void Write(PropsWriter writer, string value, PropsScope scope) => writer.WriteString(value);

    public override string TypeScript(TypeScriptTypes types) => "string";
}

internal sealed class BooleanConverter : PropsConverter<bool>
{
    internal override GraphShape? GraphShape { get; } = new("bool");

    public override void Write(PropsWriter writer, bool value, PropsScope scope) => writer.WriteBoolean(value);

    public override string TypeScript(TypeScriptTypes types) => "boolean";
}

internal sealed class NumberConverter<T> : PropsConverter<T> where T : struct, INumberBase<T>
{
    internal override GraphShape? GraphShape { get; } = new(typeof(T) == typeof(float) || typeof(T) == typeof(double) || typeof(T) == typeof(decimal) ? "float" : "int");

    public override void Write(PropsWriter writer, T value, PropsScope scope) => writer.WriteNumber(value);

    public override string TypeScript(TypeScriptTypes types) => "number";
}

internal sealed class FormattedConverter<T>(string format) : PropsConverter<T> where T : struct, IUtf8SpanFormattable
{
    public override void Write(PropsWriter writer, T value, PropsScope scope) => writer.WriteFormatted(value, format);

    public override string TypeScript(TypeScriptTypes types) => "string";
}

/// <summary>Writes dates in ISO 8601, without the trailing zeros of the round-trip format.</summary>
internal sealed class DateTimeConverter : PropsConverter<DateTime>
{
    internal override GraphShape? GraphShape { get; } = new("date");

    public override void Write(PropsWriter writer, DateTime value, PropsScope scope) =>
        writer.WriteFormatted(value, "yyyy-MM-ddTHH:mm:ss.FFFFFFFK");

    public override string TypeScript(TypeScriptTypes types) => "string";
}

internal sealed class TextConverter<T>(Func<T, string> toText) : PropsConverter<T> where T : class
{
    public override void Write(PropsWriter writer, T value, PropsScope scope) => writer.WriteString(toText(value));

    public override string TypeScript(TypeScriptTypes types) => "string";
}

internal sealed class JsonElementConverter : PropsConverter<JsonElement>
{
    // Written through the serializer rather than as raw text, which could contain an unescaped '<'.
    public override void Write(PropsWriter writer, JsonElement value, PropsScope scope)
    {
        if (value.ValueKind is JsonValueKind.Undefined)
            writer.WriteNull();
        else
            writer.WriteRaw(JsonSerializer.SerializeToUtf8Bytes(value));
    }

    public override string TypeScript(TypeScriptTypes types) => "unknown";
}

internal sealed class UrlConverter : PropsConverter<Url>
{
    internal override GraphShape? GraphShape { get; } = new("url");

    public override bool MayWriteNull => true;

    public override void Write(PropsWriter writer, Url value, PropsScope scope) =>
        writer.WriteString(scope.UrlTo(value.ToString()));

    public override string TypeScript(TypeScriptTypes types) => "string";
}

internal sealed class ContentReferenceConverter : PropsConverter<ContentReference>
{
    internal override GraphShape? GraphShape { get; } = new("reference");

    public override bool MayWriteNull => true;

    public override void Write(PropsWriter writer, ContentReference value, PropsScope scope) =>
        writer.WriteString(scope.UrlTo(value));

    public override string TypeScript(TypeScriptTypes types) => "string";
}

internal sealed class LinkItemConverter : PropsMapper<LinkItem, Link>
{
    internal override GraphShape? GraphShape { get; } = new("link");

    public override Link? Map(LinkItem value, PropsScope scope) =>
        scope.UrlTo(value.Href) is { } href ? new Link(href, value.Text, value.Title, value.Target) : null;
}

/// <summary>A link chosen by an editor.</summary>
/// <param name="Href">The URL.</param>
/// <param name="Text">The link text.</param>
/// <param name="Title">The title attribute.</param>
/// <param name="Target">The target attribute.</param>
public sealed record Link(string Href, string? Text, string? Title, string? Target);

/// <summary>Writes categories by the name shown to visitors.</summary>
internal sealed class CategoryListConverter(CategoryRepository categories) : PropsConverter<CategoryList>
{
    internal override ReadOnlySpan<byte> NullJson => "[]"u8;

    public override void Write(PropsWriter writer, CategoryList value, PropsScope scope)
    {
        writer.WriteStartArray();

        foreach (var id in value)
        {
            if (categories.Get(id) is { } category)
                writer.WriteString(scope.Cms.DescriptionOf(category) is { Length: > 0 } text ? text : category.Name);
        }

        writer.WriteEndArray();
    }

    public override string TypeScript(TypeScriptTypes types) => "string[]";
}
