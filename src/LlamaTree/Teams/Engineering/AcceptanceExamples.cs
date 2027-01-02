using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LlamaTree.Teams.Engineering;

/// <summary>What kind of work the kept examples are there to hold to account.</summary>
internal static class AcceptanceKind
{
    /// <summary>Something is wrong on the starting commit: the examples must fail there, for the reason given, and pass on the result.</summary>
    public const string BugFix = "bug-fix";
    /// <summary>Nothing is to behave differently: the examples must pass on the starting commit and on the result.</summary>
    public const string Refactor = "refactor";
    /// <summary>Something new: the examples say what it is to do, and must pass on the result. What they do on the starting commit is recorded and decides nothing.</summary>
    public const string Feature = "feature";
}

/// <summary>One thing the person expects, by the name the evaluator reports it by.</summary>
/// <param name="Name">What the evaluator calls this example in its report of each of them, and prints as its assertion's message when it fails ("adjacent").</param>
/// <param name="Expected">The expected value or behaviour in the person's words.</param>
internal sealed record AcceptanceExample(string Name, string Expected);

/// <summary>A file kept with a set, and the hash of its contents.</summary>
/// <param name="Evaluator">Whether it is part of the evaluator (the program that judges) and not of the examples (what is expected).</param>
internal sealed record KeptFile(string Name, string Hash, bool Evaluator);

/// <summary>
/// How the evaluator is started. In <paramref name="Arguments"/>, "{checkout}" stands for the folder being judged,
/// "{evaluator}" for the folder the kept files are in (it runs in the latter), and "{report}" for the file it
/// reports each example in, made anew for each go (<see cref="ExampleReports"/>).
/// </summary>
internal sealed record EvaluatorCommand(string Executable, IReadOnlyList<string> Arguments, int TimeoutSeconds = 300);

/// <summary>
/// The person's acceptance examples as kept for a run: what they expect, how it is tried and by what, bound to a
/// version, the commit the run started from and the contents of every file (<see cref="Identity"/>).
/// </summary>
/// <param name="Version">1 for the first kept; one more each time the examples or the evaluator change. Earlier versions stay where they are.</param>
/// <param name="Kind">An <see cref="AcceptanceKind"/>.</param>
/// <param name="BaseCommit">The commit the run started from, in full: where a bug must show and a refactor must already hold.</param>
/// <param name="EvaluatorHash">A hash of the evaluator: its command and each of its files by name and contents.</param>
/// <param name="ExamplesHash">A hash of what is expected: the kind, each example and each examples file.</param>
/// <param name="Why">For a version after the first: why the requirement changed, in the person's words.</param>
internal sealed record AcceptanceSet(int Version, string Kind, string BaseCommit, EvaluatorCommand Command, IReadOnlyList<AcceptanceExample> Examples, IReadOnlyList<KeptFile> Files,
    string EvaluatorHash, string ExamplesHash, DateTime At, string? Why = null)
{
    /// <summary>What evidence is bound to: the evaluator and the examples together. Evidence under another identity says nothing about this set.</summary>
    public string Identity => EvaluatorHash[..Math.Min(16, EvaluatorHash.Length)] + "-" + ExamplesHash[..Math.Min(16, ExamplesHash.Length)];
}

/// <summary>What applying a set to one commit came to.</summary>
internal static class BehaviourOutcome
{
    /// <summary>
    /// Every example held, each by its own name: the evaluator reported every kept example as holding, none twice and
    /// none that isn't kept, and ended with 0. The only outcome under which the examples are shown to hold, and no
    /// result has it without that report (<see cref="BehaviourEvidence.Outcome"/>).
    /// </summary>
    public const string Passed = "passed";
    /// <summary>
    /// The evaluator ended with 0 and reported no example: it ended well, and nothing says which examples it tried.
    /// Never taken as the examples holding. What a result kept before examples were reported one by one is read as.
    /// </summary>
    public const string EndedWell = "ended-unreported";
    /// <summary>
    /// The evaluator reported, and what it reported isn't enough to go by: not every kept example, one twice, a name
    /// that isn't kept, a report that can't be read, or every example as holding from an evaluator that ended badly.
    /// Not a pass, and not a failure.
    /// </summary>
    public const string Insufficient = "insufficient";
    /// <summary>The evaluator reached an example and it didn't hold: the expected behaviour isn't there.</summary>
    public const string FailedExpectation = "failed-expectation";
    /// <summary>The evaluator didn't get as far as an example: a build error, something missing, a crash, its time ran out. Says nothing about the behaviour.</summary>
    public const string Broken = "broken";
}

/// <summary>Which commit of a run a set was applied to.</summary>
internal static class BehaviourRole
{
    public const string Base = "base", Candidate = "candidate", Repaired = "repaired", Landing = "landing";
}

/// <summary>
/// What an evaluator reported of the kept examples one by one, in the file LlamaTree gave it for that go
/// (<see cref="ExampleReports"/>), held against the names of the set it was run for. Kept inside the result of that
/// go (<see cref="BehaviourEvidence.Report"/>) and nowhere else, so it is bound to what that result is bound to: the
/// version, the identity, the commit and the tree.
/// </summary>
/// <param name="Held">The kept examples reported as holding, in the set's order.</param>
/// <param name="Failed">Those reported as not holding.</param>
/// <param name="Missing">Those not reported. With a <paramref name="Problem"/>: all of them, since nothing of such a report is counted.</param>
/// <param name="Problem">Why the report can't be gone by at all (one twice, a name that isn't kept, unreadable, too large, another format); null when it can.</param>
internal sealed record ExampleReport(IReadOnlyList<string> Held, IReadOnlyList<string> Failed, IReadOnlyList<string> Missing, string? Problem = null)
{
    // Read from a file that leaves one of them out, each is empty: a report with nothing in it, which is never whole.
    public IReadOnlyList<string> Held { get; init; } = Held ?? [];
    public IReadOnlyList<string> Failed { get; init; } = Failed ?? [];
    public IReadOnlyList<string> Missing { get; init; } = Missing ?? [];

    /// <summary>How many examples the set has.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int Of => Held.Count + Failed.Count + Missing.Count;
    /// <summary>How many of them were reported.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int Reported => Held.Count + Failed.Count;
    /// <summary>Whether every kept example was reported, and as holding. The one place that says so.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Whole => Problem == null && Held.Count > 0 && Failed.Count == 0 && Missing.Count == 0 && Held.Distinct(StringComparer.Ordinal).Count() == Held.Count;

    /// <summary>For a test, and nothing else: the report of an evaluator that found every example of <paramref name="set"/> to hold.</summary>
    internal static ExampleReport AllHeld(AcceptanceSet set) => new([.. set.Examples.Select(e => e.Name)], [], []);
}

/// <summary>One application of a set to one commit. Made to be kept in the run.</summary>
/// <param name="Version">The set's version, and <paramref name="Identity"/> its identity, as it was applied.</param>
/// <param name="Role">A <see cref="BehaviourRole"/>.</param>
/// <param name="Outcome">A <see cref="BehaviourOutcome"/>.</param>
/// <param name="Example">
/// An example that didn't hold, by name, when one didn't: the first of them as the set declares its examples where the
/// evaluator reported which failed, and the one name it printed where it reported nothing. One name for a line of
/// text and for results kept before failures were compared whole; what is decided goes by every failed name
/// (<see cref="AcceptanceRules.Known"/>), never by this one.
/// </param>
/// <param name="Message">What the evaluator said as it ended badly: its assertion's message, or the last thing it printed.</param>
/// <param name="LogRef">The artifact holding everything it printed.</param>
/// <param name="Report">What the evaluator reported of the examples one by one; null when it reported nothing, as in every result kept before reports were read.</param>
internal sealed record BehaviourEvidence(int Version, string Identity, string Commit, string Tree, string Role, string Outcome, int? ExitCode, string? Example, string? Message, string? LogRef, DateTime At, ExampleReport? Report = null)
{
    /// <summary>
    /// A <see cref="BehaviourOutcome"/>. Never <see cref="BehaviourOutcome.Passed"/> without a report of every example
    /// holding, however the result was made or read: a pass with no report (what ending with 0 was kept as before
    /// examples were reported one by one) is <see cref="BehaviourOutcome.EndedWell"/>, and one whose report isn't
    /// whole is <see cref="BehaviourOutcome.Insufficient"/>. So a result read from a file opens as the weaker thing
    /// by what it holds, whatever it says of itself.
    /// </summary>
    public string Outcome { get; init; } = Outcome != BehaviourOutcome.Passed || Report is { Whole: true } ? Outcome : Report == null ? BehaviourOutcome.EndedWell : BehaviourOutcome.Insufficient;
}

