using System.Globalization;
using System.Text;
using System.Text.Json;
using EPiServer.Core;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.Json;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone.Conversion;

// Converters for families of types. PropsContracts closes them over a specific type the first time it is needed.

internal sealed class NullableConverter<T>(PropsConverter<T> inner) : PropsConverter<T?> where T : struct
{
    internal override bool IsGenerated => true;

    internal override GraphShape? GraphShape => inner.GraphShape;

    public override bool MayWriteNull => true;

    public override void Write(PropsWriter writer, T? value, PropsScope scope) =>
        inner.WriteOrNull(writer, value.GetValueOrDefault(), scope);

    public override string TypeScript(TypeScriptTypes types) => inner.TypeScript(types);
}

internal sealed class UpcastConverter<T, TBase>(PropsConverter<TBase> inner) : PropsConverter<T> where T : class, TBase
{
    internal override bool IsGenerated => true;

    internal override GraphShape? GraphShape => inner.GraphShape;

    public override bool MayWriteNull => inner.MayWriteNull;

    internal override ReadOnlySpan<byte> NullJson => inner.NullJson;

    public override void Write(PropsWriter writer, T value, PropsScope scope) => inner.Write(writer, value, scope);

    public override string TypeScript(TypeScriptTypes types) => inner.TypeScript(types);
}

internal sealed class EnumConverter<T> : PropsConverter<T> where T : struct, Enum
{
    internal override bool IsGenerated => true;

    internal override GraphShape? GraphShape { get; } = typeof(T).IsDefined(typeof(FlagsAttribute), false)
        ? null
        : new("enum", $"{{ {string.Join(", ", Enum.GetValues<T>().Distinct().Select(value => $"{JsonSerializer.Serialize(value.ToString("D"))}: {JsonSerializer.Serialize(value.ToString())}"))} }}");

    public override void Write(PropsWriter writer, T value, PropsScope scope) => writer.WriteString(value.ToString());

    public override string TypeScript(TypeScriptTypes types) =>
        typeof(T).IsDefined(typeof(FlagsAttribute), false) || Enum.GetNames<T>().Length == 0
            ? "string"
            : string.Join(" | ", Enum.GetNames<T>().Select(name => JsonSerializer.Serialize(name)));
}

internal sealed class EnumNumberConverter<T> : PropsConverter<T> where T : struct, Enum
{
    internal override bool IsGenerated => true;

    internal override GraphShape? GraphShape { get; } = new("int");

    public override void Write(PropsWriter writer, T value, PropsScope scope) =>
        writer.WriteRaw(Encoding.UTF8.GetBytes(value.ToString("D")));

    public override string TypeScript(TypeScriptTypes types) =>
        typeof(T).IsDefined(typeof(FlagsAttribute), false) || Enum.GetNames<T>().Length == 0
            ? "number"
            : string.Join(" | ", Enum.GetValues<T>().Distinct().Select(value => value.ToString("D")));
}

/// <summary>
/// Writes a list as an array. A missing list is an empty one, and missing elements are left out. So is content that fails, without
/// affecting the rest.
/// </summary>
internal sealed class ListConverter<TList, T>(PropsConverter<T> element) : PropsConverter<TList> where TList : IEnumerable<T>
{
    private static readonly bool HoldsContent = typeof(IContentData).IsAssignableFrom(typeof(T));

    internal override bool IsGenerated => true;

    internal override GraphShape? GraphShape => element.GraphShape?.ToList();

    internal override ReadOnlySpan<byte> NullJson => "[]"u8;

    public override void Write(PropsWriter writer, TList value, PropsScope scope)
    {
        writer.WriteStartArray();

        foreach (var item in value)
        {
            var before = writer.Mark();
            if (HoldsContent)
                WriteContent(writer, item, scope);
            else
                element.WriteOrNull(writer, item, scope);

            // Links to hidden content are written as null. In a list, they are simply not there.
            if (writer.IsNullSince(before))
                writer.Rewind(before);
        }

        writer.WriteEndArray();
    }

