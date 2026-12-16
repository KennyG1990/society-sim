# V3-S2 · Dynamic Price Discovery, Civic Taxation & Covert Markets

[Society Sim v3](https://github.com/KennyG1990/society-sim/issues/143) · Scope v3 · Priority 2 of 7 · [Previous](2026-12-15-causal-chronicle.md) · [Next](2026-12-15-coalitions-norms.md)

## Outcome

Extend market and civic systems with opt-in capabilities (`marketDynamicsVersion: 1`, `taxationVersion: 1`, `covertMarketVersion: 1`) so cleared bids, failed fills, and local stock scarcity continuously drive bounded settlement price indices, mandate-backed civic taxes/tariffs collect into institutional treasuries with `BigInteger` conservation, and off-ledger covert trades conserve physical stock and integer balances in world truth while hiding public market disclosures until exposed or adjudicated.

## Contract and boundaries

Builds strictly on existing `commerce`, `economy`, `institutions`, `social`, and `law` without mutating legacy barter or fixed-price `commerce`/`workday` tests when unconfigured. All taxes, fines, seizures, and covert payments preserve exact single-writer `BigInteger` conservation across accounts and treasury reserves (`AccountLedger`), rejecting partial or unbacked debits cleanly. Price quotes update deterministically from accepted trades and recorded shortages within explicit host-configured floor/ceiling bounds; covert exchanges never emit public market ledger notices, never leak into `view="actor"` for non-participants, and link into `law` / `witnessReports` / `SocialDeception` only through witnessed evidence or lawful confiscation receipts.

## Build order and executable checks

1. Implement rolling per-site, per-good price discovery and bounded elasticity rules in `Commerce` / `MarketDynamics.cs`.
2. Add mandate-authorized transaction/property tax collection and treasury remittance in `Institution` / `Taxation.cs`, reconciling every debit/credit against `AccountLedger`.
3. Add off-ledger covert trade declarations, witness risk hooks, and confiscation/adjudication links without leaking covert trades into public price/market feeds.
4. Wire `ModuleCatalog`, `EngineSession`, `ModuleCommands`, `docs/commerce.md`, `docs/institutions.md`, and `tests/check_markets_taxation.py`; run `HostContract`, `check_commerce.py`, `check_firms_leases.py`, `check_workday_commerce.py`, `check_combined_multidecade.py`, `check_district_handover.py`, and `verify-pr`.

## Acceptance and recovery

Disprove via negative controls: unauthorized tax levy without an active mandate fails; tax collection on empty accounts fails atomically without partial treasury credit; price movements stay strictly within configured floors/ceilings; unconfigured manifests retain exact deterministic commerce/workday parity; unauthorized observer cannot inspect covert trade terms or trigger seizure without admissible `law` evidence; checkpoint tampering of tax/covert totals fails `OpenVerified`. Retain verified `main` baseline `e36b74f` for rollback.
