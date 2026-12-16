# V4-S6 · Host-Observable Inter-Actor Social Exchange Events

[Society Sim v4](https://github.com/KennyG1990/society-sim/issues/174) · Origin [#172](https://github.com/KennyG1990/society-sim/issues/172) · Priority 6 of 6 · [Previous](2026-12-16-discretionary-social-leisure.md) · [Roadmap](../engine-roadmap.md)

## Outcome

Emit structured, privacy-preserving `socialExchange` events onto `DeltaFeed` whenever co-located actors complete genuine `Converse` or place-scoped `recordSocial` exchanges, surfacing speaker, listener, `siteId`, safe interaction `kind` (`"share" | "retract" | "greet" | "contest"`), safe `subjectId`, and public affect tone without leaking hidden deception flags or unexposed internal beliefs.

## Contract and boundaries

- Zero allocation and zero behavior/checkpoint change when `DeltaFeed` is not subscribed (or when `"socialExchange"` is filtered out).
- Never emits autonomous exchange events (`Converse` or `socialVisit`) when `Talks` is false for either participant, and never emits any local exchange event when either participant is in transit (`NetworkInTransit`), moving, retired, or not co-located. Explicit host-directed place-scoped `recordSocial` exchanges remain observable without requiring automatic `talk: "on"`.
- Strictly preserves V2/V3 epistemic boundaries in default `IncludePrivate = false` mode: never tags `lie` flags, private motives, unexposed deception indicators, or non-public belief internals onto public exchange deltas.

## Build order and executable checks

1. Extend `AutonomyPlanning.cs` (`Converse` / exchange dispatch) and `EngineSession` `Social` exchange hooks to return sanitized exchange metadata only when `DeltaFeed` has an active listener (`IsDeltaFeedActive`).
2. Emit cursor-ordered `DeltaEntry` records (`category: "social"`, `kind: "socialExchange"`, or filtered category/kind aligned with `DeltaFeedBuffer`) with explicit privacy gating.
3. Document schema in `docs/host-ergonomics.md` and `docs/social.md`; verify in `HostContract` and `tests/check_host_ergonomics.py` (including negative controls for `NetworkInTransit`, disabled talks, zero-overhead parity when unsubscribed, and deception privacy).

## Acceptance and recovery

Disprove via negative controls: disabled `DeltaFeed` produces identical checkpoints; `NetworkInTransit` actors emit zero local exchanges; deliberate lies relayed at `Place` emit zero `isLie`/motive/private-truth leaks when `includePrivate=false`.
