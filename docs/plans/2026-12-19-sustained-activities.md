# Sustained Activity Duration, Occupancy & Release v1 (`#213`)

## Capability & Contract

- **Capability:** `sustainedActivityVersion: 1` on `"behavior"` (`defineSustainedActivity`, `reportSustainedActivity`, `sustainedActivityStatus` operations).
- **Goal:** Allow an actor to autonomously initiate a sustained, interval-based activity (`start`), decide whether to continue until the next check (`continue`) or ask to end early (`endEarly`), and rely strictly on host-confirmed physical entry/occupancy/release (`entered`, `entryDenied`, `occupied`, `releaseBlocked`, `released`) before applying elapsed effects or unlocking incompatible work.
- **Data-driven inputs:** `SustainedActivityRule` specifies `activityId`, `version`, `siteId`, optional `targetId`, `intervalTicks`, `minDuration`, `maxDuration`, `effectsPerInterval`, optional permitted window (`windowStart`, `windowEnd`, `period`), `checkInterval`, `stopThreshold`, `safeInterruptInterval`, optional `requiredTag`, `family`, `importance`, and `safeToInterruptBeforeMin`. Zero hardcoded creature/vehicle/game types.
- **Deterministic sparse-vs-frequent parity:** Crediting advances strictly across verified `intervalTicks` steps bounded by `observedElapsed` and `maxCreditableElapsed`, evaluating continuous need decay cleanly at each step boundary `startedAt + k * intervalTicks` so frequent polling and large multi-tick clock jumps yield identical need levels.
- **Execution safety & paused-clock guard:**
  - Paused host clocks (`tick == lastReportTick`), missing/retired sites, detached targets, denied facility access, and `entryDenied` yield zero recovery.
  - Replay by `eventId` is idempotent (`applied: false`, zero duplicate credit).
  - Unconfirmed release (`releaseBlocked` while `state == "releasing"`) locks out incompatible actions, travel, order steps, and discretionary steps, while preserving existing obligations, work orders (`custody`), and resume references (`resume`).
- **Opt-out parity & checkpoint security:** When zero sustained rules/occurrences/events exist, `AutonomyImage.Sustained` is `null`, preserving byte-identical opt-out save digests. Saved state includes a canonical SHA-256 `Digest` and structural bounds checks.

## Verification Plan

- **C# (`tests/HostContract/SustainedActivities.cs`):** Opt-out parity, two agents with different depletion (recovered leaves earlier, depleted continues), missing place / `entryDenied` / paused clock zero free credit, save while occupied (`plain` & `br2`) + `eventId` replay + high-priority `SetCommitment` + active `WorkOrder` custody & resume preservation + `releaseBlocked` lock + restore & release, safe interruption gating vs immediate access/window overrides, sparse-vs-frequent clock parity, mixed execution `SessionId`/`Revision`, and checkpoint tamper rejection.
- **Python / Starter CLI (`tests/check_sustained_activities.py`):** Positional and `--starter` coverage across both `#213` vocabularies (creature resting & autonomous vehicle charging) in `plain` and `br2`, plus regression sweep and CI `Verify Candidate`.
