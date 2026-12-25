# Ending a host actor's timeline

With behavior `retirementVersion`, a host may confirm a permanent loss, including a machine taken out of service. Keep temporary absence, a revoked duty or an interrupted journey on the existing timeline.

Use `EngineSession.RetireActor` or send a single durable observation. Here the host owns execution throughout.

```json
{"op":"retireActor","data":{"eventId":"loss-15","world":"port","actorId":"worker","identityRevision":1,"revision":0,"tick":15,"reason":"decommissioned"}}
```

Use the current identity revision from `resolveActor` and the shared tick. Mixed worlds also require the current host executor revision and fresh session ID from `executionStatus`. Report a real loss only after the host reconciles the actor's existing work.

* An unsettled step is a conflict. If you know how it went, send the matching operation receipt first, or use [an observed stop](habitat.md) for travel.
* If nobody will ever know, add `"openStep":"unknown"` (`retirementVersion` 2). See below. As long as the actor may come back, keep the step pending instead. The engine never guesses that an actor is gone, and a pending step costs the world nothing.
* Resolve order custody and market obligations separately. An actor cannot disappear with cargo, a loan or a reserved shipment. An estate with property or an heir still uses the succession rules.
* Exact retry returns `applied=false`. A different loss, binding or authority fails. Preserve both sides of the save before retrying.

## When a step can't be answered any more

An actor can be lost in the middle of a trip or an action. One call ends both:

```json
{"op":"retireActor","data":{"eventId":"loss-15","world":"port","actorId":"worker","identityRevision":1,"revision":0,"tick":15,"reason":"lost","openStep":"unknown"}}
```

* The step ends without a result. Nothing counts as done or used up, and nobody learns from it. The units it had reserved at a target are free again.
* `lastResult` has the kind `unknown` and the whole step, so you can see what was open. For an action, `behaviorStatus.lastDecision` still names the target and the units.
* If you know that something was used up, answer the step with `success: true` once it is due, before you retire the actor. Or correct the stock with [`reconcileTarget`](runtime-behavior.md) afterwards. Do only one of the two, or it counts twice.
* A paused activity is given up. What was already done and used up stays.
* A step for an order or the return of a borrowed asset is still refused, because the goods are somewhere and only you can say where. The message says which one to answer first.
* The same goes for an actor who holds something else on an ordinary trip or action, such as finished goods on the way to the depot. End the step first, with `cancelStep` before it is due or an answer afterwards. Then settle what they hold, for example with `returnOrder`, and send `retireActor` again.
* `openStep` may also be there when no step is open. So a host can always send it when an actor dies. A repeat has to be identical.

## The record

Read `autonomyStatus.actor.retiredAt` and `terminal` for the permanent record. Past observations and settled effects remain addressable. The scheduler removes future turns for this actor only. No inheritance, refund, payment or physical effect follows from this event.
