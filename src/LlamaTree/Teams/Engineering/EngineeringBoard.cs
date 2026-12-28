using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Sessions;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// An engineering run as the person sees it, and what they chose for a new one as the window sends it. The person sees
/// everything, and which decisions are open to them; no agent is shown this (see EngineeringTools.View for theirs).
/// </summary>
internal static class EngineeringBoard
{
    /// <summary>The id of the panel that shows a lead's run.</summary>
    public const string PanelId = "run";

    public const int MaxGoal = 6000, MaxReason = 2000, MaxAnswer = 4000, MaxChecks = 8, MaxWriters = 3;

    /// <summary>The run the window shows for <paramref name="lead"/>: its latest that wasn't stopped, or null.</summary>
    public static EngineeringRun? Shown(IEnumerable<EngineeringRun> runs, string lead) =>
        runs.Where(r => r.LeadSessionId == lead && r.Phase != RunPhase.Cancelled).OrderByDescending(r => r.StartedAt ?? DateTime.MinValue).FirstOrDefault();

    private static string Clip(string? s, int max) => s == null ? "" : s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>Whether the person can accept <paramref name="t"/> as it is: its checks failed, or its reviewer found something (as the scheduler takes it).</summary>
    public static bool CanAccept(EngineeringRun run, EngineeringTask t) =>
        run.Phase != RunPhase.Cancelled &&
        (t is { Kind: TaskKind.Verification, Status: WorkStatus.Failed } ||
         (t is { Kind: TaskKind.Review, Status: WorkStatus.Accepted, Exception: null } && run.Attempt(t.CurrentAttemptId)?.Verdict == EngineeringScheduler.Findings));

    /// <summary>"retry" for a task that failed, "release" for one that was interrupted, null when there's nothing to give out again.</summary>
    public static string? Again(EngineeringRun run, EngineeringTask t) =>
        run.Phase == RunPhase.Cancelled ? null : t.Status == WorkStatus.Failed ? "retry" : t.Status == WorkStatus.Interrupted ? "release" : null;

    /// <summary>What the run as a whole is doing, in words for the person.</summary>
    /// <summary>
    /// What the person takes when a run is over and has a result: the candidate by its full id (a short one can be read
    /// as a branch of that name), the tree the checks ran on when there is evidence for it, and what was accepted as it
    /// is, with the reasons. Null while the run has no result to take.
    /// </summary>
    public static (string Commit, string? Tree, IReadOnlyList<string> Accepted)? Result(EngineeringRun run)
    {
        if (EngineeringScheduler.Status(run) is not (RunStatus.Verified or RunStatus.AcceptedWithException) || run.CandidateTask()?.OutputCommit is not { } commit) return null;
        var tree = run.Evidence.LastOrDefault(e => e.CandidateCommit == commit && e.TreeId.Length > 0)?.TreeId;
        return (commit, tree, [.. run.Tasks.Where(t => t.Exception != null).Select(t => $"{t.Title}: {t.Exception}")]);
    }

    /// <summary>
    /// What trying the checks on the starting commit showed, a line for each thing worth knowing, in words for the
    /// person: tone "danger" for what means a pass can't be had or can't be believed, "success" otherwise.
    /// </summary>
    public static IEnumerable<(string Checks, string Text, string Tone, string? LogRef)> Preflight(EngineeringRun run)
    {
        foreach (var p in run.Preflight?.Checks ?? [])
        {
            var name = run.Checks.FirstOrDefault(c => c.Id == p.ProfileId)?.Name ?? p.ProfileId;
            if (p.Outcome != CheckOutcome.Passed)
            {
                yield return (name, (p.Outcome == CheckOutcome.Failed ? "The checks already fail on the commit the run started from, before any of its work: " : "The checks couldn't be run on the commit the run started from: ")
                    + p.Note + " The run can't end verified unless that changes.", "danger", p.LogRef);
                continue;
            }
            yield return (name, $"The checks pass on the commit the run started from{(p.Tests is { } n ? $", running {n} test{(n == 1 ? "" : "s")}" : "")}.", "success", p.LogRef);
            if (p.Broke != null && p.Noticed == false)
                yield return (name, $"With {p.Broke} broken on purpose in a copy, the checks still passed. Either they don't cover that file, or they don't read the copy LlamaTree gives them and test some other folder. A pass from them says less than it seems to.", "danger", p.BrokenLogRef);
            else if (p.Broke != null && p.Noticed == true)
                yield return (name, $"With {p.Broke} broken on purpose in a copy, the checks failed, as they should: they read what they're given.", "success", p.BrokenLogRef);
        }
    }

