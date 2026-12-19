# Sprint A: Runtime Longevity, Gauge Reconciliation, Open-Ended Hazards & Lockless Checkpoint Export

- **Issues:** `#269`, `#272` (open-ended hazards + lockless checkpoint export/restore), `#273` (`WorkOrder`/`Shortage` + `HazardRecord` runtime eviction)
- **Thread / Audit:** `#274`
- **Branch:** `v6/realtime-strategy-core`
- **Rollback Point:** `550c1307f8cd588d4e3fc0cecbd7214a6a431245` (`V6-S1 #259`, CI run `50468668296`)

## Locked Contract & Acceptance Criteria

1. **Need Gauge Reconciliation (`NeedReconciliationVersion = 1`, `#269`):**
   - `public sealed record NeedReconciliation(string World, string ActorId, string NeedId, int Level, long Revision, long Tick, string Source, string Reason, bool Wake = true)`
   - `NeedLevel.ReconciliationRevision` (`long?`, omitted from JSON when null).
   - `EngineSession.ReconcileNeedLevel(NeedReconciliation request)` updates the current level and `LastReconciliation` revision in-place without consuming `MaxNeedDeltas` (`65,536`) quota, sharing identical wake/priority/relief/discretionary preemption logic with `ReportNeedDelta`.
   - Exact replay at the same revision returns `false` before clock/departure/transit checks; conflicting payloads at the same revision, skipped/stale revisions, invalid levels, departed/retired/in-transit actors, unknown actors/needs, and wrong worlds throw.

2. **Runtime Rolling `NeedDelta` Compaction (`RuntimeLongevityVersion = 1`, `#269`):**
   - Strictly enabled when `checkpointEncoding == "br2"` and `CompactionPolicy.RetainNeedDeltas < MaxNeedDeltas` (`65,536`).
   - When `needDeltas.Count >= Math.Min(MaxNeedDeltas, Math.Max(retain * 2, retain + 256))`, `ApplyNeedDelta` folds the oldest `needDeltas.Count - retain` entries into `foldedNeedDeltaHashes` in memory (capped by `MaxFoldedNeedDeltas = 1_000_000`), preserving duplicate replay/conflict checks both before saving and across `br2` saves.
   - `plain` and `br1` modes never fold at runtime and continue to enforce `MaxNeedDeltas` and reject `CompactedNeedDeltas`.

3. **Open-Ended Hazards (`Until: null`) & Opt-In Settled Hazard Pruning (`#272`, `#273`):**
   - `HazardReport.Until`, `HazardView.Until`, and `HazardRecord.Until` become `long?`.
   - Active open-ended hazards (`Until: null`) remain effective indefinitely without renewal until explicitly cleared (`Active: false`), integrate safely with `NextHazardEventTick` and `Discretionary` wake delays, and reject tampered checkpoints with `Active: true, Until: null, ExpiryEmitted: true`.
   - When `checkpointEncoding == "br2"` and `CompactionPolicy.RetainSettledHazards` (`0..256`) `< 256`, `ReportHazard` deterministically prunes older settled hazards (`!Active` or already-emitted expiry `tick >= Until`) not pinned by any `Mind.Shelter?.ConditionId`, while still rejecting #257 when opt-out (`null`/`256`) or when all 256 slots are active or pinned.

4. **Opt-In Settled `WorkOrder` / `ShortageOrder` Runtime Pruning (`#273`):**
   - When `checkpointEncoding == "br2"` and `CompactionPolicy.RetainSettledOrders` (`0..4096`) `< 4096`, `OpenOrder`, `PostShortageOrder`, and `ClaimShortageOrder` deterministically prune older settled/returned/delivered batches or unbatched terminal shortages not pinned by any `Mind`, `CapacityClaim`, `ReleasedCapacity`, `WorkCompletion`, or active `AssetLoan.DueOnOrderId`.
   - Pruning cleans `subjects`, `usedOperationCheckpoints`, `passiveHistory`, `passiveById`, `passiveByDeposit`, and linked shortage maps so `CaptureWork` / `RestoreWork` invariants hold; still rejects #4,097 when opt-out (`null`/`4096`) or when all 4,096 slots are active or pinned.

5. **Lockless Checkpoint Export & In-Memory Stream/Byte Restore (`locklessCheckpointExport = 1`, `#272`):**
   - `EngineSession.ExportCheckpoint(string destinationPath)`, `ExportCheckpoint(Stream destination)`, `ExportCheckpointBytes(out string payloadSha256)`, `ExportCheckpointBytes()`, `OpenFromStream(...)`, `OpenFromBytes(...)`, plus CLI operation `"exportCheckpoint"`.
   - File exports write atomically via temp file + disk flush without acquiring or modifying any `.lock` file; stream exports and restores support non-seekable streams within `MaxCheckpointBytes` (`128 MiB`); forks and overlapping `BeginSave` writes are rejected.

## Verification Plan
- **Negative Controls & Tamper Checks:** Replay conflicts, stale revisions, invalid levels, active hazard/work-order cap overflows, tampered `LastReconciliation` / `FoldedNeedDeltas` / `Until: null`, fork/overlap exports, truncated/oversized non-seekable streams, wrong SHA-256 on `OpenFromBytes`/`OpenFromStream`.
- **Opt-Out Parity:** Byte-identical `plain` and `br2` checkpoints when new features are unused (`parity60y=0b59d580014c7e222b24e20e9ed8dea9799b1d7378eb64628508666ea6a24f76`).
- **Suites:** 5/5 Release builds (`0w/0e`), `HostContract` (27/27 PASS incl. `RuntimeLongevityContract`), starter ZIP + `py:check_runtime_longevity` + core regression/boundary/parity suites (`101` suites in `tools/verifier-policy.json`), Independent Challenger `0H/0M/0L READY`, and CI `Verify Candidate` `PROTECTED_VERIFIED`.
