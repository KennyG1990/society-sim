# Save a larger world

Leave checkpointEncoding absent for the original Host/1 JSON format. With a current starter, `modules` advertises `br1` and `br2` in `checkpointEncodings`. `br1` stores a lossless Brotli stream without pruning; `br2` adds epoch compaction while keeping `128 MiB` compressed and `256 MiB` decoded ceilings enforced.

## Migrate a copy

1. Stop the old writer. Retain the old starter, manifest, game save, engine slot and matching payload digest together. Work on a new copy of that pair.
2. Add `"checkpointEncoding":"br1"` (lossless full replay) or `"checkpointEncoding":"br2"` with optional `"compaction":{"retainObservations":64,"retainTransfers":64,"retainUses":64}` to a copy of the manifest. In C# use `manifest with { CheckpointEncoding="br2", Compaction=new(64, 64, 64) }`. Run `check-config`. Unknown encodings or negative/out-of-range compaction counts are rejected. Keep these fields on every `configure` call for this session.
3. Open the copy with the previous receipt using `OpenVerified` or the expected SHA-256 argument to `connect`. A `br1` session opens `Host/1` or `br1`; a `br2` session opens `Host/1`, `br1` or `br2` and migrates on its next save.
4. Call `beginSave`, then poll `saveStatus` with its ticket until `durable`. Record the new `payloadSha256` with the matching game generation. Do not publish a failed or pending generation. If an interrupted `br2` save terminates before replacing the slot, the prior `Host/1`/`br1`/`br2` slot remains intact on disk and reopens cleanly with its original digest.
5. Reopen the converted pair with the new manifest and digest. Compare actor state, stock and outstanding actions. For rollback, switch to the original matched pair. A default reader refuses `br1` and `br2`; a `br1` reader refuses `br2`.

## When a save doesn't open

The message says what is wrong. The file is never changed by a failed attempt.

| Message | What it means | What to do |
| --- | --- | --- |
| `This save needs a newer engine (unknown field: …).` | The file is intact and has a field that this engine doesn't know. It can read all the others, but it hasn't checked them against its rules. | Keep the save. Open it with the engine that wrote it or a newer one. |
| `This checkpoint requires checkpointEncoding br1.` (or `br2`) | The manifest asks for a simpler format than the save has. | Set `checkpointEncoding` as in the manifest that wrote it. |
| `Unknown host checkpoint format.` | This isn't an engine save, or it's in a format that this engine doesn't know. | Check that it's the right file, or try a newer engine. |
| `Invalid checkpoint length.`, `Checkpoint checksum mismatch.` | The file is cut off or damaged. | Restore a copy. |
| `Checkpoint does not match the expected game-save generation.` | The file is intact, but it isn't the one that belongs to this game save. | Open the matching pair. |
| `Invalid checkpoint content or encoding.` | The checksum is right, but this engine can't read the content. That can also be a good save from a newer engine that left out or changed a field. | Keep the save. If it may come from a newer engine, try that one first. Otherwise restore a copy and report it. |

A message about a file or path that is missing, in use or not accessible says nothing about the save. Close the session that has the save open, or check the path. Don't restore a copy over it.

Any other message about the save can mean one of three things, so check them in this order:

1. **The manifest doesn't fit the save.** It names another world, or a module that the save needs is off. Use the manifest that wrote the save.
2. **The save comes from a newer engine with other rules.** Some features change what the engine accepts without adding a field. Try the newer engine.
3. **The content breaks a rule of the engine.** Restore a copy and report it.

`connect` prints the message and ends with exit code 2 in all these cases, too.

## Epoch compaction rules (`br2`)

`br2` (`SocietySim.Host/E\n`) folds closed routine history into verified anchors while preserving recovery, idempotency, and authority:

- **Personal memory:** Keeps at least `retainObservations` most recent memories per witness PLUS every observation cited by civic `witnessReports` (`WitnessEventId`) and all durable `KnowledgeCard`s. Folded observation IDs retain 32-hex canonical SHA-256 fingerprints: identical replay returns `applied: false`, while conflicting payloads throw. Outcomes of actions (`behavior/<intentId>`) that the engine recorded itself leave only the count behind, because the engine never repeats them. The count (`foldedObservations`) stops at 2,147,483,647. That needs `memoryFoldingVersion: 2` on `memory`. The save lists the ones it still holds in `ownOutcomes`. Entries from older saves keep their fingerprint. After folding and reopening, such an outcome can't be cited as evidence any more, and an `observe` with exactly its ID counts as new. Outcomes that are already cited are never folded. Engines without this feature refuse a save that has `ownOutcomes` or fewer fingerprints than `foldedCount`. Routine action outcomes take up the `retainObservations` places too. A host can leave them out with [`setActionMemory`](runtime-behavior.md#what-people-remember-of-their-actions).
  - **Weighted retention and folded summaries (opt-in, `memoryRetentionVersion: 2`):** `observe` accepts an optional `weight` (`0..1000`, part of the fingerprint only when set), even before a policy is active. `setMemoryPolicy` switches the rest on. Its `revision` is always the previous one + 1, starting at `1`.

    | Field | Range, default | What it does |
    | --- | --- | --- |
    | `retainWeighty` | `0..256`, `0` | How many of the heaviest remaining observations each witness keeps in a `br2` save, on top of cited ones and the newest `retainObservations`. Only those with a weight above `0` count. |
    | `fadePerWindow` | `0..1000`, `0` | How much weight is lost for each full window of age. With `0`, nothing fades. |
    | `fadeWindowTicks` | `0..1000000`, `0` | How long a window is. It has to be above `0` if `fadePerWindow` is. |
    | `lifetimeFloorWeight` | `1..1001`, `1001` | From this weight on, an observation doesn't fade. It can still be folded: with `retainWeighty: 0`, only cited and newest ones stay. |
    | `maxRoutineSummaries` | `0..256`, `64` | How many summaries each character keeps. |
    | `deriveFromAffect` | `true` or left out | What moves somebody gives weight to the observation behind it. See below. |

    Recalled memories show `effectiveWeight`, the weight that's left. `recall` with `orderBy: "weight"` sorts by it.

    - **What the age is measured by:** `asOfTick` if the call has one, otherwise the newest tick of anything that has happened in the world, also in modules that are switched off at the moment. Taught lessons count. Other knowledge cards don't, and neither do rules from `defineRule`, because they can be dated ahead. Whatever happens does count, even if it's dated ahead: one observation or chronicle entry from the far future makes everybody's memories fade at once, and the next `br2` save folds what has lost its weight.
    - **Folding:** a running world folds nothing. A `br2` save folds what isn't cited and what no witness keeps, and counts it for each witness in one summary per `(kind, site, subject)`, with `count`, `firstTick`, `lastTick` and `latestText`. If there are too many, the ones with the oldest `lastTick` go first, so `count` means "at least".
    - **Reading summaries:** `recallSummaries` returns the ones with the latest `lastTick` first, then the ones with the highest `count`, 32 unless `limit` says otherwise and 256 at most. With `asOfTick`, summaries that go on after that tick are left out. `searchContext` doesn't show summaries.
    - **Weight from moods (`deriveFromAffect: true`):** when an event is about somebody's mood and its `evidenceId` is an observation that this person witnessed, the observation gets 10 weight for each point of the event, whatever its direction, and no more than 1,000 in all. The points are what the event says, not what comes of it: a kindness counts even for somebody who can't feel any better, and so does a cause of which there are already as many as can count. This counts for `recordAffect`, `supportAffect` and `recordMoodCause`, also for everybody a loss spreads to, and only from the moment it's switched on. Such a weight belongs to this person alone. For them, the larger of it and `weight` counts, and it fades by the same rules. The evidence for `recordAffect` and `supportAffect` is cited, so it's never folded anyway.
    - **Nobody else can tell from these weights:** a `br2` save can keep an observation just because it moved one of its witnesses. The others have forgotten it then, exactly as if it had been folded: they can't recall, cite or report it, and it's in their summaries. The person themselves still has it, so it can be one of their newest `retainObservations`, too. What's cited is different: it stays for everybody who still remembers it, also when `recordAffect` or `supportAffect` cites it. Setting `deriveFromAffect` to anything but `true` deletes all weights from moods.
