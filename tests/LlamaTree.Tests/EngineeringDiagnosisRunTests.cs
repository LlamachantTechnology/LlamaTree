using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;
using Fixture = LlamaTree.Tests.EngineeringVerificationTests.Fixture;

namespace LlamaTree.Tests;

/// <summary>
/// Fault isolation in real runs (the bench of <see cref="EngineeringReliabilityTests"/>: real Git, a real check, the
/// tools as the agents call them, the run read four ways after each step). The plan's pool: a limit of eight
/// connections, task A sets four workers, task B three connections each, task C only writes notes. A and B each pass
/// alone and fail together. Every search is held at a barrier until the test lets it go; nothing waits for time.
/// </summary>
public class EngineeringDiagnosisRunTests
{
    private static string Junit(bool fails) =>
        $"<testsuites><testsuite name=\"suite\" tests=\"2\"><testcase name=\"starts\" classname=\"suite\"></testcase><testcase name=\"pool_limit\" classname=\"suite\">{(fails ? "<failure/>" : "")}</testcase></testsuite></testsuites>\n";

    /// <summary>
    /// The pool as a check with tests known by name: workers times connections may not pass eight. A file named as its
    /// argument, when it is there, makes one go fail and is removed by it (a failure that doesn't repeat). A file that
    /// isn't what it should be is noticed: the tests still run, and one fails.
    /// </summary>
    private static (string, string)[] Project =>
    [
        ("lib.py", "x = 1\n"), ("workers.txt", "2\n"), ("connections.txt", "2\n"), ("notes.txt", "pool\n"), ("report.junit.src", Junit(false)), ("bad.junit.src", Junit(true)),
        .. Fixture.Script("pool",
            "set R=report\nset E=0\nset U=0\nfindstr /c:\"@@@\" lib.py workers.txt connections.txt notes.txt >nul && (echo error: not what it should be& set R=bad& set E=1& goto done)\nset /p W=<workers.txt\nset /p C=<connections.txt\nset /a U=W*C\nif !U! GTR 8 (echo error POOL001: The pool permits 8 connections and !U! are used.& set R=bad)\nif not \"%~1\"==\"\" if exist \"%~1\" (del \"%~1\"& echo error: once only& set R=bad)\n:done\nif not exist out mkdir out\ntype !R!.junit.src > out\\report.junit\necho pool: !U! of 8\nexit /b !E!",
            "R=report; E=0; U=0\nif grep -q '@@@' lib.py workers.txt connections.txt notes.txt; then echo 'error: not what it should be'; R=bad; E=1\nelse U=$(( $(cat workers.txt) * $(cat connections.txt) )); if [ $U -gt 8 ]; then echo \"error POOL001: The pool permits 8 connections and $U are used.\"; R=bad; fi\n  if [ -n \"$1\" ] && [ -f \"$1\" ]; then rm \"$1\"; echo 'error: once only'; R=bad; fi\nfi\nmkdir -p out && cat $R.junit.src > out/report.junit && echo \"pool: $U of 8\"\nexit $E"),
    ];

    private static CheckProfile Checks(string? once = null)
    {
        var plain = Fixture.Step("pool", tests: false);
        return Fixture.Profile(new CheckStep { Executable = plain.Executable, Arguments = [.. plain.Arguments, .. once != null ? new[] { once } : []], TimeoutSeconds = 60, Tests = true, Report = TestReports.JUnit, ReportPath = "out/report.junit" });
    }

