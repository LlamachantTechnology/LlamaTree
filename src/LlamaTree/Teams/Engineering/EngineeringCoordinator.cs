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
    /// <summary>Why a command is refused by a run that is held (see <see cref="Hold"/>).</summary>
    public const string Quarantined = "quarantined";

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly Lock gate = new();
    private EngineeringRun current = run;
    private Task? reader;
    private volatile string? held;

    /// <summary>Why the run takes no command now, in words for whoever sends one; null when it takes them.</summary>
    public string? Held => held;

    /// <summary>
    /// Holds the run as it is: from now every command but <see cref="Restarted"/> is refused (<see cref="Quarantined"/>)
    /// with <paramref name="why"/>, whoever sends it, so nothing is given out, taken or decided on a run that
    /// couldn't be brought up to date. Null lets it take commands again.
    /// </summary>
    public void Hold(string? why) => held = why;

    /// <summary>
    /// How a worker's call to hand in is taken, where something carries out the run's work: it reads the worker's
    /// folder inside the call, before the hand-in is noted (<see cref="EngineeringDispatch.HandInAsync"/>). Null where
    /// nothing does (tests of the rules alone): the hand-in is then sent as any command.
    /// </summary>
    public Func<SubmitResult, Task<EngineeringResult>>? HandIn { get; set; }

    /// <summary>
    /// Has what the run's sessions have used read again, where something carries out the run's work
    /// (<see cref="EngineeringDispatch.SampleAsync"/>): asked by the clock for a run with a token budget, whose writer
    /// may be at work and saying nothing. It reads outside the run's turn, and what is new comes back as a command.
    /// Null where nothing does: the budget is then held against what was last recorded.
    /// </summary>
    public Func<Task>? Sample { get; set; }

    /// <summary>
    /// Told that a process of one of the run's sessions was started, and with what, where something carries out the
    /// run's work (<see cref="EngineeringDispatch.StartedAsync"/>): a reviewer's session started without its guard
    /// loses it then, and not only if it is still without it when it hands in. Null where nothing does.
    /// </summary>
    public Func<string, SessionStart, Task>? Started { get; set; }

    /// <summary>The run as last committed. It's replaced, never changed: whoever holds it may read it freely.</summary>
    public EngineeringRun Run => Volatile.Read(ref current);

    /// <summary>Raised after a command changed the run, with the run as it now is; not while anything is locked.</summary>
    public event Action<EngineeringRun>? Committed;

    /// <summary>Queues <paramref name="command"/> behind those already sent, and gives its answer once it has been applied (and saved) or refused.</summary>
    public Task<EngineeringResult> SendAsync(EngineeringCommand command)
    {
        if (held is { } why && command is not Restarted) return Task.FromResult(EngineeringResult.Refused(Quarantined, why));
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
                // A refusal that changed the run all the same (an answer to a request between tasks that came too late
                // leaves it marked stale) is kept as any change is.
                if ((result.Ok || result.Changed) && !result.Replayed)
                {
                    // Saved before anyone is told it happened: a result that isn't kept was never accepted.
                    if (save != null) await save(next);
                    Volatile.Write(ref current, next);
                }
            }
            catch (Exception ex)
            {
                // Either way the copy is dropped, so the run is as it was.
                result = applied   // not kept, so not changed either: the refusal says so
                    ? EngineeringResult.Refused("not_saved", "LlamaTree couldn't keep that change, so it wasn't made: " + ex.Message)
                    : EngineeringResult.Refused("failed", "LlamaTree couldn't apply that, and nothing was changed: " + ex.Message);
            }
            finally
            {
                turn?.Release();
            }
            if ((result.Ok || result.Changed) && !result.Replayed)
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
