# Asking for help

## Reach an external listener

With behavior `externalHelpVersion` 1, bind the listener to a stable identity. Leave the listener outside the autonomous and workday schedules. Add `identityRevision` to that entry in the requester's `setHelpPolicy.contacts`. Omit it for peers. The requester still chooses whether and whom to ask.

```python
game.call("reportReach", world=world, actorId="unit", listener="operator",
          identityRevision=1, revision=1, tick=now, until=now+4,
          siteId="dock", outcome="assist", available=True, permitted=True)
```

`EngineSession.ReportReach` takes the same fields. Attest only actual contact at the actor's site. Send a higher revision immediately when the listener moves, becomes busy, changes the kind of help offered, or withdraws permission. Revisions start at 1 and advance by one per requester and listener. Use a short window, at most 1,000 ticks, exclusive of `until`. Keep the revision counter with the paired save. Each requester and listener takes one of 65,536 [permission records](agreements.md#offers-from-an-external-controller), which is freed only after the requester has retired.

Read `helpIntent` again just before delivery. Only send its public signal to the selected listener. Record the existing `respondHelp` receipt. Delivery is distinct from relief. On reconnect the permission lapses. Reobserve with the next revision before retrying a pending signal using the same episode key. An old revision cannot reactivate contact. A reach report never grants authority to make an offer.

Enable `identity` and `behavior`. Check `helpVersion` 1. This is an optional decision on an [enrolled actor's clock](autonomy.md). A host supplies who is in contact and what they are allowed to hear. Society Sim decides whether to ask and picks a listener. There is no broadcast, automatic transfer, generated dialogue or second clock.

## Supply a contact list

In this example a unit with a charge level below 40 for at least two ticks can ask for power. Bind and enroll all three individuals first. Replace the need and outcome with identifiers from your world.

```jsonl
{"id":1,"op":"setHelpPolicy","data":{"actorId":"a","revision":1,"tick":0,"until":50,"needId":"charge","below":40,"delay":2,"outcome":"power","contacts":[{"actorId":"b","outcome":"power","permitted":true},{"actorId":"c","outcome":"power","permitted":true}]}}
{"id":2,"op":"advanceAutonomy","data":{"until":2,"budget":128,"batch":1}}
{"id":3,"op":"helpIntent","data":{"actorId":"a"}}
```

Use one active policy per actor, up to 16 distinct peers, current tick, consecutive revisions, an exclusive expiry and a delay of 1 to 10,000 ticks. `below` is an absolute need level. The scheduler wakes for this threshold even when the ordinary activity threshold is lower. It tries its own actions first. Delay runs from a measured deficit, never from query count. The optional `goalId` links a personal duty. Revoking the duty suspends its policy. Reason and urgency describe the decision at issue time and stay fixed for that delivery key. Only a missed window can produce `missedDuty`. A direction by itself cannot fulfill a duty.

Only idle, co-located, eligible actors can signal or listen. Match the declared outcome and permission. Rank listeners by relationship preference, then stable ID. The default `minimumTrust` is 50 on a 0–100 scale. Without social history everyone starts at 50. Parking existing social history suspends delivery. Refresh permissions at the current tick. A new policy revision invalidates a pending delivery. Use `active:false` to withdraw.

## Deliver once

Poll after advancing the world and after resolving host actions. An absent intent means stay silent. The trusted host can inspect `autonomyStatus.actor.help` privately. Never forward that state, the policy, contacts, holdings or the actor's sightings. Only the returned intent is suitable for the chosen recipient. It contains actor, episode, revision, recipient, public reason (`need` or `missedDuty`), urgency (1–100), outcome and an opaque evidence reference.

```python
signal = game.call("helpIntent", actorId="a").get("intent")
if signal:
    key = {k: signal[k] for k in ("actorId", "episodeId", "revision", "recipient")}
    # Host callback rechecks physical reach and consent and journals this key with the game save.
    outcome = deliver_once(key, signal)
    now = game.call("autonomyStatus")["tick"]
    game.call("respondHelp", **key, tick=now, result=outcome)
```

Keep the host clock frozen during delivery. Use `delivered`, `deferred` or `declined`. Only a delivered message can subsequently be `acknowledged` or declined. A declined or deferred request waits for fresh policy evidence. A refreshed contact list alone does not replay a delivered message. Repeating the latest identical receipt is inert. On a lost response, reconcile your journal before sending anything. The engine cannot undo external speech or guarantee exactly-once effects outside the paired checkpoint.

Contact loss, withdrawn duties, current local relief opportunities and expiry can suppress delivery. Only measured recovery to the threshold resolves the need. A later deficit starts a fresh episode. In a host-executed world, settle the actual travel and action through the ordinary receipt path. See [directions](commitments.md) and [mutual aid](cooperation.md).

## Arbitrate concurrent concerns

With behavior `helpArbitrationVersion` 1 (`setHelpConcern`, mutually exclusive per actor with legacy `setHelpPolicy`), an actor can track up to 16 independently revisioned concerns without inventing synthetic physiological needs:

- **Physiological need:** set `needId` and `below` (`1..capacity`), with optional linked `goalId` for a personal duty.
- **Standalone missed commitment:** set `goalId` only (`needId` and `below` omitted) to ask for help when a commitment window is missed.
- **Blocked work order:** set `orderId` only (`needId`, `below`, and `goalId` omitted), optionally scoped by `blockers` (`1..16` blocker names such as `access`, `equipment`, `stock`, `route`, `reserve`, or `observation`).

```jsonl
{"id":1,"op":"setHelpConcern","data":{"actorId":"unit","concernId":"power","revision":1,"tick":0,"until":50,"delay":2,"cooldown":5,"outcome":"charge","needId":"energy","below":40,"contacts":[{"actorId":"peer","outcome":"charge","permitted":true}]}}
{"id":2,"op":"setHelpConcern","data":{"actorId":"unit","concernId":"gate","revision":1,"tick":0,"until":50,"delay":2,"cooldown":5,"outcome":"clearance","orderId":"ord-1","blockers":["access"],"contacts":[{"actorId":"operator","identityRevision":1,"outcome":"clearance","permitted":true}]}}
```

Each advance evaluates active unresolved concerns independently of registration order. Only concerns whose condition is currently unmet (`measured < below`, `missedDuty`, or an active matching order blocker), whose `delay` has elapsed without a local self-help remedy, and that have a reachable permitted listener enter selection. Candidates rank deterministically by urgency (deficit and decay time pressure for needs; overdue importance and urgency for missed commitments; deadline proximity and importance for blocked orders), listener trust, wait duration, reason priority, and stable `concernId`.

At most one concern holds a `pending` `HelpIntent` at a time while other unresolved concerns remain queued in `autonomyStatus.actor.helpConcerns`. The listener-safe `HelpIntent` retains the exact 8-field shape (`reason` is `need`, `missedDuty`, or `blockedOrder`) and never discloses internal concern IDs, order IDs, subjects, or hidden destinations.

Acknowledge, decline, defer, or resolve one concern without losing sibling concerns. When `cooldown > 0`, an `acknowledged`, `declined`, or `deferred` concern stays quiet until `tick + cooldown` (or resolves earlier if relieved) and then starts a fresh episode (`sequence + 1`) if still unmet; when `cooldown` is `0`, `acknowledged` holds silently until relief (matching legacy behavior). Withdrawing, repairing an obstruction, losing external contact reach (`reportReach`), transferring/returning an order, or replaying an identical `respondHelp` receipt preserves strict idempotency and never double-resolves sibling concerns.
