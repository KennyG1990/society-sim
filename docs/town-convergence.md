# Full-Town Convergence on EngineSession

The legacy `world` / `GameWorld` `.town` runtime remains untouched for historical fixture compatibility (`check_district_handover.py`), while every town domain is now composable through selectable `EngineSession` modules with zero hardcoded species, genres, items, or currencies.

## Domain mapping

| Native town domain | Converged modular port | Owning module & capabilities |
| --- | --- | --- |
| Resident identities & demographics | `bindActor`, `resolveActor`, `recordLifecycle`, `lifecycleStatus` | `identity` (`identityVersion`, `lifecycleVersion`) |
| Households & dependent care coverage | `recordHousehold`, `householdStatus` (`form`, `join`, `leave`, `relocate`, `coverCare`, `releaseCare`, `missCare`, `dissolve`) | `identity` (`householdVersion: 1`) |
| Municipal utilities & outage maintenance | `govern` (`defineUtility`, `recordOutage`, `maintainUtility`) + `institutionStatus.utilities` | `institutions` (`utilityVersion: 1`) |
| Public staffed facilities & relief tracking | `govern` (`openFacility`, `staffFacility`, `relieveFacility`, `enrollFacility`, `releaseFacility`, `serveFacility`, `missFacility`) + `institutionStatus.facilities` | `institutions` (`facilityVersion: 1`) |
| Commercial zoning & multi-concession leases | `govern` (`zoneMarket`, `unzoneMarket`) + `institutionStatus.marketZones` + multi-lease `grantLease` | `institutions` (`marketZoneVersion: 1`), `commerce` (`leaseVersion: 1`) |
| Work schedules, firms, markets & bridges | `setupWorkday`, `advanceWorkday`, `transferWorkdayStock`, `trade`, `planWorkshop`, `planBusiness`, `planProcess` | `workday` (`workdayCommerceBridgeVersion`), `commerce` |
| Law, emergency dispatch, ballots & succession | `adjudicate`, `appeal`, `requestResponse`, `appropriate`, `openBallot`, `castSecretBallot`, `closeBallot`, `nominate`, `settleEstate` | `law`, `police`, `fire`, `institutions` |
| Epistemic memory, deception, gossip & contests | `observe`, `learn`, `teach`, `prepareReply`, `recordSocial`, `socialVeracity`, `recordContest`, `prepareDecision`, `resolveDecision` | `memory`, `retrieval`, `social`, `deliberation` |

## Cross-domain guarantees

1. **Demographic & estate isolation:** Living members, active care shifts, and active facility roles (`Staff` or `Enrolled`) block premature `recordLifecycle("death"/"migrate")`, `settleEstate`, and `retireActor`.
2. **Treasury & labor conservation:** Utility maintenance (`maintainUtility`) and paid facility sessions (`serveFacility`) obey `GroupReserved` balances, shift occupancy (`shifts`, `ProductionShift`), and non-dependent volunteer rules.
3. **Concession zoning bounds:** Unzoned sites allow at most 1 active lease by default; `zoneMarket(site, units)` caps active leases at `units` (`0..64`), surviving save/reopen and `br2` epoch compaction.
4. **Combined-society profile:** `examples/modules/combined-society.json` enables all 15 modules together with `"checkpointEncoding": "br2"`.
