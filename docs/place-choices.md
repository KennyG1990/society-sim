# Choose a place

People who weigh places by the same rule all want the same one. With `choosePlace`, each person weighs them by their own character and takes one that's good enough for them. The same question serves every choice among places or offers: where to live, where a bird nests, which table a guest takes, which berth a captain asks for.

Check `placeChoiceVersion: 1` on `behavior`. A world that doesn't use this keeps its saves unchanged. All numbers are whole numbers. The engine doesn't know what any of the names mean.

## An example

Two friends look at three offers. Lena is calm, Max isn't.

```jsonl
{"id":1,"op":"bindActor","data":{"hostKey":"lena","actorId":"lena","kind":"person"}}
{"id":2,"op":"bindActor","data":{"hostKey":"max","actorId":"max","kind":"person"}}
{"id":3,"op":"defineRubric","data":{"rubricId":"settle","version":1,"limits":[{"attribute":"water","min":2}],"weights":[{"attribute":"quiet","points":10,"leanings":{"calm":150}},{"attribute":"view","points":8}],"distance":-5,"kinds":200}}
{"id":4,"op":"setCharacter","data":{"actorId":"lena","revision":1,"leanings":{"calm":80},"likings":{"wooded":60}}}
{"id":5,"op":"setCharacter","data":{"actorId":"max","revision":1,"leanings":{"calm":-90}}}
{"id":6,"op":"choosePlace","data":{"actorId":"lena","rubricId":"settle","options":[{"optionId":"glade","attributes":{"water":3,"quiet":70,"view":20},"kinds":["wooded"],"ticks":12},{"optionId":"harbor","attributes":{"water":5,"quiet":10,"view":60},"ticks":3},{"optionId":"peak","attributes":{"water":0,"quiet":90,"view":99},"ticks":20}]}}
{"id":7,"op":"choosePlace","data":{"actorId":"max","rubricId":"settle","options":[{"optionId":"glade","attributes":{"water":3,"quiet":70,"view":20},"kinds":["wooded"],"ticks":12},{"optionId":"harbor","attributes":{"water":5,"quiet":10,"view":60},"ticks":3},{"optionId":"peak","attributes":{"water":0,"quiet":90,"view":99},"ticks":20}]}}
```

Nobody takes the peak, because it has no water. Lena takes the glade and Max the harbor:

```json
{"actorId":"lena","rubricId":"settle","tick":0,"choice":"glade","score":1760,"known":3,"allowed":2,"looked":2,"reasons":[{"kind":"attribute","id":"quiet","points":660},{"kind":"kind","id":"wooded","points":60}]}
{"actorId":"max","rubricId":"settle","tick":0,"choice":"harbor","score":430,"known":3,"allowed":2,"looked":2,"reasons":[{"kind":"attribute","id":"view","points":160},{"kind":"attribute","id":"quiet","points":105},{"kind":"distance","id":"ticks","points":22}]}
```

`choosePlace` is a question. It changes nothing, and the same world always gives the same answer. What happens next is up to the host, which can send the person there or let them talk about it.

## What a place is like

Describe a site with attributes. Give them in `setupAutonomy`, or change them later with `reviseHabitat`:

- `"kind":"measure"` sets one: `other` is its ID and `value` a number from -1,000,000 to 1,000,000.
- `"kind":"unmeasure"` removes one.

A site can have 32. **People know only what they saw.** They choose among the sites that they remember and can reach, with the numbers from their last visit. They see the place where they are as it is now, until they set off. If a number changes while they're away or on their way, they find out when they come back.

The [tags](autonomy-rules.md) of a site say which kinds of place it is.

If the places aren't on the map, or the person doesn't need to have seen them, name them as `options`. Each one has an `optionId` and can have `attributes`, `kinds`, `peers` (who is there) and `ticks` (how far it is). With `siteIds`, the person looks only at those sites, but they still have to know them. An empty list, of sites or options, leaves nothing to choose from.

## How places relate

One can see the road from the hill. The forge keeps the house next door awake. Say what one place is to another with a relation:

```jsonl
{"id":1,"op":"reviseHabitat","data":{"revision":1,"kind":"relate","siteId":"hill","other":"road","relation":"sees","value":800}}
{"id":2,"op":"reviseHabitat","data":{"revision":2,"kind":"relate","siteId":"forge","other":"lot-b","relation":"noise","value":700}}
{"id":3,"op":"knownRelations","data":{"actorId":"ada","siteIds":["road"]}}
```

