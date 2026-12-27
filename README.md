# Society Sim

Mara delivers bread from the bakery to the neighborhood shop. Close her road and Nia takes the long way. Nia earns the freight pay, but the shelves empty between deliveries and both households miss meals. Save halfway through a delivery and the same worker still has the cargo when you come back.

Society Sim is a deterministic .NET 10 simulation engine for games and mods. Give one character a memory, run an economy in a game with zero NPCs, or put workers, shops and households on the same supply chain. Your adapter supplies the game’s vocabulary and chooses the systems to run.

[Connect your game](docs/integrator-howto.md) · [API reference](docs/module-api.md) · [Engine roadmap](docs/engine-roadmap.md)

## Launch a server

On Windows, double-click **Run Society Sim.cmd** to open the operator console. Watch CPU, resident RAM, request traffic, enabled modules and entity counts while your adapter runs. A new server starts empty. Press **Q** to save and stop. The starter requires the .NET 10 runtime and the source checkout requires the .NET 10 SDK. [Launch and connect an adapter](docs/operator-console.md)

## Run the same neighborhood three ways

With the .NET 10 SDK and Python 3 installed, run these two commands from the repository root.

```sh
dotnet build src/SocietySim.Cli -c Release
python examples/modules/neighborhood.py --seed 71
```

The example starts three runs from the same opening save and changes only road access. By tick 30, the difference shows up in wages and meals.

| Roads available | Freight pay for Mara and Nia | Meals eaten by each household |
| --- | --- | --- |
| Main road and detour | Mara earns 10 | 5 of 5 |
| Detour only | Nia earns 6 | 3 of 5 |
| Both closed | Neither earns freight pay | 1 of 5, from opening stock |

