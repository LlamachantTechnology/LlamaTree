using System.Text.Json;
using System.Text.Json.Serialization;
using LlamaTree.Platform;
using LlamaTree.Sessions;

namespace LlamaTree.Teams;

/// <summary>One participant of a workflow: a role, what it does, and which AI takes it.</summary>
internal sealed class WorkflowRole
{
    /// <summary>The AI is another than the session's own, picked from those installed when the workflow starts.</summary>
    public const string Other = "other";

    /// <summary>Its id in the workflow: "lead", or "r1", "r2"…</summary>
    public string Id { get; set; } = "";
    /// <summary>What it's called: "Code reviewer".</summary>
    public string Title { get; set; } = "";
    /// <summary>What it does, as it is told: "reviews the changes for bugs, risks and missed requirements".</summary>
    public string? Does { get; set; }
    /// <summary>
    /// Its AI: null for the session's own (always so for the lead), <see cref="Other"/> for another installed one, or a
    /// command, an agent's with any options ("codex", "claude --model opus").
    /// </summary>
    public string? Agent { get; set; }
    /// <summary>The session the person talks to. Exactly one role leads.</summary>
    public bool Lead { get; set; }
}

/// <summary>What one participant does in a step.</summary>
internal sealed class WorkflowPart
{
    /// <summary>Reads only; changes files in the folder the team shares; or changes files in a worktree of its own.</summary>
    public const string Read = "read", Write = "write", Apart = "apart";

    /// <summary>The role (<see cref="WorkflowRole.Id"/>) that acts.</summary>
    public string Role { get; set; } = "";
    /// <summary>What it's asked to do in this step, in the designer's words.</summary>
    public string Do { get; set; } = "";
    public string Access { get; set; } = Read;
    /// <summary>Whether it's given the changes so far (a snapshot of the lead's folder).</summary>
    public bool Changes { get; set; } = true;
    /// <summary>Whether its answer ends in a verdict (clean, or findings), which a loop or a skipped step goes by.</summary>
    public bool Verdict { get; set; }
}

/// <summary>One column of a workflow: the parts that happen at the same time, or a pause for the person.</summary>
internal sealed class WorkflowStep
{
    public const string Work = "work", Pause = "pause";
    /// <summary>Skipped when the last verdicts were all clean; or when no file has changed since the task began.</summary>
    public const string IfClean = "clean", IfUnchanged = "unchanged";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = Work;
    /// <summary>Who does what, all at the same time. Empty for a pause.</summary>
    public List<WorkflowPart> Parts { get; set; } = [];
    /// <summary>For a pause: what the person decides.</summary>
    public string? Ask { get; set; }
    public string? SkipIf { get; set; }
}

/// <summary>
/// Steps repeated: <see cref="From"/> to <see cref="To"/> run again and again, at most <see cref="Max"/> times, and stop
/// as soon as the latest verdicts are all clean (looked at before each pass, and after each step that gives verdicts).
/// </summary>
internal sealed class WorkflowLoop
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public int Max { get; set; } = 2;
}

/// <summary>
/// A way for a team of AIs to work on a task, saved to be used again: who takes part, and the steps in order. Each step's
/// parts happen at the same time; a step waits for the one before. LlamaTree keeps the place (see <see cref="TeamRunner"/>).
/// </summary>
internal sealed class Workflow
{
    public const int MaxRoles = 9, MaxSteps = 30, MaxName = 60, MaxAbout = 300, MaxDoes = 400, MaxDo = 1500, MaxPasses = 10, MaxMinutes = 240;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public List<WorkflowRole> Roles { get; set; } = [];
    public List<WorkflowStep> Steps { get; set; } = [];
    public List<WorkflowLoop> Loops { get; set; } = [];
    /// <summary>How long one participant may take over one step, in minutes.</summary>
    public int Minutes { get; set; } = 45;
    /// <summary>The collaborators' sessions are closed once the last step is done (their conversations and worktrees are kept).</summary>
    public bool CloseWhenDone { get; set; }
    /// <summary>One that comes with LlamaTree: it can be copied, not changed.</summary>
    public bool BuiltIn { get; set; }

