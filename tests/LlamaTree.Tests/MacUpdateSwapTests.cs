using System.Diagnostics;
using LlamaTree.Updates;

namespace LlamaTree.Tests;

/// <summary>
/// The macOS update's swap (the shell commands run once the app has closed): the app that was there is never deleted
/// unless the new one is in its place, and a copy left aside is found again. The commands are plain POSIX sh, so on
/// macOS and Linux they're run here for real, against folders standing in for the apps.
/// </summary>
public sealed class MacUpdateSwapTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lt-swap-" + Guid.NewGuid().ToString("N")[..8]);
    private string Apps => Path.Combine(root, "Applications");
    private string Log => Path.Combine(root, "logs", "llamatree-update.log");
    private string Opened => Path.Combine(root, "opened");

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---------------------------------------------------------------- the commands, as text

    private static string Commands(params int[] processes) =>
        MacUpdate.FinishCommands("/Applications/LlamaTree.app", "/Applications/.llamatree-update-1a2b3c4d", "/Users/me/logs/llamatree-update.log", processes);

    [Fact]
    public void The_swap_names_the_app_the_update_s_folder_and_the_log_as_literals()
    {
        var script = Commands(123, 456);
        Assert.DoesNotContain('\r', script);   // sh would take it for part of a name
        Assert.StartsWith(
            "app='/Applications/LlamaTree.app'\n" +
            "staging='/Applications/.llamatree-update-1a2b3c4d'\n" +
            "log='/Users/me/logs/llamatree-update.log'\n" +
            "new=\"$staging/LlamaTree.app\"\n" +
            "kept=\"$staging/previous\"\n" +
            "old=\"$kept\"/'LlamaTree.app'\n", script);
        Assert.EndsWith("exec '/usr/bin/open' \"$app\"", script);

        var quoted = MacUpdate.FinishCommands("/Users/o'brien/My Apps/LlamaTree 2.app", "/Users/o'brien/My Apps/.llamatree-update-1", "/l", []);
        Assert.StartsWith("app='/Users/o'\\''brien/My Apps/LlamaTree 2.app'\n", quoted);
        Assert.Contains("old=\"$kept\"/'LlamaTree 2.app'\n", quoted);
    }

    [Fact]
    public void The_swap_waits_for_the_app_and_its_host_and_does_nothing_if_they_are_still_running()
    {
        var script = Commands(123, 456);
        Assert.Contains("running() { kill -0 123 2>/dev/null || kill -0 456 2>/dev/null; }\n", script);
        Assert.Contains("while running && [ $i -lt 600 ]; do sleep 0.2; i=$((i+1)); done\n", script);
        // Asked again after the wait, before anything is moved.
        var asked = script.IndexOf("\nif running; then\n", StringComparison.Ordinal);
        Assert.True(asked > 0);
        Assert.True(asked < script.IndexOf("mv ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_update_s_folder_is_deleted_only_where_the_new_app_went_in()
    {
        var script = Commands(123);
        var delete = "rm -rf \"$staging\"";
        var at = script.IndexOf(delete, StringComparison.Ordinal);
        Assert.Equal(at, script.LastIndexOf(delete, StringComparison.Ordinal));   // once
        Assert.Contains("elif mv \"$new\" \"$app\"; then\n    " + delete + "\n", script);
        // Everywhere else only the unused new copy goes, and folders only if they're empty.
        Assert.Contains("unused() { rm -rf \"$new\"; rmdir \"$kept\" \"$staging\" 2>/dev/null; }\n", script);
        Assert.DoesNotContain("rm -rf \"$old\"", script);
        Assert.DoesNotContain("rm -rf \"$kept\"", script);
        Assert.DoesNotContain("rm -rf \"$app\"", script);
    }

    [Theory]
    [InlineData("/Applications/.llamatree-update-1a2b3c4d/previous/LlamaTree.app", "/Applications/LlamaTree.app")]
    [InlineData("/Users/me/Applications/.llamatree-update-9/previous/LlamaTree 2.app/", "/Users/me/Applications/LlamaTree 2.app")]
    [InlineData("/Applications/LlamaTree.app", null)]
    [InlineData("/Applications/.llamatree-update-1a2b3c4d/LlamaTree.app", null)]   // the new copy, not one moved aside
    [InlineData("/Applications/previous/LlamaTree.app", null)]
    [InlineData("/Applications/other/previous/LlamaTree.app", null)]
    [InlineData("/previous/LlamaTree.app", null)]
    public void A_copy_moved_aside_knows_where_it_belongs(string bundle, string? home) =>
        Assert.Equal(home, MacUpdate.HomeOf(bundle)?.Replace('\\', '/'));

    [Fact]
    public void A_copy_moved_back_is_opened_once_this_one_has_ended() =>
        Assert.Equal(
            "i=0; while kill -0 321 2>/dev/null && [ $i -lt 150 ]; do sleep 0.2; i=$((i+1)); done; exec '/usr/bin/open' '/Applications/LlamaTree.app'",
            MacUpdate.ReopenCommands("/Applications/LlamaTree.app", 321));

    // ---------------------------------------------------------------- the commands, run

    private string App(string name = "LlamaTree.app") => Path.Combine(Apps, name);
    private string Staging => Path.Combine(Apps, ".llamatree-update-1a2b3c4d");
    private static string VersionOf(string app) => File.ReadAllText(Path.Combine(app, "Contents", "version"));

    private static void MakeApp(string app, string version)
    {
        Directory.CreateDirectory(Path.Combine(app, "Contents"));
        File.WriteAllText(Path.Combine(app, "Contents", "version"), version);
    }

    /// <summary>
    /// Runs the swap of <paramref name="app"/> ("old") for the update's copy ("new"), with an mv that fails on the calls
    /// numbered in <paramref name="failMoves"/> and an open that only notes what it was asked to open.
    /// </summary>
    private void Swap(string app, string failMoves = "", int[]? processes = null, int tries = 600)
    {
        MakeApp(app, "old");
        MakeApp(Path.Combine(Staging, "LlamaTree.app"), "new");
        Directory.CreateDirectory(Path.GetDirectoryName(Log)!);
        var bin = Path.Combine(root, "bin");
        Directory.CreateDirectory(bin);
        var count = Path.Combine(root, "moves");
        Tool(Path.Combine(bin, "mv"), "n=$(cat \"$MOVES\" 2>/dev/null || echo 0); n=$((n+1)); echo $n > \"$MOVES\"\ncase \" $FAIL_MOVES \" in *\" $n \"*) exit 1;; esac\nexec /bin/mv \"$@\"\n");
        Tool(Path.Combine(bin, "open"), "printf '%s' \"$1\" > \"$OPENED\"\n");

        var psi = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, RedirectStandardError = true };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(MacUpdate.FinishCommands(app, Staging, Log, processes ?? [], Path.Combine(bin, "open"), tries));
        psi.Environment["PATH"] = bin + ":" + Environment.GetEnvironmentVariable("PATH");
        psi.Environment["MOVES"] = count;
        psi.Environment["FAIL_MOVES"] = failMoves;
        psi.Environment["OPENED"] = Opened;
        using var p = Process.Start(psi)!;
        var errors = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30000), "the swap didn't end");
        Assert.True(p.ExitCode == 0, errors);
    }

    private static void Tool(string path, string body)
    {
        File.WriteAllText(path, "#!/bin/sh\n" + body);
        if (OperatingSystem.IsWindows()) return;   // never run there
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    [UnixFact]
    public void The_new_app_takes_the_old_one_s_place_and_only_then_is_the_old_one_deleted()
    {
        Swap(App());
        Assert.Equal("new", VersionOf(App()));
        Assert.False(Directory.Exists(Staging));
        Assert.Equal(App(), File.ReadAllText(Opened));
        Assert.False(File.Exists(Log));   // nothing to say
    }

    [UnixFact]
    public void Names_with_spaces_and_quotes_are_swapped_too()
    {
        var app = Path.Combine(root, "it's here", "LlamaTree 2.app");
        MakeApp(app, "old");
        var staging = Path.Combine(root, "it's here", ".llamatree-update-1");
        MakeApp(Path.Combine(staging, "LlamaTree.app"), "new");
        var open = Path.Combine(root, "open");
        Tool(open, "printf '%s' \"$1\" > " + "\"" + Opened + "\"\n");
        using var p = Process.Start(new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", MacUpdate.FinishCommands(app, staging, Log, [], open) } })!;
        Assert.True(p.WaitForExit(30000));
        Assert.Equal("new", VersionOf(app));
        Assert.False(Directory.Exists(staging));
        Assert.Equal(app, File.ReadAllText(Opened));
    }

    [UnixFact]
    public void An_app_that_cant_be_moved_aside_stays_and_the_update_is_dropped()
    {
        Swap(App(), failMoves: "1");
        Assert.Equal("old", VersionOf(App()));
        Assert.False(Directory.Exists(Staging));
        Assert.Equal(App(), File.ReadAllText(Opened));
        Assert.Contains("couldn't be moved aside", File.ReadAllText(Log));
    }

    [UnixFact]
    public void When_the_new_app_cant_go_in_the_old_one_is_put_back()
    {
        Swap(App(), failMoves: "2");
        Assert.Equal("old", VersionOf(App()));
        Assert.False(Directory.Exists(Staging));
        Assert.Equal(App(), File.ReadAllText(Opened));
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ update WARN The update couldn't be put in place, so the LlamaTree that was there was put back\.\n$", File.ReadAllText(Log));
    }

    [UnixFact]
    public void When_the_old_app_cant_be_put_back_it_is_kept_and_the_log_says_where()
    {
        // As a kill between the two moves leaves things, too: nothing where the app was, the old one in the folder.
        Swap(App(), failMoves: "2 3");
        var kept = Path.Combine(Staging, "previous", "LlamaTree.app");
        Assert.False(Directory.Exists(App()));
        Assert.Equal("old", VersionOf(kept));
        var said = File.ReadAllText(Log);
        Assert.Contains(" update ERROR ", said);
        Assert.Contains("It is kept at " + kept, said);
        // Opened where it is, which is where it moves itself back from.
        Assert.Equal(kept, File.ReadAllText(Opened));
        Assert.Equal(App(), MacUpdate.HomeOf(kept));
    }

    [UnixFact]
    public void An_app_still_running_when_the_wait_is_up_isnt_swapped()
    {
        Swap(App(), processes: [Environment.ProcessId], tries: 2);
        Assert.Equal("old", VersionOf(App()));
        Assert.False(Directory.Exists(Staging));   // only the unused copy went
        Assert.False(File.Exists(Path.Combine(root, "moves")));   // nothing was moved
        Assert.Contains("still running", File.ReadAllText(Log));
    }

    [UnixFact]
    public void The_swap_goes_ahead_once_the_processes_waited_for_are_gone()
    {
        using var gone = Process.Start(new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", "exit 0" } })!;
        gone.WaitForExit();
        Swap(App(), processes: [gone.Id]);
        Assert.Equal("new", VersionOf(App()));
    }
}
