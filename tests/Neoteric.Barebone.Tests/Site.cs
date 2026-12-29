using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Castle.DynamicProxy;
using EPiServer;
using EPiServer.Core;
using EPiServer.Core.Html.StringParsing;
using EPiServer.DataAbstraction;
using EPiServer.Security;
using EPiServer.Web;
using EPiServer.Web.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

/// <summary>Barebone as an application would register it, on top of substitutes for the CMS's services.</summary>
internal sealed class Site
{
    private readonly Dictionary<ContentReference, IContent> _content = [];
    private readonly Dictionary<ContentAreaItem, (IContentData Content, string? DisplayOption)> _items = [];

    public Site(Action<BareboneOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(Log));
        services.AddSingleton(Substitute.For<IHostApplicationLifetime>());
        services.AddSingleton(Substitute.For<IHostEnvironment>());
        services.AddSingleton(Substitute.For<CategoryRepository>());
        services.AddSingleton(Loader);
        services.AddSingleton(Urls);
        services.AddSingleton(Mode);
        services.AddSingleton(Route);
        services.AddSingleton(AreaLoader);
        services.AddSingleton(Visibility);
        services.AddSingleton(Substitute.For<IPrincipalAccessor>());
#if CMS13
        services.AddSingleton(Access);
        services.AddSingleton(Compositions);
        services.AddSingleton(Substitute.For<EPiServer.Framework.Localization.LocalizationService>([null]));
        services.AddSingleton(ItemFilter);
        services.AddSingleton(FragmentFilter);
#else
        services.AddSingleton(Substitute.For<IVirtualPathResolver>());
#endif
        services.AddSingleton(Substitute.For<IContentLanguageAccessor>());
        services.AddScoped<RequestState>();
        services.AddBarebone(options =>
        {
            options.Assemblies.Clear();
            options.Assemblies.Add(typeof(Site).Assembly);
            configure?.Invoke(options);
        });
        Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true })
            .CreateScope().ServiceProvider;

        Mode.CurrentMode.Returns(ContextMode.Default);
        Visibility.IsVisible(Arg.Any<IContent>()).Returns(true);

        Loader.TryGet(Arg.Any<ContentReference>(), out Arg.Any<IContent>()!).Returns(call =>
        {
            call[1] = _content.GetValueOrDefault(call.Arg<ContentReference>());
            return call[1] is not null;
        });
        Loader.TryGet(Arg.Any<Guid>(), out Arg.Any<IContent>()!).Returns(call =>
        {
            call[1] = _content.Values.FirstOrDefault(content => content.ContentGuid == call.Arg<Guid>());
            return call[1] is not null;
        });
        Urls.GetUrl(Arg.Any<ContentReference>(), Arg.Any<string>(), Arg.Any<UrlResolverArguments>())
            .Returns(call => $"/url/{call.Arg<ContentReference>().ID}/");
        Urls.GetUrl(Arg.Any<UrlBuilder>(), Arg.Any<UrlResolverArguments>())
            .Returns(call => "/resolved/" + call.Arg<UrlBuilder>().Query + call.Arg<UrlBuilder>().Fragment);
        AreaLoader.LoadContent(Arg.Any<ContentAreaItem>()).Returns(call => _items[call.Arg<ContentAreaItem>()].Content);
        AreaLoader.LoadDisplayOption(Arg.Any<ContentAreaItem>()).Returns(call =>
            _items[call.Arg<ContentAreaItem>()].DisplayOption is { } id ? new DisplayOption { Id = id } : null);
    }

    public IServiceProvider Services { get; }
    public IContentLoader Loader { get; } = Substitute.For<IContentLoader>();
    public IUrlResolver Urls { get; } = Substitute.For<IUrlResolver>();
    public IContextModeResolver Mode { get; } = Substitute.For<IContextModeResolver>();
    public IContentAreaLoader AreaLoader { get; } = Substitute.For<IContentAreaLoader>();
    public IContentVisibility Visibility { get; } = Substitute.For<IContentVisibility>();
#if CMS13
    public IContentAccessEvaluator Access { get; } = Substitute.For<IContentAccessEvaluator>();
    public EPiServer.VisualBuilder.ICompositionMapper Compositions { get; } = Substitute.For<EPiServer.VisualBuilder.ICompositionMapper>();
    public IContentAreaItemsRenderingFilter ItemFilter { get; } = Substitute.For<IContentAreaItemsRenderingFilter>();
    public IStringFragmentRenderingFilter FragmentFilter { get; } = Substitute.For<IStringFragmentRenderingFilter>();
