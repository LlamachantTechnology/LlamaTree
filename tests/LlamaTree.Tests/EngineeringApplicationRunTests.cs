using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.EngineeringApplicationHttpSampleTests;
using static LlamaTree.Tests.EngineeringDecisionTests;

namespace LlamaTree.Tests;

public class EngineeringApplicationRunTests(BookingSample sample, Xunit.Abstractions.ITestOutputHelper output) : IClassFixture<BookingSample>, IDisposable
{
    private readonly TempFolder temp = new();
    public void Dispose() => temp.Dispose();

    private static void Ok(EngineeringResult r) => Assert.True(r.Ok, $"{r.Code} {r.Message}");

    private async Task<(EngineeringRun Run, EngineeringAttempt Attempt, EngineeringEvidence Green, EngineeringStore Store)> Ready(string variant, string scenario = "contained")
    {
        var store = new EngineeringStore(temp.Path);
        var run = Finished(1);
        run.Limits.FixRounds = 0;
        run.RepoIdentity = sample.Repo;
        run.BaseCommit = await sample.CommitAsync("base");
        var candidate = await sample.CommitAsync(variant);
        var tree = await CandidateBuilder.TreeOfAsync(sample.Repo, candidate);
        run.CandidateTask()!.OutputCommit = candidate;
        foreach (var a in run.Attempts)
        {
            if (a.OutputCommit == "candidate1") (a.OutputCommit, a.OutputTree) = (candidate, tree);
            if (a.InputCommits.SequenceEqual(["candidate1"])) a.InputCommits = [candidate];
        }
        var task = run.Tasks.Single(t => t.Kind == TaskKind.Verification);
        var attempt = run.Attempt(task.CurrentAttemptId)!;
        task.Status = WorkStatus.Running;
        attempt.Status = AttemptStatus.Running;
        var green = run.Evidence.Single();
        run.Evidence.Clear();
        (green.CandidateCommit, green.TreeId) = (candidate, tree!);
        var catalog = Directory.CreateDirectory(Path.Combine(temp.Path, "app-profiles"));
        var trusted = Trusted();
        File.WriteAllText(Path.Combine(catalog.FullName, AppTrusted.CatalogFile),
            (trusted with { Profiles = [trusted.Profiles.First()], Drivers = [trusted.Drivers.First()] }).ToJson().ToJsonString());
        var apps = new ApplicationChecks(store, run)
        {
            Observed = report => output.WriteLine($"{report.Completion} {report.Reason} {report.Why}"),
            Attend = (request, _) => Task.FromResult<AppAttendance?>(AppAttendance.ByPerson("test", request.InvocationId, request.Commit, request.Pinned.Identity)),
        };
        var planning = new EngineeringRun { RunId = run.RunId, RepoIdentity = run.RepoIdentity, BaseCommit = run.BaseCommit };
        apps.Start(planning, new ApplicationStart([new(Case(scenario).ToJsonString())]));
        (run.ApplicationChecks, run.Applications, run.References) = (apps, planning.Applications, planning.References);
        return (run, attempt, green, store);
    }

