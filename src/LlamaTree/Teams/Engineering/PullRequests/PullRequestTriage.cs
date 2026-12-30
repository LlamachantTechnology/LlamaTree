using System.Globalization;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// What each check that did not pass is taken to be: one function of what the checks came to
/// (<see cref="PrChecksDecision"/>) and of what else there is to show it. It asks nobody anything, reads no log,
/// takes no meaning from any message, comes to the same for the same evidence in whatever order it is given, and
/// throws nothing. What nothing shows is <see cref="PrFailureKind.Unknown"/>.
/// <para>
/// In this order: a check GitHub says was cancelled or timed out did not get to say anything of the change
/// (environment). A local run of the approved check on this very head and base, with its control, says what it
/// found (the change owes it, it fails on the base too, only the two combined fail, or it came out both ways).
/// Another delivery of the same check against the same commit that passed makes it one that comes out both ways.
/// The same check's own result on the base's own commit, read whole, says it was failing before, or (when it passed
/// there) that the change owes it. Failures annotated only in workflow files are of how the checks are set up.
/// </para>
/// <para>
/// Whether a bounded repair may be planned is said beside each (<see cref="PrFailureFact.Eligible"/>): only for what
/// the change owes or the combination breaks, seen in a local run of exactly one approved check, of one delivery, in
/// a reading to go by. It is data for whoever plans one. Nothing here starts, retries or publishes anything.
/// </para>
/// </summary>
internal static class PullRequestTriage
{
    /// <summary>The most annotations quoted beside one failure.</summary>
    public const int MaxExcerpts = 5;

    public static PrTriage Sort(PrTriageAsk ask)
    {
        try { return Work(ask); }
        // Nothing here is meant to throw. What was handed over in a shape nobody reads sorts nothing, and allows nothing.
        catch (Exception ex) when (ex is not OutOfMemoryException) { return new(ask?.Decision?.Binding ?? "", false, []); }
    }

    private static bool Sorted(PrCheckFact c, string? head) =>
        c.State is PrCheckState.Failed or PrCheckState.Cancelled or PrCheckState.TimedOut or PrCheckState.ActionRequired
        || c.State == PrCheckState.Unknown && c.Standing is { Status: PrCheckStatus.Completed }
        || c.State == PrCheckState.Mixed && c.Deliveries.Any(x => x.Commit == head && x.Conclusion is PrConclusion.Failure or PrConclusion.Error or PrConclusion.Cancelled or PrConclusion.TimedOut or PrConclusion.ActionRequired);

    /// <summary>What a check is the same as on the base: where it came from, who made it, its workflow and its name. What started the workflow is another thing there ("push") and is left out.</summary>
    private static string BaseKey(string source, string producer, string? workflow, string name) => Canonical.Digest("prCheck.onBase", source == PrCheckSource.CommitStatus
        ? new JsonObject { ["source"] = source, ["name"] = name }
        : new JsonObject { ["source"] = source, ["producer"] = producer, ["workflow"] = workflow, ["name"] = name });

