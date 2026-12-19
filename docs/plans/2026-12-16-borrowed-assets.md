# #195 Plan: Borrowed Reusable Assets (`BorrowedAssetsVersion = 1`)

## Summary

Add opt-in persistent custody tracking, return planning, handoff, update, and physical settlement for borrowed reusable assets (`BorrowedAssetsVersion = 1` on `"behavior"`), independent of ordinary `WorkOrder` batches and `CapacityClaim`s, across `plain` and `br2` checkpoints as well as `host` and `mixed` execution modes.

## Architecture & Invariants

1. **Opt-in & zero default regressions:** When no assets are borrowed (`assets.Count == 0`), `CaptureAssets()` returns `null`, `AutonomyImage.Assets` is omitted (`WhenWritingNull`), `Autonomy.Advance` skips due-asset wakes, and existing saves/hashes remain unchanged.
2. **Singleton exclusivity & lifecycle guards:** Checked-out (`"borrowed"` / `"missing"`) assets cannot be re-borrowed, holders cannot retire or switch execution owner (`Transfer`) while carrying active loans, and sites holding returned `"available"` assets cannot retire. Active loan return sites tolerate downstream site retirement on reload (`checkRetired: false`) while planning skips retired sites cleanly.
3. **Autonomous obligation & arbitration:** Obligation persists across `WorkOrder` completion, return, transfer, cancellation, or abandonment. `PlanDueAssetReturn` evaluates prearranged returns whenever `DueTick`, `UseUntilTick`, `ReturnRequested`, or `DueOnOrderId` termination triggers, arbitrates via `Importance * 100` against `Need` (`plan.Value`), hazards, and active `WorkOrder`s without letting blocked orders starve overdue returns, and avoids tight same-tick wake loops (`Choice.Tick < tick`).
4. **Full mutation & physical settlement surface:** `borrowAsset`, `handoffAsset`, `updateAssetReturn`, `reportAssetState` (`"worn" | "missing" | "recovered"`), and `assetStatus` support host-attested custody relays, alternate recipients/sites, loss recovery, idempotent replay, physical `AssetProof` return settlement, and digest-protected `ValidateAssets` verification on reload.

## Verification

- Release builds across all 5 projects (`TreatWarningsAsErrors=true`, `0` warnings/errors).
- `tests/HostContract/BorrowedAssets.cs`: End-to-end coverage of lender disproof & recovery, `DueOnOrderId` persistence across cancellation/completion/transfer, `UseUntilTick` expiration vs ongoing work, mobile handoffs & `updateAssetReturn`, `worn`/`missing`/`recovered` state reports, alternative permitted recipients when original lender retires, negative double-borrow / tampered-return guards, `mixed` mode host/sim execution, retirement & site guards, defensive cloning, and recomputed `AssetDigest` tamper rejection across `plain` and `br2`.
- `tests/check_borrowed_assets.py` (repo & packaged starter ZIP): CLI & module verification, prearranged return & recovery, mobile handoffs, and `mixed` session handoff.
- Full regression sweep, independent Challenger audit, and live CI `Verify Candidate` verification.
