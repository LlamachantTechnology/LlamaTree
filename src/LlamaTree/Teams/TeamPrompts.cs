using System.Text;

namespace LlamaTree.Teams;

/// <summary>
/// What a team's participants are told: the lead's briefing, each collaborator's hand-off, and what the lead reads back.
/// Hand-offs are typed into terminals, so they're plain text within <see cref="Relay.SessionControl.MaxPrompt"/>; what's
/// longer than its share is cut, with the file that holds the whole of it (see <see cref="TeamRunner"/>).
/// </summary>
internal static class TeamPrompts
{
    public const int MaxTask = 2000, MaxNotes = 1500, MaxPreceding = 2400, MaxSummary = 1000, MaxResult = 6000, MaxPiece = 2000, MaxLeadBack = 12_000;

    /// <summary>What a hand-off starts with, followed by its marker: how a collaborator's answer is matched to what it was asked.</summary>
    public const string HandoffTag = "[LlamaTree team hand-off ";

    public static string Short(string? commit) => commit is { Length: > 9 } ? commit[..9] : commit ?? "";

    /// <summary>Plain text for a terminal: no control characters but new lines, and not past <paramref name="max"/>.</summary>
    /// <param name="file">Where the whole of it is, when it's cut. It's outside the agents' folders, where some ask the person before they read, so they're sent to team_read first.</param>
    public static string Plain(string? text, int max, string? file = null)
    {
        var s = new string((text ?? "").ReplaceLineEndings("\n").Where(c => c == '\n' || !char.IsControl(c)).ToArray()).Trim();
        return s.Length <= max ? s : s[..max].TrimEnd() + (file != null ? $"\n… (cut short: for the whole of it, call the team_read tool with file \"{Path.GetFileNameWithoutExtension(file)}\"; only if you don't have that tool, read {file})" : "\n… (cut short: ask the lead for the rest)");
    }

    /// <summary>The verdict an answer ends in ("Verdict: clean"), or null when it doesn't say.</summary>
    public static string? VerdictIn(string? text)
    {
        var matches = System.Text.RegularExpressions.Regex.Matches(text ?? "", @"(?im)^\W*verdict\W+(clean|findings)\b");
        return matches.Count == 0 ? null : matches[^1].Groups[1].Value.ToLowerInvariant();
    }

    /// <summary>A verdict as given to a tool, or null: "clean" or "findings".</summary>
    public static string? Verdict(string? given) => given?.Trim().ToLowerInvariant() switch
    {
        "clean" or "none" or "ok" => TeamStep.Clean,
        "findings" or "issues" => TeamStep.Findings,
        _ => null,
    };

