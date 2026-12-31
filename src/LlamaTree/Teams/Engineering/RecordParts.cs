using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// The parts a run's record has had since format 4 (<see cref="EngineeringRecord"/>): each test as it stood on the
/// starting commit and on the result, the rules the result was held to, what isn't known, each thing the person
/// accepted by number, every go at every task, and the branch with the tree the reviews read. All of it is read off
/// the run as it is kept: nothing here runs anything, and nothing is worked out that the run doesn't hold.
/// </summary>
internal static class RecordParts
{
    /// <summary>The most tests listed by name for one step: the rest are counted, and the record says how many it leaves out.</summary>
    public const int MaxCases = 200;

    private static string State(TestNames names, TestCase test) =>
        names.Failed.ContainsKey(test) ? "failed" : names.Executed.ContainsKey(test) ? "passed" : names.Skipped.ContainsKey(test) ? "skipped" : "not there";

    private static JsonObject Totals(string commit, StepEvidence? s) => new()
    {
        ["commit"] = commit, ["ran"] = s?.Ran == true, ["exitCode"] = s?.ExitCode, ["tests"] = s?.Executed, ["passed"] = s?.Passed, ["failed"] = s?.Failed, ["skipped"] = s?.Skipped, ["knownBy"] = s?.Counted,
    };

