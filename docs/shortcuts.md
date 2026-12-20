# Keyboard shortcuts

The keys and clicks that get you around LlamaTree. On macOS, <kbd>⌘</kbd> does what <kbd>Ctrl</kbd> does here (<kbd>⌘</kbd>+<kbd>1</kbd>…<kbd>9</kbd>, <kbd>⌘</kbd>+<kbd>Shift</kbd>+<kbd>G</kbd>, <kbd>⌘</kbd>+<kbd>W</kbd> and so on), and the Ctrl keys go to the terminal as themselves.

## Sessions

| Action | Shortcut |
|---|---|
| Open a session full size | <kbd>Ctrl</kbd>+<kbd>1</kbd> … <kbd>Ctrl</kbd>+<kbd>9</kbd> (the number on its tab, which it keeps until it's closed), or click its tile or tab |
| Give a session another number, or none | Right-click it › *Shortcut ▸* |
| Pin a session first in its project | Right-click it › *Pin to the start of this project* |
| Back to all sessions | <kbd>Shift</kbd>+<kbd>Esc</kbd>, click the open session's tab again, the collapse button in the tile header, or the mouse Back button |
| Next / previous session | <kbd>Ctrl</kbd>+<kbd>Tab</kbd> / <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Tab</kbd> (side by side: round the sessions shown) |
| Open a session side by side, or take it out | <kbd>Ctrl</kbd>+click its tab or tile, or right-click › *Side by side…* |
| Side by side: move to another session | Click into its terminal, <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+arrow keys, or <kbd>Ctrl</kbd>+<kbd>Tab</kbd> |
| Side by side: fill the area with one | Double-click its header (again to go back) |
| Side by side: open a view | Click its tab, at the head of the session tabs (again for all sessions), or <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>1</kbd> … <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>9</kbd> |
| Side by side: start another view | With one session open on its own, <kbd>Ctrl</kbd>+click another's tab or tile |
| Side by side: swap two sessions / change the shape | Drag one's header onto the other / right-click a header › *Arrange* |
| New session | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>N</kbd> |
| Another session like the one you're on (same folder, agent and project; a new conversation; the next free name) | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>T</kbd>, or the **+** at the end of a project's tabs › *Another like "…"* |
| New session resuming a saved conversation, in the project you're on (the list starts on its folder's conversations) | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>R</kbd> |
| Close a session | The × on its tab, or middle-click the tab |
| Project view | Click the project's name at the start of its tab group (again to go back) |
| Show only one project | <kbd>Ctrl</kbd>+click its name in the Projects row, or right-click it › *Show only this project* |

## Terminal

