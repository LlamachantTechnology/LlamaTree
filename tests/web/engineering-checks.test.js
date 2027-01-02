// The start dialog's own logic (src/LlamaTree/wwwroot/engineering-checks.js), run without a window.
// Run from the repository's top:   node --test tests/web/engineering-checks.test.js
// Not part of dotnet test (a machine that builds LlamaTree needn't have Node). The message checked here against
// engineering-start.fixture.json is the one EngineeringCheckSetupTests gives the host's parser.
'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const checks = require('../../src/LlamaTree/wwwroot/engineering-checks.js');

const fixture = JSON.parse(fs.readFileSync(path.join(__dirname, 'engineering-start.fixture.json'), 'utf8'));

test('a go at landing is called what its review really came to: found something only when a review that counts did', () => {
  const combined = (more) => ({ state: 'done', outcome: 'passed', historical: false, label: null, ...more });
  // Verified only by the host's label; a clean review the host didn't call verified (the run's own result isn't) is not "found something".
  assert.deepEqual(checks.landingBadge(combined({ label: 'verified', combinedReview: 'valid', combinedVerdict: 'clean', reviews: 'clean' })), ['Verified for your branch', 'success']);
  assert.deepEqual(checks.landingBadge(combined({ combinedReview: 'valid', combinedVerdict: 'clean', reviews: 'clean' })), ['Checked for your branch, reviewed, not verified', 'info']);
  assert.deepEqual(checks.landingBadge(combined({ combinedReview: 'valid', combinedVerdict: 'findings', reviews: 'findings' })), ['Checked for your branch, reviewer found something', 'warning']);
  // A review that found nothing without its required guard is neither a finding nor a pass.
  const unguarded = checks.landingBadge(combined({ combinedReview: 'valid', combinedVerdict: 'clean', reviews: 'guardMissing' }));
  assert.deepEqual(unguarded, ['Checked for your branch, review lacked its required guard', 'warning']);
  assert.doesNotMatch(unguarded[0], /found something|Verified/);
  // In and not counted until the branch has been read again; under way; no longer counting; never asked for.
  assert.deepEqual(checks.landingBadge(combined({ combinedReview: 'unconfirmed', reviews: 'pending' })), ['Checked for your branch, review in and not counted yet', 'info']);
  assert.deepEqual(checks.landingBadge(combined({ combinedReview: 'pending', reviews: 'pending' })), ['Checked for your branch, review under way', 'info']);
  assert.deepEqual(checks.landingBadge(combined({ combinedReview: 'invalidated', reviews: 'stale' })), ['Checked for your branch, its review no longer counts', 'warning']);
  assert.deepEqual(checks.landingBadge(combined({ combinedReview: null, reviews: 'pending' })), ['Checked for your branch, not reviewed', 'info']);
  for (const review of ['valid', 'unconfirmed', 'pending', 'invalidated', null])
    for (const reviews of ['guardMissing', 'pending', 'stale', 'clean'])
      if (!(review === 'valid' && reviews === 'clean')) assert.doesNotMatch(checks.landingBadge(combined({ combinedReview: review, reviews, combinedVerdict: 'clean' }))[0], /found something|Verified/);
  // The rest as they were.
  assert.deepEqual(checks.landingBadge({ historical: true, outcome: 'passed', label: 'verified' }), ['An earlier look', 'neutral']);
  assert.deepEqual(checks.landingBadge({ state: 'failed', outcome: 'unknown' }), ['Came to nothing', 'danger']);
  assert.deepEqual(checks.landingBadge({ state: 'done', outcome: 'asItIs', label: 'verified' }), ['The result itself, unchanged', 'success']);
  assert.deepEqual(checks.landingBadge({ state: 'done', outcome: 'asItIs', label: 'acceptedWithException' }), ['The result itself, unchanged', 'warning']);
  assert.deepEqual(checks.landingBadge({ state: 'done', outcome: 'asItIs', label: 'checksPassed' }), ['The result itself, unchanged', 'info']);
  assert.deepEqual(checks.landingBadge({ state: 'done', outcome: 'taken' }), ['Already there', 'info']);
  assert.deepEqual(checks.landingBadge({ state: 'done', outcome: 'conflict' }), ['Not offered', 'danger']);
});