The mill buys grain and the bakery buys flour. Households buy the bread that actually reaches the shop. The example prints who got paid, what was left on the shelves and what each buyer remembers. It also reopens a mid-run save and compares the final checkpoint with the uninterrupted run. [How the food district works](docs/portable-workday.md#household-demand-and-paid-inputs)

## What could your game do with it?

| What you want the player to experience | What the adapter and engine do |
| --- | --- |
| Ask two characters about the same night and get different accounts. | Your game identifies who saw the lanterns light up. Society Sim saves the event for May. Jo, who was elsewhere, has no such memory. For dialogue, the engine can retrieve the speaker’s evidence and prepare it for an optional hosted model. [Character context](docs/character-context.md) |
| Leave a habitat running while you explore somewhere else. | Give the engine a map and a time budget. In the [autonomous example](docs/autonomy.md), one creature experiments, another learns from it, and both pay for the trials they perform. |
| Meet someone halfway through a job. | The [handoff example](docs/handoff.md) takes over one offscreen task, loses the acknowledgement and recovers a single physical result in a small test host. |
| Watch someone change plans. | A worker can weigh a [timed obligation](docs/commitments.md) against a dwindling reserve, use a newly available place to rest and later [resume partial work](docs/progress.md). The adapter reports interruptions and actual progress. |
| Change the landscape during a trip. | [Revise the map](docs/habitat.md) with a new stop, longer crossing or retired destination. Each traveller plans from the routes they have observed. |
| Give two travellers the same map. | Let [personal experience](docs/route-learning.md) change which path each one takes. A closure or a deadline can override a familiar route. |
| Follow one item across several jobs. | A worker can spend energy on a [batch](docs/procedures.md), [leave it at a site](docs/stationary-custody.md) and rest. A replacement needs evidence that the batch is ready before picking it up. Your adapter verifies the physical results. |
| Ask someone to take a shift. | Offer [terms](docs/agreements.md) and let the actor accept, decline, defer or propose an allowed alternative. Past dealings can change the answer. Your host approves the agreement before work begins. |
| Ask what someone likes and what is happening now. | Retrieve a [personal preference](docs/preferences.md) in the speaker’s own words. Replace [temporary observations](docs/turn-context.md) between questions without making them permanent memories. |
| Hear a bad tip and rethink the next trip. | A [report](docs/social.md) can divert an explorer. A firsthand correction can change their trust in the speaker. A broken promise can cost a supplier the next order. |
| Interrupt a shipment and still account for every unit. | [Commerce](docs/commerce.md) tracks the owner, carrier, location and money held for an order. A part delivery pays only for what arrived. |
| See neighbors organize when a need goes unmet. | Opted-in actors can [pool contributions](docs/cooperation.md), elect a leader and pay a volunteer to share a limited resource. Take away trust or funding and the effort can fail. |
| Watch a supplier respond to a shortage. | With the owner's consent, two independent local reports can put [real stock up for sale](docs/commerce.md#automatic-local-quotes). A carrier earns pay on delivery. |
| Find out whether a pattern repeats. | Four observations can fit more than one explanation. The [measurement API](docs/deliberation.md) chooses where to look next and requires a second observer to replicate a prediction. |
| Take over a family business. | A [consenting successor](docs/institutions.md) can inherit cash and free stock. Private memories and elected office stay separate. |
| Pass knowledge to a successor. | Members can support a leader, pay a volunteer and [archive an observation](docs/institutions.md). A later reader can act on the report with its original attribution. |
| Let a creature decide where to feed. | Supply reachable patches and their costs. With [runtime behavior](docs/runtime-behavior.md), a mod can add a new verb mid-session. A chosen visit holds stock until the host reports the result. |
| Meet the same creature after it changes herds. | Your game supplies a persistent key, its own species and group names, and the behaviors this individual can use. A change in affiliation preserves the creature’s earlier experiences. [Actor identity](docs/actor-identity.md) |
| Pay for a shipment in a world with no characters at all. | Enable the economy and supply account IDs and opening balances. A transfer changes the two balances and survives reload. [Economy manifest](examples/modules/economy.json) |
| Let a witness report an incident before a unit is sent. | The host supplies the decision to report. Society Sim ties the report to the witness’s memory and tracks dispatch. The host confirms arrival and outcome when it owns movement. [Dispatch walkthrough](docs/integrator-howto.md#from-an-empty-game-to-a-working-adapter) |

To try the lanterns example after building, run `python examples/modules/client.py`. It saves, restarts, and asks both characters what they remember. Both README examples run headless without a model or API key.

## Wire it into a game or mod

1. **Choose the systems.** A manifest declares what your adapter can supply and which modules to enable. It can start empty. Run `check-config` to find missing inputs before opening a save.
2. **Translate the game’s data.** Map persistent game IDs, confirmed events and witnesses to engine operations. A .NET host can call `EngineSession` directly. Other hosts can exchange UTF-8 JSON lines with a local process.
3. **Advance and read the world.** Send the target time when a workday should advance, then read the resulting cargo, stock or wages. Use `configure` to change the selection while the game is running. Disabled modules retain their saved records. Settle funded orders first and keep treasury providers enabled while institutional records exist.
4. **Pair the saves.** Store the matching simulation checkpoint with each game save so loading an earlier slot restores the same people, possessions and memories that the enabled modules tracked. [Adapter and save guide](docs/connect-your-game.md). If your world may run for months, [start with these settings](docs/connect-your-game.md#worlds-that-run-for-a-long-time).

## How far does it go?

All six v2 capability slices (`C1`–`C6`) now run on the modular `EngineSession` API with `br2` epoch compaction: personality-driven deception & veracity checks, capability negotiation & workday↔commerce unification, multi-site firms & funded civic ballots, households, dependent care, municipal utilities, public facilities, market zoning, and combined 15-module 60–90 year / 1,000-actor load checks, while keeping the legacy `.town` district handover fixtures intact. [Town convergence](docs/town-convergence.md) · [Combined 15-module load](docs/performance/combined-load.md) · [Verifier & qualification gates](docs/verifier.md) · [Engine roadmap](docs/engine-roadmap.md)

Engineering suites (77 checks local and on `ubuntu-latest` CI, plus read-only `vs-villagers` Host #1 compatibility) verify deterministic headless behavior and persistence. Rendered frame times in a live game client, the owner-authorized continuous 10-hour wall-clock run, and repository branch-protection/secret configuration remain separate owner-gated qualification checks. [Latency measurements](docs/performance/session-latency.md) · [Dialogue evaluation](docs/evidence/sourced-dialogue-v1/README.md) · [Research documentation](docs/research/README.md)
