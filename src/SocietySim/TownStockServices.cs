namespace Brickward.CombinedLoad;

public sealed record CommissionTransfer(long Amount, long TillBefore, long TillAfter, long OwnerBefore, long OwnerAfter);
public sealed record UnservedBuyer(int Resident, int Shop, int Tick, long Receipt, int Portions);
public sealed class StockService
{
    public int Owner { get; set; }
    public int Shop { get; set; }
    public required CityEvent SawEmpty { get; set; }
    public CityEvent OpenReceipt { get; set; }
    public CityEvent? CloseReceipt { get; set; }
    public int Opened { get; set; }
    public int Expires { get; set; }
    public int Curiosity { get; set; }
    public int Adventure { get; set; }
    public long OpeningWallet { get; set; }
    public long WalletAfterOpening { get; set; }
    public bool ReturningCustomersOnly { get; set; }
    public long ObservedUnfilledPortions { get; set; }
    public long Fee { get; set; }
    public long PayrollCash { get; set; }
    public int Worker { get; set; }
    public int BookedAt { get; set; } = -1;
    public int StockedAt { get; set; } = -1;
    public long Stocked { get; set; }
    public long BillablePortions { get; set; }
    public long Receipts { get; set; }
    public LocalSale? FirstBuyer { get; set; }
    public UnservedBuyer? FirstReturningClaim { get; set; }
    public CommissionTransfer? FirstCommission { get; set; }
    public NoticePayment? WorkerPayment { get; set; }
    public int Closed { get; set; } = -1;
    public long NetIncome => Receipts - Fee - (Worker == 0 ? 0 : CitySimulation.StockServiceWage);
}
public sealed class StockServiceMarket
{
    public bool Permitted { get; set; }
    public bool ReturningCustomersOnly { get; set; }
    public SortedDictionary<int, UnservedBuyer> LastMiss { get; set; } = [];
    public long[] Unfilled { get; set; } = [];
    public long ReturningPortionsSold { get; set; }
    public long EmptyVisits { get; set; }
    public long Inquiries { get; set; }
    public long NoStockToWork { get; set; }
    public long InsufficientFunds { get; set; }
    public long DeclinedRisk { get; set; }
    public long Fees { get; set; }
    public long PayrollFunded { get; set; }
    public long Commissions { get; set; }
    public long Profits { get; set; }
    public long Losses { get; set; }
    public long Even { get; set; }
    public SortedDictionary<int, int> Sites { get; set; } = [];
    public SortedDictionary<int, StockService> Owners { get; set; } = [];
}

public sealed partial class CitySimulation
{
    public const int StockServiceWage = OpeningPay;
    private StockServiceMarket? Ventures => Town?.District?.StockServices;
    private long VentureCash => Ventures is { } m ? m.Sites.Values.Sum(id => m.Owners[id].PayrollCash) : 0;
    private long VentureShopTransfers => Ventures is { } m ? m.Fees + m.PayrollFunded - m.Commissions : 0;

    public void SetStockEnterprises(string policy)
    {
        if (!MixedHousing || Needs == null || Town.Social?.History == null || hasPartialAdvance)
            throw new InvalidOperationException("A settled shared district with resident traits and ages is required.");
        OpenTownTrade("audit-town-shops");
        var market = Town.District!.StockServices ??= new() { Unfilled = new long[ShopCount] };
        market.Permitted = policy != "observe-enterprise";
        market.ReturningCustomersOnly = policy == "access-enterprise";
    }

