using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Tests;

/// <summary>What the fourth review of the session host found: each held to here, failing against the code as it stood.</summary>
public partial class EngineeringApplicationSessionTests
{
    // ---------------------------------------------------------------- a driver that did not stop, and a stop while the application is asked

    [BookingSampleFact]
    public async Task A_driver_that_did_not_stop_is_left_and_set_aside_also_when_a_stop_comes_while_the_application_is_asked()
    {
        using var release = new ManualResetEventSlim();
        var (asked, armed) = (0, false);
        // Once the driver is out of time the application answers nothing, so the three askings take their seconds; the stop comes after the first of them.
        var host = new AppSessions(Sessions, HostData, null, GitOptions()) { Challenged = answer => { if (!armed) return answer; Interlocked.Increment(ref asked); return "notYet"; } };
        var request = await RequestAsync(limits: Limits with { Interaction = TimeSpan.FromMilliseconds(400) });
        var session = await PrepareAsync(host, request);
        await session.BuildAsync();
        await session.StartAsync();
        await session.WaitReadyAsync();
        Assert.True(session.Stage == AppSessionStage.Ready, session.Collect().Why + session.Collect().BuildOutput);
        using var stop = new CancellationTokenSource();
        var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // A driver that takes no notice of its token.
        var driving = session.DriveAsync((_, _) => { armed = true; began.TrySetResult(); release.Wait(); return Task.CompletedTask; }, stop.Token);
        try
        {
            await began.Task.WaitAsync(Within(Limits.Interaction));
            for (var waited = Stopwatch.StartNew(); Volatile.Read(ref asked) < 1;)
            {
                Assert.True(waited.Elapsed < Within(Limits.Interaction, request.Limits.DriverStop), "The application was never asked who it is after its driver ran out of time.");
                await Task.Delay(20);
            }
            stop.Cancel();
            await driving.WaitAsync(Within(Limits.Interaction));
            // The driver has not ended, and the host knows it has not: the session is one whose driver was left behind.
            Assert.True(AppSessions.Left.ContainsKey(session.SessionId), "A driver that did not stop is not kept as left behind after a stop during the askings.");
            await session.StopAsync();
            var report = session.Collect();
            Say(report);
            Assert.Equal(AppCleanup.Uncertain, report.Cleanup);
            Assert.Contains("session:" + report.SessionId, report.Quarantined);
            Assert.Contains(report.Quarantined, q => q.StartsWith("scenario:", StringComparison.Ordinal));
            Assert.Contains(report.Quarantined, q => q.StartsWith("port:", StringComparison.Ordinal));
            Assert.Equal(report.Quarantined.Order(StringComparer.Ordinal), host.Store.Quarantined().Select(q => q.Resource).Order(StringComparer.Ordinal));
        }
        finally
        {
            release.Set();
            for (var waited = Stopwatch.StartNew(); AppSessions.Left.ContainsKey(session.SessionId) && waited.Elapsed < TimeSpan.FromSeconds(30);) await Task.Delay(50);
            foreach (var q in host.Store.Quarantined()) host.Store.Release(q.Resource);
        }
    }

    // ---------------------------------------------------------------- removing a folder with long and odd names in it

