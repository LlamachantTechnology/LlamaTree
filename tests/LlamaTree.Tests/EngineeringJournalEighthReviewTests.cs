using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>What the eighth review found of the journal: a full journal and a clock that was ahead once kept the person out, a reply sent twice by one more expectation, and whose word a count, a draft and a pull request's own id were.</summary>
public class EngineeringJournalEighthReviewTests(ITestOutputHelper output)
{
    // The journal as these tests work in it: begun by the person, and with the lease of Any taken (see Journals.Opened).
    private static EngineeringJournal Open(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null) => Opened(temp, clock, files, wait);

    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
    private static readonly PrLink Link = FactFixtures.Link();
    private static readonly string Key = Link.Fingerprint;
    /// <summary>Another pull request from the same head branch, into another base: a push to that branch moves the head of both.</summary>
    private static readonly PrLink Other = Link with { BaseRef = "refs/heads/release", Number = 13, NodeId = "PR_kwDOExample13" };
    private static readonly string OtherKey = Other.Fingerprint;
    private const int MaxBytes = LlamaTree.Teams.Engineering.Facts.FactObject.MaxBytes;

    private static JournalLease Taken(JournalAnswer answer) => Ok(answer).Lease!;
    private static EngineeringJournal Sealed(TempFolder temp, byte[] key, TimeProvider? clock = null) => new(temp.Path, Project, clock, seal: new JournalSeal(key));
    private static string Note(TempFolder temp) => Path.Combine(temp.Path, EngineeringJournal.SeenFolderName, Project + ".json");
    /// <summary>The person at the window's controls, by a clock, saying which revision the window had read where a test is about that.</summary>
    private static JournalPerson Person(string act, string? subject, TimeProvider? clock = null, long? seen = null) => JournalPerson.AtControls("a test", act, subject, clock, seen);
    private static JournalWrite Confirming(JournalWrite send, ActionIntent intent, TimeProvider? clock = null) =>
        send with { Actor = ReferenceActor.Person, By = Person(JournalActs.Dispatching, JournalActs.Sending(intent.OperationId, intent.Payload), clock) };

    private static ActionIntent About(string operation, string id, string subject, string value = "version-1", char body = 'a')
    {
        var push = FactFixtures.PushIntent();
        var run = operation == ActionOperation.RetryWorkflow;
        var intent = push with
        {
            OperationId = id, Operation = operation, Destination = new ActionDestination(Link.Host, Link.BaseRepositoryId, null, subject),
            Expected = [new RemoteExpectation(run ? RemoteWhat.WorkflowAttempt : RemoteWhat.Thread, subject, value)], Commit = null,
            BodyDigest = operation == ActionOperation.Reply ? "sha256:" + new string(body, 64) : null,
        };
        Assert.Null(intent.Problem);
        return intent;
    }

    /// <summary>A push of its own, to a branch of its own, resting on decisions of <paramref name="length"/> characters together: what fills a journal.</summary>
    private static ActionIntent Fill(int i, int length = 3900)
    {
        var (push, at) = (FactFixtures.PushIntent(), $"refs/heads/fill-{i:D4}");
        return push with
        {
            OperationId = $"operation-fill-{i:D4}", Destination = push.Destination with { Ref = at }, Expected = [new RemoteExpectation(RemoteWhat.Ref, at, null)],
            Decisions = [.. Enumerable.Range(0, 8).Select(d => $"decision {d} of {i:D4} " + new string('d', length / 8 - 30))],
        };
    }

    private static int Size(JournalState state) => Encoding.UTF8.GetByteCount(state.ToText());

    /// <summary>The journal with as many such pushes kept in it as bring its file to within one of them (and four hundred bytes) below <paramref name="target"/>.</summary>
    private static JournalState Filled(JournalState start, int target)
    {
        start = start with { Revision = start.Revision + 1, Actions = [] };
        // The separator and indentation between two entries cost different bytes from the
        // first entry in an empty array. Measure that increment with this platform's newlines.
        var first = Size(start with { Actions = [Fill(0)] });
        var one = first - Size(start);
        var next = Size(start with { Actions = [Fill(0), Fill(1)] }) - first;
        var count = 1 + (target - first - 400) / next;
        var filled = start with { Actions = [.. Enumerable.Range(0, count).Select(i => Fill(i))] };
        Assert.InRange(Size(filled), target - 400 - one - 200, target - 200);
        return filled;
    }

    private static string Repository(TempFolder temp, string name)
    {
        var repo = Path.Combine(temp.Path, name);
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        return repo;
    }

    /// <summary>Something that writes in the checkout puts its Git folder aside and leaves a file naming a made-up one, whose config names the checkout back: its files then say it is another repository.</summary>
    private static void Switch(TempFolder temp, string repo)
    {
        Directory.Move(Path.Combine(repo, ".git"), Path.Combine(repo, ".git-aside"));
        var made = Directory.CreateDirectory(Path.Combine(temp.Path, "made-up-" + Path.GetFileName(repo))).FullName;
        File.WriteAllText(Path.Combine(made, "config"), "[core]\n\tworktree = " + repo.Replace("\\", "/") + "\n");
        File.WriteAllText(Path.Combine(repo, ".git"), "gitdir: " + made + "\n");
    }

    // ---------------------------------------------------------------- B: a full journal

    [Fact]
    public void In_a_journal_that_was_filled_the_person_still_pauses_stops_ends_and_allows_less()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        var (send, any) = (Sender(journal), Any(journal));
        // Filled by whoever holds the sender's lease, to just under where everyone but the person is stopped.
        File.WriteAllText(journal.Path, Filled(journal.Read().State, MaxBytes - JournalState.ReservedBytes).ToText());
        Assert.Null(journal.Read().Problem);
        // Topped up until refused, with ever smaller things: what is left over is then less than anything takes.
        void TopUp(int from)
        {
            Assert.Contains(Enumerable.Range(from, 4), i => journal.Prepare(Fill(i), send) is var a && (a.Ok ? false : a.Code == JournalCode.Full ? true : throw new Xunit.Sdk.XunitException(a.Message)));
            Assert.Contains(Enumerable.Range(from, 20), i => journal.Cursor("fill-" + i, 1, new string('v', 300), any).Code == JournalCode.Full);
            Assert.Contains(Enumerable.Range(from, 20), i => journal.Cursor("f" + i, 1, "v", any).Code == JournalCode.Full);
            Assert.InRange(new FileInfo(journal.Path).Length, MaxBytes - JournalState.ReservedBytes - 20_000, MaxBytes - JournalState.ReservedBytes);
        }
        TopUp(5000);
        Ok(journal.Renew(any.Under!));   // what makes it no larger is taken: this is not a journal nobody can use

