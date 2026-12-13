# Ending a host actor's timeline

With behavior `retirementVersion` 1, a host may confirm a permanent loss, including a machine taken out of service. Keep temporary absence, a revoked duty or an interrupted journey on the existing timeline.

Use `EngineSession.RetireActor` or send a single durable observation. Here the host owns execution throughout.

```json
{"op":"retireActor","data":{"eventId":"loss-15","world":"port","actorId":"worker","identityRevision":1,"revision":0,"tick":15,"reason":"decommissioned"}}
```

Use the current identity revision from `resolveActor` and the shared tick. Mixed worlds also require the current host executor revision and fresh session ID from `executionStatus`. Report a real loss only after the host reconciles the actor's existing work.

* An unsettled step is a conflict. Send the matching operation receipt, or use [an observed stop](habitat.md) for travel. Keep unknown effects pending.
* Resolve order custody and market obligations separately. An actor cannot disappear with cargo, a loan or a reserved shipment. An estate with property or an heir still uses the succession rules.
* Exact retry returns `applied=false`. A different loss, binding or authority fails. Preserve both sides of the save before retrying.

Read `autonomyStatus.actor.retiredAt` and `terminal` for the permanent record. Past observations and settled effects remain addressable. The scheduler removes future turns for this actor only. No inheritance, refund, payment or physical effect follows from this event.
