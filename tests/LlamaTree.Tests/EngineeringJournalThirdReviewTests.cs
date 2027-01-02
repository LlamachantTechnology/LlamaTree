using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>
/// What the third review of the journal found: a recovery that could be walked through and an operation sent twice;
/// "the person" as a name anyone passes; fencing a caller could leave out; a journal bound to no project and a loss
/// nothing found; leases a clock set forwards gave away; a project key a worker's files could move; a run's
/// references read past in its copy; an approval that believed what it was told; shapes of secrets and of paths; and
/// a copy two changes behind its file.
/// </summary>
public class EngineeringJournalThirdReviewTests(ITestOutputHelper output)
{
    // The journal as these tests work in it: begun by the person, and with the lease of Any taken (see Journals.Opened).
    private static EngineeringJournal Open(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null) => Opened(temp, clock, files, wait);

    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private static readonly JournalWrite Named = new(ReferenceActor.Person, null);   // the word, with nothing of the person's behind it
    private static readonly PrLink Link = FactFixtures.Link();
    private static readonly string Key = Link.Fingerprint;

    private static JournalLease Taken(JournalAnswer answer) => Ok(answer).Lease!;
    private static RemoteReceipt Seen(ActionIntent push) => new(RemoteWhat.Ref, push.Destination.Ref!, push.Commit!, T0);

    /// <summary>The pull request watched on the person's word, and a lease: what leave to send or to start is asked with.</summary>
    private static (JournalLease Lease, JournalWrite How) Fenced(EngineeringJournal journal, string lease = "watch")
    {
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        // (The lease as the journal has it where it is held already: since the sixth review an operation is kept under the sender's lease, so it may be taken before this asks.)
        var held = journal.Read() is { Problem: null } view && view.State.Lease(lease) is { } has ? new JournalLease(has.Name, has.Holder, has.Epoch) : Taken(journal.Acquire(lease, "window-a", Ttl));
        return (held, new JournalWrite(ReferenceActor.Host, Under: held, Watch: Key));
    }

    private static EngineeringRun Planned()
    {
        var run = NewRun();
        Assert.True(Scheduler().Apply(run, new SubmitPlan("p1", 0, Plan("a")), T0).Ok);
        return run;
    }

    // ---------------------------------------------------------------- 1: a recovery is not walked through

