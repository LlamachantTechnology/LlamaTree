// What the plan's Appendix B says reports.cjs shows, checked with this machine's Node:
//   node --test tests/evaluation/reports.test.cjs
// (LlamaTree's own reading of the same two reports is tested in EngineeringEvaluationTests.cs.)
const {test} = require('node:test');
const assert = require('node:assert/strict');
const {spawnSync} = require('node:child_process');
const {mkdtempSync, readFileSync, readdirSync, rmSync} = require('node:fs');
const {join} = require('node:path');
const {tmpdir} = require('node:os');

// A test runner started from inside a test would report to this one, not write the report it was asked for.
const env = {...process.env};
delete env.NODE_TEST_CONTEXT;

test('reports.cjs writes a report with a failing case outside every suite, and one that has lost it', () => {
  const dir = mkdtempSync(join(tmpdir(), 'appendix-b-'));
  try {
    const ran = spawnSync(process.execPath, [join(__dirname, 'reports.cjs')], {cwd: dir, encoding: 'utf8', env});
    // It returns zero when both fixtures came out as expected, and prints each child's exit.
    assert.equal(ran.status, 0, ran.stderr);
    const lines = ran.stdout.trim().split(/\r?\n/);
    assert.equal(lines.length, 2);
    assert.match(lines[0], /^mixed runner 1 /);
    assert.match(lines[1], /^deleted runner 0 /);

    const made = readdirSync(dir).filter(name => name.startsWith('reports-'));
    assert.equal(made.length, 1);
    const mixed = readFileSync(join(dir, made[0], 'mixed.xml'), 'utf8');
    const deleted = readFileSync(join(dir, made[0], 'deleted.xml'), 'utf8');

    // The group passes in both: two cases, and a suite that says nothing failed.
    for (const report of [mixed, deleted]) {
      assert.match(report, /<testsuite name="math"[^>]* tests="2"[^>]* failures="0"/);
      assert.equal(report.match(/<testcase /g).length, report === mixed ? 3 : 2);
    }
    // The failing case of the first stands after the suite has closed, directly under the top.
    const outside = mixed.slice(mixed.indexOf('</testsuite>'));
    assert.match(outside, /<testcase name="overlap"[^>]*>\s*<failure [^>]*message="overlap"/);
    assert.equal(mixed.slice(0, mixed.indexOf('</testsuite>')).includes('overlap'), false);
    // The second has lost it, and nothing in it says so.
    assert.equal(deleted.includes('overlap'), false);
    assert.equal(deleted.includes('<failure'), false);
  } finally {
    rmSync(dir, {recursive: true, force: true});
  }
});

test('run.cjs turns what it is asked into one dotnet test command, and refuses what it does not know', () => {
  const run = (...args) => spawnSync(process.execPath, [join(__dirname, 'run.cjs'), ...args], {encoding: 'utf8', env});
  const asked = JSON.parse(run('comparison', '--out', 'results', '--import', 'a.csv', '--import', 'b.json', '--dry-run', '--', '-p:WebDir=web').stdout);
  assert.deepEqual(asked.command.slice(0, 2), ['dotnet', 'test']);
  assert.equal(asked.command[asked.command.indexOf('--filter') + 1], 'FullyQualifiedName~EngineeringEvaluationTests.The_comparison');
  assert.equal(asked.command.at(-1), '-p:WebDir=web');
  assert.match(asked.out, /results$/);
  assert.equal(asked.import.length, 2);
  assert.match(JSON.parse(run('scenarios', '--dry-run').stdout).command.join(' '), /The_localized_scenario\|.*The_independent_scenario\|.*The_interacting_scenario/);
  assert.equal(run('everything').status, 2);
  assert.equal(run().status, 2);
  assert.equal(run('all', '--nope').status, 2);
});
