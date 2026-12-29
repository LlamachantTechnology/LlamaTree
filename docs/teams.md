# Workflows and collaborators

A session can run a **workflow**: a saved way for a team of AIs to work on a task. One AI leads (the session you talk to), and others review its changes, write the tests, propose another approach or take a piece of the work. You give the task once, in the lead's session, and the results come back there. LlamaTree keeps the place in the workflow, starts each collaborator when its turn comes, and hands the work between them.

## Picking one

**In New session**, choose it under **Workflow**, just below the command. *None: one AI* is the default, and an ordinary session.

**In a session that's already running**, open its menu › **Workflow** › **Start a workflow…**, pick one, and optionally write the task. The session's AI is told about its team there and then, in the conversation it's in. What it has changed and not committed counts as the work so far, so *"review what I've just done here"* works. Starting another workflow ends the one the session was running; **End this workflow** ends it without starting another.

Under the list, the workflow is drawn as a **timeline**:

- a lane for each participant, with the AI it will run and its role;
- time runs left to right, a column for each step;
- blocks in one column happen **at the same time**; a column waits for the one before it;
- a filled block changes files, an outlined one only reads, a hatched one works in a [worktree](git.md) of its own;
- a dashed band across the lanes is a pause, where the workflow **waits for you**;
- a bracket under the columns is a repeat: those steps run again until the reviewers find nothing more.

The lanes show the AIs for the command you chose. One that isn't installed on this computer is struck through, with a note saying which, before you start.

### The workflows that come with LlamaTree

| Workflow | What happens |
|---|---|
| Write, review, fix | The lead makes the change. Another AI reviews a snapshot of it. The lead fixes what's confirmed, and the reviewer rechecks once. |
| Compare approaches | Each AI proposes an approach on its own, and nothing is edited. You choose one, and the lead carries it out. |
| Work in parallel | The lead splits the task into pieces that don't overlap. Another AI works on its piece in a worktree of its own, on a branch named `team/…`, while the lead does the rest; the lead brings the results together. |
| Plan, build, review | One AI plans, the lead builds from the plan, and another AI reviews the result: each with the output of the one before. |
| Write, test, review until clean | The lead writes, another AI writes the tests, and two reviewers read the code and the tests at the same time. Fixes and rechecks repeat until the reviewers find nothing more, three times at most. |

They can't be changed, but each can be copied and changed: see below.

## Designing your own

