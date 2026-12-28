using EPiServer.Core;

namespace Neoteric.Barebone;

/// <summary>
/// Replaces the properties of a content type with a model. Derive from <see cref="PropsModel{TContent, TModel}"/>.
/// </summary>
public abstract class PropsModel
{
    private protected PropsModel()
    {
    }

    internal abstract Type ContentType { get; }

    internal abstract Type ModelType { get; }
}

/// <summary>
/// Replaces the properties of <typeparamref name="TContent"/>, and every type derived from it, with those of a model, wherever the
/// content is shown. The model for the most derived type wins.
/// </summary>
/// <remarks>
/// Only for when the data has to look different from the content. To add something to it, a <see cref="PropsExtension{TContent, TValue}"/>
/// is simpler, and works along with a model. So does a <see cref="PageTeaser{TPage, TTeaser}"/>, which has the last word on a page in a
/// content area. Models in <see cref="BareboneOptions.Assemblies"/> are registered automatically, as scoped services.
/// </remarks>
/// <typeparam name="TContent">The content type.</typeparam>
/// <typeparam name="TModel">A class or record. Its properties become props by the same rules as those of content.</typeparam>
public abstract class PropsModel<TContent, TModel> : PropsModel where TContent : IContentData where TModel : class
{
    internal sealed override Type ContentType => typeof(TContent);

    internal sealed override Type ModelType => typeof(TModel);

    /// <summary>Creates the model for one content item.</summary>
    /// <param name="content">The content.</param>
    /// <param name="scope">The current conversion.</param>
    /// <returns>The model.</returns>
    public abstract TModel Create(TContent content, PropsScope scope);
}
