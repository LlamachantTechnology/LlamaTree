using System.Text.Json.Nodes;
using LlamaTree.Git;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// The acceptance examples the person gives for a run, when it starts or as a new version later: the kind of work, how
/// the evaluator is started, each example by the name the evaluator reports and what is expected, and the evaluator's
/// files. None of it comes from an agent.
/// </summary>
/// <param name="Evaluator">The evaluator's files by name and contents, where whoever asks has them in hand.</param>
/// <param name="ExampleFiles">Files that hold what is expected, by name and contents.</param>
/// <param name="Paths">Files to read and keep as the evaluator's, each by its own name: from the folder the run was started in when they aren't given in full.</param>
/// <param name="Why">For a version after the first: why the requirement changed, in the person's words.</param>
internal sealed record AcceptanceStart(string Kind, EvaluatorCommand Command, IReadOnlyList<AcceptanceExample> Examples,
    IReadOnlyList<(string Name, string Text)>? Evaluator = null, IReadOnlyList<(string Name, string Text)>? ExampleFiles = null, IReadOnlyList<string>? Paths = null, string? Why = null);

/// <summary>
/// What a run's kept examples say of its commits, worked out in one place from what the run holds
/// (<see cref="EngineeringRun.Acceptance"/>, <see cref="EngineeringRun.Behaviour"/>) by <see cref="AcceptanceRules"/>,
/// so that the rules, the window, the lead's tools and the record never say different things. Nothing here runs
/// anything (<see cref="BehaviourRunner"/> does). A run with no examples is asked nothing: every answer is "not
/// applicable", and nothing about it is called less than it would be without this.
/// </summary>
internal static class EngineeringBehaviour
{
    public const int MaxExamples = 20, MaxExample = 300, MaxFiles = 16, MaxFile = 1 << 20;

    /// <summary>
    /// What is enforced, and what is not, said wherever the examples are shown: a writer's worktree is not where they
    /// are kept and their contents are compared with what was recorded before each use, and that is all.
    /// </summary>
    public const string Protection = "The examples and their evaluator are kept in LlamaTree's own folder, outside the repository and every worktree, and their contents are compared with what was recorded each time before they are run: "
        + "changed, they aren't run, and results under other examples or another evaluator aren't counted. Every session and every check runs as your own account, so this keeps work from rewriting what judges it by mistake or by weakening its own tests; it doesn't isolate a hostile process.";

    /// <summary>The set the run's result is held to now: the newest kept. Null when the run keeps none.</summary>
    public static AcceptanceSet? Current(EngineeringRun run) => run.Acceptance.LastOrDefault();

    /// <summary>Which commit of the run a candidate is: the first combined, or one that was mended.</summary>
    public static string RoleOf(EngineeringRun run) => run.FixRound > 0 ? BehaviourRole.Repaired : BehaviourRole.Candidate;

    /// <summary>The tree of <paramref name="commit"/>, as far as the run noted it anywhere.</summary>
    public static string? TreeOf(EngineeringRun run, string commit) =>
        run.Attempts.LastOrDefault(a => a.OutputCommit == commit && a.OutputTree is { Length: > 0 })?.OutputTree
        ?? run.Evidence.LastOrDefault(e => e.CandidateCommit == commit && e.TreeId.Length > 0)?.TreeId
        ?? run.Behaviour.LastOrDefault(e => e.Commit == commit && e.Tree.Length > 0)?.Tree;

    /// <summary>What the kept examples show of <paramref name="tree"/>; null when the run keeps none.</summary>
    public static BehaviourVerdict? Verdict(EngineeringRun run, string? tree, string role) => Current(run) is not { } set ? null
        : tree is { Length: > 0 } ? AcceptanceRules.Judge(set, run.Behaviour, tree, role)
        : new BehaviourVerdict(OriginState.NotShown, $"Version {set.Version} of the examples hasn't been applied to this tree.", [role], []);

    /// <summary>
    /// What they show of <paramref name="commit"/>, whose files are <paramref name="tree"/>: what they show of those
    /// files, under whichever commit they were applied to them, since two commits with the same files behave the
    /// same. But not where they were applied to this very commit and the last go at that never got to its files
    /// (<see cref="Unread"/>): that is still owed to it, and that the examples held under another commit with the
    /// same files is not given in its place as shown of this one. (That an example doesn't hold on those files, or
    /// that nothing is shown of them, is said of this commit as of any with them.) Null when the run keeps none.
    /// </summary>
    public static BehaviourVerdict? Verdict(EngineeringRun run, string commit, string? tree, string role)
    {
        if (Current(run) is not { } set) return null;
        var files = Verdict(run, tree, role);
        if (files == null || !AcceptanceRules.Shown(files.State) || run.Behaviour.LastOrDefault(e => AcceptanceRules.Counts(set, e) && e.Commit == commit) is not { } last || !Unread(last)) return files;
        return new BehaviourVerdict(OriginState.NotShown, GivenUp(run, commit) is { } why ? $"Version {set.Version} of the examples couldn't be applied to this commit: {why}"
            : $"Version {set.Version} of the examples hasn't been applied to this commit: the last go at it didn't get to its files, and it is tried again.", [role], [.. run.Behaviour.Where(e => !AcceptanceRules.Counts(set, e))]);
    }

