namespace Brickward.CombinedLoad;

public sealed record NoticeVisit(int Shop, int Tick)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PickupRequest? Pickup { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int VentureOwner { get; init; }
}
public sealed record NoticeJob(int Resident, int Shop, int SawAt, int BookedAt, bool Freight,
    int BaseWorkplace, int BaseShiftMinutes, long BaseShiftQuoteCents, bool BaseEmployerCouldPay)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PickupRequest? Pickup { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int VentureOwner { get; init; }
}
public sealed record NoticePayment(NoticeJob Booking, int PaidAt, long Portions, long GrossCents,
    long WageReceipt, long WalletBeforePay, long WalletAfterLevy);
public sealed record LocalSale(int Buyer, int Tick, long Receipt, long Portions, long WalletBefore, long WalletAfter, long ShelfBefore, long ShelfAfter);
public sealed record AdvanceTransfer(long TreasuryBefore, long TreasuryAfter, long TillBefore, long TillAfter);
public sealed class ShopAdvance
{
    public int IssuedAt { get; set; }
    public int DueAt { get; set; }
    public long Principal { get; set; }
    public long Interest { get; set; }
    public long Paid { get; set; }
    public long WrittenOff { get; set; }
    public string Purpose { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AdvanceTransfer? Transfer { get; set; }
}
public sealed class ShopOffers
{
    public bool Hiring { get; set; }
    public bool Credit { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FinanceShelf { get; set; }
    public ShopAdvance? Advance { get; set; }
    public long Sightings { get; set; }
    public long Delivered { get; set; }
    public long Stocked { get; set; }
    public long ShiftsPaid { get; set; }
    public long PaidVisits { get; set; }
    public long Sold { get; set; }
    public LocalSale? FirstSaleAfterWork { get; set; }
    public NoticePayment? FirstDelivery { get; set; }
    public NoticePayment? FirstStocking { get; set; }
}
public sealed class LocalTradeState
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GrocerApplicationProgram? Applications { get; set; }
    public SortedDictionary<int,ShopOffers> Sites { get; set; } = [];
    public SortedDictionary<int,NoticeVisit> LastNotice { get; set; } = [];
    public SortedDictionary<int,NoticeJob> Bookings { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SortedDictionary<int,CityEvent>? LastPaidWork { get; set; }
}

public sealed partial class CitySimulation
{
    private LocalTradeState? LocalTrade => Town?.District?.LocalTrade;
    // Cash transferred, including amounts the lender ultimately writes off. Repayments include interest.
    private long NetShopAdvances => LocalTrade?.Sites.Values.Sum(s => s.Advance is {} a ? a.Principal - a.Paid : 0L) ?? 0;

    public void OpenLocalTrade(int shop, string action)
    {
        if (!MixedHousing || hasPartialAdvance || (uint)shop >= ShopCount)
            throw new InvalidOperationException("Select a shop in a settled mixed town.");
        var trade = Town.District!.LocalTrade ??= new();
        if (!trade.Sites.TryGetValue(shop, out var site)) trade.Sites.Add(shop, site = new());
        if (action == "post-shop-work") site.Hiring = true;
        if (action is "offer-shop-credit" or "offer-shelf-credit") site.Credit = true;
        if (action == "offer-shelf-credit") site.FinanceShelf = true;
    }

    public void OpenTownTrade(string policy)
    {
        string action = policy switch {
            "audit-town-shops" => "audit-shop", "allow-town-work" => "post-shop-work",
            "offer-town-credit" => "offer-shelf-credit", _ => throw new ArgumentException("Unknown town trade policy.")
        };
        for (int shop = 0; shop < ShopCount; shop++) OpenLocalTrade(shop, action);
    }

    private void ReadShopNotice(int i, int shop)
    {
        if (Exchange!=null) ReadTransferLead(i,shop);
        if (ReadPickupOpening(i, shop)) return;
        if (LocalTrade is not {} trade || !trade.Sites.TryGetValue(shop, out var site) || !site.Hiring && StaffingVenture(shop)==null ||
            residents[i].Place != shops[shop] || ShopClosedForWaste(shop)) return;
        int day = tick / DayMinutes;
        if (MissedPortions(shop, day) + MissedPortions(shop, day-1) == 0) return;
        int founder=StaffingVenture(shop)?.Owner ?? 0;
        if (founder==i+1) founder=0;
        if (!site.Hiring && founder==0) return;
        trade.LastNotice[i] = new(shop, tick) { VentureOwner=founder };
        site.Sightings++;
    }

