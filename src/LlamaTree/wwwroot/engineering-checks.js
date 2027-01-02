// What the "Start an engineering run" dialog works out that isn't about the page: its check rows, each known by an id
// of its own; the message it sends to start a run; what it says of the limits before Start is pressed, and whether
// Start can be pressed; and which of the host's answers about the rows still hold for what is typed now. Kept apart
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

  /**
   * The rows a repository's suggested checks make (engineering.profile: a kind's checks, each { line, kind, counted,
   * value }): each a row of its own with a new id, set as the suggestion says and nothing more.
   */
  function rowsFromProfile(checks) {
    return (checks ?? []).filter((c) => String(c?.line ?? '').trim().length > 0).map((c) => ({
      ...newRow(String(c.line).trim()), kind: c.kind ?? '', counted: c.counted ?? '', values: c.counted ? { [c.counted]: c.value ?? '' } : {},
    }));
  }

  /** Whether nothing has been typed for the checks yet: suggested checks are put in only then, never over what the person wrote. */
  function untouched(rows) {
    return rows.every((r) => r.line.trim() === '' && r.kind === '' && r.counted === '');
  }

  /**
   * The rows with one made into two (the host's "Split build and test": lines [build, tests]): the build before it, a
   * plain command with an id of its own, and the row itself with the tests' command, keeping its id and everything
   * set for how its tests are known. Unchanged when there is no such row, or not exactly two lines.
   */
  function splitRow(rows, id, lines) {
    if (!Array.isArray(lines) || lines.length !== 2 || !rows.some((r) => r.id === id)) return rows;
    return rows.flatMap((r) => (r.id !== id ? [r] : [{ ...newRow(lines[0]), kind: 'command' }, { ...r, line: lines[1], kind: 'tests' }]));
  }

  /** A row as it is sent: everything set for it, so the host can say what doesn't fit rather than the dialog leaving it out. */
  function sentRow(row) {
    return { id: row.id, line: row.line.trim(), kind: row.kind, counted: row.counted, value: row.values[row.counted] ?? '', min: row.min };
  }

  /** The rows that have a command, as they are sent. */
  function sentRows(rows) {
    return rows.filter((r) => r.line.trim().length > 0).map(sentRow);
  }

  /**
   * What the host said of each row (engineering.checks), by the row's id: never by its command, which another row may
   * share. With rows, only what was said of a row as it reads now (each answer carries the command it is about): an
   * answer about what a row said before it was typed in again is left out, so a suggestion made for the older command
   * can't be taken over the newer one.
   */
  function described(found, rows) {
    const now = rows && new Map(rows.map((r) => [r.id, r.line.trim()]));
    return new Map((found ?? []).filter((c) => c.id != null && (!now || now.get(c.id) === c.line)).map((c) => [c.id, c]));
  }

  /**
   * Which answer from the host is still wanted. sent() numbers a request as it goes out; edited() notes that a row
   * was changed since; current(n) is whether the answer to request n is to be taken: only when no later request went
   * out and nothing was edited after it. Anything else is an answer about rows as they no longer are.
   */
  function requests() {
    let at = 0;
    return { sent: () => ++at, edited: () => { at += 1; }, current: (n) => n === at };
  }

  /**
   * Puts next in parent in place of what it holds, going round one child: stay, which is in parent now, is left where
   * it is in the page and takes the place instead has in next. It is never taken out and put back, which would take the
   * cursor out of a box being typed in and end what is being composed there. False, with nothing touched, when stay
   * isn't in parent or instead isn't in next: the caller then redraws everything.
   */
  function fillAround(parent, next, stay, instead) {
    const at = next.indexOf(instead);
    if (at < 0 || !Array.from(parent.childNodes).includes(stay)) return false;
    for (const child of Array.from(parent.childNodes)) if (child !== stay) child.remove();
    next.forEach((node, i) => {
      if (i < at) parent.insertBefore(node, stay);
      else if (i > at) parent.appendChild(node);
    });
    return true;
  }

  /**
   * The message that starts a run ("engineering.start"), from what the dialog holds: the session that leads (id), the
   * goal, who writes and how many of them (writers), how many of the run's sessions may have a task at once (atOnce),
   * how long a task may take (taskMinutes), who reviews, the constraints a line each, the checks row by row, what the
   * checks can't share, how long a check may take, and whether writers take their next task themselves. And the mode
   * (form.mode: auto, one or team), when the form holds one: a message without it starts a team, as every run was.
   */
  function startMessage(form) {
    // Never made from a limit that has a problem (limitsState gives null for one): the host would refuse it, and nothing else is sent in its place.
    for (const name of Object.keys(defaults)) if (!Number.isInteger(form[name])) throw new Error(`${name} is not a whole number: ${form[name]}`);
    return {
      id: form.session, goal: form.goal, writer: form.writer, writers: form.writers, atOnce: form.atOnce, taskMinutes: form.taskMinutes,
      reviewer: form.reviewer, reviewer2: form.reviewer ? form.reviewer2 : '',
      constraints: form.constraints, checkSteps: sentRows(form.rows), shared: form.shared, checkMinutes: form.checkMinutes, workersChoose: form.workersChoose,
      ...(form.mode ? { mode: modeState(form.mode).mode } : {}),
      // Sent only when it is ticked and someone reviews: the host takes nothing but true for it (EngineeringBoard.Start).
      ...(independentState(form.reviewer, form.independentReview).checked ? { independentReview: true } : {}),
      ...budgetFields(form.tokenBudget, form.budgetMinutes),
      ...acceptanceFields(form.acceptance),
    };
  }

  /**
   * The box that keeps a run's reviews independent, as the dialog holds it: off and unticked while nobody reviews
   * (there is then no review to keep anything from), and otherwise as it was ticked. label and title are its words.
   */
  function independentState(reviewer, ticked) {
    const reviews = String(reviewer ?? '') !== '';
    return {
      disabled: !reviews, checked: reviews && ticked === true,
      label: 'Keep the reviews independent',
      title: reviews
        ? 'While a review of the result is still to come in, nothing goes to a reviewer from the lead or from anyone who wrote: no message, no prompt and no request between tasks. Two reviewers of one result are kept apart from each other either way.'
        : 'Nobody reviews in this run, so there is no review to keep independent. Pick who reviews first.',
    };
  }

  /** What the two boxes that raise a reached budget are for: each is the whole run's budget, held against everything counted since the run began. */
  const raiseBudgetLabels = Object.freeze({
    tokens: 'Token budget for the whole run, held against all the tokens counted since it began; empty for none',
    minutes: 'Time budget in minutes from when the run began; empty for none',
  });

  /** The bounds of a budget, as the host has them (RunBudget). */
  const budgetLimits = { tokensMin: 1000, tokensMax: 100000000000, minutesMin: 1, minutesMax: 10080 };

  /**
   * A run's optional budget as its two boxes hold it: { tokens, minutes } as whole numbers (null: none of that kind),
   * a problem for each box that holds something else, and what is said beside them. Empty is no budget, never nought.
   */
  function budgetState(tokens, minutes) {
    const read = (v, min, max, what) => {
      const typed = String(v ?? '').trim().replace(/[,\s_]/g, '');
      if (typed === '') return { value: null, problem: null };
      const n = /^\d+$/.test(typed) ? Number(typed) : NaN;
      return Number.isSafeInteger(n) && n >= min && n <= max ? { value: n, problem: null }
        : { value: null, problem: `${what} is a whole number from ${min} to ${max}, or left empty for none.` };
    };
    const t = read(tokens, budgetLimits.tokensMin, budgetLimits.tokensMax, 'The token budget');
    const m = read(minutes, budgetLimits.minutesMin, budgetLimits.minutesMax, 'The time budget in minutes');
    const notes = [];
    if (t.value !== null) notes.push('Tokens are counted from what each agent’s own transcript says it used. A session whose agent doesn’t say is outside the count, which is said beside the budget, and is never counted as nothing.');
    if (m.value !== null) notes.push('The time budget is by the clock from when the run begins: the time the run waits for you (a question, a decision, a pause) counts as much as the time it works.');
    if (t.value !== null || m.value !== null) notes.push('When the budget is reached no new work is given out; what is in hand is stopped and kept as a commit, and the run waits for you: raise the budget and carry on, accept what there is, or stop. That is neither a failure nor a pass.');
    return { tokens: t.value, minutes: m.value, problems: { tokens: t.problem, minutes: m.problem }, ok: !t.problem && !m.problem, notes };
  }

  /** The budget as the host reads it at start (EngineeringBoard.Start): sent only where one was chosen, so a run without is sent what it was before. */
  function budgetFields(tokens, minutes) {
    const state = budgetState(tokens, minutes);
    if (!state.ok) throw new Error(state.problems.tokens ?? state.problems.minutes);
    return { ...(state.tokens !== null ? { tokenBudget: state.tokens } : {}), ...(state.minutes !== null ? { budgetMinutes: state.minutes } : {}) };
  }

  /**
   * The decision that raises a reached budget, as the host reads it (AppHost.EngineeringDecision): the budget as it is
   * to be from now, each box a whole number or empty for none, bound to the stop that was on show (budget.stop.seen).
   * Null with a problem when a box holds something else, or nothing was on show to decide on.
   */
  function raiseBudgetMessage(budget, tokens, minutes) {
    const state = budgetState(tokens, minutes);
    if (!budget || !budget.stop || !budget.stop.seen) return { message: null, problem: 'The run isn’t stopped at its budget.' };
    if (!state.ok) return { message: null, problem: state.problems.tokens ?? state.problems.minutes };
    return { message: { action: 'raiseBudget', tokens: state.tokens, minutes: state.minutes, seenBudget: budget.stop.seen }, problem: null };
  }

  /**
   * The examples the result is to be held to, as the host reads them (EngineeringBehaviour.Read): sent only when a
   * command or an example was typed, so a run started without them is sent exactly what it was before. acceptance:
   * { kind, command, files, examples, why }, each as its box holds it.
   */
  function acceptanceFields(acceptance) {
    const text = (v) => String(v ?? '').trim();
    if (!acceptance || (text(acceptance.command) === '' && text(acceptance.examples) === '' && text(acceptance.files) === '')) return {};
    const sent = { acceptanceKind: text(acceptance.kind), acceptanceCommand: text(acceptance.command), acceptanceFiles: text(acceptance.files), acceptanceExamples: text(acceptance.examples) };
    if (text(acceptance.why) !== '') sent.acceptanceWhy = text(acceptance.why);
    return sent;
  }

  const plural = (n, one, many) => n + ' ' + (n === 1 ? one : many);

  /**
   * The three ways a run can have its writers work, as the dialog offers them, a line each. They bound how many write
   * at once and nothing else: the checks, the reviews and what the result is called are the same in all three.
   */
  const modes = Object.freeze([
    Object.freeze({ id: 'auto', name: 'Auto', line: 'One writer. Another is added only where tasks that are ready change different files, sessions are free, and a saving was measured; LlamaTree has no measurements yet, so Auto keeps to one and says why. Pick Team to have several write at once.' }),
    Object.freeze({ id: 'one', name: 'One writer', line: 'One writes at a time, whatever the plan.' }),
    Object.freeze({ id: 'team', name: 'Team', line: 'As many writers at once as the numbers below allow.' }),
  ]);

  /** The mode the dialog has picked when it opens. */
  const defaultMode = 'auto';

  /**
   * What picking a mode does to the dialog: the mode itself (the default for anything that isn’t one of the three),
   * and whether the at-once number can be changed. It bounds the run's sessions for Auto and Team; with one writer it bounds
   * nothing, so its box is off, and note says why.
   */
  function modeState(mode) {
    const picked = modes.some((m) => m.id === mode) ? mode : defaultMode;
    return {
      mode: picked, atOnceDisabled: picked === 'one',
      note: picked === 'one' ? 'One writer at a time: the number at once isn’t used for writers.' : picked === 'auto' ? 'Auto has one writer at work at once until a saving from more is measured, and none is yet: this number bounds the run’s sessions all the same, reviewers included.' : '',
    };
  }

  /**
   * What each limit is when its box is left empty: used both for what the dialog shows and for what it sends, so the
   * two can't differ. They are the host's own for a limit that isn't sent (EngineeringBoard.Start), and
   * tests/web/engineering-start.fixture.json holds both to the same numbers.
   */
  const defaults = Object.freeze({ writers: 1, atOnce: 2, taskMinutes: 45, checkMinutes: 10 });

  /** Each limit as the dialog names it, with the range the host holds it to (limits: what the host told the dialog). */
  function ranges(limits) {
    return {
      writers: { label: 'How many may write', min: 1, max: limits?.writers ?? 3 },
      atOnce: { label: 'At once in this run', min: 1, max: limits?.atOnce ?? 4 },
      taskMinutes: { label: 'Minutes a task may take', min: limits?.taskMinutesMin ?? 5, max: limits?.taskMinutesMax ?? 240 },
      checkMinutes: { label: 'Minutes each check may take', min: 1, max: 120 },
    };
  }

  /**
   * One limit as it was typed. value is the whole number to use, or null with problem saying why there is none: what
   * was typed is not a whole number in the limit's range. Nothing is made into the nearest number that would do, since
   * the host refuses the same (EngineeringBoard.Start). Left empty, it is the default, and note says so. badInput: the
   * box holds something that isn't a number at all, which a number box reports as empty.
   */
  function limit(name, typed, limits, badInput = false) {
    const { label, min, max } = ranges(limits)[name];
    const range = `${label} is a whole number from ${min} to ${max}`;
    if (badInput) return { value: null, problem: `${range}, and what is typed isn’t a number.`, note: null };
    const text = String(typed ?? '').trim();
    if (text === '') return { value: defaults[name], problem: null, note: `Left empty: ${defaults[name]} is used.` };
    const n = Number(text);
    if (!Number.isInteger(n) || n < min || n > max) return { value: null, problem: `${range}, and this says ${text}.`, note: null };
    return { value: n, problem: null, note: null };
  }

  /**
   * All four limits as typed (typed: { writers, atOnce, taskMinutes, checkMinutes }, each as its box holds it; bad:
   * which boxes hold something that isn't a number). values: the number for each, null for one with a problem.
   * problems and notes: what to say under each field, by its name. ok: none has a problem, so the run can be started.
   */
  function limitsState(typed, limits, bad) {
    const state = { values: {}, problems: {}, notes: {}, ok: true };
    for (const name of Object.keys(defaults)) {
      const one = limit(name, typed?.[name], limits, bad?.[name] === true);
      state.values[name] = one.value;
      if (one.problem) { state.problems[name] = one.problem; state.ok = false; }
      if (one.note) state.notes[name] = one.note;
    }
    return state;
  }

  /**
   * Whether Start can be pressed, and why not: not while a start is on its way to the host (starting: nothing that is
   * redrawn meanwhile turns it back on, so one run is asked for and not two), not while a limit isn't a whole number
   * in its range, and not while the constraints are past what a run takes.
   */
  function startState({ limits, constraints, starting }) {
    if (starting) return { disabled: true, title: 'The run is being started.' };
    if (limits && !limits.ok) return { disabled: true, title: Object.values(limits.problems).join(' ') };
    if (constraints?.over) return { disabled: true, title: 'The constraints are past what a run takes: see under Constraints.' };
    return { disabled: false, title: '' };
  }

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
   * writers and atOnce are as typed, and read as limit() reads them: left empty they are the defaults that are sent,
   * and from one that has a problem nothing is worked out (invalid: only the profile's line is given, and the
   * problem is said under the field).
   */
  function concurrency(writers, atOnce, limits, mode) {
    const capacity = limits?.sessions ?? 4;
    const busy = Math.max(0, limits?.sessionsBusy ?? 0);
    const available = Math.max(0, capacity - busy);
    const profile = `This profile: its runs share ${plural(capacity, 'session', 'sessions')}; ${busy} ${busy === 1 ? 'has' : 'have'} work now, ${available} ${available === 1 ? 'is' : 'are'} free.`;
    const pool = limit('writers', writers, limits).value;
    const cap = limit('atOnce', atOnce, limits).value;
    if (pool === null || cap === null) return { invalid: true, pool, atOnce: cap, effective: null, capacity, busy, available, warn: true, lines: [profile], notes: [] };
    // With one writer the two numbers bound nothing for writers, and Auto is one writer while no saving from more is
    // measured (none is); for a team the lower of them is the most at once.
    const effective = mode === 'one' || mode === 'auto' ? 1 : Math.min(pool, cap);
    const notes = [];
    if (mode === 'one') notes.push('One writer: one writes at a time, whatever the two numbers above say.');
    if (mode === 'auto') notes.push('Auto: one writer at a time. It adds one only where tasks that are ready change different files, sessions are free and a saving was measured, and LlamaTree has no measurements yet. Pick Team to have several write at once.');
    if (effective < pool) notes.push(`Only ${effective} of the ${pool} writers work at the same time: the others wait for a turn.`);
    if (cap > pool) notes.push('The rest of that is room for reviewers, who count towards it while they review.');
    if (available < effective) notes.push(available === 0 ? 'No session of this profile is free now, so this run’s tasks wait until one is.' : `Only ${available} of this profile’s sessions ${available === 1 ? 'is' : 'are'} free now, so this run starts with ${available} at work.`);
    return {
      invalid: false, pool, atOnce: cap, effective, capacity, busy, available, warn: effective < pool || available < effective,
      lines: [
        `Writer pool: up to ${plural(pool, 'session', 'sessions')} may write.`,
        `This run at once: ${plural(cap, 'of its sessions', 'of its sessions')} may have a task at the same time, so ${plural(effective, 'writer works', 'writers work')} at once.`,
        profile,
      ],
      notes,
    };
  }

  /**
   * What a go at landing is called in the run's window, and how its badge is coloured: [words, tone]. landing is
   * run.take.landing as the host gives it (EngineeringBoard.Landing). For the result combined with a branch that
   * moved, "reviewer found something" is said only of a review that counts and found something; one that found
   * nothing without the guard its role requires, one that is in and not yet counted, and one that no longer counts
   * are each said as what they are.
   */
  function landingBadge(landing) {
    if (landing.historical) return ['An earlier look', 'neutral'];
    if (landing.state === 'failed') return ['Came to nothing', 'danger'];
    if (landing.outcome === 'passed') {
      if (landing.label === 'verified') return ['Verified for your branch', 'success'];
      const review = landing.combinedReview;
      if (review === 'valid' && landing.reviews === 'guardMissing') return ['Checked for your branch, review lacked its required guard', 'warning'];
      if (review === 'valid' && landing.combinedVerdict === 'findings') return ['Checked for your branch, reviewer found something', 'warning'];
      if (review === 'valid') return ['Checked for your branch, reviewed, not verified', 'info'];
      if (review === 'unconfirmed') return ['Checked for your branch, review in and not counted yet', 'info'];
      if (review === 'pending') return ['Checked for your branch, review under way', 'info'];
      if (review === 'invalidated') return ['Checked for your branch, its review no longer counts', 'warning'];
      return ['Checked for your branch, not reviewed', 'info'];
    }
    if (landing.outcome === 'asItIs') return ['The result itself, unchanged', landing.label === 'verified' ? 'success' : landing.label === 'acceptedWithException' ? 'warning' : 'info'];
    if (landing.outcome === 'taken') return ['Already there', 'info'];
    return ['Not offered', 'danger'];
  }

  /**
   * What the window says of the person's examples under the run's result: lines, as the host worded them, never
   * worked out here. acceptance is run.acceptance as the host gives it (EngineeringBehaviour.Json); notes are the
   * decision's notes, already shown beside this. The first line is what the examples are said to show of the result
   * and why; it is left out when a note already says that. The second is what the evaluator reported there, counted
   * ("1 of 2 reported: …", or that it ended well and did not report each example): always shown once there is one,
   * so that examples said to hold are seen to rest on a report of each. Empty for a run with no examples, or none
   * applied to the result yet.
   */
  function examplesLines(acceptance, notes) {
    if (!acceptance || typeof acceptance.said !== 'string') return [];
    const lines = [];
    if (!(notes || []).some((n) => typeof n === 'string' && n.includes(acceptance.said))) lines.push(`The examples you gave: ${acceptance.stateText}. ${acceptance.said}`);
    if (typeof acceptance.reportLine === 'string') lines.push(acceptance.reportLine);
    return lines;
  }

  const api = {
    landingBadge, examplesLines,
    newId, newRow, rowsFromLines, rowsFromProfile, untouched, splitRow, edit, move, remove, clearSettings, takeSuggestion, sentRow, sentRows, described, requests, fillAround,
    startMessage, constraintState, defaults, limit, limitsState, startState, concurrency, modes, defaultMode, modeState, independentState, budgetLimits, budgetState, budgetFields, raiseBudgetMessage, raiseBudgetLabels,
  };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.EngineeringChecks = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
