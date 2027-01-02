using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>
/// What the review of the journal and the temporary store found, each as it should be: one journal for a repository
/// however its folder is reached; nothing forgotten is ever issued again; a repair's child is started on one leave;
/// what the host did not show is unknown and never failed; what a recovery lost is looked for before anything is
/// reserved, and nothing it brought back goes on unattended; and nothing in a credential's shape is kept or said back.
/// </summary>
public class EngineeringJournalReviewTests(ITestOutputHelper output)
{
    // The journal as these tests work in it: begun by the person, and with the lease of Any taken (see Journals.Opened).
    private static EngineeringJournal Open(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null) => Opened(temp, clock, files, wait);

    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private static JournalLease Taken(JournalAnswer answer) => Ok(answer).Lease!;

    private static RemoteReceipt Seen(ActionIntent push) => new(RemoteWhat.Ref, push.Destination.Ref!, push.Commit!, T0);

    // ---------------------------------------------------------------- 1: one repository, one journal

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(string path, StringBuilder buffer, uint size);

    /// <summary>The folder by its short (8.3) name; null where there is none (not Windows, or a volume that keeps no short names).</summary>
    internal static string? ShortName(string folder)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var buffer = new StringBuilder(1024);
        var n = GetShortPathNameW(folder, buffer, (uint)buffer.Capacity);
        return n > 0 && n < buffer.Capacity && !string.Equals(buffer.ToString(), folder, StringComparison.OrdinalIgnoreCase) ? buffer.ToString() : null;
    }

    /// <summary>A test that needs a folder with a short (8.3) name: skipped, saying why, off Windows and on a volume that keeps none.</summary>
    public sealed class ShortNameFactAttribute : FactAttribute
    {
        private static readonly Lazy<string?> Why = new(() =>
        {
            if (!OperatingSystem.IsWindows()) return "Windows only: short (8.3) names.";
            using var temp = new TempFolder();
            return ShortName(Directory.CreateDirectory(Path.Combine(temp.Path, "A folder with a long name")).FullName) == null ? "The volume the temporary folder is on keeps no short (8.3) names." : null;
        });

        public ShortNameFactAttribute()
        {
            if (Why.Value is { } why) Skip = why;
        }
    }

    private static (string Repo, string Key) Repository(TempFolder temp)
    {
        var repo = Path.Combine(temp.Path, "A repository with a long name");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Directory.CreateDirectory(Path.Combine(repo, "src"));
        return (repo, EngineeringJournal.ProjectKey(repo, repo));
    }

    // Each of these two is reported as not run, with the reason, where what it needs can't be had; neither passes without having tried.
    [LinkFact]
    public void A_repository_reached_through_a_link_is_the_same_journal()
    {
        using var temp = new TempFolder();
        var (repo, key) = Repository(temp);
        var link = Path.Combine(temp.Path, "link");
        Assert.True(TryLink(link, repo));
        Assert.Equal((key, key), (EngineeringJournal.ProjectKey(link, repo), EngineeringJournal.ProjectKey(Path.Combine(link, "src"), repo)));
    }

    [ShortNameFact]
    public void A_repository_named_by_its_short_name_is_the_same_journal()
    {
        using var temp = new TempFolder();
        var (repo, key) = Repository(temp);
        Assert.Equal(key, EngineeringJournal.ProjectKey(ShortName(repo)!, repo));
    }

    /// <summary>A second way to <paramref name="target"/>: a junction on Windows (which any account can make), a symbolic link elsewhere. False when this account can't make one.</summary>
    private static int Run(string program, params string[] arguments)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        using var made = Process.Start(psi)!;
        made.StandardOutput.ReadToEnd();
        made.WaitForExit();
        return made.ExitCode;
    }

    /// <summary>
    /// A link at <paramref name="link"/> to the folder <paramref name="target"/> (a junction on Windows) that can be
    /// gone through. False when this account can't make one, or the system won't follow one it made: some Windows
    /// builds refuse to go through a junction an ordinary account made ("untrusted mount point"), and then nothing
    /// reaches a folder that way, LlamaTree included.
    /// </summary>
    internal static bool TryLink(string link, string target)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) Directory.CreateSymbolicLink(link, target);
            else if (Run("cmd.exe", "/d", "/c", "mklink", "/J", link, target) != 0 || !Directory.Exists(link)) return false;
            Directory.GetFileSystemEntries(link);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            try { Directory.Delete(link); }
            catch (Exception gone) when (gone is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    /// <summary>A drive letter that stands for <paramref name="target"/> (subst) until what is returned is disposed; null when none could be had. Windows only.</summary>
    internal static IDisposable? TrySubst(string target, out string root)
    {
        root = "";
        if (!OperatingSystem.IsWindows()) return null;
        for (var letter = 'Z'; letter >= 'G'; letter--)
        {
            var drive = letter + ":";
            try
            {
                if (Directory.Exists(drive + @"\") || Run("subst.exe", drive, target) != 0) continue;
                root = drive + @"\";
                return new Substituted(drive);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
        }
        return null;
    }

    private sealed class Substituted(string drive) : IDisposable
    {
        public void Dispose() => Run("subst.exe", drive, "/D");
    }

    [Fact]
    public void A_repository_is_one_journal_through_a_link_another_spelling_and_any_of_its_worktrees()
    {
        using var temp = new TempFolder();
        var repo = Path.Combine(temp.Path, "A repository with a long name");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Directory.CreateDirectory(Path.Combine(repo, "src"));
        var key = EngineeringJournal.ProjectKey(repo, repo);

        // Reached by a drive letter that stands for it (subst), as a mapped drive does.
        using (var drive = TrySubst(repo, out var root))
        {
            output.WriteLine(drive != null ? "a substituted drive was made and tried" : "no drive letter could be substituted: not tried");
            if (drive != null) Assert.Equal((key, key), (EngineeringJournal.ProjectKey(root, repo), EngineeringJournal.ProjectKey(root + "src", repo)));
            Assert.True(drive != null || !OperatingSystem.IsWindows(), "subst needs no rights on Windows: a drive should have been had.");
        }

        // A folder inside it is the same repository.
        Assert.Equal(key, EngineeringJournal.ProjectKey(Path.Combine(repo, "src"), repo));

        if (OperatingSystem.IsWindows())
        {
            // The same folder by its device spelling.
            Assert.Equal(key, EngineeringJournal.ProjectKey(@"\\?\" + repo, repo));
        }

        // A worktree of the repository is the same repository: the same remotes, the same pull requests, one journal.
        var (worktree, admin) = (Path.Combine(temp.Path, "worktree"), Path.Combine(repo, ".git", "worktrees", "worktree"));
        Directory.CreateDirectory(worktree);
        Directory.CreateDirectory(admin);
        File.WriteAllText(Path.Combine(admin, "commondir"), "../..\n");
        File.WriteAllText(Path.Combine(admin, "gitdir"), Path.Combine(worktree, ".git") + "\n");   // Git's note that names the worktree back
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + admin.Replace('\\', '/') + "\n");
        Assert.Equal(key, EngineeringJournal.ProjectKey(worktree, repo));

        // Another repository is another journal.
        var other = Path.Combine(temp.Path, "other");
        Directory.CreateDirectory(Path.Combine(other, ".git"));
        Assert.NotEqual(key, EngineeringJournal.ProjectKey(other, other));
        Assert.Matches("^[a-f0-9]{24}$", key);
    }

    // ---------------------------------------------------------------- 2: forgotten is not forgettable

    [Fact]
    public void What_was_settled_and_forgotten_is_never_issued_again()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        var (push, repair, go) = (FactFixtures.PushIntent(), FactFixtures.Intent(), Invocation(Planned()));

        // An action: kept, sent, confirmed, forgotten. The same operation is not kept a second time, so nobody is told to send it again.
        Ok(journal.Prepare(push, Sender(journal)));
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));
        Ok(journal.Settle(push.OperationId, DispatchStatus.Confirmed, Seen(push)));
        Ok(journal.Forget(ActionIntent.Record, push.OperationId));
        // (Since the second review an action and a repair are remembered by a mark, which no longer says what each ended as, or under which id a request was kept.)
        var gone = Refused(JournalCode.Forgotten, journal.Prepare(push, Sender(journal)));
        Assert.Contains("settled and forgotten", gone.Message);
        Refused(JournalCode.Conflict, journal.Prepare(push with { Commit = push.Expected[0].Value }, Sender(journal)));
        Assert.False(journal.Dispatching(push.OperationId, Send(journal)).Ok);
        Assert.Empty(journal.Read().State.Actions);

        // A repair: reserved, started, repaired, forgotten. The same request is not reserved again, under its own ids or new ones.
        var lease = Taken(journal.Acquire("repairs", "window-a", Ttl));
        Ok(journal.Reserve(repair));
        Ok(Watching(journal).BeginRepair(repair.IntentId, lease));
        Ok(journal.Repair(repair.IntentId, RepairOutcome.Repaired));
        Ok(journal.Forget(RepairIntent.Record, repair.IntentId));
        Refused(JournalCode.Forgotten, journal.Reserve(repair));
        var again = Refused(JournalCode.Forgotten, journal.Reserve(repair with { IntentId = "intent-2", ChildRunId = "run3", Reservations = ["reservation-2"] }));
        Assert.Equal("intent-2", again.Subject);
        // Nor are its child's id and its intent's id anyone else's now.
        var other = repair with { IntentId = "intent-9", Head = repair.Base, Feedback = [new FeedbackRef(FeedbackKind.Check, "900", "1")], Scope = ["docs/"] };
        Refused(JournalCode.Conflict, journal.Reserve(other with { IntentId = repair.IntentId }));
        Refused(JournalCode.Conflict, journal.Reserve(other with { Reservations = ["reservation-9"] }));   // the child run2 was the forgotten repair's
        Assert.Empty(journal.Read().State.Repairs);

        // A driver's go: the same need is not reserved, and so not run, again.
        Ok(journal.ReserveInvocation(go));
        Ok(journal.BeginInvocation(go.Reservation, Start(journal)));
        Ok(journal.EndInvocation(go.Reservation, InvocationState.Interrupted, why: "The desktop was locked."));
        Ok(journal.Forget(AppInvocation.Record, go.Reservation));
        Refused(JournalCode.Forgotten, journal.ReserveInvocation(go with { Reservation = "reservation-app-2", InvocationId = "invocation-2" }));
        Ok(journal.ReserveInvocation(go with { Reservation = "reservation-app-3", InvocationId = "invocation-3", Go = 2 }));   // another go is another need

        // It all comes back from the file.
        Refused(JournalCode.Forgotten, Open(temp, clock).Prepare(push, Sender(Open(temp, clock))));
    }

    [Fact]
    public void What_is_remembered_of_the_forgotten_has_a_limit_and_reaching_it_drops_nothing()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        // Since the second review what is remembered in this list is the goes of a driver (and, from a journal written
        // before, whatever was remembered then): actions and repairs are remembered by their marks, which have a limit of their own.
        var (push, go) = (FactFixtures.PushIntent(), Invocation(Planned()) with { State = InvocationState.Interrupted, Why = "The desktop was locked." });
        var full = JournalState.Empty with
        {
            Revision = 1, Invocations = [go],
            Forgotten =
            [
                new Tombstone(ActionIntent.Record, "old-0", push.Payload, DispatchStatus.Confirmed, null),
                .. Enumerable.Range(1, JournalState.MaxForgotten - 1).Select(i => new Tombstone(AppInvocation.Record, "old-" + i, go.Need, InvocationState.Finished, "old-go-" + i, "run-old")),
            ],
        };
        Directory.CreateDirectory(journal.Folder);
        File.WriteAllText(journal.Path, full.ToText());

        Assert.Equal(JournalState.MaxForgotten, journal.Read().State.Forgotten.Count);
        var refused = Refused(JournalCode.Full, journal.Forget(AppInvocation.Record, go.Reservation));
        Assert.Contains(JournalState.MaxForgotten.ToString(), refused.Message);
        Assert.Contains("ForgetRun", refused.Message);
        // Still kept, and the oldest that was remembered still is.
        Assert.NotNull(journal.Read().State.Invocation(go.Reservation));
        Refused(JournalCode.Conflict, journal.Prepare(push with { OperationId = "old-0" }, Sender(journal)));   // its id is still taken (this is another payload under it)
        Refused(JournalCode.Conflict, journal.ReserveInvocation(go with { Reservation = "old-1", InvocationId = "invocation-9", Go = 9, State = InvocationState.Reserved, Why = null }));
        // The limit is no end: the run those goes were for is over, someone says so, and there is room.
        Ok(journal.ForgetRun("run-old"));
        Assert.Single(journal.Read().State.Forgotten);
        Ok(journal.Forget(AppInvocation.Record, go.Reservation));
    }

    // ---------------------------------------------------------------- 3: one leave to start a repair's child

    [Fact]
    public async Task A_repairs_child_is_started_on_one_leave_given_to_one_holder()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var windows = new[] { Open(temp, clock), Open(temp, clock) };
        var repair = FactFixtures.Intent();
        Ok(windows[0].Reserve(repair));

        // Saying a repair is started is no longer anyone's to say: it is started by the leave below, and no other way.
        Refused(JournalCode.WrongState, windows[1].Repair(repair.IntentId, RepairOutcome.Started));

        // Two windows deliver the same failure at the same moment.
        var tries = await Task.WhenAll(windows.Select((w, i) => Task.Run(() =>
        {
            var got = w.Acquire("repairs", "window-" + i, Ttl);
            return got.Ok ? (Lease: got.Lease, Answer: Watching(w).BeginRepair(repair.IntentId, got.Lease!)) : (Lease: (JournalLease?)null, Answer: got);
        })));
        var yes = Assert.Single(tries, t => t.Answer.Ok);
        Assert.Equal(repair.ChildRunId, yes.Answer.Subject);
        Refused(JournalCode.LeaseHeld, tries.Single(t => !t.Answer.Ok).Answer);
        var (holder, lease) = (windows[Array.IndexOf(tries, yes)], yes.Lease!);

        // And the holder itself is told once, however many of its own deliveries ask at once.
        var more = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Watching(holder).BeginRepair(repair.IntentId, lease))));
        Assert.All(more, m => Refused(JournalCode.WrongState, m));
        // Under some other lease it is nobody's to start.
        var elsewhere = Taken(holder.Acquire("something-else", lease.Holder, Ttl));
        Refused(JournalCode.Unfenced, Watching(holder).BeginRepair(repair.IntentId, elsewhere));   // (since the fourth review, for its name: only the repairs' lease starts a repair's child)
        Refused(JournalCode.Unknown, Watching(holder).BeginRepair("no-such-intent", lease));

        // Everyone can read who was told, and that the child has not been seen yet.
        var start = windows[0].Read().State.Start(repair.IntentId)!;
        Assert.Equal((lease.Holder, lease.Epoch, false, RepairOutcome.Started), (start.Holder, start.Epoch, start.ChildSeen, windows[0].Read().State.Repair(repair.IntentId)!.Outcome));
        Assert.Equal(JournalNext.FindOrStartChild, windows[0].Read().State.Unfinished().Single().Next);
    }

    [Fact]
    public void A_holder_that_ended_after_its_leave_is_followed_by_one_that_looks_for_the_child_first()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var (first, second, third) = (Open(temp, clock), Open(temp, clock), Open(temp, clock));
        var repair = FactFixtures.Intent();
        Ok(first.Reserve(repair));
        var gone = Taken(first.Acquire("repairs", "window-1", Ttl));
        Ok(Watching(first).BeginRepair(repair.IntentId, gone));
        // The first window ends here: whether it made the child run, nothing in the journal says.

        // While its lease lasts nobody else is told anything.
        Refused(JournalCode.LeaseHeld, second.Acquire("repairs", "window-2", Ttl));
        clock.Pass(Ttl);
        var next = Taken(second.Acquire("repairs", "window-2", Ttl));
        // The one that holds the lease now is told, once: it looks for the run with the id reserved for the child, and makes it only if there is none.
        var leave = Ok(Watching(second).BeginRepair(repair.IntentId, next));
        Assert.Equal(repair.ChildRunId, leave.Subject);
        Refused(JournalCode.WrongState, Watching(second).BeginRepair(repair.IntentId, next));
        // The one that ended wakes up after all: it is told nothing, and can say nothing.
        Refused(JournalCode.LeaseLost, Watching(first).BeginRepair(repair.IntentId, gone));
        Refused(JournalCode.LeaseLost, first.RepairChildSeen(repair.IntentId, gone));

        // The child is there (found or made): said by the one that was told, and from then on nobody is told again.
        Ok(second.RepairChildSeen(repair.IntentId, next));
        Assert.True(Ok(second.RepairChildSeen(repair.IntentId, next)).Replayed);
        Assert.True(second.Read().State.Start(repair.IntentId)!.ChildSeen);
        Assert.Empty(second.Read().State.Unfinished());
        Ok(second.Release(next));
        clock.Pass(Ttl);
        var later = Taken(third.Acquire("repairs", "window-3", Ttl));
        Refused(JournalCode.WrongState, Watching(third).BeginRepair(repair.IntentId, later));
        Refused(JournalCode.WrongState, third.RepairChildSeen(repair.IntentId, later));
    }

    // ---------------------------------------------------------------- 4: what the host did not show is unknown, never failed

    [Fact]
    public void Only_its_dispatcher_says_an_action_failed_and_a_receipt_of_the_action_always_confirms_it()
    {
        using var temp = new TempFolder();
        var (dispatcher, reader) = (Open(temp, new JournalClock(T0)), Open(temp, new JournalClock(T0)));
        var push = FactFixtures.PushIntent();
        Ok(dispatcher.Prepare(push, Sender(dispatcher)));
        var leave = Ok(dispatcher.Dispatching(push.OperationId, AtSend(Send(dispatcher), push)));
        Assert.Matches("^[a-f0-9]{32}$", leave.Token);
        Assert.DoesNotContain(leave.Token!, File.ReadAllText(dispatcher.Path));   // what proves who was told is not left lying in the file

        // A second window reads the host before the push has landed. What it didn't see is not known: that is all it can say.
        Refused(JournalCode.NotDispatcher, reader.Settle(push.OperationId, DispatchStatus.Failed, hostAnswer: "The branch is where it was."));
        Refused(JournalCode.NotDispatcher, reader.Settle(push.OperationId, DispatchStatus.Denied, token: new string('0', 32), hostAnswer: "403"));
        Refused(JournalCode.WrongState, reader.Settle(push.OperationId, DispatchStatus.Superseded));   // it was sent: it can't be made not to have been
        Ok(reader.Settle(push.OperationId, DispatchStatus.Unknown));

        // The dispatcher's push lands, and what is read back confirms it, whoever reads.
        Ok(reader.Settle(push.OperationId, DispatchStatus.Confirmed, Seen(push)));
        Assert.Equal(DispatchStatus.Confirmed, dispatcher.Read().State.Action(push.OperationId)!.Status);
        Refused(JournalCode.WrongState, dispatcher.Settle(push.OperationId, DispatchStatus.Failed, token: leave.Token, hostAnswer: "late"));

        // The dispatcher alone says the host refused, and only with what the host answered.
        var second = push with { OperationId = "operation-2", Commit = new string('9', 40) };   // another commit: the same push under a second id is the same operation, and is not kept (since the fourth review)
        Ok(dispatcher.Prepare(second, Sender(dispatcher)));
        var token = Ok(dispatcher.Dispatching(second.OperationId, AtSend(Send(dispatcher), second))).Token;
        Refused(JournalCode.Invalid, dispatcher.Settle(second.OperationId, DispatchStatus.Failed, token: token));
        Ok(dispatcher.Settle(second.OperationId, DispatchStatus.Failed, token: token, hostAnswer: "422: the branch is protected"));
        var failed = dispatcher.Read().State;
        Assert.Equal((DispatchStatus.Failed, "422: the branch is protected"), (failed.Action(second.OperationId)!.Status, failed.Sent.Single(s => s.OperationId == second.OperationId).Answer));
        Assert.Equal(JournalNext.Nothing, JournalNext.Of(failed.Action(second.OperationId)!));
        // Even then: the very ref at the very commit, read back, is the truth, and is taken.
        Refused(JournalCode.Invalid, reader.Settle(second.OperationId, DispatchStatus.Confirmed, Seen(second) with { Value = push.Expected[0].Value! }));
        Ok(reader.Settle(second.OperationId, DispatchStatus.Confirmed, Seen(second)));

        // Never sent: superseded or denied by anyone, and no receipt makes it confirmed.
        var third = push with { OperationId = "operation-3", Commit = new string('8', 40) };
        Ok(dispatcher.Prepare(third, Sender(dispatcher)));
        Refused(JournalCode.WrongState, reader.Settle(third.OperationId, DispatchStatus.Failed, hostAnswer: "x"));
        Refused(JournalCode.WrongState, reader.Settle(third.OperationId, DispatchStatus.Unknown));
        Ok(reader.Settle(third.OperationId, DispatchStatus.Denied));
        Refused(JournalCode.WrongState, reader.Settle(third.OperationId, DispatchStatus.Confirmed, Seen(third)));
        Refused(JournalCode.WrongState, reader.Dispatching(third.OperationId, Send(reader)));
    }

    // ---------------------------------------------------------------- 5: what a recovery lost

    private static EngineeringRun Planned()
    {
        var run = NewRun();
        Assert.True(Scheduler().Apply(run, new SubmitPlan("p1", 0, Plan("a")), T0).Ok);
        return run;
    }

    private static ChildRef Linked(RepairIntent intent, string outcome = RepairOutcome.Reserved)
    {
        var (child, problem) = ChildRef.Of(intent);
        Assert.True(child != null, problem);
        child!.Outcome = outcome;
        return child;
    }

    [Fact]
    public void After_a_recovery_nothing_is_reserved_until_the_runs_were_asked_and_nothing_is_watched_until_the_person_says()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        var link = FactFixtures.Link();
        Ok(Set(journal, link, WatchState.Watching, PrPolicy.PublishRepairs));   // leave to repair is the person's to give (since the second review)
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        // The last change is lost. It may have been the person stopping the watch, or a repair being reserved: the copy can't say.
        var whole = File.ReadAllBytes(journal.Path);
        File.WriteAllBytes(journal.Path, whole[..(whole.Length / 2)]);

        var recovered = journal.Read().State;
        Assert.NotNull(recovered.Recovered);
        Assert.True(recovered.Unreconciled);
        var watch = recovered.Watch(link.Fingerprint)!;
        Assert.Equal((WatchState.Held, PrPolicy.PublishRepairs), (watch.State, watch.Policy));
        Assert.False(string.IsNullOrWhiteSpace(watch.Why));

        // Two repairs a parent run holds that this journal has never heard of: one whose child may be running, one that ended.
        var lost = FactFixtures.Intent();
        var ended = lost with { IntentId = "intent-7", ChildRunId = "run7", Reservations = ["reservation-7"], Attempt = 7 };
        var unrelated = lost with { IntentId = "intent-9", ChildRunId = "run9", Reservations = ["reservation-9"], Head = lost.Base, Feedback = [new FeedbackRef(FeedbackKind.Check, "900", "1")], Scope = ["docs/"] };

        // Nothing is reserved before the runs were asked what they hold: not even something unrelated.
        Assert.Contains("Reconcile", Refused(JournalCode.Recovering, journal.Reserve(unrelated)).Message);
        Refused(JournalCode.Recovering, journal.Acknowledge(Acting(JournalActs.Acknowledge)));
        // Nothing unattended goes on by itself: only the person sets a watch going again.
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Watching, PrPolicy.PublishRepairs));
        Refused(JournalCode.PersonOnly, journal.Watch(link, WatchState.Watching, PrPolicy.Observe, how: new JournalWrite(ReferenceActor.Host, "resume-1")));
        // Nor does whoever reads for it go on meanwhile: every write for the held watch is refused, under a lease as without one.
        var reader = Taken(journal.Acquire("watch", "window-a", Ttl));
        Refused(JournalCode.PersonOnly, journal.Renew(reader, link.Fingerprint));
        Refused(JournalCode.PersonOnly, journal.Cursor("page", 2, "second", new JournalWrite(Under: reader, Watch: link.Fingerprint)));
        // And "the runs hold no repairs" is not taken from whoever asks (third review): the journal stays as it is.
        Refused(JournalCode.PersonOnly, journal.Reconcile([]));
        Assert.True(journal.Read().State.Unreconciled);
        Ok(journal.Watch(link, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed."));   // stopping it is anyone's

        Ok(journal.Reconcile([Linked(lost), Linked(ended, RepairOutcome.Repaired)]));
        Assert.False(journal.Read().State.Unreconciled);
        // The lost repair is reserved again only as the run has it: the same failure under new ids would be a second child.
        var asNew = Refused(JournalCode.Recovering, journal.Reserve(lost with { IntentId = "intent-2", ChildRunId = "run3", Reservations = ["reservation-2"] }));
        Assert.Equal(lost.IntentId, asNew.Subject);
        Refused(JournalCode.Forgotten, journal.Reserve(ended));
        Ok(journal.Reserve(lost));
        Ok(journal.Reserve(unrelated));
        Assert.Equal(2, journal.Read().State.Repairs.Count);

        // That it was recovered stays said until the person has seen it.
        Assert.NotNull(journal.Read().State.Recovered);
        Refused(JournalCode.PersonOnly, journal.Acknowledge(null!));
        Ok(journal.Acknowledge(Acting(JournalActs.Acknowledge)));
        Assert.Null(journal.Read().State.Recovered);
        Assert.True(Ok(journal.Acknowledge(Acting(JournalActs.Acknowledge))).Replayed);
        Ok(Set(journal, link, WatchState.Watching, PrPolicy.Observe));
    }

    // ---------------------------------------------------------------- 6: an older file beside a newer copy

    [Fact]
    public void An_older_journal_put_back_beside_a_newer_copy_is_not_gone_on_from()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Open(temp, clock);
        var push = FactFixtures.PushIntent();
        Ok(journal.Prepare(push, Sender(journal)));
        var older = File.ReadAllBytes(journal.Path);   // revision 1: kept, and not sent
        Ok(journal.Dispatching(push.OperationId, AtSend(Send(journal), push)));      // revision 2
        Ok(journal.Cursor("page", 1, "first", Any(journal)));         // revision 3, with revision 2 as the copy before it
        // The file is put back as it was at revision 1 (a restore, a sync, a second machine): whole, with a digest that holds.
        File.WriteAllBytes(journal.Path, older);

        var view = Open(temp, clock).Read();
        Assert.Null(view.Problem);
        Assert.Contains("older", view.State.Recovered);
        Assert.True(view.State.Revision > 3);
        Assert.Equal(DispatchStatus.Unknown, view.State.Action(push.OperationId)!.Status);
        // It was sent. Nobody is told to send it again: not while the recovery is neither looked into nor seen, and not after.
        // (Asked for the watch, the answer is that the recovery holds that watch; asked under the lease alone, that the journal is recovering.)
        Refused(JournalCode.PersonOnly, Open(temp, clock).Dispatching(push.OperationId, Send(Open(temp, clock))));
        Refused(JournalCode.Recovering, Open(temp, clock).Dispatching(push.OperationId, Send(Open(temp, clock)) with { Watch = null }));
        Refused(JournalCode.PersonOnly, journal.Reconcile([]));   // that no run holds a repair is the person's to say (third review)
        Ok(journal.Reconcile([], noRepairs: Acting(JournalActs.Reconcile)));
        Ok(journal.Acknowledge(Acting(JournalActs.Acknowledge)));
        Refused(JournalCode.WrongState, Open(temp, clock).Dispatching(push.OperationId, Send(Open(temp, clock)) with { Watch = null }));
        Assert.Single(Directory.GetFiles(journal.Folder, EngineeringJournal.FileName + ".corrupt-*"));
    }

    // ---------------------------------------------------------------- 7: a reader while a writer saves

    /// <summary>The journal's file and the copy before it, open as a reader has them: sharing everything, which on Windows still keeps the one from being replaced by a move and the other's name from being used again while it is open.</summary>
    private static IDisposable[] HeldAsAReaderHolds(EngineeringJournal journal) =>
    [
        new FileStream(journal.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete),
        new FileStream(journal.Path + ".bak", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete),
    ];

    [Fact]
    public void A_save_waits_out_a_reader_that_has_the_files_open_for_a_moment()
    {
        using var temp = new TempFolder();
        var files = new SeamFiles();
        var journal = Open(temp, files.Clock, files);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));   // now there is a copy before it too

        // Another window is in the middle of reading both files, and is done when the save has waited three times. (The
        // save's own waiting lets it go: no clock of the system's is raced.)
        var held = HeldAsAReaderHolds(journal);
        files.OnSleep = f =>
        {
            if (f.Pauses == 3) foreach (var h in held) h.Dispose();
        };
        var saved = journal.Cursor("page", 3, "third", Any(journal));
        foreach (var h in held) h.Dispose();

        Ok(saved);
        if (OperatingSystem.IsWindows()) Assert.Equal(3, files.Pauses);   // elsewhere an open file is in nobody's way, and nothing was waited for
        var view = Open(temp).Read();
        Assert.Equal((null, null, 3L, "third"), (view.Problem, view.State.Recovered, view.State.Cursor("page")!.Sequence, view.State.Cursor("page")!.Value));
        // The copy is the journal as it was before this save, whole, and nothing half written is left.
        Assert.Contains("second", File.ReadAllText(journal.Path + ".bak"));
        Assert.DoesNotContain(Directory.GetFiles(journal.Folder), f => f.EndsWith(".tmp"));
    }

    // Only Windows keeps a file that is open from being replaced; elsewhere the save above goes through at once, and this is reported as not run.
    [WindowsFact]
    public void A_save_that_is_kept_out_all_along_says_so_after_a_while_and_leaves_the_journal_as_it_was()
    {
        using var temp = new TempFolder();
        var files = new SeamFiles();
        var journal = Open(temp, files.Clock, files);
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
        var (before, copy) = (File.ReadAllBytes(journal.Path), File.ReadAllBytes(journal.Path + ".bak"));

        var held = HeldAsAReaderHolds(journal);
        var refused = journal.Cursor("page", 3, "third", Any(journal));
        foreach (var h in held) h.Dispose();

        // Not at the first refusal, and not for ever: it waited as long as a save waits (two seconds, by the pauses it asked for), and then said it wasn't saved.
        Assert.False(refused.Ok);
        Assert.Contains(refused.Code, new[] { JournalCode.Denied, JournalCode.NotSaved });
        Assert.InRange(files.Slept, JournalFiles.Wait, JournalFiles.Wait + TimeSpan.FromMilliseconds(50));
        output.WriteLine($"refused as {refused.Code} after {files.Slept.TotalMilliseconds:0} ms of waiting: {refused.Message}");
        // Neither file is changed, lost or half written, and the next save goes through.
        Assert.Equal(before, File.ReadAllBytes(journal.Path));
        Assert.Equal(copy, File.ReadAllBytes(journal.Path + ".bak"));
        Assert.Equal(2, Open(temp).Read().State.Cursor("page")!.Sequence);
        Ok(journal.Cursor("page", 3, "third", Any(journal)));
        Assert.Null(Open(temp).Read().State.Recovered);
    }

    [Fact]
    public async Task Reading_while_another_window_saves_gives_the_journal_before_the_change_or_after_it()
    {
        using var temp = new TempFolder();
        var writer = Open(temp);
        Ok(writer.Cursor("page", 0, "value", Any(writer)));
        var done = false;
        var failures = new List<string>();
        var readers = Enumerable.Range(0, 12).Select(_ => Task.Run(() =>
        {
            var (reader, last, reads) = (Open(temp), 0L, 0);
            while (!Volatile.Read(ref done) || reads < 50)
            {
                try
                {
                    var view = reader.Read();
                    reads++;
                    if (view.Problem != null || view.State.Recovered != null || view.State.Revision < last || view.State.Cursor("page") == null) lock (failures) failures.Add($"{view.Problem} {view.State.Recovered} {view.State.Revision} after {last}");
                    last = view.State.Revision;
                }
                catch (Exception ex) { lock (failures) failures.Add(ex.GetType().Name + ": " + ex.Message); }
            }
            return reads;
        })).ToList();

        try
        {
            for (var i = 1; i <= 400; i++) Ok(writer.Cursor("page", i, "value", Any(writer)));
        }
        finally { Volatile.Write(ref done, true); }
        var read = (await Task.WhenAll(readers)).Sum();

        output.WriteLine($"{read} reads against 400 saves, {failures.Count} of them not the journal before or after");
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(5)));
    }

    // ---------------------------------------------------------------- 10: credentials, and what a refusal says back

    public static TheoryData<string> Secrets => new()
    {
        "x_ghp_0123456789abcdefghijklmnopqrstuvwxyzAB", "Bearer abcdefghijklmnop12345678", "Authorization: token abcdef1234567890abcd", "glpat-abcdefghij1234567890",
        "password=hunter2hunter2", "https://example.test/callback?page=2&access_token=abcdefgh12345678",
    };

    [Theory]
    [MemberData(nameof(Secrets))]
    public void Nothing_in_these_shapes_is_kept_or_said_back(string secret)
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var (push, repair, go) = (FactFixtures.PushIntent(), FactFixtures.Intent(), Invocation(Planned()));
        Sender(journal);
        var asOpened = File.ReadAllText(journal.Path);   // as the fixture opens it, with the leases the refused calls are asked under

        var refusals = new[]
        {
            journal.Cursor("page", 1, secret, Any(journal)), journal.Cursor("page", 1, "first", new JournalWrite("host", secret, Under: Any(journal).Under)),
            journal.Watch(FactFixtures.Link(), WatchState.Paused, PrPolicy.Observe, "It answered: " + secret),
            // Inside a record, where it is written as JSON (an ampersand is not one there).
            journal.Prepare(push with { Decisions = [.. push.Decisions, "decided on " + secret] }, Sender(journal)),
            journal.Reserve(repair with { Superseded = secret }),
            // In a place where the record itself would refuse it: the credential is found first, and the refusal doesn't quote it.
            journal.ReserveInvocation(go with { Purpose = secret }), journal.Reserve(repair with { Policy = secret }), journal.Prepare(push with { Operation = secret }, Sender(journal)),
            journal.EndInvocation("reservation-app-1", InvocationState.Interrupted, why: secret), journal.Repair("intent-1", RepairOutcome.Superseded, secret),
            journal.Settle(push.OperationId, DispatchStatus.Failed, token: "t", hostAnswer: secret),
        };
        foreach (var refused in refusals)
        {
            Refused(JournalCode.Sensitive, refused);
            Assert.DoesNotContain(secret, refused.Message);
        }
        Assert.Equal(asOpened, File.ReadAllText(journal.Path));   // nothing of any of them was written
    }

    [Fact]
    public void A_refusal_names_what_is_wrong_and_never_quotes_it()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        const string odd = "an-odd-value-nobody-knows-to-be-a-secret";
        var (push, repair, go) = (FactFixtures.PushIntent(), FactFixtures.Intent(), Invocation(Planned()));

        foreach (var refused in new[]
                 {
                     journal.ReserveInvocation(go with { Purpose = odd }), journal.ReserveInvocation(go with { State = odd }), journal.Reserve(repair with { Policy = odd }),
                     journal.Reserve(repair with { Outcome = odd }), journal.Prepare(push with { Operation = odd }, Sender(journal)), journal.Prepare(push with { Status = odd }, Sender(journal)),
                     journal.Watch(FactFixtures.Link() with { HeadRef = odd }, WatchState.Watching, PrPolicy.Observe),
                 })
        {
            Refused(JournalCode.Invalid, refused);
            Assert.DoesNotContain(odd, refused.Message);
        }
    }
}

