using EPiServer.Core;
using Neoteric.Barebone.Contracts;

namespace Neoteric.Barebone.TypeScript;

/// <summary>Names .NET types in TypeScript, keeping track of the interfaces that need to be declared.</summary>
public sealed class TypeScriptTypes
{
    internal const string ContentAreaItem = "ContentAreaItem";

    private readonly PropsContracts _contracts;
    private readonly IReadOnlyList<Type> _contentTypes;
    private readonly Dictionary<Type, string> _names = [];
    private readonly HashSet<string> _taken;
    private readonly Queue<Type> _undeclared = [];

    internal TypeScriptTypes(PropsContracts contracts, IReadOnlyList<Type> contentTypes, IEnumerable<string> reservedNames)
    {
        _contracts = contracts;
        _contentTypes = contentTypes;
        _taken = [.. reservedNames];
    }

    /// <summary>Gets the TypeScript for a .NET type, declaring an interface for it if it needs one.</summary>
    /// <typeparam name="T">The .NET type.</typeparam>
    /// <returns>A TypeScript type expression.</returns>
    public string Of<T>() => Of(typeof(T));

    internal bool OmitNulls => _contracts.OmitNulls;

    internal string Of(Type type) => _contracts.GetRequiredConverter(type).TypeScript(this);

    internal bool TryDequeue(out Type? type) => _undeclared.TryDequeue(out type);

    /// <summary>
    /// Refers to a type by name. Content is written by its actual type, so a content type that others derive from is a
    /// union of all it could turn out to be.
    /// </summary>
    internal string Reference(Type type)
    {
        if (!typeof(IContentData).IsAssignableFrom(type))
            return Declare(type);

        var possible = _contentTypes.Where(type.IsAssignableFrom).Select(Declare).ToList();
        if (possible.Count == 0)
            return type.IsAbstract ? "unknown" : Declare(type);

        return string.Join(" | ", possible);
    }

    internal string Declare(Type type)
    {
        if (_names.TryGetValue(type, out var name))
            return name;

        var baseName = NameOf(type);
        name = baseName;
        for (var i = 2; !_taken.Add(name); i++)
            name = $"{baseName}{i}";

        _names.Add(type, name);
        _undeclared.Enqueue(type);
        return name;
    }

    // A class inside of a generic one is generic too, though its name does not show it.
    private static string NameOf(Type type) =>
        type.IsGenericType
            ? $"{type.Name.Split('`')[0]}Of{string.Concat(type.GenericTypeArguments.Select(NameOf))}"
            : type.Name.Replace("[]", "Array", StringComparison.Ordinal);
}
