# Sustained activities and confirmed occupancy (`sustainedActivityVersion` 1)

With `behavior` `sustainedActivityVersion` 1, an adapter can model open-ended or bounded ongoing activities where the actor decides when to start, continue, or request early release from observed elapsed time while the host retains physical authority over entry, occupancy, and exit.

## Operations

- `defineSustainedActivity`: register an immutable versioned `SustainedActivityRule` (`activityId`, `version`, `siteId`, optional `targetId`, `intervalTicks`, `minDuration`, `maxDuration`, `effectsPerInterval`, optional `windowStart`, `windowEnd`, `period`, `checkInterval`, `stopThreshold`, `safeInterruptInterval`, `requiredTag`, `family`, `importance`, `safeToInterruptBeforeMin`).
- `reportSustainedActivity`: report host-confirmed physical state transitions with `world`, `eventId`, `actorId`, `occurrenceId`, `activityId`, `phase` (`entered`, `entryDenied`, `occupied`, `releaseBlocked`, `released`), `tick`, `elapsed`, `safeInterrupt`, and optional `reason` (plus `sessionId` and `revision` in `mixed` worlds). Returns a `SustainedActivityDecision` with `state`, `decision` (`start`, `continue`, `endEarly`, `denied`, `ended`), `reason`, `nextCheckTick`, `pendingReleaseReason`, `custody`, and `resume`.
- `sustainedActivityStatus`: inspect declared rules, active occurrences, and optional completed history (`actorId`, `activityId`, `occurrenceId`, `includeHistory`).

## Rules and guarantees

- **Physical entry and exit:** Planning never teleports an actor into occupancy or grants recovery without host confirmation (`entered` / `occupied`). A refused entry (`entryDenied`) grants zero recovery. While `releaseBlocked` holds (`releasing`), incompatible actions stay blocked until `released` is confirmed.
- **Being turned away:** whoever gets `entryDenied` remembers it and expects less of that activity, by the same [formula](autonomy-rules.md#plans-and-experience) as for an action that failed: `2 × (wins + 1) / (wins + losses + 2)`, but never more than 1. Getting in (`entered`) counts as a win, from the first refusal on. After three refusals and no success, the activity doesn't keep them from [looking for something else](persistent-world-resilience.md) until the last refusal is `retention` ticks old. In between they still try it if nothing else is worth more. A new version of the activity starts afresh. If the game calls them away before they got in, that doesn't count. `autonomyStatus.actor.stays` shows the last 32 of these records, and they're in the save. Whoever has never been turned away has none. An engine without it can't open such a save.
- **No free recovery:** Confirmed interval credit never exceeds elapsed host clock ticks since `startedAt` or the permitted window end; paused clocks and missing or inaccessible locations never credit intervals. Replay of the same `eventId` returns `applied: false` with zero duplicate effects.
- **Sparse vs. frequent parity:** Stepping intervals deterministically at `startedAt + k * intervalTicks` produces identical need levels whether occupancy is reported at every check or after a larger host clock advance. External `reportNeedDelta` updates are evaluated chronologically at the report tick.
- **Preserved custody:** Active commitments, unfinished work orders, paused progress tokens, and borrowed assets remain intact across occupancy, release requests, and save/reload cycles, surfacing in `custody` and `resume`.

Run `tests/check_sustained_activities.py` with a starter ZIP for creature resting and autonomous vehicle charging examples, paused-clock/access/custody disproofs, sparse-vs-frequent parity, and `br2` checkpoint reloads.
