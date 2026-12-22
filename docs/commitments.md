# Competing commitments v1

Enable identity and behavior and check commitmentVersion 1. After [enrollment](autonomy.md), use setCommitment to give the scheduler optional windows for specific actions. No date units are assumed.

```json
{"actorId":"a","goalId":"route","authority":"dispatch","revision":1,"actionId":"carry","targetId":"bin","start":2,"end":10,"period":20,"importance":40,"urgency":10,"estimatedCost":5,"interruptible":true}
```

Start is inclusive. Finish by end, with travel included. Period zero means once. A positive period must cover the full window. Target is optional. Use consecutive revisions by the same authority. The trusted adapter authenticates who can use each authority. Keep the actor, authority, goal ID, action, target and window fixed. Use active=false to revoke future starts. Keep pending physical outcomes under their current executor. At most 32 goal IDs per actor, including revoked IDs. Enabling a goal takes its matching action and target out of unrestricted planning for this actor. Use a separate action ID for unrelated discretionary work.

## Give one actor directions

A feasible lead competes with immediate needs and available order work. A strict win starts travel while preserving the order and any cargo. Ties keep the current choice. Recheck the site after arrival. A current facility denial blocks directed use until corrected or expired under habitat retention. `accepting` controls incoming deliveries only. A full receiving dock can still have accessible resources. Physical authorization remains with the host.

Check `directionVersion` 1. The actor above has a duty at a particular bin. The host can attest that someone gave this actor directions to a site called east.

```jsonl
{"id":1,"op":"reportDirection","data":{"actorId":"a","goalId":"route","goalRevision":1,"revision":1,"tick":0,"until":20,"siteId":"east","targetId":"bin","source":"dispatch","basis":"reported"}}
```

Use the current simulation tick and an exclusive expiry. The host authenticates the source and the actor's right to know. Use `observed` for direct external evidence. A reported lead gets two thirds of the projected value before a visit. Neither kind records a visit, discloses remote stock, reserves goods or opens a passage. Optionally bind `facilityRevision` to this actor's current, same-tick, same-source positive facility report listing the required resource. A facility survey by itself supplies no directions.

Follow `autonomyStatus.actor.choice`. The actor can leave early along remembered exits, choose a more valuable action or report a barrier. An investigation issues travel only. In host execution, confirm each crossing through `respondAutonomy` before expecting a sighting or a separate action request. Current access denial can block that duty on arrival. The adapter still checks physical permission at execution. A failed visit consumes the lead. Only remembered positive observations support scheduled revisits. An actor with no lead can still explore.

Send the next revision from the same source to correct the site or set `active` false. A commitment revision clears its lead. For a different target revoke the old commitment and issue a new one. Replaying the latest identical report returns `applied` false. Keep the paired checkpoint with the host save. See also [asking for help](help-seeking.md).

Inspect autonomyStatus.actor.choice and goals. A feasible commitment adds 100 times importance (1–100) and 100 times urgency (0–100) divided by one plus slack, minus estimatedCost, to the normal weighted improvement. Experience adjusts the result. A stronger ordinary need wins ties. Compatible goals fulfilled by the same action share its one reservation and effect. The fulfilled value is the start tick of the last credited window. Timely success is required. The legacy workday roster and these timelines are mutually exclusive for the same actor, even while parked. Map shift work to a timed action if the actor must weigh it against other needs. It does not create wages automatically.

**Which one wins?** Ordinary needs count only while at least one need of the actor is below its enrollment `threshold` (by default 75% of the need's capacity). Then a need counts the squares: the units missing before the action, squared, minus the units missing after it, squared, all times the need's `weight`. So the size of your units decides. The table assumes `weight` 1, an action that fills the need completely, a commitment whose own action improves no need at the moment, no cost or travel, and no experience, mood or preference for either action:

| Commitment `importance` (no `urgency` or cost) | The need wins from |
| --- | --- |
| 100 | 100 missing units |
| 50 | 71 missing units |
| 25 | 50 missing units |

The table doesn't depend on `capacity`, but the threshold does. With a capacity of 200, the strongest commitment wins until half is missing. With a capacity of 10,000 and no other need below its threshold, it wins until more than a quarter is missing. As soon as any need is below, it loses from 100 missing units on, which is only 1%. An action that restores only part of the need wins later: at importance 100, one that restores 20 units wins from 260 missing. For a need that should give way to a character's own decision, use a capacity of about 100 to 250.

Authorized one-shot agreements can additionally opt into `windowPolicy: "releaseOnFulfillment"` (see [agreements](agreements.md)) and reservation conflict inspection via `checkCommitmentConflict`.
