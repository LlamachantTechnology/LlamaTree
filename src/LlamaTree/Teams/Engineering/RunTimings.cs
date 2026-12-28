namespace LlamaTree.Teams.Engineering;

// A run in counts and times, worked out from what the run already keeps and nothing else: no clock is read (the time
// is handed in), and the run isn't changed. What the run doesn't keep is said to be unknown, never guessed at.

/// <summary>What a go at some checks was for.</summary>
internal static class CheckPurpose
{
    /// <summary>The checks on the commit the run started from, before any work was handed in.</summary>
    public const string Baseline = "baseline";
    /// <summary>The checks on the candidate: the go its result rests on.</summary>
    public const string Candidate = "candidate";
    /// <summary>The identical tree run once more, to see whether a failure is steady.</summary>
    public const string Diagnostic = "diagnostic";
    /// <summary>The same checks on the starting commit after the candidate failed, to tell a new failure from one there before.</summary>
    public const string Comparison = "comparison";
    /// <summary>The checks on a copy with a source file broken on purpose, to see whether they notice.</summary>
    public const string Probe = "probe";
    /// <summary>The checks on the branch the result is to land on, as it stands.</summary>
    public const string Target = "target";
    /// <summary>The checks on the commit prepared to land.</summary>
    public const string Landing = "landing";
    /// <summary>What the run keeps doesn't say what it was for.</summary>
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All = [Baseline, Candidate, Diagnostic, Comparison, Probe, Target, Landing];
}

/// <summary>One go at a profile of checks, with what it was for and what it took.</summary>
/// <param name="Purpose">A <see cref="CheckPurpose"/>.</param>
/// <param name="Commit">The commit it ran on (for a probe: the commit the broken copy was made from).</param>
/// <param name="At">When it began; null when not kept.</param>
/// <param name="RunMs">The time its steps themselves took, added up: compute. Null when not kept.</param>
/// <param name="ElapsedMs">From asked for to done: waiting for a shared resource, writing the files out and anything run inside it included. Null when not kept.</param>
/// <param name="WaitedMs">How long it waited for something another go was using (<see cref="CheckProfile.Resources"/>). Null when not kept, which is not "didn't wait".</param>
/// <param name="WaitedFor">What it waited for, by the name the person gave it.</param>
/// <param name="Outcome">What it came to (a <see cref="CheckOutcome"/>), when it is known apart from the go it was part of.</param>
/// <param name="EvidenceId">The evidence it is kept in, when it is.</param>
/// <param name="Note">What can't be told about it, in words.</param>
internal sealed record CheckInvocation(string Purpose, string ProfileId, string Commit, DateTime? At, long? RunMs, long? ElapsedMs = null, long? WaitedMs = null,
    string? WaitedFor = null, string? Outcome = null, string? EvidenceId = null, string? Note = null);

/// <summary>A session that worked for the run, and how many goes at tasks it was given: a session kept from one task to the next is one session.</summary>
internal sealed record SessionCount(string Session, string? RoleId, int Attempts);

/// <summary>
/// A run in counts and times (<see cref="RunTimings.Of"/>). Time on the clock (<see cref="Elapsed"/>) and time worked
/// added up over everyone (<see cref="Accumulated"/>) are two numbers: three sessions at work for ten minutes side by
/// side are ten minutes elapsed and thirty accumulated.
/// </summary>
internal sealed record RunMeasure
{
    /// <summary>The sessions started for the run's workers, each once however many goes it had. The lead's own isn't one of them.</summary>
    public IReadOnlyList<SessionCount> Sessions { get; init; } = [];
    /// <summary>Goes at tasks given to workers, and those of them never given a session (still to start, or given up before one was).</summary>
    public int Attempts { get; init; }
    public int AttemptsWithoutSession { get; init; }
    /// <summary>What the app did itself: combining, running the checks.</summary>
    public int HostAttempts { get; init; }
    /// <summary>Goes at a task that had been tried before.</summary>
    public int Retries { get; init; }
    /// <summary>Times the candidate was sent back to be mended, and the goes at mending it.</summary>
    public int RepairRounds { get; init; }
    public int RepairAttempts { get; init; }

    /// <summary>From started to over (or to now), on the clock. Null when the run didn't keep when it started.</summary>
    public TimeSpan? Elapsed { get; init; }
    /// <summary>Time tasks stood ready before a worker was given them, added up over the goes where that is known; and over how many it is and isn't.</summary>
    public TimeSpan Queue { get; init; }
    public int QueueKnown { get; init; }
    public int QueueUnknown { get; init; }
    /// <summary>Time tasks that are ready now have stood so.</summary>
    public TimeSpan QueuedNow { get; init; }
    /// <summary>Time workers were at work, added up: from picking a task up to handing it in (or to now), less what they waited for the person.</summary>
    public TimeSpan Active { get; init; }
    /// <summary>Goes that were picked up and ended without handing in: when they ended isn't kept, so their work isn't in <see cref="Active"/>.</summary>
    public int ActiveUnknown { get; init; }
    /// <summary>Time workers waited for the person to answer, added up; and the questions whose end isn't kept.</summary>
    public TimeSpan WaitingForPerson { get; init; }
    public int PersonWaitsUnknown { get; init; }
    /// <summary>Time goes at the checks waited for a shared resource. Null: no go kept it, so it isn't known (not "none").</summary>
    public TimeSpan? WaitingForResource { get; init; }

