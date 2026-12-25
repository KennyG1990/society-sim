# Event-Grounded Affect, Stress, Grief & Morale Momentum

The opt-in `affect` module (`affectVersion: 1`) requires `identity` and tracks bounded per-actor psychological state across four axes (`stress`, `grief`, `resentment`, `morale` in `0..100`) driven strictly by witnessed or attributed simulation events and step-invariant tick decay. When `affect` is disabled or parked, `Behavior`, `Deliberation`, `DecisionPackets`, and `SourcedDialogue` produce zero additional checkpoint state and retain legacy parity.

## Axes, Decay, and Mood Summary

- **Axes & defaults:** Every active actor starts neutrally at `stress = 0`, `grief = 0`, `resentment = 0`, `morale = 50` (each clamped to `[0, 100]`).
- **Step-invariant decay (`fromTick -> toTick`):**
  - `stress`: `-2` per tick (`max(0, stress - 2 * dt)`).
  - `grief`: `-1` per 2 ticks aligned cleanly across absolute ticks (`max(0, grief - (toTick / 2 - fromTick / 2))`).
  - `resentment`: `-1` per tick (`max(0, resentment - dt)`).
  - `morale`: regresses `1` per tick monotonically toward `50`.
- **Mood labels:** `grieving` (`grief >= 30` and dominant), `distressed` (`stress >= 35`), `resentful` (`resentment >= 35`), `uplifted` (`morale >= 65` with `stress < 20` and `grief < 20`), or `steady`.

## Grounded Event Kinds, Auto-Hooks, and Support

| Kind | Trigger / Evidence | Base Deltas (`Intensity = 1..3`, hearsay half min `1`) |
| --- | --- | --- |
| `bereavement` | Lifecycle guardian/ward `death` tie or witnessed/reported observation | `(+8*I, +14*I, 0, -10*I)` |
| `insolvency` | Witnessed or attributed `memory` / `social` evidence | `(+12*I, 0, 0, -10*I)` |
| `betrayal` | `Social` `expose`, `broken` promise, `deception`, or witnessed observation | `(+6*I, 0, +14*I, -8*I)` |
| `hardship` | Witnessed or attributed `memory` / `social` evidence | `(+10*I, 0, 0, -6*I)` |
| `rescue` | `Social` `help`, `kept`, or witnessed/attributed observation | `(-8*I, -4*I, -4*I, +10*I)` |
| `recognition` | `Social` `help`, `kept`, or witnessed/attributed observation | `(-5*I, 0, 0, +12*I)` |

- **Automatic engine hooks:** While `affect` is active, `recordLifecycle` (`death`) automatically records `bereavement` (`intensity: 2`) for each active guardian or ward of the deceased, and `recordSocial` (`expose`) automatically records private `betrayal` (`intensity: 2`, `private: true`) for the exposing actor. Unlinked bystanders experience zero grief spike.
- **Provenance & deduplication:** Each `(actorId, kind, canonicalEvidence)` may be cited at most once. Site-tagged shocks (`site != null`) require exact `memory` or lifecycle site matching; unexposed lies, retracted records, and expired reports are rejected. Event IDs prefixed with `auto/` are reserved for engine hooks, and deceased, exited, or migrated actors cannot receive affect shocks.
- **Social support (`supportAffect`):** Active peers without rivalry and with recipient trust `>= 25` (subject to a `4`-tick per-pair cooldown) apply `(-6*S, -5*S, -4*S, +6*S)` (`strength = 1..3`).

## Behavior, Planning, DecisionPackets & Dialogue Isolation

