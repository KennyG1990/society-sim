# Personal route learning v1

Enable identity and behavior. Check routeLearningVersion 1 in the module catalog. The adapter describes a directed [habitat](habitat.md). Distinct alternatives need distinct exits, for example via two intermediate sites. The engine never sees collision geometry. If the host sends only an origin and destination, the engine cannot learn which of two unreported paths was used.

## Opt in

After enrollment and before a step starts, use the following commands. Leave the policy unset to use the existing map estimates.

```jsonl
{"id":1,"op":"setRouteLearning","data":{"actorId":"a","revision":1,"context":"light"}}
{"id":2,"op":"routeStatus","data":{"actorId":"a","siteId":"depot"}}
```

A replacement needs the next revision. A different context starts empty. Omitting context disables learning and clears history. A repeated identical policy is inert. Keep each actor's diagnostics private. The adapter decides who can inspect them.

## Confirm and inspect

Use advanceAutonomy and the ordinary [execution receipt](handoff.md). On journeys only, respondAutonomy or respondExecution can include elapsed, the measured integer travel time in simulation ticks. It must be positive, at most 10,000 and no greater than the time since departure. A delayed callback alone supplies no measurement. With elapsed omitted, successful trips use their agreed durations. A failed arrival adds a refusal. Never confirm an unknown result. Repeating a receipt cannot teach twice. The host controls access and hazards through its observations and execution decisions.

routeStatus returns the actor's remembered first hop via, physical travelTicks for the selected path and history. An unseen destination has no recommended hop. The optional rank for learned paths is in hundredths of a tick. The planner compares ranks, while scheduling and deadline checks use the physical duration. The next step still requires a valid exit. A route preference is evidence for the actor, never permission to override a closure.

## Model and bounds

- Each actor retains its last 32 distinct directed crossings, replacing an older entry on a new observation. Each entry has the estimate, learned duration, arrivals, refusals and last observation tick. Counts saturate at 16. New successes halve the refusal count. The first observed duration initializes the mean. Later samples contribute one quarter, rounded to the nearest tick.
- With n arrivals, confidence is floor(100 × n / (n + 3)). Add excess mean delay times confidence to the nominal rank, discount at most 10 percent for familiarity and add up to twice the nominal rank for refusals. The adjustment fades linearly over the habitat retention interval. A changed observed estimate invalidates the old adjustment. Expired history has no effect. This is a heuristic, not a calibrated probability.
- Known closures and retired sites still govern routing. A single failed trip excludes that hop immediately and temporarily penalizes the edge. A familiar route may be chosen over a faster one. An otherwise infeasible timed commitment can use the fastest known route. Learned preferences give no synthetic experience to other actors.

Run `python tests/check_routes.py candidate.zip` from the repository to compare two travellers, a disabled control, deadlines, closure, context changes, expiry and [delivery](procedures.md).
