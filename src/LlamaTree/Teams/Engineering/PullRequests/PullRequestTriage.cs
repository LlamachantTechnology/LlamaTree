using System.Globalization;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// What each check that did not pass is taken to be: one function of what the checks came to
/// (<see cref="PrChecksDecision"/>) and of what else there is to show it. It asks nobody anything, reads no log,
/// takes no meaning from any message, comes to the same for the same evidence in whatever order it is given, and
/// throws nothing. What nothing shows is <see cref="PrFailureKind.Unknown"/>. Nothing a job writes about itself
/// empties the list or holds it up: an annotation is bounded before it is looked through for a credential's shape
/// (<see cref="PrShown.MaxLooked"/>), one nothing can be said of is left out and counted, a check that can't be
/// sorted is listed all the same as a failure nothing is known of (<see cref="PrRepairHold.NotSorted"/>), and where
/// nothing could be sorted at all that is said (<see cref="PrTriage.Problem"/>): a list with no failures in it is
/// only ever a decision with none.
/// <para>
/// In this order: a check GitHub says was cancelled or timed out did not get to say anything of the change
/// (environment); one whose workflow run GitHub says could not be started is of how the checks are set up
/// (configuration: by GitHub's word for the run alone, never by anything the job wrote, and a word the reader does
/// not hand over yet). A local run of the approved check on this very head and base, with its control, says what it
/// found (the change owes it, it fails on the base too, only the two combined fail, or it came out both ways).
/// The same check's own result on the base's own commit, read whole and known by the same workflow's number, says
/// it was failing before. Another go at the very same workflow run against the same commit that passed makes it
/// one that comes out both ways; an earlier run that passed does not, since two runs are two sets of inputs and the
/// later is what stands. The base's own pass says the change owes it.
/// </para>
/// <para>
/// A check is the same as another, and the one a profile is for, by the digest of its name as GitHub gave it and
/// never by the name as it shows: two names can show as one, and a check that only shows like the approved one is
/// not it. Where a check's digest is not known, nothing on the base and no profile is its.
/// </para>
/// <para>
/// Where a check failed in one go at a run and passed in another, and the host's own run of the approved check
/// failed on this head and held on the base, it is the change's (product): what the host saw for itself, with its
/// control, weighs more than a go on GitHub that passed, and the other go is said beside as evidence. Without
/// that local run it is one that comes out both ways (flaky), whatever the base says of a pass.
/// </para>
/// <para>
/// Environment, flaky and configuration are kinds the author of a pull request can produce at will: a job that
/// sleeps past its time limit, cancels itself, passes every other go or breaks its own workflow file ends up in
/// one of them. They say what the evidence shows and nothing of anyone's intent. So whatever goes at a run again
/// for one of these kinds needs a cap of its own, per head and per run, that no kind here lifts: nothing in this
/// sorting bounds how often it is asked, and a policy that re-ran for as long as the kind stayed the same could be
/// kept running by the pull request itself.
/// </para>
/// <para>
/// Whether a bounded repair may be planned is said beside each (<see cref="PrFailureFact.Eligible"/>): only for what
/// the change owes or the combination breaks, of a check something holds the pull request to, seen in a local run of
/// exactly one approved check, of one delivery that failed, in a reading to go by. Whoever plans one keys it on the
/// delivery (<see cref="PrFailureFact.Ref"/>, GitHub's own id), which is the same however much of the reading there was. It is data for whoever plans one. Nothing here starts, retries or publishes anything.
/// </para>
/// </summary>
internal static class PullRequestTriage
{
    /// <summary>The most annotations quoted beside one failure.</summary>
    public const int MaxExcerpts = 5;

