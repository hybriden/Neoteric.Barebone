using EPiServer.Core;

namespace Neoteric.Barebone;

/// <summary>Turns content into React views.</summary>
public interface IReactViewFactory
{
    /// <summary>Converts content, and everything in it, to the props of a React component.</summary>
    /// <param name="content">The page, block or other content to render.</param>
    /// <param name="model">Data to add as the <c>customContent</c> prop, such as search results.</param>
    /// <param name="component">The component to render with, if not the one named after the content type.</param>
    /// <param name="cancellationToken">Cancelled when the request is aborted.</param>
    /// <returns>The view.</returns>
    ValueTask<ReactView> CreateAsync(
        IContentData content, object? model = null, string? component = null, CancellationToken cancellationToken = default);

    /// <summary>Creates the view for a component that is not content, such as a header.</summary>
    /// <param name="component">The component's name.</param>
    /// <param name="model">Its props: an object or a dictionary, converted by the same rules as content.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <returns>The view.</returns>
    ReactView Create(string component, object model, CancellationToken cancellationToken = default);
}
