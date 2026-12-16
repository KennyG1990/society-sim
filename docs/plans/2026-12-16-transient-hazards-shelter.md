# V4-S4 · Host-Attested Transient Hazards & Shelter-Seeking

[Society Sim v4](https://github.com/KennyG1990/society-sim/issues/174) · Origin [#172](https://github.com/KennyG1990/society-sim/issues/172) · Priority 4 of 6 · [Previous](2026-12-16-multi-input-bom-shortage-dispatch.md) · [Next](2026-12-16-discretionary-social-leisure.md)

## Outcome

Introduce an audited, time-bounded host hazard attestation (`reportHazard`) and optional site shelter metadata (`Sheltered`) so real-time hosts can declare transient global or per-site environmental risks that deterministically preempt exposed low-priority tasks (`interruptActivity` preserving partial progress), route actors to reachable shelter, and resume interrupted duties once cleared or expired.

## Contract and boundaries

- Game-agnostic terms only (`ConditionId`, `Scope: "global" | "site"`, `SiteIds`, `Severity`, `Kind`, `Tick`, `Until`, `Revision`, `Source`, `Active`).
- Zero impact on worlds that never declare `Sheltered` sites or attest hazards.
- Enforces monotonic per-`ConditionId` revisions and finite `Until` expiry fences; stale revisions and expired hazards have zero behavioral effect, and inaccessible shelter surfaces explicit diagnostics rather than oscillating trips.

## Build order and executable checks

1. Extend `Site` metadata and hazard tracking in `Behavior` checkpoints with validation on restore.
2. Integrate deterministic hazard-urgency arbitration and safe-route selection into `AutonomyPlanning.cs` and `ActivityProgress.cs`, preserving interrupted step progress for post-hazard resumption.
3. Wire `ModuleCatalog`, `EngineSession`, `ModuleCommands`, `DeltaFeed` hazard emissions, docs, `HostContract`, and negative-control test suites.

## Acceptance and recovery

Disprove via negative controls: expired `Until` never traps actors indoors; stale revisions are rejected; high-severity hazard preempts exposed outdoor work while preserving saved progress; unreachable shelter reports explicit blocked status instead of ping-pong movement.
