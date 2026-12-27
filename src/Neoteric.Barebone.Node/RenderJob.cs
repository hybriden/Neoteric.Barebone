namespace Neoteric.Barebone.Node;

/// <summary>A component waiting to be rendered.</summary>
internal sealed class RenderJob(ComponentView view)
{
    // Continuations must not run on the worker's thread, which has the next job to get on with.
    private readonly TaskCompletionSource<string> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ComponentView View { get; } = view;

    public Task<string> Html => _completion.Task;

    /// <summary>Whether the job has already been lost to a process that died.</summary>
    public bool IsRetry { get; set; }

    public void Complete(string html) => _completion.TrySetResult(html);

    public void Fail(Exception exception) => _completion.TrySetException(exception);
}