    private bool TryLocalJob(int i)
    {
        if (LocalTrade is not {} trade || !trade.LastNotice.TryGetValue(i, out var lead) ||
            tick - lead.Tick > 2 * DayMinutes || HouseholdRole(i) == 1 || residents[i].Place != residents[i].Home ||
            Town.HeldWage[i] != 0 || Town.TemporaryShop[i] >= 0 || Town.Civic!.Orders[i] != null ||
            InCustody(i) || GuardBooking(i) || Law?.Officer == i+1 || Law?.Guard == i+1) return false;
        int shop = lead.Shop;
        bool pickup = lead.Pickup != null;
        if (pickup && (!PickupOpeningAvailable(shop, lead.Pickup!) ||
            AgeInDays(Town.Social!.History!.People[i], tick / DayMinutes) < AdultDays)) return false;
        var venture = StaffingVenture(shop);
        bool ordinaryNotice = trade.Sites[shop].Hiring;
        if (lead.VentureOwner==0) venture=null;
        else if (venture?.Owner!=lead.VentureOwner || venture.Owner==i+1) return false;
        if (!ordinaryNotice && venture==null && !pickup) return false;
        var infrastructure = Town.District!.Wards[DistrictOfTile(residents[i].Work)];
        if (infrastructure.EngineerId == i+1 && infrastructure.RequestedTick >= 0 && infrastructure.StartedTick < 0) return false;
        int farm = Town.District.Freight.FarmTiles[shop];
        bool freight = !pickup && venture==null && ordinaryNotice && HouseholdRole(i) == 6 && FreightQuote(shop, shopCash[shop]-Town.ShopReservedPayroll[shop]) != null;
        int minutes = freight ? RouteMinutes(residents[i].Home, farm) + RouteMinutes(farm, shops[shop]) + CartUnloadingMinutes
                              : RouteMinutes(residents[i].Home, shops[shop]) + OpeningShiftMinutes;
        if (Needs is {} needs && (needs.People[i].ShiftLimit < minutes || needs.People[i].StaffWard >= 0 ||
            needs.People[i].FitDay > tick / DayMinutes || !needs.Supported && (!CanReach(i, shops[shop]) || freight && !CanReach(i, farm)))) return false;
        if (CanPay(i) && residents[i].Hunger < 55 && (Needs == null || Needs.People[i].ShiftLimit >= jobs[i].DurationMinutes) &&
            (long)OpeningPay * 60 < (long)jobs[i].WagePerHour * minutes) return false;
        var booking = new NoticeJob(i+1, shop, lead.Tick, tick, freight, residents[i].Work,
            jobs[i].DurationMinutes, Wage(i), CanPay(i)) { VentureOwner=lead.VentureOwner, Pickup=lead.Pickup };
        if (freight)
        {
            if (!TryDistrictFreight(i, shop)) return false;
        }
        else
        {
            long units = Math.Min(24, UnfilledDemand(shop));
            if (pickup)
            {
                units = Math.Min(units, Town.Backroom[shop] - Town.Reserved[shop] - 1);
                if (!AcceptCompanyShift(i, shop) || ShopClosedForWaste(shop)) return false;
            }
            else if (CompanyStaffing && venture == null)
            {
                units = Math.Min(units, FundableShelfWork(shop));
                if (units * GroceryPrice(shop) < OpeningPay || !AcceptCompanyShift(i, shop)) return false;
            }
            if (units <= 0 || venture==null && shopCash[shop] - Town.ShopReservedPayroll[shop] < OpeningPay) return false;
            if (venture!=null) FundVentureShift(venture,i);
            long fromBoard = Math.Min(units, Town.OpenOrders[shop]);
            Town.OpenOrders[shop] -= fromBoard;
            Town.PostedPortions += units - fromBoard;
            ReserveOpeningShift(i, shop, units);
            if (pickup) BookPickupOpening(shop, booking);
            BeginTrip(i, shops[shop], ActionKind.ArriveWork, "I went to the shop where I saw a paid stocking notice.");
        }
        trade.Bookings.Add(i, booking);
        trade.LastNotice.Remove(i);
        return true;
    }

