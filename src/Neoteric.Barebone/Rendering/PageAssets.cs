using Microsoft.AspNetCore.Http;

namespace Neoteric.Barebone;

/// <summary>What a page has used so far. The layout runs after the view, so it can load what the components need.</summary>
internal sealed class PageAssets
{
    private static readonly object Key = new();

    public HashSet<string> Components { get; } = [];

    /// <summary>The elements the page already has. One that preloads a script does not run it.</summary>
    public HashSet<string> Loaded { get; } = [];

    public static PageAssets Of(HttpContext context)
    {
        if (context.Items[Key] is not PageAssets assets)
            context.Items[Key] = assets = new PageAssets();

        return assets;
    }
}
