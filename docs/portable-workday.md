# Give a mod an autonomous workday

A mod can supply its own workers, places, goods and accounts and let Society Sim run a small production and delivery economy. The same adapter in this starter runs a farm supplying carrots to a shop and an ice processor supplying water cells to a habitat. Only the input data changes.

## Run it first

With the .NET 10 runtime and Python 3, extract the starter into a folder and run these commands there. Use fresh paths for your first two saves.

```sh
python workday.py workday-market.json --until 5 --slot market.sim
python workday.py workday-market.json --until 10 --slot market.sim
python workday.py workday-station.json --until 10 --slot station.sim
```

At tick 5, Jules carries four carrots. The shop has zero and Jules has earned zero. At tick 10 the shop has four, Jules has earned five cents, and the employer has fifteen left. The station follows the same rule with a drone, water cells and credits. In a source checkout, build `src/SocietySim.Cli` in Release first. The Python adapter and domain examples are under `examples/modules/`. Python is optional for a mod that calls the process or C# library directly.

## Decide who owns what

| The mod supplies | The engine owns |
| --- | --- |
| Stable campaign, worker, place, good and account IDs. Map your real game's IDs here. | One job, cargo assignment and location/route state per worker in this world. |
| Routes between workplaces and destinations, desired stock, batch size, production and travel time, wage and opening balances. | Shortage detection, selection of an available local worker, production, travel, unloading, payroll and the empty return trip. |
| The current absolute game tick, in one consistent unit. A disruption or consumption the game has actually accepted. | The deterministic work schedule, remaining journey time on a pause, stock deductions and retry-safe settlement. |
| What a player sees and which NPCs actually witness something. | The `workdayStatus` your presentation reads. Enable `memory` separately to record a real witness through `observe`. |

A manifest advertises `actorIds`, `placeIds`, `goodIds`, `accountIds` and `openingBalances`. Enable `economy` and `workday`. Workday owns `workdaySchedule` and `workdayStock`; the economy module owns balances. If a game already runs its native shop, choose which inventory is authoritative before connecting it. A memory-only host can continue with just `memory`. No call to an AI provider is needed to run a workday.

## Wire the API

