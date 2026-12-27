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
- **The checks are "not a pass" though they ended well**: a test command ran no tests, or ran fewer than on the commit the run started from. The row says which. Fix the command or the tests, or accept it with the reason.
- **"Check it against my branch" offers nothing**: the result combined with your branch as it now is fails the run's checks, or the two change the same lines. The reason is beside it. Merge them yourself and check the outcome, or start a run from where your branch is now.
- **Interrupted**: its session was lost, ran past its time, or LlamaTree was closed. Look at its folder if you want what it did, then **Give it out again**.
- **Waiting for the lead's plan** for a long time: the lead's AI didn't call its tools. Say "call engineering_status" in its session. A session started before the preview was turned on doesn't have those tools until it's restarted.

A run can always be stopped from its dialog. Its folders and branches stay until you clear them up (**Engineering run** › **Clear up after finished runs…**), and its record is in the `engineering` folder of LlamaTree's data folder.

## Moving or resetting your data

Everything is in `%APPDATA%\LlamaTree` on Windows, `~/.config/LlamaTree` on Linux and `~/Library/Application Support/LlamaTree` on macOS. Set the `LLAMATREE_DATA` environment variable to use another folder, for example a separate profile for testing. Your agents' conversations are kept by the agents themselves, not by LlamaTree.

## Uninstalling

- **Windows:** Settings › Apps › LlamaTree › Uninstall.
- **Linux:** `sudo apt remove llamatree` or `sudo dnf remove llamatree`; for a `.tar.gz`, delete its folder.
- **macOS:** quit LlamaTree and move it from Applications (or `~/Applications`) to the Trash.

Your sessions and settings stay in the data folder above, in case you come back. Delete it to remove them too.
