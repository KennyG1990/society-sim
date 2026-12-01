namespace Brickward.CombinedLoad;

public sealed record WholesaleDelivery(int Tick, int Shop, int Employer, long Portions, long Cents,
    long BuyerBefore, long BuyerAfter, long SupplierBefore, long SupplierAfter);

public sealed class SupplyState
{
    public long[] FarmInventory { get; set; } = [];
    public long[] AvailableAtMarket { get; set; } = [];
    public long[] ReplacementOrders { get; set; } = [];
    public int[] SupplierCursor { get; set; } = [];
    public long[] RevenueByFirm { get; set; } = [];
    public long ProducedAtStart { get; set; }
    public long SoldAtStart { get; set; }
    public long Delivered { get; set; }
    public long Revenue { get; set; }
    public WholesaleDelivery? FirstDelivery { get; set; }
}

public sealed partial class CitySimulation
{
    internal bool HasCitywideSystems => Town?.Social != null || Town?.Civic != null || Town?.Culture != null || Town?.Supply != null;
    public void EnableCitywide(string policy = "balanced")
    {
        if (Town == null || Town.Supply != null || hasPartialAdvance)
            throw new InvalidOperationException("Citywide mode requires a completed, initialized town.");
        if (policy is not ("balanced" or "housing" or "sanitation"))
            throw new ArgumentException("Choose balanced, housing or sanitation.");
        // Keep existing meals, personal knowledge and scheduled obligations intact on upgrade.
        if (Town.Civic == null) EnableCivic(policy); else SetCivicPolicy(policy);
        if (Town.Social == null) InitializeSocialLife();
        if (Town.Culture == null) EnableCulture();
        PrepareLargeTownRoutes();
        Town.Supply = new SupplyState {
            ProducedAtStart = Town.ProducedUnits, SoldAtStart = stockUnitsSold,
            FarmInventory = new long[ShopCount * EmployerCount], AvailableAtMarket = new long[ShopCount],
            ReplacementOrders = new long[ShopCount], SupplierCursor = new int[ShopCount],
            RevenueByFirm = new long[EmployerCount]
        };
    }

    private void PrepareLargeTownRoutes()
    {
        if (residents.Length > 10_000 && cacheRoutes && Town.Culture != null)
            roads.PrepareSites(shops.Concat(residents.Select(r => r.Work)).Concat(Town.Culture.Venue));
    }

    private void StoreHarvest(int shop, int employer, int portions)
    {
        if (Town.Supply is not { } s) { Town.Backroom[shop] += portions; return; }
        s.FarmInventory[shop * EmployerCount + employer] += portions;
        s.AvailableAtMarket[shop] += portions;
        FillReplacementOrders(shop, s);
    }

    private void OrderReplacement(int shop, long portions, bool retailSale = false)
    {
        if (portions <= 0 || Town.Supply is not { } s) return;
        if (retailSale && CompanyPurchasing && Grocers![shop].Last != null)
        {
            Grocers[shop].SupersededReplacements += portions;
            return;
        }
        s.ReplacementOrders[shop] += portions;
        FillReplacementOrders(shop, s);
    }

    private void FillReplacementOrders(int shop, SupplyState s)
    {
        // District buyers wait for an available funded resident to physically move each load.
        if (Town.District != null) return;
        if (s.AvailableAtMarket[shop] == 0 || s.ReplacementOrders[shop] == 0) return;
        // One wholesale unit is half the local retail price, rounded down to cents.
        int price = GroceryPrice(shop) / 2;
        long spending = shopCash[shop] - Town.ShopReservedPayroll[shop];
        long demand = Math.Min(s.ReplacementOrders[shop], spending / price);
        int first = s.SupplierCursor[shop];
        for (int offset = 0; demand > 0 && offset < EmployerCount; offset++)
        {
            int employer = (first + offset) % EmployerCount;
            int lot = shop * EmployerCount + employer;
            long portions = Math.Min(demand, s.FarmInventory[lot]);
            if (portions == 0) continue;
            long value = portions * price;
            long buyer = shopCash[shop], seller = employerCash[employer];
            shopCash[shop] -= value;
            employerCash[employer] += value;
            s.FarmInventory[lot] -= portions;
            s.AvailableAtMarket[shop] -= portions;
            s.ReplacementOrders[shop] -= portions;
            Town.Backroom[shop] += portions;
            s.Delivered += portions;
            s.Revenue += value;
            s.RevenueByFirm[employer] += value;
            s.SupplierCursor[shop] = (employer + 1) % EmployerCount;
            s.FirstDelivery ??= new WholesaleDelivery(tick, shop, employer, portions, value,
                buyer, shopCash[shop], seller, employerCash[employer]);
            demand -= portions;
        }
    }

