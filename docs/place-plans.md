# Plan several places together

Whoever builds one thing after the other takes the best place each time, and what comes later has to make do. With `planPlaces`, people think of everything at once: the well goes where the homes around it will be, the forge where it disturbs nobody, and a place stays free for the house that comes in a few years. It works for a village, a camp, a market, a harbor, or the furniture in a room.

Check `placePlanVersion: 1` on `behavior`. It uses the same rubrics as [`choosePlace`](place-choices.md). The engine doesn't know what any of the names mean.

## An example

Six places lie in a row, one tick apart. A forge can be heard at the places next to it. Homes want to be near the well and not next to a forge. The forge wants to be near the well too.

```jsonl
{"id":1,"op":"bindActor","data":{"hostKey":"ada","actorId":"ada","kind":"person"}}
{"id":2,"op":"defineRubric","data":{"rubricId":"home","version":1,"ways":[{"kind":"well","points":-10}],"relations":[{"relation":"noise","incoming":true,"kind":"forge","max":300}]}}
{"id":3,"op":"defineRubric","data":{"rubricId":"forge","version":1,"ways":[{"kind":"well","points":-5}]}}
{"id":4,"op":"planPlaces","data":{"actorIds":["ada"],"things":[{"thingId":"forge","rubricId":"forge"},{"thingId":"home","rubricId":"home","count":2,"later":1},{"thingId":"well"}],"spots":[{"optionId":"p1","ways":[{"other":"p2","ticks":1}],"relations":[{"relation":"noise","other":"p2","value":500},{"relation":"noise","other":"p2","value":500,"incoming":true}]},{"optionId":"p2","ways":[{"other":"p3","ticks":1}],"relations":[{"relation":"noise","other":"p3","value":500},{"relation":"noise","other":"p3","value":500,"incoming":true}]},{"optionId":"p3","ways":[{"other":"p4","ticks":1}],"relations":[{"relation":"noise","other":"p4","value":500},{"relation":"noise","other":"p4","value":500,"incoming":true}]},{"optionId":"p4","ways":[{"other":"p5","ticks":1}],"relations":[{"relation":"noise","other":"p5","value":500},{"relation":"noise","other":"p5","value":500,"incoming":true}]},{"optionId":"p5","ways":[{"other":"p6","ticks":1}],"relations":[{"relation":"noise","other":"p6","value":500},{"relation":"noise","other":"p6","value":500,"incoming":true}]},{"optionId":"p6"}]}}
```

The well goes into the middle and the homes to both sides of it. The forge is at the end, and the place next to it stays empty:

```json
{"actorIds":["ada"],"tick":0,"score":-55,"things":[{"thingId":"forge","optionId":"p6","reasons":[],"score":-15},{"thingId":"home","optionId":"p2","reasons":[{"kind":"wayKind","id":"well","points":5,"other":"p3"}],"score":-10},{"thingId":"home","optionId":"p4","reasons":[{"kind":"wayKind","id":"well","points":5,"other":"p3"}],"score":-10},{"thingId":"home","optionId":"p1","reasons":[],"score":-20,"later":true},{"thingId":"well","optionId":"p3","reasons":[],"score":0}]}
```

`planPlaces` is a question. It changes nothing, and the same world always gives the same answer. The host decides what gets built and when.

## The question

| Field | Meaning |
| --- | --- |
| `actorIds` | Who plans it together, up to 16. Everybody counts the same. Their [character](place-choices.md) shapes the plan, so other founders get another village on the same land. |
| `things` | What needs a place, up to 32 different things and 64 in all. Their rubrics can ask about up to 64 different relations. |
| `spots` | Where something can go, up to 512. They look like the options of `choosePlace`, and `blocks` can name others that can't be used at the same time. |
| `stands` | What stands there already, each with `thingId` and `optionId`. It has to be one of the `things`, with a `count` of 0 if you need no more of it. |
| `explain` | With `true`, the answer lists everything that counts for each place in `parts`. |

**A thing** has these fields:

- `thingId`: your name for it. For the rubrics of the others, that's a kind, such as `"kind":"well"` above.
- `rubricId`: how its places are compared. Without one, every place will do.
- `kinds`: what else it is, such as `workshop`. That and the `thingId` also count as kinds of the place itself once it's there. So whoever likes gardens likes the place of a planned garden, wherever it goes.
- `count`: how many of them, 1 if left out.
- `later`: how many more there may be one day. A place is kept free for them.

