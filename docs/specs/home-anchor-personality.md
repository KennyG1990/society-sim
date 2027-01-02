# Spec: Home-Anchor Attachment Personality (`behavior`)

- **Branch**: `feat/home-anchor-personality`
- **Module**: `behavior` (`HomeAttachmentVersion = 1`)
- **Capability**: `homeAttachment` (`version = 1`)

## 1. Purpose

Model actors that have a strong psychological and practical attachment to a designated home site (settlement, stronghold, lighthouse, cloister, enclave, or homestead). Home-attached actors:

1. Prefer staying within a configurable comfort radius of their home anchor during place selection (`choosePlace`), explaining their decision with explicit `"homeAnchor"` reasons.
2. Resist drifting away from home during autonomous planning (`AutonomyPlanning`) and feel a return pull back toward their home anchor when displaced outside their comfort radius.
3. Resist external offers (`Agreements`, both single-term and linked-term agreements) that require traveling far beyond their comfort radius—declining unsuitable far offers or countering with a near-home alternative term when offered.

This mechanism is strictly **domain-agnostic**: all site identifiers, action names, resource labels, and actor roles are supplied by the host.

## 2. Public Contract

### `HomeAttachment` Record (`src/SocietySim/Hosting/PlaceChoice.cs`)

```csharp
public sealed record HomeAttachment(
    int Strength,
    int ComfortRadius = 0,
    int AwayPenalty = 25,
    int ReturnBonus = 0,
    int OfferPenalty = 25);
```

- `Strength` (`0..100`): Overall attachment intensity. `0` disables attachment cleanly.
- `ComfortRadius` (`0..MaxWay`, i.e., `0..1000`): Maximum travel ticks from `HomeOf(actor)` treated as "near home" with zero away penalty.
- `AwayPenalty` (`0..MaxPoints`, i.e., `0..1000000`): Base penalty per tick beyond `ComfortRadius` in `choosePlace` and autonomy scoring, scaled by `Strength / 100`.
- `ReturnBonus` (`0..MaxPoints`, i.e., `0..1000000`): Bonus points for sites at or within `ComfortRadius` (in `choosePlace`) and for steps moving closer to home when currently outside `ComfortRadius` (in autonomy), scaled by `Strength / 100`.
- `OfferPenalty` (`0..MaxPoints`, i.e., `0..1000000`): Base penalty per tick beyond `ComfortRadius` subtracted from agreement offer value (`Agreements.Evaluate` and `EvaluateLinkedTerm`), scaled by `Strength / 100`.

### `Character` and `CharacterView`

- `Character` gains optional `public HomeAttachment? Attachment { get; init; }`.
- `CharacterView` exposes optional `public HomeAttachment? Attachment { get; init; }` (omitted from JSON when `null` via `JsonIgnoreCondition.WhenWritingNull`).
- Revision semantics:
  - Validation runs inside `Checked(Character)` and `RestorePlaceChoice(...)`.
  - When `Attachment` has `Strength == 0`, canonicalization clears it to `null`.
  - On `Revision > 1`, omitting `Attachment` (`null`) preserves the prior revision's `Attachment` (consistent with `Upbringing`). Passing `Attachment` with `Strength == 0` explicitly clears it.

### `ModuleCatalog` Capability

- `ModuleSpec` for `"behavior"` sets `HomeAttachmentVersion = 1`.
- `ModuleCatalog.Capabilities()` advertises `"homeAttachment": { module: "behavior", version: 1 }`.

## 3. Scoring Semantics & Zero-Regression Guarantee

When `Attachment` is `null` or `Strength == 0`, or when `HomeOf(actor)` is `null`, **every existing code path executes with zero numeric delta**.

When `Attachment` is active (`Strength > 0`) and `HomeOf(actor)` resolves to `home`:

1. **`choosePlace` (`PlaceChoice.cs`)**:
   - Computes shortest tick distance `d` from `home` to each candidate via `Surroundings` (using remembered map routes and explicit `PlaceWay` edges). Only applied when `candidate.Id == home` or `home` exists in the known graph.
   - If `d > ComfortRadius` and `AwayPenalty > 0`: adds `PlaceReason("homeAnchor", home, -AwayPenalty * (d - ComfortRadius) * Strength / 100, candidate.Id)`.
   - Else if `d <= ComfortRadius` and `ReturnBonus > 0`: adds `PlaceReason("homeAnchor", home, ReturnBonus * Strength / 100, home)`.
2. **Autonomy (`AutonomyPlanning.cs`)**:
   - Single-action (`Alone`) and two-step (`Both`) utility evaluation subtracts `AwayPenalty * max(0, targetHomeDist - ComfortRadius) * Strength / 100` for targets beyond `ComfortRadius`.
   - When currently away (`hereHomeDist > ComfortRadius`) and `targetHomeDist < hereHomeDist`, adds `ReturnBonus * Strength / 100`.
   - Exploration (`NextExplorableRoute` / `LookAnywhere`) prefers unseen routes closest to `home` and avoids non-urgent wandering beyond `ComfortRadius` when `Strength >= 75`.
3. **Agreements (`Agreements.cs`, `LinkedAgreements.cs`)**:
   - Evaluates shortest known tick distance `d` from `home` to the offered target's site.
   - Subtracts `OfferPenalty * max(0, d - ComfortRadius) * Strength / 100` from each single-term offer's `value` and each linked-term duty's value.
   - Strongly homebound actors therefore **decline** distant low-value offers and **counter** with an in-radius alternative term when multiple terms exist.

## 4. Persistence & Determinism

- Stored inside existing `PlaceChoiceImage.Characters` (`CharacterState.Given.Attachment`).
- Validated on checkpoint restore (`RestorePlaceChoice`) and preserved identically across `br1`, `br2`, and epoch compaction.

## 5. Verification Plan (`tests/check_home_anchor.py`)

- Positive: Home-attached artisan selects near-home site over higher-attribute distant site in `choosePlace` with `"homeAnchor"` reason.
- Autonomy & Return Pull: Displaced homebound actor prioritizes returning inside `ComfortRadius` rather than taking distant errands.
- Agreements: Homebound actor declines a distant shift offer, counters with a near-home term when offered both, while an unattached peer accepts the exact same distant offer.
- Second Domain Verification: Coastal lighthouse keeper refuses inland caravan duty while favoring lighthouse upkeep.
- Validation & Persistence: Out-of-range fields rejected, revision replay/conflict semantics preserved, full save/reopen and `br2` compaction round-trip verified.