Check `placeRelationVersion: 1` on `behavior`. The name is yours, and the engine doesn't know what it means. The value goes from 1 to 1,000, and 0 takes the relation away. It goes from `siteId` to `other`, and the other way round is another one. Your game works out what can be seen or heard from where, and reports what changes, for example when somebody builds a wall. In `setupAutonomy`, a site can have `relations`, each with `relation`, `other` and `value`. Name each of them once, at the site it goes out from. A site can have 128, and both ends count.

**Who knows it:** whoever has been at one of the two places, as it was then. If somebody has been at both, the later visit counts. Where they are, they see changes at once. A border that keeps people from going there doesn't keep them from seeing or hearing something. If nothing can be seen or heard any more, report 0. `knownRelations` says what somebody knows about up to 64 sites, and from which tick that is.

Two places without a relation count as 0 for whoever has been at one of them. So report only what matters. People remember the relations of each place they've been to, so that also keeps the save small. When a site is retired, everything that relates to it goes as well. Whoever hasn't been back still remembers it.

An option can have `relations` too. With `"incoming":true`, one goes from the other place to the option:

```json
{"optionId":"lot-b","relations":[{"relation":"noise","other":"forge","value":700,"incoming":true}]}
```

And `ways` say how many ticks it is from the option to another one, or to a site. A way takes as long in both directions. From there on, people know the rest themselves: if the lot is 2 ticks from the camp and they remember that it's 4 from the camp to the well, the well is 6 away. An option has up to 64 ways.

## The rubric

`defineRubric` says what counts. A new version replaces the old one.

| Field | Meaning |
| --- | --- |
| `limits` | `min`, `max` or both for an attribute. They are the same for everybody. A place whose attribute the person doesn't know fails. |
| `weights` | `points` for each unit of an attribute. An unknown attribute counts nothing. |
| `relations` | What counts about how a place relates to others, see below. |
| `ways` | What counts about how far it is from a place to others, see below. |
| `distance` | Points for each tick on the way from where they are now, usually below zero. |
| `peers` | Points for somebody at the place whose affinity is 100. Below zero, affinity works the other way round. |
| `kinds` | Points for a kind of place that the person likes with 100. |
| `chance` | How far a person's own chance can move a place up or down. |
| `enough` | When somebody stops looking, see below. |

Two things can change a weight for one person:

- `leanings` give percent for a leaning of 100. With `"calm":150`, somebody with 100 counts quiet two and a half times, somebody with 0 counts it once, and somebody with -100 counts it against the place.
- `family` is an activity family. The person's [inclination and experiences](inclinations.md) with it make the weight larger or smaller.

**Relations** name one with `relation`. Each needs `points` for one unit, or a `min` or `max` from 0 to 1,000 that the place has to keep to. `leanings` work as they do for an attribute. With `"incoming":true` it's the one that comes from the other place, such as the noise that arrives here. Which other places count can be narrowed down to one of these:

- `siteId`: only this place.
- `kind`: only places of this kind. They know the kind of a site if they've been there and still remember it. Another option in the same question has the `kinds` that you give it, unless they remember a site with the same ID. A place whose kind they don't know doesn't count, even if they know how it relates to this one.
- `peers`: only the homes of people they like, as far as they know where that is.

Of all those places, the one with the highest value counts. So somebody who wants to sleep looks for a place without a loud workshop, and somebody who keeps watch for one from which the road can be seen:

```jsonl
{"id":4,"op":"defineRubric","data":{"rubricId":"sleep","version":1,"relations":[{"relation":"noise","incoming":true,"kind":"workshop","points":-2,"max":600}]}}
{"id":5,"op":"defineRubric","data":{"rubricId":"watch","version":1,"relations":[{"relation":"sees","siteId":"road","points":3,"min":300}]}}
```

**Ways** say how far it may be from the place to others, and what each tick is worth. Each needs one of `siteId`, `kind` or `peers`, which mean the same as above, and `points` for one tick, or a `min` or `max` from 0 to 1,000 ticks. `leanings` work here too. The nearest place counts, and a place is never its own neighbour: somebody who wants a well nearby looks for another one, even if the place is a well itself.

People go by the roads that they remember, in the direction away from the place. They never go over a border that's closed to them, or over a place that they know is gone. The ways that you give with an option always count. If they don't know a way, or don't know any such place, it counts as 1,000 ticks. This one wants to live close to a well and to friends, and not right at a smelly pit:

```jsonl
{"id":6,"op":"defineRubric","data":{"rubricId":"near","version":1,"ways":[{"kind":"well","points":-10,"max":20},{"peers":true,"points":-2},{"kind":"smelly","min":5}]}}
```

