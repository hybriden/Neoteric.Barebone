using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using EPiServer.Core;
using EPiServer.DataAnnotations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
#if CMS13
using EPiServer.VisualBuilder.Compositions;
using Neoteric.Barebone.Conversion;
#endif

namespace Neoteric.Barebone.Contracts;

/// <summary>Works out the props of a type from its public properties, extensions and teasers.</summary>
internal sealed class ContractBuilder(
    PropsContracts contracts,
    BareboneOptions options,
    AssemblyScan scan,
    IServiceProvider services,
    ILogger logger)
{
    // Only what they say about themselves is kept. The ones that do the work belong to a request.
    private readonly Lazy<(PropsExtension[] Extensions, PageTeaser[] Teasers)> _parts = new(() =>
    {
        using var scope = services.CreateScope();
        return (
            [.. scan.Extensions.Select(type => contracts.Create<PropsExtension>(type, scope.ServiceProvider.GetRequiredService, static extension => extension.Name)!)],
            [.. scan.Teasers.Select(type => contracts.Create<PageTeaser>(type, scope.ServiceProvider.GetRequiredService, static teaser => teaser.TeaserType)!)]);
    });

    private static readonly string[] ReservedNames = [PropsContract.EditableName, ViewFactory.ContextName];

    public PropsContract Build(Type type)
    {
        var isContent = typeof(IContentData).IsAssignableFrom(type);
        var members = new MemberList(type);

        foreach (var property in GetProperties(type, isContent))
            AddProperty(members, type, property, isContent);

        if (!isContent)
            return new PropsContract(type, isContent, members.All);

        if (members.All.FirstOrDefault(member => ReservedNames.Contains(member.Name)) is { } reserved)
            throw new InvalidOperationException($"{type} has a property named '{reserved.Name}', which is reserved. Rename the prop with [JsonPropertyName].");

        foreach (var extension in _parts.Value.Extensions.Where(extension => extension.ContentType.IsAssignableFrom(type)))
            AddExtension(members, extension);

        AddStandardMembers(members, type);

        return new PropsContract(type, isContent, members.All)
        {
            Component = options.ComponentName(type),
            Teaser = typeof(PageData).IsAssignableFrom(type) ? BuildTeaser(type, members.All) : null
        };
    }

    private static IEnumerable<PropertyInfo> GetProperties(Type type, bool isContent)
    {
        var declaring = type.IsInterface ? type.GetInterfaces().Prepend(type) : [type];
        var properties = declaring
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0)
            .Where(p => p.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always });

        if (!isContent)
            return properties;

        // What the CMS itself declares is plumbing, whether inherited or implemented through one of its interfaces.
        var plumbing = type.GetInterfaces()
            .Where(PlatformTypes.Contains)
            .SelectMany(i => i.GetProperties())
            .Select(p => p.Name)
            .ToHashSet();

        return properties.Where(p =>
            !PlatformTypes.Contains(p.DeclaringType!)
            && !plumbing.Contains(p.Name)
            && !p.IsDefined(typeof(IgnoreAttribute)));
    }

    private void AddProperty(MemberList members, Type type, PropertyInfo property, bool isContent)
    {
        var converter = GetConverter(property);
        if (converter is null)
        {
            Log.PropertyUnsupported(logger, type.Name, property.Name, property.PropertyType.Name);
            return;
        }

        var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
            ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);
        var nullable = !property.PropertyType.IsValueType
            && new NullabilityInfoContext().Create(property).ReadState is not NullabilityState.NotNull;

        // Not inherited: an override with logic in it still counts as computed when what it overrides is not.
        var stored = isContent && property.SetMethod is not null
            && property.GetMethod!.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

        members.Add(property.Name, CreateMember(
            typeof(PropertyMember<,>), [type, property.PropertyType], name, property, converter, nullable, stored));
    }

    private PropsConverter? GetConverter(PropertyInfo property)
    {
        if (property.GetCustomAttribute<PropsConverterAttribute>() is not { } attribute)
            return contracts.GetConverter(property.PropertyType);

        return contracts.CreateConverterInstance(attribute.ConverterType) is { } converter
            && converter.ValueType == property.PropertyType
                ? converter
                : throw new InvalidOperationException($"{property.DeclaringType}.{property.Name} is a {property.PropertyType}, which {attribute.ConverterType} does not convert.");
    }

    private void AddExtension(MemberList members, PropsExtension extension)
    {
        var converter = contracts.GetRequiredConverter(extension.PropType);

        var member = (PropsMember)CreateExtensionMemberMethod
            .MakeGenericMethod(extension.ContentType, extension.PropType)
            .Invoke(null, [extension, converter])!;

        members.Add($"{extension.GetType()}", member);
    }

    private static readonly MethodInfo CreateExtensionMemberMethod =
        typeof(ContractBuilder).GetMethod(nameof(CreateExtensionMember), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static ComputedMember<TContent, TValue> CreateExtensionMember<TContent, TValue>(
        PropsExtension<TContent, TValue> extension, PropsConverter<TValue> converter) where TContent : IContentData
    {
        var type = extension.GetType();
        var getValue = extension.GetValue;
        var nullable = new NullabilityInfoContext().Create(getValue.Method.ReturnParameter).ReadState is not NullabilityState.NotNull;

        return new(extension.Name, converter, nullable && !typeof(TValue).IsValueType,
            (content, scope) => scope.Get<PropsExtension<TContent, TValue>>(type).GetValue(content, scope));
    }

    /// <summary>Adds what the CMS knows about every item, unless the content type has a prop by that name already.</summary>
    private void AddStandardMembers(MemberList members, Type type)
    {
        members.TryAdd(Computed<ILocale, string>("locale", static (content, _) => content.Language?.Name ?? ""));

        if (typeof(PageData).IsAssignableFrom(type))
        {
            members.TryAdd(Computed<PageData, string>("contentLink", static (page, _) => Id(page.ContentLink)));
            members.TryAdd(Computed<PageData, string>("parentLink", static (page, _) => Id(page.ParentLink)));
            members.TryAdd(Computed<PageData, DateTime?>("startPublish", static (page, _) => page.StartPublish));
            members.TryAdd(Computed<PageData, DateTime>("changed", static (page, _) => page.Changed));
        }

        if (typeof(IContentMedia).IsAssignableFrom(type))
            members.TryAdd(Computed<IContentMedia, string>("url", static (media, scope) => scope.UrlTo(media.ContentLink), nullable: true));

#if CMS13
        members.TryAdd(Computed<EPiServer.VisualBuilder.ExperienceData, CompositionNode>("composition", Compositions.Of));
        members.TryAdd(Computed<EPiServer.VisualBuilder.SectionData, CompositionNode>("composition", Compositions.Of, nullable: true));
#endif

        PropsMember? Computed<TOwner, T>(string name, Func<TOwner, PropsScope, T?> getValue, bool nullable = false) =>
            typeof(TOwner).IsAssignableFrom(type)
                ? new ComputedMember<TOwner, T>(name, contracts.GetRequiredConverter<T>(), nullable, getValue)
                : null;

        static string Id(ContentReference? reference) => (reference?.ID ?? 0).ToString(CultureInfo.InvariantCulture);
    }

    private TeaserContract BuildTeaser(Type type, IReadOnlyList<PropsMember> members)
    {
        // The most derived page type wins, and there is no sensible way to choose between two for the same one.
        var candidates = _parts.Value.Teasers.Where(teaser => teaser.PageType.IsAssignableFrom(type)).ToList();
        var best = candidates.Where(teaser => candidates.TrueForAll(other => other.PageType.IsAssignableFrom(teaser.PageType))).ToList();
        if (best.Count > 1)
            throw new InvalidOperationException($"{best[0].PageType} has more than one teaser: {string.Join(", ", best.Select(t => t.GetType()))}.");

        TeaserModel? model = null;
        if (best is [var teaser])
        {
            var converter = contracts.GetRequiredConverter(teaser.TeaserType);
            model = (TeaserModel)Activator.CreateInstance(
                typeof(TeaserModel<,>).MakeGenericType(teaser.PageType, teaser.TeaserType), teaser.GetType(), converter)!;
        }

        return new TeaserContract(
            options.TeaserName(type),
            model,
            [.. members.Where(member => !HoldsOtherContent(member.Converter.ValueType))]);
    }

    private static bool HoldsOtherContent(Type type) =>
#if CMS13
        type == typeof(CompositionNode) ||
#endif
        type == typeof(ContentArea);

    private static PropsMember CreateMember(Type definition, Type[] typeArguments, params object[] arguments) =>
        (PropsMember)Activator.CreateInstance(definition.MakeGenericType(typeArguments), arguments)!;

    /// <summary>Collects members, keeping their names unique.</summary>
    private sealed class MemberList(Type type)
    {
        private readonly Dictionary<string, string> _sources = [];
        private readonly List<PropsMember> _members = [];

        public IReadOnlyList<PropsMember> All => _members;

        public void Add(string source, PropsMember member)
        {
            if (_sources.TryAdd(member.Name, source))
                _members.Add(member);

            // A property redeclared with 'new' is listed twice, the most derived first. That one is the right one.
            else if (_sources[member.Name] != source)
                throw new InvalidOperationException($"{type} has two props named '{member.Name}': {_sources[member.Name]} and {source}.");
        }

        public void TryAdd(PropsMember? member)
        {
            if (member is not null && _sources.TryAdd(member.Name, member.Name))
                _members.Add(member);
        }
    }
}
