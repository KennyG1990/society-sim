# Creatures that find out what's good for them

Normally everybody knows what every action does for them, even if they've never done it. With `learns` they don't. You say what a creature needs, what it can do and what things look like. What helps it, it has to find out.

Take a moth. It gets hungry, it can land on things and taste them. Nobody tells it what food is. It tastes a stone and then a lily, which makes it sick. At some point it finds something sweet and feels better. From then on it looks for that, and tries whatever has the same color first. If it never finds any, it starves.

## Try it

Enable `identity` and `behavior`.

```json
{"id":1,"op":"defineNeed","data":{"needId":"food","capacity":100,"decay":1}}
{"id":2,"op":"defineResource","data":{"resourceId":"stone","capacity":1000,"looks":["grey","round"]}}
{"id":3,"op":"defineResource","data":{"resourceId":"lily","capacity":1000,"looks":["yellow","cup"]}}
{"id":4,"op":"defineResource","data":{"resourceId":"sunflower","capacity":1000,"looks":["yellow","flat"]}}
{"id":5,"op":"defineAction","data":{"actionId":"tasteStone","version":1,"resourceId":"stone","units":1,"duration":1,"effects":[]}}
{"id":6,"op":"defineAction","data":{"actionId":"tasteLily","version":1,"resourceId":"lily","units":1,"duration":1,"effects":[{"needId":"food","delta":-10}]}}
{"id":7,"op":"defineAction","data":{"actionId":"tasteSunflower","version":1,"resourceId":"sunflower","units":1,"duration":1,"effects":[{"needId":"food","delta":40}]}}
{"id":8,"op":"supplyTarget","data":{"targetId":"stone1","resourceId":"stone","units":900,"revision":1}}
{"id":9,"op":"supplyTarget","data":{"targetId":"lily1","resourceId":"lily","units":900,"revision":1}}
{"id":10,"op":"supplyTarget","data":{"targetId":"sunflower1","resourceId":"sunflower","units":900,"revision":1}}
{"id":11,"op":"setupAutonomy","data":{"sites":[{"siteId":"meadow","neighbors":[],"targets":["stone1","lily1","sunflower1"]}]}}
{"id":12,"op":"bindActor","data":{"hostKey":"moth","actorId":"moth","kind":"creature"}}
{"id":13,"op":"addNeed","data":{"actorId":"moth","needId":"food","level":40}}
{"id":14,"op":"enrollActor","data":{"actorId":"moth","home":"meadow","learns":true}}
{"id":15,"op":"advanceAutonomy","data":{"until":60,"budget":256,"batch":1}}
{"id":16,"op":"autonomyStatus","data":{"actorId":"moth"}}
```

`autonomyStatus` says under `findings` what it has found out. `effects` is what it felt, `times` is how often it has done it or a part of it, `at` is when it did it last, and `like` is what it was like: the looks of the thing and the `family` of the action. If it was full afterwards each time, it couldn't notice how good it was. Then `atLeast` lists that need. In a world with another name it has another taste and may begin with something else:

```json
"findings":[
  {"actionId":"tasteStone","version":1,"effects":[],"times":1,"at":1,"like":["grey","round"]},
  {"actionId":"tasteLily","version":1,"effects":[{"needId":"food","delta":-10}],"times":1,"at":2,"like":["cup","yellow"]},
  {"actionId":"tasteSunflower","version":1,"effects":[{"needId":"food","delta":40}],"times":4,"at":60,"like":["flat","yellow"]}
]
```

Check `findingOutVersion: 1` on `behavior`.

## How they find out

