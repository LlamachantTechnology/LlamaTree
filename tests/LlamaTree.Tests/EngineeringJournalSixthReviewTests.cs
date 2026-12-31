using System.Security.Cryptography;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>What the sixth review found of the journal: a seal that a deleted note undid, an absent journal that gave more leave than a lost one, and whose a reply, a push or a project is.</summary>
public class EngineeringJournalSixthReviewTests
{
    // The journal as these tests work in it: begun by the person, and with the lease of Any taken (see Journals.Opened).
    private static EngineeringJournal Open(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null) => Opened(temp, clock, files, wait);

    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
    private static readonly PrLink Link = FactFixtures.Link();
    private static readonly string Key = Link.Fingerprint;
    /// <summary>Another pull request from the same head branch, into another base: a push to that branch moves the head of both.</summary>
    private static readonly PrLink Other = Link with { BaseRef = "refs/heads/release", Number = 13, NodeId = "PR_kwDOExample13" };
    private static readonly string OtherKey = Other.Fingerprint;

    /// <summary>Files as they are anywhere: a folder is made for this account alone wherever it lies, also under the account's own folder.</summary>
    private sealed class ElsewhereFiles : JournalFiles;

    private static JournalLease Taken(JournalAnswer answer) => Ok(answer).Lease!;
    private static EngineeringJournal Sealed(TempFolder temp, byte[] key, TimeProvider? clock = null) => new(temp.Path, Project, clock, seal: new JournalSeal(key));
    private static string Note(TempFolder temp) => Path.Combine(temp.Path, EngineeringJournal.SeenFolderName, Project + ".json");
    private static JournalWrite Sending(EngineeringJournal journal) => new(ReferenceActor.Host, Under: Taken(journal.Acquire(JournalLeases.Sender, "window-a", Ttl)));

    private static ActionIntent About(string operation, string id, string subject, string value = "version-1", char body = 'a')
    {
        var push = FactFixtures.PushIntent();
        var run = operation == ActionOperation.RetryWorkflow;
        var intent = push with
        {
            OperationId = id, Operation = operation, Destination = new ActionDestination(Link.Host, Link.BaseRepositoryId, null, subject),
            Expected = [push.Expected[0] with { What = run ? RemoteWhat.WorkflowAttempt : RemoteWhat.Thread, Name = subject, Value = value }], Commit = null,
            BodyDigest = operation == ActionOperation.Reply ? "sha256:" + new string(body, 64) : null,
        };
        Assert.Null(intent.Problem);
        return intent;
    }

    // ---------------------------------------------------------------- 1 and 9: the seal and the note

