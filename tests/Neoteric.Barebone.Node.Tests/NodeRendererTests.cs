using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Json;

namespace Neoteric.Barebone.Node.Tests;

public sealed class NodeRendererTests : IAsyncLifetime
{
    private readonly List<IHost> _hosts = [];
    private readonly Recorder _log = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var host in _hosts)
        {
            await host.StopAsync();
            host.Dispose();
        }
    }

    private async Task<IReactServerRenderer> StartAsync(Action<NodeOptions>? configure = null)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new() { ContentRootPath = AppContext.BaseDirectory });
        builder.Services.AddSingleton<ILogger<NodePool>>(_log);
        builder.Services.AddBareboneNode(options =>
        {
            options.Entry = "entry.mjs";
            options.Processes = 1;
            configure?.Invoke(options);
        });

        var host = builder.Build();
        _hosts.Add(host);
        await host.StartAsync();
        return host.Services.GetRequiredService<IReactServerRenderer>();
    }

    private static ReactView View(string component, object? props = null) =>
        new(component, new ReactProps(JsonSerializer.SerializeToUtf8Bytes(props ?? new { })), []);

    private static Task<string?> Render(IReactServerRenderer renderer, string component, object? props = null) =>
        renderer.RenderAsync(View(component, props), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

    [Theory]
    [InlineData("")]
    [InlineData("Blåbær 日本語 🎉 </script>")]
    public async Task Renders_a_component_with_its_props(string text) =>
        Assert.Equal($"<p>{text}</p>", await Render(await StartAsync(), "Echo", new { text }));

    [Fact]
    public async Task Handles_props_and_html_far_larger_than_a_pipe()
    {
        var text = string.Concat(Enumerable.Repeat("ø🎉x", 500_000));
        Assert.Equal($"<p>{text}</p>", await Render(await StartAsync(), "Echo", new { text }));
    }

    [Fact]
    public async Task Awaits_asynchronous_renders() =>
        Assert.Equal("later", await Render(await StartAsync(), "Async", new { text = "later" }));

    [Fact]
    public async Task Leaves_a_component_that_renders_nothing_to_the_browser() =>
        Assert.Equal("", await Render(await StartAsync(), "Nothing"));

    [Fact]
    public async Task Runs_the_production_build_of_react_unless_in_development() =>
        Assert.Equal("production", await Render(await StartAsync(), "Environment"));

    [Fact]
    public async Task What_components_print_goes_to_the_log()
    {
        var renderer = await StartAsync();

        Assert.Equal("ok", await Render(renderer, "Chatty"));
        Assert.Equal("<p>next</p>", await Render(renderer, "Echo", new { text = "next" }));
        await WaitUntil(() => _log.Contains("from console.log") && _log.Contains("from stdout"));
    }

    [Fact]
    public async Task An_error_reaches_the_caller_and_the_process_lives_on()
    {
        var renderer = await StartAsync();
        var before = await Render(renderer, "Count");

        var exception = await Assert.ThrowsAsync<NodeRenderException>(() => Render(renderer, "Broken"));

        Assert.Contains("Component is broken", exception.Message, StringComparison.Ordinal);
        Assert.Contains("entry.mjs", exception.Message, StringComparison.Ordinal);
        Assert.Equal(Pid(before), Pid(await Render(renderer, "Count")));
    }

    [Fact]
    public async Task An_endless_render_is_killed_and_the_process_replaced()
    {
        var renderer = await StartAsync(options => options.RenderTimeout = TimeSpan.FromMilliseconds(300));
        var before = Pid(await Render(renderer, "Count"));

        await Assert.ThrowsAsync<TimeoutException>(() => Render(renderer, "Endless"));

        Assert.NotEqual(before, Pid(await Render(renderer, "Count")));
        Assert.True(HasExited(before));
    }

    [Fact]
    public async Task A_crash_is_survived()
    {
        var renderer = await StartAsync();

        await Assert.ThrowsAnyAsync<IOException>(() => Render(renderer, "Exit"));

        Assert.Equal("<p>back</p>", await Render(renderer, "Echo", new { text = "back" }));
    }

    [Theory]
    [InlineData("node-that-does-not-exist", "entry.mjs")]
    [InlineData("node", "missing.mjs")]
    [InlineData("node", "broken.mjs")]
    public async Task Without_a_working_node_components_are_left_to_the_browser_at_once(string node, string entry)
    {
        var renderer = await StartAsync(options => (options.NodePath, options.Entry) = (node, entry));
        await WaitUntil(() => _log.Contains("could not start"));

        var watch = Stopwatch.StartNew();
        Assert.Null(await Render(renderer, "Echo", new { text = "x" }));
        Assert.InRange(watch.ElapsedMilliseconds, 0, 200);
    }

    [Fact]
    public async Task Renders_waiting_for_a_node_that_fails_to_start_are_released()
    {
        var renderer = await StartAsync(options => options.Entry = "broken.mjs");

        await Assert.ThrowsAsync<NodeRenderException>(() => Render(renderer, "Echo"));
    }

    [Fact]
    public async Task Processes_work_side_by_side()
    {
        var renderer = await StartAsync(options => options.Processes = 3);

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Render(renderer, "Slow")));

        Assert.True(results.Select(Pid).Distinct().Count() > 1);
        Assert.Equal(12, results.Distinct().Count());
    }

    [Fact]
    public async Task Renders_beyond_the_queue_limit_are_left_to_the_browser()
    {
        var renderer = await StartAsync(options => options.QueueLimit = 2);
        await Render(renderer, "Count");

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Render(renderer, "Slow")));

        Assert.Contains(results, html => html is null);
        Assert.Contains(results, html => html is not null);
    }

    [Fact]
    public async Task Without_a_cache_everything_is_rendered()
    {
        var renderer = await StartAsync();
        Assert.NotEqual(await Render(renderer, "Count"), await Render(renderer, "Count"));
    }

    [Fact]
    public async Task The_cache_keeps_components_and_props_apart()
    {
        var renderer = await StartAsync(options => options.CacheMegabytes = 1);

        var first = await Render(renderer, "Count", new { a = 1 });

        Assert.Equal(first, await Render(renderer, "Count", new { a = 1 }));
        Assert.NotEqual(first, await Render(renderer, "Count", new { a = 2 }));
        Assert.NotEqual(first, await Render(renderer, "Slow", new { a = 1 }));
    }

    [Fact]
    public async Task Cached_html_expires()
    {
        var renderer = await StartAsync(options => (options.CacheMegabytes, options.CacheDuration) = (1, TimeSpan.FromMilliseconds(50)));

        var first = await Render(renderer, "Count");
        await Task.Delay(100);

        Assert.NotEqual(first, await Render(renderer, "Count"));
    }

    [Fact]
    public async Task Simultaneous_requests_share_a_render_even_if_the_first_is_aborted()
    {
        var renderer = await StartAsync(options => options.CacheMegabytes = 1);
        using var aborted = new CancellationTokenSource();

        var first = renderer.RenderAsync(View("Slow"), aborted.Token);
        var others = Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Render(renderer, "Slow")));
        await aborted.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.EndsWith(":1", Assert.Single((await others).Distinct()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failures_are_not_cached()
    {
        var renderer = await StartAsync(options => options.CacheMegabytes = 1);

        await Assert.ThrowsAsync<NodeRenderException>(() => Render(renderer, "Broken"));
        var second = await Assert.ThrowsAsync<NodeRenderException>(() => Render(renderer, "Broken"));

        Assert.Contains("Component is broken", second.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Node_stops_with_the_site()
    {
        var renderer = await StartAsync();
        var pid = Pid(await Render(renderer, "Count"));

        await _hosts[0].StopAsync();

        await WaitUntil(() => HasExited(pid));
        Assert.Null(await Render(renderer, "Count"));
    }

    private static int Pid(string? html) => int.Parse(html!.Split(':')[0], null);

    private static bool HasExited(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "Waited too long.");
            await Task.Delay(20);
        }
    }

    private sealed class Recorder : ILogger<NodePool>
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = [];

        public bool Contains(string text) => _messages.Any(message => message.Contains(text, StringComparison.Ordinal));

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _messages.Enqueue(formatter(state, exception));
    }
}
