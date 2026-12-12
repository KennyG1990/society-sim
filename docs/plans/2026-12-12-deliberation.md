# Longer plans and reproducible experiments

[Portable societies](https://github.com/KennyG1990/society-sim/issues/16) · Scope v1 · Priority 4 of 6 · [Previous](2026-12-12-ownership-trade.md) · [Next](2026-12-12-institutions.md)

## Outcome

A host supplies permitted operations, measurable effects and constraints. Individuals can choose longer goals, propose combinations and reject bad ideas. Measure improvements over the [two-action planner and supplied search](../autonomy-rules.md). Experimental claims stay separate from world rules. Use P2 for reports and P3 when materials have owners.

## Build order

1. Represent competing ambitions with deadlines, expected gain, uncertainty, opportunity cost and a reason for abandoning them. Evaluate only perceived facts. Bound the frontier, depth, memory and expansions per tick. Persist enough state to resume search without starving imminent needs.
2. Allow combinations of generic material properties and operations to produce intermediate items. Track resource consumption, tool wear and negative results. Distinguish discovering a parameter from discovering a useful sequence. Prohibit arbitrary executable rules from an untrusted adapter or model.
3. Choose measurements that distinguish rival hypotheses, reserve a held-out observation and require independent replication before a finding enters shared use. Revise contradicted knowledge without rewriting the original record. A learner may apply a prior finding to an unfamiliar problem.
4. Add optional asynchronous model suggestions only behind explicit host configuration, validation, deadlines and spend limits. Test with a deterministic stub. No hidden model requirement or per-actor polling.

## Acceptance and recovery

The planner owner supplies a generated three-or-more-operation task invisible to the baseline, a blocked prerequisite, a misleading correlation and a changed underlying law. Compare planner versions on fixed seeds, reporting successes, regret, cost, p95 and worst expansions, starvation and failed predictions. Include an impossible world. A false claim must not become a recipe through repetition. Remove a route mid-plan and compare reload against uninterrupted continuation. Reject invalid model suggestions and preserve a deterministic offline path. The independent evaluator withholds a novel combination and reruns without changing engine source. Fall back to bounded decisions at the budget limit. Preserve existing commitments on disable.
