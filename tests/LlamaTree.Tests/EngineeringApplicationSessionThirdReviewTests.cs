using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Tests;

/// <summary>What the third review of the session host found: each held to here, failing against the code as it stood.</summary>
public partial class EngineeringApplicationSessionTests
{
    // ---------------------------------------------------------------- 1: an object that stands in for another

    [BookingSampleFact]
    public async Task A_repository_where_one_object_stands_in_for_another_is_refused_and_one_that_comes_to_be_so_is_not_vouched_for()
    {
        var host = Host();
        var request = await RequestAsync();
        var other = await CommitWithAsync("base", ("100644", "put-in-by-a-replace-ref.txt", "not the commit's"));
        var itsTree = Git(null, "rev-parse", request.Commit + "^{tree}");

        // A replace ref names another commit in the place of the one asked for: git, asked plainly, would give that one's files. Nothing is copied out at all.
        Git(null, "replace", request.Commit, other);
        try
        {
            var refused = await RefusedAsync(host, request);
            Assert.Equal(AppSessionReason.StandIn, refused.Reason);
            Assert.Null(refused.Build);
            Assert.True(!Directory.Exists(host.Store.Folder) || !Directory.EnumerateFileSystemEntries(host.Store.Folder).Any(), "Something was made for a session in a repository that has a stand-in.");
        }
        finally { Git(null, "replace", "-d", request.Commit); }

        // One that is put there while the go is under way: the copy was the commit's own, and the go is still not vouched for, because nobody saw when it came.
        request = await RequestAsync();
        try
        {
            var report = await RunAsync(host, request, (_, _) => { Git(null, "replace", request.Commit, other); return Task.CompletedTask; });
            Say(report);
            Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.StandIn), (report.Outcome, report.Reason));
            Assert.True(report.Go == null && host.Vouched(report.Go) == null);
            Assert.Equal(itsTree, report.Build!.Tree);
            Assert.Equal((itsTree, (string?)AppSession.OtherTrouble), (host.Started(report)?.Tree, host.Started(report)?.Trouble));
            NothingLeft(host, report);
        }
        finally { Git(null, "replace", "-d", request.Commit); }
    }

    // ---------------------------------------------------------------- 2: the host's key

    /// <summary>Who else than this account may use <paramref name="path"/>, in words; null when nobody: on Windows a list of its own (nothing inherited) that names this account alone, elsewhere a mode for its owner alone.</summary>
    private static string? Others(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(path);
            return (mode & ~(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute)) == 0 ? null : mode.ToString();
        }
        FileSystemSecurity acl = Directory.Exists(path) ? new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl();
        var me = WindowsIdentity.GetCurrent().User!;
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        if (!acl.AreAccessRulesProtected) return "it inherits who may use it: " + string.Join(", ", rules.Select(r => r.IdentityReference + (r.IsInherited ? " (inherited)" : "")));
        return rules.Count > 0 && rules.All(r => r.IdentityReference.Equals(me) && r.AccessControlType == AccessControlType.Allow) ? null : string.Join(", ", rules.Select(r => r.IdentityReference.ToString()));
    }

    /// <summary>Lets everyone on this computer read <paramref name="file"/>, as a file made where others may read would be.</summary>
    private static void OpenToOthers(string file)
    {
        if (!OperatingSystem.IsWindows()) { File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead); return; }
        var info = new FileInfo(file);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.Read, AccessControlType.Allow));
        info.SetAccessControl(acl);
    }

    /// <summary>Keeps <paramref name="path"/> for this account alone, as the host keeps what is its own.</summary>
    private static void KeepToMyself(string path)
    {
        var folder = Directory.Exists(path);
        if (!OperatingSystem.IsWindows()) { File.SetUnixFileMode(path, folder ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute : UnixFileMode.UserRead | UnixFileMode.UserWrite); return; }
        var me = WindowsIdentity.GetCurrent().User!;
        if (folder)
        {
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).SetAccessControl(acl);
        }
        else
        {
            var acl = new FileSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(acl);
        }
    }

    private static AppGoObserved AGo(string invocation, long sequence) => new(invocation, "s-0000000000000001", new string('a', 40), "sha256:" + new string('b', 64), "sha256:" + new string('c', 64), "")
    {
        Tree = new string('d', 40), Profile = "booking-service", Identity = "sha256:" + new string('e', 64), Cleanup = AppCleanup.Complete, Purpose = CheckPurpose.Candidate,
        RunId = "run-1", TaskId = "task-1", AttemptId = "attempt-1", Sequence = sequence,
    };

    [BookingSampleFact]
    public async Task The_hosts_key_is_kept_for_this_account_alone_and_one_that_others_may_read_is_not_taken()
    {
        // The key the host makes, and the folder it is in: for this account alone, by a list of their own, wherever the folder lies (under the account's own folder too).
        var host = Host();
        var made = host.Store.Key();
        var file = Path.Combine(host.Store.Host, "sessions.key");
        Assert.Equal(32, made.Length);
        Assert.True(Others(host.Store.Host) == null, "The host's folder: " + Others(host.Store.Host));
        Assert.True(Others(file) == null, "The key: " + Others(file));
        Assert.True(host.Vouched(host.Vouch(AGo("go-real", 5))) != null);

        // A file of the right length that was there before the host made one, where others may read it: not taken for the key. Nothing is vouched for with it, a go signed
        // with what it holds is not the host's, and nothing is prepared, said in words.
        var planted = Path.Combine(temp.Path, "planted host");
        Directory.CreateDirectory(planted);
        var known = new byte[32];
        File.WriteAllBytes(Path.Combine(planted, "sessions.key"), known);
        OpenToOthers(Path.Combine(planted, "sessions.key"));
        var other = new AppSessions(Path.Combine(temp.Path, "planted sessions"), planted, null, GitOptions());
        var refusedKey = Assert.ThrowsAny<IOException>(() => other.Store.Key());
        said.WriteLine(refusedKey.Message);
        Assert.Contains("sessions.key", refusedKey.Message);
        Assert.ThrowsAny<IOException>(() => other.Vouch(AGo("go-real", 5)));
        var forged = AGo("go-the-host-never-ran", 7);
        forged = forged with { Check = AppSessionStore.Check(known, "appGo", forged.Signed().ToJsonString()) };
        Assert.True(other.Vouched(forged) == null && !other.Vouches(forged), "A go signed with a key anyone could read was taken for the host's.");
        Assert.Equal(known, File.ReadAllBytes(Path.Combine(planted, "sessions.key")));   // and it is not replaced by itself: someone has to look
        var session = await PrepareAsync(other, await RequestAsync());
        var report = session.Collect();
        Say(report);
        Assert.Equal(AppSessionOutcome.Unavailable, report.Outcome);
        Assert.Contains("sessions.key", report.Why);
        await session.StopAsync();

        // The same file kept for this account alone, as the host itself would have made it, is the key.
        var kept = Path.Combine(temp.Path, "kept host");
        Directory.CreateDirectory(kept);
        KeepToMyself(kept);
        var mine = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        File.WriteAllBytes(Path.Combine(kept, "sessions.key"), mine);
        KeepToMyself(Path.Combine(kept, "sessions.key"));
        Assert.Equal(mine, new AppSessions(Path.Combine(temp.Path, "kept sessions"), kept, null, GitOptions()).Store.Key());
    }

    // ---------------------------------------------------------------- 3: the host's count of its goes

    [Fact]
    public void The_hosts_count_of_goes_never_goes_backwards()
    {
        // An installation with nothing in it yet begins at one.
        var fresh = new AppSessions(Path.Combine(temp.Path, "fresh sessions"), Path.Combine(temp.Path, "fresh host"), null, GitOptions());
        Assert.Equal(1, fresh.Store.NextGo());

        var host = Host();
        host.Store.Key();   // an installation that has been used: its key is there, and its count with it
        var path = Path.Combine(host.Store.Host, "goes.count");
        Assert.Equal(new long[] { 1, 2, 3 }, new[] { host.Store.NextGo(), host.Store.NextGo(), host.Store.NextGo() });
        var last = 3L;
        void Later(string after, AppSessions? window = null)
        {
            // Asked of a window made now, which remembers nothing: what it goes by is what is kept.
            var next = (window ?? Host()).Store.NextGo();
            Assert.True(next > last, $"After {after} the next go was {next}, and an earlier one was {last}.");
            Assert.Equal(next.ToString(System.Globalization.CultureInfo.InvariantCulture), File.ReadAllText(path));
            last = next;
        }
        // As a LlamaTree that ended while it was writing the count would leave it, were it written in place: there, and empty.
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Write)) file.SetLength(0);
        Later("the count was left empty");
        Later("one more go");
        File.Delete(path);
        Later("the count was removed");
        File.WriteAllText(path, "12x");
        Later("the count held something that is no number");
        File.WriteAllText(path, "7\n");
        Later("the count held a small number and a line's end");
        Later("one more go", host);

        // Two windows of one installation, counting at the same time: every go has a number of its own, each later than what was there.
        var other = Host();
        var seen = new System.Collections.Concurrent.ConcurrentBag<long>();
        Parallel.For(0, 200, i => seen.Add((i % 2 == 0 ? host : other).Store.NextGo()));
        Assert.Equal(200, seen.Distinct().Count());
        Assert.True(seen.Min() > last);
        // Nothing of a count half written is left beside it.
        Assert.Empty(Directory.EnumerateFiles(host.Store.Host).Where(f => f.EndsWith(".new", StringComparison.Ordinal)));
    }

    // ---------------------------------------------------------------- 4: what the host says it saw of the application

    [BookingSampleFact]
    public async Task Time_the_host_spends_listing_the_copy_is_not_the_applications()
    {
        // The session's own clock, as if the host's own listing of the copy, once the application had said who it is, took what was left of the time for starting.
        var (sawStartup, listedWhileReadying) = (false, false);
        var host = new AppSessions(Sessions, HostData, null, GitOptions())
        {
            Clock = (what, really) =>
            {
                if (what == "startup")
                {
                    if (listedWhileReadying) return TimeSpan.FromHours(1);
                    sawStartup = true;
                    return really;
                }
                if (what == "list" && sawStartup) listedWhileReadying = true;
                return really;
            },
        };
        var report = await RunAsync(host, await RequestAsync(), Nothing);
        Say(report);
        Assert.True(listedWhileReadying);
        // It answered who it is within its time: it was ready, and the go is whole.
        Assert.True(report.Outcome == AppSessionOutcome.Ok && report.Readiness?.Echoed == true, report.Why);
        Assert.True(host.Vouched(report.Go) != null && host.Started(report)?.Trouble == null);
        NothingLeft(host, report);
    }

    [BookingSampleFact]
    public async Task A_port_that_cant_be_had_and_a_listener_nobody_can_name_are_not_said_against_the_application()
    {
        // The port the go was given is held by something that does not listen on it, so the system's list of listeners shows nothing there; the application can't have it and ends.
        using (var holder = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true })
        {
            holder.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            var port = ((IPEndPoint)holder.LocalEndPoint!).Port;
            // On Unix a second bind can succeed until the first socket listens. Hold the port
            // for real and model just the missing entry in the system's listener table.
            if (!OperatingSystem.IsWindows()) holder.Listen(1);
            Assert.False(AppSessionNative.Free(port));
            var host = new AppSessions(Sessions, HostData, null, GitOptions())
            {
                PortCheck = false,   // taken between the look and the start
                Listeners = OperatingSystem.IsWindows() ? null : (_, _) => new AppListenerSeen(AppListener.None, []),
            };
            var request = (await RequestAsync()) with { Port = port };
            var report = await RunAsync(host, request, Nothing);
            Say(report);
            Assert.Equal((AppSessionOutcome.Unavailable, AppSessionReason.PortUnavailable), (report.Outcome, report.Reason));
            StartedAs(host, report, request, AppSession.OtherTrouble);
            NothingLeft(host, report, itsPort: false);
        }

        // This computer won't say who listens on the application's port, and the application never says who it is: with neither, nothing is known of it, and nothing is said against it.
        {
            var host = new AppSessions(Sessions, HostData, null, GitOptions())
            {
                Listeners = (_, _) => new AppListenerSeen(AppListener.Unknown, [], "The test says the system gave no list."),
                Challenged = _ => "notYet",
            };
            var request = await RequestAsync(limits: Limits with { Startup = TimeSpan.FromSeconds(4) });
            var report = await RunAsync(host, request, Nothing);
            Say(report);
            Assert.Equal((AppSessionOutcome.Inconclusive, AppSessionReason.ListenerUnknown), (report.Outcome, report.Reason));
            StartedAs(host, report, request, AppSession.OtherTrouble);
            NothingLeft(host, report);
        }
    }

    // ---------------------------------------------------------------- 5: what is set aside, when its file can't be read

    [BookingSampleFact]
    public async Task While_a_file_among_what_is_set_aside_cant_be_read_nothing_is_prepared()
    {
        var host = Host();
        var request = await RequestAsync();
        host.Store.Quarantine("scenario:" + request.Pinned.Spec.Id, "s-00000000000000e1", "An earlier session of this scenario could not be put away.");
        Assert.Equal(AppSessionReason.Quarantined, (await RefusedAsync(host, request)).Reason);
        // Cut short, as by a disk that filled or a process that wrote over it: what it set aside can't be told any more, so it may be anything.
        var file = Directory.EnumerateFiles(Path.Combine(host.Store.Host, "quarantine"), "*.json").Single();
        File.WriteAllText(file, "{\"resource\":\"scenario:");
        Assert.Equal([AppSessionStore.UnreadableAside], host.Store.Quarantined().Select(q => q.Resource));
        var refused = await RefusedAsync(host, await RequestAsync());
        Assert.Equal(AppSessionReason.Quarantined, refused.Reason);
        Assert.Contains("can't be read", refused.Why);
        // A build made once is prepared no more than a go is.
        await using var build = await host.BuildOnceAsync(Asked(await RequestAsync()));
        Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.Quarantined), (build.Report.Outcome, build.Report.Reason));
        Assert.Null(build.Report.Build);
        // When a person has looked and taken the file away, it goes on.
        File.Delete(file);
        var session = await PrepareAsync(host, await RequestAsync());
        Assert.Equal(AppSessionStage.Prepared, session.Stage);
        await session.StopAsync();
    }

    // ---------------------------------------------------------------- 6: an argument as the builder will see it

    [Fact]
    public void An_argument_is_looked_at_as_the_builder_will_see_it_without_its_quotes_and_never_with_an_escape_in_it()
    {
        var (root, copy) = (Path.Combine(temp.Path, "root"), Path.Combine(temp.Path, "root", "copy"));
        Directory.CreateDirectory(Path.Combine(copy, "sub"));
        var elsewhere = Path.Combine(temp.Path, "elsewhere", "x");
        string Of(string argument) => AppSession.Outside(new AppCommand(Dotnet.Value.Name, [argument], Dotnet.Value.Digest), "It", root, copy)?.Reason ?? "allowed";
        var rows = new (string Argument, string Expected)[]
        {
            // A character written as a percent sign and two hexadecimal digits is one MSBuild turns back into the character: "..", a separator, a drive's colon.
            ("-p:OutDir=%2e%2e%5C%2e%2e%5Cout", AppSessionReason.Expansion),
            ("-p:OutDir=..%5C..%5Cout", AppSessionReason.Expansion),
            ("-p:OutDir=C%3A%5CUsers%5CPublic%5Cx", AppSessionReason.Expansion),
            ("-p:OutDir=sub%2Fout", AppSessionReason.Expansion),
            ("-p:Note=%7e", AppSessionReason.Expansion),
            // Quotes are not part of what the builder is given: around the whole, around a part, in the middle of a name.
            ("-o\"" + elsewhere + "\"", AppSessionReason.OutputOutsideRoot),
            ("-p:OutDir=\"" + elsewhere + "\"", AppSessionReason.OutputOutsideRoot),
            ("\"-p:OutDir=" + elsewhere + "\"", AppSessionReason.OutputOutsideRoot),
            ("-p:OutDir=" + elsewhere[..3] + "\"" + elsewhere[3..] + "\"", AppSessionReason.OutputOutsideRoot),
            ("-p:OutDir=" + elsewhere.Insert(elsewhere.Length - 2, "\""), AppSessionReason.OutputOutsideRoot),
            ("-p:OutDir=sub/\"..\"/../../x", AppSessionReason.EscapingPath),
            ("-p:OutDir=sub/.\"\"./../../x", AppSessionReason.EscapingPath),
            // A file of more arguments, however it is quoted.
            ("\"@more.rsp\"", AppSessionReason.ResponseFile),
            ("'@more.rsp'", AppSessionReason.ResponseFile),
            ("@\"more.rsp\"", AppSessionReason.ResponseFile),
            ("\"-rsp:more.rsp\"", AppSessionReason.ResponseFile),
            ("-\"rsp\":more.rsp", AppSessionReason.ResponseFile),
            // Something to be filled in later, with a quote in the way.
            ("-p:OutDir=$\"(\"Elsewhere)", AppSessionReason.Expansion),
            ("-p:OutDir=%\"TEMP\"%", AppSessionReason.Expansion),
            // And what stays allowed: a percent sign that begins no escape, a quoted path inside the session's folder.
            ("-p:Label=100%", "allowed"),
            ("-p:Label=5%zz", "allowed"),
            ("-p:OutDir=\"" + Path.Combine(copy, "sub", "out") + "\"", "allowed"),
            ("-p:OutDir=sub/\"out\"", "allowed"),
        };
        var wrong = rows.Where(r => Of(r.Argument) != r.Expected).Select(r => $"{r.Argument}: {Of(r.Argument)}, and it is to be {r.Expected}").ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // ---------------------------------------------------------------- 7: the journal's leave, asked again

    /// <summary>The journal loses its last change and is brought back from the copy before it: it gives no leave until someone has looked.</summary>
    private static void LoseTheLastChange(EngineeringJournal journal)
    {
        var whole = File.ReadAllBytes(journal.Path);
        File.WriteAllBytes(journal.Path, whole[..(whole.Length / 2)]);
        var view = journal.Read();
        Assert.True(view.State.Recovered != null || view.State.Unreconciled || view.Problem != null, "The test's journal was to be one that gives no leave.");
    }

    [BookingSampleFact]
    public async Task The_journals_leave_is_asked_again_before_the_builder_is_started_and_before_the_copy_is_written()
    {
        var journal = new EngineeringJournal(Path.Combine(temp.Path, "data"), "sessions-test");
        // A session that was prepared while the journal gave leave, and is built when it no longer does: the builder is not started.
        {
            var host = Host(journal);
            var reserved = await CandidateAsync("reservation-1");
            Assert.True(journal.ReserveInvocation(Reserved(reserved, "reservation-1")).Ok);
            Assert.True(journal.ReserveInvocation(Reserved(await CandidateAsync("reservation-2"), "reservation-2")).Ok);
            var session = await PrepareAsync(host, reserved);
            Assert.Equal(AppSessionStage.Prepared, session.Stage);
            LoseTheLastChange(journal);
            await session.BuildAsync();
            await session.StopAsync();
            var report = session.Collect();
            Say(report);
            Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.NotReserved), (report.Outcome, report.Reason));
            Assert.Null(report.Build);
            NothingLeft(host, report);
        }
    }

    [BookingSampleFact]
    public async Task A_build_made_once_asks_the_journals_leave_again_before_its_builder_is_started()
    {
        var journal = new EngineeringJournal(Path.Combine(temp.Path, "data"), "sessions-test");
        var lost = false;
        // The journal stops giving leave as the build made once has been prepared, before it is built.
        var host = new AppSessions(Sessions, HostData, journal, GitOptions()) { Preparing = _ => { if (!lost) { lost = true; LoseTheLastChange(journal); } } };
        var reserved = await CandidateAsync("reservation-1");
        Assert.True(journal.ReserveInvocation(Reserved(reserved, "reservation-1")).Ok);
        Assert.True(journal.ReserveInvocation(Reserved(await CandidateAsync("reservation-2"), "reservation-2")).Ok);
        await using var build = await host.BuildOnceAsync(reserved);
        Say(build.Report);
        Assert.True(lost);
        Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.NotReserved), (build.Report.Outcome, build.Report.Reason));
        Assert.Null(build.Report.Build);
    }

    [BookingSampleFact]
    public async Task After_waiting_for_what_it_needs_a_session_asks_the_journals_leave_again_before_it_writes_the_copy()
    {
        var journal = new EngineeringJournal(Path.Combine(temp.Path, "data"), "sessions-test");
        var name = "booking-desk-" + Guid.NewGuid().ToString("N")[..8];
        var scenario = Approved(resources: [name]);
        var request = (await RequestAsync(scenario: scenario)) with { Reservation = "reservation-1", Purpose = CheckPurpose.Candidate, RunId = "run-1", TaskId = "task-1", AttemptId = "attempt-of-reservation-1", Under = Lease() };
        Assert.True(journal.ReserveInvocation(Reserved(request, "reservation-1")).Ok);
        Assert.True(journal.ReserveInvocation(Reserved(await CandidateAsync("reservation-2"), "reservation-2")).Ok);
        // Another has what the session needs to itself. While the session waits for it, the journal stops giving leave; then it is given up.
        var held = await CheckLeases.AcquireAsync([CheckLeases.KeyOf(name)], CancellationToken.None);
        var waited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = Host(journal);
        host.Waiting = _ => waited.TrySetResult();
        var preparing = PrepareAsync(host, request);
        try
        {
            await waited.Task.WaitAsync(Within(request.Limits.Preparing > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : request.Limits.Preparing));
            LoseTheLastChange(journal);
        }
        finally { held.Dispose(); }
        var session = await preparing;
        await session.StopAsync();
        var report = session.Collect();
        Say(report);
        Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.NotReserved), (report.Outcome, report.Reason));
        Assert.True(report.Root.Length == 0 || !Directory.Exists(Path.Combine(report.Root, "copy")) || !Directory.EnumerateFileSystemEntries(Path.Combine(report.Root, "copy")).Any(), "The commit's files were written out for a go the journal no longer gave leave for.");
        NothingLeft(host, report);
    }

    // ---------------------------------------------------------------- 8: listing what was built

    [Fact]
    public void A_listing_keeps_its_limit_and_stops_when_asked_while_one_file_is_being_read()
    {
        var copy = Path.Combine(temp.Path, "listed");
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "entry.dll"), "x");
        File.WriteAllBytes(Path.Combine(copy, "large.bin"), new byte[48 << 20]);

        // The limit passes (by the listing's own clock) while the large file is being read: the listing gives up there, and not at the file's end.
        var asked = 0;
        var listed = AppBuildManifest.Listed(copy, "entry.dll", out var why, out var reason, CancellationToken.None, TimeSpan.FromSeconds(30), really => ++asked > 4 ? TimeSpan.FromHours(1) : really);
        Assert.True(listed == null && reason == AppSessionReason.ListTimeout, $"listed {listed != null}, {reason}: {why} (the clock was asked {asked} times)");

        // And a stop that is asked for while it is being read stops the listing there.
        using var stop = new CancellationTokenSource();
        asked = 0;
        Assert.Throws<OperationCanceledException>(() => AppBuildManifest.Listed(copy, "entry.dll", out _, out _, stop.Token, TimeSpan.FromSeconds(30), really => { if (++asked > 4) stop.Cancel(); return really; }));

        // Left alone, it lists both, and one more reading of the same files says the same.
        var first = AppBuildManifest.Listed(copy, "entry.dll", out _, out reason, CancellationToken.None);
        Assert.True(first is { Files.Count: 2 } && reason == null);
        Assert.Equal(first.Digest, AppBuildManifest.Of(copy, "entry.dll", out _)!.Digest);
        Assert.Equal("sha256:" + OriginPaths.HashOf(Path.Combine(copy, "large.bin")), first.Files.Single(f => f.Path == "large.bin").Digest);
    }

    [Fact]
    public void More_files_than_are_listed_is_said_as_that()
    {
        var copy = Path.Combine(temp.Path, "many");
        Directory.CreateDirectory(Path.Combine(copy, "files"));
        File.WriteAllText(Path.Combine(copy, "entry.dll"), "x");
        for (var i = 0; i < AppBuildManifest.MaxFiles; i++) File.WriteAllBytes(Path.Combine(copy, "files", i + ".txt"), []);
        var listed = AppBuildManifest.Listed(copy, "entry.dll", out var why, out var reason, CancellationToken.None);
        Assert.True(listed == null && reason == AppSessionReason.TooManyFiles, $"listed {listed != null}, {reason}: {why}");
        File.Delete(Path.Combine(copy, "files", "0.txt"));
        Assert.True(AppBuildManifest.Listed(copy, "entry.dll", out why, out reason, CancellationToken.None) != null && reason == null, why);
    }

    [BookingSampleFact]
    public async Task A_build_that_leaves_more_files_than_are_listed_is_not_said_to_have_failed()
    {
        // The files are put in the copy as the session is prepared, as a build that writes very many would leave them.
        var host = new AppSessions(Sessions, HostData, null, GitOptions())
        {
            Preparing = session =>
            {
                var many = Path.Combine(session.Folders!.Copy, "written-by-a-build");
                Directory.CreateDirectory(many);
                for (var i = 0; i <= AppBuildManifest.MaxFiles; i++) File.WriteAllBytes(Path.Combine(many, i + ".txt"), []);
            },
        };
        var request = await RequestAsync(limits: Limits with { Cleanup = TimeSpan.FromSeconds(120) });
        var report = await RunAsync(host, request, Nothing);
        Say(report);
        Assert.Equal((AppSessionOutcome.Unavailable, AppSessionReason.TooManyFiles), (report.Outcome, report.Reason));
        Assert.Null(report.Launch);
        NothingLeft(host, report);
    }

    // A pipe with a name in a folder is made with mkfifo, which Windows doesn't have: there a copy holds files, folders and links only.
    [UnixFact]
    public void Something_in_the_copy_that_is_no_file_folder_or_link_is_refused_and_never_opened()
    {
        var copy = Path.Combine(temp.Path, "special");
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "entry.dll"), "x");
        using (var made = Process.Start(new ProcessStartInfo("mkfifo", [Path.Combine(copy, "a-pipe")]) { UseShellExecute = false })!)
        {
            made.WaitForExit();
            Assert.Equal(0, made.ExitCode);
        }
        // Opening a pipe nobody writes to waits for ever: the listing comes back at once, having opened nothing.
        var listing = Task.Run(() => (AppBuildManifest.Listed(copy, "entry.dll", out var why, out var reason, CancellationToken.None), why, reason));
        Assert.True(listing.Wait(TimeSpan.FromSeconds(20)), "The listing is still waiting: it opened the pipe.");
        Assert.True(listing.Result.Item1 == null && listing.Result.reason == AppSessionReason.SpecialFile, $"{listing.Result.reason}: {listing.Result.why}");
    }

    // ---------------------------------------------------------------- 9: removing a session's folder

    // A second name for a file (a hard link) and a junction are made with mklink, and the marks a file carries (read only, hidden) are Windows's: elsewhere removing a name never touches the file's marks.
    [WindowsFact]
    public void Removing_a_sessions_folder_changes_nothing_of_a_file_that_has_another_name_elsewhere()
    {
        static void Cmd(string line)
        {
            using var made = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + line) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var error = made.StandardError.ReadToEnd();
            made.WaitForExit();
            Assert.True(made.ExitCode == 0, line + ": " + error);
        }
        var host = Host();
        Directory.CreateDirectory(host.Store.Folder);
        string Victim(string name)
        {
            var file = Path.Combine(temp.Path, name, "keep.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "somebody's");
            File.SetAttributes(file, FileAttributes.ReadOnly | FileAttributes.Hidden);
            return file;
        }
        var (linked, behind) = (Victim("a file a hard link names"), Victim("a folder a junction names"));
        var root = host.Store.RootOf("s-00000000000000b1");
        Directory.CreateDirectory(Path.Combine(root, "copy", "deep"));
        // And a file of the session's own that is marked read only, which is removed all the same.
        File.WriteAllText(Path.Combine(root, "copy", "own.txt"), "the session's");
        File.SetAttributes(Path.Combine(root, "copy", "own.txt"), FileAttributes.ReadOnly);
        try
        {
            Cmd($"mklink /H \"{Path.Combine(root, "copy", "deep", "link.txt")}\" \"{linked}\"");
            Cmd($"mklink /J \"{Path.Combine(root, "copy", "deep", "j")}\" \"{Path.GetDirectoryName(behind)}\"");
            Assert.True(host.Remove(root, TimeSpan.FromSeconds(10)));
            Assert.False(Directory.Exists(root));
            foreach (var file in new[] { linked, behind })
            {
                Assert.True(File.Exists(file), file);
                Assert.Equal((FileAttributes.ReadOnly | FileAttributes.Hidden, "somebody's"), (File.GetAttributes(file) & (FileAttributes.ReadOnly | FileAttributes.Hidden), File.ReadAllText(file)));
            }
        }
        finally
        {
            foreach (var file in new[] { linked, behind })
                if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    // ---------------------------------------------------------------- 10: the count, and the last look

    [BookingSampleFact]
    public async Task The_go_is_counted_before_the_last_look_at_what_is_to_be_started()
    {
        // What the count held when the copy was listed for the last time before the process was made: the go's own number already, so that nothing that
        // waits (the count's file is waited for, when another window has it) stands between that look and the process.
        var (starting, counted) = (false, (string?)null);
        AppSessions? host = null;
        host = new AppSessions(Sessions, HostData, null, GitOptions())
        {
            BeforeStart = _ => starting = true,
            Clock = (what, really) =>
            {
                if (what == "list" && starting && counted == null)
                {
                    var count = Path.Combine(host!.Store.Host, "goes.count");
                    counted = File.Exists(count) ? File.ReadAllText(count) : "";
                }
                return really;
            },
        };
        var request = await RequestAsync();
        var report = await RunAsync(host, request, Nothing);
        Assert.True(report.Outcome == AppSessionOutcome.Ok, report.Why + report.BuildOutput);
        var go = host.Vouched(report.Go);
        Assert.NotNull(go);
        Assert.Equal(go.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture), counted);
        NothingLeft(host, report);
    }

    // ---------------------------------------------------------------- 11: whose word a report names

    [BookingSampleFact]
    public async Task A_report_names_a_persons_word_only_when_it_was_taken()
    {
        var host = Host();
        // Refused before the word was looked at (the go's id is nothing a go can be called): the report doesn't say a person asked for it.
        var request = await RequestAsync();
        var refused = await RefusedAsync(host, request with { InvocationId = "not a go's id" });
        Assert.Equal(AppSessionReason.Invalid, refused.Reason);
        Assert.Null(refused.Attended);
        // A word for another go, which is not taken.
        var another = await host.PrepareAsync(request with { InvocationId = NewGo() });
        await another.StopAsync();
        var notTheirs = another.Collect();
        Assert.Equal(AppSessionReason.NotAttended, notTheirs.Reason);
        Assert.Null(notTheirs.Attended);
        // Taken: it says where the person was.
        var session = await PrepareAsync(host, request);
        await session.StopAsync();
        Assert.Equal((AppSessionOutcome.Interrupted, "a test"), (session.Collect().Outcome, session.Collect().Attended));
    }

    // ---------------------------------------------------------------- a driver past its limit, in more shapes

    [BookingSampleFact]
    public async Task A_driver_past_its_limit_is_out_of_time_whatever_it_does_then()
    {
        var host = Host();
        var asked = await RequestAsync(limits: Limits with { Interaction = TimeSpan.FromMilliseconds(300) });
        var unhurried = asked with { Limits = Limits };
        await using var build = await host.BuildOnceAsync(Asked(asked));
        Assert.True(build.Report.Outcome == AppSessionOutcome.Ok, build.Report.Why + build.Report.BuildOutput);
        var drivers = new (string How, bool Past, Func<AppBound, CancellationToken, Task> Driver)[]
        {
            ("it throws (not as cancelled) from the token's own callback", true, (_, ct) => { var t = new TaskCompletionSource(); ct.Register(() => t.TrySetException(new InvalidOperationException("late"))); return t.Task; }),
            ("it takes no notice of the token and returns well 1.5 s past the limit", true, async (_, _) => await Task.Delay(1800)),
            ("it takes no notice of the token and throws 1.5 s past the limit", true, async (_, _) => { await Task.Delay(1800); throw new InvalidOperationException("late"); }),
            ("it holds its thread for 1.8 s and returns a finished task", true, (_, _) => { Thread.Sleep(1800); return Task.CompletedTask; }),
            ("it holds its thread for 1.8 s and throws", true, (_, _) => { Thread.Sleep(1800); throw new InvalidOperationException("late"); }),
            // The control has a limit that is far off, so that nothing here depends on which of two short times is over first.
            ("it returns well at once, with its limit far off", false, (_, _) => Task.CompletedTask),
        };
        var wrong = new List<string>();
        foreach (var (how, past, driver) in drivers)
        {
            var request = (past ? asked : unhurried) with { InvocationId = NewGo(), Build = build };
            var report = await RunAsync(host, request, driver);
            var line = $"{how}: {report.Outcome}/{report.Reason}, {report.Completion}, cleanup {report.Cleanup}, a whole go vouched for: {host.Vouched(report.Go) != null}, trouble {host.Started(report)?.Trouble ?? "none"}, interactionMs {report.Timings.GetValueOrDefault("interactionMs")}";
            said.WriteLine(line);
            if (past ? report.Outcome != AppSessionOutcome.Interrupted || report.Reason != AppSessionReason.InteractionTimeout || report.Go != null || host.Vouched(report.Go) != null || host.Started(report)?.Trouble != AppSession.OtherTrouble || report.Cleanup != AppCleanup.Complete
                : report.Outcome != AppSessionOutcome.Ok || host.Vouched(report.Go) == null)
                wrong.Add(line);
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
}