Check `placePlanVersion: 1` on `behavior` for ways, and for [planning several places together](place-plans.md).

**Peers** live where `reportHome` says, or else where they were enrolled. The affinity comes from the [relationships](social.md) that the engine keeps. Nobody follows somebody they believe to have died or left, and that goes for the `peers` of an option, too.

**News** about where somebody lives travels with people. Whoever is with a person or at their home sees them move, die or leave. Nobody sees what happens to a person who is on the way, except at their home. Everybody else goes by what they heard last, until one of these happens:

- They get to the new home, or to the old one. An empty home only tells them that the person doesn't live there any more. It doesn't say where they went, or whether they're alive.
- They meet that person, or they're at the same place as somebody who has a [relationship](social.md) with that person, too, and knows more, or `recordSocial` records something between the two (except for `bond`, `courier` and `expose`), or [time together](relations.md#time-together) counts for them. The newest news wins.
- They [mourn](affect.md) a person who has really died or left, inherit from them, or travel in the same caravan. Then they know at once, wherever they are.

Apart from that, whoever is asleep or on the way hears nothing until they wake up or arrive. Whoever hears of something tells the others at the same place. Only those who have a relationship with a person remember where that person lives, so only they tell it later on. But whoever mourns or inherits and is awake tells those around them right away, even without one.

Everybody knows where people were enrolled. Somebody who gets to know a person only from afar, for example because they expose a lie of theirs, knows no more than that. If that person wasn't on the map yet, they know of no home.

All this goes on as long as `social` and `behavior` are on and a rubric has `peers`, also in one of its relations or ways. What happens at other times, everybody knows at once, except for those who hadn't heard of something earlier. A save has one entry for each pair of a person and somebody they know but haven't heard the latest about.

**Chance** depends on the world, the person, the rubric and the place. It stays the same however often somebody asks.

## Good enough

Without `enough`, people compare every place that they know. With it, they stop at the first one that reaches their mark. If none does, they take the best of those they looked at.

```json
{"least":500,"most":2000,"fewest":2,"mostPlaces":12,"patience":"patient"}
```

`least` and `fewest` hold for somebody in a hurry, `most` and `mostPlaces` for somebody with all the time in the world. The leaning named in `patience` says where between the two a person is. Without it, everybody is in the middle. The `urgency` of the question, from 0 to 100, moves them toward the hurried end.

People think of near places first. With `chance`, everybody gets a slightly different order.

## Who somebody is

`setCharacter` gives a person's `leanings` from -100 to 100. Later revisions can change them. The first revision can also hold:

- `likings` for kinds of place, from -100 to 100.
- `parents`: a child begins with the average of what the parents like at that moment, or liked when they died or left for good. A liking that the host gives goes first.
- `upbringing`: how strongly places shape the person. Until the tick `until`, each tick counts `weight` times. After `settle` counted ticks, places weigh as much as what the person began with.

`reportHome` says since when a person lives where, and which `kinds` of place that is. Leave out `siteId` if they live somewhere else or nowhere. The engine works out the likings from the length of each stay, so it doesn't matter how often anybody asks. A place stops shaping somebody when they die, retire or leave for good. If they move away with `recordLifecycle` (`migrate`), the last report counts until there's a new one. Without `upbringing`, places leave no trace.

`characterStatus` returns the leanings, the likings at this moment and the home.

## The answer

| Field | Meaning |
| --- | --- |
| `choice`, `score` | Left out if there's no place. Then `blocker` says why: `unknown` (they know none) or `limits` (none fits). |
| `known`, `allowed`, `looked` | How many places the person knows and can reach, how many are within the limits, and how many they compared. |
| `mark` | What this person asked of a place. Only with `enough`. |
| `reasons` | Up to three things that speak most for the choice, compared with the average of the places they looked at. If they looked at only one, it's what speaks most for that place itself. That somebody they don't like lives elsewhere can be one. Chance is never one. A relation is `relationTo` or `relationFrom`. A way is `waySite`, `wayKind` or `wayPeers`. `other` says with which place, unless what speaks for the choice is that nothing of it counts there. If several places count, it's the one that counts most in the same direction as all of them together. |
| `places` | With `"explain":true`, every place that they looked at with all its parts. |

If two places score the same, the lower ID wins.

The [limits](limits.md) are 256 rubrics, 32 attributes and 128 relations per site, and 64 likings per person. An answer looks at up to 256 options. A rubric has up to 32 relations and 32 ways.
