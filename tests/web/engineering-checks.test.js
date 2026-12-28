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
  // A cap past what the host allows is shown as what the host would make of it.
  assert.equal(checks.concurrency(3, 9, limits).atOnce, 4);
});
