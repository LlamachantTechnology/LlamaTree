using System.Text.RegularExpressions;
using LlamaTree.Git;

namespace LlamaTree.Teams.Engineering;

/// <summary>What a go at the checks that didn't pass is, before anyone is asked to mend anything. The four are never folded into one another.</summary>
internal enum FailureKind
{
    /// <summary>The checks fail on the candidate and not on the commit the run started from: the work broke something.</summary>
    NewRegression,
    /// <summary>The same failure is there on the commit the run started from (<see cref="FailureComparison"/>): no task made it.</summary>
    ExistingFailure,
    /// <summary>The checks themselves couldn't be run to an end: a tool is missing, a step ran out of time, the copy couldn't be written.</summary>
    Infrastructure,
    /// <summary>Nothing can be concluded: a failure that can't be told from the one there before, or a go that ended well and still isn't a pass.</summary>
    Inconclusive,
}

/// <summary>What a diagnosis came to.</summary>
internal enum IsolationStatus
{
    /// <summary>Nothing was searched: the failure isn't a new regression, or there is nothing to search among.</summary>
    NotAttempted,
    /// <summary>The identical tree, checked again the same way, didn't fail the same way. Both goes are kept, and nothing is attributed to any task.</summary>
    Unstable,
    /// <summary>The go again at the identical tree couldn't be run to an end, so whether the failure repeats isn't known. Nothing is attributed.</summary>
    Inconclusive,
    /// <summary>A smallest combination of tasks that shows the same failure was demonstrated.</summary>
    Isolated,
    /// <summary>The search stopped before it was through (<see cref="IsolationStop"/>). What was tried is listed, and nothing is attributed.</summary>
    NotIsolated,
}

/// <summary>Why a search ended.</summary>
internal enum IsolationStop
{
    /// <summary>It ran to its end: a failing combination was found, or every smaller one was gone through.</summary>
    Finished,
    /// <summary>The goes or combinations it was allowed ran out.</summary>
    Budget,
    /// <summary>It was cancelled.</summary>
    Cancelled,
}

/// <summary>Whether a failing combination is one task's doing or several together.</summary>
internal enum IsolationShape
{
    /// <summary>One task, with whatever it depends on.</summary>
    OneTask,
    /// <summary>Several tasks that don't depend on one another: each may pass without the others.</summary>
    Interaction,
}

/// <summary>What one combination showed about the failure that is looked for.</summary>
internal enum ProbeResult
{
    /// <summary>The same failing case or diagnostic, at the same step.</summary>
    Reproduced,
    /// <summary>The step that failed passed here.</summary>
    Passed,
    /// <summary>Neither: see <see cref="ProbeWhy"/>. Never counted for or against any task.</summary>
    Inconclusive,
}

/// <summary>Why a combination showed nothing.</summary>
internal enum ProbeWhy
{
    None,
    /// <summary>Its commits change the same lines and couldn't be put together.</summary>
    Conflict,
    /// <summary>What was combined holds the work of a task that isn't in the combination: a commit built on another's without saying so.</summary>
    Invalid,
    /// <summary>Git couldn't combine them for another reason.</summary>
    CombineFailed,
    /// <summary>The checks couldn't be run to an end on it.</summary>
    Infrastructure,
    /// <summary>It fails, but not the failure looked for: at an earlier step, or naming other tests or errors.</summary>
    OtherFailure,
    /// <summary>It shows some of the failing cases looked for and not all of them.</summary>
    PartOfIt,
    /// <summary>It fails at the same step, and what is kept of the two doesn't allow them to be compared.</summary>
    NotComparable,
}

/// <summary>
/// A failure as it is recognised from one go to the next: by the tests that failed where a report names them, else by
/// the errors and failed tests the step printed, else by the step and what it said going wrong. Nothing in it is the
/// folder of the go or how long it took.
/// </summary>
/// <param name="Step">The step that failed, counted from 0.</param>
/// <param name="Tests">The failing tests by identity (<see cref="TestCase.Line"/>), in order; empty when no report names them.</param>
/// <param name="Named">What the step's output names as failing (<see cref="FailureComparison.Failures"/>); empty when nothing of a known kind.</param>
/// <param name="Message">What it printed that looks like trouble, times and the like left out; all it printed when nothing does.</param>
/// <param name="Whole">Whether everything the step printed was kept. When not, <paramref name="Message"/> isn't compared.</param>
/// <param name="Words">The failing case for a person.</param>
internal sealed record FailureSignature(int Step, string Command, int? ExitCode, IReadOnlyList<string> Tests, IReadOnlyList<string> Named, IReadOnlyList<string> Message,
    bool Whole = true, string Words = "");

