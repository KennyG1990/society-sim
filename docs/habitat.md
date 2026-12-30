# Habitat revisions v1

## Confirm a stop between endpoints

With `journeyStopVersion` 1, use `EngineSession.StopJourney` or `stopJourney` for observed host travel. A normal negative reply still means the actor stayed at the origin. If the outcome is unknown, retain the pending trip. If the actor is gone for good, see [Ending a host actor's timeline](terminal-actors.md).

The host owns geometry. Register the observed site C with `reviseHabitat` if necessary and provide directed links A → C and C → B. Attest only a stop on the actual segment. Link membership alone cannot establish physical position. Use the **current** map revision and clock, the original token from `autonomyStatus.actor.step`, and a stable event ID.

```python
game.call("stopJourney", world=world, eventId=observation_id, actorId=actor_id,
          revision=0, token=trip["token"], origin="A", destination="B",
          siteId="C", tick=now, mapRevision=revision, reason="accessEnded", elapsed=2)
```

Fixed hosts use revision 0. Mixed hosts supply the current host owner revision and `sessionId` from `executionStatus`. Refresh the session on reconnect. Omit elapsed if unmeasured. A confirmed stop may precede the due tick or resolve a waiting trip. `lastStop` records measured ticks without advancing the clock again. `lastResult.kind` becomes `stopped`. The original trip retains the intended destination and cargo. The actor observes C and replans there. Other actors keep their own passage decisions. No arrival, delivery, wage or destination work is inferred.

An exact retry returns `applied=false`. Conflicting receipts fail. The save keeps each actor's latest stop and 4,096 earlier ones. Beyond that, the oldest from before the current tick are dropped. A retry of a dropped one fails and changes nothing, because a stop counts only in its own tick. Give every stop a new event ID. Save with the matching host journal. Use the original generation and matching executable for rollback.

After setupAutonomy, check habitatVersion 1 on behavior. Send reviseHabitat with consecutive revision numbers across the map starting at 1. Repeat the identical change safely. With `retainHabitatChanges`, that holds for the newest changes only, see below. Save the revision with the host generation.

```jsonl
{"id":1,"op":"reviseHabitat","data":{"revision":1,"kind":"add","siteId":"new"}}
{"id":2,"op":"reviseHabitat","data":{"revision":2,"kind":"connect","siteId":"base","other":"new","cost":3}}
{"id":3,"op":"reviseHabitat","data":{"revision":3,"kind":"attach","siteId":"new","other":"store"}}
{"id":4,"op":"knownSite","data":{"actorId":"a","siteId":"new"}}
```

Supply the target first. Attach or detach by target ID. A target retains one site, its stock, commitments and history. Send connect to create, reprice or restore one directed edge, disconnect to break it. Cost is 1–10,000 ticks. Send measure to give a site [an attribute](place-choices.md#what-a-place-is-like), such as `{"kind":"measure","siteId":"new","other":"quiet","value":70}`, and unmeasure to remove it. Send relate to say [how it relates to another site](place-choices.md#how-places-relate). Existing setPassage gates remain independent. The planner uses remembered least travel time. Travel already under way keeps its agreed duration. Disconnecting and reconnecting cannot revive that trip. Retire an empty site with retire. Move occupants first, including anyone still leaving. A retired ID is permanent.

Actors see changes when they observe the relevant place. knownSite answers here, reachable, unreachable, removed or unknown using that actor's observations and retention window. Behind a border that a [region](regions.md) closes to them, they can't see whether a place is still there. For them it's unreachable, not removed, unless they already knew. A person keeps up to 64 notes about places that are gone from one site. The same goes for the edges of a site that they saw closed: together with the open ones, up to 64. Past that, only the new ones and those another of their memories still leads to stay, and knownSite answers unknown for the others. Actors choose their way by the open edges they remember, so a forgotten note hardly ever matters. It can if the place gets an edge from another site later and is then retired. With the note, an actor who is back at the first site sees that the place is gone. Without it, they may still set out for it. A remembered path may be wrong. A blocked trip stays at its origin. Detaching a pending target blocks success, including after reattachment. Host-owned work keeps its reservation until the owner reconciles and confirms failure. Never report a failure when an external effect already occurred. Restore the previous matched pair on conflict.

If a job already produced partial effects, confirm them with [interruptActivity](progress.md) before detaching its target. A detached token cannot claim new progress.

The limits count what is in use: 2,048 sites that aren't retired, 64 connected outgoing edges per site, and 256 attached targets per site. A world can keep making and retiring places for years. A disconnected edge or one to a retired site doesn't count, and neither does a detached target. Each needs room to come back. Engines with `habitatCompactionVersion: 1` counted every edge that was ever connected, except those to retired sites. They refuse a save in which a site has more than 64 of them. Without `retainHabitatChanges`, that also goes for a save in which a site once had more than 64, even if some of those places are retired by now. An edge that `setPassage` closed still counts, because it is still connected. The save keeps the ID of every retired site, because that ID stays refused, so it still grows by a few hundred characters per retired site before compression. Up to 65,536 unfolded edits. Physical coordinates and navigation remain in the adapter. With opt-in `br2` compaction (`retainHabitatChanges`, `habitatCompactionVersion: 2`), all but the newest `retainHabitatChanges` changes fold into one map and are forgotten, so the save doesn't grow with the number of changes.

**Repeats with `retainHabitatChanges`:** the newest `retainHabitatChanges` changes are still known. An identical repeat returns `applied: false`, a different change under the same revision fails with `Conflicting habitat revision.` Anything older fails with `This habitat revision is older than the changes that are still known.` and changes nothing. The answer depends only on the revision, not on when the world was saved or opened or who is under way. If your game may fall behind after a crash, set `retainHabitatChanges` to at least the number of changes it may repeat. With `0`, every repeat fails. Raising the setting later doesn't bring back changes that are already forgotten.

A running world with `retainHabitatChanges` below `65536` folds by itself once it holds `min(65536, max(2 × retain, retain + 256))` changes, so a long session never has to be reopened. Without that setting the list only grows. Once it holds 65,536 changes, `reviseHabitat` fails with `The limit 'habitatChanges' is reached: 65536. Set compaction.retainHabitatChanges below 65536 to go on.` `Invalid habitat revision.` means that the request itself is wrong, for example its number.

Nobody holds changes back, however long they take to answer. The folded map still knows when an edge was last broken and when a target was last detached, so a step that began before the folded changes ends just as it would have. For a trip it also keeps how long the trip was when it began, because a stop on the way is checked against that. With `habitatCompactionVersion: 1`, a trip or action that was never answered kept every change since it started. Those engines refuse a save with such a step.

When a save is opened, a stop older than the folded changes is checked without its old map: its actor, trip, sites, clock and receipt still have to match, but not the roads at that time. Engines without this feature refuse a save that holds such a stop.