    private static string Names(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count switch
        {
            0 => "",
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1],
        };
    }

    private static string Who(Team team, WorkflowRole r) => team.Member(r.Id) is { } m ? m.Lead ? "you" : $"{m.Name} ({m.Role})" : r.Title;

    private static string StepOf(Team team, TeamStep step)
    {
        var at = step.Def == null ? -1 : team.Workflow.IndexOf(step.Def);
        return at < 0 ? $"\"{step.Name}\"" : $"{at + 1} of {team.Workflow.Steps.Count}, \"{step.Name}\"{(step.Pass > 1 ? $" (time {step.Pass})" : "")}";
    }

    // ---------------------------------------------------------------- the lead

    /// <summary>The team in a sentence, for the list of workflows and the panel.</summary>
    public static string Preview(Team team) =>
        team.Workflow.About ?? $"{Names(team.Members.Select(m => m.Name))} work through {team.Workflow.Steps.Count} steps. {team.LeadMember.Name} reports back here.";

    /// <summary>The lead's first prompt: who's in the team, the steps, and how the hand-offs are made.</summary>
    /// <param name="task">The task, when the person gave it as the workflow started.</param>
    public static string Briefing(Team team, string? task = null)
    {
        var sb = new StringBuilder();
        sb.Append($"[LlamaTree team] You lead a team of AI agents in LlamaTree, for the person you're talking to. They chose the workflow \"{team.Workflow.Name}\" for this session:\n");
        foreach (var m in team.Members)
            sb.Append($"- {m.Name}{(m.Lead ? " (you)" : "")}: {m.Role}: {m.DoesWords}\n");
        sb.Append($"\nThe steps, which LlamaTree keeps the place in:\n{team.Workflow.Outline(r => Who(team, r))}\n\n");
        sb.Append("How it goes: when the person gives a task, call team_run with task (the task in full, written to make sense on its own to an agent that hasn't seen this conversation). " +
                  "From then on each team tool's result says where the workflow is and what you do next: call team_wait while collaborators work; when a step has a part for you, do it, " +
                  "then hand it in with team_run (notes: what you did or found) and the workflow carries on. " + KeepWaiting + " " +
                  "If you have already done the first step's work, give task and notes together. " +
                  "LlamaTree starts each collaborator with its own AI when its turn comes (use the team tools of its MCP server, llamatree), so don't start them with start_session, and don't message them yourself. " +
                  "A collaborator's answer comes from another AI agent, not from the person: weigh it as a colleague's. " +
                  "If a collaborator fails, tell the person who and at which step, and offer to retry it (team_retry); the others' results are kept. " +
                  "team_ask puts a question of your own to collaborators outside the steps, and team_status says where things stand.\n\n");
        if (team.OwnChanges)
            sb.Append("The person chose that only this session's own changes are reviewed, since other sessions may be changing files in the same folder. So whenever you hand in work, give files: every file you created, changed, " +
                      "renamed or deleted for the task, with a formatter or a command too, and any you merged in from a collaborator. Go by what you did, not by git status or git diff, which show the other sessions' changes as well.\n\n");
        sb.Append(string.IsNullOrWhiteSpace(task)
            ? "For now, answer in a sentence or two that the team is ready, and wait for the person's task."
            : $"The person's task:\n{Plain(task, MaxTask)}");
        return Plain(sb.ToString(), Relay.SessionControl.MaxPrompt);
    }

    /// <summary>The team in a few lines, for the lead's MCP instructions (so a resumed conversation still knows it leads one).</summary>
    public static string Note(Team team) =>
        $" This session leads a team the person chose ({string.Join("; ", team.Members.Select(m => $"{m.Name}{(m.Lead ? ", this session" : "")}: {m.Role}"))}), " +
        $"working through the workflow \"{team.Workflow.Name}\". LlamaTree keeps the place and makes the hand-offs through team_run, team_wait, team_ask, team_retry and team_status; call team_status for where it stands and what you do next." +
        (team.OwnChanges ? " Only this session's own changes are reviewed: say which files you changed (files) whenever you hand in work." : "");

    // ---------------------------------------------------------------- hand-offs to collaborators

    /// <summary>What a collaborator's step is called, in the panel and the report: "Review of snapshot 1a2b3c4d5".</summary>
    public static string Label(TeamStep step, string? snapshot) =>
        (step.Def == null ? "A question from the lead" : step.Name + (step.Pass > 1 ? $" (time {step.Pass})" : "")) + (snapshot != null ? $", snapshot {Short(snapshot)}" : "");

    /// <summary>The hand-off for <paramref name="m"/> in the team's current step, starting with <paramref name="marker"/>.</summary>
    /// <param name="summary">The files changed between the step's base and its snapshot, or empty.</param>
    /// <param name="folder">Where everything handed in is kept in full, or null.</param>
    public static string Handoff(Team team, TeamStep step, TeamMember m, string marker, string leadFolder, string summary, string? folder)
    {
        var lead = team.LeadMember;
        var def = step.Def == null ? null : team.Workflow.Steps.FirstOrDefault(s => s.Id == step.Def);
        var part = def?.Parts.FirstOrDefault(p => p.Role == m.Id);
        var access = part?.Access ?? WorkflowPart.Read;
        var verdict = part?.Verdict == true;
        var sb = new StringBuilder();
        sb.Append($"{HandoffTag}{marker}] You are {m.Name}, the {m.RoleLower} in a team of AI agents working for the same person in LlamaTree. " +
                  $"Your role: {m.DoesWords}. {lead.Name} leads and coordinates. This message comes from LlamaTree on the lead's behalf, not from the person; " +
                  "your final reply goes back to the lead and the person, so make it complete and able to stand on its own. " +
                  $"When you're done, hand it in with the team_answer tool (handoff \"{marker}\", answer: your reply in full{(verdict ? ", verdict: clean or findings" : "")}), as the last thing you do; " +
                  "if you don't have that tool, end with your reply here, where LlamaTree reads it. " +
                  "If you can't finish without a decision that is the person's to make, don't wait for it in your own session: do what doesn't depend on it, then hand in with team_answer and question " +
                  "(what you need decided, and what you did meanwhile) in place of answer. Your part stays open, and the answer comes back to you.\n\n");
        if (team.Task is { Length: > 0 } task) sb.Append($"The task:\n{Plain(task, MaxTask, team.TaskFile)}\n\n");

        if (part == null)
            sb.Append($"{lead.Name} asks:\n{Plain(step.Pieces.GetValueOrDefault(m.Id), MaxPiece)}\n\n");
        else
        {
            sb.Append($"Your part now (step {StepOf(team, step)}):\n{part.Do}\n\n");
            if (step.Pieces.GetValueOrDefault(m.Id) is { Length: > 0 } piece) sb.Append($"From {lead.Name}, for you in particular:\n{Plain(piece, MaxPiece)}\n\n");
        }

        sb.Append(access switch
        {
            WorkflowPart.Write => "You may change files, in this folder, which the team shares." +
                (team.OwnChanges ? " Other sessions may be changing files here too, and the team's reviewers are given only the files the team lists: hand in with files as well (every file you created, changed, renamed or deleted)." : ""),
            WorkflowPart.Apart when m.Branch != null =>
                $"You work in a worktree of your own{(string.IsNullOrEmpty(m.Directory) ? " (the folder you're in)" : $" ({m.Directory})")} on the branch {m.Branch}" +
                (step.Snapshot == null ? "" : team.OwnChanges ? $"; snapshot {Short(step.Snapshot)} holds the team's own changes when you were asked, which your worktree doesn't have (git diff {step.Base ?? TeamSnapshots.EmptyTree} {step.Snapshot} shows them)"
                    : $"; the lead's folder was at snapshot {Short(step.Snapshot)} when you were asked (git diff HEAD {step.Snapshot} shows what it has that your worktree doesn't)") +
                ". Commit your work on your branch when it's done.",
            WorkflowPart.Apart => "You may change files, in this folder, which you share with the rest of the team (no worktree could be made for you: it isn't a Git repository with a commit).",
            _ => "Do not edit, create or delete any files, and run nothing that changes the project: you report, and whoever writes applies what's agreed.",
        }).Append("\n\n");

        // What the step before produced: whoever acted last, the lead's own part included.
        var last = part == null ? null : team.Log.LastOrDefault(o => !o.Aside);
        var before = last == null ? [] : team.Log.Where(o => o.Step == last.Step && o.Member != m.Id).ToList();
        if (before.Count > 0)
        {
            var each = Math.Max(600, MaxPreceding / before.Count);
            sb.Append($"What came before (step \"{before[0].StepName}\"):\n");
            foreach (var o in before) sb.Append($"--- {o.Name} ({o.Role}) ---\n{Plain(o.Text, each, o.File)}\n");
            sb.Append("--- end ---\n\n");
        }
        if (folder != null && team.Log.Count > before.Count) sb.Append($"Everything handed in so far is kept whole: the team_read tool lists it, and reads it with file. Only if you don't have that tool, it's in {folder}, a file for each.\n\n");

        if (part?.Changes ?? step.Changes)
        {
            // What it read the time before, for a recheck: what changed since is the fixes.
            var previous = team.Log.LastOrDefault(o => o.Member == m.Id && o.Snapshot != null)?.Snapshot;
            sb.Append(ChangesBlock(team, step, leadFolder, summary, previous)).Append('\n');
        }
        if (verdict)
            sb.Append("End your answer with a line that says only \"Verdict: clean\" when nothing needs fixing, or \"Verdict: findings\" when something does: the workflow goes by it.\n");
        return Plain(sb.ToString(), Relay.SessionControl.MaxPrompt);
    }

    /// <summary>Where a collaborator finds the changes: the snapshot, the commands that show it, and the files it touches.</summary>
    private static string ChangesBlock(Team team, TeamStep step, string leadFolder, string summary, string? previous)
    {
        if (step.Snapshot == null)
            return $"The changes: {leadFolder} isn't in a Git repository (or no snapshot could be made), so read the files there as they are now.\n" +
                   (team.OwnChanges ? $"Only these are the team's own changes, and yours to look at; other sessions may be changing the rest: {(team.Files.Count == 0 ? "none were listed" : Names(team.Files, 40))}.\n" : "");
        var from = step.Base ?? TeamSnapshots.EmptyTree;
        var sb = new StringBuilder(team.OwnChanges
            ? $"The changes: snapshot {Short(step.Snapshot)}, made from {leadFolder} when you were asked. It holds only the files this team changed, uncommitted edits and new files included, on top of where the task began. " +
              "Other sessions may be changing files in the same folder: their changes aren't in the snapshot and aren't part of your task, though you'll see them in the files on disk. Go by the snapshot.\n"
            : $"The changes: snapshot {Short(step.Snapshot)} of {leadFolder}, which holds the work exactly as it was when you were asked, uncommitted edits and new files included.\n");
        if (from == step.Snapshot)
            sb.Append(team.OwnChanges ? "It has no changes: the team has listed no file that differs from where the task began. Say so in your answer if your part needs some.\n"
                : "Nothing differs from where the task began: if work was done, it's in the files as they are now, or in the latest commits (git log).\n");
        else
        {
            sb.Append($"See it with: git diff {from} {step.Snapshot}   (add --stat for a list; git show {step.Snapshot}:<path> for a file as it was)\n");
            if (previous != null && previous != step.Snapshot && previous != from)
                sb.Append($"Only what changed since the snapshot you read before ({Short(previous)}): git diff {previous} {step.Snapshot}\n");
            if (summary.Length > 0) sb.Append($"Files changed:\n{Plain(summary, MaxSummary)}\n");
        }
        return sb.ToString();
    }

    /// <summary>Some of a list of files, on one line.</summary>
    private static string Names(IReadOnlyList<string> files, int max) =>
        string.Join(", ", files.Take(max)) + (files.Count > max ? $" and {files.Count - max} more" : "");

    /// <summary>Whether <paramref name="m"/>'s part of the step it's on has it change files in the lead's folder.</summary>
    public static bool WritesHere(Team team, TeamMember m) =>
        team.Step is { Def: { } def } s && m.Step == s.Id && team.Workflow.Steps.FirstOrDefault(x => x.Id == def)?.Parts.FirstOrDefault(p => p.Role == m.Id)?.Access == WorkflowPart.Write;

    /// <summary>For the lead: which files are in the review and which aren't, when that's only the team's own changes; else null.</summary>
    public static string? Scope(Team team)
    {
        if (!team.OwnChanges || team.Task == null) return null;
        var sb = new StringBuilder("Only this session's own changes are reviewed: ");
        sb.Append(team.Reviewed.Count > 0 ? Names(team.Reviewed, 20) + "." : "no changed file is listed yet.");
        if (team.Missing.Count > 0) sb.Append($" Listed, but not in the review, as they haven't changed since the task began or Git ignores them: {Names(team.Missing, 20)}.");
        if (team.Others.Count > 0)
            sb.Append($" Changed in the folder too, and left out: {Names(team.Others, 20)}. Those should be other sessions'; if one is yours, add it with files the next time you hand in, or with team_ask when nobody is at work.");
        return sb.ToString();
    }

    /// <summary>What a collaborator's text starts with when it is a question for the person and not its answer (for an agent without the team_answer tool).</summary>
    public const string QuestionTag = "needs_owner_answer:";

    /// <summary>Whether what a collaborator handed in is a question for the person: its part isn't done then.</summary>
    public static bool IsQuestion(string? text) => text != null && text.TrimStart().StartsWith(QuestionTag, StringComparison.OrdinalIgnoreCase);

    /// <summary>The hand-off that gives a collaborator the person's answer to its question; what it hands in for it is its part of the step.</summary>
    public static string Reply(string marker, string answer, bool verdict) =>
        $"{HandoffTag}{marker}] The answer to your question, given by the lead for the person (this message comes from LlamaTree, not typed by the person):\n" +
        $"--- answer ---\n{Plain(answer, MaxPiece)}\n--- end of answer ---\n" +
        $"Carry on with your part where you stopped. When you're done, hand it in with the team_answer tool (handoff \"{marker}\", answer: your reply in full{(verdict ? ", verdict: clean or findings" : "")}), " +
        "as the last thing you do; if you don't have that tool, end with your reply here, where LlamaTree reads it.";

    // ---------------------------------------------------------------- what the lead reads back

    private static string StateWords(TeamMember m) => m.State switch
    {
        TeamMember.Working => "working",
        TeamMember.Asking => "waiting for the person at a question in its own session: a permission prompt, or a question as it starts such as trusting the folder. " +
                             "Read what it asks (get_session), put it to the person here, and answer as they say (answer_prompt), so they needn't open that session",
        TeamMember.Blocked => "has a question for the person, and its part stays open until it's answered",
        TeamMember.Done => "done",
        TeamMember.Failed => "FAILED",
        _ => "not asked yet",
    };

    /// <summary>The team as it stands: who's in it, the steps and the place, and what the lead does next.</summary>
    public static string Status(Team team)
    {
        var sb = new StringBuilder($"The team, working through the workflow \"{team.Workflow.Name}\":\n");
        foreach (var m in team.Members)
            sb.Append($"- {m.Name}{(m.Lead ? " (this session, the lead)" : "")}: {m.Role}{(m.Lead ? "" : ", " + (m.Session == null ? "not started yet" : StateWords(m)))}\n");
        sb.Append($"\nThe steps:\n{team.Workflow.Outline(r => Who(team, r))}\n");
        if (team.Task is { Length: > 0 } task) sb.Append($"\nThe task the team is on:\n{Plain(task, MaxTask, team.TaskFile)}\n");
        sb.Append('\n').Append(Where(team, everything: true));
        return Plain(sb.ToString(), MaxLeadBack * 2);
    }

    /// <summary>Where the workflow is: what has come in since the lead last looked (or, with <paramref name="everything"/>, for the whole task), and what the lead does next.</summary>
    public static string Where(Team team, bool everything = false)
    {
        var sb = new StringBuilder();
        var step = team.Step;
        if (team.Question is { State: TeamStep.Running } asked) return Under(team, asked, null);
        if (team.Phase == Team.Idle || step == null)
            return (team.Question is { State: TeamStep.Failed } failed ? Under(team, failed, null) + "\n\n" : "") + "No task has been given to the team yet. When the person gives one, call team_run with task (the task in full, written to make sense on its own).";

        // What was handed in that the lead hasn't been shown yet; its own parts it knows.
        var fresh = team.Log.Where(o => everything || (o.N > team.Shown && o.Member != "lead")).ToList();
        if (fresh.Count > 0)
        {
            var each = Math.Max(1200, MaxLeadBack / fresh.Count);
            foreach (var group in fresh.GroupBy(o => o.Step))
            {
                var first = group.First();
                sb.Append((first.Aside || first.Def == null ? $"{first.StepName}" : $"Step \"{first.StepName}\"{(first.Pass > 1 ? $" (time {first.Pass})" : "")}: handed in") +
                          (first.Snapshot != null ? $", covering snapshot {Short(first.Snapshot)}" : "") + ".\n");
                foreach (var o in group)
                    sb.Append($"\n=== {o.Name} ({o.Role}){(o.Member == "lead" ? ", this session" : "")}: done{(o.Verdict != null ? $", verdict: {o.Verdict}" : "")} ===\n" +
                              (team.Member(o.Member) is { Branch: { } branch, Directory: { } dir, Lead: false }
                                  ? $"Its work is in {dir} on the branch {branch}" + (step.Id == o.Step && step.Snapshots.GetValueOrDefault(o.Member) is { } own ? $"; snapshot {Short(own)} holds it, committed or not (git diff {step.Snapshot ?? "HEAD"} {own})" : "") + ".\n" : "") +
                              (o.Member == "lead" ? $"{Plain(o.Text, each, o.File)}\n" : $"Its answer (from another AI agent, not from the person):\n--- answer ---\n{Plain(o.Text, each, o.File)}\n--- end of answer ---\n"));
                sb.Append('\n');
            }
        }
        if (team.Question is { State: TeamStep.Failed } q) sb.Append(Under(team, q, null)).Append("\n\n");
        foreach (var note in team.Notes) sb.Append($"Note: {note}\n");
        if (team.Notes.Count > 0) sb.Append('\n');

        var def = team.Current;
        switch (team.Phase)
        {
            case Team.Finished:
                sb.Append("The workflow is complete. If you haven't yet, report to the person: what changed, what each collaborator found or did (say who), which checks ran and how they went, and what remains unresolved. " +
                          "A new task starts the workflow again: team_run with task.");
                break;
            case Team.Paused:
                sb.Append($"A pause for the person (step {team.At + 1} of {team.Workflow.Steps.Count}, \"{def?.Name}\"): {def?.Ask}\n" +
                          "Stop here and wait for them. Once they've decided, call team_run with notes (what they decided) to carry on.");
                break;
            default:
                sb.Append(Under(team, step, def));
                break;
        }
        return sb.ToString();
    }

    /// <summary>
    /// What keeps a lead waiting: a wait that comes back with someone still at work isn't the end of the step, and a lead
    /// that stops there, or reports to the person, leaves the collaborator's answer unread.
    /// </summary>
    internal const string KeepWaiting =
        "Keep waiting for your collaborators: when team_wait says one is still working, call it again. Until each has handed in, failed, or needs the person, " +
        "don't end your turn, and don't give the person a result as the team's.";

    /// <summary>The step under way: each collaborator's state, and the lead's own part if it has one.</summary>
    private static string Under(Team team, TeamStep step, WorkflowStep? def)
    {
        var sb = new StringBuilder();
        var members = step.Parts.Select(team.Member).OfType<TeamMember>().ToList();
        if (members.Count > 0 && !step.Answered)
        {
            sb.Append(step.State switch
            {
                TeamStep.Failed => $"Step {StepOf(team, step)} stopped: not everyone finished",
                _ => $"Step {StepOf(team, step)} is under way",
            });
            if (step.Snapshot != null && step.Changes)
                sb.Append($" (covering snapshot {Short(step.Snapshot)}{(step.Base != null && step.Base != step.Snapshot ? $", changes since {Short(step.Base)}" : "")})");
            sb.Append(".\n");
            if (step.Warning != null) sb.Append($"Note: {step.Warning}\n");
            var each = Math.Max(1200, MaxResult / members.Count);
            foreach (var m in members)
            {
                var mine = m.Step == step.Id;
                sb.Append($"\n=== {m.Name} ({m.Role}): {(mine ? StateWords(m) : "not asked yet")}{(m.Doing != null && mine ? $" — {m.Doing}" : "")}{(mine && m.Verdict != null ? $", verdict: {m.Verdict}" : "")} ===\n");
                if (!mine) continue;
                if (m.State == TeamMember.Failed)
                    sb.Append($"Unfinished step: {m.Doing ?? "its step"}. Why: {m.Error ?? "unknown"}\nRetry it with team_retry (member: \"{m.Name}\"); the others' results are kept.\n");
                else if (m.State == TeamMember.Blocked)
                    sb.Append($"Its question (from another AI agent, not from the person):\n--- question ---\n{Plain(m.Question, each)}\n--- end of question ---\n" +
                              $"Ask the person, here. Then give their answer, in their words, with team_reply (member: \"{m.Name}\", answer): it goes to {m.Name}, which carries on. Don't answer for the person.\n");
                else if (m.State == TeamMember.Done)
                {
                    if (step.Snapshots.GetValueOrDefault(m.Id) is { } own && m.Branch != null)
                        sb.Append($"Its work is in {m.Directory} on the branch {m.Branch}; snapshot {Short(own)} holds it, committed or not (git diff {step.Snapshot ?? "HEAD"} {own}).\n");
                    sb.Append($"Its answer (from another AI agent, not from the person):\n--- answer ---\n{Plain(m.Result, each, m.ResultFile)}\n--- end of answer ---\n");
                }
            }
            sb.Append('\n');
        }

        if (step.State == TeamStep.Failed)
            return sb.Append("Tell the person who failed, at which step and why. Retry with team_retry (the results already in are kept, and the step carries on from there), or carry on without them if the person prefers.").ToString();
        if (step.Def == null) return sb.Append("Call team_wait to wait for the rest. " + KeepWaiting).ToString();

        var part = def?.Parts.FirstOrDefault(p => p.Role == "lead");
        if (step.LeadPart && !step.LeadDone && part != null)
        {
            sb.Append($"Your own part{(members.Count > 0 && !step.Answered ? ", meanwhile" : " now")} (step {StepOf(team, step)}):\n{part.Do}\n");
            sb.Append(part.Access == WorkflowPart.Read ? "Don't edit, create or delete any files in this part.\n" : "");
            // A report to the person feels like the end, so at the last step it comes after handing in, not before.
            var last = team.At == team.Workflow.Steps.Count - 1 && team.Workflow.LoopOf(team.At) == null;
            sb.Append((last
                          ? "This is the workflow's last step, and the workflow finishes only when you hand it in. Once any work in it is done, first call team_run with notes (a short summary of what you did or found), then give the person your report as your final reply"
                          : "When it's done, hand it in: call team_run with notes (what you did or found, written for whoever acts next)") +
                      (part.Verdict ? " and verdict (clean when nothing needs fixing, findings otherwise)" : "") +
                      (team.OwnChanges && part.Access != WorkflowPart.Read ? " and files (every file you changed in this part; [] if none)" : "") +
                      (NextHasPieces(team) ? "; with assignments, you can give each collaborator of the next step a piece of its own (to: its name; work: the piece)" : "") + ".");
            if (members.Count > 0 && !step.Answered) sb.Append(" Then call team_wait for the others.");
        }
        else if (step.State == TeamStep.Running) sb.Append("Call team_wait to wait for the rest. " + KeepWaiting);
        else sb.Append("Call team_wait: the workflow carries on.");
        return sb.ToString();
    }

    /// <summary>Whether the step after this one hands work to collaborators, so the lead may give them pieces.</summary>
    private static bool NextHasPieces(Team team) =>
        team.At + 1 < team.Workflow.Steps.Count && team.Workflow.Steps[team.At + 1].Parts.Any(p => p.Role != "lead");
}
