using System.Globalization;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

/// <summary>
/// Watches one linked, open pull request for as long as the desktop host is open and asks: nothing here runs by
/// itself. The host calls <see cref="RefreshAsync"/> when <see cref="PrWatchStatus.NextRefreshAt"/> has come, or when
/// the person asks; there is no loop, no timer, no listener and no server.
/// <para>
/// One reading at a time, and only by the window that holds the journal's watcher lease. Before a reading and after
/// it the link is checked against GitHub; a reading under which the pull request moved is thrown away whole and begun
/// again, a few times. Each reading has a number, and what is shown is replaced only by a reading with a later one.
/// When GitHub can't be reached the wait grows; when it says to stop asking, nothing is asked until it said. Access
/// lost pauses the watch; the pull request being over stops it. What was last observed stays shown, said to be stale,
/// with when it was observed.
/// </para>
/// </summary>
internal sealed class PullRequestWatch(PrLink link, IPullRequestIdentity identity, GitHubReads reads, PullRequestWatchOptions? options = null, PullRequestWatchOwner? owner = null, TimeProvider? time = null, Func<double>? random = null)
{
    public PrLink Link { get; } = link;
    public PullRequestWatchOptions Options { get; } = options ?? new();
    public IPullRequestIdentity Identity { get; } = identity;
    public GitHubReads Reads { get; } = reads;
    public PullRequestWatchOwner? Owner { get; } = owner;
    public TimeProvider Time { get; } = time ?? TimeProvider.System;
    public Func<double> Random { get; } = random ?? System.Random.Shared.NextDouble;

    /// <summary>How many requests a check of the link is counted as against <see cref="PullRequestWatchOptions.MaxRequests"/>: the repository and the pull request.</summary>
    public const int RequestsPerCheck = 2;
    private const string ShutdownCode = PrWatchReason.Shutdown;

    private readonly object gate = new();
    private PrWatchStatus status = PrWatchStatus.NotStarted;
    private TaskCompletionSource<PrWatchStatus>? underWay;
    private CancellationTokenSource? reading;
    private int life;                       // changes whenever a reading under way is no longer wanted
    private long issued, spent;
    private int refusals;                   // refusals in a row that didn't say why
    private DateTimeOffset notBefore;       // GitHub said to stop asking until then: nobody asks before, whoever asks

    /// <summary>Where the watch stands.</summary>
    public PrWatchStatus Status
    {
        get { lock (gate) return status; }
    }

    /// <summary>How many requests the watch has made, as it counts them.</summary>

    /// <summary>Told every time <see cref="Status"/> changes, also in the middle of a reading.</summary>
    public event Action<PrWatchStatus>? Changed;

    private DateTimeOffset Now => Time.GetUtcNow();

    private PrWatchStatus Set(Func<PrWatchStatus, PrWatchStatus> change)
    {
        PrWatchStatus now;
        lock (gate)
        {
            now = change(status);
            if (ReferenceEquals(now, status) || now == status) return status;
            status = now;
        }
        Changed?.Invoke(now);
        return now;
    }

    private static string Shown(PrWatchStatus s, bool current = false) => s.Snapshot == null ? PrFreshness.None : current ? PrFreshness.Current : PrFreshness.Stale;

    // ---------------------------------------------------------------- words of LlamaTree's own

