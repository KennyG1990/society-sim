namespace Brickward.CombinedLoad;

// One labeled portion per shop. FIFO positions refer to existing inventory; the trace owns no food.
public sealed record FoodTrail(int Shop, int Supplier, int Grower, int Ward, int Harvested, string Stage, long Ahead,
    int Carrier = 0, int Booked = -1, int Unloaded = -1, int Clerk = 0, int Stocked = -1,
    int Buyer = 0, int Served = -1, long PriceCents = 0, long Receipt = 0, CityEvent? ServiceReceipt = null,
    CityEvent? HarvestLog = null, CityEvent? OrderLog = null, CityEvent? LoadLog = null, CityEvent? DropLog = null,
    CityEvent? StockLog = null, PickupLabor? PickupStaff = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ChildEater { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShopLoss? UnpaidLoss { get; init; }
}

public sealed partial class CitySimulation
{
    private void TraceHarvest(int grower, int shop, int supplier, int portions)
    {
        var trails = Town.District?.FoodTrails;
        if (trails == null || trails[shop] != null || portions < 1) return;
        trails[shop] = new FoodTrail(shop, supplier, grower + 1, DistrictOfTile(residents[grower].Work), tick,
            "farm", Town.Supply!.FarmInventory[shop * EmployerCount + supplier] - portions);
    }

    private void TraceFreightBooking(int shop, int supplier, int carrier, int portions)
    {
        var trails = Town.District?.FoodTrails;
        if (trails?[shop] is not { Stage: "farm" } t || t.Supplier != supplier) return;
        trails[shop] = t.Ahead >= portions ? t with { Ahead = t.Ahead - portions } :
            t with { Stage = "cart", Carrier = carrier + 1, Booked = tick };
    }

    private void TraceFreightArrival(int shop, int carrier)
    {
        var trails = Town.District?.FoodTrails;
        if (trails?[shop] is not { Stage: "cart" } t || t.Carrier != carrier + 1) return;
        trails[shop] = t with { Stage = "backroom", Unloaded = tick, Ahead = Town.Backroom[shop] + t.Ahead };
    }

    private void TraceStocking(int shop, int clerk, long portions)
    {
        var trails = Town.District?.FoodTrails;
        if (trails?[shop] is not { Stage: "backroom" } t) return;
        trails[shop] = t.Ahead >= portions ? t with { Ahead = t.Ahead - portions } :
            t with { Stage = "shelf", Clerk = clerk + 1, Stocked = tick, Ahead = shopStock[shop] + t.Ahead };
    }

    private void TracePurchase(int shop, int buyer, long portions)
    {
        var trails = Town.District?.FoodTrails;
        if (trails?[shop] is not { Stage: "shelf" } t || portions <= 0) return;
        trails[shop] = t.Ahead >= portions ? t with { Ahead = t.Ahead - portions } :
            t with { Stage = "purchased", Ahead = 0, Buyer = buyer + 1, Served = tick,
                PriceCents = GroceryPrice(shop), Receipt = residents[buyer].LastEventId, ServiceReceipt = Town.Memories[buyer][^1] };
    }

    private void TracePickup(int shop, int buyer, long reserved, PickupLabor staff, CityEvent meal, int? childEater)
    {
        var trails = Town.District?.FoodTrails;
        if (trails?[shop] is not { Stage: "backroom" } t || t.Ahead < reserved) return;
        // The front of the queue belongs to already-reserved stocking shifts.
        trails[shop] = t.Ahead > reserved ? t with { Ahead = t.Ahead - 1 } :
            t with { Stage = "pickup", Ahead = 0, Buyer = buyer + 1, Served = tick, Clerk = staff.WorkerId,
                Receipt = meal.Id, ServiceReceipt = meal, PickupStaff = staff, ChildEater = childEater };
    }

    private void TraceUnpaidPortion(ShopLoss loss,CityEvent own)
    {
        var trails=Town.District?.FoodTrails;
        // The same physical unit is removed from the back of the shelf by RemoveOrderTheft.
        // Portions in front of that unit keep their FIFO positions.
        if (trails?[loss.Shop] is not {Stage:"shelf"} trail || trail.Ahead!=loss.ShelfAfter) return;
        trails[loss.Shop]=trail with {Stage="taken",Ahead=0,Buyer=loss.Actor,Served=loss.Tick,
            Receipt=loss.Receipt,ServiceReceipt=own,UnpaidLoss=loss};
    }

    private void ObserveFoodTrail(CityEvent receipt)
    {
        if (Town.District?.FoodTrails is not {} trails ||
            receipt.Kind is not ("harvest" or "freight_order" or "freight_load" or "freight_delivery" or "stock")) return;
        int i = receipt.ResidentId - 1;
        int shop = Town.TemporaryShop[i] >= 0 ? Town.TemporaryShop[i] : jobs[i].Shop;
        if (trails[shop] is not {} t) return;
        trails[shop] = receipt.Kind switch {
            "harvest" when t.Grower == i + 1 && t.Harvested == tick => t with { HarvestLog = receipt },
            "freight_order" when t.Carrier == i + 1 && t.Booked == tick => t with { OrderLog = receipt },
            "freight_load" when t.Stage == "cart" && t.Carrier == i + 1 => t with { LoadLog = receipt },
            "freight_delivery" when t.Carrier == i + 1 && t.Unloaded == tick => t with { DropLog = receipt },
            "stock" when t.Clerk == i + 1 && t.Stocked == tick => t with { StockLog = receipt },
            _ => t
        };
    }

    private bool ValidTrailEvent(CityEvent? e, int actor, string kind, int minute) =>
        e is {} actual && actor >= 1 && actor <= residents.Length && actual.ResidentId == actor && actual.Kind == kind &&
        actual.Tick == minute && actual.Id > 0 && actual.Id <= residents[actor-1].LastEventId &&
        !Town.Memories[actor-1].Any(m => m.Id == actual.Id && m != actual);

    private IEnumerable<CityEvent> PersonalFoodReceipts(int residentId)
    {
        if (Town.District?.FoodTrails is not {} trails) yield break;
        foreach (var trail in trails)
        {
            if (trail == null) continue;
            if (trail.Grower == residentId && trail.HarvestLog is {} grew) yield return grew;
            if (trail.Carrier == residentId)
            {
                if (trail.OrderLog is {} order) yield return order;
                if (trail.LoadLog is {} loaded) yield return loaded;
                if (trail.DropLog is {} dropped) yield return dropped;
            }
            if (trail.Clerk == residentId && trail.StockLog is {} stocked) yield return stocked;
            if (trail.Buyer == residentId && trail.ServiceReceipt is {} served) yield return served;
        }
    }

    private void VerifyFoodTrails()
    {
        if (Town.District?.FoodTrails is not {} trails) return;
        if (trails.Length != ShopCount) throw new InvalidDataException("The market trace roster is incomplete.");
        for (int shop = 0; shop < trails.Length; shop++)
        {
            if (trails[shop] is not {} t) continue;
            bool person(int id) => id >= 1 && id <= residents.Length;
            if (t.Shop != shop || (uint)t.Supplier >= EmployerCount || !person(t.Grower) ||
                t.Harvested < 0 || t.Harvested > tick || jobs[t.Grower-1].Employer != t.Supplier ||
                jobs[t.Grower-1].Shop != shop || HouseholdRole(t.Grower-1) != 3 ||
                t.Ward != DistrictOfTile(residents[t.Grower-1].Work) || t.Ahead < 0)
                throw new InvalidDataException("A traced portion has no producing farm.");
            bool valid = t.Stage switch {
                "farm" => t.Ahead < Town.Supply!.FarmInventory[shop * EmployerCount + t.Supplier] && t.Booked == -1 && t.Carrier == 0,
                "cart" => Town.District.Freight.Jobs.TryGetValue(t.Carrier-1, out var job) && job.Shop == shop &&
                    job.Supplier == t.Supplier && job.BookedAt == t.Booked && t.Ahead < job.Portions && t.Unloaded == -1,
                "backroom" => t.Ahead < Town.Backroom[shop] && t.Clerk == 0,
                "shelf" => t.Ahead < shopStock[shop] && t.Buyer == 0,
                "purchased" or "pickup" or "taken" => person(t.Buyer) && t.Served >= t.Unloaded && t.Served <= tick && t.Ahead == 0 &&
                    t.Receipt > 0 && t.Receipt <= residents[t.Buyer-1].LastEventId &&
                    t.ServiceReceipt is {} r && r.Id == t.Receipt && r.Tick == t.Served && r.ResidentId == t.Buyer &&
                    (t.Stage switch { "purchased"=>r.Kind=="purchase", "taken"=>r.Kind=="justice_stock",
                        _=>ValidChildCollection(t.Buyer,t.ChildEater,r) }) &&
                    !Town.Memories[t.Buyer-1].Any(m => m.Id == t.Receipt && m != r) &&
                    t.PriceCents == (t.Stage == "purchased" ? GroceryPrice(shop) : 0),
                _ => false
            };
            if (!valid || (t.Stage=="taken")!=(t.UnpaidLoss!=null) ||
                t.UnpaidLoss is {} loss && (Law==null || Law.Missing[shop]<1 || loss.Shop!=shop ||
                    loss.Actor!=t.Buyer || loss.Tick!=t.Served || loss.Receipt!=t.Receipt || loss.ShelfAfter<0 ||
                    loss.ShelfBefore-1!=loss.ShelfAfter || loss.Wallet<0 || loss.HungerBefore is <0 or >100 ||
                    loss.HungerAfter!=Math.Max(0,loss.HungerBefore-GroceryMealRelief)) ||
                t.ChildEater != null && t.Stage != "pickup" || !ValidTrailEvent(t.HarvestLog, t.Grower, "harvest", t.Harvested) ||
                t.Stage != "farm" && !ValidTrailEvent(t.OrderLog, t.Carrier, "freight_order", t.Booked) ||
                t.Stage == "cart" && (Town.District.Freight.Jobs[t.Carrier-1].PickedUpAt >= 0) != (t.LoadLog != null) ||
                t.LoadLog is {} loaded && (!ValidTrailEvent(loaded, t.Carrier, "freight_load", loaded.Tick) ||
                    loaded.Tick <= t.Booked || loaded.Tick > tick) ||
                t.Unloaded >= 0 && (t.LoadLog is not {} collection || collection.Tick >= t.Unloaded ||
                    !ValidTrailEvent(t.DropLog, t.Carrier, "freight_delivery", t.Unloaded)) ||
                t.Stocked >= 0 && !ValidTrailEvent(t.StockLog, t.Clerk, "stock", t.Stocked) ||
                t.Stage == "pickup" && (t.PickupStaff == null || t.PickupStaff.WorkerId != t.Clerk ||
                    !ValidPickupLabor(t.PickupStaff, Town.FoodPickup!.EnabledAt, t.Served / DayMinutes)) ||
                t.Stage is not ("pickup" or "purchased" or "taken") && (t.ServiceReceipt != null || t.Receipt != 0 || t.Buyer != 0 || t.Served != -1) ||
                t.Stage != "farm" && (!person(t.Carrier) || HouseholdRole(t.Carrier-1) != 6 ||
                    t.Booked < t.Harvested || t.Booked > tick) ||
                t.Stage is "backroom" or "shelf" or "purchased" or "pickup" or "taken" && (t.Unloaded <= t.Booked || t.Unloaded > tick) ||
                t.Stage is "shelf" or "purchased" or "taken" && (!person(t.Clerk) || t.Stocked < t.Unloaded || t.Stocked > tick) ||
                t.Stage is ("purchased" or "taken") && t.Served < t.Stocked || t.Stage == "pickup" && !person(t.Clerk))
                throw new InvalidDataException($"A traced portion disagrees with its physical custody or receipt. Shop {shop}, tick {tick}, {t.Stage}, " +
                    $"ahead {t.Ahead}, shelf {shopStock[shop]}, backroom {Town.Backroom[shop]}, " +
                    $"harvest/order/load/drop/stock/sale receipts {t.HarvestLog?.Id}/{t.OrderLog?.Id}/{t.LoadLog?.Id}/{t.DropLog?.Id}/{t.StockLog?.Id}/{t.ServiceReceipt?.Id}.");
        }
    }
}
