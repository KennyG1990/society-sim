# Graph Supply Lines, Throughput Bottlenecks & Upkeep Attrition (`supplyVersion: 1`)

The opt-in `supply` module (`supplyVersion: 1`, requires `identity`, owns `["supplyLines", "upkeepBuffers"]`, optional integration with `behavior`) models directed/bidirectional multi-commodity logistics graphs, relay node and edge throughput bottlenecks, congestion and corridor interdiction, priority-ordered steady supply and reserve buffer refill, host-signaled regime reserve multipliers, readiness attrition under shortfall, planner wakeups, and bit-for-bit sparse-vs-dense advance parity without 2D/3D geometry or domain-specific assumptions. When `supply` is omitted, checkpoints omit `supply` completely and save digests remain byte-identical.

## Graph Topology & Affiliation Scoping

- **Nodes (`defineSupplyNode`):** Up to `1,024` typed supply nodes (`kind`: `"source" | "relay" | "depot"`) scoped to an immutable `supplyKind`, with `capacityPerTick` (`0..1000000`; `0` disables a source or leaves a relay/depot uncapped), `enabled`, optional `affiliationId` (`null` means neutral/shared), optional `siteId`, optional `regionId`, and up to `16` normalized `tags`.
- **Edges (`defineSupplyEdge`, `updateSupplyEdge`):** Up to `4,096` edges connecting two distinct same-`supplyKind` nodes with `capacityPerTick`, `cost` (`1..10000`), `open`, `bidirectional`, `congestionBps` (`0..10000`), `interdicted`, and optional `interdictionReason` (permitted only while `interdicted: true`). Effective corridor throughput is `0` when `!open || interdicted`, otherwise `capacityPerTick * (10000 - congestionBps) / 10000` (shared across forward and reverse directions when `bidirectional`).
- **Isolation:** Consumers traverse only enabled nodes whose `affiliationId` is either `null` or equal to the consumer's `affiliationId`. Flows never cross `supplyKind` boundaries or augment in reverse across different affiliations.

## Two-Pass Deterministic Priority Flow Solver

`querySupplyFlow` and each tick inside `advanceSupply` solve each `supplyKind` independently using forward-only repeated Dijkstra (`TotalCost` ascending, `HopCount` ascending, destination `NodeId` / `EdgeId` `Ordinal` tie-break) over active consumers ordered `(Priority DESC, ConsumerId ASC)`:

1. **Pass 1 (Steady Consumption):** Allocates up to each consumer's `effectiveConsumptionPerTick` from accessible enabled `source` nodes through remaining node and edge capacities.
2. **Pass 2 (Reserve Refill):** Using the remaining residual capacity after Pass 1 completes for all consumers, allocates up to `min(refillRatePerTick, max(0, effectiveTargetBuffer - currentBuffer))` for consumers whose Pass-1 steady demand was fully met.

## Reserves, Regime Multipliers & Attrition

