using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Journal;
using Xunit.Abstractions;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>
/// What a run keeps of the scenarios approved for its running application and of what was seen of them (by
/// reference, through commands taken in the run's own turn), and what opening a run again does with it: a run kept
/// before any of this is asked nothing and credited with nothing, what a run required and never saw stays missing,
/// one reservation is one go of a driver wherever LlamaTree was cut off, and a run from a newer LlamaTree is left as it is.
/// </summary>
public class EngineeringApplicationReferenceTests(ITestOutputHelper output)
{
    private static async Task<EngineeringCoordinator> RunAsync(Func<EngineeringRun, Task>? save = null, bool approved = true)
    {
        var run = new EngineeringCoordinator(NewRun(), Scheduler(), save: save);
        Ok(await run.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
        if (approved) Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, 0, Scenario())));
        return run;
    }

    private static RecordAppEvidence Seen(EngineeringRun run, string request, params AppEvidenceRef[] evidence) =>
        new(request, ReferenceActor.Host, run.PlanRevision, evidence.Length > 0 ? evidence[0].AttemptId : Go(run).AttemptId, evidence);

    private static string Commit => FactFixtures.Evidence().Commit;

    // ---------------------------------------------------------------- approving a scenario

    [Fact]
    public async Task A_scenario_is_approved_by_the_owner_or_a_test_designer_and_never_by_whoever_writes()
    {
        await using var run = await RunAsync(approved: false);
        var writer = "worker:" + Go(run.Run).WorkerId;
        var scenario = Scenario();
        Assert.Equal(("booking.overlap", 1, true, AppAuthorityRole.Owner, "approval-1"), (scenario.Id, scenario.Version, scenario.Required, scenario.Role, scenario.Approval));
        Assert.Empty(EngineeringReferences.Approved(run.Run));

        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-1", writer, 0, scenario)));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-1", writer, 0, Scenario(s => s.Approve(AppAuthorityRole.TestDesigner, "approval-2")))));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-1", EngineeringScheduler.Lead, 0, scenario)));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Host, 0, scenario)));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-1", "worker:nobody", 0, scenario)));
        // Someone who reviews and writes nothing approves as a test designer, and can't claim to be the owner.
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-1", "worker:designer", 0, scenario)));
        Refused(EngineeringReferences.RequestRequired, await run.SendAsync(new ApproveScenario("", ReferenceActor.Person, 0, scenario)));
        Assert.Null(run.Run.References);

        // A scenario nobody pinned and approved has no reference at all.
        Assert.NotNull(ScenarioRef.Of(FactFixtures.Spec()).Problem);
        var loose = Scenario();
        loose.Digest = "booking.overlap";
        Refused(EngineeringReferences.InvalidReference, await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, 0, loose)));

        Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, 0, scenario)));
        var kept = Assert.Single(EngineeringReferences.Approved(run.Run));
        Assert.Equal((scenario.Id, scenario.Version, scenario.Digest, 1), (kept.Id, kept.Version, kept.Digest, run.Run.References!.Revision));
        Assert.NotNull(kept.At);
        Ok(await run.SendAsync(new ApproveScenario("approve-2", "worker:designer", 1, Scenario(s => (s with { Id = "booking.adjacent" }).Approve(AppAuthorityRole.TestDesigner, "approval-2")))));
        Assert.Equal(["booking.adjacent", "booking.overlap"], EngineeringReferences.Approved(run.Run).Select(s => s.Id).Order());
    }

    [Fact]
    public async Task An_approval_made_on_an_earlier_state_or_of_an_earlier_version_is_refused()
    {
        await using var run = await RunAsync();
        var first = Scenario();
        var second = Scenario(s => (s with { Version = 2, Required = false }).Approve(AppAuthorityRole.Owner, "approval-3"));
        Assert.NotEqual(first.Digest, second.Digest);   // required made optional is another scenario

        // An editor that read the references before the last change decided on something that is no longer there.
        Refused(EngineeringReferences.StaleReferences, await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 0, second)));
        // The same version with other contents is not that version; nor does a version come back once a later one is approved.
        var edited = Scenario(s => s with { TimeoutSeconds = 60 });
        Refused(EngineeringReferences.ScenarioChanged, await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 1, edited)));
        Ok(await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 1, second)));
        Refused(EngineeringReferences.StaleScenario, await run.SendAsync(new ApproveScenario("approve-3", ReferenceActor.Person, 2, first)));
        // The very approval again, under another request: it is there, and nothing changes.
        var revision = run.Run.References!.Revision;
        Ok(await run.SendAsync(new ApproveScenario("approve-2-again", ReferenceActor.Person, 2, second)));
        Assert.Equal((revision, 2), (run.Run.References.Revision, run.Run.References.Scenarios.Count));

        var now = Assert.Single(EngineeringReferences.Approved(run.Run));
        Assert.Equal((2, false, second.Digest), (now.Version, now.Required, now.Digest));
        // Nothing seen of the first version says anything of the second: evidence of it is no longer taken, and none is carried over.
        Refused(EngineeringReferences.StaleScenario, await run.SendAsync(Seen(run.Run, "seen-1", Evidence(run.Run))));
        Assert.Empty(run.Run.References.Evidence);
    }

    // ---------------------------------------------------------------- what was seen of the application

    [Fact]
    public async Task What_was_seen_of_the_application_is_recorded_by_llamatree_for_the_go_and_the_plan_it_was_seen_under()
    {
        await using var run = await RunAsync();
        var seen = Evidence(run.Run);
        var writer = "worker:" + Go(run.Run).WorkerId;

        // The work under test never says what was seen of it, and neither does the lead or the person.
        foreach (var actor in new[] { writer, "worker:designer", EngineeringScheduler.Lead, ReferenceActor.Person })
            Refused(EngineeringReferences.NotAllowed, await run.SendAsync(Seen(run.Run, "seen-1", seen) with { Actor = actor }));
        Refused(EngineeringReferences.RequestRequired, await run.SendAsync(Seen(run.Run, "", seen)));
        Refused(EngineeringReferences.StalePlan, await run.SendAsync(Seen(run.Run, "seen-1", seen) with { PlanRevision = run.Run.PlanRevision - 1 }));
        Refused(EngineeringReferences.LateAttempt, await run.SendAsync(Seen(run.Run, "seen-1", seen) with { AttemptId = "no-such-go" }));
        Refused(EngineeringReferences.LateAttempt, await run.SendAsync(Seen(run.Run, "seen-1", Evidence(run.Run, e => e with { AttemptId = "another-go" }))));   // not of the go it is recorded for
        Refused(EngineeringScheduler.WrongRun, await run.SendAsync(Seen(run.Run, "seen-1", Evidence(run.Run, e => e with { RunId = "run9" }))));
        Refused(EngineeringReferences.UnapprovedScenario, await run.SendAsync(Seen(run.Run, "seen-1", Evidence(run.Run, e => e with { Scenario = "booking.adjacent" }))));
        Refused(EngineeringReferences.StaleScenario, await run.SendAsync(Seen(run.Run, "seen-1", Evidence(run.Run, e => e with { Spec = FactFixtures.Evidence().Environment }))));   // another digest than the one approved
        var loose = Evidence(run.Run);
        loose.Commit = "5e4d3c2";
        Refused(EngineeringReferences.InvalidReference, await run.SendAsync(Seen(run.Run, "seen-1", loose)));
        Refused(EngineeringReferences.InvalidReference, await run.SendAsync(Seen(run.Run, "seen-1")));   // nothing at all
        Assert.Empty(run.Run.References!.Evidence);

        var version = Ok(await run.SendAsync(Seen(run.Run, "seen-1", seen))).Version;
        var kept = Assert.Single(run.Run.References.Evidence);
        Assert.Equal((seen.EvidenceId, seen.Fingerprint, seen.InvocationId, AppCompletion.Complete), (kept.EvidenceId, kept.Fingerprint, kept.InvocationId, kept.Completion));
        Assert.NotNull(kept.At);

        // Delivered again: the same request is answered as it was, and the same evidence under another request is one piece of evidence.
        Assert.True(Ok(await run.SendAsync(Seen(run.Run, "seen-1", seen))).Replayed);
        Refused("request_reused", await run.SendAsync(Seen(run.Run, "seen-1", Evidence(run.Run, e => e with { EvidenceId = "app-evidence-2", InvocationId = "invocation-2" }))));
        Ok(await run.SendAsync(Seen(run.Run, "seen-2", seen)));
        Assert.Equal((1, version), (run.Run.References.Evidence.Count, run.Run.Version));
        // The same id for something that says otherwise is not the same evidence, and doesn't replace it.
        Refused(EngineeringReferences.EvidenceChanged, await run.SendAsync(Seen(run.Run, "seen-3", Evidence(run.Run, e => e with { Completion = AppCompletion.Interrupted }))));
        Assert.Equal(seen.Fingerprint, Assert.Single(run.Run.References.Evidence).Fingerprint);

        // The reference says what it was a go at and how the go ended. It says nothing of whether the application did right, and nothing reads it as a result.
        Assert.Empty(run.Run.Evidence);
        Assert.Equal(ResultLabel.None, ResultDecision.Of(run.Run).Label);
        Assert.DoesNotContain("passed", run.Run.Receipt(ReferenceActor.Host, "seen-1")!.Body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task What_arrives_for_a_go_that_was_given_out_again_is_not_recorded_for_the_new_one()
    {
        await using var run = await RunAsync();
        var first = Go(run.Run);
        var late = Evidence(run.Run);
        // The go fails for a passing reason and the task is given out again.
        Ok(await run.SendAsync(new Fail(first.AttemptId, "The session was lost.", Transient: true)));
        var second = Go(run.Run);
        Assert.NotEqual(first.AttemptId, second.AttemptId);

        Refused(EngineeringReferences.LateAttempt, await run.SendAsync(Seen(run.Run, "seen-1", late)));
        Refused(EngineeringReferences.LateAttempt, await run.SendAsync(Seen(run.Run, "seen-1", late) with { AttemptId = second.AttemptId }));   // nor passed off as the new go's
        Assert.Empty(run.Run.References!.Evidence);
        Ok(await run.SendAsync(Seen(run.Run, "seen-2", Evidence(run.Run, e => e with { EvidenceId = "app-evidence-2", InvocationId = "invocation-2" }))));
        Assert.Equal(second.AttemptId, Assert.Single(run.Run.References.Evidence).AttemptId);
    }

    [Fact]
    public async Task What_a_run_required_and_was_never_shown_stays_missing()
    {
        await using var run = await RunAsync();
        Assert.Equal("booking.overlap", Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit)).Id);

        // A go that didn't reach its end shows nothing; neither does one of another commit, or one for something else.
        Ok(await run.SendAsync(Seen(run.Run, "seen-1", Evidence(run.Run, e => e with { EvidenceId = "app-evidence-2", InvocationId = "invocation-2", Completion = AppCompletion.Interrupted }))));
        Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit));
        Ok(await run.SendAsync(Seen(run.Run, "seen-2", Evidence(run.Run))));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit));
        Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, FactFixtures.Evidence().Tree));     // the same files under another name are another commit
        Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Baseline, Commit));

        // Made optional, it is asked for no longer; what was seen of the version before stays what it was.
        Ok(await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 1, Scenario(s => (s with { Version = 2, Required = false }).Approve(AppAuthorityRole.Owner, "approval-3")))));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit));
        Assert.Equal(2, run.Run.References!.Evidence.Count);
    }

    // ---------------------------------------------------------------- one go of a driver for a reservation

    [Fact]
    public void A_go_of_a_driver_is_reserved_once_for_what_it_is_needed_for_and_started_once()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var wanted = Invocation(NewRunPlanned());
        Ok(journal.ReserveInvocation(wanted));

        // The same need asked for again, by this window or another under ids of its own, is the reservation that is kept.
        Assert.True(Ok(journal.ReserveInvocation(wanted)).Replayed);
        var again = Ok(Open(temp).ReserveInvocation(wanted with { Reservation = "reservation-app-2", InvocationId = "invocation-2" }));
        Assert.Equal((true, wanted.Reservation), (again.Replayed, again.Subject));
        Refused(JournalCode.Conflict, journal.ReserveInvocation(wanted with { Scenario = "booking.adjacent" }));                        // the same reservation for something else
        Refused(JournalCode.Conflict, journal.ReserveInvocation(wanted with { Reservation = "reservation-app-3", Go = 2 }));            // another need under a go's id that is taken
        Refused(JournalCode.Invalid, journal.ReserveInvocation(wanted with { Reservation = "reservation-app-3", InvocationId = "invocation-3", State = InvocationState.Started }));

        Refused(JournalCode.WrongState, journal.EndInvocation(wanted.Reservation, InvocationState.Finished, "app-evidence-1", FactFixtures.Evidence().Fingerprint));   // not before it was started
        Ok(journal.BeginInvocation(wanted.Reservation, Start(journal)));
        // Being told once is the only leave to start it: asked again, by anyone, the answer is never "go on".
        Refused(JournalCode.WrongState, journal.BeginInvocation(wanted.Reservation, Start(journal)));
        Refused(JournalCode.WrongState, Open(temp).BeginInvocation(wanted.Reservation, Start(journal) with { Actor = "host", RequestId = "begin-1" }));
        Refused(JournalCode.Unknown, journal.BeginInvocation("reservation-app-2", Start(journal)));
        Assert.Equal(JournalNext.MarkInterrupted, journal.Read().State.Unfinished().Single().Next);

        Refused(JournalCode.Invalid, journal.EndInvocation(wanted.Reservation, InvocationState.Finished));                              // finished names its evidence
        Refused(JournalCode.Invalid, journal.EndInvocation(wanted.Reservation, InvocationState.Interrupted));                           // interrupted says why
        Ok(journal.EndInvocation(wanted.Reservation, InvocationState.Finished, "app-evidence-1", FactFixtures.Evidence().Fingerprint));
        Refused(JournalCode.WrongState, journal.EndInvocation(wanted.Reservation, InvocationState.Interrupted, why: "It was stopped."));
        Refused(JournalCode.WrongState, journal.BeginInvocation(wanted.Reservation, Start(journal)));
        Assert.Empty(journal.Read().State.Unfinished());

        // Another go at the same need is a reservation of its own, with the next number: asked for, never made by itself.
        Ok(journal.ReserveInvocation(wanted with { Reservation = "reservation-app-3", InvocationId = "invocation-3", Go = 2 }));
        Ok(journal.EndInvocation("reservation-app-3", InvocationState.Interrupted, why: "The desktop was locked."));
        Assert.Equal([InvocationState.Finished, InvocationState.Interrupted], journal.Read().State.Invocations.OrderBy(i => i.Go).Select(i => i.State));
    }

    private static EngineeringRun NewRunPlanned()
    {
        var run = NewRun();
        Assert.True(Scheduler().Apply(run, new SubmitPlan("p1", 0, Plan("a")), T0).Ok);
        return run;
    }

    /// <summary>
    /// One go at showing the scenario on the candidate, as whatever verifies does it: the go is reserved in the
    /// journal (or found there), noted as started before the driver is, and started only on being told so that once;
    /// its evidence is kept where evidence is kept, then named in the journal, then recorded on the run. Found
    /// started and not ended after a restart, it was interrupted: that is said, and the driver is not started again.
    /// </summary>
    private static async Task ShowAsync(TempFolder temp, FaultPlan plan, FakeDriver driver, string reservation)
    {
        var journal = Open(temp, files: new FaultyFiles(plan));
        var store = new EngineeringStore(temp.Path);
        await using var run = new EngineeringCoordinator(store.Load().Runs.Single(), Scheduler(100), save: plan.Around(store));
        var wanted = Invocation(run.Run, reservation, "invocation-of-" + reservation);

        var reserved = Ok(journal.ReserveInvocation(wanted));
        var go = journal.Read().State.Invocation(reserved.Subject!)!;
        if (go.State == InvocationState.Reserved)
        {
            if (!journal.BeginInvocation(go.Reservation, Start(journal)).Ok) return;
            var seen = driver.Run(go, run.Run.RunId);
            Ok(journal.EndInvocation(go.Reservation, InvocationState.Finished, seen.EvidenceId, seen.Fingerprint));
            go = journal.Read().State.Invocation(go.Reservation)!;
        }
        else if (go.State == InvocationState.Started)
        {
            Ok(journal.EndInvocation(go.Reservation, InvocationState.Interrupted, why: "LlamaTree closed while the driver ran, so what it saw isn't known."));
            return;
        }
        if (go.State != InvocationState.Finished) return;
        // Finished, and its evidence is where evidence is kept: recorded on the run, which takes the same evidence once.
        var (reference, problem) = AppEvidenceRef.Of(driver.Kept[go.EvidenceId!]);
        Assert.True(reference != null, problem);
        // The go at the task stands at the commit the driver was run on: LlamaTree froze its work before it looked.
        var attempt = run.Run.Attempt(go.AttemptId)!;
        (attempt.FrozenCommit, attempt.FrozenTree) = (reference!.Commit, reference.Tree);
        var recorded = await run.SendAsync(new RecordAppEvidence("seen-" + go.InvocationId, ReferenceActor.Host, run.Run.PlanRevision, go.AttemptId, [reference!]));
        plan.ThrowIfCrashed();
        Ok(recorded);
    }

    [Fact]
    public async Task Cut_off_on_either_side_of_any_save_or_of_the_drivers_go_a_reservation_has_at_most_one_go_and_nothing_is_made_up()
    {
        async Task KeepRunAsync(TempFolder temp)
        {
            await using var run = await RunAsync(new EngineeringStore(temp.Path).SaveAsync);
        }
        var points = new FaultPlan();
        using (var counted = new TempFolder())
        {
            await KeepRunAsync(counted);
            await ShowAsync(counted, points, new FakeDriver(), "reservation-app-1");
        }
        Assert.Equal(14, points.Points.Count);   // reserved, started, finished in the journal (a file written and put in place each), and the run saved once

        var cuts = Enumerable.Range(0, points.Points.Count).Select(at => (Name: points.Points[at], At: (int?)at, Before: false, After: false))
            .Append(("before the driver was started", null, true, false)).Append(("after the driver ended", null, false, true)).ToList();
        foreach (var cut in cuts)
        {
            using var temp = new TempFolder();
            await KeepRunAsync(temp);
            var driver = new FakeDriver { CrashBeforeRun = cut.Before, CrashAfterRun = cut.After };
            await Assert.ThrowsAsync<Crash>(() => ShowAsync(temp, new FaultPlan { CrashAt = cut.At }, driver, "reservation-app-1"));
            (driver.CrashBeforeRun, driver.CrashAfterRun) = (false, false);

            // The step is taken up again, twice (by LlamaTree opened again before anything else touched the run, or by another window), each time asking for the same thing under a reservation id of its own.
            await ShowAsync(temp, new FaultPlan(), driver, "reservation-app-2");
            await ShowAsync(temp, new FaultPlan(), driver, "reservation-app-3");

            var run = new EngineeringStore(temp.Path).Load().Runs.Single();
            var go = Assert.Single(Open(temp).Read().State.Invocations);
            var recorded = run.References!.Evidence;
            Assert.True(driver.Runs <= 1, $"{cut.Name}: the driver ran {driver.Runs} times for one reservation");
            // Started and cut off before its end was kept: interrupted, with nothing recorded, and still missing. Everything else: one go, recorded once.
            var interrupted = cut.Before || cut.After || cut.At is >= 7 and <= 10;
            if (interrupted)
            {
                Assert.True((InvocationState.Interrupted, 0) == (go.State, recorded.Count), cut.Name);
                Assert.Single(EngineeringReferences.Missing(run, CheckPurpose.Candidate, Commit));
            }
            else
            {
                Assert.True((InvocationState.Finished, 1, 1) == (go.State, recorded.Count, driver.Runs), cut.Name);
                Assert.True((go.EvidenceId, go.Evidence, go.InvocationId) == (recorded[0].EvidenceId, recorded[0].Fingerprint, recorded[0].InvocationId), cut.Name);
                Assert.Empty(EngineeringReferences.Missing(run, CheckPurpose.Candidate, Commit));
            }
            Assert.Empty(Open(temp).Read().State.Unfinished());
            output.WriteLine($"cut off {cut.Name}: the driver ran {driver.Runs} time(s), {go.State}, {recorded.Count} recorded");
        }
    }

    // ---------------------------------------------------------------- runs kept before this, and runs from after it

    [Fact]
    public async Task A_run_kept_before_any_of_this_opens_as_it_was_and_is_given_credit_for_nothing()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        string label;
        await using (var before = new EngineeringCoordinator(NewRun(), Scheduler(), save: store.SaveAsync))
        {
            Ok(await before.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
            label = ResultDecision.Of(before.Run).Label;
        }
        // As a LlamaTree before this one wrote it: format 3, and not a word of any reference.
        var path = store.PathOf("run1");
        var old = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.False(old.ContainsKey("references"));   // nor does this one write any for a run nothing was set up for
        old["schemaVersion"] = 3;
        File.WriteAllText(path, old.ToJsonString());

        await using var run = await ReopenAsync(store, "run1");
        Assert.Equal((3, label), (run.Run.UpgradedFrom, ResultDecision.Of(run.Run).Label));
        Assert.Null(run.Run.References);
        // No application test was set up: nothing is missing, and nothing is taken as seen.
        Assert.Empty(EngineeringReferences.Approved(run.Run));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit));
        Refused(EngineeringReferences.LateAttempt, await run.SendAsync(Seen(run.Run, "seen-1", Evidence(NewRunPlanned()))));
        var held = run.Run.Tasks.Single(t => t.Key == "a");
        Ok(await run.SendAsync(new Release(held.Id, DecisionBinding.Of(run.Run, held))));
        Refused(EngineeringReferences.UnapprovedScenario, await run.SendAsync(Seen(run.Run, "seen-1", Evidence(run.Run))));
        Assert.Null(run.Run.References);
        Assert.False(JsonNode.Parse(File.ReadAllText(path))!.AsObject().ContainsKey("references"));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "run.v3.json")));   // and the file as that LlamaTree left it is still beside it
    }

    [Fact]
    public async Task A_run_that_required_a_scenario_opens_with_it_still_required_and_still_not_shown()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        await using (var before = await RunAsync(store.SaveAsync))
        {
            // The driver was started, and LlamaTree closed before it ended.
            var journal = Open(temp);
            Ok(journal.ReserveInvocation(Invocation(before.Run)));
            Ok(journal.BeginInvocation("reservation-app-1", Start(journal)));
        }

        await using var run = await ReopenAsync(store, "run1");
        var required = Assert.Single(EngineeringReferences.Approved(run.Run));
        Assert.Equal((Scenario().Digest, true), (required.Digest, required.Required));
        Assert.Empty(run.Run.References!.Evidence);
        Assert.Equal("booking.overlap", Assert.Single(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, Commit)).Id);
        Assert.Equal(JournalNext.MarkInterrupted, Open(temp).Read().State.Unfinished().Single().Next);
        Assert.NotEqual(ResultLabel.Verified, ResultDecision.Of(run.Run).Label);
    }

    [Fact]
    public async Task A_run_whose_references_or_rules_a_newer_llamatree_wrote_is_left_exactly_as_it_is()
    {
        foreach (var (what, change) in new (string, Action<JsonObject>)[]
                 {
                     ("its references", o => o["references"]!["version"] = RunReferences.CurrentVersion + 1),
                     ("the rules that read a result in it", o => o["evidence"] = new JsonArray(new JsonObject { ["evidenceId"] = "e1", ["policyVersion"] = OriginRules.PolicyVersion + 1 })),
                     ("the rules that read its starting commit", o => o["preflight"] = new JsonObject { ["checks"] = new JsonArray(new JsonObject { ["profileId"] = "p", ["policyVersion"] = OriginRules.PolicyVersion + 1 }) }),
                 })
        {
            using var temp = new TempFolder();
            var store = new EngineeringStore(temp.Path);
            EngineeringRun mine;
            await using (var before = await RunAsync(store.SaveAsync)) mine = before.Run;
            var path = store.PathOf("run1");
            var theirs = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            change(theirs);
            var newer = theirs.ToJsonString();
            File.WriteAllText(path, newer);

            // Not opened as the shape this one knows, and said why.
            var (runs, problems) = store.Load();
            Assert.Empty(runs);
            Assert.Contains("newer LlamaTree", Assert.Single(problems));
            // And never saved over: a change this LlamaTree would make to it is refused, with the run as it was.
            Assert.Contains("newer LlamaTree", Assert.Throws<InvalidOperationException>(() => store.Save(mine)).Message);
            await using var held = new EngineeringCoordinator(mine, Scheduler(100), save: store.SaveAsync);
            Assert.Contains("newer LlamaTree", Refused("not_saved", await held.SendAsync(new Restarted())).Message);
            Assert.True(newer == File.ReadAllText(path), what);
        }
    }

    [Fact]
    public async Task A_copy_a_newer_llamatree_wrote_beside_a_run_that_can_be_read_keeps_nobody_from_the_run()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        EngineeringRun mine;
        await using (var before = await RunAsync(store.SaveAsync)) mine = before.Run;
        var path = store.PathOf("run1");
        var theirs = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        theirs["references"]!["version"] = RunReferences.CurrentVersion + 1;
        // Whatever can write the run's folder plants a copy that says it is beyond this LlamaTree. The run itself is whole and readable.
        File.WriteAllText(path + ".bak", theirs.ToJsonString());

        var (runs, problems) = store.Load();
        Assert.Empty(problems);
        Assert.Equal("run1", Assert.Single(runs).RunId);
        store.Save(mine);   // and it is saved, as ever
        Assert.Empty(store.Load().Problems);
        // With the run's own file gone, the copy is what would be read: then it is in the way, as it was.
        File.WriteAllText(path + ".bak", theirs.ToJsonString());
        File.Delete(path);
        Assert.Contains("newer LlamaTree", Assert.Single(store.Load().Problems));
        Assert.Throws<InvalidOperationException>(() => store.Save(mine));
    }

    [Theory]
    [InlineData("\"99\"")]
    [InlineData("99.0")]
    [InlineData("99.5")]
    [InlineData("true")]
    public async Task The_rules_a_result_was_judged_by_said_any_way_but_as_a_whole_number_are_not_read_past(string said)
    {
        foreach (var where in new[] { "evidence", "checks" })
        {
            using var temp = new TempFolder();
            var store = new EngineeringStore(temp.Path);
            EngineeringRun mine;
            await using (var before = await RunAsync(store.SaveAsync)) mine = before.Run;
            var path = store.PathOf("run1");
            var theirs = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            if (where == "evidence") theirs["evidence"] = new JsonArray(new JsonObject { ["evidenceId"] = "e1", ["policyVersion"] = 987654321 });
            else theirs["preflight"] = new JsonObject { ["checks"] = new JsonArray(new JsonObject { ["profileId"] = "p", ["policyVersion"] = 987654321 }) };
            var text = theirs.ToJsonString().Replace("987654321", said);
            Assert.Contains("\"policyVersion\":" + said, text);
            File.WriteAllText(path, text);

            // Read as "nothing said", it would be the rules of before; read as not JSON, the file would be set aside. It is neither: left as it is, and said why.
            var (runs, problems) = store.Load();
            Assert.Empty(runs);
            Assert.Contains("newer LlamaTree", Assert.Single(problems));
            Assert.Throws<InvalidOperationException>(() => store.Save(mine));
            Assert.True(text == File.ReadAllText(path), where);
            Assert.DoesNotContain(Directory.GetFiles(Path.GetDirectoryName(path)!), f => f.Contains("corrupt", StringComparison.OrdinalIgnoreCase));   // nothing was set aside
        }
    }
}
