# Wire your first game to Society Sim

To connect to an operator's already-running world, open **Run Society Sim.cmd** and use `GameConnection(pipe="society-sim")`. Both ends must run as the same local user. [Operator console and metrics](operator-console.md)

Start with one question a player could ask. For example, “Did the dock clerk see the gate open?” You need two stable character IDs, a game event, and a way to tell who witnessed it. Add dispatch when you also want the clerk to be able to report it. This guide works with the extracted starter. The example requires the .NET 10 runtime; the optional sample adapter uses Python 3.

For NPC dialogue, enable `memory` and `retrieval`. The [character-context guide](character-context.md) covers exact lookups, ranked recall, hosted semantic search and prompt assembly. Run `python ask_character.py` in the extracted starter for a working conversation fixture.

Run `python domain_journey.py` in the extracted starter to follow a promise across records and teach an apprentice from a notebook. The [RAG domain spec sheet](rag-domains.md) includes the selection rules and copyable JSON requests.

To let a population run while the host is elsewhere, run `python autonomy.py` in the starter. The [autonomy guide](autonomy.md) walks through time budgets, physical execution and learning from another individual.

To take over one pending task when the player arrives, run `python handoff.py`. The [handoff guide](handoff.md) covers duplicate callbacks, temporary scene handles and a paired rewind.

For an actor that chooses among visible targets, run `python behavior.py` in the starter. Follow the [runtime behavior contract](runtime-behavior.md) to supply your own needs and actions during play.

To give your game autonomous work, enable `workday` and `economy`. Declare workers, places, goods, targets, times and pay. Run `python workday.py workday-market.json --until 10` in the extracted starter. Swap in `workday-station.json` to run a second setting through identical code. [Workday API and ownership guide](portable-workday.md)

## How the simulation runs

If your host has multiple kinds of actors, enable `identity` and assign each persistent individual a key. Run `python actor_identity.py` in the starter to see two creatures of the same kind take different roles and keep their own history across loads. [Map your actors](actor-identity.md)