        // Before: refused as "full", every one. The person's pause, the policy allowed less, a pull request paused before it was ever kept.
        Ok(journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", Acting(JournalActs.SetState, JournalActs.StateOf(Key, WatchState.Paused))));
        Ok(journal.SetWatchPolicy(Key, PrPolicy.Observe, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.Observe))));
        Ok(journal.SetWatchState(OtherKey, WatchState.Paused, "Not this one.", Acting(JournalActs.SetState, JournalActs.StateOf(OtherKey, WatchState.Paused)), of: Other));
        var state = journal.Read().State;
        Assert.Equal((WatchState.Paused, PrPolicy.Observe, WatchState.Paused), (state.Watch(Key)!.State, state.Watch(Key)!.Policy, state.Watch(OtherKey)!.State));
        // The room is for what lowers leave. What gives leave waits until something was forgotten, like everything else.
        Assert.InRange(new FileInfo(journal.Path).Length, MaxBytes - JournalState.ReservedBytes, MaxBytes);
        Refused(JournalCode.Full, journal.SetWatchState(Key, WatchState.Watching, null, Acting(JournalActs.SetState, JournalActs.StateOf(Key, WatchState.Watching))));
        Refused(JournalCode.Full, journal.Prepare(Fill(6000), send));

        // To the brim, the person's room included, with many of the person's acts kept: the oldest of those make way.
        var old = Enumerable.Range(0, 150).Select(i => new PersonAct(Guid.NewGuid().ToString("N"), JournalActs.SetState, JournalActs.StateOf(Key, WatchState.Paused), new string('s', 150), DateTime.UtcNow.AddDays(-1), state.Revision)).ToList();
        File.WriteAllText(journal.Path, Filled(state with { PersonActs = [.. old, .. state.PersonActs] }, MaxBytes).ToText());
        Assert.Null(journal.Read().Problem);
        for (var i = 0; i < 16; i++)
            Ok(journal.SetWatchState(Key, WatchState.Paused, $"Paused again, {i}.", JournalPerson.AtControls(new string('c', 180), JournalActs.SetState, JournalActs.StateOf(Key, WatchState.Paused))));
        var brim = journal.Read();
        Assert.Null(brim.Problem);
        Assert.InRange(new FileInfo(journal.Path).Length, MaxBytes - 200_000, MaxBytes);
        Assert.Equal("Paused again, 15.", brim.State.Watch(Key)!.Why);
        Assert.InRange(brim.State.PersonActs.Count, 1, 149);
        Assert.Equal(180, brim.State.PersonActs[^1].Surface.Length);   // the newest is kept
        // And it is stopped, and forgotten.
        Ok(journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: false))));
        Ok(journal.EndWatch(Key, "Not needed any more.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        Ok(journal.ResetLease(JournalLeases.Sender, Acting(JournalActs.ResetLease, JournalLeases.Sender)));
        var end = journal.Read();
        Assert.Equal((null, null, true), (end.Problem, end.State.Watch(Key), end.State.WatchForgotten(Key)));
        Assert.InRange(new FileInfo(journal.Path).Length, 1, MaxBytes);
    }

    [Fact]
    public void What_one_holder_of_a_lease_can_keep_is_bounded_by_kind()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        // An action rests on a few decisions, by their ids.
        Assert.Null((push with { Decisions = [.. Enumerable.Range(0, ActionIntent.MaxDecisions).Select(i => "decision-" + i)] }).Problem);
        Assert.NotNull((push with { Decisions = [.. Enumerable.Range(0, ActionIntent.MaxDecisions + 1).Select(i => "decision-" + i)] }).Problem);
        Assert.Null((push with { Decisions = [new string('d', ActionIntent.MaxDecisionsLength)] }).Problem);
        Assert.NotNull((push with { Decisions = [new string('d', ActionIntent.MaxDecisionsLength - 10), new string('e', 11)] }).Problem);
        Refused(JournalCode.Invalid, journal.Prepare(push with { Decisions = [.. Enumerable.Range(0, 60).Select(i => i + new string('d', 3900))] }, Sender(journal)));

        // A watch has a few cursors, whatever they are called.
        var reader = Reader(journal);
        for (var i = 0; i < JournalState.MaxWatchCursors; i++) Ok(journal.Cursor("pages-" + i, 1, "first", reader));
        Refused(JournalCode.Full, journal.Cursor("pages-more", 1, "first", reader));
        Ok(journal.Cursor("pages-0", 2, "second", reader));   // one that is kept is still written

        // And under one lease's name, for no watch, a bounded number; another name has its own, and the person is not counted.
        var any = Any(journal);
        for (var i = 0; i < JournalState.MaxLeaseCursors; i++) Ok(journal.Cursor("list-" + i, 1, "value", any));
        Refused(JournalCode.Full, journal.Cursor("list-more", 1, "value", any));
        Ok(journal.Cursor("list-0", 2, "value", any));
        Ok(journal.Cursor("other-list", 1, "value", new JournalWrite(Under: Taken(journal.Acquire("another", "window-a", Ttl)))));
        Ok(journal.Cursor("the-persons", 1, "value", AsPerson(JournalActs.Cursor, "the-persons")));
        Ok(journal.DropCursors([.. Enumerable.Range(0, 10).Select(i => "list-" + i)], any));
        Ok(journal.Cursor("list-more", 1, "value", any));
        Assert.Equal("any", Open(temp).Read().State.Cursor("list-more")!.Lease);   // as read back from the file
    }

    [Fact]
    public void A_repair_is_reserved_under_no_lease_only_into_a_journal_that_holds_few()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.RepairLocally));
        var repair = FactFixtures.Intent();
        var state = journal.Read().State;
        // Many are kept already (by whoever), all over.
        var kept = Enumerable.Range(0, JournalState.MaxUnleasedRepairs).Select(i => repair with { IntentId = "intent-kept-" + i, ChildRunId = "child-kept-" + i, Reservations = ["reservation-kept-" + i], Attempt = 100 + i, Outcome = RepairOutcome.Repaired }).ToList();
        Assert.All(kept, r => Assert.Null(r.Problem));
        File.WriteAllText(journal.Path, (state with { Revision = state.Revision + 1, Repairs = [.. kept] }).ToText());
        Assert.Null(journal.Read().Problem);

        Refused(JournalCode.Full, journal.Reserve(repair));
        Refused(JournalCode.Full, journal.Reserve(repair, new JournalWrite(ReferenceActor.Host, "request-1")));
        Assert.Null(journal.Read().State.Repair(repair.IntentId));
        // Under a lease, whoever fills the journal is someone: it is reserved.
        Ok(journal.Reserve(repair, new JournalWrite(Under: Repairs(journal))));
        Assert.NotNull(journal.Read().State.Repair(repair.IntentId));
    }

    // ---------------------------------------------------------------- E: a clock that was ahead once

    [Fact]
    public void A_clock_that_was_ahead_once_keeps_the_person_from_nothing_that_lowers_leave_and_from_the_rest_until_the_time_is_set_back()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        string To(string state) => JournalActs.StateOf(Key, state);

        // The computer's clock is 400 days ahead for a while, and the person pauses the watch then.
        clock.Set(T0.AddDays(400));
        Ok(journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", Person(JournalActs.SetState, To(WatchState.Paused), clock)));
        var then = Person(JournalActs.SetState, To(WatchState.Watching), clock);   // made then, and never used
        clock.Set(T0.AddHours(1));
        Assert.Equal(T0.AddDays(400), journal.Read().State.PersonHigh);

        // Before: "person_act_spent" for everything the person did, for good. Now what gives leave is refused under a name of its own, which says how to go on.
        var ahead = Refused(JournalCode.TimeAhead, journal.SetWatchState(Key, WatchState.Watching, null, Person(JournalActs.SetState, To(WatchState.Watching), clock)));
        Assert.Contains("ahead of this computer's clock", ahead.Message);
        Assert.Contains("SetPersonTime", ahead.Message);
        Refused(JournalCode.TimeAhead, journal.WatchesKnown(Person(JournalActs.WatchesKnown, null, clock)));
        Refused(JournalCode.TimeAhead, Set(journal, Other, WatchState.Watching, PrPolicy.Observe));
        Refused(JournalCode.PersonActSpent, journal.SetWatchState(Key, WatchState.Watching, null, then));   // what was made then is of another time than now

        // And what only lowers leave is taken: allowing less, a pause, a stop, an ending, a lease's reset.
        Ok(journal.SetWatchPolicy(Key, PrPolicy.Observe, Person(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.Observe), clock)));
        Refused(JournalCode.TimeAhead, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, Person(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.PublishRepairs), clock)));
        Ok(journal.SetWatchState(Key, WatchState.Paused, "Paused again.", Person(JournalActs.SetState, To(WatchState.Paused), clock)));
        Ok(Set(journal, Other, WatchState.Paused, PrPolicy.Observe, "Not this one."));
        Ok(Set(journal, Other, WatchState.Stopped, PrPolicy.Observe, "Nor now."));
        Ok(journal.EndWatch(OtherKey, "Unlinked.", Person(JournalActs.EndWatch, JournalActs.Ending(OtherKey, forget: false), clock)));
        Ok(journal.EndWatch(OtherKey, "Gone.", Person(JournalActs.EndWatch, JournalActs.Ending(OtherKey, forget: true), clock), forget: true));
        Ok(journal.ResetLease("any", Person(JournalActs.ResetLease, "any", clock)));
        Assert.Equal(T0.AddDays(400), journal.Read().State.PersonHigh);   // none of which moved the time

        // The way on: the person sets the journal's time back, by something made now for the revision the journal is at.
        var at = journal.Read().State.Revision;
        Refused(JournalCode.PersonOnly, journal.SetPersonTime(null!));
        Refused(JournalCode.Invalid, journal.SetPersonTime(Person(JournalActs.PersonTime, JournalActs.TimeAt(at - 1), clock)));
        Refused(JournalCode.Invalid, journal.SetPersonTime(Person(JournalActs.PersonTime, null, clock)));
        Refused(JournalCode.Invalid, journal.SetPersonTime(Person(JournalActs.WatchesKnown, JournalActs.TimeAt(at), clock)));
        var value = Person(JournalActs.PersonTime, JournalActs.TimeAt(at), clock);
        var set = Ok(journal.SetPersonTime(value));
        var state = journal.Read().State;
        Assert.Equal((T0.AddHours(1), set.Revision, T0.AddDays(400)), (state.PersonHigh, state.PersonTimeSetAt, state.PersonTimeWas));
        Assert.Equal((set.Revision, T0.AddDays(400)), (Open(temp, clock).Read().State.PersonTimeSetAt, Open(temp, clock).Read().State.PersonTimeWas));   // as read back
        // It is of that revision: shown again, or made again for the revision from before, it is nothing.
        Refused(JournalCode.Invalid, journal.SetPersonTime(value));
        Refused(JournalCode.Invalid, journal.SetPersonTime(Person(JournalActs.PersonTime, JournalActs.TimeAt(at), clock)));

        // From here what the person does says which revision the window had read, and what was made before the time was set back is
        // told by that: not by its time, which says nothing any more.
        Refused(JournalCode.PersonActSpent, journal.SetWatchState(Key, WatchState.Watching, null, Person(JournalActs.SetState, To(WatchState.Watching), clock)));
        var early = Refused(JournalCode.PersonActSpent, journal.SetWatchState(Key, WatchState.Watching, null, Person(JournalActs.SetState, To(WatchState.Watching), clock, seen: at)));
        Assert.Contains("set back", early.Message);
        Ok(journal.SetWatchState(Key, WatchState.Paused, "A pause needs neither.", Person(JournalActs.SetState, To(WatchState.Paused), clock)));
        Ok(journal.SetWatchState(Key, WatchState.Watching, null, Person(JournalActs.SetState, To(WatchState.Watching), clock, seen: set.Revision)));
        Assert.Equal(WatchState.Watching, journal.Read().State.Watch(Key)!.State);
        Ok(journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", Person(JournalActs.SetState, To(WatchState.Paused), clock)));

        // The clock comes to the time it was once ahead at. What was made then, and never used, is fresh by the clock again, and is refused by its revision.
        clock.Set(T0.AddDays(400).AddSeconds(30));
        Assert.Contains("set back", Refused(JournalCode.PersonActSpent, journal.SetWatchState(Key, WatchState.Watching, null, then)).Message);
        Assert.Equal(WatchState.Paused, journal.Read().State.Watch(Key)!.State);
        // Once the clock has passed that time nothing from before can be fresh, and nothing more is asked of what the person does.
        clock.Set(T0.AddDays(400).AddMinutes(10));
        Ok(journal.SetWatchState(Key, WatchState.Watching, null, Person(JournalActs.SetState, To(WatchState.Watching), clock)));
        // Where the time is not ahead, setting it back changes nothing.
        var nothing = Ok(journal.SetPersonTime(Person(JournalActs.PersonTime, JournalActs.TimeAt(journal.Read().State.Revision), clock)));
        Assert.True(nothing.Replayed);
        Assert.Equal(set.Revision, journal.Read().State.PersonTimeSetAt);
    }

    [Fact]
    public void A_clock_that_was_ahead_once_does_not_keep_the_person_from_saying_which_project_a_checkout_is()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (data, repo) = (Path.Combine(temp.Path, "data"), Repository(temp, "Repo"));
        var projects = new JournalProjects(data, new JournalSeal(RandomNumberGenerator.GetBytes(32)), clock);
        var key = projects.For(repo, repo).Key!;
        JournalPerson Anew(long? seen = null) => Person(JournalActs.ProjectIs, JournalActs.ProjectAs(key, carryOver: false), clock, seen);

        clock.Set(T0.AddDays(365));
        Assert.True(projects.Say(repo, carryOver: false, Anew()).Ok);
        clock.Set(T0.AddHours(1));
        var ahead = projects.Say(repo, carryOver: false, Anew());
        Assert.Equal(JournalCode.TimeAhead, ahead.Code);   // before: "person_act_spent", for good
        Assert.Contains("SetTime", ahead.Why);
        Assert.Equal(key, projects.For(repo, repo).Key);   // which journal it has is still answered

        Assert.Equal(JournalCode.PersonOnly, projects.SetTime(null!).Code);
        Assert.Equal(JournalCode.Invalid, projects.SetTime(Person(JournalActs.PersonTime, JournalActs.TimeAt(ahead.Revision + 1), clock)).Code);
        var value = Person(JournalActs.PersonTime, JournalActs.TimeAt(ahead.Revision), clock);
        var set = projects.SetTime(value);
        Assert.True(set.Ok, set.Why);
        Assert.Equal(ahead.Revision + 1, set.Revision);
        Assert.Equal(JournalCode.Invalid, projects.SetTime(value).Code);   // it was of that revision
        // What the person says from here names the revision the window had read; what was made before does not.
        Assert.Equal(JournalCode.PersonActSpent, projects.Say(repo, carryOver: false, Anew()).Code);
        Assert.Equal(JournalCode.PersonActSpent, projects.Say(repo, carryOver: false, Anew(seen: ahead.Revision)).Code);
        var said = projects.Say(repo, carryOver: false, Anew(seen: set.Revision));
        Assert.Equal((true, key), (said.Ok, said.Key));
    }

    // ---------------------------------------------------------------- A: what makes two operations one

    [Fact]
    public void Each_kind_of_action_expects_what_it_needs_and_nothing_else()
    {
        var push = FactFixtures.PushIntent();
        var draft = FactFixtures.Whole(ActionIntent.Read(FactFixtures.Text(FactFixtures.Draft)));
        var (reply, resolve, retry) = (About(ActionOperation.Reply, "operation-1", "PRRT_1"), About(ActionOperation.ResolveThread, "operation-2", "PRRT_1"), About(ActionOperation.RetryWorkflow, "operation-3", "9001", "1"));
        RemoteExpectation[] more =
        [
            new(RemoteWhat.Ref, "refs/heads/not-there", null), new(RemoteWhat.Thread, "PRRT_other", "version-9"), new(RemoteWhat.WorkflowAttempt, "9002", "1"),
            new(RemoteWhat.PullRequest, ActionIntent.PullName("R_kgDOExample1", "refs/heads/main", "R_kgDOExample1", "refs/heads/else"), null), new(RemoteWhat.Comment, "IC_1", "1"),
        ];
        foreach (var intent in new[] { reply, resolve, retry, draft })
            foreach (var one in more)
            {
                var problem = (intent with { Expected = [.. intent.Expected, one] }).Problem;
                Assert.NotNull(problem);
                if (one.What == RemoteWhat.Ref) Assert.Contains("nothing else", problem);
            }
        // A push: the ref it goes to, and at most one other ref (the branch its pull request is into, as the kept example has it).
        Assert.Equal(2, push.Expected.Count);
        Assert.Null(push.Problem);
        Assert.Contains("nothing else", (push with { Expected = [.. push.Expected, more[0]] }).Problem);
        foreach (var one in more.Skip(1)) Assert.Contains("nothing else", (push with { Expected = [push.Expected[0], one] }).Problem);
    }

    [Theory]
    [InlineData("the same")]
    [InlineData("one more expectation")]
    [InlineData("the version in other letters")]
    [InlineData("a later version")]
    [InlineData("a space that does not break")]
    [InlineData("a line end and blanks")]
    [InlineData("other decisions")]
    public void The_same_words_under_the_same_thread_are_one_reply_however_they_are_dressed(string how)
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(journal.SetSubjects(Reader(journal).Under!, Key, WatchSubjectKind.Thread, ["PRRT_thread1"]));
        var send = Sender(journal);
        static string Digest(string words) => EngineeringJournal.ContentDigest(words);
        var first = About(ActionOperation.Reply, "operation-reply-1", "PRRT_thread1", "v1") with { BodyDigest = Digest("Done.") };
        Ok(journal.Prepare(first, send));
        var token = Ok(journal.Dispatching(first.OperationId, AtSend(send, first))).Token!;
        Ok(journal.Settle(first.OperationId, DispatchStatus.Confirmed, new RemoteReceipt(RemoteWhat.Comment, "PRRT_thread1", "IC_reply1", T0), token: token));

        var second = first with { OperationId = "operation-reply-2" };
        second = how switch
        {
            "one more expectation" => second with { Expected = [.. second.Expected, new RemoteExpectation(RemoteWhat.Ref, "refs/heads/not-there", null)] },
            "the version in other letters" => second with { Expected = [second.Expected[0] with { Value = "V1" }] },
            "a later version" => second with { Expected = [second.Expected[0] with { Value = "v2" }] },
            "a space that does not break" => second with { BodyDigest = Digest("Done.\u00a0") },
            "a line end and blanks" => second with { BodyDigest = Digest("Done. \t\r\n\r\n") },
            "other decisions" => second with { Decisions = ["decision-2"], Authorization = new ActionAuthorization(AuthorizationKind.Grant, "grant-7") },
            _ => second,
        };
        // Before: kept and given leave with one more expectation, the version in other letters, or a space of another kind after the words.
        var answer = journal.Prepare(second, send);
        Assert.False(answer.Ok);
        Assert.Equal(how == "one more expectation" ? JournalCode.Invalid : JournalCode.Conflict, answer.Code);
        Assert.Null(journal.Read().State.Action(second.OperationId));
        // Other words are another reply.
        Ok(journal.Prepare(first with { OperationId = "operation-reply-3", BodyDigest = Digest("Done, and tested.") }, send));
    }

    [Fact]
    public void Words_are_one_text_however_their_spaces_line_ends_and_letters_are_written()
    {
        static string Digest(string words) => EngineeringJournal.ContentDigest(words);
        Assert.Equal(Digest("Done."), Digest("Done.\u00a0"));                     // a non-breaking space
        Assert.Equal(Digest("Done."), Digest("Done.\u2003\u3000"));               // wide spaces
        Assert.Equal(Digest("One two."), Digest("One\u00a0two."));
        Assert.Equal(Digest("One two."), Digest("One\ttwo."));
        Assert.Equal(Digest("One.\nTwo."), Digest("One.\u2028Two.\u2029"));       // line and paragraph separators
        Assert.Equal(Digest("One.\nTwo."), Digest("One.\u0085Two.\r"));
        Assert.Equal(Digest("caf\u00e9"), Digest("cafe\u0301"));                   // one letter, composed or not
        Assert.Equal(Digest("a\nb"), Digest("a\r\nb  \n\n"));
        Assert.NotEqual(Digest("One  two."), Digest("One two."));                 // how many blanks stand inside a line is the text's
        Assert.NotEqual(Digest("  code"), Digest("code"));
        Assert.NotEqual(Digest("\nDone."), Digest("Done."));
        Assert.NotEqual(Digest("Done."), Digest("done."));
        Assert.Matches("^sha256:[0-9a-f]{64}$", Digest("\ud800"));               // letters that are no text are still digested, not thrown on
    }

    [Fact]
    public void What_was_sent_and_forgotten_is_sent_again_only_where_it_can_be_wanted_again_and_then_on_the_persons_word()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        var reader = Reader(journal).Under!;
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.Thread, ["PRRT_thread1"]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.Run, ["9001"]));
        var send = Sender(journal);
        void Sent(ActionIntent intent, RemoteReceipt receipt)
        {
            Ok(journal.Prepare(intent, send));
            var token = Ok(journal.Dispatching(intent.OperationId, AtSend(send, intent))).Token!;
            Ok(journal.Settle(intent.OperationId, DispatchStatus.Confirmed, receipt, token: token));
        }
        var reply = About(ActionOperation.Reply, "operation-reply-1", "PRRT_thread1");
        var resolve = About(ActionOperation.ResolveThread, "operation-resolve-1", "PRRT_thread1");
        var retry = About(ActionOperation.RetryWorkflow, "operation-retry-1", "9001", "1");
        var push = FactFixtures.PushIntent();
        Sent(reply, new RemoteReceipt(RemoteWhat.Comment, "PRRT_thread1", "IC_reply1", T0));
        Sent(resolve, new RemoteReceipt(RemoteWhat.Thread, "PRRT_thread1", "version-2", T0));
        Sent(retry, new RemoteReceipt(RemoteWhat.WorkflowAttempt, "9001", "2", T0));
        Sent(push, new RemoteReceipt(RemoteWhat.Ref, push.Destination.Ref!, push.Commit!, T0));

        // While the first is kept, the same again is that one, whatever it is called and whatever it was written against.
        var again = new[] { reply with { OperationId = "operation-reply-2" }, resolve with { OperationId = "operation-resolve-2", Expected = [resolve.Expected[0] with { Value = "version-3" }] },
            retry with { OperationId = "operation-retry-2", Expected = [retry.Expected[0] with { Value = "01" }] }, push with { OperationId = "operation-push-2", Expected = [push.Expected[0]] } };
        Assert.All(again, a => Assert.Null(a.Problem));
        Assert.All(again, a => Refused(JournalCode.Conflict, journal.Prepare(a, send)));
        foreach (var done in new[] { reply, resolve, retry, push }) Ok(journal.Forget(ActionIntent.Record, done.OperationId));

        // Forgotten: a push and a go of a run are still not sent again.
        Refused(JournalCode.Forgotten, journal.Prepare(again[2], send));
        Refused(JournalCode.Forgotten, journal.Prepare(again[3], send));
        Ok(journal.Prepare(retry with { OperationId = "operation-retry-3", Expected = [retry.Expected[0] with { Value = "2" }] }, send));   // the next go is another
        // The same words in the thread, and the thread resolved again, can be wanted again. They are kept, and sent on the person's own word only.
        foreach (var wanted in again.Take(2))
        {
            Ok(journal.Prepare(wanted, send));
            Assert.Contains("person", Refused(JournalCode.PersonOnly, journal.Dispatching(wanted.OperationId, send)).Message);
            Refused(JournalCode.Invalid, journal.Dispatching(wanted.OperationId, send with { Actor = ReferenceActor.Person, By = Acting(JournalActs.Dispatching, wanted.OperationId) }));
            Assert.Equal(DispatchStatus.Prepared, journal.Read().State.StatusOf(wanted.OperationId));
            Assert.NotNull(Ok(journal.Dispatching(wanted.OperationId, Confirming(send, wanted))).Token);
        }
    }

    // ---------------------------------------------------------------- C: with a key, what is not sealed changes nothing

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_note_of_a_replace_that_could_not_finish_makes_the_copy_current_only_where_there_is_no_key(bool keyed)
    {
        using var temp = new TempFolder();
        var key = RandomNumberGenerator.GetBytes(32);
        EngineeringJournal Window() => keyed ? Sealed(temp, key) : new EngineeringJournal(temp.Path, Project);
        var journal = Window();
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        // Whoever can write in the folder removes the file and what was noted of how far it got, and says, in a note anyone can write,
        // that the copy (from before the pause) is the file.
        File.Delete(journal.Path);
        File.Delete(Note(temp));
        File.WriteAllText(journal.Path + JournalFiles.MovedName, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(journal.Path + ".bak"))) + "\n");

        var view = Window().Read();
        Assert.Null(view.Problem);
        if (!keyed)
        {
            // Without a key nothing here is proof of anything, and the note is what a replace that could not finish leaves: gone by, as before.
            Assert.Equal((null, WatchState.Watching), (view.State.Recovered, view.State.Watch(Key)!.State));
            return;
        }
        // Before: current, with the watch going again and no copy from before needed. Now a recovery, like any reading from the copy.
        Assert.NotNull(view.State.Recovered);
        Assert.Equal((WatchState.Held, WatchHeld.Recovered, true), (view.State.Watch(Key)!.State, view.State.Watch(Key)!.Held, view.State.Unreconciled));
        Refused(JournalCode.PersonOnly, Window().Renew(Taken(Window().Acquire(JournalLeases.Watcher, "window-a", Ttl)), Key));
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("unsealed")]
    [InlineData("another key's")]
    public void With_a_key_a_journal_that_was_written_and_has_no_sealed_note_of_how_far_it_got_is_a_loss(string note)
    {
        using var temp = new TempFolder();
        using var elsewhere = new TempFolder();
        var key = RandomNumberGenerator.GetBytes(32);
        var journal = Sealed(temp, key);
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        var before = File.ReadAllBytes(journal.Path);
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        Assert.Null(Sealed(temp, key).Read().State.Recovered);   // as it is in ordinary use: nothing is found lost

        // The sealed file from before the pause is put back, the copy removed, and the note with it (or made to say nothing).
        File.WriteAllBytes(journal.Path, before);
        File.Delete(journal.Path + ".bak");
        switch (note)
        {
            case "removed": File.Delete(Note(temp)); break;
            case "unsealed":
                var said = JsonNode.Parse(File.ReadAllText(Note(temp)))!.AsObject();
                said.Remove("seal");
                File.WriteAllText(Note(temp), said.ToJsonString());
                break;
            default:
                var theirs = Sealed(elsewhere, RandomNumberGenerator.GetBytes(32));
                Ok(theirs.WatchesKnown(Acting(JournalActs.WatchesKnown)));
                File.Copy(Note(elsewhere), Note(temp), overwrite: true);
                break;
        }

        // Before: current, the watch watching again. Now: a loss, the watch held, and nothing going by itself.
        var view = Sealed(temp, key).Read();
        Assert.Null(view.Problem);
        Assert.NotNull(view.State.Recovered);
        Assert.Equal((WatchState.Held, true, true), (view.State.Watch(Key)!.State, view.State.Unreconciled, view.State.WatchesLostAt != null));
        var window = Sealed(temp, key);
        var lease = Taken(window.Acquire(JournalLeases.Watcher, "window-a", Ttl));
        Refused(JournalCode.PersonOnly, window.Renew(lease, Key));
        // The loss is kept with the next change, with a note of it: read again it is that same recovery, not a new one each time.
        var kept = Sealed(temp, key).Read().State;
        Ok(window.Renew(lease));
        Assert.Equal(kept.Revision + 1, Sealed(temp, key).Read().State.Revision);
        // A journal nothing was ever written in has no note and is no loss.
        Assert.Null(Sealed(elsewhere, key).Read().State.Recovered);
    }

    // ---------------------------------------------------------------- D: the count that goes through a pause

    [Fact]
    public void Through_a_pause_a_stop_or_a_hold_only_the_watchs_own_count_is_written_and_only_as_a_count()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var (reader, counter) = (Reader(journal), EngineeringJournal.CounterName(Key));
        // The name and the form, for whoever writes one.
        Assert.Equal("github.watch." + Key.Replace(':', '.'), counter);
        Assert.Equal((40L, 3L, 0L), (EngineeringJournal.CountOf("v2 40 0 - credential-1"), EngineeringJournal.CountOf("v1 3 1893456000 github.com"), EngineeringJournal.CountOf("v2 0 0 - -")));
        foreach (var not in new[] { "40", "v2 40", "v3 40 0 - -", "v2 forty 0 - -", "v2 -1 0 - -", "v2 40 soon - -", "v2  40 0 - -", "v2 40 0 - - more", "v1 40 0 - -", "page-B-read-after-the-pause", "v2 1234567890123456789 0 - -" })
            Assert.Null(EngineeringJournal.CountOf(not));

        Ok(journal.Cursor(counter, 1, "v2 40 0 - -", reader));
        Ok(journal.Cursor("pages", 1, "v2 page-A", reader));
        // A count is a count whoever writes it and whenever: of that form, and never less than it was (nor begun again from nothing).
        Refused(JournalCode.Invalid, journal.Cursor(counter, 2, "anything at all", reader));
        Refused(JournalCode.Late, journal.Cursor(counter, 2, "v2 39 0 - -", reader));
        Refused(JournalCode.Late, journal.Cursor(counter, 2, "v2 0 0 - -", reader, count: true));
        Refused(JournalCode.PersonOnly, journal.DropCursor(counter, reader));
        Assert.Equal("v2 40 0 - -", journal.Read().State.Cursor(counter)!.Value);

        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        // Before: "a count" was the caller's word, and any cursor of any name went through on it.
        Refused(JournalCode.PausedByPerson, journal.Cursor("pages", 2, "v2 page-B-read-after-the-pause", reader, count: true));
        Refused(JournalCode.PausedByPerson, journal.Cursor("anything-new", 1, "v2 41 0 - -", reader, count: true));
        Refused(JournalCode.PausedByPerson, journal.Cursor(counter, 2, "v2 62 0 - -", reader));
        Refused(JournalCode.Invalid, journal.Cursor(counter, 2, "page-B-read-after-the-pause", reader, count: true));
        Refused(JournalCode.Late, journal.Cursor(counter, 2, "v2 12 0 - -", reader, count: true));
        Ok(journal.Cursor(counter, 2, "v2 62 0 - credential-1", reader, count: true));
        var state = journal.Read().State;
        Assert.Equal(("v2 62 0 - credential-1", "v2 page-A", 2), (state.Cursor(counter)!.Value, state.Cursor("pages")!.Value, state.Cursors.Count(c => c.Link == Key)));

        // The person ends the watch (an unlink): its cursors go, and nothing writes one for it again, count or not, until the person sets it going.
        Ok(journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: false))));
        Assert.DoesNotContain(journal.Read().State.Cursors, c => c.Link == Key);
        Refused(JournalCode.StoppedByPerson, journal.Cursor(counter, 3, "v2 63 0 - -", reader, count: true));
        Refused(JournalCode.StoppedByPerson, journal.Cursor("pages", 3, "v2 page-C", reader, count: true));
        Assert.DoesNotContain(journal.Read().State.Cursors, c => c.Link == Key);
        Ok(journal.SetWatchState(Key, WatchState.Watching, null, Acting(JournalActs.SetState, JournalActs.StateOf(Key, WatchState.Watching))));
        Ok(journal.Cursor(counter, 1, "v2 1 0 - -", reader));
        // Forgotten: nothing.
        Ok(journal.EndWatch(Key, "Gone.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        Refused(JournalCode.ForgottenByPerson, journal.Cursor(counter, 2, "v2 2 0 - -", reader, count: true));
        Assert.DoesNotContain(journal.Read().State.Cursors, c => c.Link == Key);
    }

    [Fact]
    public void A_first_reading_that_the_persons_pause_ended_has_its_count_kept_and_one_that_a_stop_ended_has_not()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var (reader, counter) = (Reader(journal), EngineeringJournal.CounterName(Key));
        // The person pauses the watch during its first reading: no count is kept yet, and what the reading asked is counted.
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        Refused(JournalCode.PausedByPerson, journal.Cursor(counter, 1, "v2 3 0 - -", reader));
        Refused(JournalCode.Invalid, journal.Cursor(counter, 1, "three", reader, count: true));
        Refused(JournalCode.PausedByPerson, journal.Cursor("pages", 1, "v2 3 0 - -", reader, count: true));
        Ok(journal.Cursor(counter, 1, "v2 3 0 - -", reader, count: true));
        Assert.Equal("v2 3 0 - -", Assert.Single(journal.Read().State.Cursors, c => c.Link == Key).Value);
        // Stopped by the person with no count kept (which is also what an ended watch is): none is begun.
        Ok(Set(journal, Other, WatchState.Watching, PrPolicy.Observe));
        Ok(Set(journal, Other, WatchState.Stopped, PrPolicy.Observe, "Not this one."));
        Refused(JournalCode.StoppedByPerson, journal.Cursor(EngineeringJournal.CounterName(OtherKey), 1, "v2 3 0 - -", reader with { Watch = OtherKey }, count: true));
        Assert.DoesNotContain(journal.Read().State.Cursors, c => c.Link == OtherKey);
    }

    [Fact]
    public void A_watch_that_is_held_from_its_first_keep_has_no_count_begun_for_it()
    {
        using var temp = new TempFolder();
        var journal = Unbegun(temp);
        Refused(JournalCode.PersonOnly, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        var reader = new JournalWrite(Under: Taken(journal.Acquire(JournalLeases.Watcher, "window-a", Ttl)), Watch: Key);
        Refused(JournalCode.PersonOnly, journal.Cursor(EngineeringJournal.CounterName(Key), 1, "v2 5 0 - -", reader, count: true));
        Refused(JournalCode.PersonOnly, journal.Cursor("pages", 1, "v2 page-A", reader, count: true));
        Assert.Empty(journal.Read().State.Cursors);
    }

    // ---------------------------------------------------------------- F: which draft the person confirmed

    [Fact]
    public void The_persons_leave_for_a_draft_is_for_the_draft_they_saw_and_not_for_another_kept_under_its_id()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var send = Sender(journal);
        var real = FactFixtures.Whole(ActionIntent.Read(FactFixtures.Text(FactFixtures.Draft)));
        // Kept first under the same id by whoever holds the sender's lease: the same branch into another base, with other words.
        var into = real.Destination with { BaseRef = "refs/heads/production" };
        var other = real with
        {
            Destination = into, BodyDigest = "sha256:" + new string('b', 64),
            Expected = [real.Expected.Single(e => e.What == RemoteWhat.Ref), new RemoteExpectation(RemoteWhat.PullRequest, ActionIntent.PullName(into.BaseRepositoryId!, into.BaseRef!, into.RepositoryId, into.Ref!), null)],
        };
        Assert.Null(other.Problem);
        Assert.NotEqual(real.Payload, other.Payload);
        Ok(journal.Prepare(other, send));
        Refused(JournalCode.Conflict, journal.Prepare(real, send));

        // The person confirmed the real one. Before: leave, and the draft into "production" was what was sent.
        Refused(JournalCode.Invalid, journal.Dispatching(real.OperationId, Confirming(send, real)));
        Refused(JournalCode.Invalid, journal.Dispatching(real.OperationId, send with { Actor = ReferenceActor.Person, By = Acting(JournalActs.Dispatching, real.OperationId) }));
        Assert.Equal(DispatchStatus.Prepared, journal.Read().State.StatusOf(real.OperationId));
        Assert.Empty(journal.Read().State.Sent);
        // What the person is shown and confirms is what is kept: that one gets leave.
        Assert.NotNull(Ok(journal.Dispatching(real.OperationId, Confirming(send, other))).Token);
    }

    // ---------------------------------------------------------------- G, J, N: what the host showed under which pull request

    [Fact]
    public void What_the_host_showed_under_two_watched_pull_requests_is_sent_where_both_allow_it()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(Set(journal, Other, WatchState.Watching, PrPolicy.PublishRepairs));
        var (reader, send) = (Reader(journal).Under!, Sender(journal));
        // One run of one commit, which is the head of both; one thread shown under both.
        foreach (var key in new[] { Key, OtherKey })
        {
            Ok(journal.SetSubjects(reader, key, WatchSubjectKind.Run, ["9001"]));
            Ok(journal.SetSubjects(reader, key, WatchSubjectKind.Thread, ["PRRT_shared"]));
        }
        var retry = About(ActionOperation.RetryWorkflow, "operation-retry-1", "9001", "1");
        var reply = About(ActionOperation.Reply, "operation-reply-1", "PRRT_shared");
        Ok(journal.Prepare(retry, send));
        Ok(journal.Prepare(reply, send));

        // Each of them is asked, and the refusal names the one that stands in the way. (Before: refused for ever, whatever the two allowed.)
        Ok(Set(journal, Other, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        foreach (var how in new[] { send, send with { Watch = Key } })
        {
            var no = Refused(JournalCode.PausedByPerson, journal.Dispatching(retry.OperationId, how));
            Assert.Contains("#13", no.Message);
            Assert.DoesNotContain("#12", no.Message);
        }
        Refused(JournalCode.PausedByPerson, journal.Dispatching(retry.OperationId, send with { Watch = OtherKey }));
        Ok(Set(journal, Other, WatchState.Watching, PrPolicy.Observe));
        Ok(Set(journal, Link, WatchState.Stopped, PrPolicy.PublishRepairs, "Not this one."));
        var both = Refused(JournalCode.StoppedByPerson, journal.Dispatching(reply.OperationId, send));
        Assert.Contains("#12", both.Message);
        Assert.Contains("#13", both.Message);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Assert.Contains("#13", Refused(JournalCode.PolicyForbids, journal.Dispatching(retry.OperationId, send)).Message);
        Ok(Set(journal, Other, WatchState.Watching, PrPolicy.PublishRepairs));
        Assert.NotNull(Ok(journal.Dispatching(retry.OperationId, AtSend(send, retry))).Token);
        Assert.NotNull(Ok(journal.Dispatching(reply.OperationId, AtSend(send with { Watch = OtherKey }, reply))).Token);
        // It is still nobody's who names a watch it was not shown under.
        var third = Link with { BaseRef = "refs/heads/next", Number = 14, NodeId = "PR_kwDOExample14" };
        Ok(Set(journal, third, WatchState.Watching, PrPolicy.PublishRepairs));
        var resolve = About(ActionOperation.ResolveThread, "operation-resolve-1", "PRRT_shared");
        Ok(journal.Prepare(resolve, send));
        Refused(JournalCode.Invalid, journal.Dispatching(resolve.OperationId, send with { Watch = third.Fingerprint }));
    }

    [Fact]
    public void Comments_on_a_review_and_comments_in_the_conversation_are_two_kinds_and_the_pull_request_itself_is_one_more()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        var (reader, send) = (Reader(journal).Under!, Sender(journal));
        Assert.Equal(["thread", "reviewComment", "conversationComment", "run", "pullRequest"], WatchSubjectKind.All);

        // "comment" was two id spaces under one name: said so, and not taken.
        var no = Refused(JournalCode.Invalid, journal.SetSubjects(reader, Key, WatchSubjectKind.Comment, ["100"]));
        Assert.Contains(WatchSubjectKind.ReviewComment, no.Message);
        Assert.Contains(WatchSubjectKind.ConversationComment, no.Message);
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.ReviewComment, ["100", "101"]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.ConversationComment, ["100"]));
        var state = journal.Read().State;
        Assert.Equal((true, false, true, false), (state.SubjectsOf(Key, WatchSubjectKind.ReviewComment)!.Has("101"), state.SubjectsOf(Key, WatchSubjectKind.ConversationComment)!.Has("101"),
            state.SubjectsOf(Key, WatchSubjectKind.ConversationComment)!.Has("100"), state.SubjectsOf(Key, WatchSubjectKind.Thread) != null));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.ConversationComment, []));
        Assert.True(journal.Read().State.SubjectsOf(Key, WatchSubjectKind.ReviewComment)!.Has("100"));   // one kind said anew leaves the other

        // A set kept as "comment" by an earlier build is read, and gives leave for nothing.
        state = journal.Read().State;
        File.WriteAllText(journal.Path, (state with { Revision = state.Revision + 1, Subjects = [new WatchSubjects(Key, WatchSubjectKind.Comment, [WatchSubjects.Mark(WatchSubjectKind.Comment, "IC_old")])] }).ToText());
        Assert.Null(journal.Read().Problem);
        var old = About(ActionOperation.Reply, "operation-reply-old", "IC_old");
        Ok(journal.Prepare(old, send));
        Refused(JournalCode.Unfenced, journal.Dispatching(old.OperationId, send));

        // The pull request's own conversation: only where a whole reading handed the pull request's own id. The id the link was first
        // written with is the word of whoever wrote it. (Before: leave, on that word.)
        var own = About(ActionOperation.Reply, "operation-reply-own", Link.NodeId!) with
        {
            Expected = [new(RemoteWhat.PullRequest, Link.NodeId!, "version-1")]
        };
        Ok(journal.Prepare(own, send));
        Refused(JournalCode.Unfenced, journal.Dispatching(own.OperationId, send));
        Refused(JournalCode.Unfenced, journal.Dispatching(own.OperationId, send with { Watch = Key }));
        Refused(JournalCode.Invalid, journal.SetSubjects(reader, Key, WatchSubjectKind.PullRequest, [Link.NodeId!, "PR_kwDOExample13"]));   // it is one
        Refused(JournalCode.Unfenced, journal.SetSubjects(Sender(journal).Under!, Key, WatchSubjectKind.PullRequest, [Link.NodeId!]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.PullRequest, [Link.NodeId!]));
        Assert.NotNull(Ok(journal.Dispatching(own.OperationId, AtSend(send, own))).Token);
    }

    [Fact]
    public void A_watch_the_person_ended_starts_again_with_nothing_shown_under_it()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        var (reader, send) = (Reader(journal).Under!, Sender(journal));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.Thread, ["PRRT_1"]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.Run, ["9001"]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.PullRequest, [Link.NodeId!]));
        Ok(Set(journal, Other, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(journal.SetSubjects(reader, OtherKey, WatchSubjectKind.Run, ["9002"]));

        Ok(journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: false))));
        var state = journal.Read().State;
        Assert.DoesNotContain(state.Subjects, x => x.Link == Key);   // before: three kinds kept
        Assert.Single(state.Subjects);                               // another watch's are its own
        // Linked again by the person: what an earlier link was shown gives no leave for this one.
        Ok(journal.SetWatchState(Key, WatchState.Watching, null, Acting(JournalActs.SetState, JournalActs.StateOf(Key, WatchState.Watching))));
        var retry = About(ActionOperation.RetryWorkflow, "operation-retry-1", "9001", "1");
        Ok(journal.Prepare(retry, send));
        Refused(JournalCode.Unfenced, journal.Dispatching(retry.OperationId, send));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.Run, ["9001"]));
        Assert.NotNull(Ok(journal.Dispatching(retry.OperationId, AtSend(send, retry))).Token);
    }

    // ---------------------------------------------------------------- K: which watches a push asks

    [Fact]
    public void A_push_asks_every_kept_watch_on_its_branch_but_one_stopped_because_its_pull_request_is_over()
    {
        var push = FactFixtures.PushIntent();
        var closed = new JournalWrite(ReferenceActor.Host);
        (TempFolder Temp, EngineeringJournal Journal, JournalWrite Send) Fresh()
        {
            var temp = new TempFolder();
            var journal = Open(temp);
            Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
            Ok(journal.Prepare(push, Sender(journal)));
            return (temp, journal, Sender(journal));
        }

        // Another pull request from the branch, closed: LlamaTree stopped watching it. It is not asked. (Before: it stood in the way for good.)
        var (temp, journal, send) = Fresh();
        using (temp)
        {
            Ok(Set(journal, Other, WatchState.Watching, PrPolicy.Observe));
            Assert.Contains("#13", Refused(JournalCode.PolicyForbids, journal.Dispatching(push.OperationId, send)).Message);
            Ok(journal.Watch(Other, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed.", closed));
            Assert.NotNull(Ok(journal.Dispatching(push.OperationId, AtSend(send, push))).Token);
        }

        // One the person stopped is asked, and one the person paused; one the person forgot is not: they removed it.
        (temp, journal, send) = Fresh();
        using (temp)
        {
            Ok(Set(journal, Other, WatchState.Stopped, PrPolicy.PublishRepairs, "Not this one."));
            var no = Refused(JournalCode.StoppedByPerson, journal.Dispatching(push.OperationId, send));
            Assert.Contains("#13", no.Message);
            Assert.Contains("forgets it", no.Message);
            Ok(journal.EndWatch(OtherKey, "Gone.", Acting(JournalActs.EndWatch, JournalActs.Ending(OtherKey, forget: true)), forget: true));
            Assert.NotNull(Ok(journal.Dispatching(push.OperationId, AtSend(send, push))).Token);
        }

        // One that a machine first kept, to observe: it still refuses, and the words say what the person does about it.
        (temp, journal, send) = Fresh();
        using (temp)
        {
            Ok(journal.Watch(Other, WatchState.Watching, PrPolicy.Observe));
            var no = Refused(JournalCode.PolicyForbids, journal.Dispatching(push.OperationId, send));
            Assert.Contains("#13", no.Message);
            Assert.Contains("\"observe\"", no.Message);
            Assert.Contains("allows it to publish repairs, or forgets it", no.Message);
            Assert.DoesNotContain("#12 ", no.Message);
        }

        // The pull request the push was kept for is closed: it is not watching, and the words say how the push is kept for another.
        (temp, journal, send) = Fresh();
        using (temp)
        {
            Ok(journal.Watch(Link, WatchState.Stopped, PrPolicy.PublishRepairs, "The pull request was merged.", closed));
            var no = Refused(JournalCode.NotWatching, journal.Dispatching(push.OperationId, send));
            Assert.Contains("withdraw", no.Message);
            Ok(Set(journal, Other, WatchState.Watching, PrPolicy.PublishRepairs));
            Refused(JournalCode.NotWatching, journal.Dispatching(push.OperationId, send with { Watch = Key }));
            // Under a new id it is the same push while the first is kept: said with what to do.
            var again = Refused(JournalCode.Conflict, journal.Prepare(push with { OperationId = "operation-push-again" }, send));
            Assert.Contains("withdraw it (Settle as superseded)", again.Message);
            Ok(journal.Settle(push.OperationId, DispatchStatus.Superseded));
            Ok(journal.Prepare(push with { OperationId = "operation-push-again" }, send));
            Assert.NotNull(Ok(journal.Dispatching("operation-push-again", AtSend(send, push with { OperationId = "operation-push-again" }))).Token);
        }
    }

    // ---------------------------------------------------------------- L: which journal a checkout has, when what was remembered is gone

    [Fact]
    public void With_a_key_a_checkout_is_not_seen_for_the_first_time_while_a_journal_lies_there_that_is_nobodys()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (data, repo) = (Path.Combine(temp.Path, "data"), Repository(temp, "Repo"));
        var seal = new JournalSeal(RandomNumberGenerator.GetBytes(32));
        var projects = new JournalProjects(data, seal, clock);
        var first = projects.For(repo, repo).Key!;
        var journal = new EngineeringJournal(data, first, seal: seal);
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        // Its files come to say another repository, and the person says it is still the one it was: it goes on with its journal.
        Switch(temp, repo);
        var switched = EngineeringJournal.ProjectKey(repo, repo);
        Assert.Equal(first, projects.Say(repo, carryOver: true, Person(JournalActs.ProjectIs, JournalActs.ProjectAs(switched, carryOver: true), clock)).Key);

        // What was remembered is removed. Before: "first seen", with the key its files give now: a new, empty journal, and the pause gone.
        File.Delete(projects.Path);
        File.Delete(projects.Path + ".bak");
        var lost = projects.For(repo, repo);
        Assert.Equal((false, null, JournalCode.ProjectsLost, switched), (lost.Ok, lost.Key, lost.Code, lost.Now));
        Assert.Equal([first], lost.Old);
        Assert.Contains(first, lost.Why);
        Assert.Equal(JournalCode.ProjectsLost, projects.For(repo, repo).Code);   // and asking again changes nothing
        // Another checkout, never seen: it may be the one that journal was kept for. It is asked about too.
        var second = Repository(temp, "Second");
        Assert.Equal(JournalCode.ProjectsLost, projects.For(second, second).Code);

        // The person says this checkout goes on with that journal, by an act made for that answer.
        Assert.Equal(JournalCode.Invalid, projects.Say(repo, carryOver: true, Person(JournalActs.ProjectIs, JournalActs.ProjectAs(switched, carryOver: true), clock), from: first).Code);
        Assert.Equal(JournalCode.Invalid, projects.Say(repo, carryOver: false, Person(JournalActs.ProjectIs, JournalActs.ProjectFrom(switched, first), clock), from: first).Code);
        Assert.Equal(JournalCode.Invalid, projects.Say(repo, carryOver: true, Person(JournalActs.ProjectIs, JournalActs.ProjectFrom(switched, @"..\elsewhere"), clock), from: @"..\elsewhere").Code);
        Assert.Equal(JournalCode.WrongState, projects.Say(repo, carryOver: true, Person(JournalActs.ProjectIs, JournalActs.ProjectFrom(switched, "project-that-is-not-there"), clock), from: "project-that-is-not-there").Code);
        Assert.Equal(JournalCode.WrongState, projects.Say(repo, carryOver: true, Person(JournalActs.ProjectIs, JournalActs.ProjectAs(switched, carryOver: true), clock)).Code);
        var said = projects.Say(repo, carryOver: true, Person(JournalActs.ProjectIs, JournalActs.ProjectFrom(switched, first), clock), from: first);
        Assert.Equal((true, first), (said.Ok, said.Key));
        Assert.Equal(first, projects.For(repo, repo).Key);
        Assert.Equal(WatchState.Paused, new EngineeringJournal(data, projects.For(repo, repo).Key!, seal: seal).Read().State.Watch(Key)!.State);
        // No journal is nobody's now: a checkout never seen is first seen, as ever.
        Assert.True(projects.For(second, second).Ok);
    }

    [Fact]
    public void An_old_journal_the_person_says_is_nobodys_is_not_asked_about_again()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (data, repo) = (Path.Combine(temp.Path, "data"), Repository(temp, "Repo"));
        var seal = new JournalSeal(RandomNumberGenerator.GetBytes(32));
        var projects = new JournalProjects(data, seal, clock);
        // A journal from a checkout that is not there any more, and nothing remembered.
        var old = new EngineeringJournal(data, "project-of-a-checkout-long-gone", seal: seal);
        Ok(old.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Directory.CreateDirectory(Path.Combine(data, EngineeringJournal.FolderName, "an-empty-folder"));   // a folder with no journal in it is none

        var lost = projects.For(repo, repo);
        Assert.Equal(JournalCode.ProjectsLost, lost.Code);
        Assert.Equal(["project-of-a-checkout-long-gone"], lost.Old);
        Assert.Equal(JournalCode.PersonOnly, projects.Retire(lost.Old![0], null!).Code);
        Assert.Equal(JournalCode.Invalid, projects.Retire(lost.Old[0], Person(JournalActs.RetireJournal, "another-journal", clock)).Code);
        Assert.Equal(JournalCode.Invalid, projects.Retire(lost.Old[0], Person(JournalActs.ProjectIs, lost.Old[0], clock)).Code);
        Assert.Equal(JournalCode.WrongState, projects.Retire("an-empty-folder", Person(JournalActs.RetireJournal, "an-empty-folder", clock)).Code);
        Assert.True(projects.Retire(lost.Old[0], Person(JournalActs.RetireJournal, lost.Old[0], clock)).Ok);
        Assert.True(File.Exists(old.Path));   // its files stay
        var seen = projects.For(repo, repo);
        Assert.Equal((true, EngineeringJournal.ProjectKey(repo, repo)), (seen.Ok, seen.Key));
        Assert.True(new JournalProjects(data, seal, clock).For(repo, repo).Ok);   // as read back
    }

    [Fact]
    public void What_was_remembered_being_set_aside_for_one_checkouts_answer_does_not_see_the_others_for_the_first_time()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (data, one, two) = (Path.Combine(temp.Path, "data"), Repository(temp, "One"), Repository(temp, "Two"));
        var seal = new JournalSeal(RandomNumberGenerator.GetBytes(32));
        var projects = new JournalProjects(data, seal, clock);
        var (first, second) = (projects.For(one, one).Key!, projects.For(two, two).Key!);
        foreach (var key in new[] { first, second }) Ok(new EngineeringJournal(data, key, seal: seal).WatchesKnown(Acting(JournalActs.WatchesKnown)));

        // Someone who can write in the data folder writes the file without its seal.
        var said = JsonNode.Parse(File.ReadAllText(projects.Path))!.AsObject();
        said.Remove("seal");
        File.WriteAllText(projects.Path, said.ToJsonString());
        File.Delete(projects.Path + ".bak");
        Assert.Equal(JournalCode.Damaged, projects.For(one, one).Code);
        Assert.Equal(JournalCode.Damaged, projects.For(two, two).Code);
        // The person answers for the first.
        Assert.True(projects.Say(one, carryOver: false, Person(JournalActs.ProjectIs, JournalActs.ProjectAs(first, carryOver: false), clock)).Ok);
        Assert.Equal(first, projects.For(one, one).Key);
        // Before: the second was now seen "for the first time" with whatever its files say. It is asked about, by name.
        var other = projects.For(two, two);
        Assert.Equal((JournalCode.ProjectsLost, null, second, second), (other.Code, other.Key, other.Was, other.Now));
        Assert.Equal([second], other.Old);
        Assert.Equal(second, projects.Say(two, carryOver: true, Person(JournalActs.ProjectIs, JournalActs.ProjectFrom(second, second), clock), from: second).Key);
        Assert.Equal(second, projects.For(two, two).Key);
    }

    [Theory]
    [InlineData("journal", @"..\..\elsewhere")]
    [InlineData("journal", @"C:\elsewhere\journal")]
    [InlineData("journal", "..")]
    [InlineData("identity", "a/b")]
    public void Without_a_key_a_remembered_entry_that_names_a_path_is_refused_and_nothing_is_thrown(string what, string value)
    {
        using var temp = new TempFolder();
        var (data, repo) = (Path.Combine(temp.Path, "data"), Repository(temp, "Repo"));
        var projects = new JournalProjects(data);
        Assert.True(projects.For(repo, repo).Ok);
        // Written by hand.
        var said = JsonNode.Parse(File.ReadAllText(projects.Path))!.AsObject();
        said["projects"]![0]![what] = value;
        File.WriteAllText(projects.Path, said.ToJsonString());
        File.Delete(projects.Path + ".bak");

        // Before: the name was given as the journal's key, and the journal's own constructor threw on it.
        var answer = projects.For(repo, repo);
        Assert.Equal((false, null, JournalCode.Damaged), (answer.Ok, answer.Key, answer.Code));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "elsewhere")));
    }

    // ---------------------------------------------------------------- M: a journal that begins from nothing, as it is read

    [Fact]
    public void A_journal_with_nothing_on_disk_reads_as_one_that_is_not_begun()
    {
        using var temp = new TempFolder();
        var journal = Unbegun(temp);
        var view = journal.Read();
        Assert.Equal((null, true, 0L), (view.Problem, view.State.Unbegun, view.State.Revision));   // before: false, until something was written
        Assert.False(Directory.Exists(journal.Folder));                                          // and reading made nothing
        var lease = Taken(journal.Acquire(JournalLeases.Sender, "window-a", Ttl));
        Assert.True(journal.Read().State.Unbegun);
        Refused(JournalCode.PersonOnly, journal.HostSaid(FactFixtures.PushIntent(), null, new JournalWrite(Under: lease)));
        Assert.Empty(journal.Read().State.Asked);
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Assert.False(journal.Read().State.Unbegun);
        Assert.False(Open(temp).Read().State.Unbegun);
    }

    // ---------------------------------------------------------------- O: a checkout reached through a junction

    [Fact]
    public void A_checkout_reached_through_a_junction_has_the_key_of_the_folder_itself_or_none_and_never_another()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var temp = new TempFolder();
        var repo = Repository(temp, "Repo");
        var junction = Path.Combine(temp.Path, "Junction");
        using (var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{repo}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!)
        {
            made.StandardOutput.ReadToEnd();
            Assert.True(made.WaitForExit(20_000));
            Assert.Equal(0, made.ExitCode);
        }
        try
        {
            var real = EngineeringJournal.ProjectKey(repo, repo);
            var through = EngineeringJournal.TryProjectKey(junction, junction, out var key, out var why);
            output.WriteLine(through ? "The junction is gone through here: the same key." : "The junction is not gone through here: " + why);
            if (through)
            {
                Assert.Equal(real, key);
                Assert.False(JournalPaths.NotFollowed(junction));
                return;
            }
            // Where the system does not let the program through a junction (one made by an account with fewer rights than it runs with),
            // there is no key, and the person is told that this is why. (Before: "no final name for the folder now".)
            Assert.Null(key);
            Assert.True(JournalPaths.NotFollowed(junction));
            Assert.Contains("junction", why);
            Assert.Contains("untrusted mount point", why);
            Assert.False(EngineeringJournal.TryProjectKey(repo, junction, out key, out why));
            Assert.Contains("junction", why);
            Assert.False(JournalPaths.NotFollowed(repo));
            Assert.False(JournalPaths.NotFollowed(Path.Combine(temp.Path, "not-there")));
        }
        finally { Directory.Delete(junction); }
    }

    // ---------------------------------------------------------------- P: a pause the window made against an older revision

    [Fact]
    public void What_lowers_leave_is_taken_whatever_revision_the_window_had_read()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        var lease = Reader(journal).Under!;
        var read = journal.Read().State.Revision;
        Ok(journal.Renew(lease));   // a machine's renewal comes between the window's reading and the person's click
        Assert.True(journal.Read().State.Revision > read);

        Ok(journal.SetWatchPolicy(Key, PrPolicy.Observe, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.Observe)), read));
        Refused(JournalCode.StaleRevision, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.PublishRepairs)), read));
        Assert.Equal(PrPolicy.Observe, journal.Read().State.Watch(Key)!.Policy);   // allowing less was taken; allowing more against the old revision was not
        Ok(journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", Acting(JournalActs.SetState, JournalActs.StateOf(Key, WatchState.Paused)), expected: read));   // before: stale_revision
        Assert.Equal(WatchState.Paused, journal.Read().State.Watch(Key)!.State);
        Refused(JournalCode.StaleRevision, journal.SetWatchState(Key, WatchState.Watching, null, Acting(JournalActs.SetState, JournalActs.StateOf(Key, WatchState.Watching)), expected: read));
        Ok(journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: false)), expected: read));
        Assert.Equal(WatchState.Stopped, journal.Read().State.Watch(Key)!.State);
        // Forgetting removes what is kept of it, which the person should have seen as it is: that still goes by the revision.
        Refused(JournalCode.StaleRevision, journal.EndWatch(Key, "Gone.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true, expected: read));
        Ok(journal.EndWatch(Key, "Gone.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true, expected: journal.Read().State.Revision));
    }

    // ---------------------------------------------------------------- what tests did not tell apart (the review's surviving changes)

    [Fact]
    public void An_act_never_used_is_not_made_fresh_by_a_clock_set_back_five_minutes()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.Observe, "Paused by the person.", clock));
        JournalPerson Raise(long? seen = null) => Person(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.PublishRepairs), clock, seen);
        var old = Raise();   // made, and never used
        clock.Pass(TimeSpan.FromMinutes(5));
        Refused(JournalCode.PersonActSpent, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, old));
        Ok(journal.SetWatchPolicy(Key, PrPolicy.RepairLocally, Person(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.RepairLocally), clock)));
        Assert.Equal(T0.AddMinutes(5), journal.Read().State.PersonHigh);

        // The clock goes back the five minutes: by the clock the old act is of this moment. The journal's own time says it is not.
        clock.Set(T0);
        Assert.False(journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, old).Ok);
        // Nor after something that lowers leave was taken at the clock's new time: that does not move the journal's time back.
        Ok(journal.SetWatchPolicy(Key, PrPolicy.Observe, Person(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.Observe), clock)));
        Ok(journal.SetWatchState(Key, WatchState.Paused, "Paused again.", Person(JournalActs.SetState, JournalActs.StateOf(Key, WatchState.Paused), clock)));
        Assert.Equal(T0.AddMinutes(5), journal.Read().State.PersonHigh);
        Refused(JournalCode.TimeAhead, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, old));
        Refused(JournalCode.TimeAhead, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, Raise()));
        // Nor after the person set the journal's time back: what was made before that is told by the revision it saw, which it does not have.
        var set = Ok(journal.SetPersonTime(Person(JournalActs.PersonTime, JournalActs.TimeAt(journal.Read().State.Revision), clock)));
        Refused(JournalCode.PersonActSpent, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, old));
        Assert.Equal(PrPolicy.Observe, journal.Read().State.Watch(Key)!.Policy);
        // What the person does now, in a window that read the journal since, is taken.
        Ok(journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, Raise(set.Revision)));
    }

    [Fact]
    public void With_a_key_a_note_that_is_not_sealed_is_no_note()
    {
        using var temp = new TempFolder();
        var key = RandomNumberGenerator.GetBytes(32);
        var journal = Sealed(temp, key);
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.Observe, "Paused by the person."));
        var kept = journal.Read().State;
        Assert.Null(kept.Recovered);
        string Unsealed(long revision, long epoch) => new JsonObject { ["project"] = Project, ["revision"] = revision, ["epoch"] = epoch, ["digest"] = "sha256:" + new string('a', 64) }.ToJsonString();

        // The sealed journal as it is, beside a note anyone could have written that says it got further: the note is none, so nothing
        // says how far the journal got, and that is a loss (and not "current", nor five revisions lost on that note's word).
        File.WriteAllText(Note(temp), Unsealed(kept.Revision + 5, kept.Epoch));
        var view = Sealed(temp, key).Read();
        Assert.Null(view.Problem);
        Assert.NotNull(view.State.Recovered);
        Assert.Equal((WatchState.Held, WatchHeld.Recovered), (view.State.Watch(Key)!.State, view.State.Watch(Key)!.Held));
        Assert.InRange(view.State.Revision, kept.Revision + 1, kept.Revision + 2);   // by the journal itself, not by the note's number

        // No journal files at all beside such a note: with a key that is a journal that begins from nothing (which gives no leave), not one
        // that was at revision 7.
        File.Delete(journal.Path);
        File.Delete(journal.Path + ".bak");
        File.WriteAllText(Note(temp), Unsealed(7, 1));
        view = Sealed(temp, key).Read();
        Assert.Equal((null, true, 0L, null), (view.Problem, view.State.Unbegun, view.State.Revision, view.State.Recovered));
        // Without a key the same note is gone by, as ever: a journal that was there and is lost.
        var plain = new EngineeringJournal(temp.Path, Project).Read();
        Assert.True(plain.State.Revision > 7 || plain.Problem != null || plain.State.Recovered != null);
    }

    [Fact]
    public void What_was_shown_as_one_kind_gives_no_leave_for_what_is_asked_of_another()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        var (reader, send) = (Reader(journal).Under!, Sender(journal));
        // One id in every kind but the one each action needs.
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.Thread, ["9001"]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.ReviewComment, ["9001", "PRRT_1"]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.ConversationComment, ["9001", "PRRT_1"]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.PullRequest, ["9001"]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.Run, ["PRRT_1", "PRRT_2"]));
        var retry = About(ActionOperation.RetryWorkflow, "operation-retry-1", "9001", "1");       // a run: shown as everything but a run
        var resolve = About(ActionOperation.ResolveThread, "operation-resolve-1", "PRRT_1");      // a thread: shown as comments and as a run
        var reply = About(ActionOperation.Reply, "operation-reply-1", "PRRT_2");                  // something to answer: shown as a run only
        foreach (var intent in new[] { retry, resolve, reply })
        {
            Ok(journal.Prepare(intent, send));
            Refused(JournalCode.Unfenced, journal.Dispatching(intent.OperationId, send));
            Refused(JournalCode.Unfenced, journal.Dispatching(intent.OperationId, send with { Watch = Key }));
        }
        // Shown as its own kind, each is sent.
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.Run, ["9001"]));
        Ok(journal.SetSubjects(reader, Key, WatchSubjectKind.Thread, ["PRRT_1", "PRRT_2"]));
        foreach (var intent in new[] { retry, resolve, reply }) Assert.NotNull(Ok(journal.Dispatching(intent.OperationId, AtSend(send, intent))).Token);
    }

    // ---------------------------------------------------------------- whether a watch may still be read for

    [Fact]
    public void Whether_a_watch_may_still_be_read_for_is_asked_without_writing_and_answers_as_a_write_for_it_would()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Refused(JournalCode.Unknown, journal.MayRead(Key));
        Refused(JournalCode.Invalid, journal.MayRead("not a fingerprint"));
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        var reader = Reader(journal);
        var (revision, written) = (journal.Read().State.Revision, File.GetLastWriteTimeUtc(journal.Path));
        for (var i = 0; i < 50; i++) Assert.Equal(revision, Ok(journal.MayRead(Key)).Revision);
        Assert.Equal((revision, written), (journal.Read().State.Revision, File.GetLastWriteTimeUtc(journal.Path)));   // nothing was written
        Assert.Empty(Directory.GetFiles(journal.Folder, "*.tmp"));

        // The person's pause in another window is seen at the next asking, also where the last answer is only just given.
        var other = new EngineeringJournal(temp.Path, Project);
        Ok(Set(other, Link, WatchState.Paused, PrPolicy.Observe, "Paused by the person."));
        Refused(JournalCode.PausedByPerson, journal.MayRead(Key));
        Refused(JournalCode.PausedByPerson, journal.Cursor("pages", 1, "first", reader));   // as a write for it is answered
        Ok(Set(other, Link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.MayRead(Key));
        Ok(Set(other, Link, WatchState.Stopped, PrPolicy.Observe, "Not this one."));
        Refused(JournalCode.StoppedByPerson, journal.MayRead(Key));
        Ok(Set(other, Link, WatchState.Watching, PrPolicy.Observe));
        Ok(other.Watch(Link, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed.", new JournalWrite(ReferenceActor.Host)));
        Refused(JournalCode.NotWatching, journal.MayRead(Key));
        Ok(other.EndWatch(Key, "Gone.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        Refused(JournalCode.ForgottenByPerson, journal.MayRead(Key));

        // A journal that can't be gone by gives no leave to read either.
        File.WriteAllText(journal.Path, "{");
        File.WriteAllText(journal.Path + ".bak", "{");
        Assert.False(journal.MayRead(Key).Ok);
    }

    [Fact]
    public void Asking_whether_a_watch_may_be_read_for_reads_the_file_again_only_when_it_changed()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.MayRead(Key));
        // The file as it was written some time ago (a file written this very moment is always read again).
        var then = DateTime.UtcNow.AddMinutes(-10);
        File.SetLastWriteTimeUtc(journal.Path, then);
        Ok(journal.MayRead(Key));
        // Held open so that nobody can read it: the answer still comes, from the reading before, since the file is as it was.
        using (new FileStream(journal.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 200; i++) Ok(journal.MayRead(Key));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Two hundred askings took {watch.ElapsedMilliseconds} ms.");
        }
        // Changed, also with its time put back to what it was: it is read again, for its length is another.
        Ok(Set(new EngineeringJournal(temp.Path, Project), Link, WatchState.Paused, PrPolicy.Observe, "Paused by the person, and more words than before."));
        File.SetLastWriteTimeUtc(journal.Path, then);
        Refused(JournalCode.PausedByPerson, journal.MayRead(Key));
    }

    // ---------------------------------------------------------------- S6: shapes that were missed, and ordinary texts that were taken for one

    [Theory]
    [InlineData("token deadbeefcafe1234", true)]                                         // sixteen of hexadecimal, digits and letters both, after a secret's name
    [InlineData("secret: 0f1e2d3c4b5a6978", true)]
    [InlineData("token 1234567890123456", false)]                                         // a number
    [InlineData("the key was deadbeefdeadbeef", false)]                                   // letters a to f only
    [InlineData("key commit deadbeefcafe1234", false)]                                    // said to be a commit
    [InlineData("totp JBSWY3DPEHPK3PXP", true)]                                           // a seed for one-time passwords, after its name
    [InlineData("otp seed: JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP", true)]
    [InlineData("secret=GEZDGNBVGY3TQOJQ", true)]
    [InlineData("JBSWY3DPEHPK3PXP", false)]                                               // alone: not told from a word in capitals (stated)
    [InlineData("the totp check of INTERNATIONALISATION1 failed", false)]                 // not base32: a 1
    [InlineData("ASIAIOSFODNN7EXAMPLE", true)]                                            // a temporary key's id, as AKIA
    [InlineData("AKIAIOSFODNN7EXAMPLE", true)]
    [InlineData("ASIAIOSFODNN7EXAMPL", false)]
    [InlineData("mzxw6ytboi4dcmzsgq3tmnrxha3tqoj2", true)]                                // base32 in small letters, 32 of it (was never reached under 40)
    [InlineData("internationalisationoftheinterface", false)]                             // a long word: no digits
    [InlineData("BookingIntervalOverlapValidator2TestsForTheSeventhJournalRoundOfReview10", false)]   // a name in words, some of two letters
    [InlineData("ThisIsTheNameOfManyWordsToBeReadAsOneNameInOneProgram1", false)]
    [InlineData("PR_kwDOJ8s2Zc5Q1x2yAbCdEfGhIjKlMnOpQrStUvWx12", false)]                  // a host's node id of the newer make, 44 characters
    [InlineData("PRRT_kwDOJ8s2Zc5Q1x2yAbCdEfGhIjKlMnOpQrStUvWx12aB", false)]
    [InlineData("XX_qwDOJ8s2Zc5Q1x2yAbCdEfGhIjKlMnOpQrStUvWx12aB", true)]                 // not one: a run like a key
    [InlineData("wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", true)]
    public void Shapes_the_eighth_review_found_missed_or_wrongly_taken(string text, bool secret)
    {
        Assert.Equal(secret, JournalSecrets.InWords(text));
        Assert.Equal(secret, JournalSecrets.Kind(text, words: true) != null);
    }

    [Fact]
    public void Only_a_private_keys_block_is_a_secret_among_the_blocks_that_begin_so()
    {
        var body = string.Join("\n", Enumerable.Range(0, 4).Select(i => Convert.ToBase64String(Enumerable.Range(0, 48).Select(j => (byte)(i * 53 + j * 37 + 11)).ToArray())));
        string Block(string label) => $"-----BEGIN {label}-----\n{body}\nAbCd12==\n-----END {label}-----";
        foreach (var label in new[] { "RSA PRIVATE KEY", "PRIVATE KEY", "EC PRIVATE KEY", "OPENSSH PRIVATE KEY", "ENCRYPTED PRIVATE KEY", "PGP PRIVATE KEY BLOCK", "DSA PRIVATE KEY" })
        {
            Assert.Equal(SecretKind.Issued, JournalSecrets.Kind(Block(label)));
            Assert.Single(JournalSecrets.Armoured("words\n" + Block(label) + "\nwords"));
            Assert.True(JournalSecrets.IsIssued($"-----BEGIN {label}-----"));
            Assert.Matches(JournalSecrets.IssuedShapes, $"-----BEGIN {label}-----");
        }
        // A public key, a certificate, a request for one, a signed message: what anyone may read. (Before: each was a credential.)
        foreach (var label in new[] { "PUBLIC KEY", "RSA PUBLIC KEY", "CERTIFICATE", "CERTIFICATE REQUEST", "PGP PUBLIC KEY BLOCK", "PGP SIGNATURE", "X509 CRL", "SSH2 PUBLIC KEY" })
        {
            Assert.Null(JournalSecrets.Kind(Block(label)));
            Assert.Empty(JournalSecrets.Armoured("words\n" + Block(label) + "\nwords"));
            Assert.False(JournalSecrets.IsIssued($"-----BEGIN {label}-----"));
            Assert.DoesNotMatch(JournalSecrets.IssuedShapes, $"-----BEGIN {label}-----");
            Assert.False(JournalSecrets.In($"-----BEGIN {label}-----"));
        }
    }

    public static TheoryData<string, bool> Reviewed => new()
    {
        // Ordinary things a review says, which were taken for a secret and blanked.
        { "https://github.com/acme/widgets/blob/3f786850e387550fdab836ed7e6dc881de23001b/src/LlamaTree/Teams/Engineering/PullRequests/PullRequestFeedbackReader.cs#L120-L134", false },
        { "See https://github.com/acme/widgets/blob/3f786850e387550fdab836ed7e6dc881de23001b/src/LlamaTree/Teams/Engineering/Journal/EngineeringJournal.cs#L10 for where it goes wrong.", false },
        { "See the cookie: it is set twice", false },
        { "Set-Cookie: theme=dark; Path=/", false },
        { "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl dev@example", false },
        { "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABgQC7vbqajDhA1x2yAbCdEfGhIjKlMn+pQrStUvWx12Zz/0aB dev@example", false },
        { "ecdsa-sha2-nistp256 AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBEmKSENjQEezOmxkZMy7opKgwFB9nkt5YRrYMjNuG5N8 dev@example", false },
        { "<script src=\"a.js\" integrity=\"sha512-z3PuS8y0a1b2C3d4E5f6G7h8I9j0KlMnOpQrStUvWxYzAbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIj==\"></script>", false },
        { "integrity sha384-oqVuAfXRKap7fdgcCY5uykM6+R9GqQ8K/uxy9rx7HNQlGYl1kPzQho1wx4JwY8wC", false },
        { "{\"token\":\"expired\",\"signature\":\"verified\"}", false },
        { "{\"author\":\"someone1234\",\"password\":null}", false },
        { "password: required", false },
        { "password: incorrect", false },
        { "CI pass: everything", false },
        { "token: expired", false },
        { "password: correcthorsebatterystaple is what the comic says", false },     // the sentence goes on: stated
        // What is still taken for one, as before.
        { "dGhpcyBpcyBhIGxvbmcgYmFzZTY0IGxpbmUgYnkgaXRzZWxmIDEyMzQ1Njc4OTA", true },   // a long run of base64 by itself
        { "AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl", true },   // and one that says nothing of what it is
        { "Cookie: session=abc123def456ghi789", true },
        { "Set-Cookie: sid=0f1e2d3c4b5a69788796a5b4c3d2e1f0; HttpOnly", true },
        // What was missed.
        { "{\"password\":\"Sup3rS3cret!\",\"token\":\"abc123def456\"}", true },
        { "{\"password\":null,\"token\":\"abc123def456\"}", true },
        { "{ \"userPassword\" : \"correct horse\" }", true },
        { "{'client_secret': 'q8Zr2LmX0pVt'}", true },
        { "password: correcthorsebatterystaple", true },
        { "pwd: correcthorsebatterystaple.", true },
        { "gh\u0440_abcdefghijklmnopqrstuvwxyzABCDEFGHI", true },                      // a Cyrillic letter in a known beginning
        { "ghp&lowbar;abcdefghijklmnopqrstuvwxyzABCDEFGHI", true },                     // a named entity
        { "https%3A//deploy%3Ahunter2secret@example.com/hook", true },                  // encoded twice, decoded once by whoever asks
        { "password%3Dhunter2a", true },
        // Stated limits.
        { "ghp_abcdefghijklmnopq\nrstuvwxyzABCDEFGHI", false },                         // a token cut in two by a line break
        { "ghp&UnderBar2;abcdefghijklmnopqrstuvwxyzABCDEFGHI", false },                 // an entity that is not in the list
        { "password%25253Dhunter2a", false },                                           // encoded more often than that
    };

    [Theory]
    [MemberData(nameof(Reviewed))]
    public void What_a_review_says_is_told_from_a_secret_in_the_texts_the_feedbacks_reader_gave(string text, bool secret)
    {
        Assert.Equal(secret, JournalSecrets.Kind(text, words: true) != null);
        Assert.Equal(secret, JournalSecrets.InWords(text));
    }
}
