using System.Security.Cryptography;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>What the fourth review found of the journal: each a way something was sent, started, read or believed that should not have been.</summary>
public class EngineeringJournalFourthReviewTests(ITestOutputHelper output)
{
    // The journal as these tests work in it: begun by the person, and with the lease of Any taken (see Journals.Opened).
    private static EngineeringJournal Open(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null) => Opened(temp, clock, files, wait);

    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
    private static readonly PrLink Link = FactFixtures.Link();
    private static readonly string Key = Link.Fingerprint;
    private const string Secret = "made-up-at-random-0123456789-abcdefghij";

    private static JournalLease Taken(JournalAnswer answer) => Ok(answer).Lease!;
    private static RemoteReceipt Seen(ActionIntent push) => new(RemoteWhat.Ref, push.Destination.Ref!, push.Commit!, T0);
    // (The lease as the journal has it where it is held already: since the sixth review an operation is kept under the sender's lease, so it may be taken before this asks.)
    private static JournalWrite Under(EngineeringJournal journal, string lease, string? watch = null) =>
        new(ReferenceActor.Host, Under: journal.Read() is { Problem: null } view && view.State.Lease(lease) is { } held ? new JournalLease(held.Name, held.Holder, held.Epoch) : Taken(journal.Acquire(lease, "window-a", Ttl)), Watch: watch);

    private static void Lose(EngineeringJournal journal)
    {
        File.Delete(journal.Path);
        File.Delete(journal.Path + ".bak");
    }

    // ---------------------------------------------------------------- 1 and 6: after a loss nothing resumes by itself

