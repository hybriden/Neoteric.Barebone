using System.Collections.Concurrent;
using System.Security.Cryptography;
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

        var key = CacheKey.For(view);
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
                    Size = html.Length * sizeof(char)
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
    /// The hash is a cryptographic one because props can hold what visitors type, and nobody should be able to craft
    /// props that are mistaken for someone else's.
    /// </remarks>
    private readonly record struct CacheKey(string Component, UInt128 High, UInt128 Low)
    {
        public static CacheKey For(ComponentView view)
        {
            Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(view.Props.Utf8Json.Span, hash);

            return new CacheKey(
                view.Component,
                System.Buffers.Binary.BinaryPrimitives.ReadUInt128LittleEndian(hash),
                System.Buffers.Binary.BinaryPrimitives.ReadUInt128LittleEndian(hash[16..]));
        }
    }
}