| Action | Shortcut |
|---|---|
| Go to the terminal | <kbd>Esc</kbd> (Claude Code also uses it to interrupt) |
| Newline in the prompt | <kbd>Shift</kbd>+<kbd>Enter</kbd> |
| Copy / paste | <kbd>Ctrl</kbd>+<kbd>C</kbd> with a selection / <kbd>Ctrl</kbd>+<kbd>V</kbd>, or right-click. Files copied in Explorer paste as their paths |
| Copy part of a prompt | Select it and <kbd>Ctrl</kbd>+<kbd>C</kbd>: copied from the agent's input box, it leaves out the `>` and the box's edges and joins the lines it wrapped. Right-click › *Copy as shown* copies it exactly as it is on screen |
| Select with the keyboard | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>M</kbd> (or right-click › *Select with the keyboard*): starts at the end of your prompt. Arrow keys move, <kbd>Ctrl</kbd>+arrow keys a word at a time, <kbd>Home</kbd> / <kbd>End</kbd> / <kbd>PgUp</kbd> / <kbd>PgDn</kbd> too; hold <kbd>Shift</kbd> to select, <kbd>Enter</kbd> or <kbd>Ctrl</kbd>+<kbd>C</kbd> copies, <kbd>Esc</kbd> stops. Any other key goes back to typing |
| Scrolled up | A copy of the agent's input box stays at the bottom, so you can read back and type at once; typing doesn't scroll you down, <kbd>Enter</kbd> does. Click the copy to go back down. Turn it off with right-click › *Keep the input box in view* |
| Paste a screenshot | <kbd>Ctrl</kbd>+<kbd>V</kbd> with an image on the clipboard: it pastes the path of a PNG saved from it, which Claude Code and Codex attach |
| Attach images or files | The **Attach** button, with a paperclip, at the end of the line you type on (where the terminal shows no input box, as for Codex or a shell, it's at the start of the name strip under the terminal, or in the session's header if you turned the strip off; or right-click the terminal › *Attach images or files…*): pick them from anywhere on your computer, several at once if you like. Their paths are pasted where you type, as for dropped files, and Claude Code and Codex attach an image. For a session on a [server](servers.md) they're copied there first |
| Drop files on a terminal | Drag files from Explorer, Finder or the file manager onto a terminal (the open one or a tile) to paste their paths there; dropped text pastes as it is. On macOS and Linux, where the window isn't told where a dropped file is, a copy is saved (up to 25 MB each) and its path pasted |
| Font size | <kbd>Ctrl</kbd>+<kbd>=</kbd> / <kbd>Ctrl</kbd>+<kbd>-</kbd> / <kbd>Ctrl</kbd>+<kbd>0</kbd>. Side by side has its own size, so the panes can have larger text than a session on its own: the keys there change only it (<kbd>Ctrl</kbd>+<kbd>0</kbd> makes it the same again), as does right-click a header › *Text size*. Both sizes, the font and the line spacing are under the palette button › [*Terminal text*](customize.md#terminal-text) |
| Terminals solid or see-through | The small slider in the terminal's bottom-right corner (on the open terminal; on a tile while the pointer is over it), under a theme that allows it, such as Matrix or Tron; remembered for the theme you're on |
| Open a file or folder named in the output | Click its path (underlined on hover once it's found to exist); right-click for *Open containing folder* and *Copy path*. Files open to view or edit, never run |
| Read back through the conversation | Hover the ticks at the right edge; click one (or right-click › *Show conversation*) to open the Conversation tab there |
| Copy the agent's last reply | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>L</kbd>, right-click › *Copy last reply*, or the copy button above the ticks. It's copied as the agent wrote it (Markdown), without the terminal's line breaks and frames; see [Copying a reply](sessions.md#copying-a-reply) |

## Git and diffs

| Action | Shortcut |
|---|---|
| Find in your sessions' conversations | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F</kbd> |
| Toggle the side panel | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>G</kbd> (with nothing in it, opens its options) |
| Preview a file's diff | Click it (italic tab, reused); double-click to keep it open |
| Terminal ↔ diff tabs | <kbd>Ctrl</kbd>+<kbd>PgUp</kbd> / <kbd>Ctrl</kbd>+<kbd>PgDn</kbd>, click the Terminal tab, or <kbd>Shift</kbd>+<kbd>Esc</kbd> from a diff |
| Next / previous change | <kbd>Alt</kbd>+<kbd>↓</kbd> / <kbd>Alt</kbd>+<kbd>↑</kbd> |
| Close a diff tab | <kbd>Ctrl</kbd>+<kbd>W</kbd> or <kbd>Ctrl</kbd>+<kbd>F4</kbd>, middle-click, or the tab's × (in the terminal <kbd>Ctrl</kbd>+<kbd>W</kbd> stays Claude's delete-word) |
| Put a tab beside the terminal | Drag it towards an edge of the terminal area, or right-click it and pick a side. While split, <kbd>Shift</kbd>+<kbd>Esc</kbd> goes back to the terminal and leaves the tab there, and <kbd>Ctrl</kbd>+<kbd>W</kbd> closes the tab only while you're in it |
| Undo a suggested commit message | <kbd>Ctrl</kbd>+<kbd>Z</kbd> in the message box brings back what was there before **Suggest** |