    [JsonIgnore] public WorkflowRole LeadRole => Roles.First(r => r.Lead);
    public WorkflowRole? Role(string id) => Roles.FirstOrDefault(r => r.Id == id);
    public int IndexOf(string stepId) => Steps.FindIndex(s => s.Id == stepId);
    /// <summary>The loop <paramref name="step"/> (an index) is in, or null.</summary>
    public WorkflowLoop? LoopOf(int step) => Loops.FirstOrDefault(l => IndexOf(l.From) <= step && step <= IndexOf(l.To));

    public Workflow Copy() => JsonSerializer.Deserialize<Workflow>(JsonSerializer.Serialize(this, Json), Json)!;

    /// <summary>The workflow in <paramref name="e"/>, checked and tidied. Throws <see cref="ArgumentException"/>, in words for the person.</summary>
    public static Workflow Read(JsonElement e)
    {
        Workflow? w;
        try { w = e.ValueKind == JsonValueKind.Object ? e.Deserialize<Workflow>(Json) : null; }
        catch (JsonException) { w = null; }
        if (w == null) throw new ArgumentException("The workflow isn't described in a form LlamaTree can read.");
        w.BuiltIn = false;
        return w.Check();
    }

    private static string Line(string? s, int max, string what)
    {
        s = (s ?? "").Trim();
        if (s.Length > max) throw new ArgumentException($"{what} can be up to {max} characters.");
        if (s.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) throw new ArgumentException($"{what} is plain text.");
        return s.ReplaceLineEndings("\n");
    }

