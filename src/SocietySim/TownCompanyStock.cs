namespace Brickward.CombinedLoad;

// Bounded local books. A review changes unbooked orders; cargo and promised wages stay committed.
public sealed class GrocerBook
{
    public int Since { get; set; }
    public long Sold { get; set; }
    public long Missed { get; set; }
    public long Urgent { get; set; }
    public int Forecast { get; set; }
    public long Added { get; set; }
    public long Withdrawn { get; set; }
    public long SupersededReplacements { get; set; }
    public long DeclinedOffers { get; set; }
    public long DeliveryPostings { get; set; }
    public long CheckoutPostings { get; set; }
    public StockReview? Last { get; set; }
}

public sealed record StockReview(int Tick, long Sold, long Missed, long Urgent, long Shelf, long Backroom,
    long Inbound, long FreeCents, long PriorOrder, int Target, long BudgetLimit, long NewOrder);

public sealed partial class CitySimulation
{
    private GrocerBook[]? Grocers => Town?.District?.Grocers;
    private bool CompanyPurchasing => Grocers != null && Town.District!.CompanyDecisionScope != "staffing";
    private bool CompanyStaffing => Grocers != null && Town.District!.CompanyDecisionScope != "purchasing";

    public void ManageCompanyStock(string mode)
    {
        if (mode == "legacy" && Grocers == null) return;
        if (Grocers != null)
        {
            if (mode != (Town.District!.CompanyDecisionScope ?? "managed"))
                throw new ArgumentException("Use the original save to change the grocer's responsibilities.");
            return;
        }
        if (mode is not ("managed" or "purchasing" or "staffing") || Town.District?.FoodTrades == null || !MixedHousing)
            throw new ArgumentException("Choose legacy, purchasing, staffing or managed in a unified mixed district.");
        Town.District.CompanyDecisionScope = mode == "managed" ? null : mode;
        Town.District.Grocers = Enumerable.Range(0, ShopCount).Select(_ => new GrocerBook { Since = tick }).ToArray();
    }

    private void ObserveRetailDemand(int shop, long sold, long wallet, int hunger)
    {
        if (Grocers is not {} books) return;
        var book = books[shop];
        long wanted = Math.Min(1 + hunger / 40, wallet / GroceryPrice(shop));
        long unmet = wanted - sold;
        book.Sold += sold;
        book.Missed += unmet;
        // A very hungry customer asks for priority when any affordable portion is unavailable.
        if (hunger >= 75) book.Urgent += unmet;
        if (RefreshShelfOffer(shop)) book.CheckoutPostings++;
    }

    private void ReviewCompanyOrders()
    {
        if (Grocers is not {} books || tick - books[0].Since < DayMinutes) return;
        long[] inbound = new long[ShopCount];
        var fleet = Town.District!.Freight;
        // A dispatched lot remains on the grocer's manifest until receipt or a failed unload.
        foreach (var job in fleet.Jobs.Values) inbound[job.Shop] += job.Portions;
        for (int shop = 0; shop < books.Length; shop++)
        {
            var b = books[shop];
            long elapsed = tick - (long)b.Since;
            long daily = (b.Sold + b.Missed) * DayMinutes / elapsed;
            // A day of local demand plus a modest service buffer for urgent stockouts.
            // The previous forecast carries half the weight after the first complete observation window.
            long forecast = b.Last == null ? daily : (b.Forecast + daily + 1) / 2;
            b.Forecast = checked((int)forecast);
            int target = checked((int)(forecast + Math.Min(forecast / 2, b.Urgent * DayMinutes / elapsed / 2)));
            int price = GroceryPrice(shop), wholesale = price / 2;
            int unitCost = wholesale + FoodFee(shop, 1, true) + FoodFee(shop, 1, false);
            long free = shopCash[shop] - Town.ShopReservedPayroll[shop];
            long gap = Math.Max(0, target - shopStock[shop] - Town.Backroom[shop] - inbound[shop]);
            // Budget whole cart fees, including the final part load. Keep one shelf shift in the till.
            long budget = Math.Max(0, free - OpeningPay);
            int fullCartCost = unitCost * CartCapacity + FreightFee;
            long budgetUnits = budget / fullCartCost * CartCapacity +
                Math.Max(0, budget % fullCartCost - FreightFee) / unitCost;
            long desired = Math.Min(gap, budgetUnits);
            if (desired * (price - unitCost) < FreightFee) desired = 0;
            var orders = Town.Supply!.ReplacementOrders;
            long previous = orders[shop];
            if (CompanyPurchasing)
            {
                b.Added += Math.Max(0, desired - previous);
                b.Withdrawn += Math.Max(0, previous - desired);
                orders[shop] = desired;
            }
            // This target controls the quantity available to shelf workers and carers' work offers.
            if (CompanyStaffing) Town.Targets[shop] = target;
            b.Last = new(tick, b.Sold, b.Missed, b.Urgent, shopStock[shop], Town.Backroom[shop],
                inbound[shop], free, previous, target, budgetUnits, orders[shop]);
            b.Since = tick;
            b.Sold = b.Missed = b.Urgent = 0;
            RefreshShelfOffer(shop);
        }
    }