    [Fact]
    public void After_the_journal_is_lost_a_watch_first_kept_by_anyone_but_the_person_is_held_until_the_person_sets_it_going()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.Observe, "Paused by the person."));
        Lose(journal);

        // A window that starts again reads its links and keeps each as watching. The journal does not know the person had paused this one.
        var kept = Refused(JournalCode.PersonOnly, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        Assert.Contains("lost", kept.Message);
        var held = journal.Read().State.Watch(Key)!;
        Assert.Equal((WatchState.Held, true, PrPolicy.Observe), (held.State, held.PersonOnly, held.Policy));
        Assert.Contains("not known", held.Why);
        Assert.NotNull(journal.Read().State.WatchesLostAt);
        // Nothing is written for it, and asking again changes nothing.
        var reader = Reader(journal);
        Refused(JournalCode.PersonOnly, journal.Cursor("page", 1, "first", reader));
        Refused(JournalCode.PersonOnly, journal.Renew(reader.Under!, Key));
        Refused(JournalCode.PersonOnly, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        Assert.Empty(journal.Read().State.Cursors);

        // Seen and looked into by the person, the journal still does not know the watches it lost: another link is held as well.
        Refused(JournalCode.Recovering, journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Ok(journal.Reconcile([], noRepairs: Acting(JournalActs.Reconcile)));
        Ok(journal.Acknowledge(Acting(JournalActs.Acknowledge)));
        var second = Link with { HeadRef = "refs/heads/second" };
        Refused(JournalCode.PersonOnly, journal.Watch(second, WatchState.Watching, PrPolicy.Observe));
        Assert.Equal(WatchState.Held, journal.Read().State.Watch(second.Fingerprint)!.State);
        Refused(JournalCode.PersonOnly, journal.WatchesKnown(null!));

        // The person sets going what they want read, and says the watches are as they want them. From then on it is as before the loss.
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.Cursor("page", 1, "first", reader));
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Assert.Null(journal.Read().State.WatchesLostAt);
        var third = Link with { HeadRef = "refs/heads/third" };
        Ok(journal.Watch(third, WatchState.Watching, PrPolicy.Observe));
        Assert.Equal(WatchState.Watching, journal.Read().State.Watch(third.Fingerprint)!.State);
        Assert.Equal(WatchState.Held, journal.Read().State.Watch(second.Fingerprint)!.State);   // what was held stays held until the person sets it going
    }

    [Fact]
    public void While_a_recovery_is_not_yet_seen_by_the_person_nobody_else_keeps_a_watch_as_watching()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
        File.WriteAllText(journal.Path, "{");   // the copy before it is used: a recovery, with nothing known to be lost but one change

        Refused(JournalCode.PersonOnly, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        Assert.Equal(WatchState.Held, journal.Read().State.Watch(Key)!.State);
        // Since the sixth review: the one change that was lost may have been the person's pause of a watch, so a recovery that lost
        // one change holds first keeps for the person as one that lost many does, also after it was looked into and seen.
        Assert.NotNull(journal.Read().State.WatchesLostAt);
        Ok(journal.Reconcile([], noRepairs: Acting(JournalActs.Reconcile)));
        Ok(journal.Acknowledge(Acting(JournalActs.Acknowledge)));
        var second = Link with { HeadRef = "refs/heads/second" };
        Refused(JournalCode.PersonOnly, journal.Watch(second, WatchState.Watching, PrPolicy.Observe));
        Assert.Equal((WatchState.Held, WatchHeld.LostJournal), (journal.Read().State.Watch(second.Fingerprint)!.State, journal.Read().State.Watch(second.Fingerprint)!.Held));
        // Once the person has said the watches are as they want them, a watch not kept yet is anyone's to keep first, as always.
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Assert.Null(journal.Read().State.WatchesLostAt);
        Ok(journal.Watch(Link with { HeadRef = "refs/heads/third" }, WatchState.Watching, PrPolicy.Observe));
    }

    // ---------------------------------------------------------------- 2: what leave is bound to

    [Fact]
    public void Leave_to_send_is_for_the_pull_request_the_action_goes_to_under_the_senders_lease_and_within_what_the_person_allowed()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        var other = Link with { HeadRef = "refs/heads/other" };
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(Set(journal, other, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(journal.Prepare(push, Sender(journal)));
        var send = Under(journal, JournalLeases.Sender);

        // A lease by any other name is leave for nothing, whatever watch is named with it.
        Refused(JournalCode.Unfenced, journal.Dispatching(push.OperationId, Under(journal, "x", Key)));
        Refused(JournalCode.Unfenced, journal.Dispatching(push.OperationId, Under(journal, JournalLeases.Watcher, Key)));
        // Which pull request it is for is not the caller's to say: another watch that is going is not this push's.
        Refused(JournalCode.Invalid, journal.Dispatching(push.OperationId, send with { Watch = other.Fingerprint }));

        // The person paused the pull request the push goes to. Naming no watch, or another, is no way round.
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        Refused(JournalCode.PausedByPerson, journal.Dispatching(push.OperationId, send));
        Refused(JournalCode.Invalid, journal.Dispatching(push.OperationId, send with { Watch = other.Fingerprint }));

        // What the person allowed is asked: observing sends nothing, repairing here sends nothing, and off is off.
        foreach (var policy in new[] { PrPolicy.Off, PrPolicy.Observe, PrPolicy.RepairLocally })
        {
            Ok(Set(journal, Link, WatchState.Watching, policy));
            Refused(JournalCode.PolicyForbids, journal.Dispatching(push.OperationId, send));
        }
        // LlamaTree paused it (the host could not be reached): it is not watching, and nothing is sent for it.
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(journal.Watch(Link, WatchState.Paused, PrPolicy.PublishRepairs, "GitHub could not be reached."));
        Refused(JournalCode.NotWatching, journal.Dispatching(push.OperationId, send));
        Assert.Equal(DispatchStatus.Prepared, journal.Read().State.StatusOf(push.OperationId));

        // Watching, with leave to publish, under the sender's lease: yes, once.
        Ok(journal.Watch(Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Assert.NotNull(Ok(journal.Dispatching(push.OperationId, AtSend(send, push))).Token);
    }

    [Fact]
    public void The_same_effect_under_a_second_operation_id_is_the_same_operation()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        var again = push with { OperationId = "operation-again", Authorization = new ActionAuthorization(AuthorizationKind.Grant, "grant-7"), Decisions = ["decision-2"] };
        Ok(journal.Prepare(push, Sender(journal)));

        // Kept and unsent, sent, and done: the same push under another id is refused each time, naming the one that is kept.
        Assert.Equal(push.OperationId, Refused(JournalCode.Conflict, journal.Prepare(again, Sender(journal))).Subject);
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        Refused(JournalCode.Conflict, journal.Prepare(again, Sender(journal)));
        Ok(journal.Settle(push.OperationId, DispatchStatus.Confirmed, Seen(push)));
        Refused(JournalCode.Conflict, journal.Prepare(again, Sender(journal)));
        // Forgotten, it is still not sent a second time under another id.
        Ok(journal.Forget(ActionIntent.Record, push.OperationId));
        Refused(JournalCode.Forgotten, journal.Prepare(again, Sender(journal)));
        Assert.Empty(journal.Read().State.Actions);

        // One that was withdrawn before it was sent stands in nobody's way: the same thing is asked for anew.
        var later = push with { OperationId = "operation-later", Commit = new string('7', 40) };
        Ok(journal.Prepare(later, Sender(journal)));
        Ok(journal.Settle(later.OperationId, DispatchStatus.Superseded));
        Ok(journal.Prepare(later with { OperationId = "operation-later-2" }, Sender(journal)));
    }

    [Fact]
    public void An_action_that_does_not_say_its_pull_request_is_kept_with_it_and_a_draft_has_a_rule_of_its_own()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        var send = Under(journal, JournalLeases.Sender);

        // A reply goes to a thread, which says nothing of which pull request it is on: that is said when it is kept, and held to.
        var reply = push with
        {
            OperationId = "operation-reply", Operation = ActionOperation.Reply, Destination = new ActionDestination(Link.Host, Link.BaseRepositoryId, null, "PRRT_thread1"),
            Expected = [push.Expected[0] with { What = RemoteWhat.Thread, Name = "PRRT_thread1", Value = "version-1" }], Commit = null, BodyDigest = "sha256:" + new string('a', 64),
        };
        Assert.Null(reply.Problem);
        Refused(JournalCode.Unknown, journal.Prepare(reply, Sender(journal), link: "sha256:" + new string('0', 64)));
        Refused(JournalCode.Invalid, journal.Prepare(reply with { Destination = reply.Destination with { RepositoryId = "R_kgDOElsewhere" } }, Sender(journal), link: Key));
        Ok(journal.Prepare(reply, Sender(journal)));
        Refused(JournalCode.Unfenced, journal.Dispatching(reply.OperationId, send));                       // nobody said which pull request
        Refused(JournalCode.Unfenced, journal.Dispatching(reply.OperationId, send with { Watch = Key }));   // and it is not for whoever sends to say
        var said = reply with { OperationId = "operation-reply-2", BodyDigest = "sha256:" + new string('b', 64) };
        Ok(journal.Prepare(said, Sender(journal), link: Key));
        Assert.Equal(Key, journal.Read().State.ActionLinks.Single(l => l.OperationId == said.OperationId).Link);
        // Since the sixth review: which pull request a thread is of is what the host showed that watch's reader, never what was said
        // when the reply was kept. Said for this watch and not shown under it, it is nobody's yet.
        Refused(JournalCode.Unfenced, journal.Dispatching(said.OperationId, send));
        Ok(journal.SetSubjects(Reader(journal).Under!, Key, WatchSubjectKind.Thread, ["PRRT_thread1"]));
        Assert.NotNull(Ok(journal.Dispatching(said.OperationId, AtSend(send, said))).Token);

        // A draft: there is no pull request to watch yet. The sender's lease, and the person's own confirmation of that draft.
        var draft = FactFixtures.Whole(ActionIntent.Read(FactFixtures.Text(FactFixtures.Draft)));
        // Since the eighth review a draft is what is opened between two branches, whatever its head is at: another draft is from another branch.
        const string other = "refs/heads/booking-overlap-2";
        var granted = draft with
        {
            OperationId = "operation-draft-2", Destination = draft.Destination with { Ref = other }, Authorization = new ActionAuthorization(AuthorizationKind.Grant, "grant-1"),
            Expected = [new(RemoteWhat.Ref, other, draft.Commit), new(RemoteWhat.PullRequest, ActionIntent.PullName(draft.Destination.BaseRepositoryId!, draft.Destination.BaseRef!, draft.Destination.RepositoryId, other), null)],
        };
        Assert.Null(granted.Problem);
        Ok(journal.Prepare(draft, Sender(journal)));
        Ok(journal.Prepare(granted, Sender(journal)));
        Refused(JournalCode.Unfenced, journal.Dispatching(draft.OperationId, Under(journal, "drafts")));
        Refused(JournalCode.PersonOnly, journal.Dispatching(granted.OperationId, send));
        // The link that waits for this draft is watched, and the person stopped it: no draft is opened for it.
        var pending = FactFixtures.Link("pr-link.pending.json");
        Assert.Equal(draft.OperationId, pending.PendingOperation);
        Ok(Set(journal, pending, WatchState.Stopped, PrPolicy.Observe, "Not after all."));
        // (Since the eighth review what the controls make names the draft the person saw: the operation's id and the digest of all it sends.)
        JournalWrite Confirmed() => send with { Actor = ReferenceActor.Person, By = Acting(JournalActs.Dispatching, JournalActs.Sending(draft.OperationId, draft.Payload)) };
        Refused(JournalCode.StoppedByPerson, journal.Dispatching(draft.OperationId, Confirmed()));
        Ok(Set(journal, pending, WatchState.Watching, PrPolicy.Observe));
        // Since the sixth review the confirmation is not a word in the intent alone: what the window's controls made when the person
        // confirmed this very draft is given with the sender's lease, and one made for another draft is not this one's.
        Refused(JournalCode.PersonOnly, journal.Dispatching(draft.OperationId, send));
        Refused(JournalCode.Invalid, journal.Dispatching(draft.OperationId, send with { Actor = ReferenceActor.Person, By = Acting(JournalActs.Dispatching, granted.OperationId) }));
        Refused(JournalCode.Invalid, journal.Dispatching(draft.OperationId, send with { Actor = ReferenceActor.Person, By = Acting(JournalActs.Dispatching, JournalActs.Sending(granted.OperationId, granted.Payload)) }));
        Refused(JournalCode.Invalid, journal.Dispatching(draft.OperationId, send with { Actor = ReferenceActor.Person, By = Acting(JournalActs.Dispatching, draft.OperationId) }));   // the id alone names no draft
        Assert.Equal(DispatchStatus.Prepared, journal.Read().State.StatusOf(draft.OperationId));
        Assert.NotNull(Ok(journal.Dispatching(draft.OperationId, Confirmed())).Token);
    }

    [Fact]
    public void A_repairs_child_and_a_drivers_go_are_started_only_under_the_lease_named_for_that_work_and_a_repair_only_where_repairs_are_allowed()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var run = NewRun();
        Assert.True(Scheduler().Apply(run, new SubmitPlan("p1", 0, Plan("a")), T0).Ok);
        var (repair, go) = (FactFixtures.Intent(), Invocation(run));
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.Reserve(repair));
        Ok(journal.ReserveInvocation(go));

        Refused(JournalCode.Unfenced, journal.BeginRepair(repair.IntentId, Under(journal, JournalLeases.Sender).Under!));
        var repairs = Under(journal, JournalLeases.Repairs).Under!;
        Refused(JournalCode.PolicyForbids, journal.BeginRepair(repair.IntentId, repairs));   // the person allowed observing, and no repair
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.RepairLocally));
        Ok(journal.BeginRepair(repair.IntentId, repairs));

        Refused(JournalCode.Unfenced, journal.BeginInvocation(go.Reservation, new JournalWrite(Under: repairs)));
        Refused(JournalCode.Unfenced, journal.BeginInvocation(go.Reservation, Under(journal, JournalLeases.Run("another-run"))));
        Ok(journal.BeginInvocation(go.Reservation, Under(journal, JournalLeases.Run(go.RunId))));
    }

    [Fact]
    public void A_watched_links_cursor_is_its_by_what_was_declared_and_is_written_and_removed_only_under_the_watchers_lease()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        var reader = Under(journal, JournalLeases.Watcher, Key);
        var x = Under(journal, "x");

        Ok(journal.Cursor("counter", 1, "v1 1 0 -", reader));
        Assert.Equal(Key, journal.Read().State.Cursor("counter")!.Link);
        Assert.Equal(Key, Open(temp).Read().State.Cursor("counter")!.Link);   // as it is read back from the file
        // Any other lease writes nothing of the watch's, declared or not, and removes nothing of it.
        Refused(JournalCode.Unfenced, journal.Cursor("counter", 2, "v1 2 0 -", x with { Watch = Key }));
        Refused(JournalCode.Unfenced, journal.Cursor("counter", 2, "v1 2 0 -", x));
        Refused(JournalCode.Unfenced, journal.Cursor("counter", 2, "v1 2 0 -", Any(journal)));
        Refused(JournalCode.Unfenced, journal.DropCursor("counter", x));
        Assert.Equal(1, journal.Read().State.Cursor("counter")!.Sequence);
        // Nor is another watch's name a way to it.
        var other = Link with { HeadRef = "refs/heads/other" };
        Ok(Set(journal, other, WatchState.Watching, PrPolicy.Observe));
        Refused(JournalCode.Invalid, journal.Cursor("counter", 2, "v1 2 0 -", reader with { Watch = other.Fingerprint }));

        // However a watch's fingerprint is spelled in a name, a cursor under that name is not written without the watch.
        var hex = Key[(Key.IndexOf(':') + 1)..];
        foreach (var spelled in new[] { Key, Key.Replace(':', '.'), Key.Replace(':', '_'), Key.Replace(':', '-'), Key.ToUpperInvariant(), hex, hex.ToUpperInvariant(), string.Join('-', hex.Chunk(8).Select(c => new string(c))) })
        {
            Assert.Equal((spelled, JournalCode.Invalid), (spelled, journal.Cursor("github.watch." + spelled, 1, "v1 1 0 -", Any(journal)).Code));
            Assert.Equal((spelled, JournalCode.Invalid), (spelled, journal.Cursor("github.watch." + spelled, 1, "v1 1 0 -", x).Code));
            Assert.Equal((spelled, JournalCode.Invalid), (spelled, journal.Cursor("github.watch." + spelled, 1, "v1 1 0 -", reader with { Watch = other.Fingerprint }).Code));
        }
        Ok(journal.Cursor("github.watch." + hex, 1, "v1 1 0 -", reader));
        Refused(JournalCode.Unfenced, journal.DropCursor("github.watch." + hex, x));
        Ok(journal.DropCursors(["counter", "github.watch." + hex], reader));
        Assert.Empty(journal.Read().State.Cursors);
    }

    // ---------------------------------------------------------------- 3: what the host is said to have

    [Fact]
    public void What_the_host_has_is_said_under_the_senders_lease_to_a_journal_that_lost_what_it_knew_and_is_gone_by_for_a_while_only()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        var push = FactFixtures.PushIntent();

        // A journal that was never lost is told of no operation it does not know that the host has it: that would be "confirmed" with nothing sent.
        var send = Under(journal, JournalLeases.Sender);
        Refused(JournalCode.WrongState, journal.HostSaid(push, Seen(push), send));
        Refused(JournalCode.WrongState, journal.HostSaid(push, null, send));
        Assert.Null(journal.Read().State.Action(push.OperationId));
        Assert.Empty(journal.Read().State.Asked);

        // Lost and started afresh. A list of repairs from whoever asks does not end the wait: here it is the person's word alone.
        File.WriteAllText(journal.Path, "{");
        File.WriteAllText(journal.Path + ".bak", "{");
        Ok(journal.StartAfresh("Both files were damaged.", Acting(JournalActs.StartAfresh)));
        Assert.NotNull(journal.Read().State.WatchesLostAt);
        var child = ChildRef.Of(FactFixtures.Intent()).Ref!;
        Refused(JournalCode.PersonOnly, journal.Reconcile([child]));
        Refused(JournalCode.PersonOnly, journal.Reconcile([child], new JournalWrite(ReferenceActor.Host, "reconcile-1")));
        Assert.True(journal.Read().State.Unreconciled);
        Ok(journal.Reconcile([child], noRepairs: Acting(JournalActs.Reconcile)));
        Ok(journal.Acknowledge(Acting(JournalActs.Acknowledge)));

        // What the host has: from the sender, and from nobody else.
        send = Under(journal, JournalLeases.Sender);
        Refused(JournalCode.Unfenced, journal.HostSaid(push, null));
        Refused(JournalCode.Unfenced, journal.HostSaid(push, Seen(push), Under(journal, "x")));
        Refused(JournalCode.AskHost, journal.Prepare(push, Sender(journal)));
        Ok(journal.HostSaid(push, null, send));
        // "Not there" is gone by for a while. Said too long ago, the host is asked again: the request may have arrived since.
        clock.Pass(EngineeringJournal.AskedFor + TimeSpan.FromSeconds(1));
        Refused(JournalCode.AskHost, journal.Prepare(push, Sender(journal)));
        Ok(journal.HostSaid(push, null, send));
        clock.Pass(TimeSpan.FromMinutes(1));
        Ok(journal.Prepare(push, Sender(journal)));
        Assert.Empty(journal.Read().State.Asked);
    }

    // ---------------------------------------------------------------- 4: the seal, the note and the copy

    private static EngineeringJournal Sealed(TempFolder temp, byte[] key, TimeProvider? clock = null) => new(temp.Path, Project, clock, seal: new JournalSeal(key));

    [Fact]
    public void A_journal_opened_with_the_hosts_key_goes_by_no_file_that_was_not_sealed_with_it()
    {
        using var temp = new TempFolder();
        using var elsewhere = new TempFolder();
        var key = RandomNumberGenerator.GetBytes(32);
        var journal = Sealed(temp, key);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
        Assert.StartsWith("hmac-sha256:", (string)JsonNode.Parse(File.ReadAllText(journal.Path))!["seal"]!);
        Assert.Throws<ArgumentException>(() => new JournalSeal(new byte[16]));

        // Whoever can write the folder writes a whole journal of their own, with a right digest, further on than the journal was last seen.
        var forged = Open(elsewhere);
        for (var i = 1; i <= 5; i++) Ok(forged.Cursor("page", i, "forged " + i, Any(forged)));
        File.Copy(forged.Path, journal.Path, overwrite: true);
        Assert.Null(Open(elsewhere).Read().Problem);   // without a key it is a journal like any other

        // It is not gone by: it is a file that can't be read, and the copy before it, which is sealed, is what the journal is brought back from.
        var view = Sealed(temp, key).Read();
        Assert.Null(view.Problem);
        Assert.NotNull(view.State.Recovered);
        Assert.Equal("first", view.State.Cursor("page")!.Value);
        // With both files someone else's there is nothing to go by, and with another key neither is this host's.
        File.Copy(forged.Path, journal.Path + ".bak", overwrite: true);
        Assert.Equal(JournalCode.Damaged, Sealed(temp, key).Read().Problem);
    }

    [Fact]
    public void A_sealed_journal_is_neither_read_nor_written_without_the_key_or_with_another()
    {
        using var temp = new TempFolder();
        var key = RandomNumberGenerator.GetBytes(32);
        var journal = Sealed(temp, key);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
        var before = File.ReadAllBytes(journal.Path);

        Assert.Equal(JournalCode.Sealed, Open(temp).Read().Problem);
        Refused(JournalCode.Sealed, Open(temp).Cursor("page", 3, "third", Any(Open(temp))));
        Refused(JournalCode.Sealed, Open(temp).StartAfresh("To write over it.", Acting(JournalActs.StartAfresh)));
        Assert.Equal(JournalCode.Damaged, Sealed(temp, RandomNumberGenerator.GetBytes(32)).Read().Problem);
        Assert.Equal(before, File.ReadAllBytes(journal.Path));
        Assert.Equal(2, Sealed(temp, key).Read().State.Cursor("page")!.Sequence);
    }

    [Fact]
    public void A_journal_from_before_there_were_seals_is_not_read_with_a_key_whatever_else_is_or_is_not_on_disk()
    {
        using var temp = new TempFolder();
        var key = RandomNumberGenerator.GetBytes(32);
        var old = Open(temp);
        Ok(old.Cursor("page", 1, "first", Any(old)));
        Ok(old.Cursor("page", 2, "second", Any(old)));
        // As a LlamaTree before this wrote it: version 1, with no seal, and the note beside it unsealed.
        var asItWas = (old.Read().State with { Schema = 1 }).ToText();
        File.WriteAllText(old.Path, asItWas);
        File.Delete(old.Path + ".bak");
        Assert.Equal(1, (int)JsonNode.Parse(asItWas)!["schema"]!);

        // Since the sixth review (no sealed journal has shipped, so there is none "from before" to read once): with a key nothing
        // unsealed is gone by, whatever the note beside it says or whether it is there at all. Before, this file was read and sealed,
        // and so was any file put there by whoever removed the note.
        var journal = Sealed(temp, key);
        var note = Path.Combine(temp.Path, EngineeringJournal.SeenFolderName, Project + ".json");
        Assert.True(File.Exists(note));
        Assert.Equal(JournalCode.Damaged, journal.Read().Problem);
        Refused(JournalCode.Damaged, journal.Cursor("page", 3, "third", Any(journal)));
        File.Delete(note);
        Assert.Equal(JournalCode.Damaged, Sealed(temp, key).Read().Problem);
        Refused(JournalCode.Damaged, Sealed(temp, key).Cursor("page", 3, "third", Any(journal)));
        Assert.Equal(asItWas, File.ReadAllText(journal.Path));   // and it is left as it is
        // The person starts afresh, and what is written from then on is sealed.
        Ok(journal.StartAfresh("A journal from before there were seals.", Acting(JournalActs.StartAfresh)));
        Assert.Null(journal.Read().State.Cursor("page"));
        Ok(journal.Cursor("page", 3, "third", Any(journal)));
        var written = JsonNode.Parse(File.ReadAllText(journal.Path))!;
        Assert.Equal((EngineeringJournal.Version, true), ((int)written["schema"]!, written["seal"] != null));

        // An unsealed file is not this journal, of whatever version it says it is.
        File.WriteAllText(journal.Path, asItWas);
        var back = Sealed(temp, key).Read();
        Assert.Null(back.Problem);
        Assert.NotNull(back.State.Recovered);   // the sealed copy before it is what is gone by, as after any file that can't be read
        File.WriteAllText(journal.Path, asItWas);
        File.WriteAllText(journal.Path + ".bak", asItWas);
        Assert.Equal(JournalCode.Damaged, Sealed(temp, key).Read().Problem);
        // And a file of this version without a seal never was one a host with a key wrote.
        using var fresh = new TempFolder();
        Ok(Open(fresh).Cursor("page", 1, "first", Any(Open(fresh))));
        Assert.Equal(JournalCode.Damaged, Sealed(fresh, key).Read().Problem);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("7")]
    [InlineData("""{ "project": "project1" }""")]
    [InlineData("""{ "project": "project1", "revision": null, "epoch": null, "digest": null }""")]
    [InlineData("""{ "project": "project1", "revision": "3", "epoch": 1, "digest": "x" }""")]
    [InlineData("""{ "project": "project1", "revision": 3.5, "epoch": 1, "digest": "x" }""")]
    [InlineData("""{ "project": "project1", "revision": 3, "epoch": 1, "digest": 5 }""")]
    [InlineData("""{ "project": "project1", "revision": 9223372036854775807, "epoch": 9223372036854775807, "digest": "x" }""")]
    [InlineData("""{ "project": "project1", "revision": 99999999999999999999999999, "epoch": 1, "digest": "x" }""")]
    [InlineData("""{ "project": "project1", "revision": -4, "epoch": 1, "digest": "x" }""")]
    public void A_note_that_is_not_a_whole_note_says_nothing_and_breaks_nothing(string note)
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
        var path = Path.Combine(temp.Path, EngineeringJournal.SeenFolderName, Project + ".json");
        Assert.True(File.Exists(path));

        foreach (var files in new[] { "both", "none" })
        {
            File.WriteAllText(path, note);
            var view = Open(temp).Read();
            Assert.Null(view.Problem);
            Ok(Open(temp).Cursor("other-" + files, 1, "first", Any(Open(temp))));   // and the journal is written as ever
            // With the journal's files gone too, nothing is known of it: an empty journal, as when the note is lost with them. Never an error.
            Lose(journal);
            File.WriteAllText(path, note);
            Assert.Null(Open(temp).Read().Problem);
            Assert.Equal(0, Open(temp).Read().State.Revision);
        }
    }

    [Fact]
    public void A_copy_that_is_not_this_journals_beside_a_file_that_is_costs_the_copy_and_nothing_else()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var theirs = new EngineeringJournal(temp.Path, "project2");
        Ok(theirs.Cursor("page", 1, "theirs", Any(theirs)));
        var newer = """{ "schema": 99, "journal": "llamatree-engineering-journal", "revision": 7 }""";

        foreach (var (what, copy) in new (string, byte[])[] { ("another project's", File.ReadAllBytes(theirs.Path)), ("a newer LlamaTree's", System.Text.Encoding.UTF8.GetBytes(newer)), ("not a journal", "{"u8.ToArray()) })
        {
            Ok(journal.Cursor("page-" + what.Length, 1, "first", Any(journal)));
            Ok(journal.Cursor("page-" + what.Length, 2, "second", Any(journal)));
            File.WriteAllBytes(journal.Path + ".bak", copy);

            var view = Open(temp).Read();
            Assert.True(view.Problem == null && view.State.Recovered == null, what);
            Assert.Equal(2, view.State.Cursor("page-" + what.Length)!.Sequence);
            Ok(Open(temp).Cursor("page-" + what.Length, 3, "third", Any(Open(temp))));
            Assert.Null(Open(temp).Read().State.Recovered);
            // The file is gone, and the copy is not fallen back to: that is found for what it is, never taken for this journal.
            Assert.Equal(Project, FactFixtures.Whole(JournalState.Read(File.ReadAllText(journal.Path + ".bak"))).Project);
        }
        // What was someone else's was put aside under another name, not written over.
        output.WriteLine(string.Join(", ", Directory.GetFiles(journal.Folder).Select(Path.GetFileName)));
        Assert.Contains(Directory.GetFiles(journal.Folder), f => File.ReadAllText(f).Contains("theirs"));
    }

    // ---------------------------------------------------------------- 5: the person's act

    [Fact]
    public void What_the_person_did_is_taken_for_that_act_on_that_thing_once_and_only_while_it_is_fresh()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        var push = FactFixtures.PushIntent();
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(journal.Prepare(push, Sender(journal)));
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        var acts = journal.Read().State.PersonActs.Count;

        // The person pauses the watch. What that click made is good for that, and for nothing else.
        var pause = Acting(JournalActs.Watch, JournalActs.WatchTo(Key, WatchState.Paused, PrPolicy.PublishRepairs));
        Refused(JournalCode.Invalid, journal.Abandon(push.OperationId, "It will not arrive.", pause));
        Refused(JournalCode.WrongState, journal.StartAfresh("To be rid of it.", pause));   // (there is nothing to start afresh from, whoever asks)
        Refused(JournalCode.Invalid, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, pause));
        Refused(JournalCode.Invalid, journal.Watch(Link, WatchState.Watching, PrPolicy.PublishRepairs, how: JournalWrite.ByPerson(pause)));                              // another state
        Refused(JournalCode.Invalid, journal.Watch(Link with { HeadRef = "refs/heads/other" }, WatchState.Paused, PrPolicy.PublishRepairs, "Paused.", JournalWrite.ByPerson(pause)));   // another watch
        Refused(JournalCode.Invalid, journal.Acknowledge(Me));   // and one that names no act is taken for none
        Assert.Equal(acts, journal.Read().State.PersonActs.Count);

        Ok(journal.Watch(Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused.", JournalWrite.ByPerson(pause)));
        var kept = journal.Read().State.PersonActs[^1];
        Assert.Equal((pause.Id, JournalActs.Watch, pause.Subject, "a test", clock.Wall, journal.Read().State.Revision), (kept.Id, kept.Act, kept.Subject, kept.Surface, kept.At, kept.Revision));
        Assert.Equal(pause.Id, Open(temp, clock).Read().State.PersonActs[^1].Id);   // as it is read back from the file

        // Used, it is used up: the watch set going by someone else is not paused a second time with it.
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Refused(JournalCode.PersonActSpent, journal.Watch(Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused.", JournalWrite.ByPerson(pause)));
        Assert.Equal(WatchState.Watching, journal.Read().State.Watch(Key)!.State);

        // One that was never used is good for two minutes, and for no longer; nor is one from a time yet to come.
        var late = Acting(JournalActs.Abandon, push.OperationId);
        clock.Pass(EngineeringJournal.PersonActFor + TimeSpan.FromSeconds(1));
        Refused(JournalCode.PersonActSpent, journal.Abandon(push.OperationId, "It will not arrive.", late));
        var early = JournalPerson.AtControls("a test", JournalActs.Abandon, push.OperationId, new JournalClock(clock.Wall.AddDays(30)));
        Refused(JournalCode.PersonActSpent, journal.Abandon(push.OperationId, "It will not arrive.", early));
        Assert.Equal(DispatchStatus.Dispatched, journal.Read().State.StatusOf(push.OperationId));
        Ok(journal.Abandon(push.OperationId, "It will not arrive.", Acting(JournalActs.Abandon, push.OperationId)));
    }

    [Fact]
    public void The_person_ends_a_watch_in_one_change_with_its_cursors()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        var reader = Under(journal, JournalLeases.Watcher, Key);
        Ok(journal.Cursor("counter", 1, "v1 1 0 -", reader));
        Ok(journal.Cursor("pages", 1, "first", reader));
        Ok(journal.Cursor("project.list", 1, "first", Any(journal)));
        var before = journal.Read().State.Revision;

        Refused(JournalCode.PersonOnly, journal.EndWatch(Key, "Unlinked.", null!));
        Refused(JournalCode.Invalid, journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true))));   // made for forgetting, not for stopping
        Ok(journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: false))));
        var stopped = journal.Read().State;
        Assert.Equal((before + 1, WatchState.Stopped, ReferenceActor.Person, "Unlinked."), (stopped.Revision, stopped.Watch(Key)!.State, stopped.Watch(Key)!.By, stopped.Watch(Key)!.Why));
        Assert.Equal(["project.list"], stopped.Cursors.Select(c => c.Name));

        Ok(journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        var gone = journal.Read().State;
        Assert.Equal((before + 2, (WatchEntry?)null), (gone.Revision, gone.Watch(Key)));
        Assert.Equal([Key], gone.GoneWatches);
        Refused(JournalCode.ForgottenByPerson, journal.Renew(reader.Under!, Key));
    }

    // ---------------------------------------------------------------- 7: what is a credential and what is not

    [Theory]
    [InlineData("5e4d3c2b1a0f9e8d7c6b5a493827160f5e4d3c2b")]
    [InlineData("The head is now 5e4d3c2b1a0f9e8d7c6b5a493827160f5e4d3c2b, pushed by the repair.")]
    [InlineData("sha256:9e8d7c6b5a493827160f5e4d3c2b1a0f9e8d7c6b5a493827160f5e4d3c2b1a0f")]
    [InlineData("sha1:5e4d3c2b1a0f9e8d7c6b5a493827160f5e4d3c2b")]
    [InlineData("0x00000000deadbeef00000000deadbeef00000000")]
    [InlineData("refs/heads/fix/token=refresh-flow")]
    [InlineData("refs/heads/feature/password=reset-form")]
    [InlineData("refs/heads/fix/pass=through-mode")]
    [InlineData("refs/heads/sk-rename-the-store-layer-files")]
    [InlineData("refs/heads/LT-244-P56-01/engineering-journal-fourth-review-fixes-and-tests")]
    [InlineData("The token: expired")]
    [InlineData("CI pass: 12/12")]
    [InlineData("Authorization: lost")]
    [InlineData("secret: scanning")]
    [InlineData("returned 404.")]
    [InlineData("GET /repos/owner/repository/pulls/12 returned 404.")]
    [InlineData("https://github.com/owner/repository/pull/12")]
    [InlineData("The password was reset by the owner.")]
    public void These_are_ids_refs_and_sentences_and_are_kept(string words)
    {
        Assert.Null(JournalSecrets.Kind(words, words: true));
        Assert.False(JournalSecrets.Personal(words));
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 1, words, Any(journal)));
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.Observe, words));
    }

    [Theory]
    [InlineData("sk_live_4eC39HqLyjWDarjtT1zdp7dc", "Issued")]
    [InlineData("rk_test_4eC39HqLyjWDarjtT1zdp7dc", "Issued")]
    [InlineData("ya29.a0AfH6SMBx-0123456789abcdefghij", "Issued")]
    [InlineData("https://hooks.slack.com/services/T00000000/B00000000/XXXXXXXXXXXXXXXXXXXXXXXX", "Issued")]
    [InlineData("ghp_0123456789abcdefghijklmnopqrstuvwxyzAB", "Issued")]
    [InlineData("sk-proj-Ab12Cd34Ef56Gh78Ij90Kl12", "Issued")]
    [InlineData("the password is hunter2", "Keyed")]
    [InlineData("password=hunter2", "Keyed")]
    [InlineData("api_key: Zx81spectrum", "Keyed")]
    [InlineData("redis://:s3cretpw@cache.internal:6379/0", "Keyed")]
    [InlineData("Authorization: Bearer abcdef0123456789", "Keyed")]
    [InlineData("aws_secret_access_key = wJalrXUtnFEMIK7MDENGbPxRfiCYEXAMPLEKEY12", "Keyed")]
    [InlineData("It printed wJalrXUtnFEMIK7MDENGbPxRfiCYEXAMPLEKEY12 to the log", "Run")]
    [InlineData("secret 0123456789abcdef0123456789abcdef", "Run")]
    [InlineData("token=0123456789abcdef0123456789abcdef", "Keyed")]
    [InlineData("MIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7VJTUt9Us8cKjMzEf\nYyjiWA4R4ypbHjGaXKA1cLwxhmbdIRLdPqMpSH0mkkwdRSCm8BV3X1KgLRCqMJ0dTtk6\nbDhA", "Run")]
    public void These_are_credentials_by_their_shape_and_are_told_apart_by_kind(string words, string kind)
    {
        Assert.Equal(kind, JournalSecrets.Kind(words, words: true)?.ToString());
        Assert.Equal(kind == nameof(SecretKind.Issued), JournalSecrets.IsIssued(words));
        Assert.Equal(kind == nameof(SecretKind.Issued), JournalSecrets.IssuedShapes.IsMatch(words));
        if (words.Contains('\n')) return;   // more than one line is refused as not one line, before anything is looked at
        using var temp = new TempFolder();
        var journal = Open(temp);
        Refused(JournalCode.Sensitive, journal.Cursor("page", 1, words, Any(journal)));   // a cursor's value is looked at as words are
        Refused(JournalCode.Sensitive, Set(journal, Link, WatchState.Paused, PrPolicy.Observe, "Because of " + words));
        Assert.False(File.Exists(journal.Path) && File.ReadAllText(journal.Path).Contains(words));
    }

    [Fact]
    public void A_key_block_is_one_span_from_its_first_line_through_its_last()
    {
        const string body = "b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW";
        var text = "Before.\n-----BEGIN OPENSSH PRIVATE KEY-----\n" + body + "\nQyNTUxOQ==\n-----END OPENSSH PRIVATE KEY-----\nBetween.\n-----BEGIN RSA PRIVATE KEY-----\n" + body + "\ncut off here";
        var spans = JournalSecrets.Armoured(text);
        Assert.Equal(2, spans.Count);
        var first = text.Substring(spans[0].Start, spans[0].Length);
        Assert.StartsWith("-----BEGIN OPENSSH", first);
        Assert.EndsWith("-----END OPENSSH PRIVATE KEY-----", first);
        // With no END of its own it was cut off: its first line and the lines of key material after it, and (since the sixth
        // review) not whatever else follows to the end of the text.
        Assert.Equal("-----BEGIN RSA PRIVATE KEY-----\n" + body, text.Substring(spans[1].Start, spans[1].Length));
        Assert.StartsWith("-----BEGIN RSA", text[spans[1].Start..]);
        Assert.Empty(JournalSecrets.Armoured("Nothing of the kind."));
        Assert.Empty(JournalSecrets.Armoured(null));
    }

    [Fact]
    public void An_accounts_name_is_one_that_tells_whose_it_is_and_never_makes_a_lease_untakeable()
    {
        Assert.Null(JournalSecrets.AccountName("owner"));    // five characters: a word any name may have in it
        Assert.Null(JournalSecrets.AccountName("runner"));   // one of the names accounts are given by the dozen
        Assert.Equal("alicia", JournalSecrets.AccountName("alicia"));
        Assert.Equal("window-1@" + JournalSecrets.AccountMark + "-laptop", JournalSecrets.Unnamed("window-1@Alicia-laptop", "alicia"));
        Assert.Equal("window-1@malicia", JournalSecrets.Unnamed("window-1@malicia", "alicia"));

        using var temp = new TempFolder();
        var journal = Open(temp);
        var lease = Taken(journal.Acquire(JournalLeases.Watcher, "the owner's window on " + Environment.MachineName.Length + " as " + Environment.UserName, Ttl));
        Ok(journal.Renew(lease));
        Assert.Equal(lease.Holder, journal.Read().State.Lease(JournalLeases.Watcher)!.Holder);
    }

    // ---------------------------------------------------------------- 9: a request sent again, and a renewal for nothing

    [Fact]
    public void A_request_sent_again_is_told_it_is_fenced_now_and_a_renewal_for_a_watch_that_is_not_kept_says_so()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        var reader = Under(journal, JournalLeases.Watcher, Key) with { RequestId = "write-1" };
        Ok(journal.Cursor("page", 1, "first", reader));
        Assert.True(Ok(journal.Cursor("page", 1, "first", reader)).Replayed);

        // The person pauses. The same request sent again is not answered "done, as before": it is told what stands in its way now.
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.Observe, "Paused by the person."));
        Refused(JournalCode.PausedByPerson, journal.Cursor("page", 1, "first", reader));
        // And once the lease is someone else's, likewise.
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.Release(reader.Under!));
        Refused(JournalCode.LeaseLost, journal.Cursor("page", 1, "first", reader));

        var lease = Taken(journal.Acquire(JournalLeases.Watcher, "window-b", Ttl));
        Refused(JournalCode.Unknown, journal.Renew(lease, "sha256:" + new string('0', 64)));
        Ok(journal.Renew(lease, Key));
        Ok(journal.Renew(lease));
    }

    // ---------------------------------------------------------------- 10: the project's key

    [Fact]
    public void A_git_file_that_merely_names_a_repositorys_git_folder_makes_the_folder_nothing_of_that_repositorys()
    {
        using var temp = new TempFolder();
        var main = Path.Combine(temp.Path, "Main");
        Directory.CreateDirectory(Path.Combine(main, ".git"));
        var key = EngineeringJournal.ProjectKey(main, main);

        // A folder anyone made, with a .git file pointing straight at the repository's own Git folder: no worktree, and no checkout of it.
        var stray = Directory.CreateDirectory(Path.Combine(temp.Path, "stray")).FullName;
        File.WriteAllText(Path.Combine(stray, ".git"), "gitdir: " + Path.Combine(main, ".git").Replace('\\', '/') + "\n");
        Assert.False(EngineeringJournal.TryProjectKey(stray, main, out var none, out var why));
        Assert.Null(none);
        Assert.Contains("name this folder back", why);
        Assert.Equal(key, EngineeringJournal.ProjectKey(main, main));
    }

    [Fact]
    public void A_main_checkout_whose_git_folder_is_kept_apart_is_served_when_that_git_folder_names_it_back()
    {
        using var temp = new TempFolder();
        var (checkout, apart) = (Directory.CreateDirectory(Path.Combine(temp.Path, "Checkout", "src")).Parent!.FullName, Directory.CreateDirectory(Path.Combine(temp.Path, "git-dirs", "checkout.git")).FullName);
        File.WriteAllText(Path.Combine(checkout, ".git"), "gitdir: " + apart.Replace('\\', '/') + "\n");

        // Until the Git folder says this is its working folder, the .git file is anyone's claim.
        Assert.False(EngineeringJournal.TryProjectKey(checkout, checkout, out _, out _));
        File.WriteAllText(Path.Combine(apart, "config"), "[core]\n\trepositoryformatversion = 0\n\tbare = false\n\tworktree = " + checkout.Replace('\\', '/') + "\n[remote \"origin\"]\n\turl = https://example.invalid/x.git\n");
        var key = EngineeringJournal.ProjectKey(checkout, checkout);
        Assert.Matches("^[a-f0-9]{24}$", key);
        Assert.Equal(key, EngineeringJournal.ProjectKey(Path.Combine(checkout, "src"), checkout));
        // Another folder that names the same Git folder is not it.
        var copy = Directory.CreateDirectory(Path.Combine(temp.Path, "Copy")).FullName;
        File.WriteAllText(Path.Combine(copy, ".git"), "gitdir: " + apart.Replace('\\', '/') + "\n");
        Assert.False(EngineeringJournal.TryProjectKey(copy, checkout, out _, out _));
        Assert.False(EngineeringJournal.TryProjectKey(copy, copy, out _, out _));
    }

    [Fact]
    public void A_folders_name_is_given_as_its_own_folder_lists_it_where_only_the_case_of_letters_differs()
    {
        using var temp = new TempFolder();
        var real = Directory.CreateDirectory(Path.Combine(temp.Path, "Repo", "Sub Folder")).FullName;
        var listed = JournalPaths.Listed(Path.Combine(temp.Path, "repo", "SUB FOLDER"));
        Assert.EndsWith(Path.Combine("Repo", "Sub Folder"), listed);
        Assert.Equal(JournalPaths.Listed(real), listed);
        // What is not there stays as given, and so does a name that is listed exactly.
        Assert.EndsWith(Path.Combine("Repo", "nothing-here"), JournalPaths.Listed(Path.Combine(temp.Path, "repo", "nothing-here")));
    }

    // ---------------------------------------------------------------- 11: a lease's name and length

    [Fact]
    public void A_lease_name_once_taken_with_a_secret_is_taken_only_with_it_and_no_lease_lasts_longer_than_the_journal_says()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);

        // What a name is taken with is made up at random: long enough, and not one character over and over.
        Refused(JournalCode.Invalid, journal.Acquire(JournalLeases.Watcher, "window-a", Ttl, new string('a', 40)));
        Refused(JournalCode.Invalid, journal.Acquire(JournalLeases.Watcher, "window-a", Ttl, "0123456789abcdef"));
        var mine = Taken(journal.Acquire(JournalLeases.Watcher, "window-a", TimeSpan.FromDays(1), Secret));
        var kept = journal.Read().State;
        Assert.Equal(EngineeringJournal.MaxLeaseSeconds, kept.Lease(JournalLeases.Watcher)!.TtlSeconds);   // asked for a day: given the longest there is
        var text = File.ReadAllText(journal.Path);
        Assert.DoesNotContain(Secret, text);
        Assert.DoesNotContain(Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Secret))), text);   // nor a bare digest of it
        Assert.StartsWith("s1:", kept.LeaseProofs.Single().Proof);

        // Given back, or run out: the name is still not anyone's to sit on.
        Ok(journal.Release(mine));
        Refused(JournalCode.NotHolder, journal.Acquire(JournalLeases.Watcher, "squatter", TimeSpan.FromDays(1)));
        Refused(JournalCode.NotHolder, journal.Acquire(JournalLeases.Watcher, "squatter", TimeSpan.FromDays(1), "another-secret-0123456789-abcdefghijklm"));
        Assert.Null(journal.Read().State.Lease(JournalLeases.Watcher));
        // Another window of the same host has the name's secret, and a holder's name of its own.
        var theirs = Taken(Open(temp, clock).Acquire(JournalLeases.Watcher, "window-b", Ttl, Secret));
        Assert.True(theirs.Epoch > mine.Epoch);
        // A lease that says it lasts a day (as one could, once) is waited for no longer than the longest there is now.
        var third = Open(temp, clock);
        Refused(JournalCode.LeaseHeld, third.Acquire(JournalLeases.Watcher, "window-c", Ttl, Secret));
        clock.Pass(Ttl);
        Taken(third.Acquire(JournalLeases.Watcher, "window-c", Ttl, Secret));

        // The way out of a secret that is lost is the person's.
        Refused(JournalCode.PersonOnly, journal.ResetLease(JournalLeases.Watcher, null!));
        Ok(journal.ResetLease(JournalLeases.Watcher, Acting(JournalActs.ResetLease, JournalLeases.Watcher)));
        Assert.Empty(journal.Read().State.LeaseProofs);
    }

    // ---------------------------------------------------------------- 12: the folder is this account's alone

    [WindowsFact]
    public void The_journals_folder_is_this_accounts_alone_also_under_the_accounts_own_folder_and_when_it_was_there_already()
    {
        if (!OperatingSystem.IsWindows()) return;
        // Under the account's own folder, where the folder above is not kept from everyone else by that alone.
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LlamaTree-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var made = Path.Combine(root, "made");
            var there = Directory.CreateDirectory(Path.Combine(root, "there")).FullName;   // there already, with whatever it took over from above
            File.WriteAllText(Path.Combine(there, "journal.json"), "{}");
            var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            foreach (var folder in new[] { made, there })
            {
                new JournalFiles().MakeFolder(folder);
                var acl = new DirectoryInfo(folder).GetAccessControl();
                Assert.True(acl.AreAccessRulesProtected, folder);
                var rules = acl.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
                Assert.NotEmpty(rules);
                Assert.All(rules, r => Assert.Equal(me, r.IdentityReference));
            }
            // A file that was in it takes the folder's new access, and no more.
            var file = new FileInfo(Path.Combine(there, "journal.json")).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
            Assert.All(file, r => Assert.Equal(me, r.IdentityReference));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
