# V6-S3 Design & Verification Record — Affiliation-Scoped Epistemic Visibility & Sensor Contact Tracks (#261)

- **Branch / Base:** `v6/realtime-strategy-core` @ `ca5909b68839591423b789d11b9167848e558b97`
- **Module:** `sensors` (`sensorsVersion = 1`, `requiresModules = ["identity"]`, `owns = ["epistemicVisibility", "sensorContacts"]`)

## Architecture Summary
1. `src/SocietySim/Hosting/SensorContacts.cs` implements `SensorsBook`, immutable `SensorsImage`, all public DTOs (`SensorPolicyRequest`, `SensorDetectionRequest`, `SensorSweepRequest`, `SensorShareRequest`, `SensorAdvanceRequest`, `SensorContactQuery`, `SensorVisibilityQuery`, `SensorStatusQuery`, and views/results), closed-form sparse-vs-dense event-jumping `AdvanceTo`, and SHA-256 checkpoint verification + post-digest structural/state/sortedness tamper validation.
2. Closed-form aging & decay:
   - Active tracks decay linearly (`ConfAt(t) = max(0, AnchorConfidence - (t - AnchorTick) * ConfidenceDecayPerTick)`), crossing `confirmed -> stale` at `tStale = min(LastObservedTick + StaleAfterTicks, tConfStale)` and `* -> lost` at `tLost = min(LastObservedTick + LostAfterTicks, tConfLost)`.
   - Host-attested `reportAreaSweep` transitions matching tracks for the sweeping affiliation immediately to `disproven` while preserving explicit `observedTrackIds` and recording unfiltered `sweepCoverage` (`(AffiliationId, "site"|"region", LocationId, LatestTick)`).
   - `shareSensorTrack` copies a live contact across affiliations with confidence attenuation while preserving `LastObservedTick` age and enforcing `ReceivedTick` historical isolation.
   - `setSensorPolicy` advances active clocks first, re-anchors affected tracks, applies new thresholds/decay, and enforces monotonic state transitions (never auto-un-staling on threshold relaxation).
3. Epistemic isolation matrix across all 5 surfaces:
   - **Module queries:** `QuerySensorContacts`, `EvaluateSensorVisibility`, `SensorStatus` (`view: "actor" | "affiliation" | "world"`), strictly scoped by actor/affiliation and `AsOfTick >= ReceivedTick`.
   - **Planner & target selection:** `Behavior.Choose`, `DecisionPackets.LegalCandidates`, and `AutonomyPlanning.Options` enforce `SensorTargetVisible` (when enabled) and `SensorSightingDisproven`, with affiliation-scoped wakeup (`WakeForSensorAffiliation`) that never wakes rival affiliations.
   - **Decision packets:** `DecisionPacket.VisibleContacts` (nullable for 100% opt-out parity) and `VisibleEvidence` restrict tracks/evidence to shared `(ActorId, ListenerId)` affiliations.
   - **Retrieval & dialogue:** `PersonalMemory.Visible` / `ReadAccount` and `ContextRetrieval` (`"intelligence"` domain, `sensors/` IDs protected against `ContextKnowledge` spoofing) inject affiliation-scoped contacts (`witnessed` only for active `confirmed` firsthand observer or firsthand clean-sweep disprover; `reported` otherwise) and redact across outsider listeners.
   - **Inspector & DeltaFeed:** `ActorEpistemicSection.SensorContacts` exposes own-affiliation tracks on `self`, observer's affiliation tracks about `subject` on external `observer`, and `DeltaFeed` emits `"sensors"` deltas with `Private = true`.

## Verification Criteria
- Release build (`0` warnings / `0` errors across all 5 `.csproj` projects with `-warnaserror`)
- `HostContract.exe` (`32/32` suites including `SensorContactsContract`: T1–T7 + cross-module epistemic leak assertions + forged-digest tamper checks)
- Packaged starter ZIP validation (`check_starter.py`, `check_sensor_contacts.py` across two non-matching domains: alpine wildlife tracking and orbital traffic/beacon monitoring, including optional `regions` sweep synergy, `br2`, parked-module, forks, and tamper checks)
- Independent Challenger convergence (`0 HIGH / 0 MEDIUM / 0 LOW — READY`)
- CI `Verify Candidate` `PROTECTED_VERIFIED` (`106/106` suites)
