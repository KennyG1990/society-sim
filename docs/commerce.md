# Lots and settlement

Enable `commerce` alone for barter. For money include `economy`, accountIds and openingBalances. Use actor IDs as account names for monetary actions. All sums are integer units in one currency per transaction. Submit `trade` with eventId, kind, actorId and a nondecreasing tick. Use the current behavior tick when connected. Replay identical events safely. Inspect `tradeStatus` for lots, offers, orders, agreements, held funds and open firms.

| Kind | Fields and effect |
| --- | --- |
| stock | site, good, units. The event ID is the new lot ID. Import opening stock once. |
| barter, give | reference identifies owned lot. Barter swaps it for the other party's whole tool lot at the same site. Give transfers units to other. |
| produce | Consume units from reference, record waste, create good under eventId, optionally wear a tool lot and pay wage to other. The host authorizes the transformation. |
| shortage, venture | Report site and good. Two distinct reports enable a willing owner to post a venture like an offer when price exceeds wage. Close the offer with close and reference. |
| offer | reference names a lot, units and price limit the quote. |
| buy | Request good, units, maximum price, destination site, carrier in other, wage per unit, due tick and optional offer reference. Lowest eligible price wins. Social preferences break ties. Payment and freight move into escrow. The event ID is the order ID. |
| pickup, move, handover | Carrier names order in reference and actual site. Pickup starts custody. Move attests arrival. Handover at the current site names replacement in other. |
| deliver, cancel, return | Deliver units at destination by due. Pay seller and current carrier once. Buyer may cancel before pickup or after due. Remaining goods stay at their actual site with the current holder. Return references the cancellation lot and site to release custody to owner. |
| loan, deposit, equity | Fund other with price and a future due. InterestBps is a single simple charge in basis points for debt. |
| repay, dividend, default | Debtor references a funded agreement. Pay price or record overdue inability to pay. Mature unpaid debt blocks equity payouts. |
| wage, tax | Move price to other for a host-authorized obligation. |

The adapter must attest permission, actual movement, new stock and labor. Keep custody callbacks on the same save branch. The module does not mirror behavior targets or workday stock automatically. Never import the same inventory twice. Drain open monetary commitments before disabling commerce. Retain the paired ledger. This is a simulation contract with simplified defaults, no creditor liquidation process and no automatic business registration.
