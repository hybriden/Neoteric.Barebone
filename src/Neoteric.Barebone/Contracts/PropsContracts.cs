using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using EPiServer;
using EPiServer.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Neoteric.Barebone.Conversion;

namespace Neoteric.Barebone.Contracts;

/// <summary>Finds the converter or contract for a type, building it the first time.</summary>
internal sealed class PropsContracts
{
    [ThreadStatic]
    private static HashSet<Type>? s_creating;

    private readonly ConcurrentDictionary<Type, PropsConverter?> _converters = [];
    private readonly ConcurrentDictionary<Type, PropsContract> _contracts = [];
    private readonly ConcurrentDictionary<Type, PropsContract> _contentContracts = [];
    private readonly ContractBuilder _builder;
    private readonly BareboneOptions _options;
    private readonly IServiceProvider _services;
    private readonly bool _building;
    private readonly ILogger _logger;

    public bool OmitNulls => _options.OmitNulls;

    public PropsContracts(
        BareboneOptions options,
        BuiltInConverters builtIn,
        AssemblyScan scan,
        IServiceProvider services,
        ILogger<PropsContracts> logger,
        bool building = false)
    {
        _options = options;
        _services = services;
        _building = building;
        _logger = logger;
        _builder = new ContractBuilder(this, options, scan, services, logger);

        foreach (var converter in builtIn.All)
            _converters[converter.ValueType] = converter;

        foreach (var type in options.Converters)
        {
            var converter = CreateConverterInstance(type)!;
            _converters[converter.ValueType] = converter;
        }
    }

    /// <summary>The same contracts, as they would be if the site had no converters of its own.</summary>
    public PropsContracts WithoutConverters(BuiltInConverters builtIn, AssemblyScan scan) =>
        new(new BareboneOptions { EnumsAsNumbers = _options.EnumsAsNumbers, OmitNulls = _options.OmitNulls, ComponentName = _options.ComponentName, TeaserName = _options.TeaserName }, builtIn, scan, _services, NullLogger<PropsContracts>.Instance, _building);

