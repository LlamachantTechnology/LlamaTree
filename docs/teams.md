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

The lead's tile says **Team of 3** (or however many), and a **Team** panel beside its terminal shows the workflow's steps with the place it has reached, then everyone: name, role, state, and the answer each gave, which opens under its row. The lead starts by telling you the team is ready. Type the task there, once.

Each collaborator is started when its turn comes, as a session of its own in the same project, running the AI the workflow gives it. You can open it and watch. LlamaTree makes the hand-offs: it gives the collaborator the task, its part of the step, what the step before produced, and the changes; waits for it; and brings its answer back to the lead. A collaborator hands its answer in with a `team_answer` tool when it's done; one whose AI doesn't call it is answered from what it last said in its own session, once it has gone quiet.

**The lead's own parts.** When a step has a part for the lead, LlamaTree tells it so, and the lead hands in what it did before the workflow moves on. Between those, the workflow carries on by itself from one collaborators' step to the next.

**What a reviewer is given.** The task, and a snapshot of the lead's folder exactly as it is: uncommitted edits and new files included. LlamaTree records it as a Git commit that no branch points to, without touching your branch, your staged changes or your files, and tells the reviewer the two commit ids to compare (`git diff <before> <snapshot>`) along with the list of files that differ. Everyone in a step gets the same snapshot, and each answer is labelled with the snapshot it covers. On a recheck, the reviewer is also told how to see only what changed since the snapshot it read before. In a folder outside Git there's no snapshot: reviewers are told to read the files as they are.

**Long answers.** A hand-off is typed into a terminal, so it carries only so much. Everything handed in, and a long task, is also kept whole in a file; a hand-off that cuts something short names the file that has the rest.

**The report.** The workflows that come with LlamaTree end with the lead's report: what changed, what each reviewer found (and who), what was fixed, which checks ran, and what's unresolved. What's still disputed when a repeat has run as often as it may comes to you rather than going round again.

**A collaborator that needs you.** Its row says *Needs your answer* when its session is waiting at a permission prompt, or at a question its AI asks as it starts: whether to trust the folder, an update, signing in. Answer it in that collaborator's session and the work carries on. A lead that isn't waiting for the step is told which collaborator needs you, so it can say so. If the lead had already stopped to tell you about it, LlamaTree tells the lead when the collaborators are done, so it picks the results up without being asked.

**When one fails.** The row says *Failed*, with the step it didn't finish and why (its AI stopped, it never took the hand-off, it ran out of time). The others' answers are kept. **Retry** on its row asks the lead to run only that collaborator again, on the same snapshot the others had, and the workflow carries on from there.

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
- The collaborators' sessions stay open when a workflow finishes, ready for the next task. To have them closed instead, tick *Close the collaborators' sessions when the workflow finishes* in the designer: their conversations are kept, a worktree one worked in stays, and a new task starts them afresh. A session that isn't allowed to close the sessions it started (see Permissions) leaves them open and says so.
- A participant may take up to 45 minutes over one step before it counts as failed, or the time the workflow sets (*Minutes a step*, at the top of the designer).
- The lead's AI gives the task and hands in its parts by calling LlamaTree's tools (`team_run`, `team_wait`, `team_ask`, `team_retry`, `team_status`), which every agent session gets from LlamaTree's built-in server. If it ignores its team, remind it: "hand this to the team".
- A session started before LlamaTree was updated to a version with workflows doesn't have those tools until it's restarted.
- Snapshots are commits nothing refers to. Git clears them out by itself in time (about two weeks, by default).
- Collaborators' states come from their terminals, so they follow while a LlamaTree window is open.

## Engineering runs (preview)

An **engineering run** is another way for a team of AIs to work, for a task that splits into pieces. Where a workflow goes through fixed steps, a run is given a goal: the lead's AI plans it as tasks, and LlamaTree hands the tasks out, combines what comes back, runs your checks on the result and has it reviewed. It is a preview, off unless you turn it on, and with it off nothing about workflows changes.

**What it gives you.**

