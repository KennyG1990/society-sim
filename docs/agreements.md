# Ask an actor to choose terms

## Offers from an external controller

With behavior `externalOfferVersion` 1, bind the controller as an identity without a simulated schedule. Add its current `identityRevision` to the proposal alongside `other`. Peer offers omit this field. The host authenticates its controller and authorizes exactly one set of terms.

```python
proposal = dict(proposalId="shift", revision=1, actorId="worker", other="dispatcher",
                identityRevision=1, authority="desk", expires=now+4,
                terms=[dict(termId="day", actionId="sort", version=1, targetId="bay",
                            start=now, end=now+8)])
game.call("permitOffer", world=world, proposal=proposal, revision=1,
          tick=now, until=now+3, permitted=True)
game.call("submitOffer", **proposal)
key = {k: proposal[k] for k in ("proposalId", "revision", "actorId", "authority")}
response = game.call("considerOffer", **key)
```

Use a registered agreement-only action and matching target. `EngineSession.PermitOffer` accepts the same permission. Send the next permission revision per proposal ID and external party to renew or revoke it. A change to any term requires a new permission and the usual proposal revision. Permission ends at `until`, at most 1,000 ticks and no later than proposal expiry. An authorized duty still requires normal execution and confirmation.

A save holds 65,536 permission records: one per proposal ID and external party, and one per actor and listener for [`reportReach`](help-seeking.md). When the list is full, a new record drops the one that ended longest ago, if that was before the current tick:

- An offer permission ends when its proposal expires. If you permitted several versions, the latest expiry counts.
- A reach record ends when its actor retires. While the actor lives, each new listener takes a place for good.
- If nothing has ended, the call is refused with `The limit 'externalObservations' is reached: 65536.` and nothing changes.

After a drop, the first permission for that proposal ID and party may have any revision from 1, so your own count can simply go on. After that, each revision must follow the last. Engines from before this rule can't open a save that holds offer permissions, because it also stores when they end. In a save from such an engine, permissions count as ended in the tick it is first opened, or when the offer they belong to expires, if that is later.

On reconnect, refresh the host observation with the next permission revision. Embedded hosts call `DisconnectAdapter()` before changing controllers. An old grant, reach report, or cached decision cannot authorize new work. To end an unresolved offer, withdraw it. Neither a grant nor an endorsement proves work occurred or transfers money.

Check agreementVersion 1 on behavior. Bind and enroll both parties. The actor decides whether to take on a timed responsibility offered by the other party. Each permitted exchange is one atomic action with known benefits and costs. The adapter authenticates the parties, checks legal authority and executes host-owned effects.

## Define what can be exchanged

Define the needs access and reserve, a slot resource and a stocked desk target visible to the actor. This example assumes a current tick of zero. The actor must have both needs.

```jsonl
{"id":1,"op":"defineAction","data":{"actionId":"shift","version":1,"agreementOnly":true,"duration":2,"resourceId":"slot","units":1,"effects":[{"needId":"access","delta":10},{"needId":"reserve","delta":-1}]}}
{"id":2,"op":"submitOffer","data":{"proposalId":"p","revision":1,"actorId":"a","other":"b","authority":"broker","expires":4,"terms":[{"termId":"early","actionId":"shift","version":1,"targetId":"desk","start":0,"end":6},{"termId":"late","actionId":"shift","version":1,"targetId":"desk","start":6,"end":12}]}}
{"id":3,"op":"considerOffer","data":{"proposalId":"p","revision":1,"actorId":"a","authority":"broker"}}
```

The first term is the proposal. Up to seven more terms specify permitted counters. Use distinct term IDs. Use different versioned actions to vary the exchange. Agreement-only actions cannot be picked as ordinary activities or assigned directly. Their authorization mode is fixed. Divisible work and experimental calibration are outside this contract.

## Interpret the decision

Read decision, reason, tick and expires. Only accept and counter include termId and token. Decline and defer provide no authorization. The same revision returns the same decision while open. To reconsider, submit the next revision. A revised offer supersedes old consent.

