using System.Buffers;
using System.Reflection;
using System.Text;
using EPiServer;
using EPiServer.Applications;
using EPiServer.Core;
using EPiServer.Data.Dynamic;
using EPiServer.DataAbstraction;
using EPiServer.Security;
using EPiServer.SpecializedProperties;
using EPiServer.VisualBuilder;
using EPiServer.Web;
using EPiServer.Web.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Neoteric.Barebone.Graph.Cms;
using Neoteric.Barebone.Graph.Execution;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Resources;
using Neoteric.Barebone.Graph.Search;
using NSubstitute;

namespace Neoteric.Barebone.Graph.Tests;

/// <summary>Just enough of a CMS to read content from: a page with a block on it.</summary>
internal sealed class FakeCms : IDisposable
{
    private readonly List<ContentType> _types =
    [
        new() { ID = 1, GUID = Guid.NewGuid(), Name = "ArticlePage", Base = ContentTypeBase.Page },
        new() { ID = 2, GUID = Guid.NewGuid(), Name = "TextBlock", Base = ContentTypeBase.Block },
    ];

    private readonly List<FakeBlock> _items;
    private readonly List<StoredResource> _stored = [];

    public FakeCms()
    {
        ContentReference.RootPage = new ContentReference(1);
        _types[0].PropertyDefinitions.Add(Property("Item", typeof(PropertyContentAreaItem)));
        _types[1].PropertyDefinitions.Add(Property("Title", typeof(PropertyLongString)));

        var root = new FakeBlock(1, 77, "Root");
        Block = new FakeBlock(20, 2, "Block") { ParentLink = root.ContentLink };
        Block.Property.Add(new PropertyLongString("block text") { Name = "Title" });
        Page = new FakeBlock(10, 1, "Page") { ParentLink = root.ContentLink };
        Page.Property.Add(new PropertyContentAreaItem { Name = "Item", Value = new ContentAreaItem { ContentLink = Block.ContentLink } });
        _items = [root, Page, Block];

        var loader = DispatchProxy.Create<IContentLoader, Loader>();
        ((Loader)loader).Cms = this;
        var links = Substitute.For<IPermanentLinkMapper>();
        links.Find(Arg.Any<ContentReference>()).Returns(call => Find(item => item.ContentLink.CompareToIgnoreWorkID(call.Arg<ContentReference>())));
        links.Find(Arg.Any<Guid>()).Returns(call => Find(item => item.ContentGuid == call.Arg<Guid>()));
        var versions = Substitute.For<IContentVersionRepository>();
        versions.List(Arg.Any<VersionFilter>(), 0, 0, out _).ReturnsForAnyArgs(call => Versions(call.Arg<VersionFilter>()));
        var types = Substitute.For<IContentTypeRepository>();
        types.List().Returns(_ => [.. _types]);
        var languages = Substitute.For<ILanguageBranchRepository>();
        languages.ListEnabled().Returns([]);
        var fallbacks = Substitute.For<IContentLanguageSettingsHandler>();
        fallbacks.Get(Arg.Any<ContentReference>()).Returns([]);
        var applications = Substitute.For<IApplicationResolver>();
        applications.GetByContent(default!, default).ReturnsForAnyArgs((Application?)null);

        var options = new BareboneGraphOptions();
        var room = new VersionRoom(options);
        var addresses = new Addresses(Substitute.For<IUrlResolver>(), loader, types, applications, links);
        var mapper = new DocumentMapper(loader, links, Substitute.For<ICompositionMapper>(), addresses, new RichText(addresses), new MediaReader([], NullLogger<MediaReader>.Instance), NullLogger<DocumentMapper>.Instance);
        var rules = new ContentRules(options, new ServiceCollection().BuildServiceProvider(), null);
        Resources = new ResourceStore(Stores());
        Index = new GraphIndex(
            new ContentSource(loader, versions, fallbacks, mapper, room, options, NullLogger<ContentSource>.Instance),
            new TypeReader(types, rules, NullLogger<TypeReader>.Instance),
            languages,
            loader,
            Resources,
            room,
            new WebhookSender(null!, options, NullLogger<WebhookSender>.Instance),
            links,
            NullLogger<GraphIndex>.Instance);

        PermanentLinkMap? Find(Predicate<FakeBlock> isWanted) => _items.Find(isWanted) is { } item ? new PermanentLinkMap(item.ContentGuid, item.ContentLink) : null;
    }

    public FakeBlock Page { get; }

    public FakeBlock Block { get; }

    public GraphIndex Index { get; }

    public ResourceStore Resources { get; }

    /// <summary>Holds up the reading of the site until it is set.</summary>
    public ManualResetEventSlim MayRead { get; } = new(true);

