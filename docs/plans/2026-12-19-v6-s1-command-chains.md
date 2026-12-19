# V6-S1: Hierarchical Command Chains, Standing Orders & Delegated Authority (`commandVersion = 1`)

- **Issue:** `#259` (`#276`, `#277`)
- **Epic:** `#258` (`Society Sim v6`)
- **Branch:** `v6/realtime-strategy-core`

## Design Summary

Add an opt-in, 100% domain-neutral `"command"` module (`CommandVersion = 1`, `requiresModules: ["identity"]`) providing:

1. **Multi-echelon formation DAG (`DefineCommandGroup`, `ManageCommandGroup`):**
   - Arbitrary opaque groups up to depth 16 (`MaxGroups = 4,096`, `MaxMembersPerGroup = 1,024`) with cycle-free reparenting, affiliation inheritance/consistency, and ordered succession lists (`MaxSuccessors = 64`).
2. **Delegated authority & attenuation (`SetCommandDelegation`):**
   - Explicit scoped grants (`*`, `orders`, `directives`, `roster`, `structure`, `delegate`) with optional `[validFrom, until)` bounds and sub-delegation chains where upstream revocation or expiry cascades immediately and sub-delegations cannot widen scopes or extend expiry.
3. **Standing directives & metric triggers (`SetStandingDirective`, `EvaluateCommand`):**
   - Postures (`hold`, `advance`, `fallback`, `escort`, `preserve`, `patrol`, `standby`), inheritance with closest `overrideParent` ceiling, and cross-module triggers (`needBelow`, `affectAbove`, `moraleBelow`, `hazardAbove`, `linkLost`, `leaderLost`).
4. **Link-aware orders & propagation (`IssueCommandOrder`, `DeliverCommandOrders`, `RespondCommandOrder`, `ReportCommandLink`):**
   - Explicit path link degradation/blackout (`connected`, `degraded`, `cutOff`), optional `network` open-route latency lookup (`networkRouteId`), delayed/held transit until delivery or expiry (`inTransit`, `delayed`, `delivered`, `active`, `completed`, `aborted`, `refused`, `undelivered`, `expired`).
5. **Automatic succession & fragmentation (`RetireActor`, `RecordLifecycle("death")`, `RecordSocial("exit")`, `vacateLeader`):**
   - Promotes the first living non-departed successor or transitions to `fragmented` (`leaderId = null`), emitting `leaderSucceeded` / `groupFragmented` deltas and protecting parked saves when disabled.
6. **Opt-out parity & verification:**
   - Byte-identical checkpoints when `"command"` is omitted; canonical SHA-256 tamper rejection; C# `HostContract` suite and dual-genre Python starter suite (`py:check_command_chains`).
