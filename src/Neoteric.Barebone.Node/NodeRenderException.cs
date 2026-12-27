namespace Neoteric.Barebone.Node;

/// <summary>A component failed to render, or Node failed to load the entry. The message is the JavaScript stack trace.</summary>
/// <param name="message">What went wrong.</param>
public sealed class NodeRenderException(string message) : Exception(message);