/// <summary>One go at the checks as the search sees it.</summary>
/// <param name="Outcome">A <see cref="CheckOutcome"/>.</param>
/// <param name="Failure">For a go that failed: what failed. Null otherwise, and when nothing says which step did.</param>
/// <param name="Evidence">The whole go as <see cref="CheckRunner"/> gave it, with its log kept; null from a stand-in.</param>
internal sealed record CheckGo(string Outcome, FailureSignature? Failure = null, string? Note = null, EngineeringEvidence? Evidence = null);

/// <summary>A task as the search sees it: the commit holding its result, and the tasks it can't be tried without.</summary>
internal sealed record IsolationTask(string Id, string Title, string Commit, IReadOnlyList<string> DependsOn);

/// <summary>How much a diagnosis may do.</summary>
/// <param name="MaxGoes">The most goes at the checks, the go again at the identical tree included.</param>
/// <param name="Rerun">Whether the identical tree is checked once more first. Without it, the failure is taken as it stands.</param>
/// <param name="MaxCombinations">The most combinations put together, those that showed nothing included.</param>
internal sealed record IsolationBudget(int MaxGoes = 8, bool Rerun = true, int MaxCombinations = 64);

/// <summary>The commit that holds a combination, or why there isn't one.</summary>
internal sealed record Combined(string? Commit, ProbeWhy Why = ProbeWhy.None, string? Note = null);

/// <summary>Puts the commits of <paramref name="tasks"/> together as one commit, touching nobody's folder.</summary>
internal delegate Task<Combined> CombineTasks(IReadOnlyList<IsolationTask> tasks, CancellationToken ct);

/// <summary>Runs the same checks, the same way and holding the same shared resources, on <paramref name="commit"/>.</summary>
internal delegate Task<CheckGo> CheckCommit(string commit, CancellationToken ct);

/// <summary>
/// What a diagnosis does outside itself. The search only decides what to combine and what each go shows, so it can be
/// tried with stand-ins; <see cref="FailureIsolation.Real"/> gives the ones that use Git and <see cref="CheckRunner"/>.
/// </summary>
/// <param name="Files">The files that differ between the commit the run started from and a commit; null: not listed.</param>
/// <param name="Keep">Keeps the commit of a reproduction from Git's cleanup and gives the ref's name; null when it couldn't, or isn't done.</param>
internal sealed record IsolationSteps(CombineTasks Combine, CheckCommit Check, Func<string, Task<IReadOnlyList<string>>>? Files = null, Func<string, Task<string?>>? Keep = null);

/// <summary>What is to be diagnosed.</summary>
/// <param name="Tasks">The original tasks whose commits made the candidate.</param>
/// <param name="Candidate">The commit that failed: every task together.</param>
/// <param name="Original">The go that failed.</param>
/// <param name="Kind">What that failure is (<see cref="FailureIsolation.KindOf"/>).</param>
/// <param name="Check">The checks in words (the profile's id and version), for the report.</param>
internal sealed record IsolationRequest(IReadOnlyList<IsolationTask> Tasks, string Candidate, CheckGo Original, FailureKind Kind, IsolationBudget Budget, string Check = "");

/// <summary>One combination that was tried.</summary>
/// <param name="Commit">The commit that held it; null when it couldn't be put together.</param>
/// <param name="Go">The go at the checks on it; null when none was made.</param>
internal sealed record IsolationProbe(IReadOnlyList<string> TaskIds, string? Commit, ProbeResult Result, ProbeWhy Why, string Note, CheckGo? Go = null);

/// <summary>How to see the failure again.</summary>
/// <param name="Commit">The commit that holds the combination.</param>
/// <param name="Commits">The tasks' commits that were combined into it, in order.</param>
/// <param name="Check">The checks that were run on it.</param>
/// <param name="Failure">The failing case.</param>
/// <param name="KeptAs">The ref that keeps <paramref name="Commit"/> from Git's cleanup; null when it isn't kept.</param>
internal sealed record Reproduction(string Commit, IReadOnlyList<string> Commits, string Check, FailureSignature Failure, string? KeptAs);