    [Theory]
    [InlineData("left")]
    [InlineData("removed")]
    [InlineData("unsealed")]
    [InlineData("another key's")]
    public void With_a_key_an_unsealed_file_is_never_the_journal_whatever_the_note_says_or_whether_it_is_there(string note)
    {
        using var temp = new TempFolder();
        using var elsewhere = new TempFolder();
        var key = RandomNumberGenerator.GetBytes(32);
        var journal = Sealed(temp, key);
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.Observe, "Paused by the person."));
        var kept = journal.Read().State;
        // Planted by whoever can write in the folder: no seal, a later revision, and the watch going with leave to publish, "by the person".
        var planted = (kept with { Schema = 1, Revision = kept.Revision + 5, Watches = [kept.Watch(Key)! with { State = WatchState.Watching, Policy = PrPolicy.PublishRepairs, Why = null }] }).ToText();
        Assert.Null(JsonNode.Parse(planted)!["seal"]);
        switch (note)
        {
            case "removed": File.Delete(Note(temp)); break;
            case "unsealed": File.WriteAllText(Note(temp), new JsonObject { ["project"] = Project, ["revision"] = kept.Revision + 5, ["epoch"] = kept.Epoch, ["digest"] = "sha256:" + new string('a', 64) }.ToJsonString()); break;
            case "another key's":
                var theirs = Sealed(elsewhere, RandomNumberGenerator.GetBytes(32));
                Ok(theirs.WatchesKnown(Acting(JournalActs.WatchesKnown)));
                File.Copy(Note(elsewhere), Note(temp), overwrite: true);
                break;
        }

        // Beside the sealed copy before it: the copy is what is gone by, and it knows of no watch that is going.
        File.WriteAllText(journal.Path, planted);
        var view = Sealed(temp, key).Read();
        Assert.NotEqual(WatchState.Watching, view.State.Watch(Key)?.State);
        Assert.NotEqual(PrPolicy.PublishRepairs, view.State.Watch(Key)?.Policy);
        // With nothing sealed beside it, or with the copy planted too, there is nothing to go by: not read, not written over, not sealed by the next change.
        foreach (var copy in new[] { false, true })
        {
            File.WriteAllText(journal.Path, planted);
            if (copy) File.WriteAllText(journal.Path + ".bak", planted);
            else File.Delete(journal.Path + ".bak");
            var window = Sealed(temp, key);
            Assert.Equal(JournalCode.Damaged, window.Read().Problem);
            Assert.Null(window.Read().State.Watch(Key));
            Refused(JournalCode.Damaged, window.Watch(Link, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed."));
            Refused(JournalCode.Damaged, window.Acquire(JournalLeases.Sender, "window-b", Ttl));
            Assert.Equal(planted, File.ReadAllText(journal.Path));
        }
    }

    [Fact]
    public void A_number_in_the_note_that_no_journal_reaches_says_nothing_and_none_is_carried_past_what_can_be_read_back()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        // Written by whoever can write beside the journal: the largest number there is. Before, the journal took it for how far it
        // had got, and from then on wrote files it could not read back itself.
        File.WriteAllText(Note(temp), new JsonObject { ["project"] = Project, ["revision"] = JournalState.MaxNumber, ["epoch"] = JournalState.MaxNumber, ["digest"] = "sha256:" + new string('a', 64) }.ToJsonString());
        Assert.Null(Open(temp).Read().Problem);
        Assert.Equal(Base + 2, Ok(journal.Cursor("page", 2, "second", Any(journal))).Revision);
        var back = Open(temp).Read();
        Assert.Equal((null, Base + 2, 2L), (back.Problem, back.State.Revision, back.State.Cursor("page")!.Sequence));
    }

    // ---------------------------------------------------------------- 2 and 12: a journal that begins from nothing

    [Fact]
    public void A_journal_that_begins_from_nothing_gives_no_more_leave_than_one_that_was_lost()
    {
        using var temp = new TempFolder();
        var journal = Unbegun(temp);
        var (push, draft) = (FactFixtures.PushIntent(), FactFixtures.Whole(ActionIntent.Read(FactFixtures.Text(FactFixtures.Draft))));

        // A first keep as watching by anyone but the person is held, and says why in a word of its own.
        var first = Refused(JournalCode.PersonOnly, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        Assert.Contains("person", first.Message);
        var held = journal.Read().State.Watch(Key)!;
        Assert.Equal((WatchState.Held, true, WatchHeld.FirstKeep, PrPolicy.Observe), (held.State, held.PersonOnly, held.Held, held.Policy));
        Assert.Contains(WatchHeld.FirstKeep, WatchHeld.All);
        Assert.Equal(WatchHeld.FirstKeep, Unbegun(temp).Read().State.Watch(Key)!.Held);   // as read back from the file
        Refused(JournalCode.PersonOnly, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        // No operation is kept, and none is said to be on the host or not, until the person has begun the journal. (Since the eighth
        // review: before, whoever held the sender's lease said "the host has none of it" and the operation was then kept on that word.)
        var send = Sending(journal);
        Refused(JournalCode.PersonOnly, journal.Prepare(push, send));
        Assert.Null(journal.Read().State.Action(push.OperationId));
        Refused(JournalCode.PersonOnly, journal.HostSaid(push, null, send));
        Refused(JournalCode.PersonOnly, journal.Prepare(push, send));
        Refused(JournalCode.PersonOnly, journal.Prepare(draft, send));
        Assert.Empty(journal.Read().State.Actions);
        Assert.Empty(journal.Read().State.Asked);

        // One act of the person's: the watches are as they want them, and this is where the project begins.
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));
        Ok(journal.Watch(Other, WatchState.Watching, PrPolicy.Observe));
        Assert.Equal(WatchState.Watching, journal.Read().State.Watch(OtherKey)!.State);
        Ok(journal.Prepare(draft, send));
        Ok(journal.Prepare(push, send));
        Assert.Equal(WatchState.Held, journal.Read().State.Watch(Key)!.State);   // what was held stays held until the person sets it going
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        Assert.Null(journal.Read().State.Watch(Key)!.Held);
    }

    [Fact]
    public void A_journal_removed_whole_with_its_copy_and_its_note_is_one_that_begins_from_nothing()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        Ok(journal.Prepare(FactFixtures.PushIntent(), Sender(journal)));
        Directory.Delete(journal.Folder, recursive: true);
        Directory.Delete(Path.Combine(temp.Path, EngineeringJournal.SeenFolderName), recursive: true);

        // The window that had it paused keeps it as it thinks it is, and a sender keeps the push again: neither is taken on that.
        var again = Unbegun(temp);
        Refused(JournalCode.PersonOnly, again.Watch(Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Assert.NotEqual(WatchState.Watching, again.Read().State.Watch(Key)?.State);
        Refused(JournalCode.PersonOnly, again.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        Assert.Equal((WatchState.Held, WatchHeld.FirstKeep), (again.Read().State.Watch(Key)!.State, again.Read().State.Watch(Key)!.Held));
        Refused(JournalCode.PersonOnly, again.Prepare(FactFixtures.PushIntent(), Sending(again)));
        Refused(JournalCode.PersonOnly, again.HostSaid(FactFixtures.PushIntent(), null, Sender(again)));
        Refused(JournalCode.PersonOnly, again.Dispatching(FactFixtures.PushIntent().OperationId, Sender(again)));
        // A stop and the person's own keep are taken as always; a pause of LlamaTree's own is one LlamaTree could end, and is held too.
        Ok(again.Watch(Other, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed."));
        Refused(JournalCode.PersonOnly, again.Watch(Link with { HeadRef = "refs/heads/third" }, WatchState.Paused, PrPolicy.Observe, "GitHub could not be reached."));
        Ok(Set(again, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        Assert.Equal((WatchState.Paused, (string?)null), (again.Read().State.Watch(Key)!.State, again.Read().State.Watch(Key)!.Held));
    }

    // ---------------------------------------------------------------- 3: whose a thread, a comment or a workflow run is

    [Fact]
    public void Which_pull_request_a_thread_or_a_run_is_of_is_what_the_host_showed_its_watch_and_that_watch_is_the_one_asked()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(Set(journal, Other, WatchState.Watching, PrPolicy.PublishRepairs));
        var read = Taken(journal.Acquire(JournalLeases.Watcher, "window-a", Ttl));
        var send = Sending(journal);

        // What the host showed is said by the watch's reader, for a watch that is kept, in a bounded number, and by nobody else.
        Refused(JournalCode.Unfenced, journal.SetSubjects(send.Under!, Key, WatchSubjectKind.Thread, ["PRRT_thread1"]));
        Refused(JournalCode.Unknown, journal.SetSubjects(read, "sha256:" + new string('0', 64), WatchSubjectKind.Thread, ["PRRT_thread1"]));
        Refused(JournalCode.Invalid, journal.SetSubjects(read, Key, "label", ["PRRT_thread1"]));
        Refused(JournalCode.Invalid, journal.SetSubjects(read, Key, WatchSubjectKind.Thread, [.. Enumerable.Range(0, WatchSubjects.Max + 1).Select(i => "PRRT_" + i)]));
        Ok(journal.SetSubjects(read, Key, WatchSubjectKind.Thread, ["PRRT_thread1", "PRRT_thread2"]));
        Ok(journal.SetSubjects(read, OtherKey, WatchSubjectKind.Run, ["9001"]));
        Assert.True(journal.Read().State.SubjectsOf(Key, WatchSubjectKind.Thread)!.Has("PRRT_thread1"));
        Assert.DoesNotContain("PRRT_thread1", File.ReadAllText(journal.Path));   // kept as marks, not as the host's ids

        // The person pauses #12. A reply to one of its threads, kept as being for #13, gets no leave: whose the thread is, is not the caller's to say.
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        var declared = About(ActionOperation.Reply, "operation-reply-1", "PRRT_thread1");
        Ok(journal.Prepare(declared, send, link: OtherKey));
        Refused(JournalCode.Invalid, journal.Dispatching(declared.OperationId, send));
        Refused(JournalCode.Invalid, journal.Dispatching(declared.OperationId, send with { Watch = OtherKey }));
        // Said for no watch, it is its own watch's, and that one is paused; naming the other is no way round.
        var plain = About(ActionOperation.Reply, "operation-reply-2", "PRRT_thread2");
        Ok(journal.Prepare(plain, send));
        Assert.Contains("#12", Refused(JournalCode.PausedByPerson, journal.Dispatching(plain.OperationId, send)).Message);
        Refused(JournalCode.Invalid, journal.Dispatching(plain.OperationId, send with { Watch = OtherKey }));
        // A thread the host showed under no watched pull request (a fork's own, another's) is nobody's here.
        var stray = About(ActionOperation.Reply, "operation-reply-3", "PRRT_elsewhere");
        Ok(journal.Prepare(stray, send));
        Refused(JournalCode.Unfenced, journal.Dispatching(stray.OperationId, send));
        Refused(JournalCode.Unfenced, journal.Dispatching(stray.OperationId, send with { Watch = OtherKey }));
        // A workflow run shown under #13 is run again for it; one that is no pull request's is not.
        var (retry, loose) = (About(ActionOperation.RetryWorkflow, "operation-retry-1", "9001", "1"), About(ActionOperation.RetryWorkflow, "operation-retry-2", "9999", "1"));
        Ok(journal.Prepare(retry, send));
        Ok(journal.Prepare(loose, send));
        Refused(JournalCode.Unfenced, journal.Dispatching(loose.OperationId, send));
        Assert.NotNull(Ok(journal.Dispatching(retry.OperationId, AtSend(send, retry))).Token);
        Assert.Equal((DispatchStatus.Prepared, DispatchStatus.Prepared, DispatchStatus.Prepared), (journal.Read().State.StatusOf(declared.OperationId), journal.Read().State.StatusOf(plain.OperationId), journal.Read().State.StatusOf(stray.OperationId)));

        // Each whole reading replaces what was shown: a thread that is no longer the pull request's gets no leave any more.
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(journal.SetSubjects(read, Key, WatchSubjectKind.Thread, ["PRRT_thread2"]));
        var resolve = About(ActionOperation.ResolveThread, "operation-resolve-1", "PRRT_thread1");
        Ok(journal.Prepare(resolve, send));
        Refused(JournalCode.Unfenced, journal.Dispatching(resolve.OperationId, send));
        Assert.NotNull(Ok(journal.Dispatching(plain.OperationId, AtSend(send, plain))).Token);
        // Forgotten by the person, a watch's subjects go with it.
        Ok(journal.EndWatch(Key, "Not needed any more.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        Assert.Null(journal.Read().State.SubjectsOf(Key, WatchSubjectKind.Thread));
    }

    // ---------------------------------------------------------------- 4: a push and every pull request whose head it moves

    [Fact]
    public void A_push_is_refused_while_any_kept_watch_whose_head_it_moves_is_paused_or_stopped_by_the_person_or_forbids_it()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var push = FactFixtures.PushIntent();
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(Set(journal, Other, WatchState.Watching, PrPolicy.PublishRepairs));
        var send = Sending(journal);
        Ok(journal.Prepare(push, send));

        // The person paused #13. Asked through #12, which is going, the push still moves #13's head.
        Ok(Set(journal, Other, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        Assert.Contains("#13", Refused(JournalCode.PausedByPerson, journal.Dispatching(push.OperationId, send with { Watch = Key })).Message);
        Assert.Contains("#13", Refused(JournalCode.PausedByPerson, journal.Dispatching(push.OperationId, send)).Message);
        Ok(Set(journal, Other, WatchState.Watching, PrPolicy.Observe));
        Assert.Contains("#13", Refused(JournalCode.PolicyForbids, journal.Dispatching(push.OperationId, send with { Watch = Key })).Message);
        Ok(Set(journal, Other, WatchState.Stopped, PrPolicy.PublishRepairs, "Not this one."));
        Assert.Contains("#13", Refused(JournalCode.StoppedByPerson, journal.Dispatching(push.OperationId, send with { Watch = Key })).Message);
        Assert.Equal(DispatchStatus.Prepared, journal.Read().State.StatusOf(push.OperationId));

        // Where every one of them allows it, it is sent, also with none of the two named (before: never, with two that fit).
        Ok(Set(journal, Other, WatchState.Watching, PrPolicy.PublishRepairs));
        Assert.NotNull(Ok(journal.Dispatching(push.OperationId, AtSend(send, push))).Token);
    }

    // ---------------------------------------------------------------- 5: which journal a checkout has

    [Fact]
    public void A_checkout_whose_git_files_come_to_say_another_repository_has_no_journal_until_the_person_says_which_it_is()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (data, repo) = (Path.Combine(temp.Path, "data"), Path.Combine(temp.Path, "Repo"));
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var key = RandomNumberGenerator.GetBytes(32);
        var projects = new JournalProjects(data, new JournalSeal(key), clock);

        var first = projects.For(repo, repo);
        Assert.Equal((true, EngineeringJournal.ProjectKey(repo, repo)), (first.Ok, first.Key));
        Assert.Equal(first.Key, projects.For(Path.Combine(repo, "src", ".."), repo).Key);
        Assert.DoesNotContain("Repo", File.ReadAllText(projects.Path), StringComparison.OrdinalIgnoreCase);   // by a digest of the folder, never its path
        Assert.NotNull(JsonNode.Parse(File.ReadAllText(projects.Path))!["seal"]);

        // Something that writes in the checkout puts its .git aside and leaves a file naming a made-up folder, whose config names the checkout back.
        Directory.Move(Path.Combine(repo, ".git"), Path.Combine(repo, ".git-aside"));
        var made = Directory.CreateDirectory(Path.Combine(temp.Path, "made-up")).FullName;
        File.WriteAllText(Path.Combine(made, "config"), "[core]\n\tworktree = " + repo.Replace("\\", "/") + "\n");
        File.WriteAllText(Path.Combine(repo, ".git"), "gitdir: " + made + "\n");
        var switched = EngineeringJournal.ProjectKey(repo, repo);
        Assert.NotEqual(first.Key, switched);   // the checkout's own files now give another, empty journal

        var moved = projects.For(repo, repo);
        Assert.Equal((false, null, JournalCode.ProjectMoved, first.Key, switched), (moved.Ok, moved.Key, moved.Code, moved.Was, moved.Now));
        Assert.False(string.IsNullOrWhiteSpace(moved.Why));
        Assert.Equal(JournalCode.ProjectMoved, projects.For(repo, repo).Code);   // and asking again changes nothing

        // Which it is, is the person's to say, by an act made for that answer about that checkout, once.
        Assert.Equal(JournalCode.PersonOnly, projects.Say(repo, carryOver: true, null!).Code);
        Assert.Equal(JournalCode.Invalid, projects.Say(repo, carryOver: true, Acting(JournalActs.ProjectIs, JournalActs.ProjectAs(switched, carryOver: false), clock)).Code);
        Assert.Equal(JournalCode.Invalid, projects.Say(repo, carryOver: true, Acting(JournalActs.WatchesKnown, null, clock)).Code);
        var stale = Acting(JournalActs.ProjectIs, JournalActs.ProjectAs(switched, carryOver: true), clock);
        clock.Pass(TimeSpan.FromMinutes(3));
        Assert.Equal(JournalCode.PersonActSpent, projects.Say(repo, carryOver: true, stale).Code);
        Assert.Equal(JournalCode.ProjectMoved, projects.For(repo, repo).Code);
        var same = Acting(JournalActs.ProjectIs, JournalActs.ProjectAs(switched, carryOver: true), clock);
        Assert.Equal((true, first.Key), (projects.Say(repo, carryOver: true, same).Ok, projects.For(repo, repo).Key));   // the same project: the journal it had
        Assert.Equal(JournalCode.PersonActSpent, projects.Say(repo, carryOver: true, same).Code);

        // Changed again, and this time the person says it is another project: it has the journal its files give.
        File.WriteAllText(Path.Combine(repo, ".git"), "gitdir: " + Directory.CreateDirectory(Path.Combine(temp.Path, "made-up-2")).FullName + "\n");
        File.WriteAllText(Path.Combine(temp.Path, "made-up-2", "config"), "[core]\n\tworktree = " + repo.Replace("\\", "/") + "\n");
        var third = EngineeringJournal.ProjectKey(repo, repo);
        Assert.Equal((JournalCode.ProjectMoved, first.Key, third), (projects.For(repo, repo).Code, projects.For(repo, repo).Was, projects.For(repo, repo).Now));
        Assert.True(projects.Say(repo, carryOver: false, Acting(JournalActs.ProjectIs, JournalActs.ProjectAs(third, carryOver: false), clock)).Ok);
        Assert.Equal(third, projects.For(repo, repo).Key);

        // What is remembered is this host's only while it is sealed with its key: without the seal it says nothing, and nothing is given on it.
        Assert.Equal(JournalCode.Sealed, new JournalProjects(data, null, clock).For(repo, repo).Code);   // opened without the key: neither read nor written
        var text = JsonNode.Parse(File.ReadAllText(projects.Path))!.AsObject();
        text.Remove("seal");
        File.WriteAllText(projects.Path, text.ToJsonString());
        Assert.Equal(JournalCode.Damaged, projects.For(repo, repo).Code);
        Assert.Equal(JournalCode.WrongState, projects.Say(repo, carryOver: true, Acting(JournalActs.ProjectIs, JournalActs.ProjectAs(third, carryOver: true), clock)).Code);   // what it was is not known any more
        Assert.True(projects.Say(repo, carryOver: false, Acting(JournalActs.ProjectIs, JournalActs.ProjectAs(third, carryOver: false), clock)).Ok);
        Assert.Equal(third, projects.For(repo, repo).Key);
    }

    // ---------------------------------------------------------------- 6 and 7: a lease's secret

    [Fact]
    public void A_name_held_under_another_secret_says_so_in_a_code_of_its_own_and_a_reset_by_the_person_frees_it_at_once()
    {
        using var temp = new TempFolder();
        var journal = Begun(temp, new JournalClock(T0));
        const string mine = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", theirs = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
        var held = Taken(journal.Acquire(JournalLeases.Sender, "a-worker", Ttl, theirs));

        // Nothing is wrong with the journal: the name is another's, and the answer says that and what a reset gives up.
        var no = Refused(JournalCode.OtherSecret, journal.Acquire(JournalLeases.Sender, "the-host", Ttl, mine));
        Assert.Equal("held_under_another_secret", no.Code);
        Assert.NotEqual(JournalCode.Damaged, no.Code);
        Assert.Contains("ResetLease", no.Message);
        Refused(JournalCode.OtherSecret, journal.Acquire(JournalLeases.Sender, "the-host", Ttl));

        // The person resets the name: the holding ends with it, and the host has the name at once and not when the lease runs out.
        Ok(journal.ResetLease(JournalLeases.Sender, Acting(JournalActs.ResetLease, JournalLeases.Sender)));
        Refused(JournalCode.LeaseLost, journal.Renew(held));
        Refused(JournalCode.LeaseLost, journal.Prepare(FactFixtures.PushIntent(), new JournalWrite(Under: held)));
        var host = Taken(journal.Acquire(JournalLeases.Sender, "the-host", Ttl, mine));
        Assert.True(host.Epoch > held.Epoch + 1);   // the reset has a number of its own
        Refused(JournalCode.OtherSecret, journal.Acquire(JournalLeases.Sender, "a-worker", Ttl, theirs));
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]   // 64 hexadecimal
    [InlineData("00000000111111112222222233333333444444445555555566666666777777ff", true)]   // 64 hexadecimal with nine different characters
    [InlineData("3f2504e04f8941d39a0c0305e82c3301", true)]                                   // a GUID, as 32 hexadecimal
    [InlineData("3f2504e0-4f89-41d3-9a0c-0305e82c3301", true)]                               // a GUID, as it is usually written
    [InlineData("q83vEBI0VniavN7+q83vEBI0VniavN7+q83vEBI0Vng=", true)]                       // 32 bytes in base64
    [InlineData("0123456789abcdef0123456789abcde", false)]                                   // 31 characters
    [InlineData("aaaaaaaabbbbbbbbccccccccddddddddeeeeeeeeffffffff0000000011111111", true)]
    [InlineData("aaaaaaaabbbbbbbbccccccccddddddddeeeeeeeeffffffff00000000aaaaaaaa", false)]  // seven different characters
    public void A_secret_of_enough_length_is_taken_whatever_its_alphabet(string secret, bool taken)
    {
        using var temp = new TempFolder();
        var journal = Begun(temp);
        var answer = journal.Acquire(JournalLeases.Watcher, "window-a", Ttl, secret);
        Assert.Equal((taken, taken ? null : JournalCode.Invalid), (answer.Ok, answer.Code));
        if (taken) Assert.DoesNotContain(secret, File.ReadAllText(journal.Path));
    }

    [Fact]
    public void A_runs_lease_leaves_nothing_behind_when_it_is_given_back_or_its_run_is_forgotten()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Begun(temp, clock);
        const string secret = "0123456789abcdef0123456789abcdef";
        // Run after run under a lease named for it, taken with the host's secret: before, the 201st was refused as full.
        for (var i = 0; i < JournalState.MaxLeaseNames + 50; i++)
        {
            var lease = Taken(journal.Acquire(JournalLeases.Run("run-" + i), "the-host", Ttl, secret));
            // Given back; or never given back (the host ended), and its run forgotten once the lease is seen to have run out.
            if (i % 2 == 0) Ok(journal.Release(lease));
            else
            {
                Ok(journal.ForgetRun("run-" + i));
                Assert.NotNull(journal.Read().State.Lease(lease.Name));   // while it is held it stays
                clock.Pass(Ttl + TimeSpan.FromSeconds(1));
                Ok(journal.ForgetRun("run-" + i));
            }
        }
        Assert.Empty(journal.Read().State.LeaseProofs);
        Assert.Empty(journal.Read().State.Leases);
        // The lease of a run that is forgotten while it is held stays its holder's, with what it is known by.
        var live = Taken(journal.Acquire(JournalLeases.Run("run-live"), "the-host", Ttl, secret));
        Ok(journal.ForgetRun("run-live"));
        Ok(journal.Renew(live));
        Refused(JournalCode.OtherSecret, journal.Acquire(JournalLeases.Run("run-live"), "a-worker", Ttl, "fedcba9876543210fedcba9876543210"));
        // A name that is not a run's keeps who first took it, given back or not.
        Ok(journal.Release(Taken(journal.Acquire(JournalLeases.Sender, "the-host", Ttl, secret))));
        Refused(JournalCode.OtherSecret, journal.Acquire(JournalLeases.Sender, "a-worker", Ttl, "fedcba9876543210fedcba9876543210"));
    }

    // ---------------------------------------------------------------- 8: what an operation is, and who keeps one

    [Fact]
    public void The_same_thing_is_one_operation_whatever_state_of_the_host_it_was_written_against()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));
        Ok(journal.SetSubjects(Taken(journal.Acquire(JournalLeases.Watcher, "window-a", Ttl)), Key, WatchSubjectKind.Thread, ["PRRT_thread1"]));
        var send = Sending(journal);

        // Since the eighth review the version a thing was written against is not part of what it is: with it, one more expectation, a
        // version written in other letters or a space of another kind made the same reply a second operation. A thread that was
        // resolved, opened again and is to be resolved again is the same operation until the first is forgotten (and then asks the
        // person: EngineeringJournalEighthReviewTests).
        var resolve = About(ActionOperation.ResolveThread, "operation-resolve-1", "PRRT_thread1", "version-1");
        Ok(journal.Prepare(resolve, send));
        var token = Ok(journal.Dispatching(resolve.OperationId, AtSend(send, resolve))).Token!;
        Ok(journal.Settle(resolve.OperationId, DispatchStatus.Confirmed, new RemoteReceipt(RemoteWhat.Thread, "PRRT_thread1", "version-2", T0), token: token));
        Refused(JournalCode.Conflict, journal.Prepare(resolve with { OperationId = "operation-resolve-2" }, send));
        Refused(JournalCode.Conflict, journal.Prepare(About(ActionOperation.ResolveThread, "operation-resolve-3", "PRRT_thread1", "version-3"), send));

        // "Done." twice against the same state of the thread is one reply, however its line ends and whatever blanks follow it.
        static string Digest(string words) => EngineeringJournal.ContentDigest(words);
        Assert.Equal(Digest("Done."), Digest("Done. "));
        Assert.Equal(Digest("Done."), Digest("Done.\r\n"));
        Assert.Equal(Digest("One.\nTwo."), Digest("One.  \r\nTwo.\t\n\n"));
        Assert.NotEqual(Digest("Done."), Digest("Done!"));
        Assert.NotEqual(Digest("One.\nTwo."), Digest("One. Two."));
        Assert.NotEqual(Digest(" Done."), Digest("Done."));   // what stands before the words is theirs
        Assert.Matches("^sha256:[0-9a-f]{64}$", Digest("Done."));
        var reply = About(ActionOperation.Reply, "operation-reply-1", "PRRT_thread1", "version-3") with { BodyDigest = Digest("Done.") };
        Ok(journal.Prepare(reply, send));
        Refused(JournalCode.Conflict, journal.Prepare(reply with { OperationId = "operation-reply-2", BodyDigest = Digest("Done. \r\n") }, send));
        // The same words once the thread has moved on are still that reply; other words are another.
        Refused(JournalCode.Conflict, journal.Prepare(About(ActionOperation.Reply, "operation-reply-3", "PRRT_thread1", "version-4") with { BodyDigest = Digest("Done.") }, send));
        Ok(journal.Prepare(About(ActionOperation.Reply, "operation-reply-4", "PRRT_thread1", "version-4") with { BodyDigest = Digest("Done, and tested.") }, send));
    }

    [Fact]
    public void An_operation_is_kept_under_the_senders_lease_and_one_never_given_leave_yields_after_a_while()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        var push = FactFixtures.PushIntent();
        var again = push with { OperationId = "operation-again", Authorization = new ActionAuthorization(AuthorizationKind.Grant, "grant-7"), Decisions = ["decision-2"] };

        // Kept by nobody in particular it would stand in the sender's way: it is kept under the sender's lease, and under no other.
        Refused(JournalCode.Unfenced, journal.Prepare(push));
        Refused(JournalCode.Unfenced, journal.Prepare(push, new JournalWrite(ReferenceActor.Host, "prepare-1")));
        Refused(JournalCode.Unfenced, journal.Prepare(push, new JournalWrite(Under: Taken(journal.Acquire(JournalLeases.Repairs, "window-a", Ttl)))));
        Assert.Empty(journal.Read().State.Actions);
        var send = new JournalWrite(ReferenceActor.Host, Under: Taken(journal.Acquire(JournalLeases.Sender, "window-a", TimeSpan.FromSeconds(EngineeringJournal.MaxLeaseSeconds))));
        Ok(journal.Prepare(push, send));

        // While it is fresh the same push under another id is refused; kept and never given leave for longer than the journal says, it yields.
        clock.Pass(EngineeringJournal.PreparedFor - TimeSpan.FromMinutes(1));
        Ok(journal.Renew(send.Under!));
        Assert.Equal(push.OperationId, Refused(JournalCode.Conflict, journal.Prepare(again, send)).Subject);
        clock.Pass(TimeSpan.FromMinutes(2));
        Ok(journal.Renew(send.Under!));
        Ok(journal.Prepare(again, send));
        Assert.Equal((DispatchStatus.Superseded, DispatchStatus.Prepared), (journal.Read().State.StatusOf(push.OperationId), journal.Read().State.StatusOf(again.OperationId)));
        Refused(JournalCode.WrongState, journal.Dispatching(push.OperationId, Send(journal)));   // what yielded is not sent
        // One that was given leave never yields, however long ago.
        Ok(journal.Dispatching(again.OperationId, Send(journal)));
        clock.Pass(EngineeringJournal.PreparedFor + EngineeringJournal.PreparedFor);
        Ok(journal.Renew(send.Under!));
        Refused(JournalCode.Conflict, journal.Prepare(push with { OperationId = "operation-third" }, send));
    }

    // ---------------------------------------------------------------- 10: what the person's control made

    [Fact]
    public void What_the_persons_control_made_is_spent_by_being_shown_and_stays_spent_when_the_clock_goes_back()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Begun(temp, clock);
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.Observe, "Paused by the person.", clock));

        // Shown for a change that changes nothing, it is spent all the same: before, it could be shown again and again.
        var act = Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.Observe), clock);
        var nothing = Ok(journal.SetWatchPolicy(Key, PrPolicy.Observe, act));
        Assert.True(nothing.Replayed);
        Assert.Contains(journal.Read().State.PersonActs, a => a.Id == act.Id);
        Refused(JournalCode.PersonActSpent, journal.SetWatchPolicy(Key, PrPolicy.Observe, act));

        // Used and then crowded out by many more within its two minutes, it is still spent (before: dropped after 200 by position).
        var first = Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.RepairLocally), clock);
        Ok(journal.SetWatchPolicy(Key, PrPolicy.RepairLocally, first));
        for (var i = 0; i < JournalState.MaxPersonActs + 20; i++)
            Ok(journal.SetWatchPolicy(Key, i % 2 == 0 ? PrPolicy.Observe : PrPolicy.RepairLocally, Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, i % 2 == 0 ? PrPolicy.Observe : PrPolicy.RepairLocally), clock)));
        Refused(JournalCode.PersonActSpent, journal.SetWatchPolicy(Key, PrPolicy.RepairLocally, first));

        // The clock is set back an hour. What ran out stays run out, and what was used stays used.
        var old = Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.PublishRepairs), clock);
        clock.Pass(TimeSpan.FromMinutes(5));
        Refused(JournalCode.PersonActSpent, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, old));
        var last = Acting(JournalActs.WatchPolicy, JournalActs.PolicyOf(Key, PrPolicy.Observe), clock);
        Ok(journal.SetWatchPolicy(Key, PrPolicy.Observe, last));
        clock.Pass(TimeSpan.FromHours(-1));
        Refused(JournalCode.PersonActSpent, journal.SetWatchPolicy(Key, PrPolicy.PublishRepairs, old));
        Refused(JournalCode.PersonActSpent, journal.SetWatchPolicy(Key, PrPolicy.Observe, last));
        Assert.Equal(PrPolicy.Observe, journal.Read().State.Watch(Key)!.Policy);
        Assert.NotNull(journal.Read().State.PersonHigh);
        Assert.InRange(journal.Read().State.PersonActs.Count, 1, 4 * JournalState.MaxPersonActs);
    }

    // ---------------------------------------------------------------- 11: what is a secret and what is not

    public static TheoryData<string> Ordinary() => new(
    [
        "Stopped: the head moved to 3f1964b0c4e1393c081a20fb70a98f6776599aa1.", "Stopped: the head moved to 3f1964b.", "Evidence sha256:" + new string('a', 64) + " did not match.",
        "Paused while feature/LT-244-P56-01-restart-safe-journal-fourth-round is rebased.", "See https://github.com/MyOrg/my-long-repository-name/pull/1234#issuecomment-99887766",
        "See https://github.com/o/r/pulls?q=is:open+author:me", "The token: expired yesterday, sign in again.", "CI pass: 12/12 checks.", "Authorization: lost for this repository.",
        "secret: scanning alert on the pull request", "GET /repos/o/r returned 404.", "The token refresh failed with 401.", "Config key: maxRetries was changed.",
        "auth: github-app installation 1234", "The password reset2024 flow test failed.", "pass 12of12 checks", "Commit signature: verified by GitHub.", "sig: good1", "secret=scanning",
        "Workflow .github/workflows/build-and-test-windows-x64-release.yml failed.", "Thread PRRT_kwDOExample12345678abcdefghij was resolved.",
        "Node MDExOlB1bGxSZXF1ZXN0UmV2aWV3VGhyZWFkMTIzNDU2Nzg5 was read.", "check build (ubuntu-latest, net10.0, Release) failed", "W/\"5d41402abc4b2a76b9719d911017c592\"",
        "request 123e4567-e89b-12d3-a456-426614174000 timed out", "bearer notification", "basic Checks12 passed", "ran pwd in repo2go",
        // From the review of what a host said, quoted: a value that is a name in a program, a word of a language, or a word in a sentence.
        "auth: oauth2 is fine here", "set token = request.token before the call", "secret=None is the default", "token=null", "password: true", "key commit 1a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4d",
        "BookingIntervalOverlapValidatorFactoryProvider2Tests", "The test BookingIntervalOverlapValidatorFactoryProvider2Tests.Overlapping_intervals_are_refused failed.",
        "token = self.settings.token", "secret: os.environ.get() is read at start",
    ]);

    public static TheoryData<string> Secrets() => new(
    [
        "The password is hunter2 for the test account.", "Post to https://hooks.slack.com/services/T00000000/B00000000/XXXXXXXXXXXXXXXXXXXXXXXX", "sk_live_51H8abcDEFghiJKLmnoPQR",
        "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", "AKIAIOSFODNN7EXAMPLE", "MIIEvQIBADANBgkqhkiG9w0BAQEFAASC", "redis://:hunter2hunter2@cache.internal:6379",
        "key 0123456789abcdef0123456789abcdef", "key " + new string('a', 15) + "0123456789abcdef", "ya29.a0AfH6SMBx-abcdefghij", "ghp_abcdefghijklmnopqrstuvwxyzABCDEFGHIJ",
        "github_pat_11ABCDEFG0abcdefghijkl_mnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijkl", "ghs_abcdefghijklmnopqrstuvwxyzABCDEFGHIJ", "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.abcdefghijklmnop",
        "sk-proj-abcdefghijklmnopqrstuvwxyz0123456789ABCD", "sk-ant-api03-abcdefghijklmnopqrstuvwxyz0123456789ABCD", "npm_abcdefghijklmnopqrstuvwxyzABCDEFGHIJ", "Authorization: Basic dXNlcjpwYXNzd29yZA==",
        "https://x-access-token:ghs_short@github.com/o/r.git", "https://bob:hunter2@example.com/x", "jbswy3dpehpk3pxpjbswy3dpehpk3pxpjbswy3dp", "password=correcthorsebatterystaple", "pwd: Summer2024!",
        "https://discord.com/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789abcdef", "glpat-abcdefghij1234567890",
        "sid AC0123456789abcdef0123456789abcdef", "Server=db;User Id=sa;Password=Passw0rd!;", "DefaultEndpointsProtocol=https;AccountName=x;AccountKey=abcd1234abcd1234abcd1234==",
        "use pass hunter2 to sign in", "token=abcd1234efgh", "secret=Nonesuch42x", "auth: Xy7kQ2pLm9", "the password is refreshed2x",
    ]);

    [Theory]
    [MemberData(nameof(Ordinary))]
    public void Ordinary_words_and_a_hosts_own_ids_are_not_taken_for_a_secret(string text) => Assert.Null(JournalSecrets.Kind(text, words: true));

    [Fact]
    public void A_key_blocks_first_line_in_a_sentence_is_a_mention_and_a_block_never_takes_the_rest_of_the_text()
    {
        const string body = "MIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7VJTUt9Us8cKj";
        // Mentioned: no credential, and nothing to take out.
        foreach (var mention in new[]
                 {
                     "The file has to start with -----BEGIN CERTIFICATE----- or the parser refuses it.", "Check for `-----BEGIN CERTIFICATE-----` first, and for `-----END CERTIFICATE-----` last.",
                     "It looks for -----BEGIN RSA PRIVATE KEY----- and -----END RSA PRIVATE KEY----- in the output.", "-----BEGIN CERTIFICATE----- is what a PEM file starts with.\nThe next line is the body.",
                 })
        {
            Assert.Null(JournalSecrets.Kind(mention, words: true));
            Assert.Empty(JournalSecrets.Armoured(mention));
        }
        // A block: alone on its lines, through its own END; and one that someone joined up on a line.
        // (A private key's: since the eighth review a certificate's block, which anyone may read, is none. See EngineeringJournalEighthReviewTests.)
        var block = "See:\n-----BEGIN EC PRIVATE KEY-----\n" + body + "\n-----END EC PRIVATE KEY-----\nThat is all of it.\nAnd this is prose that stays.";
        var span = Assert.Single(JournalSecrets.Armoured(block));
        Assert.Equal("-----BEGIN EC PRIVATE KEY-----\n" + body + "\n-----END EC PRIVATE KEY-----", block.Substring(span.Start, span.Length));
        Assert.Empty(JournalSecrets.Armoured(block.Replace("EC PRIVATE KEY", "CERTIFICATE")));
        Assert.Equal(SecretKind.Issued, JournalSecrets.Kind(block));
        var joined = "key: -----BEGIN PRIVATE KEY-----" + body + "-----END PRIVATE KEY----- (from the log)";
        span = Assert.Single(JournalSecrets.Armoured(joined));
        Assert.Equal("-----BEGIN PRIVATE KEY-----" + body + "-----END PRIVATE KEY-----", joined.Substring(span.Start, span.Length));
        Assert.Equal(SecretKind.Issued, JournalSecrets.Kind(joined));
        // The END of another block is not this one's; and with Windows line ends it is the same block.
        var crossed = "-----BEGIN RSA PRIVATE KEY-----\n" + body + "\nThe reviewer then wrote a sentence.\n-----END CERTIFICATE-----\nMore prose.";
        span = Assert.Single(JournalSecrets.Armoured(crossed));
        Assert.Equal("-----BEGIN RSA PRIVATE KEY-----\n" + body, crossed.Substring(span.Start, span.Length));
        var windows = block.Replace("\n", "\r\n");
        span = Assert.Single(JournalSecrets.Armoured(windows));
        Assert.Equal("-----BEGIN EC PRIVATE KEY-----\r\n" + body + "\r\n-----END EC PRIVATE KEY-----", windows.Substring(span.Start, span.Length));
        // A first line alone on its line is still a key's first line, with or without what follows; and a body by itself is seen in free words.
        Assert.Equal(SecretKind.Issued, JournalSecrets.Kind("-----BEGIN OPENSSH PRIVATE KEY-----"));
        Assert.Equal(SecretKind.Issued, JournalSecrets.Kind("Here:\n-----BEGIN RSA PRIVATE KEY-----\n" + body));
        Assert.NotNull(JournalSecrets.Kind("b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQ", words: true));
    }

    [Fact]
    public void Whether_a_file_is_this_accounts_alone_is_looked_at_and_nothing_is_changed_by_looking()
    {
        using var temp = new TempFolder();
        var files = new ElsewhereFiles();
        // In a folder as it comes (on Windows: with the access of the folder above, which names others; elsewhere: made readable by others).
        var open = Path.Combine(temp.Path, "open.key");
        File.WriteAllText(open, "not a key");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(open, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        Assert.False(files.OwnAlone(open));
        Assert.False(files.OwnAlone(open));   // looked at twice: still as it was, nothing tightened by asking
        Assert.False(files.OwnAlone(Path.Combine(temp.Path, "not-there.key")));
        // In a folder made for this account alone.
        var mine = Path.Combine(temp.Path, "mine");
        files.MakeFolder(mine);
        var closed = Path.Combine(mine, "closed.key");
        File.WriteAllText(closed, "not a key");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.True(files.OwnAlone(closed));
    }

    [Fact]
    public void What_the_watch_itself_says_of_a_credential_is_kept()
    {
        foreach (var why in new[] { "credentialRejected", "noCredential" })
            Assert.Null(JournalSecrets.Kind(LlamaTree.Git.GitHub.PullRequestWatch.KeptWhy(why, DateTimeOffset.UtcNow), words: true));
    }

    [Theory]
    [MemberData(nameof(Secrets))]
    public void These_are_taken_for_a_secret_in_free_words(string text) => Assert.NotNull(JournalSecrets.Kind(text, words: true));

    [Fact]
    public void A_hosts_own_ids_and_cursors_are_kept_as_a_cursors_value_and_a_key_is_not()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var cursor = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("cursor:v2:" + new string('9', 12) + ":2026-12-30T10:11:12Z"));   // a page's cursor, as GraphQL gives it
        Assert.True(cursor.Length >= 40);
        var n = 0;
        // (And one as GitHub packs them: the word "cursor", a version, and then bytes that are no text.)
        var packed = Convert.ToBase64String([.. "cursor:v2:"u8, 0x92, 0xB9, .. "2026-12-30T10:11:12+00:00"u8, 0xCE, 0x00, 0x10, 0x83, 0x10, 0xFF, 0x7F]);
        Assert.True(packed.Length >= 40);
        foreach (var value in new[] { cursor, packed, "MDExOlB1bGxSZXF1ZXN0UmV2aWV3VGhyZWFkMTIzNDU2Nzg5", "MDE3OlB1bGxSZXF1ZXN0UmV2aWV3Q29tbWVudDEyMzQ1Njc4OTAxMjM0NTY3ODk=", "PRRT_kwDOExample12345678abcdefghij", "W/\"5d41402abc4b2a76b9719d911017c592\"" })
            Ok(journal.Cursor("page-" + n++, 1, value, Any(journal)));
        Refused(JournalCode.Sensitive, journal.Cursor("page-x", 1, "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", Any(journal)));
        Refused(JournalCode.Sensitive, journal.Cursor("page-x", 1, "sk_live_51H8abcDEFghiJKLmnoPQR", Any(journal)));
    }

    // ---------------------------------------------------------------- 13: smaller things

    [Fact]
    public void A_cursor_needs_a_lease_and_a_count_is_written_while_the_person_has_the_watch_paused()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        // Under no lease, by nobody: refused, however many are asked for (before: 1996 of them, then the list was full for everyone).
        Refused(JournalCode.Unfenced, journal.Cursor("stray", 1, "value"));
        Refused(JournalCode.Unfenced, journal.Cursor("stray", 1, "value", new JournalWrite(ReferenceActor.Host, "request-1")));
        Refused(JournalCode.Unfenced, journal.Cursor("stray", 1, "value", new JournalWrite(ReferenceActor.Host, Watch: Key)));
        Assert.Null(journal.Read().State.Cursor("stray"));
        Ok(journal.Cursor("stray", 1, "value", AsPerson(JournalActs.Cursor, "stray")));   // the person needs none

        // A reading's cursor is refused while the person has the watch paused; what was spent before the pause is still counted.
        // (Since the eighth review the count is the watch's own one, by its name and its form: "a count" was the caller's word, and any
        // cursor of any name went through a pause on it.)
        var (reader, budget) = (Reader(journal), EngineeringJournal.CounterName(Key));
        Ok(journal.Cursor(budget, 1, "v2 40 0 - -", reader, count: true));
        Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Paused by the person."));
        Refused(JournalCode.PausedByPerson, journal.Cursor("page", 1, "first", reader));
        Refused(JournalCode.PausedByPerson, journal.Cursor(budget, 2, "v2 62 0 - -", reader));
        Ok(journal.Cursor(budget, 2, "v2 62 0 - -", reader, count: true));
        Assert.Equal("v2 62 0 - -", journal.Read().State.Cursor(budget)!.Value);
        Ok(Set(journal, Link, WatchState.Stopped, PrPolicy.PublishRepairs, "Not this one."));
        Ok(journal.Cursor(budget, 3, "v2 63 0 - -", reader, count: true));
        // A count is still only the reader's, and nothing is counted for a watch the person forgot.
        Refused(JournalCode.Unfenced, journal.Cursor(budget, 4, "v2 64 0 - -", new JournalWrite(ReferenceActor.Host, Watch: Key), count: true));
        Ok(journal.EndWatch(Key, "Not needed any more.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        Refused(JournalCode.ForgottenByPerson, journal.Cursor(budget, 4, "v2 64 0 - -", reader, count: true));
    }

    [Fact]
    public void A_folder_for_the_notes_that_was_there_already_is_made_this_accounts_alone()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var temp = new TempFolder();
        // Made beforehand by someone else's hand, taking its access from the folder above.
        var seen = Directory.CreateDirectory(Path.Combine(temp.Path, "apart", "seen")).FullName;
        Assert.False(new DirectoryInfo(seen).GetAccessControl().AreAccessRulesProtected);
        var journal = new EngineeringJournal(temp.Path, Project, files: new ElsewhereFiles(), seenFolder: seen);
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown)));

        var acl = new DirectoryInfo(seen).GetAccessControl();
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var rules = acl.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
        Assert.True(acl.AreAccessRulesProtected);
        Assert.NotEmpty(rules);
        Assert.All(rules, r => Assert.Equal((me, System.Security.AccessControl.AccessControlType.Allow), (r.IdentityReference, r.AccessControlType)));
        Assert.True(File.Exists(Path.Combine(seen, Project + ".json")));
    }

    // ---------------------------------------------------------------- the lead's addition: a pause of a watch never kept

    [Fact]
    public void A_pause_by_the_person_of_a_watch_the_journal_has_nothing_of_keeps_it_as_paused_when_its_link_is_given()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        JournalPerson To(string state) => Acting(JournalActs.SetState, JournalActs.StateOf(Key, state));

        // Without the link there is nothing to keep it from, and a resume of a watch never kept keeps none either way.
        Refused(JournalCode.Unknown, journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", To(WatchState.Paused)));
        Refused(JournalCode.Unknown, journal.SetWatchState(Key, WatchState.Watching, null, To(WatchState.Watching), of: Link));
        Assert.Null(journal.Read().State.Watch(Key));
        // The link has to be whole, and the one the act names.
        Refused(JournalCode.Invalid, journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", To(WatchState.Paused), of: Other));
        Refused(JournalCode.Invalid, journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", To(WatchState.Paused), of: Link with { HeadRef = "fix" }));
        Refused(JournalCode.PersonOnly, journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", null!, of: Link));

        // With it, the pause is kept: paused by the person, allowed to do the least there is, for every window and after a restart.
        Ok(journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", To(WatchState.Paused), of: Link));
        var kept = Open(temp).Read().State.Watch(Key)!;
        Assert.Equal((WatchState.Paused, PrPolicy.Observe, ReferenceActor.Person, "Paused by the person."), (kept.State, kept.Policy, kept.By, kept.Why));
        Assert.Equal(Link.Fingerprint, kept.Link.Fingerprint);
        Refused(JournalCode.PausedByPerson, journal.Watch(Link, WatchState.Watching, PrPolicy.PublishRepairs));   // a window that thinks it is watching does not undo it
        Refused(JournalCode.PausedByPerson, journal.Renew(Reader(journal).Under!, Key));
        // From here it is a kept watch like any other: resumed by its link and the state alone, the policy as kept.
        Ok(journal.SetWatchState(Key, WatchState.Watching, null, To(WatchState.Watching)));
        Assert.Equal((WatchState.Watching, PrPolicy.Observe), (journal.Read().State.Watch(Key)!.State, journal.Read().State.Watch(Key)!.Policy));

        // One the person forgot is not kept again by a pause.
        Ok(journal.EndWatch(Key, "Not needed any more.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        Assert.False(journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", To(WatchState.Paused), of: Link).Ok);
        Assert.Null(journal.Read().State.Watch(Key));
    }
}