/// <summary>What the review found of the temporary store.</summary>
public class EngineeringJournalTempStoreReviewTests
{
    // The journal as these tests work in it: begun by the person, and with the lease of Any taken (see Journals.Opened).
    private static EngineeringJournal Open(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null) => Opened(temp, clock, files, wait);

    private static byte[] Words(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>Files that can't be read for a while (another program has them, or the system says no).</summary>
    private sealed class Unreadable : JournalFiles
    {
        public Exception? Fail { get; set; }
        public override byte[]? Read(string path) => Fail != null ? throw Fail : base.Read(path);
    }

    /// <summary>Files as they are anywhere: a folder is made for this account alone wherever it lies, also under the account's own folder.</summary>
    private sealed class ElsewhereFiles : JournalFiles;

    [Fact]
    public void An_entry_that_cannot_be_read_just_now_is_not_deleted_for_it()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var files = new Unreadable();
        var store = new EngineeringTempStore(temp.Path, clock, files);
        var entry = store.Put("reply-draft", Words("still here"), TimeSpan.FromMinutes(10));

        foreach (var failure in new Exception[] { new IOException("The process cannot access the file because it is being used by another process."), new UnauthorizedAccessException("Access to the path is denied.") })
        {
            files.Fail = failure;
            // Not "there is nothing": that it couldn't be read is said, and it is left where it is.
            Assert.Throws(failure.GetType(), () => store.Read(entry.Id));
            Assert.Throws(failure.GetType(), () => store.Find(entry.Id));
            Assert.Equal(0, store.Sweep());
            Assert.Single(Directory.GetFiles(store.Folder));
        }
        files.Fail = null;
        Assert.Equal("still here", Encoding.UTF8.GetString(store.Read(entry.Id)!));
    }

