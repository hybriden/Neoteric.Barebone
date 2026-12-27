using Neoteric.Barebone.Json;

namespace Neoteric.Barebone;

/// <summary>A component and the props to render it with.</summary>
/// <param name="Component">The component's name.</param>
/// <param name="Props">Its props.</param>
/// <param name="NestedComponents">
/// The components used further down, without duplicates. Useful for preloading their scripts.
/// </param>
public sealed record ComponentView(string Component, Props Props, IReadOnlyCollection<string> NestedComponents);
