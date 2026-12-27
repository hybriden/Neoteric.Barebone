using System.Text.Json;
using Neoteric.Barebone.Json;

namespace Neoteric.Barebone.Contracts;

/// <summary>Everything there is to know about how a type is written. Both the JSON and the TypeScript come from it.</summary>
internal sealed class PropsContract
{
    public const string EditableName = "ope";

    private static readonly JsonName EncodedEditableName = new(EditableName);

    private readonly byte[]? _editable;

    public PropsContract(Type type, bool isContent, IReadOnlyList<PropsMember> members)
    {
        Type = type;
        IsContent = isContent;
        Members = [.. members];

        if (isContent)
            _editable = JsonSerializer.SerializeToUtf8Bytes(Members.Select(m => m.StoredName).OfType<string>());
    }

    public Type Type { get; }

    public bool IsContent { get; }

    public PropsMember[] Members { get; }

    /// <summary>The component that renders this content. Empty for anything but content.</summary>
    public string Component { get; init; } = "";

    /// <summary>Set for pages: how they are written in a content area.</summary>
    public TeaserContract? Teaser { get; init; }

    public void Write(PropsWriter writer, object value, PropsScope scope)
    {
        writer.WriteStartObject();
        WriteMembers(writer, value, scope);
        writer.WriteEndObject();
    }

    public void WriteMembers(PropsWriter writer, object value, PropsScope scope)
    {
        if (!IsContent)
        {
            foreach (var member in Members)
                member.Write(writer, value, scope);

            return;
        }

        WriteContentMembers(Members, writer, value, scope);

        if (scope.Mode is EPiServer.Web.ContextMode.Edit)
        {
            writer.WriteName(EncodedEditableName);
            writer.WriteRaw(_editable);
        }
    }

    /// <summary>Writes each member on its own terms: if one fails it becomes <c>null</c> or is left out, and the others are unaffected.</summary>
    public static void WriteContentMembers(
        ReadOnlySpan<PropsMember> members, PropsWriter writer, object value, PropsScope scope)
    {
        foreach (var member in members)
        {
            var checkpoint = scope.Mark(writer);
            try
            {
                member.Write(writer, value, scope);

                if (writer.Mark().Depth != checkpoint.Writer.Depth)
                    throw new InvalidOperationException($"{member.Converter.GetType()} left an object or array open.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Log.PropertyFailed(scope.Logger, exception, member.Name, value.GetType().Name);
                scope.Rewind(writer, checkpoint);
                member.WriteNull(writer, scope);
            }
        }
    }
}

/// <summary>How a page is written in a content area.</summary>
/// <param name="Component">The component that renders the teaser.</param>
/// <param name="Model">The model that replaces the page, if it has a <see cref="PageTeaser{TPage, TTeaser}"/>.</param>
/// <param name="Members">Otherwise, the page's own props: all but its content areas.</param>
internal sealed record TeaserContract(string Component, TeaserModel? Model, PropsMember[] Members)
{
    public void Write(PropsWriter writer, object page, PropsScope scope)
    {
        if (Model is not null)
        {
            Model.Write(writer, page, scope);
            return;
        }

        writer.WriteStartObject();
        PropsContract.WriteContentMembers(Members, writer, page, scope);
        writer.WriteEndObject();
    }
}

internal abstract class TeaserModel(Type type)
{
    public Type Type { get; } = type;

    public abstract void Write(PropsWriter writer, object page, PropsScope scope);
}

internal sealed class TeaserModel<TPage, TTeaser>(Type teaser, PropsConverter<TTeaser> converter)
    : TeaserModel(typeof(TTeaser)) where TPage : EPiServer.Core.PageData where TTeaser : class
{
    public override void Write(PropsWriter writer, object page, PropsScope scope) =>
        converter.Write(writer, scope.Get<PageTeaser<TPage, TTeaser>>(teaser).Create((TPage)page, scope), scope);
}