    /// <summary>
    /// A run of the pool with three writers and a reviewer, A, B and C planned apart, each given out and handed in with
    /// <paramref name="workers"/> and <paramref name="connections"/> as A and B leave them, and the search for where a
    /// failure comes from held (<see cref="Bench.Diagnosis"/>).
    /// </summary>
    private static async Task<Bench> HandedInAsync(EngineeringLimits limits, string workers = "4", string connections = "3", bool choose = false, string? once = null, Action<Bench>? beforeLast = null)
    {
        limits.MaxActive = 3;
        var b = await Bench.StartAsync(new EngineeringStart("Tune the pool.",
            [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 3 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
            [Checks(once)], limits, WorkersChoose: choose), Project);
        b.Diagnosis = b.Barrier();
        object Planned(string key, string file) => new { key, title = "Task " + key, allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = new[] { file }, acceptance = new[] { key + " is done" } };
        await b.OkAsync("lead", "engineering_plan", new { requestId = "plan-1", expectedPlanRevision = 0, tasks = new[] { Planned("A", "workers.txt"), Planned("B", "connections.txt"), Planned("C", "notes.txt") } });
        await b.UntilAsync(() => new[] { "A", "B", "C" }.All(k => b.Attempt(k) is { SessionId: not null, Worktree: not null }) && b.Run.Preflight != null && b.Dispatch.Idle, "the writers' sessions and the checks on the starting commit");
        File.WriteAllText(Path.Combine(b.Attempt("A").Worktree!, "workers.txt"), workers + "\n");
        File.WriteAllText(Path.Combine(b.Attempt("B").Worktree!, "connections.txt"), connections + "\n");
        File.WriteAllText(Path.Combine(b.Attempt("C").Worktree!, "notes.txt"), "pool, with notes\n");
        await b.HandInAsync(b.Task("A"), "hand-A");
        await b.HandInAsync(b.Task("B"), "hand-B");
        beforeLast?.Invoke(b);
        await b.HandInAsync(b.Task("C"), "hand-C");
        return b;
    }

    /// <summary>The checks failed on the candidate and its reviewer has it. The review comes in clean, so only the checks are wrong with it.</summary>
    private static async Task FailedAndReviewedAsync(Bench b, bool held = true)
    {
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Failed && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running }, "the checks to fail and the reviewer to start");
        if (held) await b.Diagnosis!.ReachedAsync();
        var a = b.Attempt(b.Kind(TaskKind.Review));
        await b.OkAsync(a.SessionId!, "engineering_submit", new { requestId = "review-1", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Read all of it.", verdict = EngineeringScheduler.Clean });
        await b.UntilAsync(() => b.Kind(TaskKind.Review).Status == WorkStatus.Accepted || b.Run.Tasks.Any(t => t.Kind == TaskKind.Fix), "the review to be recorded");
    }

    private static EngineeringTask? Fix(Bench b) => b.Run.Tasks.LastOrDefault(t => t.Kind == TaskKind.Fix);
    private static string[] Diagnostic(Bench b) => [.. b.Run.CheckGoes.Where(g => g.Purpose == CheckPurpose.Diagnostic).Select(g => g.Commit)];
    private static string Worker(Bench b, string key) => b.Attempt(key).WorkerId;

    // ---------------------------------------------------------------- the pool: isolated, mended by who it concerns, verified as any result

    [Fact]
    public async Task The_pool_in_a_real_run_A_and_B_are_an_interaction_C_is_kept_the_repair_goes_to_one_who_wrote_them_and_is_checked_and_reviewed_as_any_result()
    {
        await using var b = await HandedInAsync(new EngineeringLimits());
        await FailedAndReviewedAsync(b);
        var (a, bb, c) = (b.Task("A"), b.Task("B"), b.Task("C"));
        var candidate = b.Kind(TaskKind.Integration).OutputCommit!;
        var cCommit = c.OutputCommit!;

        // ---- The checks failed, the review is in, and the search is held: nobody is asked to mend anything yet, though it would be by now without it.
        var waits = Assert.Single(b.Run.Diagnoses);
        Assert.Equal((EngineeringDiagnosis.Pending, "newRegression", 8, candidate), (waits.State, waits.Kind, waits.Budget, waits.Candidate));
        Assert.True(EngineeringScheduler.Unsettled(b.Run) is { Auto: true });
        Assert.Null(Fix(b));
        Assert.Empty(Diagnostic(b));
        var held = await b.AgreeAsync("the search for where the failure comes from, held", EngineeringScheduler.Status(b.Run));
        Assert.All(held.All, t => Assert.Contains("LlamaTree is looking for the tasks the failure comes from", t));
        var before = held.Run.Evidence.Count;

        // ---- Let go: the identical tree once more, each task alone (the controls), then A with B.
        b.Diagnosis!.Open();
        await b.UntilAsync(() => Fix(b) is { } f && b.Attempt(f) is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the repair to be given out");
        var d = Assert.Single(b.Run.Diagnoses);
        Assert.Equal((EngineeringDiagnosis.Had, "isolated", "finished", "interaction", 5), (d.State, d.Status, d.Stop, d.Shape, d.Goes));
        Assert.Equal([a.Id, bb.Id], d.Concerns);
        Assert.Equal([c.Id], d.NotConcerned);
        Assert.Equal(["", a.Id, bb.Id, c.Id, a.Id + "+" + bb.Id], d.Tried.Select(g => string.Join("+", g.Tasks)));
        Assert.Equal([CheckOutcome.Failed, "passed", "passed", "passed", "reproduced"], d.Tried.Select(g => g.Result));
        Assert.Contains("pool_limit", d.Failing);
        Assert.Equal(["connections.txt", "workers.txt"], d.Files.Order());
        // The reproduction is a commit of its own, kept for the run: A's workers and B's connections, and none of C's notes.
        Assert.Equal(d.Reproduction, b.Repo.Git("rev-parse", d.ReproductionRef!).Trim());
        Assert.Equal(("4", "3", "pool"), (b.Show(d.Reproduction!, "workers.txt"), b.Show(d.Reproduction!, "connections.txt"), b.Show(d.Reproduction!, "notes.txt")));
        // Five goes, each marked diagnostic and each with what it printed kept where the lead can read it. None is evidence of the run.
        Assert.Equal(5, Diagnostic(b).Length);
        Assert.Equal(before, b.Run.Evidence.Count(e => e.CandidateCommit == candidate));
        Assert.DoesNotContain(b.Run.Evidence, e => e.Purpose == CheckPurpose.Diagnostic || d.Tried.Any(g => g.LogRef == e.LogRef));
        Assert.All(d.Tried, g => Assert.NotNull(EngineeringLogs.Read(b.Run, b.Runs.Store, g.LogRef, 0, 4000, leadOnly: true)));

        // ---- The repair: told what was found, offered first to who wrote A or B, and able to write only where they could.
        var fix = Fix(b)!;
        var mending = b.Attempt(fix);
        Assert.Equal(fix.Id, d.FixTaskId);
        Assert.Equal(new[] { Worker(b, "A"), Worker(b, "B") }, fix.OfferFirst);
        Assert.Contains(mending.WorkerId, fix.OfferFirst!);
        Assert.NotEqual(Worker(b, "C"), mending.WorkerId);
        Assert.Equal(["connections.txt", "workers.txt"], fix.WriteScopes.Order());
        Assert.Equal(candidate, mending.StartCommit);
        Assert.Contains(fix.Acceptance, l => l.Contains("An interaction") && l.Contains("pool_limit"));
        Assert.Contains(fix.Acceptance, l => l.Contains(d.Reproduction!) && l.Contains(d.ReproductionRef!));
        Assert.Contains(fix.Acceptance, l => l.Contains("connections.txt") && l.Contains("workers.txt"));
        Assert.Contains(IsolationReport.AfterRepair, fix.Acceptance);
        var told = await b.OkAsync(mending.SessionId!, "engineering_status", new { });
        Assert.Contains(d.Reproduction!, told["task"]!.ToJsonString());
        Assert.Equal(1, b.Run.FixRound);
        // C is as it was: its commit, and its task accepted.
        Assert.Equal((cCommit, WorkStatus.Accepted), (b.Task("C").OutputCommit, b.Task("C").Status));
        var isolated = await b.AgreeAsync("isolated, and the repair given out", EngineeringScheduler.Status(b.Run));
        Assert.All(isolated.All, t => Assert.Contains("isolated: several tasks together", t));
        Assert.NotEqual(ResultLabel.Verified, isolated.Decision.Label);   // a diagnosis accepts nothing

        // ---- Mended: two workers again. It is a candidate like any other: combined, checked from nothing, reviewed anew.
        File.WriteAllText(Path.Combine(mending.Worktree!, "workers.txt"), "2\n");
        var mended = await b.HandInAsync(fix, "hand-fix");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the mended result to pass its checks and its reviewer to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-2");
        await b.UntilAsync(() => RunStatus.Over(EngineeringScheduler.Status(b.Run)) && b.Dispatch.Idle, "the run to be over");
        var over = await b.AgreeAsync("the mended result, checked and reviewed", RunStatus.Verified);
        SeenStrictly.ShortByOriginOnly(over.Decision);   // the checks are a script; the diagnosis and the repair keep nothing from it
        Assert.Equal(("2", "3", "pool, with notes"), (b.Show(mended, "workers.txt"), b.Show(mended, "connections.txt"), b.Show(mended, "notes.txt")));
        // What passed it is a go at the checks on the mended commit that is the candidate's own; the diagnosis made none after its five.
        var passed = b.Run.Evidence.Last();
        Assert.Equal((mended, CheckOutcome.Passed, CheckPurpose.Candidate), (passed.CandidateCommit, passed.Outcome, passed.Purpose));
        Assert.Equal(5, Diagnostic(b).Length);
        Assert.Single(b.Run.Diagnoses);
        Assert.Equal(cCommit, b.Task("C").OutputCommit);
    }

    // ---------------------------------------------------------------- no rounds left: diagnosed all the same, shown with the decision, and the workers choose

    [Fact]
    public async Task With_no_repair_rounds_left_the_failure_is_still_diagnosed_and_shown_with_the_decision_and_a_repair_asked_for_is_theirs_to_take_first()
    {
        await using var b = await HandedInAsync(new EngineeringLimits { FixRounds = 0 }, choose: true);
        await FailedAndReviewedAsync(b);
        var decided = ResultDecision.Of(b.Run).ToJson().ToJsonString();
        var checks = b.Kind(TaskKind.Verification);

        // A diagnosis that isn't of this failed go is dropped, whatever it says; the one that waits still waits.
        var waits = Assert.Single(b.Run.Diagnoses);
        var other = await b.Coordinator.SendAsync(new RecordDiagnosis(waits.AttemptId, "another-go", waits.PlanRevision, new EngineeringDiagnosis { State = EngineeringDiagnosis.Had, Status = "isolated", Concerns = [b.Task("C").Id] }));
        Assert.Equal((false, EngineeringScheduler.StaleDiagnosis), (other.Ok, other.Code));
        var earlier = await b.Coordinator.SendAsync(new RecordDiagnosis(waits.AttemptId, waits.EvidenceId, waits.PlanRevision - 1, new EngineeringDiagnosis { State = EngineeringDiagnosis.Had, Status = "isolated", Concerns = [b.Task("C").Id] }));
        Assert.Equal((false, EngineeringScheduler.StaleDiagnosis), (earlier.Ok, earlier.Code));
        Assert.Equal((EngineeringDiagnosis.Pending, 0), (Assert.Single(b.Run.Diagnoses).State, b.Run.Diagnoses[0].Concerns.Count));

        b.Diagnosis!.Open();
        await b.UntilAsync(() => b.Run.Diagnoses[0].State != EngineeringDiagnosis.Pending && b.Dispatch.Idle, "the diagnosis");
        var d = b.Run.Diagnoses[0];
        Assert.Equal((EngineeringDiagnosis.Had, "isolated", 5), (d.State, d.Status, d.Goes));
        // Nothing is mended by itself, and the result is called exactly what it was called before the diagnosis came in.
        Assert.Null(Fix(b));
        Assert.Equal(decided, ResultDecision.Of(b.Run).ToJson().ToJsonString());
        var shown = await b.AgreeAsync("diagnosed, with no rounds left", EngineeringScheduler.Status(b.Run));
        Assert.All(shown.All, t => Assert.Contains("isolated: several tasks together", t));
        Assert.Equal(WorkStatus.Failed, checks.Status);

        // ---- The person has it mended. Workers take their own tasks here: only who wrote A or B is told, and C's writer can't take it before them.
        var asked = await b.Coordinator.SendAsync(b.Decision("fix", b.Kind(TaskKind.Verification), shown.Seen(b.Kind(TaskKind.Verification))));
        Assert.True(asked.Ok, asked.Message);
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var fix = Fix(b)!;
        Assert.Equal((WorkStatus.Ready, d.Id), (fix.Status, b.Run.Diagnoses.Single(x => x.FixTaskId == fix.Id).Id));
        Assert.Contains(IsolationReport.AfterRepair, fix.Acceptance);
        string Session(string key) => b.Run.Worker(Worker(b, key))!.SessionId!;
        bool Told(string key) => b.Sessions.Prompted.Any(p => p.Session == Session(key) && p.Text.Contains(fix.Id));
        // Told when the run's change is passed on, which can be a moment after its last step is done: waited for, not assumed.
        await b.UntilAsync(() => Told("A") && Told("B"), "who wrote the tasks concerned to be told the repair is ready");
        Assert.Equal((true, true, false), (Told("A"), Told("B"), Told("C")));
        var open = Assert.Single((await b.OkAsync(Session("B"), "engineering_status", new { }))["ready"]!.AsArray())!;
        object Claim(string request) => new { requestId = request, taskId = fix.Id, expectedTaskVersion = open["taskVersion"]!.GetValue<int>() };
        var notFirst = await b.CallAsync(Session("C"), "engineering_claim", Claim("claim-c"));
        Assert.True(notFirst.Refused, notFirst.Text);
        Assert.Contains("offered first to whoever wrote the tasks the failure was found to come from", notFirst.Text);
        await b.OkAsync(Session("B"), "engineering_claim", Claim("claim-b"));
        await b.UntilAsync(() => b.Attempt(fix) is { Worktree: not null } && b.Dispatch.Idle, "the repair to be under way");
        Assert.Equal(Worker(b, "B"), b.Attempt(fix).WorkerId);
        await b.AgreeAsync("the repair taken by one who wrote a task concerned", EngineeringScheduler.Status(b.Run));
    }

    // ---------------------------------------------------------------- a failure that doesn't repeat

    [Fact]
    public async Task A_failure_that_doesnt_repeat_on_the_identical_tree_is_unstable_and_nobody_is_blamed()
    {
        using var marks = new TempFolder();
        var once = marks.File("once");
        // The pool is within its limit (2 x 3): the one go that finds the file fails, and no other does.
        await using var b = await HandedInAsync(new EngineeringLimits(), workers: "2", once: once, beforeLast: _ => File.WriteAllText(once, "1"));
        await FailedAndReviewedAsync(b);
        Assert.False(File.Exists(once));
        b.Diagnosis!.Open();
        await b.UntilAsync(() => Fix(b) is { } f && b.Attempt(f) is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the repair to be given out");

        var d = Assert.Single(b.Run.Diagnoses);
        Assert.Equal((EngineeringDiagnosis.Had, "unstable", 1), (d.State, d.Status, d.Goes));
        Assert.Empty(d.Concerns);
        Assert.Empty(d.NotConcerned);
        Assert.Null(d.Reproduction);
        Assert.Equal(CheckOutcome.Passed, Assert.Single(d.Tried).Result);
        // The repair is the whole candidate's, as it was before there was any diagnosis: nobody is named, offered it first or held to their own files.
        var fix = Fix(b)!;
        Assert.Null(fix.OfferFirst);
        Assert.Null(d.FixTaskId);
        Assert.Equal(["connections.txt", "notes.txt", "workers.txt"], fix.WriteScopes.Order());
        Assert.DoesNotContain(IsolationReport.AfterRepair, fix.Acceptance);
        var shown = await b.AgreeAsync("a failure that didn't repeat", EngineeringScheduler.Status(b.Run));
        Assert.All(shown.All, t => Assert.Contains("unstable: the same tree", t));
        Assert.Contains("so nobody is blamed", EngineeringIsolation.Line(b.Run, d));
    }

    // ---------------------------------------------------------------- cut off: LlamaTree closes, the run is stopped, the result is sent back

    [Fact]
    public async Task A_diagnosis_cut_off_by_a_restart_is_simply_not_had_and_the_repair_goes_ahead_without_it()
    {
        await using var b = await HandedInAsync(new EngineeringLimits());
        await FailedAndReviewedAsync(b);
        Assert.Null(Fix(b));

        await b.ReopenAsync(atRest: false);
        await b.UntilAsync(() => Fix(b) is { } f && b.Attempt(f) is { Worktree: not null } && b.Dispatch.Idle, "the repair to be given out after the restart");
        var d = Assert.Single(b.Run.Diagnoses);
        Assert.Equal((EngineeringDiagnosis.NotHad, "notAttempted", 0), (d.State, d.Status, d.Goes));
        Assert.Contains("LlamaTree closed while it was looking", d.Why);
        Assert.DoesNotContain(b.Run.Operations, o => o.Kind == EngineeringOperation.Diagnose && o.State == EngineeringOperation.PendingState);
        var fix = Fix(b)!;
        Assert.Null(fix.OfferFirst);
        Assert.Equal(["connections.txt", "notes.txt", "workers.txt"], fix.WriteScopes.Order());
        Assert.DoesNotContain(IsolationReport.AfterRepair, fix.Acceptance);
        Assert.Empty(Diagnostic(b));
        var shown = await b.AgreeAsync("a diagnosis cut off by a restart", EngineeringScheduler.Status(b.Run));
        Assert.All(shown.All, t => Assert.Contains("LlamaTree closed while it was looking", t));
    }

    [Fact]
    public async Task Stopping_the_run_during_a_diagnosis_ends_it_with_nothing_found_and_nothing_mended()
    {
        await using var b = await HandedInAsync(new EngineeringLimits());
        await FailedAndReviewedAsync(b);

        Assert.True((await b.Coordinator.SendAsync(new Cancel())).Ok);
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");   // the search that was held is let go of by the stop itself
        var d = Assert.Single(b.Run.Diagnoses);
        Assert.Equal((EngineeringDiagnosis.NotHad, 0), (d.State, d.Goes));
        Assert.Contains("This run was stopped", d.Why);
        Assert.Null(Fix(b));
        Assert.Empty(Diagnostic(b));
        // What it would have found, handed in now, isn't kept.
        var late = await b.Coordinator.SendAsync(new RecordDiagnosis(d.AttemptId, d.EvidenceId, d.PlanRevision, new EngineeringDiagnosis { State = EngineeringDiagnosis.Had, Status = "isolated", Concerns = [b.Task("A").Id] }));
        Assert.False(late.Ok);
        Assert.Empty(b.Run.Diagnoses[0].Concerns);
        Assert.Contains("This run was stopped", EngineeringIsolation.Json(b.Run)![0]!["line"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_diagnosis_of_a_result_that_was_sent_back_meanwhile_is_dropped()
    {
        await using var b = await HandedInAsync(new EngineeringLimits());
        await FailedAndReviewedAsync(b);
        var waits = Assert.Single(b.Run.Diagnoses);
        var held = await b.AgreeAsync("held", EngineeringScheduler.Status(b.Run));

        // The person doesn't wait for it: the result goes back to be mended as a whole, and the diagnosis is of something that no longer stands.
        var asked = await b.Coordinator.SendAsync(b.Decision("fix", b.Kind(TaskKind.Verification), held.Seen(b.Kind(TaskKind.Verification))));
        Assert.True(asked.Ok, asked.Message);
        await b.UntilAsync(() => Fix(b) is { } f && b.Attempt(f) is { Worktree: not null } && b.Dispatch.Idle, "the repair to be given out");
        var d = Assert.Single(b.Run.Diagnoses);
        Assert.Equal(EngineeringDiagnosis.NotHad, d.State);
        Assert.Contains("aren't the checks as they stand now", d.Why);
        Assert.Null(Fix(b)!.OfferFirst);
        // Its result, when it comes after all: dropped, by the same rule as any other that isn't for the failure the run has.
        var late = await b.Coordinator.SendAsync(new RecordDiagnosis(waits.AttemptId, waits.EvidenceId, waits.PlanRevision, new EngineeringDiagnosis { State = EngineeringDiagnosis.Had, Status = "isolated", Concerns = [b.Task("A").Id] }));
        Assert.Equal((false, EngineeringScheduler.StaleDiagnosis), (late.Ok, late.Code));
        Assert.Equal((EngineeringDiagnosis.NotHad, 0), (b.Run.Diagnoses[0].State, b.Run.Diagnoses[0].Concerns.Count));
        Assert.Empty(Diagnostic(b));
        await b.AgreeAsync("a diagnosis of a result that was sent back", EngineeringScheduler.Status(b.Run));
    }

    [Fact]
    public void The_start_takes_how_many_diagnostic_goes_a_run_may_make_eight_unless_said_and_none_turns_it_off()
    {
        static System.Text.Json.JsonElement Json(object o) => System.Text.Json.JsonSerializer.SerializeToElement(o);
        string[] installed = ["claude", "codex"];
        Assert.Equal(8, new EngineeringLimits().DiagnosticGoes);
        Assert.Equal(8, EngineeringBoard.Start(Json(new { goal = "g", writer = "codex", checks = "x" }), installed).Limits!.DiagnosticGoes);
        Assert.Equal(0, EngineeringBoard.Start(Json(new { goal = "g", writer = "codex", checks = "x", diagnosticGoes = 0 }), installed).Limits!.DiagnosticGoes);
        Assert.Equal(12, EngineeringBoard.Start(Json(new { goal = "g", writer = "codex", checks = "x", diagnosticGoes = 12 }), installed).Limits!.DiagnosticGoes);
        // Outside what a run may have: refused, not replaced by something else.
        Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "g", writer = "codex", checks = "x", diagnosticGoes = 65 }), installed));
        Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Json(new { goal = "g", writer = "codex", checks = "x", diagnosticGoes = -1 }), installed));
    }

