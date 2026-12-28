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

/// <summary>One thing the person expects, by the name the evaluator reports when it doesn't hold.</summary>
/// <param name="Name">What the evaluator prints as its assertion's message when this example fails ("adjacent").</param>
/// <param name="Expected">The expected value or behaviour in the person's words.</param>
internal sealed record AcceptanceExample(string Name, string Expected);

/// <summary>A file kept with a set, and the hash of its contents.</summary>
/// <param name="Evaluator">Whether it is part of the evaluator (the program that judges) and not of the examples (what is expected).</param>
internal sealed record KeptFile(string Name, string Hash, bool Evaluator);

/// <summary>
/// How the evaluator is started. In <paramref name="Arguments"/>, "{checkout}" stands for the folder being judged and
/// "{evaluator}" for the folder the kept files are in; it runs in the latter.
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
    /// <summary>Every example held.</summary>
    public const string Passed = "passed";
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

/// <summary>One application of a set to one commit. Made to be kept in the run.</summary>
/// <param name="Version">The set's version, and <paramref name="Identity"/> its identity, as it was applied.</param>
/// <param name="Role">A <see cref="BehaviourRole"/>.</param>
/// <param name="Outcome">A <see cref="BehaviourOutcome"/>.</param>
/// <param name="Example">The example that didn't hold, by name, when one didn't.</param>
/// <param name="Message">What the evaluator said as it ended badly: its assertion's message, or the last thing it printed.</param>
/// <param name="LogRef">The artifact holding everything it printed.</param>
internal sealed record BehaviourEvidence(int Version, string Identity, string Commit, string Tree, string Role, string Outcome, int? ExitCode, string? Example, string? Message, string? LogRef, DateTime At);

