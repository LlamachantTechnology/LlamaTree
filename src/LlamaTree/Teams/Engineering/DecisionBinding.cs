using System.Text.Json;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// What a decision of the person's was made on, exactly: the run, the task as it stood (its version, and the go at it
/// that was current), the commit that go was given, and what it left for them to decide about: the checks' results by
/// their ids when it is a go at the checks, the review itself when it is a reviewer's finding. The window is given it
/// with each task (<see cref="EngineeringBoard.Page"/>) and sends it back with the decision; the run takes the
/// decision only when the task is still exactly that (<see cref="EngineeringScheduler"/>). So a reason written for
/// one failure is never applied to a later failure of the same task, whose id is the same.
/// </summary>
/// <param name="TaskVersion">The task's <see cref="EngineeringTask.TaskVersion"/> as it was shown.</param>
/// <param name="AttemptId">The go at the task that was current; null when it had none.</param>
/// <param name="Candidate">The one commit that go was given: for the checks and a review, the candidate. Null when it was given none, or several.</param>
/// <param name="Evidence">For a go at the checks: the ids of the results it left (<see cref="EngineeringEvidence.EvidenceId"/>), with commas between. Null when it left none, or for another kind of task.</param>
/// <param name="ReviewAttempt">For a review: the go whose verdict is decided on. Null for another kind of task.</param>
/// <param name="Examples">For a go at the checks or a review, in a run that keeps the person's examples: the version the result is held to, its identity and what it shows of the result (<see cref="EngineeringBehaviour.Binding"/>). Null for a run that keeps none, for another kind of task, and in a run kept before this was noted.</param>
internal sealed record DecisionBinding(string RunId, string TaskId, int TaskVersion, string? AttemptId = null, string? Candidate = null, string? Evidence = null, string? ReviewAttempt = null, string? Examples = null, string? Application = null)
{
    /// <summary>What a decision about <paramref name="t"/> would be made on, as <paramref name="run"/> stands.</summary>
    public static DecisionBinding Of(EngineeringRun run, EngineeringTask t)
    {
        var a = run.Attempt(t.CurrentAttemptId);
        var evidence = t.Kind == TaskKind.Verification && a != null ? string.Join(",", run.Evidence.Where(e => e.AttemptId == a.AttemptId && e.EvidenceId.Length > 0).Select(e => e.EvidenceId)) : "";
        return new DecisionBinding(run.RunId, t.Id, t.TaskVersion, a?.AttemptId, a?.InputCommits.Count == 1 ? a.InputCommits[0] : null,
            evidence.Length > 0 ? evidence : null, t.Kind == TaskKind.Review ? a?.AttemptId : null,
            // What the result is held to by the person's examples, and what they show of it: a decision about the checks or a review is about that too.
            t.Kind is TaskKind.Verification or TaskKind.Review ? EngineeringBehaviour.Binding(run) : null,
            t.Kind is TaskKind.Verification or TaskKind.Review ? EngineeringApplications.Binding(run) : null);
    }

    /// <summary>All of it as one text, the same for the same binding and for no other: what the window keeps a draft under.</summary>
    public string Key => string.Join("|", RunId, TaskId, TaskVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), AttemptId, Candidate, Evidence, ReviewAttempt) + (Examples != null ? "|" + Examples : "") + (Application == null ? "" : "|app:" + Application);

    /// <summary>How the task as it is <paramref name="now"/> differs from this, which is how it was shown: in words for the person.</summary>
    public string Differs(DecisionBinding now) =>
        RunId != now.RunId ? "it was shown for another run."
        : Candidate != now.Candidate ? $"it was about the commit {Short(Candidate)}, and the result is now {Short(now.Candidate)}."
        : AttemptId != now.AttemptId ? "it has been done again since, and what that came to is not what you were shown."
        : Evidence != now.Evidence || ReviewAttempt != now.ReviewAttempt ? "what it came to is not what you were shown."
        : Application != now.Application ? "the approved application checks or the evidence for them have changed."
        : Examples != now.Examples ? "the examples the result is held to, or what they show of it, have changed since you were shown it."
        : "it has changed since it was shown.";

    private static string Short(string? commit) => commit == null ? "none" : commit.Length > 12 ? commit[..12] : commit;

    public JsonObject ToJson() => new()
    {
        ["run"] = RunId, ["task"] = TaskId, ["taskVersion"] = TaskVersion, ["attempt"] = AttemptId, ["candidate"] = Candidate, ["evidence"] = Evidence, ["reviewAttempt"] = ReviewAttempt, ["examples"] = Examples, ["application"] = Application, ["key"] = Key,
    };

    /// <summary>
    /// The binding a window's message carries under "seen", as <see cref="ToJson"/> wrote it. Null when it carries
    /// none, or one that isn't whole (no run, no task or no version): such a decision says nothing of what it was made on.
    /// </summary>
    public static DecisionBinding? Read(JsonElement msg)
    {
        if (msg.ValueKind != JsonValueKind.Object || !msg.TryGetProperty("seen", out var seen) || seen.ValueKind != JsonValueKind.Object) return null;
        string? Text(string name) => seen.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 and <= 4000 } s ? s : null;
        if (Text("run") is not { } run || Text("task") is not { } task || !seen.TryGetProperty("taskVersion", out var n) || n.ValueKind != JsonValueKind.Number || !n.TryGetInt32(out var version)) return null;
        return new DecisionBinding(run, task, version, Text("attempt"), Text("candidate"), Text("evidence"), Text("reviewAttempt"), Text("examples"), Text("application"));
    }
}
