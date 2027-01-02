using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>
/// What a run keeps of its pull request and of the runs started to repair what it published (by reference, through
/// commands taken in the run's own turn), and what a restart at any point of that leaves: one child for a
/// reservation however often the same failure is delivered and wherever LlamaTree was cut off, the parent's own
/// result as it was, and a push that is sent at most once and otherwise read back, never sent again blind.
/// </summary>
public class EngineeringGitHubReferenceTests(ITestOutputHelper output)
{
    private static readonly string Link = FactFixtures.Intent().Link;

    private static async Task<EngineeringCoordinator> ParentAsync(Func<EngineeringRun, Task>? save = null, bool linked = true)
    {
        var parent = new EngineeringCoordinator(NewRun(), Scheduler(), save: save);
        Ok(await parent.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
        if (linked) Ok(await parent.SendAsync(new LinkPullRequest("link-1", ReferenceActor.Person, 0, Link)));
        return parent;
    }

    private static ChildRef Child(RepairIntent intent)
    {
        var (child, problem) = ChildRef.Of(intent);
        Assert.True(child != null, problem);
        return child!;
    }

    /// <summary>The same failure as it is read another time: what is asked for is the same, and every id is made up anew.</summary>
    private static RepairIntent Delivery(int n) => FactFixtures.Intent() with { IntentId = "intent-" + n, ChildRunId = "child-" + n, Reservations = ["reservation-" + n] };

    // ---------------------------------------------------------------- the link

    [Fact]
    public async Task A_run_is_linked_to_a_pull_request_by_the_person_and_only_against_what_it_has_now()
    {
        var log = new List<string>();
        await using var run = await ParentAsync(r => { lock (log) log.Add("kept " + r.Version); return Task.CompletedTask; }, linked: false);
        run.Committed += r => { lock (log) log.Add("told " + r.Version); };
        Assert.Null(run.Run.References);
        var pending = FactFixtures.Link(FactFixtures.PendingLink).Fingerprint;

        // Nobody but the person links a run that has no link: not LlamaTree by itself, and no agent.
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new LinkPullRequest("link-1", ReferenceActor.Host, 0, pending)));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new LinkPullRequest("link-1", "worker:" + Go(run.Run).WorkerId, 0, pending)));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new LinkPullRequest("link-1", EngineeringScheduler.Lead, 0, pending)));
        Refused(EngineeringReferences.RequestRequired, await run.SendAsync(new LinkPullRequest("", ReferenceActor.Person, 0, pending)));
        Refused(EngineeringReferences.InvalidReference, await run.SendAsync(new LinkPullRequest("link-1", ReferenceActor.Person, 0, "refs/heads/fix")));
        Assert.Null(run.Run.References);   // a run nothing was set up for is as it was

        var version = Ok(await run.SendAsync(new LinkPullRequest("link-1", ReferenceActor.Person, 0, pending))).Version;
        Assert.Equal((pending, 1, RunReferences.CurrentVersion), (run.Run.References!.Link, run.Run.References.Revision, run.Run.References.Version));
        Assert.Equal(["kept " + version, "told " + version], log[^2..]);   // kept before anyone is told

        // The draft was made and read back: LlamaTree puts the confirmed link where the pending one was, and only there.
        Refused(EngineeringReferences.WrongLink, await run.SendAsync(new LinkPullRequest("link-2", ReferenceActor.Host, 1, Link, Replaces: Link)));
        Refused(EngineeringReferences.WrongLink, await run.SendAsync(new LinkPullRequest("link-2", ReferenceActor.Host, 1, Link)));
        Refused(EngineeringReferences.StaleReferences, await run.SendAsync(new LinkPullRequest("link-2", ReferenceActor.Host, 0, Link, Replaces: pending)));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new LinkPullRequest("link-2", ReferenceActor.Host, 1, null, Replaces: pending)));   // unlinking is the person's
        Ok(await run.SendAsync(new LinkPullRequest("link-2", ReferenceActor.Host, 1, Link, Replaces: pending)));
        Assert.Equal((Link, 2), (run.Run.References.Link, run.Run.References.Revision));

        // Sent again it is answered as it was; the same id for something else is refused.
        var before = run.Run.Version;
        Assert.True(Ok(await run.SendAsync(new LinkPullRequest("link-2", ReferenceActor.Host, 1, Link, Replaces: pending))).Replayed);
        Refused("request_reused", await run.SendAsync(new LinkPullRequest("link-2", ReferenceActor.Host, 2, pending, Replaces: Link)));
        Assert.Equal(before, run.Run.Version);

        Ok(await run.SendAsync(new LinkPullRequest("unlink-1", ReferenceActor.Person, 2, null, Replaces: Link)));
        Assert.Null(run.Run.References.Link);
        // Every change was kept before it was told, and nothing that was refused was either.
        // (The plan was kept before this test began to listen.)
        Assert.Equal(log.Where(l => l.StartsWith("kept ")).Select(l => l[5..]).Skip(1), log.Where(l => l.StartsWith("told ")).Select(l => l[5..]));
        Assert.Equal(3, log.Count(l => l.StartsWith("told ")));   // the link, the confirmed link, the unlinking
    }

    // ---------------------------------------------------------------- linked children

    [Fact]
    public async Task A_child_is_linked_once_for_its_reservation_and_the_parents_own_result_is_as_it_was()
    {
        await using var parent = await ParentAsync();
        var intent = FactFixtures.Intent();
        var (status, label, tasks) = (EngineeringScheduler.Status(parent.Run), ResultDecision.Of(parent.Run).Label, parent.Run.Tasks.Select(t => (t.Id, t.Status, t.TaskVersion)).ToList());

        Refused(EngineeringReferences.NotAllowed, await parent.SendAsync(new LinkChild("child-1", ReferenceActor.Person, Child(intent))));
        Refused(EngineeringReferences.NotAllowed, await parent.SendAsync(new LinkChild("child-1", "worker:" + Go(parent.Run).WorkerId, Child(intent))));
        Refused(EngineeringScheduler.WrongRun, await parent.SendAsync(new LinkChild("child-1", ReferenceActor.Host, Child(intent with { ChildRunId = "run1", ParentRunId = "run0" }))));   // itself as its own child
        Refused(EngineeringReferences.WrongLink, await parent.SendAsync(new LinkChild("child-1", ReferenceActor.Host, Child(intent with { Link = FactFixtures.Link(FactFixtures.PendingLink).Fingerprint }))));
        var loose = Child(intent);
        loose.Head = "7c1e9a4";
        Refused(EngineeringReferences.InvalidReference, await parent.SendAsync(new LinkChild("child-1", ReferenceActor.Host, loose)));
        Assert.Empty(parent.Run.References!.Children);

        Ok(await parent.SendAsync(new LinkChild("child-1", ReferenceActor.Host, Child(intent))));
        var kept = Assert.Single(parent.Run.References.Children);
        Assert.Equal((intent.ChildRunId, intent.IntentId, intent.Request, intent.Head, RepairOutcome.Reserved), (kept.ChildRunId, kept.IntentId, kept.Request, kept.Head, kept.Outcome));
        Assert.Equal(intent.Reservations, kept.Reservations);

        // The same link again under another request: it is there, and isn't added twice. The same failure read again is the same request.
        Ok(await parent.SendAsync(new LinkChild("child-1-again", ReferenceActor.Host, Child(intent))));
        Assert.Single(parent.Run.References.Children);
        // One reservation, one child: another child for this intent, this intent's child for another intent, and its reservation for another child are each refused.
        Refused(EngineeringReferences.ReservationTaken, await parent.SendAsync(new LinkChild("child-2", ReferenceActor.Host, Child(intent with { ChildRunId = "run3" }))));
        var other = intent with { IntentId = "intent-9", Head = intent.Base, Attempt = 1 };
        Refused(EngineeringReferences.ReservationTaken, await parent.SendAsync(new LinkChild("child-2", ReferenceActor.Host, Child(other))));                                     // run2 is the first intent's
        Refused(EngineeringReferences.ReservationTaken, await parent.SendAsync(new LinkChild("child-2", ReferenceActor.Host, Child(other with { ChildRunId = "run9" }))));         // and so is reservation-1
        var second = intent with { IntentId = "intent-2", ChildRunId = "run3", Reservations = ["reservation-2"], Attempt = 2 };
        Assert.Single(parent.Run.References.Children);

        // Where the child stands goes forwards only, and only for the child that was linked.
        Refused(EngineeringReferences.UnknownChild, await parent.SendAsync(new ChildOutcome("outcome-1", ReferenceActor.Host, "run3", intent.IntentId, RepairOutcome.Started)));
        Refused(EngineeringReferences.UnknownChild, await parent.SendAsync(new ChildOutcome("outcome-1", ReferenceActor.Host, intent.ChildRunId, "intent-2", RepairOutcome.Started)));
        Refused(EngineeringReferences.NotAllowed, await parent.SendAsync(new ChildOutcome("outcome-1", ReferenceActor.Person, intent.ChildRunId, intent.IntentId, RepairOutcome.Started)));
        Refused(EngineeringReferences.WrongOutcome, await parent.SendAsync(new ChildOutcome("outcome-1", ReferenceActor.Host, intent.ChildRunId, intent.IntentId, RepairOutcome.Repaired)));   // not before it was started
        Refused(EngineeringReferences.WrongOutcome, await parent.SendAsync(new ChildOutcome("outcome-1", ReferenceActor.Host, intent.ChildRunId, intent.IntentId, "merged")));
        Ok(await parent.SendAsync(new ChildOutcome("outcome-1", ReferenceActor.Host, intent.ChildRunId, intent.IntentId, RepairOutcome.Started)));
        Ok(await parent.SendAsync(new ChildOutcome("outcome-1-again", ReferenceActor.Host, intent.ChildRunId, intent.IntentId, RepairOutcome.Started)));
        Refused(EngineeringReferences.WrongOutcome, await parent.SendAsync(new ChildOutcome("outcome-2", ReferenceActor.Host, intent.ChildRunId, intent.IntentId, RepairOutcome.Reserved)));
        Ok(await parent.SendAsync(new ChildOutcome("outcome-2", ReferenceActor.Host, intent.ChildRunId, intent.IntentId, RepairOutcome.Unresolved)));
        Refused(EngineeringReferences.WrongOutcome, await parent.SendAsync(new ChildOutcome("outcome-3", ReferenceActor.Host, intent.ChildRunId, intent.IntentId, RepairOutcome.Repaired)));
        // A second go at the same head, reserved in the journal once the first was over, is a child of its own.
        Ok(await parent.SendAsync(new LinkChild("child-2", ReferenceActor.Host, Child(second))));
        Assert.Equal([RepairOutcome.Unresolved, RepairOutcome.Reserved], parent.Run.References.Children.Select(c => c.Outcome));

        // None of it is a failed check or a reviewer's finding, and none of it changed a task or what the result is called.
        Assert.Equal((status, label), (EngineeringScheduler.Status(parent.Run), ResultDecision.Of(parent.Run).Label));
        Assert.Equal(tasks, parent.Run.Tasks.Select(t => (t.Id, t.Status, t.TaskVersion)));
        Assert.Equal((0, 0), (parent.Run.Evidence.Count, parent.Run.Interventions));
    }

    [Fact]
    public async Task A_child_is_not_linked_to_a_run_with_no_pull_request_nor_to_one_that_was_stopped()
    {
        await using var unlinked = await ParentAsync(linked: false);
        Refused(EngineeringReferences.NotLinked, await unlinked.SendAsync(new LinkChild("child-1", ReferenceActor.Host, Child(FactFixtures.Intent()))));
        Assert.Null(unlinked.Run.References);

        await using var stopped = await ParentAsync();
        Ok(await stopped.SendAsync(new Cancel()));
        Refused("cancelled", await stopped.SendAsync(new LinkChild("child-1", ReferenceActor.Host, Child(FactFixtures.Intent()))));
    }

    [Fact]
    public async Task A_change_to_the_references_that_cannot_be_kept_is_not_made_and_nobody_is_told()
    {
        var fail = false;
        var told = 0;
        await using var parent = await ParentAsync(_ => fail ? throw new IOException("The disk is full.") : Task.CompletedTask);
        parent.Committed += _ => told++;
        var before = parent.Run;

        fail = true;
        Refused("not_saved", await parent.SendAsync(new LinkChild("child-1", ReferenceActor.Host, Child(FactFixtures.Intent()))));
        Assert.Same(before, parent.Run);
        Assert.Equal((0, 0), (told, parent.Run.References!.Children.Count));

        // Nothing was kept of the request either: sent again once the disk is back, it is taken, and then answered as it was.
        fail = false;
        Assert.False(Ok(await parent.SendAsync(new LinkChild("child-1", ReferenceActor.Host, Child(FactFixtures.Intent())))).Replayed);
        Assert.True(Ok(await parent.SendAsync(new LinkChild("child-1", ReferenceActor.Host, Child(FactFixtures.Intent())))).Replayed);
        Assert.Equal((1, 1), (told, parent.Run.References.Children.Count));
        // What is kept with the answer is ids and digests, and nothing else.
        var receipt = parent.Run.Receipt(ReferenceActor.Host, "child-1")!;
        Assert.InRange(receipt.Body.Length, 1, 1000);
    }

    // ---------------------------------------------------------------- one child, wherever LlamaTree was cut off

    /// <summary>
    /// One delivery of a failure, as whatever starts repairs does it: the repair is reserved in the journal before
    /// anything else (or found there), the parent is linked to the child reserved for it, the child run is looked for
    /// by that id and made only if it isn't there, and then the repair is noted as started, in the journal and on the parent.
    /// </summary>
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    private static async Task DeliverAsync(TempFolder temp, FaultPlan plan, RepairIntent delivered, List<string> made)
    {
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock, new FaultyFiles(plan));
        var store = new EngineeringStore(temp.Path);
        await using var parent = new EngineeringCoordinator(store.Load().Runs.Single(r => r.RunId == "run1"), Scheduler(100), save: plan.Around(store));
        async Task<EngineeringResult> SendAsync(EngineeringCommand command)
        {
            var result = await parent.SendAsync(command);
            plan.ThrowIfCrashed();
            return Ok(result);
        }
        await SendAsync(new Restarted());

        var reserved = Ok(journal.Reserve(delivered));
        var state = journal.Read().State;
        var intent = state.Repair(reserved.Subject!)!;   // this delivery's, or the one reserved before it for the same thing
        if (intent.Outcome == RepairOutcome.Reserved || intent.Outcome == RepairOutcome.Started && state.Start(intent.IntentId) is not { ChildSeen: true })
        {
            // Its child is started by whoever holds the repairs' lease and is told to, once. A holder that ended is waited out.
            var taken = journal.Acquire("repairs", "window-" + Guid.NewGuid().ToString("N"), Ttl);
            if (!taken.Ok)
            {
                clock.Pass(Ttl);
                taken = journal.Acquire("repairs", "window-" + Guid.NewGuid().ToString("N"), Ttl);
            }
            var lease = Ok(taken).Lease!;
            await SendAsync(new LinkChild("link-child-" + intent.IntentId, ReferenceActor.Host, Child(intent with { Outcome = RepairOutcome.Reserved })));
            Assert.Equal(intent.ChildRunId, Ok(Watching(journal).BeginRepair(intent.IntentId, lease)).Subject);
            // Told to: and the first thing done is to look for the run with the id reserved for the child, which whoever was told before may have made.
            var child = store.Load().Runs.SingleOrDefault(r => r.RunId == intent.ChildRunId);
            if (child == null)
            {
                child = NewRun(intent.ChildRunId);
                child.References = new RunReferences { Link = intent.Link, Parent = ParentRef.Of(intent) };
                plan.At("before save " + child.RunId);
                store.Save(child);
                made.Add(child.RunId);
                plan.At("after save " + child.RunId);
            }
            else Assert.Equal((intent.IntentId, intent.ParentRunId), (child.References!.Parent!.IntentId, child.References.Parent.ParentRunId));
            Ok(journal.RepairChildSeen(intent.IntentId, lease));
            Ok(journal.Release(lease));
        }
        await SendAsync(new ChildOutcome("child-started-" + intent.IntentId, ReferenceActor.Host, intent.ChildRunId, intent.IntentId, RepairOutcome.Started));
    }

    /// <summary>A parent run on disk, with a plan and a linked pull request.</summary>
    private static async Task<(string Status, string Label)> KeepParentAsync(TempFolder temp)
    {
        var store = new EngineeringStore(temp.Path);
        await using var parent = await ParentAsync(store.SaveAsync);
        // As it stands once LlamaTree has started again, which every delivery below begins with: what was under way is held, and that is not the repair's doing.
        Ok(await parent.SendAsync(new Restarted()));
        return (EngineeringScheduler.Status(parent.Run), ResultDecision.Of(parent.Run).Label);
    }

    private static void OneChild(TempFolder temp, List<string> made, (string Status, string Label) before, string at)
    {
        var runs = new EngineeringStore(temp.Path).Load().Runs;
        var state = Open(temp).Read().State;
        var intent = Assert.Single(state.Repairs);
        Assert.True(RepairOutcome.Started == intent.Outcome, at);
        var child = Assert.Single(runs, r => r.RunId != "run1");
        Assert.True((intent.ChildRunId, intent.IntentId, "run1") == (child.RunId, child.References!.Parent!.IntentId, child.References.Parent.ParentRunId), at);
        Assert.True(made.Count == 1 && made[0] == intent.ChildRunId, $"{at}: {made.Count} children were made");
        var parent = runs.Single(r => r.RunId == "run1");
        var linked = Assert.Single(parent.References!.Children);
        Assert.True((intent.ChildRunId, intent.IntentId, RepairOutcome.Started) == (linked.ChildRunId, linked.IntentId, linked.Outcome), at);
        Assert.True(before == (EngineeringScheduler.Status(parent), ResultDecision.Of(parent).Label), at);
        Assert.Empty(state.Unfinished());
    }

    [Fact]
    public async Task The_same_failure_delivered_three_times_starts_one_child()
    {
        using var temp = new TempFolder();
        var before = await KeepParentAsync(temp);
        var made = new List<string>();

        for (var n = 1; n <= 3; n++) await DeliverAsync(temp, new FaultPlan(), Delivery(n), made);

        OneChild(temp, made, before, "three deliveries");
        Assert.Equal("child-1", Assert.Single(made));
    }

    [Fact]
    public async Task Cut_off_on_either_side_of_any_save_and_opened_twice_more_a_reservation_still_has_one_child()
    {
        var points = new FaultPlan();
        using (var counted = new TempFolder())
        {
            await KeepParentAsync(counted);
            await DeliverAsync(counted, points, Delivery(1), []);
        }
        // Opening the parent, reserving in the journal, taking the repairs' lease, linking on the parent, being told to start the child, the child's
        // own first save, saying the child is there, giving the lease back, started on the parent. (Five saves of the journal since the review, where there were two.)
        Assert.Equal(28, points.Points.Count);
        Assert.Equal(2, points.Points.Count(p => p.EndsWith("save child-1")));
        Assert.Equal(20, points.Points.Count(p => p.Contains("journal.json")));

        for (var at = 0; at < points.Points.Count; at++)
        {
            using var temp = new TempFolder();
            var before = await KeepParentAsync(temp);
            var made = new List<string>();
            await Assert.ThrowsAsync<Crash>(() => DeliverAsync(temp, new FaultPlan { CrashAt = at }, Delivery(1), made));

            // LlamaTree is opened again, and the failure is still there: read again, twice, each time under ids of its own.
            await DeliverAsync(temp, new FaultPlan(), Delivery(2), made);
            await DeliverAsync(temp, new FaultPlan(), Delivery(3), made);

            var where = $"cut off {points.Points[at]} (point {at})";
            OneChild(temp, made, before, where);
            output.WriteLine($"{where}: one child, {made[0]}");
        }
    }

    // ---------------------------------------------------------------- one push, wherever LlamaTree was cut off

    private const string Branch = "refs/heads/fix";

    /// <summary>
    /// A push as whatever publishes does it: kept before anything, noted as sent before it is sent, sent only on
    /// being told so that once, and confirmed only by what is read back. Found again after a restart, what is kept
    /// says what is next; nothing is sent on that alone.
    /// </summary>
    private static void Publish(EngineeringJournal journal, FakeRemote remote, ActionIntent push, DateTime now)
    {
        Ok(journal.Prepare(push, Sender(journal)));
        var kept = journal.Read().State.Action(push.OperationId)!;
        var next = JournalNext.Of(kept);
        if (next == JournalNext.Send)
        {
            if (!journal.Dispatching(kept.OperationId, AtSend(Send(journal), kept)).Ok) return;   // someone else has it, or the note couldn't be kept: then nothing is sent
            try { remote.Push(kept); }
            catch (IOException) { /* no answer came: what the host holds is the only thing that says */ }
            next = JournalNext.ReadBack;
        }
        if (next != JournalNext.ReadBack) return;
        var seen = remote.Read(kept, now);
        Ok(journal.Settle(kept.OperationId, seen != null ? DispatchStatus.Confirmed : DispatchStatus.Unknown, seen));
    }

    [Fact]
    public void Cut_off_on_either_side_of_any_save_or_of_the_push_itself_a_push_is_sent_at_most_once()
    {
        var push = FactFixtures.PushIntent();
        var old = push.Expected.Single(e => e.Name == Branch).Value!;
        var points = new FaultPlan();
        using (var counted = new TempFolder()) Publish(Open(counted, files: new FaultyFiles(points)), new FakeRemote(Branch, old), push, T0);
        Assert.Equal(12, points.Points.Count);   // kept, noted as sent, confirmed: each a file written and put in place

        // Every point of the saves, then the two sides of the push itself.
        var cuts = Enumerable.Range(0, points.Points.Count).Select(at => (Name: points.Points[at] + $" (save {at / 4 + 1})", At: (int?)at, BeforeSend: false, AfterSend: false))
            .Append(("before the push was sent", null, true, false)).Append(("after the host took the push", null, false, true)).ToList();
        foreach (var cut in cuts)
        {
            using var temp = new TempFolder();
            var remote = new FakeRemote(Branch, old) { CrashBeforeSend = cut.BeforeSend, CrashAfterSend = cut.AfterSend };
            Assert.Throws<Crash>(() => Publish(Open(temp, files: new FaultyFiles(new FaultPlan { CrashAt = cut.At })), remote, push, T0));
            (remote.CrashBeforeSend, remote.CrashAfterSend) = (false, false);

            // LlamaTree starts again, twice.
            Publish(Open(temp), remote, push, T0);
            Publish(Open(temp), remote, push, T0);

            var end = Open(temp).Read().State.Action(push.OperationId)!;
            // Noted as sent, and whether it left isn't known: only then is nothing sent, and that is said, not guessed at.
            var noteKeptAndNothingSent = cut.BeforeSend || cut.At == 7;
            Assert.True(remote.Sends == (noteKeptAndNothingSent ? 0 : 1), $"{cut.Name}: sent {remote.Sends} times");
            if (noteKeptAndNothingSent)
            {
                Assert.True((DispatchStatus.Unknown, (RemoteReceipt?)null, old) == (end.Status, end.Receipt, remote.Refs[Branch]), cut.Name);
                Assert.Equal(JournalNext.ReadBack, Open(temp).Read().State.Unfinished().Single().Next);
            }
            else
            {
                Assert.True((DispatchStatus.Confirmed, push.Commit, push.Commit) == (end.Status, end.Receipt?.Value, remote.Refs[Branch]), cut.Name);
                Assert.Empty(Open(temp).Read().State.Unfinished());
            }
            output.WriteLine($"cut off {cut.Name}: sent {remote.Sends}, {end.Status}");
        }
    }

    [Fact]
    public void A_push_the_host_took_without_its_answer_arriving_is_read_back_and_not_sent_again()
    {
        using var temp = new TempFolder();
        var push = FactFixtures.PushIntent();
        var remote = new FakeRemote(Branch, push.Expected.Single(e => e.Name == Branch).Value!) { LoseAnswer = true };

        Publish(Open(temp), remote, push, T0);
        Publish(Open(temp), remote, push, T0);

        var end = Open(temp).Read().State.Action(push.OperationId)!;
        Assert.Equal((1, DispatchStatus.Confirmed, push.Commit), (remote.Sends, end.Status, end.Receipt!.Value));
        // Another window that prepares the very same operation is told it is there, and has nothing to send.
        Assert.True(Ok(Open(temp).Prepare(push, Sender(Open(temp)))).Replayed);
        Refused(JournalCode.WrongState, Open(temp).Dispatching(push.OperationId, Send(Open(temp))));
    }
}
