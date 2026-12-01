# Brickward City resident database and first cast

Archived town engineering report. [Original at bcd732d2](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/resident-database.md) · [Society Sim research guide](../README.md)


**Status** — The version 1 SQLite schema and first Riverside scene are verified as isolated fixtures. The production scheduler, game integration, AI behavior, and full city economy are separate implementation milestones.

## A resident has a life even when nobody is talking to them

A convincing resident needs an identity, a place they belong, things they have to do, things they want, and reasons to make different choices under the same pressure. Start with a small decision vocabulary and a visible causal trail. Mara values being dependable but resents being treated as always available. That can affect whether she accepts an extra shift. Her actual shift, wage, money and available time come from the simulation. Rhea may like keeping staples cheap, yet order less stock if payroll is already at risk. The goal is continuity across street observation, typed conversation, speech, and actions that have real effects.

| Category | Version 1 persistence | Effect in the game |
| --- | --- | --- |
| Identity and life stage | `resident`, stable key, name, birth time, present/away/deceased state, CPU or player control | Someone seen again is the same person. Age follows the city clock. Later-life transitions will use explicit events. |
| Household and place | `household`, `household_member`, `tenancy`, `place` | Roommates and household commitments persist. Housing and job opportunities are tied to accessible, owned locations. |
| Work and time | `employment`, `shift` | Jobs have a location, wage and calendar. An NPC can take time off, be reassigned or miss work. Overlapping accepted shifts are rejected. |
| Persona | Immutable `persona_revision` plus `active_persona` | Temperament, values in tension, social boundaries, speech style, habit, stress response and interest. Sociability, adaptability and dutifulness feed bounded decision scores. Similar traits can produce different decisions under different constraints. |
| Needs and current activity | `resident_state` with hunger, fatigue, stress, social need, place, activity, reason event, version and next wake time | “Why are you at the park?” is answered from the current resident state and causal event. Meter changes and choices happen in the CPU simulation. Needs are checkpointed snapshots. |
| Intentions and obligations | `goal` for aspirations and current aims, `commitment` for explicit promises to someone | A resident can have a personal ambition and a promise to show up today. A promise can be kept, broken or cancelled, with an attributed event. |
| Relationships | Sparse directional `relationship` edges | Mara may trust Jules more than Jules trusts Mara. Familiarity, trust and the last consequential interaction can affect what someone tells you or whether they accept your offer. |
| Lived events and beliefs | `world_event`, `event_cause`, `observation` | A road closure exists once. A witness can know it directly, while another resident heard about it. Acquisition, certainty, expiry and source preserve the difference. |
| Speech and memory retrieval | `speech_event`, observer links, rebuildable `event_search` FTS5 index | One STT transcript can reach the intended listener and eligible nearby NPCs. Current facts are resolved first. Search returns only the selected resident’s current observations. |
| Model provenance | `persona_candidate` keyed by resident and request fingerprint | Player2 drafts voice and behavioral flavor. A review can promote suitable text to a new persona revision. Generated text cannot assign a job, move a person, close a road or create a promise. |

### Authorship and causality boundaries

- A **resident** is the persistent person. A **persona** is a versioned disposition and voice. A **goal** is an intended outcome. A **commitment** is an obligation with a beneficiary, time and status. A **world event** is what the simulation recorded. An **observation** records what a resident learned and how they learned it.
- One database is a save branch. Checkpoint state and accepted world changes together through one authoritative writer. The command key makes application idempotent. The event links trace consequences. Runtime proposal acceptance still has to check branch, entity versions, employment terms, cash, inventory, actor permissions and time. A missing joint precondition rejects the transaction, including its corresponding event.
- The CPU scheduler keeps hot state and due work in memory. SQL is the durable store and a good way to inspect a saved checkpoint. Drive decisions from timing and invalidated conditions. Keep authored voice, semantic recall and inference away from the per-resident tick. Save or query in bounded batches. Before enabling WAL, confirm the final packaged SQLite DLL and its patched WAL version. Use connection-local `foreign_keys=ON`, short readers and SQLite's backup API for active saves. [Foreign keys](https://www.sqlite.org/foreignkeys.html) · [WAL operation](https://sqlite.org/wal.html) · [Backup API](https://www.sqlite.org/backup.html)
- The authorized actor context supplies the listener ID. Use exact current activity and known cause before recall. Join the resident's observations and expiry before returning eligible search rows. Semantic vectors may rerank this bounded candidate set later. They are a derived index and can be rebuilt or omitted. Branch and visibility restrictions also apply to prompt caches. The fixture tests a scoped query. The production caller must enforce which resident the query is allowed to use. [SQLite FTS5](https://www.sqlite.org/fts5.html)
- STT produces one committed transcript for a spoken turn. The world determines who heard it from the source position, time, channel and occlusion. The speech event is shared, with a small observation link per eligible listener. A hearing link is world evidence for a reaction, independent of whether audio playback or an LLM is enabled. Use the AiLive-style prompt compiler to express that moment in the character's voice. Meaningful follow-up actions are typed proposals accepted by the simulation.