    private void VerifyCitywide()
    {
        var t = Town;
        if (t.EmployerServices != null) VerifyEmployerServices();
        if (t.Social != null) ValidateSocialLife();
        if (t.Civic != null) VerifyCivic();
        if (t.Culture != null) VerifyCulture();
        if (t.FoodPickup != null) VerifyFoodPickup();
        if (t.Supply is not { } s) return;
        VerifyGrocers();
        long revised = Grocers?.Sum(b => b.Added - b.Withdrawn - b.SupersededReplacements) ?? 0;
        VerifyDistrictFreight();
        long undelivered = t.District?.Freight.OutstandingPortions ?? 0;
        undelivered-=(Exchange?.PortionsBought??0)-(Exchange?.PortionsDelivered??0);
        if (t.Social == null || t.Civic == null || t.Culture == null ||
            s.FarmInventory.Length != ShopCount * EmployerCount || s.AvailableAtMarket.Length != ShopCount ||
            s.ReplacementOrders.Length != ShopCount || s.SupplierCursor.Length != ShopCount ||
            s.RevenueByFirm.Length != EmployerCount || s.RevenueByFirm.Any(n => n < 0) ||
            s.SupplierCursor.Any(i => (uint)i >= EmployerCount) || s.ReplacementOrders.Any(n => n < 0) ||
            s.FarmInventory.Any(n => n < 0) || s.Delivered < 0 || s.Revenue < 0 ||
            s.Revenue != s.RevenueByFirm.Sum() ||
            t.ProducedUnits - s.ProducedAtStart != s.Delivered + s.AvailableAtMarket.Sum() + undelivered ||
            stockUnitsSold - s.SoldAtStart + (Law?.Taken ?? 0) + MissingVehiclePortions + revised != s.Delivered + s.ReplacementOrders.Sum() + undelivered+(Exchange?.PortionsBought??0))
            throw new InvalidDataException("Wholesale balances, deliveries or replacement orders disagree.");
        for (int shop = 0; shop < ShopCount; shop++)
        {
            long stock = 0;
            for (int seller = 0; seller < EmployerCount; seller++)
                stock += s.FarmInventory[shop * EmployerCount + seller];
            if (stock != s.AvailableAtMarket[shop])
                throw new InvalidDataException("Market stock disagrees with producer-owned lots.");
        }
    }

    public object? SupplyReport() => Town.Supply is not { } s ? null : new {
        unitsDelivered = s.Delivered, supplierRevenueCents = s.Revenue, firmsPaid = s.RevenueByFirm.Count(v => v > 0),
        producerStock = s.AvailableAtMarket.Sum(), pendingPurchases = s.ReplacementOrders.Sum(), s.FirstDelivery
    };

    // Stocks and wellbeing are current at the sample minute. Flows are cumulative since adoption.
    public object CitywideObservation()
    {
        var t = Town;
        var s = t.Supply!;
        return new { tick, population = TownPopulation, hungry = residents.Count(p => p.Hunger >= 55) + (Families?.Children.Count(c => !IsDeceased(c.Id) && c.Hunger >= 55) ?? 0),
            hungryAtMaximum = residents.Count(p => p.Hunger == 100) + (Families?.Children.Count(c => !IsDeceased(c.Id) && c.Hunger == 100) ?? 0), tired = residents.Count(p => p.Fatigue >= 70),
            seenInDetail = t.VisitsByResident.Count(n => n > 0) + (Families?.Children.Count(c => c.DetailVisits > 0) ?? 0), detailedNow = t.ActiveIds.Length,
            shelves = shopStock.Sum(), backroom = t.Backroom.Sum(), onFarms = s.AvailableAtMarket.Sum(),
            totalCashCents = residents.Sum(p => p.Cash) + employerCash.Sum() + shopCash.Sum() + t.Civic!.Treasury + (Law?.GuardEscrow ?? 0) + (HousingPlan?.Escrow ?? 0) + HouseholdRepairEscrow + CareEscrow + VentureCash + PrivateLenderCash,
            employerBalancesCents = employerCash.Sum(), firmsWithAvailableCash = employerCash.Where((cash, i) => cash > t.ReservedPayroll[i]).Count(),
            grossWagesCents = wagesCents, supplierReceiptsCents = s.Revenue,
            purchases, missedPurchases, stockUnitsSold, shiftsPaid, t.UnfundedShifts, t.ProducedUnits, s.Delivered,
            householdMealsShared = t.Social!.Shared, careShifts = t.HouseholdCare,
            mealsAtPickup = t.FoodPickup?.Consumed ?? 0, stolenMeals = Law?.Taken ?? 0,
            civicWagesAdvanced = t.Civic.ContractsPaid, refuseCollected = t.Civic.Districts.Sum(d => d.RefuseCollected),
            housingRepaired = t.Civic.Districts.Sum(d => d.Repairs), plazaVisits = t.Culture!.Visits.Sum(),
            practicesLearned = t.Culture.Lessons.Sum()
        };
    }
}
