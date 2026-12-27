using EPiServer.Core;

namespace Neoteric.Barebone;

/// <summary>
/// Supplies the data every page shares, such as navigation. Derive from <see cref="PageContext{TContext}"/>.
/// </summary>
public abstract class PageContext
{
    private protected PageContext()
    {
    }

    internal abstract Type ContextType { get; }

    internal abstract ValueTask<object?> CreateObjectAsync(PageData page, CancellationToken cancellationToken);
}

/// <summary>
/// Supplies the data every page shares, written as the <c>context</c> prop of the page being rendered.
/// </summary>
/// <remarks>
/// At most one can exist. It is registered automatically from <see cref="BareboneOptions.Assemblies"/>, and is scoped,
/// so it can depend on request services.
/// </remarks>
/// <typeparam name="TContext">The type of the shared data.</typeparam>
public abstract class PageContext<TContext> : PageContext where TContext : class
{
    internal sealed override Type ContextType => typeof(TContext);

    /// <summary>Creates the shared data for one page.</summary>
    /// <param name="page">The page being rendered.</param>
    /// <param name="cancellationToken">Cancelled when the request is aborted.</param>
    /// <returns>The shared data.</returns>
    public abstract ValueTask<TContext?> CreateAsync(PageData page, CancellationToken cancellationToken);

    internal sealed override async ValueTask<object?> CreateObjectAsync(PageData page, CancellationToken cancellationToken) =>
        await CreateAsync(page, cancellationToken).ConfigureAwait(false);
}
