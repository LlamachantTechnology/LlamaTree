namespace LlamaTree.Teams.Engineering;

/// <summary>
/// "Review combined result": what a run keeps of the reviews asked for of what would land on a branch that moved, and
/// what that makes of the landing. Worked out in one place from the run (its tasks of kind
/// <see cref="TaskKind.CombinedReview"/>, their goes, and the landing each is for) by <see cref="CombinedReviewRules"/>,
/// so the rules, the window, the lead's tools and the record say the same. It gates only what the landing is called:
/// the command to take it is offered as before, with the review shown as it stands.
/// </summary>
internal static class EngineeringCombined
{
    /// <summary>
    /// Beside the states of <see cref="CombinedReviewState"/>: a fresh review of exactly this result is in, and the
    /// branch hasn't been read since and found where the review was given for (not looked at yet, or it couldn't be
    /// read). It counts for nothing until it has: not reviewed, not verified, and said so with why.
    /// </summary>
    public const string Unconfirmed = "unconfirmed";

    /// <summary>Whether a go at landing combined the result with a branch that moved, and the combination passed: the only thing such a review is made of.</summary>
    public static bool Combination(EngineeringLanding l) => l is { Stands: EngineeringLanding.Done, Outcome: LandingOutcome.Passed, Commit: not null, Tree: not null } && l.Commit != l.Result;

    /// <summary>The task that is reviewing <paramref name="landing"/> now, or waiting to: null when none is.</summary>
    public static EngineeringTask? Open(EngineeringRun run, EngineeringLanding landing) =>
        run.Tasks.LastOrDefault(t => t.Kind == TaskKind.CombinedReview && t.LandingId == landing.Id && (WorkStatus.Held(t.Status) || t.Status is WorkStatus.Ready or WorkStatus.Pending));

    /// <summary>
    /// Whether a review of the latest go at landing can be asked for now: null when it can, else why not in words.
    /// Said in the same words to the person and to the lead, and what the window's button and the lead's tool go by.
    /// </summary>
    /// <param name="sight">What is known of the run where it is shown and isn't in the run (the branch as it was last read). With it, only the combination that is offered to take now can be reviewed. Null: the run as it is kept is all that is asked.</param>
    /// <param name="now">The moment it is asked at, where whoever asks has one: the run's budget is then held against it as it is now, noted as reached or not. Null: only a stop that was noted counts.</param>
    public static (string Code, string Why)? WhyNot(EngineeringRun run, string? landingId = null, DateTime? now = null, RunSight? sight = null)
    {
        if (run.Phase == RunPhase.Cancelled) return ("cancelled", "This run was stopped.");
        if (EngineeringScheduler.Status(run) is not (RunStatus.Verified or RunStatus.AcceptedWithException)) return ("no_result", "This run has no result to take yet, so there is nothing combined with your branch to review.");
        if (run.Landings.LastOrDefault() is not { } latest) return (EngineeringScheduler.NothingCombined, "The result hasn't been checked against your branch yet. Check it first: a review of the combined result is of what that check combines.");
        if (landingId != null && latest.Id != landingId) return (EngineeringScheduler.StaleLanding, "That check against your branch isn't the latest one any more, so nothing is reviewed for it. Read where the run stands and ask for the latest.");
        if (latest.Stands == EngineeringLanding.Pending) return (EngineeringScheduler.NothingCombined, "The result is still being checked against your branch. Ask once that is done.");
        if (latest.Outcome == LandingOutcome.AsItIs) return (EngineeringScheduler.NothingCombined, "Your branch hadn't moved: what would land is the run's result itself, and the run's own reviews are of it. There is nothing combined to review.");
        if (!Combination(latest)) return (EngineeringScheduler.NothingCombined, "The last check against your branch left nothing combined that passed the run's checks, so there is nothing to review.");
        if (latest.Result != run.CandidateTask()?.OutputCommit) return (EngineeringScheduler.StaleLanding, "The run's result has changed since that check against your branch. Check it against your branch again.");
        if (latest.MovedTo != null) return (EngineeringScheduler.StaleLanding, $"Your branch has moved again since the result was checked against it, so what was combined won't land. Check it against your branch again, then ask.");
        // At its budget as things are now, whether or not that was ever noted: a run whose last review came in before
        // anything looked at the clock has no stop, and is at its budget all the same once the time has gone by.
        if (RunBudget.Stopped(run) != null || (now is { } at && RunBudget.Reached(run, at) != null)) return (EngineeringScheduler.BudgetReached, "This run reached its budget, and a review of what would land is new work: none is given out until you raise the budget. The result can be taken as it is meanwhile.");
        if (!run.Roles.Any(r => r.Reviews)) return (EngineeringScheduler.NoReviewer, "This run has nobody who reviews, so there is no one to review the combined result. It can be taken as it is, checked and not reviewed; a run started with a reviewer can have it reviewed.");
        if (Open(run, latest) != null) return (EngineeringScheduler.AlreadyAsked, "A review of this combined result has been asked for already, and isn't in yet.");
        if (latest.Combined == Unconfirmed) return (EngineeringScheduler.AlreadyAsked, "A review of this combined result is in already. It isn't counted until LlamaTree has read your branch and found it where the review was given for: look at the run again.");
        if (latest.Combined == CombinedReviewState.Valid) return (EngineeringScheduler.AlreadyAsked, "This combined result has been reviewed already, by a fresh session, for your branch as it is.");
        // Not what is offered to take as things are seen now (the branch couldn't be read, or what was checked is withheld for
        // another reason): a review of it would be of something nobody is offered.
        if (sight != null && (EngineeringBoard.Offer(run, sight) is not { Current: true } offer || offer.Latest != latest))
            return (EngineeringScheduler.StaleLanding, "What that check against your branch combined isn't what is offered to take now, so it isn't given to a reviewer. " + (EngineeringBoard.Offer(run, sight)?.Withheld ?? "Check the result against your branch again, then ask."));
        return null;
    }

