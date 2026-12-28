using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Neoteric.Barebone;

/// <summary>Looks up what Vite has built. A new build is noticed without a restart.</summary>
/// <param name="options">The options.</param>
/// <param name="environment">Knows where the site is.</param>
/// <param name="logger">The logger.</param>
public sealed class AssetManifest(BareboneOptions options, IHostEnvironment environment, ILogger<AssetManifest> logger)
{
    private readonly string _path = Path.Combine(environment.ContentRootPath, options.Assets.Manifest);
    private Build? _build;

    /// <summary>Gets the URLs of an entry.</summary>
    /// <param name="entry">The entry, as it is written in Vite's configuration.</param>
    /// <param name="components">
    /// Components that are used with it. Those with files of their own, named after them or in a folder that is, are included.
    /// </param>
    /// <returns>The URLs, or <c>null</c> if it has not been built. The log says why.</returns>
    public EntryAssets? Find(string entry, params IEnumerable<string> components)
    {
        ArgumentNullException.ThrowIfNull(components);

        var build = Current(); // Asks the disk, so once has to be enough
        if (Get(entry) is not { } main)
            return null;

        List<string> styles = [.. main.Styles];
        List<string?> modules = [.. main.Modules];

        foreach (var component in components)
        {
            if (!build.Components.TryGetValue(component, out var key) || Get(key) is not { } assets)
                continue;

            styles.AddRange(assets.Styles);
            modules.AddRange(assets.Modules);
            modules.Add(assets.Script);
        }

        return main with
        {
            Styles = [.. styles.Distinct()],
            Modules = [.. modules.OfType<string>().Distinct().Where(module => module != main.Script)],
        };

        EntryAssets? Get(string key) =>
            build.Entries.GetOrAdd(key, static (key, args) => args.This.Collect(key, args.Chunks), (This: this, build.Chunks));
    }

    private Build Current()
    {
        var written = File.GetLastWriteTimeUtc(_path);
        if (_build is not { } build || build.Written != written)
            _build = build = new Build(written, Read());

        return build;
    }

    private Dictionary<string, Chunk> Read()
    {
        try
        {
            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<Dictionary<string, Chunk>>(file, JsonSerializerOptions.Web) ?? [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.ManifestUnreadable(logger, exception, _path);
            return [];
        }
    }

    private EntryAssets? Collect(string entry, Dictionary<string, Chunk> chunks)
    {
        if (!chunks.TryGetValue(entry, out var main))
        {
            if (chunks.Count > 0)
                Log.EntryMissing(logger, entry, _path);
            return null;
        }

        var seen = new HashSet<string> { entry };
        var styles = new List<string>(main.Css ?? []);
        var modules = new List<string>();
        FollowImports(main);

        // This is how Vite lists scripts that did nothing but import styles.
        var isStyle = main.File.EndsWith(".css", StringComparison.OrdinalIgnoreCase);
        if (isStyle)
            styles.Add(main.File);

        return new EntryAssets(isStyle ? null : UrlTo(main.File), [.. styles.Distinct().Select(UrlTo)], [.. modules.Select(UrlTo)]);

        void FollowImports(Chunk chunk)
        {
            foreach (var key in chunk.Imports ?? [])
            {
                if (!seen.Add(key) || !chunks.TryGetValue(key, out var import))
                    continue;

                FollowImports(import);
                styles.AddRange(import.Css ?? []);
                modules.Add(import.File);
            }
        }
    }

    private string UrlTo(string file) => $"{options.Assets.BaseUrl.TrimEnd('/')}/{file}";

    private sealed record Build(DateTime Written, Dictionary<string, Chunk> Chunks)
    {
        public ConcurrentDictionary<string, EntryAssets?> Entries { get; } = [];

        /// <summary>The key of each component. The names are found the same way as in the browser.</summary>
        public Dictionary<string, string> Components { get; } = Chunks
            .Where(chunk => chunk.Value.IsDynamicEntry)
            .GroupBy(chunk => NameOf(chunk.Key))
            .ToDictionary(chunks => chunks.Key, chunks => chunks.First().Key);

        private static string NameOf(string path)
        {
            var name = Path.GetFileName(path).Split('.')[0];
            return name == "index" && Path.GetFileName(Path.GetDirectoryName(path)) is { Length: > 0 } folder ? folder : name;
        }
    }

    private sealed record Chunk(string File, string[]? Css, string[]? Imports, bool IsDynamicEntry);
}

/// <summary>What a page needs for an entry.</summary>
/// <param name="Script">The URL of the script, or <c>null</c> if there are only styles.</param>
/// <param name="Styles">The URLs of the style sheets.</param>
/// <param name="Modules">The URLs of what the script imports, so that the browser can get them at once.</param>
public sealed record EntryAssets(string? Script, IReadOnlyList<string> Styles, IReadOnlyList<string> Modules);