    /// <summary>Checks the workflow can run, and tidies its text and ids. Returns itself.</summary>
    public Workflow Check()
    {
        Name = Line(Name, MaxName, "A workflow's name").Replace('\n', ' ');
        if (Name.Length == 0) throw new ArgumentException("Give the workflow a name.");
        About = Line(About, MaxAbout, "A workflow's description") is { Length: > 0 } about ? about : null;
        Minutes = Math.Clamp(Minutes <= 0 ? 45 : Minutes, 1, MaxMinutes);
        Roles ??= [];
        Steps ??= [];
        Loops ??= [];

        if (Roles.Count(r => r.Lead) != 1) throw new ArgumentException("A workflow has one lead: the session you give the task to.");
        if (Roles.Count < 2) throw new ArgumentException("Add at least one collaborator beside the lead.");
        if (Roles.Count > MaxRoles) throw new ArgumentException($"A workflow can have up to {MaxRoles - 1} collaborators beside the lead.");
        var n = 0;
        foreach (var r in Roles)
        {
            r.Title = Line(r.Title, MaxName, "A role's name").Replace('\n', ' ');
            if (r.Title.Length == 0) throw new ArgumentException("Give each participant a role.");
            r.Does = Line(r.Does, MaxDoes, "What a role does") is { Length: > 0 } does ? does.Replace('\n', ' ') : null;
            r.Agent = string.IsNullOrWhiteSpace(r.Agent) || r.Lead ? null : r.Agent.Trim();
            if (r.Agent != null && r.Agent != WorkflowRole.Other)
            {
                if (Agents.For(r.Agent) == null) throw new ArgumentException($"\"{r.Agent}\" isn't an AI agent LlamaTree can start as a collaborator.");
                if (r.Agent.Any(char.IsControl) || r.Agent.Length > 200) throw new ArgumentException("A collaborator's command is one short line.");
            }
        }
        // Ids are the lead's "lead" and the others' "r1", "r2"…, whatever they were given: parts follow their role.
        var renamed = new Dictionary<string, string>();
        foreach (var r in Roles)
        {
            var id = r.Lead ? "lead" : "r" + ++n;
            if (!string.IsNullOrEmpty(r.Id) && !renamed.TryAdd(r.Id, id)) throw new ArgumentException("Two participants have the same id.");
            if (string.IsNullOrEmpty(r.Id)) renamed[id] = id;
            r.Id = id;
        }

        if (Steps.Count == 0) throw new ArgumentException("Add at least one step.");
        if (Steps.Count > MaxSteps) throw new ArgumentException($"A workflow can have up to {MaxSteps} steps.");
        var stepIds = new Dictionary<string, string>();
        n = 0;
        foreach (var s in Steps)
        {
            var id = "s" + ++n;
            if (!string.IsNullOrEmpty(s.Id) && !stepIds.TryAdd(s.Id, id)) throw new ArgumentException("Two steps have the same id.");
            if (string.IsNullOrEmpty(s.Id)) stepIds[id] = id;
            s.Id = id;
            s.Name = Line(s.Name, MaxName, "A step's name").Replace('\n', ' ');
            if (s.Name.Length == 0) s.Name = s.Kind == WorkflowStep.Pause ? "You decide" : $"Step {n}";
            s.Parts ??= [];
            if (s.Kind == WorkflowStep.Pause)
            {
                s.Parts = [];
                s.Ask = Line(s.Ask, MaxDo, "What a pause asks") is { Length: > 0 } ask ? ask : "Decide how to carry on.";
                s.SkipIf = null;
                continue;
            }
            if (s.Kind != WorkflowStep.Work) throw new ArgumentException($"There's no kind of step called \"{s.Kind}\".");
            s.Ask = null;
            if (s.SkipIf is not (null or WorkflowStep.IfClean or WorkflowStep.IfUnchanged))
                s.SkipIf = string.IsNullOrWhiteSpace(s.SkipIf) ? null : throw new ArgumentException($"A step can't be skipped \"{s.SkipIf}\".");
            if (s.Parts.Count == 0) throw new ArgumentException($"Nobody acts in the step \"{s.Name}\": give someone a part in it, or remove it.");
            foreach (var p in s.Parts)
            {
                if (!renamed.TryGetValue(p.Role ?? "", out var role)) throw new ArgumentException($"The step \"{s.Name}\" has a part for someone who isn't in the workflow.");
                p.Role = role;
                p.Do = Line(p.Do, MaxDo, "What a participant is asked");
                if (p.Do.Length == 0) throw new ArgumentException($"Say what {Role(role)!.Title} does in the step \"{s.Name}\".");
                if (p.Access is not (WorkflowPart.Read or WorkflowPart.Write or WorkflowPart.Apart)) throw new ArgumentException($"There's no access called \"{p.Access}\".");
                // The lead works in its own folder, the one the team shares.
                if (role == "lead" && p.Access == WorkflowPart.Apart) p.Access = WorkflowPart.Write;
                if (p.Access != WorkflowPart.Read) p.Verdict = false;
            }
            if (s.Parts.GroupBy(p => p.Role).Any(g => g.Count() > 1)) throw new ArgumentException($"Someone has two parts in the step \"{s.Name}\": put them in one.");
            // Two that change files in the same folder at the same time would collide.
            if (s.Parts.Count(p => p.Access == WorkflowPart.Write) > 1)
                throw new ArgumentException($"In the step \"{s.Name}\" more than one participant changes files in the shared folder at the same time. Give all but one a worktree of their own, or put them in separate steps.");
        }

        foreach (var l in Loops)
        {
            if (!stepIds.TryGetValue(l.From ?? "", out var from) || !stepIds.TryGetValue(l.To ?? "", out var to)) throw new ArgumentException("A repeat names a step that isn't in the workflow.");
            (l.From, l.To) = (from, to);
            if (IndexOf(l.From) > IndexOf(l.To)) (l.From, l.To) = (l.To, l.From);
            l.Max = Math.Clamp(l.Max, 1, MaxPasses);
        }
        Loops = [.. Loops.OrderBy(l => IndexOf(l.From))];
        for (var i = 1; i < Loops.Count; i++)
            if (IndexOf(Loops[i].From) <= IndexOf(Loops[i - 1].To)) throw new ArgumentException("Two repeats overlap: a step can be in one repeat only.");
        foreach (var l in Loops)
        {
            var steps = Steps.Skip(IndexOf(l.From)).Take(IndexOf(l.To) - IndexOf(l.From) + 1).ToList();
            if (steps.Any(s => s.Kind == WorkflowStep.Pause)) throw new ArgumentException("A repeat can't hold a pause: put the pause before or after it.");
        }
        return this;
    }

