# V4-S1 · Reconcilable Target Stock & Scaled Dynamic Habitat Topology

[Society Sim v4](https://github.com/KennyG1990/society-sim/issues/174) · Origin [#172](https://github.com/KennyG1990/society-sim/issues/172) · Priority 1 of 6 · [Next](2026-12-16-audited-need-deltas.md)

## Outcome

Enable real-time hosts to monotonically reconcile external stock additions, removals, or depletions on existing behavior targets (`reconcileTarget`, `targetReconciliationVersion: 1`) without deleting sites or corrupting active reservations, while scaling dynamic habitat limits (`2048` sites, `64` neighbors per site, `256` targets per site, `65536` habitat revisions) and providing opt-in `br2` habitat change folding (`RetainHabitatChanges`, `habitatCompactionVersion: 1`).

## Contract and boundaries

- All vocabulary remains 100% domain-agnostic (`TargetReconciliation`, `targetId`, `units`, `revision`, `tick`, `source`, `reason`).
- When `reconcileTarget` and `RetainHabitatChanges` are not used, checkpoint `Image`, `AutonomyImage`, `EpochSummary`, and `plain`/`br1`/`br2` save digests remain byte-for-byte identical.
- `reconcileTarget` enforces monotonic `Revision` (idempotent on exact replay, throws on conflicting payload or stale revision), `Tick == behavior.Now`, `0 <= Units <= ResourceRule.Capacity`, and `Units >= Reserved` so active action reservations are never undermined.
- Opt-in `br2` habitat folding (`CompactionPolicy.RetainHabitatChanges`) folds only revisions strictly older than every active `Mind.Step.MapRevision`, `Participant.Last.Intent.MapRevision`, and `StopRecord.Stop.MapRevision` / `Trip.MapRevision`, preserving SHA-256 hashes of folded changes for post-fold replay validation and rejecting conflicting or tampered `FoldedMap` checkpoints.

## Build order and executable checks

1. Extend `BehaviorDefinitions.cs` (`TargetReconciliation`, `TargetStock.ReconciliationRevision`), `Behavior.cs` (`Store.LastReconciliation`, `ReconcileTarget`, `SiteOfTarget`), and `BehaviorCheckpoint.cs` validation.
2. Raise `Behavior` habitat bounds (`MaxSites = 2048`, `MaxNeighborsPerSite = 64`, `MaxTargetsPerSite = 256`, `MaxHabitatChanges = 65_536`), unify `CurrentMapRevision`, add `FoldedHabitat` compaction/restore (`HabitatChanges.cs`, `AutonomyCheckpoint.cs`, `AutonomyPlanning.cs`, `OrderPlanning.cs`, `JourneyStops.cs`), and add opt-in `RetainHabitatChanges` / `FoldedHabitatChanges` (`CompactCheckpoint.cs`, `EngineSession.cs`).
3. Expose `reconcileTarget` and capabilities in `ModuleCatalog.cs` and `ModuleCommands.cs`; update docs (`habitat.md`, `runtime-behavior.md`, `checkpoint-encoding.md`, `module-api.md`), `verifier-policy.json`, `HostContract`, and `tests/check_target_reconciliation_topology.py`.
4. Verify via Release builds (`0w/0e`), `HostContract`, `check_target_reconciliation_topology.py`, `check_habitat.py`, `check_journey_stops.py`, `check_epoch_compaction.py`, `check_combined_multidecade.py` (`p99 < 250 ms`), `check_district_handover.py`, `check_compact.py`, independent Challenger (`0H/0M/0L — READY`), and live `verify-pr` CI.

## Acceptance and recovery

Disprove via negative controls: lowering target units below `Reserved` is rejected; negative units, exceeding capacity, stale revision, wrong tick, or conflicting replay are rejected; folded habitat revisions still reject conflicting `reviseHabitat` calls; active `Step.MapRevision` and `JourneyStop` pins are never folded away; tampered `LastReconciliation` or `FoldedMap` fails checkpoint restore. Retain verified `v3/universal-sim` commit `ce4a0ec` for rollback.
