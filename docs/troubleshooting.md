# Troubleshooting

Fixes for the problems people hit most. If yours isn't here, [open an issue](https://github.com/LlamachantTechnology/LlamaTree/issues) or email [support@llamachant.com](mailto:support@llamachant.com).

## "Windows protected your PC"

A new release can trigger SmartScreen until it builds up a reputation. Choose *More info*, check that the publisher is **Llamachant Technology Ltd**, then *Run anyway*. If the publisher is anything else, don't run it.

## "claude" or "codex" isn't found

LlamaTree runs the same commands you'd type in a terminal, so they need to be on your `PATH`. Check by opening a new terminal and running `claude --version` or `codex --version`. If you installed one while LlamaTree was open, restart LlamaTree so it picks up the new `PATH`.

On Linux and macOS, sessions get your login shell's environment (`$SHELL -l -i`, read again after a minute), so anything your shell profile adds to `PATH` is found even when LlamaTree is started from the applications menu or the Dock. Commands run through `/bin/sh`, so write a session's command the way you'd type it in a terminal.

## A blank window on Windows 10

LlamaTree draws its window with the WebView2 runtime. Windows 11 has it built in; on Windows 10, setup offers to download it. If you skipped that, install the [Evergreen WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/) from Microsoft.

## Linux: it won't start from a .tar.gz

The `.deb` and `.rpm` bring their dependencies with them; an unpacked `.tar.gz` needs WebKitGTK 4.1 and libnotify. On Debian or Ubuntu:

```sh
sudo apt install libwebkit2gtk-4.1-0 libnotify4
```

Pasting images or copied files into a terminal uses `wl-paste` (Wayland) or `xclip` (X11), if they're installed.

## A terminal's text is mostly missing

After the PC sleeps, a monitor or graphics driver change, or Remote Desktop, the graphics card can lose the images a terminal draws its characters from, and most letters show blank. The session itself is fine. LlamaTree redraws its terminals when it comes back into view or the PC wakes; if one still looks wrong, right-click it › **Redraw**.

## The pink "needs your answer" dot doesn't show