    /// <summary>The steps in a line each, for a briefing: "1. Review — Codex (Code reviewer)".</summary>
    public string Outline(Func<WorkflowRole, string> name)
    {
        var lines = new List<string>();
        for (var i = 0; i < Steps.Count; i++)
        {
            var s = Steps[i];
            var text = s.Kind == WorkflowStep.Pause
                ? $"{i + 1}. {s.Name}: a pause for the person to decide"
                : $"{i + 1}. {s.Name}: {string.Join(" and ", s.Parts.Select(p => Role(p.Role) is { } r ? name(r) : p.Role))}" +
                  (s.Parts.Count > 1 ? ", at the same time" : "") +
                  (s.SkipIf == WorkflowStep.IfClean ? " (skipped when the last review found nothing)" : s.SkipIf == WorkflowStep.IfUnchanged ? " (skipped when no file has changed)" : "");
            if (Loops.FirstOrDefault(l => l.To == s.Id) is { } loop)
                text += $"\n   Steps {IndexOf(loop.From) + 1} to {i + 1} repeat until the reviewers find nothing more, at most {(loop.Max == 1 ? "once" : loop.Max + " times")}.";
            lines.Add(text);
        }
        return string.Join('\n', lines);
    }
}

/// <summary>The workflows that come with LlamaTree. Each can be copied in the designer and changed.</summary>
internal static class BuiltInWorkflows
{
    private const string ReviewDo =
        "Review the changes made for this task, in your role. Reply with your findings, most serious first: for each, the file and line, what is wrong and why it matters, and how sure you are. Say plainly if you found nothing wrong.";
    private const string RecheckDo =
        "This is the recheck: your findings were answered, and the changes updated. Check that what was confirmed is fixed and that nothing new broke. Reply with, for each of your findings, whether it's resolved; any you still stand by, with your reasons; and anything new you found.";
    private const string FixDo =
        "Fix the issues you confirm among the findings. Where you disagree with one, don't change it: say why. Hand in what you fixed, what you left and why, and which checks you ran.";
    private const string ReportDo =
        "Report to the person: what changed, what each reviewer found (say who), what was fixed, which checks ran and how they went, and what remains unresolved.";

    private static WorkflowRole Lead(string title = "Lead developer", string does = "leads the work: makes the main changes, and reports back to the person") =>
        new() { Id = "lead", Title = title, Does = does, Lead = true };

    private static WorkflowRole Other(string id, string title, string does) => new() { Id = id, Title = title, Does = does, Agent = WorkflowRole.Other };

    private static WorkflowPart Part(string role, string access, string what, bool verdict = false, bool changes = true) =>
        new() { Role = role, Access = access, Do = what, Verdict = verdict, Changes = changes };

    private static WorkflowStep Step(string id, string name, params WorkflowPart[] parts) => new() { Id = id, Name = name, Parts = [.. parts] };

    public static readonly IReadOnlyList<Workflow> All = Build();

