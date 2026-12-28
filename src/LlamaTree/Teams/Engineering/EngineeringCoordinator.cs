using System.Threading.Channels;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// Keeps one run and takes its commands one at a time, whoever sends them and however many at once: each is tried on a
/// copy of the run (<see cref="EngineeringScheduler"/>), and the copy becomes the run only when the command was accepted
/// and the copy saved. So two workers that claim one task at the same moment are answered in turn, and one of them has
/// it. A command that's refused, or whose save fails, leaves the run exactly as it was. Thread safe.
/// </summary>
/// <remarks>
/// This is the run's state and nothing else yet: carrying out its <see cref="EngineeringRun.Operations"/> (starting
/// sessions, combining commits) and keeping it on disk are the host's and the store's, which hook in through
/// <paramref name="save"/> and <see cref="Committed"/>.
/// </remarks>
/// <param name="save">Keeps a run that's about to become the current one; when it throws, the command is refused and nothing changes. Null keeps nothing (tests).</param>
/// <param name="turn">
/// Shared by the runs that share a limit: a command is applied while it's held, so what one run reads of the others
/// (how many sessions they have) can't change under it. Null: this run's commands wait for nobody else's.
/// </param>
internal sealed class EngineeringCoordinator(EngineeringRun run, EngineeringScheduler scheduler, TimeProvider? time = null, Func<EngineeringRun, Task>? save = null, SemaphoreSlim? turn = null) : IAsyncDisposable
{
    private readonly Channel<(EngineeringCommand Command, TaskCompletionSource<EngineeringResult> Answer)> queue =
        Channel.CreateUnbounded<(EngineeringCommand, TaskCompletionSource<EngineeringResult>)>(new UnboundedChannelOptions { SingleReader = true });
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly Lock gate = new();
    private EngineeringRun current = run;
    private Task? reader;

    /// <summary>The run as last committed. It's replaced, never changed: whoever holds it may read it freely.</summary>
    public EngineeringRun Run => Volatile.Read(ref current);

    /// <summary>Raised after a command changed the run, with the run as it now is; not while anything is locked.</summary>
    public event Action<EngineeringRun>? Committed;

    /// <summary>Queues <paramref name="command"/> behind those already sent, and gives its answer once it has been applied (and saved) or refused.</summary>
    public Task<EngineeringResult> SendAsync(EngineeringCommand command)
    {
        var answer = new TaskCompletionSource<EngineeringResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) reader ??= Task.Run(ReadAsync);
        if (!queue.Writer.TryWrite((command, answer))) answer.SetResult(EngineeringResult.Refused("closed", "This run isn't taking commands any more."));
        return answer.Task;
    }

    private async Task ReadAsync()
    {
        await foreach (var (command, answer) in queue.Reader.ReadAllAsync())
        {
            EngineeringResult result;
            var applied = false;
            if (turn != null) await turn.WaitAsync();
            try
            {
                var next = Run.Copy();
                result = scheduler.Apply(next, command, time.GetUtcNow().UtcDateTime);
                applied = true;
                if (result.Ok && !result.Replayed)
                {
                    // Saved before anyone is told it happened: a result that isn't kept was never accepted.
                    if (save != null) await save(next);
                    Volatile.Write(ref current, next);
                }
            }
            catch (Exception ex)
            {
                // Either way the copy is dropped, so the run is as it was.
                result = applied
                    ? EngineeringResult.Refused("not_saved", "LlamaTree couldn't keep that change, so it wasn't made: " + ex.Message)
                    : EngineeringResult.Refused("failed", "LlamaTree couldn't apply that, and nothing was changed: " + ex.Message);
            }
            finally
            {
                turn?.Release();
            }
            if (result.Ok && !result.Replayed)
                try { Committed?.Invoke(Run); }
                catch (Exception) { /* a listener's trouble isn't the command's */ }
            answer.SetResult(result);
        }
    }

    public async ValueTask DisposeAsync()
    {
        queue.Writer.TryComplete();
        Task? reading;
        lock (gate) reading = reader;
        if (reading != null) await reading;
    }
}
