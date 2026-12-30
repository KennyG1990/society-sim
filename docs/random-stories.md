# Random stories

One tester makes up small worlds, lets things happen in them, and checks rules that must hold in every world. It finds what nobody thought of writing a test for. When a rule breaks, it leaves out everything that doesn't matter and prints what's left.

It's part of the contract tests (`tests/HostContract/RandomStories.cs`), so it runs with all the others. By default it tells 60 stories.

## Run it

```bash
dotnet run --project tests/HostContract -c Release -- stories
```

Without `-- stories` all contract tests run, and these are among them.

| Setting (environment variable) | What it does |
| --- | --- |
| `STORIES=2000` or `STORIES=500-900` | how many stories, or which ones. The last number isn't told any more |
| `STORYTELLERS=2` | how many at the same time, 4 by default |
| `STORY=file` | tells one printed story again |
| `STORYCOUNTS=file` | writes down how often each command works out in the stories, and why the others are refused |
| `STORYCIRCLES=1` | also looks for people who walk back and forth for good (see below) |
| `STORYMODULE=deliberation` | every world has this module |
| `STORYWITHOUT=social` | plays the same worlds with and without a module, and prints what's different |
| `STORYGRID=1` | does that for every module in turn, and only shows what's more than chance. `STORYGRID=social,affect` does it for these |
| `STORYVILLAGES=quiet` or `failing` | with one of the last two: in villages where everybody lives off something, instead of the made-up worlds |

The same number always gives the same story, on every system. The last line has a digest of all of them, to compare two systems or two runs. It also says in how many stories somebody went without something for long and nothing kept them from looking for it. Only those can show whether people starve beside food.

## Read what it prints

```text
Story 5 (and 2 more): saving changes nothing: the save doesn't open after dispatchCaravan: Unmatched payment.
Shortened to 7 steps. To tell it again: STORY=<file with these lines>
{"version":1,"world":"world-zidula","enable":["behavior","economy","identity","institutions","network","social"], …}
{"op":"bindActor","data":{"hostKey":"host-person-zatema","actorId":"person-zatema","kind":"person"}}
{"op":"openAccount","data":{"account":"person-zatema","currency":"coin","amount":41}}
…
```

The first line names the rule, what went wrong, and how many other stories broke it the same way. The rest is what's left of the story when no step and no field can go without the mistake going away. It's made of the lines that a game sends to [`connect`](module-api.md). `@now+5`, `@batch`, `@token` and `@session` stand for what's right at that moment. Save it in a file and tell it again with `STORY=file` while you look for the reason. If it was found with `STORYCIRCLES=1`, it needs that again.

A mistake that has been fixed gets a test of its own. The stories can change when somebody teaches the tester something new, so they don't replace it.

## The rules

