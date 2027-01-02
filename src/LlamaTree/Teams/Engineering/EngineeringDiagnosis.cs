using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering;

/// <summary>One go at the checks a diagnosis made: the identical tree once more, or a combination of some tasks' commits.</summary>
internal sealed class DiagnosisGo
{
    /// <summary>The tasks whose commits were combined; empty for the go again at the candidate itself.</summary>
    public List<string> Tasks { get; set; } = [];
    public string? Commit { get; set; }
    /// <summary>For a combination: reproduced, passed or inconclusive. For the go again: how the checks ended (<see cref="CheckOutcome"/>).</summary>
    public string Result { get; set; } = "";
    public string? Why { get; set; }
    public string? Note { get; set; }
    /// <summary>What the checks printed on it, kept for the run; null when no go was made (the commits couldn't be combined).</summary>
    public string? LogRef { get; set; }
}

/// <summary>
/// What LlamaTree found when it looked for which tasks a failed go at the candidate's checks comes from
/// (<see cref="FailureIsolation"/>), or why it didn't look. Kept on the run for the evidence and the plan it was
/// made for. It is never a result: nothing in it is evidence for the run, and no label reads it.
/// </summary>
internal sealed class EngineeringDiagnosis
{
    /// <summary>Under way; run to an end, with what it came to; or not had (nothing was run, or it was cut off), with <see cref="Why"/>.</summary>
    public const string Pending = "pending", Had = "had", NotHad = "notHad";

