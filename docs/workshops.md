# Let a shortage start a workshop

For repeat shifts, paid replacement inputs, tool purchases and closing after realized losses see [business operations](business.md).

Use `commerce` and `economy` with `workshopVersion: 1`. A trusted host supplies observations, physical permissions and voluntary terms. Society Sim compares owners and workers. It needs no named professions, fixed products or extra town. Other modules are optional. Call the planner when supply or demand changes and at available shifts. Nothing polls a game in the background.

## A first batch

Open same-currency accounts for the participants. Give owner `O` at least two credits and allow `paidWork` on worker `W` when using identity. Send each row to `trade`. Each event ID belongs to one immutable request.

```jsonl
{"eventId":"stock","kind":"stock","actorId":"O","tick":0,"site":"bay","good":"fiber","units":10}
{"eventId":"tool","kind":"stock","actorId":"O","tick":0,"site":"bay","good":"press","units":1}
{"eventId":"permit","kind":"workshop","actorId":"O","tick":0,"site":"bay","good":"sheet","reference":"stock","tool":"tool","units":5,"waste":1,"unitCost":1,"price":9,"wage":3,"due":60}
{"eventId":"bid","kind":"applyWork","actorId":"W","tick":0,"site":"bay","good":"sheet","units":3,"wage":2,"due":40}
{"eventId":"need1","kind":"shortage","actorId":"X","tick":0,"site":"bay","good":"sheet"}
{"eventId":"need2","kind":"shortage","actorId":"Y","tick":0,"site":"bay","good":"sheet"}
```

Call `planWorkshop` (C# `PlanWorkshop`) with a fresh prospective event ID.

```json
{"eventId":"first","tick":0,"site":"bay","good":"sheet"}
```

An idle result has no batch. A ready result contains a complete `batch` object. Check the proposed input lot via `tradeStatus.workshops[].permit`. The batch specifies total waste and wage, output units and unit price. The owner, worker, permit and bid are selected for you.

Here is the response shape, with a shortened proof for illustration. Echo the actual proof from the server.

```json
{"state":"ready","batch":{"eventId":"first","kind":"makeBatch","actorId":"O","tick":0,"reference":"permit","other":"W","site":"bay","good":"sheet","units":1,"price":9,"wage":2,"interestBps":0,"tool":"tool","waste":1,"bidId":"bid","proof":"…"}}
```

Keep the host transaction synchronous. Validate and stage the proposed conversion under the host's inventory lock, then submit the exact batch to `trade`. Finalize the staged change once on success. On refusal discard the staged change. If interrupted, reconcile the event ID against the paired checkpoint before retrying. Never run physical work on the strength of a preview alone. Preview holds no cash, time or stock. Use paired saves and roll back both sides on divergence. The proof checks consistency only. Authenticate events in the adapter.

```python
proposal = game.call("planWorkshop", eventId="first", tick=0, site="bay", good="sheet")
if proposal["state"] == "ready":
    batch = proposal["batch"]
    # Simulation-owned inventory. For a physical inventory stage and reconcile as above.
    result = game.call("trade", **batch)
    row = next(s for s in game.call("tradeStatus")["workshops"]
               if s["permit"]["eventId"] == batch["reference"])
    print(result["applied"], row["produced"], row["expenses"], row["revenue"])
    # True 1 4 0 on first application. An identical retry returns False 1 4 0.
```

On confirmation the worker gets two credits, stock falls to eight, one unit is waste, tool condition drops by one and the output lot is listed at nine. Use [trade and delivery](commerce.md) or [sourcing](procurement.md) on the resulting quote. Only delivered units earn revenue. `tradeStatus.workshops` reports production, expenses including estimated material value, and revenue separately. Material cost is a valuation of already-owned inputs. The only cash outflow at production is the wage.

## Decisions and limits

- A permit sets a lifetime output ceiling, per-output wage ceiling, sale price, input cost per raw unit and waste per output. Bids set maximum units per shift and wage per output. Both deadlines are inclusive. The host authorizes feasible methods and on-site labor for externally positioned workers. At most 64 open permits and 256 applications. Use `withdrawWork` with bid ID or `shutWorkshop` with permit ID in `reference` to withdraw consent. Shutdown removes the workshop's own unsold listings and preserves stock and accepted shipments. Expired rows need explicit cleanup.
- A workshop works with the good and the kind of tool it was opened with. If its owner makes something else out of all its material and gives that the same ID, the workshop leaves it alone. The same goes for its tool. Batches from before this rule stay as they are. In a save from before it, a workshop without a `business` can't tell any more once the old trades are gone (`retainTrades`), and works with whatever has that name now.
- Two distinct local reports excluding the owner are needed. Each report backs at most one unit until satisfied. Local quotes and inbound shipments reduce the gap. Listings can still fail to sell. A refund leaves material and wage costs spent. Use `satisfied` for resolved demand outside the normal destination delivery.
- The cheapest positive-margin sale price wins, then lower total unit cost, then personal preference, then ordinal permit and bid IDs. Capacity starts at one per shift. Each full additional unit of cost covered by cumulative realized surplus can fund one more, bounded by consent, materials, demand and actual spendable wages. No credit is created. This is a production mandate, not a separate legal entity or an automatic purchase of inputs.
- Optional `study` names a host-defined measurement of waste for one output under this method. The host must ensure the measurement actually applies and verify the physical result. A lower nonnegative prediction from an independently replicated study can change the estimate for its author, replicator or a worker taught their `method` observation with the study as subject and `waste` as value through [funded instruction](institutions.md). Contradiction disables the improvement until replicated again. A report alone cannot change yield.
- Optional social evidence about a worker with predicate `work` and value `recommend` or `avoid` affects a close hiring decision. Only evidence in the owner's own active beliefs counts. An endorsement cannot supply consent, ability or cash.
- Old saves need no conversion. Keep pre-upgrade saves for older binaries. No automatic reversal of committed physical effects. See the [extracted package exercise](https://github.com/KennyG1990/society-sim/blob/main/tests/check_workshops.py).
