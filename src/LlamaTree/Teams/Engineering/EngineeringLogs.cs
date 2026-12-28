using System.Text.RegularExpressions;

namespace LlamaTree.Teams.Engineering;

/// <summary>One thing a run's checks printed that is kept and may be read: its reference, what kind of go it is from, and what it is in words.</summary>
/// <param name="Ref">The artifact it is kept under.</param>
/// <param name="Kind">One of <see cref="EngineeringLogs"/>'s kinds.</param>
/// <param name="What">What it is, for the person: which checks, on which commit, with which file broken.</param>
internal sealed record RunLog(string Ref, string Kind, string What);

/// <summary>A piece of a log, as it is read.</summary>
/// <param name="Log">Which log it is a piece of.</param>
/// <param name="State"><see cref="EngineeringLogs.Kept"/>, or <see cref="EngineeringLogs.Expired"/> when the run names it and it is no longer on disk.</param>
/// <param name="Text">The piece; empty for a log that is gone.</param>
/// <param name="Next">Where the next piece starts; null at the end.</param>
/// <param name="Characters">How long the whole log is, as it is kept.</param>
/// <param name="Note">What must be said with it, in words: that it is gone, or that it was cut short when it was kept. Null when it is whole.</param>
/// <param name="Cut">Whether it was cut short when it was kept: its end is not the end of what was printed.</param>
internal sealed record LogPage(RunLog Log, string State, string Text, int? Next, int Characters, string? Note, bool Cut);

/// <summary>
/// The one place that says which of a run's artifacts are logs of its checks, and reads them a piece at a time. A
/// reference is looked up in the run it is asked of and nowhere else: what another run keeps, what this run keeps
/// that isn't a check's output (a list of tests by name, anything it never showed), and anything that isn't a
/// reference at all are all the same here, not a log of this run. A log is only ever read by its own reference: one
/// that is gone is said to be gone, and no other go's output is given in its place.
/// </summary>
internal static partial class EngineeringLogs
{
    /// <summary>The checks tried on the commit the run started from, and those with a file broken on purpose there.</summary>
    public const string Preflight = "preflight", PreflightProbe = "preflightProbe";
    /// <summary>A go at the checks on the run's result (a candidate), and those with a file broken on purpose in a copy of it.</summary>
    public const string Result = "result", ResultProbe = "resultProbe";
    /// <summary>A go at the checks on what would land on a branch that moved, and those with a file broken on purpose in a copy of it.</summary>
    public const string Landing = "landing", LandingProbe = "landingProbe";
    /// <summary>What the evaluator of the person's kept examples printed when they were applied to a commit.</summary>
    public const string Examples = "examples";
    /// <summary>What the checks printed on a go made to look for the tasks a failure comes from: the same tree again, or some tasks' commits combined. Never a result.</summary>
    public const string Diagnosis = "diagnosis";

    public const string Kept = "kept", Expired = "expired", Missing = "missing", CutShort = "cut";

    /// <summary>How much of a log the window is sent at a time, in characters. The lead's tool reads smaller pieces (<see cref="Panels.EngineeringTools.PageSize"/>).</summary>
    public const int DesktopPage = 60_000;

    private static string Short(string commit) => commit[..Math.Min(10, commit.Length)];

    /// <summary>
    /// Every time a file was broken on purpose for <paramref name="e"/>, oldest first. For a run kept before each try
    /// was noted, the one that is known, made from <see cref="EngineeringEvidence.Broke"/> and its output: when two
    /// files were tried then, only the second's output was kept, and the one entry says so.
    /// </summary>
    public static IReadOnlyList<EngineeringProbe> Probes(EngineeringEvidence e) => e.Probes ?? Earlier(e.Broke, e.BrokenLogRef, e.CandidateCommit, e.NoticedSteps, e.NoticedBeforeTests == true);

    /// <summary>As for evidence, for the checks tried on the commit the run started from.</summary>
    /// <remarks>
    /// A run kept before each step was noted has only whether the checks as a whole noticed (<see cref="PreflightCheck.Noticed"/>):
    /// the try is told from that, as the row beside it is (<see cref="EngineeringBoard.Preflight"/>).
    /// </remarks>
    public static IReadOnlyList<EngineeringProbe> Probes(PreflightCheck p, string baseCommit) => p.Probes ?? Earlier(p.Broke, p.BrokenLogRef, baseCommit, p.NoticedSteps, false, p.Noticed);

