# Activity Inclinations Implementation Plan (#191)

- **Capability:** `inclinationVersion: 1` on `behavior` (`InclinationVersion = 1`), preserving all prior capability versions and opt-out parity.
- **Storage & Scoring (`src/SocietySim/Hosting/Inclinations.cs`):**
  - `InclinationUpdate` (per-actor, per-family bounded affinity `[-100, 100]`, monotonic revision, provenance, optional `Until` expiry, optional `Reason`, `Disclosable`/`DiscloseTo`).
  - `FamilyExperienceReport` (attested family experiences sharing `#179`'s halved counter & `2 * (wins + 1) / (wins + losses + 2)` preference multiplier).
  - Strictly positive `[3500, 20000]` bps combined multiplier so reluctant skilled actors remain capable and hard eligibility constraints always apply first.
- **Integration Points:**
  - `ActionRule.Family` (`Behavior.Score`, `Behavior.Settle`, `AutonomyPlanning.Search`, `Discretionary.EvaluateDiscretionary`)
  - `Operation.Family` (`Procedures`, `OrderPlanning.FindWork`, `OrderSettlement.SettleWork`, `ShortageDispatch.TryClaimAutonomousShortage`)
  - `OfferTerm.Family` (`Agreements.Evaluate`)
  - `ActorInspector` (`ActorTruthSection.Needs`, `ActorTruthSection.Inclinations`, `ActorEpistemicSection.Inclinations`)
  - `ModuleCatalog` & `ModuleCommands` (`setInclination`, `recordFamilyExperience`, `inclinationStatus`)
- **Verification:** `tests/HostContract/Inclinations.cs`, `tests/check_inclinations.py`, full C# + 17 Python regression suite run, independent Challenger rounds to `0H/0M/0L — READY`, and live `Verify Candidate` CI.