    /// <summary>
    /// Creates something to ask what it writes. A build is not a real site, and may lack the settings and services it needs.
    /// Then it is asked without having been constructed, which is enough unless the answer depends on them.
    /// </summary>
    public T? Create<T>(Type type, Func<Type, object> create, Func<T, object?> ask) where T : class
    {
        try
        {
            return create(type) as T;
        }
        catch (Exception) when (_building && Answers(RuntimeHelpers.GetUninitializedObject(type)))
        {
            return (T)RuntimeHelpers.GetUninitializedObject(type);
        }

        bool Answers(object instance)
        {
            try
            {
                return ask((T)instance) is not null;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public PropsConverter? CreateConverterInstance(Type type) =>
        Create<PropsConverter>(type, t => ActivatorUtilities.CreateInstance(_services, t), static converter => converter.ValueType);

    public PropsContract Get(Type type) => _contracts.GetOrAdd(type, _builder.Build);

    /// <summary>Gets the contract for a content instance, whose own type is usually a proxy.</summary>
    public PropsContract GetForContent(IContentData content)
    {
        var type = content.GetType();
        return _contentContracts.TryGetValue(type, out var contract)
            ? contract
            : _contentContracts.GetOrAdd(type, Get(content.GetOriginalType()));
    }

    public PropsConverter<T> GetRequiredConverter<T>() => (PropsConverter<T>)GetRequiredConverter(typeof(T));

    public PropsConverter GetRequiredConverter(Type type) =>
        GetConverter(type)
        ?? throw new NotSupportedException($"There is no converter for {type}. Add one with {nameof(BareboneOptions)}.{nameof(BareboneOptions.AddConverter)}.");

    public PropsConverter? GetConverter(Type type)
    {
        if (_converters.TryGetValue(type, out var existing))
            return existing;

        // Something that is a list of itself never ends. There is no way to write that, nor to say it in TypeScript.
        if (!(s_creating ??= []).Add(type))
            return null;

        try
        {
            // Not GetOrAdd with a factory: creating one converter can look up others.
            var created = CreateConverter(type);
            return _converters.GetOrAdd(type, created);
        }
        finally
        {
            s_creating.Remove(type);
        }
    }

    /// <summary>
    /// Warns about content types with the same name in different namespaces. The CMS allows
    /// that, but they get the same component.
    /// </summary>
    public void WarnAboutSharedComponents(IEnumerable<Type> contentTypes)
    {
        foreach (var shared in contentTypes.GroupBy(type => (type.Name, Get(type).Component)).Where(types => types.Count() > 1))
            Log.ComponentShared(_logger, string.Join(" and ", shared), shared.Key.Component);
    }

    private PropsConverter? CreateConverter(Type type)
    {
        if (type.IsByRefLike || type.IsPointer || type.ContainsGenericParameters || type.IsVariableBoundArray)
            return null;

        if (type.GetCustomAttribute<PropsConverterAttribute>(inherit: false) is { } attribute)
            return CreateDeclaredConverter(type, attribute.ConverterType);

        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return Wrap(typeof(NullableConverter<>), GetConverter(underlying), underlying);

        if (type.IsEnum)
            return Create(_options.EnumsAsNumbers ? typeof(EnumNumberConverter<>) : typeof(EnumConverter<>), [type]);

        if (TryFindBaseConverter(type, out var baseConverter))
            return Create(typeof(UpcastConverter<,>), [type, baseConverter.ValueType], baseConverter);

        if (typeof(IContentData).IsAssignableFrom(type))
            return Create(typeof(ContentConverter<>), [type]);

        if (type == typeof(object))
            return new RuntimeTypeConverter();

        if (FindGenericInterface(type, typeof(IEnumerable<>)) is [var element])
        {
            // Only a real dictionary becomes an object. A list of pairs can have the same key twice, and stays a list.
            var dictionary = FindGenericInterface(type, typeof(IDictionary<,>)) ?? FindGenericInterface(type, typeof(IReadOnlyDictionary<,>));
            if (dictionary is not [var key, var value])
                return Wrap(typeof(ListConverter<,>), GetConverter(element), type, element);

            return IsKey(key) ? Wrap(typeof(DictionaryConverter<,,>), GetConverter(value), type, key, value) : null;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            return Create(typeof(ObjectConverter<>), [type], this);

        // Anything else from the platform was not made to be props. Better to leave it out than to dump its internals.
        return PlatformTypes.Contains(type) || typeof(Delegate).IsAssignableFrom(type)
            ? null
            : Create(typeof(ObjectConverter<>), [type], this);
    }

    private PropsConverter CreateDeclaredConverter(Type type, Type converterType)
    {
        if (converterType.IsGenericTypeDefinition)
            converterType = converterType.MakeGenericType(type.GenericTypeArguments);

        return CreateConverterInstance(converterType) is { } converter && converter.ValueType == type
            ? converter
            : throw new InvalidOperationException($"{type} says it is converted by {converterType}, which does not convert it.");
    }

    // The keys System.Text.Json takes too: those with one obvious way to be text.
    private static bool IsKey(Type type) =>
        type == typeof(string) || type == typeof(Guid) || type.IsEnum
        || (type.IsPrimitive && type != typeof(IntPtr) && type != typeof(UIntPtr));

    private bool TryFindBaseConverter(Type type, [NotNullWhen(true)] out PropsConverter? converter)
    {
        for (var current = type.BaseType; current is not null && current != typeof(object); current = current.BaseType)
        {
            if (_converters.TryGetValue(current, out converter) && converter is not null && !converter.IsGenerated)
                return true;
        }

        converter = null;
        return false;
    }

    private static Type[]? FindGenericInterface(Type type, Type definition) =>
        type.GetInterfaces().Prepend(type)
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition)?
            .GenericTypeArguments;

    private static PropsConverter? Wrap(Type definition, PropsConverter? inner, params Type[] arguments) =>
        inner is null ? null : Create(definition, arguments, inner);

    private static PropsConverter Create(Type definition, Type[] typeArguments, params object[] arguments) =>
        (PropsConverter)Activator.CreateInstance(definition.MakeGenericType(typeArguments), arguments)!;
}

internal static class PlatformTypes
{
    private static readonly string[] Prefixes = ["System", "Microsoft", "EPiServer", "Optimizely", "Mediachase", "Newtonsoft", "Castle"];

    public static bool Contains(Type type)
    {
        var assembly = type.Assembly.GetName().Name ?? "";
        return Prefixes.Any(prefix =>
            assembly.StartsWith(prefix, StringComparison.Ordinal)
            && (assembly.Length == prefix.Length || assembly[prefix.Length] == '.'));
    }
}
