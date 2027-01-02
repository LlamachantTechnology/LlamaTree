using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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
/// <param name="temp">The folder each go's copy is made in; the machine's temporary folder when null, as it is for every run. (A test gives a folder of its own, to see what a go leaves behind without other goes' folders beside it.)</param>
internal sealed class CheckRunner(EngineeringStore store, TimeProvider? time = null, string? temp = null)
{
    /// <summary>What the git commands that read a commit and write its files out are started with, made from the go's own index and folder (a pull request's landing gives the variables that keep a stand-in for an object, a hook or a setting of the person's out). Null: as it always was.</summary>
    internal Func<IReadOnlyDictionary<string, string?>, IReadOnlyDictionary<string, string?>>? Checkout { get; init; }

    /// <summary>What a git command that only reads is started with: <see cref="Checkout"/> over nothing of its own. Null: as it always was.</summary>
    internal IReadOnlyDictionary<string, string?>? Reading => Checkout?.Invoke(new Dictionary<string, string?>());

    /// <summary>The folder copies are made in, where one was given: what applies the person's examples for the same run makes its copies there too.</summary>
    public string? Temp => temp;

    /// <summary>How the files a runner said it tested are read from what a step printed (<see cref="TestReports.Named"/>; a test gives its own).</summary>
    internal Func<string, RunnerNames> RunnerSaid { get; init; } = output => TestReports.Named(output);

    /// <summary>
    /// What gives a folder's real path (<see cref="OriginPaths.Real(string)"/>; a test gives its own). The folder a
    /// go's copy is made in is put through it once, when the copy's folder is named: the step is started there, and
    /// what it printed, what its build listed and what its processes loaded are all compared with that one name.
    /// </summary>
    internal Func<string, string> Real { get; init; } = OriginPaths.Real;

    /// <summary>The environment the checks are run from, in place of this process's own (a test gives one, so that what it sees doesn't depend on the machine's).</summary>
    internal IReadOnlyDictionary<string, string>? Parent { get; init; }

    /// <summary>
    /// Told, for a test, of each environment as it is used: "started" with what a step's process was started with
    /// (read back from what was handed to the system), and "read" with what was said, where a step's builds are read,
    /// to be the environment they ran in. Each with the step's place in the profile.
    /// </summary>
    internal Action<string, int, IReadOnlyDictionary<string, string>>? Environments { get; init; }

