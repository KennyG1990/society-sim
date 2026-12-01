# Long-session latency through the game API

On the Windows starter, an ordinary request for a character’s latest memory stayed below 0.081 ms at the 99th percentile in the measured hour-five and hour-ten sweeps. A request submitted immediately behind a save took 101–107 ms at hour five and 227–228 ms at hour ten. These were accelerated histories. Each scenario ran for about 10–11 wall-clock seconds, including restore. No game was attached.

## What the adapter did

The same packaged client maintained 10,000 current character IDs. Each virtual hour it gave every current NPC one individually identified observation with one witness and a short line of text. One in 50 observations produced a voluntary witness report, a review against one rule, an assignment to a police or fire unit, a confirmed arrival and a resolution. Each hour produced 10,000 observations and 200 closed cases. All active characters participated. A fixed-population control retained its founding IDs. A second population replaced 1,000 current IDs each hour after the first; departed identities retained their personal histories. The fixture provides the game’s perception, movement and reports of arrival/outcome. It makes no model calls.

| Population | Virtual hour | Distinct IDs | Latest-memory p50 / p95 / p99, ms | Slowest recall, ms | All 10,000 sequentially, ms | Recall behind save, ms | Process resident after save, MiB |
| --- | ---: | ---: | --- | ---: | ---: | ---: | ---: |
| Fixed | 1 | 10,000 | 0.0384 / 0.0456 / 0.0545 | 5.00 | 416 | 33.3 | 67.1 |
| Fixed | 5 | 10,000 | 0.0538 / 0.0708 / 0.0803 | 27.55 | 632 | 100.7 | 104.8 |
| Fixed | 10 | 10,000 | 0.0523 / 0.0681 / 0.0777 | 9.53 | 601 | 227.4 | 148.7 |
| Turnover | 1 | 10,000 | 0.0392 / 0.0632 / 0.0726 | 5.90 | 457 | 33.2 | 66.2 |
| Turnover | 5 | 14,000 | 0.0529 / 0.0688 / 0.0778 | 24.87 | 596 | 107.1 | 104.5 |
| Turnover | 10 | 19,000 | 0.0478 / 0.0647 / 0.0732 | 15.14 | 512 | 228.2 | 149.5 |

The hour-ten turnover run stored 100,000 observations and 2,000 closed cases. Its 10,000 observation calls during the last hour had a p99 of 0.0867 ms. Its 200 five-call report-to-resolution sequences had a p99 of 0.403 ms. The saved slot was 13,144,670 bytes. Starting a fresh process and reopening the world took 549 ms; all 10,000 current identities returned the expected event. A departed NPC still remembered their original experience. The engine rejected a report from someone who never saw the event and restored the original closed case.

## What the timings include

- The ordinary samples measure synchronous end-to-end elapsed time across the sample Python adapter, JSON, pipe, running .NET process and decoded reply. Each sweep requested one latest memory for every current actor with one request outstanding. Sweep totals also include checking the results. Reported percentiles use nearest rank on 10,000 recall samples per sweep. The per-hour JSON includes equivalent write and five-call response statistics.
- For the queue measurement the adapter sent a save and a recall together in one pipe write and timed both replies from submission. A matched control sent two recalls together. At hour ten the second control reply took 0.120 ms with turnover; the recall behind the save took 228.228 ms. Each population made one save at each checkpoint. Save times are individual observations. Scenarios ran in fixed order. This measures the blocked request directly, without estimating how often a real player would hit it.
- The current packaged command reader handles one request at a time. Save serializes the full world, hashes and writes its payload, and flushes it before returning a durable receipt. The timing covers all those steps; it does not attribute the duration to disk alone. The process keeps past events for recall and deduplication. The command path enforces a 128 MiB checkpoint payload limit. [Save implementation](../../src/SocietySim/Hosting/EngineSession.cs) · [Command loop](../../src/SocietySim.Cli/ModuleCommands.cs)
- Load assumptions dominate the estimate. At one observation per NPC per **minute**, the same 10,000 NPCs would generate six million observations in ten hours. In the turnover fixture, between hours 5 and 10 the checkpoint grew by 6,549,350 bytes per 50,000 events, including associated cases and IDs. At that byte density a full save would reach the current limit near one million events, roughly 1 hour 40 minutes at the higher cadence. This extrapolation assumes the same payload size and case mix; the six-million-event run was not performed.