test('two rows with the same command keep their own settings through editing, reordering and sending', () => {
  let rows = [checks.newRow('npm test', 'a'), checks.newRow('npm test', 'b'), checks.newRow('dotnet build', 'c')];
  rows = checks.edit(rows, 'a', { kind: 'tests', counted: 'junit', value: 'reports/a.xml', min: 3 });
  rows = checks.edit(rows, 'b', { kind: 'tests', counted: 'trx', value: 'out/*.trx', min: 7 });

  // Each has what was set for it, though they read the same.
  assert.deepEqual(checks.sentRows(rows), [
    { id: 'a', line: 'npm test', kind: 'tests', counted: 'junit', value: 'reports/a.xml', min: 3 },
    { id: 'b', line: 'npm test', kind: 'tests', counted: 'trx', value: 'out/*.trx', min: 7 },
    { id: 'c', line: 'dotnet build', kind: '', counted: '', value: '', min: 1 },
  ]);

  // Moved: the settings go with the row, not with the place.
  rows = checks.move(rows, 'b', -1);
  assert.deepEqual(checks.sentRows(rows).map((r) => [r.id, r.counted, r.value, r.min]), [['b', 'trx', 'out/*.trx', 7], ['a', 'junit', 'reports/a.xml', 3], ['c', '', '', 1]]);
  rows = checks.move(rows, 'c', -2);
  assert.deepEqual(rows.map((r) => r.id), ['c', 'b', 'a']);
  // Past either end nothing moves.
  assert.deepEqual(checks.move(rows, 'c', -1).map((r) => r.id), ['c', 'b', 'a']);
  assert.deepEqual(checks.move(rows, 'a', 1).map((r) => r.id), ['c', 'b', 'a']);

  // Its command edited: still that row, with its report, its place and its fewest tests. The other row is untouched.
  rows = checks.edit(rows, 'a', { line: 'npm run test:unit' });
  assert.deepEqual(checks.sentRow(rows.find((r) => r.id === 'a')), { id: 'a', line: 'npm run test:unit', kind: 'tests', counted: 'junit', value: 'reports/a.xml', min: 3 });
  assert.deepEqual(checks.sentRow(rows.find((r) => r.id === 'b')), { id: 'b', line: 'npm test', kind: 'tests', counted: 'trx', value: 'out/*.trx', min: 7 });

  // Made the same again, they are still two rows with two settings.
  rows = checks.edit(rows, 'a', { line: 'npm test' });
  assert.equal(checks.sentRows(rows).filter((r) => r.line === 'npm test').length, 2);
  assert.notDeepEqual(checks.sentRow(rows[1]), { ...checks.sentRow(rows[2]), id: 'b' });

  // Removing one leaves the other as it was.
  assert.deepEqual(checks.sentRows(checks.remove(rows, 'b')).map((r) => [r.id, r.value]), [['c', ''], ['a', 'reports/a.xml']]);
});

test('looking at another way of knowing the tests, or at Command, loses nothing that was typed', () => {
  let rows = [checks.newRow('mvn test', 'a')];
  rows = checks.edit(rows, 'a', { kind: 'tests', counted: 'junit', value: 'target/*.xml', min: 40 });
  rows = checks.edit(rows, 'a', { counted: 'names' });
  assert.equal(checks.sentRow(rows[0]).value, '');                       // nothing typed for names yet
  rows = checks.edit(rows, 'a', { value: '^ok (.+)$' });
  rows = checks.edit(rows, 'a', { counted: 'junit' });
  assert.deepEqual(checks.sentRow(rows[0]), { id: 'a', line: 'mvn test', kind: 'tests', counted: 'junit', value: 'target/*.xml', min: 40 });
  rows = checks.edit(rows, 'a', { counted: 'names' });
  assert.equal(checks.sentRow(rows[0]).value, '^ok (.+)$');

  // Made a Command, it is still sent with what was set: the host says the two don't fit, and nothing is dropped unseen.
  rows = checks.edit(rows, 'a', { kind: 'command', counted: 'junit' });
  assert.deepEqual(checks.sentRow(rows[0]), { id: 'a', line: 'mvn test', kind: 'command', counted: 'junit', value: 'target/*.xml', min: 40 });
  // Cleared on purpose, it is a plain command; made tests again without clearing, it has everything back.
  assert.deepEqual(checks.sentRow(checks.clearSettings(rows[0])), { id: 'a', line: 'mvn test', kind: 'command', counted: '', value: '', min: 1 });
  assert.deepEqual(checks.sentRow(checks.edit(rows, 'a', { kind: 'tests' })[0]), { id: 'a', line: 'mvn test', kind: 'tests', counted: 'junit', value: 'target/*.xml', min: 40 });
});

test('new rows get ids of their own, whatever they say', () => {
  const rows = checks.rowsFromLines('npm test\n\n npm test \ndotnet build\n');
  assert.deepEqual(rows.map((r) => r.line), ['npm test', 'npm test', 'dotnet build']);
  assert.equal(new Set(rows.map((r) => r.id)).size, 3);
  for (const r of rows) assert.match(r.id, /^[A-Za-z0-9][A-Za-z0-9_-]{0,39}$/);   // as the host takes an id (EngineeringBoard.RowId)
  const many = new Set(Array.from({ length: 2000 }, () => checks.newId()));
  assert.equal(many.size, 2000);
});

test('what the host says of a row is put on that row, by id', () => {
  const found = [{ id: 'b', line: 'npm test', text: 'second' }, { id: 'a', line: 'npm test', text: 'first' }, { id: null, line: 'x' }];
  const by = checks.described(found);
  assert.equal(by.get('a').text, 'first');
  assert.equal(by.get('b').text, 'second');
  assert.equal(by.size, 2);
});

test('a suggestion taken changes the command to the suggested one and reads its report; the row keeps its id and the rest', () => {
  const row = checks.edit([checks.newRow('dotnet test -c Release', 'a')], 'a', { min: 12 })[0];
  const taken = checks.takeSuggestion(row, { report: 'trx', path: 'TestResults/llamatree/*.trx', line: 'dotnet test -c Release --logger trx --results-directory TestResults/llamatree', add: ['--logger', 'trx'] });
  assert.deepEqual(checks.sentRow(taken), { id: 'a', line: 'dotnet test -c Release --logger trx --results-directory TestResults/llamatree', kind: 'tests', counted: 'trx', value: 'TestResults/llamatree/*.trx', min: 12 });
  assert.equal(row.line, 'dotnet test -c Release');   // the row as it was is not changed underneath the dialog
});