    /// <summary>What they show of the run's candidate as it is; null when the run keeps none, or has no candidate yet.</summary>
    public static BehaviourVerdict? Result(EngineeringRun run) =>
        run.CandidateTask() is { Status: WorkStatus.Accepted, OutputCommit: { } candidate } ? Verdict(run, candidate, TreeOf(run, candidate), RoleOf(run)) : null;

    /// <summary>
    /// The one application of the examples that what they show of the run's result rests on, as <see cref="AcceptanceRules.Judge"/>
    /// reads it: of the newest version, on the result's own tree, or on the commit the run started from where that is
    /// what decides. Null when the newest version hasn't been applied there: an earlier version's, or one on another
    /// commit of the run (what a look at the branch combined), is never given in its place.
    /// </summary>
    public static BehaviourEvidence? About(EngineeringRun run)
    {
        if (Current(run) is not { } set || run.CandidateTask() is not { Status: WorkStatus.Accepted, OutputCommit: { } candidate } || TreeOf(run, candidate) is not { Length: > 0 } tree) return null;
        bool Counts(BehaviourEvidence e) => AcceptanceRules.Counts(set, e);
        var onBase = run.Behaviour.LastOrDefault(e => Counts(e) && e.Commit == set.BaseCommit);
        if (onBase != null && Unread(onBase)) onBase = null;   // a go that never got to the starting commit's files shows nothing of it
        // Of the result's own commit and tree: another commit of the run with the same files (what a look at the
        // branch combined, when the branch moved by nothing) has a go and a log of its own, which isn't this one's.
        var onTree = run.Behaviour.LastOrDefault(e => Counts(e) && e.Tree == tree && e.Commit == candidate);
        if (AcceptanceRules.Judge(set, run.Behaviour, tree, RoleOf(run)).State == OriginState.Contradicted) return onTree;
        if (set.Kind != AcceptanceKind.Feature)
        {
            if (onBase == null) return null;
            // What the starting commit shows is what stands in the way: the examples hold there already, the evaluator got nowhere there, or a behaviour to keep isn't there.
            // (For a bug fix that is anything but an example seen to fail there by its name; for a refactor, anything but every example reported as holding there.)
            if (set.Kind == AcceptanceKind.BugFix ? onBase.Outcome != BehaviourOutcome.FailedExpectation : !AcceptanceRules.Holds(set, onBase)) return onBase;
        }
        return onTree;
    }

    /// <summary>How many times applying the examples to a commit may come to nothing for want of that commit's files before it is given up.</summary>
    public const int Tries = 3;

    /// <summary>
    /// Whether <paramref name="e"/> is of a go that never got as far as the commit's files: Git couldn't give the
    /// commit's tree, or gave it and the files couldn't be written out to a copy, so the result has none. It says
    /// nothing of any tree, and isn't the examples applied: they are applied to that commit again
    /// (<see cref="Needed"/>), <see cref="Tries"/> times in all.
    /// </summary>
    public static bool Unread(BehaviourEvidence e) => e.Outcome == BehaviourOutcome.Broken && string.IsNullOrEmpty(e.Tree);

    /// <summary>
    /// Why the examples as they are now couldn't be applied to <paramref name="commit"/>, once that has been tried
    /// <see cref="Tries"/> times and the last go still didn't get to the commit's files; null while it is still to be
    /// tried, and when it was applied.
    /// </summary>
    public static string? GivenUp(EngineeringRun run, string commit)
    {
        if (Current(run) is not { } set) return null;
        var gone = run.Behaviour.Where(e => AcceptanceRules.Counts(set, e) && e.Commit == commit).ToList();
        return gone.Count > 0 && Unread(gone[^1]) && gone.Count(Unread) >= Tries ? gone[^1].Message ?? "Its files couldn't be read." : null;
    }

    /// <summary>Whether <paramref name="e"/> says only that the examples weren't run, because their kept files were not as recorded.</summary>
    public static bool NotRun(BehaviourEvidence e) => e is { Outcome: BehaviourOutcome.Broken, LogRef: null, ExitCode: null } && e.Message?.EndsWith(" It wasn't run.", StringComparison.Ordinal) == true;

