# Competing commitments v1

Enable identity and behavior and check commitmentVersion 1. After [enrollment](autonomy.md), use setCommitment to give the scheduler optional windows for specific actions. No date units are assumed.

```json
{"actorId":"a","goalId":"route","authority":"dispatch","revision":1,"actionId":"carry","targetId":"bin","start":2,"end":10,"period":20,"importance":40,"urgency":10,"estimatedCost":5,"interruptible":true}
```

Start is inclusive. Finish by end, with travel included. Period zero means once. A positive period must cover the full window. Target is optional. Use consecutive revisions by the same authority. The trusted adapter authenticates who can use each authority. Keep the actor, authority, goal ID, action, target and window fixed. Use active=false to revoke future starts. Keep pending physical outcomes under their current executor. An actor holds up to 32 commitments and [forgets old ones](#a-full-list) when it needs room. A share of a group's work that was taken back while the actor was in the middle of it can be one more entry on the agenda. It no longer counts, and it goes when something new needs the place. Until a commitment is over, the actor [keeps its action and target for it](#what-theyve-promised-they-keep-for-it). Use a separate action ID for unrelated work that shouldn't wait for that.

## A full list

With 32 commitments, a new one takes the place of the one that ended longest ago. Below 32, nothing is dropped.

- **Ended** means that a one-off's window is over, or that a commitment was revoked. It must have ended before the current tick. A recurring commitment goes on until you revoke it.
- **What stays:** a commitment that the actor's current step was started for. One with a `family` stays too if the step began in its window, because a failure still counts for that family.
- **Help** that names a commitment keeps it until the help's `until`, or until you revoke the commitment or switch the help off.
- **Directions** for a commitment leave with it.
- **Agreements** get room in the same way when they're accepted.

If nothing can go, `setCommitment` fails with `The limit 'commitments' of actor '…' is reached: 32.` and changes nothing. An offer gets `defer`. To make room, revoke a recurring commitment and try again in a later tick.

Late calls:
- **A new one-off needs a window that is still open.** Otherwise: `The window of this commitment is already over.` This also stops a late repeat from bringing a dropped commitment back. A repeat of one that's still in the list returns `applied` false as before.
- **A dropped commitment starts again at revision 1.** A later revision fails with `Unknown commitment. A new one starts at revision 1.`
- **Help still names a dropped commitment** if you revoked only the commitment. Until that help's `until`, a new commitment with the same ID fails with `Help for an earlier commitment with this ID is still on. Switch that help off first.`
- **Don't repeat the first call after revoking.** Once a revoked commitment is dropped, that call would create it again if it recurs or its window is still open.

`autonomyStatus.actor.goals` shows `revokedAt`, the tick in which a commitment was revoked. It's also in the save, so older engines can't open a save with a commitment that was revoked on this version. Saves from older versions open. Their revoked commitments have no such tick and are dropped first.

## What they've promised, they keep for it

As long as a single commitment is still to come, the actor doesn't do its action at its target for a need. For a recurring commitment, they keep the action only when the target doesn't have enough left for both now and the next scheduled share(s), when doing it now would leave them with too little strength for the next scheduled share(s), or when doing it now would keep them busy past when the next reachable window opens with no time left in it afterwards. A window is only reachable if they'll still have the strength for the action then, and a later window doesn't count for that. Without a `targetId`, that goes for every target. The next window of a recurring commitment counts as still to come. A share of [work for a group](group-plans.md) isn't kept like that: it doesn't stop anybody from doing the same action for a need. Three rules go with that:

- **A need at 0 doesn't wait.** If the action helps it, they do it without waiting for the commitment, even if nothing is left for it then. There are two exceptions. One is below. The other: if they'd get there before the window opens, still be busy when it opens, and miss it because of that, they leave the action for the commitment. Until then they do anything else that they can. They don't look around for the need that it helps, and don't go home. If they'd already be too late for the commitment when they get there, but in time for it somewhere else, they leave it here and go there. If they'd be too late everywhere, they don't wait. Neither do they if the action would never be worth it to them, or not worth the [danger](autonomy-rules.md#transient-hazards-and-shelter-seeking-transienthazardsversion-1) there.
- **With nothing left, they compare when they'd be done with each thing that helps**, with the way there and the wait. Only what's worth its [danger](autonomy-rules.md#transient-hazards-and-shelter-seeking-transienthazardsversion-1) to them counts.
  - If something they've promised for soon comes before everything else that helps with the same need, they wait for it. "For soon" means that its window opens before they'd be done if they began right now. If it takes strength, they only wait if what they have now will still be enough by then. They don't count on resting first. If it won't be enough, that's no reason to wait: as long as they have the strength, they can do it right away, like anything else that helps. They leave whatever else would help with that need, even if it's also good for a need that isn't at 0. If it helps with several needs at 0, that has to be true for all of them. Another promise whose window is open they keep all the same.
  - What they wait for is worth at least as much to them as the best of what they leave. Until it opens, they only begin what's worth more than that, or what leaves time for it. So they still go on with an order, take a shortage ticket or bring back a loan if they'd be done and back at the table in time. Once it opens, it comes first again if it's worth more to them, and the rest of the order waits. They lie down if they'd get up for it and be back in time: the commitment has to be at least as important as the long activity, and it has to be possible to interrupt that at the right moment. They don't go anywhere for any of this if it would already be time to leave for the table when they get there. The exception is something that's worth at least as much to them as the food by itself, as long as the table isn't open yet by then. With nothing left in two ways they can wait for two commitments, and then all of this goes for both.
  - The other way round, they keep what they've promised as long as something helps sooner that they haven't promised. With a recurring commitment that's only so in the cases above. The same goes for another promised thing that helps sooner, if it gives at least as much for the time it takes.
- **A commitment that's over no longer matters:** its window has passed, it has been fulfilled and doesn't come up again, or you have revoked it.

If they should only ever do something because it was agreed on, use [`agreementOnly`](agreements.md).

## Being on time

An actor with nothing to do starts for a commitment when its window opens. If the way is too long for that, they start earlier. In danger they do that only if the commitment is [worth the way](autonomy-rules.md#transient-hazards-and-shelter-seeking-transienthazardsversion-1). If several places serve it, that's the nearest one that is. A work order they can't go on with right now doesn't keep them: a tool is missing, the workshop is closed, every place in it is taken, it's too early, they have handed the item in, or danger is in the way. Until they have to leave, they wait where they are, as they would at home. What else they do until then is described in [While an order is stuck](#while-an-order-is-stuck). If the order is worth more and they know from which tick on they can go on with it, they only leave for a smaller commitment [if it doesn't cost them the order](#an-order-thats-worth-more). An ambition they are still thinking about doesn't keep them either.

Until then they can do other things. These give way to every later commitment that is worth more:

- **Something for a need**, such as eating: only if the way there, the action and the way from there to the commitment fit in. If two actions belong together, such as resting before a hard one, both count. If the best thing takes too long, they do the best one that fits. If nothing fits, they wait. Until then a work order, a due return or a long activity still has to be worth more than what waits.
- **A step towards an [ambition](deliberation.md)**, in the same way.
- **Exploring because of a need:** they only go where they can still be on time for it. If the place [whose turn it is](autonomy-rules.md#discretionary-off-duty-intents-discretionaryintentsversion-1) is too far for that, they try the next one. If they know of nothing that would help, or the need isn't worth the way, every commitment is worth more.
- **Going home:** only if they get there before they'd have to leave again. Otherwise they wait where they are and leave early enough.
- **A smaller commitment** that starts sooner or is already open, or a smaller lead: only if it leaves time for the better one.

**If two are open at the same time,** the one that's worth more to them comes first, and of two worth the same the nearer one. But if they'd be too late for the other one after that, wherever they could do it, and could do the other one first and still be in time for this one, they do it that way round and get both done. They need the strength for both, and enough has to be there if both use the same thing up. They don't do it if it would cost them something later that's worth more than the smaller one, or if there's something else that they'd rather do now than the smaller one, such as eating.

What counts as a later commitment, and how the way is measured:

- They remember a place for it or have directions, could work there, and have the strength for it as things are now. If they have both, they go by what they remember: they don't give up anything for the directions that they could do first and still be on time, even if the directions name another place. If they've nothing else to do, they're there when it opens, as with directions alone. And in a long activity they still get up by them, see below.
- It's worth as much as it will be once it's open. If the work went well or badly there before, that counts.
- A lead doesn't count if following it would make them miss a commitment that is worth more. They won't follow it anyway.
- Directions only help until they expire. With them, an actor has to be there before that.
- The whole way counts, there and from there to the commitment. A road back can be longer than the road there, or closed. From a place they have never seen, they expect to go back the way they came. If that turns out longer, they can be late.
- They reach the place, and start what they do there, before they'd have to leave for the commitment. If they remember its place, that's when it opens. With directions, they'd leave earlier, to be there when it opens. So they don't set off just to turn back.
- What they do there can take longer than that. They may arrive after the commitment opens, as long as there's still time for the work and the directions still hold.

A need at 0 doesn't wait. They meet it or explore for it at once, even if they miss the commitment. Otherwise the need could stay at 0 for good when commitments come up so often that the way never fits in between. An open commitment still comes first if it's worth more. At a place they know, it comes before exploring even if it's worth less. The one need at 0 that does wait is one that [something they've promised for soon](#what-theyve-promised-they-keep-for-it) helps.

A work order they can go on with, borrowed things that are due and long activities don't give way to a later commitment, unless they [wait for it with nothing left](#what-theyve-promised-they-keep-for-it) and there's no time for both. For long activities that is planned ([#429](https://github.com/KennyG1990/society-sim/issues/429)). One case works already: if they've only been told about the place of a commitment and haven't seen it yet, they get up from a long activity in time to be there when it opens. It has to be at least as important as the activity, and [what they'd really do then](#an-order-thats-worth-more), and it has to be possible to interrupt the activity at that moment. If they can work on the order again after they have left, they only turn back if it's worth more than the commitment, even if the way gets shorter and there would be time. If they can start on it right where they are, finish it and still be on time, they do that first. Either way they don't stop for anything else that's worth less than the commitment, unless a need is at 0. After it they'd do the order and come too late. If they come too late for this window of a commitment that recurs, they are back with the order until it's time for the next one. On the way they only claim a shortage ticket that is worth more than the commitment, so others can take the rest. Whoever comes too late while there's danger where they are looks for shelter until then. While a finished order still [holds a place](reusable-capacity.md) that the host has to free, they stay with it.

### While an order is stuck

Whoever can't go on with their work order right now waits where they are. As always, they leave for something they know that helps a need. And while a need is at 0 and nothing they know of helps, they look for something, as they would without the order, even if they come too late for it. These rules keep them from walking back and forth for good:

- **The order comes first.** As soon as they can go on with it, they turn around at the next place they get to, unless something they know is worth more.
- **A meal they've set off for comes before that,** unless they'd get less of the order done that way. It doesn't if it has [never worked](persistent-world-resilience.md#1-multi-hop-exploration-across-retention-expiry-284) for them.
- **Whoever has walked to where they wanted to go on waits there,** if the workshop has closed again meanwhile, for example. They don't look around, and they don't leave for a long activity that's worth less, or for something that has never worked for them. After half of `retention` they've waited long enough. If it closes while they're working there, they don't wait.
- **Whoever has left to eat, to do something else about a need, or to look around for it comes back** to where they waited as soon as they have nothing else to do, or to the workshop if they've already set off for it and it has closed again, if the way is safe and costs them neither the order nor anything they've promised. They don't forget the roads on the way there. If they know no way back, for example behind a one-way road, they look around for one, as long as that leaves time for what they've promised. If they pass a closed road on the way that they'd need for the order, and still remember how it goes on behind it, they wait there from then on, because that's where they'd see it open again. If they'd only need it to get back, they look for another way first, and wait there if there's nothing left to look at. After a commitment, a long activity or danger they wait where they are.

While they're away, `autonomyStatus` shows where they wait as `waitsAt`, with the order it belongs to. It's in the save, too, so an older engine can't open a save that has it.

### An order that's worth more

Someone holds an order that only waits for an operation to open, and they know when that is. A smaller commitment opens before. They leave for it only if both are true:

- **They wouldn't turn back.** They look at the order again at every place on the way. As soon as they could go on with it from there, they would. So that must not happen before they start on the commitment.
- **They get as far with the order as if they had stayed.** This counts the way to every operation and to the place where it's handed in, every workshop that can do it, and what the commitment itself uses up: time, material and strength. In danger they only count ways that are worth it for the order.

If the order lacks material or strength anyway, it doesn't hold them. They go by what they remember and what they have been told. If somebody else takes the last material in the meantime, they can still lose the order.

This isn't checked yet for a commitment that is already open, or one they only have directions for ([#500](https://github.com/KennyG1990/society-sim/issues/500)).

A long activity only ends early for something the actor would really do then. There's one exception: for a share of work for their group that they've been told the place of, they also get up if they keep a promise first and do the share afterwards. If they'd get up for that promise anyway and it's kept right where they are, they sleep until then. A work order or a due return that is worth less than what waits doesn't end it. If a promise is what waits, that only goes for one they wouldn't be back from in time, and only if they'd get up for the promise. Neither does an unseen place they wouldn't go to now. If they don't know where an open commitment is and have a work order in hand, they get up only if they can start on the order, or if a need is at 0 and they'd go and look for something that helps.

## Nobody told them where

An actor with an open commitment who doesn't know a place for it goes looking. You don't have to switch this on.

- **A known place** is one the actor remembers with the right target, or with any target of the action's resource if the commitment names none. It counts even if it's empty or closed right now. A [direction](#give-one-actor-directions) counts too, if the actor knows a way there and hasn't been there yet.
- **Where they look:** the nearest place they don't remember. If several are equally near, the order depends on the actor and the search. Places they heard are empty come last. In danger the usual rules apply.
- **What comes first:** the search is worth as much as the work itself would be, counted from the place they're going to look at. A stronger need, asset return or long activity comes first, also a need for which they'd have to look for a place themselves. So does a lead that is worth more. Actors with a work order finish it first.
- **Other commitments:** a search leaves time for every later commitment that is worth more, as described in [Being on time](#being-on-time). If the nearest place is too far for that, they try the next one.
- **When it ends:** when they know a place, when the window closes, or after `retention` ticks, because by then they forget what they saw first. There's one search per window. A new revision allows another one.
- **Too late for this window:** they still look if the commitment recurs, they'd get there in time to do the work in the next window, they'll remember the place when it opens, and they have nothing else to do. Otherwise they don't.
- **No search** for work they can't do: a missing tag, a need they don't have, or too little of a need that the action uses up.

One walk looks for all open commitments. `autonomyStatus.actor.choice.reason` is `search`, with the most valuable of them as `goalId`. The step has the purpose `explore`. With `attributeCauses`, its second cause is `{"kind":"goal","referenceId":"job","subjectId":"search"}`.

In `autonomyStatus.actor.goals`, `searchedAt` is the tick in which the search began. It goes when the commitment is fulfilled or revised. It's in the save too, so older engines can't open a save with it. Saves from older versions open.

A search can fail. The nearest places come first, so a far place can stay unfound if there are more places on the way than an actor sees within `retention`. An actor whose needs are always stronger doesn't look either. Give directions, or raise the `importance`. A search that is worth more than another commitment can also make the actor miss that one, just as the work itself would.

## Give one actor directions

A feasible lead competes with immediate needs and available order work. That includes a need for which the actor would have to look for a place, unless the work it leads to helps that need. How often the work succeeded at that target before changes what the lead is worth, as usual. A strict win starts travel while preserving the order and any cargo. Ties keep the current choice. Recheck the site after arrival. A current facility denial blocks directed use until corrected or expired under habitat retention. `accepting` controls incoming deliveries only. A full receiving dock can still have accessible resources. Physical authorization remains with the host.

Check `directionVersion` 1. The actor above has a duty at a particular bin. The host can attest that someone gave this actor directions to a site called east.

```jsonl
{"id":1,"op":"reportDirection","data":{"actorId":"a","goalId":"route","goalRevision":1,"revision":1,"tick":0,"until":20,"siteId":"east","targetId":"bin","source":"dispatch","basis":"reported"}}
```

Use the current simulation tick and an exclusive expiry. The host authenticates the source and the actor's right to know. Use `observed` for direct external evidence. A reported lead gets two thirds of the projected value before a visit. Neither kind records a visit, discloses remote stock, reserves goods or opens a passage. Optionally bind `facilityRevision` to this actor's current, same-tick, same-source positive facility report listing the required resource. A facility survey by itself supplies no directions.

Follow `autonomyStatus.actor.choice`. The actor can leave early along remembered exits, choose a more valuable action or report a barrier. An investigation issues travel only. In host execution, confirm each crossing through `respondAutonomy` before expecting a sighting or a separate action request. Current access denial can block that duty on arrival. The adapter still checks physical permission at execution. A failed visit consumes the lead. Only remembered positive observations support scheduled revisits. An actor with no lead can still explore.

Send the next revision from the same source to correct the site or set `active` false. A commitment revision clears its lead. For a different target revoke the old commitment and issue a new one. Replaying the latest identical report returns `applied` false. Keep the paired checkpoint with the host save. See also [asking for help](help-seeking.md).

Inspect autonomyStatus.actor.choice and goals. A feasible commitment adds 100 times importance (1–100) and 100 times urgency (0–100) divided by one plus slack, minus estimatedCost, to the normal weighted improvement. Experience adjusts the result. A stronger ordinary need wins ties. Compatible goals fulfilled by the same action share its one reservation and effect. The fulfilled value is the start tick of the last credited window. Timely success is required. The legacy workday roster and these timelines are mutually exclusive for the same actor, even while parked. Map shift work to a timed action if the actor must weigh it against other needs. It does not create wages automatically.

**Which one wins?** Ordinary needs count only while at least one need of the actor is below its enrollment `threshold` (by default 75% of the need's capacity, and [a little earlier or later](judgment.md) for each of them). Then a need counts the squares: the units missing when the actor leaves, squared, minus the units missing after it, squared, all times the need's `weight`. So the size of your units decides. The table assumes `weight` 1, an action that fills the need completely, a commitment whose own action improves no need at the moment, no cost or travel, and no experience, mood or preference for either action:

| Commitment `importance` (no `urgency` or cost) | The need wins from |
| --- | --- |
| 100 | 100 missing units |
| 50 | 71 missing units |
| 25 | 50 missing units |

The table doesn't depend on `capacity`, but the threshold does. With a capacity of 200, the strongest commitment wins until half is missing. With a capacity of 10,000 and no other need below its threshold, it wins until more than a quarter is missing. As soon as any need is below, it loses from 100 missing units on, which is only 1%. An action that restores only part of the need wins later: at importance 100, one that restores 20 units wins from 260 missing. For a need that should give way to a character's own decision, use a capacity of about 100 to 250.

A higher `weight` makes a need win earlier: divide the missing units in the table by the square root of `weight`. With `weight` 25, a need wins against importance 100 from 20 missing units on. Needs with different capacities also compete with each other by missing units, so a small one can stay at 0 for good. [How to make up for that](runtime-behavior.md#how-the-engine-decides).

Authorized one-shot agreements can additionally opt into `windowPolicy: "releaseOnFulfillment"` (see [agreements](agreements.md)) and reservation conflict inspection via `checkCommitmentConflict`.