    [Fact]
    public void A_clock_stepped_back_a_little_destroys_nothing_and_one_set_far_back_hands_nothing_out()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var entry = new EngineeringTempStore(temp.Path, clock).Put("reply-draft", Words("another window's"), TimeSpan.FromMinutes(10));
        var other = new EngineeringTempStore(temp.Path, clock);

        // The clock is corrected by half a minute, as clocks are. To another window the entry was now made in the future.
        clock.Set(T0.AddSeconds(-30));
        Assert.Equal("another window's", Encoding.UTF8.GetString(other.Read(entry.Id)!));

        // Set back an hour, the time of day can't say how old the entry is: it is not handed out, and not destroyed either.
        clock.Set(T0.AddHours(-1));
        Assert.Null(other.Read(entry.Id));
        Assert.Equal(0, other.Sweep());
        Assert.Single(Directory.GetFiles(other.Folder));
        // The clock is put right: there it is, until its time has passed.
        clock.Set(T0);
        clock.Pass(TimeSpan.FromMinutes(5));
        Assert.NotNull(other.Read(entry.Id));
        clock.Pass(TimeSpan.FromMinutes(5));
        Assert.Null(other.Read(entry.Id));
        Assert.Empty(Directory.GetFiles(other.Folder));

        // A clock more than a day behind what wrote an entry vouches for nothing: clearing out removes it, so nothing outlives the longest it may be kept by more than that.
        var late = new EngineeringTempStore(temp.Path, clock).Put("reply-draft", Words("x"), TimeSpan.FromMinutes(10));
        clock.Set(late.CreatedAt - EngineeringTempStore.MaxLifetime - TimeSpan.FromMinutes(5));
        Assert.Equal(1, other.Sweep());
    }

    private static string Checkout(TempFolder temp)
    {
        var checkout = Path.Combine(temp.Path, "repo");
        Directory.CreateDirectory(Path.Combine(checkout, ".git"));
        Directory.CreateDirectory(Path.Combine(checkout, "data"));
        return checkout;
    }

    private static void IsInside(string dataFolder, string checkout)
    {
        var through = new EngineeringTempStore(dataFolder, new JournalClock(T0));
        Assert.Contains("inside", Assert.Throws<InvalidOperationException>(() => through.Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1), [checkout])).Message);
        Assert.False(Directory.Exists(Path.Combine(checkout, "data", EngineeringTempStore.FolderName)));
    }

    // Reported as not run, with the reason, where no link can be made that the system goes through.
    [LinkFact]
    public void A_store_reached_through_a_link_into_a_checkout_is_inside_it()
    {
        using var temp = new TempFolder();
        var checkout = Checkout(temp);
        var link = Path.Combine(temp.Path, "profile");
        Assert.True(EngineeringJournalReviewTests.TryLink(link, Path.Combine(checkout, "data")));
        IsInside(link, checkout);
    }

    [SubstFact]
    public void A_store_under_a_drive_letter_that_stands_for_a_checkout_is_inside_it()
    {
        using var temp = new TempFolder();
        var checkout = Checkout(temp);
        using var drive = EngineeringJournalReviewTests.TrySubst(checkout, out var root);
        Assert.True(drive != null, "subst needs no rights on Windows: a drive should have been had.");
        IsInside(root + "data", checkout);
    }

    [Fact]
    public void The_store_knows_its_own_repository_whatever_it_is_told()
    {
        using var temp = new TempFolder();
        var checkout = Checkout(temp);
        var clock = new JournalClock(T0);

        // Told which repository it serves, the store refuses by itself, whatever the caller passes; a folder inside the repository is as much inside.
        var knowing = new EngineeringTempStore(Path.Combine(checkout, "data"), clock, repository: Path.Combine(checkout, "data"));
        Assert.Contains("inside", Assert.Throws<InvalidOperationException>(() => knowing.Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1))).Message);
        Assert.False(Directory.Exists(knowing.Folder));
        Assert.NotNull(new EngineeringTempStore(Path.Combine(temp.Path, "apart"), clock, repository: checkout).Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void Outside_the_accounts_own_folder_the_folders_are_for_this_account_only()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var store = new EngineeringTempStore(temp.Path, clock, new ElsewhereFiles());
        var journal = Open(temp, clock, new ElsewhereFiles());
        if (!OperatingSystem.IsWindows())
        {
            // A folder that is there already and open to others is closed to them.
            foreach (var folder in new[] { store.Folder, journal.Folder })
            {
                Directory.CreateDirectory(folder);
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
        }
        store.Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1));
        Ok(journal.Cursor("page", 1, "first", Any(journal)));

        foreach (var folder in new[] { store.Folder, journal.Folder })
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
                continue;
            }
            // Nothing is inherited from the folder above, and the only one named is this account.
            var acl = new DirectoryInfo(folder).GetAccessControl();
            var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            var rules = acl.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
            Assert.True(acl.AreAccessRulesProtected, folder);
            Assert.NotEmpty(rules);
            Assert.All(rules, r => Assert.Equal((me, System.Security.AccessControl.AccessControlType.Allow), (r.IdentityReference, r.AccessControlType)));
        }
        // And it still works for this account.
        Assert.Equal(Base + 1, Open(temp, clock).Read().State.Revision);
    }
}