**Spots** relate to each other as [sites](place-choices.md) do. With `relations` you say what would be heard, seen or smelled from where if something was there. It only counts once there's something that a rubric asks about. That can be what the plan puts there, a spot that is of this kind by itself, or one that the rubric names with `siteId`. If the hill sees the road, the road is seen from the hill, so say it once, on either side. With `ways` you say how far it is. They can lead over places where nothing can be built, such as a bridge.

A spot can have `kinds` of its own. A place at the river can count as a well, whatever gets built there.

## What counts

Each thing goes by its own rubric, with everything else where the plan puts it. That's the same as if somebody asked `choosePlace` about this one place after everything had been built. The score of the plan is the sum of all of them, with what stands there already.

- **What helps one can harm another.** If the forge has no rule about homes, it still keeps away from them, because the homes would have to suffer for it.
- **A limit is a limit.** Nothing gets a place where it would break its own limits or those of something else. Only a limit that's broken already by what stands there doesn't keep others from anything.
- **What comes later counts as much as what comes now,** so the well stands where it will be good for the later homes too. But that never leaves more of what's needed now without a place. Which of them gets none can change.
- **A place for each is better than the best place for one.** If something in the middle would take up the room of two, it goes to the side. When there's hardly any room left, they can still miss a way to fit everything in.
- **Keep the points small.** Beyond a quadrillion (10^15) for one spot, the plan sees no difference any more.
- **People only plan with what you tell them** about the spots. How far it is from a spot to a site that they know is up to you as well.

Things get their places one after the other. Then they move, swap, and make way for each other as long as the whole gets better. That's a good plan, but not always the best there is. On small pieces of land where every plan could be tried, it was the best one in 95 of 99 cases.

They don't go on forever. A village with 60 buildings on 480 spots takes about half a second. With as many spots, things and rules as a question can have, they stop looking for something better at some point, and it takes a few seconds.

## It looks like people built it

Nobody builds a village exactly as planned. [People](judgment.md) know roughly where everything goes, and then they put it where they like it. So once there's a good plan, each thing can still move a few steps:

- It only goes to a free spot that one of the `ways` leads to directly from where the plan had it. Without `ways` nothing moves.
- It only goes there if that's about as good. It may lose 12 % of what the best spot has ahead of an ordinary one.
- No limit is broken for it.
- Everybody in `actorIds` has a say, one after the other. Another founder mostly means another village on the same land, and the same founders always give the same answer.

It's still a plan. On 289 of 300 pieces of land, the village was better than one where each thing got its place without a thought for the next. The daily ways were a quarter shorter, and 11 homes had noise or smoke instead of 51.

With `"judgment": "exact"` in the manifest, everything stays where the plan puts it. If two places are equally good there, the order of your lists decides, never a name.

**Don't put the spots on a grid.** A village can only look as natural as the places it can choose from. Spread them freely, about half a building apart, and say with `blocks` which of them are too close to each other. On open land like that, about a third of the things move a few steps.

## The answer

| Field | Meaning |
| --- | --- |
| `score` | Of everything together, for the average of those who plan. |
| `things` | One entry for each thing that needs a place, in the order of the question. Of the same thing, those that are needed now come first and get the better places. |
| `optionId` | Where it goes. Left out if there's no place for it. |
| `blocker` | Why there's none: `room` if everything that would do is taken, or else `limits`. |
| `score` of a thing | What this place counts for it, for the average of those who plan. |
| `reasons` | Up to three things that speak most for this place, compared with the average of it and the places that are still free and would do. Limits about other things in the plan don't matter for that. |
| `later` | `true` for what may come one day. |

## What to do with it

- **Build step by step.** Ask again after something has been built, with everything that's there in `stands`. What stands stays, and the rest fits in around it.
- **Leave room for taste.** The plan says where the homes go. Who moves into which one is a question for [`choosePlace`](place-choices.md), with the planned places as options.
- **Give each kind of neighbor a rule,** or people won't care about it. A village without a rule about ways can end up all over the land, and one without a rule about noise with its forge in the middle.