/// <summary>What the kept examples show about one tree (<see cref="AcceptanceRules.Judge"/>).</summary>
/// <param name="State">An <see cref="OriginState"/>: shown, not shown (something is still to be run, or what ran shows nothing), or contradicted (an example doesn't hold).</param>
/// <param name="Needed">What must still be applied, by role ("base", or the role of the tree asked about), under the current set.</param>
/// <param name="Invalidated">Evidence that no longer counts, because the evaluator or the examples changed after it was made. It is kept, and not used.</param>
internal sealed record BehaviourVerdict(string State, string Why, IReadOnlyList<string> Needed, IReadOnlyList<BehaviourEvidence> Invalidated)
{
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
        foreach (var c in checkouts.Where(c => !string.IsNullOrWhiteSpace(c)))
        {
            if (OriginPaths.Inside(folder, c, windows)) return $"The examples would be kept in {folder}, which is inside {c}, a folder the work is done in: they must be where the work can't change them as part of itself.";
            if (OriginPaths.Inside(c, folder, windows)) return $"{c}, a folder the work is done in, is inside {folder}, where the examples would be kept.";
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
/// Runs a kept evaluator against one checkout. The evaluator lives outside the checkout and is given its folder; it
/// runs as a check does (<see cref="KeptProcess"/>): credentials withheld, a time limit, everything printed kept. Its
/// exit code is the verdict, and its assertion's message says which example didn't hold.
/// </summary>
internal sealed partial class EvaluatorRunner(EngineeringStore store, AcceptanceStore sets, TimeProvider? time = null)
{
    private readonly TimeProvider time = time ?? TimeProvider.System;

    // What a failing example looks like in what an evaluator prints: Python's assert, MSBuild's and compilers' "error ACCEPT…: name", or a line of its own.
    [GeneratedRegex(@"(?:\bAssertionError|\berror ACCEPT\w*\s*|\bACCEPTANCE FAILED)\s*:\s*(.+?)(?:\s+\[[^\]]*\])?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Assertion();

    /// <summary>The message of the last assertion <paramref name="output"/> reports, or null when it reports none.</summary>
    internal static string? AssertionOf(string output) =>
        output.Split('\n').Select(l => Assertion().Match(l.TrimEnd('\r'))).LastOrDefault(m => m.Success)?.Groups[1].Value.Trim();

    /// <summary>
    /// What a go at the evaluator came to. Ending with 0 is a pass. Ending badly is a failed expectation only when the
    /// evaluator names an example of the set as the assertion that failed: anything else (a build error, a module that
    /// isn't there, a crash, no time left) is <see cref="BehaviourOutcome.Broken"/>, and shows nothing of the behaviour.
    /// </summary>
    internal static (string Outcome, string? Example, string? Message) Classify(AcceptanceSet set, ProcessRan ran)
    {
        if (ran.Missing) return (BehaviourOutcome.Broken, null, $"\"{set.Command.Executable}\" isn't installed here, or isn't on the path.");
        if (ran.TimedOut) return (BehaviourOutcome.Broken, null, $"The evaluator was stopped after {set.Command.TimeoutSeconds} s without finishing.");
        if (ran.ExitCode == 0) return (BehaviourOutcome.Passed, null, null);
        var said = AssertionOf(ran.Output);
        if (said != null && set.Examples.FirstOrDefault(e => e.Name == said) is { } example) return (BehaviourOutcome.FailedExpectation, example.Name, said);
        return (BehaviourOutcome.Broken, null, said ?? ran.Output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? $"It ended with exit code {ran.ExitCode} and printed nothing.");
    }

    /// <summary>
    /// Applies <paramref name="set"/> to the files in <paramref name="checkout"/> (those of <paramref name="commit"/>,
    /// whose tree is <paramref name="tree"/>) and gives the evidence, its output kept. A set whose files are no longer
    /// what was recorded isn't run: that is <see cref="BehaviourOutcome.Broken"/>, with why.
    /// </summary>
    public async Task<BehaviourEvidence> RunAsync(string runId, AcceptanceSet set, string checkout, string commit, string tree, string role, CancellationToken ct = default)
    {
        BehaviourEvidence Evidence(string outcome, int? exit, string? example, string? message, string? log) =>
            new(set.Version, set.Identity, commit, tree, role, outcome, exit, example, message, log, time.GetUtcNow().UtcDateTime);
        if (sets.Changed(runId, set) is { } changed) return Evidence(BehaviourOutcome.Broken, null, null, changed + " It wasn't run.", null);
        var home = sets.FolderOf(runId, set.Version);
        var full = Path.GetFullPath(checkout);
        var arguments = set.Command.Arguments.Select(a => a.Replace("{checkout}", full).Replace("{evaluator}", home)).ToList();
        var ran = await KeptProcess.RunAsync(set.Command.Executable, arguments, home, null, set.Command.TimeoutSeconds, ct);
        var (outcome, example, message) = Classify(set, ran);
        string? log = null;
        try { log = store.WriteArtifact(runId, $"Examples version {set.Version} ({set.Identity}) on {commit}\n$ {set.Command.Executable} {string.Join(' ', arguments)}\n{ran.Output}\n[exit code {ran.ExitCode}]\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A result nobody can look into isn't one to rely on.
            return Evidence(BehaviourOutcome.Broken, ran.ExitCode, null, "The evaluator's output couldn't be kept: " + ex.Message, null);
        }
        return Evidence(outcome, ran.Missing || ran.TimedOut ? null : ran.ExitCode, example, message, log);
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
        BehaviourVerdict Not(string state, string why, params string[] needed) => new(state, why + stale, needed, invalid);
        string Said(BehaviourEvidence e) => e.Message is { Length: > 0 } m ? $" (\"{m}\")" : "";

        // A known failure first, whatever the starting commit shows: an example that doesn't hold on this tree is
        // contradicted behaviour, with the reason, also where the examples held on the starting commit (so that they
        // show no bug there), where the evaluator got nowhere there, or where they weren't applied there at all.
        // What the starting commit shows decides only whether a pass here shows anything.
        // (One thing isn't a failure of this tree's: a refactor's example that fails here exactly as it fails on the
        // starting commit describes no behaviour to keep, and is said as that below.)
        if (onTree?.Outcome == BehaviourOutcome.FailedExpectation && !(current.Kind == AcceptanceKind.Refactor && onBase is { Outcome: BehaviourOutcome.FailedExpectation } && onBase.Example == onTree.Example))
            return Not(OriginState.Contradicted, $"The example \"{onTree.Example}\" doesn't hold on this tree."
                + (current.Kind == AcceptanceKind.Feature || onBase == null ? "" : onBase.Outcome == BehaviourOutcome.Passed ? " It held on the commit the run started from."
                    : onBase.Outcome == BehaviourOutcome.Broken ? " On the commit the run started from the evaluator didn't get as far as an example." : ""),
                current.Kind != AcceptanceKind.Feature && onBase == null ? [BehaviourRole.Base] : []);
        // Then the starting commit: what the examples are worth is decided there.
        if (current.Kind != AcceptanceKind.Feature)
        {
            if (onBase == null)
                return Not(OriginState.NotShown, $"Version {current.Version} of the examples hasn't been applied to the commit the run started from.", onTree == null ? [BehaviourRole.Base, role] : [BehaviourRole.Base]);
            if (current.Kind == AcceptanceKind.BugFix && onBase.Outcome == BehaviourOutcome.Passed)
                return Not(OriginState.NotShown, "The examples already hold on the commit the run started from, so they don't show the bug: their holding on the result shows no fix.");
            if (onBase.Outcome == BehaviourOutcome.Broken)
                return Not(OriginState.NotShown, current.Kind == AcceptanceKind.BugFix
                    ? $"On the commit the run started from the evaluator didn't get as far as an example{Said(onBase)}. A build error or something missing isn't the bug: the expected behaviour has to be seen to fail there."
                    : $"On the commit the run started from the evaluator didn't get as far as an example{Said(onBase)}, so nothing shows the behaviour that is to be kept.");
            if (current.Kind == AcceptanceKind.Refactor && onBase.Outcome == BehaviourOutcome.FailedExpectation)
                return Not(OriginState.NotShown, $"The example \"{onBase.Example}\" doesn't hold on the commit the run started from, so it doesn't describe behaviour to keep. Change the examples (a new version), or call the work a bug fix.");
        }
        if (onTree == null) return Not(OriginState.NotShown, $"Version {current.Version} of the examples hasn't been applied to this tree.", role);
        if (onTree.Outcome == BehaviourOutcome.Broken)
            return Not(OriginState.NotShown, $"On this tree the evaluator didn't get as far as an example{Said(onTree)}.");

        var n = current.Examples.Count;
        var all = n == 1 ? "The kept example holds" : $"All {n} kept examples hold";
        return Not(OriginState.Shown, current.Kind switch
        {
            AcceptanceKind.BugFix => $"{all} on this tree, and \"{onBase!.Example}\" didn't on the commit the run started from: the behaviour asked for is there now and wasn't before.",
            AcceptanceKind.Refactor => $"{all} on this tree and on the commit the run started from: the behaviour is kept.",
            _ => $"{all} on this tree. They say what the new feature is to do"
                + (onBase == null ? "; they weren't tried on the commit the run started from." : onBase.Outcome == BehaviourOutcome.Passed ? "; they held on the commit the run started from too, so they don't tell the feature from what was there." : "."),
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
