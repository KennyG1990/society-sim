# How people choose

People don't work out what's best to the last point. They see what's about as good and about as near, and take the one of those that they like. So thirty people in the same village live different lives, even if they all need the same.

Check `judgmentVersion: 1` on `behavior`. New worlds work like this from the start. A save from before goes on exactly as it was.

## What they do

- **They like some things more than others.** Everybody has favourites, for what they do and for where they do it. It has nothing to do with what it's good for.
- **Favourites only decide between things that are about the same.** That's when one is worth at most 15 % less than the best, and it takes at most half as long again with the way there. What's clearly better or clearly nearer still wins, and nobody walks for the same thing that they have right here.
- **The more urgent it is, the less picky they are.** With half of a need left, the 15 % become 7.5 %. With nothing left, they take what's best. The same goes while they're in danger themselves, and if the way there is dangerous.
- **Everybody gets up at a moment of their own.** Each need bothers somebody up to a tenth earlier or later than the `threshold` you enroll them with. So at 70 that's from 63 to 77, and at 10 from 9 to 11. At 100 it's always. If a [long activity](sustained-activities.md) ends between your number and their own (`stopThreshold`), they don't want more than it gives them. `autonomyStatus` still says the number that you've set.
- **They look around in different directions.** If they need something and don't know where to find it, everybody begins with another place that they've never seen, as long as it's at most half as far again as the nearest and there's no danger on the way. They go all the way there before they choose again, unless it turns out to be much farther, or there's danger on the way.
- **They stay with what they've set off for,** as long as it's still about as good as anything else.
- **What works becomes a habit.** Each success makes the same thing worth more to them next time. So people who begin differently go on differently.

It's the same for what they need, for what they do in their free time, and for `chooseAction`. When they [plan a village](place-plans.md#it-looks-like-people-built-it), some things go a few steps from where the best plan has them, to where somebody likes it.

## Where everybody still does the same

If nothing else makes a difference between them, people still choose alike here:

- which bed they take, or any other [long activity](sustained-activities.md) of two that are equally good,
- where they look around in their free time (`allowExplore`), or for a place to keep a promise,
- how they go about an [ambition](deliberation.md).

## What stays exact

- The worth of everything. `score` says the same as before, and only the choice between similar ones is up to them.
- Promises, orders and agreements. How important something is counts in full.
- Whatever decides about life and death. With nothing left, and while they're in danger, they take the best and look at the nearest place.

## It's no chance

The same world always gives the same lives, in steps of any size and after opening a save. What somebody likes depends on the world, their `actorId` and the thing. In a world with another name, or with another ID, it's another person.

## Switch it on or off

`judgment` in the manifest says how people choose:

| Value | Meaning |
| --- | --- |
| left out | `own` in a new world. An existing one goes on as it was. |
| `"own"` | Everybody has an eye of their own, from now on also in a world from before. |
| `"exact"` | Everybody weighs everything alike, as before `judgmentVersion` 1. Two people in the same situation do the same thing at the same moment. |

```json
{
  "version": 1,
  "world": "valley",
  "provides": ["actorIds", "opportunities", "actionOutcomes"],
  "enable": ["identity", "behavior"],
  "judgment": "exact"
}
```

If your tests expect a certain choice between two things that are nearly alike, give them `"exact"`. For the game itself, `own` looks more like people.
