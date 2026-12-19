# V3-S4 · Event-Grounded Affect, Stress, Grief & Morale Momentum

[Society Sim v3](https://github.com/KennyG1990/society-sim/issues/143) · Scope v3 · Priority 4 of 7 · [Previous](2026-12-15-coalitions-norms.md) · [Next](2026-12-15-skills-apprenticeships-crews.md)

## Outcome

Add opt-in event-grounded psychological momentum (`affectVersion: 1`) tracking bounded per-actor stress, grief, resentment, and morale derived exclusively from witnessed outcomes (bereavement, insolvency, exposed betrayal, mutual-aid rescue, civic recognition), with deterministic time decay, social-support mitigation, and grounded affect citations inside `DecisionPackets` and `SourcedDialogue`.

## Contract and boundaries

Affect states are pure deterministic consequences of recorded simulation events plus tick decay and never depend on ungrounded LLM text generation (`rejectedHallucination` guard intact). All axes remain bounded `[0, 100]` (`stress`, `grief`, `resentment`, `morale`), initialized neutrally when unset so existing `behavior`/`deliberation`/`retrieval` behavior stays byte-compatible. High stress or grief may bias bounded `Behavior`/`Deliberation` option scoring only within host-approved action sets and never fabricate resources, bypass hard eligibility/safety refusals, or violate conservation. Audience-scoped `DecisionPackets` and `SourcedDialogue` expose affect summaries without leaking hidden causes the listener cannot observe.

## Build order and executable checks

1. Implement `AffectBook` with bounded axes, deterministic tick decay, event triggers (including `LifecycleBook` loss and `SocialDeception` expose hooks), and social recovery impulses.
2. Connect optional affect modifiers into `Behavior`/`Deliberation` scoring and grounded affect context cards into `DecisionPackets` / `SourcedDialogue`.
3. Wire `ModuleCatalog`, `EngineSession`, `ModuleCommands`, `docs/deliberation.md`, `docs/sourced-dialogue.md`, and `tests/check_affect_morale.py`.
4. Run `HostContract`, `check_deliberation.py`, `check_sourced_dialogue.py`, `check_gossip_contests_packets.py`, `check_lifecycle_care.py`, `check_district_handover.py`, and `verify-pr`.

## Acceptance and recovery

Disprove via negative controls: ungrounded LLM proposal cannot mutate affect values; unwitnessed distant tragedy causes zero grief spike; stress/morale stay clamped in `[0, 100]` across extended tick decay; disabled `affect` produces zero checkpoint bloat and legacy parity; deceased/departed actors reject new affect shocks; corrupted affect bounds fail `OpenVerified`. Retain verified `main` baseline `e36b74f` for rollback.
