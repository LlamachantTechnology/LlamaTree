'use strict';
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { spawnSync } = require('node:child_process');

function verify(text) {
  for (const pattern of [/^HTTP v[1-9]\d* installed\./m, /trusted local profile/,
    /^Browser unavailable\./m, /^Native desktop unavailable\./m])
    if (!pattern.test(text)) throw new Error('Missing driver availability evidence.');
}

function check(root) {
  const exe = path.join(root, process.platform === 'win32' ? 'LlamaTree.exe' : 'LlamaTree');
  const www = path.join(root, 'wwwroot');
  for (const file of ['app.js', 'engineering-workflows.js', 'index.html'])
    if (!fs.statSync(path.join(www, file)).size) throw new Error('Missing workflow asset.');
  if (!fs.readFileSync(path.join(www, 'index.html'), 'utf8').includes('engineering-workflows.js'))
    throw new Error('The package does not load the workflow controls.');
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'lt-driver-check-'));
  const preview = path.join(folder, 'engineering.json');
  const env = { ...process.env, LLAMATREE_DATA: folder };
  function run(code) {
    const result = spawnSync(exe, ['--engineering-drivers'], { cwd: folder, env, windowsHide: true,
      timeout: 30000, encoding: 'utf8' });
    if (result.status !== code) throw new Error('Unexpected package probe exit ' + result.status);
    return result.stdout;
  }
  if (!run(3).includes('preview') || fs.readdirSync(folder).length)
    throw new Error('A clean profile must start with the preview off.');
  fs.writeFileSync(preview, '{"preview":true}', { flag: 'wx' });
  verify(run(0));
  fs.unlinkSync(preview);
  fs.rmdirSync(folder);
  console.log('Packaged workflow controls present. HTTP installed. Browser and native desktop unavailable.');
}

if (require.main === module) check(path.resolve(process.argv[2]));
module.exports = { verify };
