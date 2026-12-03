# Society Sim

**Give your mod a working economy.** Declare the workers, places, goods and wages in a domain file. Society Sim schedules production, tracks in-flight cargo and settles deliveries. The same starter runs a farm shop and an orbital habitat. [Portable workday guide](docs/portable-workday.md)

Society Sim is a modular .NET 10 simulation engine for games. A host selects memory, economy, law, police or fire and declares the facts it supplies. A memory-only game can register two characters and record an observation without creating a town. The existing full-town scenario is available separately.

**[Start here for software engineers and AI agents](docs/integrator-howto.md)** · [API reference](docs/module-api.md) · [Engine roadmap](docs/engine-roadmap.md) · [Research documentation](docs/research/README.md)

```sh
dotnet build src/SocietySim.Cli -c Release
dotnet run --project src/SocietySim.Cli -c Release --no-build -- check-config examples/modules/memory.json
python examples/modules/client.py
```

**[Connect Society Sim to your game](docs/connect-your-game.md)** includes a working Python-to-.NET example and wiring guides for GTA V single-player, a Pokémon Emerald ROM in mGBA, and an X4 extension.

The starter also includes a [Pokémon-style save and rewind example](examples/modules/paired_save.py). It runs headless with two trainers and validates the host save against its matching simulation checkpoint.

Choose which NPC knowledge your game supplies using the [RAG domain spec sheet](docs/rag-domains.md). The [runnable example](examples/modules/domain_journey.py) follows a park conversation across four records and a taught technique through a saved game into a workshop action.

The [character-context guide](docs/character-context.md) shows how to ask an NPC a question, retrieve witnessed events or attributed reports, and get messages ready for hosted dialogue. Try the packaged `ask_character.py` example.

For NPC conversations, the [source-backed dialogue API](docs/sourced-dialogue.md) shows how to compare conflicting accounts, ask a follow-up and read a known memory with zero model calls. The [baseline-model dialogue guide](docs/baseline-dialogue.md) covers single-account answers and the hosted quality tests.

## Try the full-town host

Use the .NET 10 SDK. From a fresh checkout, run:

```sh
dotnet run --project examples/HeadlessHost -c Release -- new 720 first.town
dotnet run --project examples/HeadlessHost -c Release -- first.town 1440 second.town
```

The example is an independent host that references only the class library. It follows two residents, advances in bounded slices, writes a checkpoint, and asks resident 1 for a reason with their evidence.

The full city scenario is available through the optional CLI:

```sh
dotnet run --project src/SocietySim.Cli -c Release -- world --population 384 --seed 71 --until 718 --save district.town
dotnet run --project examples/HeadlessHost -c Release -- district.town 1440 continued.town
dotnet run --project src/SocietySim.Cli -c Release -- why --load continued.town --resident 1
```

## Embed in a game

Use `SocietySim.Hosting.EngineSession.Connect` for a selectable set of modules. The [API guide](docs/module-api.md) includes the in-process and cross-language contracts. The full-town integration follows below.

Pin a revision of this repository and add a project reference to `src/SocietySim/SocietySim.csproj`. Use the `SocietySim.GameWorld` entry point. One owner thread calls `AdvanceSlice` toward an absolute simulated minute. Resume the same target until complete. During advancement the renderer can read `LatestFrame`, which contains only the last published positions and stable resident IDs. Query memories, inspect care requests, submit a care decision or save on the owner thread between completed slices. Game actions still pass through the simulation's authority checks. Track at most 64 residents in a frame.

Use one simulation checkpoint per game save slot. A host that persists its own scene state must associate both with the same checkpoint before offering a resume. This first extraction includes a town setting with authored jobs, terrain, institutions and materials. A different setting still needs its own mapping and any new game-specific mechanics. The lower-level types retain their existing .NET namespace and checkpoint headers for compatibility.

## Development

Run the host contract and the original game's save-handover regression:

```sh
dotnet run --project tests/HostContract -c Release
dotnet build src/SocietySim.Cli -c Release
dotnet build examples/HeadlessHost -c Release
python tests/check_district_handover.py
python tests/check_modules.py
python tests/check_services.py
```

The library has no game-engine or model-service dependency. The CLI uses the same runtime. [Brickward's unified city record](https://github.com/KennyG1990/brickward-city/issues/21) owns its game integration and scenario regressions. This private repository was extracted from [the pre-split source](https://github.com/KennyG1990/brickward-city/tree/bcd732d28bcc98b45d40bf5a45358388ef697f81/backend/town). Public distribution and license selection are pending.
