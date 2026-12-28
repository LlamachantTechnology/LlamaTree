// What the "Start an engineering run" dialog works out that isn't about the page: its check rows, each known by an id
// of its own; the message it sends to start a run; and what it says of the limits before Start is pressed. Kept apart
// from app.js so it can be run without a window: tests/web/engineering-checks.test.js does (node --test tests/web/engineering-checks.test.js).
// The host reads the message with EngineeringBoard.Start, and tells the dialog the limits (AppHost.EngineeringMessage).
(function (root) {
  'use strict';

  let made = 0;

  /** An id for a new row: nothing to do with what the row says or where it stands, and not one any other row has. */
  function newId() {
    made += 1;
    return 'r' + Date.now().toString(36) + '-' + made.toString(36) + Math.floor(Math.random() * 1679616).toString(36);
  }

  /**
   * A check row: its command, whether it is a plain command or there to run tests (kind: 'command', 'tests', or '' to
   * leave it to LlamaTree), how its tests are known (counted: '', 'trx', 'junit', 'names' or 'count'), what was typed
   * for each way of knowing them (values, so a report's place isn't lost by looking at another way and coming back),
   * and the fewest tests it must run.
   */
  function newRow(line = '', id = newId()) {
    return { id, line, kind: '', counted: '', values: {}, min: 1 };
  }

  /** Rows for commands pasted a line each. Lines that read the same are rows of their own. */
  function rowsFromLines(text) {
    return String(text ?? '').split('\n').map((l) => l.trim()).filter(Boolean).map((l) => newRow(l));
  }

  /**
   * The rows with one of them changed, by its id. patch may hold line, kind, counted, min, and value: what is typed for
   * the way its tests are known now (after counted in the same patch, if any). Nothing else about the row, and no
   * other row, changes: two rows with the same command don't share anything.
   */
  function edit(rows, id, patch) {
    return rows.map((row) => {
      if (row.id !== id) return row;
      const { value, ...rest } = patch;
      const next = { ...row, ...rest, values: { ...row.values } };
      if (value !== undefined) next.values[next.counted] = value;
      return next;
    });
  }

  /** The rows with one moved up (by -1) or down (by 1). Its settings go with it. */
  function move(rows, id, by) {
    const from = rows.findIndex((r) => r.id === id);
    const to = from + by;
    if (from < 0 || to < 0 || to >= rows.length) return rows;
    const next = rows.slice();
    next.splice(to, 0, next.splice(from, 1)[0]);
    return next;
  }

  function remove(rows, id) {
    return rows.filter((r) => r.id !== id);
  }

  /** A row with what was set for knowing its tests cleared: for one the host says doesn't fit together. Its command and kind stay. */
  function clearSettings(row) {
    return { ...row, counted: '', values: {}, min: 1 };
  }

  /**
   * A row with the host's suggestion taken (EngineeringBoard.Suggest: { report, path, line }): its command becomes
   * the suggested one, which is the person's own with arguments added, and its tests are known from that report.
   */
  function takeSuggestion(row, suggest) {
    return { ...row, line: suggest.line, kind: 'tests', counted: suggest.report, values: { ...row.values, [suggest.report]: suggest.path } };
  }

  /** A row as it is sent: everything set for it, so the host can say what doesn't fit rather than the dialog leaving it out. */
  function sentRow(row) {
    return { id: row.id, line: row.line.trim(), kind: row.kind, counted: row.counted, value: row.values[row.counted] ?? '', min: row.min };
  }

  /** The rows that have a command, as they are sent. */
  function sentRows(rows) {
    return rows.filter((r) => r.line.trim().length > 0).map(sentRow);
  }

  /** What the host said of each row (engineering.checks), by the row's id: never by its command, which another row may share. */
  function described(found) {
    return new Map((found ?? []).filter((c) => c.id != null).map((c) => [c.id, c]));
  }

  /**
   * The message that starts a run ("engineering.start"), from what the dialog holds: the session that leads (id), the
   * goal, who writes and how many of them (writers), how many of the run's sessions may have a task at once (atOnce),
   * how long a task may take (taskMinutes), who reviews, the constraints a line each, the checks row by row, what the
   * checks can't share, how long a check may take, and whether writers take their next task themselves.
   */
  function startMessage(form) {
    return {
      id: form.session, goal: form.goal, writer: form.writer, writers: form.writers, atOnce: form.atOnce, taskMinutes: form.taskMinutes,
      reviewer: form.reviewer, reviewer2: form.reviewer ? form.reviewer2 : '',
      constraints: form.constraints, checkSteps: sentRows(form.rows), shared: form.shared, checkMinutes: form.checkMinutes, workersChoose: form.workersChoose,
    };
  }

  const plural = (n, one, many) => n + ' ' + (n === 1 ? one : many);

  /**
   * Where the constraints stand against the two limits the host holds to (limits.constraints lines, limits.constraint
   * characters a line), as the host counts them: a line each, empty lines left out, spaces at the ends not counted.
   * over: Start would be refused. near: it is close. text says which, with the numbers.
   */
  function constraintState(text, limits) {
    const max = limits?.constraints ?? 20;
    const longest = limits?.constraint ?? 500;
    const lines = String(text ?? '').split('\n').map((l) => l.trim()).filter(Boolean);
    const tooLong = lines.map((l, i) => ({ line: i + 1, length: l.length })).filter((l) => l.length > longest);
    const over = lines.length > max || tooLong.length > 0;
    const nearlyLong = lines.map((l, i) => ({ line: i + 1, length: l.length })).filter((l) => l.length <= longest && l.length > longest * 0.9);
    const near = !over && (lines.length >= max - 2 || nearlyLong.length > 0);
    const parts = [`${lines.length} of ${max} constraints, a line each, each up to ${longest} characters.`];
    if (lines.length > max) parts.push(`This is ${lines.length - max} too many: LlamaTree won’t start the run rather than leave one out. Put some together.`);
    else if (lines.length >= max - 2 && lines.length > 0) parts.push(lines.length === max ? 'No more fit.' : `${plural(max - lines.length, 'more fits', 'more fit')}.`);
    for (const l of tooLong) parts.push(`Line ${l.line} is ${l.length} characters: LlamaTree won’t start the run rather than cut it. Shorten it, or split it over two lines.`);
    if (!over) for (const l of nearlyLong) parts.push(`Line ${l.line} is ${l.length} characters, close to the most a line can be.`);
    return { count: lines.length, max, longest, tooLong, over, near, text: parts.join(' ') };
  }

  /**
   * The three numbers of how many sessions work at once, kept apart: how many may write (the writer pool), how many
   * of this run's sessions may have a task at the same time and so how many writers that comes to (the lower of the
   * two, as the host gives work out), and the sessions all of this profile's runs share, with how many are free now.
   */
  function concurrency(writers, atOnce, limits) {
    const pool = Math.max(1, Number(writers) || 1);
    const cap = Math.max(1, Math.min(limits?.atOnce ?? 4, Number(atOnce) || 1));
    const effective = Math.min(pool, cap);
    const capacity = limits?.sessions ?? 4;
    const busy = Math.max(0, limits?.sessionsBusy ?? 0);
    const available = Math.max(0, capacity - busy);
    const notes = [];
    if (effective < pool) notes.push(`Only ${effective} of the ${pool} writers work at the same time: the others wait for a turn.`);
    if (cap > pool) notes.push('The rest of that is room for reviewers, who count towards it while they review.');
    if (available < effective) notes.push(available === 0 ? 'No session of this profile is free now, so this run’s tasks wait until one is.' : `Only ${available} of this profile’s sessions ${available === 1 ? 'is' : 'are'} free now, so this run starts with ${available} at work.`);
    return {
      pool, atOnce: cap, effective, capacity, busy, available, warn: effective < pool || available < effective,
      lines: [
        `Writer pool: up to ${plural(pool, 'session', 'sessions')} may write.`,
        `This run at once: ${plural(cap, 'of its sessions', 'of its sessions')} may have a task at the same time, so ${plural(effective, 'writer works', 'writers work')} at once.`,
        `This profile: its runs share ${plural(capacity, 'session', 'sessions')}; ${busy} ${busy === 1 ? 'has' : 'have'} work now, ${available} ${available === 1 ? 'is' : 'are'} free.`,
      ],
      notes,
    };
  }

  const api = { newId, newRow, rowsFromLines, edit, move, remove, clearSettings, takeSuggestion, sentRow, sentRows, described, startMessage, constraintState, concurrency };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.EngineeringChecks = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
