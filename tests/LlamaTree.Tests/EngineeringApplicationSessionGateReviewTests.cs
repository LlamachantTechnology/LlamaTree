using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Tests;

/// <summary>What the gate review of the session host found beside a stop under a driver: each held to here, failing against the code as it stood.</summary>
public partial class EngineeringApplicationSessionTests
{
    private void Say(string words) => said.WriteLine(words);

    /// <summary>Runs one line as the system's own command line does, and gives what it wrote: for what a person would type (a command a refusal prints, a junction).</summary>
    private static string Typed(string line)
    {
        using var run = Process.Start(new ProcessStartInfo("cmd.exe", "/d /c " + line) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
        var said = run.StandardOutput.ReadToEnd() + run.StandardError.ReadToEnd();
        run.WaitForExit();
        return said;
    }

    // ---------------------------------------------------------------- what a build argument names, read as the builder reads it

    [Fact]
    public void A_path_is_judged_as_the_builder_reads_it_whatever_blank_stands_before_it_and_however_it_is_quoted()
    {
        var (root, copy) = (Path.Combine(temp.Path, "sessions", "s-1"), Path.Combine(temp.Path, "sessions", "s-1", "copy"));
        Directory.CreateDirectory(copy);
        string Of(params string[] arguments) => AppSession.Outside(new AppCommand(Dotnet.Value.Name, arguments, Dotnet.Value.Digest), "It", root, copy)?.Reason ?? "allowed";
        var away = OperatingSystem.IsWindows() ? @"C:\x-never" : "/x-never";

        // A no-break space is a blank to MSBuild, which takes it away with every other: what is left goes up and out. And dots in quotes are dots.
        Assert.Equal(AppSessionReason.EscapingPath, Of("-p:OutDir=\u00A0.\".\\.\".\\.\".\\x\\"));
        Assert.Equal(AppSessionReason.EscapingPath, Of("-p:OutDir=\u00A0../../../x/"));
        Assert.Equal(AppSessionReason.EscapingPath, Of("-p:OutDir=\u2003\u00A0..\\..\\..\\x"));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, Of("-p:OutDir=\u00A0" + away));
        // A part that is ".." only once its blanks are gone leads wherever its reader takes it.
        Assert.Equal(AppSessionReason.EscapingPath, Of("--out=sub/\u00A0../x"));

        // For programs nobody here knows the switches of: a path in single quotes with something after it, a file of more arguments behind a switch, the
        // person's own folder written short, and a name filled in from the environment.
        Assert.Equal(AppSessionReason.OutputOutsideRoot, Of($"--out='{away}';x"));
        Assert.Equal(AppSessionReason.ResponseFile, Of("--cfg=@args.rsp"));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, Of("~/x"));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, Of("--out=~/x"));
        Assert.Equal(AppSessionReason.Expansion, Of("$HOME/x"));
        Assert.Equal(AppSessionReason.Expansion, Of("--out=${TMP}/x"));

        // Stated limit: a drive written straight after a switch's letters can't be told from a switch that ends in a colon ("-p:x" is one), so these pass here.
        // Only a reader that knows the program's switches can refuse them.
        Assert.Equal("allowed", Of("-oD:x"));
        Assert.Equal(AppSessionReason.EscapingPath, Of("-o../../x"));
        Assert.Equal(AppSessionReason.EscapingPath, Of(@"-I..\..\x"));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, Of("-o/x-never"));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, Of(@"-o\x-never"));
        Assert.Equal("allowed", Of("-o../out"));
        Assert.Equal("allowed", Of("-Iinclude"));
        Assert.Equal("allowed", Of("-o\"" + Path.Combine(copy, "output") + "\""));
        Assert.Equal("allowed", Of(@"--out=sub\..\out"));
        Assert.Equal(AppSessionReason.EscapingPath, Of(@"--out=sub\dir/../../../../x"));
        // The native Unix spelling has only one subdirectory before the three parent steps.
        Assert.Equal(OperatingSystem.IsWindows() ? "allowed" : AppSessionReason.EscapingPath, Of(@"--out=sub\dir/../../../x"));
        Assert.Equal("allowed", Of("-ID:inc"));

        // And what stays allowed: ordinary values, a folder with an apostrophe in its name, a path in the copy.
        Assert.Equal("allowed", Of("-p:Name=a person's own"));
        Assert.Equal("allowed", Of("--out=" + Path.Combine(copy, "out")));
        Assert.Equal("allowed", Of("--say=Please wait.."));
        Assert.Equal("allowed", Of("-p:Version=1.2.3"));

        // A package manager as the profile reader asks for it: node by its whole path, and the manager's own script in that installation as the first argument.
        // The script is the program that was named; anywhere else in the line, or from another installation, it is a path outside like any other.
        var node = Path.Combine(temp.Path, "nodejs", OperatingSystem.IsWindows() ? "node.exe" : "node");
        var (npm, others) = (Path.Combine(temp.Path, "nodejs", "node_modules", "npm", "bin", "npm-cli.js"), Path.Combine(temp.Path, "other", "node_modules", "npm", "bin", "npm-cli.js"));
        string With(string executable, params string[] arguments) => AppSession.Outside(new AppCommand(executable, arguments), "It", root, copy)?.Reason ?? "allowed";
        Assert.Equal("allowed", With(node, npm, "run", "build"));
        Assert.Equal("allowed", With(node, npm.Replace('\\', '/'), "ci"));
        Assert.Equal("allowed", With(node, Path.Combine(temp.Path, "nodejs", "node_modules", "corepack", "dist", "pnpm.js"), "install", "--frozen-lockfile"));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, With(node, others, "run", "build"));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, With(node, "run", npm));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, With(node, npm, "run", "build", "--prefix=" + away));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, With(Path.Combine(temp.Path, "nodejs", "other.exe"), npm, "run"));
    }

    // The real builder, told to put what it builds behind a no-break space and quoted dots. Everything it could write is inside this test's own folder.
    [BookingSampleFact]
    public async Task The_real_builder_is_not_started_with_an_output_folder_that_goes_up_behind_a_blank_and_quotes()
    {
        var host = Host();
        // Up from wherever a project is, far enough to leave the copy, and never past this test's folder: a project at the top of the copy comes out in this test's folder, a deeper one below it.
        var argument = "-p:OutDir=\u00A0.\".\\.\".\\.\".\\a3-escaped\\";
        var request = await RequestAsync(scenario: Unread(Approved(), p => p with { Build = p.Build! with { Arguments = [.. p.Build.Arguments, argument] } }));
        var report = await RunAsync(host, request, (_, _) => Task.CompletedTask);
        Say(report);
        Assert.Empty(Directory.EnumerateDirectories(temp.Path, "a3-escaped", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }));
        Assert.Equal((AppSessionOutcome.Refused, AppRefused.LaunchTarget), (report.Outcome, report.Reason));
        Assert.Null(report.Build);
    }

    // ---------------------------------------------------------------- removing: within its time, and whatever the folder is written as

    [Fact]
    public void Removing_a_folder_looks_at_its_time_while_it_walks_and_says_when_it_did_not_finish()
    {
        var host = Host();
        var folder = Path.Combine(temp.Path, "many");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 6000; i++) File.WriteAllBytes(Path.Combine(folder, "f" + i), []);
        // Far too little time for six thousand files: it stops, says it did not finish, and has not gone on for as long as the whole would take.
        var watch = Stopwatch.StartNew();
        Assert.False(host.Remove(folder, TimeSpan.FromMilliseconds(1)));
        Assert.True(Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any(), "It said it did not finish, and nothing is left.");
        Say($"gave up after {watch.ElapsedMilliseconds} ms");
        // With time, it goes.
        Assert.True(host.Remove(folder, TimeSpan.FromSeconds(60)));
        Assert.False(Directory.Exists(folder));
    }

    [WindowsFact]
    public void A_folder_is_removed_however_its_path_is_written()
    {
        var host = Host();
        string Made(string name) { var made = Path.Combine(temp.Path, "written", name); Directory.CreateDirectory(Path.Combine(made, "inner")); File.WriteAllText(Path.Combine(made, "inner", "f.txt"), "x"); return made; }
        // Other separators, a "." and a ".." in the middle, and the system's own spelling of a whole name: each is the folder it names.
        foreach (var write in new Func<string, string>[] { p => p.Replace('\\', '/'), p => Path.Combine(Path.GetDirectoryName(p)!, ".", Path.GetFileName(p)), p => Path.Combine(p, "inner", "..", "..", Path.GetFileName(p)), p => @"\??\" + p, p => p + @"\" })
        {
            var made = Made("f-" + Guid.NewGuid().ToString("N")[..6]);
            var written = write(made);
            Assert.True(host.Remove(written, TimeSpan.FromSeconds(10)), written);
            Assert.False(Directory.Exists(made), $"Removing {written} said it was removed, and {made} is still there.");
        }
        Assert.Equal(@"\\?\C:\a\b", AppSessionNative.Whole("C:/a/./c/../b"));
        Assert.Equal(@"\\?\C:\a\b.", AppSessionNative.Whole(@"C:\a\b."));
        Assert.Equal(@"\\?\UNC\server\share\a", AppSessionNative.Whole(@"\\server\share\x\..\a"));
    }

    [WindowsFact]
    public void A_junction_marked_read_only_is_removed_as_a_link_and_what_it_leads_to_is_left_as_it_was()
    {
        var host = Host();
        var (root, outside) = (Path.Combine(temp.Path, "with-link"), Path.Combine(temp.Path, "somebody's"));
        Directory.CreateDirectory(Path.Combine(root, "copy"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "theirs.txt"), "somebody's");
        File.SetAttributes(outside, File.GetAttributes(outside) | FileAttributes.ReadOnly);
        var (marks, access) = (File.GetAttributes(outside), Access(outside));
        var link = Path.Combine(root, "copy", "j");
        Typed($"mklink /J \"{link}\" \"{outside}\"");
        Typed($"attrib +r \"{link}\" /L");
        Assert.True(new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint | FileAttributes.ReadOnly), "The junction marked read only couldn't be arranged.");
        try
        {
            Assert.True(host.Remove(root, TimeSpan.FromSeconds(5)));
            Assert.False(Directory.Exists(root));
            // And the junction alone, as a session's folder that is one.
            Typed($"mklink /J \"{root}\" \"{outside}\"");
            Typed($"attrib +r \"{root}\" /L");
            Assert.True(host.Remove(root, TimeSpan.FromSeconds(5)));
            Assert.False(Directory.Exists(root));
            Assert.Equal("somebody's", File.ReadAllText(Path.Combine(outside, "theirs.txt")));
            Assert.Equal((marks, access), (File.GetAttributes(outside), Access(outside)));
        }
        finally
        {
            foreach (var left in new[] { link, root })
                if (new DirectoryInfo(left) is { Exists: true } it && it.Attributes.HasFlag(FileAttributes.ReparsePoint)) { it.Attributes &= ~FileAttributes.ReadOnly; it.Delete(); }
            File.SetAttributes(outside, FileAttributes.Directory);
        }
    }

    // ---------------------------------------------------------------- the key: the command a refusal prints, a key with another name, a folder that is a link

    [WindowsFact]
    public void The_command_a_refusal_prints_makes_the_key_accepted_whoever_was_on_it_and_however_they_came_to_be()
    {
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var authenticated = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        void Add(string file, SecurityIdentifier who) { var info = new FileInfo(file); var acl = info.GetAccessControl(); acl.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.Read, AccessControlType.Allow)); info.SetAccessControl(acl); }
        var arranged = new (string What, Action<string> Arrange)[]
        {
            ("the list itself names one other", key => Add(key, users)),
            ("the list itself names two others", key => { Add(key, users); Add(key, authenticated); }),
            // A key moved in from a folder others may use keeps what it took from that folder, as taken from above: nothing on its own list names them.
            ("others came with it from the folder it was moved in from", key =>
            {
                var from = Path.Combine(temp.Path, "from-" + Guid.NewGuid().ToString("N")[..6]);
                var folder = Directory.CreateDirectory(from);
                var acl = folder.GetAccessControl();
                acl.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Read, InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                folder.SetAccessControl(acl);
                File.WriteAllBytes(Path.Combine(from, "k"), File.ReadAllBytes(key));
                File.Delete(key);
                File.Move(Path.Combine(from, "k"), key);
                var rules = new FileInfo(key).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
                Assert.True(rules.Any(r => r.IdentityReference.Equals(users) && r.IsInherited) && !rules.Any(r => r.IdentityReference.Equals(users) && !r.IsInherited), "A key that others may use only by what it took from a folder couldn't be arranged.");
            }),
        };
        foreach (var (what, arrange) in arranged)
        {
            var data = Path.Combine(temp.Path, "data-" + Guid.NewGuid().ToString("N")[..6]);
            AppSessions Window() => new(Sessions, data, null, GitOptions());
            var first = Window();
            first.Store.Key();
            var key = Path.Combine(first.Store.Host, "sessions.key");
            arrange(key);
            Assert.NotNull(AppOwnOnly.Wider(key));
            var refusal = Window().Store.NoKey();
            Assert.True(refusal != null, $"{what}: the key was taken.");
            Say($"{what}: {refusal}");
            // What it says to type, typed.
            var command = System.Text.RegularExpressions.Regex.Match(refusal!, @"\((icacls .*?), and /setowner");
            Assert.True(command.Success, refusal);
            Say(Typed(command.Groups[1].Value));
            Assert.True(AppOwnOnly.Wider(key) == null, $"{what}: after \"{command.Groups[1].Value}\" the key is still not this account's alone: {AppOwnOnly.Wider(key)}");
            Assert.Null(Window().Store.NoKey());
        }

        // The same for a folder.
        var wide = Directory.CreateDirectory(Path.Combine(temp.Path, "a wide folder"));
        var list = wide.GetAccessControl();
        list.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        wide.SetAccessControl(list);
        Assert.NotNull(AppOwnOnly.Wider(wide.FullName));
        var typed = System.Text.RegularExpressions.Regex.Match(AppOwnOnly.HowToKeep(wide.FullName, isFolder: true), @"\((icacls .*?), and /setowner");
        Say(Typed(typed.Groups[1].Value));
        Assert.Null(AppOwnOnly.Wider(wide.FullName));
    }

    [WindowsFact]
    public void A_key_that_has_another_name_elsewhere_and_a_hosts_folder_that_is_a_link_are_refused_with_nothing_behind_them_changed()
    {
        // A key that is also somewhere else under another name: whoever may use that place has it.
        var data = Path.Combine(temp.Path, "data-linked");
        AppSessions Window(string where) => new(Sessions, where, null, GitOptions());
        var first = Window(data);
        first.Store.Key();
        var key = Path.Combine(first.Store.Host, "sessions.key");
        var elsewhere = Path.Combine(temp.Path, "elsewhere.bin");
        File.WriteAllBytes(elsewhere, new byte[32]);
        KeepToMyself(elsewhere);
        File.Delete(key);
        Typed($"mklink /H \"{key}\" \"{elsewhere}\"");
        Assert.True(File.Exists(key), "A key with another name couldn't be arranged.");
        var twoNames = Window(data).Store.NoKey();
        Assert.True(twoNames != null, "A key that is a hard link to a file elsewhere was taken.");
        Assert.Contains("sessions.key", twoNames);
        Assert.Equal(new byte[32], File.ReadAllBytes(elsewhere));

        // A host's folder that is a junction to a folder somewhere else, which was never made for this: it is not made this account's alone, and no key is made in it.
        var behind = Directory.CreateDirectory(Path.Combine(temp.Path, "behind")).FullName;
        File.WriteAllText(Path.Combine(behind, "theirs.txt"), "somebody's");
        var probe = Window(Path.Combine(temp.Path, "data-junction"));
        var hostFolder = probe.Store.Host;
        Directory.CreateDirectory(Path.GetDirectoryName(hostFolder)!);
        Typed($"mklink /J \"{hostFolder}\" \"{behind}\"");
        Assert.True(new DirectoryInfo(hostFolder).Attributes.HasFlag(FileAttributes.ReparsePoint), "A host's folder that is a junction couldn't be arranged.");
        var was = Access(behind);
        try
        {
            var linked = Window(Path.Combine(temp.Path, "data-junction")).Store.NoKey();
            Assert.True(linked != null, "A host's folder that is a junction to somewhere else was used.");
            Assert.Equal(was, Access(behind));
            Assert.Equal(new[] { "theirs.txt" }, Directory.EnumerateFileSystemEntries(behind).Select(Path.GetFileName));
        }
        finally { Directory.Delete(hostFolder); }
    }

    // ---------------------------------------------------------------- the count, when its file is gone after its end

    [Fact]
    public void The_hosts_count_gives_no_number_after_its_last_also_when_its_file_is_gone()
    {
        var host = Host();
        host.Store.Key();
        var path = Path.Combine(host.Store.Host, "goes.count");
        File.WriteAllText(path, (long.MaxValue - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(long.MaxValue, host.Store.NextGo());
        File.Delete(path);
        foreach (var window in new[] { host, Host() })
            Assert.ThrowsAny<IOException>(() => Say("gave " + window.Store.NextGo()));
    }

    // ---------------------------------------------------------------- no candidate is built for a go that has no leave

    [BookingSampleFact]
    public async Task Nothing_is_built_for_a_go_whose_lease_the_journal_does_not_have_as_the_callers()
    {
        var journal = new EngineeringJournal(Path.Combine(temp.Path, "data"), "sessions-test");
        var host = Host(journal);
        var request = await CandidateAsync("reservation-1");
        Assert.True(journal.ReserveInvocation(Reserved(request, "reservation-1")).Ok);
        var held = request.Under!.Under!;
        // The run's own lease by its name, and not the caller's: another holder's, or a number it had before.
        foreach (var notTheirs in new[] { held with { Holder = "someone-else" }, held with { Epoch = held.Epoch + 7 } })
        {
            var refused = await RefusedAsync(host, request with { Under = new JournalWrite(Under: notTheirs) });
            Assert.Equal((AppSessionReason.NotReserved, InvocationState.Reserved), (refused.Reason, journal.Read().State.Invocation("reservation-1")?.State));
            Assert.Contains(JournalCode.LeaseLost, refused.Why);
            Assert.True(refused.Build == null, "A candidate was built for a go the journal gives no leave for.");
            Assert.True(refused.Root.Length == 0 || !Directory.Exists(Path.Combine(refused.Root, "copy")), "The commit was written out for a go the journal gives no leave for.");
        }
    }

    // ---------------------------------------------------------------- what stands above the copy

    [Fact]
    public void What_a_toolchain_reads_above_the_copy_is_found_by_more_names_and_held_by_what_it_holds()
    {
        var top = Path.Combine(temp.Path, "above");
        var copy = Path.Combine(top, "sessions", "s-1", "copy");
        Directory.CreateDirectory(copy);
        var files = new[] { "go.mod", "go.work", "pom.xml", "settings.gradle", "settings.gradle.kts", "build.gradle", "build.gradle.kts", "gradle.properties", "conftest.py", "pytest.ini", "tox.ini", "setup.cfg", ".env",
            "tsconfig.json", "Directory.Solution.props", "Directory.Solution.targets", "MSBuild.rsp", ".globalconfig", ".pnpmfile.cjs" };
        foreach (var name in files) File.WriteAllText(Path.Combine(top, name), "x");
        Directory.CreateDirectory(Path.Combine(top, "node_modules", "left-pad"));
        File.WriteAllText(Path.Combine(top, "node_modules", "left-pad", "index.js"), "module.exports = 1;");
        Directory.CreateDirectory(Path.Combine(top, ".config"));
        File.WriteAllText(Path.Combine(top, ".config", "dotnet-tools.json"), "{}");
        File.WriteAllText(Path.Combine(top, "notes.txt"), "nobody reads this by itself");
        var found = AppSession.FoundAbove(copy, top).Select(f => Path.GetRelativePath(top, f).Replace('\\', '/')).ToList();
        foreach (var name in files.Append("node_modules").Append(".config/dotnet-tools.json")) Assert.Contains(name, found);
        Assert.DoesNotContain("notes.txt", found);

        // A large file is held by all it holds: one changed inside, with its size and its time as they were, is another.
        var large = Path.Combine(top, "pom.xml");
        var bytes = new byte[5 << 20];
        File.WriteAllBytes(large, bytes);
        var written = File.GetLastWriteTimeUtc(large);
        var before = AppSession.HeldAbove(large);
        bytes[^10] = 1;
        File.WriteAllBytes(large, bytes);
        File.SetLastWriteTimeUtc(large, written);
        Assert.StartsWith("sha256:", before);
        Assert.NotEqual(before, AppSession.HeldAbove(large));

        // A folder is held by a listing of what is in it: one more file in it is another folder.
        var modules = Path.Combine(top, "node_modules");
        var listed = AppSession.HeldAbove(modules);
        Assert.StartsWith("listing:", listed);
        Assert.Equal(listed, AppSession.HeldAbove(modules));
        File.WriteAllText(Path.Combine(modules, "left-pad", "planted.js"), "module.exports = 2;");
        Assert.NotEqual(listed, AppSession.HeldAbove(modules));
    }

    [BookingSampleFact]
    public async Task Code_in_the_sessions_folder_is_refused_and_what_stands_above_is_said_as_it_was_looked_at()
    {
        var host = Host();
        Directory.CreateDirectory(Sessions);
        // Above the sessions' folder: the person's own, held and said. Nothing is built in this session, and the report does not say it was looked at before a build.
        var theirs = Path.Combine(temp.Path, "tsconfig.json");
        File.WriteAllText(theirs, "{}");
        var session = await PrepareAsync(host, await RequestAsync());
        await session.StopAsync();
        var report = session.Collect();
        Say(report);
        Assert.Contains(report.ReadAbove, f => f.Path == theirs && f.Digest.StartsWith("sha256:", StringComparison.Ordinal));
        var said = Assert.Single(report.Unverified, u => u.StartsWith(theirs, StringComparison.Ordinal));
        Assert.DoesNotContain("before the build", said);
        Assert.Contains("nothing was built or started", said);
        // And which lookups nobody here follows is said in so many words.
        Assert.Contains(report.Unverified, u => u.Contains("Not looked for above the copy", StringComparison.Ordinal) && u.Contains("Bazel", StringComparison.Ordinal) && u.Contains("NODE_PATH", StringComparison.Ordinal));
        File.Delete(theirs);

        // In the sessions' folder: a module any "node app.js" in a copy below would load, which is in no commit.
        Directory.CreateDirectory(Path.Combine(Sessions, "node_modules", "left-pad"));
        File.WriteAllText(Path.Combine(Sessions, "node_modules", "left-pad", "index.js"), "module.exports = 1;");
        var refused = await RefusedAsync(host, await RequestAsync());
        Assert.Equal(AppSessionReason.ConfigAbove, refused.Reason);
        Assert.Contains("node_modules", refused.Why);
        Directory.Delete(Path.Combine(Sessions, "node_modules"), recursive: true);
        foreach (var name in new[] { "go.mod", ".env", "conftest.py", "pom.xml", "build.gradle.kts" })
        {
            File.WriteAllText(Path.Combine(Sessions, name), "x");
            Assert.Equal(AppSessionReason.ConfigAbove, (await RefusedAsync(host, await RequestAsync())).Reason);
            File.Delete(Path.Combine(Sessions, name));
        }
    }

    // ---------------------------------------------------------------- what is listed of the copy

    [WindowsFact]
    public void A_name_that_ends_in_a_dot_or_a_blank_and_a_stream_beside_the_file_that_is_started_are_refused_by_name()
    {
        const string whole = @"\\?\";
        var host = Host();
        foreach (var odd in new[] { "bin.", "bin " })
        {
            var copy = Path.Combine(temp.Path, "odd-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(Path.Combine(copy, "bin"));
            File.WriteAllText(Path.Combine(copy, "entry.dll"), "x");
            File.WriteAllText(Path.Combine(copy, "bin", "a.dll"), "what bin holds");
            Directory.CreateDirectory(whole + Path.Combine(copy, odd));
            File.WriteAllText(whole + Path.Combine(copy, odd, "a.dll"), "what the other holds");
            try
            {
                var manifest = AppBuildManifest.Listed(copy, "entry.dll", out var why, out var reason, CancellationToken.None);
                Say($"\"{odd}\": {(manifest == null ? reason + ": " + why : string.Join(", ", manifest.Files.Select(f => f.Path + " " + f.Digest[..14])))}");
                Assert.Null(manifest);
                Assert.Equal(AppSessionReason.SpecialFile, reason);
                Assert.Contains(odd, why);
            }
            finally { Assert.True(host.Remove(copy, TimeSpan.FromSeconds(10))); }
        }

        // Something kept under the name of the file that is started, beside its contents.
        var streamed = Path.Combine(temp.Path, "streamed");
        Directory.CreateDirectory(streamed);
        File.WriteAllText(Path.Combine(streamed, "entry.dll"), "x");
        Assert.NotNull(AppBuildManifest.Listed(streamed, "entry.dll", out _, out _, CancellationToken.None));
        File.WriteAllText(Path.Combine(streamed, "entry.dll") + ":beside", "in no digest");
        Assert.Null(AppBuildManifest.Listed(streamed, "entry.dll", out var said, out var kind, CancellationToken.None));
        Assert.Equal(AppSessionReason.SpecialFile, kind);
        Assert.Contains(":beside", said);
    }

    // ---------------------------------------------------------------- a program from the session's folder that still runs, outside the session's group

    [BookingSampleFact]
    public async Task A_program_from_the_sessions_folder_that_still_runs_outside_its_group_is_said_and_the_session_set_aside()
    {
        if (!OperatingSystem.IsWindows()) return;   // the program that is copied and run here is Windows's own
        var host = Host();
        var session = await PrepareAsync(host, await RequestAsync());
        await session.BuildAsync();
        await session.StartAsync();
        await session.WaitReadyAsync();
        Assert.True(session.Stage == AppSessionStage.Ready, session.Collect().Why + session.Collect().BuildOutput);
        Process? stray = null;
        try
        {
            // What an application does through a service of the system's, done here by the test: a program from the session's own folder, started by someone who is
            // not in the session's group. It waits on its input and does nothing.
            await session.DriveAsync((bound, _) =>
            {
                var image = Path.Combine(bound.DriverFolder, "left-running.exe");
                File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), image);
                stray = Process.Start(new ProcessStartInfo(image, "/d /k") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory })!;
                return Task.CompletedTask;
            });
            await session.StopAsync();
            var report = session.Collect();
            Say(report);
            Assert.NotNull(stray);
            Assert.False(stray!.HasExited, "The program the test started was ended: it is not the session's to end.");
            Assert.Equal(AppCleanup.Uncertain, report.Cleanup);
            Assert.Contains("session:" + report.SessionId, report.Quarantined);
            var aside = host.Store.Quarantined().First(q => q.Resource == "session:" + report.SessionId);
            Assert.Contains($"process {stray.Id}", aside.Why);
            Assert.Contains("left-running.exe", aside.Why);
        }
        finally
        {
            if (stray != null)
            {
                try { stray.Kill(); stray.WaitForExit(10_000); } catch (InvalidOperationException) { }
                stray.Dispose();
            }
            foreach (var q in host.Store.Quarantined()) host.Store.Release(q.Resource);
            await host.RecoverAsync();
        }
        // And in a session where nothing is left, the report says what "complete" means and what it does not.
        var clean = await RunAsync(host, await RequestAsync(), (_, _) => Task.CompletedTask);
        Assert.Equal(AppCleanup.Complete, clean.Cleanup);
        Assert.Contains(clean.Unverified, u => u.Contains("outside that group", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- a tree thousands of folders deep

    // Added with the change, and not before it: against the code as it stood this ends the whole test process when the stack runs out, which nothing can catch,
    // so it could not be committed failing. The stack it is given here holds a few hundred calls and no more: a removal that called itself once a level would
    // not get a tenth of the way down.
    [WindowsFact]
    public void A_tree_thousands_of_folders_deep_is_removed_without_a_call_for_each_level()
    {
        var host = Host();
        var top = Path.Combine(temp.Path, "deep");
        var whole = AppSessionNative.Whole(top);
        var path = new System.Text.StringBuilder(whole);
        for (var level = 1; level <= 3000; level++)
        {
            path.Append('\\').Append('d');
            if (level % 50 == 0) Directory.CreateDirectory(path.ToString());
        }
        File.WriteAllText(path + @"\f.txt", "x");
        bool? removed = null;
        Exception? thrown = null;
        var watch = Stopwatch.StartNew();
        var small = new Thread(() => { try { removed = host.Remove(top, TimeSpan.FromSeconds(300)); } catch (Exception ex) { thrown = ex; } }, 128 * 1024);
        small.Start();
        small.Join();
        Say($"3,000 deep: removed {removed} in {watch.ElapsedMilliseconds} ms{(thrown == null ? "" : ", " + thrown)}");
        Assert.True(removed == true && thrown == null);
        Assert.False(Directory.Exists(whole));
    }

    // ---------------------------------------------------------------- a package manager, started for real

    // Added after the change, when node was found on the computer this was written on: against the code as it stood the session refuses the manager's own
    // script as a path outside its folder (the first test of this file holds that rule by itself). Where there is no node, nothing is run and that is said.
    [BookingSampleFact]
    public async Task Npm_as_the_profile_reader_asks_for_it_is_started_by_the_session()
    {
        // Found along PATH by hand: the reader's own look for a bare name (AppExecutables.Resolve) refuses node, because the command it tries has no file for node to run.
        var found = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified).Select(folder => Path.Combine(folder, OperatingSystem.IsWindows() ? "node.exe" : "node")).FirstOrDefault(File.Exists);
        var node = found == null ? null : new AppFileRef(Teams.Engineering.Journal.JournalPaths.Final(found), AppExecutables.DigestOf(Teams.Engineering.Journal.JournalPaths.Final(found)) ?? "");
        var npm = node == null ? null : Path.Combine(Path.GetDirectoryName(node.Name)!, "node_modules", "npm", "bin", "npm-cli.js");
        if (npm == null || !File.Exists(npm)) { Say("No node with npm beside it on this computer: not run."); return; }
        // Read by the profile reader, as any profile is: node by its whole path with its digest, and npm's own script beside it.
        var scenario = Approved(p => p["build"] = new System.Text.Json.Nodes.JsonObject { ["executable"] = node!.Name, ["digest"] = node.Digest, ["arguments"] = Texts(npm, "run", "build") });
        var report = await RunAsync(Host(), await RequestAsync(scenario: scenario), (_, _) => Task.CompletedTask);
        Say(report);
        Say(report.BuildOutput ?? "");
        // The sample is no node project, so npm ends with an error of its own (no package.json). What is held here: it was npm that ran, started by the session.
        Assert.Equal((AppSessionOutcome.BuildFailed, AppSessionReason.BuildExit), (report.Outcome, report.Reason));
        Assert.Contains("package.json", report.Why + report.BuildOutput);
    }

    // ---------------------------------------------------------------- a listing changes nothing that the next listing reads

    // What a folder shows of the folders in it (when each was last written) is brought up to date by the system when something that had such a folder open lets go of
    // it, and listing a folder opens every folder in it. So a listing that put those times in what it holds changed what the next listing held: the same folder,
    // untouched, was "changed" the second time it was looked at, and a session was refused for it.
    [WindowsFact]
    public void Listing_a_folder_above_changes_nothing_of_what_the_next_listing_holds()
    {
        var modules = Path.Combine(temp.Path, "listed", "node_modules");
        var inner = Path.Combine(modules, "left-pad", "lib");
        Directory.CreateDirectory(inner);
        File.WriteAllText(Path.Combine(inner, "index.js"), "module.exports = 1;");
        // Each folder shown, to the one above it, as written long ago; then something is written in each, with nobody having had the folder itself open since.
        foreach (var folder in new[] { inner, Path.GetDirectoryName(inner)! }) Directory.SetLastWriteTimeUtc(folder, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(Path.Combine(inner, "more.js"), "module.exports = 2;");
        File.WriteAllText(Path.Combine(modules, "left-pad", "package.json"), "{}");
        var first = AppSession.HeldAbove(modules);
        // A handle on each folder opened and closed, as any look into it does.
        foreach (var folder in new[] { inner, Path.GetDirectoryName(inner)! }) _ = Directory.EnumerateFileSystemEntries(folder).Count();
        var second = AppSession.HeldAbove(modules);
        Assert.StartsWith("listing:", first);
        Assert.Equal(first, second);
        Assert.Equal(second, AppSession.HeldAbove(modules));
        // What it still sees: a file added, a file that grew, a file written again at another time, a folder added.
        void Seen(Action change) { var before = AppSession.HeldAbove(modules); change(); Assert.NotEqual(before, AppSession.HeldAbove(modules)); }
        Seen(() => File.WriteAllText(Path.Combine(inner, "planted.js"), "x"));
        Seen(() => File.AppendAllText(Path.Combine(inner, "index.js"), "//"));
        Seen(() => File.SetLastWriteTimeUtc(Path.Combine(inner, "index.js"), new DateTime(2002, 2, 2, 0, 0, 0, DateTimeKind.Utc)));
        Seen(() => Directory.CreateDirectory(Path.Combine(modules, "another")));
    }
}
