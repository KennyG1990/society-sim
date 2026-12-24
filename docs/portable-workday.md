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
| The current absolute game tick, in one consistent unit. A disruption or consumption the game has actually accepted. | The deterministic work schedule, remaining journey time on a pause, stock deductions and retry-safe settlement. Completed `<actorId>/<trip>` deliveries can also feed verified mastery when [skills](skills-crews.md) (`skillMasteryVersion: 1`) is enabled. |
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
| `transferWorkdayStock` | `TransferWorkdayStock(WorkdayStockBridge)` | Conserves goods between a `workday` shelf and a `commerce` `Lot` (`toCommerce` / `toWorkday`) for the shelf owner (`workdayCommerceBridgeVersion: 1`). |
| `balance` | `Balance(accountId)` | Current account, currency and amount from the same ledger used for wages. |

## Unified workday and market (`workdayCommerceBridgeVersion: 1`)

Enabling both `workday` and `commerce` lets simple workday schedules coexist with competing market suppliers (`supplyPolicy`, `shortage`, `buy`, `deliver`) on the same world ledger while enforcing two ownership boundaries:

1. **Conserved stock bridge (`transferWorkdayStock`):** `direction: "toCommerce"` deducts `units` from `(place, good)` on `workday` (for the shelf owner `actorId` only) and mints an equivalent `commerce` lot whose ID equals `eventId`. `direction: "toWorkday"` exports an unencumbered `commerce` lot (`lotId`, condition `100`, matching site/good/owner) back onto the `workday` shelf. Replaying an identical `eventId` returns `applied: false`; mismatching terms or cross-ledger checkpoint tampering fail loudly.
2. **Schedule collision guard:** Any actor scheduled in `workday` is blocked from overlapping manual work (`produce`, `makeBatch`, `pickup`, `move`, `handover`, `deliver`, `return`) inside `commerce` (`"Workday owns this actor's schedule."`). Separate market suppliers and carriers compete cleanly on the same goods. See `tests/check_workday_commerce.py`.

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

Time advances when the host calls the API. Valid targets are 0 through 10^12, monotonically increasing within a save generation. `maxSteps` (default 32, range 1–256) bounds due-time batches per call. The historic town retains its own scenario API and `.town` saves. Preserve the matching reader and original save for rollback.

## Household demand and paid inputs

In the extracted starter, run `python neighborhood.py --seed 71`. From a checkout use `python examples/modules/neighborhood.py --seed 71`. The example runs three worlds from identical opening bytes, changes road access, advances to tick 30, then repeats from a checkpoint with a smaller time-slice budget. The seed selects the initial meal time. The scheduler makes subsequent choices deterministically.

| Definition | Effect |
| --- | --- |
| A route’s optional `input` has `good`, `units` per output, `unitPrice` and `seller`. | At job acceptance the employer buys available input stock at the source. A partial affordable batch is allowed. Stock and payment change together. The base producer spends time to supply a raw good. |
| A route’s optional `carrier` names an eligible worker based at its source. | Alternatives share one destination/good balance, employer, opening stock and target. The engine considers open routes by production plus travel time, then route ID and worker ID. Cargo and work in progress count toward the target. Pay is due upon delivery. |
| The setup’s optional `meals` lists buyers. Each has `actor`, `account`, `shop`, `good`, `seller`, `price`, `firstTick` and `everyTicks`. | At each due tick a buyer attempts to buy and eat one unit. A successful sale transfers money to the shelf owner and removes one unit. A miss records an empty shelf, insufficient funds, unavailable seller payment capacity or absence. Each buyer can have one schedule. |
| `setWorkRoad` takes `route`, `open` and the last known `revision`. The C# method is `EngineSession.SetWorkRoad`. | A route starts open at revision zero. Closing it blocks dispatch and holds outbound cargo with its worker and remaining travel time. Reopening resumes that load. An exact retry returns `applied: false` and a stale conflicting request fails. The empty return trip can continue. |

On a due tick the engine settles delivered freight, attempts each due purchase in actor-ID order, and schedules replenishment. A purchase can fund an outstanding wage. The shop sees one consigned stock balance per good and its owning employer receives sales proceeds. Optional memory records the buyer’s personal experience, including an unsuccessful attempt. A worker away from the shop cannot see its stock. Buyers outside the work roster are assumed to be present for their scheduled shop visit. The host supplies a separate observation for other actual witnesses.

In `workdayStatus`, `meals` gives each buyer’s next tick, cumulative eaten/missed counts and latest outcome. `roads` lists changed routes and their current revisions. A named route with a manually paused worker retains that pause across a road reopening. Workday v2 supports one purchased input type per route, up to 128 workers, 128 routes and 128 buyers. Prices, initial shops, routes and mealtimes are host data. Independent suppliers, dynamically discovered paths, household travel and physiological consequences of missed meals remain future work. Old workdays can still run with the original definitions.

## Verification for engine maintainers

From a checkout with the Release CLI built, run `python tests/check_workday.py`. To verify a copied starter and the previous ledger format independently, run `python tests/check_workday.py --starter NEW.zip --previous-starter RAG-DOMAINS-v1.zip`. `python tests/check_starter.py NEW.zip` also executes the published JSON example.

| Fixture | Continuous run vs. reload at tick 5 | Interrupted branch |
| --- | --- | --- |
| Farm market | Identical tick-17 file SHA-256 `01ccd26fedf5b2d26f02032b869d57483246a90bc1509e8cb50192302f8e9868` | Tick 17: four carrots on Jules, zero on shelf, zero wage. Tick 22 after resume: four on shelf, five cents earned. |
| Orbital station | Identical tick-17 file SHA-256 `4c1d82559823b015e890de4701f9d4fbab9f2aa568b50620ee205b75ff5eda6c` | Same outcome for drone-42, four water cells and five credits. |

The tests also exercise an unstaffed route, insufficient funds during travel, retrying payment, consumption and replenishment, duplicate requests, disabled-module reload, a malformed saved trip, and reopening a previous-version ledger byte for byte. These fixtures use the public host process and synthetic settings. They do not measure game frame times or establish whole-city throughput. [Engine task and delivery record](https://github.com/KennyG1990/society-sim/issues/2)
