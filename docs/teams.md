# Collaborators

A session can open with a team: one AI leads, and others review its changes, write the tests, propose another approach or take a piece of the work. You give the task once, in the lead's session, and the results come back there.

## Choosing them

In **New session**, answer **Do you want collaborators?**, just above the command:

- **No, use one AI** is the default. Nothing else changes: choose the command and press **Start session**, as before.
- **Yes, add collaborators** opens the team in place. The AI in the *Command* box leads. **Add collaborator** adds a row: its AI, its role, and a × to remove it. Then choose **How should they collaborate?** and press **Start session**.

Switching back to *No, use one AI* closes the team and keeps the command, folder and project you chose. Switching to *Yes* again brings the rows back.

The AIs offered are the [agents](agents.md) LlamaTree can start. One that isn't installed on this computer is greyed and marked *not installed*, with a note beneath saying which and why, before you start. The same agent can appear more than once (two are then named *Codex* and *Codex 2*). A team has up to eight collaborators beside the lead.

A sentence under the workflow says what will happen, such as *Claude will work on your task. Codex will review their changes. Claude will report back here.* It changes as you change the team.

### Roles

| Role | Does |
|---|---|
| Lead developer | Makes the change, and reports to you. The lead's default. |
| Implementer | Makes changes to the code. |
| Code reviewer | Reviews the changes for bugs, risks and missed requirements, and changes no files. |
| Test writer | Writes or updates the tests for the change, and runs them. |
| Test reviewer | Checks that the tests cover the change and would fail without it, and changes no files. |
| Custom | What you write in the box that appears: a short instruction. |

The lead has a role too. Make it *Code reviewer*, say, with an *Implementer* as collaborator, and the collaborator writes while the lead reviews.

### Ways to collaborate

| Workflow | What happens |
|---|---|
| Review each other's changes | Whoever writes makes the change. Each reviewer then inspects the same snapshot of it on its own and reports back. The writer fixes what's confirmed, and the reviewers recheck once. |
| Compare approaches | Each proposes an approach on its own, at the same time, and edits nothing. You get the alternatives side by side and choose before any file changes. |
| Work in parallel | The lead splits the task into pieces that don't overlap. Each collaborator that changes files works in a [worktree](git.md) of its own, on a branch named `team/…`; the lead brings the results together. |
| Work in sequence | They act in the order listed (the arrows change it, the lead included), each with the task and the output of the one before. |
| Custom instructions | You describe the hand-offs in the box, and the lead follows that. |

## Working with a team

The lead's tile says **Team of 3** (or however many), and a **Team** panel beside its terminal lists everyone: name, role, state, and the answer each gave, which opens under its row. The lead starts by telling you the team is ready. Type the task there, once.

Each collaborator is started when its turn comes, as a session of its own in the same project, running the AI you chose for it. You can open it and watch. LlamaTree makes the hand-offs: it gives the collaborator the task, its role, and what it needs from the others, waits for it, and brings its answer back to the lead. A collaborator hands its answer in with a `team_answer` tool when it's done; one whose AI doesn't call it is answered from what it last said in its own session, once it has gone quiet.

**What a reviewer is given.** The task, and a snapshot of the lead's folder exactly as it is: uncommitted edits and new files included. LlamaTree records it as a Git commit that no branch points to, without touching your branch, your staged changes or your files, and tells the reviewer the two commit ids to compare (`git diff <before> <snapshot>`) along with the list of files that differ. Every reviewer of a round gets the same snapshot, and each answer is labelled with the snapshot it covers. In a folder outside Git there's no snapshot: reviewers are told to read the files as they are.

**One review, one recheck.** After the review the writer fixes what it agrees with and says why it disagrees with the rest. The reviewers recheck those fixes once. What's still disputed after that comes to you rather than going round again; ask for another round if you want one.

**The report.** The lead ends with one report: what changed, what each reviewer found (and who), what was fixed, which checks ran, and what's unresolved.

**A collaborator that needs you.** Its row says *Needs your answer* when its session is waiting at a permission prompt, or at a question its AI asks as it starts: whether to trust the folder, an update, signing in. Answer it in that collaborator's session and the work carries on. A lead that isn't waiting for the step is told which collaborator needs you, so it can say so. If the lead had already stopped to tell you about it, LlamaTree tells the lead when the step ends, so it picks the results up without being asked.

**When one fails.** The row says *Failed*, with the step it didn't finish and why (its AI stopped, it never took the hand-off, it ran out of time). The others' answers are kept. **Retry** on its row asks the lead to run only that collaborator again, on the same snapshot the others had.

## Reopening

A team is saved with its session. After LlamaTree restarts, the lead's session has its team, roles and workflow, and the Team panel shows the answers already given; nothing runs again by itself. A step that was under way when LlamaTree closed shows as failed, ready to retry.

Removing the lead's session removes its team. Its collaborators' sessions are ordinary sessions: close them when you're done with them.

## Permissions

Collaborators are sessions started by the lead, so Permissions › **Agents** applies: a rule that stops the lead's session (or its project) starting sessions stops its collaborators too, and **Pause agents** holds every hand-off. You chose the team yourself in New session, so LlamaTree doesn't ask again each time one starts. New session says so beforehand when agents are paused.

[Helper sessions](helpers.md) are different: there an agent decides by itself to start another copy of itself. A helper always runs the same AI as the session that started it; a collaborator runs the one you picked.

## Limits

- The lead must be an AI agent, on this computer. Sessions on a [server](servers.md) can't lead a team yet.
- The team is set when the session opens. Changing who's in it afterwards, and saving a team to reuse, aren't there yet.
- The lead's AI makes the hand-offs by calling LlamaTree's tools (`team_run`, `team_ask`, `team_wait`, `team_retry`, `team_status`), so it needs LlamaTree's built-in server, which every agent session gets. If it ignores its team, remind it: "hand this to the team".
- Snapshots are commits nothing refers to. Git clears them out by itself in time (about two weeks, by default).
- Collaborators' states come from their terminals, so they follow while a LlamaTree window is open.
