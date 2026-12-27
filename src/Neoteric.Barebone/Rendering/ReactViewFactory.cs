using EPiServer.Core;
using EPiServer.Web;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.Conversion;
using Neoteric.Barebone.Json;

namespace Neoteric.Barebone;

internal sealed class ReactViewFactory(
    PropsContracts contracts,
    LinkResolver links,
    CmsBridge cms,
    IServiceProvider services,
    IContextModeResolver contextMode,
    IContentLanguageAccessor currentLanguage,
    ILogger<ReactViewFactory> logger,
    PageContext? pageContext = null) : IReactViewFactory
{
    public const string ContextName = "context";
    public const string ModelName = "customContent";

    public async ValueTask<ReactView> CreateAsync(
        IContentData content, object? model = null, string? component = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        // The only part that waits for anything. The conversion itself is synchronous, since the CMS is.
        var context = content is PageData page && pageContext is not null
            ? await CreateContextAsync(pageContext, page, cancellationToken).ConfigureAwait(false)
            : null;

        var contract = contracts.GetForContent(content);
        if (model is not null && Array.Exists(contract.Members, member => member.Name == ModelName))
            throw new InvalidOperationException($"{contract.Type} already has a '{ModelName}' prop, so a model cannot be passed as well.");

        var language = (content as ILocale)?.Language ?? currentLanguage.Language;
        var scope = new PropsScope(contracts, links, cms, services, logger, language, contextMode.CurrentMode, cancellationToken);

        using var writer = new PropsWriter();
        scope.TryEnter(content);
        writer.WriteStartObject();
        contract.WriteMembers(writer, content, scope);

        if (content is PageData && pageContext is not null)
        {
            WriteContext(writer, content, context, scope);
        }

        if (model is not null)
        {
            writer.WriteName(ModelName);
            scope.Write(writer, model);
        }

        writer.WriteEndObject();

        return new ReactView(component ?? contract.Component, new ReactProps(writer.Written.ToArray()), scope.Components);
    }

    public ReactView Create(string component, object model, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(component);
        ArgumentNullException.ThrowIfNull(model);

        var scope = new PropsScope(
            contracts, links, cms, services, logger, currentLanguage.Language, contextMode.CurrentMode, cancellationToken);

        using var writer = new PropsWriter();
        scope.Write(writer, model);

        return new ReactView(component, new ReactProps(writer.Written.ToArray()), scope.Components);
    }

    private async ValueTask<object?> CreateContextAsync(PageContext source, PageData page, CancellationToken cancellationToken)
    {
        try
        {
            return await source.CreateObjectAsync(page, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.ContextFailed(logger, exception, page.GetType().Name);
            return null;
        }
    }

    /// <summary>A page without its shared data beats no page, so failures here are contained as well.</summary>
    private void WriteContext(PropsWriter writer, IContentData page, object? context, PropsScope scope)
    {
        writer.WriteName(ContextName);
        var checkpoint = scope.Mark(writer);

        try
        {
            if (context is not null)
            {
                contracts.GetRequiredConverter(pageContext!.ContextType).WriteObject(writer, context, scope);
                return;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.ContextFailed(logger, exception, page.GetType().Name);
            scope.Rewind(writer, checkpoint);
        }

        writer.WriteNull();
    }
}
