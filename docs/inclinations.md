# Activity inclinations across work, offers and diagnostics

Check `inclinationVersion: 1` on `behavior` (`behavior` + `identity`). Actors may hold bounded, actor-specific inclinations over host-defined activity families (such as `survey` versus `analysis`, or `forage-canopy` versus `forage-ground`), alongside witnessed family experiences sharing the preference counter math used by `#179` discretionary intents.

Setting no inclinations and omitting `family` preserves baseline choices identically.

## Tagging actions, operations and offer terms

Hosts may attach optional `family` identifiers to:
- `ActionRule.family` (ordinary `chooseAction` / `resolveAction`, autonomy actions, `Deliberation.Extend` ambition planning, and `#179` discretionary self-maintenance actions)
- `Operation.family` (multi-step `Procedure` operations planned by `FindWork` and claimed autonomously via shortage dispatch)
- `OfferTerm.family` (counteroffer and bilateral agreement evaluation via `considerOffer` / `authorizeOffer`)
- `Commitment.family` (commitment arbitration and `DirectionReport` lead scoring via `Arbitrate` / `Investigate`)

A `family` can also be one of the `looks` of a resource. Then it's about the thing itself: whoever likes `yellow` likes every action that uses something yellow. A look that they like adds to the worth, and one that they don't takes away from it. See [creatures that find out what's good for them](finding-out.md).

## Setting inclinations and witnessed family experiences

- `setInclination`: supplies `(actorId, family, affinity, revision, tick, source)` with optional `until`, `reason`, `disclosable`, and `discloseTo` (`string[]`).
  - `affinity` is bounded to `[-100, 100]` (`50` bps per point -> multiplier in `[5000, 15000]` bps).
  - `revision` increases strictly (`1, 2, ...`); identical payload replay at the current revision returns `applied: false` even after caravan departure or `networkTick` advances, while conflicts reject.
  - Up to `64` distinct activity families per actor and `8,192` retained updates per save. See [History limits](#history-limits).
- `recordFamilyExperience`: records an attested experience `(eventId, actorId, family, tick, positive, source)` with optional `evidenceId`, `siteId`, `otherActorId`, `reason`, `disclosable`, and `discloseTo`, feeding the bounded `[6500, 13500]` bps experience multiplier (`2 * (wins + 1) / (wins + losses + 2)`). Confirmed action, `OfferTerm.family` agreement, `Commitment.family` goal, and procedure operation completions also update the actor's family counter cleanly without double-counting.

## History limits

Check `inclinationRolloverVersion: 1` on `behavior`. Inclination updates and witnessed experiences each keep the newest `8,192` entries, so a long-running host needs no cap of its own.

- **Inclinations:** at the limit, the oldest replaced revision is dropped. An actor's current inclination is never dropped. If all `8,192` entries are current, a further actor and family pair is refused.
- **Witnessed experiences:** at the limit, the oldest event is dropped once its tick has passed. Repeating a dropped event is refused, because its tick no longer matches the behavior clock. More than `8,192` events in one tick are refused.
- **Choices do not change.** Win and loss counters are kept separately from the history.
- **Older answers become partial.** `asOfTick` queries before a dropped entry, and `witnessedReasons`, cover only what is retained. `inclinationStatus` reports `foldedInclinations` and `foldedExperiences` once either is above zero. Both are omitted for a `listenerId`.
- **Saves:** a save that has dropped entries cannot be opened by an engine without this capability.

## Capability, eligibility and diagnostics separation

- **Reluctant-yet-capable:** Combined family preference multipliers stay strictly positive (`[3500, 20000]` bps). A strongly dispreferred (`-100`) action, operation, or offer remains executable whenever it is the only eligible choice.
- **Hard eligibility boundaries:** Access, knowledge, skill/tag requirements, stock availability, and deadlines are evaluated before preference ranking; an inaccessible or disallowed preferred option never beats an eligible alternative.
- **Authorized diagnostics & listener privacy:** `inclinationStatus` and `inspectActor` expose **need pressure** (`needs`), **proficiency** (`skills`), **generic mood** (`mood`), and **preferences** (`preferences` per family) separately for `"world"` and `"self"` views. External observers (`listenerId` / `observerId != actorId`) receive `factors: null` and only entries permitted by `disclosable` / `discloseTo`. For natural spoken self-reports in `retrieval`, author `selfPreference: true` persona beliefs (`tests/check_preferences.py`).

See `tests/check_inclinations.py` for explorer survey/analysis, foraging strategy, offer counteroffer, disclosure boundary, and checkpoint tamper checks.
