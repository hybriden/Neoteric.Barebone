using EPiServer.Core;

namespace Neoteric.Barebone;

/// <summary>What was found in <see cref="BareboneOptions.Assemblies"/>.</summary>
internal sealed class AssemblyScan
{
    public AssemblyScan(IEnumerable<System.Reflection.Assembly> assemblies)
    {
        var types = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false })
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();

        ContentTypes = types.FindAll(type => type.IsAssignableTo(typeof(IContentData)));
        Extensions = types.FindAll(type => type.IsAssignableTo(typeof(PropsExtension)));
        Models = types.FindAll(type => type.IsAssignableTo(typeof(PropsModel)));
        Teasers = types.FindAll(type => type.IsAssignableTo(typeof(PageTeaser)));

        var contexts = types.FindAll(type => type.IsAssignableTo(typeof(PageContext)));
        if (contexts.Count > 1)
            throw new InvalidOperationException($"There can only be one page context, but found {string.Join(", ", contexts)}.");

        Context = contexts.SingleOrDefault();
    }

    public List<Type> ContentTypes { get; }

    public List<Type> Extensions { get; }

    public List<Type> Models { get; }

    public List<Type> Teasers { get; }

    public Type? Context { get; }

    /// <summary>The type of the data the page context supplies.</summary>
    public Type? ContextType
    {
        get
        {
            var type = Context;
            while (type is not null && !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(PageContext<>)))
                type = type.BaseType;

            return type?.GenericTypeArguments[0];
        }
    }
}
