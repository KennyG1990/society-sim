# Window Release on Fulfilled One-Shot Agreements v1

## Capability & Contract

- **Capability:** `windowReleaseVersion: 1` on `"behavior"` (`checkCommitmentConflict` operation added).
- **Goal:** Allow an authorized one-shot agreement commitment (standalone `OfferTerm` or one-shot `LinkedDuty` with `period == 0`) to specify `windowPolicy: "releaseOnFulfillment"` alongside existing default `"exclusiveThroughEnd"`.
- **Execution boundary:** No automatic settlement or implicit action completion occurs. The actor must still independently choose and schedule the step, and the host/runtime must confirm physical completion via `Finish` / `Credit`. Pending or ambiguous/failed (`Success: false`) outcomes keep the exclusive reservation active through `end`.
- **Release semantics:** On confirmed fulfillment at `tick`, `GoalState.FulfilledAt` and `Agreement.ReleasedAt` / `Agreement.DutyReleases` record the exact release tick. From `tick` onward, `GoalHorizonEnd(c)` shrinks to `min(end, releasedAt)` so `IsGoalLiveForCap` and `CommitmentsOverlap` admit subsequent overlapping commitments or offers in the unused tail `[tick, end)`, while preserving historical records for `OfferStatus` and `CheckCommitmentConflict` even after expired/released `GoalState` entries are pruned from `Mind.Goals`.
- **Opt-out & parity:** Omitting `windowPolicy` (`null`) preserves `"exclusiveThroughEnd"` behavior and emits zero additional fields (`FulfilledAt == null`, `ReleaseOnFulfillment == null`, `ReleasedAt == null`, `DutyReleases == null`, and unchanged `OfferStatus` fields when neither `WindowPolicy` nor `ReleasedAt` is set).
- **Consent & checkpoint security:** `windowPolicy` participates in `TermDefinitions`/`Proposal` decision hashes (`consent`) and `PermitOffer` hashes, rejecting mismatched approvals or external permits. `AgreementCheckpoint` validates `FulfilledAt`, `ReleasedAt`, `DutyReleases`, and unreleased active obligations against tampered saves.

## Verification Plan

- **C# (`tests/HostContract/WindowRelease.cs`):** Opt-out parity, `plain`/`br2` early release (`[0, 30)` check-in -> `[10, 20)` duty), ambiguous/failed step retaining reservation, exclusive standby retaining `[10, 20)` through tick 30, reload + idempotent receipt replay + pruned goal history retention, crossed consent/permit rejection on `windowPolicy` changes, linked one-shot duty release, periodic release rejection, and checkpoint tamper checks.
- **Python / Starter CLI (`tests/check_window_release.py`):** Positional and `--starter` coverage across both maintenance-visit and resource-occupancy vocabularies, plus regression sweep across `check_agreements.py`, `check_external_offers.py`, `check_linked_agreements.py`, `check_commitments.py`, `check_modules.py`, `check_discretionary.py`, `check_borrowed_assets.py`, `check_district_handover.py`, `check_verifier_boundary.py`, `check_combined_multidecade.py`, and CI `Verify Candidate`.