    /// <summary>
    /// For each step of each set of checks: what its tests came to on the commit the run started from, and on the
    /// result (the latest go at it), and each test that stands differently in the two, by name. Where either side is
    /// known by number only, or its list is no longer kept, that is said and no test is named: a number is not a list.
    /// Empty for a run with no result, or whose checks were never tried on the starting commit.
    /// </summary>
    public static JsonArray Cases(EngineeringRun run, Func<string, string?> output)
    {
        var cases = new JsonArray();
        if (EngineeringBoard.Result(run) is not { } result) return cases;
        foreach (var profile in run.Checks)
        {
            var before = run.Preflight?.Checks.LastOrDefault(p => p.ProfileId == profile.Id);
            var after = run.Evidence.LastOrDefault(e => e.ProfileId == profile.Id && e.CandidateCommit == result.Commit && e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) != true);
            if (before == null && after == null) continue;
            for (var i = 0; i < profile.Steps.Count; i++)
            {
                if (!profile.Steps[i].Tests) continue;
                var (was, now) = (before?.Steps is { } b && i < b.Count ? b[i] : null, after?.Steps is { } a && i < a.Count ? a[i] : null);
                TestNames? Names(StepEvidence? s) => s?.NamesRef != null && output(s.NamesRef) is { } kept && TestCount.Parse(kept) is var names && names.Differs(s.Executed, s.Skipped) == null ? names : null;
                var (wasNames, nowNames) = (Names(was), Names(now));
                var one = new JsonObject
                {
                    ["checks"] = profile.Id, ["step"] = i, ["command"] = EngineeringBoard.Line(profile.Steps[i]),
                    ["before"] = Totals(run.BaseCommit, was), ["after"] = Totals(result.Commit, now), ["byName"] = wasNames != null && nowNames != null,
                };
                if (wasNames != null && nowNames != null)
                {
                    var all = wasNames.Executed.Keys.Concat(wasNames.Skipped.Keys).Concat(nowNames.Executed.Keys).Concat(nowNames.Skipped.Keys).Distinct().OrderBy(t => t.Display, StringComparer.Ordinal).ToList();
                    var changed = all.Select(t => (Test: t, Was: State(wasNames, t), Now: State(nowNames, t))).Where(c => c.Was != c.Now).ToList();
                    one["changed"] = new JsonArray([.. changed.Take(MaxCases).Select(c => (JsonNode)new JsonObject { ["test"] = c.Test.Display, ["before"] = c.Was, ["after"] = c.Now })]);
                    (one["changedInAll"], one["same"]) = (changed.Count, all.Count - changed.Count);
                }
                else
                    one["why"] = was == null ? "This step wasn't tried on the commit the run started from, or what it did there wasn't kept: there is no before to set beside the after."
                        : now == null ? "What this step did on the result wasn't kept: there is no after to set beside the before."
                        : "On one side or both its tests are known by number only, or the list of them is no longer kept whole: how many is given, and which can't be.";
                cases.Add(one);
            }
        }
        return cases;
    }

    /// <summary>The rules the result was held to, as they were in force for this run: the same for everything it shows.</summary>
    public static JsonObject Policy(EngineeringRun run) => new()
    {
        ["rules"] = CheckPolicy.Version,
        ["verifiedMeans"] = "A result is short of verified unless every required check passed on its exact tree (each step that runs tests seen to run them, none gone that ran on the starting commit, and seen to test the copy it was given), every review asked for found nothing in that very commit, any examples given for the run show what was asked, and nothing was accepted as it is.",
        ["reviewAsked"] = run.Roles.Any(r => r.Reviews), ["independentReview"] = run.Limits.IndependentReview,
        ["examples"] = run.Acceptance.LastOrDefault() is { } kept ? new JsonObject { ["version"] = kept.Version, ["kind"] = kept.Kind, ["identity"] = kept.Identity } : null,
        ["mode"] = RunMode.Of(run.Limits.Mode), ["mendingsAllowed"] = run.Limits.FixRounds, ["planChangesAllowed"] = run.Limits.Replans, ["givenOutAgainAllowed"] = run.Limits.Retries,
        ["taskMinutes"] = run.Limits.TaskMinutes, ["atOnce"] = run.Limits.MaxActive, ["diagnosticGoes"] = run.Limits.DiagnosticGoes,
        ["constraints"] = new JsonArray([.. run.Constraints.Select(c => (JsonNode)c)]),
        ["checks"] = new JsonArray([.. run.Checks.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["version"] = c.Version, ["mustRunTests"] = c.RequireTests, ["steps"] = c.Steps.Count })]),
        // Where each command ran and with what, which is the same for every go there was.
        ["access"] = CheckAccess.Text,
    };

    /// <summary>
    /// Everything the record can't say for want of evidence, a line each with what it is about: never left for a
    /// reader to notice by its absence. An empty list means nothing was found missing, which is not the same as
    /// everything being shown: what was shown is the decision's to say.
    /// </summary>
    public static JsonArray Missing(EngineeringRun run, ResultDecision decision, Func<string, string?> output)
    {
        var missing = new List<(string About, string What)>();
        if (EngineeringBoard.Result(run) == null) missing.Add(("the result", "The run has no result: nothing was checked or reviewed as one."));
        if (!run.Roles.Any(r => r.Reviews)) missing.Add(("reviews", "No review was asked for: nobody but its writers has read the result."));
        foreach (var r in decision.Review)
        {
            if (r.State is ReviewFact.Pending or ReviewFact.Stale) missing.Add(("reviews", $"A review is {ResultDecision.ReviewText(r.State)}, so nothing it says is of the result as it is."));
            if (r.State is ReviewFact.GuardMissing or ReviewFact.GuardWaived) missing.Add(("reviews", "A review was made by a session started without the guard its role requires: it found nothing, and wasn't held to reading."));
        }
        if (run.Acceptance.Count == 0) missing.Add(("what was asked", "No examples were given for the run: only the project's own checks say what the result does."));
        else if (!AcceptanceRules.Shown(decision.Behaviour)) missing.Add(("what was asked", $"The examples given for the run don't show that the result does what was asked ({decision.BehaviourText}){(decision.BehaviourWhy != null ? ": " + decision.BehaviourWhy : ".")}"));
        foreach (var p in run.Preflight?.Checks ?? [])
            if (p.Unavailable != null) missing.Add(("the starting commit", $"The checks \"{p.ProfileId}\" couldn't be tried on the commit the run started from: {p.Unavailable}"));
        if (run.Preflight == null && run.Evidence.Count > 0) missing.Add(("the starting commit", "What the checks came to on the commit the run started from isn't kept."));
        foreach (var e in run.Evidence)
        {
            var go = $"the go {e.EvidenceId} at the checks";
            var state = EngineeringLogs.StateOf(e.LogRef, output);
            if (state == EngineeringLogs.Expired) missing.Add((go, "What it printed is no longer kept."));
            else if (state == EngineeringLogs.CutShort) missing.Add((go, "What it printed was cut short when it was kept."));
            else if (e.LogRef == null) missing.Add((go, "What it printed was never kept."));
            if (e.Steps == null) missing.Add((go, "What each step did wasn't recorded."));
            if (EngineeringBoard.Earlier(run, e)) missing.Add((go, EngineeringBoard.EarlierNote));
            if (e.CountOnly == true) missing.Add((go, "Its tests are known by number only, not by name: the same number could be other tests."));
            if (e.ProbesSkipped != null) missing.Add((go, e.ProbesSkipped));
            foreach (var s in e.Steps ?? [])
            {
                if (s.Problem != null) missing.Add((go, $"`{s.Command}`: {s.Problem}"));
                if (s.Truncated || s.Clipped) missing.Add((go, $"`{s.Command}` printed more than is kept."));
                if (s.Tests && s.Ran && s.Origin is { } origin && OriginRules.Grade(origin) != OriginGrade.Strict && e.Outcome == CheckOutcome.Passed)
                    missing.Add((go, $"`{s.Command}`: where its tests took their code from is graded \"{OriginRules.Grade(origin)}\", which is less than observed. {origin.Loaded.Why}"));
            }
        }
        foreach (var l in run.Landings.Where(l => l.Takeable && EngineeringCombined.Combination(l) && l.Reviewed != true))
            missing.Add(($"the check against the branch {l.Id}", "What it combined was checked, and reviewed by nobody as a whole."));
        foreach (var gap in EngineeringBoard.Summary(run, run.EndedAt ?? run.StartedAt ?? DateTime.UnixEpoch)["cannotTell"]?.AsArray() ?? [])
            missing.Add(("the numbers", gap!.GetValue<string>()));
        return new JsonArray([.. missing.Distinct().Select(m => (JsonNode)new JsonObject { ["about"] = m.About, ["what"] = m.What })]);
    }

    /// <summary>
    /// Everything the person accepted as it is, numbered in the order it was decided: what no longer stands with when
    /// and why it stopped, then what the result was accepted with. Each says what exactly it was given for, as the
    /// person was shown it. A number is never used twice, so "approval 2" names one decision for good.
    /// </summary>
    public static JsonArray Approvals(EngineeringRun run)
    {
        var all = run.SupersededDecisions.Select(d => (d.At, Json: new JsonObject
            {
                ["state"] = "superseded", ["what"] = d.What, ["reason"] = d.Reason, ["for"] = d.For?.ToJson(), ["at"] = d.At?.ToString("o"), ["supersededAt"] = d.SupersededAt.ToString("o"), ["why"] = d.Why,
            }))
            .Concat(run.Tasks.Where(t => t.Exception != null).Select(t => (At: t.ExceptionAt, Json: new JsonObject
            {
                ["state"] = "stands", ["what"] = t.Title, ["reason"] = t.Exception, ["for"] = t.ExceptionFor?.ToJson(), ["at"] = t.ExceptionAt?.ToString("o"),
            })))
            // What no longer stands was decided before what does; within each, by when, and one with no time noted first.
            .OrderBy(a => a.Json["state"]!.GetValue<string>() == "stands").ThenBy(a => a.At ?? DateTime.MinValue).ToList();
        for (var i = 0; i < all.Count; i++) all[i].Json["version"] = i + 1;
        return new JsonArray([.. all.Select(a => (JsonNode)a.Json)]);
    }

    /// <summary>Every go at every task, in the order they were given out: who had it, from which commit, what was handed in and what became of it.</summary>
    public static JsonArray Attempts(EngineeringRun run) => new([.. run.Attempts.OrderBy(a => a.ReservedAt).Select(a =>
    {
        var task = run.TaskOf(a.TaskId);
        var role = run.Role(a.RoleId ?? "");
        return (JsonNode)new JsonObject
        {
            ["attempt"] = a.AttemptId, ["task"] = task?.Title, ["kind"] = task?.Kind, ["number"] = a.Number, ["current"] = task?.CurrentAttemptId == a.AttemptId,
            ["by"] = a.WorkerId == EngineeringScheduler.Host ? "LlamaTree" : role?.Title ?? a.RoleId, ["agent"] = a.WorkerId == EngineeringScheduler.Host ? null : a.Launch?.Provider ?? role?.Command,
            ["status"] = a.Status, ["startedFrom"] = a.StartCommit, ["handedIn"] = a.OutputCommit, ["verdict"] = a.Verdict, ["summary"] = a.Summary is { } said ? EngineeringBoard.Clip(said, 600) : null,
            ["givenOutAt"] = a.ReservedAt.ToString("o"), ["startedAt"] = a.StartedAt?.ToString("o"), ["handedInAt"] = a.SubmittedAt?.ToString("o"), ["endedAt"] = a.EndedAt?.ToString("o"), ["overdue"] = a.Overdue,
        };
    })]);

    /// <summary>
    /// The branch the result would be taken onto, as it was last looked at, and the tree the reviews read. The reviews
    /// of a run read the result's own commit; what would land on a branch that moved is another tree, and is said to
    /// be reviewed only where a review of that very commit found nothing.
    /// </summary>
    public static JsonObject Target(EngineeringRun run, ResultDecision decision, LandingOffer? offer)
    {
        var last = run.Landings.LastOrDefault();
        var (commit, tree) = EngineeringBoard.Result(run) is { } made ? (made.Commit, made.Tree) : ((string?)null, (string?)null);
        var read = commit != null && decision.Review.Any(r => r.Reviewed == commit && r.State is ReviewFact.Clean or ReviewFact.Waived or ReviewFact.Findings);
        return new JsonObject
        {
            ["branch"] = last?.Branch, ["branchWasAt"] = last?.MovedTo ?? last?.Tip, ["branchTree"] = last?.MovedTo == null ? last?.TipTree : null, ["lookedAt"] = last?.At.ToString("o"),
            ["startedFrom"] = run.BaseCommit,
            ["result"] = commit, ["resultTree"] = tree,
            // The commit and tree the run's reviews were given. Null when no review of the result as it is has come in.
            ["reviewed"] = read ? commit : null, ["reviewedTree"] = read ? tree : null,
            ["reviews"] = new JsonArray([.. decision.Review.Select(r => (JsonNode)new JsonObject { ["of"] = r.Reviewed, ["state"] = r.State })]),
            // What would land, where that is another commit than the result, and whether anybody read it as a whole.
            ["wouldLand"] = offer is { Current: true, Latest: { } latest } ? latest.Commit : null, ["wouldLandTree"] = offer is { Current: true, Latest: { } l2 } ? l2.Tree : null,
            ["wouldLandReviewed"] = offer is { Current: true, Latest: { } l3 } ? l3.Reviewed == true || (l3.Commit == commit && read) : null,
            ["text"] = last == null ? "The result was never checked against a branch: where it would be taken onto wasn't looked at."
                : $"The branch {(last.Branch is { } b ? $"\"{b}\" " : "")}was at {Short(last.MovedTo ?? last.Tip)} when it was last looked at ({last.At:o}).",
        };
    }

    /// <summary>
    /// What each scenario of the running application came to, for a record (kept under <see cref="AppEvidenceRecord.Member"/>):
    /// the judge's state and reasons, each go with what it saw as it is shown, where it came from, and what is kept of
    /// it by id and digest with whether it is still there. Never a path, and never a value as it was sent: see
    /// <see cref="AppEvidenceRecord"/>, which makes each summary and writes this part.
    /// </summary>
    public static JsonArray Evidence(IEnumerable<AppEvidenceSummary> summaries) => AppEvidenceRecord.Json(summaries);

    private static string Short(string? commit) => commit is { Length: > 0 } ? commit[..Math.Min(10, commit.Length)] : "no commit LlamaTree could read";

    /// <summary>The same parts for a person to read, added to the record's text. A record of an earlier format has none of them, and nothing is said for it.</summary>
    public static void Text(StringBuilder text, JsonObject record)
    {
        static string S(JsonNode? n) => n?.ToString() ?? "";
        if (record["cases"] is JsonArray cases)
        {
            text.Append("\n## Before and after, test by test\n\n");
            if (cases.Count == 0) text.Append("- There is no result whose tests could be set beside those of the starting commit.\n");
            foreach (var c in cases)
            {
                static string Side(JsonNode side) => side["ran"]?.GetValue<bool>() != true ? "not run" : side["tests"] == null ? $"ended with exit code {side["exitCode"]}, tests not known"
                    : $"{side["tests"]} tests ({side["passed"] ?? "?"} passed, {side["failed"] ?? "?"} failed{(side["skipped"] != null ? $", {side["skipped"]} skipped" : "")})";
                text.Append($"- `{S(c!["command"])}`: on the starting commit `{S(c["before"]!["commit"])}` {Side(c["before"]!)}; on the result `{S(c["after"]!["commit"])}` {Side(c["after"]!)}.\n");
                if (c["why"] != null) text.Append($"  - {S(c["why"])}\n");
                foreach (var t in c["changed"]?.AsArray() ?? []) text.Append($"  - {S(t!["test"])}: {S(t["before"])} before, {S(t["after"])} after\n");
                if (c["changed"] is JsonArray listed && c["changedInAll"]?.GetValue<int>() is { } inAll && inAll > listed.Count) text.Append($"  - and {inAll - listed.Count} more that changed, which this record doesn't list.\n");
                if (c["same"] != null) text.Append($"  - {S(c["same"])} stand the same in both.\n");
            }
        }
        if (record["policy"] is { } policy)
        {
            text.Append($"\n## The rules this run was held to\n\n- Rules version {S(policy["rules"])}. {S(policy["verifiedMeans"])}\n- {S(policy["access"])}\n"
                + $"- Reviews: {(policy["reviewAsked"]?.GetValue<bool>() == true ? "asked for" : "none asked for")}{(policy["independentReview"]?.GetValue<bool>() == true ? ", kept independent" : "")}. Examples: {(policy["examples"] is { } x ? $"version {S(x["version"])} ({S(x["kind"])})" : "none given")}.\n"
                + $"- Mode {S(policy["mode"])}; up to {S(policy["mendingsAllowed"])} goes at mending, {S(policy["planChangesAllowed"])} changes of plan, {S(policy["taskMinutes"])} minutes a task, {S(policy["atOnce"])} at once.\n");
            foreach (var c in policy["constraints"]?.AsArray() ?? []) text.Append($"- Constraint: {S(c)}\n");
        }
        // What the application tests came to: written from the record's own part and from nothing else, so the text and the JSON say the same.
        if (record[AppEvidenceRecord.Member] is JsonArray evidence) AppEvidenceRecord.Text(text, evidence);
        if (record["missingEvidence"] is JsonArray missing)
        {
            text.Append("\n## What this record can't say\n\n");
            if (missing.Count == 0) text.Append("- Nothing was found missing. That is not the same as everything being shown: what was shown is said above.\n");
            foreach (var m in missing) text.Append($"- Of {S(m!["about"])}: {S(m["what"])}\n");
        }
        if (record["blocks"] is JsonArray { Count: > 0 } blocks)
        {
            text.Append("\n## What stood in the way, and what there was to do\n\n");
            foreach (var line in RepositoryProfiles.Lines(blocks)) text.Append($"- {line}\n");
        }
        if (record["approvals"] is JsonArray { Count: > 0 } approvals)
        {
            text.Append("\n## What you accepted, by number\n\n");
            foreach (var a in approvals)
                text.Append($"- Approval {S(a!["version"])} ({(S(a["state"]) == "stands" ? "stands" : "no longer stands, since " + S(a["supersededAt"]))}): {S(a["what"])}: {S(a["reason"])}{(a["for"]?["candidate"] != null ? $" (for commit `{S(a["for"]!["candidate"])}`)" : "")}\n");
        }
        if (record["attempts"] is JsonArray { Count: > 0 } attempts)
        {
            text.Append("\n## Every go at every task\n\n");
            foreach (var a in attempts)
                text.Append($"- {S(a!["givenOutAt"])}: \"{S(a["task"])}\" ({S(a["kind"])}), go {S(a["number"])}, by {S(a["by"])}{(a["agent"] != null ? $" ({S(a["agent"])})" : "")}: {S(a["status"])}"
                    + $"{(a["startedFrom"] != null ? $", from `{S(a["startedFrom"])}`" : "")}{(a["handedIn"] != null ? $", handed in `{S(a["handedIn"])}`" : "")}{(a["verdict"] != null ? $", verdict {S(a["verdict"])}" : "")}.\n");
        }
        if (record["target"] is { } target)
        {
            text.Append($"\n## The branch, and what the reviews read\n\n- {S(target["text"])}\n");
            text.Append(target["reviewedTree"] != null ? $"- The run's reviews read commit `{S(target["reviewed"])}`, tree `{S(target["reviewedTree"])}`.\n" : "- No review of the result as it is has come in: no tree was read by a reviewer.\n");
            if (target["wouldLand"] != null && S(target["wouldLand"]) != S(target["result"]))
                text.Append($"- What would land is another commit, `{S(target["wouldLand"])}` (tree `{S(target["wouldLandTree"])}`): {(target["wouldLandReviewed"]?.GetValue<bool>() == true ? "a review of that very commit found nothing" : "checked, and reviewed by nobody as a whole")}.\n");
        }
    }
}

/// <summary>Where a check's commands run and with what: said before a run is started, and in its record, in the same words.</summary>
internal static class CheckAccess
{
    /// <summary>
    /// What every command of a check is given, as <see cref="CheckRunner"/> starts it. It is no sandbox, and says so:
    /// a command can do what the person's account can.
    /// </summary>
    public static string Text =>
        "Each command runs as you, directly (no shell reads the line), in a fresh copy of the commit's files in a temporary folder with no .git folder, removed afterwards; your folder, your index and your branches aren't used. "
        + "It can read and write whatever your account can, and reach the network: this is no sandbox. It is given this LlamaTree's environment without the variables agents' sign-ins live in ("
        + CheckRunner.WithheldText + "), nothing on its input, and is stopped with everything it started when its time is up.";
}
