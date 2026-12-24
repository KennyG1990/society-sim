# Finding out why

Normally an actor only knows which actions raise a need. If the shelf with their meals is empty, they go on wanting a meal. With this setting they ask what's keeping them from it, try things, and remember what helped. The engine never tells them the answer, and neither should the host. They can be wrong, and they notice when they are.

`behavior` shows `inquiryVersion: 1` in `modules` when an engine has it. It's off until the host turns it on:

```json
{"id":1,"op":"setInquiry","data":{"revision":1,"maxFindings":32,"withinTicks":12}}
```

| Field | Meaning |
| --- | --- |
| `revision` | Start with 1 and raise it by 1 for each change. Repeating the current call returns `applied: false`. |
| `maxFindings` | How many findings of each kind an actor keeps, 1 to 64. The ones with the least evidence go first. |
| `withinTicks` | How long an effect may take to show at most, 1 to 1,000,000 ticks. If nothing is better after that, a try counts as "didn't help". An actor who can only look later and finds it better counts it as having helped, because they can't know when it happened. |

It works in existing worlds and holds for everybody. `behaviorStatus` shows the setting as `inquiry`. Once it's on, a new action may have no positive effect on any need, such as carrying a crate: `effects` only needs its cost. Make the call before you define such actions.

## An example

A meal comes from a shelf. Somebody has to carry crates from the back room to fill it, and crates come from the field. The host moves the stock when an action completes, as it always does. Nothing says that these actions belong together.

1. The shelf is empty. The actor wonders about `short:meal`.
2. They try something they can do: sweep the floor, move a stone, carry a crate. They pick by what seems most promising. If all of it is new, that's chance, and differs from actor to actor.
3. They go back and look. There are more meals than before, so carrying counts as having helped once.
4. Next time they carry a crate first. When the back room is empty too, they ask the same question about crates, and find the field.

If carrying stops helping, they count that too, and start trying other things again.

## What they can wonder about

| Condition | What keeps them from it |
| --- | --- |
| `short:RESOURCE` | A target they know has too few units. |
| `without:TAG` | The action needs a tag they don't have. |
| `tag:TAG` | The place has a tag, and the action has mostly failed at places with it. |

They only know what they saw themselves. A place they've never been to, or have forgotten, tells them nothing. They have at most 8 questions at a time and follow a chain of reasons at most 3 steps down.

## How they decide

- **What it's worth:** doing something about a problem is worth part of what they want. The part is how often it helped before, less how often things get better by themselves in the same time, and less what the effort costs. If the action itself often fails, that lowers it as well. So it's never worth more than what it's for. Something they never tried has even odds.
- **Looking for another place** has even odds at first too, and gets better or worse with what they find. It was worth it if there's enough of what they lack, or something that has helped with it before. They go if that's worth more than anything they know of, including their needs, jobs and long activities. Only an open [commitment](commitments.md) at a place they know comes first, if it's the best of what they can do now.
- **One change at a time:** after a try they go and look before they try something else for the same problem. Meanwhile they can look around for another place, because that changes nothing about what they did. While they wait at the place it's about, they don't go home.
- **How long they wait:** they remember how long it took until something showed, and next time they wait twice that. For something that has never helped they wait `withinTicks`.
- **Coincidence:** what they do for another reason counts too, also when nothing got better after it. Work on an order and an action that was broken off halfway don't. If they keep doing it, that's one case, from the first time until something shows or should have. They can still believe in something that doesn't help, if things happen to get better after it. More cases correct that, and so does how often things get better by themselves.
- **Danger and duties:** a guess is never as urgent as the need itself. It has to leave time for a commitment that's worth more, and hazards count as for any other action. While a place is too dangerous to go to, they do nothing about what's missing there.
- **Failed actions:** they also count how often an action failed or worked with something present and without it, such as a tag of the place or a need that was low (`low:NEED`). Once it makes a clear difference, they avoid the bad case. What happened with one target counts twice there, as far as it fits the situation they'd find. So they take the good tree and not the rotten one next to it, and a target that only failed in the cold gets another chance when it's warm.

## What the host sees

`autonomyStatus` shows an actor's findings as `inquiry`:

| Field | Content |
| --- | --- |
| `questions` | What they wonder about now, how much they need, what they last saw, and the try under way with `expectedBps`: how likely they think it is to help, out of 10,000. It's noted before they start. If they do something else first, it's gone until they choose again. |
| `remedies` | How often a condition got better after an action, and how often not. `ticks` is how long all the times it got better took together, from when they had last looked before the action. `elsewhere` means they did it at another place. Without `actionId` it's about looking for a new place. |
| `failures` | How often an action failed and worked, with a condition and without it. |
| `waits` | How often a condition got better while they weren't waiting for a try of their own, and for how many ticks they watched it. What they do for another reason doesn't interrupt that. |
| `last` | How the last try went, next to what they expected. |

`choice.reason` is `trial` for something that hasn't helped yet, `remedy` for something that has, and `check` for going to look. `choice.goalId` is then the condition. With `attributeCauses`, a step still names the need it's for in the end.

Use this to show what somebody believes, or why they do something odd. Don't use it to hand them the answer.

## Good to know

- **Report what really happens.** A host that refills the shelf by itself teaches them that waiting helps.
- **Set `withinTicks` to the longest time an effect may take.** It should cover the time between an action and the change they can see. If it's too short, they learn that nothing helps. If it's longer than needed, each useless try costs them more time, until they know what helps.
- **If the outcome of an action comes later** (`outcomePending`), it counts as done until you report that it failed. Then they forget that try. If they have done the same again since, they forget that as well. What they have already counted by then stays, whether things got better or not.
- **Where many take from the same shelf,** somebody else may empty it before they see that their work helped, or fill it when theirs did nothing. They count what they see. So they learn more slowly there, and believe more things that aren't true.
- **Give them time to learn.** Somebody who starts out hungry with no spare meals may not find the answer in time. That's up to the game, as is how filling a meal is.
- Findings stay with the actor. They don't pass them on to others yet. An actor who retires loses them.
- They count up to 64 cases for each finding. Then both sides are halved, so newer cases weigh more and they can change their mind.
- Saves: see [Save a larger world](checkpoint-encoding.md). Without the call nothing changes, neither saves nor choices.
