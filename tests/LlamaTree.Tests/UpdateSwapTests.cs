using System.Diagnostics;
using LlamaTree.Updates;

namespace LlamaTree.Tests;

/// <summary>
/// The swap that ends an update (the shell commands run once the app has closed), on macOS and for a Linux copy
/// unpacked from the .tar.gz: the app that was there is never deleted unless the new one is in its place, and a copy
/// left aside is found again. The commands are plain POSIX sh, so on macOS and Linux both systems' are run here for
/// real, against folders standing in for the apps.
/// </summary>
public abstract class UpdateSwapTests : IDisposable
{
    protected readonly string root = Path.Combine(Path.GetTempPath(), "lt-swap-" + Guid.NewGuid().ToString("N")[..8]);
    private string Log => Path.Combine(root, "logs", "llamatree-update.log");
    private string Opened => Path.Combine(root, "opened");
    private string Moves => Path.Combine(root, "moves");
    protected string Bin => Path.Combine(root, "bin");

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>The app's own name: an app bundle's on macOS, a folder's on Linux.</summary>
    protected abstract string AppName { get; }

    /// <summary>The name of the new copy in the update's folder.</summary>
    protected abstract string NewName { get; }

    /// <summary>The system's swap, starting the app in a way <see cref="Started"/> can tell.</summary>
    protected abstract string Script(string app, string staging, string log, int[] processes, int tries = 600);

    /// <summary>What's noted when <paramref name="app"/> is started.</summary>
    protected abstract string Started(string app);

    // ---------------------------------------------------------------- the commands, as text

    private string Text(params int[] processes) => Script("/apps/" + AppName, "/apps/.llamatree-update-1a2b3c4d", "/logs/llamatree-update.log", processes);

    private static int At(string script, string text)
    {
        var at = script.IndexOf(text, StringComparison.Ordinal);
        Assert.True(at >= 0, "not in the swap: " + text);
        Assert.Equal(at, script.LastIndexOf(text, StringComparison.Ordinal));   // once
        return at;
    }

    [Fact]
    public void The_swap_names_the_app_the_update_s_folder_and_the_log_as_literals()
    {
        var script = Text(123, 456);
        Assert.DoesNotContain('\r', script);   // sh would take it for part of a name
        Assert.StartsWith(
            $"app='/apps/{AppName}'\n" +
            "staging='/apps/.llamatree-update-1a2b3c4d'\n" +
            "log='/logs/llamatree-update.log'\n" +
            $"new=\"$staging\"/'{NewName}'\n" +
            "kept=\"$staging/previous\"\n" +
            $"old=\"$kept\"/'{AppName}'\n", script);

        var quoted = Script("/home/o'brien/My Apps/Llama Tree", "/home/o'brien/My Apps/.llamatree-update-1", "/l", []);
        Assert.StartsWith("app='/home/o'\\''brien/My Apps/Llama Tree'\n", quoted);
        Assert.Contains("old=\"$kept\"/'Llama Tree'\n", quoted);
    }