    [WindowsFact]
    public void Removing_a_sessions_folder_removes_long_and_odd_names_and_a_second_name_of_a_file_as_a_name()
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
        var root = host.Store.RootOf("s-00000000000000d1");
        var copy = Path.Combine(root, "copy");
        Directory.CreateDirectory(copy);
        // A read-only file far down: its whole path is longer than the 260 characters an unprefixed name may have.
        var deep = copy;
        for (var i = 0; i < 5; i++) deep = Path.Combine(deep, new string((char)('a' + i), 60));
        Directory.CreateDirectory(deep);
        var far = Path.Combine(deep, "read-only.txt");
        File.WriteAllText(far, "far down");
        File.SetAttributes(far, FileAttributes.ReadOnly);
        Assert.True(far.Length > 300);
        // Names Windows only keeps when they are written out in full: a file that ends in a dot, a folder that ends in a blank, each read only or with something read only in it.
        const string whole = @"\\?\";
        File.WriteAllText(whole + Path.Combine(copy, "dot."), "a dot");
        File.SetAttributes(whole + Path.Combine(copy, "dot."), FileAttributes.ReadOnly);
        Directory.CreateDirectory(whole + Path.Combine(copy, "blank "));
        File.WriteAllText(whole + Path.Combine(copy, "blank ", "in it.txt"), "in a folder that ends in a blank");
        File.SetAttributes(whole + Path.Combine(copy, "blank ", "in it.txt"), FileAttributes.ReadOnly);
        // And a second name of somebody's read-only file, far down too.
        var theirs = Path.Combine(temp.Path, "somebody's", "keep.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(theirs)!);
        File.WriteAllText(theirs, "somebody's");
        File.SetAttributes(theirs, FileAttributes.ReadOnly | FileAttributes.Hidden);
        try
        {
            Cmd($"mklink /H \"{Path.Combine(copy, "link.txt")}\" \"{theirs}\"");
            Assert.True(host.Remove(root, TimeSpan.FromSeconds(10)), "The folder couldn't be removed: " + string.Join(", ", Directory.Exists(root) ? Directory.EnumerateFileSystemEntries(whole + root, "*", SearchOption.AllDirectories).Select(p => p[^Math.Min(p.Length, 40)..]) : []));
            Assert.False(Directory.Exists(root));
            Assert.Equal((FileAttributes.ReadOnly | FileAttributes.Hidden, "somebody's"), (File.GetAttributes(theirs) & (FileAttributes.ReadOnly | FileAttributes.Hidden), File.ReadAllText(theirs)));
        }
        finally
        {
            File.SetAttributes(theirs, FileAttributes.Normal);
            if (Directory.Exists(root))
            {
                foreach (var file in Directory.EnumerateFiles(whole + root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(whole + root, recursive: true);
            }
        }
    }

    // ---------------------------------------------------------------- a key or a folder that is anyone else's to use

    private static string Access(string path) =>
        (Directory.Exists(path) ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl()).GetSecurityDescriptorSddlForm(AccessControlSections.Access | AccessControlSections.Owner);

    // Who may use a file is said here in Windows's own terms (a list of its own, what it takes from the folder above); elsewhere it is the mode, which the tests of the third review hold.
    [WindowsFact]
    public async Task A_key_or_a_hosts_folder_that_is_anyone_elses_to_use_is_refused_and_nothing_of_it_is_changed()
    {
        var everyone = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var known = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

        // A folder that lets others read what is in it, and a key that takes that from it: as a folder made by hand, or by an earlier LlamaTree, would be.
        var wide = Path.Combine(temp.Path, "wide host");
        Directory.CreateDirectory(wide);
        {
            var info = new DirectoryInfo(wide);
            var acl = info.GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(acl);
        }
        var key = Path.Combine(wide, "sessions.key");
        File.WriteAllBytes(key, known);
        var (folderWas, keyWas) = (Access(wide), Access(key));
        var host = new AppSessions(Path.Combine(temp.Path, "wide sessions"), wide, null, GitOptions());
        var refused = Assert.ThrowsAny<IOException>(() => host.Store.Key());
        said.WriteLine(refused.Message);
        Assert.Contains("sessions.key", refused.Message);
        Assert.ThrowsAny<IOException>(() => host.Store.NextGo());
        Assert.ThrowsAny<IOException>(() => host.Vouch(AGo("go-real", 5)));
        // Nothing of it was changed by looking: who may use the folder and the key is as it was, the key is the same, and nothing was put beside it.
        Assert.Equal((folderWas, keyWas), (Access(wide), Access(key)));
        Assert.Equal(known, File.ReadAllBytes(key));
        Assert.Equal(new[] { "sessions.key" }, Directory.EnumerateFileSystemEntries(wide).Select(Path.GetFileName));
        // And nothing is prepared, with the key said as the reason.
        var session = await PrepareAsync(host, await RequestAsync());
        var report = session.Collect();
        Say(report);
        Assert.Equal(AppSessionOutcome.Unavailable, report.Outcome);
        Assert.Contains("sessions.key", report.Why);
        await session.StopAsync();

        // The same kind of folder with no key in it yet (one made by hand, or by an earlier LlamaTree, before any key): there is no key anyone could have read, so it
        // is kept for this account alone from now on, and the key is made in it. One rule with the journal's own folders.
        var empty = Path.Combine(temp.Path, "wide and empty");
        Directory.CreateDirectory(empty);
        {
            var info = new DirectoryInfo(empty);
            var acl = info.GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(acl);
        }
        File.WriteAllText(Path.Combine(empty, "something else.txt"), "not a key");
        var keyless = new AppSessions(Path.Combine(temp.Path, "empty sessions"), empty, null, GitOptions());
        Assert.Equal(32, keyless.Store.Key().Length);
        Assert.True(Others(empty) == null, "The folder: " + Others(empty));
        Assert.True(Others(Path.Combine(empty, "sessions.key")) == null, "The key: " + Others(Path.Combine(empty, "sessions.key")));
        Assert.True(keyless.Vouched(keyless.Vouch(AGo("go-real", 5))) != null);

        // Any right at all for anyone else, with no right to read among them: to write it, to remove it, to say who may use it, to take it over.
        foreach (var right in new[] { FileSystemRights.WriteData, FileSystemRights.Delete, FileSystemRights.ChangePermissions, FileSystemRights.TakeOwnership, FileSystemRights.WriteAttributes })
        {
            var folder = Path.Combine(temp.Path, "host with a key others may " + right);
            Directory.CreateDirectory(folder);
            KeepToMyself(folder);
            var file = Path.Combine(folder, "sessions.key");
            File.WriteAllBytes(file, known);
            var acl = new FileSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(everyone, right, AccessControlType.Allow));
            new FileInfo(file).SetAccessControl(acl);
            var was = Access(file);
            var no = Assert.ThrowsAny<IOException>(() => new AppSessions(Path.Combine(temp.Path, "sessions " + right), folder, null, GitOptions()).Store.Key());
            Assert.Contains("sessions.key", no.Message);
            Assert.Equal(was, Access(file));
        }
    }

    [BookingSampleFact]
    public async Task While_the_key_is_not_taken_no_record_is_removed_and_the_key_is_said_as_the_reason()
    {
        var host = Host();
        host.Store.Key();
        // A record the host wrote, of a session whose folder is gone: with the key it is read and put away; without, it reads as junk that names nothing here.
        const string id = "s-00000000000000e1";
        host.Store.Write(new AppSessionRecord(id, "go-e1", null, host.Store.RootOf(id), AppSessionRecorded.Prepared, Environment.ProcessId, 0, null, null, null, null, null, [], DateTime.UtcNow));
        var records = Path.Combine(host.Store.Host, "records");
        var kept = Assert.Single(Directory.GetFiles(records, "s-*.json"));
        var written = File.ReadAllText(kept);
        var key = Path.Combine(host.Store.Host, "sessions.key");
        OpenToOthers(key);
        try
        {
            var later = Host();
            var found = await later.RecoverAsync();
            var one = Assert.Single(found);
            said.WriteLine(one.Why);
            Assert.Equal(AppRecovery.Quarantined, one.Action);
            Assert.Contains("sessions.key", one.Why);
            Assert.DoesNotContain("can't be read, or were not written", one.Why);
            Assert.Equal(written, File.ReadAllText(Assert.Single(Directory.GetFiles(records, "s-*.json"))));
            Assert.Empty(later.Store.Quarantined());
        }
        finally { KeepToMyself(key); }
        // The key kept for this account alone again, as the person would after looking: the record is the host's, as it always was.
        Assert.NotNull(Assert.Single(Host().Store.Records()).Record);
        host.Store.Forget(id);
    }

    // ---------------------------------------------------------------- an argument's value, and what MSBuild fills in from items

    [Fact]
    public void A_value_is_looked_at_without_the_blanks_before_it_and_one_that_asks_for_items_or_their_details_is_refused()
    {
        var (root, copy) = (Path.Combine(temp.Path, "root"), Path.Combine(temp.Path, "root", "copy"));
        Directory.CreateDirectory(Path.Combine(copy, "sub"));
        var elsewhere = Path.Combine(temp.Path, "elsewhere", "x");
        string Of(string argument) => AppSession.Outside(new AppCommand(Dotnet.Value.Name, [argument], Dotnet.Value.Digest), "It", root, copy)?.Reason ?? "allowed";
        var rows = new (string Argument, string Expected)[]
        {
            // MSBuild takes the blanks and tabs before a value away: what is left is the path.
            ("-p:OutDir= " + elsewhere, AppSessionReason.OutputOutsideRoot),
            ("-p:OutDir=\t" + elsewhere, AppSessionReason.OutputOutsideRoot),
            ("-p:OutDir= \t " + elsewhere, AppSessionReason.OutputOutsideRoot),
            ("-p:A=1;OutDir=  " + elsewhere, AppSessionReason.OutputOutsideRoot),
            ("-o: " + elsewhere, AppSessionReason.OutputOutsideRoot),
            ("-p:OutDir= " + (OperatingSystem.IsWindows() ? elsewhere[2..] : "/x-never"), AppSessionReason.OutputOutsideRoot),   // from the top of the current drive or filesystem
            ("-p:OutDir= mp/elsewhere/x", "allowed"),
            ("-p:OutDir= sub/../../../x", AppSessionReason.EscapingPath),
            // A list of items turned into something else, and a detail of an item: filled in by the builder from the commit's own files.
            ("-p:OutDir=@(Elsewhere)", AppSessionReason.Expansion),
            ("-p:OutDir=@(Compile->'%(RootDir)out')", AppSessionReason.Expansion),
            ("-p:OutDir=%(RootDir)out", AppSessionReason.Expansion),
            ("-p:OutDir=\"@\"(Elsewhere)", AppSessionReason.Expansion),
            // And what stays allowed.
            ("-p:Label= fine", "allowed"),
            ("-p:OutDir='" + Path.Combine(copy, "sub", "out") + "'", "allowed"),
            // A single quote in a name is a character of the name: a folder called so, inside the session's folder, is that folder. Around a whole value it is taken away.
            ("-p:OutDir=" + Path.Combine(copy, "a person's own", "out"), "allowed"),
            ("-p:OutDir='" + elsewhere + "'", AppSessionReason.OutputOutsideRoot),
            ("-p:Mail=someone@example.test", "allowed"),
            ("-p:OutDir= " + Path.Combine(copy, "sub", "out"), "allowed"),
        };
        var wrong = rows.Where(r => Of(r.Argument) != r.Expected).Select(r => $"{r.Argument}: {Of(r.Argument)}, and it is to be {r.Expected}").ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // ---------------------------------------------------------------- files a builder reads by itself, above the copy

    [Fact]
    public void What_a_builder_reads_by_itself_is_found_in_every_folder_above_the_copy()
    {
        var top = Path.Combine(temp.Path, "above");
        var copy = Path.Combine(top, "a person", "sessions", "s-1", "copy");
        Directory.CreateDirectory(copy);
        Assert.Empty(AppSession.FoundAbove(copy, top));
        var folders = new[] { Path.Combine(top, "a person", "sessions", "s-1"), Path.Combine(top, "a person", "sessions"), Path.Combine(top, "a person"), top };
        var names = new[]
        {
            "Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props", "global.json", "nuget.config", "NuGet.Config", "NUGET.CONFIG",
            "directory.build.props", ".editorconfig", "package.json", "pnpm-workspace.yaml", "Cargo.toml", "go.work", "pyproject.toml", ".npmrc", ".yarnrc", ".yarnrc.yml",
        };
        var wrong = new List<string>();
        foreach (var folder in folders)
        {
            foreach (var name in names)
            {
                var file = Path.Combine(folder, name);
                File.WriteAllText(file, "");
                var found = AppSession.FoundAbove(copy, top);
                if (found.Count != 1 || !string.Equals(found[0], file, StringComparison.OrdinalIgnoreCase)) wrong.Add($"{file}: {(found.Count == 0 ? "nothing found" : string.Join(", ", found))}");
                File.Delete(file);
            }
            var cargo = Path.Combine(folder, ".cargo");
            Directory.CreateDirectory(cargo);
            if (!AppSession.FoundAbove(copy, top).SequenceEqual([cargo], StringComparer.OrdinalIgnoreCase)) wrong.Add(cargo + ": not found");
            Directory.Delete(cargo);
        }
        // Several at once are all found, from the copy upwards.
        File.WriteAllText(Path.Combine(folders[0], "global.json"), "{}");
        File.WriteAllText(Path.Combine(folders[3], "nuget.config"), "");
        if (!AppSession.FoundAbove(copy, top).SequenceEqual([Path.Combine(folders[0], "global.json"), Path.Combine(folders[3], "nuget.config")], StringComparer.OrdinalIgnoreCase)) wrong.Add("two at once: " + string.Join(", ", AppSession.FoundAbove(copy, top)));
        File.Delete(Path.Combine(folders[0], "global.json"));
        File.Delete(Path.Combine(folders[3], "nuget.config"));
        // What is in the copy is the commit's own, and what is above the top is not looked at.
        File.WriteAllText(Path.Combine(copy, "Directory.Build.props"), "");
        File.WriteAllText(Path.Combine(temp.Path, "global.json"), "");
        if (AppSession.FoundAbove(copy, top).Count > 0) wrong.Add("in the copy, or above the top: " + string.Join(", ", AppSession.FoundAbove(copy, top)));
        File.Delete(Path.Combine(temp.Path, "global.json"));
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [BookingSampleFact]
    public async Task What_a_builder_would_read_in_the_sessions_folder_is_refused_and_what_stands_above_it_is_held_as_it_was_found()
    {
        var above = Path.Combine(temp.Path, "a person's own");
        var sessions = Path.Combine(above, "sessions");
        AppSessions At(Action<AppSession>? beforeStart = null) => new(sessions, HostData, null, GitOptions()) { AboveTop = above, BeforeStart = beforeStart };
        var host = At();
        Directory.CreateDirectory(sessions);

        // In the sessions' folder, which outlives every session, so that one candidate's build could leave it there for every build after it: nothing is prepared,
        // and the words say which file, and that it is in the sessions' folder and not in the project.
        foreach (var name in new[] { "Directory.Build.props", "Directory.Build.rsp", "NuGet.Config", "global.json" })
        {
            var planted = Path.Combine(sessions, name);
            File.WriteAllText(planted, name.EndsWith(".json", StringComparison.Ordinal) ? "{}" : name.EndsWith(".rsp", StringComparison.Ordinal) ? "" : "<Project />");
            try
            {
                var refused = await RefusedAsync(host, await RequestAsync());
                Assert.Equal(AppSessionReason.ConfigAbove, refused.Reason);
                Assert.Contains(planted, refused.Why);
                Assert.Contains("sessions' folder", refused.Why);
                Assert.True(refused.Build == null && refused.Launch == null, "Something was built or started with " + planted + " in the sessions' folder.");
            }
            finally { File.Delete(planted); }
        }

        // Above the sessions' folder a file of that kind is the person's own (their global.json, their .editorconfig), where no candidate's process is given anything to
        // write: the session runs, and what it reports says which file was there and what it held.
        var theirs = Path.Combine(above, ".editorconfig");
        File.WriteAllText(theirs, "root = true\n");
        var report = await RunAsync(host, await RequestAsync(), (_, _) => Task.CompletedTask);
        Assert.True(report.Outcome == AppSessionOutcome.Ok, report.Why + report.BuildOutput);
        var held = Assert.Single(report.ReadAbove);
        Assert.Equal((theirs, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("root = true\n")))), (held.Path, held.Digest));
        Assert.Contains(report.Unverified, u => u.Contains(theirs, StringComparison.Ordinal));
        NothingLeft(host, report);

        // One that changes, comes or goes while the session is under way was not what the session began with: the application is not started.
        foreach (var how in new[] { "changed", "new", "gone" })
        {
            var other = Path.Combine(above, "Directory.Build.targets");
            var changing = At(_ =>
            {
                if (how == "changed") File.WriteAllText(theirs, "root = false\n");
                else if (how == "new") File.WriteAllText(other, "<Project />");
                else File.Delete(theirs);
            });
            try
            {
                var notStarted = await RefusedAsync(changing, await RequestAsync());
                Assert.Equal(AppSessionReason.ConfigAbove, notStarted.Reason);
                Assert.Contains(how == "new" ? other : theirs, notStarted.Why);
                Assert.Null(notStarted.Launch);
            }
            finally
            {
                File.WriteAllText(theirs, "root = true\n");
                File.Delete(other);
            }
        }
        File.Delete(theirs);

        // And one that comes to be in the session's own folder after the build (as the build itself could put it there): the application is not started.
        string? late = null;
        var after = At(s => File.WriteAllText(late = Path.Combine(host.Store.RootOf(s.SessionId), "Directory.Build.targets"), "<Project />"));
        var planted2 = await RefusedAsync(after, await RequestAsync());
        Assert.Equal(AppSessionReason.ConfigAbove, planted2.Reason);
        Assert.Contains(late!, planted2.Why);
        Assert.Null(planted2.Launch);
    }

    // ---------------------------------------------------------------- a whole go, read before its session is put away

    [BookingSampleFact]
    public async Task A_whole_go_read_before_its_session_is_put_away_says_that_it_is_not_put_away_yet()
    {
        var host = Host();
        var request = await RequestAsync();
        var session = await PrepareAsync(host, request);
        await session.BuildAsync();
        await session.StartAsync();
        await session.WaitReadyAsync();
        await session.DriveAsync((_, _) => Task.CompletedTask);
        var before = session.Collect();
        Assert.True(before.Go != null, before.Why + before.BuildOutput);
        // The host's own word for the go, taken while its application still runs: not that nothing was started, and not that everything was put away.
        Assert.Equal(AppGoCleanup.NotYet, before.Go.Cleanup);
        Assert.Equal(AppGoCleanup.NotYet, host.Vouched(before.Go)?.Cleanup);
        Assert.DoesNotContain(AppGoCleanup.NotYet, AppCleanup.All);
        await session.StopAsync();
        var report = session.Collect();
        Assert.Equal((AppCleanup.Complete, AppCleanup.Complete), (report.Go?.Cleanup, host.Vouched(report.Go)?.Cleanup));
        NothingLeft(host, report);
    }

    // ---------------------------------------------------------------- what is set aside, and the person's word to release it

    [Fact]
    public void What_is_set_aside_is_released_on_the_persons_word_for_it_and_on_nothing_else()
    {
        var host = Host();
        host.Store.Quarantine("port:5123", "s-00000000000000f1", "A test set it aside.");
        host.Store.Quarantine("port:5124", "s-00000000000000f1", "A test set it aside.");
        string[] Aside() => [.. host.Store.Quarantined().Select(q => q.Resource).Order(StringComparer.Ordinal)];

        // With no word, a word for nothing in particular, a word for a go, or a word for something else that is set aside: nothing is released, said in words.
        var forAGo = AppAttendance.ByPerson("a test", "go-1", new string('a', 40), "sha256:" + new string('e', 64));
        foreach (var word in new[] { null, AppAttendance.ByPerson("a test"), forAGo, AppAttendance.ToRelease("a test", "port:5124") })
        {
            Assert.False(string.IsNullOrWhiteSpace(host.Release("port:5123", word)));
            Assert.Equal(new[] { "port:5123", "port:5124" }, Aside());
        }
        // On their word for it, it is released; the word is good once, and for something that is set aside.
        var theirs = AppAttendance.ToRelease("a test", "port:5123");
        Assert.Null(host.Release("port:5123", theirs));
        Assert.Equal(new[] { "port:5124" }, Aside());
        host.Store.Quarantine("port:5123", "s-00000000000000f2", "A test set it aside again.");
        Assert.NotNull(host.Release("port:5123", theirs));
        Assert.Equal(new[] { "port:5123", "port:5124" }, Aside());
        Assert.NotNull(host.Release("port:6000", AppAttendance.ToRelease("a test", "port:6000")));   // nothing is set aside under that

        // Files among what is set aside that can't be read, one of them with nothing where the resource is named: the one thing set aside for them says which files they
        // are, and the person's word for it, after looking, takes them away.
        var folder = Path.Combine(host.Store.Host, "quarantine");
        File.WriteAllText(Path.Combine(folder, "cut-short.json"), "{ \"resource\": \"port:7");
        File.WriteAllText(Path.Combine(folder, "names-nothing.json"), "{ \"resource\": null, \"session\": \"s-1\", \"why\": \"x\", \"at\": \"2026-01-01T00:00:00Z\" }");
        var unread = Assert.Single(host.Store.Quarantined(), q => q.Resource == AppSessionStore.UnreadableAside);
        said.WriteLine(unread.Why);
        Assert.Contains("cut-short.json", unread.Why);
        Assert.Contains("names-nothing.json", unread.Why);
        Assert.NotNull(host.Release(AppSessionStore.UnreadableAside, AppAttendance.ToRelease("a test", "port:5123")));
        Assert.Null(host.Release(AppSessionStore.UnreadableAside, AppAttendance.ToRelease("a test", AppSessionStore.UnreadableAside)));
        Assert.Equal(new[] { "port:5123", "port:5124" }, Aside());
        Assert.False(File.Exists(Path.Combine(folder, "cut-short.json")) || File.Exists(Path.Combine(folder, "names-nothing.json")));
    }

    // ---------------------------------------------------------------- the count at its end, and names Windows keeps for devices

    [Fact]
    public void The_hosts_count_of_goes_stops_at_its_end_and_does_not_begin_again()
    {
        var host = Host();
        host.Store.Key();
        var path = Path.Combine(host.Store.Host, "goes.count");
        File.WriteAllText(path, (long.MaxValue - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(long.MaxValue, Host().Store.NextGo());
        foreach (var window in new[] { host, Host() })
        {
            var no = Assert.ThrowsAny<IOException>(() => window.Store.NextGo());
            Assert.Contains("goes.count", no.Message);
            Assert.Equal(long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture), File.ReadAllText(path));
        }
    }

    // Names Windows keeps for devices, as a build can leave them: ordinary files when they are written out in full. Elsewhere they are names like any other.
    [WindowsFact]
    public void A_file_with_a_name_windows_keeps_for_a_device_is_listed_as_the_file_it_is()
    {
        const string whole = @"\\?\";
        var copy = Path.Combine(temp.Path, "reserved names");
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "entry.dll"), "x");
        var files = new (string Name, string Holds)[] { ("NUL.txt", "not the null device"), ("COM1", "not a port"), ("aux.log", "a log") };
        foreach (var (name, holds) in files) File.WriteAllText(whole + Path.Combine(copy, name), holds);
        try
        {
            var listed = AppBuildManifest.Listed(copy, "entry.dll", out var why, out var reason, CancellationToken.None);
            Assert.True(listed != null, $"{reason}: {why}");
            foreach (var (name, holds) in files)
                Assert.Equal("sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(holds))), listed.Files.Single(f => f.Path == name).Digest);
        }
        finally { foreach (var (name, _) in files) File.Delete(whole + Path.Combine(copy, name)); }
    }

    // The way a read-only name is removed where Windows can't remove it as it is (before Windows 10 1809, or not on NTFS), asked for by itself: this Windows never needs it.
    [WindowsFact]
    public void Where_a_read_only_name_cant_be_removed_as_it_is_the_mark_is_put_back_on_the_file()
    {
        var theirs = Path.Combine(temp.Path, "somebody's own", "keep.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(theirs)!);
        File.WriteAllText(theirs, "somebody's");
        var second = Path.Combine(temp.Path, "a second name.txt");
        using (var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /H \"{second}\" \"{theirs}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!)
        {
            made.WaitForExit();
            Assert.Equal(0, made.ExitCode);
        }
        File.SetAttributes(theirs, FileAttributes.ReadOnly | FileAttributes.Hidden);
        try
        {
            Assert.True(AppSessionNative.RemoveNameAndPutMarksBack(second));
            Assert.False(File.Exists(second));
            Assert.Equal((FileAttributes.ReadOnly | FileAttributes.Hidden, "somebody's"), (File.GetAttributes(theirs) & (FileAttributes.ReadOnly | FileAttributes.Hidden), File.ReadAllText(theirs)));
        }
        finally { File.SetAttributes(theirs, FileAttributes.Normal); }
    }

    // ---------------------------------------------------------------- the gate review: a stop while a driver that does not stop is running, and a second driver

    [BookingSampleFact]
    public async Task A_session_stopped_while_a_driver_that_does_not_stop_is_running_is_set_aside_and_what_is_kept_of_the_driver_goes_when_it_ends()
    {
        using var release = new ManualResetEventSlim();
        var host = Host();
        var session = await PrepareAsync(host, await RequestAsync());
        await session.BuildAsync();
        await session.StartAsync();
        await session.WaitReadyAsync();
        Assert.True(session.Stage == AppSessionStage.Ready, session.Collect().Why + session.Collect().BuildOutput);
        var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // A driver that takes no notice of its token. The session is stopped by asking it to stop, as whoever holds it does (a build made once that is given up, a
        // caller's own way out), and not through the token the driver was started under.
        var driving = session.DriveAsync((_, _) => { began.TrySetResult(); release.Wait(); return Task.CompletedTask; });
        try
        {
            await began.Task.WaitAsync(Within(Limits.Interaction));
            await session.StopAsync().WaitAsync(Within(Limits.Cleanup, Limits.DriverStop));
            var report = session.Collect();
            Say(report);
            // The driver has not ended, and what was decided was decided knowing that: the session is not put away "complete", and it, its scenario and its port are set aside.
            Assert.Equal(AppCleanup.Uncertain, report.Cleanup);
            Assert.Contains("session:" + report.SessionId, report.Quarantined);
            Assert.Contains(report.Quarantined, q => q.StartsWith("scenario:", StringComparison.Ordinal));
            Assert.Contains(report.Quarantined, q => q.StartsWith("port:", StringComparison.Ordinal));
            Assert.True(report.Go == null && host.Vouched(report.Go) == null);
            Assert.True(AppSessions.Left.ContainsKey(session.SessionId), "A driver that has not ended is not kept as left behind.");
            await driving.WaitAsync(Within(Limits.DriverStop));
            // When the driver does end, nothing is kept of it for the life of the process.
            release.Set();
            for (var waited = Stopwatch.StartNew(); AppSessions.Left.ContainsKey(session.SessionId);)
            {
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The driver ended and the session was put away, and it is still kept as one whose driver was left behind.");
                await Task.Delay(20);
            }
        }
        finally
        {
            release.Set();
            foreach (var q in host.Store.Quarantined()) host.Store.Release(q.Resource);
        }
    }

    // A second driver is never run, and its asker is answered by a word of its own in the report (Refusals). Nothing a later call does takes anything from a go
    // that was vouched for, or makes one that failed better: what a go came to is what it came to.
    [BookingSampleFact]
    public async Task A_session_is_driven_once_and_a_second_driver_is_not_run()
    {
        var host = Host();
        async Task<AppSession> ReadyAsync()
        {
            var made = await PrepareAsync(host, await RequestAsync());
            await made.BuildAsync();
            await made.StartAsync();
            await made.WaitReadyAsync();
            Assert.True(made.Stage == AppSessionStage.Ready, made.Collect().Why + made.Collect().BuildOutput);
            return made;
        }
        var second = false;
        Task Second(AppBound bound, CancellationToken ct) { second = true; return Task.CompletedTask; }
        void Refused(AppSessionReport report, int calls)
        {
            Assert.Equal(calls, report.Refusals.Count);
            Assert.All(report.Refusals, r => Assert.Equal(AppSessionReason.AlreadyDriven, r.Code));
            Assert.Equal(calls, report.Refusals.Select(r => r.Call).Distinct().Count());
            Assert.Equal(calls, report.ToJson()["refusals"]!.AsArray().Count);
        }

        // While the first driver is at it: the second is not run and is refused; the go that is running goes on, and is vouched for what it does.
        var session = await ReadyAsync();
        var (began, done) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var first = session.DriveAsync(async (_, ct) => { began.TrySetResult(); await done.Task.WaitAsync(ct); });
        await began.Task.WaitAsync(Within(Limits.Interaction));
        await session.DriveAsync(Second).WaitAsync(Within(Limits.Interaction));
        Refused(session.Collect(), 1);
        done.TrySetResult();
        await first.WaitAsync(Within(Limits.Interaction));
        // After the go ended: refused again, and the go is as it was.
        var before = session.Collect();
        Assert.True(before.Outcome == AppSessionOutcome.Ok && host.Vouched(before.Go) != null, before.Why + before.BuildOutput);
        await session.DriveAsync(Second);
        var after = session.Collect();
        Refused(after, 2);
        Assert.Equal((before.Outcome, before.Reason, before.Go), (after.Outcome, after.Reason, after.Go));
        Assert.NotNull(host.Vouched(after.Go));
        // After the session was put away: refused once more, by the report it gives then; what it came to and the go it vouches for are what they were.
        await session.StopAsync();
        var put = session.Collect();
        Assert.True(put.Outcome == AppSessionOutcome.Ok && host.Vouched(put.Go) != null, put.Why);
        await session.DriveAsync(Second);
        var last = session.Collect();
        Say(last);
        Refused(last, 3);
        Assert.Equal((put.Outcome, put.Reason, put.Go, put.Cleanup), (last.Outcome, last.Reason, last.Go, last.Cleanup));
        Assert.NotNull(host.Vouched(last.Go));
        NothingLeft(host, last);

        // A go that failed stays failed: a second call, during nothing and after it, makes it no better and is refused the same way.
        var failing = await ReadyAsync();
        await failing.DriveAsync((_, _) => throw new InvalidOperationException("the driver's own failure"));
        var failed = failing.Collect();
        Assert.Equal((AppSessionOutcome.Incomplete, AppSessionReason.DriverFailed), (failed.Outcome, failed.Reason));
        await failing.DriveAsync(Second);
        await failing.StopAsync();
        await failing.DriveAsync(Second);
        var still = failing.Collect();
        Say(still);
        Refused(still, 2);
        Assert.Equal((AppSessionOutcome.Incomplete, AppSessionReason.DriverFailed), (still.Outcome, still.Reason));
        Assert.True(still.Go == null && host.Vouched(still.Go) == null);
        Assert.False(second, "A second driver was run.");
        NothingLeft(host, still);
    }
}
