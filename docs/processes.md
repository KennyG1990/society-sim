# Choose a process from material properties

Check `processVersion: 1` on commerce. Only enable commerce for an inventory-only client. Your host defines the observable properties and permitted transformations. The engine searches for a short sequence, independently of the order of the definitions. It does not infer physical laws, source missing goods or grant untested knowledge.

Start with three unlisted lots you own and hold at the same site. In this example `piece` contains two units of fiber, `wheel` is one tool and `dye` contains one unit of color. Call `planProcess` with this payload.

```json
{
  "eventId":"work1", "actorId":"maker", "tick":1, "goal":"marked",
  "batch":"piece", "tool":"wheel", "additive":"dye",
  "materials":[
    {"good":"fiber","properties":["loose"]},
    {"good":"tool","properties":["turns"]},
    {"good":"color","properties":["pigment"]},
    {"good":"line","properties":["twisted"]},
    {"good":"cord","properties":["marked"]}
  ],
  "operations":[
    {"id":"finish","requires":"twisted","toolProperty":"turns","output":"cord","additiveProperty":"pigment","waste":1},
    {"id":"wind","requires":"loose","toolProperty":"turns","output":"line"}
  ]
}
```

Expect `sequence` to contain wind, finish. Only the first operation has a `next` trade. The search is read-only. When that operation is confirmed, submit the exact `next` to `trade`. Repeat the same receipt if an acknowledgement is lost. Use the event ID as the new batch ID, advance to the next free tick, choose a fresh event ID and replan. Omit the additive once consumed. Check the actual lots with `tradeStatus`. After finish, two cord units and a tool with condition 98 remain. An interrupted operation with no effect does not earn a trade. If physical completion is uncertain or a receipt conflicts, reconcile the host journal before proceeding. Restore the previous matched binary and save pair if reconciliation fails.

The engine transforms the entire batch, can consume one extra unit once in a proposed sequence, subtracts declared waste and spends one tool condition per step. Require the same quantities, holder, tool and commerce revision on confirmation. The receipt digest detects stale or edited terms. The host remains the trusted authority over available operations, authentication and real effects. Direct manual production remains available.

Breadth-first search tries up to 32 operations in ordinal ID order on at most 64 material definitions with up to 16 properties apiece. Depth 1–6, budget 1–512 attempts. Responses include attempts and one of ready, busy, satisfied, budget or noSequence. Budget exhaustion leaves feasibility unknown. A missing, listed or foreign lot is invalid. A missing property or worn tool cannot create a shortcut. See `tests/check_processes.py`.
