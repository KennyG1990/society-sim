namespace Brickward.CombinedLoad;

public sealed record GroceryRequest(int Buyer, int Shop, int SignedAt, long MissedReceipt, long Wallet, int Hunger);
public sealed record OrderedSale(GroceryRequest Request, int Tick, long Receipt, long WalletBefore, long WalletAfter,
    long ShelfBefore, int HungerBefore, int HungerAfter, int Bought, int FromLot, long PrincipalPaid, long InterestPaid);
public sealed class OrderedFreight
{
    public int Shop { get; set; }
    public int Carrier { get; set; }
    public int Supplier { get; set; }
    public int Portions { get; set; }
    public int Booked { get; set; }
    public int Arrived { get; set; } = -1;
    public int LostAt { get; set; } = -1;
    public long FreightWageReceipt { get; set; }
    public int FirstClerk { get; set; }
    public int StockedAt { get; set; } = -1;
    public long Wholesale { get; set; }
    public long FreeBefore { get; set; }
    public long Principal { get; set; }
    public long Repaid { get; set; }
    public long Interest { get; set; }
    public int Matched { get; set; }
    public int ExtraToSigner { get; set; }
    public int WalkIn { get; set; }
    public int Pickup { get; set; }
    public int Stolen { get; set; }
    public int Closed { get; set; } = -1;
    public GroceryRequest[] Signatures { get; set; } = [];
    public List<long> BackPositions { get; set; } = [];
    public List<long> ShelfPositions { get; set; } = [];
    public OrderedSale? FirstMatch { get; set; }
}

public sealed class GroceryOrderMarket
{
    public bool Credit { get; set; }
    public SortedDictionary<int, GroceryRequest> ByBuyer { get; set; } = [];
    public SortedDictionary<int, List<int>> Waiting { get; set; } = [];
    public SortedDictionary<int, OrderedFreight> Active { get; set; } = [];
    public SortedDictionary<int, OrderedFreight> Last { get; set; } = [];
    public OrderedFreight? FirstFinancedMatch { get; set; }
    public long Signed { get; set; }
    public long Bookings { get; set; }
    public long Financed { get; set; }
    public long Advance { get; set; }
    public long Returned { get; set; }
    public long Interest { get; set; }
    public long WrittenOff { get; set; }
    public long Matched { get; set; }
    public long SatisfiedOutsideLot { get; set; }
    public long ExtraToSigner { get; set; }
    public long WalkIn { get; set; }
    public long ExpiredRequests { get; set; }
}

public sealed partial class CitySimulation
{
    private GroceryOrderMarket? GroceryOrders => Capital?.GroceryOrders;
    private long OpenOrderPrincipal => GroceryOrders?.Active.Values.Sum(x => x.Principal - x.Repaid) ?? 0;
    private long NetGroceryOrderCredit => GroceryOrders is {} m ? m.Advance - m.Returned - m.Interest : 0;

    public void OpenGroceryOrders(string mode)
    {
        if (Capital == null || mode is not ("own" or "bank"))
            throw new ArgumentException("Charter private lenders first and choose --order-credit own|bank.");
        (Capital.GroceryOrders ??= new()).Credit = mode == "bank";
    }

    public object? GroceryOrderReport() => GroceryOrders;

    private void RequestGroceryOrder(int i, int shop, long missed, int hunger)
    {
        if (GroceryOrders is not {} m || hunger < 55 || residents[i].Cash < GroceryPrice(shop) ||
            m.ByBuyer.ContainsKey(i+1) || m.Active.ContainsKey(shop)) return;
        if (!m.Waiting.TryGetValue(shop, out var waiting)) m.Waiting[shop] = waiting = [];
        if (waiting.Count >= CartCapacity) return;
        var request = new GroceryRequest(i+1, shop, tick, missed, residents[i].Cash, hunger);
        m.ByBuyer.Add(i+1, request);
        waiting.Add(i+1);
        m.Signed++;
        Emit(i, "grocery_order", $"I asked shop {shop} for one portion after my empty checkout, receipt {missed}. I pay if I buy it.");
    }

    private int? OrderReturnShop(int i)
    {
        if (GroceryOrders?.ByBuyer.GetValueOrDefault(i+1) is not {} request ||
            tick <= request.SignedAt || residents[i].Cash < GroceryPrice(request.Shop) ||
            Needs != null && !Needs.Supported && !CanReach(i, shops[request.Shop])) return null;
        return request.Shop;
    }

