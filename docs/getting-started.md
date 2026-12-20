# Getting started

LlamaTree is a desktop app that runs your AI agents side by side, shows which one needs you, and gives each one a Git panel. This page gets you from nothing to three sessions in a few minutes.

## What you need

- **Windows 10 (1809 or later) or Windows 11**, x64; or a **64-bit Linux desktop** (x86-64, Intel or AMD).
- At least one [supported AI agent](agents.md) (Claude Code, Codex, Antigravity, Grok or OpenCode), installed and signed in, on your `PATH`. Check by running it in a terminal: `claude`, `codex`, `agy`, `grok` or `opencode`.
- **Git**, 2.31 or newer (see [why](git.md#repositories-that-can-run-programs)).
- On Windows, the **WebView2 runtime**, which setup takes care of (see [Windows](#windows)).

LlamaTree uses your own agents, with your own plans. There's no LlamaTree account.

To build LlamaTree yourself you also need the .NET 10 or 11 SDK and Node.js; see [Building](building.md).

## Install

### Windows

Run this in PowerShell:

```powershell
powershell -c "irm https://github.com/LlamachantTechnology/LlamaTree/releases/latest/download/install.ps1 | iex"
```

It downloads the latest installer, checks that it's ours (it must match the release's checksums signed with our code signing certificate, and carry our own signature, *Llamachant Technology Ltd*), and installs it silently for your account. No administrator rights are needed. When it's done, it opens LlamaTree (not from an administrator window, so the app doesn't run as administrator; then start it from the Start menu). To install without opening it, for example in a script, set `LLAMATREE_NO_LAUNCH=1` first:

```powershell
$env:LLAMATREE_NO_LAUNCH = '1'; irm https://github.com/LlamachantTechnology/LlamaTree/releases/latest/download/install.ps1 | iex
```

The script is in [tools/install](https://github.com/LlamachantTechnology/LlamaTree/tree/main/tools/install) if you'd like to read it first.

Or download `LlamaTree-Setup-<version>.exe` from the [latest release](https://github.com/LlamachantTechnology/LlamaTree/releases/latest) and run it. It also installs for your account only, and later versions install themselves from inside the app (see [Updates](#updates)).

Releases are signed by **Llamachant Technology Ltd**. If SmartScreen still warns about a new release ("Windows protected your PC"), check that the publisher is Llamachant Technology Ltd, then choose *More info › Run anyway*.

LlamaTree needs the WebView2 runtime. It's built into Windows 11, and setup offers to download it on Windows 10 if it's missing.

### Linux

```sh
curl -fsSL https://github.com/LlamachantTechnology/LlamaTree/releases/latest/download/install.sh | sh
```

It downloads the latest release and checks that it's ours: it must match the release's checksums, signed with our code signing certificate, which the script checks with `openssl` (installed on most systems; without it the script stops and says so). When there's apt, dnf or zypper and you can use sudo, it installs the `.deb` or `.rpm` (it asks for your password), so WebKitGTK and libnotify come with it. Otherwise it unpacks the `.tar.gz` into `~/.local/share/LlamaTree`, with a `llamatree` command in `~/.local/bin` and a menu entry, for your account only. To choose that anyway, set `LLAMATREE_INSTALL=tar`:

```sh
curl -fsSL https://github.com/LlamachantTechnology/LlamaTree/releases/latest/download/install.sh | LLAMATREE_INSTALL=tar sh
```

When it's done, it opens LlamaTree, if you're at a desktop. Over SSH, without a display, or when it's run as root, it says how to start it instead. To install without opening it, set `LLAMATREE_NO_LAUNCH=1`:

```sh
curl -fsSL https://github.com/LlamachantTechnology/LlamaTree/releases/latest/download/install.sh | LLAMATREE_NO_LAUNCH=1 sh
```

The script is in [tools/install](https://github.com/LlamachantTechnology/LlamaTree/tree/main/tools/install) if you'd like to read it first.

To install by hand, download the package for your distribution from the [latest release](https://github.com/LlamachantTechnology/LlamaTree/releases/latest). The package manager installs what it needs with it; nothing else is needed (no .NET, no Node.js).

| Distribution | Package | Install |
|---|---|---|
| Ubuntu, Debian, Mint, Pop!_OS… | `llamatree_<version>_amd64.deb` | Open it in your software centre, or `sudo apt install ./llamatree_<version>_amd64.deb` |
| Fedora, openSUSE, RHEL… | `llamatree-<version>-1.x86_64.rpm` | `sudo dnf install ./llamatree-<version>-1.x86_64.rpm` (openSUSE: `sudo zypper install …`) |
| Anything else | `LlamaTree-<version>-linux-x64.tar.gz` | Install WebKitGTK 4.1 and libnotify, unpack it anywhere and run `LlamaTree` |

Then start **LlamaTree** from your applications menu, or run `llamatree`. It's 64-bit Intel/AMD (x86-64) only for now.

To uninstall, see [Uninstalling](troubleshooting.md#uninstalling).

### macOS

In Terminal:

```sh
curl -fsSL https://github.com/LlamachantTechnology/LlamaTree/releases/latest/download/install.sh | sh
```

It downloads the disk image for your Mac (Apple silicon or Intel), checks that the image and the app in it are signed by our Developer ID (*Llamachant Technology Ltd*) and notarized by Apple, installs **LlamaTree** in Applications (or `~/Applications` if you can't write to Applications), and opens it. `LLAMATREE_NO_LAUNCH=1` installs without opening it, as on Linux.

Or download `LlamaTree-<version>-macos-arm64.dmg` (Apple silicon: M1 and later) or `LlamaTree-<version>-macos-x64.dmg` (Intel) from the [latest release](https://github.com/LlamachantTechnology/LlamaTree/releases/latest), open it, and drag **LlamaTree** to Applications. It needs macOS 14 (Sonoma) or later.

On a Mac, <kbd>⌘</kbd> does what <kbd>Ctrl</kbd> does on Windows. The first time a session works in a folder macOS protects (Documents, Desktop, Downloads), or runs something that controls another app, macOS asks whether LlamaTree may: your sessions' commands ask as LlamaTree, as they would as Terminal.

To run it from source instead, you need the [.NET 10 or 11 SDK](https://dotnet.microsoft.com/download) and Node.js:

```sh
git clone https://github.com/LlamachantTechnology/LlamaTree && cd LlamaTree
(cd web && npm ci) && dotnet run --project src/LlamaTree
```

## Your first sessions

1. Press <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>N</kbd>, or click **New Session**.
2. Pick where it runs (*Computer*: this one, or a [server](servers.md)) and the folder of a project. The command is `claude` by default; change it to `codex` for Codex, or to anything else (a shell, a dev server). The ▾ beside the box (or <kbd>Alt</kbd>+<kbd>Down</kbd>) lists each AI agent's command, then the shells: `cmd` (Command Prompt) on Windows, `zsh` on macOS and Linux, and `bash` on all of them (all three for a session on a server). Any other shell, such as `pwsh`, can be typed in.
3. Choose **New conversation**, or resume one of your saved conversations.
4. Optionally, put the session in a **project** so it's grouped with related sessions.
5. **Workflow** stays on *None: one AI* for an ordinary session. Pick a [workflow](teams.md) to open it with collaborators: other AIs that review the change, write its tests or share the work. You can also start one later, from the session's menu.

Add two or three more. To give each task its own branch, use the **+** at the end of a project's tabs › *In a new worktree…*: LlamaTree creates the worktree on a new branch and starts a session in it.

> [!TIP]
> Try one session per worktree. Each agent works on its own branch, the Git panel shows exactly what each one changed, and the Project view lines them all up.

## Finding your way around

![The LlamaTree window with sessions as tiles and Git Changes on the right](images/overview.png)

- **Projects row** (top): tick projects on and off. Hidden sessions keep running.
- **Session tabs**: one per session, grouped by project. Click one, or press <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd>, to open it full size. Click it again, or press <kbd>Shift</kbd>+<kbd>Esc</kbd>, to go back to the tiles.
- **Tiles**: every visible session, live. The dot by each name is its status: blue while working, **pink when it needs your answer**, orange when it finished while you weren't watching, green when idle.
- **Side panel** (right): Git Changes and Git Repository for the selected session, plus any panels its agent shows you. <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>G</kbd> toggles it.
- **Palette button** (top right): theme, accent colour, status dot style, plugins and permissions.
- **Version chip** (top right): check for updates, tips and offers, and what closing the window does. When an update is out, an **Update** button appears in the title bar.

Plain <kbd>Esc</kbd> always goes to the terminal, because Claude Code uses it to interrupt.

## Updates

A few seconds after starting, and every 15 minutes, LlamaTree checks the latest GitHub release (an anonymous request; nothing about you or your sessions is sent). When there's a newer version, an **Update to x.y.z** button appears in the title bar, showing what's new.

*Update and restart* downloads the new version, checks it against the checksum signed for the release with our code signing certificate and, on Windows and macOS, checks that the download itself is signed by Llamachant Technology Ltd (the installer's own signature on Windows; our Developer ID and Apple's notarization on a Mac). It won't install a file that fails either. Then it closes the app, installs it and reopens it. Running sessions carry on in the conversations they were in.

- **Windows:** the installer runs silently.
- **Linux, from a package:** the `.deb` or `.rpm` you installed from is downloaded and checked the same way, then installed with apt, dnf or zypper behind your desktop's administrator password prompt. A cancelled prompt leaves things as they were.
- **Linux, from a `.tar.gz`:** the new version is unpacked beside the folder LlamaTree is in (one you own), and takes its place once the app has closed. Your folder is treated as the Mac app is, below: put back if the new one can't go in, left alone if LlamaTree hasn't closed within two minutes, and otherwise kept in a hidden `.llamatree-update-…` folder beside where it was, from where starting it moves it back.
- **macOS:** the new LlamaTree.app is copied beside the one in Applications, and takes its place once the app has closed. The one you had is only deleted once the new one is in its place: if the new one can't go in, yours is put back, and if LlamaTree hasn't closed within two minutes nothing is changed. Should even putting it back fail, or something else turn up where the app was while the two change places, yours is kept in a hidden `.llamatree-update-…` folder beside where it was, `llamatree-update.log` in [the log folder](troubleshooting.md#the-log) says where, and opening it there moves it back. A copy in a folder you can't change (installed by another user, or opened straight from the disk image) links the release instead. Copies of 1.4.1 and earlier don't have this yet: update those once by hand, from the release's disk image or the install command.

The version is shown at the top right and in the window title. Click it for *Check for updates*, and untick *Check for updates automatically* to turn the automatic check off. *Count me among the users*, in the same menu, is the answer you gave to *May we count you?* (see [Counting users](privacy.md#counting-users)).

## Next

- [Sessions and projects](sessions.md): status dots, conversations and the Project view.
- [Git and diffs](git.md): reviewing and committing what your agents changed.
- [Panels and messages](panels.md): letting agents show you things and talk to each other.
- [Helper sessions](helpers.md): agents that hand work to agents of their own.
- [Sessions on a server](servers.md): agents on another machine, over SSH, beside your local ones.
- [Keyboard shortcuts](shortcuts.md).
