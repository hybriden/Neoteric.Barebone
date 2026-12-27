using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Neoteric.Barebone.Node;

/// <summary>Keeps one Node process running, and the next renders ready for it.</summary>
/// <remarks>
/// A quick render takes less time than the trip to Node and back. So a busy process is given several at once: it goes
/// straight on to the next one, and they share the trip. One thread reads what Node answers and another writes what is
/// queued, so that neither end ever waits for the other to empty a pipe.
/// </remarks>
internal sealed class NodeWorker(NodePool pool, NodeOptions options, IHostEnvironment environment, ILogger logger) : IDisposable
{
    /// <summary>How many renders a process may have been given at once, as long as they are quick.</summary>
    private const int MaxDepth = 6;

    private static readonly TimeSpan MaxStartDelay = TimeSpan.FromSeconds(30);

    // Held from when a render is added to _sent until it is written, so that the two are always in the same order.
    // Always taken before _state.
    private readonly Lock _writing = new();

    // Guards the fields below, and is pulsed when there may be room for more.
    private readonly object _state = new();
    private readonly Queue<RenderJob> _sent = new(MaxDepth);
    private NodeProcess? _process;
    private bool _isOpen;
    private Timer? _deadline;
    private long _since;
    private int _depth = 1;
    private bool _timedOut;

    /// <summary>Gives a render to the process right away, if it has nothing else to do.</summary>
    /// <remarks>An idle process empties the pipe at once, so this does not keep the caller.</remarks>
    public bool TryRender(RenderJob job)
    {
        if (!_writing.TryEnter())
            return false;

        try
        {
            NodeProcess process;
            lock (_state)
            {
                if (!_isOpen || _sent.Count > 0)
                    return false;

                process = _process!;
                Track(job);
            }

            Write(process, [job]);
            return true;
        }
        finally
        {
            _writing.Exit();
        }
    }

