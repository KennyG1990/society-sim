# Sprint D Contract (#284 / #285 / #287 / #288): Persistent-World Resilience

**Branch:** `v6/realtime-strategy-core`
**Baseline:** `d4613d1dd2f3a10a997db35e34d6457a8029c1c0` (Sprint C `PROTECTED_VERIFIED`)
**Tracked Issues:** `#284` (Multi-hop exploration starvation after sighting retention expiry), `#285` (`SustainedActivities.usedSustainedEvents` bounded eviction & `br2` compaction), `#287` (Atomic mixed-mode host preemption), `#288` (Optional declarative passive target replenishment)

## Design Guarantees
- **100% Opt-In & Exact Opt-Out Parity:** Omitting `CompactionPolicy.RetainSustainedEvents`, `PreemptExecution`, `Supply` regeneration rules, and `SetTargetReplenishment` preserves bit-for-bit identical `plain` (`Host/1`) and `br2` checkpoints.
- **No Breaking Changes to Existing Capabilities:** `runtimeLongevityVersion` remains `1`. New capabilities use `version = 1` (`sustainedEventCompaction = 1`, `executionPreemption = 1`, `targetReplenishment = 1`).
- **Atomicity & Checkpoint Security:** All validation in `PreemptExecution` and `SetTargetReplenishment` runs before state mutation (zero deltas, zero fork spend on failure). New checkpoint state (`ExecutionPreemptions`, target replenishment fields) is strictly validated against tampering on restore.
- **Domain Neutrality & Zero-Alloc Fast Path:** `TryGetTargetStock` stays zero-allocation (`0` managed bytes in steady state) even with passive replenishment enabled. Zero game-specific or genre-specific nouns anywhere in API, errors, docs, or tests.

---

## 1. Multi-Hop Exploration Starvation Fix (`#284`)
- **Problem:** When a remote site's sighting expires (`tick - s.Tick >= World.Retention`) and leaves a critically depleted or below-threshold need with zero known actionable options, any trivial positive-utility `plan` or `bestSus` for another known need prevented `AutonomyPlanning.Think` from reaching the exploration fallback.
- **Contract (`AutonomyPlanning.cs`, `SustainedActivities.cs`, `StepControl.cs`):**
  - When an unknown explorable exit exists (`exploreRoute`, respecting `society?.Avoid` preference first, then fallback, and `!hazardActive || SafeToExplore(r.Place, known)`), evaluate every need on `actor.Levels` whose current level is below threshold or below an active `WatchBelow`:
    - Exclude needs already covered by a viable known `Option` (positive score at arrival and hazard-permitted), an active `plan` step/follow-up, or a viable known `SustainedActivityRule` (`AddSustainedCoveredNeeds`).
    - Require at least one defined relief candidate (`ActionRule` or `SustainedActivityRule`) capable of increasing that need for the actor (`HasDefinedReliefForNeed`, checking required tag, actor need tracking, and agreement existence for `AgreementOnly`).
    - Score the highest-urgency uncovered need as `Weight * missing * missing - exploreRoute.Distance` (ordinal `NeedId` tie-break) and require hazard permission if under a severe local hazard.
  - Uncovered-need exploration may outrank purely need-driven `plan` or `bestSus` when `exploreScore > bestScore`, but NEVER overrides held work orders (`carryingRoute` / `orderActionable`), `assetOffer`, ongoing deliberation `thinking`, `blockedForShelter`, active `commitment`/`right` choices for the current tick, or active `Planner` project goals.
  - When exploration wins via this path and `AttributeCauses == true`, `BuildWalkAttribution` emits primary cause `("explore", route.Place)` plus secondary cause `("need", exploreNeedId)`.

## 2. Bounded `usedSustainedEvents` Runtime Eviction & `br2` Compaction (`#285`)
- **Capability:** `sustainedEventCompaction = 1` on `behavior` (`ModuleCatalog`: `SustainedEventCompactionVersion = 1`).
- **Policy (`CompactCheckpoint.cs`, `ModuleCatalog.cs`):**
  - `CompactionPolicy.RetainSustainedEvents` (`int?`, valid range `0..32_768` when set; requires `checkpointEncoding == "br2"`).
- **Behavior (`SustainedActivities.cs`, `EngineSession.cs`, `BehaviorCheckpoint.cs`, `AutonomyCheckpoint.cs`):**
  - `RuntimeRetainSustainedEvents` set only in `br2` encoding.
  - Before hitting `MaxSustainedEvents` (`32,768`) in `ReportSustainedActivity` when trigger `Math.Min(MaxSustainedEvents, Math.Max(retain * 2, retain + 256))` is reached:
    - Preserve ALL events belonging to `activeSustainedByActor` occurrences (`activeOccIds`).
    - Prune settled events deterministically (keeping the newest `retain` ordered by `(Report.Tick ascending, Report.EventId ordinal ascending)`).
    - If preserved active-occurrence events alone reach `MaxSustainedEvents`, perform emergency trimming of superseded intermediate `"occupied"` reports (`Elapsed < occ.ObservedElapsed`, oldest first) while retaining each active occurrence's latest event.
  - `CaptureSustained(int? retainSustainedEvents)`: pure (non-mutating on live state) compaction of settled events before computing the `SustainedActivityImage.Digest`, preserving `RestoreSustainedActivities` integrity verification.

