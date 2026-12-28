using System.Globalization;
using EPiServer.Core;
using EPiServer.Web;
using EPiServer.Web.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.Conversion;
using Neoteric.Barebone.Json;

namespace Neoteric.Barebone;

/// <summary>The state of one conversion, from the content being rendered down to everything nested in it.</summary>
public sealed class PropsScope
{
    private const int MaxDepth = 32;

    private readonly PropsContracts _contracts;
    private readonly LinkResolver _links;
    private readonly IServiceProvider _services;
    private readonly List<(object Value, ContentReference? Reference, string? EditPath)> _path = [];
    private readonly ContentReference? _edited;
    private readonly HashSet<string> _components = [];

    internal PropsScope(
        PropsContracts contracts,
        LinkResolver links,
        CmsBridge cms,
        IServiceProvider services,
        ILogger logger,
        CultureInfo language,
        ContextMode mode,
        CancellationToken cancellationToken)
    {
        _contracts = contracts;
        _links = links;
        Cms = cms;
        _services = services;
        Logger = logger;
        OmitNulls = contracts.OmitNulls;
        Language = language;
        Mode = mode;
        CancellationToken = cancellationToken;

        if (mode is ContextMode.Edit)
            _edited = services.GetService<IContentRouteHelper>()?.ContentLink;
    }

    /// <summary>The language of the content being rendered.</summary>
    public CultureInfo Language { get; }

    /// <summary>Whether the content is being viewed, previewed or edited.</summary>
    public ContextMode Mode { get; }

    /// <summary>Cancelled when the request is aborted.</summary>
    public CancellationToken CancellationToken { get; }

    internal ILogger Logger { get; }

    internal CmsBridge Cms { get; }

    internal bool OmitNulls { get; }

#if CMS13
    /// <summary>The section whose nodes are being written along with it.</summary>
    internal EPiServer.VisualBuilder.SectionData? ComposedSection { get; set; }
#endif

    internal IReadOnlyCollection<string> Components => _components;

    /// <summary>
    /// What goes before the names of the properties of the content being written, for an editor to find them. That is nothing for the
    /// content that is open in the editor, and <c>Teaser.</c> for the block in its property by that name. It is <c>null</c> for what cannot
    /// be edited from there, such as the blocks in its content areas.
    /// </summary>
    internal string? EditPath => _path.Count == 0 ? null : _path[^1].EditPath;

    /// <summary>What to add to <see cref="EditPath"/> for the next nested content, if it belongs to the one being written.</summary>
    internal string? EditStep { get; set; }

    /// <summary>Gets the URL of content, if the visitor may see it.</summary>
    /// <param name="reference">The content.</param>
    /// <returns>The URL, or <c>null</c> if the content is missing or hidden.</returns>
    public string? UrlTo(ContentReference? reference) => _links.Resolve(reference);

    /// <summary>Gets the public form of a URL stored by the CMS, if the visitor may see what it points to.</summary>
    /// <param name="storedUrl">A permanent link, or any other URL.</param>
    /// <returns>The URL, or <c>null</c> if it points to missing or hidden content.</returns>
    public string? UrlTo(string? storedUrl) => _links.Resolve(storedUrl);

    /// <summary>Writes a value with the converter for <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">The type that decides the converter.</typeparam>
    /// <param name="writer">The writer to write to.</param>
    /// <param name="value">The value.</param>
    public void Write<T>(PropsWriter writer, T? value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _contracts.GetRequiredConverter<T>().WriteOrNull(writer, value, this);
    }

    internal T Get<T>(Type type) => (T)_services.GetRequiredService(type);

    internal void AddComponent(string name) => _components.Add(name);

    internal PropsContract ContractFor(IContentData content) => _contracts.GetForContent(content);

    internal PropsConverter? ConverterFor(Type type) => _contracts.GetConverter(type);

    /// <summary>
    /// Steps into a nested object. Refuses if it is already being written further up, which happens when editors put two
    /// shared blocks in each other, or if the nesting is unreasonably deep.
    /// </summary>
    internal bool TryEnter(object value)
    {
        var reference = (value as IContent)?.ContentLink;
        var step = EditStep;
        EditStep = null;

        if (IsInside(value, reference))
        {
            Log.CycleBroken(Logger, value.GetType().Name, reference);
            return false;
        }

        if (_path.Count == MaxDepth)
        {
            Log.TooDeep(Logger, value.GetType().Name, MaxDepth);
            return false;
        }

        _path.Add((value, reference, Mode is ContextMode.Edit ? EditPathOf(reference, step) : null));
        return true;
    }

    private string? EditPathOf(ContentReference? reference, string? step)
    {
        if (step is not null)
            return EditPath is { } path ? path + step : null;

        var isEdited = ContentReference.IsNullOrEmpty(_edited) ? _path.Count == 0 : IsSameContent(reference, _edited);
        return isEdited ? "" : null;
    }

    /// <summary>Whether this is already being written further up.</summary>
    internal bool IsInside(object value) => IsInside(value, (value as IContent)?.ContentLink);

    private bool IsInside(object value, ContentReference? reference)
    {
        foreach (var (ancestor, ancestorReference, _) in _path)
        {
            if (ReferenceEquals(ancestor, value) || IsSameContent(reference, ancestorReference))
                return true;
        }

        return false;
    }

    internal void Leave() => _path.RemoveAt(_path.Count - 1);

    internal Checkpoint Mark(PropsWriter writer) => new(writer.Mark(), _path.Count);

    /// <summary>Discards everything written since the checkpoint, as if it had never been attempted.</summary>
    internal void Rewind(PropsWriter writer, Checkpoint checkpoint)
    {
        writer.Rewind(checkpoint.Writer);
        EditStep = null;
        _path.RemoveRange(checkpoint.PathLength, _path.Count - checkpoint.PathLength);
    }

    private static bool IsSameContent(ContentReference? reference, ContentReference? ancestor) =>
        !ContentReference.IsNullOrEmpty(reference) && reference!.CompareToIgnoreWorkID(ancestor);

    internal readonly record struct Checkpoint(PropsWriter.Checkpoint Writer, int PathLength);
}