- **Local Buffers (`registerSupplyConsumer`, `replenishSupplyBuffer`):** Tracks `currentBuffer`, `targetBuffer` (`<= bufferCapacity`), `refillRatePerTick`, `strainThreshold`, `priority`, `attritionPerShortfallUnit`, `maxReadinessPenalty`, `readinessRecoveryPerTick`, cumulative delivered/shortfall counters, and `readinessPenalty`. Unused settled-inactive consumers (`active: false` at strictly prior ticks) roll over deterministically once `4,096` consumers are reached.
- **Scoped Regime Multipliers (`setSupplyRegime`):** Up to `256` active or time-bounded (`untilTick`) regimes (`scope`: `"global" | "affiliation" | "region" | "site" | "consumer"`, optional `supplyKind`, basis-point multipliers `0..100000` where `10000 = 1.0x`) scale effective consumption, target buffer, and shortfall attrition commutatively via `BigInteger` (`prodNum / 10000^k`). Consumers under seasonal scarcity, emergency mobilization, or stockpile alerts share one bounded mechanism. Ended/expired regimes strictly prior to the clock roll over deterministically at capacity, and `eventLog` (`65,536`) and `recentTransitions` (`1,024`) roll over identically without breaking replay checks inside the retained window.
- **Status Classification & Wakeups (`advanceSupply`):**
  - `"supplied"`: steady demand met and `currentBuffer >= effectiveTargetBuffer` and above any positive `strainThreshold`.
  - `"strained"`: partial flow (`0 < steady < effectiveConsumptionPerTick`), operating off reserves with flow cutoff while buffer remains, or `currentBuffer < effectiveTargetBuffer` / `<= strainThreshold`.
  - `"cutOff"`: active steady demand (`> 0`) receiving `0` steady flow with empty post-step buffer (`currentBuffer == 0` or `shortfall > 0`).
  - `advanceSupply` partitions elapsed ticks at active regime `untilTick` boundaries and steps piecewise-linearly between exact state/regime/threshold/attrition crossings, guaranteeing bit-for-bit parity across 1-tick stepping and sparse multi-hundred-tick jumps. Mutator operations (`defineSupplyNode`, `defineSupplyEdge`, `updateSupplyEdge`, `registerSupplyConsumer`, `setSupplyRegime`, `replenishSupplyBuffer`) also advance the supply clock to `tick` before mutating topology/regimes/buffers so elapsed ticks are never skipped. Transitions (up to the newest `1,024` per advance and `recentTransitions` window) emit `"supply"` `DeltaFeed` entries (`supplyCutOff`, `supplyStrained`, `supplyRestored`) and wake affected actors/sites when `behavior` is enabled.

## Operations

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `defineSupplyNode` | `eventId`, `tick`, `nodeId`, `kind`, `supplyKind`, `capacityPerTick`, optional `affiliationId`, `siteId`, `regionId`, `enabled`, `tags[]` | Creates or updates a typed supply source, relay, or depot node. |
| `defineSupplyEdge` | `eventId`, `tick`, `edgeId`, `fromNodeId`, `toNodeId`, `supplyKind`, `capacityPerTick`, optional `cost`, `open`, `bidirectional`, `congestionBps`, `interdicted`, `interdictionReason`, `tags[]` | Connects two distinct same-`supplyKind` nodes with a throughput-bounded corridor. |
| `updateSupplyEdge` | `eventId`, `tick`, `edgeId`, optional `open`, `capacityPerTick`, `cost`, `congestionBps`, `interdicted`, `interdictionReason`, `clearInterdictionReason` | Updates corridor openness, capacity, cost, congestion, or interdiction state. |
| `registerSupplyConsumer` | `eventId`, `tick`, `consumerId`, `nodeId`, `supplyKind`, `baseConsumptionPerTick`, `bufferCapacity`, optional buffer/refill/threshold/priority/attrition/actor/group/affiliation/site/`active` | Registers or updates a consumer attached to a matching-`supplyKind` node. |
| `setSupplyRegime` | `eventId`, `tick`, `regimeId`, `scope`, optional `scopeId`, `supplyKind`, `consumptionMultiplierBps`, `targetBufferMultiplierBps`, `attritionMultiplierBps`, `untilTick`, `active`, `reason` | Declares, updates, or deactivates a scoped regime multiplier (including timed deadlines). |
| `replenishSupplyBuffer` | `eventId`, `tick`, `consumerId`, `delta`, optional `source`, `reason` | Directly credits local reserve units up to `bufferCapacity`. |
| `advanceSupply` | `eventId`, `tick` | Advances supply simulation deterministically to `tick`, emitting transitions and wakeups. |
| `querySupplyFlow` | optional `supplyKind`, `affiliationId`, `consumerId`, `nodeId`, `edgeId` | Read-only live flow allocation, bottleneck diagnostics, and projected consumer status. |
| `supplyStatus` | optional `nodeId`, `edgeId`, `consumerId`, `supplyKind`, `affiliationId`, `siteId`, `status`, `includeInactive`, `includeHistory` | Inspects nodes, edges, consumers (with effective regime values), regimes, and transitions. |
