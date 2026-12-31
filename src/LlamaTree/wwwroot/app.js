'use strict';

/* =====================================================================
   LlamaTree – front end
   Terminals: xterm.js over ConPTY (host side). Git/diff: VS-style tool window + Monaco diff.
   ===================================================================== */

// ------------------------------------------------------------------ helpers

const $ = (sel, root = document) => root.querySelector(sel);

function h(tag, props, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props || {})) {
    if (v === undefined || v === null || v === false) continue;
    if (k === 'class') el.className = v;
    else if (k === 'style') el.style.cssText = v;
    else if (k === 'html') el.innerHTML = v;
    else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else el.setAttribute(k, v === true ? '' : v);
  }
  for (const c of children.flat(Infinity)) {
    if (c === null || c === undefined || c === false) continue;
    el.append(c instanceof Node ? c : document.createTextNode(String(c)));
  }
  return el;
}

/** replaceChildren that skips the null/false left by conditional children. */
const fill = (el, ...kids) => el.replaceChildren(...kids.flat().filter((k) => k !== null && k !== undefined && k !== false));

const PATHS = {
  plus: 'M8 3v10M3 8h10',
  minus: 'M3 8h10',
  close: 'M4 4l8 8M12 4l-8 8',
  refresh: 'M13 3v3.5H9.5M12.6 6.2A5 5 0 1 0 13 9',
  grid: 'M2.5 2.5h4.5v4.5H2.5zM9 2.5h4.5v4.5H9zM2.5 9h4.5v4.5H2.5zM9 9h4.5v4.5H9z',
  list: 'M5.8 4h7.7M5.8 8h7.7M5.8 12h7.7M2.6 4h.1M2.6 8h.1M2.6 12h.1',
  plug: 'M6 1.5v3M10 1.5v3M4 4.5h8v2.5a4 4 0 0 1-8 0zM8 11v3.5',   // a plugin's tab   // the Project view: a list of the project's worktrees
  shield: 'M8 1.5l5.5 2v4.2c0 3.2-2.3 5.6-5.5 6.8-3.2-1.2-5.5-3.6-5.5-6.8V3.5z',   // the Permissions view
  bag: 'M3 5.5h10l-.8 8.5H3.8zM5.5 7V4a2.5 2.5 0 0 1 5 0v3',   // Get plugins and Get themes
  link: 'M6.8 9.2l2.4-2.4M7.3 4.7l1-1a2.6 2.6 0 0 1 3.7 3.7l-1 1M8.7 11.3l-1 1a2.6 2.6 0 0 1-3.7-3.7l1-1',   // a session that may message others
  server: 'M2.5 2.5h11v4.5h-11zM2.5 9h11v4.5h-11zM5 4.75h.01M5 11.25h.01',   // a server: a session that runs on one
  mail: 'M2 4h12v8.5H2zM2 4.5l6 4.5 6-4.5',   // unread messages
  save: 'M2.5 2.5h9l2 2v9h-11zM5 2.5v3.5h5v-3.5M5 13.5v-4h6v4',   // Save as a new theme
  paperclip: 'M14.3 7.4l-6.1 6.1a4 4 0 0 1-5.7-5.7l6.1-6.1a2.7 2.7 0 0 1 3.8 3.8l-6.1 6.1a1.3 1.3 0 0 1-1.9-1.9l5.7-5.7',   // attach images or files
  warn: 'M8 2l6.5 11.5h-13zM8 6.5v3.5M8 12h.01',   // something couldn't be loaded
  markAllow: 'M3.5 8.5l3 3 6-7',                                          // Permissions: allowed
  markAsk: 'M5.8 5.8a2.2 2.2 0 1 1 3.2 2c-.7.4-1 .9-1 1.6v.6M8 12.6h.01',  // Permissions: you're asked first
  markDeny: 'M8 2a6 6 0 1 0 0 12A6 6 0 1 0 8 2M3.8 3.8l8.4 8.4',         // Permissions: not allowed
  git: 'M5 3v10M5 11a2 2 0 1 0 0 .01M5 3a1.6 1.6 0 1 0 0 .01M11 3a1.6 1.6 0 1 0 0 .01M11 4.6C11 8 5 7 5 10',
  branch: 'M5 2.5v8M5 12a1.5 1.5 0 1 0 0 .01M11 4a1.5 1.5 0 1 0 0 .01M11 5.5c0 3-6 2.5-6 5',
  branchTracked: 'M4 2.5v8M4 12a1.5 1.5 0 1 0 0 .01M10 4a1.5 1.5 0 1 0 0 .01M10 5.5c0 3-6 2.5-6 5M12.5 14V9.5M10.5 11.5l2-2 2 2',   // a branch with an upstream
  newBranch:'M4 2.5v8M4 12a1.5 1.5 0 1 0 0 .01M10 4a1.5 1.5 0 1 0 0 .01M10 5.5c0 3-6 2.5-6 5M12.5 9.5v4M10.5 11.5h4',   // branch with a +
  agent: 'M4 5.5h8v7H4zM8 5.5V3M8 2.5h.01M6.5 8.5h.01M9.5 8.5h.01M6.5 10.5h3M2.5 8v2M13.5 8v2',   // a robot head: a session an agent started
  chevR: 'M6 4l4 4-4 4',
  chevL: 'M10 4l-4 4 4 4',
  chevD: 'M4 6l4 4 4-4',
  chevU: 'M4 10l4-4 4 4',
  edit: 'M10.5 2.5l3 3-8 8h-3v-3zM9 4l3 3',   // a pencil: changed files, as on Visual Studio's status bar
  up: 'M8 13V3M4 7l4-4 4 4',
  cloud: 'M4.5 12.5h7a2.5 2.5 0 0 0 .3-5 3.6 3.6 0 0 0-6.9-.9A3 3 0 0 0 4.5 12.5z',   // a branch also on the remote
  check: 'M3 8.5l3 3 7-7',
  trash: 'M2.5 4h11M6 4V2.5h4V4M4 4l.7 9.5h6.6L12 4M6.8 6.5v4.5M9.2 6.5v4.5',   // the branch picker's Delete
  search: 'M7 2.5a4.5 4.5 0 1 0 0 9 4.5 4.5 0 1 0 0-9M10.3 10.3l3.2 3.2',
  merge: 'M4.5 2.5a1.5 1.5 0 1 0 0 .01M4.5 13.5a1.5 1.5 0 1 0 0 .01M11.5 8a1.5 1.5 0 1 0 0 .01M4.5 4v8M4.5 4c0 3.5 3 4 5.5 4',
  down: 'M8 3v10M4 9l4 4 4-4',
  more: 'M3.5 8h.01M8 8h.01M12.5 8h.01',
  collapse: 'M6 2v4H2M10 2v4h4M6 14v-4H2M10 14v-4h4',
  expand: 'M2 6V2h4M14 6V2h-4M2 10v4h4M14 10v4h-4',   // a session side by side filling the area
  sideBySide: 'M2 3h12v10H2zM8 3v10',
  panel: 'M2 3h12v10H2zM10 3v10M10 6.5h4',   // the side panel, a small panel over a big one: its title bar button and Show/Hide the side panel
  inline: 'M2 3h12v10H2zM2 8h12',
  whitespace: 'M3 12h10M3 9v3M13 9v3M6 4h4M8 4v5',
  openFile: 'M9 2H4v12h8V5zM9 2v3h3',
  folder: 'M1.5 4V13h13V5.5H7.5L6 4z',
  file: 'M4 1.5h5.5L12.5 4.5v10h-8.5zM9.5 1.5v3h3',
  terminal: 'M2 3h12v10H2zM4.5 6l2 2-2 2M8 10.5h3.5',
  restart: 'M3 8a5 5 0 1 0 1.5-3.6M3 2.5v2.5h2.5',
  undo: 'M3.5 6.5h6.5a3.25 3.25 0 0 1 0 6.5H7M3.5 6.5l3-3M3.5 6.5l3 3',
  fetch: 'M8 2v1.8M8 5.2v1.8M8 8.4v1.6M4.5 9.5L8 13l3.5-3.5',   // dashed shaft, no underline (as Visual Studio)
  pull: 'M8 2.5V13M4.5 9.5L8 13l3.5-3.5',
  push: 'M3 2.5h10M8 14V6M4.5 9.5L8 6l3.5 3.5',   // bar at the top, arrow below it
  pr: 'M4 4.5a1.5 1.5 0 1 0 0-.01M4 6v4.5M4 13a1.5 1.5 0 1 0 0-.01M12 13a1.5 1.5 0 1 0 0-.01M12 11.5V6.5A2 2 0 0 0 10 4.5H7M8.5 3 7 4.5 8.5 6',
  checkOn: 'M2.5 2.5h11v11h-11zM5 8.2l2 2 4-4.4',
  checkOff: 'M2.5 2.5h11v11h-11z',
  pin: 'M5.5 2h5M6.5 2v4.2L4.5 9h7l-2-2.8V2M8 9v5',   // a pushpin: a project tab kept on the row
  chat: 'M2.5 3h11v7.5H7.5l-3 2.5v-2.5h-2z',
  copy: 'M5.5 5.5h8v8h-8zM10.5 5.5v-3h-8v8h3',
  bulb: 'M6 12.5h4M6.5 14.5h3M8 1.5a4.5 4.5 0 0 0-2.6 8.2c.4.3.6.7.6 1.2v.6h4v-.6c0-.5.2-.9.6-1.2A4.5 4.5 0 0 0 8 1.5z',
  gift: 'M2.5 6h11v2.5h-11zM3.5 8.5h9v6h-9zM8 6v8.5M8 6C6.5 3 4 3.5 4.5 5c.3.8 2 1 3.5 1zM8 6c1.5-3 4-2.5 3.5-1-.3.8-2 1-3.5 1z',
  info: 'M8 1.5a6.5 6.5 0 1 0 0 13 6.5 6.5 0 1 0 0-13M8 7v4.5M8 4.8h.01',
  // Which agent a session runs and where (sessionMarks): Claude, Codex or anything else; this computer (a server is `server`).
  computer: 'M2 2.5h12v8.5H2zM5.5 14h5M8 11v3',
  agentClaude: 'M8 2v12M2 8h12M3.8 3.8l8.4 8.4M12.2 3.8l-8.4 8.4',
  agentCodex: 'M5.5 4.5L2 8l3.5 3.5M10.5 4.5L14 8l-3.5 3.5M9.2 3l-2.4 10',
  sparkle: 'M7 2l1.2 3.3L11.5 6.5 8.2 7.7 7 11 5.8 7.7 2.5 6.5l3.3-1.2zM12 9.5l.6 1.4 1.4.6-1.4.6-.6 1.4-.6-1.4-1.4-.6 1.4-.6z',
};

function icon(name, cls = '') {
  // The theme icon is a painter's palette: an outline with a thumb hole and filled paint dots (the only icon mixing
  // stroke and fill).
  if (name === 'theme') {
    return `<svg class="ic ${cls}" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linejoin="round"><path d="M8 1.9C4.5 1.9 1.8 4.6 1.8 8s2.7 6.1 6 6.1c.9 0 1.5-.6 1.5-1.3 0-.4-.2-.7-.4-1-.2-.3-.4-.6-.4-1 0-.8.6-1.3 1.4-1.3h1.7c1.9 0 3-1.3 3-3.1C14.6 4.4 11.6 1.9 8 1.9z"/><g fill="currentColor" stroke="none"><circle cx="4.9" cy="7.6" r="1"/><circle cx="6.5" cy="4.9" r="1"/><circle cx="9.6" cy="4.7" r="1"/><circle cx="11.6" cy="7" r="1"/></g></svg>`;
  }
  const filled = name === 'folder';
  return `<svg class="ic ${cls}" viewBox="0 0 16 16" fill="${filled ? 'currentColor' : 'none'}" fill-opacity="${filled ? .9 : 1}" stroke="currentColor" stroke-width="${filled ? 0 : 1.3}" stroke-linecap="round" stroke-linejoin="round"><path d="${PATHS[name]}"/></svg>`;
}
const iconEl = (name, cls) => { const t = document.createElement('template'); t.innerHTML = icon(name, cls); return t.content.firstChild; };

const store = {
  get(key, def) { try { const v = localStorage.getItem('ct.' + key); return v === null ? def : JSON.parse(v); } catch { return def; } },
  set(key, v) { localStorage.setItem('ct.' + key, JSON.stringify(v)); },
};

/**
 * The layout picked under Layout, else the default: Left (projects and sessions down the left) for a new install. A
 * copy of LlamaTree that has run before without one picked had Top, its default then, and keeps it. Saved either way,
 * so it doesn't change later.
 */
function initialNavLayout() {
  const picked = store.get('navLayout');
  if (['top', 'hybrid', 'left'].includes(picked)) return picked;
  let ranBefore = false;
  try { ranBefore = Object.keys(localStorage).some((k) => k.startsWith('ct.')); } catch { }
  const layout = ranBefore ? 'top' : 'left';
  try { store.set('navLayout', layout); } catch { }
  return layout;
}

// Terminal text (see showTermTextDialog): the font LlamaTree's terminals have unless you pick one, which then goes first.
const TERM_FONT_DEFAULT = '"Cascadia Mono", "Cascadia Code", Consolas, Menlo, "DejaVu Sans Mono", "Courier New", monospace';
/** The one of those that's on this computer, so it can be named. */
const termFontOwn = () => (termFontOwn.found ??= ['Cascadia Mono', 'Cascadia Code', 'Consolas', 'Menlo', 'DejaVu Sans Mono', 'Courier New'].find(fontInstalled) ?? 'monospace');
/** Monospaced fonts to offer; only those on this computer are listed. */
const TERM_FONTS = ['Cascadia Mono', 'Cascadia Code', 'Consolas', 'JetBrains Mono', 'Fira Code', 'Source Code Pro', 'IBM Plex Mono', 'Hack',
  'SF Mono', 'Menlo', 'Monaco', 'DejaVu Sans Mono', 'Ubuntu Mono', 'Liberation Mono', 'Lucida Console', 'Courier New'];
const FONT_MIN = 8, FONT_MAX = 28, FONT_DEFAULT = 14;
const LINE_HEIGHTS = [1, 1.1, 1.2, 1.3, 1.4, 1.5, 1.6];
const clampFontSize = (n) => Math.max(FONT_MIN, Math.min(FONT_MAX, Math.round(+n) || FONT_DEFAULT));
const clampLineHeight = (n) => Math.max(1, Math.min(1.6, Math.round(+n * 10) / 10 || 1));
/** A font typed in, as kept: its name (or names, with commas), without quotes or anything else CSS would read. */
const cleanTermFont = (v) => String(v ?? '').replace(/["'\\;{}()<>]/g, '').split(',').map((f) => f.trim()).filter(Boolean).join(', ').slice(0, 80);
const termFontNames = () => state.termFont.split(',').map((f) => f.trim()).filter(Boolean);
/** The terminals' font-family: the font picked, then LlamaTree's own, so a missing font or glyph still has one. */
const termFontFamily = () => [...termFontNames().map((f) => `"${f}"`), TERM_FONT_DEFAULT].join(', ');

function debounce(fn, ms) {
  let t;
  return (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); };
}

function relTime(iso) {
  const d = new Date(iso), s = (Date.now() - d) / 1000;
  if (s < 60) return 'just now';
  if (s < 3600) return `${Math.floor(s / 60)} min ago`;
  if (s < 86400) return `${Math.floor(s / 3600)} hr ago`;
  if (s < 86400 * 7) return Math.floor(s / 86400) === 1 ? '1 day ago' : `${Math.floor(s / 86400)} days ago`;
  return d.toLocaleDateString();
}

function toast(message, isError = false, ms = isError ? 7000 : 3500) {
  const el = h('div', { class: 'toast' + (isError ? ' error' : '') }, message);
  $('#toastHost').append(el);
  setTimeout(() => el.remove(), ms);
  return el;
}

// ------------------------------------------------------------------ host bridge

// Windows: WebView2's bridge. macOS and Linux: Photino's (window.external), which every frame can reach, so the host only
// trusts messages that carry the token it wrote into this page as it served it (taken out of the page straight away).
const PHOTINO = typeof window.external?.sendMessage === 'function';
const host = PHOTINO ? photinoBridge() : window.chrome.webview;

function photinoBridge() {
  const listeners = [];
  const meta = document.querySelector('meta[name="llamatree-bridge"]');
  const token = meta?.content ?? '';
  meta?.remove();
  window.external.receiveMessage((text) => {
    const data = JSON.parse(text);
    for (const fn of listeners) fn({ data });
  });
  return {
    postMessage: (m) => window.external.sendMessage(JSON.stringify({ ...m, bridgeToken: token })),
    addEventListener: (type, fn) => { if (type === 'message') listeners.push(fn); },
  };
}

/** macOS: ⌘ does what Ctrl does elsewhere (app shortcuts, copy and paste); Ctrl still goes to the terminal as itself. */
const IS_MAC = /Mac/i.test(navigator.platform || navigator.userAgent);
const IS_LINUX = !IS_MAC && /Linux/i.test(navigator.platform || navigator.userAgent);
const FILE_MANAGER = IS_MAC ? 'Finder' : IS_LINUX ? 'Files' : 'File Explorer';
/** The operating system by name, for text that would otherwise say Windows to a Mac or Linux user. */
const OS_NAME = IS_MAC ? 'macOS' : IS_LINUX ? 'Linux' : 'Windows';
const OS_SETTINGS = IS_MAC ? 'System Settings' : IS_LINUX ? 'your system settings' : 'Windows Settings';

// A Mac app gets ⌘C, ⌘V, ⌘X, ⌘A and ⌘Z in text fields from its Edit menu, which a Photino window may not have, so
// the page does them itself (the terminal has its own, see terminalKey).
if (IS_MAC && PHOTINO) {
  document.addEventListener('keydown', (e) => {
    const field = e.target;
    if (!e.metaKey || e.ctrlKey || e.altKey || !(field instanceof HTMLInputElement || field instanceof HTMLTextAreaElement)) return;
    if (field.closest('.xterm, .monaco-editor')) return;   // they handle their own
    const key = e.key.toLowerCase();
    if (key === 'v') {
      e.preventDefault();
      readClipboardText().then((text) => {
        if (!text) return;
        field.setRangeText(text, field.selectionStart ?? field.value.length, field.selectionEnd ?? field.value.length, 'end');
        field.dispatchEvent(new Event('input', { bubbles: true }));
      }, () => {});
    } else if (key === 'c' || key === 'x') {
      e.preventDefault();
      document.execCommand(key === 'c' ? 'copy' : 'cut');
    } else if (key === 'a') {
      e.preventDefault();
      field.select();
    } else if (key === 'z') {
      e.preventDefault();
      document.execCommand(e.shiftKey ? 'redo' : 'undo');
    }
  }, true);
}
let reqSeq = 0;
const pending = new Map();
const post = (msg) => host.postMessage(msg);

function request(type, payload = {}) {
  const reqId = ++reqSeq;
  return new Promise((resolve, reject) => {
    pending.set(reqId, { resolve, reject, session: payload.id });
    post({ type, reqId, ...payload });
  });
}

/** As request, with files sent along: WebView2 hands the host their paths (see MainForm's DroppedFiles). */
function requestWithFiles(type, files) {
  const reqId = ++reqSeq;
  return new Promise((resolve, reject) => {
    pending.set(reqId, { resolve, reject });
    try {
      host.postMessageWithAdditionalObjects({ type, reqId }, files);
    } catch (err) {
      pending.delete(reqId);
      reject(err);
    }
  });
}

// A file dropped anywhere but a terminal (see dropOnTerminal) would otherwise replace the page: refused. Text dragged
// into a text box still goes in as usual.
const refuseDrop = (e) => e.dataTransfer?.types.includes('Files') || !e.target.closest?.('input, textarea, [contenteditable]');
window.addEventListener('dragover', (e) => {
  if (e.defaultPrevented || !refuseDrop(e)) return;
  e.preventDefault();
  e.dataTransfer.dropEffect = 'none';
});
window.addEventListener('drop', (e) => { if (!e.defaultPrevented && refuseDrop(e)) e.preventDefault(); });

/** The clipboard's text. On macOS and Linux the app reads it: WebKit asks first (macOS) or refuses (Linux) when a page does. */
function readClipboardText() {
  return PHOTINO ? request('clipboard.text').then((text) => text ?? '') : navigator.clipboard.readText();
}

host.addEventListener('message', (e) => {
  const m = e.data;
  switch (m.type) {
    case 'accent': {
      accent.palette = m.palette;
      const before = themeName();
      theme.windowsLight = m.lightApps ?? null;
      applyTheme(before);
      break;
    }
    case 'reply': {
      const p = pending.get(m.reqId);
      if (!p) return;
      pending.delete(m.reqId);
      if (m.ok) { p.resolve(m.result); break; }
      // Refused until the person trusts the repository's own settings: the question shows again above Git Changes.
      if (m.code === 'needsTrust') askRepoTrust(state.byId.get(p.session));
      p.reject(Object.assign(new Error(m.error), { code: m.code }));
      break;
    }
    case 'teams': onTeams(m.teams || []); break;
    case 'engineering': onEngineering(m); break;
    case 'workflows': onWorkflows(m); break;
    case 'workflow.draft': openWorkflowDesigner(m.workflow, { draft: true, session: state.byId.get(m.session) }); break;   // an agent's workflow_design
    case 'sessions': state.agents = m.agents || state.agents; state.suggestFallback = m.suggestFallback || state.suggestFallback; setServers(m.servers); syncSessions(m.sessions, m.projects || []); break;
    case 'servers': setServers(m.servers); break;
    case 'output': onOutput(m.id, m.data); break;
    case 'replay': onReplay(m.id, m.data); break;
    case 'closeRequested': onCloseRequested(); break;
    case 'host.failed': onHostFailed(m); break;
    case 'host.reconnecting': onReconnecting(m); break;
    case 'machine': onMachine(m); break;
    case 'window.active': windowActive = !!m.active; break;
    case 'notification.clicked': onNotificationClicked(m.id); break;
    case 'servers.tooMany': toast(`${m.server} has more than ${m.shown} sessions (${m.listed}). Only ${m.shown} of them are shown here.`, true); break;
    case 'files.opened': toast(`Opened a read-only copy of ${m.name} from ${m.server}. Changes to it aren’t saved on the server: edit the file there, through the session.`); break;
    case 'files.browse': browseServerFolder(m.path, m.select, m.server); break;
    case 'fileProblem': toast(m.text, true, 20000); break;   // a damaged file of the app's, set aside (JsonFile)
    case 'exited': onExited(m.id, m.code, m.lent); break;
    case 'git.status': onGitStatus(m); break;
    case 'panels': onPanels(m); break;
    case 'typePrompt': if (m.send) controlPrompt(m.id, m.text); else typePrompt(m.id, m.text); break;   // send: a team's hand-off or briefing
    case 'newConversations': showNewConversations(m.ids); break;
    case 'relay': relayChanged(m.state); break;
    case 'relay.ask': askRelay(m.from, m.to); break;
    case 'relay.message': onRelayMessage(m); break;
    case 'control': controlChanged(m.state); break;
    case 'control.ask': askSpawn(m.request); break;
    case 'control.settled': spawnSettled(m.id); break;
    case 'agent.ready': { const s = state.byId.get(m.id); if (s) s.readyAt = performance.now(); break; }
    // What an agent that serves its own API (OpenCode) is doing, read from it by the host: as if it had said so in OSC 7501.
    case 'agent.state': { const s = state.byId.get(m.id); if (s?.running) reportState(s, m.state); break; }
    // restart: a stopped session an agent starts again (start_session with the conversation it holds), as Enter in it
    // would; or a team's collaborator given its next step after it had stopped.
    // Not while a start of it is still on its way: the host's restart would stop the process that one started.
    case 'control.start': { const s = state.byId.get(m.id); if (s && !s.started) startSession(s); else if (s && m.restart && !s.running && !s.startPending) restartSession(s); break; }
    case 'control.prompt': controlPrompt(m.id, m.text); break;
    case 'plugins.grants': applyGrants(m.grants); break;
    case 'plugins.changed': loadPlugins().then(() => renderGit()); break;   // a server's plugins arrived or changed
  }
});

// ------------------------------------------------------------------ state

/**
 * Messages between sessions (RelayHub on the host): the rules (from, to: a session id, 'project' or '*', decision),
 * whether they're paused, what waits for your answer ({ from, to, count }), each session's unread count, and the
 * sessions to tell they have messages once they're idle. Up here, as tile code reads it.
 */
const relay = { paused: false, rules: [], waiting: [], unread: {}, logVersion: 0, told: {}, from: {}, asks: [], asking: null };

/**
 * Sessions starting and driving others (SessionControl on the host): the rules ({ ability: 'spawn' | 'answer', scope:
 * a session id, 'project:<id>' or '*', decision }), the requests to start a session waiting for your answer, and the
 * state of each session last told to the host.
 */
const control = { rules: [], pending: [], logVersion: 0, asking: null, told: {} };

/** The saved views; a single view kept before there could be several becomes the first. */
function loadViews() {
  const views = store.get('sideViews', null);
  if (Array.isArray(views)) return views.filter((v) => v && Array.isArray(v.ids) && v.ids.length > 1);
  const one = store.get('sideView', null);
  return one?.ids?.length > 1 ? [{ id: newViewId(), name: null, ids: one.ids, focus: one.focus, shapes: {}, splits: {} }] : [];
}
function newViewId() { return 'v' + Date.now().toString(36) + Math.random().toString(36).slice(2, 6); }

const state = {
  sessions: [],              // ordered session objects
  workflows: [],             // the workflows a session can run: LlamaTree's own (builtIn), then those designed here
  workflowLimits: null,      // how long a workflow's names and texts may be, and how many steps and participants (the host's Workflow)
  teams: new Map(),          // lead session id -> its team (its workflow, the place it has reached, its members), as the host tells it
  engineering: false,        // whether engineering runs (a preview) can be started in this profile
  runs: new Map(),           // lead session id -> the engineering run it leads, as the host tells it (EngineeringBoard.Page)
  runLimits: null,           // how long a run's goal, answers and reasons may be
  agents: [],                // the coding agents the host knows (AgentProfile.Describe): id, name, programs, choosesId, follows, …
  byId: new Map(),
  expandedId: null,          // the open session with the keyboard: one of paneIds, or null on the tiles
  paneIds: [],               // the sessions open as terminals: one full-size, or up to MAX_PANES side by side
  paneShapes: store.get('paneShapes', {}),   // the shape last picked for each number of sessions: a new view's to start with
  // The side-by-side views, each kept behind its tab while you're elsewhere and across restarts (see viewTab):
  // { id, name (null: named after its sessions), ids, focus, shapes: { n: shape id }, splits: { shape key: shares } }.
  views: loadViews(),
  viewId: null,              // the view showing, while sessions are side by side
  paneZoom: null,            // side by side, the session filling the area for now (zoomPane), or null
  paneRects: new Map(),      // where each open session's tile is in the terminal area (see layout)
  projectViewOf: null,       // the project whose Project view is showing: a place of its own, with no session open
  currentId: store.get('currentId', null),   // session shown in the Git panel
  gitVisible: store.get('gitVisible', true),
  // Git Repository's graph: 'main' (the base branch's own line, drilled into branch by branch; the current branch's
  // history when there's no base branch) or 'all' (everything at once). A stored 'current', from before, is 'main'.
  graphScope: store.get('repoScope') === 'all' ? 'all' : 'main',
  repoView: store.get('repoView', 'graph') === 'inflight' ? 'inflight' : 'graph',   // Git Repository: the Graph or In flight
  hiddenGitTabs: new Set(store.get('hiddenGitTabs', [])),   // 'changes' and/or 'repo', turned off in the side panel's ▾
  gitWidth: store.get('gitWidth', 400),
  panels: [],                // shown by Claude through the app's MCP server (their tabs live in the dock)
  panelsLoaded: false,       // until the host sends them, saved panel tabs keep their place
  fontSize: clampFontSize(store.get('fontSize', FONT_DEFAULT)),
  paneFontSize: store.get('paneFontSize', null),   // side by side's own text size, or null for the same as fontSize
  termFont: cleanTermFont(store.get('termFont', '')),               // the terminals' font, or '' for the app's own (see Terminal text)
  termLineHeight: clampLineHeight(store.get('termLineHeight', 1)),   // their line spacing: 1 to 1.6
  surface: { w: 0, h: 0 },
  projects: [],                                        // [{ id, name }] in display order
  hiddenProjects: new Set(store.get('hiddenProjects', [])),   // hidden rather than shown, so new projects start visible
  // Where projects and sessions go (see NAV_LAYOUTS): 'top', 'hybrid' (projects on the left) or 'left' (both, as a tree).
  navLayout: initialNavLayout(),
  navWidth: store.get('navWidth', 230),
  navBranches: store.get('navBranches', true),   // each session's branch beneath its name, down the left
  // In the Top layout, projects as tabs (a click shows only that project) rather than as filters to tick.
  projectTabs: store.get('projectTabs', false),
  // Projects (and Unknown) taken off the tab row into its ▾ list. Unpinned rather than pinned, so new projects start pinned.
  unpinnedProjects: new Set(store.get('unpinnedProjects', [])),
  // Sessions whose started sessions are folded away beneath them in the list down the left (see renderNav).
  collapsedStarters: new Set(store.get('collapsedStarters', [])),
};

// ------------------------------------------------------------------ projects: which sessions are visible

/**
 * The "No project" group: sessions with no project, shown and hidden like a project of their own. Its id is kept from
 * when it was called Unknown, as stored hidden and unpinned projects name it.
 */
const UNKNOWN = '__unknown__';
const UNKNOWN_NAME = 'No project';

const projectIndex = (s) => {
  const i = state.projects.findIndex((p) => p.id === s.project);
  return i < 0 ? state.projects.length : i;   // no project (or one that no longer exists) sorts last, as Unknown
};

/** The group a session is shown and counted under: its project, or Unknown. */
const groupOf = (s) => (projectIndex(s) === state.projects.length ? UNKNOWN : s.project);

// With no projects the bar has nothing to untick (Unknown isn't shown), so nothing may be hidden either.
const isVisible = (s) => state.projects.length === 0 || !state.hiddenProjects.has(groupOf(s));

/** Every toggleable group id, Unknown last. */
const allGroups = () => [...state.projects.map((p) => p.id), UNKNOWN];

const projectOf = (s) => state.projects.find((p) => p.id === s.project) || null;

const PROJECT_COLORS = ['#4f9cf5', '#e8a23b', '#5cc48a', '#d16fd6', '#e5675f', '#47c1c9', '#c9b641', '#9b8cf0'];

/** The automatic colour, from the id rather than the position, so reordering or renaming never changes it. */
function autoProjectColor(id) {
  let hash = 0;
  for (const c of id) hash = (hash * 31 + c.charCodeAt(0)) >>> 0;
  return PROJECT_COLORS[hash % PROJECT_COLORS.length];
}

/**
 * A colour from the host as it may go into a style: a #rgb, #rgba, #rrggbb or #rrggbbaa, or null for anything else. A
 * server's host (in a --remote window) sends what it likes, and these go into style text, where more would be more CSS.
 */
const cssColor = (c) => typeof c === 'string' && /^#(?:[0-9a-f]{3,4}|[0-9a-f]{6}|[0-9a-f]{8})$/i.test(c) ? c : null;

/** The project's chosen colour (the host only ever sends #rrggbb), or its automatic one. */
const projectColor = (p) => cssColor(p.color) || autoProjectColor(p.id);

/** An agent's colours (AgentProfile.Color) as a style, or null when it has none (or they aren't colours). */
const agentStyle = (a) => {
  const dark = cssColor(a?.color?.dark), light = cssColor(a?.color?.light);
  return dark && light ? `--agent-dark: ${dark}; --agent-light: ${light}` : null;
};

/** A coloured tag naming the session's project; sessions in Unknown have none. */
function projectTag(s) {
  const p = projectOf(s);
  if (!p) return null;
  return h('span', { class: 'proj-tag', style: `--proj:${projectColor(p)}`, title: `Project: ${p.name}` }, p.name);
}

// ---- telling the terminals apart
//
// So you type in the one you meant: each session has a colour (its own, else its project's), on its name strip under
// the terminal, its cursor and its border while it has the keyboard; the panes side by side that don't have it are dimmed;
// and its name shows for a moment when the keyboard moves to it. Each of those but the colour can be turned off (Theme menu).

/** The session's colour: its own, else its project's; null for one in Unknown with none (the accent colour then). */
const sessionColor = (s) => s.color ?? (projectOf(s) ? projectColor(projectOf(s)) : null);

/**
 * A session with a colour of its own has a stripe in it on its tab, its row down the left and its line in a view, to
 * match its pane. Not one in its project's colour: its project's group and tag already show that.
 */
const ownColorClass = (s) => (s.color ? ' own-color' : '');
const ownColorStyle = (s) => (s.color ? `--own:${s.color}` : null);

/** The colours a session can pick (Colour ▸), named. */
const COLOR_NAMES = ['Blue', 'Amber', 'Green', 'Pink', 'Red', 'Teal', 'Yellow', 'Violet'];

const cues = {
  strip: store.get('cueStrip', true),   // the name strip under each open terminal
  dim: store.get('cueDim', true),       // side by side, the panes without the keyboard dimmed
  flash: store.get('cueFlash', true),   // the name shown for a moment when the keyboard moves to another session
};
function applyCues() {
  document.documentElement.toggleAttribute('data-name-strip', cues.strip);
  document.documentElement.toggleAttribute('data-dim-panes', cues.dim);
}
applyCues();
function setCue(name, on) {
  cues[name] = on;
  store.set('cue' + name[0].toUpperCase() + name.slice(1), on);
  applyCues();
  layout(true);   // the strip takes its height from the terminal, or gives it back
}

/** The strip's height under each open terminal, when it's on. */
const stripH = () => (cues.strip ? STRIP_H : 0);

/** Puts the session's colour on its tile (strip and border) and cursor, when it has changed. */
function applySessionColor(s) {
  const c = sessionColor(s);
  if (s.shownColor === c) return;
  s.shownColor = c;
  if (c) s.tile.style.setProperty('--session', c); else s.tile.style.removeProperty('--session');
  if (s.term) dressCursor(s);
}

/** The strip under an open terminal: its colour, name, project and branch, and, side by side, which one you're typing in. */
/**
 * The paperclip where you type, as a chat box has: images or files from anywhere on this computer, attached as dropped ones are
 * (see attachFiles). It sits on the line you type on, at its end (placeAttach). Where the terminal shows no input box
 * (Codex, a shell, or scrolled away from it) it's at the start of the name strip under the terminal, or in the header
 * when the strip is off.
 */
function attachButton(s) {
  return s.running && h('button', {
    class: 'attach-btn', title: 'Attach images or files: pick them, and their paths are pasted where you type (Claude Code and Codex attach an image)',
    onmousedown: (e) => e.preventDefault(),   // keep the keyboard in the terminal
    onclick: () => attachFiles(s),
  }, iconEl('paperclip'), 'Attach');
}

function renderStrip(s) {
  const p = projectOf(s), gs = gitSummary(s);
  fill(s.strip,
    attachButton(s),
    h('span', { class: 'strip-dot' }),
    h('span', { class: 'strip-name' }, s.name),
    p && h('span', { class: 'strip-sub' }, p.name),
    gs && h('span', { class: 'strip-sub' }, iconEl('branch'), gs.branch),
    h('span', { class: 'strip-asking' }, 'needs your answer'),   // shown while it's asking (.tile.asking)
    h('span', { class: 'strip-typing' }, 'typing here'),
  );
  s.strip.title = `${s.name}: right-click for its options, including its colour`;
}

/** Shows the session's name in its terminal for a moment: the keyboard has just moved to it. */
function flashName(s) {
  for (const el of document.querySelectorAll('.name-flash')) el.remove();   // only where the keyboard is now
  const el = h('div', { class: 'name-flash' }, h('span', { class: 'strip-dot' }), s.name);
  el.addEventListener('animationend', () => el.remove());
  s.body.append(el);
}

/** Colour ▸ in a session's menu: its project's, a named colour, or one of your own (Edit session). */
function sessionColorItem(s) {
  const dot = (c) => h('span', { class: 'accent-dot', style: c ? `background:${c}` : 'background:var(--accent-strong)' });
  const set = (color) => request('updateSession', { id: s.id, color }).catch((e) => toast(e.message, true));
  const p = projectOf(s);
  return {
    label: 'Colour', icon: dot(sessionColor(s)), submenu: [
      { icon: dot(p ? projectColor(p) : null), label: p ? `${p.name}’s (the project’s)` : 'None (the accent colour)', checked: !s.color, action: () => set('') },
      '-',
      ...PROJECT_COLORS.map((c, i) => ({ icon: dot(c), label: COLOR_NAMES[i], checked: s.color === c, action: () => set(c) })),
      { label: 'Your own…', checked: !!s.color && !PROJECT_COLORS.includes(s.color), action: () => showEditDialog(s, 'color') },
    ],
  };
}

/**
 * Visible sessions, grouped by project in project order (no project last), pinned ones first in their group, keeping
 * their own order otherwise, except that a session another started (start_session) comes straight after the one that
 * started it, and its siblings.
 */
function visibleSessions() {
  return nestStarted(state.sessions
    .map((s, i) => ({ s, i }))
    .filter(({ s }) => isVisible(s))
    .sort((a, b) => projectIndex(a.s) - projectIndex(b.s) || b.s.pinned - a.s.pinned || a.i - b.i)
    .map(({ s }) => s));
}

/**
 * The sessions with each one another started moved beneath the one that started it, and its `nestDepth` set: how many
 * levels down it is (0 for one you made). Only beneath a starter that's in the list and in the same project, so a
 * session never leaves its project's group; one whose starter is hidden or gone stays where it was. Also sets
 * `nestParent`, the id of the one it's beneath (null at the top), and `nestKids`, how many sit directly beneath it.
 */
function nestStarted(list) {
  const shown = new Map(list.map((s) => [s.id, s]));
  const starterOf = (s) => {
    const by = s.startedBy && shown.get(s.startedBy);
    return by && by !== s && groupOf(by) === groupOf(s) ? by : null;
  };
  const children = new Map();
  for (const s of list) { const by = starterOf(s); if (by) children.set(by.id, [...(children.get(by.id) ?? []), s]); }
  const out = [], placed = new Set();
  const place = (s, depth, parent) => {
    if (placed.has(s.id)) return;
    placed.add(s.id);
    s.nestDepth = depth;
    s.nestParent = parent;
    s.nestKids = 0;
    out.push(s);
    for (const c of children.get(s.id) ?? []) { if (!placed.has(c.id)) s.nestKids++; place(c, depth + 1, s.id); }
  };
  for (const s of list) if (!starterOf(s)) place(s, 0, null);
  for (const s of list) place(s, 0, null);   // only ever a loop of starters (each started by another of them): left as they were
  return out;
}

/** Whether a session is folded away beneath a collapsed starter (one above it in nestStarted's tree). */
function foldedAway(s) {
  for (let up = s.nestParent, seen = 0; up && seen < 64; up = state.byId.get(up)?.nestParent, seen++)
    if (state.collapsedStarters.has(up)) return true;
  return false;
}

/** The sessions beneath a starter in nestStarted's tree, however far down. */
function nestedUnder(s) {
  return state.sessions.filter((x) => {
    for (let up = x.nestParent, seen = 0; up && seen < 64; up = state.byId.get(up)?.nestParent, seen++) if (up === s.id) return true;
    return false;
  });
}

/** Folds a starter's sessions away beneath it in the list down the left, or shows them again. */
function toggleStarter(id) {
  const set = state.collapsedStarters;
  if (!set.delete(id)) set.add(id);
  for (const x of [...set]) if (!state.byId.has(x)) set.delete(x);   // sessions since closed
  store.set('collapsedStarters', [...set]);
  renderNav();
}

/**
 * On a collapsed starter's row: how many sessions are folded beneath it, with the dot of one that asks or works and a
 * count of those waiting for you, so a folded session still gets noticed.
 */
function nestFold(s) {
  const under = nestedUnder(s).filter(isVisible);
  const waiting = under.filter(waitingForYou).length;
  return h('span', { class: 'nest-fold', 'data-id': s.id, title: `${under.length} session${under.length === 1 ? '' : 's'} started from here, folded away` },
    `+${under.length}`, projectDot(under),
    waiting ? h('span', { class: 'badge', title: `${waiting} waiting for you` }, String(waiting)) : null);
}

/** Refreshes the folded counts on collapsed starters after a session's status changes. */
function updateNestFolds() {
  for (const el of document.querySelectorAll('#navList .nest-fold')) {
    const s = state.byId.get(el.dataset.id);
    if (!s) continue;
    const next = nestFold(s);
    // The same dot and count stay, so the dot's animation isn't restarted on every update.
    if (next.outerHTML !== el.outerHTML) { el.replaceWith(next); syncStatus(next); }
  }
}

function saveHiddenProjects() {
  store.set('hiddenProjects', [...state.hiddenProjects]);
}

/** Applies a change in which sessions are visible: a hidden session can't stay open or be the Git panel's. */
function applyProjectFilter(instant = false) {
  const shown = visibleSessions();
  dropPanes((id) => shown.some((s) => s.id === id));
  // The view showing keeps the sessions its hidden projects took off the screen (see saveView): while what's open is
  // still all its own, a project shown again puts them back, so the view is whole again rather than one session on its
  // own or a part of it, its tab and menu out of step with the screen.
  // That includes all of its sessions having gone (nothing open since; going to the tiles or opening another forgets it).
  const v = viewById(state.viewId);
  if (v && state.paneIds.every((id) => v.ids.includes(id))) {
    const want = viewMembers(v).filter(isVisible).map((x) => x.id);
    if (want.length > 1 && want.length > state.paneIds.length) openPanes(want, state.expandedId, v.id);
  }
  if (shown.length && !shown.some((s) => s.id === state.currentId)) {
    state.currentId = shown[0].id;
    store.set('currentId', state.currentId);
  }
  const anySessions = state.sessions.length > 0;
  $('#empty').hidden = shown.length > 0;
  $('#empty .empty-title').textContent = anySessions ? 'No sessions in the selected projects' : 'No sessions yet';
  $('#empty .empty-sub').textContent = anySessions
    ? `${tabbedProjects() ? 'Pick' : 'Tick'} a project ${state.navLayout === 'top' ? 'above' : 'on the left'} (${UNKNOWN_NAME} holds sessions with no project), or choose All.`
    : 'Add a session for each worktree you want Claude to work in.';
  renderWelcome(!anySessions);
  layout(instant);
  for (const s of state.sessions) renderTileHeader(s);
  renderProjectBar();
  renderSessionTabs();
  syncDocTabs();   // the current session, and so the project whose tabs are shown, may have changed
  renderSessionPicker();
  renderGit();
}

function showOnlyProject(id) {
  state.hiddenProjects = new Set(allGroups().filter((g) => g !== id));
  saveHiddenProjects();
  applyProjectFilter();
}

function toggleProject(id) {
  state.hiddenProjects.has(id) ? state.hiddenProjects.delete(id) : state.hiddenProjects.add(id);
  saveHiddenProjects();
  applyProjectFilter();
}

function showAllProjects() {
  state.hiddenProjects.clear();
  saveHiddenProjects();
  applyProjectFilter();
}

/** Hides every project, Unknown included. */
function hideAllProjects() {
  state.hiddenProjects = new Set(allGroups());
  saveHiddenProjects();
  applyProjectFilter();
}

/**
 * The project row: per project a checkbox (show or hide it alongside the others) and its name (show only it), with a
 * count of its sessions waiting for you and a dot while any of them is asking you something or working, so a hidden
 * project still gets noticed.
 */
function renderProjectBar() {
  const bar = $('#projectTabs');   // the grid button sits before it in the same row and is left alone
  $('#projectBar').classList.toggle('tabbed', tabbedProjects());   // tabs sit on the row's bottom edge (see app.css)
  if (state.navLayout !== 'top') { bar.replaceChildren(); renderNav(); return; }   // the projects are on the left
  const groups = projectGroups();
  fill(bar,
    h('span', { class: 'project-bar-label' }, 'Projects'),
    tabbedProjects() ? projectTabRow(groups) : [...groups.map((p) => projectTab(p)), ...projectAllButtons(groups)],
    projectAddButton(),
  );
  syncStatus(bar);
}

// ------------------------------------------------------------------ projects as tabs (Top layout)

/** Projects shown as tabs rather than filters: an option of the Top layout only, and only once there are projects. */
const tabbedProjects = () => state.projectTabs && state.navLayout === 'top' && state.projects.length > 0;
const isPinned = (id) => !state.unpinnedProjects.has(id);
const groupMembers = (id) => state.sessions.filter((s) => groupOf(s) === id);
// The groups on screen: Unknown only while it has sessions (see projectGroups), so a hidden empty one doesn't count.
const listedGroups = () => allGroups().filter((g) => g !== UNKNOWN || groupMembers(UNKNOWN).length);
const allProjectsShown = () => listedGroups().every((g) => !state.hiddenProjects.has(g));
/** The one project shown on its own, or null when several (or none, or all) are. */
function onlyShownProject() {
  const shown = listedGroups().filter((g) => !state.hiddenProjects.has(g));
  return shown.length === 1 ? shown[0] : null;
}

/**
 * The project row as tabs: All, then the pinned projects, then any unpinned project that's being shown (a preview tab
 * with its pin showing, as Visual Studio's), then a ▾ listing the projects that aren't pinned.
 */
function projectTabRow(groups) {
  const unpinned = groups.filter((g) => !isPinned(g.id));
  return [
    h('button', { class: 'project-all' + (allProjectsShown() ? ' active' : ''), title: `Show every project, ${UNKNOWN_NAME} included`, onclick: showAllProjects }, 'All'),
    ...groups.filter((g) => isPinned(g.id) || (!state.hiddenProjects.has(g.id) && !allProjectsShown())).map((g) => projectTabbed(g)),
    unpinned.length ? projectMoreButton(unpinned) : null,
  ];
}

/**
 * A project as a tab: a click shows only it (again, all of them), Ctrl+click shows or hides it alongside the others.
 * It's active while shown, unless every project is (then All is). Its pin takes it off the row, or puts it back.
 */
function projectTabbed(p) {
  const members = groupMembers(p.id);
  const waiting = members.filter(waitingForYou).length;
  const active = !state.hiddenProjects.has(p.id) && !allProjectsShown();
  const only = onlyShownProject() === p.id;
  const pinned = isPinned(p.id);
  const what = p.unknown ? 'sessions with no project' : p.name;
  return h('div', {
    class: 'project-tab tabbed' + (active ? ' shown' : '') + (p.unknown ? ' unknown' : '') + (pinned ? '' : ' preview'),
    style: p.unknown ? null : `--proj:${projectColor(p)}`,
    'data-id': p.id,
    oncontextmenu: (e) => { e.preventDefault(); projectMenu(p, e.clientX, e.clientY); },
  },
  h('button', {
    class: 'project-name',
    title: `${only ? 'Back to every project' : `Show only ${what}`} · Ctrl+click to ${active ? 'hide it, keeping' : 'show it alongside'} the others\n` +
      `${members.length} session${members.length === 1 ? '' : 's'} · right-click for options`,
    onclick: (e) => (e.ctrlKey ? toggleProject(p.id) : only ? showAllProjects() : showOnlyProject(p.id)),
  }, h('span', { class: 'project-label' }, p.name),
  projectDot(members),
  waiting ? h('span', { class: 'badge', title: `${waiting} session${waiting === 1 ? '' : 's'} waiting for you` }, String(waiting)) : null),
  h('button', {
    class: 'project-pin' + (pinned ? '' : ' unpinned'),
    title: pinned ? 'Unpin: move it to the ▾ list after the tabs' : 'Pin: keep this tab on the row',
    onclick: () => setPinned(p.id, !pinned),
  }, iconEl('pin')));
}

/** The ▾ after the tabs: the projects that aren't pinned, with a dot and a count if any of their sessions want you. */
function projectMoreButton(unpinned) {
  return h('button', {
    class: 'project-more', 'aria-haspopup': 'menu',
    title: `${unpinned.length} more project${unpinned.length === 1 ? '' : 's'}, not pinned`,
    onclick: (e) => { const r = e.currentTarget.getBoundingClientRect(); projectMoreMenu(r.left, r.bottom + 2); },
  }, iconEl('chevD'), projectMoreIndicators(unpinned));
}

function projectMoreIndicators(unpinned) {
  const members = unpinned.flatMap((g) => groupMembers(g.id));
  const waiting = members.filter(waitingForYou).length;
  return [projectDot(members), waiting ? h('span', { class: 'badge', title: `${waiting} session${waiting === 1 ? '' : 's'} waiting for you` }, String(waiting)) : null];
}

/** Refreshes the ▾'s dot and count in place, as updateProjectIndicators does a tab's. */
function updateProjectMoreIndicators() {
  const more = document.querySelector('#projectTabs .project-more');
  if (!more) return;
  const want = projectMoreIndicators(projectGroups().filter((g) => !isPinned(g.id)));
  // A dot in the same state stays, so its animation isn't restarted on every update.
  const dot = more.querySelector('.dot');
  if (!want[0]) dot?.remove();
  else if (dot?.className !== want[0].className) { dot?.remove(); more.append(want[0]); syncStatus(more); }
  more.querySelector('.badge')?.remove();
  if (want[1]) more.append(want[1]);
}

function projectMoreMenu(x, y) {
  const groups = projectGroups(), only = onlyShownProject();
  const onlyGroup = only && !isPinned(only) ? groups.find((g) => g.id === only) : null;
  showMenu(x, y, [
    { header: 'Not pinned' },
    ...groups.filter((g) => !isPinned(g.id)).map((g) => {
      const waiting = groupMembers(g.id).filter(waitingForYou).length;
      return {
        icon: h('span', { class: 'accent-dot', style: `background:${g.unknown ? 'var(--text-faint)' : projectColor(g)}` }),
        checked: only === g.id || undefined,
        label: g.name,
        kbd: waiting ? `${waiting} waiting` : '',
        action: () => showOnlyProject(g.id),
      };
    }),
    '-',
    onlyGroup && { icon: 'pin', label: `Pin ${onlyGroup.name}`, action: () => setPinned(onlyGroup.id, true) },
    { icon: 'pin', label: 'Pin them all', action: pinAllProjects },
  ]);
}

function saveUnpinnedProjects() {
  store.set('unpinnedProjects', [...state.unpinnedProjects]);
}

function setPinned(id, pinned) {
  if (pinned) state.unpinnedProjects.delete(id);
  else state.unpinnedProjects.add(id);
  saveUnpinnedProjects();
  renderProjectBar();
}

function pinAllProjects() {
  state.unpinnedProjects.clear();
  saveUnpinnedProjects();
  renderProjectBar();
}

function setProjectTabs(on) {
  state.projectTabs = on;
  store.set('projectTabs', on);
  applyProjectFilter();   // the bar, and the empty grid's hint
}

/** Pin or Unpin, for a project's right-click menu while projects are tabs. */
const pinMenuItems = (id) => (!tabbedProjects() ? [] : [isPinned(id)
  ? { label: 'Unpin (move to the ▾ list)', action: () => setPinned(id, false) }
  : { label: 'Pin (keep it on the tab row)', action: () => setPinned(id, true) }]);

/** The groups the projects bar lists: the projects, then Unknown. With no projects there is nothing to toggle, so none. */
// Unknown (sessions with no project) only while it has some: it isn't a project, so there's nothing to keep it for.
const projectGroups = () => (!state.projects.length ? []
  : groupMembers(UNKNOWN).length ? [...state.projects, { id: UNKNOWN, name: UNKNOWN_NAME, unknown: true }] : state.projects);

/** A project's tab in the projects bar (or row down the left): its checkbox and its name, with `extra` at the end. */
function projectTab(p, extra = null) {
  const members = state.sessions.filter((s) => groupOf(s) === p.id);
  const waiting = members.filter(waitingForYou).length;
  const shown = !state.hiddenProjects.has(p.id);
  const what = p.unknown ? 'sessions with no project' : p.name;
  return h('div', {
    class: 'project-tab' + (shown ? ' shown' : '') + (p.unknown ? ' unknown' : ''),
    style: p.unknown ? null : `--proj:${projectColor(p)}`,
    'data-id': p.id,
    oncontextmenu: (e) => { e.preventDefault(); projectMenu(p, e.clientX, e.clientY); },
  },
  h('button', {
    class: 'project-check', role: 'checkbox', 'aria-checked': String(shown),
    title: `${shown ? 'Hide' : 'Show'} ${what}, keeping the others as they are`,
    onclick: () => toggleProject(p.id),
  }, iconEl(shown ? 'checkOn' : 'checkOff')),
  // The name toggles like the checkbox; Ctrl+click (or the right-click menu) shows only this project.
  h('button', {
    class: 'project-name',
    title: `${shown ? 'Hide' : 'Show'} ${what} · Ctrl+click to show only this\n${members.length} session${members.length === 1 ? '' : 's'} · right-click for options`,
    onclick: (e) => (e.ctrlKey ? showOnlyProject(p.id) : toggleProject(p.id)),
  }, h('span', { class: 'project-label' }, p.name),
  projectDot(members),
  waiting ? h('span', { class: 'badge', title: `${waiting} session${waiting === 1 ? '' : 's'} waiting for you` }, String(waiting)) : null),
  extra);
}

/** All and None: show or hide every project at once. */
function projectAllButtons(groups) {
  if (!groups.length) return [];
  const allShown = groups.every((g) => !state.hiddenProjects.has(g.id));
  const noneShown = groups.every((g) => state.hiddenProjects.has(g.id));
  return [
    h('button', { class: 'project-all' + (allShown ? ' active' : ''), title: `Show every project, ${UNKNOWN_NAME} included`, onclick: showAllProjects }, 'All'),
    h('button', { class: 'project-all' + (noneShown ? ' active' : ''), title: `Hide every project, ${UNKNOWN_NAME} included`, onclick: hideAllProjects }, 'None'),
  ];
}

const projectAddButton = () => h('button', { class: 'tb-btn text project-add', title: 'New project', onclick: showNewProjectDialog }, iconEl('plus'),
  state.projects.length ? 'Project' : 'New project');

/**
 * The bar down the left in the Hybrid and Left layouts: a row per project, as its tab in the Top layout's projects bar,
 * with a button for its Project view; in Left, also its visible sessions beneath it, as a tree, in place of the session
 * tab row. Rows carry the tabs' own classes (project-tab, session-tab), so what updates a tab in place finds them.
 */
function renderNav() {
  if (state.navLayout === 'top') return;
  const tree = state.navLayout === 'left';
  const groups = projectGroups();
  const all = tree ? visibleSessions() : [];
  // Sessions folded away beneath a collapsed starter aren't listed; they still have their tiles and Ctrl+1…9.
  const shown = all.filter((s) => !foldedAway(s));
  const tabOf = (s) => {
    const tab = sessionTab(s, true);
    // One another session started sits beneath it (see nestStarted).
    if (s.nestDepth > 0) {
      tab.classList.add('nested');
      tab.style.setProperty('--depth', String(s.nestDepth));
    }
    if (s.nestKids > 0) {
      const open = !state.collapsedStarters.has(s.id);
      tab.classList.add('starter');
      tab.prepend(h('button', {
        class: 'nest-toggle', 'aria-expanded': String(open),
        title: `${open ? 'Hide' : 'Show'} the sessions ${s.name} started`,
        onclick: (e) => { e.stopPropagation(); toggleStarter(s.id); },
      }, iconEl('chevD')));
      // Folded: how many beneath it, on the name's line.
      const name = !open && tab.querySelector('.tab-text .tab-name');
      if (name) { const line = h('span', { class: 'tab-line' }); name.replaceWith(line); line.append(name, nestFold(s)); }
    }
    return tab;
  };
  const rows = groups.map((p) => {
    const members = shown.filter((s) => groupOf(s) === p.id);
    // A shown project with no sessions at all still gets its +, for the first one (Unknown, not a project, doesn't).
    const empty = tree && !p.unknown && !state.hiddenProjects.has(p.id) && !groupMembers(p.id).length;
    return h('div', { class: 'nav-group' + (p.unknown ? ' unknown' : ''), style: p.unknown ? null : `--proj:${projectColor(p)}` },
      projectTab(p, h('button', {
        class: 'icon-btn small nav-view' + (projectViewShowing(p.id) ? ' active' : ''), 'data-project': p.id,
        title: 'Project view: its worktrees side by side (again to go back)',
        onclick: () => toggleProjectView(p.id),
      }, iconEl('list'))),
      (members.length > 0 || empty) && h('div', { class: 'nav-sessions' }, members.map(tabOf), sessionPlus(members, p.unknown ? 'with no project' : `in ${p.name}`, p.id)));
  });
  // No projects: in Left the sessions are still listed, as one group with no name; otherwise just what projects are for.
  if (!groups.length) {
    rows.push(tree && shown.length
      ? h('div', { class: 'nav-sessions unnamed' }, shown.map(tabOf), sessionPlus(shown, 'like these'))
      : h('div', { class: 'nav-hint' }, 'Projects group your sessions, so you can show and hide them together.'));
  }
  // In Left there's no title bar (see applyNavLayout): All sessions heads the bar, and New Session joins + Project.
  fill($('#navHead'), tree && $('#btnGrid'), h('span', { class: 'project-bar-label' }, 'Projects'), h('span', { class: 'spacer' }), projectAllButtons(groups));
  if (tree) rows.unshift(viewTabs(true));   // the side-by-side views' tabs head the list
  fill($('#navList'), rows);
  fill($('#navFoot'), tree && $('#btnAdd'), projectAddButton());
  syncStatus($('#navList'));
  if (tree) revealActive($('#navList'), '.session-tab.active');
}

function projectMenu(p, x, y) {
  if (p.unknown) {   // a group, not a project: nothing to move or delete, but it can become one
    showMenu(x, y, [
      ...projectNewSessionItems(UNKNOWN),
      ...stopProjectItems(UNKNOWN),
      '-',
      { label: 'Project view: its worktrees side by side', action: () => openProjectView(UNKNOWN) },
      '-',
      { label: 'Show only sessions with no project', action: () => showOnlyProject(UNKNOWN) },
      { label: state.hiddenProjects.has(UNKNOWN) ? 'Show alongside the others' : 'Hide', action: () => toggleProject(UNKNOWN) },
      ...pinMenuItems(UNKNOWN),
      '-',
      { label: 'Make a project of these sessions…', action: showMakeProjectDialog },
      ...pluginMenuItems('project', { project: null }, NO_PROJECT),
    ]);
    return;
  }
  const i = state.projects.indexOf(p);
  const across = state.navLayout === 'top';   // a row of tabs; down the left, a list
  showMenu(x, y, [
    ...projectNewSessionItems(p.id),
    ...stopProjectItems(p.id),
    '-',
    { label: 'Project view: its worktrees side by side', action: () => openProjectView(p.id) },
    '-',
    { label: 'Show only this project', action: () => showOnlyProject(p.id) },
    { label: state.hiddenProjects.has(p.id) ? 'Show alongside the others' : 'Hide', action: () => toggleProject(p.id) },
    ...pinMenuItems(p.id),
    '-',
    { label: 'Edit project (name, colour)…', action: () => showEditProjectDialog(p) },
    i > 0 && { label: across ? 'Move left' : 'Move up', action: () => moveProject(p, -1) },
    i < state.projects.length - 1 && { label: across ? 'Move right' : 'Move down', action: () => moveProject(p, 1) },
    '-',
    { label: 'Delete project…', danger: true, action: () => confirmDeleteProject(p) },
    ...pluginMenuItems('project', { project: p.name }, p.id),
  ]);
}

function moveProject(p, delta) {
  const ids = state.projects.map((x) => x.id);
  const i = ids.indexOf(p.id), j = i + delta;
  if (j < 0 || j >= ids.length) return;
  [ids[i], ids[j]] = [ids[j], ids[i]];
  request('projects.reorder', { ids }).catch((e) => toast(e.message, true));
}

/**
 * Name and colour for a new or existing project. The colour is null for "Automatic" (derived from the id; for a project
 * not created yet, previewed with the first palette colour) or a #rrggbb picked from the swatches or the custom picker.
 */
function projectDialog(title, initial, okLabel, onOk) {
  const name = h('input', { value: initial.name, placeholder: 'e.g. FiscFlow', spellcheck: 'false', maxlength: '60' });
  // When its agent sessions start, for those without a setting of their own (ProjectInfo.StartWithApp).
  const starts = h('select', {}, START_CHOICES.map(([value, label]) =>
    h('option', { value, selected: (initial.startWithApp || 'click') === value }, label)));
  const error = h('div', { class: 'form-error', hidden: true });
  const preview = h('span', { class: 'proj-tag' });
  const colour = colourField(initial.color, initial.id ? autoProjectColor(initial.id) : PROJECT_COLORS[0], 'Automatic', 'Use the automatic colour',
    (shown) => { preview.style.setProperty('--proj', shown); preview.textContent = name.value.trim() || 'Project'; });
  colour.el.append(preview);
  name.addEventListener('input', colour.refresh);

  const ok = async () => {
    if (!name.value.trim()) { error.hidden = false; error.textContent = 'Enter a name.'; return; }
    const startWithApp = starts.value === 'click' ? '' : starts.value;
    try { await onOk(name.value.trim(), colour.value(), startWithApp); closeModal(); } catch (e) { error.hidden = false; error.textContent = e.message; }
  };
  name.addEventListener('keydown', (e) => { if (e.key === 'Enter') ok(); });
  openModal(title, [
    field('Name', name),
    field('Colour', colour.el),
    field('Its sessions start', comboSelect(starts),
      'For its agent sessions on this computer, unless a session has its own (in New session, or its ⋯ menu › Rename / edit command…). ' + STARTS_HELP),
    error,
  ], [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), h('button', { class: 'btn primary', onclick: ok }, okLabel)]);
}

/**
 * A row of colour swatches: `autoLabel` (null, `automatic` shown), the named colours, and one of your own. `initial` is
 * the colour picked, or null for the automatic one; onShow(colour) is told the colour shown whenever it changes.
 * value() is the pick, or null for the automatic one.
 */
function colourField(initial, automatic, autoLabel, autoTitle, onShow) {
  let color = initial ?? null;
  const custom = h('input', { type: 'color', class: 'swatch-custom-input', tabindex: '-1' });
  const customBtn = h('button', { class: 'swatch swatch-custom', title: 'Your own colour…', onclick: () => custom.click() }, '…');
  const autoBtn = h('button', { class: 'swatch-auto', title: autoTitle, onclick: () => pick(null) }, autoLabel);
  const swatches = PROJECT_COLORS.map((c, i) => h('button', { class: 'swatch', style: `--swatch:${c}`, title: COLOR_NAMES[i], 'data-color': c, onclick: () => pick(c) }));
  custom.addEventListener('input', () => pick(custom.value));
  function pick(c) {
    color = c;
    const shown = c ?? automatic;
    for (const s of swatches) s.classList.toggle('selected', c !== null && s.dataset.color === c);
    const isCustom = c !== null && !PROJECT_COLORS.includes(c);
    customBtn.classList.toggle('selected', isCustom);
    customBtn.style.setProperty('--swatch', isCustom ? c : 'transparent');
    autoBtn.classList.toggle('selected', c === null);
    custom.value = shown;
    onShow?.(shown);
  }
  const el = h('div', { class: 'swatch-row' }, autoBtn, swatches, customBtn, custom);
  pick(color);
  return { el, value: () => color, refresh: () => pick(color), openCustom: () => custom.click() };
}

function showNewProjectDialog() {
  projectDialog('New project', { name: '', color: null }, 'Create', async (name, color, startWithApp) => {
    await request('projects.add', { name, color, startWithApp });
    if (!state.sessions.length) return;
    toast(`Project "${name}" created. Put sessions in it with right-click → Move to project…, or pick it when adding a session.`);
  });
}

/**
 * No project's sessions put in a new project, named for their folder when they share one. It takes the group's
 * place: hidden or unpinned if the group was.
 */
function showMakeProjectDialog() {
  const members = groupMembers(UNKNOWN);
  const folders = [...new Set(members.map((s) => leafName(s.directory)))];
  projectDialog('Make a project', { name: folders.length === 1 ? folders[0] : '', color: null }, 'Create', async (name, color, startWithApp) => {
    const id = await request('projects.add', { name, color, startWithApp, sessions: members.map((s) => s.id) });
    if (state.hiddenProjects.has(UNKNOWN)) { state.hiddenProjects.add(id); saveHiddenProjects(); }
    if (state.unpinnedProjects.has(UNKNOWN)) { state.unpinnedProjects.add(id); saveUnpinnedProjects(); }
    applyProjectFilter();
  });
}

function showEditProjectDialog(p) {
  projectDialog('Edit project', p, 'Save', (name, color, startWithApp) =>
    request('projects.rename', { id: p.id, name, color: color ?? '', startWithApp }));
}

function confirmDeleteProject(p) {
  const n = state.sessions.filter((s) => s.project === p.id).length;
  confirmDialog('Delete project',
    `Delete the project "${p.name}"?` + (n ? `\nIts ${n} session${n === 1 ? '' : 's'} will be kept and have no project, so ${n === 1 ? 'it shows' : 'they show'} with every project.` : ''),
    'Delete', true, () => request('projects.remove', { id: p.id }).catch((e) => toast(e.message, true)));
}

const PAD = 8, GAP = 8, HEADER_H = 30, STRIP_H = 22;   // STRIP_H: the name strip under an open terminal (.tile-strip)
const RAIL_W = 16;   // the conversation rail's gutter at the right of each terminal
const DEFAULT_COMMAND = 'claude';   // each new session gets a conversation of its own (the host gives it one)
// The shells a session's command box suggests after the agents: Command Prompt on Windows, zsh (macOS's own) elsewhere,
// and bash everywhere (Linux's usual shell; Git Bash or WSL's on Windows); all three for a session on a server, whose
// system the page doesn't know (as the agents' installers show every system's there). Any other shell (pwsh, fish...) is typed
// in, as any command can be.
const shellsFor = (remote) => (remote ? ['cmd', 'bash', 'zsh'] : IS_MAC || IS_LINUX ? ['bash', 'zsh'] : ['cmd', 'bash']);
const SHELL_NAMES = { cmd: 'Command Prompt (Windows)', bash: 'Bash', zsh: 'Z shell (macOS, Linux)' };
const MAX_WEBGL = 12;
const MAX_PANES = 4;          // sessions side by side
const MIN_PANE_COLS = 40;     // narrower than this an agent's output wraps badly, so another pane isn't added
const MIN_PANE_H = 180;       // px: a pane in a second row needs room for a few lines and the prompt

/** Open as a working terminal: full-size, or one of the sessions side by side. */
const isOpen = (s) => state.paneIds.includes(s.id);
const sideBySide = () => state.paneIds.length > 1;

// ------------------------------------------------------------------ theme
// System (follows Windows' app mode), Light, Dark, or a theme: a JSON file of colours, shipped in wwwroot/themes
// (Nerds) or added to the themes folder (see ThemeCatalog). The host reports Windows' app mode with the accent colour;
// until then the browser's own reading of it stands in. A theme is light or dark underneath (its base): that fills in
// every colour it leaves out, and is all Claude and plugins are told.

const theme = { pref: store.get('theme', 'system'), windowsLight: null };
// The themes the host found, and why any couldn't be loaded. The theme in use is also kept here, so it paints at once
// on the next start rather than once the host has listed the themes.
const themes = { list: [], problems: [], folder: null, names: null, last: store.get('themeLook', null) };
const BUILT_IN_THEMES = ['system', 'light', 'dark'];
/** A theme being tried on in Get themes, shown in place of the one picked until it's installed or put away (see previewTheme). */
let themePreview = null;
/** The theme file in use (or being tried on), or null for System, Light and Dark. */
const currentTheme = () => themePreview ?? (BUILT_IN_THEMES.includes(theme.pref) ? null
  : themes.list.find((t) => t.id === theme.pref) ?? (themes.last?.id === theme.pref ? themes.last : null));
const isLight = () => {
  const t = currentTheme();
  if (t) return t.base === 'light';
  return theme.pref === 'light' || (theme.pref !== 'dark' && (theme.windowsLight ?? matchMedia('(prefers-color-scheme: light)').matches));
};
const themeName = () => (isLight() ? 'light' : 'dark');

/**
 * What the theme in use paints with, or null for System, Light and Dark: its own colours, over those built from the
 * accent colour for a monochrome theme (see monochromeLook). Until the host has listed the themes, the look kept from
 * last time stands in.
 */
function themeLook() {
  const t = currentTheme();
  if (!t) return null;
  if (!themes.list.includes(t) && t !== themePreview) return t;   // the kept look
  const made = t.monochrome ? monochromeLook(accentColour(), t.base === 'light') : {};
  return {
    id: t.id, name: t.name, base: t.base, font: t.font, glow: t.glow, grid: !!t.grid, rain: !!t.rain, monochrome: t.monochrome, cursor: t.cursor ?? null, terminalBackground: t.terminalBackground ?? null, floor: t.floor ?? null, cycle: t.cycle ?? null, dots: t.dots ?? null,
    colors: { ...made.colors, ...t.colors }, terminal: { ...made.terminal, ...t.terminal }, diff: { ...made.diff, ...t.diff },
    accent: t.accent ?? made.accent ?? null,
  };
}

let themeColors = [];   // the colours the theme in use set on the page, to take off again
// The rain (a theme's "rain": true): glyphs falling down the window's floor in the accent colour, on a canvas fixed behind
// everything (see #rain in app.css); the title bar, tabs, panels and terminals are see-through over it as over the Grid.
// Each column is one drop: a bright head, a tail that fades as the canvas is washed with the floor colour each frame.
const rain = { canvas: null, ctx: null, cols: [], timer: null, colour: '#39ff6a', floor: '#000000' };
const RAIN_GLYPHS = 'ｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜﾝ0123456789Z:・"=*+-<>¦|ç';
const RAIN_CELL = 16, RAIN_MS = 70;

/** Starts the rain, or stops it and takes its canvas away. */
function digitalRain(on) {
  if (!on) {
    clearInterval(rain.timer); rain.timer = null;
    rain.canvas?.remove(); rain.canvas = rain.ctx = null; rain.cols = [];
    return;
  }
  if (rain.canvas) { rainColours(); return; }
  const canvas = h('canvas', { id: 'rain', 'aria-hidden': 'true' });
  document.body.prepend(canvas);
  rain.canvas = canvas; rain.ctx = canvas.getContext('2d');
  rainColours();
  rainSize();
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (still) { for (let i = 0; i < 60; i++) rainFrame(); return; }   // a settled picture, not a moving one
  rain.timer = setInterval(() => { if (!document.hidden) rainFrame(); }, RAIN_MS);
}

/** The rain's colours, from the theme on screen: the accent for the glyphs, the chrome for the floor it washes to. */
function rainColours() {
  const css = getComputedStyle(document.documentElement);
  rain.colour = css.getPropertyValue('--accent').trim() || '#39ff6a';
  rain.floor = css.getPropertyValue('--chrome').trim() || '#000000';
}

/** Fits the canvas to the window at the device's resolution and starts a drop in every column. */
function rainSize() {
  const { canvas, ctx } = rain;
  if (!canvas) return;
  const dpr = devicePixelRatio || 1, w = innerWidth, hgt = innerHeight;
  canvas.width = Math.round(w * dpr); canvas.height = Math.round(hgt * dpr);
  canvas.style.width = w + 'px'; canvas.style.height = hgt + 'px';
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.fillStyle = rain.floor; ctx.fillRect(0, 0, w, hgt);
  const n = Math.ceil(w / RAIN_CELL);
  rain.cols = Array.from({ length: n }, () => ({ y: -Math.random() * hgt * 1.6 / RAIN_CELL, speed: 0.4 + Math.random() * 0.8 }));   // staggered, so the columns don't all rain at once
  rain.rows = Math.ceil(hgt / RAIN_CELL);
}

function rainFrame() {
  const { ctx, canvas } = rain;
  if (!ctx) return;
  const w = canvas.clientWidth, hgt = canvas.clientHeight;
  ctx.fillStyle = rain.floor; ctx.globalAlpha = 0.16; ctx.fillRect(0, 0, w, hgt); ctx.globalAlpha = 1;   // the tails fade
  ctx.font = `${RAIN_CELL - 2}px "MS Gothic", "Cascadia Mono", Consolas, Menlo, "DejaVu Sans Mono", monospace`;
  ctx.textBaseline = 'top';
  for (let i = 0; i < rain.cols.length; i++) {
    const c = rain.cols[i];
    const y = Math.floor(c.y);
    if (y >= 0 && y < rain.rows + 1) {
      const glyph = RAIN_GLYPHS[Math.floor(Math.random() * RAIN_GLYPHS.length)];
      ctx.fillStyle = rain.colour; ctx.globalAlpha = 0.6;
      ctx.fillText(glyph, i * RAIN_CELL + 1, (y - 1) * RAIN_CELL);   // last cell: back to the accent
      ctx.fillStyle = '#ffffff'; ctx.globalAlpha = 0.8;
      ctx.fillText(RAIN_GLYPHS[Math.floor(Math.random() * RAIN_GLYPHS.length)], i * RAIN_CELL + 1, y * RAIN_CELL);   // the head, white-hot
      ctx.globalAlpha = 1;
    }
    c.y += c.speed;
    if (c.y > rain.rows + 2 && Math.random() < 0.035) { c.y = -Math.random() * 20; c.speed = 0.4 + Math.random() * 0.8; }
  }
}
addEventListener('resize', () => rainSize());

// ---- A theme's own floor ---------------------------------------------------------------------------------------------
// A theme can bring a floor of its own: a script ("floor" in its file) that draws the window's floor, as the rain does.
// That's someone else's code, so it never runs on this page. It runs in a worker inside a frame that's sandboxed with
// nothing but scripts (no same origin, so no storage, cookies or this page; no forms, popups or navigating the window),
// and the frame's page, written here, allows no network at all: no fetch, sockets, images, fonts, frames or scripts
// from anywhere. A worker has no page, so nothing in it can navigate or reach the frame's document either. And the
// floor is told nothing worth taking: the window's size, the theme's colours, whether to keep still, and how many
// sessions are in each state; never their names, folders or anything they show. It can't take the pointer or the
// keyboard (inert, and under everything), and what it sends back is only how it's doing.
// The app keeps it in check from out here: paused while the window's hidden, stopped and taken away if it stops
// answering (a script that never lets go), or if it fails, and gone altogether with Show the theme's own floor off.
const floor = { on: store.get('themeFloors', true), frame: null, script: null, failed: null, ping: 0, lastPong: 0, timer: null, paused: false, sessions: '' };
const FLOOR_COLOURS = ['accent', 'accent-strong', 'chrome', 'chrome-2', 'chrome-3', 'panel', 'panel-2', 'border', 'border-soft', 'border-strong',
  'text', 'text-dim', 'text-faint', 'text-strong', 'ok', 'working', 'attention', 'asking', 'danger', 'terminal-bg', 'link'];
const FLOOR_PING_MS = 2000, FLOOR_DEAD_MS = 7000;
/** Whether the theme's own floor is on the window: it has one, it's wanted, and it hasn't failed. */
const floorShown = (look = themeLook()) => !!(floor.on && typeof look?.floor === 'string' && look.floor && look.floor !== floor.failed);

/**
 * What runs in the floor's worker, around the theme's script: floor({ layout(ctx, info), draw(ctx, now, info), fps })
 * registers the floor; this draws it at up to its fps (30 if it doesn't say, 60 at most), lays it out again when the
 * window's size changes, draws once and stops when it's to keep still, and answers the frame's pings. Written as text:
 * it's put in the worker with the theme's script, and never runs here.
 */
const FLOOR_WORKER = `(() => {
  let handlers = null, canvas = null, ctx = null, info = null, paused = false, timer = 0, last = -1e9;
  const later = self.requestAnimationFrame ? (f) => requestAnimationFrame(f) : (f) => setTimeout(() => f(performance.now()), 16);
  const cancel = self.cancelAnimationFrame ? (t) => cancelAnimationFrame(t) : (t) => clearTimeout(t);
  self.floor = (h) => { if (!handlers && h && typeof h.draw === 'function') handlers = h; };
  const fps = () => Math.min(60, Math.max(1, Number(handlers && handlers.fps) || 30));
  const call = (name, ...args) => {
    const f = handlers && handlers[name];
    if (typeof f !== 'function') return;
    try { f.call(handlers, ctx, ...args); } catch (e) { handlers = null; postMessage({ problem: name + ': ' + (e && e.message || e) }); }
  };
  const size = () => {
    canvas.width = Math.max(1, Math.round(info.width * info.dpr));
    canvas.height = Math.max(1, Math.round(info.height * info.dpr));
    ctx.setTransform(info.dpr, 0, 0, info.dpr, 0, 0);
    call('layout', info);
  };
  const tick = (now) => {
    timer = 0;
    if (paused || !handlers) return;
    if (now - last >= 1000 / fps() - 2) { last = now; call('draw', now, info); }
    if (!info.still) timer = later(tick);
  };
  const run = () => { if (!timer && !paused) timer = later(tick); };
  addEventListener('message', (e) => {
    const m = e.data;
    if (m === 'ping') { postMessage('pong'); return; }
    if (!m || typeof m !== 'object') return;
    if (m.type === 'start' && !canvas) {
      canvas = m.canvas; ctx = canvas.getContext('2d'); info = m.info;
      if (!handlers) { postMessage({ problem: 'the script never called floor({ draw })' }); return; }
      size(); run();
    } else if (m.type === 'info' && canvas) {
      const resized = m.info.width !== info.width || m.info.height !== info.height || m.info.dpr !== info.dpr;
      info = m.info;
      if (resized) size();
      if (info.still) { last = -1e9; run(); }
    } else if (m.type === 'pause') { paused = true; if (timer) cancel(timer); timer = 0; }
    else if (m.type === 'resume') { paused = false; run(); }
  });
})();
`;

/**
 * The frame's own script (this page's code, not the theme's), run in the frame as text: it starts the worker with the
 * floor's code, hands it the canvas, passes on only start, info, pause, resume and ping, and stops the worker if it
 * fails or stops answering.
 */
function floorFrameScript(code) {
  const canvas = document.querySelector('canvas');
  let worker = null, lastPong = Date.now();
  const tell = (m) => parent.postMessage(m, '*');
  const stop = (why, detail) => { if (worker) worker.terminate(); worker = null; tell({ floor: 'stopped', why, detail: String(detail ?? '').slice(0, 300) }); };
  addEventListener('message', (e) => {
    if (e.source !== parent) return;
    const m = e.data;
    if (!m || typeof m !== 'object') return;
    if (m.type === 'start' && !worker) {
      if (typeof canvas.transferControlToOffscreen !== 'function' || typeof Worker !== 'function') { tell({ floor: 'stopped', why: 'unsupported' }); return; }
      const offscreen = canvas.transferControlToOffscreen();
      worker = new Worker(URL.createObjectURL(new Blob([code], { type: 'text/javascript' })));
      worker.onmessage = (w) => { if (w.data === 'pong') lastPong = Date.now(); else if (w.data && w.data.problem) stop('error', w.data.problem); };
      worker.onerror = (w) => { w.preventDefault(); stop('error', w.message); };
      lastPong = Date.now();
      worker.postMessage({ type: 'start', canvas: offscreen, info: m.info }, [offscreen]);
    } else if (!worker) {
      // nothing running: nothing to pass on
    } else if (m.type === 'ping') {
      if (Date.now() - lastPong > 5000) { stop('busy'); return; }
      worker.postMessage('ping');
      tell({ floor: 'pong' });
    } else if (m.type === 'info') worker.postMessage({ type: 'info', info: m.info });
    else if (m.type === 'pause' || m.type === 'resume') worker.postMessage({ type: m.type });
  });
  tell({ floor: 'ready' });
}

/**
 * The floor frame's page: a canvas, and the frame's script with the worker's code, under a policy that allows that one
 * script (by a nonce made for it), workers made from it, its one style, and nothing else from anywhere.
 */
function floorPage(script) {
  const nonce = [...crypto.getRandomValues(new Uint8Array(16))].map((b) => b.toString(16).padStart(2, '0')).join('');
  // As JSON in the script, with every < escaped, so nothing in the theme's code can end the script element.
  const code = JSON.stringify(FLOOR_WORKER + '\n' + script + '\n').replace(/</g, '\\u003c');
  return '<!doctype html><html><head><meta charset="utf-8">'
    + `<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'nonce-${nonce}'; style-src 'nonce-${nonce}'; worker-src blob:">`
    + `<style nonce="${nonce}">html,body{margin:0;height:100%;overflow:hidden;background:transparent}canvas{display:block;width:100%;height:100%}</style>`
    + `</head><body><canvas></canvas><script nonce="${nonce}">(${floorFrameScript.toString()})(${code});<\/script></body></html>`;
}

/** What the floor is told: the window's size, whether to keep still, the theme's colours, and how many sessions are in each state. */
function floorInfo() {
  const css = getComputedStyle(document.documentElement);
  return {
    width: innerWidth, height: innerHeight, dpr: devicePixelRatio || 1,
    still: matchMedia('(prefers-reduced-motion: reduce)').matches,
    colors: Object.fromEntries(FLOOR_COLOURS.map((n) => [n, css.getPropertyValue('--' + n).trim()]).filter(([, v]) => v)),
    sessions: floorSessions(),
  };
}

/** How many sessions are in each state, and in all: only counts. */
function floorSessions() {
  const counts = { working: 0, waiting: 0, asking: 0, idle: 0, stopped: 0, total: 0 };
  const names = { working: 'working', attention: 'waiting', asking: 'asking', running: 'idle', exited: 'stopped' };
  for (const s of state.sessions) {
    let cls = 'exited';
    try { cls = statusClass(s); } catch { /* one not filled in yet counts as stopped */ }
    counts[names[cls] ?? 'idle']++;
    counts.total++;
  }
  return counts;
}

const floorSend = (m) => floor.frame?.contentWindow?.postMessage(m, '*');

/** Puts the theme's floor on the window, or takes it away: when the theme has one, and Show the theme's own floor is on. */
function themeFloor(look) {
  const script = floorShown(look) ? look.floor : null;   // one that failed stays off until it's turned on again, or the next start
  if (script && script === floor.script && floor.frame) return;   // the same floor: applyTheme sends it the new colours
  floorStop();
  if (!script) return;
  floor.script = script;
  floor.lastPong = Date.now();
  floor.paused = false;
  const frame = h('iframe', { id: 'themeFloor', sandbox: 'allow-scripts', referrerpolicy: 'no-referrer', 'aria-hidden': 'true', tabindex: '-1', title: '' });
  frame.inert = true;
  frame.srcdoc = floorPage(script);
  floor.frame = frame;
  document.body.prepend(frame);
  floor.timer = setInterval(floorCheck, FLOOR_PING_MS);
}

function floorStop() {
  clearInterval(floor.timer);
  floor.timer = null;
  floor.frame?.remove();
  floor.frame = floor.script = null;
  floor.sessions = '';
}

/** Every couple of seconds: paused while the window's hidden; new counts when they change; and still answering? */
function floorCheck() {
  if (!floor.frame) return;
  if (Date.now() - floor.lastPong > FLOOR_DEAD_MS) { floorFailed('busy'); return; }
  floorPause(document.hidden);
  floorSend({ type: 'ping' });
  const counts = JSON.stringify(floorSessions());
  if (counts !== floor.sessions) { floor.sessions = counts; floorSend({ type: 'info', info: floorInfo() }); }
}

function floorPause(hidden) {
  if (!floor.frame || hidden === floor.paused) return;
  floor.paused = hidden;
  floorSend({ type: hidden ? 'pause' : 'resume' });
}

/** The floor failed or stopped answering: it's taken away, and said once. */
function floorFailed(why, detail) {
  const name = themeLook()?.name ?? 'The theme';
  floor.failed = floor.script;
  floorStop();
  markTheme();   // without it: the window's floor as the theme's colours have it
  if (why === 'unsupported') return;   // this web view can't run one: the theme's colours are on, without it
  toast(why === 'busy'
    ? `${name}'s floor stopped answering, so it's been taken away. Choose the theme again to try it once more.`
    : `${name}'s floor ran into a problem and has been taken away${detail ? `: ${detail}` : '.'}`, true);
}

addEventListener('message', (e) => {
  if (!floor.frame || e.source !== floor.frame.contentWindow) return;
  const m = e.data;
  if (!m || typeof m !== 'object') return;
  if (m.floor === 'ready') { floor.lastPong = Date.now(); floorSend({ type: 'start', info: floorInfo() }); }
  else if (m.floor === 'pong') floor.lastPong = Date.now();
  else if (m.floor === 'stopped') floorFailed(String(m.why), typeof m.detail === 'string' ? m.detail : '');
});
addEventListener('resize', () => { if (floor.frame) floorSend({ type: 'info', info: floorInfo() }); });
document.addEventListener('visibilitychange', () => floorPause(document.hidden));

/**
 * Draws a terminal's text again from scratch. The WebGL renderer keeps an image of each character on the graphics card,
 * and after the PC sleeps, a display or driver change or Remote Desktop the card can drop some of them without reporting
 * the context lost (which gl.onContextLoss handles): those characters then draw blank, most of the text missing, until
 * the images are made again.
 */
function redrawTerminal(s) {
  s.term.clearTextureAtlas();
  s.term.refresh(0, s.term.rows - 1);
}
const redrawTerminals = () => { for (const s of state.sessions) if (s.term) redrawTerminal(s); };
// Back in view, or awake again: a 5-second timer that went more than 30 seconds between ticks was asleep. (Hidden, the
// timer is slowed down, so only while showing.)
document.addEventListener('visibilitychange', () => { if (!document.hidden) redrawTerminals(); });
let wakeTick = Date.now();
setInterval(() => {
  if (!document.hidden && Date.now() - wakeTick > 30000) redrawTerminals();
  wakeTick = Date.now();
}, 5000);

/** Show the theme's own floor, on or off (kept). */
function setThemeFloors(on) {
  floor.on = on;
  store.set('themeFloors', on);
  floor.failed = null;
  markTheme();
}

// ---- Terminal background --------------------------------------------------------------------------------------------
// How solid the terminals are over the window's floor: the tile paints the terminal's background at --terminal-veil (see
// .tile in app.css). A theme that lets you see through says how solid they start ("terminalBackground": Matrix's 42 shows
// its rain, Tron's 100 starts solid), and only then is there a slider in each terminal's corner to change it. Yours is kept
// per theme, so Matrix can be nearly solid for you while Tron stays as it is. Without it the terminals are solid.
const veil = { byTheme: store.get('terminalVeil', {}) };
const veilKey = () => theme.pref;
/** The theme's own amount, 0–100, or null when it keeps the terminals solid (and has no slider). */
const veilOwn = (look = themeLook()) => (typeof look?.terminalBackground === 'number' ? look.terminalBackground : null);
/** Your amount for the theme on, 0–100, or null for the theme's own. */
function veilSetting() {
  const v = veil.byTheme?.[veilKey()];
  return typeof v === 'number' && Number.isFinite(v) ? Math.min(100, Math.max(0, Math.round(v))) : null;
}
/** The amount on the page now, 0–100. */
function veilAmount() {
  const v = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--terminal-veil'));
  return Number.isFinite(v) ? Math.min(100, Math.max(0, v)) : 100;
}
/** Whether the terminals' own canvas must be see-through: over a floor, or under a veil of less than 100%. */
const seeThrough = (look = themeLook()) => !!(look?.grid || look?.rain || floorShown(look)) || veilAmount() < 100;
/**
 * Puts the amount on the page (yours, else the theme's own; none when the theme keeps the terminals solid), marks the
 * page while the terminals are see-through, and while the theme has a slider (data-veil-slider shows it).
 */
function markVeil(look = themeLook(), value = veilSetting()) {
  const root = document.documentElement;
  const own = veilOwn(look);
  const amount = own === null ? null : value ?? own;
  if (amount === null) root.style.removeProperty('--terminal-veil');
  else root.style.setProperty('--terminal-veil', amount + '%');
  if (own === null) delete root.dataset.veilSlider;
  else root.dataset.veilSlider = '';
  if (seeThrough(look)) root.dataset.veil = '';
  else delete root.dataset.veil;
}
/** The amount on the page, every terminal dressed for it, and every tile's slider at it. */
function applyVeil(value = veilSetting()) {
  markVeil(themeLook(), value);
  for (const s of state.sessions) if (s.term) dressCursor(s);
  syncVeilSliders();
}
/**
 * The small slider in a tile's corner (see .tile-veil in app.css), shown while the theme has one. Dragging shows at once;
 * letting go keeps it for the theme on (or forgets yours, back at the theme's own). Its clicks stay its own, so they
 * don't expand the tile.
 */
function veilSlider() {
  const v = String(Math.round(veilAmount()));
  const input = h('input', { type: 'range', min: '0', max: '100', step: '1', value: v, 'aria-label': 'How solid the terminal is' });
  const out = h('span', {}, v + '%');
  input.addEventListener('input', () => applyVeil(+input.value));
  input.addEventListener('change', () => { const n = +input.value; setVeil(n === veilOwn() ? null : n); });
  const el = h('div', { class: 'tile-veil', title: "How solid the terminals are over the theme's floor, for this theme. Drag to change it." }, input, out);
  for (const type of ['pointerdown', 'mousedown', 'click', 'dblclick', 'contextmenu']) el.addEventListener(type, (e) => e.stopPropagation());
  return el;
}
/** Every tile's slider at the amount on the page. */
function syncVeilSliders() {
  const v = String(Math.round(veilAmount()));
  for (const s of state.sessions) {
    if (!s.veil) continue;
    const input = s.veil.querySelector('input');
    if (input.value !== v) input.value = v;
    s.veil.querySelector('span').textContent = v + '%';
  }
}
/** Your amount for the theme on (null takes it away), kept and shown. */
function setVeil(value) {
  if (value === null) delete veil.byTheme[veilKey()];
  else veil.byTheme[veilKey()] = value;
  store.set('terminalVeil', veil.byTheme);
  applyVeil();
}

/** Marks the page with the theme: data-theme light or dark for the stylesheet, and a theme's own colours, font and glow. */
function markTheme(look = themeLook()) {
  const root = document.documentElement;
  root.dataset.theme = themeName();
  for (const name of themeColors) root.style.removeProperty(name);
  themeColors = Object.entries(look?.colors ?? {}).map(([name, value]) => { root.style.setProperty('--' + name, value); return '--' + name; });
  if (look?.font) root.style.fontFamily = `"${look.font}", "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif`;
  else root.style.removeProperty('font-family');
  if (look?.glow) root.dataset.glow = '';
  else delete root.dataset.glow;
  if (look?.grid) root.dataset.grid = '';
  else delete root.dataset.grid;
  if (look?.rain) root.dataset.rain = '';
  else delete root.dataset.rain;
  if (floorShown(look)) root.dataset.floor = '';
  else delete root.dataset.floor;
  markVeil(look);   // after the floor is marked: whether the terminals are see-through depends on it
  digitalRain(!!look?.rain);
  themeFloor(look);
}
markTheme(themes.last?.id === theme.pref ? themes.last : null);   // the accent isn't known yet: last time's look

/** Reads the themes again (one added to the folder shows without restarting), and puts the one in use on the page. */
async function loadThemes() {
  try {
    const r = await request('themes.list');
    const before = themeName();
    Object.assign(themes, { list: r.themes, problems: r.problems, folder: r.folder, names: r.names });
    // A theme that's gone (its file deleted, or no longer valid) gives way to System, rather than living on as last time's look.
    if (!BUILT_IN_THEMES.includes(theme.pref) && !themes.list.some((t) => t.id === theme.pref)) theme.pref = 'system';
    applyTheme(before);
  }
  catch (e) { console.error('The themes could not be read', e); }
}

/** The accent colour picked in Accent colour, as #rrggbb. */
function accentColour() {
  const c = accent.choice;
  return c === 'windows' ? accent.palette?.[3] ?? '#7160e8' : /^#[0-9a-f]{6}$/i.test(c) ? c : '#7160e8';
}

/** A colour's hue (0–360), saturation and lightness (0–100). */
function hexToHsl(hex) {
  const [r, g, b] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255);
  const max = Math.max(r, g, b), min = Math.min(r, g, b), l = (max + min) / 2, d = max - min;
  if (!d) return [0, 0, l * 100];
  const s = d / (1 - Math.abs(2 * l - 1));
  const h = max === r ? ((g - b) / d) % 6 : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return [(h * 60 + 360) % 360, s * 100, l * 100];
}

/** #rrggbb for a hue, saturation and lightness (the diff editor only takes hex). */
function hslHex(h, s, l) {
  s = Math.min(100, Math.max(0, s)) / 100;
  l = Math.min(100, Math.max(0, l)) / 100;
  const k = (n) => (n + h / 30) % 12, a = s * Math.min(l, 1 - l);
  const f = (n) => Math.round((l - a * Math.max(-1, Math.min(k(n) - 3, Math.min(9 - k(n), 1)))) * 255);
  return '#' + [0, 8, 4].map((n) => f(n).toString(16).padStart(2, '0')).join('');
}

/**
 * Every colour of a monochrome theme, in shades of one hue: backgrounds near black (near white on a light base), text and
 * highlights lighter. What needs telling apart (Git's changes, the terminal's sixteen colours, added and removed lines)
 * differs in how light and how strong its shade is rather than in hue. Status is the exception (see status below).
 */
function monochromeLook(hex, light) {
  const [h, sAccent] = hexToHsl(hex);
  // A grey accent makes a grey theme; any other is held to a tint that's neither washed out nor loud.
  const sat = sAccent < 8 ? 0 : Math.min(90, Math.max(35, sAccent));
  const L = (l) => (light ? 100 - l : l);
  const bg = (l) => hslHex(h, sat * 0.5, L(l));      // backgrounds and borders: muted
  const chrome = bg(4);
  // Text and marks are picked by how well they read on the chrome, not by lightness, which reads very differently from
  // one hue to the next (a green is far brighter than a blue of the same lightness). Each level is a lightness on the
  // scale the colours below are written in, matched to a contrast ratio.
  const LEVELS = [[30, 2], [36, 3], [42, 3.6], [46, 4.2], [55, 5.8], [62, 7.5], [70, 9.5], [78, 11.5], [85, 13.5], [93, 16], [95, 17]];
  const ratioFor = (l) => {
    const i = LEVELS.findIndex(([at]) => at >= l);
    if (i <= 0) return LEVELS[Math.max(i, 0)][1];
    const [[l0, r0], [l1, r1]] = [LEVELS[i - 1], LEVELS[i]];
    return r0 + (r1 - r0) * (l - l0) / (l1 - l0);
  };
  const tone = (l, s, hue = h) => {
    const want = ratioFor(l);
    let lo = 0, hi = 100;   // lightness, searched away from the chrome until the shade reads as well as wanted
    for (let n = 0; n < 16; n++) {
      const mid = (lo + hi) / 2;
      const enough = contrast(hslHex(hue, s, light ? 100 - mid : mid), chrome) >= want;
      if (enough) hi = mid; else lo = mid;
    }
    return hslHex(hue, s, light ? 100 - hi : hi);
  };
  // A session's status is told apart by hue: shades of one hue on an 8px dot were too alike (idle, working, waiting and
  // asking came within 1.3:1 of each other). Each keeps the hue it has in the other themes, as bright as the theme's
  // marks; app.css uses them for the dots, session tabs and tiles only, so the rest stays in the one colour.
  const status = (hue) => tone(66, 75, hue);
  const fg = (l) => tone(l, sat);           // text and marks
  const pale = (l) => tone(l, sat * 0.2);   // what's taken away (removed lines, errors), nearly grey
  // The accent: a bright shade that reads on the chrome for lines, and a deep one white text reads on for fills.
  const lineL = 62;
  let strongL = 48;
  while (contrast(hslHex(h, sat, strongL), '#ffffff') < 4.5 && strongL > 5) strongL -= 2;
  return {
    accent: { line: fg(lineL), strong: hslHex(h, sat, strongL) },
    colors: {
      chrome, 'chrome-2': bg(2.6), 'chrome-3': bg(1.6), panel: bg(5.5), 'panel-2': bg(7.5), hover: bg(10), 'hover-strong': bg(14),
      border: bg(20), 'border-soft': bg(13), 'border-strong': bg(32),
      text: fg(78), 'text-dim': fg(55), 'text-faint': fg(36), 'text-strong': fg(93),
      focus: fg(lineL), select: bg(18), 'select-inactive': bg(11), 'terminal-bg': bg(2.2), 'editor-bg': bg(3),
      ok: fg(66), working: fg(72), attention: fg(84), asking: fg(95), danger: pale(70),
      'status-ok': status(170), 'status-working': status(212), 'status-attention': status(36), 'status-asking': status(330), 'danger-fill': hslHex(h, sat * 0.3, strongL),
      'st-m': fg(80), 'st-a': fg(66), 'st-d': pale(52), 'st-r': fg(88), 'st-u': fg(58),
      'info-bg': bg(9), 'info-border': bg(26), 'error-bg': bg(8), 'error-border': bg(30), 'pv-warn-bg': bg(10), 'pv-warn-border': bg(28),
      'ico-folder': fg(70), 'ico-file': fg(52), graph: fg(55),
      'ref-bg': bg(16), 'ref-fg': fg(85), 'ref-head-bg': bg(24), 'ref-head-fg': fg(93), 'ref-tag-bg': bg(12), 'ref-tag-fg': fg(75),
      'scroll-thumb': bg(20), 'scroll-thumb-hover': bg(30), 'tab-border-shown': bg(30), 'tab-border-hover': bg(40),
      tick: bg(28), 'tick-active': fg(75), 'tick-hot': fg(95), 'card-bg': bg(6), 'card-border': bg(22), bubble: bg(10),
      'code-fg': fg(82), 'code-bg': bg(1.6), well: bg(3), 'table-head': bg(9), link: fg(72), 'update-fg': fg(93),
    },
    terminal: {
      background: bg(2.2), foreground: fg(70), cursor: fg(88), cursorAccent: bg(2.2),
      selectionBackground: bg(24), selectionInactiveBackground: bg(14),
      black: bg(8), red: pale(56), green: fg(62), yellow: fg(78), blue: fg(46), magenta: fg(56), cyan: fg(70), white: fg(80),
      brightBlack: fg(36), brightRed: pale(72), brightGreen: fg(74), brightYellow: fg(88), brightBlue: fg(60), brightMagenta: fg(68), brightCyan: fg(82), brightWhite: fg(95),
      overviewRulerBorder: bg(2.2),
      scrollbarSliderBackground: bg(30) + '66', scrollbarSliderHoverBackground: bg(40) + '88', scrollbarSliderActiveBackground: fg(60) + '66',
    },
    diff: {
      background: bg(3), foreground: fg(70), lineNumber: fg(34), lineNumberActive: fg(74), selection: bg(24), cursor: fg(88),
      lineHighlightBorder: bg(9),
      insertedLine: fg(40) + '33', insertedText: fg(55) + '66', removedLine: pale(30) + '55', removedText: pale(45) + '77',
      insertedGutter: fg(40) + '66', removedGutter: pale(30) + '88', insertedOverview: fg(66) + 'cc', removedOverview: pale(50) + 'cc',
      diagonalFill: bg(16) + '80', scrollbar: bg(30) + '66',
      comment: fg(42), keyword: fg(93), string: fg(76), number: fg(85), type: fg(88),
    },
  };
}

/** The accent changed: a monochrome theme is built from it, so everything is recoloured; otherwise only the accent. */
const accentChanged = () => { if (currentTheme()?.monochrome) applyTheme(); else applyAccent(); rainColours(); };

// How the status dots move (see app.css): picked in Status dots… from the theme menu, and kept per person.
const DOT_STYLES = [
  { id: 'glow', name: 'Glow', about: 'The dots themselves light up: three dots bounce while working, waiting beats and glows, asking hops and glows.' },
  { id: 'classic', name: 'Classic', about: 'Rings round the dots: a comet spins while working, waiting pings in a ring, and an asking session’s tab lights up pink.' },
  { id: 'calm', name: 'Calm', about: 'A different shape for each state, with only slow, small motion: a ring turning, a dot fading in a ring, a pink diamond.' },
  { id: 'signal', name: 'Signal', about: 'Bold, like a device’s status light: a ring filling while working, a blinking square, a dot that shakes for your answer.' },
];
// A theme can draw its own (its "dots": see ThemeDots), shown as one more style while it's on, until you pick another
// while it's on: notThemes are the themes whose own you've put aside, and id is your style, shown with every other theme.
const dotStyle = {
  id: DOT_STYLES.some((d) => d.id === store.get('dotStyle')) ? store.get('dotStyle') : 'glow',
  notThemes: new Set(store.get('dotStyleNotThemes', [])),
};
/** The style showing: the theme's own ("theme") while it has some you haven't put aside, otherwise yours. */
const shownDotStyle = (look = themeLook()) => (look?.dots && !dotStyle.notThemes.has(look.id) ? 'theme' : dotStyle.id);
const applyDotStyle = () => { $('#app').dataset.dots = shownDotStyle(); };
applyDotStyle();

// A theme's dots name the states as its floor's counts do; the page's dots are classed by status.
const DOT_STATES = { idle: 'running', working: 'working', waiting: 'attention', asking: 'asking', stopped: 'exited' };
// "status" in a dot's shape: the colour of the state it shows.
const DOT_STATUS = { running: 'status-ok', working: 'status-working', attention: 'status-attention', asking: 'status-asking', exited: 'text-faint' };
// How a theme's dot can move (ThemeDots.Motions): the app's own animations (see @keyframes in app.css).
const DOT_MOTIONS = {
  spin: 'dot-spin 1.6s linear infinite', pulse: 'dot-fade 2s ease-in-out infinite', breathe: 'dot-breathe 2s ease-in-out infinite',
  blink: 'dot-blink 1.4s steps(1, end) infinite', beat: 'dot-beat 2.2s ease-out infinite', hop: 'dot-hop 1.6s infinite',
  shake: 'dot-shake 1.6s ease-in-out infinite',
};
let dotVars = [];   // the variables themeDots set on the page, to take off again
/**
 * Puts a theme's own dots on the page: each state's picture as an image (--dot-icon-<status>) that the stylesheet shows
 * in place of that dot when the theme's style is showing, with its motion (--dot-motion-<status>), and data-dot-icons on
 * the root listing the states that have one. The pictures are drawn by cycleSvg from checked shapes, with their colours
 * read off the page here (an image can't see the page's variables), so they're drawn again whenever the colours
 * change: with the theme, and with the accent (applyAccent).
 */
function themeDots(look = themeLook()) {
  const root = document.documentElement;
  for (const v of dotVars) root.style.removeProperty(v);
  dotVars = [];
  const set = (name, value) => { root.style.setProperty(name, value); dotVars.push(name); };
  const css = getComputedStyle(root);
  const drawn = [];
  for (const [state, cls] of Object.entries(DOT_STATES)) {
    const dot = look?.dots?.states?.[state];
    if (!dot?.image) continue;
    const colour = (v) => {
      const name = v === 'status' ? DOT_STATUS[cls] : v;
      if (typeof name === 'string' && CYCLE_HEX.test(name)) return name;
      if (typeof name !== 'string' || name === 'none' || !/^[a-z][a-z0-9-]{0,29}$/.test(name)) return 'none';
      return css.getPropertyValue('--' + name).trim() || 'none';
    };
    const svg = cycleSvg(dot.image, colour);
    svg.setAttribute('xmlns', 'http://www.w3.org/2000/svg');
    svg.setAttribute('preserveAspectRatio', 'xMidYMid meet');
    set(`--dot-icon-${cls}`, `url("data:image/svg+xml,${encodeURIComponent(new XMLSerializer().serializeToString(svg))}")`);
    if (DOT_MOTIONS[dot.motion]) set(`--dot-motion-${cls}`, DOT_MOTIONS[dot.motion]);
    drawn.push(cls);
  }
  if (drawn.length) {
    root.dataset.dotIcons = drawn.join(' ');
    const size = look.dots.size;
    set('--dot-icon-size', `${Number.isFinite(size) ? Math.min(14, Math.max(6, size)) : 10}px`);
  }
  else delete root.dataset.dotIcons;
  applyDotStyle();
}

const TERM_THEME_DARK = {
  background: '#181818', foreground: '#cccccc', cursor: '#d4d4d4', cursorAccent: '#181818',
  selectionBackground: '#264f78', selectionInactiveBackground: '#3a3d41',
  black: '#0c0c0c', red: '#c50f1f', green: '#13a10e', yellow: '#c19c00', blue: '#3b78ff', magenta: '#881798', cyan: '#3a96dd', white: '#cccccc',
  brightBlack: '#767676', brightRed: '#e74856', brightGreen: '#16c60c', brightYellow: '#f9f1a5', brightBlue: '#3b78ff', brightMagenta: '#b4009e', brightCyan: '#61d6d6', brightWhite: '#f2f2f2',
};
// Light terminals, after Visual Studio Code's light terminal palette (Claude gets its light theme to match).
const TERM_THEME_LIGHT = {
  background: '#ffffff', foreground: '#1e1e1e', cursor: '#1e1e1e', cursorAccent: '#ffffff',
  selectionBackground: '#add6ff', selectionInactiveBackground: '#e5ebf1',
  black: '#000000', red: '#cd3131', green: '#107c10', yellow: '#949800', blue: '#0451a5', magenta: '#bc05bc', cyan: '#0598bc', white: '#555555',
  brightBlack: '#666666', brightRed: '#cd3131', brightGreen: '#14ce14', brightYellow: '#b5ba00', brightBlue: '#0451a5', brightMagenta: '#bc05bc', brightCyan: '#0598bc', brightWhite: '#a5a5a5',
  // xterm's own scrollbar and its border default to dark-theme greys.
  overviewRulerBorder: '#ffffff',
  scrollbarSliderBackground: '#64646433', scrollbarSliderHoverBackground: '#64646466', scrollbarSliderActiveBackground: '#00000066',
};
/** The terminals' colours: a theme's own over its base's. */
const termTheme = (look = themeLook()) => ({ ...(isLight() ? TERM_THEME_LIGHT : TERM_THEME_DARK), ...look?.terminal });

// The light cycle (a theme's "cursor": "light-cycle"): a light cycle drawn in the terminal's cursor colour, leaving a ribbon
// of light that fades behind it as it moves, turning at right angles when it changes line. It's a layer over the terminal's
// screen. It rides a little to the right of the cursor (25 pixels, three cells wide, unless a theme's "cycle" says
// otherwise), and the cursor stays a blinking bar in the cursor colour, so you can see where you're typing and whether the
// terminal has focus; the cycle dims while it hasn't (see .cycle-head in app.css). A theme's "cycle" with an offset of 0
// makes it the cursor instead: it sits on the cursor's cell, the terminal's own cursor is hidden and the cycle blinks in its
// place. Over text it fades to a faint outline with a lit line under the cursor's cell, so what you're editing still reads.
const TRAIL_MAX = 48;        // pieces of ribbon kept at once
// The app's own cycle, written as a theme's "cycle" is (see ThemeCycle): side view, facing right, in a 24 by 16 box: two
// tall wheels with hubs, the canopy sweeping over them, the rider's back, and the white light stripe along the canopy;
// three cells wide, riding 25 pixels right of the cursor (so it never covers what you're typing), the ribbon at the
// wheels' height (11 of 16).
const cycleShape = (kind, numbers, more = {}) => ({ kind, numbers: kind === 'path' ? null : numbers, path: kind === 'path' ? numbers : null, fill: 'none', stroke: 'cursor', width: 1.6, opacity: 1, ...more });
const CYCLE_DEFAULT = {
  image: {
    viewBox: [0, 0, 24, 16],
    shapes: [
      cycleShape('circle', [5.5, 10.5, 4.6]), cycleShape('circle', [18.5, 10.5, 4.6]),
      cycleShape('circle', [5.5, 10.5, 1.3], { fill: 'cursor' }), cycleShape('circle', [18.5, 10.5, 1.3], { fill: 'cursor' }),
      cycleShape('path', 'M1.5 8 C3.5 3.6 8 2.2 12 2.6 C16.5 3 20.5 5 22.5 8.5'), cycleShape('path', 'M8.5 6.2 L10.5 3.6'), cycleShape('path', 'M9 10.5 H15'),
      cycleShape('path', 'M4 6.4 C8 3.2 15 3 20 5.8', { stroke: '#ffffff', width: 1, opacity: 0.9 }),
    ],
  },
  size: 3, offset: 25, glow: 6,
  trail: { width: 2, glow: 10, fade: 800, at: 0.69, colour: 'cursor' },
};
/** The cycle the theme on screen rides: its own picture and options (checked by ThemeCatalog), or the app's own. */
function cycleOptions(look = themeLook()) {
  const c = look?.cycle;
  if (!c) return CYCLE_DEFAULT;
  return { image: c.image ?? CYCLE_DEFAULT.image, size: c.size, offset: c.offset, glow: c.glow, trail: c.trail ?? null };
}
/** Whether the cycle is the cursor: a theme's offset of 0 puts it on the cursor's cell, where it blinks in place of the terminal's own. */
const cycleIsCursor = (opts = cycleOptions()) => opts.offset === 0;
const CYCLE_HEX = /^#(?:[0-9a-f]{3}|[0-9a-f]{6}|[0-9a-f]{8})$/i;
const CYCLE_PATH = /^\s*[Mm][MmLlHhVvCcSsQqTtAaZz0-9eE.,+\-\s]*$/;
/** A cycle colour as CSS: the cursor's, the accent or a page colour by name (as variables), a hex, or none. */
function cycleColour(v) {
  if (v === 'cursor') return 'var(--cycle)';
  if (typeof v === 'string' && CYCLE_HEX.test(v)) return v;
  if (typeof v === 'string' && v !== 'none' && /^[a-z][a-z0-9-]{0,29}$/.test(v)) return `var(--${v})`;
  return 'none';
}
/**
 * The cycle's picture as SVG, built here element by element from its shapes' numbers and path data: a theme's markup
 * is never put on the page, so a picture can't bring a script, a link or a style with it. Each value is checked again.
 */
function cycleSvg(image, colour = cycleColour) {
  const ns = 'http://www.w3.org/2000/svg';
  const finite = (a) => Array.isArray(a) && a.every((n) => typeof n === 'number' && Number.isFinite(n) && Math.abs(n) <= 10000);
  const clamp = (n, lo, hi, d) => (typeof n === 'number' && Number.isFinite(n) ? Math.min(hi, Math.max(lo, n)) : d);
  const svg = document.createElementNS(ns, 'svg');
  const box = finite(image?.viewBox) && image.viewBox.length === 4 && image.viewBox[2] > 0 && image.viewBox[3] > 0 ? image.viewBox : CYCLE_DEFAULT.image.viewBox;
  svg.setAttribute('viewBox', box.join(' '));
  svg.setAttribute('preserveAspectRatio', 'xMinYMid meet');
  svg.setAttribute('aria-hidden', 'true');
  const names = { circle: ['cx', 'cy', 'r'], ellipse: ['cx', 'cy', 'rx', 'ry'], rect: ['x', 'y', 'width', 'height'], line: ['x1', 'y1', 'x2', 'y2'] };
  for (const sh of (Array.isArray(image?.shapes) ? image.shapes : []).slice(0, 64)) {
    let el = null;
    if (sh?.kind === 'path') {
      if (typeof sh.path !== 'string' || sh.path.length > 4000 || !CYCLE_PATH.test(sh.path)) continue;
      el = document.createElementNS(ns, 'path');
      el.setAttribute('d', sh.path);
    } else if (names[sh?.kind]) {
      if (!finite(sh.numbers) || sh.numbers.length !== names[sh.kind].length) continue;
      el = document.createElementNS(ns, sh.kind);
      names[sh.kind].forEach((a, i) => el.setAttribute(a, String(sh.numbers[i])));
    } else if (sh?.kind === 'polyline' || sh?.kind === 'polygon') {
      if (!finite(sh.numbers) || sh.numbers.length < 4 || sh.numbers.length > 200 || sh.numbers.length % 2) continue;
      el = document.createElementNS(ns, sh.kind);
      el.setAttribute('points', sh.numbers.join(' '));
    } else continue;
    el.style.fill = colour(sh.fill);
    el.style.stroke = colour(sh.stroke);
    el.style.strokeWidth = String(clamp(sh.width, 0, 8, 1.6));
    el.style.opacity = String(clamp(sh.opacity, 0, 1, 1));
    svg.append(el);
  }
  return svg;
}
// A program repainting its screen (a listing streaming by, Claude's own interface) moves the cursor every frame; that's
// not riding, so past this many moves in half a second only the glow follows, and the ribbon waits for your own moves.
const BURST_MOVES = 12, BURST_MS = 500;
const trailsAllowed = () => !matchMedia('(prefers-reduced-motion: reduce)').matches;

/**
 * The terminal's colours as the theme wants them on screen: see-through over the Grid floor or the rain (the tile under
 * it paints the floor's lines, see .tile in app.css) and under a veil of less than 100% (the slider in its corner). With
 * the light cycle as the cursor, the terminal's own cursor is hidden (drawn in no colour) and the cycle blinks in its
 * place; with the cycle riding beside the cursor, the cursor is a bar, blinking as ever.
 */
function dressCursor(s) {
  const t = termTheme();
  const theme = { ...t };
  const look = themeLook();
  if (seeThrough(look)) theme.background = 'rgba(0, 0, 0, 0)';
  // The cursor, where you type, in the session's colour: its own always, its project's unless the theme has a cursor
  // colour of its own. Under it, a character in the terminal's background, so it reads.
  const colour = s.color ?? (look?.terminal?.cursor ? null : sessionColor(s));
  if (colour) { theme.cursor = colour; theme.cursorAccent = t.background; }
  if (s.cycle && cycleIsCursor()) theme.cursor = theme.cursorAccent = 'rgba(0, 0, 0, 0)';
  s.term.options.theme = theme;
  s.term.options.cursorStyle = s.cycle ? 'bar' : 'block';   // a bar beside the cycle (or hidden under it): the cell stays readable
}

/** Puts the light cycle on a session's terminal, or takes it off, and sets the terminal's colours either way. */
function lightCycle(s, on) {
  if (!on) {
    if (s.cycle) {
      s.cycle.move.dispose(); s.cycle.resize.dispose(); s.cycle.write.dispose(); s.cycle.layer.remove();
      s.cycle = null;
    }
    dressCursor(s);
    return;
  }
  const opts = cycleOptions(), key = JSON.stringify(opts);
  if (s.cycle && s.cycle.key !== key) lightCycle(s, false);   // another theme's cycle: put up the new one
  if (s.cycle) { s.cycle.layer.style.setProperty('--cycle', termTheme().cursor); dressCursor(s); return; }
  const screen = s.surface.querySelector('.xterm-screen');
  if (!screen) return;
  const head = h('div', { class: 'cycle-head' + (cycleIsCursor(opts) ? ' cursor' : ''), hidden: true }, cycleSvg(opts.image));
  head.style.filter = opts.glow > 0 ? `drop-shadow(0 0 ${opts.glow / 3}px var(--cycle)) drop-shadow(0 0 ${opts.glow}px var(--cycle))` : 'none';
  const layer = h('div', { class: 'cycle-layer' }, head);
  layer.style.setProperty('--cycle', termTheme().cursor);
  const trail = opts.trail;
  if (trail) layer.style.setProperty('--cycle-trail', cycleColour(trail.colour));
  screen.append(layer);
  const c = { key, layer, head, last: null, queued: false, pieces: [], moves: [] };
  const ride = () => {
    c.queued = false;
    const term = s.term, b = term.buffer.active;
    if (b.viewportY !== b.baseY || !term.cols || !term.rows) { head.hidden = true; c.last = null; return; }   // scrolled up: the cursor is off the screen
    const cw = screen.clientWidth / term.cols, ch = screen.clientHeight / term.rows;
    const x = b.cursorX, y = b.cursorY;
    head.hidden = false;
    Object.assign(head.style, { left: `${x * cw + opts.offset}px`, top: `${y * ch}px`, width: `${cw * opts.size}px`, height: `${ch}px`, '--cell': `${cw}px` });
    // Text where it rides (the cursor moved back into a line, or a hint after it, as Claude's prompt has; as the cursor,
    // the character under it): it steps back, faint and without its glow, so the text can be read, until it's over empty
    // cells again.
    const line = b.getLine(b.baseY + y), span = opts.offset / cw, first = Math.floor(x + span), last = Math.ceil(x + span + opts.size) - 1;
    let over = false;
    for (let col = first; line && col <= last && col < term.cols && !over; col++) over = /\S/.test(line.getCell(col)?.getChars() ?? '');
    head.classList.toggle('over-text', over);
    const from = c.last;
    c.last = { x, y };
    if (!from || (from.x === x && from.y === y)) return;
    const now = performance.now();
    c.moves = c.moves.filter((t) => now - t < BURST_MS);
    c.moves.push(now);
    if (c.moves.length > BURST_MOVES || !trailsAllowed() || !trail) return;
    // The ribbon, from the rear wheel: down (or up) the old column to the new line, then along it to the new cell.
    const midX = (col) => (col + 0.5) * cw + opts.offset;   // a column's middle, where the cycle rides
    const wheel = (row) => (row + trail.at) * ch;   // the wheels' height in the cell
    const t = trail.width, g = trail.glow;
    const piece = (left, top, width, height) => {
      const p = h('div', { class: 'cycle-trail', style: `left:${left}px;top:${top}px;width:${width}px;height:${height}px` });
      p.style.boxShadow = g > 0 ? `0 0 ${g * 0.4}px var(--cycle-trail), 0 0 ${g}px var(--cycle-trail)` : 'none';
      p.style.animationDuration = trail.fade + 'ms';
      p.addEventListener('animationend', () => { p.remove(); c.pieces = c.pieces.filter((q) => q !== p); });
      layer.append(p);
      c.pieces.push(p);
      while (c.pieces.length > TRAIL_MAX) c.pieces.shift().remove();
    };
    if (from.y !== y) piece(midX(from.x) - t / 2, Math.min(wheel(from.y), wheel(y)), t, Math.abs(y - from.y) * ch);
    if (from.x !== x) piece(Math.min(midX(from.x), midX(x)), wheel(y) - t / 2, Math.abs(x - from.x) * cw, t);
  };
  const queue = () => { if (!c.queued) { c.queued = true; requestAnimationFrame(ride); } };
  c.move = s.term.onCursorMove(queue);
  c.resize = s.term.onResize(() => { c.last = null; queue(); });
  c.write = s.term.onWriteParsed(queue);   // text written beside it, though the cursor didn't move
  s.cycle = c;
  dressCursor(s);
  queue();
}

/** The diff editor's theme: a theme's, defined from its colours over its base's, or Light's or Dark's. */
/** A theme's diff colours (ThemeCatalog.DiffNames) and the diff editor's names for them; the syntax colours are rules. */
const DIFF_COLOR_IDS = {
  background: 'editor.background', foreground: 'editor.foreground',
  lineNumber: 'editorLineNumber.foreground', lineNumberActive: 'editorLineNumber.activeForeground',
  selection: 'editor.selectionBackground', cursor: 'editorCursor.foreground', lineHighlightBorder: 'editor.lineHighlightBorder',
  insertedLine: 'diffEditor.insertedLineBackground', insertedText: 'diffEditor.insertedTextBackground',
  removedLine: 'diffEditor.removedLineBackground', removedText: 'diffEditor.removedTextBackground',
  insertedGutter: 'diffEditorGutter.insertedLineBackground', removedGutter: 'diffEditorGutter.removedLineBackground',
  insertedOverview: 'diffEditorOverview.insertedForeground', removedOverview: 'diffEditorOverview.removedForeground',
  diagonalFill: 'diffEditor.diagonalFill', scrollbar: 'scrollbarSlider.background',
};

function diffTheme(look = themeLook()) {
  const t = look;
  const base = isLight() ? 'vs2026-light' : 'vs2026-dark';
  if (!t || !window.monaco) return base;
  const d = t.diff ?? {};
  const colors = Object.fromEntries(Object.entries(DIFF_COLOR_IDS).filter(([name]) => d[name]).map(([name, id]) => [id, d[name]]));
  // Syntax colours are rules, which take the colour without its #.
  const rules = [['', d.foreground], ['comment', d.comment], ['keyword', d.keyword], ['string', d.string], ['number', d.number], ['type', d.type]]
    .filter(([, v]) => v).map(([token, v]) => ({ token, foreground: v.slice(1, 7) }));
  const name = 'theme-' + t.id;
  monaco.editor.defineTheme(name, { base: isLight() ? 'vs' : 'vs-dark', inherit: true, rules, colors: { ...MONACO_COLORS[base], ...colors } });
  return name;
}

// ------------------------------------------------------------------ sessions & tiles

function syncSessions(list, projects) {
  state.projects = projects;
  // Forget hidden projects that no longer exist, so a recreated project with the same id can't start hidden.
  const known = new Set([...projects.map((p) => p.id), UNKNOWN]);
  for (const id of [...state.hiddenProjects]) if (!known.has(id)) state.hiddenProjects.delete(id);
  saveHiddenProjects();
  for (const id of [...state.unpinnedProjects]) if (!known.has(id)) state.unpinnedProjects.delete(id);
  saveUnpinnedProjects();

  const seen = new Set();
  const stopped = [];
  for (const info of list) {
    seen.add(info.id);
    let s = state.byId.get(info.id);
    if (!s) {
      s = createSession(info);
      state.byId.set(s.id, s);
    } else {
      Object.assign(s, { name: info.name, directory: info.directory, command: info.command, conversation: info.conversation, server: info.server ?? null });
    }
    s.project = info.project || null;
    s.color = cssColor(info.color);   // its own, or null for its project's (see sessionColor)
    s.startWithApp = info.startWithApp || null;   // see showEditDialog
    s.slot = info.slot || 0;   // its own Ctrl+1…9, 0 for none (see goToSlot)
    s.pinned = !!info.pinned;   // first in its project's group
    s.autoStart = !!info.autoStart;   // the app has just opened, and this session starts with it
    // Running already: it ran on in the session host while no window was open (its output follows as a replay).
    if (info.running && !s.running) s.started = true;
    s.startedBy = info.startedBy || null;   // the session whose agent started this one (start_session)
    s.borrowed = !!info.borrowed;   // startedBy only started it again, and drives it until it stops: then it's as it was
    // A server's list is its word on what runs there. Its sessions can end without an "exited" reaching here: its
    // LlamaTree restarting on a new version stops them as the connection closes, and so does the server restarting.
    // Taken as exited, the terminal says so, and Enter starts it again there, rather than typing into nothing.
    if (info.server && s.running && !info.running) stopped.push(s.id);
    else if (info.running && !s.running) {
      // Ran on without this window: its console has whatever size it had, so it's given this terminal's.
      s.running = true;
      s.ptySize = null;
      refit();   // once it's fitted
    }
  }
  for (const id of stopped) onExited(id, null);
  for (const s of [...state.byId.values()]) {
    if (!seen.has(s.id)) disposeSession(s);
  }
  state.sessions = list.map((i) => state.byId.get(i.id));
  for (const s of state.sessions) applySessionColor(s);   // its own colour, or its project's, which may have changed
  // Move only the tiles that are out of order: moving a tile takes the keyboard focus from its terminal, and the list
  // comes again whenever a session changes (the conversation Claude is in, say). If one has to move, focus goes back.
  const grid = $('#grid');
  const focused = document.activeElement;
  state.sessions.forEach((s, i) => { if (grid.children[i] !== s.tile) grid.insertBefore(s.tile, grid.children[i] ?? null); });
  if (focused && focused !== document.activeElement && focused.isConnected) focused.focus({ preventScroll: true });

  if (!state.byId.has(state.currentId)) state.currentId = state.sessions[0]?.id ?? null;
  dropPanes((id) => state.byId.has(id));

  layout(true);
  // Claude sessions brought back with the app start when they're first opened, not all at once: Claude's start-up
  // context (hooks, the date, Git status) is then fresh when you use it, and a session nobody opens runs nothing. A new
  // session, and any other command (a dev server, say), starts straight away, visible or not. So does one set to start
  // with LlamaTree (always, or when it was running as LlamaTree closed).
  const restoring = !state.restored;
  state.restored = true;
  for (const s of state.sessions) {
    if (s.running || s.started || s.startsOnOpen) continue;
    if (restoring && agentOf(s.command) && !s.autoStart) { s.startsOnOpen = true; renderTileHeader(s); }
    else startSession(s);
  }
  applyProjectFilter(true);
  // A Project view whose project has just been deleted goes back to all sessions.
  if (state.projectViewOf != null && !allGroups().includes(state.projectViewOf)) showTerminalDoc();
  projectViewChanged();
  prunePluginHidden();   // a session removed is no longer hidden from anything
  permissionsChanged();
}

function createSession(info) {
  const s = {
    ...info, running: false, started: false, exitCode: null, title: '', git: null,
    attention: false, asking: false, act: { lastOut: 0, lastIn: 0, burstStart: 0, state: 'idle', workingSince: 0, drawnAt: 0, readAt: 0, resizedAt: -1e9, typed: '', compacting: false, forMessages: false, waitingBefore: false },
    log: null, selectedCommit: null, commitInfo: null, commitDraft: '', info: null, collapsed: new Set(),
  };

  s.surface = h('div', { class: 'surface' });
  s.cover = h('div', { class: 'tile-cover', title: 'Click to expand' });
  s.cover.addEventListener('click', (e) => (mod(e) ? togglePane(s.id) : expand(s.id)));
  s.exitedBadge = h('div', { class: 'tile-exited', hidden: true });
  s.header = h('div', { class: 'tile-header' });
  s.header.addEventListener('click', (e) => {
    if (e.target.closest('button') || s.dragged) return;
    if (mod(e)) togglePane(s.id);
    else if (state.expandedId !== s.id) expand(s.id);
  });
  // Side by side, dragging a session's header onto another session's pane swaps their places.
  s.header.addEventListener('pointerdown', (e) => {
    if (e.button !== 0 || e.target.closest('button') || !sideBySide() || !isOpen(s) || state.paneZoom) return;
    const x0 = e.clientX, y0 = e.clientY;
    let over = null, moved = false;
    const move = (ev) => {
      if (!moved && Math.hypot(ev.clientX - x0, ev.clientY - y0) < 8) return;   // a click that wobbles isn't a drag
      if (!moved) { moved = true; s.tile.classList.add('pane-dragging'); document.body.classList.add('pane-swapping'); }
      const t = document.elementsFromPoint(ev.clientX, ev.clientY).map((el) => el.closest('.tile.paired')).find((x) => x && x !== s.tile) ?? null;
      if (t !== over) { over?.classList.remove('swap-target'); over = t; over?.classList.add('swap-target'); }
    };
    const up = () => {
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', up);
      s.tile.classList.remove('pane-dragging');
      document.body.classList.remove('pane-swapping');
      over?.classList.remove('swap-target');
      if (moved) { s.dragged = true; setTimeout(() => { s.dragged = false; }, 0); }   // the click that ends a drag isn't one
      if (over) swapPanes(s.id, over.dataset.id);
    };
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
  });
  s.header.addEventListener('dblclick', (e) => { if (!e.target.closest('button') && sideBySide() && isOpen(s)) zoomPane(s.id); });
  s.header.addEventListener('contextmenu', (e) => { e.preventDefault(); sessionMenu(s, e.clientX, e.clientY); });
  s.header.addEventListener('mouseenter', () => loadConversationInfo(s));
  s.rail = h('div', { class: 'chat-rail' });
  attachRail(s.rail);
  // At the head of the rail: the agent's last reply, copied as it wrote it (shown for an agent whose conversation is read; see renderTileHeader).
  s.railCopy = h('button', {
    class: 'icon-btn small rail-copy', title: 'Copy the last reply (Ctrl+Shift+L)', hidden: true,
    onmousedown: (e) => e.preventDefault(),   // keep the keyboard in the terminal
    onclick: () => copyLastReply(s),
  }, iconEl('copy'));
  s.veil = veilSlider();
  s.body = h('div', { class: 'tile-body' }, s.surface, s.rail, s.railCopy, s.cover, s.exitedBadge, s.veil);
  s.strip = h('div', { class: 'tile-strip' });   // its name under the terminal, where you type (see renderStrip)
  s.strip.addEventListener('click', () => { if (isOpen(s)) { focusPane(s.id); s.term.focus(); } });
  s.strip.addEventListener('contextmenu', (e) => { e.preventDefault(); sessionMenu(s, e.clientX, e.clientY); });
  s.tile = h('div', { class: 'tile', 'data-id': s.id }, s.header, s.body, s.strip);

  const term = new Terminal({
    fontFamily: termFontFamily(),
    fontSize: state.fontSize,
    lineHeight: state.termLineHeight,
    cursorBlink: true,
    allowTransparency: true,   // so a theme with a Grid floor can show it under the text (dressCursor); must be set before open()
    scrollback: 10000,
    allowProposedApi: true,
    theme: termTheme(),
    windowsPty: { backend: 'conpty', buildNumber: 22621 },
    rightClickSelectsWord: false,
    linkHandler: oscLinkHandler(s),
  });
  s.term = term;
  s.fit = new FitAddon.FitAddon();
  term.loadAddon(s.fit);
  term.loadAddon(new Unicode11Addon.Unicode11Addon());
  term.unicode.activeVersion = '11';
  term.loadAddon(new WebLinksAddon.WebLinksAddon((ev, uri) => request('openUrl', { uri })));
  term.registerLinkProvider(pathLinkProvider(s));
  term.open(s.surface);
  if (state.byId.size < MAX_WEBGL) {
    try {
      const gl = new WebglAddon.WebglAddon();
      gl.onContextLoss(() => gl.dispose());
      term.loadAddon(gl);
    } catch { /* DOM renderer fallback */ }
  }
  lightCycle(s, themeLook()?.cursor === 'light-cycle');   // either way dresses the terminal for the theme (see-through over the Grid or the rain)

  term.attachCustomKeyEventHandler((e) => terminalKey(s, e));
  term.onData((data) => {
    if (!s.running) {
      if (data === '\r') (s.startsOnOpen ? startSession(s) : restartSession(s));
      return;
    }
    s.act.lastIn = performance.now();
    // Enter gives it something to do. Not just any input: xterm answers the terminal's own queries (which Claude sends
    // as it starts) through here too.
    // A prompt of yours makes the turn yours, even one LlamaTree started for messages from another session.
    if (data.includes('\r')) { s.act.starting = false; s.act.forMessages = false; }
    // Ctrl+C or Ctrl+D: if that ends it (Claude's twice), it stays, ready to start again (see onExited).
    if (data.includes('\x03') || data.includes('\x04')) s.interruptedAt = performance.now();
    noteTyped(s, data);
    post({ type: 'input', id: s.id, data });
  });
  term.onResize(() => { syncPtySize(s); pinInput(s); placeAttach(s); });
  // Scrolled up, the input box is shown at the bottom (pinInput), kept up to date as the agent writes.
  term.onScroll(() => { pinInput(s); placeAttach(s); });
  term.onWriteParsed(() => { if (s.pin || term.buffer.active.viewportY < term.buffer.active.baseY) pinInput(s, true); placeAttach(s, true); });
  term.onTitleChange((t) => { s.title = t; renderTileHeader(s); });
  // Some agents (Codex) report what they're doing in an OSC 7501 sequence, "state=working:app=codex" (see reportState).
  term.parser.registerOscHandler(7501, (data) => {
    const reported = /(?:^|:)state=([a-z]+)/.exec(data)?.[1];
    if (reported) reportState(s, reported);
    return true;
  });
  term.onBell(() => { if (!isOpen(s)) setAttention(s, true); });
  // Side by side, clicking or tabbing into another session's terminal gives it the keyboard, the Git panel and the tabs.
  const takeKeys = () => { if (sideBySide() && isOpen(s) && state.expandedId !== s.id) focusPane(s.id); };
  s.surface.addEventListener('focusin', takeKeys);
  s.surface.addEventListener('pointerdown', takeKeys);   // a press too: focus events don't come while the window is in the background
  s.surface.addEventListener('pointerdown', () => stopMark(s, true));   // the mouse selects instead of the keyboard
  // The right button only opens the menu. Left to xterm, a right press is reported to Claude when it tracks the mouse,
  // and Claude pastes on right-click, so the clipboard was pasted as the menu opened.
  for (const type of ['mousedown', 'mouseup', 'mousemove']) {
    s.surface.addEventListener(type, (e) => {
      if (e.button === 2 || (e.buttons & 2)) e.stopPropagation();
    }, true);
  }
  s.surface.addEventListener('contextmenu', (e) => {
    e.preventDefault();
    const link = s.hoverPath;   // right-clicked on a path link: its own items first
    if (link) {
      const shown = isOpen(s);
      showMenu(e.clientX, e.clientY, [
        { label: link.folder ? 'Open folder' : 'Open', action: () => openTermPath(s, link) },
        { label: 'Open containing folder', action: () => openTermPath(s, link, true) },
        { label: 'Copy path', action: () => navigator.clipboard.writeText(link.path) },
        ...(shown ? ['-', ...terminalMenuItems(s)] : []),
      ]);
    } else if (isOpen(s)) terminalMenu(s, e.clientX, e.clientY);
  });
  // Ctrl+V with an image or files on the clipboard and no text: xterm would paste nothing, so paste their paths instead.
  s.surface.addEventListener('paste', (e) => {
    const types = e.clipboardData?.types ?? [];
    if (types.includes('text/plain') || !types.includes('Files')) return;
    e.preventDefault();
    e.stopPropagation();
    pasteClipboardFiles(s);
  }, true);
  // Files dropped on the terminal paste their paths, as Ctrl+V does files copied in the file manager; dropped text pastes.
  const droppable = (e) => ['Files', 'text/plain'].some((t) => e.dataTransfer?.types.includes(t));
  s.tile.addEventListener('dragover', (e) => {
    if (!droppable(e)) return;
    e.preventDefault();
    e.dataTransfer.dropEffect = 'copy';
    s.tile.classList.add('drop-over');
  });
  s.tile.addEventListener('dragleave', (e) => { if (!s.tile.contains(e.relatedTarget)) s.tile.classList.remove('drop-over'); });
  s.tile.addEventListener('drop', (e) => {
    s.tile.classList.remove('drop-over');
    if (!droppable(e)) return;
    e.preventDefault();
    // The drag came from another app, which is still in front: the window comes forward so typing goes on here.
    post({ type: 'window.front' });
    if (isOpen(s)) s.term.focus();
    dropOnTerminal(s, e.dataTransfer);
  });
  return s;
}

function disposeSession(s) {
  s.term.dispose();
  s.tile.remove();
  state.byId.delete(s.id);
  dropPanes((id) => id !== s.id);
  pruneView();
  for (const t of docs.tabs.filter((x) => x.sessionId === s.id)) closeDoc(t.key);
}

/**
 * Sizes the terminal to its pane: as many columns and rows as fit, the columns no more than the maximum terminal width
 * when one is set (state.maxCols). A terminal held to it is narrower than its pane and sits in the middle of it
 * (.surface.capped), the pane's own terminal background on either side.
 */
function fitTerm(s) {
  try {
    const most = state.maxCols, d = most ? s.fit.proposeDimensions() : null;
    const capped = !!d && d.cols > most && Number.isFinite(d.rows);
    s.surface.classList.toggle('capped', capped);
    if (!capped) { s.fit.fit(); return; }
    if (s.term.cols === most && s.term.rows === d.rows) return;
    s.term._core?._renderService?.clear();   // a full redraw, as the fit addon's own fit() asks for
    s.term.resize(most, d.rows);
  } catch { /* not attached yet */ }
}

/**
 * Gives the session's console the terminal's size, when it isn't that size already (s.ptySize is the size it was last
 * given). Not only on xterm's resize: one that comes while a start is on its way can't be sent, and xterm, at that size
 * already, never reports it again, so the agent stayed laid out for the size the terminal had when it started.
 */
function syncPtySize(s) {
  if (!s.running) return;
  const { cols, rows } = s.term;
  if (s.ptySize?.cols === cols && s.ptySize?.rows === rows) return;
  s.ptySize = { cols, rows };
  s.act.resizedAt = performance.now();
  post({ type: 'resize', id: s.id, cols, rows });
}

/** Starts (or restarts) the session's console at the terminal's size, and gives it any size the terminal took meanwhile. */
function requestStart(s, type, extra) {
  const { cols, rows } = s.term;
  s.ptySize = { cols, rows };
  s.startPending = true;   // until the host answers (see control.start)
  return request(type, { id: s.id, cols, rows, theme: s.startedTheme, ...extra })
    .then((r) => { if (r?.prompted) s.act.starting = false; s.running = true; s.exitCode = null; syncPtySize(s); renderTileHeader(s); renderSessionTabs(); })
    .finally(() => { s.startPending = false; });
}

/** The coding agent a command runs (one of state.agents, as the host's Agents.For), or null for any other command. */
const agentOf = (command) => {
  const program = (command || '').trim().split(' ')[0].toLowerCase();
  return state.agents.find((a) => a.programs.includes(program)) ?? null;
};
const agentById = (id) => state.agents.find((a) => a.id === id) ?? null;

/** Whether the command has an option an agent's pattern (a regex source from the host) describes. */
const hasOption = (pattern, command) => !!pattern && new RegExp(pattern, 'i').test(' ' + (command || '').trim());

function startSession(s) {
  s.started = true;
  s.startsOnOpen = false;
  fitTerm(s);
  s.startedTheme = themeName();
  s.act.starting = true;
  requestStart(s, 'start')
    .catch((err) => {
      s.running = false;
      s.term.writeln(`\x1b[31mFailed to start "${s.command}" in ${s.directory}\x1b[0m`);
      s.term.writeln(`\x1b[90m${err.message}\x1b[0m`);
      s.term.writeln('\x1b[90mPress Enter to retry.\x1b[0m');
      renderTileHeader(s);
    });
}

/** resume: carry on in the exact conversation the session is in (used when restarting for a new theme). */
function restartSession(s, { resume = false } = {}) {
  s.started = true;
  s.startsOnOpen = false;
  fitTerm(s);
  s.term.reset();
  setAsking(s, false);   // the question went with the old screen (and a failed restart writes no output to clear it)
  s.startedTheme = themeName();
  s.act.starting = true;
  requestStart(s, 'restart', { resume })
    .catch((err) => { s.term.writeln(`\x1b[31m${err.message}\x1b[0m`); });
}

function onOutput(id, data) {
  const s = state.byId.get(id);
  if (!s) return;
  // xterm draws written output later, in chunks; the screen is only read for "asking" once this output is on it.
  s.term.write(data, () => { s.act.drawnAt = performance.now(); });
  noteActivity(s);
}

/**
 * What a session showed while no window was open (the session host kept the end of it). Written without counting as
 * activity, so a session isn't marked as working or waiting for you just because the window opened; the host then
 * has the program redraw its screen at this terminal's size.
 */
function onReplay(id, data) {
  const s = state.byId.get(id);
  if (!s) return;
  fitTerm(s);   // at its real size first: the output's cursor moves assume the width it was written at
  s.replaying = true;   // the states it reported back then are taken, but a turn it finished then doesn't flag it now
  s.term.write(data, () => { s.act.drawnAt = performance.now(); s.replaying = false; });
}

function onExited(id, code, lent) {
  const s = state.byId.get(id);
  if (!s) return;
  s.running = false;
  s.exitCode = code;
  s.act.state = 'idle';
  s.asking = false;
  s.reportsState = false;   // the next start may run another command
  const what = code == null ? 'Process stopped' : `Process exited with code ${code}`;   // null: stopped from the menu
  s.term.write(`\r\n\x1b[90m[${what} — press Enter to restart]\x1b[0m\r\n`);
  renderTileHeader(s);
  renderSessionTabs();
  // Quit on its own (/exit, or exit in a shell): code 0, where LlamaTree stopping it says null and a crash another code.
  // Not ended with Ctrl+C or Ctrl+D just now: that leaves it at the prompt to start again (with Enter).
  const now = performance.now();
  const interrupted = s.interruptedAt != null && now - s.interruptedAt < INTERRUPT_KEEPS_MS;
  s.interruptedAt = null;
  // Only a quit you made: Enter at the keyboard just before (/exit, exit), not one another session's agent caused by
  // sending it a prompt. Never one lent to another session (lent): close_session promises that tab is never removed.
  const yours = s.enterKeyAt != null && now - s.enterKeyAt < QUIT_BY_YOU_MS;
  if (code === 0 && yours && !lent && !interrupted && closeOnQuit() && closesWhenItQuits(s)) closeQuitSession(s);
}

/** How soon after your Enter a quit counts as yours (see onExited): /exit or exit ends it within a second or two. */
const QUIT_BY_YOU_MS = 30000;

/** How long after Ctrl+C or Ctrl+D a session that ends stays open: Claude quits on the second within a few seconds. */
const INTERRUPT_KEEPS_MS = 5000;

/** Whether a session closes when its program quits, as a terminal's tab does (the version menu turns it off). */
const closeOnQuit = () => store.get('closeOnQuit', true);

/**
 * Shells: `exit` in one closes its session, as in other terminals. Not one running a command (`bash -c …`, `cmd /c …`):
 * that is a command of its own.
 */
const SHELLS = new Set(['cmd', 'powershell', 'pwsh', 'bash', 'zsh', 'sh', 'fish', 'nu', 'dash', 'ksh', 'tcsh', 'csh', 'wsl']);
const isPlainShell = (command) => {
  const [program = '', ...args] = (command || '').trim().split(/\s+/);
  const name = program.split(/[\\/]/).pop().toLowerCase().replace(/\.exe$/, '');
  return SHELLS.has(name) && args.every((a) => /^[-/]/.test(a) && !/^[-/](c|command|file)$/i.test(a));
};

/**
 * An agent's session, or a plain shell's, closes when it quits: its conversation can be resumed later. Any other
 * command (a dev server, a script) stays, with what it printed, ready to run again.
 */
const closesWhenItQuits = (s) => !!agentOf(s.command) || isPlainShell(s.command);

/**
 * Closes a session whose program quit, as closing its tab does (the conversation stays, to resume from New session).
 * The host keeps it saved for a few seconds, in case the quitting was the computer signing out; meanwhile Undo brings
 * it back, starting it again in the same conversation. Not for a session on a server: its server keeps that.
 */
function closeQuitSession(s) {
  const agent = agentOf(s.command);
  request('removeSession', { id: s.id, quit: true }).then((closed) => {
    if (closed === false) return;   // started again meanwhile
    const what = agent ? `${agent.name} quit` : 'Its shell exited';
    if (s.server) { toast(`“${s.name}” closed: ${what}.`); return; }
    const undo = h('button', { class: 'toast-action', onclick: () => {
      el.remove();
      request('reopenSession', { id: s.id }).catch((e) => toast(e.message, true));
    } }, 'Undo');
    // Shorter than the host's 10 seconds, which started before this answer came back.
    const el = toast(h('span', {}, `“${s.name}” closed: ${what}.${agent ? ' Its conversation can be resumed from New session.' : ''} `, undo), false, 9000);
  }).catch((e) => toast(e.message, true));
}

/**
 * What an agent that reports its state (OSC 7501: Codex) says it's doing, taken at its word instead of being guessed
 * from its output: "working" while it works; "done" when it finishes a turn, which is your turn (flagged as waiting for
 * you unless you're looking at it); "idle" when it's ready without having worked (it has just started); "blocked" while
 * it waits on your answer to a question or approval.
 */
function reportState(s, reported) {
  s.reportsState = true;
  const a = s.act, was = a.state;
  a.starting = false;
  if (reported === 'working') {
    if (was !== 'working') { a.state = 'working'; a.workingSince = performance.now(); }
  } else a.state = 'idle';
  setAsking(s, reported === 'blocked');
  if (reported === 'working' && s.attention) setAttention(s, false);
  else if (reported === 'done' && was === 'working' && !s.replaying && turnEnded(s)) setAttention(s, true);
  else if (a.state !== was) renderTileState(s);
}

// Activity: Claude's spinner redraws continuously while it works and goes quiet when it is waiting on
// you, so a sustained burst of output followed by silence means "your turn" → flag the tile. Not for an agent that
// reports its state (see reportState).
function noteActivity(s) {
  const now = performance.now();
  const a = s.act;
  if (now - a.lastIn < 400 || s.reportsState) { a.lastOut = now; return; }   // echo of our own typing
  // Output straight after a resize is the program redrawing its screen at the new size (Claude reprints its
  // conversation; the host has every session redraw when a window opens), not work. It's taken as that while it keeps
  // coming, for a few seconds at most, so work that starts then still shows.
  if (now - a.resizedAt < REDRAW_MAX_MS && now - Math.max(a.lastOut, a.resizedAt) < REDRAW_GAP_MS) { a.lastOut = now; return; }
  if (a.state !== 'working') {
    if (now - a.lastOut > 1500) a.burstStart = now;
    if (now - a.burstStart > 1200) {
      a.state = 'working';
      a.workingSince = a.burstStart;
      // Working again means it's no longer waiting for you, e.g. another session handed it a task or you answered its
      // question. "Waiting" takes priority in statusClass, so without this the dot stayed yellow until the session was
      // opened. A session that reports its state says when it stops asking (Codex blinks its title while it asks).
      const asked = s.asking && !s.reportsState;
      if (asked) s.asking = false;
      if (s.attention) setAttention(s, false);
      else { renderTileState(s); if (asked) renderDocTabs(); }
    }
  }
  a.lastOut = now;
}

setInterval(() => {
  const now = performance.now();
  for (const s of state.sessions) {
    const a = s.act;
    if (a.state === 'working' && !s.reportsState && now - a.lastOut > 2500) {
      a.state = 'idle';
      // The output a program writes as it starts (Claude's start-up, a dev server's build) isn't a turn finished: it's
      // ready, not waiting for you. Once it's been given something to do (see term.onData), quiet means your turn. An
      // agent can start in more than one burst (drawn, then again once its tools have loaded), so it's starting until
      // it's given something; any other program, only until it first goes quiet.
      const startUp = a.starting, ends = turnEnded(s);
      if (!agentOf(s.command)) a.starting = false;
      if (ends === 'still' || (ends && !startUp && now - a.workingSince > 4000)) setAttention(s, true);
      else renderTileState(s);
    }
    // Once the screen has settled after new output has been drawn (mid-redraw it can be half drawn), see whether the
    // agent is asking. Only agents: a shell or a dev server can print text that looks like their menus. An agent that
    // keeps redrawing while it asks (Grok ticks a timer) never settles, so its screen is read once a second anyway, and
    // such a reading only counts once the next one agrees, so a half-drawn screen can't flip the dot.
    const settled = now - a.drawnAt > 250;
    const asks = s.running && !s.reportsState && a.drawnAt !== a.readAt && (settled || now - (a.readTime ?? 0) > 1000) && askingScreen(s.command);
    if (asks) {
      a.readAt = a.drawnAt;
      a.readTime = now;
      const on = isAsking(s.term, asks);
      if (settled || a.lastReading === on) setAsking(s, on);
      a.lastReading = on;
    }
  }
}, 500);

/** Presses Enter in the session for LlamaTree (sending a prompt or a notice typed into it): it now has something to do. */
function pressEnter(s) {
  s.act.starting = false;
  noteTyped(s, '\r');
  post({ type: 'input', id: s.id, data: '\r' });
}

/**
 * A turn has just ended: whether that leaves the session waiting for you. Not while you're looking at it; not after
 * a compaction (it leaves nothing to answer); and not after a turn LlamaTree started by telling it of messages from
 * another session (see relayNotify), as that was for the other session, which got its reply through send_message.
 * If it was waiting for you before those messages came, it still is ('still').
 */
function turnEnded(s) {
  const a = s.act, compacted = a.compacting, messages = a.forMessages;
  a.compacting = false;
  a.forMessages = false;
  if (isOpen(s)) return false;
  if (messages) return a.waitingBefore ? 'still' : false;
  return !compacted;
}

// How long output after a resize can be taken as a redraw (see noteActivity): in all, and the gap that ends it.
const REDRAW_MAX_MS = 4000;
const REDRAW_GAP_MS = 1000;

/**
 * Follows the line typed at an agent's prompt (by you, or pasted by LlamaTree), so that when Enter sends its compact
 * command (/compact, with or without instructions, or enough of it for its menu to pick it) the quiet after isn't taken
 * for a turn that wants your answer.
 */
function noteTyped(s, data) {
  const a = s.act;
  // Paste brackets and other escape sequences (arrow keys, focus reports) aren't typed text.
  const text = data.replace(/\x1b(?:\[[0-9;?]*[ -/]*[@-~]|O.|.)/g, '');
  for (const ch of text) {
    if (ch === '\r') { a.compacting = isCompactLine(s, a.typed); a.typed = ''; }
    else if (ch === '\x7f' || ch === '\b') a.typed = a.typed.slice(0, -1);
    else if (ch === '\x03' || ch === '\x15') a.typed = '';   // Ctrl+C, Ctrl+U
    else if (ch >= ' ') a.typed += ch;
  }
  if (a.typed.length > 200) a.typed = a.typed.slice(-200);
}

function isCompactLine(s, line) {
  const compact = agentOf(s.command)?.compact;
  const t = line.trim();
  return !!compact && (t === compact || t.startsWith(compact + ' ') || (t.length >= 5 && compact.startsWith(t)));
}

function setAttention(s, on) {
  if (s.attention === on) return;
  s.attention = on;
  renderTileState(s);
  syncControlStatus(s);
  renderDocTabs();
}

function setAsking(s, on) {
  if (s.asking === on) return;
  s.asking = on;
  renderTileState(s);
  syncControlStatus(s);
  renderDocTabs();
  if (on && s.running) askingAlert(s);
}

/** How a command's agent shows on screen that it's asking (its profile's asks, as regexes), or null. */
function askingScreen(command) {
  const agent = agentOf(command);
  if (!agent?.asks) return null;
  const { choice, promptRule, promptLine } = agent.asks;
  return (agent.asksRe ??= {
    choice: new RegExp(choice),
    promptRule: promptRule && new RegExp(promptRule),
    promptLine: promptLine && new RegExp(promptLine),
  });
}

// An agent asks by putting a menu on screen, with a line its profile recognises (Claude's picked numbered choice, say).
// A menu above its prompt box (a rule with the prompt under it) has been answered, and the box wants a prompt, so text
// like that in the conversation above doesn't count; a menu below the last prompt box does (agy keeps an answered
// menu's lines in the conversation, and its prompts there sit under a rule like the box's).
function isAsking(term, asks) {
  const b = term.buffer.active;
  let choice = false, prev = '';
  for (let y = b.baseY; y < b.baseY + term.rows; y++) {
    const line = b.getLine(y)?.translateToString(true) ?? '';
    if (asks.promptRule?.test(prev) && asks.promptLine?.test(line)) choice = false;
    else if (asks.choice.test(line)) choice = true;
    prev = line;
  }
  return choice;
}

/** Whether a session counts in the "waiting for you" badges: done while you were away, or asking you something. */
function waitingForYou(s) {
  return s.attention || s.asking;
}

function statusClass(s) {
  if (!s.running) return 'exited';
  if (s.asking) return 'asking';
  if (s.attention) return 'attention';
  if (s.act.state === 'working') return 'working';
  return 'running';
}

function statusText(s) {
  if (s.startsOnOpen) return 'Starts when you click it';
  return { exited: 'Not running', asking: 'Needs your answer', attention: 'Waiting for you', working: 'Working…', running: 'Idle' }[statusClass(s)];
}

/** The dot's state, the one before it and when it began, which its animations go by (see syncStatus). */
function dotState(s) {
  const cls = statusClass(s);
  if (s.dotState?.cls !== cls) s.dotState = { cls, from: s.dotState?.cls ?? '', since: document.timeline.currentTime };
  return s.dotState;
}

function statusDot(s) {
  const d = dotState(s);
  return h('span', { class: 'dot ' + d.cls, 'data-from': d.from, 'data-since': d.since });
}

// Dots and tabs are rebuilt often (a tile header on every title change) and a rebuilt one's animation started over,
// which made it flicker. Endless animations run on the page's clock instead, so every dot of a state moves in step and
// a rebuilt one carries on; one-offs (the settle when a session is done) run from when the state began, so they play
// once.
function syncStatus(root) {
  const animated = '.dot, .tab-name, .session-tab';   // the tab for Classic's lit-up asking tab
  for (const el of [...(root.matches(animated) ? [root] : []), ...root.querySelectorAll(animated)]) {
    const since = Number(el.dataset.since) || 0;
    for (const a of el.getAnimations({ subtree: true })) {
      if (a.effect.target !== el) continue;   // an element inside it goes by its own
      a.startTime = a.effect.getTiming().iterations === Infinity ? 0 : since;
    }
  }
}

/**
 * Animations that never end (a status dot's motion, a working tab's shimmer, spinners, the light cycle) step ANIM_FPS
 * times a second rather than at the screen's rate. While anything moves, WebView2 draws the window again on every frame
 * the screen shows, so on a 240 Hz monitor one breathing dot kept the graphics card drawing 240 times a second. Each is
 * held paused and moved on here, on the page clock it would have run on (so syncStatus's timing still holds): the same
 * motion, drawn a fraction as often. One-offs (a settle, a fade) are short and left to run as they are.
 */
const ANIM_FPS = 30;
const stepped = new WeakMap();   // animation → the start time it runs from
setInterval(() => {
  if (document.hidden) return;
  const now = document.timeline.currentTime;
  for (const a of document.getAnimations()) {
    if (a.effect?.getTiming().iterations !== Infinity) continue;
    // New, or started again (syncStatus sets a start time, which plays it): take it over from there.
    if (a.playState === 'running') { stepped.set(a, a.startTime ?? now); a.pause(); }
    const start = stepped.get(a);
    if (start !== undefined) a.currentTime = now - start;
  }
}, 1000 / ANIM_FPS);

function renderTileState(s) {
  s.tile.classList.toggle('attention', s.attention);
  const d = dotState(s);
  s.tile.classList.toggle('asking', d.cls === 'asking');
  const tab = $(`.session-tab[data-id="${s.id}"]`);
  tab?.classList.toggle('working', d.cls === 'working');   // its name shimmers
  tab?.classList.toggle('asking', d.cls === 'asking');     // its name stands out
  for (const dot of [s.header.querySelector('.dot'), tab?.querySelector('.dot')]) {
    if (!dot) continue;
    dot.className = 'dot ' + d.cls;
    dot.dataset.from = d.from;
    dot.dataset.since = d.since;
    dot.title = statusText(s);
  }
  syncStatus(s.header);
  if (tab) syncStatus(tab);
  if (state.views.some((v) => v.ids.includes(s.id))) updateViewTab(s);
  updateProjectIndicators(groupOf(s));
  if (s.nestParent) updateNestFolds();
  projectViewChanged(s);
  relayNotify(s);   // an idle session told of messages it has
}

/** A project tab's dot: hopping while one of its sessions asks you something, else spinning while one works. */
function projectDot(members) {
  if (members.some((x) => x.running && x.asking)) return h('span', { class: 'dot asking', title: 'A session needs your answer' });
  if (members.some((x) => x.running && x.act.state === 'working')) return h('span', { class: 'dot working', title: 'A session is working' });
  return null;
}

/** Refreshes one project tab's dot and waiting badge in place (rebuilding the bar would drop keyboard focus). */
function updateProjectIndicators(projectId) {
  if (tabbedProjects() && !isPinned(projectId)) updateProjectMoreIndicators();
  const name = document.querySelector(`.project-tab[data-id="${projectId}"] .project-name`);
  if (!name) return;
  const members = state.sessions.filter((x) => groupOf(x) === projectId);
  const waiting = members.filter(waitingForYou).length;
  // A dot in the same state stays, so its animation isn't restarted on every update.
  const dot = name.querySelector('.dot'), want = projectDot(members);
  if (!want) dot?.remove();
  else if (dot?.className !== want.className) { dot?.remove(); name.append(want); syncStatus(name); }
  name.querySelector('.badge')?.remove();
  if (waiting) name.append(h('span', { class: 'badge', title: `${waiting} session${waiting === 1 ? '' : 's'} waiting for you` }, String(waiting)));
}

function gitSummary(s) {
  const g = s.git;
  if (!g || !g.isRepo) return null;
  const all = [...g.staged, ...g.unstaged];
  const paths = new Set(all.map((f) => f.path));
  return { branch: g.branch, count: paths.size, ahead: g.ahead, behind: g.behind };
}

function renderTileHeader(s) {
  const expanded = isOpen(s);
  const paired = expanded && sideBySide();
  const gs = gitSummary(s);
  if (s.railCopy) s.railCopy.hidden = !readsReplies(s);   // its command may have changed, or the agents only just been told
  placeAttach(s);   // it started, stopped, opened or closed
  fill(s.header,
    expanded && attachButton(s),   // only shown when it's neither on the line you type on nor in the name strip
    h('span', { class: 'dot ' + statusClass(s), title: statusText(s) }),
    h('span', { class: 'tile-name', title: conversationLine(s) }, s.name),
    serverTag(s),
    projectTag(s),
    relayTileMark(s),
    startedByMark(s),
    teamMark(s),
    runMark(s),
    h('span', { class: 'tile-title', title: s.title }, s.title),
    contextChip(s),
    gs && h(gitTabOn('changes') ? 'button' : 'span', {
      class: 'chip', title: `${gs.count} changed file(s) on ${gs.branch}${gitTabOn('changes') ? ' — show in Git Changes' : ''}`,
      onclick: gitTabOn('changes') && (() => showGit(s.id)),
    }, iconEl('branch'), gs.branch, gs.ahead ? ` ↑${gs.ahead}` : '', gs.count ? h('span', { class: 'mod' }, ` ●${gs.count}`) : ''),
    h('button', { class: 'icon-btn', title: 'Session options', onclick: (e) => { const r = e.currentTarget.getBoundingClientRect(); sessionMenu(s, r.left, r.bottom + 2); } }, iconEl('more')),
    paired && h('button', {
      class: 'icon-btn', title: state.paneZoom === s.id ? 'Back to the sessions side by side (double-click the header)' : 'Fill the area with this session (double-click the header)',
      onclick: () => zoomPane(s.id),
    }, iconEl(state.paneZoom === s.id ? 'sideBySide' : 'expand')),
    paired && h('button', { class: 'icon-btn', title: 'Take out of side by side (Ctrl+click its tab); it keeps running', onclick: () => togglePane(s.id) }, iconEl('close')),
    // Side by side, a narrow header has no room for it: Shift+Esc and the tiles button do the same.
    expanded && !paired && h('button', { class: 'icon-btn', title: 'Back to all sessions (Shift+Esc)', onclick: collapse }, iconEl('collapse')),
  );
  s.tile.classList.toggle('on-server', !!s.server);   // its edge says it runs elsewhere
  s.tile.classList.toggle('server-down', serverDown(s));
  const away = serverDown(s);   // a session on a server that can't be reached: why, rather than whether it runs
  s.exitedBadge.hidden = !away && (s.running || !(s.started || s.startsOnOpen));
  s.exitedBadge.textContent = away ? serverStateText(serverOf(s))
    : s.startsOnOpen ? 'Starts when you click it' : s.exitCode === null ? 'Not running' : `Exited (${s.exitCode})`;
  renderStrip(s);
  renderTileState(s);
  syncControlStatus(s);
}

// ---- the context meter
//
// How full a session's conversation is, on its tile: the tokens its agent holds against where it would compact on its
// own, or the model's window (see ContextUsage in ActivityReader.cs, and each agent's conversation store). A
// conversation answers worse long before it is full, so the meter turns amber, then red, well ahead of that. A click
// offers the agent's own compact command (agent.compact), typed as you could type it; any agent whose profile names one
// has a meter.

const CONTEXT_POLL_MS = 10_000;
const CONTEXT_WARM = 50, CONTEXT_HOT = 80;   // percent of the limit
const contextPct = (c) => Math.min(100, Math.round(c.tokens / c.limit * 100));
const contextLevel = (c) => { const p = contextPct(c); return p >= CONTEXT_HOT ? 'hot' : p >= CONTEXT_WARM ? 'warm' : ''; };
const kTokens = (n) => (n >= 1_000_000 ? (n / 1_000_000).toFixed(1).replace(/\.0$/, '') + 'M' : n >= 1000 ? Math.round(n / 1000) + 'k' : String(n));

/** The meter's numbers in words: for its tooltip and the session's tab tooltip. */
function contextLine(s) {
  const c = s.ctx;
  if (!c) return null;
  const of = `${kTokens(c.limit)}, ${c.limitIs ?? (c.learned ? 'where it last compacted on its own' : "the model's window")}`;
  const compacted = !c.compactions ? 'never compacted' : `compacted ${c.compactions === 1 ? 'once' : c.compactions + ' times'}${c.compactedAt ? `, last ${relTime(c.compactedAt)}` : ''}`;
  return `Context: ${kTokens(c.tokens)} tokens of ${of} (${contextPct(c)}%) · ${compacted}`;
}

/** The meter on a session's tile: a bar and a percentage, amber then red as it fills; a click opens its menu. */
function contextChip(s) {
  const c = s.ctx;
  if (!c) return null;
  return h('button', {
    class: 'chip ctx ' + contextLevel(c),
    title: `${contextLine(s)}\nClick to compact it`,
    onclick: (e) => { const r = e.currentTarget.getBoundingClientRect(); contextMenu(s, r.left, r.bottom + 2); },
  }, h('span', { class: 'ctx-bar' }, h('span', { style: `width: ${Math.max(6, contextPct(c))}%` })), contextPct(c) + '%',
  c.compactions ? h('span', { class: 'ctx-n' }, '↻' + c.compactions) : null);
}

/** Asks the app how full the session's conversation is, and redraws its tile's header when the answer has changed. */
async function loadContext(s) {
  if (!agentOf(s.command)?.compact || s.ctxLoading) return;   // only an agent that can be compacted has a meter
  s.ctxLoading = true;
  let c = null;
  try { const r = await request('context', { id: s.id }); c = r?.found ? r : null; } catch { /* the session went away, or its server can't say */ } finally { s.ctxLoading = false; }
  const key = (x) => (x ? [x.conversation, x.tokens, x.limit, x.compactions].join('|') : '');
  const changed = key(c) !== key(s.ctx ?? null);
  s.ctx = c;
  if (!changed || state.byId.get(s.id) !== s || !s.header) return;
  renderTileHeader(s);
  const tab = $(`.session-tab[data-id="${s.id}"]`);
  if (tab) tab.title = sessionTabTitle(s);
}

setInterval(() => {
  if (document.hidden) return;
  for (const s of state.sessions) if (s.running || s.ctx === undefined) loadContext(s);
}, CONTEXT_POLL_MS);
setTimeout(() => { for (const s of state.sessions) loadContext(s); }, 1500);

function contextMenu(s, x, y) {
  const agent = agentOf(s.command);
  showMenu(x, y, [
    { header: s.ctx ? `Context ${contextPct(s.ctx)}% · ${kTokens(s.ctx.tokens)} of ${kTokens(s.ctx.limit)} tokens` : 'Context' },
    { label: `Compact (${agent.compact})`, action: () => compactNow(s) },
  ]);
}

/**
 * Types the agent's compact command into the session, as you could. Only at its prompt: not working, and not asking
 * you something (a menu at its start counts, such as Codex offering an update, whose Enter would install it).
 */
function compactNow(s) {
  const why = !s.running ? 'isn’t running' : s.asking ? 'is asking you something' : s.act.state === 'working' ? 'is working' : null;
  if (why) { toast(`“${s.name}” ${why}. Compact it when it’s idle.`, true); return; }
  s.term.paste(agentOf(s.command).compact);
  enterAfterTyping(s);
  toast(`Asked “${s.name}” to compact its conversation.`);
}

function sessionTabTitle(s) {
  const by = s.startedBy && state.byId.get(s.startedBy);
  return [s.directory, s.git?.branch && `Branch: ${s.git.branch}`, by && (s.borrowed ? `Borrowed by “${by.name}” until it stops` : `Started by “${by.name}”`), s.server && serverTitle(serverOf(s)), statusText(s), conversationLine(s), contextLine(s), 'Click again to go back to all sessions · middle-click to close'].filter(Boolean).join('\n');
}

/**
 * What a Claude session's tooltips say about its own conversation, so one that isn't the conversation you expect shows
 * before you type into it. Null for other commands, and until it has been fetched (see loadConversationInfo).
 */
function conversationLine(s) {
  const agent = agentOf(s.command);
  if (!agent) return null;
  if (!s.conversation) {
    if (hasOption(agent.continue, s.command)) return `Conversation: the folder's latest, once ${agent.name} has picked it`;
    return agent.choosesId || hasOption(agent.ownConversation, s.command) ? null : `Conversation: a new one, once ${agent.name} has started it`;
  }
  const c = s.convInfo;
  if (c?.id !== s.conversation) return null;
  if (!c.saved) return 'Conversation: a new one, nothing in it yet';
  const started = c.started && new Date(c.started).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });
  return `Conversation: ${c.title}\n${started ? `Started ${started} · ` : ''}last used ${relTime(c.modified)}`;
}

/** Fetches the session's conversation for its tooltips when the pointer reaches its tab or tile header, so it's current. */
async function loadConversationInfo(s) {
  if (!agentOf(s.command) || !s.conversation) return;
  try { s.convInfo = await request('conversationInfo', { id: s.id }); } catch { return; }
  const tab = $(`.session-tab[data-id="${s.id}"]`);
  if (tab) tab.title = sessionTabTitle(s);
  s.header.querySelector('.tile-name')?.setAttribute('title', conversationLine(s) ?? '');
}

/**
 * A session's tab, with its Ctrl+1…9 (its own, see SessionSlots) and a pin when it's pinned. The label and the close
 * button are sibling buttons, since one button can't contain another: both stay reachable with Tab, and Enter or Space on the label
 * switches sessions. A click elsewhere on the tab counts as the label's. With `marks` (the list down the left), it also
 * shows which agent the session runs and where (see sessionMarks).
 */
function sessionTab(s, marks = false) {
  return h('div', {
    class: 'session-tab' + (state.expandedId === s.id ? ' active' : isOpen(s) ? ' in-pane' : '') + (['working', 'asking'].includes(statusClass(s)) ? ' ' + statusClass(s) : '') + ownColorClass(s),
    style: ownColorStyle(s),
    'data-id': s.id,
    title: sessionTabTitle(s),
    onmouseenter: () => loadConversationInfo(s),
    onclick: (e) => {
      if (e.target.closest('.tab-close')) return;
      // Clicking the session that's open (its terminal showing) goes back to the tiles; otherwise it opens the session,
      // or brings its terminal back in front of a diff or Conversation tab. Ctrl+click puts it beside the open session
      // (or the current one, on the tiles), or takes it out again.
      if (mod(e)) togglePane(s.id);
      else if (state.expandedId === s.id && docs.active === 'terminal') collapse();
      else expand(s.id);
    },
    onmousedown: (e) => { if (e.button === 1) e.preventDefault(); },   // no autoscroll cursor
    onauxclick: (e) => { if (e.button === 1) confirmRemove(s); },
    oncontextmenu: (e) => { e.preventDefault(); sessionMenu(s, e.clientX, e.clientY, 'sessionTab'); },
  }, h('button', { class: 'tab-label' },
    statusDot(s),
    s.pinned && h('span', { class: 'tab-pin', title: 'Pinned: first in its project (right-click › Unpin)' }, iconEl('pin')),
    // Down the left, its branch beneath the name.
    marks ? h('span', { class: 'tab-text' }, h('span', { class: 'tab-name' }, s.name), tabBranch(s)) : h('span', { class: 'tab-name' }, s.name),
    // Down the left, icons for its agent and where it runs; across the top, the server's name for a session on one.
    marks ? sessionMarks(s) : s.server &&h('span', { class: 'tab-server' + (serverDown(s) ? ' down' : ''), title: serverTitle(serverOf(s)) }, iconEl('server'), h('span', {}, serverName(serverOf(s)))),
    s.slot ? h('span', { class: 'key' }, `Ctrl+${s.slot}`) : null),
  // Closing a session tab removes the session, after the same confirmation as "Remove session…".
  h('button', { class: 'icon-btn small tab-close', title: 'Close session…', onclick: () => confirmRemove(s) }, iconEl('close')));
}

/** The branch the session's folder is on, for its row down the left; always there (empty until Git has said, or outside a repository) so it updates in place. */
function tabBranch(s) {
  const b = s.git?.branch || '';
  return h('span', { class: 'tab-branch' }, b && iconEl('branch'), b && h('span', {}, b));   // empty (and hidden) without one
}

/** Puts the session's branch on its tabs after a Git status: beneath the name down the left, and in their tooltips. */
function updateTabBranch(s) {
  for (const tab of document.querySelectorAll(`.session-tab[data-id="${s.id}"]`)) {
    tab.title = sessionTabTitle(s);
    tab.querySelector('.tab-branch')?.replaceWith(tabBranch(s));
  }
}

const AGENT_ICONS = { claude: 'agentClaude', codex: 'agentCodex' };   // by AgentProfile.Id

/**
 * Two small icons: the agent the session runs (in its colour, AgentProfile.Color; a terminal for any
 * other command) and where it runs (this computer, or its server, in red while that can't be reached).
 */
function sessionMarks(s) {
  const a = agentOf(s.command);
  const glyph = a ? AGENT_ICONS[a.id] ?? 'sparkle' : 'terminal';   // an agent with no icon of its own gets a generic one
  return h('span', { class: 'session-marks' },
    h('span', {
      class: 'session-mark agent' + (agentStyle(a) ? ' colored' : ''),
      style: agentStyle(a),
      title: a ? `Runs ${a.name}` : `Runs ${(s.command || '').trim().split(' ')[0] || 'a command'}: not a coding agent`,
    }, iconEl(glyph)),
    h('span', {
      class: 'session-mark where' + (s.server ? ' remote' : '') + (serverDown(s) ? ' down' : ''),
      title: s.server ? `${serverName(serverOf(s))}: ${serverStateText(serverOf(s))}` : 'Runs on this computer',
    }, iconEl(s.server ? 'server' : 'computer')));
}

/**
 * The + at the end of a project's sessions (or of them all, without projects): another session like one of them. A
 * project with no sessions has nothing to be like, so its + opens New session with the project picked, as its
 * right-click › New session… does (see projectNewSessionItems).
 */
function sessionPlus(sessions, where, projectId = null) {
  const like = sessions.find((s) => s.id === state.currentId) || sessions[0];
  if (!like) return h('button', {
    class: 'icon-btn small session-add', 'aria-label': `New session ${where}`,
    title: `New session ${where}: it has none yet`,
    onclick: () => showAddDialog('new', { project: projectId === UNKNOWN ? null : projectId }),
  }, iconEl('plus'));
  // Its menu starts with another like it (as Ctrl+Shift+T does for the session you're on), then the other ways.
  return h('button', {
    class: 'icon-btn small session-add', 'aria-label': `New session ${where}`, 'aria-haspopup': 'menu',
    title: `New session ${where}: another like ${like.name}, in the same folder${like.git?.isRepo ? ', in a new worktree' : ''}, in a different folder, or resuming a conversation`,
    onclick: (e) => quickAddMenu(like, e.currentTarget),
  }, iconEl('plus'));
}

function renderSessionTabs() {
  const host = $('#sessionTabs');
  // Visible sessions only, grouped by project. Each group is outlined in its project's colour and named once at its
  // start, so the tabs themselves carry no project tag. In the Left layout they're listed down the left instead.
  const shown = state.navLayout === 'left' ? [] : visibleSessions();
  const tabs = shown.map((s) => sessionTab(s));
  if (state.navLayout === 'left') {
    host.replaceChildren();
    renderNav();
  } else if (!state.projects.length) {
    // Nothing to group by: the sessions are still outlined as one group, as Unknown's would be, but with no name.
    host.replaceChildren(...(shown.length ? [h('div', { class: 'session-group unknown unnamed' }, tabs, sessionPlus(shown, 'like these'))] : []));
  } else {
    const groups = [];
    shown.forEach((s, i) => {
      const id = groupOf(s);
      if (!groups.length || groups[groups.length - 1].id !== id) {
        const p = projectOf(s);
        groups.push({ id, name: p ? p.name : UNKNOWN_NAME, color: p ? projectColor(p) : null, tabs: [], sessions: [] });
      }
      groups[groups.length - 1].tabs.push(tabs[i]);
      groups[groups.length - 1].sessions.push(s);
    });
    // A shown project with no sessions at all still gets its group, so its + is there for the first one.
    for (const [i, p] of state.projects.entries()) {
      if (state.hiddenProjects.has(p.id) || groupMembers(p.id).length) continue;
      const at = groups.findIndex((g) => g.id === UNKNOWN || state.projects.findIndex((q) => q.id === g.id) > i);
      groups.splice(at < 0 ? groups.length : at, 0, { id: p.id, name: p.name, color: projectColor(p), tabs: [], sessions: [] });
    }
    host.replaceChildren(...groups.map((g) => h('div', {
      class: 'session-group' + (g.color ? '' : ' unknown'),
      style: g.color ? `--proj:${g.color}` : null,
    },
    h('button', {
      class: 'session-group-label' + (projectViewShowing(g.id) ? ' active' : ''), 'data-project': g.id,
      title: `${g.color ? g.name : `${UNKNOWN_NAME}: sessions with no project`}\nClick for its Project view, its worktrees side by side (again to go back)`,
      onclick: () => toggleProjectView(g.id),
    }, iconEl('list'), g.name),   // the Project tab's icon, so it's clear the name opens something
    g.tabs,
    sessionPlus(g.sessions, g.color ? `in ${g.name}` : 'with no project', g.id))));
  }
  if (state.navLayout !== 'left') { const v = viewTabs(); if (v) host.prepend(v); }   // the side-by-side views' tabs come first
  syncStatus(host);
  $('#btnGrid').classList.toggle('active', !state.expandedId);
  revealActive(host, '.session-tab.active');   // e.g. after Ctrl+N opens a tab scrolled out of view
  renderDocTabs();
}

// ------------------------------------------------------------------ layout

/** The terminal's size inside a tile placed at `r` (its border, padding, header and rail taken off). */
const surfaceFor = (r) => ({ w: Math.max(200, Math.floor(r.w - 2 - 8 - RAIL_W)), h: Math.max(100, Math.floor(r.h - HEADER_H - stripH() - 2 - 4)) });

/** The size of a terminal open on its own; every session not side by side keeps it, so its tile is a true preview. */
function surfaceSize() {
  const r = $('#termPane').getBoundingClientRect();
  return surfaceFor({ w: r.width - 2 * PAD, h: r.height - 2 * PAD });
}

// ---- side by side
//
// Up to MAX_PANES sessions open at once, each a working terminal at the size of its pane (its console is resized to
// match, so the agent lays out for that width), not a scaled-down tile. state.paneIds holds them in order and
// state.expandedId the one with the keyboard; the Git panel, the tabs and the rail follow it, as they follow a session
// open on its own. One open session is simply the case with one pane.

/** A pane's narrowest width: MIN_PANE_COLS of the terminal's text (side by side's size, unless given), plus its rail and border. */
const paneMinWidth = (fontSize = paneFontSize()) => Math.ceil(MIN_PANE_COLS * fontSize * 0.6) + RAIL_W + 12;

/** Side by side's text size: its own (Ctrl+= there), else the one sessions open on their own have. */
const paneFontSize = () => state.paneFontSize ?? state.fontSize;

/** The text size session `s`'s terminal wants: side by side's in a pane, else (on its own, filling the area, a tile) the usual. */
const fontSizeFor = (s) => (sideBySide() && state.paneIds.includes(s.id) && state.paneZoom !== s.id ? paneFontSize() : state.fontSize);

/**
 * The shapes n sessions can take side by side (Arrange): groups of indexes into paneIds, as rows of panes ('rows') or as
 * columns of panes stacked one above another ('cols').
 */
const PANE_SHAPES = {
  2: [
    { id: 'row', label: 'Side by side', dir: 'rows', groups: [[0, 1]] },
    { id: 'col', label: 'One above the other', dir: 'cols', groups: [[0, 1]] },
  ],
  3: [
    { id: 'row', label: 'In a row', dir: 'rows', groups: [[0, 1, 2]] },
    { id: '2+1', label: 'Two over one', dir: 'rows', groups: [[0, 1], [2]] },
    { id: '1+2', label: 'One over two', dir: 'rows', groups: [[0], [1, 2]] },
    { id: '1|2', label: 'One beside two', dir: 'cols', groups: [[0], [1, 2]] },
    { id: '2|1', label: 'Two beside one', dir: 'cols', groups: [[0, 1], [2]] },
    { id: 'col', label: 'In a column', dir: 'cols', groups: [[0, 1, 2]] },
  ],
  4: [
    { id: 'grid', label: 'Two by two', dir: 'rows', groups: [[0, 1], [2, 3]] },
    { id: 'row', label: 'In a row', dir: 'rows', groups: [[0, 1, 2, 3]] },
    { id: 'col', label: 'In a column', dir: 'cols', groups: [[0, 1, 2, 3]] },
  ],
};

/** The terminal area's size. */
const stageSize = () => { const r = $('#termPane').getBoundingClientRect(); return { W: r.width, H: r.height }; };

/** Whether a shape fits a W×H area without a pane going narrower or shorter than it's useful. */
function shapeFits(shape, W, H) {
  const [across, down] = shape.dir === 'rows'
    ? [Math.max(...shape.groups.map((g) => g.length)), shape.groups.length]
    : [shape.groups.length, Math.max(...shape.groups.map((g) => g.length))];
  return (W - 2 * PAD - (across - 1) * GAP) / across >= paneMinWidth() && (H - 2 * PAD - (down - 1) * GAP) / down >= MIN_PANE_H;
}

/**
 * The shape n sessions take: the one picked for n (Arrange) while it fits, else the first that fits (so three go two over
 * one when a row of three would be too narrow), else the roomiest.
 */
function paneShape(n, W, H, v = activeView()) {
  const shapes = PANE_SHAPES[n];
  if (!shapes) return null;
  const picked = shapes.find((x) => x.id === (v?.shapes?.[n] ?? state.paneShapes[n]));
  if (picked && shapeFits(picked, W, H)) return picked;
  return shapes.find((x) => shapeFits(x, W, H)) ?? (n === 4 ? shapes[0] : n === 3 ? shapes[1] : shapes[0]);
}

/** Whether n panes fit in the terminal area in any shape. */
function paneRoom(n) {
  const { W, H } = stageSize();
  return (PANE_SHAPES[n] ?? []).some((x) => shapeFits(x, W, H));
}

/** The shares of a shape's groups, and of the panes in each group: as last dragged, else even. */
function paneShares(shape) {
  const key = `${shape.groups.flat().length}:${shape.id}`;
  const saved = activeView()?.splits?.[key];   // each view keeps its own
  const even = (k) => Array(k).fill(1 / k);
  const fits = (a, k) => Array.isArray(a) && a.length === k && a.every((x) => x > 0) && Math.abs(a.reduce((p, x) => p + x, 0) - 1) < 0.01;
  return {
    key,
    rows: fits(saved?.rows, shape.groups.length) ? [...saved.rows] : even(shape.groups.length),   // the groups'
    cols: shape.groups.map((g, i) => (fits(saved?.cols?.[i], g.length) ? [...saved.cols[i]] : even(g.length))),   // within each
  };
}

/**
 * Each open session's rectangle in a W×H terminal area, and the dividers between them (side by side). A shape of
 * columns is laid out as rows in the area turned on its side, then turned back.
 */
function paneLayout(W, H) {
  const ids = state.paneIds, rects = new Map(), dividers = [];
  if (ids.length === 1) rects.set(ids[0], { x: PAD, y: PAD, w: W - 2 * PAD, h: H - 2 * PAD });
  if (ids.length <= 1) return { rects, dividers };
  const shape = paneShape(ids.length, W, H), sh = paneShares(shape);
  const turned = shape.dir === 'cols';
  const [w0, h0] = turned ? [H, W] : [W, H];
  const put = (r) => (turned ? { x: r.y, y: r.x, w: r.h, h: r.w } : r);
  const divider = (d) => {
    const r = put(d);
    const across = turned ? (d.across === 'x' ? 'y' : 'x') : d.across;
    return { ...d, ...r, across, min: across === 'x' ? paneMinWidth() : MIN_PANE_H };
  };
  const spanH = h0 - 2 * PAD - (shape.groups.length - 1) * GAP;
  let y = PAD;
  shape.groups.forEach((group, ri) => {
    const rh = spanH * sh.rows[ri], spanW = w0 - 2 * PAD - (group.length - 1) * GAP;
    let x = PAD;
    group.forEach((idx, ci) => {
      const w = spanW * sh.cols[ri][ci];
      rects.set(ids[idx], put({ x, y, w, h: rh }));
      x += w;
      if (ci < group.length - 1) dividers.push(divider({ shares: sh, list: sh.cols[ri], at: ci, span: spanW, across: 'x', x, y, w: GAP, h: rh }));
      x += GAP;
    });
    y += rh;
    if (ri < shape.groups.length - 1) dividers.push(divider({ shares: sh, list: sh.rows, at: ri, span: spanH, across: 'y', x: PAD, y, w: w0 - 2 * PAD, h: GAP }));
    y += GAP;
  });
  return { rects, dividers };
}

/** How many of a view's sessions it shows: those on screen if it's showing, else those in shown projects. */
const viewCount = (v) => (v && sideBySide() && v.id === state.viewId ? state.paneIds.length : viewMembers(v).filter(isVisible).length);

/**
 * Picks the shape for view `v`'s number of sessions (by default the view showing), from now on; a view in its tab takes
 * it the next time it's shown. It's also where a new view of that many starts.
 */
function arrangePanes(id, v = activeView()) {
  const n = v ? viewCount(v) : state.paneIds.length;
  if (v) { (v.shapes ??= {})[n] = id; saveViews(); }
  state.paneShapes[n] = id;
  store.set('paneShapes', state.paneShapes);
  layout();
  renderSessionTabs();   // the view's tab shows its shape
}

/** A shape's picture for its menu item: its panes as small boxes, placed as paneLayout places them. */
function shapeIcon(shape) {
  const X = 1.5, Y = 2.5, W = 13, H = 11, G = 1.4;   // a landscape frame, like the terminal area
  const turned = shape.dir === 'cols';
  const [w0, h0] = turned ? [H, W] : [W, H];
  const boxes = [];
  const gh = (h0 - (shape.groups.length - 1) * G) / shape.groups.length;
  shape.groups.forEach((g, ri) => {
    const gw = (w0 - (g.length - 1) * G) / g.length;
    g.forEach((_, ci) => {
      const r = { x: ci * (gw + G), y: ri * (gh + G), w: gw, h: gh };
      boxes.push(turned ? { x: r.y, y: r.x, w: r.h, h: r.w } : r);
    });
  });
  const t = document.createElement('template');
  t.innerHTML = `<svg class="ic shape-ic" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.1">${boxes.map((b) =>
    `<rect x="${(X + b.x).toFixed(2)}" y="${(Y + b.y).toFixed(2)}" width="${b.w.toFixed(2)}" height="${b.h.toFixed(2)}" rx=".7"/>`).join('')}</svg>`;
  return t.content.firstChild;
}

/**
 * Arrange's items for view `v` (by default the one showing), showing or not: the shapes for its number of sessions,
 * those too cramped here left out.
 */
function arrangeItems(v = activeView()) {
  const n = v ? viewCount(v) : state.paneIds.length;
  if (n < 2 || !PANE_SHAPES[n]) return [];
  const { W, H } = stageSize();
  const now = paneShape(n, W, H, v);
  // The one in use keeps its picture, lit, rather than a tick in its place.
  return [{ header: 'Arrange' }, ...PANE_SHAPES[n].map((x) => shapeFits(x, W, H) && {
    label: x.label, icon: shapeIcon(x), cls: x === now ? 'current' : '', action: () => arrangePanes(x.id, v),
  })];
}

/** The dividers between panes: drag one to share the space differently (kept per arrangement); double-click evens up. */
function renderPaneDividers(dividers) {
  let holder = $('#paneDividers');
  if (!holder) { holder = h('div', { id: 'paneDividers' }); $('#termPane').append(holder); }
  if (holder.querySelector('.dragging')) return;   // the one being dragged stays under the pointer
  holder.replaceChildren(...dividers.map((d) => {
    const el = h('div', {
      class: 'pane-divider ' + d.across, title: 'Drag to resize; double-click to even up',
      style: `left:${d.x}px;top:${d.y}px;width:${d.w}px;height:${d.h}px`,
    });
    const save = (keep = false) => {
      const v = activeView();
      if (!v) return;
      (v.splits ??= {})[d.shares.key] = { rows: d.shares.rows, cols: d.shares.cols };
      if (keep) saveViews();
    };
    el.addEventListener('pointerdown', (e) => {
      if (e.button !== 0) return;
      e.preventDefault();
      el.setPointerCapture(e.pointerId);
      el.classList.add('dragging');
      const start = d.across === 'x' ? e.clientX : e.clientY;
      const pair = d.list[d.at] + d.list[d.at + 1], first = d.list[d.at];
      const least = Math.min(pair / 2, d.min / d.span);   // neither side narrower than a pane can usefully be
      const move = (ev) => {
        const moved = ((d.across === 'x' ? ev.clientX : ev.clientY) - start) / d.span;
        d.list[d.at] = Math.max(least, Math.min(pair - least, first + moved));
        d.list[d.at + 1] = pair - d.list[d.at];
        save();
        const pos = (d.across === 'x' ? d.x : d.y) + (d.list[d.at] - first) * d.span;   // where the panes now meet
        el.style[d.across === 'x' ? 'left' : 'top'] = pos + 'px';
        layout(true);
      };
      const up = () => {
        el.classList.remove('dragging');
        el.removeEventListener('pointermove', move);
        el.removeEventListener('lostpointercapture', up);
        save(true);
        layout(true);
      };
      el.addEventListener('pointermove', move);
      el.addEventListener('lostpointercapture', up);
    });
    el.addEventListener('dblclick', () => {
      d.list[d.at] = d.list[d.at + 1] = (d.list[d.at] + d.list[d.at + 1]) / 2;
      save(true);
      layout(true);
    });
    return el;
  }));
}

const refit = debounce(() => {
  for (const s of state.sessions) { fitTerm(s); syncPtySize(s); }
}, 60);

function layout(instant = false) {
  if (instant) document.body.classList.add('no-anim');
  applySplit();   // the text size may have changed how narrow the terminal can go beside a tab
  const stage = $('#termPane').getBoundingClientRect();
  const W = stage.width, H = stage.height;
  const sz = surfaceSize();
  state.surface = sz;
  // The open sessions' places. Side by side, one filling the area (paneZoom) takes all of it; the others stay their
  // pane's size behind it, so going back doesn't resize them twice.
  const { rects, dividers } = paneLayout(W, H);
  const zoom = sideBySide() && rects.has(state.paneZoom) ? state.paneZoom : null;
  const whole = { x: PAD, y: PAD, w: W - 2 * PAD, h: H - 2 * PAD };
  state.paneRects = new Map([...rects].map(([id, r]) => [id, id === zoom ? whole : r]));
  renderPaneDividers(zoom ? [] : dividers);
  let resized = false;
  for (const s of state.sessions) {
    const r = state.paneRects.get(s.id), want = r ? surfaceFor(r) : sz;
    const w = want.w + 'px', hh = want.h + 'px';
    if (s.term && setTermText(s)) resized = true;
    if (s.surface.style.width !== w || s.surface.style.height !== hh) {
      s.surface.style.width = w;
      s.surface.style.height = hh;
      resized = true;
    }
  }
  if (resized) refit();

  // Sessions in hidden projects keep running; their tiles are just taken out of the grid.
  const shown = visibleSessions();
  for (const s of state.sessions) s.tile.classList.toggle('off-project', !shown.includes(s));
  const n = shown.length;
  // Pick the column count that gives the largest terminal preview.
  let best = { cols: 1, scale: 0 };
  for (let cols = 1; cols <= n; cols++) {
    const rows = Math.ceil(n / cols);
    const tw = (W - 2 * PAD - (cols - 1) * GAP) / cols;
    const th = (H - 2 * PAD - (rows - 1) * GAP) / rows;
    const scale = Math.min(tw / sz.w, (th - HEADER_H) / sz.h);
    if (scale > best.scale) best = { cols, scale, tw, th, rows };
  }

  shown.forEach((s, i) => {
    const t = s.tile;
    const expanded = isOpen(s);
    t.classList.toggle('expanded', expanded);
    t.classList.toggle('concealed', !!state.expandedId && (!expanded || (!!zoom && zoom !== s.id)));
    t.classList.toggle('current', state.currentId === s.id);
    t.classList.toggle('paired', expanded && sideBySide());                          // one of several side by side
    t.classList.toggle('pane-focus', expanded && sideBySide() && state.expandedId === s.id);   // …the one with the keyboard
    let x, y, w, hh, scale;
    if (expanded) {
      ({ x, y, w, h: hh } = state.paneRects.get(s.id) ?? whole); scale = 1;
    } else {
      const c = i % best.cols, r = Math.floor(i / best.cols);
      // Centre a partially filled last row.
      const inRow = r === best.rows - 1 ? n - r * best.cols : best.cols;
      const rowOffset = (best.cols - inRow) * (best.tw + GAP) / 2;
      x = PAD + rowOffset + c * (best.tw + GAP); y = PAD + r * (best.th + GAP); w = best.tw; hh = best.th;
      scale = Math.min(1, best.scale);
    }
    Object.assign(t.style, { left: x + 'px', top: y + 'px', width: w + 'px', height: hh + 'px' });
    const bodyW = w - 2 - 12;
    const offX = expanded ? 0 : Math.max(0, (bodyW - sz.w * scale) / 2);
    s.surface.style.transform = `translate(${offX}px, 0) scale(${scale})`;
  });
  placePaneDoc();

  // The keyboard moved from one open session to another (a click, Ctrl+Tab, a tab): its name shows for a moment.
  // Opening one from the tiles doesn't: you've just picked it.
  const was = state.keyboardId;
  state.keyboardId = state.expandedId;
  if (was && state.expandedId && was !== state.expandedId && cues.flash) flashName(state.byId.get(state.expandedId));

  if (instant) requestAnimationFrame(() => requestAnimationFrame(() => document.body.classList.remove('no-anim')));
}

new ResizeObserver(() => layout(true)).observe($('#termPane'));

/** Opens a session full-size, or, when it's one of the sessions side by side, gives it the keyboard there. */
function expand(id) {
  if (sideBySide() && state.paneIds.includes(id)) focusPane(id, true);
  else openPanes([id]);
}

/**
 * Opens these sessions as working terminals (side by side when more than one), `focusId` with the keyboard. Side by
 * side, they're view `viewId`'s sessions; by default the view showing's (changing it), or with none showing, or null,
 * a new view (or one that has just these sessions already).
 */
function openPanes(ids, focusId = ids[0], viewId = sideBySide() ? state.viewId : null) {
  ids = [...new Set(ids)].filter((id) => { const x = state.byId.get(id); return x && isVisible(x); }).slice(0, MAX_PANES);
  if (!ids.length) { collapse(); return; }
  if (!ids.includes(focusId)) focusId = ids[0];
  const s = state.byId.get(focusId);
  closeMenu();
  if (docs.active !== 'terminal') showTerminalDoc();
  const was = state.byId.get(state.expandedId);
  if (was && !ids.includes(was.id)) was.term.blur();
  state.paneIds = ids;
  state.paneZoom = null;
  state.expandedId = focusId;
  // One session on its own leaves the views in their tabs, to come back to.
  state.viewId = ids.length > 1 ? bindView(ids, viewId) : null;
  if (state.viewId) saveView();
  setAttention(s, false);
  const switched = state.currentId !== focusId;
  if (switched) { state.currentId = focusId; store.set('currentId', focusId); }
  renderSessionPicker();   // the open sessions only
  layout();
  const open = ids.map((id) => state.byId.get(id));
  for (const x of open) {
    if (!x.startsOnOpen) continue;
    fitTerm(x);   // now, not after refit's pause, so Claude starts at its pane's size
    startSession(x);
  }
  for (const x of state.sessions) renderTileHeader(x);
  renderSessionTabs();
  setTimeout(() => s.term.focus(), 30);
  for (const x of open) { renderTermRail(x); refreshTermRail(x); }
  // Last, so a fault in the Git panel can never stop the terminal from opening.
  if (switched) {
    try { renderGit(); } catch (err) { console.error('Git panel render failed', err); }
  }
}

/**
 * Side by side, gives the keyboard (and with it the Git panel and the tabs) to another of the open sessions. toTerminal:
 * its terminal comes back in front of a diff or Conversation tab shown in its pane.
 */
function focusPane(id, toTerminal = false) {
  const s = state.byId.get(id);
  if (!s || !isOpen(s)) return;
  if (state.paneZoom && state.paneZoom !== id) state.paneZoom = id;   // one filling the area: the one you went to does
  const switched = state.expandedId !== id;
  state.expandedId = id;
  if (sideBySide()) saveView();
  setAttention(s, false);
  if (state.currentId !== id) { state.currentId = id; store.set('currentId', id); }
  if (toTerminal && docs.paneOf === id && activeTab()) showTerminalDoc();
  layout();
  if (switched) {
    renderSessionTabs();
    renderSessionPicker();
    syncDocTabs();
    renderTermRail(s);
  }
  for (const x of state.paneIds) renderTileHeader(state.byId.get(x));
  const covered = activeTab() && (!docs.paneOf || docs.paneOf === id);
  if (!covered && !s.surface.contains(document.activeElement)) setTimeout(() => s.term.focus(), 0);
  if (switched) {
    try { renderGit(); } catch (err) { console.error('Git panel render failed', err); }
  }
}

/**
 * Ctrl+click: puts a session beside the open ones (on the tiles, beside the current one, the tile with the accent
 * border), or takes it out of them; it keeps running either way.
 */
function togglePane(id) {
  const s = state.byId.get(id);
  if (!s || !isVisible(s)) return;
  if (isOpen(s)) {
    const at = state.paneIds.indexOf(id), rest = state.paneIds.filter((x) => x !== id);
    if (!rest.length) { collapse(); return; }
    if (rest.length === 1) deleteView(state.viewId);   // down to one: there's no view left to come back to
    openPanes(rest, state.expandedId === id ? rest[Math.max(0, at - 1)] : state.expandedId);
    return;
  }
  const cur = state.byId.get(state.currentId);
  const base = state.paneIds.length ? state.paneIds : cur && cur !== s && isVisible(cur) ? [cur.id] : [];
  if (base.length >= MAX_PANES) { toast(`Up to ${MAX_PANES} sessions fit side by side. Ctrl+click one's tab to take it out first.`, true); return; }
  if (base.length && !paneRoom(base.length + 1)) { toast(`There isn't room for ${base.length + 1} sessions side by side. Make the window bigger, the font smaller (Ctrl+-) or hide the side panel.`, true); return; }
  openPanes([...base, id], id);
}

/** Side by side, two sessions trade places (a header dragged onto another's pane). */
function swapPanes(a, b) {
  const ids = [...state.paneIds], i = ids.indexOf(a), j = ids.indexOf(b);
  if (i < 0 || j < 0) return;
  [ids[i], ids[j]] = [ids[j], ids[i]];
  state.paneIds = ids;
  saveView();
  layout();
  renderSessionTabs();
}

// ---- views
//
// Sessions side by side are a view you can come back to, and there can be several: each keeps its sessions, the one
// with the keyboard, its shape and its divider sizes, under a tab at the head of the session tabs (across the top, or
// the list down the left), while you work in one session on its own or look at the tiles, and across restarts. A
// session can be in more than one view; only one shows at a time.

const viewById = (id) => state.views.find((v) => v.id === id) ?? null;
/** The view showing, side by side. */
const activeView = () => (sideBySide() ? viewById(state.viewId) : null);
const saveViews = () => store.set('sideViews', state.views);

/** A view's sessions that still exist, in its order. */
const viewMembers = (v) => (v?.ids ?? []).map((id) => state.byId.get(id)).filter(Boolean);

/** A view's picture: the shape its sessions (those shown) take in this window, as Arrange draws it. */
function viewIcon(v) {
  const n = viewMembers(v).filter(isVisible).length;
  const { W, H } = stageSize();
  const shape = paneShape(n, W, H, v);
  return shape ? shapeIcon(shape) : iconEl('sideBySide');
}

/** Its name: yours, else its sessions'. */
const viewName = (v) => v.name || viewMembers(v).map((x) => x.name).join(' + ');

/**
 * The view these sessions go side by side as: `viewId`'s, else one that has just these sessions already, else a new one
 * (starting from the shape last picked for that many). Returns its id.
 */
function bindView(ids, viewId) {
  if (viewById(viewId)) return viewId;
  const same = state.views.find((v) => v.ids.length === ids.length && ids.every((id) => v.ids.includes(id)));
  if (same) return same.id;
  const v = { id: newViewId(), name: null, ids: [...ids], focus: ids[0], shapes: {}, splits: {} };
  state.views.push(v);
  saveViews();
  return v.id;
}

/** Keeps the view showing as its sessions now are. Any of it in a hidden project stays in it, for when it's shown. */
function saveView() {
  const v = viewById(state.viewId);
  if (!v) return;
  const hidden = viewMembers(v).filter((x) => !isVisible(x) && !state.paneIds.includes(x.id)).map((x) => x.id);
  v.ids = [...state.paneIds, ...hidden].slice(0, MAX_PANES);
  v.focus = state.expandedId;
  saveViews();
}

function deleteView(id) {
  state.views = state.views.filter((v) => v.id !== id);
  if (state.viewId === id) state.viewId = null;
  saveViews();
}

/** After sessions are removed: each view keeps the rest, or goes once fewer than two are left. */
function pruneView() {
  let changed = false;
  for (const v of [...state.views]) {
    const ids = viewMembers(v).map((x) => x.id);
    if (ids.length === v.ids.length) continue;
    changed = true;
    if (ids.length < 2) { deleteView(v.id); continue; }
    v.ids = ids;
    if (!ids.includes(v.focus)) v.focus = ids[0];
  }
  if (changed) saveViews();
}

/** Opens a view as it was left: its sessions (those in shown projects), shape, divider sizes and the one with the keyboard. */
function showView(id) {
  const v = viewById(id);
  if (!v) return;
  const ids = viewMembers(v).filter(isVisible).map((x) => x.id);
  if (ids.length < 2) { toast('The sessions in this view are in hidden projects. Show their projects to open it.', true); return; }
  openPanes(ids, v.focus, v.id);
}

/** Forgets a view (its sessions keep running); back to one session on its own if it was showing. */
function closeView(id) {
  const showing = sideBySide() && state.viewId === id;
  deleteView(id);
  if (showing) openPanes([state.expandedId]);
  else renderSessionTabs();
}

/** The view showing, as a new view of its own (to change one way without losing the other). */
function copyView() {
  const v = activeView();
  if (!v) return;
  const copy = { ...structuredClone(v), id: newViewId(), name: v.name ? `${v.name} (copy)` : null };
  state.views.splice(state.views.indexOf(v) + 1, 0, copy);
  state.viewId = copy.id;
  saveViews();
  renderSessionTabs();
  toast(`Saved as a new view. Changes from now on are to “${viewName(copy)}”.`);
}

/**
 * A session menu's Add to view ▸: the views it isn't in, each with its shape and its sessions' dots (a full one greyed,
 * saying why), and a new view with it. Left out with no view to add it to.
 */
function addToViewItem(s) {
  const views = state.views.filter((v) => !v.ids.includes(s.id) && viewMembers(v).filter(isVisible).length > 1);
  if (!views.length) return null;
  return {
    label: 'Add to view', icon: 'sideBySide',
    submenu: [
      ...views.map((v) => {
        const full = v.ids.length >= MAX_PANES;
        return {
          label: h('span', { class: 'menu-view' }, h('span', { class: 'menu-view-name' }, viewName(v)),
            h('span', { class: 'view-dots' }, viewMembers(v).filter(isVisible).map((x) => h('span', { class: 'dot ' + dotState(x).cls })))),
          icon: viewIcon(v), disabled: full,
          title: full ? `“${viewName(v)}” already has ${MAX_PANES} sessions, as many as fit side by side. Take one out first.` : null,
          action: () => addToView(v.id, s.id),
        };
      }),
      '-',
      { label: 'New view with this session…', action: () => showSideBySideDialog(s, null) },
    ],
  };
}

/** Arrange ▸ for view `v` (by default the one showing): the shapes for its number (see arrangeItems), shown by the one in use. */
function arrangeItem(v = activeView()) {
  const shapes = arrangeItems(v).filter((x) => x && !x.header);
  if (!shapes.length) return null;
  return { label: 'Arrange', icon: shapes.find((x) => x.cls === 'current')?.icon.cloneNode(true) ?? 'sideBySide', submenu: shapes };
}

/** Puts a session into a view and shows the view, with it taking the keyboard. */
function addToView(viewId, sessionId) {
  const v = viewById(viewId);
  if (!v || v.ids.includes(sessionId)) return;
  const ids = [...viewMembers(v).filter(isVisible).map((x) => x.id), sessionId];
  if (!paneRoom(ids.length)) { toast(`There isn't room for ${ids.length} sessions side by side. Make the window bigger, the font smaller (Ctrl+-) or hide the side panel.`, true); return; }
  openPanes(ids, sessionId, v.id);
}

function renameView(id) {
  const v = viewById(id);
  if (!v) return;
  const input = h('input', { type: 'text', value: v.name ?? '', placeholder: viewMembers(v).map((x) => x.name).join(' + '), maxlength: 60 });
  const save = () => { v.name = input.value.trim() || null; saveViews(); closeModal(); renderSessionTabs(); };
  input.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); save(); } });
  openModal('Rename view', h('div', {}, h('div', { class: 'field' }, input),
    h('div', { class: 'help' }, 'Leave it empty to name it after its sessions.')),
  [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), h('button', { class: 'btn primary', onclick: save }, 'Save')]);
}

/** Moves view `id` before or after view `targetId` (its tab dragged). */
function moveView(id, targetId, before) {
  const ids = moveId(state.views.map((v) => v.id), id, targetId, before);
  state.views.sort((a, b) => ids.indexOf(a.id) - ids.indexOf(b.id));
  saveViews();
  renderSessionTabs();
}

/** The views' tabs, first among the session tabs: each with two or more of its sessions shown. */
const MAX_TOP_VIEWS = 3;   // across the top, views past these go in Views ▾, so the session tabs keep their room

function viewTabs(down = false) {
  // Numbered among those shown, as Ctrl+Shift+1…9 counts them.
  const shown = state.views.filter((v) => viewMembers(v).filter(isVisible).length > 1);
  if (!shown.length) return down ? viewHint() : null;
  if (down || shown.length <= MAX_TOP_VIEWS) return h('div', { class: 'view-tabs' + (down ? ' down' : '') }, shown.map((v, i) => viewTab(v, i, down)));
  // Across the top: the first few, the one showing always among them, and the rest in Views ▾.
  const on = shown.find((v) => sideBySide() && v.id === state.viewId);
  const first = shown.slice(0, MAX_TOP_VIEWS);
  if (on && !first.includes(on)) first[MAX_TOP_VIEWS - 1] = on;
  const rest = shown.filter((v) => !first.includes(v));
  const asking = rest.some((v) => viewMembers(v).some((x) => isVisible(x) && dotState(x).cls === 'asking'));
  return h('div', { class: 'view-tabs' },
    first.map((v) => viewTab(v, shown.indexOf(v), false)),
    h('button', {
      class: 'view-more' + (asking ? ' asking' : ''), title: `${rest.length} more view${rest.length === 1 ? '' : 's'}`,
      onclick: (e) => { const r = e.currentTarget.getBoundingClientRect(); viewsMenu(shown, r.left, r.bottom + 2); },
    }, iconEl('sideBySide'), 'Views', h('span', { class: 'view-more-count' }, `+${rest.length}`), iconEl('chevD')));
}

/**
 * Down the left with no views yet, where they'd be: one line on how to make one (Ctrl+click), cut short with … when the
 * list is narrow and said in full in its tooltip; a click opens New view. It goes once there's a view, and isn't shown
 * with fewer than two sessions, as there's nothing to put side by side.
 */
function viewHint() {
  if (visibleSessions().length < 2) return null;
  const cur = currentSession() ?? visibleSessions()[0];
  const key = IS_MAC ? '⌘' : 'Ctrl';
  return h('div', { class: 'view-tabs down' }, h('div', {
    class: 'view-hint',
    title: `Side-by-side views: work in up to ${MAX_PANES} sessions at once, each at full size.\n`
      + `${key}+click a session's tab or tile to put it beside the one that's open (or the current one, on the tiles).\n`
      + 'Click here to pick the sessions for a new view.',
    onclick: () => showSideBySideDialog(cur, null),
  },
  iconEl('sideBySide'),
  h('span', { class: 'view-hint-text' }, h('kbd', {}, key), '+click sessions to see them side by side')));
}

/** Views ▾: every view, each with its shape, name and sessions' dots, the one showing ticked. */
function viewsMenu(views, x, y) {
  showMenu(x, y, [
    { header: 'Side-by-side views' },
    ...views.map((v, i) => ({
      label: h('span', { class: 'menu-view' }, h('span', { class: 'menu-view-name' }, viewName(v)),
        h('span', { class: 'view-dots' }, viewMembers(v).filter(isVisible).map((x) => h('span', { class: 'dot ' + dotState(x).cls })))),
      icon: viewIcon(v), cls: sideBySide() && v.id === state.viewId ? 'current' : '',
      kbd: i < 9 ? `Ctrl+Shift+${i + 1}` : null,
      action: () => showView(v.id),
    })),
  ]);
  syncStatus(openMenuEl);
}

function viewTab(v, i, down) {
  const members = viewMembers(v).filter(isVisible);
  if (members.length < 2) return null;
  const showing = sideBySide() && state.viewId === v.id;
  const key = i < 9 ? `Ctrl+Shift+${i + 1}` : '';
  // One line: its name and its sessions' dots. Down the left, ▾ lists the sessions beneath it (kept per view);
  // across the top it's always one line, the names in its tooltip.
  const open = down && !!v.expanded;
  const dot = (x) => h('span', { class: 'dot ' + dotState(x).cls, title: `${x.name}: ${statusText(x)}` });
  return h('div', {
    class: 'view-tab' + (showing ? ' active' : '') + (down ? ' down' : '') + (open ? ' open' : '') + (members.some((x) => dotState(x).cls === 'asking') ? ' asking' : ''),
    'data-id': v.id,
    title: `${viewName(v)}${v.name ? `: ${members.map((x) => x.name).join(', ')}` : ''}\n`
      + `${showing ? 'Click to go back to all sessions' : `Click to show them side by side${key ? ` (${key})` : ''}`}; right-click to arrange, rename or close it`,
    onclick: (e) => {
      if (e.target.closest('.tab-close, .nest-toggle')) return;
      if (showing && docs.active === 'terminal') collapse();
      else showView(v.id);
    },
    oncontextmenu: (e) => { e.preventDefault(); viewMenu(v, e.clientX, e.clientY); },
  },
  down && h('button', {
    class: 'nest-toggle', 'aria-expanded': String(open), title: open ? 'Hide its sessions' : 'Show its sessions',
    onclick: (e) => { e.stopPropagation(); v.expanded = !open; saveViews(); renderSessionTabs(); },
  }, iconEl('chevD')),
  h('button', { class: 'tab-label' }, viewIcon(v),   // its shape
    h('span', { class: 'view-text' },
      h('span', { class: 'view-head' },
        // Across the top, one with no name of its own says how many sessions, its names in its tooltip.
        h('span', { class: 'view-title' }, down || v.name ? viewName(v) : `${members.length} sessions`),
        !open && h('span', { class: 'view-dots' }, members.map((x) => h('span', { class: 'view-member', 'data-sid': x.id }, dot(x))))),
      open && h('span', { class: 'view-members' }, members.map((x) => h('span', { class: 'view-member' + ownColorClass(x), style: ownColorStyle(x), 'data-sid': x.id },
        dot(x), h('span', { class: 'view-name' }, x.name)))))),
  h('button', { class: 'icon-btn small tab-close', title: 'Close the view (its sessions keep running)', onclick: () => closeView(v.id) }, iconEl('close')));
}

function viewMenu(v, x, y) {
  const showing = sideBySide() && state.viewId === v.id;
  const anyone = state.byId.get(v.focus) ?? viewMembers(v)[0];
  showMenu(x, y, [
    showing ? { label: 'Back to all sessions', kbd: 'Shift+Esc', action: collapse } : { label: 'Show side by side', action: () => showView(v.id) },
    arrangeItem(v),   // showing or not: one in its tab takes the shape next time it shows
    showing && paneFontItem(),
    '-',
    { label: 'Change sessions…', action: () => showSideBySideDialog(anyone, v.id) },
    { label: 'Rename…', action: () => renameView(v.id) },
    showing && { label: 'Save as a new view', action: copyView },
    { label: 'New view…', action: () => showSideBySideDialog(currentSession() ?? anyone, null) },
    '-',
    { label: 'Close view', action: () => closeView(v.id) },
  ]);
}

/** Keeps the dots on the views' tabs in step with a session's (see renderTileState). */
function updateViewTab(s) {
  for (const el of document.querySelectorAll(`.view-tab .view-member[data-sid="${s.id}"] .dot`)) {
    el.className = 'dot ' + dotState(s).cls;
    el.title = statusText(s);
  }
  for (const tab of document.querySelectorAll('.view-tab')) {
    tab.classList.toggle('asking', viewMembers(viewById(tab.dataset.id)).some((x) => isVisible(x) && dotState(x).cls === 'asking'));
  }
}

/** Side by side, one session fills the area for a while (to read a wide diff, say), or goes back beside the others. */
function zoomPane(id) {
  if (!sideBySide() || !state.paneIds.includes(id)) return;
  state.paneZoom = state.paneZoom === id ? null : id;
  focusPane(id);
}

/**
 * Picks the sessions to see side by side, `s` among them: for view `viewId` (its sessions to start with), a new view
 * (null; the current session to start with), or by default the view showing (else a new one).
 */
function showSideBySideDialog(s, viewId = sideBySide() ? state.viewId : null) {
  const shown = visibleSessions();
  const v = viewById(viewId);
  const picked = new Set(v ? v.ids : [state.currentId]);
  picked.add(s.id);
  for (const id of [...picked]) if (!shown.some((x) => x.id === id)) picked.delete(id);
  while (picked.size > MAX_PANES) picked.delete([...picked][0]);
  const ok = h('button', {
    class: 'btn primary',
    onclick: () => { closeModal(); openPanes(shown.filter((x) => picked.has(x.id)).map((x) => x.id), s.id, v ? v.id : null); },
  }, v ? 'Show side by side' : 'Create view');
  const note = h('div', { class: 'help' });
  const boxes = shown.map((x) => h('input', {
    type: 'checkbox', checked: picked.has(x.id),
    onchange: (e) => { if (e.target.checked) picked.add(x.id); else picked.delete(x.id); sync(); },
  }));
  const sync = () => {
    const full = picked.size >= MAX_PANES;
    boxes.forEach((b) => { b.disabled = full && !b.checked; });
    const room = picked.size < 2 || paneRoom(picked.size);
    ok.disabled = picked.size < 2 || !room;
    note.textContent = picked.size < 2 ? 'Tick two or more.'
      : !room ? `${picked.size} don't fit beside each other at this window size; make the window bigger or the font smaller.`
        : full ? `Up to ${MAX_PANES} sessions fit side by side.` : '';
  };
  sync();
  openModal(v ? `Side by side: ${viewName(v)}` : 'New side-by-side view', h('div', { class: 'side-by-side-pick' },
    h('div', {}, 'Each one works at its own pane’s size. Ctrl+click a tab or tile later to add or take out one.'),
    h('div', { class: 'scope-boxes' }, shown.map((x, i) => h('label', { class: 'perms-radio' },
      boxes[i], statusDot(x), x.name, projectOf(x) ? h('span', { class: 'proj-tag', style: `--proj:${projectColor(projectOf(x))}` }, projectOf(x).name) : null))),
    note),
  [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), ok]);
}

/** Takes out of the open sessions any that `keep` turns down (removed, or in a project being hidden). */
function dropPanes(keep) {
  const before = state.paneIds;
  state.paneIds = before.filter(keep);
  if (state.paneIds.length === before.length) return;
  if (!state.paneIds.includes(state.paneZoom)) state.paneZoom = null;
  if (state.expandedId && !state.paneIds.includes(state.expandedId)) {
    state.byId.get(state.expandedId)?.term.blur();
    state.expandedId = state.paneIds[0] ?? null;
    if (state.expandedId) { state.currentId = state.expandedId; store.set('currentId', state.currentId); }
  }
  for (const id of state.paneIds) { const x = state.byId.get(id); if (x) renderTileHeader(x); }
  if (docs.paneOf) showDocs();   // a tab in a pane that's gone: in another, or over the area once one session is left
}

function collapse() {
  if (!state.expandedId) return;
  const s = state.byId.get(state.expandedId);
  state.expandedId = null;
  state.paneIds = [];
  state.paneZoom = null;
  state.viewId = null;
  s?.term.blur();
  layout();
  if (docs.paneOf) showDocs();   // a tab that had a pane covers the area again
  for (const x of state.sessions) renderTileHeader(x);
  renderSessionTabs();
  renderSessionPicker();   // any visible session can be picked again
}

function cycle(delta) {
  if (sideBySide()) {   // round the sessions side by side
    const ids = state.paneIds, i = ids.indexOf(state.expandedId);
    focusPane(ids[(i + delta + ids.length) % ids.length], true);
    return;
  }
  const shown = visibleSessions();
  if (!shown.length) return;
  const idx = shown.findIndex((s) => s.id === (state.expandedId ?? state.currentId));
  const next = shown[(idx + delta + shown.length) % shown.length];
  expand(next.id);
}

// ---- terminal text: the font, size and line spacing (Terminal text under the palette button)

/** Gives a terminal the font, size and line spacing it should have now; true when any changed, so it needs fitting again. */
function setTermText(s) {
  const options = s.term.options;
  const want = { fontFamily: termFontFamily(), fontSize: fontSizeFor(s), lineHeight: state.termLineHeight };
  let changed = false;
  for (const [name, value] of Object.entries(want)) if (options[name] !== value) { options[name] = value; changed = true; }
  return changed;
}

/** Whether a font is on this computer: text set in it is the same width whatever comes after it in the list. */
function fontInstalled(name) {
  const ctx = (fontInstalled.ctx ??= document.createElement('canvas').getContext('2d'));
  const width = (after) => { ctx.font = `72px "${name}", ${after}`; return ctx.measureText('mmmmmmmmmmlliW@10').width; };
  return width('monospace') === width('serif');
}

/** The dialog's fields, set again from the sizes when the keys change them while it's open. */
let termTextSync = null;

/**
 * Terminal text: the terminals' font, text size (the one Ctrl+= and Ctrl+- change, and side by side's own) and line
 * spacing. Each change shows on every terminal straight away; Cancel puts back what was there.
 */
function showTermTextDialog() {
  const before = { termFont: state.termFont, fontSize: state.fontSize, paneFontSize: state.paneFontSize, termLineHeight: state.termLineHeight };
  const key = IS_MAC ? '⌘' : 'Ctrl';
  const font = h('input', { type: 'text', placeholder: `LlamaTree’s own (${termFontOwn()})`, spellcheck: 'false', maxlength: '80', 'aria-label': 'Font' });
  const fontNote = h('div', { class: 'help' });
  const size = h('input', { type: 'number', min: String(FONT_MIN), max: String(FONT_MAX), step: '1', 'aria-label': 'Text size' });
  const sizes = Array.from({ length: FONT_MAX - FONT_MIN + 1 }, (_, i) => FONT_MIN + i);
  const pane = h('select', { 'aria-label': 'Text size side by side' }, h('option', { value: '' }, 'Same'), sizes.map((n) => h('option', { value: n }, String(n))));
  const line = h('select', { 'aria-label': 'Line spacing' }, LINE_HEIGHTS.map((n) => h('option', { value: n }, n === 1 ? '1.0 (closest)' : n.toFixed(1))));

  const show = () => {   // the fields, from what's set
    font.value = state.termFont;
    size.value = state.fontSize;
    pane.value = state.paneFontSize ?? '';
    line.value = state.termLineHeight;
    const missing = termFontNames().filter((f) => !fontInstalled(f));
    fontNote.textContent = missing.length
      ? `${missing.join(', ')} ${missing.length === 1 ? 'isn’t' : 'aren’t'} on this computer, so the next font in line is used.`
      : 'A font on this computer: pick one or type its name. LlamaTree’s own stay after it, for anything it can’t draw.';
  };
  const apply = () => {   // what's set, from the fields, on every terminal
    state.termFont = cleanTermFont(font.value);
    if (size.value !== '') state.fontSize = clampFontSize(size.value);   // while it's being typed over, the size stays
    state.paneFontSize = pane.value === '' || +pane.value === state.fontSize ? null : clampFontSize(pane.value);
    state.termLineHeight = clampLineHeight(line.value);
    layout();
  };
  const fonts = () => {
    const r = font.getBoundingClientRect();
    const item = (label, value) => ({ label, checked: state.termFont.toLowerCase() === value.toLowerCase(), action: () => { state.termFont = value; show(); apply(); font.focus(); } });
    showMenu(r.left, r.bottom + 2, [item(`LlamaTree’s own (${termFontOwn()})`, ''), '-', ...TERM_FONTS.filter(fontInstalled).map((f) => item(f, f))]);
    openMenuEl.style.minWidth = r.width + 'px';
  };
  font.addEventListener('input', apply);
  font.addEventListener('change', () => { apply(); show(); });   // tidied, and the note about it, once it's typed
  font.addEventListener('keydown', (e) => { if (e.altKey && e.key === 'ArrowDown') { e.preventDefault(); fonts(); } });
  size.addEventListener('input', apply);
  size.addEventListener('change', () => { apply(); show(); });
  pane.addEventListener('change', () => { apply(); show(); });
  line.addEventListener('change', apply);

  let saved = false;
  const save = () => {
    apply();
    for (const name of Object.keys(before)) store.set(name, state[name]);
    saved = true;
    closeModal();
  };
  for (const i of [font, size]) i.addEventListener('keydown', (e) => { if (e.key === 'Enter') save(); });
  openModal('Terminal text', [
    h('div', { class: 'field' }, h('label', {}, 'Font'),
      h('div', { class: 'combo' }, font, h('button', { class: 'combo-btn', title: 'Fonts on this computer (Alt+Down)', tabindex: '-1', onclick: fonts }, iconEl('chevD'))), fontNote),
    h('div', { class: 'term-text-row' },
      field('Size', size),
      field('Size side by side', comboSelect(pane)),
      field('Line spacing', comboSelect(line))),
    h('div', { class: 'field help' }, `${key}+= and ${key}+- change the size too: side by side's while sessions are side by side, the usual one otherwise. More line spacing makes long replies easier to read, and fits fewer lines.`),
  ], [
    h('button', { class: 'btn', style: 'margin-right:auto', title: `${termFontOwn()}, ${FONT_DEFAULT}, line spacing 1.0`,
      onclick: () => { Object.assign(state, { termFont: '', fontSize: FONT_DEFAULT, paneFontSize: null, termLineHeight: 1 }); show(); layout(); } }, 'Defaults'),
    h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('button', { class: 'btn primary', onclick: save }, 'OK'),
  ]);
  termTextSync = show;
  // Cancel, Esc or a click outside: put back the text from before.
  onModalClose = () => { termTextSync = null; if (!saved) { Object.assign(state, before); layout(); } };
  show();
}

/**
 * Ctrl+= / Ctrl+- / Ctrl+0: the text size of what's showing. Side by side has its own, so panes can have larger text
 * than a session on its own; `step` 0 puts it back (side by side's to the same as on its own, that one to 14).
 */
function stepFontSize(step) {
  if (sideBySide()) {
    state.paneFontSize = step ? clampFontSize(paneFontSize() + step) : null;
    if (state.paneFontSize === state.fontSize) state.paneFontSize = null;
    store.set('paneFontSize', state.paneFontSize);
    stepFontSize.toast?.remove();   // one at a time, however often the keys are pressed
    stepFontSize.toast = toast(`Text side by side: ${paneFontSize()}${state.paneFontSize === null ? ', as on its own' : ''}`);
  } else {
    state.fontSize = step ? clampFontSize(state.fontSize + step) : FONT_DEFAULT;
    store.set('fontSize', state.fontSize);
  }
  layout();
  termTextSync?.();
}

/** Text size ▸ for the side by side menus. */
function paneFontItem() {
  const key = IS_MAC ? '⌘' : 'Ctrl';
  return {
    label: 'Text size', submenu: [
      { header: `Side by side: ${paneFontSize()}${state.paneFontSize === null ? ' (as on its own)' : ''}` },
      { label: 'Larger', kbd: `${key}+=`, action: () => stepFontSize(1) },
      { label: 'Smaller', kbd: `${key}+-`, action: () => stepFontSize(-1) },
      state.paneFontSize !== null && { label: 'Same as on its own', kbd: `${key}+0`, action: () => stepFontSize(0) },
    ],
  };
}

// ---- maximum terminal width
//
// On a wide monitor a terminal as wide as its pane makes for very long lines. With a maximum set (in columns; off by
// default), fitTerm gives a terminal no more columns than that, and its console the same, so the agent wraps its
// replies there. It's one setting for every terminal: open on its own, side by side, filling the area, or a tile.

const MAX_COLS_CHOICES = [100, 120, 140, 160];
const MAX_COLS_LIMITS = [MIN_PANE_COLS, 500];   // no narrower than a pane can be

/** A maximum width as kept: a whole number of columns within the limits, or 0 for none. */
function validMaxCols(v) {
  const n = Math.round(Number(v));
  return Number.isFinite(n) && n > 0 ? Math.max(MAX_COLS_LIMITS[0], Math.min(MAX_COLS_LIMITS[1], n)) : 0;
}

state.maxCols = validMaxCols(store.get('terminalMaxCols', 0));   // the most columns a terminal takes, 0 for no limit

/** Sets the maximum (0: none) on every terminal now; keep: remembers it too. */
function setMaxCols(cols, keep = true) {
  state.maxCols = validMaxCols(cols);
  if (keep) store.set('terminalMaxCols', state.maxCols);
  refit();
}

/**
 * Maximum terminal width: Off, a usual width or a number of your own. Each choice shows on the terminals at once;
 * Cancel puts back what was there.
 */
function showMaxColsDialog() {
  const before = state.maxCols;
  const [least, most] = MAX_COLS_LIMITS;
  const buttons = [0, ...MAX_COLS_CHOICES].map((n) => h('button', { class: 'seg-btn', 'data-cols': n, onclick: () => pick(n) }, n ? String(n) : 'Off'));
  const own = h('input', { type: 'number', min: least, max: most, step: 1, placeholder: 'Off' });
  /** What the box holds: 0 when empty, a width within the limits, or null while it's neither ("1" on the way to "120"). */
  const typed = () => {
    if (own.value.trim() === '') return 0;
    const n = Number(own.value);
    return Number.isInteger(n) && n >= least && n <= most ? n : null;
  };
  function pick(n, fill = true) {
    setMaxCols(n, false);   // preview on every terminal
    for (const b of buttons) b.classList.toggle('active', Number(b.dataset.cols) === state.maxCols);
    if (fill) own.value = state.maxCols || '';
  }
  own.addEventListener('input', () => { const n = typed(); if (n !== null) pick(n, false); });
  let saved = false;
  const ok = () => { saved = true; setMaxCols(typed() ?? state.maxCols); closeModal(); };   // a number out of the limits: the last one tried on
  own.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); ok(); } });
  openModal('Maximum terminal width', [
    h('div', { class: 'field' }, h('label', {}, 'Columns'), h('div', { class: 'seg' }, buttons)),
    h('div', { class: 'field' }, h('label', {}, `Or a number of your own, ${least} to ${most}`), own),
    h('div', { class: 'field help' }, 'A terminal with room for more keeps to this many columns, in the middle of its pane, so lines don’t stretch right across a wide monitor, and the agent wraps its replies to that width. Narrower terminals stay as they are.'),
  ], [
    h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('button', { class: 'btn primary', onclick: ok }, 'OK'),
  ]);
  // Cancel, Esc or a click outside: put back the width from before.
  onModalClose = () => { if (!saved) setMaxCols(before, false); };
  pick(before);
}

// ------------------------------------------------------------------ keyboard

/** The app's shortcut modifier: ⌘ on a Mac, Ctrl elsewhere. */
const mod = (e) => (IS_MAC ? e.metaKey : e.ctrlKey);

/**
 * Whether the keys for tabs (Shift+Esc, Ctrl+W) go to the tab you're on. Side by side, its page takes one pane, and
 * typing in another session's terminal beside it leaves those keys to that terminal.
 */
const docHasKeys = () => !!activeTab() && !(docs.paneOf && $('#termPane').contains(document.activeElement));

/** Returns true for app-level shortcuts that should not reach the terminal. */
function handleShortcut(e) {
  if (e.type !== 'keydown') return false;
  const k = e.key;
  if (k === 'Escape' && e.shiftKey && !mod(e) && !e.altKey) {
    if (!$('#modalHost').hidden) closeModal();
    else if (docHasKeys()) showTerminalDoc();
    else collapse();
    return true;
  }
  // Side by side: the next or previous session's pane takes the keyboard.
  if (mod(e) && e.altKey && !e.shiftKey && sideBySide() && ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(k)) {
    cycle(k === 'ArrowLeft' || k === 'ArrowUp' ? -1 : 1);
    return true;
  }
  // The physical key, not the character: with some keyboard layouts Ctrl plus a number key doesn't produce "1"…"9".
  const digit = /^(?:Digit|Numpad)([1-9])$/.exec(e.code)?.[1] ?? (/^[1-9]$/.test(k) ? k : null);
  // Ctrl+Shift+1…9: a side-by-side view, by its place among the views' tabs. (Not Ctrl+Alt: that's AltGr, which types.)
  if (mod(e) && e.shiftKey && !e.altKey && digit) {
    const v = state.views.filter((x) => viewMembers(x).filter(isVisible).length > 1)[+digit - 1];
    if (v) showView(v.id);
    return true;
  }
  if (mod(e) && !e.altKey && !e.shiftKey && digit) { goToSlot(+digit); return true; }
  if (mod(e) && !e.shiftKey && (k === 'PageUp' || k === 'PageDown')) { cycleDoc(k === 'PageUp' ? -1 : 1); return true; }
  if (mod(e) && k === 'F4') { if (docHasKeys()) closeDoc(docs.active); return true; }
  // Ctrl+W closes a diff or Conversation tab. On the terminal it isn't taken: it deletes a word in Claude's prompt.
  if (mod(e) && !e.shiftKey && !e.altKey && (k === 'w' || k === 'W') && docHasKeys()) { closeDoc(docs.active); return true; }
  if (e.ctrlKey && k === 'Tab') { cycle(e.shiftKey ? -1 : 1); return true; }
  if (mod(e) && e.shiftKey && (k === 'G' || k === 'g')) { toggleGit(); return true; }
  if (mod(e) && e.shiftKey && !e.altKey && (k === 'F' || k === 'f')) { openFind(); return true; }
  if (mod(e) && e.shiftKey && (k === 'N' || k === 'n')) { showAddDialog(); return true; }
  // Ctrl+Shift+T: another session like the one you're on, at once. Ctrl+Shift+R: a new session resuming a conversation.
  if (mod(e) && e.shiftKey && !e.altKey && (k === 'T' || k === 't')) { if ($('#modalHost').hidden) newSessionLikeCurrent(); return true; }
  if (mod(e) && e.shiftKey && !e.altKey && (k === 'R' || k === 'r')) { resumeLikeCurrent(); return true; }
  // Ctrl+Shift+L copies the agent's last reply. Ctrl+Shift+C is taken (copy the selection), and the agents' own keys
  // are Ctrl or Alt with a letter: a terminal sends Ctrl+Shift+L as the same byte as Ctrl+L, which still reaches them.
  if (mod(e) && e.shiftKey && !e.altKey && (k === 'L' || k === 'l')) { copyLastReply(replySession()); return true; }
  if (mod(e) && !e.shiftKey && (k === '=' || k === '+')) { stepFontSize(1); return true; }
  if (mod(e) && !e.shiftKey && k === '-') { stepFontSize(-1); return true; }
  if (mod(e) && !e.shiftKey && k === '0') { stepFontSize(0); return true; }
  return false;
}

function terminalKey(s, e) {
  if (s.mark && !markKey(s, e)) { e.preventDefault(); e.stopPropagation(); return false; }
  // Ctrl+Shift+M (⌘⇧M on a Mac): select with the keyboard.
  if (e.type === 'keydown' && mod(e) && e.shiftKey && !e.altKey && (e.key === 'M' || e.key === 'm')) {
    startMark(s);
    e.preventDefault();
    return false;
  }
  // Sending a prompt from further up goes back down to see the answer (typing there doesn't: see pinInput).
  if (e.type === 'keydown' && e.key === 'Enter' && !e.shiftKey && s.pin) s.term.scrollToBottom();
  // Your own Enter, at the keyboard (a paste, or a notice LlamaTree types, isn't): see onExited.
  if (e.type === 'keydown' && e.key === 'Enter' && !e.shiftKey) s.enterKeyAt = performance.now();
  if (handleShortcut(e)) { e.preventDefault(); e.stopPropagation(); return false; }
  // Shift+Enter inserts a newline in Claude Code's prompt (same as Alt+Enter). Cancel the keydown and swallow the
  // keypress as well: xterm turns an uncancelled Enter keypress into a second CR, which submits the prompt.
  if (e.key === 'Enter' && e.shiftKey && !e.ctrlKey && !e.altKey && !e.metaKey) {
    if (e.type === 'keydown' && s.running) post({ type: 'input', id: s.id, data: '\x1b\r' });
    e.preventDefault();
    return false;
  }
  if (e.type !== 'keydown') return true;
  // On a Mac ⌘C, ⌘V and ⌘A copy, paste and select all, and Ctrl+C and Ctrl+V go to the program as themselves.
  if (IS_MAC) {
    if (!e.metaKey || e.ctrlKey || e.altKey) return true;
    const key = e.key.toLowerCase();
    if (key === 'c') copySelection(s);
    else if (key === 'v') pasteClipboard(s);
    else if (key === 'a') s.term.selectAll();
    else return true;
    e.preventDefault();
    return false;
  }
  // Ctrl+V pastes. Left to xterm it becomes ^V and the event is cancelled, so the browser's paste never happens; returning
  // false without cancelling lets the native paste reach xterm's paste handler (bracketed paste included).
  if (e.ctrlKey && !e.shiftKey && !e.altKey && !e.metaKey && (e.key === 'v' || e.key === 'V')) return false;
  // Ctrl+C copies when there is a selection, otherwise it is sent as an interrupt.
  if (e.ctrlKey && !e.shiftKey && (e.key === 'c' || e.key === 'C') && s.term.hasSelection()) {
    copySelection(s);
    s.term.clearSelection();
    return false;
  }
  if (e.ctrlKey && e.shiftKey && (e.key === 'C' || e.key === 'c')) {
    copySelection(s);
    return false;
  }
  if (e.ctrlKey && e.shiftKey && (e.key === 'V' || e.key === 'v')) {
    e.preventDefault();   // WebKitGTK pastes on Ctrl+Shift+V by itself too, which would paste twice
    pasteClipboard(s);
    return false;
  }
  return true;
}

/** Pastes the clipboard's text or, without text, the paths of the image or files on it (see pasteClipboardFiles). */
async function pasteClipboard(s) {
  const text = await readClipboardText().catch(() => '');
  if (text) s.term.paste(text);
  else pasteClipboardFiles(s);
}

/**
 * An image on the clipboard (a screenshot, a copied picture) is saved as a PNG by the host and its path pasted; files
 * copied in Explorer paste as their paths. Claude Code and Codex attach an image whose path is pasted; other agents get the path.
 */
async function pasteClipboardFiles(s) {
  try {
    await pastePaths(s, await request('clipboard.files'));
  } catch (err) {
    toast(err.message, true);
  }
}

/** The paperclip on a session: files picked in this computer's file dialog are pasted as their paths, as dropped ones are. */
async function attachFiles(s) {
  try {
    await pastePaths(s, await request('pickFiles'));
    if (isOpen(s)) s.term.focus();
  } catch (err) {
    toast(err.message, true);
  }
}

/** Pastes the paths of files on this computer; a session on a server gets copies there, and their paths there are pasted. */
async function pastePaths(s, paths) {
  if (paths?.length && s.server) paths = await request('files.upload', { id: s.id, paths });
  if (paths?.length) s.term.paste(paths.map((p) => (/\s/.test(p) ? `"${p}"` : p)).join(' '));
}

/** The most a file dropped by its contents may hold (as the host's MaxDroppedBytes). */
const MAX_DROPPED_BYTES = 25 * 1024 * 1024;

/**
 * Files dropped on a terminal paste their paths. WebView2 tells the window where they are; WKWebView and WebKitGTK
 * (and WebView2, for a picture dragged from a browser) give only their contents, which the window saves (see
 * Desktop.NewDroppedFilePath) to paste the copies' paths. Dropped text is pasted as it is.
 */
async function dropOnTerminal(s, dt) {
  const files = [...(dt.files ?? [])];   // taken now: the drop's data is gone once the event is over
  if (!files.length) {
    const text = dt.getData('text/plain');
    if (text) s.term.paste(text);
    return;
  }
  try {
    let paths = host.postMessageWithAdditionalObjects ? await requestWithFiles('drop.files', files).catch(() => []) : [];
    if (paths?.length !== files.length) {
      paths = [];
      for (const file of files) {
        if (file.size > MAX_DROPPED_BYTES) throw new Error(`${file.name} is too big to drop here (over 25 MB).`);
        paths.push(...await request('drop.save', { name: file.name, data: await fileBase64(file) }));
      }
    }
    await pastePaths(s, paths);
    if (isOpen(s)) s.term.focus();
  } catch (err) {
    toast(err.message, true);
  }
}

/** A dropped file's contents in base64; fails for a folder, which only WebView2 can drop (by its path). */
function fileBase64(file) {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result).replace(/^data:[^,]*,/, ''));
    reader.onerror = () => reject(new Error(`${file.name} couldn't be read (a folder can't be dropped here).`));
    reader.readAsDataURL(file);
  });
}

document.addEventListener('keydown', (e) => {
  if (menuKey(e)) { e.preventDefault(); e.stopPropagation(); return; }
  if (handleShortcut(e)) { e.preventDefault(); e.stopPropagation(); return; }
  if (e.key === 'Escape' && !e.shiftKey) {
    if (closeMenu()) return;
    if (!$('#modalHost').hidden) closeModal();
  }
}, true);

// Mouse "back" button collapses to the overview.
document.addEventListener('mouseup', (e) => {
  if (e.button === 3) { e.preventDefault(); if (activeTab()) showTerminalDoc(); else collapse(); }
});

// ------------------------------------------------------------------ menus & modals

let openMenuEl = null;

function closeMenu() {
  if (!openMenuEl) return false;
  openMenuEl.remove();
  openMenuEl = null;
  return true;
}

/**
 * A menu's items. Items: '-' for a separator ('~' for a lighter, shorter one within a section), { header } for a section
 * title, or { label, action } with optional kbd, danger, cls (classes for the item), title (its tooltip), disabled,
 * checked (ticked when true) and icon (a name from PATHS, or an element such as a plugin's image), which share a column
 * at the start: a ticked item shows the tick in place of its icon. If any item has either, all get the column. An item
 * with submenu (items) instead of action opens them in a flyout beside the menu (see openFlyout).
 */
function menuItems(items, root) {
  const lead = items.some((it) => it && (it.checked !== undefined || it.icon));
  return items.filter(Boolean).map((it) => {
    if (it === '-' || it === '~') return h('div', { class: 'menu-sep' + (it === '~' ? ' subtle' : '') });
    if (it.header) return h('div', { class: 'menu-header' }, it.header);
    const el = h('div', {
      class: 'menu-item' + (it.danger ? ' danger' : '') + (it.disabled ? ' disabled' : '') + (it.submenu ? ' has-sub' : '') + (it.cls ? ' ' + it.cls : ''),
      title: it.title ?? null,
      onclick: () => {
        if (it.disabled) return;
        if (it.submenu) { openFlyout(root, el, it.submenu, true); return; }
        closeMenu();
        it.action();
      },
    },
    lead && h('span', { class: 'menu-icon' }, it.checked ? '✓' : typeof it.icon === 'string' ? iconEl(it.icon) : it.icon ?? ''),
    it.label, it.kbd && h('span', { class: 'kbd' }, it.kbd), it.submenu && h('span', { class: 'menu-sub' }, iconEl('chevR')));
    el.submenu = it.submenu;
    return el;
  });
}

/**
 * Opens an item's flyout beside its menu (on the left when the right has no room), closing any other. Pointing at another
 * item closes it after a moment, so moving the pointer across to the flyout on a slant doesn't. withKey: its first item
 * starts highlighted, as the keyboard opens it.
 */
function openFlyout(root, item, items, withKey = false) {
  closeFlyout(root);
  const fly = h('div', { class: 'menu flyout', onmouseenter: () => clearTimeout(root.flyTimer) }, menuItems(items, root));
  root.append(fly);   // inside the menu, so a press in it is a press in the menu; fixed, so the menu's scrolling doesn't clip it
  root.flyout = fly;
  item.classList.add('open');
  fly.style.maxHeight = innerHeight - 8 + 'px';
  const r = item.getBoundingClientRect(), m = root.getBoundingClientRect(), f = fly.getBoundingClientRect();
  const right = m.right + 2, left = m.left - f.width - 2;
  fly.style.left = (right + f.width <= innerWidth - 4 || left < 4 ? Math.min(right, innerWidth - f.width - 4) : left) + 'px';
  fly.style.top = Math.max(4, Math.min(r.top - 5, innerHeight - f.height - 4)) + 'px';
  if (withKey) fly.querySelector('.menu-item:not(.disabled)')?.classList.add('active');
}

function closeFlyout(root) {
  root.flyout?.remove();
  root.flyout = null;
  root.querySelector(':scope > .menu-item.open')?.classList.remove('open');
}

function showMenu(x, y, items) {
  closeMenu();
  // Pressing on the menu mustn't take focus: after Paste in the terminal's menu, typing has to go on in the terminal.
  const menu = h('div', {
    class: 'menu', onmousedown: (e) => e.preventDefault(),
    onmousemove: (e) => e.currentTarget.querySelectorAll('.menu-item.active').forEach((i) => i.classList.remove('active')),   // the pointer takes over
  });
  menu.append(...menuItems(items, menu));
  // Pointing at an item with a flyout opens it after a moment; pointing at another closes it after a moment.
  for (const el of menu.querySelectorAll(':scope > .menu-item')) {
    el.addEventListener('mouseenter', () => {
      clearTimeout(menu.flyTimer);
      if (menu.flyout && el.classList.contains('open')) return;
      menu.flyTimer = setTimeout(() => (el.submenu && !el.classList.contains('disabled') ? openFlyout(menu, el, el.submenu) : closeFlyout(menu)), el.submenu ? 120 : 280);
    });
  }
  $('#menuHost').append(menu);
  // Kept inside the window: moved up or left when it would run off the bottom or right, and never above the top. A menu
  // taller than the window (the palette menu with many themes and plugins on a small screen) scrolls instead of being cut off.
  menu.style.maxHeight = innerHeight - 8 + 'px';
  const r = menu.getBoundingClientRect();
  menu.style.left = Math.max(4, Math.min(x, innerWidth - r.width - 4)) + 'px';
  menu.style.top = Math.max(4, Math.min(y, innerHeight - r.height - 4)) + 'px';
  // Opened from the keyboard (a focused button's Enter or Space reports no click count): start on the first item.
  if (window.event?.type === 'click' && window.event.detail === 0) menu.querySelector('.menu-item')?.classList.add('active');
  openMenuEl = menu;
}

document.addEventListener('mousedown', (e) => { if (openMenuEl && !openMenuEl.contains(e.target)) closeMenu(); }, true);

/**
 * The keyboard for an open menu: the arrow keys (and Home/End) move a highlight, Enter or Space picks the highlighted
 * item, Escape closes it. Focus stays where it was (see showMenu), so these keys are taken here before the terminal or
 * a field gets them. True if the key was the menu's.
 */
function menuKey(e) {
  if (!openMenuEl || e.ctrlKey || e.altKey || e.metaKey) return false;
  // A flyout that's open has the keys; ← or Escape closes it, back to its item. → or Enter opens an item's flyout.
  const fly = openMenuEl.flyout;
  const level = fly ?? openMenuEl;
  const items = [...level.querySelectorAll(':scope > .menu-item')];
  const at = items.findIndex((i) => i.classList.contains('active'));
  if (fly && (e.key === 'ArrowLeft' || (e.key === 'Escape' && !e.shiftKey))) {
    const owner = openMenuEl.querySelector(':scope > .menu-item.open');
    closeFlyout(openMenuEl);
    owner?.classList.add('active');
    return true;
  }
  if (e.key === 'ArrowRight' && at >= 0 && items[at].submenu && !fly && !items[at].classList.contains('disabled')) {
    openFlyout(openMenuEl, items[at], items[at].submenu, true);
    return true;
  }
  // A menu with a box to type in (the branch picker's filter) keeps Space, Home and End for the box.
  const typing = e.target instanceof HTMLInputElement && openMenuEl.contains(e.target);
  const move = { ArrowDown: at + 1, ArrowUp: (at < 0 ? items.length : at) - 1, ...(typing ? {} : { Home: 0, End: items.length - 1 }) }[e.key];
  if (move !== undefined) {
    items[at]?.classList.remove('active');
    const next = items[(move + items.length) % items.length];
    next?.classList.add('active');
    next?.scrollIntoView({ block: 'nearest' });
    return true;
  }
  if ((e.key === 'Enter' || (e.key === ' ' && !typing)) && at >= 0) { items[at].click(); return true; }
  if (e.key === 'Escape' && !e.shiftKey) { closeMenu(); return true; }
  return false;
}

/** from: 'session' (the tile's ⋯ button or header) or 'sessionTab' (the session tab), for plugins' items (see pluginMenuItems). */
function sessionMenu(s, x, y, from = 'session') {
  const c = serverOf(s);
  showMenu(x, y, [
    c && c.state !== 'online' && { header: serverStateText(c) },
    c?.notInstalled && { label: `Install LlamaTree on ${c.target}…`, action: () => installServer(c.target) },
    c && ['offline', 'elsewhere'].includes(c.state) && { label: `Reconnect to ${c.target}`, action: () => request('servers.reconnect', { server: c.target }).catch((e) => toast(e.message, true)) },
    c && c.state !== 'online' && '-',
    c?.state === 'online' && c.outdated && { header: serverVersionText(c) },
    c?.state === 'online' && c.outdated && { label: `Update LlamaTree on ${serverName(c)}…`, action: () => updateServer(c) },
    c?.state === 'online' && c.outdated && '-',
    isOpen(s) ? { label: 'Back to all sessions', kbd: 'Shift+Esc', action: collapse } : { label: 'Expand', action: () => expand(s.id) },
    !isOpen(s) && state.expandedId && { label: 'Open beside the open session', kbd: 'Ctrl+click', action: () => togglePane(s.id) },
    isOpen(s) && sideBySide() && { label: 'Take out of side by side', kbd: 'Ctrl+click', action: () => togglePane(s.id) },
    visibleSessions().length > 1 && { label: 'Side by side…', action: () => showSideBySideDialog(s) },
    addToViewItem(s),
    isOpen(s) && sideBySide() && arrangeItem(),
    isOpen(s) && sideBySide() && paneFontItem(),
    sessionColorItem(s),
    '-',
    gitTabOn('changes') && { label: 'Show Git changes', action: () => showGit(s.id) },
    { label: 'Show conversation', action: () => openConversation(s) },
    readsReplies(s) && { label: 'Copy last reply', action: () => copyLastReply(s) },
    workflowItem(s),
    runItem(s),
    { label: 'Permissions…', action: () => openPermissions('session', s.id) },
    { label: `Project view: ${projectName(groupOf(s))}${projectName(groupOf(s)).endsWith('s') ? '’' : '’s'} worktrees side by side`, action: () => openProjectView(groupOf(s)) },
    '-',
    { label: 'Resume a different conversation…', action: () => showResumeDialog(s) },
    { label: 'Rename / edit command…', action: () => showEditDialog(s) },
    { label: 'Move to project…', action: () => showEditDialog(s, 'project') },
    { label: s.running ? 'Restart session' : 'Start session', action: () => (s.running ? confirmRestart(s) : restartSession(s)) },
    s.running && { label: 'Stop session', action: () => confirmStop(s) },
    { label: machine || s.server ? 'Browse the folder' : `Open folder in ${FILE_MANAGER}`, action: () => request('openFolder', { id: s.id }) },
    '-',
    { label: 'Move left', action: () => moveSession(s, -1) },
    { label: 'Move right', action: () => moveSession(s, 1) },
    { label: s.pinned ? 'Unpin' : 'Pin to the start of this project', icon: 'pin', action: () => pinSession(s, !s.pinned) },
    shortcutItem(s),
    '-',
    { label: 'Remove session…', danger: true, action: () => confirmRemove(s) },
    ...pluginMenuItems(from, pluginSessionContext(s)),
  ]);
}

/**
 * Ctrl+1…9: the session with that number, which it keeps for its lifetime (SessionSlots in SessionStore.cs), so closing
 * another doesn't move it. One in a hidden project is shown, its project with it.
 */
function goToSlot(n) {
  const s = state.sessions.find((x) => x.slot === n);
  if (!s) return;
  if (!isVisible(s)) toggleProject(groupOf(s));
  expand(s.id);
}

/** Shortcut ▸ in a session's menu: Ctrl+1…9 for it (taking one another has swaps theirs for its own), or none. */
function shortcutItem(s) {
  const holder = (n) => state.sessions.find((x) => x !== s && x.slot === n);
  const set = (slot) => request('session.shortcut', { id: s.id, slot }).catch((e) => toast(e.message, true));
  return {
    label: 'Shortcut', kbd: s.slot ? `Ctrl+${s.slot}` : '',
    submenu: [
      ...Array.from({ length: 9 }, (_, i) => i + 1).map((n) => ({
        label: `Ctrl+${n}`, checked: s.slot === n || undefined, kbd: holder(n)?.name ?? '',
        title: holder(n) ? `“${holder(n).name}” has it now; it gets ${s.slot ? `Ctrl+${s.slot}` : 'none'} instead` : null,
        action: () => set(n),
      })),
      '-',
      { label: 'None', checked: !s.slot || undefined, action: () => set(0) },
    ],
  };
}

function pinSession(s, pinned) {
  request('session.pin', { id: s.id, pinned }).catch((e) => toast(e.message, true));
}

function terminalMenu(s, x, y) {
  showMenu(x, y, terminalMenuItems(s));
}

function terminalMenuItems(s) {
  // These leave you in the terminal, ready to type (Enter after Paste, say).
  const inTerminal = (fn) => async () => { await fn(); s.term.focus(); };
  return [
    { label: 'Copy', kbd: 'Ctrl+C', action: inTerminal(() => copySelection(s)) },
    // Copy leaves out the input box's frame and joins its wrapped lines; this copies it as it shows.
    s.term.hasSelection() && selectionText(s) !== selectionText(s, true) && { label: 'Copy as shown', action: inTerminal(() => copySelection(s, true)) },
    { label: 'Paste', kbd: 'Ctrl+V', action: inTerminal(() => pasteClipboard(s)) },
    s.running && { label: 'Attach images or files…', action: () => attachFiles(s) },
    { label: 'Select all', action: inTerminal(() => s.term.selectAll()) },
    { label: 'Select with the keyboard', kbd: IS_MAC ? '⌘⇧M' : 'Ctrl+Shift+M', action: () => { s.term.focus(); startMark(s); } },
    { label: 'Clear scrollback', action: inTerminal(() => s.term.clear()) },
    { label: 'Redraw', action: inTerminal(() => redrawTerminal(s)) },
    { label: 'Keep the input box in view', checked: pinOn(),
      action: () => { store.set('pinInput', !pinOn()); for (const x of state.byId.values()) pinInput(x); } },
    '-',
    readsReplies(s) && { label: 'Copy last reply', kbd: 'Ctrl+Shift+L', action: inTerminal(() => copyLastReply(s)) },
    { label: 'Show conversation', action: () => openConversation(s) },
    { label: 'Back to all sessions', kbd: 'Shift+Esc', action: collapse },
  ];
}

// ---------------------------------------------------------------- the agent's input box: pinned, copied, selected
// An agent draws its input box as the last lines of its text, so scrolling up took it out of sight. While it's out of
// sight a copy of it stays at the bottom of the terminal (pinInput), and typing no longer jumps back down: you can read
// further up and write at the same time. Copying from it leaves out its frame and joins the lines it wrapped
// (selectionText), and the keyboard can select (markKey), for copying part of a prompt without the mouse.

const PIN_MAX_ROWS = 12;
const pinOn = () => store.get('pinInput', true);
// A rule across the terminal (Claude draws one above and one below its prompt) or a box's top or bottom edge.
const RULE = /^\s*[╭┌╰└]?[─━═╌╍┄┅┈┉]{12,}[╮┐╯┘]?\s*$/;
const rowText = (s, y) => s.term.buffer.active.getLine(y)?.translateToString(true) ?? '';

/** The last row with anything on it. */
function lastTextRow(s) {
  const b = s.term.buffer.active;
  let y = b.length - 1;
  while (y > 0 && !rowText(s, y).trim()) y--;
  return y;
}

/**
 * Where the agent's input box is, in buffer rows: between its two rules nearest the bottom (ruleTop, ruleBottom; the
 * rows between are top…bottom), with `last` the last row of text under it (the hints Claude shows there). Null when
 * the bottom of the terminal has no box drawn with rules (Codex, a shell).
 */
function inputBox(s) {
  const last = lastTextRow(s);
  let ruleBottom = -1;
  for (let y = last; y >= Math.max(0, last - 150); y--) {   // a long prompt makes a tall box
    if (!RULE.test(rowText(s, y))) continue;
    if (ruleBottom < 0) { ruleBottom = y; continue; }
    if (ruleBottom - y < 2) { ruleBottom = y; continue; }   // two rules in a row: the lower one is decoration
    return { ruleTop: y, top: y + 1, bottom: ruleBottom - 1, ruleBottom, last };
  }
  return null;
}

/**
 * The rows the pin shows, or null for none: the input box and what's under it, or without a box the last few rows.
 * None while those rows are in view anyway, on the full-screen buffer (no scrollback: the agent scrolls itself), or
 * with the pin turned off.
 */
function pinRows(s) {
  const b = s.term.buffer.active;
  if (!pinOn() || b.type !== 'normal' || b.viewportY >= b.baseY) return null;
  const box = inputBox(s);
  const last = box ? box.last : lastTextRow(s);
  const first = Math.max(box ? box.ruleTop : last - 3, last - PIN_MAX_ROWS + 1);
  // Only once all of it is out of sight: over part of the box still showing (a tall prompt), a copy of its last rows
  // read as one prompt with its middle missing.
  return (box ? box.ruleTop : first) > b.viewportY + s.term.rows - 1 ? { first, last } : null;
}

// The 256 colours of an xterm: the theme's 16 (termTheme always has them), a 6×6×6 cube, then 24 greys.
const ANSI_NAMES = ['black', 'red', 'green', 'yellow', 'blue', 'magenta', 'cyan', 'white',
  'brightBlack', 'brightRed', 'brightGreen', 'brightYellow', 'brightBlue', 'brightMagenta', 'brightCyan', 'brightWhite'];
function paletteColor(theme, n) {
  if (n < 16) return theme[ANSI_NAMES[n]];
  if (n < 232) {
    const v = (c) => (c ? 55 + c * 40 : 0);
    const i = n - 16;
    return `rgb(${v(Math.floor(i / 36))}, ${v(Math.floor(i / 6) % 6)}, ${v(i % 6)})`;
  }
  const g = 8 + (n - 232) * 10;
  return `rgb(${g}, ${g}, ${g})`;
}
/** A cell's colour as CSS, or null for the default. */
const cellColor = (theme, rgb, palette, c) => (rgb ? '#' + c.toString(16).padStart(6, '0') : palette ? paletteColor(theme, c) : null);

/** One terminal row as runs of styled text, each as wide as its cells so the columns line up with the terminal's. */
function renderRow(s, y, cellW, theme) {
  const line = s.term.buffer.active.getLine(y);
  const row = h('div', { class: 'pin-row' });
  if (!line) return row;
  const cell = s.term.buffer.active.getNullCell();
  let run = null;
  const flush = () => { if (run) row.append(h('span', { style: run.style + `width:${run.cells * cellW}px` }, run.text)); run = null; };
  for (let x = 0; x < s.term.cols; x++) {
    line.getCell(x, cell);
    const w = cell.getWidth();
    if (!w) continue;   // the second half of a wide character
    let fg = cellColor(theme, cell.isFgRGB(), cell.isFgPalette(), cell.getFgColor());
    let bg = cellColor(theme, cell.isBgRGB(), cell.isBgPalette(), cell.getBgColor());
    if (cell.isInverse()) [fg, bg] = [bg ?? theme.background, fg ?? theme.foreground];
    const style = (fg ? `color:${fg};` : '') + (bg ? `background:${bg};` : '') + (cell.isBold() ? 'font-weight:bold;' : '')
      + (cell.isItalic() ? 'font-style:italic;' : '') + (cell.isDim() ? 'opacity:.6;' : '') + (cell.isUnderline() ? 'text-decoration:underline;' : '');
    const ch = cell.getChars() || ' ';
    // A symbol (⏵, ✳) may come from another font, wider than a cell: in a box of its own it can't push
    // the rest of the row along.
    const code = ch.charCodeAt(0);
    const own = code > 0x7e && !(code >= 0x2500 && code <= 0x259f);   // box drawing is in the terminal's font
    if (own || run?.style !== style || run.own) { flush(); run = { style, text: '', cells: 0, own }; }
    run.text += ch;
    run.cells += w;
  }
  flush();
  return row;
}

/** How wide the font draws a character, for spacing the copy's text out to the terminal's cells. */
function charWidth(family, size) {
  const ctx = (charWidth.ctx ??= document.createElement('canvas').getContext('2d'));
  ctx.font = `${size}px ${family}`;
  return ctx.measureText('W'.repeat(20)).width / 20;
}

/**
 * Shows or hides the copy of the input box at the bottom of the terminal; at most once a frame. `written`: the agent
 * wrote. It redraws its box for each key you press, clearing it first, sometimes in more than one write, so the copy
 * waits until the writing stops for a moment (or 200ms have gone by, so a streaming answer still shows): taken
 * halfway, it flashed an empty box between keystrokes.
 */
function pinInput(s, written = false) {
  clearTimeout(s.pinSettle);
  if (written) {
    s.pinWritten ??= performance.now();
    if (performance.now() - s.pinWritten < 200) { s.pinSettle = setTimeout(() => pinInput(s), 40); return; }
  }
  s.pinWritten = null;
  if (s.pinQueued) return;
  s.pinQueued = true;
  requestAnimationFrame(() => {
    s.pinQueued = false;
    const rows = isOpen(s) ? pinRows(s) : null;
    s.term.options.scrollOnUserInput = !rows;   // typing while you read further up doesn't take you back down
    if (!rows) { s.pin?.remove(); s.pin = null; return; }
    const screen = s.surface.querySelector('.xterm-screen');
    const cellW = screen.offsetWidth / s.term.cols, cellH = screen.offsetHeight / s.term.rows;
    const theme = termTheme();
    if (!s.pin) {
      s.pin = h('div', { class: 'input-pin', title: 'Back to the bottom' },
        h('div', { class: 'pin-hint' }, iconEl('down'), 'Back to the bottom'), h('div', { class: 'pin-rows' }));
      s.pin.addEventListener('pointerdown', (e) => { e.preventDefault(); e.stopPropagation(); });
      s.pin.addEventListener('click', () => { s.term.scrollToBottom(); s.term.focus(); });
      s.surface.append(s.pin);
    }
    Object.assign(s.pin.style, {
      left: screen.offsetLeft + 'px', bottom: s.surface.clientHeight - screen.offsetTop - screen.offsetHeight + 'px',
      width: screen.offsetWidth + 'px', background: theme.background, color: theme.foreground,
      fontFamily: s.term.options.fontFamily, fontSize: s.term.options.fontSize + 'px', lineHeight: cellH + 'px',
      letterSpacing: cellW - charWidth(s.term.options.fontFamily, s.term.options.fontSize) + 'px',   // the terminal's cells, not the font's
    });
    const box = s.pin.lastChild;
    box.replaceChildren(...Array.from({ length: rows.last - rows.first + 1 }, (_, i) => renderRow(s, rows.first + i, cellW, theme)));
  });
}

/**
 * Puts the attach button on the line you type on: at the end of the input box's first row (the box's end, which may
 * be short of the terminal's), or on the rule above it
 * once your text reaches that far. Without a box in view the button in the name strip (or the header) shows instead
 * (.tile.attach-inline hides those). At most once a frame, and after the agent's writing settles, as for pinInput:
 * it clears and redraws its box for each key.
 */
function placeAttach(s, written = false) {
  if (!s.term) return;
  clearTimeout(s.attachSettle);
  if (written) {
    s.attachWritten ??= performance.now();
    if (performance.now() - s.attachWritten < 200) { s.attachSettle = setTimeout(() => placeAttach(s), 40); return; }
  }
  s.attachWritten = null;
  if (s.attachQueued) return;
  s.attachQueued = true;
  requestAnimationFrame(() => {
    s.attachQueued = false;
    const b = s.term.buffer.active;
    const screen = s.surface.querySelector('.xterm-screen');
    const box = s.running && isOpen(s) && screen ? inputBox(s) : null;
    const shown = (y) => y >= b.viewportY && y < b.viewportY + s.term.rows;
    if (!box || box.bottom < box.top || !shown(box.top)) {
      s.attach?.remove(); s.attach = null;
      s.tile.classList.remove('attach-inline');
      return;
    }
    if (!s.attach) {
      s.attach = attachButton(s);
      s.attach.classList.add('attach-on-line');
      s.attach.addEventListener('pointerdown', (e) => e.stopPropagation());   // not the start of a selection in the terminal
      s.surface.append(s.attach);
    }
    s.tile.classList.add('attach-inline');
    const cellW = screen.offsetWidth / s.term.cols, cellH = screen.offsetHeight / s.term.rows;
    const height = Math.min(18, Math.floor(cellH));
    s.attach.style.height = height + 'px';
    const cells = Math.ceil(s.attach.offsetWidth / cellW) + 2;   // its width, a cell clear of the edge and one of your text
    const end = Math.min(s.term.cols, rowText(s, box.ruleTop).length);   // where the box ends: an agent may draw it narrower than the terminal
    const taken = rowText(s, box.top).length > end - cells;
    const y = taken && shown(box.ruleTop) ? box.ruleTop : box.top;
    Object.assign(s.attach.style, {
      top: screen.offsetTop + (y - b.viewportY) * cellH + (cellH - height) / 2 + 'px',
      left: screen.offsetLeft + (end - 1) * cellW - s.attach.offsetWidth + 'px',
    });
  });
}

/**
 * The input box's text in rows first…last, without its frame or the prompt's marker, its wrapped lines joined again.
 * from/to: the columns the selection starts at on the first row and ends before on the last.
 */
function promptText(s, box, first, last, from, to) {
  const rows = [];
  for (let y = box.top; y <= box.bottom; y++) rows.push({ y, text: rowText(s, y) });
  // Where the text starts: after a left edge (│) and the marker (> or ❯ or ›) on the box's first row.
  const lead = /^(\s*[│┃▌]?\s*(?:[>❯›]\s)?)/.exec(rows[0]?.text ?? '')?.[1].length ?? 0;
  const right = (t) => { const m = /\s*[│┃]\s*$/.exec(t); return m ? m.index : t.length; };
  // How wide its text can be: up to the space before a right edge, or the terminal's width.
  const width = Math.max(...rows.map((r) => { const edge = r.text.search(/[│┃]\s*$/); return edge > lead ? edge - 1 : s.term.cols; })) - lead;
  const content = (t) => t.slice(lead, right(t)).trimEnd();
  let out = '';
  for (let i = 0; i < rows.length; i++) {
    const { y, text } = rows[i];
    if (y < first || y > last) continue;
    const a = Math.max(lead, y === first ? from : 0), b = Math.min(right(text), y === last ? to : Infinity);
    const piece = text.slice(a, b).trimEnd();
    if (out || y > first) {
      // The row above ran on into this one when this one's first word wouldn't have fitted after it: a wrap, not a
      // new line. A row filled to its end broke a word.
      // (Two columns of slack: agents keep a column or two clear at the right.)
      const above = content(rows[i - 1].text).length;
      const word = /^\S*/.exec(content(text).replace(/^ {0,2}/, ''))[0].length;
      out += above >= width ? '' : above + 1 + word > width - 2 ? ' ' : '\n';
    }
    out += y === first ? piece : piece.replace(/^ {0,2}/, '');   // a continuation row is indented to line up with the text
  }
  return out;
}

/** The selected text, cleaned up when it's in the agent's input box (see promptText); `exact` as it shows. */
function selectionText(s, exact = false) {
  const raw = s.term.getSelection();
  const pos = s.term.getSelectionPosition();
  if (exact || !pos) return raw;
  const box = inputBox(s);
  if (!box || pos.start.y < box.ruleTop || pos.end.y > box.ruleBottom) return raw;
  const first = Math.max(pos.start.y, box.top), last = Math.min(pos.end.y, box.bottom);
  if (first > last) return raw;
  return promptText(s, box, first, last, pos.start.y < box.top ? 0 : pos.start.x, pos.end.y > box.bottom ? Infinity : pos.end.x);
}

/** Copies the selection (see selectionText); false when there's none. */
function copySelection(s, exact = false) {
  if (!s.term.hasSelection()) return false;
  navigator.clipboard.writeText(selectionText(s, exact));
  return true;
}

/**
 * Selecting with the keyboard (Ctrl+Shift+M, as in Windows Terminal): a cursor that the arrows move, Shift with them
 * selects, Enter copies, Esc stops. It starts at the end of the prompt, or where the terminal's cursor is.
 */
function startMark(s) {
  const b = s.term.buffer.active;
  let at;
  if (s.term.hasSelection()) {
    const p = s.term.getSelectionPosition();
    at = { x: Math.max(0, p.end.x - 1), y: p.end.y };
  } else {
    const box = inputBox(s);
    let y = box?.bottom ?? b.baseY + b.cursorY;
    if (box) while (y > box.top && !rowText(s, y).trim()) y--;
    at = box ? { x: Math.max(0, rowText(s, y).replace(/[\s│┃]+$/, '').length), y } : { x: b.cursorX, y };
  }
  s.mark = { ...at, anchor: null };
  s.markHint ??= h('div', { class: 'mark-hint' },
    h('b', {}, 'Selecting'), ' Arrows move · Shift+arrows select · Enter copies · Esc stops');
  s.tile.querySelector('.tile-body').append(s.markHint);
  showMark(s);
}

function stopMark(s, keepSelection = false) {
  if (!s.mark) return;
  s.mark = null;
  s.markHint?.remove();
  if (!keepSelection) s.term.clearSelection();
}

function showMark(s) {
  const { x, y, anchor } = s.mark, cols = s.term.cols;
  const [a, b] = !anchor || anchor.y < y || (anchor.y === y && anchor.x <= x) ? [anchor ?? s.mark, s.mark] : [s.mark, anchor];
  s.term.select(a.x, a.y, (b.y - a.y) * cols + b.x - a.x + 1);
  const top = s.term.buffer.active.viewportY;
  if (y < top) s.term.scrollToLine(y);
  else if (y > top + s.term.rows - 1) s.term.scrollToLine(y - s.term.rows + 1);
}

/** A key while selecting with the keyboard: false when it's been dealt with. */
function markKey(s, e) {
  if (e.type !== 'keydown') return false;
  if (['Shift', 'Control', 'Alt', 'Meta'].includes(e.key)) return false;
  const m = s.mark, b = s.term.buffer.active, cols = s.term.cols, lastRow = b.length - 1;
  const textEnd = (y) => rowText(s, y).length;
  const isWord = (y, x) => /\w/.test(rowText(s, y)[x] ?? ' ');
  const copyKey = (e.key === 'c' || e.key === 'C') && (mod(e) || e.ctrlKey);
  if (e.key === 'Escape') { stopMark(s); return false; }
  if (e.key === 'Enter' || copyKey) {
    if (m.anchor && copySelection(s)) toast('Copied.');
    stopMark(s);
    return false;
  }
  const word = e.ctrlKey || e.altKey;   // Ctrl+arrows (Option+arrows on a Mac) go a word at a time
  const before = { x: m.x, y: m.y };
  switch (e.key) {
    case 'ArrowLeft':
      if (word) {
        do { if (m.x > 0) m.x--; else if (m.y > 0) { m.y--; m.x = cols - 1; } else break; } while (!isWord(m.y, m.x));
        while (m.x > 0 && isWord(m.y, m.x - 1)) m.x--;
      } else if (m.x > 0) m.x--;
      else if (m.y > 0) { m.y--; m.x = Math.max(0, textEnd(m.y) - 1); }
      break;
    case 'ArrowRight':
      if (word) {
        while (isWord(m.y, m.x) && m.x < cols - 1) m.x++;
        while (!isWord(m.y, m.x)) { if (m.x < textEnd(m.y) - 1) m.x++; else if (m.y < lastRow) { m.y++; m.x = 0; } else break; }
      } else if (m.x < cols - 1) m.x++;
      else if (m.y < lastRow) { m.y++; m.x = 0; }
      break;
    case 'ArrowUp': if (m.y > 0) m.y--; break;
    case 'ArrowDown': if (m.y < lastRow) m.y++; break;
    case 'PageUp': m.y = Math.max(0, m.y - s.term.rows); break;
    case 'PageDown': m.y = Math.min(lastRow, m.y + s.term.rows); break;
    case 'Home': if (e.ctrlKey) m.y = 0; m.x = 0; break;
    case 'End': if (e.ctrlKey) m.y = lastRow; m.x = Math.max(0, textEnd(m.y) - 1); break;
    default: stopMark(s); return true;   // anything else: back to typing
  }
  if (e.shiftKey) m.anchor ??= before;
  else m.anchor = null;
  showMark(s);
  return false;
}

// ---------------------------------------------------------------- file paths in a terminal

// A word that may be a path (no spaces), and a quoted one (which may have spaces): "C:\My Files\a.txt", 'a b/c.md'.
// Both are looked for, as apostrophes in prose can look like quotes around a path.
const PATH_WORD = /[^\s"'`<>|,;()[\]{}]+/g;
const QUOTED_PATH = /"([^"\n]{2,})"|'([^'\n]{2,})'|`([^`\n]{2,})`/g;
// Where an unquoted path that may have spaces in it starts: an absolute one (C:\, \\server, ~/ or /) or a relative one
// with a folder in it (docs/My Notes/a.md), at the start of a word. It's also tried with the next few words added on;
// the longest one there is the link.
const SPACED_PATH_START = /(?<![^\s(\[{<,;=])(?:[A-Za-z]:[\\/]|\\\\(?=[^\\\s])|~[\\/]|\/(?=[^\s/])|[^\s"'`<>|,;()[\]{}\\/]+[\\/](?=[^\s\\/]))/g;
const SPACED_PATH_MAX_SPACES = 6;

/**
 * The path in a word of terminal output, or null if it can't be one: unless it was quoted, it needs a folder
 * separator, a file extension or to be ~. Sentence punctuation after it and a :line or :line:column (as compilers and
 * Claude write them) aren't part of it. Links (anything://), options (-x) and user@host:path aren't paths.
 */
function termPathText(word, quoted = false) {
  if (word === '~') return word;
  let t = word.replace(/[.,;:!?]+$/, '').replace(/:\d+(?::\d+)?$/, '');
  if (t.length < 2 || t.length > 1024 || t.includes('://') || t.startsWith('-') || /^[\d.]+$/.test(t)) return null;
  if (/^[a-z][\w+.@-]*:/i.test(t) && !/^[a-z]:[\\/]/i.test(t)) return null;
  return quoted || /[\\/]/.test(t) || /\.[A-Za-z][A-Za-z0-9]{0,7}$/.test(t) ? t : null;
}

/**
 * Handles OSC 8 hyperlinks (a URL behind other text) in a terminal's output: they open through openUrl like any other
 * link (the host opens http/https only), and where the text shown isn't the URL itself, the real URL is shown first and
 * the person confirms. xterm passes only http/https links here (allowNonHttpProtocols: false).
 */
function oscLinkHandler(s) {
  const shownText = (range) => {
    const buf = s.term.buffer.active;
    let text = '';
    for (let y = range.start.y; y <= range.end.y; y++) {
      const line = buf.getLine(y - 1);
      if (!line) break;
      text += line.translateToString(true, y === range.start.y ? range.start.x - 1 : 0, y === range.end.y ? range.end.x : undefined);
    }
    return text.trim();
  };
  const same = (a, b) => a.replace(/\/+$/, '') === b.replace(/\/+$/, '');
  return {
    allowNonHttpProtocols: false,
    activate(ev, uri, range) {
      const open = () => request('openUrl', { uri }).catch((err) => toast(err.message, true));
      const text = shownText(range);
      if (same(text, uri)) return open();
      openModal('Open link', h('div', {},
        h('div', {}, 'The link says:'),
        h('div', { class: 'link-confirm-url' }, text || '(no text)'),
        h('div', {}, 'but it opens:'),
        h('div', { class: 'link-confirm-url' }, uri)), [
        h('button', { class: 'btn', onclick: closeModal, 'data-autofocus': true }, 'Cancel'),
        h('button', { class: 'btn primary', onclick: () => { closeModal(); open(); } }, 'Open'),
      ]);
    },
  };
}

/**
 * Makes the file and folder paths in a terminal's output links, once the host has said they're there (relative ones
 * are from the session's folder). Click opens one (a file is opened for viewing or editing, never run); its right-click
 * menu also opens the folder it's in. Paths wrapped onto the next row are found whole, whether the terminal wrapped them
 * or the program did (with a line break and an indent, as Claude Code does).
 */
function pathLinkProvider(s) {
  const cache = new Map();   // path text -> { found, at }: what the host said, rechecked after a while
  const fresh = (c) => c && performance.now() - c.at < (c.found ? 30000 : 3000);
  return {
    provideLinks(y, callback) {
      const buf = s.term.buffer.active;
      const cols = s.term.cols;
      // A row's characters, with the screen cell each one is in.
      const rows = new Map();
      const rowAt = (row) => {
        if (rows.has(row)) return rows.get(row);
        const line = buf.getLine(row);
        let r = null;
        if (line) {
          r = { text: '', at: [], wrapped: line.isWrapped };
          for (let x = 0; x < line.length; x++) {
            const cell = line.getCell(x);
            if (!cell || cell.getWidth() === 0) continue;
            const chars = cell.getChars() || ' ';
            for (let i = 0; i < chars.length; i++) r.at.push({ x: x + 1, y: row + 1 });
            r.text += chars;
          }
        }
        rows.set(row, r);
        return r;
      };
      // Whether a row carries on the one above: wrapped by the terminal, or by the program itself (Claude Code and other
      // full-screen programs end the row and indent the next). That shows as the row above going on until the next
      // row's first word wouldn't have fitted on it.
      const continues = (row) => {
        const prev = rowAt(row - 1), next = rowAt(row);
        if (!prev || !next) return false;
        if (next.wrapped) return true;
        const end = prev.text.trimEnd().length;
        const word = /^\S*/.exec(next.text.trimStart())[0];
        return end > 0 && word.length > 0 && prev.at[end - 1].x + 1 + word.length > cols;
      };
      // The whole logical line this row is part of.
      let first = y - 1;
      while (first > 0 && y - 1 - first < 8 && continues(first)) first--;
      let last = first;
      while (last < first + 15 && continues(last + 1)) last++;
      // Where the program wrapped a row, it either cut a word (a long path) there or broke the line at a space. A row
      // that reaches the last column is taken as a cut word, and any other as a break at a space; in case the program
      // wraps a little short of the edge, or a word just ended there, it's also tried with every one a cut word and with
      // every one a space.
      const programWrapped = Array.from({ length: last - first }, (_, i) => !rowAt(first + i + 1).wrapped).some(Boolean);
      const words = new Map();   // path and where it is on screen -> { path, start, end }
      const pos = (p) => p.y * 65536 + p.x;
      for (const joins of programWrapped ? ['edge', 'cut', 'space'] : ['edge']) {
        let text = '';
        let at = [];
        for (let row = first; row <= last; row++) {
          const r = rowAt(row);
          if (row === first || r.wrapped) {
            text += r.text;
            at = at.concat(r.at);
            continue;
          }
          text = text.trimEnd();
          at.length = text.length;
          const end = at[at.length - 1];
          if (joins === 'space' || (joins === 'edge' && end.x < cols)) { text += ' '; at.push({ x: end.x + 1, y: end.y }); }
          const indent = r.text.length - r.text.trimStart().length;
          text += r.text.slice(indent);
          at = at.concat(r.at.slice(indent));
        }
        const add = (word, start, quoted = false) => {
          const path = termPathText(word, quoted);
          if (!path) return;
          const from = at[start], to = at[start + path.length - 1];
          if (!from || !to || from.y > y || to.y < y) return;   // not on this row
          words.set(`${pos(from)}:${pos(to)}:${path}`, { path, start: from, end: to });
        };
        for (const m of text.matchAll(QUOTED_PATH)) add(m[1] ?? m[2] ?? m[3], m.index + 1, true);
        for (const m of text.matchAll(PATH_WORD)) add(m[0], m.index);
        for (const m of text.matchAll(SPACED_PATH_START)) {
          // The path with 1, 2, ... more words on it (single spaces only), stopping at anything a path word can't have.
          let end = m.index;
          for (let spaces = 0; spaces <= SPACED_PATH_MAX_SPACES; spaces++) {
            PATH_WORD.lastIndex = end;
            const w = PATH_WORD.exec(text);
            if (!w || w.index !== end) break;
            end = w.index + w[0].length;
            if (spaces > 0) add(text.slice(m.index, end), m.index);
            if (text[end] !== ' ' || text[end + 1] === ' ') break;
            end++;
          }
        }
        PATH_WORD.lastIndex = 0;
      }
      if (!words.size) return callback(undefined);
      const found = [...words.values()];
      const ask = [...new Set(found.map((w) => w.path).filter((p) => !fresh(cache.get(p))))];
      const lookup = ask.length ? request('terminal.paths', { id: s.id, paths: ask }) : Promise.resolve([]);
      lookup.then((links) => {
        ask.forEach((p, i) => cache.set(p, { found: links?.[i] ?? null, at: performance.now() }));
        if (cache.size > 500) cache.clear();
        const real = found.filter((w) => cache.get(w.path)?.found);
        // Where a quoted path and a word inside it are both there, the longer (the quoted one) is the link.
        const span = (w) => pos(w.end) - pos(w.start);
        const kept = real.filter((w) => !real.some((o) => o !== w && pos(o.start) <= pos(w.start) && pos(o.end) >= pos(w.end) && span(o) > span(w)));
        callback(kept.map((w) => {
          const link = cache.get(w.path).found;
          return {
            range: { start: w.start, end: w.end },
            text: w.path,
            decorations: { underline: true, pointerCursor: true },
            activate: (e) => { if (e.button === 0) openTermPath(s, link); },
            hover: () => {
              s.hoverPath = link;
              s.surface.title = `${link.path}\nClick to open · right-click to open the folder it's in`;
            },
            leave: () => {
              if (s.hoverPath === link) s.hoverPath = null;
              s.surface.removeAttribute('title');
            },
          };
        }));
      }, () => callback(undefined));
    },
  };
}

function openTermPath(s, link, inFolder = false) {
  request('terminal.openPath', { id: s.id, path: link.path, inFolder }).catch((e) => toast(e.message, true));
}

function moveSession(s, delta) {
  // Swap with the neighbour shown next to it, within its own project group (tabs are grouped by project), and among the
  // pinned or the unpinned, since pinned ones stay first.
  const shown = visibleSessions();
  const neighbour = shown[shown.indexOf(s) + delta];
  if (!neighbour || projectIndex(neighbour) !== projectIndex(s) || neighbour.pinned !== s.pinned) return;
  const ids = state.sessions.map((x) => x.id);
  const i = ids.indexOf(s.id), j = ids.indexOf(neighbour.id);
  [ids[i], ids[j]] = [ids[j], ids[i]];
  state.sessions = ids.map((id) => state.byId.get(id));
  post({ type: 'reorder', ids });
  renderSessionTabs();
  renderSessionPicker();
  layout();
}

function openModal(title, body, buttons) {
  // A dialog replacing another closes it.
  const hook = onModalClose;
  onModalClose = null;
  hook?.();
  const hostEl = $('#modalHost');
  const footer = h('div', { class: 'modal-footer' }, buttons);
  hostEl.replaceChildren(h('div', { class: 'modal' }, h('div', { class: 'modal-title' }, title), h('div', { class: 'modal-body' }, body), footer));
  hostEl.hidden = false;
  // Never start focus on a destructive button: a stray Enter/Space must not confirm data loss.
  setTimeout(() => hostEl.querySelector('input, [data-autofocus], button.primary:not(.danger)')?.focus(), 20);
}

/** Called once when the open dialog closes, however it's closed (set by dialogs that preview changes). */
let onModalClose = null;

function closeModal() {
  const hook = onModalClose;
  onModalClose = null;
  hook?.();
  $('#modalHost').hidden = true;
  $('#modalHost').replaceChildren();
  const s = state.byId.get(state.expandedId);
  if (s) s.term.focus();
}

$('#modalHost').addEventListener('mousedown', (e) => { if (e.target.id === 'modalHost') closeModal(); });

function confirmDialog(title, text, okLabel, danger, onOk) {
  openModal(title, h('div', {}, text), [
    h('button', { class: 'btn', onclick: closeModal, 'data-autofocus': danger }, 'Cancel'),
    h('button', { class: 'btn ' + (danger ? 'danger primary' : 'primary'), onclick: () => { closeModal(); onOk(); } }, okLabel),
  ]);
}

const confirmRestart = (s) => confirmDialog('Restart session', `Restart "${s.name}"? The running process will be terminated.`, 'Restart', true, () => restartSession(s));
const confirmStop = (s) => confirmDialog('Stop session', `Stop "${s.name}"? The running process will be terminated.`, 'Stop', true, () => request('stop', { id: s.id }));
const confirmRemove = (s) => confirmDialog('Remove session',
  `Remove "${s.name}" from LlamaTree?${s.running ? ' Its running process will be terminated.' : ''}\nThe folder and its files are not touched.`,
  'Remove', true, () => request('removeSession', { id: s.id }).catch((e) => toast(e.message, true)));

function field(label, input, help) {
  return h('div', { class: 'field' }, h('label', {}, label), input, help && h('div', { class: 'help' }, help));
}

/**
 * A project picker: "No project", each project, or "New project…" (which reveals a name box). resolve() returns the
 * chosen project id, creating the new project first if needed, or null for no project.
 */
function projectField(selectedId) {
  const NEW = '__new__';
  const select = h('select', {},
    h('option', { value: '' }, 'No project'),
    state.projects.map((p) => h('option', { value: p.id, selected: p.id === selectedId }, p.name)),
    h('option', { value: NEW }, 'New project…'));
  const newName = h('input', { placeholder: 'Project name', spellcheck: 'false', hidden: true, maxlength: '60' });
  select.addEventListener('change', () => {
    newName.hidden = select.value !== NEW;
    if (!newName.hidden) newName.focus();
  });
  let created = null;   // so retrying after a failed save doesn't create the project twice
  return {
    el: field('Project', h('div', { class: 'stack' }, h('div', { class: 'combo' }, select, h('span', { class: 'combo-btn' }, iconEl('chevD'))), newName)),
    select,
    newName,
    async resolve() {
      if (select.value !== NEW) return select.value || null;
      const wanted = newName.value.trim();
      if (!wanted) throw new Error('Enter a name for the new project.');
      if (created?.name !== wanted) created = { name: wanted, id: await request('projects.add', { name: wanted }) };
      return created.id;
    },
  };
}

/** The project new sessions go into: the one you're looking at if exactly one is shown, otherwise none. */
function defaultProjectId() {
  const shown = state.projects.filter((p) => !state.hiddenProjects.has(p.id));
  return shown.length === 1 ? shown[0].id : null;
}

/**
 * The folder New session fills in for project `id`: the last one a session was added in for it on this computer, else
 * the folder of its newest session here, else none.
 */
function projectFolder(id) {
  if (!id) return '';
  const remembered = store.get('projectDirs', {})[id];
  if (remembered) return remembered;
  return state.sessions.filter((s) => s.project === id && !s.server).at(-1)?.directory ?? '';
}

function rememberProjectFolder(id, dir) {
  if (!id || !dir) return;
  const dirs = store.get('projectDirs', {});
  for (const k of Object.keys(dirs)) if (!state.projects.some((p) => p.id === k)) delete dirs[k];   // projects since removed
  dirs[id] = dir;
  store.set('projectDirs', dirs);
}

/**
 * When an agent session on this computer starts: when its terminal is first shown ("click"), or as LlamaTree
 * opens ("always", or "running": if it was running as LlamaTree closed). A project has one of these for its sessions
 * (with null for "click"), and a session has its own or '' for its project's. See SessionInfo.StartWithApp.
 */
const START_CHOICES = [
  ['click', 'When you first click on its terminal', 'when you first click on its terminal'],
  ['running', 'When LlamaTree opens, if its terminal was running when LlamaTree last closed', 'when LlamaTree opens, if it was running'],
  ['always', 'When LlamaTree opens, always', 'when LlamaTree opens, always'],
];
const STARTS_HELP = 'Started when you first click on its terminal, its start-up context (hooks, the date, Git status) is fresh when you use it. "If its terminal was running" brings back the terminals you were using, even after you sign out or restart the computer.';

const comboSelect = (select) => h('div', { class: 'combo' }, select, h('span', { class: 'combo-btn' }, iconEl('chevD')));

/** "When you first click on its terminal", in short, for what a session following project `id` (or none) does. */
function projectStartText(id) {
  const value = state.projects.find((p) => p.id === id)?.startWithApp || 'click';
  return START_CHOICES.find(([v]) => v === value)[2];
}

/**
 * A session's Starts: its project's (the first choice, which says what that is), or one of its own. setProject(id)
 * keeps the first choice's words right when the project is changed in the same dialog.
 */
function startsField(selected, projectId) {
  const same = h('option', { value: '', selected: !selected });
  const setProject = (id) => {
    const p = state.projects.find((x) => x.id === id);
    same.textContent = p ? `Same as ${p.name}: ${projectStartText(id)}`
      : id === '__new__' ? `Same as the new project: ${projectStartText(null)}`   // projectField's "New project…"
      : `Default (no project): ${projectStartText(null)}`;
  };
  setProject(projectId);
  const select = h('select', {}, same, START_CHOICES.map(([value, label]) => h('option', { value, selected: selected === value }, label)));
  return { select, setProject, el: field('Starts', comboSelect(select), STARTS_HELP) };
}

/** Follows a project picker (projectField) in a session's dialog: a new project's sessions start when clicked. */
function startsFollowProject(starts, project) {
  project.select.addEventListener('change', () => starts.setProject(project.select.value));
}

function showEditDialog(s, focus) {
  const agent = agentOf(s.command);
  const name = h('input', { value: s.name, spellcheck: 'false' });
  const command = h('input', { value: s.command, spellcheck: 'false' });
  const project = projectField(s.project);
  const starts = agent && !s.server ? startsField(s.startWithApp, s.project) : null;   // a server's session runs with its own LlamaTree
  if (starts) startsFollowProject(starts, project);
  // A session on this computer can move: its folder is moved on disk (a worktree by git), and the session with it.
  const folder = h('input', { value: s.directory, readonly: !!s.server, spellcheck: 'false' });
  const browse = !s.server && h('button', {
    class: 'btn', title: 'Pick the folder to move it into; it keeps its name there',
    onclick: async () => {
      const parent = await request('pickFolder', { initial: parentFolder(folder.value.trim() || s.directory) });
      if (parent) folder.value = parent.replace(/[\\/]+$/, '') + pathSep(parent) + leafName(s.directory.replace(/[\\/]+$/, ''));
    },
  }, 'Browse…');
  const p = projectOf(s);
  const sample = h('span', { class: 'colour-sample' }, h('span', { class: 'strip-dot' }), s.name);
  const colour = colourField(s.color, p ? projectColor(p) : cssColor(getComputedStyle(document.body).getPropertyValue('--accent-strong').trim()) || '#7160e8',
    p ? 'Its project’s' : 'None', p ? `Use ${p.name}’s colour` : 'No colour: the accent colour', (shown) => sample.style.setProperty('--session', shown));
  colour.el.append(sample);
  const error = h('div', { class: 'form-error', hidden: true });
  const save = async () => {
    let projectId;
    try {
      projectId = await project.resolve();
    } catch (e) {
      error.hidden = false;
      error.textContent = e.message;
      return;
    }
    const target = folder.value.trim();
    const moving = !s.server && target && normPath(target) !== normPath(s.directory);
    request('updateSession', {
      id: s.id, name: name.value, command: command.value, project: projectId ?? '', color: colour.value() ?? '', ...(starts && { startWithApp: starts.select.value }),
    }).catch((e) => toast(e.message, true));
    closeModal();
    if (moving) confirmMoveFolder(s, target);
    else if (s.running) {
      // A running agent keeps its conversation's name in memory, so the host names the conversation before the next start.
      const agent = agentOf(command.value);
      const newName = name.value.trim();
      const renames = newName && newName !== s.name && agent?.renames && agent === agentOf(s.command);
      const commandChanged = command.value.trim() !== s.command;
      if (commandChanged && renames) toast(`Command changes apply, and the ${agent.name} conversation takes the new name, the next time the session starts.`);
      else if (commandChanged) toast('Command changes apply the next time the session starts.');
      else if (renames) toast(`The ${agent.name} conversation takes the new name the next time the session starts.`);
    }
    if (projectId && state.hiddenProjects.has(projectId)) toast(`"${s.name}" moved to a project that's hidden; tick it above to see the session.`);
  };
  for (const i of [name, command, project.newName, folder]) i.addEventListener('keydown', (e) => { if (e.key === 'Enter') save(); });
  openModal('Edit session', [
    field('Name', name),
    field('Command', h('div', { class: 'combo' }, command, commandSuggestions(command, undefined, () => !!(machine || s.server))),
      `For example: claude, claude --model opus, codex, or a shell such as ${shellsFor(machine || s.server).join(' or ')}`),
    project.el,
    field('Colour', colour.el, 'On its name under the terminal, its cursor, and its border while you’re typing in it, so you can tell it from the others.'),
    field('Folder', s.server ? folder : h('div', { class: 'inline' }, folder, browse),
      !s.server && 'Change it to move the folder itself on disk, and the session with it (a worktree is moved with git). Its conversations go along.'),
    agent && field('Conversation',
      h('input', {
        value: s.conversation ?? '', readonly: true, spellcheck: 'false',
        placeholder: agent.choosesId ? `Learned from ${agent.name} once it has picked one (--continue)` : `Learned from ${agent.name} once it has started one`,
      }),
      `The conversation this session reopens each time it starts, followed ${agent.follows}. Change it with Resume a different conversation…`),
    starts?.el,
    error,
  ], [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), h('button', { class: 'btn primary', onclick: save }, 'Save')]);
  if (focus === 'project') setTimeout(() => project.select.focus(), 30);
  if (focus === 'color') setTimeout(colour.openCustom, 30);
}

/** An agent's name as a tag, in its colour (AgentProfile.Color) when it has one; the stylesheet picks the theme's. */
function agentTag(id) {
  const a = agentById(id);
  return h('span', {
    class: 'conv-agent' + (agentStyle(a) ? ' colored' : ''),
    style: agentStyle(a),
  }, a?.name ?? id);
}

const leafName = (path) => (path || '').split(/[\\/]/).filter(Boolean).pop() || path;
/** The separator the path is written with. */
const pathSep = (path) => /^[a-z]:|\\/i.test(path) ? '\\' : '/';
/** The folder the path is in (itself for a drive or the root). */
const parentFolder = (path) => {
  const p = (path || '').replace(/[\\/]+$/, '');
  const i = Math.max(p.lastIndexOf('\\'), p.lastIndexOf('/'));
  return i > 0 && !/^[a-z]:$/i.test(p.slice(0, i)) ? p.slice(0, i) : p.slice(0, i + 1) || p;
};

/**
 * Moving a session's folder (Edit session): what goes with it, then the move. Every session on this computer in the
 * folder or inside it moves too, and running ones are stopped first, since their programs hold the folder.
 */
function confirmMoveFolder(s, target) {
  const from = s.directory;
  const along = state.sessions.filter((x) => x !== s && !x.server && underPath(x.directory, from));
  const running = [s, ...along].filter((x) => x.running);
  const names = (list) => list.map((x) => `“${x.name}”`).join(', ');
  openModal('Move folder', [
    h('div', {}, `Move the folder of “${s.name}” on disk, with everything in it?`),
    field('From', h('input', { value: from, readonly: true })),
    field('To', h('input', { value: target, readonly: true })),
    h('div', { class: 'dim' }, s.git?.isRepo && normPath(s.git.root) === normPath(from)
      ? 'It’s a Git repository folder: a worktree is moved with git worktree move, and a repository’s main folder has its other worktrees repaired afterwards.'
      : 'Nothing else changes: the folder is renamed to its new place.'),
    along.length > 0 && h('div', {}, `${along.length === 1 ? 'This session moves' : 'These sessions move'} with it: ${names(along)}.`),
    running.length > 0 && h('div', { class: 'form-error' }, `${names(running)} ${running.length === 1 ? 'is' : 'are'} running and will be stopped first. Start ${running.length === 1 ? 'it' : 'them'} again afterwards: the conversation carries on.`),
    h('div', { class: 'dim' }, 'Claude and Codex conversations had in the folder move with it, so the session reopens its conversation there. Anything else with the folder open (an editor, a build server) has to let go of it first.'),
  ], [
    h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('button', {
      class: 'btn primary' + (running.length ? ' danger' : ''),
      onclick: () => {
        closeModal();
        toast(`Moving ${from}…`);
        request('moveSession', { id: s.id, directory: target, stop: running.length > 0 })
          .then(() => toast(`Moved to ${target}.`))
          .catch((e) => toast(e.message, true));
      },
    }, running.length ? 'Stop and move' : 'Move'),
  ]);
}

/** The snippet as text and <mark>s, with each place it says q (lower case) marked. */
function markedText(snippet, q) {
  const parts = [];
  const lower = snippet.toLowerCase();
  let from = 0;
  for (let at; q && (at = lower.indexOf(q, from)) >= 0; from = at + q.length)
    parts.push(snippet.slice(from, at), h('mark', {}, snippet.slice(at, at + q.length)));
  return [...parts, snippet.slice(from)];
}

/**
 * Searchable list of Claude Code's and Codex's saved conversations (optionally limited to one folder, or one agent's).
 * onPick(conv, confirm) fires on click; confirm is true for a double-click. Each conversation's agent is conv.agent.
 * within: a folder the list starts narrowed to, shown as a chip above it; clicking the chip shows them all again
 * (onShowAll tells the caller, so a picker built again stays that way).
 */
function conversationPicker({ directory = null, agent = null, server = null, within = null, onShowAll = () => {}, onPick }) {
  const search = h('input', { placeholder: 'Search conversations by title, folder or what was said…', spellcheck: 'false' });
  const list = h('div', { class: 'conv-list' }, h('div', { class: 'conv-empty' }, 'Loading conversations…'));
  let all = [];
  let selected = null;
  // What was said in them is searched where they're kept, a moment after the typing stops: said holds, for the text
  // it was asked for, where each conversation that says it does (by agent and id). Until it answers, and from a
  // computer whose LlamaTree can't search, the list is narrowed by title, prompt and folder alone.
  let said = { q: '', found: null };
  let saidTimer = 0;
  const keyOf = (c) => c.agent + ' ' + c.sessionId;
  const searchSaid = () => {
    clearTimeout(saidTimer);
    const q = search.value.trim().toLowerCase();
    if (q === said.q) return;
    said = { q, found: null };
    if (q.length < 2) return;
    saidTimer = setTimeout(() => {
      request('conversations.search', { text: q, directory, agent, ...onServer(server) })
        .then((r) => { if (said.q === q) { said.found = new Map((r || []).map((m) => [keyOf(m), m])); render(); } })
        .catch(() => { if (said.q === q) { said.found = new Map(); render(); } });
    }, 250);
  };
  const chip = within && h('button', {
    class: 'chip conv-within',
    title: `Only conversations in ${within}. Click to show all of them.`,
    onclick: () => { within = null; chip.remove(); onShowAll(); render(); search.focus(); },
  }, h('span', {}, `In ${leafName(within)}`), iconEl('close'));

  const openIn = (conv) => state.sessions.find((x) => x.conversation === conv.sessionId || x.command.includes(conv.sessionId));

  const render = () => {
    const q = search.value.trim().toLowerCase();
    const found = said.q === q ? said.found : null;
    const searching = q.length >= 2 && !found;
    const items = all.filter((c) => (!within || normPath(c.cwd) === normPath(within))
      && (!q || found?.has(keyOf(c)) || [c.title, c.firstPrompt, c.lastPrompt, c.cwd, c.branch].some((v) => v && v.toLowerCase().includes(q))));
    const more = searching && h('div', { class: 'conv-empty conv-searching' }, 'Searching what was said…');
    if (!items.length) {
      list.replaceChildren(more || h('div', { class: 'conv-empty' }, all.length ? (within && !q ? 'No saved conversations in this folder.' : 'No conversations match.') : directory ? 'No saved conversations for this folder.' : 'No saved conversations found.'));
      return;
    }
    list.replaceChildren(...items.slice(0, 200).map((c) => {
      const open = openIn(c);
      const prompt = c.lastPrompt && c.lastPrompt !== c.firstPrompt ? c.lastPrompt : c.firstPrompt;
      const match = found?.get(keyOf(c));
      return h('div', {
        class: 'conv-item' + (selected === c ? ' selected' : '') + (open ? ' open' : ''),
        title: `${c.title}\n${c.cwd ?? ''}\nSession ${c.sessionId}${open ? `\nAlready open in "${open.name}"` : ''}`,
        onclick: () => { if (open) return; selected = c; render(); onPick(c, false); },
        ondblclick: () => { if (!open) onPick(c, true); },
      },
      h('div', { class: 'conv-title' }, h('span', {}, c.title),
        !agent && agentTag(c.agent),
        open ? h('span', { class: 'conv-open' }, 'open in ' + open.name)
          : Date.now() - new Date(c.modified) < 3 * 60000 && h('span', { class: 'conv-open', title: 'Updated in the last few minutes — it may still be running in another terminal' }, 'active now')),
      h('div', { class: 'conv-meta' }, [!directory && c.cwd, c.branch && 'on ' + c.branch, relTime(c.modified)].filter(Boolean).join('  ·  ')),
      match ? h('div', { class: 'conv-prompt conv-said', title: match.prompt ? 'In a prompt you sent' : 'In an answer' }, h('span', { class: 'conv-who' }, match.prompt ? 'You: ' : 'Answer: '), ...markedText(match.snippet, q))
        : prompt && h('div', { class: 'conv-prompt' }, prompt));
    }), ...(more ? [more] : []));
  };

  search.addEventListener('input', () => { searchSaid(); render(); });
  request('conversations', { directory, agent, ...onServer(server) })
    .then((r) => { all = r || []; render(); })
    .catch((e) => list.replaceChildren(h('div', { class: 'conv-empty' }, e.message)));
  return h('div', { class: 'conv-picker' }, search, chip, list);
}

// ------------------------------------------------------------------ welcome: no sessions at all

/**
 * With no sessions (the first run, or after closing them all) the empty grid welcomes you, in one of three ways:
 * - with the conversations already had with Claude or Codex, latest first: tick any number and open them together, or
 *   double-click one to open just it;
 * - with neither agent installed, how to install one (it checks again on its own, so installing one shows up here);
 * - with an agent but no conversations yet, a nudge to start the first session.
 * What it shows is read on the way in, again when the window comes back to the front, and again every few seconds while
 * there's nothing to list (the host may still be starting, or an agent being installed). A full list is kept for a
 * minute, and only rebuilt when it's read, so redraws keep its ticks and scroll.
 */
const welcome = { at: 0, read: false, installed: null, conversations: [], loading: false, retry: 0, picked: new Set(), project: null };
const WELCOME_SHOWN = 20;

function renderWelcome(on) {
  if (on) readWelcome();
  const known = welcome.installed != null;   // until the host first answers, just the title
  const noAgents = on && known && !welcome.installed.length;
  const list = on && !noAgents && welcome.conversations.length > 0;
  $('#empty').classList.toggle('welcome', on);   // shows the LlamaTree mark above the title
  if (noAgents && $('#emptyAgents').hidden) buildWelcomeAgents();   // on the way in: a server's window knows it's one by then
  $('#emptyAgents').hidden = !noAgents;
  $('#emptyRecent').hidden = $('#btnResumeEmpty').hidden = !list;
  syncWelcomePicked(list);
  if (!on) return;
  $('#empty .empty-title').textContent = 'Welcome to LlamaTree';
  $('#empty .empty-sub').textContent = !known ? ''
    : noAgents ? 'Each session runs an AI agent in a folder of yours. Install one to get started.'
    : list ? 'Pick up where you left off: tick the conversations to carry on and open them as sessions, or start a new one.'
    : 'Start your first session: pick a folder to work in, and it opens there.';
}

function readWelcome() {
  const full = welcome.read && welcome.installed?.length && welcome.conversations.length;
  if (welcome.loading || Date.now() - welcome.at < (full ? 60000 : 4000)) return;
  welcome.loading = true;
  Promise.all([request('agents.installed', {}), request('conversations', {})])
    .then(([installed, conversations]) => {
      welcome.read = true;
      welcome.installed = installed || [];
      welcome.conversations = (conversations || []).filter((c) => c.cwd && agentById(c.agent)).slice(0, WELCOME_SHOWN);
    })
    .catch(() => { welcome.read = false; })
    .finally(() => {
      welcome.loading = false;
      welcome.at = Date.now();
      const ids = new Set(welcome.conversations.map((c) => c.sessionId));
      for (const id of welcome.picked) if (!ids.has(id)) welcome.picked.delete(id);
      buildWelcomeList();
      if (state.sessions.length) return;
      renderWelcome(true);
      // Nothing to list yet: look again soon, while the window is on screen (coming back to it looks at once).
      clearTimeout(welcome.retry);
      if (!(welcome.read && welcome.installed.length && welcome.conversations.length))
        welcome.retry = setTimeout(() => { if (!state.sessions.length && !document.hidden) renderWelcome(true); }, 5000);
    });
}

window.addEventListener('focus', () => {
  if (state.sessions.length) return;
  welcome.at = 0;   // an agent installed, or a conversation had, while the window was in the background
  renderWelcome(true);
});

/**
 * How to install each agent, from their own setup pages (code.claude.com/docs/en/setup and the openai/codex README):
 * the one-line installer for this computer's system (both kinds in a server's window, which may be either).
 */
const AGENT_INSTALLS = [
  {
    name: 'Claude Code', guide: 'https://code.claude.com/docs/en/setup',
    windows: 'irm https://claude.ai/install.ps1 | iex',
    unix: 'curl -fsSL https://claude.ai/install.sh | bash',
  },
  {
    name: 'Codex', guide: 'https://github.com/openai/codex',
    windows: 'powershell -ExecutionPolicy ByPass -c "irm https://chatgpt.com/codex/install.ps1 | iex"',
    unix: 'curl -fsSL https://chatgpt.com/codex/install.sh | sh',
  },
  {
    name: 'Antigravity', guide: 'https://antigravity.google/cli',
    windows: 'irm https://antigravity.google/cli/install.ps1 | iex',
    unix: 'curl -fsSL https://antigravity.google/cli/install.sh | bash',
  },
  {
    name: 'Grok', guide: 'https://github.com/xai-org/grok-build',
    windows: 'irm https://x.ai/cli/install.ps1 | iex',
    unix: 'curl -fsSL https://x.ai/cli/install.sh | bash',
  },
  {
    name: 'OpenCode', guide: 'https://opencode.ai/docs/',
    windows: 'npm install -g opencode-ai',
    unix: 'curl -fsSL https://opencode.ai/install | bash',
  },
];

function buildWelcomeAgents() {
  const kinds = machine ? [['windows', 'Windows (PowerShell)'], ['unix', 'macOS or Linux']]
    : [IS_MAC || IS_LINUX ? ['unix', 'In a terminal'] : ['windows', 'In PowerShell']];
  const copy = (text, btn) => navigator.clipboard.writeText(text)
    .then(() => { btn.textContent = 'Copied'; setTimeout(() => { btn.textContent = 'Copy'; }, 1500); })
    .catch((e) => toast(e.message, true));
  $('#emptyAgents').replaceChildren(
    h('div', { class: 'agents-missing' }, machine
      ? 'No AI agent is installed on this server, so its sessions have nothing to run. Install one of these:'
      : 'No AI agent is installed on this computer, so sessions have nothing to run. Install one of these:'),
    ...AGENT_INSTALLS.map((a) => h('div', { class: 'agent-install' },
      h('div', { class: 'agent-install-head' }, h('b', {}, a.name),
        h('a', { href: '#', onclick: (e) => { e.preventDefault(); request('openUrl', { uri: a.guide }).catch((err) => toast(err.message, true)); } }, 'Install guide')),
      kinds.map(([kind, label]) => {
        const btn = h('button', { class: 'btn', onclick: () => copy(a[kind], btn) }, 'Copy');
        return h('div', { class: 'agent-install-cmd' },
          h('div', { class: 'agent-install-label' }, label),
          h('div', { class: 'agent-install-line' }, h('code', {}, a[kind]), btn));
      }))),
    h('div', { class: 'agents-again' }, 'This page checks again by itself once one is installed. ',
      h('button', { class: 'btn', onclick: () => { welcome.at = 0; renderWelcome(!state.sessions.length); } }, 'Check again')));
}

function buildWelcomeList() {
  $('#emptyRecent').replaceChildren(h('div', { class: 'conv-list' }, welcome.conversations.map((c) => {
    const prompt = c.lastPrompt && c.lastPrompt !== c.firstPrompt ? c.lastPrompt : c.firstPrompt;
    const box = h('input', { type: 'checkbox', tabindex: '-1' });
    const toggle = () => {
      if (welcome.picked.has(c.sessionId)) welcome.picked.delete(c.sessionId); else welcome.picked.add(c.sessionId);
      syncWelcomePicked(true);
    };
    return h('div', {
      class: 'conv-item welcome-item', tabindex: '0', 'data-id': c.sessionId,
      title: `${c.title}\n${c.cwd}\nSession ${c.sessionId}\nClick to tick it; double-click to open just this one`,
      onclick: toggle,
      ondblclick: () => resumeAsSessions([c]),
      onkeydown: (e) => {
        if (e.key === ' ') { e.preventDefault(); toggle(); }
        else if (e.key === 'Enter') openWelcomePicked(c);
      },
    },
    box,
    h('div', { class: 'welcome-text' },
      h('div', { class: 'conv-title' }, h('span', {}, c.title), agentTag(c.agent),
        Date.now() - new Date(c.modified) < 3 * 60000 && h('span', { class: 'conv-open', title: 'Updated in the last few minutes — it may still be running in another terminal' }, 'active now')),
      h('div', { class: 'conv-meta' }, [c.cwd, c.branch && 'on ' + c.branch, relTime(c.modified)].filter(Boolean).join('  ·  ')),
      prompt && h('div', { class: 'conv-prompt' }, prompt)));
  })));
  buildWelcomeProject();
}

/**
 * The project the sessions go into, in one box like the New Session dialog's Command: pick from its drop-down (the
 * arrow, or Alt+Down) or type a name, and a name that isn't a project yet makes one. The drop-down also suggests the
 * ticked conversations' folder names as new projects. Empty is no project. resolve() gives the project's id (creating
 * it first if needed), or null.
 */
function buildWelcomeProject() {
  const initial = state.projects.find((p) => p.id === defaultProjectId());
  const input = h('input', {
    value: initial?.name ?? '', spellcheck: 'false', maxlength: '60',
    placeholder: 'No project: choose one, or type a name for a new one',
  });
  const note = h('div', { class: 'help' });
  const byName = (name) => state.projects.find((p) => p.name.toLowerCase() === name.toLowerCase());
  const describe = () => {
    const name = input.value.trim();
    note.textContent = !name ? 'No project: the sessions go under No project (right-click it later to make a project of them).'
      : byName(name) ? `Adds the sessions to ${byName(name).name}.`
      : `Makes a new project, "${name}", for the sessions.`;
  };
  const choose = (name) => { input.value = name; describe(); input.focus(); };
  const suggestions = () => {
    const r = input.getBoundingClientRect();
    const current = input.value.trim().toLowerCase();
    const folders = [...new Set(welcome.conversations.filter((c) => welcome.picked.has(c.sessionId)).map((c) => leafName(c.cwd)))]
      .filter((f) => !byName(f));
    showMenu(r.left, r.bottom + 2, [
      { label: 'No project', checked: !current, action: () => choose('') },
      state.projects.length && '-',
      ...state.projects.map((p) => ({ label: p.name, checked: p.name.toLowerCase() === current, action: () => choose(p.name) })),
      folders.length && '-',
      folders.length && { header: 'New project' },
      ...folders.map((f) => ({ label: f, checked: f.toLowerCase() === current, action: () => choose(f) })),
    ]);
    openMenuEl.style.minWidth = r.width + 'px';
  };
  input.addEventListener('input', describe);
  input.addEventListener('keydown', (e) => {
    if (e.altKey && e.key === 'ArrowDown') { e.preventDefault(); suggestions(); }
    else if (e.key === 'Enter') openWelcomePicked();
  });
  const arrow = h('button', { class: 'combo-btn', title: 'Projects (Alt+Down)', tabindex: '-1', onclick: suggestions }, iconEl('chevD'));
  let created = null;   // so retrying after a failed add doesn't make the project twice
  welcome.project = {
    async resolve() {
      const name = input.value.trim();
      if (!name) return null;
      const existing = byName(name);
      if (existing) return existing.id;
      if (created?.name !== name) created = { name, id: await request('projects.add', { name }) };
      return created.id;
    },
  };
  describe();
  $('#emptyProject').replaceChildren(field('Project', h('div', { class: 'combo' }, input, arrow)), note);
}

/**
 * The ticks, and the Open button that counts them (the main button while anything is ticked, else New Session is).
 * The project box and the button are always there, disabled until something is ticked, so ticking moves nothing.
 */
function syncWelcomePicked(shown) {
  for (const row of $('#emptyRecent').querySelectorAll('.welcome-item')) {
    const on = welcome.picked.has(row.dataset.id);
    row.classList.toggle('selected', on);
    row.querySelector('input').checked = on;
  }
  const n = shown ? welcome.picked.size : 0;
  $('#emptyProject').hidden = !shown;
  const open = $('#btnOpenPicked');
  open.hidden = !shown;
  open.disabled = !n;
  open.textContent = n === 1 ? 'Open 1 session' : n ? `Open ${n} sessions` : 'Open sessions';
  $('#btnAddEmpty').classList.toggle('primary', !n);
}

/** Opens the ticked conversations; Enter on a row with nothing ticked opens that row's. */
function openWelcomePicked(fallback = null) {
  const list = welcome.conversations.filter((c) => welcome.picked.has(c.sessionId));
  if (!list.length && fallback) list.push(fallback);
  if (list.length) resumeAsSessions(list);
}

/**
 * A session for each saved conversation, in its folder, with the command last used for its agent (else the plain one),
 * in the project chosen under the list.
 */
async function resumeAsSessions(convs) {
  const last = store.get('lastCommand', null);
  let projectId;
  try { projectId = welcome.project ? await welcome.project.resolve() : defaultProjectId(); }
  catch (e) { toast(e.message, true); welcome.project?.newName.focus(); return; }
  const project = projectId ?? '';
  const taken = new Set(state.sessions.map((x) => x.name.toLowerCase()));
  const unique = (base) => {
    let name = base;
    for (let n = 2; taken.has(name.toLowerCase()); n++) name = `${base} ${n}`;
    taken.add(name.toLowerCase());
    return name;
  };
  const sessions = convs.map((c) => ({
    directory: c.cwd, name: unique(leafName(c.cwd)), conversation: c.sessionId, project,
    command: last && agentOf(last)?.id === c.agent ? ownOptionsOnly(last) : agentById(c.agent).programs[0],
  }));
  const before = new Set(state.sessions.map((x) => x.id));
  try {
    await request('addSessions', { sessions });
    welcome.picked.clear();
    buildWelcomeProject();   // fresh for next time: the project just made is now one to pick
    if (projectId && state.hiddenProjects.has(projectId)) toggleProject(projectId);   // on screen even if its project was hidden
    store.set('lastDir', convs[0].cwd);
    rememberProjectFolder(projectId, convs[0].cwd);
    const added = state.sessions.filter((x) => !before.has(x.id));
    if (added.length === 1) expand(added[0].id);   // several stay side by side in the grid
  } catch (e) { toast(e.message, true); }
}

/**
 * The drop-down arrow for a Command box: each agent's plain command, then the shells (shellsFor), to pick from like a
 * combo box's list (the arrow, or Alt+Down in the box). The box stays free to type over (e.g. "claude --model opus").
 * remote: whether the session runs on a server, asked each time the list opens (New session's Computer can change).
 */
function commandSuggestions(command, onPick = () => {}, remote = () => !!machine) {
  const item = (label, kbd) => ({
    label, kbd, checked: command.value.trim() === label,
    action: () => { command.value = label; onPick(); command.focus(); },
  });
  const show = () => {
    const r = command.getBoundingClientRect();
    showMenu(r.left, r.bottom + 2, [
      { header: 'AI agent' }, ...state.agents.map((a) => item(a.programs[0], a.name)),
      '-', { header: 'Shell' }, ...shellsFor(remote()).map((x) => item(x, SHELL_NAMES[x])),
    ]);
    openMenuEl.style.minWidth = r.width + 'px';
  };
  command.addEventListener('keydown', (e) => { if (e.altKey && e.key === 'ArrowDown') { e.preventDefault(); show(); } });
  return h('button', { class: 'combo-btn', title: 'Suggested commands (Alt+Down)', tabindex: '-1', onclick: show }, iconEl('chevD'));
}

// ------------------------------------------------------------------ workflows and teams
// A session can run a workflow with collaborators: picked in New Session, or started for a session that's already
// there (its menu's Workflow). Workflows are LlamaTree's own and those designed here (the designer below); the host
// keeps them (Teams/Workflow.cs) and keeps the place of each one that runs (Teams/TeamRunner.cs).

/** The teams changed (one was made, a collaborator started or answered, a step ended): the tiles' marks follow. */
function onTeams(teams) {
  state.teams = new Map(teams.map((t) => [t.lead, t]));
  for (const s of state.sessions) renderTileHeader(s);
  document.dispatchEvent(new CustomEvent('teams'));
}

/** The workflows changed (one was saved or deleted): open pickers follow. */
function onWorkflows(m) {
  state.workflows = m.workflows || [];
  state.workflowLimits = m.limits || state.workflowLimits;
  document.dispatchEvent(new CustomEvent('workflows'));
}

/** The team a session belongs to: { team, member } for its lead or one of its collaborators, else null. */
function teamOf(s) {
  const led = state.teams.get(s.id);
  if (led) return { team: led, member: led.members.find((m) => m.lead) };
  const team = s.startedBy && state.teams.get(s.startedBy);
  const member = team?.members.find((m) => m.session === s.id);
  return member ? { team, member } : null;
}

/** Where a team's workflow stands, in a few words: "step 2 of 5: Review". */
function teamPlace(team) {
  const steps = team.workflow.steps;
  const at = steps[team.at];
  switch (team.phase) {
    case 'idle': return 'waiting for a task';
    case 'done': return 'all steps done';
    case 'pause': return `step ${team.at + 1} of ${steps.length}: waiting for you to decide`;
    case 'failed': return `step ${team.at + 1} of ${steps.length}: stopped, someone didn’t finish`;
    default: return `step ${Math.min(team.at + 1, steps.length)} of ${steps.length}${at ? `: ${at.name}` : ''}`;
  }
}

/** The tile's mark for a team: on the lead, the workflow and how many take part; on a collaborator, its role. */
function teamMark(s) {
  const t = teamOf(s);
  if (!t) return null;
  const others = t.team.members.filter((m) => !m.lead).map((m) => `${m.name} (${m.role})`).join(', ');
  return t.member.lead
    ? h('span', {
      class: 'chip team-mark' + (t.team.phase === 'pause' ? ' asking' : ''),
      title: `Runs the workflow “${t.team.workflow.name}”: ${teamPlace(t.team)}.\nCollaborators: ${others}.\nThe Team panel beside the terminal shows each one’s state and answer.`,
    }, iconEl('agent'), `Team of ${t.team.members.length}`)
    : h('span', { class: 'chip team-mark', title: `${t.member.name} is the ${t.member.role.toLowerCase()} in a team (workflow “${t.team.workflow.name}”). LlamaTree hands it its steps and takes its answers back to the lead.` }, t.member.role);
}

const WF_ACCESS = {
  read: { label: 'Reads', help: 'Reads only: changes no files' },
  write: { label: 'Writes', help: 'Changes files in the folder the team shares' },
  apart: { label: 'Own worktree', help: 'Changes files in a Git worktree of its own, on a branch of its own' },
};

/**
 * Which AI takes each role of a workflow led by leadCommand, as the host decides it when the workflow starts
 * (Team.Build): a role left to "another AI" takes one that's installed, isn't the lead's and isn't taken yet.
 * Returns Map role id -> { name, missing } (missing: the AI the workflow names isn't installed here).
 */
function workflowCast(w, leadCommand, installed) {
  const lead = agentOf(leadCommand);
  const available = state.agents.filter((a) => !installed || installed.includes(a.id));
  const taken = new Set([lead?.id]);
  for (const r of w.roles) if (!r.lead && r.agent && r.agent !== 'other' && agentOf(r.agent)) taken.add(agentOf(r.agent).id);
  const picks = new Map();
  for (const r of w.roles) {
    let agent = lead;
    let missing = false;
    if (!r.lead && r.agent === 'other') {
      const pick = available.find((a) => !taken.has(a.id)) ?? available.find((a) => a.id !== lead?.id);
      if (pick) { agent = pick; taken.add(pick.id); }
    } else if (!r.lead && r.agent) {
      agent = agentOf(r.agent);
      missing = !!agent && !!installed && !installed.includes(agent.id);
    }
    picks.set(r.id, { base: agent?.name ?? (r.lead ? (leadCommand || 'AI').split(' ')[0] : r.agent), missing, lead: !!r.lead });
  }
  // Named after their agents, numbered when there are two of one, the lead first.
  const seen = new Map();
  for (const r of [...w.roles].sort((a, b) => (b.lead ? 1 : 0) - (a.lead ? 1 : 0))) {
    const p = picks.get(r.id);
    const n = (seen.get(p.base) ?? 0) + 1;
    seen.set(p.base, n);
    p.name = n === 1 ? p.base : `${p.base} ${n}`;
  }
  return picks;
}

/**
 * A workflow as a timeline: a lane for each participant, time running left to right, a column for each step. Blocks in
 * one column happen at the same time; a column waits for the one before it. A filled block changes files, an outlined
 * one only reads, a hatched one works in a worktree of its own; a band across the lanes is a pause for the person;
 * a bracket under the columns is a repeat.
 * opts: cast (Map from workflowCast, for the AIs' names), at + phase (a running team's place), and for the designer
 * select { kind, id, role } with onSelect(sel), and onAddStep / onAddRole.
 */
function workflowTimeline(w, opts = {}) {
  const steps = w.steps || [];
  const roles = w.roles || [];
  const sel = opts.select;
  const pick = (s) => (opts.onSelect ? () => opts.onSelect(s) : undefined);
  const is = (kind, id, role) => !!sel && sel.kind === kind && sel.id === id && (kind !== 'part' || sel.role === role);
  const grid = h('div', {
    class: 'wf-grid' + (opts.onSelect ? ' editable' : ''),
    style: `grid-template-columns: minmax(96px, max-content) repeat(${steps.length}, minmax(${opts.onSelect ? 92 : 64}px, 1fr))${opts.onAddStep ? ' max-content' : ''};`,
  });
  const loopOf = (i) => (w.loops || []).find((l) => steps.findIndex((s) => s.id === l.from) <= i && i <= steps.findIndex((s) => s.id === l.to));
  const stateOf = (i) => (opts.at === undefined || opts.phase === 'idle' ? '' : opts.phase === 'done' || i < opts.at ? ' past' : i === opts.at ? ' now' : '');

  // The header: time's arrow, then each step's name.
  grid.append(h('div', { class: 'wf-corner' }, 'time', h('span', { class: 'wf-arrow' }, '→')));
  steps.forEach((s, i) => grid.append(h('button', {
    class: 'wf-step' + (is('step', s.id) ? ' selected' : '') + stateOf(i), type: 'button', disabled: !opts.onSelect, onclick: pick({ kind: 'step', id: s.id }),
    title: [`Step ${i + 1}: ${s.name}`, s.skipIf === 'clean' ? 'Skipped when the last review found nothing' : s.skipIf === 'unchanged' ? 'Skipped when no file has changed' : null,
      s.kind !== 'pause' && (s.parts || []).length > 1 ? 'Its parts happen at the same time' : null].filter(Boolean).join('\n'),
  }, h('span', { class: 'wf-step-n' }, String(i + 1)), h('span', { class: 'wf-step-name' }, s.name), s.skipIf && h('span', { class: 'wf-skip', title: 'May be skipped' }, 'if needed'))));
  if (opts.onAddStep) grid.append(h('button', { class: 'wf-add', type: 'button', title: 'Add a step after the last', onclick: opts.onAddStep, style: `grid-row: 1 / span ${roles.length + 1};` }, iconEl('plus'), 'Step'));

  // A lane for each participant.
  roles.forEach((r, row) => {
    const cast = opts.cast?.get(r.id);
    grid.append(h('button', {
      class: 'wf-lane' + (is('role', r.id) ? ' selected' : '') + (cast?.missing ? ' missing' : ''), type: 'button', disabled: !opts.onSelect, onclick: pick({ kind: 'role', id: r.id }),
      title: [r.title, r.does, cast?.missing ? `${cast.base} isn’t installed on this computer` : null].filter(Boolean).join('\n'),
    }, h('span', { class: 'wf-who' }, cast?.name ?? (r.lead ? 'This session' : r.agent === 'other' ? 'Another AI' : r.agent ? (agentOf(r.agent)?.name ?? r.agent) : 'Same AI'), r.lead && h('span', { class: 'team-tag' }, 'Lead')),
      h('span', { class: 'wf-role' }, r.title)));
    steps.forEach((s, i) => {
      if (s.kind === 'pause') {
        // One band across every lane: nothing moves until the person has decided.
        if (row === 0) grid.append(h('button', {
          class: 'wf-pause' + (is('step', s.id) ? ' selected' : '') + stateOf(i), type: 'button', disabled: !opts.onSelect, onclick: pick({ kind: 'step', id: s.id }),
          style: `grid-row: 2 / span ${roles.length}; grid-column: ${i + 2};`, title: `A pause: the workflow waits for you.\n${s.ask || ''}`,
        }, h('span', {}, 'You decide')));
        return;
      }
      const part = (s.parts || []).find((p) => p.role === r.id);
      const access = WF_ACCESS[part?.access] ?? WF_ACCESS.read;
      grid.append(h('button', {
        class: 'wf-cell' + (part ? ` on ${part.access}` : '') + (is('part', s.id, r.id) ? ' selected' : '') + stateOf(i), type: 'button', disabled: !opts.onSelect,
        onclick: pick({ kind: 'part', id: s.id, role: r.id }),
        style: `grid-row: ${row + 2}; grid-column: ${i + 2};`,
        title: part ? `${s.name}: ${access.help}${part.verdict ? ', and ends with a verdict (clean, or findings)' : ''}.\n\n${part.do}` : opts.onSelect ? `Give ${r.title} a part in “${s.name}”` : null,
      }, part && h('span', { class: 'wf-block' }, part.verdict ? 'Reviews' : access.label)));
    });
  });

  // Repeats, as brackets under the columns they cover.
  const loops = (w.loops || []).map((l) => ({ l, from: steps.findIndex((s) => s.id === l.from), to: steps.findIndex((s) => s.id === l.to) })).filter((x) => x.from >= 0 && x.to >= x.from);
  if (loops.length || opts.onSelect) grid.append(h('div', { class: 'wf-corner wf-loop-label' }, loops.length ? 'repeats' : ''));
  for (const { l, from, to } of loops) grid.append(h('button', {
    class: 'wf-loop' + (is('loop', l.from) ? ' selected' : ''), type: 'button', disabled: !opts.onSelect, onclick: pick({ kind: 'loop', id: l.from }),
    style: `grid-column: ${from + 2} / ${to + 3}; grid-row: ${roles.length + 2};`,
    title: `Steps ${from + 1} to ${to + 1} repeat until the reviewers find nothing more, at most ${l.max === 1 ? 'once' : `${l.max} times`}. If the review before them was already clean, they’re skipped.`,
  }, `↺ until clean · at most ${l.max}×`));

  const legend = h('div', { class: 'wf-legend' },
    h('span', {}, h('i', { class: 'wf-key write' }), 'changes files'),
    h('span', {}, h('i', { class: 'wf-key read' }), 'reads only (a review ends in a verdict)'),
    h('span', {}, h('i', { class: 'wf-key apart' }), 'own worktree'),
    steps.some((s) => s.kind === 'pause') && h('span', {}, h('i', { class: 'wf-key pause' }), 'waits for you'),
    h('span', { class: 'wf-legend-note' }, 'Blocks in one column happen at the same time.'));
  const add = opts.onAddRole && h('button', { class: 'btn wf-add-role', type: 'button', onclick: opts.onAddRole }, iconEl('plus'), 'Add collaborator');
  return h('div', { class: 'wf-timeline' }, h('div', { class: 'wf-scroll' }, grid), add, legend);
}

/**
 * The Workflow choice in New Session and Start workflow: a drop-down of the workflows (None first, where allowed),
 * the picked one as a timeline with the AIs it would run for this lead, and the way into the designer.
 * leadCommand(): the session's command, whose AI leads; blocked(): why this session can't run a workflow, or null.
 */
function workflowPicker(leadCommand, blocked, { none = true, value = '' } = {}) {
  const NEW = '\u0000new';
  let installed = null;   // agent ids found on this computer, once the host has looked
  let chosen = value;
  const select = h('select', {});
  const why = h('div', { class: 'help' });
  const view = h('div', { class: 'wf-preview' });
  const edit = h('button', { class: 'btn', type: 'button' }, 'Edit…');
  const tools = h('div', { class: 'inline wf-tools' }, edit);
  const current = () => state.workflows.find((w) => w.id === chosen) ?? null;

  const options = () => {
    const own = state.workflows.filter((w) => !w.builtIn);
    select.replaceChildren(...[
      none && h('option', { value: '' }, 'None: one AI'),
      h('optgroup', { label: 'With LlamaTree' }, state.workflows.filter((w) => w.builtIn).map((w) => h('option', { value: w.id }, w.name))),
      own.length && h('optgroup', { label: 'Yours' }, own.map((w) => h('option', { value: w.id }, w.name))),
      h('option', { value: NEW }, 'Design a new workflow…'),
    ].filter(Boolean));
    if (chosen && !current()) chosen = none ? '' : state.workflows[0]?.id ?? '';
    select.value = chosen;
  };

  const refresh = () => {
    const stop = blocked();
    const w = current();
    select.disabled = !!stop && !w;
    why.classList.toggle('form-error', !!stop && !!w);
    edit.hidden = !w;
    edit.textContent = w?.builtIn ? 'Change a copy…' : 'Edit…';
    if (!w) {
      why.textContent = stop ?? 'A workflow adds collaborators: other AIs that review, test or work alongside this one, step by step. LlamaTree starts them, hands the work between them, and brings the results back to this session.';
      view.replaceChildren();
      return;
    }
    const cast = workflowCast(w, leadCommand(), installed);
    const gone = [...new Set([...cast.values()].filter((c) => c.missing).map((c) => c.base))];
    why.textContent = stop ?? ([w.about, gone.length ? `${gone.join(' and ')} ${gone.length === 1 ? 'isn’t' : 'aren’t'} installed on this computer, so this workflow can’t start here as it is.` : null,
      relay.paused ? 'Agents are paused in Permissions: collaborators won’t start until you resume them.' : null].filter(Boolean).join(' '));
    why.classList.toggle('form-error', !!stop || gone.length > 0);
    view.replaceChildren(workflowTimeline(w, { cast }));
  };

  const design = (from) => openWorkflowDesigner(from, { onSaved: (id) => { chosen = id; options(); refresh(); } });
  select.addEventListener('change', () => {
    if (select.value === NEW) { select.value = chosen; design(null); return; }
    chosen = select.value;
    refresh();
  });
  edit.addEventListener('click', () => design(current()));
  const follow = () => { if (!select.isConnected) { document.removeEventListener('workflows', follow); return; } options(); refresh(); };
  document.addEventListener('workflows', follow);
  request('agents.installed', {}).then((ids) => { installed = ids || []; refresh(); }).catch(() => {});
  options();
  refresh();

  return {
    el: h('div', { class: 'field wf-field' }, h('label', {}, 'Workflow'), h('div', { class: 'inline' }, comboSelect(select), tools), why, view),
    refresh,
    /** The workflow's id to start with, or null for one AI. Throws, in words for the form, when it can't start as it is. */
    value() {
      const w = current();
      if (!w) return null;
      const stop = blocked();
      if (stop) throw new Error(stop);
      const gone = [...workflowCast(w, leadCommand(), installed).values()].find((c) => c.missing);
      if (gone) throw new Error(`${gone.base} isn’t installed on this computer, so “${w.name}” can’t start here: pick another workflow, or change it.`);
      return w.id;
    },
  };
}

/** Workflow ▸ in a session's menu: start one for it, end the one it runs, or design one. */
function workflowItem(s) {
  if (s.server || machine || !agentOf(s.command)) return null;
  const led = state.teams.get(s.id);
  return {
    label: 'Workflow', kbd: led ? led.workflow.name : '',
    submenu: [
      led && { header: `${led.workflow.name}: ${teamPlace(led)}` },
      { label: led ? 'Start another workflow…' : 'Start a workflow…', action: () => showStartWorkflowDialog(s) },
      led && { label: 'End this workflow', action: () => confirmEndWorkflow(s, led) },
      '-',
      { label: 'Design a new workflow…', action: () => openWorkflowDesigner(null, { session: s }) },
    ].filter(Boolean),
  };
}

function confirmEndWorkflow(s, led) {
  openModal('End this workflow?', [
    h('div', {}, `“${s.name}” stops running “${led.workflow.name}”. Whatever its collaborators are doing is abandoned; their sessions stay, as ordinary sessions you can close.`),
  ], [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('button', { class: 'btn primary', onclick: () => { closeModal(); request('team.stop', { id: s.id }).catch((e) => toast(e.message, true)); } }, 'End workflow')]);
}

/** Start a workflow for a session that's already there: which one, and optionally the task. */
function showStartWorkflowDialog(s) {
  const led = state.teams.get(s.id);
  const picker = workflowPicker(() => s.command, () => null, { none: false, value: led?.workflow.id && state.workflows.some((w) => w.id === led.workflow.id) ? led.workflow.id : state.workflows[0]?.id ?? '' });
  const task = h('textarea', { class: 'first-prompt', spellcheck: 'false', maxlength: '6000', placeholder: 'For example: review the importer rewrite I’ve just finished here. Leave it empty to give the task in the session.' });
  const error = h('div', { class: 'form-error', hidden: true });
  const start = async () => {
    error.hidden = true;
    try {
      const workflow = picker.value();
      await request('team.start', { id: s.id, workflow, task: task.value.trim() || undefined });
      closeModal();
      expand(s.id);
    } catch (e) { error.hidden = false; error.textContent = e.message; }
  };
  openModal(`Start a workflow in “${s.name}”`, [
    led && h('div', { class: 'wf-running' },
      h('div', { class: 'help' }, `Running now: “${led.workflow.name}”, ${teamPlace(led)}. Starting another ends it.`),
      workflowTimeline(led.workflow, { cast: new Map(led.members.map((m) => [m.id, { name: m.name }])), at: led.at, phase: led.phase })),
    picker.el,
    field('Task (optional)', task, 'The session’s AI leads: it’s told about its team now, in the conversation it’s in, and reports back there. What it has changed and not committed counts as the work so far.'),
    error,
  ], [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), h('button', { class: 'btn primary', onclick: start }, 'Start workflow')]);
  $('#modalHost .modal').classList.add('wide');
}

// ---- engineering runs (a preview, off unless the profile turns it on): the person starts one in a session, whose AI
// plans it; LlamaTree starts a session for each task, combines what they made, runs the checks and has it reviewed
// (Teams/Engineering). The board is the lead's Run panel; what only the person decides is in the dialog here.

/** The runs changed (one started, a task moved, a check ended): the tiles' marks and the open dialog follow. */
function onEngineering(m) {
  state.engineering = !!m.enabled;
  state.runLimits = m.limits || state.runLimits;
  state.runs = new Map((m.runs || []).map((r) => [r.lead, r]));
  state.runsFinished = new Set(m.finished || []);
  for (const s of state.sessions) renderTileHeader(s);
  document.dispatchEvent(new CustomEvent('engineering'));
}

/** The run a session leads ({ run, lead: true }) or has a task in ({ run, role }), else null. */
function runOf(s) {
  const led = state.runs.get(s.id);
  if (led) return { run: led, lead: true };
  for (const run of state.runs.values()) {
    const w = !run.over && run.sessions.find((x) => x.session === s.id);
    if (w) return { run, lead: false, role: w.role };
  }
  return null;
}

/** The tile's mark for a run: on the lead, where it stands (a click manages it); on a worker, its role. */
function runMark(s) {
  const r = runOf(s);
  if (!r) return null;
  return r.lead
    ? h('button', {
      class: 'chip team-mark run-mark' + (r.run.needsYou || r.run.quarantined ? ' asking' : ''),
      title: r.run.quarantined ? 'Leads an engineering run that is held: LlamaTree couldn’t save it when it opened it again. Click to see why and have it tried again.'
        : `Leads an engineering run: ${r.run.place}.\n${r.run.needsYou ? 'Something is waiting for you. ' : ''}Click to manage it.`,
      onclick: (e) => { e.stopPropagation(); showRunDialog(s); },
    }, iconEl('agent'), `Run: ${r.run.quarantined ? 'held' : r.run.place}`)
    : h('span', { class: 'chip team-mark', title: `Works on a task of an engineering run as ${r.role.toLowerCase()}. LlamaTree gives it its task and records what it hands in.` }, r.role);
}

/** Engineering run ▸ in a session's menu: start one, or manage the one it leads. Not there while the preview is off. */
function runItem(s) {
  const led = state.runs.get(s.id);
  const finished = state.runsFinished?.has(s.id);
  if ((!state.engineering && !led && !finished) || s.server || machine || !agentOf(s.command)) return null;
  return {
    label: 'Engineering run', kbd: led ? led.place : 'preview',
    submenu: [
      led && { label: 'Manage this run…', action: () => showRunDialog(s) },
      (!led || led.over) && state.engineering && { label: led ? 'Start another run…' : 'Start a run…', action: () => showStartRunDialog(s) },
      finished && { label: 'Clear up after finished runs…', action: () => showRunCleanupDialog(s) },
    ].filter(Boolean),
  };
}

/**
 * What the finished runs a session led left behind: a worktree and a branch for each go at a task. Nothing goes unless
 * it's ticked here. Work in a folder that was never handed in is kept as a commit first; files Git ignores are not.
 */
function showRunCleanupDialog(s) {
  const body = h('div', { class: 'run-board' });
  const foot = h('div', { class: 'inline run-foot' });
  const picked = new Set();
  let items = null, done = [], withIgnored = false, busy = false;
  const key = (i) => i.run + '/' + i.attempt;
  const plural = (n) => (n === 1 ? '' : 's');
  const load = async (payload = {}) => {
    busy = true; render();
    try {
      const got = await request('engineering.cleanup', { id: s.id, ...payload });
      items = got.items; done = got.done || [];
      for (const k of [...picked]) if (!items.some((i) => key(i) === k && i.removable)) picked.delete(k);
    } catch (e) { toast(e.message, true); }
    busy = false; render();
  };
  function render() {
    if (items == null) { fill(body, h('div', { class: 'help' }, 'Looking at what the runs left…')); fill(foot, h('button', { class: 'btn primary', onclick: closeModal }, 'Close')); return; }
    const ignored = items.filter((i) => picked.has(key(i)) && i.ignored.length > 0);
    const allow = h('input', { type: 'checkbox' });
    allow.checked = withIgnored;
    allow.addEventListener('change', () => { withIgnored = allow.checked; render(); });
    fill(body,
      h('div', { class: 'help' }, 'Each go at a task had a worktree and a branch of its own. Results that were handed in are kept in the repository whether or not their folders stay. Tick what to remove.'),
      ...done.map((d) => h('div', { class: d.ok ? 'help' : 'form-error' }, d.message)),
      items.length === 0 && h('div', { class: 'run-section' }, 'Nothing is left to clear up.'),
      ...items.map((i) => {
        const tick = h('input', { type: 'checkbox' });
        tick.checked = picked.has(key(i));
        tick.disabled = !i.removable || busy;
        tick.addEventListener('change', () => { if (tick.checked) picked.add(key(i)); else picked.delete(key(i)); render(); });
        return h('label', { class: 'run-task run-left' },
          h('div', { class: 'run-task-head' }, tick, h('span', { class: 'run-title' }, i.task), !i.removable && h('span', { class: 'panel-badge tone-neutral' }, 'Kept')),
          h('div', { class: 'help' }, i.folder + ' · branch ' + i.branch),
          i.note && h('div', { class: 'help' }, i.note),
          i.ignored.length > 0 && h('div', { class: 'help' }, 'Holds ' + i.ignored.length + ' file' + plural(i.ignored.length) + ' or folder' + plural(i.ignored.length) + ' Git ignores, kept nowhere else: ' + i.ignored.slice(0, 5).join(', ') + (i.ignored.length > 5 ? '…' : '')));
      }),
      ignored.length > 0 && h('label', { class: 'help run-left' }, allow, ' Delete the files Git ignores in those folders too. They are kept nowhere else.'));
    const all = items.filter((i) => i.removable);
    const every = all.length > 0 && all.every((i) => picked.has(key(i)));
    fill(foot,
      all.length > 0 && h('button', { class: 'btn', disabled: busy, onclick: () => { for (const i of all) { if (every) picked.delete(key(i)); else picked.add(key(i)); } render(); } }, every ? 'Untick all' : 'Tick all'),
      h('button', {
        class: 'btn danger', disabled: busy || picked.size === 0 || (ignored.length > 0 && !withIgnored),
        onclick: () => load({ remove: items.filter((i) => picked.has(key(i))).map((i) => ({ run: i.run, attempt: i.attempt })), ignored: withIgnored }),
      }, picked.size ? 'Remove ' + picked.size : 'Remove'),
      h('button', { class: 'btn primary', onclick: closeModal }, 'Close'));
  }
  openModal('Clear up after runs in “' + s.name + '”', body, foot);
  $('#modalHost .modal').classList.add('wide');
  load();
}

/** A count of tokens in a few characters: 950, 12.4k, 3.2M. */
function tokenCount(n) {
  return n >= 1e6 ? (n / 1e6).toFixed(1) + 'M' : n >= 1e4 ? (n / 1e3).toFixed(0) + 'k' : n >= 1e3 ? (n / 1e3).toFixed(1) + 'k' : String(n);
}

/** A run in numbers, as one line: how long, how much was done twice, and how often the person stepped in. */
function runNumbers(run) {
  const n = run.summary;
  const s = (count, one, many) => count + ' ' + (count === 1 ? one : many);
  return [
    n.minutes != null && (run.over ? 'Took ' : 'Running for ') + n.minutes + ' min',
    n.workerMinutes + ' min of agents at work in ' + s(n.sessions, 'session', 'sessions') + (n.attempts != null && n.attempts !== n.sessions ? ' (' + s(n.attempts, 'go', 'goes') + ' at tasks)' : ''),
    n.tasksDone + ' of ' + s(n.tasks, 'task', 'tasks') + ' done',
    n.givenOutAgain > 0 && s(n.givenOutAgain, 'task', 'tasks') + ' given out again',
    n.mendings > 0 && 'mended ' + s(n.mendings, 'time', 'times'),
    n.planChanges > 0 && 'plan changed ' + s(n.planChanges, 'time', 'times'),
    'checks run ' + s(n.checkRuns, 'time', 'times') + runCheckGoes(n),
    s(n.yourDecisions, 'decision', 'decisions') + ' by you',
    runWaits(n),
    n.tokens && tokenCount(n.tokens.total) + ' tokens' + (n.tokens.cached > 0 ? ' (' + tokenCount(n.tokens.cached) + ' read from cache)' : '') + (n.tokens.estimatedMore > 0 ? ', perhaps ' + tokenCount(n.tokens.estimatedMore) + ' more' : '')
      + (n.tokens.notCounted > 0 ? ', ' + s(n.tokens.notCounted, 'session', 'sessions') + ' not counted (unknown)' : ''),
    !n.tokens && 'tokens used: unknown',
  ].filter(Boolean).join(' · ') + '.';
}

/** The goes at the checks that no result rests on, each kind by what it was for: " (and 2 on the starting commit, 1 with a file broken)". */
function runCheckGoes(n) {
  const c = n.checks;
  if (!c) return '';
  const others = [[c.baseline, 'on the starting commit'], [c.comparison, 'to compare a failure with'], [c.probe, 'with a file broken on purpose'], [c.diagnostic, 'again on the same tree'], [c.target, 'on your branch as it stood']]
    .filter(([count]) => count > 0).map(([count, what]) => count + ' ' + what);
  return others.length ? ' (and ' + others.join(', ') + ')' : '';
}

/** What the run waited for, in minutes; "unknown" where it didn't keep that, never none. */
function runWaits(n) {
  const w = n.waits;
  if (!w) return '';
  const min = v => (typeof v === 'number' ? v + ' min' : 'unknown');
  const parts = [
    (w.forYourAnswers > 0 || w.forYourDecision === 'unknown' || w.forYourDecision > 0) && 'waited for you: ' + min(w.forYourAnswers) + ' on questions, ' + min(w.forYourDecision) + ' on decisions',
    (w.forSomethingShared === 'unknown' || w.forSomethingShared > 0) && 'checks waited ' + min(w.forSomethingShared) + ' for something shared',
  ].filter(Boolean);
  return parts.join(' · ');
}

/**
 * Start a run in a session: the goal, who writes and who reviews, how many work at once, what binds everyone
 * (constraints), and the checks LlamaTree verifies the result with. Each check is a row of its own, known by an id
 * that has nothing to do with what its command says or where it stands (EngineeringChecks), so two rows with the same
 * command are two checks with their own settings; the host is asked how it would take each (engineering.checks).
 * A limit is sent as it was typed or not at all: one that isn't a whole number in its range is said under its field
 * and Start is off until it is put right (the host refuses the same). Start is also off from the moment it is pressed
 * until the host has answered, whatever is redrawn meanwhile.
 */
function showStartRunDialog(s) {
  const EC = EngineeringChecks;
  const lim = () => state.runLimits ?? {};
  const own = agentOf(s.command);
  const goal = h('textarea', { class: 'first-prompt', spellcheck: 'false', maxlength: String(lim().goal ?? 6000), placeholder: 'What the run is to get done, and what it must not touch.' });
  const writer = h('select', {});
  const writers = h('select', { title: 'The writer pool: how many sessions may write, each on a task of its own in a worktree of its own' },
    Array.from({ length: lim().writers ?? 3 }, (_, i) => h('option', { value: String(i + 1) }, i === 0 ? 'one session' : `up to ${i + 1} sessions`)));
  const atOnce = h('input', { type: 'number', min: '1', max: String(lim().atOnce ?? 4), value: String(EC.defaults.atOnce), style: 'width:70px', title: 'How many of this run’s sessions may have a task at the same time. Reviewers count towards it while they review.' });
  const taskMinutes = h('input', { type: 'number', min: String(lim().taskMinutesMin ?? 5), max: String(lim().taskMinutesMax ?? 240), value: String(EC.defaults.taskMinutes), style: 'width:80px', title: 'How long a worker may take over one task, not counting the time it waits for you. One that runs over is stopped, and its task is yours to give out again.' });
  const reviewer = h('select', {});
  const reviewer2 = h('select', {});
  const constraints = h('textarea', { class: 'first-prompt run-checks', spellcheck: 'false', placeholder: 'Leave the public API as it is.\nNo new packages.' });
  const constraintNote = h('div', { class: 'help' });
  const numbers = h('div', { class: 'run-numbers' });
  const minutes = h('input', { type: 'number', min: '1', max: '120', value: String(EC.defaults.checkMinutes), style: 'width:80px' });
  // Under each limit: what is wrong with what was typed, or that it was left empty and which number is used then.
  const limitNotes = { writers: h('div', { class: 'help', hidden: true }), atOnce: h('div', { class: 'help', hidden: true }), taskMinutes: h('div', { class: 'help', hidden: true }), checkMinutes: h('div', { class: 'help', hidden: true }) };
  // How the writers work: three choices, a line each, Auto picked. It bounds how many write at once and nothing else.
  const modeName = 'run-mode-' + Math.random().toString(36).slice(2, 8);
  const modeChoices = EC.modes.map((m) => ({ id: m.id, input: h('input', { type: 'radio', name: modeName, value: m.id, checked: m.id === EC.defaultMode }), line: m }));
  const pickedMode = () => EC.modeState(modeChoices.find((m) => m.input.checked)?.id).mode;
  const modeNote = h('div', { class: 'help', hidden: true });
  // An optional budget: empty is none. What reaching it does is said beside the boxes as soon as one is filled.
  const tokenBudget = h('input', { type: 'text', inputmode: 'numeric', placeholder: 'None', style: 'width:140px', title: 'Tokens the run may use, as counted from the agents’ own transcripts. Empty: no token budget.' });
  const budgetMinutes = h('input', { type: 'text', inputmode: 'numeric', placeholder: 'None', style: 'width:80px', title: 'Minutes by the clock the run may take from when it begins, the time it waits for you included. Empty: no time budget.' });
  const budgetNote = h('div', { class: 'help', hidden: true });
  let starting = false;         // from Start being pressed until the host refuses: nothing redrawn meanwhile turns Start back on
  const choose = h('input', { type: 'checkbox' });
  // Keeps the run's reviews independent of the lead and the writers. Off while nobody reviews; its state and words are EC.independentState's.
  const independent = h('input', { type: 'checkbox' });
  const independentLabel = h('label', { class: 'help run-left' }, independent, ' ' + EC.independentState('', false).label);
  const showIndependent = () => {
    const state = EC.independentState(reviewer.value, independent.checked);
    independent.disabled = state.disabled;
    independent.checked = state.checked;
    independentLabel.title = state.title;
  };
  reviewer.addEventListener('change', showIndependent);
  const shared = h('input', { type: 'text', spellcheck: 'false', maxlength: '300', placeholder: 'for example: test database, port 5432' });
  // Optional: examples of your own that the result is held to besides its own tests. Kept by LlamaTree outside the repository.
  const exampleKind = h('select', { title: 'A bug fix: the examples must fail on the commit the run starts from and hold on the result. A refactor: they must hold on both. A new feature: they must hold on the result.' },
    h('option', { value: 'bug-fix' }, 'a bug fix'), h('option', { value: 'refactor' }, 'a refactor'), h('option', { value: 'feature' }, 'a new feature'));
  const workflows = EngineeringWorkflows.mount(h, request, state.engineering, s);
  const exampleCommand = h('input', { type: 'text', spellcheck: 'false', maxlength: '1000', placeholder: 'for example: node {evaluator}/accept.js {checkout}' });
  const exampleFiles = h('textarea', { class: 'first-prompt run-checks', spellcheck: 'false', placeholder: 'accept.js' });
  const examples = h('textarea', { class: 'first-prompt run-checks', spellcheck: 'false', placeholder: 'adjacent: a booking that ends when another starts is allowed' });
  const error = h('div', { class: 'form-error', hidden: true });
  const go = h('button', { class: 'btn primary' }, 'Start run');
  const rowsEl = h('div', { class: 'run-check-rows' });
  let rows = [EC.newRow('')];   // each check, by its own id
  let found = new Map();        // what the host said of each, by that id
  const asked = EC.requests();  // which of the host's answers is still wanted
  let later = 0;

  const describe = async () => {
    const mine = asked.sent();
    const sent = EC.sentRows(rows);
    if (sent.length === 0) { found = new Map(); renderRows(); return; }
    let got;
    try { got = await request('engineering.checks', { checkSteps: sent }); } catch { return; }
    // An answer to an older request than the latest, or to rows that were typed in since it was sent, is dropped: a newer one is on its way.
    if (!asked.current(mine)) return;
    found = EC.described(got, rows);
    renderRows();
  };
  const soon = () => { clearTimeout(later); later = setTimeout(describe, 300); };
  // A choice redraws at once; typing doesn't (the box being typed in stays as it is) and asks the host a moment later.
  const change = (id, patch, typing) => { rows = EC.edit(rows, id, patch); asked.edited(); if (typing) soon(); else { renderRows(); describe(); } };
  const replace = (next) => { rows = next; asked.edited(); renderRows(); describe(); };
  // A suggestion is taken only for the command it was made for: one still on show for what the row said before is asked for again, and nothing typed since is overwritten.
  const take = (id, c) => {
    if (!EC.described([c], rows).has(id)) { describe(); return; }
    replace(rows.map((r) => (r.id === id ? EC.takeSuggestion(r, c.suggest) : r)));
  };
  // "Split build and test": the row becomes two, only for the command it was offered for, and only while there is room for one more.
  const split = (id, c, lines) => {
    if (!EC.described([c], rows).has(id)) { describe(); return; }
    if (rows.length >= (lim().checks ?? 8)) { toast(`A run can have up to ${lim().checks ?? 8} checks: remove one first.`, true); return; }
    replace(EC.splitRow(rows, id, lines));
  };
  // What kind of repository this is and the checks suggested for it, from the names of its files: shown above the rows,
  // and put in only when asked for and only while nothing was typed. With it, the access every check's commands have.
  const profileEl = h('div', { class: 'run-profile' });
  let profile = null;
  const renderProfile = () => fill(profileEl, !profile ? [] : [
    h('div', { class: 'help' }, profile.text),
    ...(profile.kinds ?? []).map((k) => h('div', { class: 'run-suggest' },
      h('div', { class: 'help' }, `${k.name}: `, ...k.checks.flatMap((c, i) => [i > 0 ? ' then ' : '', h('code', { title: c.why }, c.line)])),
      ...(k.notes ?? []).map((n) => h('div', { class: 'help' }, n)),
      h('div', { class: 'inline run-actions' }, h('button', { class: 'btn', disabled: !EC.untouched(rows),
        title: EC.untouched(rows) ? 'Puts these in as the checks. You can change every one of them before starting.' : 'Suggestions are put in only while no check has been typed: they never replace what you wrote.',
        onclick: () => { if (EC.untouched(rows)) replace(EC.rowsFromProfile(k.checks)); } }, 'Use these checks')))),
    h('div', { class: 'help' }, profile.access)]);
  request('engineering.profile', { id: s.id }).then((p) => { profile = p; renderProfile(); }).catch(() => { /* nothing is suggested; the checks are typed as before */ });

  // The redraw that goes round a box being typed in: the box stays in the page where it is, with the cursor and whatever
  // is being composed in it (an input method's text is lost when its box is taken out), and everything about it is
  // drawn anew: the rest of its row, what the host says of it, and the other rows. False when the new drawing has no
  // place for the box: everything is then redrawn.
  const around = (box, next) => {
    const [oldLine, oldRow] = [box.parentNode, box.parentNode?.parentNode];
    const newRow = next.find((n) => n.dataset?.check === box.dataset.row);
    const twin = newRow?.querySelector(`[data-row="${box.dataset.row}"][data-field="${box.dataset.field}"]`);
    const newLine = twin?.parentNode;
    if (!twin || newLine.parentNode !== newRow || oldRow?.parentNode !== rowsEl || oldRow.dataset.check !== box.dataset.row) return false;
    EC.fillAround(oldLine, Array.from(newLine.childNodes), box, twin);
    EC.fillAround(oldRow, Array.from(newRow.childNodes), oldLine, newLine);
    oldRow.className = newRow.className;
    return EC.fillAround(rowsEl, next, oldRow, newRow);
  };

  function renderRows() {
    // Redrawn under the person's fingers when the host answers. A box they are typing in is not replaced (see around);
    // a list they are choosing from is, and is given back the focus.
    const at = document.activeElement;
    const kept = at && rowsEl.contains(at) && at.dataset.row ? { row: at.dataset.row, field: at.dataset.field, start: at.selectionStart, end: at.selectionEnd } : null;
    const most = lim().checks ?? 8;
    // What the host said of a row is shown only while the row still reads as it did then.
    const said = EC.described([...found.values()], rows);
    const next = [...rows.map((row, i) => {
      const c = said.get(row.id);
      const has = row.line.trim().length > 0;
      const choice = row.kind || (!c ? '' : c.tests ? 'tests' : c.needsPurpose ? '' : 'command');
      const line = h('input', {
        type: 'text', spellcheck: 'false', maxlength: '2000', value: row.line, placeholder: i === 0 ? 'dotnet test' : 'another command', 'data-row': row.id, 'data-field': 'line',
        title: 'One command, run as written in a clean copy of the result: not by a shell, and not by an AI',
        oninput: (e) => change(row.id, { line: e.target.value }, true),
      });
      const kind = has && h('select', { title: 'What this check is', 'data-row': row.id, 'data-field': 'kind', onchange: (e) => change(row.id, { kind: e.target.value }) },
        choice === '' && h('option', { value: '', selected: true }, 'Choose what it is…'),
        h('option', { value: 'command', selected: choice === 'command' }, 'Command: passes when it ends well'),
        h('option', { value: 'tests', selected: choice === 'tests' }, 'Required tests: must be seen to run them'));
      const how = has && choice === 'tests' && h('select', { title: 'How LlamaTree knows which tests ran', 'data-row': row.id, 'data-field': 'counted', onchange: (e) => change(row.id, { kind: 'tests', counted: e.target.value }) },
        c?.reads && h('option', { value: '', selected: !row.counted }, 'As this runner prints it (a number)'),
        !c?.reads && !row.counted && h('option', { value: '', selected: true }, 'Choose how they are known…'),
        h('option', { value: 'trx', selected: row.counted === 'trx' }, 'A TRX report it writes (names)'),
        h('option', { value: 'junit', selected: row.counted === 'junit' }, 'A JUnit XML report it writes (names)'),
        h('option', { value: 'names', selected: row.counted === 'names' }, 'Names it prints (a pattern)'),
        h('option', { value: 'count', selected: row.counted === 'count' }, 'A number it prints (a pattern)'));
      const value = has && choice === 'tests' && row.counted && h('input', {
        type: 'text', spellcheck: 'false', maxlength: '300', value: row.values[row.counted] ?? '', 'data-row': row.id, 'data-field': 'value',
        placeholder: row.counted === 'trx' ? 'TestResults/*.trx' : row.counted === 'junit' ? 'reports/junit.xml' : row.counted === 'names' ? '^ok \\d+ - (.+)$' : '(\\d+) passed',
        title: row.counted === 'trx' || row.counted === 'junit' ? 'Where the command writes its report, from the top of the repository. * stands for part of a file’s name.' : 'A pattern for what the command prints. The part in brackets is ' + (row.counted === 'names' ? 'a test’s name: each match is one test.' : 'how many tests ran.'),
        oninput: (e) => change(row.id, { value: e.target.value }, true),
      });
      const least = has && choice === 'tests' && h('input', { type: 'number', min: '1', max: '1000000', value: String(row.min), style: 'width:80px', title: 'The fewest tests it must be seen to run', 'data-row': row.id, 'data-field': 'min',
        oninput: (e) => change(row.id, { min: e.target.value === '' ? 1 : Number(e.target.value) }, true) });
      return h('div', { class: 'run-check-row' + (c?.error ? ' warn' : ''), 'data-check': row.id },
        h('div', { class: 'inline' }, line,
          h('button', { class: 'btn', title: 'Move this check up. What is set for it goes with it.', disabled: i === 0, onclick: () => replace(EC.move(rows, row.id, -1)) }, '↑'),
          h('button', { class: 'btn', title: 'Move this check down. What is set for it goes with it.', disabled: i === rows.length - 1, onclick: () => replace(EC.move(rows, row.id, 1)) }, '↓'),
          h('button', { class: 'btn', title: 'Remove this check', disabled: rows.length === 1 && !has, onclick: () => replace(rows.length === 1 ? [EC.newRow('')] : EC.remove(rows, row.id)) }, 'Remove')),
        has && h('div', { class: 'inline' }, kind, how, value, least && h('span', { class: 'help' }, 'at least'), least, least && h('span', { class: 'help' }, 'tests')),
        // Looks like a way of running tests and can't be read: which it is is the person's to say, and either answer is one click.
        has && c?.needsPurpose && h('div', { class: 'inline run-actions' },
          h('span', { class: 'form-error' }, 'This looks like it runs tests, and LlamaTree can’t read from it whether any ran. Which is it?'),
          h('button', { class: 'btn', title: 'It passes when it ends well. It is never taken to have run a test.', onclick: () => change(row.id, { kind: 'command' }) }, 'A command'),
          h('button', { class: 'btn', title: 'It must be seen to run tests: you then say how they are known, a report it writes or a pattern for what it prints.', onclick: () => change(row.id, { kind: 'tests' }) }, 'Required tests')),
        has && c && !(c.needsPurpose && !row.kind) && h('div', { class: c.error ? 'form-error' : 'help' }, c.error ?? c.text),
        // What was set for it doesn't fit together: it is shown, with the way to clear it, and never left out without a word.
        has && c?.conflict && h('div', { class: 'inline run-actions' },
          h('button', { class: 'btn', title: 'Clears how its tests are known, where its report is and the fewest it must run. Its command and what it is stay.', onclick: () => replace(rows.map((r) => (r.id === row.id ? EC.clearSettings(r) : r))) }, 'Clear what doesn’t fit'),
          row.kind !== 'tests' && h('button', { class: 'btn', onclick: () => change(row.id, { kind: 'tests' }) }, 'Make it Required tests')),
        // The command exactly as it would be started, in its parts, and where its program is found here.
        has && c?.executable && h('div', { class: 'help' }, 'Would run: ', h('code', {}, [c.executable, ...(c.arguments ?? [])].map((p) => (p === '' || /\s/.test(p) ? `"${p}"` : p)).join(' ')), c.foundAt ? ` (${c.foundAt})` : ''),
        // Everything that would stand in the way of a result from this check, each with why and the one thing to do about it.
        // What is wrong with the row itself is said above, with its own buttons.
        has && (c?.blocks ?? []).filter((b) => ['generate-report', 'split-build-test', 'install-tool'].includes(b.action?.id)).map((b) => h('div', { class: 'run-suggest' },
          h('div', { class: b.stops ? 'form-error' : 'help' }, b.reason),
          b.action.id === 'generate-report' && b.action.suggest.add.length > 0 && h('div', { class: 'help' }, 'It would read: ', h('code', {}, b.action.suggest.line)),
          b.action.id === 'split-build-test' && h('div', { class: 'help' }, 'It would become two checks: ', h('code', {}, b.action.lines[0]), ' then ', h('code', {}, b.action.lines[1])),
          b.action.id === 'install-tool' ? h('div', { class: 'help' }, b.action.label + '.')
            : h('div', { class: 'inline run-actions' }, h('button', { class: 'btn', title: 'Nothing about the command changes unless this is pressed.',
              onclick: () => (b.action.id === 'generate-report' ? take(row.id, c) : split(row.id, c, b.action.lines)) }, b.action.label)))),
        // A preview: nothing about the command changes unless this is pressed. (Shown this way only by a host that sends no blocks.)
        has && c?.suggest && !(c.blocks ?? []).some((b) => b.action?.id === 'generate-report') && h('div', { class: 'run-suggest' },
          h('div', { class: 'help' }, c.suggest.text),
          c.suggest.add.length > 0 && h('div', { class: 'help' }, 'It would read: ', h('code', {}, c.suggest.line)),
          h('div', { class: 'inline run-actions' }, h('button', { class: 'btn', onclick: () => take(row.id, c) }, c.suggest.add.length > 0 ? 'Add these and read the report' : 'Read that report'))));
    }),
    h('div', { class: 'inline run-actions' },
      h('button', { class: 'btn', disabled: rows.length >= most, onclick: () => { const row = EC.newRow(''); rows = [...rows, row]; renderRows(); rowsEl.querySelector(`[data-row="${row.id}"][data-field="line"]`)?.focus(); } }, 'Add a check'),
      h('span', { class: 'help' }, `${EC.sentRows(rows).length} of up to ${most} checks.`))];
    renderProfile();
    if (kept && at.tagName === 'INPUT' && around(at, next)) return;
    fill(rowsEl, next);
    if (kept) {
      const el = rowsEl.querySelector(`[data-row="${kept.row}"][data-field="${kept.field}"]`);
      if (el) { el.focus(); try { el.setSelectionRange(kept.start, kept.end); } catch { /* a number box has no selection */ } }
    }
  }

  // The two limits on constraints, said before they are passed: the host refuses the run rather than leave one out or cut one.
  const limits = () => {
    const state_ = EC.constraintState(constraints.value, lim());
    constraintNote.className = state_.over ? 'form-error' : 'help';
    constraintNote.textContent = state_.text + (state_.over ? '' : ' Each binds the lead and every worker.');
    // Each limit as typed: a problem is said under its field, and so is the number used for one left empty.
    const set = typedLimits();
    for (const [name, note] of Object.entries(limitNotes)) {
      note.className = set.problems[name] ? 'form-error' : 'help';
      note.textContent = set.problems[name] ?? set.notes[name] ?? '';
      note.hidden = !note.textContent;
    }
    // The numbers shown are worked out from the same reading of the boxes as the message that is sent.
    const picked = EC.modeState(pickedMode());
    atOnce.disabled = picked.atOnceDisabled;
    modeNote.textContent = picked.note;
    modeNote.hidden = !picked.note;
    const budget = EC.budgetState(tokenBudget.value, budgetMinutes.value);
    const budgetProblem = budget.problems.tokens ?? budget.problems.minutes;
    budgetNote.className = budgetProblem ? 'form-error' : 'help';
    budgetNote.textContent = budgetProblem ?? budget.notes.join(' ');
    budgetNote.hidden = !budgetNote.textContent;
    const at = EC.concurrency(writers.value, atOnce.value, lim(), picked.mode);
    fill(numbers, at.lines.map((l) => h('div', { class: 'help' }, l)), at.notes.map((n) => h('div', { class: 'help run-note' }, n)));
    const can = EC.startState({ limits: set, constraints: state_, starting });
    go.disabled = can.disabled || !budget.ok;
    go.title = can.title;
  };
  const typedLimits = () => EC.limitsState(
    { writers: writers.value, atOnce: atOnce.value, taskMinutes: taskMinutes.value, checkMinutes: minutes.value }, lim(),
    { atOnce: atOnce.validity?.badInput, taskMinutes: taskMinutes.validity?.badInput, checkMinutes: minutes.validity?.badInput });
  constraints.addEventListener('input', limits);
  writers.addEventListener('change', limits);
  for (const m of modeChoices) m.input.addEventListener('change', limits);
  atOnce.addEventListener('input', limits);
  tokenBudget.addEventListener('input', limits);
  budgetMinutes.addEventListener('input', limits);
  taskMinutes.addEventListener('input', limits);
  minutes.addEventListener('input', limits);
  const onLimits = () => limits();   // another run took or let go of a session, or the limits arrived
  document.addEventListener('engineering', onLimits);

  const agents = (installed) => {
    const have = state.agents.filter((a) => !installed || installed.includes(a.id));
    fill(writer, have.map((a) => h('option', { value: a.id, selected: a.id === own?.id }, a.name)));
    const other = have.find((a) => a.id !== (writer.value || own?.id)) ?? have[0];
    fill(reviewer, h('option', { value: '' }, 'Nobody: no review'), have.map((a) => h('option', { value: a.id, selected: a.id === other?.id }, a.name)));
    fill(reviewer2, h('option', { value: '' }, 'Nobody: one review'), have.map((a) => h('option', { value: a.id }, a.name)));
    showIndependent();
  };
  agents(null);
  request('agents.installed', {}).then((ids) => agents(ids || [])).catch(() => {});
  go.addEventListener('click', async () => {
    // One start at a time: a second press while the first is on its way does nothing, and the button stays off until the host has answered.
    const set = typedLimits();
    if (starting || !set.ok) { limits(); return; }
    error.hidden = true;
    starting = true;
    limits();
    try {
      // The message is built where it can be tested without a window, and read by the host's EngineeringBoard.Start.
      // Its limits are the numbers the dialog is showing (set.values), each as typed or the one default for a box left empty.
      const done = await request('engineering.start', { appApproval: workflows?.approval(), ...EC.startMessage({
        session: s.id, goal: goal.value, writer: writer.value, ...set.values, mode: pickedMode(), tokenBudget: tokenBudget.value, budgetMinutes: budgetMinutes.value,
        reviewer: reviewer.value, reviewer2: reviewer2.value, constraints: constraints.value, rows, shared: shared.value, workersChoose: choose.checked, independentReview: independent.checked,
        acceptance: { kind: exampleKind.value, command: exampleCommand.value, files: exampleFiles.value, examples: examples.value },
      }) });
      closeModal();
      expand(s.id);
      if (workflows?.link()) showRunDialog(s, workflows.link());
      if (done?.leftOut?.length) toast(`${done.leftOut.length} file(s) with changes not committed are left out: the run starts from the last commit.`, false, 9000);
    } catch (e) { starting = false; error.hidden = false; error.textContent = e.message; limits(); }
  });
  openModal(`Start an engineering run in “${s.name}”`, [
    h('div', { class: 'help' }, `A preview. “${s.name}” leads: its AI plans the work as tasks and changes no files itself. LlamaTree starts a session for each task in a Git worktree of its own, combines what they made, runs your checks on the result and has it reviewed. Nothing lands on a branch of yours until you take it.`),
    field('Goal', goal),
    field('Who writes', h('div', { class: 'inline' }, writer, writers)),
    limitNotes.writers,
    field('How the writers work', h('div', {}, modeChoices.map((m) => h('label', { class: 'help run-left', style: 'display:block' }, m.input, ' ', h('b', {}, m.line.name), ': ', m.line.line))), 'This bounds how many write at once, and nothing else: the checks, the reviews and what the result is called are the same in all three.'),
    field('At once in this run', h('div', { class: 'inline' }, atOnce, h('span', { class: 'help' }, 'sessions with a task at the same time')), 'A cap on this run, whatever the writer pool is: the lower of the two is how many writers work at once.'),
    limitNotes.atOnce,
    modeNote,
    numbers,
    field('Minutes a task may take', taskMinutes),
    limitNotes.taskMinutes,
    field('Budget', h('div', { class: 'inline' }, tokenBudget, h('span', { class: 'help' }, 'tokens'), budgetMinutes, h('span', { class: 'help' }, 'minutes')), 'Optional. Leave both empty for no budget.'),
    budgetNote,
    field('Who reviews', reviewer, 'Reads the combined result and changes no files. What it finds is yours to decide on. With nobody reviewing, a result whose checks pass is shown as “Checks passed. No review requested”, and never as verified.'),
    field('Who reviews as well', reviewer2, 'Optional: a second review of the same result, made without seeing the first. The two reviewers can’t message each other until both are in.'),
    independentLabel,
    field('Constraints', constraints, 'Optional. What the run must keep to, a line each: the lead and every worker are given all of them.'),
    constraintNote,
    field('Checks', h('div', {}, profileEl, rowsEl), 'Each is one command, run by LlamaTree in a clean copy of the result, not by a shell and not by an AI. The run is verified only when they all pass. Say for each whether it is there to run tests: one that is must be seen to run them, all those it ran before. The same command can be two checks, each with its own settings.'),
    field('Minutes each check may take', minutes),
    limitNotes.checkMinutes,
    field('What the checks can’t share', shared, 'Optional. If two goes at these checks at once would get in each other’s way (one database, one port), name each such thing, with commas between. A go waits its turn for each, whichever run it is for. Leave empty and goes may overlap.'),
    h('div', { class: 'help' }, 'Examples of your own (optional). The result is held to them besides its own tests: LlamaTree keeps them and the program that judges them in its own folder, outside the repository and every worktree, and runs that program itself on the commit the run starts from and on each result. Leave the three boxes empty for a run without them.'),
    workflows?.node,
    field('The examples are for', exampleKind),
    field('Command that judges them', exampleCommand, 'One command, run by LlamaTree in a clean copy. {checkout} stands for the folder of the commit being judged, {evaluator} for the folder the kept files are in, {report} for a file LlamaTree makes room for each time. The command writes “llamatree-examples 1” to that file, then a line for each example: “held NAME” or “failed NAME”. The examples are shown to hold only when every one of them is reported as held; a command that only ends well shows nothing of them.'),
    field('Files to keep with them', exampleFiles, 'A line each, from this session’s folder or by full path: the program that judges, and anything it reads. They are copied as they are now.'),
    field('Examples', examples, 'A line each: the name the command reports the example by, a colon, and what is expected.'),
    h('label', { class: 'help run-left', title: 'A writer that has handed a task in keeps its session. With this ticked, it is told when another task is ready and takes it itself; one nobody takes in ten minutes is given out as usual.' }, choose, ' Writers take their next task themselves'),
    h('div', { class: 'help' }, 'Other limits: up to 12 tasks (time waiting for you is not counted against a task), two tries at mending a result that fails, and three changes of plan.'),
    error,
  ], [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), go]);
  $('#modalHost .modal').classList.add('wide');
  onModalClose = () => document.removeEventListener('engineering', onLimits);
  renderRows();
  limits();
  setTimeout(() => goal.focus(), 30);
}

const RUN_TASK = {
  pending: ['Waiting', 'neutral'], ready: ['Waiting', 'neutral'], reserved: ['Starting', 'info'], running: ['Working', 'info'], submitted: ['Handed in', 'info'],
  blocked: ['Needs your answer', 'warning'], accepted: ['Done', 'success'], failed: ['Failed', 'danger'], interrupted: ['Interrupted', 'danger'], cancelled: ['Stopped', 'neutral'],
};
const RUN_KIND = { implementation: 'Task', integration: 'Combine', verification: 'Checks', review: 'Review', fix: 'Mend' };

/** A run's dialog: what's waiting for the person (questions, failures, findings), each task, what the checks came to, and pausing or stopping it. */
function showRunDialog(s, initialUrl = '') {
  let project;
  const body = h('div', { class: 'run-board' });
  const foot = h('div', { class: 'inline run-foot' });
  const drafts = new Map();   // what's typed and not sent, kept across redraws
  let accepting = null;       // what the "accept as it is" reason being written is for: a task as it is shown (shownAs)
  let output = null;          // { title, text, next, artifact, what, state, note }: what a check printed, when shown
  let stale = false;
  // Whether the host has looked at the branch for this dialog: 'looking' until it answers, then 'seen', or why it couldn't.
  // No command is drawn before that: what the page held when the dialog opened was for the branch as it was last seen.
  let target = null;
  const look = (runId) => {
    target = 'looking';
    request('engineering.target', { run: runId }).then(() => { target = 'seen'; }, (e) => { target = { failed: e.message }; }).then(() => render());
  };

  // Each decision is sent for the run that was on show when its button was drawn, by that run's id: never for whichever
  // run the session has by the time the button is pressed or a question about it is confirmed. A run that finished
  // meanwhile refuses it, and says so.
  const decide = (runId, payload) => request('engineering.decide', { run: runId, ...payload }).catch((e) => toast(e.message, true));
  const box = (key, placeholder, max) => {
    const t = h('textarea', { class: 'first-prompt run-box', spellcheck: 'false', maxlength: String(max), placeholder });
    t.value = drafts.get(key) ?? '';
    t.addEventListener('input', () => drafts.set(key, t.value));
    t.addEventListener('blur', () => { if (stale) setTimeout(render, 0); });
    return t;
  };
  const badge = (text, tone_) => h('span', { class: `panel-badge tone-${tone(tone_)}` }, text);
  // A run at its budget: the whole run's budget as it is to be (held against everything counted since the run began, not
  // only what is used from now), typed here, and the one button that carries the run on. What
  // is typed is kept for the stop it was typed for, and is sent bound to that stop: one raised or reached again since refuses it.
  const raiseBudgetRow = (run) => {
    const key = (which) => `budget:${run.budget.stop.id}:${which}`;
    const input = (which, now, width, label) => {
      const i = h('input', { type: 'text', inputmode: 'numeric', placeholder: 'None', style: `width:${width}px`, 'aria-label': label, title: label });
      i.value = drafts.get(key(which)) ?? (now ?? '');
      i.addEventListener('input', () => drafts.set(key(which), i.value));
      return i;
    };
    const tokens = input('tokens', run.budget.tokens, 140, EngineeringChecks.raiseBudgetLabels.tokens);
    const minutes = input('minutes', run.budget.minutes, 80, EngineeringChecks.raiseBudgetLabels.minutes);
    return h('div', { class: 'inline run-actions' }, tokens, h('span', { class: 'help' }, 'tokens'), minutes, h('span', { class: 'help' }, 'minutes'),
      h('button', { class: 'btn primary', title: 'Sets the budget to these numbers and gives work out again. They must be more than what is used. What was stopped is ready to be taken again; what was kept of it stays kept.',
        onclick: () => {
          const raise = EngineeringChecks.raiseBudgetMessage(run.budget, tokens.value, minutes.value);
          if (raise.problem) toast(raise.problem, true);
          else decide(run.runId, raise.message);
        } }, 'Raise the budget and carry on'));
  };
  // A task as it is shown now: its id is the same from one failure to the next (the checks of each candidate, each go at
  // them), so what is typed for one is kept under what it was shown as, and is neither shown nor sent for the next.
  const shownAs = (t) => t.seen?.key ?? t.id;
  const short = (commit) => (commit ? commit.slice(0, 12) : 'no commit');
  const shownWhat = (t) => t.kind === 'review' ? `this review of ${short(t.seen?.candidate)}` : `these checks on ${short(t.seen?.candidate)}`;
  const showOutput = async (e, more) => {
    try {
      const run = state.runs.get(s.id);
      // Read by its own reference, as a log of this run and nothing else. One that is gone comes back saying so, with
      // no text; one that was cut short when it was kept says that. Neither is ever made up from another go's output.
      const got = await request('engineering.read', { run: run.runId, artifact: e.output, cursor: more ? output.next : 0 });
      output = { title: `${e.checks}: ${e.note || e.outcome}`, artifact: e, text: (more ? output.text : '') + got.text, next: got.next, what: got.what, state: got.state, note: got.note };
      render();
    } catch (err) { toast(err.message, true); }
  };

  function render() {
    stale = false;
    const run = state.runs.get(s.id);
    if (!run) { fill(body, h('div', { class: 'help' }, 'This run was stopped.')); fill(foot, h('button', { class: 'btn primary', onclick: closeModal }, 'Close')); return; }
    const act = (payload) => decide(run.runId, payload);   // for the run drawn here
    // About to be acted on: the first time there is something to take, the branch is looked at, and the command for it is
    // drawn only once that has come back (it draws this again). A command checked for the branch as it was is then offered only if it is still there.
    if (run.take && target === null) look(run.runId);
    if (output) {
      fill(body, h('div', { class: 'run-section' }, output.title),
        output.what && h('div', { class: 'help' }, output.what[0].toUpperCase() + output.what.slice(1) + '.'),
        output.note && h('div', { class: 'form-error' }, output.note),
        output.state !== 'expired' && h('pre', { class: 'run-output' }, output.text),
        output.next != null && h('button', { class: 'btn', onclick: () => showOutput(output.artifact, true) }, 'Show more'));
      fill(foot, h('button', { class: 'btn primary', onclick: () => { output = null; render(); } }, 'Back'));
      return;
    }
    const taskRow = (t) => {
      const [label, tn] = t.exception ? ['Accepted as it is', 'warning'] : t.kind === 'review' && t.status === 'accepted' && t.verdict === 'findings' ? ['Found something', 'warning']
        : t.status === 'submitted' && t.handIn ? ['Handed in, not yet recorded', 'info'] : RUN_TASK[t.status] ?? [t.status, 'neutral'];
      const key = 'accept:' + shownAs(t);
      const owner = t.session && state.byId.get(t.session);
      return h('div', { class: 'run-task' },
        h('div', { class: 'run-task-head' }, h('span', { class: 'run-kind' }, RUN_KIND[t.kind] ?? t.kind), h('span', { class: 'run-title' }, t.title), badge(label, tn)),
        (t.who || t.note || t.exception) && h('div', { class: 'help' }, [t.who, t.exception ? `accepted because: ${t.exception}` : t.note].filter(Boolean).join(' · ')),
        // Started without the guard its role requires, or by another AI than its role's own: said on the task, never left to be found.
        t.guardMissingText && h('div', { class: 'help' }, [badge('Required guard missing', 'warning'), ' ' + t.guardMissingText]),
        t.fallback && h('div', { class: 'help' }, `Fallback: ${t.fallback}`),
        t.status === 'submitted' && t.handIn && !t.note && h('div', { class: 'help' }, t.handIn === 'frozen' ? 'Its folder is frozen as a commit, which isn’t its result until its worker confirms it.' : 'LlamaTree is freezing its folder. Nothing is recorded yet.'),
        t.summary && (t.canAccept || t.again) && h('div', { class: 'run-summary' }, t.summary),
        (t.again || t.canAccept || owner) && h('div', { class: 'inline run-actions' },
          owner && h('button', { class: 'btn', title: `Open ${owner.name}`, onclick: () => { closeModal(); expand(owner.id); } }, 'Open its session'),
          // Each decision goes with what the task was shown as (seen): the run takes it only while the task is still exactly that.
          t.again && h('button', { class: 'btn', onclick: () => act({ action: t.again, task: t.id, seen: t.seen }) }, t.kind === 'verification' ? 'Run the checks again' : t.kind === 'integration' ? 'Combine again' : 'Give it out again'),
          t.canAccept && run.canFix && h('button', { class: 'btn', title: 'Someone who writes is given what failed or was found, starting from the result as it is; the checks and the reviews are then done again', onclick: () => act({ action: 'fix', task: t.id, seen: t.seen }) }, 'Have it mended'),
          t.canAccept && accepting !== shownAs(t) && h('button', { class: 'btn', onclick: () => { accepting = shownAs(t); render(); } }, 'Accept as it is…')),
        t.canAccept && accepting === shownAs(t) && h('div', { class: 'run-accept' },
          h('div', { class: 'help' }, `You are accepting ${shownWhat(t)}, as shown here. If it is mended or done again meanwhile, this is not taken for what comes after: you decide on that anew.`),
          box(key, 'Why it’s accepted with this not passing. The reason is kept with the run, with what it was given for.', state.runLimits?.reason ?? 2000),
          h('div', { class: 'inline' },
            h('button', { class: 'btn', onclick: () => { accepting = null; render(); } }, 'Cancel'),
            h('button', { class: 'btn primary', onclick: async () => { await act({ action: 'accept', task: t.id, seen: t.seen, text: drafts.get(key) ?? '' }); } }, 'Accept as it is'))));
    };
    fill(body,
      // Green only for a result that was verified (run.decision): a run is also over, with state "verified", when nobody was asked to review.
      h('div', { class: 'run-status' }, badge(run.place[0].toUpperCase() + run.place.slice(1), run.needsYou ? 'warning' : run.decision?.label === 'verified' ? 'success' : run.decision?.label === 'acceptedWithException' ? 'warning' : 'info'), h('span', { class: 'run-goal' }, run.goal)),
      state.engineering && !run.quarantined && !run.demo && (project?.version === run.version ? project.node :
        (project = { version: run.version, node: EngineeringWorkflows.mount(h, request, true, s, run, initialUrl)?.node }).node),
      run.trouble && h('div', { class: 'run-result accepted' }, run.trouble),
      state.engineering && run.applicationChoices && h('details', {},
        h('summary', {}, 'Review application evidence'),
        h('div', { class: 'help' }, 'These decisions apply only to the named scenario and go. Afterwards, run the checks again.'),
        run.applicationChoices.choices.map(c => {
          const binding = run.applicationChoices.binding;
          const key = 'application:' + binding + ':' + c.scenario + ':' + (c.invocation ?? 'baseline');
          return h('div', { class: 'run-accept' }, h('div', {}, c.scenario),
            box(key, 'Reason for this decision', state.runLimits?.reason ?? 2000),
            h('button', { class: 'btn', onclick: () => act({ action: 'applicationChoice', decisionId: crypto.randomUUID(),
              scenario: c.scenario, invocation: c.invocation, binding, text: drafts.get(key) ?? '' }) }, c.label));
        })),
      state.engineering && run.applicationPrompt && h('div', { class: 'run-result accepted' },
        h('div', {}, `Run ${run.applicationPrompt.scenario} on ${run.applicationPrompt.purpose} ${run.applicationPrompt.commit}?`),
        h('div', { class: 'help' }, 'This builds and runs repository code on this computer. Stay here while it runs. Your choice applies to this launch only.'),
        run.applicationPrompt.browser && h('button', { class: 'btn', onclick: () =>
          request('engineering.attend', { id: s.id, actor: 'person', version: run.version, run: run.runId,
            invocation: run.applicationPrompt.id, allow: true, capture: true }).catch(e => toast(e.message, true)) },
        'Run once with masked failure screenshot'),
        [true, false].map(allow => h('button', { class: 'btn', onclick: () =>
          request('engineering.attend', { id: s.id, actor: 'person', version: run.version, run: run.runId, invocation: run.applicationPrompt.id, allow }).catch(e => toast(e.message, true)) },
        allow ? 'Run once' : 'Do not start'))),
      // Held: LlamaTree read the run and couldn't save that it had started again. It is shown as it was kept, with nothing
      // to decide or take, and the one thing to do about it: have it tried again once what stopped the save is put right.
      run.quarantined && h('div', { class: 'run-result accepted' }, badge('Held', 'danger'), ' ', run.quarantined,
        h('div', { class: 'inline run-actions' }, h('button', { class: 'btn primary', onclick: () => request('engineering.recover', { run: run.runId }).then(() => toast('The run is open again.')).catch((e) => toast(e.message, true)) }, 'Try again'))),
      run.questions.length > 0 && !run.quarantined && [
        h('div', { class: 'run-section' }, 'Asked of you'),
        ...run.questions.map((q) => h('div', { class: 'run-task' },
          h('div', { class: 'run-task-head' }, h('span', { class: 'run-kind' }, 'Question'), h('span', { class: 'run-title' }, q.task ?? ''), liveTime(q.askedAt)),
          h('div', { class: 'run-summary' }, q.text),
          box('answer:' + q.id, 'Your answer. The worker carries on with it.', state.runLimits?.answer ?? 4000),
          h('div', { class: 'inline' }, h('button', { class: 'btn primary', onclick: () => act({ action: 'answer', question: q.id, text: drafts.get('answer:' + q.id) ?? '' }) }, 'Answer')))),
      ],
      h('div', { class: 'run-section' }, run.tasks.length ? 'Tasks' : 'No plan yet'),
      run.tasks.length ? run.tasks.map(taskRow) : h('div', { class: 'help' }, `“${s.name}” has been asked for the plan. Its tasks appear here once it gives one.`),
      // What one task's owner asked another's, and what became of it: read here, and settled by the workers through the run's own tools.
      (run.requests ?? []).length > 0 && [
        h('div', { class: 'run-section' }, 'Asked between tasks'),
        ...run.requests.map((r) => h('div', { class: 'run-task' },
          h('div', { class: 'run-task-head' }, h('span', { class: 'run-kind' }, 'Request'), h('span', { class: 'run-title' }, `“${r.from}” asked “${r.to}”`),
            badge(r.stateText[0].toUpperCase() + r.stateText.slice(1), r.state === 'resolved' ? 'success' : r.state === 'open' ? 'info' : 'warning')),
          h('div', { class: 'run-summary' }, r.question),
          r.decision && h('div', { class: 'help' }, 'Decided: ' + r.decision),
          r.note && h('div', { class: 'help' }, r.note))),
      ],
      run.preflight.length > 0 && [
        h('div', { class: 'run-section' }, 'The checks, tried before the work came in'),
        ...run.preflight.map((p) => h('div', { class: 'run-task' },
          h('div', { class: 'run-task-head' }, h('span', { class: 'run-kind' }, p.checks), h('span', { class: 'run-title' }, p.text), badge(p.tone === 'danger' ? 'Look at this' : 'As it should be', p.tone)),
          p.output && h('div', { class: 'inline run-actions' }, h('button', { class: 'btn', onclick: () => showOutput({ checks: p.checks, note: p.text, outcome: '', output: p.output }, false) }, 'Show what they printed')))),
      ],
      // What LlamaTree found when it looked for the tasks a failure comes from. A diagnosis for whoever mends it, and never a result.
      (run.diagnoses ?? []).length > 0 && [
        h('div', { class: 'run-section' }, 'Where a failure comes from'),
        ...run.diagnoses.map((d) => h('div', { class: 'run-task' },
          h('div', { class: 'run-task-head' }, h('span', { class: 'run-kind' }, 'Diagnosis'), h('span', { class: 'run-title' }, d.stateText[0].toUpperCase() + d.stateText.slice(1)),
            badge(d.state === 'pending' ? 'Looking' : d.status === 'isolated' ? 'Isolated' : 'Nobody blamed', d.state === 'pending' ? 'info' : d.status === 'isolated' ? 'warning' : 'neutral')),
          h('div', { class: 'run-summary' }, d.line),
          h('div', { class: 'help' }, 'A diagnosis, not a result: only the checks and the reviews of the mended result say whether it passes.'),
          (d.tried ?? []).filter((g) => g.log).map((g) => h('div', { class: 'inline run-actions' },
            h('span', { class: 'help' }, (g.tasks.length ? 'Tried with the work of ' + g.tasks.length + (g.tasks.length === 1 ? ' task' : ' tasks') : 'The same tree once more') + ': ' + g.result + (g.why ? ' (' + g.why + ')' : '')),
            h('button', { class: 'btn', onclick: () => showOutput({ checks: 'Diagnostic go', note: g.note || g.result, outcome: '', output: g.log }, false) }, 'Show what it printed'))))),
      ],
      run.evidence.length > 0 && [
        h('div', { class: 'run-section' }, 'What the checks came to'),
        ...run.evidence.map((e) => h('div', { class: 'run-task' },
          h('div', { class: 'run-task-head' }, h('span', { class: 'run-kind' }, 'Result'), h('span', { class: 'run-title' }, e.note || e.outcome),
            badge(e.earlier ? 'Passed, by earlier rules' : e.outcome === 'passed' ? 'Passed' : e.outcome === 'failed' ? 'Failed' : 'Not a pass', e.earlier ? 'warning' : e.outcome === 'passed' ? 'success' : 'danger')),
          e.earlier && h('div', { class: 'help' }, 'An earlier LlamaTree gave this pass and kept nothing of what each check did, so whether tests were seen to run, held against the starting commit, and seen to read the copy isn’t known.'),
          (e.reasons ?? []).filter((r) => r !== e.note).map((r) => h('div', { class: 'help' }, r)),
          // Each step for itself: what it came to, the exit code it ended with, where the two disagree, and what was shortened or is known by number only.
          (e.steps ?? []).map((st) => h('div', { class: 'help run-step' + (st.conflict ? ' conflict' : st.outcome === 'failed' ? ' failed' : '') }, st.text)),
          // Each time a file was broken on purpose for this go, with its own output: a second try doesn't take the first one's place.
          (e.probes ?? []).map((p) => h('div', { class: 'inline run-actions' }, h('span', { class: 'help' }, p.text),
            p.output && h('button', { class: 'btn', title: 'The same checks on a copy with ' + p.file + ' broken on purpose, to see which of them notice',
              onclick: () => showOutput({ checks: e.checks, note: `With ${p.file} broken on purpose${p.of > 1 ? ` (try ${p.try} of ${p.of})` : ''}`, outcome: '', output: p.output }, false) }, 'Show what they printed'))),
          h('div', { class: 'inline run-actions' }, h('span', { class: 'help' }, `${e.for === 'landing' ? 'for your branch, ' : ''}on ${e.candidate.slice(0, 10)} · `, liveTime(e.at)),
            e.output ? h('button', { class: 'btn', onclick: () => showOutput(e, false) }, 'Show what they printed') : h('span', { class: 'help' }, 'What they printed wasn’t kept.')))),
      ],
      // What the result is said to be is the run's one decision, as the lead's tools and the record have it: “Verified” only
      // for that label, each review as the state it is in, and what was accepted with what it was accepted for.
      run.take && h('div', { class: 'run-result' + (run.decision.label === 'verified' ? '' : run.decision.label === 'acceptedWithException' ? ' accepted' : ' passed') },
        h('div', {}, badge(run.decision.text, run.decision.label === 'verified' ? 'success' : run.decision.label === 'acceptedWithException' ? 'warning' : 'info')),
        h('div', { class: 'help' }, `Checks: ${run.decision.checksText}. Reviews: ${run.decision.reviewsText}.`),
        run.decision.review.map((r) => h('div', { class: 'help' }, `${r.role}: ${r.stateText}${r.reason ? ', because: ' + r.reason : ''}${r.reviewed ? ' (of ' + short(r.reviewed) + ')' : ''}${r.launch && r.launch.fallback ? '. Fallback: ' + r.launch.fallback.text : ''}`)),
        run.decision.exceptions.map((x) => h('div', { class: 'help' }, `Accepted as it is: ${x.title}: ${x.reason}`,
          x.for && ` (accepted for ${short(x.for.candidate)}${x.for.evidence ? ', the checks’ results ' + x.for.evidence : ''}${x.for.reviewAttempt ? ', the review ' + x.for.reviewAttempt : ''})`)),
        run.decision.notes.filter((n) => !n.startsWith('Accepted as it is:')).map((n) => h('div', { class: 'help' }, n)),
        // The person's examples: what they are said to show, and what the evaluator reported of each, in the host's words (engineering-checks.js, examplesLines).
        EngineeringChecks.examplesLines(run.acceptance, run.decision.notes).map((line) => h('div', { class: 'help' }, line)),
        'The result is commit ', h('code', {}, run.candidate.slice(0, 12)), ', kept in this repository and on no branch of yours.',
        // One command or none. While a check against the branch is under way, after one failed, and when what one came to
        // couldn't be kept, nothing is offered (run.take.withheld says why): what was shown before was for the branch as it was.
        // The one command there is (run.take.command, the same the Run panel, the lead’s AI and the record have), and only
        // once the host has looked at the branch for this dialog.
        run.take.command && target !== 'seen'
          ? h('div', { class: 'run-landing' }, target?.failed
            ? [badge('Nothing is offered to take now', 'danger'), ` LlamaTree couldn’t look at your branch just now, so nothing is offered: ${target.failed}`]
            : h('span', { class: 'help' }, 'Looking at your branch before anything is offered to take…'))
          : run.take.command && run.take.applicationKey ? h('button', { class: 'btn', onclick: async () => {
            try {
              const current = await request('engineering.copyTake', { run: run.runId, shown: run.take.applicationKey });
              await navigator.clipboard.writeText(current.command);
              toast('Copied the command for the checked result.');
            } catch (e) { toast(e.message, true); }
          } }, 'Recheck branch and copy command')
          : run.take.command && run.take.combined ? [' To take what was checked for your branch as it is now (the result combined with it, below): ',
            h('code', {}, run.take.command),
            h('div', { class: 'help' }, 'Then ', h('code', {}, 'git rev-parse HEAD'), ' must print that commit',
              run.take.takesTree && [' and ', h('code', {}, 'git rev-parse HEAD^{tree}'), ' must print ', h('code', {}, run.take.takesTree), ', the files that were checked'],
              ': Git also reports success when your branch is already ahead of it, and then nothing was taken.')]
          : run.take.command ? [' To take it, on the branch the run started from: ',
          h('code', {}, run.take.command),
          h('div', { class: 'help' }, 'If Git refuses, the branch has moved since the run began, and what a merge would make was never checked.',
            run.take.tree && [' Afterwards ', h('code', {}, 'git rev-parse HEAD^{tree}'), ' prints ', h('code', {}, run.take.tree), ', the files the checks ran on.'],
            ' And ', h('code', {}, 'git rev-parse HEAD'), ' must print the result’s commit: Git also reports success when your branch is already ahead of it, and then nothing was taken.')]
          : h('div', { class: 'run-landing' }, badge('Nothing is offered to take now', 'danger'), ' ', run.take.withheld),
        // Everything that stands between the result and its being verified and offered, each with why and the one thing to do about it.
        (run.blocks ?? []).map((b) => h('div', { class: 'run-landing' }, badge(b.stops ? 'In the way' : 'You can', b.stops ? 'warning' : 'info'), ' ', b.reason, ' ',
          b.action.id === 'review-current-branch-result' ? h('button', { class: 'btn', disabled: !b.action.can || !!run.landing, onclick: () => request('engineering.reviewLanding', { run: run.runId }).catch((e) => toast(e.message, true)) }, b.action.label)
          : b.action.id === 'check-against-branch' ? h('button', { class: 'btn', disabled: !!run.landing, onclick: () => request('engineering.land', { run: run.runId }).catch((e) => toast(e.message, true)) }, b.action.label)
          : (b.action.id === 'inspect-missing-case' || b.action.id === 'read-evaluator-output') && b.action.output
            ? h('button', { class: 'btn', onclick: () => showOutput({ checks: b.action.label, note: (b.action.tests ?? []).length > 0 ? 'Missing: ' + b.action.tests.join(', ') : b.reason, outcome: '', output: b.action.output }, false) }, b.action.label)
          : h('span', { class: 'help' }, b.action.label + '.'))),
        run.take.landing && run.take.landing.state !== 'pending' && h('div', { class: 'run-landing' },
          // The result itself on a branch that hasn't moved is the same commit, and no more is said of it than the run showed.
          // A go that offered something and isn't the one to take now is shown as an earlier look, with nothing to run.
          // What it is called is worked out where it can be run without a window (engineering-checks.js, landingBadge).
          h('div', {}, badge(...EngineeringChecks.landingBadge(run.take.landing)),
            ' ', run.take.landing.note, ' ', h('span', { class: 'help' }, liveTime(run.take.landing.at))),
          run.take.landing.reviewsText && h('div', { class: 'help' }, `Reviews of what would land: ${run.take.landing.reviewsText}.`),
          (run.take.landing.compared ?? []).map((c) => h('div', { class: 'help' }, c)),
          ),
        (run.take.earlier ?? []).length > 0 && h('div', { class: 'help' }, `Earlier checks against your branch, none of them what to take now: ${run.take.earlier.map((l) => `${l.state === 'failed' ? 'came to nothing' : l.outcome === 'passed' || l.outcome === 'asItIs' ? 'offered ' + short(l.commit) : l.outcome === 'taken' ? 'already there' : 'not offered'} (branch at ${short(l.tip)})`).join('; ')}.`),
        h('div', { class: 'inline run-actions' },
          h('button', { class: 'btn', disabled: !!run.landing, title: 'Looks at your branch as it is now. If it has moved since the run began, the result is combined with it in Git’s own store, the run’s checks are run on exactly that, and you are offered it only if they pass. Nothing in your folder is touched.',
            onclick: () => request('engineering.land', { run: run.runId }).catch((e) => toast(e.message, true)) }, run.landing ? 'Checking it against your branch…' : 'Check it against my branch as it is now'),
          // Only where what would land is the result combined with a branch that moved: nobody has read the two together until this is asked for.
          run.take.reviewCombined && h('button', { class: 'btn', disabled: !run.take.reviewCombined.can || !!run.landing,
            title: run.take.reviewCombined.can ? 'A reviewer of this run reads exactly what would land (the result combined with your branch) in a new session that can’t change files. You can still take it meanwhile: this changes what it is called, not whether you may take it.' : run.take.reviewCombined.whyNot,
            onclick: () => request('engineering.reviewLanding', { run: run.runId }).catch((e) => toast(e.message, true)) }, 'Review combined result'))),
      run.over && h('div', { class: 'inline run-actions' },
        h('button', { class: 'btn', title: 'Writes what this run was asked, what it came to, the exact files its checks ran on, each command and each result, who reviewed, and what you accepted and why: as record.md and record.json, on this computer. With it and the repository, anyone can check a branch against the run without LlamaTree. Nothing is sent anywhere.',
          onclick: () => request('engineering.record', { run: run.runId }).then((r) => toast('The record is in ' + r.path)).catch((e) => toast(e.message, true)) }, 'Write this run’s record…'),
        // The copy to give to someone else: beside the full record, which stays as it is. Nothing is sent anywhere by this either.
        h('button', { class: 'btn', title: 'Writes a copy of the record to share, as record.shared.md and record.shared.json beside the full one: arguments that look like secrets, tokens, and this computer’s account, folders and name are replaced. That is done by rule, so read it before you send it. A command with a redacted argument can’t be replayed from the copy. Nothing is sent anywhere.',
          onclick: () => request('engineering.record', { run: run.runId, shared: true }).then((r) => toast('The copy to share is in ' + r.path)).catch((e) => toast(e.message, true)) }, 'Write a copy to share…')),
      // Each check as it was set, a row each: two with the same command are two, told apart by what was set for them.
      h('div', { class: 'help' }, 'Checks: ', (run.checkRows ?? []).length === 0 ? 'none.' : run.checkRows.map((r) => h('div', { title: r.judged }, h('code', {}, r.line),
        r.tests ? ` · required tests, at least ${r.atLeast}${r.report ? `, known from the ${r.report === 'trx' ? 'TRX' : 'JUnit'} report at ${r.reportAt}` : r.namePattern ? ', known by the names it prints' : ', counted from what it prints'}` : ' · command'))),
      h('div', { class: 'help' }, `Takes part: ${run.roles.map((r) => `${r.title} (${r.command}${r.max > 1 ? ` ×${r.max}` : ''})`).join(', ')}.`),
      run.independentReview && h('div', { class: 'help' }, 'Reviews are kept independent: until every review of the candidate is in, nothing goes to a reviewer from the lead or from anyone who wrote.'),
      // The mode, how many writers may work now under it, and why: said again here each time it changes.
      run.mode && h('div', { class: 'help', title: 'The mode bounds how many write at once. The checks, the reviews and what the result is called are the same in every mode.' }, run.mode.reason),
      // The budget, what is counted against it and what can't be; reached, what was in hand and where it is kept, and the one thing that carries the run on.
      // A run that came to its end with its budget reached has its result all the same (the text says so): raising it is then only for more to be done, such as a review of what would land.
      run.budget && h('div', { class: 'help' }, run.budget.stop ? [badge(run.over ? 'Budget reached, result stands' : 'Budget reached', run.over ? 'info' : 'warning'), ' '] : null, run.budget.text),
      run.budget?.stop && !run.quarantined && raiseBudgetRow(run),
      // The limits as they were chosen: three numbers, kept apart.
      run.concurrency && h('div', { class: 'help' }, `Writer pool: ${run.concurrency.writerPool}. At once in this run: ${run.concurrency.atOnce} sessions with a task, so ${run.concurrency.effective} ${run.concurrency.effective === 1 ? 'writer' : 'writers'} at once. This profile’s runs share ${run.concurrency.profileCapacity} sessions, ${run.concurrency.profileBusy} with work now. A task may take ${run.taskMinutes} minutes.`),
      (run.constraints ?? []).length > 0 && h('div', { class: 'help' }, 'Constraints: ', run.constraints.map((c) => h('div', {}, c))),
      run.summary && h('div', { class: 'help', title: 'For comparing one run with another, or with one agent doing the same task alone from the same commit with the same checks. What the agents used (tokens, cost) isn’t known to LlamaTree.' }, runNumbers(run)));
    fill(foot,
      !run.over && !run.quarantined && h('button', { class: 'btn danger', onclick: () => confirmDialog('Stop this run?', 'Its workers’ sessions are stopped and nothing more is started. What they committed so far is kept in the repository; their worktrees stay for you to look at or remove.', 'Stop run', true, () => act({ action: 'stop' })) }, 'Stop run'),
      !run.over && !run.quarantined && h('button', { class: 'btn', onclick: () => act({ action: run.paused ? 'resume' : 'pause' }) }, run.paused ? 'Carry on' : 'Pause'),
      h('button', { class: 'btn primary', onclick: closeModal }, 'Close'));
  }

  const onChange = () => {
    // Not under the person's fingers: redrawn once they leave the box they're typing in.
    if (body.contains(document.activeElement) && document.activeElement.tagName === 'TEXTAREA') { stale = true; return; }
    // What a reason was being written for is gone (mended, checked again, accepted elsewhere): its form closes, and the next failure gets an empty one.
    if (accepting && !state.runs.get(s.id)?.tasks.some((t) => shownAs(t) === accepting && t.canAccept)) accepting = null;
    render();
  };
  openModal(`Engineering run in “${s.name}”`, body, foot);
  $('#modalHost .modal').classList.add('wide');
  document.addEventListener('engineering', onChange);
  onModalClose = () => document.removeEventListener('engineering', onChange);
  render();
}

// ---- the designer

const WF_NEW = () => ({
  id: '', name: '', about: '',
  roles: [
    { id: 'lead', title: 'Lead developer', does: 'leads the work: makes the main changes, and reports back to the person', lead: true },
    { id: 'r1', title: 'Code reviewer', does: 'reviews the changes for bugs, risks and missed requirements, and changes no files', agent: 'other' },
  ],
  steps: [
    { id: 's1', name: 'Write', kind: 'work', parts: [{ role: 'lead', access: 'write', changes: true, do: 'Make the change the task asks for. Hand in what you changed (the files), and which checks you ran.' }] },
    { id: 's2', name: 'Review', kind: 'work', parts: [{ role: 'r1', access: 'read', changes: true, verdict: true, do: WF_DO.read }] },
  ],
  loops: [], minutes: 45,
});

const WF_DO = {
  read: 'Review the changes made for this task, in your role. Reply with your findings, most serious first: for each, the file and line, what is wrong and why it matters. Say plainly if you found nothing wrong.',
  write: 'Do your part of this task. Reply with what you changed (the files), which checks you ran and how they went, and anything left open.',
  lead: 'Do your part of this task, then hand in what you did.',
};

/**
 * The workflow designer, over whatever is open (a dialog underneath stays as it is): the timeline, in which a click
 * picks a participant, a step, a part or a repeat, and beside it what's picked, to change. Saving a workflow of
 * LlamaTree's own keeps a copy. from: the workflow to change, or null for a new one. opts: onSaved(id), session (the
 * session the designer was opened from, whose AI can draft one from a description), draft (an AI's draft: say so).
 */
function openWorkflowDesigner(from, opts = {}) {
  document.querySelector('#workflowDesigner')?.remove();
  const limits = state.workflowLimits ?? { roles: 9, steps: 30, name: 60, about: 300, does: 400, do: 1500, passes: 10, minutes: 240 };
  const w = JSON.parse(JSON.stringify(from ?? WF_NEW()));
  w.roles ??= []; w.steps ??= []; w.loops ??= [];
  for (const s of w.steps) { s.kind ??= 'work'; s.parts ??= []; for (const p of s.parts) { p.access ??= 'read'; p.changes ??= true; } }
  const copyOf = !!from?.builtIn && !opts.draft;
  if (copyOf || opts.draft) w.id = '';
  let sel = { kind: 'step', id: w.steps[0]?.id };
  let n = 0;
  const fresh = (prefix, list) => { let id; do id = `${prefix}${++n}`; while (list.some((x) => x.id === id)); return id; };

  const name = h('input', { class: 'wf-name', value: w.name, maxlength: String(limits.name), placeholder: 'Name, as it shows in the list', spellcheck: 'false' });
  const about = h('input', { value: w.about ?? '', maxlength: String(limits.about), placeholder: 'What happens, in a sentence (shown under the list)', spellcheck: 'false' });
  const minutes = h('input', { type: 'number', min: '1', max: String(limits.minutes), value: String(w.minutes || 45), title: 'How long one participant may take over one step before it counts as failed (it can be retried)' });
  minutes.addEventListener('input', () => { w.minutes = Math.max(1, Math.min(limits.minutes, Number(minutes.value) || 45)); });
  name.addEventListener('input', () => { w.name = name.value; });
  about.addEventListener('input', () => { w.about = about.value; });
  const closeWhenDone = h('input', { type: 'checkbox' });
  closeWhenDone.checked = !!w.closeWhenDone;
  closeWhenDone.addEventListener('change', () => { w.closeWhenDone = closeWhenDone.checked; });
  const stage = h('div', { class: 'wf-stage' });
  const side = h('div', { class: 'wf-side' });
  const error = h('div', { class: 'form-error', hidden: true });
  const stepAt = (id) => w.steps.findIndex((s) => s.id === id);
  const loopAt = (i) => w.loops.find((l) => stepAt(l.from) <= i && i <= stepAt(l.to));

  const text = (value, max, oninput, placeholder, rows) => {
    const el = rows ? h('textarea', { class: 'first-prompt', spellcheck: 'false', maxlength: String(max), placeholder, rows: String(rows) }) : h('input', { maxlength: String(max), placeholder, spellcheck: 'false' });
    el.value = value ?? '';
    el.addEventListener('input', () => { oninput(el.value); drawStage(); });
    return el;
  };
  const choice = (value, pairs, onchange) => {
    const el = h('select', {}, pairs.map(([v, label, disabled]) => h('option', { value: v, selected: v === value, disabled: !!disabled }, label)));
    el.addEventListener('change', () => { onchange(el.value); draw(); });
    return comboSelect(el);
  };
  const tick = (label, on, onchange, help) => {
    const box = h('input', { type: 'checkbox' });
    box.checked = !!on;
    box.addEventListener('change', () => { onchange(box.checked); draw(); });
    return h('label', { class: 'check-field', title: help }, box, label);
  };
  const button = (label, action, o = {}) => h('button', { class: 'btn' + (o.danger ? ' danger' : ''), type: 'button', disabled: !!o.disabled, title: o.title, onclick: () => { action(); draw(); } }, o.icon && iconEl(o.icon), label);

  function sideRole(r) {
    const used = w.steps.some((s) => s.parts.some((p) => p.role === r.id));
    return [
      h('div', { class: 'wf-side-title' }, r.lead ? 'The lead' : 'A collaborator'),
      r.lead && h('div', { class: 'help' }, 'The session you give the task to. It runs the AI in its Command box, and reports back to you.'),
      field('Role', text(r.title, limits.name, (v) => { r.title = v; }, 'Code reviewer')),
      !r.lead && field('AI', choice(r.agent || '', [
        ['other', 'Another AI (one that’s installed, not the lead’s)'],
        ['', 'The same AI as the lead'],
        ...state.agents.map((a) => [a.programs[0], a.name]),
        ...(r.agent && r.agent !== 'other' && !state.agents.some((a) => a.programs[0] === r.agent) ? [[r.agent, r.agent]] : []),
      ], (v) => { r.agent = v || undefined; }), 'Left to “another AI”, the workflow works whichever AI leads.'),
      !r.lead && r.agent && r.agent !== 'other' && field('Command', text(r.agent, 200, (v) => { r.agent = v.trim() || undefined; }, 'codex --model …'), 'The AI’s command, with any options of your own (a model, say).'),
      field('What it does', text(r.does, limits.does, (v) => { r.does = v; }, 'reviews the changes for bugs, and changes no files', 2), 'It’s told this with every step.'),
      !r.lead && h('div', { class: 'inline' }, button('Remove', () => {
        w.roles = w.roles.filter((x) => x !== r);
        for (const s of w.steps) s.parts = s.parts.filter((p) => p.role !== r.id);
        sel = { kind: 'role', id: w.roles[0].id };
      }, { danger: true, title: used ? 'Its parts go with it' : null })),
    ];
  }

  function sideStep(s) {
    const i = stepAt(s.id);
    const loop = loopAt(i);
    const move = (by) => { w.steps.splice(i + by, 0, w.steps.splice(i, 1)[0]); };
    return [
      h('div', { class: 'wf-side-title' }, `Step ${i + 1} of ${w.steps.length}`),
      field('Name', text(s.name, limits.name, (v) => { s.name = v; }, 'Review')),
      field('Kind', choice(s.kind, [['work', 'Work: participants act, at the same time'], ['pause', 'Pause: the workflow waits for you to decide', !!loop]], (v) => {
        s.kind = v;
        if (v === 'pause') { s.parts = []; s.skipIf = undefined; s.ask ||= 'Decide how to carry on.'; }
      })),
      s.kind === 'pause'
        ? field('What you decide', text(s.ask, limits.do, (v) => { s.ask = v; }, 'Set out the options and say which you’d pick.', 3), 'The lead puts this to you and waits. It carries on once you’ve answered.')
        : h('div', { class: 'help' }, s.parts.length ? 'Click a block in this column to change what that participant does, or an empty space to give someone a part.' : 'Nobody acts in this step yet: click a space in its column to give someone a part.'),
      s.kind !== 'pause' && field('Skip it', choice(s.skipIf || '', [['', 'Never: it always runs'], ['clean', 'When the last review found nothing'], ['unchanged', 'When no file has changed since the task began']], (v) => { s.skipIf = v || undefined; })),
      h('div', { class: 'wf-side-title sub' }, 'Repeat'),
      loop
        ? h('div', { class: 'help' }, `In a repeat: steps ${stepAt(loop.from) + 1} to ${stepAt(loop.to) + 1}. `, h('button', { class: 'link-btn', type: 'button', onclick: () => { sel = { kind: 'loop', id: loop.from }; draw(); } }, 'Change it'))
        : s.kind === 'pause' ? h('div', { class: 'help' }, 'A pause can’t be inside a repeat.')
          : h('div', { class: 'inline' }, button('Repeat from this step…', () => { w.loops.push({ from: s.id, to: s.id, max: 2 }); sel = { kind: 'loop', id: s.id }; }, { title: 'For fix-and-recheck rounds: these steps run again until the reviewers find nothing more' })),
      h('div', { class: 'inline wf-step-tools' },
        button('Earlier', () => move(-1), { disabled: i === 0, icon: 'chevU' }),
        button('Later', () => move(1), { disabled: i === w.steps.length - 1, icon: 'chevD' }),
        button('Remove', () => {
          w.loops = w.loops.filter((l) => l.from !== s.id && l.to !== s.id);
          w.steps.splice(i, 1);
          sel = { kind: 'step', id: w.steps[Math.min(i, w.steps.length - 1)]?.id };
        }, { danger: true, disabled: w.steps.length === 1 })),
    ];
  }

  function sidePart(s, r) {
    const part = s.parts.find((p) => p.role === r.id);
    const who = r.lead ? 'the lead' : r.title;
    if (s.kind === 'pause') return sideStep(s);
    if (!part) {
      return [
        h('div', { class: 'wf-side-title' }, `${r.title} in “${s.name}”`),
        h('div', { class: 'help' }, `${r.lead ? 'The lead' : r.title} does nothing in this step.`),
        h('div', { class: 'inline' }, button(`Give ${who} a part here`, () => {
          const writes = s.parts.some((p) => p.access === 'write');
          s.parts.push({ role: r.id, access: r.lead && !writes ? 'write' : 'read', changes: true, do: r.lead ? WF_DO.lead : WF_DO.read, verdict: false });
        }, { icon: 'plus' })),
      ];
    }
    const otherWrites = s.parts.some((p) => p !== part && p.access === 'write');
    return [
      h('div', { class: 'wf-side-title' }, `${r.title} in “${s.name}”`),
      field('What it’s asked to do', text(part.do, limits.do, (v) => { part.do = v; }, 'What to do, and what to reply with', 6), r.lead ? 'The lead is told this when the step comes, and hands in notes when it’s done.' : 'It’s also given the task, what came before, and how to hand in its answer.'),
      field('Files', choice(part.access, [
        ['read', 'Reads only: changes no files'],
        ['write', 'Changes files, in the folder the team shares', otherWrites],
        ['apart', 'Changes files, in a worktree of its own', !!r.lead],
      ], (v) => {
        // The words suggested for a part follow what it may do, until they're changed.
        if ([WF_DO.read, WF_DO.write].includes(part.do) && !r.lead) part.do = v === 'read' ? WF_DO.read : WF_DO.write;
        part.access = v;
        if (v !== 'read') part.verdict = false;
      }), otherWrites && part.access !== 'write' ? 'Someone else changes files in the shared folder in this step, and two at once would collide.' : null),
      !r.lead && tick('Give it the changes so far, as a snapshot', part.changes !== false, (v) => { part.changes = v; }, 'A snapshot of the lead’s folder exactly as it is, uncommitted edits and new files included'),
      part.access === 'read' && tick('Its answer ends in a verdict: clean, or findings', part.verdict, (v) => { part.verdict = v; }, 'Repeats and skipped steps go by the verdicts: a repeat ends as soon as they’re all clean'),
      h('div', { class: 'inline' }, button('Take out of this step', () => { s.parts = s.parts.filter((p) => p !== part); }, { danger: true })),
    ];
  }

  function sideLoop(l) {
    const from = stepAt(l.from);
    const to = stepAt(l.to);
    const free = (i) => w.steps[i].kind !== 'pause' && (!loopAt(i) || loopAt(i) === l);
    // The repeat may grow over steps beside it that are free, as far as the next pause or repeat.
    const reach = (start, by) => { const out = []; for (let i = start; i >= 0 && i < w.steps.length && free(i); i += by) out.push(i); return out; };
    const judged = w.steps.slice(0, to + 1).some((s) => s.parts.some((p) => p.verdict));
    return [
      h('div', { class: 'wf-side-title' }, 'A repeat'),
      h('div', { class: 'help' }, 'These steps run again and again until the reviewers find nothing more: for rounds of fixing and rechecking. It ends as soon as the latest verdicts are all clean, and is skipped altogether if they already were.'),
      field('From', choice(l.from, reach(to, -1).reverse().map((i) => [w.steps[i].id, `${i + 1}. ${w.steps[i].name}`]), (v) => { l.from = v; sel = { kind: 'loop', id: v }; })),
      field('Through', choice(l.to, reach(from, 1).map((i) => [w.steps[i].id, `${i + 1}. ${w.steps[i].name}`]), (v) => { l.to = v; })),
      field('At most', choice(String(l.max), Array.from({ length: limits.passes }, (_, i) => [String(i + 1), i === 0 ? 'once' : `${i + 1} times`]), (v) => { l.max = Number(v); }), 'What’s still disputed after that goes to you rather than round again.'),
      !judged && h('div', { class: 'form-error' }, 'Nobody gives a verdict in or before these steps, so the repeat always runs its full count. Tick “Its answer ends in a verdict” on a reviewing part.'),
      h('div', { class: 'inline' }, button('Remove the repeat', () => { w.loops = w.loops.filter((x) => x !== l); sel = { kind: 'step', id: l.from }; }, { danger: true })),
    ];
  }

  function drawStage() {
    stage.replaceChildren(workflowTimeline(w, {
      select: sel,
      onSelect: (s) => { sel = s; draw(); },
      onAddStep: w.steps.length < limits.steps ? () => {
        const id = fresh('s', w.steps);
        w.steps.push({ id, name: `Step ${w.steps.length + 1}`, kind: 'work', parts: [] });
        sel = { kind: 'step', id };
        draw();
      } : null,
      onAddRole: w.roles.length < limits.roles ? () => {
        const id = fresh('r', w.roles);
        w.roles.push({ id, title: 'Reviewer', does: '', agent: 'other' });
        sel = { kind: 'role', id };
        draw();
      } : null,
    }));
  }

  function draw() {
    error.hidden = true;
    const scroll = stage.querySelector('.wf-scroll')?.scrollLeft ?? 0;
    drawStage();
    const kept = stage.querySelector('.wf-scroll');
    if (kept) kept.scrollLeft = scroll;
    const step = w.steps.find((s) => s.id === sel?.id);
    const role = w.roles.find((r) => r.id === (sel?.kind === 'role' ? sel.id : sel?.role));
    const loop = sel?.kind === 'loop' ? w.loops.find((l) => l.from === sel.id) : null;
    const body = loop ? sideLoop(loop)
      : sel?.kind === 'role' && role ? sideRole(role)
        : sel?.kind === 'part' && step && role ? sidePart(step, role)
          : step ? sideStep(step)
            : [h('div', { class: 'help' }, 'Click a participant, a step or a block in the timeline to change it.')];
    side.replaceChildren(...body.flat().filter(Boolean));
  }

  const close = () => { host.remove(); document.removeEventListener('keydown', onKey, true); };
  const onKey = (e) => { if (e.key === 'Escape' && !e.defaultPrevented) { e.stopPropagation(); e.preventDefault(); close(); } };
  const save = async () => {
    error.hidden = true;
    try {
      const id = await request('workflows.save', { workflow: { ...w, name: name.value.trim(), about: about.value.trim() } });
      close();
      toast(`Saved “${name.value.trim()}”: it’s in the list of workflows a session can start.`);
      opts.onSaved?.(id);
    } catch (e) { error.hidden = false; error.textContent = e.message; }
  };
  const remove = async () => {
    try { await request('workflows.delete', { id: w.id }); close(); } catch (e) { error.hidden = false; error.textContent = e.message; }
  };
  const describe = () => {
    const box = h('textarea', { class: 'first-prompt', spellcheck: 'false', rows: '4', placeholder: 'For example: Codex writes, Claude and Grok review at the same time, repeat until clean, then Codex writes the tests.' });
    const go = () => {
      const said = box.value.trim();
      if (!said) return;
      controlPrompt(opts.session.id, `Design a LlamaTree workflow for me and show it with the workflow_design tool (it opens in LlamaTree's workflow designer for me to look over; don't start anything). What I want: ${said}`);
      close();
      toast(`Asked “${opts.session.name}” to draft it: the designer opens with its draft when it’s ready.`);
    };
    side.replaceChildren(
      h('div', { class: 'wf-side-title' }, 'Describe it'),
      h('div', { class: 'help' }, `Say who does what, and in which order. “${opts.session.name}” drafts the workflow, and it opens here as a timeline for you to change and save.`),
      box,
      h('div', { class: 'inline' }, h('button', { class: 'btn primary', type: 'button', onclick: go }, 'Ask it to draft this'), h('button', { class: 'btn', type: 'button', onclick: draw }, 'Back')));
    box.focus();
  };

  const host = h('div', { id: 'workflowDesigner' }, h('div', { class: 'wf-designer' },
    h('div', { class: 'wf-head' },
      h('div', { class: 'modal-title' }, from && !copyOf && !opts.draft ? 'Change the workflow' : 'Design a workflow'),
      opts.draft && h('div', { class: 'help' }, `Drafted by “${opts.session?.name ?? 'a session'}”. Look it over, change what you like, and save it to add it to the list.`),
      copyOf && h('div', { class: 'help' }, `“${from.name}” comes with LlamaTree and stays as it is: what you save here is a copy of your own.`),
      h('div', { class: 'wf-head-fields' }, name, about, h('label', { class: 'wf-minutes' }, 'Minutes a step', minutes)),
      h('label', { class: 'wf-close', title: 'Their answers are already with the lead, their conversations are kept, and a worktree one worked in stays. Left off, the sessions stay open for the next task.' }, closeWhenDone, 'Close the collaborators’ sessions when the workflow finishes')),
    h('div', { class: 'wf-body' }, stage, side),
    h('div', { class: 'wf-foot' },
      error,
      opts.session?.running && !opts.draft && agentOf(opts.session.command) && h('button', { class: 'btn', type: 'button', onclick: describe, title: 'Have this session’s AI draft the workflow from a description' }, 'Describe it instead…'),
      w.id && !from?.builtIn && h('button', { class: 'btn danger', type: 'button', onclick: remove, title: 'Sessions already running it keep theirs' }, 'Delete'),
      h('span', { class: 'spacer' }),
      h('button', { class: 'btn', type: 'button', onclick: close }, 'Cancel'),
      h('button', { class: 'btn primary', type: 'button', onclick: save }, copyOf ? 'Save as a copy' : 'Save'))));
  document.body.append(host);
  document.addEventListener('keydown', onKey, true);
  draw();
  setTimeout(() => name.focus(), 20);
}

/**
 * from: a panel's button { directory, name, project, prompt }: the dialog opens filled in, and the session's first start
 * is a new conversation beginning with the (editable) prompt. from.within (with from.server, the computer it's on):
 * the folder Resume existing conversation's list starts narrowed to.
 */
function showAddDialog(mode = 'new', from = null) {
  const lastDir = store.get('lastDir', '');
  // New sessions get a conversation of their own, which they reopen every time. A remembered "claude --continue" is the
  // previous default rather than a choice, so it gives way to the new one.
  const remembered = store.get('lastCommand', null);
  const lastCommand = !remembered || remembered === 'claude --continue' ? DEFAULT_COMMAND : remembered;
  const dir = h('input', { value: from?.directory ?? '', spellcheck: 'false' });
  // Which computer the session runs on: this one, or a server whose sessions show here too (LlamaTree installed there,
  // reached with ssh as for a server's window). A window showing one server's sessions adds them there.
  const NEW_SERVER = '*new';
  const knownServers = [...new Set([...state.sessions.map((x) => x.server), ...servers.keys(), ...store.get('servers', [])].filter(Boolean))];
  const computer = h('select', {},
    h('option', { value: '' }, 'This computer'),
    knownServers.map((t) => h('option', { value: t }, t)),
    h('option', { value: NEW_SERVER }, 'A server…'));
  computer.value = from?.server && knownServers.includes(from.server) ? from.server : '';
  const newServer = h('input', { placeholder: 'user@server, or a Host from your SSH config', spellcheck: 'false', hidden: true });
  const serverValue = () => (computer.value === NEW_SERVER ? newServer.value.trim() || null : computer.value || null);
  const setPlaceholder = () => { dir.placeholder = machine || serverValue() || IS_LINUX ? '/home/you/my-repo' : IS_MAC ? '/Users/you/my-repo' : 'D:\\Source\\MyRepo'; };
  setPlaceholder();
  const computerChanged = () => {
    newServer.hidden = computer.value !== NEW_SERVER;
    if (!newServer.hidden && document.activeElement === computer) newServer.focus();
    browserHost.hidden = true;
    wtHost.hidden = true;
    setPlaceholder();
    showStarts();
    team.refresh();
    if (mode === 'resume') setMode('resume');   // that computer's conversations
    else { fillFolder(); loadWorktrees(); }
  };
  computer.addEventListener('change', computerChanged);
  newServer.addEventListener('change', computerChanged);
  const name = h('input', { value: from?.name ?? '', placeholder: '(Session Name)', spellcheck: 'false' });
  const command = h('input', { value: lastCommand, spellcheck: 'false' });
  const wtHost = h('div', { class: 'field', hidden: true });
  const error = h('div', { class: 'form-error', hidden: true });
  const pickerHost = h('div', { class: 'field' });
  const project = projectField(from ? from.project : defaultProjectId());
  const firstPrompt = from?.prompt != null && h('textarea', { class: 'first-prompt', spellcheck: 'false' }, from.prompt);
  const commandNote = h('span');
  // Only an agent session on this computer can start with LlamaTree (a server's runs with its own).
  const starts = startsField(null, from ? from.project : defaultProjectId());   // its project's, unless you pick
  startsFollowProject(starts, project);
  const showStarts = () => { starts.el.hidden = !agentOf(command.value.trim() || DEFAULT_COMMAND) || !!serverValue(); };
  // The workflow, if any: picked just under the Command box, whose AI leads its team (see workflowPicker).
  const team = workflowPicker(() => command.value.trim() || DEFAULT_COMMAND, () => (
    machine || serverValue() ? 'Workflows aren’t available yet for a session on a server: they need a lead on this computer.'
      : !agentOf(command.value.trim() || DEFAULT_COMMAND) ? 'A workflow needs an AI agent as the command (the lead), such as claude or codex.'
      : null));
  let picked = null;   // the saved conversation chosen in "Resume existing conversation"
  let within = from?.within ?? null;   // the folder its list starts narrowed to, until you show them all
  // A new conversation's folder starts as the project's last one (projectFolder), and follows the project and computer
  // picked until you type or browse to one of your own. Not on a server: what's remembered is this computer's folders.
  let filled = '';
  const fillFolder = () => {
    if (mode !== 'new' || dir.value.trim() !== filled) return;
    const id = project.select.value;
    filled = machine || computer.value || !id || id === '__new__' ? '' : projectFolder(id);
    dir.value = filled;
  };
  project.select.addEventListener('change', () => { fillFolder(); loadWorktrees(); });

  const loadWorktrees = debounce(async () => {
    const d = dir.value.trim();
    wtHost.hidden = true;
    if (!d || mode !== 'new') return;
    let worktrees;
    try { worktrees = (await request('worktrees', { directory: d, ...onServer(serverValue()) })) || []; } catch { worktrees = []; }
    if (dir.value.trim() !== d || mode !== 'new') return;   // a slow reply for a folder no longer in the dialog
    const norm = (p) => p.replace(/[\\/]+$/, '').toLowerCase();
    const existing = new Set(state.sessions.map((s) => norm(s.directory)));
    const others = worktrees.filter((w) => !w.bare && !w.prunable && norm(w.path) !== norm(d));   // prunable: folder is gone
    if (!others.length || mode !== 'new') return;
    wtHost.hidden = false;
    wtHost.dataset.for = d;
    wtHost.replaceChildren(
      h('label', {}, 'Other worktrees of this repository — add sessions for them too:'),
      h('div', { class: 'wt-list' }, others.map((w) => {
        const exists = existing.has(norm(w.path));
        return h('label', { class: 'wt-item' + (exists ? ' exists' : ''), title: exists ? 'Already has a session' : w.path },
          h('input', { type: 'checkbox', 'data-path': w.path, 'data-branch': w.branch || '', disabled: exists }),
          h('span', { class: 'branch' }, w.branch || '(detached)'),
          h('span', { class: 'path' }, w.path));
      })));
  }, 250);
  dir.addEventListener('input', loadWorktrees);

  // A server's folders are browsed in the page (this computer's folder picker can't reach them), below the folder box.
  const browserHost = h('div', { class: 'field', hidden: true });
  const browse = h('button', {
    class: 'btn',
    onclick: async () => {
      if (machine || serverValue()) {
        browserHost.hidden = !browserHost.hidden;
        if (!browserHost.hidden) browserHost.replaceChildren(serverBrowser({
          server: serverValue(),
          path: dir.value.trim() || (serverValue() ? '' : lastDir),
          onPick: (p) => { dir.value = p; browserHost.hidden = true; loadWorktrees(); dir.focus(); },
        }));
        return;
      }
      const picked = await request('pickFolder', { initial: dir.value || lastDir });
      if (picked) { dir.value = picked; loadWorktrees(); }
    },
  }, 'Browse…');

  const add = async () => {
    const d = dir.value.trim();
    if (mode === 'resume' ? !picked : !d) { error.hidden = false; error.textContent = mode === 'resume' ? 'Choose a conversation.' : 'Choose a folder.'; return; }
    const cmd = command.value.trim() || DEFAULT_COMMAND;
    const startWithApp = starts.el.hidden ? undefined : starts.select.value;
    let workflow;
    try { workflow = team.value() ?? undefined; } catch (e) { error.hidden = false; error.textContent = e.message; return; }
    const list = [{
      directory: d, name: name.value.trim(), command: cmd, prompt: firstPrompt ? firstPrompt.value.trim() : undefined,
      conversation: mode === 'resume' ? picked?.sessionId : undefined, startWithApp, workflow,
    }];
    if (mode === 'new' && !wtHost.hidden && wtHost.dataset.for === d) {   // only ticks made for this folder
      for (const cb of wtHost.querySelectorAll('input[type=checkbox]:checked')) {
        list.push({ directory: cb.dataset.path, name: leafName(cb.dataset.path), command: cmd, startWithApp });
      }
    }
    const before = new Set(state.sessions.map((x) => x.id));
    try {
      const projectId = await project.resolve();
      for (const item of list) item.project = projectId ?? '';
      const server = serverValue();
      if (computer.value === NEW_SERVER && !server) throw new Error('Enter the server as user@server, or a Host from your SSH config.');
      await request('addSessions', { sessions: list, ...onServer(server) });
      if (server) store.set('servers', [server, ...store.get('servers', []).filter((x) => x !== server)].slice(0, 8));
      // Make sure the new session is on screen even if its project was hidden.
      if (projectId && state.hiddenProjects.has(projectId)) toggleProject(projectId);
      if (!server) { store.set('lastDir', d); rememberProjectFolder(projectId, d); }
      if (mode === 'new') store.set('lastCommand', cmd);
      closeModal();
      const added = state.sessions.find((x) => !before.has(x.id));
      if (added) expand(added.id);
    } catch (e) {
      error.hidden = false;
      error.textContent = e.message;
      const server = serverValue();
      if (server && /not installed on this server/.test(e.message))
        error.append(' ', h('button', { class: 'btn', onclick: () => installServer(server) }, `Install LlamaTree on ${server}…`));
    }
  };
  for (const i of [dir, name, command, project.newName]) i.addEventListener('keydown', (e) => { if (e.key === 'Enter') add(); });

  const segNew = h('button', { class: 'seg-btn' }, 'New conversation');
  const segResume = h('button', { class: 'seg-btn' }, 'Resume existing conversation');
  const setMode = (m) => {
    mode = m;
    picked = null;
    segNew.classList.toggle('active', m === 'new');
    segResume.classList.toggle('active', m === 'resume');
    error.hidden = true;
    if (m === 'resume') {
      wtHost.hidden = true;
      pickerHost.hidden = false;
      dir.value = filled = '';
      name.value = '';
      pickerHost.replaceChildren(h('label', {}, 'Conversation (double-click to add)'), conversationPicker({
        server: serverValue(),
        within: serverValue() === (from?.server ?? null) ? within : null,   // a folder of that computer's
        onShowAll: () => { within = null; },
        onPick: (c, confirm) => {
          picked = c;
          dir.value = c.cwd || '';
          name.value = leafName(c.cwd);
          if (agentOf(command.value)?.id !== c.agent) command.value = agentById(c.agent)?.programs[0] ?? command.value;   // only its own agent can open it
          error.hidden = true;
          updateNote();
          if (confirm) add();
        },
      }));
      setTimeout(() => pickerHost.querySelector('input')?.focus(), 20);
    } else {
      pickerHost.hidden = true;
      pickerHost.replaceChildren();
      if (!command.value) command.value = lastCommand;
      fillFolder();
      loadWorktrees();
    }
    updateNote();
  };

  // What happens to the conversation, in words, under the Command box: it follows the mode, the pick and the command.
  function updateNote() {
    const cmd = command.value.trim() || DEFAULT_COMMAND;
    const agent = agentOf(cmd);
    let text;
    if (firstPrompt) text = 'Starts a new conversation with the first prompt above, and reopens it each time the session starts.';
    else if (!agent) text = 'Runs in the folder above.';
    else if (hasOption(agent.ownConversation, cmd)) text = 'Your command picks its own conversation, so the app leaves that to it.';
    else if (mode === 'resume') text = picked
      ? `Reopens "${picked.title}" each time the session starts, following it ${agent.follows}.`
      : 'Pick the conversation to carry on above.';
    else if (hasOption(agent.continue, cmd)) text = 'Carries on the folder\'s latest conversation, then keeps that one: it reopens each time the session starts.';
    else text = `${agent.choosesId ? 'Gets a conversation of its own' : 'Starts a new conversation'} and reopens it each time the session or the app restarts, following it ${agent.follows}.`;
    commandNote.textContent = text;
    showStarts();
    team.refresh();   // the lead is the Command box's AI
  }
  command.addEventListener('input', updateNote);
  const suggest = commandSuggestions(command, updateNote, () => !!(machine || serverValue()));   // the box's drop-down arrow
  segNew.addEventListener('click', () => setMode('new'));
  segResume.addEventListener('click', () => setMode('resume'));

  openModal('New session', [
    !firstPrompt && h('div', { class: 'seg' }, segNew, segResume),
    !machine && field('Computer', h('div', { class: 'inline' }, computer, newServer), 'This computer, or a server: the session runs there, and shows here with the others.'),
    pickerHost,
    field('Folder (repository or worktree)', h('div', { class: 'inline' }, dir, browse)),
    browserHost,
    field('Name', name, 'Leave it empty to use the folder\'s name.'),
    firstPrompt && field('First prompt', firstPrompt, 'From the panel. Starts a new conversation in this session; edit it first if you like.'),
    field('Command', h('div', { class: 'combo' }, command, suggest), commandNote),
    team.el,
    project.el,
    starts.el,
    wtHost,
    error,
  ], [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), h('button', { class: 'btn primary', onclick: add }, 'Start session')]);
  $('#modalHost .modal').classList.add('wide');
  setMode(mode);
}

// ------------------------------------------------------------------ quick new sessions, from the one you're on

/**
 * The + beside a project's name on the session tab row: another session in that project, like `s` (the group's
 * current session, else its first): in the same folder, in a new worktree of its repository, or anywhere.
 */
function quickAddMenu(s, anchor) {
  const r = anchor.getBoundingClientRect();
  showMenu(r.left, r.bottom + 2, newSessionItems(s));
}

/** What quickAddMenu offers: a header naming the project, then where the new session goes. */
function newSessionItems(s) {
  const p = projectOf(s);
  return [
    { header: p ? `New session in ${p.name}` : 'New session with no project' },
    { label: `Another like "${s.name}"`, kbd: s.id === currentSession()?.id ? 'Ctrl+Shift+T' : null, action: () => newSessionLike(s) },
    { label: 'In the same folder…', action: () => quickSession(s) },
    s.git?.isRepo && { label: 'In a new worktree…', action: () => showWorktreeDialog(s) },   // worktrees need a Git repository
    '-',
    { label: 'A different folder…', action: () => showAddDialog('new', { directory: s.directory, project: s.project ?? null, server: s.server ?? null }) },
    { label: 'Resume an existing conversation…', kbd: s.id === currentSession()?.id ? 'Ctrl+Shift+R' : null, action: () => resumeLike(s) },
  ];
}

/**
 * New session items for a project's right-click menu: as its + offers, like its current session (else its first, shown
 * or not); a project with no sessions has nothing to be like, so it opens New session with the project picked (as its + does).
 */
function projectNewSessionItems(projectId) {
  const members = state.sessions.filter((s) => groupOf(s) === projectId);
  const like = members.find((s) => s.id === state.currentId) || members[0];
  if (like) return newSessionItems(like);
  const project = projectId === UNKNOWN ? null : projectId;
  return [
    { label: 'New session…', action: () => showAddDialog('new', { project }) },
    { label: 'Resume an existing conversation…', action: () => showAddDialog('resume', { project }) },
  ];
}

/**
 * Stops all of a project's running sessions at once, after asking. Nothing while none is running (a stopped session
 * starts again from its own menu).
 */
function stopProjectItems(projectId) {
  const running = projectMembers(projectId).filter((s) => s.running);
  if (!running.length) return [];
  const names = running.map((s) => `"${s.name}"`).join(', ');
  return [{
    label: 'Stop All Sessions…',
    action: () => confirmDialog('Stop All Sessions',
      `Stop ${running.length === 1 ? `${names}, the running session` : `all ${running.length} running sessions (${names})`} in ${projectName(projectId)}? ${running.length === 1 ? 'Its running process' : 'Their running processes'} will be terminated.`,
      'Stop all', true, () => running.forEach((s) => request('stop', { id: s.id }).catch((e) => toast(`${s.name}: ${e.message}`, true)))),
  }];
}

/** The session's command without anything that picks a conversation: a new session gets one of its own. */
function ownOptionsOnly(command) {
  const agent = agentOf(command);
  if (!agent) return command;
  for (const pattern of [agent.continue, agent.ownConversation].filter(Boolean)) command = command.replace(new RegExp(pattern, 'gi'), '');
  return command.trim();
}

/** "checkout-api", or "checkout-api 2" (3, …) when that's taken. */
function freeName(base) {
  const taken = new Set(state.sessions.map((x) => x.name.toLowerCase()));
  if (!taken.has(base.toLowerCase())) return base;
  for (let n = 2; ; n++) if (!taken.has(`${base} ${n}`.toLowerCase())) return `${base} ${n}`;
}

async function addAndOpen(item) {
  const before = new Set(state.sessions.map((x) => x.id));
  await request('addSessions', { sessions: [item], ...onServer(item.server) });
  if (item.project && state.hiddenProjects.has(item.project)) toggleProject(item.project);
  const added = state.sessions.find((x) => !before.has(x.id));
  if (added) expand(added.id);
}

/** The next free name after `s`'s: "checkout-api 2" after "checkout-api", and "checkout-api 3" (not "… 2 2") after that. */
const nameLike = (s) => freeName(s.name.replace(/ \d{1,3}$/, '') || s.name);

/** A new session like `s`: its folder, project, computer and command, with a conversation of its own. */
const sessionLike = (s, name) => ({ directory: s.directory, name, command: ownOptionsOnly(s.command), project: s.project ?? '', server: s.server ?? undefined });

/**
 * Another session like `s` straight away, under the next free name: a project's + and Ctrl+Shift+T. One at a time, so
 * a double click or a held key doesn't add several under the same name before the first arrives.
 */
let addingLike = false;
function newSessionLike(s) {
  if (addingLike) return;
  addingLike = true;
  addAndOpen(sessionLike(s, nameLike(s))).catch((e) => toast(e.message, true)).finally(() => { addingLike = false; });
}

/**
 * New session on Resume existing conversation, with `s`'s project and computer chosen; within: only that folder's
 * conversations, to start with.
 */
function resumeLike(s, within = null) {
  showAddDialog('resume', { project: s.project ?? null, server: s.server ?? null, within });
}

/** Ctrl+Shift+T: another session like the current one; with none, New session. */
function newSessionLikeCurrent() {
  const s = currentSession();
  if (s) newSessionLike(s); else showAddDialog();
}

/**
 * Ctrl+Shift+R: a new session resuming a saved conversation, in the current session's project, the list narrowed to
 * its folder's conversations (the chip above the list shows them all); with no session, any conversation.
 */
function resumeLikeCurrent() {
  const s = currentSession();
  if (s) resumeLike(s, s.directory); else showAddDialog('resume');
}

/**
 * Another session in the same folder and project, with a conversation of its own: it only asks for a name, offering
 * the next free one ("checkout-api 2"), selected so typing replaces it and Enter takes it.
 */
function quickSession(s) {
  const suggested = nameLike(s);
  const name = h('input', { value: suggested, spellcheck: 'false' });
  const add = () => {
    closeModal();
    addAndOpen(sessionLike(s, name.value.trim() || suggested)).catch((e) => toast(e.message, true));
  };
  name.addEventListener('keydown', (e) => { if (e.key === 'Enter') add(); });
  openModal('New session', [field('Name', name, `In ${s.directory}`)],
    [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), h('button', { class: 'btn primary', onclick: add }, 'Add')]);
  setTimeout(() => name.select(), 30);   // after openModal's focus
}

/**
 * A new worktree of the session's repository on a new branch and, unless unticked, a session in it (same project and
 * options). From the Project view the branch starts from the repository's base branch (startFrom); from the + menu,
 * from the session's own branch. Either is only where the Based on list starts: it offers every branch.
 */
function showWorktreeDialog(s, { startFrom = null } = {}) {
  const root = (s.git?.root || s.directory).replace(/[\\/]+$/, '');
  let parent = root.replace(/[\\/][^\\/]*$/, '');   // where the worktree's folder goes: next to the repository, until another is picked
  const slug = (b) => b.trim().replace(/[^A-Za-z0-9._-]+/g, '-').replace(/^[-.]+|[-.]+$/g, '');
  const branch = h('input', { placeholder: 'feature/my-change', spellcheck: 'false' });
  const base = baseSelect(s, startFrom ?? currentBranch(s) ?? 'HEAD');
  const folder = h('input', { spellcheck: 'false' });
  const name = h('input', { placeholder: '(the branch name)', spellcheck: 'false' });
  const withSession = h('input', { type: 'checkbox', checked: true });
  const nameField = field('Session name', name);
  const error = h('div', { class: 'form-error', hidden: true });
  let folderEdited = false;
  // The folder follows the branch (next to the repository) until you change it yourself.
  const inParent = (leaf) => parent.replace(/[\\/]+$/, '') + pathSep(root) + leaf;
  const suggest = () => { if (!folderEdited) folder.value = slug(branch.value) ? inParent(`${leafName(root)}-${slug(branch.value)}`) : ''; };
  branch.addEventListener('input', suggest);
  folder.addEventListener('input', () => { folderEdited = true; });
  // Browse… picks the folder the worktree's own goes into (git creates that one): it keeps its name there. A server's
  // folders are browsed in the page, below the folder box, as this computer's folder picker can't reach them.
  const moveInto = (picked) => {
    parent = picked;
    if (folderEdited && folder.value.trim()) folder.value = inParent(leafName(folder.value.trim().replace(/[\\/]+$/, '')));
    else suggest();
  };
  const browserHost = h('div', { class: 'field', hidden: true });
  const browse = h('button', {
    class: 'btn', title: 'Pick the folder to create it in; it keeps its name there',
    onclick: async () => {
      const from = parentFolder(folder.value.trim()) || parent;
      if (machine || s.server) {
        browserHost.hidden = !browserHost.hidden;
        if (!browserHost.hidden) browserHost.replaceChildren(serverBrowser({
          server: s.server ?? null, path: from,
          onPick: (picked) => { moveInto(picked); browserHost.hidden = true; folder.focus(); },
        }));
        return;
      }
      const picked = await request('pickFolder', { initial: from });
      if (picked) moveInto(picked);
    },
  }, 'Browse…');
  const create = h('button', { class: 'btn primary' });
  const createLabel = () => (withSession.checked ? 'Create worktree and session' : 'Create worktree');
  const syncSession = () => { create.textContent = createLabel(); nameField.hidden = !withSession.checked; };
  withSession.addEventListener('change', syncSession);
  syncSession();
  const go = async () => {
    if (create.disabled) return;   // already creating (Enter in a field doesn't go through the button)
    const b = branch.value.trim();
    if (!b) { error.hidden = false; error.textContent = 'Name the new branch.'; return; }
    if (!folder.value.trim()) { error.hidden = false; error.textContent = 'Choose a folder for the worktree.'; return; }
    create.disabled = true;
    create.textContent = 'Creating…';
    error.hidden = true;
    let path;
    try {
      path = await request('worktree.add', { id: s.id, branch: b, path: folder.value.trim(), base: base.value });
    } catch (e) {
      error.hidden = false;
      error.textContent = e.message;
      create.disabled = false;
      create.textContent = createLabel();
      return;
    }
    closeModal();
    if (!withSession.checked) {
      if (state.projectViewOf != null) loadProjectView(true);
      toast(`Created the worktree at ${path}, on ${b}.`);
      return;
    }
    // The worktree exists now, so the dialog can't be retried: a failure from here on is reported on its own.
    try {
      await addAndOpen({ directory: path, name: freeName(name.value.trim() || b), command: ownOptionsOnly(s.command), project: s.project ?? '', server: s.server ?? undefined });
    } catch (e) {
      toast(`The worktree was created in ${path}, but no session could be added there: ${e.message}`, true);
    }
  };
  create.addEventListener('click', go);
  for (const i of [branch, folder, name]) i.addEventListener('keydown', (e) => { if (e.key === 'Enter') go(); });
  openModal('New worktree', [
    h('div', { class: 'dim' }, `A new worktree of ${root}, on a new branch.`),
    field('New branch', branch),
    field('Based on', comboList(base), 'The new branch starts here.'),
    field('Folder', h('div', { class: 'inline' }, folder, browse), 'Created for the worktree, next to the repository unless you change it.'),
    browserHost,
    h('label', { class: 'check-field' }, withSession, `Start a session in it${projectOf(s) ? `, in ${projectOf(s).name}` : ''}`),
    nameField,
    error,
  ], [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), create]);
  $('#modalHost .modal').classList.add('wide');
}

/** Points an existing session at a different saved conversation of its folder (or a fresh one) and restarts it. */
function showResumeDialog(s) {
  let picked = null;
  const resumeBtn = h('button', { class: 'btn primary', disabled: true }, s.running ? 'Resume (restarts session)' : 'Resume');
  // The session keeps the conversation itself (its command keeps only your own options): a picked one, or 'new'.
  const apply = (conversation) => {
    closeModal();
    request('updateSession', { id: s.id, conversation })
      .then(() => { restartSession(s); expand(s.id); })
      .catch((e) => toast(e.message, true));
  };
  resumeBtn.addEventListener('click', () => picked && apply(picked.sessionId));
  openModal(`Resume a conversation in "${s.name}"`, [
    h('div', { class: 'dim' }, s.directory),
    conversationPicker({
      directory: s.directory,
      agent: agentOf(s.command)?.id ?? null,
      server: s.server,
      onPick: (c, confirm) => { picked = c; resumeBtn.disabled = false; if (confirm) apply(c.sessionId); },
    }),
    h('div', { class: 'dim' }, `Close the conversation in any other terminal first, so two ${agentOf(s.command)?.name ?? 'agent'} processes don’t write to it at once.`),
  ], [
    h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('button', { class: 'btn', title: 'Start a fresh conversation in this folder', onclick: () => apply('new') }, 'New conversation'),
    resumeBtn,
  ]);
  $('#modalHost .modal').classList.add('wide');
}

/**
 * Sessions saved before each had a conversation of its own: the app never knew which conversation they were in, so
 * they now start a new one. Said once, so nobody types into one expecting the conversation it had.
 */
function showNewConversations(ids) {
  const names = ids.map((id) => state.byId.get(id)?.name).filter(Boolean);
  if (!names.length) return;
  const one = names.length === 1;
  openModal(one ? 'A session starts a new conversation' : 'Some sessions start a new conversation', [
    h('div', {}, `Earlier versions of LlamaTree didn't keep track of which conversation ${one ? 'this session was' : 'these sessions were'} in, ` +
      `so ${one ? 'it starts' : 'each starts'} a new one, and reopens that one from now on:`),
    h('ul', { class: 'name-list' }, names.map((n) => h('li', {}, n))),
    h('div', { class: 'dim' }, 'To go back to an earlier conversation, pick it with Resume a different conversation… in the session’s menu.'),
  ], [h('button', { class: 'btn primary', onclick: closeModal }, 'OK')]);
}

// ------------------------------------------------------------------ Git tool window

function applyGitVisibility() {
  document.body.classList.toggle('git-hidden', !state.gitVisible);
  $('#gitPanel').style.width = state.gitWidth + 'px';
  applySideEmpty();
}

/** Anything in the side panel for the selected session: the Git tabs, or (with those off) a panel or plugin. */
const sideHasTabs = () => dock.groups.some((g) => groupTabs(g).length > 0);

/**
 * With the Git tabs off, the side panel shows only while it has a panel or plugin to show, and its title bar button
 * stands for the side panel rather than Git. The button stays, so its ▾ can always bring the Git tabs back.
 */
function applySideEmpty() {
  const empty = !sideHasTabs();
  document.body.classList.toggle('side-empty', empty);
  const btn = $('#btnGit');
  btn.classList.toggle('active', state.gitVisible && !empty);
  const git = anyGitTab();
  btn.innerHTML = icon('panel');
  btn.title = git ? 'Git and the side panel (Ctrl+Shift+G)'
    : empty ? 'Side panel: nothing open (click for its options)' : 'Side panel: panels and plugins (Ctrl+Shift+G)';
  $('#gitRefresh').hidden = !git;
}

/** Whether a Git tab ('changes' or 'repo') is turned on in the side panel's ▾. */
const gitTabOn = (t) => !state.hiddenGitTabs.has(t);
const anyGitTab = () => Object.keys(GIT_TABS).some(gitTabOn);

/** Shows or hides Git Changes or Git Repository; where it sat in the side panel is kept for when it's back. */
function setGitTab(t, on) {
  if (on) state.hiddenGitTabs.delete(t); else state.hiddenGitTabs.add(t);
  store.set('hiddenGitTabs', [...state.hiddenGitTabs]);
  for (const s of state.sessions) renderTileHeader(s);   // the branch chip opens Git Changes only while it's on
  if (on) { openDockTab(t); return; }   // turned on: open it, showing the side panel if need be
  applyGitVisibility();
  renderGit();
  toast(`${GIT_TABS[t]} is hidden. Bring it back from the ▾ beside the side panel button.`);
}

/** Opens a side panel tab (a panel or plugin), showing the side panel if it's hidden. */
function openDockTab(t) {
  if (!state.gitVisible) { state.gitVisible = true; store.set('gitVisible', true); applyGitVisibility(); }
  activateTab(groupOfTab(t), t);
}

/** The side panel button's ▾: the Git tabs on or off, what's open in the panel to jump to, and the layout. */
function sidePanelMenu() {
  const r = $('#btnGitMenu').getBoundingClientRect();
  const open = dock.groups.flatMap(groupTabs).filter((t) => isPanelTab(t) || isPluginDockTab(t));
  const empty = !sideHasTabs();
  showMenu(r.right - 280, r.bottom + 2, [
    { header: 'Side panel' },
    !empty && { icon: 'panel', label: state.gitVisible ? 'Hide the side panel' : 'Show the side panel', kbd: 'Ctrl+Shift+G', action: toggleGit },
    ...Object.entries(GIT_TABS).map(([t, label]) => ({ icon: 'git', label, checked: gitTabOn(t), action: () => setGitTab(t, !gitTabOn(t)) })),
    open.length > 0 && '-',
    open.length > 0 && { header: 'Open in the side panel' },
    ...open.map((t) => isPluginDockTab(t)
      ? { icon: pluginIcon(pluginOfTab(t)), label: pluginCaption(pluginOfTab(t)), action: () => openDockTab(t) }
      : { icon: 'list', label: panelByTab(t).title, action: () => openDockTab(t) }),
    ...reopenItems(),
    '-',
    { label: 'Reset layout', action: resetDock },
  ]);
}

function toggleGit() {
  if (!sideHasTabs()) { sidePanelMenu(); return; }   // nothing to show: offer the way to turn the Git tabs back on
  state.gitVisible = !state.gitVisible;
  store.set('gitVisible', state.gitVisible);
  applyGitVisibility();
  renderGit();
}

function showGit(id) {
  // The Git panel follows the open session: showing another one's Git means opening that session.
  if (state.expandedId && state.expandedId !== id) { expand(id); if (!state.gitVisible) showGit(id); return; }
  if (state.currentId !== id) {
    state.currentId = id;
    store.set('currentId', id);
    layout();
    syncDocTabs();
  }
  if (!state.gitVisible) {
    state.gitVisible = true;
    store.set('gitVisible', true);
    applyGitVisibility();
  }
  renderSessionPicker();
  renderGit();
}

/** While a session is open the Git panel shows that session, so the picker offers only it; on the tiles, any visible one. */
function renderSessionPicker() {
  const sel = $('#gitSession');
  const open = state.byId.get(state.expandedId);
  // Side by side, any of the open sessions (picking one gives it the keyboard too).
  const choices = sideBySide() ? state.paneIds.map((id) => state.byId.get(id)).filter(Boolean) : open ? [open] : visibleSessions();
  sel.replaceChildren(...choices.map((s) => h('option', { value: s.id, selected: s.id === state.currentId },
    `${s.name}${projectOf(s) ? ` [${projectOf(s).name}]` : ''}  —  ${s.directory}`)));
  sel.disabled = !!open && !sideBySide();
  sel.title = sel.disabled ? `Showing the open session. Go back to all sessions (Shift+Esc) to pick another.` : '';
}

$('#gitSession').addEventListener('change', (e) => showGit(e.target.value));

function onGitStatus(m) {
  const s = state.byId.get(m.id);
  if (!s) return;
  // A new last commit, or a push/pull changing what is outgoing, makes the cached history stale.
  // Incoming commits (a fetch) change it too: the base branch's line and every branch's.
  if (s.git && (s.git.head !== m.head || s.git.upstream !== m.upstream || s.git.ahead !== m.ahead
    || s.git.behind !== m.behind)) invalidateLog(s);
  if (s.git && s.git.root !== m.root) {
    // Another repository: what was shown for the last one (its history, pull request and file diffs) no longer applies.
    invalidateLog(s);
    s.inflight = null;
    s.inflightAt = 0;
    s.drill = null;
    s.prInfo = null;
    s.selectedCommit = null;
    s.commitInfo = null;
    for (const t of docs.tabs.filter((x) => x.sessionId === s.id && !isConvTab(x))) closeDoc(t.key);
  }
  // Statuses come after every burst of file changes and every 15 seconds, mostly saying nothing new. Redrawing the
  // whole side panel each time (the graph included) kept the page, and so the terminals, busy while an agent worked.
  const prev = s.git;
  const same = prev && JSON.stringify(prev) === JSON.stringify(m);
  const treeOnly = !same && prev && JSON.stringify({ ...prev, staged: 0, unstaged: 0 }) === JSON.stringify({ ...m, staged: 0, unstaged: 0 });
  s.git = m;
  renderTileHeader(s);
  updateTabBranch(s);
  refreshOpenDiff(s);   // the visible diff follows its own session, whichever one the Git panel shows (a file can change and keep its status)
  projectViewChanged(s);
  const historyPending = !s.log && !logFailed(s);
  if (s.id !== state.currentId || same) return;
  // Only the files changed: Git Changes is all that shows them.
  if (treeOnly) { if (isTabShown('changes')) renderGit('changes'); }
  else if (isTabShown('changes') || historyPending) renderGit();
}

const currentSession = () => state.byId.get(state.currentId);

/** The last history load failed and nothing has changed since (logGen is undefined until the first invalidation). */
const logFailed = (s) => s.logError != null && s.logError.gen === s.logGen;

/** Drops the cached history; a history request already on its way is then not cached either (it may predate the change). */
function invalidateLog(s) {
  s.log = null;
  s.logGen = (s.logGen || 0) + 1;
  if (s.drill) s.drill.stale = true;   // the Main graph keeps showing what it has while it asks again
}

// ---- docking
// The side panel holds groups of tabs stacked top to bottom (Git Changes, Git Repository and panels), each showing one
// of its tabs, with dividers between them. Dragging a tab onto another group's tab row moves it there; onto the top or
// bottom half of a group, it splits that group. A group with nothing to show for the selected session (only panels
// that belong elsewhere) hides, keeping its place. The layout is remembered.

const GIT_TABS = { changes: 'Git Changes', repo: 'Git Repository', reviews: 'Reviews' };
const isPanelTab = (t) => t.startsWith('panel:');
const panelByTab = (t) => state.panels.find((p) => panelTab(p) === t);

/** groups: [{ tabs, active, size }], top to bottom; size is a share of the height. Elements are added when built. */
const dock = { groups: loadDock() };

function loadDock() {
  const saved = store.get('dock', null);
  const seen = new Set();
  const groups = (Array.isArray(saved?.groups) ? saved.groups : [])
    .filter((g) => Array.isArray(g?.tabs))
    .map((g) => ({
      // Each tab once, and only tabs the app knows how to show.
      tabs: g.tabs.filter((t) => typeof t === 'string' && (t in GIT_TABS || isPanelTab(t) || isPluginDockTab(t)) && !seen.has(t) && seen.add(t)),
      active: typeof g.active === 'string' ? g.active : null,
      bySession: Object.fromEntries(Object.entries(g.bySession && typeof g.bySession === 'object' ? g.bySession : {})
        .filter(([, t]) => typeof t === 'string')),
      size: Number(g.size) > 0 ? Number(g.size) : 1,
      folded: g.folded === true,
    }))
    .filter((g) => g.tabs.length);
  if (!groups.length) groups.push({ tabs: [], active: 'changes', bySession: {}, size: 1 });
  for (const t of Object.keys(GIT_TABS)) if (!seen.has(t)) groups[0].tabs.push(t);
  return groups;
}

function saveDock() {
  // A removed session's choices go (once the sessions are known).
  const known = (id) => !state.byId?.size || state.byId.has(id);
  for (const g of dock.groups) for (const id of Object.keys(g.bySession ?? {})) if (!known(id)) delete g.bySession[id];
  store.set('dock', { groups: dock.groups.map((g) => ({ tabs: g.tabs, active: g.active, bySession: g.bySession ?? {}, size: g.size, folded: !!g.folded })) });
}

/**
 * Opens tab t in group g for a session (the selected one unless said): each session keeps the tab it had open, since
 * a panel shows with its own session only, and the last choice anywhere is what a session with none of its own opens.
 */
function chooseTab(g, t, sessionId = state.currentId) {
  g.active = t;
  if (sessionId) (g.bySession ??= {})[sessionId] = t;
}

const groupOfTab = (t) => dock.groups.find((g) => g.tabs.includes(t));

/**
 * A new panel's tab goes to the bottom group; a closed panel's tab goes, and so does a group left with nothing. So does
 * the tab of a plugin no longer in the plugins folder (or no longer shown in the side panel).
 */
function placePanels() {
  if (!state.panelsLoaded) return;   // until the host has said which panels exist, keep the saved layout as it is
  let changed = false;
  const live = new Set(state.panels.map(panelTab));
  const pluginGone = (t) => plugins.loaded && (!pluginById(pluginOfTab(t)) || pluginPlacement(pluginById(pluginOfTab(t))) !== 'panel');
  for (const g of dock.groups) {
    const kept = g.tabs.filter((t) => isPluginDockTab(t) ? !pluginGone(t) : !isPanelTab(t) || live.has(t));
    if (kept.length !== g.tabs.length) { g.tabs = kept; changed = true; }
  }
  for (const t of live) if (!groupOfTab(t)) { dock.groups[dock.groups.length - 1].tabs.push(t); changed = true; }
  for (const g of [...dock.groups]) if (!g.tabs.length) { removeGroup(g); changed = true; }
  if (changed) saveDock();
}

/** The tabs a group shows for the selected session: the Git ones unless they're turned off, panels when they show with it. */
const groupTabs = (g) => g.tabs.filter((t) => isPluginDockTab(t) ? !!pluginById(pluginOfTab(t))
  : isPanelTab(t) ? !!panelByTab(t) && panelVisibleFor(panelByTab(t), currentSession())
  : gitTabOn(t));

/**
 * The tab a group has open: the one the selected session last had open there, else the latest chosen in any session,
 * else its first. A choice is kept while its tab isn't shown, so a panel tab opens again when its session (or the panel
 * list, at start) comes back.
 */
const shownActive = (g) => {
  const tabs = groupTabs(g);
  const mine = g.bySession?.[state.currentId];
  return tabs.includes(mine) ? mine : tabs.includes(g.active) ? g.active : tabs[0] ?? null;
};

/** Whether a tab is on screen now: open in its group (not folded), with the side panel showing. */
const isTabShown = (t) => state.gitVisible && dock.groups.some((g) => !g.folded && shownActive(g) === t);

// The `updated` time each panel tab was last seen at: a tab Claude has changed since gets a dot until it's opened.
// At start every panel counts as seen; one that appears later and isn't opened is new, so it gets the dot too.
const panelSeen = new Map();
const markSeen = (t) => { const p = panelByTab(t); if (p) panelSeen.set(t, p.updated); };
const isUnseen = (p) => panelSeen.get(panelTab(p)) !== p.updated;

/** Redraws the side panel; with <only> (a tab, 'changes' say), only the groups showing that tab, the rest left as they are. */
function renderGit(only = null) {
  applySideEmpty();   // with the Git tabs off, the side panel comes and goes with its panels
  if (!state.gitVisible) return;
  placePanels();
  buildDock();
  const s = currentSession();
  for (const g of dock.groups) {
    const tabs = groupTabs(g);
    g.el.hidden = !tabs.length;
    if (!tabs.length) continue;
    const open = shownActive(g);
    if (only && open !== only) continue;
    if (!g.folded && isPanelTab(open)) markSeen(open);
    g.el.classList.toggle('folded', !!g.folded);
    renderDockTabs(g, tabs, open);
    if (g.folded) continue;   // drawn when it's unfolded
    // A plugin's page is a frame of its own beside the body the other tabs draw into (redrawing would reload it).
    const plugin = isPluginDockTab(open);
    g.body.hidden = plugin;
    g.frames.hidden = !plugin;
    if (plugin) { showDockPlugin(g, open); continue; }
    if (open === 'reviews') renderReviewsTab(g.body);   // every repository's, whichever session is selected
    else if (!s) g.body.replaceChildren(h('div', { class: 'git-message' }, 'No session selected.'));
    else if (isPanelTab(open)) renderPanel(panelByTab(open), g.body);
    else if (open === 'repo') renderRepo(s, g.body);
    else renderChanges(s, g.body);
  }
  layoutDock();
}

/** Puts the groups' elements (and the dividers between them) in the page, in order, building any that are new. */
function buildDock() {
  const host = $('#dockGroups');
  const want = [];
  dock.groups.forEach((g, i) => {
    if (!g.el) makeGroupEl(g);
    if (i > 0) want.push(g.divider ||= makeDivider(g));
    want.push(g.el);
  });
  if (want.length !== host.children.length || want.some((el, i) => host.children[i] !== el)) host.replaceChildren(...want);
}

function makeGroupEl(g) {
  g.tabsEl = h('div', { class: 'tw-tabs', role: 'tablist' });
  g.body = h('div', { class: 'dock-body' });
  g.frames = h('div', { class: 'dock-frames', hidden: true });
  const fold = h('button', { class: 'icon-btn small dock-fold', onclick: () => toggleFold(g) }, iconEl('chevD'));
  const title = h('div', { class: 'tw-title' }, fold, g.tabsEl);
  // Double-clicking the tab row folds the group too (not its ◀ ▶ buttons, which are often clicked in quick succession).
  title.addEventListener('dblclick', (e) => { if (!e.target.closest('.scroll-btn, .dock-fold')) toggleFold(g); });
  g.el = h('div', { class: 'dock-group' }, title, g.body, g.frames);
  g.el.dock = g;
  g.foldBtn = fold;
}

/** A folded group shows only its tab row, so it stays one click away without taking room. */
function toggleFold(g) {
  g.folded = !g.folded;
  saveDock();
  renderGit();
}

/**
 * Heights follow each group's share, and a folded group takes only its tab row. Dividers resize open groups, so one
 * shows wherever there are open groups above and below it.
 */
function layoutDock() {
  // Shares are relative: the open groups split the whole height between them. (Used as raw flex-grow values they'd
  // leave part of it empty whenever they add up to less than 1, which splitting and folding easily cause.)
  const open = dock.groups.filter((g) => !g.el.hidden && !g.folded);
  const total = open.reduce((n, g) => n + g.size, 0) || 1;
  let prev = null;
  for (const g of dock.groups) {
    const shown = !g.el.hidden;
    // One divider per gap between open groups: right under the upper one, even with folded groups after it.
    if (g.divider) g.divider.hidden = !(shown && prev && !prev.folded && dividedGroups(g));
    if (shown) prev = g;
    g.el.style.flex = g.folded ? '0 0 auto' : `${g.size / total} 1 0`;
    const label = g.folded ? 'Unfold this group' : 'Fold this group to its tabs';
    g.foldBtn.title = label + ' (or double-click the tab row)';
    g.foldBtn.setAttribute('aria-label', label);
    g.foldBtn.setAttribute('aria-expanded', String(!g.folded));
  }
}

function renderDockTabs(g, tabs, open) {
  fill(g.tabsEl, tabs.map((t) => {
    const cls = 'tw-tab' + (t === open ? ' active' : '');
    if (isPluginDockTab(t)) {
      const id = pluginOfTab(t), p = pluginById(id);
      return h('button', {
        class: cls + ' plugin-tab', 'data-tab': t, role: 'tab', 'aria-selected': String(t === open),
        title: `${pluginCaption(id)}: a plugin${p?.description ? '\n' + p.description : ''}`,
      }, pluginIcon(id), h('span', { class: 'panel-tab-title' }, pluginCaption(id)), pluginBadge(id));
    }
    if (!isPanelTab(t)) {
      // Reviews carries how many are waiting on you, in every repository.
      const yours = t === 'reviews' ? reviewsYours() : 0;
      return h('button', { class: cls, 'data-tab': t, role: 'tab', 'aria-selected': String(t === open), title: yours ? `${plural(yours, 'review')} waiting on you` : null },
        t === 'reviews' ? 'Reviews (Beta)' : GIT_TABS[t], yours > 0 && h('span', { class: 'tw-badge tone-warning' }, String(yours)));
    }
    const p = panelByTab(t);
    const owner = state.byId.get(p.owner);
    return h('button', {
      class: cls + ' panel-tab', 'data-tab': t, role: 'tab', 'aria-selected': String(t === open),
      title: `${p.title}${p.badge ? ` (${p.badge.text})` : ''}${p.owner !== state.currentId && owner ? `\nFrom ${owner.name}` : ''}`,
    }, h('span', { class: 'panel-tab-title' }, p.title), p.badge && h('span', { class: `tw-badge tone-${tone(p.badge.tone)}` }, p.badge.text),
    (t !== open || g.folded) && isUnseen(p) && h('span', { class: 'tw-dot', title: 'Updated since you last looked', 'aria-label': 'updated' }));
  }));
  // More tabs than fit the width go on to a second line (see .tw-tabs in app.css).
}

function activateTab(g, t) {
  chooseTab(g, t);
  g.folded = false;   // opening a tab in a folded group unfolds it
  saveDock();
  const s = currentSession();
  if (s && t === 'repo') invalidateLog(s);   // refresh history whenever the tab is opened
  renderGit();
}

/** Takes a group out, giving its height to the group above it (or below, for the top one). */
function removeGroup(g) {
  const i = dock.groups.indexOf(g);
  const heir = dock.groups[i - 1] || dock.groups[i + 1];
  if (heir) heir.size += g.size;
  dock.groups.splice(i, 1);
  g.el?.remove();
  g.divider?.remove();
}

/**
 * Moves a tab. to: { kind: 'join', group, before } puts it in that group's row before the tab `before` (null: at the end);
 * { kind: 'above' | 'below', group } makes it a group of its own there, taking half that group's height.
 */
function moveTab(tab, to) {
  const from = groupOfTab(tab);
  if (!from) return;
  if (to.kind === 'join') {
    if (to.before === tab) return;
    from.tabs.splice(from.tabs.indexOf(tab), 1);
    const at = to.before ? to.group.tabs.indexOf(to.before) : -1;
    to.group.tabs.splice(at < 0 ? to.group.tabs.length : at, 0, tab);
    chooseTab(to.group, tab);
  } else {
    if (to.group === from && from.tabs.length === 1) return;   // splitting a group off itself changes nothing
    from.tabs.splice(from.tabs.indexOf(tab), 1);
    to.group.size /= 2;
    const fresh = { tabs: [tab], active: tab, bySession: state.currentId ? { [state.currentId]: tab } : {}, size: to.group.size };
    const i = dock.groups.indexOf(to.group);
    dock.groups.splice(to.kind === 'above' ? i : i + 1, 0, fresh);
  }
  if (!from.tabs.length) removeGroup(from);
  saveDock();
  renderGit();
}

/** Menu items to bring back the panels closed most recently (kept while the app runs). */
function reopenItems() {
  const closed = (state.closedPanels || []).slice(0, 5);
  if (!closed.length) return [];
  return ['-', { header: 'Reopen a closed panel' }, ...closed.map((c) => {
    const owner = state.byId.get(c.owner);
    return {
      label: c.owner === state.currentId || !owner ? c.title : `${c.title} (${owner.name})`,
      action: () => request('panels.reopen', { owner: c.owner, id: c.id }).then(() => {
        // The host has already sent the panels: open it where it is, if it shows with this session.
        const t = `panel:${c.owner}/${c.id}`;
        const g = groupOfTab(t);
        if (g && groupTabs(g).includes(t)) activateTab(g, t);
        else toast(`Reopened "${c.title}". It shows with "${owner?.name ?? 'its session'}".`);
      }).catch((e) => toast(e.message, true)),
    };
  })];
}

function resetDock() {
  const tabs = [...Object.keys(GIT_TABS), ...dock.groups.flatMap((g) => g.tabs).filter((t) => isPanelTab(t) || isPluginDockTab(t))];
  for (const g of dock.groups) { g.el?.remove(); g.divider?.remove(); }
  dock.groups = [{ tabs, active: 'changes', bySession: {}, size: 1 }];
  saveDock();
  renderGit();
}

/** Dragging a divider shares the height of the groups either side of it. */
/**
 * The open groups a divider above group g resizes: the nearest open one above it and the nearest open one at or below
 * it. Folded groups in between are skipped (they keep their one-row height and just move along).
 */
function dividedGroups(g) {
  const i = dock.groups.indexOf(g);
  const isOpen = (x) => !x.el.hidden && !x.folded;
  const above = dock.groups.slice(0, i).reverse().find(isOpen);
  const below = dock.groups.slice(i).find(isOpen);
  return above && below ? { above, below } : null;
}

const MIN_GROUP = 140;   // matches .dock-group's min-height

function makeDivider(g) {
  const div = h('div', { class: 'dock-divider', role: 'separator', 'aria-orientation': 'horizontal', title: 'Drag to resize' });
  div.addEventListener('mousedown', (e) => {
    e.preventDefault();
    const pair = dividedGroups(g);
    if (!pair) return;
    const { above: prev, below: next } = pair;
    const a = prev.el.getBoundingClientRect().height, b = next.el.getBoundingClientRect().height;
    const share = prev.size + next.size, startY = e.clientY;
    div.classList.add('dragging');
    const move = (ev) => {
      const top = Math.max(MIN_GROUP, Math.min(a + b - MIN_GROUP, a + ev.clientY - startY));
      prev.size = (share * top) / (a + b);
      next.size = share - prev.size;
      layoutDock();
    };
    const up = () => {
      div.classList.remove('dragging');
      saveDock();
      removeEventListener('mousemove', move);
      removeEventListener('mouseup', up);
    };
    addEventListener('mousemove', move);
    addEventListener('mouseup', up);
  });
  return div;
}

// Tabs: click to open, drag to move (pointer events, as the other tab rows: WebView2 blocks HTML drag and drop here),
// right-click for the same moves from a menu, middle-click to close a panel.
(() => {
  const host = $('#dockGroups');
  const THRESHOLD = 8;
  let press = null;     // { tab, x, y, pointerId, label } from pointerdown until pointerup
  let drag = null;      // { ghost, hint, target } once the pointer has moved far enough
  let swallowClick = false;

  const clearMarks = () => host.querySelectorAll('.drop-before, .drop-after').forEach((el) => el.classList.remove('drop-before', 'drop-after'));

  /** Where a drop at (x, y) would put the tab, or null for nowhere useful. */
  function dropTarget(x, y) {
    const el = document.elementFromPoint(x, y);
    // A plugin's tab let go over the document area moves the plugin there, as a tab.
    if (isPluginDockTab(press.tab) && el?.closest('#docArea, #docTabs')) return { kind: 'doc', label: 'As a tab', rect: $('#docArea').getBoundingClientRect() };
    const groupEl = el?.closest('#dockGroups .dock-group');
    if (!groupEl) return el?.closest('#dockGroups') ? belowEverything(y) : null;
    if (groupEl.hidden) return null;
    const g = groupEl.dock;
    const strip = el.closest('.tw-title');
    // A folded group is only its tab row, with no top or bottom half to split on: the row's top and bottom quarters
    // put the tab in a new group above or below it instead (a line shows where), the middle joins the row.
    if (strip && g.folded) {
      const r = strip.getBoundingClientRect();
      const edge = y < r.top + r.height / 4 ? 'above' : y > r.bottom - r.height / 4 ? 'below' : null;
      if (edge) {
        if (groupOfTab(press.tab) === g && g.tabs.length === 1) return null;
        const at = edge === 'above' ? r.top : r.bottom;
        return { kind: edge, group: g, line: true, rect: { left: r.left, width: r.width, top: at - 2, height: 4 } };
      }
    }
    if (strip) {
      const tabs = [...g.tabsEl.querySelectorAll('.tw-tab')];
      const next = tabs.find((t) => x < t.getBoundingClientRect().left + t.getBoundingClientRect().width / 2);
      return { kind: 'join', group: g, before: next ? next.dataset.tab : null, mark: next || tabs[tabs.length - 1], side: next ? 'drop-before' : 'drop-after', rect: strip.getBoundingClientRect() };
    }
    if (groupOfTab(press.tab) === g && g.tabs.length === 1) return null;
    const r = groupEl.getBoundingClientRect();
    const above = y < r.top + r.height / 2;
    return { kind: above ? 'above' : 'below', group: g, rect: { left: r.left, width: r.width, top: above ? r.top : r.top + r.height / 2, height: r.height / 2 } };
  }

  /** Empty space under the groups (left when the last ones are folded): a new group at the bottom. */
  function belowEverything(y) {
    const last = [...dock.groups].reverse().find((g) => !g.el.hidden);
    if (!last) return null;
    const r = last.el.getBoundingClientRect();
    if (y < r.bottom) return null;
    if (groupOfTab(press.tab) === last && last.tabs.length === 1) return null;   // it's already the bottom group
    const host = $('#dockGroups').getBoundingClientRect();
    return { kind: 'below', group: last, rect: { left: host.left, width: host.width, top: r.bottom, height: Math.max(24, host.bottom - r.bottom) } };
  }

  function showTarget(t) {
    clearMarks();
    drag.hint.hidden = !t || t.kind === 'join';
    if (!t) return;
    if (t.kind === 'join') { t.mark?.classList.add(t.side); return; }
    drag.hint.classList.toggle('line', !!t.line);
    drag.hint.classList.toggle('labelled', !!t.label);
    drag.hint.textContent = t.label ?? '';
    Object.assign(drag.hint.style, { left: t.rect.left + 'px', top: t.rect.top + 'px', width: t.rect.width + 'px', height: t.rect.height + 'px' });
  }

  function endDrag(drop) {
    const was = drag;
    drag = null;
    document.body.classList.remove('dock-dragging');
    was.ghost.remove();
    was.hint.remove();
    clearMarks();
    swallowClick = true;
    setTimeout(() => { swallowClick = false; }, 0);
    if (drop && was.target?.kind === 'doc') movePlugin(pluginOfTab(press.tab), 'tab', null);
    else if (drop && was.target) moveTab(press.tab, was.target);
  }

  host.addEventListener('pointerdown', (e) => {
    const tab = e.button === 0 && e.target.closest('.tw-tab[data-tab]');
    if (!tab) return;
    press = { tab: tab.dataset.tab, x: e.clientX, y: e.clientY, pointerId: e.pointerId, label: tab.textContent };
  });
  addEventListener('pointermove', (e) => {
    if (!press || e.pointerId !== press.pointerId) return;
    if (!drag) {
      if (Math.hypot(e.clientX - press.x, e.clientY - press.y) < THRESHOLD) return;
      drag = { ghost: h('div', { class: 'dock-ghost' }, press.label), hint: h('div', { class: 'dock-hint', hidden: true }), target: null };
      document.body.append(drag.ghost, drag.hint);
      document.body.classList.add('dock-dragging');
    }
    drag.ghost.style.left = e.clientX + 14 + 'px';
    drag.ghost.style.top = e.clientY + 10 + 'px';
    drag.target = dropTarget(e.clientX, e.clientY);
    showTarget(drag.target);
  });
  addEventListener('pointerup', (e) => {
    if (!press || e.pointerId !== press.pointerId) return;
    if (drag) endDrag(true);
    press = null;
  });
  addEventListener('pointercancel', () => { if (drag) endDrag(false); press = null; });
  addEventListener('keydown', (e) => { if (drag && e.key === 'Escape') { e.stopPropagation(); endDrag(false); press = null; } }, true);

  host.addEventListener('click', (e) => {
    const tab = e.target.closest('.tw-tab[data-tab]');
    if (!tab || swallowClick) return;
    const g = tab.closest('.dock-group').dock;
    if (g.tabs.includes(tab.dataset.tab)) activateTab(g, tab.dataset.tab);
  });

  host.addEventListener('mousedown', (e) => { if (e.button === 1 && e.target.closest('.panel-tab, .plugin-tab')) e.preventDefault(); });   // no autoscroll
  host.addEventListener('auxclick', (e) => {
    const pt = e.button === 1 && e.target.closest('.plugin-tab');
    if (pt) { e.preventDefault(); closeDockPlugin(pt.dataset.tab); return; }
    const tab = e.button === 1 && e.target.closest('.panel-tab');
    const p = tab && panelByTab(tab.dataset.tab);
    if (p) { e.preventDefault(); confirmClosePanel(p); }
  });

  host.addEventListener('contextmenu', (e) => {
    const tab = e.target.closest('.tw-tab[data-tab]');
    if (!tab) return;
    e.preventDefault();
    const t = tab.dataset.tab;
    const g = tab.closest('.dock-group').dock;
    const i = dock.groups.indexOf(g);
    const p = isPanelTab(t) && panelByTab(t);
    const alone = g.tabs.length === 1;
    const items = [
      !alone && { label: 'Move to a new group above', action: () => moveTab(t, { kind: 'above', group: g }) },
      !alone && { label: 'Move to a new group below', action: () => moveTab(t, { kind: 'below', group: g }) },
      i > 0 && { label: 'Move to the group above', action: () => moveTab(t, { kind: 'join', group: dock.groups[i - 1], before: null }) },
      i < dock.groups.length - 1 && { label: 'Move to the group below', action: () => moveTab(t, { kind: 'join', group: dock.groups[i + 1], before: null }) },
      { label: g.folded ? 'Unfold group' : 'Fold group to its tabs', action: () => toggleFold(g) },
      p && '-',
      p && { label: 'Close panel…', danger: true, action: () => confirmClosePanel(p) },
      isPluginDockTab(t) && '-',
      isPluginDockTab(t) && { label: 'Open as a tab', action: () => movePlugin(pluginOfTab(t), 'tab', null) },
      isPluginDockTab(t) && { label: 'Close plugin', action: () => closeDockPlugin(t) },
      ...reopenItems(),
      '-',
      t in GIT_TABS && { label: `Hide ${GIT_TABS[t]}`, action: () => setGitTab(t, false) },
      { label: 'Example panel skill…', action: showExampleSkill },
      { label: 'Reset layout', action: resetDock },
    ].filter(Boolean);
    while (items[0] === '-') items.shift();   // nothing to move: just Reset layout
    showMenu(e.clientX, e.clientY, items);
  });
})();

/**
 * The Git panel's toolbar, after Visual Studio's: the branch with its outgoing/incoming counts, the branch's open pull
 * request (PR 958 ▾), and Fetch, Pull, Push and a ⋯ menu.
 */
function branchLine(s) {
  const g = s.git;
  const busy = s.remoteBusy;   // 'fetch' | 'pull' | 'push' while one is running for this session
  const onBranch = !!g.branch && !g.branch.startsWith('(');
  ensurePullRequest(s);
  // The lookup also answers for a known host with no open pull request (data.pr null): no chip then.
  const info = s.prInfo?.branch === g.branch ? s.prInfo.data : null;
  const pr = info?.pr ? info : null;

  const tool = (op, iconName, title, enabled = true) => h('button', {
    class: 'icon-btn remote-btn' + (busy === op ? ' busy' : ''),
    title: busy === op ? `${title.split(':')[0]}: running…` : title,
    disabled: !!busy || !enabled,
    onclick: () => remoteOp(s, op),
  }, iconEl(iconName));
  const ahead = g.ahead, behind = g.behind;
  const plural = (n, word) => `${n} ${word}${n === 1 ? '' : 's'}`;

  return h('div', { class: 'git-toolbar' },
    repoPicker(s),
    h('div', { class: 'git-branch', title: g.upstream ? `Tracking ${g.upstream}` : 'No upstream branch' },
      h('button', {
        class: 'branch-btn', title: `${g.upstream ? `Tracking ${g.upstream}` : 'No upstream branch'}\nSwitch branches or create a new one`,
        onclick: (e) => branchPicker(s, e.currentTarget),
      }, iconEl('branch'), h('span', { class: 'name' }, g.branch || '(unknown)'), iconEl('chevD')),
      g.upstream && h('span', { class: 'ab', title: `${plural(ahead, 'outgoing commit')} / ${plural(behind, 'incoming commit')}` },
        iconEl('up'), String(ahead), ' ', iconEl('down'), String(behind)),
      pr && h('button', {
        class: 'pr-chip' + (pr.pr.draft ? ' draft' : ''),
        title: `${pr.pr.draft ? 'Draft pull request' : 'Pull request'} #${pr.pr.number}: ${pr.pr.title}\n${pr.host}`,
        onclick: (e) => { const r = e.currentTarget.getBoundingClientRect(); pullRequestMenu(s, pr, r.left, r.bottom + 2); },
      }, iconEl('pr'), `PR ${pr.pr.number}`, iconEl('chevD'))),
    h('div', { class: 'git-tools' },
      // The current branch's review, unless it's the base branch itself.
      onBranch && !['main', 'master', s.inflight?.baseBranch?.replace(/^[^/]+\//, ''), s.drill?.data?.baseBranch?.replace(/^[^/]+\//, '')].includes(g.branch)
        && h('button', { class: 'icon-btn', title: `Review ${g.branch}: its changes against main file by file, with comments for the agent`,
          onclick: () => openReview(s, 'refs/heads/' + g.branch, g.branch) }, iconEl('check')),
      tool('fetch', 'fetch', 'Fetch: download new commits and branches from the remote, without changing your files'),
      tool('pull', 'pull', g.upstream
        ? `Pull: bring in ${plural(behind, 'incoming commit')} from ${g.upstream}. Fast-forward only: never merges`
        : 'Pull: this branch has no upstream yet (push it first)', !!g.upstream && onBranch),
      tool('push', 'push', g.upstream
        ? `Push: send ${plural(ahead, 'outgoing commit')} to ${g.upstream}. Never forced`
        : 'Push: publish this branch to the remote and track it', onBranch),
      h('button', {
        class: 'icon-btn', title: 'More Git actions',
        onclick: (e) => { const r = e.currentTarget.getBoundingClientRect(); gitMoreMenu(s, r.left, r.bottom + 2); },
      }, iconEl('more'))));
}

/**
 * Switches between the repositories in the session's folder (its own, and any in folders below it), for a session
 * started above several repositories. Null when there is only the one.
 */
function repoPicker(s) {
  const repos = s.git?.repos || [];
  if (repos.length < 2) return null;
  const dir = s.directory.replace(/[\\/]+$/, '');
  const label = (r) => {
    const rel = r.toLowerCase().startsWith(dir.toLowerCase() + '\\') ? r.slice(dir.length + 1) : null;
    if (rel) return rel;
    return r.toLowerCase() === dir.toLowerCase() ? `${leafName(r)} (this folder)` : `${leafName(r)} (contains this folder)`;
  };
  return h('select', {
    class: 'repo-picker', title: `Repository: ${s.git.root}\nThe Git repositories in ${s.directory}`,
    onchange: (e) => request('git.selectRepo', { id: s.id, root: e.target.value }).catch((err) => { toast(err.message, true); renderGit(); }),
  }, ...repos.map((r) => h('option', { value: r, selected: r === s.git.root }, label(r))));
}

const PR_CACHE_MS = 3 * 60_000;

/** Looks up the branch's open pull request in the background (cached a few minutes), re-rendering when it arrives. */
function ensurePullRequest(s, force = false) {
  const branch = s.git?.branch;
  if (!branch || branch.startsWith('(') || s.prLoading) return;
  if (!force && s.prInfo?.branch === branch && Date.now() - s.prInfo.at < PR_CACHE_MS) return;
  s.prLoading = true;
  request('git.pr', { id: s.id })
    .then((data) => { s.prInfo = { branch, at: Date.now(), data: data || null }; })
    .catch(() => { s.prInfo = { branch, at: Date.now(), data: null }; })
    .finally(() => {
      s.prLoading = false;
      if (currentSession() === s) renderGit();
    });
}

function pullRequestMenu(s, info, x, y) {
  showMenu(x, y, [
    { label: 'Open in Browser', action: () => request('openUrl', { uri: info.pr.url }) },
    { label: 'Refresh', action: () => ensurePullRequest(s, true) },
    '-',
    { label: 'View Pull Requests', action: () => request('openUrl', { uri: info.pullRequestsUrl }) },
    { label: 'New Pull Request', action: () => request('openUrl', { uri: info.newUrl }) },
  ]);
}

function gitMoreMenu(s, x, y) {
  const info = s.prInfo?.data;
  const free = !s.remoteBusy;
  showMenu(x, y, [
    { label: 'New Branch…', icon: 'newBranch', action: () => showNewBranchDialog(s) },
    free && '-',
    free && { label: 'Fetch', action: () => remoteOp(s, 'fetch') },
    free && s.git.upstream && { label: 'Pull', action: () => remoteOp(s, 'pull') },
    free && { label: 'Push', action: () => remoteOp(s, 'push') },
    info && '-',
    info && { label: `Open repository in browser (${info.host})`, action: () => request('openUrl', { uri: info.webUrl }) },
    info && { label: 'View Pull Requests', action: () => request('openUrl', { uri: info.pullRequestsUrl }) },
    info && !info.pr && { label: 'New Pull Request', action: () => request('openUrl', { uri: info.newUrl }) },
    '-',
    { label: 'Refresh', action: () => { request('git.refresh', { id: s.id }).catch((e) => toast(e.message, true)); ensurePullRequest(s, true); } },
    s.git.trust && '-',
    // The repository's own settings that can run programs (see trustBanner): trusted here, and trust taken back here.
    s.git.trust?.trusted && { label: 'Stop Trusting This Repository’s Settings', action: () => setRepoTrust(s, false) },
    s.git.trust && !s.git.trust.trusted && { label: 'Trust This Repository’s Settings…', action: () => askRepoTrust(s) },
  ]);
}

/** Repositories whose question was put off with Not now, this run, by repository and settings: their settings stay off. */
const trustPutOff = new Set();

const trustKeyName = (k) => (k.where === 'hook' ? `hook ${k.key}` : k.key);

/**
 * The question above Git Changes for a repository whose own settings (its .git/config, a file it includes, its hooks)
 * can run programs, until it's trusted. Until then the app turns its filters off for its own git calls and won't fetch,
 * pull, push, commit, stage, undo or switch branches there; asking for one of those shows the question again.
 */
function trustBanner(s) {
  const t = s.git?.trust;
  if (!t || t.trusted || (trustPutOff.has(`${t.repo}|${t.hash}`) && !s.trustAsked)) return null;
  const names = [...new Set(t.keys.map(trustKeyName))];
  const short = names.length <= 4 ? names.join(', ') : `${names.slice(0, 4).join(', ')} and ${names.length - 4} more`;
  const detail = t.keys.map((k) => (k.where === 'hook' ? `hook ${k.key}` : `${k.key} = ${k.value ?? ''}`) + `  (${k.where})`).join('\n');
  return h('div', { class: 'infobar trust-bar', title: `${detail}\n\nUntil you trust it, LlamaTree turns its filters off and won't run commands that would use the rest.` },
    h('span', { class: 'msg' }, `This repository's own settings can run programs: ${short}. Trust it?`),
    h('button', { class: 'btn primary', onclick: () => setRepoTrust(s, true, t.hash) }, 'Trust'),
    h('button', { class: 'btn', onclick: () => { trustPutOff.add(`${t.repo}|${t.hash}`); s.trustAsked = false; renderGit(); } }, 'Not now'));
}

/** Shows the question again (a command was refused for it, or the person asked from the menu). */
function askRepoTrust(s) {
  if (!s) return;
  s.trustAsked = true;
  if (currentSession() === s) renderGit();
}

/**
 * Trusts the repository's settings, or stops trusting them. Trusting sends the hash of the settings the banner showed
 * (`hash`), not the latest status's: if they changed after it was drawn, the app refuses and the new ones are shown.
 */
async function setRepoTrust(s, trusted, hash = s.git?.trust?.hash) {
  try {
    await request('git.trust', { id: s.id, trusted, hash });
    s.trustAsked = false;
    s.info = { text: trusted ? 'Trusted. This repository’s own settings apply again; try the command again if one was refused.'
      : 'No longer trusted. This repository’s filters are off again, and commands that would use its other settings ask first.' };
  } catch (e) {
    s.info = { text: e.message, error: true };
  }
  renderGit();
}

/** Runs fetch, pull or push for a session, one at a time; the result goes to the info bar. */
async function remoteOp(s, op) {
  if (s.remoteBusy) return;
  s.remoteBusy = op;
  renderGit();
  const done = { fetch: 'Fetched.', pull: 'Pulled.', push: 'Pushed.' }[op];
  try {
    const out = (await request('git.' + op, { id: s.id }))?.trim();
    s.info = { text: out ? `${done}\n${out}` : done };
    if (op === 'push') ensurePullRequest(s, true);   // a first push may have just made "New Pull Request" relevant
    if (op === 'fetch') invalidateLog(s);   // other branches' remote ends, and the base branch, may have moved
  } catch (e) {
    s.info = { text: e.message, error: true };
  } finally {
    s.remoteBusy = null;
  }
  if (currentSession() === s && !isTabShown('changes')) toast(s.info.text, !!s.info.error);   // the info bar is on Git Changes
  renderGit();
}

/** The branch the session's folder is on, or null when it's on none (a detached HEAD, say). */
const currentBranch = (s) => (s.git?.branch && !s.git.branch.startsWith('(') ? s.git.branch : null);

/** A list with the combo's arrow in place of its own. */
const comboList = (select) => h('div', { class: 'combo' }, select, h('span', { class: 'combo-btn' }, iconEl('chevD')));

/**
 * The Based on list of a new branch: the repository's local and remote branches, HEAD when the folder is on no branch,
 * and the commit the dialog was opened from, if any. It starts on `start` and fills in once the branches arrive.
 */
function baseSelect(s, start, commit = null) {
  const commitLabel = commit && `Commit ${commit.sha.slice(0, 7)}: ${commit.subject}`;
  const startLabel = start === commit?.sha ? commitLabel : start === 'HEAD' ? 'HEAD (the current commit)' : start;
  const select = h('select', {}, h('option', { value: start }, startLabel));
  request('git.branches', { id: s.id }).then((all) => {
    const local = all.filter((b) => !b.remote).map((b) => b.name), remote = all.filter((b) => b.remote).map((b) => b.name);
    const chosen = select.value;
    const opt = (v, label = v) => h('option', { value: v, selected: v === chosen }, label);
    select.replaceChildren(...[
      commit && opt(commit.sha, commitLabel),
      !currentBranch(s) && opt('HEAD', 'HEAD (the current commit)'),
      local.length > 0 && h('optgroup', { label: 'Local' }, local.map((b) => opt(b))),
      remote.length > 0 && h('optgroup', { label: 'Remote' }, remote.map((b) => opt(b))),
    ].filter(Boolean));
    if (select.value !== chosen) select.prepend(opt(chosen, startLabel));   // e.g. a branch deleted meanwhile: keep it, git says if it's gone
  }).catch(() => { /* keep the one option; creating still works */ });
  return select;
}

/**
 * New Branch, after Visual Studio's: a name, what it's based on (a local or remote branch, or the commit it was opened
 * from in Git Repository) and whether to switch to it. Switching with uncommitted changes asks first whether to bring
 * them to the new branch or stash them (see askAboutChanges). A failure comes back to this dialog, as it was filled in.
 */
function showNewBranchDialog(s, { base = null, commit = null, name = '', checkout = true, error = null } = {}) {
  const g = s.git;
  if (!g?.isRepo) return;
  const branch = h('input', { value: name, placeholder: 'feature/my-change', spellcheck: 'false' });
  const select = baseSelect(s, base ?? commit?.sha ?? currentBranch(s) ?? 'HEAD', commit);
  const switchTo = h('input', { type: 'checkbox', checked: checkout });
  const err = h('div', { class: 'form-error', hidden: !error }, error ?? '');
  const create = h('button', { class: 'btn primary' }, 'Create');
  const go = () => {
    const b = branch.value.trim();
    if (!b) { err.hidden = false; err.textContent = 'Name the new branch.'; branch.focus(); return; }
    const opts = { base: select.value, commit, name: b, checkout: switchTo.checked };
    if (opts.checkout && changeCount(s)) askAboutChanges(s, opts.name, (stash, button) => createBranch(s, opts, stash, button), () => showNewBranchDialog(s, opts));
    else createBranch(s, opts, false, create);
  };
  create.addEventListener('click', go);
  branch.addEventListener('keydown', (e) => { if (e.key === 'Enter') go(); });
  openModal('Create a new branch', [
    field('Branch name', branch),
    field('Based on', comboList(select)),
    h('label', { class: 'check-field' }, switchTo, 'Checkout branch'),
    err,
  ], [h('button', { class: 'btn', onclick: closeModal }, 'Cancel'), create]);
}

const changeCount = (s) => (s.git?.staged.length ?? 0) + (s.git?.unstaged.length ?? 0);

/**
 * Switching branches with uncommitted changes, as Visual Studio asks: bring them along (the default) or stash them.
 * run(stash, button) does the switch; back, if given, returns to the dialog this came from. An error from a try is
 * shown here, so the other choice can be made.
 */
function askAboutChanges(s, target, run, back = null, error = null) {
  const changes = changeCount(s);
  const bring = h('button', { class: 'btn primary' }, 'Bring the changes');
  const stash = h('button', { class: 'btn' }, 'Stash and continue');
  bring.addEventListener('click', () => run(false, bring));
  stash.addEventListener('click', () => run(true, stash));
  openModal('Uncommitted changes', [
    h('div', {}, `You have ${changes} uncommitted change${changes === 1 ? '' : 's'} on ${s.git.branch || 'the current branch'}. What should happen to ${changes === 1 ? 'it' : 'them'} on ${target}?`),
    h('ul', { class: 'dim' },
      h('li', {}, h('b', {}, 'Bring the changes'), `: they come along to ${target}, uncommitted, as they are now. Git refuses if one is in a file ${target} has differently.`),
      h('li', {}, h('b', {}, 'Stash and continue'), `: they are put away in a Git stash and ${target} starts clean. git stash pop brings them back.`)),
    h('div', { class: 'form-error', hidden: !error }, error ?? ''),
  ], [h('button', { class: 'btn', onclick: back ?? closeModal }, back ? 'Back' : 'Cancel'), stash, bring]);
}

/** Disables the open dialog's buttons and labels the one pressed while a branch operation runs. */
function busyButtons(button, label) {
  if (!button) return;
  for (const b of $('#modalHost').querySelectorAll('.modal-footer button')) b.disabled = true;
  button.textContent = label;
}

function branchDone(s, text) {
  closeModal();
  toast(text);
  invalidateLog(s);   // a new branch shows on its commit in Git Repository, even when not switched to
  renderGit();
}

async function createBranch(s, opts, stash, button) {
  if (button.disabled) return;
  busyButtons(button, 'Creating…');
  try {
    branchDone(s, await request('git.createBranch', { id: s.id, branch: opts.name, base: opts.base, checkout: opts.checkout, stash }));
  } catch (e) {
    showNewBranchDialog(s, { ...opts, error: e.message });
  }
}

/** Switches to a branch from the picker; from the changes prompt, button is the choice pressed and errors stay there. */
async function checkoutBranch(s, b, stash, button = null) {
  if (button?.disabled) return;
  busyButtons(button, 'Switching…');
  try {
    branchDone(s, await request('git.checkout', { id: s.id, branch: b.name, remote: b.remote, stash }));
  } catch (e) {
    if (button) askAboutChanges(s, localNameOf(b), (st, btn) => checkoutBranch(s, b, st, btn), null, e.message);
    else toast(e.message, true);
  }
}

/** The local branch a picked branch means: itself, or for origin/feature, feature. */
const localNameOf = (b) => (b.remote ? b.name.replace(/^[^/]+\//, '') : b.name);

/**
 * The branch picker, after Visual Studio's branch button: a filter, New Branch, and the local and remote branches in
 * two tabs. Picking one switches to it (a remote one through its local branch, made if needed), asking first what to
 * do with uncommitted changes. Arrows and Enter work from the filter (see menuKey).
 */
async function branchPicker(s, anchor) {
  // A second click on the button closes it: the press already did, as it was outside the picker.
  if (Date.now() - (+anchor.dataset.closedAt || 0) < 400) return;
  const filter = h('input', { class: 'bp-filter', placeholder: 'Filter branches', spellcheck: 'false' });
  const list = h('div', { class: 'bp-list' }, h('div', { class: 'git-message' }, 'Loading…'));
  let tab = 'local', branches = null;
  const tabBtn = (key, label) => h('button', {
    class: 'bp-tab', 'data-tab': key,
    onclick: () => { tab = key; fill(); filter.focus(); },
  }, label);
  const tabs = h('div', { class: 'bp-tabs' }, tabBtn('local', 'Locals'), tabBtn('remote', 'Remotes'));
  const here = (s.git?.root || s.directory).replace(/[\\/]+$/, '').toLowerCase();
  const pick = (b) => {
    closeMenu();
    if (!b.remote && b.name === s.git.branch) return;
    if (changeCount(s)) askAboutChanges(s, localNameOf(b), (stash, btn) => checkoutBranch(s, b, stash, btn));
    else checkoutBranch(s, b, false);
  };
  const row = (b) => {
    const current = !b.remote && b.name === s.git.branch;
    const elsewhere = !b.remote && !current && b.worktree && b.worktree.replace(/[\\/]+$/, '').toLowerCase() !== here ? b.worktree : null;
    const state = [b.ahead && `↑${b.ahead}`, b.behind && `↓${b.behind}`, b.gone && 'gone'].filter(Boolean).join(' ');
    // Delete, on the row's button or its right-click menu: not for the branch checked out here (Git won't).
    const del = () => { closeMenu(); deleteBranch(s, b.name, b.remote); };
    return h('div', {
      class: 'menu-item bp-row' + (current ? ' current' : '') + (elsewhere ? ' elsewhere' : ''),
      title: [b.name, current && 'The current branch', b.upstream && `Tracking ${b.upstream}${b.gone ? ' (gone from the remote)' : ''}`,
        elsewhere && `Checked out in the worktree ${elsewhere}; Git can't check it out here too`].filter(Boolean).join('\n'),
      onclick: () => {
        if (elsewhere) { closeMenu(); toast(`${b.name} is checked out in the worktree ${elsewhere}, so it can't be checked out here too.`, true); return; }
        pick(b);
      },
      oncontextmenu: (e) => {
        e.preventDefault();
        showMenu(e.clientX, e.clientY, [
          { header: b.name },
          !current && !elsewhere && { label: b.remote ? 'Check out' : 'Switch to', action: () => pick(b) },
          current ? { label: 'Delete branch…', disabled: true, title: 'It is checked out here: switch to another branch first' }
            : { label: b.remote ? 'Delete on remote…' : 'Delete branch…', danger: true, action: del },
        ]);
      },
    }, h('span', { class: 'menu-icon' }, iconEl(b.upstream ? 'branchTracked' : 'branch')),
    h('span', { class: 'bp-name' }, b.name),
    elsewhere ? h('span', { class: 'bp-note' }, `in ${leafName(elsewhere)}`) : state && h('span', { class: 'bp-note' }, state),
    !current && h('button', {
      class: 'icon-btn small bp-del', title: b.remote ? `Delete ${b.name} on the remote…` : `Delete ${b.name}…`, html: icon('trash'),
      onclick: (e) => { e.stopPropagation(); del(); },
    }));
  };
  const fill = () => {
    for (const t of tabs.children) t.classList.toggle('active', t.dataset.tab === tab);
    if (!branches) return;
    const q = filter.value.trim().toLowerCase();
    const shown = branches.filter((b) => b.remote === (tab === 'remote') && (!q || b.name.toLowerCase().includes(q)));
    list.replaceChildren(...(shown.length ? shown.map(row)
      : [h('div', { class: 'git-message' }, q ? 'No branches match.' : tab === 'remote' ? 'No remote branches. Fetch to see them.' : 'No branches.')]));
    // Typing picks the first match, so Enter switches to it.
    if (q) list.querySelector('.menu-item')?.classList.add('active');
  };
  filter.addEventListener('input', fill);
  const popup = h('div', { class: 'menu branch-picker' },
    h('div', { class: 'bp-head' }, filter,
      h('button', { class: 'btn', onclick: () => { closeMenu(); showNewBranchDialog(s); } }, 'New Branch')),
    tabs, list);
  closeMenu();
  $('#menuHost').append(popup);
  const r = anchor.getBoundingClientRect();
  popup.style.left = Math.max(4, Math.min(r.left, innerWidth - popup.offsetWidth - 4)) + 'px';
  // Below the button, or above it when that's where the room is (the status bar's): pinned by its bottom edge then,
  // so it grows upward as the branches arrive.
  if (innerHeight - r.bottom >= 360 || r.top < innerHeight - r.bottom) popup.style.top = r.bottom + 2 + 'px';
  else { popup.style.bottom = innerHeight - r.top + 2 + 'px'; popup.style.maxHeight = r.top - 8 + 'px'; }
  openMenuEl = popup;
  anchor.classList.add('open');
  // closeMenu just removes the element: take the anchor's open look off once it's gone.
  new MutationObserver((_, obs) => { if (!popup.isConnected) { anchor.classList.remove('open'); anchor.dataset.closedAt = Date.now(); obs.disconnect(); } }).observe($('#menuHost'), { childList: true });
  fill();
  filter.focus();
  try {
    branches = await request('git.branches', { id: s.id });
  } catch (e) {
    list.replaceChildren(h('div', { class: 'git-message' }, `Couldn't list the branches: ${e.message}`));
    return;
  }
  if (popup.isConnected) fill();
}

function renderChanges(s, body) {
  const g = s.git;
  if (!g) { body.replaceChildren(h('div', { class: 'git-message' }, 'Loading…')); return; }
  if (!g.isRepo) {
    body.replaceChildren(h('div', { class: 'git-message' }, g.error ? `Git error: ${g.error}` : `${s.directory} is not inside a Git repository.`));
    return;
  }

  const scroller = body.querySelector('.git-scroll');
  const scrollTop = scroller ? scroller.scrollTop : 0;

  const ui = commitArea(s);
  ui.update();

  const scroll = h('div', { class: 'git-scroll' });
  const total = g.staged.length + g.unstaged.length;
  if (total === 0) scroll.append(h('div', { class: 'git-message' }, 'No changes. The working tree is clean.'));
  if (g.staged.length) scroll.append(...fileSection(s, 'staged', 'Staged Changes', g.staged));
  if (g.unstaged.length) scroll.append(...fileSection(s, 'unstaged', 'Changes', g.unstaged));

  const before = branchLine(s);
  const after = [
    trustBanner(s),
    reviewStrip(s),
    s.info && h('div', { class: 'infobar' + (s.info.error ? ' error' : '') }, h('span', { class: 'msg' }, s.info.text),
      h('button', { class: 'icon-btn small', title: 'Dismiss', onclick: () => { s.info = null; renderGit(); } }, iconEl('close'))),
    scroll,
    gitStatusBar(s),
  ].filter(Boolean);
  if (ui.wrap.parentNode === body) {
    // Rebuild everything around the commit box but leave the box itself in place: taking it out of the page, even
    // briefly, drops its focus and any IME composition, and this runs on every status update.
    for (const n of [...body.childNodes]) if (n !== ui.wrap) n.remove();
    ui.wrap.before(before);
    ui.wrap.after(...after);
  } else {
    fill(body, before, ui.wrap, ...after);
  }
  scroll.scrollTop = scrollTop;
}

/**
 * The bar along the bottom of Git Changes, after Visual Studio's status bar: outgoing/incoming commits (opening Git
 * Repository), how many files are changed, and the branch, which opens the branch picker.
 */
function gitStatusBar(s) {
  const g = s.git;
  const files = new Set([...g.staged, ...g.unstaged].map((f) => f.path)).size;
  const plural = (n, word) => `${n} ${word}${n === 1 ? '' : 's'}`;
  const sync = g.upstream
    ? h(gitTabOn('repo') ? 'button' : 'span', {
      class: 'sb-item',
      title: `${plural(g.ahead, 'outgoing commit')} / ${plural(g.behind, 'incoming commit')} (${g.upstream})${gitTabOn('repo') ? '\nShow in Git Repository' : ''}`,
      onclick: gitTabOn('repo') && (() => openDockTab('repo')),
    }, iconEl('up'), String(g.ahead), iconEl('down'), String(g.behind))
    : h('span', { class: 'sb-item dim', title: 'This branch isn\'t on the remote yet: Push publishes it' }, iconEl('up'), 'Not published');
  return h('div', { class: 'git-statusbar' },
    sync,
    h('span', { class: 'sb-item', title: `${plural(files, 'changed file')}` }, iconEl('edit'), String(files)),
    h('button', {
      class: 'sb-item sb-branch', title: 'Switch branches or create a new one',
      onclick: (e) => branchPicker(s, e.currentTarget),
    }, iconEl('branch'), h('span', { class: 'name' }, g.branch || '(unknown)'), iconEl('chevU')));
}

/** The session's commit message box and button, created once so its text, caret, selection and focus survive refreshes. */
function commitArea(s) {
  if (s.commitUi) return s.commitUi;
  const msg = h('textarea', { class: 'commit-msg', placeholder: 'Enter a message <Required>', spellcheck: 'true' });
  msg.value = s.commitDraft;
  const btn = h('button', { class: 'btn primary' });
  const count = h('span', { class: 'dim' });
  const suggest = h('button', { class: 'btn commit-suggest', onclick: () => suggestCommitMessage(s) }, iconEl('sparkle'), 'Suggest');
  const level = h('button', {
    class: 'btn commit-suggest-level', title: 'How much to write: Short, Standard or Detailed',
    onclick: (e) => { const r = e.currentTarget.getBoundingClientRect(); suggestLevelMenu(s, r.right - 220, r.bottom + 2); },
  }, iconEl('chevD'));
  const wrap = h('div', { class: 'git-commit' }, msg,
    h('div', { class: 'git-commit-actions' }, btn, count, h('div', { class: 'spacer' }), h('div', { class: 'split-btn' }, suggest, level)));
  const update = () => {
    const g = s.git;
    const total = g ? g.staged.length + g.unstaged.length : 0;
    btn.textContent = g?.staged.length ? 'Commit Staged' : 'Commit All';
    btn.disabled = !msg.value.trim() || total === 0;
    count.textContent = total ? `${total} change${total === 1 ? '' : 's'}` : '';
    suggest.disabled = level.disabled = total === 0 || !!s.suggesting;
    suggest.classList.toggle('busy', !!s.suggesting);
    suggest.title = s.suggesting ? 'Writing a commit message…'
      : `Suggest a ${SUGGEST_LEVELS[suggestLevel()].toLowerCase()} commit message for the ${g?.staged.length ? 'staged changes' : 'changes'} (${suggestedBy(s)})`;
  };
  msg.addEventListener('input', () => { s.commitDraft = msg.value; s.commitEdits = (s.commitEdits || 0) + 1; update(); });
  msg.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.ctrlKey && !btn.disabled) btn.click(); });
  btn.addEventListener('click', () => doCommit(s, !s.git?.staged.length));
  s.commitUi = { wrap, msg, update };
  return s.commitUi;
}

/** How much Suggest writes; the choice is remembered. */
const SUGGEST_LEVELS = { short: 'Short', standard: 'Standard', detailed: 'Detailed' };
const suggestLevel = () => (store.get('suggestDetail', 'standard') in SUGGEST_LEVELS ? store.get('suggestDetail', 'standard') : 'standard');

function suggestLevelMenu(s, x, y) {
  const level = suggestLevel();
  const pick = (l) => () => { store.set('suggestDetail', l); suggestCommitMessage(s); };
  showMenu(x, y, [
    { header: 'Commit message' },
    { label: 'Short (one line)', checked: level === 'short', action: pick('short') },
    { label: 'Standard', checked: level === 'standard', action: pick('standard') },
    { label: 'Detailed', checked: level === 'detailed', action: pick('detailed') },
  ]);
}

/**
 * Who writes a session's suggested commit message: its agent when it can change nothing (Claude, Codex, Grok), else the first of those
 * installed (the host says which). With none installed, an agent that keeps its tools writes, once you say yes (see withConsent).
 */
function suggestedBy(s) {
  const agent = agentOf(s.command);
  return agent?.suggests ? agent.name : state.suggestFallback ?? 'Claude';
}

/**
 * Visual Studio's "Generate commit message": the session's agent (see suggestedBy) writes one for what Commit would take. It replaces the box's text
 * as an edit, so Ctrl+Z brings back what was there.
 */
async function suggestCommitMessage(s) {
  if (s.suggesting) return;
  s.suggesting = true;
  s.commitUi?.update();
  try {
    const detail = suggestLevel();
    const text = await withConsent('suggest:' + s.id, (allow) => request('git.suggestMessage', { id: s.id, detail, allow }), ({ name }) => ({
      title: `Let ${name} write the commit message?`,
      body: [
        h('p', {}, 'None of Claude Code, Codex or Grok is installed: they write it with no way to change anything.'),
        h('p', {}, `${name} would write it with its tools on. The changes are text from wherever they came from (a pull request, a vendored file), and text there could have ${name} read or change your files, or run commands.`),
        h('p', {}, 'You’re asked each time. Read changes you didn’t write before you say yes.'),
      ],
      ok: `Use ${name}`,
    }));
    if (typeof text === 'symbol') return;   // said no (or asked already, which the busy button doesn't let happen)
    const msg = s.commitUi?.msg;
    if (msg?.isConnected) {
      msg.focus();
      msg.select();
      document.execCommand('insertText', false, text);   // fires input, which saves the draft
      msg.setSelectionRange(0, 0);
      msg.scrollTop = 0;
    } else {
      s.commitDraft = text;   // the panel moved on to another session meanwhile
      if (msg) msg.value = text;
    }
  } catch (e) {
    s.info = { text: e.message, error: true };
    if (currentSession() === s) renderGit();
  } finally {
    s.suggesting = false;
    s.commitUi?.update();
  }
}

/** Who is asking for a yes now ('suggest:<session id>' or 'plugin:<plugin id>'), and when each plugin was last told no. */
const consentAsking = new Set();
const consentRefused = new Map();
/** After a no, a plugin's further questions are refused without asking for this long, so it can't keep the dialog coming back. */
const CONSENT_QUIET_MS = 60_000;
/** The Yes button waits this long, so a click or Enter meant for something else doesn't answer it. */
const CONSENT_ARM_MS = 1_000;
/** What withConsent gives back when the person said no. */
const CONSENT_NO = Symbol('no');
/** What it gives back when the person wasn't asked: the same asker's question is waiting for their answer already. */
const CONSENT_BUSY = Symbol('busy');
/** What it gives back when a plugin was told no within the last minute: not asked again, and not sent to the host. */
const CONSENT_QUIET = Symbol('quiet');

const consentQuiet = (who) => who.startsWith('plugin:') && Date.now() - (consentRefused.get(who) ?? 0) < CONSENT_QUIET_MS;

/**
 * Sends a request that may need the person's yes: Suggest, or a plugin's question, when no agent that answers without asking is
 * installed. send(allow) makes the request; when the host answers { consent }, the person is asked (dialog(consent) gives the
 * title, body and Yes label) and, on yes, it's sent again with the one-use token. Gives back the host's answer, or CONSENT_NO,
 * CONSENT_BUSY or CONSENT_QUIET. A request that needs no yes always just runs. The dialog waits for an open dialog to close rather
 * than replace it; when it had to wait, the host is asked again first, so the token (good for five minutes) is a fresh one. One
 * asker has one question waiting at a time (the host keeps a few tokens per asker, never pushing out another's); after a no, a
 * plugin isn't asked again for a minute, nor sent to the host meanwhile.
 */
async function withConsent(who, send, dialog) {
  if (consentQuiet(who)) return CONSENT_QUIET;
  let res = await send(undefined);
  if (!res?.consent) return res;
  // Taken only now, with a question for the person: with Claude installed, a plugin's questions all just run (round 8).
  if (consentAsking.has(who)) return CONSENT_BUSY;
  if (consentQuiet(who)) return CONSENT_QUIET;
  consentAsking.add(who);
  try {
    // Wait for any open dialog to close, asking the host again after a wait (for a fresh token), and again until no dialog
    // opened meanwhile: the person's own dialog is never replaced by this one.
    while (!$('#modalHost').hidden) {
      while (!$('#modalHost').hidden) await new Promise((r) => setTimeout(r, 250));
      res = await send(undefined);
      if (!res?.consent) return res;
    }
    const issued = Date.now();
    const { title, body, ok: okLabel } = dialog(res.consent);
    const yes = await new Promise((resolve) => {
      let answered = false;
      const answer = (v) => { if (!answered) { answered = true; resolve(v); } };
      const ok = h('button', { class: 'btn primary', disabled: true, onclick: () => { answer(true); closeModal(); } }, okLabel);
      openModal(title, h('div', { class: 'consent-body' }, body), [
        h('button', { class: 'btn', 'data-autofocus': true, onclick: () => { answer(false); closeModal(); } }, 'Cancel'),
        ok,
      ]);
      onModalClose = () => answer(false);   // closed any other way
      setTimeout(() => { ok.disabled = false; }, CONSENT_ARM_MS);
    });
    if (!yes) {
      consentRefused.set(who, Date.now());
      return CONSENT_NO;
    }
    const again = await send(res.consent.token);
    if (again?.consent) {
      throw new Error(Date.now() - issued > 4.5 * 60_000 ? 'That yes came too late: it’s good for five minutes. Try again.'
        : 'That yes couldn’t be used: the agents installed changed, or it was replaced by a newer question. Try again.');
    }
    return again;
  } finally {
    consentAsking.delete(who);
  }
}

async function doCommit(s, all) {
  const submitted = s.commitDraft;
  if (!submitted.trim()) return;
  const edits = s.commitEdits;
  try {
    const out = await request('git.commit', { id: s.id, message: submitted, all });
    const sha = /\[[^\]]*?\s([0-9a-f]{7,})\]/.exec(out || '')?.[1];
    // Clear the box only if nobody typed in it while git ran (even retyping the same text counts as a new message).
    if (s.commitEdits === edits) {
      s.commitDraft = '';
      if (s.commitUi) s.commitUi.msg.value = '';
    }
    s.info = { text: sha ? `Commit ${sha} created locally.` : 'Commit created locally.' };
    invalidateLog(s);
  } catch (e) {
    s.info = { text: e.message, error: true };
  }
  renderGit();
}

/** Builds VS-style folder tree rows for a set of changed files. */
function fileSection(s, kind, title, files) {
  const key = kind + ':';
  const collapsed = s.collapsed.has(key);
  const undoable = files.filter((f) => f.status !== 'U');
  const stageAll = () => gitOp(s, kind === 'staged' ? 'git.unstage' : 'git.stage', files.map((f) => f.path));
  const header = h('div', {
    class: 'section-header',
    onclick: (e) => {
      if (e.target.closest('button')) return;
      collapsed ? s.collapsed.delete(key) : s.collapsed.add(key);
      renderGit();
    },
    oncontextmenu: (e) => {
      e.preventDefault();
      showMenu(e.clientX, e.clientY, [
        { label: kind === 'staged' ? 'Unstage All' : 'Stage All', action: stageAll },
        undoable.length && { label: 'Undo All Changes…', danger: true, action: () => confirmUndo(s, kind, undoable) },
      ]);
    },
  },
  h('span', { class: 'chev', html: icon(collapsed ? 'chevR' : 'chevD') }), title, h('span', { class: 'count' }, `(${files.length})`),
  h('span', { class: 'actions' },
    undoable.length ? h('button', { class: 'icon-btn small', title: 'Undo All Changes…', onclick: () => confirmUndo(s, kind, undoable) }, iconEl('undo')) : null,
    h('button', { class: 'icon-btn small', title: kind === 'staged' ? 'Unstage All' : 'Stage All', onclick: stageAll }, iconEl(kind === 'staged' ? 'minus' : 'plus'))));
  if (collapsed) return [header];
  return [header, ...treeRows(files, 1, kind, s, (f, pin) => openDiff(s, { mode: kind, path: f.path, origPath: f.origPath, status: f.status }, pin),
    (f) => (kind === 'staged'
      ? h('button', { class: 'icon-btn small', title: 'Unstage', onclick: (e) => { e.stopPropagation(); gitOp(s, 'git.unstage', [f.path]); } }, iconEl('minus'))
      : h('button', { class: 'icon-btn small', title: 'Stage', onclick: (e) => { e.stopPropagation(); gitOp(s, 'git.stage', [f.path]); } }, iconEl('plus'))),
    (f, e) => showMenu(e.clientX, e.clientY, [
      { label: 'Compare with Unmodified', action: () => openDiff(s, { mode: kind, path: f.path, origPath: f.origPath, status: f.status }, true) },
      { label: 'Open', action: () => request('openFile', { id: s.id, path: f.path }) },
      kind === 'staged'
        ? { label: 'Unstage', action: () => gitOp(s, 'git.unstage', [f.path]) }
        : { label: 'Stage', action: () => gitOp(s, 'git.stage', [f.path]) },
      f.status !== 'U' && { label: 'Undo Changes…', danger: true, action: () => confirmUndo(s, kind, [f]) },
      '-',
      { label: 'Copy Full Path', action: () => navigator.clipboard.writeText(joinPath(s.git?.root || s.directory, f.path)) },
      { label: 'Copy Relative Path', action: () => navigator.clipboard.writeText(f.path.replaceAll('/', '\\')) },
    ]),
    (folder, folderFiles, e) => {
      const undoableInFolder = folderFiles.filter((f) => f.status !== 'U');
      showMenu(e.clientX, e.clientY, [
        kind === 'staged'
          ? { label: 'Unstage', action: () => gitOp(s, 'git.unstage', folderFiles.map((f) => f.path)) }
          : { label: 'Stage', action: () => gitOp(s, 'git.stage', folderFiles.map((f) => f.path)) },
        undoableInFolder.length && { label: 'Undo Changes…', danger: true, action: () => confirmUndo(s, kind, undoableInFolder, folder) },
        '-',
        { label: machine || s.server ? 'Browse the folder' : `Open in ${FILE_MANAGER}`, action: () => request('git.openFolder', { id: s.id, path: folder }) },
      ]);
    },
    // A folder stages (or unstages) everything changed under it, as Visual Studio's does.
    (folder, folderFiles) => {
      const n = folderFiles.length, what = `${n} file${n === 1 ? '' : 's'} in ${folder.replaceAll('/', '\\')}`;
      return kind === 'staged'
        ? h('button', { class: 'icon-btn small', title: `Unstage ${what}`, onclick: (e) => { e.stopPropagation(); gitOp(s, 'git.unstage', folderFiles.map((f) => f.path)); } }, iconEl('minus'))
        : h('button', { class: 'icon-btn small', title: `Stage ${what}`, onclick: (e) => { e.stopPropagation(); gitOp(s, 'git.stage', folderFiles.map((f) => f.path)); } }, iconEl('plus'));
    })];
}

/**
 * VS-style "Undo Changes" confirmation. Spells out what is lost: unstaged undo reverts to the staged version
 * (or deletes new files); staged undo reverts to the last commit and drops unstaged edits to those files too.
 */
function confirmUndo(s, kind, files, folder) {
  const staged = kind === 'staged';
  const unstagedPaths = new Set((s.git?.unstaged || []).map((f) => f.path));
  const isNew = (f) => (staged ? f.status === 'A' : f.untracked);
  const created = files.filter(isNew);
  const reverted = files.filter((f) => !isNew(f));
  const renamed = staged ? files.filter((f) => f.status === 'R') : [];
  const alsoUnstaged = staged ? files.filter((f) => unstagedPaths.has(f.path)) : [];
  const head = s.git?.head ?? null;   // the commit this dialog describes: s.git may be replaced before the click
  // Single file: 'The file …'; several: '2 files …' / '1 file …'.
  const count = (n, single, noun) => (files.length === 1 ? single : `${n} ${noun}${n === 1 ? '' : 's'}`);

  const what = files.length === 1
    ? `"${files[0].path.split('/').pop()}"`
    : folder ? `${files.length} files in "${folder.replaceAll('/', '\\')}"` : `${files.length} files`;
  const list = files.slice(0, 12).map((f) => h('div', { class: 'undo-file' },
    h('span', { class: `status st-${f.status}` }, f.status), f.path.replaceAll('/', '\\')));
  if (files.length > 12) list.push(h('div', { class: 'dim' }, `…and ${files.length - 12} more`));

  const notes = [];
  if (reverted.length) {
    notes.push(staged
      ? `${count(reverted.length, 'The file', 'file')} will be restored to the last commit. These changes can't be recovered.`
      : `${count(reverted.length, 'The file', 'file')} will be restored to the staged version (or the last commit if nothing is staged). These changes can't be recovered.`);
  }
  if (renamed.length) notes.push(`${count(renamed.length, 'The rename', 'rename')} will be reverted to the original name.`);
  if (created.length) notes.push(`${count(created.length, 'This new file', 'new file')} will be moved to the Recycle Bin.`);
  if (alsoUnstaged.length) notes.push(`Unstaged edits to ${files.length === 1 ? 'this file' : `${alsoUnstaged.length} of these files`} will be lost as well.`);

  confirmDialog('Undo Changes',
    h('div', { class: 'undo-confirm' },
      h('div', {}, `Are you sure you want to undo changes to ${what}?`),
      h('div', { class: 'undo-list' }, list),
      notes.map((n) => h('div', { class: 'undo-note' }, n))),
    'Undo Changes', true,
    async () => {
      try {
        // Send what this dialog showed (the files, the commit, which ones had unstaged edits); the host refuses if any changed since.
        await request('git.undo', { id: s.id, staged, head, alsoUnstaged: alsoUnstaged.map((f) => f.path),
          files: files.map(({ path, origPath, status, untracked, inHead }) => ({ path, origPath, status, untracked, inHead })) });
      } catch (e) {
        s.info = { text: e.message, error: true };
        renderGit();
      }
    });
}

const joinPath = (root, rel) => root.replace(/[\\/]+$/, '') + '\\' + rel.replaceAll('/', '\\');

/** The rows of a changed-files tree. folderAction(folder, files), if given, makes a folder's hover button (Stage, Unstage). */
function treeRows(files, depth, scope, s, onOpen, rowAction, onMenu, onFolderMenu, folderAction) {
  const root = { dirs: new Map(), files: [] };
  for (const f of files) {
    const parts = f.path.split('/');
    let node = root;
    for (const part of parts.slice(0, -1)) {
      if (!node.dirs.has(part)) node.dirs.set(part, { dirs: new Map(), files: [] });
      node = node.dirs.get(part);
    }
    node.files.push(f);
  }

  const filesUnder = (node) => [...node.files, ...[...node.dirs.values()].flatMap(filesUnder)];
  const rows = [];
  const walk = (node, d, prefix) => {
    const dirs = [...node.dirs.entries()].sort((a, b) => a[0].localeCompare(b[0], undefined, { sensitivity: 'base' }));
    for (let [name, child] of dirs) {
      let full = prefix + name;
      // Compact single-child folder chains ("src\Foo\Bar"), as VS does.
      while (child.files.length === 0 && child.dirs.size === 1) {
        const [n2, c2] = [...child.dirs.entries()][0];
        name += '\\' + n2;
        full += '/' + n2;
        child = c2;
      }
      const key = `${scope}:${full}/`;
      const isCollapsed = s.collapsed.has(key);
      const folderNode = child;
      rows.push(h('div', {
        class: 'row', style: `padding-left:${d * 12}px`, title: full,
        onclick: () => { isCollapsed ? s.collapsed.delete(key) : s.collapsed.add(key); renderGit(); },
        oncontextmenu: (e) => { e.preventDefault(); onFolderMenu?.(full, filesUnder(folderNode), e); },
      }, h('span', { class: 'chev', html: icon(isCollapsed ? 'chevR' : 'chevD') }), iconEl('folder', 'ico-folder'), h('span', { class: 'label' }, name),
      folderAction && h('span', { class: 'row-actions' }, folderAction(full, filesUnder(folderNode)))));
      if (!isCollapsed) walk(child, d + 1, full + '/');
    }
    const fl = [...node.files].sort((a, b) => a.path.localeCompare(b.path, undefined, { sensitivity: 'base' }));
    for (const f of fl) {
      const fname = f.path.split('/').pop();
      const selKey = `${scope}:${f.path}`;
      const isSel = s.selectedFile === selKey;
      const statusTitle = { M: 'Modified', A: 'Added', D: 'Deleted', R: 'Renamed', U: 'Conflict' }[f.status] || f.status;
      rows.push(h('div', {
        class: `row file-${f.status}` + (isSel ? ' selected' : ''), style: `padding-left:${d * 12}px`,
        title: `${f.path}${f.origPath ? `\nRenamed from ${f.origPath}` : ''}\n${statusTitle}`,
        tabindex: '-1',
        onclick: (e) => {
          s.selectedFile = selKey;
          // Select in place (no re-render) so a following double-click lands on the same row.
          document.querySelectorAll('#gitPanel .row.selected').forEach((r) => r.classList.remove('selected'));
          e.currentTarget.classList.add('selected');
          onOpen(f, false);
        },
        ondblclick: () => onOpen(f, true),
        oncontextmenu: (e) => { e.preventDefault(); s.selectedFile = selKey; onMenu?.(f, e); },
      },
      h('span', { class: 'chev' }), iconEl('file', 'ico-file'), h('span', { class: 'label' }, fname),
      f.origPath && h('span', { class: 'hint' }, `← ${f.origPath.split('/').pop()}`),
      rowAction && h('span', { class: 'row-actions' }, rowAction(f)),
      h('span', { class: `status st-${f.status}`, title: statusTitle }, f.status)));
    }
  };
  walk(root, depth, '');
  return rows;
}

async function gitOp(s, type, paths) {
  try {
    await request(type, { id: s.id, paths });
  } catch (e) {
    s.info = { text: e.message, error: true };
    renderGit();
  }
}

// ---- Git Repository (history) view

async function renderRepo(s, body) {
  if (!s.git?.isRepo) {
    // A git error (a Git too old to run here, say) is said as it is in Git Changes, not passed off as "no repository".
    body.replaceChildren(h('div', { class: 'git-message' }, !s.git ? 'Loading…' : s.git.error ? `Git error: ${s.git.error}` : `${s.directory} is not inside a Git repository.`));
    return;
  }
  // An unborn branch has no history to load, and git log would only fail.
  if (s.git.head === '(initial)') {
    body.replaceChildren(branchLine(s), h('div', { class: 'git-message' }, 'No commits yet.'));
    return;
  }
  if (state.repoView === 'inflight') { renderInFlight(s, body); return; }
  if (state.graphScope === 'main' && !noBaseBranch(s)) { renderDrill(s, body); return; }
  // Without a base branch, the current branch's history (and a base branch appearing later, after a fetch, is noticed).
  if (state.graphScope === 'main' && s.drill.stale && !s.drill.loading) loadMainLine(s);
  // Everything and the current branch's history are different lists: one loaded for the other is asked for again.
  const wantAll = state.graphScope === 'all';
  if (s.log && s.logAll !== wantAll) s.log = null;
  // A failure is kept until the history actually changes (invalidateLog bumps logGen), so status updates don't
  // re-request a log that just failed, over and over while a session is editing files.
  if (!s.log && logFailed(s)) {
    body.replaceChildren(h('div', { class: 'git-message' }, `Could not load the history: ${s.logError.message} `,
      h('button', { class: 'btn', onclick: () => { invalidateLog(s); renderGit(); } }, 'Retry')));
    return;
  }
  if (!s.log) {
    body.replaceChildren(h('div', { class: 'git-message' }, 'Loading history…'));
    if (s.logLoading) return;   // already on its way; it renders when it arrives
    s.logLoading = true;
    const asked = s.logGen;
    let log, failure;
    try { log = await request('git.log', { id: s.id, all: wantAll }); } catch (e) { failure = e.message; } finally { s.logLoading = false; }
    const current = currentSession() === s && isTabShown('repo');
    // The history changed while loading, or the scope did: ask again
    if (s.logGen !== asked || wantAll !== (state.graphScope === 'all')) { if (current) renderGit(); return; }
    if (failure) {   // not cached as an empty history; remembered for this generation, so Retry or a real change asks again
      s.logError = { gen: asked, message: failure };
      if (current) renderGit();
      return;
    }
    s.log = log;
    s.logAll = wantAll;
    if (!current) return;
  }
  const logEl = h('div', { class: 'repo-log' });
  const outgoing = s.log.filter((c) => c.outgoing).length;
  const rows = graphLayout(s.log, state.graphScope === 'all' ? graphPinned(s.log) : null);
  const lanes = Math.min(GRAPH_MAX_LANES, Math.max(1, ...rows.map((r) => r.width)));
  // A merged branch is usually deleted, taking its badge with it: its newest commit gets its name back, from the merge.
  const mergedNames = new Map();   // a merged branch's newest commit → { name, merge }
  for (const c of s.log) {
    const src = c.parents?.length > 1 && mergeSource(c.subject);
    if (src && !mergedNames.has(c.parents[1])) mergedNames.set(c.parents[1], { name: src.branch, merge: c.sha });
  }
  const focusOn = (e, target) => { e.stopPropagation(); expandBranch(s, target); };
  const subject = (c, row) => {
    const src = c.parents?.length > 1 && mergeSource(c.subject);
    if (!src) {
      const gone = !c.refs && mergedNames.get(c.sha);
      return [gone && h('span', {
        class: 'ref-gone focusable', style: `color:var(--lane-${row.color})`, title: `${gone.name}, since merged\nClick to see this branch on its own`,
        onclick: (e) => focusOn(e, { merge: gone.merge, name: gone.name }),
      }, gone.name), h('span', { class: 'commit-subject' }, c.subject), prOf(c.subject) && h('span', { class: 'pr-num' }, `#${prOf(c.subject)}`)];
    }
    // The merge, as what it brought in: the branch in its own line's colour, and the pull request's number.
    const incoming = row.bottom[1]?.[2] ?? row.color;
    return [h('span', {
      class: 'merge-chip focusable', style: `--c:var(--lane-${incoming})`, title: `${c.subject}\nClick to see ${src.branch} on its own`,
      onclick: (e) => focusOn(e, { merge: c.sha, name: src.branch }),
    }, iconEl('merge'), 'merged ', h('b', {}, src.branch)),
    src.pr && h('span', { class: 'pr-num' }, `#${src.pr}`), h('span', { class: 'commit-subject' })];
  };
  const commitRow = (c, i) => h('div', {
    class: 'commit-row' + (c.outgoing ? ' outgoing' : '') + (s.selectedCommit === c.sha ? ' selected' : ''),
    title: `${c.subject}\n${c.author} · ${new Date(c.date).toLocaleString()}\n${c.sha}${c.outgoing ? '\nOutgoing: not pushed yet' : ''}`,
    onclick: () => selectCommit(s, c.sha),
    oncontextmenu: (e) => {
      e.preventDefault();
      showMenu(e.clientX, e.clientY, [
        { label: 'New Branch…', icon: 'newBranch', action: () => showNewBranchDialog(s, { commit: { sha: c.sha, subject: c.subject } }) },
        { label: 'Copy Commit ID', action: () => navigator.clipboard.writeText(c.sha) },
      ]);
    },
  }, h('span', { class: 'graph', style: `width:${lanes * GRAPH_LANE + 4}px`, html: graphSvg(rows[i], c) }),
  refBadges(c.refs, rows[i], (ref, name) => expandBranch(s, { ref, name })), subject(c, rows[i]),
  h('span', { class: 'commit-meta' }, `${c.author} · ${relTime(c.date)}`));

  // Branches seen in this history, for the finder: by their refs, and merged ones by the merge that brought them in.
  const refTargets = [];
  for (const c of s.log) {
    for (const r of (c.refs || '').split(', ')) {
      const full = r.replace('HEAD -> ', '');
      if (/^refs\/(heads|remotes)\//.test(full)) refTargets.push({ ref: full, name: full.replace(/^refs\/(heads|remotes)\//, '') });
    }
  }
  logEl.append(repoViewBar(wantAll ? 'Every branch and tag' : s.git.branch ? `History · ${s.git.branch}` : 'History',
    outgoing ? `${outgoing} outgoing` : null, graphScopeSwitch(s)),
  branchFinder(s, refTargets, mergedNames),
  ...s.log.map(commitRow));
  if (!s.log.length) logEl.append(h('div', { class: 'git-message' }, 'No commits yet.'));

  const details = h('div', { class: 'repo-details' });
  renderCommitDetails(s, details);
  const keep = keptScroll(body, 'graph');
  body.replaceChildren(branchLine(s), h('div', { class: 'repo-split' }, logEl, details));
  logEl.scrollTop = keep;
  logEl.dataset.view = 'graph';
}

/**
 * The graph's two scopes: Focused, the base branch's own line (main, master, develop: the bar beside it names it) with
 * the branches you open beside it; or Everything at once. Without a base branch the first is the current branch's history.
 */
function graphScopeSwitch(s) {
  const scope = (v, label, title) => h('button', { class: 'scope-btn' + (state.graphScope === v ? ' active' : ''), title, onclick: () => setGraphScope(v) }, label);
  const d = s?.drill?.data;
  const base = d?.baseBranch?.replace(/^[^/]+\//, '');
  return h('span', { class: 'scope-switch' },
    d && !d.baseTip
      ? scope('main', 'History', "There's no main or master branch: the current branch's history")
      : scope('main', 'Focused', `${base || 'The main branch'}'s own line, one row per merge, with its branches and tags: click a merge's dot to see that branch beside it`),
    scope('all', 'Everything', 'Every local and remote branch and tag at once, with where they branch off and merge'));
}

/** The base branch's line can't be drawn without a base branch: the graph shows the current branch's history instead. */
const noBaseBranch = (s) => !!s.drill?.data && !s.drill.data.baseTip;

function setGraphScope(v) {
  if (state.graphScope === v) return;
  state.graphScope = v;
  store.set('repoScope', v);
  renderGit();
}

/**
 * "Find a branch": branches by ref ({ ref, name }) and merged ones by the merge that brought them in, picked by name to
 * open in the Main graph. A name not among them is looked up as far back as main goes.
 */
function branchFinder(s, refs, mergedNames) {
  const targets = new Map();   // name → { ref } | { merge }
  for (const t of refs) if (!targets.has(t.name)) targets.set(t.name, { ref: t.ref, name: t.name });
  for (const { name, merge } of mergedNames.values()) if (!targets.has(name)) targets.set(name, { merge, name, merged: true });
  const listId = 'branchFinderList';
  const input = h('input', {
    class: 'branch-finder', placeholder: `Find a branch (${targets.size})…`, list: listId, spellcheck: 'false',
    title: 'Type a branch name and press Enter to open it beside main: its commits, where it forked and landed, and what it changes.\nMerged branches are found however long ago they landed.',
    onchange: (e) => { const t = targets.get(e.target.value.trim()); if (t) { expandBranch(s, t); e.target.value = ''; } },
    onkeydown: (e) => {
      if (e.key !== 'Enter') return;
      const q = e.target.value.trim().toLowerCase();
      const t = targets.get(e.target.value.trim()) || [...targets.values()].find((x) => x.name.toLowerCase().includes(q));
      if (q) { expandBranch(s, t || { name: e.target.value.trim() }); e.target.value = ''; }
    },
  });
  const options = [...targets.values()].sort((a, b) => (a.merged === b.merged ? a.name.localeCompare(b.name) : a.merged ? 1 : -1))
    .map((t) => h('option', { value: t.name }, t.merged ? 'merged' : ''));
  return h('div', { class: 'branch-find' }, iconEl('search'), input, h('datalist', { id: listId }, options));
}

/** Where the list was scrolled to, when it's being redrawn for the same view (a status update, a refresh). */
const keptScroll = (body, view) => { const el = body.querySelector('.repo-log'); return el?.dataset.view === view ? el.scrollTop : 0; };

/** The bar at the top of Git Repository: Graph or In flight, what the view shows, and the view's own controls. */
function repoViewBar(title, note, right) {
  const view = (v, label, tip) => h('button', {
    class: 'scope-btn' + (state.repoView === v ? ' active' : ''), title: tip,
    onclick: () => { if (state.repoView === v) return; state.repoView = v; store.set('repoView', v); renderGit(); },
  }, label);
  return h('div', { class: 'group-label repo-scope' },
    h('span', { class: 'scope-switch' },
      view('graph', 'Graph', 'The history: every commit, and where branches fork and merge'),
      view('inflight', 'In flight', 'What is being worked on beside main, and where it will collide')),
    h('span', { class: 'repo-scope-title' }, title, note ? ` · ${note}` : ''),
    right);
}

// ---- In flight
// What's being worked on beside the base branch (origin/main, say): each branch with commits main doesn't have, or with
// uncommitted changes in its worktree, with the sessions on it; which of them would conflict with main or with each
// other (merged in memory by git merge-tree, nothing touched); an order to merge them in; and what has landed on main
// since you last looked. Checked again every INFLIGHT_STALE_MS while it shows.

const INFLIGHT_STALE_MS = 20000;

async function loadInFlight(s) {
  if (s.inflightLoading || !s.git?.isRepo) return;
  s.inflightLoading = true;
  const root = s.git.root;
  try {
    const reviews = request('git.reviewSummary', { id: s.id }).catch(() => null);
    const r = await request('git.inflight', { id: s.id, seen: store.get('inflightSeen', {}) });
    if (s.git?.root !== root) return;   // the session is in another repository by now
    s.reviews = (await reviews) || s.reviews || {};
    s.reviewsAt = Date.now();
    s.inflight = r;
    s.inflightError = null;
    // A first look starts the count: nothing has "landed since you last looked" yet.
    const seen = store.get('inflightSeen', {});
    if (r.baseTip && !seen[r.repo]) { seen[r.repo] = r.baseTip; store.set('inflightSeen', seen); }
  } catch (e) {
    s.inflightError = e.message;
  } finally {
    s.inflightLoading = false;
    s.inflightAt = Date.now();
  }
  if (currentSession() === s && isTabShown('repo') && state.repoView === 'inflight') renderGit();
}

setInterval(() => {
  const s = currentSession();
  if (s && state.repoView === 'inflight' && isTabShown('repo') && document.visibilityState === 'visible'
    && !s.inflightLoading && Date.now() - (s.inflightAt || 0) >= INFLIGHT_STALE_MS) loadInFlight(s);
}, 5000);

/** The sessions working in a worktree. */
const sessionsIn = (path) => path ? [...state.byId.values()].filter((x) => x.git?.root && normPath(x.git.root) === normPath(path)) : [];

/** A branch's colour, by what its name says it is (feature/, fix/, docs/…), the same wherever it shows. */
function branchKind(name) {
  const p = name.includes('/') ? name.slice(0, name.indexOf('/')).toLowerCase() : '';
  if (['feature', 'feat'].includes(p)) return 'feature';
  if (['fix', 'bugfix', 'hotfix', 'bug'].includes(p)) return 'fix';
  if (['docs', 'doc'].includes(p)) return 'docs';
  if (['chore', 'build', 'ci', 'refactor', 'deps', 'dependabot'].includes(p)) return 'chore';
  if (['release', 'releases'].includes(p)) return 'release';
  return 'other';
}

const fileList = (files, max = 3) => files.slice(0, max).map((f) => f.split('/').pop()).join(', ') + (files.length > max ? ` and ${files.length - max} more` : '');
const plural = (n, word, many = word + 's') => `${n} ${n === 1 ? word : many}`;

/**
 * An order to merge the open branches in. Those that conflict with main need a rebase first and come last. Of the rest,
 * each step takes the branch that conflicts with the fewest of those still waiting (then one nobody's still changing,
 * then the oldest): a branch that conflicts with one merged before it needs a rebase at that point, and says so.
 */
function landingPlan(r) {
  const conflictsWith = (a, b) => r.overlaps.find((o) => (o.a === a && o.b === b) || (o.a === b && o.b === a))?.conflicts;
  const waiting = r.branches.filter((b) => b.ahead > 0 && !b.baseConflicts?.length);
  const blocked = r.branches.filter((b) => b.ahead > 0 && b.baseConflicts?.length);
  const plan = [];
  const landed = [];
  while (waiting.length) {
    const score = (b) => waiting.filter((o) => o !== b && conflictsWith(b.name, o.name)?.length).length;
    waiting.sort((a, b) => score(a) - score(b) || (a.uncommitted > 0) - (b.uncommitted > 0) || a.date.localeCompare(b.date));
    const next = waiting.shift();
    const after = landed.filter((l) => conflictsWith(next.name, l.name)?.length);
    plan.push({ branch: next, after });
    landed.push(next);
  }
  return { plan, blocked };
}

// In flight answers "what are the branches, and what can we do with them?": every branch not in main yet, grouped by
// what it needs next, each with that next step as a button. Below them, how they collide, an order to merge them in,
// and what has landed on main since you last looked.

const STALE_DAYS = 21;
const PR_LOOKUP_MS = 3 * 60_000;

/** The open pull request for a branch, looked up in the background (cached a few minutes); undefined until known. */
function branchPr(s, name) {
  s.branchPrs ??= new Map();
  const hit = s.branchPrs.get(name);
  if (hit && (hit.loading || Date.now() - hit.at < PR_LOOKUP_MS)) return hit.data;
  const entry = { loading: true, at: Date.now(), data: hit?.data };
  s.branchPrs.set(name, entry);
  request('git.branchPr', { id: s.id, branch: name })
    .then((data) => { entry.data = data || null; }, () => { entry.data = null; })
    .finally(() => {
      entry.loading = false;
      entry.at = Date.now();
      if (currentSession() === s && state.repoView === 'inflight' && isTabShown('repo')) renderGit();
    });
  return entry.data;
}

/** In flight's Push: the branch goes to the remote under its own name (`to`: origin/feature, say), never into the branch it was started from. */
async function pushBranch(s, name, to) {
  s.pushing ??= new Set();
  if (s.pushing.has(name)) return;
  s.pushing.add(name);
  renderGit();
  try {
    const out = (await request('git.pushBranch', { id: s.id, branch: name }))?.trim();
    const done = to ? `Pushed ${name} to ${to}.` : `Pushed ${name}.`;
    toast(out ? `${done}\n${out}` : done);
    s.branchPrs?.delete(name);   // a first push makes "Create pull request" the next step
  } catch (e) {
    toast(e.message, true);
  } finally {
    s.pushing.delete(name);
    s.inflightAt = 0;
    loadInFlight(s);
  }
}

// ---- Delete branch
// Any local branch can go, merged or not: the dialog says first what would be lost with it, and offers to delete its copy
// on the remote too (the last choice is remembered). A branch that's only on the remote can be deleted there.

/**
 * Whether "Also delete origin/<branch>" starts ticked: the choice remembered from the last delete, but never for the base
 * branch, nor when the remote copy is the base. Deleting origin/main takes it from everyone, so that is ticked by hand.
 */
const preTickRemoteDelete = (info, remembered) => !!remembered && !info.isBase && !info.remoteIsBase;

/**
 * Asks, then deletes a branch: a local one by its name, or with remote set, a remote one by In flight's name for it
 * ("origin/feature/x"). The host checks it again, and refuses a branch checked out in a worktree.
 */
async function deleteBranch(s, name, remote = false) {
  let info;
  try {
    info = await request('git.branchDeleteInfo', { id: s.id, branch: name, remote });
  } catch (e) {
    toast(e.message, true);
    return;
  }
  if (!info?.exists) { toast(`There's no ${remote ? 'remote' : 'local'} branch named ${name} any more.`, true); return; }
  if (info.worktree) {
    openModal('Can\'t delete branch', h('div', {}, `${name} is checked out in the worktree ${info.worktree}. Switch that worktree to another branch first.`),
      [h('button', { class: 'btn primary', onclick: closeModal }, 'OK')]);
    return;
  }
  const error = h('div', { class: 'form-error', hidden: true });
  const ok = h('button', { class: 'btn danger primary' }, remote ? 'Delete on remote' : 'Delete branch');
  let alsoRemote = null;
  // The base branch's box is never ticked for you, and ticking it there isn't remembered for other branches either.
  const remembers = !info.isBase && !info.remoteIsBase;
  const body = [];
  if (remote) {
    body.push(h('div', {}, `Delete ${info.branch} on ${info.remote}? It goes for everyone who uses ${info.remote}.`));
    if (info.isBase) body.push(h('div', { class: 'form-error' }, `${name} is the base branch: In flight, Reviews and the graph compare every branch with it.`));
    body.push(h('div', { class: info.lost ? 'form-error' : 'dim' }, info.lost
      ? `${plural(info.lost, 'commit')} on it ${info.lost === 1 ? 'is' : 'are'} on no branch you have here and would be lost, unless someone else has fetched ${info.lost === 1 ? 'it' : 'them'}.`
      : 'Every commit on it is on a branch you have here.'));
  } else {
    const base = info.baseBranch;
    // Its copy on the remote is a branch of its own name, never one it tracks under another (a fix tracking origin/develop).
    const copy = info.remote && info.remoteBranch === name && info.remoteTip ? `${info.remote}/${info.remoteBranch}` : null;
    body.push(h('div', {}, `Delete the branch ${name}?`));
    if (info.isBase) {
      body.push(h('div', { class: 'form-error' }, `${name} is the base branch: In flight, Reviews and the graph compare every branch with it. Delete it only if you mean to stop using it.`));
      body.push(h('div', { class: info.lost ? 'form-error' : 'dim' }, info.lost
        ? `${plural(info.lost, 'commit')} on it ${info.lost === 1 ? 'is' : 'are'} on no other branch and would be lost.`
        : 'Every commit on it is on another branch too.'));
    } else if (info.merged) {
      body.push(h('div', { class: 'dim' }, `It's merged into ${base}, so no commits are lost.`));
    } else if (info.lost) {
      const others = [base, copy].filter(Boolean);
      body.push(h('div', { class: 'form-error' }, `It isn't merged${base ? ` into ${base}` : ''}. ${plural(info.lost, 'commit')} on it would be lost: `
        + (others.length ? `${others.join(' and ')} ${others.length > 1 ? "don't" : "doesn't"} have ${info.lost === 1 ? 'it' : 'them'}.` : `no other branch has ${info.lost === 1 ? 'it' : 'them'}.`)));
    } else {
      // With a base, only its remote copy can be holding them; without one, they were checked against every other branch.
      body.push(h('div', { class: 'dim' }, base && copy ? `It isn't merged into ${base}, but ${copy} has all its commits.` : 'Every commit on it is on another branch too.'));
    }
    if (copy) {
      alsoRemote = h('input', { type: 'checkbox', checked: preTickRemoteDelete(info, store.get('deleteRemoteBranch', false)) });
      // Deleting the copy that keeps the commits loses them after all.
      const keeps = !info.isBase && !info.merged && !info.lost;
      const note = h('div', { class: 'form-error', hidden: true }, `Then nothing keeps its commits that ${base} doesn't have.`);
      const update = () => { note.hidden = !(keeps && alsoRemote.checked); };
      alsoRemote.addEventListener('change', update);
      update();
      body.push(h('label', { class: 'check-field' }, alsoRemote, `Also delete ${copy}`), note);
    }
  }
  body.push(error);
  ok.onclick = async () => {
    if (alsoRemote && remembers) store.set('deleteRemoteBranch', alsoRemote.checked);
    ok.disabled = true;
    ok.textContent = 'Deleting…';
    try {
      // With what the dialog showed: the host deletes on the remote only if that is still exactly what it would delete.
      const r = await request('git.deleteBranch', remote ? { id: s.id, branch: name, remote: true,
          remoteName: info.remote, remoteRef: 'refs/heads/' + info.branch, remoteTip: info.tip }
        : alsoRemote?.checked ? { id: s.id, branch: name, deleteRemote: true, tip: info.tip,
          remoteName: info.remote, remoteRef: 'refs/heads/' + info.remoteBranch, remoteTip: info.remoteTip }
        : { id: s.id, branch: name, deleteRemote: false, tip: info.tip });
      closeModal();
      if (r.remoteError) toast(`${r.message}\n${r.remoteError}`, true);
      else toast(r.message);
      branchDeleted(s, remote ? null : name, [
        ...(remote || r.remoteDeleted ? [`refs/remotes/${info.remote}/${remote ? info.branch : info.remoteBranch}`] : []),
        ...(remote ? [] : ['refs/heads/' + name])]);
    } catch (e) {
      error.hidden = false;
      error.textContent = e.message;
      ok.disabled = false;
      ok.textContent = remote ? 'Delete on remote' : 'Delete branch';
    }
  };
  openModal(remote ? 'Delete remote branch' : 'Delete branch', body, [h('button', { class: 'btn', onclick: closeModal, 'data-autofocus': true }, 'Cancel'), ok]);
}

/** A branch by its full ref: { name, remote } for refs/heads/x or refs/remotes/origin/x, else null. */
function branchOfRef(ref) {
  if (ref?.startsWith('refs/heads/')) return { name: ref.slice(11), remote: false };
  if (ref?.startsWith('refs/remotes/') && !ref.endsWith('/HEAD')) return { name: ref.slice(13), remote: true };
  return null;
}

/**
 * After a delete: everything that showed the branch asks again. Histories are dropped for each session in the repository
 * (its worktrees as In flight knows them, else every session: a dropped history only costs a reload), lanes open on the
 * deleted refs close, and so do review tabs for the branch.
 */
function branchDeleted(s, localName, refs) {
  const known = s.inflight ? new Set([s.inflight.repo, ...s.inflight.branches.map((b) => b.worktree)].filter(Boolean).map(normPath)) : null;
  const repo = s.inflight?.repo && normPath(s.inflight.repo);
  for (const x of state.byId.values()) {
    if (!x.git?.isRepo) continue;
    if (x !== s && known && !known.has(normPath(x.git.root)) && !(repo && x.inflight?.repo && normPath(x.inflight.repo) === repo)) continue;
    invalidateLog(x);
    x.inflightAt = 0;
    x.branchPrs?.delete(localName);
    if (x.drill) {
      for (const [key, e] of x.drill.expanded) if (refs.includes(e.target.ref)) { x.drill.expanded.delete(key); if (x.drill.selected === key) x.drill.selected = null; }
    }
  }
  for (const t of docs.tabs.filter((t) => isReviewTab(t) && (refs.includes(t.ref) || (localName && t.name === localName)))) closeDoc(t.key);
  loadInFlight(s);
  loadReviews(s, true);
  loadAllReviews(true);   // the Reviews tab: a deleted branch's review is done
  renderGit();
}

/** A local branch whose upstream has another name than its own: Push publishes it under its own name, and tracks that. */
const tracksAnother = (b) => !b.remote && !!b.upstream && !!b.pushTo && b.upstream !== b.pushTo;

/**
 * What a branch needs next: its group (attention, progress, stale, push, review, remote), what to say, and the one
 * action that moves it on.
 */
function branchNext(s, r, b, base) {
  const sessions = sessionsIn(b.worktree);
  const asking = sessions.find((x) => ['asking', 'attention'].includes(statusClass(x)));
  const working = sessions.find((x) => statusClass(x) === 'working');
  const days = b.date ? (Date.now() - Date.parse(b.date)) / 86_400_000 : 0;
  const goTo = (x) => ({ label: `Go to ${x.name}`, run: () => expand(x.id) });
  const show = { label: 'Show in graph', run: () => expandBranch(s, { ref: (b.remote ? 'refs/remotes/' : 'refs/heads/') + b.name, name: b.name }) };
  const pushIt = { label: s.pushing?.has(b.name) ? 'Pushing…' : 'Push', run: () => pushBranch(s, b.name, b.pushTo), busy: s.pushing?.has(b.name),
    title: b.pushTo ? `Push to ${b.pushTo}. Never forced` : 'Push. Never forced' };

  if (b.remote) return { group: 'remote', text: `Only on ${b.name.split('/')[0]}: nobody has it here`, action: show };
  if (asking) return { group: 'attention', tone: 'bad', text: `${asking.name} needs your answer`, action: goTo(asking) };
  if (b.baseConflicts?.length) {
    return { group: 'attention', tone: 'bad', text: `Conflicts with ${base} in ${fileList(b.baseConflicts)}: it needs ${base} merged in, or a rebase`,
      action: sessions[0] ? goTo(sessions[0]) : show };
  }
  if (working) return { group: 'progress', text: `${working.name} is working on it`, action: goTo(working) };
  if (b.uncommitted > 0) {
    return { group: 'progress', tone: 'warn', text: `${plural(b.uncommitted, 'file')} changed, not committed`, action: sessions[0] ? goTo(sessions[0]) : show };
  }
  if (days > STALE_DAYS && !sessions.length) return { group: 'stale', text: `No commits for ${Math.floor(days)} days`, action: show };
  if (!b.upstream) return { group: 'push', text: `Not pushed: only on this computer`, action: pushIt };
  // It tracks a branch of another name (started from origin/main, say): Push doesn't send it there.
  if (tracksAnother(b)) return { group: 'push', text: `Not pushed: it tracks ${b.upstream}, and Push sends it to ${b.pushTo} instead`, action: pushIt };
  if (b.unpushed > 0) return { group: 'push', text: `${plural(b.unpushed, 'commit')} not pushed yet`, action: pushIt };

  // Ready for review: reviewing it here comes first, then its pull request once you've approved it.
  const pr = branchPr(s, b.name);
  const rv = reviewStatus(s, b);
  const reviewIt = { label: rv.state === 'new' ? 'Review changes' : 'Review', run: () => openReview(s, 'refs/heads/' + b.name, b.name) };
  const approved = rv.state === 'approved';
  if (pr?.pr) {
    return { group: 'review', tone: 'ok', text: `${pr.pr.draft ? 'Draft pull request' : 'Pull request'} #${pr.pr.number}: ${pr.pr.title}`,
      action: approved ? { label: `Open #${pr.pr.number}`, run: () => request('openUrl', { uri: pr.pr.url }) } : reviewIt };
  }
  const clean = b.baseConflicts && !b.baseConflicts.length;
  return { group: 'review', tone: clean ? 'ok' : null, text: `Pushed${clean ? `, merges cleanly into ${base}` : ''}: ready for ${approved ? 'a pull request' : 'review'}`,
    action: !approved ? reviewIt : pr?.newUrl ? { label: 'Create pull request', run: () => request('openUrl', { uri: pr.newUrl }) } : show };
}

/** Where a branch's review stands (see ReviewService.SummariesAsync): not reviewed, reviewed, new commits since, or approved. */
function reviewStatus(s, b) {
  const rs = s.reviews?.[b.remote ? b.name.slice(b.name.indexOf('/') + 1) : b.name];
  const open = rs?.open || 0;
  if (!rs?.reviewedTip) return { state: 'none', text: 'not reviewed', open };
  if (rs.approvedTip && rs.approvedTip === rs.tip) return { state: 'approved', text: 'approved', open };
  if (rs.tip && rs.reviewedTip !== rs.tip) return { state: 'new', text: 'new commits since your review', open };
  return { state: 'reviewed', text: 'reviewed', open };
}

const IF_GROUPS = [
  ['attention', 'Needs attention'],
  ['progress', 'In progress'],
  ['push', 'Not pushed'],
  ['review', 'Ready for review'],
  ['stale', 'Stale'],
  ['remote', 'On the remote only'],
];

function renderInFlight(s, body) {
  const r = s.inflight;
  if (!r || Date.now() - (s.inflightAt || 0) >= INFLIGHT_STALE_MS) loadInFlight(s);
  const wrap = h('div', { class: 'repo-log inflight' });
  const base = r?.baseBranch || 'main';
  const done = () => {
    const keep = keptScroll(body, 'inflight');
    body.replaceChildren(branchLine(s), wrap);
    wrap.scrollTop = keep;
    wrap.dataset.view = 'inflight';
  };
  const busy = h('span', { class: 'inflight-busy' + (s.inflightLoading ? ' on' : ''), title: 'Checking…' }, iconEl('refresh'));
  if (!r) {
    wrap.append(repoViewBar('In flight', null, busy),
      h('div', { class: 'git-message' }, s.inflightError ? `Could not check the branches: ${s.inflightError}` : 'Checking the branches…'));
    return done();
  }
  if (!r.baseBranch) {
    wrap.append(repoViewBar('In flight', null, busy), h('div', { class: 'git-message' }, 'There is no main or master branch to compare the others with.'));
    return done();
  }

  const cards = r.branches.map((b) => ({ b, next: branchNext(s, r, b, base) }));
  const attention = cards.filter((x) => x.next.group === 'attention').length;
  wrap.append(repoViewBar(`${plural(r.branches.length, 'branch', 'branches')} not in ${base}`, attention ? `${attention} need${attention === 1 ? 's' : ''} attention` : null, busy));
  if (r.conflictCheck !== 'on') {
    wrap.append(h('div', { class: 'if-note' }, r.conflictCheck === 'untrusted'
      ? "Conflicts aren't checked: this repository's own settings can run programs during a merge, and it isn't trusted."
      : "Conflicts aren't checked: that needs Git 2.38 or later."));
  }
  if (!r.branches.length) {
    wrap.append(h('div', { class: 'git-message' }, `Nothing in flight: every branch is in ${base}, and no worktree has uncommitted changes.`));
  }

  const section = (title, count, ...kids) => [h('div', { class: 'if-head' }, title, count != null && h('span', { class: 'count' }, `(${count})`)), ...kids];

  // The branches, by what they need next; newest first within each group.
  for (const [group, title] of IF_GROUPS) {
    const list = cards.filter((x) => x.next.group === group).sort((a, b) => (b.b.date || '').localeCompare(a.b.date || ''));
    if (list.length) wrap.append(...section(title, list.length, ...list.map(({ b, next }) => inFlightCard(s, r, b, base, next))));
  }

  // How they collide: pairs changing the same files, those that would conflict first.
  const overlaps = r.overlaps.slice().sort((a, b) => (b.conflicts?.length || 0) - (a.conflicts?.length || 0) || b.count - a.count);
  if (overlaps.length) {
    wrap.append(...section('Collisions between branches', overlaps.length, ...overlaps.map((o) => {
      const bad = o.conflicts?.length;
      const how = bad ? ` conflict in ${fileList(o.conflicts)}`
        : o.conflicts ? ` both change ${fileList(o.files)}, but merge cleanly`
        : ` both change ${fileList(o.files)}${r.conflictCheck === 'on' ? ', not committed yet' : ''}`;
      return h('div', { class: 'if-clash' + (bad ? ' bad' : ''), title: (bad ? o.conflicts : o.files).join('\n') },
        iconEl(bad ? 'warn' : 'info'), h('b', {}, o.a), ' and ', h('b', {}, o.b), h('span', { class: 'if-files' }, how));
    })));
  }

  // An order to merge them in
  const { plan, blocked } = landingPlan(r);
  if (plan.length > 1 || blocked.length) {
    wrap.append(...section('Suggested merge order', null,
      ...plan.map(({ branch, after }, i) => h('div', { class: 'if-step' },
        h('span', { class: 'if-n' }, String(i + 1)), h('b', {}, branch.name),
        h('span', { class: 'if-files' }, after.length ? ` · rebase it after ${after.map((a) => a.name).join(' and ')} lands`
          : branch.baseConflicts ? ' · merges cleanly' : ''),
        branch.uncommitted > 0 && h('span', { class: 'if-files' }, ' · still has uncommitted changes'))),
      ...blocked.map((b) => h('div', { class: 'if-step' }, h('span', { class: 'if-n bad' }, '!'), h('b', {}, b.name),
        h('span', { class: 'if-files' }, ` · rebase it on ${base} first`)))));
  }

  // Since you last looked
  if (r.landed?.length) {
    const seen = () => { const m = store.get('inflightSeen', {}); m[r.repo] = r.baseTip; store.set('inflightSeen', m); s.inflight = { ...r, landed: [] }; renderGit(); };
    wrap.append(...section(`Landed on ${base} since you last looked`, r.landed.length,
      ...r.landed.slice(0, 8).map((c) => {
        const src = mergeSource(c.subject);
        return h('div', {
          class: 'if-landed' + (src ? ' focusable' : ''), title: `${c.subject}\n${c.author} · ${new Date(c.date).toLocaleString()}${src ? `\nClick to show ${src.branch} in the graph` : ''}`,
          onclick: src ? () => expandBranch(s, { merge: c.sha, name: src.branch }) : null,
        },
        src ? [h('span', { class: 'merge-chip', style: `--c:var(--kind-${branchKind(src.branch)})` }, iconEl('merge'), 'merged ', h('b', {}, src.branch)), src.pr && h('span', { class: 'pr-num' }, `#${src.pr}`)]
          : [h('span', { class: 'commit-subject' }, c.subject), prOf(c.subject) && h('span', { class: 'pr-num' }, `#${prOf(c.subject)}`)],
        h('span', { class: 'commit-subject' }), h('span', { class: 'commit-meta' }, `${c.author} · ${relTime(c.date)}`));
      }),
      r.landed.length > 8 && h('div', { class: 'if-more' }, `and ${r.landed.length - 8} more`),
      h('div', { class: 'if-actions' }, h('button', { class: 'btn', onclick: seen }, 'Got it'))));
  }
  return done();
}

/** A branch's card: who's on it, where it stands, what it needs next (with the button for it), and what else it offers. */
function inFlightCard(s, r, b, base, next) {
  const sessions = sessionsIn(b.worktree);
  const ref = (b.remote ? 'refs/remotes/' : 'refs/heads/') + b.name;
  const clashes = r.overlaps.filter((o) => (o.a === b.name || o.b === b.name) && o.conflicts?.length).map((o) => (o.a === b.name ? o.b : o.a));
  const pr = !b.remote && b.upstream ? s.branchPrs?.get(b.name)?.data : null;
  const rv = reviewStatus(s, b);
  const push = b.remote ? null : b.upstream && !tracksAnother(b) ? (b.unpushed ? `${b.unpushed} to push` : 'pushed') : (b.ahead ? 'not pushed' : null);
  const more = (e) => {
    e.stopPropagation();
    const rect = e.currentTarget.getBoundingClientRect();
    showMenu(rect.left, rect.bottom + 2, [
      { label: 'Review', action: () => openReview(s, ref, b.name) },
      { label: 'Show in graph', action: () => expandBranch(s, { ref, name: b.name }) },
      ...sessions.map((x) => ({ label: `Go to ${x.name}`, action: () => expand(x.id) })),
      !b.remote && (b.ahead > 0 || b.unpushed > 0) && { label: b.pushTo ? `Push to ${b.pushTo}` : 'Push', action: () => pushBranch(s, b.name, b.pushTo) },
      pr?.pr && { label: `Open pull request #${pr.pr.number}`, action: () => request('openUrl', { uri: pr.pr.url }) },
      pr && !pr.pr && { label: 'Create pull request', action: () => request('openUrl', { uri: pr.newUrl }) },
      '-',
      { label: 'Copy branch name', action: () => navigator.clipboard.writeText(b.name) },
      b.remote ? { label: 'Delete on remote…', danger: true, action: () => deleteBranch(s, b.name, true) }
        : { label: 'Delete branch…', danger: true, action: () => deleteBranch(s, b.name) },
    ]);
  };
  return h('div', { class: `if-card kind-${branchKind(b.name)}` },
    h('div', { class: 'if-line' },
      h('button', { class: 'if-name focusable', title: `${b.name}${b.worktree ? `\nChecked out in ${b.worktree}` : ''}\nClick to show it in the graph`,
        onclick: () => expandBranch(s, { ref, name: b.name }) }, b.name),
      ...sessions.map((x) => h('button', { class: 'if-session', title: `${x.name}: ${statusText(x)}\nClick to go to it`, onclick: () => { revealSession(x); expand(x.id); } }, statusDot(x), x.name)),
      !sessions.length && b.worktree && h('span', { class: 'if-dim', title: b.worktree }, b.worktree.split(/[\\/]/).pop()),
      h('span', { class: 'if-spacer' }),
      h('button', { class: 'icon-btn if-more-btn', title: 'More', onclick: more, html: icon('more') })),
    h('div', { class: 'if-line if-next' },
      h('span', { class: 'if-status' + (next.tone ? ' ' + next.tone : '') }, next.text),
      next.action && h('button', { class: 'btn if-action' + (next.group === 'push' || next.group === 'review' ? ' primary' : ''), disabled: !!next.action.busy,
        title: next.action.title, onclick: next.action.run }, next.action.label),
      // Any branch with work of its own can be reviewed, whatever it needs next.
      b.ahead > 0 && !/^Review/.test(next.action?.label || '') && h('button', {
        class: 'btn if-action', title: 'Its changes file by file: tick them off, and comment for the agent working on it',
        onclick: () => openReview(s, ref, b.name),
      }, rv.state === 'new' ? 'Review changes' : 'Review')),
    h('div', { class: 'if-line if-meta' },
      h('span', { title: `${plural(b.ahead, 'commit')} ${base} doesn't have; ${plural(b.behind, 'commit')} on ${base} it doesn't have` }, `↑${b.ahead} ↓${b.behind}`),
      b.files > 0 && h('span', {}, plural(b.files, 'file')),
      b.uncommitted > 0 && next.group !== 'progress' && h('span', { class: 'if-warnish' }, `${b.uncommitted} uncommitted`),
      push && next.group !== 'push' && h('span', {}, push),
      pr?.pr && next.group !== 'review' && h('span', { class: 'pr-num' }, `#${pr.pr.number}`),
      rv.state !== 'none' && h('button', { class: 'if-review ' + rv.state, title: 'Open its review', onclick: () => openReview(s, ref, b.name) },
        rv.text, rv.open ? ` · ${plural(rv.open, 'open comment')}` : ''),
      b.date && h('span', { class: 'if-dim', title: b.subject }, `last commit ${relTime(b.date)}`)),
    clashes.length > 0 && h('div', { class: 'if-line if-bad' }, iconEl('warn'), `conflicts with ${clashes.join(', ')}`));
}

// ---- The Main graph: main's own line, drilled into branch by branch
// Shows only the base branch's own line (its first parents: one row per merge) until you ask for more. Clicking a
// merge's dot opens the branch it brought in as a lane beside main, with its own commits; a branch merged into that
// one opens the same way. Once a branch is open, the stretches of main between what matters to the open branches
// (where they forked, took main in, and landed) fold into one row each, which unfold on a click. Branches not merged
// yet are one row each at the date of their newest commit, which opens in place; the current branch starts open.

const DRILL_PAGE = 300;

function drillState(s) {
  s.drill ??= { count: DRILL_PAGE, data: null, loading: false, error: null, stale: false, expanded: new Map(), unfolded: new Set(),
    selected: null, nextColor: 1, autoOpened: false };
  return s.drill;
}

/** Commits main has to reach for the open lanes to join it: where each forked, took main in, and landed. */
function drillInclude(dr) {
  const list = [];
  for (const e of dr.expanded.values()) {
    const d = e.data;
    if (!d) continue;
    if (d.fork) list.push(d.fork.sha);
    if (d.landed) list.push(d.landed.sha);
    for (const c of d.commits) if (c.fromBase) list.push(c.parents[1]);
  }
  return list;
}

async function loadMainLine(s) {
  const dr = drillState(s);
  if (dr.loading) return;
  dr.loading = true;
  const root = s.git?.root;
  const refresh = dr.stale;
  try {
    // A refresh asks again for the open branches shown too: they may have new commits.
    if (refresh) {
      await Promise.all([...dr.expanded.values()].filter((e) => e.target.ref && e.data).map(async (e) => {
        try { e.data = await request('git.focus', { id: s.id, ref: e.target.ref }); } catch { /* keeps what it had */ }
      }));
    }
    const data = await request('git.mainline', { id: s.id, count: dr.count, include: drillInclude(dr) });
    if (s.git?.root !== root) return;
    dr.data = data;
    dr.error = null;
    dr.stale = false;
  } catch (e) {
    dr.error = e.message;
  } finally {
    dr.loading = false;
  }
  if (currentSession() === s) renderGit();
}

/**
 * Opens a branch as a lane in the Main graph, from anywhere (a merge's dot, an open branch, the finder, In flight):
 * target is { ref, name } for a branch that exists, { merge, name } for one brought in by that merge, or { name } alone.
 * select: show its summary in the details below; scroll: bring its newest commit into view.
 */
async function expandBranch(s, target, { select = true, scroll = true } = {}) {
  const dr = drillState(s);
  const key = target.merge || target.ref || 'name:' + target.name;
  if (state.graphScope !== 'main') setGraphScope('main');
  if (state.repoView !== 'graph') { state.repoView = 'graph'; store.set('repoView', 'graph'); }
  if (!isTabShown('repo') && gitTabOn('repo')) openDockTab('repo');
  let e = dr.expanded.get(key);
  if (!e) {
    e = { key, target, name: target.name, data: null, error: null, color: dr.nextColor };
    dr.nextColor = dr.nextColor % 7 + 1;   // lanes 1–7; main is 0
    dr.expanded.set(key, e);
  }
  if (select) { dr.selected = key; s.selectedCommit = null; s.commitInfo = null; }
  renderGit();
  if (!e.data && !e.loading) {
    e.loading = true;
    try {
      e.data = await request('git.focus', { id: s.id, ref: target.ref || null, merge: target.merge || null, name: target.ref || target.merge ? null : target.name });
    } catch (err) {
      e.error = err.message;
      dr.expanded.delete(key);
      if (dr.selected === key) dr.selected = null;
      toast(`Couldn't show ${target.name}: ${err.message}`, true);
    } finally {
      e.loading = false;
    }
    // Main has to reach where it forked and landed for its lane to join up.
    const have = new Set((dr.data?.commits || []).map((c) => c.sha));
    if (e.data && drillInclude(dr).some((sha) => !have.has(sha))) await loadMainLine(s);
  }
  if (currentSession() === s) renderGit();
  if (scroll && e.data) requestAnimationFrame(() => document.querySelector(`.repo-log.drill [data-sha="${e.data.commits[0]?.sha}"]`)?.scrollIntoView({ block: 'center' }));
}

function collapseBranch(s, key) {
  const dr = drillState(s);
  dr.expanded.delete(key);
  if (dr.selected === key) dr.selected = null;
  renderGit();
}

/**
 * Keeps the row that was clicked where it is on screen while the graph changes around it (rows opening or folding above
 * it would otherwise push it away): the first of shas still shown, held through every redraw until change finishes.
 */
async function keepInPlace(s, shas, change) {
  const dr = drillState(s);
  const list = document.querySelector('.repo-log.drill');
  const row = list && shas.filter(Boolean).map((sha) => list.querySelector(`[data-sha="${CSS.escape(sha)}"]`)).find(Boolean);
  const anchor = row ? { shas: shas.filter(Boolean), offset: row.getBoundingClientRect().top - list.getBoundingClientRect().top } : null;
  dr.anchor = anchor;
  try { await change(); } finally { if (dr.anchor === anchor) dr.anchor = null; }
}

/** Puts the anchored row back where it was, after a redraw. */
function applyAnchor(dr, list) {
  const a = dr.anchor;
  if (!a) return;
  const row = a.shas.map((sha) => list.querySelector(`[data-sha="${CSS.escape(sha)}"]`)).find(Boolean);
  if (row) list.scrollTop += row.getBoundingClientRect().top - list.getBoundingClientRect().top - a.offset;
}

/** A branch's prefix for the Main graph's filter: "feature/" for feature/x (or origin/feature/x), "" for none. */
function branchPrefix(b) {
  const name = b.ref?.startsWith('refs/remotes/') ? b.name.slice(b.name.indexOf('/') + 1) : b.name;
  const i = name.indexOf('/');
  return i > 0 ? name.slice(0, i + 1) : '';
}

/** Opens these open branches (by default every one not merged into main yet) from one request, then has main reach where they all fork. */
async function expandAll(s, branches = null) {
  const dr = drillState(s);
  const todo = (branches || dr.data?.open || []).filter((b) => !dr.expanded.has(b.ref)).map((b) => {
    const e = { key: b.ref, target: { ref: b.ref, name: b.name }, name: b.name, data: null, error: null, color: dr.nextColor, loading: true };
    dr.nextColor = dr.nextColor % 7 + 1;
    dr.expanded.set(b.ref, e);
    return e;
  });
  if (!todo.length) return;
  renderGit();
  const root = s.git?.root;
  let found = {}, error = null;
  try { found = await request('git.focusMany', { id: s.id, refs: todo.map((e) => e.target.ref) }); }
  catch (err) { error = err.message; }
  const failed = [];
  for (const e of todo) {
    e.loading = false;
    e.data = found[e.target.ref] || null;
    if (!e.data) { if (dr.expanded.get(e.key) === e) dr.expanded.delete(e.key); if (dr.selected === e.key) dr.selected = null; failed.push(e.name); }
  }
  if (s.git?.root !== root) return;
  if (failed.length) toast(`Couldn't show ${failed.join(', ')}${error ? `: ${error}` : ''}`, true);
  const have = new Set((dr.data?.commits || []).map((c) => c.sha));
  if (drillInclude(dr).some((sha) => !have.has(sha))) await loadMainLine(s);
  else if (currentSession() === s) renderGit();
}

/** Hides every open lane, and folds main back up. */
function collapseAll(s) {
  const dr = drillState(s);
  dr.expanded.clear();
  dr.unfolded.clear();
  dr.selected = null;
  renderGit();
}

/** A pull request's number, from a merge's message or a squash merge's "(#123)". */
const prOf = (subject) => mergeSource(subject)?.pr || /\(#(\d+)\)\s*$/.exec(subject || '')?.[1] || null;

/**
 * The Main graph's rows, in an order the graph can draw (children before parents; otherwise newest first), each with
 * its parents among those shown. A parent that isn't shown is replaced by the nearest one that is: a folded stretch of
 * main stands for all its commits.
 */
function drillGraph(dr, stubs = []) {
  const main = dr.data.commits;
  const open = [...dr.expanded.values()].filter((e) => e.data);
  const lineOf = new Map();   // a lane's commit → its lane
  for (const e of open) for (const c of e.data.commits) if (!lineOf.has(c.sha)) lineOf.set(c.sha, e);
  const landedBy = new Map(open.filter((e) => e.data.landed).map((e) => [e.data.landed.sha, e]));

  // What stays on main one by one once lanes are open: where they forked, took main in, and landed.
  const events = new Map();   // sha → notes
  const note = (sha, text) => { if (sha) events.set(sha, [...(events.get(sha) || []), text]); };
  for (const e of open) {
    const d = e.data;
    note(d.landed?.sha, null);
    note(d.fork?.sha, null);   // its line curving in says so
    for (const c of d.commits) if (c.fromBase) note(c.parents[1], `${e.name} took main in here`);
  }
  const nodeOfMain = new Map();
  const unfolded = new Map();   // the newest commit of an unfolded stretch → { key, count }
  const folds = new Map();
  let run = [];
  const flush = () => {
    const key = open.length && run.length > 2 ? 'fold:' + run[0].sha : null;   // nothing open: nothing folds
    if (key && !dr.unfolded.has(key)) { for (const c of run) nodeOfMain.set(c.sha, key); folds.set(key, run); }
    else {
      for (const c of run) nodeOfMain.set(c.sha, c.sha);
      if (key) unfolded.set(run[0].sha, { key, count: run.length });
    }
    run = [];
  };
  for (const c of main) { if (events.has(c.sha)) { flush(); nodeOfMain.set(c.sha, c.sha); } else run.push(c); }
  flush();

  const visible = (sha) => nodeOfMain.get(sha) ?? (lineOf.has(sha) ? sha : null);
  const shown = new Map();
  const add = (node) => { node.parents = [...new Set(node.parents.filter((p) => p && p !== node.sha))]; shown.set(node.sha, node); };
  main.forEach((c, i) => {
    const id = nodeOfMain.get(c.sha);
    let next = null;
    for (let k = i + 1; k < main.length && !next; k++) if (nodeOfMain.get(main[k].sha) !== id) next = nodeOfMain.get(main[k].sha);
    if (id !== c.sha) {
      if (!shown.has(id)) add({ sha: id, kind: 'fold', members: folds.get(id), date: c.date, parents: [next] });
      return;
    }
    add({ sha: c.sha, kind: 'main', commit: c, date: c.date, parents: [next, landedBy.get(c.sha)?.data.commits[0]?.sha],
      notes: (events.get(c.sha) || []).filter(Boolean), refold: unfolded.get(c.sha) });
  });
  for (const e of open) {
    const commits = e.data.commits;
    commits.forEach((c, i) => {
      if (lineOf.get(c.sha) !== e) return;
      const first = i + 1 < commits.length ? commits[i + 1].sha : visible(c.parents[0]);
      const second = c.parents.length < 2 ? null : landedBy.get(c.sha)?.data.commits[0]?.sha ?? (c.fromBase ? visible(c.parents[1]) : null);
      add({ sha: c.sha, kind: 'line', line: e, commit: c, date: c.date, parents: [first, second], tip: i === 0 });
    });
  }
  // A branch not open yet: one row at its newest commit's date, with no line (it takes a free column for its dot).
  for (const b of stubs) add({ sha: 'stub:' + b.ref, kind: 'stub', branch: b, date: b.date, parents: [] });

  const children = new Map([...shown.keys()].map((k) => [k, 0]));
  for (const n of shown.values()) for (const p of n.parents) if (children.has(p)) children.set(p, children.get(p) + 1);
  const time = (n) => Date.parse(n.date) || 0;
  const ready = [...shown.values()].filter((n) => children.get(n.sha) === 0);
  const nodes = [];
  while (ready.length) {
    let best = 0;
    for (let k = 1; k < ready.length; k++) if (time(ready[k]) > time(ready[best])) best = k;
    const n = ready.splice(best, 1)[0];
    nodes.push(n);
    for (const p of n.parents) if (children.has(p)) { children.set(p, children.get(p) - 1); if (children.get(p) === 0) ready.push(shown.get(p)); }
  }
  const pinned = nodes.find((n) => n.kind === 'main' || n.kind === 'fold')?.sha ?? null;
  const colorOf = (sha) => { const n = shown.get(sha); return !n ? null : n.kind === 'line' ? n.line.color : n.kind === 'stub' ? 'stub' : 0; };
  return { nodes, rows: graphLayout(nodes.map((n) => ({ sha: n.sha, parents: n.parents, fold: n.kind === 'fold' })), pinned, colorOf) };
}

function renderDrill(s, body) {
  const dr = drillState(s);
  if ((!dr.data || dr.stale) && !dr.loading && !dr.error) loadMainLine(s);
  const list = h('div', { class: 'repo-log drill' });
  const d = dr.data;
  const base = d?.baseBranch || 'main';
  list.append(repoViewBar(d ? `${base} · ${plural(d.commits.length, 'commit')}${d.more ? '+' : ''}` : 'Main', null, graphScopeSwitch(s)));
  const finish = () => {
    const details = h('div', { class: 'repo-details' });
    const sel = dr.selected && dr.expanded.get(dr.selected);
    if (sel) renderBranchDetails(s, details, sel, base); else renderCommitDetails(s, details);
    const keep = keptScroll(body, 'drill');
    body.replaceChildren(branchLine(s), h('div', { class: 'repo-split' }, list, details));
    list.scrollTop = keep;
    list.dataset.view = 'drill';
    applyAnchor(dr, list);
    // Scrolling yourself lets go of a row being held in place.
    for (const ev of ['wheel', 'keydown', 'pointerdown']) list.addEventListener(ev, () => { dr.anchor = null; }, { passive: true });
  };
  if (!d) {
    list.append(h('div', { class: 'git-message' }, dr.error ? `Could not load ${base}: ${dr.error} ` : 'Loading…',
      dr.error && h('button', { class: 'btn', onclick: () => { dr.error = null; loadMainLine(s); } }, 'Retry')));
    return finish();
  }
  if (!d.baseTip) { renderGit(); return; }   // no base branch: the current branch's history shows instead

  // The current branch starts open, once.
  if (!dr.autoOpened) {
    dr.autoOpened = true;
    const branch = s.git.branch;
    const localBase = base.replace(/^[^/]+\//, '');
    if (branch && !branch.startsWith('(') && branch !== base && branch !== localBase) {
      setTimeout(() => expandBranch(s, { ref: 'refs/heads/' + branch, name: branch }, { select: false, scroll: false }));
    }
  }

  // Finding a branch, and the branches still open
  const mergedNames = new Map();
  for (const c of d.commits) {
    const src = c.parents.length > 1 && mergeSource(c.subject);
    if (src && !mergedNames.has(c.parents[1])) mergedNames.set(c.parents[1], { name: src.branch, merge: c.sha });
  }
  list.append(branchFinder(s, d.open.map((b) => ({ ref: b.ref, name: b.name })), mergedNames));

  // The branches not open yet sit among main's commits by the date of their newest commit, one folded row each, so
  // opening one grows its line down from where it already is. Prefixes (feature/, fix/, dependabot/…) can be hidden.
  const hidden = new Set(store.get('drillHiddenPrefixes', []) || []);
  const prefixes = new Map();
  for (const b of d.open) { const p = branchPrefix(b); prefixes.set(p, (prefixes.get(p) || 0) + 1); }
  // A branch still being read keeps its folded row (with a spinner) until its line can take its place.
  const closed = d.open.filter((b) => !dr.expanded.get(b.ref)?.data && !hidden.has(branchPrefix(b)));
  // Branches older than the commits read so far show once they are (Show older commits).
  const oldest = d.more && d.commits.length ? Date.parse(d.commits[d.commits.length - 1].date) : -Infinity;
  const stubs = closed.filter((b) => (Date.parse(b.date) || 0) >= oldest);
  const busy = [...dr.expanded.values()].some((e) => e.loading);
  const showing = d.open.length - d.open.filter((b) => !dr.expanded.has(b.ref)).length;
  const togglePrefix = (p) => {
    const next = new Set(hidden);
    if (next.has(p)) next.delete(p); else next.add(p);
    store.set('drillHiddenPrefixes', [...next]);
    renderGit();
  };
  list.append(h('div', { class: 'drill-tools' },
    d.open.length > 0 && h('span', { class: 'if-dim drill-open-count' }, plural(d.open.length, 'open branch', 'open branches'),
      showing ? ` · ${showing} showing` : ''),
    // One chip per prefix, most branches first; the plain ones last.
    prefixes.size > 1 && h('span', { class: 'prefix-chips' }, ...[...prefixes].sort((a, b) => (a[0] === '' ? 1 : b[0] === '' ? -1 : b[1] - a[1]))
      .map(([p, n]) => h('button', {
        class: 'prefix-chip' + (hidden.has(p) ? ' off' : ''), 'aria-pressed': String(!hidden.has(p)),
        title: `${hidden.has(p) ? 'Show' : 'Hide'} the ${plural(n, 'open branch', 'open branches')} ${p ? `named ${p}…` : 'with no prefix'}`,
        onclick: () => togglePrefix(p),
      }, p || 'other', h('span', { class: 'prefix-count' }, String(n))))),
    h('span', { class: 'drill-tools-gap' }),
    h('span', { class: 'scope-switch scope-actions' },
      h('button', {
        class: 'scope-btn', disabled: !stubs.length || busy,
        title: stubs.length ? `Show the ${plural(stubs.length, 'branch', 'branches')} listed beside ${base}` : `Every branch listed is showing`,
        onclick: () => expandAll(s, stubs),
      }, busy ? 'Expanding…' : 'Expand all'),
      h('button', {
        class: 'scope-btn', disabled: !dr.expanded.size && !dr.unfolded.size,
        title: `Hide every branch and fold ${base} back up`,
        onclick: () => collapseAll(s),
      }, 'Collapse all'))));

  const g = drillGraph(dr, stubs);
  const lanes = Math.min(GRAPH_MAX_LANES, Math.max(1, ...g.rows.map((r) => r.width)));
  const expandedFiles = [...dr.expanded.values()].filter((e) => e.data).map((e) => ({ e, files: new Set(e.data.files.map((f) => f.path)) }));
  list.append(...g.nodes.map((n, i) => drillRow(s, dr, n, g.rows[i], lanes, base, expandedFiles)));
  drillHover(s, dr, list);
  if (d.more) {
    const later = closed.length - stubs.length;
    list.append(h('div', { class: 'if-actions drill-more' }, h('button', {
      class: 'btn', onclick: () => { dr.count += DRILL_PAGE; loadMainLine(s); },
    }, `Show ${DRILL_PAGE} older commits on ${base}`, later ? ` (and ${plural(later, 'open branch', 'open branches')})` : '')));
  }
  return finish();
}

/**
 * The branches and tags at these commits, as git log --decorate=full writes them (for refBadges): the current branch
 * marked HEAD, tags marked tag:, and any ref in skip left out (a lane's own branch, which its name badge already shows).
 */
function drillRefs(s, dr, shas, skip = null) {
  const refs = dr.data?.refs;
  if (!refs) return null;
  const head = s.git?.branch ? 'refs/heads/' + s.git.branch : null;
  // The skipped branch's remote copies go with it (origin/x beside x).
  const name = skip?.replace(/^refs\/(heads|remotes\/[^/]+)\//, '');
  const skipped = (r) => !!skip && (r === skip || (r.startsWith('refs/remotes/') && r.replace(/^refs\/remotes\/[^/]+\//, '') === name));
  const list = shas.flatMap((sha) => refs[sha] || []).filter((r) => !skipped(r))
    .map((r) => (r === head ? 'HEAD -> ' + r : r.startsWith('refs/tags/') ? 'tag: ' + r : r));
  return list.length ? list.join(', ') : null;
}

/**
 * A branch not merged into main and not open yet: one row at the date of its newest commit, folded to a grey ring with
 * a plus. The dot (or the row) opens it as a line, whose newest commit stays where the row was.
 */
function drillStub(s, dr, n, row, lanes, base) {
  const b = n.branch;
  const fork = b.fork && dr.data.commits.find((c) => c.sha === b.fork);
  const pr = fork && prOf(fork.subject);
  const loading = !!dr.expanded.get(b.ref)?.loading;
  const open = (select) => { if (!loading) dr.hoverMute = b.tip; if (!loading) keepInPlace(s, [b.tip], () => expandBranch(s, { ref: b.ref, name: b.name }, { select, scroll: false })); };
  const what = [b.ahead != null && plural(b.ahead, 'commit'), pr ? `from #${pr}` : fork ? `from ${base} ${relTime(fork.date)}` : null].filter(Boolean).join(' · ');
  return h('div', {
    class: 'commit-row drill-stub', 'data-sha': b.tip,
    title: `${b.name}\n${b.subject}\nNot merged into ${base} yet\nClick to show its commits beside ${base}`,
    onclick: () => open(true),
  },
  h('span', { class: 'graph' + (loading ? '' : ' drill-dot'), style: `width:${lanes * GRAPH_LANE + 4}px`, 'data-cols': laneCols(row),
    html: graphSvg(row, { parents: [], expand: loading ? 'loading' : 'stub' }),
    title: loading ? `Reading ${b.name}…` : `Click the dot to show ${b.name}`, onclick: (e) => { e.stopPropagation(); open(false); } }),
  refBadges(drillRefs(s, dr, [b.tip]), null, (ref, name) => expandBranch(s, { ref, name })) || h('span', { class: 'ref plain' }, b.name),
  h('span', { class: 'commit-subject' }, b.subject),
  what && h('span', { class: 'if-dim drill-stub-what' }, what),
  h('span', { class: 'commit-meta' }, relTime(b.date)));
}

/**
 * Following a branch in the Main graph: pointing at a row keeps its line and commits at full strength, main faintly,
 * and fades the rest; a + that opens a branch not shown yet doesn't, and nor does the row just opened or closed until
 * the pointer moves to another. Lines are told apart by colour (each open branch has its own).
 */
function drillHover(s, dr, list) {
  let current = null;
  const apply = (target) => {
    if ((target?.key ?? null) === current) return;
    current = target?.key ?? null;
    for (const r of list.querySelectorAll('.commit-row.hl-row')) r.classList.remove('hl-row');
    list.classList.toggle('hl', !!target);
    if (!target) { delete list.dataset.hl; return; }
    list.dataset.hl = target.lane;
    for (const r of target.rows || list.querySelectorAll(`.commit-row[data-lane="${target.lane}"]`)) r.classList.add('hl-row');
  };
  // Only the graph itself or a branch badge follows a branch, after a moment, so reading down the messages or passing
  // over the graph on the way somewhere doesn't keep dimming everything. In the graph it's the line under the pointer
  // (by its column), not just the row's own dot.
  let timer = 0;
  const later = (target) => {
    if ((target?.key ?? null) === current) { clearTimeout(timer); return; }
    clearTimeout(timer);
    timer = setTimeout(() => apply(target), target ? 120 : 60);
  };
  const follow = (ev) => {
    const spot = ev.target.closest?.('.graph, .ref');
    const row = spot?.closest('.commit-row');
    if (!row || !list.contains(row)) { later(null); return; }
    // The row whose dot was just clicked to open or close a branch: nothing until the pointer has left it.
    if (dr.hoverMute) {
      if (row.dataset.sha === dr.hoverMute) { later(null); return; }
      dr.hoverMute = null;
    }
    if (spot.classList.contains('graph')) {
      const col = Math.floor((ev.clientX - spot.getBoundingClientRect().left - 2) / GRAPH_LANE);
      const lane = (spot.dataset.cols || '').split(',')[col];
      // An empty column, or a + that opens a branch not shown yet (a folded branch, a merge's): nothing to follow.
      if (!lane || lane === 'stub' || (spot.dataset.expand === 'closed' && String(col) === spot.dataset.col)) { later(null); return; }
      later({ key: 'l' + lane, lane });
      return;
    }
    // A branch badge: the line it's on, unless it's a folded branch's.
    if (row.classList.contains('drill-stub') || row.dataset.lane == null) { later(null); return; }
    later({ key: 'l' + row.dataset.lane, lane: row.dataset.lane });
  };
  list.addEventListener('mouseover', follow);
  list.addEventListener('mousemove', (ev) => { if (ev.target.closest?.('.graph')) follow(ev); });
  list.addEventListener('mouseleave', () => later(null));
  apply(null);
}

/** Which line runs through each column of a graph row ("1,,3": column 0 is lane colour 1, column 1 empty…), for following the one under the pointer. */
function laneCols(row) {
  const cols = [];
  for (const [a, b, color] of [...row.top, ...row.bottom]) { cols[a] ??= color; cols[b] ??= color; }
  cols[row.col] = row.color;
  return Array.from(cols, (c) => (c == null ? '' : String(c))).join(',');
}

/** One row of the Main graph. */
function drillRow(s, dr, n, row, lanes, base, expandedFiles) {
  if (n.kind === 'stub') return drillStub(s, dr, n, row, lanes, base);
  const c = n.commit;
  const badges = (shas, skip, lineRow = row) => refBadges(drillRefs(s, dr, shas, skip), lineRow, (ref, name) => expandBranch(s, { ref, name }));
  const meta = (date, author) => h('span', { class: 'commit-meta' }, author ? `${author} · ${relTime(date)}` : relTime(date));
  const prChip = (pr) => pr && h('span', { class: 'pr-num' }, `#${pr}`);
  const src = c && c.parents.length > 1 && mergeSource(c.subject);
  // A merge's dot opens (or hides) the branch it brought in.
  const key = c?.sha;
  const opens = src && key && !(n.kind === 'line' && c.fromBase);
  const isOpen = opens && dr.expanded.has(key);
  const loading = isOpen && !!dr.expanded.get(key).loading;
  const graph = h('span', {
    class: 'graph' + (opens && !loading ? ' drill-dot' : ''), style: `width:${lanes * GRAPH_LANE + 4}px`, 'data-cols': laneCols(row),
    'data-col': row.col, 'data-expand': opens ? (isOpen && !loading ? 'open' : 'closed') : null,
    html: graphSvg(row, { parents: n.parents, fold: n.kind === 'fold', expand: opens ? (loading ? 'loading' : isOpen ? dr.expanded.get(key).color : 'closed') : null }),
    title: opens ? (loading ? `Reading ${src.branch}…` : `Click the dot to ${isOpen ? 'hide' : 'show'} ${src.branch}`) : null,
    onclick: opens ? (e) => {
      e.stopPropagation();
      if (loading) return;
      dr.hoverMute = n.sha;
      keepInPlace(s, [n.sha], () => (isOpen ? collapseBranch(s, key) : expandBranch(s, { merge: key, name: src.branch }, { scroll: false })));
    } : null,
  });
  const select = c ? () => { dr.selected = null; selectCommit(s, c.sha); } : null;
  const rowEl = (cls, content, onclick = select, title = c ? `${c.subject}\n${c.author} · ${new Date(c.date).toLocaleString()}\n${c.sha}` : null) =>
    h('div', { class: 'commit-row ' + cls + (c && s.selectedCommit === c.sha && !dr.selected ? ' selected' : ''), title, onclick, 'data-sha': n.sha, 'data-lane': row.color }, graph, content);
  const mergeChip = (name, color) => h('span', { class: 'merge-chip', style: `--c:${color}` }, iconEl('merge'), 'merged ', h('b', {}, name));

  if (n.kind === 'fold') {
    const m = n.members;
    const prs = m.filter((x) => x.parents.length > 1).length;
    const touching = m.filter((x) => expandedFiles.some(({ files }) => x.files.some((f) => files.has(f))));
    const first = m[m.length - 1], last = m[0];
    const day = (iso) => new Date(iso).toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
    const range = day(first.date) === day(last.date) ? day(last.date) : `${day(first.date)} – ${day(last.date)}`;
    return rowEl('focus-fold', [
      h('span', { class: 'chev', html: icon('chevR') }),
      // Tags and branches on the folded commits show here, plain, so a release inside a fold isn't lost.
      badges(m.map((x) => x.sha), null, null),
      h('span', { class: 'commit-subject' }, `${plural(m.length, 'commit')} on ${base}`, prs ? ` · ${plural(prs, 'PR')}` : '', h('span', { class: 'if-dim' }, ` · ${range}`)),
      touching.length > 0 && h('span', { class: 'focus-overlap', title: touching.map((x) => x.subject).join('\n') }, iconEl('warn'), `${touching.length} touched open lanes' files`)],
    () => keepInPlace(s, [n.sha, m[0].sha], () => { dr.unfolded.add(n.sha); renderGit(); }),
    `${m.slice(0, 12).map((x) => x.subject).join('\n')}${m.length > 12 ? `\n… and ${m.length - 12} more` : ''}\n\nClick to unfold`);
  }

  if (n.kind === 'main') {
    const landing = [...dr.expanded.values()].find((e) => e.data?.landed?.sha === c.sha);
    const overlaps = landing ? [] : expandedFiles.filter(({ e, files }) => c.files.some((f) => files.has(f))).map(({ e }) => e.name);
    return rowEl('focus-main', [
      n.refold && h('button', { class: 'focus-refold', title: `Fold these ${n.refold.count} commits on ${base} back into one`,
        onclick: (e) => { e.stopPropagation(); keepInPlace(s, [n.sha, n.refold.key], () => { dr.unfolded.delete(n.refold.key); renderGit(); }); } }, iconEl('chevU'), 'fold'),
      badges([c.sha]),
      src ? [mergeChip(src.branch, isOpen ? `var(--lane-${dr.expanded.get(key).color})` : 'var(--text-dim)'), prChip(src.pr), h('span', { class: 'commit-subject' })]
        : [h('span', { class: 'commit-subject' }, c.subject), prChip(prOf(c.subject))],
      n.notes.length > 0 && h('span', { class: 'focus-note' }, n.notes.join(' · ')),
      overlaps.length > 0 && h('span', { class: 'focus-overlap', title: `Changes files that ${overlaps.join(' and ')} change${overlaps.length > 1 ? '' : 's'} too` }, iconEl('warn'), overlaps.join(', ')),
      meta(c.date, c.author)]);
  }

  // A lane's commit: its PR (from where it landed) beside each, its name on the newest.
  const e = n.line;
  const pr = e.data.landed ? prOf(e.data.landed.subject) : null;
  return rowEl('focus-mine', [
    n.tip && h('span', {
      class: 'ref own focusable' + (dr.selected === e.key ? ' selected-branch' : ''), style: `--c:var(--lane-${e.color})`,
      title: `${e.name}\nClick for its summary and what it changes`,
      onclick: (ev) => { ev.stopPropagation(); dr.selected = e.key; s.selectedCommit = null; renderGit(); },
    }, e.name, h('button', {
      class: 'ref-close', title: `Hide ${e.name}`, html: icon('close'),
      // Its rows go: an open branch folds back to one row where its newest commit was; a merged one leaves where it
      // landed or forked from main where it is.
      onclick: (ev) => { ev.stopPropagation(); dr.hoverMute = e.data.commits[0]?.sha; keepInPlace(s, [e.data.landed ? null : e.data.commits[0]?.sha, e.data.landed?.sha, e.data.fork?.sha], () => collapseBranch(s, e.key)); },
    })),
    // Other branches and tags on this commit (on the tip, the lane's own branch is the name badge already).
    badges([c.sha], n.tip ? e.target.ref : null),
    c.fromBase ? h('span', { class: 'commit-subject focus-took' }, `took in ${plural(c.tookIn, 'commit')} from ${base}`)
      : src ? [mergeChip(src.branch, isOpen ? `var(--lane-${dr.expanded.get(key).color})` : 'var(--text-dim)'), prChip(src.pr), h('span', { class: 'commit-subject' })]
      : [h('span', { class: 'commit-subject' }, c.subject), prChip(prOf(c.subject) || pr)],
    meta(c.date, c.author)]);
}

/** An open lane's summary, in the details below the graph: where it stands, where it came from, and what it changes. */
function renderBranchDetails(s, el, e, base) {
  const d = e.data;
  if (!d) { el.append(h('div', { class: 'git-message' }, e.error || `Loading ${e.name}…`)); return; }
  const own = d.commits.filter((c) => c.parents.length < 2);
  const fromBase = d.commits.filter((c) => c.fromBase);
  const authors = [...own.reduce((m, c) => m.set(c.author, (m.get(c.author) || 0) + 1), new Map())].sort((a, b) => b[1] - a[1]);
  const pr = d.landed && prOf(d.landed.subject);
  const branch = branchOfRef(e.target.ref);
  const day = (iso) => new Date(iso).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: new Date(iso).getFullYear() === new Date().getFullYear() ? undefined : 'numeric' });
  el.append(
    h('div', { class: 'focus-head' },
      h('div', { class: 'focus-title', style: `--c:var(--lane-${e.color})` }, e.name),
      h('div', {}, d.landed
        ? [iconEl('merge'), `Merged into ${base}`, pr ? ` as #${pr}` : '', ` · ${day(d.landed.date)}`]
        : [h('b', {}, 'Open'), ` · ↑${d.ahead} ↓${d.behind} against ${base}`]),
      h('div', { class: 'if-dim', title: d.fork?.subject || '' }, d.fork ? `Forked from ${base} · ${day(d.fork.date)} (${relTime(d.fork.date)})`
        : d.truncated ? `More than ${d.commits.length} commits: the oldest aren't shown` : ''),
      h('div', { class: 'if-dim' }, [plural(own.length, 'commit'),
        authors.length && authors.map(([a, n]) => (authors.length > 1 ? `${a} ${n}` : a)).join(', '),
        fromBase.length && `took in ${base} ${plural(fromBase.length, 'time')}`].filter(Boolean).join(' · ')),
      // An open branch by its ref can be reviewed: file by file, with comments for the agent working on it.
      !d.landed && e.target.ref && h('div', { class: 'if-actions' },
        h('button', { class: 'btn primary', title: 'Its changes file by file: tick them off, and comment for the agent working on it', onclick: () => openReview(s, e.target.ref, e.name) }, 'Review'),
        branch && h('button', { class: 'btn', title: 'Delete this branch, after saying what would be lost with it',
          onclick: () => deleteBranch(s, branch.name, branch.remote) }, 'Delete…'))),
    h('div', { class: 'section-header' }, h('span', { class: 'chev', html: icon('chevD') }), `Changes against ${base}`, h('span', { class: 'count' }, `(${d.files.length})`)),
    ...treeRows(d.files, 1, 'branch-' + d.tip, s, (file, pin) => openDiff(s,
      { mode: 'commit', path: file.path, origPath: file.origPath, status: file.status, commit: d.tip, parent: d.diffFrom }, pin)),
    !d.files.length && h('div', { class: 'git-message' }, `No change against ${base}.`));
}


/** onFocus(ref, name): a branch badge was clicked, to see that branch on its own. */
function refBadges(refs, row, onFocus = null) {
  if (!refs) return null;
  // git log --decorate=full: "HEAD -> refs/heads/main", "refs/remotes/origin/main", "tag: refs/tags/v1", "HEAD".
  const all = refs.split(', ').filter(Boolean).map((r) => {
    const head = r.startsWith('HEAD -> ');
    const full = r.replace('HEAD -> ', '').replace('tag: ', '');
    const kind = full.startsWith('refs/heads/') ? 'local' : full.startsWith('refs/remotes/') ? 'remote' : full.startsWith('refs/tags/') ? 'tag' : 'other';
    return { head, kind, full, name: full.replace(/^refs\/(heads|remotes|tags)\//, '') };
  });
  // A remote branch at the same commit as the local one of the same name (pushed and up to date) shares its badge.
  const locals = new Set(all.filter((r) => r.kind === 'local').map((r) => r.name));
  const twinOf = (r) => r.kind === 'remote' && r.name.includes('/') ? (locals.has(r.name.slice(r.name.indexOf('/') + 1)) ? r.name.slice(r.name.indexOf('/') + 1) : null) : null;
  const remotes = new Map();
  for (const r of all) { const t = twinOf(r); if (t) remotes.set(t, [...(remotes.get(t) || []), r.name]); }
  const shown = all.filter((r) => !twinOf(r));
  // Only one branch owns the line its commit sits on, and only its badge takes that line's colour: main (or master),
  // else the current branch, else the first local one, else a remote one. Another branch at the same commit (one just
  // made from it, say) has no line of its own yet, so its badge stays plain.
  const branches = shown.filter((r) => r.kind === 'local' || r.kind === 'remote');
  const owner = row && (branches.find((r) => r.kind === 'local' && ['main', 'master'].includes(r.name)) || branches.find((r) => r.head)
    || branches.find((r) => r.kind === 'local') || branches[0]);
  return shown.slice(0, 3).map((r) => {
    const tag = r.kind === 'tag', label = r.name;
    const also = r.kind === 'local' ? remotes.get(label) : null;
    const branch = r.kind === 'local' || r.kind === 'remote';
    const tips = [r.head && 'The current branch', also && `the same as ${also.join(' and ')}`].filter(Boolean);
    const focus = onFocus && branch;
    return h('span', {
      class: 'ref' + (tag ? ' tag' : r === owner ? ' own' : ' plain') + (r.head ? ' head' : '') + (focus ? ' focusable' : ''),
      style: r === owner ? `--c:var(--lane-${row.color})` : null,
      title: (tips.length ? `${label}: ${tips.join(', ')}` : label) + (focus ? '\nClick to see this branch on its own' : ''),
      onclick: focus ? (e) => { e.stopPropagation(); onFocus(r.full, label); } : null,
      // Right-click: delete it (the graph shows the selected session's repository).
      oncontextmenu: branch && !r.full.endsWith('/HEAD') ? (e) => {
        e.preventDefault();
        e.stopPropagation();
        const s = currentSession();
        if (!s) return;
        showMenu(e.clientX, e.clientY, [
          { header: label },
          onFocus && { label: 'Show this branch', action: () => onFocus(r.full, label) },
          { label: 'Copy branch name', action: () => navigator.clipboard.writeText(label) },
          '-',
          r.kind === 'remote' ? { label: 'Delete on remote…', danger: true, action: () => deleteBranch(s, label, true) }
            : { label: 'Delete branch…', danger: true, action: () => deleteBranch(s, label) },
        ]);
      } : null,
    }, label, also && h('span', { class: 'ref-remote', html: icon('cloud') }));
  });
}

// ---- the commit graph
// Each commit's row draws its own slice of the graph: the lines coming down into it from the row above, its dot, and
// the lines leaving it for the row below. The layout walks the commits newest first, keeping a list of lanes, each
// waiting for the commit it will lead to next (a parent of one already drawn). Lane colours are by lane, like GitKraken.

const GRAPH_LANE = 14, GRAPH_ROW = 24, GRAPH_COLORS = 8, GRAPH_MAX_LANES = 24;

/**
 * Lays out the graph for commits listed children before parents (git log's order). One entry per commit:
 * { col, color, width, top: [[fromLane, toLane, color]], bottom: [[fromLane, toLane, color]] }, where top runs from the
 * row's top edge to its dot's height and bottom from there to its bottom edge.
 */
function graphLayout(commits, pinned = null, colorFor = null) {
  // pinned (main's tip, say) keeps the first lane, kept empty and undrawn above it, so the main line runs straight down
  // the left however many branches have newer commits. colorFor(sha) gives a line its own colour (null: the next one).
  let lanes = pinned ? [{ sha: pinned, color: 0, reserved: true }] : [];   // { sha, color, reserved? } | null
  let nextColor = pinned ? 1 : 0;
  const newColor = (sha) => colorFor?.(sha) ?? nextColor++ % GRAPH_COLORS;
  const free = (arr, avoid = -1) => { const i = arr.findIndex((l, k) => !l && k !== avoid); return i < 0 ? Math.max(arr.length, avoid + 1) : i; };
  return commits.map((c) => {
    let col = lanes.findIndex((l) => l?.sha === c.sha);
    let color;
    if (col < 0) { col = free(lanes); color = newColor(c.sha); }   // a branch tip: nothing above leads here
    else color = lanes[col].color;

    // Into the dot: every lane waiting for this commit (its children's) bends into it; the others pass straight down.
    const top = [];
    const after = lanes.slice();
    lanes.forEach((l, k) => {
      if (!l) return;
      if (l.sha === c.sha) { if (!l.reserved) top.push([k, col, l.color]); after[k] = null; }
      else if (!l.reserved) top.push([k, k, l.color]);
    });

    // Out of the dot: the first parent always carries on in this lane, even when another lane waits for it too, so a
    // branch keeps its own line down to where it forked and the main line doesn't drift sideways; lanes waiting for the
    // same commit meet at its row. A further parent (a merged branch) joins the lane already waiting for it, if any,
    // else gets one of its own.
    const bottom = [];
    (c.parents || []).forEach((p, n) => {
      let j = n === 0 ? col : after.findIndex((l) => l?.sha === p);
      if (n === 0 || j < 0) {
        if (n > 0) j = free(after, col);
        after[j] = { sha: p, color: n === 0 ? color : newColor(p) };
      }
      bottom.push([col, j, after[j].color]);
    });
    after.forEach((l, k) => { if (l && lanes[k] === l && !l.reserved) bottom.push([k, k, l.color]); });   // passing lanes go on

    while (after.length && !after[after.length - 1]) after.pop();
    const width = Math.max(col + 1, lanes.length, after.length);
    lanes = after;
    return { col, color, width, top, bottom };
  });
}

/** The commit to keep in the first lane with every branch shown: main's (or master's), local first, else none. */
function graphPinned(commits) {
  for (const ref of ['refs/heads/main', 'refs/heads/master', 'refs/remotes/origin/main', 'refs/remotes/origin/master']) {
    const c = commits.find((x) => x.refs && x.refs.split(', ').some((r) => r.replace('HEAD -> ', '') === ref));
    if (c) return c.sha;
  }
  return null;
}

/**
 * The branch a merge brought in, and its pull request, read from git's and the hosts' usual merge messages:
 * "Merge pull request #12 from owner/branch", "Merge branch 'x' into y", "Merge remote-tracking branch 'origin/x'",
 * "Merged PR 12: title" (Azure DevOps). Null when the message is none of these.
 */
function mergeSource(subject) {
  let m = /^Merge pull request #(\d+) from [^/\s]+\/(\S+)/.exec(subject);
  if (m) return { branch: m[2], pr: m[1] };
  m = /^Merge (?:remote-tracking )?branch '([^']+)'/.exec(subject);
  if (m) return { branch: m[1], pr: null };
  m = /^Merged PR (\d+): (.+)/.exec(subject);
  if (m) return { branch: m[2], pr: m[1] };
  return null;
}

/** The SVG for one row of the graph. */
function graphSvg(row, c) {
  const x = (k) => k * GRAPH_LANE + GRAPH_LANE / 2 + 2;
  const mid = GRAPH_ROW / 2;
  const seg = ([a, b, color], y1, y2) => {
    const d = a === b ? `M${x(a)} ${y1}V${y2}`
      : `M${x(a)} ${y1}C${x(a)} ${(y1 + y2) / 2} ${x(b)} ${(y1 + y2) / 2} ${x(b)} ${y2}`;
    return `<path class="l${color}" d="${d}" style="stroke:var(--lane-${color})"/>`;
  };
  const merge = c.parents?.length > 1;
  // A merge is a small dot; an outgoing commit (not pushed yet) is hollow; a fold of several commits is a ringed dot.
  const lane = `var(--lane-${row.color})`;
  // A merge whose branch can open beside it (Main graph): a ring with a plus; once open, filled in the branch's colour
  // with a minus.
  const cx = x(row.col);
  const sign = (color, plus) => `<path class="dot-sign" d="M${cx - 3} ${mid}H${cx + 3}${plus ? `M${cx} ${mid - 3}V${mid + 3}` : ''}" style="stroke:${color}"/>`;
  // A branch not open yet (Main graph): the same ring and plus, in grey until it has a line and a colour of its own.
  // A branch being read to open beside main: a faint ring with an arc running round it.
  const spin = row.color === 'stub' ? 'var(--text-dim)' : lane;
  const dot = c.expand === 'loading'
    ? `<circle cx="${cx}" cy="${mid}" r="6.5" style="stroke:var(--border-strong);fill:var(--panel)"/><circle class="dot-loading" cx="${cx}" cy="${mid}" r="6.5" style="stroke:${spin};fill:none;stroke-dasharray:11 30;stroke-linecap:round"/>`
    : c.expand === 'stub'
    ? `<circle class="dot-expand" cx="${cx}" cy="${mid}" r="6.5" style="stroke:var(--text-dim);fill:var(--panel)"/>${sign('var(--text-dim)', true)}`
    : c.expand != null
    ? c.expand === 'closed'
      ? `<circle class="dot-expand" cx="${cx}" cy="${mid}" r="6.5" style="stroke:${lane};fill:var(--panel)"/>${sign(lane, true)}`
      : `<circle class="dot-expand" cx="${cx}" cy="${mid}" r="6.5" style="stroke:var(--lane-${c.expand});fill:var(--lane-${c.expand})"/>${sign('var(--panel)', false)}`
    : c.fold
    ? `<circle cx="${x(row.col)}" cy="${mid}" r="6" style="stroke:${lane};fill:var(--panel)"/><circle cx="${x(row.col)}" cy="${mid}" r="2.5" style="stroke:none;fill:${lane}"/>`
    : `<circle cx="${x(row.col)}" cy="${mid}" r="${merge ? 3 : 4.5}" style="stroke:${lane};fill:${c.outgoing ? 'var(--panel)' : lane}"/>`;
  return `<svg width="${row.width * GRAPH_LANE + 4}" height="${GRAPH_ROW}">${
    row.top.map((t) => seg(t, 0, mid)).join('')}${row.bottom.map((b) => seg(b, mid, GRAPH_ROW)).join('')}<g class="gdot l${row.color}">${dot}</g></svg>`;
}

async function selectCommit(s, sha) {
  s.selectedCommit = sha;
  s.commitInfo = null;
  renderGit();
  try {
    s.commitInfo = await request('git.commitDetails', { id: s.id, sha });
  } catch (e) {
    toast(e.message, true);
  }
  if (currentSession() === s && s.selectedCommit === sha) renderGit();
}

function renderCommitDetails(s, el) {
  if (!s.selectedCommit) { el.append(h('div', { class: 'git-message' }, 'Select a commit to see its details.')); return; }
  const c = s.commitInfo;
  if (!c) { el.append(h('div', { class: 'git-message' }, 'Loading…')); return; }
  const [subject, ...bodyLines] = c.message.split('\n');
  el.append(
    h('div', { class: 'details-head' },
      h('span', { class: 'k' }, 'Commit'), h('span', {}, c.sha.slice(0, 10)),
      h('span', { class: 'k' }, 'Author'), h('span', {}, c.author),
      h('span', { class: 'k' }, 'Date'), h('span', {}, new Date(c.date).toLocaleString())),
    h('div', { class: 'details-msg' }, h('b', {}, subject), bodyLines.join('\n').trim() ? '\n\n' + bodyLines.join('\n').trim() : ''),
    h('div', { class: 'section-header' }, h('span', { class: 'chev', html: icon('chevD') }), 'Changes', h('span', { class: 'count' }, `(${c.files.length})`)),
    ...treeRows(c.files, 1, 'commit-' + c.sha, s, (f, pin) => openDiff(s, { mode: 'commit', path: f.path, origPath: f.origPath, status: f.status, commit: c.sha, parent: c.parent }, pin)),
  );
}

$('#gitRefresh').addEventListener('click', () => {
  const s = currentSession();
  if (!s) return;
  invalidateLog(s);
  s.inflightAt = 0;   // In flight checks again too
  request('git.refresh', { id: s.id }).catch((e) => toast(e.message, true));
  if (isTabShown('repo')) renderGit();
});
$('#gitHide').addEventListener('click', toggleGit);

// splitter
(() => {
  const sp = $('#splitter');
  sp.addEventListener('mousedown', (e) => {
    e.preventDefault();
    sp.classList.add('dragging');
    const startX = e.clientX, startW = state.gitWidth;
    const move = (ev) => {
      state.gitWidth = Math.max(260, Math.min(innerWidth - 400, startW + (startX - ev.clientX)));
      $('#gitPanel').style.width = state.gitWidth + 'px';
    };
    const up = () => {
      sp.classList.remove('dragging');
      store.set('gitWidth', state.gitWidth);
      removeEventListener('mousemove', move);
      removeEventListener('mouseup', up);
    };
    addEventListener('mousemove', move);
    addEventListener('mouseup', up);
  });
})();

// ------------------------------------------------------------------ panels
// Claude shows these through the app's own MCP server (show_panel). They sit as tabs beside the Git ones and follow the
// selected session: a panel shows with the session that made it, every session of its project, or every session.

const panelTab = (p) => `panel:${p.owner}/${p.id}`;

function panelVisibleFor(p, s) {
  if (!s) return false;
  if (p.owner === s.id || p.scope === 'everywhere') return true;
  const owner = state.byId.get(p.owner);
  return p.scope === 'project' && !!owner?.project && owner.project === s.project;
}

function onPanels(m) {
  if (!state.panelsLoaded) for (const p of m.panels || []) panelSeen.set(panelTab(p), p.updated);   // nothing is "new" at start
  state.panels = m.panels || [];
  state.closedPanels = m.closed || [];
  state.panelsLoaded = true;
  // A closed panel's folds go with it.
  const live = new Set(state.panels.map(foldsKey));
  if (Object.keys(panelFolds).some((k) => !live.has(k))) {
    for (const k of Object.keys(panelFolds)) if (!live.has(k)) delete panelFolds[k];
    store.set('panelFolds', panelFolds);
  }
  const c = m.changed;
  // A panel Claude has just shown in the session you're looking at opens, side panel and all.
  if (c?.created && c.owner === state.currentId) {
    placePanels();   // its tab goes to the bottom group, and opens there
    const g = groupOfTab(panelTab(c));
    if (g) { chooseTab(g, panelTab(c), c.owner); saveDock(); }
    if (!state.gitVisible) { state.gitVisible = true; store.set('gitVisible', true); applyGitVisibility(); }
  }
  renderGit();
}

function scopeText(p) {
  const owner = state.byId.get(p.owner);
  const proj = owner && projectOf(owner);
  if (p.scope === 'everywhere') return 'Shows with every session';
  if (p.scope === 'project' && proj) return `Shows with every ${proj.name} session`;
  return `Shows with ${owner ? owner.name : 'its session'} only`;
}

const TONES = ['neutral', 'info', 'success', 'warning', 'danger'];
const tone = (t) => (TONES.includes(t) ? t : 'neutral');

/** A list panel gets a filter box once it's long enough to need one. */
const FILTER_FROM = 8;
const panelFilters = new Map();   // what's typed in each panel's filter box, for as long as the app runs
const panelItemCount = (p) => (p.items ? p.items.length : (p.groups || []).reduce((n, g) => n + groupCount(g), 0));

/** A time shown as "4 min ago" and kept current (see the timer below). */
const liveTime = (iso) => h('span', { class: 'live-time', 'data-time': iso, title: new Date(iso).toLocaleString() }, relTime(iso));
setInterval(() => document.querySelectorAll('.live-time').forEach((el) => { el.textContent = relTime(el.dataset.time); }), 30_000);

function renderPanel(p, body) {
  const owner = state.byId.get(p.owner);
  const key = foldsKey(p);
  // Re-rendered on every change (a tick, Claude's update): keep the scroll position and the filter box's focus.
  const keepScroll = body.dataset.panel === key ? body.querySelector('.panel-scroll')?.scrollTop ?? 0 : 0;
  const filterFocused = document.activeElement?.classList.contains('panel-filter') && body.contains(document.activeElement);

  const meta = [p.subtitle, owner && `from ${owner.name}`].filter(Boolean).join(' · ');
  const ticked = allItems(p).filter((i) => i.checked).length;
  const scroll = h('div', { class: 'git-scroll panel-scroll' },
    p.stats?.length > 0 && panelStats(p),
    p.groups ? panelGroups(p)
      : p.items ? panelItems(p, p.items)
        : h('div', { class: 'md panel-md' }, foldHeadings(p, renderMarkdown(p.markdown || ''))));
  let filter = null;
  if ((p.items || p.groups) && panelItemCount(p) >= FILTER_FROM) {
    filter = h('input', { class: 'panel-filter', type: 'search', placeholder: 'Filter…', 'aria-label': 'Filter items', spellcheck: 'false', value: panelFilters.get(key) ?? '' });
    filter.addEventListener('input', () => { panelFilters.set(key, filter.value); applyPanelFilter(scroll, filter.value); });
  }
  fill(body,
    h('div', { class: 'panel-head' },
      h('div', { class: 'panel-heading' }, h('div', { class: 'panel-title' }, p.title),
        h('div', { class: 'panel-meta' }, meta, p.updated && [meta ? ' · ' : '', liveTime(p.updated)])),
      ticked > 0 && h('button', { class: 'btn', title: 'Types the ticked items into the session you\'re looking at, for you to say what to do with them', onclick: () => askAboutTicked(p) }, `Ask about ticked (${ticked})`),
      p.refresh && h('button', { class: 'btn', title: `Sends "${p.refresh}" to ${owner?.name ?? 'its session'}`, onclick: () => refreshPanel(p) }, 'Refresh'),
      h('button', { class: 'icon-btn', title: 'Panel options', 'aria-label': 'Panel options', onclick: (e) => panelMenu(p, e.currentTarget) }, iconEl('more'))),
    filter && h('div', { class: 'panel-filter-row' }, filter),
    scroll,
    h('div', { class: 'panel-foot' }, scopeText(p)));
  body.dataset.panel = key;
  if (filter?.value) applyPanelFilter(scroll, filter.value);
  scroll.scrollTop = keepScroll;
  if (filterFocused) filter?.focus();
  colorizeCode(scroll);
}

/** Shows only the items matching every word typed (key, title, subtitle, badges), with their groups opened. */
function applyPanelFilter(scroll, text) {
  const words = text.trim().toLowerCase().split(/\s+/).filter(Boolean);
  scroll.classList.toggle('filtering', words.length > 0);
  for (const el of scroll.querySelectorAll('.panel-item')) el.hidden = words.length > 0 && !words.every((w) => el.dataset.search.includes(w));
  for (const g of [...scroll.querySelectorAll('.panel-group')].reverse()) g.hidden = words.length > 0 && !g.querySelector('.panel-item:not([hidden])');
  scroll.querySelector('.panel-nomatch')?.remove();
  if (words.length && !scroll.querySelector('.panel-item:not([hidden])')) scroll.append(h('div', { class: 'git-message panel-nomatch' }, 'No items match.'));
}

function panelStats(p) {
  const arrows = { up: '▲', down: '▼', flat: '▬' };
  return h('div', { class: 'panel-stats' }, p.stats.map((s) => h('div', { class: `panel-stat tone-${tone(s.tone)}` },
    h('div', { class: 'panel-stat-label' }, s.label),
    h('div', { class: 'panel-stat-value' }, s.value,
      arrows[s.change] && h('span', { class: `panel-stat-change ${s.change}`, title: s.change === 'flat' ? 'No change' : s.change === 'up' ? 'Up' : 'Down' }, arrows[s.change])),
    s.note && h('div', { class: 'panel-stat-note' }, s.note),
    s.series?.length > 1 && sparkline(s.series, 96))));
}

/** A small trend line drawn here from Claude's numbers (never SVG from Claude), with a dot on the latest value. */
function sparkline(values, width = 120, height = 22) {
  const NS = 'http://www.w3.org/2000/svg';
  const el = (tag, attrs) => { const e = document.createElementNS(NS, tag); for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, v); return e; };
  const min = Math.min(...values), max = Math.max(...values), span = max - min || 1;
  const pts = values.map((v, i) => [2 + (i / (values.length - 1)) * (width - 4), height - 2 - ((v - min) / span) * (height - 4)]);
  const svg = el('svg', { class: 'sparkline', width, height, viewBox: `0 0 ${width} ${height}`, role: 'img', 'aria-label': `Trend from ${values[0]} to ${values[values.length - 1]}` });
  svg.append(el('polyline', { points: pts.map((pt) => pt.map((n) => n.toFixed(1)).join(',')).join(' '), fill: 'none' }));
  const [x, y] = pts[pts.length - 1];
  svg.append(el('circle', { cx: x.toFixed(1), cy: y.toFixed(1), r: 2 }));
  return svg;
}

function panelProgress(pr) {
  const pct = Math.max(0, Math.min(100, (pr.value / pr.max) * 100));
  const label = pr.max === 100 ? `${Math.round(pr.value)}%` : `${pr.value} / ${pr.max}`;
  return h('div', { class: 'panel-progress', title: `${pr.value} of ${pr.max}` },
    h('div', { class: 'panel-progress-bar' }, h('span', { style: `width:${pct.toFixed(1)}%` })),
    h('span', { class: 'panel-progress-text' }, label));
}

/** Ticks are the person's: saved with the panel (as of the version they saw), and read by Claude with get_panel. */
function tickItem(p, path, checked) {
  request('panels.check', { owner: p.owner, id: p.id, path, checked, version: p.version })
    .then((done) => { if (!done) toast('The panel changed just then; tick it again if you still want to.'); })
    .catch((e) => toast(e.message, true));
}

/** Colours code blocks that name their language (```ts) with the editor the diffs use; text stays as written. */
function colorizeCode(root) {
  const blocks = [...root.querySelectorAll('pre.md-code code[data-lang]')];
  if (!blocks.length) return;
  loadMonaco().then(() => {
    const langs = monaco.languages.getLanguages();
    for (const code of blocks) {
      const n = code.dataset.lang.toLowerCase();
      const lang = langs.find((l) => l.id === n || l.aliases?.some((a) => a.toLowerCase() === n) || l.extensions?.includes('.' + n));
      if (!lang) continue;
      // colorize escapes the text itself and returns only its own token spans.
      monaco.editor.colorize(code.textContent, lang.id, { tabSize: 4 })
        .then((html) => { if (code.isConnected) { code.innerHTML = html; code.classList.add('colored'); } })
        .catch(() => {});
    }
  }).catch(() => {});
}

// What's folded in each panel ({ 'owner/id': { key: true|false } }), kept so a refresh or restart doesn't reopen it all.
// Groups are keyed by title, headings by level and text.
const panelFolds = store.get('panelFolds', {});
const foldsKey = (p) => `${p.owner}/${p.id}`;
const isFolded = (p, key, byDefault) => panelFolds[foldsKey(p)]?.[key] ?? byDefault;

function setFolded(p, key, folded) {
  (panelFolds[foldsKey(p)] ||= {})[key] = folded;
  store.set('panelFolds', panelFolds);
}

/** Makes `head` fold `body` (a click, or Enter/Space when it has focus); links inside the header still just open. */
function foldSection(p, key, byDefault, cls, head, body) {
  const folded = isFolded(p, key, byDefault);
  const sec = h('div', { class: cls + (folded ? ' folded' : '') });
  head.classList.add('fold-head');
  head.setAttribute('role', 'button');
  head.setAttribute('tabindex', '0');
  head.setAttribute('aria-expanded', String(!folded));
  head.prepend(h('span', { class: 'fold-chev', html: icon('chevD') }));
  const toggle = () => {
    const now = sec.classList.toggle('folded');
    head.setAttribute('aria-expanded', String(!now));
    setFolded(p, key, now);
  };
  head.addEventListener('click', (e) => { if (!e.target.closest('a')) toggle(); });
  head.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); toggle(); } });
  sec.append(head, h('div', { class: 'fold-body' }, body));
  return sec;
}

/** Each Markdown heading folds everything under it, up to the next heading of the same or a higher level. */
function foldHeadings(p, nodes) {
  const level = (n) => (n.classList?.contains('md-h') ? Number([...n.classList].find((c) => /^md-h\d$/.test(c)).slice(4)) : 0);
  const build = (i, above) => {
    const out = [];
    while (i < nodes.length) {
      const l = level(nodes[i]);
      if (l && l <= above) break;
      if (!l) { out.push(nodes[i++]); continue; }
      const head = nodes[i++];
      const [body, next] = build(i, l);
      i = next;
      out.push(body.length ? foldSection(p, `h${l}:${head.textContent}`, false, 'md-fold', head, body) : head);
    }
    return [out, i];
  };
  return build(0, 0)[0];
}

/** Items in a group and every group inside it. */
const groupCount = (g) => g.items.length + (g.groups || []).reduce((n, x) => n + groupCount(x), 0);

/** Groups fold one by one, nested groups too; each is keyed by its path so two "Low" sub-groups fold separately. */
function panelGroups(p, groups = p.groups, path = 'g:', depth = 0, at = '') {
  if (!groups.length) return h('div', { class: 'git-message' }, 'Nothing here.');
  return groups.map((g, gi) => {
    const key = path + g.title;
    const where = `${at}${gi}/`;   // group indexes, for ticking an item inside
    const inner = [g.items.length > 0 && panelItems(p, g.items, where), g.groups?.length > 0 && panelGroups(p, g.groups, key + '/', depth + 1, where)];
    return foldSection(p, key, !!g.collapsed, 'panel-group',
      h('div', { class: 'section-header panel-group-head', style: `--depth:${depth}` }, g.title, h('span', { class: 'count' }, `(${groupCount(g)})`)),
      inner.some(Boolean) ? inner : h('div', { class: 'panel-empty', style: `--depth:${depth}` }, 'None.'));
  });
}

const BUTTON_HINT = {
  new: 'Opens New Session with this prompt:\n\n',
  copy: 'Copies:\n\n',
  here: 'Types this into the session you\'re looking at, for you to send:\n\n',
};

/** at: the indexes of the groups holding these items ("0/2/"), so a tick names the item it was made on. */
function panelItems(p, items, at = '') {
  if (!items.length) return h('div', { class: 'git-message' }, 'Nothing here.');
  return sortedItems(p, items).map(([it, i]) => {
    const search = [it.key, it.title, it.subtitle, ...(it.badges || []).map((b) => b.text)].filter(Boolean).join(' ').toLowerCase();
    const tick = it.checked != null && h('input', {
      type: 'checkbox', class: 'panel-check', checked: it.checked, 'aria-label': `Done: ${it.title}`,
      onchange: (e) => tickItem(p, `${at}${i}`, e.target.checked),
    });
    const details = it.details && foldSection(p, 'd:' + (it.key || it.title), true, 'panel-details',
      h('div', { class: 'panel-details-head' }, 'Details'),
      h('div', { class: 'md panel-details-md' }, renderMarkdown(it.details)));
    return h('div', { class: 'panel-item' + (tick ? ' has-check' : '') + (it.checked ? ' done' : ''), 'data-search': search },
      tick,
      h('div', { class: 'panel-item-body' },
        (!!it.key || it.badges?.length > 0 || !!it.time) && h('div', { class: 'panel-item-top' },
          it.key && (it.link ? mdLink(it.link, h('span', { class: 'panel-key' }, it.key)) : h('span', { class: 'panel-key' }, it.key)),
          (it.badges || []).map((b) => h('span', { class: `panel-badge tone-${tone(b.tone)}` }, b.text)),
          it.time && h('span', { class: 'panel-time' }, liveTime(it.time))),
        h('div', { class: 'panel-item-title' }, !it.key && it.link ? mdLink(it.link, it.title) : it.title),
        it.subtitle && h('div', { class: 'panel-item-sub' }, it.subtitle),
        it.progress && panelProgress(it.progress),
        it.series?.length > 1 && sparkline(it.series),
        details,
        it.buttons?.length > 0 && h('div', { class: 'panel-item-actions' }, it.buttons.map((b) => h('button', {
          class: 'btn',
          title: (BUTTON_HINT[b.target] ?? BUTTON_HINT.here) + b.prompt,
          onclick: () => panelButton(p, b),
        }, b.target === 'new' && !b.label.endsWith('…') ? b.label + '…' : b.label)))));
  });
}

/**
 * A panel's button only ever puts its text in front of you: typed in the session you're looking at, in New Session,
 * or on the clipboard.
 */
function panelButton(p, b) {
  if (b.target === 'copy') {
    navigator.clipboard.writeText(b.prompt).then(() => toast('Copied.'), (e) => toast(e.message, true));
    return;
  }
  if (b.target === 'new') {
    const owner = state.byId.get(p.owner);
    showAddDialog('new', { directory: owner?.directory, name: b.name, project: owner?.project ?? null, prompt: b.prompt });
    return;
  }
  typeHere(b.prompt, p);
}

/**
 * Text to type into a terminal with no keys of its own: control characters (Esc and the sequences it starts, Enter,
 * Ctrl+C, C1 codes) dropped, line endings made \n, and only the characters in keep (such as '\n') left in.
 */
function typeable(text, keep = '') {
  return [...(text ?? '').replace(/\r\n?/g, '\n')].filter((c) => !/[\u0000-\u001f\u007f-\u009f]/.test(c) || keep.includes(c)).join('');
}

/**
 * Types text into the session you're looking at, for you to finish or send (never sent from here). From a panel's
 * button (panel given), you're asked first when it would go to a session other than the panel's own, or is more than
 * one line (in a plain shell, each line could run as it's typed).
 */
function typeHere(text, panel) {
  const s = currentSession();
  if (!s) return;
  if (s.startsOnOpen) { expand(s.id); toast(`Starting "${s.name}". Try again once Claude is up.`); return; }
  if (!s.running) { toast(`"${s.name}" isn't running. Start it, then try again.`, true); return; }
  text = typeable(text, '\n');
  if (!text) return;
  const type = () => {
    if (state.byId.get(s.id) !== s || !s.running) { toast(`"${s.name}" isn't running any more.`, true); return; }
    if (state.expandedId !== s.id) expand(s.id);
    s.term.paste(text);   // bracketed when the program asked for it, and never followed by Enter
    setTimeout(() => s.term.focus(), 40);
  };
  const other = panel && panel.owner !== s.id;
  const lines = text.split('\n').length;
  if (!panel || (!other && lines === 1)) { type(); return; }
  const owner = state.byId.get(panel.owner);
  openModal(`Type into “${s.name}”?`, h('div', {},
    other && h('p', {}, `This button is from the “${panel.title}” panel of ${owner ? `“${owner.name}”` : 'a removed session'}, not of “${s.name}”, which it would type into.`),
    lines > 1 && h('p', {}, `It is ${lines} lines. In a plain shell, each line could run as it is typed.`),
    h('p', { class: 'dim' }, 'LlamaTree doesn’t press Enter: read it, then send it yourself.'),
    h('pre', { class: 'spawn-prompt' }, text)), [
    h('button', { class: 'btn', 'data-autofocus': true, onclick: closeModal }, 'Cancel'),
    h('button', { class: 'btn primary', onclick: () => { closeModal(); type(); } }, `Type into “${s.name}”`),
  ]);
}

/** Every item in a panel, wherever it sits. */
const allItems = (p) => [...(p.items || []), ...(p.groups || []).flatMap(function walk(g) { return [...g.items, ...(g.groups || []).flatMap(walk)]; })];

/** Types the ticked items into the session you're looking at, so you can say what to do with them. */
function askAboutTicked(p) {
  const ticked = allItems(p).filter((i) => i.checked);
  const list = ticked.map((i) => (i.key ? `${i.key} (${i.title})` : `"${i.title}"`)).join(', ');
  typeHere(`About the items I ticked in the "${p.title}" panel: ${list}. `);
}

// How each list panel's items are sorted ({ 'owner/id': 'time' | 'key' | 'title' }); missing means as Claude sent them.
const panelSort = store.get('panelSort', {});
const SORTS = { time: 'Newest first', key: 'Key', title: 'Title' };

function setPanelSort(p, mode) {
  if (mode) panelSort[foldsKey(p)] = mode; else delete panelSort[foldsKey(p)];
  store.set('panelSort', panelSort);
  renderGit();
}

/** Items in the panel's chosen order, each with its index as sent (ticks name items by that). */
function sortedItems(p, items) {
  const order = items.map((it, i) => [it, i]);
  const mode = panelSort[foldsKey(p)];
  const text = (x) => (x ?? '').toString();
  if (mode === 'time') order.sort((a, b) => (b[0].time ? Date.parse(b[0].time) : -Infinity) - (a[0].time ? Date.parse(a[0].time) : -Infinity) || a[1] - b[1]);
  else if (mode === 'key') order.sort((a, b) => text(a[0].key ?? a[0].title).localeCompare(text(b[0].key ?? b[0].title), undefined, { numeric: true }));
  else if (mode === 'title') order.sort((a, b) => a[0].title.localeCompare(b[0].title, undefined, { numeric: true }));
  return order;
}

const EXAMPLE_SKILL = `---
name: my-tasks
description: Show my open issues in a LlamaTree panel. Use when I ask for my tasks, or to refresh the My tasks panel.
---

1. Get my open issues with our tracker's MCP tools (change this line to name yours,
   e.g. "the llamatrack my_tasks tool for project ACME").

2. Show them with the llamatree show_panel tool:
   - id "my-tasks", title "My tasks", refresh "/my-tasks"
   - subtitle: the tracker and project, e.g. "LlamaTrack · ACME"
   - badge: the number of open issues
   - groups by status: "In progress", "To do", then "Backlog" with collapsed: true
   - each item: key, title, link to the issue, subtitle with the component,
     priority as a badge (tone "danger" for urgent, "warning" for high),
     time = when it was last updated, checked: false
   - each item's buttons:
     - "Start session" (target "new", name "<key> <a few words>"), prompt:
       Work on <tracker> issue <key>, "<title>". Read it and its comments with the
       <tracker> tools, create a branch named <key>-<short-slug>, and propose a fix
       before changing code.
     - "Ask here", prompt: Summarise <key> and its latest comments.
     - "Copy branch" (target "copy"), text: <key>-<short-slug>

3. Reply in one line: how many issues there are and which is most urgent.
`;

function showExampleSkill() {
  const text = h('textarea', { class: 'skill-text', readonly: true, spellcheck: 'false' }, EXAMPLE_SKILL);
  openModal('Example panel skill', [
    h('p', {}, 'A skill tells Claude when and how to build a panel. Save this as ', h('code', {}, '.claude/skills/my-tasks/SKILL.md'),
      ' in a repository (shared with everyone who works in it) or in ', h('code', {}, '~/.claude/skills/my-tasks/SKILL.md'),
      ' (just you), change step 1 to your tracker\'s MCP tools, then type ', h('code', {}, '/my-tasks'), ' in a session.'),
    text,
  ], [
    h('button', { class: 'btn', onclick: closeModal }, 'Close'),
    h('button', { class: 'btn primary', onclick: () => navigator.clipboard.writeText(EXAMPLE_SKILL).then(() => toast('Copied.'), (e) => toast(e.message, true)) }, 'Copy'),
  ]);
  $('#modalHost .modal').classList.add('wide');
}

/**
 * Refresh asks the session that made the panel to rebuild it: its slash command, typed as a paste (never as keys) and
 * sent. The host accepts only a one-line slash command; this checks again, so nothing else is ever sent with Enter.
 */
function refreshPanel(p) {
  const owner = state.byId.get(p.owner);
  if (owner?.startsOnOpen) { startSession(owner); toast(`Starting "${owner.name}". Refresh again once Claude is up.`); return; }
  if (!owner?.running) { toast(`"${owner?.name ?? 'Its session'}" isn't running, so it can't refresh this panel.`, true); return; }
  const command = typeable(p.refresh);
  if (command !== p.refresh || !/^\/[A-Za-z0-9][A-Za-z0-9_:.-]*( .*)?$/.test(command)) { toast(`This panel's refresh isn't a slash command, so it wasn't sent.`, true); return; }
  owner.term.paste(command);
  enterAfterTyping(owner);
  toast(`Asked ${owner.name} to refresh "${p.title}".`);
}

/** A first prompt that couldn't go on Claude's command line: typed once Claude is up, for you to send. */
function typePrompt(id, text) {
  const s = state.byId.get(id);
  if (s?.running && text) s.term.paste(typeable(text, '\n\t'));
}

function panelMarkdown(p) {
  if (!p.items && !p.groups) return p.markdown || '';
  const list = (items) => items.map((it) => {
    const key = it.key ? (it.link ? `[${it.key}](${it.link}) ` : `${it.key} `) : '';
    const badges = it.badges?.length ? ` (${it.badges.map((b) => b.text).join(', ')})` : '';
    const box = it.checked == null ? '' : it.checked ? '[x] ' : '[ ] ';
    return `- ${box}${key}**${it.title}**${badges}${it.subtitle ? ` — ${it.subtitle}` : ''}${!it.key && it.link ? ` ${it.link}` : ''}`;
  }).join('\n');
  const groups = (gs, level) => gs.map((g) => [`${'#'.repeat(Math.min(level, 6))} ${g.title}`,
    g.items.length && list(g.items), g.groups?.length && groups(g.groups, level + 1), !groupCount(g) && '_None._'].filter(Boolean).join('\n\n')).join('\n\n');
  const stats = p.stats?.length ? p.stats.map((s) => `**${s.label}:** ${s.value}${s.note ? ` (${s.note})` : ''}`).join(' · ') + '\n\n' : '';
  return `## ${p.title}\n\n` + stats + (p.groups ? groups(p.groups, 3) : list(p.items)) + '\n';
}

function confirmClosePanel(p) {
  const owner = state.byId.get(p.owner);
  confirmDialog('Close panel',
    `Close "${p.title}"? It's removed for every session it shows with, ticks included. ${owner ? `Claude in "${owner.name}"` : 'Claude'} can show it again.`,
    'Close', true, () => request('panels.close', { owner: p.owner, id: p.id }).catch((e) => toast(e.message, true)));
}


function panelMenu(p, anchor) {
  const owner = state.byId.get(p.owner);
  const proj = owner && projectOf(owner);
  const scope = p.scope === 'project' && !proj ? 'session' : p.scope;
  const setScope = (value) => request('panels.scope', { owner: p.owner, id: p.id, scope: value }).catch((e) => toast(e.message, true));
  const r = anchor.getBoundingClientRect();
  showMenu(r.left, r.bottom + 2, [
    { header: 'Show this panel with' },
    { label: `${owner ? owner.name : 'Its session'} only`, checked: scope === 'session', action: () => setScope('session') },
    proj && { label: `Every ${proj.name} session`, checked: scope === 'project', action: () => setScope('project') },
    { label: 'Every session', checked: scope === 'everywhere', action: () => setScope('everywhere') },
    ...(p.items || p.groups ? [
      { header: 'Sort items' },
      { label: 'As Claude sent them', checked: !panelSort[foldsKey(p)], action: () => setPanelSort(p, null) },
      ...Object.entries(SORTS).map(([mode, label]) => ({ label, checked: panelSort[foldsKey(p)] === mode, action: () => setPanelSort(p, mode) })),
    ] : []),
    '-',
    p.refresh && { label: 'Refresh', action: () => refreshPanel(p) },
    { label: 'Copy as Markdown', action: () => navigator.clipboard.writeText(panelMarkdown(p)).then(() => toast('Copied.')) },
    '-',
    { label: 'Close panel…', danger: true, action: () => confirmClosePanel(p) },
  ]);
}

// ------------------------------------------------------------------ diff document (Monaco)

/** The diff editor's colours for Dark and Light, after Visual Studio 2026's; a theme's own go over its base's. */
const MONACO_COLORS = {
  'vs2026-dark': {
    'editor.background': '#1e1e1e',
    'editorLineNumber.foreground': '#2b91af',
    'editorLineNumber.activeForeground': '#2b91af',
    'editor.selectionBackground': '#264f78',
    'editor.lineHighlightBackground': '#00000000',
    'editor.lineHighlightBorder': '#2a2a2a',
    'diffEditor.insertedLineBackground': '#2d4a1e66',
    'diffEditor.insertedTextBackground': '#4f7a2c99',
    'diffEditor.removedLineBackground': '#5a1d1d66',
    'diffEditor.removedTextBackground': '#9e2a2a99',
    'diffEditor.diagonalFill': '#3a3a3a80',
    'diffEditorGutter.insertedLineBackground': '#2d4a1e99',
    'diffEditorGutter.removedLineBackground': '#5a1d1d99',
    'diffEditorOverview.insertedForeground': '#57a64acc',
    'diffEditorOverview.removedForeground': '#d64545cc',
    'scrollbarSlider.background': '#4a4a4f99',
  },
  'vs2026-light': {
    'editor.background': '#ffffff',
    'editorLineNumber.foreground': '#237893',
    'editorLineNumber.activeForeground': '#0b216f',
    'editor.selectionBackground': '#add6ff',
    'editor.lineHighlightBackground': '#00000000',
    'editor.lineHighlightBorder': '#eeeeee',
    'diffEditor.insertedLineBackground': '#9bb95533',
    'diffEditor.insertedTextBackground': '#9ccc2c55',
    'diffEditor.removedLineBackground': '#ff000022',
    'diffEditor.removedTextBackground': '#ff000044',
    'diffEditor.diagonalFill': '#22222220',
    'diffEditorGutter.insertedLineBackground': '#9bb95555',
    'diffEditorGutter.removedLineBackground': '#ff000033',
    'diffEditorOverview.insertedForeground': '#4b8b2bcc',
    'diffEditorOverview.removedForeground': '#c53030cc',
    'scrollbarSlider.background': '#64646466',
  },
};

let monacoReady = null;
let diffEditor = null;
const diffState = { spec: null, sessionId: null, sideBySide: store.get('diffSideBySide', true), ignoreWs: store.get('diffIgnoreWs', false), changes: [], seq: 0 };

function loadMonaco() {
  if (monacoReady) return monacoReady;
  monacoReady = new Promise((resolve, reject) => {
    require.config({ paths: { vs: 'lib/monaco/vs' } });
    require(['vs/editor/editor.main'], (m) => {
      window.monaco = window.monaco || m;
      for (const [name, colors] of Object.entries(MONACO_COLORS))
        monaco.editor.defineTheme(name, { base: name === 'vs2026-light' ? 'vs' : 'vs-dark', inherit: true, rules: [], colors });
      diffEditor = monaco.editor.createDiffEditor($('#diffEditor'), {
        theme: diffTheme(),
        automaticLayout: true,
        readOnly: true,
        originalEditable: false,
        renderSideBySide: diffState.sideBySide,
        ignoreTrimWhitespace: diffState.ignoreWs,
        renderIndicators: true,
        renderOverviewRuler: true,
        enableSplitViewResizing: true,
        useInlineViewWhenSpaceIsLimited: $('#docArea').classList.contains('in-pane'),   // see placePaneDoc
        fontFamily: '"Cascadia Mono", Consolas, Menlo, "DejaVu Sans Mono", monospace',
        fontSize: 13,
        scrollBeyondLastLine: false,
        minimap: { enabled: false },
        glyphMargin: false,
        folding: false,
        renderLineHighlight: 'line',
        stickyScroll: { enabled: false },
        diffAlgorithm: 'advanced',
      });
      diffEditor.onDidUpdateDiff(() => updateDiffSummary());
      resolve();
    }, reject);
  });
  return monacoReady;
}

function languageFor(path) {
  const lower = path.toLowerCase();
  const ext = '.' + lower.split('.').pop();
  const base = lower.split('/').pop();
  for (const l of monaco.languages.getLanguages()) {
    if (l.filenames?.some((f) => f.toLowerCase() === base)) return l.id;
    if (l.extensions?.some((e) => e.toLowerCase() === ext)) return l.id;
  }
  if (['.csproj', '.props', '.targets', '.xaml', '.resx', '.config', '.nuspec'].includes(ext)) return 'xml';
  if (['.razor', '.cshtml'].includes(ext)) return 'razor';
  return 'plaintext';
}

// ---- document tabs: a pinned Terminal tab followed by diff tabs (VS preview-tab semantics)

// side: the tab shown beside the terminal (dragged there), or null for one at a time. While it's set, the tab you pick
// goes beside the terminal, and active is 'terminal' or side, whichever has your attention (Ctrl+W closes only side).
// dir and at: which side of the terminal the tab goes (a DOCK_SIDES key) and the terminal's share of the area.
const docs = {
  tabs: [], active: 'terminal', side: null, shown: null,
  paneOf: null,   // side by side, the session whose pane the shown tab takes (see showDocs)
  dir: store.get('docSplitDir', 'right'), at: store.get('docSplitAt', 0.5),
};
/** The sides of the terminal a tab can go, in words, with the side across from each. */
const DOCK_SIDES = {
  right: { label: 'Right of the terminal', across: 'left' },
  left: { label: 'Left of the terminal', across: 'right' },
  top: { label: 'Above the terminal', across: 'bottom' },
  bottom: { label: 'Below the terminal', across: 'top' },
};
const docKey = (sessionId, spec) => [sessionId, spec.mode, spec.commit || '', spec.path].join('|');
const activeTab = () => docs.tabs.find((t) => t.key === docs.active) || null;
// Side by side, a tab isn't put beside the terminal: a session's tab takes that session's pane instead (see showDocs).
// docs.side is kept, so it's beside the terminal again once one session is open on its own.
const sideTab = () => (docs.side && !sideBySide() && docs.tabs.find((t) => t.key === docs.side && tabShown(t))) || null;
/** A tab whose page can take a session's pane side by side: a diff or a Conversation, which belong to a session. */
const paneDocOk = (t) => !!t?.sessionId && !isProjectTab(t) && !isPluginTab(t) && !isPermsTab(t) && !isGalleryTab(t);
/** The tab whose page is on screen: the one you're on, else the one beside the terminal. */
const shownDoc = () => activeTab() || sideTab();
const canSplit = (t) => !!t && !isProjectTab(t);   // a Project view stands alone

/**
 * Gives the terminal its share of the area beside a tab: the one you set (docs.at), but never so little that it's
 * narrower than a pane can be (MIN_PANE_COLS) or shorter than MIN_PANE_H. The agent wraps its replies at the terminal's
 * width and the terminal can't wrap them again, so a terminal squeezed to a fifth of the area left a column of narrow
 * text in its history when it widened. The tab keeps at least a fifth, unless the area is too small for both.
 */
function applySplit() {
  const area = $('#docArea'), r = area.getBoundingClientRect();
  const across = docs.dir === 'left' || docs.dir === 'right';
  const size = across ? r.width : r.height;
  const least = (across ? paneMinWidth(state.fontSize) : MIN_PANE_H) + 2 * PAD;
  const share = size > 0 ? Math.max(docs.at, Math.min(0.8, least / size)) : docs.at;
  area.style.setProperty('--split', share * 100 + '%');
}
new ResizeObserver(applySplit).observe($('#docArea'));

/**
 * Diff and Conversation tabs belong to their session's project, and only the current session's project's tabs are
 * shown (the session the Git panel is on, which expanding a session also makes current). Others wait until you're back.
 */
function tabShown(t) {
  // A Project view is shown on its own: neither a session's tabs with it, nor it with a session's.
  if (isProjectTab(t)) return state.projectViewOf === t.projectId;
  if (state.projectViewOf != null) return false;
  if (isPluginTab(t) || isPermsTab(t) || isGalleryTab(t)) return true;   // a plugin, Permissions or Get plugins belongs to no project
  if (sideBySide() && state.paneIds.includes(t.sessionId)) return true;   // each session side by side keeps its tabs, whatever its project
  const cur = currentSession();
  const s = state.byId.get(t.sessionId);
  return !cur || !s || groupOf(s) === groupOf(cur);
}
const shownTabs = () => docs.tabs.filter(tabShown);

/** After the current project changes: a tab that's now someone else's makes way for the terminal. */
function syncDocTabs() {
  const t = activeTab();
  if (t && !tabShown(t)) showTerminalDoc();
  else showDocs();   // the tab beside the terminal may have come or gone with the project
}

/** Single-click opens the reusable (italic) preview tab; pin=true opens or keeps a permanent tab. */
function openDiff(s, spec, pin = false) {
  const key = docKey(s.id, spec);
  let tab = docs.tabs.find((t) => t.key === key);
  if (tab) {
    if (pin) tab.preview = false;
  } else {
    tab = { key, sessionId: s.id, spec, preview: !pin, viewState: null };
    const previewIdx = pin ? -1 : docs.tabs.findIndex((t) => t.preview && tabShown(t));   // one preview tab per project
    if (previewIdx >= 0) docs.tabs[previewIdx] = tab;
    else docs.tabs.push(tab);
  }
  activateDoc(key);
}

function activateDoc(key) {
  // A Project tab is a place of its own, like a session: opening it closes the open session, and anything else leaves it.
  const target = docs.tabs.find((t) => t.key === key);
  state.projectViewOf = isProjectTab(target) ? target.projectId : null;
  if (state.projectViewOf != null) collapse();
  docs.active = docs.tabs.some((t) => t.key === key && tabShown(t)) ? key : 'terminal';
  if (sideBySide() ? paneDocOk(activeTab()) : docs.side && canSplit(activeTab())) {
    // Split, the tab you pick goes beside the terminal; side by side, it takes its session's pane. Either way it takes
    // the keyboard from the terminal.
    if (!sideBySide()) docs.side = docs.active;
    if ($('#termPane').contains(document.activeElement)) document.activeElement.blur();
  }
  showDocs();
  if (!activeTab()) {
    const s = state.byId.get(state.expandedId);
    if (s) setTimeout(() => s.term.focus(), 0);
  }
}

/** Puts the shown tab's page on screen (beside the terminal when split), keeping the view of the one it replaces. */
function showDocs() {
  const prev = docs.shown;
  const tab = shownDoc();
  if (prev && prev !== tab && docs.tabs.includes(prev)) {   // not a tab being closed
    if (isConvTab(prev)) prev.scrollTop = $('#convBody').scrollTop;
    else if (isProjectTab(prev)) prev.scrollTop = $('#projectBody').scrollTop;
    else if (isPermsTab(prev)) prev.scrollTop = $('#permsBody').scrollTop;
    else if (isGalleryTab(prev)) prev.scrollTop = $('#galleryBody').scrollTop;
    else if (isReviewTab(prev)) { /* it keeps its file and mode; the diff is read again */ }
    else if (!isPluginTab(prev) && !isPermsTab(prev) && diffEditor) prev.viewState = diffEditor.saveViewState();
  }
  docs.shown = tab;
  const split = !!tab && tab === sideTab();
  // Side by side, a session's diff or Conversation takes its session's pane (the open session's, for another session of
  // its project), and the others carry on beside it. It stays in that pane while you work in another.
  docs.paneOf = !sideBySide() || !paneDocOk(tab) ? null
    : state.paneIds.includes(tab.sessionId) ? tab.sessionId
      : prev === tab && state.paneIds.includes(docs.paneOf) ? docs.paneOf : state.expandedId;
  $('#diffDoc').hidden = !tab || isConvTab(tab) || isProjectTab(tab) || isPluginTab(tab) || isPermsTab(tab) || isGalleryTab(tab) || isReviewTab(tab);
  $('#convDoc').hidden = !isConvTab(tab);
  $('#reviewDoc').hidden = !isReviewTab(tab);
  $('#projectDoc').hidden = !isProjectTab(tab);
  $('#pluginDoc').hidden = !isPluginTab(tab);
  $('#permsDoc').hidden = !isPermsTab(tab);
  $('#galleryDoc').hidden = !isGalleryTab(tab);
  $('#termPane').classList.toggle('behind', !!tab && !split && !docs.paneOf);
  const area = $('#docArea');
  for (const dir in DOCK_SIDES) area.classList.toggle('split-' + dir, split && docs.dir === dir);
  applySplit();
  placePaneDoc();
  hideRailCard();
  renderDocTabs();
  if (tab && prev !== tab) {
    if (isConvTab(tab)) showConversation(tab);
    else if (isProjectTab(tab)) showProjectView(tab);
    else if (isPluginTab(tab)) showPlugin(tab);
    else if (isPermsTab(tab)) showPermissions(tab);
    else if (isGalleryTab(tab)) showGallery(tab);
    else if (isReviewTab(tab)) { review.loadedKey = null; showReview(tab); }
    else loadDiff(tab);
  } else if (!tab) {
    diffState.seq++;
  }
}

/**
 * Side by side, puts the page of the tab that takes a pane (docs.paneOf) over that pane's terminal, below its header so
 * it's clear whose it is; layout calls it too, as panes move. While one session fills the area, it goes over that one.
 */
function placePaneDoc() {
  const area = $('#docArea');
  const id = docs.paneOf && (state.paneZoom ?? docs.paneOf);
  const r = id && docs.shown && state.paneRects.get(id);
  area.classList.toggle('in-pane', !!r);
  if (r) {
    area.style.setProperty('--pane-x', r.x + 'px');
    area.style.setProperty('--pane-y', r.y + HEADER_H + 1 + 'px');
    area.style.setProperty('--pane-w', r.w + 'px');
    area.style.setProperty('--pane-h', r.h - HEADER_H - 1 + 'px');
  }
  // Narrower than a side-by-side diff reads well, the diff goes inline (the toolbar's own setting holds elsewhere).
  diffEditor?.updateOptions({ useInlineViewWhenSpaceIsLimited: !!r });
}

/** Shows tab `key` on a side of the terminal (a DOCK_SIDES key), or on its own again (dir null). */
function splitDoc(key, dir) {
  if (dir) {
    docs.dir = dir;
    store.set('docSplitDir', dir);
  }
  docs.side = dir ? key : null;
  activateDoc(key);
}

const showTerminalDoc = () => activateDoc('terminal');

/** While split, whichever side you click or move focus into has your attention (so Ctrl+W closes only the tab's side). */
function attend(key) {
  if (!sideTab() || docs.active === key) return;
  docs.active = key;
  renderDocTabs();
}

function closeDoc(key) {
  const i = docs.tabs.findIndex((t) => t.key === key);
  if (i < 0) return;
  const wasActive = docs.active === key;
  const wasSide = docs.side === key;
  if (isPluginTab(docs.tabs[i])) { closePluginFrame(docs.tabs[i].pluginId); seatPanelPlugins(); }   // one opened wide goes back to the side panel
  if (isGalleryTab(docs.tabs[i]) && themePreview) { themePreview = null; applyTheme(); }   // a theme tried on goes with it
  docs.tabs.splice(i, 1);
  // The nearest shown tab after it, else before it, that `ok` accepts.
  const near = (ok) => docs.tabs.slice(i).find((t) => tabShown(t) && ok(t)) || docs.tabs.slice(0, i).reverse().find((t) => tabShown(t) && ok(t));
  if (wasSide) docs.side = near(canSplit)?.key ?? null;   // another tab takes its place beside the terminal
  if (wasActive) {
    docs.active = 'terminal';
    const next = docs.side ? sideTab() : near(() => true);
    activateDoc(next ? next.key : 'terminal');
  } else if (wasSide) {
    showDocs();
  } else {
    renderDocTabs();
  }
  if (!docs.tabs.some((t) => !isConvTab(t) && !isProjectTab(t) && !isPluginTab(t) && !isPermsTab(t) && !isGalleryTab(t) && !isReviewTab(t))) disposeDiffModels();
}

function cycleDoc(delta) {
  const keys = ['terminal', ...shownTabs().map((t) => t.key)];
  const i = keys.indexOf(docs.active);
  activateDoc(keys[(i + delta + keys.length) % keys.length]);
}

function renderDocTabs() {
  const ex = state.byId.get(state.expandedId);
  // Hidden projects show theirs on the project tabs. While a session is open this tab carries its name, so a count here
  // would read as that session's; the session tabs' dots show which are waiting instead.
  const waiting = ex ? 0 : visibleSessions().filter(waitingForYou).length;
  const termTab = h('div', {
    class: 'doc-tab terminal' + (docs.active === 'terminal' ? ' active' : ''),
    'data-id': 'terminal',
    title: 'Terminals (Shift+Esc from a diff, Ctrl+PgUp/PgDn to switch tabs)\n'
      + (sideBySide() ? 'Side by side, a diff opens in its own session’s pane' : 'Drag to a side of the area to show a tab beside it'),
    onclick: showTerminalDoc,
  }, iconEl('terminal'), h('span', { class: 'doc-title' }, ex ? ex.name : 'All sessions'), ex ? projectTag(ex) : null,
  waiting ? h('span', { class: 'badge', title: `${waiting} session(s) waiting for you` }, String(waiting)) : null);

  const tabs = shownTabs().map((t) => {
    const s = state.byId.get(t.sessionId);
    if (isProjectTab(t)) {
      return h('div', {
        class: 'doc-tab' + (docs.active === t.key ? ' active' : ''),
        'data-id': t.key,
        title: `${projectName(t.projectId)}: every worktree of the project, with its session, changes and pull request`,
        onclick: (e) => { if (!e.target.closest('button')) activateDoc(t.key); },
        onmousedown: (e) => { if (e.button === 1) e.preventDefault(); },
        onauxclick: (e) => { if (e.button === 1) closeDoc(t.key); },
      }, iconEl('list'), h('span', { class: 'doc-title' }, 'Project'),
      h('span', { class: 'doc-sub' }, projectName(t.projectId)),
      h('button', { class: 'icon-btn small', title: 'Close (Ctrl+W)', onclick: () => closeDoc(t.key) }, iconEl('close')));
    }
    if (isPluginTab(t)) {
      const p = pluginById(t.pluginId);
      return h('div', {
        class: 'doc-tab' + (docs.active === t.key ? ' active' : ''),
        'data-id': t.key,
        title: `${pluginCaption(t.pluginId)}: a plugin${p?.description ? '\n' + p.description : ''}`,
        onclick: (e) => { if (!e.target.closest('button')) activateDoc(t.key); },
        onmousedown: (e) => { if (e.button === 1) e.preventDefault(); },
        onauxclick: (e) => { if (e.button === 1) closeDoc(t.key); },
      }, pluginIcon(t.pluginId), h('span', { class: 'doc-title' }, pluginCaption(t.pluginId)), pluginBadge(t.pluginId, 'badge'),
      h('button', { class: 'icon-btn small', title: 'Close (Ctrl+W)', onclick: () => closeDoc(t.key) }, iconEl('close')));
    }
    if (isPermsTab(t)) {
      return h('div', {
        class: 'doc-tab' + (docs.active === t.key ? ' active' : ''),
        'data-id': t.key,
        title: 'Permissions: what each plugin and session may do',
        onclick: (e) => { if (!e.target.closest('button')) activateDoc(t.key); },
        onmousedown: (e) => { if (e.button === 1) e.preventDefault(); },
        onauxclick: (e) => { if (e.button === 1) closeDoc(t.key); },
      }, iconEl('shield'), h('span', { class: 'doc-title' }, 'Permissions'),
      h('button', { class: 'icon-btn small', title: 'Close (Ctrl+W)', onclick: () => closeDoc(t.key) }, iconEl('close')));
    }
    if (isGalleryTab(t)) {
      return h('div', {
        class: 'doc-tab' + (docs.active === t.key ? ' active' : ''),
        'data-id': t.key,
        title: 'Get plugins and themes: from the LlamaTree-Plugins and LlamaTree-Themes repositories',
        onclick: (e) => { if (!e.target.closest('button')) activateDoc(t.key); },
        onmousedown: (e) => { if (e.button === 1) e.preventDefault(); },
        onauxclick: (e) => { if (e.button === 1) closeDoc(t.key); },
      }, iconEl('bag'), h('span', { class: 'doc-title' }, gallery.by === 'themes' ? 'Get themes' : 'Get plugins'),
      h('button', { class: 'icon-btn small', title: 'Close (Ctrl+W)', onclick: () => closeDoc(t.key) }, iconEl('close')));
    }
    if (isReviewTab(t)) {
      return h('div', {
        class: 'doc-tab' + (docs.active === t.key ? ' active' : ''),
        'data-id': t.key,
        title: `Review of ${t.name}: its changes, the files you've reviewed, and your comments`,
        onclick: (e) => { if (!e.target.closest('button')) activateDoc(t.key); },
        onmousedown: (e) => { if (e.button === 1) e.preventDefault(); },
        onauxclick: (e) => { if (e.button === 1) closeDoc(t.key); },
      }, iconEl('check'), h('span', { class: 'doc-title' }, 'Review'),
      h('span', { class: 'doc-sub' }, t.name),
      h('button', { class: 'icon-btn small', title: 'Close (Ctrl+W)', onclick: () => closeDoc(t.key) }, iconEl('close')));
    }
    if (isConvTab(t)) {
      return h('div', {
        class: 'doc-tab' + (docs.active === t.key ? ' active' : ''),
        'data-id': t.key,
        title: `${s?.name ?? ''}: the conversation so far`,
        onclick: (e) => { if (!e.target.closest('button')) activateDoc(t.key); },
        onmousedown: (e) => { if (e.button === 1) e.preventDefault(); },
        onauxclick: (e) => { if (e.button === 1) closeDoc(t.key); },
      }, iconEl('chat'), h('span', { class: 'doc-title' }, 'Conversation'),
      h('span', { class: 'doc-sub' }, s?.name ?? ''),
      h('button', { class: 'icon-btn small', title: 'Close (Ctrl+W)', onclick: () => closeDoc(t.key) }, iconEl('close')));
    }
    const sub = t.spec.mode === 'commit' ? t.spec.commit.slice(0, 7) : t.spec.mode === 'staged' ? 'staged' : 'diff';
    return h('div', {
      class: 'doc-tab' + (t.preview ? ' preview' : '') + (docs.active === t.key ? ' active' : ''),
      'data-id': t.key,
      title: `${s?.name ?? ''}: ${t.spec.path} (${sub})${t.preview ? '\nPreview tab — double-click to keep it open' : ''}`,
      onclick: (e) => { if (!e.target.closest('button')) activateDoc(t.key); },
      ondblclick: () => { t.preview = false; renderDocTabs(); },
      onmousedown: (e) => { if (e.button === 1) e.preventDefault(); },
      onauxclick: (e) => { if (e.button === 1) closeDoc(t.key); },
    }, h('span', { class: 'doc-title' }, t.spec.path.split('/').pop()),
    h('span', { class: 'doc-sub' }, `${s?.name ?? ''} · ${sub}`),
    h('button', { class: 'icon-btn small', title: 'Close (Ctrl+W)', onclick: () => closeDoc(t.key) }, iconEl('close')));
  });
  fill($('#docTabs'), state.projectViewOf != null ? null : termTab, tabs);   // a Project view stands alone
  // Split: the terminal and the tab beside it are both on screen; the one without your attention is marked "beside".
  const side = sideTab();
  for (const el of $('#docTabs').querySelectorAll('.doc-tab')) {
    el.classList.toggle('beside', !!side && !el.classList.contains('active') && (el.classList.contains('terminal') || el.dataset.id === side.key));
  }
  revealActive($('#docTabs'), '.doc-tab.active');
  // The project label in the session tab row (or its button down the left) looks selected while its Project view is showing.
  for (const label of document.querySelectorAll('.session-group-label, .nav-view')) label.classList.toggle('active', projectViewShowing(label.dataset.project));
}

async function loadDiff(tab, keepView = false) {
  const seq = ++diffState.seq;
  const s = state.byId.get(tab.sessionId);
  const spec = tab.spec;
  if (!s) return;
  $('#diffSession').textContent = s.name + (spec.mode === 'commit' ? ` · ${spec.commit.slice(0, 7)}` : spec.mode === 'staged' ? ' · Staged' : '');
  if (!keepView) $('#diffSummary').textContent = 'Loading…';

  let result;
  try {
    await loadMonaco();
    result = await request('git.diff', { id: s.id, ...spec });
  } catch (e) {
    if (seq === diffState.seq) { $('#diffSummary').textContent = ''; showNotice(e.message); }
    return;
  }
  if (seq !== diffState.seq) return;

  $('#diffLeftLabel').textContent = result.originalLabel;
  $('#diffRightLabel').textContent = result.modifiedLabel;
  showNotice(result.notice);

  const old = diffEditor.getModel();
  if (keepView && old && old.original.getValue() === result.original && old.modified.getValue() === result.modified) return;
  const view = keepView ? diffEditor.saveViewState() : tab.viewState;

  const lang = languageFor(spec.path);
  diffEditor.setModel({
    original: monaco.editor.createModel(result.original, lang),
    modified: monaco.editor.createModel(result.modified, lang),
  });
  old?.original.dispose();
  old?.modified.dispose();
  diffState.revealFirst = !view;
  if (view) diffEditor.restoreViewState(view);
}

function disposeDiffModels() {
  const m = diffEditor?.getModel();
  diffEditor?.setModel(null);
  m?.original.dispose();
  m?.modified.dispose();
}

function showNotice(text) {
  $('#diffNotice').hidden = !text;
  $('#diffNotice').textContent = text || '';
}

function updateDiffSummary() {
  const changes = diffEditor.getLineChanges() || [];
  diffState.changes = changes;
  let added = 0, removed = 0;
  for (const c of changes) {
    if (c.modifiedEndLineNumber >= c.modifiedStartLineNumber && c.modifiedEndLineNumber > 0) added += c.modifiedEndLineNumber - c.modifiedStartLineNumber + 1;
    if (c.originalEndLineNumber >= c.originalStartLineNumber && c.originalEndLineNumber > 0) removed += c.originalEndLineNumber - c.originalStartLineNumber + 1;
  }
  // An empty side (added/deleted file) still has one empty line; don't count it.
  const m = diffEditor.getModel();
  if (m && m.original.getValueLength() === 0) removed = 0;
  if (m && m.modified.getValueLength() === 0) added = 0;
  const el = $('#diffSummary');
  el.replaceChildren(`${changes.length} change${changes.length === 1 ? '' : 's'}  `, h('span', { class: 'add' }, `+${added}`), ' ', h('span', { class: 'del' }, `−${removed}`));
  $('#diffPrev').disabled = $('#diffNext').disabled = changes.length === 0;
  if (diffState.revealFirst && changes.length) {
    diffState.revealFirst = false;
    goToChange(0, true);
  }
}

function goToChange(dir, absolute = false) {
  const changes = diffState.changes;
  if (!changes.length) return;
  const ed = diffEditor.getModifiedEditor();
  const line = ed.getPosition()?.lineNumber ?? 0;
  const start = (c) => Math.max(1, c.modifiedStartLineNumber || c.modifiedEndLineNumber || 1);
  let target;
  if (absolute) target = changes[dir];
  else if (dir > 0) target = changes.find((c) => start(c) > line) ?? changes[0];
  else target = [...changes].reverse().find((c) => start(c) < line) ?? changes[changes.length - 1];
  const ln = start(target);
  ed.setPosition({ lineNumber: ln, column: 1 });
  ed.revealLineInCenter(ln);
  ed.focus();
}

/** Keeps the visible diff live while the session edits the file. */
function refreshOpenDiff(s) {
  const t = shownDoc();
  if (!t?.spec || t.sessionId !== s.id || t.spec.mode === 'commit') return;   // only a file's diff has a spec
  loadDiff(t, true);
}

function applyDiffOptions() {
  $('#diffDoc').classList.toggle('inline', !diffState.sideBySide);
  $('#diffMode').innerHTML = icon(diffState.sideBySide ? 'sideBySide' : 'inline');
  $('#diffMode').title = diffState.sideBySide ? 'Side-by-side (click for inline)' : 'Inline (click for side-by-side)';
  $('#diffWs').classList.toggle('on', diffState.ignoreWs);
  diffEditor?.updateOptions({ renderSideBySide: diffState.sideBySide, ignoreTrimWhitespace: diffState.ignoreWs });
  review.editor?.updateOptions({ renderSideBySide: diffState.sideBySide, ignoreTrimWhitespace: diffState.ignoreWs });
}

$('#diffPrev').addEventListener('click', () => goToChange(-1));
$('#diffNext').addEventListener('click', () => goToChange(1));
$('#diffMode').addEventListener('click', () => { diffState.sideBySide = !diffState.sideBySide; store.set('diffSideBySide', diffState.sideBySide); applyDiffOptions(); });
$('#diffWs').addEventListener('click', () => { diffState.ignoreWs = !diffState.ignoreWs; store.set('diffIgnoreWs', diffState.ignoreWs); applyDiffOptions(); });
$('#diffOpenFile').addEventListener('click', () => {
  const t = shownDoc();
  if (t?.spec) request('openFile', { id: t.sessionId, path: t.spec.path }).catch((e) => toast(e.message, true));
});
$('#diffDoc').addEventListener('keydown', (e) => {
  if (e.altKey && e.key === 'ArrowDown') { e.preventDefault(); goToChange(1); }
  if (e.altKey && e.key === 'ArrowUp') { e.preventDefault(); goToChange(-1); }
});

// ------------------------------------------------------------------ Review
// A branch's changes against main, file by file, the riskiest first: tick files off as viewed (a tick goes when the file
// changes again), comment on lines, and send the comments to the agent working on the branch as one prompt. After you
// send, approve or mark it reviewed, "Since your review" shows only what changed since then (not what came in from
// main), and each sent comment says whether the lines around it have changed: perhaps addressed. Kept per repository
// and branch on the host (ReviewService).

function isReviewTab(t) { return t?.kind === 'review'; }   // a declaration: tab code above may run first
const REVIEW_POLL_MS = 15_000;
const review = { editor: null, zones: [], hover: [], loadedKey: null, seq: 0 };

/** Opens a branch's review (ref: refs/heads/x or refs/remotes/origin/x), as a tab of the session it's opened from. */
function openReview(s, ref, name) {
  revealSession(s);
  const key = `review|${s.id}|${ref}`;
  if (!docs.tabs.some((t) => t.key === key)) docs.tabs.push({ key, kind: 'review', sessionId: s.id, ref, name, mode: 'all', file: null });
  activateDoc(key);
  // From now on it's in the list of reviews.
  request('git.reviewUpdate', { id: s.id, ref, op: 'start' }).then(() => loadAllReviews(true), () => {});
}

/**
 * Before going to a session or opening a review from it (its tabs are shown only with its project, see tabShown): its
 * project is shown if it's hidden, and it becomes the current session if it's in another project.
 */
function revealSession(s) {
  if (!isVisible(s)) {
    state.hiddenProjects.delete(groupOf(s));
    saveHiddenProjects();
    applyProjectFilter();
  }
  const cur = currentSession();
  if (cur && groupOf(cur) !== groupOf(s) && !(sideBySide() && state.paneIds.includes(s.id))) expand(s.id);
}

const REVIEWS_STALE_MS = 30_000;   // anything done in a review asks again at once (reviewTouched)

/** Every review of the session's repository in a word (s.reviews, by branch name), asked again when it's a while old. */
async function loadReviews(s, force = false) {
  if (!s?.git?.isRepo || s.reviewsLoading || (!force && Date.now() - (s.reviewsAt || 0) < REVIEWS_STALE_MS)) return;
  s.reviewsLoading = true;
  const root = s.git.root;
  try {
    const r = await request('git.reviewSummary', { id: s.id });
    if (s.git?.root === root) s.reviews = r;
  } catch { /* keeps what it had */ } finally {
    s.reviewsLoading = false;
    s.reviewsAt = Date.now();
  }
  if (currentSession() === s) renderGit();
}

/** The repository's base branch by its own name (main, master…), as far as anything here has learned it. */
const baseNameOf = (s) => (s.inflight?.baseBranch || s.drill?.data?.baseBranch || '').replace(/^[^/]+\//, '') || null;

/**
 * Where a review stands, from its summary: 'yours' (your turn: new commits since, comments not sent, or under way),
 * 'agent' (sent, waiting for changes), 'approved', or 'done' (merged, or the branch has gone).
 */
function reviewStage(rs, base = 'main') {
  if (!rs.tip) return { stage: 'done', text: 'The branch has been deleted' };
  if (rs.merged) return { stage: 'done', text: `Merged into ${base}` };
  if (rs.approvedTip && rs.approvedTip === rs.tip) return { stage: 'approved', text: 'Approved: nothing new since' };
  if (rs.reviewedTip && rs.reviewedTip !== rs.tip) return { stage: 'yours', tone: 'warn', text: 'New commits since your review' };
  if (rs.pending) return { stage: 'yours', text: `${plural(rs.pending, 'comment')} written, not sent yet` };
  if (rs.sent) return { stage: 'agent', text: `${plural(rs.sent, 'comment')} sent: waiting for changes` };
  if (rs.reviewedTip) return { stage: 'agent', text: 'Reviewed: waiting for changes' };
  return { stage: 'yours', text: rs.viewed ? `Under way: ${plural(rs.viewed, 'file')} reviewed` : 'Started' };
}

const REVIEW_STAGES = [
  ['yours', 'Your turn'],
  ['agent', 'Waiting for changes'],
  ['approved', 'Approved'],
  ['done', 'Done'],
];

async function forgetReview(s, branch) {
  try {
    await request('git.reviewUpdate', { id: s.id, op: 'forget', branch });
    for (const t of docs.tabs.filter((x) => isReviewTab(x) && x.name === branch)) closeDoc(t.key);
    loadReviews(s, true);
    loadAllReviews(true);
  } catch (e) {
    toast(e.message, true);
  }
}

// ---- The Reviews tab (side panel): every review under way in every repository a session is in, by what it needs
// (your turn, waiting for the agent's changes, approved, done) or by repository, and the branches you could start
// reviewing. Each repository is asked once (git.reviewList), from any session in it.

/** repo (normalised) → { data (ReviewList), roots (the worktrees asked from), name }. */
const allReviews = { repos: new Map(), loading: false, at: 0, more: new Set() };

async function loadAllReviews(force = false) {
  if (allReviews.loading || (!force && Date.now() - allReviews.at < REVIEWS_STALE_MS)) return;
  const byRoot = new Map();   // one session per worktree is enough to ask
  for (const s of state.byId.values()) if (s.git?.isRepo && s.git.root && !byRoot.has(normPath(s.git.root))) byRoot.set(normPath(s.git.root), s);
  allReviews.loading = true;
  const before = reviewsYours();
  try {
    const answers = await Promise.all([...byRoot].map(([root, s]) =>
      request('git.reviewList', { id: s.id }).then((data) => ({ root, data }), () => null)));
    const repos = new Map();
    for (const a of answers) {
      if (!a) continue;
      const key = normPath(a.data.repo);
      if (!repos.has(key)) repos.set(key, { data: a.data, roots: new Set(), name: a.data.repo.split(/[\\/]/).filter(Boolean).pop() });
      repos.get(key).roots.add(a.root);
      // Each session's own summary too, for In flight and Git Changes.
      for (const x of state.byId.values()) if (x.git?.root && normPath(x.git.root) === a.root) { x.reviews = a.data.reviews; x.reviewsAt = Date.now(); }
    }
    allReviews.repos = repos;
  } finally {
    allReviews.loading = false;
    allReviews.at = Date.now();
  }
  if (isTabShown('reviews') || reviewsYours() !== before) renderGit();
}

// Only while the Reviews tab is in sight: open, or in a tab row with its count. In flight and Git Changes ask for their own.
setInterval(() => {
  if (!document.hidden && state.gitVisible && dock.groups.some((g) => groupTabs(g).includes('reviews'))) loadAllReviews();
}, 60_000);

/** How many reviews are waiting on you, in every repository with a session in a shown project: the Reviews tab's count. */
function reviewsYours() {
  let n = 0;
  for (const e of allReviews.repos.values()) {
    if (!repoShown(e)) continue;
    for (const rs of Object.values(e.data.reviews)) if (reviewStage(rs).stage === 'yours') n++;
  }
  return n;
}

const repoSessions = (e) => [...state.byId.values()].filter((x) => x.git?.root && e.roots.has(normPath(x.git.root)));

/** Whether any of a repository's sessions is in a shown project; if none is, its reviews are filtered out. */
const repoShown = (e) => repoSessions(e).some(isVisible);

/** The session a repository's review opens in: one on that branch, else any in the repository; shown ones first. */
function repoSession(e, branch) {
  const inRepo = repoSessions(e).sort((a, b) => isVisible(b) - isVisible(a));
  return inRepo.find((x) => isVisible(x) && x.git.branch === branch) || inRepo.find(isVisible)
    || inRepo.find((x) => x.git.branch === branch) || inRepo[0] || null;
}

function renderReviewsTab(body) {
  loadAllReviews();
  const by = store.get('reviewsBy', 'status') === 'repo' ? 'repo' : 'status';
  const every = [...allReviews.repos.values()].sort((a, b) => a.name.localeCompare(b.name));
  // A repository with no session in a shown project goes to Filtered out, at the bottom: its review would open hidden.
  const repos = every.filter(repoShown);
  const hidden = every.filter((e) => !repoShown(e));
  const several = every.length > 1;
  const base = (e) => e.data.baseBranch?.replace(/^[^/]+\//, '') || 'main';
  const rowsOf = (list) => list.flatMap((e) => Object.entries(e.data.reviews).map(([branch, rs]) => ({ e, branch, rs, ...reviewStage(rs, base(e)) })));
  const rows = rowsOf(repos);
  const active = rows.filter((r) => r.stage !== 'done').length;
  const yours = rows.filter((r) => r.stage === 'yours').length;
  const switchTo = (v) => { store.set('reviewsBy', v); renderGit(); };
  const scope = (v, label, title) => h('button', { class: 'scope-btn' + (by === v ? ' active' : ''), title, onclick: () => switchTo(v) }, label);
  const wrap = h('div', { class: 'repo-log inflight reviews-tab' },
    h('div', { class: 'group-label repo-scope' },
      h('span', { class: 'repo-scope-title' }, allReviews.at ? `${plural(active, 'review')} under way${yours ? ` · ${yours} your turn` : ''}` : 'Reviews'),
      h('span', { class: 'scope-switch' },
        scope('status', 'By status', 'What needs you first, in every repository'),
        scope('repo', 'By repository', 'Each repository with its reviews')),
      h('button', { class: 'icon-btn' + (allReviews.loading ? ' spin' : ''), title: 'Check again', onclick: () => loadAllReviews(true), html: icon('refresh') })));
  const section = (title, count, sub) => h('div', { class: 'if-head' }, title, count != null && h('span', { class: 'count' }, `(${count})`), sub && h('span', { class: 'if-dim review-sub' }, sub));

  if (!allReviews.at) wrap.append(h('div', { class: 'git-message' }, 'Checking…'));
  else if (!every.length) wrap.append(h('div', { class: 'git-message' }, 'No session is in a Git repository.'));
  else if (!repos.length) wrap.append(h('div', { class: 'git-message' }, 'No session in the projects shown is in a Git repository.'));
  else if (!rows.length && hidden.some((e) => Object.keys(e.data.reviews).length)) wrap.append(h('div', { class: 'git-message' }, 'No reviews in the projects shown. The others are under Filtered out, at the bottom.'));
  else if (!rows.length) wrap.append(h('div', { class: 'git-message' }, 'No reviews yet. Start one below, or with Review this branch in Git Changes, or Review on a branch in In flight.'));

  const order = Object.fromEntries(REVIEW_STAGES.map(([st], i) => [st, i]));
  const newest = (a, b) => (b.rs.updated || '').localeCompare(a.rs.updated || '');
  if (by === 'status') {
    for (const [stage, title] of REVIEW_STAGES) {
      const list = rows.filter((r) => r.stage === stage).sort(newest);
      if (list.length) wrap.append(section(title, list.length), ...list.map((r) => reviewCard(r, several)));
    }
  } else {
    for (const e of repos) {
      const list = rows.filter((r) => r.e === e).sort((a, b) => order[a.stage] - order[b.stage] || newest(a, b));
      if (list.length) wrap.append(section(e.name, list.length, e.data.repo), ...list.map((r) => reviewCard(r, false)));
    }
  }

  // Branches with work of their own and no review yet, in each repository: the newest first.
  const startRows = (starts) => {
    for (const e of starts) {
      const all = allReviews.more.has(e.data.repo);
      const list = all ? e.data.unreviewed : e.data.unreviewed.slice(0, 6);
      if (several) wrap.append(h('div', { class: 'review-repo-label' }, e.name));
      wrap.append(...list.map((c) => {
        const s = repoSession(e, c.name);
        return h('div', { class: 'if-step review-start', title: c.subject },
          h('b', {}, c.name), h('span', { class: 'if-files' }, ` · ${relTime(c.date)}`), h('span', { class: 'if-spacer' }),
          h('button', { class: 'btn if-action', disabled: !s, onclick: () => s && openReview(s, c.ref, c.name) }, 'Review'));
      }));
      if (!all && e.data.unreviewed.length > list.length) {
        wrap.append(h('button', { class: 'if-more-btn-text', onclick: () => { allReviews.more.add(e.data.repo); renderGit(); } },
          `${e.data.unreviewed.length - list.length} more`));
      }
    }
  };
  const unreviewed = (list) => list.reduce((n, e) => n + e.data.unreviewed.length, 0);
  const starts = repos.filter((e) => e.data.unreviewed.length);
  if (starts.length) {
    wrap.append(section('Start a review', unreviewed(starts)));
    startRows(starts);
  }

  // Last, folded away: the reviews and branches of repositories whose sessions are all in hidden projects. Opening one
  // shows its project again.
  const hiddenRows = rowsOf(hidden).sort((a, b) => order[a.stage] - order[b.stage] || newest(a, b));
  const hiddenStarts = hidden.filter((e) => e.data.unreviewed.length);
  if (hiddenRows.length || hiddenStarts.length) {
    const open = store.get('reviewsFilteredOpen', false);
    wrap.append(h('button', {
      class: 'if-head review-filtered-head', 'aria-expanded': String(open),
      title: 'Reviews in repositories whose sessions are all in hidden projects. Opening one shows its project.',
      onclick: () => { store.set('reviewsFilteredOpen', !open); renderGit(); },
    }, iconEl(open ? 'chevD' : 'chevR'), 'Filtered out',
    h('span', { class: 'count' }, `(${hiddenRows.length + unreviewed(hiddenStarts)})`),
    h('span', { class: 'if-dim review-sub' }, 'in hidden projects')));
    if (open) {
      wrap.append(...hiddenRows.map((r) => reviewCard(r, true)));
      startRows(hiddenStarts);
    }
  }

  const keep = body.querySelector('.reviews-tab')?.scrollTop ?? 0;
  body.replaceChildren(wrap);
  wrap.scrollTop = keep;
}

/** A review's card: its branch (and repository), who's on it, where it stands, and the button that moves it on. */
function reviewCard(r, showRepo) {
  const s = repoSession(r.e, r.branch);
  const open = () => s && r.rs.ref && openReview(s, r.rs.ref, r.branch);
  const more = (e) => {
    e.stopPropagation();
    const rect = e.currentTarget.getBoundingClientRect();
    showMenu(rect.left, rect.bottom + 2, [
      r.rs.ref && s && { label: 'Open review', action: open },
      r.rs.ref && s && { label: 'Show in graph', action: () => expandBranch(s, { ref: r.rs.ref, name: r.branch }) },
      '-',
      s && { label: 'Forget this review', action: () => forgetReview(s, r.branch) },
      // Merged and still here: the branch has done its job.
      s && r.stage === 'done' && r.rs.merged && r.rs.tip && r.rs.ref?.startsWith('refs/heads/') && { label: 'Delete branch…', danger: true, action: () => deleteBranch(s, r.rs.ref.slice(11)) },
    ]);
  };
  const sessions = [...state.byId.values()].filter((x) => x.git?.branch === r.branch && x.git?.root && r.e.roots.has(normPath(x.git.root)));
  return h('div', { class: `if-card kind-${branchKind(r.branch)}` },
    h('div', { class: 'if-line' },
      showRepo && h('span', { class: 'review-repo', title: r.e.data.repo }, r.e.name),
      h('button', { class: 'if-name focusable', disabled: !r.rs.ref || !s, title: r.rs.ref ? `Open the review of ${r.branch}` : r.branch, onclick: open }, r.branch),
      ...sessions.map((x) => h('button', { class: 'if-session', title: `${x.name}: ${statusText(x)}\nClick to go to it`, onclick: () => { revealSession(x); expand(x.id); } }, statusDot(x), x.name)),
      h('span', { class: 'if-spacer' }),
      h('button', { class: 'icon-btn if-more-btn', title: 'More', onclick: more, html: icon('more') })),
    h('div', { class: 'if-line if-next' },
      h('span', { class: 'if-status' + (r.tone ? ' ' + r.tone : r.stage === 'approved' ? ' ok' : '') }, r.text),
      r.stage === 'done'
        ? h('button', { class: 'btn if-action', disabled: !s, onclick: () => s && forgetReview(s, r.branch) }, 'Forget')
        : h('button', { class: 'btn if-action' + (r.stage === 'yours' ? ' primary' : ''), disabled: !r.rs.ref || !s, onclick: open },
          r.stage === 'yours' && r.rs.reviewedTip ? 'Review changes' : r.stage === 'yours' ? 'Continue' : 'Open')),
    h('div', { class: 'if-line if-meta' },
      r.rs.open > 0 && h('span', {}, plural(r.rs.open, 'open comment')),
      r.rs.viewed > 0 && h('span', {}, `${plural(r.rs.viewed, 'file')} reviewed`),
      r.rs.updated && h('span', { class: 'if-dim' }, `last touched ${relTime(r.rs.updated)}`)));
}

/** Git Changes: the current branch's review, a click away (not on the base branch). */
function reviewStrip(s) {
  const g = s.git;
  const base = baseNameOf(s);
  if (!g.branch || g.branch.startsWith('(') || [base, 'main', 'master'].includes(g.branch)) return null;
  loadReviews(s);
  const rs = s.reviews?.[g.branch];
  const st = rs && reviewStage(rs, base || 'main');
  return h('div', { class: 'review-strip' },
    iconEl('check'),
    h('span', { class: 'review-strip-text' + (st?.tone ? ' ' + st.tone : '') }, st ? st.text : `Review ${g.branch} before it goes into ${base || 'main'}`),
    h('button', { class: 'btn' + (st?.stage === 'yours' || !st ? ' primary' : ''), onclick: () => openReview(s, 'refs/heads/' + g.branch, g.branch) },
      !st ? 'Review this branch' : st.stage === 'yours' && rs.reviewedTip ? 'Review changes' : 'Open review'));
}

async function loadReview(tab, quiet = false) {
  if (tab.loading) return;
  tab.loading = true;
  if (!quiet) renderReview(tab);
  try {
    const data = await request('git.review', { id: tab.sessionId, ref: tab.ref });
    const changed = !tab.data || tab.data.tip !== data.tip || JSON.stringify(tab.data.comments) !== JSON.stringify(data.comments);
    tab.data = data;
    tab.error = null;
    if (!data.since && tab.mode === 'since') tab.mode = 'all';
    if (quiet && !changed) return;
  } catch (e) {
    tab.error = e.message;
  } finally {
    tab.loading = false;
  }
  if (docs.shown === tab) renderReview(tab);
}

function showReview(tab) {
  if (!tab.data || tab.error) loadReview(tab); else renderReview(tab);
  loadReview(tab, true);   // what's there may have moved on since
}

setInterval(() => {
  const tab = shownDoc();
  if (isReviewTab(tab) && !document.hidden && !tab.loading) loadReview(tab, true);
}, REVIEW_POLL_MS);

/** What to look at closely, what to fold away (lockfiles, generated files), and the rest. */
function reviewRisk(f) {
  const p = f.path.toLowerCase();
  const name = p.split('/').pop();
  if (/^(package-lock\.json|yarn\.lock|pnpm-lock\.yaml|packages\.lock\.json|cargo\.lock|poetry\.lock|gemfile\.lock|composer\.lock|go\.sum)$/.test(name) || name.endsWith('.lock')) return { group: 'folded', why: 'lockfile' };
  if (/\.min\.(js|css)$|\.generated\.|\.g\.cs$|\.designer\.cs$|(^|\/)(dist|out)\/|__snapshots__\/|\.snap$/.test(p)) return { group: 'folded', why: 'generated' };
  if (/^\.github\/workflows\/|azure-pipelines|\.gitlab-ci|^\.circleci\/|jenkinsfile/.test(p)) return { group: 'risk', why: 'CI' };
  if (/(^|\/)migrations?\//.test(p)) return { group: 'risk', why: 'migration' };
  if (/auth|security|crypto|secret|token|password|permission|trust/.test(p)) return { group: 'risk', why: 'security' };
  if (/\.(csproj|props|targets)$|(^|\/)dockerfile$|(^|\/)package\.json$|appsettings[^/]*\.json$|(^|\/)\.env|\.config$/.test(p)) return { group: 'risk', why: 'config' };
  if (f.status === 'D') return { group: 'risk', why: 'deleted' };
  if (f.removed >= 150) return { group: 'risk', why: `−${f.removed}` };
  return { group: 'changes', why: null };
}
const isTestPath = (p) => /(^|\/)(tests?|specs?|__tests__)\/|[._-](test|tests|spec)\.[a-z0-9]+$/i.test(p);
const isDocPath = (p) => /\.(md|txt|rst|adoc)$|(^|\/)docs?\//i.test(p);

const reviewViewed = (d, f) => d.viewed[f.path] === f.blob;
const reviewFiles = (tab) => (tab.mode === 'since' && tab.data.since ? tab.data.since.files : tab.data.files);
const openComments = (d) => d.comments.filter((c) => c.comment.state !== 'resolved');

/** The files in the order they're reviewed: what to look at closely, then the rest, then the folded ones. */
function reviewOrder(files) {
  const rank = { risk: 0, changes: 1, folded: 2 };
  return files.map((f) => ({ f, risk: reviewRisk(f) })).sort((a, b) => rank[a.risk.group] - rank[b.risk.group] || a.f.path.localeCompare(b.f.path));
}

/** Something in the review changed: the summaries (Reviews, In flight, Git Changes) are asked for again. */
function reviewTouched(tab) {
  const s = state.byId.get(tab.sessionId);
  if (s) s.reviewsAt = 0;
  loadAllReviews(true);   // which also brings each session's own summary up to date
}

function setViewed(tab, f, on) {
  reviewTouched(tab);
  const d = tab.data;
  if (on) d.viewed[f.path] = f.blob; else delete d.viewed[f.path];
  request('git.reviewUpdate', { id: tab.sessionId, ref: tab.ref, op: 'viewed', path: f.path, blob: on ? f.blob : null }).catch((e) => toast(e.message, true));
  // Ticking the file you're on moves on to the next one not viewed yet.
  if (on && tab.file === f.path) {
    const next = reviewOrder(reviewFiles(tab)).find((x) => !reviewViewed(d, x.f) && x.risk.group !== 'folded');
    if (next) tab.file = next.f.path;
  }
  renderReview(tab);
}

function renderReview(tab) {
  if (docs.shown !== tab) return;
  const s = state.byId.get(tab.sessionId);
  const d = tab.data;
  const bar = $('#reviewBar');
  if (!d) {
    fill(bar, h('span', { class: 'diff-summary' }, 'Review'), h('span', { class: 'dim' }, tab.name));
    fill($('#reviewFiles'));
    fill($('#reviewFileHead'));
    $('#reviewEmpty').hidden = false;
    $('#reviewEmpty').textContent = tab.error ? `Could not load the review: ${tab.error}` : 'Loading…';
    $('#reviewEditor').hidden = true;
    return;
  }
  const files = reviewFiles(tab);
  const ordered = reviewOrder(files);
  if (!files.some((f) => f.path === tab.file)) tab.file = (ordered.find((x) => !reviewViewed(d, x.f) && x.risk.group !== 'folded') ?? ordered[0])?.f.path ?? null;
  const viewedCount = files.filter((f) => reviewViewed(d, f)).length;
  const sessions = [...state.byId.values()].filter((x) => x.git?.branch === d.branch);
  const base = d.baseBranch?.replace(/^[^/]+\//, '') || 'main';

  // The bar: the branch, who's on it, all or since your review, and how far through it you are.
  const seg = (mode, label, title) => h('button', {
    class: 'seg-btn' + (tab.mode === mode ? ' active' : ''), title,
    onclick: () => { tab.mode = mode; tab.file = null; renderReview(tab); },
  }, label);
  fill(bar,
    h('span', { class: 'diff-summary' }, 'Review'),
    h('b', { class: 'review-branch' }, d.branch),
    ...sessions.map((x) => h('button', { class: 'if-session', title: `${x.name}: ${statusText(x)}\nClick to go to it`, onclick: () => { revealSession(x); expand(x.id); } }, statusDot(x), x.name)),
    h('span', { class: 'dim', title: `${plural(d.ahead, 'commit')} ${base} doesn't have; ${plural(d.behind, 'commit')} on ${base} it doesn't have` }, `↑${d.ahead} ↓${d.behind} against ${base}`),
    d.approvedTip && h('span', { class: 'review-badge ok' }, d.approvedTip === d.tip ? 'Approved' : 'Approved earlier'),
    h('span', { class: 'spacer' }),
    d.since && h('div', { class: 'seg' },
      seg('all', `All changes · ${d.files.length}`, `Everything ${d.branch} changes against ${base}`),
      seg('since', `Since your review · ${d.since.files.length}`, `Only what changed since you reviewed it ${relTime(d.since.at)}`)),
    h('div', { class: 'review-progress', title: `${viewedCount} of ${plural(files.length, 'file')} ticked as reviewed` },
      h('span', {}, `${viewedCount} of ${plural(files.length, 'file')} reviewed`),
      h('span', { class: 'review-meter' }, h('span', { style: `width:${files.length ? Math.round((viewedCount / files.length) * 100) : 0}%` }))),
    h('span', { class: 'sep' }),
    reviewActions(tab, s),
    h('button', { class: 'icon-btn', title: 'Refresh', onclick: () => loadReview(tab), html: icon('refresh') }));

  // The files
  const list = $('#reviewFiles');
  const keep = list.scrollTop;
  const commentCount = (path) => openComments(d).filter((c) => c.comment.path === path).length;
  const row = ({ f, risk }) => {
    const viewed = reviewViewed(d, f);
    const was = !viewed && d.viewed[f.path] != null;
    const n = commentCount(f.path);
    const dir = f.path.includes('/') ? f.path.slice(0, f.path.lastIndexOf('/') + 1) : '';
    return h('div', {
      class: 'review-file' + (tab.file === f.path ? ' selected' : '') + (viewed ? ' viewed' : ''),
      title: `${f.origPath ? `${f.origPath} → ` : ''}${f.path}${f.binary ? '\nBinary' : `\n+${f.added} −${f.removed}`}${was ? '\nChanged since you reviewed it' : ''}`,
      onclick: (e) => { if (e.target.tagName !== 'INPUT') { tab.file = f.path; renderReview(tab); } },
    },
    h('input', { type: 'checkbox', checked: viewed, 'aria-label': `Reviewed ${f.path}`, title: 'Reviewed', onchange: (e) => setViewed(tab, f, e.target.checked) }),
    h('span', { class: 'review-status st-' + f.status }, f.status),
    h('span', { class: 'review-path' }, h('span', { class: 'dim' }, dir), f.path.slice(dir.length)),
    n > 0 && h('span', { class: 'review-count', title: plural(n, 'open comment') }, String(n)),
    was ? h('span', { class: 'review-why warn' }, 'changed')
      : risk.why ? h('span', { class: 'review-why' + (risk.group === 'risk' ? ' warn' : '') }, risk.why)
      : !f.binary && h('span', { class: 'review-why' }, h('span', { class: 'add' }, `+${f.added}`), ' ', h('span', { class: 'del' }, `−${f.removed}`)));
  };
  const group = (title, items, cls) => items.length > 0 && [h('div', { class: 'review-group ' + (cls || '') }, title, h('span', { class: 'dim' }, ` ${items.length}`)), ...items.map(row)];
  const risky = ordered.filter((x) => x.risk.group === 'risk');
  const rest = ordered.filter((x) => x.risk.group === 'changes');
  const folded = ordered.filter((x) => x.risk.group === 'folded');
  tab.showFolded ??= false;
  // Source changed with no test changed: worth asking about.
  const code = d.files.filter((f) => !isTestPath(f.path) && !isDocPath(f.path) && reviewRisk(f).group === 'changes' && f.status !== 'D');
  const untested = code.length > 0 && !d.files.some((f) => isTestPath(f.path));
  fill(list,
    tab.mode === 'since' && d.since && h('div', { class: 'review-since' },
      h('b', {}, `Since you reviewed it ${relTime(d.since.at)}`),
      h('div', {}, `${plural(d.since.commits, 'commit')} on ${d.branch}`),
      d.since.baseCommits > 0 && h('div', { class: 'dim' }, `${base} merged in (${plural(d.since.baseCommits, 'commit')}): left out`)),
    !files.length && h('div', { class: 'git-message' }, tab.mode === 'since' ? `None of ${d.branch}'s own files changed since your review.` : `${d.branch} has no changes against ${base}.`),
    group('Look closely', risky, 'warn'),
    group(risky.length ? 'Changes' : 'Files', rest),
    folded.length > 0 && h('div', { class: 'review-group folded', onclick: () => { tab.showFolded = !tab.showFolded; renderReview(tab); } },
      iconEl(tab.showFolded ? 'chevD' : 'chevR'), 'Folded away', h('span', { class: 'dim' }, ` ${folded.length} lockfiles and generated files`)),
    tab.showFolded && folded.map(row),
    untested && h('div', { class: 'review-note' }, iconEl('warn'), h('span', {}, `No test changed, though ${plural(code.length, 'file')} of code did: `,
      h('span', { class: 'dim' }, fileList(code.map((f) => f.path), 3)))));
  list.scrollTop = keep;

  showReviewFile(tab);
}

/** The diff of the selected file, with its comments between the lines. */
async function showReviewFile(tab) {
  const d = tab.data;
  const f = reviewFiles(tab).find((x) => x.path === tab.file);
  const head = $('#reviewFileHead');
  $('#reviewEmpty').hidden = !!f;
  $('#reviewEditor').hidden = !f;
  if (!f) { fill(head); $('#reviewEmpty').textContent = reviewFiles(tab).length ? 'Pick a file.' : ''; review.loadedKey = null; return; }
  const parent = tab.mode === 'since' && d.since ? d.since.tip : d.from;
  const viewed = reviewViewed(d, f);
  fill(head,
    h('b', {}, f.path), f.origPath && h('span', { class: 'dim' }, ` from ${f.origPath}`),
    !f.binary && [h('span', { class: 'add' }, ` +${f.added}`), h('span', { class: 'del' }, ` −${f.removed}`)],
    tab.mode === 'since' && h('span', { class: 'dim' }, ' since your review'),
    h('span', { class: 'spacer' }),
    h('button', { class: 'btn', title: 'A comment on the whole file', onclick: () => startDraft(tab, f.path, 0) }, 'Comment on file'),
    h('button', { class: 'btn', title: 'Open the file in your editor', onclick: () => request('openFile', { id: tab.sessionId, path: f.path }).catch((e) => toast(e.message, true)) }, 'Open file'),
    h('label', { class: 'review-viewed' + (viewed ? ' on' : ''), title: 'Tick this file off as reviewed and go on to the next. It comes unticked if it changes again' },
      h('input', { type: 'checkbox', checked: viewed, onchange: (e) => setViewed(tab, f, e.target.checked) }), 'Reviewed'));

  const key = [tab.key, d.tip, parent, f.path].join('|');
  if (review.loadedKey === key) { layoutReviewZones(tab); return; }
  review.loadedKey = key;
  const seq = ++review.seq;
  let result;
  try {
    await loadMonaco();
    ensureReviewEditor();
    result = await request('git.diff', { id: tab.sessionId, mode: 'commit', commit: d.tip, parent, path: f.path, origPath: f.origPath });
  } catch (e) {
    if (seq === review.seq) { review.loadedKey = null; toast(e.message, true); }
    return;
  }
  if (seq !== review.seq || docs.shown !== tab) return;
  const old = review.editor.getModel();
  const lang = languageFor(f.path);
  review.editor.setModel({ original: monaco.editor.createModel(result.original, lang), modified: monaco.editor.createModel(result.modified, lang) });
  old?.original.dispose();
  old?.modified.dispose();
  review.editor.getModifiedEditor().setScrollTop(0);
  layoutReviewZones(tab);
  // Its first change in view, once the diff is worked out.
  const once = review.editor.onDidUpdateDiff(() => {
    once.dispose();
    const c = review.editor.getLineChanges()?.[0];
    if (c && seq === review.seq) review.editor.getModifiedEditor().revealLineNearTop(Math.max(1, (c.modifiedStartLineNumber || 1) - 3));
  });
}

function ensureReviewEditor() {
  if (review.editor) return;
  review.editor = monaco.editor.createDiffEditor($('#reviewEditor'), {
    theme: diffTheme(), automaticLayout: true, readOnly: true, originalEditable: false,
    renderSideBySide: diffState.sideBySide, ignoreTrimWhitespace: diffState.ignoreWs, renderIndicators: true, renderOverviewRuler: true,
    enableSplitViewResizing: true, useInlineViewWhenSpaceIsLimited: true,
    fontFamily: '"Cascadia Mono", Consolas, Menlo, "DejaVu Sans Mono", monospace', fontSize: 13,
    scrollBeyondLastLine: false, minimap: { enabled: false }, glyphMargin: true, folding: false,
    renderLineHighlight: 'line', stickyScroll: { enabled: false }, diffAlgorithm: 'advanced',
  });
  const ed = review.editor.getModifiedEditor();
  const T = monaco.editor.MouseTargetType;
  // A + in the margin of the line under the pointer: click it (or the line number) to comment on that line.
  ed.onMouseMove((e) => {
    const line = e.target.position?.lineNumber;
    review.hover = ed.deltaDecorations(review.hover, line ? [{ range: new monaco.Range(line, 1, line, 1), options: { glyphMarginClassName: 'review-add-glyph', glyphMarginHoverMessage: { value: 'Comment on this line' } } }] : []);
  });
  ed.onMouseLeave(() => { review.hover = ed.deltaDecorations(review.hover, []); });
  ed.onMouseDown((e) => {
    if (e.target.type !== T.GUTTER_GLYPH_MARGIN && e.target.type !== T.GUTTER_LINE_NUMBERS) return;
    const tab = shownDoc();
    const line = e.target.position?.lineNumber;
    if (isReviewTab(tab) && line) startDraft(tab, tab.file, line);
  });
  ed.onDidScrollChange(placeReviewZones);
  ed.onDidLayoutChange(() => layoutReviewZones(shownDoc()));
}

function startDraft(tab, path, line) {
  tab.draft = { path, line, text: tab.draft?.path === path && tab.draft.line === line ? tab.draft.text : '' };
  tab.editing = null;
  layoutReviewZones(tab);
  setTimeout(() => document.querySelector('.review-zone textarea')?.focus(), 0);
}

async function addComment(tab) {
  const t = tab.draft;
  const text = t?.text.trim();
  if (!text) return;
  const model = review.editor?.getModel()?.modified;
  const lineText = t.line > 0 && model && t.line <= model.getLineCount() ? model.getLineContent(t.line) : null;
  try {
    const c = await request('git.reviewUpdate', { id: tab.sessionId, ref: tab.ref, op: 'add', path: t.path, line: t.line, lineText, text });
    tab.data.comments.push({ comment: c, line: t.line, changed: false, gone: false });
    tab.draft = null;
    reviewTouched(tab);
    renderReview(tab);
  } catch (e) {
    toast(e.message, true);
  }
}

async function changeComment(tab, cv, change) {
  try {
    if (change === 'delete') {
      await request('git.reviewUpdate', { id: tab.sessionId, ref: tab.ref, op: 'delete', commentId: cv.comment.id });
      tab.data.comments = tab.data.comments.filter((x) => x !== cv);
    } else {
      await request('git.reviewUpdate', { id: tab.sessionId, ref: tab.ref, op: 'edit', commentId: cv.comment.id, ...change });
      cv.comment = { ...cv.comment, ...change };
    }
    tab.editing = null;
    reviewTouched(tab);
    renderReview(tab);
  } catch (e) {
    toast(e.message, true);
  }
}

/** One comment between the lines: what it says, where it stands, and what you can do with it. */
function commentBox(tab, cv) {
  const c = cv.comment;
  if (tab.editing === c.id) {
    const area = h('textarea', { rows: 3, 'aria-label': 'Comment' });
    area.value = c.text;
    return h('div', { class: 'review-comment' }, area,
      h('div', { class: 'review-comment-actions' },
        h('button', { class: 'btn', onclick: () => { tab.editing = null; layoutReviewZones(tab); } }, 'Cancel'),
        h('button', { class: 'btn primary', onclick: () => changeComment(tab, cv, { text: area.value }) }, 'Save')));
  }
  const badge = c.state === 'pending' ? h('span', { class: 'review-badge warn' }, cv.changed ? 'Pending · lines changed since' : 'Pending')
    : c.state === 'resolved' ? h('span', { class: 'review-badge' }, 'Resolved')
    : cv.changed ? h('span', { class: 'review-badge ok', title: 'The lines around it changed since you sent it: check whether that addressed it' }, 'Changed since sent: check it')
    : h('span', { class: 'review-badge', title: `Sent ${relTime(c.sentAt)}; these lines haven't changed since` }, 'Sent · not changed yet');
  return h('div', { class: 'review-comment ' + c.state + (cv.changed && c.state === 'sent' ? ' changed' : '') },
    h('div', { class: 'review-comment-head' }, badge, c.line === 0 && h('span', { class: 'dim' }, 'the whole file')),
    h('div', { class: 'review-comment-text' }, c.text),
    h('div', { class: 'review-comment-actions' },
      c.state === 'pending' && [
        h('button', { class: 'btn', onclick: () => { tab.editing = c.id; tab.draft = null; layoutReviewZones(tab); } }, 'Edit'),
        h('button', { class: 'btn', onclick: () => changeComment(tab, cv, 'delete') }, 'Delete')],
      c.state === 'sent' && [
        h('button', { class: 'btn', title: 'Send it again with your next review', onclick: () => changeComment(tab, cv, { state: 'pending' }) }, 'Ask again'),
        h('button', { class: 'btn' + (cv.changed ? ' primary' : ''), onclick: () => changeComment(tab, cv, { state: 'resolved' }) }, 'Resolve')],
      c.state === 'resolved' && h('button', { class: 'btn', onclick: () => changeComment(tab, cv, { state: 'sent' }) }, 'Reopen')));
}

/** The comments of the file shown (and a draft), each in a gap opened after its line. */
function layoutReviewZones(tab) {
  if (!review.editor || !isReviewTab(tab) || docs.shown !== tab) return;
  const ed = review.editor.getModifiedEditor();
  const old = review.zones;
  review.zones = [];
  ed.changeViewZones((acc) => { for (const z of old) acc.removeZone(z.zoneId); });
  for (const z of old) ed.removeOverlayWidget(z.widget);
  const model = ed.getModel();
  if (!model || !tab.data) return;
  const lines = model.getLineCount();
  const byLine = new Map();
  const put = (line, el) => { const at = Math.min(Math.max(0, line), lines); byLine.set(at, [...(byLine.get(at) || []), el]); };
  for (const cv of tab.data.comments) if (cv.comment.path === tab.file && cv.comment.state !== 'resolved') put(cv.line, commentBox(tab, cv));
  const t = tab.draft;
  if (t && t.path === tab.file) {
    const area = h('textarea', { rows: 3, placeholder: t.line ? `Comment on line ${t.line}…` : 'Comment on the whole file…', 'aria-label': 'Comment',
      oninput: (e) => { t.text = e.target.value; },
      onkeydown: (e) => {
        if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); addComment(tab); }
        if (e.key === 'Escape') { e.preventDefault(); tab.draft = null; layoutReviewZones(tab); }
      } });
    area.value = t.text;
    put(t.line, h('div', { class: 'review-comment draft' },
      h('div', { class: 'review-comment-head dim' }, t.line ? `Line ${t.line}` : 'The whole file', ' · goes to the agent with your review'), area,
      h('div', { class: 'review-comment-actions' },
        h('button', { class: 'btn', onclick: () => { tab.draft = null; layoutReviewZones(tab); } }, 'Cancel'),
        h('button', { class: 'btn primary', title: 'Ctrl+Enter', onclick: () => addComment(tab) }, 'Add to review'))));
  }
  const info = ed.getLayoutInfo();
  for (const [line, els] of byLine) {
    const node = h('div', { class: 'review-zone', style: `width:${Math.max(200, info.contentWidth - info.verticalScrollbarWidth - 24)}px` }, els);
    // An overlay widget placed by coordinates over a gap (a view zone) opened after the line: Monaco keeps a zone's own
    // contents from taking clicks and typing, so the comment sits over it instead.
    const z = { line, node, top: -9999, left: info.contentLeft };
    z.widget = { getId: () => 'review-zone-' + line, getDomNode: () => node, getPosition: () => ({ preference: { top: z.top, left: z.left } }) };
    ed.addOverlayWidget(z.widget);
    z.height = (node.offsetHeight || 96) + 10;   // measured as it's placed (unmeasured while the page is hidden)
    ed.changeViewZones((acc) => { z.zoneId = acc.addZone({ afterLineNumber: line, heightInPx: z.height, domNode: h('div') }); });
    review.zones.push(z);
  }
  placeReviewZones();
}

/** Puts each comment over its gap, wherever the diff has scrolled to. */
function placeReviewZones() {
  if (!review.editor) return;
  const ed = review.editor.getModifiedEditor();
  const lineHeight = ed.getOption(monaco.editor.EditorOption.lineHeight);
  const scroll = ed.getScrollTop();
  const height = ed.getLayoutInfo().height;
  for (const z of review.zones) {
    // A gap after line n starts where line n ends (n 0: at the very top).
    z.top = (z.line > 0 ? ed.getTopForLineNumber(z.line) + lineHeight : 0) - scroll + 5;
    z.node.style.display = z.top > height || z.top + z.height < 0 ? 'none' : '';
    ed.layoutOverlayWidget(z.widget);
  }
}

/**
 * What applies to the whole review, in the bar at the top: where its comments stand, and finishing for now, approving,
 * or sending the comments. (What applies to one file sits on the line below, above its diff.)
 */
function reviewActions(tab, s) {
  const d = tab.data;
  const pending = d.comments.filter((c) => c.comment.state === 'pending');
  const sent = d.comments.filter((c) => c.comment.state === 'sent');
  const changed = sent.filter((c) => c.changed).length;
  const gone = openComments(d).filter((c) => c.gone);
  const finish = (approve) => markReviewed(tab, [], approve);
  const status = [
    sent.length && `${sent.length} sent${changed ? `, ${changed} to check` : ''}`,
    gone.length && `${gone.length} on files no longer changed`,
  ].filter(Boolean).join(' · ');
  return [
    status && h('span', { class: 'dim review-status-text', title: 'Comments sent to the agent, and those whose lines have changed since' }, status),
    h('button', { class: 'btn', title: `Finish reviewing ${d.branch} for now, without approving it or sending anything: the whole branch as it is now counts as reviewed, so what changes after this shows under Since your review`,
      onclick: () => finish(false) }, 'Finish for now'),
    h('button', { class: 'btn', title: `Approve the whole of ${d.branch} as it is now`, disabled: d.approvedTip === d.tip, onclick: () => finish(true) },
      d.approvedTip === d.tip ? 'Approved' : 'Approve'),
    h('button', { class: 'btn primary', disabled: !pending.length, title: pending.length ? 'Send your comments to the agent as one prompt' : 'Comments you write wait here until you send them',
      onclick: () => sendReviewDialog(tab, s) }, pending.length ? `Send ${plural(pending.length, 'comment')}…` : 'Send comments'),
  ];
}

async function markReviewed(tab, sent, approve) {
  try {
    await request('git.reviewUpdate', { id: tab.sessionId, ref: tab.ref, op: 'reviewed', sent, approve });
    tab.mode = 'all';
    const s = state.byId.get(tab.sessionId);
    reviewTouched(tab);
    if (s && state.repoView === 'inflight') loadInFlight(s);   // its card says where the review stands
    await loadReview(tab, true);
    renderReview(tab);
  } catch (e) {
    toast(e.message, true);
  }
}

/** The prompt a review goes to the agent as: each comment with its file, line and the line it's on. */
function reviewPrompt(d, comments, note) {
  const items = comments.map((cv, i) => {
    const c = cv.comment;
    const where = cv.line > 0 ? `${c.path}:${cv.line}` : `${c.path} (the whole file)`;
    const quote = cv.line > 0 && c.lineText ? `\n   > ${c.lineText}` : '';
    return `${i + 1}. ${where}${quote}\n   ${c.text.replace(/\n/g, '\n   ')}`;
  });
  return `Review of ${d.branch} at ${d.tip.slice(0, 7)}. Please address these comments, then commit:\n\n${items.join('\n\n')}${note ? `\n\n${note}` : ''}`;
}

function sendReviewDialog(tab, s) {
  const d = tab.data;
  const pending = d.comments.filter((c) => c.comment.state === 'pending');
  // The sessions on this branch first, then the project's others.
  const on = [...state.byId.values()].filter((x) => x.git?.branch === d.branch);
  const others = [...state.byId.values()].filter((x) => !on.includes(x) && s && groupOf(x) === groupOf(s));
  const targets = [...on, ...others];
  let note = '';
  const preview = h('pre', { class: 'review-prompt' }, reviewPrompt(d, pending, note));
  const select = h('select', { class: 'review-target', 'aria-label': 'Send to' },
    targets.map((x) => h('option', { value: x.id }, `${x.name} · ${statusText(x)}${on.includes(x) ? ` · on ${d.branch}` : ''}`)));
  const send = async () => {
    const target = state.byId.get(select.value);
    if (!target) return;
    if (!target.running) { toast(`"${target.name}" isn't running. Start it, then send again.`, true); return; }
    closeModal();
    typeReview(target, reviewPrompt(d, pending, note));
    await markReviewed(tab, pending.map((c) => c.comment.id), false);
    toast(`Sent ${plural(pending.length, 'comment')} to ${target.name}.`);
  };
  openModal('Send your review', h('div', { class: 'review-send' },
    h('p', {}, `The comments go to the session you pick as one prompt, each with its file and line. Afterwards each one shows whether the lines around it changed.`),
    targets.length ? h('label', { class: 'review-field' }, h('span', { class: 'dim' }, 'Send to'), select)
      : h('p', { class: 'dim' }, `No session is open in this project. Copy the review and paste it where you like.`),
    h('div', { class: 'dim' }, 'What it will read'),
    preview,
    h('label', { class: 'review-field' }, h('span', { class: 'dim' }, 'A note at the end (optional)'),
      h('input', { type: 'text', placeholder: 'Otherwise looks good.', oninput: (e) => { note = e.target.value.trim(); preview.textContent = reviewPrompt(d, pending, note); } }))),
  [
    h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('button', { class: 'btn', title: 'Copy the review as text; nothing is sent or marked', onclick: () => { navigator.clipboard.writeText(reviewPrompt(d, pending, note)); toast('Copied the review.'); } }, 'Copy'),
    targets.length > 0 && h('button', { class: 'btn primary', onclick: send }, `Send ${plural(pending.length, 'comment')}`),
  ]);
}

/** Types the review into the session and sends it, waiting for a pause if you're typing in it (as controlPrompt does). */
function typeReview(target, text, tries = 0) {
  if (!target.running) return;
  if (performance.now() - target.act.lastIn < 5000) {
    if (tries < 60) setTimeout(() => typeReview(target, text, tries + 1), 1000);
    else toast(`The review wasn't sent to "${target.name}": you were typing in it. Send it again from the Review tab.`, true);
    return;
  }
  target.term.paste(typeable(text, '\n\t'));
  enterAfterTyping(target);
}

// ------------------------------------------------------------------ conversation rail and Conversation tab
// In its full-screen mode Claude keeps no terminal scrollback, so the rail outlines the conversation from the agent's own
// transcript (one tick per prompt; see AgentProfile.ReadConversation), and the Conversation tab shows the whole of it
// as text the app can scroll.

const CONV_POLL_MS = 3000;
const RAIL_PAD = 48;   // kept clear of ticks, half at each end of a rail (Copy last reply is at a terminal's rail's head); as in app.css
const convKey = (sessionId) => 'conv|' + sessionId;
const isConvTab = (t) => t?.kind === 'conv';

/**
 * Fetches the session's conversation: the outline for the rail (s.conv) or everything for the tab (s.convFull).
 * Resolves true when what the page has changed.
 */
async function loadConversation(s, full) {
  const slot = full ? 'convFull' : 'conv';
  const busy = slot + 'Loading';
  if (s[busy]) return false;
  s[busy] = true;
  try {
    const have = s[slot];
    const r = await request('conversation', { id: s.id, full, sessionId: have?.sessionId, version: have?.version, count: have?.turns.length ?? 0 });
    if (!r.found) {
      s[slot] = null;
      return !!have;
    }
    if (r.unchanged) return false;
    // Only the turns from r.from on were sent; earlier ones are as the page already has them.
    if (r.from > 0 && have?.sessionId === r.sessionId) r.turns = have.turns.slice(0, r.from).concat(r.turns);
    s[slot] = r;
    return true;
  } catch {
    return false;   // the session went away, or its Claude is between conversations
  } finally {
    s[busy] = false;
  }
}

setInterval(async () => {
  if (document.hidden) return;
  const tab = shownDoc();
  if (isConvTab(tab)) {
    const s = state.byId.get(tab.sessionId);
    if (s?.running && await loadConversation(s, true) && docs.shown === tab) renderConversation(s, tab);
  }
  if (!tab || tab === sideTab() || docs.paneOf) {   // terminals are on screen: each one's rail follows it
    for (const id of state.paneIds) {
      const s = state.byId.get(id);
      if (s?.running && id !== docs.paneOf) refreshTermRail(s);
    }
  }
}, CONV_POLL_MS);

// ---- Find: what was said in the sessions' conversations
// A box in the top bar that finds text in the conversation each session is in (its prompts and the agent's answers, as
// the Conversation tab shows them). Nothing shows until something is typed: then the places found drop down under the
// box, and picking one opens that session's Conversation tab there. Each session is asked on its own
// (conversation.find), so one on a server is asked there, results come in as they're found, and a newer search just
// stops listening to the old.

const FIND_AT_ONCE = 3;
const findView = { box: null, input: null, pop: null, status: null, out: null, q: '', run: 0, asked: 0, pending: 0, results: [], timer: 0 };

function buildFind() {
  const v = findView;
  v.input = h('input', { type: 'search', placeholder: 'Find in conversations…', 'aria-label': 'Find in your sessions’ conversations', spellcheck: 'false' });
  v.box = h('label', { id: 'findBox', class: 'find-box', title: 'Find what was said in your sessions’ conversations (Ctrl+Shift+F)' }, iconEl('search'), v.input);
  v.status = h('div', { class: 'find-status' });
  v.out = h('div', { class: 'find-results' });
  v.pop = h('div', { class: 'find-pop', role: 'dialog', 'aria-label': 'Places found', hidden: true }, v.status, v.out);
  document.body.append(v.pop);
  v.input.addEventListener('input', () => { clearTimeout(v.timer); v.timer = setTimeout(runFind, 250); });
  // What was found last comes back with the box, until something else is typed.
  v.input.addEventListener('focus', showFindPop);
  v.input.addEventListener('keydown', (e) => {
    // Enter searches again now: the conversations have moved on since.
    if (e.key === 'Enter') { clearTimeout(v.timer); runFind(); }
    else if (e.key === 'Escape') { if (!v.pop.hidden) e.stopPropagation(); v.pop.hidden = true; }
    else if (e.key === 'ArrowDown') { e.preventDefault(); v.out.querySelector('.find-row')?.focus(); }
  });
  // Up and down through the places found, and back up into the box.
  v.pop.addEventListener('keydown', (e) => {
    if (e.key === 'Escape') { e.stopPropagation(); v.input.focus(); v.pop.hidden = true; return; }   // focus first: the box shows the list as it's focused
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
    e.preventDefault();
    const rows = [...v.out.querySelectorAll('.find-row')];
    const at = rows.indexOf(document.activeElement) + (e.key === 'ArrowDown' ? 1 : -1);
    if (at < 0) v.input.focus(); else rows[Math.min(at, rows.length - 1)]?.focus();
  });
  document.addEventListener('pointerdown', (e) => { if (!v.pop.hidden && !v.pop.contains(e.target) && !v.box.contains(e.target)) v.pop.hidden = true; }, true);
  window.addEventListener('resize', placeFindPop);
  placeFindBox();
}

/** The box sits before the version, in whichever bar the layout has that in (see applyNavLayout). */
function placeFindBox() {
  if (findView.box) ($('#remoteBadge') ?? $('#appVersion')).before(findView.box);
}

/** The places found drop down from the box, once there's something typed to find. */
function showFindPop() {
  const v = findView;
  v.pop.hidden = v.q.length < 2;
  placeFindPop();
}

function placeFindPop() {
  const v = findView;
  if (!v.pop || v.pop.hidden) return;
  const r = v.box.getBoundingClientRect();
  const width = Math.min(560, window.innerWidth - 16);
  v.pop.style.width = width + 'px';
  v.pop.style.top = r.bottom + 4 + 'px';
  v.pop.style.left = Math.max(8, Math.min(r.right - width, window.innerWidth - width - 8)) + 'px';
  v.pop.style.maxHeight = Math.max(160, window.innerHeight - r.bottom - 24) + 'px';
}

/** Ctrl+Shift+F: the box, ready to type in. */
function openFind() {
  findView.input.focus();
  findView.input.select();
}

/** The sessions whose conversations are read, the one you're on first; not those of hidden projects. */
const findSessions = () => state.sessions.filter((s) => readsReplies(s) && isVisible(s))
  .sort((a, b) => (b.id === state.currentId) - (a.id === state.currentId));

function runFind() {
  const v = findView;
  const q = v.input.value.trim();
  const run = ++v.run;
  const sessions = q.length >= 2 ? findSessions() : [];
  Object.assign(v, { q, asked: sessions.length, pending: sessions.length, results: [] });
  drawFind();
  showFindPop();
  let next = 0;
  const worker = async () => {
    while (next < sessions.length && run === v.run) {
      const order = next++;
      const s = sessions[order];
      let r = null;
      try { r = await request('conversation.find', { id: s.id, text: q }); } catch { /* it went away, or its server's LlamaTree can't search yet */ }
      if (run !== v.run) return;
      if (r?.found && r.matches.length) v.results.push({ id: s.id, order, title: r.title, matches: r.matches, total: r.total });
      v.pending--;
      drawFind();
    }
  };
  for (let i = 0; i < FIND_AT_ONCE; i++) worker();
}

function drawFind() {
  const v = findView;
  const groups = v.results.filter((r) => state.byId.has(r.id)).sort((a, b) => a.order - b.order);
  const places = groups.reduce((n, r) => n + r.total, 0);
  v.status.textContent = !v.asked ? 'No session here has a conversation LlamaTree reads.'
    : v.pending ? `Searching… ${v.asked - v.pending} of ${plural(v.asked, 'session')}${places ? `, ${plural(places, 'place')} so far` : ''}`
    : places ? `${plural(places, 'place')} in ${plural(groups.length, 'session')}`
    : `Nothing found in ${plural(v.asked, 'session')}.`;
  const q = v.q.toLowerCase();
  // Under the session's name, where it is: its project and the conversation it's in (Project / Conversation title).
  const tagOf = (r) => [projectOf(state.byId.get(r.id))?.name, r.title].filter(Boolean).join(' / ');
  v.out.replaceChildren(...groups.map((r) => h('section', { class: 'find-group' },
    h('div', { class: 'find-session' }, h('span', { class: 'find-name' }, state.byId.get(r.id).name),
      h('span', { class: 'find-count' }, r.total > r.matches.length ? `the first ${r.matches.length} of ${r.total}` : String(r.total))),
    tagOf(r) && h('div', { class: 'find-tag', title: tagOf(r) }, tagOf(r)),
    r.matches.map((m) => h('button', { class: 'find-row', title: 'Open the conversation here', onclick: () => openFound(r.id, m.index) },
      h('span', { class: 'conv-who' }, `${m.prompt ? 'You' : 'Answer'}${m.time ? ' · ' + relTime(m.time) : ''}: `), ...markedText(m.snippet, q))))));
}

/** Opens the session's Conversation tab at the turn found: a stopped session's too, read as it was saved. */
async function openFound(id, index) {
  const s = state.byId.get(id);
  findView.pop.hidden = true;
  if (!s) return;
  if (!s.convFull) await loadConversation(s, true);
  openConversation(s, index);
}

// ---- copying a reply

/** Whether the session runs an agent whose conversation the app reads, so its replies can be copied. */
const readsReplies = (s) => !!agentOf(s?.command)?.showsConversation;

/** The session Ctrl+Shift+L is about: the Conversation tab's while you're in it, else the open one. */
function replySession() {
  const tab = activeTab();
  if (isConvTab(tab) && docHasKeys()) return state.byId.get(tab.sessionId);
  return state.byId.get(state.expandedId ?? state.currentId);
}

/**
 * Copies the agent's last reply, as the agent wrote it (Markdown, without the terminal's wrapping and frames). The app
 * reads it from the agent's own files as it's asked for (see lastReply in AppHost.cs), not from what the rail last
 * fetched, so a reply that has only just finished is the one copied.
 */
async function copyLastReply(s) {
  if (!s) return toast('Open a session first, to copy its last reply.');
  if (!readsReplies(s)) return toast(`No reply to copy: “${s.name}” isn’t running an agent whose conversation LlamaTree reads.`);
  const none = new Error('No reply to copy yet: the agent hasn’t answered in this conversation.');
  let earlier = false;
  const text = request('lastReply', { id: s.id }).then((r) => {
    if (!r?.found) throw none;
    earlier = !!r.earlier;
    return r.text;
  });
  try {
    await copyWhenReady(text);
    toast(earlier ? 'Copied the last reply. It answers an earlier prompt: your latest has no reply yet.' : 'Copied the last reply.');
  } catch (e) {
    toast(e.message, e !== none);
  }
}

/**
 * Copies text that is still on its way (a promise of it). A WebKit window (macOS, Linux) only lets a page write to the
 * clipboard during the click or key press itself, so the clipboard is handed the promise there and then; where that
 * isn't supported, the text is written once it has arrived, which WebView2 allows. Rejects as the promise does.
 */
async function copyWhenReady(text) {
  if (typeof ClipboardItem === 'function') {
    try {
      await navigator.clipboard.write([new ClipboardItem({ 'text/plain': text.then((t) => new Blob([t], { type: 'text/plain' })) })]);
      return;
    } catch {
      // Try the plain way; if it was the text that failed, the await below says why.
    }
  }
  await navigator.clipboard.writeText(await text);
}

async function refreshTermRail(s) {
  if (await loadConversation(s, false)) renderTermRail(s);
}

/** The open terminal's rail: the latest prompt is marked, and a click opens that prompt in the Conversation tab. */
function renderTermRail(s) {
  const turns = s.conv?.turns || [];
  renderRail(s.rail, turns.length, turns.length - 1, {
    pick: (i) => openConversation(s, i),
    card: (i) => turns[i],
  });
}

// ---- the rail

/** Draws n ticks; their spacing is worked out in CSS from the rail's height, so it follows resizes and animations. */
function renderRail(rail, n, active, handlers) {
  rail.rail = { n, ...handlers };
  rail.style.setProperty('--n', String(Math.max(n, 1)));
  const ticks = [];
  for (let i = 0; i < n; i++) ticks.push(h('i', { class: i === active ? 'active' : null, style: `--k:${i - (n - 1) / 2}` }));
  rail.replaceChildren(...ticks);
  rail.title = n ? '' : 'No conversation to show yet';
}

function markRailActive(rail, active) {
  [...rail.children].forEach((t, i) => t.classList.toggle('active', i === active));
}

/** The tick nearest the pointer (ticks can be a pixel or two apart in a long conversation). */
function railIndexAt(rail, clientY) {
  const n = rail.rail?.n || 0;
  if (!n) return -1;
  const r = rail.getBoundingClientRect();
  const gap = Math.min(10, (r.height - RAIL_PAD) / n);
  const i = Math.round((clientY - r.top - r.height / 2) / gap + (n - 1) / 2);
  return Math.max(0, Math.min(n - 1, i));
}

function attachRail(rail) {
  let hot = -1;
  const setHot = (i) => {
    if (i === hot) return;
    rail.children[hot]?.classList.remove('hot');
    hot = i;
    rail.children[hot]?.classList.add('hot');
  };
  rail.addEventListener('pointermove', (e) => {
    const i = railIndexAt(rail, e.clientY);
    setHot(i);
    if (i < 0) return hideRailCard();
    showRailCard(rail, i);
  });
  rail.addEventListener('pointerleave', () => { setHot(-1); hideRailCard(); });
  rail.addEventListener('mousedown', (e) => e.preventDefault());   // keep focus where it is
  rail.addEventListener('click', (e) => {
    const i = railIndexAt(rail, e.clientY);
    if (i >= 0) { hideRailCard(); rail.rail.pick(i); }
  });
}

function showRailCard(rail, i) {
  const t = rail.rail.card(i);
  const card = $('#railCard');
  if (!t) return hideRailCard();
  const reply = plainText(t.reply ?? t.items?.find((x) => x.kind === 'text')?.text ?? '');
  const tools = t.tools ?? t.items?.filter((x) => x.kind === 'tool').length ?? 0;
  const meta = [`Prompt ${i + 1} of ${rail.rail.n}`, t.time && formatTurnTime(t.time), tools && `${tools} tool call${tools === 1 ? '' : 's'}`];
  fill(card,
    h('div', { class: 'rc-prompt' }, t.prompt),
    reply && h('div', { class: 'rc-reply' }, reply.length > 400 ? reply.slice(0, 400) + '…' : reply),
    h('div', { class: 'rc-meta' }, meta.filter(Boolean).join(' · ')));
  card.hidden = false;
  const r = rail.getBoundingClientRect();
  const n = rail.rail.n;
  const gap = Math.min(10, (r.height - RAIL_PAD) / n);
  const y = r.top + r.height / 2 + (i - (n - 1) / 2) * gap;
  card.style.right = `${Math.max(8, innerWidth - r.left + 6)}px`;
  card.style.top = `${Math.max(8, Math.min(innerHeight - card.offsetHeight - 8, y - 20))}px`;
}

/**
 * Claude's Markdown as plain text for the hover card: formatting marks go, and code blocks and tables (which don't
 * read in three lines) are left out.
 */
function plainText(md) {
  return md
    .replace(/^\s*(`{3,}|~{3,})[\s\S]*?^\s*\1\s*$/gm, ' ')   // fenced code blocks
    .replace(/^\s*(`{3,}|~{3,})[\s\S]*$/m, ' ')               // one left open (the preview was cut off)
    .replace(/^\s*\|.*$/gm, ' ')                               // table rows
    .replace(/^\s{0,3}(#{1,6}|>)\s*/gm, '')                    // headings, quotes
    .replace(/\[([^\]]+)\]\([^)]*\)/g, '$1')                   // links: just their text
    .replace(/\*\*|__|`/g, '')                                 // bold, inline code
    .replace(/\s+/g, ' ')
    .trim();
}

function hideRailCard() {
  const card = document.getElementById('railCard');
  if (card) card.hidden = true;
}

function formatTurnTime(iso) {
  const d = new Date(iso);
  if (isNaN(d)) return '';
  const today = new Date().toDateString() === d.toDateString();
  return today
    ? d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
    : d.toLocaleString([], { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' });
}

// ---- the Conversation tab: one per session, next to the diff tabs

const convView = { key: null, sessionId: null, els: [] };

/** Opens (or switches to) the session's Conversation tab, scrolled to prompt `index` (or the end). */
function openConversation(s, index = null) {
  if (currentSession() && groupOf(currentSession()) !== groupOf(s)) expand(s.id);
  const key = convKey(s.id);
  let tab = docs.tabs.find((t) => t.key === key);
  if (!tab) {
    tab = { key, kind: 'conv', sessionId: s.id, preview: false, scrollTop: null };
    docs.tabs.push(tab);
  }
  tab.pendingTurn = index;
  if (docs.shown === tab) {
    if (index != null && convView.key === key && convView.els[index]) { tab.pendingTurn = null; scrollToTurn(index); }
  } else {
    activateDoc(key);
  }
}

async function showConversation(tab) {
  const s = state.byId.get(tab.sessionId);
  if (!s) return;
  $('#convSession').textContent = s.name;
  if (convView.key !== tab.key) {
    turnObserver.disconnect();
    $('#convBody').replaceChildren();
    Object.assign(convView, { key: tab.key, sessionId: null, els: [] });
  } else if (tab.pendingTurn == null && tab.scrollTop != null) {
    $('#convBody').scrollTop = tab.scrollTop;   // a hidden pane loses its scroll position
  }
  if (s.convFull) renderConversation(s, tab);
  else $('#convSummary').textContent = 'Loading…';
  if (s.running) await loadConversation(s, true);
  if (docs.shown === tab) renderConversation(s, tab);
  $('#convBody').focus({ preventScroll: true });   // so the keyboard scrolls it
}

function renderConversation(s, tab) {
  const body = $('#convBody');
  const data = s.convFull;
  if (!data || !data.turns.length) {
    convView.els = [];
    convView.sessionId = null;
    $('#convSummary').textContent = '';
    fill(body, h('div', { class: 'chat-empty' }, !s.running ? 'This session isn’t running.'
      : data ? 'No prompts in this conversation yet.' : 'No Claude conversation found in this session.'));
    renderRail($('#convRail'), 0, -1, { pick() {}, card() {} });
    return;
  }
  const atEnd = body.scrollHeight - body.scrollTop - body.clientHeight < 40;
  const firstShow = convView.sessionId === null;
  if (convView.sessionId !== data.sessionId) {
    // A different conversation (/clear or /resume in the terminal): start over.
    turnObserver.disconnect();
    body.replaceChildren();
    convView.els = [];
    convView.sessionId = data.sessionId;
  }
  // Earlier turns never change; the last shown one may have grown, so it's redrawn with any new ones.
  const keep = Math.max(0, Math.min(convView.els.length, data.turns.length) - 1);
  for (const el of convView.els.splice(keep)) { turnObserver.unobserve(el); el.remove(); }
  for (const t of data.turns.slice(keep)) {
    const el = turnEl(t);
    body.append(el);
    convView.els.push(el);
  }
  const n = data.turns.length;
  // Fill the end now (a placeholder's guessed height would spoil following along or opening at the end); the rest
  // fills in as it scrolls near the view.
  for (const el of convView.els.slice(Math.max(keep, n - 3))) fillTurn(el);
  $('#convSummary').textContent = `${n} prompt${n === 1 ? '' : 's'}`;

  if (tab.pendingTurn != null) {
    scrollToTurn(Math.min(tab.pendingTurn, n - 1));
    tab.pendingTurn = null;
  } else if (firstShow) {
    body.scrollTop = tab.scrollTop ?? body.scrollHeight;
  } else if (atEnd) {
    body.scrollTop = body.scrollHeight;   // following along as Claude answers
  }
  renderRail($('#convRail'), n, turnInView(), {
    pick: (i) => scrollToTurn(i),
    card: (i) => s.convFull?.turns[i],
  });
}

/**
 * A turn starts as an empty placeholder: a conversation can have thousands, so each is only built (Markdown and all)
 * when it comes near the view.
 */
function turnEl(t) {
  const el = h('section', { class: 'chat-turn', 'data-index': t.index });
  el.turn = t;
  turnObserver.observe(el);
  return el;
}

const turnObserver = new IntersectionObserver((entries) => {
  for (const e of entries) if (e.isIntersecting) fillTurn(e.target);
}, { root: $('#convBody'), rootMargin: '1500px 0px' });

function fillTurn(el) {
  if (!el.turn) return;
  const t = el.turn;
  el.turn = null;
  turnObserver.unobserve(el);
  el.classList.add('filled');
  const answer = [];
  let tools = [];
  const flushTools = () => {
    if (!tools.length) return;
    const lines = tools.map((x) => h('div', { class: 'chat-tool', title: `${x.tool} ${x.text}` },
      h('span', { class: 'chat-tool-name' }, x.tool), ' ', h('span', { class: 'chat-tool-detail' }, x.text)));
    if (lines.length <= 3) answer.push(h('div', { class: 'chat-tools' }, lines));
    else {
      const names = [...new Set(tools.map((x) => x.tool))];
      answer.push(h('details', { class: 'chat-tools' },
        h('summary', {}, `${tools.length} tool calls: ${names.slice(0, 4).join(', ')}${names.length > 4 ? '…' : ''}`), lines));
    }
    tools = [];
  };
  // A reply is the text between tool calls (blocks split only by thinking, which isn't shown, are one reply), with a
  // button that copies it as the agent wrote it. ConversationTurn.Reply (ConversationReader.cs) takes the last one the same way.
  let reply = [];
  const flushReply = () => {
    if (!reply.length) return;
    const text = reply.join('\n\n');
    answer.push(h('div', { class: 'chat-reply' },
      h('button', {
        class: 'icon-btn small chat-copy', title: 'Copy this reply, as the agent wrote it (Markdown)',
        onclick: () => navigator.clipboard.writeText(text).then(() => toast('Copied the reply.'), (e) => toast(e.message, true)),
      }, iconEl('copy')),
      reply.map((md) => h('div', { class: 'md' }, renderMarkdown(md)))));
    reply = [];
  };
  for (const it of t.items) {
    if (it.kind === 'tool') { flushReply(); tools.push(it); continue; }
    flushTools();
    reply.push(it.text);
  }
  flushReply();
  flushTools();
  el.replaceChildren(
    h('div', { class: 'chat-prompt' },
      h('div', { class: 'chat-meta' }, `You${t.time ? ' · ' + formatTurnTime(t.time) : ''}`),
      h('div', { class: 'chat-prompt-text' }, t.prompt)),
    h('div', { class: 'chat-answer' }, answer));
}

function scrollToTurn(i) {
  const el = convView.els[i];
  if (!el) return;
  for (const x of convView.els.slice(i, i + 3)) fillTurn(x);   // so the view lands on real content
  const body = $('#convBody');
  body.scrollTop = el.offsetTop - 8;
  // Placeholders around it fill in over the next frames and change height; line up again unless the user has scrolled.
  let expected = body.scrollTop;
  for (const ms of [60, 200, 500]) {
    setTimeout(() => {
      if (body.scrollTop !== expected || !el.isConnected) return;
      body.scrollTop = el.offsetTop - 8;
      expected = body.scrollTop;
    }, ms);
  }
  el.classList.remove('flash');
  void el.offsetWidth;
  el.classList.add('flash');
  setTimeout(() => el.classList.remove('flash'), 900);
  markRailActive($('#convRail'), i);
}

/** The prompt at the top of the Conversation tab's view. */
function turnInView() {
  const top = $('#convBody').scrollTop + 12;
  const els = convView.els;
  let lo = 0, hi = els.length - 1, found = els.length - 1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    if (els[mid].offsetTop + els[mid].offsetHeight > top) { found = mid; hi = mid - 1; } else lo = mid + 1;
  }
  return found;
}

$('#convBody').addEventListener('scroll', debounce(() => {
  if (isConvTab(shownDoc())) markRailActive($('#convRail'), turnInView());
}, 50));
attachRail($('#convRail'));

// ------------------------------------------------------------------ Project view: a project's worktrees side by side
// One row per worktree of each repository the project's sessions are in (from git's own worktree list, so worktrees
// made outside the app and ones whose session was closed show too), with the session in it, what it's doing, what's
// changed, how far its branch is from the base branch, and its pull request. A row opens to the latest prompt, the
// changed files (marked when another worktree changes the same file) and the actions: open or start a session,
// the pull request, and removing a worktree that's merged and clean.

const projectKey = (projectId) => 'project|' + projectId;
const isProjectTab = (t) => t?.kind === 'project';
// With no projects every session is in Unknown, which is then simply all of them.
const projectName = (id) => (id === UNKNOWN ? (state.projects.length ? UNKNOWN_NAME : 'All sessions') : state.projects.find((p) => p.id === id)?.name ?? '');
const projectMembers = (id) => state.sessions.filter((s) => groupOf(s) === id);

const PROJECT_REFRESH_MS = 30_000;
// repos: overview per repository root (lower-cased), from the host. open: the paths of the rows opened to their detail.
const projectView = { repos: new Map(), open: new Set(), loading: 0, lastLoad: 0, hl: null, renderTimer: null };

/** Switches to the project's Project view, a place of its own (see activateDoc). */
function openProjectView(projectId) {
  const members = projectMembers(projectId);
  if (!members.length) { toast(`${projectName(projectId)} has no sessions yet.`); return; }
  const key = projectKey(projectId);
  if (!docs.tabs.some((t) => t.key === key)) docs.tabs.push({ key, kind: 'project', projectId, preview: false, scrollTop: null });
  activateDoc(key);
}

function projectViewShowing(projectId) {
  return state.projectViewOf === projectId;
}

/**
 * A project's label at the start of its group in the session tab row: switches to its Project view, as a session's
 * tab switches to that session, or, while that's showing, goes back to all sessions (as the open session's tab does).
 */
function toggleProjectView(projectId) {
  if (projectViewShowing(projectId)) showTerminalDoc();
  else openProjectView(projectId);
}

function showProjectView(tab) {
  $('#projectTitle').textContent = projectName(tab.projectId);
  projectView.hl = null;
  renderProjectView();
  if (tab.scrollTop != null) $('#projectBody').scrollTop = tab.scrollTop;
  loadProjectView(true);
  $('#projectBody').focus({ preventScroll: true });
}

/** Something about a session changed (its status, git state or the list): redraw the view if it's showing. */
function projectViewChanged(s = null) {
  const tab = activeTab();
  if (!isProjectTab(tab) || (s && groupOf(s) !== tab.projectId)) return;
  clearTimeout(projectView.renderTimer);
  projectView.renderTimer = setTimeout(renderProjectView, 150);
}

/** Reads every repository's worktrees again, with the latest prompt and pull request of each session. */
async function loadProjectView(force = false) {
  const tab = activeTab();
  if (!isProjectTab(tab) || projectView.loading) return;
  if (!force && Date.now() - projectView.lastLoad < 5000) return;
  projectView.lastLoad = Date.now();
  const members = projectMembers(tab.projectId);
  const firstIn = new Map();   // one overview per repository: asked through the first session in it
  for (const s of members) if (s.git?.isRepo && s.git.root && !firstIn.has(s.git.root.toLowerCase())) firstIn.set(s.git.root.toLowerCase(), s);
  projectView.loading++;
  $('#projectRefresh').classList.add('busy');
  try {
    await Promise.all([
      ...[...firstIn].map(async ([root, s]) => {
        try { projectView.repos.set(root, { ...await request('worktree.overview', { id: s.id }), server: s.server ?? null, error: null }); }
        catch (e) { projectView.repos.set(root, { root: s.git.root, server: s.server ?? null, baseBranch: null, worktrees: [], error: e.message }); }
      }),
      ...members.filter((s) => s.running).map((s) => loadConversation(s, false)),
      ...members.filter((s) => !s.running && !s.convInfo).map((s) => loadConversationInfo(s)),
    ]);
    for (const s of members) if (s.git?.isRepo) ensurePullRequest(s);
  } finally {
    projectView.loading--;
    $('#projectRefresh').classList.remove('busy');
  }
  if (docs.active === tab.key) renderProjectView();
}

$('#projectRefresh').replaceChildren(iconEl('refresh'));
$('#projectRefresh').addEventListener('click', () => loadProjectView(true));
$('#projectNewWorktree').replaceChildren(iconEl('plus'), 'New worktree…');
$('#projectNewWorktree').addEventListener('click', (e) => newProjectWorktree(e.currentTarget));

/**
 * New worktree… on the Project view: a new worktree of the project's repository, starting from its base branch (main,
 * say) rather than whatever a session is on. A project with sessions in several repositories asks which first.
 */
function newProjectWorktree(anchor) {
  const members = projectMembers(state.projectViewOf);
  const byRoot = new Map();   // repository root → the session it's asked through (an agent one, for its options)
  for (const s of members) {
    if (!s.git?.isRepo || !s.git.root) continue;
    const key = s.git.root.toLowerCase(), had = byRoot.get(key);
    if (!had || (!agentOf(had.command) && agentOf(s.command))) byRoot.set(key, s);
  }
  const open = (s) => showWorktreeDialog(s, { startFrom: projectView.repos.get(s.git.root.toLowerCase())?.baseBranch ?? null });
  const choices = [...byRoot.values()];
  if (!choices.length) { toast(`None of ${projectName(state.projectViewOf)}'s sessions is in a Git repository.`, true); return; }
  if (choices.length === 1) { open(choices[0]); return; }
  const r = anchor.getBoundingClientRect();
  showMenu(r.left, r.bottom + 2, [{ header: 'New worktree of' }, ...choices.map((s) => ({ label: leafName(s.git.root), kbd: s.git.root, action: () => open(s) }))]);
}
setInterval(() => { if (!document.hidden && isProjectTab(activeTab())) loadProjectView(); }, PROJECT_REFRESH_MS);

const normPath = (p) => (p || '').replace(/\//g, '\\').replace(/\\+$/, '').toLowerCase();
const underPath = (dir, path) => normPath(dir) === normPath(path) || normPath(dir).startsWith(normPath(path) + '\\');

/**
 * The rows: every worktree of every repository the project's sessions are in, each with the sessions whose folder is
 * in it (the deepest worktree wins), then any session whose repository isn't known yet or isn't a repository at all.
 */
function projectRows(projectId) {
  const members = projectMembers(projectId);
  const repos = [];   // in the order the sessions are in, each once
  for (const s of members) {
    const o = s.git?.root && projectView.repos.get(s.git.root.toLowerCase());
    if (o && !o.error && !repos.some((r) => normPath(r.root) === normPath(o.root))) repos.push(o);
  }
  const rows = repos.flatMap((o) => o.worktrees.filter((w) => !w.bare).map((w) => ({ ...w, repo: o, sessions: [] })));
  const placed = new Set();
  for (const s of members) {
    let best = null;
    for (const r of rows) if (underPath(s.directory, r.path) && (!best || normPath(r.path).length > normPath(best.path).length)) best = r;
    if (best) { best.sessions.push(s); placed.add(s.id); }
  }
  for (const s of members) {
    if (placed.has(s.id)) continue;
    const o = s.git?.root && projectView.repos.get(s.git.root.toLowerCase());
    rows.push({
      path: s.directory, branch: s.git?.branch ?? null, main: false, missing: false, ahead: 0, behind: 0, changes: 0, merged: false,
      repo: null, sessions: [s], noRepo: s.git ? !s.git.isRepo : false, gitError: s.git?.isRepo ? null : s.git?.error ?? null, pending: !s.git || (s.git.isRepo && !o), error: o?.error ?? null,
    });
  }
  return rows;
}

const STATUS_RANK = { asking: 0, attention: 1, working: 2, running: 3, exited: 4 };
/** The session a row speaks for: the one most in need of you, else the first. */
const leadSession = (row) => [...row.sessions].sort((a, b) => STATUS_RANK[statusClass(a)] - STATUS_RANK[statusClass(b)])[0] ?? null;

/** The row's changed files as { path, status }, from the first session that has git in it; null for a row with none. */
function rowFiles(row) {
  const s = row.sessions.find((x) => x.git?.isRepo);
  if (!s) return null;
  const files = new Map();
  for (const f of [...s.git.staged, ...s.git.unstaged]) if (!files.has(f.path)) files.set(f.path, { path: f.path, status: f.status });
  return [...files.values()];
}

/** What a session is on: its latest prompt while it runs, else its conversation's title. */
function latestPrompt(s) {
  if (s.running) return s.conv?.turns?.at(-1)?.prompt ?? '';
  return s.convInfo?.title ?? '';
}

/** Files changed in more than one worktree of the same repository: { key: repo|path, path, rows }. */
function projectOverlaps(rows) {
  const byFile = new Map();
  for (const r of rows) {
    if (!r.repo) continue;
    for (const f of rowFiles(r) || []) {
      const key = normPath(r.repo.root) + '|' + f.path;
      if (!byFile.has(key)) byFile.set(key, { key, path: f.path, rows: [] });
      byFile.get(key).rows.push(r);
    }
  }
  return [...byFile.values()].filter((o) => o.rows.length > 1);
}

function renderProjectView() {
  const tab = activeTab();
  if (!isProjectTab(tab)) return;
  const body = $('#projectBody');
  const rows = projectRows(tab.projectId);
  const overlaps = projectOverlaps(rows);
  const overlapOf = (row, path) => overlaps.find((o) => o.rows.includes(row) && o.path === path);
  const repos = [...new Set(rows.map((r) => r.repo).filter(Boolean))];
  const bases = [...new Set(repos.map((r) => r.baseBranch).filter(Boolean))];
  const errors = [...new Set(projectMembers(tab.projectId).map((s) => s.git?.root && projectView.repos.get(s.git.root.toLowerCase())?.error).filter(Boolean))];

  const needs = rows.filter((r) => r.sessions.some(waitingForYou)).length;
  const behind = rows.filter((r) => r.behind > 0).length;
  const removable = rows.filter((r) => r.merged && r.changes === 0 && !r.main).length;
  const n = (k, one, many = one + 's') => `${k} ${k === 1 ? one : many}`;
  $('#projectSummary').textContent = [n(rows.length, 'worktree'), needs && `${needs} need${needs === 1 ? 's' : ''} you`,
    behind && `${behind} behind ${bases.length === 1 ? bases[0] : 'the base branch'}`, removable && `${removable} can be removed`].filter(Boolean).join(' · ');

  const head = h('div', { class: 'pv-head' },
    h('span'), h('span', {}, 'Worktree · branch'), h('span', {}, 'Session'), h('span', {}, 'What it\'s on'), h('span', {}, 'Changes'),
    h('span', { title: 'Commits on its branch that aren\'t on the base branch (↑), and the other way round (↓)' }, bases.length === 1 ? `vs ${bases[0]}` : 'vs base'),
    h('span', {}, 'Pull request'), h('span'));

  const rowEls = rows.flatMap((row) => {
    const lead = leadSession(row);
    const open = projectView.open.has(normPath(row.path));
    const files = rowFiles(row);
    const touched = files?.some((f) => overlapOf(row, f.path));
    const pr = lead && lead.prInfo?.branch === lead.git?.branch ? lead.prInfo.data : null;
    const changes = files ? files.length : row.changes;
    // The main worktree reads "base" only while it's on the base branch; on a feature branch it's compared like the rest.
    const base = row.repo?.baseBranch;
    const onBase = row.main && base && (row.branch === base || base === 'origin/' + row.branch);
    const detached = !row.branch || row.branch.startsWith('(');
    const el = h('div', {
      class: 'pv-row' + (open ? ' open' : '') + (projectView.hl?.includes(row) ? ' hl' : ''), 'data-path': normPath(row.path),
      tabindex: 0, role: 'button', 'aria-expanded': String(open),
      onclick: () => toggleProjectRow(row),
      onkeydown: (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); toggleProjectRow(row); } },
    },
    h('span', { class: 'dot ' + (lead ? statusClass(lead) : 'exited'), title: lead ? statusText(lead) : 'No session in this worktree' }),
    h('div', { class: 'pv-branch' },
      h('b', { title: row.branch ?? row.gitError ?? '' }, row.branch ?? (row.gitError ? 'Git can’t be used here' : row.noRepo ? 'not a Git repository' : row.pending ? '…' : '(detached)')),
      h('span', { title: row.path }, row.path, row.main ? ' · main worktree' : '', row.missing ? ' · folder missing' : '')),
    h('div', { class: 'pv-session' }, row.sessions.length
      ? row.sessions.map((s, i) => [i > 0 && ', ', h('span', { class: 'pv-name', title: s.name }, s.name)])
      : h('span', { class: 'pv-none' }, 'no session')),
    h('div', { class: 'pv-doing', title: lead ? latestPrompt(lead) : '' }, lead
      ? [h('span', { class: 'st' }, statusText(lead)), latestPrompt(lead) && ' · ', latestPrompt(lead)]
      : row.missing ? 'Its folder is gone; git still lists it' : 'Made outside the app, or its session was closed'),
    h('div', { class: 'pv-changes' }, row.pending || row.noRepo ? '—' : changes > 0
      ? [h('span', { class: 'n' }, String(changes)), ` file${changes === 1 ? '' : 's'}`, touched && h('span', { class: 'pv-also', title: 'A file here is also changed in another worktree' }, ' ⚠')]
      : changes < 0 ? '?' : '—'),
    h('div', { class: 'pv-vs' }, onBase || !base || row.pending || row.noRepo || detached ? h('span', { class: 'even', title: detached && base ? 'Not on a branch, so there\'s nothing to compare' : '' }, onBase ? 'base' : '—')
      : row.ahead || row.behind ? [row.ahead ? h('span', { class: 'ahead' }, `↑${row.ahead}`) : null, row.ahead && row.behind ? ' ' : null, row.behind ? h('span', { class: 'behind' }, `↓${row.behind}`) : null]
      : h('span', { class: 'even' }, 'even')),
    h('div', { class: 'pv-pr' }, pr?.pr
      ? [h('a', { href: '#', title: `${pr.pr.draft ? 'Draft pull request' : 'Pull request'} #${pr.pr.number}: ${pr.pr.title}`, onclick: (e) => { e.preventDefault(); e.stopPropagation(); request('openUrl', { uri: pr.pr.url }); } }, `#${pr.pr.number}`),
         pr.pr.draft && h('span', { class: 'pv-state' }, ' draft')]
      : h('span', { class: 'even', title: lead ? '' : 'Open a session here to look up its pull request' }, '—')),
    h('span', { class: 'pv-chev' }, iconEl('chevR')));
    return open ? [el, projectRowDetail(row, files, overlapOf, pr)] : [el];
  });

  const overlapEls = overlaps.length
    ? overlaps.map((o) => h('div', {
        class: 'pv-overlap',
        onmouseenter: () => { projectView.hl = o.rows; paintProjectHighlight(); },
        onmouseleave: () => { projectView.hl = null; paintProjectHighlight(); },
      }, h('span', { class: 'pv-tri' }, '⚠'), h('code', {}, o.path.split('/').pop()), ' is changed in ',
      o.rows.map((r) => r.sessions[0]?.name ?? r.branch ?? r.path).join(' and '), ': they will conflict when the second merges.'))
    : [h('div', { class: 'pv-overlap none' }, repos.length ? 'No file is changed in more than one worktree.' : '')];

  const atTop = body.scrollTop;
  fill(body,
    errors.map((e) => h('div', { class: 'pv-error' }, e)),
    h('div', { class: 'pv-table' }, head, rowEls, h('div', { class: 'pv-overlaps' }, overlapEls)),
    h('div', { class: 'pv-legend' },
      h('span', {}, h('i', { class: 'dot running' }), 'idle'), h('span', {}, h('i', { class: 'dot working' }), 'working'),
      h('span', {}, h('i', { class: 'dot attention' }), 'finished while you were away'), h('span', {}, h('i', { class: 'dot asking' }), 'needs your answer'),
      h('span', {}, h('i', { class: 'dot exited' }), 'not running, or no session')));
  body.scrollTop = atTop;
}

function paintProjectHighlight() {
  const keys = new Set((projectView.hl || []).map((r) => normPath(r.path)));
  for (const el of $('#projectBody').querySelectorAll('.pv-row')) el.classList.toggle('hl', keys.has(el.dataset.path));
}

function toggleProjectRow(row) {
  const key = normPath(row.path);
  projectView.open.has(key) ? projectView.open.delete(key) : projectView.open.add(key);
  renderProjectView();
}

function projectRowDetail(row, files, overlapOf, pr) {
  const base = row.repo?.baseBranch;
  const left = h('div', { class: 'pv-block' });
  const right = h('div', { class: 'pv-block' });

  // Each session in the worktree: its latest prompt and the start of Claude's answer, or its conversation when it isn't running.
  for (const s of row.sessions) {
    const last = s.running ? s.conv?.turns?.at(-1) : null;
    left.append(h('div', {}, h('h3', {}, row.sessions.length > 1 ? `${s.name} · ${statusText(s)}` : statusText(s)),
      h('div', { class: 'pv-conv' }, last
        ? [h('div', { class: 'pv-turn' }, h('span', { class: 't' }, last.time ? relTime(last.time) : ''), h('span', { class: 'you' }, last.prompt)),
           last.reply && h('div', { class: 'pv-turn' }, h('span', { class: 't' }, agentOf(s.command)?.name ?? 'Reply'), h('span', { class: 'cl' }, plainText(last.reply).slice(0, 400)))]
        : !agentOf(s.command) ? `Runs ${s.command}.`
        : s.running ? 'No prompts in this conversation yet.'
        : s.convInfo?.title ? `Conversation: ${s.convInfo.title}${s.convInfo.modified ? ` · last used ${relTime(s.convInfo.modified)}` : ''}`
        : conversationLine(s) ?? 'Not running.')));
  }
  if (!row.sessions.length) left.append(h('div', {}, h('h3', {}, 'No session'),
    h('div', { class: 'pv-conv' }, row.missing ? `Git lists this worktree at ${row.path}, but the folder is gone.`
      : `This worktree exists at ${row.path} but no session is open in it.`)));

  if (!row.noRepo && !row.pending) left.append(h('div', {}, h('h3', {}, files ? `Changed files (${files.length})` : row.changes > 0 ? `Changed files (${row.changes})` : 'Working tree'),
    files?.length ? h('ul', { class: 'pv-files' }, files.map((f) => {
      const o = overlapOf(row, f.path);
      return h('li', {}, h('span', { class: 's ' + f.status[0] }, f.status[0]), f.path,
        o && h('span', { class: 'pv-also' }, `also in ${o.rows.filter((r) => r !== row).map((r) => r.sessions[0]?.name ?? r.branch).join(', ')}`));
    }))
    : h('div', { class: 'pv-conv' }, files ? 'Clean.' : row.changes > 0 ? 'Open a session here to see them in Git Changes.' : row.changes < 0 ? 'Couldn\'t be read.' : 'Clean.')));

  // Worth knowing
  const hints = [];
  if (row.noRepo) hints.push({ text: row.gitError ?? 'This folder isn\'t in a Git repository, so there\'s nothing to compare.' });
  if (row.pending) hints.push({ text: 'Reading the repository…' });
  if (row.error) hints.push({ text: row.error, warn: true });
  if (row.behind && base) hints.push({ text: `${row.behind} commit${row.behind === 1 ? '' : 's'} behind ${base}: bring ${base} in before opening or updating a pull request.` });
  if (row.merged && !row.main && row.changes === 0) hints.push({ text: `Everything on ${row.branch} is already on ${base}, and the tree is clean: the worktree can be removed.` });
  if (row.merged && !row.main && row.changes > 0) hints.push({ text: `Everything on ${row.branch} is already on ${base}, but there are uncommitted changes here.`, warn: true });
  if (!row.main && row.ahead && !pr?.pr && pr) hints.push({ text: `${row.ahead} commit${row.ahead === 1 ? '' : 's'} not in any pull request yet.` });
  if (files?.some((f) => overlapOf(row, f.path))) hints.push({ text: 'A file here is also changed in another worktree of this repository.', warn: true });
  if (!row.sessions.length && !row.missing) hints.push({ text: 'No session: start one here to carry on, or remove the worktree.' });
  right.append(h('div', {}, h('h3', {}, 'Worth knowing'),
    hints.length ? h('div', { class: 'pv-hints' }, hints.map((x) => h('div', { class: x.warn ? 'pv-warn' : 'pv-conv' }, x.text))) : h('div', { class: 'pv-conv' }, 'Nothing outstanding.')));

  // Actions
  const stop = (fn) => (e) => { e.stopPropagation(); fn(); };
  const actions = h('div', { class: 'pv-actions' });
  for (const s of row.sessions) {
    actions.append(h('button', { class: 'btn primary', onclick: stop(() => expand(s.id)) }, row.sessions.length > 1 ? `Open ${s.name}` : s.startsOnOpen ? 'Open and start' : 'Open session'));
    if (s.running && agentOf(s.command)?.showsConversation) actions.append(h('button', { class: 'btn', onclick: stop(() => openConversation(s)) }, row.sessions.length > 1 ? `Conversation of ${s.name}` : 'Conversation'));
  }
  if (!row.sessions.length && !row.missing) actions.append(h('button', { class: 'btn primary', onclick: stop(() => startSessionIn(row)) }, 'Start a session here'));
  if (pr?.pr) actions.append(h('button', { class: 'btn', onclick: stop(() => request('openUrl', { uri: pr.pr.url })) }, `View PR #${pr.pr.number}`));
  else if (pr && !row.main && row.ahead) actions.append(h('button', { class: 'btn', onclick: stop(() => request('openUrl', { uri: pr.newUrl })) }, 'New pull request'));
  if (row.repo && !row.main) actions.append(h('button', { class: 'btn', onclick: stop(() => confirmRemoveWorktree(row)) }, 'Remove worktree…'));
  right.append(h('div', {}, h('h3', {}, 'Actions'), actions));

  return h('div', { class: 'pv-detail', onclick: (e) => e.stopPropagation() }, left, right);
}

/** A session in a worktree that has none, with the options of the project's other sessions (the first Claude one). */
function startSessionIn(row) {
  const tab = activeTab();
  const members = projectMembers(tab.projectId);
  const like = members.find((s) => agentOf(s.command)) ?? members[0];
  const name = freeName(leafName(row.branch && !row.branch.startsWith('(') ? row.branch : row.path));
  addAndOpen({ directory: row.path, name, command: like ? ownOptionsOnly(like.command) : 'claude', project: tab.projectId === UNKNOWN ? '' : tab.projectId, server: row.repo?.server ?? undefined })
    .catch((e) => toast(e.message, true));
}

/**
 * Removing a worktree: its sessions go first (a process with the folder as its working directory would keep it), then
 * git removes it, never forced, so one with uncommitted changes is refused and left as it is. Git deletes the ignored
 * files in it all the same (a .env, local settings, build output), so those are listed, and Remove waits for a tick
 * saying they may go. The branch stays.
 */
function confirmRemoveWorktree(row) {
  const tab = activeTab();
  const projectId = tab.projectId;
  const repo = row.repo;
  let busy = row.changes > 0;
  let ignored = [];
  const error = h('div', { class: 'form-error', hidden: true });
  const remove = h('button', { class: 'btn danger primary', disabled: true }, 'Remove worktree');
  const agree = h('input', { type: 'checkbox' });
  const ignoredBox = h('div', { hidden: true });
  const busyNote = h('div', { class: 'form-error', hidden: !busy });
  const checking = h('div', { class: 'dim', hidden: row.missing }, 'Checking the folder for ignored files…');
  const ready = () => { remove.disabled = busy || (ignored.length > 0 && !agree.checked); };
  agree.addEventListener('change', ready);
  const showBusy = (n) => {
    busy = n > 0;
    busyNote.hidden = !busy;
    busyNote.textContent = `${n} file${n === 1 ? ' is' : 's are'} changed or new in this worktree and would be lost. Commit or undo ${n === 1 ? 'it' : 'them'} first.`;
  };
  if (busy) showBusy(row.changes);
  if (row.missing) ready();
  else {
    request('worktree.contents', { root: repo.root, path: row.path, ...onServer(repo.server) }).then((c) => {
      showBusy(c.changes);
      ignored = c.ignored ?? [];
      if (ignored.length) {
        const shown = 8;
        ignoredBox.replaceChildren(
          h('div', { class: 'form-error' }, `${ignored.length} ignored file${ignored.length === 1 ? ' or folder' : 's or folders'} in it will be deleted too. Git doesn't keep them, so they can't be got back:`),
          h('ul', { class: 'pv-files' }, ignored.slice(0, shown).map((f) => h('li', {}, f)),
            ignored.length > shown && h('li', { class: 'dim' }, `and ${ignored.length - shown} more`)),
          h('label', { class: 'check-field' }, agree, 'Delete these ignored files with the worktree'));
        ignoredBox.hidden = false;
      }
    }, () => {
      // An older server doesn't answer this; its removal deletes ignored files without asking, as it always did.
      ignoredBox.replaceChildren(h('div', { class: 'dim' }, 'Couldn\'t check the folder for ignored files; any there are deleted with it.'));
      ignoredBox.hidden = false;
    }).finally(() => { checking.hidden = true; ready(); });
  }
  remove.addEventListener('click', async () => {
    remove.disabled = true;
    remove.textContent = 'Removing…';
    try {
      for (const s of row.sessions) await request('removeSession', { id: s.id });
      await request('worktree.remove', { root: repo.root, path: row.path, deleteIgnored: ignored.length > 0 && agree.checked, ...onServer(repo.server) });
      closeModal();
      toast(`Removed the worktree at ${row.path}. The branch ${row.branch ?? ''} stays.`);
    } catch (e) {
      error.hidden = false;
      error.textContent = e.message;
      remove.textContent = 'Remove worktree';
      ready();
    }
    projectView.open.delete(normPath(row.path));
    const t = activeTab();
    if (isProjectTab(t) && t.projectId === projectId) loadProjectView(true);
  });
  openModal('Remove worktree', [
    h('div', {}, `Remove the worktree at ${row.path}?`),
    h('div', { class: 'dim' }, `The branch ${row.branch ?? ''} stays in the repository; only the folder goes.`),
    row.sessions.length > 0 && h('div', {}, `${row.sessions.length === 1 ? 'This session is' : 'These sessions are'} in it and will be removed first: ${row.sessions.map((s) => `"${s.name}"`).join(', ')}.`),
    busyNote,
    checking,
    ignoredBox,
    error,
  ], [h('button', { class: 'btn', onclick: closeModal, 'data-autofocus': true }, 'Cancel'), remove]);
}

// ---- Markdown: enough for Claude's answers, built as DOM nodes (never HTML strings)

function renderMarkdown(src) {
  const lines = src.replace(/\r\n?/g, '\n').split('\n');
  const out = [];
  const fenceRe = /^\s*(`{3,}|~{3,})/;
  const listRe = /^(\s*)([-*+]|\d+[.)])\s+(.*)$/;
  const hrRe = /^\s{0,3}([-*_])(\s*\1){2,}\s*$/;
  const headRe = /^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$/;
  const tableSepRe = /^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)+\|?\s*$/;
  const cells = (l) => l.trim().replace(/^\|/, '').replace(/\|$/, '').split('|').map((c) => c.trim());
  const isTable = (i) => lines[i].includes('|') && i + 1 < lines.length && tableSepRe.test(lines[i + 1]);
  const startsBlock = (i) => fenceRe.test(lines[i]) || headRe.test(lines[i]) || hrRe.test(lines[i]) ||
    listRe.test(lines[i]) || /^\s*>/.test(lines[i]) || isTable(i);

  let i = 0;
  while (i < lines.length) {
    const line = lines[i];
    let m;
    if (!line.trim()) { i++; continue; }
    if ((m = fenceRe.exec(line))) {
      const fence = m[1];
      const lang = line.trim().slice(fence.length).trim().split(/\s+/)[0];   // ```ts: panels colour it (colorizeCode)
      const code = [];
      for (i++; i < lines.length && !lines[i].trim().startsWith(fence); i++) code.push(lines[i]);
      i++;
      out.push(h('pre', { class: 'md-code' }, h('code', { 'data-lang': /^[\w#+.-]{1,30}$/.test(lang) ? lang : null }, code.join('\n'))));
    } else if ((m = headRe.exec(line))) {
      out.push(h('div', { class: `md-h md-h${m[1].length}` }, inline(m[2])));
      i++;
    } else if (hrRe.test(line)) {
      out.push(h('hr'));
      i++;
    } else if (/^\s*>/.test(line)) {
      const quoted = [];
      for (; i < lines.length && /^\s*>/.test(lines[i]); i++) quoted.push(lines[i].replace(/^\s*>\s?/, ''));
      out.push(h('blockquote', {}, renderMarkdown(quoted.join('\n'))));
    } else if (isTable(i)) {
      const head = cells(line);
      const rows = [];
      for (i += 2; i < lines.length && lines[i].includes('|') && lines[i].trim(); i++) rows.push(cells(lines[i]));
      out.push(h('table', {},
        h('thead', {}, h('tr', {}, head.map((c) => h('th', {}, inline(c))))),
        h('tbody', {}, rows.map((r) => h('tr', {}, head.map((_, k) => h('td', {}, inline(r[k] ?? ''))))))));
    } else if (listRe.test(line)) {
      const items = [];
      for (; i < lines.length; i++) {
        const lm = listRe.exec(lines[i]);
        if (lm) items.push({ indent: lm[1].length, ordered: /\d/.test(lm[2]), start: parseInt(lm[2], 10), text: lm[3] });
        else if (lines[i].trim() && /^\s{2,}/.test(lines[i])) items[items.length - 1].text += ' ' + lines[i].trim();
        else break;
      }
      out.push(listEl(items));
    } else {
      const para = [];
      for (; i < lines.length && lines[i].trim() && (para.length === 0 || !startsBlock(i)); i++) para.push(lines[i]);
      out.push(h('p', {}, para.map((l, k) => [k ? h('br') : null, inline(l.trim())])));
    }
  }
  return out;
}

/** Nests list items by indentation. */
function listEl(items) {
  const stack = [];
  let root = null;
  for (const it of items) {
    while (stack.length > 1 && it.indent < stack[stack.length - 1].indent) stack.pop();
    let cur = stack[stack.length - 1];
    if (!cur || it.indent > cur.indent + 1) {
      const list = h(it.ordered ? 'ol' : 'ul', { start: it.ordered && it.start !== 1 ? it.start : null });
      if (cur) (cur.el.lastElementChild || cur.el).append(list);
      else root = list;
      stack.push(cur = { indent: it.indent, el: list });
    }
    cur.el.append(h('li', {}, inline(it.text)));
  }
  return root;
}

const INLINE_RE = /(`+)(.+?)\1(?!`)|\*\*(.+?)\*\*|__(.+?)__|\*([^*\s](?:.*?[^*\s])?)\*|(?<![\w])_([^_\s](?:.*?[^_\s])?)_(?![\w])|\[([^\]]+)\]\((https?:\/\/[^)\s]+)\)|(https?:\/\/[^\s<>()]+[^\s<>().,;:!?'"])/g;

function inline(text) {
  const out = [];
  const re = new RegExp(INLINE_RE.source, 'g');
  let last = 0, m;
  while ((m = re.exec(text))) {
    if (m.index > last) out.push(text.slice(last, m.index));
    if (m[1]) out.push(h('code', { class: 'md-inline' }, m[2].replace(/^ (.+) $/, '$1')));
    else if (m[3] || m[4]) out.push(h('strong', {}, inline(m[3] || m[4])));
    else if (m[5] || m[6]) out.push(h('em', {}, inline(m[5] || m[6])));
    else if (m[7]) out.push(mdLink(m[8], inline(m[7])));
    else out.push(mdLink(m[9], m[9]));
    last = re.lastIndex;
  }
  if (last < text.length) out.push(text.slice(last));
  return out;
}

const mdLink = (url, kids) => h('a', {
  href: '#', title: url,
  onclick: (e) => { e.preventDefault(); request('openUrl', { uri: url }).catch((err) => toast(err.message, true)); },
}, kids);

// ------------------------------------------------------------------ Windows accent colour
// The host sends Windows' accent shades (lightest first, the accent itself at index 3) at start and whenever they change
// in Settings. Without them, or with the setting off, the app keeps its own purple.

/**
 * choice: 'windows' (follow Windows' accent), 'purple' (the app's own) or a #rrggbb. Someone who had turned the Windows
 * accent off before there was a choice gets the purple.
 */
const accent = {
  palette: null,
  choice: store.get('accentColour', store.get('useWindowsAccent', true) ? 'windows' : 'purple'),
};

/** Seven shades of one colour, lightest first and the colour itself at 3, like the palette Windows gives for its accent. */
function shadesOf(hex) {
  const rgb = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16));
  const mix = (to, t) => '#' + rgb.map((v) => Math.round(v + (to - v) * t).toString(16).padStart(2, '0')).join('');
  return [mix(255, .6), mix(255, .4), mix(255, .2), hex.toLowerCase(), mix(0, .15), mix(0, .35), mix(0, .55)];
}

/** WCAG contrast ratio of two #rrggbb colours (1 to 21). */
function contrast(a, b) {
  const lum = (hex) => {
    const [r, g, bl] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255)
      .map((v) => (v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
    return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
  };
  const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
}

/** Puts the accent colour on the page, and draws a theme's own dots again in it (and in the theme's colours). */
function applyAccent() {
  accentColours();
  themeDots();
}

function accentColours() {
  const root = document.documentElement.style;
  const own = themeLook()?.accent;   // a theme's own accent, or the one a monochrome theme built
  if (own) {
    root.setProperty('--accent-strong', own.strong);
    root.setProperty('--accent', own.line);
    return;
  }
  const c = accent.choice;
  const p = c === 'windows' ? accent.palette : /^#[0-9a-f]{6}$/i.test(c) ? shadesOf(c) : null;   // null: the purple
  if (!p || p.length < 7) {
    root.removeProperty('--accent');
    root.removeProperty('--accent-strong');
    return;
  }
  // Fills carry white text (active tabs, buttons, menus): the accent, or the first darker shade white reads well on.
  const strong = [3, 4, 5, 6].map((i) => p[i]).find((c) => contrast(c, '#ffffff') >= 4.5) ?? p[6];
  // Lines, ticks and highlights: on the dark chrome a lighter shade, as Windows uses in dark mode; on the light chrome
  // the accent or a darker one.
  const line = isLight()
    ? [3, 4, 5, 6].map((i) => p[i]).find((c) => contrast(c, '#eeeeee') >= 4.5) ?? p[6]
    : [2, 1, 0].map((i) => p[i]).find((c) => contrast(c, '#1f1f1f') >= 4.5) ?? p[0];
  root.setProperty('--accent-strong', strong);
  root.setProperty('--accent', line);
}

// ------------------------------------------------------------------ updates
// The host checks the repository's latest GitHub release; an update shows as a button in the title bar. Installing
// downloads and checks the installer, closes the app, updates silently and reopens it.

const UPDATE_EVERY_MS = 15 * 60 * 1000;
const updates = { info: null, current: null, checking: false, installing: false, auto: store.get('autoUpdateCheck', true) };

async function checkForUpdates(manual = false) {
  if (updates.checking) return;
  updates.checking = true;
  try {
    const r = await request('update.check');
    updates.current = r.current;
    updates.info = r.available ? r : null;
    renderUpdateButton();
    if (manual) {
      if (r.available) showUpdateDialog();
      else toast(`LlamaTree ${r.current} is the latest version.`);
    }
  } catch (e) {
    if (manual) toast(`Couldn't check for updates: ${e.message}`, true);
  } finally {
    updates.checking = false;
  }
}

function renderUpdateButton() {
  const b = $('#btnUpdate');
  b.hidden = !updates.info;
  if (updates.info) {
    b.replaceChildren(iconEl('down'), `Update to ${updates.info.version}`);
    b.title = `${updates.info.name} is available. Click for what's new.`;
  }
}

/** The release notes without their install instructions and checksum, which are for people downloading by hand. */
const updateNotes = (notes) => (notes || '').split(/^###\s*Install\b/m)[0].trim();

function showUpdateDialog() {
  const u = updates.info;
  if (!u) return;
  const running = state.sessions.filter((s) => s.running).length;
  const status = h('div', { class: 'update-status' });
  const install = h('button', { class: 'btn primary', hidden: !u.canInstall }, 'Update and restart');
  install.addEventListener('click', async () => {
    if (updates.installing) return;
    updates.installing = true;
    install.disabled = true;
    install.textContent = u.asksPassword ? 'Installing…' : 'Downloading…';
    status.classList.remove('error');
    status.textContent = '';
    try {
      await request('update.install');
      install.textContent = 'Closing…';   // the host closes the app; setup takes over
    } catch (e) {
      status.classList.add('error');
      status.textContent = e.message;
      install.disabled = false;
      install.textContent = 'Update and restart';
    } finally {
      updates.installing = false;
    }
  });
  openModal(`${u.name} is available`, [
    h('div', { class: 'update-from dim' }, `You have ${updates.current}.`),
    h('div', { class: 'update-notes md' }, renderMarkdown(updateNotes(u.notes) || 'No release notes.')),
    h('div', { class: 'update-what' }, u.canInstall
      ? `${u.asksPassword ? 'LlamaTree will install the update (your system asks for an administrator’s password), then close and reopen.' : 'LlamaTree will close, install the update and reopen.'}${running ? ` ${running} running session${running === 1 ? '' : 's'} will restart and carry on in ${running === 1 ? 'its' : 'their'} conversation${running === 1 ? '' : 's'}.` : ''}`
      : 'This copy of LlamaTree can’t install this release itself. Download it from the release page.'),
    status,
  ], [
    h('button', { class: 'btn', onclick: () => request('openUrl', { uri: u.pageUrl }) }, 'Release page'),
    h('div', { class: 'spacer' }),
    h('button', { class: 'btn', onclick: closeModal }, 'Later'),
    install,
  ]);
}

/**
 * Puts the current theme on everything: the page's colours, the terminals, diffs, accent shades and the window's title
 * bar. When it changed (from `before`), running Claude sessions are offered a restart to pick up their new colours.
 */
function applyTheme(before = null) {
  const name = themeName();
  const look = themeLook();
  store.set('themeLook', look);   // so it paints at once on the next start
  markTheme(look);
  syncVeilSliders();   // the new theme's amount (its own, or yours for it)
  for (const s of state.sessions) lightCycle(s, look?.cursor === 'light-cycle');   // sets the terminal's colours either way
  if (window.monaco) monaco.editor.setTheme(diffTheme(look));
  applyAccent();
  rainColours();   // the rain takes the accent, which is only now on the page
  if (floor.frame) floorSend({ type: 'info', info: floorInfo() });   // and so does a theme's own floor
  for (const f of pluginFrames.values()) if (f.ready) postPluginTheme(f.frame);   // one still loading gets it on its load
  // A theme's window and title bar take its own background; Light and Dark keep Windows' own.
  post({ type: 'theme', light: isLight(), background: look?.colors.chrome ?? null });
  if (before && before !== name) offerClaudeRestart();
}

/** Claude only reads its theme when it starts, so running sessions keep their old colours until they restart. */
function offerClaudeRestart() {
  const name = themeName();
  const stale = state.sessions.filter((s) => s.running && s.startedTheme && s.startedTheme !== name &&
    /^claude(\.exe)?(\s|$)/i.test(s.command.trim()) && !/(^|\s)(--settings|-p|--print)(\s|=|$)/.test(s.command));
  if (!stale.length) return;
  const n = stale.length;
  confirmDialog(`Update Claude's colours?`,
    `Claude in ${n} running session${n === 1 ? '' : 's'} still uses its ${name === 'light' ? 'dark' : 'light'} colours, ` +
    `which can be hard to read now. ${n === 1 ? 'It switches' : 'They switch'} when restarted: restart now? Each carries on ` +
    `in the conversation it's in; anything Claude is in the middle of is interrupted.`,
    `Restart ${n === 1 ? 'session' : `${n} sessions`}`, false,
    () => { for (const s of stale) restartSession(s, { resume: true }); });
}

function setThemePref(pref) {
  const before = themeName();
  floor.failed = null;   // choosing a theme again tries its floor again
  themePreview = null;
  theme.pref = pref;
  store.set('theme', pref);
  applyTheme(before);
}

// ------------------------------------------------------------------ notices
// Tips, offers and news along the top of the window, from notices.json on our site (read by the host, which
// leaves out what isn't for this version or today). One shows at a time; closing one hides it for good, and the next
// waits for the next check. Tips and offers can be turned off from the version menu; news can't.

const NOTICES_EVERY_MS = 30 * 60 * 1000;
const notices = { list: [], shown: null, waiting: false, dismissed: new Set(store.get('dismissedNotices', [])), tips: store.get('showTips', true) };

// ---- Counting users -------------------------------------------------------------------------------------------------
// Whether you've said yes to being counted (count.state and count.set in MainForm, TelemetryService behind them). The
// host keeps the answer and makes the hourly request; the page asks the question once, along the top, until it's
// answered either way, and offers the switch in the version menu.

const count = { enabled: undefined };   // undefined: not read yet; null: not asked yet; true or false: your answer
const COUNT_SENT = "Once an hour while it's open, the app makes one request to api.llamatree.dev that says six things: a random id made when you said yes, the app's version, the operating system and its version, and how many projects and sessions are open. Only how many: never their names, their folders or anything in them, and nothing that says who you are. The id stays the same from one request to the next (that's how a copy counts once), so the count shows which hours this copy was open; like any server, ours also sees the IP address each request comes from. We keep the id and those numbers by the hour for 400 days, and not the IP address, the user agent or anything else about the request. Turning it off throws the id away here, so turning it on again starts over with a new one.";
const PRIVACY_URL = 'https://github.com/LlamachantTechnology/LlamaTree/blob/main/docs/privacy.md#counting-users';

async function loadCount() {
  try { count.enabled = (await request('count.state')).enabled; } catch { count.enabled = false; }
  renderNotice();
}

async function setCount(on) {
  try { count.enabled = (await request('count.set', { enabled: on })).enabled; } catch (e) { toast(String(e), true); }
  renderNotice();
}

/** What the count is and what it sends, with the switch. */
function showCountDialog() {
  openModal('Counting users', [
    h('div', {}, "We'd like to know how many people use LlamaTree, on which versions and systems, and how much, and we don't want to know anything else."),
    h('div', {}, COUNT_SENT),
    h('div', {}, h('a', { href: '#', onclick: (e) => { e.preventDefault(); request('openUrl', { uri: PRIVACY_URL }); } }, 'Privacy and network, in full')),
  ], [
    h('label', { class: 'check-field' }, h('input', { type: 'checkbox', checked: count.enabled === true, onchange: (e) => setCount(e.target.checked) }), 'Count me among the users'),
    h('div', { class: 'spacer' }),
    h('button', { class: 'btn primary', onclick: closeModal }, 'Close'),
  ]);
}

// ---- Let my other computers connect --------------------------------------------------------------------------------
// This Windows computer as a server for LlamaTree on your others, through Windows' own OpenSSH Server (RemoteAccess in
// the window, which asks Windows for permission where it needs it). Only in a window of this computer's own sessions.

const canShareThisComputer = () => !machine && !IS_MAC && !IS_LINUX;

async function showRemoteAccessDialog() {
  let st;
  try { st = await request('remoteAccess.state'); } catch (e) { toast(e.message, true); return; }
  let busy = null;   // what's being done, while Windows asks or it runs
  let keysOnly = true, publicNetworks = false;
  const keyBox = h('textarea', { class: 'key-text', rows: 3, spellcheck: 'false', placeholder: 'ssh-ed25519 AAAA… you@laptop' });

  const run = async (what, type, args, after) => {
    busy = what;
    render();
    try {
      const said = await request(type, args);
      if (typeof said === 'string') toast(said);
      after?.();
    } catch (e) {
      toast(e.message, true);
    }
    busy = null;
    try { st = await request('remoteAccess.state'); } catch { /* keep what's shown */ }
    if (!$('#modalHost').hidden && $('#modalHost .remote-access')) render();
  };

  const code = (text) => h('code', { class: 'remote-access-code' }, text);
  const copy = (text) => h('button', { class: 'btn', onclick: () => navigator.clipboard.writeText(text).then(() => toast('Copied.'), (e) => toast(e.message, true)) }, 'Copy');

  function serverPart() {
    if (st.entra) {
      return [h('p', {}, `This PC is signed in with ${st.account}, a Microsoft Entra ID (work or school) account. Windows' SSH server can't sign those in with a key, which is all LlamaTree uses, so your other computers can't connect to this one. A PC signed in with a local or Microsoft account can be one.`)];
    }
    const on = st.installed && st.running;
    const parts = [h('div', { class: 'remote-access-status' }, h('span', { class: 'dot' + (on ? ' on' : '') }), on
      ? `On: OpenSSH Server is running${st.automatic ? ' and starts with Windows' : ' (it won’t start again after a restart)'}.`
      : st.installed ? 'Off: OpenSSH Server is installed, but not running.' : 'Off.')];
    if (on) {
      parts.push(h('p', {}, 'On your other computer, add a session with ', h('b', {}, 'Computer'), ' set to ', code(`${st.login}@${st.computer}`), ' (or this PC’s address in place of its name).'));
      if (st.addresses.length) parts.push(h('ul', { class: 'remote-access-list' }, st.addresses.map((a) =>
        h('li', {}, code(a.address), ` on ${a.network}`, a.tailscale ? ' (Tailscale: reachable from your other networks too)' : ''))));
      if (st.passwordSignIn) parts.push(h('p', { class: 'remote-access-warn' }, 'Password sign-in is on, so anyone who can reach this PC can try passwords. LlamaTree only needs keys. ',
        h('button', { class: 'btn', disabled: !!busy, onclick: () => run('Turning off password sign-in…', 'remoteAccess.passwordsOff', {}) }, 'Turn off password sign-in')));   // only that: the firewall rule stays on the networks it's on
      if (st.defaultShell) parts.push(h('p', { class: 'remote-access-warn' }, `OpenSSH Server runs commands in ${st.defaultShell} (its DefaultShell setting). LlamaTree needs cmd, its default: remove that setting for LlamaTree to connect.`));
    } else {
      parts.push(h('p', {}, 'Turning it on installs Windows’ own OpenSSH Server (from Windows Update; it can take a few minutes), starts it now and with Windows, and opens it in the firewall. Windows may ask for your permission once. Your sessions here keep running in your desktop session, and your other computers show them beside their own.'));
      parts.push(h('label', { class: 'check-field' }, h('input', { type: 'checkbox', checked: keysOnly, onchange: (e) => { keysOnly = e.target.checked; } }), 'Keys only: turn off password sign-in (recommended)'));
      parts.push(h('label', { class: 'check-field' }, h('input', { type: 'checkbox', checked: publicNetworks, onchange: (e) => { publicNetworks = e.target.checked; } }), 'Also on networks Windows calls public (a cloud VM’s, say)'));
    }
    // Rules of its own that Turn off doesn't touch (one you made, say): they open port 22 whatever this dialog says.
    if (st.otherRules?.length) {
      const names = st.otherRules.map((n) => `“${n}”`).join(', ');
      parts.push(h('p', { class: 'remote-access-warn' }, on
        ? `Other firewall rules let port 22 in too (${names}), on whatever networks they’re set for. Turn off leaves them on.`
        : `Other firewall rules still let port 22 in (${names}). Nothing answers while OpenSSH Server is off, but if it’s started some other way, they let other computers reach it. Remove them in Windows Defender Firewall if you don’t need them.`));
    }
    // The keys that can sign in as you.
    parts.push(h('div', { class: 'remote-access-head' }, 'Computers that can connect'));
    parts.push(st.keys.length
      ? h('ul', { class: 'remote-access-list' }, st.keys.map((k) => h('li', {}, k.comment || 'A key with no name', ' ',
        // Its fingerprint's start, which tells apart keys with the same name (ssh-keygen -lf shows it whole).
        h('code', { class: 'remote-access-code', title: k.fingerprint }, k.fingerprint.replace(/^SHA256:/, '').slice(0, 12) + '…'), ' ',
        h('button', { class: 'btn', disabled: !!busy, onclick: () => run('Removing the key…', 'remoteAccess.removeKey', { fingerprint: k.fingerprint }) }, 'Remove'))))
      : h('p', {}, st.admin ? 'None added here yet.' : 'None yet.', ' Paste another computer’s public key below (on it: the one line of ~/.ssh/id_ed25519.pub, or Copy in this dialog there).'));
    if (st.admin) parts.push(h('p', { class: 'remote-access-note' }, 'Keys added some other way aren’t listed: Windows keeps an administrator’s where only administrators can read them.'));
    parts.push(keyBox);
    parts.push(h('div', {}, h('button', { class: 'btn', disabled: !!busy, onclick: () => {
      if (!keyBox.value.trim()) { toast('Paste the other computer’s public key first.', true); return; }
      run('Adding the key…', 'remoteAccess.addKey', { key: keyBox.value }, () => { keyBox.value = ''; });
    } }, 'Add key'), st.admin ? h('span', { class: 'remote-access-note' }, ' Windows may ask for permission: an administrator’s keys are kept where only administrators can change them.') : null));
    return parts;
  }

  function myKeyPart() {
    const parts = [h('div', { class: 'remote-access-head' }, 'This computer’s key'),
      h('p', {}, 'For connecting from this computer to another: add this on that one.')];
    if (st.myKey) {
      parts.push(h('div', { class: 'remote-access-key' }, code(st.myKey.text), copy(st.myKey.text)));
    } else {
      parts.push(h('p', {}, 'This computer has no SSH key yet. ',
        h('button', { class: 'btn', disabled: !!busy, onclick: async () => {
          try { st.myKey = await request('remoteAccess.myKey.make'); render(); } catch (e) { toast(e.message, true); }
        } }, 'Make one')));
    }
    return parts;
  }

  function render() {
    const on = st.installed && st.running;
    openModal('Let my other computers connect', [
      h('div', { class: 'remote-access' }, ...serverPart(), ...myKeyPart()),
    ], [
      busy ? h('span', { class: 'remote-access-note' }, busy) : null,
      h('div', { class: 'spacer' }),
      !st.entra && on ? h('button', { class: 'btn', disabled: !!busy, onclick: () => run('Turning it off…', 'remoteAccess.disable', {}) }, 'Turn off') : null,
      !st.entra && !on ? h('button', { class: 'btn primary', disabled: !!busy, onclick: () => run('Turning it on… (installing OpenSSH Server can take a few minutes)', 'remoteAccess.enable', { keysOnly, publicNetworks }) }, 'Turn on') : null,
      h('button', { class: 'btn' + (on || st.entra ? ' primary' : ''), onclick: closeModal }, 'Close'),
    ]);
  }
  render();
}

/** The one question, along the top where tips go, until it's answered. */
function renderCountAsk(bar) {
  bar.hidden = false;
  bar.dataset.kind = 'count';
  bar.dataset.color = 'accent';
  bar.style.setProperty('--notice', '');
  bar.replaceChildren(
    h('span', { class: 'notice-kind' }, iconEl('info'), 'A question'),
    h('span', { class: 'notice-text' }, "May we count you? Once an hour, one request with a random id that stays the same, the app's version, your operating system and how many projects and sessions are open. Never their names or what's in them. With the IP address the request comes from, that shows when this copy is running (we don't keep the address). ",
      h('a', { class: 'notice-inline-link', href: '#', onclick: (e) => { e.preventDefault(); showCountDialog(); } }, 'What it sends')),
    h('span', { class: 'notice-actions' },
      h('button', { class: 'btn primary', onclick: () => setCount(true) }, 'Yes, count me'),
      h('button', { class: 'btn', onclick: () => setCount(false) }, 'No thanks')),
  );
  bar.oncontextmenu = null;
}
const NOTICE_KINDS = { tip: { icon: 'bulb', label: 'Tip' }, offer: { icon: 'gift', label: 'Offer' }, news: { icon: 'info', label: 'News' } };

async function checkNotices() {
  try {
    notices.list = await request('notices.check');
  } catch {
    return;   // offline, or the file is unreadable: keep what's showing
  }
  // Forget closed notices that have left the feed, so the list doesn't grow for ever.
  const ids = new Set(notices.list.map((n) => n.id));
  const kept = [...notices.dismissed].filter((id) => ids.has(id));
  if (kept.length !== notices.dismissed.size) { notices.dismissed = new Set(kept); store.set('dismissedNotices', kept); }
  notices.waiting = false;
  renderNotice();
}

/** A notice's text, with each [label](https://…) in it a link that opens in the browser (the host has checked them). */
function noticeText(text) {
  const parts = [];
  let at = 0;
  for (const m of text.matchAll(/\[([^[\]\n]+)\]\(([^()\s]+)\)/g)) {
    parts.push(text.slice(at, m.index));
    const url = m[2];
    parts.push(url.startsWith('https://')
      ? h('a', { class: 'notice-inline-link', href: '#', title: url, onclick: (e) => { e.preventDefault(); request('openUrl', { uri: url }); } }, m[1])
      : m[1]);
    at = m.index + m[0].length;
  }
  parts.push(text.slice(at));
  return parts;
}

// After one's closed, tips and offers wait for the next check (closing one shouldn't bring another); news doesn't.
const noticeAllowed = (n) => !notices.dismissed.has(n.id) && (n.kind === 'news' || (notices.tips && !notices.waiting));

function renderNotice() {
  const bar = $('#noticeBar');
  if (count.enabled === null) { renderCountAsk(bar); return; }   // the question about the count comes before any tip
  // The one showing (or asked for again) stays until it's closed or leaves the feed; otherwise the first allowed.
  const n = notices.list.find((x) => x.id === notices.shown?.id && !notices.dismissed.has(x.id)) ?? notices.list.find(noticeAllowed);
  notices.shown = n ?? null;
  bar.hidden = !n;
  if (!n) { bar.replaceChildren(); return; }
  const kind = NOTICE_KINDS[n.kind] ?? NOTICE_KINDS.tip;
  bar.dataset.kind = n.kind;
  // A named colour has its tone in the stylesheet; a #rrggbb of the notice's own is mixed with the theme there too.
  const own = !!cssColor(n.color);
  bar.dataset.color = own ? 'own' : n.color || 'accent';
  bar.style.setProperty('--notice', own ? n.color : '');
  fill(bar,
    h('span', { class: 'notice-kind' }, iconEl(kind.icon), kind.label),
    h('span', { class: 'notice-text' }, noticeText(n.text)),
    n.linkUrl && h('a', { class: 'notice-link', href: '#', title: n.linkUrl,
      onclick: (e) => { e.preventDefault(); request('openUrl', { uri: n.linkUrl }); } }, n.linkLabel, iconEl('chevR')),
    h('button', { class: 'tb-btn notice-close', title: "Close (this one won't show again)", 'aria-label': 'Close', onclick: () => dismissNotice(n) }, iconEl('close')),
  );
  bar.oncontextmenu = (e) => {
    e.preventDefault();
    showMenu(e.clientX, e.clientY, [
      { icon: 'close', label: "Don't show this again", action: () => dismissNotice(n) },
      { icon: 'gift', label: 'All tips and offers…', action: showNoticesDialog },
      n.kind !== 'news' && { icon: 'bulb', label: 'Show tips and offers', checked: true, action: () => setShowTips(false) },
    ]);
  };
}

function dismissNotice(n) {
  notices.dismissed.add(n.id);
  store.set('dismissedNotices', [...notices.dismissed]);
  notices.waiting = true;
  renderNotice();
}

function setShowTips(on) {
  notices.tips = on;
  store.set('showTips', on);
  if (notices.shown?.kind !== 'news') notices.shown = null;
  if (on) checkNotices(); else renderNotice();
}

/** Every notice in the feed today, closed or not, in full: one closed by mistake can be shown again. */
function showNoticesDialog() {
  const rows = notices.list.map((n) => {
    const kind = NOTICE_KINDS[n.kind] ?? NOTICE_KINDS.tip;
    const closed = notices.dismissed.has(n.id);
    const own = !!cssColor(n.color);
    return h('div', { class: 'notice-row' + (closed ? ' closed' : ''), 'data-color': own ? 'own' : n.color || 'accent', style: own ? `--notice:${n.color}` : null },
      h('div', { class: 'notice-row-head' },
        h('span', { class: 'notice-kind' }, iconEl(kind.icon), kind.label),
        closed && h('span', { class: 'dim' }, 'Closed'),
        notices.shown?.id === n.id && h('span', { class: 'dim' }, 'Showing'),
        h('span', { class: 'spacer' }),
        closed && h('button', { class: 'btn', onclick: () => {
          notices.dismissed.delete(n.id);
          store.set('dismissedNotices', [...notices.dismissed]);
          notices.shown = n;
          renderNotice();
          showNoticesDialog();
        } }, 'Show again')),
      h('div', { class: 'notice-row-text' }, noticeText(n.text)),
      n.linkUrl && h('a', { class: 'notice-link', href: '#', title: n.linkUrl,
        onclick: (e) => { e.preventDefault(); request('openUrl', { uri: n.linkUrl }); } }, n.linkLabel, iconEl('chevR')));
  });
  openModal('Tips and offers', [
    rows.length ? h('div', { class: 'notice-rows' }, rows) : h('div', { class: 'dim' }, 'There are no tips, offers or news at the moment.'),
  ], [
    h('label', { class: 'check-field' }, h('input', { type: 'checkbox', checked: notices.tips, onchange: (e) => setShowTips(e.target.checked) }), 'Show tips and offers'),
    h('div', { class: 'spacer' }),
    h('button', { class: 'btn primary', onclick: closeModal }, 'Close'),
  ]);
}

/** The version number's menu: updates, release notes and the tips along the top. */
// ------------------------------------------------------------------ closing the window

/** What closing the window does with running sessions: 'ask', 'keep' (they run on without it) or 'stop'. */
const closeChoice = () => store.get('closeChoice', 'ask');

let closeAsking = false;

/**
 * The window's close button (HostLink.AskToClose): sessions run in the session host, so closing the window can leave
 * them running. With any running, this asks whether to keep them running or stop them, unless you've chosen once
 * and for all. The answer goes to the host, which closes the window.
 */
async function onCloseRequested() {
  post({ type: 'window.closing' });   // the window waits a moment for this, then closes regardless
  if (closeAsking) return;
  let info;
  try { info = await request('app.closeInfo'); } catch { info = { running: 0 }; }
  const choice = closeChoice();
  if (!info.running || choice !== 'ask') {
    request('app.close', { stop: !!info.running && choice === 'stop' });
    return;
  }
  closeAsking = true;
  const remember = h('input', { type: 'checkbox' });
  const answer = (stop) => {
    if (remember.checked) store.set('closeChoice', stop ? 'stop' : 'keep');
    closeModal();
    request('app.close', { stop });
  };
  openModal('Close LlamaTree', [
    ...info.message.split('\n\n').map((p) => h('p', {}, p)),
    h('label', { class: 'check-field' }, remember, 'Don’t ask again (change it in the version menu, top right)'),
  ], [
    h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('div', { class: 'spacer' }),
    h('button', { class: 'btn danger', onclick: () => answer(true) }, 'Stop sessions'),
    h('button', { class: 'btn primary', 'data-autofocus': '', onclick: () => answer(false) }, 'Keep running'),
  ]);
  onModalClose = () => { closeAsking = false; };
}

/** The window couldn't reach a session host, nor start one. */
// ------------------------------------------------------------------ servers

/**
 * Whose sessions this window shows: null for this computer's; for a server's (a window opened with Connect to a
 * server…), { remote: the SSH target, machine, version: the server's LlamaTree, windowVersion: this one's }.
 */
let machine = null;

/**
 * Servers whose sessions show among this computer's (s.server is how each is reached: user@server, or a Host from the
 * SSH config). This computer's LlamaTree keeps a connection to each (AppHost.Servers): target → { target, state:
 * 'connecting' | 'online' | 'offline' | 'elsewhere', problem, machine, version }.
 */
const servers = new Map();

function setServers(list) {
  if (!list) return;
  const before = JSON.stringify([...servers.values()]);
  servers.clear();
  for (const c of list) servers.set(c.target, c);
  if (JSON.stringify([...servers.values()]) === before || !state.restored) return;
  for (const s of state.sessions) if (s.server) renderTileHeader(s);
  renderSessionTabs();
}

/** The connection to the session's server, or null for a session on this computer. */
const serverOf = (s) => (s?.server ? servers.get(s.server) ?? { target: s.server, state: 'connecting' } : null);

/** Whether the session is on a server that can't be reached now. */
const serverDown = (s) => !!s?.server && serverOf(s).state !== 'online';

/** For a request about a folder rather than a session: which server it's on ({} for this computer). */
const onServer = (server) => (server ? { server } : {});

function serverStateText(c) {
  return {
    online: `On ${c.target}`,
    connecting: `Connecting to ${c.target}…`,
    offline: `Can’t reach ${c.target}`,
    elsewhere: `Showing in another window`,
  }[c.state] ?? c.target;
}

function serverTitle(c) {
  if (!c) return '';
  if (c.state === 'online') return `Runs on ${c.machine || c.target}, reached over SSH as ${c.target}. It keeps running there when LlamaTree closes or the connection drops.` +
    (c.outdated ? `\n${serverVersionText(c)} Click to update it.` : '');
  if (c.state === 'connecting') return `Connecting to ${c.target}…`;
  if (c.notInstalled) return `LlamaTree isn’t installed on ${c.target}.\nThe session is there, but nothing runs it until LlamaTree is. Click to install it.`;
  if (c.state === 'elsewhere') return `${c.problem ?? ''}\nClick to show ${c.target}’s sessions here instead.`;
  return `Can’t reach ${c.target}${c.problem ? ':\n' + c.problem : '.'}\nThe session keeps running there; LlamaTree keeps trying. Click to try now.`;
}

/** The server a session runs on, by its tile's name: click it to reconnect when the server can't be reached. */
function serverTag(s) {
  const c = serverOf(s);
  if (!c) return null;
  const down = c.state !== 'online';
  const stale = !down && c.outdated;
  return h('span', {
    class: 'server-tag' + (down ? ' down' : stale ? ' stale' : ''), title: serverTitle(c),
    onclick: c.notInstalled ? ((e) => { e.stopPropagation(); installServer(c.target); })
      : down && c.state !== 'connecting' ? ((e) => { e.stopPropagation(); request('servers.reconnect', { server: c.target }).catch((err) => toast(err.message, true)); })
      : stale && ((e) => { e.stopPropagation(); updateServer(c); }),
  }, iconEl('server'), serverName(c), stale && iconEl('up'));
}

/**
 * Installs LlamaTree on a server that doesn't have it (servers.install), once you've said yes: its install script from
 * the latest release, run over ssh, installs the package with sudo where that needs no password, and otherwise a copy
 * of your own in your home folder there. Then the connection is made again.
 */
function installServer(target) {
  confirmDialog(`Install LlamaTree on ${target}?`, [
    `LlamaTree isn't installed on ${target}, and its sessions need it there.`,
    `${target} downloads LlamaTree's install script from its latest GitHub release and runs it. The script checks what it downloads against the checksums GitHub publishes, installs the package with sudo where sudo needs no password, and otherwise installs a copy just for your account, in ~/.local/share/LlamaTree (it updates itself).`,
  ].join('\n\n'), 'Install', false, async () => {
    toast(`Installing LlamaTree on ${target}…`);
    try {
      toast(await request('servers.install', { server: target }));
    } catch (err) {
      openModal(`LlamaTree wasn't installed on ${target}`, [h('pre', { class: 'host-error' }, err.message)],
        [h('div', { class: 'spacer' }), h('button', { class: 'btn primary', onclick: closeModal }, 'OK')]);
    }
  });
}

/** What a server's version is next to this computer's, when they differ. */
function serverVersionText(c) {
  return `${serverName(c)} runs LlamaTree ${c.version}; this computer runs ${c.current}.`;
}

/**
 * Updates a server's LlamaTree to this computer's version (servers.update), once you've said yes: the server downloads
 * the release's package from GitHub, checks it and installs it with sudo where that needs no password (otherwise you're
 * told what to run there), then LlamaTree restarts there, which stops its sessions.
 */
function updateServer(c) {
  const name = serverName(c);
  const running = state.sessions.filter((s) => s.server === c.target && s.running);
  confirmDialog(`Update LlamaTree on ${name}?`, [
    serverVersionText(c),
    `${name} downloads LlamaTree ${c.current} from GitHub, checks it against the checksum GitHub publishes, and installs it with sudo. That works where sudo needs no password; otherwise you're told what to run there.`,
    running.length
      ? `LlamaTree then restarts on ${name}, which stops ${running.length === 1 ? 'its running session' : `its ${running.length} running sessions`} (${running.map((s) => s.name).join(', ')}). ${running.length === 1 ? 'It picks' : 'Each picks'} up its conversation where it left off when you open it again.`
      : `LlamaTree then restarts on ${name}.`,
  ].join('\n\n'), 'Update', running.length > 0, async () => {
    toast(`Updating LlamaTree on ${name}…`);
    try {
      toast(await request('servers.update', { server: c.target }));
    } catch (err) {
      openModal(`LlamaTree wasn't updated on ${name}`, [h('pre', { class: 'host-error' }, err.message)],
        [h('div', { class: 'spacer' }), h('button', { class: 'btn primary', onclick: closeModal }, 'OK')]);
    }
  });
}

/** A server, briefly: its own name once connected (vm-build), else how it's reached without the user (4.204.25.78). */
function serverName(c) {
  return c.machine || c.target.replace(/^ssh:\/\//, '').replace(/:\d+$/, '').replace(/^.*@/, '');
}

function onMachine(m) {
  if (!m.remote) return;
  machine = m;
  document.body.classList.add('remote');
  $('#remoteBadge')?.remove();
  $('#appVersion').before(h('span', { id: 'remoteBadge', class: 'remote-badge', title: `These sessions run on ${m.machine || m.remote}, reached over SSH as ${m.remote}. They keep running there when this window closes or the connection drops.` },
    iconEl('terminal'), m.remote));
  if (m.version && m.windowVersion && m.version !== m.windowVersion)
    toast(`${m.remote} has LlamaTree ${m.version}, and this computer ${m.windowVersion}. If something doesn’t work, update the older one.`, true);
}

/** The connection to the server dropped: its sessions run on there, and the window is trying to reach them again. */
function onReconnecting(m) {
  openModal(`Reconnecting to ${m.remote}…`, [
    h('p', {}, 'The connection to the server dropped. Your sessions keep running there, and LlamaTree is trying to reach them again.'),
    h('p', {}, 'They’ll show here as soon as it does.'),
  ], [h('div', { class: 'spacer' }), h('button', { class: 'btn primary', onclick: closeModal }, 'OK')]);
}

/**
 * A server's folders and files, for a window showing a server's sessions (this computer's file manager and folder
 * picker can't reach them). Double-clicking a folder (or Enter) goes into it; a file opens on this computer, from a
 * copy the server sends (fs.open). With onPick it chooses a folder: its button picks the folder selected, else the one
 * shown. `select` names an entry to select once the folder is shown. Returns the element.
 */
function serverBrowser({ path = '', select = null, onPick = null, server = null } = {}) {
  let shown = null;   // the folder's listing (fs.list): { path, parent, home, separator, entries, more }
  let showHidden = store.get('browser.hidden', false);
  const where = h('input', { class: 'fb-path', spellcheck: 'false', title: 'A folder on the server: type a path and press Enter' });
  const list = h('div', { class: 'fb-list', tabindex: '0' });
  const status = h('span', { class: 'fb-status' });
  const pick = onPick && h('button', { class: 'btn primary', onclick: () => onPick(selectedEntry()?.folder ? full(selectedEntry().name) : shown?.path) }, 'Use this folder');
  const full = (name) => shown.path.replace(/[\\/]+$/, '') + shown.separator + name;
  const rows = () => [...list.querySelectorAll('.fb-item')];
  const selectedEntry = () => { const r = list.querySelector('.fb-item.selected'); return r ? r._entry : null; };
  const choose = (row) => {
    for (const r of rows()) r.classList.toggle('selected', r === row);
    row?.scrollIntoView({ block: 'nearest' });
    if (pick) pick.textContent = row?._entry.folder ? `Use ${row._entry.name}` : 'Use this folder';
  };
  const go = async (p, sel = null) => {
    try {
      shown = await request('fs.list', { path: p, ...onServer(server) });
    } catch (err) {
      status.textContent = err.message;
      status.classList.add('form-error');
      if (!shown) where.value = p;
      return;
    }
    status.classList.remove('form-error');
    where.value = shown.path;
    draw(sel);
  };
  const open = (e) => {
    if (e.folder) { go(full(e.name)); return; }
    toast(`Opening ${e.name}…`);
    request('fs.open', { path: full(e.name), ...onServer(server) }).catch((err) => toast(err.message, true));
  };
  const up = () => { if (shown?.parent) go(shown.parent, shown.path.replace(/[\\/]+$/, '').split(/[\\/]/).pop()); };
  const draw = (sel) => {
    const entries = shown.entries.filter((e) => showHidden || !e.hidden);
    list.replaceChildren(...entries.map((e) => {
      const row = h('div', { class: 'fb-item' + (e.hidden ? ' hidden-entry' : ''), title: e.name, onclick: () => choose(row), ondblclick: () => open(e) },
        iconEl(e.folder ? 'folder' : 'file'), h('span', { class: 'name' }, e.name), !e.folder && h('span', { class: 'size' }, sizeText(e.size)));
      row._entry = e;
      return row;
    }));
    if (!entries.length) list.append(h('div', { class: 'fb-empty' }, 'This folder is empty.'));
    const folders = entries.filter((e) => e.folder).length;
    const hiddenCount = shown.entries.length - entries.length;
    const plural = (n, word) => `${n} ${word}${n === 1 ? '' : 's'}`;
    status.textContent = `${plural(folders, 'folder')}, ${plural(entries.length - folders, 'file')}` +
      (hiddenCount ? ` (${hiddenCount} hidden)` : '') + (shown.more ? ', and more not listed' : '');
    choose(rows().find((r) => r._entry.name === sel) ?? null);
    if (!sel) list.scrollTop = 0;
  };
  where.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); e.stopPropagation(); go(where.value); } });
  list.addEventListener('keydown', (e) => {
    const all = rows();
    const at = all.findIndex((r) => r.classList.contains('selected'));
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      choose(all[Math.max(0, Math.min(all.length - 1, at + (e.key === 'ArrowDown' ? 1 : -1)))]);
    } else if (e.key === 'Enter' && at >= 0) {
      e.preventDefault(); e.stopPropagation();
      open(all[at]._entry);
    } else if (e.key === 'Backspace') {
      e.preventDefault();
      up();
    }
  });
  const hiddenBox = h('input', { type: 'checkbox', checked: showHidden, onchange: () => { showHidden = hiddenBox.checked; store.set('browser.hidden', showHidden); if (shown) draw(selectedEntry()?.name); } });
  go(path, select);
  return h('div', { class: 'file-browser' },
    h('div', { class: 'fb-bar' },
      h('button', { class: 'icon-btn', title: 'Up a folder (Backspace)', onclick: up }, iconEl('up')),
      h('button', { class: 'icon-btn', title: 'Home folder', onclick: () => go('~') }, iconEl('folder')),
      where),
    list,
    h('div', { class: 'fb-foot' }, status, h('label', { class: 'fb-hidden' }, hiddenBox, 'Show hidden'), pick));
}

/** A size in bytes, as KB, MB or GB. */
function sizeText(n) {
  if (n == null) return '';
  if (n < 1024) return `${n} B`;
  const units = ['KB', 'MB', 'GB', 'TB'];
  let v = n / 1024, i = 0;
  while (v >= 1024 && i < units.length - 1) { v /= 1024; i++; }
  return `${v < 10 ? v.toFixed(1) : Math.round(v)} ${units[i]}`;
}

/** A server's folder, in a dialog of its own: what "open the folder" does for a window showing a server's sessions. */
function browseServerFolder(path, select, server = null) {
  const browser = serverBrowser({ path, select, server });
  const c = server && servers.get(server);
  openModal(`Files on ${c ? c.machine || c.target : server || machine?.machine || machine?.remote || 'the server'}`, [browser], [
    h('button', { class: 'btn', onclick: () => navigator.clipboard.writeText(browser.querySelector('.fb-path').value) }, 'Copy path'),
    h('div', { class: 'spacer' }),
    h('button', { class: 'btn primary', onclick: closeModal }, 'Close'),
  ]);
  $('#modalHost .modal').classList.add('wide');
  setTimeout(() => browser.querySelector('.fb-list').focus(), 30);
}

function onHostFailed(m = {}) {
  if (m.remote) {
    openModal(`Couldn’t reach ${m.remote}`, [
      h('p', {}, 'LlamaTree couldn’t connect to the server’s sessions.'),
      m.message && h('pre', { class: 'host-error' }, m.message),
      h('p', { class: 'help' }, 'It signs in with ssh using your keys or ssh-agent, without asking for a password, and needs LlamaTree installed on the server (the llamatree command). Check that ssh ' + m.remote + ' works from a terminal.'),
    ], [h('div', { class: 'spacer' }), h('button', { class: 'btn', onclick: closeModal }, 'Close'),
      h('button', { class: 'btn primary', onclick: () => { closeModal(); request('app.reconnect').catch(() => {}); } }, 'Try again')]);
    return;
  }
  openModal('LlamaTree couldn’t start', [
    h('p', {}, 'The part of LlamaTree that runs your sessions didn’t start, so no sessions can be shown.'),
    h('p', {}, 'Close LlamaTree and open it again. If it keeps happening, restart your computer.'),
  ], [h('div', { class: 'spacer' }), h('button', { class: 'btn primary', onclick: closeModal }, 'OK')]);
}

function versionMenu(x, y) {
  showMenu(x, y, [
    // A server's LlamaTree is updated on the server, as its other packages are.
    ...(machine ? [] : [
      { icon: 'refresh', label: 'Check for updates', action: () => checkForUpdates(true) },
      { icon: 'down', label: 'Check for updates automatically', checked: updates.auto, action: () => {
        updates.auto = !updates.auto;
        store.set('autoUpdateCheck', updates.auto);
        if (updates.auto) checkForUpdates();
      } },
    ]),
    ...(canShareThisComputer() ? [{ icon: 'server', label: 'Let my other computers connect…', action: showRemoteAccessDialog }, '-'] : []),
    { icon: 'bulb', label: 'Show tips and offers', checked: notices.tips, action: () => setShowTips(!notices.tips) },
    { icon: 'gift', label: 'Tips and offers…', action: showNoticesDialog },
    '-',
    { icon: 'info', label: 'Count me among the users', checked: count.enabled === true, action: () => setCount(count.enabled !== true) },
    { label: [h('span', { class: 'menu-indent' }), 'What the count sends…'], action: showCountDialog },
    '-',
    { header: 'Closing the window with sessions running' },
    ...[['ask', 'Ask each time'], ['keep', 'Keep them running'], ['stop', 'Stop them']].map(([value, label]) =>
      ({ label, checked: closeChoice() === value, action: () => store.set('closeChoice', value) })),
    { label: machine ? `Quit and stop all sessions on ${machine.remote}` : 'Quit and stop all sessions', action: () => request('app.close', { stop: true }) },
    '-',
    { label: 'Close a session when its agent or shell quits', checked: closeOnQuit(), action: () => store.set('closeOnQuit', !closeOnQuit()) },
    '-',
    // The app's log: what went wrong that nobody was told (see AppLog), for when something seems off.
    { icon: 'folder', label: machine ? `Open the log folder on ${machine.remote}` : 'Open the log folder', action: () => request('logs.openFolder') },
    { icon: 'info', label: `LlamaTree ${updates.current ?? ''}`.trim() + ' · release notes',
      action: () => request('openUrl', { uri: 'https://github.com/LlamachantTechnology/LlamaTree/releases' }) },
  ]);
}

/**
 * A theme's swatch for the menu: its terminal's background with a dot of its accent (or its text colour). System is
 * half Light and half Dark.
 */
function themeSwatch(t) {
  if (t === 'system') return h('span', { class: 'theme-swatch', style: 'background:linear-gradient(135deg,#ffffff 50%,#181818 50%)' });
  const [bg, dot] = t === 'light' ? ['#ffffff', '#1e1e1e'] : t === 'dark' ? ['#181818', '#cccccc']
    : themeSwatchColours(t);
  return h('span', { class: 'theme-swatch', style: `background:${bg}` }, h('i', { style: `background:${dot}` }));
}

/** A theme's background and accent, a monochrome one's as built from your accent colour (see monochromeLook). */
function themeSwatchColours(t) {
  const made = t.monochrome ? monochromeLook(accentColour(), t.base === 'light') : {};
  const terminal = { ...made.terminal, ...t.terminal }, colors = { ...made.colors, ...t.colors };
  const fallback = t.base === 'light' ? ['#ffffff', '#1e1e1e'] : ['#181818', '#cccccc'];
  return [terminal.background ?? colors.chrome ?? fallback[0], (t.accent ?? made.accent)?.line ?? terminal.foreground ?? fallback[1]];
}

/** The theme menu (next to the version number): System, Light, Dark and the themes, and the accent colour. */
function themeMenu(x, y) {
  const c = accent.choice;
  const colour = c === 'windows' ? accent.palette?.[3] ?? '#7160e8' : c === 'purple' ? '#7160e8' : c;
  const own = currentTheme();   // a theme with an accent of its own (not a monochrome one: that's built from yours)
  const suggested = suggestedAccents();
  const named = suggested.find((a) => a.color === String(c).toLowerCase());
  showMenu(x, y, [
    { header: 'Theme' },
    { icon: themeSwatch('system'), label: `System (follows ${OS_NAME})`, checked: theme.pref === 'system', action: () => setThemePref('system') },
    { icon: themeSwatch('light'), label: 'Light', checked: theme.pref === 'light', action: () => setThemePref('light') },
    { icon: themeSwatch('dark'), label: 'Dark', checked: theme.pref === 'dark', action: () => setThemePref('dark') },
    ...themes.list.map((t) => ({ icon: themeSwatch(t), label: t.name, checked: theme.pref === t.id, kbd: t.builtIn ? '' : 'Yours', action: () => setThemePref(t.id) })),
    themes.problems.length > 0 && { icon: 'warn', label: `${themes.problems.length} theme${themes.problems.length === 1 ? '' : 's'} not loaded`, kbd: 'Why?', action: () => toast(themes.problems.join('\n'), true) },
    '~',
    own?.floor && { label: `Show ${own.name}’s own floor`, checked: floor.on, action: () => setThemeFloors(!floor.on) },
    { icon: 'save', label: 'Save as a new theme…', action: showSaveThemeDialog },
    { icon: 'bag', label: 'Get themes…', action: () => openGallery('themes') },
    { icon: 'folder', label: 'Open the themes folder', action: () => request('themes.openFolder') },
    '-',
    { header: 'Accent colour' },
    own?.accent
      ? { icon: h('span', { class: 'accent-dot', style: `background:${own.accent.line}` }), label: `${own.name}'s own`,
        action: () => toast(`${own.name} has an accent colour of its own. Choose another theme to change it.`) }
      : { icon: h('span', { class: 'accent-dot', style: `background:${colour}` }),   // one the theme suggests goes by its name
        label: named ? named.name : c === 'windows' && accent.palette ? `${OS_NAME} accent` : c === 'windows' || c === 'purple' ? 'Original purple' : 'Custom',
        kbd: 'Change…', action: showAccentDialog },
    '-',
    { header: 'Status dots' },
    { icon: h('span', { class: 'menu-dot', 'data-dots': shownDotStyle() }, h('span', { class: 'dot attention' })),   // the style in use, waiting for you
      label: shownDotStyle() === 'theme' ? `${themeLook().name}’s own` : DOT_STYLES.find((d) => d.id === dotStyle.id).name,
      kbd: 'Change…', action: showDotStyleDialog },
    '-',
    { header: 'Terminals' },
    { label: state.maxCols ? `At most ${state.maxCols} columns wide` : 'As wide as their pane', kbd: 'Change…', action: showMaxColsDialog },
    '-',
    { header: 'Terminal text' },
    { label: `${state.termFont || termFontOwn()}, ${state.fontSize}${state.termLineHeight === 1 ? '' : `, line spacing ${state.termLineHeight.toFixed(1)}`}`,
      kbd: 'Change…', action: showTermTextDialog },
    '-',
    { header: 'Which terminal you’re typing in' },
    { label: 'Name under each terminal', checked: cues.strip, action: () => setCue('strip', !cues.strip) },
    { label: 'Dim the others side by side', checked: cues.dim, action: () => setCue('dim', !cues.dim) },
    { label: 'Show the name when you switch', checked: cues.flash, action: () => setCue('flash', !cues.flash) },
    '-',
    { header: 'When a session needs your answer (and you’re elsewhere)' },
    { label: IS_MAC ? 'Flash the Dock icon' : 'Flash the taskbar icon', checked: askCues.flash, action: () => setAskCue('flash', !askCues.flash) },
    { label: 'Play a sound', checked: askCues.sound, action: () => setAskCue('sound', !askCues.sound) },
    { label: 'Show a notification', checked: askCues.notify, action: () => setAskCue('notify', !askCues.notify) },
    '-',
    ...navLayoutItems(),
    '-',
    { header: 'Plugins' },
    ...plugins.list.flatMap((p) => [
      { icon: pluginIcon(p.id), label: p.title, kbd: pluginPlacement(p) === 'panel' ? 'Side panel' : '', action: () => openPlugin(p.id) },
      ...p.menu.filter((m) => m.where.includes('palette')).map((m) => ({ label: [h('span', { class: 'menu-indent' }), m.label], action: () => openPlugin(p.id, m.command, { menu: 'palette' }) })),
      p.toolbar && hiddenPluginButtons.has(p.id) && { label: [h('span', { class: 'menu-indent' }), 'Show its title bar button'], action: () => setPluginButton(p.id, true) },
    ]),
    plugins.list.length > 0 && '~',   // the plugins, then what's done about them (as under Theme)
    relayWaiting() > 0
      ? { icon: 'shield', label: 'Permissions', kbd: `${relayWaiting()} waiting for your answer`, action: () => openPermissions('session') }
      : { icon: 'shield', label: 'Permissions', kbd: 'Plugins and sessions', action: () => openPermissions() },
    plugins.problems.length > 0 && { icon: 'warn', label: `${plugins.problems.length} couldn't be loaded`, kbd: 'Why?', action: () => toast(plugins.problems.join('\n'), true) },
    { icon: 'bag', label: 'Get plugins…', action: () => openGallery('plugins') },
    { icon: 'folder', label: 'Open the plugins folder', action: () => request('plugins.openFolder') },
  ]);
}

/** The accent colours the theme on suggests ({ name, color }), offered first in Accent colour, unless it has an accent of its own. */
const suggestedAccents = () => { const t = currentTheme(); return t?.accent ? [] : t?.accents ?? []; };

/**
 * Save as a new theme: the theme on screen, whichever it is, written to the themes folder as a file with every colour, to
 * start a theme of your own from. It's read from what's showing, so it's always complete and matches what you see; a
 * monochrome theme is saved with the colours your accent gives it now.
 */
function showSaveThemeDialog() {
  const look = themeLook();
  const now = look?.name ?? (isLight() ? 'Light' : 'Dark');
  const name = h('input', { type: 'text', value: `My ${now}`, maxlength: '40', spellcheck: 'false' });
  const save = async () => {
    const title = name.value.trim();
    if (!title) { name.focus(); return; }
    try {
      const id = await request('themes.save', { theme: themeSnapshot(title) });
      closeModal();
      await loadThemes();
      setThemePref(id);
      toast(`Saved "${title}" as ${id}.json in your themes folder.`);
    }
    catch (e) { toast(e.message, true); }
  };
  name.addEventListener('keydown', (e) => { if (e.key === 'Enter') save(); });
  openModal('Save as a new theme', [
    field('Name', name, `A copy of ${now} as it looks now, with every colour written out, in your themes folder. Change the file to make the theme your own; it shows in this menu.`),
  ], [
    h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('button', { class: 'btn primary', onclick: save }, 'Save'),
  ]);
  setTimeout(() => name.select(), 30);
}

/** The theme on screen as a theme file (see ThemeCatalog): every colour the page, terminals and diffs are using. */
function themeSnapshot(title) {
  const look = themeLook();
  const css = getComputedStyle(document.documentElement);
  const value = (name) => css.getPropertyValue('--' + name).trim();
  const terminal = termTheme(look);
  const editor = MONACO_COLORS[isLight() ? 'vs2026-light' : 'vs2026-dark'];
  const diff = { ...Object.fromEntries(Object.entries(DIFF_COLOR_IDS).filter(([, id]) => editor[id]).map(([name, id]) => [name, editor[id]])), ...look?.diff };
  return {
    name: title,
    base: themeName(),
    ...(look?.font ? { font: look.font } : {}),
    ...(look?.glow ? { glow: true } : {}),
    ...(look?.grid ? { grid: true } : {}),
    ...(look?.rain ? { rain: true } : {}),
    ...(look?.cursor ? { cursor: look.cursor } : {}),
    ...(veilOwn(look) !== null ? { terminalBackground: Math.round(veilAmount()) } : {}),   // as you have it now
    accent: { line: value('accent'), strong: value('accent-strong') },
    // A status colour of its own only where it differs from the one it would take (status-ok is ok's, and so on), so
    // changing ok in the file changes the dots too.
    colors: Object.fromEntries(themes.names.colors.map((n) => [n, value(n)])
      .filter(([n, v]) => v && !(n.startsWith('status-') && v === value(n.slice(7))))),
    terminal: Object.fromEntries(themes.names.terminal.filter((n) => terminal[n]).map((n) => [n, terminal[n]])),
    diff: Object.fromEntries(themes.names.diff.filter((n) => diff[n]).map((n) => [n, diff[n]])),
    ...(look?.dots ? { dots: dotsFile(look.dots) } : {}),
  };
}

/** A theme's dots as its file has them (ThemeDots reads them into states of shapes with a kind). */
function dotsFile(dots) {
  const shape = (s) => ({ [s.kind]: s.kind === 'path' ? s.path : s.numbers, fill: s.fill, stroke: s.stroke, width: s.width, opacity: s.opacity });
  return {
    ...(dots.about ? { about: dots.about } : {}),
    size: dots.size,
    ...Object.fromEntries(Object.entries(dots.states ?? {}).map(([state, d]) =>
      [state, { image: { viewBox: d.image.viewBox, shapes: d.image.shapes.map(shape) }, motion: d.motion }])),
  };
}

/**
 * Status dots: each style as a card showing every state moving, picked like the accent colour: each click previews it
 * on the whole app, and Cancel puts back what was there. The cards sit outside #app, so each shows its own style. A
 * theme with dots of its own has a card of its own first; picking another while it's on puts its own aside, for it only.
 */
function showDotStyleDialog() {
  const look = themeLook();
  const own = look?.dots ? { id: 'theme', name: `${look.name}’s own`, about: look.dots.about ?? `The status dots ${look.name} comes with.` } : null;
  const before = { id: dotStyle.id, aside: !!own && dotStyle.notThemes.has(look.id) };
  const states = [['running', 'Idle'], ['working', 'Working'], ['attention', 'Waiting for you'], ['asking', 'Needs your answer'], ['exited', 'Not running']];
  const cards = (own ? [own, ...DOT_STYLES] : DOT_STYLES).map((d) => h('button', { class: 'dot-style', 'data-dots': d.id, onclick: () => pick(d.id) },
    h('span', { class: 'dot-style-name' }, d.name),
    h('span', { class: 'dot-style-states' }, states.map(([cls, label]) => h('span', { class: 'dot-style-state' }, h('span', { class: 'dot ' + cls }), label))),
    h('span', { class: 'dot-style-about' }, d.about)));

  const aside = (on) => { if (on) dotStyle.notThemes.add(look.id); else dotStyle.notThemes.delete(look.id); };
  function pick(id) {
    if (id !== 'theme') dotStyle.id = id;
    if (own) aside(id !== 'theme');
    applyDotStyle();   // preview on the whole app
    for (const c of cards) c.classList.toggle('selected', c.dataset.dots === id);
  }
  const save = () => {
    store.set('dotStyle', dotStyle.id);
    store.set('dotStyleNotThemes', [...dotStyle.notThemes]);
  };
  let saved = false;
  openModal('Status dots', [
    h('div', { class: 'dot-style-grid' }, cards),
    h('div', { class: 'field help' }, `With ${IS_MAC ? 'Reduce motion turned on in macOS' : IS_LINUX ? 'your desktop’s animations turned off' : 'Windows’ animation effects turned off'}, the dots stand still and their shapes tell the states apart.`),
  ], [
    h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('button', { class: 'btn primary', onclick: () => { saved = true; save(); closeModal(); } }, 'OK'),
  ]);
  $('#modalHost .modal').classList.add('wide');
  // Cancel, Esc or a click outside: put back the style from before.
  onModalClose = () => { if (!saved) { dotStyle.id = before.id; if (own) aside(before.aside); applyDotStyle(); } };
  pick(shownDotStyle(look));
}

/**
 * Accent colour: Windows' (following Settings), the original purple, a swatch or a custom colour. Each click previews
 * on the whole app; Cancel puts back what was there.
 */
function showAccentDialog() {
  const before = accent.choice;
  const windowsColour = accent.palette?.[3];
  const custom = h('input', { type: 'color', class: 'swatch-custom-input', tabindex: '-1' });
  const customBtn = h('button', { class: 'swatch swatch-custom', title: 'Custom colour…', onclick: () => custom.click() }, '…');
  const windowsBtn = h('button', {
    class: 'swatch-auto', disabled: !windowsColour,
    title: windowsColour ? `Follow the accent colour in ${OS_SETTINGS}, and change with it` : `${OS_NAME} didn't report an accent colour`,
    onclick: () => pick('windows'),
  }, windowsColour ? h('span', { class: 'accent-dot', style: `background:${windowsColour}` }) : null, `${OS_NAME} accent`);
  const purpleBtn = h('button', { class: 'swatch-auto', title: "The app's own colour", onclick: () => pick('purple') },
    h('span', { class: 'accent-dot', style: 'background:#7160e8' }), 'Original purple');
  const swatches = PROJECT_COLORS.map((c) => h('button', { class: 'swatch', style: `--swatch:${c}`, title: c, onclick: () => pick(c) }));
  // The theme's own suggestions, by name, first.
  const theirs = suggestedAccents().map((a) => h('button', { class: 'swatch-auto', title: a.color, 'data-colour': a.color, onclick: () => pick(a.color) },
    h('span', { class: 'accent-dot', style: cssColor(a.color) && `background:${a.color}` }), a.name));
  const note = h('div', { class: 'field help' });
  custom.addEventListener('input', () => pick(custom.value));

  function pick(c) {
    accent.choice = c;
    accentChanged();   // preview on the whole app
    windowsBtn.classList.toggle('selected', c === 'windows' && !!windowsColour);
    purpleBtn.classList.toggle('selected', c === 'purple' || (c === 'windows' && !windowsColour));   // nothing to follow: the purple is what shows
    for (const sw of swatches) sw.classList.toggle('selected', sw.title === c);
    for (const b of theirs) b.classList.toggle('selected', b.dataset.colour === String(c).toLowerCase());
    const isCustom = /^#/.test(c) && !PROJECT_COLORS.includes(c) && !theirs.some((b) => b.dataset.colour === c.toLowerCase());
    customBtn.classList.toggle('selected', isCustom);
    customBtn.style.setProperty('--swatch', isCustom ? c : 'transparent');
    if (/^#/.test(c)) custom.value = c;
    note.textContent = c === 'windows' && windowsColour
      ? `Changes when you change the accent colour in ${OS_SETTINGS}.`
      : 'Very light or dark colours are shaded where needed, so text on them stays readable in both themes.';
  }
  let saved = false;
  openModal('Accent colour', [
    ...(theirs.length ? [h('div', { class: 'field help' }, `Suggested by ${currentTheme().name}`), h('div', { class: 'swatch-row' }, theirs)] : []),
    h('div', { class: 'swatch-row' }, windowsColour || OS_NAME === 'Windows' ? windowsBtn : null, purpleBtn),   // macOS and Linux don't say theirs
    h('div', { class: 'swatch-row' }, swatches, customBtn, custom),
    note,
  ], [
    h('button', { class: 'btn', onclick: closeModal }, 'Cancel'),
    h('button', { class: 'btn primary', onclick: () => { saved = true; store.set('accentColour', accent.choice); closeModal(); } }, 'OK'),
  ]);
  // Cancel, Esc or a click outside: put back the colour from before.
  onModalClose = () => { if (!saved) { accent.choice = before; accentChanged(); } };
  pick(before);
}

$('#btnUpdate').addEventListener('click', showUpdateDialog);
$('#btnTheme').innerHTML = icon('theme');
buildFind();
// The plugins folder is read again each time, so a plugin added since is on the menu.
$('#btnTheme').addEventListener('click', async (e) => { const r = e.currentTarget.getBoundingClientRect(); await Promise.all([loadPlugins(), loadThemes()]); themeMenu(r.right - 260, r.bottom + 2); });
request('app.version').then((v) => {
  updates.current ??= v;
  $('#appVersion').replaceChildren(`v${v}`, iconEl('chevD'));   // the chevron says it opens a menu
}).catch(() => {});
$('#appVersion').addEventListener('click', (e) => { const r = e.currentTarget.getBoundingClientRect(); versionMenu(r.right - 260, r.bottom + 2); });
// Soon after start (not during it), then every 15 minutes; never when turned off.
setTimeout(() => { if (updates.auto) checkForUpdates(); }, 15_000);
setInterval(() => { if (updates.auto) checkForUpdates(); }, UPDATE_EVERY_MS);
setTimeout(checkNotices, 5_000);
setInterval(checkNotices, NOTICES_EVERY_MS);
setTimeout(loadCount, 3_000);   // the question about the count, if it hasn't been answered, before the first tip

// ------------------------------------------------------------------ scrolling tab rows

/**
 * Gives a horizontally overflowing row ◀ ▶ buttons (shown only when there is more to see in that direction) and lets
 * the mouse wheel scroll it sideways. The row is wrapped in place; its own contents can be re-rendered freely.
 */
function makeScrollable(row, extraClass = '') {
  const wrap = h('div', { class: 'tab-scroller ' + extraClass });
  const left = h('button', { class: 'scroll-btn', title: 'Scroll left', tabindex: '-1', onclick: () => step(-1) }, iconEl('chevL'));
  const right = h('button', { class: 'scroll-btn', title: 'Scroll right', tabindex: '-1', onclick: () => step(1) }, iconEl('chevR'));
  row.replaceWith(wrap);
  wrap.append(left, row, right);

  function step(direction) {
    row.scrollBy({ left: direction * Math.max(80, row.clientWidth * 0.8), behavior: 'smooth' });
  }
  function update() {
    const max = row.scrollWidth - row.clientWidth;
    left.hidden = row.scrollLeft <= 1;
    right.hidden = row.scrollLeft >= max - 1;
  }
  // A vertical wheel scrolls the row sideways; a horizontal one (touchpad) already does.
  row.addEventListener('wheel', (e) => {
    if (row.scrollWidth <= row.clientWidth || Math.abs(e.deltaX) > Math.abs(e.deltaY)) return;
    e.preventDefault();
    row.scrollLeft += e.deltaY;
  }, { passive: false });
  row.addEventListener('scroll', update, { passive: true });
  new ResizeObserver(update).observe(row);
  new MutationObserver(() => requestAnimationFrame(update)).observe(row, { childList: true, subtree: true });
  update();
}

/**
 * Drag-to-reorder for a tab row. Items matching `item` carry `data-id`; `canDrag(id)` vetoes pinned ones. While
 * dragging, the item under the pointer shows which side the drop lands on, and the row scrolls near its edges.
 * `onDrop(draggedId, targetId, before)` is told where to put it. Listeners sit on the row itself, so its contents can
 * be re-rendered freely. With `outside`, a tab can also be dragged out below the row: `outside.over(id, x, y)` shows
 * where it would land and returns that place (or null), `outside.over(null)` hides it, and `outside.drop(id, place)`
 * puts it there. `fixed(id)` items stay where they are: only dragged out, and never a place to drop beside. `axis: 'y'`
 * is for a list down the page (the bar down the left) rather than a row across it. With `into`, an item can also be
 * dropped onto something anywhere on the page, in this row or not: `into.at(id, x, y)` gives the element under the
 * pointer it would go into, or null, and `into.drop(id, el)` puts it there. An element `into.where(id, el)` says is
 * where the item already is isn't marked, and dropping there does nothing (rather than a move beside the nearest item).
 *
 * Built on pointer events rather than HTML5 drag and drop: in WebView2 an HTML5 drag runs through the operating
 * system's drag loop, which AllowExternalDrop = false (set so dropped files can't navigate the page) also blocks.
 */
function enableTabDrag(row, { item, canDrag = () => true, onDrop, outside = null, into = null, fixed = () => false, axis = 'x' }) {
  const THRESHOLD = 8;   // pixels the pointer must move before a press becomes a drag (a hurried click can move ~5)
  let press = null;      // { id, el, x, y, pointerId } from pointerdown until pointerup
  let dragging = false;
  let place = null;      // where outside.over says a drop below the row lands
  let onto = null;       // the element into.at says a drop goes into
  const down = axis === 'y';
  const along = (e) => (down ? e.clientY : e.clientX);                         // the pointer's place along the row
  const span = (r) => (down ? [r.top, r.bottom] : [r.left, r.right]);         // a box's extent along it

  const clear = () => row.querySelectorAll('.drop-before, .drop-after').forEach((el) => el.classList.remove('drop-before', 'drop-after'));
  const clearOnto = () => { onto?.classList.remove('drop-into'); onto = null; };

  /** The item nearest the pointer (other than the dragged one), and which side of it the drop lands on. */
  const targetAt = (at) => {
    if (fixed(press.id)) return null;
    let best = null;
    for (const el of row.querySelectorAll(item)) {
      if (el.dataset.id === press.id || fixed(el.dataset.id)) continue;
      const [lo, hi] = span(el.getBoundingClientRect());
      const d = at < lo ? lo - at : at > hi ? at - hi : 0;
      if (!best || d < best.d) best = { el, before: at < (lo + hi) / 2, d };
    }
    return best;
  };

  const finish = () => {
    clear();
    clearOnto();
    if (place != null) outside.over(null);
    place = null;
    press?.el.classList.remove('dragging');
    document.body.classList.remove('tab-dragging');
    press = null;
    dragging = false;
  };

  row.addEventListener('pointerdown', (e) => {
    if (dragging) finish();   // a drag whose release never arrived must not swallow this new press
    press = null;
    if (e.button !== 0) return;
    const el = e.target.closest(item);
    if (!el || !row.contains(el) || !canDrag(el.dataset.id) || e.target.closest('.tab-close, .icon-btn')) return;
    press = { id: el.dataset.id, el, x: e.clientX, y: e.clientY, pointerId: e.pointerId };
  });

  row.addEventListener('pointermove', (e) => {
    if (!press || e.pointerId !== press.pointerId) return;
    // Only a held button drags. If its release was missed (let go outside the window, say), forget the press rather
    // than letting plain mouse movement start a drag that eats the next click.
    if ((e.buttons & 1) === 0) { if (dragging) finish(); else press = null; return; }
    if (!dragging) {
      // Along the row only, unless a tab can be dragged out of it or onto something elsewhere: then any way counts (the row
      // loses the pointer once it's out, so a drag must start before then).
      const moved = outside || into ? Math.hypot(e.clientX - press.x, e.clientY - press.y) : Math.abs(along(e) - (down ? press.y : press.x));
      if (moved < THRESHOLD) return;
      dragging = true;
      row.setPointerCapture(e.pointerId);   // keep receiving moves even when the pointer leaves the row
      press.el.classList.add('dragging');
      document.body.classList.add('tab-dragging');
    }
    const r = row.getBoundingClientRect();
    if (into) {
      const el = into.at(press.id, e.clientX, e.clientY);
      if (el !== onto) { clearOnto(); onto = el; if (onto && !into.where(press.id, onto)) onto.classList.add('drop-into'); }
      if (onto) { clear(); return; }
    }
    if (outside) {
      place = e.clientY > r.bottom + 6 ? outside.over(press.id, e.clientX, e.clientY) : (place != null && outside.over(null), null);
      if (place != null) { clear(); return; }
    }
    const [lo, hi] = span(r);
    const scroll = down ? 'scrollTop' : 'scrollLeft';
    if (along(e) < lo + 30) row[scroll] -= 12;
    else if (along(e) > hi - 30) row[scroll] += 12;
    const t = targetAt(along(e));
    clear();
    if (t) t.el.classList.add(t.before ? 'drop-before' : 'drop-after');
  });

  row.addEventListener('pointerup', (e) => {
    if (!press || e.pointerId !== press.pointerId) return;
    if (!dragging) { press = null; return; }   // just a click: let it through
    // Let go back over the tab it started on: nothing would move, so treat it as the click it probably was.
    const own = press.el.getBoundingClientRect();
    if (e.clientX >= own.left && e.clientX <= own.right && e.clientY >= own.top && e.clientY <= own.bottom) {
      // The row captured the pointer, so the browser aims this click at the row, not the tab: click what's under the
      // pointer ourselves (the tab label, a project's checkbox or name…).
      const under = document.elementFromPoint(e.clientX, e.clientY);
      finish();
      if (under && row.contains(under)) under.click();
      return;
    }
    const t = targetAt(along(e));
    const id = press.id;
    const out = place, dest = onto;
    finish();
    // The click that follows this pointerup would also switch tabs; swallow it.
    const swallow = (c) => { c.stopPropagation(); c.preventDefault(); };
    window.addEventListener('click', swallow, { capture: true, once: true });
    setTimeout(() => window.removeEventListener('click', swallow, { capture: true }), 0);
    if (dest) { if (!into.where(id, dest)) into.drop(id, dest); }
    else if (out != null) outside.drop(id, out);
    else if (t) onDrop(id, t.el.dataset.id, t.before);
  });

  row.addEventListener('pointercancel', finish);
  row.addEventListener('lostpointercapture', () => { if (dragging) finish(); });
  window.addEventListener('blur', () => { if (press) finish(); });   // switching windows mid-press loses its release
  // Escape cancels a drag in progress (capture phase, before the terminal or other shortcuts see it).
  window.addEventListener('keydown', (e) => {
    if (dragging && e.key === 'Escape') { e.stopPropagation(); e.preventDefault(); finish(); }
  }, true);
  // Images and links inside a tab must not start the browser's own drag instead.
  row.addEventListener('dragstart', (e) => e.preventDefault());
}

/** Scrolls a row so its active tab is fully visible (it may sit behind a scroll button otherwise). */
function revealActive(row, selector) {
  const go = () => row.querySelector(selector)?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  go();
  // Scrolling can make a ◀ ▶ button appear, which narrows the row and covers part of the tab again: repeat once the
  // buttons have settled.
  requestAnimationFrame(() => requestAnimationFrame(go));
}

// ------------------------------------------------------------------ plugins

/**
 * Plugins: web pages of their own (see PluginCatalog), opened from the palette menu, each in a document tab or, with
 * "placement": "panel" in its plugin.json, a tab in the side panel. A plugin runs in a sandboxed frame on its own origin
 * (https://<id>.plugin.local/), so it can't reach the app, its files or terminals, or another plugin, and sees sessions only if
 * you allowed it (see pluginRequest).
 *
 * Messages, each { type: 'llamatree:<name>', … }. To a plugin: theme { theme: 'light' | 'dark', id, name, colors,
 * font, glow } (the theme file on, if one is, and the page's colours by name so the plugin can match them; also ?theme=
 * and ?look= on its address) whenever it changes, and command { command, context } when one of its menu items (or its title bar
 * button, see renderPluginButtons) is picked, context
 * saying what was clicked (see pluginMenuItems): a name and folder to go on, not a way into the session. From a plugin, about
 * its own tab and nothing else: badge { count } or { dot: true } ({ count: 0 } clears it), title { title } (null puts
 * its name back), and open { placement, state } to be moved to a document tab or the side panel for now (see
 * movePlugin; its page starts again there and gets state { placement, state } back); and request, for what its
 * "access" lets it see (see pluginRequest). Anything else it sends is ignored.
 */
const plugins = { list: [], problems: [], folder: null, loaded: false };
const pluginById = (id) => plugins.list.find((p) => p.id === id);
const pluginKey = (id) => 'plugin|' + id;   // its document tab
const isPluginTab = (t) => t?.kind === 'plugin';
// Its side panel tab (function declarations: the dock's saved layout is read before this part of the script runs).
function isPluginDockTab(t) { return t.startsWith('plugin:'); }
function pluginOfTab(t) { return t.slice('plugin:'.length); }

/** Each plugin with a page up: id → { frame, ready, queue (messages for when it has loaded), badge, title }. */
const pluginFrames = new Map();
// A plugin can ask to be moved to the other placement for a while (an "open wide" button in a side panel plugin, say):
// where each is now when not where its plugin.json says, and the state it sent along to get back once its page is up.
const pluginPlaces = new Map();
const pluginHandover = new Map();
const pluginPlacement = (p) => pluginPlaces.get(p.id) ?? p.placement;

/** Reads the plugins folder again (a plugin added since shows up without restarting). */
async function loadPlugins() {
  try {
    const r = await request('plugins.list');
    Object.assign(plugins, { list: r.plugins, problems: r.problems, folder: r.folder, loaded: true });
    renderPluginButtons();
    seatPanelPlugins();
    pluginsReplacing.clear();
    runBackgroundPlugins();
  }
  catch (e) { console.error('The plugins could not be read', e); }
}

/**
 * A plugin whose plugin.json says "background": true runs from when the app has read the plugins, out of sight, so it
 * can answer messages sessions send it while its tab isn't open. Opening it moves its page into its tab (where it loads
 * afresh); closing the tab puts it back here.
 */
// Plugins being updated or removed (closePluginEverywhere): they don't start again here until the plugins are read again.
const pluginsReplacing = new Set();

function runBackgroundPlugins() {
  let holder = $('#pluginBackground');
  if (!holder) {
    holder = h('div', { id: 'pluginBackground', hidden: true, 'aria-hidden': 'true' });
    document.body.append(holder);
  }
  // One that's gone, or no longer asks to run in the background, stops.
  for (const [id, f] of [...pluginFrames]) if (f.frame.parentNode === holder && !pluginById(id)?.background) closePluginFrame(id);
  for (const p of plugins.list) {
    if (!p.background || pluginFrames.has(p.id) || pluginsReplacing.has(p.id)) continue;
    const f = pluginFrame(p);
    f.ready = false;
    holder.append(f.frame);
  }
}

// A side panel plugin takes a tab in the side panel on its own, so it's there without being opened first; one you
// closed stays away until you open it again (kept per person).
const closedPanelPlugins = new Set(store.get('panelPluginsClosed', []));
const rememberClosedPanelPlugins = () => store.set('panelPluginsClosed', [...closedPanelPlugins]);
function seatPanelPlugins() {
  let seated = false;
  for (const p of plugins.list) {
    const t = 'plugin:' + p.id;
    if (pluginPlacement(p) !== 'panel' || closedPanelPlugins.has(p.id) || groupOfTab(t) || !dock.groups.length) continue;
    dock.groups[dock.groups.length - 1].tabs.push(t);
    seated = true;
  }
  if (seated) { saveDock(); renderGit(); }
}

/** Opens a plugin where it shows; a command from one of its menu items reaches it once its page has loaded. */
function openPlugin(id, command = null, context = null) {
  const p = pluginById(id);
  if (!p) return;
  if (command != null) sendToPlugin(p, { type: 'llamatree:command', command, context });
  if (pluginPlacement(p) === 'panel') {
    const t = 'plugin:' + id;
    if (closedPanelPlugins.delete(id)) rememberClosedPanelPlugins();   // opened again: it seats itself from now on
    if (!groupOfTab(t)) dock.groups[dock.groups.length - 1].tabs.push(t);
    if (!state.gitVisible) { state.gitVisible = true; store.set('gitVisible', true); applyGitVisibility(); }
    activateTab(groupOfTab(t), t);
    return;
  }
  const key = pluginKey(id);
  if (!docs.tabs.some((t) => t.key === key)) docs.tabs.push({ key, kind: 'plugin', pluginId: id, preview: false });
  activateDoc(key);
}

const pluginSessionContext = (s) => ({ sessionId: s.id, session: s.name, directory: s.directory, project: groupOf(s) === UNKNOWN ? null : projectName(groupOf(s)) });

/**
 * The items plugins add to a menu ('project', 'session' or 'sessionTab'), under a Plugins heading. Picking one opens the
 * plugin and sends it the item's command with what was clicked: { menu, project } for a project (its name; null for
 * sessions with no project), and { menu, sessionId, session, directory, project } for a session (its id, name, working
 * folder and project's name). That's all a plugin learns: the id names the session, it doesn't open a way into it.
 *
 * Only a plugin that may see what was clicked has items there: one that asks for access you haven't refused (see
 * pluginMenuSight). Until you've answered, its items are there but say only which menu they're on, so choosing one can
 * bring up the question without the plugin learning the session first. `scopeKey` is a project's key (see scopeKeyOf).
 */
function pluginMenuItems(where, context, scopeKey = null) {
  const s = context.sessionId ? state.byId.get(context.sessionId) : null;
  const items = plugins.list.flatMap((p) => {
    const sight = pluginMenuSight(p, s, scopeKey);
    if (sight === 'none') return [];
    const sent = sight === 'sees' ? { menu: where, ...context } : { menu: where };
    return p.menu.filter((m) => m.where.includes(where))
      .map((m) => ({ icon: pluginIcon(p.id), label: m.label, kbd: p.title, action: () => openPlugin(p.id, m.command, sent) }));
  });
  return items.length ? ['-', { header: 'Plugins' }, ...items] : [];
}

/**
 * Whether plugin `p` may see session `s` (or the project `scopeKey`), for its menu items and title bar button: 'sees'
 * when you've allowed it access and the session is in its projects and not hidden from it; 'asks' while you haven't
 * answered; 'none' when it asks for no access, you refused all it asks for, or the session or project is kept from it.
 */
function pluginMenuSight(p, s, scopeKey = null) {
  if (!p.access.length || p.access.every((k) => pluginAccessState(p.id, k) === 'deny')) return 'none';
  if (!p.access.some((k) => pluginAccessState(p.id, k) === 'allow')) return 'asks';
  if (s) return pluginSeesSession(p.id, s.id) ? 'sees' : 'none';
  return scopeKey && pluginScope[p.id] && !pluginScope[p.id].projects.includes(scopeKey) ? 'none' : 'sees';
}

/**
 * The plugin's frame, made on first use and kept until its tab closes, so switching tabs doesn't reload it. (Moving it
 * to another place in the page does: dragging its side panel tab to another group starts it again.)
 *
 * Only the plugin's own page speaks for it. The frame can navigate itself (a link followed, say), and the page it lands
 * on would otherwise get the plugin's messages and grants: the app page's frame-src keeps the frame on plugin addresses
 * (see index.html and LocalSite), and this keeps it on the page it was opened at. A page we load into the frame is
 * trusted from its load on (what it sends before then is held until that load, see pluginMessage). A later load in
 * the same window that we didn't start is a page the frame went to by itself: what it sent is dropped, nothing more is
 * sent to it, and the plugin's page is put back, starting again. (A frame put back into the page, moved to another
 * group, gets a new window, which loads the plugin's page afresh.) A plugin is one page: following a link to another
 * of its own pages also brings it back to its page.
 */
function pluginFrame(p) {
  let f = pluginFrames.get(p.id);
  if (f) return f;
  const url = new URL(p.url);
  url.searchParams.set('theme', isLight() ? 'light' : 'dark');
  if (themeLook()?.id) url.searchParams.set('look', themeLook().id);
  url.searchParams.set('placement', pluginPlacement(p));
  // No allow-same-origin: the page gets an opaque origin, so it can't reach this page, and has no storage to share.
  const frame = h('iframe', { class: 'plugin-frame', sandbox: 'allow-scripts allow-forms allow-modals', referrerpolicy: 'no-referrer', title: p.title, src: url.href });
  // window: the frame's window when its page last loaded; opened: a load of its page is on its way (we started it);
  // page: counts the page's loads, so an answer for a page that has gone isn't given to the next; early: what it sent
  // before its load; strikes: times in a row it left its page straight after loading.
  f = { frame, url: url.href, ready: false, queue: [], badge: null, title: null,
    window: null, opened: true, page: 0, early: [], loadedAt: 0, strikes: 0, stopped: false };
  const entry = f;
  frame.addEventListener('load', () => {
    if (entry.stopped) return;
    const w = frame.contentWindow;
    if (!entry.opened && w === entry.window) { pluginLeftPage(p, entry); return; }
    entry.opened = false;
    entry.window = w;
    entry.page++;
    entry.loadedAt = performance.now();
    entry.ready = true;
    postPluginTheme(frame);
    if (pluginHandover.has(p.id)) {   // it was just moved: the state it sent along, back to it
      const state = pluginHandover.get(p.id);
      pluginHandover.delete(p.id);
      postToPlugin(frame, { type: 'llamatree:state', placement: pluginPlacement(p), state });
    }
    for (const m of entry.queue.splice(0)) postToPlugin(frame, m);
    for (const data of entry.early.splice(0)) if (pluginFrames.get(p.id) === entry && entry.ready) pluginMessage(p.id, entry, data);
  });
  pluginFrames.set(p.id, f);
  return f;
}

/** Starts the plugin's page again in its frame (a load we started, so the page is trusted once it has loaded). */
function restartPlugin(f) {
  f.ready = false;
  f.stopped = false;
  f.opened = true;
  f.early.length = 0;
  f.frame.src = f.url;
}

/**
 * The plugin's frame loaded a page we didn't open: it went somewhere by itself. What it sent is dropped and its page
 * put back. One that keeps leaving its page as soon as it's back is stopped until its tab is opened again.
 */
function pluginLeftPage(p, f) {
  f.ready = false;
  f.early.length = 0;
  f.strikes = performance.now() - f.loadedAt < 3000 ? f.strikes + 1 : 1;
  if (f.strikes > 3) {
    f.stopped = true;
    f.frame.src = 'about:blank';
    toast(`${p.title} kept leaving its page, so it has been stopped. Close its tab and open it again to start it again.`, true);
    return;
  }
  restartPlugin(f);
}

function sendToPlugin(p, message) {
  const f = pluginFrame(p);
  if (f.ready) postToPlugin(f.frame, message);
  else f.queue.push(message);
}

// Plugins written before the rename listen for 'claude-terminals:<name>': each message also goes under that
// name, and what they send under it is taken as 'llamatree:<name>'.
const OLD_PLUGIN_PREFIX = 'claude-terminals:';
// To '*': the frame is sandboxed without allow-same-origin, so its page's origin is opaque ("null"), which postMessage
// can't name. What makes it the plugin's page is that it's only sent once that page has loaded (see pluginFrame).
function postToPlugin(frame, message) {
  const w = frame.contentWindow;
  if (!w) return;
  w.postMessage(message, '*');
  if (message.type?.startsWith('llamatree:')) w.postMessage({ ...message, type: OLD_PLUGIN_PREFIX + message.type.slice('llamatree:'.length) }, '*');
}

/** Tells a plugin the theme: light or dark, and which theme file is on (its id and name), if one is, so it can dress to match. */
// The page's colours a plugin is told, by their names in app.css, so it can paint itself to match whatever theme is on.
const PLUGIN_THEME_COLORS = ['chrome', 'chrome-2', 'panel', 'panel-2', 'hover', 'hover-strong', 'border', 'border-soft', 'border-strong',
  'text', 'text-dim', 'text-faint', 'text-strong', 'accent', 'accent-strong', 'focus', 'select', 'terminal-bg', 'code-bg', 'code-fg',
  'ok', 'working', 'attention', 'asking', 'danger', 'link'];
const postPluginTheme = (frame) => {
  const look = themeLook();
  const css = getComputedStyle(document.documentElement);
  const colors = Object.fromEntries(PLUGIN_THEME_COLORS.map((n) => [n, css.getPropertyValue('--' + n).trim()]).filter(([, v]) => v));
  postToPlugin(frame, { type: 'llamatree:theme', theme: isLight() ? 'light' : 'dark', id: look?.id ?? null, name: look?.name ?? null,
    colors, font: look?.font ?? null, glow: !!look?.glow });
};

/** Its page goes when its tab closes; so do the caption and badge it set, which start afresh next time, and it goes back to where its plugin.json puts it. */
function closePluginFrame(id) {
  pluginFrames.get(id)?.frame.remove();
  pluginFrames.delete(id);
  pluginPlaces.delete(id);
  if (pluginById(id)?.background && !pluginsReplacing.has(id)) setTimeout(runBackgroundPlugins);   // a background plugin carries on out of sight
}

/**
 * Moves a plugin's page to the other placement, the document area ('tab') or the side panel ('panel'), at its own
 * request: its page starts again there and gets back the state it sent along (the state message), and it returns to
 * its plugin.json placement when that tab closes.
 */
function movePlugin(id, placement, state) {
  const p = pluginById(id);
  if (!p) return;
  if ((placement !== 'tab' && placement !== 'panel') || placement === pluginPlacement(p)) { openPlugin(id); return; }
  let handover = null;
  try { const s = JSON.stringify(state ?? null); if (s.length <= 1_000_000) handover = JSON.parse(s); } catch { handover = null; }
  if (docs.tabs.some((t) => t.key === pluginKey(id))) closeDoc(pluginKey(id));
  if (groupOfTab('plugin:' + id)) closeDockPlugin('plugin:' + id, false);   // moved, not closed: it comes back to the panel when the tab closes
  pluginPlaces.set(id, placement);
  pluginHandover.set(id, handover);
  openPlugin(id);
}

/** The plugin's tab caption: what it set, or its title. */
const pluginCaption = (id) => pluginFrames.get(id)?.title ?? pluginById(id)?.title ?? id;
/** A plugin's icon: the image its plugin.json names (or its title bar button's), else the app's plugin icon. */
const pluginIcon = (id) => { const src = pluginById(id)?.icon; return src ? h('img', { class: 'ic plugin-ic', src, alt: '', draggable: 'false' }) : iconEl('plug'); };

/** The count or dot it put on its tab, if any. */
function pluginBadge(id, cls = 'tw-badge') {
  const b = pluginFrames.get(id)?.badge;
  if (!b) return null;
  return b.dot ? h('span', { class: 'tw-dot', 'aria-label': 'something new' }) : h('span', { class: cls }, b.count > 99 ? '99+' : String(b.count));
}

function showPlugin(tab) {
  const p = pluginById(tab.pluginId);
  if (!p) { toast(`The plugin "${tab.pluginId}" isn't in the plugins folder any more.`, true); closeDoc(tab.key); return; }
  const host = $('#pluginDoc');
  const pf = pluginFrame(p), { frame } = pf;
  if (frame.parentNode !== host) { pf.ready = false; host.append(frame); }   // put in the page, it loads its page afresh
  for (const f of host.children) f.hidden = f !== frame;
  frame.focus();
}

/** A side panel plugin, open in its group. */
function showDockPlugin(g, t) {
  const pf = pluginFrame(pluginById(pluginOfTab(t))), { frame } = pf;
  if (frame.parentNode !== g.frames) { pf.ready = false; g.frames.append(frame); }
  for (const f of g.frames.children) f.hidden = f !== frame;
}

/** Closes a side panel plugin's tab; closed by you (`byYou`), it stays out of the panel until you open it again. */
function closeDockPlugin(t, byYou = true) {
  const g = groupOfTab(t);
  if (!g) return;
  g.tabs.splice(g.tabs.indexOf(t), 1);
  if (!g.tabs.length) removeGroup(g);
  closePluginFrame(pluginOfTab(t));
  if (byYou) { closedPanelPlugins.add(pluginOfTab(t)); rememberClosedPanelPlugins(); }
  saveDock();
  renderGit();
}

/** Redraws a plugin's tab, wherever it is, and its title bar button, after it changed its caption or badge. */
function renderPluginTab(id) {
  if (pluginById(id)?.toolbar) renderPluginButtons();
  if (docs.tabs.some((t) => t.key === pluginKey(id))) renderDocTabs();
  const g = groupOfTab('plugin:' + id);
  if (g && state.gitVisible && !g.el?.hidden) renderDockTabs(g, groupTabs(g), shownActive(g));
}

// ---- title bar buttons

/** Plugins whose title bar button you hid (right-click it › Hide this button); the palette menu brings it back. */
const hiddenPluginButtons = new Set(store.get('hiddenPluginButtons', []));

function setPluginButton(id, shown) {
  if (shown) hiddenPluginButtons.delete(id); else hiddenPluginButtons.add(id);
  store.set('hiddenPluginButtons', [...hiddenPluginButtons]);
  renderPluginButtons();
}

/**
 * Each plugin's button, after New Session and Git Changes, set apart. Only an icon, its tooltip starting with the
 * plugin's name, so it can't pass for one of the app's own (such as Update). Clicking it opens the plugin and sends its
 * command, if it has one, with the open session as context ({ menu: 'toolbar', sessionId, session, directory, project },
 * or just { menu: 'toolbar' } with none open, or one it may not see: see pluginMenuSight). It shows the plugin's badge
 * too, while the plugin is open.
 */
function renderPluginButtons() {
  fill($('#pluginButtons'), plugins.list.filter((p) => p.toolbar && !hiddenPluginButtons.has(p.id)).map((p) => {
    const tip = `${p.title} (plugin)${p.toolbar.tooltip ? ': ' + p.toolbar.tooltip : ''}`;
    return h('button', {
      class: 'tb-btn plugin-btn', title: tip, 'aria-label': tip,
      onclick: () => {
        const s = state.byId.get(state.expandedId);
        openPlugin(p.id, p.toolbar.command, { menu: 'toolbar', ...(s && pluginMenuSight(p, s) === 'sees' ? pluginSessionContext(s) : {}) });
      },
      oncontextmenu: (e) => { e.preventDefault(); showMenu(e.clientX, e.clientY, [{ header: p.title }, { label: 'Hide this button', action: () => setPluginButton(p.id, false) }]); },
    }, h('img', { src: p.toolbar.icon, alt: '', draggable: 'false' }), pluginBadge(p.id, 'plugin-btn-count'));
  }));
}

// ---- access: what a plugin can see beyond its own page

/**
 * Each kind of access a plugin can ask for (PluginCatalog.AccessKinds): what the dialog says it would let the plugin do,
 * and how the Permissions view names and explains it. A request names the kind it needs in pluginRequest's NEEDS.
 */
const PLUGIN_ACCESS = {
  sessions: {
    verb: 'see your sessions', title: 'See your sessions',
    about: 'Their names, projects and folders, whether each is working or waiting, what Claude did in each, and how many files their folders hold. Read only. Only the projects you choose, and you can hide single sessions from it too.',
    dialog: (p) => [
      h('p', {}, `${p.title} is a plugin, from ${plugins.folder}\\${p.id}. It asks to see:`),
      h('ul', {},
        h('li', {}, 'your sessions: their names, projects and folders, and whether each is working or waiting for you;'),
        h('li', {}, 'what Claude did in each: your prompts, the files it read and edited, the commands it ran, the questions it asked and the tokens each reply used;'),
        h('li', {}, 'how many files each top-level folder of their repositories holds.')),
      h('p', {}, 'It can’t type into a session or change a file. But like any web page it could send what it sees to a website, so allow only a plugin you trust. You can change your answer any time in Permissions, on the palette menu.'),
    ],
  },
  message: {
    verb: 'message your sessions', title: 'Message your sessions',
    about: 'Send messages to the agent sessions in the projects you choose, and read their answers' +
      ' (and, if it takes messages, ones they send it first). Its messages reach an agent as from a plugin, not from you.',
    dialog: (p) => [
      h('p', {}, `${p.title} is a plugin, from ${plugins.folder}\\${p.id}. It asks to message your sessions:`),
      h('ul', {},
        h('li', {}, 'it can send a message to an agent session in a project you choose here, which that agent reads as a message from a plugin, not as your prompt, and may act on;'),
        h('li', {}, 'it reads the answers they send back' + (p.inbox ? ', and messages they send it first (it takes messages);' : ';')),
        h('li', {}, 'every message is in Permissions › Messages.')),
      h('p', {}, 'A message can ask an agent to do things, so allow only a plugin you trust. You can change your answer any time in Permissions, on the palette menu.'),
    ],
  },
  ask: {
    verb: 'ask Claude about your sessions', title: 'Ask Claude about your sessions',
    about: 'Put questions about the sessions it sees to Claude, run once each time with your own sign-in, over their conversations. Claude runs with no tools to read files, run commands or change anything with, and a file named in a question as @path isn’t read either. Without Claude Code installed, you’re asked each time before another agent answers. The plugin sees the answers. Needs “See your sessions” too.',
    dialog: (p) => [
      h('p', {}, `${p.title} is a plugin, from ${plugins.folder}\\${p.id}. It asks to put questions about your sessions to Claude:`),
      h('ul', {},
        h('li', {}, 'each question runs Claude Code once (Codex sessions too), headless, with your own sign-in, the way Suggest a commit message does, and counts against your usage;'),
        h('li', {}, 'the question goes with the sessions’ conversations: your prompts, what the agent answered and the tools it used;'),
        h('li', {}, 'Claude runs with no tools or MCP servers and saves no conversation, so it has nothing to read a file, run a command or change anything with;'),
        h('li', {}, 'Claude Code itself reads a file named as @path in what it’s asked, even with no tools. So LlamaTree sends every @ as ＠, which Claude Code doesn’t read, and the plugin can’t have a file read that way;'),
        h('li', {}, h('strong', {}, 'without Claude Code installed, you’re asked each time before another agent answers. '),
          'Codex can read any file you can (your SSH keys, say) even when run read-only, and the others may keep their tools, so a plugin could have it read a file and see what it read. Allowing this doesn’t let one answer without asking.')),
      h('p', {}, 'The plugin sees the answers. Allow only a plugin you trust. You can change your answer any time in Permissions, on the palette menu.'),
    ],
  },
};

/**
 * What you decided for each plugin, as the host keeps it (PluginGrants, in plugin-grants.json), by plugin id:
 * - pluginAccess / pluginDenied: the kinds you allowed and refused; a kind in neither is asked about the first time the
 *   plugin needs it, and only kinds its plugin.json's "access" names;
 * - pluginScope: the projects whose sessions it sees ({ projects: [project id, or NO_PROJECT] }); none there means every
 *   project, including ones you add later (what a plugin allowed before projects could be chosen keeps);
 * - pluginHidden: sessions you hid from it one by one, on top of that;
 * - pluginChanged: plugins whose plugin.json changed since you allowed them, so what you allowed is asked again.
 * A session it doesn't see is left out of its list, and asking about one is answered as if there were no such session.
 * Changes here go to the host, which sends back what it kept (plugins.grants); the Permissions view shows all of it.
 */
const NO_PROJECT = 'none';
const pluginAccess = {}, pluginDenied = {}, pluginScope = {}, pluginHidden = {};
const pluginChanged = new Set();
const pluginAsking = new Map();    // 'id|kind' → the answer, while you're being asked

/** The host's answers about plugins, in place of what was here. */
function applyGrants(grants) {
  for (const map of [pluginAccess, pluginDenied, pluginScope, pluginHidden]) for (const k of Object.keys(map)) delete map[k];
  pluginChanged.clear();
  for (const [id, g] of Object.entries(grants ?? {})) {
    if (g.allowed?.length) pluginAccess[id] = g.allowed;
    if (g.denied?.length) pluginDenied[id] = g.denied;
    if (g.projects) pluginScope[id] = { projects: g.projects };
    if (g.hidden?.length) pluginHidden[id] = g.hidden;
    if (g.changed) pluginChanged.add(id);
  }
  checkPluginSight();
  permissionsChanged();
}

/**
 * Read once at start, before any plugin is answered. Answers this page kept itself (before the host kept them) are
 * handed to the host the first time, and then forgotten here.
 */
const grantsReady = (async () => {
  const OLD = ['pluginAccess', 'pluginDenied', 'pluginScope', 'pluginHidden'];
  try {
    const m = await request('plugins.grants');
    const old = OLD.map((k) => store.get(k, null));
    if (old.some(Boolean)) {
      if (!Object.keys(m.grants ?? {}).length) {
        const [allowed, denied, scope, hidden] = old.map((x) => x ?? {});
        const ids = new Set([allowed, denied, scope, hidden].flatMap(Object.keys));
        await request('plugins.grants.import', { grants: Object.fromEntries([...ids].map((id) => [id,
          { allowed: allowed[id] ?? [], denied: denied[id] ?? [], projects: scope[id]?.projects ?? null, hidden: hidden[id] ?? [] }])) });
        Object.assign(m, await request('plugins.grants'));
      }
      for (const k of OLD) { try { localStorage.removeItem('ct.' + k); } catch { /* gone anyway */ } }
    }
    applyGrants(m.grants);
  } catch (e) { console.error('Your answers about plugins could not be read', e); }
})();

/** 'allow', 'deny' or 'ask' (not decided yet). By id, so a plugin no longer installed still has its answers. */
const pluginAccessState = (id, kind) => pluginAccess[id]?.includes(kind) ? 'allow' : pluginDenied[id]?.includes(kind) ? 'deny' : 'ask';
const pluginMayHave = (p, kind) => p.access.includes(kind) && pluginAccessState(p.id, kind) === 'allow';

/** Tells the host; what it kept comes back as plugins.grants. */
const sendGrant = (name, args) => request(name, args).catch((e) => toast(e.message, true));

/** Sets what plugin id may do with kind: 'allow', 'deny' or 'ask' (forget the answer, so it's asked again). */
function setPluginAccess(id, kind, to) {
  const was = pluginAccessState(id, kind);
  const put = (map, on) => {
    const kinds = new Set(map[id] ?? []);
    if (on) kinds.add(kind); else kinds.delete(kind);
    if (kinds.size) map[id] = [...kinds]; else delete map[id];
  };
  put(pluginAccess, to === 'allow');
  put(pluginDenied, to === 'deny');
  if (to === 'allow') pluginChanged.delete(id);
  sendGrant('plugins.grant', { id, kind, state: to });
  // Taken away: the page starts over, so it no longer holds what it was shown.
  const f = pluginFrames.get(id);
  if (was === 'allow' && to !== 'allow' && f) restartPlugin(f);
  checkPluginSight();
  permissionsChanged();
}

/** Forgets every answer about a plugin: one no longer installed, or one you reset (it asks again when it next needs to). */
function forgetPlugin(id) {
  const had = !!pluginAccess[id]?.length;
  for (const map of [pluginAccess, pluginDenied, pluginScope, pluginHidden]) delete map[id];
  pluginChanged.delete(id);
  sendGrant('plugins.forget', { id });
  // Taken away: the page starts over, so it no longer holds what it was shown.
  const f = pluginFrames.get(id);
  if (had && f) restartPlugin(f);
  checkPluginSight();
  permissionsChanged();
}

/** True if you've answered anything about a plugin: what it may do, its projects or the sessions hidden from it. */
const pluginAnswered = (id) => [pluginAccess, pluginDenied, pluginScope, pluginHidden].some((map) => map[id]);

function confirmResetPlugin(p) {
  confirmDialog(`Reset ${p.title}`,
    `Forget everything you answered for ${p.title}: what it may do, its projects, and the sessions hidden from it? It asks you again the next time it needs something.`,
    'Reset', false, () => forgetPlugin(p.id));
}

/** A session's own messaging rules (not All sessions' ones). */
const ownRelayRules = (s) => relay.rules.filter((r) => r.from === s.id);

function confirmResetSession(s) {
  const rules = ownRelayRules(s);
  confirmDialog(`Reset ${s.name}`,
    `Clear ${s.name}’s ${rules.length} messaging rule${rules.length === 1 ? '' : 's'}? It then follows All sessions’ rules, and you’re asked when those don’t say. Plugins it’s hidden from stay as they are.`,
    'Reset', false, () => { for (const r of rules) setRelayRule(r.from, r.to, 'ask'); });
}

/** The project key a session counts under for a plugin's projects: its project's id, or NO_PROJECT. */
const scopeKeyOf = (s) => (groupOf(s) === UNKNOWN ? NO_PROJECT : s.project);
const pluginInScope = (id, s) => !pluginScope[id] || pluginScope[id].projects.includes(scopeKeyOf(s));
const pluginSeesSession = (id, sessionId) => {
  const s = state.byId.get(sessionId);
  return !!s && pluginInScope(id, s) && !pluginHidden[id]?.includes(sessionId);
};

/** The sessions each plugin sees as last checked, to tell when one it saw no longer is (see checkPluginSight). */
const pluginSaw = new Map();

/**
 * After anything that changes which sessions plugins see (an answer, a project chosen, a session hidden or moved to
 * another project): a plugin allowed to see sessions that no longer sees one it did has its page reloaded, so it no
 * longer holds what it was shown.
 */
function checkPluginSight() {
  for (const p of plugins.list) {
    if (!pluginMayHave(p, 'sessions')) { pluginSaw.delete(p.id); continue; }
    const now = new Set(state.sessions.filter((s) => pluginSeesSession(p.id, s.id)).map((s) => s.id));
    const before = pluginSaw.get(p.id);
    pluginSaw.set(p.id, now);
    const f = pluginFrames.get(p.id);
    if (before && f && [...before].some((sid) => !now.has(sid))) restartPlugin(f);
  }
}

/** Hides a session from a plugin, or shows it again. */
function setPluginSeesSession(id, sessionId, sees) {
  const hidden = new Set(pluginHidden[id] ?? []);
  if (sees) hidden.delete(sessionId); else hidden.add(sessionId);
  if (hidden.size) pluginHidden[id] = [...hidden]; else delete pluginHidden[id];
  sendGrant('plugins.hidden', { id, sessionId, hidden: !sees });
  checkPluginSight();
  permissionsChanged();
}

/** Sets the projects a plugin sees: a list of project ids (and NO_PROJECT), or null for every project. */
function setPluginScope(id, projects) {
  const list = projects ? [...new Set(projects)] : null;
  if (list) pluginScope[id] = { projects: list }; else delete pluginScope[id];
  sendGrant('plugins.projects', { id, projects: list });
  checkPluginSight();
  permissionsChanged();
}

/** Sessions or projects came or went (the host drops those gone from its answers): check who no longer sees what. */
function prunePluginHidden() {
  checkPluginSight();
}

/** In words: "Billing, Docs" or "every project". */
function scopeWords(id) {
  const scope = pluginScope[id];
  if (!scope) return 'every project';
  if (!scope.projects.length) return 'no project yet';
  return scope.projects.map((k) => k === NO_PROJECT ? 'sessions with no project' : state.projects.find((pr) => pr.id === k)?.name).filter(Boolean).join(', ');
}

/**
 * The projects picker, for the dialog asking to see your sessions and for changing it later: "Only these projects"
 * (ticked boxes, one per project and one for sessions with no project) or "All sessions". It starts on what the plugin
 * has, or, the first time, on only the open session's project. ok(enabled) is told when there's something to allow.
 * Returns { el, value() → project keys, or null for all }.
 */
function scopePicker(id, ok = () => {}) {
  const had = pluginScope[id];
  const open = state.byId.get(state.expandedId) ?? state.byId.get(state.currentId);
  const ticked = new Set(had ? had.projects : open ? [scopeKeyOf(open)] : []);
  let all = !!(pluginAccess[id]?.length && !had);   // allowed before projects could be chosen: every project
  const keys = [...state.projects.map((pr) => ({ key: pr.id, name: pr.name, color: projectColor(pr) })),
    ...(state.sessions.some((s) => scopeKeyOf(s) === NO_PROJECT) || ticked.has(NO_PROJECT) ? [{ key: NO_PROJECT, name: 'Sessions with no project', color: null }] : [])];
  const boxes = h('div', { class: 'scope-boxes' }, keys.map((k) => h('label', { class: 'perms-radio' },
    h('input', { type: 'checkbox', checked: ticked.has(k.key), onchange: (e) => { if (e.target.checked) ticked.add(k.key); else ticked.delete(k.key); sync(); } }),
    k.color ? h('span', { class: 'proj-tag', style: `--proj:${k.color}` }, k.name) : k.name,
    h('span', { class: 'dim' }, `${state.sessions.filter((s) => scopeKeyOf(s) === k.key).length} sessions`))));
  const radio = (value, label) => h('label', { class: 'perms-radio' },
    h('input', { type: 'radio', name: 'pluginScope-' + id, checked: value === all, onchange: () => { all = value; sync(); } }), label);
  const sync = () => {
    for (const box of boxes.querySelectorAll('input')) box.disabled = all;
    boxes.classList.toggle('off', all);
    ok(all || ticked.size > 0);
  };
  const el = h('div', { class: 'perms-radios' }, h('b', {}, 'Which sessions'),
    radio(false, 'Only sessions in these projects'), boxes,
    radio(true, 'All sessions, including projects you add later'));
  setTimeout(sync, 0);
  return { el, value: () => (all ? null : keys.map((k) => k.key).filter((k) => ticked.has(k))) };
}

/** Changing a plugin's projects from the Permissions view. */
function changePluginScope(p) {
  let okBtn;
  const picker = scopePicker(p.id, (enabled) => { if (okBtn) okBtn.disabled = !enabled; });
  okBtn = h('button', { class: 'btn primary', onclick: () => { setPluginScope(p.id, picker.value()); closeModal(); } }, 'Save');
  openModal(`Sessions ${p.title} may see`, h('div', {},
    h('p', {}, `${p.title} sees the sessions in the projects you tick, as they come and go, apart from any you hide from it one by one.`),
    picker.el), [
    h('button', { class: 'btn', 'data-autofocus': true, onclick: closeModal }, 'Cancel'), okBtn,
  ]);
}

/** Whether the plugin may use kind: allowed before, or you allow it now (asked once at a time, and not again once refused). */
async function pluginAllowed(p, kind) {
  if (!p.access.includes(kind)) return false;
  await grantsReady;   // the host's answers, not an empty start
  const st = pluginAccessState(p.id, kind);
  if (st !== 'ask') return st === 'allow';
  const key = p.id + '|' + kind;
  if (!pluginAsking.has(key)) pluginAsking.set(key, askPluginAccess(p, kind).finally(() => pluginAsking.delete(key)));
  return pluginAsking.get(key);
}

function askPluginAccess(p, kind) {
  return new Promise((resolve) => {
    let answered = false;
    const answer = (yes) => {
      if (answered) return;
      answered = true;
      // Seeing sessions comes with the projects you picked (set before access, so it never sees more for a moment).
      if (yes && picker) setPluginScope(p.id, picker.value());
      setPluginAccess(p.id, kind, yes ? 'allow' : 'deny');
      resolve(yes);
    };
    let allowBtn;
    const picker = kind === 'sessions' || kind === 'message' ? scopePicker(p.id, (enabled) => { if (allowBtn) allowBtn.disabled = !enabled; }) : null;
    allowBtn = h('button', { class: 'btn primary', onclick: () => { answer(true); closeModal(); } }, 'Allow');
    openModal(`Let ${p.title} ${PLUGIN_ACCESS[kind].verb}?`, h('div', {}, ...PLUGIN_ACCESS[kind].dialog(p), picker?.el), [
      h('button', { class: 'btn', 'data-autofocus': true, onclick: () => { answer(false); closeModal(); } }, 'Don’t allow'),
      allowBtn,
    ]);
    onModalClose = () => answer(false);   // closed any other way
  });
}

// ---- the Permissions view: what each plugin may do, by plugin or by session

// ------------------------------------------------------------------ Get plugins and Get themes
// The plugins and themes the LlamaTree-Plugins and LlamaTree-Themes repositories publish, in a tab like Permissions. The
// host reads their catalogs only when this tab asks (see GalleryService), and installing puts a plugin in the plugins
// folder, or a theme in the themes folder, as if you'd put it there yourself: a plugin still asks before it sees anything.

const GALLERY_KEY = 'gallery';
function isGalleryTab(t) { return t?.kind === 'gallery'; }   // a declaration: tab code above may run first
/** by: 'plugins' or 'themes'; each catalog as the host last answered, those being read, why one couldn't be, and the ids being installed or removed. */
const gallery = { by: store.get('galleryBy', 'plugins'), plugins: null, themes: null, loading: new Set(), error: {}, busy: new Set() };

/** Opens Get plugins (by 'plugins') or Get themes ('themes'). */
function openGallery(by = null) {
  if (by) { gallery.by = by; store.set('galleryBy', by); }
  if (!docs.tabs.some((t) => t.key === GALLERY_KEY)) docs.tabs.push({ key: GALLERY_KEY, kind: 'gallery', preview: false, scrollTop: null });
  activateDoc(GALLERY_KEY);
  if (!gallery[gallery.by]) loadGallery(gallery.by);
  else galleryChanged();
}

function showGallery(tab) {
  renderGallery();
  if (tab.scrollTop != null) $('#galleryBody').scrollTop = tab.scrollTop;
}

const galleryChanged = () => { if (isGalleryTab(shownDoc())) renderGallery(); };

function setGalleryBy(by) {
  gallery.by = by;
  store.set('galleryBy', by);
  if (!gallery[by]) loadGallery(by);
  galleryChanged();
  renderDocTabs();   // its tab says which
}

/** Asks the host for a catalog and where each of its entries stands here; `refresh` reads it from GitHub again. */
async function loadGallery(by, refresh = false) {
  if (gallery.loading.has(by)) return;
  gallery.loading.add(by);
  delete gallery.error[by];
  galleryChanged();
  try { gallery[by] = await request(by === 'plugins' ? 'gallery.plugins' : 'gallery.themes', { refresh }); }
  catch (e) { gallery.error[by] = e.message; }
  finally { gallery.loading.delete(by); galleryChanged(); }
}

/** Runs an install or removal for `id`, with its card's buttons off meanwhile, then reads where everything stands again. */
async function galleryDo(by, id, work) {
  if (gallery.busy.has(id)) return;
  gallery.busy.add(id);
  galleryChanged();
  try { await work(); }
  catch (e) { toast(e.message, true); }
  finally {
    gallery.busy.delete(id);
    await loadGallery(by);
  }
}

/** A plugin's page closes before its folder is replaced or removed (its files can't be swapped under it); says whether it had a tab open. */
function closePluginEverywhere(id) {
  pluginsReplacing.add(id);   // updated or removed: it starts again, if at all, once the plugins are read again
  const hadTab = docs.tabs.some((t) => t.key === pluginKey(id));
  if (hadTab) closeDoc(pluginKey(id));
  if (groupOfTab('plugin:' + id)) closeDockPlugin('plugin:' + id, false);
  closePluginFrame(id);
  return hadTab;
}

function installPlugin(e) {
  const updating = e.state === 'update';
  galleryDo('plugins', e.id, async () => {
    const reopen = updating && closePluginEverywhere(e.id);
    await request('gallery.installPlugin', { id: e.id });
    closedPanelPlugins.delete(e.id);   // a side panel plugin takes its place there, even if you'd closed an older copy
    rememberClosedPanelPlugins();
    await loadPlugins();
    if (reopen) openPlugin(e.id);
    toast(updating ? `${e.title} is updated to ${e.version}.`
      : `${e.title} is installed: it's under Plugins in the palette menu${e.placement === 'panel' ? ', and in the side panel' : ''}.${e.access.length ? ' It asks you before it sees anything.' : ''}`);
  });
}

function removePlugin(e) {
  confirmDialog(`Remove ${e.title}?`, 'Its folder is deleted from your plugins folder, and what you allowed it is forgotten. You can install it again from here.', 'Remove', true,
    () => galleryDo('plugins', e.id, async () => {
      closePluginEverywhere(e.id);
      await request('gallery.removePlugin', { id: e.id });
      await loadPlugins();
      toast(`${e.title} is removed.`);
    }));
}

/** Tries on a theme from Get themes before it's installed: it's on screen until you install it, stop, pick a theme or close the tab. */
function previewTheme(e) {
  themePreview = { ...e.theme, previewOf: e.id };
  applyTheme();
  galleryChanged();
}

function stopThemePreview() {
  if (!themePreview) return;
  themePreview = null;
  applyTheme();
  galleryChanged();
}

function installTheme(e) {
  const updating = e.state === 'update';
  galleryDo('themes', e.id, async () => {
    await request('gallery.installTheme', { id: e.id });
    themePreview = null;
    await loadThemes();
    if (!updating || theme.pref === e.id) setThemePref(e.id);
    toast(updating ? `${e.theme.name} is updated to ${e.version}.` : `${e.theme.name} is installed and on. Switch back any time from the palette menu.`);
  });
}

function removeTheme(e) {
  confirmDialog(`Remove ${e.theme.name}?`, `${e.id}.json is deleted from your themes folder.${theme.pref === e.id ? ' The app goes back to System.' : ''} You can install it again from here.`, 'Remove', true,
    () => galleryDo('themes', e.id, async () => {
      await request('gallery.removeTheme', { id: e.id });
      await loadThemes();
      toast(`${e.theme.name} is removed.`);
    }));
}

function renderGallery() {
  const by = gallery.by;
  fill($('#galleryBy'), [['plugins', 'Plugins'], ['themes', 'Themes']].map(([b, label]) =>
    h('button', { class: 'seg-btn' + (by === b ? ' active' : ''), role: 'tab', 'aria-selected': String(by === b), onclick: () => setGalleryBy(b) }, label)));
  const previewing = themePreview && gallery.themes?.themes.find((e) => e.id === themePreview.previewOf);
  fill($('#galleryTools'),
    previewing && h('span', { class: 'gallery-previewing' }, iconEl('theme'), `Trying on ${previewing.theme.name}`),
    previewing && h('button', { class: 'tb-btn text', onclick: stopThemePreview }, 'Stop'),
    h('button', { class: 'tb-btn text', title: `Open your ${by} folder`, onclick: () => request(by === 'plugins' ? 'plugins.openFolder' : 'themes.openFolder') }, 'Open the folder'),
    h('button', { class: 'icon-btn', title: 'Read the catalog from GitHub again', disabled: gallery.loading.has(by), onclick: () => loadGallery(by, true) }, iconEl('refresh')));

  const data = gallery[by];
  const repo = data?.repository ?? `https://github.com/LlamachantTechnology/LlamaTree-${by === 'plugins' ? 'Plugins' : 'Themes'}`;
  const intro = h('p', { class: 'gallery-intro dim' },
    by === 'plugins'
      ? 'Plugins add tabs, side panels, menu items and buttons. Each runs sandboxed on an address of its own, and asks you before it sees anything beyond its own page. '
      : 'A theme is colours and effects, only data: it can’t run anything. Try one on before you install it. ',
    h('button', { class: 'link-btn', onclick: () => request('openUrl', { uri: repo }) }, by === 'plugins' ? 'LlamaTree-Plugins' : 'LlamaTree-Themes'),
    ' on GitHub has their source, and how to add your own.');

  let body;
  if (gallery.error[by] && !gallery.loading.has(by)) {
    body = h('div', { class: 'perms-empty' }, h('p', {}, `The catalog couldn't be read: ${gallery.error[by]}`),
      h('button', { class: 'btn', onclick: () => loadGallery(by, true) }, 'Try again'));
  } else if (!data) {
    body = h('p', { class: 'perms-empty' }, 'Reading the catalog…');
  } else {
    const list = by === 'plugins' ? data.plugins : data.themes;
    body = !list.length ? h('p', { class: 'perms-empty' }, 'Nothing has been published yet.')
      : h('div', { class: 'gallery-grid' }, list.map(by === 'plugins' ? galleryPluginCard : galleryThemeCard));
  }
  fill($('#galleryBody'), intro, body,
    data?.problems?.length > 0 && h('p', { class: 'gallery-problems dim' }, `${data.problems.length} left out: ${data.problems.join(' ')}`));
}

/** The words on a card for what can't be done with it, or null when its buttons say it. */
function galleryNote(e, what) {
  if (e.state === 'needs-app') return `Needs LlamaTree ${e.minAppVersion} or later: update LlamaTree first.`;
  if (e.state === 'yours') return `A ${what} of your own is called ${e.id}${what === 'theme' ? '.json' : ''}, so this one can't be installed beside it.`;
  return null;
}

function galleryPluginCard(e) {
  const busy = gallery.busy.has(e.id);
  const have = e.state === 'installed' || e.state === 'update';
  const asks = e.access.map((k) => PLUGIN_ACCESS[k]?.title ?? k);
  const note = galleryNote(e, 'plugin');
  return h('section', { class: 'gallery-card' + (have ? ' have' : '') },
    h('header', {},
      e.icon ? h('img', { class: 'gallery-icon', src: e.icon, alt: '', draggable: 'false' }) : h('span', { class: 'gallery-icon' }, iconEl('plug')),
      h('div', { class: 'gallery-name' }, h('b', {}, e.title),
        h('span', { class: 'dim' }, [e.version, e.author && `by ${e.author}`].filter(Boolean).join(' · '))),
      have && h('span', { class: 'chip gallery-have', title: `Version ${e.installed} is in your plugins folder` }, iconEl('markAllow'), e.state === 'update' ? `${e.installed} installed` : 'Installed')),
    h('p', { class: 'gallery-about' }, e.description || 'No description.'),
    h('ul', { class: 'gallery-facts dim' },
      h('li', {}, e.placement === 'panel' ? 'Shows in the side panel' : 'Shows in a tab'),
      h('li', { title: asks.length ? 'It asks you before it’s given any of these' : '' },
        asks.length ? `Asks to ${asks.map((a) => a.toLowerCase()).join(', ')}` : 'Asks for nothing beyond its own page')),
    note && h('p', { class: 'gallery-note' }, note),
    h('footer', {},
      (e.state === 'install' || e.state === 'update') && h('button', { class: 'btn primary', disabled: busy, onclick: () => installPlugin(e) },
        busy ? 'Installing…' : e.state === 'update' ? `Update to ${e.version}` : 'Install'),
      have && pluginById(e.id) && h('button', { class: 'btn', disabled: busy, onclick: () => openPlugin(e.id) }, 'Open'),
      have && h('button', { class: 'btn', disabled: busy, onclick: () => removePlugin(e) }, 'Remove'),
      h('span', { class: 'spacer' }),
      h('button', { class: 'link-btn', onclick: () => request('openUrl', { uri: `${gallery.plugins.repository}/tree/main/plugins/${e.id}` }) }, 'Source')));
}

/**
 * A small picture of a theme: its tabs, its status dots and a terminal in some of its colours. A monochrome theme is
 * drawn in your accent colour, as it would be.
 */
function themeThumb(t) {
  const made = t.monochrome ? monochromeLook(accentColour(), t.base === 'light') : {};
  const c = { ...made.colors, ...t.colors }, term = { ...made.terminal, ...t.terminal };
  const dark = t.base !== 'light';
  const accentLine = (t.accent ?? made.accent)?.line ?? accentColour();
  const chrome = c.chrome ?? (dark ? '#1f1f1f' : '#f3f3f3');
  const text = c.text ?? (dark ? '#cccccc' : '#1e1e1e');
  const bg = term.background ?? c['terminal-bg'] ?? (dark ? '#181818' : '#ffffff');
  const fg = term.foreground ?? text;
  const DOTS = { ok: '#3fb950', working: '#2f81f7', attention: '#d29922', asking: '#a371f7' };
  const line = (...parts) => h('div', {}, parts.map(([s, color]) => h('span', { style: `color:${color}` }, s)));
  return h('div', { class: 'theme-thumb', style: `background:${chrome};color:${text}` + (t.font ? `;font-family:'${t.font}'` : '') },
    h('div', { class: 'tt-bar' },
      h('span', { class: 'tt-tab', style: `border-color:${accentLine};color:${c['text-strong'] ?? text}` }, 'All sessions'),
      h('span', { class: 'tt-tab', style: `color:${c['text-dim'] ?? text}` }, 'Git Changes'),
      h('span', { class: 'spacer' }),
      Object.keys(DOTS).map((s) => h('i', { class: 'tt-dot', style: `background:${c['status-' + s] ?? c[s] ?? DOTS[s]}` }))),
    h('div', { class: 'tt-term', style: `background:${bg};color:${fg}` },
      line(['❯ ', term.green ?? DOTS.ok], ['git status', fg]),
      line(['  modified: ', term.yellow ?? DOTS.attention], ['app.js', term.red ?? '#f85149']),
      line(['● ', accentLine], ['Claude ', fg], ['is working…', term.cyan ?? '#39c5cf']),
      line(['▍', term.cursor ?? fg])));
}

function galleryThemeCard(e) {
  const busy = gallery.busy.has(e.id);
  const t = e.theme;
  const have = e.state === 'installed' || e.state === 'update' || e.state === 'built-in';
  const on = theme.pref === e.id && !themePreview;
  const trying = themePreview?.previewOf === e.id;
  const note = galleryNote(e, 'theme');
  const effects = [t.glow && 'a glow', t.grid && 'the Grid', t.rain && 'digital rain', t.cursor === 'light-cycle' && 'a light cycle', t.dots && 'status dots of its own', t.monochrome && 'your accent colour throughout'].filter(Boolean);
  return h('section', { class: 'gallery-card' + (have ? ' have' : '') + (trying ? ' trying' : '') },
    themeThumb(t),
    h('header', {},
      h('div', { class: 'gallery-name' }, h('b', {}, t.name),
        h('span', { class: 'dim' }, [e.version, t.base === 'light' ? 'light' : 'dark', e.author && `by ${e.author}`].filter(Boolean).join(' · '))),
      on ? h('span', { class: 'chip gallery-have' }, iconEl('markAllow'), 'On')
        : e.state === 'built-in' ? h('span', { class: 'chip' }, 'Comes with LlamaTree')
        : have && h('span', { class: 'chip gallery-have', title: `Version ${e.installed} is in your themes folder` }, iconEl('markAllow'), e.state === 'update' ? `${e.installed} installed` : 'Installed')),
    e.description && h('p', { class: 'gallery-about' }, e.description),
    effects.length > 0 && h('ul', { class: 'gallery-facts dim' }, h('li', {}, 'With ' + effects.join(', '))),
    t.floor && h('p', { class: 'gallery-facts dim', title: 'Its floor is its own code. It runs sandboxed: no network, no storage, nothing of this window, and it’s told only the window’s size, the theme’s colours and how many sessions are in each state.' },
      'Draws a floor of its own: its own code, run sandboxed, with no network and nothing of your sessions but how many there are.'),
    note && h('p', { class: 'gallery-note' }, note),
    h('footer', {},
      (e.state === 'install' || e.state === 'update') && h('button', { class: 'btn primary', disabled: busy, onclick: () => installTheme(e) },
        busy ? 'Installing…' : e.state === 'update' ? `Update to ${e.version}` : 'Install and use'),
      e.state === 'install' && h('button', { class: 'btn', disabled: busy, onclick: () => trying ? stopThemePreview() : previewTheme(e) }, trying ? 'Stop trying' : 'Try it on'),
      have && !on && h('button', { class: 'btn', disabled: busy, onclick: () => { themePreview = null; setThemePref(e.id); galleryChanged(); } }, 'Use'),
      (e.state === 'installed' || e.state === 'update') && h('button', { class: 'btn', disabled: busy, onclick: () => removeTheme(e) }, 'Remove'),
      h('span', { class: 'spacer' }),
      h('button', { class: 'link-btn', onclick: () => request('openUrl', { uri: `${gallery.themes.repository}/blob/main/themes/${e.id}.json` }) }, 'Source')));
}

const PERMS_KEY = 'permissions';
function isPermsTab(t) { return t?.kind === 'permissions'; }   // a declaration: tab code above may run first
/**
 * by: 'plugin', 'session' or 'messages'; open: sessions whose messaging rows are unfolded; the Messages tab's log as last
 * read (and the relay.logVersion it was read at), the session it's showing (null: all) and the messages opened in it.
 */
const permsView = { by: store.get('permissionsBy', 'plugin'), open: new Set(), log: null, logVersion: -1, logLoading: false, logFor: null, logOpen: new Set() };

/** Opens the Permissions view, a tab like a plugin's, beside whichever session is open. */
async function openPermissions(by = null, sessionId = null) {
  if (by) setPermsBy(by);
  if (sessionId && by === 'session') permsView.open.add(sessionId);   // its messaging rows unfolded
  if (sessionId && by === 'messages') permsView.logFor = sessionId;
  if (!docs.tabs.some((t) => t.key === PERMS_KEY)) docs.tabs.push({ key: PERMS_KEY, kind: 'permissions', preview: false, scrollTop: null });
  activateDoc(PERMS_KEY);
  await loadPlugins();   // a plugin added since shows up
  permissionsChanged();
  if (sessionId && by === 'session') $(`#permsBody [data-session="${sessionId}"]`)?.scrollIntoView({ block: 'start' });
}

/**
 * A session tile's mark: its unread messages (opens them in Permissions › Messages), or a link when it may message a
 * session by a rule of its own (opens its rules). Reads the relay state directly: tiles are drawn before the
 * Permissions code below has run.
 */
function relayTileMark(s) {
  const unread = relay.unread[s.id] ?? 0;
  if (unread) {
    return h('button', { class: 'chip relay-tile', title: `${unread} unread message${unread === 1 ? '' : 's'} from other sessions: show them`, onclick: () => openPermissions('messages', s.id) },
      iconEl('mail'), String(unread));
  }
  const allows = relay.rules.filter((r) => r.from === s.id && r.decision === 'allow').length;
  if (!allows) return null;
  return h('button', { class: 'icon-btn relay-tile', title: 'It may message other sessions by rules of its own: show them', onclick: () => openPermissions('session', s.id) }, iconEl('link'));
}

/** Messages between sessions waiting for your answer (counted on Permissions in the palette menu). */
const relayWaiting = () => relay.waiting.reduce((n, w) => n + w.count, 0);

function setPermsBy(by) {
  permsView.by = by;
  store.set('permissionsBy', by);
  permissionsChanged();
}

/** An answer or the sessions changed: redraw the view if it's showing. */
function permissionsChanged() {
  if (isPermsTab(shownDoc())) renderPermissions();
}

function showPermissions(tab) {
  renderPermissions();
  if (tab.scrollTop != null) $('#permsBody').scrollTop = tab.scrollTop;
}

/** Allowed / Asks first / Not allowed, for one plugin and kind. */
function permsChoice(id, kind, name) {
  const st = pluginAccessState(id, kind);
  const opt = (to, label, tip) => h('button', {
    class: 'seg-btn' + (st === to ? ' active' : ''), role: 'radio', 'aria-checked': String(st === to), title: tip,
    onclick: () => { if (st !== to) setPluginAccess(id, kind, to); },
  }, label);
  return h('div', { class: 'seg perms-seg', role: 'radiogroup', 'aria-label': `${name}: ${PLUGIN_ACCESS[kind]?.title ?? kind}` },
    opt('allow', 'Allowed', 'It may, without asking'),
    opt('ask', 'Ask first', 'You’re asked the first time it needs to'),
    opt('deny', 'Not allowed', 'It’s refused, without asking'));
}

function renderPermissions() {
  fill($('#permsBy'), [['plugin', 'By plugin'], ['session', 'By session'], ['messages', 'Messages'], ['agents', 'Agents']].map(([by, label]) =>
    h('button', { class: 'seg-btn' + (permsView.by === by ? ' active' : ''), role: 'tab', 'aria-selected': String(permsView.by === by), onclick: () => setPermsBy(by) }, label)));
  fill($('#permsBody'), permsView.by === 'session' ? permsBySession() : permsView.by === 'messages' ? permsMessages() : permsView.by === 'agents' ? permsAgents() : permsByPlugin());
}

// ---- the Messages tab: what sessions sent each other, and what became of each message

const LOG_STATUS = {
  waiting: { word: 'Waiting for your answer', mark: 'ask' }, delivered: { word: 'Unread', mark: 'allow' }, read: { word: 'Read', mark: 'allow' },
  refused: { word: 'Not allowed', mark: 'deny' }, dropped: { word: 'Dropped', mark: 'deny' },
};

/** Reads the log again when it has changed since it was last read (relay.logVersion), then redraws. */
async function loadRelayLog() {
  if (permsView.logLoading || permsView.logVersion === relay.logVersion) return;
  permsView.logLoading = true;
  try {
    const version = relay.logVersion;
    permsView.log = await request('relay.log');
    permsView.logVersion = version;
  } catch (e) { toast(e.message, true); }
  finally { permsView.logLoading = false; }
  permissionsChanged();
}

/** The log, newest first, for every session or the one picked; a message opens to its whole text. */
function permsMessages() {
  if (permsView.logVersion !== relay.logVersion) loadRelayLog();
  const name = relayName;
  const pick = permsView.logFor;
  const entries = (permsView.log ?? []).filter((e) => !pick || e.from === pick || e.to === pick);
  const agents = state.sessions.filter((s) => agentOf(s.command));
  return [
    h('div', { class: 'log-bar' },
      h('select', { class: 'log-filter', 'aria-label': 'Show messages of', onchange: (e) => { permsView.logFor = e.target.value || null; permissionsChanged(); } },
        h('option', { value: '' }, 'Every session'),
        agents.map((s) => h('option', { value: s.id, selected: s.id === pick }, s.name))),
      h('span', { class: 'dim' }, `${entries.length} message${entries.length === 1 ? '' : 's'}, the latest 500 are kept`),
      h('span', { class: 'spacer' }),
      h('button', { class: 'btn', title: 'Forget what was read, refused or dropped (unread and waiting messages stay)', onclick: () => request('relay.clearLog').catch((e) => toast(e.message, true)) }, 'Clear')),
    !entries.length ? h('p', { class: 'perms-empty' }, permsView.log ? 'No messages yet.' : 'Loading…')
    : h('section', { class: 'perms-card log-list' }, entries.map((e) => {
      const st = LOG_STATUS[e.status] ?? LOG_STATUS.dropped;
      const first = e.text.split('\n')[0];
      return h('details', { class: 'log-row ' + e.status, open: permsView.logOpen.has(e.id), ontoggle: (ev) => { if (ev.target.open) permsView.logOpen.add(e.id); else permsView.logOpen.delete(e.id); } },
        h('summary', {},
          decisionMark(st.mark, st.word),
          h('span', { class: 'log-time', title: new Date(e.sent).toLocaleString() }, new Date(e.sent).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })),
          h('b', {}, name(e.from)), h('span', { class: 'dim' }, '→'), h('b', {}, name(e.to)),
          h('span', { class: 'log-text' }, first.length > 160 ? first.slice(0, 160) + '…' : first),
          e.turn > 1 && h('span', { class: 'chip', title: `Message ${e.turn} of this exchange (it stops at 12)` }, `reply ${e.turn - 1}`),
          e.status === 'waiting'
            ? h('button', { class: 'chip perms-waiting', title: 'Answer now', onclick: (ev) => { ev.preventDefault(); askRelay(e.from, e.to); } }, st.word)
            : h('span', { class: 'chip' }, st.word)),
        h('pre', { class: 'log-full' }, e.text));
    })),
  ];
}

// ---- the Agents tab: what sessions did to the sessions they started (SessionControl's log)

const CONTROL_ACTION = { start: 'started', prompt: 'sent a prompt to', approve: 'approved a prompt of', decline: 'declined a prompt of', interrupt: 'interrupted', stop: 'stopped' };

async function loadControlLog() {
  if (permsView.ctlLoading || permsView.ctlVersion === control.logVersion) return;
  permsView.ctlLoading = true;
  try {
    const version = control.logVersion;
    permsView.ctlLog = await request('control.log');
    permsView.ctlVersion = version;
  } catch (e) { toast(e.message, true); }
  finally { permsView.ctlLoading = false; }
  permissionsChanged();
}

function permsAgents() {
  if (permsView.ctlVersion !== control.logVersion) loadControlLog();
  const entries = permsView.ctlLog ?? [];
  return [
    h('div', { class: 'log-bar' },
      h('span', { class: 'dim' }, `${entries.length} action${entries.length === 1 ? '' : 's'}, the latest 300 are kept (until LlamaTree closes)`),
      h('span', { class: 'spacer' }),
      h('button', { class: 'btn', onclick: () => request('control.clearLog').catch((e) => toast(e.message, true)) }, 'Clear')),
    !entries.length ? h('p', { class: 'perms-empty' }, permsView.ctlLog ? 'No session has started or driven another yet.' : 'Loading…')
    : h('section', { class: 'perms-card log-list' }, entries.map((e) => h('details', { class: 'log-row' },
      h('summary', {},
        decisionMark(e.ok ? 'allow' : 'deny', e.ok ? 'Done' : 'Refused or failed'),
        h('span', { class: 'log-time', title: new Date(e.at).toLocaleString() }, new Date(e.at).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })),
        h('b', {}, relayName(e.from)), h('span', { class: 'dim' }, e.ok ? CONTROL_ACTION[e.action] ?? e.action : `tried to ${e.action === 'start' ? 'start a session' : e.action}`),
        e.target && h('b', {}, relayName(e.target)),
        h('span', { class: 'log-text' }, e.detail.split('\n')[0].slice(0, 160))),
      h('pre', { class: 'log-full' }, e.detail)))),
  ];
}

function permsByPlugin() {
  const asking = plugins.list.filter((p) => p.access.length);
  const plain = plugins.list.filter((p) => !p.access.length);
  const gone = [...new Set([...Object.keys(pluginAccess), ...Object.keys(pluginDenied)])].filter((id) => !pluginById(id));
  if (!asking.length && !gone.length) {
    return h('div', { class: 'perms-empty' },
      h('p', {}, plugins.list.length ? 'None of your plugins asks for anything beyond its own page.' : 'You have no plugins.'),
      h('p', { class: 'dim' }, 'A plugin names what it wants in its plugin.json’s "access"; it shows here, and asks you the first time it needs it.'),
      h('button', { class: 'btn primary', onclick: () => openGallery('plugins') }, 'Get plugins…'), ' ',
      h('button', { class: 'btn', onclick: () => request('plugins.openFolder') }, 'Open the plugins folder'));
  }
  return [
    ...asking.map((p) => h('section', { class: 'perms-card' },
      h('header', {}, pluginIcon(p.id), h('b', {}, p.title), h('span', { class: 'dim', title: 'Its folder' }, `${plugins.folder}\\${p.id}`),
        pluginChanged.has(p.id) && h('span', { class: 'chip perms-waiting', title: 'What you allowed is asked again: its plugin.json changed since' }, 'Changed since you allowed it'),
        pluginAnswered(p.id) && h('button', { class: 'link-btn perms-reset', title: 'Forget everything you answered for it, so it asks again', onclick: () => confirmResetPlugin(p) }, 'Reset')),
      p.access.map((kind) => {
        const hidden = kind === 'sessions' ? (pluginHidden[p.id] ?? []).map((id) => state.byId.get(id)).filter(Boolean) : [];
        return h('div', { class: 'perms-row' },
          h('div', { class: 'perms-what' }, h('b', {}, PLUGIN_ACCESS[kind]?.title ?? kind), h('span', { class: 'dim' }, PLUGIN_ACCESS[kind]?.about ?? ''),
            // Which projects: shown once it's allowed (asking picks them; refused, it sees none anyway).
            kind === p.access.find((k) => (k === 'sessions' || k === 'message') && pluginAccessState(p.id, k) === 'allow') && h('span', { class: 'perms-hidden' },
              h('span', { class: 'decision-mark scope', 'aria-hidden': 'true' }, iconEl('folder')),
              pluginScope[p.id] ? `Only ${scopeWords(p.id)}` : 'Every project, including ones you add later',
              h('button', { class: 'link-btn', title: 'Choose the projects whose sessions it sees', onclick: () => changePluginScope(p) }, 'Change projects')),
            hidden.length > 0 && h('span', { class: 'perms-hidden' }, decisionMark('deny', 'Hidden from it'),
              `Except ${hidden.map((s) => s.name).join(', ')}`,
              h('button', { class: 'link-btn', title: 'Let it see every session again', onclick: () => { for (const s of hidden) setPluginSeesSession(p.id, s.id, true); } }, 'Show all'),
              h('button', { class: 'link-btn', title: 'Change which sessions it sees', onclick: () => setPermsBy('session') }, 'By session'))),
          permsChoice(p.id, kind, p.title));
      }))),
    gone.length > 0 && h('section', { class: 'perms-card' },
      h('header', {}, h('b', {}, 'No longer installed')),
      gone.map((id) => h('div', { class: 'perms-row' },
        h('div', { class: 'perms-what' }, h('b', {}, id),
          h('span', { class: 'dim' }, [['allowed', pluginAccess[id]], ['not allowed', pluginDenied[id]]].filter(([, k]) => k?.length)
            .map(([word, k]) => `${word}: ${k.map((x) => PLUGIN_ACCESS[x]?.title.toLowerCase() ?? x).join(', ')}`).join(' · '))),
        h('button', { class: 'btn', title: 'Forget your answers, so it asks again if it comes back', onclick: () => forgetPlugin(id) }, 'Forget')))),
    plain.length > 0 && h('p', { class: 'perms-note dim' }, `${plain.map((p) => p.title).join(', ')} ${plain.length === 1 ? 'asks' : 'ask'} for nothing beyond ${plain.length === 1 ? 'its' : 'their'} own page.`),
  ];
}

/** A row of buttons picking one of options ([value, label, tooltip]); onPick gets the value picked. */
function segChoice(value, options, onPick, label) {
  return h('div', { class: 'seg perms-seg', role: 'radiogroup', 'aria-label': label }, options.map(([v, text, tip]) => h('button', {
    class: 'seg-btn' + (value === v ? ' active' : ''), role: 'radio', 'aria-checked': String(value === v), title: tip,
    onclick: () => { if (value !== v) onPick(v); },
  }, text)));
}

const RELAY_WORDS = { allow: 'allowed', ask: 'asks you first', deny: 'not allowed' };

/** "Default: allowed, as …": what a row set to Default comes to, from the rule that decides it then. */
const relayDefault = (d) => d.label ? `Default follows ${d.label}.` : 'Default asks you first: nothing after this is set.';

const RELAY_CHOICE = { allow: 'Allowed', ask: 'Ask first', deny: 'Not allowed' };

/** What a message from one session to another gets now, at a glance: a tick, a question mark or a no-entry sign, coloured. */
function relayMark(decision, from, to) {
  return decisionMark(decision, !to ? RELAY_CHOICE[decision]
    : { allow: `“${from}” may message “${to}”`, ask: `You’re asked before “${from}” messages “${to}”`, deny: `“${from}” may not message “${to}”` }[decision]);
}

/** A decision as a coloured mark ('allow', 'ask' or 'deny'), saying tip on hover and to a screen reader. */
const decisionMark = (decision, tip) =>
  h('span', { class: 'decision-mark ' + decision, title: tip, role: 'img', 'aria-label': tip }, iconEl({ allow: 'markAllow', ask: 'markAsk', deny: 'markDeny' }[decision]));

/**
 * The plugins that ask to see sessions, as chips saying whether each sees this one: clicking hides the session from it,
 * or shows it again. A plugin not allowed to see any session goes to By plugin instead, where that's changed.
 */
function pluginChips(s) {
  const asking = plugins.list.filter((p) => p.access.includes('sessions'));
  if (!asking.length) return h('span', { class: 'dim' }, 'No plugin asks to see sessions');
  return asking.map((p) => {
    const global = pluginAccessState(p.id, 'sessions');
    // Why it doesn't see this one, if it doesn't: its projects leave this one out, or you hid it one by one.
    const outside = !pluginInScope(p.id, s);
    const hidden = !!pluginHidden[p.id]?.includes(s.id);
    const st = global === 'deny' || outside || hidden ? 'deny' : global;
    const project = scopeKeyOf(s) === NO_PROJECT ? 'sessions with no project' : projectOf(s)?.name;
    const tip = global === 'deny' ? `${p.title} may see no session. Click to change that under By plugin.`
      : outside ? `${p.title} sees only ${scopeWords(p.id)}, not ${project}. Click to change its projects.`
      : hidden ? `Hidden from ${p.title}. Click to let it see “${s.name}” again.`
      : global === 'allow' ? `${p.title} may see “${s.name}”. Click to hide it from ${p.title}.`
      : `${p.title} asks before it sees your sessions; you pick its projects then. Click to hide “${s.name}” from it whatever you pick.`;
    return h('button', {
      class: 'chip plugin-chip ' + st, title: tip, 'aria-pressed': String(st !== 'deny'),
      onclick: () => (global === 'deny' ? setPermsBy('plugin') : outside ? changePluginScope(p) : setPluginSeesSession(p.id, s.id, hidden)),
    }, decisionMark(st, tip), p.title,
    global !== 'deny' && (outside ? h('span', { class: 'dim' }, ' · not in its projects') : hidden ? h('span', { class: 'dim' }, ' · hidden') : null));
  });
}
/** A Default button's label: the word, and under it what it comes to now. */
const defaultLabel = (d) => [h('span', {}, 'Default'), h('span', { class: 'seg-now' }, RELAY_CHOICE[d.decision])];

/** One messaging rule's row: a name, what Default comes to (if it has one), and its choice. */
function relayRuleRow(from, to, title, fallback, label) {
  const d = fallback && relayFallback(fallback);
  return h('div', { class: 'perms-row' },
    h('div', { class: 'perms-what' }, h('b', {}, title), d && h('span', { class: 'dim' }, relayDefault(d))),
    segChoice(relayRule(from, to), [['allow', 'Allowed', 'Messages go through without asking'], fallback ? ['ask', defaultLabel(d), 'As the rules after this one say'] : ['ask', 'Ask first', 'You’re asked the first time'],
      ['deny', 'Not allowed', 'Messages are refused']], (v) => setRelayRule(from, to, v), label));
}

/** The global rules, for every session: they decide whatever a session's own rules leave to Default. */
function permsGlobal() {
  return h('section', { class: 'perms-card' },
    h('header', {}, h('b', {}, 'All sessions'), h('span', { class: 'dim' }, 'For every Claude and Codex session, unless its own rules below say otherwise')),
    // The fallback first, then the narrower rule that can override it, as on each session's card.
    relayRuleRow('*', '*', 'Messaging any other session', null, 'All sessions: messaging any other session'),
    relayRuleRow('*', 'project', 'Messaging a session in the same project', [['*', '*']], 'All sessions: messaging a session in the same project'));
}

/** A session's messaging rows: anyone, its project, then each other agent session, with what each comes to. */
function permsMessaging(s) {
  const from = s.id;
  const others = state.sessions.filter((t) => t.id !== from && agentOf(t.command));
  const project = projectOf(s);
  const rows = [
    // Default for a session's "any" depends on the target's project, so it reads as the global rules for one outside it.
    relayRuleRow(from, '*', 'Any other session', [['*', '*']], `${s.name}: messaging any other session`),
    project && relayRuleRow(from, 'project', `Sessions in ${project.name}`, relayLevels(from, true).slice(1), `${s.name}: messaging sessions in ${project.name}`),
  ];
  for (const t of others) {
    const d = relayDecide(from, t.id);
    const waiting = relay.waiting.find((w) => w.from === from && w.to === t.id);
    // What Default would come to, whether or not it's the choice now (it's shown on the button either way).
    const fallback = relayFallback(relayLevels(from, !!s.project && s.project === t.project));
    const why = d.by === 'pair' ? null : relayDefault(fallback);
    rows.push(h('div', { class: 'perms-row perms-to ' + d.decision },
      h('div', { class: 'perms-what' },
        h('span', { class: 'perms-session' }, relayMark(d.decision, s.name, t.name), h('i', { class: 'dot ' + statusClass(t) }), h('b', {}, t.name), projectTag(t),
          waiting && h('button', { class: 'chip perms-waiting', title: 'Messages waiting for your answer: click to answer', onclick: () => { askRelay(from, t.id); } }, `${waiting.count} waiting`)),
        why && h('span', { class: 'dim' }, why)),
      segChoice(d.by === 'pair' ? d.decision : 'ask', [['allow', 'Allowed', `It may message ${t.name}`], ['ask', defaultLabel(fallback), 'As the rules above say'], ['deny', 'Not allowed', `It may not message ${t.name}`]],
        (v) => setRelayRule(from, t.id, v), `${s.name}: messaging ${t.name}`)));
  }
  if (!others.length) rows.push(h('div', { class: 'perms-row dim' }, 'There’s no other agent session for it to message yet.'));
  const counts = others.reduce((c, t) => (c[relayDecide(from, t.id).decision]++, c), { allow: 0, ask: 0, deny: 0 });
  const summary = others.length
    ? ['allow', 'ask', 'deny'].filter((k) => counts[k]).map((k) => h('span', { class: 'relay-count ' + k }, relayMark(k), `${counts[k]} ${RELAY_CHOICE[k].toLowerCase()}`))
    : h('span', { class: 'dim' }, 'none yet');
  const open = permsView.open.has(from) || relay.waiting.some((w) => w.from === from);
  return h('details', { class: 'perms-sub', open, ontoggle: (e) => { if (e.target.open) permsView.open.add(from); else permsView.open.delete(from); } },
    h('summary', {}, h('b', {}, 'Messages it may send'), summary), rows);
}

/** Each session: which sessions it may message (agents only), and which plugins may see it. */
function permsBySession() {
  const sessions = state.sessions;
  if (!sessions.length) return h('div', { class: 'perms-empty' }, h('p', {}, 'You have no sessions.'));
  return [
    h('p', { class: 'perms-note dim' }, 'Rules go one way: one session may message another without the other being able to answer, except to reply to a message it was sent (for an hour). A message reaches the other agent as a message from a session, not as your prompt. The most specific rule decides; one set to Default leaves it to the next.'),
    permsGlobal(),
    permsControlGlobal(),
    ...sessions.map((s) => {
      const agent = agentOf(s.command);
      const unread = relay.unread[s.id] ?? 0;
      return h('section', { class: 'perms-card', 'data-session': s.id },
        h('header', {}, h('i', { class: 'dot ' + statusClass(s) }), h('b', {}, s.name), projectTag(s), agent && h('span', { class: 'dim' }, agent.name),
          unread > 0 && h('span', { class: 'chip', title: 'Messages it hasn’t read yet' }, `${unread} unread`),
          ownRelayRules(s).length > 0 && h('button', { class: 'link-btn perms-reset', title: 'Clear its own messaging rules, so All sessions’ rules decide', onclick: () => confirmResetSession(s) }, 'Reset')),
        agent ? permsMessaging(s) : h('div', { class: 'perms-row dim' }, 'Not a coding agent, so it can’t send or read messages.'),
        agent && permsControl(s),
        h('div', { class: 'perms-row' }, h('div', { class: 'perms-what' }, h('b', {}, 'Plugins'), h('span', { class: 'dim' }, 'Click one to hide this session from it, or show it again.')),
          h('div', { class: 'perms-who' }, pluginChips(s))));
    }),
  ];
}

// ---- messages between sessions: the rules, your answers, and telling a session it has messages

/** A session's name, or a plugin's ("plugin:<id>") with "(plugin)" after it. */
function relayName(id) {
  if (id?.startsWith('plugin:')) { const pid = id.slice('plugin:'.length); return `${pluginById(pid)?.title ?? pid} (plugin)`; }
  return state.byId.get(id)?.name ?? 'a closed session';
}

/** The decision of the rule from → to ('ask' when there's none). */
const relayRule = (from, to) => relay.rules.find((r) => r.from === from && r.to === to)?.decision ?? 'ask';

/**
 * The rules after a session's rule for one other session, in the order RelayPolicy tries them: its own for its project
 * (when the other session is in it) and for anyone, then the global ones (from '*') the same way. [from, to] each.
 */
const relayLevels = (from, sameProject) =>
  [sameProject && [from, 'project'], [from, '*'], sameProject && ['*', 'project'], ['*', '*']].filter(Boolean);

/** How a rule level reads in "as … says". */
function relayLevelName([from, to]) {
  const scope = to === 'project' ? 'sessions in the same project' : 'any other session';
  return from === '*' ? `All sessions’ “${scope}”` : `its own “${to === 'project' ? `sessions in ${projectOf(state.byId.get(from))?.name ?? 'its project'}` : scope}”`;
}

/** The first of levels with a rule: { decision, label }, or asking with no label when none has one. */
function relayFallback(levels) {
  for (const level of levels) {
    const r = relay.rules.find((x) => x.from === level[0] && x.to === level[1]);
    if (r) return { decision: r.decision, label: relayLevelName(level) };
  }
  return { decision: 'ask', label: null };
}

/** What a message from → to gets, as RelayPolicy decides it: { decision, by: 'pair' or null, label }. */
function relayDecide(from, to) {
  if (relay.paused) return { decision: 'deny', by: null, label: 'Pause agents' };
  const pair = relay.rules.find((r) => r.from === from && r.to === to);
  if (pair) return { decision: pair.decision, by: 'pair', label: null };
  const a = state.byId.get(from), b = state.byId.get(to);
  return { ...relayFallback(relayLevels(from, !!a?.project && a.project === b?.project)), by: null };
}

function setRelayRule(from, to, decision) {
  request('relay.set', { from, to, decision }).catch((e) => toast(e.message, true));
}

function setRelayPaused(paused) {
  request('relay.pause', { paused }).catch((e) => toast(e.message, true));
}

/** The host's relay state changed: redraw, close a question already answered, and tell idle sessions of new messages. */
function relayChanged(st) {
  if (!st) return;
  Object.assign(relay, st);
  if (relay.asking && !relay.waiting.some((w) => w.from === relay.asking.from && w.to === relay.asking.to)) closeModal();
  renderPermsPause();
  for (const s of state.sessions) renderTileHeader(s);   // their marks
  permissionsChanged();
  for (const s of state.sessions) relayNotify(s);
}

function onRelayMessage(m) {
  if (m.to.startsWith('plugin:')) {
    const f = pluginFrames.get(m.to.slice('plugin:'.length));
    const note = { type: 'llamatree:message', unread: m.unread, from: m.from, fromName: relayName(m.from) };
    if (f?.ready) postToPlugin(f.frame, note); else f?.queue.push(note);
    permissionsChanged();
    return;
  }
  relay.unread[m.to] = m.unread;
  (relay.from[m.to] ??= new Set()).add(m.from);
  const s = state.byId.get(m.to);
  if (s) { renderTileHeader(s); relayNotify(s); }
  permissionsChanged();
}

/**
 * Tells a session's agent it has messages, by typing a line into it and sending it, as you would: only while it's idle
 * (not working, not asking you something) and you haven't typed into it in the last few seconds, so it never lands in
 * a prompt you're writing. The messages themselves reach it only through read_messages. Each new message is told once.
 * A session brought back with the app that hasn't been opened yet is started by its message, so another agent's
 * question doesn't wait for you to open it; it's told once its agent is up (its MCP connection, or 20 s on).
 */
function relayNotify(s) {
  const n = relay.unread[s.id] ?? 0;
  if (!n) { delete relay.told[s.id]; relay.from[s.id]?.clear(); return; }
  if (n <= (relay.told[s.id] ?? 0)) return;
  if (s.startsOnOpen && agentOf(s.command) && !serverDown(s)) { s.wokenAt = performance.now(); startSession(s); return; }
  if (!s.running || s.startsOnOpen || !agentOf(s.command) || !['running', 'attention'].includes(statusClass(s))) return;
  if (performance.now() - s.act.lastIn < 5000) return;   // you're typing in it: the next check tries again
  if (s.wokenAt) {
    // Typed while the agent is still starting, the line can stay in its prompt unsent.
    const now = performance.now();
    if (s.readyAt > s.wokenAt ? now - s.readyAt < 2000 : now - s.wokenAt < 20000) return;
    s.wokenAt = null;
  }
  relay.told[s.id] = n;
  // A name is someone else's text (a plugin's title, a name another agent gave its conversation): typed with no keys of
  // its own, so it can't end the paste and have the rest typed as keys, and no longer than a name needs to be.
  const names = [...(relay.from[s.id] ?? [])].map((id) => `"${typeable(relayName(id)).slice(0, 100)}"`);
  const text = `[LlamaTree] ${n === 1 ? 'A message has' : `${n} messages have`} come from ${names.length ? names.join(' and ') : 'another session'}. Read ${n === 1 ? 'it' : 'them'} with the read_messages tool, and answer with send_message: the sender doesn't see what you write here.`;
  s.term.paste(typeable(text));
  // The turn this starts answers the other session, so its end doesn't flag this one (see turnEnded).
  s.act.forMessages = true;
  s.act.waitingBefore = s.attention;
  enterAfterTyping(s, () => noticeInPrompt(s));
}

const isCodex = (s) => agentOf(s.command)?.id === 'codex';

/**
 * Presses Enter to send what was just typed into a session's prompt, and again (a few times at most) if the agent
 * missed it, unless you've typed into the session since (then what's in the prompt is yours to send).
 *
 * Claude Code takes a paste in one piece, so Enter can follow at once; it can still miss one while redrawing or
 * starting, which `inPrompt` (text still in its prompt) tells. Codex on Windows gets no bracketed paste: it guesses a
 * paste from keys arriving close together, and an Enter within ~120ms of the last one becomes a newline in its prompt
 * rather than sending it. ConPTY hands a paste over key by key, so Codex gets longer, and Enter again while it hasn't
 * started work: a newline at the end of the prompt changes nothing, and Enter on an empty prompt does nothing.
 */
function enterAfterTyping(s, inPrompt) {
  const typedAt = s.act.lastIn;
  const codex = isCodex(s);
  setTimeout(() => pressEnter(s), codex ? 600 : 150);
  const unsent = codex ? () => !s.asking && s.act.state !== 'working' : inPrompt;
  if (unsent) setTimeout(() => resendEnter(s, typedAt, unsent, 3), 1500);
}

function resendEnter(s, typedAt, unsent, tries) {
  if (!s.running || s.act.lastIn !== typedAt || !unsent()) return;
  pressEnter(s);
  if (tries > 1) setTimeout(() => resendEnter(s, typedAt, unsent, tries - 1), 1500);
}

/** Whether Claude's prompt (the box between the last two rules on the screen) still holds a notice. */
function noticeInPrompt(s) {
  const b = s.term.buffer.active;
  const text = (i) => b.getLine(i)?.translateToString(true).trim() ?? '';
  const rule = (i) => /^─{20,}$/.test(text(i));
  let bottom = b.length - 1;
  while (bottom > 0 && !text(bottom)) bottom--;   // a tall terminal has empty rows below Claude's screen
  const from = Math.max(0, bottom - 40);
  while (bottom >= from && !rule(bottom)) bottom--;
  let top = bottom - 1;
  while (top >= from && !rule(top)) top--;
  if (top < from) return false;
  for (let i = top + 1; i < bottom; i++) if (b.getLine(i)?.translateToString(true).includes('[LlamaTree] ')) return true;
  return false;
}

/** A session asks to message another, with no rule to say: you're asked, one question at a time. */
function askRelay(from, to) {
  if (relay.asking?.from === from && relay.asking?.to === to) return;
  if (!relay.asks.some((a) => a.from === from && a.to === to)) relay.asks.push({ from, to });
  showRelayAsk();
}

function showRelayAsk() {
  if (relay.asking || !$('#modalHost').hidden) return;   // after the dialog that's open (see the check below)
  let next;
  // Only what's still waiting: one answered meanwhile (here or in Permissions) is skipped.
  while ((next = relay.asks.shift()) && !relay.waiting.some((w) => w.from === next.from && w.to === next.to)) { /* answered */ }
  if (!next) return;
  const a = state.byId.get(next.from), b = state.byId.get(next.to);
  if (!a || !b) { showRelayAsk(); return; }
  relay.asking = next;
  const project = a.project && a.project === b.project ? projectOf(a) : null;
  let scope = 'session';
  const choice = (value, label, tip) => h('label', { class: 'perms-radio', title: tip },
    h('input', { type: 'radio', name: 'relayScope', value, checked: value === scope, onchange: () => { scope = value; } }), label);
  const answer = (allow) => {
    request('relay.answer', { from: next.from, to: next.to, allow, scope }).catch((e) => toast(e.message, true));
    closeModal();
  };
  const agentName = (s) => agentOf(s.command)?.name ?? 'the agent';
  openModal(`Let “${a.name}” message “${b.name}”?`, h('div', {},
    h('p', {}, `${agentName(a)} in “${a.name}” wants to send a message to ${agentName(b)} in “${b.name}”. It waits until you answer.`),
    h('p', {}, `The message reaches ${b.name}’s agent as a message from another session, not as your prompt, and it’s told to read it. A message can still ask it to do things, so allow only sessions you’d let work together. ${b.name} can always reply to a message it’s sent.`),
    h('div', { class: 'perms-radios' }, h('b', {}, 'Your answer is for'),
      choice('once', 'This time only', 'What it sent now is delivered or dropped; you’re asked again next time'),
      choice('session', `“${a.name}” messaging “${b.name}”`),
      project && choice('project', `“${a.name}” messaging any session in ${project.name}`),
      choice('*', `“${a.name}” messaging any session`),
      h('b', { class: 'perms-radios-sub' }, 'Or for every session'),
      project && choice('all-project', 'Any session messaging a session in the same project', 'A rule under All sessions in Permissions'),
      choice('all', 'Any session messaging any other session', 'A rule under All sessions in Permissions')),
    h('p', { class: 'dim' }, 'You can change it any time in Permissions, on the palette menu.')), [
    h('button', { class: 'btn', 'data-autofocus': true, onclick: () => answer(false) }, 'Don’t allow'),
    h('button', { class: 'btn primary', onclick: () => answer(true) }, 'Allow'),
  ]);
  // Closed without an answer: it stays waiting (Permissions shows it), and isn't asked again until it messages again.
  onModalClose = () => { relay.asking = null; setTimeout(showRelayAsk, 300); };
}

// A question waits for any dialog that's open, and a session that was busy is told of its messages once it's idle.
setInterval(() => {
  showRelayAsk();
  for (const s of state.sessions) relayNotify(s);
}, 3000);

// ---- sessions starting and driving other sessions (SessionControl on the host)

/** The host's control state changed: redraw, and ask about any request to start a session not asked yet (after a reload, say). */
function controlChanged(st) {
  if (!st) return;
  Object.assign(control, st);
  for (const r of control.pending) askSpawn(r);
  for (const s of state.sessions) renderTileHeader(s);
  permissionsChanged();
}

/** The decision of the control rule for ability and scope ('ask' when there's none). */
const controlRule = (ability, scope) => control.rules.find((r) => r.ability === ability && r.scope === scope)?.decision ?? 'ask';

/** What a session gets for an ability, as ControlPolicy decides it: { decision, by: 'session' | 'project' | 'all' | null }. */
function controlDecide(ability, s) {
  const fallback = ability === 'spawn' ? 'ask' : 'allow';
  if (relay.paused) return { decision: 'deny', by: 'paused' };
  const own = control.rules.find((r) => r.ability === ability && r.scope === s.id);
  if (own) return { decision: own.decision, by: 'session' };
  // A session another started goes by its own rule for starting sessions, so they don't multiply unasked.
  if (ability === 'spawn' && s.startedBy) return { decision: fallback, by: null };
  const project = s.project && control.rules.find((r) => r.ability === ability && r.scope === 'project:' + s.project);
  if (project) return { decision: project.decision, by: 'project' };
  const all = control.rules.find((r) => r.ability === ability && r.scope === '*');
  return all ? { decision: all.decision, by: 'all' } : { decision: fallback, by: null };
}

function setControlRule(ability, scope, decision) {
  request('control.set', { ability, scope, decision }).catch((e) => toast(e.message, true));
}

/** Tells the host each session's state when it changes, for wait_for_session and the rest. */
function syncControlStatus(s) {
  const st = statusClass(s);
  if (control.told[s.id] === st) return;
  control.told[s.id] = st;
  post({ type: 'control.status', id: s.id, status: st });
}
setInterval(() => { for (const s of state.sessions) syncControlStatus(s); }, 1000);

/** Tells the host which sessions are on screen (the selected one and any side-by-side panes; none while the window is hidden), when that changes: their Git status is polled more often. */
let toldForeground = null;
function syncForeground() {
  const ids = document.hidden ? [] : [...new Set([state.currentId, ...state.paneIds].filter(Boolean))].sort();
  const key = `${ids.join('|')}#${state.sessions.length}`;   // a session added in the background starts out polled as on screen
  if (key === toldForeground) return;
  toldForeground = key;
  post({ type: 'git.foreground', ids });
}
setInterval(syncForeground, 1000);
document.addEventListener('visibilitychange', syncForeground);

// ---- when a session needs your answer and you're in another window
//
// Each can be turned off or on (Theme menu): the taskbar or Dock icon flashes (on unless turned off), a chime plays, and
// the system shows a notification, which brings you to the session. The window says whether it's the one you're in
// (window.active): the page's focus doesn't (the window can be in front with nothing in the page focused).

const askCues = {
  flash: store.get('askFlash', true),
  sound: store.get('askSound', false),
  notify: store.get('askNotify', false),
};
/** Whether the window is the one you're in, as it last said; until it says, it is (it opens in front). */
let windowActive = true;

function setAskCue(name, on) {
  askCues[name] = on;
  store.set('ask' + name[0].toUpperCase() + name.slice(1), on);
  syncAskingIcon();
  // Turned on, it's shown once, so you know what to expect.
  if (on && name === 'sound') playAskSound();
  if (on && name === 'notify') post({ type: 'window.notify', title: 'LlamaTree', body: 'Like this: when a session needs your answer and you’re in another window.' });
}

/** Tells the window while a session is asking you something (and the flash is on): it flashes while you're elsewhere. */
let toldAsking = false;
function syncAskingIcon() {
  const on = askCues.flash && state.sessions.some((s) => statusClass(s) === 'asking');
  if (on === toldAsking) return;
  toldAsking = on;
  post({ type: 'window.asking', on });
}
setInterval(syncAskingIcon, 1000);

/** A session has just started asking you something (see setAsking): the chime and the notification, if you're elsewhere. */
function askingAlert(s) {
  syncAskingIcon();
  if (windowActive) return;
  if (askCues.sound) playAskSound();
  if (askCues.notify) {
    const p = projectOf(s);
    post({ type: 'window.notify', id: s.id, title: `${s.name} needs your answer`, body: p ? `In ${p.name}` : 'A session is asking you something.' });
  }
}

/** The chime: two soft notes, rising. Made here, so it's the same on every system. */
let askAudio = null;
function playAskSound() {
  try {
    askAudio ??= new AudioContext();
    if (askAudio.state === 'suspended') askAudio.resume();
    const t = askAudio.currentTime + 0.02;
    for (const [freq, at] of [[784, 0], [1175, 0.14]]) {   // G5, then D6
      const osc = askAudio.createOscillator(), gain = askAudio.createGain();
      osc.type = 'sine';
      osc.frequency.value = freq;
      gain.gain.setValueAtTime(0, t + at);
      gain.gain.linearRampToValueAtTime(0.25, t + at + 0.015);
      gain.gain.exponentialRampToValueAtTime(0.001, t + at + 0.6);
      osc.connect(gain).connect(askAudio.destination);
      osc.start(t + at);
      osc.stop(t + at + 0.65);
    }
  } catch { /* no audio here */ }
}

/** A notification was clicked: to the session it was about. */
function onNotificationClicked(id) {
  const s = state.byId.get(id);
  if (!s) return;
  revealSession(s);
  expand(s.id);
}

/**
 * Types a prompt a session sent this one (send_prompt) and sends it, as relayNotify does: not while you're typing in
 * it (it waits for a pause of a few seconds, for at most half a minute).
 */
function controlPrompt(id, text, tries = 0) {
  const s = state.byId.get(id);
  if (!s?.running || !text) return;
  if (performance.now() - s.act.lastIn < 5000) {
    // Never over what you're typing: after five minutes of it, the prompt is dropped instead.
    if (tries < 300) setTimeout(() => controlPrompt(id, text, tries + 1), 1000);
    else toast(`A prompt from “${relayName(s.startedBy)}” to “${s.name}” was dropped: you were typing in it.`, true);
    return;
  }
  // The host refuses control characters already; this keeps a paste from ever carrying keys of its own.
  text = typeable(text, '\n\t');
  s.term.paste(text);
  enterAfterTyping(s);
}

/** The tile's mark for a session another started: who, opening the starter. */
function startedByMark(s) {
  if (!s.startedBy) return null;
  const by = state.byId.get(s.startedBy);
  return h('button', {
    class: 'chip started-by', title: !by ? 'Started by a session since removed'
      : s.borrowed ? `Borrowed by “${by.name}”, which started it again: its agent can send it prompts, answer its prompts and stop it until it stops, and then it’s as it was before. Show “${by.name}”`
      : `Started by “${by.name}”, whose agent can send it prompts, answer its prompts and stop it: show “${by.name}”`,
    onclick: () => by && (state.expandedId ? expand(by.id) : showGit(by.id)),
  }, iconEl('agent'), by ? by.name : 'removed session');
}

/** A session asks to start another, and no rule says: you're asked, one at a time; it waits for your answer. */
function askSpawn(r) {
  if (!r || control.asking?.id === r.id || (control.queue ??= []).some((q) => q.id === r.id)) return;
  control.queue.push(r);
  showSpawnAsk();
}

function spawnSettled(id) {
  control.queue = (control.queue ?? []).filter((q) => q.id !== id);
  if (control.asking?.id === id) { control.asking = null; closeModal(); }
}

function showSpawnAsk() {
  if (control.asking || !$('#modalHost').hidden) return;   // after the dialog that's open (see the interval below)
  const r = control.queue?.shift();
  if (!r) return;
  const a = state.byId.get(r.from);
  if (!a) { showSpawnAsk(); return; }
  control.asking = r;
  const project = projectOf(a);
  let scope = 'once';
  const choice = (value, label, tip) => h('label', { class: 'perms-radio', title: tip },
    h('input', { type: 'radio', name: 'spawnScope', value, checked: value === scope, onchange: () => { scope = value; } }), label);
  let answered = false;
  const answer = (allow) => {
    answered = true;
    request('control.answer', { id: r.id, allow, scope }).catch((e) => toast(e.message, true));
    control.asking = null;
    closeModal();
  };
  const agent = agentOf(a.command)?.name ?? 'The agent';
  // Resuming a saved conversation (start_session with a conversation): which one, and the prompt is optional.
  const resumes = !!r.conversation;
  // The conversation is held by a stopped session: that one is started again (with its own command), not a new one.
  const held = r.restarts ? state.byId.get(r.restarts) : null;
  const restarts = !!r.restarts;
  // One it didn't start itself (a tab of yours, say) is only borrowed: its to drive until it stops.
  const borrows = restarts && held?.startedBy !== a.id;
  openModal(restarts ? `Let “${a.name}” restart “${r.name}”?` : `Let “${a.name}” start a session?`, h('div', {},
    h('p', {}, restarts
      ? `${agent} in “${a.name}” wants to resume a saved conversation. The stopped session “${r.name}” holds that conversation, so it restarts that existing session instead of starting a new one, ${borrows
          ? 'and can send prompts to it and stop it while it runs. Once it stops, it’s as it was before: it isn’t that agent’s to drive or remove.'
          : 'and can then send prompts to it, stop it and close it, as it could before: it started it.'} It waits for your answer.`
      : resumes
      ? `${agent} in “${a.name}” wants to resume a saved conversation in a new session, which it can then send prompts to and stop. It waits for your answer.`
      : `${agent} in “${a.name}” wants to start a new session, which it can then send prompts to and stop. It waits for your answer.`),
    controlDecide('answer', a).decision === 'allow' && h('p', { class: 'spawn-warn' },
      `It can also approve ${restarts ? 'that' : 'the new'} session’s permission prompts (editing files, running commands) without you. To keep those for yourself, set “Answer its sessions’ permission prompts” to Not allowed in Permissions.`),
    h('div', { class: 'spawn-ask' },
      h('span', { class: 'k' }, restarts ? 'Restarts' : 'Name'), h('span', {}, r.name),
      resumes && h('span', { class: 'k' }, 'Resumes'),
      resumes && h('span', { title: r.conversation }, r.conversationTitle ? `“${r.conversationTitle}” (${r.conversation})` : r.conversation),
      h('span', { class: 'k' }, 'Folder'), h('span', {}, r.directory),
      h('span', { class: 'k' }, 'Runs'), h('code', {}, ownOptionsOnly((restarts ? held : a)?.command ?? a.command))),
    (!resumes || r.prompt) && h('div', { class: 'k dim' }, resumes ? 'Then sends' : 'Its first prompt'),
    (!resumes || r.prompt) && h('pre', { class: 'spawn-prompt' }, r.prompt),
    h('div', { class: 'perms-radios' },
      choice('once', 'Just this once'),
      choice('session', `Whenever “${a.name}” starts a session`, 'A rule on its card in Permissions'),
      project && !a.startedBy && choice('project', `Whenever a session in ${project.name} starts one`, 'A rule for the project in Permissions; sessions started by agents still ask')),
    h('p', { class: 'dim' }, 'Pause agents in Permissions stops every session starting or driving others.')), [
    h('button', { class: 'btn', 'data-autofocus': true, onclick: () => answer(false) }, 'Don’t allow'),
    h('button', { class: 'btn primary', onclick: () => answer(true) }, 'Allow'),
  ]);
  // Closed without an answer: that's a no, this once; the agent is waiting on it.
  onModalClose = () => {
    if (!answered) request('control.answer', { id: r.id, allow: false, scope: 'once' }).catch(() => {});
    control.asking = null;
    setTimeout(showSpawnAsk, 300);
  };
}
setInterval(showSpawnAsk, 1000);

/** Each session card's rows: whether it may start sessions, and answer their permission prompts. */
function permsControl(s) {
  const row = (ability, what, help) => {
    const d = controlDecide(ability, s);
    const own = controlRule(ability, s.id);
    const by = { project: `as ${projectOf(s)?.name ?? 'its project'}’s rule says`, all: 'as All sessions’ rule says', paused: 'agents are paused' }[d.by];
    const fallbackWord = ability === 'spawn' ? 'Ask first' : 'Allowed';
    return h('div', { class: 'perms-row ' + d.decision },
      h('div', { class: 'perms-what' }, h('b', {}, what), h('span', { class: 'dim' }, by ? `${help} Now: ${RELAY_CHOICE[d.decision].toLowerCase()}, ${by}.` : help)),
      segChoice(own, [['allow', 'Allowed', ''], ['ask', own === 'ask' && d.by === null ? fallbackWord : 'Default', 'As the rules above say'], ['deny', 'Not allowed', '']],
        (v) => setControlRule(ability, s.id, v), `${s.name}: ${what.toLowerCase()}`));
  };
  const children = state.sessions.filter((c) => c.startedBy === s.id);
  return [
    row('spawn', 'Start sessions', s.startedBy ? 'It was started by another session, so it goes only by this rule: with none, you’re asked.' : 'With no rule, you’re asked each time.'),
    row('answer', 'Answer its sessions’ permission prompts', 'Approve or decline what the sessions it started ask to do. With no rule, it may.'),
    row('close', 'Close its sessions', 'Remove the sessions it started once their work is done (their conversations are kept, and a worktree made for one stays). With no rule, it may.'),
    children.length > 0 && h('div', { class: 'perms-row dim' }, `It started: ${children.map((c) => c.name).join(', ')}`),
  ];
}

/** All sessions' and each project's rules for starting sessions and answering their prompts. */
function permsControlGlobal() {
  const row = (ability, scope, what, fallback) => h('div', { class: 'perms-row ' + (controlRule(ability, scope) === 'ask' ? fallback : controlRule(ability, scope)) },
    h('div', { class: 'perms-what' }, h('b', {}, what)),
    segChoice(controlRule(ability, scope), [['allow', 'Allowed', ''], ['ask', fallback === 'ask' ? 'Ask first' : 'Default', ''], ['deny', 'Not allowed', '']],
      (v) => setControlRule(ability, scope, v), what));
  return h('section', { class: 'perms-card' },
    h('header', {}, h('b', {}, 'Agents starting sessions'), h('span', { class: 'dim' }, 'An agent can start sessions of its own and drive them. Its own rule (on its card) comes first, then its project’s, then these.')),
    row('spawn', '*', 'All sessions: starting sessions', 'ask'),
    row('answer', '*', 'All sessions: answering their sessions’ permission prompts', 'allow'),
    row('close', '*', 'All sessions: closing the sessions they started', 'allow'),
    ...state.projects.flatMap((p) => [
      row('spawn', 'project:' + p.id, `${p.name}: starting sessions`, controlRule('spawn', '*') === 'ask' ? 'ask' : controlRule('spawn', '*')),
      row('answer', 'project:' + p.id, `${p.name}: answering their sessions’ prompts`, controlRule('answer', '*') === 'ask' ? 'allow' : controlRule('answer', '*')),
      row('close', 'project:' + p.id, `${p.name}: closing the sessions they started`, controlRule('close', '*') === 'ask' ? 'allow' : controlRule('close', '*')),
    ]));
}

/** The Pause button on the Permissions view's toolbar. */
function renderPermsPause() {
  const b = $('#permsPause');
  if (!b) return;
  b.classList.toggle('active', relay.paused);
  b.setAttribute('aria-pressed', String(relay.paused));
  b.textContent = relay.paused ? 'Agents paused: resume' : 'Pause agents';
  b.title = relay.paused ? 'Sessions can’t message, start or drive each other until you resume' : 'Stop every session messaging, starting or driving another, whatever the rules say, until you resume';
}
$('#permsPause')?.addEventListener('click', () => setRelayPaused(!relay.paused));

/** A session as plugins allowed to see sessions are told it. status is statusClass's: exited, asking (needs your answer), attention (finished, waiting for you), working or running (idle). */
const pluginSessionInfo = (s) => ({
  id: s.id, name: s.name, project: groupOf(s) === UNKNOWN ? null : projectName(groupOf(s)), directory: s.directory,
  worktree: s.git?.isRepo ? s.git.root : null, status: statusClass(s), open: isOpen(s),
});

/**
 * A plugin's request { requestId, name, … }; the answer is response { requestId, result } or { requestId, error }.
 * With "sessions" access:
 *   sessions            → every session (see pluginSessionInfo)
 *   activity { ids, have } → what Claude did in each: [{ id, found, conversation, version, from, events }], events
 *                          from `from` on ({ t, k, file, text, ok, q, ctx, out }; see ActivityReader). have: id → { conversation,
 *                          version } that the plugin already has, so only what's new comes back
 *   folders { sessionId } → { root, folders: [{ name, files }] }, the session's repository's top-level folders, or null
 *   showSession { sessionId } → opens the session, as clicking its tab would
 *   showPrompt { sessionId, at, index, text } → opens the session's Conversation tab at the prompt sent at `at` (ISO time;
 *                          `index`, its number among the prompts, is the fallback): Claude's full-screen mode keeps no
 *                          terminal scrollback, so the conversation is where a prompt can be jumped to. { index }
 * With "ask" access (and "sessions"):
 *   ask { question, ids, history } → { answer, writer, sessions }: Claude run headless with no tools (or, when Claude
 *                          isn't installed, another agent installed, once the person says yes to it; writer names it) answers the question from the conversations of the sessions named; history is earlier
 *                          [{ question, answer }] of the same chat, so a follow-up makes sense
 * Any plugin, with no access asked for:
 *   getData → what it last saved with setData, or null
 *   setData { data } → keeps data (any JSON, up to 5 MB) for it alone, in place of what it kept; null removes it
 * Nothing lets a plugin type into a session: what it has to say reaches an agent as a message from it ("message").
 */
async function pluginRequest(p, m) {
  // Its own data (PluginData.cs): kept for it alone, so asking for it needs no access you allow.
  if (m.name === 'getData') return (await request('plugins.data.get', { id: p.id })).data ?? null;
  if (m.name === 'setData') { await request('plugins.data.set', { id: p.id, data: m.data ?? null }); return true; }
  // A session hidden from the plugin is, to it, a session that doesn't exist.
  const sees = (id) => state.byId.has(id) && pluginSeesSession(p.id, id);
  const sessionArg = () => {
    if (!sees(m.sessionId)) throw new Error('There is no such session.');
    return state.byId.get(m.sessionId);
  };
  const NEEDS = { sessions: 'sessions', activity: 'sessions', folders: 'sessions', showSession: 'sessions', showPrompt: 'sessions', messageTargets: 'message', sendMessage: 'message', readMessages: 'message', ask: 'ask' };
  const kind = NEEDS[m.name];
  if (!kind) throw new Error(`There is no request "${m.name}".`);
  if (!p.access.includes(kind)) throw new Error(`Its plugin.json doesn't ask for "${kind}" access.`);
  if (!await pluginAllowed(p, kind)) throw new Error(`It isn't allowed to ${PLUGIN_ACCESS[kind].verb}.`);
  switch (m.name) {
    case 'sessions': return state.sessions.filter((s) => sees(s.id)).map(pluginSessionInfo);
    case 'activity': {
      const ids = (Array.isArray(m.ids) ? m.ids : []).filter((id) => typeof id === 'string' && sees(id)).slice(0, 100);
      const have = m.have && typeof m.have === 'object' ? m.have : {};
      return request('plugins.activity', { ids, have: Object.fromEntries(ids.filter((id) => have[id]).map((id) => [id, { conversation: String(have[id].conversation ?? ''), version: Number(have[id].version) || 0 }])) });
    }
    case 'folders': {
      const s = sessionArg();
      return s.git?.isRepo ? request('plugins.folders', { id: s.id }) : null;
    }
    case 'showSession': {
      const s = sessionArg();
      showTerminalDoc();
      expand(s.id);
      return null;
    }
    // Messages, through the relay as "plugin:<its id>" (the host checks again that it may, and which sessions it sees).
    case 'messageTargets': return request('relay.pluginTargets', { plugin: p.id });
    case 'sendMessage': {
      const text = typeof m.text === 'string' ? m.text : '';
      const to = typeof m.to === 'string' ? m.to : '';
      if (!state.byId.has(to) || !pluginSeesSession(p.id, to)) throw new Error('There is no such session.');
      return request('relay.pluginSend', { plugin: p.id, to, text, replyTo: typeof m.replyTo === 'string' ? m.replyTo : null });
    }
    case 'readMessages': return request('relay.pluginRead', { plugin: p.id });
    case 'showPrompt': {
      // Claude's full-screen mode keeps no terminal scrollback, so the prompt is shown in the session's Conversation tab,
      // found by when it was sent (the plugin's time comes from the same transcript), else by its number.
      const s = sessionArg();
      const at = typeof m.at === 'string' ? Date.parse(m.at) : NaN;
      if (!s.convFull) await loadConversation(s, true);
      const turns = s.convFull?.turns ?? [];
      if (!turns.length) throw new Error('There is no conversation to show for that session.');
      let i = Number.isFinite(at) ? turns.findIndex((t) => t.time && Math.abs(Date.parse(t.time) - at) < 5000) : -1;
      if (i < 0 && Number.isInteger(m.index) && turns[m.index]) i = m.index;
      if (i < 0) i = turns.length - 1;
      openConversation(s, i);
      return { index: i };
    }
    case 'ask': {
      if (!p.access.includes('sessions') || !await pluginAllowed(p, 'sessions')) throw new Error('Asking about sessions needs "sessions" access as well.');
      const question = typeof m.question === 'string' ? m.question.trim().slice(0, 4000) : '';
      if (!question) throw new Error('There is no question.');
      const ids = (Array.isArray(m.ids) ? m.ids : []).filter((id) => typeof id === 'string' && sees(id)).slice(0, 50);
      if (!ids.length) throw new Error('There are no sessions to ask about.');
      const history = (Array.isArray(m.history) ? m.history : []).slice(-8)
        .filter((x) => x && typeof x.question === 'string' && typeof x.answer === 'string')
        .map((x) => ({ question: x.question.slice(0, 4000), answer: x.answer.slice(0, 4000) }));
      const about = ids.map((id) => { const i = pluginSessionInfo(state.byId.get(id)); return { id, name: i.name, project: i.project, status: i.status }; });
      // No Claude Code: another agent answers only if you say yes, to this question, shown as the host will send it (with
      // characters that don't show written out). The plugin's history isn't sent to it, so what you see is all it's asked.
      const res = await withConsent('plugin:' + p.id,
        (allow) => request('plugins.ask', { plugin: p.id, question, history: allow ? [] : history, sessions: about, allow }),
        ({ name, tools, question: shown }) => ({
          title: `Let ${name} answer ${p.title}?`, body: consentQuestionBody(p, name, tools, shown, about), ok: `Let ${name} answer`,
        }));
      if (res === CONSENT_NO) throw new Error('You didn’t let an agent other than Claude answer.');
      if (res === CONSENT_BUSY) throw new Error('Another of its questions is waiting for your answer: ask again after that.');
      if (res === CONSENT_QUIET) throw new Error('You said no to its last question in the past minute, so you weren’t asked again.');
      return res;
    }
  }
}

/**
 * What the dialog asking whether `name` may answer a plugin's question says: what that agent can do, the whole question, and the
 * sessions it's about. Nothing else goes to the agent: not the plugin's earlier questions and answers.
 */
function consentQuestionBody(p, name, tools, question, about) {
  return [
    h('p', {}, `${p.title} asks about your sessions. Claude Code, which answers with no tools at all, isn’t installed.`),
    h('p', {}, tools
      ? `${name} would answer instead, over the sessions’ conversations, with its tools on: it could read or change your files, or run commands, and the plugin sees what it answers.`
      : `${name} would answer instead, over the sessions’ conversations. It can read any file you can (your SSH keys, say), and the plugin sees what it answers.`),
    h('p', {}, `Its question, all of it, about ${about.map((x) => x.name).join(', ')}:`),
    h('blockquote', { class: 'consent-question' }, question),
    h('p', {}, 'Nothing else from the plugin goes with it: its earlier questions and answers are left out. You’re asked for each question.'),
  ];
}

// What a plugin asks for its own tab, and its requests. Only its own frame is listened to, so it can't speak for
// another plugin (and the host keeps each plugin's frame on its own address), and only while its own page is in it
// (see pluginFrame): what comes before its page has loaded waits for that load, and goes if the load isn't its page.
addEventListener('message', (e) => {
  const id = [...pluginFrames].find(([, f]) => f.frame.contentWindow === e.source)?.[0];
  if (!id || typeof e.data?.type !== 'string') return;
  const f = pluginFrames.get(id);
  if (f.stopped) return;
  if (!f.ready) { if (f.early.length < 100) f.early.push(e.data); return; }
  pluginMessage(id, f, e.data);
});

function pluginMessage(id, f, data) {
  const old = data.type.startsWith(OLD_PLUGIN_PREFIX);
  const m = old ? { ...data, type: 'llamatree:' + data.type.slice(OLD_PLUGIN_PREFIX.length) } : data;
  if (m.type === 'llamatree:request') {
    const p = pluginById(id), frame = f.frame, page = f.page;
    // Answered under the name it asked by, once, and only to the page that asked: not one loaded since.
    const reply = (answer) => {
      if (pluginFrames.get(id) !== f || !f.ready || f.page !== page) return;
      frame.contentWindow?.postMessage({ type: (old ? OLD_PLUGIN_PREFIX : 'llamatree:') + 'response', requestId: m.requestId, ...answer }, '*');
    };
    pluginRequest(p, m).then((result) => reply({ result: result ?? null }), (err) => reply({ error: err.message }));
    return;
  }
  if (m.type === 'llamatree:open') {
    movePlugin(id, m.placement, m.state);
    return;
  }
  if (m.type === 'llamatree:badge') {
    const n = Math.floor(Number(m.count));
    f.badge = n > 0 ? { count: Math.min(n, 999) } : m.dot === true ? { dot: true } : null;
  } else if (m.type === 'llamatree:title') {
    const t = typeof m.title === 'string' ? m.title.replace(/\s+/g, ' ').trim().slice(0, 60) : '';
    f.title = t || null;
  } else return;
  renderPluginTab(id);
}

// Side panel plugins kept from last time show once the folder has been read.
loadPlugins().then(() => renderGit());
request('relay.state').then(relayChanged).catch(() => {});
request('control.state').then(controlChanged).catch(() => {});
loadThemes();

// ------------------------------------------------------------------ boot

$('#btnGrid').innerHTML = icon('grid');
$('#btnGit').innerHTML = icon('panel');
$('#btnGitMenu').innerHTML = icon('chevD');
$('#btnAdd').innerHTML = icon('plus') + '<span>New Session</span>';
$('#gitRefresh').innerHTML = icon('refresh');
$('#gitHide').innerHTML = icon('close');
$('#diffPrev').innerHTML = icon('up');
$('#diffNext').innerHTML = icon('down');
$('#diffWs').innerHTML = icon('whitespace');
$('#diffOpenFile').innerHTML = icon('openFile');

$('#btnGrid').addEventListener('click', () => { showTerminalDoc(); collapse(); });
$('#btnGit').addEventListener('click', toggleGit);
$('#btnGitMenu').addEventListener('click', sidePanelMenu);
// Not addEventListener('click', showAddDialog): the click event would arrive as its `mode` argument.
$('#btnAdd').addEventListener('click', () => showAddDialog());
$('#btnAddEmpty').addEventListener('click', () => showAddDialog());
$('#btnResumeEmpty').addEventListener('click', () => showAddDialog('resume'));
$('#btnOpenPicked').addEventListener('click', () => openWelcomePicked());

makeScrollable($('#projectTabs'));
makeScrollable($('#sessionTabs'));
makeScrollable($('#docTabs'), 'doc');
$('#docTabs').parentElement.append(h('div', { id: 'docTools' }));   // the title bar's buttons, in Left (see applyNavLayout)

/** Moves `id` before or after `targetId` in a list of ids. */
function moveId(ids, id, targetId, before) {
  const rest = ids.filter((x) => x !== id);
  const at = rest.indexOf(targetId);
  rest.splice(before ? at : at + 1, 0, id);
  return rest;
}

/** Moves a session into another project (UNKNOWN: none), last among that project's sessions. */
function moveToProject(s, projectId) {
  const ids = [...state.sessions.filter((x) => x !== s).map((x) => x.id), s.id];
  state.sessions = ids.map((x) => state.byId.get(x));
  post({ type: 'reorder', ids });
  s.project = projectId === UNKNOWN ? null : projectId;   // shown at once; the host's reply confirms it
  request('updateSession', { id: s.id, project: s.project ?? '' }).catch((e) => toast(e.message, true));
  applyProjectFilter();
  if (state.hiddenProjects.has(projectId)) {
    toast(`"${s.name}" moved to ${projectName(projectId)}, which is hidden; show it to see the session.`);
  }
}

// Session tabs: dropping into another project's group moves the session into that project, at that spot. Dropping one
// on a project (its tab or row, or its group's name in the tab row), Unknown included, moves it there too, even when
// none of that project's sessions are showing to drop beside.
const sessionDrag = {
  item: '.session-tab',
  into: {
    at: (id, x, y) => document.elementFromPoint(x, y)?.closest('.project-tab[data-id], .session-group-label[data-project]') ?? null,
    where: (id, el) => (el.dataset.id ?? el.dataset.project) === groupOf(state.byId.get(id)),
    drop: (id, el) => moveToProject(state.byId.get(id), el.dataset.id ?? el.dataset.project),
  },
  onDrop: (id, targetId, before) => {
    const s = state.byId.get(id), target = state.byId.get(targetId);
    const ids = moveId(state.sessions.map((x) => x.id), id, targetId, before);
    state.sessions = ids.map((x) => state.byId.get(x));
    post({ type: 'reorder', ids });
    if (groupOf(s) !== groupOf(target)) {
      s.project = projectOf(target)?.id ?? null;   // shown at once; the host's reply confirms it
      request('updateSession', { id, project: s.project ?? '' }).catch((e) => toast(e.message, true));
    }
    // Dropped among the pinned tabs it's pinned, among the others unpinned (as a browser's tabs): it takes after the
    // tab it was dropped beside, so it stays where it was put instead of going back to its own side.
    if (s.pinned !== target.pinned) {
      s.pinned = target.pinned;   // shown at once; the host's reply confirms it
      pinSession(s, s.pinned);
    }
    applyProjectFilter();
  },
};

// Project tabs; Unknown isn't draggable and stays last, so a drop beside it goes at the end of the real projects.
const projectDrag = {
  item: '.project-tab',
  canDrag: (id) => id !== UNKNOWN,
  onDrop: (id, targetId, before) => {
    const ids = state.projects.map((p) => p.id);
    const ordered = targetId === UNKNOWN ? moveId(ids, id, ids[ids.length - 1], false) : moveId(ids, id, targetId, before);
    request('projects.reorder', { ids: ordered }).catch((e) => toast(e.message, true));
  },
};
enableTabDrag($('#sessionTabs'), sessionDrag);
enableTabDrag($('#projectTabs'), projectDrag);
// The same down the left: each looks only for its own kind of row, so the two share the list.
enableTabDrag($('#navList'), { ...sessionDrag, axis: 'y' });
enableTabDrag($('#navList'), { ...projectDrag, axis: 'y' });
// The side-by-side views' tabs reorder among themselves.
enableTabDrag($('#sessionTabs'), { item: '.view-tab', onDrop: moveView });
enableTabDrag($('#navList'), { item: '.view-tab', onDrop: moveView, axis: 'y' });

// ------------------------------------------------------------------ where projects and sessions go

const NAV_LAYOUTS = [
  { id: 'top', label: 'Projects and sessions across the top' },
  { id: 'hybrid', label: 'Projects on the left, sessions across the top' },
  { id: 'left', label: 'Projects and sessions on the left' },
];

/**
 * Applies the layout: Top keeps the two rows of tabs; Hybrid drops the projects row for the bar down the left (see
 * renderNav), and the buttons that row held join the title bar, All sessions first and the version and theme last.
 * Left drops the title bar too, with no session tabs left in it: All sessions and New Session go to the bar down the
 * left (renderNav puts them there), and the rest to the end of the tab row above the terminals (#docTools).
 */
function applyNavLayout(render = true) {
  const top = state.navLayout === 'top', left = state.navLayout === 'left';
  document.body.dataset.nav = state.navLayout;
  document.body.classList.toggle('no-nav-branches', !state.navBranches);
  // In Left the tab row runs across the side panel too (a grid row of #main), so these stay put as it opens and closes.
  const docRow = $('#docTools').parentElement;
  if (left) $('#main').prepend(docRow);
  else $('#stage').prepend(docRow);
  if (left) $('#docTools').append($('#btnUpdate'), $('#pluginButtons'), $('#appVersion'), $('#btnGit').parentElement, $('#btnTheme'));
  else {
    $('#titlebar').append($('#btnUpdate'), $('#btnAdd'), $('#btnGit').parentElement, $('#pluginButtons'));   // as index.html has them
    const row = top ? $('#projectBar') : $('#titlebar');
    row.prepend($('#btnGrid'));
    row.append($('#appVersion'), $('#btnTheme'));
  }
  placeFindBox();
  $('#navBar').style.width = state.navWidth + 'px';
  if (render) applyProjectFilter();   // redraws both bars, and the empty grid's hint says where the projects are
}

function setNavLayout(id) {
  state.navLayout = id;
  store.set('navLayout', id);
  applyNavLayout();
}

const navLayoutItems = () => [
  { header: 'Layout' },
  ...NAV_LAYOUTS.map((l) => ({ label: l.label, checked: state.navLayout === l.id, action: () => setNavLayout(l.id) })),
  // With the sessions down the left, their branches can go (a row each, rather than two).
  // Across the top, projects can be tabs (a click shows only that one) rather than filters to tick.
  state.navLayout === 'top' && '-',
  state.navLayout === 'top' && { label: 'Projects as tabs', checked: state.projectTabs, action: () => setProjectTabs(!state.projectTabs) },
  state.navLayout === 'left' && '-',
  state.navLayout === 'left' && { label: 'Show branches', checked: state.navBranches, action: () => setNavBranches(!state.navBranches) },
].filter(Boolean);

function setNavBranches(on) {
  state.navBranches = on;
  store.set('navBranches', on);
  document.body.classList.toggle('no-nav-branches', !on);
}

applyNavLayout(false);   // the bars are filled once the sessions arrive

// Right-click on a bar's free space offers the layouts (a tab's own right-click has its menu).
for (const bar of [$('#projectBar'), $('#titlebar'), $('#navBar')]) {
  bar.addEventListener('contextmenu', (e) => {
    if (e.target.closest('button, .project-tab, .session-tab')) return;
    e.preventDefault();
    showMenu(e.clientX, e.clientY, navLayoutItems());
  });
}

// The bar down the left's width: dragged like the side panel's (its terminals refit as #termPane resizes).
(() => {
  const sp = $('#navSplitter');
  sp.addEventListener('mousedown', (e) => {
    e.preventDefault();
    sp.classList.add('dragging');
    const startX = e.clientX, startW = state.navWidth;
    const move = (ev) => {
      state.navWidth = Math.max(160, Math.min(480, innerWidth - 400, startW + (ev.clientX - startX)));
      $('#navBar').style.width = state.navWidth + 'px';
    };
    const up = () => {
      sp.classList.remove('dragging');
      store.set('navWidth', state.navWidth);
      removeEventListener('mousemove', move);
      removeEventListener('mouseup', up);
    };
    addEventListener('mousemove', move);
    addEventListener('mouseup', up);
  });
})();

// Diff tabs. The Terminal tab stays first, but can be dragged to a side of the area like them.
enableTabDrag($('#docTabs'), {
  item: '.doc-tab',
  fixed: (key) => key === 'terminal',
  onDrop: (key, targetKey, before) => {
    const order = moveId(docs.tabs.map((t) => t.key), key, targetKey, before);
    docs.tabs.sort((a, b) => order.indexOf(a.key) - order.indexOf(b.key));
    renderDocTabs();
  },
  outside: {
    over: (key, x, y) => {
      if (panelHint(key, x, y)) { dockHint(null); return 'panel'; }
      // Side by side, a tab isn't put beside the terminals (a session's takes its own pane): nowhere to drop it but the row.
      if (sideBySide()) { dockHint(null); return null; }
      return dockHint(key, x, y);
    },
    drop: (key, dir) => (dir === 'panel' ? movePlugin(docs.tabs.find((t) => t.key === key).pluginId, 'panel', null)
      : key === 'terminal' ? splitTerminal(dir) : splitDoc(key, dir || null)),
  },
});

/** Whether a plugin's tab dragged to (x, y) is over the side panel, where it can go instead; shows that, or hides it. */
const panelDropHint = h('div', { class: 'dock-hint labelled', hidden: true }, 'In the side panel');
document.body.append(panelDropHint);
function panelHint(key, x, y) {
  const t = key && docs.tabs.find((d) => d.key === key);
  const r = $('#dockGroups').getBoundingClientRect();
  const over = isPluginTab(t) && state.gitVisible && x >= r.left && x <= r.right && y >= r.top && y <= r.bottom;
  panelDropHint.hidden = !over;
  if (over) Object.assign(panelDropHint.style, { left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', height: r.height + 'px' });
  return over;
}

/**
 * Where a tab dragged into the area would go: near an edge puts it on that side of the terminal, anywhere else on its
 * own ('' then). Shows that place, or hides it for key null. A Project tab only goes on its own.
 */
function dockHint(key, x, y) {
  const hint = $('#dockHint');
  const r = $('#docArea').getBoundingClientRect();
  const term = key === 'terminal';
  const t = term ? terminalPartner() : key && docs.tabs.find((d) => d.key === key);
  if (!t || x < r.left || x > r.right || y < r.top || y > r.bottom) { hint.hidden = true; return null; }
  const rx = (x - r.left) / r.width, ry = (y - r.top) / r.height;
  // How far into each edge's band (its outer 40%) the pointer is; the deepest wins.
  const [edge, depth] = Object.entries({ left: 0.4 - rx, right: rx - 0.6, top: 0.4 - ry, bottom: ry - 0.6 }).sort((a, b) => b[1] - a[1])[0];
  const dir = canSplit(t) && depth > 0 ? edge : '';
  // The part the dragged tab would take: a file tab what the terminal leaves it, the terminal its own share.
  const inset = { left: '0', top: '0', right: '0', bottom: '0' };
  if (dir) inset[DOCK_SIDES[dir].across] = (term ? 1 - docs.at : docs.at) * 100 + '%';
  Object.assign(hint.style, inset);
  hint.textContent = !dir ? 'On its own' : term ? TERMINAL_SIDES[dir] : DOCK_SIDES[dir].label;
  hint.hidden = false;
  return dir;
}

/** The terminal dragged to a side (a DOCK_SIDES key): the file tab goes across from it. '' shows it on its own. */
const TERMINAL_SIDES = { right: 'Terminal on the right', left: 'Terminal on the left', top: 'Terminal on top', bottom: 'Terminal below' };

/** The file tab the terminal shares the area with: the one on screen, else the last one open. */
const terminalPartner = () => [shownDoc(), ...shownTabs().reverse()].find(canSplit) || null;

function splitTerminal(dir) {
  const t = terminalPartner();
  if (dir && t) splitDoc(t.key, DOCK_SIDES[dir].across);
  else docs.side = null;
  showTerminalDoc();
}

$('#docTabs').addEventListener('contextmenu', (e) => {
  if (e.target.closest('.doc-tab.terminal')) {
    e.preventDefault();
    const partner = !sideBySide() && terminalPartner();   // side by side, nothing goes beside the terminals
    if (!partner) return;
    const split = sideTab() && docs.side === partner.key;
    showMenu(e.clientX, e.clientY, [
      { header: 'Beside ' + (isConvTab(partner) ? 'the Conversation' : isReviewTab(partner) ? `the review of ${partner.name}` : isPluginTab(partner) ? pluginCaption(partner.pluginId) : partner.spec.path.split('/').pop()) },
      ...Object.entries(TERMINAL_SIDES).map(([dir, label]) => ({
        label, checked: !!split && DOCK_SIDES[docs.dir].across === dir, action: () => splitTerminal(dir),
      })),
      { label: 'On its own', checked: !split, action: () => splitTerminal('') },
    ]);
    return;
  }
  const el = e.target.closest('.doc-tab');
  const t = el && docs.tabs.find((d) => d.key === el.dataset.id);
  if (!t) return;
  e.preventDefault();
  const beside = docs.side === t.key;
  const dockable = canSplit(t) && !sideBySide();   // side by side, a tab takes its session's pane instead
  showMenu(e.clientX, e.clientY, [
    ...Object.entries(DOCK_SIDES).map(([dir, side]) => dockable && { label: side.label, checked: beside && docs.dir === dir, action: () => splitDoc(t.key, dir) }),
    dockable && { label: 'On its own', checked: !beside, action: () => splitDoc(t.key, null) },
    dockable && '-',
    isPluginTab(t) && { label: 'Move to the side panel', action: () => movePlugin(t.pluginId, 'panel', null) },
    isPluginTab(t) && '-',
    { label: 'Close', kbd: 'Ctrl+W', action: () => closeDoc(t.key) },
  ]);
});

// While split, the side you click or tab into has your attention (see attend).
for (const id of ['#diffDoc', '#convDoc', '#pluginDoc', '#permsDoc', '#galleryDoc', '#reviewDoc']) {
  for (const type of ['pointerdown', 'focusin']) $(id).addEventListener(type, () => attend(docs.side), true);
}
for (const type of ['pointerdown', 'focusin']) $('#termPane').addEventListener(type, () => attend('terminal'), true);

// The divider between the terminal and the tab beside it; double-click evens them up.
(() => {
  const sp = $('#docSplitter');
  const set = (at) => {
    docs.at = Math.max(0.2, Math.min(0.8, at));
    applySplit();
  };
  sp.addEventListener('pointerdown', (e) => {
    if (e.button !== 0) return;
    e.preventDefault();
    sp.setPointerCapture(e.pointerId);   // keeps the moves coming over a plugin's frame too
    sp.classList.add('dragging');
    const move = (ev) => {
      const r = $('#docArea').getBoundingClientRect();
      set({
        right: (ev.clientX - r.left) / r.width, left: (r.right - ev.clientX) / r.width,
        bottom: (ev.clientY - r.top) / r.height, top: (r.bottom - ev.clientY) / r.height,
      }[docs.dir]);
    };
    const up = () => {
      sp.classList.remove('dragging');
      store.set('docSplitAt', docs.at);
      sp.removeEventListener('pointermove', move);
      sp.removeEventListener('lostpointercapture', up);
    };
    sp.addEventListener('pointermove', move);
    sp.addEventListener('lostpointercapture', up);
  });
  sp.addEventListener('dblclick', () => { set(0.5); store.set('docSplitAt', docs.at); });
})();

applyGitVisibility();
applyDiffOptions();
document.fonts.ready.then(() => post({ type: 'ready' }));
