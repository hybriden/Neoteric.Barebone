using System.Reflection;

namespace Neoteric.Barebone;

/// <summary>Configures how content is turned into props.</summary>
public sealed class BareboneOptions
{
    internal List<Type> Converters { get; } = [];

    internal List<Type> TypeScriptModels { get; } = [];

    /// <summary>
    /// The assemblies that hold content types, extensions, models, teasers and the page context.
    /// Defaults to the entry assembly; add any others the solution keeps them in.
    /// </summary>
    public ISet<Assembly> Assemblies { get; } =
        Assembly.GetEntryAssembly() is { } entry ? new HashSet<Assembly> { entry } : [];

    /// <summary>Names the component for a content type. Defaults to the type's name.</summary>
    public Func<Type, string> ComponentName { get; set; } = static type => type.Name;

    /// <summary>
    /// Names the component for a page type in a content area.
    /// By default <c>ArticlePage</c> becomes <c>ArticleTeaser</c>.
    /// </summary>
    public Func<Type, string> TeaserName { get; set; } = static type =>
        (type.Name.EndsWith("Page", StringComparison.Ordinal) ? type.Name[..^4] : type.Name) + "Teaser";

    /// <summary>
    /// Where to write the TypeScript definitions when the application starts, or <c>null</c> not to.
    /// Meant for development. The file is left alone when nothing has changed. To write them when the site is built instead,
    /// set the MSBuild property <c>BareboneTypeScript</c> to the path.
    /// </summary>
    public string? TypeScriptPath { get; set; }

    /// <summary>Writes enums as numbers, like System.Text.Json does by default, instead of by name.</summary>
    public bool EnumsAsNumbers { get; set; }

    /// <summary>
    /// Leaves out props without a value, instead of writing them as <c>null</c>, and makes them optional in TypeScript.
    /// The default values of a component then apply to them, since those only replace <c>undefined</c>.
    /// </summary>
    public bool OmitNulls { get; set; }

    /// <summary>How long to wait for server-side rendering before leaving a component to the browser.</summary>
    public TimeSpan ServerRenderTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Where <c>&lt;component-assets&gt;</c> finds the scripts and style sheets.</summary>
    public AssetOptions Assets { get; } = new();

    /// <summary>Uses a converter for every value of its type, replacing any built-in one.</summary>
    /// <typeparam name="TConverter">The converter. Its constructor can take singleton services.</typeparam>
    /// <returns>These options.</returns>
    public BareboneOptions AddConverter<TConverter>() where TConverter : PropsConverter
    {
        Converters.Add(typeof(TConverter));
        return this;
    }

    /// <summary>
    /// Includes a model in the TypeScript definitions. Only needed for models no content type refers to,
    /// such as those a controller passes to <see cref="IViewFactory.CreateAsync"/>.
    /// </summary>
    /// <typeparam name="TModel">The model.</typeparam>
    /// <returns>These options.</returns>
    public BareboneOptions AddTypeScriptModel<TModel>() => AddTypeScriptModels(typeof(TModel));

    /// <summary>Includes models in the TypeScript definitions, for example every type with an attribute of your own.</summary>
    /// <param name="models">The models.</param>
    /// <returns>These options.</returns>
    public BareboneOptions AddTypeScriptModels(params IEnumerable<Type> models)
    {
        TypeScriptModels.AddRange(models);
        return this;
    }
}