    private void SettleLocalJob(int i, int shop, long units, long pay, long walletBeforePay, long wageReceipt)
    {
        if (LocalTrade is not {} t || !t.Bookings.Remove(i, out var job)) return;
        if (job.Shop != shop || residents[i].Place != shops[shop] || pay != OpeningPay || units <= 0)
            throw new InvalidOperationException("The local booking and settled job disagree.");
        var site = t.Sites[shop];
        var record = new NoticePayment(job, tick, units, pay, wageReceipt, walletBeforePay, residents[i].Cash);
        if (job.Pickup != null) FinishPickupOpening(shop, record);
        if (record.WalletAfterLevy - record.WalletBeforePay != pay - pay / 25)
            throw new InvalidOperationException("The posted job did not reach the worker's wallet.");
        if (job.Freight) { site.Delivered += units; site.FirstDelivery ??= record; }
        else { site.Stocked += units; site.FirstStocking ??= record; }
        site.ShiftsPaid++;
        if (!job.Freight) VentureStocked(i,shop,record);
        string work = job.Freight ? "delivered" : "stocked";
        Emit(i, "shop_work", $"I saw the paid notice at shop {shop} at minute {job.SawAt}. I took the job at {job.BookedAt} and {work} {units} portions. I kept {record.WalletAfterLevy-walletBeforePay} cents after the wage levy.");
        (t.LastPaidWork ??= [])[i+1] = Town.Memories[i][^1];
    }

    private void OpenLocalTradeDay()
    {
        if (LocalTrade is not {} trade) return;
        foreach (int i in trade.LastNotice.Where(x => tick - x.Value.Tick > 2 * DayMinutes).Select(x => x.Key).ToArray())
            trade.LastNotice.Remove(i);
        foreach (var (shop, site) in trade.Sites)
        {
            if (site.Advance is {} a)
            {
                if (tick >= a.DueAt) a.WrittenOff = a.Principal + a.Interest - a.Paid;
                continue;
            }
            if (!site.Credit || MissedPortions(shop, tick / DayMinutes - 1) == 0) continue;
            long free = shopCash[shop] - Town.ShopReservedPayroll[shop];
            long needed;
            string purpose;
            if (UnfilledDemand(shop) > 0 && free < OpeningPay)
            {
                needed = OpeningPay;
                purpose = "stocking";
            }
            else
            {
                long shelfWage = site.FinanceShelf ? OpeningPay : 0;
                if (FreightQuote(shop, free - shelfWage) != null) continue;
                var lot = FreightQuote(shop, CartCapacity * (long)GroceryPrice(shop) + FreightFee);
                if (lot == null) continue;
                needed = lot.Value.Price + FreightFee + shelfWage;
                if (site.FinanceShelf && lot.Value.Portions * (long)GroceryPrice(shop) < needed + (needed-free+49)/50) continue;
                purpose = site.FinanceShelf ? "freight-and-stocking" : "freight";
            }
            long principal = needed - free;
            if (principal <= 0 || principal > FreeMunicipalCash()) continue;
            IssueShopAdvance(shop, site, principal, purpose);
        }
        ReviewGrocerApplications(trade);
        PostWholesaleOffers();
    }

    private void IssueShopAdvance(int shop, ShopOffers site, long principal, string purpose)
    {
        long treasuryBefore = Town.Civic!.Treasury, tillBefore = shopCash[shop];
        Town.Civic.Treasury -= principal;
        shopCash[shop] += principal;
        site.Advance = new() { IssuedAt=tick, DueAt=checked(tick + 7 * DayMinutes), Purpose=purpose,
            Principal=principal, Interest=(principal+49)/50,
            Transfer=new(treasuryBefore, Town.Civic.Treasury, tillBefore, shopCash[shop]) };
    }

    private void RecordLocalSale(int i, int shop, long bought, long wallet, long shelf, long receipt)
    {
        if (bought == 0 || LocalTrade?.Sites.GetValueOrDefault(shop) is not {} site) return;
        site.PaidVisits++;
        site.Sold += bought;
        if (site.ShiftsPaid != 0)
            site.FirstSaleAfterWork ??= new(i+1, tick, receipt, bought, wallet, residents[i].Cash, shelf, shopStock[shop]);
        if (site.Advance is not {} a || tick >= a.DueAt) return;
        long proceeds = wallet - residents[i].Cash;
        long paid = Math.Min(proceeds / 4, a.Principal + a.Interest - a.Paid);
        if (paid <= 0) return;
        a.Paid += paid;
        shopCash[shop] -= paid;
        Town.Civic!.Treasury += paid;
    }

