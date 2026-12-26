# Step Control, Causal Attribution, Rejection Disposition & Caravan Sponsorship

This document describes four opt-in coordination extensions across `behavior` and `network`:

- `stepAttributionVersion: 1` (`capabilities.stepAttribution = 1`)
- `rejectionDispositionVersion: 1` (`capabilities.rejectionDisposition = 1`)
- `stepCancellationVersion: 1` (`capabilities.stepCancellation = 1`, operation `cancelStep`)
- `caravanSponsorshipVersion: 1` (`capabilities.caravanSponsorship = 1`)

When omitted (`Habitat.AttributeCauses` left `null`, no rejection metadata supplied, `cancelStep` unused, and `CaravanDispatchRequest.SponsorId` left `null`), checkpoints and digests remain byte-for-byte identical to the baseline contract.

## Opt-In Step Causal Attribution (`stepAttributionVersion: 1`)

Set `AttributeCauses = true` on `Habitat` (`setupAutonomy`) to attach structured causal provenance to autonomous steps:

- `PendingStep.Attribution` carries `StepAttribution(PrimaryKind, Causes, PrimaryId?)`:
  - `PrimaryKind`: `"need"`, `"goal"`, `"right"`, `"hazard"`, `"order"`, `"shortage"`, `"asset"`, `"sustained"`, `"discretionary"`, `"explore"`, or `"return"` (`Directions.Investigate` detours attribute `"goal"`).
  - `Causes`: up to `8` deduplicated `(Kind, ReferenceId)` `StepCause(Kind, ReferenceId, SubjectId?, SiteId?, Tick?, Weight?)` entries (`1..8`), ordered deterministically:
    1. Primary cause (the need that counts most by what is missing now, with that value as `Weight`; committed goal, linked right, active shelter hazard, order/shortage, asset loan, sustained activity, discretionary intent, explore/return destination).
       An exploring step can have a second cause: the need it's for, or the commitment (`Kind = "goal"`, `SubjectId = "search"`) the actor [is looking for a place for](commitments.md#nobody-told-them-where).
    2. Up to `4` highest-magnitude active non-baseline `affect` entries (`Kind = "affect"`).
    3. Applicable active `hazard` record if not already present as primary (`hereHazard` for stationary steps; highest perceived origin/destination hazard for walks; `Kind = "hazard"`).
    4. Up to `2` recent witness `observation` memories (`PersonalMemory`, excluding synthetic `behavior/` action logs and deduplicated against affect evidence).
- `Attribution` is computed before `TripToken` hashing so token verification binds causal provenance, and checkpoint restore rejects `AttributeCauses == false`, unexpected `Attribution` when opt-in is disabled, invalid IDs/ticks, duplicate causes, or > `8` causes across active, completed, batch, and cancelled steps.

## Structured Rejection Disposition & Per-Actor Suppression (`rejectionDispositionVersion: 1`)

Failed `HostResult` (`respondAutonomy`) and `ExecutionReply` (`respondExecution`) receipts may include optional rejection classification:

- `Disposition`: `"transient"` | `"structural"` (rejected when `Success == true`).
- `RetryAfterTicks`: optional `1..1000000` cooldown override (requires a non-null `Disposition`).
- `ReasonCode`: optional stable identifier validated via `ModuleCatalog.CheckId`.

Recorded into per-actor `Mind.Suppressions` (bounded to `32` entries per actor, cleared on retirement):

- `"transient"`: suppresses `(ActionId, Version, TargetId)` until `min(MaxTick, tick + (RetryAfterTicks ?? (rule.RetryDelay > 0 ? rule.RetryDelay : 1)))`, skips negative `Remember`, `RecordFamilyOutcome`, and `Discretionary.Preferences` loss penalties (preserving learned confidence when a retry fails temporarily), and wakes the actor at `Until` via `ComputeSleepDelay`.
- `"structural"`: retains negative `Remember` experience penalties and suppresses the `(ActionId, Version, TargetId)` pair while map revision, target supply revision, and target reconciliation revision remain unchanged (bounded optionally by `RetryAfterTicks`), automatically lifting after `ReviseHabitat`, `SupplyTarget`, or `ReconcileTarget`.
- Failed travel steps carrying `NextAction` and `TargetId` (when no `Work` or `Asset` is attached), as well as failed remote `Discretionary` `selfMaintenance` walk steps, also record the rejection suppression for that intended action target so the actor can pivot immediately.
- Active suppressions exclude matching candidates from both primary planning (`Options`) and `Discretionary` self-maintenance selection.