#endif
    public LogRecorder Log { get; } = new();

    /// <summary>What is open in the editor.</summary>
    public IContentRouteHelper Route { get; } = Substitute.For<IContentRouteHelper>();

    public async Task<JsonElement> RenderAsync(IContentData content, object? model = null)
    {
        var view = await ViewAsync(content, model);
        return JsonSerializer.Deserialize<JsonElement>(view.Props.Utf8Json.Span);
    }

    public ValueTask<ComponentView> ViewAsync(IContentData content, object? model = null) =>
        Services.GetRequiredService<IViewFactory>().CreateAsync(content, model);

    public static T Page<T>(int id, Action<T>? configure = null) where T : PageData, new()
    {
        var page = new T();
        page.Property.Add(new PropertyPageReference(new PageReference(id)) { Name = "PageLink" });
        page.Property.Add(new PropertyPageReference(new PageReference(1)) { Name = "PageParentLink" });
        page.Property.Add(new PropertyString("nb") { Name = "PageLanguageBranch" });
        page.Property.Add(new PropertyDate(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)) { Name = "PageChanged" });
        page.Property.Add(new PropertyDate { Name = "PageStartPublish" });
        page.Language = new CultureInfo("nb");
        configure?.Invoke(page);
        return page;
    }

    public T Add<T>(T content) where T : IContent
    {
        _content.Add(content.ContentLink, content);
        return content;
    }

    public ContentArea Area(params IEnumerable<IContentData> contents) => Area(null, contents);

    public ContentArea Area(string? displayOption, params IEnumerable<IContentData> contents)
    {
        var items = contents.Select(content =>
        {
            var item = new ContentAreaItem();
            _items.Add(item, (content, displayOption));
            return item;
        }).ToList();

        return new FixedContentArea(items);
    }

    public static ContentArea AreaOf(params IEnumerable<ContentAreaItem> items) => new FixedContentArea([.. items]);

    public static IList<ContentAreaItem> ItemsIn(ContentArea area) =>
#if CMS13
        area.Items!;
#else
        [.. area.FilteredItems];
#endif

    public static XhtmlString Html(params IEnumerable<IStringFragment> fragments)
    {
        var html = new XhtmlString();
        foreach (var fragment in fragments)
            html.Fragments.Add(fragment);
        return html;
    }

    public UrlFragment Url(Guid target, string suffix = "") => new($"~/link/{target:N}.aspx{suffix}", Urls);

    public static StaticFragment Text(string text) => new(text);

    /// <summary>Wraps content in the kind of proxy the CMS serves, whose properties read from the property collection.</summary>
    public static T Proxy<T>(Action<PropertyDataCollection> fill) where T : class, IContentData
    {
        var proxy = new ProxyGenerator().CreateClassProxy<T>(new StoredValues());
        fill(proxy.Property);
        StoredValues.Reads.Value = 0;
        return proxy;
    }

    internal sealed class StoredValues : IInterceptor
    {
        public static AsyncLocal<int> Reads { get; } = new();

        public void Intercept(IInvocation invocation)
        {
            var name = invocation.Method.Name;
            if (name.StartsWith("get_", StringComparison.Ordinal)
                && name != "get_Property"
                && invocation.MethodInvocationTarget!.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) // As the CMS does
                && invocation.InvocationTarget is IContentData content
                && content.Property.Get(name[4..]) is { } stored)
            {
                Reads.Value++;
                invocation.ReturnValue = stored.Value;
                return;
            }

            invocation.Proceed();
        }
    }

    private sealed class FixedContentArea(List<ContentAreaItem> items) : ContentArea
    {
        public override IList<ContentAreaItem> Items => items;
#if !CMS13
        public override IEnumerable<ContentAreaItem> FilteredItems => items;
#endif
    }
}

internal sealed class LogRecorder : ILoggerProvider, ILogger
{
    public List<string> Messages { get; } = [];

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
            Messages.Add($"{formatter(state, exception)} {exception}");
    }

    public void Dispose()
    {
    }
}
