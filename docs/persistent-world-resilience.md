# Persistent-World Resilience (`#284`, `#285`, `#287`, `#288`)

Persistent-world simulations that keep habitats, actors, sustained activities, and renewable targets alive across thousands of ticks without resets can opt into four complementary engine capabilities on `behavior` (`autonomyVersion: 2`).

All additions are **100% opt-in**. Omitting `RetainSustainedEvents`, `PreemptExecution`, `Supply` regeneration parameters, and `SetTargetReplenishment` preserves exact checkpoint bytes and replay digests.

---

## 1. Multi-Hop Exploration Across Retention Expiry (`#284`)

When remote sightings expire (`tick - sighting.Tick >= Habitat.Retention`), an actor can lose sight of the site satisfying an urgent below-threshold need (e.g., an essential replenish source) while still having a positive-utility local maintenance action or sustained activity for another less urgent need.

The planner (`AutonomyPlanning`) resolves this automatically without host polling:
1. If an unknown or retention-expired exit is safely explorable from `known`, the planner checks all below-threshold (or active `WatchBelow`) needs that currently lack any viable known relief (`Options`, active pair-enablement `plan`, or viable known `SustainedActivityRule`) yet have at least one defined non-discretionary relief candidate in `behavior`. An action at a target isn't viable relief once their [record](autonomy-rules.md#plans-and-experience) of it shows three tries or more and no success, and the last one failed less than `retention` ticks ago. Neither is a long activity where they've been [turned away](sustained-activities.md) so often that they'd give it less than even odds, and not long ago. If the plan takes two actions, the second one is only viable where what the first one gives them would still be enough by the time they get there. They still weigh it by what they expect of it, so they keep trying while that's worth more than looking around. After `retention` ticks it counts again: when they come by, or when there's nothing new to see, they give it another try. A test that narrows down how a resource is worked counts as a try, but not as a failure. A `transient` refusal counts as neither.
2. It scores the highest-urgency uncovered need (`Weight * missing^2 - distance`), leaves time for [a commitment that is worth more](commitments.md#being-on-time), and allows frontier exploration to outrank lower-scoring need maintenance or sustained activities (once what those help with is at 0, [the way counts as well](autonomy-rules.md), and how often they've looked in vain) while preserving held work orders (while a need is at 0, [only the ones they can go on with](commitments.md#while-an-order-is-stuck)), borrowed asset obligations, ongoing deliberation studies, active shelter-seeking against severe hazards, and active commitments or agreement rights.
3. When `Habitat.AttributeCauses` is `true`, exploration driven by an uncovered need emits primary step attribution `("explore", targetSite)` with a contributing cause `("need", needId)`.

---

## 2. Sustained Event Log Compaction (`sustainedEventCompaction: 1`, `#285`)

Persistent worlds running `sustainedActivity: 1` accumulate `usedSustainedEvents` deduplication records up to `MaxSustainedEvents` (`32,768`). Under `checkpointEncoding: "br2"`, configure `CompactionPolicy.RetainSustainedEvents` (`0..32768`):

```csharp
var manifest = new HostManifest(1, "persistent-world", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
{
    CheckpointEncoding = "br2",
    Compaction = new CompactionPolicy(RetainObservations: 64, RetainTransfers: 64, RetainUses: 64)
    {
        RetainSustainedEvents = 128
    }
};
```

- **Runtime Pruning:** Once `min(32768, max(2 × retain, retain + 256))` events belong to occurrences that are over, `ReportSustainedActivity` evicts the oldest of them beyond `RetainSustainedEvents` by `(Tick ascending, EventId ordinal ascending)`. The events of occurrences that are still going on stay.
- **At 32,768 events:** the settled ones beyond `RetainSustainedEvents` go. If there are none, the oldest `occupied` events that a later report of the same occurrence has overtaken go too, until 24,576 are left. A repeat of one that is gone is refused instead of answered with `applied: false`. The `entered` event and the latest report of everyone who is still at it always stay.
- **Pure `br2` Save Compaction:** `BeginSave()` / `Save()` filter settled sustained events down to `RetainSustainedEvents` in the serialized snapshot without mutating live in-memory replay state.

---

## 3. Atomic Mixed-Mode Execution Preemption (`executionPreemption: 1`, `#287`)

In `mixed` execution worlds, external hosts sometimes must take immediate control of an actor (or hand control back to `sim`) cleanly in one atomic call without losing interval credit, leaking stock reservations, or racing between active sustained occupancy and due host steps.

Call `PreemptExecution` (CLI: `preemptExecution`):

```csharp
var res = session.PreemptExecution(new ExecutionPreemption(
    SessionId: sessionId,
    EventId: "preempt-1",
    ActorId: "worker-1",
    Executor: "host",
    Revision: 1,
    Tick: currentTick,
    Reason: "externalRedirect")
{
    ReleaseSustained = true,
    SustainedElapsed = 3,
    ReasonCode = "priorityShift"
});
```

- **`ReleaseSustained = true`:** Required when the actor holds an active sustained occurrence (`"entering"` transitions to `"denied"` with a 1-tick retry backoff; `"occupied"` / `"releasing"` transitions to `"released"` using `CompleteSustainedRelease`, converting `SustainedElapsed` ticks into credited intervals (via `IntervalTicks`) unless frozen).
- **`SettleDueStep = true`:** Required when returning from `"host"` to `"sim"` while holding a waiting or due host step (`Work == null && Asset == null`). Atomically declines the due step (`"declined"` or `"blocked"`, releasing reserved target stock and honoring optional `Disposition`, `RetryAfterTicks`, `ReasonCode`) and assigns `"sim"` ownership.
- **Pre-Due Return (`SettleDueStep = false`):** Returning `"host"` to `"sim"` while a travel or action step is still pre-due preserves `ActiveStep` and sets `Owner.Unexecuted = true`.
- Work-order custody, borrowed-asset loans, and pending work/asset steps still require explicit custody/asset receipts first. All checks validate before any mutation occurs, and `EventId` replays idempotently across `plain` and `br2` checkpoints.

---

## 4. Declarative Passive Target Replenishment (`targetReplenishment: 1`, `#288`)

Renewable targets (forage sources, cisterns, recharge stations) can replenish passively on fixed tick cadences inside `behavior` without external `reconcileTarget` polling loops.

### Provisioning via `SupplyTarget`
```csharp
session.SupplyTarget(new Supply("spring-1", "water", Units: 4, Revision: 1)
{
    RegenUnits = 2,
    RegenIntervalTicks = 5,
    RegenCap = 20 // optional; defaults to resource Capacity
});
```

### Runtime Updates & Disabling via `SetTargetReplenishment`
```csharp
// Adjust cadence mid-simulation
session.SetTargetReplenishment(new TargetReplenishmentChange(
    World: "persistent-world",
    TargetId: "spring-1",
    Revision: 1,
    Tick: currentTick,
    Source: "envController",
    Reason: "seasonalShift",
    RegenUnits: 3,
    RegenIntervalTicks: 4,
    RegenCap: 15));

// Disable passive regeneration (omit all 3 regen fields)
session.SetTargetReplenishment(new TargetReplenishmentChange(
    World: "persistent-world",
    TargetId: "spring-1",
    Revision: 2,
    Tick: currentTick,
    Source: "envController",
    Reason: "depletedVein"));
```

### Invariants
- **O(1) Overflow-Safe Cadence:** Stock advances deterministically by fixed `RegenIntervalTicks` boundaries (`LastTick += intervals * RegenIntervalTicks`), producing identical state across sparse multi-tick leaps and single-tick stepping.
- **Never Clamps Downward:** If `Units >= RegenCap` (e.g., supplied or reconciled above cap), stock stays intact while cadence phase advances cleanly.
- **Frozen When Detached or Site-Retired:** Detached targets and retired sites freeze accrued stock until re-attached (`attach` resets cadence phase to current `tick`).
- **Zero-Allocation Inspection:** `TryGetTargetStock` returns effective replenished `Units` at the current clock with `0` managed heap allocations; `ReadBehavior` / `ReadBehaviorStatuses` include `Replenishment` and `ReplenishmentRevision`.