/// <summary>
/// What a diagnosis found. It says who is to mend what and what is left alone; it never says a result is good.
/// </summary>
internal sealed record IsolationReport
{
    public required FailureKind Kind { get; init; }
    public required IsolationStatus Status { get; init; }
    public IsolationStop Stop { get; init; } = IsolationStop.Finished;
    /// <summary>The go that failed.</summary>
    public required CheckGo Original { get; init; }
    /// <summary>The go again at the identical tree; null when none was made. Kept beside <see cref="Original"/> whatever it showed.</summary>
    public CheckGo? Rerun { get; init; }
    /// <summary>Goes at the checks this diagnosis made.</summary>
    public int Goes { get; init; }
    /// <summary>Every combination that was tried, in the order tried, with what each showed.</summary>
    public IReadOnlyList<IsolationProbe> Tried { get; init; } = [];
    /// <summary>The smallest failing combination that was demonstrated; empty unless <see cref="IsolationStatus.Isolated"/>.</summary>
    public IReadOnlyList<IsolationTask> Combination { get; init; } = [];
    /// <summary>Those of <see cref="Combination"/> that no other member depends on: one for a single task's failure, several for an interaction.</summary>
    public IReadOnlyList<string> Heads { get; init; } = [];
    public IsolationShape? Shape { get; init; }
    /// <summary>Whether every smaller combination that the dependencies allow was tried and passed. False when one of them showed nothing: a smaller cause isn't ruled out.</summary>
    public bool SmallerAllPassed { get; init; }
    public Reproduction? Reproduction { get; init; }
    /// <summary>The files the combination changed from the commit the run started from; empty when not listed.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];
    /// <summary>The tasks whose owners are to mend it: the members of <see cref="Combination"/>. Empty unless isolated.</summary>
    public IReadOnlyList<string> Concerns { get; init; } = [];
    /// <summary>The tasks the failure shows without, whose work is kept as it is. Empty unless isolated: a search that didn't finish clears nobody.</summary>
    public IReadOnlyList<string> NotConcerned { get; init; } = [];
    /// <summary>What was found, in a sentence or two.</summary>
    public string Note { get; init; } = "";

    /// <summary>The combinations that showed nothing: neither for nor against the tasks in them.</summary>
    public IReadOnlyList<IsolationProbe> Unsettled => [.. Tried.Where(p => p.Result == ProbeResult.Inconclusive)];

    /// <summary>
    /// Always false. Every go a diagnosis makes is on part of the work, or is a second look at a tree that already
    /// failed: none of them is the acceptance of anything. After a repair, all the required checks and reviews are run
    /// afresh on the final repaired result, within the run's repair cap (<see cref="EngineeringLimits.FixRounds"/>),
    /// and only those say whether it is verified. No go from here is added to a run's evidence.
    /// </summary>
    public bool IsFinalAcceptance => false;

    /// <summary>What must happen after a repair, in words to pass on with it.</summary>
    public const string AfterRepair = "This is a diagnosis, not an acceptance. Once it is mended, all the required checks and reviews are run again on the final result, and only they say whether it passes.";
}

/// <summary>
/// Finds which tasks a failed check belongs to. It first says what the failure is (<see cref="KindOf"/>); a new
/// regression may be checked once more on the identical tree, and when it fails the same way again, combinations of
/// the original tasks' commits are tried, smallest first and only those the dependencies allow, until one shows the
/// same failure. That combination is what its owners are sent to mend; the tasks it shows without are left as they are.
/// </summary>
/// <remarks>
/// It errs towards saying nothing. A combination that conflicts, that can't be told apart from another task's work, or
/// that fails some other way counts neither for nor against anyone. Two goes at one tree that disagree end it with
/// nothing attributed. And nothing here accepts a result (<see cref="IsolationReport.IsFinalAcceptance"/>).
/// </remarks>
internal static partial class FailureIsolation
{
    // ---------------------------------------------------------------- what a failure is

    /// <summary>
    /// What a go that didn't pass is, from the evidence <see cref="CheckRunner"/> left (which has already compared a
    /// failure with the starting commit, by <see cref="FailureComparison"/>). Null for a go that passed.
    /// </summary>
    public static FailureKind? KindOf(EngineeringEvidence e) => e.Outcome switch
    {
        CheckOutcome.Passed => null,
        CheckOutcome.Failed => FailureKind.NewRegression,
        CheckOutcome.ExistingFailure => FailureKind.ExistingFailure,
        // Never got to a step (the commit's files couldn't be written out), or a step didn't run to its end (not installed, out of time).
        CheckOutcome.Incomplete when e.Steps is not { Count: > 0 } || e.Steps.Any(s => !s.Ran) => FailureKind.Infrastructure,
        _ => FailureKind.Inconclusive,
    };