    private static string Sentence(string reason) => reason switch
    {
        PrWatchReason.ByPerson => "Paused by the person.",
        PrWatchReason.AccessLost => "GitHub no longer lets the pull request be read.",
        PrWatchReason.CredentialRejected => "GitHub turned down what LlamaTree signs in with. Sign in to GitHub again.",
        PrWatchReason.IdentityChanged => "The link no longer names this pull request, by GitHub's ids. Link the pull request again.",
        PrWatchReason.LocalChanged => "The checkout no longer says which repository it is of.",
        PrWatchReason.NotOwner => "Another window of LlamaTree is watching this project's pull requests.",
        PrWatchReason.Journal => "The journal can't be read or written, so nothing is watched under it.",
        PrWatchReason.Held => "Held back when the journal was recovered. Only the person sets it going again.",
        PrWatchReason.Closed => "The pull request was closed.",
        PrWatchReason.Merged => "The pull request was merged.",
        PrWatchReason.Deleted => "GitHub has no such pull request any more.",
        PrWatchReason.Unlinked => "The pull request was unlinked.",
        PrWatchReason.Revoked => "Leave to read the pull request was taken back.",
        PrWatchReason.BudgetExhausted => "This watch has asked GitHub as often as one watch may.",
        PrWatchReason.Shutdown => "LlamaTree was closed.",
        PrWatchReason.Off => "Watching is turned off for this pull request.",
        PrWatchReason.Offline => "GitHub could not be reached. What is shown is what was last read.",
        PrWatchReason.RateLimited => "GitHub was asked too often. Nothing is asked again until it said.",
        PrWatchReason.Moving => "The pull request kept changing while it was read. What is shown is what was last read whole.",
        PrWatchReason.Late => "A later reading was kept before this one ended.",
        PrWatchReason.Refused => "GitHub refused and didn't say why: the pull request may no longer be readable, or GitHub was asked too fast. It is asked again later.",
        _ => "GitHub's answer could not be relied on. What is shown is what was last read.",
    };

    /// <summary>What the journal keeps as why: the code, the sentence, and when.</summary>
    private string Kept(string reason) => $"{reason}: {Sentence(reason)} ({Now.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}Z)";

