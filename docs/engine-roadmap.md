# A simulation engine for game developers

The product is the reusable simulation. A game selects the behaviors it needs, provides what it already knows, and retains authority over its own game mechanics. Society Sim owns the facts its enabled modules produce. The private engine issue tracks the current work. [Engineering record](https://github.com/KennyG1990/society-sim/issues/2)

| Gate | Current scope | Acceptance for the next stage |
| --- | --- | --- |
| Developer setup | A versioned manifest, capability catalog, readiness check, C# library and JSON-lines process. A local starter ZIP can be built from source. | A second developer can set up a real mod using only the package, its guide and that game's mod hooks. |
| Memory | Stable host IDs, explicit witnesses, idempotent observation, bounded per-actor recall query and restored evidence. | Search and rank a long history, propagate hearsay with provenance, and connect optional dialogue using the same evidence. |
| Economy | An independent ledger for opening balances, same-currency payments, insufficient-funds rejection and retry-safe settlement. | Extract inventory and trade behind the same ownership contract. Prove a ticket refund or interrupted delivery in which stock and cash each have one writer. |
| Civic institutions | Optional dated rule matching and independently selectable police and fire dispatch. Units, reports, arrivals and outcomes have stable identities. | Add investigation evidence, lawful authority, staffing shifts and a funded emergency response without requiring a host-owned travel model to change. |
| Civic and economic composition | Modules coexist in one slot. Cross-system effects require explicit facts. | A jurisdiction funds a shift, the duty roster supplies a unit, and a resolved call settles the real wage exactly once. A memory of the incident is visible only to an actual witness. |
| Host-supplied or simulated services | Law and dispatch consume reports from either the game or the witness-report module. Preflight resolves owners, required modules and missing inputs. Movement and arrival confirmations can remain with the game. | Extend provider substitution to travel or funded shifts, negotiate versions and units, and reject cycles before starting a world. |
| Full-city profile | The existing headless town has its own authoritative save, calendar and economic systems. Its compatibility fixture stays live. | Bind those native systems to the modular ports incrementally. Prove one shared clock and account, offscreen continuity and save/reload parity in combined and reduced profiles. |
| Operational readiness | Atomic explicit saves, one writer per modular slot, duplicate and corruption controls. | Measure memory, CPU, checkpoint latency, recovery and history retention at target loads; then test independently installed host adapters. |

A game can stop at any passing gate. A memory-only game should never pay the startup cost of a town. Law, fire, economics and other features should each document their prerequisites, accepted commands, emitted facts, failure behavior, save semantics, and how to disable them while keeping existing commitments.