    private void CancelRequest(GroceryOrderMarket market, int buyer)
    {
        if (!market.ByBuyer.Remove(buyer, out var request)) return;
        if (market.Waiting.TryGetValue(request.Shop, out var waiting)) waiting.Remove(buyer);
    }

    private (int Supplier, int Portions, long Price)? BookGroceryOrder(int worker, int shop, long free)
    {
        if (GroceryOrders is not {} m || m.Active.ContainsKey(shop) ||
            !m.Waiting.TryGetValue(shop, out var waiting) || waiting.Count < 4) return null;
        var quote = FreightQuote(shop, FreightFee + waiting.Count * (GroceryPrice(shop) / 2L), waiting.Count);
        if (quote is not {} lot) return null;
        long principal = Math.Max(0, lot.Price + FreightFee - free);
        var lender = Capital!.Lenders[0];
        if (principal > 0 && (!m.Credit || principal > lender.Cash / 4 ||
            m.Last.GetValueOrDefault(shop) is {} prior && prior.Repaid < prior.Principal)) return null;
        long expected = (long)lot.Portions * GroceryPrice(shop);
        if (expected < lot.Price + FreightFee + OpeningPay + principal * TermRate(0) / 100) return null;
        var signed = waiting.Take(lot.Portions).Select(id => m.ByBuyer[id]).ToArray();
        var batch = new OrderedFreight { Shop = shop, Carrier = worker+1, Supplier = lot.Supplier,
            Portions = lot.Portions, Booked = tick, Wholesale = lot.Price, FreeBefore = free,
            Principal = principal, Signatures = signed };
        m.Active.Add(shop, batch);
        waiting.RemoveRange(0, signed.Length);
        m.Bookings++;
        if (principal > 0)
        {
            lender.Cash -= principal;
            lender.Advanced += principal;
            lender.Originations++;
            shopCash[shop] += principal;
            m.Advance += principal;
            m.Financed++;
        }
        return lot;
    }

    private OrderedFreight? OrderCargo(int i, FreightJob job) =>
        GroceryOrders?.Active.GetValueOrDefault(job.Shop) is {} b && b.Carrier == i+1 && b.Booked == job.BookedAt ? b : null;

    private void MarkOrderCartLost(int i, FreightJob job)
    {
        if (OrderCargo(i, job) is {} b) b.LostAt = tick;
    }

    private void ReceiveOrderLot(int i, FreightJob job, long wageReceipt)
    {
        if (OrderCargo(i, job) is not {} b) return;
        b.Arrived = tick;
        b.FreightWageReceipt = wageReceipt;
        long first = Town.Backroom[job.Shop] - job.Portions;
        for (int n = 0; n < job.Portions; n++) b.BackPositions.Add(first + n);
    }

    // Positions label the existing stock. Transferring or removing a portion never credits inventory a second time.
    private void StockOrderLot(int shop, int clerk, long units)
    {
        if (GroceryOrders?.Active.GetValueOrDefault(shop) is not {} b || b.BackPositions.Count == 0) return;
        for (int i = b.BackPositions.Count - 1; i >= 0; i--)
        {
            long position = b.BackPositions[i];
            if (position < units)
            {
                b.ShelfPositions.Add(shopStock[shop] + position);
                b.BackPositions.RemoveAt(i);
                if (b.FirstClerk == 0) { b.FirstClerk = clerk+1; b.StockedAt = tick; }
            }
            else b.BackPositions[i] -= units;
        }
    }

    private void RemoveOrderPickup(int shop, long position)
    {
        if (GroceryOrders?.Active.GetValueOrDefault(shop) is not {} b) return;
        if (b.BackPositions.Remove(position)) b.Pickup++;
        for (int i = 0; i < b.BackPositions.Count; i++)
            if (b.BackPositions[i] > position) b.BackPositions[i]--;
    }

    private void RemoveOrderTheft(int shop, long lastShelfPosition)
    {
        if (GroceryOrders?.Active.GetValueOrDefault(shop) is {} b && b.ShelfPositions.Remove(lastShelfPosition)) b.Stolen++;
    }