    private static List<Workflow> Build()
    {
        const string reviewer = "reviews the changes for bugs, risks and missed requirements, and changes no files";
        List<Workflow> all =
        [
            new()
            {
                Id = "review", Name = "Write, review, fix",
                About = "The lead makes the change. Another AI reviews a snapshot of it. The lead fixes what's confirmed, and the reviewer rechecks once.",
                Roles = [Lead(), Other("r1", "Code reviewer", reviewer)],
                Steps =
                [
                    Step("write", "Write", Part("lead", WorkflowPart.Write, "Make the change the task asks for. Hand in what you changed (the files), and which checks you ran.")),
                    Step("review", "Review", Part("r1", WorkflowPart.Read, ReviewDo, verdict: true)),
                    Step("fix", "Fix", Part("lead", WorkflowPart.Write, FixDo)),
                    Step("recheck", "Recheck", Part("r1", WorkflowPart.Read, RecheckDo, verdict: true)),
                    Step("report", "Report", Part("lead", WorkflowPart.Read, ReportDo + " Take disagreements that remain to the person rather than round again.", changes: false)),
                ],
                Loops = [new() { From = "fix", To = "recheck", Max = 1 }],
            },
            new()
            {
                Id = "compare", Name = "Compare approaches",
                About = "Each AI proposes an approach on its own, and nothing is edited. You choose one, and the lead carries it out.",
                Roles = [Lead(), Other("r1", "Second opinion", "proposes its own approach, independently")],
                Steps =
                [
                    Step("propose", "Propose",
                        Part("lead", WorkflowPart.Read, "Work out your own approach to the task. Don't edit, create or delete any file yet. Hand in your approach: the main steps and the files they touch, its trade-offs and risks, and how you'd check it works.", changes: false),
                        Part("r1", WorkflowPart.Read, "Propose an approach to this task. Do not run anything that changes the project: this step only compares approaches, and the person picks one before anything is changed. You may read the code. Reply with: your approach in a few sentences; the main steps and the files they touch; its trade-offs and risks; and how you'd check it works.", changes: false)),
                    new() { Id = "choose", Name = "You choose", Kind = WorkflowStep.Pause, Ask = "Set out the approaches for the person (your own included, each attributed to who proposed it) with their trade-offs, and say which you'd pick. They choose before any file changes." },
                    Step("build", "Build", Part("lead", WorkflowPart.Write, "Carry out the approach the person chose. Then report to them: what changed, and which checks ran and how they went.")),
                ],
            },
            new()
            {
                Id = "parallel", Name = "Work in parallel",
                About = "The lead splits the task into pieces that don't overlap. Another AI works on its piece in a worktree of its own while the lead does the rest, and the lead brings the results together.",
                Roles = [Lead(), Other("r1", "Implementer", "writes its piece of the change")],
                Steps =
                [
                    Step("split", "Split", Part("lead", WorkflowPart.Read, "Split the task into distinct pieces that can be worked on at the same time: one for each collaborator, and one for yourself. Hand them in as assignments (for each: to, the collaborator's name; work, its piece, written to make sense on its own). A collaborator's worktree is made from this folder's current commit, so commit first if it needs your uncommitted changes.", changes: false)),
                    Step("work", "Work",
                        Part("lead", WorkflowPart.Write, "Do your own piece of the task."),
                        Part("r1", WorkflowPart.Apart, "Do your piece of the task, and keep to it. Commit your work on your branch when it's done. Reply with what you changed (the files, your branch and commit), which checks you ran and how they went, and anything left open.")),
                    Step("merge", "Bring together", Part("lead", WorkflowPart.Write, "Bring each collaborator's changes into this folder (merge or cherry-pick its branch, or apply its snapshot's diff), run the checks, and report to the person.")),
                ],
            },
            new()
            {
                Id = "sequence", Name = "Plan, build, review",
                About = "One AI plans, the lead builds from the plan, and another AI reviews the result: each with the output of the one before.",
                Roles = [Lead(), Other("r1", "Planner", "plans the change before anything is written, and changes no files"), Other("r2", "Code reviewer", reviewer)],
                Steps =
                [
                    Step("plan", "Plan", Part("r1", WorkflowPart.Read, "Plan how to do this task. Read the code you need to. Reply with the plan: the steps in order, the files each touches, the risks, and how to check the result.", changes: false)),
                    Step("build", "Build", Part("lead", WorkflowPart.Write, "Carry out the plan. Where you depart from it, say why. Hand in what you changed (the files), and which checks you ran.")),
                    Step("review", "Review", Part("r2", WorkflowPart.Read, ReviewDo, verdict: true)),
                    Step("report", "Report", Part("lead", WorkflowPart.Write, "Fix what you confirm among the review's findings, then report to the person: " + ReportDo[(ReportDo.IndexOf(':') + 2)..])),
                ],
            },
            new()
            {
                Id = "tested", Name = "Write, test, review until clean",
                About = "The lead writes, another AI writes the tests, and two reviewers read the code and the tests at the same time. Fixes and rechecks repeat until the reviewers find nothing more, three times at most.",
                Roles =
                [
                    Lead(),
                    Other("r1", "Test writer", "writes or updates the tests for the change, and runs them"),
                    Other("r2", "Code reviewer", reviewer),
                    Other("r3", "Test reviewer", "reviews the tests (what they cover, what they miss, whether they would catch a regression), and changes no files"),
                ],
                Steps =
                [
                    Step("write", "Write", Part("lead", WorkflowPart.Write, "Make the change the task asks for. Hand in what you changed (the files), and which checks you ran.")),
                    Step("tests", "Tests", Part("r1", WorkflowPart.Write, "Write or update the tests for this change, in this folder, and run them. Reply with what you changed (the files), which checks you ran and how they went, and anything left open.")),
                    Step("review", "Review", Part("r2", WorkflowPart.Read, ReviewDo, verdict: true), Part("r3", WorkflowPart.Read, ReviewDo, verdict: true)),
                    Step("fix", "Fix", Part("lead", WorkflowPart.Write, FixDo)),
                    Step("recheck", "Recheck", Part("r2", WorkflowPart.Read, RecheckDo, verdict: true), Part("r3", WorkflowPart.Read, RecheckDo, verdict: true)),
                    Step("report", "Report", Part("lead", WorkflowPart.Read, ReportDo + " Take disagreements that remain to the person.", changes: false)),
                ],
                Loops = [new() { From = "fix", To = "recheck", Max = 3 }],
            },
        ];
        foreach (var w in all)
        {
            var id = w.Id;
            w.Check();
            (w.Id, w.BuiltIn) = (id, true);
        }
        return all;
    }
}

