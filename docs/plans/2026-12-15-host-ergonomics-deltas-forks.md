# V3-S7 · Host Ergonomics: Typed Delta Feed, Counterfactual Forking & Inspector

[Society Sim v3](https://github.com/KennyG1990/society-sim/issues/143) · Scope v3 · Priority 7 of 7 · [Previous](2026-12-15-settlement-networks.md)

## Outcome

Provide real-time host integration ergonomics (`deltaFeedVersion: 1`, `forkSessionVersion: 1`, `inspectorVersion: 1`) so adapters (such as Vintage Story `vs-villagers`) consume incremental cursor-based typed state/event deltas per tick without full polling, run isolated read-only or ephemeral counterfactual previews via in-memory checkpoint forks (`forkSession` / `Fork()`), and query structured truth-vs-belief diagnostic views (`inspectActor`) cleanly off the main render loop.

## Contract and boundaries

Zero overhead unless subscribed (`beginDeltaFeed` / `pollDeltas`); delta sequences are strictly monotonic, cursor-idempotent, and exclude private/forbidden secrets unless explicitly querying privileged diagnostic views. Counterfactual forks acquire NO persistent `.lock` file, cannot overwrite any disk slot or mutate parent `EngineSession` state (`Dispose()` frees fork completely), and enforce strict memory/tick budgets. `inspectActor` exposes unified diagnostics (`truth` bindings/balances/custody vs. `Social` beliefs, active deceptions, `affect`, `skills`, and visible `Chronicle` entries) behind explicit inspection mode (`world` vs. `actor`) so host UIs never accidentally confuse omniscient debug data with NPC speech context.

## Build order and executable checks

1. Implement bounded ring-buffered typed `DeltaFeed` instrumentation across mutating session operations and `pollDeltas(sinceCursor, limit)` cursor protocol.
2. Implement `EngineSession.Fork()` / temporary ephemeral session branching from in-memory captured snapshot (`Image`) with strict write-isolation guards.
3. Implement `inspectActor` unified diagnostic aggregator (`ActorInspector.cs`) separating world-truth facts from `actor`-POV beliefs, active deceptions, affect, and skills.
4. Wire `ModuleCatalog`, `EngineSession`, `ModuleCommands`, `docs/module-api.md`, `docs/integrator-howto.md`, and `tests/check_host_ergonomics.py`; run `HostContract`, full `check_starter.py`, `check_combined_multidecade.py`, `check_verifier_boundary.py`, `check_district_handover.py`, and `verify-pr`.

## Acceptance and recovery

Disprove via negative controls: fork mutations (transfers, deaths, chronicle entries, ticks) leave parent session digest and disk slot byte-identical; `Save()`/`BeginSave()` on an unslotted fork is rejected; delta cursor replay returns identical slice without duplicates or missed events; `inspectActor(view="actor")` omits unexposed lies and hidden world truths; full starter + 1,000-actor combined peak check meets existing `p99 < 250 ms` frame budget. Retain verified `main` baseline `e36b74f` for rollback.