    private long FundableShelfWork(int shop)
    {
        var b = Grocers![shop];
        long free = shopCash[shop] - Town.ShopReservedPayroll[shop];
        long available = Math.Min(UnfilledDemand(shop), free / OpeningPay * CartCapacity);
        if (b.Last == null) available = Math.Min(available, b.Missed);
        // Cover the incremental wage from expected retail proceeds on existing stock.
        long batch = Math.Min(available, CartCapacity);
        if (batch * GroceryPrice(shop) < OpeningPay) return 0;
        return available;
    }

    private bool RefreshShelfOffer(int shop)
    {
        if (!CompanyStaffing || !Town.AdaptiveHiring) return false;
        long next = FundableShelfWork(shop);
        long added = Math.Max(0, next - Town.OpenOrders[shop]);
        Town.PostedPortions += added;
        Town.OpenOrders[shop] = next;
        return added > 0;
    }

    private bool AcceptCompanyShift(int i, int shop)
    {
        var person = residents[i];
        int minutes = OpeningShiftMinutes + RouteMinutes(person.Home, shops[shop]);
        if (Needs is {} n && (n.People[i].FitDay > tick / DayMinutes || n.People[i].ShiftLimit < minutes ||
            !n.Supported && !CanReach(i, shops[shop]))) return false;
        if (person.Fatigue >= 75 && person.Cash >= 2L * GroceryPrice(shop)) return false;
        return person.Hunger >= 55 || !CanPay(i) ||
            (long)OpeningPay * 60 >= (long)jobs[i].WagePerHour * minutes;
    }

    private void VerifyGrocers()
    {
        if (Town.District?.CompanyDecisionScope is {} scope &&
            (scope is not ("purchasing" or "staffing") || Grocers == null))
            throw new InvalidDataException("Invalid grocer decision scope.");
        if (Grocers is not {} books) return;
        if (books.Length != ShopCount || Town.District?.FoodTrades == null || !MixedHousing)
            throw new InvalidDataException("Company stock books require one entry per grocer.");
        foreach (var b in books)
        {
            if (b == null || b.Since < 0 || b.Since > tick || b.Since != books[0].Since ||
                b.Forecast < 0 || b.Sold < 0 || b.Missed < 0 || b.Urgent < 0 || b.Urgent > b.Missed ||
                b.Added < 0 || b.Withdrawn < 0 || b.SupersededReplacements < 0 || b.DeclinedOffers < 0 ||
                b.CheckoutPostings < 0 || b.DeliveryPostings < 0 ||
                !CompanyStaffing && (b.DeclinedOffers != 0 || b.CheckoutPostings != 0 || b.DeliveryPostings != 0) ||
                !CompanyPurchasing && (b.Added != 0 || b.Withdrawn != 0 || b.SupersededReplacements != 0) ||
                b.Last is {} r && (r.Tick != b.Since || r.PriorOrder < 0 || r.NewOrder < 0 || r.BudgetLimit < 0 ||
                (CompanyPurchasing ? r.NewOrder > Math.Min(r.BudgetLimit, Math.Max(0, r.Target-r.Shelf-r.Backroom-r.Inbound))
                                   : r.NewOrder != r.PriorOrder) || r.Urgent < 0 ||
                r.Urgent > r.Missed || r.Sold < 0 || r.Missed < 0 || r.Target < 0 || r.FreeCents < 0 ||
                r.Shelf < 0 || r.Backroom < 0 || r.Inbound < 0 || r.PriorOrder < 0))
                throw new InvalidDataException("Invalid grocer demand or stock decision.");
        }
    }

    public object? CompanyStockReport() => Grocers is not {} books ? null : new {
        mode = Town.District!.CompanyDecisionScope ?? "managed",
        added = books.Sum(b => b.Added), withdrawn = books.Sum(b => b.Withdrawn),
        declinedOffers = books.Sum(b => b.DeclinedOffers),
        checkoutPostings = books.Sum(b => b.CheckoutPostings), deliveryPostings = books.Sum(b => b.DeliveryPostings),
        shops = books.Select((b, shop) => new { shop, b.Forecast, b.Last })
    };
}