    /// <summary>
    /// Brings what each landing keeps of its reviews in line with the run, and what the landing is called with that.
    /// Each go at such a review is noted once it has a session (new for it or not), and as in once its review is
    /// recorded; one that was taken back or failed stays as not in. Called after everything that changes the run.
    /// </summary>
    /// <param name="opened">
    /// Whether this is a kept run being opened, and not a run that has just changed: read from its file, or told that
    /// LlamaTree started again (<see cref="Restarted"/>). Opening is no event of the run, so it writes no history: a go
    /// at landing that another has taken the place of stays exactly as it was kept, and what a review was given
    /// (<see cref="CombinedReview"/>) is only ever what was noted when it was given out. One that the file doesn't
    /// have is not made up from the go at landing as it is now, when the run is opened or by anything that happens in
    /// it afterwards: a review with none counts for nothing, and is said to have none (<see cref="BindingMissing"/>).
    /// </param>
    public static void Sync(EngineeringRun run, bool opened = false)
    {
        var latest = run.Landings.LastOrDefault();
        foreach (var t in run.Tasks.Where(t => t.Kind == TaskKind.CombinedReview))
        {
            if (run.Landings.FirstOrDefault(l => l.Id == t.LandingId) is not { Commit: { } commit, Tree: { } tree } landing) continue;
            if (opened && landing != latest) continue;
            foreach (var a in run.Attempts.Where(a => a.TaskId == t.Id))
            {
                var at = landing.CombinedReviews.FindIndex(r => r.AttemptId == a.AttemptId);
                // A go that ended without a review (taken back, failed, out of time) never was one: nothing is kept of it here.
                if (a.SessionId == null || !(AttemptStatus.Active(a.Status) || a.Status == AttemptStatus.Accepted))
                {
                    if (at >= 0) landing.CombinedReviews.RemoveAt(at);
                    continue;
                }
                // What a go was given is noted while it is in hand, from when it has its session, and never afterwards:
                // one that is handed in or recorded with no note of it was not noted when it was given out (the file
                // didn't have it), and what it was given is not made up from the go at landing as it is now.
                if (at < 0 && (opened || a.Status is not (AttemptStatus.Reserved or AttemptStatus.Running or AttemptStatus.Blocked))) continue;
                // What it was given: the combined commit, for the branch as it was when the go at landing checked it.
                var given = at >= 0 ? landing.CombinedReviews[at] : new CombinedReview(a.AttemptId, commit, tree, landing.Tip, Fresh: !run.Attempts.Any(o => o != a && o.SessionId == a.SessionId), Finished: false);
                var now = given with { Finished = a.Status == AttemptStatus.Accepted && a.Verdict != null };
                if (at < 0) landing.CombinedReviews.Add(now);
                else landing.CombinedReviews[at] = now;
            }
        }
        foreach (var l in run.Landings.Where(l => l.CombinedReviews.Count > 0 || run.Tasks.Any(t => t.Kind == TaskKind.CombinedReview && t.LandingId == l.Id)))
        {
            // A go at landing that another has taken the place of is history: what it was called is what was kept, by
            // the rules and the run as they were then, whether the run is being opened or has just changed. All that
            // is still said of one is that a review of it that was waiting or under way when it was taken over came to
            // nothing (the review was taken back with that); never while a run is opened, which is no event of the run.
            if (l != latest && (opened || l.Combined != CombinedReviewState.Pending || Open(run, l) != null)) continue;
            if (l is not { Commit: { } commit, Tree: { } tree }) continue;
            // The go that can be the one to take is graded by what the examples show of its commit now, as what is
            // offered is decided, and not by what was kept on it: a run kept before the examples were asked of the
            // commit itself is never called verified here while its command is withheld for them.
            if (l == latest) EngineeringBehaviour.Stamp(run, l);
            var verdict = CombinedReviewRules.Judge(commit, tree, l.MovedTo ?? l.Tip, l.CombinedReviews);
            // A review that is recorded with nothing kept of what it was given (the file didn't have it): it can't be
            // held against this commit and this branch, so it counts for nothing, and that is what is said of it.
            var unbound = verdict.State is CombinedReviewState.None or CombinedReviewState.Invalidated && Unbound(run, l);
            // Asked for, and nobody has it yet: under way, as far as the person is concerned.
            var waiting = verdict.State is CombinedReviewState.None or CombinedReviewState.Invalidated && l.MovedTo == null && Open(run, l) != null;
            // A review that is in counts only for a branch read after it came in and found where it was given for: the
            // very commit on the very branch. Until that look is made, and while the branch can't be read, it is in and
            // counts for nothing; and a branch seen elsewhere since leaves it a review of something that won't land.
            const string Again = " Check the result against your branch again, then ask for a review of what that combines.";
            var elsewhere = l.MovedOn != null ? $"Your folder has {l.MovedOn} checked out now, and the result was checked against {l.Branch ?? "a commit checked out by itself"}" : null;
            var held = verdict.State != CombinedReviewState.Valid ? null
                : elsewhere != null ? (State: CombinedReviewState.Invalidated, Why: elsewhere + ", so the review of the combined result is of something that won't land there." + Again)
                : l.Unread != null ? (Unconfirmed, $"A fresh session's review of the combined result is in, and LlamaTree couldn't read your branch to see that it is still where the review was given for ({l.Unread}), so the review isn't counted yet. It is looked at again whenever the run is.")
                : l.Confirmed != verdict.Review!.AttemptId ? (Unconfirmed, "A fresh session's review of the combined result is in. It isn't counted until LlamaTree has read your branch once more and found it where the review was given for.")
                : ((string State, string Why)?)null;
            var counted = verdict.State == CombinedReviewState.Valid && held == null ? run.Attempt(verdict.Review!.AttemptId) : null;
            (l.Combined, l.CombinedWhy, l.CombinedVerdict, l.CombinedSummary) = waiting
                ? (CombinedReviewState.Pending, "A review of the combined result has been asked for, and is waiting for a session to make it.", null, null)
                : held is var (state, why) ? (state, why, null, null)
                : verdict.State == CombinedReviewState.None && l.MovedTo != null
                ? (CombinedReviewState.Invalidated, (elsewhere != null ? elsewhere + " " : $"Your branch moved again (to {l.MovedTo[..Math.Min(10, l.MovedTo.Length)]}) ") + "after a review of the combined result was asked for, so what was to be reviewed won't land." + Again, null, null)
                : unbound ? (CombinedReviewState.None, BindingMissing, null, null)
                : (verdict.State, verdict.Why, counted?.Verdict, counted?.Summary);
            // Nothing found, by a session without the guard its role requires: not a clean review of what would land, as it isn't one of the result.
            var unguarded = counted is { Verdict: EngineeringScheduler.Clean } && LaunchRecord.Uncounted(counted.Launch);
            var clean = counted?.Verdict == EngineeringScheduler.Clean && !unguarded;
            l.Reviews = l.Combined switch
            {
                CombinedReviewState.Valid => clean ? ReviewFact.Clean : unguarded ? ReviewFact.GuardMissing : ReviewFact.Findings,
                CombinedReviewState.Pending or Unconfirmed => ReviewFact.Pending,
                CombinedReviewState.Invalidated => ReviewFact.Stale,
                _ => run.Roles.Any(r => r.Reviews) ? ReviewFact.Pending : ReviewFact.NotRequested,
            };
            l.Reviewed = clean;
            // Verified, for what would land, only with all of it: its own checks passed, the examples (where the run
            // keeps any) hold on it, a fresh session read this very commit for the branch as it is and found nothing,
            // and the run's own result is verified, since the combination can't be more than what it is made of. Its own
            // checks, as they were kept for this very commit and tree: every test by name, and every step that runs tests
            // strict in where its tests took their code from. Anything less is said (NotVerifiedWhy), and isn't verified.
            l.NotVerifiedWhy = clean && Combination(l) ? Unverified(run, l) : null;
            l.Label = clean && Combination(l) && l.NotVerifiedWhy == null ? ResultLabel.Verified : null;
        }
        Relabel(run);
    }

