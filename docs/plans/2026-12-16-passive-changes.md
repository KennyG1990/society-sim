# Implementation Plan — Issue #190: Passive Condition Evolution for Deposited Subjects

## Summary
Add opt-in, host-attested passive condition evolution (`passiveChangeVersion: 1` on `behavior`) for stationary deposited subjects so unattended batches (lab curing, refrigeration loss/recovery/spoilage, developing eggs) can evolve via versioned `Procedure.PassiveTransitions` and `reportPassiveChange` without passing time alone minting proof, labor credit, or product.

## Files
- `src/SocietySim/Hosting/PassiveChanges.cs` (new): Public `PassiveTransition` and `PassiveChangeReport` records, `EngineSession.ReportPassiveChange`, observer/source/revision/quantity/transition validation, `observationId` replay idempotency, BFS passive reachability, batch history & post-batch checkpoint validation.
- `src/SocietySim/Hosting/Procedures.cs`: `Procedure.PassiveTransitions`, nullable `BatchState` / `OrderView` / `WorkImage` passive fields.
- `src/SocietySim/Hosting/StationaryCustody.cs`: Chain-aware `CheckDeposit` & `CheckPickup` (supporting early `"ready"` rescue on passive change before `readyAt`), `DepositOrder` expiry/terminal guards, `PickupBlocker` & `FindPickup` deadline/expiry/waiting/unrecoverable planning.
- `src/SocietySim/Hosting/OrderPlanning.cs`: `FindWork` expiry/terminal/dead-end handling (`"expired"`, `"unrecoverable"` -> `recovery: "returnOrder"`), `OrderView` passive fields.
- `src/SocietySim/Hosting/OrderSettlement.cs`: `CheckWork` & `SettleWork` strict `tick < ConditionExpiresAt` & `!ConditionTerminal` guards on `success: true`, clearing passive metadata only on confirmed op completion or condition change, `CaptureWork` & `RestoreWork` wiring.
- `src/SocietySim/Hosting/ShortageDispatch.cs`: Prevent claiming expired or terminal deposited shortage batches.
- `src/SocietySim/Hosting/ModuleCatalog.cs` & `src/SocietySim.Cli/ModuleCommands.cs`: `PassiveChangeVersion = 1` + `reportPassiveChange`.
- `docs/passive-changes.md`, `docs/stationary-custody.md`, `docs/procedures.md`, `tools/build_starter.py`: Documentation & starter ZIP inclusion.
- `tests/HostContract/PassiveChanges.cs`, `tests/HostContract/Program.cs`, `tests/check_passive_changes.py`, `tools/verifier-policy.json`: Exhaustive C# & Python disproof coverage (92 suites).

## Verification Plan
- All 5 Release builds (`-warnaserror`) succeed cleanly (`0w/0e`).
- `HostContract` passes including all `PassiveChangesContract` tests.
- `tests/check_passive_changes.py` passes across host & mixed modes, default & `br1` checkpoints, expiry/terminal/reopen/replay/tamper disproofs.
- Opt-out parity and regression suites pass (`check_district_handover.py` SHA-256 `fb5a70992299524b80a1e37a132aae2807d261a66caf5e134be6b7a0eda29514`, `check_combined_multidecade.py` p99 < 250 ms).
- Independent `research` Challenger signs off `0H/0M/0L — READY`; live PR `verify-pr` CI reaches `PROTECTED_VERIFIED` (`92/92 [PASS]`).
