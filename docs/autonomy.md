# Autonomous behavior v2

Give Society Sim a small graph, actor needs, possible interactions and elapsed time. It handles turn order, local observation, routes, two-action plans, practice and learning from others. The same behavior module owns levels, units, reservations and the save. [Product intent](https://github.com/KennyG1990/society-sim/issues/12) · [Acceptance contract](https://github.com/KennyG1990/society-sim/issues/13)

## Try the example

Run `python autonomy.py` in the extracted starter. In a Release source checkout run `python examples/modules/autonomy.py`. A scout and a worm explore. Reloading adds a newcomer who can learn from the scout. The adapter never specifies a schedule, a visit order, a setting to try or an actor to teach. Inspect the trial sequence, locations, lesson provenance and remaining stock.

## Wire a host

For on-screen and background actors in the same world, select [mixed execution](handoff.md) and include the current session ID with each advance.

1. Use the [behavior manifest and runtime rules](runtime-behavior.md). Confirm that the `behavior` descriptor advertises `autonomyVersion: 2`. Enable identity and behavior. Supply opportunities as a map and outcomes through the execution mode. Add memory and witnesses for journals.
2. Bind actors, define resources, needs and actions, assign initial levels and supply targets. Host-defined names carry no implicit meaning. Use one owner per quantity. This module does not reconcile a separate workday roster, inventory or position.
3. Choose one execution mode for the world. Before `setupAutonomy`, settle every manual intent. After setup, the engine owns the behavior clock and manual `chooseAction` and `resolveAction` are unavailable for that world. Use a new slot or a pre-setup save to change modes. Enroll actors explicitly. The adapter can still register additional actors, rules and stock while running.
4. Call `advanceAutonomy` once per slice. Supply a monotonic absolute target tick, a budget of 1–512 events and consecutive batch numbers from 1. Save the batch counter with your world. Use the same `contextId` within a timeline and a fresh ID when branching. Repeating the identical latest request returns the original receipt. Older and conflicting batches fail.

Here is a complete short session. Pass the manifest to `connect` and then submit the JSON lines. The example starts with no actors. It uses no model or external service.

```json
{"version":1,"world":"study","provides":["actorIds","opportunities","actionOutcomes"],"enable":["identity","behavior"]}
```

```jsonl
{"id":1,"op":"defineNeed","data":{"needId":"power","capacity":100,"decay":1}}
{"id":2,"op":"defineResource","data":{"resourceId":"charge","capacity":3}}
{"id":3,"op":"defineAction","data":{"actionId":"refuel","version":1,"resourceId":"charge","units":1,"duration":2,"effects":[{"needId":"power","delta":80}]}}
{"id":4,"op":"supplyTarget","data":{"targetId":"pad","resourceId":"charge","revision":1,"units":3}}
{"id":5,"op":"bindActor","data":{"actorId":"p","hostKey":"unit/1","kind":"probe"}}
{"id":6,"op":"addNeed","data":{"actorId":"p","needId":"power","level":20}}
{"id":7,"op":"setupAutonomy","data":{"execution":"sim","sites":[{"siteId":"bay","neighbors":["yard"],"targets":[]},{"siteId":"yard","neighbors":["bay"],"targets":["pad"]}]}}
{"id":8,"op":"enrollActor","data":{"actorId":"p","home":"bay"}}
{"id":9,"op":"advanceAutonomy","data":{"until":4,"budget":32,"batch":1,"contextId":"primary"}}
{"id":10,"op":"autonomyStatus","data":{"actorId":"p"}}
{"id":11,"op":"behaviorStatus","data":{"actorId":"p","targetId":"pad"}}
```

The probe enters the yard at tick 1, finishes at 3 and returns at 4. At tick 4 it has 96 power and the pad holds 2 units. For a population-wide status pass an empty object to `autonomyStatus`. With an actor ID it also returns a detached view of the person's place, pending step, last result, sightings, experience and techniques.

## If the game executes the action

In `sim` mode the engine settles steps using its bounded world rules. In `host` mode the same scheduler proposes the steps and holds units. Each event names the actor, tick, site and kind. A proposed step has a token, purpose, destination, due tick and applicable target, action, setting or follow-up. The follow-up is a forecast and has no reservation.

* Start physical work on `seek`, `explore`, `return`, `act` or `test`. Deduplicate by token. Send a result only when the engine emits `awaiting`. The first batch reaching that boundary yields before later ticks. Check for waiting actors even when `caughtUp` is true.
* Send `respondAutonomy` with `actorId`, the exact step `token` and Boolean `success`. A successful physical trial authorizes measurement. A poor setting can still yield no benefit. Confirmed movement changes position. Refusal releases stock. Elapsed time still counts. Identical last receipts are idempotent. Conflicting, premature and superseded replies fail.
* A further batch can defer an unanswered actor while others run. Resolve promptly. A permit, passage or required level may cease to be valid. Reconcile the host action before reporting failure. A held unit is never released by a guessed timeout.
* Continue with the next batch until caught up. For a new branch discard stale replies and reconcile steps already pending in the restored slot. Tokens of previously saved steps remain identical. Check `autonomyStatus` after reconnect. Pair the host save and engine digest. External physical execution still needs host-side deduplication.

[Scheduling, planning and discovery rules](autonomy-rules.md) · [Behavior v1 operations and checkpoint boundaries](runtime-behavior.md)
