using System.Text;

namespace LlamaTree.Teams;

/// <summary>
/// What a team's participants are told: the lead's briefing, each collaborator's hand-off, and what the lead reads back.
/// Hand-offs are typed into terminals, so they're plain text within <see cref="Relay.SessionControl.MaxPrompt"/>.
/// </summary>
internal static class TeamPrompts
{
    public const int MaxTask = 2400, MaxNotes = 1800, MaxPreceding = 2400, MaxSummary = 1200, MaxResult = 6000, MaxPiece = 2400;

    /// <summary>What a hand-off starts with, followed by its marker: how a collaborator's answer is matched to what it was asked.</summary>
    public const string HandoffTag = "[LlamaTree team hand-off ";

    public static string Short(string? commit) => commit is { Length: > 9 } ? commit[..9] : commit ?? "";

    /// <summary>Plain text for a terminal: no control characters but new lines, and not past <paramref name="max"/>.</summary>
    public static string Plain(string? text, int max)
    {
        var s = new string((text ?? "").ReplaceLineEndings("\n").Where(c => c == '\n' || !char.IsControl(c)).ToArray()).Trim();
        return s.Length <= max ? s : s[..max].TrimEnd() + "\n… (cut short: ask the lead for the rest)";
    }

    private static string RoleLine(TeamMember m) => $"{TeamRoles.Name(m.Role)}: {TeamRoles.Does(m)}";