- **Only what bothers them makes them try things.** A creature that's full has no reason to taste a stone. If they've nothing left of something, what it costs them to get more of it bothers them as well. So a hungry digger who's too weak to dig tries whether the bed helps, even if they wouldn't have minded being tired. What it does in its [free time](autonomy-rules.md) is a different matter: it does that for fun, also if it knows that it gets nothing out of it.
- **They hope for a little from everything they don't know:** 10 % of what they could need. So they'd rather try what's right here than something far away, and what they know to be good is worth more to them than something new, unless it's hardly any good.
- **They go by what it's like.** What a red thing did for them raises or lowers their hope for everything red. That goes for each of the `looks` of a resource and for the `family` of an action, and all of them count alike. Something without either is judged by everything they've tried.
- **With nothing left, they try anything that could still help,** even what looks bad, or as if it would tire them out. That can be something new, or something they've only done while they were full. What they know it costs them they must have when they get there, though. So bad luck in the beginning makes them careful, but doesn't starve them next to something good.
- **The worse it looks, the less they hope for, even then:** as much as from anything new if nothing speaks against it, and next to nothing if it looks as if it would cost them all they have. So they try the lesser evil first. If a need only goes up to about 20, they hardly see a difference. Whatever is worth more to them still comes first, and if that never ends, they may never get around to it. That can be a danger: at a need that goes up to 100, one of 10 or more keeps them from anything new, and at 1,000 not even the greatest does. Or it can be a well that gives hardly more or less than they lose while they drink. And if a need only goes up to about 10, something new isn't worth a long way to them.
- **Once is enough.** After the first try they know what it does. If it did nothing, or hurt, they don't do it again for that need. That's only so if they could notice it: whoever rests without being tired hasn't learned that rest is useless, and tries it again once they are.
- **They only know what they've felt.** Somebody who was nearly full can't tell how filling it would have been. They notice it the next time they're hungrier. Until then they expect no less of it than of something new.
- **Nobody warns them.** If they're too weak for what an action costs them, they do it anyway, and have nothing left. Whoever knows the cost wouldn't even begin.
- **They look around as long as there are places they haven't seen.** They can't know that nothing helps.
- **They keep 64 things in mind,** and forget the one that they haven't done for longest.
- **What it does and whether it works are two things.** `findings` say what they get from it. How often it worked at a certain place is in their [experience](autonomy-rules.md#plans-and-experience), and both count.

Everybody has [a taste of their own](judgment.md). So creatures of the same kind in the same meadow begin with different things.

## Tell a creature what it likes

[`setInclination`](inclinations.md) says how much somebody likes something, from -100 to 100. It works for a `family` of actions, and also for a look. So a diet is one call for each thing it's drawn to:

```json
{"id":17,"op":"setInclination","data":{"actorId":"moth","family":"yellow","affinity":60,"revision":1,"tick":60,"source":"game"}}
```

It means the same to everybody:

- **To whoever knows what things do,** it's worth more: half as much again at 100, and only half as much at -100. So they go for what they like, but something much better still wins.
- **Whoever still has to find out** begins with what they like, and hopes for that many percent more from it. Each thing they try counts as much as the liking itself. So a creature that's drawn to yellow gives up on it after some yellow things that do nothing, about 2 with a liking of 10, 8 with 60 and 15 with 100. What puts them off by more than 10 they leave alone until they've nothing left.

This says what a creature **is**. There are two other ways to say something about its food: what it can't eat at all needs a [`requiredTag`](runtime-behavior.md), and what it knows from birth doesn't need `learns`.

## What you need to know

- `learns` belongs to a creature and `looks` to a resource from the start. They can't be changed later, but what somebody likes can. A resource has up to 8 looks.
- An action can now have no effects at all, or only bad ones. Whoever knows what it does has no reason to do it for a need. It can still be work, a promise or something for their free time.
- **They know some things without trying:** what [long activities](sustained-activities.md) such as sleep do for them, and what an order asks of them. If an order takes more strength than they have, they try what could help them, just as if they were tired.
- **A promise or an offer doesn't tell them anything.** If they've promised something they've never done, they only go by how important it is. What they don't know about it neither scares nor attracts them. An offer they judge by what they'd hope for.
- They only know about things at places where they've been. They can't see a color from afar yet.
- They don't tell each other what they've found out yet.
- A new `version` of an action is something new to them. What they felt with the old one still counts for its looks.
- Leave out `learns` and everything is as before, saves too.