    private void VerifyLocalTrade()
    {
        if (LocalTrade is not {} trade) return;
        foreach (var (shop, site) in trade.Sites)
        {
            if ((uint)shop >= ShopCount || site.ShiftsPaid < 0 || site.Stocked < 0 || site.Delivered < 0 ||
                site.PaidVisits < 0 || site.Sold < site.PaidVisits ||
                site.Delivered + site.Stocked < site.ShiftsPaid || site.Sightings < site.ShiftsPaid)
                throw new InvalidDataException("Invalid shop notice ledger.");
            if (site.FirstSaleAfterWork is {} s && (s.Buyer < 1 || s.Buyer > residents.Length || s.Tick > tick ||
                s.Receipt <= 0 || s.WalletBefore-s.WalletAfter != s.Portions * GroceryPrice(shop) ||
                s.Portions <= 0 || s.ShelfBefore-s.ShelfAfter != s.Portions || site.ShiftsPaid == 0))
                throw new InvalidDataException("Invalid settled checkout after posted work.");
            VerifyNoticePayment(site.FirstDelivery, shop, true, site.Delivered);
            VerifyNoticePayment(site.FirstStocking, shop, false, site.Stocked);
            if (site.Advance is {} a && ((!site.Credit && Applications?.Books.GetValueOrDefault(shop)?.Decision?.Approved != true) || a.IssuedAt < 0 || a.IssuedAt > tick ||
                a.DueAt != (long)a.IssuedAt + 7 * DayMinutes || a.Principal <= 0 || a.Principal > FreightFee + OpeningPay + CartCapacity * GroceryPrice(shop) ||
                a.Purpose is not ("freight" or "stocking" or "freight-and-stocking") || a.Purpose == "freight-and-stocking" && !site.FinanceShelf ||
                a.Interest != (a.Principal+49)/50 || a.Paid < 0 ||
                a.Paid > a.Principal + a.Interest || a.WrittenOff != (tick >= a.DueAt ? a.Principal + a.Interest - a.Paid : 0)))
                throw new InvalidDataException("Invalid funded shop advance.");
            if (site.Advance is { Transfer: {} transfer } issued &&
                (transfer.TillBefore < 0 || transfer.TreasuryAfter < 0 ||
                 transfer.TreasuryBefore-transfer.TreasuryAfter != issued.Principal ||
                 transfer.TillAfter-transfer.TillBefore != issued.Principal))
                throw new InvalidDataException("The loan receipt did not transfer the lender's cash.");
        }
        VerifyGrocerApplications(trade);
        foreach (var (i, lead) in trade.LastNotice)
            if ((uint)i >= residents.Length || lead.Tick < 0 || lead.Tick > tick || !ValidLocalLead(lead.Shop,lead.Tick,lead.VentureOwner,lead.Pickup))
                throw new InvalidDataException("Invalid local job lead.");
        foreach (var (i, job) in trade.Bookings)
            if ((uint)i >= residents.Length || job.Resident != i+1 || job.SawAt < 0 || job.SawAt > job.BookedAt ||
                job.BookedAt > tick || job.BookedAt - job.SawAt > 2 * DayMinutes || Town.HeldWage[i] != OpeningPay ||
                Town.TemporaryShop[i] != job.Shop || !ValidLocalLead(job.Shop,job.SawAt,job.VentureOwner,job.Pickup) ||
                job.Pickup != null && PickupJobs?.Sites.GetValueOrDefault(job.Shop)?.LastBooking != job ||
                job.VentureOwner!=0 && (VentureAt(job.Shop)?.Worker!=job.Resident || VentureAt(job.Shop)?.BookedAt!=job.BookedAt) ||
                job.Freight != Town.District!.Freight.Jobs.ContainsKey(i))
                throw new InvalidDataException("Local work must have a known notice and a funded booking.");
        if (trade.LastPaidWork != null)
            foreach (var (id, receipt) in trade.LastPaidWork)
                if (id < 1 || id > residents.Length || receipt.Kind != "shop_work" || receipt.ResidentId != id ||
                    receipt.Id <= 0 || receipt.Id > residents[id-1].LastEventId || receipt.Tick < 0 || receipt.Tick > tick)
                    throw new InvalidDataException("Private shop-work recall must identify the paid worker.");
    }

    private void VerifyNoticePayment(NoticePayment? payment, int shop, bool freight, long total)
    {
        if (payment == null && total == 0) return;
        if (payment is not {} p || p.Booking.Shop != shop || p.Booking.Freight != freight ||
            p.Booking.Resident < 1 || p.Booking.Resident > residents.Length || p.Booking.SawAt < 0 ||
            p.Booking.SawAt > p.Booking.BookedAt || p.Booking.BookedAt >= p.PaidAt || p.PaidAt > tick ||
            p.Portions <= 0 || p.Portions > total || p.GrossCents != OpeningPay ||
            p.WalletAfterLevy-p.WalletBeforePay != p.GrossCents-p.GrossCents/25 || p.WageReceipt <= 0 ||
            p.WageReceipt > residents[p.Booking.Resident-1].LastEventId)
            throw new InvalidDataException("The saved shop payment disagrees with its worker, booking or wallet.");
    }
}