test('the message the dialog sends is the one the host is tested with', () => {
  assert.deepEqual(checks.startMessage(fixture.form), fixture.message);
  // With nobody reviewing, a second reviewer left in the form isn't sent.
  assert.equal(checks.startMessage({ ...fixture.form, reviewer: '', reviewer2: 'codex' }).reviewer2, '');
  // The three things that were left out before are all in it.
  for (const key of ['constraints', 'atOnce', 'taskMinutes']) assert.ok(key in checks.startMessage(fixture.form), key);
});

test('examples of the person’s own are sent only when something of them was typed', () => {
  // Left empty, the message is exactly what it was before there were any (the fixture's own).
  const empty = { kind: 'bug-fix', command: '  ', files: '', examples: '\n' };
  assert.deepEqual(checks.startMessage({ ...fixture.form, acceptance: empty }), fixture.message);
  const sent = checks.startMessage({ ...fixture.form, acceptance: { kind: 'refactor', command: ' node {evaluator}/accept.js {checkout} ', files: 'accept.js\n', examples: 'adjacent: touching bookings are allowed\n' } });
  assert.deepEqual([sent.acceptanceKind, sent.acceptanceCommand, sent.acceptanceFiles, sent.acceptanceExamples],
    ['refactor', 'node {evaluator}/accept.js {checkout}', 'accept.js', 'adjacent: touching bookings are allowed']);
  assert.equal('acceptanceWhy' in sent, false);
  // Everything else in the message is as it was.
  for (const key of Object.keys(fixture.message)) assert.deepEqual(sent[key], fixture.message[key], key);
});

test('the constraint limits are said before they are passed, as the host counts them', () => {
  const limits = { constraints: 20, constraint: 500 };
  const lines = (n) => Array.from({ length: n }, (_, i) => 'Rule ' + (i + 1)).join('\n');

  const few = checks.constraintState('Leave docs alone.\n\n  No new packages.  \n', limits);
  assert.deepEqual([few.count, few.over, few.near], [2, false, false]);
  assert.match(few.text, /^2 of 20 constraints, a line each, each up to 500 characters\.$/);

  const close = checks.constraintState(lines(18), limits);
  assert.deepEqual([close.count, close.over, close.near], [18, false, true]);
  assert.match(close.text, /2 more fit\./);
  const full = checks.constraintState(lines(20), limits);
  assert.deepEqual([full.over, full.near], [false, true]);
  assert.match(full.text, /No more fit\./);

  const many = checks.constraintState(lines(21), limits);
  assert.equal(many.over, true);
  assert.match(many.text, /1 too many: LlamaTree won’t start the run/);

  // Exactly at the most a line can be is fine; one more is not, and the line is named.
  assert.equal(checks.constraintState('x'.repeat(500), limits).over, false);
  assert.equal(checks.constraintState('x'.repeat(500), limits).near, true);
  const long = checks.constraintState('short\n' + 'x'.repeat(501), limits);
  assert.equal(long.over, true);
  assert.deepEqual(long.tooLong, [{ line: 2, length: 501 }]);
  assert.match(long.text, /Line 2 is 501 characters: LlamaTree won’t start the run/);
  // Spaces at the ends aren't counted, as the host doesn't count them.
  assert.equal(checks.constraintState('  ' + 'x'.repeat(500) + '  ', limits).over, false);
});

test('the writer pool, what this run does at once and what the profile has free are three numbers', () => {
  const limits = { atOnce: 4, sessions: 6, sessionsBusy: 2 };
  const capped = checks.concurrency(3, 2, limits);
  assert.deepEqual([capped.pool, capped.atOnce, capped.effective, capped.capacity, capped.busy, capped.available, capped.warn], [3, 2, 2, 6, 2, 4, true]);
  assert.equal(capped.lines.length, 3);
  assert.match(capped.lines[0], /Writer pool: up to 3 sessions may write\./);
  assert.match(capped.lines[1], /2 of its sessions may have a task at the same time, so 2 writers work at once\./);
  assert.match(capped.lines[2], /share 6 sessions; 2 have work now, 4 are free\./);
  assert.match(capped.notes.join(' '), /Only 2 of the 3 writers work at the same time/);

  // Room for all three: nothing to warn of.
  const open = checks.concurrency(3, 3, limits);
  assert.deepEqual([open.effective, open.warn, open.notes], [3, false, []]);
  // One writer under a higher cap works one at a time; the rest of the cap is the reviewers'.
  const one = checks.concurrency(1, 4, limits);
  assert.deepEqual([one.pool, one.atOnce, one.effective, one.warn], [1, 4, 1, false]);
  assert.match(one.notes.join(' '), /room for reviewers/);
  // The profile has less free than the run would use.
  const tight = checks.concurrency(3, 3, { atOnce: 4, sessions: 4, sessionsBusy: 3 });
  assert.deepEqual([tight.effective, tight.available, tight.warn], [3, 1, true]);
  assert.match(tight.notes.join(' '), /Only 1 of this profile’s sessions is free now/);
  // A cap past what the host allows is not shown as some other number: the host refuses it, and so nothing is worked out from it.
  const past = checks.concurrency(3, 9, limits);
  assert.deepEqual([past.invalid, past.atOnce, past.effective], [true, null, null]);
  assert.equal(past.lines.length, 1);
  assert.match(past.lines[0], /^This profile: /);
  assert.equal(capped.invalid, false);
});

