# Concurrent Facility Queues & Prerequisite Capability Trees

The opt-in `queues` module (`queuesVersion: 1`, requires `identity`, owns `["facilityQueues", "capabilityTrees"]`, optional integration with `behavior` and `deltaFeed`) models discrete concurrent work queues, conserved resource escrows, variable multiplicative work rates, and acyclic prerequisite capability graphs. When `queues` is omitted, checkpoints omit the `queues` section completely and behavior/checkpoint outputs remain byte-identical.

## Capabilities & Prerequisite DAGs

- **Capabilities (`defineCapability`, `<= 512`):** Each capability has optional `prerequisites` (`<= 16` known sorted IDs), `category`, `active` flag, and sorted `tags` (`<= 16`). Cycles (self-loops or multi-hop prerequisite paths) are rejected on mutation and checkpoint restore.
- **Scoped Grants (`setCapabilityGrant`, `<= 4,096`):** Grants bind a `capabilityId` with `granted` (`true` | `false`) and optional exclusive expiry tick (`untilTick`, active strictly while `atTick < untilTick`) to one scope: `global`, `affiliation`, `actor` (verified known in `identity`), `site`, or `facility`.
- **Unlock Evaluation (`evaluateCapabilities`):** A capability `c` is unlocked for `(affiliationId, actorId, siteId, facilityId)` at `atTick` iff `c.Active` is true, at least one active grant matches that capability and scope at `atTick`, and every prerequisite in `c.Prerequisites` is recursively unlocked under the same scope. Recipe completion can automatically emit a deterministic `capabilityGranted` record (`unlock/{itemId}/{capabilityId}`) that unblocks waiting items at that exact tick.
- **Affiliation Isolation:** `evaluateCapabilities`, `defineFacility`, `enqueueFacilityItem`, and `queueStatus` enforce affiliation POV boundaries: cross-affiliation facility, actor, or site capability probes return empty results, conflicting facility/actor affiliations are rejected, and `"actor"`/`"site"`/`"facility"` grants, modifiers, facilities, and items are filtered to the queried affiliation.

## Facilities, Variable Rates & Conserved Escrow

- **Facilities (`defineFacility`, `<= 1,024`):** Identified by `facilityId` and immutable `facilityKind`, configured with `concurrencySlots` (`1..64`), `maxQueueDepth` (`1..256`), `baseRateBps` (`0..100,000`, where `10,000` = `1.0x`), `enabled`, `paused`, `requiredCapabilities`, and optional `affiliationId`, `siteId`, `regionId`, and `actorId`.
- **Rate Multipliers (`setFacilityRate`, `<= 256`):** Scope `global | affiliation | region | site | facility`, optional `facilityKind` filter, `rateMultiplierBps` (`0..100,000`), `active`, and optional `untilTick` (active while `atTick < untilTick`). Effective rate is `0` when `!enabled || paused || baseRateBps <= 0`, otherwise exact rational scaling clamped to `0..10,000,000` bps (`clamp(floor(baseRateBps * product(m.rateMultiplierBps) / 10_000^k), 0, 10_000_000)`).
- **Recipes (`defineQueueRecipe`, `<= 1,024`):** Bound to a `facilityKind` with `workRequired` (`1..1,000,000,000`), `requiredCapabilities`, optional `grantsCapabilityId`/`grantsScope`, `escrowCosts` (`<= 16` distinct resources), `cancelRefundBps` (`0..10,000`), `outputKind`, and `outputQuantity`. Enqueued items snapshot `workRequiredBps = workRequired * quantity * 10_000L`, so subsequent recipe edits do not corrupt in-flight or saved items.
- **Scheduling & In-Flight Custody (`enqueueFacilityItem`, `manageQueueItem`, `<= 8,192` items):**
  - Enqueuing requires an enabled facility, active matching-kind recipe, compatible affiliation, open depth below `maxQueueDepth`, and (by default) unlocked facility + recipe capabilities. Post-advance validation failures roll back clock and state atomically.
  - Items dispatch deterministically by descending `priority`, ascending `enqueuedTick`, ascending ordinal `itemId` up to `concurrencySlots`.
  - Revoking a capability or disabling/pausing a prerequisite suspends non-started `queued` items (`itemSuspended`, `missingCapability`) and automatically resumes them when restored (`itemResumed`, `capabilityRestored`), while **already-`running` items preserve in-flight custody** and finish unless effective rate is reduced to `0`.
  - Every settled (`completed` or `cancelled`) escrow row strictly maintains `escrowed == consumed + refunded + forfeited`: `completed` items set `consumed = escrowed`; `cancelled` items apply `refundBps = refundBpsOverride ?? rec.CancelRefundBps` with `refunded = floor(escrowed * refundBps / 10_000)` and `forfeited = escrowed - refunded`. Non-terminal items hold `escrowed` in pending custody with `consumed == refunded == forfeited == 0`.

