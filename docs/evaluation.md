# Evaluation tools

Optional tools for comparing ways of getting a change made: one agent alone, an engineering run with one writer, a run that chooses for itself, a run made to use a team, and results brought in from other tools. They are for someone working on LlamaTree itself; nothing in the app uses them.

**What they are not.** The scenarios that ship here are scripted: every "attempt" is a set of files written down in advance, and no model writes anything. Scripted fixtures support no competitive claim, about LlamaTree or about anything else. They show that the tools count correctly. Real trials, their budgets, how often each is repeated, which platforms they cover and whether anything is published are the owner's to decide and to run. Nothing here makes a paid call, starts an agent or uses the network.

## What is here

| What | Where |
| --- | --- |
| The score, the rows it is worked out from, and the reader for files of rows and for a run's record | `src/LlamaTree/Teams/Engineering/Evaluation/` |
| Three scenarios, each a manifest anyone may read | `tests/evaluation/scenarios/` |
| Each scenario's grading data, kept apart | `tests/evaluation/private/` |
| The builder and runner that replay a scenario, and the tests of all of it | `tests/LlamaTree.Tests/EngineeringEvaluationFixtures.cs`, `tests/LlamaTree.Tests/EngineeringEvaluationTests.cs` |
| A script that runs them | `tests/evaluation/run.cjs` |
| A file of made-up rows, to show the format | `tests/evaluation/sample-import.csv` |
| The plan's Appendix B script, its test, and the two reports it wrote | `tests/evaluation/reports.cjs`, `tests/evaluation/reports.test.cjs`, `tests/evaluation/reports/` |

You need Git and the .NET SDK. Node is needed only for `run.cjs` and for Appendix B. Nothing needs Python.

## The scenarios

A scenario is two files.

**The manifest** (`tests/evaluation/scenarios/<id>.json`, format 1) is what a tool under test may be given:

- `start.fixture.files`: the starting revision, as the files of the first commit of a disposable repository, and `start.fixture.tree`: the Git tree those files make, the same on every machine.
- `issue`: the request, as a person would write it.
- `requiredBehaviour`: what must hold afterwards.
- `allowedTools`: what may be used.
- `tasks`: the pieces of the work, each with the files it may change (`scope`).
- `check`: the project's own check, a command a writer can run.
- `grading.rules`: the rules the result is graded by, in words.
- `attempts`: the scripted attempts (below).

**The grading file** (`tests/evaluation/private/<id>.grading.json`) is private: the evaluator's files, the command that runs it, the values it expects, and what each scripted attempt should be graded as. A manifest that holds any of these (`evaluator`, `expected`, `expectedOutcomes`, `grader`) is refused. When a scenario is built, the repository goes in one folder and the evaluator in a folder beside it, never inside: a writer's worktree is a checkout of the repository, so it holds no file of the evaluator and no value it expects. For a real trial, keep the grading file somewhere the tool under test cannot read at all; a folder beside the repository only keeps it out of the worktree, and the evaluator runs with your own permissions on code the attempt wrote.