    /// <summary>
    /// What is said of a go at landing whose review is recorded with nothing kept of what the review was given: it is
    /// missing, and the review counts for nothing (as a review without its required guard is said to be that, and
    /// isn't counted as clean). A new review can be asked for.
    /// </summary>
    public const string BindingMissing = "A review of the combined result is recorded, and what that review was given is missing: the run doesn't keep which commit it read, with which files, for your branch where. So it isn't counted as a review of what would land: not reviewed, and not verified on it. You can ask for a review of the combined result again.";

    /// <summary>Whether a review of what <paramref name="l"/> combined was handed in and recorded with no note of what it was given kept on the go at landing.</summary>
    private static bool Unbound(EngineeringRun run, EngineeringLanding l) =>
        run.Tasks.Where(t => t.Kind == TaskKind.CombinedReview && t.LandingId == l.Id)
            .Any(t => run.Attempts.Any(a => a.TaskId == t.Id && a.SessionId != null && a.Status == AttemptStatus.Accepted && a.Verdict != null && !l.CombinedReviews.Any(r => r.AttemptId == a.AttemptId)));

    /// <summary>
    /// Brings what each go at landing says of what it offers in line with the run as it is and the rules as they are
    /// now, so that nothing kept when the go was made is shown as if it still held. The result offered unchanged is
    /// called what the run's result is called now, with the checks and reviews it has now (a pass read by earlier
    /// rules, a grade that no longer stands behind "verified", a review that came in since): never what it was called
    /// when the go was made. And the note of a go that combined the result with a branch that moved says where the
    /// review of that combination stands now. Called after everything that changes the run, and when a kept run is
    /// opened. Only the latest go is brought in line, since only that one can be the one to take: a go that another
    /// has taken the place of keeps what it was called, its checks, its reviews and its note as they were when it was
    /// the latest, which the record gives as what it was called at the time. A go for another result than the run's,
    /// or one that kept nothing of this, stays as it was too: history.
    /// </summary>
    public static void Relabel(EngineeringRun run)
    {
        var latest = run.Landings.LastOrDefault();
        if (run.CandidateTask() is { Status: WorkStatus.Accepted, OutputCommit: { } candidate }
            && run.Landings.Where(l => l == latest && l is { Outcome: LandingOutcome.AsItIs, Commit: not null } && l.Commit == l.Result && l.Result == candidate && (l.Label != null || l.Reviews != null || l.Checks != null)).ToList() is { Count: > 0 } unchanged
            && ResultDecision.Of(run) is { Label: not ResultLabel.None } now && now.Commit == candidate)
            foreach (var l in unchanged)
            {
                (l.Reviews, l.Checks, l.Label, l.Reviewed) = (now.Reviews, now.Checks, now.Label, now.Reviews is ReviewFact.Clean or ReviewFact.Waived);
                if (l.Note.StartsWith(EngineeringLandings.UnchangedBegins, StringComparison.Ordinal)) l.Note = EngineeringLandings.Unchanged(now);
            }
        foreach (var l in run.Landings.Where(l => l == latest && Combination(l) && l.Note.StartsWith(EngineeringLandings.CombinedBegins, StringComparison.Ordinal)))
            l.Note = EngineeringLandings.Combined(l);
    }