    private void SettleGroceryOrderSale(int i, int shop, long bought, long receipt, long before, long after, long shelf, long till, int hunger, int hungerAfter)
    {
        if (GroceryOrders is not {} m) return;
        var request = m.ByBuyer.GetValueOrDefault(i+1);
        if (request != null)
        {
            CancelRequest(m, i+1);
            m.SatisfiedOutsideLot++; // Reclassify below only if this paid receipt actually includes their lot.
        }
        if (!m.Active.TryGetValue(shop, out var b)) return;
        int fromLot = b.ShelfPositions.RemoveAll(p => p < bought);
        for (int n = 0; n < b.ShelfPositions.Count; n++) b.ShelfPositions[n] -= bought;
        if (fromLot == 0) return;
        bool signed = request != null && request.Shop == shop && b.Signatures.Contains(request);
        if (!signed)
        {
            b.WalkIn += fromLot;
            m.WalkIn += fromLot;
            return;
        }
        b.ExtraToSigner += fromLot - 1;
        m.ExtraToSigner += fromLot - 1;
        m.SatisfiedOutsideLot--;
        b.Matched++;
        m.Matched++;
        long available = tick - b.Booked < TermDays * DayMinutes ? Math.Clamp(shopCash[shop] - till, 0, GroceryPrice(shop)) : 0;
        long principal = Math.Min(b.Principal - b.Repaid, available);
        long interest = Math.Min(b.Principal * TermRate(0) / 100 - b.Interest, available - principal);
        if (principal + interest > 0)
        {
            var lender = Capital!.Lenders[0];
            long tax = interest * (lender.InterestTaxOverride ?? Capital.InterestTaxPercent) / 100;
            shopCash[shop] -= principal + interest;
            CreditLender(lender, principal, 0, interest, tax);
            b.Repaid += principal;
            b.Interest += interest;
            m.Returned += principal;
            m.Interest += interest;
        }
        b.FirstMatch ??= new(request!, tick, receipt, before, after, shelf, hunger, hungerAfter, (int)bought, fromLot, principal, interest);
    }

    private void AgeGroceryOrders()
    {
        if (GroceryOrders is not {} m) return;
        foreach (var (shop, b) in m.Active.ToArray())
        {
            if (tick - b.Booked < TermDays * DayMinutes) continue;
            if (b.Arrived < 0 && b.LostAt < 0 && Town.District!.Freight.Jobs.TryGetValue(b.Carrier-1, out var job) &&
                job.BookedAt == b.Booked) continue;
            long loss = b.Principal - b.Repaid;
            if (loss > 0) { Capital!.Lenders[0].PrincipalLost += loss; m.WrittenOff += loss; }
            b.Closed = tick;
            foreach (var r in b.Signatures)
                if (m.ByBuyer.GetValueOrDefault(r.Buyer) == r) { CancelRequest(m, r.Buyer); m.ExpiredRequests++; }
            if (b.Principal > 0 && b.FirstMatch != null) m.FirstFinancedMatch ??= b;
            m.Last[shop] = b;
            m.Active.Remove(shop);
        }
        foreach (var ids in m.Waiting.Values)
            foreach (int buyer in ids.Where(id => tick - m.ByBuyer[id].SignedAt >= 3 * DayMinutes).ToArray())
            { CancelRequest(m, buyer); m.ExpiredRequests++; }
    }