    /// <summary>
    /// Which commits the current examples are still to be applied to, each with what it is of the run: the starting
    /// commit, the candidate once its checks have come to something (<paramref name="also"/>: a candidate whose checks
    /// are being run now), and what the latest go at landing combined. A commit they were applied to is asked for
    /// again when the kept files have changed since (<paramref name="changed"/> says how: that is then what is
    /// recorded for it, and what was shown before no longer counts), or were changed then and are as kept again.
    /// </summary>
    public static List<(string Commit, string Role)> Needed(EngineeringRun run, string? changed = null, string? also = null)
    {
        var needed = new List<(string Commit, string Role)>();
        if (Current(run) is not { } set || run.Phase == RunPhase.Cancelled) return needed;
        void Want(string commit, string role)
        {
            var last = run.Behaviour.LastOrDefault(e => e.Identity == set.Identity && e.Version == set.Version && e.Commit == commit);
            // A go that never got to the commit's files isn't the examples applied to it: it is tried again, a set
            // number of times, and that number is the end of it. Such a go never got as far as the kept files either,
            // so it says nothing of whether they are as recorded: that they have changed, or are as kept again, asks
            // for nothing more of this commit, or each go kept would ask for the next without end. Only a new version
            // (or another commit) is applied after that.
            var wanted = last == null || (Unread(last) ? GivenUp(run, commit) == null : (changed != null) != NotRun(last));
            if (wanted && needed.All(n => n.Commit != commit)) needed.Add((commit, role));
        }
        Want(set.BaseCommit, BehaviourRole.Base);
        if (also != null) Want(also, RoleOf(run));
        else if (run.CandidateTask() is { Status: WorkStatus.Accepted, OutputCommit: { } candidate } && run.Tasks.FirstOrDefault(t => t.Kind == TaskKind.Verification) is { Status: WorkStatus.Accepted or WorkStatus.Failed })
            Want(candidate, RoleOf(run));
        if (run.Landings.LastOrDefault() is { Stands: EngineeringLanding.Done, Takeable: true, Commit: { } landed } landing && landed != landing.Result) Want(landed, BehaviourRole.Landing);
        return needed;
    }

