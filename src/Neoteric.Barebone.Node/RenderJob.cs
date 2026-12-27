namespace Neoteric.Barebone.Node;

/// <summary>A component waiting to be rendered.</summary>
internal sealed class RenderJob(ComponentView view)
{
    // Continuations must not run on the thread that reads from Node, which has the next answer to get on with.
    private readonly TaskCompletionSource<string> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ComponentView View { get; } = view;

    public Task<string> Html => _completion.Task;

    public void Complete(string html) => _completion.TrySetResult(html);

    public void Fail(Exception exception) => _completion.TrySetException(exception);
}
