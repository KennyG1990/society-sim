# Society Sim

Society Sim is a deterministic .NET 10 simulation engine for games and interactive worlds. An adapter tells the engine who exists, which events happened, and which systems to run. A host can give a single character a persistent memory, run a supply chain offscreen, or embed a headless town.

## What you can use today

| Use case | What Society Sim handles | What your host supplies |
| --- | --- | --- |
| Track individuals across scenes | Resolves the same actor after reload and preserves its kind, roles, affiliations and capabilities. | One persistent key per individual and the behaviors your adapter permits. [Actor identity guide](docs/actor-identity.md) |
| Give characters memories | Records witnessed events, retrieves relevant accounts, tracks who learned what, and restores those records with the save. | Stable actor IDs, event IDs, time, and who perceived or received the information. |
| Ground dialogue in evidence | Selects what the speaker can disclose, compiles context, and returns citations. A host can display an account directly or use a hosted model to phrase it. | The speaker, listener and question. For generated speech, the host chooses the provider and presents the result. |
| Run work and deliveries | Schedules a worker, moves goods, preserves cargo through an interruption, stocks the destination and settles wages on completed delivery. | Workers, accounts, places, goods, routes, opening balances and the target tick. |
| Handle reports and dispatch | Records reports, matches dated rules and tracks police or fire units through dispatch, arrival and resolution. | Incident and jurisdiction data, available units, and confirmations for movement the host controls. |
| Simulate a whole town | A separate town profile runs households, schedules, production and services, publishes resident positions and explains selected decisions. | A host that adopts the town's clock, scenario rules and checkpoint format. |

## Try it from source

Install the .NET 10 SDK and Python 3. Run these commands from the repository root.

```sh
dotnet build src/SocietySim.Cli -c Release
python examples/modules/client.py
python examples/modules/workday.py examples/modules/workday-market.json --until 10
```

In the first example, May sees the lanterns light up. After saving and reopening, May can recall the event and Jo’s history is empty. In the second, at tick 10 the destination holds four units and the worker has received five units of currency. Swap in `workday-station.json` to run the same adapter with different workers, goods and places. [Workday walkthrough](docs/portable-workday.md)

Run `python examples/modules/neighborhood.py --seed 71` to compare a food district with its main road open, with a detour, and with both roads closed. Household purchases draw down the same stock that employers pay workers to replenish. The output includes each buyer’s memories, each account balance and the checkpoint hashes after a restart.

## Connect your own host

1. Choose the modules you need in a manifest. Use `check-config` to see which inputs are missing.
2. From .NET, call `SocietySim.Hosting.EngineSession.Connect`. From another language, start the CLI’s `connect` process and exchange one UTF-8 JSON object per line.
3. Bind host entities to persistent IDs. Submit confirmed events and actions, advance any enabled schedule, and use the returned state to update your presentation. Give each balance, inventory and clock one owner.
4. Pair each host save with its matching simulation checkpoint. The paired-save example demonstrates a rewind with two save generations. [Integration guide](docs/integrator-howto.md) · [API reference](docs/module-api.md) · [Adapter guide](docs/connect-your-game.md)

## Scope and evidence

The modular API keeps enabled capabilities together in a `.sim` checkpoint. The full-town profile runs through `SocietySim.GameWorld` with its own `.town` checkpoint. Enabling the workday module gives a host production, hauling and wages. The town's wider household and institutional behavior still requires the town profile. The host defines the mapping to its world. [Engine roadmap](docs/engine-roadmap.md)

The headless tests cover save and rewind, interrupted deliveries, wage settlement and source-backed dialogue. Published measurements include a 10,000-identity latency study and a held-out dialogue evaluation with the questions, responses and scoring limits. They measure engine workloads. Rendering and end-to-end interaction latency depend on the host. [Latency study](docs/performance/session-latency.md) · [Dialogue results](docs/evidence/sourced-dialogue-v1/README.md) · [Research index](docs/research/README.md)