    /// <summary>
    /// Writes what the examples show now into everything of the run that carries it: the fourth fact of each step's
    /// origin (<see cref="StepOrigin.Behaviour"/>), for the tree that step's go was of, and each landing's own. Called
    /// whenever the examples or what applying them came to changes. With no examples nothing is touched.
    /// </summary>
    public static void Stamp(EngineeringRun run)
    {
        if (Current(run) == null) return;
        foreach (var e in run.Evidence.Where(e => e.Steps != null && e.TreeId.Length > 0))
        {
            var fact = Verdict(run, e.TreeId, e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) == true ? BehaviourRole.Landing : RoleOf(run))!.Fact;
            foreach (var s in e.Steps!.Where(s => s.Origin != null)) s.Origin = s.Origin! with { Behaviour = fact };
        }
        foreach (var l in run.Landings) Stamp(run, l);
        // The result itself, offered unchanged: what it is called is what the run's result is called now, never what
        // it was called when the examples were others or showed something else.
        if (run.CandidateTask() is { Status: WorkStatus.Accepted, OutputCommit: { } candidate } && run.Landings.Any(l => l.Label != null && l.Commit == l.Result && l.Result == candidate)
            && ResultDecision.Of(run) is { Label: not ResultLabel.None } now)
            foreach (var l in run.Landings.Where(l => l.Label != null && l.Commit == l.Result && l.Result == candidate)) l.Label = now.Label;
    }

    /// <summary>
    /// Writes on one go at landing what the examples show now of the commit it would land, asked of that commit as
    /// what is offered is (<see cref="Waiting"/>): the same answer wherever the go is graded or offered. With no
    /// examples, or a go that combined nothing, nothing is touched.
    /// </summary>
    public static void Stamp(EngineeringRun run, EngineeringLanding l)
    {
        if (l is { Commit: { } commit, Tree: not null } && Verdict(run, commit, l.Tree, commit == l.Result ? RoleOf(run) : BehaviourRole.Landing) is { } v) (l.Behaviour, l.BehaviourWhy) = (v.State, v.Why);
    }

    /// <summary>
    /// For a kept run being opened: nothing in it stays said to be shown by the examples that isn't, by what is kept
    /// of applying them as that is read now. A result kept from an evaluator that ended with 0 and reported no
    /// example says that it ended well (<see cref="BehaviourOutcome.EndedWell"/>), and the file may still call a
    /// step's fact, or a go at landing, shown by it. Each of those is asked again of its tree and, where the examples
    /// are no longer shown to hold on it, says what they show now; a go at landing kept as verified with that is no
    /// longer called so. A sentence kept from an earlier way of comparing (one that named the first failing example
    /// only, or held the first on each side against each other) is likewise put as it is said now, so that a step or
    /// a go at landing doesn't say one thing of a tree and the result another. Never raises: what was kept as less
    /// than shown is not called shown by being opened (that is for the run's next event, which asks everything
    /// again). With no examples nothing is touched.
    /// </summary>
    public static void Opened(EngineeringRun run)
    {
        if (Current(run) == null) return;
        foreach (var e in run.Evidence.Where(e => e.Steps != null && e.TreeId.Length > 0))
        {
            if (!e.Steps!.Any(s => s.Origin != null)) continue;
            var fact = Verdict(run, e.TreeId, e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) == true ? BehaviourRole.Landing : RoleOf(run))!.Fact;
            foreach (var s in e.Steps!.Where(s => s.Origin != null && (AcceptanceRules.Shown(s.Origin.Behaviour.State) || !AcceptanceRules.Shown(fact.State)))) s.Origin = s.Origin! with { Behaviour = fact };
        }
        foreach (var l in run.Landings.Where(l => l is { Commit: not null, Tree: not null, Behaviour: not null }))
        {
            if (Verdict(run, l.Tree, l.Commit == l.Result ? RoleOf(run) : BehaviourRole.Landing) is not { } now) continue;
            if (AcceptanceRules.Shown(now.State))
            {
                // Still shown: in the words of now. Kept as less: left as it was kept.
                if (AcceptanceRules.Shown(l.Behaviour)) l.BehaviourWhy = now.Why;
                continue;
            }
            var was = l.Behaviour;
            (l.Behaviour, l.BehaviourWhy) = (now.State, now.Why);
            if (AcceptanceRules.Shown(was) && l.Label == ResultLabel.Verified) (l.Label, l.NotVerifiedWhy) = (l.Commit == l.Result ? ResultLabel.ChecksPassed : null, l.Commit == l.Result ? l.NotVerifiedWhy : EngineeringCombined.Unverified(run, l));
        }
    }

    /// <summary>
    /// What a decision about the run's result is bound to of the examples: the version the result is held to, its
    /// identity (the evaluator and the examples, by their hashes) and what they show of the result as it is. Null for
    /// a run that keeps none. A decision drafted under one of these is not taken under another.
    /// </summary>
    public static string? Binding(EngineeringRun run) => Current(run) is { } set ? $"v{set.Version}:{set.Identity}:{Result(run)?.State ?? "none"}" : null;

    /// <summary>
    /// Whether the person accepted, as it is, the very thing the examples show of the result now: their reason was
    /// given on a go at the checks, for the examples as they are and what they show (<see cref="DecisionBinding.Examples"/>):
    /// this version, this identity, this state. Only that covers it. A reason bound to no examples was given for
    /// something else (a failed check in a run that kept none yet, whose first examples came later), or was kept
    /// before what it was given for was noted: neither is known to be of what the examples show now, and what isn't
    /// known to have been accepted isn't.
    /// </summary>
    public static bool Accepted(EngineeringRun run) => run.Tasks.FirstOrDefault(t => t.Kind == TaskKind.Verification) is { Exception: not null } checks
        && Binding(run) is { } now && checks.ExceptionFor?.Examples == now;

    /// <summary>
    /// Why nothing is offered to take on account of the examples: they are contradicted, as they are now, on the
    /// result or on what <paramref name="latest"/> (the current go at landing, if any) would land, and the person
    /// hasn't accepted that; or the version there is now hasn't been applied yet to what would be taken
    /// (<see cref="Waiting"/>). Null when they don't keep anything from being offered. Said with its reason.
    /// </summary>
    public static string? Unheld(EngineeringRun run, EngineeringLanding? latest)
    {
        if (Current(run) is not { } set) return null;
        const string Do = " Nothing is offered to take. If what is asked has changed, give the examples a new version; else have the result mended in a new run. The commits are kept, and listed here as what they were.";
        if (latest is { Commit: { } landed, Behaviour: OriginState.Contradicted } && landed != latest.Result)
            return $"Version {set.Version} of the examples you gave for this run doesn't hold on what would land on your branch ({landed[..Math.Min(10, landed.Length)]}): {latest.BehaviourWhy}" + Do;
        return Result(run) is { State: OriginState.Contradicted } shown && !Accepted(run)
            ? $"Version {set.Version} of the examples you gave for this run doesn't hold on the result: {shown.Why}" + Do : Waiting(run, latest);
    }

    /// <summary>
    /// Whether the examples as they are now are still owed to <paramref name="commit"/>, whose files are
    /// <paramref name="tree"/> (null: not known): the last go at applying them to it never got to its files
    /// (<see cref="Unread"/>), or they were never applied to it, nor to those files under another commit. Asked of
    /// the commit itself and of what is kept of applying them, never of what a verdict says is missing.
    /// </summary>
    private static bool Owed(EngineeringRun run, AcceptanceSet set, string commit, string? tree) =>
        run.Behaviour.LastOrDefault(e => AcceptanceRules.Counts(set, e) && e.Commit == commit) is { } last ? Unread(last)
            : tree is not { Length: > 0 } || !run.Behaviour.Any(e => AcceptanceRules.Counts(set, e) && e.Tree == tree);

    /// <summary>
    /// Why nothing is offered to take while the examples as they are now haven't been applied to every commit that
    /// what would be taken is shown by: the result, or what <paramref name="latest"/> combined it into, and with it
    /// the commit the run started from where the kind of work compares the two. That holds while one of them is
    /// still being tried, and for good once it was given up (<see cref="GivenUp"/>), each said as what it is. What
    /// is offered is held to the newest version, and until that version has been applied nothing is known of it
    /// under it: what an earlier version showed, also one with the same contents, isn't said of this one. Null when
    /// nothing is waited for; a run with no examples waits for nothing.
    /// </summary>
    public static string? Waiting(EngineeringRun run, EngineeringLanding? latest)
    {
        if (Current(run) is not { } set || run.CandidateTask() is not { Status: WorkStatus.Accepted, OutputCommit: { } candidate }) return null;
        var combined = latest is { Takeable: true, Commit: { } landed, Tree: not null } && landed != latest.Result ? latest : null;
        var owed = new List<(string Commit, string? Tree, string What)>
        {
            combined != null ? (combined.Commit!, combined.Tree, $"what would land on your branch ({combined.Commit![..Math.Min(10, combined.Commit.Length)]})") : (candidate, TreeOf(run, candidate), "the result"),
        };
        if (set.Kind != AcceptanceKind.Feature) owed.Add((set.BaseCommit, null, "the commit the run started from"));
        foreach (var (commit, _, what) in owed.Where(o => Owed(run, set, o.Commit, o.Tree)))
            // Tried as often as it is, and the commit's files were never got to: not waited for any longer, and said as what it is.
            return GivenUp(run, commit) is { } why
                ? $"Version {set.Version} of the examples you gave for this run couldn't be applied to {what}: {why} LlamaTree tried {Tries} times and doesn't try again by itself, so nothing is offered to take. "
                    + "Check that the repository can be read, then give the examples a new version to have them applied again."
                : $"Version {set.Version} of the examples you gave for this run hasn't been applied to {what} yet, so nothing is offered to take until it has: what is offered is held to the examples as they are now. "
                    + "LlamaTree applies it by itself: look at the run again in a moment.";
        return null;
    }

    /// <summary>
    /// A go at the checks that ended well on a tree the kept examples don't hold on is a failed check: its commands
    /// passed, and the behaviour asked for isn't there. Said on the go itself, so that it goes to be mended like any
    /// other failed check and is shown as one.
    /// </summary>
    public static void Fail(EngineeringRun run, EngineeringEvidence e, BehaviourVerdict verdict)
    {
        const int ExpectedShown = 400;
        if (e.Outcome != CheckOutcome.Passed || verdict.State != OriginState.Contradicted) return;
        // What each example the tree is held to account for expects, by its name (never by which the sentence has first).
        var failing = verdict.Failing.Select(n => Current(run)?.Examples.FirstOrDefault(x => x.Name == n)).Where(x => x is { Expected.Length: > 0 }).ToList();
        // In the person's words, and no more of them than can be read in a message: a very long one is cut, and said to be.
        static string Words(string expected) => expected.Length <= ExpectedShown ? expected : $"{expected[..ExpectedShown]}… (cut: {expected.Length} characters in all)";
        var expects = failing.Count == 0 ? "" : verdict.Failing.Count == 1 ? $" It expects: {Words(failing[0]!.Expected)}." : " " + string.Join(" ", failing.Select(x => $"\"{x!.Name}\" expects: {Words(x.Expected)}."));
        (e.Outcome, e.Note) = (CheckOutcome.Failed, $"The checks' own commands ended well, and the examples you gave for this run don't hold: {verdict.Why}{expects}");
        (e.Reasons ??= []).Add(e.Note);
    }

    // ---------------------------------------------------------------- as it is shown

    public static string StateText(string state) => state switch
    {
        OriginState.Shown => "shown", OriginState.Contradicted => "contradicted", OriginState.NotApplicable => "not applicable", _ => "not shown",
    };

    public static string KindText(string kind) => kind switch { AcceptanceKind.BugFix => "a bug fix", AcceptanceKind.Refactor => "a refactor", AcceptanceKind.Feature => "a new feature", _ => kind };

    private static string RoleText(string role) => role switch
    {
        BehaviourRole.Base => "the commit the run started from", BehaviourRole.Repaired => "the mended result", BehaviourRole.Landing => "what would land on your branch", _ => "the result",
    };

    /// <summary>One application in a line, for the person: where it was applied, and what it came to as <see cref="ExampleTally"/> counts and words it.</summary>
    public static string Line(EngineeringRun run, BehaviourEvidence e) =>
        $"Version {e.Version} on {RoleText(e.Role)} ({e.Commit[..Math.Min(10, e.Commit.Length)]}): {ExampleTally.Of(e).Text}"
        + (Current(run) is not { } set || AcceptanceRules.Counts(set, e) ? "" : e.Identity != set.Identity ? " Made with other examples or another evaluator: not counted." : " Made under another version of the examples: not counted.");

    /// <summary>What a go flagged in the work's own tests, as the window, the lead's tools and the record list it. Null when the diff wasn't read.</summary>
    public static JsonArray? Flags(EngineeringEvidence e) => e.Flags == null ? null : new JsonArray([.. e.Flags.Select(f => (JsonNode)new JsonObject
    {
        ["kind"] = f.Kind, ["path"] = f.Path, ["what"] = f.What, ["line"] = f.Line, ["text"] = FlagText(f),
    })]);

    public static string FlagText(PatchFlag f) => $"In {f.Path} the work {f.What}" + (f.Line is { Length: > 0 } line ? $": {(line.Length > 160 ? line[..159] + "…" : line)}" : ".");

    /// <summary>What every go at the run's candidate flagged, each thing once: what a reviewer of it is shown.</summary>
    public static List<PatchFlag> FlagsOn(EngineeringRun run, string commit) => [.. run.Evidence.Where(e => e.CandidateCommit == commit && e.Flags != null).SelectMany(e => e.Flags!).Distinct()];

    /// <summary>
    /// The run's kept examples as the window, the lead's tools and the record all carry them: the version the result
    /// is held to with its identity, kind, command, examples and files; the earlier versions, which stay; what they
    /// show of the result now and what is still to be run; and each time one was applied, with whether it counts.
    /// What the evaluator reported of the examples one by one is carried as <see cref="ExampleTally"/> made it, in
    /// numbers and as its one text: for the result ("tally", with "reportLine" as the line that says it) and for
    /// each application ("tally" in each of "applied"). Null for a run that keeps none.
    /// </summary>
    /// <param name="digest">For the record: gives a digest of what was printed, by its reference.</param>
    public static JsonObject? Json(EngineeringRun run, Func<string?, string?>? digest = null)
    {
        if (Current(run) is not { } set) return null;
        var result = Result(run);
        return new JsonObject
        {
            ["version"] = set.Version, ["identity"] = set.Identity, ["kind"] = set.Kind, ["kindText"] = KindText(set.Kind), ["keptAt"] = set.At.ToString("o"), ["why"] = set.Why, ["startedFrom"] = set.BaseCommit,
            ["command"] = string.Join(' ', new[] { set.Command.Executable }.Concat(set.Command.Arguments)), ["seconds"] = set.Command.TimeoutSeconds,
            // The same command in its parts: what a copy made to share writes the line again from (RecordRedaction).
            ["executable"] = set.Command.Executable, ["arguments"] = new JsonArray([.. set.Command.Arguments.Select(a => (JsonNode)a)]),
            ["examples"] = new JsonArray([.. set.Examples.Select(x => (JsonNode)new JsonObject { ["name"] = x.Name, ["expected"] = x.Expected })]),
            ["files"] = new JsonArray([.. set.Files.Select(f => (JsonNode)new JsonObject { ["name"] = f.Name, ["hash"] = f.Hash, ["evaluator"] = f.Evaluator })]),
            ["earlier"] = new JsonArray([.. run.Acceptance.Where(s => s != set).Select(s => (JsonNode)new JsonObject { ["version"] = s.Version, ["identity"] = s.Identity, ["kind"] = s.Kind, ["keptAt"] = s.At.ToString("o"), ["why"] = s.Why })]),
            // What they show of the result as it is: null while there is no result to ask it of.
            ["state"] = result?.State, ["stateText"] = result == null ? null : StateText(result.State), ["said"] = result?.Why,
            // What the go the result's examples rest on came to, counted: null while they haven't been applied to it as they are.
            ["tally"] = result?.Tally?.ToJson(), ["reportLine"] = ReportLine(result),
            ["stillToRun"] = new JsonArray([.. Needed(run).Select(n => (JsonNode)new JsonObject { ["commit"] = n.Commit, ["on"] = n.Role })]),
            ["applied"] = new JsonArray([.. run.Behaviour.Select(e =>
            {
                var o = new JsonObject
                {
                    ["version"] = e.Version, ["identity"] = e.Identity, ["counts"] = AcceptanceRules.Counts(set, e), ["commit"] = e.Commit, ["tree"] = e.Tree, ["on"] = e.Role, ["outcome"] = e.Outcome, ["exitCode"] = e.ExitCode,
                    ["example"] = e.Example, ["message"] = e.Message, ["output"] = e.LogRef, ["at"] = e.At.ToString("o"), ["tally"] = ExampleTally.Of(e).ToJson(), ["text"] = Line(run, e),
                };
                if (digest != null) o["outputDigest"] = digest(e.LogRef);
                return (JsonNode)o;
            })]),
            ["enforced"] = Protection,
        };
    }

    /// <summary>
    /// The line that says what the evaluator reported on the result, as the window and the record's text show it
    /// under what the examples are said to show: null while they haven't been applied to the result as they are.
    /// </summary>
    public static string? ReportLine(BehaviourVerdict? result) => result?.Tally is { } tally ? "What the evaluator reported on the result: " + tally.Text : null;

    /// <summary>The same for a person to read: a few lines for the Run panel and the record's text. Empty for a run that keeps none.</summary>
    public static string Text(EngineeringRun run)
    {
        if (Current(run) is not { } set) return "";
        var result = Result(run);
        return $"Version {set.Version} ({set.Identity}), for {KindText(set.Kind)}: {string.Join("; ", set.Examples.Select(x => x.Expected.Length > 0 ? $"\"{x.Name}\" ({x.Expected})" : $"\"{x.Name}\""))}."
            + (run.Acceptance.Count > 1 ? $" Earlier versions kept: {string.Join(", ", run.Acceptance.Where(s => s != set).Select(s => s.Version))}." : "")
            + (result != null ? $"\n\nOf the result: {StateText(result.State)}. {result.Why}" + (ReportLine(result) is { } line ? " " + line : "") : "")
            + string.Concat(run.Behaviour.Select(e => "\n- " + Line(run, e)))
            + "\n\n" + Protection;
    }

    // ---------------------------------------------------------------- as the window sends it

    /// <summary>
    /// The examples as the window sends them, with a new run or as a new version: the kind (<c>acceptanceKind</c>),
    /// the evaluator's command as one line (<c>acceptanceCommand</c>; "{checkout}" stands for the folder judged,
    /// "{evaluator}" for the folder the kept files are in and "{report}" for the file it reports each example in), the files to keep a line each (<c>acceptanceFiles</c>),
    /// the examples a line each as "name: what is expected" (<c>acceptanceExamples</c>), how long the evaluator may
    /// take (<c>acceptanceSeconds</c>) and, for a new version, why (<c>acceptanceWhy</c>). What isn't sent is taken
    /// from <paramref name="current"/> when there is one. Null when nothing of it is sent: the run then has no
    /// examples, or keeps those it has. Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    public static AcceptanceStart? Read(System.Text.Json.JsonElement msg, AcceptanceSet? current = null)
    {
        string Text(string name) => msg.ValueKind == System.Text.Json.JsonValueKind.Object && msg.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        var (kind, line, files, listed, why) = (Text("acceptanceKind"), Text("acceptanceCommand"), Text("acceptanceFiles"), Text("acceptanceExamples"), Text("acceptanceWhy"));
        if (kind.Length + line.Length + files.Length + listed.Length == 0) return null;
        if (kind.Length == 0) kind = current?.Kind ?? "";
        if (kind is not (AcceptanceKind.BugFix or AcceptanceKind.Refactor or AcceptanceKind.Feature))
            throw new ArgumentException($"Say what kind of work the examples are for: {AcceptanceKind.BugFix}, {AcceptanceKind.Refactor} or {AcceptanceKind.Feature}.");
        var seconds = msg.TryGetProperty("acceptanceSeconds", out var s) && s.ValueKind == System.Text.Json.JsonValueKind.Number && s.TryGetInt32(out var n) ? n : current?.Command.TimeoutSeconds ?? 300;
        if (seconds is < 1 or > 3600) throw new ArgumentException("The evaluator may take from 1 to 3600 seconds.");
        EvaluatorCommand command;
        if (line.Length > 0)
        {
            var step = EngineeringBoard.Step(line, seconds);
            command = new EvaluatorCommand(step.Executable, step.Arguments, seconds);
        }
        else command = current != null ? current.Command with { TimeoutSeconds = seconds } : throw new ArgumentException("Give the command that runs the evaluator: it is what says whether an example holds.");
        var examples = listed.Length == 0 ? [.. current?.Examples ?? []] : listed.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l =>
        {
            var at = l.IndexOf(':');
            return at < 0 ? new AcceptanceExample(l, "") : new AcceptanceExample(l[..at].Trim(), l[(at + 1)..].Trim());
        }).ToList();
        if (examples.Count == 0) throw new ArgumentException("Give at least one example, a line each: the name the evaluator reports when it doesn't hold, a colon, and what is expected.");
        if (examples.Count > MaxExamples || examples.Any(x => x.Name.Length == 0 || x.Name.Length + x.Expected.Length > MaxExample))
            throw new ArgumentException($"A run takes up to {MaxExamples} examples, each with a name and up to {MaxExample} characters.");
        if (examples.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != examples.Count) throw new ArgumentException("Two of the examples have the same name: the evaluator's message couldn't say which of them failed.");
        var paths = files.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (paths.Count > MaxFiles) throw new ArgumentException($"Up to {MaxFiles} files can be kept with the examples.");
        if (current != null && why.Length == 0) throw new ArgumentException("Say why the examples or the evaluator change: the earlier version stays, and the reason is kept with the new one.");
        if (why.Length > EngineeringBoard.MaxReason) throw new ArgumentException($"The reason can be up to {EngineeringBoard.MaxReason} characters.");
        return new AcceptanceStart(kind, command, examples, Paths: paths, Why: why.Length > 0 ? why : null);
    }
}

