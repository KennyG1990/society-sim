# Sprint C Contract (#270 / #286): Host Frame Batching, Zero-Alloc Lookups, Safe Non-Throwing Responses, Batch Status Queries & Placement Deltas

**Branch:** `v6/realtime-strategy-core`
**Baseline:** `82c95f4f7a56a7b1335cf083bf858ff1b62d5de4` (Sprint B `PROTECTED_VERIFIED`)
**Tracked Issues:** `#270` (Multi-cadence host GC allocation reduction, batched sync, zero-alloc scalar queries, safe non-throwing completion), `#286` (Batch actor/target status RPCs and reactive placement delta summaries), `#295`, `#296`

## Design Guarantees
- **100% Opt-In & Exact Opt-Out Parity:** Omitting `ClampNeedUnderflow`, `applyHostFrame`, scalar lookups, `tryRespondAutonomy` / `tryRespondExecution`, `autonomyStatuses`, and `behaviorStatuses` produces bit-for-bit identical `plain` (`Host/1`) and `br2` checkpoints and identical `TripToken` / `WorkDigest` digests.
- **Standalone / Batch Equivalence:** Committing `ApplyHostFrame` produces state, `DeltaFeed` entries, and checkpoints bit-for-bit identical to running the corresponding standalone calls in canonical order (`BindActors -> ReconcileTargets -> ReconcileNeeds -> NeedDeltas -> Observations`).
- **Atomicity:** Validation errors in `ApplyHostFrame`, `TryRespondAutonomy`, or `TryRespondExecution` perform zero state mutations, zero `DeltaFeed` emissions, and zero fork-operation budget charges.
- **Zero-Allocation Fast Path & Domain Neutrality:** Scalar lookup fast paths use loop-based scanning with `0` managed bytes allocated in steady state; zero game-specific or genre-specific nouns anywhere in API, errors, docs, or tests.

---

## 1. Capabilities & CLI Discovery (`ModuleCatalog` / `ModuleCommands`)
- Session capability: `capabilities.hostFrameBatch = { module: null, version: 1 }`; session operation `"applyHostFrame"`.
- `behavior` module capabilities:
  - `capabilities.batchStatus = { module: "behavior", version: 1 }` (`behavior.batchStatusVersion = 1`), operations `"autonomyStatuses"`, `"behaviorStatuses"`.
  - `capabilities.safeResponse = { module: "behavior", version: 1 }` (`behavior.safeResponseVersion = 1`), operations `"tryRespondAutonomy"`, `"tryRespondExecution"`.

## 2. Atomic Batched Host Frame Sync (`applyHostFrame`)
- **Public Types (`HostBatching.cs`):**
  - `HostFrameRequest(long Tick, ActorBinding[]? BindActors = null, TargetReconciliation[]? ReconcileTargets = null, NeedReconciliation[]? ReconcileNeeds = null, NeedDelta[]? NeedDeltas = null, Observation[]? Observations = null)`
  - `HostFrameResult(long Tick, int ActorsBound, int TargetsReconciled, int NeedsReconciled, int NeedDeltasApplied, int ObservationsRecorded, int TotalApplied)`
- **Validation & Commit Rules:**
  - `Tick` must be in `0..1_000_000_000_000`; `CheckForkMutation(request.Tick)` runs upfront.
  - Total item count across all 5 optional arrays `<= 4096`; null elements rejected.
  - Non-empty section requires its owning module enabled (`identity` for `BindActors`, `behavior` for `ReconcileTargets` / `ReconcileNeeds` / `NeedDeltas`, `memory` for `Observations`).
  - Every `ReconcileTargets`, `ReconcileNeeds`, `NeedDeltas`, and `Observations` entry must have `item.Tick == request.Tick`.
  - Two-phase execution via shared validation helpers (`ActorIdentities.ValidateBind`, `Behavior.ValidateReconcileTarget`, `Behavior.ValidateReconcileNeedLevel`, `Behavior.ValidateApplyNeedDelta`, `PersonalMemory.ValidateObserve`) using uncommitted overlays so intra-frame references (e.g., binding `"witness"` capability before observing, or advancing sequential revisions, or simulating runtime `NeedDelta` folding) are validated accurately without mutating state on failure.
  - Commit applies items in canonical order (`BindActors -> ReconcileTargets -> ReconcileNeeds -> NeedDeltas -> Observations`), invokes `OnActorIdentityChanged` for changed bindings, calls `NoteObservationTick`, emits exact standalone `EmitDelta` events, and calls `CommitForkMutation()` once if `TotalApplied > 0`.

## 3. Zero-Alloc Scalar Lookups (`HostBatching.cs`)
- Loop-based lookups without LINQ/delegate allocations on `EngineSession`:
  - `TryGetNeedLevel(string actorId, string needId, out int level)` and overload with `out long? reconciliationRevision`
  - `TryGetTargetStock(string targetId, out int units, out int reserved)` and overload with `out long revision, out long? reconciliationRevision`
  - `TryGetActorPlace(string actorId, out string? place)`
