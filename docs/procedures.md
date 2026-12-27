# Multi-stage orders v1

Check procedureVersion 1 on behavior. Enable identity and behavior. Use host execution or switch a mixed actor to host before assignment. Each operation, tool, qualification and condition is an adapter-defined ID. No external model is required.

## What the engine owns

An enrolled actor can hold one active order for a uniquely identified batch. The scheduler compares that order with ordinary needs and [commitments](commitments.md). It selects a feasible operation or [journey](route-learning.md), reserves real input stock and waits for the host to confirm each result. The host authenticates the actor and authority, supplies observations and executes physical effects. Keep its inventory journal and the engine checkpoint in the same generation. Never debit the same input a second time in another engine ledger.

## Effort and custody

With operationEffectsVersion 1, an operation may include `"effects":[{"needId":"reserve","delta":-30}]`. Define and enroll the need first. Supply 1–32 different nonzero deltas, each within its need capacity. Effects apply once per successful **batch** to its actual operator. Positive effects saturate at capacity. Omitting the field preserves the old behavior. The planner projects decay and may seek recovery even above the usual threshold. A transfer leaves earlier costs with the person who did that work.

Each operation is atomic. A confirmed interruption releases the reservation without consumption, partial credit or a need charge. Successful completion checks the actual tick again. If decay now makes payment impossible, reconcile with the host before reporting a refusal. Never invent a failure for completed physical work. See tests/check_operation_effects.py.

The transfer rules below describe carried items. For a fixed container use [stationary custody](stationary-custody.md).

## Stop unconsumed work before it is due

Check operationCancellationVersion 1. If the host has definitive evidence that a pending operate step incurred no effects, it can call cancelOperation before dueTick. The host must authenticate the operator and journal the absence of consumption. Missing replies, partial progress and uncertain physical outcomes must stay unresolved until reconciled.

```python
# Read privileged state for the authorized operator. The journal supplies evidence_id.
view = game.call("orderStatus", orderId=order_id)
w = view["pending"]
state = game.call("autonomyStatus", actorId=actor_id)
step = state["actor"]["step"]
proof = dict(orderId=order_id, subjectId=w["subjectId"], quantity=w["quantity"],
             siteId=view["siteId"], source=w["source"], condition=w["input"], failure="interrupted")
stop = dict(actorId=actor_id, orderId=order_id, token=step["token"],
            authority=view["order"]["authority"], assignment=w["assignment"], identity=w["identity"],
            tick=state["tick"], evidenceId=evidence_id, unconsumed=True, work=proof)
# In mixed execution also pass the current executionStatus sessionId and revision for this actor.
result = game.call("cancelOperation", **stop)
assert result["kind"] == "cancelled"
```

Allowed failure reasons are interrupted, unavailable and access. The receipt releases only this reservation. It preserves custody, levels and the deadline, and schedules the actor at the current tick. A fresh facility revision can permit retry of the same operation. A different feasible operation can compete immediately. After the due tick is reached, wait for the normal request and send the actual outcome. No early success, travel, pickup, delivery or ordinary action is supported by this command.

Keep the exact request for lost acknowledgements. A retry with the same owner, assignment and identity returns the original result while it remains the latest result for that order. Refresh only the session ID after a mixed-mode restart. A new result supersedes this receipt. The adapter owns the durable journal and unique evidence IDs. See tests/check_cancel_operation.py.

## Example

After binding actor a, enrolling them at site bench and making stock available at a local target, send the following messages at tick zero. The actor has the tag qualified. The depot is an observed exit. A resource called seal is already defined.

