# Resumable procedure checkpoints v1

Check `procedureProgressVersion: 1` on `behavior`. By default operations remain atomic unless `resumable: true` is declared in `defineProcedure` (requires `duration >= 2`).

## Checkpointing uneven irreversible work

When a resumable operation has already consumed inputs or applied need effects before completion—and therefore cannot use `cancelOperation` (verified unconsumed) or refusal—call `checkpointOperation` (`OperationCheckpoint`):

```json
{"actorId":"tech","orderId":"ord-1","subjectId":"sample-1","authority":"lab","assignment":0,"identity":1,"token":"...","checkpointId":"cp-1","tick":2,"siteId":"lab-1","source":"lab","procedureId":"prep","version":1,"operationId":"extract","progress":50,"remainingDuration":2,"intermediateCondition":"solubilized","reason":"restBreak","consumedUnits":3,"remainingUnits":1,"appliedEffects":[{"needId":"energy","delta":-20}],"remainingEffects":[{"needId":"energy","delta":-10}]}
```

- **Monotonicity & conservation:** `progress` must strictly increase (`> priorProgress`, `1..100000`), `remainingDuration` is `1..10000`, cumulative inputs (`consumedUnits + remainingUnits == totalReq` for single-resource ops; per-resource `consumedInputs` + `remainingInputs` matching `op.Inputs` for bill-of-materials ops) and cumulative `appliedEffects` + `remainingEffects` matching `op.Effects` must never roll back and must conserve exact totals. Only deltas (`current - prior`) not yet debited are deducted from reserved stock and actor needs; unused remainder reservations and any active operation `CapacityClaim` release cleanly.
- **Timing & custody:** Allowed both early (`tick < dueTick`) and at-due (`waiting: true && tick >= dueTick`), preserving `intermediateCondition`, holder custody, and cleared shortage claim expiry. Repeating an identical durable checkpoint request returns `applied`/original `checkpointed` event idempotently; conflicting/duplicate `checkpointId`s anywhere on the save, rollback of confirmed progress/costs, or unknown physical outcomes fail validation.

## Resuming or abandoning progress

Call `continueOperation` (`OperationContinuation`) with `decision: "resume"` or `"abandon"` once any active step is cleared:

- **Paused autonomy:** While `orderStatus.operationProgress.state == "paused"`, `orderStatus` reports `blocker: "paused"`, `recovery: "resumeOrAbandon"`, allowing the holder to rest, address needs/duties, or transfer custody without blocking.
- **Resume (`"resume"`):** Transitions `operationProgress.state` to `"ready"` and schedules only `remainingDuration`, `remainingUnits`/`remainingInputs` (non-zero entries only), and non-zero `remainingEffects` (re-acquiring fresh `CapacityClaim` slots if configured). Refusal or `cancelOperation` on a resumed attempt releases only the remainder reservation without undoing confirmed checkpoint consumption.
- **Abandon (`"abandon"`):** Keeps real `intermediateCondition` and irreversible costs; marks the order `"unrecoverable"` (`returnOrder`) unless another operation in the procedure starts from `intermediateCondition`. A confirmed `reportPassiveChange` while deposited invalidates active `operationProgress` (while retaining checkpoint ID history and irreversible consumption) so subsequent pickup, salvage, delivery, or return follows the observed physical condition.

See `tests/check_procedure_progress.py` and `tests/HostContract/ProcedureProgress.cs`.
