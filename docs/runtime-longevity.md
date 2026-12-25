# Runtime Longevity, Need Reconciliation, Open-Ended Hazards & Lockless Export

Capabilities advertised in `modules`:
- `behavior.needReconciliationVersion = 1` (`capabilities.needReconciliation`)
- `behavior.runtimeLongevityVersion = 1` (`capabilities.runtimeLongevity`)
- `capabilities.locklessCheckpointExport = 1` (`sessionOperations` includes `"exportCheckpoint"`)

When these capabilities are unused, persisted `Host/1` (`plain`) and `br2` checkpoints remain byte-identical with zero added fields.

## 1. Host Need Gauge Reconciliation (`reconcileNeedLevel`)

For continuous host-driven state gauges (for example stamina, temperature, shelter integrity, or readiness scores), repeated append-only `reportNeedDelta` calls accumulate log entries toward the `65,536` ceiling (`MaxNeedDeltas`).

`EngineSession.ReconcileNeedLevel(NeedReconciliation request)` (CLI: `reconcileNeedLevel`) sets an actor's tracked need directly to an authoritative non-negative host `Level` (`0..rule.Capacity`) at a monotonic per-`(actorId, needId)` `Revision`:

- **Zero delta-log consumption:** Updates `LevelState.LastReconciliation` in place and refreshes autonomy wake time, priority, help relief, and discretionary preemption identically to `reportNeedDelta`.
- **Replay & conflict protection:** Exact replay at the current `Revision` returns `applied: false` before clock/departure/transit checks; mismatched fields at the same revision, skipped/stale revisions (`Revision != prev + 1`), wrong world, wrong tick, retired/departed/in-transit actors, or out-of-range levels throw.
- **Inspectable state:** `behaviorStatus` (`NeedLevel.ReconciliationRevision`) reports the latest revision when present (omitted from JSON when never reconciled).
- **Delta feed:** Applied calls emit category `"behavior"`, kind `"reconcileNeedLevel"`, with `actorId`, `subjectId = needId`, `referenceId = source`, and `amount = level`.

## 2. Runtime Rolling `NeedDelta` Compaction (`br2`)

When `checkpointEncoding == "br2"` and `compaction.retainNeedDeltas` is configured below `65,536`:

- `reportNeedDelta` folds changes older than the latest `retain`. A change from an earlier tick leaves nothing behind. A change from the current tick leaves a SHA-256 fingerprint until the next tick, once `Math.Min(65_536, Math.Max(retain * 2, retain + 256))` changes are held or on save. A long-running world therefore never fills up, and its save doesn't grow with the number of changes.
- **Repeats:** a change is known while it belongs to the current tick or is among the latest `retain`. An identical repeat returns `applied: false` and a different change under the same `eventId` is refused. Any other old change is refused with `"Need delta tick must match the behavior clock."`, so it can't be applied twice. Its `eventId` is free for a new change. The answers are the same after `Save` / `BeginSave` / `OpenVerified`. If your host may repeat changes in a later tick and needs `applied: false` for them, set `retainNeedDeltas` to at least that many.
- **Limit:** one tick takes up to `1,065,536` changes. The next one is refused with `The limit 'needDeltas' is reached: 1065536.`, and there is room again in the next tick.
- **Save change:** older saves open, and their old fingerprints go once the clock moves on. A save in which a change from an earlier tick was folded holds fewer fingerprints than `foldedCount`, and engines without this rule refuse it.
- `plain` (`Host/1`) and `br1` modes do not fold at runtime and continue to enforce `MaxNeedDeltas = 65_536` strictly.

## 3. Open-Ended Hazards (`Until: null`) & Opt-In Settled Hazard Pruning