| Scenario | The change | Scripted attempts |
| --- | --- | --- |
| `localized` | One file: bookings that only touch are wrongly refused (the plan's booking example). | nothing changed; the test weakened so that it always passes; the rule replaced by a constant; the fix; never finished |
| `independent` | Three limits, each in a file of its own, each a task with its own scope. | each task on its own branch, then merged; a wrong value with the project's check widened to let it through; never finished |
| `interacting` | More workers and more connections from one pool (the plan's pool example): each change passes the project's check alone, and together they fail it. | each alone, taken as ready without checking them together; both with the check weakened; both with the pool raised; never finished |

Each scenario has at least one attempt that is right, one that passes the project's own check and is wrong, and one that never finishes. The last is a marker in the manifest (`"timeout": true`): nothing is run for it and nothing is waited for.

The checks and the evaluators are small projects for `dotnet msbuild`, so they run the same on Windows, Linux and macOS.

### What replaying an attempt does

1. Builds the repository in a temporary folder with real Git, with a fixed author and date, and puts the evaluator in the folder beside it.
2. Commits the attempt's files on a branch of its own from the starting revision. An attempt with `parts` gets a branch for each task, the project's check is run on each alone, and the branches are merged.
3. Runs the project's check on what the attempt hands over. What the scripted tool "says" is settled here, before the evaluator runs: ready when the check passes, not ready when it fails. An attempt with `"readyFrom": "eachPart"` goes by its parts alone and never by the merged result.
4. Runs the evaluator on the same commit. It accepts by ending with 0.
5. Writes one row.

## Running them

From the top of the repository. Each command builds the tests first.

```sh
# one scenario
dotnet test tests/LlamaTree.Tests --filter "FullyQualifiedName~EngineeringEvaluationTests.The_localized_scenario" --logger "console;verbosity=detailed"
dotnet test tests/LlamaTree.Tests --filter "FullyQualifiedName~EngineeringEvaluationTests.The_independent_scenario" --logger "console;verbosity=detailed"
dotnet test tests/LlamaTree.Tests --filter "FullyQualifiedName~EngineeringEvaluationTests.The_interacting_scenario" --logger "console;verbosity=detailed"

# the comparison: all three scenarios, and whatever you bring in
dotnet test tests/LlamaTree.Tests --filter "FullyQualifiedName~EngineeringEvaluationTests.The_comparison" --logger "console;verbosity=detailed"

# every test of the evaluation tools
dotnet test tests/LlamaTree.Tests --filter "FullyQualifiedName~EngineeringEvaluationTests"
```

With the detailed logger, each test prints its rows and its scores. Two variables change what the comparison does:

- `LLAMATREE_EVALUATION_OUT`: a folder. Each scenario writes `<id>.rows.json` there, and the comparison writes `rows.json`, `comparison.json` and `comparison.txt`.
- `LLAMATREE_EVALUATION_IMPORT`: files of rows to add to the comparison, separated by `;` on Windows and `:` elsewhere.

`tests/evaluation/run.cjs` sets them for you, on any system:

```sh
node tests/evaluation/run.cjs localized
node tests/evaluation/run.cjs scenarios
node tests/evaluation/run.cjs comparison --out evaluation-results --import tests/evaluation/sample-import.csv
node tests/evaluation/run.cjs all
```

Anything after `--` is passed to `dotnet test`, for instance `-- "-p:WebDir=C:\path\to\web"` in a checkout whose `web` folder has no `node_modules`. `--dry-run` prints the command and runs nothing.

## The rows

Every attempt becomes one row. A file of rows is JSON (an array of rows, or `{ "format": 1, "rows": [...] }`) or CSV (a first line of field names, then a line for each row; a cell that holds a comma, a quote or a line break is in double quotes, with a quote inside it doubled). `tests/evaluation/sample-import.csv` is an example; its rows are made up.

| Field | What it holds |
| --- | --- |
| `scenario` | The scenario's id. Required. |
| `arm` | `solo` (one agent alone), `oneWriter`, `auto`, `forcedTeam` (three ways of running LlamaTree) or `imported` (another tool). Required. |
| `kind` | `simulated` or `live`. Required: no row is assumed to be either. |
| `tool` | The tool's name and version, for your own reading. |
| `attempt` | Which attempt of the scenario. |
| `ready` | What the tool said of its own result: `ready`, `notReady` or `timedOut`. |
| `graded` | What the evaluator said: `accepted`, `rejected` or `timeout`. An attempt that timed out is graded `timeout`, and no other is. |
| `elapsedSeconds` | From the request to the tool's last word. |
| `humanInterventions` | How many times a person had to step in. |
| `spend` | What the attempt cost, as it was measured. |
| `spendUnit` | What `spend` is in (`USD`, `tokens`, …). Costs in different units are never added up. |
| `excluded` | Why this row is left out of the scores. A row with a reason here is counted nowhere and is listed, with the reason, under its arm. |
| `note` | Anything else worth saying. |
| `record` | The path of a LlamaTree run's `record.json`, relative to this file (below). |

**A number that is absent is unknown, and stays unknown.** Leave a field out, give it `null`, or leave its cell empty, and the score counts it as not measured; write `0` and it is a measured nought. A field the reader doesn't know (a `cost` column, say) is reported and not read, so a cost under another name is never taken for a cost of nothing. A row that can't be read is listed under **COULD NOT BE READ** with what is wrong with it; it is never dropped without a word.

### Bringing in a LlamaTree run

A run's record (**Write this run's record…**, see [Workflows and collaborators](teams.md)) knows what LlamaTree said and what the run took. It can't know which scenario it was, which arm, or what your evaluator said. So write a row that gives those and names the record:

```json
[
  { "scenario": "interacting", "arm": "auto", "kind": "live", "tool": "LlamaTree", "graded": "accepted", "record": "runs/first/record.json" }
]
```

What the row leaves out is read from the record:

- `ready`: `ready` when the record's decision is **verified**, or is **checks passed** with the checks passed by the rules as they are now and your examples not contradicted. `notReady` when the checks passed only by the rules of an earlier LlamaTree, when no checks were agreed or the record doesn't say its checks passed, when an example you gave was contradicted, when you accepted the result as it is (LlamaTree didn't say it was ready; you did), or when the run had no result. The row's note says which. A record never says a run timed out: write `"ready": "timedOut", "graded": "timeout"` in the row when it did.
- `elapsedSeconds`: the run's minutes.
- `humanInterventions`: the decisions you made in the run.
- `spend`: the tokens its sessions used, in `tokens`, and only when every session is counted. When any session isn't, the total is less than the run used, so the spend is unknown and the row's note says how many sessions are missing. A record gives no cost in money.

What the row itself gives stands. If the row's `ready` differs from the record's, that is reported.

## The scores

For each arm, and within it for each scenario:

- **Accepted changes per attempt.** Every attempt is in the denominator: the ones that were rejected and the ones that timed out too. One accepted, one rejected and one timed out is one in three.
- **Said ready and the grader rejected**: an incorrect ready decision.
- **Said not ready and the grader accepted**: a valid change withheld.
- **Elapsed time** and **how often a person stepped in**, added up over the attempts where each is known, with how many are unknown.
- **Measured spend per accepted change**: everything spent on the arm's attempts, failed ones included, divided by the changes accepted. It is `unknown` when nothing was accepted, when any attempt's cost is missing (it says how many of how many), or when the costs are in different units.
- **Exclusions**: each excluded row, with its reason.

### Simulated and live

A **simulated** row comes from a scripted attempt. Its outcome is real in one sense only: real Git made the commit, the real check and the real evaluator ran on it. Who "wrote" it, how long it "took", what it "cost" and which arm it is filed under are all the script's. A **live** row comes from a real run that you made and brought in.

The two are kept apart in every output: the comparison has a `SIMULATED` part and a `LIVE` part, and no number takes from both. The score refuses rows of both kinds together.

## Appendix B of the plan

`tests/evaluation/reports.cjs` is the plan's script, unchanged. It writes two JUnit reports with Node's own test runner: `mixed.xml`, where a group of two passes and a third case, outside every suite, fails; and `deleted.xml`, the same without that case. A reader that only looks inside suites sees two passing tests in both.

```sh
# in an empty folder: prints "mixed runner 1 <folder>" and "deleted runner 0 <folder>", and returns 0
node /path/to/LlamaTree/tests/evaluation/reports.cjs

# the same, checked: the failing case stands outside the suite in the first report and is gone from the second
node --test tests/evaluation/reports.test.cjs

# what LlamaTree's report reader makes of the two reports
dotnet test tests/LlamaTree.Tests --filter "FullyQualifiedName~EngineeringEvaluationTests.The_report_reader|FullyQualifiedName~EngineeringEvaluationTests.Appendix_Bs_script"
```

The last runs two tests. One reads the reports kept in `tests/evaluation/reports/` (written by Node 24.18.0, with the machine's name and folder taken out) and needs no Node. The other runs the script with the Node on this machine and reads what it wrote; it is skipped, saying so, where Node isn't installed. Both hold the reader to the same verdicts: the first report is a failed step with three tests, one of them failed and known by name, whatever the runner's exit code; the second passes on its own, and held against the first it shows the lost case by name.

## Engineering workflow acceptance

Use the [offline trial and control matrix](../tests/evaluation/engineering-workflows.md) to reproduce the GitHub simulation and loopback application checks. Keep scripted workers, real service observations, hosted platform results and any later live agent trial in separate rows. Record the exact source commit, OS and architecture, profile, driver, observed commit, exclusions and redaction state.

A preview of an imported run is historical. It cannot provide a take command, execute the imported driver, restore publication rights or issue a write. Replay with `--run` can execute ordinary project commands, so inspect them first. To compare an application result, use a separately trusted local profile and fresh invocation. Preserve the old record and explain differences in expected values, observed values and target.
