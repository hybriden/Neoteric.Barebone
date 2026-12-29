namespace Neoteric.Barebone.Graph.Schema;

/// <summary>The types every Graph has, whatever the content types of the site are.</summary>
internal static class SystemTypes
{
    public const string Item = "_Item";
    public const string AssetItem = "_AssetItem";
    public const string ImageItem = "_ImageItem";
    public const string ChangesetItem = "_ChangesetItem";
    public const string Content = "_Content";
    public const string Component = "_Component";
    public const string Media = "_Media";
    public const string Page = "_Page";
    public const string Image = "_Image";
    public const string Video = "_Video";
    public const string Folder = "_Folder";
    public const string Experience = "_Experience";
    public const string Section = "_Section";

    public static IReadOnlyList<TypeModel> All { get; } =
    [
        Base(Item, [], new PropertyModel("_itemMetadata", "_Metadata")),
        Base(AssetItem, [Item], new PropertyModel("_assetMetadata", "_AssetMetadata")),
        Base(ImageItem, [AssetItem], new PropertyModel("_imageMetadata", "_ImageMetadata")),
        Base(ChangesetItem, [Item], new PropertyModel("_changesetMetadata", "_ChangesetMetadata")),
        Base(Content, [Item, ChangesetItem], new PropertyModel("_metadata", "IContentMetadata")),
        Base(Component, [Content]),
        Base(Media, [Content, AssetItem]),
        Base(Page, [Content], new PropertyModel("_pageMetadata", "_PageMetadata")),
        Base(Image, [Media, ImageItem]),
        Base(Video, [Media]),
        Base(Folder, [Content]),
        Base(Experience, [Page], new PropertyModel("composition", "CompositionStructureNode")),
        Base(Section, [Component], new PropertyModel("composition", "CompositionStructureNode")),

        Part("RichText", Text("html"), new PropertyModel("json", "JSON", Indexing: Indexing.ReadOnly)),
        Part("SearchableRichText", Search("html"), new PropertyModel("json", "JSON", Indexing: Indexing.ReadOnly)),
        Part("ContentReference", Text("key"), new PropertyModel("url", "ContentUrl"), new PropertyModel("item", "IData")),
        Part("ContentUrl", Text("type"), Text("default"), Text("hierarchical"), Text("internal"), Text("graph"), Text("base")),
        Part("Link", new PropertyModel("url", "ContentUrl"), Text("title"), Search("text"), Text("target")),
        Part("CompositionDisplaySetting", Text("key"), Text("value")),
        Part("_Metadata", Text("key"), Search("displayName"), Date("lastModified"), Text("type")),
        Part("_ImageMetadata", new PropertyModel("width", "Int"), new PropertyModel("height", "Int")),
        Part("_AssetMetadata", new PropertyModel("fileSize", "Float"), Text("mimeType"), Text("url")),
        Part("_ChangesetMetadata", Text("changesetKey"), Text("changesetName"), Text("status"), Text("locale")),
        Part("_PageMetadata", new PropertyModel("visibleInMenu", "Boolean")),

        AbstractPart("ContentMetadata", null,
            Text("key"), Text("locale"), Text("fallbackForLocale"), Text("version"), Search("displayName"), new PropertyModel("url", "ContentUrl"), Texts("types"),
            Date("published"), Date("expired"), Text("status"), Text("changeset"), Text("container"), Date("created"), Text("createdBy"), Date("lastModified"), Text("lastModifiedBy"), Texts("locales"), Texts("path"),
            new PropertyModel("sortOrder", "Int"), Text("variation")),
        AbstractPart("InstanceMetadata", "ContentMetadata",
            Texts("locales"), Date("expired"), Text("container"), Text("owner"), Text("routeSegment"), Text("lastModifiedBy"), Texts("path"), Text("createdBy")),
        AbstractPart("MediaMetadata", "InstanceMetadata", new PropertyModel("thumbnail", "String", Indexing: Indexing.ReadOnly), Text("mimeType"), Search("content")),
        AbstractPart("ItemMetadata", "ContentMetadata", new PropertyModel("displayOption", "String", Indexing: Indexing.ReadOnly)),
        AbstractPart("CompositionNode", null,
            Text("type"), Text("nodeType"), Text("layoutType"), Text("displayName"), Text("key"), Text("displayTemplateKey"), new PropertyModel("displaySettings", "CompositionDisplaySetting", IsList: true)),
        AbstractPart("CompositionStructureNode", "CompositionNode", new PropertyModel("nodes", "ICompositionNode", IsList: true), new PropertyModel("component", "_IComponent")),
        AbstractPart("CompositionComponentNode", "CompositionNode", new PropertyModel("component", "_IComponent")),
    ];

    /// <summary>Names a content type cannot have, because Graph itself uses them.</summary>
    public static IReadOnlySet<string> Reserved { get; } = All.Select(type => type.Name).Concat(["Data", "Query", "QueryRef"]).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static TypeModel Base(string name, IReadOnlyList<string> parents, params PropertyModel[] properties) => new(name, true, true, parents, properties);

    private static TypeModel Part(string name, params PropertyModel[] properties) => new(name, false, false, [], properties);

    private static TypeModel AbstractPart(string name, string? parent, params PropertyModel[] properties) => new(name, false, true, parent is null ? [] : [parent], properties);

    private static PropertyModel Text(string name) => new(name, "String");

    private static PropertyModel Texts(string name) => new(name, "String", IsList: true);

    private static PropertyModel Search(string name) => new(name, "String", Indexing: Indexing.Searchable);

    private static PropertyModel Date(string name) => new(name, "DateTime");
}
