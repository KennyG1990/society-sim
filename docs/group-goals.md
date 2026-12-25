# What a group works toward

People by a shore learn to sail, and people in the hills learn to smelt. With `planCapabilities`, a group picks its next goal from what its members know about the places around them. The same question serves a tribe, an ant hill between flowers or a company that enters a new town.

Check `capabilityLadderVersion: 1` on `behavior`. It also needs [queues](queues.md), which holds the capabilities. A world that doesn't use this keeps its saves unchanged. All numbers are whole numbers. The engine doesn't know what any of the names mean.

## An example

Ada lives in the camp and Bob in the hills, where there's ore. They're cold. Ada has heard that reed grows on the moor, but she isn't sure.

```jsonl
{"id":1,"op":"defineNeed","data":{"needId":"warmth","capacity":100,"decay":0}}
{"id":2,"op":"setupAutonomy","data":{"sites":[{"siteId":"camp","neighbors":["hills","moor"],"targets":[]},{"siteId":"hills","neighbors":["camp"],"targets":[],"attributes":{"ore":40}},{"siteId":"moor","neighbors":["camp"],"targets":[]}]}}
{"id":3,"op":"bindActor","data":{"hostKey":"ada","actorId":"ada","kind":"person","affiliations":["north"],"capabilities":["witness"]}}
{"id":4,"op":"bindActor","data":{"hostKey":"bob","actorId":"bob","kind":"person","affiliations":["north"]}}
{"id":5,"op":"addNeed","data":{"actorId":"ada","needId":"warmth","level":40}}
{"id":6,"op":"addNeed","data":{"actorId":"bob","needId":"warmth","level":80}}
{"id":7,"op":"enrollActor","data":{"actorId":"ada","home":"camp"}}
{"id":8,"op":"enrollActor","data":{"actorId":"bob","home":"hills"}}
{"id":9,"op":"defineCapability","data":{"eventId":"c1","tick":0,"capabilityId":"shelter"}}
{"id":10,"op":"defineCapability","data":{"eventId":"c2","tick":0,"capabilityId":"smelting"}}
{"id":11,"op":"defineCapability","data":{"eventId":"c3","tick":0,"capabilityId":"sailing"}}
{"id":12,"op":"defineLadder","data":{"capabilityId":"shelter","version":1,"serves":{"warmth":50},"ways":[{"wayId":"huts","effort":5}]}}
{"id":13,"op":"defineLadder","data":{"capabilityId":"smelting","version":1,"use":60,"ways":[{"wayId":"furnace","supplies":[{"kind":"ore","amount":20}],"capabilities":["shelter"],"distance":3}]}}
{"id":14,"op":"defineLadder","data":{"capabilityId":"sailing","version":1,"use":80,"ways":[{"wayId":"rafts","supplies":[{"kind":"reed","amount":10,"trade":90}]}]}}
{"id":15,"op":"advanceAutonomy","data":{"until":1,"budget":8,"batch":1}}
{"id":16,"op":"recordSocial","data":{"eventId":"s1","tick":1,"actorId":"ada","kind":"see","subject":"moor","predicate":"reed","value":"30","confidence":30}}
{"id":17,"op":"planCapabilities","data":{"affiliationId":"north","siteId":"camp"}}
{"id":18,"op":"setCapabilityGrant","data":{"eventId":"g1","tick":1,"grantId":"north-shelter","scope":"affiliation","scopeId":"north","capabilityId":"shelter"}}
{"id":19,"op":"planCapabilities","data":{"affiliationId":"north","siteId":"camp"}}
```

They build shelter first, because they're cold and because it opens smelting. Somebody should have a look at the moor before they think of sailing:

```json
{"affiliationId":"north","tick":1,"choice":"shelter","wayId":"huts","score":43,"reasons":[{"kind":"opens","id":"smelting","points":28},{"kind":"need","id":"warmth","points":20}],"reached":[],"steps":[{"capabilityId":"sailing","state":"blocked","wayId":"rafts","score":80,"missing":[{"kind":"supply","id":"reed","have":0,"need":10}],"advice":{"kind":"look","actorId":"ada","siteId":"moor"}},{"capabilityId":"shelter","state":"now","wayId":"huts","score":43,"missing":[]},{"capabilityId":"smelting","state":"next","wayId":"furnace","score":57,"missing":[{"kind":"capability","id":"shelter","have":0,"need":1}]}]}
```

After the host has reported that they have shelter, they go on with smelting:

```json
{"affiliationId":"north","tick":1,"choice":"smelting","wayId":"furnace","score":57,"reasons":[{"kind":"use","id":"smelting","points":60}],"reached":["shelter"],"steps":[{"capabilityId":"sailing","state":"blocked","wayId":"rafts","score":80,"missing":[{"kind":"supply","id":"reed","have":0,"need":10}],"advice":{"kind":"look","actorId":"ada","siteId":"moor"}},{"capabilityId":"smelting","state":"now","wayId":"furnace","score":57,"missing":[]}]}
```

`planCapabilities` is a question. It changes nothing, and the same world always gives the same answer. The host decides how the group works on its goal, and when it's reached. Then it says so with `setCapabilityGrant`. What a group has reached stays, even if a supply runs out later.

## What a place offers