// ---------------------------------------------------------------- the limits typed in the dialog

const hostLimits = { writers: 3, atOnce: 4, taskMinutesMin: 5, taskMinutesMax: 240, sessions: 4, sessionsBusy: 0 };

test('a limit that is not a whole number in range is a problem said under its field, and never another number', () => {
  // Each of these was once shown as one number and sent as another, or sent on for the host to make something else of.
  const wrong = [
    ['taskMinutes', '30.5', /Minutes a task may take is a whole number from 5 to 240, and this says 30\.5\./],
    ['taskMinutes', '500', /from 5 to 240, and this says 500\./],
    ['taskMinutes', '3', /from 5 to 240, and this says 3\./],
    ['atOnce', '0', /At once in this run is a whole number from 1 to 4, and this says 0\./],
    ['atOnce', '2.5', /from 1 to 4, and this says 2\.5\./],
    ['atOnce', '-1', /this says -1\./],
    ['atOnce', '9', /this says 9\./],
    ['writers', '4', /How many may write is a whole number from 1 to 3, and this says 4\./],
    ['checkMinutes', '0', /Minutes each check may take is a whole number from 1 to 120, and this says 0\./],
    ['checkMinutes', '121', /this says 121\./],
    ['checkMinutes', 'ten', /this says ten\./],
  ];
  for (const [name, typed, says] of wrong) {
    const one = checks.limit(name, typed, hostLimits);
    assert.equal(one.value, null, name + ' ' + typed);
    assert.match(one.problem, says, name + ' ' + typed);
    const all = checks.limitsState({ [name]: typed }, hostLimits);
    assert.equal(all.ok, false, name + ' ' + typed);
    assert.equal(all.problems[name], one.problem);
    assert.equal(all.values[name], null);
  }
  // What a number box holds when what was typed in it isn't a number at all: nothing, and the browser says so (badInput).
  const bad = checks.limit('atOnce', '', hostLimits, true);
  assert.equal(bad.value, null);
  assert.match(bad.problem, /At once in this run is a whole number from 1 to 4, and what is typed isn’t a number\./);

  // Beside each: the ends of the range and what lies between are taken as they are.
  for (const [name, typed, value] of [['taskMinutes', '5', 5], ['taskMinutes', '240', 240], ['taskMinutes', ' 30 ', 30], ['atOnce', '1', 1], ['atOnce', '4', 4], ['atOnce', 3, 3], ['writers', '3', 3], ['checkMinutes', '1', 1], ['checkMinutes', '120', 120]]) {
    assert.deepEqual(checks.limit(name, typed, hostLimits), { value, problem: null, note: null }, name + ' ' + typed);
  }
  const fine = checks.limitsState({ writers: '3', atOnce: '2', taskMinutes: '30', checkMinutes: '7' }, hostLimits);
  assert.deepEqual([fine.ok, fine.values, fine.problems], [true, { writers: 3, atOnce: 2, taskMinutes: 30, checkMinutes: 7 }, {}]);
  // The range is the host's, as it tells the dialog: a profile whose host allows less is held to less.
  assert.equal(checks.limit('atOnce', '3', { ...hostLimits, atOnce: 2 }).value, null);
});

test('a limit left empty is one default, the same in what is shown and in what is sent', () => {
  assert.deepEqual(checks.defaults, fixture.defaults);   // the host's own, which EngineeringCheckSetupTests holds it to
  for (const name of Object.keys(checks.defaults)) {
    const empty = checks.limit(name, '', hostLimits);
    assert.equal(empty.value, checks.defaults[name], name);
    assert.equal(empty.problem, null);
    assert.equal(empty.note, 'Left empty: ' + checks.defaults[name] + ' is used.');
  }
  // "At once" emptied: the numbers shown are worked out from 2, and 2 is what the message carries. Before, 1 was shown and 2 sent.
  const typed = { writers: '3', atOnce: '', taskMinutes: '', checkMinutes: '' };
  const set = checks.limitsState(typed, hostLimits);
  assert.equal(set.ok, true);
  const shown = checks.concurrency(typed.writers, typed.atOnce, hostLimits);
  const sent = checks.startMessage({ ...fixture.form, ...set.values });
  assert.deepEqual([shown.atOnce, sent.atOnce, shown.effective], [2, 2, 2]);
  assert.deepEqual([sent.writers, sent.taskMinutes, sent.checkMinutes], [3, 45, 10]);
  assert.match(shown.lines[1], /2 of its sessions may have a task at the same time/);
  // And typed, what is shown is what is sent.
  const three = checks.limitsState({ ...typed, atOnce: '3' }, hostLimits);
  assert.deepEqual([checks.concurrency('3', '3', hostLimits).atOnce, checks.startMessage({ ...fixture.form, ...three.values }).atOnce], [3, 3]);
  // A message is not made from a limit that has a problem.
  assert.throws(() => checks.startMessage({ ...fixture.form, ...checks.limitsState({ ...typed, atOnce: '2.5' }, hostLimits).values }), /atOnce/);
});

