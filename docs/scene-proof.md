# Scene handoff and recovery check

The [portable contract](handoff.md) keeps simulation identity and authority separate from short-lived host objects. This [test adapter](../tests/scene/probe.py) drives an actual Godot SceneTree in headless mode. It lives under tests. No engine dependency, assets or game-specific vocabulary are required in Society Sim.

## Reproduce

Use an isolated Windows worker, Python 3.11+, .NET 10 on PATH and the exact Godot 4.6 stable executable pinned in the probe. Verify the starter digest against the [candidate record](https://github.com/KennyG1990/society-sim/issues/26). Supply a trusted build. Use the [same external resource guard](performance/qualification.md) as the portability checks, including the 240 s limit.

```sh
python -B -u tests/scene/probe.py --godot PATH_TO_GODOT.exe --starter PATH_TO_STARTER.zip --sha256 DIGEST
```

The driver creates a unique folder under temporary storage, copies its own scene into it and redirects child data and logs there. It starts one scene host and one simulation process together. It deliberately stops its first pair of child processes after the host records an effect. It then opens fresh copies of saved pairs. Never use this harness on an existing world. The driver prints the evidence directory before the first launch. Retain it until review. Discard only that directory to clean up.

## What to inspect

1. In `trace.jsonl` find the maker travelling from lane to yard. Approach brings the viewer near the moving actor. The engine hands execution to the host without changing the step. Stop halfway, destroy the nodes and recreate the scene. Check position, action token and actor while slot 7 changes occupants. Godot instance IDs change. Slot numbers belong to this adapter.
2. Interrupt work while one unit is reserved. Invalidate the callback immediately, before unloading. Reject it again after the maker moves from slot 8 to slot 7. Keep the reservation across authority changes. Reject an early placement and old revision.
3. The `pivot` pair holds the pending step, actor mappings and simulation digest. The first host records a placement and moves one tile node before either process is forcibly stopped. Recover from the journal without performing the physical placement again. Refuse a journal bound to another digest or token. Send the confirmed outcome, retry it and reject a contradictory outcome.
4. Rewind the same pair using a separate timeline and refuse the job. Reopen both settled pairs. In `report.json` compare maker progress (100 versus 0), tiles in the crate (2 versus 3) and on the wall (1 versus 0). Both should have zero reservations. The courier stays at the depot with two stored tiles and a private opening note. The engine records the outcome. The host separately reports a witnessed event to the maker only.

The driver measures elapsed process-frame intervals across five short headless sessions. These include waiting for local commands. No rendered frame rate, full game integration, power-loss durability or protected release qualification follows from this test.

## A second actor while the first is waiting

The default case keeps the courier idle. Append `--active-peer` to the same command for the [overlapping work check](https://github.com/KennyG1990/society-sim/issues/105). When the maker reaches the original due tick, the host withholds the reply. Advance the same simulation while the maker is still waiting. The courier has a decaying charge level, two cells at the depot and a two-tick action. The simulation decides when to use one cell.

| Tick | Locker units | Reserved | Physical cells | Courier |
| --- | ---: | ---: | ---: | --- |
| 6 | 2 | 0 | 2 | At the threshold |
| 7 | 2 | 1 | 2 | Starts recharging |
| 8 | 2 | 1 | 2 | Still working |
| 9 | 1 | 0 | 1 | Completes and remembers |

Project the confirmed stock count into the scene. Subtracting reservations here would make a cell disappear before use. The pending maker step keeps its identity, original due tick, ownership, place, progress and reservation while the clock advances. Inspect the courier’s experience on both restored branches. Changing whether the maker places the tile must leave the already settled cell use intact.
