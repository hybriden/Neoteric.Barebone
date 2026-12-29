using EPiServer.Core;
using EPiServer.Web;
using Neoteric.Barebone.Json;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone.Conversion;

/// <summary>
/// Writes the items the visitor may see. One that fails to load or convert is left out, without affecting the rest.
/// </summary>
internal sealed class ContentAreaConverter(IContentAreaLoader loader) : PropsConverter<ContentArea>
{
    internal override GraphShape? GraphShape { get; } = new("area");

    internal override ReadOnlySpan<byte> NullJson => "[]"u8;

    public override void Write(PropsWriter writer, ContentArea value, PropsScope scope)
    {
        writer.WriteStartArray();

        foreach (var item in scope.Cms.VisibleItems(value, scope.Mode))
        {
            scope.CancellationToken.ThrowIfCancellationRequested();

            var checkpoint = scope.Mark(writer);
            try
            {
                if (loader.LoadContent(item) is { } content)
                    ContentItem.TryWrite(writer, content, loader.LoadDisplayOption(item)?.Id, scope);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Log.ItemFailed(scope.Logger, exception, item.ContentLink);
                scope.Rewind(writer, checkpoint);
            }
        }

        writer.WriteEndArray();
    }

    public override string TypeScript(TypeScriptTypes types) => $"{TypeScriptTypes.ContentAreaItem}[]";
}

internal sealed class ContentAreaItemConverter(IContentAreaLoader loader) : PropsConverter<ContentAreaItem>
{
    internal override GraphShape? GraphShape { get; } = new("item");

    public override bool MayWriteNull => true;

    public override void Write(PropsWriter writer, ContentAreaItem value, PropsScope scope)
    {
        if (loader.LoadContent(value) is not { } content
            || !ContentItem.TryWrite(writer, content, loader.LoadDisplayOption(value)?.Id, scope))
        {
            writer.WriteNull();
        }
    }

    public override string TypeScript(TypeScriptTypes types) => TypeScriptTypes.ContentAreaItem;
}

/// <summary>Writes content together with the name of the component that renders it.</summary>
internal static class ContentItem
{
    private static readonly JsonName ComponentName = new("componentName");
    private static readonly JsonName ContentUrl = new("contentUrl");
    private static readonly JsonName DisplayOption = new("displayOption");
    private static readonly JsonName Content = new("content");

    /// <returns><c>false</c>, having written nothing, if the content is already being written further up.</returns>
    public static bool TryWrite(PropsWriter writer, IContentData content, string? displayOption, PropsScope scope)
    {
        if (!scope.TryEnter(content))
            return false;

        var contract = scope.ContractFor(content);
        var component = contract.Teaser?.Component ?? contract.Component;
        scope.AddComponent(component);

        writer.WriteStartObject();
        writer.WriteName(ComponentName);
        writer.WriteString(component);

        if (displayOption is not null)
        {
            writer.WriteName(DisplayOption);
            writer.WriteString(displayOption);
        }

        if (contract.Teaser is { } teaser)
        {
            writer.WriteName(ContentUrl);
            writer.WriteString(scope.UrlTo(((IContent)content).ContentLink));
            writer.WriteName(Content);
            teaser.Write(writer, content, scope);
        }
        else
        {
            writer.WriteName(Content);
            contract.Write(writer, content, scope);
        }

        writer.WriteEndObject();
        scope.Leave();
        return true;
    }
}
