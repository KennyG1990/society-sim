# Full-town convergence and multi-decade combined-load qualification

[Society Sim v2](https://github.com/KennyG1990/society-sim/issues/111) · Scope v2 · Priority 6 of 6 · [Previous](2026-12-14-portable-society-depth.md) · [Roadmap](../engine-roadmap.md)

## Outcome

Retire the parallel full-town engine split by porting the remaining native `Town*.cs` behaviors onto modular `EngineSession` ports and qualifying realistic all-modules-enabled societies over multi-decade workloads.

## Contract and boundaries

Maintain full compatibility for the existing `.town` / `GameWorld` fixture throughout incremental porting until the full town is expressed strictly as a composable manifest profile over `EngineSession`. Combined-load qualification must measure all enabled subsystems running together (including peak events such as synchronized paydays, elections, school releases, and outages) — never extrapolating from isolated scheduler benchmarks.

## Build order and executable checks

1. Incrementally factor remaining native `Town*.cs` systems (households, care coverage, municipal utilities/sanitation, clinics/schools, town markets) onto `EngineSession` module ports, keeping existing `GameWorld` compatibility tests green after every slice.
2. Define a combined-society benchmark profile enabling `identity`, `memory`, `retrieval`, `social` (with deception), `commerce`, `deliberation`, `institutions`, `cooperation`, and civic services together.
3. Run 60–90 simulated year sweeps across multiple seeds plus scaled combined-population stress tests under the C2 protected verifier, measuring peak queues, compaction backlog, RAM, save growth, and p50/p95/p99 subsystem latency.

## Acceptance and recovery

Disprove by checking byte-identical interrupted vs. uninterrupted canonical hashes at multi-year boundaries, exact demographic/economic conservation across births, elections, firm bankruptcies, and deaths, and zero missed resource stops under combined peak load. Keep `.town` reader artifacts and matched saves until convergence is independently certified.