    private static (string? Code, DateTimeOffset? At) Parse(string? why)
    {
        if (why == null) return (null, null);
        var colon = why.IndexOf(':');
        var code = colon > 0 ? why[..colon] : null;
        DateTimeOffset? at = why.Length >= 22 && why[^1] == ')' && why[^2] == 'Z'
            && DateTime.TryParseExact(why[^21..^2], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? new DateTimeOffset(t, TimeSpan.Zero) : null;
        return (code, at);
    }

    // ---------------------------------------------------------------- the journal

    /// <summary>Keeps in the journal whether the link is read. Null when kept, or when there is no journal to keep it in; else the journal's code.</summary>
    private string? Keep(string state, string? reason, bool byPerson = false)
    {
        if (Owner == null) return null;
        if (Owner.Lease is not { } lease) return JournalCode.LeaseLost;
        var answer = Owner.Journal.Watch(Link, state, Options.Policy, state == WatchState.Watching ? null : Kept(reason!), new JournalWrite(Actor: byPerson ? ReferenceActor.Person : ReferenceActor.Host, Under: lease));
        return answer.Ok ? null : answer.Code ?? JournalCode.Unknown;
    }

    private void GiveUp()
    {
        lock (gate)
        {
            life++;
            try { reading?.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    private PrWatchStatus Halt(string state, string reason, DateTimeOffset? at = null) =>
        Set(s => s with { State = state, Reason = reason, Why = Sentence(reason), Freshness = Shown(s), Refreshing = false, NextRefreshAt = null, StoppedAt = at ?? Now });

    /// <summary>Takes the lease and takes up what the journal keeps of the link. Null when the watch may read; else where it stands.</summary>
    private PrWatchStatus? Own(bool begin, bool relink = false, bool resume = false, bool byPerson = false)
    {
        if (Owner == null) return null;
        if (Owner.Journal.Read() is not { Problem: null } view) return Halt(PrWatchState.Paused, PrWatchReason.Journal);
        if (Owner.Take() is { } refused) return Halt(PrWatchState.Paused, refused == JournalCode.LeaseHeld ? PrWatchReason.NotOwner : PrWatchReason.Journal);
        var kept = view.State.Watch(Link.Fingerprint);
        var (code, at) = Parse(kept?.Why);
        switch (kept?.State)
        {
            case WatchState.Held when !byPerson:
                return Halt(PrWatchState.Paused, PrWatchReason.Held, at);
            case WatchState.Stopped when !relink:
                return Halt(PrWatchState.Stopped, code != null && PrWatchReason.Stops.Contains(code) ? code : PrWatchReason.Unlinked, at);
            case WatchState.Paused when code != ShutdownCode && !resume:
                // Paused for a reason that is still to be answered: it stays so over a restart.
                return begin || Status.State != PrWatchState.Paused ? Halt(PrWatchState.Paused, code != null && PrWatchReason.Pauses.Contains(code) ? code : PrWatchReason.ByPerson, at) : null;
            case WatchState.Watching when kept.Policy == Options.Policy:
                return null;
        }
        return Keep(WatchState.Watching, null, byPerson) switch
        {
            null => null,
            JournalCode.PersonOnly => Halt(PrWatchState.Paused, PrWatchReason.Held),
            JournalCode.LeaseLost or JournalCode.LeaseHeld => Halt(PrWatchState.Paused, PrWatchReason.NotOwner),
            _ => Halt(PrWatchState.Paused, PrWatchReason.Journal),
        };
    }

    private PrWatchStatus Going()
    {
        lock (gate) refusals = 0;
        return Going2();
    }

    private PrWatchStatus Going2() => Set(s => s with { State = PrWatchState.Watching, Reason = null, Why = null, Freshness = Shown(s), Refreshing = false, NextRefreshAt = Max(Now, notBefore), Failures = 0, StoppedAt = null });

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    // ---------------------------------------------------------------- what the host and the person do

    /// <summary>
    /// Begins watching: takes up what the journal keeps of this link, or keeps that it is watched. A watch that was
    /// stopped stays stopped unless the person linked the pull request again (<paramref name="relink"/>).
    /// </summary>
    public PrWatchStatus Start(bool relink = false)
    {
        if (Status.State != PrWatchState.NotStarted) return Status;
        if (Options.Policy == PrPolicy.Off) return Halt(PrWatchState.Stopped, PrWatchReason.Off);
        if (Link.Problem != null || Link.State != PrLinkState.Confirmed) return Halt(PrWatchState.Paused, PrWatchReason.IdentityChanged);
        return Own(begin: true, relink) ?? Going();
    }

    /// <summary>
    /// Reads the pull request now if it is time, or if the person asked (<paramref name="manual"/>) and GitHub has
    /// not said to wait. One reading at a time: asked again while one is under way, the answer is that one's.
    /// Cancelling <paramref name="ct"/> gives up the reading for everyone waiting on it; the watch goes on.
    /// </summary>
    public Task<PrWatchStatus> RefreshAsync(bool manual = false, CancellationToken ct = default)
    {
        TaskCompletionSource<PrWatchStatus> mine;
        CancellationTokenSource source;
        int lived;
        lock (gate)
        {
            if (underWay != null) return underWay.Task;
            var now = Now;
            if (status.State != PrWatchState.Watching || now < notBefore || !manual && status.NextRefreshAt is { } due && now < due) return Task.FromResult(status);
            mine = underWay = new(TaskCreationOptions.RunContinuationsAsynchronously);
            source = reading = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lived = life;
        }
        _ = RunAsync(mine, source, lived, ct);
        return mine.Task;
    }

    private async Task RunAsync(TaskCompletionSource<PrWatchStatus> mine, CancellationTokenSource source, int lived, CancellationToken asked)
    {
        try
        {
            var ended = await ReadAsync(lived, source.Token);
            Done();
            mine.TrySetResult(ended);
        }
        catch (OperationCanceledException) when (asked.IsCancellationRequested)
        {
            Done();
            lock (gate) if (life != lived) asked = default;
            if (asked.CanBeCanceled)
            {
                Set(s => s.State == PrWatchState.Watching ? s with { Refreshing = false } : s);
                mine.TrySetCanceled(asked);
            }
            else mine.TrySetResult(Status);
        }
        catch (OperationCanceledException)
        {
            Done();
            mine.TrySetResult(Status);
        }
        catch (Exception ex)
        {
            Done();
            Set(s => s.State == PrWatchState.Watching ? s with { Refreshing = false } : s);
            mine.TrySetException(ex);
        }

        void Done()
        {
            lock (gate)
            {
                if (ReferenceEquals(underWay, mine)) underWay = null;
                if (ReferenceEquals(reading, source)) reading = null;
            }
            source.Dispose();
        }
    }

    private bool Over(int lived)
    {
        lock (gate) return life != lived;
    }

    private async Task<PrWatchStatus> ReadAsync(int lived, CancellationToken ct)
    {
        if (Interlocked.Read(ref spent) >= Options.MaxRequests) return Stop(PrWatchReason.BudgetExhausted);
        if (Own(begin: false) is { } not) return not;
        Set(s => s with { Refreshing = true });

        for (var go = 1; go <= Math.Max(1, Options.MaxMoves); go++)
        {
            var before = await Identity.ValidateAsync(Link, ct);
            Interlocked.Add(ref spent, RequestsPerCheck);
            if (Over(lived)) return Status;
            if (before.Binding is not { } bound || before.Outcome != PrOutcome.Found) return Settle(before);

            long sequence;
            lock (gate) sequence = issued = Math.Max(Math.Max(issued, status.Sequence), Reads.Store.Load(Link.Fingerprint).Sequence) + 1;
            var read = await Reads.ReadAsync(new PrReadRequest(Link, bound.Address, sequence, bound.Head, bound.Base, Options.Project), ct);
            Interlocked.Add(ref spent, read.Requests);
            if (Over(lived)) return Status;

            switch (read.Outcome)
            {
                case PrReadOutcome.Read:
                    var after = await Identity.ValidateAsync(Link, ct);
                    Interlocked.Add(ref spent, RequestsPerCheck);
                    if (Over(lived)) return Status;
                    if (after.Binding is not { } still || after.Outcome != PrOutcome.Found) return Settle(after);
                    if (still.Head != read.Snapshot!.Head || still.Base != read.Snapshot.Base) break;   // it moved after all: none of it is gone by
                    return Take(read, own: true) ? Status : Unshown(PrWatchReason.Late);
                case PrReadOutcome.Moved:
                    break;
                case PrReadOutcome.Ended:
                    return Stop(read.Lifecycle == PrLifecycle.Merged ? PrWatchReason.Merged : PrWatchReason.Closed);
                case PrReadOutcome.Late:
                    return Unshown(PrWatchReason.Late);
                case PrReadOutcome.NotKept:
                    return read.Reason == IGitHubPageStore.NotOwner ? Halt(PrWatchState.Paused, PrWatchReason.NotOwner) : Failed(PrWatchReason.Unread);
                default:
                    return read.Reason switch
                    {
                        GitHubStatus.Forbidden => Refused(),
                        GitHubStatus.Unauthorized => Pause(PrWatchReason.CredentialRejected),
                        GitHubStatus.RateLimited => Limited(read.ResetAt),
                        GitHubStatus.Offline or GitHubStatus.TimedOut or GitHubStatus.ServerError => Failed(PrWatchReason.Offline),
                        _ => Failed(PrWatchReason.Unread),
                    };
            }
            // Until everything read is of the one new state, what is shown is the old one, said to be stale and being read again.
            Set(s => s with { Freshness = Shown(s), Reason = PrWatchReason.Moving, Why = Sentence(PrWatchReason.Moving) });
        }
        return Unshown(PrWatchReason.Moving);
    }

    /// <summary>What a check of the link that did not find it makes of the watch.</summary>
    private PrWatchStatus Settle(PrResolution not) => (not.Outcome, not.Reason) switch
    {
        (PrOutcome.Unsupported, PrReason.NotOpen) => Stop(not.Candidates.FirstOrDefault()?.State == "merged" ? PrWatchReason.Merged : PrWatchReason.Closed),
        (PrOutcome.Absent, _) => Stop(PrWatchReason.Deleted),
        (PrOutcome.AccessUnknown, PrReason.CredentialRejected) => Pause(PrWatchReason.CredentialRejected),
        (PrOutcome.AccessUnknown, PrReason.Refused) => Refused(),
        (PrOutcome.AccessUnknown, _) => Pause(PrWatchReason.AccessLost),
        (PrOutcome.RateLimited, _) => Limited(not.ResetAt),
        (PrOutcome.Offline, _) => Failed(PrWatchReason.Offline),
        (PrOutcome.Incomplete, PrReason.NoRemote or PrReason.Untrusted or PrReason.NoBranch) => Pause(PrWatchReason.LocalChanged),
        (PrOutcome.Incomplete, PrReason.RepositoryChanged or PrReason.PullRequestChanged or PrReason.LocalIdentity) or (PrOutcome.Unsupported or PrOutcome.Ambiguous, _) => Pause(PrWatchReason.IdentityChanged),
        _ => Failed(PrWatchReason.Unread),
    };

    /// <summary>How long to wait after the <paramref name="failures"/>th failure in a row: doubling from the base to the longest, and up to <see cref="PullRequestWatchOptions.Jitter"/> of that more, at random.</summary>
    internal TimeSpan Backoff(int failures)
    {
        var wait = Math.Min(Options.BackoffMax.TotalSeconds, Options.BackoffBase.TotalSeconds * Math.Pow(2, Math.Min(Math.Max(failures, 1) - 1, 30)));
        return TimeSpan.FromSeconds(wait * (1 + Options.Jitter * Math.Clamp(Random(), 0, 1)));
    }

    private TimeSpan Jitter => TimeSpan.FromSeconds(Options.BackoffBase.TotalSeconds * Options.Jitter * Math.Clamp(Random(), 0, 1));

    /// <summary>A reading that could not be made: the watch goes on, later each time.</summary>
    private PrWatchStatus Failed(string reason) =>
        Set(s => s with { Reason = reason, Why = Sentence(reason), Freshness = Shown(s), Refreshing = false, Failures = s.Failures + 1, NextRefreshAt = Now + Backoff(s.Failures + 1) });

    /// <summary>
    /// A 403 that doesn't say whether it is for permission or for asking too fast. One is waited out; as many in a
    /// row as <see cref="PullRequestWatchOptions.RefusalsBeforePause"/> are taken for access lost, and the watch pauses.
    /// </summary>
    private PrWatchStatus Refused()
    {
        int now;
        lock (gate) now = ++refusals;
        return now >= Math.Max(1, Options.RefusalsBeforePause) ? Pause(PrWatchReason.AccessLost) : Failed(PrWatchReason.Refused);
    }

    /// <summary>A reading that was made and is not shown: the watch goes on as usual.</summary>
    private PrWatchStatus Unshown(string reason) =>
        Set(s => s with { Reason = reason, Why = Sentence(reason), Freshness = Shown(s, current: reason == PrWatchReason.Late && s.Freshness == PrFreshness.Current), Refreshing = false, NextRefreshAt = Now + Options.Interval });

    /// <summary>GitHub said to stop asking: nothing is asked until then, by the host or by the person.</summary>
    private PrWatchStatus Limited(DateTimeOffset? resetAt)
    {
        var until = Wait(resetAt);
        return Set(s => s with { Reason = PrWatchReason.RateLimited, Why = Sentence(PrWatchReason.RateLimited), Freshness = Shown(s), Refreshing = false, NextRefreshAt = until });
    }

    private DateTimeOffset Wait(DateTimeOffset? resetAt)
    {
        var now = Now;
        var until = Max(resetAt ?? now + Options.BackoffBase, now) + Jitter;
        lock (gate) notBefore = Max(notBefore, until);
        return until;
    }

    /// <summary>Shows a reading, when it is of this link, whole, and later than what is shown.</summary>
    private bool Take(PrReading read, bool own)
    {
        if (read.Outcome != PrReadOutcome.Read || read.Snapshot is not { Problem: null } snapshot || snapshot.Link != Link.Fingerprint || snapshot.Sequence != read.Sequence) return false;
        var limited = read.ResetAt != null || snapshot.Sources.Any(s => s.State == PrSourceState.RateLimited);
        DateTimeOffset? until = limited ? Wait(read.ResetAt) : null;
        var taken = false;
        Set(s =>
        {
            if (s.State != PrWatchState.Watching || read.Sequence <= s.Sequence) return s;
            taken = true;
            var now = Now;
            return s with
            {
                Snapshot = snapshot, Observation = read.Observation, ObservedAt = now, Sequence = read.Sequence, Freshness = PrFreshness.Current, Failures = 0,
                Reason = limited ? PrWatchReason.RateLimited : null, Why = limited ? Sentence(PrWatchReason.RateLimited) : null,
                Refreshing = own ? false : s.Refreshing, NextRefreshAt = until ?? now + Options.Interval,
            };
        });
        if (taken) lock (gate) (issued, refusals) = (Math.Max(issued, read.Sequence), 0);
        return taken;
    }

    /// <summary>What a reading that ended hands in. Gone by only when it is later than what is shown.</summary>
    public bool Offer(PrReading reading) => Take(reading, own: false);

    /// <summary>Stops reading until <see cref="Resume"/>. The reading under way is given up.</summary>
    public PrWatchStatus Pause(string reason = PrWatchReason.ByPerson)
    {
        if (!PrWatchReason.Pauses.Contains(reason)) throw new ArgumentException("That is not a reason a watch is paused for.", nameof(reason));
        if (Status.State is not (PrWatchState.Watching or PrWatchState.Paused)) return Status;
        GiveUp();
        // What only this window knows (it is not the one watching, or has no journal) is not the journal's to keep.
        if (reason is not (PrWatchReason.NotOwner or PrWatchReason.Journal or PrWatchReason.Held) && Keep(WatchState.Paused, reason) is JournalCode.LeaseLost or JournalCode.LeaseHeld && Owner?.Lease != null)
            reason = PrWatchReason.NotOwner;
        return Halt(PrWatchState.Paused, reason);
    }

    /// <summary>Sets a paused watch going again. One the journal held back is set going only by the person.</summary>
    public PrWatchStatus Resume(bool byPerson = true)
    {
        var now = Status;
        if (now.State != PrWatchState.Paused) return now;
        if (now.Reason == PrWatchReason.Held && !byPerson) return now;
        if (Owner == null) return Going();
        if (Owner.Journal.Read() is not { Problem: null }) return Halt(PrWatchState.Paused, PrWatchReason.Journal, now.StoppedAt);
        if (Owner.Take() is { } refused) return Halt(PrWatchState.Paused, refused == JournalCode.LeaseHeld ? PrWatchReason.NotOwner : PrWatchReason.Journal, now.StoppedAt);
        // A window that was not the one watching takes up what the journal keeps; one that was paused is set going.
        var taken = now.Reason is PrWatchReason.NotOwner or PrWatchReason.Journal ? Own(begin: true) : Own(begin: false, resume: true, byPerson: byPerson);
        return taken ?? Going();
    }

    /// <summary>The person unlinked the pull request: reading stops, and what was kept of its pages is forgotten.</summary>
    public PrWatchStatus Unlink()
    {
        var stopped = Stop(PrWatchReason.Unlinked);
        if (stopped.Reason == PrWatchReason.Unlinked && (Owner == null || Owner.Lease != null)) Reads.Store.Drop(Link.Fingerprint);
        return stopped;
    }

    // ---- shapes only: what the person does is not yet told apart from what the host does ----
    public PrWatchStatus Start(PrPersonAct relink) => Start(relink: true);
    public PrWatchStatus Pause(PrPersonAct by) => Pause(PrWatchReason.ByPerson);
    public PrWatchStatus Resume(PrPersonAct by) => Resume(byPerson: true);
    public PrWatchStatus Unlink(PrPersonAct by) => Unlink();
    public PrWatchStatus SetPolicy(PrPersonAct by, string policy) => Status;
    public PrWatchStatus Sync() => Status;
    public long Requests => Interlocked.Read(ref spent);

    /// <summary>Stops reading for good, for a <see cref="PrWatchReason.Stops"/>. The journal keeps why and when.</summary>
    public PrWatchStatus Stop(string reason)
    {
        if (!PrWatchReason.Stops.Contains(reason)) throw new ArgumentException("That is not a reason a watch is stopped for.", nameof(reason));
        if (reason == PrWatchReason.Shutdown) return Shutdown();
        if (Status.State == PrWatchState.Stopped) return Status;
        GiveUp();
        Keep(WatchState.Stopped, reason);
        return Halt(PrWatchState.Stopped, reason);
    }

    /// <summary>
    /// LlamaTree is closing: the reading under way is given up, and the journal keeps that the watch stopped here and
    /// is to be gone on with (paused, for the reason "shutdown"), which the next <see cref="Start"/> takes up. A watch
    /// that was paused or stopped already stays as the journal has it.
    /// </summary>
    public PrWatchStatus Shutdown()
    {
        var now = Status;
        if (now.State == PrWatchState.Stopped) return now;
        GiveUp();
        if (now.State == PrWatchState.Watching) Keep(WatchState.Paused, PrWatchReason.Shutdown);
        return Halt(PrWatchState.Stopped, PrWatchReason.Shutdown);
    }
}
