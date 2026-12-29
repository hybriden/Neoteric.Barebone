using System.Collections;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Neoteric.Barebone.Graph.Cms;

/// <summary>What the site wants to keep out of Graph, and the fields it adds. Both from our own options and from the conventions given to Optimizely's package, so that they need not be written twice.</summary>
internal sealed class ContentRules
{
    /// <summary>We do not depend on the package, since this works without it, so its options are found by name.</summary>
    private const string Conventions = "Optimizely.Graph.Cms.Conventions.GraphConventionOptions, Optimizely.Graph.Cms";

    private readonly HashSet<string> _excludedNames;
    private readonly List<Type> _excluded;
    private readonly List<ComputedField> _fields;

    public ContentRules(BareboneGraphOptions options, IServiceProvider services) : this(options, services, Type.GetType(Conventions)) { }

    internal ContentRules(BareboneGraphOptions options, IServiceProvider services, Type? conventions)
    {
        _excludedNames = options.ExcludedTypes;
        _excluded = [.. options.ExcludedModels];
        _fields = [.. options.Fields];
        if (conventions is null || (services.GetService(typeof(IOptions<>).MakeGenericType(conventions)) as IOptions<object>)?.Value is not { } given)
        {
            return;
        }
        _excluded.AddRange(Read<IEnumerable<Type>>(given, "ExcludedContentTypes"));
        foreach (DictionaryEntry entry in Read<IDictionary>(given, "ComputedFields"))
        {
            foreach (var field in (IEnumerable)entry.Value!)
            {
                _fields.Add(Field((Type)entry.Key, Read<Expression>(field, "Body"), Read<IndexingType>(field, "IndexingType"), services.GetRequiredService<IServiceScopeFactory>()));
            }
        }
    }

    /// <summary>A type is left out along with those that build on it.</summary>
    public bool Excludes(ContentType type) => _excludedNames.Contains(type.Name) || (type.ModelType is not null && _excluded.Exists(excluded => excluded.IsAssignableFrom(type.ModelType)));

    /// <summary>An editor can keep an item out of Graph by taking away the access of the role that stands for search engines.</summary>
    public static bool IsHiddenFromIndexers(IContent content) =>
        content is IContentSecurable securable && securable.GetContentSecurityDescriptor() is { } rights
        && !rights.Entries.Any(entry => entry.EntityType == SecurityEntityType.Role && entry.Name.Equals(SearchIndexerRole.RoleName, StringComparison.OrdinalIgnoreCase) && entry.Access.HasFlag(AccessLevel.Read));

    /// <summary>When two have the same name, the one for the most specific type counts.</summary>
    public IReadOnlyList<ComputedField> FieldsOf(ContentType type)
    {
        if (type.ModelType is not { } model || _fields.Count == 0)
        {
            return [];
        }
        var fields = new Dictionary<string, ComputedField>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in _fields.Where(field => field.Content.IsAssignableFrom(model)))
        {
            if (!fields.TryGetValue(field.Model.Name, out var known) || known.Content.IsAssignableFrom(field.Content))
            {
                fields[field.Model.Name] = field;
            }
        }
        return [.. fields.Values];
    }

    private static T Read<T>(object from, string property) =>
        from.GetType().GetProperty(property)?.GetValue(from) is T value ? value : throw new InvalidOperationException($"This version of Optimizely.Graph.Cms has other conventions than expected: {from.GetType().Name}.{property} is missing. Look for a newer Neoteric.Barebone.Graph.");

    /// <summary>The expression only points out a method. It may want the services of the site, and it may be asynchronous.</summary>
    private static ComputedField Field(Type content, Expression body, IndexingType indexing, IServiceScopeFactory scopes)
    {
        if ((body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : body) is not MethodCallExpression { Method: var method })
        {
            throw new InvalidOperationException($"A field on {content.Name} is not a call to a method: {body}.");
        }
        var item = Expression.Parameter(typeof(IContentData));
        var services = Expression.Parameter(typeof(IServiceProvider));
        var isExtension = method.IsDefined(typeof(ExtensionAttribute), false);
        var parameters = method.GetParameters();
        var arguments = parameters.Select((parameter, i) =>
            isExtension && i == 0 ? Expression.Convert(item, parameter.ParameterType)
            : parameter.ParameterType == typeof(IServiceProvider) ? (Expression)services
            : parameter.ParameterType == typeof(CancellationToken) ? Expression.Default(typeof(CancellationToken))
            : throw new InvalidOperationException($"The field {method.Name} on {content.Name} wants a {parameter.ParameterType.Name}. Only IServiceProvider and CancellationToken are possible.")).ToList();
        Expression call = Expression.Call(method.IsStatic ? null : Expression.Convert(item, method.DeclaringType!), method, arguments);
        var type = method.ReturnType;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
        {
            type = type.GetGenericArguments()[0];
            // Content is read on threads of its own, so waiting here holds up nobody.
            call = Expression.Property(call, nameof(Task<>.Result));
        }
        var value = Expression.Lambda<Func<IContentData, IServiceProvider, object?>>(Expression.Convert(call, typeof(object)), item, services).Compile();
        return ComputedField.Create(method.Name, type, ComputedObject.IndexingOf(indexing), content, parameters.Any(parameter => parameter.ParameterType == typeof(IServiceProvider)) ? InScope : content => value(content, null!));

        object? InScope(IContentData content)
        {
            var scope = scopes.CreateAsyncScope();
            try
            {
                return value(content, scope.ServiceProvider);
            }
            finally
            {
                scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
    }
}