    [GeneratedRegex(@"[^\s\[\]()""'<>|=]*llamatree-check-[0-9a-f]{12}")]
    private static partial Regex CopyFolder();

    /// <summary>
    /// What step <paramref name="step"/> printed, from the log of a go as <see cref="CheckRunner"/> writes it: after
    /// the step's own "$ command" line, up to how it ended. Only the go at the candidate is read, not the same checks
    /// on the commit it was compared with. The folder of the go, another one each time, is left out. Null when the
    /// log doesn't hold that step.
    /// </summary>
    internal static string? StepOutput(string? log, CheckProfile profile, int step)
    {
        if (log == null || step < 0 || step >= profile.Steps.Count) return null;
        if (log.IndexOf("\n==== The same checks on ", StringComparison.Ordinal) is >= 0 and var other) log = log[..other];
        var at = 0;
        for (var i = 0; i <= step; i++)
        {
            var header = $"\n$ {profile.Steps[i].Executable} {string.Join(' ', profile.Steps[i].Arguments)}\n";
            var found = log.IndexOf(header, at, StringComparison.Ordinal);
            if (found < 0) return null;
            at = found + header.Length;
        }
        var end = step + 1 < profile.Steps.Count ? log.IndexOf($"\n$ {profile.Steps[step + 1].Executable} ", at, StringComparison.Ordinal) : -1;
        var said = end < 0 ? log[at..] : log[at..end];
        if (said.LastIndexOf("\n[exit code ", StringComparison.Ordinal) is >= 0 and var ended) said = said[..ended];
        return CopyFolder().Replace(said, ".");
    }

    /// <summary>
    /// A go as the search compares it: its outcome, and for one that failed, the failing case. <paramref name="read"/>
    /// reads an artifact kept for the run (the go's log, a step's tests by name).
    /// </summary>
    public static CheckGo GoOf(EngineeringEvidence e, CheckProfile profile, Func<string, string?> read)
    {
        if (e.Outcome is not (CheckOutcome.Failed or CheckOutcome.ExistingFailure or CheckOutcome.UnclassifiedFailure)
            || e.Steps?.FirstOrDefault(s => s.Outcome == StepOutcome.Failed) is not { } failed)
            return new CheckGo(e.Outcome, null, e.Note, e);
        var tests = failed.NamesRef != null && read(failed.NamesRef) is { } kept ? TestCount.Parse(kept).Failed.Keys.OrderBy(t => t.Line, StringComparer.Ordinal).ToList() : [];
        var said = StepOutput(e.LogRef != null ? read(e.LogRef) : null, profile, failed.Step);
        var named = FailureComparison.Failures(said);
        IReadOnlyList<string> message = said == null ? [] : FailureComparison.Unexplained(said, "") is { Count: > 0 } trouble ? trouble
            : [.. said.Split('\n').Select(FailureComparison.Normal).Where(l => l.Length > 0).Take(200)];
        var words = tests.Count > 0 ? string.Join(", ", tests.Take(5).Select(t => t.Display)) + (tests.Count > 5 ? $", and {tests.Count - 5} more" : "")
            : named.Count > 0 ? string.Join("; ", named.Take(5)) + (named.Count > 5 ? $"; and {named.Count - 5} more" : "")
            : $"\"{failed.Command}\" failed (exit code {failed.ExitCode})" + (message.Count > 0 ? $": {message[0]}" : "");
        return new CheckGo(e.Outcome, new FailureSignature(failed.Step, failed.Command, failed.ExitCode, [.. tests.Select(t => t.Line)], named, message,
            said != null && !failed.Truncated && !failed.Clipped, words), e.Note, e);
    }

