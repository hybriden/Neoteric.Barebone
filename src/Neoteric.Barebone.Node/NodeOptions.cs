namespace Neoteric.Barebone.Node;

/// <summary>How components are rendered in Node.</summary>
public sealed class NodeOptions
{
    /// <summary>
    /// The JavaScript module that renders, relative to the content root. It exports
    /// <c>render(component, props)</c>, which returns HTML or a promise of it.
    /// </summary>
    public string Entry { get; set; } = "";

    /// <summary>The Node executable. By default, the one on the path.</summary>
    public string NodePath { get; set; } = "node";

    /// <summary>Extra arguments to Node, such as <c>--max-old-space-size=512</c>.</summary>
    public IList<string> NodeArguments { get; } = [];

    /// <summary>The number of Node processes. Each renders one component at a time.</summary>
    public int Processes { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <summary>
    /// How long one render may take. JavaScript cannot be interrupted, so a process that exceeds this is replaced.
    /// </summary>
    public TimeSpan RenderTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How long Node may take to load <see cref="Entry"/>.</summary>
    public TimeSpan StartTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How many renders may wait for a process. Beyond this, they are left to the browser.</summary>
    public int QueueLimit { get; set; } = 100;

    /// <summary>
    /// The size of the HTML cache, in megabytes, or 0 for no cache. The component and its props are the key, so
    /// components must not depend on anything else, such as the time or server-side state.
    /// </summary>
    public int CacheMegabytes { get; set; }

    /// <summary>How long HTML may be cached.</summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(10);

    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(NodePath);
        ArgumentOutOfRangeException.ThrowIfLessThan(Processes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(QueueLimit, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(CacheMegabytes);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RenderTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(StartTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(CacheDuration, TimeSpan.Zero);
    }
}