    /// <summary>
    /// Why what <paramref name="l"/> combined isn't called verified though a fresh session reviewed it clean: null when
    /// nothing keeps it from that. Read from the goes at the checks kept for this very landing (its commit and tree,
    /// one for each of the run's sets of checks as they are), never from what the run's result was called alone.
    /// </summary>
    public static string? Unverified(EngineeringRun run, EngineeringLanding l)
    {
        if (l.Checks != CheckFact.Passed) return "its own checks aren't kept as passed.";
        if (EngineeringApplications.Withheld(run, l) is { } reason) return reason;
        if (l.Behaviour != null && !AcceptanceRules.AllowsVerified(l.Behaviour)) return "the examples you gave for this run aren't shown to hold on it" + (l.BehaviourWhy is { Length: > 0 } why ? ": " + why : ".");
        var own = run.Checks.Select(p => run.Evidence.LastOrDefault(e => e.AttemptId == "landing:" + l.Id && e.ProfileId == p.Id && e.ProfileVersion == p.Version && e.CandidateCommit == l.Commit && e.TreeId == l.Tree)).ToList();
        // The last go kept for each set decides, with what every step did; and no go kept for it on this very commit, by the checks as they are, failed or couldn't say.
        if (own.Count == 0 || own.Any(e => e is not { Outcome: CheckOutcome.Passed, Steps.Count: > 0 }) || own.Any(e => EngineeringBoard.Earlier(run, e!))
            || run.Checks.Zip(own).Any(x => x.Second!.Steps!.Count != x.First.Steps.Count)
            || run.Evidence.Any(e => e.AttemptId == "landing:" + l.Id && e.CandidateCommit == l.Commit && e.Outcome != CheckOutcome.Passed && run.Checks.Any(p => p.Id == e.ProfileId && p.Version == e.ProfileVersion)))
            return "the checks kept for this very commit don't show a pass of each of the run's sets of checks by the rules as they are.";
        var (coverage, origin, originWhy) = ResultDecision.Shown(run.Checks, [.. own.Select(e => e!)]);
        if (coverage != TestCoverage.Identities) return coverage == TestCoverage.Commands ? "its checks are commands that ended well, none of them there to run tests." : "its tests are known by how many ran, not which.";
        if (origin != OriginGrade.Strict) return originWhy;
        var result = ResultDecision.Of(run);
        return result.Label == ResultLabel.Verified ? null : $"the run's own result is not verified ({result.Text}), and what it is combined into can't be more than that.";
    }

