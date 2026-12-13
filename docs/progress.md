# Interruptions and partial settlement v1

For a confirmed intermediate location during host travel, use [stopJourney](habitat.md#confirm-a-stop-between-endpoints). This settles position only. It does not grant fractional work.

Look for progressVersion 1 on behavior. Set divisible=true in defineAction only for divisible work. Duration must exceed one. Units and every need delta must split evenly across duration. Experimental trials and travel remain indivisible. For timed commitments use interruptible=true.

1. Start an action normally. Advance to a tick before its deadline. Confirm the executor has stopped and reconcile actual consumption first. Unknown outcomes must keep the original step pending. Silence and disconnection never imply progress.
2. Call interruptActivity with actorId, current step token, completed (cumulative ticks already applied), a short reason ID and executor (sim or host). For mixed worlds include current sessionId and owner revision from executionStatus. Only positive new progress is accepted. Sim work accrues exactly elapsed ticks. Host credit cannot exceed elapsed ticks. Retry the same receipt safely. Conflicts fail.
3. Inspect autonomyStatus.actor.progress. The prefix is paid once in units and need deltas. Only the unspent reservation is released. The actor can choose other work immediately. One unfinished remainder per actor.
4. Call continueActivity with actorId, the interrupted token and decision set to resume or abandon. Resume makes the remainder eligible for normal selection, subject to current costs, action version, permission, stock, needs, location and windows. It does not promise immediate execution. A new step has a new token and only the remaining duration and units. If the definition changed, abandon. A new independent job after abandonment pays its full cost.

For continueActivity in mixed mode include the current sessionId and revision too. Interruption permission is fixed at action start. Changing a goal cannot alter an in-flight authorization.

For a ten-tick, ten-unit action adding 50 charge, a confirmed four-tick interruption spends four and adds 20. The remainder needs six units and can add 30. Never apply those effects a second time at the adapter. Save the receipt with the same host generation. If an effect happened but acknowledgement was lost, compare the persisted token and completed amount before submitting anything else. Keep the existing [handoff](handoff.md) rules for unconfirmed effects.
