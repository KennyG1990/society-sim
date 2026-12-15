# V3-S3 · Informal Coalitions, Boycotts, Strikes & Social Norms

[Society Sim v3](https://github.com/KennyG1990/society-sim/issues/143) · Scope v3 · Priority 3 of 7 · [Previous](2026-12-15-markets-taxation-covert.md) · [Next](2026-12-15-affect-morale.md)

## Outcome

Bridge pairwise social edges and formal institutions with opt-in `coalitions` and community norms (`coalitionVersion: 1`, `normVersion: 1`) supporting voluntary cliques, trade guilds, worker associations, coordinated economic boycotts, labor strikes against underpaying employers, aligned voting blocs, and witnessed norm violations that damage reputation or trigger social ostracism even without formal legal charges.

## Contract and boundaries

Extends `social` and optional `commerce`/`workday`/`institutions` integrations without mutating existing pairwise trust, rivalry, or secret-ballot semantics when unused. Membership, pledges, boycott/strike participation, and ostracism apply strictly at host-confirmed ticks and respect actor departures/deaths (`LifecycleBook`). Boycotts refuse commerce/hiring matches against targeted counterparties while active; strikes withhold scheduled coalition labor cleanly without corrupting settled pay or escrow balances; norm penalties update social reputation/affinity strictly from firsthand or valid attributed evidence, never omniscient hidden infractions or ungrounded LLM output.

## Build order and executable checks

1. Implement coalition pledges, dissolutions, boycott targets, strike declarations, and norm rules/breaches in `Social` / `CoalitionsAndNorms.cs`.
2. Enforce boycott filters inside `Commerce`/`OrderPlanning` matching and strike refusals inside `Workday`/`Cooperation` scheduling when enabled.
3. Wire `ModuleCatalog`, `EngineSession`, `ModuleCommands`, `docs/social.md`, and `tests/check_coalitions_norms.py`.
4. Run `HostContract`, `check_social.py`, `check_deception.py`, `check_firms_leases.py`, `check_funded_civic_ballots.py`, `check_combined_multidecade.py`, `check_district_handover.py`, and `verify-pr`.

## Acceptance and recovery

Disprove via negative controls: non-member cannot issue coalition boycott/strike orders; settled escrows/wages remain intact when a strike starts; unwitnessed norm breaks confer zero stigma; departing/deceased actors leave active coalitions and strikes without orphaned locks; ending a boycott/strike restores normal eligibility; checkpoint tamper fails `OpenVerified`. Retain verified `main` baseline `e36b74f` for rollback.