    /// <summary>Each go at the checks, with what it was for.</summary>
    public IReadOnlyList<CheckInvocation> Checks { get; init; } = [];
    /// <summary>The time the checks' own steps took, added up over the goes that kept it; and how many didn't.</summary>
    public TimeSpan CheckCompute { get; init; }
    public int ChecksUntimed { get; init; }
    /// <summary>Workers' time at work and the checks' own time, added up: can be more than <see cref="Elapsed"/> when work went on side by side.</summary>
    public TimeSpan Accumulated => Active + CheckCompute;

    /// <summary>What these numbers leave out because the run doesn't keep it, a sentence each.</summary>
    public IReadOnlyList<string> CannotTell { get; init; } = [];

    public int ChecksFor(string purpose) => Checks.Count(c => c.Purpose == purpose);
}

/// <summary>Works a run's counts and times out from the run as it is kept.</summary>
internal static class RunTimings
{
    /// <summary>
    /// <paramref name="run"/> in counts and times as of <paramref name="now"/> (a run that is over is measured to its
    /// end). <paramref name="recorded"/> are the goes at the checks as kept one by one, once the run keeps them so;
    /// without them they are told from the evidence, as far as it goes (<see cref="ChecksOf"/>).
    /// </summary>
    public static RunMeasure Of(EngineeringRun run, DateTime now, IReadOnlyList<CheckInvocation>? recorded = null)
    {
        var at = run.EndedAt ?? now;
        static TimeSpan Span(DateTime from, DateTime to) => to > from ? to - from : TimeSpan.Zero;
        var workers = run.Attempts.Where(a => a.WorkerId != EngineeringScheduler.Host).ToList();
        var cannot = new List<string>();

        // Queue: a task keeps only when it last became ready, so a go's wait is known when that was for this go.
        var (queue, queueKnown) = (TimeSpan.Zero, 0);
        foreach (var a in workers)
            if (run.TaskOf(a.TaskId)?.ReadyAt is { } ready && ready <= a.ReservedAt && !workers.Any(b => b != a && b.TaskId == a.TaskId && b.ReservedAt >= ready && b.ReservedAt < a.ReservedAt))
                (queue, queueKnown) = (queue + (a.ReservedAt - ready), queueKnown + 1);
        var queuedNow = run.Tasks.Where(t => t.Status == WorkStatus.Ready && !TaskKind.ByHost(t.Kind) && t.ReadyAt != null).Aggregate(TimeSpan.Zero, (sum, t) => sum + Span(t.ReadyAt!.Value, at));

        // Waiting for the person: a question from when it was asked to when it was answered, or to now while it is open.
        var (asked, askedUnknown) = (TimeSpan.Zero, 0);
        var waits = new List<(string Attempt, DateTime From, DateTime To)>();
        foreach (var q in run.Questions)
        {
            if ((q.AnsweredAt ?? (q.Status == EngineeringQuestion.Open ? at : (DateTime?)null)) is not { } until) { askedUnknown++; continue; }
            asked += Span(q.AskedAt, until);
            waits.Add((q.AttemptId, q.AskedAt, until));
        }

        // At work: from picked up to handed in, or to now for one still at it, less the waiting for the person inside that.
        var (active, activeUnknown) = (TimeSpan.Zero, 0);
        foreach (var a in workers.Where(a => a.StartedAt != null))
        {
            var from = a.StartedAt!.Value;
            if ((a.SubmittedAt ?? (AttemptStatus.Active(a.Status) ? at : (DateTime?)null)) is not { } to) { activeUnknown++; continue; }
            var waited = waits.Where(w => w.Attempt == a.AttemptId).Aggregate(TimeSpan.Zero, (sum, w) => sum + Span(w.From > from ? w.From : from, w.To < to ? w.To : to));
            var worked = Span(from, to) - waited;
            if (worked > TimeSpan.Zero) active += worked;
        }

        var checks = recorded ?? ChecksOf(run);
        var fixes = run.Tasks.Where(t => t.Kind == TaskKind.Fix).Select(t => t.Id).ToHashSet();

        if (queueKnown < workers.Count) cannot.Add($"How long {workers.Count - queueKnown} of {workers.Count} goes stood ready before they were given out: a task keeps only when it last became ready, not when it did for each go.");
        if (activeUnknown > 0) cannot.Add($"How long {activeUnknown} go{(activeUnknown == 1 ? "" : "es")} that ended without handing in worked: when a go ended that way isn't kept.");
        if (askedUnknown > 0) cannot.Add($"How long {askedUnknown} question{(askedUnknown == 1 ? "" : "s")} taken back unanswered kept a worker waiting: when it was taken back isn't kept.");
        if (run.StartedAt == null) cannot.Add("How long the run took: when it started wasn't kept.");
        cannot.Add("How long the run stood waiting for the person to decide something (a failed check, a finding): when it began to wait isn't kept. Only questions are timed.");
        if (checks.Count > 0 && checks.All(c => c.WaitedMs == null)) cannot.Add("How long the checks waited for a shared resource: a go notes it in its output only.");
        if (checks.Any(c => c.RunMs == null)) cannot.Add($"What {checks.Count(c => c.RunMs == null)} of {checks.Count} goes at the checks took by themselves (a comparison with the starting commit, a copy broken on purpose): their time isn't kept apart from the go they were part of.");
        if (recorded == null) cannot.Add("Whether a go at the checks was a second run of the same tree (diagnostic) or a run on the branch to land on (target): the evidence doesn't say what a go was for.");

        return new RunMeasure
        {
            Sessions = [.. workers.Where(a => a.SessionId != null).GroupBy(a => a.SessionId!).Select(g => new SessionCount(g.Key, g.First().RoleId, g.Count()))],
            Attempts = workers.Count, AttemptsWithoutSession = workers.Count(a => a.SessionId == null), HostAttempts = run.Attempts.Count - workers.Count,
            Retries = workers.Count(a => a.Number > 1), RepairRounds = run.FixRound, RepairAttempts = workers.Count(a => fixes.Contains(a.TaskId)),
            Elapsed = run.StartedAt is { } started ? Span(started, at) : null,
            Queue = queue, QueueKnown = queueKnown, QueueUnknown = workers.Count - queueKnown, QueuedNow = queuedNow,
            Active = active, ActiveUnknown = activeUnknown, WaitingForPerson = asked, PersonWaitsUnknown = askedUnknown,
            WaitingForResource = checks.Any(c => c.WaitedMs != null) ? TimeSpan.FromMilliseconds(checks.Sum(c => c.WaitedMs ?? 0)) : null,
            Checks = checks, CheckCompute = TimeSpan.FromMilliseconds(checks.Sum(c => c.RunMs ?? 0)), ChecksUntimed = checks.Count(c => c.RunMs == null),
            CannotTell = cannot,
        };
    }

