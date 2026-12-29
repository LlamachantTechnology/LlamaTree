<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/LlamaTree-Logo.svg">
    <img alt="LlamaTree" src="docs/brand/LlamaTree-Logo-Light.svg" width="460">
  </picture>
</h1>

**[llamatree.dev](https://llamatree.dev)**

Run more than one AI coding agent and you end up juggling terminal windows, missing the one that's waiting on you, and copying answers from one agent to the next. LlamaTree puts them all in one window and lets them work together.

- **Missing the one waiting on you?** Its dot turns pink, and it can chime and notify you too. [Status dots](docs/sessions.md#status-dots)
- **Copying answers between agents?** Sessions ask each other directly, with your OK, even across AIs. [Messages](docs/panels.md#messages-between-sessions)
- **Want a second opinion?** A workflow has one AI write while others review and test it, step by step. [Workflows](docs/teams.md)
- **Not sure what each one changed?** Its Git changes and diffs are right beside it. [Git](docs/git.md)
- **Agents editing the same files?** Start each one in its own worktree on a new branch. [Getting started](docs/getting-started.md)
- **Lost track of a conversation?** Pick old ones back up, and search what your sessions said. [Conversations](docs/sessions.md#each-session-has-its-own-conversation)

LlamaTree is a free, open-source desktop app for Windows, macOS and Linux that runs your AI agents side by side in one window: Claude Code, Codex, Antigravity, Grok, OpenCode, or any command-line program. It shows which session needs you, and gives each one a Visual Studio–style Git Changes / Git Repository view and diff viewer for its worktree. Sessions run on this computer or on your servers.

It runs the agents you already have, unchanged, in real terminals, with your own plans: there's no account and nothing to pay. See [AI agents](docs/agents.md) for what each agent gets. *Formerly Claude Terminals.*

**[Read the guide on llamatree.dev](https://llamatree.dev/docs/)** · [Install](#install) · [Guide in this repository](docs/README.md)

![Sessions grouped by project, with Git Changes for the selected worktree](docs/images/overview.png)

<table>
  <tr>
    <td width="50%"><a href="docs/images/session.png"><img src="docs/images/session.png" alt="An expanded session with its Git Changes"></a><br><sub>Click a tile to work in that session full-size; <code>Shift+Esc</code> goes back.</sub></td>
    <td width="50%"><a href="docs/images/diff.png"><img src="docs/images/diff.png" alt="Side-by-side diff in a document tab"></a><br><sub>VS-style side-by-side diffs open in tabs next to the terminal.</sub></td>
  </tr>
  <tr>
    <td width="50%"><a href="docs/images/rail.png"><img src="docs/images/rail.png" alt="The conversation rail beside a session, with a prompt's preview"></a><br><sub>The ticks beside the terminal are your prompts: hover for a preview, click to read that part of the conversation.</sub></td>
    <td width="50%"><a href="docs/images/panels.png"><img src="docs/images/panels.png" alt="A My tasks panel shown by Claude beside the terminal"></a><br><sub>Panels Claude shows beside the terminal, with ticks, badges and buttons that fill in a prompt for you.</sub></td>
  </tr>
</table>

<sub>Screenshots show a fictional demo project with simulated sessions; regenerate them with <code>tools\screenshots\run.ps1</code>.</sub>

## What it does

- **All your sessions in one window.** Every agent session runs in its own real terminal, shown side by side as live tiles, or up to four at full size, kept together as a view. Status dots show which are working, which are waiting for you and which need an answer. Group them into [projects](docs/sessions.md), and keep them running when the window closes.
- **Sessions on your servers, among your own.** Run a session on a Linux server, or another of your Windows PCs, over SSH and work with it beside your local ones: typing, Git, files and panels all work as they do locally, and it keeps running there when the connection drops. [Sessions on a server](docs/servers.md)
- **Git, Visual Studio style.** Each session's worktree gets Git Changes (stage, commit, Undo Changes, fetch, pull, push), Git Repository (history, outgoing commits), a branch picker and side-by-side diffs that update as the agent edits. **Suggest** writes the commit message. [Git](docs/git.md)
- **Agents that work together.** Sessions can message each other, and an agent can start sessions of its own, drive them and close them, with you deciding what each may do. [Panels and messages](docs/panels.md) · [Helper sessions](docs/helpers.md)
- **Panels from your agents.** An agent can show your task list, an error summary or notes as a tab beside the Git panel, through an MCP server built into the app. [Panels](docs/panels.md)
- **See how full each conversation is.** A context meter on every session's tile, amber at 50% and red at 80%, with one-click Compact. [Context meter](docs/sessions.md#context-meter)
- **Mix your AI agents.** Run different agents side by side, even in the same folder. Each session keeps a conversation of its own and picks it up again when the app restarts. [AI agents](docs/agents.md)
- **Your colours, your plugins.** Light or dark in your accent colour, and plugins that add tabs of their own. [Customize](docs/customize.md)
- **Keeps itself up to date.** Tells you when a new version is out and installs it in a click; your sessions carry on afterwards.

## Install

**Windows** (PowerShell):

```powershell
powershell -c "irm https://github.com/LlamachantTechnology/LlamaTree/releases/latest/download/install.ps1 | iex"
```

**Linux and macOS:**

```sh
curl -fsSL https://github.com/LlamachantTechnology/LlamaTree/releases/latest/download/install.sh | sh
```

Each downloads the latest release, checks that it's ours, and installs it: against the checksums we sign for every release with our code signing certificate, plus the installer's own signature on Windows; on a Mac, by our Developer ID signature and Apple's notarization (and the signed checksums too where OpenSSL is installed). Both scripts are in [tools/install](tools/install) if you'd like to read them first. You can also download the Windows setup, the `.deb`, `.rpm` or `.tar.gz`, or the Mac disk image from the [latest release](https://github.com/LlamachantTechnology/LlamaTree/releases/latest).

You need at least one [supported AI agent](docs/agents.md) (Claude Code, Codex, Antigravity, Grok or OpenCode), installed and signed in, plus Git (2.31 or newer). LlamaTree runs on Windows 10 1809+ and Windows 11 (x64), on macOS 14 Sonoma or later (Apple silicon or Intel) and on 64-bit Linux. See [Getting started](docs/getting-started.md) for the details.

## Documentation

The guide is on **[llamatree.dev/docs](https://llamatree.dev/docs/)**, and the same pages are in [docs/](docs/README.md) here. Changes to LlamaTree update them in the same pull request.

## Building

```powershell
cd web; npm ci; cd ..                                   # once: xterm.js + Monaco
dotnet run --project src\LlamaTree -f net10.0-windows   # the Windows app
dotnet test                                             # tests
```

See [Building LlamaTree](docs/building.md) for macOS and Linux, how it's put together, the installer and releasing.

Contributions are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md) for how to report a bug, where to start and what a pull request needs.

## License

Apache License 2.0, see [LICENSE](LICENSE) and [NOTICE](NOTICE). Copyright 2026 Llamachant Technology Ltd. Versions up to 1.2.0 were released under the MIT License, which still applies to them. The license doesn't grant use of the LlamaTree or Llamachant names or logos (section 6). Bundles [xterm.js](https://github.com/xtermjs/xterm.js) and [Monaco Editor](https://github.com/microsoft/monaco-editor) (both MIT).