    /// <summary>The one command that takes a result: it moves the branch to the candidate itself or does nothing, and never makes a combination nobody checked.</summary>
    public static string Take(string commit) => "git merge --ff-only " + commit;

    public static string Place(EngineeringRun run) => EngineeringScheduler.Status(run) switch
    {
        RunStatus.Planning => "waiting for the lead's plan",
        RunStatus.Active => "under way",
        RunStatus.Verifying => "being checked and reviewed",
        RunStatus.WaitingForUser => "waiting for your answer",
        RunStatus.NeedsDecision => "waiting for you to decide",
        RunStatus.Paused => "paused",
        RunStatus.Verified => "verified",
        RunStatus.AcceptedWithException => "accepted as it is",
        _ => "stopped",
    };

    /// <summary>Whether the run is waiting for the person: a question nobody has answered, or something only they can settle.</summary>
    public static bool NeedsPerson(EngineeringRun run) =>
        run.Phase != RunPhase.Cancelled &&
        (run.Questions.Any(q => q.Status == EngineeringQuestion.Open) || run.Tasks.Any(t => CanAccept(run, t) || Again(run, t) != null));

    private static string Worker(EngineeringRun run, EngineeringTask t) =>
        run.Attempt(t.CurrentAttemptId) is not { } a ? ""
        : a.WorkerId == EngineeringScheduler.Host ? "LlamaTree"
        : (run.Role(a.RoleId ?? "")?.Title ?? a.RoleId ?? "") + (a.Guard != null ? " (can't change files)" : "");

    /// <summary>The run for the window: all of it, with what the person can do about each task.</summary>
    public static JsonObject Page(EngineeringRun run)
    {
        var status = EngineeringScheduler.Status(run);
        return new JsonObject
        {
            ["runId"] = run.RunId, ["lead"] = run.LeadSessionId, ["status"] = status, ["place"] = Place(run), ["over"] = RunStatus.Over(status), ["paused"] = run.Phase == RunPhase.Paused,
            ["needsYou"] = NeedsPerson(run), ["goal"] = run.Goal, ["version"] = run.Version, ["repo"] = run.RepoIdentity, ["base"] = run.BaseCommit, ["startedAt"] = run.StartedAt?.ToString("o"),
            ["roles"] = new JsonArray([.. run.Roles.Select(r => (JsonNode)new JsonObject { ["id"] = r.Id, ["title"] = r.Title, ["command"] = r.Command, ["writes"] = r.Writes, ["reviews"] = r.Reviews, ["max"] = r.Max })]),
            ["checks"] = new JsonArray([.. run.Checks.SelectMany(c => c.Steps).Select(s => (JsonNode)Line(s))]),
            ["sessions"] = new JsonArray([.. run.Workers.Where(w => w.SessionId != null).Select(w => (JsonNode)new JsonObject { ["session"] = w.SessionId, ["role"] = run.Role(w.RoleId)?.Title ?? w.RoleId, ["busy"] = run.ActiveOf(w.Id) != null })]),
            ["tasks"] = new JsonArray([.. run.Tasks.Select(t =>
            {
                var a = run.Attempt(t.CurrentAttemptId);
                return (JsonNode)new JsonObject
                {
                    ["id"] = t.Id, ["kind"] = t.Kind, ["title"] = t.Title, ["status"] = t.Status, ["note"] = t.Note, ["exception"] = t.Exception, ["who"] = Worker(run, t),
                    ["session"] = a == null ? null : run.SessionOf(a), ["summary"] = a?.Summary, ["verdict"] = a?.Verdict, ["commit"] = t.OutputCommit,
                    ["again"] = Again(run, t), ["canAccept"] = CanAccept(run, t),
                };
            })]),
            ["questions"] = new JsonArray([.. run.Questions.Where(q => q.Status == EngineeringQuestion.Open).Select(q => (JsonNode)new JsonObject
            {
                ["id"] = q.QuestionId, ["text"] = q.Text, ["askedAt"] = q.AskedAt.ToString("o"), ["task"] = run.TaskOf(run.Attempt(q.AttemptId)?.TaskId)?.Title,
            })]),
            ["evidence"] = new JsonArray([.. run.Evidence.Select(e => (JsonNode)new JsonObject
            {
                ["checks"] = run.Checks.FirstOrDefault(c => c.Id == e.ProfileId)?.Name ?? e.ProfileId, ["outcome"] = e.Outcome, ["note"] = e.Note, ["tests"] = e.Tests,
                ["candidate"] = e.CandidateCommit, ["output"] = e.LogRef, ["at"] = e.At.ToString("o"),
            })]),
            ["preflight"] = new JsonArray([.. Preflight(run).Select(p => (JsonNode)new JsonObject { ["text"] = p.Text, ["tone"] = p.Tone, ["checks"] = p.Checks, ["output"] = p.LogRef })]),
            ["candidate"] = run.CandidateTask()?.OutputCommit,
            ["take"] = Result(run) is { } result ? new JsonObject
            {
                ["command"] = Take(result.Commit), ["tree"] = result.Tree, ["accepted"] = new JsonArray([.. result.Accepted.Select(a => (JsonNode)a)]),
                ["landing"] = run.Landings.LastOrDefault() is { } landing ? new JsonObject
                {
                    ["outcome"] = landing.Outcome, ["note"] = landing.Note, ["tip"] = landing.Tip, ["branch"] = landing.Branch, ["tree"] = landing.Tree,
                    ["command"] = landing.Takeable ? Take(landing.Commit!) : null, ["at"] = landing.At.ToString("o"),
                } : null,
            } : null,
            ["canFix"] = run.Phase != RunPhase.Cancelled && EngineeringScheduler.Unsettled(run) != null,
            ["fixRound"] = run.FixRound, ["fixRounds"] = run.Limits.FixRounds,
            ["planChanges"] = Math.Max(0, run.PlanRevision - 1), ["planChangesAllowed"] = run.Limits.Replans, ["workersChoose"] = !run.AutoAssign,
            ["summary"] = Summary(run, DateTime.UtcNow),
        };
    }

