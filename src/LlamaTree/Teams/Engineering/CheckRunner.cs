using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LlamaTree.Git;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// Runs the checks the person approved on one exact commit, and says what they came to. The app does this itself: no
/// agent's word that "the tests pass" stands in for it. Each go is in a fresh copy of the commit's files in a folder
/// of its own (not a worktree: the repository gains nothing, and nobody's folder is used), with a time limit, with
/// everything printed kept as an artifact, and without the variables agents' sign-ins live in.
/// </summary>
/// <remarks>
/// Running a repository's build and tests runs its code, as the person running them would: a profile is theirs to
/// approve for that reason, and this is no sandbox. The copy has the commit's files as Git checks them out, and no .git
/// folder; what a filter would fetch (large-file storage) is as Git leaves it for a repository that isn't trusted.
/// </remarks>
internal sealed class CheckRunner(EngineeringStore store, TimeProvider? time = null)
{
    /// <summary>The most kept of one step's output: its start and its end, where a failure's summary is.</summary>
    public const int KeepHead = 100_000, KeepTail = 400_000;

    private readonly TimeProvider time = time ?? TimeProvider.System;

    /// <summary>
    /// Variables no check is given: where agents and the tools around them keep what signs them in. Checks are given
    /// the rest of this process's environment, as a build needs it.
    /// </summary>
    internal static bool Withheld(string name) =>
        Prefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || Names.Contains(name);

