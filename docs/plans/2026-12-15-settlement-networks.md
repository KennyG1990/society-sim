# V3-S6 · Inter-Settlement Networks, Caravans & Delayed Rumors

[Society Sim v3](https://github.com/KennyG1990/society-sim/issues/143) · Scope v3 · Priority 6 of 7 · [Previous](2026-12-15-skills-apprenticeships-crews.md) · [Next](2026-12-15-host-ergonomics-deltas-forks.md)

## Outcome

Add an opt-in multi-settlement topology module (`settlementNetworkVersion: 1`) modeling inter-settlement routes, dispatchable freight/migration caravans with custody-safe in-transit inventories, bilateral trade agreements or embargoes, and explicit travel-time delays on news and rumors so misinformation can outrun corrective truth across distant nodes.

## Contract and boundaries

Single-settlement manifests never incur network topology overhead or emit `"network"` checkpoint fields. Caravans operate on deterministic tick schedules over declared routes (`distance`, `risk`, `embargo` rules), keeping every actor, escort coin, and cargo lot in accountable custody across dispatch, interception/delay, partial loss, and arrival — zero duplicated goods or stranded ghosts if a save/reload occurs mid-transit. Rumors traveling via courier/caravan retain `originTick` alongside `arrivalTick >= originTick + latency`, letting newer local truths supersede stale arriving rumors strictly under existing `Social` epistemic precedence.

## Build order and executable checks

1. Implement settlement graph, route latencies, treaties/embargoes, and caravan transit state machine with mid-journey checkpoint continuity.
2. Connect caravan cargo/coin transfers to `Commerce`/`AccountLedger` and delayed message delivery queues to `Social` / `Chronicle`.
3. Connect comparative settlement metrics and safety/embargo shocks to optional host migration signals (`LifecycleBook`).
4. Wire `ModuleCatalog`, `EngineSession`, `ModuleCommands`, `docs/commerce.md`, `docs/social.md`, and `tests/check_settlement_networks.py`; run `HostContract`, `check_settlement.py`, `check_procurement.py`, `check_journey_stops.py`, `check_social.py`, `check_district_handover.py`, and `verify-pr`.

## Acceptance and recovery

Disprove via negative controls: embargoed settlement pair rejects caravan dispatch; mid-transit cargo cannot be spent or sold at origin or destination until arrival receipt settles; faster false rumor arrives before slower official correction without erasing firsthand witness superiority; interrupted caravan reopen preserves exact transit ticks and cargo digest; tampered in-flight manifest fails `OpenVerified`. Retain verified `main` baseline `e36b74f` for rollback.