**Design a new workflow…** (at the end of the Workflow list, or in a session's menu › Workflow) opens the designer. **Edit…** beside the list changes one of yours; for one of LlamaTree's it reads **Change a copy…**, and what you save is a copy. A saved workflow is in the list from then on, for every session.

The designer is the timeline, to click on:

- **A participant** (its lane's name): its role, its AI, and what it does, which it's told with every step. **Add collaborator** adds a lane, up to eight beside the lead. The AI can be *another AI* (one that's installed and isn't the lead's, so the workflow works whichever AI leads), *the same AI as the lead*, or one in particular, with options of your own such as a model.
- **A step** (its name above the column): its name, whether it's work or a pause, when to skip it, and its place in the order. **+ Step** adds one at the end.
- **A block**, or the empty space where a lane crosses a step: what that participant is asked to do there, in your words, and whether it only reads, changes files in the folder the team shares, or changes files in a worktree of its own. Only one participant may change files in the shared folder in a step, since two at once would collide.
- **A repeat** (the bracket): which steps it covers, and how many times at most.

**Verdicts.** A reading part can be set to end in a verdict: *clean*, or *findings*. Repeats and skipped steps go by them:

- a **repeat** runs its steps again and again, as often as you allow, and stops as soon as the latest verdicts are all clean. If they were already clean when it's reached, it doesn't run at all;
- a step can be **skipped** when the last review found nothing, or when no file has changed since the task began.

A reviewer that gives no verdict counts as having findings.

**A pause** stops the workflow for you. The lead puts the question to you (which approach, whether to go on) and carries on once you've answered. A pause can't be inside a repeat.

**Describe it instead.** In the designer opened from a session's menu, **Describe it instead…** asks that session's AI to draft the workflow from a sentence or two (*"Codex writes, Claude and Grok review at the same time, repeat until clean, then Codex writes the tests"*). Its draft opens in the designer as a timeline, for you to change and save; nothing is saved or started until you do. You can also just ask an AI in any session to design a workflow.

## Working with a team

The lead's tile says **Team of 3** (or however many) until there's a task, and a **Team** panel beside its terminal shows the workflow's steps with the place it has reached, then everyone: name, role, state, and the answer each gave, which opens under its row. The lead starts by telling you the team is ready. Type the task there, once.

Each collaborator is started when its turn comes, as a session of its own in the same project, running the AI the workflow gives it. You can open it and watch. LlamaTree makes the hand-offs: it gives the collaborator the task, its part of the step, what the step before produced, and the changes; waits for it; and brings its answer back to the lead. A collaborator hands its answer in with a `team_answer` tool when it's done; one whose AI doesn't call it is answered from what it last said in its own session, once it has gone quiet. The lead is told to keep waiting meanwhile: not to stop, or give you a result as the team's, until each collaborator of the step has handed in, failed, or needs you.

**The lead's own parts.** When a step has a part for the lead, LlamaTree tells it so, and the lead hands in what it did before the workflow moves on. The workflow finishes when the lead has handed in its last part; a lead that stops for a minute without handing one in is reminded, once for each step. Between those, the workflow carries on by itself from one collaborators' step to the next.

**Is it finished, or between steps?** Sessions can all be idle in between, so the lead's tile says which: **Step 2 of 5** while the workflow is under way, **Your decision** at a pause, **Workflow stopped** when someone didn't finish, and **Workflow finished**, in green, once every step is done. The Team panel and its tab say the same. When a workflow finishes and you're in another session, a message says so for a moment; in another window, a notification does, if you've turned on *Show a notification* in the Theme menu. The lead may still be writing its report to you then.

**What a reviewer is given.** The task, and a snapshot of the lead's folder exactly as it is: uncommitted edits and new files included. LlamaTree records it as a Git commit that no branch points to, without touching your branch, your staged changes or your files, and tells the reviewer the two commit ids to compare (`git diff <before> <snapshot>`) along with the list of files that differ. Everyone in a step gets the same snapshot, and each answer is labelled with the snapshot it covers. On a recheck, the reviewer is also told how to see only what changed since the snapshot it read before. In a folder outside Git there's no snapshot: reviewers are told to read the files as they are. To have only this session's changes reviewed, see [When other sessions work in the same folder](#when-other-sessions-work-in-the-same-folder). For which files a snapshot holds, see [Ignored files and secrets](#ignored-files-and-secrets).

**Long answers.** A hand-off is typed into a terminal, so it carries only so much. Everything handed in, and a long task, is also kept whole; a hand-off that cuts something short says so, and the AI reads the rest with LlamaTree's `team_read` tool, which gives a team only its own. The files themselves are in LlamaTree's data folder, outside your project, where some AIs would ask you before opening them.

**The report.** The workflows that come with LlamaTree end with the lead's report: what changed, what each reviewer found (and who), what was fixed, which checks ran, and what's unresolved. What's still disputed when a repeat has run as often as it may comes to you rather than going round again.

**A collaborator that needs you.** Its row says *Needs your answer* when its session is waiting at a permission prompt, or at a question its AI asks as it starts: whether to trust the folder, an update, signing in. You don't have to open that session: the lead reads what is asked (the request in full, or the screen with its choices), puts it to you in its own session, and answers as you say. The decision is yours; the lead answers by itself only where you've told it which requests it may. You can still answer in the collaborator's session, and signing in is done there. A lead that isn't waiting for the step is told which collaborator needs you, each time it comes to a prompt; a lead that is waiting hears of it at once. A lead that has already read of the question, or is itself asking you something, isn't sent the notice. If the lead had already stopped to tell you about it, LlamaTree tells the lead when the collaborators are done, so it picks the results up without being asked.

**A collaborator with a question for you.** A collaborator that can't finish without a decision of yours hands in its question in place of an answer. Its row says *Has a question*, and its part of the step stays open. The lead asks you in its own session and gives the collaborator your answer (`team_reply`); the collaborator then carries on where it stopped.

**When one fails.** The row says *Failed*, with the step it didn't finish and why (its AI stopped, it never took the hand-off, it ran out of time). The others' answers are kept. **Retry** on its row asks the lead to run only that collaborator again, on the same snapshot the others had, and the workflow carries on from there. A collaborator whose session is still working, or waiting at a prompt, isn't retried until it's idle: the retry is refused with the reason, and nothing changes.

## When other sessions work in the same folder

A reviewer is normally given every change in the lead's folder, whoever made it. If you run several sessions in one folder, set **What's reviewed** to *Only this session's changes* when you start the workflow, in New session or in **Start a workflow…**. Your choice is remembered for the next one.

- **The lead's AI says which files it changed** each time it hands in work, and a collaborator that changes files in the same folder does too. A file changed later, by a fix say, joins the review then.
- **Reviewers are given only those files**, compared with how they were when the task began. Other sessions' changes stay out, committed or not. So do they for rechecks, and for steps skipped when nothing has changed.
- **The Team panel lists them**, under *Only this session's changes*, with any other changed files that were left out. Look there for one the lead forgot. To add a file or leave one out, tell the lead.

It goes by whole files: if two sessions change the same file, the reviewer sees both sessions' changes to it. It also goes by what the AI says, so a file it doesn't list isn't reviewed. And reviewers work in the same folder, so they can still open the other files there, though they're told those aren't part of the review. To keep sessions fully apart, give each a [worktree](git.md) of its own.

## Ignored files and secrets

A reviewer's snapshot follows Git's rules, so what's in it depends on whether Git tracks the file, not only on `.gitignore`:

| File | In the snapshot? |
|---|---|
| Ignored, and never committed | No |
| Committed before it was added to `.gitignore` | Yes, with its changes: Git still tracks it |
| New, and not ignored | Yes, even if you never meant to commit it |

`git ls-files <file>` prints the file's name if Git tracks it. To stop tracking one and keep it on your disk, run `git rm --cached <file>` with it in `.gitignore`. Do that before you start the workflow, and commit it: earlier commits still hold what was in it.

Keeping a file out of the snapshot doesn't hide it. Collaborators normally work in the lead's own folder, and can open any file there that their AI's own permissions allow, ignored or not. What an AI reads goes to the company that runs it. If a secret mustn't be read, keep it outside the project, or block it in each AI's own settings.

## Reopening

A team is saved with its session, with the workflow as it was when it started: changing a saved workflow doesn't change a team already at work. After LlamaTree restarts, the lead's session has its workflow, the place it had reached, and the answers already given; nothing runs again by itself. A step whose collaborators were at work when LlamaTree closed shows as failed, ready to retry.

Removing the lead's session removes its team. Its collaborators' sessions are ordinary sessions: close them when you're done with them.

## Permissions

Collaborators are sessions started by the lead, so Permissions › **Agents** applies: a rule that stops the lead's session (or its project) starting sessions stops its collaborators too, and **Pause agents** holds every hand-off. You chose the workflow yourself, so LlamaTree doesn't ask again each time a collaborator starts. The Workflow list says so beforehand when agents are paused.

[Helper sessions](helpers.md) are different: there an agent decides by itself to start another copy of itself. A helper always runs the same AI as the session that started it; a collaborator runs the one its workflow gives it.

## Limits

- The lead must be an AI agent, on this computer. Sessions on a [server](servers.md) can't lead a team yet.
- A workflow's participants are set when it starts. To change who takes part, change the workflow (or a copy) and start it again.
- One step runs at a time for a team; things happen at the same time within a step.
- A step can't be skipped by which files changed (only by whether any did), and repeats can't be nested.
- The collaborators' sessions stay open when a workflow finishes, ready for the next task. To have them closed instead, tick *Close the collaborators' sessions when the workflow finishes* in the designer: their conversations are kept, a worktree one worked in stays, and a new task starts them afresh. A session that isn't allowed to close the sessions it started (see Permissions) leaves them open: the Team panel then says *Sessions still open*, with the reason under the workflow's row.
- A participant may take up to 45 minutes over one step before it counts as failed, or the time the workflow sets (*Minutes a step*, at the top of the designer). The time it waits at a permission prompt, or for your answer to its question, isn't counted; one prompt or question may wait up to four hours.
- The lead's AI gives the task and hands in its parts by calling LlamaTree's tools (`team_run`, `team_wait`, `team_ask`, `team_retry`, `team_status`, `team_read`), which every agent session gets from LlamaTree's built-in server. If it ignores its team, remind it: "hand this to the team".
- A session started before LlamaTree was updated to a version with workflows doesn't have those tools until it's restarted.
- Snapshots are commits nothing refers to. Git clears them out by itself in time (about two weeks, by default).
- Collaborators' states come from their terminals, so they follow while a LlamaTree window is open.
