# Connect Society Sim to your game

Suppose a shopkeeper tells the player, “I was at work.” For that line to mean anything, the character the player clicked needs a persistent identity, the simulation needs a record of what that resident did, and the game needs to show the answer for that same person. Start by making that round trip work for one character and one save slot.

## Choose a starting point

Use the [modular game API](module-api.md) for a game that already owns its characters, time, or economy. It accepts observations from your host adapter. Supply the actual witnesses and query `recall` for the actor who was clicked. The modular API also offers an independent ledger, law review and civic dispatch. The game-specific bridge still needs to deliver the confirmed facts.

Use the town host below when you want Society Sim to run the residents' daily schedules and the authored town economy. The `ask` operation below belongs to this town profile.

## Run the town host and client

With the .NET 10 SDK and Python 3 installed, run these commands from the repository root:

```sh
dotnet build examples/StdioHost -c Release
python examples/StdioHost/client.py
```

The Python program stands in for a game. It starts one .NET process, advances it to minute 720, asks resident 1 about their day, saves, exits and reopens the slot. It checks the resident, clock and remembered evidence after the restart. This example runs locally without accounts, model calls, network listeners or a game installation. [Client](../examples/StdioHost/client.py) · [Process that hosts the library](../examples/StdioHost/Program.cs)

