# Comparing plans when a route disappears

Run `python -B -u tests/check_planner_forks.py starter.zip SHA256` under the [qualification guard](qualification.md). The [planning acceptance task](https://github.com/KennyG1990/society-sim/issues/31) holds the candidate and output. The probe needs Python 3.11 or later and a .NET 10 runtime. It extracts one trusted package into a temporary folder. No game or model is needed.

## What changes

Seeds 1200–1205 choose operation identifiers, registration order, costs and durations for chains of three, four or five actions. The host defines possible transformations. Each one needs its own finite input and, after the first, the previous output. Only the final operation can satisfy the objective. An intermediate gain is too small to pay its own cost. This prevents an ordinary two-action planner from collecting a reward at every step.

Both planners start at the lab, see its store, cross a bridge and visit the hub. The extended planner also gets a deadline and sufficient lookahead. The host offers no advice. Apply one of five conditions to both planners at the same absolute time for each seed.

- Keep both exits open.
- Close the bridge as the extended planner starts its return journey. The second exit still leads to the lab.
- Close both exits at that instant. Preserve the actual costs of stranded work.
- Withhold one necessary input from the start.
- Leave all stock available and omit one operation from the action catalog.

For each planner and condition run continuously and again with cold reopens on tick 2 and the scheduled intervention tick. Replay each one-event page. Verify the observed route, the blocked step, every completion, inventory, pending units, levels and final save bytes. Count search expansions once per new actor turn. Settlement events and page retries are excluded from the expansion sample.

## What the scores mean

A separate shortest-path search over location and completed stages calculates the earliest feasible finish. It knows the map and charges one lost tick on the forced detour. It never passes this answer to the simulation. The ordinary and extended planners face the same world. Regret is the gap between the attainable final level and the achieved level in need units at tick 36. A missed feasible goal has regret 100. An impossible goal has regret zero and is counted separately. Report costs of executed operations separately from travel time. Cost includes completed prerequisites even when work is stranded.

A separate measurement check compares fresh predictions, requires a different observer for replication, then changes the law by a fixed amount. A missed prediction must invalidate the finding. Replaying obsolete inputs cannot restore it. The study checks a bounded mathematical vocabulary. It cannot establish general scientific discovery.
