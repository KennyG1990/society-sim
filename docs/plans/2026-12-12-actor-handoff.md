# Per-actor execution handoff and recovery

[Portable societies](https://github.com/KennyG1990/society-sim/issues/16) · Scope v1 · Priority 1 of 6 · [Next](2026-12-12-social-intelligence.md)

## Outcome

A player can approach a travelling worker, intervene and leave. Peers continue on the same clock. The worker retains one identity, destination, pending action, reservation, learned history and outcome. The game controls physical execution while present. The engine decides what to try and owns its stock and need levels. A carrier's real cargo stays with its declared owner. This slice does not invent a second workday inventory.

## Contract and boundaries

Use the existing .NET session, JSON lines and starter. Keep fixed `sim` and `host` worlds compatible. Explicit `mixed` worlds start actors in simulation. Expose an execution query, conditional transfer and fenced reply. Require the actor, exact observed turn, pending token if any, next ownership revision and current session. A reconnect to the same process reads live authority. A reopened save creates a fresh session fence, independent of saved tokens. Gameplay and save bytes must remain deterministic.

A transfer changes who executes, never the pending step or its due tick. Returning unfinished work before it is due requires confirmation that physical execution stopped without effect. An unanswered due step stays held until reconciled. Do not infer success or failure from an unload, timeout or disconnect. Old ownership, wrong actor, stale batch or prior-session messages cannot apply an effect. A matching retry cannot grant resources twice.

The execution query is authoritative. An old batch can describe work since handed back. Even if the queue is split by a budget, a step at its due tick cannot be handed back as unexecuted. A durable physical success that now conflicts with a closed route, lost capability or expired input must stay unresolved. Reconcile the precondition or restore the last consistent pair. Never substitute a refusal, execute again or blindly patch a receipt to the latest session.

## Build order and executable checks

1. Add `tests/check_handoff.py`. Run it against the #14 starter. Confirm mixed execution is missing and fixed modes still pass. Exercise a two-site journey, finite stock, actor and peer.
2. Extend `src/SocietySim/Hosting/Autonomy.cs`, `AutonomyTypes.cs`, `AutonomyCheckpoint.cs` and a focused `ExecutionHandoff.cs`. Use the same queue, decision and settlement paths. Wire `EngineSession.cs`, `ModuleCatalog.cs` and `src/SocietySim.Cli/ModuleCommands.cs`. Assert the old settlement path cannot bypass a mixed ownership check.
3. Add `examples/modules/handoff.py` and `docs/handoff.md` to `tools/build_starter.py`. Pair the physical effect journal with a verified engine checkpoint. Crash between physical effect and receipt. After reopen, resend the recorded outcome without performing it again. Restore an earlier pair, reject the discarded reply and allow a different choice.
4. Run `python tests/check_handoff.py candidate.zip` and `python tests/check_autonomy_soak.py candidate.zip`. Check failure atomicity, deterministic final bytes, competing claims, stale authority, altered saves and repeated switches under load. Run the previous starter and behavior regressions. Retain the seed, failures, hashes and actual timings.

## Acceptance

Engine owner supplies the versioned API, executable adapter and recovery proof on the child task. A separate adapter owner must demonstrate actual entity unload, recycled handles and interrupted travel in a running host. Confirm a single physical consequence, intact memory and matching inventories on both save branches. Only an independently controlled verifier can qualify a release. If the host cannot journal effects, stop an uncertain handoff and retain the last matched pair. Restore the original binary with its original slot for rollback.