    private void WriteContent(PropsWriter writer, T? item, PropsScope scope)
    {
        var checkpoint = scope.Mark(writer);
        try
        {
            element.WriteOrNull(writer, item, scope);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.ContentFailed(scope.Logger, exception, typeof(T).Name);
            scope.Rewind(writer, checkpoint);
        }
    }

    public override string TypeScript(TypeScriptTypes types)
    {
        var type = element.TypeScript(types);
        return type.Contains(' ', StringComparison.Ordinal) ? $"({type})[]" : $"{type}[]";
    }
}

internal sealed class DictionaryConverter<TDictionary, TKey, T>(PropsConverter<T> element) : PropsConverter<TDictionary>
    where TDictionary : IEnumerable<KeyValuePair<TKey, T>>
    where TKey : notnull
{
    internal override bool IsGenerated => true;

    internal override ReadOnlySpan<byte> NullJson => "{}"u8;

    public override void Write(PropsWriter writer, TDictionary value, PropsScope scope)
    {
        writer.WriteStartObject();

        foreach (var (key, item) in value)
        {
            var before = writer.Mark();
            writer.WriteName(key as string ?? string.Create(CultureInfo.InvariantCulture, $"{key}"));
            var start = writer.Mark();
            element.WriteOrNull(writer, item, scope);

            if (scope.OmitNulls && writer.IsNullSince(start))
                writer.Rewind(before);
        }

        writer.WriteEndObject();
    }

    public override string TypeScript(TypeScriptTypes types)
    {
        var mayBeNull = !types.OmitNulls && !element.HidesNull && (element.MayWriteNull || !typeof(T).IsValueType);
        return $"Record<string, {element.TypeScript(types)}{(mayBeNull ? " | null" : "")}>";
    }
}

/// <summary>Writes a value declared as <see cref="object"/> as whatever it turns out to be.</summary>
internal sealed class RuntimeTypeConverter : PropsConverter<object>
{
    internal override bool IsGenerated => true;

    public override void Write(PropsWriter writer, object value, PropsScope scope)
    {
        if (value.GetType() == typeof(object))
        {
            writer.WriteRaw("{}"u8);
            return;
        }

        var converter = scope.ConverterFor(value.GetType())
            ?? throw new NotSupportedException($"There is no converter for {value.GetType()}.");
        converter.WriteObject(writer, value, scope);
    }

    public override string TypeScript(TypeScriptTypes types) => "unknown";
}

/// <summary>Writes a plain model by its declared type.</summary>
internal sealed class ObjectConverter<T>(PropsContracts contracts) : PropsConverter<T>
{
    // Not built until used, so that types can refer to themselves.
    private PropsContract? _contract;

    internal override bool IsGenerated => true;

    internal override bool WritesProperties => true;

    public override void Write(PropsWriter writer, T value, PropsScope scope)
    {
        if (!scope.TryEnter(value!))
        {
            writer.WriteNull();
            return;
        }

        (_contract ??= contracts.Get(typeof(T))).Write(writer, value!, scope);
        scope.Leave();
    }

    public override string TypeScript(TypeScriptTypes types) => types.Reference(typeof(T));
}

/// <summary>Writes nested content by its actual type.</summary>
internal sealed class ContentConverter<T> : PropsConverter<T> where T : IContentData
{
    internal override bool IsGenerated => true;

    internal override GraphShape? GraphShape { get; } = typeof(BlockData).IsAssignableFrom(typeof(T)) && !typeof(T).IsAbstract
        ? new("block", JsonSerializer.Serialize(typeof(T).Name), typeof(T))
        : null;

    public override void Write(PropsWriter writer, T value, PropsScope scope)
    {
        if (!scope.TryEnter(value))
        {
            writer.WriteNull();
            return;
        }

        scope.ContractFor(value).Write(writer, value, scope);
        scope.Leave();
    }

    public override string TypeScript(TypeScriptTypes types) => types.Reference(typeof(T));
}
