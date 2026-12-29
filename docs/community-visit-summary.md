# Community Visit Summaries (`communityVisitSummary: 1`)

Opt-in, read-only return-visit change feed (`communityVisitSummary`) layered on the `chronicle` module (`communityVisitSummaryVersion: 1`) alongside [`community-chronicle.md`](community-chronicle.md). Every call is scoped strictly by `(world, communityId, audience, viewerId?, asOfTick?, minSalience?)` and never mutates simulation state.

## Capabilities, Probe & Host Persistence Responsibility

- **Capability probe:** `SocietySim.Cli modules` -> `capabilities.communityVisitSummary` (`{ "module": "chronicle", "version": 1 }`), or require `{ "communityVisitSummary": 1 }` in `HostManifest.requiresCapabilities`.
- **Host cursor ownership:** The host is responsible for saving `nextCursor` **only** after successfully displaying the visit summary, physical observations, local calendar, and UI. Uncommitted displays should discard `nextCursor` so the next visit replays cleanly from the previously committed cursor.
- **Older-save / `ResidentClock` upgrades:** Hosts without `"chronicle"` enabled receive `"Module 'chronicle' is disabled."` from `communityVisitSummary`. Live upgrade via `configure` enabling `"chronicle"` opens seamlessly without modifying prior sections.

## Operations & Attested Outcome Kinds

| Operation | Role | Key Fields |
| --- | --- | --- |
| `communityVisitSummary` | Read-only incremental summary since `cursor` | `world`, `communityId`, `audience`, `viewerId?`, `asOfTick?`, `limit` (`1..128`), `cursor?`, `minSalience?` |
| `recordCommunityFact` (`workOutcome`) | Host-attested actual work outcome (never `"plan"` / `"intent"` / `"planned"`) | `eventId`, `tick`, `communityId`, `outcome`, optional `actorId`, `targetId`, `occupation`, `summary`, `salience`, `visibility`, `witnesses[]`, `evidenceIds[]` |
| `recordCommunityFact` (`defenseOutcome`) | Host-attested defense/security outcome | `eventId`, `tick`, `communityId`, `outcome`, optional `actorId`, `relatedActorId`, `targetId`, `summary`, `salience`, `visibility`, `witnesses[]`, `evidenceIds[]` |

`communityVisitSummary` aggregates deduplicated, access-scoped records across `community` facts, `chronicle` entries, `lifecycle` events (`birth`, `arrive`, `migrate`, `death`, `stage`, `assignGuardian`, `handoffCare`), `household` events (`HouseholdDeltas`), and retained `diplomacy` encounters matching `siteId == communityId` (`DefenseOutcomes`).

## Summary Fields, Gaps & Population Reconciliation

- **`unchanged`:** `true` on an incremental anchor visit when `!historyGap`, `items` is empty, `retractedEventIds` is empty, no household/occupation deltas occurred, and `populationNet` recorded zero transition flows (`seeds`, `births`, `arrivals`, `deaths`, and `departures` are all `0`).
- **Categories & deltas (`minSalience`):** `summary` reports mutually exclusive item category counts (`significantEventsCount`, `movesCount`, `birthsCount`, `deathsCount`, `partnershipChangesCount`, `adoptionChangesCount`, `guardianChangesCount`, `workOutcomesCount`, `buildingOutcomesCount`, `defenseOutcomesCount`), structured `householdDeltas[]` (`householdDeltasCount`), structured `occupationDeltas[]` (`occupationDeltasCount`, leaving `previousOccupation` as `null` when prior role is unknown — never guessed), and `retractedEventIds[]` for pre-anchor visible items retracted in the visit window. Passing `minSalience` filters `items`, category counts, `householdDeltas` (household events have salience `40`), and `occupationDeltas` (while prior occupation state continues tracking non-revoked earlier changes and `populationNet` reconciles all visible population flows).
- **`populationNet`:** Reports `baselineTick`, `asOfTick`, `baselinePopulation`, `seeds`, `births`, `arrivals`, `deaths`, `departures`, `closingPopulation`, `netDelta`, and `reconciled` (`baselinePopulation + seeds + births + arrivals - deaths - departures == closingPopulation`).
- **Tied ticks & paging:** Continuation across tied ticks is governed by per-stream commit watermarks and anchor-tick encounter fingerprints rather than alphabetical `EventId` comparisons, so same-tick additions with smaller `EventId` values are never skipped, never duplicated, and never falsely trigger `rewound_or_diverged`. When `hasMore: true`, pass matching `asOfTick` alongside `nextCursor` on subsequent pages before storing the finalized cursor returned when `hasMore: false`.
- **History gaps (`historyGap: true`, no guessed events):**
  - `permission_changed`: Viewer access was explicitly revoked (`setAccess` `authorized: false`) or an implicit member departed (lifecycle migration/relocation/leave) and later regained access (re-grant or return) after the anchor cursor; items during the unauthorized/away window are excluded. (Viewers without current access receive `authorized: false, deniedReason: "unauthorized_viewer"`, empty items, and `nextCursor: null`.)
  - `truncated_retention`: Narrative facts or diplomacy encounters since the cursor was issued (including compaction that advances folded retention counters before or across the cursor) were compacted (`CompactionPolicy.RetainCommunityFacts` in `1..100000` on `br2` or encounter eviction). `retainedFromTick` reports the highest compacted tick boundary (`FoldedThroughTick`). Structural identity, membership, family, memorial, and access records remain uncompacted.
  - `rewound_or_diverged`: Rewound to an earlier tick (`asOfTick < anchorTick`), missing/shrunk stream watermarks, or same/later tick branch replay whose pre-cursor fingerprint diverged from the saved cursor (including backdating a new fact before a cursor's `anchorTick` in a community whose earlier reads existed). `rewoundFromTick` records the old anchor tick and re-anchors cleanly over available state.
- **Consumer fixture:** Verified live CLI transcript covering `communityVisitSummary: 1`, unchanged reads, tied ticks, all summary categories, paging, two-reader isolation, revocation denial, and rewind in `docs/fixtures/community-visit-summary-v1.json`.
