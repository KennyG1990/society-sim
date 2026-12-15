# Multi-Host Onboarding Audit (Host #1 Vintage Story & Host #2 Abyssal Reef)

[Slice C3](https://github.com/KennyG1990/society-sim/issues/114) · [Society Sim v2](https://github.com/KennyG1990/society-sim/issues/111) · Baseline commit `7b4b467e76cd530258745e2fe1e4c8ab63a91638`

## 1. Host #1 — Vintage Story (`vs-villagers`) Read-Only Compatibility Proof

Without editing either sibling repository (`vs-villagers` verified completely clean via `git status --porcelain` before and after, `VS_VILLAGERS_GIT_CLEAN=true`; `vs-live` verified unmodified via empty `git diff` and pre-existing untracked timestamps predating C3), `src/SocietySim.Cli` was published in `Release` directly into a temporary `%TEMP%` staging directory (`VILLAGE_SOCIETY_HOME`) and exercised by all 7 existing `vs-villagers` integration contract suites:

- Published `SocietySim.dll` SHA-256: `bedb1340cc6cca62778f821c4202c9f9556f5d8821cb4e05082c133252d3d3bc`
- Published `SocietySim.Cli.exe` SHA-256: `387657fb9ecf918f0d5d9d70b857dc40964b4015a39bc625c145c564e41b27f0`

| Suite | Outcome | Duration (s) | Scope Verified |
| --- | --- | ---: | --- |
| `Transport.csproj -- agreements` | Pass (`rc=0`) | 3.494 | Consent/refusal/counter, expiry, bed overlap, dismissal, crossed save rejection |
| `Transport.csproj -- actions` | Pass (`rc=0`) | 0.944 | Host travel, work beating rest, stale refusal, order resumption |
| `Transport.csproj -- orders` | Pass (`rc=0`) | 7.667 | Arborist/potter/glass/cook/baker/garden multi-stage work, stale callbacks, cancellation |
| `Transport.csproj -- simulation` | Pass (`rc=0`) | 5.094 | Witness memory scoping, spoken/review schemas, crossed-world & corrupt checkpoint rejection |
| `Transport.csproj -- day` | Pass (`rc=0`) | 19.358 | Dual-resident 24h day, sleep/wake divergence, overnight reconnect, withdrawal, checkpoint rewind |
| `tests/host_autonomy.py` | Pass (`rc=0`) | 3.241 | Headless CLI `advanceAutonomy`/`respondAutonomy` parity & replay idempotency |
| `tests/day_capabilities.py` | Pass (`rc=0`) | 22.562 | Commitments, `reportDirection`, `setHelpPolicy`, withdrawn help-contact permission disproofs |

> [!NOTE]
> Interactive rendered Vintage Story 1.22.7 desktop frame-time profiling and in-world mouse/entity trials remain governed by `KennyG1990/vs-villagers` (`Project 66`) once Ken chooses to bump the pinned commit hash in `vs-villagers/scripts/village-sim.ps1`. These headless runs verify zero breaking wire or behavior regressions against the active mod suites.

## 2. Host #2 — Zero-Fork Second-Genre Adapter (`examples/second_genre/reef_host.py`)

Using **only** the extracted starter archive (`importlib` loading packaged `client.py`, verified by path assertion to resolve inside the extracted starter folder alongside `SocietySim.Cli.dll`, zero imports of `src/` or `SocietySim`), a **turn-based deep-reef research-drone ecology** adapter (`196` non-blank, non-comment LOC; asserted `60 <= LOC <= 240` in `tests/check_second_genre_host.py`) exercised a five-module `br1` manifest (`identity`, `behavior`, `memory`, `retrieval`, `social`):

- **Entity handle recycling & stale engine-callback disproof:** `HandleTable` unloaded zone `101 -> drone/alpha` and reloaded `101 -> drone/beta`, `205 -> drone/alpha`. Host resolution rejected `(101, drone/alpha)` as `stale_handle:101:drone/beta`; engine-level disproofs also confirmed both pre-restart `sessionId` (`"Expected this mixed execution session."`) and misrouted occupant `actorId="drone/beta"` (`"Stale host ownership."`) fail in `respondExecution` with `(units=3, reserved=1)` and actor charges `(10, 100)` unchanged before legitimate resolution of handle `205` (`drone/alpha`) settled `(2, 0)` and `charge=80`.
- **Epistemic veracity & hallucination separation:** Habitual liar `drone/alpha` (`honesty=15`) produced `deliberateLie` (`motive="habitual"`); innocent staler-knowledge relay by `symbiont/gamma` (`honesty=95`) produced `honestError` (`knownValue="hot"`); premature `expose` before firsthand evidence failed (`"contradicting evidence"`); post-evidence `expose` marked the lie exposed and caused `prepareReply(..., basis="deception")` for `drone/beta` to return zero options; out-of-range reply choice fell back cleanly (`reason="invalid-choice"`, rejecting turn reuse); spoken model hallucination rejected by reviewer returned `veracity="rejectedHallucination"` (`"I don't know."`); factual grounded reply cited `"obs-vent"`.
- **Disproof negative cases:** Submitting `G2` checkpoint with `G1` `expected_sha256` failed (`generation`), bit-flipped `G2` failed (`checksum`), and reopening `G1` rewound state completely (pending `harvest` reservation intact at `charge=10`, both actors' `recall` empty, `drone/alpha`/`drone/beta` G2 reports/deceptions/beliefs/relationships erased, `symbiont/gamma`'s G1 `vent-south=cool` belief preserved, and `socialVeracity` refusing G2 `lie-alpha`/`tell-gamma`).
- **Measured IPC Latency (starter built from commit `7b4b467e`, `portable-c3-a.zip`, SHA-256 `552c28c7c62019290a84be9f352c66642f33ee0149b0c0478e10c3c9bc6a56de`):** `78` timed `GameConnection.call` RPCs (including `_durable_save` `saveStatus` polls) measured `p50=0.881 ms`, `p95=10.516 ms`, `p99=28.682 ms`, `max=28.682 ms`. Headless JSON-lines IPC timings exclude game render-thread overhead.

## 3. Concrete Friction Register Feeding C4 (`#115`)

| # | Observed Host Friction | Source Site | Target C4 Capability |
| --- | --- | --- | --- |
| 1 | `vs-villagers/scripts/village-sim.ps1` manually probes 12 `*Version` fields on `modules` JSON because manifests cannot declaratively require capability versions. | `vs-villagers/scripts/village-sim.ps1:11-20` | Declarative `requiresCapabilities` & dependency-cycle preflight in `ModuleCatalog` (`#115`) |
| 2 | `DaySave.cs` copies full `.sim` files (`<Digest>.checkpoint`) per save boundary; long campaigns accumulate full replay logs without epoch pruning. | `vs-villagers/Villagers/DaySave.cs:43,64-66` | Versioned compacted epoch checkpoints (`br2`) folding routine settled history while preserving active commitments & duplicate guards (`#115`) |
| 3 | `vs-villagers` must disable `commerce`/`economy` so Society Sim does not duplicate physical grain/flour stacks owned by Vintage Story inventories. | `vs-villagers/docs/howto/simulation-boundary.md:49-51` | Shared Workday/Commerce ownership declaration & host stock provider substitution (`#115`) |
| 4 | Starter ZIP publishes framework-dependent `SocietySim.Cli.dll` (`UseAppHost=false`), whereas external C# mods launching subprocesses expect `.exe` or explicit `dotnet <dll>` guidance. | `tools/build_starter.py:17-18`, `vs-villagers/Villagers/Society.cs:25` | Document native `dotnet` launcher vs `dotnet publish` standalone host path clearly |
| 5 | `vs-villagers` opened separate `world.sim` (dialogue) and `day-v1.json` (day loop) slots, fragmenting actor biography from workday outcomes until unified. | `vs-villagers/Villagers/Society.cs:87`, `vs-villagers/Villagers/DaySave.cs:29` | Single multi-module manifest pattern demonstrated in Host #2 (`identity + behavior + memory + retrieval + social`) |