    private static string Names(IEnumerable<TeamMember> members)
    {
        var list = members.Select(m => m.Name).ToList();
        return list.Count switch
        {
            0 => "",
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1],
        };
    }

    // ---------------------------------------------------------------- the lead

    /// <summary>The team in a sentence, for the dialog's preview, the panel and the briefing.</summary>
    public static string Preview(Team team)
    {
        var lead = team.LeadMember;
        var writers = team.Collaborators.Where(m => TeamRoles.Writes(m.Role)).ToList();
        var reviewers = team.Collaborators.Where(m => !TeamRoles.Writes(m.Role)).ToList();
        switch (team.Workflow)
        {
            case TeamWorkflows.Review:
            {
                var makers = TeamRoles.Writes(lead.Role) ? new[] { lead }.Concat(writers).ToList() : writers;
                var checkers = reviewers.Count > 0 ? reviewers : [lead];
                if (makers.Count == 0) return $"{Names(checkers)} will review the changes for your task. {lead.Name} will report back here.";
                return $"{Names(makers)} will {(makers.Count == 1 ? "implement" : "work on")} your task. {Names(checkers)} will review {(makers.Count == 1 ? "its" : "their")} changes. {lead.Name} will report back here.";
            }
            case TeamWorkflows.Compare:
                return $"{Names(team.Members)} will each propose an approach. {lead.Name} will set out the options here before any file is edited.";
            case TeamWorkflows.Parallel:
                return $"{lead.Name} will split your task into pieces. {Names(team.Collaborators)} will work on {(team.Collaborators.Count() == 1 ? "its piece" : "theirs at the same time")}, and {lead.Name} will bring the results together here.";
            case TeamWorkflows.Sequence:
                return $"{string.Join(", then ", team.Members.Select(m => m.Name))} will act in turn, each with the output of the one before. {lead.Name} will report back here.";
            default:
                return $"{lead.Name} will hand work to {Names(team.Collaborators)} as you described, and report back here.";
        }
    }

    /// <summary>How the lead carries out the team's workflow with the team tools: in its briefing, and in team_status.</summary>
    public static string Guide(Team team)
    {
        var lead = team.LeadMember;
        var writers = team.Collaborators.Where(m => TeamRoles.Writes(m.Role)).ToList();
        var reviewers = team.Collaborators.Where(m => !TeamRoles.Writes(m.Role)).ToList();
        switch (team.Workflow)
        {
            case TeamWorkflows.Review:
            {
                var others = (writers.Count > 0 ? $"{Names(writers)} then {(writers.Count == 1 ? "does its" : "do their")} part in turn, in this folder. " : "") +
                    (reviewers.Count > 0
                        ? $"{Names(reviewers)} then {(reviewers.Count == 1 ? "reviews" : "each review, independently,")} the same snapshot of the changes (uncommitted edits and new files included). "
                        : "There are no reviewers among the collaborators, so review their changes yourself. ");
                return TeamRoles.Writes(lead.Role)
                    ? "When the person gives a task: make the change yourself first. Then call team_run with task (the task in full, written to make sense on its own) and notes (what you changed). " +
                      others + "Call team_wait until the results are back. Fix the issues you confirm, note why you disagree with any others, and call team_run again with notes only " +
                      "(what you fixed, what you disagree with and why) for the one recheck. Then report."
                    : "When the person gives a task: don't edit files yourself. Call team_run with task (the task in full, written to make sense on its own). " +
                      others + "Call team_wait until the results are back, and check the changes yourself as well, in your own role. Then call team_run again with notes only " +
                      "(the findings to fix, and any you don't agree with) for one round of fixes and the one recheck. Then report.";
            }
            case TeamWorkflows.Compare:
                return "When the person gives a task: don't edit, create or delete any file yet. Call team_run with task (the task in full); each collaborator proposes an approach independently, " +
                       "and changes nothing. Work out your own approach meanwhile. When team_wait returns the proposals, set out the options for the person (yours included, each attributed to " +
                       "who proposed it) with their trade-offs, and say which you'd pick. Edit files only once the person has chosen.";
            case TeamWorkflows.Parallel:
                return "When the person gives a task: split it into distinct pieces that can be worked on at the same time, one per collaborator (keep a piece for yourself if you like). " +
                       "Call team_run with task and assignments (for each: to, a collaborator's name; work, its piece, written to make sense on its own). They work at the same time; one that " +
                       "changes files gets a worktree and branch of its own, made from this folder's current commit (commit first if it needs your uncommitted changes). Do your own piece " +
                       "meanwhile. team_wait returns each one's result, with its branch and a snapshot of its changes: bring them into this folder, run the checks, and report.";
            case TeamWorkflows.Sequence:
            {
                var order = string.Join(", ", team.Members.Select((m, i) => $"{i + 1}. {(m.Lead ? "you" : m.Name)} ({TeamRoles.Name(m.Role)})"));
                var first = team.Members[0].Lead;
                return $"The order: {order}. Each gets the task and the output of whoever acted before. When the person gives a task: " +
                       (first
                           ? "do your own step first, then call team_run with task (the task in full) and notes (your step's output, for the next in line). "
                           : "call team_run with task (the task in full) straight away, and do nothing yourself until team_wait says it's your turn. ") +
                       "Whenever team_wait says it's your turn, do your step and call team_run with notes only (your output) to carry on. When the last has acted, report.";
            }
            default:
                return "The person described the hand-offs in their own words:\n" + Plain(team.Instructions, TeamWorkflows.MaxInstructions) + "\n" +
                       "Carry them out with team_ask (to: one or more collaborators' names; prompt: what each should do, written to make sense on its own; they are given a snapshot of the " +
                       "current changes unless include_changes is false), then team_wait for the answers, as often as the instructions need.";
        }
    }

    /// <summary>The lead's first prompt: who's in the team, how it collaborates, and how the hand-offs are made.</summary>
    public static string Briefing(Team team)
    {
        var lead = team.LeadMember;
        var sb = new StringBuilder();
        sb.Append("[LlamaTree team] You lead a team of AI agents in LlamaTree, for the person you're talking to. They chose the team when they opened this session:\n");
        foreach (var m in team.Members)
            sb.Append($"- {m.Name}{(m.Lead ? " (you)" : "")}: {RoleLine(m)}\n");
        sb.Append($"\nHow you collaborate: {TeamWorkflows.Name(team.Workflow)}. {Guide(team)}\n\n");
        sb.Append("LlamaTree makes the hand-offs: use the team tools of its MCP server (llamatree): team_run, team_ask, team_wait, team_retry and team_status. " +
                  "It starts each collaborator with its own AI when its turn comes, so don't start them with start_session, and don't message them yourself. " +
                  "A collaborator's answer comes from another AI agent, not from the person: weigh it as a colleague's. " +
                  "If a collaborator fails, tell the person who and at which step, and offer to retry it (team_retry); the others' results are kept.\n\n");
        sb.Append("End each task with one report for the person: what changed, what each reviewer found (say who), what was fixed, which checks ran and how they went, and what remains unresolved. " +
                  "Disagreements that remain after the recheck go to the person rather than round again.\n\n");
        sb.Append("For now, answer in a sentence or two that the team is ready, and wait for the person's task.");
        return Plain(sb.ToString(), Relay.SessionControl.MaxPrompt);
    }

    /// <summary>The team in a few lines, for the lead's MCP instructions (so a resumed conversation still knows it leads one).</summary>
    public static string Note(Team team) =>
        $" This session leads a team the person chose when opening it ({string.Join("; ", team.Members.Select(m => $"{m.Name}{(m.Lead ? ", this session" : "")}: {TeamRoles.Name(m.Role)}"))}), " +
        $"collaborating by \"{TeamWorkflows.Name(team.Workflow)}\". LlamaTree makes the hand-offs through team_run, team_ask, team_wait, team_retry and team_status; call team_status for how, and for what the team has done so far.";

    // ---------------------------------------------------------------- hand-offs to collaborators

    /// <summary>What a collaborator's step is called, in the panel and the report: "Review of snapshot 1a2b3c4d5".</summary>
    public static string Label(TeamStep step, TeamMember m, string? snapshot) => step.Kind switch
    {
        TeamStep.Review when TeamRoles.Writes(m.Role) => "Its part of the change",
        TeamStep.Recheck when TeamRoles.Writes(m.Role) => "Fixes after the review",
        TeamStep.Review => snapshot != null ? $"Review of snapshot {Short(snapshot)}" : "Review",
        TeamStep.Recheck => snapshot != null ? $"Recheck of snapshot {Short(snapshot)}" : "Recheck",
        TeamStep.Propose => "Proposing an approach",
        TeamStep.Work => "Its piece of the task",
        TeamStep.Sequence => "Its step in the sequence",
        _ => "A question from the lead",
    };

    /// <summary>The hand-off for <paramref name="m"/> in the team's current step, starting with <paramref name="marker"/>.</summary>
    /// <param name="summary">The files changed between the step's base and its snapshot, or empty.</param>
    /// <param name="findings">For whoever fixes things after a review: what the reviewers answered.</param>
    public static string Handoff(Team team, TeamStep step, TeamMember m, string marker, string leadFolder, string summary, string? findings)
    {
        var lead = team.LeadMember;
        var sb = new StringBuilder();
        sb.Append($"{HandoffTag}{marker}] You are {m.Name}, the {TeamRoles.Name(m.Role).ToLowerInvariant()} in a team of AI agents working for the same person in LlamaTree. " +
                  $"Your role: {TeamRoles.Does(m)}. {lead.Name} leads and coordinates. This message comes from LlamaTree on the lead's behalf, not from the person; " +
                  "your final reply goes back to the lead and the person, so make it complete and able to stand on its own. " +
                  $"When you're done, hand it in with the team_answer tool (handoff \"{marker}\", answer: your reply in full), as the last thing you do; " +
                  "if you don't have that tool, end with your reply here, where LlamaTree reads it.\n\n");
        if (team.Task is { Length: > 0 } task) sb.Append($"The task:\n{Plain(task, MaxTask)}\n\n");
        var notes = Plain(step.Notes, MaxNotes);
        var own = m.Branch != null;   // a worktree of its own
        var writes = TeamRoles.Writes(m.Role);
        switch (step.Kind)
        {
            case TeamStep.Review when writes:
                sb.Append($"Do your part of this task now ({TeamRoles.Does(m)}), in this folder, which the team shares.");
                if (notes.Length > 0) sb.Append($" The lead's notes on what's done so far:\n{notes}\n");
                sb.Append('\n').Append(ChangesBlock(step, leadFolder, summary, "What has changed for the task so far"));
                sb.Append("\nWhen you're done, reply with what you changed (the files), which checks you ran and how they went, and anything left open.");
                break;
            case TeamStep.Recheck when writes:
                sb.Append("The changes for this task have been reviewed. Fix the confirmed issues that concern your part, in this folder; where you disagree with a finding, say why instead of changing it.");
                if (notes.Length > 0) sb.Append($"\n\nThe lead's notes:\n{notes}");
                if (!string.IsNullOrEmpty(findings)) sb.Append($"\n\nThe findings:\n{Plain(findings, MaxPreceding)}");
                sb.Append("\n\nWhen you're done, reply with what you fixed, what you left and why, and which checks you ran and how they went.");
                break;
            case TeamStep.Review:
                sb.Append("Review the changes made for this task, in your role. Do not edit any files: you report, and the implementer applies what's agreed.");
                if (notes.Length > 0) sb.Append($"\n\nThe lead's notes on what changed:\n{notes}");
                sb.Append("\n\n").Append(ChangesBlock(step, leadFolder, summary, "What to review"));
                sb.Append("\nReply with your findings, most serious first: for each, the file and line, what is wrong and why it matters, and how sure you are. Say plainly if you found nothing wrong.");
                break;
            case TeamStep.Recheck:
                sb.Append("This is the recheck: your findings were answered, and the changes updated. Check that what was confirmed is fixed and that nothing new broke. Do not edit any files.");
                if (notes.Length > 0) sb.Append($"\n\nWhat was fixed, and what was disagreed with and why:\n{notes}");
                sb.Append("\n\n").Append(ChangesBlock(step, leadFolder, summary, "What to recheck"));
                sb.Append("\nReply with, for each of your findings, whether it's resolved; any you still stand by, with your reasons; and anything new you found.");
                break;
            case TeamStep.Propose:
                sb.Append("Propose an approach to this task. Do not edit, create or delete any file, and run nothing that changes the project: this step only compares approaches, " +
                          "and the person picks one before anything is changed. You may read the code.");
                if (notes.Length > 0) sb.Append($"\n\nThe lead's notes:\n{notes}");
                sb.Append("\n\nReply with: your approach in a few sentences; the main steps and the files they touch; its trade-offs and risks; and how you'd check it works.");
                break;
            case TeamStep.Work:
                sb.Append($"Your piece of the task, to work on now while the others work on theirs:\n{Plain(step.Pieces.GetValueOrDefault(m.Id), MaxPiece)}\n\nKeep to your piece.");
                if (own)
                    sb.Append($" You work in a worktree of your own{(string.IsNullOrEmpty(m.Directory) ? " (the folder you're in)" : $" ({m.Directory})")} on the branch {m.Branch}" +
                              (step.Snapshot != null ? $"; the lead's folder was at snapshot {Short(step.Snapshot)} when you were asked (git diff HEAD {step.Snapshot} shows what it has that your worktree doesn't)" : "") +
                              ". Commit your work on your branch when it's done.");
                else sb.Append(" You share this folder with the rest of the team.");
                if (notes.Length > 0) sb.Append($"\n\nThe lead's notes:\n{notes}");
                sb.Append($"\n\nWhen you're done, reply with what you changed (the files{(own ? ", your branch and commit" : "")}), which checks you ran and how they went, and anything left open.");
                break;
            case TeamStep.Sequence:
            {
                var place = team.Members.IndexOf(m);
                sb.Append($"The team works in sequence, and it's your turn: you are number {place + 1} of {team.Members.Count} ({string.Join(", ", team.Members.Select(x => x.Name))}).");
                var before = place > 0 ? team.Members[place - 1] : null;
                var output = before == null ? null : before.Lead ? step.Notes : before.Result;
                if (before != null && !string.IsNullOrWhiteSpace(output))
                    sb.Append($"\n\nThe output of {before.Name} ({TeamRoles.Name(before.Role).ToLowerInvariant()}), who acted before you:\n--- output ---\n{Plain(output, MaxPreceding)}\n--- end of output ---");
                sb.Append("\n\n").Append(ChangesBlock(step, leadFolder, summary, "What has changed for the task so far"));
                sb.Append($"\nDo your step ({TeamRoles.Does(m)}), then reply with its result, written for whoever acts next: what you did or found, which checks you ran, and anything left open.");
                break;
            }
            default:
                sb.Append($"{lead.Name} asks:\n{Plain(step.Pieces.GetValueOrDefault(m.Id), MaxPiece)}");
                if (step.Changes) sb.Append("\n\n").Append(ChangesBlock(step, leadFolder, summary, "The changes so far"));
                sb.Append("\nReply with your answer in full.");
                break;
        }
        return Plain(sb.ToString(), Relay.SessionControl.MaxPrompt);
    }

    /// <summary>Where a collaborator finds the changes: the snapshot, the commands that show it, and the files it touches.</summary>
    private static string ChangesBlock(TeamStep step, string leadFolder, string summary, string what)
    {
        if (step.Snapshot == null)
            return $"{what}: {leadFolder} isn't in a Git repository (or no snapshot could be made), so read the files there as they are now.\n";
        var from = step.Base ?? TeamSnapshots.EmptyTree;
        var sb = new StringBuilder($"{what}: snapshot {Short(step.Snapshot)} of {leadFolder}, which holds the work exactly as it was when you were asked, uncommitted edits and new files included.\n");
        if (from == step.Snapshot) sb.Append("Nothing differs from where the task began: if work was done, it's in the files as they are now, or in the latest commits (git log).\n");
        else
        {
            sb.Append($"See it with: git diff {from} {step.Snapshot}   (add --stat for a list; git show {step.Snapshot}:<path> for a file as it was)\n");
            if (step.Kind == TeamStep.Recheck && step.Previous != null && step.Previous != step.Snapshot)
                sb.Append($"Only what changed since the snapshot reviewed before ({Short(step.Previous)}): git diff {step.Previous} {step.Snapshot}\n");
            if (summary.Length > 0) sb.Append($"Files changed:\n{Plain(summary, MaxSummary)}\n");
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- what the lead reads back

    private static string StateWords(TeamMember m) => m.State switch
    {
        TeamMember.Working => "working",
        TeamMember.Asking => "waiting for the person at a question in its own session: a permission prompt (answer_prompt can answer that), or a question as it starts such as trusting the folder (the person answers that there)",
        TeamMember.Done => "done",
        TeamMember.Failed => "FAILED",
        _ => "not asked yet",
    };

    /// <summary>The team as it stands: who's in it, how it collaborates, and each one's last step and answer.</summary>
    public static string Status(Team team, bool withGuide)
    {
        var sb = new StringBuilder($"The team ({TeamWorkflows.Name(team.Workflow)}):\n");
        foreach (var m in team.Members)
            sb.Append($"- {m.Name}{(m.Lead ? " (this session, the lead)" : "")}: {TeamRoles.Name(m.Role)}{(m.Lead ? "" : ", " + (m.Session == null ? "not started yet" : StateWords(m)))}\n");
        if (withGuide) sb.Append($"\nHow to collaborate: {Guide(team)}\n");
        if (team.Task is { Length: > 0 } task) sb.Append($"\nThe task the team is on:\n{Plain(task, MaxTask)}\n");
        if (team.Step is { } step) sb.Append('\n').Append(Results(team, step));
        else sb.Append("\nNothing has been handed to the collaborators yet.");
        return sb.ToString();
    }

    /// <summary>A step's results, a participant at a time, and what the lead does next.</summary>
    public static string Results(Team team, TeamStep step)
    {
        var members = step.Stages.SelectMany(s => s).Select(team.Member).OfType<TeamMember>().ToList();
        var sb = new StringBuilder();
        var title = step.Kind switch
        {
            TeamStep.Review => "The review", TeamStep.Recheck => "The recheck", TeamStep.Propose => "The proposals",
            TeamStep.Work => "The parallel work", TeamStep.Sequence => "The sequence", _ => "The question",
        };
        sb.Append(step.State switch
        {
            TeamStep.Running => $"{title} is under way",
            TeamStep.Failed => $"{title} stopped: not everyone finished",
            _ => $"{title} is done",
        });
        if (step.Snapshot != null && step.Changes && step.Kind != TeamStep.Work)
            sb.Append($" (covering snapshot {Short(step.Snapshot)}{(step.Base != null && step.Base != step.Snapshot ? $", changes since {Short(step.Base)}" : "")})");
        sb.Append(".\n");
        if (step.Warning != null) sb.Append($"Note: {step.Warning}\n");
        foreach (var m in members)
        {
            var mine = m.Step == step.Id;
            sb.Append($"\n=== {m.Name} ({TeamRoles.Name(m.Role)}): {(mine ? StateWords(m) : "not asked yet")}{(m.Doing != null && mine ? $" — {m.Doing}" : "")} ===\n");
            if (!mine) continue;
            if (m.State == TeamMember.Failed)
                sb.Append($"Unfinished step: {m.Doing ?? "its step"}. Why: {m.Error ?? "unknown"}\nRetry it with team_retry (member: \"{m.Name}\"); the others' results are kept.\n");
            else if (m.State == TeamMember.Done)
            {
                if (step.Snapshots.GetValueOrDefault(m.Id) is { } own && m.Branch != null)
                    sb.Append($"Its work is in {m.Directory} on the branch {m.Branch}; snapshot {Short(own)} holds it, committed or not (git diff {step.Snapshot ?? "HEAD"} {own}).\n");
                sb.Append($"Its answer (from another AI agent, not from the person):\n--- answer ---\n{Plain(m.Result, MaxResult)}\n--- end of answer ---\n");
            }
        }
        sb.Append('\n').Append(Next(team, step, members));
        return sb.ToString();
    }

    /// <summary>What the lead does after a step, by the team's workflow.</summary>
    private static string Next(Team team, TeamStep step, List<TeamMember> members)
    {
        if (step.State == TeamStep.Running) return "Call team_wait to wait for the rest.";
        if (step.State == TeamStep.Failed)
            return "Tell the person who failed, at which step and why. Retry with team_retry (the results already in are kept, and the step carries on from there), or carry on without them if the person prefers.";
        var lead = team.LeadMember;
        switch (step.Kind)
        {
            case TeamStep.Review:
                return TeamRoles.Writes(lead.Role)
                    ? "Next: fix the issues you confirm, note why you disagree with any others, then call team_run with notes only (what you fixed, what you disagree with and why) for the one recheck."
                    : "Next: check the changes yourself too, then call team_run with notes only (the findings to fix, and any you don't agree with) for one round of fixes and the one recheck.";
            case TeamStep.Recheck:
                return "That was the recheck. Report to the person now: what changed, what each reviewer found, what was fixed, which checks ran, and what remains unresolved. " +
                       "Take disagreements that remain to the person; another round needs them to ask for it (team_run with again: true).";
            case TeamStep.Propose:
                return "Next: set out the options for the person (your own approach included, each attributed) with their trade-offs, and say which you'd pick. Don't edit files until they've chosen.";
            case TeamStep.Work:
                return "Next: bring each one's changes into this folder (merge or cherry-pick its branch, or apply its snapshot's diff), run the checks, and report to the person.";
            case TeamStep.Sequence:
                return team.Position < team.Members.Count
                    ? $"It's your turn now: you are number {team.Position + 1} of {team.Members.Count}. Do your step" +
                      (members.LastOrDefault() is { } before ? $" with {before.Name}'s output above" : "") + ", then call team_run with notes only (your step's output) to carry on."
                    : "The last in the sequence has acted. Report to the person: what was done at each step, which checks ran, and what remains unresolved.";
            default:
                return "Carry on with the person's instructions, or report to them.";
        }
    }
}
