'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { spawnSync } = require('node:child_process');

function verify(t, suite, content) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'lt-result-'));
  const input = path.join(dir, 'raw');
  const output = path.join(dir, 'counts.json');
  t.after(() => {
    for (const file of [input, output]) if (fs.existsSync(file)) fs.unlinkSync(file);
    fs.rmdirSync(dir);
  });
  fs.writeFileSync(input, content);
  const shell = process.platform === 'win32' ? 'powershell.exe' : 'pwsh';
  const child = spawnSync(shell, ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File',
    path.join(__dirname, 'workflow-report.ps1'), '-Suite', suite, '-Report', input, '-Output', output],
    { encoding: 'utf8', windowsHide: true });
  assert.ifError(child.error);
  const json = fs.readFileSync(output, 'utf8').replace(/^\uFEFF/, '');
  assert.doesNotMatch(json, /PRIVATE-MARKER|lt-result-/);
  return { ok: child.status === 0, ...JSON.parse(json) };
}

function trx(name, outcome = 'Passed', total = 1) {
  return `<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
    <Results><UnitTestResult testName="LlamaTree.Tests.${name}" outcome="${outcome}"><Output>PRIVATE-MARKER</Output></UnitTestResult></Results>
    <ResultSummary outcome="Completed"><Counters total="${total}" passed="${outcome === 'Passed' ? total : 0}" failed="0"/></ResultSummary></TestRun>`;
}

test('the offline gate requires its named passing test and retains counts only', t => {
  const anchor = 'EngineeringWorkflowAcceptanceTests.Dirty_owner_duplicate_events_restarted_child_real_booking_moved_base_and_lost_deliveries';
  const failed = trx(anchor, 'Failed').replace('outcome="Completed"', 'outcome="Failed"').replace('failed="0"', 'failed="1"');
  const result = verify(t, 'github', failed);
  assert.equal(result.ok, false);
  assert.equal(result.failed, 1);
  assert.equal(result.evidence, 'failed');
  const good = verify(t, 'github', trx(anchor));
  assert.equal(good.ok, true);
  assert.equal(good.passed, 1);
  for (const value of [trx('Wrong.Test'), trx(anchor, 'NotExecuted'), trx(anchor, 'Passed', 0),
    trx(anchor, 'Failed'), '<broken/>']) assert.equal(verify(t, 'github', value).ok, false);
  const api = 'EngineeringApplicationHttpSampleTests.Given_to_a_session_the_driver_delivers_evidence_of_both_commits_that_the_judge_takes';
  assert.equal(verify(t, 'api', trx(api)).ok, true);
  assert.equal(verify(t, 'api', trx(anchor)).ok, false);
});

test('JavaScript discovery cannot succeed on zero, failures or missing results', t => {
  const tap = '# PRIVATE-MARKER\n# tests 2\n# pass 2\n# fail 0\n# cancelled 0\n# skipped 0\n# todo 0\n';
  assert.equal(verify(t, 'javascript', tap).ok, true);
  for (const bad of [tap.replaceAll('2', '0'), tap.replace('fail 0', 'fail 1'), '', tap + tap])
    assert.equal(verify(t, 'javascript', bad).ok, false);
});

test('a provisioned Chromium must run the DOM checks and a desktop is never granted to a PR', () => {
  const file = p => fs.readFileSync(path.resolve(__dirname, '../..', p), 'utf8');
  const workflow = file('.github/workflows/build.yml');
  for (const id of ['offline-workflows', 'workflow-javascript', 'chromium-smoke', 'interactive-windows-kit'])
    assert.ok(workflow.includes('  ' + id + ':'));
  assert.doesNotMatch(workflow, /pull_request_target|self-hosted|contents:\s*write|secrets\./);
  const chromium = file('tests/web/engineering-chromium.cjs');
  assert.match(chromium, /--dump-dom/);
  assert.doesNotMatch(chromium, /--no-sandbox/);
  assert.match(chromium, /data-workflow-result="passed"/);
  assert.match(file('tools/validate-engineering-windows.ps1'), /UserInteractive/);
});

test('a clean package must contain workflow assets and expose driver availability without launching the UI', t => {
  const probe = require('./workflow-package.cjs');
  assert.throws(() => probe.verify('HTTP v1 installed.'), /availability/);
  assert.doesNotThrow(() => probe.verify('HTTP v1 installed. Requires a trusted local profile.\nBrowser unavailable.\nNative desktop unavailable.'));
  assert.throws(() => probe.verify(''), /availability/);
});
