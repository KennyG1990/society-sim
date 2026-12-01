# Background autosave under the 5,000-resident workload

Archived town engineering report. [Original at bcd732d2](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/performance/background-autosave-2026-11-29.md) · [Society Sim research guide](../README.md)


**VERIFIED** for the local headless fixture. [Owning issue #3](https://github.com/KennyG1990/brickward-city/issues/3) · [November 28 synchronous baseline](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/performance/combined-resident-load-2026-11-28.md)

The background writer reduced elapsed time through the final durable drain by 6.0–9.0% against the same-build synchronous control. Overall simulated-hour p95 fell in both runs. Autosave-hour p95 remained near a second because the producer frequently filled the queue. The database writer remains the throughput bottleneck for this accelerated workload.

| Measurement | Synchronous control | Background A | Background B |
| --- | ---: | ---: | ---: |
| Active wall time through final drain | 14.025 s | 12.756 s | 13.178 s |
| Producer completed its final hour at | 14.025 s | 11.877 s | 11.906 s |
| Producer hour p95, all 72 | 850 ms | 629 ms | 801 ms |
| Producer hour p95, 24 autosave hours | 974 ms | 977 ms | 948 ms |
| Maximum producer hour | 1,103 ms | 978 ms | 988 ms |
| Submissions blocked by queue capacity | — | 19 / 24 | 17 / 24 |
| Total time blocked submitting | — | 8.128 s | 8.329 s |
| Final drain | — | 879 ms | 1,271 ms |
| Submission to durable commit p95 | 952 ms | 1,827 ms | 1,754 ms |
| Transactions and WAL checkpoints, worker sum | 11.400 s | 11.893 s | 12.309 s |
| Commit time summed across 24 saves | 4.310 s | 4.848 s | 5.281 s |
| Journal and FTS insert time summed across 24 saves | 2.915 s | 3.024 s | 2.569 s |
| Scoped local recall p95 | 6.77 ms | 7.06 ms | 6.34 ms |
| Scoped local recall maximum | 42 ms | 398 ms | 544 ms |
| Peak working set | 69.2 MiB | 72.3 MiB | 71.7 MiB |

Worker sums overlap producer and recall work. The explicit WAL checkpoint and recall timers include lock wait. Recall p99 was 9.0, 8.7 and 8.1 ms. The high single-query maxima in the asynchronous runs are consistent with the shared checkpoint gate. The measurement did not attribute each maximum to a specific wait. Autosave-hour durations include simulated work, recall, and any blocking save work. The historical synchronous runs measured 13.46 and 14.29 seconds. Seeding took 14.65–15.59 seconds and the final integrity audit took 4.99–5.94 seconds outside the active measurement.

## Workload and integrity

Each run used a fresh database, 5,000 residents, three simulated days, seed 20261128, and 1,000,000 archive events. Each completed 45,000 travel legs, 15,000 paid shifts, 13,440 purchases, recorded 1,560 failed purchases and added 120,000 events. All 24 submitted saves committed and all six explicit passive checkpoints copied every WAL frame. All 768 scoped FTS5 requests hit. The benchmark exercises durable history reads and allows background reads of the latest committed version. It does not assert read-your-writes on an uncommitted save.

Each run passed 15 assertions, SQLite quick and foreign-key checks, FTS5 index integrity, and a positive/negative visibility witness. The serialized in-memory state and the reopened state matched in the three new runs and the two historical synchronous runs.

- Save SHA-256 `F80560150F95C07F3EBF8215EFF1B96128DB5B83669833DC873931ED831AB4FA`
- World SHA-256, excluding route counters `83FEE3938F0E96CF4B8E128AD944AC544BD52FE95BB95EB6F02644C7B83B492C`

The fingerprint covers the current fixture's tick, ordered resident rows, aggregate balances and stock, and counters. The final SQLite file was 171,851,776 bytes in all three runs. Physical file hashing, simulation scheduler replay, rendered play, provider latency and physical power-loss recovery are outside this benchmark.

## Writer and crash recovery

A FIFO background worker serializes all saves. The queue has one waiting slot and one in-flight transaction. A blocked submitter can hold a third captured batch. The simulation hands off detached copies of resident rows and events. The writer records durability after the atomic SQLite transaction commits. Undo and paired control use `--sync-writer`. Exit drains the queue; failures propagate to the simulation, including a submitter waiting for capacity.

SQLite 3.53.4 ran in WAL with `synchronous=2` (FULL) and `wal_autocheckpoint=0`. Journal, observations, FTS and snapshot commit together. Every fourth save runs a passive checkpoint that coordinates with the recall connection. Checkpointing is separate from transaction durability. [SQLite synchronous settings](https://sqlite.org/pragma.html#pragma_synchronous) · [SQLite WAL](https://sqlite.org/wal.html) · [.NET channels](https://learn.microsoft.com/en-us/dotnet/core/extensions/channels)

- Before commit, an owned child was killed after entering the second transaction. The fresh process recovered tick 10 and 33 events. The second event and recall hit were absent.
- After commit, an owned child was killed after the second commit and before checkpoint or disposal. The fresh process recovered tick 20 and 34 events, including the second scoped recall hit.
- Both crash cases retained nonempty WALs and recovered the expected fixture hash. The injected write failure also stopped a submitter blocked on the full channel, failed repeated completion calls, and left the first commit intact. These tests exercise process-crash recovery and transactional rollback.

## Reproduction and evidence

AMD Ryzen 9 5900XT, 32 logical CPUs, Windows 10.0.26300, NTFS F:, SDK 10.0.404, runtime .NET 10.0.15. The operator confirmed the PC was free. A short preflight sample observed 0%, 2.49% and 2.48% process CPU before the three runs. Control ran first, followed by two background trials. No game window or provider request was used.

- Local fixture `G:\DEV_ENV\projects\BrickwardCity\backend-prototype\combined-load`. Build `CombinedLoad.csproj` in Release using the pinned SDK and restored package cache. The Release build passed with zero warnings and errors.
- Run `dotnet CombinedLoad.dll --out <fresh-directory>` for background or add `--sync-writer` for the paired control. The run manifest records the exact executable and source hashes and commands. The executable SHA-256 was `2ACC322C7CE5E3431F2D4BF5AA1419564A7741DAAC2E8BF91C92CFF008FE8E69`.
- Local raw evidence `evidence\background-20261129-014435-6a296b` contains `run-manifest.json`, all three `report.json` files and the verified cross-run `comparison.json`. Crash evidence is in `evidence\crash-20261129-014417-612279`. For a crash reproduction, run `--probe before-commit` or `--probe after-commit` with a fresh output directory, confirm `ready.json` matches the exact child PID, terminate that child before recovery, and rerun against its directory with `--probe recover-before` or `--probe recover-after`. The `--probe failure` mode uses a separate fresh directory.
- [CPU-first resident decisions and provider budgets](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/npc-memory-and-prompt-compiler.md#resident-decisions-and-provider-budgets) specifies local reasons and event-driven replanning, scoped model escalation and a zero-call offline gate. The benchmark exercised the CPU and local database paths.
