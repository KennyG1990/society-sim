# Bring one actor into the game

Run `python handoff.py` in an extracted starter, or `python examples/modules/handoff.py` after a Release build. A builder starts a job offscreen. The example host takes it over, places one marker and disconnects before acknowledging it. Two reopens recover one placed marker and two remaining tiles. A rewind into a separate timeline declines the job and retains three tiles. The marker is a SQLite row in a temporary directory. A running game must supply its own physical integration.

## Choose authority once

Use the [autonomy setup](autonomy.md) with identity and behavior enabled. Look for `handoffVersion: 1` on the behavior descriptor. Set `execution` to `mixed` in `setupAutonomy` on a new world. Register and enroll actors as usual. They start in simulation at revision 0. Existing fixed modes stay fixed. The world still has one schedule. A transfer preserves the actor's place, due tick, pending token and reservations. It gives the game responsibility for performing a step. The engine keeps choosing steps and accounting for its own stock and needs.

Use one adapter writer. Bind callbacks to stable actor IDs, including the scene object's lifetime. Discard callbacks from a recycled handle. A session ID rejects stale traffic and is not a credential. The engine does not authenticate another client or control a renderer.

## Connect the loop

| JSON operation | C# entry | Contract |
| --- | --- | --- |
| `executionStatus` | `ReadExecution` | With empty data, read sessionId, tick and batch. With actorId, also read executor, revision, turns, place, waiting, step if pending and the last applicable receipt. |
| `advanceAutonomy` | `AdvanceAutonomy` | Include the live sessionId with the usual until, budget, batch and optional contextId. Check waiting actors even when caught up. |
| `setExecutor` | `SetExecutor` | Pass sessionId, actorId, current batch, current turns, current step token if pending, next revision and the new executor. A retry of the latest identical transfer returns false for applied. Read current status after any race. |
| `respondExecution` | `RespondExecution` | After waiting becomes true, send actorId, sessionId, current revision, token and Boolean success. The last identical result under that owner can be retried. A conflicting or superseded reply fails. The fixed-mode respondAutonomy API cannot settle mixed work. Add `outcomePending: true` when the real result will be [reported later](autonomy.md#report-the-real-result-later). |

Example using the packaged Python client and helpers, with an enrolled actor named maker. Keep the physical host's request tied to the original session, revision, actor and step.

```python
from handoff import switch, respond

current = switch(game, "maker", "host")
batch = game.call("advanceAutonomy", sessionId=current["sessionId"],
                  batch=current["batch"] + 1, until=current["tick"] + 1, budget=64)
current = game.call("executionStatus", actorId="maker")
if current["executor"] == "host" and current["waiting"]:
    # Adapter function. Return None while the physical outcome is unknown.
    outcome = read_or_apply_once(timeline, current)
    if outcome is not None:
        game.call("respondExecution", **respond(current, outcome))
```

Poll remaining actors and continue consecutive batches. New actions and movement can be animated before due. Authorize an irreversible effect only after confirming the current step, game preconditions and ownership. An earlier batch describes historical work and may replay unchanged after a handoff. Never use it alone as permission.

## Leave and return

* **Clean boundary.** Use `switch(game, "maker", "sim")` when there is no pending step. The next turn uses the same identity and state.
* **Still moving or working.** Stop physical execution, verify nothing was applied and call `switch(game, "maker", "sim", unexecuted=True)` before the due tick. The engine continues the same step. If a real interruption should prevent success, keep host control and report failure at the due boundary.
* **Due or uncertain.** Stop issuing physical work for that step. If a batch stopped on a tie, continue until waiting is true. Reconcile with the host's effect record. A timeout never releases the reservation. A further batch can advance peers. If success conflicts with a closed passage, missing permission or expired input, pause and reconcile the state or restore a consistent pair. Never turn confirmed success into a refusal.
* **Restart or rewind.** Pair host state with the verified engine checkpoint shown in `paired_save.py` at one boundary. A reopened engine has a fresh session ID even for identical save bytes. Discard old transport messages. Locate the original physical result by durable timeline, actor and step token. Verify ownership, generation and the current pending step before constructing a fresh reply. For a branch, restore the corresponding host snapshot, isolate its effect history and use a fresh contextId for new steps. Preserve prior generations.

In the sample, the journal row itself represents the effect. Keep the effect and its deduplication record atomic in your host or provide a reliable way to inspect an uncertain result. A separate log written after an irreversible operation leaves a crash window. A host without either capability must keep the work unresolved until it can recover safely. This protocol covers autonomous behavior. Separate workday inventories and physical cargo still require explicit bindings.
