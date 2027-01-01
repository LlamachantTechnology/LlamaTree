'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '../../src/LlamaTree/wwwroot');
const flow = require(path.join(root, 'engineering-workflows.js'));

test('preview off creates no control, request or background work', () => {
  const forbidden = () => assert.fail('UI or transport called while off');
  assert.equal(flow.mount(forbidden, forbidden, false, { id: 'lead' }), null);
  assert.equal(flow.visible(true, { id: 'lead' }), true);
  assert.equal(flow.visible(true, { id: 'lead', serverId: 'remote' }), false);
});

test('form fields reproduce the approved HTTP contract, including the independent read', () => {
  const spec = require('../fixtures/engineering-facts/v1/app-spec.booking-overlap.json');
  const fields = flow.fields(spec);
  assert.deepEqual(flow.spec(fields), spec);
  assert.throws(() => flow.spec({ ...fields, path: 'https://example.invalid' }));
  assert.throws(() => flow.spec({ ...fields, expected: '' }));
  assert.equal(flow.spec({ ...fields, expected: 'changed' }).steps[0].expect.json.code, 'changed');
  assert.equal(flow.spec({ ...fields, count: '0' }).steps[1].expect.json.count, 0);
});

test('the application panel explains the optional browser without assuming installation', () => {
  const source = fs.readFileSync(path.join(root, 'engineering-workflows.js'), 'utf8');
  assert.match(source, /Playwright/);
  assert.match(source, /Chromium/);
  assert.match(source, /--engineering-drivers/);
  assert.doesNotMatch(source, /Only HTTP is available/);
});

test('a browser prompt alone offers a separate masked failure picture for one launch', () => {
  const ui = fs.readFileSync(path.join(root, 'app.js'), 'utf8');
  assert.match(ui, /run\.applicationPrompt\.browser &&/);
  assert.match(ui, /Run once with masked failure screenshot/);
  assert.match(ui, /'Run once' : 'Do not start'/);
});

test('edits, a newer run and a second click cannot send an old confirmation', async () => {
  const gate = flow.confirmation();
  gate.show('r', 1, 'exact', 'once');
  assert.equal(gate.take('r', 2, 'exact'), null);
  gate.show('r', 1, 'exact', 'again');
  assert.equal(gate.take('r', 1, 'edited'), null);
  gate.show('r', 2, 'exact', 'current');
  assert.equal(gate.take('r', 2, 'exact'), 'current');
  assert.equal(gate.take('r', 2, 'exact'), null);
});

test('both desktop sections use native buttons, labels, live status, keyboard focus and text', () => {
  const ui = fs.readFileSync(path.join(root, 'engineering-workflows.js'), 'utf8');
  for (const word of ['Pull request', 'Running application', 'Publication not confirmed', 'aria-live', "h('button'", "h('label'"]) assert.ok(ui.includes(word), word);
  assert.match(fs.readFileSync(path.join(root, 'app.css'), 'utf8'), /\.engineering-workflows[^{}]*:focus-visible/);
  assert.match(fs.readFileSync(path.join(root, 'index.html'), 'utf8'), /engineering-workflows\.js/);
});

function panel(run, options = {}, inspect) {
  const calls = [];
  const h = (tag, attrs, ...children) => ({ tag, value: '', ...attrs, children: children.flat(), focus() {},
    append(...items) { this.children.push(...items); }, replaceChildren(...items) { this.children = items; } });
  const request = async (type, data) => {
    calls.push({ type, data });
    if (type === 'engineering.options') return { applications: true, pullRequests: true, ...options };
    if (type === 'engineering.pr.inspect' && inspect) return inspect;
    return { id: 'approval', action: data.action || 'startApp', shown: { diff: 'one\ntwo', check: 'changed' } };
  };
  const ui = flow.mount(h, request, true, { id: 'lead' }, run);
  const list = n => n?.children ? [n, ...n.children.flatMap(list)] : [n];
  const find = name => list(ui.node).find(x => x?.children?.includes(name));
  const click = name => {
    const btn = find(name);
    assert.equal(btn?.tag, 'button', name);
    return btn.onclick({ currentTarget: btn });
  };
  return { ui, calls, click, find, list: () => list(ui.node) };
}

test('advanced scenario list keeps the approved new and withheld flags and edits invalidate the click', async () => {
  const { ui, click, find, calls } = panel();
  await click('Project options and checks');
  const area = find('Advanced scenario list')?.children[1];
  assert.ok(area);
  const entries = [{ scenario: { id: 'held.second' }, new: true, withheld: true }];
  area.value = JSON.stringify(entries);
  await click('Preview launch and expectations');
  assert.deepEqual(calls.at(-1).data.applications, entries);
  await click('Approve for this start');
  assert.equal(ui.approval().preview, 'approval');
  area.value = '[]';
  assert.throws(() => ui.approval());
});

test('GitHub shows both limits and only offers an individual push', async () => {
  const { click, find, list } = panel({ runId: 'local', version: 1 });
  await click('Project options and checks');
  assert.equal(find('Review a one-hour grant'), undefined);
  assert.ok(find('Inspect diff and destination'));
  assert.ok(find('Review draft'));
  assert.ok(find('Fetch and test both commits to draft a repair'));
  const text = list().filter(n => typeof n === 'string').join(' ');
  assert.match(text, /Git account/);
  assert.match(text, /recreated/);
});

test('confirmed draft readback remains available until the run saves the numbered link', async () => {
  for (const number of [null, 7]) {
    const { click, calls, find } = panel({ runId: 'local', version: 1 }, {}, { number,
      actions: [{ operation: 'createDraft', operationId: 'draft1', status: 'confirmed' }] });
    await click('Project options and checks');
    await click('Inspect watch, checks and budget');
    if (number) assert.equal(find('Read back createDraft'), undefined);
    else {
      await click('Read back createDraft');
      assert.equal(calls.at(-1).type, 'engineering.pr.recover');
      assert.equal(calls.at(-1).data.operation, 'draft1');
    }
  }
});

test('each outward action shows the exact content before its dedicated confirmation', async () => {
  const { click, calls, list } = panel({ runId: 'local', version: 1 }, { canBindPush: true });
  await click('Project options and checks');
  for (const [plan, approve, action] of [
    ['Inspect diff and destination', 'Push this exact commit', 'push'],
    ['Review draft', 'Open this draft on GitHub', 'createDraft'],
    ['Review public reply', 'Post this reply', 'reply'],
    ['Review failed jobs and cost', 'Retry failed jobs', 'retry'],
    ['Review a one-hour grant', 'Approve bounded repairs and pushes', 'grant']
  ]) {
    const before = calls.length;
    await click(plan);
    assert.equal(calls.length, before + 1);
    assert.equal(calls.at(-1).type, 'engineering.pr.plan');
    assert.ok(list().includes('one\ntwo'));
    await click(approve);
    assert.equal(calls.at(-1).type, 'engineering.pr.confirm');
    assert.equal(calls.at(-1).data.shown.diff, 'one\ntwo');
    assert.equal(calls.at(-1).data.action, action);
  }
});

test('checking a child and reading its combined review are separate from sending', async () => {
  const { click, calls } = panel({ runId: 'child', version: 1 });
  await click('Project options and checks');
  await click('Run checks on the child and base combination');
  assert.equal(calls.at(-1).type, 'engineering.pr.checkRepair');
  await click('Assess the reviewed combination');
  assert.equal(calls.at(-1).type, 'engineering.pr.assessRepair');
  assert.equal(calls.length, 3);
});
