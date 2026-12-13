# Qualifying a portable build

Use the same SHA-256 checked starter for all packaged runs. Record the OS, processor and SDK, who ran it and who controls the acceptance environment. Save the paired originals before trying a new version. Neither a benchmark nor an independent build review constitutes a protected verdict.

## User paths

| Question | Entry points | Failure signal |
| --- | --- | --- |
| Can a new generation learn where to go without a cash system? | check_world_matrix.py habitat, check_social.py, check_instruction.py | Same initial choice despite a real transferable observation, or knowledge without contact |
| Does paid work persist under a successor? | check_mandates.py, check_business.py, check_succession.py, check_society_chain.py | Extra payment, revived authority, ownership drift or a free lesson |
| Can a remote installation resume a maintenance job after unloading? | check_order_leads.py, check_handoff.py, check_procedures.py, check_operation_effects.py | Replayed effects, false completion or missing reservations |
| Can a minimal host leave modules out? | check_world_matrix.py, check_modules.py, check_starter.py | Invented people, permissions, dependencies or charges |

All synthetic fixtures run against a new temporary directory. Use the separate [scene acceptance task](https://github.com/KennyG1990/society-sim/issues/26) for actual scene lifetimes and host timing. See [qualification](../plans/2026-12-12-qualification.md) for disproof cases.

## Reproduce the probes

Use a trusted local starter and the matching .NET 10 runtime. The C# probes also require the SDK. Run from the repository root. Run each command separately under a resource supervisor with one low-priority CPU, disposable storage and no other simulation worker. Use Python 3.11 or later with assertions enabled and psutil for the paced session. Substitute the authorized candidate path and independently recorded file digest.

```sh
python -B tests/check_world_matrix.py starter.zip SHA256
python -B tests/check_compact.py starter.zip previous-plain-starter.zip
python -B tests/check_portability.py starter.zip 1000 10000 100000 limit
python -B tests/check_dense_history.py starter.zip 1000 10000 100000 --compact
python -B tests/qualify_endurance.py starter.zip SHA256
```

The matrix changes the host vocabulary and enabled modules. Each pair changes only whether a departing observer shares firsthand information. A third party has no contact. Check the successor’s first destination, one reservation, levels before and after settlement, a stale callback in the mixed profile, replay and a fresh process. In settlement the host requests production after the worker has returned home. Two credits of pay, one worn tool, three inputs, two outputs and one waste unit reconcile. The host provides the work order. The broader checks in the table cover independent business decisions, services and succession. The small matrix alone cannot establish those claims.

The scale probes reference the DLL extracted from the same archive. The mixed sweep activates one in ten actors with one in a hundred under host control. The history probe runs idle and three-round dense profiles with compact saves. Compare scheduler calls in pages of 128, outside of setup, dispatch, capture, background write and reopen. Measure simulated overdue ticks separately from elapsed milliseconds between equally due actors. Cumulative allocations are distinct from peak process memory. A rejected oversized checkpoint passes the recovery check only if the previous generation can still be read. It remains an unsupported workload.

Use the [qualification task](https://github.com/KennyG1990/society-sim/issues/97) for the frozen configuration, commands and candidate measurements. The diagnostic budget on that Windows worker is p99 below 250 ms per scheduler page. Begin above 4 GiB available memory and 2 GiB scratch, stop at 2 GiB process RSS or below 2 GiB available memory. Limit ordinary commands to 240 seconds. A passing scheduler result does not give a frame budget to a host.

## Interrupted upgrade

Supply the previous plain-format starter as the second argument to the compact check. The test uses its original client to write 2,048 observations across 16 witnesses. It converts a copy with one additional observation and stops only the converter while the new file is being written. It requires a partial compact file with a consistent header, the original committed bytes and the full original observations through the previous reader. The retry must publish exactly 2,049 observations, reopen with the new digest and reject the previous digest. If publication wins a race, the test checks the complete new generation and tries a fresh copy. Three missed windows fail the diagnostic. The harness uses temporary files only.

## Continuous operation

The last command defaults to a short control. On a machine authorized for a continuous run, give the supervisor a separate ten-hour window plus setup and verification time, retain its resource stops and append `--ten-hours`. Use a watchdog for unresponsive subprocesses. A single connection advances 1,000 active identities every ten seconds for 3,600 pulses. It reconciles inventory and reservations on each pulse, retries every eleventh page, detects scheduling gaps, checks a minimum service count per actor, saves once, and compares the full set of levels in a fresh process. Capture stdout, exit code, hardware, source revision, supervisor settings and exact starter digest. The output includes combined sampled resident bytes for the host and client, page timings, event counts and persistence timings.

Use `--accelerated` to exercise all 3,600 pulses without deliberate waits. Each start token must be unique and its completion must match the original actor, job and due tick. Unfinished work must match the restored reservations. An interrupted or accelerated run supplies no ten-hour verdict. Restart in a fresh directory. Never stitch together short runs. This workload covers paced autonomy. Dense simultaneous actions, mixed host interruptions and full-scale storage are separate checks.