- **Economy ledger:** Computes verified per-currency epoch account balances (`AnchoredBalances`), folding routine host transfers, workday wage trips (summarized by per-worker high-water mark), and workday goods receipts while keeping `RetainTransfers` recent transfers AND all `trade`, `settlement`, `council`, and `estate` escrow legs intact. On restore, `AccountLedger.Restore` re-verifies exact per-currency `BigInteger` conservation against `OpeningBalance` totals.
- **Workday stock uses:** Retains `RetainUses` recent `consumeStock` rows and preserves fingerprints of folded uses and `Bridges` intact.
- **Habitat topology (opt-in):** When `compaction.retainHabitatChanges` (`0..65536`) is configured, `reviseHabitat` changes older than the retention window fold into `Autonomy.FoldedMap` and leave nothing else behind, so the save stops growing (omitted completely when `retainHabitatChanges` is absent). A repeat older than the newest `retainHabitatChanges` changes is refused, see [Changing environments](habitat.md). Saves with the earlier `foldedHashes` open, and the next save drops them. Engines that expect `foldedHashes` refuse a save without them.
- **External need deltas (opt-in):** When `compaction.retainNeedDeltas` is configured below `65536` under `br2`, `reportNeedDelta` records older than the retention window fold into `CompactedNeedDeltas` while running and on save (`65536` is accepted but folds nothing). `foldedCount` counts all of them. `foldedHashes` holds 32-hex SHA-256 fingerprints of those from the current tick only, because older ones can't be applied again. A save from an older engine keeps its old fingerprints until the clock moves on. `CompactedNeedDeltas` is omitted completely when unused or when using `reconcileNeedLevel`. See [need changes](runtime-longevity.md#2-runtime-rolling-needdelta-compaction-br2).
- **Settled order & hazard pruning (opt-in):** When `compaction.retainSettledOrders` (`0..4096`) or `compaction.retainSettledHazards` (`0..256`) is configured under `br2`, unpinned settled work orders/shortages and inactive/expired hazards prune deterministically in memory during ingestion (omitted/unpruned when absent or equal to the ceiling).
- **Price signals (opt-in):** `compaction.retainMarketSignals` (`0..100000`) keeps the newest N `recordMarketSignal` events. Older ones go as new market events arrive, but never those from the current market tick. Prices stay exact: each quote is saved as it stood when the last signal was dropped, including the part of a coin it still owes. Trades, tax policies and seizures always stay.
  - `settlementSignals` refuses an `asOfTick` before the tick of the last dropped signal with `Market prices from before tick N are no longer kept.`
  - Repeating a dropped signal is refused as late. Its `eventId` can be used again for a new signal.
  - A new `postShortageOrder` can't name a dropped signal as its `commerceReference`. Orders posted before it was dropped go on as usual.
  - Turning the option off later keeps the rest of the history, but doesn't bring dropped signals back.
