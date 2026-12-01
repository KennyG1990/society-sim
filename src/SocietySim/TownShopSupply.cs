namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private long MissedPortions(int shop, int day)
    {
        if (day < 0) return 0;
        int slot = day % 2 * ShopCount + shop;
        return Town.ShortageDay[slot] == day ? Town.ShortagePortions[slot] : 0;
    }

    // Administrative inspection of the accounts and physical lots. No booking or payment occurs here.
    public object ShopSupplyReport()
    {
        if (Town?.District is not {} district || Town.Supply is not {} supply)
            throw new InvalidOperationException("Select a district with paid food freight.");
        var sites = Enumerable.Range(0, ShopCount).Select(shop =>
        {
            long free = shopCash[shop] - Town.ShopReservedPayroll[shop];
            var quote = FreightQuote(shop, free);
            var financed = FreightQuote(shop, FreightFee + CartCapacity * (long)(GroceryPrice(shop) / 2));
            return new {
                shop, tile = shops[shop], ward = DistrictOfTile(shops[shop]),
                shelf = shopStock[shop], target = Town.Targets[shop], backroom = Town.Backroom[shop],
                reservedStock = Town.Reserved[shop], stockable = UnfilledDemand(shop),
                tillCents = shopCash[shop], wageReserveCents = Town.ShopReservedPayroll[shop], freeCents = free,
                previousDayMissedPortions = MissedPortions(shop, tick / DayMinutes - 1),
                todayMissedPortions = MissedPortions(shop, tick / DayMinutes),
                outstandingOrder = supply.ReplacementOrders[shop], farmPortions = supply.AvailableAtMarket[shop],
                quotedSupplier = quote?.Supplier, quotedPortions = quote?.Portions, wholesaleCents = quote?.Price,
                withFundingSupplier = financed?.Supplier, withFundingPortions = financed?.Portions,
                withFundingCostCents = financed?.Price + FreightFee,
                localTrade = LocalTrade?.Sites.GetValueOrDefault(shop),
                companyStock = Grocers?[shop],
                consignments = district.Freight.Jobs.Where(x => x.Value.Shop == shop).Select(x => new {
                    worker = x.Key + 1, supplier = x.Value.Supplier, portions = x.Value.Portions,
                    booked = x.Value.BookedAt, pickedUp = x.Value.PickedUpAt, due = x.Value.DropoffDue })
            };
        }).ToArray();
        return new { tick, companyMode = Grocers == null ? "legacy" : district.CompanyDecisionScope ?? "managed", shops = sites };
    }
}
