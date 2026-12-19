# Leave a batch at a site

Check stationaryCustodyVersion 1 on behavior. Start with a [host-executed order](procedures.md). The adapter authenticates receipts and controls inventory. A site can hold an item while the responsible actor attends to other needs.

## Place and observe

The worker must be idle at the site, with a current access report. Only after physical placement, send depositOrder. Use the order source or its authority if no source was specified. Use the confirmed condition and the current facility revision as survey.

```jsonl
{"id":1,"op":"depositOrder","data":{"orderId":"job","actorId":"a","assignment":0,"subjectId":"sample","quantity":2,"condition":"prepared","siteId":"bench","source":"observer","revision":1,"tick":10,"readyAt":15,"survey":1}}
{"id":2,"op":"reportPickup","data":{"orderId":"job","actorId":"a","assignment":0,"subjectId":"sample","quantity":2,"condition":"prepared","siteId":"bench","source":"observer","depositRevision":1,"revision":1,"tick":15,"survey":1,"state":"ready"}}
```

Send each message at its stated tick. Advance the normal clock between them. The deposit revision increments across reuse of the same site or condition. Pickup revision starts at 1 for each deposit and assignment. An identical latest receipt is inert. A conflicting revision fails.

- The earliest possible pickup is readyAt. Time alone cannot verify readiness. Report waiting, missing or ready using evidence available to that worker. This transition never changes the condition, processes goods or earns wages.
- Read assignee, physicalHolder, siteId, condition, deposit, depositRevision and pickup on orderStatus. Absent fields have no current value. Legacy holder is absent during a deposit and denotes the last handler on a closed order. The original order.actorId stays historical.
- While deposited, transferOrder reassigns responsibility remotely to an idle eligible worker, including during an unrelated trip. The new worker needs their own facility and pickup reports. Unknown collection prevents transfer. A retired site cannot hold stock.

- With `passiveChangeVersion: 1` on `behavior`, an unattended deposited batch may change condition via host-attested `reportPassiveChange` against `Procedure.passiveTransitions`, triggering replanning, early recovery before `readyAt`, or `"expired"` / `"unrecoverable"` return without inventing product or labor credit. See [passive changes](passive-changes.md).
- When combining stationary custody with scarce exclusive pools or unique assets (`reusableCapacityVersion: 1`), `depositOrder` can bind either an operation's `"held"` `capacityClaimId` or a fresh `"custody"` `capacityId` (`capacitySlots`), keeping the slot occupied across departure, `transferOrder`, or shortage release until confirmed `collect`, `returnOrder`, or `releaseCapacity`. See [reusable capacity](reusable-capacity.md).

## Collect or recover

The worker needs a known route, current access and fresh matching observations to start collection. Refresh pickup after changing the facility revision. On arrival, expect a one-tick collect step carrying work.pickup. Use the existing work receipt with unchanged condition, site and exact token. The engine checks freshness at dispatch and rejects changed reports or access on success. A missing response remains pending across reopen. Resolve any conflict against the physical journal. Never retry the physical movement just because an acknowledgement was lost.

A collected result restores carried custody. Only deliver at the confirmed destination completes the order. A refusal leaves the batch in place and needs fresh evidence before another attempt. Include depositRevision on subsequent returnOrder receipts. For an external owner reclaim at the fixed site, include the source as reclaimedBy, the exact site and the current assignee and assignment. This requires the host's actual reclaim receipt, including after expiry. It cannot cancel a pending pickup. It closes the order as returned without creating a worker journey or delivery.

Run tests/check_stationary.py with the starter ZIP for departure, rest, handover, restart and recovery examples.
