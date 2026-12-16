# #194 Plan: Resumable Procedure Checkpoints (`ProcedureProgressVersion = 1`)

## Summary

Add opt-in `resumable: true` procedures with host-attested `checkpointOperation` and `continueOperation` (`"resume"` / `"abandon"`) checkpoints on `"behavior"` while preserving atomic default parity when `Resumable` is omitted.

## Architecture & Invariants

1. **Opt-in & parity:** `Operation.Resumable` defaults to `null` (`WhenWritingNull` keeps existing procedures, saves, and hashes identical). Non-resumable operations reject `checkpointOperation`.
2. **Unique checkpoints & conservation:** `OperationCheckpoint` enforces unique `checkpointId`, strictly monotonic `progress`, valid `remainingDuration`, cumulative conservation of units (`single` or `BOM`) and need effects without rollback, atomic debit of net step deltas, release of unconsumed remainder reservations and operation `CapacityClaim`s, and `plain`/`br2` checkpoint validation.
3. **Resumable execution & recovery:** While `"paused"`, carriers may rest, pursue other goals, deposit stationary custody, or transfer custody (`Cargo()` masks state/continuation fields so mid-walk `continueOperation` never breaks `Mismatched cargo`). Resuming consumes only the remainder (`remainingDuration`, non-zero remaining units/inputs, non-zero remaining effects) and grants one completion. Abandonment preserves intermediate condition for salvage or `returnOrder`.

## Verification

- Release builds (`TreatWarningsAsErrors=true`, 0 warnings/errors).
- `tests/HostContract/ProcedureProgress.cs` (10 scenarios covering opt-out parity, lab 3+1 disproof across `plain`/`br2` reload & rest, fabrication multi-pass BOM + seal, waiting/unknown-outcome block, resumed refusal/cancel, negative guards, abandonment/salvage/`returnOrder`, capacity/transfer/`Cargo`, stationary custody & flexible shortage protection, tamper & clone guards).
- `tests/check_procedure_progress.py` via packaged starter ZIP CLI + regression suite sweep + independent Challenger audit + live `Verify Candidate` CI.
