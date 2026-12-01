# Combined 5,000-resident backend benchmark

Archived town engineering report. [Original at bcd732d2](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/performance/combined-resident-load-2026-11-28.md) · [Society Sim research guide](../README.md)


**Recorded** — 2026-11-28
**Evidence status** — Verified local headless fixture, repeated twice. [Owning issue #2](https://github.com/KennyG1990/brickward-city/issues/2)

## Finding

**Durable SQLite persistence was the first bottleneck in both runs.** Journal and FTS5 inserts, resident checkpoint rows, transaction commits and WAL checkpoints occupied 11.57 s and 10.98 s, 81.0% and 81.6% of active wall time. These are disjoint spans on the synchronous writer lane. Recall overlaps some saves, so adding the read lane to those percentages would double count overlap. Transaction commit was the largest individual stage. The measurements identify the save path, with physical storage latency and SQLite indexing/page work still to be separated.

| Measurement | Run A | Run B |
| --- | ---: | ---: |
| Active simulation wall time | 14.29 s | 13.46 s |
| Durable save and checkpoint lane | 11.57 s | 10.98 s |
| Transaction commits | 4.42 s | 3.98 s |
| Journal and FTS5 writes | 3.05 s | 3.14 s |
| WAL checkpoints | 2.95 s | 2.74 s |
| Resident and checkpoint rows | 1.14 s | 1.12 s |
| Autosave p95, before periodic WAL checkpoint | 1010.6 ms | 1016.7 ms |
| Slowest autosave | 1131.7 ms | 1260.2 ms |
| Scoped FTS5 recall, total / p95 | 3.90 s / 7.7 ms | 3.61 s / 7.3 ms |
| Cached weighted A* routing | 1.33 s | 1.27 s |
| Wage transfer / purchase logic | 2.7 ms / 0.8 ms | 3.0 ms / 0.7 ms |

The one-time history load and starting checkpoint took 14.96 s and 16.34 s. The final reopen and audit took 5.50 s and 5.97 s. Both are outside the active-loop table. Peak process working set was 70.1 and 70.2 MiB. Each final database was 171,851,776 bytes.

## Workload and verification

- Three days, same seed and fresh local databases. 5,000 residents travel between homes, 64 employers and 48 shops over a weighted 40×40 road graph. A bridge closure changes the shortest path and invalidates cached routes. New departures recalculate from the graph; trips already underway retain their scheduled ETA.
- Each run recorded 45,000 completed legs, 15,000 paid shifts, 13,440 purchases, 1,560 failed purchase attempts, and 120,000 new journal events. Money and stock stayed balanced. There were 22,369 route searches and 22,631 cache hits for the commute legs.
- One million history events are indexed with scoped observations. The query plan starts from the resident's observation key before FTS5. Twenty extra recall requests overlap each of 24 autosaves, with four steady queries per simulated hour. All 768 queries found an eligible hit. The hidden-memory positive and negative witness passed.
- The scratch SQLite adaptation uses WAL and `synchronous=FULL`, with one transaction per 180 simulated minutes and a separate checkpoint every fourth save. It writes all 5,000 checkpoint rows at each save.
- Both runs passed 14 recorded assertions, simulation ledger invariants, SQLite quick and foreign-key checks, and FTS5 external-content integrity. The reopened save digest matched. Repeated runs matched. Reusing an existing output directory was explicitly rejected.
- Release built with .NET SDK 10.0.404, ran on .NET 10.0.15 with SQLite 3.53.4. Ryzen 9 5900XT, 32 logical CPUs, NTFS on F:. The user reported a quiet PC and preparation samples found no game processes.

**Reopened save SHA-256** — `F80560150F95C07F3EBF8215EFF1B96128DB5B83669833DC873931ED831AB4FA`
**World SHA-256, excluding route instrumentation** — `83FEE3938F0E96CF4B8E128AD944AC544BD52FE95BB95EB6F02644C7B83B492C`
**Benchmark assembly SHA-256** — `B090466B31A5582079AB6EE87CF875A73604AF665778C159F1549D0D546ABE3B`

## Reproduce and interpret

Code and NuGet lockfile are under `G:\DEV_ENV\projects\BrickwardCity\backend-prototype\combined-load`. Build Release with the portable SDK, then run `dotnet .\bin\Release\net10.0\CombinedLoad.dll --out <fresh-directory>` twice. The defaults reproduce this workload. The local run evidence directory is `G:\DEV_ENV\projects\BrickwardCity\backend-prototype\combined-load\evidence\full-20261128-180335-832ed2`, with a report and SQLite database per trial plus machine samples.

The benchmark covers a synthetic city with real routing, transactions, saved state and lexical recall during the same run. Its compact road grid, repeated history templates and forced recall bursts define the test boundary. Rendering, semantic embeddings, LLM calls, resuming the transient event queue after a crash, and production autosave scheduling remain unverified.

## After-action record

Keep the repeat control, ledger checks, and independent readback. A small smoke preceded the full workload. Keep setup and audit outside live timings, and separate commits and checkpoints in telemetry. The first observed performance risk is the roughly one-second synchronous autosave tail. A later comparison can move persistence behind a bounded writer queue and measure queue lag, durability and replay with the same fixture.