test('Start is off while a limit has a problem, the constraints are past the most, or a start is on its way', () => {
  const ok = { limits: checks.limitsState({ writers: '1', atOnce: '2', taskMinutes: '45', checkMinutes: '10' }, hostLimits), constraints: checks.constraintState('One.', hostLimits), starting: false };
  assert.deepEqual(checks.startState(ok), { disabled: false, title: '' });
  // While the request is on its way, whatever else is redrawn meanwhile: it can't be pressed a second time.
  const sending = checks.startState({ ...ok, starting: true });
  assert.equal(sending.disabled, true);
  assert.match(sending.title, /being started/);
  // Refused, the flag is cleared and it can be pressed again.
  assert.equal(checks.startState({ ...ok, starting: false }).disabled, false);
  const wrong = checks.startState({ ...ok, limits: checks.limitsState({ atOnce: '2.5' }, hostLimits) });
  assert.equal(wrong.disabled, true);
  assert.match(wrong.title, /At once in this run is a whole number from 1 to 4/);
  const over = checks.startState({ ...ok, constraints: checks.constraintState(Array.from({ length: 21 }, (_, i) => 'Rule ' + i).join('\n'), hostLimits) });
  assert.equal(over.disabled, true);
  assert.match(over.title, /constraints/);
});

// ---------------------------------------------------------------- what the host says, against what is typed meanwhile

test('an answer for a row as it read before is not put on the row as it reads now', () => {
  let rows = [checks.newRow('dotnet test', 'a'), checks.newRow('npm test', 'b')];
  const answer = [
    { id: 'a', line: 'dotnet test', text: 'counted', suggest: { report: 'trx', path: 'TestResults/llamatree/*.trx', line: 'dotnet test --logger trx --results-directory TestResults/llamatree', add: ['--logger', 'trx'] } },
    { id: 'b', line: 'npm test', text: 'second' },
  ];
  // Nothing typed since: both are taken.
  assert.deepEqual([...checks.described(answer, rows).keys()], ['a', 'b']);
  // Typed in row a since it was asked: what was said of it is of a command it no longer is, so its suggestion can't be taken over the newer typing.
  rows = checks.edit(rows, 'a', { line: 'dotnet test -c Release' });
  const now = checks.described(answer, rows);
  assert.deepEqual([...now.keys()], ['b']);
  assert.equal(now.get('a'), undefined);
  // Spaces at the ends are not a difference: the row is sent without them.
  assert.equal(checks.described(answer, checks.edit(rows, 'a', { line: '  dotnet test ' })).has('a'), true);
  // A row that is gone has nothing put on it; with no rows given, every answer is taken as before.
  assert.deepEqual([...checks.described(answer, checks.remove(rows, 'b')).keys()], []);
  assert.equal(checks.described(answer).size, 2);
});

test('an answer to an older request than the latest, or to rows edited since, is dropped', () => {
  const asked = checks.requests();
  const first = asked.sent();
  assert.equal(asked.current(first), true);     // nothing since: taken
  const second = asked.sent();
  assert.equal(asked.current(first), false);    // a later request is out: the first one's answer is dropped
  assert.equal(asked.current(second), true);
  asked.edited();                               // the person typed since the second was sent
  assert.equal(asked.current(second), false);
  const third = asked.sent();
  assert.equal(asked.current(third), true);
});

// A node as fillAround uses one: enough of the page's own to see what was taken out and put in.
class Node_ {
  constructor(name) { this.name = name; this.childNodes = []; this.parent = null; this.moves = 0; }
  remove() { if (this.parent) { this.parent.childNodes.splice(this.parent.childNodes.indexOf(this), 1); this.parent = null; this.moves += 1; } }
  insertBefore(node, before) { node.remove(); node.parent = this; node.moves += 1; this.childNodes.splice(this.childNodes.indexOf(before), 0, node); }
  appendChild(node) { node.remove(); node.parent = this; node.moves += 1; this.childNodes.push(node); }
}

test('a redraw goes round the box being typed in: it is never taken out of the page', () => {
  const parent = new Node_('row');
  const [oldLine, typing, oldHelp] = [new Node_('old line'), new Node_('typing'), new Node_('old help')];
  for (const n of [oldLine, typing, oldHelp]) parent.appendChild(n);
  typing.moves = 0;
  const [kind, counterpart, help, suggestion] = [new Node_('kind'), new Node_('new box'), new Node_('help'), new Node_('suggestion')];
  assert.equal(checks.fillAround(parent, [kind, counterpart, help, suggestion], typing, counterpart), true);
  assert.deepEqual(parent.childNodes.map((n) => n.name), ['kind', 'typing', 'help', 'suggestion']);
  assert.equal(typing.moves, 0);                // not removed and put back, which would end what is being composed in it
  assert.equal(typing.parent, parent);
  // First and last places too.
  assert.equal(checks.fillAround(parent, [counterpart, help], typing, counterpart), true);
  assert.deepEqual(parent.childNodes.map((n) => n.name), ['typing', 'help']);
  assert.equal(checks.fillAround(parent, [help, kind, counterpart], typing, counterpart), true);
  assert.deepEqual(parent.childNodes.map((n) => n.name), ['help', 'kind', 'typing']);
  assert.equal(typing.moves, 0);
  // Where the new drawing has no place for it (its row is gone), nothing is touched and the caller redraws the lot.
  assert.equal(checks.fillAround(parent, [new Node_('x')], typing, counterpart), false);
  assert.deepEqual(parent.childNodes.map((n) => n.name), ['help', 'kind', 'typing']);
  assert.equal(checks.fillAround(parent, [kind], new Node_('elsewhere'), kind), false);
});