    // ---------------------------------------------------------------- when nothing is run, and why

    [Fact]
    public async Task With_isolation_turned_off_nothing_is_run_that_is_said_and_the_result_is_mended_as_before()
    {
        await using var b = await HandedInAsync(new EngineeringLimits { DiagnosticGoes = 0 });
        await FailedAndReviewedAsync(b, held: false);
        await b.UntilAsync(() => Fix(b) is { } f && b.Attempt(f) is { Worktree: not null } && b.Dispatch.Idle, "the repair to be given out");
        var d = Assert.Single(b.Run.Diagnoses);
        Assert.Equal((EngineeringDiagnosis.NotHad, "notAttempted", 0, 0), (d.State, d.Status, d.Goes, d.Budget));
        Assert.Contains("turned off for this run", d.Why);
        Assert.DoesNotContain(b.Run.Operations, o => o.Kind == EngineeringOperation.Diagnose);
        Assert.Empty(Diagnostic(b));
        Assert.Null(Fix(b)!.OfferFirst);
        Assert.Equal(["connections.txt", "notes.txt", "workers.txt"], Fix(b)!.WriteScopes.Order());
        var shown = await b.AgreeAsync("isolation turned off", EngineeringScheduler.Status(b.Run));
        Assert.All(shown.All, t => Assert.Contains("turned off for this run", t));
    }

