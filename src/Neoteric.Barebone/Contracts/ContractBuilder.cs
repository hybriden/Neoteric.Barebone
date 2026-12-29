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
    private readonly Lazy<(PropsExtension[] Extensions, PropsModel[] Models, PageTeaser[] Teasers)> _parts = new(() =>
    {
        using var scope = services.CreateScope();
        return (
            [.. scan.Extensions.Select(type => contracts.Create<PropsExtension>(type, scope.ServiceProvider.GetRequiredService, static extension => extension.Name)!)],
            [.. scan.Models.Select(type => contracts.Create<PropsModel>(type, scope.ServiceProvider.GetRequiredService, static model => model.ModelType)!)],
            [.. scan.Teasers.Select(type => contracts.Create<PageTeaser>(type, scope.ServiceProvider.GetRequiredService, static teaser => teaser.TeaserType)!)]);
    });

    private static readonly string[] ReservedNames = [PropsContract.EditableName, ViewFactory.ContextName];

    public PropsContract Build(Type type)
    {
        var isContent = typeof(IContentData).IsAssignableFrom(type);
        var members = new MemberList(type);

        var model = isContent ? FindMostDerived(_parts.Value.Models, static model => model.ContentType, type, "model") : null;
        var properties = GetProperties(type, isContent).ToList();

        if (model is not null)
        {
            AddModel(members, model);
        }
        else
        {
            foreach (var property in properties)
                AddProperty(members, type, property, isContent);
        }

        if (!isContent)
            return new PropsContract(type, members.All);

        var fromModel = model is null ? 0 : members.All.Count;

        if (members.All.FirstOrDefault(member => ReservedNames.Contains(member.Name)) is { } reserved)
            throw new InvalidOperationException($"{type} has a property named '{reserved.Name}', which is reserved. Rename the prop with [JsonPropertyName].");

        foreach (var extension in _parts.Value.Extensions.Where(extension => extension.ContentType.IsAssignableFrom(type)))
            AddExtension(members, extension);

        AddStandardMembers(members, type);

        if (members.All.Exists(member => member.Name == "key"))
            Log.KeyIsLost(logger, type.Name);

        // With a model, the properties can still be edited on the page. Which of them it uses, only the component knows.
        var editable = model is null
            ? members.All.Select(member => member.StoredName).OfType<string>()
            : properties.Where(IsStored).Select(property => property.Name).Distinct();

        PropsMember[] own = [.. members.All.Skip(fromModel)];
        var contentModel = model is null ? null : CreateModel(model, [.. members.All.Take(fromModel)]);

        return new PropsContract(type, own, editable)
        {
            Component = NameFrom(options.ComponentName, type),
            Stored = [.. properties.Where(IsStoredByCms).DistinctBy(property => property.Name).Select(property => (property, PropNameOf(property)))],
            Model = contentModel,
            Teaser = typeof(PageData).IsAssignableFrom(type) ? BuildTeaser(type, own, contentModel) : null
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

        var name = PropNameOf(property);
        var stored = isContent && IsStored(property);

        // The CMS has null for what nobody has filled in, whatever C# says and whatever the property is set to. Except for blocks.
        var nullable = !property.PropertyType.IsValueType
            && ((stored && !typeof(BlockData).IsAssignableFrom(property.PropertyType))
                || new NullabilityInfoContext().Create(property).ReadState is not NullabilityState.NotNull);

        members.Add(property.Name, CreateMember(
            typeof(PropertyMember<,>), [type, property.PropertyType], name, property, converter, nullable, stored));
    }

    private static string PropNameOf(PropertyInfo property) =>
        property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);

    // Not inherited: an override with logic in it still counts as computed when what it overrides is not.
    private static bool IsStored(PropertyInfo property) =>
        property.SetMethod is not null && property.GetMethod!.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

    /// <summary>Whether the CMS has a value for the property, whatever the code makes of it. The rule is the CMS's own.</summary>
    private static bool IsStoredByCms(PropertyInfo property) =>
        property is { GetMethod: { IsVirtual: true, IsFinal: false }, SetMethod.IsPublic: true };

    private void AddModel(MemberList members, PropsModel model)
    {
        if (!GetConverterFor(model, model.ModelType).WritesProperties)
            throw new InvalidOperationException($"{model.GetType()} creates a {model.ModelType}, which does not have props of its own. Use a class or record.");

        foreach (var member in contracts.Get(model.ModelType).Members)
        {
            members.Add($"{model.ModelType}.{member.Name}", member);

            // Easily brought along from a view model made for Razor. Something as general as IContent is more likely to be other content.
            var type = member.Converter.ValueType;
            if (type.IsAssignableFrom(model.ContentType) && !PlatformTypes.Contains(type))
                Log.ModelContainsContent(logger, model.ModelType.Name, member.Name, type.Name);
        }
    }

    private static ContentModel CreateModel(PropsModel model, PropsMember[] members) =>
        (ContentModel)Activator.CreateInstance(
            typeof(ContentModel<,>).MakeGenericType(model.ContentType, model.ModelType), model.GetType(), members)!;

    private PropsConverter? GetConverter(PropertyInfo property)
    {
        if (property.GetCustomAttribute<PropsConverterAttribute>() is not { } attribute)
            return contracts.GetConverter(property.PropertyType);

        return contracts.CreateConverterInstance(attribute.ConverterType) is { } converter
            && converter.ValueType == property.PropertyType
                ? converter
                : throw new InvalidOperationException($"{property.DeclaringType}.{property.Name} is a {property.PropertyType}, which {attribute.ConverterType} does not convert.");
    }

    private PropsConverter GetConverterFor(object source, Type type) =>
        contracts.GetConverter(type)
        ?? throw new NotSupportedException($"{source.GetType()} gives a {type}, which there is no converter for. Add one with {nameof(BareboneOptions)}.{nameof(BareboneOptions.AddConverter)}.");

    private void AddExtension(MemberList members, PropsExtension extension)
    {
        if (string.IsNullOrEmpty(extension.Name))
            throw new InvalidOperationException($"{extension.GetType()} has no {nameof(PropsExtension.Name)}.");

        var converter = GetConverterFor(extension, extension.PropType);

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
                ? new ComputedMember<TOwner, T>(name, contracts.GetRequiredConverter<T>(), nullable, getValue) { IsStandard = true }
                : null;

        static string Id(ContentReference? reference) => (reference?.ID ?? 0).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The most derived type wins, and there is no sensible way to choose between two for the same one.</summary>
    private static T? FindMostDerived<T>(T[] all, Func<T, Type> typeOf, Type type, string description) where T : class
    {
        var candidates = all.Where(one => typeOf(one).IsAssignableFrom(type)).ToList();
        if (candidates.Count == 0)
            return null;

        var best = candidates.Where(one => candidates.TrueForAll(other => typeOf(other).IsAssignableFrom(typeOf(one)))).ToList();
        return best is [var winner]
            ? winner
            : throw new InvalidOperationException(
                $"{type} has more than one {description}: {string.Join(", ", (best.Count > 0 ? best : candidates).Select(one => one.GetType()))}.");
    }

    private TeaserContract BuildTeaser(Type type, PropsMember[] members, ContentModel? contentModel)
    {
        TeaserModel? model = null;
        if (FindMostDerived(_parts.Value.Teasers, static teaser => teaser.PageType, type, "teaser") is { } teaser)
        {
            var converter = GetConverterFor(teaser, teaser.TeaserType);
            model = (TeaserModel)Activator.CreateInstance(
                typeof(TeaserModel<,>).MakeGenericType(teaser.PageType, teaser.TeaserType), teaser.GetType(), converter)!;
        }

        return new TeaserContract(
            NameFrom(options.TeaserName, type), model, contentModel?.With(WithoutOtherContent(contentModel.Members)), WithoutOtherContent(members));

        static PropsMember[] WithoutOtherContent(PropsMember[] members) =>
            [.. members.Where(member => !HoldsOtherContent(member.Converter.ValueType))];
    }

    private static string NameFrom(Func<Type, string> option, Type type, [CallerArgumentExpression(nameof(option))] string source = "") =>
        option(type) is { Length: > 0 } name
            ? name
            : throw new InvalidOperationException($"{source.Replace("options", nameof(BareboneOptions), StringComparison.Ordinal)} gives no name for {type}.");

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

        public List<PropsMember> All => _members;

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