    private void ConsiderStockService(int i, int shop, CityEvent missed, long checkoutWallet, int hungerAtCheckout)
    {
        if (Ventures is not { } m || missed.ResidentId != i + 1 || missed.Kind != "purchase_missed" ||
            residents[i].Place != shops[shop] || checkoutWallet < GroceryPrice(shop)) return;
        m.EmptyVisits++;
        if (m.LastMiss.Remove(i + 1, out var prior)) m.Unfilled[prior.Shop] -= prior.Portions;
        int requested = (int)Math.Min(1 + hungerAtCheckout / 40, checkoutWallet / GroceryPrice(shop));
        m.LastMiss.Add(i + 1, new(i + 1, shop, tick, missed.Id, requested));
        m.Unfilled[shop] += requested;
        if (AgeInDays(Town.Social!.History!.People[i], tick / DayMinutes) < AdultDays || m.Owners.ContainsKey(i + 1)) return;
        var traits = Needs!.People[i];
        // A person learns the local stockroom's answer only after an inquiry on their own unsuccessful visit.
        if (DailyDraw(i, tick, 5611) >= 15 + traits.Curiosity * 3 / 4) return;
        m.Inquiries++;
        if (m.Sites.ContainsKey(shop)) return;
        long available = Math.Min(24, UnfilledDemand(shop));
        if (available == 0) { m.NoStockToWork++; return; }
        long observed = m.Unfilled[shop] - requested;
        if (m.ReturningCustomersOnly) available = Math.Min(available, observed);
        long wallet = residents[i].Cash, price = GroceryPrice(shop), fee = price, reserve = price * (2 + (100 - traits.Adventure) / 25);
        if (wallet < fee + OpeningPay + reserve) { m.InsufficientFunds++; return; }
        // Founders estimate demand from a single encounter and the offered batch. Future sales are unknown.
        if (available * (price / 3) <= fee + OpeningPay || DailyDraw(i, tick, 5623) >= 15 + traits.Adventure * 3 / 4)
        { m.DeclinedRisk++; return; }
        if (!m.Permitted) return;
        var v = new StockService
        {
            Owner = i + 1,
            Shop = shop,
            SawEmpty = missed,
            Opened = tick,
            Expires = checked(tick + 3 * DayMinutes),
            Curiosity = traits.Curiosity,
            Adventure = traits.Adventure,
            OpeningWallet = wallet,
            Fee = fee,
            PayrollCash = OpeningPay,
            ReturningCustomersOnly = m.ReturningCustomersOnly,
            ObservedUnfilledPortions = observed
        };
        residents[i] = residents[i] with { Cash = residents[i].Cash - fee - OpeningPay };
        v.WalletAfterOpening = residents[i].Cash;
        shopCash[shop] += fee;
        m.Fees += fee;
        m.Sites.Add(shop, i + 1);
        m.Owners.Add(i + 1, v);
        Emit(i, "venture_open", $"I found shop {shop} empty, asked about its backroom, paid {fee} cents for the contract and put {OpeningPay} cents aside for a stocker.");
        v.OpenReceipt = Town.Memories[i][^1];
    }

    private StockService? VentureAt(int shop) => Ventures is { } m && m.Sites.TryGetValue(shop, out int owner) ? m.Owners[owner] : null;

    private bool ValidNotice(int shop, int seenAt, int founder) => founder == 0 ? LocalTrade?.Sites.GetValueOrDefault(shop)?.Hiring == true :
        Ventures?.Owners.GetValueOrDefault(founder) is { } v && v.Shop == shop && seenAt >= v.Opened &&
        seenAt < v.Expires && (v.BookedAt < 0 || seenAt <= v.BookedAt);

    public object? StockServicesReport() => Ventures is { } m ? new
    {
        m.Permitted,
        m.ReturningCustomersOnly,
        m.EmptyVisits,
        m.Inquiries,
        m.NoStockToWork,
        m.InsufficientFunds,
        m.DeclinedRisk,
        m.ReturningPortionsSold,
        founded = m.Owners.Count,
        active = m.Sites.Count,
        m.Profits,
        m.Losses,
        m.Even,
        m.Fees,
        m.PayrollFunded,
        m.Commissions,
        openPayrollCash = VentureCash
    } : null;

    private StockService? StaffingVenture(int shop) => VentureAt(shop) is { } v &&
        v.Worker == 0 && tick < v.Expires && v.PayrollCash == OpeningPay ? v : null;

    private void FundVentureShift(StockService v, int i)
    {
        v.PayrollCash = 0;
        v.Worker = i + 1;
        v.BookedAt = tick;
        shopCash[v.Shop] += OpeningPay;
        Ventures!.PayrollFunded += OpeningPay;
    }

