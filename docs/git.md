# Git and diffs

The side panel shows the selected session's repository, laid out like Visual Studio: Git Changes for what's in the working tree, Git Repository for history. Diffs open in tabs beside the terminal and refresh as the agent edits.

![A side-by-side diff in a tab beside the terminal](images/diff.png)

## Git Changes

- **Staged and unstaged trees,** with stage and unstage on each file or folder.
- **Commit** what's staged, or everything when nothing is.
- **Undo Changes**, as in Visual Studio (right-click a file or folder, or the ↶ on a section header): new files go to the Recycle Bin (the Trash on macOS and Linux). It refuses rather than guesses if the files changed after you confirmed, or if restoring would overwrite a file that now exists at a deleted or renamed file's old name.
- Right-click a folder for **Open in File Explorer** (your file manager on macOS and Linux).
- **A submodule** is listed when it's at a different commit from the one the repository records, so you can stage and commit that. Uncommitted files inside it aren't listed, here or in the change counts of the Project view and In flight: LlamaTree doesn't run git inside submodules by itself.

## Diffs

Click any file, in Git Changes or in a commit in Git Repository, for a side-by-side diff (Monaco, with Visual Studio-style colours). A single click opens a reusable preview tab (in italics); double-click keeps it open. Open diffs refresh as the session edits the file. <kbd>Alt</kbd>+<kbd>↑</kbd>/<kbd>↓</kbd> jumps between changes.

- **Tabs belong to their session's project:** switching to a session in another project shows that project's tabs, and yours come back when you return.
- **Closing:** <kbd>Ctrl</kbd>+<kbd>W</kbd> or <kbd>Ctrl</kbd>+<kbd>F4</kbd>, middle-click, or the tab's ×. In the terminal, <kbd>Ctrl</kbd>+<kbd>W</kbd> stays Claude's delete-word.
- **Back to the terminal:** click the Terminal tab, <kbd>Shift</kbd>+<kbd>Esc</kbd> from a diff, or <kbd>Ctrl</kbd>+<kbd>PgUp</kbd> / <kbd>Ctrl</kbd>+<kbd>PgDn</kbd>.

Drag a diff tab towards an edge of the terminal area to show it beside the terminal, so you can watch the agent's output and its changes at once. See [Sessions](sessions.md) for more on putting a tab beside the terminal.

## Suggest

**Suggest**, beside Commit, writes the commit message for what Commit would take (the staged changes, or all of them), in the style of the repository's recent commits. <kbd>Ctrl</kbd>+<kbd>Z</kbd> brings back what was in the box. The ▾ beside it sets how much it writes, remembered for next time:

- *Short*: one line;
- *Standard*: a line, plus a few brief points when a change covers several things;
- *Detailed*: a line and a paragraph on what changed and why.

It runs an agent headless with your own sign-in, sending it the diff, so it uses a little of that agent's plan. A Claude Code, Codex or Grok session uses its own agent: Claude Code as `claude -p` (Haiku, no tools, not saved as a conversation, with your own settings only and no hooks), Codex as `codex exec` (read-only, low reasoning, not saved) and Grok as `grok -p` (every tool denied; it keeps each run as a conversation of its own). Any other session, or one whose agent isn't installed, uses the first of these that is: Claude Code, then Codex, then Grok. Antigravity (`agy -p`) and OpenCode (`opencode run`) keep their tools, so they write only when none of the three is installed, and LlamaTree asks you first, each time. The button's tooltip names who will write it. Each runs in an empty folder of LlamaTree's own, not in your repository: the diff is all it needs, and run in the repository it would take the repository's own agent settings for yours (Claude Code runs the hooks in a folder's `.claude/settings.json` without asking when it's run this way).