    private void VerifyGroceryOrders()
    {
        if (GroceryOrders is not {} m) return;
        bool buyer(int id) => (uint)(id-1) < residents.Length;
        bool shopId(int id) => (uint)id < ShopCount;
        if (m.Advance != m.Returned + m.WrittenOff + OpenOrderPrincipal || m.Interest < 0 || m.Signed != m.ByBuyer.Count + m.Matched + m.SatisfiedOutsideLot + m.ExpiredRequests ||
            m.Matched < 0 || m.WalkIn < 0 || m.ExpiredRequests < 0 || m.Financed > m.Bookings || m.ByBuyer.Count > 2 * ShopCount * CartCapacity)
            throw new InvalidDataException("Customer-backed wholesale accounts do not balance.");
        var waitingIds = new HashSet<int>();
        foreach (var (shop, ids) in m.Waiting)
            if (!shopId(shop) || ids.Count > CartCapacity || ids.Any(id => !waitingIds.Add(id) ||
                !m.ByBuyer.TryGetValue(id, out var request) || request.Shop != shop))
                throw new InvalidDataException("Invalid request queue.");
        foreach (var (id, r) in m.ByBuyer)
            if (!buyer(id) || id != r.Buyer || !shopId(r.Shop) || r.SignedAt > tick || r.SignedAt < 0 ||
                r.MissedReceipt <= 0 || r.MissedReceipt > eventId || r.Wallet < GroceryPrice(r.Shop) || r.Hunger < 55 ||
                !waitingIds.Contains(id) && !(m.Active.GetValueOrDefault(r.Shop)?.Signatures.Contains(r) ?? false))
                throw new InvalidDataException("A grocery order lacks a named buyer or an empty checkout.");
        void Batch(int shop, OrderedFreight b, bool active)
        {
            if (!shopId(shop) || b.Shop != shop || !buyer(b.Carrier) || (uint)b.Supplier >= EmployerCount ||
                b.Matched < 0 || b.WalkIn < 0 || b.ExtraToSigner < 0 || b.Stolen < 0 || b.Pickup < 0 ||
                b.Arrived < 0 && (b.BackPositions.Count + b.ShelfPositions.Count + b.Matched + b.WalkIn + b.ExtraToSigner + b.Pickup + b.Stolen > 0) ||
                (b.FirstClerk > 0) != (b.StockedAt >= 0) || b.FirstClerk > residents.Length ||
                b.StockedAt >= 0 && (b.Arrived < 0 || b.StockedAt < b.Arrived || b.StockedAt > tick) ||
                b.Booked < Capital!.Opened || b.Booked > tick || b.Arrived > tick || b.LostAt > tick ||
                b.Arrived >= 0 && b.Arrived <= b.Booked || b.LostAt >= 0 && b.LostAt <= b.Booked ||
                b.Closed > tick || b.Closed >= 0 && (long)b.Closed - b.Booked < TermDays * DayMinutes ||
                b.FreightWageReceipt > eventId || b.Portions is < 1 or > CartCapacity || b.Signatures.Length != b.Portions ||
                b.Signatures.Select(r => r.Buyer).Distinct().Count() != b.Portions ||
                b.Signatures.Any(r => !buyer(r.Buyer) || r.Shop != shop || r.SignedAt < Capital.Opened || r.SignedAt > b.Booked || r.MissedReceipt <= 0 || r.MissedReceipt > eventId || r.Wallet < GroceryPrice(shop)) ||
                b.Wholesale != b.Portions * (GroceryPrice(shop) / 2L) || b.FreeBefore < 0 ||
                b.Principal != Math.Max(0, b.Wholesale + FreightFee - b.FreeBefore) || b.Repaid < 0 || b.Repaid > b.Principal ||
                b.Interest < 0 || b.Interest > b.Principal * TermRate(0) / 100 || (b.Closed < 0) != active ||
                b.Repaid + b.Interest > (long)b.Matched * GroceryPrice(shop) ||
                (b.Arrived >= 0) != (b.FreightWageReceipt > 0) || b.Arrived >= 0 && b.LostAt >= 0 ||
                (b.Matched > 0) != (b.FirstMatch != null) || b.FirstMatch is {} sale &&
                (!b.Signatures.Contains(sale.Request) || sale.Tick < b.StockedAt || sale.Receipt <= sale.Request.MissedReceipt ||
                 sale.HungerAfter != Math.Max(0, sale.HungerBefore - sale.Bought * GroceryMealRelief) ||
                 sale.WalletBefore - sale.WalletAfter != (long)sale.Bought * GroceryPrice(shop) || sale.FromLot < 1 || sale.FromLot > sale.Bought))
                throw new InvalidDataException("Invalid grocery order, lender claim, custody or customer receipt.");
            if (b.Arrived >= 0 && b.Portions != b.BackPositions.Count + b.ShelfPositions.Count + b.Pickup + b.Stolen + b.Matched + b.WalkIn + b.ExtraToSigner ||
                active && (b.BackPositions.Any(p => p < 0 || p >= Town.Backroom[shop]) || b.ShelfPositions.Any(p => p < 0 || p >= shopStock[shop])) ||
                b.BackPositions.Distinct().Count() != b.BackPositions.Count || b.ShelfPositions.Distinct().Count() != b.ShelfPositions.Count)
                throw new InvalidDataException("Order tracking exceeds physical shop inventory.");
        }
        foreach (var (shop, b) in m.Active)
        {
            Batch(shop, b, true);
            if (b.Arrived < 0 && b.LostAt < 0 && (!Town.District!.Freight.Jobs.TryGetValue(b.Carrier-1, out var j) ||
                j.Shop != shop || j.Supplier != b.Supplier || j.BookedAt != b.Booked ||
                j.Portions != b.Portions || j.WholesaleCents != b.Wholesale))
                throw new InvalidDataException("The outstanding customer consignment has no matching carrier.");
        }
        foreach (var (shop, b) in m.Last) Batch(shop, b, false);
        if (m.FirstFinancedMatch is {} example) Batch(example.Shop, example, false);
    }
}