```jsonl
{"id":1,"op":"defineProcedure","data":{"id":"service","version":1,"operations":[{"id":"fit","input":"worn","output":"fitted","duration":2,"resource":"seal","units":1,"tool":"press","knowledge":"qualified"},{"id":"verify","input":"fitted","output":"tested","duration":1}]}}
{"id":2,"op":"openOrder","data":{"orderId":"return-1","actorId":"a","subjectId":"unit-1","quantity":2,"procedureId":"service","version":1,"condition":"worn","final":"tested","destination":"depot","deadline":30,"authority":"dispatch","source":"observer"}}
{"id":3,"op":"reportFacility","data":{"actorId":"a","siteId":"bench","source":"observer","revision":1,"tick":0,"access":true,"accepting":false,"tools":["press"]}}
{"id":4,"op":"reportFacility","data":{"actorId":"a","siteId":"depot","source":"observer","revision":1,"tick":0,"access":true,"accepting":true,"tools":[]}}
{"id":5,"op":"orderStatus","data":{"orderId":"return-1"}}
```

Use the ordinary advanceAutonomy loop. Inspect the step when the actor is awaiting. A crossing uses the existing travel receipt. A step with work requires that same response method plus a work object. For example, the evidence for a successful first step above is

```json
{"orderId":"return-1","subjectId":"unit-1","quantity":2,"siteId":"bench","source":"observer","condition":"fitted"}
```

The outer response still includes actorId, token and success. In mixed mode include the current sessionId and owner revision. A retry of the current identical response is inert. Reject callbacks from a previous mixed session. An unknown physical outcome stays pending. After reconnect, compare the active token with the host journal before retrying. Reconcile an effect already applied externally before changing its evidence. The adapter must not fabricate failure to unblock a job.

## Planning, custody and failure

