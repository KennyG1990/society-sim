namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private sealed record PublicDoor(int DoorId, bool Occupied, int ProjectId);
    private sealed record ServiceRoute(string Service, int WorkerId, int FromTile, int ToTile, int BookedTick,
        int? PickedTick, int? DeliveredTick, int Units, long? WageReceiptId);

    // Each page reads the door registry once. Only eight founding door IDs per returned
    // tile enter the response, plus its separately commissioned doors. Counts remain exact.
    private sealed class InspectedBuilding
    {
        public int Founding { get; private set; }
        public int Total { get; private set; }
        public int Occupied { get; private set; }
        public List<PublicDoor> Sample { get; } = [];

        public void Add(DwellingDoor door, bool founding)
        {
            Total++;
            if (door.Occupant > 0) Occupied++;
            if (founding) Founding++;
            if (!founding || Founding <= 8)
                Sample.Add(new PublicDoor(door.Id, door.Occupant > 0, door.ProjectId));
        }
    }

    public object InspectDistrict(MapArea area, int afterTile, int limit)
    {
        const int side = Roads.Size;
        if (Town?.District is not {} district || Town.Civic == null || Town.Supply == null || hasPartialAdvance)
            throw new InvalidOperationException("Inspection requires a unified town at a settled minute.");
        if (area.X < 0 || area.X >= side || area.Y < 0 || area.Y >= side ||
            area.Width <= 0 || area.Width > side - area.X || area.Height <= 0 || area.Height > side - area.Y)
            throw new ArgumentException("Choose a positive rectangle inside the town grid.");
        if (limit is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(limit), "Choose 1 through 64 tiles.");
        bool Inside(int tile) => tile >= 0 && tile < side * side && tile % side >= area.X &&
            tile % side < area.X + area.Width && tile / side >= area.Y && tile / side < area.Y + area.Height;
        if (afterTile != -1 && !Inside(afterTile))
            throw new ArgumentOutOfRangeException(nameof(afterTile), "Use a preceding tile in this rectangle.");

        var nodes = new List<int>(limit);
        bool more = false;
        for (int y = area.Y; y < area.Y + area.Height && !more; y++)
            for (int x = area.X; x < area.X + area.Width; x++)
            {
                int tile = y * side + x;
                if (tile <= afterTile) continue;
                if (nodes.Count == limit) { more = true; break; }
                nodes.Add(tile);
            }
        var buildings = nodes.ToDictionary(tile => tile, _ => new InspectedBuilding());
        if (Infill is {} registry)
        {
            foreach (var door in registry.FoundingDoors)
                if (buildings.TryGetValue(door.Tile, out var building)) building.Add(door, true);
            foreach (var door in registry.AddedDoors.Values)
                if (buildings.TryGetValue(door.Tile, out var building)) building.Add(door, false);
        }

        // A route touches two endpoints. The key is its existing service, worker and
        // booking tick. Expose a bounded sample and the exact count at each endpoint.
        var routeCounts = nodes.ToDictionary(tile => tile, _ => 0);
        var routeSamples = nodes.ToDictionary(tile => tile, _ => new List<ServiceRoute>(4));
        void RouteAt(int tile, ServiceRoute route)
        {
            if (!routeSamples.TryGetValue(tile, out var sample)) return;
            routeCounts[tile]++;
            if (sample.Count < 4) sample.Add(route);
        }
        void Include(ServiceRoute route)
        {
            RouteAt(route.FromTile, route);
            if (route.ToTile != route.FromTile) RouteAt(route.ToTile, route);
        }
        var freight = district.Freight;
        foreach (var (worker, job) in freight.Jobs)
        {
            if (freight.Vehicles?.Carts[worker + 1].Loss != null) continue;
            Include(new ServiceRoute("freight", worker + 1, PickupTile(job), shops[job.Shop],
                job.BookedAt, NullableTick(job.PickedUpAt), null, job.Portions, null));
        }
        if (district.Waste is {} waste)
            foreach (var (worker, job) in waste.Jobs)
                Include(new ServiceRoute("refuse", worker + 1, job.Site, residents[worker].Work, job.Booked,
                    NullableTick(job.Picked), NullableTick(job.Unloaded), job.Units, null));

        var receipts = new List<ServiceRoute>(2);
        if (freight.FirstDelivery is {} f)
            receipts.Add(new ServiceRoute("freight", f.WorkerId, f.FarmTile, f.ShopTile,
                f.BookedAt, f.PickedUpAt, f.DeliveredAt, f.Portions, null));
        if (district.Waste?.FirstPaid is {} s)
            receipts.Add(new ServiceRoute("refuse", s.WorkerId, s.CollectionTile, s.DepotTile,
                s.Booked, s.Picked, s.Unloaded, s.Units, s.ReceiptId));

        var rows = new List<object>(nodes.Count);
        foreach (int tile in nodes)
        {
            int ward = DistrictOfTile(tile);
            var building = buildings[tile];
            var water = district.Wards[ward];
            var municipal = Town.Civic.Districts[ward];
            var markets = Enumerable.Range(0, shops.Length).Where(shop => shops[shop] == tile).Select(shop =>
            {
                var pickup = Town.FoodPickup?.Shops[shop];
                int slots = pickup == null || pickup.Day != tick / DayMinutes ? 0 : pickup.PreparedToday - pickup.ServedToday;
                return new { shopId = shop, shelves = shopStock[shop], backroom = Town.Backroom[shop],
                    reservedForStocking = Town.Reserved[shop], outstandingWholesaleOrders = Town.Supply.ReplacementOrders[shop],
                    groceryPriceCents = GroceryPrice(shop), pickupSlots = slots };
            }).ToArray();
            var farms = Enumerable.Range(0, shops.Length).Where(shop => freight.FarmTiles[shop] == tile).Select(shop =>
                new { marketShopId = shop, marketTile = shops[shop], inventory = Town.Supply.AvailableAtMarket[shop],
                    supplierLots = Enumerable.Range(0, EmployerCount).Where(firm => Town.Supply.FarmInventory[shop*EmployerCount+firm] > 0)
                        .Select(firm => new { firmId = firm, portions = Town.Supply.FarmInventory[shop*EmployerCount+firm] }).ToArray()
                }).ToArray();
            var parcels = (HousingPlan?.Sites ?? []).Where(site => site.Tile == tile).Select(site =>
                new { tile = site.Tile, kind = ExistingBuilding(site) ? "existingBuilding" : "greenfield",
                    site.Residential, projectId = site.PermitTick >= 0 ? (int?)ProjectId(site) : null,
                    stage = site.DeedTick >= 0 ? "deeded" : site.BuiltTick >= 0 ? "built" : site.OnsiteTick >= 0 ? "building" :
                        site.AwardTick >= 0 ? "awarded" : site.PermitTick >= 0 ? "permitted" : "surveyed",
                    legalDoors = ExistingBuilding(site) ? Infill!.LegalDoors[ward] :
                        site.Residential || site.PermitTick >= 0 ? 1 : 0,
                    site.PermitTick, site.OnsiteTick, site.BuiltTick, site.DeedTick
                }).ToArray();
            var workshops = Town.EmployerServices;
            var firms = Enumerable.Range(0, EmployerCount).Where(firm => workshops?.WorkSiteByFirm[firm] == tile)
                .Select(firm => new { firmId = firm, availableRepairs = workshops!.UnsoldByFirm[firm] }).ToArray();
            bool waterCrew = water.EngineerId > 0 && residents[water.EngineerId-1].Work == tile;
            bool collection = district.Waste?.Sites[ward] == tile;
            bool plaza = Town.Culture?.Venue[ward] == tile;
            rows.Add(new {
                tile, x = tile % side, y = tile / side, ward,
                parcels, doorCount = building.Total, occupiedDoors = building.Occupied, doors = building.Sample,
                doorsOmitted = building.Total - building.Sample.Count,
                shops = markets, farms, workshops = firms, neighborhoodMarket = PublicMarketAccess(ward),
                waterworks = waterCrew ? new { engineerId = water.EngineerId, paper = DistrictWaterPlan.Paper,
                    siteCapacity = DistrictWaterPlan.Rated(ward), installed = water.Commission != null,
                    commissionReceiptId = water.Commission?.ReceiptId } : null,
                refuseTransfer = collection ? new { outstandingWardLoads = municipal.RefuseGenerated - municipal.RefuseCollected,
                    reservedWardLoads = municipal.RefuseBooked } : null,
                plaza = plaza ? new { capacity = Town.Culture!.Capacity[ward], present = PlazaAttendance(ward) } : null,
                activeRouteCount = routeCounts[tile], activeRoutes = routeSamples[tile],
                completedExamples = receipts.Where(r => r.FromTile == tile || r.ToTile == tile).ToArray()
            });
        }
        return new { schema = 1, tick, area, gridWidth = side, gridHeight = side, hasDoorRegistry = Infill != null,
            afterTile, limit, nextAfter = more ? (int?)nodes[^1] : null, tiles = rows };
    }

    private static int? NullableTick(int value) => value >= 0 ? value : null;
}