    public ManualResetEventSlim IsReading { get; } = new();

    public void AddType(string name) => _types.Add(new ContentType { ID = 50, GUID = Guid.NewGuid(), Name = name, Base = ContentTypeBase.Page });

    public void Delete(FakeBlock item) => _items.Remove(item);

    public void Changed(FakeBlock item) => Index.Add(new Change(item.ContentLink, WithDescendants: false, IsPublic: true));

    /// <summary>The answer to a query for the page and its block.</summary>
    public async Task<string> Ask(Reader? reader = null)
    {
        var output = new ArrayBufferWriter<byte>();
        Executor.Run(await Index.Current(CancellationToken.None), reader ?? Reader.Public, "{ ArticlePage { items { Item { ... on TextBlock { Title } } } } }", null, default, output, CancellationToken.None);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    public void Dispose()
    {
        Index.Dispose();
        MayRead.Dispose();
        IsReading.Dispose();
    }

    private static PropertyDefinition Property(string name, Type type) => new()
    {
        Name = name,
        Type = new PropertyDefinitionType { DataType = PropertyDataType.LongString, TypeName = type.FullName, AssemblyName = type.Assembly.GetName().Name },
        IndexingType = IndexingType.Searchable,
    };

    private List<ContentVersion> Versions(VersionFilter filter) =>
    [
        .. _items
            .Where(item => filter.ContentLink is null || item.ContentLink.CompareToIgnoreWorkID(filter.ContentLink))
            .Where(item => filter.Statuses is null || !filter.Statuses.Any() || filter.Statuses.Contains(item.Status))
            .Select(item => new ContentVersion(new ContentReference(item.ContentLink.ID, item.ContentLink.ID + 1000), item.Name, item.Status, DateTime.UtcNow, "", "", 0, "", true, true)),
    ];

    private DynamicDataStoreFactory Stores()
    {
        var store = Substitute.For<DynamicDataStore>((StoreDefinition?)null);
        store.Items<StoredResource>().Returns(_ => _stored.AsQueryable().OrderBy(item => item.Name));
        store.Save(Arg.Any<object>()).Returns(call =>
        {
            var item = (StoredResource)call.Arg<object>();
            _stored.Remove(item);
            _stored.Add(item);
            return item.Id;
        });
        var stores = Substitute.For<DynamicDataStoreFactory>();
        stores.GetStore(Arg.Any<Type>()).Returns(store);
        return stores;
    }

    /// <summary>The real one has generic methods with out parameters, which a substitute cannot answer for every type.</summary>
#pragma warning disable CA1852 // The proxy inherits from it.
    internal class Loader : DispatchProxy
#pragma warning restore CA1852
    {
        internal FakeCms Cms { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case nameof(IContentLoader.GetDescendents):
                    Cms.IsReading.Set();
                    Cms.MayRead.Wait();
                    return args![0] is ContentReference { ID: 1 } ? Cms._items.Skip(1).Select(item => item.ContentLink).ToList() : [];
                case nameof(IContentLoader.TryGet):
                    var found = args![0] is Guid key ? Cms._items.Find(item => item.ContentGuid == key) : Cms._items.Find(item => item.ContentLink.ID == (args[0] as ContentReference)?.ID);
                    args[^1] = found;
                    return found is not null;
                default:
                    throw new NotSupportedException(targetMethod.Name);
            }
        }
    }
}

/// <summary>Something in the CMS. It is a page when its content type says so.</summary>
internal sealed class FakeBlock(int id, int type, string name) : BlockData, IContent, IVersionable, IContentSecurable
{
    private readonly PropertyDataCollection _properties = [];

    public override PropertyDataCollection Property => _properties;

    public string Name { get; set; } = name;

    public ContentReference ContentLink { get; set; } = new(id);

    public ContentReference ParentLink { get; set; } = ContentReference.EmptyReference;

    public Guid ContentGuid { get; set; } = Guid.NewGuid();

    public new int ContentTypeID { get; set; } = type;

    public bool IsDeleted { get; set; }

    public VersionStatus Status { get; set; } = VersionStatus.Published;

    public bool IsPendingPublish { get; set; }

    public string? Variation { get; set; }

    public DateTime? StartPublish { get; set; }

    public DateTime? StopPublish { get; set; }

    public string[] Roles { get; set; } = ["Everyone", "SearchIndexer"];

    public IContentSecurityDescriptor GetContentSecurityDescriptor()
    {
        var rights = Substitute.For<IContentSecurityDescriptor>();
        rights.Entries.Returns([.. Roles.Select(role => new AccessControlEntry(role, AccessLevel.Read))]);
        return rights;
    }

    public ISecurityDescriptor GetSecurityDescriptor() => GetContentSecurityDescriptor();
}