1. Inspect the `modules` catalog. Write the `manifest` portion of a domain example to its own JSON file for `check-config` and `connect`. In C# use `EngineSession.Connect`. In other languages run one `dotnet SocietySim.Cli.dll connect manifest.json slot.sim` process for the world and exchange one JSON object per line. Use a background game worker for this exchange.
2. Call `openAccount` with the opening balances, then `setupWorkday` with the resident and route arrays in the domain example. Identical setup can be replayed on reconnect, including in a different array order. Conflicting definitions are rejected. Supply distinct same-currency payroll accounts for a worker and their eligible employers.
3. On a game update send `advanceWorkday` with the absolute target and a batch budget. If `reached` is false, repeat the **same target** on another update. Then call `workdayStatus`. Move game representations to reflect the returned tick and phase. Do not independently grant wages or spawn duplicate stock.
4. If a player interrupts a haul, submit `controlHaul` with the actor, trip and current revision from the view. A pause retains cargo and the remaining travel time. A resume at a later tick continues that trip. A command replay cannot undo a subsequent change. To consume goods, submit `consumeStock` with a stable game transaction ID, destination, good and positive quantity. A newly depleted shelf can trigger another shift at the next advance.
5. Save the normal session using `save` or `beginSave` plus its durable receipt, and bind the game save to that checkpoint generation. Copy on branch or rewind. The ledger, clock, positions, stock and in-flight assignments live in the same `.sim` image. The [integration guide](https://github.com/KennyG1990/society-sim/blob/main/docs/integrator-howto.md) describes pairing game and engine saves. The starter includes `paired_save.py`.

### Operation reference

| JSON-lines operation | In-process C# method | Result |
| --- | --- | --- |
| `setupWorkday` | `EngineSession.SetUpWorkday(WorkdaySetup)` | `applied` for first setup or identical replay. The resident's `home` identifies their base for this work schedule. |
| `advanceWorkday` | `AdvanceWorkday(WorkdayAdvance)` | Actual `tick` and `reached`; positive durations use the host's chosen tick unit. |
| `workdayStatus` | `ReadWorkday()` | Workers, phases, cargo, destinations' on-hand balances and the tick they describe. |
| `controlHaul` | `ControlHaul(HaulControl)` | `applied` for a pause or resume on the named trip and revision. |
| `consumeStock` | `ConsumeStock(StockUse)` | `applied` for a withdrawal with a stable ID. Replaying the same withdrawal returns false. |
| `balance` | `Balance(accountId)` | Current account, currency and amount from the same ledger used for wages. |

Setup, haul control and stock consumption wrap a Boolean as `{"applied":true}` or `{"applied":false}` on the wire. Their C# methods return the Boolean directly. A rejected JSON request returns `ok:false` and an error. An agent can run the two domain examples and compare the IDs in the returned rows to its mapping before connecting graphics.

**Example exchange.** After the market domain is initialized, send these requests in order. A pause occurs at the last advanced tick.

```jsonl
{"id":1,"op":"advanceWorkday","data":{"targetTick":5}}
{"id":2,"op":"workdayStatus"}
{"id":3,"op":"controlHaul","data":{"actor":"jules","trip":1,"revision":0,"pause":true}}
{"id":4,"op":"advanceWorkday","data":{"targetTick":17}}
{"id":5,"op":"workdayStatus"}
{"id":6,"op":"controlHaul","data":{"actor":"jules","trip":1,"revision":1,"pause":false}}
{"id":7,"op":"advanceWorkday","data":{"targetTick":22}}
{"id":8,"op":"balance","data":{"accountId":"jules"}}
```

At tick 17, the four units remain with Jules, with five ticks of travel remaining. At tick 22, the goods and wage settle together. A shelf changes on accepted unloading even if the player is offscreen. The worker phases are `idle`, `producing`, `hauling`, `paused`, `awaitingPay` and `returning`. At a site the view includes `place`; in transit the route and due tick (or frozen remaining time) identify position along the trip.

## Contract limits

Workday v1 supports 1–128 residents and 1–128 routes per setup and one receiving stock entry per destination/good pair. IDs use ordinal, case-sensitive comparison. Idle workers at the declared source are considered in stable actor order. Routes use stable ID order, with one active consignment per route. A batch produces up to the shortage from a declared producing site, consuming worker time. A funded employer pays per completed delivery. If its balance falls before arrival or the payee cannot receive the wage, the worker retains the cargo at the destination. After funding or freeing account capacity, advance again at the same tick to retry. The module does not reserve the employer's cash at booking.

Time advances only when the host calls the API. Valid targets are 0 through 10^12, monotonically increasing within a save generation. `maxSteps` (default 32, range 1–256) bounds due-time batches per call. This is an initial portable production system. Recipes with inputs, a shared vehicle fleet, competing suppliers, dynamically changing route definitions and a full autonomous city have separate requirements. The historic town retains its own scenario API and `.town` saves. Preserve the previous reader and original save for rollback; a save containing workday needs its matching reader.

## Verification for engine maintainers

From a checkout with the Release CLI built, run `python tests/check_workday.py`. To verify a copied starter and the previous ledger format independently, run `python tests/check_workday.py --starter NEW.zip --previous-starter RAG-DOMAINS-v1.zip`. `python tests/check_starter.py NEW.zip` also executes the published JSON example.

| Fixture | Continuous run vs. reload at tick 5 | Interrupted branch |
| --- | --- | --- |
| Farm market | Identical tick-17 file SHA-256 `01ccd26fedf5b2d26f02032b869d57483246a90bc1509e8cb50192302f8e9868` | Tick 17: four carrots on Jules, zero on shelf, zero wage. Tick 22 after resume: four on shelf, five cents earned. |
| Orbital station | Identical tick-17 file SHA-256 `4c1d82559823b015e890de4701f9d4fbab9f2aa568b50620ee205b75ff5eda6c` | Same outcome for drone-42, four water cells and five credits. |

The tests also exercise an unstaffed route, insufficient funds during travel, retrying payment, consumption and replenishment, duplicate requests, disabled-module reload, a malformed saved trip, and reopening a previous-version ledger byte for byte. These fixtures use the public host process and synthetic settings. They do not measure game frame times or establish whole-city throughput. [Engine task and delivery record](https://github.com/KennyG1990/society-sim/issues/2)
