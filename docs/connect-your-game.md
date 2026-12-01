# Connect Society Sim to your game

Suppose a shopkeeper tells the player, “I was at work.” For that line to mean anything, the character the player clicked needs a persistent identity, the simulation needs a record of what that resident did, and the game needs to show the answer for that same person. Start by making that round trip work for one character and one save slot.

## Choose a starting point

Use the [modular game API](module-api.md) for a game that already owns its characters, time, or economy. It can accept personal observations from a GTA, Emerald or X4 adapter. Supply the actual witnesses and query `recall` for the actor who was clicked. The modular API also offers an independent ledger, law review and civic dispatch. The game-specific bridge still needs to deliver the confirmed facts.

Use the town host below when you want Society Sim to run the residents' daily schedules and the authored town economy. The `ask` examples in the game-specific sections refer to this town profile.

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
| How do saves match? | Give each host save slot a checkpoint ID. Write a new simulation checkpoint, persist the same ID and bindings with the game save, and keep the previous pair until both succeed. On load, restore the named pair. An older save, emulator rewind or alternate campaign needs its own matching checkpoint. These are adapter responsibilities. |
| What if delivery is repeated? | The sample request ID matches a reply within a connection. For production mutations that may be retried, persist a command ID and the authoritative receipt, or reconcile against the checkpoint before retrying. A timeout is an unknown outcome. |
| What can a character say? | Read that resident's evidence. A dialogue layer can phrase what they perceived. If the game wants the character to remember an outside event, add a typed observation with source, time and witness checks. The example API does not import arbitrary lore, game events or map geometry. |

## GTA V single-player

**First slice:** let the player talk to the same store clerk before and after driving across Los Santos.

