using LlamaTree.Git;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubRepairTests : IDisposable
{
    private readonly PrCheckout f = new();
    private readonly RepoTrustStore previous = RepoTrust.Store;
    private readonly PullRequestHeads heads;
    private readonly List<EngineeringRuns> windows = [];
    private static readonly FeedbackRef Failure = new(FeedbackKind.Check, "12", "1:failure");
    private RepairReading reading = null!;
    private RepairOrder order = null!;
    private EngineeringJournal journal = null!;
    private int created;

    public EngineeringGitHubRepairTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        heads = new(f.State, f.Options);
    }

    public void Dispose()
    {
        heads.Dispose();
        f.Dispose();
        RepoTrust.Store = previous;
        RepoTrust.ClearCache();
    }

    private async Task<EngineeringRuns> Reopen()
    {
        if (windows.LastOrDefault() is { } last)
            foreach (var run in last.All) await last.Of(run.RunId)!.DisposeAsync();
        var runs = new EngineeringRuns(f.State, attach: c =>
        {
            if (c.Run.Repair == null) return;
            var reserved = journal.Read().State;
            Assert.True(reserved.Start(c.Run.Repair.Intent.IntentId)?.ChildSeen);
            Assert.True(File.Exists(new EngineeringStore(f.State).PathOf(c.Run.RunId)));
        });
        windows.Add(runs);
        Assert.Empty(await runs.OpenAsync());
        return runs;
    }

    private async Task<EngineeringRuns> Arrange()
    {
        await f.TrustAsync();
        var fetch = await heads.FetchAsync(f.Owner, PrCheckout.Run, "pin1", f.Source());
        Assert.True(fetch.Ok, fetch.Message);
        var link = PrScene.Link with { HeadRepositoryId = PrScene.Link.BaseRepositoryId };
        var store = new EngineeringStore(f.State);
        var parent = EngineeringDecisionTests.Finished(reviewers: 1);
        parent.RepoIdentity = f.Owner;
        parent.BaseCommit = f.B0;
        parent.Phase = RunPhase.Active;
        parent.StartedAt = DateTime.UtcNow.AddMinutes(-2);
        parent.EndedAt = DateTime.UtcNow.AddMinutes(-1);
        parent.Roles[0].Command = "codex";
        parent.Roles[1].Command = "claude";
        parent.Limits.BudgetMinutes = 60;
        parent.Limits.TokenBudget = 100_000;
        parent.References = new() { Link = link.Fingerprint };
        store.Save(parent);
        File.WriteAllText(Path.Combine(f.State, EngineeringFeature.FileName), """{"preview":true}""");
        journal = LinkedRepairs.JournalFor(store, f.Owner);
        Ok(Set(journal, link, WatchState.Watching, PrPolicy.RepairLocally, clock: TimeProvider.System));
        var red = new ChecksCase { Head = f.H1, Base = f.B0 }
            .Run("9001", 1, PrCheckStatus.Completed, PrConclusion.Failure)
            .Job("12", "test", "9001", 1, PrCheckStatus.Completed, PrConclusion.Failure).ProjectExpects("test");
        var snapshot = red.Snapshot() with { Link = link.Fingerprint };
        var observed = red.Observation();
        var pull = observed.Pull.Pull;
        var ask = red.Ask() with
        {
            Snapshot = snapshot, Link = link,
            Observation = observed with { Link = link.Fingerprint, Pull = observed.Pull with
            {
                Pull = pull with { Head = pull.Head with { Repo = pull.Base.Repo } }
            } }
        };
        var decision = PullRequestChecks.Decide(ask);
        var key = Assert.Single(decision.Checks, c => c.Name == "test").Key;
        var sorted = PullRequestTriage.Sort(new(decision, ask.Observation, Profiles: [new("checks", "test")],
            Reproductions: [new(key, "checks", f.H1, f.B0, PrLocalOutcome.Failed, PrLocalOutcome.Passed)]));
        Assert.True(Assert.Single(sorted.Failures).Eligible);
        reading = new(link, snapshot, decision, sorted,
            null, PrPolicy.RepairLocally, 1, ["b.txt"]);
        var window = await Reopen();
        order = RepairOrder.Propose(window.Of("run1")!.Run, f.Owner, "repair-lead", fetch.Pins!, reading,
            Failure, ["b.txt"], "Preserve adjacent bookings", new(10, 10_000, 1));
        return window;
    }

    private LinkedRepairs RepairsFor(EngineeringRuns runs, string? crash = null) => new(runs, f.Options, at =>
    {
        if (at == "saved") created++;
        if (at == crash) throw new IOException("power lost at " + at);
    });

    private sealed class AttestedReading(PrCheckout f,
        Func<System.Diagnostics.ProcessStartInfo, CancellationToken, Task<HostDelivery>> send) : PublishReading(f), IBoundPushHost
    {
        public Task<HostDelivery> PushBoundAsync(System.Diagnostics.ProcessStartInfo command, string account, string generation, CancellationToken ct)
        {
            Assert.Equal(("me", "first"), (account, generation));
            return send(command, ct);
        }
    }

    private class PublishReading(PrCheckout f) : IPublicationHost
    {
        public Task<PublicationReading> ReadAsync(PrLink link, CancellationToken ct)
        {
            var head = f.Git(f.Remote, "rev-parse", link.HeadRef);
            return Task.FromResult(new PublicationReading(link, "up/repo", "me", "first", head, f.B0, true, false, true,
                [new(link, head, f.B0, false, "writer", null)], [], null, f.Clock.GetUtcNow(), null));
        }
        public Task<HostDelivery> CreateDraftAsync(PrLink link, DraftText text, CancellationToken ct) =>
            throw new InvalidOperationException();
    }

    private Task<RepairReading> Latest() => Task.FromResult(reading);

    [Theory]
    [InlineData("reserved")]
    [InlineData("linked")]
    [InlineData("begun")]
    [InlineData("saved")]
    [InlineData("seen")]
    [InlineData("started")]
    public async Task Three_deliveries_crash_and_two_reopens_consume_one_reservation_and_leave_parent_unchanged(string crash)
    {
        var runs = await Arrange();
        var before = runs.Of("run1")!.Run;
        var artifact = runs.Store.WriteArtifact("run1", "kept report");
        var decision = (EngineeringScheduler.Status(before), ResultDecision.Of(before).Label, before.EndedAt);
        Assert.Equal((RunStatus.Verified, ResultLabel.Verified), (decision.Item1, decision.Item2));
        await Assert.ThrowsAsync<IOException>(() => RepairsFor(runs, crash).StartAsync(order, Latest));
        var reserved = Assert.Single(journal.Read().State.Repairs);
        Assert.NotEmpty(reserved.Reservations);
        runs = await Reopen();
        var first = await RepairsFor(runs).ResumeAsync("run1", reserved.IntentId, Latest);
        runs = await Reopen();
        var duplicate = RepairOrder.Propose(runs.Of("run1")!.Run, f.Owner, "repair-lead", order.Pins, reading,
            Failure, ["b.txt"], order.Expected, order.Allowance);
        Assert.NotEqual(reserved.ChildRunId, duplicate.Intent.ChildRunId);
        var again = await RepairsFor(runs).StartAsync(duplicate, Latest);
        Assert.Equal(reserved.ChildRunId, first.RunId);
        Assert.Equal(first.RunId, again.RunId);
        Assert.Equal(1, created);
        Assert.Equal(2, runs.Store.Load().Runs.Count);
        Assert.Equal(1, again.PlanRevision);
        Assert.Equal(f.H1, again.BaseCommit);
        Assert.NotEqual(f.Local, again.BaseCommit);
        Assert.Equal("repair-lead", again.LeadSessionId);
        Assert.True(again.Limits.IndependentReview);
        Assert.Equal(10, again.Limits.BudgetMinutes);
        Assert.Equal(10_000L, again.Limits.TokenBudget);
        Assert.Equal(1, again.Limits.MaxActive);
        Assert.Equal("checks", Assert.Single(again.Checks).Id);
        Assert.Contains(again.Tasks, t => t.Kind == TaskKind.Review);
        Assert.Equal(new[] { "b.txt" }, Assert.Single(again.Tasks, t => t.Kind == TaskKind.Implementation).WriteScopes);
        Assert.Equal(reserved.Request, again.References!.Parent!.Request);
        var state = journal.Read().State;
        Assert.True(state.Start(Assert.Single(state.Repairs).IntentId)!.ChildSeen);
        var parent = runs.Of("run1")!.Run;
        Assert.Equal(RepairOutcome.Started, Assert.Single(parent.References!.Children).Outcome);
        Assert.Equal(decision, (EngineeringScheduler.Status(parent), ResultDecision.Of(parent).Label, parent.EndedAt));
        Assert.Equal("kept report", runs.Store.ReadArtifact("run1", artifact));
        Assert.Equal(before.Evidence.Select(e => e.EvidenceId), parent.Evidence.Select(e => e.EvidenceId));
        Assert.Equal(before.Attempts.Select(a => a.AttemptId), parent.Attempts.Select(a => a.AttemptId));
        Assert.Empty(again.Evidence);
        Assert.Single(again.Attempts, a => again.TaskOf(a.TaskId)?.Kind == TaskKind.Implementation);
    }

    [Fact]
    public async Task A_saved_foreign_child_is_never_adopted_or_overwritten()
    {
        var runs = await Arrange();
        await Assert.ThrowsAsync<IOException>(() => RepairsFor(runs, "begun").StartAsync(order, Latest));
        var intent = Assert.Single(journal.Read().State.Repairs);
        var other = NewRun(intent.ChildRunId);
        other.Goal = "Someone else's work";
        runs.Store.Save(other);
        await Assert.ThrowsAsync<ArgumentException>(() => RepairsFor(runs).StartAsync(order, Latest));
        Assert.Equal(other.Goal, runs.Store.Load().Runs.Single(r => r.RunId == intent.ChildRunId).Goal);
        Assert.False(journal.Read().State.Start(intent.IntentId)!.ChildSeen);
        Assert.Equal(0, created);
    }

    [Fact]
    public async Task A_second_window_at_the_reservation_barrier_cannot_start_a_second_child()
    {
        var runs = await Arrange();
        var other = new EngineeringRuns(f.State);
        Assert.Empty(await other.OpenAsync());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Task.Run(() => new LinkedRepairs(other, f.Options, at =>
        {
            if (at != "reserved") return;
            entered.TrySetResult();
            resume.Task.GetAwaiter().GetResult();
        }).StartAsync(order, Latest));
        try
        {
            Assert.Same(entered.Task, await Task.WhenAny(entered.Task, first));
            await Assert.ThrowsAsync<ArgumentException>(() => RepairsFor(runs).StartAsync(order, Latest));
        }
        finally { resume.TrySetResult(); }
        Assert.Equal((await first).RunId, Assert.Single(journal.Read().State.Repairs).ChildRunId);
        Assert.Equal(2, runs.Store.Load().Runs.Count);
        foreach (var run in other.All) await other.Of(run.RunId)!.DisposeAsync();
    }

    [Fact]
    public async Task Changed_head_closed_pull_removed_scope_and_revoked_grant_keep_the_local_work()
    {
        var runs = await Arrange();
        var repairs = RepairsFor(runs);
        var original = reading;
        foreach (var changed in new[]
        {
            original with { Snapshot = original.Snapshot with { Head = f.Local } },
            original with { Snapshot = original.Snapshot with { Base = f.Local } },
            original with { Snapshot = original.Snapshot with { Lifecycle = PrLifecycle.Closed } },
            original with { AllowedFiles = [] },
            original with { PolicyVersion = 2 },
            original with { Policy = PrPolicy.Observe },
        })
        {
            reading = changed;
            await Assert.ThrowsAsync<ArgumentException>(() => repairs.StartAsync(order, Latest));
        }
        Assert.Empty(journal.Read().State.Repairs);
        reading = original;
        var child = await repairs.StartAsync(order, Latest);
        var report = runs.Store.WriteArtifact(child.RunId, "work in progress");
        var pending = await repairs.AssessAsync(child.RunId, Latest);
        Assert.False(pending.Ready);
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(pending.Findings).Reason));
        reading = original with { Snapshot = original.Snapshot with { Head = f.Local } };
        var stopped = await repairs.AssessAsync(child.RunId, Latest);
        Assert.False(stopped.Ready);
        Assert.Equal(RepairOutcome.Superseded, Assert.Single(stopped.Findings).Outcome);
        Assert.Equal(RepairOutcome.Superseded, Assert.Single(journal.Read().State.Repairs).Outcome);
        Assert.Equal(RepairOutcome.Superseded, Assert.Single(runs.Of("run1")!.Run.References!.Children).Outcome);
        Assert.Equal("work in progress", runs.Store.ReadArtifact(child.RunId, report));
        Assert.NotNull(runs.Of(child.RunId));
    }

    [Fact]
    public async Task The_planner_holds_infrastructure_forks_unreproduced_and_protected_edits()
    {
        var runs = await Arrange();
        var parent = runs.Of("run1")!.Run;
        RepairOrder PlanFor(RepairReading now, string file = "b.txt") =>
            RepairOrder.Propose(parent, f.Owner, "repair-lead", order.Pins, now, Failure, [file], "Preserve adjacent bookings", new(10, 10_000, 1));
        var failure = Assert.Single(reading.Triage.Failures);
        foreach (var other in new[]
        {
            failure with { Eligible = false, Kind = PrFailureKind.Environment },
            failure with { Eligible = false, Hold = PrRepairHold.NotReproduced },
            failure with { Profile = "different" },
            failure with { Ref = Failure with { Version = "new" } },
        })
            Assert.Throws<ArgumentException>(() => PlanFor(reading with { Triage = reading.Triage with { Failures = [other] } }));
        Assert.Throws<ArgumentException>(() => PlanFor(reading with { Link = f.Binding(HeadKind.Fork).Link }));
        foreach (var path in new[] { ".github/workflows/test.yml", "grade.sh", ".env", "packages.lock.json", "test.runsettings", "src/", "B.txt" })
            Assert.Throws<ArgumentException>(() => PlanFor(path == "B.txt" ? reading : reading with { AllowedFiles = [path] }, path));
        Assert.Equal(order.Intent.Request, PlanFor(reading).Intent.Request);
        Assert.Empty(journal.Read().State.Repairs);
    }

    [Fact]
    public async Task A_child_cannot_widen_the_plan_or_take_a_fresh_budget_on_another_head()
    {
        var runs = await Arrange();
        var child = await RepairsFor(runs).StartAsync(order, Latest);
        var plan = Plan("wider");
        Assert.Contains(PlanValidator.Validate(child, plan, () => "t").Errors, e => e.Contains("approved for this repair"));
        Assert.Empty(PlanValidator.Validate(child, order.Plan(child), () => Guid.NewGuid().ToString("N")).Errors);
        var change = await runs.Of(child.RunId)!.SendAsync(new SubmitPlan("change", 1, plan));
        Assert.False(change.Ok);
        Assert.Contains("repair", change.Message, StringComparison.OrdinalIgnoreCase);
        plan.Tasks![0].WriteScopes = [];
        Assert.False((await runs.Of(child.RunId)!.SendAsync(new SubmitPlan("all", 1, plan))).Ok);
        Assert.Equal(1, runs.Of(child.RunId)!.Run.PlanRevision);
        var parent = runs.Of("run1")!.Run;
        var next = reading with { Snapshot = reading.Snapshot with { Head = f.Local } };
        var spent = Assert.Single(parent.References!.Children);
        Assert.Equal(10_000L, spent.Allowance!.Tokens);
        Assert.Throws<ArgumentException>(() => RepairOrder.CheckBudget(parent, new(5, 91_000, 1)));
        Assert.Throws<ArgumentException>(() => RepairOrder.CheckBudget(parent, new(55, 1_000, 1)));
        Assert.Throws<ArgumentException>(() => RepairOrder.CheckBudget(parent, new(5, 1_000, 2)));
        RepairOrder.CheckBudget(parent, new(5, 1_000, 1));
        Assert.NotEqual(next.Snapshot.Head, spent.Head);
    }

    [Fact]
    public async Task Preview_lead_trust_and_retention_are_checked_before_a_child_can_exist()
    {
        var runs = await Arrange();
        var gate = Path.Combine(f.State, EngineeringFeature.FileName);
        File.WriteAllText(gate, "{}");
        await Assert.ThrowsAsync<ArgumentException>(() => RepairsFor(runs).StartAsync(order, Latest));
        File.WriteAllText(gate, """{"preview":true}""");
        await runs.StartAsync("repair-lead", f.Owner, new("other", [new() { Id = "w", Command = "codex", Writes = true }], []));
        await Assert.ThrowsAsync<ArgumentException>(() => RepairsFor(runs).StartAsync(order, Latest));
        var independent = RepairOrder.Propose(runs.Of("run1")!.Run, f.Owner, "free", order.Pins, reading, Failure, ["b.txt"], "Preserve adjacent bookings", new(10, 10_000, 1));
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        await Assert.ThrowsAsync<ArgumentException>(() => RepairsFor(runs).StartAsync(independent, Latest));
        await f.TrustAsync();
        f.Git(f.Owner, "update-ref", order.Pins.Head.Ref, f.Local);
        await Assert.ThrowsAsync<ArgumentException>(() => RepairsFor(runs).StartAsync(independent, Latest));
        Assert.Empty(journal.Read().State.Repairs);
        Assert.Equal(0, created);
    }
    [Fact]
    public async Task A_changed_proposal_after_reservation_releases_the_link_without_starting_a_child()
    {
        var runs = await Arrange();
        await Assert.ThrowsAsync<IOException>(() => RepairsFor(runs, "linked").StartAsync(order, Latest));
        var id = Assert.Single(journal.Read().State.Repairs).IntentId;
        reading = reading with { AllowedFiles = ["b.txt", "extra.txt"] };
        runs = await Reopen();
        await Assert.ThrowsAsync<ArgumentException>(() => RepairsFor(runs).ResumeAsync("run1", id, Latest));
        Assert.Equal(RepairOutcome.Superseded, Assert.Single(journal.Read().State.Repairs).Outcome);
        Assert.Equal(RepairOutcome.Superseded, Assert.Single(runs.Of("run1")!.Run.References!.Children).Outcome);
        Assert.Single(runs.Store.Load().Runs);
        Assert.Equal(0, created);
    }

    [Fact]
    public async Task Even_a_descendant_of_an_approved_file_and_an_incomplete_file_list_fail_hand_in()
    {
        var runs = await Arrange();
        var child = await RepairsFor(runs).StartAsync(order, Latest);
        var coordinator = runs.Of(child.RunId)!;
        var a = Assert.Single(child.Attempts);
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "fixed\n"));
        var tree = (await CandidateBuilder.TreeOfAsync(f.Owner, candidate))!;
        Ok(await coordinator.SendAsync(new Prepared(a.AttemptId, candidate, tree)));
        Ok(await coordinator.SendAsync(new SubmitResult("submit", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done")));
        foreach (var paths in new string[][] { ["b.txt/file"], ["B.txt"], ["b.txt", "other"] })
            Refused("repair_scope", await coordinator.SendAsync(new Freeze(a.AttemptId, candidate, tree, paths, paths.Length)));
        Refused("repair_scope", await coordinator.SendAsync(new Freeze(a.AttemptId, candidate, tree, ["b.txt"], 2)));
        Ok(await coordinator.SendAsync(new Freeze(a.AttemptId, candidate, tree, ["b.txt"], 1)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_grant_uses_the_linked_child_review_and_exact_push_and_advances_only_on_its_receipt(bool attestedAtSend)
    {
        var runs = await Arrange();
        var before = f.Snapshot();
        var parent = runs.Of("run1")!.Run;
        var repairs = RepairsFor(runs);
        var link = reading.Link;
        reading = reading with { Policy = PrPolicy.PublishRepairs };
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown, clock: TimeProvider.System)));
        Ok(Set(journal, link, WatchState.Watching, reading.Policy, clock: TimeProvider.System));
        var seen = new AutomationObservation("me", "writer", "ci", order.Configuration, "first", f.H1, f.B0,
            "failing", "booking", ["b.txt"], true, true, false);
        var grant = new RepairGrant(link.Fingerprint, reading.Policy, seen.Account, f.H1, f.B0, seen.Generation,
            [seen.Author], [seen.Producer], ["b.txt"], [seen.Profile], order.Allowance, 2, DateTime.UtcNow.AddHours(1));
        var pushes = 0;
        string? fixedAt = null;
        var provider = new AttestedReading(f, (info, stop) =>
        {
            Assert.Equal(fixedAt + ":" + link.HeadRef, info.ArgumentList.Last());
            pushes++;
            info.Environment["GIT_ALLOW_PROTOCOL"] = "file";
            info.ArgumentList[^2] = f.Remote;
            return PublicationGit.RunAsync(info, stop);
        });
        async Task<PublicationService> Publish(EngineeringRun child, CancellationToken ct)
        {
            var pins = LinkedRepairs.ChildPins(child.Repair!);
            var combination = await PullRequestCombinations.PrepareAsync(heads, f.Owner, child.RunId, "publication", pins, fixedAt!);
            var target = new PublicationTarget(f.Binding() with { Link = link }, "origin", ["b.txt"], pins, combination);
            return new(runs.Store, f.Options, () => runs.Of(child.RunId)!.Run, target,
                attestedAtSend ? provider : new PublishReading(f),
                (_, _) => throw new InvalidOperationException("Grant fell back to ordinary Git."), _ => parent);
        }
        var host = new LinkedAutomationHost(runs, repairs, _ => Task.FromResult(seen),
            (reservation, _) => Task.FromResult(RepairOrder.Propose(parent, f.Owner, order.Lead, order.Pins, reading,
                Failure, reservation.Scope, order.Expected, reservation.Allowance, reservation.Attempt)),
            _ => Latest(), Publish, async (id, ct) =>
            {
                fixedAt = await WriteAndReview(runs, repairs, runs.Of(id)!.Run);
            }, provider);
        var automation = new ProjectAutomation(f.State, journal, link, new byte[32], host);
        automation.Approve(grant, seen, Acting(ProjectAutomation.GrantAct, automation.Subject(grant), TimeProvider.System));
        var done = await automation.TickAsync();
        if (!attestedAtSend)
        {
            Assert.True(done.NeedsPerson, done.Reason);
            Assert.Equal((1, 0), (created, pushes));
            Assert.Equal(f.H1, f.Git(f.Remote, "rev-parse", link.HeadRef));
            Assert.DoesNotContain(journal.Read().State.Actions, a => a.Operation == ActionOperation.Push);
            f.Untouched(before);
            return;
        }
        Assert.True(done.State == "waiting", done.Reason);
        Assert.Equal((1, 1, 1), (created, pushes, done.Spent));
        Assert.NotNull(fixedAt);
        Assert.Equal(fixedAt, done.Head);
        Assert.Equal(fixedAt, f.Git(f.Remote, "rev-parse", link.HeadRef));
        var action = Assert.Single(journal.Read().State.Actions, a => a.Operation == ActionOperation.Push);
        Assert.Equal(AuthorizationKind.Grant, action.Authorization.Kind);
        Assert.Equal(DispatchStatus.Confirmed, action.Status);
        Assert.Equal(fixedAt, action.Receipt!.Value);
        f.Untouched(before);
    }

    private async Task<string> WriteAndReview(EngineeringRuns runs, LinkedRepairs repairs, EngineeringRun child)
    {
        var coordinator = runs.Of(child.RunId)!;
        EngineeringAttempt At(string kind) => coordinator.Run.Attempt(coordinator.Run.Tasks.Single(t => t.Kind == kind).CurrentAttemptId)!;
        async Task Send(EngineeringCommand command) => Ok(await coordinator.SendAsync(command));

        var writer = At(TaskKind.Implementation);
        var candidate = f.CommitOn(f.Owner, f.H1, ("b.txt", "fixed\n"));
        var tree = (await CandidateBuilder.TreeOfAsync(f.Owner, candidate))!;
        await Send(new Prepared(writer.AttemptId, candidate, tree));
        await Send(new SubmitResult("wrote", writer.WorkerId, writer.TaskId, writer.AttemptId, writer.HandoffId, "fixed"));
        await Send(new Freeze(writer.AttemptId, candidate, tree, ["b.txt"], 1));
        await Send(new ConfirmResult("confirm", writer.WorkerId, writer.TaskId, writer.AttemptId, writer.HandoffId,
            EngineeringScheduler.CaptureToken(At(TaskKind.Implementation))!));
        await Send(new Capture(At(TaskKind.Integration).AttemptId, candidate, OutputTree: tree));
        await Send(new RecordPreflight(new EngineeringPreflight { Id = "initial", Checks =
            [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Failed }] }));
        // Synthetic local result and review; the PR combination below uses the real retained Git objects.
        var pass = new EngineeringEvidence
        {
            EvidenceId = "passed", RunId = child.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1,
            CandidateCommit = candidate, TreeId = tree, PlanRevision = 1, Outcome = CheckOutcome.Passed, BaselineId = "initial",
            Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 3,
                Passed = 3, Failed = 0, Counted = Counting.Report, NamesRef = "tests", Outcome = StepOutcome.Passed, Origin = SeenStrictly.Origin() }]
        };
        await Send(new RecordChecks(At(TaskKind.Verification).AttemptId, [pass]));
        Assert.False((await repairs.AssessAsync(child.RunId, Latest)).Ready);
        var reviewer = At(TaskKind.Review);
        await Send(new Provisioned(reviewer.AttemptId, Path.Combine(f.State, "review"), candidate, Launch: SeenStrictly.Launch()));
        await Send(new SubmitResult("reviewed", reviewer.WorkerId, reviewer.TaskId, reviewer.AttemptId, reviewer.HandoffId, "clean", EngineeringScheduler.Clean));
        await Send(new Capture(reviewer.AttemptId, null, Unchanged: true));
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(coordinator.Run).Label);
        Assert.False((await repairs.AssessAsync(child.RunId, Latest)).Ready);
        return candidate;
    }

    [Fact]
    public async Task Clean_reviews_and_a_real_target_check_are_needed_before_the_repair_can_advance()
    {
        var runs = await Arrange();
        var before = f.Snapshot();
        var repairs = RepairsFor(runs);
        var child = await repairs.StartAsync(order, Latest);
        var coordinator = runs.Of(child.RunId)!;
        var candidate = await WriteAndReview(runs, repairs, child);
        await repairs.CheckCombinationAsync(child.RunId, Latest);
        var landing = Assert.Single(coordinator.Run.Landings);
        Assert.True(landing.Takeable, landing.Note);
        Assert.Equal(f.B0, landing.Tip);
        var report = await repairs.AssessAsync(child.RunId, Latest);
        Assert.True(report.Ready, Assert.Single(report.Findings).Reason);
        Assert.Equal(candidate, report.Candidate);
        Assert.Equal(ReviewFact.Clean, report.Review);
        Assert.Equal(RepairOutcome.Repaired, Assert.Single(report.Findings).Outcome);
        Assert.Equal(RepairOutcome.Repaired, Assert.Single(runs.Of("run1")!.Run.References!.Children).Outcome);
        var prior = reading;
        reading = reading with { Snapshot = reading.Snapshot with { Base = f.Local } };
        Assert.False((await repairs.AssessAsync(child.RunId, Latest)).Ready);
        f.Untouched(before);

        // G7 publishes only a child that still inherits the same parent requirements.
        var link = prior.Link;
        var pins = LinkedRepairs.ChildPins(order);
        Ok(Set(journal, link, WatchState.Watching, PrPolicy.PublishRepairs, clock: TimeProvider.System));
        var combination = await PullRequestCombinations.PrepareAsync(heads, f.Owner, child.RunId, "publication", pins, candidate);
        var target = new PublicationTarget(f.Binding() with { Link = link }, "origin", ["b.txt"], pins, combination);
        var parent = runs.Of("run1")!.Run;
        var publication = new PublicationService(runs.Store, f.Options, () => coordinator.Run, target,
            new PublishReading(f), parent: _ => parent);
        var preview = await publication.PreviewAsync(ActionOperation.Push, "publish1");
        Assert.Equal(candidate, preview.Intent.Commit);
        parent.Checks.Clear();
        await Assert.ThrowsAsync<ArgumentException>(() => publication.PreviewAsync(ActionOperation.Push, "publish2"));
        f.Untouched(before);
    }

    [Fact]
    public async Task Budget_for_attempts_and_retries_does_not_reset_when_a_child_is_interrupted()
    {
        var runs = await Arrange();
        var child = await RepairsFor(runs).StartAsync(order, Latest);
        var parent = runs.Of("run1")!.Run;
        Assert.Throws<ArgumentException>(() => RepairOrder.CheckBudget(parent, new(5, 1000, 1, Attempts: 2)));
        RepairOrder.CheckBudget(parent, new(5, 1000, 1, Attempts: 1));
        runs = await Reopen();
        var repair = runs.Of(child.RunId)!;
        var task = Assert.Single(repair.Run.Tasks, t => t.Kind == TaskKind.Implementation);
        Assert.Equal(WorkStatus.Interrupted, task.Status);
        Refused("repair_attempts", await repair.SendAsync(new Release(task.Id, DecisionBinding.Of(repair.Run, task))));
        Assert.Single(repair.Run.Attempts);
    }

    [Fact]
    public async Task A_request_needs_a_frozen_failing_example_and_does_not_insert_review_text_in_the_task()
    {
        var runs = await Arrange();
        var parent = runs.Of("run1")!.Run.Copy();
        var sample = new FeedbackCase
        {
            Head = f.H1, Base = f.B0, Link = reading.Link, ObservedLink = reading.Snapshot.Link,
            Changes = new(f.H1, f.B0, [new(FeedbackCase.Bookings, null, [new("RIGHT", 30, 50)])])
        }.Review("801", FeedbackCase.Reviewer, PrReviewState.ChangesRequested)
         .Thread("T1", "301", FeedbackCase.Reviewer);
        var observation = sample.Observation();
        var pull = observation.Pull.Pull;
        var snapshot = sample.Snapshot() with { Link = reading.Snapshot.Link };
        var feedback = PullRequestFeedback.Sort(sample.Ask() with
        {
            Snapshot = snapshot,
            Observation = observation with { Pull = observation.Pull with
            {
                Pull = pull with { Head = pull.Head with { Repo = pull.Base.Repo } }
            } }
        });
        var thread = Assert.Single(Assert.Single(feedback.Proposals).Feedback);
        var now = reading with { Feedback = feedback, Snapshot = snapshot, AllowedFiles = [FeedbackCase.Bookings],
            Checks = reading.Checks with { Snapshot = snapshot.Fingerprint } };
        var set = new AcceptanceStore(runs.Store).Keep(parent.RunId, AcceptanceKind.BugFix, parent.BaseCommit,
            new("dotnet", ["{report}"]), [new("adjacent", order.Expected)], [("judge.cs", "// frozen")], [], [f.Owner]);
        parent.Acceptance.Add(set);
        RepairOrder Propose() => RepairOrder.Propose(parent, f.Owner, order.Lead, order.Pins, now, thread,
            [FeedbackCase.Bookings], order.Expected, order.Allowance);
        Assert.Throws<ArgumentException>(Propose);
        var failed = new BehaviourEvidence(set.Version, set.Identity, f.H1, order.Pins.Head.Tree, BehaviourRole.Candidate,
            BehaviourOutcome.FailedExpectation, 1, "adjacent", null, null, DateTime.UtcNow, new([], ["adjacent"], []));
        parent.Behaviour.Add(failed with { Tree = "wrong" });
        Assert.Throws<ArgumentException>(Propose);
        parent.Behaviour.Add(failed);
        var proposal = Propose();
        Assert.Equal(thread, Assert.Single(proposal.Intent.Feedback));
        var task = Assert.Single(proposal.Plan(parent).Tasks!);
        Assert.Equal(order.Expected, Assert.Single(task.Acceptance!));
        Assert.DoesNotContain(FeedbackCase.Asked, task.Title);
        var start = runs.RepairStart(parent, proposal);
        Assert.Equal("// frozen", Assert.Single(start.Acceptance!.Evaluator!).Text);
        File.WriteAllText(Path.Combine(new AcceptanceStore(runs.Store).FolderOf(parent.RunId, set.Version), "judge.cs"), "// changed");
        Assert.Throws<ArgumentException>(() => runs.RepairStart(parent, proposal));
    }

    [Fact]
    public void A_child_gets_the_current_booking_requirement_but_no_parent_application_credit()
    {
        var trusted = EngineeringApplicationHttpSampleTests.Trusted();
        trusted = trusted with { Profiles = [trusted.Profiles.First()], Drivers = [trusted.Drivers.First()] };
        var store = new EngineeringStore(f.State);
        var parent = NewRun();
        parent.RepoIdentity = f.Owner;
        var checks = new ApplicationChecks(store, parent, trusted);
        checks.Start(parent, new([new(EngineeringApplicationHttpSampleTests.Case("contained").ToJsonString(), New: true)]));
        var child = NewRun("repair");
        child.RepoIdentity = f.Owner;
        child.BaseCommit = f.H1;
        var childChecks = new ApplicationChecks(store, child, trusted);
        childChecks.Start(child, checks.ForRepair(parent));
        Assert.True(checks.SameRequirements(parent, childChecks, child));
        Assert.Equal(Assert.Single(parent.Applications!.New), Assert.Single(child.Applications!.New));
        Assert.NotEqual(Assert.Single(parent.References!.Scenarios).Approval, Assert.Single(child.References!.Scenarios).Approval);
        Assert.Empty(child.Applications.Goes);
        Assert.False(EngineeringApplications.Passed(child));
        child.Applications.New.Clear();
        Assert.False(checks.SameRequirements(parent, childChecks, child));
    }

    [Fact]
    public async Task A_failed_initial_plan_save_does_not_launch_and_can_be_retried_in_the_same_window()
    {
        var runs = await Arrange();
        await runs.Of("run1")!.DisposeAsync();
        var failed = false;
        var attached = new List<string>();
        var next = new EngineeringRuns(f.State, attach: c =>
        {
            if (c.Run.Repair == null) return;
            Assert.Equal(1, c.Run.PlanRevision);
            attached.Add(c.Run.RunId);
        }, save: run =>
        {
            if (run.Repair != null && run.PlanRevision > 0 && !failed)
            {
                failed = true;
                throw new IOException("plan save refused");
            }
            return runs.Store.SaveAsync(run);
        });
        Assert.Empty(await next.OpenAsync());
        var repairs = RepairsFor(next);
        await Assert.ThrowsAsync<ArgumentException>(() => repairs.StartAsync(order, Latest));
        Assert.True(failed);
        Assert.Empty(attached);
        Assert.Empty(runs.Store.Load().Runs.Single(r => r.Repair != null).Attempts);
        var child = await repairs.ResumeAsync("run1", order.Intent.IntentId, Latest);
        Assert.Equal(child.RunId, Assert.Single(attached));
        Assert.Single(child.Attempts);
        Assert.Equal(1, created);
        foreach (var run in next.All) await next.Of(run.RunId)!.DisposeAsync();
    }

    [Fact]
    public async Task An_unrelated_delivery_cannot_replace_a_saved_order_by_reusing_its_intent_id()
    {
        var runs = await Arrange();
        await Assert.ThrowsAsync<IOException>(() => RepairsFor(runs, "reserved").StartAsync(order, Latest));
        var other = RepairOrder.Propose(runs.Of("run1")!.Run, f.Owner, order.Lead, order.Pins, reading, Failure,
            ["b.txt"], order.Expected, order.Allowance, attempt: 2);
        var reused = other with { Intent = other.Intent with { IntentId = order.Intent.IntentId } };
        await Assert.ThrowsAsync<ArgumentException>(() => RepairsFor(runs).StartAsync(reused, Latest));
        var child = await RepairsFor(runs).ResumeAsync("run1", order.Intent.IntentId, Latest);
        Assert.Equal(order.Intent.ChildRunId, child.RunId);
        Assert.Equal(1, created);
    }
}