    /// <summary>Keeps a process running and reads what it renders, until the site stops.</summary>
    public void Read(CancellationToken stopping)
    {
        _deadline = new Timer(_ => OnDeadline());
        var suspects = new Queue<RenderJob>();
        var failures = 0;

        while (!stopping.IsCancellationRequested)
        {
            try
            {
                using var process = NodeProcess.Start(options, environment.ContentRootPath, environment.IsDevelopment(), logger);

                if (failures > 0)
                    pool.OnRecovered();
                failures = 0;

                Serve(process, suspects, stopping);
            }
            catch (Exception exception)
            {
                if (failures++ == 0)
                    pool.OnFailed();

                while (suspects.TryDequeue(out var job))
                    job.Fail(new NodeRenderException("Node is not running."));

                var delay = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, failures - 1), MaxStartDelay.TotalSeconds));
                Log.StartFailed(logger, exception, options.Entry, delay);
                stopping.WaitHandle.WaitOne(delay);
            }
        }

        while (suspects.TryDequeue(out var job))
            job.Fail(new NodeRenderException("The site is stopping."));
    }

    /// <summary>Hands queued renders to the process, until the site stops.</summary>
    public void Write(CancellationToken stopping)
    {
        using var wake = stopping.Register(() =>
        {
            lock (_state)
                Monitor.PulseAll(_state);
        });

        var jobs = new RenderJob[MaxDepth];
        try
        {
            while (true)
            {
                WaitForRoom(stopping);
                var first = pool.Take(stopping);

                lock (_writing)
                {
                    NodeProcess? process = null;
                    var count = 0;

                    lock (_state)
                    {
                        // While this waited for a job, a request may have found the process idle and taken its turn.
                        if (_isOpen && _sent.Count < _depth)
                        {
                            process = _process;
                            Track(jobs[count++] = first);
                            while (_sent.Count < _depth && pool.TryTake(out var next))
                                Track(jobs[count++] = next);
                        }
                    }

                    if (process is null)
                        pool.Return(first);
                    else
                        Write(process, jobs.AsSpan(0, count));

                    Array.Clear(jobs, 0, count);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void Dispose() => _deadline?.Dispose();

    /// <remarks>
    /// Topped up when half is left: early enough for the process not to run dry, and late enough for several renders to
    /// share the trip.
    /// </remarks>
    private void WaitForRoom(CancellationToken stopping)
    {
        lock (_state)
        {
            while (!_isOpen || _sent.Count > _depth / 2)
            {
                stopping.ThrowIfCancellationRequested();
                Monitor.Wait(_state);
            }
        }
    }

    /// <summary>Renders until the process is lost, or the site stops and what was sent is done.</summary>
    /// <param name="process">The process.</param>
    /// <param name="suspects">
    /// Renders that were lost together with an earlier process. One of them may be to blame, so each is tried by itself,
    /// before the process is given anything else.
    /// </param>
    /// <param name="stopping">Cancelled when the site stops.</param>
    private void Serve(NodeProcess process, Queue<RenderJob> suspects, CancellationToken stopping)
    {
        lock (_state)
        {
            _timedOut = false;
            _depth = 1;
            _process = process;
        }

        using var stop = stopping.Register(StopWhenDone);
        var isTrial = true;
        var hasRendered = false;
        try
        {
            while (suspects.TryDequeue(out var suspect))
            {
                lock (_state)
                    Track(suspect);
                Write(process, [suspect]);
                ReadNext(process);
            }

            isTrial = false;
            lock (_state)
            {
                _isOpen = true;
                Monitor.PulseAll(_state);
            }

            while (true)
            {
                ReadNext(process);
                hasRendered = true;
                GiveNext(process);

                if (stopping.IsCancellationRequested)
                    StopWhenDone();
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ObjectDisposedException)
        {
            process.Kill();
            var lost = Close(out var timedOut);

            if (stopping.IsCancellationRequested)
            {
                foreach (var job in lost)
                    job.Fail(new NodeRenderException("The site is stopping."));
            }
            else if (lost.Length == 0)
            {
                // Nobody asked it to do anything. If it cannot even stay alive, there is no hurry to start another.
                if (!hasRendered && !isTrial)
                    throw;
                Log.ProcessLost(logger, exception, "none");
            }
            else if (lost.Length == 1 && timedOut)
            {
                lost[0].Fail(new TimeoutException($"Node did not answer within {options.RenderTimeout.TotalMilliseconds:0} ms."));
            }
            else
            {
                Log.ProcessLost(logger, exception, string.Join(", ", lost.Select(job => job.View.Component).Distinct()));

                // Whoever is to blame, the others are not. Even one that was alone may not be, the first time.
                foreach (var job in lost)
                {
                    if (isTrial)
                        job.Fail(exception);
                    else
                        suspects.Enqueue(job);
                }
            }
        }
    }

    /// <summary>Gives the process another render if it is out of work, which is quicker than waking the other thread.</summary>
    /// <remarks>
    /// Never more than one: this thread is not reading while it writes, and Node answers nothing before it has read all of
    /// the first. With quick renders it is better to wait for the other thread, which can give it several.
    /// </remarks>
    private void GiveNext(NodeProcess process)
    {
        if (!_writing.TryEnter())
            return;

        try
        {
            RenderJob? job;
            lock (_state)
            {
                if (!_isOpen || _sent.Count > 0 || _depth == MaxDepth || !pool.TryTake(out job))
                    return;
                Track(job);
            }

            Write(process, [job]);
        }
        finally
        {
            _writing.Exit();
        }
    }

    /// <summary>Reads the answer to the first of the renders that were sent.</summary>
    private void ReadNext(NodeProcess process)
    {
        string? html = null;
        NodeRenderException? failure = null;
        try
        {
            html = process.Read();
        }
        catch (NodeRenderException exception)
        {
            failure = exception;
        }

        RenderJob? job;
        lock (_state)
        {
            if (!_sent.TryDequeue(out job))
                throw new InvalidDataException("Node has answered something it was not asked.");

            _depth = DepthFor(Stopwatch.GetElapsedTime(_since));
            _since = Stopwatch.GetTimestamp();
            _deadline!.Change(_sent.Count > 0 ? options.RenderTimeout : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

            if (_sent.Count <= _depth / 2)
                Monitor.Pulse(_state);
        }

        if (failure is null)
            job.Complete(html!);
        else
            job.Fail(failure);
    }

    /// <remarks>
    /// The longer a render takes, the less the trip matters, and the more likely another process is to be free before this
    /// one gets to what it was given.
    /// </remarks>
    private static int DepthFor(TimeSpan render) => render.TotalMilliseconds switch
    {
        < 1 => MaxDepth,
        < 20 => 2,
        _ => 1
    };

    /// <summary>Stops giving the process anything.</summary>
    /// <returns>The renders it had yet to answer.</returns>
    private RenderJob[] Close(out bool timedOut)
    {
        lock (_state)
        {
            _isOpen = false;
            _process = null;
            _deadline!.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            timedOut = _timedOut;

            var lost = _sent.ToArray();
            _sent.Clear();
            return lost;
        }
    }

    private void Track(RenderJob job)
    {
        _sent.Enqueue(job);
        if (_sent.Count > 1)
            return;

        _since = Stopwatch.GetTimestamp();
        _deadline!.Change(options.RenderTimeout, Timeout.InfiniteTimeSpan);
    }

    private static void Write(NodeProcess process, ReadOnlySpan<RenderJob> jobs)
    {
        try
        {
            process.Write(jobs);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // The process is gone. The reader has noticed as well, and takes care of everything that was sent.
        }
    }

    private void OnDeadline()
    {
        NodeProcess? process;
        lock (_state)
        {
            // An answer may have arrived just as the timer went off.
            if (_sent.Count == 0 || Stopwatch.GetElapsedTime(_since) < options.RenderTimeout * 0.9)
                return;

            _timedOut = true;
            _isOpen = false;
            process = _process;
        }

        // Takes a while, and nobody should have to wait for it.
        process?.Kill();
    }

    private void StopWhenDone()
    {
        lock (_state)
        {
            if (_sent.Count == 0)
                _process?.Kill();
        }
    }
}