## Sparse-vs-Dense Parity, Rollover & Integration

- **Piecewise-Linear Advancement (`advanceQueues`):** Advances monotonically across modifier/grant `untilTick` deadlines and exact remaining completion ticks, yielding bit-for-bit identical item progress, transitions, and checkpoint digests whether stepped 1 tick at a time or jumped across long spans.
- **Bounded Checkpoints:** Event log retains `65,536` events (`foldedEvents++` for oldest strictly-prior events), grants retain `4,096` (`foldedGrants++`), modifiers retain `256` (`foldedModifiers++`), items retain `8,192` (`foldedItems++`), recent transition buffer retains `1,024`, and cached `advanceQueues` transition arrays are pruned oldest-first above `4,096` total entries (`transitionsPruned: true`).
- **Deltas & Planner Wakeups:** Emits `"queues"` entries to `DeltaFeed` for every queue/capability transition. When `behavior` is enabled, `WakeForQueues` wakes planners on transitions and when operational rates, facility parameters, active recipes, or relevant capability unlock states change — without waking on no-op or unrelated edits.

## Operations

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `defineCapability` | `eventId`, `tick`, `capabilityId`, optional `prerequisites[]`, `category`, `active`, `tags[]` | Defines or updates an acyclic capability node in the DAG. |
| `setCapabilityGrant` | `eventId`, `tick`, `grantId`, `scope`, `scopeId`, `capabilityId`, `granted`, optional `untilTick`, `reason` | Grants or revokes a scoped capability with optional expiration. |
| `defineFacility` | `eventId`, `tick`, `facilityId`, `facilityKind`, `concurrencySlots`, `maxQueueDepth`, `baseRateBps`, `enabled`, `paused`, optional `requiredCapabilities[]`, `affiliationId`, `siteId`, `regionId`, `actorId`, `tags[]` | Creates or updates a facility queue and its operational parameters. |
| `setFacilityRate` | `eventId`, `tick`, `modifierId`, `scope`, optional `scopeId`, `facilityKind`, `rateMultiplierBps`, `untilTick`, `active`, `reason` | Sets a multiplicative rate modifier over a facility scope. |
| `defineQueueRecipe` | `eventId`, `tick`, `recipeId`, `facilityKind`, `workRequired`, optional `requiredCapabilities[]`, `grantsCapabilityId`, `grantsScope`, `escrowCosts[]`, `cancelRefundBps`, `outputKind`, `outputQuantity`, `active`, `tags[]` | Defines or updates a queueable work recipe for a `facilityKind`. |
| `enqueueFacilityItem` | `eventId`, `tick`, `itemId`, `facilityId`, `recipeId`, `quantity`, `priority`, optional `ownerActorId`, `affiliationId`, `escrowOverride[]`, `requireCapabilitiesOnEnqueue`, `tags[]` | Enqueues work with snapshotted requirement and conserved escrow. |
| `manageQueueItem` | `eventId`, `tick`, `itemId`, `action` (`pause` \| `resume` \| `cancel` \| `reprioritize`), optional `priority`, `refundBpsOverride`, `reason` | Pauses, resumes, cancels (settling escrow), or reprioritizes an item. |
| `advanceQueues` | `eventId`, `tick` | Advances all running queues deterministically to `tick` and returns transitions. |
| `evaluateCapabilities` | optional `affiliationId`, `actorId`, `siteId`, `facilityId`, `capabilityId` | Evaluates unlocked capabilities and missing prerequisites for a POV scope. |
| `queueStatus` | optional `facilityId`, `facilityKind`, `itemId`, `recipeId`, `status`, `affiliationId`, `siteId`, `actorId`, `includeInactive`, `includeTerminal`, `includeHistory` | Inspects capabilities, grants, facilities, modifiers, recipes, items, and history. |