For a district with buyers and paid material inputs, run `python neighborhood.py --seed 71` from the extracted starter. The domain file sets the schedules, routes, prices and eligible workers. Advance the workday and read its outcomes. The engine handles purchases, wage settlement, shortages and optional personal memory. [Neighborhood contract](portable-workday.md#household-demand-and-paid-inputs)

The game adapter translates a confirmed game event into a command. The enabled module validates the command, applies it to that world and returns a receipt. Queries read that state. In a memory-only world, waiting ten seconds changes nothing. A clock tick on an observation comes from the host. In a dispatch world, a busy unit stays busy across scene unload and save/reload until the game confirms what happened. An LLM can put a character’s recalled evidence into words. The model has no authority to file a report, invent a witness or change an account through dialogue text.

The full-town scenario also runs autonomous schedules, households and production. From source, use `GameWorld.AdvanceSlice` to advance it toward an absolute simulated minute, and resume that target until complete. Its `.town` checkpoint and scenario API are separate from `EngineSession` and its `.sim` slot. Choose the modular API below for a host that brings its own world.

## Size a host

Measure a page of work and a save separately. The diagnostic target was **p99 below 250 ms** for scheduler calls with a budget of 128 events. This excludes host callbacks and gives no frame rate guarantee. At 100,000 actors the slowest page took 164 ms. The probe observed events due on the same tick up to 2.39 seconds apart, including requests still awaiting host replies.

The [reference run](https://github.com/KennyG1990/society-sim/issues/97#issuecomment-7674572788) used starter D from revision `7b1d3e6`, Windows 11, one below-normal worker on a Ryzen 9 5900XT and .NET SDK 10.0.404. Each size ran once, with three rounds of the same action, 1% host execution and optional `br1` saves. These timings describe that workload. Full-town services, rendering and ten continuous hours remain outside this measurement.

| Actors | Scheduler p99 (ms) | Capture (ms) | Start to durable (ms) | In-process reopen (ms) | Peak working set (MB) |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1,000 | 20.706 | 3 | 83 | 111 | 75 |
| 10,000 | 25.948 | 13 | 339 | 946 | 209 |
| 100,000 | 33.342 | 392 | 2,653 | 8,435 | 1,370 |

Snapshot capture occupies the caller. Time to confirmed durability includes capture, intervening work and status polling. Reopen measures `OpenVerified` before the separate state audit. Memory uses decimal MB for the probe process.

Both formats cap stored payloads at 128 MiB. The compact reader also caps expansion at 256 MiB. [Test conversion on a copy](checkpoint-encoding.md) and measure your own history, callbacks and reload before choosing a population.

## From an empty game to a working adapter

1. Extract the starter into a new directory. From there run `dotnet SocietySim.Cli.dll modules`. When using source instead, run `dotnet build src/SocietySim.Cli -c Release` from the repo root, then use `dotnet src/SocietySim.Cli/bin/Release/net10.0/SocietySim.Cli.dll` and prefix manifest paths with `examples/modules/`.
2. Decide which system owns each fact. For a park ticket, the game can own admission and the engine can own money. For a dock, the game owns visibility and movement. The engine can own personal memory and assignments. Keep a durable map from host character and unit IDs to IDs in this save. An object pointer or a sprite slot can be reused.
3. Copy the closest manifest. Set `world` to a stable save-branch ID. Put the selected features in `enable` and only the capabilities the adapter implements in `provides`. Run `dotnet SocietySim.Cli.dll check-config witness-dispatch.json`. Expect `ready: true` and `providers.incidentReports` equal to `witnessReports`. A missing provider or competing owner is a setup error.
4. Run `dotnet SocietySim.Cli.dll connect witness-dispatch.json harbor.sim` in a scratch directory and wait for the ready line. In a game, launch the process once per world and communicate over its standard streams off the rendering thread. In a .NET host you can call the same operations in-process on one owner thread. The API reference includes both forms.
5. Send the following lines in order. Use a fresh slot for this tutorial. May saw the gate open. Jo stood elsewhere. The game supplies May’s decision to file a report. The game has yet to confirm the unit arrived.

```jsonl
{"id":1,"op":"registerActor","data":{"actorId":"may"}}
{"id":2,"op":"registerActor","data":{"actorId":"jo"}}
{"id":3,"op":"observe","data":{"eventId":"gate-7","tick":12,"text":"I saw the east gate open.","witnesses":["may"],"site":"east-gate","kind":"gate-open"}}
{"id":4,"op":"recall","data":{"actorId":"jo"}}
{"id":5,"op":"reportFromMemory","data":{"reportId":"case-7","actorId":"may","eventId":"gate-7"}}
{"id":6,"op":"registerUnit","data":{"service":"police","unitId":"unit-2"}}
{"id":7,"op":"requestResponse","data":{"service":"police","reportId":"case-7"}}
{"id":8,"op":"save"}
```

Every reply must have the matching `id` and `ok: true`. Reply 4 returns `[]`. Reply 5 returns `{"applied":true}`. Reply 7 returns state `enRoute` and unit `unit-2`. Reply 8 returns `{"saved":true}`. Close standard input, relaunch with the same manifest and slot, then send:

```jsonl
{"id":1,"op":"reviewReport","data":{"reportId":"case-7"}}
{"id":2,"op":"dispatchStatus","data":{"service":"police","reportId":"case-7"}}
{"id":3,"op":"reportFromMemory","data":{"reportId":"case-7","actorId":"may","eventId":"gate-7"}}
```

The report records May, tick 12, the east gate and source event `gate-7`. The subject is unknown. The same unit is still en route. Replaying the report returns `{"applied":false}`. To run a smaller example automatically, `python client.py` demonstrates memory-only save and restart.

## Try a game-save rewind

Run `python paired_save.py` from the starter (in the checkout, `python examples/modules/paired_save.py`). It uses a turn-based host fixture. One trainer sees a badge, and a bystander misses it. Reopening the later save restores the badge memory. Rewinding to the earlier save removes that future memory. Deliberately mixing the early game marker with the later simulation file is rejected. This example uses synthetic host state and needs Python 3 and the .NET 10 runtime. An actual game adapter still supplies identity, witnessed events, save hooks and presentation.

## Instructions for an integration agent

- Start by reading the live `modules` response. Use `requires`, `requiresModules`, `owns` and `operations` to construct the manifest. Confirm the negotiated `providers` map before binding hooks. Capability and operation names are case-sensitive. Use the field names in the API reference.
- Locate the host's real hooks for identities, observations, actions, outcome confirmation, and save/load. Record which are available and who owns each fact. If the host cannot supply a required fact, present the missing capability or disable the module. Use a scratch campaign during integration.
- Send one JSON object per line and check the reply before acting. Persist a stable domain event ID across retries. A connection-local request ID only matches the reply. Handle `ok:false` explicitly. For a lost response, recover the paired checkpoint and replay the same domain event with the same inputs.
- Attach one slot to one running world. Checkpoint before acknowledging durable outcomes. Keep a matching host save and simulation checkpoint for each save generation. During rollback, restore that pair. A standalone `save` only commits the simulation half.
- Acceptance for a new adapter: reproduce the transcript, including the empty recall and identical assignment after reload. Then trigger the equivalent event inside the actual game, unload/reload the scene and save slot, and verify the same identities, witnesses and outcomes. Report packaged-protocol and in-game verification separately.

## Pick the profile

| Goal | Start with | The host must supply |
| --- | --- | --- |
| A character remembers the player | `memory.json` | Stable characters and observations with witnesses |
| A character discusses what different people said | `context.json` and [the sourced dialogue guide](sourced-dialogue.md) | Character and listener IDs, observations, report delivery and a hosted chat adapter for free questions |
| A park sells tickets | `economy.json` | Stable accounts, currency units, opening balances and a confirmed price |
| A game already has a dispatch call feed | `civic.json` | Reports, rule definitions, units, confirmed arrival and outcome |
| A witness can report from personal memory | `witness-dispatch.json` | Observations, report intentions, rule definitions and unit/arrival/outcome hooks |
| A game needs the autonomous town | Use the full-town source example in the repository README | Host clock targets, save pairing and any scene mapping |
| A host wants deltas, what-if forks or UI drilldown | Use the [host ergonomics](host-ergonomics.md) session controls | Poll filter cursor, fork budget and `world`/`actor` POV choice |

[API fields and persistence reference](module-api.md)