The diff is whatever is in the change, including files you didn't write (a pull request's file, a vendored README), and such text can hold instructions aimed at the agent. Claude Code has no tools to act on them with, Grok's are all denied and Codex can change nothing. Antigravity and OpenCode keep their tools when they're run this way, which is why you're asked before either writes: look over a change you didn't write before you say yes. With none of these agents installed, Suggest says so and writes nothing.

No tools doesn't stop Claude Code reading a file itself: it replaces an `@path` in what it's asked with that file's text. So the diff goes to it with every `@` written as the full-width `＠`, which it doesn't take for a mention, and an `＠` in its answer comes back as `@`. An agent with tools (Codex, read-only, too) can still read files: text in a change could have it quote one in the message it suggests, so read a suggested message before you commit it.

## Fetch, pull and push

They sit on the Git panel's toolbar, next to the branch and its outgoing and incoming counts.

- **Pull only fast-forwards.** It never creates a merge commit or leaves conflicts in a worktree an agent may be editing, and stops with git's explanation if the branch has diverged.
- **Push never forces.** A branch with no upstream is published to `origin` and tracked.
- Each runs for up to five minutes, long enough to sign in through Git Credential Manager.

## Branches

Click the branch name on the Git toolbar, or in Git Changes' status bar, for the **branch picker**: filter as you type, with *Locals* and *Remotes* tabs. Picking a remote branch switches to its local branch, creating one that tracks it if needed.

![The branch picker under the Git toolbar, with a filter box, New Branch, and Locals and Remotes tabs](images/branch-picker.png)