test('the dialog offers Auto, One writer and Team, a line each, with Auto picked, and sends the one that is', () => {
  assert.deepEqual(checks.modes.map((m) => [m.id, m.name]), [['auto', 'Auto'], ['one', 'One writer'], ['team', 'Team']]);
  for (const m of checks.modes) assert.ok(m.line.length > 10 && !m.line.includes('\n'), m.id);
  assert.equal(checks.defaultMode, 'auto');
  // Nothing picked, or something that isn't a mode, is the default; the at-once number is off for one writer alone.
  assert.deepEqual([undefined, '', 'fast', 'auto'].map((m) => checks.modeState(m).mode), ['auto', 'auto', 'auto', 'auto']);
  assert.deepEqual(['auto', 'one', 'team'].map((m) => checks.modeState(m).atOnceDisabled), [false, true, false]);
  assert.match(checks.modeState('one').note, /isn’t used for writers/);
  assert.match(checks.modeState('auto').note, /Auto has one writer at work at once until a saving from more is measured, and none is yet/);
  assert.equal(checks.modeState('team').note, '');
  // Sent as picked; a form that holds none (a window from before there were modes) sends none, and the host starts a team.
  assert.equal(fixture.form.mode, 'auto');
  for (const mode of ['auto', 'one', 'team']) assert.equal(checks.startMessage({ ...fixture.form, mode }).mode, mode);
  const { mode: _, ...before } = fixture.form;
  assert.equal('mode' in checks.startMessage(before), false);
  // One writer keeps the at-once number it had: it is sent as it stands, and bounds nothing for writers.
  assert.equal(checks.startMessage({ ...fixture.form, mode: 'one' }).atOnce, fixture.form.atOnce);
  // The numbers shown say what the mode comes to: one writer whatever the two numbers, and for Auto one as well, with
  // why (no saving from more was measured) and what to pick to have several.
  const one = checks.concurrency('3', '3', hostLimits, 'one');
  assert.equal(one.effective, 1);
  assert.ok(one.notes.some((n) => /One writer: one writes at a time/.test(n)));
  const auto = checks.concurrency('3', '2', hostLimits, 'auto');
  assert.equal(auto.effective, 1);
  assert.ok(auto.notes.some((n) => /Auto: one writer at a time\..*a saving was measured, and LlamaTree has no measurements yet\. Pick Team/.test(n)));
  assert.equal(auto.notes.some((n) => /up to 2/.test(n)), false);
  assert.match(checks.modes.find((m) => m.id === 'auto').line, /a saving was measured; LlamaTree has no measurements yet, so Auto keeps to one/);
  // The team beside it: the lower of the two numbers at once, as ever.
  assert.equal(checks.concurrency('3', '2', hostLimits, 'team').effective, 2);
  // Without a mode (as before), and as a team, nothing is added to what was shown.
  assert.deepEqual(checks.concurrency('3', '2', hostLimits, 'team'), checks.concurrency('3', '2', hostLimits));
});

test('a budget is optional, empty is none and never nought, and raising one is bound to the stop that was shown', () => {
  // Nothing typed: no budget, nothing said, and nothing sent (a run without one is sent what it was before).
  assert.deepEqual(checks.budgetState('', ''), { tokens: null, minutes: null, problems: { tokens: null, minutes: null }, ok: true, notes: [] });
  assert.deepEqual(checks.budgetFields('', undefined), {});
  assert.equal('tokenBudget' in checks.startMessage(fixture.form), false);
  assert.equal('budgetMinutes' in checks.startMessage(fixture.form), false);
  // Typed as people type numbers; each within the host's bounds.
  assert.deepEqual(checks.budgetFields('250,000', ' 90 '), { tokenBudget: 250000, budgetMinutes: 90 });
  assert.deepEqual(checks.startMessage({ ...fixture.form, tokenBudget: '250000', budgetMinutes: '' }).tokenBudget, 250000);
  assert.equal('budgetMinutes' in checks.startMessage({ ...fixture.form, tokenBudget: '250000', budgetMinutes: '' }), false);
  for (const [tokens, minutes] of [['0', ''], ['999', ''], ['', '0'], ['', '10081'], ['many', ''], ['', '1.5'], ['-5', '']]) {
    const state = checks.budgetState(tokens, minutes);
    assert.equal(state.ok, false, `${tokens}/${minutes}`);
    assert.match(state.problems.tokens ?? state.problems.minutes, /or left empty for none/);
    assert.throws(() => checks.budgetFields(tokens, minutes));
  }
  // What is said beside it: uncounted sessions are outside the count, and reaching it is neither a failure nor a pass.
  assert.ok(checks.budgetState('5000', '').notes.some((n) => /outside the count/.test(n) && /never counted as nothing/.test(n)));
  assert.ok(checks.budgetState('', '30').notes.some((n) => /neither a failure nor a pass/.test(n)));
  assert.equal(checks.budgetState('', '30').notes.some((n) => /transcript/.test(n)), false);
  // A time budget is by the clock, and the dialog says before Start that waiting for the person counts; a token budget alone says nothing of clocks.
  assert.ok(checks.budgetState('', '30').notes.some((n) => /by the clock from when the run begins/.test(n) && /waits for you/.test(n) && /counts as much as the time it works/.test(n)));
  assert.equal(checks.budgetState('5000', '').notes.some((n) => /clock/.test(n)), false);

  // Raising: only for a stop that is on show, with what it was shown as; empty takes that kind of budget away.
  const budget = { stop: { id: 's1', seen: { run: 'r1', stop: 's1' } } };
  assert.deepEqual(checks.raiseBudgetMessage(budget, '500000', ''), { message: { action: 'raiseBudget', tokens: 500000, minutes: null, seenBudget: { run: 'r1', stop: 's1' } }, problem: null });
  assert.equal(checks.raiseBudgetMessage(budget, 'lots', '').message, null);
  assert.match(checks.raiseBudgetMessage(budget, 'lots', '').problem, /whole number/);
  assert.equal(checks.raiseBudgetMessage({ stop: null }, '500000', '').message, null);
  assert.equal(checks.raiseBudgetMessage(undefined, '500000', '').message, null);
});

