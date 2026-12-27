using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Neoteric.Barebone.Node;

/// <summary>Keeps a number of Node processes running, and shares the renders between them.</summary>
/// <remarks>
/// A render goes straight to a process that has nothing to do, and otherwise waits in line. One that hangs or crashes takes
/// its process with it, which is replaced while the others carry on.
/// </remarks>
internal sealed class NodePool : IHostedService, IDisposable
{
    private readonly NodeOptions _options;
    private readonly ILogger _logger;
    private readonly NodeWorker[] _workers;
    private readonly BlockingCollection<RenderJob> _jobs = [];
    private readonly CancellationTokenSource _stopping = new();
    private readonly List<Thread> _threads = [];

    // Processes that are running, or that have yet to fail to. With none, waiting for one would only delay the page.
    private int _available;
    private uint _turn;

    public NodePool(NodeOptions options, IHostEnvironment environment, ILogger<NodePool> logger)
    {
        _options = options;
        _logger = logger;
        _workers = new NodeWorker[options.Processes];
        for (var i = 0; i < _workers.Length; i++)
            _workers[i] = new NodeWorker(this, options, environment, logger);
    }

    private bool IsAvailable => Volatile.Read(ref _available) > 0 && !_stopping.IsCancellationRequested;

    /// <summary>Renders a component, or returns <c>null</c> if that is better left to the browser.</summary>
    public async Task<string?> RenderAsync(ComponentView view)
    {
        if (!IsAvailable)
            return null;

        var job = new RenderJob(view);
        if (!TryRenderNow(job))
        {
            if (_jobs.Count >= _options.QueueLimit)
            {
                Log.QueueFull(_logger, view.Component, _options.QueueLimit);
                return null;
            }

            Return(job);
        }

        return await job.Html.ConfigureAwait(false);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _available = _workers.Length;

        for (var i = 0; i < _workers.Length; i++)
        {
            var worker = _workers[i];
            Start($"Barebone Node {i + 1}", () => worker.Read(_stopping.Token));
            Start($"Barebone Node {i + 1} queue", () => worker.Write(_stopping.Token));
        }

        return Task.CompletedTask;

        void Start(string name, ThreadStart run)
        {
            var thread = new Thread(run) { IsBackground = true, Name = name };
            _threads.Add(thread);
            thread.Start();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);

        // What Node is working on is finished first, which takes no longer than the render timeout.
        await Task.Run(() => _threads.ForEach(thread => thread.Join()), CancellationToken.None)
            .WaitAsync(cancellationToken).ConfigureAwait(false);
        FailWaiting();
    }

    public void Dispose()
    {
        _stopping.Cancel();
        foreach (var worker in _workers)
            worker.Dispose();
    }

    /// <summary>Waits for a job.</summary>
    /// <exception cref="OperationCanceledException">The site is stopping.</exception>
    public RenderJob Take(CancellationToken stopping) => _jobs.Take(stopping);

    /// <summary>Takes a job, if one is waiting.</summary>
    public bool TryTake([NotNullWhen(true)] out RenderJob? job) => _jobs.TryTake(out job);

    /// <summary>Puts a job in line, for any process to take.</summary>
    public void Return(RenderJob job)
    {
        _jobs.Add(job);

        // The last process may have failed just before the job was added, with nobody left to take it.
        if (!IsAvailable)
            FailWaiting();
    }

    /// <summary>A process could not be started, or did not stay alive.</summary>
    public void OnFailed()
    {
        if (Interlocked.Decrement(ref _available) <= 0)
            FailWaiting();
    }

    /// <summary>A process that had failed has been started after all.</summary>
    public void OnRecovered() => Interlocked.Increment(ref _available);

    private bool TryRenderNow(RenderJob job)
    {
        // Those who came first go first.
        if (_jobs.Count > 0)
            return false;

        // In turn, so that every process has warmed up when it is needed.
        var turn = Interlocked.Increment(ref _turn);
        for (var i = 0u; i < _workers.Length; i++)
        {
            if (_workers[(turn + i) % _workers.Length].TryRender(job))
                return true;
        }

        return false;
    }

    private void FailWaiting()
    {
        while (_jobs.TryTake(out var job))
            job.Fail(new NodeRenderException("Node is not running."));
    }
}