## The first cast and scene

The cast has eight authored personas tied to overlapping obligations in one playable neighborhood. The compiled local fixture includes these full cards and one separate player participant.

| Resident | Public role | Tension and what it can change |
| --- | --- | --- |
| Mara Vale | Grocery clerk | Dependability versus being taken for granted. She can decline an unscheduled shift without becoming universally unhelpful. |
| Len Ortega | Freight driver | Reliable delivery versus honest arrival estimates. He can accept a slower detour and refuse an impossible deadline. |
| Rhea Malik | Grocer | Affordable staples versus keeping enough cash for payroll. She can offer substitutes or decline a high-cost emergency shipment. |
| Dani Ross | Construction apprentice | Wants trust and struggles to admit unfamiliar work. An experienced colleague can turn a mistake into a lesson. |
| Idris Cho | Building foreman | Keeps promises but sometimes has to revise a deadline to protect the crew. A missing delivery changes his work assignments. |
| Tessa Barr | Park caretaker | Wants the park to welcome everyone and needs to manage conflicts over shared space. An overheard request can lead to a quiet suggestion later. |
| Noor Reed | Route dispatcher | Balances fairness with the need to fill an inconvenient run. A firm ETA from Len can change which shop gets served first. |
| Jules Pike | Seeking work | Independence versus accepting help. A short commute and a trusted referral can outweigh a higher wage across town. |

In the first saved scene, a road closure delays the grocery truck. Mara is released early and waits at the park for Jules. Len checks the detour. Rhea assesses substitute stock. The player asks aloud about open shifts. Three nearby residents have a scoped hearing record, Noor has none, and Tessa's hearing record expires at the fixture's set cutoff. The database reloads those same reasons. This is scripted test evidence. Live geography and autonomous responses remain work for the game.

## SQLite evidence

The version 1 schema, fixture builder, first cast JSON, and optional Player2 drafting script are under `G:\DEV_ENV\projects\BrickwardCity\backend-prototype`. Two SQLite files reopened successfully on SQLite 3.49.1. This fixture uses the default rollback journal. Both passed all 12 checks, including foreign-key and database integrity, reload of distinct motives, listener scope and expiration, no future-hearing leakage, duplicate command rejection, invalid cause rejection, shift overlap rejection and immutable revision enforcement.

| Fixture | CPU residents | Database bytes | Result |
| --- | --- | --- | --- |
| Riverside first cast | 8 | 217,088 | 12 checks passed |
| Scale fixture | 5,000 | 2,109,440 | 12 checks passed |

The scale fixture uses 4,992 procedural test rows alongside the authored cast, one player participant, and a small shared event journal. It proves storage, readback and schema constraints at that row count. A city running for days, growth with meaningful memories, migration performance, millions of events and NPC quality remain separate gates.

## Player2 integration and ownership

The supplied `4315` endpoint was reachable at `/v1/health` and `/v1/openapi.json`. The supplied `9847` endpoint negotiated the local MCP protocol at `/mcp`. `tools/list` exposed creator and asset tools and `list_games` succeeded. The current enumeration found no Brickward City registration. The local REST endpoint `/v1/chat/completions` exposes `messages`, `max_tokens`, `response_format` and related controls. Its advertised request schema has no chat model selector. The running app's catalog exposed zero-priced speech synthesis and no zero-priced chat model. The optional local drafting script sends one bounded request only with approved metered use. It stores candidates alongside the authored personas and leaves active persona revisions and sim facts unchanged.

AiLive's installed `aic_uix.lua` shows the loopback completions route and a game-specific `player2-game-key` attribution header. This prototype uses only fictional cast data and does not reuse AiLive's identifier. Keep a future Brickward client ID in its own configuration. Use the local REST interface for draft text and MCP for capability and game discovery. The database remains authoritative when Player2 is unavailable. [Player2 reference client](https://github.com/elefant-ai/chatclef/blob/main/src/main/java/adris/altoclef/player2api/Player2APIService.java) · [Player2 NPC API overview](https://blog.player2.game/p/say-hello-to-the-player2-npc-api)

## Next implementation unit

Wire one day of time, hunger and fatigue, shift attendance, pay and grocery purchase through a deterministic writer. Compare the resulting activity and cause records under the same seed before and after closing the road. Add a second fixture with resident turnover and a genuine multi-day economic change. The showcase passes when someone can walk up to a resident, ask why they are there, and get a grounded reason both before and after a schedule disruption and save/reload.

[Notion design](https://app.notion.com/p/4264618ed15b81678918fb56ce5f46d0) · [SQLite schema](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/fixtures/resident-schema-v1.sql) · [Riverside persona data](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/fixtures/riverside-cast.json)
