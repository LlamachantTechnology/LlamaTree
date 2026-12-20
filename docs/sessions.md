# Sessions and projects

A session is one agent (or any command) running in its own real terminal, in a folder you choose. Projects group sessions, and the Project view lines up every worktree of a repository.

## Working with sessions

Click a session's tile, or its tab (in the list down the left, or across the top in that layout), to work in it full-size; click its tab again, or press <kbd>Shift</kbd>+<kbd>Esc</kbd>, to go back to all sessions. **New session** (<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>N</kbd>) starts a new conversation, optionally one session per worktree, or resumes an existing one. It can open with a [workflow](teams.md): other AIs that review or share the work, step by step. Its folder starts as the last one you added a session in for the project chosen (else the folder of that project's newest session), and changes with the project until you type or browse to another. [Keyboard shortcuts](shortcuts.md) lists the rest.

![An expanded session with its Git Changes](images/session.png)

- **Close a session** with the × on its tab, or middle-click the tab. After you confirm, the session is removed and its process stopped. The folder isn't touched.
- **Quitting closes it too.** When an agent quits on its own (`/exit` or `/quit` in Claude, say), or you type `exit` in a plain shell (`cmd`, `pwsh`, `bash`, `zsh`…), its session closes as if you'd closed its tab, and a message says so. Its conversation is kept: resume it from **New session** › *Resume existing conversation*. **Undo** in the message brings the session back where it was for a few seconds, starting it again in the same conversation. Ending it with <kbd>Ctrl</kbd>+<kbd>C</kbd> or <kbd>Ctrl</kbd>+<kbd>D</kbd> (twice, in Claude) leaves it open instead, ready to start again with <kbd>Enter</kbd>. It closes only for a quit you made, at the keyboard: not when another session's agent made it quit by sending it a prompt, and never while it's borrowed by one (see [Helper sessions](helpers.md)). A session closes only when its program ends cleanly (exit code 0): one that crashed, or one you stopped or restarted, stays, and so does any other command (a dev server, a script), with what it printed, ready to run again with <kbd>Enter</kbd>. Signing out or restarting the computer ends the programs too: sessions closed that way come back with LlamaTree. To keep sessions open when they quit, untick *Close a session when its agent or shell quits* in the version menu (top right).
- **Reorder tabs** by dragging session, project or diff tabs, or right-click › *Move left/right*. No project stays last.
- **Each session keeps its number.** A new session takes the lowest of <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd> that's free, shown on its tab, and keeps it until it's closed: closing, reordering, pinning or hiding other sessions never moves it, and a closed session's number goes to the next new one. <kbd>Ctrl</kbd>+number opens that session wherever it is, showing its project if it was hidden. Right-click a session › *Shortcut ▸* to give it another number (the session that had it gets this one's in exchange) or *None*. Past nine sessions, a new one has none until you give it one. Sessions from before LlamaTree had this keep the numbers they had.
- **Pin a session** you come back to all day: right-click › *Pin to the start of this project*. Pinned sessions come first in their project's group, with a small pin on the tab, and stay pinned when LlamaTree restarts. Right-click › *Unpin* puts it back among the others. Dragging does both too: drop a tab among the pinned ones to pin it there, or drag a pinned tab in among the others to unpin it.

## Side by side

Work in up to four sessions at once, each a full working terminal rather than a scaled-down tile.

![Two sessions side by side, one showing a diff in its pane](images/side-by-side.png)

