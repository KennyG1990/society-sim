# Compacted epoch persistence, workday unification and provider negotiation

[Society Sim v2](https://github.com/KennyG1990/society-sim/issues/111) · Scope v2 · Priority 4 of 6 · [Previous](2026-12-14-live-rendered-hosts.md) · [Next](2026-12-14-portable-society-depth.md)

## Outcome

Remove the structural scaling and composition ceilings discovered in v1: bound long-horizon save growth beyond full replay, unify `workday` and `commerce` behind one ownership ledger, and replace flat version flags with cyclic-safe provider negotiation.

## Contract and boundaries

Preserve byte-for-byte restoration of existing `Host/1` and `br1` saves as well as v1/v2 `workday` schedules. Epoch compaction may fold closed routine receipts into verified snapshot anchors while keeping active commitments, balances, lots, mandates, and durable provenance intact, enforcing strict payload/decode limits and atomic SHA-256 verification. Provider substitution must allow the host or engine to supply travel, shifts, or dispatch without dual-owner ambiguity.

## Build order and executable checks

1. Design and build compacted epoch checkpoints (`br2` or versioned epoch stream): snapshot state + delta epochs, configurable routine fading without dropping consequential anchors, and zero-loss interrupted-compaction recovery.
2. Unify `workday` stock/routes and `commerce` lots/escrow onto one shared ownership substrate so simple workday towns can enable competing suppliers and dynamic prices mid-campaign without actor-schedule collisions.
3. Replace flat `*Version` probing with structured capability negotiation, preflight dependency-cycle rejection, and clean provider substitution for travel, shifts, and incident reporting.

## Acceptance and recovery

Disprove with three probes: (a) kill compaction mid-write and assert exact recovery of the prior generation plus clean retry; (b) replay legacy `workday` and `Host/1`/`br1` saves alongside unified multi-supplier runs verifying zero phantom goods/credits; (c) feed cyclic provider graphs, incompatible versions, and dual-owner manifests to `check-config` and `configure` and assert preflight rejection with intact world state. Retain `br1` rollback pairs before migration.

See [checkpoint encoding & epoch compaction](../checkpoint-encoding.md), [portable workday & commerce bridge](../portable-workday.md), [module capability negotiation](../module-api.md#capability-negotiation-and-provider-substitution-providernegotiationversion-1), `tests/check_epoch_compaction.py`, `tests/check_workday_commerce.py`, and `tests/check_provider_negotiation.py`.
