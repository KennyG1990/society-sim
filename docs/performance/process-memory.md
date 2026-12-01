# How much RAM does Society Sim use?

On December 1, 2026, the Windows starter with 10,000 characters and 40,000 short observations reached **86.45 MiB peak resident memory** across three runs. A separate 10,000-founder basic town used **45.11 MiB resident** at the end of its first day. These are independent game profiles. The town uses a rotating high-detail budget of 16. Longer history, longer text, more enabled systems, a host game, graphics and a local model can change the budget substantially.

## Measured processes

Windows x64, AMD Ryzen 9 5900XT, .NET runtime 10.0.15, Release, `DOTNET_PROCESSOR_COUNT=1`, below-normal priority. Each row gives the median of three fresh runs. All figures are MiB (1,048,576 bytes). Working set includes resident shared pages and private pages. Private commit is memory reserved against the system commit limit for this process. The columns overlap. [Microsoft working set](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.workingset64) · [Private memory](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.privatememorysize64)

| Workload and phase | Resident working set | Private commit |
| --- | ---: | ---: |
| Extracted starter, empty memory world ready | 27.85 | 7.16 |
| After recording 4 observations for each of 10,000 actors | 72.35 | 51.29 |
| After the durable save returned | 83.70 | 61.76 |
| Fresh starter process, same checkpoint reopened | 67.01 | 49.92 |
| After querying the last 2 observations of every actor over JSON lines | 84.84 | 62.50 |
| In-process basic town, 10,000 founders, before advancing | 38.23 | 17.14 |
| Same town after 1,440 simulated minutes | 45.11 | 22.44 |

Windows measured each starter process externally. The three writer high-water marks at save were 85.40, 85.38 and 86.45 MiB. The reader and writer ran separately. The measured total excludes the Python game adapter, rendering, and other programs on the PC. Each memory event had one witness and the same short text. This fixture does not measure years of unique memories per resident.

An independent C# host also measured the managed heap. After restoring the same workload and checking all 10,000 actors, the process used 74.72 MiB resident and the managed heap estimate was 33.61 MiB. A final diagnostic collection reduced the estimated managed heap to 17.68 MiB with the world still live. The basic town’s equivalent managed estimates were 12.25 and 7.63 MiB. Forcing a collection changed the process working set, so the ordinary figures in the table were taken first. [Managed heap measurement](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalmemory)

## What this tells us about Rust

The v1 memory module retains registered actors, event IDs, observations and per-witness lookup lists. Each recorded event remains in memory for deduplication and replay. `recall(limit=2)` limits the result, while the engine keeps older events. Loading the checkpoint also decodes JSON and rebuilds the indexes. All of these costs still require an explicit storage design in a native implementation.

Rust offers native code and compile-time ownership checks without a tracing garbage collector. For an engine shipped inside many games, it could reduce the minimum memory footprint or variability during collection and allow a native library without a separate .NET runtime. The actual difference in RAM and frame-time tails depends on workload and data representation. These measurements cover C# only. A Rust comparison should use the same external API, event content, witness isolation, replay semantics, durability, and save/restore queries. Measure the empty process, steady-state resident memory, peak committed and resident memory, and p95/p99 times. [Rust ownership](https://doc.rust-lang.org/book/ch04-00-understanding-ownership.html) · [Android team’s systems-language rationale](https://security.googleblog.com/2021/04/rust-in-android-platform.html)

## Reproduce

Use the .NET 10 SDK and Python 3. The optional external Windows observer uses `psutil` (tested with 7.0.0). From the source root:

```sh
dotnet build tests/HostContract -c Release
python tests/profile_ram.py --repeat 3
python tools/build_starter.py fresh-starter.zip
python tests/profile_packaged_ram.py fresh-starter.zip --repeat 3
```

The in-process test launches separate writer, cold reader and town processes. Each reader checks the recalled event IDs for every character. The external observer extracts the actual starter and sends commands via its packaged client. Both scripts write their measurements to stdout. [Raw bytes by run and phase](2026-12-01-process-memory.jsonl) · [Engine task](https://github.com/KennyG1990/society-sim/issues/2)
