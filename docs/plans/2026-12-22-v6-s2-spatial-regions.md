# V6-S2 Design & Verification Record — Spatial Regions, Contested Control & Territorial Influence (#260)

- **Branch / Base:** `v6/realtime-strategy-core` @ `0e6aeff015697345c4e74954e9a88c337e9d5b5b`
- **Module:** `regions` (`regionsVersion = 1`, `requiresModules = ["identity"]`, `owns = ["spatialRegions", "territorialControl"]`)

## Architecture Summary
1. `src/SocietySim/Hosting/SpatialRegions.cs` implements `RegionsBook`, immutable `RegionsImage`, all 10 request/query/view contracts, SHA-256 checkpoint verification + hysteresis state-consistency validation, event-jumping `AdvanceTo` with cycle-skipping safety for periodic limits, and deterministic Dijkstra `Route`.
2. `EngineSession` owns `RegionsBook`, parks/restores `Image.Regions` when disabled, leaves `Image.Regions == null` when omitted (100% opt-out byte parity in both `plain` and `br2`), emits `regions` `DeltaFeed` entries, and wires optional `Behavior` delegates (`RegionOperationBlocked`, `RegionFacilityBlocked`, `RegionTransitBlocked`) plus `WakeForRegionSites`.
3. `Behavior` integrates zone gating uniformly across autonomous `Look`/`Routes`/`WeightedRoutes`/`Options`/`Finish`, procedure `OrderPlanning`/`OrderSettlement`, `SustainedActivities`, `Discretionary`, and `OnActorIdentityChanged`.

## Verification Criteria
- Release build (`0` warnings / `0` errors across all 5 projects)
- `HostContract.exe` (`31/31` suites including `SpatialRegionsContract`)
- Packaged starter ZIP validation (`check_starter.py`, `check_spatial_regions.py` across two non-matching domains: ecological pollination and orbital relay trade corridors)
- Independent Challenger sign-off (`0 HIGH / 0 MEDIUM / 0 LOW — READY`)
- CI `Verify Candidate` `PROTECTED_VERIFIED` (`105/105` suites)
