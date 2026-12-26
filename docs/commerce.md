# Lots and settlement

For voluntary production, recruitment and expansion from delivered sales see [workshops](workshops.md).

Enable `commerce` alone for barter. For money include `economy`, accountIds and openingBalances. Use actor IDs as account names for monetary actions. Goods get the `eventId` of the trade that makes them. An heir's share is named after its goods, with `/h0`, `/h1` and so on added. A trade can't make goods with an ID that other goods have, unless it uses all of those up. Once old trades have gone (`retainTrades`), it can't then either. A share can get an ID that a sold-out batch had before, and has nothing to do with that batch. With the ID of an heir's share the answer is `Something from an earlier trade still has this ID.` All sums are integer units in one currency per transaction. Submit `trade` with eventId, kind, actorId and a nondecreasing tick. Use the current behavior tick when connected. Replay identical events safely. Inspect `tradeStatus` for lots, offers, orders, agreements, held funds and open firms.

In a long-running world old trades can go once they are over, so that saves stay small. See `retainTrades` in [saving a larger world](checkpoint-encoding.md#epoch-compaction-rules-br2).

| Kind | Fields and effect |
| --- | --- |
| stock | site, good, units. The event ID is the new lot ID. Import opening stock once. |
| barter, give | reference identifies owned lot. Barter swaps it for the other party's whole tool lot at the same site. Give transfers units to other. |
| consume | Take units of the lot in reference out of the world, because they were used up (`consumeVersion: 1`). The owner has to hold it, and it can't be on offer. The lot is gone when nothing is left. Worn-out goods (`condition` 0) can be thrown away this way too. A site or good is optional and has to match the lot. |
| produce | Consume units from reference, record waste, create good under eventId, optionally wear a tool lot and pay wage to other. The host authorizes the transformation. A tool that has made a [workshop batch](workshops.md) or a [planned step](processes.md) this tick can't be used again before the next one, whoever has it by then. One that was only used in `produce` can't make a batch or a step in the same tick either. If only part of a lot changes hands, the tool that has worked stays behind. If heirs share a lot, the first one gets it. |
| shortage, venture | Report site and good. Two distinct reports enable a willing owner to post a venture like an offer when price exceeds wage. Close the offer with close and reference. |
| supplyPolicy | Give a lot owner standing permission to quote. Set reference to the lot, units to the maximum total to commit, unitCost to the owner's cost estimate and price to the maximum unit price. Requires an account and economy. It ends when the lot is used up or changes hands, even if what's made of it has the same ID. |
| satisfied | Withdraw the actor's report for site and good. |
| retirePolicy | Owner withdraws the mandate by its event ID in reference. In-flight orders keep their agreed terms. |
| offer | reference names a lot, units and price limit the quote. |
| buy | Request good, units, maximum price, destination site, carrier in other, wage per unit, due tick and optional offer reference. Lowest eligible price wins. Social preferences break ties. Payment and freight move into escrow. The event ID is the order ID. |
| pickup, move, handover | Carrier names order in reference and actual site. Pickup starts custody. Move attests arrival. Handover at the current site names replacement in other. |
| deliver, cancel, return | Deliver units at destination by due. Pay seller and current carrier once. Buyer may cancel before pickup or after due. Remaining goods stay at their actual site with the current holder. Return references the cancellation lot and site to release custody to owner. |
| loan, deposit, equity | Fund other with price and a future due. InterestBps is a single simple charge in basis points for debt. |
| repay, dividend, default | Debtor references a funded agreement. Pay price or record overdue inability to pay. Mature unpaid debt blocks equity payouts. |
| wage, tax | Move price to other for a host-authorized obligation. |

### Settling overdue debts

With `settlementVersion: 1`, commerce and economy, a trusted adapter can authorize a cash distribution when overdue claims exceed spendable cash. This ends the covered debts. Only submit it when the host has authority to discharge the unpaid amounts. A default notice by itself pays nothing.

1. Call `previewSettlement` with a fresh event ID, debtor in `actorId`, current tick, priority, and a unique `authority` ID for the host's approval record. The ID should contain no secrets. Example input for an existing insolvent account follows.

```json
{"eventId":"case1","actorId":"firm","tick":6,"priority":"equal","authority":"vote-17"}
```

2. Inspect `available`, `currency` and the proposed `paid` and `loss` per agreement in `claims`. Preview has no side effects. Authenticate all required permissions in the host. The returned token detects changed terms. It provides no authentication.
3. Call `trade` with the same event, debtor and tick and use the returned token verbatim.

```json
{"eventId":"case1","actorId":"firm","tick":6,"kind":"settleDebts","settlement":{"priority":"equal","authority":"vote-17","token":"<preview token>"}}
```

The engine covers every positive deposit or loan balance strictly past due, including prior defaults. It excludes future claims, equity and escrow. The host chooses `equal` for proportional payment across agreements or `depositsFirst` to fund deposits before loans. Each tier uses exact proportions with leftover units going to the largest fractional shares, then ordinal agreement ID. For two deposits of 40 and 20 and a loan of 100, a pool of 50 yields 13, 6 and 31 under equal rank or 33, 17 and 0 with deposit priority. The loss totals 110 either way. With no cash, every covered claim is a loss.

After settlement, `tradeStatus.agreements` retains the original claims at balance zero with `settlement.eventId`, `paid` and `loss`. An exact replay returns `applied: false`. Changed terms need a fresh preview. An invalid recipient or an overflow rejects the entire operation. Inventory, future obligations, equity, employment and custody continue unchanged. No property sale or automatic bailout occurs. Restore a matched older binary and pre-settlement save together to roll back.

### Automatic local quotes

Look for `supplierVersion` 1 on commerce. An adapter can send this once for a willing owner through `trade` after importing their lot.

```json
{"eventId":"consent","kind":"supplyPolicy","actorId":"maker","reference":"batch","tick":0,"units":4,"unitCost":3,"price":6}
```

With no reports the goods sit idle. Two distinct other actors reporting the same good at the lot's site open a quote at 4. Each additional reporter adds one up to 6. Losing quorum withdraws the offer. Inspect `tradeStatus.supplyPolicies` for remaining mandates and `offers` for live quotes keyed by the mandate ID. The first purchase commits part or all of the allowance. Cancellation returns a separate lot and requires fresh consent to resell those units. Only full delivery on that policy removes the buyer's report at the destination. Use `satisfied` when demand ends another way, including before a reporter exits. A legacy venture consumes the area's reports.

One policy per free lot, up to 64 active per world. Selling or giving away the whole idle lot ends its policy. An active quote locks the lot against other uses. Prices cover the declared estimate, which represents costs already incurred. It creates no new charge. Orders still require real buyers, escrow and custody. The engine makes the quoting decision on each accepted trade. Hosts provide distinct reporter IDs, authorize reports and purchases, and attest physical movement, stock and labor. [Automatic sourcing and freight hiring](procurement.md) lets the buyer replace a failed supplier or recruit a willing carrier. Company registration, general recruitment and creditor liquidation remain outside this contract.

Keep custody callbacks on the same save branch. The module does not mirror behavior targets or workday stock automatically. Never import the same inventory twice. Drain open monetary commitments before disabling commerce. Retain the paired ledger.

### Multi-site firms and leases (`leaseVersion: 1`)

With `leaseVersion: 1` on `commerce`, actors can operate multi-site firms and enforceable parcel/building leases through `trade`:

* `openFirm` (`firmId`, `site`): registers a firm owned by `actorId` anchored at `site`.
* `addBranch` (`firmId`, `site`): adds a distinct site to an active non-defaulted firm owned by `actorId`.
* `grantLease` (`site`, `other`, `due`, `lease: { rent, period, repairCost, maxMissed, firmId? }`): leases `site` from landlord (`actorId`) to tenant (`other`, optional linked `firmId` owned by tenant). Rejects overlapping active leases on the same site.
* `payRent` (`reference`: `leaseId`): tenant pays `rent` to landlord and advances `nextDue` (`missed` resets to `0`).
* `payRepair` (`reference`: `leaseId`, `other`, `price`): tenant records recurring maintenance spend on the active lease.
* `defaultLease` (`reference`: `leaseId`): landlord marks an overdue missed payment when `tick > nextDue` and the tenant is insolvent (`balance < rent`); hitting `maxMissed` closes and defaults the lease and linked firm, removes open tenant offers at that site, and conserves all physical lots and cash.
* `endLease` (`reference`: `leaseId`): closes a matured or settled lease, freeing `site`.

Inspect `tradeStatus.firms` and `tradeStatus.leases` for live firm sites, lease balances, missed counts, and default states. Multi-heir estates (`allocations` in `settleEstate`) divide free owned lots across heirs with integer rounding remainder assigned to the first heir, conserving 100% of units. When `network` (`settlementNetworkVersion: 1`) is enabled, internal `caravanLoad`, `caravanLoss`, `caravanDeliver`, and `caravanReturn` trades lock physical lots into transit escrow and release or return surviving units monotonically across settlements (`docs/network.md`).