    /// <param name="whole">Whether the checks as a whole stopped passing, where that was kept: what the try came to when no step says.</param>
    private static IReadOnlyList<EngineeringProbe> Earlier(string? broke, string? log, string commit, List<bool?>? noticed, bool beforeTests, bool? whole = null) => broke == null ? []
        :
        [
            new EngineeringProbe
            {
                Id = "", Number = 1, File = broke, Commit = commit, LogRef = log, BeforeTests = beforeTests,
                // What the go came to wasn't kept: only whether any step noticed, or, before that was kept, whether the checks as a whole did.
                Outcome = noticed?.Any(n => n == true) == true ? CheckOutcome.Failed : noticed?.Any(n => n == false) == true ? CheckOutcome.Passed
                    : whole switch { true => CheckOutcome.Failed, false => CheckOutcome.Passed, null => CheckOutcome.Incomplete },
                Note = broke.Contains(", then ", StringComparison.Ordinal) ? "Two files were tried, and an earlier LlamaTree kept only what the checks printed for the second." : null,
                Steps = [.. (noticed ?? []).Select((n, i) => new ProbeStep { Step = i, Noticed = n })],
            },
        ];

    /// <summary>What a try came to, in a line for the person: which file, what the checks did, and which steps noticed.</summary>
    public static string ProbeText(EngineeringProbe p, int of)
    {
        var came = p.Outcome switch
        {
            CheckOutcome.Passed => "the checks went on passing",
            CheckOutcome.Failed or CheckOutcome.ExistingFailure or CheckOutcome.UnclassifiedFailure => "the checks failed",
            _ => "the checks couldn't say",
        };
        var noticed = p.Steps.Where(s => s.Noticed == true && s.Command.Length > 0).Select(s => $"`{s.Command}`").ToList();
        var deaf = p.Steps.Where(s => s.Noticed == false && s.Command.Length > 0).Select(s => $"`{s.Command}`").ToList();
        return $"Try {p.Number}{(of > 1 ? " of " + of : "")}: with {p.File} broken on purpose in a copy of {Short(p.Commit)}, {came}."
            + (noticed.Count > 0 ? $" Noticed by {string.Join(", ", noticed)}." : "") + (deaf.Count > 0 ? $" Not noticed by {string.Join(", ", deaf)}." : "")
            + (p.LogRef == null ? " What they printed wasn't kept" + (p.Note != null ? ": " + p.Note.TrimEnd('.') : "") + "." : p.Note != null ? " " + p.Note : "");
    }