    private static readonly string[] Prefixes = ["ANTHROPIC_", "CLAUDE_", "OPENAI_", "CODEX_", "GEMINI_", "XAI_", "GROK_", "OPENCODE_", "OPENROUTER_", "LLAMATREE_"];
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase) { "GOOGLE_API_KEY", "GH_TOKEN", "GITHUB_TOKEN", "GITHUB_PERSONAL_ACCESS_TOKEN" };

    /// <summary>A short fingerprint of this machine as a place to run <paramref name="profile"/>: its system, and where each of the profile's programs is found.</summary>
    public static string EnvironmentOf(CheckProfile profile)
    {
        var parts = new List<string> { RuntimeInformation.OSDescription, RuntimeInformation.ProcessArchitecture.ToString() };
        parts.AddRange(profile.Steps.Select(s => s.Executable).Distinct(StringComparer.Ordinal).Select(e => e + "=" + (Find(e) ?? "")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", parts))))[..12].ToLowerInvariant();
    }

    /// <summary>Where a program named without a folder is found on the path; the name itself when it has one. Null when it isn't found.</summary>
    private static string? Find(string executable)
    {
        if (executable.Contains('/') || executable.Contains('\\')) return File.Exists(executable) ? Path.GetFullPath(executable) : null;
        string[] endings = OperatingSystem.IsWindows() ? [.. (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries), ""] : [""];
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var ending in endings)
                try
                {
                    if (Path.Combine(folder, executable + ending) is var full && File.Exists(full)) return full;
                }
                catch (ArgumentException) { /* a path entry that isn't one */ }
        return null;
    }

    /// <summary>
    /// Runs <paramref name="profile"/> on <paramref name="candidate"/> (a full commit id in <paramref name="repo"/>) and
    /// gives the evidence, its log already kept. When it fails and <paramref name="baseline"/> is given (the commit the
    /// run started from), the same checks are run there too, to tell a failure the run made from one that was there
    /// before, by the step that failed: new when that step passes there, there before when it fails there saying the
    /// same, and otherwise not known (<see cref="CheckOutcome.UnclassifiedFailure"/>). Never throws for what the checks
    /// do; cancelling stops them.
    /// </summary>
    public async Task<EngineeringEvidence> RunAsync(string repo, EngineeringRun run, CheckProfile profile, string candidate, string? baseline = null, CancellationToken ct = default)
    {
        var started = Stopwatch.GetTimestamp();
        var log = new StringBuilder();
        var evidence = new EngineeringEvidence
        {
            EvidenceId = Guid.NewGuid().ToString("N")[..12], ProfileId = profile.Id, ProfileVersion = profile.Version, CandidateCommit = candidate,
            PlanRevision = run.PlanRevision, EnvironmentId = EnvironmentOf(profile), At = time.GetUtcNow().UtcDateTime,
        };
        var once = await OnceAsync(repo, profile, candidate, log, ct);
        (evidence.TreeId, evidence.Outcome, evidence.ExitCode, evidence.Tests, evidence.Note) = (once.Tree ?? "", once.Outcome, once.ExitCode, once.Tests, once.Note);

        if (once.Outcome == CheckOutcome.Failed && baseline != null && baseline != candidate)
        {
            log.Append("\n==== The same checks on the commit the run started from ====\n");
            var was = await OnceAsync(repo, profile, baseline, log, ct);
            // What's compared is the step that fails now: whether the starting commit got past it, and what it said there.
            // Failing there too isn't enough to call it the same failure: an old failing test would hide a new build error.
            if (was.Outcome == CheckOutcome.Passed)
                evidence.Note = once.Note + " It passes on the commit the run started from, so the change broke it.";
            else if (was.Outcome == CheckOutcome.Failed && was.Step > once.Step)
                evidence.Note = once.Note + " That step passes on the commit the run started from, where a later one fails: the change broke this one.";
            else if (was.Outcome == CheckOutcome.Failed && was.Step == once.Step && was.ExitCode == once.ExitCode && was.Said == once.Said)
                (evidence.Outcome, evidence.Note) = (CheckOutcome.ExistingFailure, once.Note + " It fails the same way on the commit the run started from, so it was there before; it still isn't passing.");
            else if (was.Outcome == CheckOutcome.Failed && was.Step == once.Step && Failures(once.Said) is { Count: > 0 } now)
            {
                // The same step fails on both, saying something else: told apart by what each names as failing.
                var before = Failures(was.Said);
                var fresh = now.Where(f => !before.Contains(f)).ToList();
                if (fresh.Count == 0)
                    (evidence.Outcome, evidence.Note) = (CheckOutcome.ExistingFailure, once.Note + $" What fails ({Counted(now.Count)}) fails on the commit the run started from too, so it was there before; it still isn't passing.");
                else
                    evidence.Note = once.Note + $" New in this run: {fresh[0]}{(fresh.Count > 1 ? $", and {fresh.Count - 1} more" : "")}."
                        + (now.Count > fresh.Count ? $" {Counted(now.Count - fresh.Count)} besides {(now.Count - fresh.Count == 1 ? "was" : "were")} there before the run." : "");
                log.Append($"\n==== Told apart by what each names as failing ====\nOn the candidate:\n{string.Join("\n", now.Select(f => "  " + f))}\nOn the commit the run started from:\n{string.Join("\n", before.Select(f => "  " + f))}\n");
            }
            else
                (evidence.Outcome, evidence.Note) = (CheckOutcome.UnclassifiedFailure, once.Note + (
                    was.Outcome != CheckOutcome.Failed ? $" Whether it was there before the run isn't known: on the commit the run started from the checks couldn't be finished ({was.Note.TrimEnd('.')})."
                    : was.Step < once.Step ? " Whether it was there before the run isn't known: on the commit the run started from the checks stop at an earlier step."
                    : " The same step fails on the commit the run started from too, though not saying the same, so whether it's the same failure isn't known."));
        }

        evidence.DurationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        try
        {
            evidence.LogRef = store.WriteArtifact(run.RunId, log.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A result nobody can look into isn't one to rely on.
            if (evidence.Outcome == CheckOutcome.Passed) evidence.Outcome = CheckOutcome.Incomplete;
            evidence.Note = "The checks' output couldn't be kept: " + ex.Message;
        }
        return evidence;
    }

    /// <param name="Step">For a failure: which of the profile's steps failed, counted from 0.</param>
    /// <param name="Said">For a failure: what that step printed, with the folder of this go's own left out of it.</param>
    private sealed record Once(string Outcome, string? Tree, int? ExitCode, int? Tests, string Note, int Step = -1, string? Said = null);

    /// <summary>One go at the profile on one commit, in a fresh copy of its files that's removed afterwards.</summary>
    private async Task<Once> OnceAsync(string repo, CheckProfile profile, string commit, StringBuilder log, CancellationToken ct)
    {
        static Once Incomplete(string why, string? tree = null, int? code = null) => new(CheckOutcome.Incomplete, tree, code, null, why);
        if (profile.Steps.Count == 0) return Incomplete("This set of checks has no steps.");
        var treeOf = await GitService.RunAsync(repo, ["rev-parse", "--verify", "-q", "--end-of-options", commit + "^{tree}"], ct: ct);
        if (!treeOf.Ok || treeOf.Text.Trim() is not { Length: >= 40 } tree) return Incomplete("That commit isn't in the repository.");

        var folder = Path.Combine(Path.GetTempPath(), "llamatree-check-" + Guid.NewGuid().ToString("N")[..12]);
        var index = folder + ".index";
        var env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index, ["GIT_WORK_TREE"] = folder };
        try
        {
            Directory.CreateDirectory(folder);
            // The commit's files, written out through an index of this go's own: the repository's index, folder and
            // branches aren't involved.
            var read = await GitService.RunAsync(repo, ["read-tree", tree], environment: env, ct: ct);
            var written = read.Ok ? await GitService.RunAsync(repo, ["checkout-index", "-a", "-u"], environment: env, timeout: TimeSpan.FromMinutes(10), ct: ct) : read;
            if (!written.Ok) return Incomplete("The commit's files couldn't be written out to check: " + written.Error.Trim(), tree);
            log.Append($"Commit {commit}\nTree {tree}\n");

            var (tests, counted) = (0, false);
            for (var i = 0; i < profile.Steps.Count; i++)
            {
                var step = profile.Steps[i];
                log.Append($"\n$ {step.Executable} {string.Join(' ', step.Arguments)}\n");
                var ran = await StepAsync(step, folder, ct);
                log.Append(ran.Output);
                if (ran.Missing) return Incomplete($"\"{step.Executable}\" isn't installed here, or isn't on the path.", tree);
                if (ran.TimedOut)
                {
                    log.Append($"\n[stopped after {step.TimeoutSeconds} s without finishing]\n");
                    return Incomplete($"\"{step.Executable}\" was stopped after {step.TimeoutSeconds} s without finishing.", tree);
                }
                log.Append($"\n[exit code {ran.ExitCode}]\n");
                var seen = Count(step, ran.Output);
                if (seen is { } n) (tests, counted) = (tests + n, true);
                // A step that is there to run tests proves nothing by ending well: it must say it ran some, itself.
                if (ran.ExitCode == 0 && step.Tests && seen is null or 0)
                {
                    log.Append("\n[no test was seen to run in this step]\n");
                    return Incomplete($"\"{step.Executable} {string.Join(' ', step.Arguments)}\" ended well, and {(seen == null ? "nothing it printed says any test ran" : "no test ran in it")}. That isn't a pass.", tree, 0);
                }
                if (ran.ExitCode != 0)
                    return new Once(CheckOutcome.Failed, tree, ran.ExitCode, counted ? tests : null, $"\"{step.Executable} {string.Join(' ', step.Arguments)}\" failed (exit code {ran.ExitCode}).",
                        i, ran.Output.Replace(folder, ".", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
            }

            // What was checked must still be what the commit holds: a check that rewrites the source checked something else.
            var changed = await GitService.RunAsync(repo, ["diff-files", "--name-only", "-z"], environment: env, maxOutputBytes: 1 << 20, ct: ct);
            if (!changed.Ok) return Incomplete("Git couldn't confirm the checked files were left as they were: " + changed.Error.Trim(), tree, 0);
            if (changed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } files)
            {
                log.Append($"\n[the checks changed files they were checking: {string.Join(", ", files.Take(20))}]\n");
                return Incomplete($"The checks changed {files.Length} of the files they were checking ({string.Join(", ", files.Take(5))}{(files.Length > 5 ? "…" : "")}), so what passed isn't the candidate.", tree, 0);
            }
            if (profile.RequireTests && tests == 0)
                return Incomplete(counted ? "The checks ran, and no tests ran in them." : "The checks ran, and nothing in their output says any test ran.", tree, 0);
            return new Once(CheckOutcome.Passed, tree, 0, counted ? tests : null, counted ? $"Passed: {tests} test{(tests == 1 ? "" : "s")}." : "Passed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Incomplete("The checks couldn't be run: " + ex.Message, tree);
        }
        finally
        {
            Remove(folder);
            foreach (var f in new[] { index, index + ".lock" })
                try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>How many tests <paramref name="output"/> says ran, by the step's pattern; null when it has none, or it's no pattern, or nothing matches.</summary>
    private static int? Count(CheckStep step, string output)
    {
        if (string.IsNullOrEmpty(step.CountPattern)) return null;
        try
        {
            var matches = Regex.Matches(output, step.CountPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            if (matches.Count == 0) return null;
            return matches.Sum(m => m.Groups.Count > 1 && int.TryParse(m.Groups[1].Value, out var n) ? n : 0);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static string Counted(int n) => n == 1 ? "1 failure" : n + " failures";

    private static readonly (Regex Pattern, string Named)[] Naming =
    [
        // A compiler's diagnostic with the line left out, so code moving down a file isn't a new failure: file(1,2): error CS0103: ...
        (new Regex(@"^\s*(?:\d+>)?(?<file>[^\s(][^(\r\n]*?)\(\d+(?:,\d+)*\):\s*error\s+(?<code>\w+)\s*:\s*(?<text>[^\r\n\[]+)", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "${file}: error ${code}: ${text}"),
        // file:12:3: error: ...
        (new Regex(@"^(?<file>[^\s:][^:\r\n]*):\d+(?::\d+)?:\s*(?:fatal\s+)?error(?:\[(?<code>\w+)\])?:\s*(?<text>[^\r\n]+)", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "${file}: error ${code}: ${text}"),
        // Test runners: "  Failed Name [12 ms]", "Name [FAIL]", "FAILED path::name", "test name ... FAILED".
        (new Regex(@"^\s*Failed\s+(?<name>\S+)\s+\[", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "test ${name}"),
        (new Regex(@"(?<name>\S+)\s+\[FAIL\]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "test ${name}"),
        (new Regex(@"^FAILED\s+(?<name>\S+)", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "test ${name}"),
        (new Regex(@"^test\s+(?<name>\S+)\s+\.\.\.\s+FAILED", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), "test ${name}"),
    ];

    /// <summary>
    /// What a failed step's output names as failing: each test a runner reports failed, and each error a compiler
    /// reports, without its line number. In the order first seen, each once. Empty when nothing it printed is of a
    /// kind known here, and then nothing is concluded from it.
    /// </summary>
    internal static IReadOnlyList<string> Failures(string? output)
    {
        var found = new List<string>();
        if (string.IsNullOrEmpty(output)) return found;
        try
        {
            foreach (var m in Naming.SelectMany(n => n.Pattern.Matches(output).Select(m => (m.Index, Text: m.Result(n.Named).Trim()))).OrderBy(m => m.Index))
                if (!found.Contains(m.Text) && found.Count < 500) found.Add(m.Text);
        }
        catch (RegexMatchTimeoutException) { found.Clear(); }
        return found;
    }

    private sealed record Ran(int ExitCode, string Output, bool TimedOut = false, bool Missing = false);

    /// <summary>One step in <paramref name="folder"/>: the program started directly with its arguments, both of its outputs read together, stopped with everything it started when its time is up.</summary>
    private static async Task<Ran> StepAsync(CheckStep step, string folder, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(step.Executable)
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in step.Arguments) psi.ArgumentList.Add(a);
        foreach (var name in psi.Environment.Keys.Where(Withheld).ToList()) psi.Environment.Remove(name);
        // .NET's tools say what they did in English whatever the machine's language, so their counts can be read.
        (psi.Environment["DOTNET_CLI_UI_LANGUAGE"], psi.Environment["VSLANG"]) = ("en", "1033");

        using var process = new Process { StartInfo = psi };
        var output = new Kept();
        process.OutputDataReceived += (_, e) => output.Add(e.Data);
        process.ErrorDataReceived += (_, e) => output.Add(e.Data);
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            return new Ran(-1, ex.Message + "\n", Missing: true);
        }
        process.StandardInput.Close();   // nothing to ask: a check that waits for an answer ends rather than hangs
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, step.TimeoutSeconds)));
        try
        {
            await process.WaitForExitAsync(limit.Token);
            return new Ran(process.ExitCode, output.ToString());
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (Win32Exception) { }
            try { await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None); } catch (TimeoutException) { }
            ct.ThrowIfCancellationRequested();   // the run was stopped: that isn't a result
            return new Ran(-1, output.ToString(), TimedOut: true);
        }
    }

    /// <summary>A step's output as it comes, kept within <see cref="KeepHead"/> and <see cref="KeepTail"/>: the middle of something very long is dropped, and says so.</summary>
    private sealed class Kept
    {
        private readonly StringBuilder head = new();
        private readonly Queue<string> tail = new();
        private int tailSize;
        private long dropped;

        public void Add(string? line)
        {
            if (line == null) return;
            lock (head)
            {
                if (head.Length + line.Length < KeepHead && tail.Count == 0)
                {
                    head.Append(line).Append('\n');
                    return;
                }
                if (line.Length > KeepTail) line = line[..KeepTail];
                tail.Enqueue(line);
                tailSize += line.Length + 1;
                while (tailSize > KeepTail && tail.Count > 1)
                {
                    var gone = tail.Dequeue();
                    tailSize -= gone.Length + 1;
                    dropped += gone.Length + 1;
                }
            }
        }

        public override string ToString()
        {
            lock (head)
            {
                var all = new StringBuilder(head.ToString());
                if (dropped > 0) all.Append($"[… {dropped:N0} characters left out here …]\n");
                foreach (var line in tail) all.Append(line).Append('\n');
                return all.ToString();
            }
        }
    }

    /// <summary>Removes the copy, read-only files included; what can't be removed is left for the system's own cleanup.</summary>
    private static void Remove(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                try { File.SetAttributes(f, FileAttributes.Normal); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