- **Add a session** by <kbd>Ctrl</kbd>+clicking its tab or tile. With a session open, it goes beside that one; on the tiles, beside the current one (the tile with the accent border). <kbd>Ctrl</kbd>+click again, or the × in its header, takes it out. It keeps running either way.
- **Pick several at once** with right-click › *Side by side…*, and tick the ones you want.
- **Views:** sessions side by side stay together as a view, with a tab at the head of the session tabs (the top of the list down the left, or the first tabs across the top). It shows the view's shape as its icon, its name and each of its sessions' status dots, and a pink edge when one of them needs your answer. Down the left, the ▾ beside a view lists its sessions beneath it; each view remembers whether it's open. Until you have a view, the top of the list says how to make one: <kbd>Ctrl</kbd>+click sessions, or click the hint to pick them (its × puts it away). Across the top, the views stay at the start of the row while the session tabs scroll, a view with no name of its own says how many sessions it has, and past three views the rest are in **Views ▾** (the one showing always keeps its tab). Click a session's tab to work in it on its own, then click the view's tab to come back to the view as you left it; click the view's tab again to go to all sessions. Views are kept when LlamaTree restarts. Hiding a project takes its sessions out of the view showing for the time being; showing it again brings them back, unless you've opened something else meanwhile.
- **Several views:** with one session open on its own (or on the tiles), <kbd>Ctrl</kbd>+click another to start a new view; your other views stay as they are. While a view is showing, <kbd>Ctrl</kbd>+click adds sessions to that view or takes them out. Each view keeps its own sessions, shape, divider sizes and the session with the keyboard, so you can have two sessions in one and four in another. A session can be in more than one view; it works at the size of whichever is showing. <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>1</kbd>…<kbd>9</kbd> opens a view by its place in the list, and dragging the views' tabs reorders them.
- **A view's right-click menu** has *Arrange*, *Change sessions…*, *Rename…* (a view is named after its sessions until you name it), *Save as a new view* (to change a copy and keep the original), *New view…* and *Close view*. A session's right-click menu has *Add to view ▸*, listing the views it isn't in (a full one greyed) and *New view with this session…*. The × on a view's tab closes the view; its sessions keep running. Taking out sessions until one is left closes it too.
- **Arrangement:** right-click a session's header, or a view's tab (showing or not), › *Arrange ▸* to pick the shape: side by side or one above the other for two; in a row, in a column, two over one, one over two, one beside two or two beside one for three; two by two, in a row or in a column for four. Shapes too cramped for the window aren't offered, and when a view's shape doesn't fit the window any more it takes the next one that does. Each view remembers its own shape, and a new view starts with the one you last picked for that number of sessions. Until you pick one, three go in a row (two over one when that's too narrow) and four make a grid.
- **Which one you're typing in:** each open terminal has a strip under it, where you type, with its name, project and branch in the session's colour; side by side, the one with the keyboard says *typing here*, has a border in its colour, and the others are dimmed (less under the pointer). When the keyboard moves to another session (a click, <kbd>Ctrl</kbd>+<kbd>Tab</kbd>, a tab), its name shows in it for a moment. The terminal's cursor is in the session's colour too, unless the theme has a cursor colour of its own. The palette button › *Which terminal you're typing in* turns the strip, the dimming and the name off or on.
- **A session's colour** is its project's until you give it one: right-click it › *Colour ▸*, or pick one of your own in *Rename / edit command…*. A colour of its own also puts a stripe in it on the session's tab, its row down the left and its line in a view, so you can find it before you open it. Two sessions of the same project side by side are easiest to tell apart with colours of their own. A session that needs your answer is never only a colour: its pane's pink ring is thicker and pulses, and its strip says *needs your answer*, so a session coloured pink doesn't look like one that's asking.
- **Text size:** side by side has its own, for panes that are hard to read at the size you like for one session. <kbd>Ctrl</kbd>+<kbd>=</kbd> and <kbd>Ctrl</kbd>+<kbd>-</kbd> while sessions are side by side change only it, as does right-click a header or the view's tab › *Text size ▸*; <kbd>Ctrl</kbd>+<kbd>0</kbd> (or *Same as on its own*) makes it match again. A session filling the area, or open on its own, keeps the usual size. Both sizes can be set under the palette button › [*Terminal text*](customize.md#terminal-text), with the font and line spacing.
- **Move a session to another place** by dragging its header onto another session: the two swap.
- **Resize** by dragging the dividers between sessions; double-click one to even them up. Each view remembers its sizes for each shape.
- **Each session works at its own pane's size.** Its agent is told the pane's width, so it lays out its output to fit. A pane is never narrower than about 40 columns; when another wouldn't fit, LlamaTree says so.
- **The session with the keyboard** has the accent-coloured border. The Git panel, the tabs and the session picker follow it. Click into another terminal, click its header or tab, or press <kbd>Ctrl</kbd>+<kbd>Tab</kbd> or <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+arrow keys to move between them.
- **Diffs and the Conversation tab** open in their own session's pane, beneath its header, and the other sessions carry on beside them. A diff in a narrow pane is shown inline. <kbd>Shift</kbd>+<kbd>Esc</kbd> from the diff, or clicking the session's tab, brings its terminal back. While you're typing in another pane, <kbd>Ctrl</kbd>+<kbd>W</kbd> and <kbd>Shift</kbd>+<kbd>Esc</kbd> belong to that terminal.
- **Fill the area with one** for a moment with the ⛶ button in its header, or a double-click on the header; do it again to go back.
- A plain click on a session's tab, <kbd>Ctrl</kbd>+number or <kbd>Shift</kbd>+<kbd>Esc</kbd> works as usual: the first two open one session on its own, the last goes back to all sessions.