1. Create a single-player ScriptHookVDotNet script for the targeted GTA build. Its scripting host uses .NET Framework; run Society Sim in a separate .NET 10 process. A script can receive tick and input events. Keep pipe I/O off the game tick and enqueue the completed result for the next tick. [ScriptHookVDotNet](https://github.com/scripthookvdotnet/scripthookvdotnet) · [Script events and examples](https://github.com/scripthookvdotnet/scripthookvdotnet/wiki/Getting-Started)
2. Store `campaign / shop / clerk` against a simulation resident. Bind the current ped to that identity when the shop streams in. On interaction, send `ask` for the bound ID. If the shop unloads, release the ped handle and keep the binding and simulation alive.
3. Drive away, advance time, return and talk again. Check the resident ID and the clock in both replies. A later courier adapter could give Society Sim ownership of a shipment and GTA ownership of the visible vehicle. It needs explicit pickup, interruption and delivery commands and receipts before stock or pay can change. The supplied demo covers the clerk conversation and clock on the simulation side.

## A Pokémon Emerald ROM running in mGBA

Before wiring emulator hooks, run the modular [paired-save example](../examples/modules/paired_save.py) or `python paired_save.py` from the starter. It verifies a trainer's memory, a bystander and two save generations. Use `beginSave` at the boundary where the adapter captures game state, wait for the durable content hash, and supply that hash on reconnect. The synthetic fixture exercises the adapter contract. The emulator-specific steps below still require validation on your chosen game.

**First slice:** leave a town, return, and ask the same NPC what they have been doing.

1. In an editable Emerald project, a concrete first actor is the twin in Littleroot Town. Emerald resolves an active object from its map group, map number and local object ID. Associate that tuple with a stable character key. Give a recurring trainer who moves maps an explicit alias. Persist that key and the campaign/checkpoint binding. The map's object definitions and interaction scripts are concrete hook points. [Littleroot Town and its twin](https://github.com/pret/pokeemerald/blob/master/data/maps/LittlerootTown/map.json#L22-L36) · [Field interaction](https://github.com/pret/pokeemerald/blob/master/src/field_control_avatar.c#L273-L312) · [Object lookup](https://github.com/pret/pokeemerald/blob/master/src/event_object_movement.c#L1234-L1273)
2. Have that interaction script publish a small request in a mailbox defined by your ROM build. An mGBA Lua script can observe the mailbox on frame callbacks and relay the request to a PC companion. One option is a loopback listener in Lua and a companion that connects once, buffers complete messages, and writes the reply back via Lua. Resolve the mailbox from the exact ROM build. The companion looks up the bound resident and calls `ask`. Return bounded text or an authored text token through that same mailbox. Choose your own game's text encoding and line limits. Emit once per interaction, acknowledge its sequence number, and keep waiting off the emulation thread. [mGBA scripting API](https://mgba.io/docs/scripting.html) · [mGBA socket server example](https://github.com/mgba-emu/mgba/blob/master/res/scripts/demos/socketserver.lua)
3. Keep battles, parties and native inventory under the ROM's authority. If a battle should influence memory, have the adapter submit the confirmed battle result to the modular observe operation with a stable event ID and explicit witnesses. A berry bought through a simulated shop needs a single transaction owner and a confirmed handover before either side awards it. On a save-state rewind, restore the matching simulation checkpoint or suspend interaction until a matching pair is loaded.

This route runs the simulation on the emulator's **PC**. The mailbox, relay and dialogue script are mod code to write. An unmodified cartridge on original hardware would require a different integration and transport.

## X4: Foundations extension

**First slice:** speak to a station worker, leave the sector, then return to the same worker and ask what they remember.

1. Use Mission Director cues for in-game interactions and observations. Key bindings by campaign and a persistent actor identity, with station/sector as location. When a ship or worker ceases to exist in X4, reconcile that identity before projecting further activity. Egosoft documents the event-driven cues and actions available to extensions. [Modding support](https://wiki.egosoft.com/X4%20Foundations%20Wiki/Modding%20Support/) · [Mission Director guide](https://wiki.egosoft.com/X%20Rebirth%20Wiki/Modding%20support/Mission%20Director%20Guide/)
2. In an AI Live integration, reuse the existing Mission Director → Lua boundary and the save identity. Its world-sync cue already emits a save-scoped faction relations observation. Add a distinct simulation endpoint in a local companion that forwards to StdioHost. Reuse the callback-based Lua HTTP transport and keep Player2 on its existing route. Mission Director can emit with `raise_lua_event`; Lua can reply using `AddUITriggeredEvent` to a cue waiting on `event_ui_triggered`. Include a conversation/request ID to handle the player walking away before the answer arrives. The engine's offline `ask` supplies evidence that an optional dialogue model can express. [Egosoft UI ↔ MD events](https://wiki.egosoft.com/X4%20Foundations%20Wiki/Modding%20Support/UI%20Modding%20support/Talking%20with%20MD%20and%20AI%20scripts/) · [AI Live world-sync cue (private)](https://github.com/KennyG1990/x4_AiLive/blob/a95de23037436cfec758aad378325b63ae396520/md/ai_influence_worldsync.xml#L7-L24) · [AI Live HTTP transport (private)](https://github.com/KennyG1990/x4_AiLive/blob/a95de23037436cfec758aad378325b63ae396520/ui/addons/ai_influence_chat/aic_http.lua)
3. Leave ships, wares, cargo transfers and trade completion under X4's authority. To let a resident remember a delivery, capture an actual confirmed transfer, resolve who could perceive it, and send one typed receipt. A docked ship alone establishes its location. If the ship leaves without trading, the adapter must preserve that outcome. Use the modular observe operation for each witnessed account and deduplicate the transfer in the X4 adapter. The current town profile has its own economy, so mapping simulated grocery inventory onto the same X4 station stock would create two writers.

## Acceptance test for your first port

Pick one actor and one place. Bind the actor, advance time offscreen, interact, save, quit both processes, and reload. Check that their identity, time and evidence match the checkpoint. Repeat with the character unloaded and with the wrong checkpoint or a rejected action. The game should keep the last confirmed state and give an explicit unavailable or rejected response. For any financial or inventory feature, add interruption and duplicate-event cases before enabling it.

The independent C# and Python hosts are runnable here. The GTA, Emerald and X4 sections are implementation designs for their respective mod environments. Live game verification and distribution licensing remain open.