test('suggested checks become rows only as the host gave them, and a row is split into a build and the tests of that build', () => {
  // A kind's checks from engineering.profile: each a row with an id of its own, set as suggested.
  const suggested = checks.rowsFromProfile([
    { line: 'dotnet build', kind: 'command', counted: '', value: '' },
    { line: 'dotnet test --no-build --logger trx --results-directory TestResults/llamatree', kind: 'tests', counted: 'trx', value: 'TestResults/llamatree/*.trx' },
    { line: '   ', kind: 'command' },
  ]);
  assert.equal(suggested.length, 2);
  assert.notEqual(suggested[0].id, suggested[1].id);
  assert.deepEqual(checks.sentRows(suggested).map(({ id, ...rest }) => rest), [
    { line: 'dotnet build', kind: 'command', counted: '', value: '', min: 1 },
    { line: 'dotnet test --no-build --logger trx --results-directory TestResults/llamatree', kind: 'tests', counted: 'trx', value: 'TestResults/llamatree/*.trx', min: 1 },
  ]);
  assert.deepEqual(checks.rowsFromProfile(undefined), []);

  // Put in only while nothing was typed: never over what the person wrote.
  assert.equal(checks.untouched([checks.newRow('')]), true);
  assert.equal(checks.untouched([checks.newRow('npm test')]), false);
  assert.equal(checks.untouched([{ ...checks.newRow(''), kind: 'tests' }]), false);

  // "Split build and test": the build goes before as a plain command; the row keeps its id and how its tests are known.
  const before = checks.newRow('echo first');
  const row = { ...checks.newRow('dotnet test tests/App.Tests -c Release'), kind: 'tests', counted: 'trx', values: { trx: 'out/*.trx' }, min: 5 };
  const split = checks.splitRow([before, row], row.id, ['dotnet build tests/App.Tests -c Release', 'dotnet test tests/App.Tests --no-build -c Release']);
  assert.deepEqual(split.map((r) => r.line), ['echo first', 'dotnet build tests/App.Tests -c Release', 'dotnet test tests/App.Tests --no-build -c Release']);
  assert.equal(split[1].kind, 'command');
  assert.notEqual(split[1].id, row.id);
  assert.deepEqual({ id: split[2].id, kind: split[2].kind, counted: split[2].counted, values: split[2].values, min: split[2].min }, { id: row.id, kind: 'tests', counted: 'trx', values: { trx: 'out/*.trx' }, min: 5 });
  // Nothing is changed for a row that isn't there, or for anything but a build and a test line.
  assert.deepEqual(checks.splitRow([before, row], 'nobody', ['a', 'b']), [before, row]);
  assert.deepEqual(checks.splitRow([before, row], row.id, ['only one']), [before, row]);
});

test('a run started with its reviews kept independent says so to the host, and only when the box is ticked and someone reviews', () => {
  // What the host reads (EngineeringBoard.Start): independentReview, and nothing but true turns it on.
  assert.equal(checks.startMessage({ ...fixture.form, independentReview: true }).independentReview, true);
  // Not ticked: the message is the one sent before there was a box, key for key.
  assert.deepEqual(checks.startMessage({ ...fixture.form, independentReview: false }), fixture.message);
  assert.equal('independentReview' in checks.startMessage(fixture.form), false);
  // Ticked and then nobody picked to review: there is no review to keep independent, and it isn't sent.
  assert.equal('independentReview' in checks.startMessage({ ...fixture.form, reviewer: '', independentReview: true }), false);
  // Only the tick itself counts, as for the host.
  assert.equal('independentReview' in checks.startMessage({ ...fixture.form, independentReview: 'yes' }), false);
  // The box as the dialog shows it: off and unticked with nobody reviewing, and it says why.
  const none = checks.independentState('', true);
  assert.deepEqual([none.disabled, none.checked], [true, false]);
  assert.match(none.title, /Nobody reviews in this run/);
  const some = checks.independentState('claude', true);
  assert.deepEqual([some.disabled, some.checked, checks.independentState('claude', false).checked], [false, true, false]);
  assert.match(some.title, /nothing goes to a reviewer from the lead or from anyone who wrote/);
  assert.equal(some.label, 'Keep the reviews independent');
  // The window uses these and sends what is ticked.
  const app = fs.readFileSync(path.join(__dirname, '..', '..', 'src', 'LlamaTree', 'wwwroot', 'app.js'), 'utf8');
  assert.match(app, /independentReview: independent\.checked/);
  assert.match(app, /EC\.independentState\(reviewer\.value, independent\.checked\)/);
});

