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
- **Audience-scoped privacy:** `affectStatus(listenerId)`, `prepareDecision(listenerId)`, `readAccount(persona, "affect/<actorId>/summary")`, and `SourcedDialogue` (`prepareReply` / `resolveReply` / `confirmReply`) hide `private` causes and causes whose underlying `evidenceId` the listener did not witness, receive as non-withdrawn social report, or share via guardian/ward bereavement (omitting `listenerId` in `prepareReply` / `readAccount` surfaces zero private or unshared causes, and `learn` cannot register conflicting `"affect/*/summary"` IDs in `persona`). LLM outputs (`resolveDecision`, `confirmReply`, including `rejectedHallucination`) never mutate affect values.
- **Checkpoint integrity (`br2` & `OpenVerified`):** Cited `memory` evidence IDs remain pinned across `br2` compaction, `AffectBook.Restore` validates chronological `(SocialCount, LifecycleCount)` lockstep and final `[0, 100]` state hashes, and `retireActor` requires unparking `affect` when stored events exist.

## Operations

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `recordAffect` | `eventId`, `tick`, `actorId`, `kind`, `evidenceId`, optional `otherActorId`, `site`, `intensity`, `private` | Records a witnessed (`1x`) or hearsay (`0.5x`) affect impulse for an active actor. |
| `supportAffect` | `eventId`, `tick`, `supporterId`, `recipientId`, optional `evidenceId`, `site`, `strength` | Applies social recovery mitigation subject to trust `>= 25`, no rivalry, and `4`-tick cooldown. |
| `affectStatus` | optional `actorId`, `asOfTick`, `listenerId` | Returns current/historical decayed affect axes, mood, and audience-filtered `visibleCauses`. |
