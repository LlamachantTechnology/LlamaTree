using System.Globalization;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// What the checks of a linked pull request come to: one function of one reading (<see cref="PrSnapshot"/> and
/// <see cref="PrObservation"/>), of how current the watch says it is, and of the head and base that are asked about.
/// It asks GitHub nothing, has no clock but the time handed over, comes to the same for the same facts in whatever
/// order they are given, and throws nothing: what can't be read is a decision that says so.
/// <para>
/// A check is one thing with every delivery of it kept: a job is known by who made it, its workflow, what started
/// the workflow and its name, and a commit status by its context. Only what is reported against the head counts.
/// Of one workflow run the latest go stands; a later go that is queued or under way takes everything the go before
/// it came to with it (<see cref="PrCheckState.Rerunning"/>), and one that is over and reported nothing under a name
/// leaves that name with nothing current (<see cref="PrCheckState.OlderAttempt"/>). Where which of two results is
/// the later isn't known (two runs, two check runs of one app), they are both held: the same is that, any still to
/// end is pending, and anything else is <see cref="PrCheckState.Mixed"/>.
/// </para>
/// <para>
/// What is required comes from two lists that are never made one: GitHub's own requirements for the branch, where
/// they were read whole, and the project's own list, where it keeps one. Everything either names is required, and
/// both have to hold. Passing is said only when the reading is complete and current, both lists are known (or the
/// project keeps none), at least one thing is required, and every one of them passed in the sense of each list.
/// </para>
/// </summary>
internal static class PullRequestChecks
{
    /// <summary>The longest <see cref="PrChecksDecision.Why"/>, the longest note, the most notes, and the most names and the longest name put into a sentence.</summary>
    public const int MaxWhy = 1000, MaxNote = 500, MaxNotes = 30, MaxNames = 5, MaxName = 80;

    private const string Record = "prChecksDecision";

    /// <summary>
    /// The kinds of rule GitHub applies to a branch that this LlamaTree knows to ask for no check of their own. One
    /// that isn't here (required workflows, code scanning, a merge queue, required deployments, one made later) may
    /// ask for something that was not read: then nothing is said to pass.
    /// </summary>
    private static readonly HashSet<string> RulesWithoutChecks = new(StringComparer.Ordinal)
    {
        "creation", "update", "deletion", "required_linear_history", "required_signatures", "pull_request", "required_status_checks", "non_fast_forward", "commit_message_pattern",
        "commit_author_email_pattern", "committer_email_pattern", "branch_name_pattern", "tag_name_pattern", "file_path_restriction", "max_file_path_length", "file_extension_restriction", "max_file_size",
    };

    /// <summary>The states of something required, in the order they are gone by.</summary>
    private static readonly string[] Order =
    [
        PrCheckState.Failed, PrCheckState.TimedOut, PrCheckState.Cancelled, PrCheckState.ActionRequired, PrCheckState.Mixed, PrCheckState.WrongProducer, PrCheckState.ProducerUnknown, PrCheckState.OtherCommit,
        PrCheckState.OlderAttempt, PrCheckState.StaleOnHost, PrCheckState.Unknown, PrCheckState.Skipped, PrCheckState.Neutral, PrCheckState.Missing, PrCheckState.NotSeen, PrCheckState.Rerunning, PrCheckState.Pending,
    ];

    /// <summary>Ended, and not with a pass: known, and a no.</summary>
    private static bool Ended(string state) => state is PrCheckState.Failed or PrCheckState.TimedOut or PrCheckState.Cancelled or PrCheckState.ActionRequired;

    private static bool Waiting(string state) => state is PrCheckState.Pending or PrCheckState.Rerunning;

    // ---------------------------------------------------------------- what a decision is of

