using System.Diagnostics;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>
/// The journal a project keeps of what it watches, what it means to do and what it was answered
/// (<see cref="EngineeringJournal"/>): one file, replaced whole, that two windows and two processes change in turn;
/// a change made on an earlier revision, under a lease that was lost, or under a request id used before for
/// something else is refused; a file a newer LlamaTree wrote is left exactly as it is; one that was cut short costs
/// nothing but the last change, which is then marked as not known; and nothing in the shape of a credential is kept.
/// </summary>
public class EngineeringJournalTests
{
    // The journal as these tests work in it: begun by the person, and with the lease of Any taken (see Journals.Opened).
    private static EngineeringJournal Open(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null) => Opened(temp, clock, files, wait);

    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    private static JournalLease Taken(JournalAnswer answer) => Ok(answer).Lease!;

    // ---------------------------------------------------------------- kept, and read again

    [Fact]
    public void The_journal_comes_back_as_it_was_kept()
    {
        using var temp = new TempFolder();
        var journal = Unbegun(temp, new JournalClock(T0));
        Assert.Equal((0L, (string?)null), (journal.Read().State.Revision, journal.Read().Problem));   // no file yet: nothing, and no error
        Assert.False(Directory.Exists(journal.Folder));                                        // and reading made none
        journal = Open(temp, new JournalClock(T0));   // the person has said it begins here (since the sixth review nothing is kept as watching or to send before that)

        var (link, repair, push) = (FactFixtures.Link(), FactFixtures.Intent(), FactFixtures.PushIntent());
        Ok(journal.Watch(link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.Cursor("checks:pr12", 3, "W/\"0815\"", Any(journal)));
        Assert.Equal(repair.IntentId, Ok(journal.Reserve(repair)).Subject);
        Assert.Equal(push.OperationId, Ok(journal.Prepare(push, Sender(journal))).Subject);

        var state = Open(temp).Read().State;   // another window, or LlamaTree started again
        Assert.Equal(Base + 5, state.Revision);   // the watch, the cursor, the repair, the sender's lease and the push
        Assert.Equal((WatchState.Watching, PrPolicy.Observe, link.Fingerprint), (state.Watch(link.Fingerprint)!.State, state.Watch(link.Fingerprint)!.Policy, state.Watches.Single().Link.Fingerprint));
        Assert.Equal((3L, "W/\"0815\""), (state.Cursor("checks:pr12")!.Sequence, state.Cursor("checks:pr12")!.Value));
        Assert.Equal(repair.Fingerprint, state.Repair(repair.IntentId)!.Fingerprint);
        Assert.Equal(push.Fingerprint, state.Action(push.OperationId)!.Fingerprint);

        // One file of its own project under the profile's folder, which says what it is and which version, with the copy before it beside it.
        var file = JsonNode.Parse(File.ReadAllText(journal.Path))!.AsObject();
        Assert.Equal((EngineeringJournal.Version, JournalState.Kind, Base + 5), ((int)file["schema"]!, (string)file["journal"]!, (long)file["revision"]!));
        Assert.Equal(Path.Combine(temp.Path, EngineeringJournal.FolderName, Project, EngineeringJournal.FileName), journal.Path);
        Assert.Equal(Base + 4, FactFixtures.Whole(JournalState.Read(File.ReadAllText(journal.Path + ".bak"))).Revision);
        Assert.False(File.Exists(journal.Path + ".tmp"));
        // The run format, the record's format and the rules number are their own, and none of them is the journal's.
        // (The journal's is 2 since the fourth review: its file may be sealed with the host's key, which a reader of version 1 would take for damage.)
        Assert.Equal((4, 4, 24, 2), (EngineeringRun.CurrentSchema, EngineeringRecord.Format, OriginRules.PolicyVersion, EngineeringJournal.Version));
    }

    [Fact]
    public void A_project_is_one_journal_however_its_folder_is_spelled()
    {
        using var temp = new TempFolder();
        var repo = Path.Combine(temp.Path, "Repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));   // a key is given for a repository's main checkout and what is shown to be of it, and for no other folder (since the fourth review)
        var key = EngineeringJournal.ProjectKey(repo, repo);

        Assert.Matches("^[a-f0-9]{24}$", key);
        Assert.Equal(key, EngineeringJournal.ProjectKey(repo + Path.DirectorySeparatorChar, repo));
        Assert.Equal(key, EngineeringJournal.ProjectKey(Path.Combine(repo, "sub", ".."), repo));
        if (OperatingSystem.IsWindows()) Assert.Equal(key, EngineeringJournal.ProjectKey(repo.ToUpperInvariant(), repo));
        Assert.NotEqual(key, EngineeringJournal.ProjectKey(Directory.CreateDirectory(Path.Combine(temp.Path, "Other", ".git")).Parent!.FullName, Path.Combine(temp.Path, "Other")));   // (a folder that isn't there has no journal at all, since the second review)
        // The key names a folder under the profile's own, and nothing of the repository's path is in it.
        Assert.DoesNotContain("Repo", key, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- one revision at a time

    [Fact]
    public void Every_change_is_one_revision_and_one_made_on_an_earlier_revision_is_refused()
    {
        using var temp = new TempFolder();
        var (mine, theirs) = (Open(temp), Open(temp));   // two windows
        Assert.Equal(Base + 1, Ok(mine.Cursor("a", 1, "one", Any(mine))).Revision);
        var read = theirs.Read().State.Revision;

        Assert.Equal(Base + 2, Ok(mine.Cursor("a", 2, "two", new JournalWrite(Expected: Base + 1, Under: Any(mine).Under))).Revision);
        // The other window decided on revision 1, which is no longer what is kept.
        var stale = Refused(JournalCode.StaleRevision, theirs.Cursor("a", 5, "theirs", new JournalWrite(Expected: read, Under: Any(theirs).Under)));
        Assert.Equal(Base + 2, stale.Revision);
        Assert.Equal((2L, "two"), (mine.Read().State.Cursor("a")!.Sequence, mine.Read().State.Cursor("a")!.Value));
        // Read again, it is taken.
        Assert.Equal(Base + 3, Ok(theirs.Cursor("a", 5, "theirs", new JournalWrite(Expected: theirs.Read().State.Revision, Under: Any(theirs).Under))).Revision);
    }

    [Fact]
    public void A_reading_that_arrives_after_a_later_one_never_replaces_it()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 7, "seventh", Any(journal)));

        Refused(JournalCode.Late, journal.Cursor("page", 6, "sixth", Any(journal)));
        Refused(JournalCode.Late, journal.Cursor("page", 7, "another seventh", Any(journal)));
        Assert.True(Ok(journal.Cursor("page", 7, "seventh", Any(journal))).Replayed);   // the very same reading again is nothing new
        Assert.Equal((Base + 1, "seventh"), (journal.Read().State.Revision, journal.Read().State.Cursor("page")!.Value));
    }

    [Fact]
    public void The_same_request_sent_again_changes_nothing_and_the_same_id_with_other_contents_is_refused()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var asked = new JournalWrite("host", "request-1", Under: Any(journal).Under);
        var first = Ok(journal.Cursor("page", 1, "first", asked));

        // The answer was lost on the way and the request sent again, also from another window: the same answer, and nothing changed.
        var again = Ok(Open(temp).Cursor("page", 1, "first", asked));
        Assert.True(again.Replayed);
        Assert.Equal((first.Revision, first.Subject), (again.Revision, again.Subject));
        Assert.Equal(Base + 1, journal.Read().State.Revision);

        // The same id for something else is refused, whatever it asks.
        Refused(JournalCode.RequestReused, journal.Cursor("page", 2, "second", asked));
        Refused(JournalCode.RequestReused, journal.Cursor("other", 1, "first", asked));
        Refused(JournalCode.RequestReused, journal.Reserve(FactFixtures.Intent(), asked));
        Assert.Equal(Base + 1, journal.Read().State.Revision);
        Assert.Null(journal.Read().State.Repair(FactFixtures.Intent().IntentId));

        // Someone else's request with the same id is their own.
        Assert.False(Ok(journal.Cursor("page", 2, "second", AsPerson(JournalActs.Cursor, "page", requestId: "request-1"))).Replayed);
        // What was asked is kept as a digest: the journal doesn't hold the request's own words a second time.
        var receipt = journal.Read().State.Receipts[0];
        Assert.Equal(("host", "request-1"), (receipt.Actor, receipt.RequestId));
        Assert.StartsWith("sha256:", receipt.Body);
    }