    /// <summary>What each check came to on the base's own commit: passed, failed, or null where that isn't one known result. Empty when the base's checks are not ones to go by.</summary>
    private static Dictionary<string, string?> OnBase(PrBaseChecks? onBase, string? @base)
    {
        var results = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (onBase is not { Whole: true, Checks: not null } || @base == null || onBase.Commit != @base || !GitIds.Full(@base)) return results;
        var goes = (onBase.Attempts ?? []).Where(a => a?.RunId != null && a.Commit == @base).GroupBy(a => a.RunId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.MaxBy(a => a.Attempt)!, StringComparer.Ordinal);
        foreach (var group in onBase.Checks.Where(c => c is { Source: not null, Producer: not null, Name: not null, Id: not null } && c.Commit == @base)
                     .GroupBy(c => BaseKey(c.Source, c.Producer, c.RunId != null ? goes.GetValueOrDefault(c.RunId)?.Workflow : null, c.Name), StringComparer.Ordinal))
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
                    PrConclusion.Failure or PrConclusion.Error => PrCheckState.Failed,
                    _ => null,
                }));
            }
            results[group.Key] = states.Distinct().Count() == 1 ? states[0] : null;
        }
        return results;
    }

    private static PrTriage Work(PrTriageAsk? ask)
    {
        if (ask?.Decision is not { } d) return new("", false, []);
        var o = ask.Observation;
        var onBase = OnBase(ask.BaseChecks, d.Base);
        var annotationsWhole = (o?.Details ?? []).Any(x => x is { Source: PrDetail.Annotations, State: PrSourceState.Complete });
        var failures = new List<PrFailureFact>();
        foreach (var c in (d.Checks ?? []).Where(c => c is { Key: not null, Name: not null, Deliveries: not null, State: not null } && Sorted(c, d.Head)))
        {
            var evidence = new SortedSet<string>(StringComparer.Ordinal);
            var one = c.Standing;

            // ---- GitHub's own word for how it ended
            if (c.State == PrCheckState.Cancelled) evidence.Add(PrTriageEvidence.ConclusionCancelled);
            if (c.State == PrCheckState.TimedOut) evidence.Add(PrTriageEvidence.ConclusionTimedOut);
            if (c.State == PrCheckState.ActionRequired) evidence.Add(PrTriageEvidence.ConclusionActionRequired);
            if (c.State == PrCheckState.Unknown) evidence.Add(PrTriageEvidence.ConclusionUnknown);

            // ---- another delivery of it against the same commit
            var bothWays = c.Deliveries.Any(x => x != null && x.Commit == d.Head && x.Conclusion == PrConclusion.Success);
            if (bothWays) evidence.Add(PrTriageEvidence.OtherAttemptPassed);

            // ---- the same check on the base
            var before = onBase.GetValueOrDefault(BaseKey(c.Source, c.Producer, c.Workflow, c.Name));
            evidence.Add(before == PrCheckState.Failed ? PrTriageEvidence.BaseFailed : before == PrCheckState.Passed ? PrTriageEvidence.BasePassed : PrTriageEvidence.BaseUnknown);

            // ---- where what it annotated is: only when every annotation it has was read
            var notes = one == null ? [] : (o?.Annotations ?? []).Where(a => a != null && a.CheckRunId == one.Id).ToList();
            var bad = notes.Where(a => a.Level == "failure").ToList();
            var said = one == null ? null : (o?.CheckRuns ?? []).FirstOrDefault(r => r != null && r.Id == one.Id)?.Annotations;
            var setUp = annotationsWhole && said == notes.Count && bad.Count > 0 && bad.All(a => a.Path != null && a.Path.StartsWith(".github/", StringComparison.Ordinal));
            if (setUp) evidence.Add(PrTriageEvidence.AnnotationsInWorkflowFiles);

            // ---- the local check the person approved for it, and what a run of it found
            var profiles = (ask.Profiles ?? []).Where(p => p is { Id: not null } && p.Check == c.Name && (p.Producer == null || p.Producer == c.Producer)).Select(p => p.Id).Distinct(StringComparer.Ordinal).ToList();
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
                : local == PrFailureKind.Flaky ? (PrFailureKind.Flaky, "Local runs of the approved check on the same commits did not come out one way.")
                : local == PrFailureKind.Product ? (PrFailureKind.Product, "A local run of the approved check fails on this head and holds on the base: the change owes it.")
                : local == PrFailureKind.PreExisting ? (PrFailureKind.PreExisting, "A local run of the approved check fails on the base as well: it was failing before this change.")
                : local == PrFailureKind.Integration ? (PrFailureKind.Integration, "A local run of the approved check holds on this head and on the base, and fails on the two combined.")
                : bothWays ? (PrFailureKind.Flaky, "Another delivery of the same check against this very commit passed: it came out both ways.")
                : before == PrCheckState.Failed ? (PrFailureKind.PreExisting, "The same check failed on the base's own commit: it was failing before this change.")
                : setUp ? (PrFailureKind.Configuration, "Every failure GitHub lists for it is in a workflow's own file: it is of how the checks are set up.")
                : before == PrCheckState.Passed ? (PrFailureKind.Product, "The same check passed on the base's own commit and fails on this head. It has not been seen to fail in a local run here.")
                : (PrFailureKind.Unknown, "Nothing there is shows what kind of failure it is.");

            var hold = !d.Current ? PrRepairHold.NotCurrent
                : one == null ? PrRepairHold.NoSingleCheck
                : kind is not (PrFailureKind.Product or PrFailureKind.Integration) ? PrRepairHold.Kind
                : profile == null ? PrRepairHold.NoProfile
                : !reproduced ? PrRepairHold.NotReproduced
                : null;
            var reference = one == null || !FactRules.Id(one.Id) ? null
                : new FeedbackRef(one.Source == PrCheckSource.CommitStatus ? FeedbackKind.Status : FeedbackKind.Check, one.Id, (one.Attempt ?? 0).ToString(CultureInfo.InvariantCulture) + ":" + (one.Conclusion ?? one.Status));
            var incident = Canonical.Digest("prFailure", new JsonObject { ["link"] = d.Link, ["head"] = d.Head, ["check"] = c.Key, ["id"] = reference?.Id, ["version"] = reference?.Version });
            IReadOnlyList<PrQuoted> excerpts =
            [
                .. notes.Where(a => a.Message != null).OrderBy(a => a.Path ?? "", StringComparer.Ordinal).ThenBy(a => a.StartLine ?? 0).ThenBy(a => a.Title ?? "", StringComparer.Ordinal).ThenBy(a => a.Message.Digest, StringComparer.Ordinal)
                    .Take(MaxExcerpts).Select(a => PrQuoted.Of(PrQuotedFrom.Annotation, (string.IsNullOrEmpty(a.Title) ? "" : a.Title + "\n") + a.Message.Text, a.Message.Digest, a.Message.Cut, FactRules.Path(a.Path) ? a.Path : null, a.StartLine)),
            ];
            failures.Add(new(c.Key, c.Name, c.Producer, c.State, c.RequiredBy, kind, [.. evidence], why, hold == null, hold, profile, reference, incident, excerpts));
        }
        return new(d.Binding ?? "", d.Current, [.. failures.OrderBy(f => f.Name, StringComparer.Ordinal).ThenBy(f => f.Producer ?? "", StringComparer.Ordinal).ThenBy(f => f.Check, StringComparer.Ordinal)]);
    }
}