- **Bounded scoring bias:** Non-neutral affect multiplies positive `Behavior` and `Deliberation` utility scores within `[70%, 120%]` (`7000..12000` bps), shifting preferences toward low-effort restorative options under high distress without ever minting stock, overriding `RequiredTag`, or relaxing conservation.
- **Audience-scoped privacy:** `affectStatus(listenerId)`, `prepareDecision(listenerId)`, `readAccount(persona, "affect/<actorId>/summary")`, `inspectActor(view: "actor", observerId)`, and `SourcedDialogue` (`prepareReply` / `resolveReply` / `confirmReply`) hide `private` causes, withhold private-only actors from unfiltered `affectStatus(listenerId)`, and compute non-owner `stress`, `grief`, `resentment`, `morale`, `mood`, and summary timestamps solely from non-private events (`PublicStress`/`PublicGrief`/`PublicResentment`/`PublicMorale`), while the actor themselves and host views (`listenerId: null`, `view: "world"`) retain full values; shared causes additionally require `evidenceId` visibility (`witnessed`, non-withdrawn social report, or guardian/ward bereavement), omitting `listenerId` in `prepareReply` / `readAccount` surfaces zero private or unshared causes, and `learn` cannot register conflicting `"affect/*/summary"` IDs in `persona`. LLM outputs (`resolveDecision`, `confirmReply`, including `rejectedHallucination`) never mutate affect values.
- **When it happened stays private too:** with a `listenerId`, `tick` in the answer is the tick you asked for. Without `asOfTick` it's the latest event that isn't private, or the listener's own latest. With daily mood a listener's question needs `asOfTick`, and it's refused without one, because the daily clock also moves with private events. Ask for the current tick of your world: an earlier one than the latest daily mood tick is refused, and that would show that something happened. Without `listenerId`, `tick` is the latest event of all.
- **`readAccount` and `searchContext`:** without `listenerId`, the summary shows only what isn't private, whoever it's about. For a tick before the latest daily mood tick, `affectStatus` refuses the question. Here the summary's morale leaves the daily mood out, and the text says so: "daily mood isn't counted this far back".
- **`inspectActor`:** without `asOfTick` it answers for the latest event of all, private ones included, so supply `asOfTick` whenever there's an `observerId`. With daily mood it's refused without one.
- **Checkpoint integrity (`br2` & `OpenVerified`):** Cited `memory` evidence IDs remain pinned across `br2` compaction, `AffectBook.Restore` validates chronological `(SocialCount, LifecycleCount)` lockstep and final `[0, 100]` state hashes, and `retireActor` requires unparking `affect` when stored events exist.

## Operations

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `recordAffect` | `eventId`, `tick`, `actorId`, `kind`, `evidenceId`, optional `otherActorId`, `site`, `intensity`, `private` | Records a witnessed (`1x`) or hearsay (`0.5x`) affect impulse for an active actor. |
| `supportAffect` | `eventId`, `tick`, `supporterId`, `recipientId`, optional `evidenceId`, `site`, `strength` | Applies social recovery mitigation subject to trust `>= 25`, no rivalry, and `4`-tick cooldown. |
| `affectStatus` | optional `actorId`, `asOfTick`, `listenerId` (with daily mood it needs `asOfTick`) | Returns current/historical decayed affect axes, mood, audience-filtered `visibleCauses`, and (when daily mood is configured) daily `baselineMorale`, `targetMorale`, `uncappedTargetMorale`, `reasons`, and `stages`. |
| `setMoodPolicy` | `tick`, optional `baselineMorale`, `risePerWindow`, `fallPerWindow`, `speedWindowTicks`, `needRules`, `stages`, `lossSpread`, `eventId` | Configures daily-life baseline morale, clock-scaled target speed, non-overlapping need bands, warning stages, and relation-weighted loss spread (`dailyMoodVersion: 1`). |
| `defineMoodCause` | `code`, `strength`, `durationTicks`, optional `repeatMode`, `maxStacks`, `maxTotalContribution`, `private` | Defines a host-authored daily mood cause code with integer strength (`-100..100`, non-zero), duration, and `replace` / `extend` / `stack` repeat rule. |
| `recordMoodCause` | `eventId`, `tick`, `actorId`, `code`, optional `strength`, `durationTicks`, `evidenceId`, `otherActorId`, `site`, `private`, `spreadByRelation` | Applies a defined cause to an active actor or spreads a weighted loss across active peers by relationship tie. |
| `advanceMood` | `tick`, optional `actorIds`, `eventId` | Advances daily mood drift, Behavior need rules, and stage timers up to `tick`, emitting stage and loss deltas. |

