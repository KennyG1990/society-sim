# Host-Attested Encounter Accounting, Posture Rules, and Multi-Party Diplomacy

Enable `"diplomacy"` (alongside `"identity"`) when the host wants Society Sim to maintain multi-party diplomatic treaties, breach escalation, encounter outcome accounting, cohesion/morale/strain dynamics, and deterministic disengagement posture evaluation across any game genre.

## Boundaries

- Society Sim owns diplomatic treaties (`neutral`, `truce`, `pact`, `allied`, `hostile`, `embargoed`), access permission evaluation (`transit`, `trade`, `support`, `sharedAccess`, `mutualDefense`), host-attested encounter history, scoped cohesion/morale/strain projection, and prioritized posture rule evaluation (`defaultPosture` vs `disengagePosture`).
- The host retains physical simulation, terrain/coordinates, combat resolution, projectile/maneuver mechanics, and entity spawning; it submits coarse encounter outcomes and reads posture/access evaluations.
- Every actor, witness, and participant identifier must already be bound in `"identity"`; `"diplomacy"` emits `DeltaFeed` entries in `"diplomacy"` (populating `actorId` only for actor-scoped records and never putting relation/category/scope names in `actorId` or `otherActorId`) and wakes sleeping `"behavior"` actors on discrete treaty/rule/encounter/explicit cohesion changes (passive cohesion recovery does not wake actors).

## Treaty Lifecycle and Access Precedence

- Treaties require `2..32` distinct `memberAffiliations` and enter `"active"` with default flags per `relation` unless overridden (`allowTransit`, `allowTrade`, `allowSupport`, `allowSharedAccess`, `mutualDefense`).
- Supported treaty actions via `defineDiplomaticTreaty`: `establish`, `revise`, `giveNotice` (`noticeTicks` = `0` terminates immediately; `> 0` enters `"notice"` until `tick + noticeTicks`; applies only to active treaties — suspended treaties must `resume` first or `terminate` directly), `cancelNotice`, `suspend`, `resume`, `terminate`. Treaties with `untilTick` transition to `"expired"` automatically when advancing to or past `untilTick`.
- Breach policies (`recordOnly`, `suspend`, `terminateToHostile`) apply both on explicit `reportTreatyBreach` and on `recordEncounter` (`autoDetectBreaches: true` when an initiating member acts against a member of a `truce`, `pact`, or `allied` treaty on an opposing team: sides sharing an explicit `sideLabel` never count as betraying each other, while distinct explicit `sideLabel` values detect breaches even if both sides initiated). Under `terminateToHostile`, Society Sim marks the breached treaty `"broken"` and establishes deterministic `"hostile"` treaties for each offender/victim pair.
- `evaluateDiplomacyAccess` resolves all affiliations for `fromId` and `toId` (`sameAffiliationOrSelf` yields immediate access). For distinct parties, suspended/ended treaties do not participate; across all live matching treaties:
  1. Any `hostile` or `embargoed` treaty denying the requested `actionKind` hard-blocks (`blockedByTreaty`).
  2. With no matching live treaties, `transit` and `trade` default allowed (`neutralDefault`) while `support`, `sharedAccess`, and `mutualDefense` deny (`noTreatyGrant`).
  3. Otherwise, any live treaty permitting the requested `actionKind` grants access (`allowedByTreaty` / `grantedByTreaty`); explicit restriction flags without an overriding grant deny (`blockedByTreaty` / `noTreatyGrant`).

## Encounters, Cohesion Projection, and Posture Evaluation

- `recordEncounter` accepts `2..16` distinct affiliation sides (with optional `sideLabel`, `participantActorIds`, and `witnessActorIds`), applying per-side attrition, triage flags, and clamped cohesion/morale/strain deltas to both affiliation and participant actor scopes.
- Between discrete events, cohesion recovers linearly toward `100`, strain decays toward `0`, and morale decays toward `0`. Advancing in one sparse jump or one tick at a time produces identical state, transitions, and checkpoint digests.
- `evaluatePosture` selects the highest-priority active rule matching scope specificity (`actor` > `group` > `site` > `region` > `affiliation` > `global`) across all of an actor's bound affiliations (or inherited group affiliation when unbound) and evaluates effective cohesion, attrition, morale, supply ratio, active hostile contact count, readiness tags, and triage flags against thresholds. Recovered baseline cohesion rows (`100/0/0`, triage clear) fall through to broader scopes (or worst non-baseline affiliation row) identically whether still cached or evicted. When `sensors`, `supply`, `command`, or `behavior` are enabled and caller overrides are omitted, `evaluatePosture` reads narrowest-scope group/site, bound affiliations, live supply buffer ratio, and live hostile/threat contacts read-only.

## Point-of-View Isolation and Bounded Memory

- `diplomacyStatus` filters treaties, breaches, posture rules, encounters, `detectedBreachIds` on encounters, cohesion states, and transition history strictly to what `observerAffiliationId` or `observerActorId` (and their bound affiliations) are party to or witnessed, excluding rival private rules, states, treaties, and breaches. Observer-scoped queries re-index visible `recentTransitions` and `transitionSequence` sequentially from `1` and zero global folded counters.
- Active state is strictly capped and deterministically evicts oldest closed/idle records into folded counters at `2,048` treaties, `2,048` posture rules, `8,192` encounters, `8,192` breaches, `8,192` cohesion scopes, `65,536` events, and `1,024` recent transitions. Cohesion scopes at capacity evict prior-tick rows in three tiers: untouched baseline (`100/0/0`, triage clear, zero attrition), recovered baseline without open triage (`100/0/0`, triage clear), and finally active rows ordered by when an encounter or `setCohesionState` was last reported (`lastReportedTick` when passive recovery has later advanced `lastUpdatedTick`, otherwise `lastUpdatedTick`). Passive recovery ticks never refresh eviction priority, while rows reported on the current tick remain protected.

## Operations

| Operation | Mutating | Purpose |
| --- | --- | --- |
| `defineDiplomaticTreaty` | Yes | Establish, revise, give/cancel notice, suspend, resume, or terminate a multi-party treaty |
| `reportTreatyBreach` | Yes | Record a host-attested treaty breach and apply its escalation policy |
| `definePostureRule` | Yes | Define or update a scoped disengagement and triage posture rule |
| `recordEncounter` | Yes | Record a multi-side encounter, update cohesion/morale/strain, and auto-detect breaches |
| `setCohesionState` | Yes | Directly adjust cohesion, morale, strain, decay rates, or clear triage on a scope |
| `advanceDiplomacy` | Yes | Advance diplomatic notice/expiry deadlines and project cohesion to a target tick |
| `evaluatePosture` | No | Compute winning posture rule, disengagement recommendation, and triage status |
| `evaluateDiplomacyAccess` | No | Evaluate effective relation and permission for an interaction between two parties |
| `diplomacyStatus` | No | Inspect world or observer-scoped treaties, breaches, rules, encounters, and cohesion |