Putting a tab beside the terminal is only offered while one session is open on its own. The terminal beside a tab is never narrower than about 40 columns either: the agent lays out its replies for the width it has, and they stay that narrow in the history after the terminal widens again, so the divider stops there.

## Status dots

Every session's tab and tile carries a dot. Each state has its own colour, shape and motion, so you can tell them apart at a glance:

| State | Means |
|---|---|
| **Working** (blue) | The agent is busy. Its name shimmers on the tab too. |
| **Needs your answer** (pink) | The agent is asking for a permission, a question, a plan to approve or whether to trust the folder, and can't carry on until you answer. It goes back to normal once you have. |
| **Waiting for you** (orange) | The session finished working while you weren't watching it (or rang the bell). |
| **Idle** (green) | Done, and you've seen it. The dot has a slowly breathing glow, and when a session finishes while you watch it, the dot pops in with one ring. |
| **Not running** (grey ring) | The process has stopped. The hollow ring stays still. |

How working, waiting and asking move is up to you: the palette button › **Status dots** shows four styles side by side, each moving, and previews the one you click on the whole app.

| Style | Working | Waiting for you | Needs your answer |
|---|---|---|---|
| **Glow** (default) | three dots bounce in turn | the dot beats and glows | the dot hops, landing with a small ring, and glows as it leaps |
| **Classic** | a comet spins round a breathing core | a dot in a ring, sending out a ping | the dot hops, and the session's tab lights up with a pink outline |
| **Calm** | a ring with a gap turns slowly | a dot in a ring, fading gently | a pink diamond that slowly swells |
| **Signal** | a ring fills round a small core | a square light blinking | a dot in a ring that shakes |

