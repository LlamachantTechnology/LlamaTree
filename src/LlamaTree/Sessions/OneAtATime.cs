namespace LlamaTree.Sessions;

/// <summary>
/// Runs one piece of work at a time, refusing (not queueing) another while it runs: what a folder move needs (see
/// AppHost.MoveSessionFolderAsync). Checked and taken before anything is awaited, and given back however the work ends,
/// so on one thread two can never both get in. Not thread-safe: call it from one thread, as the app's own is.
/// </summary>
internal sealed class OneAtATime(string busy)
{
    private bool running;

    /// <summary>Whether work is under way.</summary>
    public bool Running => running;

    /// <summary>Runs <paramref name="work"/>, or throws <see cref="InvalidOperationException"/> with the busy message when other work is under way.</summary>
    public async Task RunAsync(Func<Task> work)
    {
        if (running) throw new InvalidOperationException(busy);
        running = true;
        try { await work(); }
        finally { running = false; }
    }
}
