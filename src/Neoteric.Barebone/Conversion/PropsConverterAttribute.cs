namespace Neoteric.Barebone;

/// <summary>Converts a single property, or every value of a type, with a specific converter.</summary>
/// <param name="converterType">
/// A <see cref="PropsConverter{T}"/> for exactly the property's type, or the type with the attribute. A generic type can name
/// an open generic converter, such as <c>typeof(TextsConverter&lt;&gt;)</c>. Its constructor can take singleton services.
/// </param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class | AttributeTargets.Struct)]
public sealed class PropsConverterAttribute(Type converterType) : Attribute
{
    /// <summary>The converter's type.</summary>
    public Type ConverterType { get; } = converterType;
}