A theme can come with status dots of its own (see [Themes and plugins](customize.md#status-dots-of-its-own)). While it's on, they're one more card, first in **Status dots**, and they're used until you pick another style. That choice holds for that theme only: your own style comes back with every other theme, and picking the theme's card again brings its dots back.

With your OS's animation effects turned off, the dots stay still, and in every style their shapes still tell the states apart.

## Each session has its own conversation

A new Claude session's command is just `claude` (plus any options you add). LlamaTree gives it a conversation id of its own and starts it with `--session-id <id>`, then with `--resume <id>` once something is saved, so restarting the app or the session always reopens the same conversation, even with several sessions in one folder.

- When you `/clear` or `/resume` inside Claude, LlamaTree follows it to the new conversation once Claude has saved it. A `claude -p` run from inside the session (by a hook or script, say) is never taken for it, even when it saves a conversation in the same folder.
- Hover a session's tab, or the name on its tile, for its conversation's title, when it started and when it was last used (or that it's a new one, with nothing in it yet). *Edit session* shows the id.
- Commands with their own `--resume`, `--session-id` or `--fork-session` are left alone.
- **Older sessions:** a session made with `claude --continue` (the previous default) starts on the folder's latest conversation once, then keeps that one. A plain `claude` session saved before 1.1.0 never told the app which conversation it was in, so it gets a new one of its own, and the app says once which sessions those are; *Resume a different conversation…* takes one back to an earlier conversation.

Codex, Antigravity, Grok and OpenCode sessions work the same way, with a few differences: see [Codex](agents.md#codex), [Antigravity](agents.md#antigravity), [Grok](agents.md#grok) and [OpenCode](agents.md#opencode).

### Resuming a conversation

In **New session**, or a session's ⋯ menu › *Resume a different conversation…*, pick any saved conversation from the list. That makes it the session's conversation; *New conversation* gives the session a fresh one instead. The list reads Claude Code's saved conversations from `~/.claude/projects`, and Codex conversations, tagged *Codex*. Conversations used in the last few minutes are tagged *active now*: close them in any other terminal first.

Type in the box above the list to narrow it: by title, folder, branch, or what was said. From two characters on, the conversations themselves are searched too, for a prompt you sent or an answer the agent gave that has the text as you typed it (in any case); what a tool read or printed isn't searched. A conversation found that way shows the words around the first place it's said, in place of its prompt. The search reads the agents' own files each time (nothing is indexed or kept), so over a few gigabytes of conversations it can take some seconds the first time. It covers the conversations in the list (the 300 latest, or a folder's 100 latest) of Claude, Codex, Antigravity and Grok; OpenCode's are found by title only.

![Resuming a saved Claude Code conversation](images/resume.png)

### Finding what was said

The **Find in conversations** box, in the top bar beside the version (<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F</kbd>), searches the conversations your sessions are in. Nothing shows until you type: from two characters on, the places found drop down under the box, session by session: each prompt you sent and each answer the agent gave that has the text (in any case), with the words around it. Under each session's name is its project and the title of the conversation it's in (*Project / Conversation title*). The session you're on comes first, and results come in as each session is searched.

Click a place (or go down to it with <kbd>↓</kbd> and press <kbd>Enter</kbd>) to open that session's Conversation tab there; a stopped session's conversation is searched and opened too. <kbd>Esc</kbd> or a click elsewhere closes the list, and clicking back in the box brings it back. Press <kbd>Enter</kbd> in the box to search again once the conversations have moved on.

It searches what was said, not what a tool read or printed, in the sessions of the projects you have shown, for the agents whose conversations LlamaTree reads (Claude, Codex, Antigravity, Grok and OpenCode). Up to 50 places are listed for a session.

### Moving a session's folder

Change the **Folder** in *Edit session* (or *Browse…* to the folder to move it into) to move the folder itself on disk, and the session with it. A worktree is moved with `git worktree move`, so its repository keeps track of it; a repository's main folder is moved and its other worktrees repaired (`git worktree repair`). Any other session in the folder or inside it moves too. Running ones are stopped first, after you confirm, since their programs hold the folder.

The Claude and Codex conversations had in the folder go with it, so each session reopens its conversation in the new place. The new folder must not exist yet, and has to be on the same drive. Claude may ask once whether you trust the new folder.

### Session and conversation names

A new Claude conversation LlamaTree starts is given the session's name, as if you had typed `/rename` first: a session called `DevOps 2` is `DevOps 2` in Claude's prompt box, in its `/resume` list, and as the name of a remote control session (`/rc`). That goes for the names LlamaTree makes up too (the folder's, such as `github 2`), and for every way a session starts: the *New session* dialog, *Another like*, a panel's button, or another session's `start_session`, here or on a server. LlamaTree passes the name with `--name`, so:

- a command with its own `--name` (or `-n`) keeps that name, and the session takes it as it would a `/rename`;
- a conversation that is reopened or continued (`--resume`, `--continue`, one picked in the dialog) keeps the name it has;
- a Claude Code too old for `--name` is started without it (LlamaTree reads `claude --help` once to find out), and the conversation is named just before the session next starts instead, once something is saved in it. The same goes for a name that can't go on a command line exactly: one starting with `-`, or, where Claude is run through `cmd` (an npm install on Windows), one with any of `% " ^ ! & | < >`.

Naming a Claude conversation with `/rename` renames the session to match, within about ten seconds. The titles Claude makes up on its own don't count. The session takes the name without any control characters, and cut at 100 characters. Moving the session to another named conversation (`/resume`) takes that conversation's name.

It works the other way too: renaming a Claude session in *Edit session* names its conversation the same, as `/rename` would, so Claude's own `/resume` list shows it. A session that isn't running has its conversation renamed straight away. A running Claude keeps its name in memory (and writes it again at each prompt), so its conversation is renamed just before the session next starts. A conversation with nothing saved in it yet is renamed at the first start after something has been (or, started again before then, simply starts under the new name). LlamaTree says so when you rename a running session.

The name is for the conversation the session was in when you renamed it, and it ends up as if it had been written at once:

- If you rename that same conversation in Claude (`/rename`) before the session next starts, Claude's name wins, being the newer one.
- If the session moves to another conversation first (`/resume`, `/clear`), the conversation you renamed still gets its name at the next start. The session meanwhile takes the other conversation's name if it has one, and keeps the name you gave it if it has none. That other conversation's own name isn't changed.
- Move back before the next start, and the session has the name you gave it again.
- A conversation the session left with nothing saved in it has nothing to name, so the rename is dropped.

Only the latest rename is kept waiting: rename a running session twice, in two conversations, and the second one is the one passed on.

Sessions saved before this version take their conversation's name the first time LlamaTree sees it if they still have the name LlamaTree gave them (their folder's, such as `github` or `github 2`). One you renamed yourself keeps its name until the conversation is next renamed in Claude.

Codex isn't included either way: it saves the titles it makes up in the same place as the names you give, so the two can't be told apart.

### Sessions started by another session

A session another session's agent started (`start_session`) is listed beneath the one that started it, indented a step, in the list down the left. Its tooltip says which session started it.

Click the arrow beside a session that started others to fold them away beneath it, and again to show them. While they're folded, the session's row shows how many there are, with a dot when one is working or asking you something and a count of those waiting for you. Folded sessions keep running, and still have their tiles and <kbd>Ctrl</kbd>+number keys.

### Closing the window

Closing the window with sessions running asks what to do with them:

- **Keep running** closes only the window. The sessions carry on in the background, and opening LlamaTree again shows them as they are, with what they printed meanwhile.
- **Stop sessions** stops them, but loses nothing: each conversation is kept, and the sessions come back with the app. The question says which pick up where they left off (those that continue or resume) and which start a new conversation.

Tick *Don't ask again* to always do one or the other; the version menu (top right) changes it, and has *Quit and stop all sessions*. With no session running, closing the window ends LlamaTree.

### Restarting

After a restart, the sessions come back, each in its own conversation. An agent session brought back after a restart waits until you first click on its terminal (its tile says *Starts when you click it*; pressing Enter in it works too). Its start-up context, such as hooks, the date and Git status, is then fresh when you use the session, and a session you don't click on costs nothing. A message from another session starts it too, so the sender isn't left waiting. New sessions, and sessions running other commands (a dev server, say), start straight away.

To have agent sessions start as soon as LlamaTree opens instead, choose when they start:

- **When you first click on its terminal**: the default, as above.
- **When LlamaTree opens, if its terminal was running when LlamaTree last closed**: brings back the sessions you were using, whether you stopped them by closing LlamaTree, signing out or restarting the computer. A session you stopped yourself, or whose Claude you quit (`/exit`) with quitting set to keep it open, waits to be clicked on as usual.
- **When LlamaTree opens, always**.

Set it for a whole project in **New project** or the project's *Edit project…* (**Its sessions start**), and every session in the project follows it. A session can have its own instead: set **Starts** when you add it in *New session*, or later in its ⋯ menu › *Rename / edit command…*. There, **Same as *project*** (the default) follows the project, and says what that is. A session with no project starts when you first click on it, unless it has its own setting. Changes take effect the next time LlamaTree opens. Sessions on a server start as that server's LlamaTree decides.

## Scrolling back and copying from the prompt

An agent draws its input box as the last lines of the terminal, so scrolling up used to take it out of sight. Now, while it's out of sight, a copy of it stays at the bottom of the terminal, kept up to date, with **Back to the bottom** on its edge (or click anywhere on it). You can read further up and type at the same time: typing doesn't scroll you down, and <kbd>Enter</kbd> takes you back down to see the answer. It's found by the lines Claude draws above and below its prompt; with an agent that draws none, the last four lines are shown. Right-click the terminal › *Keep the input box in view* turns it off. (Claude's full-screen mode keeps its prompt in place by itself.)

Copying from the input box leaves out what isn't your text: the `>`, the box's edges and the indent of the lines under the first, and the lines the box wrapped are joined again (the new lines you typed with <kbd>Shift</kbd>+<kbd>Enter</kbd> are kept). Right-click › *Copy as shown* copies it exactly as it shows.

Without the mouse, <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>M</kbd> (<kbd>⌘</kbd>+<kbd>Shift</kbd>+<kbd>M</kbd> on macOS) selects with the keyboard, as in Windows Terminal. It starts at the end of your prompt: the arrow keys move, <kbd>Ctrl</kbd>+arrow keys go a word at a time, <kbd>Shift</kbd> with them selects, and <kbd>Enter</kbd> or <kbd>Ctrl</kbd>+<kbd>C</kbd> copies. <kbd>Esc</kbd> stops; any other key goes back to typing.

## Conversation rail and tab

The ticks down the right edge of the open terminal are the prompts you've sent in that session, newest at the bottom. Hovering one shows the prompt and the start of the agent's reply.

![The conversation rail beside a session, with a prompt's preview](images/rail.png)

Clicking a tick (or right-click › *Show conversation*) opens the session's **Conversation** tab next to the diff tabs, scrolled to that prompt. It shows the whole conversation as text: your prompts, the answers with their formatting, and the tool calls (long runs folded). It follows along while the agent works, and its own rail jumps between prompts.

![The Conversation tab in the light theme](images/conversation.png)

Both come from the agent's saved transcript (a Claude session's process names it in `~/.claude/sessions`), so they work in Claude's full-screen mode, which keeps no terminal scrollback. Nothing is sent anywhere.

### Copying a reply

Selecting an answer in the terminal picks up its line breaks, indents and frames. Since LlamaTree reads the agent's own transcript, it can copy the answer as the agent wrote it instead: the Markdown, and nothing else. A draft email comes out as just the email.

- **Copy last reply** copies the agent's latest reply in a session: press <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>L</kbd> (<kbd>⌘</kbd>+<kbd>Shift</kbd>+<kbd>L</kbd> on macOS), right-click the terminal › *Copy last reply*, or click the small copy button above the rail's ticks. It's also on a session's ⋯ menu, so it works from a tile without opening it. In the Conversation tab, the shortcut copies that conversation's last reply.
- **In the Conversation tab**, each reply has its own copy button in the margin beside it, for one further back.

A reply is what the agent said after its last tool call, so *Let me read the file first* and the calls that follow aren't part of the answer that comes after them. Tool calls, their output and the agent's thinking are never copied. While the agent is still working, the last reply is the latest thing it said; if it hasn't said anything to your latest prompt yet, you get its reply to the one before, and the message says so.

The transcript is read at the moment you copy, so a reply that has only just finished is the one you get. An agent writes a reply to its transcript as it finishes it, so one still being written may be missing or incomplete.

This works for every agent whose conversation the rail shows: Claude Code, Codex, Antigravity, Grok and OpenCode, on this computer or a [server](servers.md) (whose LlamaTree needs to be up to date). For any other command there's no transcript to read, so select the text in the terminal as before. A block of text longer than 100,000 characters is cut there, as it is in the Conversation tab.

## Context meter

A long conversation answers worse well before it is full: early detail gets crowded out, and each automatic compaction is a summary of a summary. The chip on a session's tile shows how full its conversation is: a bar, a percentage, and ↻ with the number of times it has been compacted. It turns amber at 50% and red at 80%. Hovering shows the tokens the agent holds and what they are measured against:

![A session's context meter at 64%, amber, with its menu open: 128k of 200k tokens, and Compact](images/context-meter.png)

| | Read from | Measured against |
|---|---|---|
| Claude Code | its saved transcript | where Claude last compacted on its own in this conversation, or until then the model's window (200k, or 1M once the conversation has held more) |
| Codex | its rollout's token counts | the model's window, as Codex reports it |
| Antigravity | its transcript's steps | the window of the model it names (Gemini's 1M, Claude's 200k, GPT-OSS's 128k), which agy doesn't report |
| Grok | its `signals.json`, and its log for a compaction since | where Grok compacts on its own: 85% of the model's window, or `auto_compact_threshold_percent` in its `config.toml` |

Straight after a compaction, an agent that doesn't say what it left (Codex, Antigravity) shows 0% until its next reply.

Clicking the chip offers **Compact**, which types the agent's own `/compact` into the session, as you could. The agent replaces the conversation with a summary of its own; the conversation's file keeps what was said. It is only typed while the session is idle: not working, and not asking you something (a menu the agent shows at start, such as Codex offering an update, counts as asking).

The numbers come from each agent's own files, as the conversation rail's do.

## Projects

Projects group sessions, for example one product across its worktrees. Tick projects on and off in the Projects row; **All** and **None** do what they say, and <kbd>Ctrl</kbd>+click (or right-click › *Show only this project*) shows only one. Sessions with no project are grouped under **No project**, which you tick and untick like a project; it's there only while it has sessions. Right-click it › *Make a project of these sessions…* to put them all in a new project (named for their folder when they share one). Each session's tab and tile carry a tag in its project's colour, so two sessions with the same name in different projects can be told apart. Hidden sessions keep running, and each project's tab counts its sessions waiting for you, so a hidden project still gets noticed.

![Sessions grouped by project, with Git Changes for the selected worktree](images/overview.png)

**Projects as tabs.** With many projects, the row of filters gets busy. Right-click the Projects row's free space › *Projects as tabs* to show each project as a tab instead: a click shows only that project's sessions, clicking it again (or **All**) goes back to every project, and <kbd>Ctrl</kbd>+click adds or removes a project alongside the ones shown. Every project starts pinned to the row. Hover a tab and click its pin (or right-click › *Unpin*) to move it into the **▾** list after the tabs. Picking a project there shows it as a tab in italics, with its pin ready to put it back on the row. The ▾ shows a dot and a count when a session in an unpinned project is waiting for you. This is an option of the *Projects and sessions across the top* layout; the other layouts list projects down the left.

- **Put a session in a project** when you add it, by dragging its tab into the project's group, or right-click its tab › *Move to project…*
- **Rename, recolour, reorder or delete** a project by right-clicking it. *Edit project* sets its name and colour (a swatch, a custom colour or Automatic). Deleting a project keeps its sessions; they just have no project.
- **Add a session to a project** with the **+** at the end of its tab group (at the end of the row when there are no projects). It works from that project's current session, or its first, and opens a menu:
  - *Another like "…"* adds another session like that one straight away: same folder, same project and computer, the same agent and options, a conversation of its own, and the next free name ("checkout-api 2"). <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>T</kbd> does the same for the session you're on.
  - *In the same folder…* asks for the new session's name (the next free one is filled in, so Enter takes it) and adds it there, with a conversation of its own.
  - *In a new worktree…* (only in a Git repository) creates a worktree on a new branch, next to the repository by default, and opens a session there, unless you untick *Start a session in it*. *Based on* lists the repository's local and remote branches, starting on the session's own; **Browse…** picks another folder to create the worktree in.
  - *A different folder…* opens New session with the project chosen.
  - *Resume an existing conversation…* opens New session on *Resume existing conversation*, with the project (and the session's computer) chosen: pick one of the agents' saved conversations to carry on in a new session of the project. <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>R</kbd> opens it for the session you're on, with the list narrowed to the conversations had in that session's folder: click the **In *folder* ✕** chip above the list to see them all.

  A shown project with no sessions yet still has its group and its **+** (in the list down the left, beneath the project's name), so you can add its first one; with no session to work from, it opens New session with the project chosen, as its right-click › *New session…* does (or *Resume an existing conversation…*). A project's right-click menu also has the **+** menu's choices.
- **Stop a project's sessions** with right-click › *Stop All Sessions…*: it stops every running session in the project, after asking. It's there only while one of them is running; to stop just one session, use its own menu's *Stop session*. A stopped session keeps its conversation: start it again from its ⋯ menu (*Start session*) or by pressing Enter in it.

## Project view

Click a project's name at the start of its tab group to see every worktree of its repositories in one table. It's also on a session's ⋯ menu, a session tab's right-click menu, and a project's right-click menu in the Projects row. It opens the way a session's tab does: no session is open, and the tab row holds just its Project tab. Click the project's name again, or a session's tab, to leave it.

The rows come from git's own worktree list, one per worktree of each repository the project's sessions are in, so worktrees made outside LlamaTree, or whose session was closed, show too. With no projects, it covers every session. Each row shows:

- the branch and folder, and the session in it (or *no session*) with its status dot;
- what the session is on: its status and latest prompt, or its conversation's title while it isn't running;
- how many files are changed, with a ⚠ when the same file is also changed in another worktree of the same repository (a line under the table names the file and both worktrees, and lights their rows when hovered);
- how far the branch is ahead of (↑) and behind (↓) the base branch (what `origin/HEAD` points at, else a local `main` or `master`);
- its open pull request, as the Git panel's chip finds it.

The summary line counts the worktrees, how many need you, how many are behind the base branch and how many can be removed.

Click a row for the latest prompt and the start of the answer, the changed files, what's worth knowing (behind the base branch, merged, not in a pull request yet) and the actions:

- **Open session** (or **Conversation**), and **Start a session here** for a worktree that has none, with the options of the project's other sessions;
- **View PR** or **New pull request** in the browser;
- **Remove worktree…** for a worktree other than the main one. Its sessions are removed first, then git removes the folder. Removing never forces: a worktree with uncommitted changes is refused and left as it is, and the branch stays.

**New worktree…** on the toolbar adds a worktree of the project's repository on a new branch, started from its base branch (`origin/main`, say), with a session in it unless you untick *Start a session in it*. A project with sessions in several repositories asks which. The new branch has no upstream until its first Push, which publishes it under its own name.

The view follows the sessions as they work and re-reads the repositories every half minute (or on **Refresh**).

## Where sessions are kept

Sessions are saved in `%APPDATA%\LlamaTree\sessions.json` on Windows and `~/.config/LlamaTree` on Linux. Set `LLAMATREE_DATA` to use a different folder, for separate profiles or testing. Only one copy of LlamaTree runs per profile; launching it again brings the window forward.

> [!NOTE]
> Until 1.2 the app was called Claude Terminals. The first time 1.2 runs, it moves `%APPDATA%\ClaudeTerminals` and `%LOCALAPPDATA%\ClaudeTerminals` to their new names, and the old `CLAUDE_TERMINALS_DATA` still works.