test('the boxes that raise a reached budget say they are the whole run\u2019s budget, not a budget from now', () => {
  // The host holds the token budget against everything counted since the run began (RunBudget), and refuses a number at or under that.
  assert.match(checks.raiseBudgetLabels.tokens, /for the whole run/);
  assert.match(checks.raiseBudgetLabels.tokens, /since it began/);
  assert.doesNotMatch(checks.raiseBudgetLabels.tokens, /from now/);
  assert.match(checks.raiseBudgetLabels.minutes, /from when the run began/);
  const app = fs.readFileSync(path.join(__dirname, '..', '..', 'src', 'LlamaTree', 'wwwroot', 'app.js'), 'utf8');
  assert.doesNotMatch(app, /Token budget from now/);
  assert.match(app, /raiseBudgetLabels\.tokens/);
});

test('the person\u2019s examples are said under the result in the host\u2019s words, with what the evaluator reported of each', () => {
  const said = 'On this tree: 1 of 2 reported: 1 held, 0 failed. Not reported: "contained". That isn\u2019t every kept example reported as holding, so they aren\u2019t said to hold.';
  const partial = { state: 'not-shown', stateText: 'not shown', said, reportLine: 'What the evaluator reported on the result: 1 of 2 reported: 1 held, 0 failed. Not reported: "contained".' };
  // What they show is in a note already: only what was reported is added, and it reads as 1 of 2.
  assert.deepEqual(checks.examplesLines(partial, ['The examples you gave for this run don\u2019t show that the result does what was asked: ' + said]), [partial.reportLine]);
  // An evaluator that only ended well is said as that, never as examples holding.
  const unreported = { state: 'not-shown', stateText: 'not shown', said: 'x', reportLine: 'What the evaluator reported on the result: The evaluator ended well. It did not report each example.' };
  assert.deepEqual(checks.examplesLines(unreported, []), ['The examples you gave: not shown. x', unreported.reportLine]);
  assert.ok(checks.examplesLines(unreported, []).every((l) => !/\bhold\b|held/.test(l)));
  // Shown, with no note about it: both lines, the second saying that each was reported.
  const whole = { state: 'shown', stateText: 'shown', said: 'All 2 kept examples hold on this tree.', reportLine: 'What the evaluator reported on the result: 2 of 2 reported: 2 held, 0 failed.' };
  assert.deepEqual(checks.examplesLines(whole, ['No review requested: nobody but its writers has read the result.']), ['The examples you gave: shown. All 2 kept examples hold on this tree.', whole.reportLine]);
  // Several failing examples: the page's sentence and count, name for name and in the page's order, with nothing added, dropped or put another way round.
  // (The two are what the page gives for a result failing two of three, as a new feature and as a refactor one of whose failures the starting commit had:
  // EngineeringExamplesRunTests.Several_failing_examples_are_named_and_counted_the_same_... holds the page to these very strings.)
  const counted = 'What the evaluator reported on the result: 3 of 3 reported: 1 held, 2 failed ("contained", "adjacent").';
  const feature = { state: 'contradicted', stateText: 'contradicted', said: 'The examples "adjacent", "contained" don\'t hold on this tree.', reportLine: counted };
  assert.deepEqual(checks.examplesLines(feature, []), ['The examples you gave: contradicted. The examples "adjacent", "contained" don\'t hold on this tree.', counted]);
  const refactor = { state: 'contradicted', stateText: 'contradicted', said: 'The example "contained" doesn\'t hold on this tree. It held on the commit the run started from.', reportLine: counted };
  assert.deepEqual(checks.examplesLines(refactor, ['No review requested.']), ['The examples you gave: contradicted. The example "contained" doesn\'t hold on this tree. It held on the commit the run started from.', counted]);
  // Where a note says the sentence already, the count alone is added, names and all.
  assert.deepEqual(checks.examplesLines(feature, ['The examples you gave for this run don\'t show that the result does what was asked (contradicted): ' + feature.said]), [counted]);
  // Nothing is made up: no examples, or none applied to the result yet.
  assert.deepEqual(checks.examplesLines(null, []), []);
  assert.deepEqual(checks.examplesLines(undefined, undefined), []);
  assert.deepEqual(checks.examplesLines({ state: null, stateText: null, said: null, reportLine: null }, []), []);
  // Said without a report line while the examples as they are haven't been applied to the result.
  assert.deepEqual(checks.examplesLines({ state: 'not-shown', stateText: 'not shown', said: 'Version 2 of the examples hasn\u2019t been applied to this tree.', reportLine: null }, []), ['The examples you gave: not shown. Version 2 of the examples hasn\u2019t been applied to this tree.']);
});