- Returns current decayed need levels at `behavior.tick`, live target units/reserved/revision metadata, or `false` when unknown/missing (rejecting null/invalid IDs cleanly via `ModuleCatalog.CheckId`).

## 4. Opt-In `ClampNeedUnderflow` & Non-Throwing Completion (`SafeResponse`)
- **`bool? ClampNeedUnderflow` (`ActionOutcome`, `HostResult`, `ExecutionReply`):**
  - Validated via shared `ValidateClampNeedUnderflow(bool success, bool? clamp)`: rejects `false` and rejects `true` when `success == false`.
  - Forwarded from `ExecutionReply -> HostResult -> ActionOutcome` (`AutonomyLearning.Finish`) and also honored by `OrderSettlement.SettleWork` when settling work operation effects.
  - When `true` on a successful completion, negative net need level results clamp safely at `0` instead of throwing `"Insufficient level at completion. Decline the intent."` / `"Insufficient reserve on completion."`.
  - Enforced across `BehaviorCheckpoint.ValidateDecision` and `AutonomyCheckpoint.ValidateReceipt` (`LastReceipt` must match `ActionOutcome.ClampNeedUnderflow`).
- **Non-Throwing `TryRespondAutonomy` / `TryRespondExecution` (`tryRespondAutonomy` / `tryRespondExecution`):**
  - `AutonomyResponseResult(bool Accepted, LifeEvent? Event = null, string? ErrorCode = null, string? Error = null, bool Replayed = false)`.
  - Validation exceptions (`ArgumentException`, `InvalidOperationException`, `KeyNotFoundException`) are mapped to deterministic `ErrorCode` values (`unknownActor`, `wrongExecutionMode`, `staleOwnership`, `staleReceipt`, `missingRequiredTag`, `insufficientNeedLevel`, `passageClosed`, `targetDetached`, `entitlementInactive`, `windowClosed`, `notDue`, `workRejection`, `assetRejection`, `invalidReceipt`, fallback `validationFailed`) with zero state/delta/fork mutation.
  - Infrastructure guards (`ObjectDisposedException`, `ArgumentNullException`, fork budget/read-only violations, disabled `behavior` module) continue to propagate normally.

## 5. Batch Status Queries & Reactive Placement Deltas (`BatchStatus`)
- **`ReadAutonomyStatuses(AutonomyBatchQuery?)` (`autonomyStatuses`):**
  - `AutonomyBatchQuery(string[]? ActorIds = null, bool IncludeSightings = false, bool IncludeNeedLevels = true, bool IncludeRetired = false)`
  - `ActorAutonomySnapshot(string ActorId, string Place, long Due, long Turns, bool Waiting, string Executor, long? RetiredAt = null, ShelterState? Shelter = null, PendingStep? Step = null, string? LastResultKind = null, NeedLevel[]? NeedLevels = null, Sighting[]? Sightings = null)`
  - `AutonomyBatchView(long Tick, long Batch, int Population, int Waiting, long? NextTick, ActorAutonomySnapshot[] Actors)`
  - Explicit `ActorIds` (`<= 4096`, no duplicates/nulls, valid IDs, unknown rejected) preserve caller order and include retired actors if explicitly requested or when `IncludeRetired == true`; omitted `ActorIds` returns ordinal-sorted enrolled actors filtered by `IncludeRetired`. Defensive copies on returned `Sightings`, `NeedLevels`, `Shelter.CheckedSites`, and `Step.Attribution.Causes`.
- **`ReadBehaviorStatuses(BehaviorBatchQuery?)` (`behaviorStatuses`):**
  - `BehaviorBatchQuery(string[]? ActorIds = null, string[]? TargetIds = null, bool IncludeDecisions = false)`
  - `ActorBehaviorSnapshot(string ActorId, NeedLevel[] Levels, Decision? LastDecision = null)`
  - `BehaviorBatchView(long Tick, int Actors, int Targets, int Pending, ActorBehaviorSnapshot[] ActorSnapshots, TargetStock[] TargetSnapshots)`
  - Each `ActorIds` / `TargetIds` (`<= 4096` if supplied) preserves explicit caller order; omitted returns all ordinal-sorted entries (`[]` only if empty or `[]` explicitly supplied).
- **Reactive Placement Deltas:**
  - When a delta feed accepting `("behavior", "actorMoved")` is active, live non-replayed place changes emit `DeltaEntry(category: "behavior", kind: "actorMoved", actorId: actorId, siteId: toSite, subjectId: fromSite, referenceId: reason)` on travel arrival (`"arrived"` in `AutonomyLearning.Finish`) and journey stop (`"journeyStopped"` in `JourneyStops.StopJourney`). Never emitted on replay or checkpoint restore.
