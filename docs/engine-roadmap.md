# A simulation engine for game developers

## Portable societies

[Scope and engineering records](https://github.com/KennyG1990/society-sim/issues/16) · Six equally weighted outcomes. Each sheet defines the target and how to disprove it. Run the relevant recovery and performance checks throughout.

1. [Per-actor execution handoff and recovery](plans/2026-12-12-actor-handoff.md) · [#17](https://github.com/KennyG1990/society-sim/issues/17)
2. [Beliefs, trust and social relationships](plans/2026-12-12-social-intelligence.md) · [#18](https://github.com/KennyG1990/society-sim/issues/18)
3. [Ownership, production, trade and finance](plans/2026-12-12-ownership-trade.md) · [#19](https://github.com/KennyG1990/society-sim/issues/19)
4. [Longer plans and reproducible experiments](plans/2026-12-12-deliberation.md) · [#20](https://github.com/KennyG1990/society-sim/issues/20)
5. [Collective decisions and lasting institutions](plans/2026-12-12-institutions.md) · [#21](https://github.com/KennyG1990/society-sim/issues/21)
6. [Portability and production qualification](plans/2026-12-12-qualification.md) · [#22](https://github.com/KennyG1990/society-sim/issues/22)

## Current capabilities

The product is the reusable simulation. A game selects the behaviors it needs, provides what it already knows, and retains authority over its own game mechanics. Society Sim owns the facts its enabled modules produce. The engine issue tracks the current work. [Engineering record](https://github.com/KennyG1990/society-sim/issues/2)

The [RAG domain contract](rag-domains.md) covers host selection, linked evidence and teaching. Its next integration check is an actual game emitting perceptions and acting on a learned procedure.

| Gate | Current scope | Acceptance for the next stage |
| --- | --- | --- |
| Actor identity | A host binds an individual to a stable actor ID, chooses its kind, roles, affiliations and capabilities, and restores the binding with the world. [Identity API](actor-identity.md) | Verify scene unload, recycled handles, changes of allegiance and paired save rewind through a real game adapter. Autonomous creature ecology remains open. |
| Developer setup | A versioned manifest, capability catalog, readiness check, C# library and JSON-lines process. A local starter ZIP can be built from source. | A second developer can set up a real mod using only the package, its guide and that game's mod hooks. |
| Memory | Ranked recall and audience-scoped evidence persist with the save. [Sourced dialogue v1](sourced-dialogue.md) adds cited disagreements, follow-ups, firsthand confirmation and indexed exact reads. [Spoken preferences](preferences.md) preserve belief attribution. [Temporary context](turn-context.md) lasts within an audience session. [Hosted and packaged evidence](evidence/sourced-dialogue-v1/README.md) records the quality and latency limits. | Measure input-to-speech and unsupported claims in a real game. Extend attributed delivery into autonomous gossip. [Engineering record](https://github.com/KennyG1990/society-sim/issues/3) |
| Relationships | [Social reports](social.md) circulate at contact, affect exploration and break ties between suppliers. Hosts can record private observations, corrections and obligations. | Measure longer-lived networks and biased reports in a real host. |
| Economy | The ledger backs [commerce](commerce.md) including shortage-driven quotes on authorized lots, partial delivery, escrow, refunds and credit. Barter can run without currency. | Reconcile workday inventories, add insolvency priorities and test autonomous hiring and reinvestment. |
| Planning and discovery | [Deliberation](deliberation.md) ranks longer action sequences. Actors can compare bounded differences with repeating patterns, request fresh tests and challenge a prediction. | Test independent application of results to production. |
| Civic institutions | Optional dated rule matching and independently selectable police and fire dispatch. Units, reports, arrivals and outcomes have stable identities. | Add investigation evidence, lawful authority, staffing shifts and a funded emergency response without requiring a host-owned travel model to change. |
| Civic and economic composition | [Mutual aid](cooperation.md) can form through the scheduler. A host can attest life stages and [settle an estate](institutions.md) with one consenting heir. | Exercise funded dispatch in a live adapter and extend succession to dependent care and multiple beneficiaries. |
| Host-supplied or simulated services | Law and dispatch consume reports from either the game or the witness-report module. Preflight resolves owners, required modules and missing inputs. Movement and arrival confirmations can remain with the game. | Extend provider substitution to travel or funded shifts, negotiate versions and units, and reject cycles before starting a world. |
| Autonomous behavior | [Scheduled actors](autonomy.md) explore, [negotiate duties](agreements.md), compare [commitments](commitments.md), learn [personal routes](route-learning.md) on [changing maps](habitat.md) and resume [partial work](progress.md) under [mixed execution](handoff.md). [Operations](procedures.md) can cost energy. [Stationary batches](stationary-custody.md) stay behind during handover. | Prove physical custody and routing in a running host. Test long-lived catalogs, automatic recruitment and shared equipment contention. |
| Portable workday | A household purchase can trigger paid input consumption, production, hauling and wages in one modular save. An alternate carrier can take an available route. Buyers keep their own meal observations when memory is enabled. [Workday API and food district](portable-workday.md#household-demand-and-paid-inputs) | Connect a real host. Add competing shelf owners and supplier offers, household movement and general trade beyond fixed prices. Measure connected workloads at larger scales. |
| Full-city profile | The existing headless town has its own authoritative save, calendar and economic systems. Its compatibility fixture stays live. | Bind the remaining native systems to modular ports incrementally. Prove shared time, accounts and save parity as households, infrastructure and other profiles are integrated. |
| Operational readiness | One bounded background writer per slot, verified generation restore, and a [packaged ten-hour comparison](performance/session-latency.md#background-checkpoint-comparison) with six matching checkpoint hashes. A [two-generation host fixture](../examples/modules/paired_save.py) checks rewind and witness isolation. | Test a character interaction and rewind in a running host. Measure dense histories, the 128 MiB ceiling, and frame times in a host. |

A game can stop at any passing gate. A memory-only game should never pay the startup cost of a town. Law, fire, economics and other features should each document their prerequisites, accepted commands, emitted facts, failure behavior, save semantics, and how to disable them while keeping existing commitments.
