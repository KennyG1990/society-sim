# Who gives way to whom

Two people want the same place by the fire. One of them insists, and the other gets up or doesn't. Both remember how it went, and so does whoever was watching. Soon most of it is settled, and people have to fight less often. Now and then somebody has their way with everybody else.

The engine never says who that is. There's no role, no type and no limit from which somebody counts as a bully. The same rules hold for everybody, people and animals alike.

Check `standoffVersion: 1` on `social`. A world that doesn't use this keeps its saves and results unchanged. All numbers are whole numbers.

## An example

Ben takes Ada's place, and Dan is watching. Ben looks a bit weaker than Dan, so the `edge` is -20.

```jsonl
{"id":1,"op":"bindActor","data":{"hostKey":"ada","actorId":"ada","kind":"person"}}
{"id":2,"op":"bindActor","data":{"hostKey":"ben","actorId":"ben","kind":"person"}}
{"id":3,"op":"bindActor","data":{"hostKey":"dan","actorId":"dan","kind":"person"}}
{"id":4,"op":"setStandoffRules","data":{"revision":1,"fade":100}}
{"id":5,"op":"weighStandoff","data":{"actorId":"ben","others":[{"actorId":"dan","edge":-20}]}}
{"id":6,"op":"recordStandoff","data":{"actorId":"ben","other":"ada","outcome":"won","tick":15,"watching":["dan"]}}
{"id":7,"op":"weighStandoff","data":{"actorId":"ben","others":[{"actorId":"dan","edge":-20}]}}
{"id":8,"op":"standoffStatus","data":{"actorId":"dan"}}
```

Before that Ben wouldn't try it with Dan, and Dan wouldn't give way:

```json
{"actorId":"ben","tick":0,"other":"dan","insists":false,"givesWay":false,"insistChance":11,"giveWayChance":11}
```

After that both are more likely, and this time it happens:

```json
{"actorId":"ben","tick":15,"other":"dan","insists":true,"givesWay":true,"insistChance":33,"giveWayChance":27}
```

Ben has become bolder, and Dan has seen what happened:

```json
{"actorId":"dan","tick":15,"nerve":50,"boldness":0,"with":[{"other":"ada","way":10,"times":0},{"other":"ben","way":-25,"times":0}]}
```

## What they learn

- **How it went with this one.** `way` goes from -100, always gives way to the other one, to 100, the other one always gives way. A fight teaches both half of what's left to learn, and giving way three tenths of that.
- **How it goes in general.** Whoever has their way gets bolder, and whoever doesn't gets more careful: 16 points for a fight and 4 for giving way, up to 40 away from their character.
- **What they see.** Whoever watches a fight learns half as much about the winner, and a fifth as much about the loser. From somebody who just gives way nobody else learns anything.

All of it fades if you say so. Whoever leaves for good, with `exit` or `retireActor`, is forgotten here.

## What you do

1. Set the rules once with `setStandoffRules`.
2. When somebody could want something from somebody else, ask with `weighStandoff`. With several others it also says whom they'd try it with, more likely somebody with whom it went well before.
3. If `insists` is true and `givesWay` is true, the other one gives way. If only `insists` is true, they have it out. Who wins is up to your game.
4. Report it with `recordStandoff`.

You can also leave out step 2 and only report what happens in your game.

`weighStandoff` changes nothing. Asked again before anything else happens it says the same, and later it can say something else. `edge` says how much stronger the first one looks to the other one, from -100 to 100.

| `outcome` | Meaning |
| --- | --- |
| `gaveWay` | `other` gave way without a fight. |
| `won` | `other` stood up to them, and `actorId` had their way. |
| `lost` | `other` stood up to them, and `actorId` didn't. |

With `behavior`, all of them have to be at the same place, not on the way, and `tick` can be left out. Without it, `tick` says when it was. As they've met, they also tell each other [who lives where](place-choices.md).

A [contest](social.md) recorded with `recordContest` is something else: it has a kind, a stake and a rating, and it doesn't change who gives way to whom.

## The rules

| Field | Meaning |
| --- | --- |
| `revision` | 1 for the first rules, then one more each time. New rules hold from now on. |
| `nerve` | The leaning of their [character](place-choices.md) that says how bold somebody is. Left out, all are alike. |
| `learn` | How much a fight teaches two people about each other, in percent of what's left. 50 if left out. |
| `step` | How much bolder or more careful a fight makes them. 16 if left out. |
| `most` | How far that can go from their character. 40 if left out. |
| `watch` | How much a fight teaches those who watch about the winner, in percent of what it teaches the two. 50 if left out. |
| `fade` | So many ticks take one point off `way`. Left out, it doesn't fade. |
| `fadeBoldness` | So many ticks bring somebody one point nearer to their character. The same as `fade` if left out. |

Sending the same revision again changes nothing.

`standoffStatus` says what somebody has learned. `nerve` is how bold they are now: 50 for somebody without a character, 100 with a leaning of 100, 0 with -100, and `boldness` on top. `times` counts how often they've had it out. It's 0 for somebody they've only watched.

Somebody insists as often as not if `nerve` and two fifths of `way` make 75 together. The other one gives way as often as not if their own `nerve` and half of their `way` make 45, plus the `edge`. Ten points more or less make it 69 or 31 %, 25 points 89 or 11 %.

## Where they go

In [their free time](autonomy-rules.md) people can take it into account, if you set `standoffWeight` in their policy. It says how many percent of `way` count, from 0 to 1000, and it's 0 if left out. Then they'd rather visit somebody who gives way to them, and keep away from places where they've last seen somebody to whom they give way.

They go by what they know. However many others there are around, they don't forget where they've last seen somebody with whom it's settled who gives way. How long they remember that is up to `retention` in `setupAutonomy`, and it should be longer than they stay away from the place in between. With the 100 ticks that it is if left out, somebody who sleeps through the night no longer knows in the morning who was at the fire.

In our test village a day has 1,440 ticks, and they remember for three days. Five people went to the fire close to their homes. Then somebody there always had his way, and with a weight of 200 they went to another one further away. When he had something to do elsewhere, they still did for two days. On the third day all of them were back.

Whoever leaves for good or dies is forgotten by all.

## Does an order come about?

Twelve people live in one place and get three chances to meet in an hour. We looked at 240 such places for a week and called somebody "on top" who, within two days, had their way with at least seven others again and again and hardly ever failed.

| | Somebody on top | One of them still there the next day | Fights in a week |
| --- | --- | --- | --- |
| twelve who are exactly alike | on 1,677 of 1,680 days | 100 % | 102 |
| the same, but they learn next to nothing | on 761 | 28 % | 290 |
| twelve different ones | on 1,678 | 100 % | 83 |
| the same, but they learn next to nothing | on 1,273 | 76 % | 292 |

There a day had 1,440 ticks, and `fade` was 144. With three newcomers a day, who don't know anybody, the order still holds. In each of 24 places one of them got on top within two weeks.

How quickly it comes about and how much one person can have their way depends on `step` and `most`.
