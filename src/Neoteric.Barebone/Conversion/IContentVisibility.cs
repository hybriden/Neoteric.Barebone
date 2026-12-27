using EPiServer.Core;

namespace Neoteric.Barebone;

/// <summary>
/// Decides whether the current visitor may see content that is linked to. Links to hidden content are left out.
/// </summary>
public interface IContentVisibility
{
    /// <summary>Determines whether the current visitor may see the content.</summary>
    /// <param name="content">The content linked to.</param>
    /// <returns><c>true</c> if a link to it may be shown.</returns>
    bool IsVisible(IContent content);
}
