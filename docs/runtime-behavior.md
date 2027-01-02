# Runtime behavior v1

An adapter can introduce a verb after the simulation starts. It supplies vocabulary, observations and physical execution. The engine owns the declared levels, stock, reservations and decisions. See [design #4](https://github.com/KennyG1990/society-sim/issues/4) and [acceptance #5](https://github.com/KennyG1990/society-sim/issues/5).

For autonomous turn order, exploration, prerequisite plans, learning and local instruction, opt into [autonomy v2](autonomy.md) **before** submitting manual turns or after settling all pending work. The rules below still describe the manual API.

## Design boundaries

Keep species, professions, locations, senses and resource names in the adapter. A character's kind is descriptive. A rule may require one current identity tag. Possessing an executable action never follows from merely knowing its name. A host can generate new definitions during play using these same operations. Plain text and arbitrary scripts never run.

A mod sees a new interaction. It submits the action and gets the IDs of any missing needs or resources. It can ask its own content system for those meanings, register them, and retry. Until the references resolve, the action cannot affect a choice. No world restart or engine rebuild is involved.

## What comes next

This first vocabulary covers bounded quantities, requirements, delays, access costs, tradeoffs, consumption and receipts. An observation about a flower can help an adapter decide which opportunities to present. Text recall alone grants no physical access.

Autonomy v2 adds scheduled turns, aging sightings, two-action plans and direct instruction. Further work includes multi-input transformations, broader interactions and experimentally proposed rules. Any proposed rule must pass validation before activation. A resident's hypothesis and a confirmed physical law are different records. A later contract must establish provenance, independent replication and who can adopt a new rule.

Keep a single authority for every quantity. Never mirror money, workday stock or another module's inventory as fresh behavior stock. Cross-module transfers require an explicit transaction contract. A host that needs new physics remains responsible for calculating and reporting it.

## First adapter

Run `python behavior.py` in the extracted starter or `python examples/modules/behavior.py` after a Release build. The demo starts empty, adds rules during play and reloads two pending visits. The butterfly first chooses the cheaper flower. When that visit fails, the same observations lead it to the other flower. The worm accepts moisture at the moss. The host simulates the receipts. The engine chooses both targets. Neither creature's name appears in the selector.

Send this manifest at connection or in `configure` for the same world. Add `memory` and provide `witnesses` for personal outcomes. Leave both off for a world without journals.

```json
{"version":1,"world":"garden","provides":["actorIds","opportunities","actionOutcomes"],"enable":["identity","behavior"]}
```

Use JSON lines on `connect` or `attach`. Each line below is a request. Read the response before sending the next.

```jsonl
{"id":1,"op":"bindActor","data":{"actorId":"a","hostKey":"local/a","kind":"butterfly","tags":["siphon"]}}
{"id":2,"op":"defineAction","data":{"actionId":"sip","version":1,"resourceId":"nectar","units":1,"duration":2,"effects":[{"needId":"energy","delta":30}],"requiredTag":"siphon","retryDelay":4}}
{"id":3,"op":"defineNeed","data":{"needId":"energy","capacity":100,"decay":1}}
{"id":4,"op":"defineResource","data":{"resourceId":"nectar","capacity":8}}
{"id":5,"op":"defineAction","data":{"actionId":"sip","version":1,"resourceId":"nectar","units":1,"duration":2,"effects":[{"needId":"energy","delta":30}],"requiredTag":"siphon","retryDelay":4}}
{"id":6,"op":"addNeed","data":{"actorId":"a","needId":"energy","level":25}}
{"id":7,"op":"supplyTarget","data":{"targetId":"east","resourceId":"nectar","revision":1,"units":1}}
{"id":8,"op":"chooseAction","data":{"actorId":"a","turn":1,"tick":1,"contextId":"path-1","opportunities":[{"targetId":"east","cost":2}]}}
```

Request 2 returns `applied=false`, `missingNeeds=["energy"]` and `missingResources=["nectar"]`. Request 5 activates the verb. Request 8 yields a pending intent due at tick 3. In Python, with that result in `decision` and a confirmed visit, send the following.

```python
intent = decision["intent"]
game.call("resolveAction", actorId="a", intentId=intent["intentId"], tick=3, success=True)
print(game.call("behaviorStatus", actorId="a", targetId="east"))
```

Energy is now 52. The actor started at 25, spent three ticks losing one per tick and gained 30. The target has zero units left. A refusal at tick 3 would leave 22 energy and one unit. A decision with state `idle` needs no receipt.

## Rules and ownership

* `defineNeed` sets a capacity of 1–10,000, integer decay per tick from zero to capacity and optional weight 1–100 (default 1). `addNeed` initializes one bound individual at the current behavior tick. Whoever is already enrolled plans with the new need from then on. It's refused while they're in the middle of an action. At most 32 needs per actor. Replaying the opening level cannot reset a depleted need. With `needDeltaVersion: 1`, `reportNeedDelta` (`world, eventId, actorId, needId, delta, tick, source, reason`, optional `wake` defaulting to `true`) applies an audited nonzero external adjustment at `tick == behavior.Now` (clamped into `0..Capacity`, bounded by `|delta| <= Capacity`), deduplicates idempotently by `eventId` (even after clock advance or retirement, throwing on conflicting payload), rejects unknown/untracked/retired/departed/in-transit actors, and emits `needDelta` entries to `DeltaFeed` when active.
* `defineResource` sets a per-target capacity of 1–1,000,000. A target holds one resource. `supplyTarget` adds positive units with consecutive revisions starting at 1. Replaying the latest delivery is harmless. With `targetReconciliationVersion: 1`, `reconcileTarget` (`world, targetId, units, revision, tick, source, reason`) monotonically updates an existing target's stock to `0..Capacity` while enforcing `units >= Reserved`, `tick == behavior.Now`, and monotonic `revision` (preserving active reservations and recording `reconciliationRevision` in `behaviorStatus`). The host reports availability through opportunities and never debits the same engine inventory a second time.
* `defineAction` ties one resource to up to 8 distinct signed integer effects. If none of them is positive, nobody does it for a need, except whoever still has to [find out](finding-out.md) what it does. It can still be work, a promise or something for their free time. Magnitudes cannot exceed capacity. Actors must possess all affected needs and the optional tag. A negative effect must remain affordable through the due tick and again at actual completion. If the host waited too long, decline the intent.
* IDs are case-sensitive, nonblank and at most 256 characters. At most 1,024 definitions per category. Need and resource definitions are immutable. Actions start at version 1. Advance by one only after every outstanding intent for that verb settles. Repeating an identical current definition returns `applied=false` with no missing references. `behaviorDefinitions` reads the current catalog.
* `chooseAction` takes up to 128 distinct observed targets. The adapter decides when to offer a turn, beginning at 1 per actor. It must supply the complete visible set for that turn. The engine considers every matching registered action. It never searches unoffered targets. The trusted adapter can inspect counts with `behaviorStatus` and optional `actorId` or `targetId` filters. That view is operator data, outside character perception.
* Use nondecreasing host ticks through 10¹². Accepted choices and outcomes advance the module to that tick. Levels decay lazily toward zero. Other modules keep their own explicit advancement calls. Costs per opportunity and per action are score penalties of 0–1,000,000. Duration is 1–1,000,000 ticks. No action can finish beyond the clock ceiling.

## How the engine decides

For each affected need, compute missing capacity now and after the proposed change, clamping gains at capacity. Add `weight × (missing² − projectedMissing²)` across the effects. Subtract action and access costs. A positive score wins over waiting. Of the options that are [about as good and take about as long](judgment.md), the actor takes the one that they like. With `"judgment": "exact"` the highest score wins, and equal scores prefer shorter duration, then ordinal action ID and target ID. This is a one-step decision. Travel, discovery, physical reachability and future multi-step plans remain host concerns.

**Give all needs the same capacity, or make up for it with `weight`.** The score counts missing units, not the missing share. A need with capacity 100 can never count for more than 100² × `weight`. One with capacity 1,000 already counts that much when it's at 90%. So people look after the large need and can leave the small one at 0 for good, even next to something that would help.

If the capacities differ, multiply each `weight` by (largest capacity ÷ this capacity)². Then the same missing share counts the same:

| Capacity | `weight` next to a need with capacity 1,000 and `weight` 1 |
| ---: | ---: |
| 1,000 | 1 |
| 500 | 4 |
| 200 | 25 |
| 100 | 100 |

`weight` is a whole number, so round it: 300 next to 1,000 gives 11. Then equal shares count almost the same. It goes up to 100, so this works for capacities up to 10 times apart. You can't change a need once it's defined, so decide before the world starts. The size also decides how needs compare with commitments. See [which one wins](commitments.md).

A pending intent holds units. It grants no energy and creates no witnessed outcome. Execute the host operation once using `intentId` as its idempotency key. Report the actor, exact token, current tick and success. A refusal may arrive before the due tick. A revoked tag prevents success and still permits cancellation. No timeout fabricates a receipt. Reconnect and inspect `lastDecision` to recover outstanding work.

A refusal releases stock. Optional `retryDelay` (0–1,000,000 ticks) stores one private setback per actor. It suppresses that exact action version at that target until the refusal tick plus the delay. Another delayed refusal replaces it. Without a delay they can try again at once. The manual API described here keeps no record of single targets. With [autonomy](autonomy-rules.md#plans-and-experience), actors do, and they [look for something else](persistent-world-resilience.md) when a target never works. With memory enabled and the actor granted `witness`, one private outcome is recorded. Nothing infers pollination or physical movement from a visit.

## What people remember of their actions

With memory enabled, every finished action of an actor with `witness` becomes a personal memory. In a long game these routine memories outnumber all others, make the save bigger and, with `br2`, push out the ones that matter. When `behavior` shows `actionMemoryVersion: 1`, a host can choose:

```json
{"id":1,"op":"setActionMemory","data":{"revision":1,"mode":"failed"}}
```

| `mode` | Remembered |
| --- | --- |
| `all` | Every outcome. This is what happens without the call. |
| `failed` | Only actions that were declined or failed. |
| `none` | No outcomes. |

- What somebody finds out by testing a setting is remembered in every mode. So are discoveries, lessons, meals and everything the host reports with `observe`.
- The setting holds for the whole world and for outcomes from now on. An action already under way follows the setting that holds when it ends. Existing memories stay.
- It works in existing worlds. Start with `revision` 1 and raise it by 1 for each change. Repeating the current call returns `applied: false`. `behaviorStatus` shows the setting as `actionMemory`.
- What actors learn from success and failure isn't affected. It's kept with the autonomy state.

**What changes without these memories:** `recall`, `searchContext`, turn contexts and decision packets don't show the missing outcomes, and `behavior/<intentId>` can't be cited as evidence for them. Free-time choices weigh an actor's last 16 memories. Without routine ones among them, a hazard or a visit counts for longer.

## Recovery

Repeat the latest turn with identical tick, context and opportunities in any order to read its current decision. Repeating its exact receipt returns the existing outcome. Conflict or superseded requests fail. Each actor retains only its latest turn for replay. Use fresh turns after idle or settlement.

The ordinary `.sim` checkpoint stores definitions, levels, stock, setbacks and decisions. Disabling the module preserves these. Keep an original save for older readers. Pair the checkpoint digest with the matching host save. On timeline changes discard queued replies and reconcile pending physical work against that generation. Use a fresh host `contextId` for new choices on each branch. Identical inputs otherwise produce identical tokens. A pending intent already present in both saves retains its original token, so the adapter must isolate reply queues.

The game and simulation have separate persistence. A process crash between a physical action and its receipt needs host reconciliation. The engine cannot guarantee exactly-once execution of external side effects.
