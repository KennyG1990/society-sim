# How autonomous decisions work

## Scheduling and perception

Use [the adapter walkthrough](autonomy.md) to connect. Time comes from the host. Each scheduled wake produces one decision, settlement or request for a host receipt. Due ticks come first, then settlements before new choices. For the same stage and tick, the larger priority wins. Priority for a decision is the largest weighted missing fraction in thousandths plus the enrollment's optional `importance` (0–1,000). Ties use ordinal actor ID. A deferred wake stays in the queue. A work budget counts events and does not guarantee a fixed number of milliseconds.

An enrollment starts at `home`. An individual seeks relief when any level falls below its `threshold` percentage (1–100, default 75). Satisfied individuals try to return home and wake at the next threshold crossing or within 16 ticks. An unsatisfied individual with no viable option checks again after one tick. Needs decay on the same behavior clock as manual v1. When an enrolled idle actor receives `reportNeedDelta`, its queue urgency refreshes and, with `wake: true`, negative drains tighten the sleep wake tick toward the updated `threshold` or active goal-duty `helpPolicy.below` crossing (waking immediately at the current tick once below); positive adjustments above `helpPolicy.below` resolve an active help episode without disturbing pending work.

The habitat supports 1–2,048 sites, 64 outgoing neighbors and 256 distinct target IDs per site. Declare both directions for a two-way route. A target can occupy one site. Supply it before or after setup. The topology is fixed. To close an existing directed edge, send `setPassage` with `from`, `to`, `open:false` and `revision:1`. Increase that edge's revision for each later change. Repeating its last change is safe.

Each individual reads the exits and available quantities at its own location. A breadth-first search of remembered exits finds paths and unseen frontiers. Every crossing takes one tick. Recheck passage access on arrival. A failed crossing is excluded from the immediate retry. A sighting records the observed quantity and tick. Reconsider remote information on the next visit, or drop it on the next observation after `retention` ticks (default 100, maximum 1,000,000). Administrative stock queries reveal more than an actor knows.

## Plans and experience

Direct scoring ranks all visible or remembered options by weighted need relief after travel, with an access penalty of one per edge. Up to the first 32 eligible candidates in deterministic route, target and verb order also enter a two-action search. Only that bounded set is checked for combinations. A first step can have negative value on its own. It must make a later signed cost affordable. Project both durations, travel, stock, decay and effects against waiting the same amount of time. Only the first physical step commits. Check the world again before the next one. This can miss longer or later combinations.

For example, a host can define an expensive action that raises a tool level from zero to one. A different action on another resource consumes the tool level and restores energy. If the pair is valuable enough, the actor can choose preparation without an authored sequence. A new need or stock shortage can change the plan after the first step.

For a tried verb revision at a target, scale a positive projected benefit by `2 × (wins + 1) / (wins + losses + 2)` using integer arithmetic. Untested options start at 1. Each record halves its counts after 64 observations before adding another. Keep the last 32 combinations per individual. A refused attempt can change a preference even with no retry delay. A failed physical trial is a loss. Invalid commands, projected steps and duplicate receipts contribute no experience.

## Discovery and teaching

An optional `trials` array in `setupAutonomy` associates at most 32 resource IDs with experimental laws. A law declares positive integer `leverage` up to 10,000 and `resistance` up to 100 times leverage. The evaluator compares setting times leverage against resistance. Below resistance yields `tooLow`. Reaching resistance plus leverage yields `tooHigh`. The interval in between succeeds.

The planner receives only the feedback. It bisects the remaining integer range from 1 to 100. A physical trial consumes the action duration, units and negative effects even when its setting misses. On a miss it earns no positive effects. In the sample, leverage 2 and resistance 146 yield attempts 50, 75, 62, 68, 71 and 73. Changing resistance changes the measurements. The search procedure and the underlying law are supplied. Actors discover a useful setting, not a new mathematical operation.

If both enrollments allow `share` (default true), a present verified practitioner can teach a co-located peer at its next decision. Travel in progress does not count as presence. The peer records the original source, immediate teacher and time. Hearsay does not qualify it to teach. Its own successful trial records verification and makes onward transmission possible. Witness-enabled personal memory records outcomes, lessons and discoveries. The small structured learner works without dialogue or memory enabled.

## Persistence and limits

The graph, passage revisions, population, private observations, attempts, reservations, outcomes and latest batch share the ordinary behavior checkpoint. Restore reconstructs the wake queue and local practitioner index. The opt-in world supports up to 100,000 enrollments, subject to the existing 128 MiB checkpoint limit. Large histories and verbose host IDs consume that budget. Check actual save receipts. Keep an older save for older binaries.

Run `python tests/check_autonomy.py candidate.zip --scale 10000` from the repository with an extracted runtime on PATH. For a v1 transition also supply `--previous-starter earlier.zip`. The population check measures one short, deliberately simple workload. Do not extrapolate that timing to a dense graph or a game renderer.