    [Fact]
    public void The_swap_waits_for_the_app_and_does_nothing_if_it_is_still_running()
    {
        var script = Text(123, 456);
        Assert.Contains("while running && [ $i -lt 600 ]; do sleep 0.2; i=$((i+1)); done\n", script);
        // Asked again after the wait, before anything is moved.
        var asked = At(script, "\nif running; then\n");
        Assert.True(asked > script.IndexOf("while running", StringComparison.Ordinal));
        Assert.True(asked < script.IndexOf("mv ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_update_s_folder_is_deleted_only_where_the_new_copy_went_in()
    {
        var script = Text(123);
        var delete = "rm -rf \"$staging\"";
        At(script, delete);
        // In its place, and not inside something else that turned up there: the folder there is the one moved.
        Assert.Contains($"elif vacant && was=$(inode \"$new\") && [ -n \"$was\" ] && mv \"$new\" \"$app\" && is \"$app\" \"$was\"; then\n        {delete}\n", script);
        // Everywhere else only the unused new copy goes, and folders only if they're empty.
        Assert.Contains("unused() { rm -rf \"$new\"; rmdir \"$kept\" \"$staging\" 2>/dev/null; }\n", script);
        Assert.DoesNotContain("rm -rf \"$old\"", script);
        Assert.DoesNotContain("rm -rf \"$kept\"", script);
        Assert.DoesNotContain("rm -rf \"$app\"", script);
    }

    [Fact]
    public void Nothing_is_moved_to_where_the_app_was_unless_nothing_is_there()
    {
        var script = Text(123);
        // Neither a file or folder nor a link to nothing: mv would move into the one and follow the other.
        Assert.Contains("vacant() { [ ! -e \"$app\" ] && [ ! -L \"$app\" ]; }\n", script);
        // Both moves to "$app" (the new copy in, the old one back) ask first, on the same line.
        var into = script.Split('\n').Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, "mv \"\\$\\w+\" \"\\$app\"")).ToArray();
        Assert.Equal(2, into.Length);
        Assert.All(into, l => Assert.Contains("elif vacant && was=$(inode \"$", l));
        Assert.All(into, l => Assert.EndsWith("&& is \"$app\" \"$was\"; then", l.Trim()));   // and the folder there is the one moved
        // GNU's mv -T would refuse an occupied destination, but macOS's mv doesn't have it.
        Assert.DoesNotContain("mv -", script);
    }

    [Fact]
    public void The_log_says_where_the_old_copy_goes_before_anything_is_moved()
    {
        var script = Text(123);
        var said = At(script, "say \"INFO Installing the update: $app is moved to $old ");
        Assert.True(said < script.IndexOf("mv ", StringComparison.Ordinal));
        Assert.True(said < script.IndexOf("mkdir ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_hang_up_or_a_request_to_end_is_ignored_from_the_last_look_to_the_last_move()
    {
        var script = Text(123);
        var ignored = At(script, "\ntrap '' HUP INT TERM\n");
        var restored = At(script, "\ntrap - HUP INT TERM\n");
        Assert.True(ignored < script.IndexOf("\nif running; then\n", StringComparison.Ordinal));
        Assert.True(restored > script.LastIndexOf("mv ", StringComparison.Ordinal));
        Assert.True(restored > script.LastIndexOf("rm ", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- the commands, run

    private string App => Path.Combine(root, "it's here", AppName);
    private string Staging => Path.Combine(root, "it's here", ".llamatree-update-1a2b3c4d");
    private string New => Path.Combine(Staging, NewName);
    private string Kept => Path.Combine(Staging, "previous", AppName);
    private static string VersionOf(string app) => File.ReadAllText(Path.Combine(app, "version"));
    private string Said => File.ReadAllText(Log);

    /// <summary>A folder standing in for the app: its version, and a program that notes where it was started from.</summary>
    private static void MakeApp(string app, string version)
    {
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "version"), version);
        Tool(Path.Combine(app, "LlamaTree"), "printf '%s' \"$0\" > \"$OPENED\"\n");
    }

    protected static void Tool(string path, string body)
    {
        File.WriteAllText(path, "#!/bin/sh\n" + body);
        if (OperatingSystem.IsWindows()) return;   // never run there
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>
    /// Runs the swap of the app ("old") for the update's copy ("new"), with an mv that can be told to fail on the calls
    /// numbered in FAIL_MOVES, to have something turn up at the app's place just before the call numbered
    /// APPEARS_BEFORE (at its destination) or just after the one numbered APPEARS_AFTER (at its source), or to kill the
    /// swap instead of making the call numbered KILL_AT. Returns the swap's exit code.
    /// </summary>
    private int Swap(int[]? processes = null, int tries = 600, params (string Name, string Value)[] mv)
    {
        MakeApp(App, "old");
        MakeApp(New, "new");
        Directory.CreateDirectory(Path.GetDirectoryName(Log)!);
        Directory.CreateDirectory(Bin);
        Tool(Path.Combine(Bin, "mv"),
            "n=$(cat \"$MOVES\" 2>/dev/null || echo 0); n=$((n+1)); echo $n > \"$MOVES\"\n" +
            "case \" $FAIL_MOVES \" in *\" $n \"*) exit 1;; esac\n" +
            "if [ \"$n\" = \"$KILL_AT\" ]; then kill -9 $PPID; exit 1; fi\n" +
            "if [ \"$n\" = \"$APPEARS_BEFORE\" ]; then mkdir \"$2\"; fi\n" +
            "/bin/mv \"$@\" || exit 1\n" +
            "if [ \"$n\" = \"$APPEARS_AFTER\" ]; then mkdir \"$1\"; fi\n" +
            "exit 0\n");
        Tool(Path.Combine(Bin, "open"), "printf '%s' \"$1\" > \"$OPENED\"\n");
        // A stat that can't say what a folder is, when STAT_FAILS is set.
        Tool(Path.Combine(Bin, "stat"), "[ -n \"$STAT_FAILS\" ] && exit 1\nexec /usr/bin/stat \"$@\"\n");

        var psi = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, RedirectStandardError = true };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(Script(App, Staging, Log, processes ?? [], tries));
        psi.Environment["PATH"] = Bin + ":" + Environment.GetEnvironmentVariable("PATH");
        psi.Environment["MOVES"] = Moves;
        psi.Environment["OPENED"] = Opened;
        foreach (var (name, value) in mv) psi.Environment[name] = value;
        using var p = Process.Start(psi)!;
        var errors = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30000), "the swap didn't end");
        if (!mv.Any(m => m.Name == "KILL_AT")) Assert.True(p.ExitCode == 0, errors);
        return p.ExitCode;
    }

    [UnixFact]
    public void The_new_copy_takes_the_old_one_s_place_and_only_then_is_the_old_one_deleted()
    {
        Swap();
        Assert.Equal("new", VersionOf(App));
        Assert.False(Directory.Exists(Staging));
        Assert.Equal(Started(App), File.ReadAllText(Opened));
        Assert.Equal("2", File.ReadAllText(Moves).Trim());
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ update INFO Installing the update: .*\n\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ update INFO The update is installed\.\n$", Said);
    }

    [UnixFact]
    public void An_app_that_cant_be_moved_aside_stays_and_the_update_is_dropped()
    {
        Swap(mv: ("FAIL_MOVES", "1"));
        Assert.Equal("old", VersionOf(App));
        Assert.False(Directory.Exists(Staging));
        Assert.Equal(Started(App), File.ReadAllText(Opened));
        Assert.Contains("couldn't be moved aside", Said);
    }

    [UnixFact]
    public void When_the_new_copy_cant_go_in_the_old_one_is_put_back()
    {
        Swap(mv: ("FAIL_MOVES", "2"));
        Assert.Equal("old", VersionOf(App));
        Assert.False(Directory.Exists(Staging));
        Assert.Equal(Started(App), File.ReadAllText(Opened));
        Assert.EndsWith(" update WARN The update couldn't be put in place, so the LlamaTree that was there was put back.\n", Said);
    }

    [UnixFact]
    public void When_the_old_copy_cant_be_put_back_it_is_kept_and_the_log_says_where()
    {
        Swap(mv: ("FAIL_MOVES", "2 3"));
        Assert.False(Directory.Exists(App));
        Assert.Equal("old", VersionOf(Kept));
        Assert.Contains(" update ERROR ", Said);
        Assert.Contains("It is kept at " + Kept, Said);
        // Started where it is, which is where it moves itself back from.
        Assert.Equal(Started(Kept), File.ReadAllText(Opened));
        Assert.Equal(App, UpdateSwap.HomeOf(Kept));
    }

    [UnixFact]
    public void Something_turning_up_where_the_app_was_before_the_new_copy_goes_in_stops_the_swap()
    {
        // Left alone, the second mv would put the new copy inside it and succeed, and the old copy would be deleted.
        Swap(mv: ("APPEARS_AFTER", "1"));
        Assert.Equal("1", File.ReadAllText(Moves).Trim());   // neither the new copy nor the old one was moved there
        Assert.Empty(Directory.GetFileSystemEntries(App));
        Assert.Equal("old", VersionOf(Kept));
        Assert.Equal("new", VersionOf(New));
        Assert.Contains(" update WARN Something else turned up at " + App, Said);
        Assert.Contains("It is kept at " + Kept, Said);
        Assert.Equal(Started(Kept), File.ReadAllText(Opened));
    }

    [UnixFact]
    public void A_new_copy_that_went_inside_something_that_turned_up_isnt_taken_for_installed()
    {
        // Between the look and the move: the move itself succeeds.
        Swap(mv: ("APPEARS_BEFORE", "2"));
        Assert.Equal("2", File.ReadAllText(Moves).Trim());
        Assert.Equal("new", VersionOf(Path.Combine(App, NewName)));
        Assert.Equal("old", VersionOf(Kept));
        Assert.Contains("It is kept at " + Kept, Said);
        Assert.Equal(Started(Kept), File.ReadAllText(Opened));
    }

    [UnixFact]
    public void An_old_copy_put_back_inside_something_that_turned_up_isnt_taken_for_restored()
    {
        // The new copy can't go in, and between the look and the move back something turns up: the move back succeeds,
        // into it. The old copy is taken back out to where the log says it is.
        Swap(mv: [("FAIL_MOVES", "2"), ("APPEARS_BEFORE", "3")]);
        Assert.Equal("4", File.ReadAllText(Moves).Trim());
        Assert.Empty(Directory.GetFileSystemEntries(App));
        Assert.Equal("old", VersionOf(Kept));
        Assert.DoesNotContain("was put back", Said);
        Assert.Contains(" update WARN Something else turned up at " + App, Said);
        Assert.Contains("It is kept at " + Kept, Said);
        Assert.Equal(Started(Kept), File.ReadAllText(Opened));
    }

    [UnixFact]
    public void A_folder_whose_identity_cant_be_read_isnt_moved_to_the_apps_place()
    {
        // Without its identity, a move into a folder that turned up couldn't be told from one in place: no move is made.
        Swap(mv: ("STAT_FAILS", "1"));
        Assert.Equal("1", File.ReadAllText(Moves).Trim());   // only the move aside
        Assert.False(Directory.Exists(App));
        Assert.Equal("old", VersionOf(Kept));
        Assert.Equal("new", VersionOf(New));
        Assert.Contains("It is kept at " + Kept, Said);
        Assert.Equal(Started(Kept), File.ReadAllText(Opened));
    }

    [UnixFact]
    public void An_old_copy_that_cant_be_taken_back_out_is_logged_where_it_is()
    {
        Swap(mv: [("FAIL_MOVES", "2 4"), ("APPEARS_BEFORE", "3")]);
        var inside = Path.Combine(App, Path.GetFileName(App));
        Assert.Equal("old", VersionOf(inside));
        Assert.DoesNotContain("was put back", Said);
        Assert.Contains("It is at " + inside + ": move it back to " + App + " yourself", Said);
        Assert.DoesNotContain("moves itself back", Said.Split('\n').Last(l => l.Length > 0));   // HomeOf doesn't know that place
        Assert.Equal(Started(inside), File.ReadAllText(Opened));
    }

    [UnixFact]
    public void A_swap_killed_between_its_moves_has_already_said_where_the_old_copy_is_and_it_moves_back()
    {
        Assert.NotEqual(0, Swap(mv: ("KILL_AT", "2")));
        Assert.False(Directory.Exists(App));
        Assert.False(File.Exists(Opened));
        Assert.Equal("old", VersionOf(Kept));
        Assert.Contains($" update INFO Installing the update: {App} is moved to {Kept} ", Said);
        Assert.Contains($"LlamaTree is at {Kept}: move it back to {App}", Said);

        // As at the start of the copy kept there, once someone opens it.
        Assert.Equal(App, UpdateSwap.MoveBack(Kept, new AppLog(Path.GetDirectoryName(Log)!, "update")));
        Assert.Equal("old", VersionOf(App));
        Assert.False(Directory.Exists(Staging));
        Assert.Contains("was moved back from " + Kept, Said);
    }

    [UnixFact]
    public void An_app_still_running_when_the_wait_is_up_isnt_swapped()
    {
        Swap(processes: [Environment.ProcessId], tries: 2);
        Assert.Equal("old", VersionOf(App));
        Assert.False(Directory.Exists(Staging));   // only the unused copy went
        Assert.False(File.Exists(Moves));   // nothing was moved
        Assert.Matches(@"^\S+ update WARN LlamaTree was still running, so the update wasn't installed\.\n$", Said);
    }

    [UnixFact]
    public void The_swap_goes_ahead_once_the_processes_waited_for_are_gone()
    {
        using var gone = Process.Start(new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", "exit 0" } })!;
        gone.WaitForExit();
        Swap(processes: [gone.Id]);
        Assert.Equal("new", VersionOf(App));
    }
}

/// <summary>macOS: LlamaTree.app is swapped for the one copied from the disk image, and opened.</summary>
public sealed class MacUpdateSwapTests : UpdateSwapTests
{
    protected override string AppName => "LlamaTree.app";
    protected override string NewName => "LlamaTree.app";
    protected override string Started(string app) => app;
    protected override string Script(string app, string staging, string log, int[] processes, int tries = 600) =>
        MacUpdate.FinishCommands(app, staging, log, processes, Path.Combine(Bin, "open"), tries);

    [Fact]
    public void The_swap_waits_for_the_app_and_its_host_and_then_opens_the_app()
    {
        var script = MacUpdate.FinishCommands("/Applications/LlamaTree.app", "/Applications/.llamatree-update-1a2b3c4d", "/l", [123, 456]);
        Assert.Contains("running() { kill -0 123 2>/dev/null || kill -0 456 2>/dev/null; }\n", script);
        Assert.EndsWith("\nexec '/usr/bin/open' \"$app\"", script);
        Assert.Contains("running() { false; }\n", MacUpdate.FinishCommands("/a/LlamaTree.app", "/a/.llamatree-update-1", "/l", []));
    }

    [Fact]
    public void A_copy_moved_back_is_opened_once_this_one_has_ended() =>
        Assert.Equal(
            "i=0; while kill -0 321 2>/dev/null && [ $i -lt 150 ]; do sleep 0.2; i=$((i+1)); done; exec '/usr/bin/open' '/Applications/LlamaTree.app'",
            MacUpdate.ReopenCommands("/Applications/LlamaTree.app", 321));
}

/// <summary>Linux, from the .tar.gz: the app's folder is swapped for the one unpacked beside it, and its LlamaTree started.</summary>
public sealed class LinuxUpdateSwapTests : UpdateSwapTests
{
    protected override string AppName => "LlamaTree";
    protected override string NewName => "LlamaTree-1.2.3-linux-x64";
    protected override string Started(string app) => app + "/LlamaTree";
    protected override string Script(string app, string staging, string log, int[] processes, int tries = 600) =>
        LinuxUpdate.FinishCommands(app, staging, NewName, log, processes, tries);

    private const string Alive123 = "(kill -0 123 2>/dev/null && [ \"$(cut -d' ' -f3 /proc/123/stat 2>/dev/null)\" != Z ])";
    private const string Launch = "cd \"$app\" && exec \"$app/LlamaTree\" </dev/null >/dev/null 2>&1";

    [Fact]
    public void The_swap_waits_for_the_app_and_its_host_and_then_starts_the_app_in_its_folder()
    {
        var script = Script("/home/me/LlamaTree", "/home/me/.llamatree-update-1a2b3c4d", "/l", [123, 456]);
        // An exited process that hasn't been reaped counts as gone.
        Assert.Contains("running() { " + Alive123 + " || " + Alive123.Replace("123", "456") + "; }\n", script);
        // "$app" is the kept copy's folder when that's all there is.
        Assert.EndsWith("\n" + Launch, script);
        Assert.Contains("running() { false; }\n", Script("/home/me/LlamaTree", "/home/me/.llamatree-update-1", "/l", []));
    }

    [Fact]
    public void A_package_s_update_starts_the_app_once_it_has_closed_and_a_copy_moved_back_likewise() =>
        Assert.Equal(
            "app='/opt/it'\\''s/llamatree'; i=0; while { " + Alive123 + "; } && [ $i -lt 150 ]; do sleep 0.2; i=$((i+1)); done; " + Launch,
            LinuxUpdate.LaunchAfterExit("/opt/it's/llamatree", [123], tries: 150));

    [UnixFact]
    public void The_app_is_started_once_the_processes_waited_for_are_gone()
    {
        var app = Path.Combine(root, "LlamaTree");
        Directory.CreateDirectory(app);
        var started = Path.Combine(root, "started");
        Tool(Path.Combine(app, "LlamaTree"), "pwd > \"$STARTED\"\n");
        using var gone = Process.Start(new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", "exit 0" } })!;
        gone.WaitForExit();
        var psi = new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", LinuxUpdate.LaunchAfterExit(app, [gone.Id]) } };
        psi.Environment["STARTED"] = started;
        using var p = Process.Start(psi)!;
        Assert.True(p.WaitForExit(30000));
        Assert.EndsWith("/LlamaTree", File.ReadAllText(started).Trim());
    }
}

/// <summary>A copy a swap left aside: where it belongs, and moving it back there (as at its start, on macOS and Linux).</summary>
public sealed class UpdateSwapRecoveryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lt-swap-" + Guid.NewGuid().ToString("N")[..8]);
    private string Home => Path.Combine(root, "apps", "LlamaTree.app");
    private string Staging => Path.Combine(root, "apps", ".llamatree-update-1a2b3c4d");
    private string Kept => Path.Combine(Staging, "previous", "LlamaTree.app");
    private string Unused => Path.Combine(Staging, "LlamaTree-1.2.3-linux-x64");
    private AppLog Log => new(Path.Combine(root, "logs"), "update");

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void MakeApp(string app, string version)
    {
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "version"), version);
    }

    private static string VersionOf(string app) => File.ReadAllText(Path.Combine(app, "version"));

    [Theory]
    [InlineData("/Applications/.llamatree-update-1a2b3c4d/previous/LlamaTree.app", "/Applications/LlamaTree.app")]
    [InlineData("/Users/me/Applications/.llamatree-update-9/previous/LlamaTree 2.app/", "/Users/me/Applications/LlamaTree 2.app")]
    [InlineData("/home/me/.llamatree-update-1a2b3c4d/previous/LlamaTree", "/home/me/LlamaTree")]
    [InlineData("/Applications/LlamaTree.app", null)]
    [InlineData("/Applications/.llamatree-update-1a2b3c4d/LlamaTree.app", null)]   // the new copy, not one moved aside
    [InlineData("/home/me/.llamatree-update-1a2b3c4d/LlamaTree-1.2.3-linux-x64", null)]
    [InlineData("/Applications/previous/LlamaTree.app", null)]
    [InlineData("/Applications/other/previous/LlamaTree.app", null)]
    [InlineData("/previous/LlamaTree.app", null)]
    public void A_copy_moved_aside_knows_where_it_belongs(string app, string? home) =>
        Assert.Equal(home, UpdateSwap.HomeOf(app)?.Replace('\\', '/'));

    [Fact]
    public void A_copy_left_aside_moves_back_and_what_s_left_of_the_update_goes()
    {
        MakeApp(Kept, "old");
        MakeApp(Unused, "new");
        Assert.Equal(Home, UpdateSwap.MoveBack(Kept + Path.DirectorySeparatorChar, Log));
        Assert.Equal("old", VersionOf(Home));
        Assert.False(Directory.Exists(Staging));
        Assert.Contains(" update WARN An update was cut short: LlamaTree was moved back from " + Kept, File.ReadAllText(Log.FilePath));
    }

    [Fact]
    public void A_copy_left_aside_stays_where_it_is_when_something_is_where_it_belongs()
    {
        MakeApp(Kept, "old");
        MakeApp(Unused, "new");
        MakeApp(Home, "newer");
        Assert.Null(UpdateSwap.MoveBack(Kept, Log));
        Assert.Equal("newer", VersionOf(Home));
        Assert.Equal("old", VersionOf(Kept));
        Assert.Equal("new", VersionOf(Unused));
        Assert.False(File.Exists(Log.FilePath));

        // A file there counts too.
        Directory.Delete(Home, true);
        File.WriteAllText(Home, "");
        Assert.Null(UpdateSwap.MoveBack(Kept, Log));
        Assert.Equal("old", VersionOf(Kept));
    }

    [Fact]
    public void A_copy_anywhere_else_is_left_alone()
    {
        MakeApp(Home, "old");
        MakeApp(Unused, "new");
        Assert.Null(UpdateSwap.MoveBack(Home, Log));
        Assert.Null(UpdateSwap.MoveBack(Unused, Log));
        Assert.Equal("old", VersionOf(Home));
        Assert.Equal("new", VersionOf(Unused));
    }

    [Fact]
    public void Something_else_kept_beside_the_copy_isnt_deleted_with_the_update()
    {
        MakeApp(Kept, "old");
        MakeApp(Unused, "new");
        var other = Path.Combine(Staging, "previous", "other");
        MakeApp(other, "other");
        Assert.Equal(Home, UpdateSwap.MoveBack(Kept, Log));
        Assert.Equal("old", VersionOf(Home));
        Assert.Equal("other", VersionOf(other));
        Assert.Equal("new", VersionOf(Unused));   // the folder isn't emptied while something's kept in it
    }
}
