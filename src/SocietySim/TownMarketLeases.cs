namespace Brickward.CombinedLoad;

public sealed record MarketTransfer(int Tick,int PriorShop,int PriorTile,long PriorShelf,long PriorFreeCash,
    int NewShop,int NewTile,long NewShelf,long NewFreeCash,int FeeCents);

public sealed class MarketLeases
{
    public int Started { get; set; }
    public SortedDictionary<int,int> PaidDaysByShop { get; set; } = new();
    public int Transfers { get; set; }
    public MarketTransfer? FirstTransfer { get; set; }
}

public sealed partial class CitySimulation
{
    public void AllowMarketLeases(int ward)
    {
        if (hasPartialAdvance || Markets?.Wards[ward] is not { Zoned:true } market)
            throw new InvalidOperationException("A settled, zoned market is required for re-letting.");
        if (market.Leases != null) return;
        var leases = new MarketLeases { Started=tick };
        if (market.Shop >= 0) leases.PaidDaysByShop.Add(market.Shop,market.LicenseDays);
        market.Leases = leases;
    }

    private static bool HeldMarketLicense(MarketWard? market,int shop) =>
        market != null && shop >= 0 && (market.Shop == shop || market.Leases?.PaidDaysByShop.ContainsKey(shop) == true);

    private void RecordLeaseDay(MarketWard market,int incumbent,int bidder)
    {
        if (market.Leases is not {} book) return;
        book.PaidDaysByShop[bidder] = book.PaidDaysByShop.GetValueOrDefault(bidder)+1;
        if (incumbent < 0 || incumbent == bidder) return;
        book.Transfers++;
        book.FirstTransfer ??= new(tick,incumbent,shops[incumbent],shopStock[incumbent],
            shopCash[incumbent]-Town.ShopReservedPayroll[incumbent],bidder,shops[bidder],shopStock[bidder],
            shopCash[bidder]-Town.ShopReservedPayroll[bidder],MarketDailyFee);
    }

    private void VerifyLeases(int ward,MarketWard market)
    {
        if (market.Leases is not {} book) return;
        if (book.Started < 0 || book.Started > tick || book.PaidDaysByShop == null ||
            book.PaidDaysByShop.Count > ShopCount || book.PaidDaysByShop.Any(kv => (uint)kv.Key >= ShopCount ||
                DistrictOfTile(shops[kv.Key]) != ward || kv.Value <= 0) ||
            book.PaidDaysByShop.Values.Sum(n=>(long)n) != market.LicenseDays ||
            market.Shop >= 0 && !book.PaidDaysByShop.ContainsKey(market.Shop) ||
            book.Transfers < Math.Max(0,book.PaidDaysByShop.Count-1) || book.Transfers > Math.Max(0,market.LicenseDays-1) ||
            (book.FirstTransfer != null) != (book.Transfers > 0))
            throw new InvalidDataException("Market tenancy and paid trading days disagree.");
        if (book.FirstTransfer is {} transfer && (transfer.Tick < book.Started || transfer.Tick > tick ||
            transfer.Tick % DayMinutes != CareStart || transfer.PriorShop == transfer.NewShop ||
            !book.PaidDaysByShop.ContainsKey(transfer.PriorShop) || !book.PaidDaysByShop.ContainsKey(transfer.NewShop) ||
            transfer.PriorTile != shops[transfer.PriorShop] || transfer.NewTile != shops[transfer.NewShop] ||
            transfer.PriorShelf < 0 || transfer.PriorFreeCash < 0 || transfer.PriorShelf > 0 && transfer.PriorFreeCash >= MarketDailyFee ||
            transfer.NewShelf < 1 || transfer.NewFreeCash < MarketDailyFee || transfer.FeeCents != MarketDailyFee))
            throw new InvalidDataException("The concession transfer lacks a vacant counter and a funded bidder.");
    }
}
