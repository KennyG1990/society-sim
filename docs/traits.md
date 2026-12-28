# Lasting Traits (`traitsVersion: 1`)

`traitsVersion: 1` extends the `identity` module with opt-in, genre-neutral lasting individual traits (#436 Part 1a). Worlds that never define traits serialize with zero checkpoint overhead and match `v6` byte-for-byte.

## Capabilities & Operations (`identity`)

- `defineTrait` (`DefineTraitRequest`): defines an immutable trait with optional `category`, `public` flag (default `false`), `needModifiers` (`needId` or `null` wildcard, `drainBps`, `weightBps`), and `familyModifiers` (`family`, `preferenceBps`).
- `removeTrait` (`RemoveTraitRequest`): removes an unused definition and any exclusion pairs referencing it; refused without changes if any actor currently holds the trait or if recorded behavior choices or step attributions (live or parked) still reference it.
- `defineTraitExclusion` (`TraitExclusionRequest`): registers a symmetric mutual-exclusion pair between two defined traits; refused without changes if any actor currently holds both traits.
- `setTraits` (`SetTraitsRequest`): assigns a canonical sorted set of defined, compatible traits to a known active actor at `tick`, materializing pending need levels and syncing mood under prior traits before applying changes.
- `drawTraits` (`DrawTraitsRequest`): deterministically draws `minCount..maxCount` compatible traits from `seed` and `actorId` using SHA-256 ranking and bounded MRV backtracking (`MaxDrawBacktrackSteps = 4096`), covering every `requiredCategories` entry. Registration order of definitions/exclusions does not affect results; unsatisfiable constraints fail without mutation.
- `traitStatus` (`TraitStatusQuery`): returns trait definitions, exclusions, and actor assignments subject to observer privacy.

## Locked Bounds (Part 1a)

| Constant | Value | Meaning |
| --- | --- | --- |
| `MaxTraitDefinitions` | `256` | Maximum defined traits per world |
| `MaxTraitExclusions` | `2048` | Maximum mutual-exclusion pairs |
| `MaxTraitCategories` | `64` | Maximum distinct non-null categories |
| `MaxTraitsPerActor` | `16` | Maximum traits assigned to one actor |
| `MaxNeedModifiersPerTrait` | `32` | Maximum need modifier entries per trait |
| `MaxFamilyModifiersPerTrait` | `32` | Maximum action-family modifier entries per trait |
| `DrainBps` | `0..40000` (neutral `10000`) | Additive need drain multiplier (`10000 + sum(d - 10000)`, clamped) |
| `WeightBps` | `1000..40000` (neutral `10000`) | Additive need utility/urgency multiplier (`>= 1` on positive utility) |
| `PreferenceBps` | `2500..25000` (neutral `10000`) | Additive family preference combined once with inclination & experience |

## Precision, Attribution & Privacy

- **Remainder preservation (`DecayCarry`):** Fractional need drain tracks accumulated ten-thousandths (`DecayCarry` in `1..9999`, omitted when `0`) so elapsed levels and crossing predictions remain invariant to read/delta/reopen cadence.
- **Historical immutability:** Trait assignment materializes actor needs (and invokes `BeforeNeedMutation` for mood stages) at `atTick` under old traits first, then updates schedules and wakes affected holders.
- **Counterfactual `TraitIds`:** Decisions and choices record `TraitIds` only when an actor has traits whose removal changes the selected choice (naming individual causal traits, or all active traits if only their combination shifts the choice).
- **Observer privacy:** World view and self (`observerId == actorId`) see all traits and `ChoiceTraits`. External observers (`observerId != actorId`) see only `public: true` traits and `ChoiceTraits`, with non-public traits omitted completely across `inspectActor`, `traitStatus`, and `inclinationStatus` (byte-identical to a traitless twin when behavior matches).
