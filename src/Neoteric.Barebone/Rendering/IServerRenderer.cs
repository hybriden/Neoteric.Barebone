namespace Neoteric.Barebone;

/// <summary>
/// Renders components to HTML on the server. Register an implementation to enable server-side rendering.
/// </summary>
public interface IServerRenderer
{
    /// <summary>Renders a component.</summary>
    /// <param name="view">The component and its props.</param>
    /// <param name="cancellationToken">
    /// Cancelled when the request is aborted, or after <see cref="BareboneOptions.ServerRenderTimeout"/>.
    /// </param>
    /// <returns>The HTML, or <c>null</c> or an empty string to leave the component to the browser.</returns>
    Task<string?> RenderAsync(ComponentView view, CancellationToken cancellationToken);
}