    /// <summary>
    /// A run in numbers, for comparing one run with another (or with one agent doing the same task alone, from the same
    /// commit with the same checks): how long it took, how much of that was agents at work, how often something was
    /// done twice, and how often the person had to step in; and what the sessions used in tokens, as far as their
    /// agents write it down. A session that isn't counted is said to be missing, not left out without a word; and what
    /// it cost isn't worked out, since that depends on each person's plan.
    /// </summary>
    public static JsonObject Summary(EngineeringRun run, DateTime now)
    {
        var workers = run.Attempts.Where(a => a.WorkerId != EngineeringScheduler.Host).ToList();
        var worked = workers.Where(a => a.StartedAt != null && a.SubmittedAt != null).Sum(a => (a.SubmittedAt!.Value - a.StartedAt!.Value).TotalMinutes);
        return new JsonObject
        {
            ["minutes"] = run.StartedAt is { } from ? Math.Round(((run.EndedAt ?? now) - from).TotalMinutes, 1) : null,
            ["workerMinutes"] = Math.Round(worked, 1),
            ["tasks"] = run.Tasks.Count(t => t.Kind == TaskKind.Implementation),
            ["tasksDone"] = run.Tasks.Count(t => t.Kind == TaskKind.Implementation && t.Status == WorkStatus.Accepted),
            ["sessions"] = workers.Count(a => a.StartedAt != null),
            ["givenOutAgain"] = workers.Count(a => a.Number > 1),
            ["interrupted"] = workers.Count(a => a.Status == AttemptStatus.Interrupted),
            ["failed"] = workers.Count(a => a.Status == AttemptStatus.Failed),
            ["questions"] = run.Questions.Count,
            ["yourDecisions"] = run.Interventions,
            ["mendings"] = run.FixRound,
            ["planChanges"] = Math.Max(0, run.PlanRevision - 1),
            ["checkRuns"] = run.Evidence.Count,
            ["checkRunsPassed"] = run.Evidence.Count(e => e.Outcome == CheckOutcome.Passed),
            ["tokens"] = Tokens(run, workers),
            ["usage"] = Usage(run, workers),
        };
    }

    /// <summary>The sessions that took part, whose agent doesn't say what they used (or which were gone before anyone looked).</summary>
    private static int Uncounted(EngineeringRun run, List<EngineeringAttempt> workers) =>
        workers.Where(a => a.StartedAt != null).Select(a => a.SessionId).OfType<string>().Distinct().Count(s => run.Usage.All(u => u.Session != s));

