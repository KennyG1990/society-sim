# How many personal histories can the host save?

[Qualification #57](https://github.com/KennyG1990/society-sim/issues/57) used the starter from [65494a5](https://github.com/KennyG1990/society-sim/commit/65494a54ec843ae4c301b10023de6f3251b226f6), SHA-256 `C292855BEDAA5B6321198D2D72022DBA7BEF83962343777564D4A33325B22A20`. Windows, .NET 10, one below-normal logical processor. These are short headless diagnostics.

Run `python tests/check_dense_history.py STARTER.zip 1000 10000 100000` from the checkout. Use one isolated worker with DOTNET_PROCESSOR_COUNT=1. Each process starts a new slot, binds stable identities, gives 1% to a synthetic host and uses pages of 128 events. Only the starting level changes. An actor at 95 waits. An actor at 5 performs three one-tick actions worth 30 each. Every completion creates one personal observation. The host immediately acknowledges physical actions. A separate observer checks snapshot isolation. The test adds stock and an observation after capture and checks every restored actor against the earlier generation.

## Default format

| Actors | History | Events | Page p50 / p95 / p99 / worst ms | Advance s | Peak process MiB | Capture / total save ms | File bytes | Reopen ms |
| ---: | --- | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 1,000 | idle | 1,000 | 0.83 / 8.54 / 8.54 / 8.54 | 0.016 | 59 | 3 / 49 | 760,143 | 80 |
| 1,000 | active | 7,000 | 1.19 / 14.22 / 20.24 / 20.24 | 0.137 | 72 | 2 / 72 | 2,328,672 | 107 |
| 10,000 | idle | 10,000 | 0.78 / 1.05 / 8.72 / 8.72 | 0.079 | 115 | 18 / 114 | 7,512,582 | 427 |
| 10,000 | active | 70,000 | 1.27 / 2.52 / 27.96 / 42.04 | 1.223 | 212 | 12 / 241 | 23,196,232 | 996 |
| 100,000 | idle | 100,000 | 0.92 / 1.16 / 16.32 / 36.26 | 1.015 | 458 | 290 / 1,137 | 75,204,879 | 4,080 |
| 100,000 | active | 700,000 | 1.61 / 3.33 / 34.78 / 147.25 | 14.331 | 831 | 238 / 949 | Failed at 128 MiB | Prior only |

The active 100k world completed 297,000 simulated and 3,000 physical actions. All 300,000 live receipts reached the intended actors. No completion was late by a simulated tick. Processing completions due at the same tick spanned up to 2.108 seconds of wall time. The earlier 469-byte generation survived the refusal byte-for-byte and reopened with its original receipt. The active population could **not** be restored. The runner reports this capacity failure with exit 2.

Page latency covers scheduler calls. The probe also prints p99 with callbacks, allocation totals, capture time and process working set including the checking code. It retains token indexes and opens a new session in the same process. Idle rows have no completion delay sample. A 250 ms scheduler p99 budget is a diagnostic bound. These results give no host frame guarantee, ten-hour stability result or claim about histories longer than three actions.

## Opt-in compressed format

[Follow-up #59](https://github.com/KennyG1990/society-sim/issues/59) uses [checkpointEncoding br1](../checkpoint-encoding.md). Pass --compact to the same driver. This run used SHA-256 `223A62864F4FA91A0A79E5A6B0922A980814D6EE519FDF62F3C08D25C202D4D1`. Timings are a single sample per profile, with the same per-actor correctness checks. Changes in scheduler timings can reflect background load.

| Actors | History | Page p50 / p95 / p99 / worst ms | Advance s | Peak process MiB | Capture / total save ms | File bytes | Reopen ms |
| ---: | --- | --- | ---: | ---: | ---: | ---: | ---: |
| 1,000 | idle | 0.77 / 8.20 / 8.20 / 8.20 | 0.014 | 58 | 2 / 32 | 29,126 | 71 |
| 1,000 | active | 1.12 / 10.92 / 19.27 / 19.27 | 0.126 | 71 | 2 / 77 | 328,760 | 105 |
| 10,000 | idle | 0.73 / 0.86 / 7.92 / 7.92 | 0.089 | 104 | 15 / 130 | 257,047 | 398 |
| 10,000 | active | 1.11 / 2.23 / 17.78 / 24.17 | 1.128 | 193 | 12 / 307 | 3,237,745 | 914 |
| 100,000 | idle | 0.88 / 1.01 / 11.80 / 33.48 | 1.095 | 396 | 234 / 1048 | 2,531,141 | 3,271 |
| 100,000 | active | 1.48 / 3.17 / 27.27 / 99.07 | 13.628 | 1254 | 189 / 1906 | 32,302,775 | 8,334 |

All six profiles passed the per-actor, authority, inventory and generation checks. With 100,000 active actors the engine restored all 300,000 observations. Completion skew was zero ticks with immediate synthetic replies. The largest wall-time span for completions at a single tick was 2.013 s. Scheduler page p99 including callback processing was 27.91 ms. The probe allocated 2,811,404,656 bytes cumulatively over the advance. Reopening the save and copying a snapshot on the host thread still cost time. The smaller file does not resolve these latency constraints.
