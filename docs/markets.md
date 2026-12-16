# Dynamic Price Discovery, Civic Taxation & Covert Markets

The opt-in `markets` module (`marketDynamicsVersion: 1`, `taxationVersion: 1`, `covertMarketVersion: 1`) adds bounded local price discovery, mandate-authorized municipal taxation/prohibitions, and accountable off-ledger covert trading on top of `economy`, `commerce`, and `institutions`.

## Prerequisites and Conservation Guarantees

- `markets` requires `economy`, `commerce`, and `institutions` (which brings `identity` and `social`). When omitted from a manifest, legacy `commerce` and `workday` pricing never changes and checkpoints emit no `"markets"` payload.
- Every monetary payment (seller net via port `"market"` and taxes/fines via port `"marketTax"`) uses exact 64-bit integer arithmetic with `BigInteger` product overflow guards and preflight verification across buyer, seller, and treasury before any coin or lot state changes.
- Every physical lot transfer routes through `commerce` (`kind: "marketLot"`), preserving exact unit conservation and preventing double-spending. Both `br2` epoch compaction (which preserves `"market"` and `"marketTax"` ledger transfers) and `OpenVerified` verify exact 1-to-1 lot and payment reconciliation whether `markets` is active or parked.

## Operations

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `configureMarket` | `eventId`, `tick`, `site`, `good`, `basePrice`, `minPrice`, `maxPrice`, optional `stepBps` (`10`–`5000`, default `500`) | Registers bounded price discovery (`0 < minPrice <= basePrice <= maxPrice <= 1000000000`) once per `(site, good)`. |
| `recordMarketSignal` | `eventId`, `tick`, `site`, `good`, `kind` (`"shortage"` or `"surplus"`), `units` | Steps `currentPrice` up (`"shortage"`) or down (`"surplus"`) by `max(1, currentPrice * stepBps / 10000)` clamped to `[minPrice, maxPrice]`. |
| `setTaxPolicy` | `eventId`, `tick`, `group`, `actorId`, `site`, optional `good`, `rateBps` (`0`–`5000`), optional `prohibited` | Requires `actorId` to be current `social.Leader` of `group` with an active chartered treasury at `site`. Good-specific policy overrides site-wide (`good: null`) policy while active; dissolving a group retires its active policies. |
| `marketTrade` | `eventId`, `tick`, `buyer`, `seller`, `site`, `good`, `lotId`, `units`, `unitPrice`, optional `covert`, optional `witnesses[]` | Public trade enforces `prohibited == false`, settles `sellerNet` + `tax` into treasury, and moves `currentPrice` to `clamp((currentPrice + unitPrice) / 2, minPrice, maxPrice)` while incrementing `clearedUnits`. Covert trade (`covert: true`) bypasses prohibition and tax remittance (`evadedTax` recorded privately), transfers full `gross` to `seller`, and leaves public price/stats untouched. Witnesses must be active bound actors with the `"witness"` capability. |
| `seizeCovert` | `eventId`, `tick`, `group`, `actorId`, `covertTradeId`, `caseId`, `targetActor`, optional `fineAmount` | Requires active `law` module, current group leader at `covert.Site`, non-departed non-treasury `targetActor`, and an `upheld`/`sanctioned` adjudication (`caseId`) with admissible evidence matching `covert.Site`, `report.Tick >= covert.Tick`, `report.Subject` (when set), and `rulingTick <= tick` (initial `openedTick` or latest appeal tick). Atomically fines `targetActor` (`buyer` or `seller`) into treasury and marks `confiscated: true`. |
| `marketStatus` | optional `view` (`"public"`, `"actor"`, `"world"`), `actorId`, `site`, `good` | `public` omits covert trades and seizures; `actor` returns only covert trades involving `actorId` (buyer/seller/witness) or already `confiscated` plus their seizures; `world` returns full diagnostic state. |
