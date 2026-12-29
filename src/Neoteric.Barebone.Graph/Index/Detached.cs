namespace Neoteric.Barebone.Graph.Index;

/// <summary>
/// Reads content apart from the request that happens to need it. The CMS keeps the database connection and the current site in the execution
/// context, which follows along to new threads. What is read here is for everyone, and two threads must not share a connection.
/// </summary>
internal static class Detached
{
    public static Task<T> Run<T>(Func<T> read)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Unlike Task.Run, this never runs on the thread that waits for it, where the context still is.
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            try
            {
                done.SetResult(read());
            }
            catch (Exception problem)
            {
                done.SetException(problem);
            }
        }, null);
        return done.Task;
    }

    /// <summary>Goes through the items on half the processors, so that the other half can answer visitors meanwhile.</summary>
    public static void ForEach<T>(IReadOnlyList<T> items, Action<int, T> read, CancellationToken cancelled = default)
    {
        var next = -1;
        var workers = Enumerable.Range(0, Math.Min(items.Count, Math.Max(1, Environment.ProcessorCount / 2))).Select(_ => Run(() =>
        {
            for (var i = Interlocked.Increment(ref next); i < items.Count; i = Interlocked.Increment(ref next))
            {
                cancelled.ThrowIfCancellationRequested();
                try
                {
                    read(i, items[i]);
                }
                catch
                {
                    // The others need not go on.
                    Interlocked.Exchange(ref next, items.Count);
                    throw;
                }
            }
            return true;
        }));
        Task.WhenAll([.. workers]).GetAwaiter().GetResult();
    }
}