- **New Branch** (in the picker, the ⋯ menu, or a commit's right-click menu in Git Repository) takes a name and what to base it on, a branch or a commit, and can switch to it.
- **Switching with uncommitted changes** asks first: bring the changes with you, or stash them and continue. If the switch fails, the stash is put back.
- **The status bar** under Git Changes shows the outgoing and incoming counts (click for Git Repository), the number of changed files and the branch.

## Deleting a branch

Any local branch can be deleted, merged or not: from the bin on its row in the branch picker (or its right-click menu), a branch card's ⋯ menu in In flight, a branch badge's right-click menu in the graph, **Delete…** in an open branch's summary, or a merged branch's ⋯ menu under Reviews' *Done*.

- **It says what goes with it first.** A merged branch loses nothing. For one that isn't merged, the dialog counts the commits that would be lost: those neither main nor the branch's copy on the remote has.
- **Also delete its remote copy.** When the remote has a branch of the same name (on the remote the branch tracks, else `origin`), a box offers to delete that too, and remembers your choice. For the base branch (`main`, or a branch whose remote copy is the base) the box always starts unticked, and what you choose there isn't remembered. A branch it tracks under another name, such as a `fix` that tracks `origin/develop`, is never offered or deleted. The remote branch is deleted only if it's still the one the dialog named, at the same commit: if it changed here while the dialog was open, nothing is deleted, and if someone pushed to it since your last fetch, the remote keeps it. If the remote can't be reached or keeps the branch, the local branch is still deleted and the message says why the remote one wasn't.
- **Not while it's checked out.** A branch checked out in a worktree can't be deleted; the dialog names the worktree, so you can switch it to another branch first. The same goes for a branch in the middle of a rebase or a bisect in a worktree.
- **Only the commits you saw.** If the branch gets another commit after the dialog counted, it isn't deleted, even one that lands at the very moment of the delete.
- **main can go too**, after a stronger warning: In flight, Reviews and the graph compare every branch with it.
- **A branch only on the remote** (In flight's *On the remote only*, or the picker's *Remotes* tab) can be deleted there, after a confirm. It goes for everyone who uses that remote, unless someone has pushed to it since your last fetch: then the remote keeps it. It's deleted only if its name still means the remote and branch the dialog named.

## Repositories that can run programs

A repository's own settings (its `.git/config`, a file that config includes, the config of a submodule or of a repository checked out inside it, its hooks) can tell git to run a program: a filter, an ssh command, a credential helper, a hook. LlamaTree runs git by itself, on start and every few seconds, so a folder you copied or unpacked could otherwise run something you never looked at. Git LFS settings count too: `lfs.extension.<name>.clean` and `.smudge`, `lfs.customtransfer.<name>.path` and `.args`, and `lfs.standalonetransferagent` name programs that git-lfs runs. Your own global and system git settings apply as usual, with one exception below.

When a repository has settings like these, Git Changes asks above the file list: *This repository's own settings can run programs: filter.lfs.clean, hook pre-commit. Trust it?* Hover over the question to see each setting and its value.

- **Trust** lets them apply again, in every worktree of that repository. LlamaTree remembers it.
- **Not now** keeps them off. LlamaTree turns off filters for its own git calls there (Git LFS files may then show as changed), and won't fetch, pull, push, commit, stage, undo, switch branches or add a worktree there. If you ask for one of those, the question shows again.
  - The filters turned off are the repository's own. Your global and system ones (Git for Windows sets up `filter.lfs` that way) keep running, with one exception: a repository whose settings name a program for git-lfs to run (the `lfs.` settings above). Your filter is yours, but the git-lfs it starts would take that program from the repository's settings, so in that repository, until you trust it, your filters are off too and its LFS files show as changed. In every other repository your filters run as usual.
- If the settings change (one is added, a value or hook changes, or a submodule's git folder is somewhere else), you're asked again.
- A submodule LlamaTree couldn't read counts too: one whose git folder is outside the repository or behind a link, or a repository whose submodules couldn't be listed. The question names it.
- To take trust back, open the ⋯ menu on the Git toolbar › *Stop Trusting This Repository's Settings*.

Repositories without such settings, such as a plain clone, never ask.

All of this needs **Git 2.31 or newer** (March 2021). An older Git ignores the way LlamaTree turns settings off, and can't tell it where a repository keeps them, so with one LlamaTree treats every repository as untrusted and runs no git in it. Git Changes and Git Repository show *Git 2.25.1 is too old: LlamaTree needs Git 2.31 or newer. With Git 2.25.1 it can't check a repository's own settings…* in place of their content, the Project view says *Git can't be used here* for the folder, and fetch, pull, push, commit and the rest say the same. Even viewing changes is off, because the status and diffs behind it are what run a repository's filters. Update Git and LlamaTree notices within half a minute: it asks Git for its version again while the one it found is too old or can't be read, so there's nothing to restart. With no Git at all the message is *Git isn't installed, or LlamaTree can't find it*: install it, or add it to `PATH`. Sessions, their terminals, conversations, panels and messages aren't affected. Ubuntu 20.04, Debian 11 and RHEL 8 come with an older Git.

## Git Repository

The history as a commit graph, with each commit's files. Click a file for that commit's diff.

![Git Repository's Focused graph: main with one row per merge, and three branches open as lines beside it](images/history.png)

**Graph** and **In flight**, at the top, switch between the history and the branches still to land (remembered). In the graph, the switch above the list chooses what it shows (remembered too):

- **Focused** (the default): the repository's main branch (*main*, *master* or whatever `origin/HEAD` points at), its own line, one row per merge, with branch and tag badges where they point. A tag or branch on commits folded away shows on the fold's row. A merge whose dot shows **+** opens the branch it brought in as a line beside main (**−** hides it again). Each branch not merged yet has one row among main's commits, at the date of its newest commit, with how many commits it has and where it started; click its **+** to open it as a line down to where it forked, growing from where the row was. A branch older than the commits shown appears once you show older ones. The chips above the graph (*feature/*, *fix/*, *dependabot/*…) hide or show the branches with that prefix. Any branch opens by name in **Find a branch**. **Expand all** opens every branch listed; **Collapse all** hides them all.

Point at a line in the graph, or a branch's badge, to follow that branch: its line and commits stay, main stays faintly, and the rest fade. A **+** that opens a branch doesn't, and nor does a branch you've just opened until you point somewhere else. Once a branch is open, the stretches of main in between fold into one row each; click one to unfold it. The current branch starts open. Without a main or master branch, this is the current branch's history instead.
- **Everything**: every local and remote branch and tag, newest first. Each branch has its own coloured line from where it forks off to where it's merged. A merge is a small dot where two lines meet.

Branch and tag badges sit on the commit they point at, edged in the colour of their line. A branch that matches its remote branch shows one badge with a cloud. Outgoing commits, not pushed yet, have hollow dots, and their count shows beside the heading.

## In flight

**In flight**, beside Graph in Git Repository, shows every branch not in main yet, from every worktree, with what each one needs next.

![In flight: a card for each branch not merged yet, grouped by what it needs next](images/in-flight.png)

Each branch is a card: its sessions (click one to go to it), what it needs next and the button that does it, commits ahead of and behind main, files changed, and whether it's pushed, reviewed or has a pull request. Click the name to open it in the graph; its ⋯ menu has the rest (Review, Push, the pull request, Copy branch name, Delete). The cards are grouped:

- **Needs attention**: a session waiting for your answer, or a branch that conflicts with main.
- **In progress**: a session is working on it, or it has changes not committed yet.
- **Not pushed**: commits only on this computer (**Push**). Push sends a branch to the remote under its own name and never forces; point at the button to see where. A branch started from `origin/main` tracks `origin/main`, and plain `git push` refuses to push it; Push publishes it as `origin/<branch>` and tracks that from then on, so it never goes into main.
- **Ready for review**: pushed and up to date; **Review** opens its [review](#review), and once approved, its pull request.
- **Stale**: no commits for three weeks, and no session on it.
- **On the remote only**: a branch nobody has here.

Below the cards:

- **Collisions between branches**: pairs that change the same files, those that would conflict first.
- **Suggested merge order**: an order to land them in, with which need a rebase after another lands.
- **Landed since you last looked**: what's been merged into main since you last clicked *Got it*. Click a merge to open its branch in the graph.

Conflicts are checked with a merge done in memory, which never touches a worktree; that needs Git 2.38 or later, and a [trusted](#repositories-that-can-run-programs) repository.

## Review

Reviews are in beta, marked *(Beta)* on their tab.

![A review of feature/stripe-webhooks: its files riskiest first with one ticked off, orders.ts's diff with a comment waiting to be sent, and the Reviews tab listing two reviews](images/review.png)

Start a review with **Review this branch** in Git Changes (for the branch you're on), **Review** on any branch's card in *In flight*, or from the **Reviews** tab.

The **Reviews** tab, in the side panel beside Git Changes and Git Repository, lists every review under way in every repository your sessions are in, with a count of those waiting on you. **By status** puts what needs you first: *Your turn* (new commits since your review, or comments not sent yet), *Waiting for changes*, *Approved* and *Done* (merged, or the branch deleted: **Forget** clears it). **By repository** lists each repository with its reviews. Below them, **Start a review** offers each repository's branches with work main doesn't have and no review yet. A repository whose sessions are all in projects you've hidden goes under **Filtered out**, folded at the very bottom and left out of the count; opening one of its reviews shows its project again. Opening a review from a session in another project goes to that session, since a review's tab is shown with its session's project. Like the Git tabs, it can be turned off from the ▾ beside the side panel button.

A review opens as a tab, the branch's changes against main file by file:

- **The files** come riskiest first: under **Look closely**, CI, configuration, migrations, anything to do with security, deleted files and large deletions; then the rest; lockfiles and generated files are folded away. When code changed and no test did, it says so.
- **Reviewed:** tick a file off (beside it, or **Reviewed** above its diff) and the next one opens. A tick stays only while the file is as you saw it: once the agent changes it again, it's unticked and marked *changed*.
- **Comments:** click the speech bubble beside a line (or its number), or **Comment on file**, write, and **Add to review** (Ctrl+Enter). Comments wait until you send them.
- The bar along the top is for the whole review: **Finish for now**, **Approve** and **Send comments**. The line below it is for the file shown.
- **Send** puts them in one prompt, each with its file, line and the line itself, and sends it to the session you pick: one on that branch comes first. **Copy** gives you the same text to paste anywhere.
- **Since your review:** once you've sent a review, approved it or finished it for now, the switch at the top shows only what changed since, leaving out what came in from main. Each comment you sent says whether the lines around it have changed since (*check it*, then **Resolve**), or not yet (**Ask again** sends it with your next review).
- **Approve** marks the branch approved as it is; *In flight* says so until it changes, and then offers its pull request.

Reviews are kept on this computer, by repository and branch, so a branch's review is the same from any of its worktrees. Nothing is posted to GitHub or Azure DevOps.

## Pull requests

When the branch has an open pull request on GitHub or Azure DevOps, a **PR 958 ▾** chip appears beside it, with *Open in Browser*, *Refresh*, *View Pull Requests* and *New Pull Request*.

To find it, LlamaTree calls that service's API with the credential Git Credential Manager already holds for the remote. The credential is only sent to that service, over HTTPS. The lookup never opens a sign-in window: without a stored credential there's simply no chip. Results are cached for 3 minutes.

## Not using Git?

The ▾ beside the side panel button in the title bar turns **Git Changes** and **Git Repository** on or off, each on its own (or right-click either tab › *Hide Git Changes* / *Hide Git Repository*). With both off, the side panel holds only your agents' [panels](panels.md) and side-panel [plugins](customize.md#plugins), and stays out of the way until one opens. The button stays, so the ▾ can always bring them back.

- The branch chip on each tile still shows the branch and its changes.
- A tab you turn back on returns where it was.
- The same ▾ lists what's open in the side panel, reopens a closed panel and resets the layout.

## Publishing an engineering repair

The [engineering preview](teams.md#pull-requests-and-running-applications) has its own GitHub controls. Link a trusted local project to an open PR. Forks are read-only. Review the exact repository, branch, head, base and changes before approving a write. A changed destination or moved target requires another review.

- **Observe** reads checks and feedback. **Repair locally** lets you propose a child for a failing check. Enter the check name, exact allowed files, expected behavior, time and token limits. Fetching and testing the two revisions runs local commands. Starting the child uses agent capacity. It works from the pinned PR head and leaves staged and unstaged changes alone.
- Inspect the child, run the combination checks and assess the independent review. A candidate can pass alone and fail on a newer base. Keep that result local. For manual publication choose **Publish approved repairs**, inspect the diff and approve that commit. Preparing a branch, sending it and opening a draft have separate approvals.
- **Confirm each GitHub push in LlamaTree.** Git can use an SSH key or credential helper for a different account from the one the GitHub API reports. The PR number and commit can also stay the same when a branch is deleted and recreated. Check the Git account and destination yourself before confirming. LlamaTree still checks the current refs, permissions and exact commit. LlamaTree refuses one-hour grants for GitHub. A saved grant cannot start repair work or send a push after restart. Such grants require a provider that can verify the sending account and detect branch recreation.
- Read the exact public reply before posting. A retry targets a failed workflow and can consume CI minutes. Review the cost allowance. A green retry alone cannot establish a repair.
- A timeout can follow a successful update. Read back the recorded operation against GitHub. Keep the result unconfirmed until there is a receipt. A confirmed draft links the run to its numbered PR for observation. If the link is still pending after a restart, choose **Inspect watch, checks and budget** and read back the draft. This does not post it again. Check fresh CI on the new head before calling the remote checks successful.

Known watch limits are 20 unkept PRs for pausing and a history of 200 forgets. A forgotten watch can be kept again after that history rolls over. A clock jump over two minutes can invalidate a pause click. Thread attribution depends on the watcher holding the lease.
