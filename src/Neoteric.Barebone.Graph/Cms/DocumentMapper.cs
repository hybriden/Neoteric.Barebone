using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using EPiServer;
using EPiServer.Core;
using EPiServer.Core.Html.StringParsing;
using EPiServer.DataAbstraction;
using EPiServer.Security;
using EPiServer.SpecializedProperties;
using EPiServer.VisualBuilder;
using EPiServer.VisualBuilder.Compositions;
using EPiServer.Web;
using EPiServer.Web.Routing;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Execution;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Cms;

/// <summary>Turns one version of an item into the document Graph has for it.</summary>
internal sealed partial class DocumentMapper(
    IContentLoader contentLoader,
    IPermanentLinkMapper permanentLinks,
    ICompositionMapper compositions,
    Addresses addresses,
    RichText richText,
    MediaReader media,
    ILogger<DocumentMapper> logger)
{
    /// <summary>Content in content in content: this deep, and no deeper.</summary>
    private const int MaxDepth = 7;

    /// <summary>The place in the order that something without one gets.</summary>
    private const int Unordered = 10_000;

    private static readonly Guid Root = new("43f936c9-9b23-4ea3-97b2-61c538ad07c9");
    private static readonly Guid GlobalAssets = new("e56f85d0-e833-4e02-976a-2d11fe4d598c");

    /// <summary>What is above all content is not content itself.</summary>
    public static bool IsSystemFolder(Guid key) => key == Root || key == GlobalAssets
        || key == new Guid("2f40ba47-f4fc-47ae-a244-0b909d4cf988") || key == new Guid("99d57529-61f2-47c0-80c0-f91eca6af1ac") || key == new Guid("02b15140-7e69-4ac7-a7ef-838cf1908458");

    /// <summary>What is known while one document is made.</summary>
    private sealed record Context(IContent Owner, string Language, string? Application, TypeMap Types, Versions Versions)
    {
        public HashSet<Guid> Contains { get; } = [];

        public HashSet<Guid> LinksTo { get; } = [];

        public HashSet<DateTime> Expiries { get; } = [];

        /// <summary>The items around the one that is being mapped, to notice when one of them is inside itself.</summary>
        public Stack<Guid> Around { get; } = new();
    }

    /// <param name="content">The version to map.</param>
    /// <param name="version">What the CMS knows about that version.</param>
    /// <param name="standsInFor">The language this is shown for, when that has no translation of its own.</param>
    /// <param name="types">The content types of the site.</param>
    /// <param name="versions">Finds the versions of what is inside.</param>
    public Document? Map(IContent content, ContentVersion? version, string? standsInFor, TypeMap types, Versions versions)
    {
        if (types.Find(content.ContentTypeID) is not { } type)
        {
            return null;
        }
        var ownLanguage = LanguageOf(content);
        var language = standsInFor ?? ownLanguage;
        var workId = version?.ContentLink.WorkID ?? content.ContentLink.WorkID;
        var link = workId == 0 ? content.ContentLink : new ContentReference(content.ContentLink.ID, workId, content.ContentLink.ProviderName);
        var address = addresses.Of(link, content.ContentGuid, language);
        var context = new Context(content, language, address.Application, types, versions);
        context.Around.Push(content.ContentGuid);

        var root = new Node(type.ContentType.Name);
        var parent = Parent(content);
        var metadata = new Node(content is IContentMedia ? "MediaMetadata" : "InstanceMetadata")
        {
            ["key"] = Key(content.ContentGuid),
            ["locale"] = ownLanguage,
            ["fallbackForLocale"] = standsInFor,
            ["version"] = workId.ToString(CultureInfo.InvariantCulture),
            ["types"] = type.Types,
            ["displayName"] = content.Name,
            ["published"] = Published(content),
            ["expired"] = Expires(content),
            ["status"] = StatusName(content is IVersionable versionable ? versionable.Status : VersionStatus.Published),
            ["changeset"] = version?.IsCommonDraft == true ? "default" : null,
            ["container"] = parent is null ? null : Key(parent.ContentGuid),
            ["owner"] = parent is ContentAssetFolder folder ? Key(folder.ContentOwnerID) : null,
            ["path"] = Path(content),
            ["routeSegment"] = (content as IRoutable)?.RouteSegment ?? "",
            ["sortOrder"] = (long)(content is PageData ordered && ordered["PagePeerOrder"] is int order ? order : Unordered),
            ["locales"] = Locales(content),
            ["variation"] = version?.Variation,
            ["url"] = address.ToNode(),
        };
        Changes(metadata, content);
        root["_metadata"] = metadata;
        root["_itemMetadata"] = ItemMetadata(content, content.Name, type.ContentType.Name, content);
        root["_modified"] = Modified(content);
        root["_source"] = "default";
        if (content is PageData page)
        {
            root["_pageMetadata"] = new Node("_PageMetadata") { ["visibleInMenu"] = page.VisibleInMenu };
        }
        if (content is IContentMedia file)
        {
            Media(root, metadata, file, address);
        }
        if (content is ExperienceData experience)
        {
            root["composition"] = Composition(compositions.ToComposition(experience, filterForPublished: false), context);
        }
        else if (content is SectionData section)
        {
            root["composition"] = Composition(compositions.ToSectionComposition(section, filterForPublished: false), context);
        }
        Properties(root, content, type, context);

        var status = version?.Status ?? (content as IVersionable)?.Status ?? VersionStatus.Published;
        return new Document
        {
            Id = Id(content.ContentGuid, workId, language, status, version?.Variation),
            Key = content.ContentGuid,
            Root = root,
            Types = type.Types,
            Visibility = VisibilityOf(content),
            Language = language,
            OriginalLanguage = standsInFor is null ? null : ownLanguage,
            Variation = version?.Variation,
            Version = workId,
            Contains = context.Contains,
            LinksTo = context.LinksTo,
            Expiries = context.Expiries,
        };
    }

    public static string LanguageOf(IContent content) => (content as ILocale)?.Language?.Name ?? "";

    public static bool IsPublished(IContent content) => content is not IVersionable versionable || versionable.Status == VersionStatus.Published;

    private static string Id(Guid key, int workId, string language, VersionStatus status, string? variation)
    {
        var id = status == VersionStatus.Published ? $"{key:D}_{language}_Published" : string.Create(CultureInfo.InvariantCulture, $"{key:D}_{workId}_{language}_{StatusName(status)}");
        return string.IsNullOrEmpty(variation) ? id : $"{id}_{variation}";
    }

    private static string StatusName(VersionStatus status) => status switch
    {
        VersionStatus.CheckedOut => "Draft",
        VersionStatus.CheckedIn => "Ready",
        VersionStatus.PreviouslyPublished => "Previous",
        VersionStatus.DelayedPublish => "Scheduled",
        VersionStatus.AwaitingApproval => "InReview",
        _ => status.ToString(),
    };

    private static string Key(Guid key) => key.ToString("N");

    private static DateTime? Utc(DateTime? date) => date is null || date == DateTime.MinValue || date == DateTime.MaxValue ? null : date.Value.ToUniversalTime();

    private static DateTime? Published(IContent content) => Utc((content as IVersionable)?.StartPublish);

    private static DateTime? Expires(IContent content) => Utc((content as IVersionable)?.StopPublish);

    private static DateTime? Modified(IContent content) => Utc((content as IChangeTrackable)?.Saved);

    private static void Changes(Node metadata, IContent content)
    {
        var changes = content as IChangeTrackable;
        metadata["lastModified"] = Modified(content);
        metadata["lastModifiedBy"] = changes?.ChangedBy ?? "";
        metadata["created"] = Utc(changes?.Created);
        metadata["createdBy"] = changes?.CreatedBy ?? "";
    }

    private static Node ItemMetadata(IContent? own, string displayName, string type, IContent dates) => new("_Metadata")
    {
        ["key"] = own is null ? null : Key(own.ContentGuid),
        ["displayName"] = displayName,
        ["lastModified"] = Modified(dates),
        ["type"] = type,
    };

    private static List<string>? Locales(IContent content) =>
        content is ILocalizable localizable && localizable.ExistingLanguages.Select(language => language.Name).Where(name => name.Length > 0).ToList() is { Count: > 0 } locales ? locales : null;

    /// <summary>Nearly all content has the same few sets of access rights, so those are shared.</summary>
    private readonly ConcurrentDictionary<string, (IReadOnlySet<string> Roles, IReadOnlySet<string> Users)> _rights = new(StringComparer.OrdinalIgnoreCase);

    private Visibility VisibilityOf(IContent content)
    {
        var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var users = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (content is IContentSecurable securable)
        {
            foreach (var entry in securable.GetContentSecurityDescriptor()?.Entries ?? [])
            {
                if (entry.Access.HasFlag(AccessLevel.Read) && entry.EntityType is SecurityEntityType.Role or SecurityEntityType.User)
                {
                    (entry.EntityType == SecurityEntityType.Role ? roles : users).Add(entry.Name);
                }
            }
        }
        else
        {
            roles.Add(Visibility.Everyone);
        }
        // No name has a line break in it.
        var rights = _rights.GetOrAdd($"{string.Join('\n', roles.Order(StringComparer.OrdinalIgnoreCase))}\n\n{string.Join('\n', users.Order(StringComparer.OrdinalIgnoreCase))}", (roles, users));
        return new Visibility(IsPublished(content), Expires(content), content.IsDeleted, rights.Roles, rights.Users);
    }

    /// <summary>For something that is shown inside another item, which changes when this expires.</summary>
    private Visibility VisibilityOf(IContent content, Context context)
    {
        var visibility = VisibilityOf(content);
        if (visibility.Expires is { } expires)
        {
            context.Expiries.Add(expires);
        }
        return visibility;
    }

    private IContent? Parent(IContent content) =>
        !ContentReference.IsNullOrEmpty(content.ParentLink) && contentLoader.TryGet<IContent>(content.ParentLink, [LanguageLoaderOption.MasterLanguage()], out var parent) ? parent : null;

    /// <summary>The keys from the top down to the item. What belongs to a page is below that page, whatever folder the CMS has it in.</summary>
    private List<string> Path(IContent content)
    {
        var path = new List<string>();
        var seen = new HashSet<Guid>();
        var current = (IContent?)content;
        while (current is not null && seen.Add(current.ContentGuid))
        {
            if (current is ContentAssetFolder folder)
            {
                current = contentLoader.TryGet<IContent>(folder.ContentOwnerID, [LanguageLoaderOption.MasterLanguage()], out var owner) ? owner : null;
                continue;
            }
            path.Add(Key(current.ContentGuid));
            current = IsSystemFolder(current.ContentGuid) ? null : Parent(current);
        }
        path.Reverse();
        return path;
    }

    private void Media(Node root, Node metadata, IContentMedia file, Address address)
    {
        metadata["mimeType"] = file.MimeType;
        metadata["thumbnail"] = file.Thumbnail is null || address.Default is null ? null : address.Default + "/thumbnail";
        // There are no words in a video.
        metadata["content"] = file is IContentVideo ? null : new Deferred(() => media.Text(file) ?? "");
        About(root, file, address);
    }

    /// <summary>What is known about a file, for the item itself and for where it is shown.</summary>
    private void About(Node root, IContentMedia file, Address address)
    {
        root["_assetMetadata"] = new Node("_AssetMetadata")
        {
            ["fileSize"] = new Deferred(() => media.Size(file)),
            ["mimeType"] = file.MimeType,
            ["url"] = address.Default,
        };
        if (file is IContentImage)
        {
            var dimensions = new Deferred(() => media.Dimensions(file));
            root["_imageMetadata"] = new Node("_ImageMetadata")
            {
                ["width"] = new Deferred(() => dimensions.Get() is (int width, _) ? (long)width : null),
                ["height"] = new Deferred(() => dimensions.Get() is (_, int height) ? (long)height : null),
            };
        }
    }

    private void Properties(Node node, IContentData content, MappedType type, Context context, bool withoutAreas = false)
    {
        foreach (var property in type.Properties)
        {
            if (withoutAreas && property.Model.Type == "_IContent" || content.Property[property.Definition.Name] is not { } data)
            {
                continue;
            }
            node[property.Model.Name] = Value(data.Value, property, context);
        }
        foreach (var field in type.Fields.Where(field => field.Content.IsInstanceOfType(content)))
        {
            try
            {
                node[field.Model.Name] = Computed(field.Value(content), field.Model, field.Object, context);
            }
            catch (Exception problem)
            {
                // One faulty field should not take the whole page out of Graph.
                LogField(problem, field.Model.Name, type.ContentType.Name, context.Owner.ContentLink);
            }
        }
    }

    private object? Computed(object? value, PropertyModel model, ComputedObject? parts, Context context) => value switch
    {
        null or string => value,
        XhtmlString text => Text(text, model.Type, context),
        IEnumerable list => list.Cast<object?>().Select(item => Computed(item, model, parts, context)).Where(item => item is not null).ToList(),
        _ when parts is not null => Object(value, parts, context),
        _ => Simple(value),
    };

    private Node Object(object value, ComputedObject parts, Context context)
    {
        var node = new Node(parts.Model.Name);
        foreach (var (property, model) in parts.Properties.Zip(parts.Model.Properties))
        {
            node[model.Name] = Computed(property.GetValue(value), model, null, context);
        }
        return node;
    }

    private Node Text(XhtmlString text, string type, Context context) => richText.Map(text, type, context.Language, context.Application, context.LinksTo, key => Describe(key, context));

    private object? Value(object? value, MappedProperty property, Context context) => value switch
    {
        null => null,
        XhtmlString text => Text(text, property.Model.Type, context),
        ContentArea area => area.Items.Select(item => Item(item, context)).OfType<object>().ToList(),
        ContentAreaItem item => Item(item, context),
        ContentReference reference => Reference(reference, context),
        EPiServer.Url url => url.IsEmpty() ? null : addresses.Of(url.OriginalString, context.Language, context.LinksTo).ToNode(),
        LinkItem link => Link(link, context),
        BlockData block => Block(block, property, context),
        int id when property.Definition.Type.DataType == PropertyDataType.PageType => context.Types.Find(id)?.ContentType.Name,
        _ when property.Model.Type == "JSON" => AsJson(value),
        string text when property.Model is { Type: "String", IsList: true } => text.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList<object?>(),
        string text => text,
        IEnumerable<string> texts => texts.ToList<object?>(),
        IEnumerable list => list.Cast<object?>().Select(item => Value(item, property, context)).Where(item => item is not null).ToList(),
        _ => Simple(value),
    };

    /// <summary>A block that is a property. Null when nothing in it is filled in.</summary>
    private Node? Block(BlockData block, MappedProperty property, Context context)
    {
        if (context.Types.Find(block) is not { } type)
        {
            return null;
        }
        var node = new Node(property.Model.Type);
        Properties(node, block, type, context);
        return node.Names.IsEmpty ? null : node;
    }

    private static object? Simple(object? value) => value switch
    {
        null or string or bool or long or double => value,
        int or short or byte => Convert.ToInt64(value, CultureInfo.InvariantCulture),
        float or decimal => Convert.ToDouble(value, CultureInfo.InvariantCulture),
        DateTime date => Utc(date),
        DateTimeOffset date => date.UtcDateTime,
        IEnumerable list => list.Cast<object?>().Select(Simple).Where(item => item is not null).ToList(),
        _ => value.ToString(),
    };

    private static RawJson? AsJson(object value)
    {
        var text = value as string ?? JsonSerializer.Serialize(value, value.GetType(), Json.Relaxed);
        try
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                using var parsed = JsonDocument.Parse(text);
                return new RawJson(parsed.RootElement.GetRawText());
            }
        }
        catch (JsonException)
        {
            // Then it is text, and that can be JSON too.
        }
        return new RawJson(JsonSerializer.Serialize(text, Json.Relaxed));
    }

    private Node? Reference(ContentReference reference, Context context)
    {
        if (ContentReference.IsNullOrEmpty(reference))
        {
            return null;
        }
        if (permanentLinks.Find(reference) is { } map)
        {
            context.LinksTo.Add(map.Guid);
        }
        if (!contentLoader.TryGet<IContent>(reference.ToReferenceWithoutVersion(), [LanguageLoaderOption.MasterLanguage()], out var content) || Expires(content) < DateTime.UtcNow)
        {
            return null;
        }
        return new Node("ContentReference")
        {
            ["key"] = Key(content.ContentGuid),
            ["url"] = addresses.Of(reference, content.ContentGuid, context.Language).ToNode(),
            // Which translation to use is only clear when there are none.
            ["item"] = LanguageOf(content).Length == 0 ? new DocumentReference($"{content.ContentGuid:D}__Published") : null,
        };
    }

    private Node Link(LinkItem link, Context context) => new("Link")
    {
        ["url"] = string.IsNullOrEmpty(link.Href) ? null : addresses.Of(link.Href, context.Language, context.LinksTo).ToNode(),
        ["title"] = NullIfEmpty(link.Title),
        ["text"] = NullIfEmpty(link.Text),
        ["target"] = NullIfEmpty(link.Target),
    };

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private EmbeddedBlock? Describe(Guid key, Context context)
    {
        // The name is part of this document, so it has to be made again when the block gets another one.
        context.Contains.Add(key);
        return contentLoader.TryGet<IContent>(key, [LanguageLoaderOption.FallbackWithMaster(CultureInfo.GetCultureInfo(context.Language))], out var content)
            ? new EmbeddedBlock(context.Types.Find(content.ContentTypeID)?.ContentType.Name ?? "", content.Name, VisibilityOf(content, context))
            : null;
    }

    /// <summary>An item in a content area. Null when there is nothing to show.</summary>
    private Node? Item(ContentAreaItem item, Context context)
    {
        if (context.Around.Count > MaxDepth || item.AllowedRoles?.Any() == true)
        {
            return null;
        }
        var settings = item.RenderSettings;
        var displayOption = settings is not null && settings.TryGetValue(ContentFragment.ContentDisplayOptionAttributeName, out var option) ? option : null;
        if (item.InlineBlock is { } inline)
        {
            return Component(inline, settings is not null && settings.TryGetValue(ContentFragment.InlineBlockNameAttributeName, out var name) ? name : null, displayOption, true, context);
        }
        return ContentReference.IsNullOrEmpty(item.ContentLink) ? null : Shared(item.ContentLink, displayOption, true, context);
    }

    /// <summary>An item of its own that is shown inside this one.</summary>
    private Node? Shared(ContentReference link, string? displayOption, bool withKey, Context context)
    {
        if (permanentLinks.Find(link)?.Guid is { } key)
        {
            // Remembered even when it is not shown now, because publishing it can change that.
            context.Contains.Add(key);
            if (context.Around.Contains(key))
            {
                return null;
            }
        }
        if (Load(link, context) is not var (content, version) || Expires(content) < DateTime.UtcNow || content.IsDeleted)
        {
            return null;
        }
        context.Around.Push(content.ContentGuid);
        try
        {
            return Component(content, content.Name, displayOption, withKey, context, version);
        }
        finally
        {
            context.Around.Pop();
        }
    }

    private Node? Component(IContentData component, string? name, string? displayOption, bool withKey, Context context, int version = 0)
    {
        if (context.Types.Find(component) is not { } type)
        {
            return null;
        }
        var shared = component as IContent;
        var dates = shared ?? context.Owner;
        var displayName = string.IsNullOrEmpty(name) ? type.ContentType.Name : name;
        var metadata = new Node("ItemMetadata")
        {
            ["displayName"] = displayName,
            ["types"] = type.Types,
            ["status"] = StatusName(dates is IVersionable versionable ? versionable.Status : VersionStatus.Published),
            ["locale"] = LanguageOf(dates),
            ["published"] = Published(dates),
            ["displayOption"] = displayOption,
        };
        Changes(metadata, dates);
        if (shared is not null && withKey)
        {
            var parent = Parent(shared);
            metadata["key"] = Key(shared.ContentGuid);
            metadata["version"] = version.ToString(CultureInfo.InvariantCulture);
            metadata["container"] = parent is null ? null : Key(parent.ContentGuid);
            metadata["path"] = Path(shared);
            metadata["locales"] = Locales(shared);
            metadata["expired"] = Expires(shared);
            metadata["url"] = addresses.Of(new ContentReference(shared.ContentLink.ID, version, shared.ContentLink.ProviderName), shared.ContentGuid, context.Language).ToNode();
        }

        var node = new Node(type.ContentType.Name)
        {
            Visibility = shared is null ? null : VisibilityOf(shared, context),
            ["_metadata"] = metadata,
            ["_itemMetadata"] = ItemMetadata(withKey ? shared : null, displayName, type.ContentType.Name, dates),
        };
        if (shared is IContentMedia file && metadata["url"] is Node)
        {
            About(node, file, addresses.Of(shared.ContentLink, shared.ContentGuid, context.Language));
        }
        // A page that is shown as a teaser does not bring all of its own content along.
        Properties(node, component, type, context, withoutAreas: component is PageData);
        return node;
    }

    /// <summary>What to show of an item: the published version in this language or one it falls back to, or else the latest draft.</summary>
    private (IContent Content, int Version)? Load(ContentReference link, Context context)
    {
        if (link.WorkID != 0)
        {
            return contentLoader.TryGet<IContent>(link, out var exact) ? (exact, link.WorkID) : null;
        }
        var culture = CultureInfo.GetCultureInfo(context.Language);
        if (!contentLoader.TryGet<IContent>(link, [LanguageLoaderOption.Specific(culture)], out var content) && !contentLoader.TryGet(link, [LanguageLoaderOption.Fallback(culture)], out content) || content is null)
        {
            return null;
        }
        var language = LanguageOf(content);
        if (IsPublished(content))
        {
            var published = context.Versions.Published(link).FirstOrDefault(version => string.IsNullOrEmpty(version.Variation) && (version.LanguageBranch ?? "").Equals(language, StringComparison.OrdinalIgnoreCase));
            return (content, published?.ContentLink.WorkID ?? content.ContentLink.WorkID);
        }
        var latest = context.Versions.All(link).Where(version => string.IsNullOrEmpty(version.Variation) && (version.LanguageBranch ?? "").Equals(language, StringComparison.OrdinalIgnoreCase)).MaxBy(version => version.Saved);
        return latest is not null && contentLoader.TryGet<IContent>(latest.ContentLink, out var draft) ? (draft, latest.ContentLink.WorkID) : (content, content.ContentLink.WorkID);
    }

    /// <summary>Null when it is an item of its own that is not to be shown. Its name and what is in it would tell about it.</summary>
    private Node? Composition(CompositionNode source, Context context)
    {
        var block = source switch
        {
            ComponentNode { Component: { } single } => single,
            SectionNode { SectionData: { } section } when !IsOwner(section, context) => section,
            _ => null,
        };
        var component = block is null ? null : Placed(block, context);
        if (component is null && (source is ComponentNode { Component: null } || IsItem(block)))
        {
            return null;
        }
        return new Node(source is ComponentNode ? "CompositionComponentNode" : "CompositionStructureNode")
        {
            // Without its component there is nothing to show, so the two are hidden together.
            Visibility = component?.Visibility,
            ["displayName"] = NullIfEmpty(source.Name) ?? source.Type,
            ["key"] = source.Key,
            ["type"] = source.Type,
            ["nodeType"] = source.NodeType,
            ["layoutType"] = source.NodeType is "experience" or "section" ? NullIfEmpty(source.LayoutType) : null,
            ["displayTemplateKey"] = NullIfEmpty(source.DisplayTemplateKey),
            ["displaySettings"] = (source.DisplaySettings ?? new Dictionary<string, string>()).Select(object? (setting) => new Node("CompositionDisplaySetting") { ["key"] = setting.Key, ["value"] = setting.Value }).ToList(),
            ["component"] = component,
            ["nodes"] = (source as StructureNode)?.Nodes.Select(object? (inner) => Composition(inner, context)).Where(inner => inner is not null).ToList(),
        };
    }

    private static bool IsItem(BlockData? block) => block is IContent content && !ContentReference.IsNullOrEmpty(content.ContentLink);

    private Node? Placed(BlockData block, Context context) => IsItem(block)
        ? Shared(((IContent)block).ContentLink, null, false, context)
        : Component(block, null, null, false, context);

    private static bool IsOwner(SectionData section, Context context) => ReferenceEquals(section, context.Owner) || (section is IContent content && content.ContentGuid == context.Owner.ContentGuid);

    [LoggerMessage(LogLevel.Error, "The field '{Field}' of '{Type}' could not be worked out for {Content}. Graph shows the content without it.")]
    private partial void LogField(Exception problem, string field, string type, ContentReference content);
}