## Implications for a game

A game can associate every encountered character with a durable simulation ID, then send changes as they happen. Use a worker queue and cache the last state needed to draw nearby characters. A full serial sweep at the measured half-second cost cannot fit a 16.7 ms frame budget. A save can delay even a single interaction in the current starter. The next backend experiment is serving reads while an immutable snapshot is written, with bounded memory, identical reload state, and a receipt only after the durable write. Limiting hot history and keeping long-term records queryable is a separate requirement for dense event feeds.

ScriptHookVDotNet exposes the current pedestrian handles. The adapter still needs a persistent mapping when an entity leaves and a game handle is reused. This fixture supplies that mapping synthetically. It measures neither actual GTA population turnover nor GTA main-thread costs, frame times, thermal behavior during a ten-hour wall-clock session, semantic search, voiced dialogue, or LLM inference. [ScriptHookVDotNet World API](https://github.com/scripthookvdotnet/scripthookvdotnet/blob/main/source/scripting_v3/GTA/World.cs)

## Background checkpoint comparison

The opt-in `beginSave` API now lets the engine answer the second request while a background writer persists the world. We reran the same workload through the previous packaged synchronous API and the new packaged API. Each probe sent the save request and a recall together. All six new probes reported `writing` on the first status query **after** the correct NPC answer had arrived. The tables above preserve the original baseline.

| Population | Virtual hour | Recall behind prior blocking save (ms) | Recall behind background capture (ms) | Background durability observed (ms) |
| --- | ---: | ---: | ---: | ---: |
| Fixed | 1 | 35.635 | 5.874 | 35.266 |
| Fixed | 5 | 104.765 | 2.083 | 96.813 |
| Fixed | 10 | 254.346 | 1.885 | 192.899 |
| Turnover | 1 | 36.010 | 5.380 | 41.780 |
| Turnover | 5 | 105.656 | 1.930 | 85.965 |
| Turnover | 10 | 209.447 | 2.425 | 162.873 |

With turnover at hour ten, there were 10,000 current identities, 19,000 ever registered, 100,000 observations and 2,000 closed cases. The old and new processes peaked at **149.7 and 109.4 MiB**, respectively. File lengths and SHA-256 hashes matched at every checkpoint. Both runs restored all active identities. These are individual save probes on a single logical CPU. Capture still copies the current indexes on the owner thread; a real game's frame times and dense multi-year retention remain open. The payload limit is 128 MiB.

Reproduce the control with the previous ZIP and the command below. For the candidate, use the new ZIP, a fresh results path, and append `--background`. The harness reports data-file hashes for both modes and measures durable completion by polling every millisecond after the recall. [Exact comparative measurements and file hashes](2026-12-01-background-checkpoints.json)

## Reproduce

Windows x64, Ryzen 9 5900XT, .NET 10.0.15, Python with psutil. The runner and its one child share one logical CPU, below normal priority. The game stays closed. Temporary slots are removed on exit. From source, run the commands below with fresh output paths. The ZIP used for the recorded run had SHA-256 `2240f5f79d815ef40cacc1c320867f374d66ad55396ea9fb870b13a8b34bab00`.

```sh
python tools/build_starter.py fresh-starter.zip
python tests/profile_session_latency.py fresh-starter.zip session-results.json
```

[All hourly measurements and restore results](2026-12-01-session-latency.json) · [Reproducer](../../tests/profile_session_latency.py) · [Engineering record](https://github.com/KennyG1990/society-sim/issues/2)
