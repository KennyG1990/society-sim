# Sprint B Contract (#271 / #273): Step Control, Causal Attribution, Rejection Disposition & Non-Blocking Sponsorship

**Branch:** `v6/realtime-strategy-core`
**Baseline:** `e65ffdd943e0d233e57e01807eab64a6b7554267` (Sprint A `PROTECTED_VERIFIED`)
**Tracked Issues:** `#271` (Step causal attribution & structured rejection disposition), `#273` remaining (`CancelStep` for ordinary `Behavior` steps + non-blocking caravan sponsorship)

## Design Guarantees
- **100% Opt-In & Exact Opt-Out Parity:** Omitting `Habitat.AttributeCauses`, rejection metadata on `HostResult`/`ExecutionReply`, `CancelStep`, and `CaravanDispatchRequest.SponsorId` produces bit-for-bit identical `Host/1` (`plain`) and `br2` checkpoints and identical `TripToken`/`WorkDigest`/`ManifestDigest` hashes.
- **Domain Neutrality:** Zero game-specific or genre-specific nouns in engine types, error strings, catalog capabilities, documentation, or tests.
- **Strict Epistemic & Determinism Rules:** No speculative future outcomes; replay-idempotent; `TripToken` binds `Attribution` when present; `WorkDigest` / `NetworkBook` / `AutonomyCheckpoint` validate every persisted field on restore.

---

## 1. Opt-In Step Causal Attribution (`capabilities.stepAttribution = 1`, `behavior.stepAttributionVersion = 1`)
- **`Habitat.AttributeCauses` (`bool?`, optional):** When `true`, `Autonomy` populates `PendingStep.Attribution` before `TripToken` hashing across action (`act`/`test`), travel (`seek`/`return`/`explore`/`discretionary`), shelter (`shelter`), procedure (`operate`/`collect`/`deliver`), and asset-return (`returnAsset`) steps. Omitted/null otherwise; `Autonomy` checkpoint restore rejects `AttributeCauses == false` on `Setup` and rejects non-null `Attribution` when `World.AttributeCauses != true`.
- **Public Types (`AutonomyTypes.cs`):**
  - `StepCause(string Kind, string ReferenceId, string? SubjectId = null, string? SiteId = null, long? Tick = null, int? Weight = null)`
  - `StepAttribution(string PrimaryKind, StepCause[] Causes, string? PrimaryId = null)` (value equality via `SequenceEqual`)
  - `PendingStep.Attribution` (`StepAttribution?`)
- **Causal Sources & Bounding:**
  - `Affect.TopStepCauses(actorId, atTick, maxCount = 4)` ranks active non-baseline affect entries by impulse magnitude descending, then tick descending, then `EventId` ordinal, deduplicated by `EvidenceId`.
  - `PersonalMemory.RecentStepCauses(actorId, atTick, maxCount = 2)` scans up to 8 most recent witness recollections with non-null `Subject` or `Site` (excluding synthetic `behavior/` action outcome logs).
  - `StepControl.BuildAttribution` deduplicates `(Kind, ReferenceId)` and caps `Causes` at `1..8` in deterministic priority: primary cause (including `Directions.Investigate` as `"goal"`), active `Affect` causes, applicable `HazardRecord` (`hereHazard` on stationary steps; highest origin/destination perceived hazard on walks), and recent `PersonalMemory` observations (deduped against affect evidence).
- **Restore Invariants (`AutonomyCheckpoint.cs`):** Allowed `PrimaryKind` and `StepCause.Kind` sets, valid IDs, `1 <= Causes.Length <= 8`, unique `(Kind, ReferenceId)`, `Tick in 0..tick`, validated across `mind.Step`, `mind.LastResult?.Step`, `lastBatch?.Events[*].Step`, and `stepCancellations[*].Result.Step`.

## 2. Structured Rejection Disposition & Per-Actor Suppression (`capabilities.rejectionDisposition = 1`, `behavior.rejectionDispositionVersion = 1`)
- **Public Fields (`HostResult` & forwarded `ExecutionReply`):**
  - `string? Disposition`: `"transient"` | `"structural"`
  - `int? RetryAfterTicks`: `1..MaxCost` (requires non-null `Disposition`)
  - `string? ReasonCode`: valid ID (`ModuleCatalog.CheckId`)
  - Metadata on `Success == true` is rejected (`"Rejection metadata is only allowed on failed host results."`).
