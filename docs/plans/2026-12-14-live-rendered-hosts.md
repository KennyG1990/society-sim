# Live rendered host integration and second-genre onboarding

[Society Sim v2](https://github.com/KennyG1990/society-sim/issues/111) · Scope v2 · Priority 3 of 6 · [Previous](2026-12-14-v1-qualification-verifier.md) · [Next](2026-12-14-compacted-persistence-providers.md)

## Outcome

Prove the immutable Society Sim starter in a real rendered game — starting with Ken's **Vintage Story** mod — and validate zero-fork portability against a second, unrelated game genre using only the public SDK and guides.

## Contract and boundaries

Keep `society-sim` 100% game-independent: all Vintage Story API bindings, block/entity hooks, and world adapters reside strictly inside the Vintage Story mod workspace, consuming only `SocietySim.dll` (on a single owner thread) or `SocietySim.Cli.dll` / `Run Society Sim.cmd` named pipe. Never add Vintage Story species, items, or lore into `SocietySim.Hosting`. Measure real rendered frame times, input-to-speech latency, and scene/entity unload behavior separately from headless diagnostics.

## Build order and executable checks

1. Wire Host #1 (Vintage Story mod) to an immutable candidate starter ZIP: persistent actor bindings (`bindActor`), firsthand/deceptive social speech (`memory`, `retrieval`, `social` with `deceptionVersion`), mixed handoff (`sim` ↔ `host`), and paired Vintage Story save/rewind slots.
2. Exercise real entity unload, handle reuse, interrupted offscreen deliveries, intentional NPC lies vs. honest errors in live dialogue, and mismatched save rejection inside the running game client.
3. Audit Host #2 (non-settlement turn-based/habitat genre) onboarding using only the packaged docs and starter ZIP; log adapter LOC and every manifest or API friction point as scoped issues for C4.

## Acceptance and recovery

Disprove by triggering a live entity despawn/respawn with handle recycling, loading an older Vintage Story save slot (verifying abandoned future memories vanish), and submitting an out-of-pair `.sim` file (must fail safely). Require measured rendered frame-time histograms and real latency logs. Roll back mod integration via its pinned prior `.sim` pair without altering `society-sim` core.

See [the multi-host onboarding audit](../onboarding-audit.md), [the zero-fork Host #2 reef adapter](../../examples/second_genre/reef_host.py), and [the Host #2 verification check](../../tests/check_second_genre_host.py).
