# Run the Society Sim server

Double-click **Run Society Sim.cmd** in the extracted Windows starter. A terminal opens with a live server, process graphs and a world summary. Install the .NET 10 runtime for the starter or the .NET 10 SDK for a source checkout. The Windows launcher accepts an explicit runtime executable through `SOCIETYSIM_DOTNET`. An installation can also supply its absolute runtime path on the first line of a sibling `dotnet.path`.

On other platforms with .NET 10, run `dotnet SocietySim.Cli.dll serve` from the starter. From source, run `dotnet run --project src/SocietySim.Cli -c Release -- serve`. A fresh default world opens with zero modules. The server waits for an adapter. A disconnected adapter leaves the server and its current world running.

## What the operator sees

| Reading | Meaning |
| --- | --- |
| Health and adapter | Waiting, serving, processing a request, or last request rejected. An idle connection can be healthy. Rejected commands have their own cumulative count. |
| CPU | Change in this server process's CPU time over the sampling interval divided by elapsed time and logical processors visible to .NET. The full bar is 100% of that capacity. The first frame needs another sample. |
| RAM | Current resident working set in MiB and process peak. The bar's labelled scale grows in powers of two. Includes the .NET runtime and simulation data. |
| Load | Completed game API requests per second, total handled and total rejected since launch. A busy request shows its elapsed time. Dashboard sampling does not create API requests. |
| World and modules | The server's world ID and current module selection. The host chooses when an enabled workday advances. |
| Entities | Counts from the active stores for bound identities, registered memory actors, observations, scheduled workers, meal schedules, accounts and units in the shared civic registry. A worker may also have an identity and memory. Each count describes its own registry. A dash indicates an inactive or unconfigured store. Zero means an active store is empty. |

The dashboard refreshes about once per second. While a long request owns the simulation, it keeps displaying process measurements and the most recent available entity counts. `serve --json` writes one telemetry sample per line for logging. Agents can also call `sessionStats` on either the standard connection or the local server for the same world counters. Inactive counts are omitted in JSON. These counters cover the modular `.sim` runtime.

## Connect a mod

A single local adapter holds the named pipe at a time. The Windows server restricts it to the current user. Launch both ends at the same privilege level. The mod sends ordinary JSON-lines requests and receives the same receipts as `connect`. The initial greeting identifies the running world and its active modules. A game hosting multiple players can send their events through this one adapter connection.

From the starter folder, run `dotnet SocietySim.Cli.dll attach society-sim` in another terminal and enter:

```jsonl
{"id":1,"op":"sessionStats"}
```

The packaged Python adapter can attach to the default world:

```python
from client import GameConnection

with GameConnection(pipe="society-sim") as game:
    print(game.call("sessionStats"))
```

To watch counters move in a scratch world, start the packaged server with `dotnet SocietySim.Cli.dll serve --manifest memory.json --pipe memory-demo --slot demo.sim`. In another terminal in the extracted folder run:

```python
from client import GameConnection

with GameConnection(pipe="memory-demo") as game:
    game.call("registerActor", actorId="may")
    game.call("registerActor", actorId="jo")
    game.call("observe", eventId="bell-1", tick=1, text="I heard the bell.", witnesses=["may"])
    print(game.call("sessionStats"))
```

The console now shows two memory actors and one observation. The counts remain visible after the adapter disconnects. For native or remote-game integration, the mod server runs the adapter locally. This transport exposes a named pipe on the operator machine.

## Save and stop

Press **Q** or **Ctrl+C** in the server terminal. With redirected input, send a line containing `quit`. The server drains an accepted background save and writes the current checkpoint before reporting a clean stop. During play, the adapter can use `save` or `beginSave` when it needs a durable checkpoint. Forced termination can lose changes since the last durable save.

The default slot is under the current user's local application data in `SocietySim/Operator/<pipe>.sim`. Use `--manifest FILE`, `--slot FILE` and `--pipe NAME` to isolate worlds. Keep the manifest alongside the slot and supply it at restart, or let the adapter reselect the modules. Disabled modules retain their saved data. Each slot admits one writer. An adapter can reconnect after its previous connection closes. [Module and save contract](module-api.md)
