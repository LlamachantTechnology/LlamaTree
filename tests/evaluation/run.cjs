// Runs the evaluation fixtures through "dotnet test": one scenario, all three, or the comparison.
// Nothing here starts a model or uses the network; every attempt is a script (see docs/evaluation.md).
//
//   node tests/evaluation/run.cjs <localized|independent|interacting|scenarios|comparison|all>
//        [--out <folder>] [--import <file>]... [--dry-run] [-- <more arguments for dotnet test>]
const {spawnSync} = require('node:child_process');
const {join, resolve, delimiter} = require('node:path');

const tests = 'FullyQualifiedName~EngineeringEvaluationTests';
const filters = {
  localized: tests + '.The_localized_scenario',
  independent: tests + '.The_independent_scenario',
  interacting: tests + '.The_interacting_scenario',
  scenarios: ['localized', 'independent', 'interacting'].map(s => `${tests}.The_${s}_scenario`).join('|'),
  comparison: tests + '.The_comparison',
  all: tests,
};

const args = process.argv.slice(2);
const more = args.includes('--') ? args.splice(args.indexOf('--')).slice(1) : [];
const what = args.shift();
const imports = [];
let out = null, dry = false;
while (args.length > 0) {
  const arg = args.shift();
  if (arg === '--out' && args.length > 0) out = resolve(args.shift());
  else if (arg === '--import' && args.length > 0) imports.push(resolve(args.shift()));
  else if (arg === '--dry-run') dry = true;
  else usage(`"${arg}" isn't an option of this script, or needs a value.`);
}
if (!Object.hasOwn(filters, what ?? '')) usage(what ? `"${what}" isn't something this runs.` : 'Say what to run.');

function usage(why) {
  console.error(`${why}\nnode tests/evaluation/run.cjs <${Object.keys(filters).join('|')}> [--out <folder>] [--import <file>]... [--dry-run] [-- <more arguments for dotnet test>]`);
  process.exit(2);
}

// The rows and the comparison are printed as each test's output, and written to --out as files when it is given.
const command = ['test', join(__dirname, '..', 'LlamaTree.Tests'), '--filter', filters[what], '--logger', 'console;verbosity=detailed', ...more];
const env = {...process.env, DOTNET_CLI_UI_LANGUAGE: 'en'};
if (out) env.LLAMATREE_EVALUATION_OUT = out;
if (imports.length > 0) env.LLAMATREE_EVALUATION_IMPORT = imports.join(delimiter);
if (dry) {
  console.log(JSON.stringify({command: ['dotnet', ...command], out, import: imports}));
  process.exit(0);
}
const ran = spawnSync('dotnet', command, {stdio: 'inherit', env});
if (ran.error) console.error(`dotnet couldn't be started: ${ran.error.message}`);
process.exit(ran.status ?? 1);