    /// <summary>
    /// Each go at the checks the run's evidence shows, with what it was for as far as that can be told today:
    /// <list type="bullet">
    /// <item>baseline: each profile tried on the starting commit (<see cref="EngineeringRun.Preflight"/>), unless it couldn't be tried at all.</item>
    /// <item>candidate: evidence recorded for a go at a verification task.</item>
    /// <item>landing: evidence recorded with a landing ("landing:" before its id).</item>
    /// <item>comparison: evidence that names a commit it was compared with; the comparison ran inside that go, and its own time and outcome aren't kept.</item>
    /// <item>probe: a file was broken on purpose (twice when two are named); neither its time nor when it ran is kept.</item>
    /// <item>unknown: evidence that names no go, or one that isn't a verification.</item>
    /// </list>
    /// Diagnostic and target goes can't be told from the evidence at all.
    /// </summary>
    public static IReadOnlyList<CheckInvocation> ChecksOf(EngineeringRun run)
    {
        var found = new List<CheckInvocation>();
        static long? Ms(List<StepEvidence>? steps) => steps?.Sum(s => s.DurationMs);
        void Probes(string? broke, string profile, string commit, string? evidence)
        {
            if (broke == null) return;
            for (var i = 0; i <= (broke.Contains(", then ", StringComparison.Ordinal) ? 1 : 0); i++)
                found.Add(new CheckInvocation(CheckPurpose.Probe, profile, commit, null, null, EvidenceId: evidence, Note: "Run on a copy with a file broken on purpose; how long it took isn't kept."));
        }
        foreach (var p in run.Preflight?.Checks ?? [])
        {
            if (p.Unavailable != null) continue;
            found.Add(new CheckInvocation(CheckPurpose.Baseline, p.ProfileId, run.BaseCommit, run.Preflight!.At, Ms(p.Steps), Outcome: p.Outcome));
            Probes(p.Broke, p.ProfileId, run.BaseCommit, null);
        }
        foreach (var e in run.Evidence)
        {
            var purpose = e.AttemptId switch
            {
                null => CheckPurpose.Unknown,
                var id when id.StartsWith("landing:", StringComparison.Ordinal) => CheckPurpose.Landing,
                var id => run.TaskOf(run.Attempt(id)?.TaskId)?.Kind == TaskKind.Verification ? CheckPurpose.Candidate : CheckPurpose.Unknown,
            };
            found.Add(new CheckInvocation(purpose, e.ProfileId, e.CandidateCommit, e.At, Ms(e.Steps), e.DurationMs, Outcome: e.Outcome, EvidenceId: e.EvidenceId));
            if (e.BaselineCommit != null)
                found.Add(new CheckInvocation(CheckPurpose.Comparison, e.ProfileId, e.BaselineCommit, null, null, EvidenceId: e.EvidenceId, Note: "Run inside the go it was compared for; its own time is part of that go's elapsed time."));
            Probes(e.Broke, e.ProfileId, e.CandidateCommit, e.EvidenceId);
        }
        return found;
    }
}
