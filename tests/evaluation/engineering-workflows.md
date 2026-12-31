# Offline engineering workflow acceptance

Use a disposable checkout, an empty LLAMATREE_DATA directory and the repository's test SDK. Restore dependencies and build first. For the run, allow Git only the file protocol, use the local package cache, block outbound connections and allow loopback. Keep production accounts out of this environment.

```sh
export GIT_ALLOW_PROTOCOL=file
export GIT_TERMINAL_PROMPT=0
export LLAMATREE_DATA="$(mktemp -d)"
dotnet test tests/LlamaTree.Tests --no-build --filter 'FullyQualifiedName~EngineeringWorkflowAcceptanceTests' --logger 'console;verbosity=detailed'
dotnet test tests/LlamaTree.Tests --no-build --filter 'FullyQualifiedName~EngineeringGitHub|FullyQualifiedName~EngineeringApplication|FullyQualifiedName~EngineeringWorkflowDesktopTests'
node --test tests/web/engineering-workflows.test.js
```

Check the discovered, executed, skipped and failed counts. A missing sample, locked desktop or skipped test cannot provide positive coverage. Keep a separate result for each OS and architecture. The fixture itself never instantiates a network-enabled GitHub client. A handler serves the repository lookup. In-memory adapters record subsequent calls. Git uses a temporary bare repository. The service is real and binds to loopback. This does not sandbox arbitrary candidate code.

## Reading the trial

`Dirty_owner_duplicate_events_restarted_child_real_booking_moved_base_and_lost_deliveries` exercises a repository with staged, unstaged and untracked work. It uses a known-good control, two expected platform checks, two approved application cases and a scripted reviewer. The grader reads the booking truth table from outside both writer scopes.

1. A bad tests-only submission has green scripted checks. Compare the stored count with the overlap requirement and require the normal offer to disappear.
2. Deliver a failed check and a review twice. The check funds the repair. The review is sorted separately and has no independent spending authority. Interrupt after saving the child, reopen and require the reserved ID. Confirm the scope, inherited requirements and the owner's checkout.
3. Run the real HTTP cases on the correction and require a separate clean review. Move the base after the push preview. The old confirmation must leave a superseded entry without a receipt. Compare the new combination's tree with the independently constructed one, reject the failed combination and keep the candidate's result.
4. Simulate an upstream branch refresh. Repair the new head and review again. Lose the push and thread-reply responses after the host acts. Reopen between loss and reconciliation. Check both receipts twice. Require one branch update, one reply, fresh hosted CI and a stop on the next failure. Inspect the saved record offline and compare the board, lead and exported facts.

Ordinary project results, worker output, platform jobs and host time are scripted. The test measures the HTTP application, journal, Git operations, coordinator and evidence checks. The false-fix control uses an isolated copy of the same sample. It does not consume a linked repair attempt. No live agent, provider billing, browser or native desktop is exercised.

## Additional controls

| Boundary | Test or test class |
| --- | --- |
| Old or same-name green job | `A_rerun_that_is_of_another_commit_does_not_stand_for_this_head`, `A_check_of_the_same_name_from_another_app_does_not_turn_a_failure_green` |
| Stale reviewer request or changed destination | `EngineeringGitHubResponseTests`, `EngineeringGitHubPublicationTests`, `EngineeringGitHubHeadTests` |
| Grant drift and exhaustion | `Any_drift_pauses_without_dispatch_and_requires_a_new_approval`, `Checking_the_last_reserved_child_uses_its_own_slice_but_a_new_child_is_blocked` |
| No authority from workers, edited previews or imported records | `EngineeringWorkflowDesktopTests` and the JavaScript confirmation tests |
| Misleading response, no persistence, duplicate persistence, stale service, changed combination | `EngineeringApplicationJudgmentBookingTests` and `Every_case_of_the_table_driven_against_the_real_service_comes_to_what_the_table_says` |
| Port ownership and cleanup on restart | `EngineeringApplicationSessionTests`, `A_reserved_go_left_by_a_restart_is_closed_as_interrupted_and_cannot_complete_a_later_attempt` |
| Missing adapter | `An_uninstalled_driver_is_explicit_and_a_declined_go_has_no_launch_or_repair`. A real browser and interactive Windows validation remain separate. |
| Private diagnostics | `The_record_says_what_each_scenario_came_to_with_where_it_came_from_and_what_is_kept_and_no_seeded_secret` |

## Counting

Use the trial output for attempt counts, duplicate deliveries, head changes, children, confirmations, lost responses, elapsed time, active time and simulated CI wait. Count a final candidate SHA once per trial. False acceptance divides independently incorrect Verified submissions by all Verified submissions. Unnecessary withholding divides independently correct submissions without Verified by all independently correct submissions. A target combination has its own judgement. It cannot erase a candidate result. Driver contradictions use only determinate observed outcomes. Unavailable or inconclusive results remain separate. A zero denominator means insufficient observations. Costs and usage are unknown.

For a comparative trial, first freeze the unseen tasks, grading table, retry limits and budget. Record a single-agent arm, the same team configuration without these features and the same team with both enabled. Blind the grader where possible. Obtain the owner's sample size, duration, spend cap and separate authorization for external actions before any live trial.
