namespace Brickward.CombinedLoad;

// Diagnostic state is per observation window. It never enters the simulated town, save or calendar.
public sealed partial class CitySimulation
{
    private sealed class EmptyStage
    {
        public long Visits { get; set; }
        public long AffordablePortions { get; set; }
        public long ServedAtPickup { get; set; }
        public object? First { get; set; }
    }

    private sealed record FoodFlows(long Produced, long Delivered, long Stocked, long Sold, long PickupMeals,
        long PaidFreightJobs, long FarmContractWages, long FreightWages, long ShelfContractWages);
    private sealed class CheckoutWindow
    {
        public required int Start { get; init; }
        public required FoodFlows Opening { get; init; }
        public SortedDictionary<string, EmptyStage> Stages { get; } = [];
        public HashSet<int> Affected { get; } = [];
        public long CashShort { get; set; }
        public long Purchases { get; set; }
        public long Closures { get; set; }
        public long Taken { get; set; }
        public long NoWholesaleOrder { get; set; }
        public long NoFarmStock { get; set; }
        public long FoodAtOtherFarmsWhenNoLot { get; set; }
        public long WholesaleShortfallWithoutGrowerBooking { get; set; }
        public long NoFarmWaterWhenNoLot { get; set; }
        public long NoShortGrowerFeeWhenNoLot { get; set; }
        public long FarmWorkBookedWhenNoLot { get; set; }
        public long ShelfTargetAlreadyCovered { get; set; }
        public long StockableWithNoticeAndWage { get; set; }
        public long StockableWithWageAfterNoon { get; set; }
        public long ShelfWorkUnaffordable { get; set; }
    }

    private CheckoutWindow? checkoutWindow;

    private FoodFlows FoodFlowMeters() => new(Town.ProducedUnits, Town.Supply!.Delivered, Town.RestockUnits,
        stockUnitsSold, Town.FoodPickup?.Consumed ?? 0, Town.District!.Freight.Deliveries,
        Town.District.FoodTrades!.FarmWages, Town.District.Freight.WagesPaid, Town.District.FoodTrades.ShelfWages);

    public void StartCheckoutWindow(string mode)
    {
        if (mode != "on" || Town.District?.FoodTrades == null) throw new ArgumentException("Choose --food-audit on in the unified town.");
        checkoutWindow = new() { Start = tick, Opening = FoodFlowMeters() };
    }

    private EmptyStage? AuditCheckout(int i, int shop, long bought, bool took, long wallet, long shelf, int hunger)
    {
        if (checkoutWindow is not {} w) return null;
        if (took) { w.Taken++; return null; }
        if (bought > 0) { w.Purchases++; return null; }
        int price = GroceryPrice(shop);
        if (wallet < price) { w.CashShort++; return null; }
        if (shelf != 0) throw new InvalidOperationException("An affordable open checkout with stock should sell a portion.");
        var d = Town.District!;
        var s = Town.Supply!;
        long back = Town.Backroom[shop], held = Town.Reserved[shop], free = shopCash[shop] - Town.ShopReservedPayroll[shop];
        long wholesaleOrder = s.ReplacementOrders[shop], farm = s.AvailableAtMarket[shop];
        string stage;
        if (back > held) stage = "backroomAvailable";
        else if (back > 0) stage = "backroomAlreadyAssigned";
        else if (d.Freight.Jobs.Any(pair => pair.Value.Shop == shop && d.Freight.Vehicles?.Carts[pair.Key+1].Loss == null))
            stage = "consignmentOnWay";
        else if (wholesaleOrder == 0) stage = "noWholesaleOrder";
        else if (farm == 0) stage = "noLocalFarmStock";
        else if (FreightQuote(shop, free) != null) stage = "fundedLoadAwaitingCarrier";
        else if (FreightQuote(shop, FreightFee + CartCapacity * (long)price) != null) stage = "unfundedLoad";
        else stage = "noViableSupplierLot";

        int farmWard = DistrictOfTile(d.Freight.FarmTiles[shop]);
        int water = d.Wards[farmWard].FarmRemaining - d.FoodTrades!.BookedWater[farmWard];
        if (wholesaleOrder == 0) w.NoWholesaleOrder++;
        if (farm == 0) w.NoFarmStock++;
        if (stage == "noLocalFarmStock")
        {
            if (s.AvailableAtMarket.Any(q => q > 0)) w.FoodAtOtherFarmsWhenNoLot++;
            if (s.ReplacementOrders[shop] > d.FoodTrades.FarmOrders[shop] && d.FoodTrades.FarmOrders[shop] == 0) w.WholesaleShortfallWithoutGrowerBooking++;
            if (water <= 0) w.NoFarmWaterWhenNoLot++;
            if (free < FoodFee(shop, 1, true)) w.NoShortGrowerFeeWhenNoLot++;
            if (d.FoodTrades.FarmOrders[shop] > 0) w.FarmWorkBookedWhenNoLot++;
        }
        if (stage == "backroomAvailable")
        {
            if (UnfilledDemand(shop) <= 0) w.ShelfTargetAlreadyCovered++;
            else if (free < OpeningPay) w.ShelfWorkUnaffordable++;
            else
            {
                if (Town.OpenOrders[shop] > 0 || LocalTrade?.Sites.GetValueOrDefault(shop)?.Hiring == true) w.StockableWithNoticeAndWage++;
                if (tick % DayMinutes >= DayMinutes / 2) w.StockableWithWageAfterNoon++;
            }
        }
        w.Affected.Add(i+1);
        if (!w.Stages.TryGetValue(stage, out var row)) w.Stages.Add(stage, row = new());
        row.Visits++;
        row.AffordablePortions += Math.Min(1 + hunger / 40, wallet / price);
        row.First ??= new { tick, resident = i+1, shop, receipt = residents[i].LastEventId, wallet, shelf, back, held,
            wholesaleOrder, farm, free, unbookedWater = water, bookedGrowing = d.FoodTrades.FarmOrders[shop] };
        return row;
    }

    public object? CheckoutWindowReport()
    {
        if (checkoutWindow is not {} w) return null;
        var f = FoodFlowMeters();
        var o = w.Opening;
        return new { w.Start, through = tick, w.Purchases, w.Closures, w.Taken, w.CashShort,
            emptyWithCash = w.Stages.Values.Sum(s => s.Visits), uniqueEmptyWithCash = w.Affected.Count, w.Stages,
            overlap = new { w.NoWholesaleOrder, w.NoFarmStock, w.NoFarmWaterWhenNoLot,
                w.FoodAtOtherFarmsWhenNoLot, w.WholesaleShortfallWithoutGrowerBooking, w.NoShortGrowerFeeWhenNoLot, w.FarmWorkBookedWhenNoLot, w.ShelfTargetAlreadyCovered, w.StockableWithNoticeAndWage, w.StockableWithWageAfterNoon, w.ShelfWorkUnaffordable },
            flows = new FoodFlows(f.Produced-o.Produced, f.Delivered-o.Delivered, f.Stocked-o.Stocked, f.Sold-o.Sold,
                f.PickupMeals-o.PickupMeals, f.PaidFreightJobs-o.PaidFreightJobs, f.FarmContractWages-o.FarmContractWages,
                f.FreightWages-o.FreightWages, f.ShelfContractWages-o.ShelfContractWages) };
    }
}
