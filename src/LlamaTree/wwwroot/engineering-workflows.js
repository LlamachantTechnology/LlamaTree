(function (root) {
  'use strict';

  function fields(s) {
    const [post, read] = s.steps;
    return { id: s.id, version: s.version, intent: s.intent, required: s.required, profile: s.profile, fixture: s.fixture,
      timeoutSeconds: s.timeoutSeconds, path: post.path, start: post.body.start, end: post.body.end,
      expected: post.expect.json.code, status: post.expect.status, count: read.expect.json.count };
  }
  function spec(v) {
    const number = (x, min, max) => {
      if (!/^\d+$/.test(String(x)) || +x < min || +x > max) throw new Error('Check the expected status, count and time limit.');
      return +x;
    };
    if (!/^\/(?!\/)/.test(v.path) || v.path.includes('\\') || !v.expected.trim() || !v.start || !v.end)
      throw new Error('Use a relative path and give both times and the expected response.');
    return { schema: 1, id: v.id, version: v.version, intent: v.intent, required: v.required, profile: v.profile, driver: 'http',
      fixture: v.fixture, timeoutSeconds: number(v.timeoutSeconds, 1, 3600), steps: [
        { id: 'contained', action: 'postJson', path: v.path, body: { start: v.start, end: v.end },
          expect: { status: number(v.status, 100, 599), json: { code: v.expected } } },
        { id: 'unchanged', action: 'getJson', path: v.path, expect: { status: 200, json: { count: number(v.count, 0, 1000000) } } }
      ] };
  }
  function confirmation() {
    let shown;
    return {
      show(run, version, text, id) { shown = { run, version, text, id }; },
      take(run, version, text) {
        const old = shown;
        shown = null;
        return old && old.run === run && old.version === version && old.text === text ? old.id : null;
      }
    };
  }
  function visible(enabled, session) {
    return !!enabled && !!session?.id && !session.serverId;
  }

  // No call on opening a dialog. Reading a repository, starting a process and changing
  // a remote have separate controls. All host strings are displayed as text nodes.
  function mount(h, request, enabled, session, run, initialUrl) {
    if (!visible(enabled, session)) return null;
    const node = h('section', { class: 'engineering-workflows' });
    const status = h('div', { class: 'help', role: 'status', 'aria-live': 'polite' });
    const output = h('div', { class: 'workflow-output' });
    const content = h('div', {});
    const gate = confirmation();
    let busy = false, choices, startSpec, linkedUrl;
    const envelope = { id: session.id, actor: 'person', run: run?.runId ?? 'start', version: run?.version ?? 0 };
    const call = (kind, args = {}) => request('engineering.' + kind, { ...args, ...envelope });
    const line = (s) => h('div', { class: 'help' }, s);
    const box = (title, input) => h('label', {}, title, input);
    const text = (value = '', max = 200) => h('input', { type: 'text', value, maxlength: String(max), spellcheck: 'false' });
    const check = (checked) => h('input', { type: 'checkbox', checked: !!checked });
    const button = (name, work) => h('button', { class: 'btn', type: 'button', onclick: async (event) => {
      if (busy) return;
      busy = true;
      const target = event.currentTarget;
      target.disabled = true;
      status.textContent = 'Checking…';
      try { await work(); if (status.textContent === 'Checking…') status.textContent = 'Done.'; }
      catch (e) { status.textContent = e.message || 'This request could not be completed.'; }
      finally { busy = false; target.disabled = false; }
    } }, name);
    function print(value, depth = 0) {
      if (value === null || value === undefined) return line('Unavailable');
      if (typeof value !== 'object') return h('pre', { tabindex: depth ? undefined : '0' }, String(value));
      if (depth > 8) return h('pre', { tabindex: '0' }, JSON.stringify(value, null, 2));
      const entries = Object.entries(value);
      if (!entries.length) return line('None');
      if (Array.isArray(value)) return h('ol', {}, ...value.map(v => h('li', {}, print(v, depth + 1))));
      return h('dl', {}, ...entries.flatMap(([name, val]) => [
        h('dt', {}, name.replace(/([a-z])([A-Z])/g, '$1 $2')), h('dd', {}, print(val, depth + 1))
      ]));
    }
    function result(value) {
      const note = value?.uncertain ? 'Publication not confirmed. Read the remote state again.' : value?.message;
      status.textContent = note || 'Updated.';
      output.replaceChildren(print(value));
    }
    function present(preview, confirm, snapshot, approved) {
      const exact = JSON.stringify(preview.shown);
      const original = snapshot();
      gate.show(envelope.run, envelope.version, exact, preview.id);
      const confirmButton = button(confirm, async () => {
        const id = gate.take(envelope.run, envelope.version, exact);
        output.replaceChildren();
        if (!id || snapshot() !== original) throw new Error('Fields changed. Review a new preview.');
        await approved({ action: preview.action, preview: id, shown: preview.shown });
      });
      output.replaceChildren(h('strong', {}, 'Review before approving'), print(preview.shown),
        confirmButton, button('Discard preview', () => output.replaceChildren()));
      confirmButton.focus();
    }
    const url = text(initialUrl || '', 600);
    const add = check(false);
    const basic = { id: text('booking.overlap'), profile: text('booking-api-v1'), fixture: text('one-booking-0900-1200-utc'),
      path: text('/bookings'), start: text('2030-01-15T10:00:00Z'), end: text('2030-01-15T11:00:00Z'),
      status: text('409'), expected: text('overlap'), count: text('1'), timeoutSeconds: text('30') };
    const requirement = check(true);
    const scenario = () => spec({ ...Object.fromEntries(Object.entries(basic).map(([k, el]) => [k, el.value.trim()])),
      required: requirement.checked, version: 1, intent: 'bugFix' });
    const appIntro = line('Starting a local application can run its build and launch commands. HTTP is built in. Browser scenarios in the advanced list require Playwright and matching Chromium. Native scenarios require the Windows UI Automation helper and an unlocked interactive session. The driver uses a private desktop. Check with --engineering-drivers.');
    const advanced = h('textarea', { rows: '4', maxlength: '96000', spellcheck: 'false' });
    const definitions = () => {
      if (!advanced.value?.trim()) return [{ scenario: scenario() }];
      const entries = JSON.parse(advanced.value);
      if (!Array.isArray(entries) || !entries.length) throw new Error('Enter a nonempty list of scenarios.');
      return entries;
    };
    const current = () => JSON.stringify(definitions());
    function application() {
      const app = h('details', {}, h('summary', {}, 'Running application'), appIntro);
      if (!run) {
        const names = ['Scenario', 'Trusted profile', 'Fixture', 'Relative path', 'Start time', 'End time',
          'Expected HTTP status', 'Expected error code', 'Expected stored count', 'Timeout in seconds'];
        app.append(box('Include application checks', add), line('Post a time interval, then read the collection independently to check that nothing extra was stored.'),
          ...Object.values(basic).map((el, i) => box(names[i], el)), box('Required', requirement),
          h('details', {}, h('summary', {}, 'Multiple or withheld scenarios'),
            line('Optional JSON array with scenario, new and withheld fields. When filled, replaces the overlap form above.'),
            box('Advanced scenario list', advanced)),
          button('Preview launch and expectations', async () => {
            const original = current();
            const preview = await call('app.preview', { applications: definitions() });
            if (original !== current()) throw new Error('Fields changed during preview. Check again.');
            present(preview, 'Approve for this start', current, async (value) => {
              startSpec = { value, text: current() };
              add.checked = true;
              status.textContent = 'Approved for this start. Editing any field requires another preview.';
            });
          }));
      } else {
        app.append(button('Inspect scenarios, assertions and cleanup', async () => {
          const r = await call('app.inspect');
          result(r);
          for (const p of r.proposals) output.append(button('Review ' + p.scenario + ' · ' + p.reason, async () => {
            const preview = await call('app.preview', { proposal: p.id });
            present(preview, preview.shown.weakens ? 'Approve changed or weaker requirement' : 'Approve revision',
              () => p.id, async (value) => result(await call('app.save', value)));
          }));
          for (const file of r.artifacts) output.append(button('Inspect ' + file.name, async () =>
            result(await call('app.artifact', { artifact: file.id, invocation: file.invocation }))));
        }));
      }
      return app;
    }
    function pull() {
      const panel = h('details', { open: !!initialUrl }, h('summary', {}, 'Pull request'),
        line('Linking reads GitHub using your account. Checking a repair fetches code and runs your checks. A child uses AI capacity. Sending a branch, draft or reply changes GitHub. A push or retry can spend CI minutes.'),
        box('GitHub pull request URL', url));
      if (!run) {
        panel.append(button('Review link after starting', () => {
          linkedUrl = url.value.trim();
          if (!linkedUrl) throw new Error('Enter the pull request URL.');
          status.textContent = 'Open the pull request section after starting to confirm this link.';
        }));
        return panel;
      }
      const args = { featureBranch: text(), baseBranch: text('main'), files: h('textarea', { rows: '3', maxlength: '12000' }),
        check: text(), expected: text('', 1000), minutes: text('10'), tokens: text('10000'), cap: text('2'),
        workflow: text(), thread: text(), finding: text(), change: text(), checks: text(), unsupported: text(), remaining: text() };
      const values = () => Object.fromEntries(Object.entries(args).map(([key, el]) => [key, el.value.trim()]));
      const snapshot = () => JSON.stringify([url.value, values()]);
      const pairs = (...keys) => keys.map(([key, label]) => box(label, args[key]));
      const send = async (value) => result(await call('pr.confirm', value));
      const plan = (action, label, approve, extra = {}) => button(label, async () => {
        const fields = snapshot();
        const proposal = await call('pr.plan', { ...values(), ...extra, action });
        if (fields !== snapshot()) throw new Error('Fields changed during preview. Check again.');
        present(proposal, approve, snapshot, send);
      });
      const inspect = async (kind) => {
        const r = await call('pr.' + kind);
        result(r);
        for (const a of r.actions || []) if (['unknown', 'dispatched'].includes(a.status) ||
          (!r.number && a.operation === 'createDraft' && a.status === 'confirmed'))
          output.append(button('Read back ' + a.operation, async () => result(await call('pr.recover', { operation: a.operationId }))));
      };
      panel.append(button('Look up link', async () => {
        const input = url.value.trim();
        const shown = await call('pr.link', { url: input });
        if (url.value.trim() !== input) throw new Error('The URL changed. Look it up again.');
        present(shown, 'Link and observe', snapshot, send);
      }), button('Refresh from GitHub', () => inspect('refresh')),
        button('Inspect watch, checks and budget', () => inspect('inspect')),
        button('Pause', () => inspect('pause')), button('Resume', () => inspect('resume')),
        button('Revoke', () => inspect('revoke')), button('Stop', () => inspect('stop')),
        h('details', {}, h('summary', {}, 'Policy and budget'),
          line('Observation alone cannot repair or publish. Local repair starts a child after approval.'),
          line(choices.canBindPush === true ? 'Publishing requires an individual confirmation or a bounded grant.' :
            'Unattended pushes are off. The Git account may differ from the GitHub API account. A branch can be deleted and recreated at the same commit. Check your Git credentials and branch before confirming each push.'),
          ...[['observe', 'Observe'], ['repairLocally', 'Repair locally'], ['publishRepairs', 'Publish approved repairs']]
            .map(([policy, name]) => plan('policy', name, 'Confirm ' + name, { policy }))),
        h('details', {}, h('summary', {}, 'Repair and publication'),
          ...pairs(['files', 'Exact files, one per line'], ['check', 'Failing check name'], ['expected', 'Expected behaviour'],
            ['minutes', 'Minutes per attempt'], ['tokens', 'Tokens per attempt']),
          plan('repair', 'Fetch and test both commits to draft a repair', 'Start a local repair'),
          line('In a repair child, enter the original failing check name. Both actions repeat local checks. The first can start an independent review.'),
          button('Run checks on the child and base combination', async () => result(await call('pr.checkRepair', values()))),
          button('Assess the reviewed combination', async () => result(await call('pr.assessRepair', values()))),
          ...(choices.canBindPush === true ? [...pairs(['cap', 'Cumulative repair cap']),
            plan('grant', 'Review a one-hour grant', 'Approve bounded repairs and pushes')] : []),
          ...pairs(['featureBranch', 'New feature branch'], ['baseBranch', 'Base branch']),
          plan('branch', 'Prepare a draft branch', 'Approve the destination only'),
          plan('push', 'Inspect diff and destination', 'Push this exact commit'),
          plan('createDraft', 'Review draft', 'Open this draft on GitHub')),
        h('details', {}, h('summary', {}, 'Public reply and CI retry'),
          ...pairs(['thread', 'Thread ID or blank for conversation'], ['finding', 'Finding'], ['change', 'Change'], ['checks', 'Checks'],
            ['unsupported', 'What could not be checked'], ['remaining', 'Remaining work']),
          plan('reply', 'Review public reply', 'Post this reply'),
          ...pairs(['workflow', 'Failed workflow run ID']),
          line('Check the minute allowance in Repair and publication before retrying.'),
          plan('retry', 'Review failed jobs and cost', 'Retry failed jobs')));
      return panel;
    }

    function draw(options) {
      choices = options;
      const pr = check(options.pullRequests), apps = check(options.applications);
      const list = [box('GitHub pull requests', pr), box('Running application tests', apps),
        button('Save project options', async () => {
          const next = await call('options.save', { revision: choices.revision, pullRequests: pr.checked, applications: apps.checked });
          startSpec = linkedUrl = null;
          output.replaceChildren();
          draw(next);
        })];
      if (options.pullRequests) list.push(pull());
      if (options.applications) list.push(application());
      content.replaceChildren(...list);
    }

    if (run?.workflows) {
      const facts = run.workflows;
      node.append(...['project', 'application', 'github', 'publication', 'next'].map(k => line(facts[k])));
    }
    node.append(button('Project options and checks', async () => draw(await call('options'))), content, status, output);
    return { node, approval() {
      if (!choices?.applications || !add.checked) return undefined;
      if (!startSpec || current() !== startSpec.text) throw new Error('Preview and approve the application launch before starting.');
      return { ...envelope, ...startSpec.value };
    }, link() { return choices?.pullRequests && url.value.trim() === linkedUrl ? linkedUrl : null; } };
  }
  const api = { fields, spec, confirmation, visible, mount };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.EngineeringWorkflows = api;
})(globalThis);
