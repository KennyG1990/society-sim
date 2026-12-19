# V4-S5 · Discretionary Off-Duty Social, Leisure & Self-Maintenance Intents

[Society Sim v4](https://github.com/KennyG1990/society-sim/issues/174) · Origin [#172](https://github.com/KennyG1990/society-sim/issues/172) · Priority 5 of 6 · [Previous](2026-12-16-transient-hazards-shelter.md) · [Next](2026-12-16-social-exchange-deltas.md)

## Outcome

Allow opt-in discretionary off-duty intents (social visits, gathering sites, low-stakes self-maintenance) weighted by existing `Social` trust/affinity, `Affect` mood/morale, and learned actor preferences when no critical need deficit, active goal, work order, or hazard demands attention.

## Contract and boundaries

- Strictly opt-in via action/site tags or per-actor discretionary scheduling policies; disabled by default so existing deterministic idle schedules and `.town` compatibility remain byte-identical.
- Strictly lower precedence than urgent need deficits, active commitments, shortage orders, and transient hazards — preempted immediately whenever higher-priority work or safety conditions arise.
- Never consumes scarce work-reserved stock or routes through embargoed, ostracized, or hazardous sites.

## Build order and executable checks

1. Add opt-in discretionary policy fields on action rules / site tags / enrollment profiles with backwards-compatible checkpoint defaults.
2. Integrate discretionary peer/gathering candidate scoring inside `AutonomyPlanning.cs` using bounded `Social`, `Affect`, and `PersonalMemory` signals with instant preemption checks.
3. Wire `ModuleCatalog`, `EngineSession`, `ModuleCommands`, docs, `HostContract`, and negative-control tests verifying priority preemption and zero interference with existing convergence suites.

## Acceptance and recovery

Disprove via negative controls: active need deficits, work commitments, or active hazards always preempt or block discretionary leisure; ostracized/high-resentment targets are excluded; worlds without opt-in discretionary rules produce bit-identical ticks and checkpoints.