    private void VentureStocked(int i, int shop, NoticePayment payment)
    {
        if (VentureAt(shop) is not { } v || v.Worker != i + 1 || v.StockedAt >= 0) return;
        v.StockedAt = tick;
        v.Stocked = payment.Portions;
        v.WorkerPayment = payment;
    }

    private void PayVentureCommission(int i, int shop, long bought, long wallet, long walletAfter, long shelf, long receipt)
    {
        if (bought <= 0 || Ventures is not { } market) return;
        long returning = 0;
        UnservedBuyer? source = null;
        if (market.LastMiss.GetValueOrDefault(i + 1) is { } miss && miss.Shop == shop)
        {
            market.LastMiss.Remove(i + 1);
            market.Unfilled[shop] -= miss.Portions;
            if (tick - miss.Tick <= 3 * DayMinutes) { returning = Math.Min(bought, miss.Portions); source = miss; }
            market.ReturningPortionsSold += returning;
        }
        if (VentureAt(shop) is not { } v || v.StockedAt < 0 ||
            tick >= v.Expires || v.Owner == i + 1) return;
        long billable = Math.Min(v.ReturningCustomersOnly ? returning : bought, v.Stocked - v.BillablePortions);
        if (billable <= 0) return;
        long cents = billable * (GroceryPrice(shop) / 3);
        if (v.FirstBuyer == null)
        {
            v.FirstBuyer = new(i + 1, tick, receipt, bought, wallet, walletAfter, shelf, shopStock[shop]);
            v.FirstReturningClaim = source;
        }
        long tillBefore = shopCash[shop], ownerBefore = residents[v.Owner - 1].Cash;
        shopCash[shop] -= cents;
        residents[v.Owner - 1] = residents[v.Owner - 1] with { Cash = residents[v.Owner - 1].Cash + cents };
        v.FirstCommission ??= new(cents, tillBefore, shopCash[shop], ownerBefore, residents[v.Owner - 1].Cash);
        v.Receipts += cents;
        v.BillablePortions += billable;
        Ventures!.Commissions += cents;
        if (v.BillablePortions == v.Stocked) CloseVenture(v);
    }

    private void CloseVenture(StockService v)
    {
        var m = Ventures!;
        residents[v.Owner - 1] = residents[v.Owner - 1] with { Cash = residents[v.Owner - 1].Cash + v.PayrollCash };
        v.PayrollCash = 0;
        v.Closed = tick;
        m.Sites.Remove(v.Shop);
        if (v.NetIncome > 0) m.Profits++;
        else if (v.NetIncome < 0) m.Losses++;
        else m.Even++;
        // An account settlement conveys the result to the owner, even if they were elsewhere at checkout.
        Emit(v.Owner - 1, "venture_closed", $"My stocking service at shop {v.Shop} closed. I received {v.Receipts} cents in commissions and my net result was {v.NetIncome} cents.");
        v.CloseReceipt = Town.Memories[v.Owner - 1][^1];
    }

    private void CloseExpiredVentures()
    {
        if (Ventures is not { } m) return;
        foreach (var (resident, miss) in m.LastMiss.Where(p => tick - p.Value.Tick > 3 * DayMinutes).ToArray())
        {
            m.LastMiss.Remove(resident);
            m.Unfilled[miss.Shop] -= miss.Portions;
        }
        foreach (var v in m.Sites.Values.Select(id => m.Owners[id]).Where(v => tick >= v.Expires && (v.Worker == 0 || v.StockedAt >= 0)).ToArray())
            CloseVenture(v);
    }