    /// <summary>What a decision of <paramref name="ask"/> is of: see <see cref="PrChecksDecision.Binding"/>. Never thrown from; what can't be read has a binding of its own.</summary>
    public static string BindingOf(PrChecksAsk ask)
    {
        try
        {
            var (s, o, rules) = (ask.Snapshot, ask.Observation, ask.Rules ?? new());
            var policy = o?.HostPolicy;
            return Canonical.Digest(Record, new JsonObject
            {
                ["link"] = s?.Link, ["head"] = s?.Head, ["base"] = s?.Base, ["snapshot"] = s?.Fingerprint,
                ["policy"] = policy == null ? null : new JsonObject
                {
                    ["protected"] = policy.Protected, ["strict"] = policy.Strict, ["approvals"] = policy.RequiredApprovals,
                    ["required"] = FactRules.Set(policy.RequiredChecks.Select(c => Canonical.Text(new JsonObject { ["context"] = c.Context, ["app"] = c.AppId, ["from"] = c.From })).Distinct(StringComparer.Ordinal)),
                    ["rules"] = FactRules.Set(policy.RuleTypes.Distinct(StringComparer.Ordinal)),
                },
                ["project"] = o?.ProjectExpectations?.Digest,
                ["rules"] = new JsonObject
                {
                    ["skipped"] = rules.SkippedSatisfiesHost, ["neutral"] = rules.NeutralSatisfiesHost, ["maxAge"] = rules.MaxAge?.Ticks.ToString(CultureInfo.InvariantCulture),
                },
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Canonical.Digest(Record + ".unreadable", null);
        }
    }

    /// <summary>
    /// Whether <paramref name="decision"/> can still be gone by for <paramref name="now"/>: it was of a reading to go
    /// by, <paramref name="now"/> is one too, and it is of the very same link, head, base, reading, requirements and
    /// rules. Anything that moved makes it stale: it is worked out again, never carried over.
    /// </summary>
    public static bool StillOf(PrChecksDecision decision, PrChecksAsk now) =>
        decision is { Current: true } && now != null && decision.Binding == BindingOf(now) && Decide(now).Current;

    // ---------------------------------------------------------------- deciding

    /// <summary>What the checks come to.</summary>
    public static PrChecksDecision Decide(PrChecksAsk ask)
    {
        try { return Work(ask); }
        // Nothing here is meant to throw. Whatever does was handed over in a shape nobody reads, and is said to be that.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Early(ask, PrChecksReason.SnapshotInvalid, HostedFact.Unknown, NextAction.Refresh, "What was handed over as the reading of the pull request is not of the shape that is read. Nothing is gone by.");
        }
    }

    private static PrChecksDecision Early(PrChecksAsk? ask, string reason, string state, string next, string why) =>
        new(state, reason, [reason], why, next, false, null, null, null, null, ask == null ? Canonical.Digest(Record + ".unreadable", null) : BindingOf(ask), PrSideState.Unknown, PrSideState.Unknown, [], [], [], []);

    /// <summary>A name of GitHub's, as it is put into a sentence.</summary>
    private static string Shown(string? name) => GitHubJson.Shown(name, MaxName) is { Length: > 0 } text ? text : "(no name)";

    private static string Names(IEnumerable<string> names)
    {
        var all = names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var shown = string.Join(", ", all.Take(MaxNames).Select(Shown));
        return all.Count > MaxNames ? $"{shown} and {(all.Count - MaxNames).ToString(CultureInfo.InvariantCulture)} more" : shown;
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 2]) ? max - 2 : max - 1)] + "…";

    private static string StateOf(string status, string? conclusion) => status switch
    {
        PrCheckStatus.Queued or PrCheckStatus.InProgress or PrCheckStatus.Waiting => PrCheckState.Pending,
        PrCheckStatus.Completed => conclusion switch
        {
            PrConclusion.Success => PrCheckState.Passed,
            PrConclusion.Failure or PrConclusion.Error => PrCheckState.Failed,
            PrConclusion.Neutral => PrCheckState.Neutral,
            PrConclusion.Cancelled => PrCheckState.Cancelled,
            PrConclusion.Skipped => PrCheckState.Skipped,
            PrConclusion.TimedOut => PrCheckState.TimedOut,
            PrConclusion.ActionRequired => PrCheckState.ActionRequired,
            PrConclusion.Stale => PrCheckState.StaleOnHost,
            _ => PrCheckState.Unknown,
        },
        _ => PrCheckState.Unknown,
    };

    /// <summary>What several results that stand together come to: the same is that; passed and still to end is still to end; anything else is mixed.</summary>
    private static string Together(IReadOnlyCollection<string> states)
    {
        var distinct = states.Distinct(StringComparer.Ordinal).ToList();
        return distinct.Count == 1 ? distinct[0]
            : distinct.All(s => s == PrCheckState.Passed || Waiting(s)) ? distinct.Contains(PrCheckState.Rerunning) ? PrCheckState.Rerunning : PrCheckState.Pending
            : PrCheckState.Mixed;
    }

    private static string? WhyOf(string state) => state switch
    {
        PrCheckState.Passed => null,
        PrCheckState.Failed => "It failed on this head.",
        PrCheckState.Pending => "It is still to end.",
        PrCheckState.Rerunning => "It is being gone at again: what the go before came to is history.",
        PrCheckState.Missing => "No check of that name is on this head.",
        PrCheckState.NotSeen => "No check of that name was among what was read, and not everything was read.",
        PrCheckState.Skipped => "GitHub says it was skipped. That is not a pass.",
        PrCheckState.Neutral => "GitHub says it ended neutral. That is not a pass.",
        PrCheckState.Cancelled => "It was cancelled.",
        PrCheckState.TimedOut => "It timed out.",
        PrCheckState.ActionRequired => "GitHub says it waits on someone to do something there.",
        PrCheckState.StaleOnHost => "GitHub gave it up as out of date.",
        PrCheckState.OtherCommit => "It is reported against another commit than this head.",
        PrCheckState.OlderAttempt => "Its result is of an earlier go at its run, and the later go reported nothing under this name.",
        PrCheckState.WrongProducer => "A check of that name is there, made by another app than the one required.",
        PrCheckState.ProducerUnknown => "A check of that name is there, and which app made it isn't known.",
        PrCheckState.Mixed => "Several results stand under it, and they are not the same.",
        _ => "GitHub says something of it that this LlamaTree doesn't know, or which of its results is the latest isn't known.",
    };

    private sealed record Sorted(PrCheckFact Fact, bool Failure);

    private sealed record Wanted(string Name, string? AppId, bool Host, bool Project);

    private static PrChecksDecision Work(PrChecksAsk? ask)
    {
        if (ask?.Snapshot is not { } s) return Early(ask, PrChecksReason.NoSnapshot, HostedFact.Unknown, NextAction.Refresh, "The pull request has not been read: nothing is known of its checks.");
        if (s.Problem != null) return Early(ask, PrChecksReason.SnapshotInvalid, HostedFact.Unknown, NextAction.Refresh, "What was read of the pull request is not a whole snapshot. Nothing is gone by.");
        var o = ask.Observation;
        if (o != null && (o.Pull?.Pull?.Head?.Sha != s.Head || o.Pull.Pull.Base?.Sha != s.Base))
            return Early(ask, PrChecksReason.ObservationMismatch, HostedFact.Unknown, NextAction.Refresh, "What was read beside the snapshot is of another head or base than the snapshot. Nothing is gone by.");
        var rules = ask.Rules ?? new();
        var head = s.Head;
        bool Whole(string source) => s.Sources.Any(x => x.Source == source && x.State == PrSourceState.Complete);

        // ---- each check as one thing
        var runs = (o?.CheckRuns ?? []).Where(r => r?.Id != null).GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var effective = (o?.Statuses ?? []).Where(x => x is { Id: not null, Effective: true }).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var goes = s.Attempts.Where(a => a.Commit == head).GroupBy(a => a.RunId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.MaxBy(a => a.Attempt)!, StringComparer.Ordinal);
        var named = s.Attempts.GroupBy(a => a.RunId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.MaxBy(a => a.Attempt)!, StringComparer.Ordinal);

        (string Key, string? Workflow, string? Event) Identity(PrCheck c)
        {
            if (c.Source == PrCheckSource.CommitStatus) return (Canonical.Digest("prCheck", new JsonObject { ["source"] = c.Source, ["name"] = c.Name }), null, null);
            var run = c.RunId != null ? named.GetValueOrDefault(c.RunId) : null;
            return (Canonical.Digest("prCheck", new JsonObject { ["source"] = c.Source, ["producer"] = c.Producer, ["workflow"] = run?.Workflow, ["event"] = run?.Event, ["name"] = c.Name }), run?.Workflow, run?.Event);
        }

        static PrCheckDelivery Delivery(PrCheck c) => new(c.Source, c.Id, c.Commit, c.Status, c.Conclusion, c.RunId, c.Attempt);

        var sorted = new List<Sorted>();
        foreach (var group in s.Checks.Select(c => (Check: c, Is: Identity(c))).GroupBy(x => x.Is.Key, StringComparer.Ordinal))
        {
            var deliveries = group.Select(x => x.Check).OrderBy(c => c.Attempt ?? 0).ThenBy(c => c.RunId ?? "", StringComparer.Ordinal).ThenBy(c => c.Id.Length).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
            var (first, identity) = (deliveries[0], group.First().Is);
            var atHead = deliveries.Where(c => c.Commit == head).ToList();
            var standing = new List<(string State, PrCheck? Check)>();
            if (first.Source == PrCheckSource.CommitStatus)
            {
                // GitHub keeps one latest status per context, and says which it is. Without its word, several that differ have no latest that is known.
                var latest = atHead.Where(c => effective.Contains(c.Id)).ToList();
                if (latest.Count == 1) standing.Add((StateOf(latest[0].Status, latest[0].Conclusion), latest[0]));
                else if (atHead.Count > 0 && atHead.All(c => c.Status == atHead[0].Status && c.Conclusion == atHead[0].Conclusion)) standing.Add((StateOf(atHead[0].Status, atHead[0].Conclusion), atHead[^1]));
                else if (atHead.Count > 0) standing.Add((PrCheckState.Unknown, null));
            }
            else
            {
                foreach (var run in atHead.GroupBy(c => c.RunId ?? "\n" + c.Id, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    var last = run.Max(c => c.Attempt ?? 0);
                    var go = run.First().RunId is { } runId ? goes.GetValueOrDefault(runId) : null;
                    // A later go at the run than any this check was seen in: what it came to before is not of now.
                    if (go != null && go.Attempt > last) standing.Add((go.Status == PrCheckStatus.Completed ? PrCheckState.OlderAttempt : PrCheckState.Rerunning, null));
                    else
                        foreach (var c in run.Where(c => (c.Attempt ?? 0) == last))
                        {
                            var state = StateOf(c.Status, c.Conclusion);
                            standing.Add((state == PrCheckState.Pending && run.Any(e => (e.Attempt ?? 0) < last) ? PrCheckState.Rerunning : state, c));
                        }
                }
            }
            var together = standing.Count == 0 ? PrCheckState.OtherCommit : Together([.. standing.Select(x => x.State)]);
            var one = standing.Count == 1 ? standing[0].Check : null;
            var apps = atHead.Select(c => runs.GetValueOrDefault(c.Id)?.AppId).Distinct(StringComparer.Ordinal).ToList();
            var producers = atHead.Select(c => c.Producer).Distinct(StringComparer.Ordinal).ToList();
            var failedBefore = (together == PrCheckState.Passed || Waiting(together)) && atHead.Any(c => !ReferenceEquals(c, one) && c.Conclusion is PrConclusion.Failure or PrConclusion.Error);
            sorted.Add(new(new(identity.Key, first.Source, one?.Producer ?? (producers.Count == 1 ? producers[0] : first.Source == PrCheckSource.CommitStatus ? GitHubAuthor.Unknown : first.Producer),
                first.Source == PrCheckSource.CheckRun && apps.Count == 1 ? apps[0] : null, first.Name, identity.Workflow, identity.Event, together, WhyOf(together), one == null ? null : Delivery(one), [.. deliveries.Select(Delivery)],
                failedBefore, PrRequiredBy.Unknown, atHead.Count > 0 ? head : null, null, identity.Event == "merge_group" ? PrCheckLinkage.MergeGroup : PrCheckLinkage.ReportedOnly),
                standing.Any(x => x.State == PrCheckState.Failed)));
        }
        sorted = [.. sorted.OrderBy(x => x.Fact.Name, StringComparer.Ordinal).ThenBy(x => x.Fact.Source, StringComparer.Ordinal).ThenBy(x => x.Fact.Producer, StringComparer.Ordinal)
            .ThenBy(x => x.Fact.Workflow ?? "", StringComparer.Ordinal).ThenBy(x => x.Fact.Event ?? "", StringComparer.Ordinal).ThenBy(x => x.Fact.Key, StringComparer.Ordinal)];

        // ---- the two lists of what is required, each for itself
        var policy = o?.HostPolicy;
        var hostKnown = Whole(PrSource.Policy) && policy is { Protected: not null, RequiredChecks: not null, RuleTypes: not null }
            && policy.RequiredChecks.All(c => c != null && !string.IsNullOrWhiteSpace(c.Context));
        var understood = hostKnown && policy!.RuleTypes!.All(t => t != null && RulesWithoutChecks.Contains(t));
        var hostWants = hostKnown ? policy!.RequiredChecks!.Select(c => (c.Context, c.AppId)).Distinct().ToList() : [];
        // The project's list is gone by only when it is the very one the snapshot was read against.
        var projectKept = s.ProjectList != null;
        var projectKnown = projectKept && o?.ProjectExpectations is { Checks: not null } list && list.Checks.All(n => !string.IsNullOrWhiteSpace(n)) && list.Digest == s.ProjectList;
        var projectWants = projectKnown ? o!.ProjectExpectations!.Checks.Distinct(StringComparer.Ordinal).ToList() : [];

        var wanted = hostWants.Select(h => new Wanted(h.Context, h.AppId, true, h.AppId == null && projectWants.Contains(h.Context, StringComparer.Ordinal)))
            .Concat(projectWants.Where(p => !hostWants.Contains((p, (string?)null))).Select(p => new Wanted(p, null, false, true)))
            .OrderBy(w => w.Name, StringComparer.Ordinal).ThenBy(w => w.AppId ?? "", StringComparer.Ordinal).ToList();
        var allSeen = Whole(PrSource.Checks) && Whole(PrSource.Statuses) && Whole(PrSource.Actions);
        var required = new List<(PrRequirementFact Fact, bool Failure, bool Host, bool Project)>();
        foreach (var w in wanted)
        {
            var candidates = sorted.Where(x => x.Fact.Name == w.Name).ToList();
            var held = w.AppId == null ? candidates : [.. candidates.Where(x => x.Fact.Source == PrCheckSource.CheckRun && x.Fact.AppId == w.AppId)];
            var other = candidates.Except(held).ToList();
            var state = held.Count > 0 ? Together([.. held.Select(x => x.Fact.State)])
                : other.Any(x => x.Fact.Source == PrCheckSource.CommitStatus || x.Fact.AppId == null) ? PrCheckState.ProducerUnknown
                : other.Count > 0 ? PrCheckState.WrongProducer
                : allSeen ? PrCheckState.Missing : PrCheckState.NotSeen;
            var by = w is { Host: true, Project: true } ? PrRequiredBy.Both : w.Host ? PrRequiredBy.Host : PrRequiredBy.Project;
            var let = w.Host && state is PrCheckState.Skipped or PrCheckState.Neutral;
            var holds = state == PrCheckState.Passed || by == PrRequiredBy.Host && (state == PrCheckState.Skipped && rules.SkippedSatisfiesHost || state == PrCheckState.Neutral && rules.NeutralSatisfiesHost);
            required.Add((new(w.Name, w.AppId, by, state, holds, let, [.. held.Select(x => x.Fact.Key)], [.. other.Select(x => x.Fact.Key)], WhyOf(state)), held.Any(x => x.Failure), w.Host, w.Project));
        }

        // Who holds the pull request to each check. With a list that isn't known, a check neither names is not known to be free.
        var bothKnown = hostKnown && understood && (projectKnown || !projectKept);
        var checks = sorted.Select(x =>
        {
            var host = required.Any(r => r.Host && r.Fact.Checks.Contains(x.Fact.Key));
            var project = required.Any(r => r.Project && r.Fact.Checks.Contains(x.Fact.Key));
            return x.Fact with { RequiredBy = host && project ? PrRequiredBy.Both : host ? PrRequiredBy.Host : project ? PrRequiredBy.Project : bothKnown ? PrRequiredBy.None : PrRequiredBy.Unknown };
        }).ToList();

        string Side(Func<(PrRequirementFact Fact, bool Failure, bool Host, bool Project), bool> of)
        {
            var mine = required.Where(of).ToList();
            return mine.Count == 0 ? PrSideState.NothingRequired
                : mine.Any(r => !r.Fact.Holds && (Ended(r.Fact.State) || r.Failure)) ? PrSideState.Failed
                : mine.Any(r => !r.Fact.Holds && !Waiting(r.Fact.State)) ? PrSideState.NotPassed
                : mine.Any(r => !r.Fact.Holds) ? PrSideState.Pending
                : PrSideState.Passed;
        }
        var hostSide = !hostKnown || !understood ? PrSideState.Unknown : Side(r => r.Host);
        var projectSide = !projectKept ? PrSideState.NotKept : !projectKnown ? PrSideState.Unknown : Side(r => r.Project);
        IReadOnlyList<string> disagreements = hostKnown && projectKnown
            ? [.. hostWants.Select(h => h.Context).Where(n => !projectWants.Contains(n, StringComparer.Ordinal)).Concat(projectWants.Where(p => hostWants.All(h => h.Context != p))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]
            : [];

        // ---- why it is not more, in the order that is gone by
        var reasons = new List<(string Code, string Why)>();
        void Because(string code, string why) => reasons.Add((code, why));
        if (s.Lifecycle == PrLifecycle.Merged) Because(PrChecksReason.Merged, "The pull request was merged: its checks are no longer watched.");
        else if (s.Lifecycle != PrLifecycle.Open) Because(PrChecksReason.Closed, "The pull request was closed: its checks are no longer watched.");
        if (ask.Freshness != PrFreshness.Current) Because(PrChecksReason.NotCurrent, "What is shown is the last reading, and it is not known to be how the pull request is now.");
        if (ask.Head != null && ask.Head != head) Because(PrChecksReason.HeadMoved, $"The reading is of the head {GitIds.Short(head)}, and what is asked about is another commit.");
        if (ask.Base != null && ask.Base != s.Base) Because(PrChecksReason.BaseMoved, $"The reading is of the base {GitIds.Short(s.Base)}, and what is asked about is another commit.");
        if (rules.MaxAge is { } maxAge)
        {
            var read = new DateTimeOffset(s.FetchedAt.Kind == DateTimeKind.Local ? s.FetchedAt.ToUniversalTime() : DateTime.SpecifyKind(s.FetchedAt, DateTimeKind.Utc));
            if (ask.Now is not { } now) Because(PrChecksReason.TooOld, "How old the reading is isn't known: no time was given to hold it against.");
            else if (now < read) Because(PrChecksReason.TooOld, "The reading is from after the time it is held against: the clock moved, and how old it is isn't known.");
            else if (now - read > maxAge) Because(PrChecksReason.TooOld, "The reading is older than is gone by.");
        }
        var current = reasons.Count == 0;

        var open = required.Where(r => !r.Fact.Holds).ToList();
        foreach (var state in Order)
        {
            var these = state == PrCheckState.Failed ? open.Where(r => r.Fact.State == state || r.Failure).ToList() : [.. open.Where(r => r.Fact.State == state)];
            if (these.Count == 0) continue;
            var names = Names(these.Select(r => r.Fact.Name));
            var many = these.Count > 1;
            Because(PrChecksReason.Required(state), state switch
            {
                PrCheckState.Failed => $"{(many ? "Required checks" : "A required check")} failed on this head: {names}.",
                PrCheckState.TimedOut => $"{(many ? "Required checks" : "A required check")} timed out: {names}.",
                PrCheckState.Cancelled => $"{(many ? "Required checks were" : "A required check was")} cancelled: {names}.",
                PrCheckState.ActionRequired => $"{(many ? "Required checks wait" : "A required check waits")} on someone to do something on GitHub: {names}.",
                PrCheckState.Mixed => $"Several results stand under a required name, and they are not the same: {names}.",
                PrCheckState.WrongProducer => $"What is required of one app is there only from another: {names}.",
                PrCheckState.ProducerUnknown => $"What is required of one app is there, and which app made it isn't known: {names}.",
                PrCheckState.OtherCommit => $"What is required is reported only against another commit than this head: {names}.",
                PrCheckState.OlderAttempt => $"What is required has a result only from an earlier go at its run: {names}.",
                PrCheckState.StaleOnHost => $"GitHub gave up as out of date: {names}.",
                PrCheckState.Unknown => $"What GitHub says of a required check isn't known here: {names}.",
                PrCheckState.Skipped => $"{(many ? "Required checks were" : "A required check was")} skipped, which is not a pass: {names}.",
                PrCheckState.Neutral => $"{(many ? "Required checks" : "A required check")} ended neutral, which is not a pass: {names}.",
                PrCheckState.Missing => $"{(many ? "Required checks are" : "A required check is")} not there on this head: {names}.",
                PrCheckState.NotSeen => $"{(many ? "Required checks were" : "A required check was")} not among what was read, and not everything was read: {names}.",
                PrCheckState.Rerunning => $"{(many ? "Required checks are" : "A required check is")} being gone at again: {names}.",
                _ => $"{(many ? "Required checks are" : "A required check is")} still to end: {names}.",
            });
        }
        if (s.Completeness != PrCompleteness.Complete)
            Because(PrChecksReason.SourceIncomplete, $"Not everything of the pull request was read ({string.Join(", ", PrSource.Observed.Where(x => !Whole(x)))}): what is missing could be a failure.");
        if (!hostKnown) Because(PrChecksReason.HostPolicyUnknown, "What GitHub itself requires of the branch was not read, so whether everything it requires passed isn't known.");
        else if (!understood) Because(PrChecksReason.RuleNotUnderstood, $"A rule applies to the branch that this LlamaTree doesn't know to ask for no check ({Names(policy!.RuleTypes!.Where(t => t == null || !RulesWithoutChecks.Contains(t)).Select(t => t ?? "(none)"))}).");
        if (projectKept && !projectKnown) Because(PrChecksReason.ProjectListMismatch, "The project's own list of expected checks is not at hand as it was when the pull request was read.");
        if (bothKnown && required.Count == 0) Because(PrChecksReason.NothingRequired, "Nothing is required of the pull request, by GitHub or by the project: nothing is said to have passed.");
        if (reasons.Count == 0) Because(PrChecksReason.AllRequiredPassed, $"Every required check passed on this head ({required.Count.ToString(CultureInfo.InvariantCulture)}).");

        var reason = reasons[0].Code;
        var failing = Order.Take(4).Select(PrChecksReason.Required).ToList();
        var state1 = reason is PrChecksReason.NotCurrent or PrChecksReason.HeadMoved or PrChecksReason.BaseMoved or PrChecksReason.TooOld ? HostedFact.Stale
            : failing.Contains(reason) ? HostedFact.Failing
            : reason == PrChecksReason.Required(PrCheckState.Rerunning) || reason == PrChecksReason.Required(PrCheckState.Pending) ? HostedFact.Pending
            : reason == PrChecksReason.AllRequiredPassed ? HostedFact.Passing
            : HostedFact.Unknown;
        var next = reason is PrChecksReason.Closed or PrChecksReason.Merged or PrChecksReason.AllRequiredPassed ? NextAction.None
            : state1 == HostedFact.Stale || reason == PrChecksReason.SourceIncomplete || reason == PrChecksReason.Required(PrCheckState.Missing) || reason == PrChecksReason.Required(PrCheckState.NotSeen) ? NextAction.Refresh
            : state1 == HostedFact.Pending ? NextAction.Wait
            : NextAction.Review;

        // ---- what a person should be told beside
        var notes = new List<string>();
        void Note(string text)
        {
            if (notes.Count < MaxNotes) notes.Add(Cut(text, MaxNote));
        }
        foreach (var (_, why) in reasons.Skip(1)) Note(why);
        var free = checks.Where(c => c.RequiredBy == PrRequiredBy.None && c.State != PrCheckState.Passed).ToList();
        if (free.Count > 0) Note($"Not required, and not passed: {Names(free.Select(c => c.Name))}.");
        var unsure = checks.Where(c => c.RequiredBy == PrRequiredBy.Unknown && c.State != PrCheckState.Passed).ToList();
        if (unsure.Count > 0) Note($"Not passed, and whether anything requires it isn't known: {Names(unsure.Select(c => c.Name))}.");
        var letThrough = required.Where(r => r.Fact.LetThroughByHost).ToList();
        if (letThrough.Count > 0) Note($"GitHub's documented rule counts a skipped or neutral required check as met. Here it is not a pass unless that rule is said to be gone by, and never for what the project expects: {Names(letThrough.Select(r => r.Fact.Name))}.");
        var again = checks.Where(c => c.FailedBefore).ToList();
        if (again.Count > 0) Note($"Failed on this very commit in another go: {Names(again.Select(c => c.Name))}. A later pass doesn't show why.");
        var aside = required.Where(r => r.Fact.Other.Count > 0).ToList();
        if (aside.Count > 0) Note($"A check of the required name is also there from an app that is not the one required, and is not gone by: {Names(aside.Select(r => r.Fact.Name))}.");
        if (disagreements.Count > 0) Note($"GitHub's requirements and the project's list don't name the same checks ({Names(disagreements)}). Everything either names is required.");
        if (hostKnown && policy!.Strict == true) Note("GitHub requires the branch to be up to date with its base before a merge. Whether it is isn't said here.");
        if ((o?.Suites ?? []).Any(x => x != null && x.Status != PrCheckStatus.Completed && x.LatestRuns is null or 0)) Note("GitHub has work queued for this head that hasn't shown as a check yet.");

        return new(state1, reason, [.. reasons.Select(r => r.Code)], Cut(reasons[0].Why, MaxWhy), next, current, s.Link, head, s.Base, s.Fingerprint, BindingOf(ask), hostSide, projectSide,
            [.. required.Select(r => r.Fact)], checks, disagreements, notes);
    }
}