    /// <summary>
    /// What <paramref name="go"/> shows about the failure <paramref name="looked"/>: the same failing case, the step
    /// passing, or nothing. It is the same failure only at the same step and by the strongest name both have: every
    /// failing test, by identity; else everything the output names as failing; else the same ending and the same
    /// words of trouble. A failure of another kind is no evidence either way.
    /// </summary>
    public static (ProbeResult Result, ProbeWhy Why, string Note) Compare(FailureSignature looked, CheckGo go)
    {
        if (go.Outcome == CheckOutcome.Passed) return (ProbeResult.Passed, ProbeWhy.None, "The checks pass.");
        if (go.Outcome is not (CheckOutcome.Failed or CheckOutcome.ExistingFailure or CheckOutcome.UnclassifiedFailure))
            return (ProbeResult.Inconclusive, ProbeWhy.Infrastructure, "The checks couldn't be run to a result: " + (go.Note ?? go.Outcome));
        if (go.Failure is not { } now) return (ProbeResult.Inconclusive, ProbeWhy.NotComparable, "The checks fail, and nothing kept says which step failed.");
        if (now.Step < looked.Step) return (ProbeResult.Inconclusive, ProbeWhy.OtherFailure, $"It fails earlier, before the step in question is reached: {now.Words}");
        // The checks stop at the first step that fails, so one failing later ran the step in question to a good end.
        if (now.Step > looked.Step) return (ProbeResult.Passed, ProbeWhy.None, $"The step in question passes; a later one fails, which is another matter: {now.Words}");

        (ProbeResult, ProbeWhy, string) By(IReadOnlyList<string> was, IReadOnlyList<string> here)
        {
            var again = was.Count(here.Contains);
            return again == was.Count ? (ProbeResult.Reproduced, ProbeWhy.None, $"The same failure: {now.Words}")
                : again > 0 ? (ProbeResult.Inconclusive, ProbeWhy.PartOfIt, $"{again} of the {was.Count} failing cases show here, not all: {now.Words}")
                : (ProbeResult.Inconclusive, ProbeWhy.OtherFailure, $"The same step fails another way: {now.Words}");
        }
        if (looked.Tests.Count > 0 && now.Tests.Count > 0) return By(looked.Tests, now.Tests);
        if (looked.Tests.Count == 0 && now.Tests.Count == 0 && looked.Named.Count > 0 && now.Named.Count > 0) return By(looked.Named, now.Named);
        if (looked.Tests.Count > 0 || now.Tests.Count > 0 || looked.Named.Count > 0 || now.Named.Count > 0)
            return (ProbeResult.Inconclusive, ProbeWhy.OtherFailure, $"The same step fails, and not by a failure of the same kind: {now.Words}");
        if (!looked.Whole || !now.Whole || looked.Message.Count == 0 || now.Message.Count == 0)
            return (ProbeResult.Inconclusive, ProbeWhy.NotComparable, "The same step fails, and not all it printed was kept, so the two can't be compared.");
        return looked.ExitCode == now.ExitCode && looked.Message.SequenceEqual(now.Message) ? (ProbeResult.Reproduced, ProbeWhy.None, $"The same failure: {now.Words}")
            : (ProbeResult.Inconclusive, ProbeWhy.OtherFailure, $"The same step fails, saying something else: {now.Words}");
    }

    // ---------------------------------------------------------------- which combinations