| Rule | How it's checked | File |
| --- | --- | --- |
| A refused call changes nothing | the save is the same before and after, also for questions and for calls that answer `applied: false` | `StoryRules.cs` |
| Saving changes nothing | a second world is saved and opened after every step. It has to give the same answers and the same save | `StoryRules.cs` |
| Big and small steps agree | a second world takes every advance tick by tick | `StoryClock.cs` |
| Names don't matter | a second world uses other names in the same order, full of characters that somebody might use to join or split names. Only in every second story, where people [weigh things exactly](judgment.md) | `StoryNames.cs` |
| Nothing comes from nowhere | coins, goods and what's on the shelves are counted before and after every step | `StoryCounts.cs` |
| Nobody knows what they can't | a plain list of who has ever known what. Whatever somebody has heard, somebody told them who knew it. And whoever remembers something was there | `StoryKnowledge.cs` |
| A damaged save opens or is refused | after the story, 16 single values of the save are changed, one at a time. It opens and can be saved again, or it ends in `InvalidDataException`, or in one of the errors for [a module that can't be switched on yet](module-api.md) | `StoryDamage.cs` |
| The engine never crashes | any exception that isn't a refusal | `Story.cs` |
| Nobody starves beside food | after the story every danger is over and nothing else changes any more, for 600 ticks. If somebody has nothing left of a need for 300 of them and does nothing about anything, there must be nothing that helps within reach. If time stands still, that breaks the rule as well. This has its own plain map | `StoryCircles.cs` |
| Nobody walks back and forth for good | the same time after the story. Whoever sets off for something 14 times in a row between no more than three places and never does it breaks the rule | `StoryCircles.cs`, only with `STORYCIRCLES=1` |

The last one is switched off because the engine still breaks it: [#490](https://github.com/KennyG1990/society-sim/issues/490) and [#472](https://github.com/KennyG1990/society-sim/issues/472) are open.

**Allowed differences:** somebody who looks for the place of something they've promised takes equally near places in an order that depends on names, so from then on the two worlds in "Names don't matter" aren't compared. A `br2` save leaves out old things, and which ones depends on when it was saved. So its content isn't compared, only the answers. Of two things that somebody remembers from the same tick, the one with the smaller ID comes first, and some IDs are digests of names. So it also depends on names which of them get into what `prepareDecision` returns if there are too many. Whoever makes something out of something else (`completeCrewStage`, `makeBatch`, `consumeStock`, `transferWorkdayStock`) may lose some goods on the way, but never gain any. What can be interrupted is used up bit by bit, so only that it never gets more is checked.

**Whom the starving rule leaves out:** worlds with borders or with a danger that can't be ended because its revision is the highest possible, whoever has an order or a loan on their hands or has ever left with a caravan, whoever is asleep or waiting to be let in, and whoever would first have to find out how something is used.

## Add a rule

Write a class that inherits from `StoryRule`, and add it to `Rules()` in `RandomStories.cs`. `Before` and `After` see every step, `End` sees the world after the last one. Call `Require` with a reason that's the same for the same mistake, because that's what the shortening goes by. Put names and numbers into the details.

Then plant a mistake in the engine and check that the rule finds it.

## Add something to the stories

New commands turn up by themselves: the tester reads what each command takes and fills it in by name and type. Most of those calls are refused, because a made-up order belongs to nobody. What has to fit together is written in `StoryScenes.cs` (things that happen on the way) and `StoryBeginnings.cs` (what's there from the start). `STORYCOUNTS` shows where that's worth it.

In the first 200 stories, 202 of the 271 commands work out at least once. The others, such as `retireActor` or `chooseAction`, need more than chance: a token, a reply that fits, or somebody in a certain state. So far the stories only test that these are refused properly.

## What a module changes

```bash
STORYWITHOUT=social STORIES=100 dotnet run --project tests/HostContract -c Release -- stories
```

This plays each world twice, with the module and without it and everything that builds on it. Then it prints the sums side by side: what people did, how full their needs are, how many reports they've heard, how many died. It also says in how many worlds people act differently at all. That's for judging whether a feature makes a difference, not whether it's good.

The other modules stay as they are. If one of them builds on what the module did, the game is responsible for that then. The stories don't make up for it. But a call that was refused before, because the module did it, can work now. Without `witnessReports`, for example, `fire` gets no reports from witnesses any more, but it takes some from the game that it refused before.

All the stories are made up while the world with the module goes on, so its calls fit that world a bit better, and the sums lean a little. The table below doesn't have that problem.

A promise that comes again and again counts by the last time that's over, or by the one that's going on if it has already been kept. The world only remembers the last time it was kept. Trust and morale count from 50, where everybody starts. An order counts as a trade once it has arrived.

### All of them in turn

```bash
STORYGRID=1 STORIES=100 dotnet run --project tests/HostContract -c Release -- stories
```

This prints a table with a line for each module that was switched off, and a column for each thing that's counted: empty needs, deaths, things done, promises, news, trust, trades, prices and so on. "more" and "less" say what there is without the module, compared with the same worlds with it. Low needs are those below 30 %, with the empty ones among them. They and "Empty needs" are counted when the story is over. "Time at 0" is counted on the way: each time the game has caught up, everybody's needs at 0 count once.

A small change shifts nearly everything a little, one way or the other. So a field only says "more" or "less" if so many worlds went the same way that a coin would do it less than once in a thousand times. Worlds in which nothing changed don't count. It takes at least 11 worlds that differ, so with few worlds the table shows only dots.

A story is made up while its world goes on, so its calls fit that world a bit better than the other one. That alone would show up with some hundreds of worlds. So every other story is made up in the world without the module, and both halves have to go the same way.

Some modules can't go alone, because others build on them. Then the difference could come from one of the others. So there's a second line for these, "by itself": what builds on the module is gone from both worlds, and only the module itself makes the difference.

Two columns are plain counts, without a test for chance. "Used in" says in how many worlds a command of the module worked at least once. If that's only a few, a dot says little. "Act differently" says in how many worlds somebody did something else, or at another time or place.

**What it can't show:**
- A field is empty if what it counts goes along with the module.
- A mark can also come from what the game can't tell the engine without the module. In the villages below, it only reports hardship if people can remember it, so morale is higher without `memory`.
- The same calls are made with the module and without it. If a game would act differently without the module, that isn't in the table.
- The made-up worlds are thrown together to find mistakes. Hardly anybody in them lives off something. A dot means that nothing showed up here, not that there's no link. The villages below are better for that.
- If two modules can stand in for each other, switching off one of them shows nothing.

### In villages where everybody lives off something

```bash
STORYGRID=1 STORYVILLAGES=failing STORIES=100 dotnet run --project tests/HostContract -c Release -- stories
```

Eight to fourteen people live in a few houses around a square. One of them keeps the shop there, about two thirds of the others farm, and the rest fish. What they bring in goes to the shop, and everybody buys their food there. The game does what a game does: it fills the shelf, sets the price of the day, says who was with whom, and tells people what they've seen. After a quarter of the time, one of them falls out with the shopkeeper. For the next quarter the shop buys nothing from them, and what they bring in doesn't get onto the shelf.

- **`quiet`**: there's enough. Hardly anybody ever has nothing left to eat.
- **`failing`**: after 200 of the 600 ticks the field is gone. Nobody tells the farmers. The bread runs out and fish gets dear. From tick 400 on, more than a third of the people have nothing left to eat at times, and one in five more than a quarter of the time.

A part that hardly matters while there's enough can matter a lot when there isn't. So it's worth looking at both.

Here the game goes by what happens in the village, unlike in the made-up worlds. If a module is gone, it does without. With no market, for example, people simply hand over what they bring in. They're paid for their work either way. Only the twelve modules that a village has get a line. `StoryVillage.cs` is the village.

The lines for `behavior` and `identity` say little. Without them nobody has needs or does anything, and most of the calls are refused.