The actor checks capabilities, observed supply, remembered routes, available time and conflicting duties. Feasible terms compete by the existing weighted reduction in need deficits less cost and travel, adjusted for experience and the relationship with the proposer. Neutral trust is 50. Below that, each missing point also raises the minimum benefit by 10. The first highest positive value wins. These are simulation policy choices. No private score, trust history or personal evidence appears in the response. An adapter can still infer preferences through repeated queries, so restrict access.

If the world has never used social, the actor uses neutral trust. Restore parked social history before asking for a decision or approval. This prevents a host from bypassing remembered unreliability by disabling the module.

## Authorize and settle

```python
key = dict(proposalId="p", revision=1, actorId="a", authority="broker")
reply = game.call("considerOffer", **key)
if reply["decision"] in ("accept", "counter"):
    # The host must approve the exact chosen term, including any counter.
    game.call("authorizeOffer", **key, termId=reply["termId"],
              token=reply["token"], approved=host_approves(reply["termId"]))
view = game.call("offerStatus", **key)
```

A false approval records a veto. Use withdrawOffer with the key before authorization. Consent binds the world, parties, revision, action definitions, chosen term and decision tick. The token detects mismatches. Host authentication and pairing saves with the correct branch remain essential.

Approval rechecks the choice before expiry and adds a single timed [commitment](commitments.md). An identical authorization retry is inert. The first overlapping authorization wins. Incompatible duties and changes to the approved action stay blocked through its window. Status authorized records the agreement. Check the goal and execution result for actual fulfillment.

Advance normally. No resource moves during consideration or approval. The scheduler can still choose an urgent need. A late host success requires reconciliation. Successful execution consumes the declared input and applies the signed effects once. These effects model the actor's side of the exchange. A separate settlement system must cover any counterparty payment. No automatic bilateral transfer occurs.

A save holds 4,096 proposals, and an actor's agenda 32 entries, and one more if that's a share of a group's work that was taken back while they were in the middle of it. That one goes when something new needs the place. New approvals prune expired negotiated entries from that agenda.

When the list is full, a new offer drops the agreement that ended longest ago, with ties going by proposal ID. Only agreements that ended before the current tick can go:

- An offer ends when it expires. An authorized one lasts at least until its chosen term ends. For a linked bundle that is `validUntil`, or the tick it was withdrawn or terminated.
- Duties of a dropped agreement leave the actor's agenda, along with any directions for them.
- An agreement stays while the actor's current step may depend on it, or while open help from `setHelpPolicy` or `setHelpConcern` names its duty. An actor's last agenda entry goes only when no other agreement can, and never while the actor has a step under way or has already worked in the current tick.
- If nothing can go, the offer is refused with `The limit 'agreements' is reached: 4096.` and nothing changes.

