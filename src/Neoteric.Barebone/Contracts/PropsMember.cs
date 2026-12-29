using System.Reflection;
using EPiServer.Core;
using Neoteric.Barebone.Json;

namespace Neoteric.Barebone.Contracts;

/// <summary>One prop of a contract: how to write it, and what TypeScript should call it.</summary>
internal abstract class PropsMember(string name, PropsConverter converter, bool nullable)
{
    private readonly JsonName _encodedName = new(name);

    public string Name { get; } = name;

    public PropsConverter Converter { get; } = converter;

    /// <summary>Whether consumers must expect <c>null</c>.</summary>
    public bool Nullable { get; } = !converter.HidesNull && (nullable || converter.MayWriteNull);

    /// <summary>Whether this is something the CMS knows about every item of its kind, rather than a property.</summary>
    public bool IsStandard { get; init; }

    /// <summary>The name of the CMS property behind this prop, if there is one. Editors can edit those on the page.</summary>
    public virtual string? StoredName => null;

    public void Write(PropsWriter writer, object owner, PropsScope scope)
    {
        var before = writer.Mark();
        writer.WriteName(_encodedName);
        var value = writer.Mark();
        WriteValue(writer, owner, scope);

        // Only known afterwards: a link, say, is null when what it points to is hidden.
        if (scope.OmitNulls && writer.IsNullSince(value))
            writer.Rewind(before);
    }

    /// <summary>Writes the prop as <c>null</c>, or as the empty value that stands in for it.</summary>
    public void WriteNull(PropsWriter writer, PropsScope scope)
    {
        if (scope.OmitNulls && !Converter.HidesNull)
            return;

        writer.WriteName(_encodedName);
        writer.WriteRaw(Converter.NullJson);
    }

    protected abstract void WriteValue(PropsWriter writer, object owner, PropsScope scope);
}

/// <summary>A prop computed by a function.</summary>
internal sealed class ComputedMember<TOwner, T>(
    string name, PropsConverter<T> converter, bool nullable, Func<TOwner, PropsScope, T?> getValue)
    : PropsMember(name, converter, nullable)
{
    protected override void WriteValue(PropsWriter writer, object owner, PropsScope scope) =>
        converter.WriteOrNull(writer, getValue((TOwner)owner, scope), scope);
}

/// <summary>A prop read from a .NET property.</summary>
/// <remarks>
/// The CMS serves content as proxies that intercept auto-properties and look the value up by name. For those, this goes
/// straight to the stored value and skips the interceptor. A property with a getter of its own always has it called.
/// </remarks>
internal sealed class PropertyMember<TOwner, T>(
    string name, PropertyInfo property, PropsConverter<T> converter, bool nullable, bool stored)
    : PropsMember(name, converter, nullable)
{
    private readonly Func<TOwner, T?> _getter = typeof(TOwner).IsValueType
        ? owner => (T?)property.GetValue(owner)
        : property.GetMethod!.CreateDelegate<Func<TOwner, T?>>();

    private readonly string? _editStep = stored && typeof(BlockData).IsAssignableFrom(typeof(T)) ? $"{property.Name}." : null;

    public override string? StoredName { get; } = stored ? property.Name : null;

    protected override void WriteValue(PropsWriter writer, object owner, PropsScope scope)
    {
        var value = Read(owner);
        if (_editStep is not null)
            scope.EditStep = _editStep;

        converter.WriteOrNull(writer, value, scope);
        scope.EditStep = null;
    }

    private T? Read(object owner)
    {
        if (StoredName is not null && ((IContentData)owner).Property[StoredName] is { } stored)
        {
            switch (stored.Value)
            {
                case T value:
                    return value;
                case null:
                    return default;
            }
        }

        // No stored value, as for content created in a test, or one the CMS adapts on the way out, such as an enum.
        return _getter((TOwner)owner);
    }
}