    private static JsonObject? Tokens(EngineeringRun run, List<EngineeringAttempt> workers)
    {
        if (run.Usage.Count == 0) return null;
        return new JsonObject
        {
            ["sent"] = run.Usage.Sum(u => u.Sent), ["cached"] = run.Usage.Sum(u => u.Cached), ["written"] = run.Usage.Sum(u => u.Written),
            ["total"] = run.Usage.Sum(u => u.Sent + u.Written), ["sessions"] = run.Usage.Count, ["notCounted"] = Uncounted(run, workers),
            ["bySession"] = new JsonArray([.. run.Usage.Select(u => (JsonNode)new JsonObject
            {
                ["role"] = u.Role, ["agent"] = u.Agent, ["lead"] = u.Lead, ["sent"] = u.Sent, ["cached"] = u.Cached, ["written"] = u.Written,
            })]),
        };
    }

    /// <summary>What the run used, in a sentence that also says what isn't in it.</summary>
    private static string Usage(EngineeringRun run, List<EngineeringAttempt> workers)
    {
        if (run.Usage.Count == 0) return "not known to LlamaTree: see each agent's own account of what it used";
        static string N(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        var (sent, cached, written, missing) = (run.Usage.Sum(u => u.Sent), run.Usage.Sum(u => u.Cached), run.Usage.Sum(u => u.Written), Uncounted(run, workers));
        return $"{N(sent + written)} tokens: {N(sent)} sent to the models ({N(cached)} of them read from cache) and {N(written)} written by them, in {run.Usage.Count} session{(run.Usage.Count == 1 ? "" : "s")}, "
             + "as their agents' own transcripts tell it"
             + (run.Usage.Any(u => u.Lead) ? "; the lead's session is counted from when the run began" : "")
             + (missing > 0 ? $"; {missing} session{(missing == 1 ? " isn't" : "s aren't")} counted, whose agent doesn't say" : "")
             + ". What it cost isn't worked out: that depends on your plan.";
    }

    /// <summary>The lead's Run panel: where the run stands, then each task with who has it and what came of it, then what the checks came to.</summary>
    public static JsonObject Panel(EngineeringRun run)
    {
        var status = EngineeringScheduler.Status(run);
        var place = Place(run);
        var needs = NeedsPerson(run);
        var details = new StringBuilder("**The goal**\n\n" + Clip(run.Goal, 3000));
        details.Append("\n\n**Who takes part**\n\n" + string.Join("\n", run.Roles.Select(r => $"- {r.Title} ({r.Command}){(r.Max > 1 ? $", up to {r.Max} at once" : "")}: {(r.Reviews ? "reviews, changes no files" : "writes, in a worktree of its own")}")));
        details.Append("\n\n**The checks LlamaTree runs**\n\n" + (run.Checks.Sum(c => c.Steps.Count) == 0 ? "None." : string.Join("\n", run.Checks.SelectMany(c => c.Steps).Select(s => $"- `{Line(s)}`"))));
        if (run.Preflight != null)
            details.Append("\n\n**The checks, tried before the work came in**\n\n" + string.Join("\n", Preflight(run).Select(p => $"- {(p.Tone == "danger" ? "**Look at this.** " : "")}{Clip(p.Text, 600)}")));
        foreach (var q in run.Questions.Where(q => q.Status == EngineeringQuestion.Open))
            details.Append($"\n\n**Asked of you** ({run.TaskOf(run.Attempt(q.AttemptId)?.TaskId)?.Title})\n\n{Clip(q.Text, 2000)}");
        if (Result(run) is { } result)
            details.Append($"\n\n**The result**\n\n"
                + (result.Accepted.Count == 0 ? "Verified." : "Not verified: accepted as it is.\n\n" + string.Join("\n", result.Accepted.Select(a => "- " + Clip(a, 400))) + "\n\n")
                + $" Commit `{result.Commit}`, kept in this repository and on no branch of yours. To take it, on the branch the run started from: `{Take(result.Commit)}`."
                + " If Git refuses, the branch has moved since the run began, and what a merge would make was never checked."
                + (result.Tree != null ? $" Afterwards `git rev-parse HEAD^{{tree}}` prints `{result.Tree}`, the files the checks ran on." : "")
                + (run.Landings.LastOrDefault() is { } landing ? $"\n\n**Against your branch as it was at {landing.Tip[..Math.Min(10, landing.Tip.Length)]}**\n\n{Clip(landing.Note, 1500)}"
                    + (landing is { Takeable: true, Outcome: LandingOutcome.Passed } ? $" To take that: `{Take(landing.Commit!)}`." : "") : ""));

        var first = new JsonObject
        {
            ["key"] = "Run",
            ["title"] = Clip(run.Goal.Split('\n')[0], 120),
            ["subtitle"] = char.ToUpperInvariant(place[0]) + place[1..] + (needs ? ". Open Engineering run › Manage in this session's menu." : "."),
            ["details"] = Clip(details.ToString(), PanelSpec.MaxDetails),
        };
        if (needs) first["badges"] = new JsonArray(new JsonObject { ["text"] = "Your decision", ["tone"] = "warning" });
        var items = new JsonArray { first };
        foreach (var t in run.Tasks.Take(PanelSpec.MaxItems - 20))
        {
            var a = run.Attempt(t.CurrentAttemptId);
            var (label, tone) = t.Status switch
            {
                WorkStatus.Accepted when t.Exception != null => ("Accepted as it is", "warning"),
                WorkStatus.Accepted when t.Kind == TaskKind.Review && a?.Verdict == EngineeringScheduler.Findings => ("Found something", "warning"),
                WorkStatus.Accepted => ("Done", "success"),
                WorkStatus.Running or WorkStatus.Reserved => ("Working", "info"),
                WorkStatus.Submitted => ("Handed in", "info"),
                WorkStatus.Blocked => ("Needs your answer", "warning"),
                WorkStatus.Failed => ("Failed", "danger"),
                WorkStatus.Interrupted => ("Interrupted", "danger"),
                WorkStatus.Cancelled => ("Stopped", "neutral"),
                _ => ("Waiting", "neutral"),
            };
            var kind = t.Kind switch { TaskKind.Integration => "Combine", TaskKind.Verification => "Checks", TaskKind.Review => "Review", TaskKind.Fix => "Mend", _ => "Task" };
            var item = new JsonObject
            {
                ["key"] = kind,
                ["title"] = Clip(t.Title, 150),
                ["subtitle"] = Clip(string.Join(" · ", new[] { Worker(run, t), t.Exception != null ? "accepted because: " + t.Exception : t.Note }.Where(s => !string.IsNullOrEmpty(s))), 300),
                ["badges"] = new JsonArray(new JsonObject { ["text"] = label, ["tone"] = tone }),
            };
            if (a?.Summary is { Length: > 0 } summary) item["details"] = Clip(summary, PanelSpec.MaxDetails);
            items.Add(item);
        }
        foreach (var e in run.Evidence.TakeLast(10))
            items.Add(new JsonObject
            {
                ["key"] = "Result",
                ["title"] = Clip(run.Checks.FirstOrDefault(c => c.Id == e.ProfileId)?.Name ?? e.ProfileId, 150),
                ["subtitle"] = Clip($"{e.Note ?? e.Outcome} · on {e.CandidateCommit[..Math.Min(10, e.CandidateCommit.Length)]}", 300),
                ["time"] = e.At.ToString("o"),
                ["badges"] = new JsonArray(new JsonObject { ["text"] = e.Outcome == CheckOutcome.Passed ? "Passed" : e.Outcome == CheckOutcome.Failed ? "Failed" : "Not a pass", ["tone"] = e.Outcome == CheckOutcome.Passed ? "success" : "danger" }),
            });
        var working = run.Tasks.Count(t => t.Status is WorkStatus.Running or WorkStatus.Reserved);
        return new JsonObject
        {
            ["id"] = PanelId,
            ["title"] = "Run",
            ["subtitle"] = Clip($"Engineering run · {place}", 120),
            ["badge"] = needs ? new JsonObject { ["text"] = "Your decision", ["tone"] = "warning" }
                : status == RunStatus.Verified ? new JsonObject { ["text"] = "Verified", ["tone"] = "success" }
                : working > 0 ? new JsonObject { ["text"] = $"{working} working", ["tone"] = "info" } : null,
            ["items"] = items,
        };
    }

    // ---------------------------------------------------------------- what the person chose for a new run

    /// <summary>A check's command as it was written.</summary>
    public static string Line(CheckStep s) => string.Join(' ', new[] { s.Executable }.Concat(s.Arguments).Select(p => p.Length == 0 || p.Any(char.IsWhiteSpace) ? $"\"{p}\"" : p));

    /// <summary>
    /// A command line as a program and its arguments: split at spaces, with "double quotes" keeping a part together.
    /// No shell reads it, so what only a shell understands is refused rather than handed to the program as an argument.
    /// Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    public static CheckStep Step(string line, int timeoutSeconds)
    {
        var parts = new List<string>();
        var part = new StringBuilder();
        var (quoted, any) = (false, false);
        foreach (var c in line.Trim())
        {
            if (c == '"') { quoted = !quoted; any = true; }
            else if (char.IsWhiteSpace(c) && !quoted) { if (any) parts.Add(part.ToString()); part.Clear(); any = false; }
            else { part.Append(c); any = true; }
        }
        if (quoted) throw new ArgumentException($"A quote isn't closed in the check \"{line.Trim()}\".");
        if (any) parts.Add(part.ToString());
        if (parts.Count == 0 || parts[0].Length == 0) throw new ArgumentException("A check needs a command.");
        if (parts.FirstOrDefault(p => p is "&&" or "||" or "|" or ";" or ">" or ">>" or "<" or "&" or "2>&1") is { } shell)
            throw new ArgumentException($"The check \"{line.Trim()}\" uses \"{shell}\", which only a shell understands. Each line is one command, run as written: put each command on a line of its own.");
        if (line.Any(c => char.IsControl(c) && c != '\t')) throw new ArgumentException("A check's command has a character that can't be typed.");
        return new CheckStep { Executable = parts[0], Arguments = parts[1..], TimeoutSeconds = timeoutSeconds }.Recognised();
    }

    /// <summary>
    /// What the window sent for a new run, as the run's start: the goal, one role that writes (one to three sessions of
    /// one agent) and optionally one that reviews, and the checks, a command a line. <paramref name="installed"/>: the ids
    /// of the agents that can be started here. Throws <see cref="ArgumentException"/> in words for the person.
    /// </summary>
    public static EngineeringStart Start(JsonElement msg, IReadOnlyCollection<string> installed)
    {
        static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        static int Number(JsonElement e, string name, int otherwise, int min, int max) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? Math.Clamp(n, min, max) : otherwise;
        string Command(string id, string what)
        {
            var agent = Agents.All.FirstOrDefault(a => a.Id == id) ?? throw new ArgumentException($"Pick the AI that {what}.");
            return installed.Contains(agent.Id) ? agent.Programs[0] : throw new ArgumentException($"{agent.Name} isn't installed here, so it can't take part.");
        }

        var goal = Text(msg, "goal");
        if (goal.Length == 0) throw new ArgumentException("Say what the run is to do.");
        if (goal.Length > MaxGoal) throw new ArgumentException($"The goal can be up to {MaxGoal} characters.");
        var roles = new List<EngineeringRole>
        {
            new() { Id = "developer", Title = "Developer", Command = Command(Text(msg, "writer"), "writes"), Writes = true, Max = Number(msg, "writers", 1, 1, MaxWriters) },
        };
        if (Text(msg, "reviewer") is { Length: > 0 } reviewer)
        {
            roles.Add(new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = Command(reviewer, "reviews"), Reviews = true });
            // A second, independent review of the same candidate: the two can't message each other until both are in.
            if (Text(msg, "reviewer2") is { Length: > 0 } second)
                roles.Add(new EngineeringRole { Id = "reviewer-2", Title = "Second reviewer", Command = Command(second, "reviews as well"), Reviews = true });
        }

        var timeout = Number(msg, "checkMinutes", 10, 1, 120) * 60;
        var steps = Text(msg, "checks").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => Step(l, timeout)).ToList();
        if (steps.Count == 0) throw new ArgumentException("Give at least one check, such as the command that runs the tests: it's what LlamaTree verifies the result with.");
        if (steps.Count > MaxChecks) throw new ArgumentException($"A run can have up to {MaxChecks} checks.");
        var limits = new EngineeringLimits { MaxActive = Number(msg, "atOnce", 2, 1, 4), TaskMinutes = Number(msg, "taskMinutes", 45, 5, 240) };
        var constraints = Text(msg, "constraints").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(20).Select(l => Clip(l, 500)).ToList();
        var choose = msg.ValueKind == JsonValueKind.Object && msg.TryGetProperty("workersChoose", out var wc) && wc.ValueKind == JsonValueKind.True;
        return new EngineeringStart(goal, roles, [new CheckProfile { Id = "checks", Name = "Checks", Steps = steps }], limits, constraints, choose);
    }
}
