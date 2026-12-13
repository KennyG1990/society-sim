# Keep a workshop supplied

Enable commerce and economy. Check `businessVersion: 1` on commerce. Use [workshops](workshops.md) for the first input lot, machine and activity. This extension is opt-in. Existing businesses without the new terms retain their original behavior.

## Owner and worker consent

A replicated method can reduce the input order. When the worker learned it from someone else, a finite lesson must last through delivery. The planner shortens the deadline or prices the ordinary method if the fastest trip would already be too late. It checks knowledge again before production.

Send these examples to `trade` with an owned input lot called `fiber` and one usable tool called `press`, both in `bay`. A business uses different goods for raw material, equipment and product. If using identities, bind participants and grant the worker `paidWork`.

```jsonl
{"eventId":"permit","kind":"workshop","actorId":"O","tick":0,"site":"bay","good":"sheet","reference":"fiber","tool":"press","units":40,"unitCost":1,"waste":1,"price":15,"wage":2,"due":500,"business":{"maxInput":3,"maxTool":5,"freight":1,"budget":50,"lossLimit":2,"deliveryTicks":12}}
{"eventId":"job","kind":"applyWork","actorId":"W","tick":0,"site":"bay","good":"sheet","wage":2,"units":1,"due":100,"term":{"permitId":"permit","shifts":3}}
```

The worker volunteers for up to three paid shifts here. The application remains eligible between shifts. Each confirmed batch consumes one shift. A preview, rejected attempt or retry consumes none. The remaining count appears in `tradeStatus.applications`. The worker may withdraw by application ID. The owner can select a different eligible worker through the normal competition rules. No exclusivity or guaranteed hours. General applications still work.

## Call the engine on changes

Give the engine local shortage reports, seller offers and [freight bids](procurement.md). Offers must match the initial raw or tool good. A carrier's destination must match the workshop site. Only the host can attest to actual stock, a trip or a completed conversion.

```python
decision = game.call("planBusiness", eventId="decision1", permitId="permit", tick=now)
if "next" in decision:
    # Persist this exact trade with your host event before sending it.
    result = game.call("trade", **decision["next"])
print(decision["state"])
```

Use the same public operations in C# through `EngineSession.PlanBusiness` and `Trade`. Retry an uncertain submission with the original trade and event ID. Once applied, use a fresh ID for the next query. A preview never pays, hires or moves material. A changed decision may require a new preview. Do not send a stream of new commands while waiting for the same missing information.

| Decision | What the adapter does |
| --- | --- |
| supplied | Ask `planWorkshop` for the site and product. Its optional `inputs` sits alongside `batch` in the response and lists exact lot IDs, units and landed unit costs. Stage the work and confirm the exact batch using the normal host protocol. |
| materials or equipment | Commit the proposed limited restocking mandate. Ask again for the sourcing decision. |
| source or replaceCarrier | Submit the returned sourcing pulse. Inspect `tradeStatus.procurement` for supplier, order and carrier state. A missing offer or carrier needs changed evidence. |
| inTransit | Reconcile pickup, movement, delivery, refusal or cancellation. No second order is funded. |
| noDemand, noWorker, budget, unfunded, noMargin, tooLate, equipmentCommitted, timeout or requirementsChanged | Pause buying. If a stop command is present, apply it to release the old unfunded mandate. |
| sellThrough, retire or closed | Stop creating new exposure. Leave the final batch on sale, preserve stock and complete all outstanding payments and custody work. |

## What the figures mean

A replacement covers one conversion at the best supported waste rate among eligible bids. The delivery window starts at the restocking mandate. Its due tick also leaves time for a second trip if both equipment and inputs are missing. Recheck the decision if a worker withdraws or a study changes. A split shipment stays `inTransit` until delivered or cancelled. The next plan uses only linked lots the workshop actually owns and holds locally.

Read the current tool ID, lifetime purchases and any active mandate from `tradeStatus.workshops[].business.currentTool`, `spent` and `pendingId`. The original permit keeps its original terms. Both `business.materials` and the production preview's `inputs` use rows like `{"lotId":"drop1","units":1,"unitCost":3}`. The preview includes only material this batch will consume. Look up the application by event ID in `tradeStatus.applications` and read `term.shifts` for remaining shifts. Exhausted or withdrawn offers disappear.

Price limits apply per unit. Freight is fixed per unit. The engine tests the maximum exposure against cash, including the maximum wage, before booking. It reserves the actual buy through the ledger and checks wages again before conversion. Other spending can still consume that wage cushion. The lifetime purchase budget counts confirmed input and tool receipts including freight. Input costs enter expenses when consumed. Tool acquisition enters expenses once on delivery. Do not add procurement spend to expenses a second time. Tool replacement requires a new, full-condition unit.

On first delivery, each sale order compares its fixed unit price with its share of material and wages. Splitting deliveries never counts the same order twice. Two consecutive losses in this example close the workshop. A break-even or profitable sale resets the streak. A cancelled sale preserves the original cost on the returned lot. Unsold goods, idle time and escrow cannot trigger closure. Equipment expense affects affordability and expansion separately. Existing creditors and in-flight orders keep their rights.

Keep the prior client and original save for rollback. Run `python -B tests/check_business.py <candidate.zip> <prior.zip>` from the checkout for the public-host exercise.
