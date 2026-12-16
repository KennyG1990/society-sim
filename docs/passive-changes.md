# Passive condition changes for deposited subjects

Check `passiveChangeVersion: 1` on `behavior` (`behavior` + `identity`). Stationary deposited subjects ([stationary custody](stationary-custody.md)) may undergo externally observed passive transformations while unattended—such as a laboratory sample curing, refrigerated cargo warming or spoiling, or eggs developing during an adult's absence.

Passing time alone never alters a subject's condition or counts as physical evidence. Every transition requires an explicit host attestation matching a versioned `passiveTransitions` edge on the order's `Procedure`.

## Declare allowed transitions

A `Procedure` may declare optional `passiveTransitions` (1–32 distinct `(input, output)` transitions):

```json
{
  "id": "cure-sample",
  "version": 1,
  "operations": [
    { "id": "rechill", "input": "warm", "output": "cured", "duration": 2 }
  ],
  "passiveTransitions": [
    { "id": "cure", "input": "raw", "output": "cured" },
    { "id": "cool-loss", "input": "raw", "output": "warm", "minElapsed": 1 },
    { "id": "spoil", "input": "warm", "output": "spoiled", "terminal": true }
  ]
}
```

- `minElapsed` (optional, ticks): minimum elapsed ticks since the deposit (or prior passive transition in the same deposit generation) before that edge may fire.
- `terminal` (default `false`): marks an absorbing outcome such as spoilage that makes the order unrecoverable (`blocker: "unrecoverable"`, `recovery: "returnOrder"`).

## Attest observed changes

Report observed passive transitions via `reportPassiveChange` while the batch is in active stationary custody (`depositOrder` active, no pending `collect`):

```jsonl
{"id":1,"op":"reportPassiveChange","data":{"orderId":"job","observationId":"obs-cure-1","source":"observer","tick":3,"siteId":"lab","depositRevision":1,"subjectId":"sample-1","quantity":2,"priorCondition":"raw","observedCondition":"cured","expiresAt":20,"observerId":"sensor-1"}}
```

The engine validates every receipt strictly:
- `depositRevision` must match the current `DepositRevision`; stale deposit generations are rejected.
- `source` must match the deposit/order source (`d.Source`); `siteId`, `subjectId`, `quantity`, and `priorCondition` must match live custody without altering quantity or custody.
- `observerId` (optional): if provided, must resolve to a non-retired identity that is either the current holder or holds the `witness` capability, and if enrolled in autonomy must be physically present at `siteId` (if `survey` is provided, verifies a fresh accessible facility report at `survey`). Un-enrolled external observers (`witness`) or host source attestations (`observerId: null`) work when the holder is absent.
- `(priorCondition, observedCondition)` must appear on `procedure.passiveTransitions`, respecting `minElapsed`.
- `reportPassiveChange` never mints product, completes labor (`completed` is unchanged, zero skill gain), or releases stationary deposits / `#189` custody capacity slots.
- Identical replay by `observationId` returns `applied: false` with zero side effects, even across collect, return, delivery, or checkpoint reload. Conflicting payloads for an existing `observationId` are rejected.

## Replanning, recovery and expiry

After accepting `reportPassiveChange`, the holder wakes and replans automatically:
1. If the batch still awaits a passive transition toward a reachable condition, `orderStatus` shows `blocker: "waiting"` and the holder may attend to unrelated work.
2. When `observedCondition` becomes collectable (either `final` or an input to a recovery operation such as `warm -> rechill -> cured`), a fresh `reportPickup` with `condition == observedCondition` and `state: "ready"` unblocks collection—even before `deposit.readyAt` when urgent recovery is needed.
3. If `expiresAt` is set (`orderStatus` exposes `conditionExpiresAt` and `lastPassiveChange`), planning enforces completion strictly before `expiresAt`. Once `tick >= expiresAt`, `orderStatus` reports `blocker: "expired"` (`recovery: "returnOrder"`), and any pending or attempted `collect`, `operate`, or `deliver` with `success: true` is rejected—an expired batch can never count as a delivered final product.
4. When a passive transition is `terminal: true` or lands on a dead-end condition with no remaining operation or non-terminal passive path to `final`, `orderStatus` reports `blocker: "unrecoverable"` (`recovery: "returnOrder"`). Confirming `returnOrder` closes the order and frees any bound `#189` custody capacity slot. For an unclaimed stationary shortage deposit (`b.Unclaimed == true`), `cancelShortageOrder` accepts optional `siteId`, `depositRevision`, and `reclaimedBy` matching the active deposit to reclaim custody and release any bound capacity slot cleanly.

See `tests/check_passive_changes.py` for end-to-end host and mixed-mode examples covering lab sample curing, cargo cooling loss/recovery, expiry rejection, unrecoverable spoilage, and tamper guards.
