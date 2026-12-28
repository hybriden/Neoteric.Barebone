using EPiServer.Core;
using EPiServer.VisualBuilder;
using EPiServer.VisualBuilder.Compositions;
using EPiServer.Web;
using Neoteric.Barebone.Json;
using Neoteric.Barebone.TypeScript;

#pragma warning disable CA1304 // Newer CMS versions can be told the language as well, but find it themselves when they are not.

namespace Neoteric.Barebone.Conversion;

/// <summary>Gets the layout an editor has put together in Visual Builder, with the content in place.</summary>
internal static class Compositions
{
    public static CompositionNode? Of(ExperienceData experience, PropsScope scope) =>
        Mapper(scope).ToComposition(experience, OnlyPublished(scope));

    /// <summary>
    /// Only for a section shown by itself. Within an experience the nodes are already there, and only shared sections can
    /// be mapped at all.
    /// </summary>
    public static CompositionNode? Of(SectionData section, PropsScope scope) =>
        section is IContent && !ReferenceEquals(section, scope.ComposedSection)
            ? Mapper(scope).ToSectionComposition(section, OnlyPublished(scope))
            : null;

    private static ICompositionMapper Mapper(PropsScope scope) => scope.Get<ICompositionMapper>(typeof(ICompositionMapper));

    private static bool OnlyPublished(PropsScope scope) => !scope.Mode.EditOrPreview();
}

/// <summary>
/// Writes a part of a composition and everything below it. Parts the visitor may not see, or that fail to convert, are left
/// out, without affecting the rest. A section that fails still has what is in it.
/// </summary>
internal sealed class CompositionConverter : PropsConverter<CompositionNode>
{
    private static readonly JsonName Key = new("key");
    private static readonly JsonName NodeType = new("nodeType");
    private static readonly JsonName LayoutType = new("layoutType");
    private static readonly JsonName Name = new("name");
    private static readonly JsonName DisplayTemplateKey = new("displayTemplateKey");
    private static readonly JsonName DisplaySettings = new("displaySettings");
    private static readonly JsonName Item = new("item");
    private static readonly JsonName Nodes = new("nodes");

    public override string TypeScript(TypeScriptTypes types) => "CompositionNode";

    public override void Write(PropsWriter writer, CompositionNode value, PropsScope scope)
    {
        writer.WriteStartObject();
        WriteText(writer, Key, value.Key);
        WriteText(writer, NodeType, value.NodeType);
        WriteText(writer, LayoutType, value.LayoutType);
        WriteText(writer, Name, value.Name);
        WriteText(writer, DisplayTemplateKey, value.DisplayTemplateKey);

        writer.WriteName(DisplaySettings);
        writer.WriteStartObject();
        foreach (var (name, setting) in value.DisplaySettings ?? new Dictionary<string, string>())
        {
            writer.WriteName(name);
            writer.WriteString(setting);
        }

        writer.WriteEndObject();

        writer.WriteName(Item);
        WriteItem(writer, value, scope);

        writer.WriteName(Nodes);
        writer.WriteStartArray();
        foreach (var node in (value as StructureNode)?.Nodes ?? [])
            WriteChild(writer, node, scope);

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private void WriteChild(PropsWriter writer, CompositionNode node, PropsScope scope)
    {
        scope.CancellationToken.ThrowIfCancellationRequested();

        // The CMS checks that shared blocks are published, but not who may read them.
        if (!scope.Cms.MayRead(ContentOf(node)))
            return;

        var checkpoint = scope.Mark(writer);
        try
        {
            Write(writer, node, scope);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.CompositionNodeFailed(scope.Logger, exception, node.Key);
            scope.Rewind(writer, checkpoint);
        }
    }

    private static void WriteItem(PropsWriter writer, CompositionNode node, PropsScope scope)
    {
        var outer = scope.ComposedSection;
        scope.ComposedSection = (node as SectionNode)?.SectionData;
        var checkpoint = scope.Mark(writer);

        // Editors find these by the key of the node, and then the name of the property.
        scope.EditStep = "";
        try
        {
            // A section shown by itself comes first in its own composition.
            if (ContentOf(node) is not { } content || (node is SectionNode && scope.IsInside(content)) || !ContentItem.TryWrite(writer, content, displayOption: null, scope))
                writer.WriteNull();
        }
        catch (Exception exception) when (node is SectionNode && exception is not OperationCanceledException)
        {
            Log.PropertyFailed(scope.Logger, exception, "item", node.NodeType ?? nameof(SectionNode));
            scope.Rewind(writer, checkpoint);
            writer.WriteNull();
        }
        finally
        {
            scope.ComposedSection = outer;
            scope.EditStep = null;
        }
    }

    private static BlockData? ContentOf(CompositionNode node) => node switch
    {
        ComponentNode component => component.Component,
        SectionNode section => section.SectionData,
        _ => null
    };

    private static void WriteText(PropsWriter writer, JsonName name, string? value)
    {
        writer.WriteName(name);
        writer.WriteString(value);
    }
}