/// <summary>
/// Applies a run's kept examples to one commit: in a fresh copy of that commit's files, made as a go at the checks
/// makes its copy and removed afterwards, never in anybody's folder. The kept files are compared with what was
/// recorded before each use (<see cref="EvaluatorRunner"/> does that, and doesn't run them when they differ), and a
/// place that has come to lie inside a folder the work is done in is refused the same way.
/// </summary>
/// <param name="temp">The folder each copy is made in; the machine's temporary folder when null, as it is for every run. (A test gives a folder of its own, as it gives <see cref="CheckRunner"/> one.)</param>
internal sealed class BehaviourRunner(EngineeringStore store, string? temp = null)
{
    public AcceptanceStore Sets { get; } = new(store);

    /// <summary>For a test: whether a commit's files can't be read this time, as when Git fails for a moment.</summary>
    internal Func<string, bool>? Unread { get; set; }

    /// <summary>What the git commands that read a commit and write its files out are started with, made from the go's own index and folder, as <see cref="CheckRunner.Checkout"/> is for a go at the checks. Null: as it always was.</summary>
    internal Func<IReadOnlyDictionary<string, string?>, IReadOnlyDictionary<string, string?>>? Checkout { get; init; }

    /// <summary>Why the files kept for <paramref name="run"/>'s current examples are no longer what was recorded; null when they are, or the run keeps none.</summary>
    public string? Changed(EngineeringRun run) => EngineeringBehaviour.Current(run) is { } set ? Sets.Changed(run.RunId, set) : null;