It shows for every [supported agent](agents.md). For other programs, they need to report it themselves with [OSC 7501](agents.md#other-agents-the-needs-your-answer-dot). Check the palette button › **Status dots** to see each state in your chosen style.

## Can't connect to a server

- **It asks for a password, or fails at once:** LlamaTree signs in with your key or ssh-agent only. Check that `ssh user@server` works from a terminal without a password prompt; [Setting up SSH](servers.md#setting-up-ssh) shows how.
- **It asks for a key's passphrase:** LlamaTree can't type it. Have ssh-agent hold the key (see [Setting up SSH](servers.md#setting-up-ssh)); on Windows the agent is turned off until you start it.
- **Host key not known:** connect once from a terminal and accept the server's key.
- **LlamaTree isn't installed there:** use *Install LlamaTree on &lt;server&gt;…* on the session's menu, or install it by hand (see [Sessions on a server](servers.md#installing-llamatree-on-the-server)).
- **The tile says *Can't reach*:** LlamaTree keeps trying; click the server's name to try now. The sessions are still running there.
- **Sessions end when you disconnect:** the server ends your processes when you log out (systemd's `KillUserProcesses`). Run `loginctl enable-linger` on the server once.

## Only 100 of a server's sessions show

LlamaTree shows at most 100 sessions from each server, so a server can't fill this computer with them. When a server has more, a message says so once each time LlamaTree connects to it. Close sessions you no longer need there.

## The log

When something goes wrong that LlamaTree doesn't show you (a message from a server it couldn't handle, a file from a server it refused, a connection it ended because the other side misbehaved), it notes it in its log. Click the version number at the top right and choose **Open the log folder**. In a window showing a server's sessions, that opens the server's log folder.

The log folder is `logs` in LlamaTree's local data: `%LOCALAPPDATA%\LlamaTree\logs` on Windows, `~/.local/share/LlamaTree/logs` on Linux and `~/Library/Application Support/LlamaTree/logs` on macOS (or `logs` in your `LLAMATREE_DATA` folder). Each process writes its own file: `llamatree-app.log` (the window), `llamatree-host.log` (the session host, which runs the sessions and the connections to servers) and `llamatree-bridge.log` (on a server, the connection to a window elsewhere). On macOS, and on Linux for a copy unpacked from the `.tar.gz`, an update notes in `llamatree-update.log` where it moves the copy you had while the new one takes its place, and why if it couldn't finish. Each line is one entry: the time in UTC, the process, a level (`INFO`, `WARN` or `ERROR`) and what happened. A file is kept to 1 MB, then moved to `.1`, so the log never holds more than about 2 MB per process.

The log never holds what a message said, only what kind it was, its size and which server sent it. Read it before you attach it to an issue or an email to [support@llamachant.com](mailto:support@llamachant.com) all the same: it names your servers and plugins. On macOS and Linux the folder and its files can be read only by you.

## No pull request chip

The chip needs a credential for the remote in Git Credential Manager. Looking up the pull request never opens a sign-in window, so without a stored credential there's simply no chip. Run `git fetch` in that repository from a terminal once, sign in when asked, and the chip appears within a few minutes.

## An engineering run isn't moving

Open the lead session's menu › **Engineering run** › **Manage this run…**. Each task says what it's waiting for.

- **"Waiting for a free session"**: the run, or all the runs of this profile together, have as many sessions at work as they may. It goes on when one hands in.
- **"Ready for a free worker to take"**: the run was started with **Writers take their next task themselves**. If nobody takes it in ten minutes, LlamaTree gives it out.
- **"Its session starts once LlamaTree's window is open"**: that AI's first prompt has to be typed for it, which needs a window. Open one; the session starts by itself.
- **"Waiting for …, which may change the same files"**: two tasks whose write scopes overlap don't run at once.
- **Needs your answer**: a worker asked something. Answer it in the dialog.
- **A worker's tile shows "needs your answer"**: its agent is asking permission to run something. Open its session and answer there.
- **Failed, with "LlamaTree couldn't record what this came to"**: the work was done, and LlamaTree couldn't keep its result (the run's file couldn't be saved, or the plan changed under a check). Nothing was found wrong with the work itself: **Run the checks again**, **Combine again** or **Give it out again**.
- **"LlamaTree can't save this run"** at the top of the dialog: the run's file can't be written (a full disk, a file another program holds, a folder that became read-only). The run stands still and keeps trying; nothing is lost while LlamaTree stays open. Free the disk or the file and it goes on by itself.
- **A review is failed with "The reviewer changed what it was reviewing"**: its folder wasn't as it was given when the review came in, so the review isn't counted. The files are named and the folder is kept. **Give it out again** for a fresh review.
- **The checks are "not a pass" though they ended well**: the row and the lines under it say which of these it is.
  - *No test ran in a check that is there to run tests*, or fewer than the least you set. If the command is a wrapper that printed nothing LlamaTree reads, start the run again with how its tests are known (a report file, or a pattern), or as a **Command** if ending well is all you ask of it.
  - *A report is missing, was there before the step ran, isn't whole, or says more tests than it lists.* The check must write its report anew on every go, at the place you gave. A report committed to the repository doesn't count.
  - *A test that ran on the commit the run started from didn't run.* It is named where tests are known by name. Accept it with the reason if it was meant to go, or have it mended.
  - *A check went on passing with a file broken on purpose*, or says it tested a file outside the copy: it isn't testing the result. Look for a fixed path to your own folder (an editable install, `PYTHONPATH`, a path in a settings file). Under the result, each try with a file broken on purpose has a line of its own (which file, what the checks did, which steps noticed) and its own **Show what they printed**: a second try doesn't take the first one's place.
  - *A check missed the broken file and its output names the folder the run was started in*: it is taken to be testing your folder, not the copy. Look for what leads it back there (an editable install, a virtual environment or `node_modules` reached by a fixed path, an absolute path among the command's arguments). If you know it tests the copy, accept it with the reason.
  - *It "builds the copy it is given, and nothing shows that its tests use what it built"*: with the file broken, the check stopped before any test ran, as a command that builds first does. That shows the build reads the copy and nothing about the tests, so it is graded **unproven** and isn't a pass (see [Limits of the preview](teams.md#engineering-runs-preview)). Make the build a check of its own before the tests, or accept it with the reason.
  - *It "ran as many tests as before, and only how many is known, not which"*, while the work took out a test or an assertion, marked a test to be skipped, or changed which tests are run: the same number can be other tests. Have the check write a TRX or JUnit report so its tests are known by name, or accept it with the reason.
  - *There was nothing to compare with on the commit the run started from*: LlamaTree couldn't try the checks there, couldn't run them to their end (out of time, a tool missing), or couldn't keep what it found (a full disk, a file held by another program). Put that right and **Run the checks again**; they are tried on the starting commit again first.
- **The checks stay at "Working" with nothing to show**: if you named something the checks can't share, another go at checks, in this run or another, may hold it. It goes on when that one ends, and what the checks printed then begins with how long they waited and for what. Stopping the run ends the wait. If no run is at its checks and it still waits, another copy of LlamaTree on this computer holds it; closing that copy frees it.
- **LlamaTree was closed while the checks ran**: nothing is kept of a go that didn't finish. When the run is opened again its checks are run again, and the checks on the starting commit as well if what was kept of them is from an older LlamaTree or from other checks.
- **Start run is greyed out, or the start is refused with "… is a whole number from … to …"**: one of the numbers (how many may write, at once in this run, minutes a task may take, minutes each check may take) isn't a whole number in its range. The line under its box says which and what it holds. Nothing is rounded or moved into the range for you. Start run is also off while the constraints are past what a run takes, and from the moment you press it until LlamaTree answers.
- **The run won't start, with "Say what … is"**: a check looks like it runs tests and LlamaTree can't read how many. Choose **Required tests** and how they are known, or **Command**, in the row under the checks.
- **A check ended well and is shown as failed**: its report lists a test that failed, and that fails the check whatever the command's exit code. The step's line says both ("The command ended with exit code 0, and its report lists a test that failed"). Look at the report, not the exit code. **Have it mended**, or **Accept as it is…** with the reason if that test is known to fail.
- **A task stays at "Handed in, not yet recorded"**: a writer hands in in two steps. Its folder has been frozen as a commit (or is being frozen), and that is its result only once the writer confirms it. Open its session: the writer may be waiting for a permission prompt, or may have stopped before confirming. A writer that doesn't confirm within ten minutes is stopped, nothing is recorded, and the task shows as interrupted with the frozen commit and the folder kept: **Give it out again**. A confirmation sent after that time is refused (`confirm_late`). A writer told to **hand in again** (`capture_uncertain`) had a hand-in whose folder LlamaTree couldn't be sure it read during the call, usually because LlamaTree was closed just then: it goes back to work on the task with a fresh time limit, and hands in afresh.
- **A decision was refused, with "isn't as it was when you decided"**: what you clicked on had changed before the click arrived (the result was mended, or the checks or the review were done again). Nothing was changed. The dialog now shows the run as it is: decide on that. A reason typed for the earlier failure isn't carried over, so write it again if it still applies.
- **No command is offered to take the result**, with **Nothing is offered to take now**: the result is being checked against your branch; or the last such check came to nothing; or what it came to couldn't be saved (the reason given names the disk or the file); or the last check found there is nothing to take as it is (your branch already holds the result, the two change the same lines, or the combination doesn't pass); or your branch has moved, or couldn't be read (Git didn't answer within a minute, or a look at it was still waiting behind another when its minute ran out), since the last check was saved; or the run is held. A command shown before was for your branch as it was then, so it is withdrawn. Put right what the reason names, then **Check it against my branch as it is now**.
- **A check against your branch is shown as "An earlier look", with no command**: it isn't the latest one, or LlamaTree was restarted and hasn't seen since that your branch is still where that check found it, or your branch has moved from there. **Check it against my branch as it is now** for what to take.
- **Stop, Pause or Carry on answers that the run is over** (`run_over`), or that it is another run (`wrong_run`): the run the dialog was showing finished, or was replaced, before your click arrived. Nothing was changed. Close the dialog and open it again for the run as it is.
- **"Budget reached"** at the top of the dialog: the run used the tokens or the minutes you gave it. No new work is given out; what was in hand was stopped and kept as commits, and nothing was deleted. Type the budget as it is to be for the whole run (it is held against everything counted since the run began) and press **Raise the budget and carry on**, accept what there is, or stop the run. See [A budget](teams.md#engineering-runs-preview). If raising is refused: the numbers must be more than what is used already (`budget_not_raised`), what was in hand may still be being stopped and kept, which takes a moment (`budget_keeping`), or the budget was raised or reached again since the dialog showed it (`stale_budget`).
- **A review is "Required guard missing"**: its reviewer's session wasn't seen to have been started so that it can't change files. Either its AI can't be held to that (Antigravity, Grok, OpenCode, or a Claude or Codex command that picks its own tools or sandbox), or the command the session was started with hasn't been read yet or couldn't be read, or you restarted the reviewer's session with a command that doesn't carry the guard before it handed its review in (restarting it again with the guard doesn't give it back). A review that found nothing that way isn't counted as clean, and the result isn't verified. Choose Claude or Codex as the reviewer of the next run, or **Accept as it is…** with a reason. See [How sessions are used](teams.md#how-sessions-are-used).
- **"Where a failure comes from" says "Nobody blamed"**: the search didn't settle which tasks a failure comes from (the same files didn't fail the same way twice, the search stopped before it was through, or nothing was searched, with why). The result is mended as a whole, as it would be without the search.
- **A review of what would land is "in and not counted yet"**: LlamaTree hasn't read your branch since the review came in, or couldn't. Close the run's dialog and open it again. If it then says the review no longer counts, your branch moved: **Check it against my branch as it is now**, then **Review combined result** again.
- **A run is "Held"**: LlamaTree read the run when it started and couldn't save that it had opened it again (a full disk, a file another program holds, a folder that became read-only). The run is shown as it was kept; nothing is given out, taken, decided or offered. Nothing of it was changed or lost. Put right what the message names and press **Try again** in the run's dialog; LlamaTree also tries by itself every half minute.
- **A run is missing after going back to an older LlamaTree**: a run saved by a newer LlamaTree isn't opened by an older one, and isn't shown. It is kept as it is, and [the log](#the-log) says "was saved by a newer LlamaTree". Open it with the newer LlamaTree again.
- **"Check it against my branch" offers nothing**: the result combined with your branch as it now is fails the run's checks, lost a test that your branch or the result had, or the two change the same lines; or your branch kept moving while it was checked. The reason is beside it, and the run's own result is as it was. Merge them yourself and check the outcome, try again when the branch is still, or start a run from where your branch is now.
- **Interrupted**: its session was lost, ran past its time (the minutes a task may take, chosen when the run was started), or LlamaTree was closed. Look at its folder if you want what it did, then **Give it out again**.
- **Waiting for the lead's plan** for a long time: the lead's AI didn't call its tools. Say "call engineering_status" in its session. A session started before the preview was turned on doesn't have those tools until it's restarted.

A run can always be stopped from its dialog. Its folders and branches stay until you clear them up (**Engineering run** › **Clear up after finished runs…**), and its record is in the `engineering` folder of LlamaTree's data folder.

## An engineering run refuses something

A refusal is a code and a sentence saying why. An AI's tool gets both, as `code: sentence`; the window shows the sentence. A refusal changes nothing. These are the ones you or the lead's AI are most likely to meet:

| Code | It means | What to do |
|---|---|---|
| `not_in_run` | The session isn't in an engineering run, so the run's tools have nothing to answer with. | Start a run from the session's menu. |
| `run_over` | The run is over. Its lead can still read it and ask for a review of what would land; nothing else about it changes. | Start another run for more work. |
| `wrong_run` | The call or the click names another run than the one the session is in. | Open the dialog again; an AI calls `engineering_status`. |
| `not_lead`, `not_worker` | Only the lead plans and asks for a review of what would land; only a worker takes and hands in tasks. | Nothing: the tool isn't that session's. |
| `stale_plan` | The plan was made for an earlier revision of the run than the one it is at. | The lead reads where the run stands, then plans from there. |
| `replan_limit` | The plan has been changed as often as the run allows; the sentence says how often. | Finish with the plan as it is, or start another run. |
| `invalid_plan` | The plan can't run as it is, or isn't in the shape the tool describes; the sentence says what. | The lead sends a plan that puts that right. |
| `stale_decision`, `unbound_decision` | What you decided on changed before your click arrived, or the decision didn't say what it was made on. | Look at the task as it is shown now, and decide on that. |
| `nothing_to_accept`, `nothing_to_fix` | There is no failed check or finding to accept, or nothing to mend now. | Nothing: wait for the checks and reviews under way. |
| `budget_reached` | The run is at its budget, so no new work is given out, a review of what would land included. | Raise the budget, accept what there is, or stop the run. |
| `stale_budget` | The budget was raised, or reached again, since the dialog showed it. | Look at it as it is now. |
| `budget_keeping` | What was in hand at the budget is still being stopped and kept. | Raise the budget again in a moment. |
| `budget_not_raised` | With those numbers the run would still be at its budget. | Give more than is used already, or leave the box empty for none. |
| `budget_not_reached` | The run isn't stopped at its budget, so there is nothing to raise. | Nothing. |
| `nothing_combined` | A review of what would land has nothing to read: the result hasn't been checked against your branch, your branch hadn't moved, or the combination didn't pass. | **Check it against my branch as it is now** first. |
| `no_reviewer` | The run has nobody who reviews. | Take the result as it is, checked and not reviewed; start the next run with a reviewer. |
| `already_asked` | A review of this combined result is asked for, in, or counted already. | Open the run's dialog for where it stands. |
| `stale_landing` | The check against your branch that was named isn't in the run, or the result changed meanwhile. | Check it against your branch again. |
| `no_result` | The run has no result to take yet. | Wait for the run to finish. |
| `kept_apart` | A request or a message between two sessions that the run keeps apart until the reviews are in. | The reviewer says it in its review, or asks you with `engineering_question`. |
| `circular_wait`, `too_many` | A request would leave two tasks waiting on each other, or the task has five requests waiting already. | Wait for one to be settled, or take one back. |
| `stale_request`, `already_resolved` | An answer came after the task, the plan or the run changed, or the request was answered already. | Nothing: a request is answered once, for the task as it was. |
| `confirm_late`, `capture_uncertain` | A writer's hand-in wasn't confirmed in time, or couldn't be relied on. | See "Handed in, not yet recorded", above. |
| `not_saved` | LlamaTree couldn't keep the change (a full disk, a file held by another program), so it wasn't made. | Put right what the sentence names, and do it again. |

## Moving or resetting your data

Everything is in `%APPDATA%\LlamaTree` on Windows, `~/.config/LlamaTree` on Linux and `~/Library/Application Support/LlamaTree` on macOS. Set the `LLAMATREE_DATA` environment variable to use another folder, for example a separate profile for testing. Your agents' conversations are kept by the agents themselves, not by LlamaTree.

## Uninstalling

- **Windows:** Settings › Apps › LlamaTree › Uninstall.
- **Linux:** `sudo apt remove llamatree` or `sudo dnf remove llamatree`; for a `.tar.gz`, delete its folder.
- **macOS:** quit LlamaTree and move it from Applications (or `~/Applications`) to the Trash.

Your sessions and settings stay in the data folder above, in case you come back. Delete it to remove them too.

## Stopping and recovering an engineering workflow

| Symptom | Recovery |
| --- | --- |
| GitHub data is missing or credentials fail | Pause the watch, revoke any grant and turn off GitHub pull requests for the project. Keep its history. Check the account before resuming. |
| Publication not confirmed | Stop further dispatch. Inspect the operation and actual remote state with the owner. Use read-back when safe. Avoid a second send, rewriting a branch or deleting public replies. |
| Launch refused or old approval | Check the local profile, fixture and driver versions. Refresh and approve the exact launch again. Reopen if another window changed the scenario. |
| Application driver or cleanup fails | Disable application tests and stop owned work. Reconcile pending invocations after restart. Leave an unknown listener or reused process ID alone. A required unavailable case stays unresolved. |
| A result appears incorrect | Suspend publication and any affected Verified claim. Preserve original evidence and require a fresh decision against the corrected policy. |
| Persistence or rollback problem | Stop writes. Keep current and backup files separately. Use a clean profile for an older executable and test restoration on a copy. Never give an older writer the only copy of newer state. |

For a complete rollback, stop the workflows first, clear the two project options, then turn the engineering preview off. Confirm any already dispatched action separately. Disabling a feature cannot undo an external write.