/// <summary>
/// What a go at the examples came to, counted: the one place that says how many were reported, how many held, how
/// many failed and which are missing, in numbers and in words. The window, the lead's tools and both forms of the
/// record take it from here (<see cref="Of"/>).
/// </summary>
/// <param name="State">The go's <see cref="BehaviourOutcome"/>.</param>
/// <param name="Examples">How many examples the set has, where the go knows; null for a go kept without that.</param>
/// <param name="Reported">How many of them the evaluator reported, each once and by a kept name. 0 when it reported none, or its report isn't counted.</param>
/// <param name="Text">All of it as a sentence or two for a person.</param>
internal sealed record ExampleTally(string State, int? Examples, int Reported, IReadOnlyList<string> Held, IReadOnlyList<string> Failed, IReadOnlyList<string> Missing, string? Problem, string Text)
{
    /// <summary>What an evaluator that ended with 0 and reported nothing is said to have done, wherever it is said.</summary>
    public const string Unreported = "The evaluator ended well. It did not report each example.";

    public static ExampleTally Of(BehaviourEvidence e)
    {
        static string Names(IReadOnlyList<string> names) => string.Join(", ", names.Select(n => $"\"{n}\""));
        var r = e.Report;
        var said = e.Message is { Length: > 0 } m ? $" ({m.TrimEnd('.')})" : "";
        string text;
        if (r is { Problem: { } problem }) text = $"The evaluator's report of the examples isn't counted: {problem.TrimEnd('.')}.";
        else if (r != null)
        {
            text = $"{r.Reported} of {r.Of} reported: {r.Held.Count} held, {r.Failed.Count} failed{(r.Failed.Count > 0 ? $" ({Names(r.Failed)})" : "")}."
                + (r.Missing.Count > 0 ? $" Not reported: {Names(r.Missing)}." : "")
                + (e.Outcome == BehaviourOutcome.Insufficient && e.ExitCode is { } code and not 0 ? $" The evaluator ended badly (exit code {code}){said}, which isn't the examples holding." : "");
        }
        else text = e.Outcome switch
        {
            BehaviourOutcome.EndedWell => Unreported,
            BehaviourOutcome.FailedExpectation => $"The example \"{e.Example}\" didn't hold, by what the evaluator printed. It did not report each example.",
            // A go that never got to the commit's files ran no evaluator: said as that.
            _ => (EngineeringBehaviour.Unread(e) ? "The examples couldn't be applied" : "The evaluator didn't get as far as an example") + said + ".",
        };
        // A go that didn't get as far as an example says that, whatever it had begun of a report.
        if (r != null && e.Outcome == BehaviourOutcome.Broken) text = (EngineeringBehaviour.Unread(e) ? "The examples couldn't be applied" : "The evaluator didn't get as far as an example") + said + ".";
        return new ExampleTally(e.Outcome, r?.Of, r?.Reported ?? 0, r?.Held ?? [], r?.Failed ?? [], r?.Missing ?? [], r?.Problem, text);
    }

    /// <summary>As the window, the lead's tools and the record carry it.</summary>
    public System.Text.Json.Nodes.JsonObject ToJson() => new()
    {
        ["state"] = State, ["examples"] = Examples, ["reported"] = Reported,
        ["held"] = new System.Text.Json.Nodes.JsonArray([.. Held.Select(n => (System.Text.Json.Nodes.JsonNode)n)]), ["failed"] = new System.Text.Json.Nodes.JsonArray([.. Failed.Select(n => (System.Text.Json.Nodes.JsonNode)n)]),
        ["missing"] = new System.Text.Json.Nodes.JsonArray([.. Missing.Select(n => (System.Text.Json.Nodes.JsonNode)n)]), ["problem"] = Problem, ["text"] = Text,
    };
}

/// <summary>What the kept examples show about one tree (<see cref="AcceptanceRules.Judge"/>).</summary>
/// <param name="State">An <see cref="OriginState"/>: shown, not shown (something is still to be run, or what ran shows nothing), or contradicted (an example doesn't hold).</param>
/// <param name="Needed">What must still be applied, by role ("base", or the role of the tree asked about), under the current set.</param>
/// <param name="Invalidated">Evidence that no longer counts, because the evaluator or the examples changed after it was made. It is kept, and not used.</param>
/// <param name="Tally">What the go this rests on for the tree asked about came to, counted (<see cref="ExampleTally"/>); null while the examples as they are haven't been applied to it.</param>
/// <param name="Failing">For <see cref="OriginState.Contradicted"/>: every example the tree is held to account for, by name, in ordinal order. Empty otherwise.</param>
internal sealed record BehaviourVerdict(string State, string Why, IReadOnlyList<string> Needed, IReadOnlyList<BehaviourEvidence> Invalidated, ExampleTally? Tally = null, IReadOnlyList<string>? Failing = null)
{
    public IReadOnlyList<string> Failing { get; init; } = Failing ?? [];

    /// <summary>The verdict as the fourth fact of a step's origin.</summary>
    public OriginFact Fact => new(State, Why);
}

/// <summary>
/// Keeps the person's acceptance examples for a run, with their evaluator, in the run's own folder in LlamaTree's
/// data folder: not in the repository, not in any writer's worktree and not in the candidate, so that the work being
/// judged can't be the thing that says what is expected of it. Each change is a new version in a folder of its own;
/// earlier versions are never written over.
/// </summary>
/// <remarks>
/// <para>What is enforced. The files are outside every checkout a writer is given (<see cref="Keep"/> refuses a place
/// inside the repository or a worktree). Their contents are hashed when kept, and hashed again before each use
/// (<see cref="Changed"/>): an evaluator or an example that differs from what was recorded isn't run, and evidence
/// made under another identity isn't counted (<see cref="AcceptanceRules"/>). The evaluator is given the folder to
/// judge as an argument and runs in its own folder, without the variables agents sign in with. What a candidate
/// changes of its own tests, filters, snapshots and runner settings is flagged (<see cref="PatchFlags"/>).</para>
/// <para>What is not. Every session and every check runs as the same account on the same machine. A process that
/// means to can read and write these files, as it can any of the account's: worktrees under one account do not
/// isolate a hostile process, and neither does this folder. The hashes show a change made between keeping and use,
/// to anyone who compares them with the run's record; they don't prevent one, and a process that can rewrite the run's
/// record can rewrite the hashes too. This is protection against work that weakens its own tests or mistakes what was
/// asked, not against an attacker on the account.</para>
/// </remarks>
internal sealed class AcceptanceStore(EngineeringStore store, TimeProvider? time = null)
{
    public const string FolderName = "acceptance", SetFile = "set.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly TimeProvider time = time ?? TimeProvider.System;

    /// <summary>The folder a run's sets are kept in: beside its run.json.</summary>
    public string FolderOf(string runId) => Path.Combine(Path.GetDirectoryName(store.PathOf(runId))!, FolderName);

    /// <summary>The folder of one version: its files, and set.json.</summary>
    public string FolderOf(string runId, int version) => Path.Combine(FolderOf(runId), "v" + version);

    /// <summary>
    /// Why <paramref name="folder"/> is no place to keep a set, given the folders writers work in (the repository and
    /// each worktree): null when it is outside all of them and none of them is inside it.
    /// </summary>
    public static string? Misplaced(string folder, IEnumerable<string> checkouts, bool? windows = null)
    {
        // Each folder as it really is, where it is this machine's (a test's made-up paths of another system are held as given): one reached through a link, or named with a device prefix, is the folder it leads to.
        string Really(string path) => windows == null ? OriginPaths.Real(path) : path;
        var kept = Really(folder);
        foreach (var c in checkouts.Where(c => !string.IsNullOrWhiteSpace(c)))
        {
            if (OriginPaths.Inside(kept, Really(c), windows)) return $"The examples would be kept in {folder}, which is inside {c}, a folder the work is done in: they must be where the work can't change them as part of itself.";
            if (OriginPaths.Inside(Really(c), kept, windows)) return $"{c}, a folder the work is done in, is inside {folder}, where the examples would be kept.";
        }
        return null;
    }

