namespace Brickward.CombinedLoad;

public sealed record MarketTrip(int OriginalShop, int Shop, int Ward, int Departed, int MinutesSaved);
public sealed record MarketSale(int Resident, int Shop, int Tile, int Tick, long Receipt, int Portions,
    long ShelfBefore, long ShelfAfter, long WalletBefore, long WalletAfter, int MinutesSaved);

public sealed class MarketWard
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MarketLeases? Leases { get; set; }
    public bool Zoned { get; set; }
    public int Shop { get; set; } = -1;
    public int PaidDay { get; set; } = -1;
    public int LicenseDays { get; set; }
    public long Trips { get; set; }
    public long Visits { get; set; }
    public long Purchases { get; set; }
    public long Portions { get; set; }
    public MarketSale? FirstSale { get; set; }
}

public sealed class NeighborhoodMarkets
{
    public MarketWard[] Wards { get; set; } = Enumerable.Range(0,16).Select(_ => new MarketWard()).ToArray();
    public SortedDictionary<int,MarketTrip> OnWay { get; set; } = new();
}

public sealed partial class CitySimulation
{
    private const int MarketDailyFee = 300;
    private NeighborhoodMarkets? Markets => Town.District?.Markets;
    private long MarketFees => Markets?.Wards?.Sum(w => (long)(w?.LicenseDays ?? 0) * MarketDailyFee) ?? 0;

    public void ZoneMarket(int ward, bool zoned)
    {
        if (!MixedHousing || hasPartialAdvance || (uint)ward >= DistrictCount)
            throw new InvalidOperationException("Market zoning requires a settled unified district.");
        if (!zoned && Markets?.Wards[ward].Zoned != true)
            throw new InvalidOperationException("This district has no market zoning to withdraw.");
        Town.District!.Markets ??= new NeighborhoodMarkets();
        Markets!.Wards[ward].Zoned = zoned;
    }

    private bool MarketCanTrade(int shop) => shopStock[shop] > 0 &&
        shopCash[shop] - Town.ShopReservedPayroll[shop] >= MarketDailyFee;

    private int BiddingGrocer(int ward) => Enumerable.Range(0,ShopCount)
        .Where(s => DistrictOfTile(shops[s]) == ward && MarketCanTrade(s))
        .OrderByDescending(s => shopStock[s]).ThenBy(s => s).FirstOrDefault(-1);

    private void OpenNeighborhoodMarkets()
    {
        if (Markets is not {} markets) return;
        for (int ward = 0; ward < DistrictCount; ward++)
        {
            var market = markets.Wards[ward];
            var water = Town.District!.Wards[ward];
            if (!market.Zoned || water.Residents == 0 || water.Commission == null || water.FarmRemaining < 1) continue;
            int incumbent = market.Shop;
            int bidder = incumbent;
            if (incumbent < 0 || market.Leases != null && !MarketCanTrade(incumbent))
                bidder = BiddingGrocer(ward);
            if (bidder < 0 || !MarketCanTrade(bidder)) continue;
            // The counter uses one unit from the productive allocation for washing food.
            // This leaves household entitlements intact and competes with irrigation.
            water.FarmRemaining--;
            market.Shop = bidder;
            RecordLeaseDay(market, incumbent, bidder);
            shopCash[market.Shop] -= MarketDailyFee;
            Town.Civic!.Treasury += MarketDailyFee;
            market.PaidDay = tick / DayMinutes;
            market.LicenseDays++;
        }
    }

    private void ChooseNeighborhoodMarket(int i)
    {
        if (Markets is not {} markets) return;
        var p = residents[i];
        int ward = DistrictOfTile(p.Home);
        var market = markets.Wards[ward];
        int next = market.Shop, old = Town.GroceryShop[i];
        if (!market.Zoned || market.PaidDay != LastMunicipalOpening(tick) || next < 0 ||
            old == next || p.Cash < GroceryPrice(next)) return;
        int trip(int s) => roads.Find(p.Place, shops[s]) + roads.Find(shops[s], p.Home);
        int saved = trip(old) - trip(next);
        if (saved <= 0) return;
        markets.OnWay.Add(p.Id, new(old, next, ward, tick, saved));
        market.Trips++;
        Town.GroceryShop[i] = next;
        Emit(i, "market_choice", $"Shop {next} advertises a local market. Going there saves me {saved} minutes on my way home.");
    }