    [Fact]
    public void After_a_start_afresh_no_operation_is_kept_or_sent_until_the_host_was_asked_about_that_very_one()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        var (_, how) = Fenced(journal);
        Ok(journal.Prepare(push, Sender(journal)));
        Assert.NotNull(Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push))).Token);   // it was sent
        File.WriteAllText(journal.Path, "{");
        File.WriteAllText(journal.Path + ".bak", "{");
        Assert.Equal(JournalCode.Damaged, journal.Read().Problem);

        // Starting afresh is the person's act, and nobody else's.
        Refused(JournalCode.PersonOnly, journal.StartAfresh("Both files were damaged.", null!));
        Assert.Equal(JournalCode.Damaged, journal.Read().Problem);
        Ok(journal.StartAfresh("Both files were damaged.", Acting(JournalActs.StartAfresh)));
        var afresh = journal.Read().State;
        Assert.True(afresh.Unreconciled);
        Assert.Equal(afresh.Revision, afresh.AfreshAt);

        // The way through it is the person's at every step: an empty list from anyone says nothing of the runs.
        Refused(JournalCode.PersonOnly, journal.Reconcile([]));
        Refused(JournalCode.PersonOnly, journal.Reconcile([], Named));
        Assert.True(journal.Read().State.Unreconciled);
        Ok(journal.Reconcile([], noRepairs: Acting(JournalActs.Reconcile)));
        Refused(JournalCode.PersonOnly, journal.Acknowledge(null!));
        Ok(journal.Acknowledge(Acting(JournalActs.Acknowledge)));
        (_, how) = Fenced(journal);
        // The sender's lease, taken anew in the journal that was started afresh: what the host has is said under it (since the fourth review).
        var send = new JournalWrite(ReferenceActor.Host, Under: Taken(journal.Acquire(JournalLeases.Sender, "window-b", Ttl)), Watch: Key);

        // And still the operation that was sent is not kept as new, and nobody is told to send it: the host is asked first.
        Refused(JournalCode.AskHost, journal.Prepare(push, Sender(journal)));
        Refused(JournalCode.AskHost, journal.Dispatching(push.OperationId, send));
        // What the host says of another operation says nothing of this one.
        var other = push with { OperationId = "operation-other", Commit = new string('9', 40) };   // another push: the same one under a second id is the same operation
        Refused(JournalCode.Unfenced, journal.HostSaid(other, null));
        Refused(JournalCode.Unfenced, journal.HostSaid(other, null, how));   // the watcher's lease is not the sender's
        Ok(journal.HostSaid(other, null, send));
        Refused(JournalCode.AskHost, journal.Prepare(push, Sender(journal)));
        Refused(JournalCode.Invalid, journal.HostSaid(push, new RemoteReceipt(RemoteWhat.Ref, push.Destination.Ref!, new string('0', 40), T0)));   // not this push
        // The host has it: it is kept as confirmed by what was read back, and is never sent.
        Ok(journal.HostSaid(push, Seen(push), send));
        Assert.Equal(DispatchStatus.Confirmed, journal.Read().State.StatusOf(push.OperationId));
        Refused(JournalCode.WrongState, journal.Dispatching(push.OperationId, send));

        // The host does not have the other: it is kept, once, and sent once.
        Ok(journal.Prepare(other, Sender(journal)));
        Assert.Empty(journal.Read().State.Asked);
        Assert.NotNull(Ok(journal.Dispatching(other.OperationId, AtSend(send, other))).Token);
        Refused(JournalCode.WrongState, journal.Dispatching(other.OperationId, send));
        // That lasts: an operation nobody asked the host about is not kept, whenever it comes.
        Refused(JournalCode.AskHost, journal.Prepare(push with { OperationId = "operation-third", Commit = new string('8', 40) }, Sender(journal)));
        Assert.NotNull(Open(temp).Read().State.AfreshAt);
    }

    [Fact]
    public void After_the_person_cleared_what_was_remembered_of_actions_a_forgotten_operation_is_not_kept_as_new()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        var (_, how) = Fenced(journal);
        Ok(journal.Prepare(push, Sender(journal)));
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        Ok(journal.Settle(push.OperationId, DispatchStatus.Confirmed, Seen(push)));
        Ok(journal.Forget(ActionIntent.Record, push.OperationId));
        Refused(JournalCode.Forgotten, journal.Prepare(push, Sender(journal)));

        Assert.Contains("host is asked", Ok(journal.ClearForgotten(ActionIntent.Record, "The list was full.", Acting(JournalActs.ClearForgotten, ActionIntent.Record))).Message);
        Assert.NotNull(journal.Read().State.AfreshAt);
        Refused(JournalCode.AskHost, journal.Prepare(push, Sender(journal)));
        Ok(journal.HostSaid(push, Seen(push), Send(journal)));
        Refused(JournalCode.WrongState, journal.Dispatching(push.OperationId, Send(journal)));
        // A journal that knows its operations asks nothing of the kind.
        using var other = new TempFolder();
        Ok(Open(other).Prepare(push, Sender(Open(other))));
    }

    // ---------------------------------------------------------------- 2: the person is not a name

    [Fact]
    public void Being_the_person_is_what_the_windows_controls_make_and_not_a_name_anyone_passes()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        var (_, how) = Fenced(journal);
        Assert.Empty(typeof(JournalPerson).GetConstructors());   // made by its one factory, and by nothing else

        // The word "person" from anyone: refused wherever it is given, whatever is asked.
        Refused(JournalCode.PersonOnly, journal.Watch(Link, WatchState.Paused, PrPolicy.Observe, "Paused.", Named));
        Refused(JournalCode.PersonOnly, journal.Cursor("page", 1, "first", Named));
        Refused(JournalCode.PersonOnly, journal.Forget(EngineeringJournal.WatchRecord, Key, Named));
        Refused(JournalCode.PersonOnly, journal.DropCursor("page", Named));
        Refused(JournalCode.PersonOnly, journal.Prepare(push, new JournalWrite("person", "request-1")));
        Assert.Equal((WatchState.Watching, 0), (journal.Read().State.Watch(Key)!.State, journal.Read().State.Cursors.Count));

        // What only the person does takes the person's own act, and nothing in its place.
        Ok(journal.Prepare(push, Sender(journal)));
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        Refused(JournalCode.PersonOnly, journal.Abandon(push.OperationId, "It will not arrive.", null!));
        Refused(JournalCode.PersonOnly, journal.ClearForgotten(ActionIntent.Record, "Housekeeping.", null!));
        Refused(JournalCode.PersonOnly, journal.Acknowledge(null!));
        Ok(journal.Abandon(push.OperationId, "It will not arrive.", Acting(JournalActs.Abandon, push.OperationId)));
        // And a change the person makes is the person's, with a request id like any other.
        Ok(journal.Watch(Link, WatchState.Paused, PrPolicy.Observe, "Paused.", AsPerson(JournalActs.Watch, JournalActs.WatchTo(Key, WatchState.Paused, PrPolicy.Observe), requestId: "pause-1")));
        Assert.True(Ok(journal.Watch(Link, WatchState.Paused, PrPolicy.Observe, "Paused.", AsPerson(JournalActs.Watch, JournalActs.WatchTo(Key, WatchState.Paused, PrPolicy.Observe), requestId: "pause-1"))).Replayed);
        Assert.Equal(ReferenceActor.Person, journal.Read().State.Watch(Key)!.By);
    }

    // ---------------------------------------------------------------- 3: the lease and the watch, always

    [Fact]
    public void Leave_to_send_or_to_start_is_given_only_under_a_lease_and_for_a_watch_that_is_kept()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var (push, repair, go) = (FactFixtures.PushIntent(), FactFixtures.Intent(), Invocation(Planned()));
        Assert.Equal(Key, repair.Link);
        // Each kind of work has a lease of its own name (since the fourth review): the sender's, the repairs', the run's.
        // (The sender's is taken first since the sixth review: an operation is kept under it.)
        var lease = Taken(journal.Acquire(JournalLeases.Sender, "window-a", Ttl));
        Ok(journal.Prepare(push, new JournalWrite(Under: lease)));
        Ok(journal.Reserve(repair));
        Ok(journal.ReserveInvocation(go));
        var (repairs, runs) = (Taken(journal.Acquire(JournalLeases.Repairs, "window-a", Ttl)), Taken(journal.Acquire(JournalLeases.Run(go.RunId), "window-a", Ttl)));

        // Without the lease, or without the watch, nobody is told to send; and a watch that is not kept is no watch.
        Refused(JournalCode.Unfenced, journal.Dispatching(push.OperationId));
        Refused(JournalCode.Unfenced, journal.Dispatching(push.OperationId, new JournalWrite(ReferenceActor.Host, Watch: Key)));
        Refused(JournalCode.Unfenced, journal.Dispatching(push.OperationId, new JournalWrite(Under: lease)));
        Refused(JournalCode.Unknown, journal.Dispatching(push.OperationId, new JournalWrite(Under: lease, Watch: Key)));
        Refused(JournalCode.Unknown, journal.BeginRepair(repair.IntentId, repairs));
        Refused(JournalCode.Unfenced, journal.BeginInvocation(go.Reservation));
        Refused(JournalCode.Unfenced, journal.BeginInvocation(go.Reservation, new JournalWrite(ReferenceActor.Host, "begin-1")));
        Assert.Equal((DispatchStatus.Prepared, RepairOutcome.Reserved, InvocationState.Reserved),
            (journal.Read().State.StatusOf(push.OperationId), journal.Read().State.Repair(repair.IntentId)!.Outcome, journal.Read().State.Invocation(go.Reservation)!.State));

        // The person has paused the watch: nothing is sent or started for it, however it is asked.
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        var how = new JournalWrite(ReferenceActor.Host, Under: lease, Watch: Key);
        Refused(JournalCode.PausedByPerson, journal.Dispatching(push.OperationId, how));
        Refused(JournalCode.PausedByPerson, journal.BeginRepair(repair.IntentId, repairs));   // the repair says which pull request it is of
        Refused(JournalCode.PausedByPerson, journal.BeginInvocation(go.Reservation, how with { Under = runs }));

        // Watched again, under the lease and for the watch: yes, once each.
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Assert.NotNull(Ok(journal.Dispatching(push.OperationId, AtSend(how, push))).Token);
        Ok(journal.BeginRepair(repair.IntentId, repairs));
        Ok(journal.BeginInvocation(go.Reservation, new JournalWrite(Under: runs)));   // a go names no pull request: the lease alone
    }

    [Fact]
    public void A_watched_links_cursor_is_kept_only_under_the_lease_and_not_by_leaving_the_watch_unsaid()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var (lease, how) = Fenced(journal);
        var counter = "github.watch." + Key.Replace(':', '.');

        Refused(JournalCode.Unfenced, journal.Cursor("page", 1, "first", new JournalWrite(ReferenceActor.Host, Watch: Key, Under: Any(journal).Under)));   // for the watch, with no lease
        Refused(JournalCode.Invalid, journal.Cursor(counter, 1, "v1 1 0 -", Any(journal)));                                                // a name that reads as the watch's, with no watch declared (since the fourth review: Invalid, where it was "needs the lease")
        Ok(journal.Cursor(counter, 1, "v1 1 0 -", how));
        Ok(journal.Cursor("page", 1, "first", how));

        // The person pauses it. The holder's writes are refused whether or not they name the watch: the fence is not the caller's to leave out.
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        Refused(JournalCode.PausedByPerson, journal.Cursor(counter, 2, "v1 2 0 -", how));
        Refused(JournalCode.Invalid, journal.Cursor(counter, 2, "v1 2 0 -", new JournalWrite(Under: lease)));   // still refused, and now for leaving the watch unsaid
        Refused(JournalCode.PausedByPerson, journal.DropCursor(counter, new JournalWrite(Under: lease)));
        Assert.Equal(1, journal.Read().State.Cursor(counter)!.Sequence);
        // A cursor that is of no watch is anyone's, as before.
        Ok(journal.Cursor("project.list", 1, "first", Any(journal)));
    }

    [Fact]
    public void A_watch_the_person_paused_or_stopped_is_moved_by_nobody_else_in_any_way()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var (lease, _) = Fenced(journal);
        var host = new JournalWrite(ReferenceActor.Host, Under: lease);
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));

        // Stopping it would make it a watch that LlamaTree stopped, and no longer one the person paused.
        Refused(JournalCode.PausedByPerson, journal.Watch(Link, WatchState.Stopped, PrPolicy.PublishRepairs, "The pull request was closed.", host));
        Refused(JournalCode.PausedByPerson, journal.Watch(Link, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed."));
        Refused(JournalCode.PausedByPerson, journal.Watch(Link, WatchState.Paused, PrPolicy.Off, "Paused by the person.", host));
        var kept = journal.Read().State.Watch(Key)!;
        Assert.Equal((WatchState.Paused, PrPolicy.PublishRepairs, ReferenceActor.Person), (kept.State, kept.Policy, kept.By));

        Ok(Set(journal, Link, WatchState.Stopped, PrPolicy.PublishRepairs, "Unlinked."));
        Refused(JournalCode.StoppedByPerson, journal.Watch(Link, WatchState.Stopped, PrPolicy.Off, "Unlinked.", host));
        Assert.Equal(PrPolicy.PublishRepairs, journal.Read().State.Watch(Key)!.Policy);
    }

    [Fact]
    public void A_watch_the_person_forgot_is_known_as_forgotten_and_is_kept_anew_with_no_more_than_leave_to_observe()
    {
        using var temp = new TempFolder();
        var (journal, elsewhere) = (Open(temp), Open(temp));
        var (lease, how) = Fenced(journal);
        Ok(journal.Cursor("page", 1, "first", how));

        // From another window the person unlinks it and forgets it. Nothing is kept of the watch but that it was forgotten.
        Ok(Set(elsewhere, Link, WatchState.Stopped, PrPolicy.PublishRepairs, "Unlinked."));
        Ok(elsewhere.Forget(EngineeringJournal.WatchRecord, Key, AsPerson(JournalActs.Forget, JournalActs.Forgetting(EngineeringJournal.WatchRecord, Key))));
        Assert.Null(journal.Read().State.Watch(Key));
        Assert.Equal([Key], journal.Read().State.GoneWatches);

        // The window that holds the lease finds no entry, and is told why: it stops for good.
        Refused(JournalCode.ForgottenByPerson, journal.Renew(lease, Key));
        Refused(JournalCode.ForgottenByPerson, journal.Cursor("page", 2, "second", how));
        Refused(JournalCode.ForgottenByPerson, journal.Dispatching("operation-1", how));
        Ok(journal.Renew(lease));   // its lease is its own still

        // Nobody but the person keeps it anew, with whatever leave (since the fourth review: it was anyone's with leave to observe).
        var host = new JournalWrite(ReferenceActor.Host, Under: lease);
        Refused(JournalCode.ForgottenByPerson, journal.Watch(Link, WatchState.Watching, PrPolicy.PublishRepairs, how: host));
        Refused(JournalCode.ForgottenByPerson, journal.Watch(Link, WatchState.Watching, PrPolicy.RepairLocally, how: host));
        Refused(JournalCode.ForgottenByPerson, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe, how: host));
        Assert.Equal([Key], journal.Read().State.GoneWatches);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        Assert.Empty(journal.Read().State.GoneWatches);
        Ok(journal.Renew(lease, Key));
    }

    [Fact]
    public void What_a_watch_may_do_is_changed_by_itself_and_its_state_reason_and_whose_doing_stay_as_they_were()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.Watch(Link, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed."));   // LlamaTree stopped it
        var stopped = journal.Read().State.Watch(Key)!;

        // Raising it is the person's alone, by the person's own act; and it takes over nothing else of the watch.
        Refused(JournalCode.PersonOnly, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, null));
        Refused(JournalCode.PersonOnly, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, null, how: Named));
        var raised = Ok(journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.PublishRepairs))));
        Assert.Equal(stopped with { Policy = PrPolicy.PublishRepairs }, journal.Read().State.Watch(Key));
        Assert.Null(journal.Read().State.Watch(Key)!.By);   // still LlamaTree's stop, and still for its own reason
        // As it is already: nothing of the watch is written. (Since the sixth review what the person's control made is spent by being shown, change or no change, and the journal keeps that much.)
        var same = Ok(journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.PublishRepairs))));
        Assert.True(same.Replayed);
        Assert.Equal((raised.Revision + 1, stopped with { Policy = PrPolicy.PublishRepairs }), (same.Revision, journal.Read().State.Watch(Key)));

        // On a revision that is no longer the journal's: the usual answer, and nothing changed. That is for allowing more. Allowing
        // less is taken whatever revision the person's control had read (since the eighth review: lowering is never lost to a renewal).
        Ok(journal.SetWatchPolicy(Key, PrPolicy.Observe, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.Observe)), raised.Revision - 1));
        Refused(JournalCode.StaleRevision, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.PublishRepairs)), raised.Revision - 1));
        Assert.Equal(PrPolicy.Observe, journal.Read().State.Watch(Key)!.Policy);
        // Lowering is anyone's, also on a watch the person paused: it moves nothing but what may be done.
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        var paused = journal.Read().State.Watch(Key)!;
        Ok(journal.SetWatchPolicy(Key, PrPolicy.RepairLocally, null, journal.Read().State.Revision));
        Assert.Equal(paused with { Policy = PrPolicy.RepairLocally }, journal.Read().State.Watch(Key));
        Refused(JournalCode.PersonOnly, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, null));

        // A policy there is none of; a watch never kept; a watch the person forgot: each is said as what it is.
        Refused(JournalCode.Invalid, journal.SetWatchPolicy(Key, "anything", Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, "anything"))));
        Refused(JournalCode.Unknown, journal.SetWatchPolicy("sha256:" + new string('0', 64), PrPolicy.Off, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf("sha256:" + new string('0', 64), PrPolicy.Off))));
        Assert.False(journal.Read().State.WatchForgotten(Key));
        Ok(Set(journal, Link, WatchState.Stopped, PrPolicy.RepairLocally, "Unlinked."));   // only a stopped watch is forgotten
        Ok(journal.Forget(EngineeringJournal.WatchRecord, Key, AsPerson(JournalActs.Forget, JournalActs.Forgetting(EngineeringJournal.WatchRecord, Key))));
        Refused(JournalCode.ForgottenByPerson, journal.SetWatchPolicy(Key, PrPolicy.Off, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.Off))));
        Assert.True(journal.Read().State.WatchForgotten(Key));
        Assert.False(journal.Read().State.WatchForgotten("sha256:" + new string('0', 64)));
    }

    // ---------------------------------------------------------------- 4: whose journal it is, and a loss that is found

    [Fact]
    public void A_journal_says_whose_it_is_and_another_projects_is_neither_read_nor_written_over()
    {
        using var temp = new TempFolder();
        var (a, b) = (new EngineeringJournal(temp.Path, "projecta"), new EngineeringJournal(temp.Path, "projectb"));
        Ok(a.Cursor("page", 1, "A-one", Any(a)));
        Ok(a.Cursor("page", 2, "A-two", Any(a)));
        Ok(b.Cursor("page", 1, "B-one", Any(b)));
        Assert.Equal("projecta", JsonNode.Parse(File.ReadAllText(a.Path))!["project"]!.GetValue<string>());

        // A's files turn up in B's folder (a restore to the wrong place, a copied profile).
        File.Copy(a.Path, b.Path, true);
        File.Copy(a.Path + ".bak", b.Path + ".bak", true);
        var swapped = File.ReadAllBytes(b.Path);
        var view = b.Read();
        Assert.Equal((JournalCode.OtherProject, 0), (view.Problem, view.State.Cursors.Count));
        Refused(JournalCode.OtherProject, b.Cursor("page", 3, "B-three", Any(b)));
        Refused(JournalCode.OtherProject, b.Acquire("watch", "window-b", Ttl));
        Assert.Equal(swapped, File.ReadAllBytes(b.Path));

        // The way out is the person's: both are set aside, not thrown away, and B's journal knows nothing of what was sent.
        Ok(b.StartAfresh("Another project's journal was in this one's folder.", Acting(JournalActs.StartAfresh)));
        Assert.Equal(2, Directory.GetFiles(b.Folder, "*.corrupt-*").Length);
        Assert.NotNull(b.Read().State.AfreshAt);
        Assert.Equal("A-two", a.Read().State.Cursor("page")!.Value);
    }

    [Fact]
    public void A_journal_put_back_whole_from_an_earlier_time_is_found_older_than_it_was_last_seen()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        var (_, how) = Fenced(journal);
        Ok(journal.Cursor("page", 1, "first", how));
        var (main, copy) = (File.ReadAllBytes(journal.Path), File.ReadAllBytes(journal.Path + ".bak"));
        // Since then an action was kept, sent, confirmed and forgotten: two files from before know nothing of it.
        Ok(journal.Prepare(push, Sender(journal)));
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        Ok(journal.Settle(push.OperationId, DispatchStatus.Confirmed, Seen(push)));
        var last = Ok(journal.Forget(ActionIntent.Record, push.OperationId)).Revision;
        File.WriteAllBytes(journal.Path, main);
        File.WriteAllBytes(journal.Path + ".bak", copy);

        // Both files are whole and agree with each other. Only what is kept outside the folder says they are old.
        var view = Open(temp).Read();
        Assert.Null(view.Problem);
        Assert.Contains("older", view.State.Recovered);
        Assert.True(view.State.Unreconciled);
        Assert.True(view.State.Revision > last);
        Assert.Equal(WatchState.Held, view.State.Watch(Key)!.State);
        // More than one change is lost, so which operations were sent is not known: the one that was is not kept as new.
        Assert.NotNull(view.State.AfreshAt);
        Refused(JournalCode.AskHost, journal.Prepare(push, Sender(journal)));
        Assert.True(journal.Read().State.Revision > last);
    }

    [Fact]
    public void A_journal_whose_files_are_gone_is_recovered_from_and_not_taken_for_an_empty_one()
    {
        using var temp = new TempFolder();
        var elsewhere = Path.Combine(temp.Path, "host-data", "seen");
        EngineeringJournal Opened() => new(temp.Path, Project, seenFolder: elsewhere);
        var journal = Opened();
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));   // the person has said it begins here (since the sixth review nothing is kept to send before that)
        var push = FactFixtures.PushIntent();
        var (lease, _) = Fenced(journal);
        Ok(journal.Prepare(push, Sender(journal)));
        var last = journal.Read().State;
        Assert.True(File.Exists(Path.Combine(elsewhere, Project + ".json")));

        Directory.Delete(Path.Combine(temp.Path, EngineeringJournal.FolderName), recursive: true);

        var view = Opened().Read();
        Assert.Null(view.Problem);
        Assert.Contains("gone", view.State.Recovered);
        Assert.True(view.State.Unreconciled);
        Assert.True(view.State.Revision > last.Revision && view.State.Epoch > last.Epoch);
        Assert.NotNull(view.State.AfreshAt);
        // Nothing is reserved, and nothing kept as new, on a journal that only looks empty; and no number is given out twice.
        Refused(JournalCode.Recovering, Opened().Reserve(FactFixtures.Intent()));
        Refused(JournalCode.AskHost, Opened().Prepare(push, Sender(Opened())));
        Assert.True(Taken(Opened().Acquire("watch", "window-b", Ttl)).Epoch > lease.Epoch);

        // A project nothing was ever kept for is simply empty.
        var never = new EngineeringJournal(temp.Path, "project2", seenFolder: elsewhere).Read();
        Assert.Equal((0L, (string?)null, false), (never.State.Revision, never.State.Recovered, never.State.Unreconciled));
    }

    [Fact]
    public void A_note_that_the_file_was_moved_speaks_for_that_file_and_for_no_other_copy()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
        // The file is deleted, and a note is there (left by some earlier save, or written by hand) beside a copy that is one change behind.
        File.Delete(journal.Path);
        File.WriteAllText(journal.Path + JournalFiles.MovedName, "The journal's file is under the name of the copy before it.\n");

        var state = Open(temp).Read().State;
        Assert.NotNull(state.Recovered);   // the copy is not taken for the journal as it stands
        Assert.True(state.Unreconciled);
        Assert.Equal("first", state.Cursor("page")!.Value);
    }

    [Fact]
    public void What_is_kept_of_a_recovery_has_nothing_of_what_a_parser_said_of_the_file()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
        File.WriteAllText(journal.Path, "{ \"schema\": 1, \"journal\": \"llamatree-engineering-journal\", \"note\": \"C:\\\\Users\\\\somebody\\\\notes\", oops");

        var recovered = Open(temp).Read().State.Recovered!;
        Assert.Contains("not whole JSON", recovered);
        foreach (var said in new[] { "LineNumber", "BytePosition", "invalid", "oops", "somebody" }) Assert.DoesNotContain(said, recovered);
    }

    // ---------------------------------------------------------------- 5: leases

    [Fact]
    public void A_window_that_never_watched_a_lease_does_not_take_it_on_what_the_time_of_day_says()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var a = Open(temp, clock);
        var mine = Taken(a.Acquire("watch", "window-a", Ttl));
        clock.Pass(TimeSpan.FromSeconds(10));
        mine = Taken(a.Renew(mine));
        clock.Set(clock.Wall.AddHours(1));   // the time of day jumps; no time has passed

        // A window opened just now has only the time of day, by which the lease ran out long ago. It was renewed a moment ago.
        var b = Open(temp, clock);
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));
        Ok(a.Renew(mine));
        // It takes the lease once it has itself watched it for its whole length without a sign of life, and not before.
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));
        clock.Pass(TimeSpan.FromSeconds(29));
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));
        clock.Pass(TimeSpan.FromSeconds(1));
        Taken(b.Acquire("watch", "window-b", Ttl));
        Refused(JournalCode.LeaseLost, a.Renew(mine));
    }

    [Fact]
    public void The_same_holder_started_again_is_known_by_its_secret_and_nobody_else_is()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        const string secret = "kept-with-the-hosts-own-data-0001-xyzq";
        var before = Open(temp, clock);
        var old = Taken(before.Acquire("watch", "window-a", TimeSpan.FromHours(24), secret));
        Assert.DoesNotContain(secret, File.ReadAllText(before.Path));   // a digest of it is kept, never the secret
        Assert.StartsWith("s1:", before.Read().State.Lease("watch")!.Proof);   // salted (since the fourth review): no bare digest of the secret

        // LlamaTree starts again at once. The name alone is anyone's to say; so is the name with another secret, or the secret under another name.
        var again = Open(temp, clock);
        // (Since the fourth review the answer to no secret, or another, is that this is not the holder: the name is taken only with its secret.)
        Refused(JournalCode.NotHolder, again.Acquire("watch", "window-a", TimeSpan.FromHours(24)));
        Refused(JournalCode.NotHolder, again.Acquire("watch", "window-a", TimeSpan.FromHours(24), "some-other-secret-of-a-window-0123456789"));
        Refused(JournalCode.LeaseHeld, again.Acquire("watch", "window-b", TimeSpan.FromHours(24), secret));
        Refused(JournalCode.Invalid, again.Acquire("watch", "window-a", TimeSpan.FromHours(24), "short"));
        // With its secret it is itself again, at once and under a new number: what its earlier start had under way is fenced out.
        var mine = Taken(again.Acquire("watch", "window-a", TimeSpan.FromHours(24), secret));
        Assert.True(mine.Epoch > old.Epoch);
        Refused(JournalCode.LeaseLost, before.Cursor("page", 1, "late", new JournalWrite(Under: old)));
        Ok(again.Cursor("page", 1, "first", new JournalWrite(Under: mine)));
    }

    [Fact]
    public void Leases_nobody_renews_are_removed_once_seen_to_have_run_out_so_their_names_do_not_fill_the_journal()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Begun(temp, clock);
        for (var i = 0; i < JournalState.MaxLeases; i++) Taken(journal.Acquire("lease-" + i, "window-a", TimeSpan.FromSeconds(1)));
        Refused(JournalCode.Full, journal.Acquire("one-more", "window-a", TimeSpan.FromSeconds(1)));

        clock.Pass(TimeSpan.FromSeconds(2));
        var live = Taken(journal.Acquire("one-more", "window-a", Ttl));
        Assert.Equal(["one-more"], journal.Read().State.Leases.Select(l => l.Name));

        // A holder that renews removes the dead ones too, and never a live one.
        var other = Taken(journal.Acquire("other", "window-b", Ttl));
        Taken(journal.Acquire("short", "window-c", TimeSpan.FromSeconds(1)));
        clock.Pass(TimeSpan.FromSeconds(1));
        Ok(journal.Renew(other));
        clock.Pass(TimeSpan.FromSeconds(2));
        Ok(journal.Renew(live));
        Ok(journal.Renew(other));
        Assert.Equal(["one-more", "other"], journal.Read().State.Leases.Select(l => l.Name).Order());
    }

    // ---------------------------------------------------------------- 6: the project key

    private static (string Main, string WorkTree, string Admin, string Key) WithWorkTree(TempFolder temp)
    {
        var (main, worktree) = (Path.Combine(temp.Path, "Main"), Path.Combine(temp.Path, "wt"));
        var admin = Path.Combine(main, ".git", "worktrees", "wt");
        Directory.CreateDirectory(admin);
        Directory.CreateDirectory(Path.Combine(main, "src", "deep"));
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(admin, "commondir"), "../..\n");
        File.WriteAllText(Path.Combine(admin, "gitdir"), Path.Combine(worktree, ".git") + "\n");
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + admin.Replace('\\', '/') + "\n");
        return (main, worktree, admin, EngineeringJournal.ProjectKey(main, main));
    }

    private static string? KeyOf(string folder, string main) => EngineeringJournal.TryProjectKey(folder, main, out var key, out _) ? key : null;

    [Fact]
    public void A_worktree_is_its_repositorys_only_while_gits_link_holds_both_ways()
    {
        using var temp = new TempFolder();
        var (main, worktree, admin, key) = WithWorkTree(temp);
        Assert.Equal(key, KeyOf(worktree, main));

        // Whatever works in the worktree rewrites its .git file to name some other folder that is there, with a commondir of its own choosing.
        var made = Path.Combine(worktree, "made-up");
        Directory.CreateDirectory(made);
        File.WriteAllText(Path.Combine(made, "commondir"), Path.Combine(main, ".git") + "\n");
        File.WriteAllText(Path.Combine(made, "gitdir"), Path.Combine(worktree, ".git") + "\n");
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + made.Replace('\\', '/') + "\n");
        Assert.Null(KeyOf(worktree, main));   // not one of the repository's own notes of its worktrees

        // Another repository's note, which names another worktree back: this folder is not shown to be that one.
        var (elsewhere, theirs) = (Path.Combine(temp.Path, "Other"), Path.Combine(temp.Path, "Other", ".git", "worktrees", "wt2"));
        Directory.CreateDirectory(theirs);
        File.WriteAllText(Path.Combine(theirs, "commondir"), "../..\n");
        File.WriteAllText(Path.Combine(theirs, "gitdir"), Path.Combine(temp.Path, "wt2", ".git") + "\n");
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + theirs.Replace('\\', '/') + "\n");
        Assert.Null(KeyOf(worktree, main));
        Assert.NotEqual(key, KeyOf(elsewhere, elsewhere));

        // The repository's note of it gone (pruned), with the .git file as Git wrote it.
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + admin.Replace('\\', '/') + "\n");
        Assert.Equal(key, KeyOf(worktree, main));
        File.Delete(Path.Combine(admin, "gitdir"));
        Assert.False(EngineeringJournal.TryProjectKey(worktree, main, out _, out var why));
        Assert.Contains("names this worktree back", why);
    }

    [Fact]
    public void Given_the_main_checkout_the_host_knows_a_folder_made_to_look_like_a_repository_has_no_journal()
    {
        using var temp = new TempFolder();
        var (main, worktree, _, key) = WithWorkTree(temp);
        var deep = Path.Combine(main, "src", "deep");
        Assert.Equal((key, key, key), (EngineeringJournal.ProjectKey(main, main), EngineeringJournal.ProjectKey(worktree, main), EngineeringJournal.ProjectKey(deep, main)));

        // A .git folder made in a subfolder: by itself that folder now looks like a repository of its own, with a journal of its own.
        Directory.CreateDirectory(Path.Combine(main, "src", ".git"));
        Assert.NotEqual(key, KeyOf(deep, Path.Combine(main, "src")));   // (asked with that folder as the main checkout: nobody is given a key for a folder by itself any more)
        // Held to the main checkout the host knows, it has none: never another.
        Assert.Contains("somewhere else", Assert.Throws<JournalUnavailableException>(() => EngineeringJournal.ProjectKey(deep, main)).Message);
        Assert.Equal(key, EngineeringJournal.ProjectKey(main, main));

        // And the worktree's .git file changed into a folder is the same case.
        File.Delete(Path.Combine(worktree, ".git"));
        Directory.CreateDirectory(Path.Combine(worktree, ".git"));
        Assert.Throws<JournalUnavailableException>(() => EngineeringJournal.ProjectKey(worktree, main));
        // What is given as the main checkout has to be one: a worktree, or a folder inside a checkout, is not.
        Assert.Throws<JournalUnavailableException>(() => EngineeringJournal.ProjectKey(main, deep));
    }

    [WindowsFact]
    public void A_junction_to_a_repository_is_the_same_journal_or_none_and_never_another()
    {
        using var temp = new TempFolder();
        var (main, _, _, key) = WithWorkTree(temp);
        var junction = Path.Combine(temp.Path, "junction");
        using (var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{main}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
            made.WaitForExit(10000);
        if (!Directory.Exists(junction) && !File.Exists(junction))
        {
            output.WriteLine("no junction could be made here: not tried");
            return;
        }
        try
        {
            // Where the system lets the junction be followed, it is the same repository; where it does not (this account's
            // junctions are not trusted, say), the folder's final name can't be had and there is no journal. Never a second one.
            var told = EngineeringJournal.TryProjectKey(junction, main, out var through, out var why);
            output.WriteLine(told ? "the junction was followed: the same key" : "the junction was not followed: " + why);
            Assert.True(!told || through == key);
            Assert.True(told || EngineeringJournal.TryProjectKey(Path.Combine(junction, "src"), main, out _, out _) == false);
        }
        finally
        {
            Directory.Delete(junction);
        }
    }

    // ---------------------------------------------------------------- 7: a run's references, in the file and in its copy

    [Theory]
    [InlineData("3", true)]
    [InlineData("3", false)]
    [InlineData("\"3\"", true)]
    [InlineData("3.0", true)]
    [InlineData("\"2\"", true)]
    [InlineData("2.0", false)]
    public void References_of_a_version_this_one_does_not_read_are_left_alone_in_the_file_and_in_its_copy(string version, bool inTheFile)
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        var run = NewRun();
        run.References = new RunReferences { Revision = 1 };
        store.Save(run);
        var path = store.PathOf(run.RunId);
        var text = File.ReadAllText(path);
        var theirs = System.Text.RegularExpressions.Regex.Replace(text, "\"version\":\\s*" + RunReferences.CurrentVersion, "\"version\": " + version + ", \"somethingNew\": \"kept\"");
        Assert.NotEqual(text, theirs);
        // As a newer LlamaTree left it: in the run's file, or only in the copy before it (the file itself gone).
        var at = inTheFile ? path : path + ".bak";
        if (!inTheFile) File.Delete(path);
        File.WriteAllText(at, theirs);

        var (runs, problems) = store.Load();
        Assert.Empty(runs);
        Assert.Contains("newer LlamaTree", Assert.Single(problems));
        Assert.Throws<InvalidOperationException>(() => store.Save(run));
        Assert.Equal(theirs, File.ReadAllText(at));
        Assert.Equal(inTheFile, File.Exists(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*corrupt*"));
    }

    // ---------------------------------------------------------------- 8: an approval is not what it is said to be

    [Fact]
    public void Only_the_person_approves_a_scenario_as_optional_and_no_approval_takes_away_what_it_runs_with()
    {
        var run = Planned();
        const string designer = "worker:designer";
        var identity = "sha256:" + new string('a', 64);
        ScenarioRef Designed(Action<ScenarioRef>? change = null)
        {
            var s = Scenario(spec => spec.Approve(AppAuthorityRole.TestDesigner, "approval-2"));
            s.Identity = identity;
            change?.Invoke(s);
            return s;
        }
        Assert.True(Designed().Required);

        // Someone who designs tests says the result is not held to it, against what the scenario's digest was made of.
        Refused(EngineeringReferences.NotAllowed, EngineeringReferences.Apply(run, new ApproveScenario("approve-1", designer, 0, Designed(s => s.Required = false)), T0));
        Assert.Null(run.References);
        // Nor a scenario that really is optional: that the result is not held to one is the person's to approve.
        Refused(EngineeringReferences.NotAllowed, EngineeringReferences.Apply(run, new ApproveScenario("approve-1", designer, 0, Scenario(spec => (spec with { Required = false }).Approve(AppAuthorityRole.TestDesigner, "approval-2"))), T0));
        Ok(EngineeringReferences.Apply(run, new ApproveScenario("approve-1", designer, 0, Designed()), T0));
        Assert.Single(EngineeringReferences.Missing(run, CheckPurpose.Candidate, FactFixtures.Evidence().Commit));

        // The same version and digest again, naming nothing to run with: that would leave the scenario good for nothing.
        Refused(EngineeringReferences.InvalidReference, EngineeringReferences.Apply(run, new ApproveScenario("approve-2", designer, 1, Designed(s => s.Identity = null)), T0));
        Refused(EngineeringReferences.InvalidReference, EngineeringReferences.Apply(run, new ApproveScenario("approve-2", ReferenceActor.Person, 1, Scenario()), T0));   // from the person neither
        var kept = Assert.Single(EngineeringReferences.Approved(run));
        Assert.Equal((identity, true, 1), (kept.Identity, kept.Required, run.References!.Scenarios.Count));
        // Whoever may approve says what it runs with instead, and that is another approval beside the first.
        var other = "sha256:" + new string('b', 64);
        Ok(EngineeringReferences.Apply(run, new ApproveScenario("approve-3", designer, 1, Designed(s => s.Identity = other)), T0));
        Assert.Equal(other, EngineeringReferences.Approved(run).Single().Identity);

        // The person makes it optional; from then on a designer's approval may leave it so, and may make it required again.
        var optional = Scenario(spec => spec with { Version = 2, Required = false });
        optional.Identity = identity;
        Ok(EngineeringReferences.Apply(run, new ApproveScenario("approve-4", ReferenceActor.Person, 2, optional), T0));
        Assert.Empty(EngineeringReferences.Missing(run, CheckPurpose.Candidate, FactFixtures.Evidence().Commit));
    }

    // ---------------------------------------------------------------- 9: shapes of secrets and of paths

    [Theory]
    [InlineData("AccountKey=abcdEFGH1234==")]
    [InlineData("https://example.blob.core.windows.net/c/b?sv=2022&sig=abc123def456")]
    [InlineData("pw: hunter2")]
    [InlineData("pass=hunter2")]
    [InlineData("client_secret=abcd1234")]
    [InlineData("https://user:hunter2@example.com/x")]
    [InlineData("AKIAIOSFODNN7EXAMPLE")]
    [InlineData("xoxb-123456789012-1234567890123-AbCdEfGhIjKlMnOpQrStUvWx")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.abcDEF123")]
    public void These_too_have_the_shape_of_a_credential(string secret)
    {
        Assert.True(JournalSecrets.In("GitHub said " + secret + " and no more"));
        using var temp = new TempFolder();
        var journal = Open(temp);
        var asOpened = File.ReadAllText(journal.Path);
        Refused(JournalCode.Sensitive, journal.Cursor("page", 1, secret, Any(journal)));
        Refused(JournalCode.Sensitive, Set(journal, Link, WatchState.Paused, PrPolicy.Observe, "Because of " + secret));
        Assert.Equal(asOpened, File.ReadAllText(journal.Path));   // nothing of either was written
    }

    [Fact]
    public void A_password_in_a_sentence_is_seen_in_free_words_and_ordinary_sentences_are_not_taken_for_one()
    {
        Assert.True(JournalSecrets.InWords("use pass hunter2 to sign in"));
        Assert.True(JournalSecrets.InWords("the pw s3cretword"));
        foreach (var plain in new[] { "The checks pass again on the new head.", "It did not pass on 3 of 5 runs.", "A bypass: none.", "The design: as before.", "See https://github.com/up/repo/pull/7 for why." })
        {
            Assert.False(JournalSecrets.InWords(plain), plain);
            Assert.False(JournalSecrets.Personal(plain), plain);
        }
    }

    [Theory]
    [InlineData(@"C:\Users\somebody\AppData\window-1")]
    [InlineData("C:/Users/somebody/x")]
    [InlineData(@"\\server\share\profile")]
    [InlineData("/home/somebody/.ssh/id_rsa")]
    [InlineData("~/notes")]
    [InlineData("%USERPROFILE%\\notes")]
    public void A_holder_and_a_reason_are_words_and_never_a_path(string path)
    {
        Assert.True(JournalSecrets.Personal(path));
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        var (_, how) = Fenced(journal);
        Ok(journal.Prepare(push, Sender(journal)));
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        Ok(journal.ReserveInvocation(Invocation(Planned())));

        foreach (var refused in new[]
                 {
                     journal.Acquire("other", path, Ttl),
                     Set(journal, Link, WatchState.Paused, PrPolicy.Observe, "Paused, see " + path),
                     journal.Abandon(push.OperationId, "See " + path, Acting(JournalActs.Abandon, push.OperationId)),
                     journal.ClearForgotten(ActionIntent.Record, "See " + path, Acting(JournalActs.ClearForgotten, ActionIntent.Record)),
                     journal.EndInvocation("reservation-app-1", InvocationState.Interrupted, why: "See " + path),
                     journal.StartAfresh("See " + path, Acting(JournalActs.StartAfresh)),
                 })
        {
            Refused(JournalCode.Sensitive, refused);
            Assert.DoesNotContain(path, refused.Message);
        }
        Assert.DoesNotContain("somebody", File.ReadAllText(journal.Path));
    }

    [Fact]
    public void A_holders_name_does_not_have_the_accounts_name_in_it()
    {
        // (The name is one of six characters or more since the fourth review: a shorter one is a word any name may have in it.)
        Assert.True(JournalSecrets.Personal("window-1@alicia-laptop", account: true, name: "alicia"));
        Assert.True(JournalSecrets.Personal("ALICIA.window", account: true, name: "alicia"));
        Assert.False(JournalSecrets.Personal("window-1@malicia", account: true, name: "alicia"));   // as a word, not as letters inside another
        Assert.False(JournalSecrets.Personal("window-1", account: true, name: "alicia"));
        Assert.False(JournalSecrets.Personal("alicia paused it", account: false, name: "alicia"));   // a reason is a sentence: see JournalSecrets.Personal

        using var temp = new TempFolder();
        var journal = Open(temp);
        // A holder's name with the account's in it is not refused any more (a lease must never be one nobody can take): the name is taken out of it.
        var taken = Taken(journal.Acquire("watch", "window-of-" + Environment.UserName, Ttl));
        Assert.Equal(JournalSecrets.Unnamed("window-of-" + Environment.UserName), taken.Holder);
        if (JournalSecrets.AccountName() is { } account) Assert.DoesNotContain(account, File.ReadAllText(journal.Path), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("window-of-" + JournalSecrets.AccountMark, JournalSecrets.Unnamed("window-of-alicia", "alicia"));
    }
}
