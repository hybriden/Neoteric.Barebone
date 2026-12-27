using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Neoteric.Barebone.Node;

/// <summary>Keeps a number of Node processes running, and hands them renders.</summary>
/// <remarks>
/// Each process has a thread of its own. A render that hangs or crashes takes one process with it, which is replaced
/// while the others carry on.
/// </remarks>
internal sealed class NodePool(NodeOptions options, IHostEnvironment environment, ILogger<NodePool> logger)
    : IHostedService, IDisposable
{
    private static readonly TimeSpan MaxStartDelay = TimeSpan.FromSeconds(30);

    private readonly BlockingCollection<RenderJob> _jobs = new(options.QueueLimit);
    private readonly CancellationTokenSource _stopping = new();
    private readonly List<Thread> _threads = [];

    // Processes that are running, or that have yet to fail to. With none, waiting for one would only delay the page.
    private int _available;

    private bool IsAvailable => Volatile.Read(ref _available) > 0 && !_stopping.IsCancellationRequested;

    /// <summary>Renders a component, or returns <c>null</c> if that is better left to the browser.</summary>
    public async Task<string?> RenderAsync(ComponentView view)
    {
        if (!IsAvailable)
            return null;

        var job = new RenderJob(view);
        if (!_jobs.TryAdd(job))
        {
            Log.QueueFull(logger, view.Component, options.QueueLimit);
            return null;
        }

        // The last process may have failed just before the job was added, with nobody left to take it.
        if (!IsAvailable)
            FailWaiting();

        return await job.Html.ConfigureAwait(false);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _available = options.Processes;

        for (var i = 0; i < options.Processes; i++)
        {
            var thread = new Thread(Run) { IsBackground = true, Name = $"Barebone Node {i + 1}" };
            _threads.Add(thread);
            thread.Start();
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);

        // A thread in the middle of a render finishes it first, which takes no longer than the render timeout.
        await Task.Run(() => _threads.ForEach(thread => thread.Join()), CancellationToken.None)
            .WaitAsync(cancellationToken).ConfigureAwait(false);
        FailWaiting();
    }

    public void Dispose() => _stopping.Cancel();

    private void Run()
    {
        var failures = 0;

        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                using var process = NodeProcess.Start(options, environment.ContentRootPath, environment.IsDevelopment(), logger);

                if (failures > 0)
                    Interlocked.Increment(ref _available);
                failures = 0;

                Serve(process);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                if (failures++ == 0 && Interlocked.Decrement(ref _available) <= 0)
                    FailWaiting();

                var delay = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, failures - 1), MaxStartDelay.TotalSeconds));
                Log.StartFailed(logger, exception, options.Entry, delay);
                _stopping.Token.WaitHandle.WaitOne(delay);
            }
        }
    }

    /// <summary>Renders until the process is lost.</summary>
    private void Serve(NodeProcess process)
    {
        foreach (var job in _jobs.GetConsumingEnumerable(_stopping.Token))
        {
            try
            {
                job.Complete(process.Render(job.View, options.RenderTimeout));
            }
            catch (NodeRenderException exception)
            {
                job.Fail(exception);
            }
            catch (TimeoutException exception)
            {
                job.Fail(exception);
                return;
            }
            catch (Exception exception)
            {
                Log.ProcessLost(logger, exception, job.View.Component);

                // Perhaps it was not this component's fault. If it was, it does not get to take down a third process.
                if (job.IsRetry || !Retry(job))
                    job.Fail(exception);
                return;
            }
        }
    }

    private bool Retry(RenderJob job)
    {
        job.IsRetry = true;
        return _jobs.TryAdd(job);
    }

    private void FailWaiting()
    {
        while (_jobs.TryTake(out var job))
            job.Fail(new NodeRenderException("Node is not running."));
    }
}
