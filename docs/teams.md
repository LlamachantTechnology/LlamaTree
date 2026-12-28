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
- **A review by someone who didn't write it.** A reviewer gets a fresh session on the combined result, started so that it can't change files where its AI can be held to that. The guard counts only once LlamaTree has seen what the session was started with: until then, and where it can't be had, the review is shown as **Required guard missing** and isn't counted as clean (see [How sessions are used](#how-sessions-are-used)). A second reviewer can review the same result without seeing the first review.
- **Nothing of yours touched until you take it.** Your folder, your staged changes and your branches stay as they are. The result is a commit that sits on no branch of yours until you merge it.
- **It recovers without you where it can, and stops for you where it can't.** A failed check or a finding is sent back to be mended and checked again; a worker that runs too long is stopped; a question waits for your answer while the other tasks go on.
- **It goes on with the window closed**, as far as its AIs allow (see [How sessions are used](#how-sessions-are-used)).

**Turning it on.** Put a file named `engineering.json` in LlamaTree's data folder (see [Troubleshooting](troubleshooting.md#moving-or-resetting-your-data)) holding `{ "preview": true }`, and restart LlamaTree: the runs' tools are listed for the AIs only by a LlamaTree that started with the preview on. Try it first in a separate profile and a repository you can throw away.

**Turning it off.** Delete `engineering.json`, or change it to `{ "preview": false }`. The switch is read each time it is used, so this needs no restart: from then on a start is refused ("Engineering runs are a preview that's off for this profile"), and **Start a run…** leaves the session's menu the next time the window is told about runs, at the latest when LlamaTree restarts. Starting a run is all it turns off:

- **Runs that are already there go on as they were**, to their end and after a restart too: tasks are given out, checks run, the lead's and the workers' tools answer, and you can decide, take the result, stop a run, write its record and clear up after it.
- **Which tools the AIs are shown is fixed when LlamaTree starts**, since an AI reads its list of tools once. A LlamaTree that started with the preview on goes on listing the `engineering_` tools after you turn it off; one that started with it off doesn't list them. Listed or not, a call to one is answered as usual: for a session in a run, with that run; for any other, that it isn't in one.
- **`"maxSessions"`** is also read when LlamaTree starts.

**Seeing one without an AI: the demonstration.** With the preview on, this plays a whole run in about a minute, and needs only Git and the system's own shell. It shows how a run is judged, and its result is **not** called verified, for a reason it prints (below). The second command plays the same story on a real .NET project, where the result is:

```
LlamaTree --engineering-demo
LlamaTree --engineering-demo --dotnet
```

It makes a small project in a new Git repository in a folder of its own under the temporary folder (`llamatree-demo-…`), with a data folder of its own, and starts a run on it in which the lead, the writer and the reviewer are a script: no AI is started, no account is used, nothing is paid for, and no repository or run of yours is read or changed. The checks, the commits, the worktrees and the record are real, and everything LlamaTree says in it is said by the same code as for any run. It prints, step by step, what the script did and what LlamaTree said:

1. **The issue.** The project's rule counts two bookings that only touch as overlapping. Your examples, kept outside the repository, don't hold on the starting commit, and the project's own test fails there.
2. **A weakened assertion.** The scripted writer changes the test instead of the rule. The project's own test now passes, every test of it; the examples still don't hold, so the checks come to failed and nothing is called verified.
3. **Sent back.** The scripted reviewer finds nothing in it, which doesn't outvote the examples: the result goes back to be mended.
4. **The correct repair.** The test is put back and the rule mended. The checks pass and the examples hold. It says where the tests took their code from: here, a copy with the rule's file broken on purpose shows that they read the copy they are given, and nothing shows which code they loaded.
5. **Reviewed.** The reviewer reads that commit and finds nothing. The result is called **Checks passed, not verified**, with LlamaTree's reason ("Not verified on these checks: …") and what verified would need: the project's tests run by something LlamaTree can watch loading the candidate's own build, by content, which today is .NET with `dotnet test`. The project's test here is a script, so that can't be seen. The command to take the result is given all the same: it is yours to take, called what it is.
6. **The branch moved.** A commit is added to the repository's branch. What would land is now another commit: checked, and read by nobody as a whole, which is listed as standing in the way with **Review current branch result**.
7. **The combined result, reviewed.** That review is made of exactly what would land, and the command to take it is the combined commit's. What would land is not called verified either, for the same reason, and says so.

**`--engineering-demo --dotnet`** plays the same seven steps on a small real .NET application with an xunit test project, checked by one `dotnet test` that builds the copy, runs its tests and writes a TRX report. It needs the .NET SDK and takes a few minutes. Before anything is made it looks whether the SDK is installed and whether the project restores; if not, it says exactly what is missing, makes nothing and ends with 2. `dotnet restore` may download the test packages (Microsoft.NET.Test.Sdk, xunit, xunit.runner.visualstudio) from NuGet unless they are already on this computer, and the demonstration says so before it starts; LlamaTree itself uses the network for nothing. Two things differ from the list above. The project's own tests pass on the starting commit, because they don't have the case that is wrong; only your examples show the issue. And the weakened assertion comes with a wrong rule: the scripted writer makes touching bookings stand side by side in a way that no longer finds a booking inside another, and turns round the assertion of the test that would have caught it, which is flagged for the reviewer and sent back by the examples. At the repair, LlamaTree watches the test process load `App.dll` as the copy built it, so once it is reviewed the result is called **Verified**, and after the branch has moved and the combined result has been reviewed, what would land is called verified too.

It then reads the run four ways (the window's page, what the lead's tool answers, the record, and a replay of the record with `--run`) and says what they agree on, by what is compared. All four are compared on what the result is called, its commit and tree, that it is a demonstration, and the command to take it (the replay gives that as what the record said, never as a command of its own). Three are compared (the page, the lead's tool and the record) on who reviewed it, what was accepted and what stands in the way: a replay runs the record's commands again and says nothing of these. The replay must also have matched the record in everything it ran. What the run cost is given as the record counts it, and compared with nothing. It ends with 0 when they agree, 1 when they don't, 2 when it couldn't be played, 3 when the preview is off.

Afterwards the folder is deleted, and it says so; `--keep` (with either command) leaves it, with the repository under `repo` and the run with its `record.md` and `record.json` under `data`, for you to look at and delete. The run is marked as a demonstration: its page, the lead's tool, the Run panel, the record and a replay of the record each say first that its sessions were scripted. Nothing in it counts for any other run. The project is a toy, a rule in one file that a script reads, so that the demonstration needs no compiler; it shows how a run is judged, not that any tool of yours works here. On Windows, send its output through a pipe (`LlamaTree --engineering-demo | more`), as for the other commands below.

**Starting one.** In an AI session on this computer, open its menu › **Engineering run** › **Start a run…** and give:

- the **goal**, and anything the run must not touch;
- **who writes** (one AI, in one to three sessions: the *writer pool*), **who reviews**, and optionally **who reviews as well**;
- **How the writers work**: **Auto**, **One writer** or **Team**, with Auto picked when the dialog opens. It bounds how many write at once and nothing else (see *Auto, One writer, Team*, below);
- **At once in this run**: how many of the run's sessions may have a task at the same time, 1 to 4, and 2 unless you change it. Reviewers count towards it while they review. Under it the dialog shows three numbers, kept apart because they are easy to take for one another:
  - **Writer pool**: how many sessions may write.
  - **This run at once**: the number you set, and how many writers that comes to at once: the lower of it and the writer pool. Three writers under "2 at once" work two at a time, and the third waits for a turn; one writer under "4 at once" works alone, and the rest is room for reviewers.
  - **This profile**: the sessions all of this profile's runs share (four, unless `"maxSessions"` says otherwise), how many have work now, and how many are free. With fewer free than the run would use, it starts with what is free.
- **Minutes a task may take**: 5 to 240, and 45 unless you change it. A worker that takes longer over one task is stopped, and the task is yours to give out again. Time spent waiting for your answer isn't counted;
- optionally, a **Budget**: tokens, minutes, or both (see *A budget*, below);
- optionally, **constraints**: what the run must keep to, a line each (up to 20, each up to 500 characters). The lead and every worker are given all of them. The dialog counts them as you type and says when a line is too long or there are too many;
- whether **writers take their next task themselves** (see [How sessions are used](#how-sessions-are-used));
- the **checks**, a command a line, such as `dotnet test`. LlamaTree runs them itself, in a clean copy of the result, not through a shell and not through an AI;
- for each check, **what it is**. The dialog shows a row for each command with how it will be judged:
  - **Command**: passes when it ends well (exit code 0). It isn't taken to have run any tests. Use it for a build, a linter, a formatter.
  - **Required tests**: must end well *and* be seen to run tests, at least as many as you say (one, unless you raise it), and every test it ran on the commit the run starts from. You say how LlamaTree knows which tests ran: a **TRX** or **JUnit XML report** the command writes (each test by name; give where it is written, from the top of the repository, `*` allowed in the file's name), **names it prints** (a pattern with the name in brackets), or **a number it prints** (a pattern with the count in brackets).
  For `dotnet test`, pytest, `cargo test`, jest, vitest and `node --test` LlamaTree chooses Required tests itself and reads the number they print. A command that looks like it runs tests and that LlamaTree can't read (`npm test`, `make test`, `go test`, `mvn test`) has to be chosen by you, one way or the other: the run doesn't start until it is.
- **Minutes each check may take**: 1 to 120, and 10 unless you change it;
- optionally, **what the checks can't share**: names of your own for things two goes at the checks can't use at once, such as one test database or one port. A go waits its turn for each, across every run on this computer;
- optionally, **examples of your own** that the result is held to besides its own tests (see *Examples of your own*, below).

Each of those numbers has to be a whole number in its range. One that isn't (30.5 minutes, 0 at once, 500 minutes) is said under its box, and **Start run** stays off until it is put right: nothing is rounded or moved into the range for you, and LlamaTree refuses a start that carries such a number, naming the box, what it holds and the range. A box left empty uses the number it began with, and says so under it. **Start run** is also off from the moment you press it until LlamaTree has answered, so one press starts one run.

The run starts from the session's current commit. Work you haven't committed is left alone and left out, and the dialog's answer lists it.

**What kind of repository, and what a check would run.** When the dialog opens, LlamaTree looks at the names of the files at the top of the session's folder (and up to two folders down, never in `node_modules`, `bin`, `obj` and the like) and says what it takes the repository for: .NET (a solution or project file), Node (`package.json`), Python (`pyproject.toml`, `setup.py`, `setup.cfg`, `pytest.ini`, `tox.ini` or `requirements.txt`) or Rust (`Cargo.toml`). For each it suggests checks, for example `dotnet build` then `dotnet test --no-build --logger trx --results-directory TestResults/llamatree`, or `npm ci` then the test script of `package.json`. **Use these checks** puts them in, only while you have typed no check yourself; every row stays yours to change. It runs nothing to find this out, and reads one file, `package.json`.

Under each check the dialog shows, before anything is started:

- **Would run**: the command in its parts exactly as LlamaTree would start it, and where its program is found on this computer.
- **The access it has**, said once for all checks: each command runs as you, directly and not through a shell, in a fresh copy of the commit's files in a temporary folder with no `.git` folder; it can read and write whatever your account can and reach the network (this is no sandbox); it is given LlamaTree's environment without the variables agents' sign-ins live in, and is stopped when its time is up.
- **What would stand in the way**, each with why and one thing to do about it: **Generate TRX** (or **Generate JUnit report**) where a check's tests would be known only by how many ran; **Split build and test** where `dotnet test` builds as it goes, which makes it `dotnet build …` and `dotnet test … --no-build` with your own arguments kept; and that a program isn't installed here, which would leave the result incomplete. Nothing about a command changes unless you press the button.

Once a run has a result, its dialog, the lead's AI and the record list the same way everything between the result and its being verified and offered to take: **Inspect missing case** shows what a go printed when it ended well without a test that ran before; **Review current branch result** asks a reviewer to read exactly what would land when your branch has moved (the same as **Review combined result**); **Check it against my branch as it is now** when nothing is offered to take. Each says whether it stops the result from being called verified, or only limits what is known.

**Auto, One writer, Team.** **How the writers work** bounds how many write at once, and nothing else: the checks, the reviews, the hand-in and what the result is called are the same in all three.

- **Auto**: one writer. Its rule adds a writer only where three things hold together: tasks that are ready (they wait for nobody's unfinished work) change different files from each other, sessions are free, and a saving from another writer was measured. LlamaTree keeps no history of earlier runs, so there is no such measurement, and Auto keeps to one writer: where tasks are apart and sessions are free it says so, with which tasks could have been written at once, and that **Team** is how to have that. When the run has a reviewer and this profile's runs share more than one session, Auto also keeps one of those shared sessions from the writers for the run's reviews, and says so ("held back for this run's reviews").
- **One writer**: one writes at a time, whatever the plan. The **At once in this run** box is off, since it isn't used for writers.
- **Team**: as many writers at once as the writer pool, **At once in this run** and this profile's free sessions allow. Nothing is held back for the reviews.

Auto says with every choice that it is made from the plan's shape and the sessions that are free, not from measurements: LlamaTree keeps no history of earlier runs to measure a saving from. That is why it never adds a writer by itself; pick **Team** when you want several to write at once. The run's dialog and the Run panel say how many writers may work now and why, and the record keeps each time that changed. The dialog starts a run as Auto unless you pick another. A run that names no mode is a Team, with the limits it has: a run kept from before there were modes is one.

**A budget.** Optional, and either box can be left empty: **tokens**, 1,000 to 100,000,000,000, and **minutes**, 1 to 10,080 (a week).

- **Tokens** are counted from each agent's own record of its conversation (see *the run in numbers*, below), which LlamaTree reads when the run starts, after each hand-in is frozen, when the run ends, and, for a run with a token budget, about once a minute while it has work under way, so a writer that works on quietly is seen too. A token budget is held against what was last read, not against what a session has used since: a session can go past it by what it uses between two readings, and the budget says so wherever it is shown. A session whose agent keeps no such record is outside the count, which is said beside the budget, and is never counted as nothing; a run none of whose sessions is counted can't reach a token budget.
- **Minutes** are by the clock from when the run began. The time the run waits for you (a question, a decision, a pause) counts as much as the time it works.

When a budget is reached, the run's dialog says **Budget reached**, with which budget it was and what was counted. That is not a failure and not a pass:

- **No new work is given out.** Nothing is mended by itself, no search for where a failure comes from is begun, and no review of what would land is asked for.
- **What was in hand is stopped and kept.** Each session with a task is stopped, and its task shows as interrupted, "not a failure". What a writer's folder held is kept as a commit under the run's own refs (`refs/llamatree/engineering/<run id>/budget-<attempt id>`), named beside the budget with its folder, which is left as it was. A review that wasn't in is made afresh when the run goes on. A hand-in that was already being recorded is recorded.
- **Nothing is deleted**, and nothing is recorded as a task's result that wasn't handed in as one.

It is then yours: type the budget as it is to be into the two boxes beside it (empty for none; each is the whole run's budget, held against everything counted since the run began, and not an allowance on top of what is used) and press **Raise the budget and carry on**, accept what there is, or **Stop run**. The new numbers must leave the run within its budget: more tokens than are counted, more minutes than have gone by since the run began. Raising is taken only for the stop you were shown, and only once what was in hand has been stopped and kept, which takes a moment. What was stopped is then ready to be given out again, and what was kept of it stays kept.

A run whose last result comes in as its budget is reached is not stopped: it has its result, the dialog says **Budget reached, result stands**, and nothing of it is thrown away. Raising the budget is then only for more work, such as a review of what would land. The same holds for a run that ended within its budget and has passed it since (its minutes went by afterwards): a review of what would land asked for then is refused, the budget is noted as reached at that moment, and it is given out once you raise it. One asked for while the run was within its budget, and still waiting for a free session when the budget is reached, isn't given out either: the budget is asked at the moment a task is given to a session, the stop is noted then, and the review goes out once you raise it.

**Examples of your own.** At the foot of the start dialog you can give examples that the result is held to besides its own tests. Leave the boxes empty for a run without them.

- **The examples are for**: *a bug fix* (they must fail on the commit the run starts from and hold on the result), *a refactor* (they must hold on both) or *a new feature* (they must hold on the result).
- **Command that judges them**: one command, run by LlamaTree. `{checkout}` stands for the folder of the commit being judged and `{evaluator}` for the folder the kept files are in. It ends well when every example holds; when one doesn't, it prints which.
- **Files to keep with them**: the program that judges and anything it reads, a line each (up to 16), from the session's folder or by full path. They are copied as they are when the run starts.
- **Examples**: a line each (up to 20): the name the command prints when the example doesn't hold, a colon, and what is expected.

They are kept in the run's own folder in LlamaTree's data folder (`engineering/<run id>/acceptance/v1`), outside the repository and every worktree, so the work being judged isn't what says what is expected of it. Their contents are compared with what was recorded each time before they are run: changed, they aren't run. Every session and every check runs as your own account, so this keeps work from rewriting what judges it by mistake or by weakening its own tests; it doesn't isolate a hostile process.

LlamaTree runs the command itself, in a fresh copy of the commit's files: on the commit the run started from, on each result once its checks have come to something, and on what a check against your branch combined. The command may take 300 seconds each time; the dialog has no box to change that. One that runs out of time, or stops before it reaches an example, shows nothing either way.

- **An example that doesn't hold on a result fails its checks**, though the checks' own commands ended well, and the result goes to be mended like any other whose checks failed.
- **A result the examples aren't shown to hold on is never Verified.** What they show is said with the result and listed with what stands in the way, with **Read what the evaluator printed**: what it printed for the newest version on the commit that is about (the result, or the commit the run started from where that decides), never an earlier version's or another commit's. While there is none, nothing is offered to read, and it says so.
- **Versions.** The examples you start with are version 1. A change to the examples or to what judges them is a new version, kept with your reason in a folder of its own; earlier versions stay where they are, and what was shown under them is no longer counted, also when the new version's files are the same as an earlier one's. The result is held to the newest, which is applied again wherever it is needed. So a new version takes back an offer already shown. While it hasn't been applied to what would be taken (the result, or what would land on your branch), nothing is offered, and **Nothing is offered to take now** says it is waiting for the examples to be applied; LlamaTree applies them by itself, and the offer is back once they have been applied and none of them fails. If Git can't give a commit's files when the examples are to be applied to it, that go counts for nothing and they are applied again, three times in all; after that it says the examples couldn't be applied and why, nothing is offered, and a new version has them applied again. If what applying them came to can't be saved, they are applied again the next time the run changes. An evaluator whose program isn't installed is different: the examples then show nothing and nothing is waited for, so the result can be taken, called **Checks passed, not verified**, with that reason. If the version doesn't hold on the result, or on what would land, it says that instead, unless you accepted that very failure as it is: under that version, with those examples, showing what they show now. A reason you gave for something else doesn't cover it, such as a failed check you accepted before the run had any examples. This LlamaTree can keep a new version, and its window has no control for giving one yet: a run started from the dialog stays at version 1.

**What happens.**

1. The lead's AI is asked for a plan: tasks that change files, each with what it's accepted by, where it may write, and what it builds on. The lead changes no files itself.
2. LlamaTree gives each task to a writer's session, in a Git [worktree](git.md) of its own at exactly the commit the task starts from. Tasks that could touch the same files don't run at the same time. A task that builds on another starts from that one's result.
   Meanwhile LlamaTree **tries your checks on the commit the run started from**, in copies, and says in the run's dialog what it found: whether they pass there at all, which tests they ran, and whether each of them still passes with one source file the plan may change broken on purpose. Checks that already fail, that can't be run here, or that don't notice broken code are worth knowing about before the work comes in, not after. The result's own checks are held against what was found here, so they wait for it: a writer that finishes first gets the same verdict as one that finishes after.
3. A writer **hands in in two steps**, and nothing is its result until the second.
   - First it says it is done. LlamaTree reads its folder **during that call, before it answers**, and **freezes** exactly what it read as a commit the run keeps; the writer is then told which commit and which files that is. The task shows **Handed in, not yet recorded**. If LlamaTree can't be sure what it read then (it was closed in the middle of the call, say), nothing is frozen from the folder as it is later: the writer is told to hand in again.
   - Then the writer **confirms** what was frozen, with a token it was given for exactly that commit. Only now is that commit the task's result, and only now is anything built on it.

   What is written to the folder after it was frozen is not part of the result: the writer is told which files those are, and they stay in the folder, where they are kept as a commit before the folder is cleared up. A writer that doesn't confirm within ten minutes is stopped with nothing recorded; the frozen commit and the folder are kept, and the task is yours to **Give out again**. A first confirmation that arrives after that time is refused and records nothing, whether or not LlamaTree had got round to stopping the writer; one that was recorded in time and is sent again gets the same answer as before. Work is recorded for a writer in no other way than this confirmation. A change outside what the task was allowed is refused, with the work kept. A review is handed in in one step, since it changes no files.
4. LlamaTree combines the pieces into one **candidate** commit, runs your checks on it, and starts each reviewer on it in a new session. Two reviewers of one candidate can't message each other until both reviews are in.
5. When the checks and every review are in and nothing is left for you to settle, the run is over, and its result is called one of these:
   - **Verified**: the checks passed with every test known by name, every check that runs tests was seen to load the result's own build (the grade **strict**, below), every review you asked for is clean, each of them of this very commit, any examples you gave hold on it, and nothing was accepted as it is.
   - **Checks passed. No review requested**: the checks passed, and you named nobody to review. Nobody but its writers has read the result.
   - **Checks passed, not verified**: the checks passed and the reviews are clean, and something still keeps it short of verified, which is said beside it: the tests are known only by how many ran, or which code the tests loaded wasn't observed strictly (a wrapper script, pytest, jest, anything but `dotnet test`: the line beside it names the check and says what is known of it), or the checks are commands of which none is there to run tests, or the examples you gave aren't shown to hold on it, or the pass was given by an earlier LlamaTree.
   - **No checks were agreed, not verified** (or **No checks were agreed. No review requested**): the run has no check with a command in it, so nothing LlamaTree ran says the result works. The dialog doesn't start a run without a check; this is what a run without one is called, rather than "checks passed".
   - **Not verified: accepted as it is**: you accepted a failed check or a reviewer's finding. Your reason is kept beside it, with the commit and the failure or finding you accepted it for.

   This is worked out in one place, so the run's dialog, the Run panel, what the lead's AI is told and the run's record all say the same thing, with the same lines beside it: what the checks came to, where each review stands, and what was accepted. "Verified" appears only for the first.

   **What Verified needs of the checks.** Every check that runs tests must have the grade **strict** for where its tests took their code from. Today that means a .NET check: a `dotnet test` (or `dotnet vstest`) step whose test process LlamaTree sees loading the result's own build, compared by content. **Preview**, **noticed** and **tests only** are passes of the check and leave the result at **Checks passed, not verified**; **unproven** and **not this candidate** are not passes. For Python and Node there is only a preview probe: the interpreter is asked where it would find the application's module, and what the tests loaded isn't observed. The grades are set out under *Limits of the preview*, below.

   The candidate is a commit kept in the repository, on no branch of yours; the run's dialog, the Run panel, the lead's AI and the run's record all give the same one command that takes it, `git merge --ff-only` with the commit's full id, or all give none and say why. The result's own command is given only while the result has never been checked against your branch (below); the dialog looks at your branch before it shows any command. That command moves your branch to the candidate itself, or does nothing: if your branch has moved since the run began, Git refuses, because merging the two would make something nobody checked. Afterwards `git rev-parse HEAD` must print the candidate's id (Git also reports success when your branch is already ahead of it, having taken nothing), and `git rev-parse HEAD^{tree}` prints the tree the dialog names, the files the checks ran on. A result you **accepted as it is** is offered the same way, marked as not verified, with your reason beside it.

**Taking the result when your branch has moved.** **Check it against my branch as it is now**, in the run's dialog, looks at the lead's folder. If your branch is where the run began, the result itself is what lands. If it has moved, LlamaTree combines the result with your branch in Git's own store and judges that combination the way it judged the result: it runs the checks on your branch as it now is and on the combination, and the combination passes only if it ends well, tests the copy it is given, and runs every test that your branch runs *and* every test the result ran. Where tests are known only by number, that is worked out from the numbers (each side's count, less what both started with), and isn't a pass when the numbers can't show it. A test either side had that the combination lost is named, and nothing is offered. If your branch moves again while this is being checked, it starts again from where the branch is now, twice at most; after that nothing is offered and it says the branch kept moving. A combination that passes is offered with `git merge --ff-only`, marked **checked, not reviewed**: the reviews were of the result alone, and nobody has read the two together. If it fails, or the two change the same lines, nothing is offered and it says why; the run's own result stands as it was. Your folder, index and branch aren't touched at any point.

Each time you ask is a new check against your branch, and **only the latest one can give you a command**:

- From the moment you ask, nothing from before is offered, the result's own command included: not while the new check runs, not when it came to nothing, and not when LlamaTree couldn't save what it came to. The dialog says **Nothing is offered to take now** and why. Check it against your branch again.
- Once a check has been made, what it came to decides what there is to take, and the result's own command is not shown beside it or in its place. A check that passed gives its own command. One that found your branch already holds the result, that the two change the same lines, or that the combination doesn't pass leaves **nothing** to take, and says so.
- A command is given only while LlamaTree has seen, after it saved that check, that your branch is still where the check found it. It looks again when you open the run's dialog, when the lead's AI asks where the run stands, and when the record is saved. If your branch has moved, or can't be read, nothing is offered and the reason says which.
- Earlier checks stay with the run and in its record as earlier looks, with nothing to run.
- After LlamaTree has been restarted, a command from a check is offered again only once LlamaTree has seen that your branch is still where that check found it. It looks when you open the run's dialog. A check that was still running when LlamaTree closed came to nothing.
- If your branch already holds the result, it says **Already there**, and offers nothing.

After taking what a check offered, see for yourself that it was taken: `git rev-parse HEAD` must print the commit in the command, and `git rev-parse HEAD^{tree}` the tree the dialog names, the files that were checked. Git also reports success when your branch is already ahead of that commit, and then nothing was taken.

**Having what would land reviewed.** When your branch has moved and the combination passed, what would land is a commit the run's reviews never read. **Review combined result**, in the run's dialog (listed there too as **Review current branch result**), gives exactly that commit to a reviewer of the run, in a new session held to reading as any reviewer's is. The lead's AI can ask for the same with `engineering_review_landing`, when you ask it to, also for a run that is over. Your branch is read first, and a review is given out only of what is offered to take at that moment: once your branch has moved again, can't be read, or what was combined is withheld for another reason, none is, and you are told why (check the result against your branch again, then ask). Your branch can't be read when Git doesn't say where it is within a minute (a Git that hangs on a lock, a drive that went away), or when the folder was switched to another branch each time LlamaTree read it: the branch's name and its commit are read together, so that a switch between two of Git's commands is never taken for the branch you checked against. Nothing waits behind such a read; look again when Git answers. You can take the result meanwhile: the review changes what would land is called, not whether you may take it.

The review counts only once LlamaTree has read your branch again, after the review came in, and found it where the review was given for. The dialog says where it stands under **Reviews of what would land**:

- *being reviewed as it would land*: asked for, and not in yet.
- *its review is in and not counted yet*: LlamaTree hasn't read your branch since, or couldn't. It looks again whenever the run is looked at: when you open the run's dialog, when the lead's AI asks where the run stands, and when the record is written.
- *reviewed as it would land*: a fresh session read the combined result itself and found nothing. What would land is called verified only if the rest holds for that very commit too: its own checks passed with every test known by name and the grade strict, your examples hold on it, and the run's own result is verified. Otherwise it says "checked and reviewed, and not called verified", and why.
- *reviewed as it would land, and the reviewer found something*: yours to take as it is or not.
- *its review no longer counts*: your branch moved again, or your folder has another branch checked out now. Check the result against your branch again, then ask for the review again.
- *required guard missing*: the reviewer's session didn't have the guard its role requires and found nothing, so it isn't counted as a clean review.

It is refused, with why, while the result hasn't been checked against your branch, when your branch hadn't moved (what would land is the result itself, which the run's own reviews read), when the combination didn't pass, when the run has nobody who reviews, when the run is at its budget, and when one is asked for or in already.

**The run's record.** Once a run is over, **Write this run's record…** writes `record.md` and `record.json` beside the run on this computer and shows them in their folder. They hold the goal, the commit the run started from, the result and the exact tree the checks ran on, each command, each go at the checks with a digest of what it printed, who reviewed and how they were kept to reading, and everything you accepted with your reason. They also hold how the run went: the mode and each time the number of writers changed (`mode`), what each reviewer's session was started with and whether its guard was seen, with any fallback to another AI (`launches`), the budget and each time it was reached (`budget`), the requests between tasks (`requests`), each search for where a failure came from (`diagnoses`), your examples with every version and each time they were applied (`acceptance`), the run in numbers (`numbers`), and what stood between the result and its being verified and offered when the record was written (`blocks`). With the repository and the record, someone else can see whether a branch holds what was checked (`git rev-parse <branch>^{tree}`) and run the same commands. It is LlamaTree's account of what it saw, not a signed proof, and it is sent nowhere.

Since format 4 (`"format": 4` in `record.json`) the record also holds:

- **Before and after, test by test**: for each check that runs tests, what its tests came to on the commit the run started from and on the result, and each test that stands differently in the two, by name (`cases`). Where either side is known by number only, or its list is no longer kept, the record says so and names no test.
- **The rules the run was held to** (`policy`): the number of the check rules (`rules`), what "verified" asks, whether a review was asked for and whether the reviews were kept independent, the examples' version, the mode and the limits, your constraints, and where each check's commands ran and with what access.
- **What the record can't say** (`missingEvidence`): output that is no longer kept or was cut short, a go whose steps weren't recorded, tests known by number only, a review that isn't in or was made without its guard, no examples given, a combined result nobody reviewed as a whole. An empty list means nothing was found missing, which is not the same as everything being shown.
- **What you accepted, by number** (`approvals`): every "accept as it is" in the order you decided it, the ones that no longer stand with when and why they stopped. A number names one decision for good.
- **Every go at every task** (`attempts`): who had it, from which commit, what was handed in and what became of it.
- **The branch and what the reviews read** (`target`): where your branch was when it was last looked at, the commit and tree the run's reviews were given, and whether what would land on a moved branch was read by anyone as a whole.
- **Each command in its parts** (`executable`, `arguments`, `seconds` under `checks`, and `reportFiles` where a step says how many report files it writes each go), which is what a replay runs.

Everything in it is an observation LlamaTree made on this computer, and the record says so at its top: it is not a guarantee that the code is correct or that the checks test what matters. A record written by an earlier LlamaTree (format 3 or before) has none of these parts and is read as it is; nothing is added to it.

**A copy to share.** The record stays on this computer. **Write a copy to share…** writes `record.shared.md` and `record.shared.json` beside it, and leaves the full record as it is. LlamaTree sends it nowhere. What the copy guarantees is narrow, and it is this:

- **In each command of the checks and of your examples**, which the record keeps in its parts (the program and each argument): the value after an option that names a secret (`--token`, `--api-key`, `--password`, `-pwd`, and with a slash, `/password`, on Windows, or elsewhere when no file of that name is there) is replaced by `<redacted>` whatever it begins with, and so is a value given to such a name in the same argument (`--token=…`, `-p:Password=…`, `DB_PASSWORD=…`, `auth:…`). A value in quotes that was split at its spaces when you set the check is replaced to where the quote closes.
- **Everywhere**: the sign-in part of a URL, a value given to such a name in a URL’s query, and tokens in the shapes GitHub, OpenAI, Anthropic, Slack, AWS, Google and npm issue them.
- **Where LlamaTree wrote a sentence that quotes such a command** (what a step did, why a result is short of verified, what is missing): the command in it is written again from the redacted parts, and nothing else of the sentence is changed. A sentence that still shows such an option, or repeats a value that was taken out (six characters or longer, also in other case, or as a URL or JSON writes it), and can’t be written again that way, is left out whole and says so. A sentence isn’t mended word by word, since it would then say something that wasn’t seen. A command the record keeps only as a line is left out the same way when it names a secret. The copy lists which texts were written again and which were left out (`regenerated` and `leftOut` under `redacted`).
- **What you and the sessions wrote** (the goal, constraints, reasons, task titles, what a session said of its work or its review) keeps its words. A value taken out of a command is replaced there where it is written again and is six characters or longer (also in other case, or as a URL or JSON writes it), or stands right after its option, whatever its length.
- **What has a fixed set of values** (outcomes, states, labels, ids, commits, trees, digests, dates) and every number is never searched for a value: a secret that happens to be `passed` or `0` takes no outcome and no number with it. Commits, trees and digests stay, since they are what the record is checked by.
- Your home folder becomes `~`, the temporary folder `<temp>`, your account’s name `<user>`, the computer’s name `<host>`, and the fingerprint of the computer the checks ran on is left out.

What it does not guarantee: a secret you typed into the goal, a constraint, a reason or a review, or that a session wrote, which has none of those token shapes and is no value of such an option, is not found; nor is a value shorter than six characters written again away from its option, a value written again in some other encoding, or a secret after an option whose name doesn’t say so. So read the copy before you send it. A command with a redacted argument can’t be replayed from the copy.

The same copy can be made from a command line, from a record already written: `LlamaTree --engineering-share <path to record.json>` writes `record.shared.json` and `record.shared.md` beside it, prints where and how much was taken out, and sends nothing anywhere.

**Replaying a record.** Someone with the repository and a run's `record.json` can run the record's commands again on the record's commit and see whether they come to the same:

```
LlamaTree --engineering-replay <path to record.json> --repo <folder of the repository>
LlamaTree --engineering-replay <path to record.json> --repo <folder of the repository> --run
```

Without `--run` nothing is run. It prints what the replay needs, each marked `ok` or `MISSING` (the record can be read and isn't from a later LlamaTree; the folder is a Git repository; the record's commit is in it, and its files are the tree the record names; each command's program is found on this computer), and each command in its parts as it would be started, with where its program is and what access it has. Nothing is fetched and nothing installed for you.

With `--run` it runs each set of checks in a new copy of the commit's files in a temporary folder, as a run does, and prints for each command what **matched** the record, what **DIFFERED** and what **couldn't be compared**: whether it ran, its exit code, how many tests ran, passed, failed and were skipped, which tests by name, and the tree. A step that says how many report files it writes each go is held to that number in a replay too (`reportFiles` under `checks`). It then says what that comes to: **Everything compared matched the record** only when nothing differed and nothing was left out; **Partly compared** when even one thing couldn't be compared (the record holds no go to compare with, holds the tests' names only as a list in the order its runner wrote it, or neither the record nor the go now has the tests by name, since the same number of tests is not the same tests), whatever else matched; **DIFFERED** when anything did. Running on another computer than the record's is said as a note, and is not by itself something that couldn't be compared. It then says what a replay doesn't show: what the checks printed isn't compared (it holds times and folders), and the reviews, your examples, the copies with a file broken on purpose and the comparison with the starting commit are not made again. A copy made to share whose commands had something taken out can't be replayed, and says so.

A replay is a look and nothing more. It uses the commit, not your folder: your branches and uncommitted work are not touched, and it checks that afterwards. What it ran is deleted when it is done and is never a run's evidence, no result becomes verified by it or stops being, and it lands nothing. Taking the result stays a separate step, which a replay neither does nor offers. At the end it says what the record said of it when it was written (`git merge --ff-only <commit>`, and that `git rev-parse HEAD` must then print that commit and `git rev-parse HEAD^{tree}` the tree that was checked), in a sentence and as history: a replay reads no branch, so it is not a command for your branch as it is now. For that, open the run and check the result against your branch. When the replay differed from the record, or couldn't be made, it repeats nothing the record said of taking the result, and says that it doesn't.

Both commands are part of the preview, and say so and do nothing while it is off. They end with 0 when done (a replay: everything compared matched), 1 when a replay differed or was only partly compared (anything at all couldn't be compared), 2 when something needed is missing, 3 when the preview is off. On Windows LlamaTree is a window program, so a command prompt doesn't wait for it: send its output through a pipe (`LlamaTree --engineering-replay … | more`) or to a file to read it in order. A separate profile is chosen as ever, with `LLAMATREE_DATA`.

**When something isn't right.**

- **A check fails, or a reviewer finds something.** LlamaTree gives the candidate to someone who writes, to be mended, and then checks and reviews the result again from nothing. Whoever mends it may change only the files the plan's tasks could; if that isn't enough, it asks you. It does this by itself up to twice: for what a reviewer found, and for a check that ran and failed where it passed before the run began. After that, or for a check that failed the same way before the run began, one that couldn't be run (a tool that isn't installed, a check that ran out of time), or one LlamaTree can't tell from a failure that was there before, it's yours: **Have it mended**, or **Accept as it is…** with a reason that is kept with the run. Nothing an AI says turns a failed check into a pass.
- **A check fails in a new way, and more than one task changed files.** Before anyone is asked to mend it, LlamaTree looks for the tasks the failure comes from. It runs the checks once more on the very same files, to see that the failure repeats, and then on combinations of the tasks' commits, to find the smallest that shows the same failure. The run's dialog shows this under **Where a failure comes from**: **Looking**, then **Isolated** (one task, or several tasks together) or **Nobody blamed** (the same tree didn't fail the same way twice; whether the failure repeats isn't known; the search stopped before it was through; or nothing was searched, with why). Each go has its own **Show what it printed**. Where the failure was isolated, whoever mends the result is told which tasks it comes from, the files they changed, the commit that shows it with only that work (kept under the run's refs) and which tasks to leave as they are, and the repair is offered first to whoever wrote those tasks.

  **A diagnostic go is never evidence.** It is a diagnosis, not a result: no result rests on it and nothing is called verified by it. The mended result goes through all the checks and reviews again, and only they say whether it passes.

  **The limit.** A run may make 8 diagnostic goes, all its searches together. A run can be started with another limit, from 0 to 64, and 0 turns the search off; the start dialog has no box for it, so a run started there has 8. Nothing is searched when the same failure is there on the commit the run started from, when the checks couldn't be run to an end, when the failure can't be told from what was there before, when only one task changed files, when the goes are used up, or when the run is at its budget: a search is new work, and none is begun there.

- **The run reaches its budget.** See *A budget*, above: what was in hand is stopped and kept as commits, nothing is deleted, and it is yours to raise the budget, accept what there is or stop the run.
- **A review is shown as "Required guard missing".** The reviewer's session wasn't seen to have been started so that it can't change files (see [How sessions are used](#how-sessions-are-used)). A review that found nothing that way isn't counted as clean, and it is yours to **Accept as it is…**, with a reason.
- **What you decided on has changed meanwhile.** **Have it mended**, **Accept as it is…**, **Run the checks again** and **Give it out again** are each taken only for the failure or finding you were shown. If the result was mended, or its checks or review were done again, before your decision arrived, the decision is refused, nothing is changed, and the dialog shows the run as it is now for you to decide on. A reason you wrote for one failure is never used for the next one.
- **A worker needs a decision.** Its question appears in the run's dialog, and its task's time stops while it waits. The other tasks carry on.
- **A worker takes too long.** After the **minutes a task may take** that you chose when starting the run (45 unless you changed it, between 5 and 240; the Run panel and the lead's AI are told the number), not counting time it waited for your answer, its session is stopped and the task is held for you, with its folder kept. **Give it out again** starts a new session on it.
- **You stop the run, or the checks are overtaken.** Checks still running for a result nobody is waiting for (the run was stopped, the plan changed, you had them run again) are stopped.
- **The plan was wrong.** The lead can give the plan again, up to three times. A task given exactly as before keeps its work; whoever was at work on a task that changed or was left out is stopped, with their folder kept; and the combining, the checks and the reviews are done again.
- **LlamaTree quit while a run was under way.** Nothing is started again by itself. What was under way shows as interrupted until you give it out again. A hand-in that was frozen and not yet confirmed is kept as it was, frozen and not recorded.
- **A reviewer's finding is mended, or the plan changes, after you accepted something as it is.** What you accepted was for that result and isn't applied to the next one. It stays in the run's record under **Accepted earlier, and no longer stands**, with your reason, what it was for and when it stopped applying.
- **LlamaTree couldn't save a run when it opened it again.** The run is **held**: it is shown exactly as it was kept, and until it can be saved no task is given out, nothing handed in is taken, nothing can be decided, and nothing is offered to take. Its workers are shown that the run is held and given nothing to act on, and their tools refuse before reading a folder or recording anything. Nothing of it was changed or lost. Put right what stopped the save (a full disk, a file another program holds, a folder that became read-only), then **Try again** in the run's dialog. LlamaTree also tries again by itself every half minute.

**Your side of it** is the run's dialog (the session's menu › **Engineering run** › **Manage this run…**) and the **Run** panel beside the lead's terminal: answer questions, decide on failures, **Pause**, **Carry on**, **Stop run**. Each of those is for the run the dialog was showing: if that run finished meanwhile, it is refused and the dialog says so, and a run that is over is never marked stopped or paused afterwards. A worker's permission prompts are answered in its own session, which the dialog opens. The decisions are made in the dialog; the [Run panel](panels.md#the-run-panel) shows where the run stands.

**The lead's side of it.** The lead's AI plans, watches and reports; it decides nothing that is yours. Once the run is over it can still read it (`engineering_status`, and `engineering_read` for what the checks printed and, where it is told to read what the evaluator of your examples printed, for that too, by the id it is given, a page at a time) and, when you want one, ask for a review of what would land (`engineering_review_landing`). It can change nothing else: every other tool answers that the run is over. It is told what the result is called in the words you see, and to report it in those terms. No other session can read a finished run.

**Between the workers.** Whoever has one task can ask whoever has another, without the lead taking part: *which error code does the API return for a duplicate booking?* The worker's AI asks with `engineering_ask_peer`, naming the other task as the run names it. Whoever has that task is told, and answers with `engineering_decide`, once. Whoever asked can take the request back with `engineering_withdraw`. You see each under **Asked between tasks** in the run's dialog and in the Run panel: who asked whom, the question, where it stands (*waiting for an answer*, *answered*, *withdrawn*, *answered too late, and the answer not taken*, *passed to the lead*, *passed to you*) and what was decided. The record holds them too.

- **A decision is words.** It changes nothing about what either task may change: that stays what the plan says.
- **What isn't a peer's to settle is passed on.** A request that would change what a task covers or who has it goes to the lead, to settle through the plan. One where what is wanted isn't clear goes to you, as a question in the run's dialog. Whoever asks can mark it so, and whoever is asked can pass it on that way instead of answering.
- **An answer is for the task as it was when it was asked.** One that comes after the plan changed, the run was stopped or the task went to someone else is not taken, and a request whose plan or owners changed is withdrawn, with why.
- **Limits.** A question or an answer can be up to 4,000 characters, a task can have five requests waiting at once, and a request that would leave two tasks each waiting on the other is refused.

**Keeping the reviews independent.** Two reviewers of one candidate are always kept apart: nothing passes between them, by a message or by a request, until every review of it is in. A run can also keep its reviews independent of everyone else: while a review of the candidate is still to come in, nothing goes to a reviewer from the lead or from anyone who wrote. The run's dialog then says "Reviews are kept independent", and the record says so. That option is off unless a run is started with it: tick **Keep the reviews independent** under the reviewers in the start dialog. The box is off while nobody reviews, since there is then no review to keep anything from. It can't be changed once the run has started.

**Afterwards.** Each go at a task leaves a worktree and a branch (`team/eng-…`). **Engineering run** › **Clear up after finished runs…** lists them, and removes the ones you tick. Before a folder goes, anything in it that was never handed in is kept as a commit; files Git ignores are kept nowhere, so a folder that has any goes only when you tick that too. A folder that is no longer on the run's branch is left alone.

The dialog's last line gives **the run in numbers**:

- how long it took by the clock, and how many minutes agents were at work, added up over everyone (more than the first when work went on side by side), in how many sessions and how many goes at tasks;
- how many tasks are done, how many were given out again, how often the result was mended and the plan changed;
- how often the checks were run, with the goes no result rests on counted apart: on the starting commit, to compare a failure with, with a file broken on purpose, again on the same tree, and on your branch as it stood;
- how many decisions were yours, how long the run waited for you (on questions, and on decisions), and how long its checks waited for something shared. A time the run didn't keep reads "unknown", never nothing.

To compare a run with one AI working alone, give both the same commit, goal and checks.

It also gives **what the run used in tokens**: the total, and how many of those were read from cache. LlamaTree adds this up from each agent's own record of its conversation, read when the run starts, after each hand-in is frozen, and once more when the run ends. Claude Code, Codex and Antigravity keep such a record; a session of an agent that doesn't (Grok, OpenCode) is named as *not counted (unknown)* rather than counted as nothing, and while no session is counted the line reads "tokens used: unknown". A later reading that is lower than the one before, with nothing to say whether the conversation began again, isn't added: it is kept apart as an estimate, shown as "perhaps … more". The writers' and reviewers' sessions are counted from their first word. The lead's session was there before the run, so it's counted from when the run began. What it cost isn't worked out, since that depends on your plan. The run's record holds the same numbers, and for each session how many tokens were sent to its model, read from cache and written by it.

### How sessions are used

- **A writer keeps its session for the whole run.** When it hands a task in, its folder is frozen, and recorded once it confirms what was frozen. Its next task is typed into the same session, with the folder put at the commit that task starts from. Anything it wrote after handing in is kept as a commit and isn't carried over. All the sessions are stopped when the run ends.
- **Writers take their next task themselves**, if you tick that when starting. A free writer is told when a task is ready and takes it with `engineering_claim`. A task nobody takes in ten minutes is given out by LlamaTree, and so is each writer's first task, and every review.
- **A reviewer gets a new session for each review, held to reading where its AI can be.** Claude's is started without its file-editing tools (`--disallowedTools Edit,Write,NotebookEdit`; a shell command that writes still goes by Claude's own permission settings), and Codex's in its read-only sandbox (`--sandbox read-only`; it asks you in its own session before anything that writes). Neither is added to a command that already picks its own tools, sandbox, approvals or profile, or that isn't the agent's interactive interface. LlamaTree has seen no way of holding Antigravity, Grok or OpenCode to reading, so a reviewer of theirs is only told to change nothing.
- **The guard counts only once it has been seen.** After a reviewer's session starts, LlamaTree reads the command it was started with. Only when that carries what was asked does the task's row say "can't change files". It carries it when the program is that AI's own (`claude`, `codex`, by name: the same words given to any other program count for nothing), when the guard is an option of it and not the value of another option or words in quoted text, when it is there once, under the name that was asked, with exactly the value that was asked, when nothing else on the command sets the same thing another way (Claude's `--tools`; Codex's `-s`, a profile, a bypass, or a `-c` setting that names the sandbox, approvals or permissions), and when the command runs the AI's interactive interface. LlamaTree reads the command with the options each AI's own help lists; an option it doesn't know may take what follows as its value or undo the guard, so a command that has one isn't counted. Until then, when the session was started without it, and when the command couldn't be read, the row says **Required guard missing**, with why: what isn't known to have been given isn't counted as given. The same holds for a review in a run kept by a LlamaTree that didn't yet look at what a session was started with, or that kept nothing of how its sessions were started, and for one kept as seen without the command that was seen: its guard was at most written down as given and never seen, so when the run is opened again that review reads **Required guard missing**, and a result that was called verified on it is **Checks passed, not verified** until you accept it as it is or have it reviewed again. The guard is counted for the process that hands the review in: when a reviewer hands in, LlamaTree reads again what its session's process was started with. If you edited the session's command and restarted it meanwhile (**Rename / edit command**, then restart), the review counts only if the command it was restarted with still carries the guard; restarted without it, or when the command can't be read then, the review reads **Required guard missing** and says what its session was restarted as, and stays so. Editing the command without restarting changes nothing: the running process has what it was started with. A review that found nothing without its guard is not a clean review. It is yours to **Accept as it is…**, with a reason, and the result is then *accepted as it is*, never verified.
- **Which AI fills a role.** Only the AIs you chose for the run are used. A role's own is used when it can give what the role needs: for a reviewer, a session that can be held to reading; for a writer, a command that doesn't itself keep it from changing files (as Claude's plan mode and Codex's read-only sandbox do). When it can't, or can't be started here now, and another of the run's AIs can, that one is started in its place and the task's row says **Fallback**, with which and why. When none can, the role's own is started all the same, and what the role requires is kept as missing.
- **A review's folder must be as it was given.** Whatever the AI, a review is counted only if its folder is exactly as it was given: when the review is handed in, LlamaTree compares the folder with the candidate, and a reviewer that changed, added or removed a file has its review refused, with the files named and the folder kept. Files Git is told to ignore, such as what a build leaves, don't count.
- **With no window open, a run goes on.** Checks run. A worker whose AI is a program LlamaTree starts directly with its task (Claude's usually is) starts and works unseen, and its terminal shows what it wrote when you open a window. One whose first prompt has to be typed once it's up (an AI started through a script, as Codex usually is) waits for a window: its task says so, and its time doesn't run meanwhile. **Quit** still stops everything.
- **How many at once.** A run has as many sessions with a task at the same time as you chose under **At once in this run** when starting it (1 to 4, and 2 unless you changed it), reviewers included; the writers at work at once are the lower of that and the writer pool. All the runs of a profile together have four; `"maxSessions"` in `engineering.json` changes that (1 to 16), and is read when LlamaTree starts. A task that is waiting for you holds no session.

**Limits of the preview.**

- The lead must be an AI agent on this computer, and a session is in one team at a time: it can't lead a run while it leads or takes part in a workflow.
- A run has up to 12 tasks.
- **A run takes up to 20 constraints**, a line each, of up to 500 characters each: what it must keep to, shown to the lead and to every worker with its task. A start with more lines or a longer one is refused, saying which line: nothing is cut to fit, since a constraint that was dropped would bind nobody.
- **A report that lists a failed test fails the check, whatever the command ended with.** A wrapper that swallows a failure and ends with exit code 0 is shown as failed, with both said ("The command ended with exit code 0, and its report lists a test that failed"). Each command of a check is shown for itself: what it came to, its exit code, and where the two disagree.
- **A check that is there to run tests has to show that it ran them**, each such check for itself: the tests one command ran never count for another. One that ends well having run none, or fewer than you asked for, or whose report is missing, was there before the command ran, isn't whole, or lists fewer tests than it says it ran, isn't a pass: it's shown as not a pass, and it's yours to settle. A check you made a **Command** passes by its exit code alone and is trusted to fail when something is wrong; the run's record says which each one was.
- **A check that ends well on the starting commit and shows no test** (a project with no tests yet) has none there to go missing, and the result says so. One that ends badly there without showing its tests may have stopped before them, and the result can't then be a pass: accept it with the reason.
- **A number counts the tests that passed.** If a check fails on the commit the run started from, the number read there may leave out the tests that failed, so one of those removed by the run wouldn't show; the result says so. A report file doesn't have this limit.
- **Tests known only by number can be swapped.** Where LlamaTree reads a number a command prints, it knows how many tests ran and not which: a test removed and another added leaves the number as it was. The result says so: "Only how many is known, not which", and a result that rests on such a check is **Checks passed, not verified**, never **Verified**. And the same number stands as a pass only while the work left its own tests alone: see *A same number of tests* under the check rules below. The same holds when a report's names can't be kept (a list too long to keep, or a disk that refuses): the tests then count as known by number only, and the check's line says why. Have the command write a TRX or JUnit report (for `dotnet test`: `--logger trx --results-directory TestResults`, report at `TestResults/*.trx`) and each test is known by name, so a missing one is named.
- **A failing check is compared with the commit the run started from** to tell what the run broke from what was already broken: by which step fails, and, where the same step fails on both, by the tests and compiler errors each names. It is called an old failure only when nothing new shows: the same step, the same exit code, no failure named now that wasn't named before, no test gone, no error line the starting commit didn't print, and output that wasn't cut short. Anything else (a new error beside an old one, a crash, a timeout, fewer tests) is either the run's failure, which is sent to be mended, or said to be unclear and left to you. It is never guessed to be an old failure.
- **The checks run in a clean copy of the result, and only test it if they find their code there.** A project whose tests reach their code by a fixed path to your own folder (a Python package installed in editable mode, a `PYTHONPATH`, a path written into a settings file) tests your folder, not the result, and can pass on work that is wrong. LlamaTree looks for this when the run starts and again on the result itself: in a second copy of the result it breaks a file, runs every check, and sees whether each tests check fails. The file is a source file the run changed; failing that, one the plan may change, then a changed file of another kind (not one that only says how the project is built), then any source file. If a check misses it and the run changed another source file, that one is tried too; no file the run left alone is. A check that notices none isn't seen to test the work, and its pass isn't taken as one: the result is "not a pass" and says which check and which file. Three things bear on that. A .NET test run names the file it tests: one outside the copy is refused outright. For `dotnet test` LlamaTree doesn't need a broken file at all where it could watch what the tests loaded (**strict**, below). And a check that misses the file while its output names the folder the run was started in is taken to be testing that folder.
  This has limits you should know. A check that notices is known to read *something* in the copy, not to take all its code from there. And noticing has to be the tests' own doing: a command that builds and then tests fails on the broken file in its build half, whatever its tests then load, and that no longer counts (below). Keep the build a check of its own, before the tests, so each is judged for itself.
- **Where a check's tests took their code from is kept as four facts and a grade** (since check rules version 3; this LlamaTree's rules are version 4, and every result keeps the number of the rules that judged it). The line of each check that is there to run tests ends with them, as in "Where its tests took their code from: noticed (build shown, tests ran shown, code loaded shown, behaviour not applicable)", followed by what the third rests on:
  - **build**: the result was built from the copy;
  - **tests ran**;
  - **code loaded**: the application code the tests loaded is the result's;
  - **behaviour**: the examples you gave for the run hold on the very files this check ran on (see *Examples of your own*, above). For a run without examples this reads "not applicable".

  Each is **shown**, **not shown**, **contradicted** or **not applicable**. "Not shown" means nothing observed says either way; it is never taken for shown. Together they give the check's grade:
  - **strict**: built from the copy, tests ran, and the application code the test process loaded is that very build, compared by content. This is observed, not inferred: LlamaTree has the .NET runtime write down which assemblies each process loads, and changes nothing in your project. Only `dotnet test` and `dotnet vstest` can be strict. What must be loaded is the work's own code: every project of the copy that isn't a test project and has a file the result changed (anything but documentation) must be among what a test process loaded, as the copy built it. Documentation here is a file with an ending such as `.md` or `.txt`, a file named exactly `README`, `LICENSE`, `CHANGELOG` or `NOTICE`, or a file under `docs/`; a source, project or settings file is never documentation, whatever it is called, so `LicenseValidator.cs` is the application's code. A helper project the tests lean on, loaded as built, doesn't stand in for an application they never loaded: the check's line then names the project the work changed, and a file is broken in a copy to find out, as for a check nothing watched. Where the result changed no application project (tests or documentation only), the line says so: the tests ran on the copy's build, and no more is claimed.
  - **preview**: for a Python or Node check that names the application's module, its own interpreter is asked where it finds that module. That says where the code would be found, not what was loaded, so it is marked as a preview and never called strict. The start dialog has no box for the module yet, so a run started there doesn't get this grade.
  - **noticed**: with a file broken in a copy, the tests themselves ran and came out differently, so they read the copy. Which files they loaded wasn't observed.
  - **tests only**: a `dotnet test` whose test process was observed, in a copy where every project is a test project. The tests are the copy's build; whatever application code they test isn't a project of the copy, so it was matched to no build.
  - **unproven**: nothing shows where the tests took their code from. Not a pass.
  - **not this candidate**: the tests used code from another folder, or with other contents than were built. Not a pass.

  A check of any other kind (pytest, jest, `cargo test`, a wrapper script, anything known by a report or a pattern) can be **noticed** at best, and so can `dotnet test` where what it loaded couldn't be read (a test process on .NET Framework writes nothing down): a file is then broken in a copy to find out. Strict, preview, noticed and tests only all count as passes of the check, with the grade said beside each. Only strict lets the result be called **Verified**: with any other grade on a check that runs tests, a result whose checks passed and whose reviews are clean is **Checks passed, not verified**, with the check and the reason beside it. The same holds for what would land on a branch that moved, by the checks that were run on that very commit.

  Two things that passed under the earlier rules don't any more:
  - **A build that stops before any test.** A check that, with the file broken, stopped before any test ran has shown that it builds the copy, and nothing about where its tests take their code from. It is unproven: "builds the copy it is given, and nothing shows that its tests use what it built". Accept it as it is with the reason, or give checks whose tests can be seen to use the copy.
  - **A same number of tests, after the work touched its tests.** Where a check's tests are known only by number, running no fewer than before stands only while the work left the tests it had alone. If the work itself took out a test or an assertion, marked a test to be skipped, or changed which tests are run, the same number can be other tests, and it isn't a pass: the line says what the work did and in which file. Have the check name its tests (a report file), or accept it as it is with the reason.

  And since rules version 4, the file a test runner says it tested is the tests' own and never the application they test, whatever its project file says. A test project often gets its test packages from a `Directory.Build.props` above it and has nothing in its own file that marks it; under version 3 such a project, alone in the copy, was taken for the application and graded strict on its own build. It is **tests only** now. A strict grade given under version 3 may rest on that and keeps nothing that tells, so it is read as every pass by earlier rules is.

  A result judged by earlier rules is told apart by its number, and is not read as if these had judged it.
- **A command that may run tests is never taken as a plain command unasked.** Anything with "test" or "spec" in it, the words `check`, `verify`, `ci` or `t`, or a test runner's name, has to be set to Required tests or Command by you. A command that gives no such hint (`make`, `./build.sh`, `python run.py`) is a Command: it passes by ending well, and its row says it isn't taken to have run tests.
- **A pass without a test the starting commit ran isn't taken as a pass.** Deleting or skipping the tests that fail is the cheapest way to make them pass, so it's yours to settle: accept it with the reason if the tests were meant to go, or have it mended. Where tests are known by name the missing ones are named; where only by number, fewer is noticed, and a swap is only where the work's own changes show it touched its tests (above). If the checks couldn't be tried on the starting commit, or couldn't be run to their end there (out of time, a tool missing), there is nothing to hold the result against, and it can't end as a pass until they have been: **Run the checks again** tries them there again first.
- **A pass given by an earlier LlamaTree is marked "Passed, by earlier rules"**: nothing was kept of what each check did, or less was asked of it than is now (a pass read under rules version 3 is one), so what it rests on isn't known. The same goes for a pass that carries today's rules number and doesn't have, for every step of its checks in order, that step's own record that it ran, ended with 0 and passed, or doesn't say which run made it and what for: these rules keep all of that with every pass they give, so one without it isn't theirs. (A pass that comes in now without them isn't recorded as a pass at all.) What would land on your branch unchanged is called what the result is called now, and not what it was called when it was checked against the branch. That is said of the latest check against the branch only, the one there is something to take from: an earlier one, which a later check has taken the place of, stays as it was kept, and the record gives what it was called at the time as that (`wasCalled`). Opening a run also writes in nothing about a review of a combined result that the run didn't keep when the review was given out: a review with no note of the commit and branch it was given counts for nothing. A run that was still under way has those checks run again when it is opened; one that was already over keeps its result, with the mark. A run this LlamaTree saved isn't opened by an earlier one.
- Separate worktrees keep the workers out of each other's files by arrangement, not by force: they all run as you.

### Turning it off and going back

Nothing here is done for you, and nothing is deleted or downgraded by itself: no run, record, kept commit or branch is removed when the preview is turned off, when LlamaTree is updated, or when you go back to an earlier one. No command below deletes anything.

**Turning the preview off.** Delete `engineering.json` from the data folder, or change it to `{ "preview": false }` (see *Turning it off*, above). No restart is needed. What is refused from then on: starting a run, the suggestion of checks for a repository in the start dialog, and the three command-line options (`--engineering-demo`, `--engineering-replay`, `--engineering-share`), which print that the preview is off and end with exit code 3. Everything else goes on: runs that are there run to their end, their tools answer, and you can decide, take a result, stop a run, write its record and clear up after it. Turning it on again is the same file with `true`.

**Where earlier runs are kept.** Turning the preview off, or going back, leaves all of this where it is:

- **In the data folder**, `engineering/<run id>/`: the run itself (`run.json`, and `run.json.bak`, the copy saved before it), what its checks printed (`artifacts`), your examples (`acceptance/v1`, `v2`, …), and its record once written (`record.md`, `record.json`, and `record.shared.md` and `record.shared.json` if you made a copy to share).
- **In the repository**, under `refs/llamatree/engineering/<run id>/`: every commit the run keeps (results, what was combined, what a check against your branch combined, what was in hand at a budget). These are refs, not branches, so `git branch` doesn't list them, and Git doesn't collect what they hold. To see them:

  ```
  git for-each-ref refs/llamatree/engineering
  git for-each-ref "refs/llamatree/engineering/<run id>"
  git log --oneline -1 <commit>
  ```

- **Beside the repository**: each writer's worktree, on a branch named `team/eng-<run id>-<attempt id>`, until you clear up (**Engineering run** › **Clear up after finished runs…**, which removes only what you tick there). To see them: `git worktree list` and `git branch --list "team/eng-*"`.

**Back up the data folder before going back to an earlier LlamaTree**, and before trying a newer one on runs you care about. Quit LlamaTree first with the version menu's *Quit and stop all sessions*, so nothing is writing there. The folder is the one `LLAMATREE_DATA` names, or else the one given under [Moving or resetting your data](troubleshooting.md#moving-or-resetting-your-data).

Windows (PowerShell):

```powershell
$data = if ($env:LLAMATREE_DATA) { $env:LLAMATREE_DATA } else { "$env:APPDATA\LlamaTree" }
$data
Copy-Item -Recurse -LiteralPath $data -Destination "$data-backup-$(Get-Date -Format yyyyMMdd-HHmmss)"
```

Linux (on macOS the folder is `"$HOME/Library/Application Support/LlamaTree"`):

```sh
data="${LLAMATREE_DATA:-${XDG_CONFIG_HOME:-$HOME/.config}/LlamaTree}"
echo "$data"
cp -a "$data" "$data-backup-$(date +%Y%m%d-%H%M%S)"
```

The kept commits are in the repository, not in the data folder: a copy of the data folder doesn't hold them, and nothing about going back touches them.

**What an earlier LlamaTree does with a newer run.** A run's file says which format it was saved in (`"schemaVersion"` in `run.json`; this LlamaTree writes 4). A LlamaTree that reads only earlier formats doesn't open such a run, doesn't show it and doesn't write over it: the file stays as it is, and [the log](troubleshooting.md#the-log) says "was saved by a newer LlamaTree". The run is shown again by the newer LlamaTree. The same holds for the LlamaTree this work began from, which wrote format 2.

**What this LlamaTree does with an earlier run.** It opens it, and promotes nothing: what the earlier format didn't note reads as unknown, and its passes are marked as given by earlier rules (below). The first time it saves such a run, it first copies the file as it was beside it, as `run.v2.json` or `run.v3.json`, once, and never writes that copy again. From that save on, an earlier LlamaTree no longer opens the run; to have it there as it was, use your backup.

**Going back to where this work began.** The work is on the local branch `feature/engineering-trust`, which isn't merged or pushed. It began from commit `d3d9cbc`, the tip of `feature/engineering-scheduler`. With the data folder backed up and LlamaTree quit:

```
git status --short
git switch feature/engineering-scheduler
```

Look at what `git status` lists first: `git switch` carries uncommitted changes along where it can, and refuses where it would lose them. The branch you left stays as it is, and `git switch feature/engineering-trust` brings you back to it. Then build and run as usual ([Building](building.md)).

**Which rules a result was read under.** What counts as a pass has a version number, which goes up whenever the rules become stricter. This LlamaTree's is 4: 1 is everything from before results said which rules they were read under, 2 the first rules that said so, 3 the rules about where a check's tests took their code from, and 4 the rules under which the tests' own file is never taken for the application they test, a failure read from one of several report files stays a failure, and a TRX report whose totals and results disagree by kind isn't relied on.

- In `run.json`, every go at the checks (`evidence`) and every trying of the starting commit (`preflight`) has a `policyVersion`.
- In `record.json`, `policy.rules` is the rules number of the LlamaTree that wrote the record, `decision.policyVersion` the lowest number among the goes the result rests on, and each of `goes` that passed under earlier rules has `earlierRules`, in words.
- In the window, such a pass reads **Passed, by earlier rules**, and the result then **Checks passed, not verified**.

**When a rule turns out to be wrong.** This is what happens once a LlamaTree with stricter rules, and so a higher number, opens the runs: every pass with a lower number is marked as above, a run still under way has those checks run again, and a run that was over keeps its result with the mark. Nothing is deleted, no record is rewritten, and nothing that was marked is promoted again. This LlamaTree does that for rules number 3. There is no command that marks evidence by hand. You can list what a rules number touched and treat those results as not settled. With `$data` set as above, for rules number 3:

```powershell
Select-String -Path "$data\engineering\*\run.json" -Pattern '"policyVersion": 3' -List | Select-Object -ExpandProperty Path
```

```sh
grep -l '"policyVersion": 3' "$data"/engineering/*/run.json
```

For a record you were sent, look at `policy.rules` and `decision.policyVersion` in its `record.json`. A run that is still open can have **Run the checks again**; a result you already took is yours to check again.

### Testing it yourself

From the top of the repository. The three groups of tests the work was held to:

```
dotnet test tests/LlamaTree.Tests --filter "FullyQualifiedName~EngineeringVerificationTests|FullyQualifiedName~EngineeringCheckTests|FullyQualifiedName~EngineeringGitTests"
dotnet test tests/LlamaTree.Tests --filter "FullyQualifiedName~EngineeringSchedulerTests|FullyQualifiedName~EngineeringDispatchTests|FullyQualifiedName~EngineeringStrandedRunTests|FullyQualifiedName~EngineeringStoreTests"
dotnet test tests/LlamaTree.Tests --filter "FullyQualifiedName~EngineeringToolTests|FullyQualifiedName~EngineeringBoardTests|FullyQualifiedName~RelayTests|FullyQualifiedName~SessionControlTests|FullyQualifiedName~TeamTests|FullyQualifiedName~TokenTotalsTests"
```

All of them, which takes longer: `dotnet test tests/LlamaTree.Tests --logger "console;verbosity=normal"`.

The window's own checks of the start dialog, and the evaluation's reports, are Node tests, and `dotnet test` doesn't run them:

```
node --test tests/web/engineering-checks.test.js
node --test tests/evaluation/reports.test.cjs
```

The evaluation scenarios and their runner are described in [Evaluation tools](evaluation.md#running-them). They are scripted: they show how a run is judged, not how any AI compares with another.

With the preview on, the demonstration and a replay need no AI (both are described above):

```
LlamaTree --engineering-demo
LlamaTree --engineering-demo --dotnet
LlamaTree --engineering-replay <record.json> --repo <folder>
LlamaTree --engineering-replay <record.json> --repo <folder> --run
```

**What its authors have not run.** Engineering runs were written and tested on Windows. Nothing of them was run on Linux or macOS, their Python paths were not run, and nothing in the window (the start dialog, the run's dialog, the Run panel) was tried in a real window.
