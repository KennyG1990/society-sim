# V4-S2 · Audited Host-Attested External Need / Condition Deltas

[Society Sim v4](https://github.com/KennyG1990/society-sim/issues/174) · Origin [#172](https://github.com/KennyG1990/society-sim/issues/172) · Priority 2 of 6 · [Previous](2026-12-16-reconcilable-targets-topology.md) · [Next](2026-12-16-multi-input-bom-shortage-dispatch.md)

## Outcome

Provide an audited, idempotent host operation (`reportNeedDelta` / `ExternalNeedDelta`) allowing real-time hosts to attest external physical changes to a participant's tracked need levels (bounded to `0..NeedRule.Capacity`) with deduplication by `EventId`, optional scheduler wake when crossing `Threshold`, and typed `DeltaFeed` visibility without inventing synthetic `ActionRule` or `Target` entries.

## Contract and boundaries

- Zero overhead or checkpoint schema additions for actors or worlds that never invoke `reportNeedDelta`.
- Enforces `World`, `EventId` idempotency (conflicting payload for an existing `EventId` throws `InvalidOperationException`), active non-retired actor validation, valid `NeedId`, nonnegative aligned `Tick`, bounded `Delta` clamped into `[0, NeedRule.Capacity]`, and `DeltaFeed` emission when subscribed.
- Replay, checkpoint serialization, and fork budget rules (`CheckForkMutation` / `RecordApplied`) apply uniformly across `plain`, `br1`, and `br2`.

## Build order and executable checks

1. Extend `BehaviorDefinitions.cs`, `Behavior.cs`, and `BehaviorCheckpoint.cs` with external need-delta state and bounded deduplication log.
2. Wire `Autonomy.cs` wake-on-threshold recalculation (updating `Priority` and `Due` when enrolled and safe) without disrupting pending host steps or `ActionRule` execution.
3. Expose `reportNeedDelta` and capability versioning in `ModuleCatalog.cs`, `EngineSession.cs`, `ModuleCommands.cs`, docs, `HostContract`, and a dedicated negative-control Python suite registered in `tools/verifier-policy.json`.

## Acceptance and recovery

Disprove via negative controls: duplicate `EventId` replays idempotently (`applied: false`); mismatched `EventId` payload throws; retired actors and unknown `NeedId` fail loudly; external positive delta prevents redundant consumption on the next autonomous scheduling cycle.
