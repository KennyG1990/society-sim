# Longer plans and falsifiable measurements

## Compete for time

Check `projectVersion: 1` on deliberation. Keep the default one-ambition protocol below for reactive behavior. Including `rivals`, even an empty array, opts into proactive search with a saved cursor. Example `setAmbition` after enrolling x and defining both levels for x

```json
{"actorId":"x","needId":"progress","revision":1,"deadline":40,"importance":3,"budget":12,"depth":4,
 "rivals":[{"needId":"repair","deadline":10,"importance":5,"confidence":80,"opportunityCost":20}],
 "adviceLimit":2}
```

The primary and up to seven distinct rivals share one search budget. Each can finish on its deadline. A score uses the reduction in weighted squared deficit times importance and confidence (1–100 percent, primary 100), minus opportunity cost (0–10¹² utility points, primary zero). Count the largest positive objective benefit once (unnamed needs earn no positive objective credit). Subtract impairment to other levels, operation and travel costs. Compare expected benefit per elapsed tick. A recovery action can preempt a long first step. The existing work and duty checks still arbitrate. The decision authorizes no physical outcome.

Inspect `actor.search` in `autonomyStatus`. The search goes through all plans of one step first, then through those of two steps and so on. If something is suggested, all plans that begin with it come right after the single steps, and then the rest. A budget stop with cursor and frontier retains the next branch. Uncovered needs still compete by value against a goal, sustained activity, or fallback plan when exploring unseen places, while open commitments and agreement rights remain protected and a paused search only holds back exploration when no plan is chosen. Each turn rechecks up to depth minus one prefix edges in addition to the reported new expansions, and goes over the beginnings of longer plans again. It looks at no more than budget times depth steps in all, apart from the rechecked ones. Changed place, options, advice or revision invalidate the cursor. No unexecuted gain survives, except [in danger](autonomy-rules.md#transient-hazards-and-shelter-seeking-transienthazardsversion-1): there the step they set off for keeps its value until the search has been through every plan that begins with it, and only something better takes its place. Check objective, reason (including budget, noPlan, ordinary, urgent, deadline, satisfied and scored), depth, value, expansions and rechecked. NoPlan only covers the perceived bounded options. A new revision replaces the whole set without cancelling a pending step.

## Optional asynchronous hint

Leave adviceLimit absent for no external advice. The host can reserve its own spend before asking a provider and submit at most one result per actor and revision. Example `suggestAction` once a defined action called join exists

```json
{"actorId":"x","revision":1,"adviceId":"r7","actionId":"join","until":8,"cost":1}
```

Use integer cost units agreed by the adapter. Limit 0–1,000,000. Zero permits free results only. The host controls timeouts and actual charges. The engine makes no calls. It validates the result and prioritizes eligible options for that action before the 16-option cutoff. It cannot waive stock, time or capability checks. Superseding the action version or reaching until removes priority. Retrying the identical receipt during the same revision is inert even after expiry. A different result needs a new ambition revision. Never combine adviceLimit with a fixed suggestion. Offline controls and a deterministic stub are in `tests/check_projects.py`.

## Comparing rival explanations

When the catalog advertises `comparisonVersion` 1, add `"mode":"compare"` to the first `measure` in a new study. The original linear protocol is still the default. The host supplies actual measurements. Each time, query `studyStatus` and measure the returned `nextInput`. Start at any allowed integer. The first observer takes four readings and all further samples until awaitingReplication. A different observer must perform that trial.

The engine fits constant through cubic finite differences and checks recurring patterns of length 2–4. In comparing it chooses an unseen input among the next 16 that separates the largest number of rival predictions. A deciding sample never counts as a held-out test. One survivor enters predicting, then awaitingReplication after a successful fresh test. A contradiction invalidates the forecast and starts a new sample series. Earlier receipts remain in the save. A replicated result still describes a pattern in the measurements. It cannot install a game rule.

For a single remaining candidate, inspect parameters and prediction. Let n equal (input − origin) × direction. Difference parameters multiply 1, n, n(n−1)/2 and n(n−1)(n−2)/6 respectively. Period parameters list successive observed values, repeated cyclically from n=0. Predictions outside signed 64-bit range are omitted. Use inputs and measured outputs within ±1,000,000. No inference provider is involved.

The comparison series keeps its initial direction after a contradiction. Skipped inputs stay behind the last probe so a new prediction trial cannot reuse an earlier reading.

## Portable LLM decision packets (`decisionPacketVersion: 1`)

With `decisionPacketVersion: 1` on `deliberation`, hosts can prepare bounded legal move sets and validate advisory LLM choices via `prepareDecision` and `resolveDecision` without delegating rule authority to the model. An accepted choice is advice and starts nothing: to have the actor do it, [turn it into a commitment](decision-packet.md#carry-out-an-accepted-choice). When `affect` (`affectVersion: 1`) is also enabled, non-neutral stress/grief/morale gently biases utility within `[70%, 120%]` bounds and surfaces audience-scoped affect state on `DecisionPacket`. See [the decision-packet wire spec](decision-packet.md) and [affect](affect.md).

## Original reactive planning and default measurement protocol

Enable identity, behavior and deliberation. Add needs, resources, actions and an enrolled actor as in [autonomy](autonomy.md). `setAmbition` accepts actorId, an existing needId, revision starting at 1 and an absolute deadline. Importance is 1–10. Depth is 3–6 and budget is 1–512 expansion attempts per decision. An optional suggestion must be a defined action ID. No provider is contacted.

The bounded search considers up to 16 available choices from remembered sites. It projects travel, costs, decay, input levels and stock. It compares the result to the ordinary planner, commits only the next step and replans after settlement. It goes through all plans of one step first, then through those of two steps and so on. If something is suggested, the plans that begin with it come right after the single steps. So nobody misses doing something right away because there are too many plans that begin with something else. Inspect actor.search in `autonomyStatus`. A small budget can miss a viable plan. A saved step resumes. Search scratch space is discarded. Action definitions and their effects still come from the adapter.

Longer plans compete on expected gain per elapsed tick. A step must improve at least one level after decay and capacity limits. Familiarity with the first step cannot increase the projected reward above the entire sequence's gain. The ordinary plan remains the fallback.

For a study call `measure` with eventId, study, actorId, input and output. Only witness-capable actors submit readings. Inspect `studyStatus` with study and optional input. The host supplies measured integers in ±1,000,000. After the initial sample, supply the requested nextInput. The original observer fits a line with two samples and checks a held-out third. A distinct observer must measure the fourth. The status progresses from sampling through predicting and awaitingReplication to replicated. A conflicting measurement returns the finding to sampling and increments contradictions. This tests a supplied linear family. A finding does not install a new world rule or modify stock.