A dropped proposal is unknown to `offerStatus`, and its ID can be used again from revision 1. Permission revisions from `permitOffer` carry on where they were, unless [that record was dropped too](#offers-from-an-external-controller). Resubmitting the dropped offer itself is refused, because it has expired. Withdrawals carry no tick, so don't reuse the ID, actor and authority of a withdrawn offer while your host might still repeat the withdrawal: the repeat would reach the new offer, even in a later tick.

Run tests/check_agreements.py with a starter ZIP for both vocabularies, vetoes, conflicts and rewind.

## Indivisible bundles of linked rights and recurring duties

With `behavior` `linkedAgreementVersion` 1, each option (`OfferTerm`) can instead group up to 8 bounded obligations (`duties`) and up to 8 conditional entitlements (`rights`) under one `validUntil` horizon and explicit `withdrawal` policy while retaining one revision, authority and consent token:

- Register host-owned conditional access with `reportEntitlement` (`world`, `entitlementId`, `authority`, `revision`, `tick`, `until`, `available`, `exclusive`, optional `siteId`, `targetId`, `eligibleActors`, `requiredTag`, `reason`). Inspect registered entitlements and active exclusive claims with `entitlementStatus`.
  - A save holds 4,096 entitlements. When the list is full, a new one drops the one whose `until` passed longest ago, with ties going by ID. Those that no agreement names go first.
  - One that agreements name goes only together with all of them, and only if each may be dropped by the rules above. If that would take an actor's last duties, it goes after all others.
  - If nothing can go, the report is refused with `The limit 'entitlements' is reached: 4096.` and nothing changes.
  - The ID of a dropped entitlement can be used again, with any revision from 1. After that, each revision must follow the last. Repeating the dropped report is refused as stale.
- Each `LinkedDuty` (`dutyId`, `actionId`, `version`, `targetId`, `start`, `end`, optional `period`, `importance`, `urgency`, `estimatedCost`, `interruptible`, `family`) defines a one-shot or recurring obligation bounded by `validUntil`. Duties within the same option cannot overlap.
- Each `LinkedRight` (`rightId`, `entitlementId`, `start`, `end`, `exclusive`, `actionId`, `version`, `targetId`, optional `siteId`, `maxUses`, `family`) grants conditional access to an `agreementOnly` action for the actor once authorized, without granting unoffered duties. Exclusive rights cannot overlap across concurrently authorized agreements.
- Specify `withdrawal` (`WithdrawalPolicy`: `actorCanWithdraw`, `counterpartyCanWithdraw`, `authorityCanWithdraw`, `noticeTicks`, `terminateOnEntitlementLoss`). An active linked agreement can be ended according to policy via `withdrawAgreement` (`world`, `proposalId`, `revision`, `actorId`, `authority`, `requestedBy`, `tick`, `reason`), blocking future unauthorized work after `noticeTicks` (and releasing exclusive claims) while preserving settled history.
- When a right is lost and the agreement goes on, its duties are suspended. They count again when the entitlement is available again, when the right's own `end` passes, or when a `reportFacility` without access is older than the habitat's `retention`. The last two need no new report. The actor starts at that tick if the duty is still due.
- Both evaluation (`considerOffer`) and authorization (`authorizeOffer`) inspect the whole bundle atomically and recheck every duty conflict window, goal limit (`<= 32`), eligibility constraint, facility access report and exclusive claim so lost entitlements or concurrent claims never cause half-activation.
- Examples include recurring field research shifts in exchange for exclusive laboratory access, or periodic pollination visits in exchange for protected shelter access. Run `tests/check_linked_agreements.py` with a starter ZIP for access-only offers, linked bundles, contention, host access denial, withdrawal and tamper checks.

## Release unused window on confirmed fulfillment (`windowReleaseVersion` 1)

With `behavior` `windowReleaseVersion` 1, any one-shot agreement option (`OfferTerm`) or one-shot linked duty (`LinkedDuty` with `period` 0) can include `windowPolicy` (`"exclusiveThroughEnd"` default, or `"releaseOnFulfillment"`). Omitting `windowPolicy` keeps the legacy `"exclusiveThroughEnd"` behavior and omits extra checkpoint/status fields.

- **Consent & permit binding:** `windowPolicy` is included in `submitOffer` / `considerOffer` / `authorizeOffer` hashes and `permitOffer` external permissions. Changing `windowPolicy` invalidates old consent tokens and grants.
- **Confirmed fulfillment only:** An actor must still schedule and execute the action via normal autonomy, and physical completion must be confirmed before any unused time is released. Pending actions and ambiguous or failed outcomes (`Success: false`) retain the exclusive reservation through `end`.
- **Early release & inspection:** Upon confirmed completion at `tick`, the agreement's remaining unused window `[tick, end)` (and action definition pin for single-term agreements) is freed so later `setCommitment`, `considerOffer`, and `authorizeOffer` calls can use `[tick, end)`. For single-term agreements, `offerStatus` reports `windowPolicy`, `reservationActive`, `reservedUntil`, and `releasedAt` whenever `windowPolicy` or early release is present. Query `checkCommitmentConflict` (`actorId`, `start`, `end`, optional `period`, `until`, `ignoreGoalId`, `ignoreProposalId`) to inspect authorized agreement reservations (`conflicts`, `blockingReservations`, `relevantReservations`, `reservedUntil`, and `freedAt`) even after released goals age out of the active agenda. Run `tests/check_window_release.py` with a starter ZIP.
