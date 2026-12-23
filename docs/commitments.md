# Competing commitments v1

Enable identity and behavior and check commitmentVersion 1. After [enrollment](autonomy.md), use setCommitment to give the scheduler optional windows for specific actions. No date units are assumed.

```json
{"actorId":"a","goalId":"route","authority":"dispatch","revision":1,"actionId":"carry","targetId":"bin","start":2,"end":10,"period":20,"importance":40,"urgency":10,"estimatedCost":5,"interruptible":true}
```

Start is inclusive. Finish by end, with travel included. Period zero means once. A positive period must cover the full window. Target is optional. Use consecutive revisions by the same authority. The trusted adapter authenticates who can use each authority. Keep the actor, authority, goal ID, action, target and window fixed. Use active=false to revoke future starts. Keep pending physical outcomes under their current executor. An actor holds up to 32 commitments and [forgets old ones](#a-full-list) when it needs room. Enabling a goal takes its matching action and target out of unrestricted planning for this actor. Use a separate action ID for unrelated discretionary work.

## A full list

With 32 commitments, a new one takes the place of the one that ended longest ago. Below 32, nothing is dropped.

- **Ended** means that a one-off's window is over, or that a commitment was revoked. It must have ended before the current tick. A recurring commitment goes on until you revoke it.
- **What stays:** a commitment that the actor's current step was started for. One with a `family` stays too if the step began in its window, because a failure still counts for that family.
- **Help** that names a commitment keeps it until the help's `until`, or until you revoke the commitment or switch the help off.
- **The last commitment for an action and target** goes only when no other can. As long as it's there, the actor doesn't choose that action by itself. Once it's gone, the actor may.
- **Directions** for a commitment leave with it.
- **Agreements** get room in the same way when they're accepted.

If nothing can go, `setCommitment` fails with `Commitment limit reached.` and changes nothing. An offer gets `defer`. To make room, revoke a recurring commitment and try again in a later tick.

Late calls:
- **A new one-off needs a window that is still open.** Otherwise: `The window of this commitment is already over.` This also stops a late repeat from bringing a dropped commitment back. A repeat of one that's still in the list returns `applied` false as before.
- **A dropped commitment starts again at revision 1.** A later revision fails with `Unknown commitment. A new one starts at revision 1.`
- **Help still names a dropped commitment** if you revoked only the commitment. Until that help's `until`, a new commitment with the same ID fails with `Help for an earlier commitment with this ID is still on. Switch that help off first.`
- **Don't repeat the first call after revoking.** Once a revoked commitment is dropped, that call would create it again if it recurs or its window is still open.

`autonomyStatus.actor.goals` shows `revokedAt`, the tick in which a commitment was revoked. It's also in the save, so older engines can't open a save with a commitment that was revoked on this version. Saves from older versions open. Their revoked commitments have no such tick and are dropped first.

## Being on time

An actor with nothing to do starts for a commitment when its window opens. If the way is too long for that, they start earlier.

Until then they can do other things. Some of them give way to a commitment that opens later, if the actor remembers a place for it and has the strength for it as things are now:

- **Something for a need**, such as eating: if the commitment is worth more than the need, the action must leave time for it. That's the way there, the action, and the way from there to the commitment. If the best option takes too long, they take the best one that doesn't. If there is none, they wait.
- **Exploring because of a need:** if the commitment is worth more than the need, they go no farther than they can come back from in time. If the nearest unseen place is too far, they take the nearest one that isn't. If they know of nothing that would help, every commitment is worth more.
- **Going home:** only if they can still be on time from there. Otherwise they wait where they are.

They only wait if it helps. If a recurring commitment never leaves enough time, that is if the way there and back, the action and the work together take longer than its `period`, they go anyway and miss a window. Otherwise a need could stay at 0 for good. The same goes for exploring, if no unseen place ever fits.

So a commitment with a high `importance` can delay a meal even if the actor is starving, but not forever. To let hunger win at once, give the commitment less importance or the need more weight.

Work orders, borrowed things that are due, long activities and the planner's projects don't give way to a commitment that opens later.

## Nobody told them where

An actor with an open commitment who doesn't know a place for it goes looking. You don't have to switch this on.

- **A known place** is one the actor remembers with the right target, or with any target of the action's resource if the commitment names none. It counts even if it's empty or closed right now. A [direction](#give-one-actor-directions) counts too, if the actor knows a way there and hasn't been there yet.
- **Where they look:** the nearest place they don't remember. If several are equally near, the order depends on the actor and the search. Places they heard are empty come last. In danger the usual rules apply.
- **What comes first:** the search is worth as much as the work itself would be, counted from the place they're going to look at. A stronger need, asset return or long activity comes first. So does a lead that is worth more. Actors with a work order finish it first.
- **Other commitments:** they go no farther than they can come back from in time for a commitment that is worth more, has a place they remember and is one they have the strength for as things are now. This counts the whole way, there and from there to the other commitment, so they don't set off just to turn back.
- **When it ends:** when they know a place, when the window closes, or after `retention` ticks, because by then they forget what they saw first. There's one search per window. A new revision allows another one.
- **Too late for this window:** they still look if the commitment recurs, they'll remember the place when the next window opens, and they have nothing else to do. Otherwise they don't.
- **No search** for work they can't do: a missing tag, a need they don't have, or too little of a need that the action uses up.

One walk looks for all open commitments. `autonomyStatus.actor.choice.reason` is `search`, with the most valuable of them as `goalId`. The step has the purpose `explore`. With `attributeCauses`, its second cause is `{"kind":"goal","referenceId":"job","subjectId":"search"}`.

In `autonomyStatus.actor.goals`, `searchedAt` is the tick in which the search began. It goes when the commitment is fulfilled or revised. It's in the save too, so older engines can't open a save with it. Saves from older versions open.

A search can fail. The nearest places come first, so a far place can stay unfound if there are more places on the way than an actor sees within `retention`. An actor whose needs are always stronger doesn't look either. Give directions, or raise the `importance`. A search that is worth more than another commitment can also make the actor miss that one, just as the work itself would.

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