- A procedure version is immutable. Specify input and output condition, duration per batch, optional inclusive start and finish-by end, optional capability and knowledge tags, tools (`tool` or distinct `tools[]` up to 16, never both), and either one resource + `units` per item or a multi-input bill of materials (`inputs`: 1–16 distinct entries of `{resourceId, units}` per item, never mixed with `resource`/`units`). Alternative transitions can bypass a step or change the tool set. The adapter attests learned skills through identity tags. The engine does not infer skill from a job title. Multi-input reservations are pre-validated and released/consumed atomically across `reserveWork`, `settleWork`, `reconcileTarget`, and `cancelOperation`. Check `multiInputBomVersion: 1` on `behavior`.
- With `passiveChangeVersion: 1` on `behavior`, a procedure may declare `passiveTransitions` (`id`, `input`, `output`, optional `terminal`, optional `minElapsed`) so host-attested `reportPassiveChange` can update a deposited batch's condition and optional `expiresAt` during worker absence. See [passive changes](passive-changes.md).
- With `inclinationVersion: 1` on `behavior`, operations may carry optional `family` tags so `setInclination` and witnessed family experiences influence multi-branch operation selection and shortage claims without blocking capable reluctant workers or overriding access/stock/deadlines. See [activity inclinations](inclinations.md).
- With `deliveryEndpointsVersion: 1` on `behavior`, omitting `endpoints` keeps exact `destination` delivery parity while passing `endpoints` (`1–32` `{siteId, preference?, capacity?}` entries) on `openOrder` or `postShortageOrder` allows host-observed failover, preference ordering, delivery capacity claims, and authority-revisioned `updateOrderEndpoints` updates with reconciliation before reroute. See [delivery endpoints](delivery-endpoints.md).
- With `procedureProgressVersion: 1` on `behavior`, setting `resumable: true` on an operation (`duration >= 2`) enables host-attested partial progress checkpoints (`checkpointOperation`) with cumulative irreversible consumption/effects conservation, mid-pause rest/recovery, and resumed remainder completion or abandonment via `continueOperation`. See [procedure progress](procedure-progress.md).
- With `borrowedAssetsVersion: 1` on `behavior`, hosts can track temporary custody of reusable singleton assets outside `WorkOrder` batches and `CapacityClaim`s (`borrowAsset`, `handoffAsset`, `updateAssetReturn`, `reportAssetState`, `assetStatus`) with prearranged return scheduling across order lifecycles, lender failover, custodian relays, and physical return settlement. See [borrowed assets](borrowed-assets.md).
- With `reusableCapacityVersion: 1` on `behavior`, an operation may declare `capacity: {"capacityId": "<id-or-kind>", "slots": 1, "perUnit": false}` against site capacity reported via `reportCapacity` without consuming target stock. Claims bind `(claimId, token, siteId, capacityId, orderId, operationId)` and either release on completion (`scope: "operation"`) or hand off to stationary custody (`scope: "custody"`). See [reusable capacity](reusable-capacity.md).
- With `shortageDispatchVersion: 1` on `behavior`, hosts can publish claimable `postShortageOrder` tickets (`ticketId`, `orderId`, `subjectId`, `quantity`, `condition`, `procedureId`, `version`, `final`, `destination`, `authority`, `deadline`, optional `requiredCapability`/`requiredKnowledge`/`requirePaidWork`, optional `shortageTargetId` + `shortageThreshold`, optional `commerceReference`, optional `claimTimeout`). Eligible idle `host`/`mixed` workers not owned by `workday`, `departed`, `inTransit`, or lifecycle-ineligible (`!CanWork`) claim open tickets deterministically (`importance`, `deadline`, `ticketId`). Hosts can also inspect/claim/release/cancel via `shortageStatus`, `claimShortageOrder`, `releaseShortageOrder`, and `cancelShortageOrder`. Untouched claims requeue cleanly (`shortageRequeued`, or `shortageExpired` on deadline expiry) on timeout, eligibility revocation, or `retireActor`; partial progress clears claim timeouts and preserves `condition`/`completed`/stationary deposits until explicit `releaseShortageOrder` or `transferOrder` (carried partial custody released at `siteId` without a stationary deposit requires the next claimant to be co-located at that `siteId`). See `tests/check_bom_shortage_dispatch.py`.
- Site identity persists independently of reports. Each report replaces one actor's view at one site. Use the current tick, consecutive revisions and the order's source, which defaults to its authority. Access controls work and accepting controls delivery. Tools are observed availability, with physical exclusivity enforced by the host. Optional resources name reported supply types worth investigating before a visit. Reports expire with habitat retention. The host supplies only information the actor can obtain.
- The search compares known locations and condition transitions, with at most 256 queued successors and 4,096 candidate evaluations per pass. If a preferred trip would leave too little time to deliver, it can retry the chain once using the fastest known routes. It can start a productive prefix for another specialist to finish. It replans at each step. Importance is 1–100, multiplied by 100 for comparison with ordinary actions. The engine does not recruit missing specialists.
- transferOrder requires orderId, actorId, recipient, authority and next revision. Both participants must be free at the same site. The new holder needs their own observations. Successful travel moves the batch with the holder. A refusal retains it at the origin. Finishing the final operation leaves it in custody. Only a confirmed deliver step at the named destination closes the order.
- A refusal carries success false, unchanged condition and failure set to unavailable, access, interrupted or destinationFull. Use changed for a confirmed different, nonfinal input condition in the catalog. Only report a refusal when no reserved units were consumed. An operation is atomic. Its input reservation is then released. New evidence or an alternative is required to retry. Report a new facility revision when conditions improve. The separate [partial activity contract](progress.md) covers divisible actions.
- orderStatus returns assignment, holder, last site, condition, pending intent or blocker and recovery. To retire an impossible order after returning custody externally, send returnOrder with orderId, actorId, authority, current assignment revision in assignment, siteId, subjectId, quantity and condition. Returned and delivered orders keep their historical subject ID. They cannot be opened again.
- A host-confirmed present witness with the witness capability may be named in work.witness. orderFact with orderId and witness returns only the most recent witnessed event if the audience matches. Protect the privileged orderStatus and actor APIs in the adapter. No automatic gossip or global disclosure.

Bounds per save are 256 procedure versions with 32 operations each, 8,192 current actor/site reports, 4,096 orders ([settled ones can go](limits.md)), 10,000 items per batch and the existing checkpoint byte limit. When opt-in `skills` is active (`skillMasteryVersion: 1`), confirmed `processed` / `delivered` completions are recorded cleanly as verifiable `<orderId>/<token>` receipts for [skill progression](skills-crews.md); cancelled and refused attempts earn zero skill gain. Use the executable examples in tests/check_procedures.py and tests/check_order_recovery.py with a starter ZIP.