    /// <summary>
    /// Every log <paramref name="run"/> has, in the order the run came by them: the checks tried on the starting
    /// commit, each go at the checks on a result or on what would land, and with each of those every try with a file
    /// broken. Nothing else the run keeps is a log.
    /// </summary>
    public static IEnumerable<RunLog> Of(EngineeringRun run)
    {
        string Name(string profile) => run.Checks.FirstOrDefault(c => c.Id == profile)?.Name ?? profile;
        foreach (var p in run.Preflight?.Checks ?? [])
        {
            if (p.LogRef != null) yield return new RunLog(p.LogRef, Preflight, $"{Name(p.ProfileId)} on the commit the run started from ({Short(run.BaseCommit)})");
            var tries = Probes(p, run.BaseCommit);
            foreach (var probe in tries.Where(t => t.LogRef != null))
                yield return new RunLog(probe.LogRef!, PreflightProbe, $"{Name(p.ProfileId)} with {probe.File} broken on purpose in a copy of the commit the run started from ({Short(run.BaseCommit)}), try {probe.Number}{(tries.Count > 1 ? " of " + tries.Count : "")}");
        }
        foreach (var e in run.Evidence)
        {
            var landing = e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) == true;
            var on = landing ? $"what would land on your branch ({Short(e.CandidateCommit)})" : $"the result {Short(e.CandidateCommit)}";
            if (e.LogRef != null) yield return new RunLog(e.LogRef, landing ? Landing : Result, $"{Name(e.ProfileId)} on {on}, the go {e.EvidenceId}");
            var tries = Probes(e);
            foreach (var probe in tries.Where(t => t.LogRef != null))
                yield return new RunLog(probe.LogRef!, landing ? LandingProbe : ResultProbe, $"{Name(e.ProfileId)} with {probe.File} broken on purpose in a copy of {on}, try {probe.Number}{(tries.Count > 1 ? " of " + tries.Count : "")} of the go {e.EvidenceId}");
        }
        foreach (var b in run.Behaviour.Where(b => b.LogRef != null))
            yield return new RunLog(b.LogRef!, Examples, $"The examples you gave, version {b.Version}, applied to {(b.Role == BehaviourRole.Base ? "the commit the run started from" : b.Role == BehaviourRole.Landing ? "what would land on your branch" : "the result")} ({Short(b.Commit)})");
        foreach (var d in run.Diagnoses)
            foreach (var g in d.Tried.Where(g => g.LogRef != null))
                yield return new RunLog(g.LogRef!, Diagnosis, $"{Name(d.ProfileId)} on {(g.Tasks.Count == 0 ? $"the result {Short(d.Candidate)} once more" : $"the work of {string.Join(" + ", g.Tasks)} combined ({Short(g.Commit ?? "")})")}, to look for where the failed go {d.EvidenceId} comes from: a diagnosis, not a result");
    }

    /// <summary>
    /// Whether the run's lead may read <paramref name="log"/> through its tool: what the checks printed on a result or
    /// on what would land, what they printed there with a file broken on purpose, and what the evaluator of the
    /// person's examples printed: the lead is told to read that where the examples don't show the result does what
    /// was asked (<see cref="RepositoryProfiles.ReadEvaluator"/>), so it has to be able to. Not what the checks
    /// printed on the commit the run started from, which the lead isn't shown.
    /// </summary>
    public static bool ForLead(RunLog log) => log.Kind is Result or ResultProbe or Landing or LandingProbe or Diagnosis or Examples;

    /// <summary>The log of <paramref name="run"/> kept under <paramref name="reference"/>; null when the run has no such log.</summary>
    public static RunLog? Find(EngineeringRun run, string? reference) => string.IsNullOrEmpty(reference) ? null : Of(run).FirstOrDefault(l => l.Ref == reference);

    // The mark is written with the same numbers on every machine (EngineeringStore.WriteArtifact). An earlier LlamaTree
    // wrote them as the machine's own culture groups thousands (a comma, a dot, a space of some kind, an apostrophe of
    // some kind), so a number here is a digit followed by anything that isn't the end of the mark or of the line.
    [GeneratedRegex(@"\n\[cut here: the first (\d[^\]\n]*?) characters of (\d[^\]\n]*)\]\n\z")]
    private static partial Regex CutMark();

    /// <summary>Whether <paramref name="text"/>, as an artifact holds it, was cut short when it was kept (see <see cref="EngineeringStore.WriteArtifact"/>), and if so what its last line says of that.</summary>
    public static string? CutNote(string text) => CutMark().Match(text) is { Success: true } cut
        ? $"This was cut short when it was kept: it holds the first {cut.Groups[1].Value.Trim()} characters of the {cut.Groups[2].Value.Trim()} that were printed, and the rest was never kept."
        : null;

    /// <summary>
    /// A piece of the log of <paramref name="run"/> kept under <paramref name="reference"/>, from <paramref name="cursor"/>,
    /// at most <paramref name="pageSize"/> characters. Null when the run has no such log (or, with <paramref name="leadOnly"/>,
    /// none its lead may read): the caller refuses. A log the run names that is no longer on disk comes back as
    /// <see cref="Expired"/> with nothing in it and a note saying which log it was.
    /// </summary>
    public static LogPage? Read(EngineeringRun run, EngineeringStore store, string? reference, int cursor, int pageSize, bool leadOnly = false)
    {
        if (Find(run, reference) is not { } log || (leadOnly && !ForLead(log))) return null;
        if (store.ReadArtifact(run.RunId, log.Ref) is not { } text)
            return new LogPage(log, Expired, "", null, 0, $"What was printed here is no longer kept: {log.What}. Nothing else is shown in its place.", false);
        var from = Math.Clamp(cursor, 0, text.Length);
        var end = Math.Min(text.Length, from + Math.Max(1, pageSize));
        // A piece never ends between the two halves of one character.
        if (end < text.Length && end > from + 1 && char.IsHighSurrogate(text[end - 1])) end--;
        var cut = CutNote(text);
        return new LogPage(log, Kept, text[from..end], end < text.Length ? end : null, text.Length, cut, cut != null);
    }

    /// <summary>
    /// Where a log stands without reading it for anyone: <see cref="Missing"/> when it was never kept (no reference),
    /// <see cref="Expired"/> when it is no longer on disk, <see cref="CutShort"/> when it was cut when it was kept, else <see cref="Kept"/>.
    /// </summary>
    public static string StateOf(string? reference, Func<string, string?> output) =>
        reference == null ? Missing : output(reference) is not { } text ? Expired : CutNote(text) != null ? CutShort : Kept;
}