    [BookingSampleFact]
    public async Task Tests_only_is_caught_behind_green_checks_and_a_persons_exception_is_bound_to_the_assertion()
    {
        var (run, attempt, green, _) = await Ready("tests-only");
        var scheduler = new EngineeringScheduler();
        var apps = run.ApplicationChecks!;
        await Task.WhenAll(apps.PreflightAsync(run), apps.PreflightAsync(run));
        Assert.Single(run.Applications!.Goes);
        var verdict = await apps.CandidateAsync(run, attempt, [green], default);
        Assert.True(Assert.Single(verdict.Scenarios).State == AppFact.Failed, verdict.Why + " " + string.Join(" ", run.Applications.Goes.Select(g => g.End)));
        Assert.False(verdict.Repair);
        var late = verdict with { Target = verdict.Target with { AttemptId = "other" } };
        Assert.False(scheduler.Apply(run, new RecordChecks(attempt.AttemptId, [green], Application: late), DateTime.UtcNow).Ok);
        Assert.Empty(run.Evidence);
        Ok(scheduler.Apply(run, new RecordChecks(attempt.AttemptId, [green], Application: verdict), DateTime.UtcNow));
        var task = run.TaskOf(attempt.TaskId)!;
        Assert.Equal(WorkStatus.Failed, task.Status);
        Assert.Equal(CheckFact.Passed, ResultDecision.Of(run).Checks);
        Assert.Equal(CheckOutcome.Passed, green.Outcome);
        Assert.Null(EngineeringBoard.Offer(run)?.Command);
        Assert.False(EngineeringScheduler.Unsettled(run)!.Value.Auto);
        var shown = DecisionBinding.Of(run, task);
        Assert.False(scheduler.Apply(run, new AcceptException(task.Id, "reviewed", shown with { Application = null }), DateTime.UtcNow).Ok);
        var owner = run.Copy();
        var scenario = owner.References!.Scenarios.Single();
        var go = owner.Applications!.Goes.Last().Id;
        var choose = new ApplicationChoice("decision-1", shown.Application!, scenario.Id, go, "The port was reused.");
        Assert.False(scheduler.Apply(owner, choose with { Invocation = null }, DateTime.UtcNow).Ok);
        Assert.False(scheduler.Apply(owner, choose with { Invocation = "foreign" }, DateTime.UtcNow).Ok);
        Ok(scheduler.Apply(owner, choose, DateTime.UtcNow));
        Assert.Single(owner.Applications.SetAside);
        Assert.False(scheduler.Apply(owner, new AcceptException(task.Id, "old", shown), DateTime.UtcNow).Ok);
        Ok(scheduler.Apply(run, new AcceptException(task.Id, "reviewed", shown), DateTime.UtcNow));
        Assert.Equal(ResultLabel.Accepted, ResultDecision.Of(run).Label);
        Assert.False(EngineeringApplications.CanPublish(run, null));
        run.References!.Scenarios.Single().Version++;
        Assert.NotEqual(ResultLabel.Accepted, ResultDecision.Of(run).Label);
        Assert.NotNull(task.ExceptionFor);
        Assert.False(EngineeringApplications.CanPublish(run, null));
    }

