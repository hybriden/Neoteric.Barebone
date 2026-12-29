using Neoteric.Barebone.Json;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone;

/// <summary>
/// Converts values of one .NET type to JSON, and describes that JSON in TypeScript.
/// Derive from <see cref="PropsConverter{T}"/> or, more simply, <see cref="PropsMapper{T, TModel}"/>.
/// </summary>
public abstract class PropsConverter
{
    private protected PropsConverter()
    {
    }

    /// <summary>The type this converter handles.</summary>
    public abstract Type ValueType { get; }

    /// <summary>Whether a value that is not <c>null</c> can still be written as <c>null</c>.</summary>
    public virtual bool MayWriteNull => false;

    /// <summary>What a <c>null</c> value is written as.</summary>
    internal virtual ReadOnlySpan<byte> NullJson => "null"u8;

    /// <summary>Whether <c>null</c> is replaced by an empty value, so that consumers never see it.</summary>
    internal bool HidesNull => !NullJson.SequenceEqual("null"u8);

    /// <summary>Describes the written JSON as a TypeScript type.</summary>
    /// <param name="types">Resolves the TypeScript names of other types.</param>
    /// <returns>A TypeScript type expression.</returns>
    public abstract string TypeScript(TypeScriptTypes types);

    /// <summary>Whether this converter was derived from the type itself, rather than written for it.</summary>
    internal virtual bool IsGenerated => false;

    /// <summary>Whether what it writes is an object with the properties of the type.</summary>
    internal virtual bool WritesProperties => false;

    /// <summary>What Optimizely Graph has that this can be made from, or <c>null</c> if it takes the converter itself.</summary>
    internal virtual GraphShape? GraphShape => null;

    internal abstract void WriteObject(PropsWriter writer, object value, PropsScope scope);
}

/// <summary>Converts values of type <typeparamref name="T"/> to JSON.</summary>
/// <typeparam name="T">The type to convert.</typeparam>
public abstract class PropsConverter<T> : PropsConverter
{
    /// <inheritdoc/>
    public sealed override Type ValueType => typeof(T);

    /// <summary>Writes exactly one JSON value.</summary>
    /// <param name="writer">The writer to write to.</param>
    /// <param name="value">The value, never <c>null</c>.</param>
    /// <param name="scope">The current conversion.</param>
    public abstract void Write(PropsWriter writer, T value, PropsScope scope);

    internal sealed override void WriteObject(PropsWriter writer, object value, PropsScope scope) =>
        Write(writer, (T)value, scope);

    internal void WriteOrNull(PropsWriter writer, T? value, PropsScope scope)
    {
        if (value is null)
            writer.WriteRaw(NullJson);
        else
            Write(writer, value, scope);
    }
}

/// <summary>
/// Converts <typeparamref name="T"/> by mapping it to a model, whose JSON and TypeScript are then derived as usual.
/// </summary>
/// <typeparam name="T">The type to convert.</typeparam>
/// <typeparam name="TModel">The model to write in its place.</typeparam>
public abstract class PropsMapper<T, TModel> : PropsConverter<T>
{
    /// <inheritdoc/>
    public sealed override bool MayWriteNull => true;

    /// <summary>Maps a value to its model.</summary>
    /// <param name="value">The value, never <c>null</c>.</param>
    /// <param name="scope">The current conversion.</param>
    /// <returns>The model, or <c>null</c> to write a JSON <c>null</c>.</returns>
    public abstract TModel? Map(T value, PropsScope scope);

    /// <inheritdoc/>
    public sealed override void Write(PropsWriter writer, T value, PropsScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        scope.Write(writer, Map(value, scope));
    }

    /// <inheritdoc/>
    public sealed override string TypeScript(TypeScriptTypes types)
    {
        ArgumentNullException.ThrowIfNull(types);
        return types.Of<TModel>();
    }
}
