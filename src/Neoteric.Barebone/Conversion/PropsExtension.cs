using EPiServer.Core;

namespace Neoteric.Barebone;

/// <summary>
/// Adds a computed prop to a content type. Derive from <see cref="PropsExtension{TContent, TValue}"/>.
/// </summary>
public abstract class PropsExtension
{
    private protected PropsExtension()
    {
    }

    /// <summary>The name of the prop. Defaults to <c>customContent</c>.</summary>
    public virtual string Name => "customContent";

    internal abstract Type ContentType { get; }

    internal abstract Type PropType { get; }
}

/// <summary>
/// Adds a computed prop to <typeparamref name="TContent"/> and every type derived from it.
/// </summary>
/// <remarks>
/// Extensions in <see cref="BareboneOptions.Assemblies"/> are registered automatically, as scoped services.
/// </remarks>
/// <typeparam name="TContent">The content type to extend.</typeparam>
/// <typeparam name="TValue">The type of the prop.</typeparam>
public abstract class PropsExtension<TContent, TValue> : PropsExtension where TContent : IContentData
{
    internal sealed override Type ContentType => typeof(TContent);

    internal sealed override Type PropType => typeof(TValue);

    /// <summary>Computes the prop for one content item.</summary>
    /// <param name="content">The content.</param>
    /// <param name="scope">The current conversion.</param>
    /// <returns>The value to write.</returns>
    public abstract TValue? GetValue(TContent content, PropsScope scope);
}

/// <summary>
/// Replaces a page's props when it is shown in a content area. Derive from <see cref="PageTeaser{TPage, TTeaser}"/>.
/// </summary>
public abstract class PageTeaser
{
    private protected PageTeaser()
    {
    }

    internal abstract Type PageType { get; }

    internal abstract Type TeaserType { get; }
}

/// <summary>
/// Replaces the props of <typeparamref name="TPage"/>, and every type derived from it, when shown in a content area.
/// The teaser for the most derived type wins.
/// </summary>
/// <remarks>
/// Teasers in <see cref="BareboneOptions.Assemblies"/> are registered automatically, as scoped services.
/// </remarks>
/// <typeparam name="TPage">The page type.</typeparam>
/// <typeparam name="TTeaser">The model written in place of the page.</typeparam>
public abstract class PageTeaser<TPage, TTeaser> : PageTeaser where TPage : PageData where TTeaser : class
{
    internal sealed override Type PageType => typeof(TPage);

    internal sealed override Type TeaserType => typeof(TTeaser);

    /// <summary>Creates the teaser for one page.</summary>
    /// <param name="page">The page.</param>
    /// <param name="scope">The current conversion.</param>
    /// <returns>The teaser.</returns>
    public abstract TTeaser Create(TPage page, PropsScope scope);
}
