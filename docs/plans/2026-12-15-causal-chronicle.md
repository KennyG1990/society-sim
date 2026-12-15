# V3-S1 · Causal Chronicle & Epistemic POV Explain API

[Society Sim v3](https://github.com/KennyG1990/society-sim/issues/143) · Scope v3 · Priority 1 of 7 · [Next](2026-12-15-markets-taxation-covert.md)

## Outcome

An opt-in `chronicle` module (`chronicleVersion: 1`) records a bounded acyclic causal graph of salient simulation events (`recordChronicle`) and exposes two strict query views via `explainChronicle` and `chronicleStatus`: an omniscient `world` truth graph for scenario inspection and an actor-scoped `actor` POV graph strictly filtered by what that actor witnessed firsthand, received as active non-retracted hearsay, exposed from deception, or observed as `public`.

## Contract and boundaries

`chronicle` has zero required module dependencies, imposes zero cost when disabled (`memory`-only worlds never emit `"chronicle"` in checkpoints), and uses strictly genre-agnostic fields (`EntryId`, `Tick`, `Kind`, `Salience`, `Summary`, `Site`, `Actors`, `CauseIds`, `EvidenceIds`, `Witnesses`, `Visibility`). When `identity` is enabled, `Actors` and `Witnesses` must resolve to bound actors; when `identity` is off and `memory` is enabled, `Witnesses` must be registered memory actors. Causal parent IDs must already exist with `parent.Tick <= child.Tick`, preventing live cycles, while checkpoint restore (`OpenVerified`) enforces full 3-color cycle detection even when `chronicle` is temporarily disabled in the manifest. Under `view="actor"`, hidden causes, invisible middle nodes, witnesses, visibility flags, hidden entry counts (`totalEntries`), and unexposed `SocialDeception` lies must never leak, returning `found=false` indistinguishable from unknown IDs; `br2` epoch compaction must pin every `EvidenceIds` citation so referenced memory observations are never folded away.

## Build order and executable checks

1. Add `ChronicleBook`, immutable records, epistemic visibility resolution, and cycle-checked serialization in `src/SocietySim/Hosting/Chronicle.cs`.
2. Add `PersonalMemory.WitnessedAtOrBefore`, `Social.EvidenceBasis` (with retraction, expiry, and `SocialDeception` exposure isolation), and `ActorIdentities.Known`.
3. Wire `ModuleCatalog`, `EngineSession`, `EngineSession.CaptureCompacted`, and `ModuleCommands`; document in `docs/chronicle.md` and `docs/module-api.md`, package in `tools/build_starter.py`, and extend `tests/check_starter.py`.
4. Add `tests/check_chronicle.py` covering multi-hop causal chains, actor POV blocking, hearsay link restoration, retraction, `SocialDeception` isolation, `asOfTick` bounds, `public` visibility, `br2` compaction survival, disable/re-enable, and corrupted checkpoint tamper rejections; verify with `HostContract`, `check_starter.py`, `check_modules.py`, `check_verifier_boundary.py`, `check_deception.py`, `check_epoch_compaction.py`, `check_combined_multidecade.py`, `check_district_handover.py`, and `check_compact.py` against `artifacts/portable-p107-b.zip`.

## Acceptance and recovery

Disprove via negative controls: self-cycle, missing parent, future-tick parent, altered replay ID, invalid salience/summary/visibility, `actorId` on `world`, missing `actorId` on `actor`, disabled-module rejection, unexposed `SocialDeception` node returning `found=false` to listener, middle-node omission blocking transitive hop in `actor` POV, and tampered checkpoint cycles/missing parents failing `OpenVerified`. Retain verified `main` baseline `e36b74fb4864636c6e5e94bbd188462d1fb4369e` (CI starter `67eeeba21eee3845b53825f07b35e13afb292e14f2081d69ae251313d82227a1`) for rollback and run `verify-pr` CI on branch `v3/universal-sim`.