Supplies are [attributes of a site](place-choices.md#what-a-place-is-like). Give them in `setupAutonomy`, or change them with `reviseHabitat` and `"kind":"measure"`.

**A group knows only what its members know**, and takes the newest of it for each place:

- What a member who is there sees now, and what others saw there at their last visit, as long as they remember it. Somebody on their way knows the place that they left as it was. If it changes in the tick in which they set off, what a member who is still there sees counts. Of two who set off in the same tick, the one with the lower ID counts.
- What a member believes from [reports](social.md): the `subject` is the site, the `predicate` is the supply and the `value` is a whole number, such as `"30"`. A report counts only if it's newer than the last visit.

Each member believes one amount for each place and supply. That's what they last reported themselves, however sure they were. If they've heard of a newer observation, or never reported on it themselves, it's the amount with the most confidence, and that also depends on how much they trust whoever told them.

The group builds on what a member believes only if its confidence is at least `sure`. What a member is less certain of takes nothing away from what others are sure of. If it's newer and speaks of more, it's worth a look, no more. That holds even if somebody else hears of less later.

Members are the actors with this `affiliationId`. Somebody who leaves or dies takes along what only they knew. Somebody who is away with a [caravan](network.md) doesn't count until they're back.

A place counts only if the members know a way to it from the group's `siteId`, and at least one of them can go all that way and may do something there. That depends on the [regions](regions.md) on the way and on what each member belongs to. If a border closes the short way to everybody who may work there, the group counts the longer one. Nobody sees a way that a border closes to them, so the group knows it only from somebody who could use it when they looked. A look says nothing about a way that a border hid at that moment, not even that it's gone, so for that way an older look by somebody else counts. That stays so when the border changes later. For this, saves of worlds with ladders and regions keep in each look what was hidden (`hidden`). Older engines can't open such a save. No answer of the engine shows it, because the person doesn't know that there's anything. Looks from a time without a ladder, or without a region that has places (also while the `regions` module was off), don't have it. The group judges those by today's borders, so until a member looks there again, it can miss a way that somebody remembers, or count on one that's gone.

## The ladder

`defineLadder` says what one capability is good for and how to get there. A new version replaces the old one.

| Field | Meaning |
| --- | --- |
| `use` | Points for having it. |
| `leanings` | Percent that a leaning of 100 adds to `use`. The average of the group counts. Leanings come from `setCharacter`. |
| `serves` | Points for each need, when it couldn't be more pressing. If the need is half filled, half of them count. The average of the members who have this need counts. |
| `ways` | Up to 16 ways to it. One is enough. |

Everything in a way is needed:

| Field | Meaning |
| --- | --- |
| `supplies` | `kind` and `amount`, and perhaps `trade`: what it costs to trade for what's missing. The amounts of several places add up, the nearest first. |
| `capabilities` | What the group must have reached before. The `prerequisites` in `defineCapability` always count too. |
| `facilities` | Kinds of [facility](queues.md) that belong to the group and are switched on. |
| `skills` | `domain` and `level`, from 1 to 1000. One member who is good enough will do. |
| `effort` | Points that this way costs. |
| `distance` | Points for each tick on the way to each supply. |

## The question

| Field | Meaning |
| --- | --- |
| `affiliationId`, `siteId` | The group, and where it starts from. |
| `sure` | How certain a member must be of what they believe, from 1 to 100. Usually 50. |
| `current`, `stay` | What the group is working toward, and how many points better something else must be. That keeps it from changing its mind all the time. If something else is exactly that much better, the lower ID wins. |

## The answer

`choice` and `wayId` are left out if nothing is possible now or nothing is worth its cost. `reasons` are up to three things that speak most for the choice:

- `use` is the points for having it, with the leanings.
- `need` is a need that it serves.
- `opens` is something that it makes possible. Half of what that would be worth counts.

`reached` lists what the group has, as in `evaluateCapabilities`: a grant with an `untilTick` ends when `advanceQueues` gets there. `steps` lists every other capability with a ladder, except those that are switched off:

| Field | Meaning |
| --- | --- |
| `state` | `now`, `next` or `blocked`. For `next`, the group lacks only capabilities that it could work toward now. |
| `wayId`, `score` | The best way at this moment, and what the capability is worth after its `effort` and `distance`. What a trade costs isn't taken off. |
| `missing` | What that way lacks: a `supply`, `capability`, `facility` or `skill`, with what they `have` and what they `need`. |
| `advice` | Only for `blocked`, see below. |

- `look`: of those who can get to `siteId` and may do something there, `actorId` has the shortest way. Either there's a report about a missing supply there that isn't certain enough, or it's the nearest place that nobody has seen.
- `trade`: only supplies are missing, all of them can be traded for, and it's still worth it.
- `without`: work toward something else.

If every way is blocked, `wayId` is the one that the group can do most about. A way with `look` or `trade` comes before one with `without`, and then one that lacks only supplies before one that lacks something else. After that, a report to check comes before a trade, and a trade before a place that nobody has seen. Of two that are still the same, the cheaper one wins, with what the trade costs, and then the lower ID.

If two goals score the same, the lower ID wins. Capabilities that only lead to each other are `blocked`.

The [limits](limits.md) are one ladder for each capability, 16 ways, 32 leanings and 32 needs for each ladder, and 16 supplies, capabilities, facilities and skills for each way.
