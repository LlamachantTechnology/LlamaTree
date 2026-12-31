using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// A run written down so that it can be checked again without LlamaTree: what it was asked, the commit it started
/// from, the result and the exact tree the checks ran on, each command of each check, each go at them with a digest of
/// what it printed, who reviewed and how they were held to reading, and everything the person accepted with their
/// reason and what exactly it was given for. What the result is said to be is the run's one decision
/// (<see cref="ResultDecision"/>), the same as the window and the lead's tools show: "verified" only when it was, and
/// each review as what it came to. Someone with the repository and this record can compare a branch's tree with it and run the same commands.
/// It says what LlamaTree saw; it is not signed, and proves nothing to someone who doesn't trust its author.
/// </summary>
internal static class EngineeringRecord
{
    // 3: what the result is said to be is the run's one decision, carried whole; "verified" is true only for that label.
    // 4: each test before and after, the rules in force, what is missing, each acceptance by number, every go at every
    //    task, the branch and the tree the reviews read, and each command in its parts. In a record of an earlier format
    //    none of these is there, which says nothing either way; in this one an empty list means none was found.
    public const int Format = 4;

    /// <summary>What every record says of itself, in data and in text: what it is, and what it isn't.</summary>
    public const string Observations = "These are observations LlamaTree made on one computer, of the commands and commits named here, at the times given. They are not a guarantee that the code is correct, that the checks test what matters, or that the same commands come to the same elsewhere. The record isn't signed.";