## Daily-Life Mood (`dailyMoodVersion: 1`, capability `dailyMood: 1`)

- **Opt-in zero-diff legacy parity:** Worlds that never call `setMoodPolicy` or `defineMoodCause` omit `daily` from checkpoints and omit daily fields (`baselineMorale`, `targetMorale`, `uncappedTargetMorale`, `reasons`, `stages`) from `affectStatus`, `prepareDecision`, and dialogue packets, keeping bit-identical legacy checkpoints and fixed `1/tick` decay.
- **Target morale and additive reasons:** At every evaluated tick, every actor's `uncappedTargetMorale` equals `baselineMorale + sum(reasons.contribution)` across active timed causes, spread losses, decaying legacy `recordAffect`/`supportAffect` morale shifts (`affect:morale`, `source: "affect"`), and matching passive `Behavior` need percentage bands (`need:<needId>` or explicit `code`), and `targetMorale = clamp(uncappedTargetMorale, 0, 100)`.
- **Causes cannot be redefined:** Once `defineMoodCause` registers a `code` with different parameters, redefining it is rejected; hosts rebalance at runtime by passing per-event `strength` and `durationTicks` overrides on `recordMoodCause`.
- **Clock-scaled step-invariant speed & compact replay:** Morale steps toward `targetMorale` using exact integer accumulation (`risePerWindow` / `fallPerWindow` points per `speedWindowTicks`). Advancing piecewise across arbitrary step sizes produces identical `morale`, `targetMorale`, `reasons`, `stages`, `publicStages`, and stage delta ticks. Replaying `advanceMood` with an already-applied `eventId` returns `applied: false` with the saved transition counts and an empty `actors` array to keep saves compact.
- **Warning stages and trait-aware option selection:** Host stages (`direction`: `atOrBelow` or `atOrAbove`) require `minDurationTicks` inside the trigger band before activation, emit `moodStageWarning` (at `warningAfterTicks ?? 0`), `moodStageWarningCleared`, `moodStageEntered` (carrying the deterministically chosen `optionId` scored from `BaseWeight`, actor `Tags`/`Roles`, and `Social` `Disposition`), and `moodStageExited` (after crossing hysteresis `exitMorale`) on category `affect`.
- **Relation-weighted loss spreading:** When `lossSpread` is configured, `recordLifecycle(death)` and `recordMoodCause(spreadByRelation: true)` weight active survivors by tier (`CloseKinWeightBps` for guardian/ward/household co-members > `CloseFriendWeightBps` > `AcquaintanceWeightBps` > `StrangerWeightBps` / `RivalWeightBps` for strangers, rivals, or ostracized peers), sorted deterministically up to `MaxAffectedActors`, emitting `moodLossSpread` deltas. For active guardians or wards of the deceased, this spread loss applies alongside the automatic legacy bereavement hook (`-20` morale at intensity `2`) so both contributions count independently.
- **Privacy & bounds:** Private causes and private `recordAffect` events (`private: true`) are filtered from non-owner listeners in `affectStatus`, `PublicTone`, `prepareDecision`, and `SourcedDialogue`; listener-scoped `targetMorale`, `uncappedTargetMorale`, and public `stages` are computed solely from visible reasons and `PublicMorale` so neither secret strengths nor secret stage states leak by subtraction, and stage deltas not identically explained by public morale are marked `private: true`. A code can be used both openly and with `private: true`. For the actor and the host, everything with the same `(code, otherActorId, site)` counts together: a secret can replace, extend or push out something open. Others see what there would be without the secret. The save says so with `public` next to the `stacks`, but only if it's something else than the open ones among them. In saves from v6.0.0 and before, an open cause that a secret has replaced is gone for others, too. Caps: `256` cause definitions, `64` need rules, `32` stages, `32` options per stage, `64` active cause buckets per actor, `16` stacks per bucket, `4096` dedup receipts, sealed by a canonical SHA-256 `Digest` in `AffectDailyImage`.