    /// <summary>For each task, every task it can't be tried without: what it depends on, and what those depend on. Names of tasks that aren't among them are passed over.</summary>
    internal static Dictionary<string, HashSet<string>> Needs(IReadOnlyList<IsolationTask> tasks)
    {
        var by = tasks.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var needs = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var t in tasks)
        {
            var (all, left) = (new HashSet<string>(StringComparer.Ordinal), new Stack<string>(t.DependsOn));
            while (left.TryPop(out var id))
                if (id != t.Id && by.TryGetValue(id, out var on) && all.Add(id))
                    foreach (var further in on.DependsOn) left.Push(further);
            needs[t.Id] = all;
        }
        return needs;
    }

    /// <summary>
    /// The combinations of <paramref name="tasks"/> worth trying, smallest first: every one that holds, for each of its
    /// members, all that member depends on, and that isn't all of them (that one already failed). A task is never
    /// given without what it was built on. Made as they are asked for, so a search that stops early costs no more.
    /// </summary>
    public static IEnumerable<IReadOnlyList<IsolationTask>> Subsets(IReadOnlyList<IsolationTask> tasks)
    {
        var needs = Needs(tasks);
        // What a task depends on comes before it, so that leaving one out rules out all that need it at once.
        var order = new List<IsolationTask>();
        var left = tasks.ToList();
        while (left.Count > 0)
        {
            var next = left.FirstOrDefault(t => needs[t.Id].All(n => order.Any(o => o.Id == n))) ?? left[0];   // tasks that depend on each other in a ring: only ever together
            order.Add(next);
            left.Remove(next);
        }
        var at = order.Select((t, i) => (t.Id, i)).ToDictionary(p => p.Id, p => p.i, StringComparer.Ordinal);
        var need = order.Select(t => needs[t.Id].Select(n => at[n]).ToArray()).ToArray();
        var picked = new bool[order.Count];

        IEnumerable<IReadOnlyList<IsolationTask>> Of(int from, int more)
        {
            if (more == 0)
            {
                if (Enumerable.Range(0, order.Count).Where(i => picked[i]).All(i => need[i].All(n => picked[n])))
                    yield return [.. order.Where((_, i) => picked[i])];
                yield break;
            }
            if (order.Count - from < more) yield break;
            // With this one, unless something it needs was already left out; then without it.
            if (need[from].All(n => n > from || picked[n]))
            {
                picked[from] = true;
                foreach (var found in Of(from + 1, more - 1)) yield return found;
                picked[from] = false;
            }
            foreach (var found in Of(from + 1, more)) yield return found;
        }

        for (var size = 1; size < order.Count; size++)
            foreach (var found in Of(0, size)) yield return found;
    }

    // ---------------------------------------------------------------- the search

    /// <summary>
    /// Diagnoses the failure in <paramref name="request"/> with <paramref name="steps"/>, within its budget. Never
    /// throws for being cancelled: it stops and reports what was tried. See <see cref="IsolationReport"/> for what
    /// each ending means; none of them accepts anything.
    /// </summary>
    public static async Task<IsolationReport> DiagnoseAsync(IsolationRequest request, IsolationSteps steps, CancellationToken ct = default)
    {
        var (budget, tasks) = (request.Budget, request.Tasks);
        var tried = new List<IsolationProbe>();
        var (goes, combinations) = (0, 0);
        CheckGo? rerun = null;
        IsolationReport Report(IsolationStatus status, string note, IsolationStop stop = IsolationStop.Finished) =>
            new() { Kind = request.Kind, Status = status, Stop = stop, Original = request.Original, Rerun = rerun, Goes = goes, Tried = tried, Note = note };

        if (request.Kind != FailureKind.NewRegression)
            return Report(IsolationStatus.NotAttempted, request.Kind switch
            {
                FailureKind.ExistingFailure => "The failure was there on the commit the run started from, so no task made it and none is asked to mend it.",
                FailureKind.Infrastructure => "The checks couldn't be run to an end, which says nothing about the work: " + (request.Original.Note ?? "no reason was kept."),
                _ => "What the checks came to doesn't show a failure the work made, so there is nothing to look for among the tasks: " + (request.Original.Note ?? "no reason was kept."),
            });
        if (request.Original.Failure is not { } looked) return Report(IsolationStatus.NotAttempted, "Nothing kept of the failed go says which step failed, so there is no failure to look for.");
        if (tasks.Count == 0) return Report(IsolationStatus.NotAttempted, "No task's commit went into the candidate, so there is nothing to look among.");

        (IReadOnlyList<IsolationTask> Tasks, string Commit, FailureSignature Failure)? found = null;
        var stop = IsolationStop.Finished;
        try
        {
            // Once more on the very same tree, the same way: a failure that doesn't repeat isn't any task's until it does.
            if (budget.Rerun)
            {
                ct.ThrowIfCancellationRequested();
                if (goes >= budget.MaxGoes) return Report(IsolationStatus.NotIsolated, "The budget allows no go at the checks, so nothing was tried.", IsolationStop.Budget);
                rerun = await steps.Check(request.Candidate, ct);
                goes++;
                var (again, why, said) = Compare(looked, rerun);
                if (again != ProbeResult.Reproduced)
                    return why is ProbeWhy.Infrastructure or ProbeWhy.NotComparable
                        ? Report(IsolationStatus.Inconclusive, "Whether the failure repeats isn't known: checked again on the identical tree, " + char.ToLowerInvariant(said[0]) + said[1..] + " Nothing is attributed to any task.")
                        : Report(IsolationStatus.Unstable, $"Unstable: the identical tree, checked again the same way, didn't fail the same way ({said.TrimEnd('.')}). Both goes are kept, and nothing is attributed to any task.");
            }

            foreach (var subset in Subsets(tasks))
            {
                ct.ThrowIfCancellationRequested();
                if (goes >= budget.MaxGoes || combinations >= budget.MaxCombinations) { stop = IsolationStop.Budget; break; }
                combinations++;
                var ids = subset.Select(t => t.Id).ToList();
                var made = await steps.Combine(subset, ct);
                if (made.Commit is not { } commit)
                {
                    tried.Add(new IsolationProbe(ids, null, ProbeResult.Inconclusive, made.Why == ProbeWhy.None ? ProbeWhy.CombineFailed : made.Why, made.Note ?? "The commits couldn't be combined."));
                    continue;
                }
                var go = await steps.Check(commit, ct);
                goes++;
                var (result, why, note) = Compare(looked, go);
                tried.Add(new IsolationProbe(ids, commit, result, why, note, go));
                if (result != ProbeResult.Reproduced) continue;
                found = (subset, commit, go.Failure!);
                break;
            }
        }
        catch (OperationCanceledException) { stop = IsolationStop.Cancelled; }

        string Tried() => tried.Count == 0 ? "No combination was tried." : $"Tried: {string.Join("; ", tried.Select(p => $"{string.Join(" + ", p.TaskIds)}: {Words(p)}"))}.";
        if (found == null && stop != IsolationStop.Finished)
            return Report(IsolationStatus.NotIsolated, (stop == IsolationStop.Cancelled ? "The search was cancelled before it was through. " : "Not isolated within the budget. ") + Tried() + " Nothing is attributed to any task.", stop);

        // Nothing smaller shows it: the smallest combination demonstrated is the whole, which failed to begin with.
        var (members, at, failure) = found ?? (tasks, request.Candidate, looked);
        var needs = Needs(members);
        var heads = members.Where(t => !members.Any(o => needs[o.Id].Contains(t.Id))).Select(t => t.Id).ToList();
        var shape = heads.Count <= 1 ? IsolationShape.OneTask : IsolationShape.Interaction;
        var unsettled = tried.Where(p => p.Result == ProbeResult.Inconclusive && p.TaskIds.Count < members.Count).ToList();
        IReadOnlyList<string> files = [];
        string? keptAs = null;
        try { if (steps.Files != null) files = await steps.Files(at); } catch (OperationCanceledException) { }
        try { if (steps.Keep != null) keptAs = await steps.Keep(at); } catch (OperationCanceledException) { }
        var names = string.Join(" + ", members.Select(t => t.Id));
        var rest = tasks.Where(t => !members.Contains(t)).Select(t => t.Id).ToList();
        return Report(IsolationStatus.Isolated,
            (shape == IsolationShape.OneTask
                ? members.Count == 1 ? $"One task shows the failure by itself: {names}." : $"{heads[0]} shows the failure, with what it depends on ({names})."
                : $"An interaction: {names} together show the failure" + (unsettled.Count == 0 ? ", and no smaller combination of them does." : "."))
            + $" The failing case: {failure.Words}."
            + (unsettled.Count > 0 ? $" {unsettled.Count} smaller combination{(unsettled.Count == 1 ? "" : "s")} showed nothing either way ({string.Join("; ", unsettled.Select(p => string.Join(" + ", p.TaskIds)))}), so a smaller cause isn't ruled out." : "")
            + (rest.Count > 0 ? $" It shows without {string.Join(", ", rest)}: {(rest.Count == 1 ? "that work is" : "their work is")} kept as it is." : "")
            + " " + IsolationReport.AfterRepair, stop) with
        {
            Combination = members, Heads = heads, Shape = shape, SmallerAllPassed = unsettled.Count == 0, Files = files,
            Reproduction = new Reproduction(at, [.. members.Select(t => t.Commit)], request.Check, failure, keptAs),
            Concerns = [.. members.Select(t => t.Id)], NotConcerned = rest,
        };
    }

    private static string Words(IsolationProbe p) => p.Result switch
    {
        ProbeResult.Reproduced => "the same failure",
        ProbeResult.Passed => "passes",
        _ => "nothing shown (" + p.Why switch
        {
            ProbeWhy.Conflict => "the commits conflict", ProbeWhy.Invalid => "it can't be had without another task's work", ProbeWhy.CombineFailed => "it couldn't be combined",
            ProbeWhy.Infrastructure => "the checks couldn't be run", ProbeWhy.PartOfIt => "part of the failure only", ProbeWhy.NotComparable => "the failures can't be compared", _ => "another failure",
        } + ")",
    };

    // ---------------------------------------------------------------- with Git and the checks themselves

    /// <summary>
    /// The tasks of <paramref name="run"/> a failed candidate is searched among: each accepted task that changed files
    /// and has a commit, with every such task it depends on, directly or through tasks that changed none. A task that
    /// mended an earlier candidate was built on all of it, so it depends on every task before it.
    /// </summary>
    public static IReadOnlyList<IsolationTask> TasksOf(EngineeringRun run)
    {
        var writes = run.Tasks.Where(t => t.Kind is TaskKind.Implementation or TaskKind.Fix && t.Status == WorkStatus.Accepted && t.OutputCommit != null).ToList();
        var all = Needs([.. run.Tasks.Select(t => new IsolationTask(t.Id, t.Title, t.OutputCommit ?? "", t.DependsOn))]);
        return [.. writes.Select((t, i) => new IsolationTask(t.Id, t.Title, t.OutputCommit!,
            [.. writes.Where((o, j) => o != t && (all[t.Id].Contains(o.Id) || (t.Kind == TaskKind.Fix && j < i))).Select(o => o.Id)]))];
    }

    /// <summary>
    /// The steps as they are really done for <paramref name="run"/>: commits combined in Git's object store
    /// (<see cref="CandidateBuilder.CombineAsync"/>), and <paramref name="profile"/> run by <paramref name="runner"/>
    /// exactly as for a candidate, which holds the profile's shared resources (<see cref="CheckLeases"/>) for each go.
    /// No go is compared with the starting commit again, and none is added to the run's evidence.
    /// </summary>
    /// <param name="all">Every task searched among: a combination that turns out to hold the work of one it leaves out shows nothing.</param>
    /// <param name="keepAs">The name the reproduction's commit is kept under for the run (<see cref="CandidateBuilder.RetainAsync"/>); null: not kept.</param>
    public static IsolationSteps Real(CheckRunner runner, EngineeringRun run, CheckProfile profile, IReadOnlyList<IsolationTask> all, string? keepAs = null)
    {
        var repo = run.RepoIdentity;
        async Task<bool?> Inside(string commit, string of, CancellationToken ct) =>
            (await GitService.RunAsync(repo, ["merge-base", "--is-ancestor", commit, of], ct: ct)).ExitCode switch { 0 => true, 1 => false, _ => null };

        async Task<Combined> Combine(IReadOnlyList<IsolationTask> tasks, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var made = await CandidateBuilder.CombineAsync(repo, [.. tasks.Select(t => t.Commit)]);
            if (made.Status == CombineStatus.Conflict)
                return new Combined(null, ProbeWhy.Conflict, $"The commits change the same lines and couldn't be combined ({string.Join(", ", made.Conflicts.Take(5))}{(made.Conflicts.Count > 5 ? "…" : "")}).");
            if (made.Status != CombineStatus.Clean || made.Commit is not { } commit) return new Combined(null, ProbeWhy.CombineFailed, made.Error ?? "Git couldn't combine the commits.");
            // A commit built on another task's without the plan saying so brings that task's work with it: not this combination.
            foreach (var other in all.Where(o => !tasks.Any(t => t.Id == o.Id)))
            {
                if (await Inside(other.Commit, run.BaseCommit, ct) == true) continue;   // a task that changed nothing
                if (await Inside(other.Commit, commit, ct) is not false)
                    return new Combined(null, ProbeWhy.Invalid, $"What was combined holds the work of {other.Id} as well, which isn't in this combination: one of its commits was built on that task's.");
            }
            return new Combined(commit);
        }

        async Task<CheckGo> Check(string commit, CancellationToken ct) =>
            GoOf(await runner.RunAsync(repo, run, profile, commit, null, ct), profile, id => runner.Store.ReadArtifact(run.RunId, id));

        async Task<IReadOnlyList<string>> Files(string commit)
        {
            var diff = await GitService.RunAsync(repo, ["diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--name-only", "-z", run.BaseCommit, commit, "--"], maxOutputBytes: 4 << 20);
            return diff.Ok ? diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
        }

        async Task<string?> Keep(string commit)
        {
            if (keepAs == null) return null;
            var held = await CandidateBuilder.RetainedAsync(repo, run.RunId, keepAs);
            return held == commit || await CandidateBuilder.RetainAsync(repo, run.RunId, keepAs, commit, held) == null ? CandidateBuilder.RefOf(run.RunId, keepAs) : null;
        }

        return new IsolationSteps(Combine, Check, Files, Keep);
    }

    /// <summary>
    /// Diagnoses <paramref name="failed"/>, a go at <paramref name="profile"/> on the run's candidate that didn't
    /// pass, among the run's own tasks, really (<see cref="Real"/>). The reproduction's commit is kept for the run
    /// under "isolated-" and the evidence's id.
    /// </summary>
    public static Task<IsolationReport> DiagnoseAsync(CheckRunner runner, EngineeringRun run, CheckProfile profile, EngineeringEvidence failed, IsolationBudget budget, CancellationToken ct = default)
    {
        var tasks = TasksOf(run);
        var original = GoOf(failed, profile, id => runner.Store.ReadArtifact(run.RunId, id));
        return DiagnoseAsync(new IsolationRequest(tasks, failed.CandidateCommit, original, KindOf(failed) ?? FailureKind.Inconclusive, budget, $"{profile.Id} (version {profile.Version})"),
            Real(runner, run, profile, tasks, "isolated-" + failed.EvidenceId), ct);
    }
}