    /// <summary>What applying <paramref name="set"/> to <paramref name="commit"/> came to. Never throws for what Git or the evaluator do.</summary>
    public async Task<BehaviourEvidence> ApplyAsync(EngineeringRun run, AcceptanceSet set, string commit, string role, CancellationToken ct = default)
    {
        BehaviourEvidence Not(string why, string tree = "") => new(set.Version, set.Identity, commit, tree, role, BehaviourOutcome.Broken, null, null, why, null, DateTime.UtcNow);
        var repo = run.RepoIdentity;
        var treeOf = await GitService.RunAsync(repo, ["rev-parse", "--verify", "-q", "--end-of-options", commit + "^{tree}"], environment: Checkout?.Invoke(new Dictionary<string, string?>()), ct: ct);
        if (Unread?.Invoke(commit) == true || !treeOf.Ok || treeOf.Text.Trim() is not { Length: >= 40 } tree) return Not("That commit isn't in the repository, or Git couldn't read it just then, so the examples couldn't be applied to it.");
        if (AcceptanceStore.Misplaced(Sets.FolderOf(run.RunId), [repo, .. run.Attempts.Select(a => a.Worktree).OfType<string>()]) is { } misplaced) return Not(misplaced + " It wasn't run.", tree);

        var folder = Path.Combine(temp ?? Path.GetTempPath(), "llamatree-examples-" + Guid.NewGuid().ToString("N")[..12]);
        var index = folder + ".index";
        IReadOnlyDictionary<string, string?> env = new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index, ["GIT_WORK_TREE"] = folder };
        env = Checkout?.Invoke(env) ?? env;
        // Until the commit's files are in the copy nothing was applied to its tree, and what is kept of the go has
        // none: it is then tried again like a commit Git couldn't read (EngineeringBehaviour.Unread), and is never
        // read as what the evaluator made of that tree.
        var copied = false;
        try
        {
            Directory.CreateDirectory(folder);
            // The commit's files, written out through an index of this go's own, as a go at the checks writes its copy.
            var read = await GitService.RunAsync(repo, ["read-tree", tree], environment: env, ct: ct);
            var written = read.Ok ? await GitService.RunAsync(repo, ["checkout-index", "-a", "-u"], environment: env, timeout: TimeSpan.FromMinutes(10), ct: ct) : read;
            if (!written.Ok) return Not("The commit's files couldn't be written out to apply the examples to: " + written.Error.Trim().TrimEnd('.') + ".");
            copied = true;
            return await new EvaluatorRunner(store, Sets, temp: temp).RunAsync(run.RunId, set, folder, commit, tree, role, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Not("The examples couldn't be applied: " + ex.Message, copied ? tree : "");
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                        try { File.SetAttributes(f, FileAttributes.Normal); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    Directory.Delete(folder, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            foreach (var f in new[] { index, index + ".lock" })
                try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