- **`ActionSuppression` on `Mind.Suppressions` (`ActionSuppression[]?`, max 32):**
  - Records `(ActionId, Version, TargetId, Disposition, RecordedAt, MapRevision, TargetSupplyRevision, Until?, TargetReconciliationRevision?, ReasonCode?)`.
  - `"transient"`: sets `Until = min(MaxTick, tick + (RetryAfterTicks ?? (rule.RetryDelay > 0 ? rule.RetryDelay : 1)))`, skips negative `Remember`, `RecordFamilyOutcome`, and `Discretionary.Preferences` loss penalties (`docs/step-control-and-sponsorship.md:35`), and wakes at `Until` in `ComputeSleepDelay`.
  - `"structural"`: retains `Remember(..., false)`, sets `Until = RetryAfterTicks is int r ? min(MaxTick, tick + r) : null`, and stays active while `CurrentMapRevision == MapRevision` AND target exists with matching `Last.Revision` and `LastReconciliation?.Revision` (lifting automatically on `ReviseHabitat`, `SupplyTarget`, or `ReconcileTarget`).
  - Failed `seek` travel steps carrying `NextAction` and `TargetId` as well as failed remote `Discretionary` `selfMaintenance` walk steps with rejection disposition also record `ActionSuppression` for `(action, version, target)`.
  - Active suppressions exclude candidates in both `Behavior.Options(...)` and `Discretionary` self-maintenance option selection.

## 3. Pre-Due `CancelStep` for Ordinary `Behavior` Steps (`capabilities.stepCancellation = 1`, `behavior.stepCancellationVersion = 1`, operation `"cancelStep"`)
- **Public Request (`StepCancellation`):** `(string ActorId, string Token, long Tick, string EvidenceId, string Reason, string? SessionId = null, long? Revision = null)` + optional `{ Disposition, RetryAfterTicks, ReasonCode }`.
- **Guards:** Rejects `NetworkInTransit`, pre-network ticks, non-`"host"`/unowned actors, stale `"mixed"` `SessionId`/`Revision`, unexpected `SessionId`/`Revision` in `"host"` mode, `Work != null` (directs to `cancelOperation`), `Asset != null` (directs to `respondAutonomy`/`respondExecution`), `Waiting == true` or `tick >= DueTick`, unknown/stale token, and conflicting `EvidenceId` on same-actor replay.
- **State Transition & Replay:**
  - Releases pending `ActionRule` `Reserved` stock without consuming `Units`, decrements `activeRules` and `pending`, marks `Decision.State = "cancelled"` (`Outcome = null`), transitions `"resuming"` `ActivityProgress` to `"paused"`, clears active `Discretionary`, applies optional `ActionSuppression` (including pending actions, `seek` walks, and remote `selfMaintenance` walks), emits `LifeEvent(actorId, tick, "stepCancelled", place, step)`, reschedules at `due = tick` for immediate replanning, and records `StepCancellationRecord(durableRequest, result)` in `AutonomyImage.StepCancellations` plus bounded historical IDs in `StepCancellationEvidenceIds` for duplicate `EvidenceId` rejection across overwrites.
  - Exact same-actor durable replay returns stored `LifeEvent` cleanly; checkpoint restore validates `Decision.State == "cancelled"`, `StepCancellations`, `LastResult`, and `Mind.Step == null`.

## 4. Non-Blocking Caravan Sponsorship (`capabilities.caravanSponsorship = 1`, `network.caravanSponsorshipVersion = 1`)
- **Public Fields (`SettlementNetwork.cs`):** Optional `SponsorId` on `CaravanDispatchRequest` and `CaravanView`.
- **Semantics:**
  - When `SponsorId != null`: must be a known active identity, must not appear in `{ LeaderId } U EscortIds U MigrantIds`, and must not itself be in `inTransit`.
  - Sponsor is NOT added to `participants` or `inTransit` and is NOT subject to `checkParticipantFree` — allowing active `Behavior`/`Autonomy`, `Affect`, `Deliberation`, and `Procedures` (`OpenOrder`/`PostShortageOrder`) work simultaneously while sponsored caravans transit.
  - Cargo items may omit `OwnerId` (defaulting to `SponsorId ?? LeaderId`) or name `SponsorId` as cargo `OwnerId` (loading from `SponsorId` at origin and delivering/returning to `SponsorId` on `arrive`/`abort`).
  - `SponsorId` is included in `actorHistory`, matched by `NetworkQuery.ActorId`, bound in `SameDispatch` replay equality, and hashed into `CaravanState.ComputeManifestDigest` only when non-null (exact opt-out parity when omitted).

## 5. Acceptance Gates
1. Builds (`src/SocietySim`, `src/SocietySim.Cli`, `examples/HeadlessHost`, `examples/StdioHost`, `tests/HostContract`) with `0` warnings / `0` errors.
2. `HostContract.exe` (`StepControlAndSponsorship.cs`) + `tests/check_step_control_and_sponsorship.py` + `tests/check_starter.py` + existing regression, boundary (`check_verifier_boundary.py`), and parity (`check_district_handover.py`) suites pass under `#7 [LOCK] build`.
3. `tools/verifier-policy.json` has `102` sorted unique suites including `"py:check_step_control_and_sponsorship"`.
4. Strict LF (`CR == 0`), zero domain-specific nouns, zero protected-file edits.
5. Independent Challenger convergence (`0 HIGH / 0 MEDIUM / 0 LOW — READY`) and CI `Verify Candidate` `PROTECTED_VERIFIED` (`102/102`).