    public string Id { get; set; } = "";
    /// <summary>The failed go it is about, the go at the checks that made it, and the plan as it stood.</summary>
    public string EvidenceId { get; set; } = "";
    public string AttemptId { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string Candidate { get; set; } = "";
    public int PlanRevision { get; set; }
    public string State { get; set; } = Pending;
    /// <summary>Why nothing was run, or why what was run wasn't had.</summary>
    public string? Why { get; set; }
    /// <summary>What kind of failure it is (<see cref="FailureKind"/>).</summary>
    public string? Kind { get; set; }
    /// <summary><see cref="IsolationStatus"/>, <see cref="IsolationStop"/> and <see cref="IsolationShape"/>, by name.</summary>
    public string? Status { get; set; }
    public string? Stop { get; set; }
    public string? Shape { get; set; }
    /// <summary>The tasks the smallest failing combination holds, and the tasks it shows without. Both empty unless isolated.</summary>
    public List<string> Concerns { get; set; } = [];
    public List<string> NotConcerned { get; set; } = [];
    /// <summary>The commit that shows the failure with only the work concerned, and the name it is kept under for the run.</summary>
    public string? Reproduction { get; set; }
    public string? ReproductionRef { get; set; }
    /// <summary>The check it fails, and the failing case in words.</summary>
    public string? Check { get; set; }
    public string? Failing { get; set; }
    /// <summary>The files the tasks concerned changed.</summary>
    public List<string> Files { get; set; } = [];
    public string? Note { get; set; }
    /// <summary>How many goes at the checks it made, of how many it was allowed.</summary>
    public int Goes { get; set; }
    public int Budget { get; set; }
    /// <summary>The go again at the identical tree, where one was made, then each combination tried, in order.</summary>
    public List<DiagnosisGo> Tried { get; set; } = [];
    public DateTime? At { get; set; }
    /// <summary>The task that mends the candidate with this in its brief; null when none was made with it.</summary>
    public string? FixTaskId { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public bool Isolated => State == Had && Status == EngineeringIsolation.Name(IsolationStatus.Isolated);
}

/// <summary>
/// Fault isolation as an engineering run has it: when a diagnosis is made, what is kept of it, what a repair is told,
/// and how it reads on the page, to the lead and in the record. Everything here is a diagnosis: the mended result
/// goes through the checks and the reviews like any candidate, and only they say what it is.
/// </summary>
internal static class EngineeringIsolation
{
    public static string Name<T>(T value) where T : struct, Enum => char.ToLowerInvariant(value.ToString()[0]) + value.ToString()[1..];

    /// <summary>How many diagnostic goes the run has left of those it was allowed (<see cref="EngineeringLimits.DiagnosticGoes"/>).</summary>
    public static int Left(EngineeringRun run) => Math.Max(0, run.Limits.DiagnosticGoes - run.Diagnoses.Sum(d => d.Goes));

    /// <summary>The diagnosis that is under way for the go at the checks <paramref name="attemptId"/>.</summary>
    public static EngineeringDiagnosis? Waiting(EngineeringRun run, string attemptId) => run.Diagnoses.LastOrDefault(d => d.State == EngineeringDiagnosis.Pending && d.AttemptId == attemptId);

    /// <summary>Whether a diagnosis is under way: the candidate isn't sent to be mended by itself until it is in, or not had.</summary>
    public static bool Pending(EngineeringRun run) => run.Diagnoses.Any(d => d.State == EngineeringDiagnosis.Pending);

    /// <summary>Whether <paramref name="d"/> is about the checks as they stand: the same failed go, under the same plan, in a run that goes on.</summary>
    public static bool Current(EngineeringRun run, EngineeringDiagnosis d) =>
        run.Phase != RunPhase.Cancelled && d.PlanRevision == run.PlanRevision
        && run.Tasks.FirstOrDefault(t => t.Kind == TaskKind.Verification) is { Status: WorkStatus.Failed } checks && checks.CurrentAttemptId == d.AttemptId;

    /// <summary>The diagnosis of the failed checks as they stand: the last one made for that go, whatever it came to.</summary>
    public static EngineeringDiagnosis? Of(EngineeringRun run) => run.Diagnoses.LastOrDefault(d => Current(run, d));

    /// <summary>
    /// Notes a diagnosis for a go at the candidate's checks that just failed (<paramref name="bad"/>, the results that
    /// didn't pass). True when one is to be run: the failure is new, more than one accepted task changed files, and
    /// goes are left. Otherwise nothing is run, and why is kept.
    /// </summary>
    public static bool Begin(EngineeringRun run, EngineeringAttempt attempt, IReadOnlyList<EngineeringEvidence> bad, string id, DateTime now)
    {
        if (bad.Count == 0) return false;
        var about = bad.FirstOrDefault(e => FailureIsolation.KindOf(e) == FailureKind.NewRegression) ?? bad[0];
        var kind = FailureIsolation.KindOf(about) ?? FailureKind.Inconclusive;
        var among = FailureIsolation.TasksOf(run).Count;
        var left = Left(run);
        // At its budget (noted already, or reached with this very result): the search is new work, and none is begun.
        var why = RunBudget.Stopped(run) != null || (!RunStatus.Over(EngineeringScheduler.Status(run)) && RunBudget.Reached(run, now) != null)
            ? "The run is at its budget, so nothing was searched: looking for the tasks a failure comes from is new work, and none is begun until the budget is raised. Whoever mends the result does so without it."
            : run.Limits.DiagnosticGoes <= 0 ? "Looking for the tasks a failure comes from is turned off for this run."
            : kind != FailureKind.NewRegression ? kind switch
            {
                FailureKind.ExistingFailure => "The same failure is there on the commit the run started from, so no task of the run made it: nothing was searched.",
                FailureKind.Infrastructure => "The checks couldn't be run to an end, which no task's work explains: nothing was searched.",
                _ => "The failure can't be told from what was there before the run, so nothing was searched.",
            }
            : among < 2 ? "Only one task of this run changed files, so there is nothing to search among."
            : left <= 0 ? $"The {run.Limits.DiagnosticGoes} diagnostic goes this run may make are used up, so nothing was searched."
            : null;
        run.Diagnoses.Add(new EngineeringDiagnosis
        {
            Id = id, EvidenceId = about.EvidenceId, AttemptId = attempt.AttemptId, ProfileId = about.ProfileId, Candidate = about.CandidateCommit, PlanRevision = run.PlanRevision,
            Kind = Name(kind), State = why == null ? EngineeringDiagnosis.Pending : EngineeringDiagnosis.NotHad, Why = why,
            Status = why == null ? null : Name(IsolationStatus.NotAttempted), Budget = why == null ? left : 0, At = now,
        });
        return why == null;
    }

    /// <summary>What a search came to, as it is kept. Nothing of the goes themselves but where their output is.</summary>
    public static EngineeringDiagnosis Kept(IsolationReport r)
    {
        var tried = new List<DiagnosisGo>();
        if (r.Rerun is { } again) tried.Add(new DiagnosisGo { Result = again.Outcome, Note = again.Note, Commit = again.Evidence?.CandidateCommit, LogRef = again.Evidence?.LogRef });
        tried.AddRange(r.Tried.Select(p => new DiagnosisGo
        {
            Tasks = [.. p.TaskIds], Commit = p.Commit, Result = Name(p.Result), Why = p.Why == ProbeWhy.None ? null : Name(p.Why), Note = p.Note, LogRef = p.Go?.Evidence?.LogRef,
        }));
        return new EngineeringDiagnosis
        {
            State = EngineeringDiagnosis.Had, Kind = Name(r.Kind), Status = Name(r.Status), Stop = Name(r.Stop), Shape = r.Shape is { } shape ? Name(shape) : null,
            Concerns = [.. r.Concerns], NotConcerned = [.. r.NotConcerned], Reproduction = r.Reproduction?.Commit, ReproductionRef = r.Reproduction?.KeptAs, Check = r.Reproduction?.Check,
            Failing = r.Reproduction?.Failure.Words ?? r.Original.Failure?.Words, Files = [.. r.Files], Note = r.Note, Goes = r.Goes, Tried = tried,
        };
    }

    /// <summary>Puts what was found (<paramref name="found"/>, from <see cref="Kept"/>) into the diagnosis that waited for it.</summary>
    public static void Fill(EngineeringDiagnosis d, EngineeringDiagnosis found, DateTime now)
    {
        (d.State, d.Kind, d.Status, d.Stop, d.Shape, d.Why) = (EngineeringDiagnosis.Had, found.Kind ?? d.Kind, found.Status, found.Stop, found.Shape, null);
        (d.Concerns, d.NotConcerned, d.Reproduction, d.ReproductionRef, d.Check, d.Failing) = (found.Concerns, found.NotConcerned, found.Reproduction, found.ReproductionRef, found.Check, found.Failing);
        (d.Files, d.Note, d.Goes, d.Tried, d.At) = (found.Files, found.Note, Math.Max(0, found.Goes), found.Tried, now);
    }

    /// <summary>
    /// Ends each diagnosis that is under way and can't come in any more: the checks it was for aren't the checks as
    /// they stand (the plan changed, the candidate was sent back, the run was stopped), or nothing is noted to run it
    /// (it was cut off). It is then not had, with why, and whatever it hands in later is dropped.
    /// </summary>
    public static void Sync(EngineeringRun run)
    {
        foreach (var d in run.Diagnoses.Where(d => d.State == EngineeringDiagnosis.Pending))
        {
            var noted = run.Operations.Where(o => o.Kind == EngineeringOperation.Diagnose && o.AttemptId == d.AttemptId && o.State == EngineeringOperation.PendingState).ToList();
            var why = run.Phase == RunPhase.Cancelled ? "This run was stopped while LlamaTree was looking for the tasks the failure comes from, so nothing was found."
                : !Current(run, d) ? "The checks it was about aren't the checks as they stand now (the plan changed, or the result was sent back to be mended), so what it would have found isn't kept."
                : noted.Count == 0 ? "LlamaTree couldn't run it to an end, so nothing was found. Nobody is blamed."
                : null;
            if (why == null) continue;
            (d.State, d.Why, d.Status) = (EngineeringDiagnosis.NotHad, d.Why ?? why, Name(IsolationStatus.NotAttempted));
            foreach (var op in noted) op.State = EngineeringOperation.Done;
        }
    }

    /// <summary>
    /// What whoever mends the candidate is told of an isolated failure, each a line of its brief: what was found, where
    /// it shows with nothing else in the way, the files, and that this is a diagnosis and not an acceptance.
    /// </summary>
    public static IEnumerable<string> Brief(EngineeringRun run, EngineeringDiagnosis d)
    {
        string Title(string id) => run.TaskOf(id) is { } t ? $"\"{t.Title}\"" : id;
        yield return $"What LlamaTree found when it looked for the tasks this failure comes from ({string.Join(" and ", d.Concerns.Select(Title))}): {d.Note}";
        if (d.Reproduction != null)
            yield return $"Where it shows with nothing else in the way: commit {d.Reproduction}{(d.ReproductionRef != null ? $" (kept as {d.ReproductionRef})" : "")} holds only the work of {string.Join(" and ", d.Concerns.Select(Title))}, and {d.Check ?? "the check"} fails on it the same way: {d.Failing}.";
        if (d.Files.Count > 0) yield return "The files those tasks changed: " + string.Join(", ", d.Files) + ".";
        if (d.NotConcerned.Count > 0) yield return $"The failure shows without {string.Join(" and ", d.NotConcerned.Select(Title))}: leave that work as it is.";
        yield return IsolationReport.AfterRepair;
    }

    /// <summary>The workers who wrote the tasks <paramref name="d"/> concerns, as the run has them now: who the repair is offered to first.</summary>
    public static List<string> Writers(EngineeringRun run, EngineeringDiagnosis d) =>
        [.. d.Concerns.Select(id => run.Attempt(run.TaskOf(id)?.CurrentAttemptId)?.WorkerId).OfType<string>().Where(w => w != EngineeringScheduler.Host && run.Worker(w) != null).Distinct(StringComparer.Ordinal)];

    public static string StateText(EngineeringDiagnosis d) => d.State switch
    {
        EngineeringDiagnosis.Pending => "LlamaTree is looking for the tasks the failure comes from",
        EngineeringDiagnosis.NotHad => "not searched",
        _ when d.Status == Name(IsolationStatus.Isolated) => d.Shape == Name(IsolationShape.Interaction) ? "isolated: several tasks together" : "isolated: one task",
        _ when d.Status == Name(IsolationStatus.Unstable) => "unstable: the same tree didn't fail the same way twice, so nobody is blamed",
        _ when d.Status == Name(IsolationStatus.Inconclusive) => "inconclusive: whether the failure repeats isn't known, so nobody is blamed",
        _ when d.Status == Name(IsolationStatus.NotIsolated) => "not isolated: the search stopped before it was through, so nobody is blamed",
        _ => "not searched",
    };

    /// <summary>One line for a person: what it is about, what it came to and what it says.</summary>
    public static string Line(EngineeringRun run, EngineeringDiagnosis d)
    {
        string Title(string id) => run.TaskOf(id) is { } t ? $"\"{t.Title}\"" : id;
        var said = d.State == EngineeringDiagnosis.Had ? d.Note : d.Why;
        return $"The failed go {d.EvidenceId}: {StateText(d)}."
            + (d.Concerns.Count > 0 ? $" Concerned: {string.Join(", ", d.Concerns.Select(Title))}." : "")
            + (d.NotConcerned.Count > 0 ? $" Not concerned: {string.Join(", ", d.NotConcerned.Select(Title))}." : "")
            + (string.IsNullOrEmpty(said) ? "" : " " + said)
            + (d.State == EngineeringDiagnosis.Had ? $" {d.Goes} diagnostic go{(d.Goes == 1 ? "" : "es")} of {d.Budget} allowed." : "")
            + (d.FixTaskId != null && run.TaskOf(d.FixTaskId) is { } fix ? $" Told to whoever mends it ({Title(fix.Id)})." : "");
    }

    /// <summary>The run's diagnoses for the page, the lead and the record: the same in each. Null when there are none.</summary>
    public static JsonArray? Json(EngineeringRun run) => run.Diagnoses.Count == 0 ? null : new JsonArray([.. run.Diagnoses.Select(d => (JsonNode)new JsonObject
    {
        ["id"] = d.Id, ["evidenceId"] = d.EvidenceId, ["check"] = d.ProfileId, ["candidate"] = d.Candidate, ["planRevision"] = d.PlanRevision, ["current"] = Current(run, d),
        ["state"] = d.State, ["stateText"] = StateText(d), ["why"] = d.Why, ["kind"] = d.Kind, ["status"] = d.Status, ["stopped"] = d.Stop, ["shape"] = d.Shape,
        ["concerns"] = new JsonArray([.. d.Concerns.Select(c => (JsonNode)c)]), ["notConcerned"] = new JsonArray([.. d.NotConcerned.Select(c => (JsonNode)c)]),
        ["reproduction"] = d.Reproduction, ["reproductionRef"] = d.ReproductionRef, ["failing"] = d.Failing, ["files"] = new JsonArray([.. d.Files.Select(f => (JsonNode)f)]),
        ["note"] = d.Note, ["goes"] = d.Goes, ["budget"] = d.Budget, ["fixTaskId"] = d.FixTaskId, ["acceptance"] = false, ["line"] = Line(run, d),
        ["tried"] = new JsonArray([.. d.Tried.Select(g => (JsonNode)new JsonObject
        {
            ["tasks"] = new JsonArray([.. g.Tasks.Select(t => (JsonNode)t)]), ["commit"] = g.Commit, ["result"] = g.Result, ["why"] = g.Why, ["note"] = g.Note, ["log"] = g.LogRef,
        })]),
    })]);
}