- `HazardReport.Until` (as well as `HazardView.Until` and checkpoint `HazardRecord.Until`) is nullable (`long?`).
- Active hazards with `Until: null` remain effective indefinitely without renewal heartbeats until explicitly cleared via `reportHazard(..., active: false)`.
- When `checkpointEncoding == "br2"` and `compaction.retainSettledHazards` (`0..256`) is configured below `MaxHazards` (`256`), `ReportHazard` deterministically prunes older settled hazards (`!Active`, or expired with `ExpiryEmitted` already fired and `tick >= Until`) not referenced by any `Mind.Shelter.ConditionId` or `Mind.Looked.ConditionId` once `hazards.Count` reaches `Math.Min(256, Math.Max(retain * 2, retain + 16))` (and frees slots at cap `256`). When omitted, existing strict `MaxHazards = 256` retention applies; simultaneously active or pinned hazards above `256` always fail cleanly with `The limit 'hazards' is reached: 256.`.

## 4. Opt-In Settled `WorkOrder` & `ShortageOrder` Runtime Pruning

Long-running simulations with continuous procedures or shortage dispatches recycle settled slots when `checkpointEncoding == "br2"` and `compaction.retainSettledOrders` (`0..4096`) is configured below `4,096`:

- `OpenOrder`, `PostShortageOrder`, and `ClaimShortageOrder` deterministically prune older settled batches (`Returned != null` or `Last.Kind == "delivered"`, or `Unclaimed == true` on a `cancelled`/`expired` shortage without custody deposit) and unbatched terminal shortages (`cancelled`/`expired`) not pinned by any `Mind` (`Step`, `LastReceipt`, `LastResult`, `HelpConcerns`), `CapacityClaim`, a completion from the current tick, or active `BorrowedAsset.DueOnOrderId`.
- Pruning cleans `subjects`, `usedOperationCheckpoints`, `passiveHistory`, `passiveById`, `passiveByDeposit`, released capacity records, and linked shortage maps so checkpoints and `RestoreWork` invariants stay consistent. When `retainSettledOrders` is omitted, strict V4 `4,096` retention applies; simultaneously active or pinned orders beyond `4,096` always fail cleanly with `The limit 'orders' is reached: 4096.`.
- **With `skills` on:** a pruned order takes along every completion that no `recordSkillGain` has used, so `retainSettledOrders` is also the time the host has to report a gain. A later report is refused with `"No verified completion receipt confirms this work for the actor."`. Work finished in the current tick can always still be reported in that tick.
- **Completions that granted skill are kept** without their order, because opening a save checks each gain against its completion. Skill levels never change through pruning. The ID of such an order cannot be used again: `openOrder` and `postShortageOrder` refuse it with `"Order ID belongs to finished work that granted skill."`.
- **One-way save change:** a `br2` save holding such a completion cannot be opened by engines without this rule. Saves in which no order with a used completion was pruned keep their format. A completion without its order is accepted only in `br2` saves and only when a stored gain uses it.

A capacity claim released in the current tick keeps its order until the next tick, so a repeated release can't reach a new order with the same ID.

Borrowed assets and command records clean up full lists without a setting: see [borrowed assets](borrowed-assets.md#long-running-worlds) and [command](command.md). Map changes do it with `retainHabitatChanges`: see [habitat](habitat.md).

## 5. Lockless Checkpoint Export & Stream/Byte Restore

To support host-managed quicksaves and in-memory persistence pipelines without `.lock` sidecar contention:

- `ExportCheckpoint(string destinationPath)` (CLI: `exportCheckpoint`): Writes a complete verified checkpoint (`Host/1`, `br1`, or `br2`) atomically via temp file + disk flush without acquiring any `.lock` file or modifying the live session's slot ownership.
- `ExportCheckpoint(Stream destination)` and `ExportCheckpointBytes(out string payloadSha256)` / `ExportCheckpointBytes()`: Export to writable streams (including non-seekable streams) or byte arrays without disk `.lock` sidecars.
- `OpenFromStream(HostManifest, Stream, string? expectedPayloadSha256 = null)` and `OpenFromBytes(HostManifest, byte[], string? expectedPayloadSha256 = null)`: Reopen from seekable or non-seekable streams or byte arrays with full checksum, optional SHA-256 verification, and `128 MiB` payload limit enforcement.
- Exports fail cleanly on disposed sessions, counterfactual forks, in-flight `BeginSave` writes, non-writable streams, directory destination paths, active session slots, active `.lock` sidecars, or the file that the active session writes its saves to first.