    /// <param name="output">What a go at the checks printed, by its reference; null when it's no longer kept.</param>
    /// <param name="sight">What is known of the run where it is shown and isn't in the run itself (see <see cref="RunSight"/>): what the record offers to take is what the window offers at that moment. Null: nothing.</param>
    public static JsonObject Build(EngineeringRun run, Func<string, string?> output, DateTime now, RunSight? sight = null, IEnumerable<ApplicationTests.AppEvidenceSummary>? applications = null)
    {
        var offer = EngineeringBoard.Offer(run, sight);
        var status = EngineeringScheduler.Status(run);
        var result = EngineeringBoard.Result(run);
        var decision = ResultDecision.Of(run);
        string? Digest(string? reference) => reference != null && output(reference) is { } text ? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))) : null;
        // Each time a file was broken on purpose, told apart: which try, which file in a copy of which commit, what the
        // checks came to and what each step did, and its own output by digest, with where that output stands
        // ("kept", "cut" short when it was kept, "expired" from the disk since, or "missing": never kept).
        JsonArray Tries(IReadOnlyList<EngineeringProbe> tries) => new([.. tries.Select(p => (JsonNode)new JsonObject
        {
            ["id"] = p.Id.Length > 0 ? p.Id : null, ["try"] = p.Number, ["of"] = tries.Count, ["file"] = p.File, ["commit"] = p.Commit, ["outcome"] = p.Outcome, ["at"] = p.At?.ToString("o"),
            ["output"] = Digest(p.LogRef), ["outputState"] = EngineeringLogs.StateOf(p.LogRef, output), ["stoppedBeforeAnyTest"] = p.BeforeTests, ["said"] = EngineeringLogs.ProbeText(p, tries.Count),
            ["steps"] = new JsonArray([.. p.Steps.Select(s => (JsonNode)new JsonObject { ["step"] = s.Step, ["check"] = s.CheckId, ["command"] = s.Command, ["ran"] = s.Ran, ["outcome"] = s.Outcome, ["noticed"] = s.Noticed, ["stoppedBeforeAnyTest"] = s.BeforeTests })]),
        })]);
        var record = new JsonObject
        {
            ["format"] = Format, ["madeBy"] = "LlamaTree engineering run", ["madeAt"] = now.ToString("o"),
            // Kept on this computer unless the person asks for a copy to share (RecordRedaction.Shared), which says so here.
            ["observations"] = Observations, ["shared"] = false,
            // A demonstration's record says it is one: scripted sessions, in a repository made for it. Null for every other run.
            ["demo"] = run.Demo,
            ["run"] = run.RunId, ["goal"] = run.Goal, ["status"] = RunStatus.Shown(status, decision.Label),
            // The run's state says when it was over; what its result was shown to be is the decision, and only that says verified.
            ["verified"] = decision.Label == ResultLabel.Verified,
            ["decision"] = decision.ToJson(),
            ["startedFrom"] = run.BaseCommit,
            // "take" is the one command there was when this was written (EngineeringBoard.Offer), for the commit "takes": the
            // result's own while it had never been checked against the branch, what the latest check came to after that.
            // Null with "takeWithheld" saying why when nothing was offered then.
            ["result"] = result is { } r ? new JsonObject { ["commit"] = r.Commit, ["tree"] = r.Tree, ["take"] = offer?.Command, ["takes"] = offer?.Commit, ["takeWithheld"] = offer?.Withheld } : null,
            ["accepted"] = new JsonArray([.. run.Tasks.Where(t => t.Exception != null).Select(t => (JsonNode)new JsonObject
            {
                // What exactly the reason was given for, as the person was shown it. Null where a run was kept before this was noted.
                ["what"] = t.Title, ["reason"] = t.Exception, ["for"] = t.ExceptionFor?.ToJson(), ["at"] = t.ExceptionAt?.ToString("o"),
            })]),
            // What the person accepted for a candidate that was then sent back or planned anew: what was decided then,
            // with what it was given for and when it stopped standing. None of it is what the result above was accepted with.
            ["acceptedEarlier"] = new JsonArray([.. run.SupersededDecisions.Select(d => (JsonNode)new JsonObject
            {
                ["what"] = d.What, ["reason"] = d.Reason, ["for"] = d.For?.ToJson(), ["at"] = d.At?.ToString("o"), ["supersededAt"] = d.SupersededAt.ToString("o"), ["why"] = d.Why,
            })]),
            ["checks"] = new JsonArray([.. run.Checks.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["name"] = c.Name, ["version"] = c.Version,
                ["commands"] = new JsonArray([.. c.Steps.Select(s => (JsonNode)new JsonObject
                {
                    ["id"] = s.Id, ["command"] = EngineeringBoard.Line(s),
                    // The command in its parts, as it was started: what a replay runs, with nothing read back out of a line.
                    ["executable"] = s.Executable, ["arguments"] = new JsonArray([.. s.Arguments.Select(a => (JsonNode)a)]), ["seconds"] = s.TimeoutSeconds, ["originModule"] = s.OriginModule,
                    ["mustRunTests"] = s.Tests, ["atLeast"] = s.Tests ? Math.Max(1, s.MinTests) : null, ["judged"] = EngineeringBoard.Judged(s),
                    ["report"] = s.Report, ["reportAt"] = s.ReportPath, ["reportFiles"] = s.ReportFiles, ["countPattern"] = s.CountPattern, ["namePattern"] = s.NamePattern, ["minutes"] = Math.Round(s.TimeoutSeconds / 60.0, 1),
                })]),
                ["cannotShare"] = new JsonArray([.. c.Resources.Select(r => (JsonNode)r)]),
            })]),
            ["goes"] = new JsonArray([.. run.Evidence.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.EvidenceId, ["checks"] = e.ProfileId, ["checksVersion"] = e.ProfileVersion, ["commit"] = e.CandidateCommit, ["tree"] = e.TreeId, ["outcome"] = e.Outcome,
                ["exitCode"] = e.ExitCode, ["tests"] = e.Tests, ["note"] = e.Note, ["machine"] = e.EnvironmentId, ["at"] = e.At.ToString("o"),
                ["for"] = e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) == true ? "what would land on a branch that had moved" : "the result",
                ["output"] = Digest(e.LogRef), ["outputState"] = EngineeringLogs.StateOf(e.LogRef, output),
                // What the verdict rests on. Null where a run was kept before this was noted: not known, which isn't the same as none.
                ["heldAgainst"] = e.BaselineId == null ? null : new JsonObject { ["commit"] = run.BaseCommit, ["checksTriedThere"] = e.BaselineId },
                ["earlierRules"] = EngineeringBoard.Earlier(run, e) ? EngineeringBoard.EarlierNote : null,
                ["comparedWith"] = e.BaselineCommit, ["why"] = e.Reasons == null ? null : new JsonArray([.. e.Reasons.Select(r => (JsonNode)r)]),
                ["missingTests"] = e.Missing == null ? null : new JsonArray([.. e.Missing.Select(m => (JsonNode)m)]), ["countOnly"] = e.CountOnly,
                ["brokenOnPurpose"] = e.Broke, ["stoppedBeforeAnyTest"] = e.NoticedBeforeTests, ["brokenOutput"] = Digest(e.BrokenLogRef),
                ["probes"] = Tries(EngineeringLogs.Probes(e)),
                // What the work changed of its own tests, as far as its diff shows. Null: the diff wasn't read.
                ["flags"] = EngineeringBehaviour.Flags(e),
                ["steps"] = e.Steps == null ? null : new JsonArray([.. e.Steps.Select((s, i) => (JsonNode)new JsonObject
                {
                    ["command"] = s.Command, ["mustRunTests"] = s.Tests, ["ran"] = s.Ran, ["exitCode"] = s.ExitCode, ["tests"] = s.Executed, ["passed"] = s.Passed, ["failed"] = s.Failed, ["skipped"] = s.Skipped,
                    ["namesTheStartingFolder"] = s.Mentioned, ["knownBy"] = s.Counted, ["names"] = Digest(s.NamesRef),
                    // The same list whatever order the runner wrote it in (a runner needn't keep one): what a replay compares.
                    ["namesInAnyOrder"] = s.NamesRef != null && output(s.NamesRef) is { } listed ? EngineeringReplay.Unordered(listed) : null, ["problem"] = s.Problem, ["testedElsewhere"] = s.Elsewhere,
                    // What the step came to, which its exit code alone doesn't say, and what limits what is known of it.
                    ["outcome"] = s.Outcome, ["conflict"] = s.Conflict, ["countOnlyWhy"] = s.CountOnlyWhy, ["clipped"] = s.Clipped, ["truncated"] = s.Truncated, ["said"] = EngineeringBoard.StepText(s),
                    ["noticedBrokenFile"] = e.NoticedSteps != null && i < e.NoticedSteps.Count ? e.NoticedSteps[i] : null,
                    // Where its tests took their code from: a grade, and four facts kept apart, each with what it rests on.
                    ["origin"] = EngineeringBoard.Origin(s.Origin),
                })]),
            })]),
            // The person's examples as they were kept, each version, and every time one was applied, with a digest of what the evaluator printed. Null for a run that kept none.
            ["acceptance"] = EngineeringBehaviour.Json(run, Digest),
            ["diagnoses"] = EngineeringIsolation.Json(run),
            ["beforeTheWork"] = new JsonArray([.. EngineeringBoard.Preflight(run).Select(p => (JsonNode)new JsonObject { ["checks"] = p.Checks, ["found"] = p.Text, ["asItShouldBe"] = p.Tone != "danger" })]),
            // The checks as they were tried before the work came in, each with its own output and every try with a file broken.
            ["beforeTheWorkGoes"] = new JsonArray([.. (run.Preflight?.Checks ?? []).Select(p => (JsonNode)new JsonObject
            {
                ["checks"] = p.ProfileId, ["checksVersion"] = p.ProfileVersion, ["commit"] = run.BaseCommit, ["tree"] = p.Tree, ["outcome"] = p.Outcome,
                ["output"] = Digest(p.LogRef), ["outputState"] = p.Unavailable != null ? null : EngineeringLogs.StateOf(p.LogRef, output), ["probes"] = Tries(EngineeringLogs.Probes(p, run.BaseCommit)),
            })]),
            ["reviews"] = new JsonArray([.. run.Tasks.Where(t => t.Kind == TaskKind.Review).Select(t =>
            {
                var a = run.Attempt(t.CurrentAttemptId);
                var role = run.Workers.FirstOrDefault(w => w.Id == a?.WorkerId) is { } w ? run.Role(w.RoleId) : run.Role(t.AllowedRoleIds.FirstOrDefault() ?? "");   // nobody has it yet: named by the role it is for, as the decision names it
                var stands = decision.Review.FirstOrDefault(r => r.TaskId == t.Id);
                return (JsonNode)new JsonObject
                {
                    ["reviewer"] = role?.Title ?? "Reviewer", ["agent"] = role?.Command, ["of"] = a?.StartCommit, ["verdict"] = a?.Verdict, ["status"] = t.Status,
                    // Where it stands for the result as it is (pending, clean, findings, waived, stale), and the commit it was given.
                    ["state"] = stands?.State, ["reviewed"] = stands?.Reviewed, ["waivedBecause"] = stands?.Reason,
                    ["startedSoItCouldntWrite"] = a == null || LaunchRecord.UncountedGo(t, a) ? null : a.Guard, ["folderComparedAfterwards"] = t.Status == WorkStatus.Accepted && a?.FolderUnchanged == true,
                    // What its role required of its session, what was asked and what the launch gave; a guard that is missing; another AI used than the role's own.
                    ["requiredGuardMissing"] = LaunchRecord.UncountedGo(t, a), ["guardMissingText"] = LaunchRecord.UncountedGo(t, a) ? LaunchRecord.UncountedText(a!.Launch) : null, ["fallback"] = a?.Launch?.FallbackText, ["launch"] = a?.Launch?.ToJson(),
                };
            })]),
            ["landings"] = new JsonArray([.. run.Landings.Select(l => (JsonNode)new JsonObject
            {
                // Each go at it, oldest first. Only the one that was current when this was written has a command; the others are what was looked at before.
                ["id"] = l.Id, ["state"] = l.Stands, ["current"] = offer != null && offer.Current && l == offer.Latest, ["planRevision"] = l.PlanRevision,
                ["branchWasAt"] = l.Tip, ["branchTree"] = l.TipTree, ["branch"] = l.Branch, ["commit"] = l.Commit, ["tree"] = l.Tree, ["outcome"] = l.Outcome, ["note"] = l.Note, ["at"] = l.At.ToString("o"),
                ["result"] = l.Result, ["resultTree"] = l.ResultTree,
                // What the reviews and the checks say of this very tree, from the reviews there were: a combination is checked on its own, and reviewed by nobody.
                // What it is called is said only of the one to take when this was written ("label"). What an earlier go, or one of
                // a run that was stopped, was called at the time is history under a name of its own ("wasCalled"), never a label.
                ["reviewed"] = l.Reviewed, ["reviews"] = l.Reviews, ["checks"] = l.Checks,
                ["label"] = offer != null && offer.Current && l == offer.Latest ? l.Label : null, ["wasCalled"] = offer != null && offer.Current && l == offer.Latest ? null : l.Label,
                ["notVerifiedWhy"] = l.NotVerifiedWhy, ["reviewScope"] = EngineeringBoard.LandingReviews(l),
                ["behaviour"] = l.Behaviour, ["behaviourWhy"] = l.BehaviourWhy,
                // Each review that was asked for of the combined commit itself, as it was given, and where that leaves it.
                ["combinedReview"] = l.Combined, ["combinedReviewWhy"] = l.CombinedWhy, ["combinedVerdict"] = l.CombinedVerdict, ["combinedSummary"] = l.CombinedSummary, ["movedTo"] = l.MovedTo,
                ["combinedReviews"] = new JsonArray([.. l.CombinedReviews.Select(r => (JsonNode)new JsonObject
                {
                    ["attempt"] = r.AttemptId, ["commit"] = r.Commit, ["tree"] = r.Tree, ["targetTip"] = r.TargetTip, ["freshSession"] = r.Fresh, ["finished"] = r.Finished,
                    ["verdict"] = run.Attempt(r.AttemptId)?.Verdict, ["summary"] = run.Attempt(r.AttemptId)?.Summary,
                })]),
                ["heldAgainst"] = new JsonArray([.. l.Compared.Select(c => (JsonNode)c)]), ["missingTests"] = new JsonArray([.. l.Missing.Select(m => (JsonNode)m)]),
                ["take"] = offer != null && offer.Current && l == offer.Latest ? offer.Command : null,
            })]),
            // What one task's owner asked another's and what was decided, each by the tasks' names in the run, oldest first.
            ["requests"] = EngineeringBoard.Requests(run.Decisions.Select(TaskDecisions.View)),
            ["independentReview"] = run.Limits.IndependentReview,
            // How many writers worked at once: the mode, what it came to when this was written and why, and each time that changed.
            ["mode"] = EngineeringBoard.Mode(run), ["launches"] = EngineeringBoard.Launches(run), ["budget"] = RunBudget.Json(run),
            ["numbers"] = EngineeringBoard.Summary(run, now),
            // Since format 4 (RecordParts): each test before and after, the rules in force, what is missing, each
            // acceptance by number, every go at every task, and the branch with the tree the reviews read.
            ["cases"] = RecordParts.Cases(run, output), ["policy"] = RecordParts.Policy(run), ["missingEvidence"] = RecordParts.Missing(run, decision, output),
            ["approvals"] = RecordParts.Approvals(run), ["attempts"] = RecordParts.Attempts(run), ["target"] = RecordParts.Target(run, decision, offer),
            // What stood between the result and its being verified and offered when this was written, each with why and what there was to do about it.
            ["blocks"] = RepositoryProfiles.Blocks(run, sight),
        };
        WorkflowDisplay.Add(record, run);
        if (record["workflows"] is JsonObject workflows && run.ApplicationChecks != null)
            workflows["profiles"] = new JsonArray([.. run.ApplicationChecks.HistoricalProfiles(run).Select(p => (JsonNode)p)]);
        if (applications != null || run.Applications != null)
            record[ApplicationTests.AppEvidenceRecord.Member] = RecordParts.Evidence(applications ?? EngineeringApplications.Summaries(run));
        return record;
    }

    /// <summary>
    /// Whether a branch whose tree is <paramref name="tree"/> holds files this record says were checked and passed: the
    /// result's own tree when its checks passed, or what the record offered to take when it was written (the landing
    /// marked current). Null when it does; else why not. A tree an earlier go at landing passed on, which the record
    /// doesn't offer any more (the branch moved, a later go failed, the run was stopped), is history and isn't held.
    /// </summary>
    public static string? Holds(JsonNode record, string tree)
    {
        // Checked and passed, which is less than verified: a result nobody was asked to review is held too, and its record says so.
        // A record written before the decision was carried says only whether the run was verified.
        var passed = record["decision"]?["checks"]?.GetValue<string>() is { } checks ? checks == CheckFact.Passed : record["verified"]?.GetValue<bool>() == true;
        var result = record["result"]?["tree"]?.GetValue<string>() == tree;
        if (passed && result) return null;
        var landings = (record["landings"]?.AsArray() ?? []).Where(l => l?["outcome"]?.GetValue<string>() == LandingOutcome.Passed && l["tree"]?.GetValue<string>() == tree).ToList();
        if (landings.Any(l => l!["current"]?.GetValue<bool>() == true)) return null;
        if (landings.Count > 0 && !result) return Historical;
        return !result ? "That tree isn't one this record says was checked and passed."
            : (record["accepted"]?.AsArray().Count ?? 0) > 0 || record["decision"] == null ? "That is the run's result, which was accepted as it is and not verified."
            : $"That is the run's result, and this record doesn't say its checks passed ({record["decision"]!["checksText"]}).";
    }

    public const string Historical = "That tree is one an earlier check against the branch passed on, and not what this record offers to take: it is history, not a recommendation.";

    /// <summary>The record for a person to read, with how to check a branch against it by hand.</summary>
    public static string Text(JsonObject record)
    {
        string S(JsonNode? n) => n?.ToString() ?? "";
        // Where what was printed stands, after its digest: never left to be taken for whole, or for there, when it isn't.
        string Output(JsonNode of, string what) => S(of["outputState"]) switch
        {
            EngineeringLogs.Expired => $" {what} is no longer kept.",
            EngineeringLogs.CutShort => $" Output {S(of["output"])}; it was cut short when it was kept, and the rest was never kept.",
            _ => of["output"] != null ? $" Output {S(of["output"])}." : "",
        };
        void Tries(StringBuilder to, JsonNode of)
        {
            foreach (var t in of["probes"]?.AsArray() ?? []) to.Append($"  - {S(t!["said"])}{Output(t, "Its output")}\n");
        }
        var text = new StringBuilder($"# Engineering run {S(record["run"])}\n\n{S(record["goal"])}\n\n");
        // What it is and isn't, before anything it says; and for a copy made to share, what was taken out of it.
        if (S(record["demo"]) is { Length: > 0 } demo) text.Append($"> **A demonstration.** {demo}\n\n");
        if (record["observations"] != null) text.Append($"> {S(record["observations"])}\n\n");
        if (record["shared"]?.GetValue<bool>() == true) text.Append($"> {S(record["redacted"]?["text"])}\n\n");
        // What it came to is the decision, in its own words: the run's state says only when it was over.
        if (record["decision"] is { } decision)
        {
            text.Append($"- **Came to:** {S(decision["text"])}\n- **Checks:** {S(decision["checksText"])}\n- **Reviews:** {S(decision["reviewsText"])}\n");
            foreach (var note in decision["notes"]?.AsArray() ?? []) text.Append($"  - {S(note)}\n");
        }
        else text.Append($"- **Came to:** {S(record["status"])}{(record["verified"]?.GetValue<bool>() == true ? "" : " (not verified)")}\n");
        text.Append($"- **Started from:** `{S(record["startedFrom"])}`\n");
        if (record["result"] is { } result)
            text.Append($"- **Result:** commit `{S(result["commit"])}`\n- **Files the checks ran on (tree):** `{S(result["tree"])}`\n"
                + (result["take"] != null ? $"- **To take it:** `{S(result["take"])}`{(result["takes"] != null && S(result["takes"]) != S(result["commit"]) ? " (the result combined with the branch as it had become: the check against the branch below that was the one to take)" : "")}\n" : result["takeWithheld"] != null ? $"- **To take it:** nothing was offered when this was written. {S(result["takeWithheld"])}\n" : ""));
        foreach (var a in record["accepted"]!.AsArray())
            text.Append($"- **Accepted as it is:** {S(a!["what"])}: {S(a["reason"])}"
                + (a["for"] is { } seen ? $" (accepted for commit `{S(seen["candidate"])}`{(seen["evidence"] != null ? $", the checks' results {S(seen["evidence"])}" : "")}{(seen["reviewAttempt"] != null ? $", the review {S(seen["reviewAttempt"])}" : "")}{(a["at"] != null ? ", at " + S(a["at"]) : "")})" : "") + "\n");
        foreach (var a in record["acceptedEarlier"]?.AsArray() ?? [])
            text.Append($"- **Accepted earlier, and no longer stands:** {S(a!["what"])}: {S(a["reason"])}"
                + (a["for"] is { } seen ? $" (accepted for commit `{S(seen["candidate"])}`{(seen["evidence"] != null ? $", the checks' results {S(seen["evidence"])}" : "")}{(seen["reviewAttempt"] != null ? $", the review {S(seen["reviewAttempt"])}" : "")}{(a["at"] != null ? ", at " + S(a["at"]) : "")})" : "")
                + $" Since {S(a["supersededAt"])} it is history, and nothing of the result above rests on it: {S(a["why"])}\n");
        text.Append("\n## To check a branch against this record\n\n1. `git rev-parse <branch>^{tree}` prints the branch's tree. It holds what was checked only if that is the tree above, or the tree of the check against the branch below that is marked as the one to take when this was written (what its checks and its reviews came to is said there). A tree an earlier check against the branch passed on is history, and not held.\n2. Run the commands below in a clean copy of that commit. They are what LlamaTree ran.\n\n## The checks\n\n");
        foreach (var c in record["checks"]!.AsArray())
            foreach (var s in c!["commands"]!.AsArray()) text.Append($"- `{S(s!["command"])}`{(s["mustRunTests"]?.GetValue<bool>() == true ? " (must show that tests ran)" : "")}{(s["judged"] != null ? ": " + S(s["judged"]) : "")}\n");
        text.Append("\n## Each go at them\n\n");
        foreach (var g in record["goes"]!.AsArray())
        {
            text.Append($"- {S(g!["at"])}: **{S(g["outcome"])}** on `{S(g["commit"])}` (tree `{S(g["tree"])}`), for {S(g["for"])}{(g["tests"] != null ? $", {S(g["tests"])} tests" : "")}. {S(g["note"])}{Output(g, "Its output")}\n");
            if (g["comparedWith"] != null) text.Append($"  - A failure was compared with `{S(g["comparedWith"])}`.\n");
            foreach (var why in g["why"]?.AsArray() ?? []) text.Append($"  - {S(why)}\n");
            // The files, then each try for itself; a record written before they were told apart has only the files' names.
            if (g["brokenOnPurpose"] != null) text.Append($"  - Broken on purpose in a copy, to see which steps notice: {S(g["brokenOnPurpose"])}.\n");
            Tries(text, g);
            if (g["heldAgainst"] != null) text.Append($"  - Held against the same checks on `{S(g["heldAgainst"]!["commit"])}`, the commit the run started from.\n");
            if (g["earlierRules"] != null) text.Append($"  - {S(g["earlierRules"])}\n");
            else if (g["steps"] == null) text.Append("  - What each step did wasn't recorded for this go: not known.\n");
            foreach (var step in g["steps"]?.AsArray() ?? []) if (step!["said"] != null) text.Append($"  - Step: {S(step["said"])}\n");
            foreach (var flag in g["flags"]?.AsArray() ?? []) text.Append($"  - Flagged, to look at: {S(flag!["text"])}\n");
        }
        if (record["diagnoses"] is JsonArray diagnoses)
        {
            text.Append("\n## Where a failure comes from\n\nA diagnosis each time, not a result: only the checks and the reviews of the mended result say whether it passes.\n\n");
            foreach (var d in diagnoses)
            {
                text.Append($"- {S(d!["line"])}\n");
                foreach (var g in d["tried"]!.AsArray())
                    text.Append($"  - {(g!["tasks"]!.AsArray().Count == 0 ? "The same tree once more" : string.Join(" + ", g["tasks"]!.AsArray().Select(t => S(t))))}: {S(g["result"])}{(g["why"] != null ? $" ({S(g["why"])})" : "")}{(g["log"] != null ? $", output {S(g["log"])}" : "")}\n");
            }
        }
        if (record["acceptance"] is { } kept)
        {
            text.Append($"\n## The examples given for the run\n\nVersion {S(kept["version"])} ({S(kept["identity"])}), for {S(kept["kindText"])}, run with `{S(kept["command"])}`.{(kept["said"] != null ? $" Of the result: {S(kept["stateText"])}. {S(kept["said"])}" : "")}{(kept["reportLine"] != null ? " " + S(kept["reportLine"]) : "")}\n\n");
            foreach (var x in kept["examples"]!.AsArray()) text.Append($"- \"{S(x!["name"])}\"{(S(x["expected"]).Length > 0 ? ": " + S(x["expected"]) : "")}\n");
            foreach (var f in kept["files"]!.AsArray()) text.Append($"- Kept file {S(f!["name"])}, sha256 {S(f["hash"])}\n");
            foreach (var earlier in kept["earlier"]!.AsArray()) text.Append($"- Earlier version {S(earlier!["version"])} ({S(earlier["identity"])}) stays kept, and nothing shown under it is counted.\n");
            foreach (var a in kept["applied"]!.AsArray()) text.Append($"- {S(a!["text"])}{(a["outputDigest"] != null ? $" Output {S(a["outputDigest"])}." : "")}\n");
            text.Append($"\n{S(kept["enforced"])}\n");
        }
        if (record["beforeTheWork"]!.AsArray().Count > 0) text.Append("\n## The checks, tried before the work came in\n\n");
        foreach (var p in record["beforeTheWork"]!.AsArray()) text.Append($"- {(p!["asItShouldBe"]!.GetValue<bool>() ? "" : "**Look at this.** ")}{S(p["found"])}\n");
        foreach (var p in record["beforeTheWorkGoes"]?.AsArray() ?? [])
        {
            if (p!["outputState"] != null) text.Append($"- {S(p["checks"])} on `{S(p["commit"])}`: **{S(p["outcome"])}**.{Output(p, "Its output")}\n");
            Tries(text, p);
        }
        text.Append("\n## Reviews\n\n");
        if (record["reviews"]!.AsArray().Count == 0) text.Append("- No review was requested: nobody but its writers has read the result.\n");
        foreach (var r in record["reviews"]!.AsArray())
            text.Append($"- {S(r!["reviewer"])} ({S(r["agent"])}): {(r["state"] != null ? ResultDecision.ReviewText(S(r["state"])) + (r["waivedBecause"] != null ? ", because: " + S(r["waivedBecause"]) : "") : r["verdict"] != null ? S(r["verdict"]) : S(r["status"]))}. {(r["startedSoItCouldntWrite"] != null ? "Started so that it couldn't change files. " : "")}{(r["folderComparedAfterwards"]!.GetValue<bool>() ? "Its folder was compared with what it was given afterwards, and was unchanged." : "")}{(r["guardMissingText"] != null ? " REQUIRED GUARD MISSING. " + S(r["guardMissingText"]) : "")}{(r["fallback"] != null ? " Fallback: " + S(r["fallback"]) : "")}\n");
        if (record["landings"]!.AsArray().Count > 0) text.Append("\n## Against the branch as it had become\n\n");
        foreach (var l in record["landings"]!.AsArray())
        {
            var stood = l!["state"] == null ? "" : l["current"]?.GetValue<bool>() == true ? " (the one to take when this was written)"
                : S(l["state"]) == EngineeringLanding.Pending ? " (begun, and not finished)" : S(l["state"]) == EngineeringLanding.Failed ? " (came to nothing)" : " (an earlier look, not what to take)";
            text.Append($"- {S(l["at"])}: branch at `{S(l["branchWasAt"])}`: **{S(l["outcome"])}**{stood}{(l["commit"] != null ? $", commit `{S(l["commit"])}` (tree `{S(l["tree"])}`)" : "")}. {S(l["note"])}\n");
            if (l["label"] != null) text.Append($"  - Called {S(l["label"])}.\n");
            else if (l["wasCalled"] != null) text.Append($"  - It was called {S(l["wasCalled"])} at the time, which says nothing of what to take now.\n");
            if (l["reviewScope"] != null) text.Append($"  - Reviews: {S(l["reviewScope"])}.\n");
            if (l["behaviour"] != null) text.Append($"  - The examples given for the run: {EngineeringBehaviour.StateText(S(l["behaviour"]))}. {S(l["behaviourWhy"])}\n");
            foreach (var held in l["heldAgainst"]?.AsArray() ?? []) text.Append($"  - {S(held)}\n");
            if (l["take"] != null) text.Append($"  - To take it: `{S(l["take"])}`, then `git rev-parse HEAD` must print that commit{(l["tree"] != null ? " and `git rev-parse HEAD^{tree}` that tree" : "")}.\n");
        }
        if ((record["requests"]?.AsArray().Count ?? 0) > 0) text.Append("\n## Asked between tasks\n\n");
        foreach (var q in record["requests"]?.AsArray() ?? [])
            text.Append($"- \"{S(q!["from"])}\" asked \"{S(q["to"])}\" ({S(q["stateText"])}): {S(q["question"])}{(q["decision"] != null ? " Decided: " + S(q["decision"]) : "")}{(q["note"] != null ? " " + S(q["note"]) : "")}\n");
        if (record["independentReview"]?.GetValue<bool>() == true) text.Append("\nThis run kept its reviews independent: nothing went from an author or the lead to a reviewer until every review of the candidate was in.\n");
        if (record["mode"] is { } mode)
        {
            text.Append($"\n## How many wrote at once\n\nMode: {S(mode["name"])}. {S(mode["reason"])} The checks, the reviews and what the result is called are the same in every mode.\n");
            foreach (var c in (mode["changes"]?.AsArray() ?? []).SkipLast(1)) text.Append($"- Before that, from {S(c!["at"])}: {S(c["reason"])}\n");
        }
        if (record["budget"]?["text"] is { } budget) text.Append($"\n## Budget\n\n{S(budget)}\n");
        if (record["launches"] is JsonArray { Count: > 0 } launches)
        {
            text.Append("\n## What each session was started with\n\n");
            foreach (var l in launches) text.Append($"- {S(l!["text"])}\n");
        }
        WorkflowDisplay.Text(text, record["workflows"]);
        RecordParts.Text(text, record);
        text.Append($"\n## In numbers\n\n```json\n{record["numbers"]?.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })}\n```\n\nWritten by LlamaTree from what it saw. It isn't signed.\n");
        return text.ToString();
    }
}