    [Fact]
    public void Only_a_new_failure_among_several_tasks_with_goes_left_is_searched_for_and_why_not_is_kept()
    {
        static EngineeringRun Run(int tasks, int goes = 8)
        {
            var run = new EngineeringRun { RunId = "r", PlanRevision = 1, Limits = new EngineeringLimits { DiagnosticGoes = goes } };
            for (var i = 0; i < tasks; i++) run.Tasks.Add(new EngineeringTask { Id = "t" + i, Title = "T" + i, Kind = TaskKind.Implementation, Status = WorkStatus.Accepted, OutputCommit = "c" + i });
            return run;
        }
        static EngineeringEvidence Go(string outcome, bool ran = true) => new() { EvidenceId = "e-" + outcome, ProfileId = "checks", CandidateCommit = "cand", Outcome = outcome, Steps = [new StepEvidence { Ran = ran }] };
        var attempt = new EngineeringAttempt { AttemptId = "v1" };
        (bool Run, string? Why, string? Kind) Begun(EngineeringRun run, params EngineeringEvidence[] bad)
        {
            var run0 = EngineeringIsolation.Begin(run, attempt, bad, "d" + run.Diagnoses.Count, DateTime.UtcNow);
            return (run0, run.Diagnoses.LastOrDefault()?.Why, run.Diagnoses.LastOrDefault()?.Kind);
        }

        // The control: a new failure, three tasks, goes left. Searched for, with all the goes the run has.
        var searched = Run(3);
        Assert.Equal((true, null, "newRegression"), Begun(searched, Go(CheckOutcome.Failed)));
        Assert.Equal((EngineeringDiagnosis.Pending, 8, "e-" + CheckOutcome.Failed), (searched.Diagnoses[0].State, searched.Diagnoses[0].Budget, searched.Diagnoses[0].EvidenceId));
        // Among several results that didn't pass, the new failure is the one searched for.
        var mixed = Run(3);
        Assert.True(Begun(mixed, Go(CheckOutcome.ExistingFailure), Go(CheckOutcome.Failed)).Run);
        Assert.Equal("e-" + CheckOutcome.Failed, mixed.Diagnoses[0].EvidenceId);

        var existing = Begun(Run(3), Go(CheckOutcome.ExistingFailure));
        Assert.Equal((false, "existingFailure"), (existing.Run, existing.Kind));
        Assert.Contains("no task of the run made it", existing.Why);
        var couldnt = Begun(Run(3), Go(CheckOutcome.Incomplete, ran: false));
        Assert.Equal((false, "infrastructure"), (couldnt.Run, couldnt.Kind));
        Assert.Contains("couldn't be run to an end", couldnt.Why);
        var unclear = Begun(Run(3), Go(CheckOutcome.UnclassifiedFailure));
        Assert.Equal((false, "inconclusive"), (unclear.Run, unclear.Kind));
        var one = Begun(Run(1), Go(CheckOutcome.Failed));
        Assert.False(one.Run);
        Assert.Contains("Only one task", one.Why);
        var off = Begun(Run(3, goes: 0), Go(CheckOutcome.Failed));
        Assert.False(off.Run);
        Assert.Contains("turned off", off.Why);
        // The goes are the run's, all its diagnoses together: what one used isn't there for the next.
        var spent = Run(3);
        spent.Diagnoses.Add(new EngineeringDiagnosis { State = EngineeringDiagnosis.Had, Goes = 5 });
        Assert.True(Begun(spent, Go(CheckOutcome.Failed)).Run);
        Assert.Equal(3, spent.Diagnoses[^1].Budget);
        spent.Diagnoses[^1].Goes = 3;
        spent.Diagnoses[^1].State = EngineeringDiagnosis.Had;
        var none = Begun(spent, Go(CheckOutcome.Failed));
        Assert.False(none.Run);
        Assert.Contains("are used up", none.Why);
        // Nothing didn't pass: nothing is noted at all.
        var clean = Run(3);
        Assert.False(EngineeringIsolation.Begin(clean, attempt, [], "d", DateTime.UtcNow));
        Assert.Empty(clean.Diagnoses);
    }
}