- **Old trades (opt-in):** `compaction.retainTrades` (`0..100000`) lets old trades go, so that a long-running market stays small. The newest N trades always stay, and so does everything that is still going on. Goods, balances, prices and what people know don't change.
  - **What goes:** older trades that are over, with their payments. Loans that are repaid or settled, ended leases, fulfilled or stopped mandates, and closed workshops that have sold everything leave `tradeStatus` together with their trade.
  - **When:** in batches while the world runs, when a trade moves the clock on. Until the next batch, up to half as many again (at least 16) are still there. What ended at the current tick can always still be read.
  - **What stays:** open orders and the offers they came from, offers, supply policies, each person's newest report of a shortage they still have, loans, leases, mandates with whoever they hired, freight bids, job applications and workshops. Trades that other modules check also stay: `marketLot`, `contestLot`, `inherit`, crew materials, lent apprentice tools and caravan cargo.
  - **Repeats:** a repeat of a trade that is gone is refused as late (an error, not `false`), because its tick is over. Its `eventId` can be used again, unless goods still have that name (also an heir's share such as `wood/h0`, which never was a trade), a workshop had them delivered as its tool or material, or a trade that is still there goes back to it, like a repayment to its loan (`Something from an earlier trade still has this ID.`). Best give every trade its own `eventId`.
  - **Shortage reports:** a new `postShortageOrder` can name only the newest report somebody made of a shortage as its `commerceReference`, because the older ones go.
  - **Late reports:** after trades have gone, an apprenticeship shift from before somebody's latest trade work is refused with `Commerce no longer keeps what this actor did at that tick.`
  - **The save** holds what the trade book knows (`commerce.state`). Opening loads this and checks it against the trades and payments that are left. As long as every trade is there, it replays them all and refuses a state that differs in anything. `economy.compacted.current` holds everybody's balance and what is set aside for open orders, because the payments that are left don't add up to them any more. `anchoredBalances` is empty then.
  - `tradeStatus` lists its rows by ID instead of in the order they came up.
  - A save that has the state keeps it, also after you leave the option out. Then no more trades go, but those that are gone don't come back.
  - `commerce` reports `tradeStateVersion: 2` in `modules`. With version 1 the option only saves the state and drops nothing. Engines without it can't open such a save, so keep a copy from before you turn it on.
- **Caravan fingerprints (opt-in):** `compaction.omitCaravanManifests: true` leaves `network.summary.caravanManifests` out of the save. Opening rebuilds the list from the network events, and `networkDigest` still covers every caravan. No reply changes.
- **Check first:** `markets` reports `marketHistoryVersion: 1` in `modules` on engines that have these two options.
- **One-way:** engines without these two options can't open a save that dropped signals, or one that left out a caravan list. Keep a copy from before you turn them on if you may need to go back.
- **Lockless export & in-memory restore (`locklessCheckpointExport: 1`):** `ExportCheckpoint(destinationPath)`, `ExportCheckpoint(Stream)`, `ExportCheckpointBytes(out sha256)`, `OpenFromBytes(...)`, and `OpenFromStream(...)` allow host-managed snapshots and restores across `Host/1`, `br1`, and `br2` without acquiring `.lock` sidecars.
- **`sessionStats.epoch`:** In `br2` mode, reports `encoding`, monotonic `sequence`, `foldedObservations`, `foldedTransfers`, `foldedUses`, and optional `foldedHabitatChanges` / `foldedNeedDeltas` / `foldedMarketSignals` / `foldedTrades` when folded. `foldedTransfers` also counts the payments of trades that are gone.

## Format and limits

All three formats use a header ending in a newline, then 32 binary SHA-256 bytes covering the exact stored payload, then that payload:
- `Host/1`: `SocietySim.Host/1\n` (plain JSON)
- `br1`: `SocietySim.Host/B\n` (single complete Brotli JSON stream)
- `br2`: `SocietySim.Host/E\n` (single complete Brotli JSON stream with `epoch` metadata and compacted anchors)

`br1` and `br2` use Brotli's `Optimal` level. Older starters used `Fastest`. The format did not change, so an old and a new starter can open each other's saves, but the same world now has a smaller payload and a different `payloadSha256`. Compare digests only for a file you stored, not between starters.

All formats cap stored payloads at `128 MiB`, and `br1`/`br2` readers verify the digest before streaming up to a `256 MiB` expansion limit with trailing-byte rejection. Use `tests/check_compact.py`, `tests/check_dense_history.py`, and `tests/check_epoch_compaction.py` to test migration, conservation, folded duplicate guards, and crash recovery.
