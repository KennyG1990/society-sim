# Use Society Sim in your game

For interrupted host travel see [confirmed intermediate stops](habitat.md#confirm-a-stop-between-endpoints).
For permanent host-confirmed loss see [ending a timeline](terminal-actors.md).
An adapter can report [external listeners](help-seeking.md#reach-an-external-listener) and [external offers](agreements.md#offers-from-an-external-controller) separately. Embedded hosts must call `DisconnectAdapter()` whenever a controller disconnects or changes. The packaged pipe server does this on detach.

Optional capabilities share the same session and checkpoint. Read the module catalog before declaring providers.

| Module | Guide | Core operations |
| --- | --- | --- |
| chronicle | [Causal chronicle and epistemic POV explain API](chronicle.md) | recordChronicle, explainChronicle, chronicleStatus |
| social | [Reports, automatic conversation, rivalry, deception and contests](social.md) | recordSocial, socialStatus, socialVeracity, socialTellable, announceSocial, learnAnnouncements, recordContest, contestStatus |
| social | [How relations change with time](relations.md) | setRelationRules, recordTogether, recordSocial with bond |
| social | [Who gives way to whom](standoffs.md) | setStandoffRules, weighStandoff, recordStandoff, standoffStatus |
| coalitions | [Informal coalitions, boycotts, strikes and social norms](coalitions.md) | formCoalition, pledgeCoalition, declareAction, defineNorm, reportNormBreach, coalitionStatus |
| affect | [Daily-life mood, grief, warnings and loss spread](affect.md) | recordAffect, supportAffect, affectStatus, setMoodPolicy, defineMoodCause, recordMoodCause, advanceMood |
| skills | [Skill mastery, apprenticeships and DAG crew projects](skills-crews.md) | recordSkillGain, skillStatus, setSkillRustPolicy, setSkillTalent, setStartingSkill, startApprenticeship, completeApprenticeshipShift, manageApprenticeship, apprenticeshipStatus, createCrewProject, assignCrewMember, commitCrewPool, completeCrewStage, manageCrewProject, crewProjectStatus |
| network | [Multi-settlement routes, caravans and delayed rumors](network.md) | defineSettlement, defineRoute, setSettlementRelation, dispatchCaravan, reportCaravanEvent, arriveCaravan, sendDelayedMessage, deliverDelayedMessages, networkStatus, settlementSignals |
| command | [Hierarchical command chains, standing directives and delegated authority](command.md) | defineCommandGroup, manageCommandGroup, setCommandDelegation, setStandingDirective, issueCommandOrder, deliverCommandOrders, respondCommandOrder, reportCommandLink, evaluateCommand, commandStatus |
| regions | [Spatial regions, contested control and territorial influence](regions.md) | defineRegion, defineRegionEdge, updateRegionEdge, setRegionPolicy, bindRegionSite, reportRegionPresence, advanceRegions, evaluateRegionAccess, regionRoute, regionStatus |
| sensors | [Affiliation-scoped epistemic visibility and sensor contact tracks](sensors.md) | setSensorPolicy, reportSensorDetection, reportAreaSweep, shareSensorTrack, advanceSensors, querySensorContacts, evaluateSensorVisibility, sensorStatus |
| supply | [Graph supply lines, throughput bottlenecks, regimes and upkeep attrition](supply.md) | defineSupplyNode, defineSupplyEdge, updateSupplyEdge, registerSupplyConsumer, setSupplyRegime, replenishSupplyBuffer, advanceSupply, querySupplyFlow, supplyStatus |
| queues | [Concurrent facility queues and prerequisite capability trees](queues.md) | defineCapability, setCapabilityGrant, defineFacility, setFacilityRate, defineQueueRecipe, enqueueFacilityItem, manageQueueItem, advanceQueues, evaluateCapabilities, queueStatus |
| diplomacy | [Encounters, posture rules, and multi-party diplomacy](diplomacy.md) | defineDiplomaticTreaty, reportTreatyBreach, definePostureRule, recordEncounter, setCohesionState, advanceDiplomacy, evaluatePosture, evaluateDiplomacyAccess, diplomacyStatus |
| commerce | [Ownership, firms, leases and settlement](commerce.md) | trade, tradeStatus, [previewSettlement](commerce.md#settling-overdue-debts), [planWorkshop](workshops.md), [planBusiness](business.md) |
| markets | [Dynamic prices, civic taxation and covert markets](markets.md) | configureMarket, recordMarketSignal, setTaxPolicy, marketTrade, seizeCovert, marketStatus |
| commerce | [Automatic sourcing and freight hiring](procurement.md) | trade with procure, freightBid, source, supplierFailed, carrierFailed, withdrawBid or stopProcurement |
| deliberation | [Longer plans, measurements and decision packets](deliberation.md) | setAmbition, suggestAction, measure, studyStatus, [prepareDecision, resolveDecision](decision-packet.md) |
| commerce | [Combinations of owned materials](processes.md) | planProcess, trade, tradeStatus |
| institutions | [Voting rules, paid service and succession](institutions.md) | govern, institutionStatus |
| cooperation | [Autonomous mutual aid](cooperation.md) | setCooperation, cooperationStatus |
| behavior | [What people remember of their actions](runtime-behavior.md#what-people-remember-of-their-actions) | setActionMemory |
| behavior | [Is it still gone?](autonomy-rules.md#is-it-still-gone) | autonomyStatus |
| behavior | [Competing commitments and directions](commitments.md) | setCommitment, reportDirection, autonomyStatus |
| behavior | [Asking for help](help-seeking.md) | setHelpPolicy, helpIntent, respondHelp |
| behavior | [Partial work](progress.md) | interruptActivity, continueActivity |
| behavior | [Changing environments](habitat.md) | reviseHabitat, knownSite, reportHazard, hazardStatus, setDiscretionaryPolicy, discretionaryStatus |
| behavior | [How people choose](judgment.md) | `judgment` in the manifest |
| behavior | [Creatures that find out what's good for them](finding-out.md) | `learns` in enrollActor, `looks` in defineResource, setInclination |
| behavior | [Choose a place](place-choices.md) | defineRubric, setCharacter, reportHome, characterStatus, choosePlace, knownRelations |
| behavior | [Plan several places together](place-plans.md) | planPlaces |
| behavior | [What a group works toward](group-goals.md) | defineLadder, planCapabilities |
| behavior | [What a group lacks](group-plans.md) | setGroupPlan, offerProject, reportProject, groupPlanStatus |
| behavior | [Personal route learning](route-learning.md) | setRouteLearning, routeStatus, elapsed on travel receipts |
| behavior | [Multi-stage orders](procedures.md) | defineProcedure, openOrder, reportFacility, orderStatus, transferOrder, returnOrder, orderFact, cancelOperation, postShortageOrder, claimShortageOrder, releaseShortageOrder, cancelShortageOrder, shortageStatus, work on execution receipts |
| behavior | [Stationary custody](stationary-custody.md) | depositOrder, reportPickup, collect on execution receipts |
| behavior | [Negotiated commitments](agreements.md) | submitOffer, considerOffer, authorizeOffer, withdrawOffer, offerStatus, checkCommitmentConflict |
| behavior | [Sustained activities](sustained-activities.md) | defineSustainedActivity, reportSustainedActivity, sustainedActivityStatus |
| behavior | [Step control, causal attribution & rejection disposition](step-control-and-sponsorship.md) | cancelStep, Habitat.AttributeCauses, HostResult/ExecutionReply disposition |
| behavior | [Host throughput, batching & safe responses](host-throughput-and-batching.md) | applyHostFrame, autonomyStatuses, behaviorStatuses, tryRespondAutonomy, tryRespondExecution, ClampNeedUnderflow |
| behavior | [Persistent-world resilience](persistent-world-resilience.md) | CompactionPolicy.RetainSustainedEvents, preemptExecution, Supply regen rules, setTargetReplenishment |
| retrieval | [Spoken preferences](preferences.md) | learn, prepareReply, resolveReply, confirmReply |
| retrieval | [Temporary context](turn-context.md) | turnContextStatus, replaceTurnContext |

Pick the behavior your game wants. A game that enables memory supplies character IDs and identifies witnesses. A park that only sells tickets can work entirely with account IDs and integer balances. Neither creates a map, a population, food, physics or a clock that advances itself.

The [RAG domain spec sheet](rag-domains.md) defines the catalog, manifest selection, linked records, multi-identifier comparisons and the `teach` operation.

The optional `workday` module adds host-defined production, movement of cargo, inventory and wages. See [public operations, JSON requests and the two settings](portable-workday.md).

The optional `identity` module binds persistent host keys to individual actors and tracks host-attested lifecycle transitions, households, care shifts (`householdVersion: 1`), cross-address guardianship, care handoff, and reconciled demographic flows (`opening + births + arrivals - deaths - departures == closing`). Use `bindActor`, `resolveActor`, `recordLifecycle`, `lifecycleStatus`, `recordHousehold` and `householdStatus`. [Actor identity contract](actor-identity.md) · [Town convergence](town-convergence.md)

The `behavior` module offers [one host-directed turn](runtime-behavior.md) or [scheduled autonomy](autonomy.md). The latter is explicit per world and adds six operations. Check `autonomyVersion` on the module descriptor before use. For external stock synchronization (`reconcileTarget`, `targetReconciliationVersion: 1`), audited external need adjustments (`reportNeedDelta`, `needDeltaVersion: 1`), direct host need gauge synchronization (`reconcileNeedLevel`, `needReconciliationVersion: 1`), and runtime longevity features (`runtimeLongevityVersion: 1`), see [runtime behavior](runtime-behavior.md#rules-and-ownership) and [runtime longevity](runtime-longevity.md); for host-attested transient hazards and shelter-seeking (`reportHazard`, `hazardStatus`, `transientHazardsVersion: 1`), see [autonomy rules](autonomy-rules.md#transient-hazards-and-shelter-seeking-transienthazardsversion-1); for scaled habitat limits (`2,048` sites) and opt-in `br2` habitat folding (`retainHabitatChanges`, `habitatCompactionVersion: 2`), see [habitat revisions](habitat.md).

With `handoffVersion: 1`, [mixed execution](handoff.md) adds `executionStatus`, `setExecutor` and `respondExecution`. Mixed worlds require a live session ID to advance. A reopened checkpoint keeps its step identities and issues a fresh session ID. For opt-in `stepAttributionVersion: 1` (`AttributeCauses`), structured `rejectionDispositionVersion: 1`, pre-due `stepCancellationVersion: 1` (`cancelStep`), and non-blocking `caravanSponsorshipVersion: 1` (`SponsorId`), see [step control and sponsorship](step-control-and-sponsorship.md). For atomic host-frame batching (`applyHostFrame`, `hostFrameBatch: 1`), batch status queries (`autonomyStatuses`, `behaviorStatuses`, `batchStatusVersion: 1`), non-throwing `tryRespondAutonomy`/`tryRespondExecution` with `ClampNeedUnderflow` (`safeResponseVersion: 1`), and reactive `actorMoved` placement deltas, see [host throughput and batching](host-throughput-and-batching.md). For persistent-world exploration resilience, `sustainedEventCompactionVersion: 1` (`CompactionPolicy.RetainSustainedEvents`), atomic `executionPreemptionVersion: 1` (`preemptExecution`), and `targetReplenishmentVersion: 1` (`Supply` regen fields / `setTargetReplenishment`), see [persistent-world resilience](persistent-world-resilience.md).

## Five-minute start

From an **extracted starter ZIP**, install the .NET 10 runtime and run in the extracted directory:

```sh
dotnet SocietySim.Cli.dll modules
dotnet SocietySim.Cli.dll check-config memory.json
python client.py
```

Python 3 is only used for the sample game adapter. May sees the lanterns light up. After the sample restarts the simulation, May recalls the event and Jo returns an empty list. The client uses a temporary save.

To build the ZIP from a **source checkout**, use the .NET 10 SDK:

```sh
python tools/build_starter.py society-sim-starter.zip
```

For development in the checkout, use `dotnet run --project src/SocietySim.Cli --` in place of `dotnet SocietySim.Cli.dll`. Example manifests live in `examples/modules/`.

## Select the modules

```json
{"version":1,"world":"my-game/campaign-42/branch-a","provides":["actorIds","witnesses"],"enable":["memory"]}
```

The adapter chooses the stable world ID, declares what its game can actually supply, and selects the modules. `modules` lists prerequisites, ownership and operations. `check-config` checks them before creating a save and returns every missing provider, unknown module or conflicting owner. A declared provider is a promise by the adapter. Connection does not inspect the running game.

| Module | Required inputs | Society Sim owns |
| --- | --- | --- |
| `identity` | Stable actor IDs | Persistent bindings from host keys to individuals, their kinds, roles, affiliations and capabilities |
| `chronicle` | None (optional `identity`, `memory`, `social`) | Causal event DAG, `br2` evidence pinning, and strict `world` vs. `actor` POV explanations |
| `memory` | Stable actor IDs and the witnesses to each observation | Personal recall by witness |
| `retrieval` | Enabled memory, optional host-authored knowledge | Actor-scoped search, disclosures and budgeted prompts. See the [character-context API](character-context.md). |
| `witnessReports` | Enabled memory and host-supplied report intentions | Incident reports derived from each consenting reporter’s recorded observation |
| `economy` | Account IDs, currencies and initial balances in minor units | Account balances and accepted transfers |
| `behavior` | Enabled identity and host-supplied opportunities and action outcomes | Runtime definitions, individual need levels, target stock, reservations and [action decisions](runtime-behavior.md) |
| `workday` | Enabled economy, actor IDs, place IDs and good IDs. Supply a workday definition before advancing. | Work schedules, route progress, cargo, shop stock and scheduled meal outcomes |
| `law` | Reports and dated local rule definitions | Matching a reported kind to the applicable rules |
| `police` | Reports, identifiable units, confirmed arrivals and outcomes | Police assignments, waiting calls and unit availability |
| `fire` | The same four inputs, supplied by the game for fire response | Fire assignments, waiting calls and unit availability |
| `social` | Enabled identity and contact evidence for externally positioned participants | Attributed reports, current beliefs, directed relationships and group membership |
| `affect` | Enabled `identity` (optional `behavior`, `memory`, `social`, `lifecycle`) | Event-grounded stress, grief, resentment, host-configured daily mood, additive reasons, warning stages, relation-weighted loss spread, scoring bias, and audience-scoped [affect](affect.md) context |
| `skills` | Enabled `identity` (optional `workday`, `behavior`, `commerce`, `economy`) | Verified-work [skill mastery and rust, multi-shift apprenticeships, and crew projects](skills-crews.md) with pooled material escrow |
| `network` | Enabled `identity` (optional `commerce`, `economy`, `social`, `chronicle`, `markets`, `workday`, `behavior`) | [Settlement topology, treaties/embargoes, conserved caravan cargo/coin escrow, and delayed courier rumors](network.md) |
| `command` | Enabled `identity` (optional `behavior`, `affect`, `network`) | [Hierarchical command chains, standing directives, delegated authority, link-aware orders, and succession](command.md) |
| `regions` | Enabled `identity` (optional `behavior`) | [Spatial regions, inter-region blockades, affiliation presence/influence hysteresis, zone gating, and planner wakeups](regions.md) |
| `sensors` | Enabled `identity` (optional `regions`, `behavior`, `deliberation`, `memory`, `retrieval`) | [Affiliation-scoped epistemic visibility, deterministic contact decay, clean-sweep disproof, and zero-leak POV isolation](sensors.md) |
| `supply` | Enabled `identity` (optional `behavior`) | [Multi-commodity directed supply graphs, two-pass flow allocation, seasonal/global regimes, upkeep attrition, and planner wakeups](supply.md) |
| `queues` | Enabled `identity` (optional `behavior`) | [Concurrent facility queues, acyclic prerequisite capability DAGs, conserved escrow accounting, and variable rate scaling](queues.md) |
| `diplomacy` | Enabled `identity` (optional `behavior`, `command`, `sensors`, `supply`, `regions`) | [Host-attested encounter accounting, cohesion projection, disengagement posture rules, and multi-party treaty evaluation](diplomacy.md) |
| `coalitions` | Enabled `social` (`identity`) | Informal coalitions, boycotts, labor strikes, voting-bloc endorsements, and evidence-grounded norm penalties/ostracism |
| `commerce` | No provider for barter. Enable economy for monetary transactions. | Lots, custody, opt-in shortage quotes, commitments, escrow settlement and funded agreements |
| `markets` | Enabled `economy`, `commerce` and `institutions` | Bounded price discovery, mandate taxation/prohibitions, and covert trading with due-process seizure |
| `deliberation` | Enabled identity and behavior | Actor goals, bounded planning and measurement records |
| `institutions` | Enabled identity, social and economy | Mandates, staffed services, treasury authority, archives and [paid instruction](institutions.md#paid-instruction) with `instructionVersion` 1 |
| `cooperation` | Enabled institutions and behavior with all their dependencies | Voluntary local elections and sharing of explicitly transferable levels |

A game can enable none, one, or several. Police and fire draw from a shared unit registry. A single unit ID cannot be booked into both services. Each service has its own FIFO waiting queue. Assignment uses the first available unit by ordinal ID. The host can simulate movement at any level of detail; an assigned unit stays en route until its arrival is confirmed.

A valid setup returns a `providers` map. For `incidentReports`, choose the host (send `report`) or enable `witnessReports` (send `reportFromMemory`). Law, police and fire can consume either source. Declaring both owners fails preflight. The witness route copies the recorded data only when the host supplies that actor’s report intention. The store keeps the observation private until then.

## Change the selection while playing

The CLI's `modules` response lists each module's inputs and operations. Its top-level `sessionOperations` lists `configure`, `sessionStats`, `limitStatus`, `beginDeltaFeed`, `pollDeltas`, `endDeltaFeed`, `deltaFeedStatus`, `forkSession`, `forkCall`, `forkStatus`, `closeFork`, `inspectActor`, `applyHostFrame`, `save`, `beginSave`, `saveStatus` and `exportCheckpoint`. Call `sessionStats` without data to read the current world, enabled modules and entity counts, and `limitStatus` to read [how full each limit is](limits.md). See [host ergonomics](host-ergonomics.md) for opt-in delta streaming, counterfactual forks and epistemic inspection. Checkpoint writes require a slot path, a save status lookup requires a ticket, and `exportCheckpoint` writes a lockless atomic snapshot to a specified destination path (`locklessCheckpointExport: 1`; see [runtime longevity](runtime-longevity.md)). The [operator console](operator-console.md) hosts the same session behind a local named pipe.

For a game with zero NPCs, this is a complete opening manifest:

```json
{"version":1,"world":"station/slot-a","provides":[],"enable":[]}
```

Once connected with that manifest and a checkpoint path, send these requests on the same connection. They enable an economy, pay a supplier, then disable the economy and save.

```jsonl
{"id":1,"op":"configure","data":{"version":1,"world":"station/slot-a","provides":["accountIds","openingBalances"],"enable":["economy"]}}
{"id":2,"op":"openAccount","data":{"account":"station","currency":"credit","amount":100}}
{"id":3,"op":"openAccount","data":{"account":"supplier","currency":"credit","amount":0}}
{"id":4,"op":"transfer","data":{"eventId":"shipment-1","from":"station","to":"supplier","amount":25}}
{"id":5,"op":"configure","data":{"version":1,"world":"station/slot-a","provides":[],"enable":[]}}
{"id":6,"op":"save"}
```

Reconnect to the saved slot with the opening manifest, send request 1 again, then call `balance` with `{"accountId":"supplier"}`. The supplier has 25 credits and the station has 75. Neither operation needs an actor.

`configure` takes the complete desired selection for the same world. A rejected selection leaves the working session intact. For example, enabling `memory` without providers for `actorIds` and `witnesses` reports both omissions. With those providers declared, memory can start with zero registered actors. Reading a balance or an identity never enables another module. Active workdays progress when the host calls `advanceWorkday`. A disabled workday keeps its last simulated tick and cargo.

A mod maps its native data into the supported operations. The strings in an actor's kind, roles and affiliations belong to the mod. Extra fields in a `bindActor` payload are rejected. Mechanics attached to those fields need a rule in the host or engine. [Actor mapping and capability limits](actor-identity.md)

## Call the API

A .NET 10 game can reference `src/SocietySim/SocietySim.csproj` directly:

```csharp
using SocietySim.Hosting;

using var game = EngineSession.Connect(
    new HostManifest(1, "my-game/slot-a", ["actorIds", "witnesses"], ["memory"]),
    "slot-a.sim");
game.RegisterActor("may");
game.Observe(new Observation("gate-opened-7", 12, "I saw the gate open.", ["may"]));
var memories = game.Recall("may");
game.Save();
```

Other hosts can launch `dotnet SocietySim.Cli.dll connect memory.json slot-a.sim` once and use UTF-8 JSON lines. The process first emits a readiness object. Then each request receives one reply with its connection-local `id`, `ok`, and a `result` or `error`. If a command takes `data`, an unknown field in it, a missing one that the command needs, or null where a row of a list belongs is an error, and nothing changes. If a value is of the wrong kind, the error names the field and what it needs, for example `'leanings' has to be an object.` For null as a row of a list of texts or objects it's `A row is empty.` Unknown fields next to `data` are ignored, and so is `data` for a command that takes none. Closing standard input ends the process. A game loop should exchange these messages asynchronously. The following lines can also be entered by hand:

```jsonl
{"id":1,"op":"registerActor","data":{"actorId":"may"}}
{"id":2,"op":"observe","data":{"eventId":"gate-opened-7","tick":12,"text":"I saw the gate open.","witnesses":["may"]}}
{"id":3,"op":"recall","data":{"actorId":"may","limit":8}}
{"id":4,"op":"save"}
```

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `registerActor`, `recall`, `recallSummaries` | `actorId`; optional `limit`, `subject`, `kind`, plus `orderBy` (`"recent"` or `"weight"`) on `recall`, and `asOfTick` on both | Bind a character, return up to `limit` (max 256) matching observations (chronological recent slice or weighted highest-first), or read folded routine summaries whose `lastTick <= asOfTick` (`memoryRetentionVersion: 2`). |
| `observe`, `setMemoryPolicy` | `observe`: `eventId, tick, text, witnesses[]`, optional `site, kind, subject, weight`. `setMemoryPolicy`: `revision`, optional `retainWeighty, fadePerWindow, fadeWindowTicks, lifetimeFloorWeight, maxRoutineSummaries, deriveFromAffect` | Record only what listed characters observed (with optional `0..1000` weight), or opt into closed-form age fade, weighty retention in `br2` saves, folded routine summaries and weight from moods. The [ranges and rules](checkpoint-encoding.md#epoch-compaction-rules-br2) are in the guide to checkpoints. |
| `reportFromMemory` | `reportId, actorId, eventId` | File a report from this actor’s observation. Requires a recorded site and kind. Carries over the event tick, subject if known, and witness event ID. |
| `openAccount`, `balance` | Opening uses `account, currency, amount`. Balance uses `accountId`. | Establish the initial integer balance once, or read the current amount. |
| `transfer` | `eventId, from, to, amount` | Transfer a positive amount within one currency, when funds exist. A failed debit leaves both balances intact. |
| `report` | `reportId, source, site, kind, tick`; optional `subject` | File a report from a named source. A private memory alone never files one. Omit an unknown subject. |
| `defineRule`, `reviewReport` | Rule uses `ruleId, kind, description, fromTick`; optional exclusive `untilTick`. Review uses `reportId`. | Return the recorded report and currently registered rules whose kind and effective dates match it. A match alone issues no conviction or penalty. |
| `registerUnit` | `service, unitId` | Supply one available unit to `police` or `fire`. |
| `requestResponse`, `dispatchStatus` | `service, reportId` | Request service on an actual report or look up the existing call. |
| `arrive`, `resolve` | Both use `service, reportId, unitId`. Arrival requires `site`; resolution requires `outcome`. | Confirm arrival at the reported site and then the host-observed outcome. Resolution releases the unit for the next waiting call. |
| `configure`, `save` | Configure accepts a complete manifest for the same world. Save takes no data. | Apply a validated module selection, or durably checkpoint current world data. |

Requests that change memory or money use durable event IDs. Repeating a successful event with the same content has no second effect. Reusing its ID for different content fails. Dispatch receipts use the service, report and unit. Use the same domain IDs on retry. Request IDs alone provide only reply correlation. Persist before acknowledging an outcome outside the simulation when the game needs crash recovery.

## Save, disable and resume

Some commitments require active providers. Settle funded orders and agreements before parking commerce. Keep economy enabled when loading monetary trade history. Keep institutions and its dependencies enabled with institutional records. To retire participants, first settle their work, custody and orders.

The stored checkpoint payload limit is 128 MiB. The [optional br1 encoding](checkpoint-encoding.md) can fit longer histories within that bound and limits decoded data to 256 MiB. Retain the previous matched pair. Social and transaction journals grow with accepted events. Benchmark dense histories and frame times in your adapter separately.

The `workday` catalog entry advertises `workdayVersion: 2`. Optional recipe inputs, recurring household purchases and alternate carriers share the ordinary workday schedule, ledger and checkpoint. `setWorkRoad` changes outbound access for a named route. Read `workdayStatus` for per-buyer outcomes, cargo and current road revisions. [Operation, ordering and restore rules](portable-workday.md#household-demand-and-paid-inputs)

Pass a dedicated checkpoint path for persistence. A single owner thread drives an in-process session. The sidecar serializes requests and takes an exclusive lease on the slot. Save writes a checksummed temporary file, flushes it, and replaces the slot. An empty `enable` list disables all operations except configuration and saving. Disabling a module preserves earlier data and commitments. Re-enable it in the same world to resume. Supply the intended manifest on each reconnect. The host pairs its own save, world/branch ID and matching simulation checkpoint for rewinds or save-as.

The current checkpoint has a 128 MiB payload limit and replays saved receipts into memory when the owning module opens. It is a local, single-writer API: while a session has a save open, the file `<save>.lock` next to it keeps every other session out. Opening the save a second time fails with an `IOException`. The file goes when the session is closed. On Windows that's also so when the program just ends; elsewhere it's left behind then. A file left behind keeps nobody out, and goes with the next session. Don't delete it yourself while a session has the save open. Production-scale retention, incremental saves, network authentication and multiplayer authority are separate engineering gates.

### Checkpoint while the game continues

Call `beginSave` with no data to capture a generation. It returns an opaque `ticket`. On the same session, call `saveStatus` with that ticket. A `writing` status means the capture is still being serialized or written. A `durable` status supplies `payloadSha256` after the flush and atomic replacement. A `failed` status supplies an error. The previous slot remains available after a failed replacement. The C# equivalents are `BeginSave()` and `SaveStatus(ticket)`.

The owner thread copies the current indexes and journal references at capture time. Further observations, payments, and changes in enabled modules affect the live world. A worker streams the frozen snapshot into a temporary file beside the save and enforces the 128 MiB payload limit while writing. If the program ends in the middle of it, that file is left behind, and goes when the save is opened again. It's called `<save>.<32 hex digits>.tmp`, and the digits are always the same for a save. If something else has that name or the file can't be deleted, it stays, and the engine writes to a file with other digits instead. Only one capture can be in flight per slot. During it, another `beginSave` or a blocking `save` returns an error. After completion, the next accepted background save supersedes the previous ticket; a successful blocking save also expires it. Tickets are session-local. Orderly shutdown drains an in-flight writer. Poll for its durable receipt before publishing a paired game save.

To restore an exact generation, use `connect MANIFEST CHECKPOINT EXPECTED_PAYLOAD_SHA256`, `EngineSession.OpenVerified(manifest, path, hash)`, `EngineSession.OpenFromBytes(manifest, bytes, hash)`, `EngineSession.OpenFromStream(manifest, stream, hash)`, or `GameConnection(manifest, checkpoint, expected_sha256=hash)`. To snapshot without `.lock` contention, call `exportCheckpoint` / `EngineSession.ExportCheckpoint(...)` / `ExportCheckpointBytes(...)`. The engine checks the checksum of the actual payload, the expected hash and the world identity before admitting commands. A missing or mismatched generation fails startup. If something is wrong with the content of a save, opening it in C# ends in `InvalidDataException`, with the reason in its message or in the exception inside. The same goes for a save that needs a module you've left out. What's wrong with the manifest itself is an `ArgumentException`. If the save is fine, but a module can't be switched on for it yet, that's an `ArgumentException` or an `InvalidOperationException`: the clock of `behavior` would be behind, somebody in the workday roster isn't bound or lacks a capability, or cards are in the way of `sensors`. Damage can look just like that, for example a tick that's far too large. The hash identifies simulation content; identical snapshots can legitimately share it. The adapter owns any host-side integrity or save-generation ID.

For rewind support, capture the host's immutable state and start the simulation checkpoint at the same gameplay boundary. Retain both under a fresh generation and publish the host's slot pointer only when both files are durable. Preserve the prior pair until that update succeeds. Start a new save only after archiving the current generation, or the live slot may be replaced. In the extracted starter, `python paired_save.py` exercises two such generations in temporary storage with synthetic host state.

## Dialogue operations

`readAccount` performs an indexed lookup for a named speaker, listener, tick and source. `prepareReply` accepts `presentation="sourced"` for multiple attributed clauses. Submit the source selection to `resolveReply`; submit any requested review to `confirmReply`. Pass `followUpTo` on the next query for the same audience. The [sourced dialogue contract](sourced-dialogue.md) documents fields, receipt statuses, budgets, failure handling, and examples for both host interfaces.

## Which game owns the outcome?

For an open-world game, the host can own people, vehicles and movement while Society Sim owns memory and dispatch. Reporting an incident, confirming arrival and recording a witnessed event are separate calls. For a park game, the host chooses what ticket was sold. Society Sim can own the money transfer. For a city-building game, the legacy `.town` `world`/`GameWorld` runtime remains compatible while all town systems (`households`, care shifts, utilities, public facilities, market zoning, multi-site firms, workday/commerce, institutions, social, deliberation) compose cleanly on `EngineSession` ([Town convergence](town-convergence.md)). Use one owner per balance, unit or inventory.

## Capability negotiation and provider substitution (`providerNegotiationVersion: 1`)

1. **Declarative capability requirements (`requiresCapabilities`):** Instead of inspecting dozens of individual `*Version` flags on `modules`, a `HostManifest` may declare `"requiresCapabilities": {"autonomy": 2, "deception": 1, "workdayCommerceBridge": 1, "epochCompaction": 1}`. `check-config` and `configure` reject unknown capabilities (`unsupportedCapability`), disabled owning modules (`missingCapabilityModule`), and stale runtime versions (`incompatibleCapabilityVersion`). Note the CLI `modules` output also returns a top-level `capabilities` index.
2. **Provider substitution (`providerBindings`):** Hosts can bind canonical portable roles (`incidentReports`, `travel`, `shifts`, `stock`, `dispatch`) explicitly to `"host"` or to an enabled owning module via `[{"capability": "shifts", "provider": "host", "dependsOn": [...]}]`. Claiming `"host"` while the competing engine module (`workday`, `commerce`, `witnessReports`, `police`, `fire`) is enabled fails with `ownershipConflict`; claiming `"host"` for `"travel"` is permitted alongside `behavior` so hosts own pathfinding while `behavior` owns drives/decisions.
3. **Preflight cycle detection (`providerCycle`):** Both `check-config` and `configure` build a directed graph over module requirements, ownership, and `providerBindings.dependsOn` edges and run deterministic cycle detection before admitting any mutation. See `tests/check_provider_negotiation.py`.
