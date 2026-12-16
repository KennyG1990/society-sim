# V3-S5 · Skill Mastery, Multi-Shift Apprenticeships & Crew Projects

[Society Sim v3](https://github.com/KennyG1990/society-sim/issues/143) · Scope v3 · Priority 5 of 7 · [Previous](2026-12-15-affect-morale.md) · [Next](2026-12-15-settlement-networks.md)

## Outcome

Upgrade individual craft progression and collaborative builds with opt-in capabilities (`skillMasteryVersion: 1`, `apprenticeshipVersion: 1`, `crewProjectVersion: 1`): actor skills rise through verified `Workday`/`Procedure` completions and slowly rust under disuse, multi-shift master–apprentice contracts combine paid instruction with supervised shifts under strict conflict checks, and crew-based projects coordinate multi-actor role stages, pooled materials, and partial-failure handoffs.

## Contract and boundaries

Preserves single-actor `Instruction`, `Projects`, `Workday`, and `Agreements` semantics unchanged when disabled. Skill gain requires an actual confirmed completion receipt (`workday` or `procedures`) — failed, cancelled, or fraudulent shifts grant zero mastery. Apprenticeship shifts obey double-booking guards across `ProductionShift` and `Behavior`, settle stipulated tuition/stipends via `AccountLedger`, and cleanly release or reassign custody on departure or termination. Crew project pooled inputs enforce strict material/lot conservation and isolate stage blockers when a single specialist no-shows so contributed assets are recoverable rather than orphaned.

## Build order and executable checks

1. Implement deterministic skill gain/rust tracking keyed by actor and skill domain with integer scaling bounds.
2. Implement multi-shift master–apprentice agreements, supervised attendance checks, and tuition/stipend ledger settlement.
3. Extend `Projects` with multi-role crew stages, pooled inventory custody, stage readiness verification, and fallback reassignment/refund on member drop.
4. Wire `ModuleCatalog`, `EngineSession`, `ModuleCommands`, `docs/procedures.md`, `docs/portable-workday.md`, `docs/institutions.md`, and `tests/check_skills_crews.py`; run `HostContract`, `check_workday.py`, `check_procedures.py`, `check_projects.py`, `check_stationary.py`, `check_district_handover.py`, and `verify-pr`.

## Acceptance and recovery

Disprove via negative controls: cancelled/uncompleted work awards zero skill gain; overlapping master/apprentice shifts on the same tick are rejected; crew project stage cannot finish before prerequisite pooled materials are committed; absent member pauses dependent stage while refunding or reassigning committed lots without duplication; checkpoint tamper fails `OpenVerified`. Retain verified `main` baseline `e36b74f` for rollback.
