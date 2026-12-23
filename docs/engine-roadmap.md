# A simulation engine for game developers

## Portable societies

[Scope and engineering records](https://github.com/KennyG1990/society-sim/issues/16) · Six equally weighted outcomes. Each sheet defines the target and how to disprove it. Run the relevant recovery and performance checks throughout.

1. [Per-actor execution handoff and recovery](plans/2026-12-12-actor-handoff.md) · [#17](https://github.com/KennyG1990/society-sim/issues/17)
2. [Beliefs, trust and social relationships](plans/2026-12-12-social-intelligence.md) · [#18](https://github.com/KennyG1990/society-sim/issues/18)
3. [Ownership, production, trade and finance](plans/2026-12-12-ownership-trade.md) · [#19](https://github.com/KennyG1990/society-sim/issues/19)
4. [Longer plans and reproducible experiments](plans/2026-12-12-deliberation.md) · [#20](https://github.com/KennyG1990/society-sim/issues/20)
5. [Collective decisions and lasting institutions](plans/2026-12-12-institutions.md) · [#21](https://github.com/KennyG1990/society-sim/issues/21)
6. [Portability and production qualification](plans/2026-12-12-qualification.md) · [#22](https://github.com/KennyG1990/society-sim/issues/22)

## v2 Continuation: Personality, live hosts and convergence

[Scope and engineering records](https://github.com/KennyG1990/society-sim/issues/111) · Six equally weighted outcomes extending the engine while keeping v1 (`#16`) intact in `Review` and preserving all five design invariants (zero host vocabulary, pay-for-what-you-enable, strict epistemic boundaries distinguishing deliberate personality-driven lies from honest errors and rejected hallucinations, single-writer conservation, and falsifiable checks). First rendered host target: Vintage Story mod (adapter strictly outside this repository).

1. [Personality dispositions, intentional lying and veracity detection](plans/2026-12-14-personality-deception.md) · [#112](https://github.com/KennyG1990/society-sim/issues/112)
2. [v1 qualification closure and independent protected verifier](plans/2026-12-14-v1-qualification-verifier.md) · [#113](https://github.com/KennyG1990/society-sim/issues/113)
3. [Live rendered host integration and second-genre onboarding](plans/2026-12-14-live-rendered-hosts.md) · [#114](https://github.com/KennyG1990/society-sim/issues/114)
4. [Compacted epoch persistence, workday unification and provider negotiation](plans/2026-12-14-compacted-persistence-providers.md) · [#115](https://github.com/KennyG1990/society-sim/issues/115)
5. [Complete portable society depth and host-independent contracts](plans/2026-12-14-portable-society-depth.md) · [#116](https://github.com/KennyG1990/society-sim/issues/116)
6. [Full-town convergence and multi-decade combined-load qualification](plans/2026-12-14-town-convergence-scale.md) · [#117](https://github.com/KennyG1990/society-sim/issues/117)

## v3 Expansion: Causality, living markets, coalitions, affect and host ergonomics

[Scope and engineering records](https://github.com/KennyG1990/society-sim/issues/143) · Seven equally weighted opt-in capabilities on `v3/universal-sim` preserving zero host vocabulary, strict epistemic and authority boundaries, pay-for-what-you-enable, single-writer `BigInteger` conservation, `.town` compatibility, and Workflow v4 independent verification on PRs.

1. [Causal Chronicle & Epistemic POV Explain API](plans/2026-12-15-causal-chronicle.md) · [#144](https://github.com/KennyG1990/society-sim/issues/144)
2. [Dynamic Price Discovery, Civic Taxation & Covert Markets](plans/2026-12-15-markets-taxation-covert.md) · [#145](https://github.com/KennyG1990/society-sim/issues/145)
3. [Informal Coalitions, Boycotts, Strikes & Social Norms](plans/2026-12-15-coalitions-norms.md) · [#146](https://github.com/KennyG1990/society-sim/issues/146)
4. [Event-Grounded Affect, Stress, Grief & Morale Momentum](plans/2026-12-15-affect-morale.md) · [#147](https://github.com/KennyG1990/society-sim/issues/147)
5. [Skill Mastery, Multi-Shift Apprenticeships & Crew Projects](plans/2026-12-15-skills-apprenticeships-crews.md) · [#148](https://github.com/KennyG1990/society-sim/issues/148)
6. [Inter-Settlement Networks, Caravans & Delayed Rumors](plans/2026-12-15-settlement-networks.md) · [#149](https://github.com/KennyG1990/society-sim/issues/149)
7. [Host Ergonomics: Typed Delta Feed, Counterfactual Forking & Inspector](plans/2026-12-15-host-ergonomics-deltas-forks.md) · [#150](https://github.com/KennyG1990/society-sim/issues/150)

## v4 Expansion: Real-time living-settlement capabilities

[Scope and engineering records](https://github.com/KennyG1990/society-sim/issues/174) · Origin: [#172](https://github.com/KennyG1990/society-sim/issues/172) · Six equally weighted domain-agnostic capabilities on `v4/living-settlement` enabling dynamic stock reconciliation, scaled topology & compaction, audited external need adjustments, multi-input shortage orders, transient hazards, off-duty leisure/social intents, and privacy-safe social exchange deltas without weakening v1/v2/v3 conservation, epistemic boundaries, or `.town` compatibility.

1. [Reconcilable Target Stock & Scaled Dynamic Habitat Topology](plans/2026-12-16-reconcilable-targets-topology.md) · [#175](https://github.com/KennyG1990/society-sim/issues/175)
2. [Audited Host-Attested External Need / Condition Deltas](plans/2026-12-16-audited-need-deltas.md) · [#176](https://github.com/KennyG1990/society-sim/issues/176)
3. [Multi-Input Bills of Materials & Shortage-to-Order Dispatch](plans/2026-12-16-multi-input-bom-shortage-dispatch.md) · [#177](https://github.com/KennyG1990/society-sim/issues/177)
4. [Host-Attested Transient Hazards & Shelter-Seeking](plans/2026-12-16-transient-hazards-shelter.md) · [#178](https://github.com/KennyG1990/society-sim/issues/178)
5. [Discretionary Off-Duty Social, Leisure & Self-Maintenance Intents](plans/2026-12-16-discretionary-social-leisure.md) · [#179](https://github.com/KennyG1990/society-sim/issues/179)
6. [Host-Observable Inter-Actor Social Exchange Events](plans/2026-12-16-social-exchange-deltas.md) · [#180](https://github.com/KennyG1990/society-sim/issues/180)

## Current capabilities

The product is the reusable simulation. A game selects the behaviors it needs, provides what it already knows, and retains authority over its own game mechanics. Society Sim owns the facts its enabled modules produce. The engine issue tracks the current work. [Engineering record](https://github.com/KennyG1990/society-sim/issues/2)

The [RAG domain contract](rag-domains.md) covers host selection, linked evidence and teaching. Its next integration check is an actual game emitting perceptions and acting on a learned procedure.

| Gate | Current scope | Acceptance for the next stage |
| --- | --- | --- |
| Actor identity | A host binds an individual to a stable actor ID, chooses its kind, roles, affiliations and capabilities, and restores the binding across restarts and lifecycle stages (`birth`/`seed`/`stage`/`assignGuardian`/`handoffCare`/`migrate`/`arrive`/`death`). [Identity API](actor-identity.md) | Measure rendered unload, recycled handles, and live NPC ecology in a running game client (Project `#66`). |
| Developer setup | Versioned manifest, automated `check-config` & `negotiateCapabilities` preflight (versions, units, cycle rejection), C# `EngineSession`, JSON-lines CLI, reproducible starter archive, and [zero-fork second-genre audit](onboarding-audit.md) validated alongside Host #1 (`vs-villagers`). | Measure frame-budget latencies during live game play in the Vintage Story host. |
| Memory & dialogue | Ranked recall, [sourced dialogue v1](sourced-dialogue.md), [spoken preferences](preferences.md), [temporary turn context](turn-context.md), gossip-to-dialogue bridge (`prepareReply` / `recordGossip`), and formal host-bounded [decision packets](decision-packet.md). | Measure live input-to-speech and player-facing latency in a rendered game session. [Engineering record](https://github.com/KennyG1990/society-sim/issues/3) |
| Relationships & veracity | [Social reports](social.md), personality dispositions, intentional deception (`lie` / `fabrication`) vs. honest error (`honestError`) and rejected hallucinations, firsthand veracity checks, and [generic contests](institutions.md) circulate at contact and govern trust/adjudication. | Measure longer-lived networks and social reputation feedback inside a rendered host. |
| Economy | [Commerce](commerce.md) covers multi-site firms, leases/defaults, escrow, partial delivery, credit, and workday unification ([workday-commerce bridge](portable-workday.md)). [Workshops](workshops.md) and [business operations](business.md) track procurement, employees, and insolvency. | Benchmark large connected player-and-NPC economies under live host traffic. |
| Planning and discovery | [Competing objectives](deliberation.md) with host-bounded [decision packets](decision-packet.md), [process planning](processes.md), replicated experimentation, and instruction. | Validate physical action feedback and discovery chains inside a rendered game world. |
| Civic institutions & households | Dated rule matching, funded police/fire dispatch (`GroupReserved` cash isolation), secret ballots (vote choices never persisted), [households & care coverage](town-convergence.md), utilities/facilities, market zoning, and multi-heir [estates](institutions.md). | Exercise municipal services and household care transitions across a live rendered settlement. |
| Host-supplied or simulated services | Manifest capability/unit/version negotiation, cycle detection, and host/module substitution across law, dispatch, witnesses, travel, and workday inputs. [Verifier boundary](verifier.md) | Validate host-substituted travel and funded shifts during live gameplay sessions. |
| Autonomous behavior | [Scheduled actors](autonomy.md), [agreements](agreements.md), [commitments](commitments.md), [route learning](route-learning.md), [finding out why something keeps failing](finding-out-why.md), [partial progress](progress.md), [mixed execution](handoff.md), [stationary batches](stationary-custody.md), and mutual-aid [cooperation](cooperation.md). | Verify physical custody, multi-actor scheduling, and frame budgets in a running rendered host. |
| Full-town modular convergence | [Town convergence](town-convergence.md) puts households, care shifts, municipal utilities, public facilities, market zoning, and 15-module [combined-society loads](performance/combined-load.md) on `EngineSession` with `br2` epoch compaction (`obs`/`xfer`/`uses`), preserving `AT_718`/`AT_1451` `.town` compatibility. | Complete owner-gated acceptance on protected CI and live rendered integration before retiring historical `.town` artifacts. |
| Operational readiness & qualification | Independent 77-suite CI [verifier & tamper boundaries](verifier.md), `br2` [compacted epoch checkpoints](checkpoint-encoding.md), 60–90 year 15-module parity & 1,000-actor combined peak tests ([combined-load.md](performance/combined-load.md)), and read-only `vs-villagers` compatibility. | Complete owner-authorized 10-hour wall-clock endurance run (`tenHourWallClockQualified=false`), configure owner branch protection + optional `SOCIETYSIM_VERIFIER_KEY`, and pass rendered desktop verification. |

A game can stop at any passing gate. A memory-only game should never pay the startup cost of a town. Law, fire, economics and other features should each document their prerequisites, accepted commands, emitted facts, failure behavior, save semantics, and how to disable them while keeping existing commitments.
