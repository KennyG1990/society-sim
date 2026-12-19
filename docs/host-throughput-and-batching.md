# Host Throughput, Batching, Safe Responses & Placement Deltas

This document describes the Sprint C (`#270`, `#286`) throughput and IPC-reduction extensions across `EngineSession` and `behavior`:

- Session capability `capabilities.hostFrameBatch = 1` (CLI session operation `applyHostFrame`)
- `behavior` capability `batchStatusVersion: 1` (`capabilities.batchStatus = 1`, operations `autonomyStatuses`, `behaviorStatuses`)
- `behavior` capability `safeResponseVersion: 1` (`capabilities.safeResponse = 1`, operations `tryRespondAutonomy`, `tryRespondExecution`)

When omitted (`ClampNeedUnderflow` left `null`, and the new batch/safe/lookup operations unused), checkpoints and digests remain byte-for-byte identical to prior behavior.

## Atomic Batched Host Frame Sync (`applyHostFrame`)

`EngineSession.ApplyHostFrame(HostFrameRequest)` applies host state updates for a single simulation tick in one atomic call:

- `HostFrameRequest(Tick, BindActors?, ReconcileTargets?, ReconcileNeeds?, NeedDeltas?, Observations?)`:
  - `Tick` must be in `0..1_000_000_000_000`; total items across all five arrays are capped at `4096`.
  - Non-empty sections require their owning module enabled (`identity` for `BindActors`, `behavior` for `ReconcileTargets`/`ReconcileNeeds`/`NeedDeltas`, `memory` for `Observations`).
  - Every item carrying a tick (`ReconcileTargets`, `ReconcileNeeds`, `NeedDeltas`, `Observations`) must match `request.Tick`.
- **Two-phase atomicity:** Phase 1 preflights every item using uncommitted overlays (`ActorIdentities.ValidateBind`, `Behavior.ValidateReconcileTarget`, `Behavior.ValidateReconcileNeedLevel`, `Behavior.ValidateApplyNeedDelta` including `RuntimeRetainNeedDeltas` folding simulation, and `PersonalMemory.ValidateObserve` including intra-frame witness grants/revocations). Any failure rejects with zero state mutations, zero delta emissions, and zero fork budget charge.
- **Exact parity:** Phase 2 commits in canonical order (`BindActors -> ReconcileTargets -> ReconcileNeeds -> NeedDeltas -> Observations`), producing bit-for-bit identical checkpoints and `DeltaFeed` entries to running the equivalent standalone calls sequentially (while charging at most one fork operation when `TotalApplied > 0`).

## Zero-Alloc Scalar Lookups (In-Process C# API)

In-process .NET hosts can inspect hot scalar values with zero managed heap allocations in steady state:

- `TryGetNeedLevel(actorId, needId, out int level [, out long? reconciliationRevision])`
- `TryGetTargetStock(targetId, out int units, out int reserved [, out long revision, out long? reconciliationRevision])`
- `TryGetActorPlace(actorId, out string? place)`

These scan actor need arrays with direct `for` loops, reject invalid IDs via `ModuleCatalog.CheckId`, and return `false` for unknown actors, needs, or targets.

## Opt-In `ClampNeedUnderflow` & Non-Throwing Responses (`safeResponseVersion: 1`)

- **`ClampNeedUnderflow` (`bool?`, optional on `ActionOutcome`, `HostResult`, and `ExecutionReply`):**
  - Forwarded from `ExecutionReply -> HostResult -> ActionOutcome` (`AutonomyLearning.Finish`) and honored by `OrderSettlement.SettleWork` on work operation effects.
  - Rejects `false`, rejects `true` when `Success == false`, and when `true` on `Success == true`, clamps negative net need levels safely at `0` instead of throwing an insufficient-level failure.
  - Validated on restore across `BehaviorCheckpoint` and `AutonomyCheckpoint` (`Mind.LastReceipt` must match `ActionOutcome.ClampNeedUnderflow`).
- **Non-Throwing `TryRespondAutonomy` / `TryRespondExecution`:**
  - Return `AutonomyResponseResult(Accepted, Event?, ErrorCode?, Error?, Replayed)`:
  - Domain/receipt validation errors return `Accepted = false` with zero mutations or fork-budget consumption and deterministic `ErrorCode` values (`unknownActor`, `wrongExecutionMode`, `staleOwnership`, `staleReceipt`, `missingRequiredTag`, `insufficientNeedLevel`, `passageClosed`, `targetDetached`, `entitlementInactive`, `windowClosed`, `notDue`, `workRejection`, `assetRejection`, `invalidReceipt`, or `validationFailed`).
  - Replayed accepted receipts set `Replayed = true` without re-emitting deltas or advancing fork budget.

## Batch Status Queries (`batchStatusVersion: 1`) & Placement Deltas

- **`autonomyStatuses` (`ReadAutonomyStatuses(AutonomyBatchQuery?)`):**
  - Query `AutonomyBatchQuery(ActorIds?, IncludeSightings = false, IncludeNeedLevels = true, IncludeRetired = false)` returns `AutonomyBatchView(Tick, Batch, Population, Waiting, NextTick, Actors)` with defensive copies and compact `ActorAutonomySnapshot` entries.
  - Explicit `ActorIds` (up to `4096`, no duplicates/nulls, unknown IDs rejected) preserve requested order; omitted `ActorIds` returns ordinal-sorted enrolled actors filtered by `IncludeRetired`.
- **`behaviorStatuses` (`ReadBehaviorStatuses(BehaviorBatchQuery?)`):**
  - Query `BehaviorBatchQuery(ActorIds?, TargetIds?, IncludeDecisions = false)` returns `BehaviorBatchView(Tick, Actors, Targets, Pending, ActorSnapshots, TargetSnapshots)`.
  - Explicit `ActorIds` / `TargetIds` (each up to `4096`) preserve requested order; omitted returns all ordinal-sorted actors/targets.
- **Reactive Placement Deltas (`"behavior"`, `"actorMoved"`):**
  - When a `DeltaFeed` accepting `("behavior", "actorMoved")` is active, live non-replayed place transitions emit `DeltaEntry(Category: "behavior", Kind: "actorMoved", ActorId: actorId, SiteId: toSite, SubjectId: fromSite, ReferenceId: reason)` on travel arrival (`"arrived"`) and journey stop (`"journeyStopped"`), with zero emissions on replay or checkpoint restore.