    /// <summary>What the review of the combined commit came to, in words for the person; null when none was ever asked for.</summary>
    public static string? Text(EngineeringLanding l) => l.Combined switch
    {
        null => null,
        CombinedReviewState.Valid when l.Reviews == ReviewFact.GuardMissing => "read as it would land by a session that didn't have the guard its role requires, which found nothing: required guard missing, so it isn't counted as a clean review and what would land isn't called verified on it",
        CombinedReviewState.Valid when l.CombinedVerdict == EngineeringScheduler.Clean => "reviewed as it would land: a fresh session read the combined result itself, for your branch as it was checked, and found nothing to fix"
            + (l.NotVerifiedWhy is { Length: > 0 } not ? ". It is checked and reviewed, and not called verified: " + not.TrimEnd('.') : ""),
        CombinedReviewState.Valid => "reviewed as it would land, and the reviewer found something" + (l.CombinedSummary is { Length: > 0 } said ? $" (\"{(said.Length > 300 ? said[..299] + "…" : said)}\")" : "") + ": it is yours to take as it is or not",
        Unconfirmed => "its review is in and not counted yet: " + l.CombinedWhy,
        CombinedReviewState.Pending => "being reviewed as it would land: a review of the combined result itself has been asked for and isn't in yet",
        CombinedReviewState.Invalidated => "its review no longer counts: " + l.CombinedWhy,
        _ => "not reviewed as it would land: " + l.CombinedWhy,
    };
}
