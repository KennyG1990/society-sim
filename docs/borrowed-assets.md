# Borrowed reusable assets and obligations v1

Check `borrowedAssetsVersion: 1` on `behavior` (`capabilities.borrowedAssets.version == 1`). Borrowed asset custody tracks reusable equipment and instruments outside `WorkOrder` batches, consumables, commercial inventory, apprenticeships, and `CapacityClaim`s.

## Starting a loan (`borrowAsset`)

Submit a transfer receipt (`AssetBorrow`) to check out an available singleton asset:

```json
{"assetId":"kit-1","kind":"sensorPack","ownerId":"hub","lenderId":"lead","holderId":"tech","authority":"lab","transferEventId":"ev-borrow-1","tick":0,"originSiteId":"depot","initialCondition":"good","dueTick":20,"useUntilTick":12,"useScope":["survey"],"dueOnOrderId":"ord-1","returnSites":[{"siteId":"depot","preference":10},{"siteId":"branch","preference":0}],"permittedRecipients":["lead","deputy"],"importance":60}
```

*(In `"mixed"` execution mode, also supply `"sessionId"` and `"revision"`.)*

- **Singleton exclusivity & identity:** Checking out an already `"borrowed"` or `"missing"` asset fails. Re-borrowing a returned (`"available"`) asset requires matching `kind` and `ownerId`, matching `originSiteId` and `initialCondition`, and an authorized `lenderId` (`existing.HolderId` or `existing.OwnerId`). Identical durable replay is idempotent (`applied: false`).
- **Return timing & independence:** A borrowed asset obligation survives ordinary `WorkOrder` completion, `returnOrder`, transfer, `cancelOperation`, and procedure abandonment. Return becomes due (`returnDue: true`) when any of these holds: `tick >= dueTick`, `tick >= useUntilTick`, `returnRequested == true`, or `dueOnOrderId` ends/transfers/cancels/abandons/expires for `holderId`. Prearranged return executes only once `returnDue` is true (use rights expired or recall triggered) and can co-exist with other ongoing work or needs based on `importance * 100`.
- **Site & holder guards:** A holder with active borrowed assets (`Status` `"borrowed"` or `"missing"`) cannot change execution owner (`Transfer`) or retire/leave (`CanRetire`, `CheckLifecycleBlock`). Sites holding available returned assets (`Status == "available"`) cannot be retired while custody remains stationed there.

## Handoffs, updates, and wear/loss reports

- **`handoffAsset` (`AssetHandoff`):** Relays an active `"borrowed"` asset between mutually present idle holders at an active site with `possessionConfirmed: true`, incrementing `loanRevision`, clearing transient obstacles, and retaining original ownership and return terms.
- **`updateAssetReturn` (`AssetReturnUpdate`):** Monotonically updates `updateRevision` (`> priorUpdateRevision`), `returnSites`, `permittedRecipients`, `dueTick`, `useUntilTick`, or `returnRequested` for active loans without clearing possession.
- **`reportAssetState` (`AssetStateReport`):** Records `"worn"` (updates non-missing `condition` and `siteId` while borrowed), `"missing"` (requires `possessionConfirmed: false` and `condition: "missing"`; sets `status: "missing"` so autonomy stops attempting delivery until recovered), or `"recovered"` (requires `possessionConfirmed: true` and non-missing `condition`; either returns immediately as `"available"` to an active permitted recipient present at `siteId` or restores active `"borrowed"` custody at `siteId` and increments `loanRevision`).

## Autonomous return & physical settlement

When `returnDue` is true for a `"borrowed"` asset:

1. Permitted active non-retired sites are ranked by `preference` descending, travel distance ascending, and `siteId`.
2. Within each site, permitted live recipients present at the site are checked (`lenderId` prioritized first, then lexicographical), skipping recipients/sites with a recent failure under the current survey.
3. Without a fresh facility survey (`rep.Access && rep.Accepting && rep.Source == loan.Source && tick - rep.Tick < retention`) or an active recipient at an accessible route, `assetStatus` surfaces clear recovery guidance (`recommendation`: `"requestHandoff"` or `"reportObstacle"`, `blocker`: `"missing" | "clockLimit" | "noRecipient" | "siteRetired" | "route" | "hazard" | "observation" | "access" | "siteBlocked" | "recipientAbsent" | "blocked" | "unavailable" | "damaged" | "interrupted"`, `recovery`: `"recoverAsset" | "handoffOrUpdateReturn" | "refreshObservation" | "updateReturnOptions"`).
4. Otherwise the holder travels to the chosen return site and initiates a `returnAsset` `PendingStep` carrying `AssetIntent`. The host confirms settlement via `respondAutonomy` / `respondExecution` with `HostResult.Asset` (`AssetProof`):
   - **Success (`possessionConfirmed: true`, non-missing `condition`, matching survey/identity/loan revision/active permitted recipient):** Records `lastReturn`, settles status to `"available"`, transfers holder to `recipientId` at `siteId`, and releases holder tracking (`lastResult.kind == "assetReturned"`).
   - **Refusal (`failure` in `"blocked" | "access" | "recipientAbsent" | "missing" | "damaged" | "unavailable" | "interrupted"`):** Preserves obligation (`"missing"` marks `status: "missing"`; other failures keep `"borrowed"` custody and retry after survey/option/handoff updates; `lastResult.kind == "assetReturnRefused"`). Identical receipt replay is idempotent (`applied: false`).

## Inspection & saves (`assetStatus`)

Query all or filtered records via `assetStatus` (`AssetQuery`: `assetId`, `holderId`, `ownerId`, `lenderId`) returning `AssetStatusView`. Both `plain` and `br2` checkpoints persist `AutonomyImage.Assets` protected by `AssetDigest` and validate every active loan, handoff/update/report/return record, and pending `returnAsset` step on reload.

## Long-running worlds

Loans never have to stop because a list is full. This works the same in every save format and needs no setting.

- **Events:** the engine keeps up to `32768` event IDs from loans, handoffs and reports. A full list drops the `1024` oldest that no tracked asset still names. Every request must carry the current tick, so one whose ID is gone still can't be applied again. Events of the current tick always stay. If they fill at least half of a full list, the next event is refused with `Asset event log limit reached.` until the next tick.
- **Assets:** the engine tracks up to `4096` assets. When a new one is lent and the list is full, the asset returned longest ago is dropped, if that was before the current tick. Assets that are borrowed or missing are never dropped, so `4096` of those refuse a new one with `The limit 'trackedAssets' is reached: 4096.` A dropped asset is unknown to `assetStatus`, no longer blocks its site from retiring, and can be lent again as a new asset, starting at `loanRevision` 1.
- **Saves:** two optional fields are written only when needed. `eventsThisTick` appears in a save made in the same tick as an event, once more than `16384` are kept. `droppedAssets` appears after the first asset is dropped. Engines without this feature refuse a save that has either field.

See `tests/check_borrowed_assets.py`, `tests/HostContract/BorrowedAssets.cs` and `tests/HostContract/BorrowedAssetLimits.cs`.