    private static string Hash(IEnumerable<string> parts) => OriginPaths.HashOf(Encoding.UTF8.GetBytes(string.Join("\n", parts.Select(p => p.Length + ":" + p))));

    /// <summary>The two hashes a set is known by, from what it holds.</summary>
    internal static (string Evaluator, string Examples) Hashes(string kind, EvaluatorCommand command, IReadOnlyList<AcceptanceExample> examples, IReadOnlyList<KeptFile> files) =>
        (Hash(["evaluator", command.Executable, .. command.Arguments, command.TimeoutSeconds.ToString(), .. files.Where(f => f.Evaluator).OrderBy(f => f.Name, StringComparer.Ordinal).SelectMany(f => new[] { f.Name, f.Hash })]),
         Hash(["examples", kind, .. examples.SelectMany(e => new[] { e.Name, e.Expected }), .. files.Where(f => !f.Evaluator).OrderBy(f => f.Name, StringComparer.Ordinal).SelectMany(f => new[] { f.Name, f.Hash })]));

    /// <summary>
    /// Keeps a set as the run's next version and gives it. Throws <see cref="InvalidOperationException"/> when the
    /// place isn't outside every folder in <paramref name="checkouts"/>, and <see cref="ArgumentException"/> for a
    /// file name that leads anywhere but into the version's own folder.
    /// </summary>
    /// <param name="evaluator">The evaluator's files, by name and contents.</param>
    /// <param name="exampleFiles">Files that hold what is expected (inputs, expected outputs), where the examples aren't all in the evaluator.</param>
    /// <param name="checkouts">The repository and every worktree of the run.</param>
    public AcceptanceSet Keep(string runId, string kind, string baseCommit, EvaluatorCommand command, IReadOnlyList<AcceptanceExample> examples,
        IReadOnlyList<(string Name, string Text)> evaluator, IReadOnlyList<(string Name, string Text)> exampleFiles, IEnumerable<string> checkouts, string? why = null)
    {
        if (kind is not (AcceptanceKind.BugFix or AcceptanceKind.Refactor or AcceptanceKind.Feature)) throw new ArgumentException($"\"{kind}\" isn't a kind of work.", nameof(kind));
        if (examples.Count == 0) throw new ArgumentException("A set needs at least one example.", nameof(examples));
        if (Misplaced(FolderOf(runId), checkouts) is { } problem) throw new InvalidOperationException(problem);
        var all = evaluator.Select(f => (f.Name, f.Text, Evaluator: true)).Concat(exampleFiles.Select(f => (f.Name, f.Text, Evaluator: false))).ToList();
        foreach (var f in all)
            if (f.Name.Length == 0 || f.Name != Path.GetFileName(f.Name) || f.Name is "." or ".." || f.Name.Equals(SetFile, StringComparison.OrdinalIgnoreCase) || f.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException($"\"{f.Name}\" isn't a file name a set can keep.", nameof(evaluator));
        if (all.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != all.Count) throw new ArgumentException("Two of the files have the same name.", nameof(evaluator));

        var version = (Latest(runId)?.Version ?? 0) + 1;
        var folder = FolderOf(runId, version);
        if (Directory.Exists(folder)) throw new InvalidOperationException($"Version {version} of this run's examples is already there, and isn't written over.");
        // Written whole under another name first: a version is either all there or not there.
        var temp = folder + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        Directory.CreateDirectory(temp);
        var files = new List<KeptFile>();
        foreach (var f in all)
        {
            var bytes = new UTF8Encoding(false).GetBytes(f.Text);
            File.WriteAllBytes(Path.Combine(temp, f.Name), bytes);
            files.Add(new KeptFile(f.Name, OriginPaths.HashOf(bytes), f.Evaluator));
        }
        var (evaluatorHash, examplesHash) = Hashes(kind, command, examples, files);
        var set = new AcceptanceSet(version, kind, baseCommit, command, examples, files, evaluatorHash, examplesHash, time.GetUtcNow().UtcDateTime, why);
        File.WriteAllText(Path.Combine(temp, SetFile), JsonSerializer.Serialize(set, Json), new UTF8Encoding(false));
        Directory.Move(temp, folder);
        return set;
    }

    /// <summary>The set kept as <paramref name="version"/>, or null.</summary>
    public AcceptanceSet? Read(string runId, int version)
    {
        var path = Path.Combine(FolderOf(runId, version), SetFile);
        try { return File.Exists(path) ? JsonSerializer.Deserialize<AcceptanceSet>(File.ReadAllText(path), Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Every version kept for the run, the first first.</summary>
    public IReadOnlyList<AcceptanceSet> Versions(string runId)
    {
        var folder = FolderOf(runId);
        if (!Directory.Exists(folder)) return [];
        return [.. Directory.GetDirectories(folder, "v*").Select(d => int.TryParse(Path.GetFileName(d)[1..], out var n) ? Read(runId, n) : null).Where(s => s != null).Select(s => s!).OrderBy(s => s.Version)];
    }

    /// <summary>The newest version kept, or null when none is.</summary>
    public AcceptanceSet? Latest(string runId) => Versions(runId).LastOrDefault();

    /// <summary>
    /// Why the files of <paramref name="set"/> on disk are no longer the set that was kept: a file gone, one whose
    /// contents changed, one added, or hashes that aren't those of what the set says it holds. Null when all is as it
    /// was recorded.
    /// </summary>
    public string? Changed(string runId, AcceptanceSet set)
    {
        var folder = FolderOf(runId, set.Version);
        foreach (var f in set.Files)
        {
            if (OriginPaths.HashOf(Path.Combine(folder, f.Name)) is not { } now) return $"{f.Name}, kept with version {set.Version} of the examples, is no longer there or can't be read.";
            if (now != f.Hash) return $"{f.Name}, kept with version {set.Version} of the examples, has been changed since it was kept.";
        }
        try
        {
            if (Directory.GetFiles(folder).Select(Path.GetFileName).FirstOrDefault(n => n != SetFile && set.Files.All(f => f.Name != n)) is { } extra)
                return $"{extra} was added beside version {set.Version} of the examples after it was kept.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $"Version {set.Version} of the examples can't be read: {ex.Message}"; }
        var (evaluator, examples) = Hashes(set.Kind, set.Command, set.Examples, set.Files);
        return evaluator != set.EvaluatorHash || examples != set.ExamplesHash ? $"Version {set.Version} of the examples doesn't hash to what was recorded for it." : null;
    }
}

/// <summary>
/// The file an evaluator reports each example in, and how it is read. LlamaTree makes a folder for one go, new and
/// empty, in its temporary folder: outside the copy being judged, outside the repository and outside the kept files.
/// The evaluator is told the file's path where its command says "{report}", and nowhere else (not in a variable of
/// its environment, which every program it starts would be given). It is read once, when the evaluator has ended,
/// into the result of that go, and the folder is removed: a report is never looked for anywhere else, so one left by
/// another go, version, evaluator, commit or tree is never this go's.
/// </summary>
/// <remarks>
/// The format, version 1: text, UTF-8 (UTF-16 with its mark is read too), lines ending in LF or CRLF. The first line
/// is "llamatree-examples 1". Each line after it is "held NAME" or "failed NAME", NAME being a kept example's name
/// exactly; empty lines are passed over. Up to <see cref="MaxBytes"/> bytes. Anything else (another first line,
/// another word, a name that isn't kept, a name twice, a file that is too large, isn't a plain file or can't be read)
/// leaves the whole report uncounted: that is never a pass. An empty file is no report.
/// </remarks>
internal static class ExampleReports
{
    public const int Format = 1, MaxBytes = 64 * 1024, ReadSeconds = 10;
    public const string Header = "llamatree-examples", Placeholder = "{report}", FileName = "examples.report", Held = "held", Failed = "failed";

    /// <summary>A new, empty folder for one go's report, and the file's path in it. Throws what making a folder throws.</summary>
    public static (string Folder, string File) Fresh(string? temp)
    {
        var folder = Path.Combine(temp ?? Path.GetTempPath(), "llamatree-reported-" + Guid.NewGuid().ToString("N"));
        // New by its name; and were there one of that name all the same, it isn't used.
        if (Directory.Exists(folder) || File.Exists(folder)) throw new IOException("The folder for the evaluator's report was there already.");
        Directory.CreateDirectory(folder);
        return (folder, Path.Combine(folder, FileName));
    }

    /// <summary>
    /// What the evaluator left at <paramref name="file"/>, held against <paramref name="set"/>'s names: null when it
    /// left nothing (no file, or an empty one), else the report, with why where it can't be gone by.
    /// </summary>
    /// <param name="contents">For a test: gives the file's bytes, up to one more than <see cref="MaxBytes"/>, in place of opening it.</param>
    /// <param name="limit">For a test: how long the contents are waited for; <see cref="ReadSeconds"/> seconds when null.</param>
    /// <param name="beforeWait">For a test: rendezvous with the reader before measuring a blocked read.</param>
    public static ExampleReport? Read(AcceptanceSet set, string file, Func<string, byte[]>? contents = null, TimeSpan? limit = null, Action<Task>? beforeWait = null)
    {
        var wait = limit ?? TimeSpan.FromSeconds(ReadSeconds);
        var names = set.Examples.Select(e => e.Name).ToList();
        ExampleReport Not(string problem) => new([], [], names, problem);
        byte[] bytes;
        try
        {
            var folder = new DirectoryInfo(Path.GetDirectoryName(file)!);
            if (!folder.Exists) return Not("the folder LlamaTree made for it was gone when the evaluator ended");
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || folder.LinkTarget != null) return Not("the folder LlamaTree made for it had been replaced by a link");
            var info = new FileInfo(file);
            if (!info.Exists) return Directory.Exists(file) ? Not("there is a folder where the report file was to be") : null;
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget != null) return Not("the report file is a link to something else, not a file");
            if (info.Length == 0) return null;
            if (info.Length > MaxBytes) return Not($"it is larger than {MaxBytes / 1024} KiB");
            // Read apart, with a limit: what stands there may be something that never gives its contents (a pipe
            // nobody writes to), and applying the examples must not wait on it for ever.
            var reading = Task.Run(() =>
            {
                if (contents != null) return contents(file);
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var read = new byte[MaxBytes + 1];
                return read[..stream.ReadAtLeast(read, read.Length, throwOnEndOfStream: false)];
            });
            beforeWait?.Invoke(reading);
            if (!reading.Wait(wait)) return Not($"it couldn't be read in {wait.TotalSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} seconds: what is there isn't a file with its contents in it");
            bytes = reading.Result;
            if (bytes.Length > MaxBytes) return Not($"it is larger than {MaxBytes / 1024} KiB");
        }
        catch (AggregateException ex) when (ex.InnerException is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException) { return Not("it couldn't be read: " + ex.InnerException!.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException) { return Not("it couldn't be read: " + ex.Message); }
        return Parse(names, bytes);
    }

    /// <summary>The report in <paramref name="bytes"/>, held against the kept <paramref name="names"/>.</summary>
    internal static ExampleReport Parse(IReadOnlyList<string> names, byte[] bytes)
    {
        ExampleReport Not(string problem) => new([], [], names, problem);
        string text;
        using (var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true))
        {
            try { text = reader.ReadToEnd(); }
            catch (DecoderFallbackException) { return Not("it isn't text in UTF-8"); }
        }
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r').Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return Not("it holds no line");
        if (lines[0] != $"{Header} {Format}")
            return Not(lines[0].StartsWith(Header + " ", StringComparison.Ordinal) ? $"it is in a format this LlamaTree doesn't read (\"{Clip(lines[0])}\"; this one reads \"{Header} {Format}\")" : $"its first line isn't \"{Header} {Format}\"");
        var said = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines.Skip(1))
        {
            var at = line.IndexOfAny([' ', '\t']);
            var (word, name) = at < 0 ? (line, "") : (line[..at], line[(at + 1)..].Trim());
            if (word is not (Held or Failed) || name.Length == 0) return Not($"the line \"{Clip(line)}\" isn't \"{Held} NAME\" or \"{Failed} NAME\"");
            if (!names.Contains(name, StringComparer.Ordinal)) return Not($"\"{Clip(name)}\" isn't the name of a kept example");
            if (!said.TryAdd(name, word)) return Not($"\"{Clip(name)}\" is in it twice");
        }
        return new ExampleReport([.. names.Where(n => said.GetValueOrDefault(n) == Held)], [.. names.Where(n => said.GetValueOrDefault(n) == Failed)], [.. names.Where(n => !said.ContainsKey(n))]);
    }

    private static string Clip(string s) => s.Length > 80 ? s[..79] + "…" : s;

    /// <summary>Removes a go's report folder with what is in it. Never throws: a folder left behind is never read again.</summary>
    public static void Remove(string folder)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            if (!info.Exists) return;
            // A link put where the folder was is taken away as a link: what it points at is nobody's to delete here.
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) info.Delete();
            else info.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Runs a kept evaluator against one checkout. The evaluator lives outside the checkout and is given its folder; it
/// runs as a check does (<see cref="KeptProcess"/>): credentials withheld, a time limit, everything printed kept. Its
/// It says what each example came to in the file it is given for that (<see cref="ExampleReports"/>): ending with 0
/// alone says that it ended well, and of the examples nothing.
/// </summary>
/// <param name="temp">Where each go's report folder is made; the machine's temporary folder when null.</param>
internal sealed partial class EvaluatorRunner(EngineeringStore store, AcceptanceStore sets, TimeProvider? time = null, string? temp = null)
{
    private readonly TimeProvider time = time ?? TimeProvider.System;

    /// <summary>For a test: how a go's report is read, where it isn't <see cref="ExampleReports.Read"/> as it is (one whose contents never come, without a pipe to stand there).</summary>
    internal Func<AcceptanceSet, string, ExampleReport?>? Reading { get; set; }

    // What a failing example looks like in what an evaluator prints: Python's assert, MSBuild's and compilers' "error ACCEPT…: name", or a line of its own.
    [GeneratedRegex(@"(?:\bAssertionError|\berror ACCEPT\w*\s*|\bACCEPTANCE FAILED)\s*:\s*(.+?)(?:\s+\[[^\]]*\])?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Assertion();

    /// <summary>The message of the last assertion <paramref name="output"/> reports, or null when it reports none.</summary>
    internal static string? AssertionOf(string output) =>
        output.Split('\n').Select(l => Assertion().Match(l.TrimEnd('\r'))).LastOrDefault(m => m.Success)?.Groups[1].Value.Trim();

    /// <summary>
    /// What a go at the evaluator came to, from how it ended and what it reported (<paramref name="report"/>; null
    /// when it reported nothing). The first of these that applies:
    /// <list type="number">
    /// <item>Not installed, or stopped at its time limit: <see cref="BehaviourOutcome.Broken"/>. What a stopped evaluator had written of a report is not read as one.</item>
    /// <item>A report that can't be gone by (a name twice, a name that isn't kept, unreadable, too large, another format): <see cref="BehaviourOutcome.Insufficient"/>, however it ended and whatever it printed.</item>
    /// <item>A report that says a kept example failed: <see cref="BehaviourOutcome.FailedExpectation"/>, also when the evaluator ended with 0, and also when it left others out.</item>
    /// <item>Ended badly, and what it printed names a kept example as the assertion that failed, one its report doesn't
    /// say held: <see cref="BehaviourOutcome.FailedExpectation"/>, by that name.</item>
    /// <item>Ended badly otherwise, having reported some example as holding (all of them, even):
    /// <see cref="BehaviourOutcome.Insufficient"/>. It didn't end well, so nothing holds by it; and no example is
    /// named as the one that failed, so it isn't a failure seen either.</item>
    /// <item>Ended badly otherwise (a build error, a module that isn't there, a crash before any example):
    /// <see cref="BehaviourOutcome.Broken"/>, which shows nothing of the behaviour.</item>
    /// <item>Ended with 0, every kept example reported as holding: <see cref="BehaviourOutcome.Passed"/>. Some left out, or none reported in a report that was begun: <see cref="BehaviourOutcome.Insufficient"/>.</item>
    /// <item>Ended with 0 with no report: <see cref="BehaviourOutcome.EndedWell"/>, which is not a pass.</item>
    /// </list>
    /// </summary>
    internal static (string Outcome, string? Example, string? Message) Classify(AcceptanceSet set, ProcessRan ran, ExampleReport? report = null)
    {
        if (ran.Missing) return (BehaviourOutcome.Broken, null, $"\"{set.Command.Executable}\" isn't installed here, or isn't on the path.");
        if (ran.TimedOut) return (BehaviourOutcome.Broken, null, $"The evaluator was stopped after {set.Command.TimeoutSeconds} s without finishing.");
        if (report is { Problem: not null }) return (BehaviourOutcome.Insufficient, null, null);
        var said = AssertionOf(ran.Output);
        if (report is { Failed.Count: > 0 }) return (BehaviourOutcome.FailedExpectation, report.Failed[0], said != null && report.Failed.Contains(said) ? said : report.Failed[0]);
        if (ran.ExitCode != 0)
        {
            if (said != null && set.Examples.FirstOrDefault(e => e.Name == said) is { } example && report?.Held.Contains(example.Name) != true) return (BehaviourOutcome.FailedExpectation, example.Name, said);
            var last = said ?? ran.Output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? $"It ended with exit code {ran.ExitCode} and printed nothing.";
            return (report is { Reported: > 0 } ? BehaviourOutcome.Insufficient : BehaviourOutcome.Broken, null, last);
        }
        return (report == null ? BehaviourOutcome.EndedWell : report.Whole ? BehaviourOutcome.Passed : BehaviourOutcome.Insufficient, null, null);
    }

    /// <summary>
    /// Applies <paramref name="set"/> to the files in <paramref name="checkout"/> (those of <paramref name="commit"/>,
    /// whose tree is <paramref name="tree"/>) and gives the evidence, its output kept. A set whose files are no longer
    /// what was recorded isn't run: that is <see cref="BehaviourOutcome.Broken"/>, with why.
    /// </summary>
    public async Task<BehaviourEvidence> RunAsync(string runId, AcceptanceSet set, string checkout, string commit, string tree, string role, CancellationToken ct = default)
    {
        BehaviourEvidence Evidence(string outcome, int? exit, string? example, string? message, string? log, ExampleReport? report = null) =>
            new(set.Version, set.Identity, commit, tree, role, outcome, exit, example, message, log, time.GetUtcNow().UtcDateTime, report);
        if (sets.Changed(runId, set) is { } changed) return Evidence(BehaviourOutcome.Broken, null, null, changed + " It wasn't run.", null);
        var home = sets.FolderOf(runId, set.Version);
        var full = Path.GetFullPath(checkout);
        // Where this go's report is to be written: a folder made now, for this go alone, and read once it has ended.
        string reports, reportFile;
        try { (reports, reportFile) = ExampleReports.Fresh(temp); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Evidence(BehaviourOutcome.Broken, null, null, "No folder could be made for the evaluator's report, so it wasn't started: " + ex.Message, null); }
        // Never in what is judged, nor beside what judges: were the temporary folder itself inside one of them, the work or the kept files would hold the report.
        // Each of the three as it really is: a copy, a temporary folder or a kept-files folder reached through a link the person made, or named with a device prefix, still contains what it contains.
        var really = OriginPaths.Real(reports);
        if (OriginPaths.Inside(really, OriginPaths.Real(full)) || OriginPaths.Inside(really, OriginPaths.Real(home)))
        {
            ExampleReports.Remove(reports);
            return Evidence(BehaviourOutcome.Broken, null, null, "The folder for the evaluator's report would lie inside the files being judged or the kept files, so the evaluator wasn't started.", null);
        }
        ProcessRan ran;
        ExampleReport? report;
        var arguments = set.Command.Arguments.Select(a => a.Replace("{checkout}", full).Replace("{evaluator}", home).Replace(ExampleReports.Placeholder, reportFile)).ToList();
        try
        {
            ran = await KeptProcess.RunAsync(set.Command.Executable, arguments, home, null, set.Command.TimeoutSeconds, ct);
            // Read once, now. An evaluator that was stopped, or was never started, reported nothing that is read.
            report = ran.Missing || ran.TimedOut ? null : (Reading ?? ((s, f) => ExampleReports.Read(s, f)))(set, reportFile);
        }
        finally { ExampleReports.Remove(reports); }
        var (outcome, example, message) = Classify(set, ran, report);
        string? log = null;
        try { log = store.WriteArtifact(runId, $"Examples version {set.Version} ({set.Identity}) on {commit}\n$ {set.Command.Executable} {string.Join(' ', arguments)}\n{ran.Output}\n[exit code {ran.ExitCode}]\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A result nobody can look into isn't one to rely on.
            return Evidence(BehaviourOutcome.Broken, ran.ExitCode, null, "The evaluator's output couldn't be kept: " + ex.Message, null);
        }
        return Evidence(outcome, ran.Missing || ran.TimedOut ? null : ran.ExitCode, example, message, log, report);
    }
}

/// <summary>
/// What the kept examples show about a tree, from the evidence there is. Nothing here runs anything: it says what
/// counts, what doesn't any more, and what is still to be run.
/// </summary>
internal static class AcceptanceRules
{
    /// <summary>
    /// Judges <paramref name="tree"/> (a candidate, a repaired result, or what would land: <paramref name="role"/>)
    /// under <paramref name="current"/>, the newest set. Only evidence made under this very set counts: this version of
    /// it, with the same evaluator and the same examples, by their hashes. A new version is applied anew before
    /// anything is said under it, also when its contents are those of an earlier one: the person gave it as a change
    /// of what is asked, and the comparison is repeated. Evidence under another version, another evaluator or other examples is given back as invalidated, and
    /// both the starting commit and the tree are to be tried again, so that the two sides are compared by the same
    /// measure.
    /// </summary>
    /// <summary>Whether <paramref name="e"/> was made under <paramref name="set"/> itself: its version, and its evaluator and examples by their hashes. The one place that says so.</summary>
    public static bool Counts(AcceptanceSet set, BehaviourEvidence e) => e.Version == set.Version && e.Identity == set.Identity;

    /// <summary>
    /// Whether <paramref name="e"/> shows every example of <paramref name="set"/> to hold: a pass
    /// (<see cref="BehaviourOutcome.Passed"/>, which no result has without a whole report) whose report names this
    /// set's examples, each of them and no other. The one thing "shown" can rest on (<see cref="Judge"/>): an
    /// evaluator that only ended well, or reported some of them, never is.
    /// </summary>
    public static bool Holds(AcceptanceSet set, BehaviourEvidence e) =>
        e is { Outcome: BehaviourOutcome.Passed, Report: { Whole: true } report } && report.Held.Count == set.Examples.Count && set.Examples.All(x => report.Held.Contains(x.Name, StringComparer.Ordinal));

    /// <summary>
    /// What a go knows of the examples one by one, by name: which it found failing and which holding. Of every other
    /// example it knows nothing. A go whose evaluator reported has what the report says (and, where it ended badly
    /// printing an assertion that names one more, that one as failing too); a go that only printed the name of one
    /// example as it ended badly knows that one failed and nothing of the rest; any other go knows nothing by name.
    /// Compared as sets of names, never by the place a name has in a report or among the declared examples.
    /// </summary>
    public static (IReadOnlyList<string> Failed, IReadOnlyList<string> Held) Known(BehaviourEvidence e)
    {
        var (failed, held) = e.Report is { Problem: null } r ? (r.Failed.ToList(), r.Held) : ([], []);
        if (e is { Outcome: BehaviourOutcome.FailedExpectation, Example: { Length: > 0 } named } && !failed.Contains(named, StringComparer.Ordinal) && !held.Contains(named, StringComparer.Ordinal)) failed.Add(named);
        return (failed, held);
    }

    /// <summary>Names as they are said in a sentence: each in quotes, in ordinal order, so that the words are the same whichever was reported or declared first.</summary>
    private static string Names(IEnumerable<string> names) => string.Join(", ", names.Order(StringComparer.Ordinal).Select(n => $"\"{n}\""));

    /// <summary>What the examples are shown as: whether <paramref name="state"/> (an <see cref="OriginState"/>) is the examples shown to hold. Asked wherever something is called by it.</summary>
    public static bool Shown(string? state) => state == OriginState.Shown;

    /// <summary>
    /// Whether what the examples show (<paramref name="state"/>) leaves a result free to be called verified: they are
    /// shown to hold, or the run keeps none. The one place that says so, for the run's result and for what would land.
    /// </summary>
    public static bool AllowsVerified(string? state) => Shown(state) || state == OriginState.NotApplicable;

    public static BehaviourVerdict Judge(AcceptanceSet current, IReadOnlyList<BehaviourEvidence> evidence, string tree, string role = BehaviourRole.Candidate)
    {
        bool Counts(BehaviourEvidence e) => AcceptanceRules.Counts(current, e);
        var invalid = evidence.Where(e => !Counts(e)).ToList();
        // Why they don't count, as it is: other contents, or the same contents under a version that isn't this one.
        var made = invalid.All(e => e.Identity == current.Identity) ? "made under another version of the examples" : "made with other examples or another evaluator";
        var stale = invalid.Count > 0 ? $" {(invalid.Count == 1 ? "An earlier result was" : $"{invalid.Count} earlier results were")} {made} and {(invalid.Count == 1 ? "isn't" : "aren't")} counted." : "";
        var onBase = evidence.LastOrDefault(e => Counts(e) && e.Commit == current.BaseCommit);
        // A go that never got to the starting commit's files isn't the evaluator getting nowhere there: nothing was applied, and it is still to be.
        if (onBase != null && EngineeringBehaviour.Unread(onBase)) onBase = null;
        var onTree = evidence.LastOrDefault(e => Counts(e) && e.Tree == tree && e.Commit != current.BaseCommit) ?? evidence.LastOrDefault(e => Counts(e) && e.Tree == tree);
        var tally = onTree == null ? null : ExampleTally.Of(onTree);
        BehaviourVerdict Not(string state, string why, params string[] needed) => new(state, why + stale, needed, invalid, tally);
        // Each side's failures by name, all of them: what is compared, and what is named.
        var treeFailed = onTree?.Outcome == BehaviourOutcome.FailedExpectation ? Known(onTree).Failed : [];
        var (baseFailed, baseHeld) = onBase is { Outcome: BehaviourOutcome.FailedExpectation } || (onBase != null && Holds(current, onBase)) ? Known(onBase) : ([], []);
        static string One(IReadOnlyCollection<string> names, string one, string many) => names.Count == 1 ? one : many;
        string Said(BehaviourEvidence e) => e.Message is { Length: > 0 } m ? $" (\"{m}\")" : "";

        // A known failure first, whatever the starting commit shows: an example that doesn't hold on this tree is
        // contradicted behaviour, with the reason, also where the examples held on the starting commit (so that they
        // show no bug there), where the evaluator got nowhere there, or where they weren't applied there at all.
        // What the starting commit shows decides only whether a pass here shows anything.
        // One kind of failure isn't this tree's: a refactor's example that is known to fail on the starting commit
        // too describes no behaviour to keep, and is said as that below. Known, by its name among that go's
        // failures: the whole of each side is compared, so which failure a report or the set has first changes
        // nothing. A failure here that the starting commit's go says nothing of (it printed one name and stopped, or
        // left the example out of its report) is not known to have failed there, and is this tree's.
        var excused = current.Kind == AcceptanceKind.Refactor ? treeFailed.Where(n => baseFailed.Contains(n, StringComparer.Ordinal)).ToList() : [];
        var owed = treeFailed.Where(n => !excused.Contains(n, StringComparer.Ordinal)).Order(StringComparer.Ordinal).ToList();
        if (owed.Count > 0)
        {
            var (heldThere, unknownThere) = (owed.Where(n => baseHeld.Contains(n, StringComparer.Ordinal)).ToList(), owed.Where(n => !baseHeld.Contains(n, StringComparer.Ordinal)).ToList());
            var there = current.Kind == AcceptanceKind.Feature || onBase == null ? ""
                : Holds(current, onBase) ? $" {One(owed, "It", "They")} held on the commit the run started from."
                : onBase.Outcome == BehaviourOutcome.Broken ? " On the commit the run started from the evaluator didn't get as far as an example."
                : current.Kind != AcceptanceKind.Refactor || onBase.Outcome != BehaviourOutcome.FailedExpectation ? ""
                : unknownThere.Count == 0 ? $" {One(owed, "It", "They")} held on the commit the run started from."
                : heldThere.Count == 0 ? $" Nothing says whether {One(owed, "it", "they")} held on the commit the run started from: the evaluator there said nothing of {One(owed, "it", "them")}."
                : $" {Names(heldThere)} held on the commit the run started from; nothing says whether {Names(unknownThere)} did: the evaluator there said nothing of {One(unknownThere, "it", "them")}.";
            return Not(OriginState.Contradicted, $"{One(owed, "The example", "The examples")} {Names(owed)} {One(owed, "doesn't", "don't")} hold on this tree.{there}",
                current.Kind != AcceptanceKind.Feature && onBase == null ? [BehaviourRole.Base] : []) with { Failing = owed };
        }
        // Then the starting commit: what the examples are worth is decided there.
        if (current.Kind != AcceptanceKind.Feature)
        {
            if (onBase == null)
                return Not(OriginState.NotShown, $"Version {current.Version} of the examples hasn't been applied to the commit the run started from.", onTree == null ? [BehaviourRole.Base, role] : [BehaviourRole.Base]);
            if (current.Kind == AcceptanceKind.BugFix && Holds(current, onBase))
                return Not(OriginState.NotShown, "The examples already hold on the commit the run started from, so they don't show the bug: their holding on the result shows no fix.");
            if (onBase.Outcome == BehaviourOutcome.Broken)
                return Not(OriginState.NotShown, current.Kind == AcceptanceKind.BugFix
                    ? $"On the commit the run started from the evaluator didn't get as far as an example{Said(onBase)}. A build error or something missing isn't the bug: the expected behaviour has to be seen to fail there."
                    : $"On the commit the run started from the evaluator didn't get as far as an example{Said(onBase)}, so nothing shows the behaviour that is to be kept.");
            if (current.Kind == AcceptanceKind.Refactor && onBase.Outcome == BehaviourOutcome.FailedExpectation)
                return Not(OriginState.NotShown, $"{One(baseFailed, "The example", "The examples")} {Names(baseFailed)} {One(baseFailed, "doesn't", "don't")} hold on the commit the run started from, so {One(baseFailed, "it doesn't", "they don't")} describe behaviour to keep. Change the examples (a new version), or call the work a bug fix.");
            // Whatever else it came to there shows nothing of the starting commit: a bug fix rests on an example seen to
            // fail there, by its name, and a refactor on every example reported as holding there. An evaluator that
            // only ended well, or whose report isn't enough to go by, is neither.
            if (current.Kind == AcceptanceKind.BugFix ? onBase is not { Outcome: BehaviourOutcome.FailedExpectation, Example.Length: > 0 } : !Holds(current, onBase))
                return Not(OriginState.NotShown, $"On the commit the run started from: {ExampleTally.Of(onBase).Text} " + (current.Kind == AcceptanceKind.BugFix
                    ? "No example was seen to fail there by its name, so nothing shows the bug: the expected behaviour has to be seen to fail there."
                    : "So nothing shows the behaviour that is to be kept."));
        }
        if (onTree == null) return Not(OriginState.NotShown, $"Version {current.Version} of the examples hasn't been applied to this tree.", role);
        if (onTree.Outcome == BehaviourOutcome.Broken)
            return Not(OriginState.NotShown, $"On this tree the evaluator didn't get as far as an example{Said(onTree)}.");

        if (onTree.Outcome == BehaviourOutcome.EndedWell)
            return Not(OriginState.NotShown, $"{tally!.Text} So nothing says which of the {current.Examples.Count} kept example{(current.Examples.Count == 1 ? "" : "s")} it tried on this tree, and none is said to hold.");
        // Shown rests on one thing only: every kept example reported as holding, by its name.
        if (!Holds(current, onTree))
            return Not(OriginState.NotShown, $"On this tree: {tally!.Text} That isn't every kept example reported as holding, so they aren't said to hold.");

        var n = current.Examples.Count;
        var all = n == 1 ? "The kept example holds" : $"All {n} kept examples hold";
        return Not(OriginState.Shown, current.Kind switch
        {
            AcceptanceKind.BugFix => $"{all} on this tree, and {Names(baseFailed)} didn't on the commit the run started from: the behaviour asked for is there now and wasn't before.",
            AcceptanceKind.Refactor => $"{all} on this tree and on the commit the run started from: the behaviour is kept.",
            _ => $"{all} on this tree. They say what the new feature is to do"
                + (onBase == null ? "; they weren't tried on the commit the run started from." : Holds(current, onBase) ? "; they held on the commit the run started from too, so they don't tell the feature from what was there." : "."),
        });
    }
}

// ---------------------------------------------------------------- what a candidate changes of its own tests

/// <summary>What a candidate's diff does to the things that judge it.</summary>
internal static class PatchFlagKind
{
    public const string AssertionChanged = "assertion-changed", TestRemoved = "test-removed", TestSkipped = "test-skipped", FilterChanged = "filter-changed",
        SnapshotChanged = "snapshot-changed", RunnerSettingsChanged = "runner-settings-changed";
}

/// <summary>One thing flagged in a candidate's diff, for the person and the reviewer to look at.</summary>
/// <param name="Kind">A <see cref="PatchFlagKind"/>.</param>
/// <param name="What">What the work did, as words to follow "the work" ("took out an assertion").</param>
/// <param name="Line">The line that shows it, when one does.</param>
internal sealed record PatchFlag(string Kind, string Path, string What, string? Line = null);

/// <summary>One file of a diff: how it changed, and the lines taken out and put in.</summary>
internal sealed record DiffFile(string Path, string Kind, IReadOnlyList<string> Removed, IReadOnlyList<string> Added, bool Binary = false);

/// <summary>
/// Flags what a candidate changes of its own assertions, test filters, snapshots and runner settings, from its diff
/// against the starting commit.
/// </summary>
/// <remarks>
/// What it sees: lines taken out of and put into files, and the files' names. An assertion taken out or rewritten in
/// a test file, a test deleted, a test marked to be skipped, a filter or an exclusion put in, a snapshot or approved
/// output changed, a test runner's settings changed. What it can't see: what a line means. An assertion weakened by
/// changing something it calls, an expected value changed in a data file, a test that is renamed and rewritten in
/// one go, generated tests, and anything in a binary file pass it by; and a flag is not a finding, since tests are
/// changed for good reasons too. It tells the person where to look. The kept examples (<see cref="AcceptanceStore"/>)
/// are what the work can't rewrite.
/// </remarks>
internal static partial class PatchFlags
{
    [GeneratedRegex(@"\bassert\w*\b|\bAssert\.|\bexpect\s*\(|\.should\b|\.Should\(\)|\bShould\.|\bverify\w*\s*\(|\bt\.(?:Error|Fatal|Fail)\w*\(|\bEXPECT_\w+|\bASSERT_\w+|\brequire\.\w+\(t\b|#expect\b", RegexOptions.CultureInvariant)]
    private static partial Regex Asserts();

    [GeneratedRegex(@"\bSkip\s*=|\[Ignore\b|\[Explicit\b|@(?:pytest\.mark\.)?(?:skip|skipif|xfail)\b|@unittest\.skip|\b(?:it|test|describe)\.(?:skip|todo)\b|\bx(?:it|describe|test)\s*\(|@Disabled\b|@Ignore\b|\bt\.Skip\w*\(|#\[ignore\]|\bpending\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex Skips();

    [GeneratedRegex(@"--filter\b|--grep\b|--testNamePattern\b|--testPathPattern\b|--testPathIgnorePatterns\b|\btestPathIgnorePatterns\b|\btestMatch\b|\btestRegex\b|\bcollect_ignore\b|--ignore\b|--deselect\b|\s-k\s|\bTestCategory\b|\bnorecursedirs\b|\btestpaths\b|\bFullyQualifiedName\b|\.only\s*\(|\bexclude\b|\baddopts\b|\bpytest\b.*\s-m\s", RegexOptions.CultureInvariant)]
    private static partial Regex Filters();

    private static bool Snapshot(string path) =>
        path.Contains("__snapshots__/", StringComparison.Ordinal) || path.EndsWith(".snap", StringComparison.OrdinalIgnoreCase) || path.Contains(".verified.", StringComparison.OrdinalIgnoreCase)
        || path.Contains(".approved.", StringComparison.OrdinalIgnoreCase) || path.Contains(".received.", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".golden", StringComparison.OrdinalIgnoreCase)
        || path.Contains("/golden/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("golden/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="path"/> is a file a test runner takes its settings from, whatever is changed in it.</summary>
    private static bool RunnerSettings(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..].ToLowerInvariant();
        return name is "pytest.ini" or "tox.ini" or "conftest.py" or ".coveragerc" or "xunit.runner.json" or "karma.conf.js" or "phpunit.xml" or "phpunit.xml.dist" or ".rspec" or "nextest.toml"
            || name.EndsWith(".runsettings", StringComparison.Ordinal) || name.EndsWith(".testconfig.json", StringComparison.Ordinal)
            || name.StartsWith("jest.config.", StringComparison.Ordinal) || name.StartsWith("vitest.config.", StringComparison.Ordinal) || name.StartsWith("playwright.config.", StringComparison.Ordinal)
            || name.StartsWith(".mocharc", StringComparison.Ordinal) || name.StartsWith("cypress.config.", StringComparison.Ordinal);
    }

    /// <summary>Files that hold a runner's settings among other things: flagged only when the changed lines are about tests.</summary>
    private static bool MaybeRunnerSettings(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..].ToLowerInvariant();
        return name is "package.json" or "pyproject.toml" or "setup.cfg" or "directory.build.props" or "directory.build.targets" or "makefile" or "justfile" or "cargo.toml" or "build.gradle" or "build.gradle.kts" or "pom.xml"
            || name.EndsWith(".csproj", StringComparison.Ordinal) || name.EndsWith(".yml", StringComparison.Ordinal) || name.EndsWith(".yaml", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\btest\w*\b|\bpytest\b|\bjest\b|\bvitest\b|\bmocha\b|\bxunit\b|\bnunit\b|\bcoverage\b|\bVSTest\w*\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AboutTests();

    /// <summary>
    /// A unified diff as Git prints it ("git diff --no-color -M base candidate"), file by file. Paths are as Git gives them
    /// after "b/" (or "a/" for a deleted file); a path Git quoted is taken as printed.
    /// </summary>
    public static IReadOnlyList<DiffFile> Parse(string diff)
    {
        var files = new List<DiffFile>();
        string? path = null, kind = null, old = null;
        List<string> removed = [], added = [];
        var (binary, inHunk) = (false, false);
        void Close()
        {
            if (path != null || old != null) files.Add(new DiffFile(path ?? old!, kind ?? "M", removed, added, binary));
            (path, kind, old, removed, added, binary, inHunk) = (null, null, null, [], [], false, false);
        }
        static string? Name(string s, string prefix) => s == "/dev/null" ? null : s.StartsWith(prefix, StringComparison.Ordinal) ? s[prefix.Length..] : s;
        foreach (var raw in diff.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Close();
                // "diff --git a/x b/x": the second name is kept until the --- and +++ lines say it exactly.
                var at = line.LastIndexOf(" b/", StringComparison.Ordinal);
                (path, old) = (at > 0 ? line[(at + 3)..] : null, null);
            }
            else if (inHunk && line.StartsWith('+')) added.Add(line[1..]);
            else if (inHunk && line.StartsWith('-')) removed.Add(line[1..]);
            else if (line.StartsWith("@@", StringComparison.Ordinal)) inHunk = true;
            else if (inHunk) { /* a line of context, or "\ No newline at end of file" */ }
            else if (line.StartsWith("new file mode", StringComparison.Ordinal)) kind = "A";
            else if (line.StartsWith("deleted file mode", StringComparison.Ordinal)) kind = "D";
            else if (line.StartsWith("rename from ", StringComparison.Ordinal)) (kind, old) = ("R", line["rename from ".Length..]);
            else if (line.StartsWith("rename to ", StringComparison.Ordinal)) path = line["rename to ".Length..];
            else if (line.StartsWith("Binary files ", StringComparison.Ordinal) || line.StartsWith("GIT binary patch", StringComparison.Ordinal)) binary = true;
            else if (line.StartsWith("--- ", StringComparison.Ordinal)) old = Name(line[4..].TrimEnd('\t'), "a/") ?? old;
            else if (line.StartsWith("+++ ", StringComparison.Ordinal)) path = Name(line[4..].TrimEnd('\t'), "b/") ?? old ?? path;
        }
        Close();
        return files;
    }

    /// <summary>What <paramref name="files"/>, a candidate's diff against the starting commit, changes of the things that judge it.</summary>
    public static IReadOnlyList<PatchFlag> Classify(IReadOnlyList<DiffFile> files)
    {
        var flags = new List<PatchFlag>();
        foreach (var f in files)
        {
            var test = ProbeChoice.IsTest(f.Path);
            if (Snapshot(f.Path))
            {
                flags.Add(new PatchFlag(PatchFlagKind.SnapshotChanged, f.Path, f.Kind switch { "D" => "deleted a snapshot", "A" => "added a snapshot", _ => "changed a snapshot" }));
                continue;
            }
            if (RunnerSettings(f.Path))
                flags.Add(new PatchFlag(PatchFlagKind.RunnerSettingsChanged, f.Path, f.Kind == "D" ? "deleted a test runner's settings" : f.Kind == "A" ? "added a test runner's settings" : "changed a test runner's settings"));
            else if (MaybeRunnerSettings(f.Path) && f.Removed.Concat(f.Added).FirstOrDefault(l => AboutTests().IsMatch(l)) is { } about)
                flags.Add(new PatchFlag(PatchFlagKind.RunnerSettingsChanged, f.Path, "changed how tests are run", about.Trim()));

            if (f.Added.FirstOrDefault(l => Filters().IsMatch(l)) is { } filter && (test || RunnerSettings(f.Path) || MaybeRunnerSettings(f.Path)))
                flags.Add(new PatchFlag(PatchFlagKind.FilterChanged, f.Path, "put in a filter or an exclusion for tests", filter.Trim()));

            if (!test) continue;
            if (f.Kind == "D")
            {
                flags.Add(new PatchFlag(PatchFlagKind.TestRemoved, f.Path, "deleted a test file"));
                continue;
            }
            if (f.Added.FirstOrDefault(l => Skips().IsMatch(l)) is { } skip && !f.Removed.Any(l => l.Trim() == skip.Trim()))
                flags.Add(new PatchFlag(PatchFlagKind.TestSkipped, f.Path, "marked a test to be skipped", skip.Trim()));
            // An assertion taken out and not put back as it was: gone, or rewritten. Moving one unchanged isn't flagged.
            var put = f.Added.Where(l => Asserts().IsMatch(l)).Select(l => l.Trim()).ToList();
            var taken = f.Removed.Where(l => Asserts().IsMatch(l)).Select(l => l.Trim()).Where(l => !put.Remove(l)).ToList();
            if (taken.Count > 0)
                flags.Add(new PatchFlag(PatchFlagKind.AssertionChanged, f.Path,
                    taken.Count > put.Count ? (taken.Count - put.Count == 1 ? "took out an assertion" : $"took out {taken.Count - put.Count} assertions") + (put.Count > 0 ? " and rewrote others" : "")
                        : taken.Count == 1 ? "rewrote an assertion" : $"rewrote {taken.Count} assertions", taken[0]));
        }
        return flags;
    }
}

// ---------------------------------------------------------------- review of the combined result

/// <summary>One review of a landing's combined result, as it was given. Made to be kept in the run.</summary>
/// <param name="Commit">The commit the reviewer was given, in full, with its <paramref name="Tree"/>.</param>
/// <param name="TargetTip">The tip of the branch being landed on when the review was given.</param>
/// <param name="Fresh">Whether the reviewer's session was new for this review: one that saw the pieces before brings what it thought of them.</param>
/// <param name="Finished">Whether it has handed in its review.</param>
internal sealed record CombinedReview(string AttemptId, string Commit, string Tree, string TargetTip, bool Fresh, bool Finished);

/// <summary>Where the review of a combined result stands.</summary>
internal static class CombinedReviewState
{
    /// <summary>No review of a combined result has been asked for.</summary>
    public const string None = "none";
    /// <summary>A fresh review of exactly this result on exactly this target is under way.</summary>
    public const string Pending = "pending";
    /// <summary>A fresh review of exactly this result on exactly this target was handed in.</summary>
    public const string Valid = "valid";
    /// <summary>There were reviews, and each is of another result or was given for a target that has since moved.</summary>
    public const string Invalidated = "invalidated";
}

/// <param name="State">A <see cref="CombinedReviewState"/>.</param>
/// <param name="Review">The review that counts (valid or pending), when one does.</param>
/// <param name="Stale">The reviews that no longer count.</param>
internal sealed record CombinedReviewVerdict(string State, string Why, CombinedReview? Review, IReadOnlyList<CombinedReview> Stale);

/// <summary>
/// "Review combined result", for a run landing on a branch that moved: whether a fresh review of what would actually
/// land exists and still stands. Nothing here starts a session; it says what counts.
/// </summary>
internal static class CombinedReviewRules
{
    /// <summary>
    /// A review counts when it was given exactly <paramref name="commit"/> with <paramref name="tree"/>, for a target
    /// whose tip was <paramref name="targetTip"/> as it is now, by a session new for it. A target that moved again, or
    /// a result combined again, leaves every earlier review standing for something that will not land: they are given
    /// back as stale and a new one is to be asked for. Accepting the landing without one stays the person's to do,
    /// with a reason, and is said in every verdict that isn't valid.
    /// </summary>
    public static CombinedReviewVerdict Judge(string commit, string tree, string targetTip, IReadOnlyList<CombinedReview> reviews)
    {
        const string Manual = " You can ask for a review of the combined result, or accept it without one, with a reason.";
        bool Current(CombinedReview r) => r.Commit == commit && r.Tree == tree && r.TargetTip == targetTip && r.Fresh;
        var stale = reviews.Where(r => !Current(r)).ToList();
        if (reviews.LastOrDefault(r => Current(r) && r.Finished) is { } done)
            return new(CombinedReviewState.Valid, $"A fresh session reviewed the combined result itself ({Short(commit)}) on your branch as it is ({Short(targetTip)}).", done, stale);
        if (reviews.LastOrDefault(Current) is { } pending)
            return new(CombinedReviewState.Pending, $"A fresh session is reviewing the combined result ({Short(commit)}).", pending, stale);
        if (reviews.Count == 0)
            return new(CombinedReviewState.None, "Your branch moved, and nobody has reviewed the result combined with it: the review there is was of the run's result alone." + Manual, null, stale);
        var last = reviews[^1];
        var why = last.TargetTip != targetTip ? $"Your branch moved again (to {Short(targetTip)}) after the combined result was given for review, so that review is of something that won't land."
            : last.Commit != commit || last.Tree != tree ? $"The combined result changed (to {Short(commit)}) after it was given for review, so that review is of something that won't land."
            : "The combined result was reviewed by a session that had already seen its pieces, which isn't a fresh look at it.";
        return new(CombinedReviewState.Invalidated, why + Manual, null, stale);
    }

    private static string Short(string id) => id[..Math.Min(10, id.Length)];
}
