using System.Reflection;
using System.Text.Json;
using Neoteric.Barebone.Json;

namespace Neoteric.Barebone.Contracts;

/// <summary>Everything there is to know about how a type is written. Both the JSON and the TypeScript come from it.</summary>
internal sealed class PropsContract
{
    public const string EditableName = "ope";

    private static readonly JsonName EncodedEditableName = new(EditableName);

    private readonly string[]? _editable;

    /// <param name="type">The type.</param>
    /// <param name="members">Its props.</param>
    /// <param name="editable">For content: the names of the CMS properties that editors can edit on the page.</param>
    public PropsContract(Type type, IEnumerable<PropsMember> members, IEnumerable<string>? editable = null)
    {
        Type = type;
        Members = [.. members];

        if (editable is not null)
            _editable = [.. editable];
    }

    public Type Type { get; }

    public bool IsContent => _editable is not null;

    /// <summary>The props that are read from the value itself.</summary>
    public PropsMember[] Members { get; }

    /// <summary>What replaces the properties of this content, if it has a <see cref="PropsModel{TContent, TModel}"/>.</summary>
    public ContentModel? Model { get; init; }

    /// <summary>The properties editors fill in, also those a model replaces, and the props they are by default.</summary>
    public IReadOnlyList<(PropertyInfo Property, string Name)> Stored { get; init; } = [];

    /// <summary>Every prop, in the order they are written.</summary>
    public IEnumerable<PropsMember> AllMembers => [.. Model?.Members ?? [], .. Members];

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

        Model?.Write(writer, value, scope);
        WriteContentMembers(Members, writer, value, scope);

        if (scope.EditPath is { } path)
        {
            writer.WriteName(EncodedEditableName);
            writer.WriteRaw(JsonSerializer.SerializeToUtf8Bytes(_editable!.Select(name => path + name)));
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
/// <param name="PageModel">Otherwise, the page's own model, if it has one, without its content areas.</param>
/// <param name="Members">Along with that, the page's own props, likewise without its content areas.</param>
internal sealed record TeaserContract(string Component, TeaserModel? Model, ContentModel? PageModel, PropsMember[] Members)
{
    /// <summary>Every prop there is without a teaser model, in the order they are written.</summary>
    public IEnumerable<PropsMember> AllMembers => [.. PageModel?.Members ?? [], .. Members];

    public void Write(PropsWriter writer, object page, PropsScope scope)
    {
        if (Model is not null)
        {
            Model.Write(writer, page, scope);
            return;
        }

        writer.WriteStartObject();
        PageModel?.Write(writer, page, scope);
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

/// <summary>The props that come from a model instead of from the content.</summary>
internal abstract class ContentModel(PropsMember[] members)
{
    public PropsMember[] Members { get; } = members;

    /// <summary>The same model, with only some of its props.</summary>
    public abstract ContentModel With(PropsMember[] members);

    /// <summary>
    /// Writes each prop on its own terms, like those of content. If there is no model there is nothing to show, so then the content
    /// fails as a whole.
    /// </summary>
    public void Write(PropsWriter writer, object content, PropsScope scope) =>
        PropsContract.WriteContentMembers(Members, writer, Create(content, scope), scope);

    protected abstract object Create(object content, PropsScope scope);
}

internal sealed class ContentModel<TContent, TModel>(Type source, PropsMember[] members)
    : ContentModel(members) where TContent : EPiServer.Core.IContentData where TModel : class
{
    public override ContentModel With(PropsMember[] members) => new ContentModel<TContent, TModel>(source, members);

    protected override object Create(object content, PropsScope scope) =>
        scope.Get<PropsModel<TContent, TModel>>(source).Create((TContent)content, scope)
        ?? throw new InvalidOperationException($"{source} returned null.");
}