- **Several AIs writing at once, without getting in each other's way.** Each task is done in a Git worktree of its own, and two tasks that could touch the same files never run at the same time.
- **A result that was checked, not one that is said to be fine.** LlamaTree runs your checks itself on the combined result, and only a passing check counts. Nothing an AI says turns a failed check into a pass.
- **A review by someone who didn't write it.** A reviewer gets a fresh session on the combined result and, where its AI allows, is started so that it can't change files. A second reviewer can review the same result without seeing the first review.
- **Nothing of yours touched until you take it.** Your folder, your staged changes and your branches stay as they are. The result is a commit that sits on no branch of yours until you merge it.
- **It recovers without you where it can, and stops for you where it can't.** A failed check or a finding is sent back to be mended and checked again; a worker that runs too long is stopped; a question waits for your answer while the other tasks go on.
- **It goes on with the window closed**, as far as its AIs allow (see [How sessions are used](#how-sessions-are-used)).

**Turning it on.** Put a file named `engineering.json` in LlamaTree's data folder (see [Troubleshooting](troubleshooting.md#moving-or-resetting-your-data)) holding `{ "preview": true }`, and restart LlamaTree. Try it first in a separate profile and a repository you can throw away.

**Starting one.** In an AI session on this computer, open its menu › **Engineering run** › **Start a run…** and give:

- the **goal**, and anything the run must not touch;
- **who writes** (one AI, in up to three sessions at once), **who reviews**, and optionally **who reviews as well**;
- whether **writers take their next task themselves** (see [How sessions are used](#how-sessions-are-used));
- the **checks**, a command a line, such as `dotnet test`. LlamaTree runs them itself, in a clean copy of the result, not through a shell and not through an AI.

The run starts from the session's current commit. Work you haven't committed is left alone and left out, and the dialog's answer lists it.

**What happens.**

1. The lead's AI is asked for a plan: tasks that change files, each with what it's accepted by, where it may write, and what it builds on. The lead changes no files itself.
2. LlamaTree gives each task to a writer's session, in a Git [worktree](git.md) of its own at exactly the commit the task starts from. Tasks that could touch the same files don't run at the same time. A task that builds on another starts from that one's result.
   Meanwhile LlamaTree **tries your checks on the commit the run started from**, in copies, and says in the run's dialog what it found: whether they pass there at all, how many tests they ran, and whether they still pass with one source file the plan may change broken on purpose. Checks that already fail, that can't be run here, or that don't notice broken code are worth knowing about before the work comes in, not after.
3. A worker hands in with a tool, and LlamaTree records its folder as it is at that moment. A change outside what the task was allowed is refused, with the work kept.
4. LlamaTree combines the pieces into one **candidate** commit, runs your checks on it, and starts each reviewer on it in a new session. Two reviewers of one candidate can't message each other until both reviews are in.
5. When the checks pass and every review is clean, the run is **verified**. The candidate is a commit kept in the repository, on no branch of yours; the run's dialog and the Run panel show the one command that takes it, `git merge --ff-only` with the commit's full id. That command moves your branch to the candidate itself, or does nothing: if your branch has moved since the run began, Git refuses, because merging the two would make something nobody checked. Afterwards `git rev-parse HEAD^{tree}` prints the tree the dialog names, the files the checks ran on. A result you **accepted as it is** is offered the same way, marked as not verified, with your reason beside it.

**Taking the result when your branch has moved.** **Check it against my branch as it is now**, in the run's dialog, looks at the lead's folder. If your branch is where the run began, the result itself is what lands. If it has moved, LlamaTree combines the result with your branch in Git's own store, runs the run's checks on exactly that, and offers you that commit only if they pass, again with `git merge --ff-only`. If they fail, or the two change the same lines, nothing is offered and it says why. Your folder, index and branch aren't touched at any point; the reviews were made before the two were combined, and it says so.

**The run's record.** Once a run is over, **Write this run's record…** writes `record.md` and `record.json` beside the run on this computer and shows them in their folder. They hold the goal, the commit the run started from, the result and the exact tree the checks ran on, each command, each go at the checks with a digest of what it printed, who reviewed and how they were kept to reading, and everything you accepted with your reason. With the repository and the record, someone else can see whether a branch holds what was checked (`git rev-parse <branch>^{tree}`) and run the same commands. It is LlamaTree's account of what it saw, not a signed proof, and it is sent nowhere.

**When something isn't right.**

- **A check fails, or a reviewer finds something.** LlamaTree gives the candidate to someone who writes, to be mended, and then checks and reviews the result again from nothing. Whoever mends it may change only the files the plan's tasks could; if that isn't enough, it asks you. It does this by itself up to twice: for what a reviewer found, and for a check that ran and failed where it passed before the run began. After that, or for a check that failed the same way before the run began, one that couldn't be run (a tool that isn't installed, a check that ran out of time), or one LlamaTree can't tell from a failure that was there before, it's yours: **Have it mended**, or **Accept as it is…** with a reason that is kept with the run. Nothing an AI says turns a failed check into a pass.
- **A worker needs a decision.** Its question appears in the run's dialog, and its task's time stops while it waits. The other tasks carry on.
- **A worker takes too long.** After 45 minutes on one task its session is stopped and the task is held for you, with its folder kept. **Give it out again** starts a new session on it.
- **You stop the run, or the checks are overtaken.** Checks still running for a result nobody is waiting for (the run was stopped, the plan changed, you had them run again) are stopped.
- **The plan was wrong.** The lead can give the plan again, up to three times. A task given exactly as before keeps its work; whoever was at work on a task that changed or was left out is stopped, with their folder kept; and the combining, the checks and the reviews are done again.
- **LlamaTree quit while a run was under way.** Nothing is started again by itself. What was under way shows as interrupted until you give it out again.

**Your side of it** is the run's dialog (the session's menu › **Engineering run** › **Manage this run…**) and the **Run** panel beside the lead's terminal: answer questions, decide on failures, **Pause**, **Carry on**, **Stop run**. A worker's permission prompts are answered in its own session, which the dialog opens.

**Afterwards.** Each go at a task leaves a worktree and a branch (`team/eng-…`). **Engineering run** › **Clear up after finished runs…** lists them, and removes the ones you tick. Before a folder goes, anything in it that was never handed in is kept as a commit; files Git ignores are kept nowhere, so a folder that has any goes only when you tick that too. A folder that is no longer on the run's branch is left alone.

The dialog's last line gives **the run in numbers**: how long it took, how many minutes agents were at work, what was done twice, and how many decisions were yours. To compare a run with one AI working alone, give both the same commit, goal and checks. It also gives **what the run used in tokens**: how many were sent to the models, how many of those were read from cache, and how many the models wrote. LlamaTree adds this up from each agent's own record of its conversation, when work is handed in and once more when the run ends. Claude Code, Codex and Antigravity keep such a record; a session of an agent that doesn't (Grok, OpenCode) is named as *not counted* rather than counted as nothing. The writers' and reviewers' sessions are counted from their first word. The lead's session was there before the run, so it's counted from when the run began. What it cost isn't worked out, since that depends on your plan. The run's record holds the same numbers, for each session.

### How sessions are used

- **A writer keeps its session for the whole run.** When it hands a task in, its folder is recorded as it is. Its next task is typed into the same session, with the folder put at the commit that task starts from. Anything it wrote after handing in is kept as a commit and isn't carried over. All the sessions are stopped when the run ends.
- **Writers take their next task themselves**, if you tick that when starting. A free writer is told when a task is ready and takes it with `engineering_claim`. A task nobody takes in ten minutes is given out by LlamaTree, and so is each writer's first task, and every review.
- **A reviewer gets a new session for each review.** Claude's is started without its file-editing tools, and Codex's in its read-only sandbox, and the task's row says "can't change files". Another AI's reviewer is only told to change nothing. Whatever the AI, a review is counted only if its folder is exactly as it was given: when the review is handed in, LlamaTree compares the folder with the candidate, and a reviewer that changed, added or removed a file has its review refused, with the files named and the folder kept. Files Git is told to ignore, such as what a build leaves, don't count.
- **With no window open, a run goes on.** Checks run. A worker whose AI is a program LlamaTree starts directly with its task (Claude's usually is) starts and works unseen, and its terminal shows what it wrote when you open a window. One whose first prompt has to be typed once it's up (an AI started through a script, as Codex usually is) waits for a window: its task says so, and its time doesn't run meanwhile. **Quit** still stops everything.
- **How many at once.** A run has two sessions at work at once, reviewers included, and all the runs of a profile together have four; `"maxSessions"` in `engineering.json` changes that (1 to 16). A task that is waiting for you holds no session.

**Limits of the preview.**

- The lead must be an AI agent on this computer, and a session is in one team at a time: it can't lead a run while it leads or takes part in a workflow.
- A run has up to 12 tasks.
- **A check that runs tests has to show that it ran some.** For `dotnet test`, pytest, `cargo test`, jest and vitest, LlamaTree reads how many tests passed from what the command prints, step by step. A step that ends well having run none isn't a pass: it's shown as not a pass, and it's yours to settle. Any other command passes by its exit code alone, so a wrapper script around your tests is trusted to fail when they do.
- **A failing check is compared with the commit the run started from** to tell what the run broke from what was already broken: by which step fails, and, where the same step fails on both, by the tests and compiler errors each names. When that can't be told, it says so and leaves it to you; it is never guessed to be an old failure.
- **The checks run in a clean copy of the result, and only test it if they find their code there.** A project whose tests reach their code by a fixed path to your own folder (a Python package installed in editable mode, a `PYTHONPATH`, a path written into a settings file) tests your folder, not the result, and can pass on work that is wrong. LlamaTree looks for this when the run starts, by breaking a source file in a copy and seeing whether the checks fail: when they don't, the dialog says so under "The checks, tried before the work came in". It tries one file, so a clean result there isn't a guarantee.
- **A pass that ran fewer tests than the starting commit did isn't taken as a pass.** Deleting or skipping the tests that fail is the cheapest way to make them pass, so it's yours to settle: accept it with the reason if the tests were meant to go, or have it mended. This needs a test command LlamaTree can count (see below).
- Separate worktrees keep the workers out of each other's files by arrangement, not by force: they all run as you.
