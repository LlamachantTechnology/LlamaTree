// This exercises LlamaTree's controls on an image with Chrome already installed.
// It never installs a browser, loads a project or provides the application browser driver.
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const { spawnSync } = require('node:child_process');
const executable = process.env.CHROMIUM_EXECUTABLE;
if (!executable || !path.isAbsolute(executable) || !process.env.RUNNER_TEMP)
  throw new Error('A provisioned Chromium and a disposable runner are required.');
function run(args) {
  const result = spawnSync(executable, args, { encoding: 'utf8', timeout: 30000, windowsHide: true });
  if (result.status !== 0) throw new Error('Chromium failed to run.');
  return result.stdout;
}
const version = run(['--version']).match(/(?:Chromium|Google Chrome) ([0-9.]+)/);
if (!version) throw new Error('Missing browser version.');
const profile = fs.mkdtempSync(path.join(process.env.RUNNER_TEMP, 'workflow-smoke-'));
const page = pathToFileURL(path.join(__dirname, 'engineering-chromium.html'));
const dom = run(['--headless', '--disable-background-networking', '--disable-component-update',
  '--disable-sync', '--no-first-run', '--no-default-browser-check', '--disable-extensions',
  '--host-resolver-rules=MAP * ~NOTFOUND', '--user-data-dir=' + profile, '--dump-dom', page.href]);
if (!dom.includes('<body data-workflow-result="passed">')) throw new Error('The workflow controls did not pass.');
fs.writeFileSync('chromium-counts.json', JSON.stringify({ suite: 'workflow DOM', browser: version[1], passed: 1 }));
