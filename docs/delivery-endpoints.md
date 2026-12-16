# Authorized delivery endpoints v1

Check `deliveryEndpointsVersion: 1` on `behavior`. Keep exact destinations as the default: omitting `endpoints` on `WorkOrder` or `ShortageOrder` fixes delivery to `destination` with full opt-out parity and rejects `updateOrderEndpoints`.

## Flexible endpoint sets and preferences

To permit delivery to one of several host-authorized sites, pass `endpoints` (`1–32` distinct entries of `{siteId, preference?, capacity?}`) on `openOrder` (`WorkOrder`) or `postShortageOrder` (`ShortageOrder`):

- `siteId`: registered, non-retired site ID (`endpoints` excludes any unpermitted site, even if closer or accepting).
- `preference`: signed integer in `-10000..10000` (default `0`). Higher preference wins whenever the endpoint is currently valid and finishes within the effective deadline; ties break by earliest predicted completion tick, then `Ordinal` `siteId`.
- `capacity`: optional `OperationCapacity` (`capacityId`, `slots`, optional `perUnit`) evaluated against observed `reportCapacity` pools at the endpoint site (`scope` `"operation"` or `"custody"`). When present on a selected delivery endpoint, starting `deliver` creates an active `CapacityClaim` (`operationId: null`) released upon delivery completion or refusal.

## Authority updates and reconciliation

Call `updateOrderEndpoints` (`OrderEndpointsUpdate`) to replace the permitted endpoint set and optionally set or update `deadline`:

```json
{"orderId":"ord-1","authority":"dispatch","revision":1,"tick":3,"endpoints":[{"siteId":"depot-b","preference":10},{"siteId":"depot-a","preference":2,"capacity":{"capacityId":"bay","slots":1}}],"deadline":40}
```

- Requires `orderId` to identify an active flexible order (`WorkOrder` or `ShortageOrder`), matching `authority`, consecutive `revision` (`previous + 1`), current `tick`, and `1–32` valid non-retired endpoints.
- Repeating the exact last applied `OrderEndpointsUpdate` is idempotent (`applied: false`), including after clock advancement on recovery replay.
- If a `"deliver"` step (`waiting: true`) is pending when `updateOrderEndpoints` revokes its destination or advances `endpointRevision`, host confirmation with `success: true` is rejected until reconciled with a refusal (`success: false`), after which the carrier retains custody and reroutes to a remaining valid permitted endpoint or reports the blocking condition.
- `orderStatus` and `shortageStatus` report the live authorized `endpoints`, `endpointRevision`, `effectiveDeadline`, and post-delivery `deliveredSiteId` (while `orderStatus.siteId` reflects the confirmed delivery site).

## Checkpoint integrity and reload idempotency

`endpoints`, `endpointRevision`, `endpointDeadline`, `lastEndpointUpdate`, `WorkIntent.endpointRevision`, `WorkIntent.endpointDeadline`, and `operationId == null` active delivery `CapacityClaim` state survive both `plain` and `br2` checkpoints. Replaying an identical confirmed `respondAutonomy` receipt after reload remains idempotent (`replayed: true`, single completion).

## Courier and forager workflows

- **Courier with depots:** Authorize `[depot-a, depot-b]`. If `depot-a` loses `access` or `accepting` (or is retired) after departure, the carrier excludes closer unauthorized depots (`depot-c`), routes to `depot-b`, and settles one delivery there; if only `[depot-a]` was authorized, the carrier retains custody and reports `"access"` (or `"destinationFull"` / `"capacity"` / `"route"`).
- **Forager with caches:** Publish a flexible `postShortageOrder` with permitted caches `[cache-a, cache-b]`. Deposited stationary custody (`depositOrder` / `reportPickup`) preserves progress across reloads; retiring or closing `cache-a` does not expire the ticket while `cache-b` remains open, allowing pickup and final settlement at `cache-b`.

See `tests/check_delivery_endpoints.py` and `tests/HostContract/DeliveryEndpoints.cs`.