## Pre-Due Step Cancellation (`stepCancellationVersion: 1`)

`CancelStep` (`cancelStep`) lets a host or mixed-mode controller immediately abort an unexecuted pre-due `PendingStep` (`tick < DueTick`, `!Waiting`) for ordinary actions (`act`/`test`) or travel (`seek`/`return`/`explore`/`discretionary`/`shelter`):

- Accepts `StepCancellation(ActorId, Token, Tick, EvidenceId, Reason, SessionId?, Revision?)` with optional `{ Disposition, RetryAfterTicks, ReasonCode }`.
- Validates active host ownership (`"host"` or `"mixed"` odd host revision + live `SessionId`), active token matching `Mind.Step`, and rejects `Work != null` (use `cancelOperation`), `Asset != null` (use `respondAutonomy`/`respondExecution`), `NetworkInTransit`, or pre-network ticks.
- Releases any reserved `ActionRule` units without consuming stock, updates `Decision.State = "cancelled"` (`Outcome = null`), transitions `"resuming"` `ActivityProgress` to `"paused"`, clears active `Discretionary` state, records optional `ActionSuppression` (for pending actions, `seek` walks, and remote `Discretionary` `selfMaintenance` walks), emits `LifeEvent(ActorId, Tick, "stepCancelled", Place, step)`, reschedules the actor at `due = Tick` for immediate replanning (at `Tick + 1` if another of their steps was already cancelled in this tick and no suppression is recorded that keeps them from it, or there's no room for one more, so that a game which cancels everything still gets to the next tick), and persists durable `StepCancellationRecord` plus exact multi-actor FIFO-ordered `StepCancellationEvidenceIds` (when overwritten or non-default-ordered, capped at `4096` overwritten entries plus live entries) for cross-save duplicate `EvidenceId` rejection and replay idempotency.

**If a door is locked,** say so with a disposition. Without one, the actor knows the same as before. If they know the place and need what's there, they set off for it again, at once or in the next tick. With `Disposition = "transient"` and `RetryAfterTicks` they leave that action with that target alone until then. That goes for steps that lead to an action (`ActionId` or `NextAction`). It isn't about the door: if they can do something else behind it, or the same with another target, they set off for that next. So for a door that stays locked, change the map with `reviseHabitat`, and they look for another way. That also helps if they're only looking around.

## Non-Blocking Caravan Sponsorship (`caravanSponsorshipVersion: 1`)

`CaravanDispatchRequest` accepts an optional `SponsorId` (`CaravanView.SponsorId`):

- Must reference a known active identity, must not appear in `{ LeaderId } U EscortIds U MigrantIds`, and must not itself be `inTransit`.
- Unlike accompanying participants, the sponsor is NOT placed in `inTransit` and is NOT blocked by `checkParticipantFree`, allowing concurrent `behavior`, `procedures`, `affect`, `deliberation`, or multiple simultaneous sponsored caravans.
- Caravan cargo items default `OwnerId` to `SponsorId ?? LeaderId` and accept explicit `OwnerId = SponsorId` across load escrow, destination delivery (`arriveCaravan`), and abort return (`reportCaravanEvent`). While sponsored `caravanCargo` or active `CoinEscrow` (`UsesAccount`) remains in transit, `exit`, `retireActor`, `death`, `migrate`, and succession `settleEstate` are blocked (both live and when `network` is parked, and validated in `NetworkBook.Restore`) until arrival or abort clears the cargo/escrow custody.
- `networkStatus(actorId)` matches `SponsorId` alongside traveling participants; `ComputeManifestDigest()` binds `|sponsor:<SponsorId>` only when non-null.