    public static PrTriage Sort(PrTriageAsk ask)
    {
        try { return Work(ask); }
        // Nothing here is meant to throw. What was handed over in a shape nobody reads allows nothing, and is never an empty list that reads as "no failures":
        // every check that did not pass is still listed, as one nothing is known of, and that nothing was sorted is said.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            IReadOnlyList<PrFailureFact> listed = [];
            try { listed = [.. (ask?.Decision?.Checks ?? []).Where(c => c is { Key: not null, Name: not null, State: not null } && c.State != PrCheckState.Passed).Select(c => Unsorted(c, ask!.Decision))]; }
            catch (Exception again) when (again is not OutOfMemoryException) { }
            return new(ask?.Decision?.Binding ?? "", false, listed) { Problem = "What was handed over could not be sorted. Nothing is known of what failed or why: this is not a list of every failure, and no failures listed does not mean there are none." };
        }
    }

    /// <summary>A check that could not be sorted: listed all the same, as a failure nothing is known of, for which nothing is planned.</summary>
    private static PrFailureFact Unsorted(PrCheckFact c, PrChecksDecision d) =>
        new(c.Key ?? "", c.Name ?? "", c.Producer ?? "", c.State ?? PrCheckState.Unknown, c.RequiredBy ?? PrRequiredBy.Unknown, PrFailureKind.Unknown, [], "What there is to show of this check could not be sorted: nothing is known of what kind of failure it is.",
            false, PrRepairHold.NotSorted, null, null, Canonical.Digest("prFailure", new JsonObject { ["link"] = d.Link, ["head"] = d.Head, ["check"] = c.Key }), [], null, null, c.Tie ?? PrCheckTie.Unknown);

    private static bool Sorted(PrCheckFact c, string? head) =>
        c.State is PrCheckState.Failed or PrCheckState.Cancelled or PrCheckState.TimedOut or PrCheckState.ActionRequired
        || c.State == PrCheckState.Unknown && c.Standing is { Status: PrCheckStatus.Completed }
        || c.State == PrCheckState.Mixed && c.Deliveries.Any(x => x != null && x.Commit == head && Failed(x.Conclusion));

    /// <summary>GitHub's word for a workflow run that could not be started, as a snapshot will have it once the reader hands it over.</summary>
    public const string StartupFailure = PrConclusion.StartupFailure;

    private static bool Failed(string? conclusion) => conclusion is PrConclusion.Failure or PrConclusion.Error or PrConclusion.StartupFailure or PrConclusion.Cancelled or PrConclusion.TimedOut or PrConclusion.ActionRequired;

    /// <summary>What a check is the same as on the base: where it came from, who made it, GitHub's number for its workflow and the digest of its name as GitHub gave it (never the name as it shows). What started the workflow is another thing there ("push") and is left out; the name a workflow shows is never part of it.</summary>
    private static string BaseKey(string source, string producer, string? workflow, string name) => Canonical.Digest("prCheck.onBase", source == PrCheckSource.CommitStatus
        ? new JsonObject { ["source"] = source, ["name"] = name }
        : new JsonObject { ["source"] = source, ["producer"] = producer, ["workflow"] = workflow, ["name"] = name });

    /// <summary>What each check came to on the base's own commit: passed, failed, or null where that isn't one known result. Empty when the base's checks are not ones to go by.</summary>
    private static Dictionary<string, string?> OnBase(PrBaseChecks? onBase, string? @base)
    {
        var results = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (onBase is not { Whole: true, Checks: not null } || @base == null || onBase.Commit != @base || !GitIds.Full(@base)) return results;
        var goes = (onBase.Attempts ?? []).Where(a => a?.RunId != null && a.Commit == @base).GroupBy(a => a.RunId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.MaxBy(a => a.Attempt)!, StringComparer.Ordinal);
        var workflows = (onBase.Runs ?? []).Where(r => r is { RunId: not null, WorkflowId: not null }).GroupBy(r => r.RunId, StringComparer.Ordinal).Where(g => g.Select(r => r.WorkflowId).Distinct(StringComparer.Ordinal).Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().WorkflowId!, StringComparer.Ordinal);
        // A job of a run whose workflow was not read is not known to be the same check as any here: it is left out.
        foreach (var group in onBase.Checks.Where(c => c is { Source: not null, Producer: not null, Name: not null, Id: not null } && c.NameDigest != null && c.Commit == @base && (c.Source == PrCheckSource.CommitStatus || c.RunId == null || workflows.ContainsKey(c.RunId)))
                     .GroupBy(c => BaseKey(c.Source, c.Producer, c.RunId != null ? workflows.GetValueOrDefault(c.RunId) : null, c.NameDigest!), StringComparer.Ordinal))
        {
            var states = new List<string?>();
            foreach (var run in group.GroupBy(c => c.RunId ?? "\n" + c.Id, StringComparer.Ordinal))
            {
                var last = run.Max(c => c.Attempt ?? 0);
                // A later go at the run than this check was seen in: its result there is not the base's now.
                if (run.First().RunId is { } runId && goes.GetValueOrDefault(runId) is { } go && go.Attempt > last) states.Add(null);
                else states.AddRange(run.Where(c => (c.Attempt ?? 0) == last).Select(c => c.Status != PrCheckStatus.Completed ? null : c.Conclusion switch
                {
                    PrConclusion.Success => PrCheckState.Passed,
                    PrConclusion.Failure or PrConclusion.Error or PrConclusion.StartupFailure => PrCheckState.Failed,
                    _ => null,
                }));
            }
            results[group.Key] = states.Distinct().Count() == 1 ? states[0] : null;
        }
        return results;
    }

    private static PrTriage Work(PrTriageAsk? ask)
    {
        if (ask?.Decision is not { } d) return new("", false, []) { Problem = "No decision about the checks was handed over: nothing is sorted, and nothing is known of what failed." };
        var o = ask.Observation;
        var onBase = OnBase(ask.BaseChecks, d.Base);
        var annotationsWhole = (o?.Details ?? []).Any(x => x is { Source: PrDetail.Annotations, State: PrSourceState.Complete });
        var failures = new List<PrFailureFact>();
        PrFailureFact Of(PrCheckFact c)
        {
            var evidence = new SortedSet<string>(StringComparer.Ordinal);
            // The delivery it is of: the one that stands; or, where several stand, the one of them that failed, when it is one.
            var one = c.Standing;
            if (one == null && c.State == PrCheckState.Mixed)
            {
                var latest = c.Deliveries.Where(x => x != null && x.Commit == d.Head).GroupBy(x => x.RunId ?? "\n" + x.Id, StringComparer.Ordinal).SelectMany(g => g.Where(x => (x.Attempt ?? 0) == g.Max(e => e.Attempt ?? 0))).Where(x => Failed(x.Conclusion)).ToList();
                if (latest.Count == 1) one = latest[0];
            }

            // ---- GitHub's own word for how it ended
            if (c.State == PrCheckState.Cancelled) evidence.Add(PrTriageEvidence.ConclusionCancelled);
            if (c.State == PrCheckState.TimedOut) evidence.Add(PrTriageEvidence.ConclusionTimedOut);
            if (c.State == PrCheckState.ActionRequired) evidence.Add(PrTriageEvidence.ConclusionActionRequired);
            if (c.State == PrCheckState.Unknown) evidence.Add(PrTriageEvidence.ConclusionUnknown);

            // GitHub's word that the run could not be started, of the run or of the check itself.
            var unstarted = c.RunConclusion == StartupFailure || one?.Conclusion == StartupFailure;
            if (unstarted) evidence.Add(PrTriageEvidence.RunStartupFailure);

            // ---- another go at the very same run against the same commit: the same inputs, both ways. Another run that passed is another thing, and is only noted.
            // A job of the same name in the same go is neither: it is another job (a matrix that names two alike), and its pass says nothing of this one.
            var passed = c.Deliveries.Where(x => x != null && x.Commit == d.Head && x.Conclusion == PrConclusion.Success && x.Id != one?.Id).ToList();
            var bothWays = one?.RunId != null && passed.Any(x => x.RunId == one.RunId && (x.Attempt ?? 0) != (one.Attempt ?? 0));
            if (bothWays) evidence.Add(PrTriageEvidence.OtherAttemptPassed);
            if (passed.Any(x => one?.RunId == null || x.RunId != one.RunId)) evidence.Add(PrTriageEvidence.OtherRunPassed);

            // ---- the same check on the base
            var before = c.Tie == PrCheckTie.Unknown || c.Producer == null || c.NameDigest == null ? null : onBase.GetValueOrDefault(BaseKey(c.Source, c.Producer, c.Tie == PrCheckTie.Workflow ? c.WorkflowId : null, c.NameDigest));
            evidence.Add(before == PrCheckState.Failed ? PrTriageEvidence.BaseFailed : before == PrCheckState.Passed ? PrTriageEvidence.BasePassed : PrTriageEvidence.BaseUnknown);

            // ---- where what it annotated is, as a note only: an annotation is the job's own text, and decides nothing
            var notes = one == null ? [] : (o?.Annotations ?? []).Where(a => a != null && a.CheckRunId == one.Id).ToList();
            var bad = notes.Where(a => a.Level == "failure").ToList();
            var said = one == null ? null : (o?.CheckRuns ?? []).FirstOrDefault(r => r != null && r.Id == one.Id)?.Annotations;
            var setUp = annotationsWhole && said == notes.Count && bad.Count > 0 && bad.All(a => a.Path != null && a.Path.StartsWith(".github/", StringComparison.Ordinal));
            if (setUp) evidence.Add(PrTriageEvidence.AnnotationsInWorkflowFiles);

            // ---- the local check the person approved for it, and what a run of it found
            var profiles = (ask.Profiles ?? []).Where(p => p is { Id: not null, Check: not null } && c.NameDigest != null && PrCheck.DigestOfName(p.Check) == c.NameDigest && (p.Producer == null || p.Producer == c.Producer)).Select(p => p.Id).Distinct(StringComparer.Ordinal).ToList();
            var profile = profiles.Count == 1 ? profiles[0] : null;
            if (profiles.Count == 0) evidence.Add(PrTriageEvidence.NoProfile);
            if (profiles.Count > 1) evidence.Add(PrTriageEvidence.AmbiguousProfile);
            var ran = (ask.Reproductions ?? []).Where(r => r != null && r.Check == c.Key).ToList();
            var mine = ran.Where(r => profile != null && r.Profile == profile && d.Head != null && r.Head == d.Head && r.Base == d.Base).ToList();
            if (mine.Count < ran.Count) evidence.Add(PrTriageEvidence.ReproductionStale);
            string? local = null;
            var reproduced = false;
            if (mine.Count > 0)
            {
                var outcomes = mine.SelectMany(r => new[] { r.OnHead, r.OnBase, r.OnCombined }).ToList();
                var same = mine.Select(r => (r.OnHead, r.OnBase, r.OnCombined)).Distinct().Count() == 1;
                var (onHead, control, combined) = (mine[0].OnHead, mine[0].OnBase, mine[0].OnCombined);
                if (!same || outcomes.Contains(PrLocalOutcome.Flaky))
                {
                    evidence.Add(PrTriageEvidence.LocalFlaky);
                    local = PrFailureKind.Flaky;
                }
                else if (outcomes.Contains(PrLocalOutcome.Unavailable)) evidence.Add(PrTriageEvidence.ToolUnavailable);
                else if (onHead == PrLocalOutcome.Failed && control == PrLocalOutcome.Passed)
                {
                    evidence.Add(PrTriageEvidence.ReproducedOnHead);
                    evidence.Add(PrTriageEvidence.ControlPassed);
                    (local, reproduced) = (PrFailureKind.Product, true);
                }
                else if (onHead == PrLocalOutcome.Failed && control == PrLocalOutcome.Failed)
                {
                    evidence.Add(PrTriageEvidence.ReproducedOnHead);
                    evidence.Add(PrTriageEvidence.ControlFailed);
                    local = PrFailureKind.PreExisting;
                }
                else if (onHead == PrLocalOutcome.Passed && control == PrLocalOutcome.Passed && combined == PrLocalOutcome.Failed)
                {
                    evidence.Add(PrTriageEvidence.OnlyCombinedFails);
                    evidence.Add(PrTriageEvidence.ControlPassed);
                    (local, reproduced) = (PrFailureKind.Integration, true);
                }
                else
                {
                    evidence.Add(PrTriageEvidence.NotReproduced);
                    if (control == PrLocalOutcome.Failed) evidence.Add(PrTriageEvidence.ControlFailed);
                }
            }

            var (kind, why) = c.State is PrCheckState.Cancelled or PrCheckState.TimedOut ? (PrFailureKind.Environment, "GitHub says it was cancelled or timed out: it did not get to say anything of the change.")
                : unstarted ? (PrFailureKind.Configuration, "GitHub says the workflow run it is of could not be started: it is of how the checks are set up.")
                : local == PrFailureKind.Flaky ? (PrFailureKind.Flaky, "Local runs of the approved check on the same commits did not come out one way.")
                : local == PrFailureKind.Product ? (PrFailureKind.Product, "A local run of the approved check fails on this head and holds on the base: the change owes it." + (bothWays ? " Another go at the very same run on GitHub passed; what was run here, with its control, is gone by." : ""))
                : local == PrFailureKind.PreExisting ? (PrFailureKind.PreExisting, "A local run of the approved check fails on the base as well: it was failing before this change.")
                : local == PrFailureKind.Integration ? (PrFailureKind.Integration, "A local run of the approved check holds on this head and on the base, and fails on the two combined.")
                : before == PrCheckState.Failed ? (PrFailureKind.PreExisting, "The same check failed on the base's own commit: it was failing before this change.")
                : bothWays ? (PrFailureKind.Flaky, "Another go at the very same run against this very commit passed: it came out both ways.")
                : before == PrCheckState.Passed ? (PrFailureKind.Product, "The same check passed on the base's own commit and fails on this head. It has not been seen to fail in a local run here.")
                : (PrFailureKind.Unknown, "Nothing there is shows what kind of failure it is.");

            var hold = !d.Current ? PrRepairHold.NotCurrent
                : c.RequiredBy is not (PrRequiredBy.Host or PrRequiredBy.Project or PrRequiredBy.Both) ? PrRepairHold.NotRequired
                : one == null ? PrRepairHold.NoSingleCheck
                : kind is not (PrFailureKind.Product or PrFailureKind.Integration) ? PrRepairHold.Kind
                : profile == null ? PrRepairHold.NoProfile
                : !reproduced ? PrRepairHold.NotReproduced
                : null;
            var reference = one == null || !FactRules.Id(one.Id) ? null
                : new FeedbackRef(one.Source == PrCheckSource.CommitStatus ? FeedbackKind.Status : FeedbackKind.Check, one.Id, (one.Attempt ?? 0).ToString(CultureInfo.InvariantCulture) + ":" + (one.Conclusion ?? one.Status));
            // Of the delivery, by GitHub's own id for it, wherever there is one: the same however the check itself is known in this reading.
            var incident = Canonical.Digest("prFailure", reference != null
                ? new JsonObject { ["link"] = d.Link, ["head"] = d.Head, ["kind"] = reference.Kind, ["id"] = reference.Id, ["version"] = reference.Version }
                : new JsonObject { ["link"] = d.Link, ["head"] = d.Head, ["check"] = c.Key });
            IReadOnlyList<PrQuoted> excerpts =
            [
                .. notes.Where(a => a.Message != null).OrderBy(a => a.Path ?? "", StringComparer.Ordinal).ThenBy(a => a.StartLine ?? 0).ThenBy(a => a.Title ?? "", StringComparer.Ordinal).ThenBy(a => a.Message.Digest, StringComparer.Ordinal)
                    .Take(MaxExcerpts).Select(a => PrQuoted.Of(PrQuotedFrom.Annotation, (string.IsNullOrEmpty(a.Title) ? "" : a.Title + "\n") + a.Message.Text, a.Message.Digest, a.Message.Cut, FactRules.Path(a.Path) ? a.Path : null, a.StartLine)),
            ];
            return new(c.Key, c.Name, c.Producer, c.State, c.RequiredBy, kind, [.. evidence], why, hold == null, hold, profile, reference, incident, excerpts, one?.RunId, one?.Attempt, c.Tie ?? PrCheckTie.Unknown);
        }
        foreach (var c in (d.Checks ?? []).Where(c => c is { Key: not null, Name: not null, Deliveries: not null, State: not null } && Sorted(c, d.Head)))
        {
            // One check that can't be sorted, whatever the cause, is listed as that. The others are still sorted.
            try { failures.Add(Of(c)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { failures.Add(Unsorted(c, d)); }
        }
        // A run GitHub could not start left no job and no check: it is sorted from the run itself, as of how the checks are set up. Nothing is repaired for it here.
        foreach (var run in (d.Unstarted ?? []).Where(r => r is { RunId: not null } && !failures.Any(f => f.RunId == r.RunId)).GroupBy(r => r.RunId, StringComparer.Ordinal).Select(g => g.First()))
        {
            var key = Canonical.Digest("prCheck.unstartedRun", new JsonObject { ["run"] = run.RunId });
            failures.Add(new(key, GitHubJson.ShownName(run.Workflow, PrShown.MaxName - 1) is { Length: > 0 } workflow ? workflow : "(a workflow run)", "github-actions", PrCheckState.Failed, PrRequiredBy.Unknown, PrFailureKind.Configuration,
                [PrTriageEvidence.RunStartupFailure], "GitHub says this workflow run could not be started: none of its jobs ran. It is of how the checks are set up.", false, d.Current ? PrRepairHold.Kind : PrRepairHold.NotCurrent, null, null,
                Canonical.Digest("prFailure", new JsonObject { ["link"] = d.Link, ["head"] = d.Head, ["run"] = run.RunId, ["attempt"] = run.Attempt }), [], run.RunId, run.Attempt, PrCheckTie.Unknown));
        }
        return new(d.Binding ?? "", d.Current, [.. failures.OrderBy(f => f.Name, StringComparer.Ordinal).ThenBy(f => f.Producer ?? "", StringComparer.Ordinal).ThenBy(f => f.Check, StringComparer.Ordinal)]) { Draft = d.Draft };
    }
}
