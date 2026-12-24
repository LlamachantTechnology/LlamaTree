# Helper sessions

An agent can start sessions of its own: another agent like itself, working in parallel on a separate piece of the job. It hands over the task, waits for the result, and closes the helper when it's done, while you watch every helper in its own tile.

To have other AIs take set roles (one writes, another reviews), give the session a [workflow](teams.md) instead.

## What it looks like

Ask a session something like "split out the flaky test fix into its own branch and keep going on the webhook". The agent starts a helper named *fix-flaky-tests*, on a new branch in a worktree of its own, with the whole task as its first prompt. The helper appears as a tile in the same project, with its own Git panel. The first agent carries on, checks back when it's ready, reads what the helper did, and closes it.

![The dialog asking whether checkout-api may start a session](images/spawn-ask.png)

## What an agent can do

Through LlamaTree's built-in MCP server, the same one that shows [panels and messages](panels.md), an agent gets these tools for the sessions it started:

| Tool | Does |
|---|---|
| `start_session` | Starts a helper (same agent and options) with a name and a first prompt, in this session's folder, a folder of the same project, or on a new branch in a new worktree. Given a `conversation` id instead, it resumes that saved conversation in a new tab, or restarts the stopped session that holds it (see below). |
| `send_prompt` | Types and sends another prompt, once the helper is idle. |
| `get_session` | How it's doing: working, idle, waiting on a permission prompt, or stopped, with its last prompt and reply. At a permission prompt it shows what the helper asks to run in full, and the prompt's id. At a question that isn't a tool's prompt (one asked as it starts, such as trusting the folder, or one with choices) it shows the helper's screen, and that screen's id. |
| `wait_for_session` | Waits until it stops working, up to 110 seconds at a time. |
| `answer_prompt` | Approves (this once) or declines a permission prompt the helper is waiting on. It names the prompt by the id `get_session` gave: if the helper has come to another prompt since, nothing is answered. The decision is yours: the session asks you first, unless you've told it which requests it may answer. For a question shown by its screen it presses the keys that pick your answer (`keys`: a few named keys, digits and letters), and only on the screen it read. |
| `interrupt_session` | Presses Esc in it. |
| `stop_session` | Ends its agent, leaving the session for you to look at. |
| `close_session` | Stops it and removes it from LlamaTree. Its conversation is kept to resume, and a worktree made for it stays. A borrowed session (below) is only stopped. A helper doesn't close by itself when its agent quits (say the driving agent sends it `/exit`): that closes only sessions you quit yourself, at the keyboard, so an agent that's done with a helper closes it with `close_session`. |

Agents only ever drive sessions they started themselves, never yours; except one of yours an agent restarts to resume its conversation, which it borrows until it stops (below).

### Resuming a conversation

Ask an agent to reopen an earlier conversation in a new tab and it calls `start_session` with that conversation's id. The new session reopens the conversation as **Resume a different conversation…** would, in the folder it was had in, named after its title unless the agent gives a name. A prompt is optional: given one, it's sent once the conversation has reopened.

The conversation must be one the same agent saved (a Claude session resumes Claude conversations), had in a folder a helper may use (below), and not open in a running session: then the agent is told which session has it.

If a **stopped** session already holds the conversation, no second session is made: LlamaTree starts that session again, in its conversation, and sends the prompt once it's up. It keeps its name, folder and command. A session the asking agent started itself is its helper again, as before. Any other, such as a tab you made, is only **borrowed**: while it runs the agent can prompt it, answer its prompts and stop it, it's listed under the agent's session, and it's held to its folder like any helper. Once it stops (the agent stops it, its agent exits, you stop or restart it, or LlamaTree restarts) it's as it was before: yours, in its place in the list, with no hold on its folder, and the agent can't drive it any more. `close_session` on a borrowed session stops it and gives it back; it's never removed. You're asked as for any start, and the dialog says it restarts the existing session and what it runs; when that session's options differ from the asking agent's, you're asked even if a rule allows starting sessions. A stopped session is left alone, and the agent told so, when another session that's still open started it, or when it's the session that started the asking agent.

## You decide

The first time an agent wants to start a session, LlamaTree shows you its name, folder, command and first prompt, or, resuming one, which conversation (its title and id). Allow it **just this once**, **whenever that session starts one**, or **whenever a session in the project starts one**. A helper that wants to start helpers of its own is always asked about on its own rule.

Permissions › **Agents** sets three abilities for every session, project or all sessions:

| Ability | With no rule |
|---|---|
| Start sessions | You're asked each time |
| Answer its sessions' permission prompts | Allowed |
| Close its sessions | Allowed |

**Pause agents** in Permissions stops every session starting or driving others at once.

## Limits and safety

- **Held to its folder.** A helper starts only in a folder it was allowed (this session's, one the project uses, or a worktree made for it), checked with links resolved, and held as its process starts, so it can't be moved elsewhere on the way.
- **Twenty at a time** from one session, fifty in all. A session can start all twenty at once, and up to twenty a minute.
- **Nothing is hidden:** each helper has a tile and tab like any other session, so you can watch it or step in at any point, and each close is logged.
- **On servers too:** a session on a [server](servers.md) can start helpers there, under the same rules.