    /// <summary>
    /// The environment a step's process runs with, whole: <paramref name="parent"/>'s (this process's where not given)
    /// without the variables agents' sign-ins live in (<see cref="Withheld"/>); the two that make .NET's tools say
    /// what they did in English whatever the machine's language, so their counts can be read; what makes the
    /// processes of a step that is watched say what they load, into <paramref name="trace"/>
    /// (<see cref="DotNetOrigin.Environment"/>); and then <paramref name="extra"/>. This is the one place it is made:
    /// a process is started with exactly what this gives (<see cref="Start"/>), and what reads a step's builds is
    /// given the same (<see cref="DotNetOrigin.Given"/>), because a build takes every variable of its environment as
    /// a property of that name. A variable added here tomorrow is one the reader knows of without being told.
    /// </summary>
    internal static Dictionary<string, string> StepEnvironment(IReadOnlyDictionary<string, string>? parent = null, string? trace = null, IReadOnlyDictionary<string, string>? extra = null)
    {
        var all = new Dictionary<string, string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (parent != null) foreach (var (name, value) in parent) all[name] = value;
        else foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables()) all[e.Key.ToString() ?? ""] = e.Value?.ToString() ?? "";
        foreach (var name in all.Keys.Where(Withheld).ToList()) all.Remove(name);
        // .NET's tools say what they did in English whatever the machine's language, so their counts can be read.
        (all["DOTNET_CLI_UI_LANGUAGE"], all["VSLANG"]) = ("en", "1033");
        if (trace != null) foreach (var (name, value) in DotNetOrigin.Environment(trace, name => all.GetValueOrDefault(name))) all[name] = value;
        foreach (var (name, value) in extra ?? new Dictionary<string, string>()) all[name] = value;
        return all;
    }

    /// <summary>Makes <paramref name="all"/> the whole environment of the process <paramref name="psi"/> starts: nothing of this process's own is left beside it.</summary>
    internal static void Start(ProcessStartInfo psi, IReadOnlyDictionary<string, string> all)
    {
        psi.Environment.Clear();
        foreach (var (name, value) in all) psi.Environment[name] = value;
    }

    /// <summary>The most kept of one step's output: its start and its end, where a failure's summary is.</summary>
    public const int KeepHead = 100_000, KeepTail = 400_000;

    /// <summary>The most kept of one line of it. A longer one is shortened to this, so that it can't push out everything kept before it.</summary>
    public const int KeepLine = 100_000;

    private readonly TimeProvider time = time ?? TimeProvider.System;

    /// <summary>
    /// Variables no check is given: where agents and the tools around them keep what signs them in. Checks are given
    /// the rest of this process's environment, as a build needs it.
    /// </summary>
    internal static bool Withheld(string name) =>
        Prefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || Names.Contains(name);

    private static readonly string[] Prefixes = ["ANTHROPIC_", "CLAUDE_", "OPENAI_", "CODEX_", "GEMINI_", "XAI_", "GROK_", "OPENCODE_", "OPENROUTER_", "LLAMATREE_"];
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase) { "GOOGLE_API_KEY", "GH_TOKEN", "GITHUB_TOKEN", "GITHUB_PERSONAL_ACCESS_TOKEN" };

    /// <summary>The variables no check is given, in words: said where a check's access is shown before it runs, and in a run's record.</summary>
    internal static string WithheldText => "those whose names begin " + string.Join(", ", Prefixes) + ", and " + string.Join(", ", Names.Order(StringComparer.Ordinal));

    /// <summary>Where <paramref name="executable"/> would be started from on this computer, as a check finds it; null when it isn't found.</summary>
    internal static string? Where(string executable) => Find(executable);

    /// <summary>A short fingerprint of this machine as a place to run <paramref name="profile"/>: its system, and where each of the profile's programs is found.</summary>
    /// <summary>
    /// The folder <paramref name="repo"/> as <paramref name="output"/> names it (itself or something inside it), or null:
    /// the checks run in a copy elsewhere, which has no way to that folder of its own.
    /// </summary>
    internal static string? Mentions(string output, string repo)
    {
        string full;
        try { full = Path.GetFullPath(repo).TrimEnd('\\', '/'); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        if (full.Length < 4) return null;
        var how = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var form in new[] { full, full.Replace('\\', '/') }.Distinct())
            for (var at = output.IndexOf(form, how); at >= 0; at = output.IndexOf(form, at + 1, how))
            {
                // That very folder, not a neighbour whose name begins the same way.
                var next = at + form.Length < output.Length ? output[at + form.Length] : '\n';
                if (next is '\\' or '/' or '\n' or '\r' or ' ' or '"' or '\'' or ')' or ':' or ',') return full;
            }
        return null;
    }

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

    /// <summary>The store the goes' output and tests' names are kept in.</summary>
    internal EngineeringStore Store => store;

    /// <summary>The tests kept under a step's <see cref="StepEvidence.NamesRef"/> for <paramref name="run"/>; null when they're no longer there.</summary>
    public Func<string, TestNames?> NamesOf(EngineeringRun run) =>
        reference => store.ReadArtifact(run.RunId, reference) is { } text ? TestCount.Parse(text) : null;

    /// <summary>
    /// Runs <paramref name="profile"/> on <paramref name="candidate"/> (a full commit id in <paramref name="repo"/>) and
    /// gives the evidence, its log already kept, with what each step did. When it fails and <paramref name="baseline"/>
    /// is given, the same checks are run there too, every step of them, and the step that failed is compared with the
    /// same step there (<see cref="FailureComparison"/>): new, there before, or not known. A go that ends well is
    /// <see cref="CheckOutcome.Passed"/> here; whether that is enough is <see cref="CheckPolicy"/>'s to say. Never
    /// throws for what the checks do; cancelling stops them.
    /// </summary>
    /// <param name="everyStep">Run each step whether or not an earlier one failed: for a commit whose tests are to be known, not judged.</param>
    /// <param name="there">The baseline in words.</param>
    /// <param name="origin">
    /// Whether to look into where each step's tests take their code from (<see cref="StepEvidence.Origin"/>), on
    /// <paramref name="candidate"/> only: for a go that is to be judged. Not for one that is there to be compared with
    /// (the starting commit, a copy with a file broken), where nothing would be made of it.
    /// </param>
    public async Task<EngineeringEvidence> RunAsync(string repo, EngineeringRun run, CheckProfile profile, string candidate, string? baseline = null, CancellationToken ct = default,
        bool everyStep = false, string there = "the commit the run started from", bool origin = true)
    {
        var started = Stopwatch.GetTimestamp();
        // What this go is for, by whoever asked for it (Begin); nobody having said, it isn't known.
        var noted = Noted.Value;
        var purpose = noted?.For(candidate, baseline != null) ?? CheckPurpose.Unknown;
        var (waited, waitedThere) = (new Waited(), (Waited?)null);
        var log = new StringBuilder();
        var evidence = new EngineeringEvidence
        {
            EvidenceId = Guid.NewGuid().ToString("N")[..12], RunId = run.RunId, ProfileId = profile.Id, ProfileVersion = profile.Version, CandidateCommit = candidate,
            PlanRevision = run.PlanRevision, EnvironmentId = EnvironmentOf(profile), At = time.GetUtcNow().UtcDateTime,
        };
        var once = await OnceAsync(repo, profile, candidate, log, everyStep, ct, origin, waited, since: baseline);
        noted?.Add(new CheckInvocation(purpose, profile.Id, candidate, evidence.At, once.Steps.Sum(s => s.DurationMs), (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            waited.Ms, waited.For, once.Outcome, baseline != null ? evidence.EvidenceId : null));
        (evidence.TreeId, evidence.Outcome, evidence.ExitCode, evidence.Tests, evidence.Note) = (once.Tree ?? "", once.Outcome, once.ExitCode, once.Tests, once.Note);

        if (once.Outcome == CheckOutcome.Failed && baseline != null && baseline != candidate && once.Step >= 0)
        {
            evidence.BaselineCommit = baseline;
            log.Append($"\n==== The same checks on {there}, every step of them ====\n");
            var (thereAt, thereFrom) = (time.GetUtcNow().UtcDateTime, Stopwatch.GetTimestamp());
            var was = await OnceAsync(repo, profile, baseline, log, everyStep: true, ct, wait: waitedThere = new Waited());
            noted?.Add(new CheckInvocation(CheckPurpose.Comparison, profile.Id, baseline, thereAt, was.Steps.Sum(s => s.DurationMs), (long)Stopwatch.GetElapsedTime(thereFrom).TotalMilliseconds,
                waitedThere.Ms, waitedThere.For, was.Outcome, evidence.EvidenceId));
            var (now, step) = (once.Did[once.Step], once.Step < was.Did.Count ? was.Did[once.Step] : null);
            static Dictionary<TestCase, int>? Times(Did d, Func<TestSeen, bool> which) => d.Count.Names?.Where(which).GroupBy(n => n.Case).ToDictionary(g => g.Key, g => g.Count());
            // What it printed is cut short when lines were dropped from it or one was shortened: either keeps two failures from being called the same.
            static FailedStep Of(int i, Did d) => new(i, d.Evidence.ExitCode, d.Said, d.Evidence.Truncated || d.Evidence.Clipped, d.Count.Executed, Times(d, n => n.Result != TestResult.Skipped),
                Times(d, n => n.Result == TestResult.Failed), d.Count.Failed);
            // The step there is judged as every step is: ending with 0 isn't passing when its report lists a failure,
            // or when it showed nothing of the tests it is there to run.
            var came = step is { Evidence.Ran: true } ? step.Evidence.Outcome : null;
            var (outcome, note, told) = FailureComparison.Classify(Of(once.Step, now), came == StepOutcome.Failed ? Of(once.Step, step!) : null, came == StepOutcome.Passed,
                came == StepOutcome.Inconclusive ? "it ended there without showing what its tests came to" : was.Steps.Count == 0 ? was.Note : "it isn't installed, or ran out of time", there);
            (evidence.Outcome, evidence.Note) = (outcome, once.Note + note);
            if (told != null) log.Append(told);
        }

        // Which tests ran, by name, kept beside the output: a later go is held against them.
        evidence.Steps = once.Steps;
        foreach (var d in once.Did) KeepNames(run.RunId, d.Evidence, d.Count);

        evidence.DurationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        (evidence.Purpose, evidence.WaitedMs, evidence.WaitedFor) = (purpose, waited.Ms + (waitedThere?.Ms ?? 0), waited.For ?? waitedThere?.For);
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

    /// <summary>
    /// Keeps the tests <paramref name="count"/> lists by name beside the run, and notes where on <paramref name="kept"/>.
    /// When they can't be kept by name (more than are kept, a list longer than an artifact holds, or the disk
    /// refusing), the totals stand, the step's tests are marked as known by number only, and why is noted: what is
    /// left is never taken for each test by name.
    /// </summary>
    internal void KeepNames(string runId, StepEvidence kept, TestCount count)
    {
        void ByNumber(string why) => (kept.Counted, kept.NamesRef, kept.CountOnlyWhy) = (Counting.Count, null, why);
        if (count.Names == null)
        {
            if (count.CountOnly != null) ByNumber(count.CountOnly);
            return;
        }
        var names = count.NamesText!;
        if (names.Length > EngineeringStore.MaxNames)
        {
            ByNumber($"The names of its {count.Names.Count:N0} tests come to {names.Length:N0} characters, more than the {EngineeringStore.MaxNames:N0} that are kept: they are known by number only.");
            return;
        }
        try { kept.NamesRef = store.WriteArtifact(runId, names, EngineeringStore.MaxNames); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ByNumber($"The names of its tests couldn't be kept ({ex.Message.TrimEnd('.')}): they are known by number only."); }
    }

    /// <summary>How long one go waited for something another go was using, and for what: nothing, until it had to.</summary>
    private sealed class Waited
    {
        public long Ms;
        public string? For;
    }

    /// <summary>A resource as the person wrote it in <paramref name="profile"/>, for the key it is compared by.</summary>
    private static string Named(CheckProfile profile, string key) => profile.Resources.FirstOrDefault(r => CheckLeases.KeyOf(r) == key)?.Trim() ?? key;

    /// <summary>Told when a go finds something it needs in use and begins to wait for it, with the resource's name as it is compared.</summary>
    internal Action<string>? Waiting { get; set; }

    private static readonly AsyncLocal<Asked?> Noted = new();

    // Standalone target preparation has no EngineeringRuns.LandAsync scope. A caller's scope
    // (including a diagnostic purpose) must always win.
    internal static Asked? ForLanding() => Noted.Value == null ? Begin(CheckPurpose.Landing, CheckPurpose.Target) : null;

    /// <summary>
    /// Says what the goes at the checks made from here on are for, until what is returned is disposed: whoever asks
    /// for checks knows why, and each go is kept with it (<see cref="Asked.Goes"/>, <see cref="EngineeringEvidence.Purpose"/>).
    /// It holds for everything awaited inside the method that called this, whichever runner makes the go, and for
    /// nothing outside it. A go that is given a commit to compare a failure with is the one a result rests on:
    /// <paramref name="judged"/>, and the comparison inside it is noted apart. Any other go is <paramref name="plain"/>
    /// when it is of <paramref name="plainCommit"/> (or, with no commit named, when it comes before the judged one),
    /// and otherwise a copy with a file broken on purpose (<see cref="CheckPurpose.Probe"/>).
    /// </summary>
    public static Asked Begin(string judged, string? plain = null, string? plainCommit = null)
    {
        var asked = new Asked(judged, plain, plainCommit, Noted.Value);
        Noted.Value = asked;
        return asked;
    }

    /// <summary>What a stretch of goes at the checks is for (<see cref="Begin"/>), and each go made in it.</summary>
    internal sealed class Asked(string judged, string? plain, string? plainCommit, Asked? before) : IDisposable
    {
        private readonly List<CheckInvocation> goes = [];
        private bool judgedYet;

        /// <summary>Each go made so far, in the order they began.</summary>
        public IReadOnlyList<CheckInvocation> Goes { get { lock (goes) return [.. goes]; } }

        internal string For(string commit, bool compared)
        {
            lock (goes)
            {
                if (compared) { judgedYet = true; return judged; }
                return plain != null && (plainCommit != null ? commit == plainCommit : !judgedYet) ? plain : CheckPurpose.Probe;
            }
        }

        internal void Add(CheckInvocation go) { lock (goes) goes.Add(go); }

        public void Dispose() { if (Noted.Value == this) Noted.Value = before; }
    }

    /// <summary>One step as it went: what is kept of it, what it printed (the folder of its own go left out), and the tests it showed.</summary>
    private sealed record Did(StepEvidence Evidence, string Said, TestCount Count);

    /// <param name="Step">For a go that didn't pass: the first step that kept it from passing, counted from 0; -1 when it never got to a step.</param>
    /// <param name="Did">Each step that was started, in order.</param>
    private sealed record Once(string Outcome, string? Tree, int? ExitCode, int? Tests, string Note, int Step, List<Did> Did)
    {
        public List<StepEvidence> Steps => [.. Did.Select(d => d.Evidence)];
    }

    /// <summary>
    /// One go at the profile on one commit, in a fresh copy of its files that's removed afterwards. It stops at the
    /// first step that doesn't end well, unless <paramref name="everyStep"/>: then the rest are run all the same, and
    /// the go is still what its first trouble made it.
    /// </summary>
    /// <param name="origin">Whether to look into where each step's tests take their code from.</param>
    /// <param name="wait">Told how long it waited for something another go was using, and for what.</param>
    /// <param name="since">The commit this one is held against, where it is a candidate: what differs from it is the work, whose own code a step's tests must be seen to load (<see cref="DotNetOrigin.Decide"/>). Null: no work is asked after.</param>
    private async Task<Once> OnceAsync(string repo, CheckProfile profile, string commit, StringBuilder log, bool everyStep, CancellationToken ct, bool origin = false, Waited? wait = null, string? since = null)
    {
        var did = new List<Did>();
        Once Incomplete(string why, string? tree = null, int? code = null, int step = -1) => new(CheckOutcome.Incomplete, tree, code, null, why, step, did);
        if (profile.Steps.Count == 0) return Incomplete("This set of checks has no steps.");
        var treeOf = await GitService.RunAsync(repo, ["rev-parse", "--verify", "-q", "--end-of-options", commit + "^{tree}"], environment: Checkout?.Invoke(new Dictionary<string, string?>()), ct: ct);
        if (!treeOf.Ok || treeOf.Text.Trim() is not { Length: >= 40 } tree) return Incomplete("That commit isn't in the repository.");

        var folder = Path.Combine(Real(temp ?? Path.GetTempPath()), "llamatree-check-" + Guid.NewGuid().ToString("N")[..12]);
        var index = folder + ".index";
        IReadOnlyDictionary<string, string?> env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index, ["GIT_WORK_TREE"] = folder };
        env = Checkout?.Invoke(env) ?? env;
        IDisposable? lease = null;
        List<string> traces = [];   // each folder a step's processes said what they loaded into: beside the copy, and gone with it whatever happens
        try
        {
            // What these checks can't share with another go is held from before the first step to after the last.
            var waited = Stopwatch.GetTimestamp();
            string? waitedFor = null;
            lease = await CheckLeases.AcquireAsync(profile.Resources, ct, name => { waitedFor ??= name; Waiting?.Invoke(name); });
            // Kept with the go, and not only in what it printed: none when everything was free at once.
            if (waitedFor != null && wait != null) (wait.Ms, wait.For) = ((long)Stopwatch.GetElapsedTime(waited).TotalMilliseconds, Named(profile, waitedFor));
            if (waitedFor != null) log.Append($"[waited {Stopwatch.GetElapsedTime(waited).TotalSeconds:N0} s for \"{waitedFor}\", which another go at some checks was using]\n");

            Directory.CreateDirectory(folder);
            // The commit's files, written out through an index of this go's own: the repository's index, folder and
            // branches aren't involved.
            var read = await GitService.RunAsync(repo, ["read-tree", tree], environment: env, ct: ct);
            var written = read.Ok ? await GitService.RunAsync(repo, ["checkout-index", "-a", "-u"], environment: env, timeout: TimeSpan.FromMinutes(10), ct: ct) : read;
            if (!written.Ok) return Incomplete("The commit's files couldn't be written out to check: " + written.Error.Trim(), tree);
            log.Append($"Commit {commit}\nTree {tree}\n");

            var (tests, counted) = (0, false);
            HashSet<string>? tracked = null;   // the commit's own files, listed once when a step's build is held against them
            WorkChanged? work = null;          // what differs from the commit this one is held against, read once
            Once? first = null;   // what the go came to, at the first step that kept it from passing
            for (var i = 0; i < profile.Steps.Count; i++)
            {
                var step = profile.Steps[i];
                var line = $"{step.Executable} {string.Join(' ', step.Arguments)}";
                var kept = new StepEvidence { Step = i, Command = EngineeringBoard.Line(step), Tests = step.Tests };
                log.Append($"\n$ {line}\n");
                var before = step.Report != null && TestReports.PathProblem(step.ReportPath) == null ? TestReports.Search(folder, step.ReportPath!) : null;
                // A step that runs .NET tests is given a folder beside the copy, never inside it, for its processes to
                // say what they load. The step runs once, as it would without: when the folder can't be made, it runs
                // as it is and its origin says why nothing was seen. A step that isn't there to run tests isn't asked.
                var (trace, untraced) = (origin && step.Tests && DotNetOrigin.Applies(step) ? folder + "-trace-" + i : null, (string?)null);
                if (trace != null)
                    try { Directory.CreateDirectory(trace); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { (trace, untraced) = (null, $"What its processes loaded couldn't be observed: the folder for it couldn't be made ({ex.Message.TrimEnd('.')})."); }
                if (trace != null) traces.Add(trace);
                var from = Stopwatch.GetTimestamp();
                // What the step's process runs with, made once: the process is started with it, and what reads its builds is given it.
                var environment = StepEnvironment(Parent, trace);
                var ran = await StepAsync(step, folder, ct, environment, Environments == null ? null : started => Environments("started", i, started));
                kept.DurationMs = (long)Stopwatch.GetElapsedTime(from).TotalMilliseconds;
                log.Append(ran.Output);
                var said = ran.Output.Replace(folder, ".", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
                (kept.Truncated, kept.Clipped) = (ran.Truncated, ran.Clipped);
                if (ran.Missing || ran.TimedOut)
                {
                    if (ran.TimedOut) log.Append($"\n[stopped after {step.TimeoutSeconds} s without finishing]\n");
                    kept.Outcome = StepOutcome.Inconclusive;
                    if (trace != null) Remove(trace);
                    did.Add(new Did(kept, said, new TestCount(null, null, null, null, null)));
                    first ??= Incomplete(ran.Missing ? $"\"{step.Executable}\" isn't installed here, or isn't on the path." : $"\"{step.Executable}\" was stopped after {step.TimeoutSeconds} s without finishing.", tree, step: i);
                    if (everyStep) continue;
                    return first;
                }
                log.Append($"\n[exit code {ran.ExitCode}]\n");
                (kept.Ran, kept.ExitCode) = (true, ran.ExitCode);

                // A report file is read whole whatever became of what was printed. Names or a number read from what
                // was printed, and what the runner says it tested, are only as whole as what was kept of it.
                var cut = ran.Truncated || ran.Clipped;
                // What the runner said it tested, read once: whether it tested somewhere else, and where its tests took
                // their code from, both go by this one reading, and by whether it is all there was to read.
                var runner = RunnerSaid(ran.Output);
                var whole = runner.Whole && !cut;
                var count = TestReports.Read(step, ran.Output, folder, before?.Files, before?.Problem, cut);
                (kept.Executed, kept.Passed, kept.Failed, kept.Skipped, kept.Counted, kept.Problem) = (count.Executed, count.Passed, count.Failed, count.Skipped, count.Counted, count.Problem);
                if (step.Tests && !step.Countable) kept.Problem = "LlamaTree has no way to read how many tests this command ran: it needs a report file or a pattern for what it prints.";
                // What a runner says it tested: inside this copy, or somewhere else.
                if (runner.Files is { Count: > 0 } loaded)
                {
                    var top = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
                    var inside = (string p) => new[] { Path.GetFullPath(p), Path.GetFullPath(p).StartsWith("/private/", StringComparison.Ordinal) ? Path.GetFullPath(p)["/private".Length..] : "/private" + Path.GetFullPath(p) }
                        .Any(full => full.StartsWith(top, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
                    // One named outside the copy is known whatever was left out; that all of them are inside it isn't.
                    (kept.Elsewhere, kept.InCopy) = (loaded.FirstOrDefault(p => !inside(p)), loaded.All(inside) && whole);
                }
                // Or what it printed names the folder the run was started in: a copy has no reason to know of it, so
                // something the command used (a path it was set up with, a package installed from there) led it back.
                // Not proof by itself (a tool may print where it was started from): it counts against a step that
                // also fails to notice a file broken in the copy.
                if (step.Tests && !Path.GetFullPath(folder).StartsWith(Path.GetFullPath(repo), StringComparison.OrdinalIgnoreCase)) kept.Mentioned = Mentions(ran.Output, repo);
                // Where its tests took their code from, as far as something that watched says. Whatever goes wrong in
                // finding out, the step's own result stands: its origin then says nothing was shown, and why.
                if (trace != null || untraced != null)
                    try
                    {
                        if (trace == null) kept.Origin = StepOrigin.Unseen(i, "dotnet", false, count.Executed, untraced!);
                        else
                        {
                            tracked ??= await TrackedAsync(repo, tree, Reading, ct);
                            Environments?.Invoke("read", i, environment);
                            var build = DotNetOrigin.Manifest(folder, tracked.Contains, given: DotNetOrigin.Given(step, [.. profile.Steps.Take(i)], environment), held: tracked);
                            // What the runner named is given as far as it was read, with whether that is all of it: fewer names are never taken for none.
                            var named = runner.Files;
                            if (since != null && since != commit) work ??= new WorkChanged(await CandidateBuilder.ChangesAsync(repo, since, commit, Reading));
                            kept.Origin = DotNetOrigin.Decide(i, build, DotNetOrigin.Loads(trace, [.. build.Assemblies.Select(a => a.Name), .. named.Select(OriginPaths.NameOf)]), named, count.Executed, work: work, cut: !whole) with { Behaviour = StepOrigin.BehaviourNotAsked };
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        kept.Origin = StepOrigin.Unseen(i, "dotnet", false, count.Executed, $"What its processes loaded couldn't be read ({ex.Message.TrimEnd('.')}).");
                    }
                    finally { if (trace != null) Remove(trace); }
                else if (origin && step.Tests && !string.IsNullOrWhiteSpace(step.OriginModule))
                    kept.Origin = await ModuleAsync(step, i, folder, count.Executed, log, ct);
                if (kept.Origin is { } seen) log.Append($"\n[where its tests took their code from ({seen.Adapter}{(seen.Preview ? ", a preview" : "")}): {seen.Loaded.Why}]\n");
                did.Add(new Did(kept, said, count));
                if (count.Executed is { } n) (tests, counted) = (tests + (count.Passed ?? n), true);

                // What the step came to, from how it ended and what it showed together (CheckPolicy.Step, as for every go).
                var verdict = CheckPolicy.Step(step, kept);
                (kept.Outcome, kept.Conflict) = (verdict.Outcome, verdict.Conflict);
                if (verdict.Conflict != null) log.Append($"\n[{verdict.Conflict} It is taken as failed.]\n");
                if (verdict.Outcome == StepOutcome.Failed)
                {
                    // The exit code kept is the command's own, also where the report is what makes it a failure.
                    first ??= new Once(CheckOutcome.Failed, tree, ran.ExitCode, counted ? tests : null,
                        $"\"{line}\" {verdict.Why}" + (ran.ExitCode != 0 && verdict.Conflict != null ? " What it showed of its tests lists none that failed: the two don't agree, and it stays a failure." : ""), i, did);
                    if (everyStep) continue;
                    return first with { Tests = counted ? tests : null };
                }
                // A step that is there to run tests proves nothing by ending well: it must say it ran some, itself.
                if (verdict.Outcome != StepOutcome.Passed)
                {
                    log.Append("\n[this step is there to run tests, and wasn't seen to run enough of them]\n");
                    first ??= Incomplete($"\"{line}\" {verdict.Why}", tree, 0, i);
                    if (everyStep) continue;
                    return first;
                }
            }
            if (first != null) return first with { Tests = counted ? tests : null };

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
            return new Once(CheckOutcome.Passed, tree, 0, counted ? tests : null, counted ? $"Passed: {tests} test{(tests == 1 ? "" : "s")}." : "Passed.", -1, did);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Incomplete("The checks couldn't be run: " + ex.Message, tree);
        }
        finally
        {
            lease?.Dispose();
            foreach (var trace in traces) Remove(trace);
            Remove(folder);
            foreach (var f in new[] { index, index + ".lock" })
                try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The files the commit itself holds (from the copy's top, forward slashes): none of them is something a step built.</summary>
    private static async Task<HashSet<string>> TrackedAsync(string repo, string tree, IReadOnlyDictionary<string, string?>? environment, CancellationToken ct)
    {
        var listed = await GitService.RunAsync(repo, ["ls-tree", "-r", "--name-only", "-z", "--full-tree", tree], maxOutputBytes: 64 << 20, environment: environment, ct: ct);
        if (!listed.Ok || listed.Truncated) throw new IOException("Git couldn't list the commit's files" + (listed.Truncated ? ": there are too many" : ": " + listed.Error.Trim()));
        return new HashSet<string>(listed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    /// <summary>
    /// For a step that names the application's module (<see cref="CheckStep.OriginModule"/>): its own interpreter is
    /// asked, in the copy and after the step, where it finds that module (<see cref="ModuleProbe"/>). Always a
    /// preview. The step itself isn't run again, and nothing here changes what it came to.
    /// </summary>
    private static async Task<StepOrigin> ModuleAsync(CheckStep step, int i, string folder, int? executed, StringBuilder log, CancellationToken ct)
    {
        var module = step.OriginModule!.Trim();
        if (ModuleProbe.For(step, module) is not { } probe)
            return StepOrigin.Unseen(i, "none", true, executed, $"Which interpreter \"{step.Executable}\" runs can't be told from the command, so it couldn't be asked where it finds {module}.");
        try
        {
            var asked = await ModuleProbe.RunAsync(probe, folder, ct);
            log.Append($"\n[asked {probe.Executable} where it finds {module}]\n").Append(asked.Output);
            if (asked.Missing || asked.TimedOut)
                return StepOrigin.Unseen(i, probe.Kind, true, executed, asked.Missing ? $"\"{probe.Executable}\" couldn't be started to ask where it finds {module}." : $"\"{probe.Executable}\" didn't answer in time where it finds {module}.");
            // The interpreter answers with the folder's name in full; the copy's own path may have it in a short form.
            return ModuleProbe.Decide(i, probe.Kind, asked.Output, OriginPaths.Listed(folder), executed) with { Behaviour = StepOrigin.BehaviourNotAsked };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StepOrigin.Unseen(i, probe.Kind, true, executed, $"Where it finds {module} couldn't be asked ({ex.Message.TrimEnd('.')}).");
        }
    }

    /// <summary>What a failed step's output names as failing (see <see cref="FailureComparison.Failures"/>).</summary>
    internal static IReadOnlyList<string> Failures(string? output) => FailureComparison.Failures(output);

    /// <param name="Truncated">Whether lines were dropped from the middle of what it printed.</param>
    /// <param name="Clipped">Whether a line it printed was shortened.</param>
    private sealed record Ran(int ExitCode, string Output, bool TimedOut = false, bool Missing = false, bool Truncated = false, bool Clipped = false);

    /// <summary>One step in <paramref name="folder"/>: the program started directly with its arguments, both of its outputs read together, stopped with everything it started when its time is up.</summary>
    /// <param name="environment">Everything its process runs with (<see cref="StepEnvironment"/>).</param>
    /// <param name="started">Told what the process is started with, as handed to the system (a test asks).</param>
    private static async Task<Ran> StepAsync(CheckStep step, string folder, CancellationToken ct, IReadOnlyDictionary<string, string> environment, Action<IReadOnlyDictionary<string, string>>? started = null)
    {
        var psi = new ProcessStartInfo(step.Executable)
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in step.Arguments) psi.ArgumentList.Add(a);
        Start(psi, environment);
        started?.Invoke(psi.Environment.ToDictionary(v => v.Key, v => v.Value ?? "", OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal));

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
            return new Ran(process.ExitCode, output.ToString(), Truncated: output.Dropped, Clipped: output.Clipped);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (Win32Exception) { }
            try { await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None); } catch (TimeoutException) { }
            ct.ThrowIfCancellationRequested();   // the run was stopped: that isn't a result
            return new Ran(-1, output.ToString(), TimedOut: true, Truncated: output.Dropped, Clipped: output.Clipped);
        }
    }

    /// <summary>
    /// A step's output as it comes, kept within <see cref="KeepHead"/> and <see cref="KeepTail"/>: the middle of
    /// something very long is dropped, and one line longer than <see cref="KeepLine"/> is shortened. Each says so where it
    /// happened, and each is told apart (<see cref="Dropped"/>, <see cref="Clipped"/>).
    /// </summary>
    internal sealed class Kept
    {
        private readonly StringBuilder head = new();
        private readonly Queue<string> tail = new();
        private int tailSize;
        private long dropped, clipped;

        /// <summary>Whether whole lines were left out of the middle for length.</summary>
        public bool Dropped { get { lock (head) return dropped > 0; } }

        /// <summary>Whether a line was shortened for length.</summary>
        public bool Clipped { get { lock (head) return clipped > 0; } }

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
                if (line.Length > KeepLine)
                {
                    var over = line.Length - KeepLine;
                    clipped += over;
                    line = line[..KeepLine] + $"[… {over:N0} characters of this line left out …]";
                }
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
