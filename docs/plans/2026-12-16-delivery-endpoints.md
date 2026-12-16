# #193 Plan: Authorized Delivery Endpoints (`DeliveryEndpointsVersion = 1`)

## Summary

Add opt-in flexible delivery endpoints across `WorkOrder` and `ShortageOrder` on `"behavior"` while preserving exact-destination default parity when `endpoints` is omitted.

## Architecture & Invariants

1. **Opt-in & parity:** `WorkOrder.Endpoints` and `ShortageOrder.Endpoints` default to `null` (`WhenWritingNull` keeps exact-destination saves and hashes untouched). Exact-destination orders reject `updateOrderEndpoints`.
2. **Authority-revisioned endpoint state:** `OrderEndpointsUpdate` (`orderId`, `authority`, `revision`, `tick`, `endpoints`, optional `deadline`) updates both direct orders (`BatchState`) and linked/unclaimed shortage orders (`ShortageTicketState`), preserving idempotency across ticks.
3. **Planning & observed evidence:** `OrderPlanning.FindWork` filters strictly to `ActiveEndpoints` (excluding closer unauthorized sites), enforces `!retiredSites`, `FacilityReport.Access`/`Accepting`, `DeliveryEndpoint.Capacity` (`OperationCapacity` via `reportCapacity`), prior failed survey+revision checks, and `EffectiveDeadline`, ranking valid endpoints by highest `Preference`, earliest `finish`, then `Ordinal` `SiteId`.
4. **Pending revocation & reconciliation:** `WorkIntent` captures `EndpointRevision` and `EndpointDeadline` so stale `deliver` confirmations fail settlement (`"Changed permission..."`) after revocation, while allowing `Save`/`Load` (`plain`/`br2`) before refusal reconciliation (`success: false`) releases delivery capacity claims and enables reroute.
5. **Forager / custody integration:** `StationaryCustody`, `ShortageDispatch`, `Discretionary`, `AutonomyPlanning`, `HelpSeeking`, and `PassiveChanges` use `EffectiveDeadline`/`EffectiveShortageDeadline`, `ActiveEndpoints`/`ActiveShortageEndpoints`, and `AllEndpointsRetired`.

## Verification

- Release build (`TreatWarningsAsErrors=true`) across all 5 projects.
- `tests/HostContract/DeliveryEndpoints.cs` (10 scenarios covering Disproofs #1–#6, opt-out parity, preference + capacity claims, `plain`/`br2` save/load + tamper rejection, deadline updates, and flexible `ShortageOrder` + `StationaryCustody` forager flow).
- `tests/check_delivery_endpoints.py` via packaged starter ZIP CLI + full 24-suite Python regression + `check_district_handover` SHA-256 + `check_verifier_boundary` + independent Challenger audit + live `Verify Candidate` CI.
