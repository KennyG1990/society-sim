# How relations change with time

Two neighbours who help each other become friends. If one of them moves away, that fades. Two sisters stay close for much longer. By default relations only change through events, and nothing ever fades: whoever has been helped nine times likes somebody as much as they ever can. With `setRelationRules` you decide how fast it goes back to neutral, and that time spent together counts as well.

Check `relationsVersion: 1` on `social`. A world that doesn't use this keeps its saves and results unchanged. All numbers are whole numbers.

## An example

Cleo is Ada's sister. Ben sits next to Ada at supper and helps her once. Then for 150 ticks nobody sees anybody.

```jsonl
{"id":1,"op":"bindActor","data":{"hostKey":"ada","actorId":"ada","kind":"person"}}
{"id":2,"op":"bindActor","data":{"hostKey":"ben","actorId":"ben","kind":"person"}}
{"id":3,"op":"bindActor","data":{"hostKey":"cleo","actorId":"cleo","kind":"person"}}
{"id":4,"op":"setRelationRules","data":{"revision":1,"fade":10,"fadeTrust":50,"together":{"points":8,"every":5,"most":60}}}
{"id":5,"op":"recordSocial","data":{"eventId":"born","tick":0,"actorId":"ada","kind":"bond","other":"cleo","value":"sisters","trust":80,"affinity":60}}
{"id":6,"op":"recordTogether","data":{"actorIds":["ada","ben"],"tick":0}}
{"id":7,"op":"recordSocial","data":{"eventId":"roof","tick":0,"actorId":"ben","kind":"help","other":"ada"}}
{"id":8,"op":"socialStatus","data":{"actorId":"ada","reasons":true}}
{"id":9,"op":"recordSocial","data":{"eventId":"later","tick":150,"actorId":"cleo","kind":"talk","value":"off"}}
{"id":10,"op":"socialStatus","data":{"actorId":"ada","reasons":true}}
```

At first Ada likes both:

```json
{"tick":0,"reports":[],"beliefs":[],"relationships":[{"other":"ben","trust":60,"affinity":20,"promises":0,"broken":0,"together":{"times":1,"lastTick":0},"reasons":[{"eventId":"roof","kind":"help","tick":0,"trust":10,"affinity":12}]},{"other":"cleo","trust":80,"affinity":60,"promises":0,"broken":0,"reasons":[{"eventId":"born","kind":"bond","tick":0,"trust":30,"affinity":60,"value":"sisters"}]}],"groups":[]}
```

150 ticks later most of what she felt for Ben is gone. She's still close to her sister:

```json
{"tick":150,"reports":[],"beliefs":[],"relationships":[{"other":"ben","trust":57,"affinity":5,"promises":0,"broken":0,"together":{"times":1,"lastTick":0},"reasons":[{"eventId":"roof","kind":"help","tick":0,"trust":10,"affinity":12}]},{"other":"cleo","trust":77,"affinity":57,"promises":0,"broken":0,"reasons":[{"eventId":"born","kind":"bond","tick":0,"trust":30,"affinity":60,"value":"sisters"}]}],"groups":[]}
```

## The rules

| Field | Meaning |
| --- | --- |
| `revision` | 1 for the first rules, then one more each time. New rules hold from now on. What has faded by then stays as it is. |
| `fade` | So many ticks take one point of affinity away, liking and dislike alike. Left out, affinity doesn't fade. |
| `close` | From this affinity on two people are close, or can't stand each other at all. 50 if left out. |
| `fadeClose` | The same as `fade` for those. Four times `fade` if left out. |
| `fadeTrust` | So many ticks bring trust one point nearer to 50. Left out, trust doesn't fade. |
| `together` | What [time together](#time-together) does. |
| `fit` | [Who suits whom](#who-suits-whom). |

With a `fade` of 10, an affinity of 40 is gone after 400 ticks. It doesn't matter what it came from, how often you ask, how big your steps are or whether you save in between.

Promises, rivalries, caught lies and what a [norm](coalitions.md) takes off don't fade. Two people who have met know each other for good, even if they feel nothing for each other any more.

You can change the rules 100 times in a world. Sending the same revision again changes nothing.

## Time together

When people eat at the same table or work side by side, tell the engine once in a while with `recordTogether`. It takes 2 to 64 people and counts for each two of them. The answer says for how many pairs it counted. Visits that people make [in their free time](autonomy-rules.md) count by themselves, and so do the ways they go along with somebody.

| Field of `together` | Meaning |
| --- | --- |
| `points` | What the first time does to what each of the two thinks of the other. |
| `every` | For the same two it counts once in so many ticks. You can report more often than that, and nothing happens. |
| `most` | Time together doesn't raise an affinity beyond this, or lower it below minus as much. 50 if left out. |

The first hours count most. If somebody's affinity is at half of `most` already, the same time does half as much. That goes for what came from events, too: there's one affinity, and everything goes into it. Only a [lie](social.md) asks for less. For that one, only events between the two count, and neither the time they've spent together nor what a norm takes off, because the engine has to be able to check it again when it opens a save. `together` in the answer says how often time together has counted and when it last did.

With `behavior`, everybody has to be at the same place, not on the way, and `tick` can be left out. While somebody is in a [sustained activity](sustained-activities.md), such as sleep or a shift, they can't be reported. Do it before or after. Without `behavior`, `tick` says when it was.

When it counts, they also tell each other [who lives where](place-choices.md).

## Who suits whom

Give people a character with [`setCharacter`](place-choices.md), and say which of its leanings matter between two people:

```text
"fit": [{"leaning": "lively", "points": 150}, {"leaning": "bold", "points": -50}]
```

Two people who both lean fully the same way get so many percent more out of their time together, here 150 for `lively`. For two who lean opposite ways it's so many percent less. All leanings together change it by at most 300 percent. If less than nothing is left, they get on each other's nerves. With a negative number, opposites attract. Somebody without a character suits everybody equally well.

That's all it takes for friendships to come about by themselves. We put 24 people with random characters on a map for 72,000 ticks, six times, and reported every 30 ticks who was at the same place. Without rules it didn't matter who suited whom. With `fade` 180, `points` 4, `every` 300, `most` 80 and two leanings with 150, two who suited each other visited each other two to eighteen times as often as two who didn't. In the end each was close to two to six others on average, and in the most crowded world to ten. Some were close to nobody, and one of them to 15. About two of the three they liked best had been among the best three at half time already.

If whom they visit should depend more on whom they like, set `affinityWeight` in the [policy for free time](autonomy-rules.md). It says how many percent of the affinity count, and it's 50 if left out.

## How it starts

People who have known each other for years shouldn't start as strangers. Say so with the kind `bond` in `recordSocial`, as in the example. It takes `trust` from 0 to 100 or `affinity` from -100 to 100, or both. What you leave out is neutral. `value` can say why.

It's what `actorId` thinks of `other`. For the other way round send a second one, because it needn't be mutual. They don't have to be at the same place. It only works as long as `actorId` doesn't know `other` yet.

After that it changes and fades like any other affinity.

## Why somebody likes somebody

With `reasons: true`, `socialStatus` also lists up to three events for each relation that counted most, the biggest first. Changes of a single point, like small talk, aren't listed. The numbers say what each event does by itself: for somebody at 100 already, help adds nothing, and it's listed with 12 all the same. Time together isn't an event. Once what came from events has faded away completely, those from before aren't listed any more.
