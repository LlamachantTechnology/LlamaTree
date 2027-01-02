const {spawnSync} = require('node:child_process');
const {writeFileSync, mkdtempSync} = require('node:fs');
const {join} = require('node:path');
const dir = mkdtempSync(join(process.cwd(), 'reports-'));
const group = `const {describe,test}=require('node:test');
describe('math',()=>{ test('one',()=>{}); test('two',()=>{}); });`;
for (const [name,extra,expected] of [
  ['mixed', "test('overlap',()=>{throw Error('overlap')});", 1],
  ['deleted', '', 0]
]) {
  const file = join(dir, name + '.test.cjs');
  writeFileSync(file, group + '\n' + extra);
  const result = spawnSync(process.execPath, ['--test','--test-reporter=junit',file],
                           {encoding:'utf8'});
  if (result.status !== expected) throw Error(result.stderr || 'Unexpected runner exit');
  writeFileSync(join(dir, name + '.xml'), result.stdout);
  console.log(name, 'runner', result.status, dir);
}
