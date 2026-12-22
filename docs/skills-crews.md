# Skill Mastery, Multi-Shift Apprenticeships & Crew Projects

The opt-in `skills` module (`skillMasteryVersion: 1`, `apprenticeshipVersion: 1`, `crewProjectVersion: 1`, requires `identity`, owns `skillMastery`, `apprenticeships`, `crewProjects`) tracks verified-work skill progression and disuse rust, coordinates paid multi-shift master–apprentice contracts with optional tool custody loans, and orchestrates multi-stage DAG crew projects with conserved pooled materials and partial-failure recovery. When `skills` is omitted, `WorkImage`, `WorkDigest`, `Instruction`, `Workday`, `Commerce`, and `Agreements` remain byte-compatible.

## Skill Mastery & Disuse Rust (`skillMasteryVersion: 1`)

- **Verified-receipt gating:** `recordSkillGain` requires `sourceKind` in `workday` or `procedure`, an active actor (`!Departed`), `baseGain` in `1..50`, and a matching confirmed completion receipt:
  - `workday`: `receiptId` of the form `<actorId>/<trip>` backed by an active scheduled workday worker and completed settlement in `AccountLedger` (`HasCompletedWorkdayTrip`, preserved across `br2` transfer compaction).
  - `procedure`: `receiptId` of the form `<orderId>/<token>` backed by a successful `processed` or `delivered` completion record on `Behavior` (`WorkImage.Completions`, excluding cancelled, refused, or collection-only steps). With `compaction.retainSettledOrders`, report the gain before the order is pruned; see [Runtime longevity](runtime-longevity.md#4-opt-in-settled-workorder--shortageorder-runtime-pruning).
  - Each canonical `(sourceKind, canonicalReceipt)` grants mastery at most once.
- **Bounds, tiers & lazy rust:** Per `(actorId, skillDomain)` mastery is clamped in `0..1000` with derived tier labels (`novice < 200`, `journeyman < 500`, `artisan < 800`, `master >= 800`) and efficiency (`10000 + level * 2` bps). Tier-scaled gain uses integer scaling (`<200: 100%`, `<500: 75%`, `<800: 50%`, `>=800: 25%`, min `1`). Disuse rust is evaluated lazily with step invariance (capped at `100000` ticks so extreme `asOfTick` queries never overflow): grace period `10` ticks, then `-1` level per `4` ticks above grace.

## Multi-Shift Apprenticeships (`apprenticeshipVersion: 1`)

- **Contract formation (`startApprenticeship`):** Binds a distinct active master and apprentice (neither scheduled by `workday`) at `site` for `targetShifts` (`1..64`) in `skillDomain`, checking master's decayed level `>= minMasterLevel`. Paid shifts (`tuitionPerShift` paid by apprentice or `stipendPerShift` paid by master, at most one positive) require `economy` with non-protected same-currency accounts. Naming `toolLotId` loans that free `commerce` lot (`Holder = apprentice`, `Owner = master`) via internal `apprenticeLoan`, keeping custody protected until graduation or management resolution.
- **Supervised shifts (`completeApprenticeshipShift`):** Verifies contract `active`, matching `site`, active participants, zero same-tick overlap across `skills`, `workday`, `commerce`, `social` instruction, `institution` services, and `behavior`, settles fees via `AccountLedger` (`port: "apprenticeship"`), grants apprentice mastery boosted by master efficiency (`clamp(baseGain + (masterEff - 10000) / 40, 1, 60)`) plus `+5` tier-scaled mastery to master, books both participants for the tick, and upon completing `targetShifts` sets status `graduated` and returns any loaned tool (`apprenticeReturn`).
- **Lifecycle changes (`manageApprenticeship`):** `terminate` closes an active contract and returns any loaned tool (`toolRecipientId` when the original master departed). `reassign` replaces `masterId` with another eligible skilled master (returning any old loaned tool cleanly to its owner) while preserving `completedShifts`.

## Crew Projects & Pooled Lots (`crewProjectVersion: 1`)

- **DAG projects (`createCrewProject`, `assignCrewMember`):** Declares `1..16` stages with unique `stageId`, acyclic `dependsOn` references, required `skillDomain`, `minSkillLevel`, `site`, and per-stage material requirements (`good`, `requiredUnits`). Coordinators assign skilled active specialists (`open` or recovering `paused` stages without duplicating committed pools).
- **Conserved material pooling (`commitCrewPool`):** Escrows units from an active contributor's free `commerce` lot (`crewCommit` at matching `site`/`good`, up to `requiredUnits`) into project escrow, preventing double-sale, double-commit, or orphan transfers.
- **Stage execution & recovery (`completeCrewStage`, `manageCrewProject`):**
  - `completeCrewStage` requires stage `open`, all `dependsOn` stages `completed`, assigned active specialist meeting `minSkillLevel` and passing schedule collision checks, and `100%` of required materials pooled; it atomically consumes pooled lots (`crewConsume`), books the specialist for the tick, and awards mastery.
  - `manageCrewProject` supports `absence` (marks an open stage `paused`, isolating dependent incomplete stages via `blockedBy` while allowing parallel stages to continue and preserving pooled lots), `refund` (returns an unconsumed `commitId` directly to its active contributor, or to coordinator/`recipientId` when departed via `crewRefund`), and `cancel` (returns every unconsumed pooled lot deterministically via `crewRefund`).

## Operations

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `recordSkillGain` | `eventId`, `tick`, `actorId`, `skillDomain`, `sourceKind`, `receiptId`, optional `baseGain` | Awards mastery from a verified `workday` or `procedure` completion receipt. |
| `skillStatus` | optional `actorId`, `skillDomain`, `asOfTick` | Returns decayed levels, tiers, efficiency bps, practice tick, and completion counts. |
| `startApprenticeship` | `eventId`, `tick`, `contractId`, `masterId`, `apprenticeId`, `skillDomain`, `site`, `targetShifts`, optional `tuitionPerShift`, `stipendPerShift`, `minMasterLevel`, `toolLotId` | Opens a multi-shift contract with optional ledger fee and loaned tool custody. |
| `completeApprenticeshipShift` | `eventId`, `tick`, `contractId`, `site`, optional `baseGain` | Runs a supervised shift, settles fees, updates mastery, and graduates on final shift. |
| `manageApprenticeship` | `eventId`, `tick`, `contractId`, `kind` (`terminate` \| `reassign`), optional `newMasterId`, `toolRecipientId` | Terminates or reassigns a master while cleanly settling loaned tool custody. |
| `apprenticeshipStatus` | optional `contractId`, `actorId`, `status` | Returns apprenticeship contracts and shift progress. |
| `createCrewProject` | `eventId`, `tick`, `projectId`, `coordinatorId`, `title`, `stages[]` | Creates a multi-stage acyclic crew project with material requirements. |
| `assignCrewMember` | `eventId`, `tick`, `projectId`, `stageId`, `actorId`, `assignedBy` | Assigns a qualified specialist to an open or paused stage (unpausing paused stages). |
| `commitCrewPool` | `eventId`, `tick`, `projectId`, `stageId`, `contributorId`, `lotId`, `good`, `units`, `site` | Locks lot units into stage escrow without duplication. |
| `completeCrewStage` | `eventId`, `tick`, `projectId`, `stageId`, `actorId`, optional `baseGain` | Verifies dependencies and 100% pooled inputs, consumes lots, and completes stage. |
| `manageCrewProject` | `eventId`, `tick`, `projectId`, `kind` (`absence` \| `refund` \| `cancel`), optional `stageId`, `actorId`, `commitId`, `recipientId`, `reason` | Pauses stage on member absence, refunds a commit, or cancels with full pool refunds. |
| `crewProjectStatus` | optional `projectId`, `actorId` | Returns project stage status, dependency blockers, material progress, and commit log. |
