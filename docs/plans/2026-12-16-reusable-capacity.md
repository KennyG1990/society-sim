# Implementation Plan — Issue #189: Coordinate Reusable Capacity Across Concurrent Operations Without Consuming Stock

## Summary
Add opt-in, domain-agnostic reusable capacity coordination (`reusableCapacityVersion: 1` on `behavior`) so hosts can model exclusive or pooled reusable assets (charging cradles, centrifuges, nesting cavities) without consuming stock, including cross-site/other-work planning fallback, operator-outliving `"custody"` deposits, ownership rotation, permission revocation, idempotent release replay, and unresolved unknown-outcome persistence across checkpoints.

## Files
- `src/SocietySim/Hosting/ReusableCapacity.cs` (new): Public contracts (`OperationCapacity`, `CapacityReport`, `CapacityClaim`, `CapacityRelease`, `CapacityQuery`, `CapacityPoolView`, `CapacityStatusView`), `EngineSession` partial APIs (`ReportCapacity`, `ReleaseCapacity`, `CapacityStatus`), derived occupancy, claim token lifecycle, deposit/transfer/return bindings, revocation propagation, confirmed release & replay checks, checkpoint restore validation.
- `src/SocietySim/Hosting/Procedures.cs`: `Operation.Capacity`, `WorkIntent.CapacityClaim` (with `Equals`/`GetHashCode`), `OrderView.CapacityClaim`, `WorkImage` nullable capacity fields, `TransferOrder` token rotation, `ReturnOrder` claim release.
- `src/SocietySim/Hosting/OrderPlanning.cs`: `FindWork` capacity lookup (`CapacityId` or `Kind`), prior failure revision sensitivity, multi-site/other-work fallback, `BeginWork`/`ReserveWork` atomic claim creation, `OrderStatus` blocker/claim reporting.
- `src/SocietySim/Hosting/OrderSettlement.cs`: `CheckWork`, `SettleWork` revocation/bounds enforcement & `"held"`/`"operation"`/`"collected"` transitions, `CaptureWork` & `RestoreWork` wiring.
- `src/SocietySim/Hosting/StationaryCustody.cs`: `DepositReceipt` nullable `CapacityClaimId`/`CapacityId`/`CapacitySlots`, atomic deposit validation & binding.
- `src/SocietySim/Hosting/OperationCancellation.cs`: `CancellationRecord.CapacityRevision` tracking and checkpoint validation.
- `src/SocietySim/Hosting/AutonomyPlanning.cs`: Hold un-deposited `"capacityHeld"` batch cleanly at site.
- `src/SocietySim/Hosting/HabitatChanges.cs`, `TerminalActors.cs`, `ShortageDispatch.cs`: Site/actor retirement guards and shortage deposit claim handoff/reclaim.
- `src/SocietySim/Hosting/ModuleCatalog.cs` & `src/SocietySim.Cli/ModuleCommands.cs`: `ReusableCapacityVersion = 1` + `reportCapacity`/`releaseCapacity`/`capacityStatus`.
- `docs/reusable-capacity.md`, `docs/procedures.md`, `docs/stationary-custody.md`, `tools/build_starter.py`: Documentation & starter inclusion.
- `tests/HostContract/ReusableCapacity.cs`, `tests/HostContract/Program.cs`, `tests/check_reusable_capacity.py`, `tools/verifier-policy.json`: Full C# and Python disproof coverage (91 suites).

## Verification Plan
- All 5 Release builds (`-warnaserror`) succeed with zero warnings/errors.
- `HostContract` passes including all 7 `ReusableCapacityContract` suites.
- `tests/check_reusable_capacity.py` passes all 10 `#189` disproof controls in host and mixed execution modes (`br1` and default checkpoints) plus tamper checks.
- Opt-out parity and regression suites pass (`check_district_handover.py` SHA-256 `fb5a70992299524b80a1e37a132aae2807d261a66caf5e134be6b7a0eda29514`, `check_combined_multidecade.py` p99 < 250 ms).
- Independent `research` Challenger signs off `0H/0M/0L — READY`; live PR `verify-pr` CI reaches `PROTECTED_VERIFIED` (`91/91 [PASS]`).
