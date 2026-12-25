# Spatial Regions, Contested Control & Territorial Influence

The opt-in `regions` module (`regionsVersion: 1`, requires `identity`, owns `["spatialRegions", "territorialControl"]`, optional integration with `behavior`) models coarse spatial regions, weighted inter-region graphs, host-attested affiliation presence, deterministic influence/spillover/hysteresis dynamics, regional zone gating, and planner wakeups without 2D/3D geometry or domain-specific assumptions. When `regions` is omitted, checkpoints omit the `regions` section completely and save digests remain byte-identical.

## Region Graph & Dynamic Blockades

- **Regions (`defineRegion`, `bindRegionSite`, `setRegionPolicy`):** Define up to `512` weighted regions (`Weight` `1..10000`), bounded thresholds (`1 <= ContestThreshold <= HoldThreshold <= CaptureThreshold <= MaxInfluence <= 1000000`), `DecayPerTick`, `SpilloverBps` (`0..20000`), gating flags (`GateOperations`, `GateFacilities`, `GateTransit`, `AllowNeutralAccess`, `AllowContestedAccess`, `AllowedAffiliations`), optional `SiteIds` (globally unique across regions, up to `128` per region), and optional `InitialControllerId` / `InitialInfluence`.
- **Edges & Routes (`defineRegionEdge`, `updateRegionEdge`, `regionRoute`):** Define up to `2,048` directed or bidirectional weighted edges (`Cost` `1..10000`, `Open`, optional per-edge `SpilloverBps`, optional `BlockadeReason`). `regionRoute` runs deterministic Dijkstra over open edges, optionally enforcing `GateTransit` policies (`respectGating: true`) and diagnosing `"deniedTransit"`, `"blockaded"`, or `"disconnected"`.

## Deterministic Influence, Spillover & Hysteresis State Machine

- **Presence & Clock (`reportRegionPresence`, `advanceRegions`):** Records host-attested affiliation presence (`0..1000000`) and advances the region simulation monotonically up to `MaxTick` (`1e12`).
- **Full history:** `regions` keeps `65536` events. After that, a new event drops the oldest event from an earlier tick, so the clock never stops; it is refused (`Regions event capacity reached.`) only when a single tick fills the whole history. Repeating a dropped event is refused because its tick has passed.
- **Spillover & Net Delta:** Open outgoing edges from a `controlled` region project `Weight * (edge.SpilloverBps ?? region.SpilloverBps) / 10000` pressure onto neighboring regions for the controlling affiliation. For each affiliation `a` in a region with effective pressure `P(a) = presence(a) + incomingSpillover(a)` and strongest rival pressure `R(a) = max_{b != a} P(b)`:
  - if `R(a) > P(a)`: `delta(a) = -(R(a) - P(a)) - (P(a) == 0 ? DecayPerTick : 0)`
  - else if `P(a) > 0`: `delta(a) = P(a) - (R(a) / 2)`
  - else: `delta(a) = -DecayPerTick`
- **Hysteresis Transitions:**
  - `neutral -> controlled`: exactly one affiliation `>= ContestThreshold` and `>= CaptureThreshold`
  - `any -> contested`: two or more affiliations `>= ContestThreshold`
  - `controlled -> controlled` in `[HoldThreshold, CaptureThreshold)`: holds controller until dropping below `HoldThreshold` (`neutral`) or a challenger reaches `ContestThreshold` (`contested`)
  - `contested -> contested` in `[HoldThreshold, CaptureThreshold)`: holds contested until one affiliation reaches `CaptureThreshold` (`controlled`) or all fall below `HoldThreshold` (`neutral`)
- **Sparse-vs-Dense Invariance:** `AdvanceRegions` uses exact event-jumping (plus cycle-skipping for unbounded periodic oscillations) so sparse multi-tick jumps produce bit-for-bit identical influences, states, controllers, `TransitionSequence`, `LastStateChangeTick`, `RecentTransitions` (`<= 1024`), and checkpoints as tick-by-tick calls.

## Zone Gating, Wakeups & Checkpoint Integrity

- **Retired places:** unbind a place when you retire it. As long as it belongs to a region that's closed to somebody, each of their looks at a place it could be reached from keeps it as hidden, in worlds with [ladders](group-goals.md). Over the years that makes saves bigger. Once it's unbound, whoever remembers a way to it from such a place sees that it's gone the next time they look there. So wait with that for as long as they shouldn't know.
- **Optional Behavior Integration (`GateOperations`, `GateFacilities`, `GateTransit`):** When `behavior` is enabled, bound sites enforce regional gating on autonomous operations/discretionary acts, procedure facility access/settlement/sustained activities, and movement across blockaded inter-region edges or transit-gated destinations. Ownership flips, policy changes, site binds/unbinds, edge unblocks, and actor affiliation changes (`bindActor`) wake affected sleeping planners immediately.
- **Deltas & Replays:** Emits `regions` category deltas (`defineRegion`, `regionControlled`, `regionContested`, `regionNeutralized`, etc.) on opt-in `DeltaFeed` and supports `ForkSession` / `Configure` parking and exact `SHA-256` + hysteresis consistency validation in `RegionsBook.Restore`.

## Operations

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `defineRegion` | `eventId`, `tick`, `regionId`, optional `weight`, `maxInfluence`, `captureThreshold`, `holdThreshold`, `contestThreshold`, `decayPerTick`, `spilloverBps`, `gateOperations`, `gateFacilities`, `gateTransit`, `allowNeutralAccess`, `allowContestedAccess`, `allowedAffiliations[]`, `siteIds[]`, `initialControllerId`, `initialInfluence`, `tags[]` | Creates a region node with influence thresholds, gating policy, and optional bound sites. |
| `defineRegionEdge` | `eventId`, `tick`, `edgeId`, `fromRegionId`, `toRegionId`, optional `cost`, `open`, `bidirectional`, `spilloverBps`, `blockadeReason`, `tags[]` | Connects two distinct regions with a weighted directed or bidirectional edge. |
| `updateRegionEdge` | `eventId`, `tick`, `edgeId`, optional `open`, `cost`, `spilloverBps`, `clearSpilloverOverride`, `blockadeReason`, `clearBlockadeReason` | Updates passability, blockade status, traversal cost, or spillover override. |
| `setRegionPolicy` | `eventId`, `tick`, `regionId`, optional weight/threshold/decay/spillover/gating fields, `allowedAffiliations[]`, `clearAllowedAffiliations` | Updates region influence rules or zoning policy and re-evaluates control state atomically. |
| `bindRegionSite` | `eventId`, `tick`, `regionId`, `siteId`, `action` (`bind` \| `unbind`) | Binds a habitat site to or unbinds it from a region. |
| `reportRegionPresence` | `eventId`, `tick`, `regionId`, `affiliationId`, `weight`, optional `source`, `reason` | Sets an affiliation's host-attested presence weight in a region (at `tick`). |
| `advanceRegions` | `eventId`, `tick` | Advances region influence and spillover to `tick` and returns triggered transitions. |
| `evaluateRegionAccess` | `actionKind` (`operation` \| `facility` \| `transit`), `actorId` or `affiliationId`, `regionId` and/or `siteId` | Read-only check returning whether the subject has regional access and why. |
| `regionRoute` | `fromRegionId`, `toRegionId`, optional `actorId` or `affiliationId`, `respectGating` | Read-only shortest open path across the region graph with optional transit gating. |
| `regionStatus` | optional `regionId`, `siteId`, `affiliationId`, `state`, `includeHistory` | Inspects regions, presence, influences, incoming spillover, edges, and transitions. |
