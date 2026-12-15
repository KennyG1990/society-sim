# Combined All-15-Module Multi-Decade & Peak-Load Benchmark

Reproduce with an independently SHA-256-verified starter archive via `python -B tests/check_combined_multidecade.py <starter.zip>` (built around `tests/CombinedLoadProbe.cs`). This exercises all 15 `EngineSession` modules enabled together with `"checkpointEncoding": "br2"` and `CompactionPolicy(RetainObservations: 32, RetainTransfers: 64, RetainUses: 64)`.

## Environment & Starter

- **Host CPU / OS:** AMD Ryzen 9 5900XT 16-Core Processor on Windows
- **.NET SDK / Runtime:** `10.0.405` (`net10.0`)
- **Measured starter archive (`artifacts/portable-c6-b.zip`):** SHA-256 `0fdfce12650e157e8b5b4d7be509fba9720d2e76b14ac18923c1cc218944b1f3`
- **Test entry point:** `tests/check_combined_multidecade.py` -> `tests/CombinedLoadProbe.cs`

## Observed Results

### 1. Multi-Decade Parity, Conservation & `br2` Compaction

| Sweep | Seed | Years | Checkpoints (`OpenVerified`) | Canonical Digest | `br2` Save Size | Epoch Counts (`obs` / `xfer` / `uses`) |
| --- | --- | --- | --- | --- | --- | --- |
| Uninterrupted parity | `101` | 60 | None (saved y60) | `y30=3706979635d8435c...`, `y60=0b59d580014c7e22...` | 36,820 B | 44 / 16 / 0 (`seq=2`) |
| Interrupted parity | `101` | 60 | y15, y30, y45, y60 | `y30=3706979635d8435c...`, `y60=0b59d580014c7e22...` | 36,821 B | 44 / 16 / 0 (`seq=5`) |
| Extended multi-decade | `202` | 90 | y20, y40, y60, y80, y90 | `y90=76abf43bd82de004...` | 51,305 B | 74 / 56 / 26 (`seq=6`) |

- **Uninterrupted vs. interrupted canonical parity:** Identical `y30` (`3706979635d8435cda03886d876bfeb23a37fa7bb71654cb8a6cbb2044bc282d`) and `y60` (`0b59d580014c7e222b24e20e9ed8dea9799b1d7378eb64628508666ea6a24f76`) digests across all 14 canonical state subsystems (`balances`, `demographics`, `lifecycleActors`, `lifecycleCare`, `households`, `mayorRecall`, `institution`, `trade`, `workday`, `contests`, `cases`, `social`, `autonomy`, `cooperation`), including step tokens, live mutual-aid `served` execution, and zero per-voter `choice` persistence inside `br2` `"institution"` payloads.
- **Conservation:** Exact `BigInteger` total coin invariance across every yearly boundary; exact `opening + births + arrivals - deaths - departures == closing` (`Reconciled == true`) every year; zero missed resource stops (`Stock.Reserved == pendingSteps.Count`).

### 2. Scaled 1,000-Actor Combined Peak-Load Burst

Exercises 1,000 bound actors partitioned across all 15 modules (`700` enrolled autonomy actors, `200` residents across `50` households, `60` civic council/utility/facility/secret-ballot participants, `20` workday production workers, plus merchants/landlords) under synchronized payday, utility outage/repair, secret ballot, and autonomous action bursts (`5` burst ticks, `19` scheduler/burst samples):

| Metric | Measured Value | Budget / Gate |
| --- | --- | --- |
| Burst latency p50 / p95 / p99 / max | `1.524 ms` / `5.667 ms` / `5.667 ms` / `5.667 ms` | `p99 < 250 ms` |
| Total peak burst elapsed | `0.028 s` | — |
| `br2` Save / `OpenVerified` reopen | `22 ms` / `68 ms` | — |
| `br2` Checkpoint file size | `69,882 B` | `< 128 MiB` |
| Peak process working set | `87.9 MiB` | `< 2,048 MiB` |

## Scope Boundaries

- These measurements verify **accelerated headless in-process C# combined-module workloads** (`1,000` active actors, `60`-year and `90`-year synthetic histories) running on a developer workstation.
- They do **not** establish a rendered host frame budget (`vs-live` / game engine ticks) and do **not** substitute for the separate owner-authorized ten-hour continuous wall-clock endurance test (`tenHourWallClockQualified: false`) or independent protected CI / branch-protection acceptance under [qualification.md](qualification.md).
