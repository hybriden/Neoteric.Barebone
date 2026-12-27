using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace Neoteric.Barebone.Node;

/// <summary>Renders components in Node, remembering the result if there is a cache.</summary>
internal sealed class NodeRenderer(NodePool pool, NodeOptions options) : IServerRenderer, IDisposable
{
    private readonly MemoryCache? _cache = options.CacheMegabytes > 0
        ? new MemoryCache(new MemoryCacheOptions { SizeLimit = options.CacheMegabytes * 1024L * 1024L })
        : null;

    private readonly ConcurrentDictionary<CacheKey, Lazy<Task<string?>>> _rendering = [];

    public Task<string?> RenderAsync(ComponentView view, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(view);

        if (_cache is null)
            return pool.RenderAsync(view).WaitAsync(cancellationToken);

        var key = new CacheKey(view);
        if (_cache.TryGetValue(key, out string? html))
            return Task.FromResult(html);

        // Requests for the same thing at the same time share one render, which outlives any one of them being aborted.
        return _rendering.GetOrAdd(key, _ => new(() => RenderAndStoreAsync(_cache, key, view)))
            .Value.WaitAsync(cancellationToken);
    }

    public void Dispose() => _cache?.Dispose();

    private async Task<string?> RenderAndStoreAsync(MemoryCache cache, CacheKey key, ComponentView view)
    {
        try
        {
            var html = await pool.RenderAsync(view).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(html))
            {
                cache.Set(key, html, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = options.CacheDuration,
                    Size = html.Length * sizeof(char) + key.Size
                });
            }

            return html;
        }
        finally
        {
            _rendering.TryRemove(key, out _);
        }
    }

    /// <remarks>
    /// The props themselves are compared, and not just a hash of them. They can hold what visitors type, and nobody should be
    /// able to craft props that are mistaken for someone else's.
    /// </remarks>
    private sealed class CacheKey : IEquatable<CacheKey>
    {
        private readonly string _component;
        private readonly ReadOnlyMemory<byte> _props;
        private readonly int _hash;

        public CacheKey(ComponentView view)
        {
            _component = view.Component;
            _props = view.Props.Utf8Json;

            var hash = new HashCode();
            hash.Add(_component);
            hash.AddBytes(_props.Span);
            _hash = hash.ToHashCode();
        }

        public int Size => _props.Length;

        public bool Equals(CacheKey? other) =>
            other is not null && _hash == other._hash && _component == other._component && _props.Span.SequenceEqual(other._props.Span);

        public override bool Equals(object? obj) => Equals(obj as CacheKey);

        public override int GetHashCode() => _hash;
    }
}
