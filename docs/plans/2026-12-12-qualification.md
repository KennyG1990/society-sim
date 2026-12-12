# Portability and production qualification

[Portable societies](https://github.com/KennyG1990/society-sim/issues/16) · Scope v1 · Priority 6 of 6 · [Previous](2026-12-12-institutions.md) · [Roadmap](../engine-roadmap.md)

## Outcome

A second developer can use the starter, public interfaces and guides to integrate an unfamiliar host. Keep production claims scoped to tested configurations. Qualification runs throughout P1–P5 and becomes the final gate once their dependencies are present.

## Portability matrix

| Data-only scenario | Required observations | Refutation |
| --- | --- | --- |
| Habitat | Local exploration, scarcity, learned behavior and generational transfer | The engine requires jobs, currency or a species-specific switch |
| Settlement | Production, contracts, inheritance, services and knowledge transfer | Goods or policy effects appear without work, authority or funding |
| Remote station | Limited stores, maintenance and interruption under mixed execution | Unloaded work duplicates, loses a claim or contradicts a paired save |

Use one immutable build, identical public SDK and different definitions. Require memory-only and zero-actor controls. Count host glue and record every workaround. Separate a real host run from these synthetic scenarios.

## Build order and evidence

1. Establish fixtures for the C# and JSON-lines interfaces. Exercise module selection, missing providers, incompatible versions and upgrade from the previous supported generation. Test the packaged launcher, operator counters and diagnostics from a clean extraction.
2. Measure idle, mixed and dense histories at 1k, 10k and 100k actors in capped steps. Run a ten-hour session on an authorized machine. Report throughput, pending-age fairness, p50/p95/p99 and worst latency, resident memory, allocations, save size and writer pressure. Separate setup, simulation, persistence and host frame timings. Freeze hardware-specific budgets before scoring. Stop on excessive load or storage pressure. Include the 128 MiB checkpoint boundary and realistic IDs.
3. Exercise reduced scheduling fidelity without changing identity, reservations or physical outcomes. Inject disconnects, storage errors, old snapshots, mismatched generations, corrupt data and cancellation during migration. Verify the previous generation remains recoverable. Retain exact counts per operation, errors, seeds, repetitions, environment and candidate digest. Expected rejections are checked separately from unexpected failures.
4. Require zero observed lost or duplicated effects, unauthorized disclosures, broken restores and unexplained divergences. Report the sample denominator. A finite run cannot prove a zero population failure probability. Performance budgets and tested limits must travel with the package.

The qualification owner collects evidence. A designated independent service or operator must fetch the candidate, reject stale or altered proof and issue the release verdict. Missing, stale or failed checks keep release unready. Publishing requires its own authority. Roll back with the matching last supported client, binary, configuration and paired save.