    private void FinishMarketTrip(int i, long portions, long wallet, long walletAfter, long shelf, long shelfAfter, long receipt)
    {
        if (Markets is not {} markets || !markets.OnWay.Remove(i+1, out var trip)) return;
        var market = markets.Wards[trip.Ward];
        market.Visits++;
        if (portions > 0)
        {
            market.Purchases++;
            market.Portions += portions;
            market.FirstSale ??= new(i+1,trip.Shop,shops[trip.Shop],tick,receipt,(int)portions,
                shelf,shelfAfter,wallet,walletAfter,trip.MinutesSaved);
        }
        // A missed special trip does not supply stockout evidence against the ordinary grocer.
        Town.GroceryShop[i] = trip.OriginalShop;
        Town.LastStockoutReceipt[i] = 0;
    }

    public object MarketReport()
    {
        return new { dailyFeeCents = MarketDailyFee, feesCents = MarketFees,
            wards = Enumerable.Range(0,DistrictCount).Select(ward => new {
                ward, sites = Enumerable.Range(0,ShopCount).Where(s => DistrictOfTile(shops[s]) == ward)
                    .Select(s => new { shop=s, tile=shops[s], shelf=shopStock[s], freeCashCents=shopCash[s]-Town.ShopReservedPayroll[s] }),
                waterConnected = Town.District!.Wards[ward].Commission != null, market=Markets?.Wards[ward] }) };
    }

    private object PublicMarketAccess(int ward)
    {
        var m = Markets?.Wards[ward];
        var w = Town.District!.Wards[ward];
        bool active = m is { Zoned: true, Shop: >= 0 } && m.PaidDay == LastMunicipalOpening(tick);
        string status = m?.Zoned != true ? "unzoned" : w.Commission == null ? "awaitingWaterworks"
            : active ? "licensed" : "awaitingGrocer";
        return new { status, dailyFeeCents = MarketDailyFee, licensedShop = active ? (int?)m!.Shop : null,
            utilityReceipt = w.Commission?.ReceiptId, serviceWaterUnits = m?.LicenseDays ?? 0,
            completedPurchases = m?.Purchases ?? 0 };
    }

    private void VerifyMarkets()
    {
        if (Markets is not {} markets) return;
        if (!MixedHousing || markets.Wards?.Length != DistrictCount || markets.OnWay == null)
            throw new InvalidDataException("Invalid market district registry.");
        int[] pending = new int[DistrictCount];
        foreach (var (id, trip) in markets.OnWay)
        {
            if ((uint)(id-1) >= residents.Length || trip == null || (uint)trip.Ward >= DistrictCount ||
                (uint)trip.OriginalShop >= ShopCount || (uint)trip.Shop >= ShopCount || trip.OriginalShop == trip.Shop ||
                trip.MinutesSaved <= 0 || trip.Departed < 0 || trip.Departed > tick || Town.GroceryShop[id-1] != trip.Shop ||
                !HeldMarketLicense(markets.Wards[trip.Ward],trip.Shop) ||
                Town.Activity[id-1] is not ("going shopping" or WaitingForShop))
                throw new InvalidDataException("Market trip and resident itinerary disagree.");
            pending[trip.Ward]++;
        }
        for (int ward = 0; ward < DistrictCount; ward++)
        {
            var m = markets.Wards[ward];
            if (m == null || m.Shop < -1 || m.Shop >= ShopCount || m.PaidDay < -1 || m.PaidDay > LastMunicipalOpening(tick) ||
                m.LicenseDays < 0 || m.LicenseDays > m.PaidDay+1 || (m.Shop < 0) != (m.LicenseDays == 0) ||
                (m.PaidDay < 0) != (m.Shop < 0) || m.Shop >= 0 && (DistrictOfTile(shops[m.Shop]) != ward || Town.District!.Wards[ward].Commission == null) ||
                m.Trips < 0 || m.Visits < 0 || m.Purchases < 0 || m.Trips-m.Visits != pending[ward] ||
                m.Visits < m.Purchases || m.Portions < m.Purchases || m.Portions > 3*m.Purchases ||
                (m.FirstSale != null) != (m.Purchases > 0))
                throw new InvalidDataException("Market license, funded days or grocery visits disagree.");
            VerifyLeases(ward,m);
            if (m.FirstSale is {} s && ((uint)(s.Resident-1) >= residents.Length || !HeldMarketLicense(m,s.Shop) || s.Tile != shops[s.Shop] ||
                s.Tick < 0 || s.Tick > tick || s.Receipt <= 0 || s.Receipt > residents[s.Resident-1].LastEventId ||
                s.MinutesSaved <= 0 || s.Portions is < 1 or > 3 || s.ShelfAfter < 0 || s.WalletAfter < 0 ||
                s.ShelfBefore-s.ShelfAfter != s.Portions || s.WalletBefore-s.WalletAfter != s.Portions*GroceryPrice(s.Shop)))
                throw new InvalidDataException("Market sale does not reconcile with the household, shelf and price.");
        }
    }
}
