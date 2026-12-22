# Reusable capacity across concurrent operations

Check `reusableCapacityVersion: 1` on `behavior` (`behavior` + `identity`). Hosts can declare shared capacity pools or unique reusable assets at a site (such as a shared charging cradle, laboratory centrifuge, or nesting cavity) so overlapping work claims only observed free slots without consuming inventory stock.

## Report pools and operation requirements

An `Operation` may declare `capacity`: `{"capacityId": "<pool-or-kind>", "slots": 1, "perUnit": false}`. `capacityId` matches either an exact `CapacityReport.capacityId` or a shared `CapacityReport.kind` at a facility site. With `perUnit: true`, an order requires `slots * order.quantity` total slots.

Report site capacity via `reportCapacity` at the current tick with consecutive per-`(siteId, capacityId)` revisions and `source` matching the order's `source` (or `authority`):

```jsonl
{"id":1,"op":"reportCapacity","data":{"siteId":"bay-1","capacityId":"cradle-1","kind":"cradle","source":"observer","revision":1,"tick":0,"slots":1,"access":true,"scope":"operation"}}
```

- `slots` is in `0..10000`. Occupancy is always derived from live `CapacityClaim` records (`occupied`, `available`). No consumable stock target is touched.
- `scope` is `"operation"` (slot releases on confirmed completion, refusal, or `cancelOperation`) or `"custody"` (slot transitions to `"held"` on completion so it can outlive the operator via stationary custody).
- Optional `allowedActors` restricts access to up to 256 named actors. Passing `access: false`, dropping `slots` below active occupancy, or removing an actor from `allowedActors` marks affected active claims `revoked: true` without auto-freeing them.
- Identical latest `reportCapacity` payloads are idempotent (`applied: false`). Updating capacity wakes waiting actors at that site.

## Claims, planning and release

When multiple actors compete for scarce capacity:
1. Only `available` slots are awarded. Excess candidates receive `blocker: "capacity"` (`recovery: "waitOrRelease"`), switch to another accessible site with open capacity, take an alternate operation, or attend to ordinary needs/commitments.
2. Started operations carry `work.capacityClaim` (`claimId`, `token`, `siteId`, `capacityId`, `kind`, `actorId`, `orderId`, `operationId`, `assignment`, `capacityRevision`, `slots`, `scope`, `state`, `grantedAt`). `orderStatus` exposes the active/held/deposited claim on `capacityClaim`.
3. `capacityStatus` accepts optional `{siteId, capacityId, orderId}` filters and returns `{pools: [{report, occupied, available, claims}]}`.

Unknown physical outcomes stay unresolved: pending `"active"` claims remain occupied across ticks, saves, and verified restores (`OpenVerified`/`connect`) until settled by confirmed host evidence or unconsumed pre-due `cancelOperation`. Once access/slots have been revoked on an in-flight step, even re-granting `access: true` at a higher revision rejects stale `success: true` completion receipts; confirm a refusal (`success: false`) or `cancelOperation`, then dispatch under the fresh revision.

## Outliving the operator (`custody` scope)

For assets that hold a processed or resting batch after the operator leaves (`scope: "custody"`):
- Completing the operation sets `claim.state = "held"` (`blocker: "capacityHeld"`, `recovery: "depositOrRelease"`).
- `depositOrder` binds either an existing held claim (`capacityClaimId`) or directly reserves an open `"custody"` asset (`capacityId`, optional `capacitySlots`) at `depositRevision`, transitioning `state` to `"deposited"`.
- While `"deposited"`, the original operator may depart, perform unrelated work, or hand off via `transferOrder` / shortage reassignment (`claimShortageOrder` / `releaseShortageOrder` keep-deposit). Every ownership or deposit transition rotates `token`.
- Confirmed `collect` completion (`respondAutonomy`/`respondExecution`), `returnOrder` reclaim, or an explicit confirmed `releaseCapacity` receipt frees the slot cleanly for reuse:

```jsonl
{"id":2,"op":"releaseCapacity","data":{"claimId":"...","token":"...","siteId":"bay-1","capacityId":"cradle-1","orderId":"job-1","authority":"observer","assignment":0,"tick":5,"evidenceId":"rel-1","actorId":"a","depositRevision":1}}
```

- `releaseCapacity` requires exact current `claimId`, `token`, `siteId`, `capacityId`, `orderId`, `authority`, `assignment`, `actorId` (null only for unclaimed deposited shortage batches), and `depositRevision`, rejects releasing `"active"` or cross-owner claims, and is idempotent when replayed identically (`applied: false`) without disturbing later occupants.
- The world remembers the latest `8192` releases. A new one drops the oldest one, by `claimId` within a tick. Releases from this tick, and those whose goods are still deposited, are never dropped. A release is also forgotten when `retainSettledOrders` drops its order, which waits until the tick after the release. Repeating a forgotten release is refused (`Unknown or already released capacity claim.`) and changes nothing.
- Sites with occupied capacity claims cannot be retired (`reviseHabitat`), and actors holding active/held/deposited claims cannot retire (`retireActor`).

See `tests/check_reusable_capacity.py` for end-to-end charging cradle, laboratory centrifuge, and nesting cavity examples.
