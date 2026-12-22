# Affiliation-Scoped Epistemic Visibility & Sensor Contact Tracks

The opt-in `sensors` module (`sensorsVersion: 1`, requires `identity`, owns `["epistemicVisibility", "sensorContacts"]`, optional integration with `regions`, `behavior`, `deliberation`, `memory`, `retrieval`, `inspector`, and `deltaFeed`) separates objective world truth from affiliation-scoped epistemic tracks ("epistemic visibility"). Unrefreshed contacts deterministically decay from `confirmed` -> `stale` -> `lost`, host-attested clean sweeps transition tracks immediately to `disproven`, and planner/packet/dialogue/inspector surfaces never leak hidden contacts across affiliations. When `sensors` is omitted, checkpoints omit the `sensors` section completely and behavior/retrieval/packet outputs remain byte-identical.

## Track Fidelity, Aging & Clean-Sweep Disproof

- **Fidelity tiers (`reportSensorDetection`):** Tracks (`<= 8,192`, up to `16` sorted properties) carry `Confidence` (`1..100`), `EstimatedCount` (`1..1000000`), and location (`siteId` and/or `regionId`):
  - `contact`: coarse presence/count (`signature`, `category`, and `subjectId` must be `null`).
  - `signature`: requires non-null `signature` (`category` and `subjectId` must be `null`).
  - `classified`: requires non-null `category`, optional `signature` (`subjectId` must be `null`).
  - `identified`: requires non-null `subjectId` and `subjectKind` (`actor` | `target` | `entity`, default `entity`), optional `category` and `signature`.
- **Closed-form decay & hysteresis (`advanceSensors`, `setSensorPolicy`):**
  - Confidence decays linearly from `(AnchorTick, AnchorConfidence)`: `Conf(t) = max(0, AnchorConfidence - (t - AnchorTick) * ConfidenceDecayPerTick)`.
  - Active tracks transition `confirmed -> stale` at `min(LastObservedTick + StaleAfterTicks, tConf <= StaleConfidenceThreshold)` and `confirmed|stale -> lost` at `min(LastObservedTick + LostAfterTicks, tConf <= LostConfidenceThreshold)`.
  - Sparse multi-tick jumps produce bit-for-bit identical states, `TransitionSequence`, `LastStateChangeTick`, and checkpoints as tick-by-tick stepping. Policy relaxation never auto-promotes an already `stale` track back to `confirmed`.
- **Area sweeps (`reportAreaSweep`):** Scoped strictly to `AffiliationId` at `SiteId` or `RegionId` (matching tracks directly at that region or at sites bound in `regions`), immediately transitioning unrefreshed matching tracks to `disproven` while preserving explicit `observedTrackIds`. Unfiltered sweeps append strictly ascending tick history (`(AffiliationId, "site"|"region", LocationId, Ticks[])`) so disproof of older personal sightings works across save/reload and historical `AsOfTick` queries without cross-site over-invalidation.
- **Explicit sharing (`shareSensorTrack`):** Copies an active `confirmed` or `stale` track to a distinct `ToAffiliationId` with attenuated confidence (`-ConfidencePenalty`), incremented `Hops` (`<= 16`), preserved original `LastObservedTick` age, and `ReceivedTick` historical boundary (`AsOfTick < ReceivedTick` hides the shared track).

## Epistemic Boundary Enforcement

- **Strict affiliation POV (`querySensorContacts`, `evaluateSensorVisibility`, `sensorStatus`):** Queries never expose another affiliation's tracks or future observations (`AsOfTick >= ReceivedTick`).
- **Behavior & autonomous planning (`Behavior`, `Autonomy`):** When `EnforceBehaviorVisibility` is true for an actor's affiliation, manual/non-enrolled selection requires an active `identified` affiliation track (or an un-disproven personal observation), and autonomous remote-site planning excludes sightings disproven by a newer affiliation clean sweep. Track updates and sweeps wake only planners holding that affiliation.
- **Decision packets, dialogue & inspection (`DecisionPackets`, `ContextRetrieval`, `SourcedDialogue`, `ReadAccount`, `ActorInspector`, `DeltaFeed`):** Decision packets (`VisibleContacts`, `VisibleEvidence`) and retrieval prompts (`intelligence` domain, `sensors/` IDs protected against `learn` forgery) intersect actor and listener affiliations when `ListenerId` is supplied, keeping firsthand active confirmations `witnessed` while marking shared/teammate/disproven accounts `reported` (except firsthand sweep disproof). External `inspectActor` observers see only tracks owned by their own affiliation, and `DeltaFeed` marks affiliation-scoped `sensors` deltas `Private = true`.

## Operations

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `setSensorPolicy` | `eventId`, `tick`, optional `affiliationId`, threshold/decay/gating fields, `clearAffiliationOverride` | Configures default or per-affiliation aging, confidence decay, and behavior visibility policy. |
| `reportSensorDetection` | `eventId`, `tick`, `trackId`, `affiliationId`, `fidelity`, `confidence`, `siteId`/`regionId`, optional `subjectId`, `subjectKind`, `category`, `signature`, `estimatedCount`, `observerActorId`, `source`, `properties[]`, `summary` | Records or refreshes an affiliation-scoped contact track. |
| `reportAreaSweep` | `eventId`, `tick`, `affiliationId`, `siteId`/`regionId`, optional `observerActorId`, `observedTrackIds[]`, `categoryFilter`, `includeLost`, `source`, `reason` | Disproves unobserved tracks in the swept site or region for that affiliation and updates sweep coverage. |
| `shareSensorTrack` | `eventId`, `tick`, `sourceTrackId`, `targetTrackId`, `fromAffiliationId`, `toAffiliationId`, optional `senderActorId`, `recipientActorId`, `confidencePenalty`, `source` | Shares a live track across affiliations with confidence attenuation and original age preservation. |
| `advanceSensors` | `eventId`, `tick` | Advances contact decay/expiration monotonically to `tick` and returns triggered transitions. |
| `querySensorContacts` | `actorId` or `affiliationId`, optional `asOfTick`, `siteId`, `regionId`, `subjectId`, `category`, `state`, `minConfidence`, `minFidelity`, `includeLost`, `includeDisproven`, `limit` | Returns strictly scoped visible contacts at `asOfTick`. |
| `evaluateSensorVisibility` | `actorId` or `affiliationId`, optional `asOfTick`, `trackId`, `subjectId`, `siteId`, `regionId`, `category`, `includeStale`, `minConfidence`, `minFidelity` | Checks whether the scoped viewer sees matching contacts or own confirmed observations. |
| `sensorStatus` | optional `view` (`world` \| `actor` \| `affiliation`), `actorId`, `affiliationId`, `includeHistory` | Inspects sensor policies, stored tracks, and transition history from the requested POV. |
