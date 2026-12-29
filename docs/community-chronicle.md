# Community Chronicle Views (`communityChronicle: 1`)

Opt-in, read-only community projections (`communityHistory`, `communityFamilies`, `communityCensus`, and `communityMemorials`) layered on the `chronicle` module (`communityChronicleVersion: 1`). Every query is scoped by `(world, communityId, audience, viewerId?, asOfTick?)` and never mutates state.

## Capabilities, Probe & Opt-In Dependencies

- Probe `SocietySim.Cli modules` -> `capabilities.communityChronicle` (`{ "module": "chronicle", "version": 1 }`), or require `{ "communityChronicle": 1 }` in `HostManifest.requiresCapabilities`.
- **Optional integrations:** `chronicle` has zero required module dependencies. When `identity`, `memory`, `social`, `lifecycle`, or `households` are also enabled, Community Chronicle incorporates bound display names, witness/hearsay evidence, lifecycle transitions/deaths/care links, and household history events automatically.
- **Zero-overhead guarantee:** When `recordCommunityFact` is never called, `chronicle.community` is omitted from saved checkpoints (`null`).

## Older-Save & `ResidentClock` Upgrade Path

Hosts running older saves without `chronicle` (for example paired `ResidentClock` manifests enabling `["identity", "behavior", "memory"]`) handle upgrade and probing in three steps:

1. **Capability-off behavior:** Before `chronicle` is enabled, `recordCommunityFact` and the four `community*` read operations reject cleanly with `"Module 'chronicle' is disabled."` while legacy checkpoints continue loading untouched.
2. **Live upgrade (`configure`):** Call `configure` on the open session with `"chronicle"` added to `enable` (or reconnect with `requiresCapabilities: { "communityChronicle": 1 }`), then optionally record initial community baseline facts (`joinCommunity` with `outcome: "seed"`) and any compact host-attested native death receipts (`death` with explicit evidence IDs, never private memories or inferred causes).
3. **Checkpoint pin:** Once saved with community facts, reopening requires an engine supporting `communityChronicle: 1`.

## Operations

| Operation | Role | Key Fields |
| --- | --- | --- |
| `recordCommunityFact` | Commit host-attested fact (`applied: true/false`) | `eventId`, `tick`, `communityId`, `kind`, optional `actorId`, `relatedActorId`, `targetId`, `occupation`, `stage`, `summary`, `salience` (`1..100`), `visibility` (`"public"` \| `"witnessed"`), `witnesses[]`, `evidenceIds[]`, `retractsEventId`, `authorized`, `relationKind`, `outcome` |
| `communityHistory` | Chronological feed (`(tick, eventId, source)`) | `world`, `communityId`, `audience`, `viewerId?`, `asOfTick?`, `sinceTick?`, `kind?`, `actorId?`, `minSalience?`, `limit` (`1..128`), `cursor?` |
| `communityFamilies` | Explicit non-inferred family & guardian graph | `world`, `communityId`, `audience`, `viewerId?`, `asOfTick?`, `actorId?`, `limit` (`1..128`), `cursor?` |
| `communityCensus` | Reconciled flows + active stage/occupation counts | `world`, `communityId`, `audience`, `viewerId?`, `periodStart?`, `asOfTick?` |
| `communityMemorials` | Confirmed deaths only + public accomplishments & relatives | `world`, `communityId`, `audience`, `viewerId?`, `asOfTick?`, `actorId?`, `limit` (`1..128`), `cursor?` |

### Supported `recordCommunityFact` Kinds

- `setAccess`: Sets viewer access (`actorId`, `authorized: true/false`). Viewer IDs do not need to be bound actors. Revoking access immediately blocks subsequent reads at all `asOfTick` values and invalidates reuse of old cursors.
- `joinCommunity`: Enters an actor (`outcome: "seed" | "birth" | "arrival"`, optional `stage`, `occupation`).
- `leaveCommunity`: Records departure (`outcome: "departure" | "move" | "dismissal"`). Never creates a memorial.
- `death`: Records a confirmed death (`outcome: "confirmed"`), capturing last stage and occupation.
- `setStage` / `setOccupation`: Updates life stage (`stage`) or attested role (`occupation`) for living, non-departed actors (rejects deceased, departed, or lifecycle-migrated actors; when `lifecycle` tracks an actor as migrated or moved out of the community, return them via `lifecycle` before recording new community entries, updates, or deaths).
- `constructionComplete`: Records a finished structure (`targetId`, `outcome: "completed"` only; `"plan"` or incomplete outcomes are rejected).
- `accomplishment` / `event`: Records a host-attested milestone or community event.
- `parent`: Explicit parentage (`actorId` child, `relatedActorId` parent, `relationKind: "biological" | "adoptive"`), checked acyclic and unique per active parent link. Never inferred from shared households or matching display names.
- `partner`: Explicit partnership (`outcome: "begin" | "end"`), preserved across dissolution and death with `endedTick` and `active`.
- `guardian`: Explicit care link (`actorId` dependent, `relatedActorId` guardian, `outcome: "assign" | "end"`), automatically closing previous active guardians on reassignment to preserve former carers.
- `retract`: Retracts an earlier mutable community fact (`retractsEventId`) from `retract.Tick` onward (`joinCommunity`, `leaveCommunity`, `death`, `setAccess`, and `retract` cannot be retracted).

## Visibility, Census & Cursor Guarantees

- **World & community isolation:** Mismatched `world` raises an error; facts from one `communityId` never appear in another even when actor display names collide.
- **No visibility broadening:** Under `"public"`, only `"public"` facts appear; `"witnessed"` facts never leak actor existence, census counts, or family links to `"public"` or unauthorized viewers. Under `"authorized"`, active members or granted chroniclers may inspect historical `asOfTick` snapshots, while revoking access or departing immediately blocks subsequent reads (including backdated `asOfTick` and reused cursors). `"witnessed"` facts require the viewer in `witnesses` or holding valid evidence in `memory` / `social`, and private memories never surface.
- **Unknowns stay unknown:** Actors with no recorded parents report `hasUnknownParents: true`. Census groups missing stage or occupation under `"unknown"` while maintaining `opening + births + arrivals - deaths - departures == closing` (`reconciled: true`).
- **Consumer fixture:** The repository includes a verified CLI request/response transcript in `docs/fixtures/community-chronicle-v1.json` covering all four views and paging.
- **Return visit summaries:** For incremental cursor-scoped visit summaries since a saved read cursor (`communityVisitSummary: 1`), see [`community-visit-summary.md`](community-visit-summary.md).