    // ---------------------------------------------------------------- two windows, two processes

    [Fact]
    public async Task Two_windows_changing_the_journal_at_once_are_answered_in_turn_and_lose_nothing()
    {
        using var temp = new TempFolder();
        // Two windows of this process, and one as another process has the files: only the lock on the file itself between them.
        var windows = new[] { Open(temp), Open(temp), Open(temp, files: new OtherProcessFiles()) };

        var answers = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(() => windows[i % 3].Cursor("cursor-" + i, 1, "value-" + i, Any(windows[0])))));

        Assert.All(answers, a => Ok(a));
        Assert.Equal(Enumerable.Range(1, 40).Select(i => Base + i), answers.Select(a => a.Revision).Order());   // each its own revision, none twice
        var state = Open(temp).Read().State;
        Assert.Equal((Base + 40, 40), (state.Revision, state.Cursors.Count));
    }

    [Fact]
    public async Task Two_windows_reserving_the_same_repair_have_one_child_between_them()
    {
        using var temp = new TempFolder();
        var windows = new[] { Open(temp), Open(temp) };
        // The same failure, read by each window and by each again: every reading makes up an intent and a child of its own.
        var delivered = Enumerable.Range(0, 12).Select(i => FactFixtures.Intent() with { IntentId = "intent-" + i, ChildRunId = "child-" + i, Reservations = ["reservation-" + i] }).ToList();
        Assert.Single(delivered.Select(d => d.Request).Distinct());

        var answers = await Task.WhenAll(delivered.Select((d, i) => Task.Run(() => windows[i % 2].Reserve(d))));

        Assert.All(answers, a => Ok(a));
        var kept = Assert.Single(Open(temp).Read().State.Repairs);
        Assert.Single(answers, a => !a.Replayed);
        Assert.All(answers, a => Assert.Equal(kept.IntentId, a.Subject));   // every window is told which one holds
        Assert.Equal(Base + 1, Open(temp).Read().State.Revision);
    }

    [Fact]
    public async Task Only_one_of_many_is_told_to_send_an_action()
    {
        using var temp = new TempFolder();
        var push = FactFixtures.PushIntent() with { Authorization = new(AuthorizationKind.Grant, "grant-for-automatic-send") };
        Ok(Open(temp).Prepare(push, Sender(Open(temp))));
        var windows = new[] { Open(temp), Open(temp, files: new OtherProcessFiles()) };

        var how = Send(windows[0]) with { Actor = "host", RequestId = "send-1" };
        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Task.Run(() => windows[i % 2].Dispatching(push.OperationId, how))));

        // Being told once is the only leave there is to send: a second asking, even the same request again, is never answered "go on".
        Assert.Single(answers, a => a.Ok);
        Assert.All(answers.Where(a => !a.Ok), a => Refused(JournalCode.WrongState, a));
        Assert.Equal(DispatchStatus.Dispatched, Open(temp).Read().State.Action(push.OperationId)!.Status);
    }

    [Fact]
    public void Another_process_that_has_the_journal_makes_this_one_wait_and_then_say_so()
    {
        // Two stores with locks of their own on one folder, as two processes have: nothing of this process's keeps the second out, only the file's lock.
        using var temp = new TempFolder();
        var journal = Open(temp, wait: TimeSpan.FromMilliseconds(300));
        Ok(journal.Cursor("page", 1, "first", Any(journal)));

        using (new OtherProcessFiles().Lock(Path.Combine(journal.Folder, EngineeringJournal.LockName)) ?? throw new InvalidOperationException("The lock was not free."))
        {
            var waited = Stopwatch.StartNew();
            Refused(JournalCode.Busy, journal.Cursor("page", 2, "second", Any(journal)));
            Assert.InRange(waited.ElapsedMilliseconds, 250, 10_000);
            // What is kept can still be read: a file is replaced whole, so a reader has the one before or the one after.
            Assert.Equal((Base + 1, "first"), (journal.Read().State.Revision, journal.Read().State.Cursor("page")!.Value));
        }

        Assert.Equal(Base + 2, Ok(journal.Cursor("page", 2, "second", Any(journal))).Revision);
        Assert.Equal(Base + 3, Ok(Open(temp, files: new OtherProcessFiles()).Cursor("page", 3, "third", Any(journal))).Revision);
    }

    // A real second process, on Windows, where one can be had with nothing installed. Elsewhere the lock is the
    // advisory one .NET takes, which the test above tries between two stores that share nothing else; there this is
    // reported as not run.
    [WindowsFact]
    public void A_second_process_that_has_the_journal_keeps_this_one_out_until_it_ends()
    {
        using var temp = new TempFolder();
        var journal = Open(temp, wait: TimeSpan.FromMilliseconds(300));
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        var lockFile = Path.Combine(journal.Folder, EngineeringJournal.LockName);

        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", "$f = [IO.File]::Open($env:LT_LOCK, 'OpenOrCreate', 'ReadWrite', 'None'); [Console]::Out.WriteLine('held'); [Console]::In.ReadLine() | Out-Null" }) psi.ArgumentList.Add(a);
        psi.Environment["LT_LOCK"] = lockFile;
        using var other = Process.Start(psi)!;
        try
        {
            Assert.Equal("held", other.StandardOutput.ReadLine());
            Refused(JournalCode.Busy, journal.Cursor("page", 2, "second", Any(journal)));
            Assert.Equal(Base + 1, journal.Read().State.Revision);
        }
        finally
        {
            // It ends without giving anything back, as a process that crashed does: the system lets the lock go.
            other.Kill(entireProcessTree: true);
            other.WaitForExit();
        }
        Assert.Equal(Base + 2, Ok(Open(temp, wait: TimeSpan.FromSeconds(10)).Cursor("page", 2, "second", Any(journal))).Revision);
    }

    // ---------------------------------------------------------------- leases

    [Fact]
    public void A_lease_is_its_holders_until_it_gives_it_back_or_stops_renewing_it()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (a, b) = (Begun(temp, clock), Begun(temp, clock));

        var mine = Taken(a.Acquire("watch", "window-a", Ttl));
        Assert.Equal(("watch", "window-a", 1L), (mine.Name, mine.Holder, mine.Epoch));
        var held = Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));
        Assert.Contains("window-a", held.Message);
        Assert.Equal(2, Taken(b.Acquire("other", "window-b", Ttl)).Epoch);   // another lease is another matter, and no two holdings share a number

        // Renewed in time, it stays its holder's however long that goes on.
        for (var i = 0; i < 5; i++)
        {
            clock.Pass(TimeSpan.FromSeconds(20));
            mine = Taken(a.Renew(mine));
            Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));
        }
        Assert.Equal(1, mine.Epoch);

        // Given back, it is free at once, and the next holding has a number of its own.
        Ok(a.Release(mine));
        var theirs = Taken(b.Acquire("watch", "window-b", Ttl));
        Assert.Equal(3, theirs.Epoch);

        // Not renewed for its whole length, it is anyone's who watched it that long.
        Refused(JournalCode.LeaseHeld, a.Acquire("watch", "window-a", Ttl));
        clock.Pass(Ttl);
        Assert.Equal(4, Taken(a.Acquire("watch", "window-a", Ttl)).Epoch);
    }

    [Fact]
    public void A_holder_that_lost_its_lease_can_neither_give_it_back_nor_write_over_the_one_that_has_it()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (stale, current) = (Open(temp, clock), Open(temp, clock));
        var old = Taken(stale.Acquire("watch", "worker-1", Ttl));
        Ok(stale.Cursor("page", 1, "first", new JournalWrite(Under: old)));

        // The first worker stalls past its time, and a second, which watched it all that time, takes the lease.
        Refused(JournalCode.LeaseHeld, current.Acquire("watch", "worker-2", Ttl));
        clock.Pass(Ttl + TimeSpan.FromSeconds(1));
        var taken = Taken(current.Acquire("watch", "worker-2", Ttl));
        Ok(current.Cursor("page", 2, "second", new JournalWrite(Under: taken)));

        // The first wakes up. Nothing it does under the lease it had is taken, and the lease is still the second's.
        Refused(JournalCode.LeaseLost, stale.Renew(old));
        Refused(JournalCode.LeaseLost, stale.Release(old));
        Refused(JournalCode.LeaseLost, stale.Cursor("page", 3, "from the stale worker", new JournalWrite(Under: old)));
        Refused(JournalCode.LeaseLost, stale.Reserve(FactFixtures.Intent(), new JournalWrite(Under: old)));
        // Nor with a lease it makes up: the number of someone else's holding with its own name.
        Refused(JournalCode.LeaseLost, stale.Release(old with { Epoch = taken.Epoch }));
        Refused(JournalCode.LeaseLost, stale.Cursor("page", 3, "forged", new JournalWrite(Under: old with { Epoch = taken.Epoch })));

        var state = current.Read().State;
        Assert.Equal(("worker-2", taken.Epoch), (state.Lease("watch")!.Holder, state.Lease("watch")!.Epoch));
        Assert.Equal("second", state.Cursor("page")!.Value);
        Assert.Empty(state.Repairs);
        Ok(current.Renew(taken));
        Ok(current.Release(taken));
        // Given back, it is nobody's: the one that gave it back writes nothing more under it either.
        Refused(JournalCode.LeaseLost, current.Cursor("page", 4, "after giving it back", new JournalWrite(Under: taken)));
    }

    [Fact]
    public void A_clock_set_backwards_neither_frees_a_lease_early_nor_holds_it_for_ever()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (a, b) = (Open(temp, clock), Open(temp, clock));
        var mine = Taken(a.Acquire("watch", "window-a", Ttl));

        // Someone sets the clock back a day. By the time of day the lease now ends a day and thirty seconds from now.
        clock.Set(T0.AddDays(-1));
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));
        clock.Pass(TimeSpan.FromSeconds(20));
        mine = Taken(a.Renew(mine));   // its holder is alive, and keeps it
        clock.Pass(TimeSpan.FromSeconds(20));
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));

        // The holder goes quiet. Thirty seconds after it was last seen alive, by the count of time passed and whatever the time of day says, the lease is free.
        clock.Pass(TimeSpan.FromSeconds(29));
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));
        clock.Pass(TimeSpan.FromSeconds(1));
        var theirs = Taken(b.Acquire("watch", "window-b", Ttl));
        Assert.True(theirs.Epoch > mine.Epoch);
        Refused(JournalCode.LeaseLost, a.Renew(mine));

        // Set back again, with the new holder quiet from the start: the time of day would have the lease last another day.
        clock.Set(T0.AddDays(-2));
        Refused(JournalCode.LeaseHeld, a.Acquire("watch", "window-a", Ttl));
        clock.Pass(TimeSpan.FromSeconds(29));
        Refused(JournalCode.LeaseHeld, a.Acquire("watch", "window-a", Ttl));
        clock.Pass(TimeSpan.FromSeconds(1));
        Taken(a.Acquire("watch", "window-a", Ttl));   // whoever watched it for its whole length and saw no sign of life takes it
        Refused(JournalCode.LeaseLost, b.Release(theirs));
    }

    [Fact]
    public void A_clock_set_forwards_takes_no_lease_from_a_holder_that_was_just_seen_to_renew_it()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (a, b) = (Open(temp, clock), Open(temp, clock));
        var mine = Taken(a.Acquire("watch", "window-a", Ttl));
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));   // the second window has seen it
        clock.Pass(TimeSpan.FromSeconds(10));
        mine = Taken(a.Renew(mine));
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));   // and has seen it renewed

        // The clock jumps a week ahead. Ten seconds ago its holder renewed it: by the time passed, it is not due.
        clock.Set(clock.Wall.AddDays(7));
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));
        // Nor for a window that opens only now and never saw the lease: the time of day, a week on, is all it has, and it is not gone by.
        var unseen = Open(temp, clock);
        Refused(JournalCode.LeaseHeld, unseen.Acquire("watch", "window-c", Ttl));
        mine = Taken(a.Renew(mine));
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));   // seen renewed once more
        clock.Pass(TimeSpan.FromSeconds(29));
        Refused(JournalCode.LeaseHeld, b.Acquire("watch", "window-b", Ttl));

        Refused(JournalCode.LeaseHeld, unseen.Acquire("watch", "window-c", Ttl));
        // Whatever the clock did, a holder that was fenced out stays out: the second takes it only once it really went quiet.
        clock.Pass(TimeSpan.FromSeconds(1));
        Taken(b.Acquire("watch", "window-b", Ttl));
        Refused(JournalCode.LeaseLost, a.Cursor("page", 1, "late", new JournalWrite(Under: mine)));
    }

    [Fact]
    public void A_lease_left_by_a_process_that_ended_is_taken_once_its_time_is_up()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var left = Taken(Open(temp, clock).Acquire("watch", "process-1", Ttl));

        // LlamaTree starts again, later than the lease lasts: a new process, which never saw the lease being renewed.
        // The time of day is not what it goes by (third review): it takes the lease once it has itself watched it for its whole length.
        clock.Pass(TimeSpan.FromSeconds(31));
        var again = Open(temp, clock);
        Refused(JournalCode.LeaseHeld, again.Acquire("watch", "process-2", Ttl));
        clock.Pass(TimeSpan.FromSeconds(29));
        Refused(JournalCode.LeaseHeld, again.Acquire("watch", "process-2", Ttl));
        clock.Pass(TimeSpan.FromSeconds(1));
        var taken = Taken(again.Acquire("watch", "process-2", Ttl));
        Assert.Equal(left.Epoch + 1, taken.Epoch);

        // A length that is no length, or one nobody could wait out, is not a lease.
        Refused(JournalCode.Invalid, Open(temp, clock).Acquire("other", "process-2", TimeSpan.Zero));
        // One nobody could wait out is cut to the longest there is (since the fourth review: it was refused).
        Ok(Open(temp, clock).Acquire("other", "process-2", TimeSpan.FromDays(2)));
        Assert.Equal(EngineeringJournal.MaxLeaseSeconds, Open(temp, clock).Read().State.Lease("other")!.TtlSeconds);
        Refused(JournalCode.Invalid, Open(temp, clock).Acquire("a name\nwith a line in it", "process-2", Ttl));
    }

    // ---------------------------------------------------------------- newer, partial and damaged files

    [Fact]
    public void A_journal_a_newer_llamatree_wrote_is_read_by_nobody_older_and_left_exactly_as_it_is()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));   // so that there is a copy before it, which this version could read
        var newer = """{ "schema": 3, "journal": "llamatree-engineering-journal", "revision": 7, "intents": [ { "shape": "something this version has never heard of" } ] }""";
        File.WriteAllText(journal.Path, newer);
        var before = Directory.GetFiles(journal.Folder).Select(Path.GetFileName).Where(f => f != EngineeringJournal.LockName).Order().ToList();
        var backup = File.ReadAllText(journal.Path + ".bak");

        var view = journal.Read();
        Assert.Equal(JournalCode.Newer, view.Problem);
        Assert.Contains("newer LlamaTree", view.Why);
        Assert.Equal(0, view.State.Revision);   // nothing of it is read as the shape this one knows, and the copy before it doesn't stand in for it
        // Every way of writing is refused, in words, and nothing on disk moves: not the file, not the copy before it, and nothing is set aside.
        foreach (var refused in new[]
                 {
                     journal.Cursor("page", 3, "third", Any(journal)), journal.Reserve(FactFixtures.Intent()), journal.Prepare(FactFixtures.PushIntent(), Sender(journal)), journal.Acquire("watch", "window-a", Ttl),
                     journal.Watch(FactFixtures.Link(), WatchState.Watching, PrPolicy.Observe), journal.StartAfresh("try to write over it", Acting(JournalActs.StartAfresh)),
                 })
            Assert.Contains("newer LlamaTree", Refused(JournalCode.Newer, refused).Message);
        Assert.Equal(newer, File.ReadAllText(journal.Path));
        Assert.Equal(backup, File.ReadAllText(journal.Path + ".bak"));
        Assert.Equal(before, Directory.GetFiles(journal.Folder).Select(Path.GetFileName).Where(f => f != EngineeringJournal.LockName).Order());
    }

    /// <summary>A journal with one of everything, where the last change is the only thing its copy doesn't have.</summary>
    private static (EngineeringJournal Journal, JournalLease Lease) Filled(TempFolder temp, JournalClock clock)
    {
        var journal = Open(temp, clock);
        Ok(journal.Reserve(FactFixtures.Intent()));                              // 1
        Ok(journal.Prepare(FactFixtures.PushIntent(), Sender(journal)));                          // 2
        Ok(journal.ReserveInvocation(Invocation(NewRunWithPlan())));             // 3
        var lease = Taken(journal.Acquire("watch", "window-a", Ttl));            // 4
        Ok(journal.Cursor("page", 1, "first", Any(journal)));                                  // 5: the copy before it holds 4
        return (journal, lease);
    }

    private static EngineeringRun NewRunWithPlan()
    {
        var run = NewRun();
        Assert.True(Scheduler().Apply(run, new SubmitPlan("p1", 0, Plan("a")), T0).Ok);
        return run;
    }

    [Fact]
    public void A_journal_cut_short_is_set_aside_and_the_copy_before_it_used_with_what_it_cannot_know_marked_unknown()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (journal, lease) = Filled(temp, clock);
        var whole = File.ReadAllBytes(journal.Path);
        File.WriteAllBytes(journal.Path, whole[..(whole.Length / 2)]);   // the write that was under way when the power went

        var view = Open(temp, clock).Read();
        Assert.Null(view.Problem);
        var state = view.State;
        Assert.Contains("copy", state.Recovered);
        // The copy is one change behind, and which change that was isn't known. So nothing it holds is taken to be as it stands there:
        Assert.Equal(DispatchStatus.Unknown, state.Action(FactFixtures.PushIntent().OperationId)!.Status);       // it may have been sent since: read the host, never send
        Assert.Equal(InvocationState.Interrupted, state.Invocations.Single().State);                             // it may have been started since: never started again
        Assert.Equal(RepairOutcome.Reserved, state.Repair(FactFixtures.Intent().IntentId)!.Outcome);              // its child is looked for by its id before one is made
        Assert.Equal((lease.Holder, lease.Epoch), (state.Lease(lease.Name)!.Holder, state.Lease(lease.Name)!.Epoch));   // a lease is its holder's still (since the second review): the holder may be alive
        Assert.True(state.Epoch > lease.Epoch);                                                                   // and no number is ever given out twice
        Assert.Null(state.Cursor("page"));                                                                        // read again from the host
        Assert.True(state.Revision > 5);                                                                          // and no revision anyone decided on comes back with other contents
        Assert.Equal(whole.Length / 2, File.ReadAllBytes(journal.Path).Length);                                   // reading wrote nothing

        // The next change keeps the recovered state, with the cut file beside it and not thrown away.
        Ok(journal.Renew(lease));
        var after = Ok(journal.Cursor("page", 2, "second", Any(journal)));
        var kept = FactFixtures.Whole(JournalState.Read(File.ReadAllText(journal.Path)));
        Assert.Equal((after.Revision, DispatchStatus.Unknown), (kept.Revision, kept.Action(FactFixtures.PushIntent().OperationId)!.Status));
        var aside = Assert.Single(Directory.GetFiles(journal.Folder, EngineeringJournal.FileName + ".corrupt-*"));
        Assert.Equal(whole.Length / 2, File.ReadAllBytes(aside).Length);
        Assert.Equal((ActionIntent.Record, JournalNext.ReadBack), (kept.Unfinished().Single(u => u.Kind == ActionIntent.Record).Kind, kept.Unfinished().Single(u => u.Kind == ActionIntent.Record).Next));
    }

    [Fact]
    public void A_journal_changed_by_hand_is_not_what_its_digest_says()
    {
        using var temp = new TempFolder();
        var (journal, _) = Filled(temp, new JournalClock(T0));
        // Whole JSON, every property in place, and one action quietly put back to "never sent".
        var edited = JsonNode.Parse(File.ReadAllText(journal.Path))!.AsObject();
        edited["revision"] = 4;
        File.WriteAllText(journal.Path, edited.ToJsonString());

        Assert.Equal(LlamaTree.Teams.Engineering.Facts.FactProblem.Fingerprint, JournalState.Read(File.ReadAllText(journal.Path)).Problem);
        var state = journal.Read().State;
        Assert.NotNull(state.Recovered);
        Assert.Equal(DispatchStatus.Unknown, state.Action(FactFixtures.PushIntent().OperationId)!.Status);
    }

    [Fact]
    public void A_journal_changed_by_hand_with_its_digest_made_again_is_not_the_file_that_was_last_seen()
    {
        using var temp = new TempFolder();
        var (journal, _) = Filled(temp, new JournalClock(T0));
        var before = FactFixtures.Whole(JournalState.Read(File.ReadAllText(journal.Path)));
        // Whoever edits it knows how the digest is made: where a reading got to is changed, and the digest made again over the result.
        var edited = JsonNode.Parse(File.ReadAllText(journal.Path))!.AsObject();
        edited["cursors"]![0]!["value"] = "changed by hand";
        edited.Remove("digest");
        edited["digest"] = LlamaTree.Teams.Engineering.Facts.Canonical.Digest(JournalState.Kind, edited);
        File.WriteAllText(journal.Path, edited.ToJsonString());
        Assert.Null(JournalState.Read(File.ReadAllText(journal.Path)).Problem);   // by itself the file is whole: the digest holds

        // What says it is not the journal is outside the folder: it was last seen at this revision as another file.
        var state = journal.Read().State;
        Assert.Contains("not the file that was written then", state.Recovered);
        Assert.Equal(DispatchStatus.Unknown, state.Action(FactFixtures.PushIntent().OperationId)!.Status);   // nothing in it is taken as it stands
        Assert.True(state.Unreconciled && state.AfreshAt != null);
        Assert.True(state.Revision > before.Revision);
    }

    [Fact]
    public void With_no_copy_that_can_be_read_nothing_is_written_until_someone_says_to_start_afresh()
    {
        using var temp = new TempFolder();
        var (journal, _) = Filled(temp, new JournalClock(T0));
        File.WriteAllText(journal.Path, "{ \"schema\": 1, \"journal\": ");
        File.WriteAllText(journal.Path + ".bak", "not a journal");

        var view = journal.Read();
        Assert.Equal(JournalCode.Damaged, view.Problem);
        Assert.False(string.IsNullOrWhiteSpace(view.Why));
        // Starting from nothing by itself would forget what was sent: it doesn't.
        Refused(JournalCode.Damaged, journal.Prepare(FactFixtures.PushIntent(), Sender(journal)));
        Refused(JournalCode.Damaged, journal.Cursor("page", 2, "second", Any(journal)));
        Assert.Equal("{ \"schema\": 1, \"journal\": ", File.ReadAllText(journal.Path));
        Assert.Equal("not a journal", File.ReadAllText(journal.Path + ".bak"));

        // A person says to. Both files are kept under other names, and the new journal says what happened.
        var afresh = Ok(journal.StartAfresh("Both copies were damaged by a full disk.", Acting(JournalActs.StartAfresh)));
        var state = journal.Read().State;
        Assert.Equal((afresh.Revision, 0, 0), (state.Revision, state.Actions.Count, state.Repairs.Count));
        Assert.Contains("full disk", state.Recovered);
        Assert.Equal(2, Directory.GetFiles(journal.Folder, "*.corrupt-*").Length);
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
    }

    // ---------------------------------------------------------------- writes that fail, and saves cut off

    [Fact]
    public void A_write_that_is_denied_or_fails_changes_nothing_and_says_so()
    {
        using var temp = new TempFolder();
        Ok(Open(temp).Cursor("page", 1, "first", Any(Open(temp))));
        var plan = new FaultPlan();
        var journal = Open(temp, files: new FaultyFiles(plan));

        plan.Fail = point => point == "before write journal.json.tmp" ? new UnauthorizedAccessException("Access to the path is denied.") : null;
        Assert.Contains("denied", Refused(JournalCode.Denied, journal.Cursor("page", 2, "second", Any(journal))).Message);
        plan.Fail = point => point == "before move journal.json" ? new IOException("The disk is full.") : null;
        Assert.Contains("disk is full", Refused(JournalCode.NotSaved, journal.Reserve(FactFixtures.Intent())).Message);
        plan.Fail = null;

        var state = journal.Read().State;
        Assert.Equal((Base + 1, "first", 0), (state.Revision, state.Cursor("page")!.Value, state.Repairs.Count));
        Assert.Equal(Base + 2, Ok(journal.Cursor("page", 2, "second", Any(journal))).Revision);   // and the next change is taken as if nothing had been tried
    }

    [Fact]
    public void A_change_that_was_kept_though_its_answer_said_otherwise_is_found_kept_and_not_made_twice()
    {
        using var temp = new TempFolder();
        var plan = new FaultPlan { Fail = point => point == "after move journal.json" ? new IOException("The connection to the disk was lost.") : null };
        var journal = Open(temp, files: new FaultyFiles(plan));
        var asked = new JournalWrite("host", "reserve-1");

        // The file was put in place, and then the step failed: the caller is told it wasn't kept, which means "read before doing anything again".
        Refused(JournalCode.NotSaved, journal.Reserve(FactFixtures.Intent(), asked));
        plan.Fail = null;
        Assert.Equal(RepairOutcome.Reserved, journal.Read().State.Repair(FactFixtures.Intent().IntentId)!.Outcome);

        var again = Ok(journal.Reserve(FactFixtures.Intent(), asked));
        Assert.True(again.Replayed);
        Assert.Equal((Base + 1, 1), (journal.Read().State.Revision, journal.Read().State.Repairs.Count));
    }

    // A file the system itself refuses to replace. Where marking a file read-only doesn't keep it from being replaced
    // (anywhere but Windows), the test above stands for this, and this one is reported as not run.
    [WindowsFact]
    public void A_journal_whose_file_cannot_be_written_is_left_as_it_was()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        var kept = File.ReadAllText(journal.Path);
        File.SetAttributes(journal.Path, FileAttributes.ReadOnly);
        try
        {
            var refused = journal.Cursor("page", 2, "second", Any(journal));
            Assert.False(refused.Ok);
            Assert.Contains(refused.Code, new[] { JournalCode.Denied, JournalCode.NotSaved });
            Assert.Equal(kept, File.ReadAllText(journal.Path));
            Assert.Equal(Base + 1, journal.Read().State.Revision);
        }
        finally { File.SetAttributes(journal.Path, FileAttributes.Normal); }
        Assert.Equal(Base + 2, Ok(journal.Cursor("page", 2, "second", Any(journal))).Revision);
    }

    [Fact]
    public void A_save_cut_off_at_any_point_leaves_the_journal_as_it_was_before_or_as_it_is_after()
    {
        var points = new FaultPlan();
        using (var counted = new TempFolder())
        {
            Ok(Open(counted).Cursor("page", 1, "first", Any(Open(counted))));
            Ok(Open(counted, files: new FaultyFiles(points)).Cursor("page", 2, "second", Any(Open(counted))));
        }
        Assert.Equal(["before write journal.json.tmp", "after write journal.json.tmp", "before move journal.json", "after move journal.json"], points.Points);

        for (var at = 0; at < points.Points.Count; at++)
        {
            using var temp = new TempFolder();
            Ok(Open(temp).Cursor("page", 1, "first", Any(Open(temp))));
            Assert.Throws<Crash>(() => Open(temp, files: new FaultyFiles(new FaultPlan { CrashAt = at })).Cursor("page", 2, "second", new JournalWrite("host", "second", Under: Any(Open(temp)).Under)));

            // LlamaTree starts again. The file is whole, one or the other, and never something between.
            var journal = Open(temp);
            var view = journal.Read();
            Assert.Null(view.Problem);
            Assert.Null(view.State.Recovered);
            var kept = points.Points[at] == "after move journal.json" ? (Base + 2, "second") : (Base + 1, "first");
            Assert.Equal(kept, (view.State.Revision, view.State.Cursor("page")!.Value));
            // The same request again comes to the same journal whichever it was, and the lock the dead process held is free.
            var again = Ok(journal.Cursor("page", 2, "second", new JournalWrite("host", "second", Under: Any(journal).Under)));
            Assert.Equal((Base + 2, kept.Item1 == Base + 2), (again.Revision, again.Replayed));
            Assert.Equal(Base + 3, Ok(journal.Cursor("page", 3, "third", Any(journal))).Revision);
        }
    }

    // ---------------------------------------------------------------- what is kept, and what never is

    [Fact]
    public void Nothing_in_the_shape_of_a_credential_is_kept()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        const string token = "ghp_0123456789abcdefghijklmnopqrstuvwxyzAB";

        Refused(JournalCode.Sensitive, journal.Cursor("page", 2, token, Any(journal)));
        Refused(JournalCode.Sensitive, journal.Cursor("page", 2, "https://someone:" + token + "@github.com/owner/repo", Any(journal)));
        Refused(JournalCode.Sensitive, journal.Cursor("next:" + token, 1, "second", Any(journal)));
        Refused(JournalCode.Sensitive, journal.Watch(FactFixtures.Link(), WatchState.Paused, PrPolicy.Observe, "The token " + token + " was refused."));
        Refused(JournalCode.Sensitive, journal.Cursor("page", 2, "second", new JournalWrite("host", token, Under: Any(journal).Under)));
        Refused(JournalCode.Sensitive, journal.Acquire("watch", token, Ttl));
        Refused(JournalCode.Sensitive, journal.StartAfresh("because of " + token, Acting(JournalActs.StartAfresh)));

        Assert.Equal(Base + 1, journal.Read().State.Revision);
        foreach (var file in Directory.GetFiles(journal.Folder)) Assert.DoesNotContain(token, File.ReadAllText(file));
        // And nothing of a request is kept but ids and digests: a refusal's words say what was wrong without repeating it.
        Assert.DoesNotContain(token, Refused(JournalCode.Sensitive, journal.Cursor("page", 2, token, Any(journal))).Message);
    }

    [Fact]
    public void What_is_not_a_whole_record_is_not_kept()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Sender(journal);
        var (asOpened, opened) = (File.ReadAllText(journal.Path), journal.Read().State.Revision);
        var (repair, push, link) = (FactFixtures.Intent(), FactFixtures.PushIntent(), FactFixtures.Link());

        // A record made in code is held to what a read one is, at the moment it would be kept.
        Refused(JournalCode.Invalid, journal.Reserve(repair with { Head = "7c1e9a4" }));
        Refused(JournalCode.Invalid, journal.Reserve(repair with { Outcome = RepairOutcome.Started }));   // a repair is reserved before it is anything else
        Refused(JournalCode.Invalid, journal.Prepare(push with { Commit = "main" }, Sender(journal)));
        Refused(JournalCode.Invalid, journal.Prepare(push with { Status = DispatchStatus.Dispatched }, Sender(journal)));  // and an action kept before it is sent
        Refused(JournalCode.Invalid, journal.Watch(link with { HeadRef = "fix" }, WatchState.Watching, PrPolicy.Observe));
        Refused(JournalCode.Invalid, journal.Watch(link, "sometimes", PrPolicy.Observe));
        Refused(JournalCode.Invalid, journal.Watch(link, WatchState.Watching, "everything"));
        Refused(JournalCode.Invalid, journal.Watch(link, WatchState.Stopped, PrPolicy.Observe));          // stopped, and nothing says why
        Refused(JournalCode.Invalid, journal.Cursor("", 1, "first", Any(journal)));
        Refused(JournalCode.Invalid, journal.Cursor("page", -1, "first", Any(journal)));
        Refused(JournalCode.Invalid, journal.Cursor("page", 1, new string('x', JournalState.MaxValue + 1), Any(journal)));
        Refused(JournalCode.Invalid, journal.Cursor("page", 1, "first", new JournalWrite(RequestId: "request-with-nobody-asking", Under: Any(journal).Under)));
        Refused(JournalCode.Invalid, journal.ReserveInvocation(Invocation(NewRunWithPlan()) with { Commit = "5e4d3c2" }));

        Assert.Equal(opened, journal.Read().State.Revision);
        Assert.Equal(asOpened, File.ReadAllText(journal.Path));   // nothing of any of them was written
    }

    [Fact]
    public void The_journal_holds_only_so_much_and_says_when_it_is_full()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        // Filled by hand to its limit, as years of use would: the next cursor is refused, and one already there still moves.
        var full = JournalState.Empty with { Revision = 1, Cursors = [.. Enumerable.Range(0, JournalState.MaxCursors).Select(i => new CursorEntry("cursor-" + i, 1, "value"))] };
        Directory.CreateDirectory(journal.Folder);
        File.WriteAllText(journal.Path, full.ToText());

        Assert.Contains("2000", Refused(JournalCode.Full, journal.Cursor("one-more", 1, "value", Any(journal))).Message);
        Ok(journal.Cursor("cursor-0", 2, "value", Any(journal)));
        // Answers already given are the one thing let go by itself, oldest first.
        for (var i = 0; i < 5; i++) Ok(journal.Cursor("cursor-1", i + 2, "value", new JournalWrite("host", "request-" + i, Under: Any(journal).Under)));
        Assert.InRange(journal.Read().State.Receipts.Count, 1, JournalState.MaxReceipts);
        Assert.InRange(new FileInfo(journal.Path).Length, 1, LlamaTree.Teams.Engineering.Facts.FactObject.MaxBytes);
    }

    // ---------------------------------------------------------------- actions, repairs and goes of a driver

    [Fact]
    public void An_action_goes_from_kept_to_sent_to_read_back_and_never_the_other_way()
    {
        using var temp = new TempFolder();
        var journal = Open(temp, new JournalClock(T0));
        var push = FactFixtures.PushIntent();
        var seen = new RemoteReceipt(RemoteWhat.Ref, push.Destination.Ref!, push.Commit!, T0);

        Refused(JournalCode.Unknown, journal.Dispatching(push.OperationId, Send(journal)));               // nothing is sent that wasn't kept first
        Ok(journal.Prepare(push, Sender(journal)));
        Assert.Equal(JournalNext.Send, JournalNext.Of(journal.Read().State.Action(push.OperationId)!));
        Refused(JournalCode.WrongState, journal.Settle(push.OperationId, DispatchStatus.Confirmed, seen));   // nor confirmed before it was sent
        Assert.True(Ok(journal.Prepare(push, Sender(journal))).Replayed);                                    // kept again, it is the one that is kept
        Refused(JournalCode.Conflict, journal.Prepare(push with { Commit = push.Expected[0].Value }, Sender(journal)));       // the same id for another commit is another action

        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        Refused(JournalCode.WrongState, journal.Dispatching(push.OperationId, Send(journal)));
        Assert.Equal(JournalNext.ReadBack, JournalNext.Of(journal.Read().State.Action(push.OperationId)!));
        Assert.True(Ok(journal.Prepare(push, Sender(journal))).Replayed);                                    // found again after a restart: still sent, not "kept and never sent"
        Assert.Equal(DispatchStatus.Dispatched, journal.Read().State.Action(push.OperationId)!.Status);

        // What the host holds doesn't say: unknown, which is never a reason to send again, and can still be confirmed once it is seen.
        Ok(journal.Settle(push.OperationId, DispatchStatus.Unknown));
        Refused(JournalCode.WrongState, journal.Dispatching(push.OperationId, Send(journal)));
        Refused(JournalCode.Invalid, journal.Settle(push.OperationId, DispatchStatus.Confirmed));   // confirmed is what was read back, or nothing
        Ok(journal.Settle(push.OperationId, DispatchStatus.Confirmed, seen));
        var confirmed = journal.Read().State.Action(push.OperationId)!;
        Assert.Equal((DispatchStatus.Confirmed, push.Commit, push.Payload), (confirmed.Status, confirmed.Receipt!.Value, confirmed.Payload));
        Assert.Equal(JournalNext.Nothing, JournalNext.Of(confirmed));

        // Settled is settled.
        foreach (var status in new[] { DispatchStatus.Prepared, DispatchStatus.Dispatched, DispatchStatus.Unknown, DispatchStatus.Failed, DispatchStatus.Superseded })
            Refused(JournalCode.WrongState, journal.Settle(push.OperationId, status));
        Assert.True(Ok(journal.Settle(push.OperationId, DispatchStatus.Confirmed, seen with { ObservedAt = T0.AddHours(1) })).Replayed);   // read back again later: the same fact
        Assert.Empty(journal.Read().State.Unfinished());
    }

    [Fact]
    public void A_repair_is_reserved_once_for_what_was_asked_and_goes_only_forwards()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var repair = FactFixtures.Intent();
        Ok(journal.Reserve(repair));

        // The same intent again; the same failure read again under ids of its own; both are the one that is kept.
        Assert.True(Ok(journal.Reserve(repair)).Replayed);
        var again = Ok(journal.Reserve(repair with { IntentId = "intent-2", ChildRunId = "run3", Reservations = ["reservation-2"] }));
        Assert.Equal((true, repair.IntentId), (again.Replayed, again.Subject));
        // The same intent id for something else is refused, and so is anything that would give one child or one reservation to two repairs.
        var other = repair with { IntentId = "intent-9", Head = repair.Base, Feedback = [new FeedbackRef(FeedbackKind.Check, "900", "1")], Scope = ["docs/"] };
        Refused(JournalCode.Conflict, journal.Reserve(other with { IntentId = repair.IntentId }));
        Refused(JournalCode.Conflict, journal.Reserve(other with { ChildRunId = repair.ChildRunId, Reservations = ["reservation-9"] }));
        Refused(JournalCode.Conflict, journal.Reserve(other with { ChildRunId = "run9" }));   // reservation-1 is the first repair's
        // Another go at the same head for some of the same feedback, while the first is outstanding, waits for it.
        var second = repair with { IntentId = "intent-3", ChildRunId = "run4", Reservations = ["reservation-3"], Attempt = 2 };
        Assert.Equal(repair.IntentId, Refused(JournalCode.Outstanding, journal.Reserve(second)).Subject);
        // Something on the same head that shares neither feedback nor files doesn't.
        Ok(journal.Reserve(other with { Head = repair.Head, ChildRunId = "run9", Reservations = ["reservation-9"] }));

        Refused(JournalCode.WrongState, journal.Repair(repair.IntentId, RepairOutcome.Repaired));    // not before it was started
        // Started is said by being told to start its child, once, under the repairs' lease (since the review), and no other way.
        var lease = Ok(journal.Acquire("repairs", "window-a", TimeSpan.FromSeconds(30))).Lease!;
        Refused(JournalCode.WrongState, journal.Repair(repair.IntentId, RepairOutcome.Started));
        Assert.Equal(repair.ChildRunId, Ok(Watching(journal).BeginRepair(repair.IntentId, lease)).Subject);
        Refused(JournalCode.WrongState, Watching(journal).BeginRepair(repair.IntentId, lease));
        Assert.Equal(RepairOutcome.Started, journal.Read().State.Repair(repair.IntentId)!.Outcome);
        Refused(JournalCode.WrongState, journal.Repair(repair.IntentId, RepairOutcome.Reserved));
        Refused(JournalCode.Invalid, journal.Repair(repair.IntentId, RepairOutcome.Superseded));     // superseded says by what
        Ok(journal.Repair(repair.IntentId, RepairOutcome.Unresolved));
        Refused(JournalCode.WrongState, journal.Repair(repair.IntentId, RepairOutcome.Started));
        Refused(JournalCode.Unknown, journal.Repair("no-such-intent", RepairOutcome.Started));

        // With the first over, the second go is taken.
        Ok(journal.Reserve(second));
        Assert.Equal(3, journal.Read().State.Repairs.Count);
    }

    [Fact]
    public void Only_what_is_settled_can_be_forgotten()
    {
        using var temp = new TempFolder();
        var journal = Open(temp, new JournalClock(T0));
        var (repair, push) = (FactFixtures.Intent(), FactFixtures.PushIntent());
        Ok(journal.Reserve(repair));
        Ok(journal.Prepare(push, Sender(journal)));
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));

        Refused(JournalCode.WrongState, journal.Forget(ActionIntent.Record, push.OperationId));   // sent and not read back: forgetting it would let it be sent again
        Refused(JournalCode.WrongState, journal.Forget(RepairIntent.Record, repair.IntentId));
        Refused(JournalCode.Unknown, journal.Forget(ActionIntent.Record, "no-such-operation"));
        Refused(JournalCode.Invalid, journal.Forget("everything", push.OperationId));

        Ok(journal.Settle(push.OperationId, DispatchStatus.Confirmed, new RemoteReceipt(RemoteWhat.Ref, push.Destination.Ref!, push.Commit!, T0)));
        Ok(journal.Repair(repair.IntentId, RepairOutcome.Stopped));
        Ok(journal.Forget(ActionIntent.Record, push.OperationId));
        Ok(journal.Forget(RepairIntent.Record, repair.IntentId));
        Assert.Equal((0, 0), (journal.Read().State.Actions.Count, journal.Read().State.Repairs.Count));
    }
}