| If your game can… | Wire it this way |
| --- | --- |
| Reference a .NET 10 library | Pin the engine revision, add a project reference to `src/SocietySim/SocietySim.csproj`, and own one `GameWorld` per running world. Use `FoundTown` for the basic profile or `Open` for an existing checkpoint. [C# game loop](../examples/HeadlessHost/Program.cs) |
| Start a local child process | Launch `dotnet examples/StdioHost/bin/Release/net10.0/StdioHost.dll new slot-a.town` once. To resume, replace `new` with the selected input checkpoint. Read replies and write requests on a worker or asynchronous queue. |
| Only call the host game's mod or emulator APIs | Write a small adapter in that environment. A PC companion can own the .NET process and translate the mod's available transport to the same requests. The included example speaks UTF-8 lines on standard input and output. A socket or file relay needs an implementation on both ends. |

### What goes over the wire

Each line is one JSON object. Send one request at a time. Match the returned `id`, check `ok`, then consume `result` or handle `error`. For instance:

```jsonl
{"id":1,"op":"frame"}
{"id":2,"op":"advance","minute":720}
{"id":3,"op":"ask","resident":1}
{"id":4,"op":"save"}
```

The lines above illustrate the operations. After `advance`, repeat that same absolute minute with fresh request IDs until `result.complete` is true before asking or saving. A partial slice exposes the previously published `frame`. The sample follows resident 1. A C# host can select up to 64 residents per tracked frame at opening. The `ask` response includes a resident ID, tick, answer and evidence. To accept an actual simulation commitment, first request `careOffers`, then send `coverCare` with the selected caregiver's resident ID. The engine checks that the shift is available and reachable. `save` writes the output file named at startup. Closing standard input ends the process.

## What the adapter must decide

| Decision | What to persist or implement |
| --- | --- |
| Which person and place? | Store a binding such as `(campaign A, local shopkeeper) → resident 1` and `(district, store) → scene/marker`. Bind stable logical characters and locations. A sprite, pedestrian or ship object can unload and come back with a different runtime handle. Retire dead or removed identities explicitly. |
| Whose clock? | Convert elapsed game time to absolute simulation minutes using a saved origin and time scale. Define pause, fast travel and reload behavior. Yield between slices. A renderer can keep drawing the last completed frame while the next is computed. |
| Who decides each outcome? | Assign one writer for each fact, such as cash, cargo or battle results. Send player intentions to that writer. For facts owned by the game, read the game's confirmed outcome before acknowledging it. A dropped connection or an unloaded scene proves nothing about a delivery. |
| How do saves match? | Give each host save slot a checkpoint ID. Write a new simulation checkpoint, persist the same ID and bindings with the game save, and keep the previous pair until both succeed. On load, restore the named pair. An older save, emulator rewind or alternate campaign needs its own matching checkpoint. These are adapter responsibilities. If a checkpoint doesn't open, [the message tells whether it's damaged or from a newer engine](checkpoint-encoding.md#when-a-save-doesnt-open). |
| What if delivery is repeated? | The sample request ID matches a reply within a connection. For production mutations that may be retried, persist a command ID and the authoritative receipt, or reconcile against the checkpoint before retrying. A timeout is an unknown outcome. |
| What can a character say? | Read that resident's evidence. A dialogue layer can phrase what they perceived. If the game wants the character to remember an outside event, add a typed observation with source, time and witness checks. The example API does not import arbitrary lore, game events or map geometry. |

## Three adapter patterns

**A world that streams actors in and out.** Bind the character's persistent ID when its visual object appears. Release the visual handle when the scene unloads. On the next interaction resolve the same ID and request its evidence. Try a second character who missed the event to verify the boundary.

**A turn-based world with rewind.** At the save boundary, pair the host state with the durable hash returned by the simulation. On rewind, reopen the corresponding pair. Check that an event from the abandoned future disappears from the witness's memory. The [paired-save example](../examples/modules/paired_save.py) exercises both generations and rejects a mismatched pair.

**A world with its own logistics.** If the host owns inventory, submit observations only after it confirms a handover. If Society Sim owns the delivery, project the returned cargo and balances into the scene. Interrupt a shipment and check which worker has the goods, whether the destination received anything and whether anyone got paid. [Portable workday](portable-workday.md)

## Worlds that run for a long time

Out of the box, a world keeps every map change, every order and every danger for good, so that it can answer any repeat. After months of play such a list can be full, and then the world refuses new orders, for example. If your world may run for long, let go of what is settled from the start:

```json
{
  "version": 1,
  "world": "village/slot-a",
  "provides": ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
  "enable": ["identity", "memory", "behavior"],
  "checkpointEncoding": "br2",
  "compaction": {
    "retainObservations": 256,
    "retainTransfers": 64,
    "retainUses": 64,
    "retainHabitatChanges": 256,
    "retainNeedDeltas": 256,
    "retainSettledOrders": 256,
    "retainSettledHazards": 32,
    "retainSustainedEvents": 1024
  }
}
```

`world`, `provides` and `enable` are [those of your game](module-api.md#select-the-modules). The last two fields can stay as they are for most games. They don't depend on which modules are on. Saves get much smaller, too.

| Setting | What stays | What it costs |
| --- | --- | --- |
| `retainHabitatChanges` | The map itself and the newest 256 changes. | If your game sends an older change again, it's refused instead of answered with `applied: false`. |
| `retainNeedDeltas` | All levels, and the newest 256 changes that your game reported. | The same. |
| `retainSettledOrders` | Every open order, and at least the newest 256 that are settled. | `orderStatus` doesn't know older ones any more. **An `openOrder` that is sent again that late opens the order a second time.** With `skills`, report what somebody learned from an order before it goes. |
| `retainSettledHazards` | Every active danger, and at least the newest 32 that are over. | `hazardStatus` doesn't show older ones any more. |
| `retainSustainedEvents` | The reports of everybody who is still asleep or at it, and at least the newest 1,024 of those who are done. | If your game sends an older report again, it's refused instead of answered with `applied: false`. |
| `retainObservations` | The newest 256 memories of each actor, and all that are cited as evidence. | Actors forget older ones when the world is opened again after a save. The results of their own actions count too, unless you [leave them out](runtime-behavior.md#what-people-remember-of-their-actions). [A memory policy](checkpoint-encoding.md#epoch-compaction-rules-br2) can keep the important ones for longer. |
| `retainTransfers`, `retainUses` | All balances and stocks, the newest 64 payments and the newest 64 uses of stock in the [workday](portable-workday.md). | The older ones only show in the totals. |

- **How high?** After a crash your game may send its last requests again. Set each number to at least as many as it could repeat. Higher numbers cost memory and larger saves.
- **With `markets` or `commerce`,** also look at `retainMarketSignals` and `retainTrades` in the [rules for `br2`](checkpoint-encoding.md#epoch-compaction-rules-br2). They change what `tradeStatus` shows, so they aren't in this manifest.

### Keep the map small

A world has room for 2,048 places at a time, and a place for 64 exits. Those that are gone don't count, so clean up:

- **Gone for good:** Send `retire` for the place. Everybody has to leave first. Its ID can't be used again, and the save keeps it.
- **Comes back,** like a market stall: Keep the place and send `disconnect` and `connect`. Then the save doesn't grow with every market day.

### Look at the limits now and then

Some limits have nothing that makes room, such as the 100,000 actors a world can ever have. `limitStatus` shows how full each one is. Ask once in a while, such as when the player saves, and warn yourself early. [All limits, and what makes room](limits.md)

### Switch a world that already runs

1. Save, close the world, and keep a copy of the slot together with its game save.
2. Add `checkpointEncoding` and `compaction` to the manifest and open the slot with it. Nothing else has to be converted. This also works when a list is full already.
3. Save. From then on the slot has the new format.

There is no way back for that slot: without `checkpointEncoding` `br2` it's refused, and an older engine may refuse it, too. That's what the copy is for. [All steps, with checksums](checkpoint-encoding.md#migrate-a-copy)

## Acceptance test for your first port

Pick one actor and one place. Bind the actor, advance time offscreen, interact, save, quit both processes, and reload. Check that their identity, time and evidence match the checkpoint. Repeat with the character unloaded and with the wrong checkpoint or a rejected action. The game should keep the last confirmed state and give an explicit unavailable or rejected response. For any financial or inventory feature, add interruption and duplicate-event cases before enabling it.
