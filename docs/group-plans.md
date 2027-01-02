# What a group lacks

Two people who share a camp don't work through a fixed list. They see that there's hardly anything left to eat and put off building until there's enough again. With `setGroupPlan`, a group knows what it wants to have enough of, and picks one project at a time from what the game offers. The same works for a village, a nest or a crew.

Check `groupPlanVersion` on `behavior`: 1 if a group can decide, and 2 if its members can also do the work by themselves. A world that doesn't use this keeps its saves unchanged. All numbers are whole numbers. The engine doesn't know what any of the names mean.

Either the game lets the members do the work, or [they set off by themselves](#who-does-the-work). In both cases the game says what comes of it.

## An example

Ada and Bob belong to the north. Everybody should have three meals and a place to sleep, and one meal each is the least that's safe.

```jsonl
{"id":1,"op":"defineNeed","data":{"needId":"rest","capacity":100,"decay":0}}
{"id":2,"op":"setupAutonomy","data":{"sites":[{"siteId":"camp","neighbors":[],"targets":[],"attributes":{"meals":6,"places":1}}]}}
{"id":3,"op":"bindActor","data":{"hostKey":"ada","actorId":"ada","kind":"person","affiliations":["north"]}}
{"id":4,"op":"bindActor","data":{"hostKey":"bob","actorId":"bob","kind":"person","affiliations":["north"]}}
{"id":5,"op":"addNeed","data":{"actorId":"ada","needId":"rest","level":100}}
{"id":6,"op":"addNeed","data":{"actorId":"bob","needId":"rest","level":100}}
{"id":7,"op":"enrollActor","data":{"actorId":"ada","home":"camp"}}
{"id":8,"op":"enrollActor","data":{"actorId":"bob","home":"camp"}}
{"id":9,"op":"setGroupPlan","data":{"affiliationId":"north","revision":1,"siteId":"camp","lacks":[{"lackId":"food","attribute":"meals","each":3,"safeEach":1,"points":90},{"lackId":"rest","attribute":"places","each":1,"points":60}]}}
{"id":10,"op":"offerProject","data":{"affiliationId":"north","projectId":"gather","revision":1,"closes":["food"]}}
{"id":11,"op":"offerProject","data":{"affiliationId":"north","projectId":"more-places","revision":1,"closes":["rest"],"effort":5}}
{"id":12,"op":"advanceAutonomy","data":{"until":10,"budget":8,"batch":1}}
{"id":13,"op":"groupPlanStatus","data":{"affiliationId":"north"}}
{"id":14,"op":"reviseHabitat","data":{"revision":1,"kind":"measure","siteId":"camp","other":"meals","value":1}}
{"id":15,"op":"groupPlanStatus","data":{"affiliationId":"north"}}
```

There's enough to eat, so they make another place to sleep:

```json
{"affiliationId":"north","tick":10,"members":2,"choice":"more-places","reasons":[{"kind":"lack","id":"rest","points":30}],"lacks":[{"lackId":"food","have":6,"enough":6,"points":0},{"lackId":"rest","have":1,"enough":2,"points":30}],"projects":[{"projectId":"gather","revision":1,"state":"open","score":0},{"projectId":"more-places","revision":1,"state":"chosen","score":25}]}
```

Then there's only one meal left. That's less than what's safe, so building has to wait:

```json
{"affiliationId":"north","tick":10,"members":2,"choice":"gather","reasons":[{"kind":"lack","id":"food","points":75}],"lacks":[{"lackId":"food","have":1,"enough":6,"points":75,"pressing":true},{"lackId":"rest","have":1,"enough":2,"points":30}],"projects":[{"projectId":"gather","revision":1,"state":"chosen","score":75},{"projectId":"more-places","revision":1,"state":"waiting","score":25,"because":{"kind":"lack","id":"food"}}]}
```

It goes on once there are six meals again, not already with two.

## The plan

`setGroupPlan` says what counts for a group. A new revision replaces the whole plan. The projects stay.

| Field | Meaning |
| --- | --- |
| `affiliationId` | The group. Its members are the actors with this [affiliation](actor-identity.md). Whoever has died, left or been retired doesn't count, and neither does somebody who's away with a [caravan](network.md). |
| `siteId` | Where the group lives. What there is, is an [attribute](place-choices.md#what-a-place-is-like) of this site. |
| `lacks` | Up to 16 things that they want to have enough of. |
| `stay` | They leave the project that they're working on if something else is more than this many points better. If there's no `stay`, they finish it first. |

For each lack:

| Field | Meaning |
| --- | --- |
| `lackId`, `attribute` | Its name, and the attribute of the site that says how much there is. |
| `enough`, `each` | How much is enough: `enough` in any case, and `each` more for every member. If nobody is left, nothing is missing. |
| `safe`, `safeEach` | With less than this, the lack is pressing. It stays pressing until there's enough, or until a new plan names another site or another attribute for it. |
| `points` | What it counts when all of it is missing. If half is missing, half of them count. They're rounded down, so if only a little is missing, it can count nothing. |
| `leanings` | Percent that a leaning of 100 adds to the points. The average of the group counts. Leanings come from `setCharacter`. |

**A group knows only what its members have seen.** A member who's at the site sees a new number at once. If nobody is there, the last number that somebody saw counts until a member looks around there again. Whoever is away with a caravan doesn't see it. A number that nobody has seen, or that the game doesn't measure, is unknown. That isn't a lack.

With a new plan they also ask each other what they remember of the site, as far back as `retention` goes. What was seen last counts. That way they learn what somebody saw before joining them. A member who's there right now knows best. If nobody is, what the group knew already comes first in the same tick, and then what the member with the lower ID saw.

## The projects

`offerProject` says what the group could do. `closes` names up to 16 lacks of the plan, and `effort` is what it costs in points.

The group picks one project at a time:

1. One for a pressing lack comes before all others.
2. Then the one that they're working on, or with `stay` one that scores more than that much better. The effort of what they're working on doesn't count here any more.
3. Then one that they've begun and put aside. With `stay`, it gets that many points more for this.
4. Then the one with the highest score.
5. If two score the same, the one that they've begun, and then the lower ID.

The score is the points of all lacks that it closes, minus the effort. If nothing that it closes is missing, the score is 0. How it went so far counts by the same [formula](autonomy-rules.md#plans-and-experience) as for an action: 2 × (wins + 1) / (wins + losses + 2). With a score of 0 or less they don't begin with it. But once they've begun, they go on until nothing that it closes is missing. If something else comes first in the meantime, they come back to it. It needs a score above 0 again only when there has been enough, or when a new plan has named none of the lacks that it closes. That nobody is in the group for a while, or that nobody knows how much there is, isn't enough yet. Whoever is there after that goes on with it, too.

They begin with a project at the next `advanceAutonomy`. Until then, you can offer as many as you like in any order. A new revision changes a project, and they go on with it if they've begun. Give a finished project a new revision to offer it again.

`reportProject` says how it went. Send the revision of the offer and the current tick:

| `outcome` | What it does |
| --- | --- |
| `done` | It's over, and counts as a win. |
| `failed` | It's over, and counts as a loss. |
| `refused` | It's over, and counts as nothing, because nobody tried. |

Wins and losses belong to the `projectId`, so they stay when you offer it again. `reason` can say why, as an ID of your own. The game has to change the attribute itself: `done` doesn't fill a lack.

## Who does the work

Without an `actionId`, that's up to the game. It lets the members work as it likes and reports how it went.

With one, they set off by themselves. The action is one share of the work, for example putting up one wall. Each worker gets a [commitment](commitments.md) for it, one share in every `within` ticks, for as long as the group works on the project. In between they eat and sleep. If they're hungry or in danger, that counts as for any other commitment.

Work for a group can wait. Before somebody begins a share, they think through what else they've taken on: their next eight [agreements](agreements.md) and their next eight other commitments, now and later, all of them together.

* If the share would cost them an agreement, they don't begin it, even if there's no time left for it after that.
* If it would cost them any other commitment, they don't begin it as long as there's still time for the share afterwards. If there isn't, they do what's worth more to them, as with any two commitments.
* If they'd be in time for everything, they begin with what's worth more to them.

What they've only been told the place of, or still have to look for, counts as well. If something opens later and they don't know where, they want to be at home by then, as long as there's a place left where they haven't looked. A share that only opens later never keeps them from an agreement. It keeps them from anything else only if it's worth more to them and they'd really begin it by these rules. Of two shares for different groups, the one that's worth more comes first.

These lines go on with the example above. The camp has a plot now, and the game offers the sleeping places in a new version:

```jsonl
{"id":16,"op":"defineNeed","data":{"needId":"purpose","capacity":100,"decay":0}}
{"id":17,"op":"addNeed","data":{"actorId":"ada","needId":"purpose","level":100}}
{"id":18,"op":"addNeed","data":{"actorId":"bob","needId":"purpose","level":100}}
{"id":19,"op":"defineResource","data":{"resourceId":"room","capacity":1000}}
{"id":20,"op":"defineAction","data":{"actionId":"raise","version":1,"resourceId":"room","units":1,"duration":3,"effects":[{"needId":"purpose","delta":1}]}}
{"id":21,"op":"supplyTarget","data":{"targetId":"plot","resourceId":"room","units":900,"revision":1}}
{"id":22,"op":"reviseHabitat","data":{"revision":2,"kind":"attach","siteId":"camp","other":"plot"}}
{"id":23,"op":"offerProject","data":{"affiliationId":"north","projectId":"more-places","revision":2,"closes":["rest"],"effort":5,"actionId":"raise","targetId":"plot","within":10}}
{"id":24,"op":"reviseHabitat","data":{"revision":3,"kind":"measure","siteId":"camp","other":"meals","value":6}}
{"id":25,"op":"advanceAutonomy","data":{"until":30,"budget":64,"batch":2}}
{"id":26,"op":"groupPlanStatus","data":{"affiliationId":"north"}}
```

There's enough to eat, so Ada and Bob both build:

```json
{"affiliationId":"north","tick":30,"members":2,"choice":"more-places","reasons":[{"kind":"lack","id":"rest","points":30}],"lacks":[{"lackId":"food","have":6,"enough":6,"points":0},{"lackId":"rest","have":1,"enough":2,"points":30}],"projects":[{"projectId":"gather","revision":1,"state":"open","score":0},{"projectId":"more-places","revision":2,"state":"chosen","score":25,"workers":["ada","bob"]}]}
```

`advanceAutonomy` tells about every share, as for any other action. The game counts them. Once there's another place to sleep, it says so with `measure`, and with `reportProject` that the project is done.

| Field of `offerProject` | Meaning |
| --- | --- |
| `actionId`, `targetId` | What a worker does, and where. They need every need that it changes. It doesn't have to do them any good: with `effects: []` it's only work. |
| `within` | Each worker does one share in so many ticks, at least as many as it takes. Leave time for the way. |
| `most` | No more than so many work on it at once. |
| `family` | The kind of work. Whoever [likes](inclinations.md) it is asked first. |
| `skill` | The [skill](skills-crews.md) that helps with it. Whoever is good at it or has a talent for it is asked first. |

| Field of `setGroupPlan` | Meaning |
| --- | --- |
| `workers` | How many work at once: `percent` of the members, rounded up, but at least `least`. Without it, everybody who can. |
| `importance` | How important a share is to them, from 1 to 100. 50 if you leave it out. |
| `pressingImportance` | The same as long as the project closes a pressing lack. Without it, it's the `importance`. |

- **Who can work:** members who are enrolled, have the needs that the action changes and the tag that it requires, and are [old enough](terminal-actors.md). Nobody can who has promised too much else already.
- **Who's asked first:** the product of skill, talent and liking decides, and then the lower ID. That only sorts. If there are only two, both work, even if neither of them likes it.
- **They stay on it** until the project waits or is over, or until they can't go on. Then somebody else is asked. If there's nobody, the others go on alone, and nobody is asked again before something changes about who could work.
- **If fewer are enough,** because the group has shrunk or you say so, those who suit it least stop.
- **If the project has to wait,** nobody works on it any more. Whoever has begun a share still finishes it.
- **If it `failed`,** everybody who was still working on it likes this `family` a little less.

### When the work is too much

- **Leave them time.** With an `importance` near 100 and a `within` that a share and the way nearly fill, some people work until they drop. In 97 random households that got by on their own, hardly anybody ever ran out of food or sleep without work for the group. With an `importance` of 50 they had none left for 1 % of the time, and with 100 for 15 %. Any other commitment with the same numbers does that, too.
- **One share can count twice.** If somebody belongs to two groups whose projects have the same action at the same target, each share counts for both.

The commitment has the `projectId` and shows up in `autonomyStatus.actor.goals`. It belongs to the group: `setCommitment` can't change it.

## The answer

`groupPlanStatus` is a question and changes nothing. In the [delta feed](host-ergonomics.md), `groupChoice` tells each time that a group chooses something else: `subjectId` is the group and `referenceId` the project, or nothing if there's none.

| Field | Meaning |
| --- | --- |
| `choice`, `reasons` | The project, and up to three lacks that speak most for it. |
| `lacks` | What they `have` as far as they know, what's `enough`, what it counts now, and whether it's `pressing`. |
| `projects` | All of them with their `score`, `wins` and `losses`, and who works on them by themselves (`workers`). |

The `state` of a project is `chosen`, `open`, `waiting` or how it ended. `waiting` means that they've begun and put it aside. `because` says why:

- `lack`: the lack with this `id` is pressing.
- `project`: the project with this `id` comes first.
- `enough`: nothing that it's for is missing.
- `effort`: there has been enough in the meantime, or a plan without the lacks that it closes. Something is missing again, but with this score it isn't worth going back to.

The [limits](limits.md) are 1,024 groups with a plan and 64 projects for each group. Projects that are over count as well, because the group remembers how they went. Plans are in the save, so older engines can't open a save with one.
