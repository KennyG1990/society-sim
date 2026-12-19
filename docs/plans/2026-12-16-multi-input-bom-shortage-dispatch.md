# V4-S3 · Multi-Input Bills of Materials & Shortage-to-Order Dispatch

[Society Sim v4](https://github.com/KennyG1990/society-sim/issues/174) · Origin [#172](https://github.com/KennyG1990/society-sim/issues/172) · Priority 3 of 6 · [Previous](2026-12-16-audited-need-deltas.md) · [Next](2026-12-16-transient-hazards-shelter.md)

## Outcome

Extend `Procedures` (`Operation`) with optional multi-input resource bills of materials (`Inputs` alongside legacy single `Resource` + `Units`), and add portable shortage-to-order dispatch connecting open stock shortages (`commerce`/`markets` or behavior supply thresholds) to claimable `WorkOrder` tickets for host-executed actors without bypassing `Workday` ownership guards.

## Contract and boundaries

- Preserve 100% backward compatibility with existing single-input `Operation(Tool, Resource, Units)` definitions and saved `ProcedureImage` checkpoints.
- `Inputs` validates distinct positive resource requirements atomically before beginning or advancing an operation step, preserving exact custody conservation across save/restore and cancellation.
- Claimable shortage-driven orders assign a single deterministic claimant per order token, block workers owned by `Workday` (`HasAutonomousOrMarketHistory` / `ScheduledActors`), and requeue cleanly upon revocation, timeout, or actor retirement.

## Build order and executable checks

1. Extend `Procedures.cs`, `OrderPlanning.cs`, and `OrderSettlement.cs` to validate and settle multi-input BOMs deterministically.
2. Add shortage-order queue and claim rules compatible with host/mixed execution and custody recovery (`StationaryCustody.cs`, `OperationCancellation.cs`).
3. Wire `ModuleCatalog`, `EngineSession`, `ModuleCommands`, docs, `HostContract`, and dedicated negative-control tests in `tests/`.

## Acceptance and recovery

Disprove via negative controls: missing any single BOM ingredient blocks step execution cleanly; two actors cannot claim the same shortage order token; revoked work eligibility settlement preserves partial custody without leaking goods; `Workday` roster exclusion remains strictly enforced.
