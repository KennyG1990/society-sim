# Automatic sourcing and freight hiring

Enable `commerce` and `economy` and look for `procurementVersion` 1. A buyer sets limits, sellers offer real [lots](commerce.md), and willing workers offer trips. The host supplies those permissions, schedules a decision and confirms physical events. The engine chooses the pair, commits funds, keeps custody and pays only for delivered units. Legacy `buy` remains available for manually arranged deliveries.

## Connect a buyer

Use `EngineSession.Trade` or send the following data to `trade`. Start with accounts in the same currency, at least 24 units in the buyer's account and four units offered at the mill for at most 4 each. With identity enabled bind the participants and grant the carrier `paidWork`. With behavior active use its current tick.

```jsonl
{"id":1,"op":"trade","data":{"eventId":"need","actorId":"buyer","kind":"procure","tick":0,"site":"hub","good":"cloth","units":4,"price":4,"wage":2,"due":20}}
{"id":2,"op":"trade","data":{"eventId":"shift","actorId":"runner","kind":"freightBid","tick":0,"site":"mill","destination":"hub","good":"cloth","units":4,"wage":1,"transit":2,"due":20}}
{"id":3,"op":"trade","data":{"eventId":"trip","actorId":"buyer","kind":"source","tick":0,"reference":"need"}}
{"id":4,"op":"tradeStatus","data":{}}
```

A mandate authorizes one outstanding delivery for the full remaining quantity. `price` caps the unit price. `wage` posts fixed pay per delivered unit. On a bid, `wage` is the minimum acceptable pay and `units` is carrying capacity. A bid covers the route, cargo type and deadline. Its minimum travel time is 1–10,000 ticks. Selection consumes the bid. A worker can offer multiple routes but cannot hold competing shipments. The host attests external positions and must withdraw stale bids. Enrolled workers must be available at the pickup site. A physical handoff requires both participants to share the same position authority.

## Run decisions without choosing a winner

Issue one `source` pulse per pending mandate when demand, bids, cash, access or availability changes. The pulse contains the buyer, mandate and current tick. Use a stable event ID per input decision, reuse it on retry and mint a fresh one for changed circumstances. Process competing demands in a stable order. The first accepted booking reserves stock and cash. A pulse does not advance physical time. Avoid polling idle worlds with new event IDs because each accepted trade persists.

```python
for plan in sorted(game.call("tradeStatus").get("procurement", []), key=lambda p: p["id"]):
    if plan["state"] in ("waiting", "noCarrier", "noSupplier", "unfunded", "stranded"):
        game.call("trade", kind="source", actorId=plan["buyer"], reference=plan["id"],
                  tick=now, eventId=decision_key(change_id, plan["id"]))
```

The host implements `decision_key` using its durable input journal. Inspect `tradeStatus.procurement` after the pulse. An accepted event can leave an order waiting. Candidate pairs need sufficient units, compatible currency and enough time for travel and delivery. Lower unit price wins, followed by seller and carrier preference, lower wage floor, then ordinal offer and bid IDs. A new order uses the pulse event ID. The held amount is units times price plus units times posted wage. `noSupplier`, `noCarrier` and `unfunded` leave cash and stock untouched.

## Recover without inventing a delivery

| Confirmed fact | Host input and resulting state |
| --- | --- |
| Seller failed before pickup | Buyer sends `supplierFailed` referencing the order. Escrow returns to the buyer. Goods remain with the seller as a separate lot. The mandate excludes all offers from this seller. Run `source` again. |
| Carrier unavailable | Current carrier sends `carrierFailed` referencing the order. The shipment stays funded and `stranded`. Run `source` again with fresh bids from the actual site. |
| Replacement before pickup | The order keeps its ID, terms and escrow. The new carrier must perform `pickup`. |
| Replacement after pickup | State `handover` names the replacement. The original holder must confirm `handover` with the order ID, current site and replacement in `other`. Until then the old holder has the goods. |
| Worker withdraws | Send `withdrawBid` with the bid ID for a free bid or pending handover. For an accepted assignment report carrier failure instead. |
| Travel and arrival | Confirm `pickup`, `move` and `deliver` with distinct event IDs. Destination arrival respects minimum travel from pickup or handover. Delivery takes a further tick. A partial delivery pays only the delivered portion. |
| Deadline missed | A pulse reports `expired`. The buyer may `cancel` after due, or before pickup. Only the outstanding escrow is refunded. Picked goods stay at the last confirmed site with the holder until `return`. Cancellation stops the mandate. |
| Buyer withdraws | Use `stopProcurement` on a mandate with no active order. |

Keep the checkpoint and host journal paired. Up to 64 live mandates and 256 unconsumed bids can coexist. Withdraw unused bids and stop expired mandates. The engine records choices and receipts for replay. It cannot verify a physical handover, infer an unreported outage, create new stock or negotiate a higher wage. General employment and multi-supplier splits are outside this version.