/// <summary>
/// The workflows a session can run: LlamaTree's own, then the person's, kept in workflows.json. Thread safe;
/// <see cref="Changed"/> is raised after the lock is released.
/// </summary>
internal sealed class WorkflowStore
{
    public const int MaxSaved = 100;

    private readonly Lock gate = new();
    private readonly List<Workflow> saved = [];
    private readonly string? path;

    /// <param name="path">workflows.json, or null to keep nothing (tests).</param>
    public WorkflowStore(string? path)
    {
        this.path = path;
        if (path == null) return;
        foreach (var w in (JsonFile.Read<List<Workflow?>>(path, Workflow.Json) ?? []).OfType<Workflow>())
        {
            var id = w.Id;
            try { w.Check(); }
            catch (ArgumentException) { continue; }   // one that can't run any more (its agent is gone, say) isn't offered
            (w.Id, w.BuiltIn) = (id, false);
            if (!string.IsNullOrEmpty(id) && Get(id) == null) saved.Add(w);
        }
    }

    public event Action? Changed;

    public List<Workflow> All()
    {
        lock (gate) return [.. BuiltInWorkflows.All, .. saved];
    }

    public Workflow? Get(string? id)
    {
        lock (gate) return BuiltInWorkflows.All.FirstOrDefault(w => w.Id == id) ?? saved.FirstOrDefault(w => w.Id == id);
    }

    /// <summary>
    /// Keeps <paramref name="w"/> (already checked): in place of the saved one with its id, or as a new one when it has
    /// none or LlamaTree's own (a changed built-in is saved as a copy). Returns it as kept.
    /// </summary>
    public Workflow Save(Workflow w)
    {
        lock (gate)
        {
            var at = saved.FindIndex(x => x.Id == w.Id);
            if (at < 0)
            {
                if (saved.Count >= MaxSaved) throw new ArgumentException($"There can be up to {MaxSaved} saved workflows: delete one first.");
                w.Id = "w" + Guid.NewGuid().ToString("N")[..10];
            }
            // Names tell them apart in the list.
            var name = w.Name;
            for (var n = 2; BuiltInWorkflows.All.Concat(saved).Any(x => x.Id != w.Id && string.Equals(x.Name, w.Name, StringComparison.OrdinalIgnoreCase)); n++)
                w.Name = $"{name} {n}";
            w.BuiltIn = false;
            if (at < 0) saved.Add(w); else saved[at] = w;
            Write();
        }
        Changed?.Invoke();
        return w;
    }

    public bool Delete(string id)
    {
        lock (gate)
        {
            if (saved.RemoveAll(w => w.Id == id) == 0) return false;
            Write();
        }
        Changed?.Invoke();
        return true;
    }

    private void Write()
    {
        if (path == null) return;
        try
        {
            PrivateFiles.CreateDirectory(Path.GetDirectoryName(path)!);
            JsonFile.Write(path, JsonSerializer.Serialize(saved, Workflow.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It's there until LlamaTree closes; it just won't be back after a restart.
        }
    }
}
