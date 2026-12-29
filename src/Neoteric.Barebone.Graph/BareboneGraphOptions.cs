using EPiServer.Core;
using Neoteric.Barebone.Graph.Cms;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph;

/// <summary>How the site answers Graph queries. The keys come from the same settings the Optimizely packages use, <c>Optimizely:ContentGraph</c>.</summary>
public sealed class BareboneGraphOptions
{
    /// <summary>The configuration section with the keys.</summary>
    public const string ConfigurationSection = "Optimizely:ContentGraph";

    /// <summary>The public key. It gives access to what is published and readable for everyone.</summary>
    public string? SingleKey { get; set; }

    /// <summary>The name that goes with <see cref="Secret"/>.</summary>
    public string? AppKey { get; set; }

    /// <summary>The secret key, in base64. It gives access to everything, drafts included.</summary>
    public string? Secret { get; set; }

    /// <summary>The address of the Graph in use. This is what to change to switch between this one and the Graph service.</summary>
    public string? GatewayAddress { get; set; }

    /// <summary>Lets the Optimizely packages on this site get their answers directly, without a call over the network. Only when the gateway is not that of the Graph service.</summary>
    public bool AnswerInProcess { get; set; } = true;

    /// <summary>Which versions there are, besides the published one. Has the name it has in the Optimizely packages, so that one setting covers both.</summary>
    public GraphVersions ContentVersionSynchronizationMode { get; set; } = GraphVersions.All;

    /// <summary>How many versions that are not published are kept in memory. More than that are read again each time an editor searches through everything.</summary>
    public int MaxVersionsInMemory { get; set; } = 50_000;

    /// <summary>Lets browsers on other sites ask. On by default, as it is for the Graph service: the public key is what decides.</summary>
    public bool AllowAnyOrigin { get; set; } = true;

    /// <summary>The largest request that is read, in bytes.</summary>
    public int MaxRequestSize { get; set; } = 1024 * 1024;

    /// <summary>Whether the site uses the Graph service. This package then does nothing.</summary>
    internal bool UsesService => !IsOwnGateway && !string.IsNullOrWhiteSpace(GatewayAddress);

    /// <summary>Whether the gateway is an address of the site itself, and not that of the Graph service.</summary>
    internal bool IsOwnGateway => Uri.TryCreate(GatewayAddress, UriKind.Absolute, out var gateway) && !$".{gateway.Host}".EndsWith(".optimizely.com", StringComparison.OrdinalIgnoreCase);

    internal HashSet<string> ExcludedTypes { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal HashSet<Type> ExcludedModels { get; } = [];

    internal List<ComputedField> Fields { get; } = [];

    /// <summary>Keeps a content type out of Graph, and those that inherit from it.</summary>
    public BareboneGraphOptions Exclude<TContent>()
        where TContent : IContentData
    {
        ExcludedModels.Add(typeof(TContent));
        return this;
    }

    /// <summary>Keeps a content type out of Graph, by its name.</summary>
    public BareboneGraphOptions Exclude(string contentType)
    {
        ExcludedTypes.Add(contentType);
        return this;
    }

    /// <summary>Adds a field that is worked out from the content. Applies to every content type that is a <typeparamref name="TContent"/>.</summary>
    /// <param name="name">The name in Graph.</param>
    /// <param name="value">Works out the value: text, rich text, a number, true or false, a date, an object with those, or a list.</param>
    /// <param name="searchable">Whether the text is part of the full-text search.</param>
    public BareboneGraphOptions AddField<TContent, TValue>(string name, Func<TContent, TValue> value, bool searchable = false)
        where TContent : IContentData
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        Fields.Add(ComputedField.Create(name, typeof(TValue), searchable ? Indexing.Searchable : Indexing.Queryable, typeof(TContent), content => value((TContent)content)));
        return this;
    }
}

/// <summary>Which versions of the content are in Graph.</summary>
public enum GraphVersions
{
    /// <summary>Only what is published. Previews then have nothing to show.</summary>
    PublishedOnly,

    /// <summary>What is published, and what editors are working on.</summary>
    DraftAndPublishedOnly,

    /// <summary>Also everything that was published before.</summary>
    All,
}