## 3. Atomic Mixed-Mode Host Preemption (`#287`)
- **Capability:** `executionPreemption = 1` on `behavior` (`ModuleCatalog`: `ExecutionPreemptionVersion = 1`, operation `"preemptExecution"`).
- **Public Types (`ExecutionPreemption.cs`):**
  - `ExecutionPreemption(string SessionId, string EventId, string ActorId, string Executor, long Revision, long Tick, string Reason)` with init properties `bool ReleaseSustained`, `int? SustainedElapsed`, `bool SettleDueStep`, `string? Disposition`, `int? RetryAfterTicks`, `string? ReasonCode`.
  - `ExecutionPreemptionResult(bool Applied, string ActorId, string Executor, long Revision, long Tick, string Place, SustainedActivityDecision? SustainedRelease = null, LifeEvent? SettledStep = null, PendingStep? ActiveStep = null)`.
- **Validation & Atomicity Rules (`PreemptExecution`):**
  - Enforces mixed execution session fence, `EventId`/`ActorId`/`Reason`/`ReasonCode` bounds, `NetworkInTransit`/`NetworkTick` checks for new `EventId`, `SettleDueStep` restricted to `Executor == "sim"`, `SustainedElapsed != null` requires `ReleaseSustained == true` and an active sustained occurrence, `Revision - 1 == owner.Revision`, `Executor != owner.Executor`, non-retired actor, and no active work-order custody or borrowed asset.
  - Rejects active sustained occupancy if `!ReleaseSustained`; validates `SustainedElapsed == 0` when `"entering"` or `ValidateSustainedElapsed` when `"occupied"` / `"releasing"`.
  - When `owner.Executor == "host"` and `mind.Step != null` and `(mind.Waiting || tick >= mind.Due)`: requires `SettleDueStep == true` and rejects work/asset steps (`Work == null && Asset == null`).
  - Phase 2 commits atomically: releases/denies active sustained occupancy (via `PreemptSustainedOccupancy`), removes unpopped queue entry before declining a due host step via `Finish(..., success: false)` so target reservations release cleanly, updates `Owner` (setting `Unexecuted = Executor == "sim" && mind.Step != null`) and clears `LastReceipt = null`, records bounded `ExecutionPreemptions` (`<= 4096`), and emits `"preemptExecution"` `DeltaEntry`.
  - Idempotent replay on identical durable `EventId` returns `Applied = false` without re-mutating; conflicting `EventId` throws `ArgumentException`.
  - `AutonomyCheckpoint` validates saved `ExecutionPreemptions` against tampering, restores replay eviction order deterministically by `(Tick, EventId)`, and keeps `AutonomyImage.ExecutionPreemptions = null` when unused.

## 4. Declarative Passive Target Replenishment (`#288`)
- **Capability:** `targetReplenishment = 1` on `behavior` (`ModuleCatalog`: `TargetReplenishmentVersion = 1`, operation `"setTargetReplenishment"`).
- **Public Types (`TargetReplenishment.cs`, `BehaviorDefinitions.cs`):**
  - `TargetReplenishmentRule(int RegenUnits, int RegenIntervalTicks, int RegenCap)`
  - `TargetReplenishmentState(int RegenUnits, int RegenIntervalTicks, int RegenCap, long LastTick)`
  - `TargetReplenishmentChange(string World, string TargetId, long Revision, long Tick, string Source, string Reason, int? RegenUnits = null, int? RegenIntervalTicks = null, int? RegenCap = null)`
  - `Supply` gains `int? RegenUnits`, `int? RegenIntervalTicks`, `int? RegenCap`; `TargetStock` gains `TargetReplenishmentRule? Replenishment`, `long? ReplenishmentRevision`.
- **Invariants:**
  - `RegenUnits > 0`, `RegenIntervalTicks is >= 1 and <= MaxCost`, `RegenCap in 1..resource.Capacity`; omitted `RegenCap` defaults to `resource.Capacity`; configuring on an existing target sets `LastTick = tick` (`LastTick = tick` on `SupplyTarget`, i.e., `0` during initial setup).
  - O(1) overflow-safe analytical evaluation anchored to fixed intervals (`LastTick += intervals * IntervalTicks`): if `Units >= Cap`, stock is never clamped downward while `LastTick` still advances on schedule; otherwise `Units += min(Cap - Units, intervals * RegenUnits)`.
  - Frozen while target is detached (`detached.Contains(targetId)`) or its host site is retired; detaching/retiring materializes accumulated replenishment first, and `"attach"` resets `LastTick = tick`.
  - Sparse multi-tick jumps vs single-tick `Advance` steps produce identical stock, shortage triggers, and checkpoints (`plain` & `br2`).
  - `TryGetTargetStock` computes effective stock analytically with `0` managed allocations.
  - Materialized cleanly before stock decrements (`Settle`, `SettleWork`, `CheckpointOperation`, `CommitInterruption`), `SupplyTarget`, `ReconcileTarget`, and `Capture` / `CaptureCompacted` (non-mutating during capture); strictly validated on `BehaviorCheckpoint.Load`.