    private void VerifyVentures()
    {
        if (Ventures is not { } m) return;
        var unfilled = new long[ShopCount];
        foreach (var (id, miss) in m.LastMiss)
        {
            if ((uint)(id - 1) >= residents.Length || miss.Resident != id || (uint)miss.Shop >= ShopCount || miss.Portions is < 1 or > 3 ||
                miss.Receipt <= 0 || miss.Tick < 0 || miss.Tick > tick) throw new InvalidDataException("Invalid unserved buyer receipt.");
            unfilled[miss.Shop] += miss.Portions;
        }
        if (!unfilled.SequenceEqual(m.Unfilled)) throw new InvalidDataException("Unserved buyer ledger does not reconcile.");
        long fees = 0, payroll = 0, returns = 0, profits = 0, losses = 0, even = 0, open = 0;
        foreach (var (owner, v) in m.Owners)
        {
            if (owner != v.Owner || (uint)(owner - 1) >= residents.Length || (uint)v.Shop >= ShopCount ||
                v.SawEmpty.Kind != "purchase_missed" || v.SawEmpty.Id <= 0 || v.SawEmpty.ResidentId != owner || v.SawEmpty.Tick != v.Opened ||
                v.OpenReceipt.Kind != "venture_open" || v.OpenReceipt.ResidentId != owner || v.OpenReceipt.Tick != v.Opened ||
                (v.CloseReceipt != null) != (v.Closed >= 0) || v.CloseReceipt is { } closing && (closing.Kind != "venture_closed" || closing.ResidentId != owner || closing.Tick != v.Closed) ||
                v.Opened > tick || v.Expires != (long)v.Opened + 3 * DayMinutes || v.Fee != GroceryPrice(v.Shop) ||
                v.OpeningWallet < v.Fee + OpeningPay || v.OpeningWallet - v.WalletAfterOpening != v.Fee + OpeningPay ||
                v.PayrollCash != (v.Worker == 0 && v.Closed < 0 ? OpeningPay : 0) ||
                v.Worker < 0 || v.Worker > residents.Length || v.Worker == owner || (v.Worker == 0) != (v.BookedAt < 0) ||
                v.Stocked < 0 || v.Stocked > 24 || (v.StockedAt >= 0) != (v.Stocked > 0) ||
                v.BillablePortions < 0 || v.BillablePortions > v.Stocked || v.Receipts != v.BillablePortions * (GroceryPrice(v.Shop) / 3) ||
                (v.FirstBuyer != null) != (v.Receipts > 0) || (v.FirstCommission != null) != (v.FirstBuyer != null) ||
                v.ReturningCustomersOnly && v.FirstBuyer != null && v.FirstReturningClaim == null ||
                v.FirstReturningClaim is { } claim && (claim.Resident != v.FirstBuyer?.Buyer || claim.Shop != v.Shop ||
                    claim.Tick > v.FirstBuyer.Tick || v.FirstBuyer.Tick - claim.Tick > 3 * DayMinutes || claim.Receipt >= v.FirstBuyer.Receipt) ||
                v.FirstCommission is { } c && (c.Amount <= 0 || c.Amount != c.TillBefore - c.TillAfter || c.Amount != c.OwnerAfter - c.OwnerBefore) ||
                (v.WorkerPayment != null) != (v.StockedAt >= 0) || v.WorkerPayment is { } payment &&
                    (payment.Booking.VentureOwner != owner || payment.Booking.Resident != v.Worker || payment.PaidAt != v.StockedAt ||
                    payment.Portions != v.Stocked || payment.GrossCents != OpeningPay || payment.WalletAfterLevy - payment.WalletBeforePay != OpeningPay - OpeningPay / 25))
                throw new InvalidDataException("Invalid stocking business or sales account.");
            fees += v.Fee;
            payroll += v.Worker == 0 ? 0 : OpeningPay;
            returns += v.Receipts;
            if (v.Closed < 0)
            {
                if (!m.Sites.TryGetValue(v.Shop, out int siteOwner) || siteOwner != owner)
                    throw new InvalidDataException("A live stocking business has no matching site.");
                open++;
            }
            else if (v.NetIncome > 0) profits++;
            else if (v.NetIncome < 0) losses++;
            else even++;
        }
        if (open != m.Sites.Count || fees != m.Fees || payroll != m.PayrollFunded || returns != m.Commissions ||
            profits != m.Profits || losses != m.Losses || even != m.Even)
            throw new InvalidDataException("Stocking business cash and operating results disagree.");
    }
}
