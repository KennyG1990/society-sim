# Save a larger world

Leave checkpointEncoding absent for the original Host/1 JSON format. With a current starter, `modules` advertises `br1` and `br2` in `checkpointEncodings`. `br1` stores a lossless Brotli stream without pruning; `br2` adds epoch compaction while keeping `128 MiB` compressed and `256 MiB` decoded ceilings enforced.

## Migrate a copy

1. Stop the old writer. Retain the old starter, manifest, game save, engine slot and matching payload digest together. Work on a new copy of that pair.
2. Add `"checkpointEncoding":"br1"` (lossless full replay) or `"checkpointEncoding":"br2"` with optional `"compaction":{"retainObservations":64,"retainTransfers":64,"retainUses":64}` to a copy of the manifest. In C# use `manifest with { CheckpointEncoding="br2", Compaction=new(64, 64, 64) }`. Run `check-config`. Unknown encodings or negative/out-of-range compaction counts are rejected. Keep these fields on every `configure` call for this session.
3. Open the copy with the previous receipt using `OpenVerified` or the expected SHA-256 argument to `connect`. A `br1` session opens `Host/1` or `br1`; a `br2` session opens `Host/1`, `br1` or `br2` and migrates on its next save.
4. Call `beginSave`, then poll `saveStatus` with its ticket until `durable`. Record the new `payloadSha256` with the matching game generation. Do not publish a failed or pending generation. If an interrupted `br2` save terminates before replacing the slot, the prior `Host/1`/`br1`/`br2` slot remains intact on disk and reopens cleanly with its original digest.
5. Reopen the converted pair with the new manifest and digest. Compare actor state, stock and outstanding actions. For rollback, switch to the original matched pair. A default reader refuses `br1` and `br2`; a `br1` reader refuses `br2`.

## Epoch compaction rules (`br2`)

`br2` (`SocietySim.Host/E\n`) folds closed routine history into verified anchors while preserving recovery, idempotency, and authority:

- **Personal memory:** Keeps at least `retainObservations` most recent memories per witness PLUS every observation cited by civic `witnessReports` (`WitnessEventId`) and all durable `KnowledgeCard`s. Folded observation IDs retain 32-hex canonical SHA-256 fingerprints: identical replay returns `applied: false`, while conflicting payloads throw. Routine action outcomes take up these places too. A host can leave them out with [`setActionMemory`](runtime-behavior.md#what-people-remember-of-their-actions).
- **Economy ledger:** Computes verified per-currency epoch account balances (`AnchoredBalances`), folding routine host transfers, workday wage trips (summarized by per-worker high-water mark), and workday goods receipts while keeping `RetainTransfers` recent transfers AND all `trade`, `settlement`, `council`, and `estate` escrow legs intact. On restore, `AccountLedger.Restore` re-verifies exact per-currency `BigInteger` conservation against `OpeningBalance` totals.
- **Workday stock uses:** Retains `RetainUses` recent `consumeStock` rows and preserves fingerprints of folded uses and `Bridges` intact.
- **Habitat topology (opt-in):** When `compaction.retainHabitatChanges` (`0..65536`) is configured, `reviseHabitat` changes strictly older than both the retention window and the `MapRevision` of every step and intent under way fold into `Autonomy.FoldedMap` and leave nothing else behind, so the save stops growing (omitted completely when `retainHabitatChanges` is absent). A repeat older than the newest `retainHabitatChanges` changes is refused, see [Changing environments](habitat.md). Saves with the earlier `foldedHashes` open, and the next save drops them. Engines that expect `foldedHashes` refuse a save without them.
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
  - **What stays:** open orders and the offers they came from, offers, supply policies, each person's newest report of a shortage they still have, loans, leases, mandates, freight bids, job applications and workshops. Trades that other modules check also stay: `marketLot`, `contestLot`, `inherit`, crew materials, lent apprentice tools and caravan cargo.
  - **Repeats:** a repeat of a trade that is gone is refused as late, because its tick is over. Its `eventId` can be used again, unless goods still have that name (`Something from an earlier trade still has this ID.`).
  - **Late reports:** after trades have gone, an apprenticeship shift from before somebody's latest trade work is refused with `Commerce no longer keeps what this actor did at that tick.`
  - **The save** holds what the trade book knows (`commerce.state`). Opening loads this and checks it against the trades and payments that are left. As long as every trade is there, it replays them all and refuses a state that differs in anything. `economy.compacted.held` holds what is set aside for open orders.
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