    [BookingSampleFact]
    public async Task Correction_is_verified_then_a_moved_combination_rechecked_and_withheld_even_after_reopen()
    {
        var (run, attempt, green, store) = await Ready("correction");
        var scheduler = new EngineeringScheduler();
        var apps = run.ApplicationChecks!;
        var verdict = await apps.CandidateAsync(run, attempt, [green], default);
        Assert.True(verdict.Passed, verdict.Why + " " + string.Join(" ", run.Applications!.Goes.Select(g => g.End)));
        Ok(scheduler.Apply(run, new RecordChecks(attempt.AttemptId, [green], Application: verdict), DateTime.UtcNow));
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(run).Label);
        var candidate = green.CandidateCommit;
        var old = EngineeringApplications.TakeKey(run, null);
        Assert.NotNull(old);
        Assert.True(EngineeringApplications.CanConfirm(run, old!, run.BaseCommit, "main"));
        store.Save(run);
        var saved = Assert.Single(store.Load().Runs);
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(saved).Label);
        var restored = new EngineeringRuns(temp.Path);
        Assert.Empty(await restored.OpenAsync());
        restored.Where = (_, _) => Task.FromResult<(string?, string?)>((run.BaseCommit, "main"));
        Assert.Equal(EngineeringBoard.Offer(run)!.Command, await restored.ConfirmTakeAsync(run.RunId, sample.Repo, old!));
        restored.Where = (_, _) => Task.FromResult<(string?, string?)>(("moved", "main"));
        await Assert.ThrowsAsync<ArgumentException>(() => restored.ConfirmTakeAsync(run.RunId, sample.Repo, old!));
        await restored.RevalidateAsync(run.RunId, sample.Repo);
        Assert.Null(EngineeringBoard.Offer(restored.Of(run.RunId)!.Run, restored.Sight(run.RunId))?.Command);
        Assert.NotNull(EngineeringBoard.Offer(run)?.Command);
        var moved = await sample.CommitAsync("target-moved");
        Ok(scheduler.Apply(run, new OfferLanding("one", candidate, "main", moved), DateTime.UtcNow));
        var combined = await sample.CommitAsync("combined");
        var l = new EngineeringLanding { Id = "one", Result = candidate, Tip = moved, Branch = "main",
            Commit = combined, Tree = await CandidateBuilder.TreeOfAsync(sample.Repo, combined), Outcome = LandingOutcome.Passed };
        var check = run.Copy().Evidence.Single();
        (check.CandidateCommit, check.TreeId, check.Purpose, check.AttemptId) = (combined, l.Tree!, CheckPurpose.Landing, "landing:one");
        l.Application = await apps.LandingAsync(run, l, [check], default);
        Assert.Equal(AppFact.Failed, Assert.Single(l.Application.Scenarios).State);
        Assert.False(scheduler.Apply(run, new RecordLanding(l, [check]), DateTime.UtcNow).Ok);
        l.Outcome = LandingOutcome.NotPassed;
        Ok(scheduler.Apply(run, new RecordLanding(l, [check]), DateTime.UtcNow));
        Assert.Null(EngineeringBoard.Offer(run)?.Command);
        Assert.False(EngineeringApplications.CanPublish(run, l));
        Assert.False(EngineeringApplications.CanConfirm(run, old!, moved, "main"));
        Assert.Null(EngineeringBoard.Page(run)["take"]?["command"]);
        store.Save(run);
        var opened = Assert.Single(store.Load().Runs);
        Assert.Null(EngineeringBoard.Offer(opened)?.Command);
        Assert.NotEmpty(EngineeringRecord.Build(opened, _ => null, DateTime.UtcNow)[AppEvidenceRecord.Member]!.AsArray());
        Assert.Equal(AppFact.Failed, opened.Landings.Last().Application!.Scenarios.Single().State);
        Assert.False(scheduler.Apply(run, new RecordLanding(l, [check]), DateTime.UtcNow).Ok);
    }

    [BookingSampleFact]
    public async Task Only_a_reproduced_new_regression_enters_one_repair_and_the_next_attempt_runs_the_same_grader()
    {
        var (run, attempt, green, _) = await Ready("stored-twice", "adjacent");
        run.Limits.FixRounds = 1;
        var scheduler = new EngineeringScheduler();
        var apps = run.ApplicationChecks!;
        var first = await apps.CandidateAsync(run, attempt, [green], default);
        Assert.True(first.Repair, first.Why);
        Assert.Equal(2, run.Applications!.Goes.Count(g => g.Target.Purpose == CheckPurpose.Candidate));
        var configuration = EngineeringApplications.Configuration(run);
        Ok(scheduler.Apply(run, new RecordChecks(attempt.AttemptId, [green], Application: first), DateTime.UtcNow));
        Assert.Equal(1, run.FixRound);
        var fix = run.Tasks.Single(t => t.Kind == TaskKind.Fix);
        Assert.Contains(fix.Acceptance, line => line.Contains("booking.adjacent", StringComparison.Ordinal));
        Assert.Equal(CheckOutcome.Passed, green.Outcome);
        Assert.Null(EngineeringBoard.Offer(run)?.Command);
        var next = await sample.CommitAsync("correction");
        var fixedTree = await CandidateBuilder.TreeOfAsync(sample.Repo, next);
        var writer = run.Attempt(fix.CurrentAttemptId)!;
        Ok(scheduler.Apply(run, new SubmitResult("repair", writer.WorkerId, fix.Id, writer.AttemptId, writer.HandoffId, "done"), DateTime.UtcNow));
        Ok(scheduler.Apply(run, new Freeze(writer.AttemptId, next, fixedTree!), DateTime.UtcNow));
        Ok(scheduler.Apply(run, new ConfirmResult("checked-in", writer.WorkerId, fix.Id, writer.AttemptId, writer.HandoffId,
            EngineeringScheduler.CaptureToken(writer)!), DateTime.UtcNow));
        var again = run.Attempt(run.TaskOf(attempt.TaskId)!.CurrentAttemptId)!;
        Assert.NotEqual(attempt.AttemptId, again.AttemptId);
        Assert.False(scheduler.Apply(run, new RecordChecks(attempt.AttemptId, [green], Application: first), DateTime.UtcNow).Ok);
        var raw = run.Copy().Evidence.Single();
        (raw.CandidateCommit, raw.TreeId, raw.AttemptId, raw.EvidenceId) = (next, fixedTree!, again.AttemptId, "new-project-check");
        var corrected = await apps.CandidateAsync(run, again, [raw], default);
        Assert.True(corrected.Passed, corrected.Why);
        Assert.Equal(configuration, corrected.Configuration);
        Assert.Single(run.Applications.Goes.Where(g => g.Target.Purpose == CheckPurpose.Baseline));
        Assert.Contains(run.Applications.Goes, g => g.Target.AttemptId == again.AttemptId && g.Target.Commit == next);
        Assert.False(scheduler.Apply(run, new RecordChecks(again.AttemptId, [raw], Application: first), DateTime.UtcNow).Ok);
        Ok(scheduler.Apply(run, new RecordChecks(again.AttemptId, [raw], Application: corrected), DateTime.UtcNow));
        Assert.Equal(1, run.FixRound);
    }

    [BookingSampleFact]
    public async Task A_missing_build_or_a_stopped_attempt_never_sends_a_writer_or_claims_success()
    {
        var (run, attempt, green, _) = await Ready("correction");
        var apps = run.ApplicationChecks!;
        var missing = await apps.CandidateAsync(run, attempt, [], default);
        Assert.False(missing.Passed);
        Assert.False(missing.Repair);
        Assert.Empty(run.Applications!.Goes);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => apps.CandidateAsync(run, attempt, [green], stop.Token));
        Assert.Empty(run.Applications.Goes);
        Assert.Equal(CheckOutcome.Passed, green.Outcome);
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(Finished(1)).Label);
    }

    [BookingSampleFact]
    public async Task An_uninstalled_driver_is_explicit_and_a_declined_go_has_no_launch_or_repair()
    {
        foreach (var scenario in new[] { AppSpecs.Page(), AppSpecs.Window() })
        {
            using var folder = new TempFolder();
            var run = Finished(1);
            run.RepoIdentity = sample.Repo;
            run.BaseCommit = await sample.CommitAsync("base");
            var attempt = run.Attempt(run.Tasks.Single(t => t.Kind == TaskKind.Verification).CurrentAttemptId)!;
            var candidate = await sample.CommitAsync("correction");
            var check = run.Evidence.Single();
            (attempt.InputCommits, check.CandidateCommit, check.TreeId) = ([candidate], candidate, (await CandidateBuilder.TreeOfAsync(sample.Repo, candidate))!);
            var planned = new EngineeringRun { RunId = run.RunId, RepoIdentity = run.RepoIdentity, BaseCommit = run.BaseCommit };
            var service = new ApplicationChecks(new EngineeringStore(folder.Path), planned, AppSpecs.Trusted());
            service.Start(planned, new([new(scenario.ToJsonString())]));
            (run.ApplicationChecks, run.Applications, run.References) = (service, planned.Applications, planned.References);
            var result = await service.CandidateAsync(run, attempt, [check], default);
            Assert.False(result.Passed, result.Why);
            Assert.False(result.Repair);
            Assert.Contains("driver", result.Why, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(run.Applications!.Goes);
        }

        var (asked, a, raw, _) = await Ready("correction");
        var apps = asked.ApplicationChecks!;
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        apps.AskPerson(() => waiting.TrySetResult());
        using var cancelled = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var work = apps.PreflightAsync(asked, cancelled.Token);
        await waiting.Task.WaitAsync(cancelled.Token);
        var prompt = apps.Pending!;
        Assert.NotNull(prompt);
        Assert.False(apps.Answer("an-earlier-go", true));
        Assert.True(apps.Answer(prompt.Id, false));
        await work;
        Assert.Null(apps.Pending);
        Assert.False(apps.Answer(prompt.Id, true));
        Assert.Null(Assert.Single(asked.Applications!.Goes).Observed);
        Assert.Null(EngineeringBoard.Offer(asked)?.Command);
        Assert.Equal(CheckOutcome.Passed, raw.Outcome);
        Assert.Equal(AttemptStatus.Running, a.Status);
    }

    [Fact]
    public async Task Preview_off_refuses_an_application_start_and_legacy_runs_have_no_new_decision_binding()
    {
        var runs = new EngineeringRuns(temp.Path);
        Assert.False(runs.Enabled);
        var given = System.Text.Json.JsonSerializer.SerializeToElement(new { applications = new[] { new { scenario = Case("contained"), @new = true } } });
        var start = ApplicationStart.Read(given);
        Assert.True(Assert.Single(start!.Scenarios).New);
        var refusal = await Assert.ThrowsAsync<ArgumentException>(() => runs.StartAsync("lead", temp.Path, new("a goal", [], [], Applications: start)));
        Assert.Contains("preview", refusal.Message);
        Assert.Empty(runs.All);
        var legacy = Finished(1);
        Assert.Null(EngineeringApplications.Binding(legacy));
        Assert.NotNull(EngineeringBoard.Offer(legacy)?.Command);
    }

    [BookingSampleFact]
    public async Task Coordinator_saves_the_approved_grader_and_the_real_explicit_target_is_exercised_before_a_take()
    {
        var (run, attempt, green, store) = await Ready("correction");
        var step = new CheckStep { Id = "c1", Executable = "dotnet", Arguments = ["--version"], Tests = false };
        run.Checks.Single().Steps = [step];
        green.Steps = [new StepEvidence { Step = 0, Command = "dotnet --version", Ran = true, ExitCode = 0, Outcome = StepOutcome.Passed }];
        var apps = run.ApplicationChecks!;
        await using var coordinator = new EngineeringCoordinator(run, new EngineeringScheduler(), save: store.SaveAsync);
        apps.Coordinator = coordinator;
        var result = await apps.CandidateAsync(run, attempt, [green], default);
        Assert.True(result.Passed, result.Why);
        Ok(await coordinator.SendAsync(new RecordChecks(attempt.AttemptId, [green], Application: result)));
        var current = coordinator.Run;
        Assert.Equal(ResultLabel.ChecksPassed, ResultDecision.Of(current).Label);
        Assert.NotNull(EngineeringBoard.Offer(current)?.Command);
        var commit = green.CandidateCommit;
        var moved = await sample.CommitAsync("target-moved");
        Ok(await coordinator.SendAsync(new OfferLanding("l1", commit, "main", moved)));
        var (landing, evidence) = await EngineeringLandings.PrepareAtAsync(coordinator.Run, commit,
            () => Task.FromResult<(string?, string?)>((moved, "main")), new CheckRunner(store), "l1", DateTime.UtcNow);
        Assert.True(landing.Outcome == LandingOutcome.NotPassed, landing.Note);
        Assert.Equal(CheckOutcome.Passed, Assert.Single(evidence).Outcome);
        Assert.Equal(AppFact.Failed, Assert.Single(landing.Application!.Scenarios).State);
        Assert.Equal(moved, landing.Application.Target.Target);
        Assert.Equal(landing.Tree, landing.Application.Target.Tree);
        Assert.Equal(landing.Commit, landing.Application.Target.Commit);
        Assert.Equal("l1", landing.Application.Target.LandingId);
        Ok(await coordinator.SendAsync(new RecordLanding(landing, evidence)));
        var reopened = Assert.Single(store.Load().Runs);
        Assert.Null(EngineeringBoard.Offer(reopened)?.Command);
        Assert.Equal(2, reopened.Applications!.Results.Count);
        Assert.All(reopened.Applications.Goes, g =>
        {
            Assert.NotNull(g.EvidenceFile);
            Assert.NotNull(g.TraceFile);
            Assert.NotNull(g.Evidence);
        });
        var proof = reopened.Applications.Goes.First(g => g.Target.Purpose == CheckPurpose.Candidate);
        var proofFolder = Path.Combine(Path.GetDirectoryName(store.PathOf(reopened.RunId))!, AppArtifacts.FolderName);
        var file = Assert.Single(Directory.GetFiles(proofFolder, proof.TraceFile! + AppArtifacts.KeptEnding, SearchOption.AllDirectories));
        File.AppendAllText(file, "altered");
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(reopened));
        var record = EngineeringRecord.Build(reopened, _ => null, DateTime.UtcNow);
        var changed = Assert.Single(AppEvidenceRecord.Read(record[AppEvidenceRecord.Member]).Where(s => s.Commit == commit));
        Assert.Equal(AppProofState.Invalid, changed.Proof);
        Assert.Null(EngineeringBoard.Offer(reopened)?.Command);
    }

    [BookingSampleFact]
    public async Task A_reserved_go_left_by_a_restart_is_closed_as_interrupted_and_cannot_complete_a_later_attempt()
    {
        var (run, attempt, green, store) = await Ready("correction");
        var target = new AppTarget(run.RunId, attempt.TaskId, attempt.AttemptId, CheckPurpose.Candidate,
            green.CandidateCommit, green.TreeId, run.BaseCommit, null, null);
        var scenario = run.References!.Scenarios.Single();
        var started = new ApplicationGo("invocation", "reservation", scenario.Id, scenario.Identity!, target);
        var progress = new ApplicationProgress(EngineeringApplications.Configuration(run)!, started, null);
        var scheduler = new EngineeringScheduler();
        Ok(scheduler.Apply(run, progress, DateTime.UtcNow));
        store.Save(run);
        var opened = Assert.Single(store.Load().Runs);
        Ok(scheduler.Apply(opened, new Restarted(), DateTime.UtcNow));
        Assert.Equal(AppFact.Cancelled, Assert.Single(opened.Applications!.Goes).End);
        Assert.Equal(WorkStatus.Interrupted, opened.TaskOf(attempt.TaskId)!.Status);
        Assert.False(scheduler.Apply(opened, progress with { Go = started with { End = "complete" } }, DateTime.UtcNow).Ok);
        Assert.Empty(opened.Evidence);
        Assert.Null(EngineeringBoard.Offer(opened)?.Command);
    }
    [BookingSampleFact]
    public async Task Stopping_at_the_launch_prompt_cancels_the_reserved_go_before_the_driver_can_start()
    {
        var (run, _, _, _) = await Ready("correction");
        var apps = run.ApplicationChecks!;
        var offered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        apps.AskPerson(() => offered.TrySetResult());
        using var stop = new CancellationTokenSource();
        var pending = apps.PreflightAsync(run, stop.Token);
        await offered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var id = apps.Pending!.Id;
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(apps.Answer(id, true));
        var cancelled = Assert.Single(run.Applications!.Goes);
        Assert.Equal(AppFact.Cancelled, cancelled.End);
        Assert.Null(cancelled.Observed);
        Assert.Empty(run.Applications.Results);
    }
}
