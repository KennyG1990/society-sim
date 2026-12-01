namespace Brickward.CombinedLoad;

public sealed record CivicOrder(int District, string Service, int Units, int AwardTick, long Fee);
public sealed record CivicExample(int ResidentId, int District, int Place, int Tick, string Kind,
    long ReceiptId, int Units, long Cents);

public sealed class CivicDistrict
{
    public int Residents { get; set; }
    public int OccupiedHomeTiles { get; set; }
    public long RefuseGenerated { get; set; }
    public long RefuseCollected { get; set; }
    public long RefuseBooked { get; set; }
    public long HousingWear { get; set; }
    public long Repairs { get; set; }
    public long RepairsBooked { get; set; }
    public long ClosedVisits { get; set; }
    public long DisturbedNights { get; set; }
    public long TaxReceipts { get; set; }
    public long CompletedWages { get; set; }
    public long SanitationShifts { get; set; }
    public long MaintenanceShifts { get; set; }
}

public sealed class CivicState
{
    public string Policy { get; set; } = "balanced";
    public long Treasury { get; set; }
    public long Taxes { get; set; }
    public long ContractsPaid { get; set; }
    public int EnabledAt { get; set; }
    public long PurchasesAtStart { get; set; }
    public int LastOpeningDay { get; set; } = -1;
    public CivicDistrict[] Districts { get; set; } = [];
    public CivicOrder?[] Orders { get; set; } = [];
    public Dictionary<string,CivicExample> Examples { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const string Sanitation = "sanitation", Housing = "housing", Balanced = "balanced";
    private const int CollectionCapacity = 32, RepairCapacity = 20;

    public void EnableCivic(string policy)
    {
        if (Town == null || Town.Civic != null)
            throw new InvalidOperationException("Enable municipal services once in an initialized town.");
        if (hasPartialAdvance) throw new InvalidOperationException("Complete the current minute before opening municipal accounts.");
        CheckCivicPolicy(policy);
        var civic = new CivicState { Policy = policy, EnabledAt = tick, PurchasesAtStart = purchases,
            LastOpeningDay = LastMunicipalOpening(tick), Orders = new CivicOrder?[residents.Length],
            Districts = Enumerable.Range(0, DistrictCount).Select(_ => new CivicDistrict()).ToArray() };
        var occupied = new HashSet<int>();
        foreach (var p in residents)
        {
            var district = civic.Districts[DistrictOfTile(p.Home)];
            district.Residents++;
            if (occupied.Add(p.Home)) district.OccupiedHomeTiles++;
        }
        Town.Civic = civic;
    }

    private static void CheckCivicPolicy(string policy)
    {
        if (policy is not (Balanced or Sanitation or Housing))
            throw new ArgumentException("Choose balanced, sanitation or housing municipal priorities.");
    }

    private static int LastMunicipalOpening(int time) =>
        time / DayMinutes - (time % DayMinutes < CareStart ? 1 : 0);

    public void SetCivicPolicy(string policy)
    {
        CheckCivicPolicy(policy);
        if (Government?.Binding == true) throw new InvalidOperationException("The resident mandate controls service priorities.");
        var c = Town?.Civic ?? throw new InvalidOperationException("This town has no municipal service accounts.");
        c.Policy = policy;
    }

    private void CivicOpenDay()
    {
        if (Town.Civic is not {} c) return;
        int day = tick / DayMinutes;
        if (day <= c.LastOpeningDay) throw new InvalidOperationException("Municipal opening repeated.");
        foreach (var ward in c.Districts)
        {
            // Wear reflects both occupied buildings and crowding, with fractional daily
            // work carried across dates so sparsely occupied districts are represented.
            long load = 2L * ward.Residents + ward.OccupiedHomeTiles;
            ward.HousingWear += (day + 1L) * load / 12 - day * load / 12;
        }
        c.LastOpeningDay = day;
        CountGovernment();
    }

    private void CivicObserve(CityEvent receipt)
    {
        ObserveCivicExperience(receipt);
        if (Town.Civic is not {} c || receipt.Kind != "purchase") return;
        int place = residents[receipt.ResidentId - 1].Place;
        c.Districts[DistrictOfTile(place)].RefuseGenerated++;
    }

    private void CivicExampleFor(int i, int district, string key, int units, long cents)
    {
        var c = Town.Civic!;
        if (c.Examples.ContainsKey(key)) return;
        var p = residents[i];
        c.Examples.Add(key, new CivicExample(p.Id, district, p.Place, tick, key, p.LastEventId, units, cents));
    }

    private bool TryCivicShift(int i)
    {
        var c = Town.Civic;
        int role = HouseholdRole(i);
        if (c == null || role is not (2 or 5 or 6 or 7) || Town.HeldWage[i] != 0 ||
            Town.TemporaryShop[i] >= 0 || c.Orders[i] != null) return false;
        int district = DistrictOfTile(residents[i].Work);
        var ward = c.Districts[district];
        long waste = ward.RefuseGenerated - ward.RefuseCollected - ward.RefuseBooked;
        long wear = ward.HousingWear - ward.Repairs - ward.RepairsBooked;
        long fee = Wage(i);
        if (fee <= 0 || c.Treasury - (Town.District?.ReservedWages ?? 0) < fee || waste + wear == 0) return false;

        // The neutral order compares crew-days of work across both queues. Explicit
        // policies get first call on finite payroll when the two queues compete.
        bool collect = waste > 0 && (wear == 0 || c.Policy == Sanitation ||
            c.Policy == Balanced && !ProtectHousingShift(i) && waste * RepairCapacity >= wear * CollectionCapacity);
        int units = (int)(collect ? Math.Min(CollectionCapacity, waste) : Math.Min(RepairCapacity, wear));
        var order = new CivicOrder(district, collect ? Sanitation : Housing, units, tick, fee);

        // Advance the contract price to the existing local employer. Its normal
        // payroll reservation immediately protects this whole sum for the named worker.
        c.Treasury -= fee;
        c.ContractsPaid += fee;
        employerCash[jobs[i].Employer] += fee;
        ReserveShift(i, 0);
        c.Orders[i] = order;
        if (collect) ward.RefuseBooked += units; else ward.RepairsBooked += units;
        Emit(i, "civic_order", $"I took district {district}'s {order.Service} order for {units} units at my workplace.");
        CivicExampleFor(i, district, "civic_order", units, fee);
        BeginTrip(i, residents[i].Work, ActionKind.ArriveWork, "I am travelling to the crew base for my district service shift.");
        return true;
    }

    private void CivicAfterWage(int i, long gross)
    {
        if (Town.Civic is not {} c) return;
        long withheld = gross / 25;
        int home = DistrictOfTile(residents[i].Home);
        if (withheld > residents[i].Cash) throw new InvalidOperationException("The settled wage cannot fund its levy.");
        residents[i] = residents[i] with { Cash = residents[i].Cash - withheld };
        c.Treasury += withheld;
        c.Taxes += withheld;
        c.Districts[home].TaxReceipts += withheld;
        FundGuardDuty();
        // This account entry points to the actual gross wage receipt.
        if (withheld != 0) CivicExampleFor(i, home, "wage_levy", 0, withheld);

        if (c.Orders[i] is not {} order) return;
        bool publicSite = order.Service is Patrol or Guard or ResearchInstall or FormParts or ReliefDuty;
        if (order.Fee != gross || !publicSite && residents[i].Place != residents[i].Work ||
            order.Service != RoutedWaste && DistrictOfTile(residents[i].Place) != order.District)
            throw new InvalidOperationException("A municipal order needs the contracted worker on site.");
        var ward = c.Districts[order.District];
        if (order.Service == RoutedWaste)
        {
            PayWasteRoute(i, order);
            ward.SanitationShifts++;
        }
        else if (order.Service == Sanitation)
        {
            ward.RefuseBooked -= order.Units;
            ward.RefuseCollected += order.Units;
            ward.SanitationShifts++;
            Emit(i, "refuse_collection", $"My crew collected {order.Units} refuse loads in district {order.District}.");
            CivicExampleFor(i, order.District, "refuse_collection", order.Units, gross);
        }
        else if (order.Service is Patrol or Guard) FinishJusticeDuty(i, order);
        else if (order.Service == ReliefDuty)
        {
            var relief = Relief!.Wards[order.District];
            relief.CompletedShifts++;
            relief.Wages += gross;
        }
        else if (order.Service == ResearchInstall) FinishResearchContract(i, order, gross);
        else if (order.Service == FormParts)
        {
            if (Industry!.Wards[order.District].Batches[^1] is not {} batch || batch.Worker != i + 1 || batch.Delivered != tick)
                throw new InvalidOperationException("Municipal parts payroll requires a completed delivery.");
        }
        else if (order.Service == Waterworks)
        {
            CompleteDistrictRepair(i, order, gross);
        }
        else
        {
            ward.RepairsBooked -= order.Units;
            ward.Repairs += order.Units;
            ward.MaintenanceShifts++;
            Emit(i, "housing_repair", $"My crew completed {order.Units} housing maintenance units in district {order.District}.");
            CivicExampleFor(i, order.District, "housing_repair", order.Units, gross);
        }
        ward.CompletedWages += gross;
        c.Orders[i] = null;
    }

    private static string RefuseClosureSummary(int shop, int district) =>
        $"I reached shop {shop} in district {district} during a refuse closure and went without groceries.";

    private bool ShopClosedForWaste(int shop)
    {
        if (Town.Civic is not {} c) return false;
        var ward = c.Districts[DistrictOfTile(shops[shop])];
        return ward.RefuseGenerated - ward.RefuseCollected > Math.Max(2, ward.Residents / 3) && (tick / 30 + shop) % 4 == 0;
    }

    private bool CivicShopBlocked(int i, int shop)
    {
        if (Town.Civic is not {} c) return false;
        int place = shops[shop], district = DistrictOfTile(place);
        var ward = c.Districts[district];
        // Backed-up loading areas restrict one half-hour in each two-hour shop
        // window, staggered across sites. Count only otherwise affordable stock.
        long price = GroceryPrice(shop);
        if (!ShopClosedForWaste(shop) || shopStock[shop] <= 0 || residents[i].Cash < price) return false;
        if (residents[i].Place != place) throw new InvalidOperationException("Shop visitor must be at the shop.");
        missedPurchases++;
        ward.ClosedVisits++;
        Town.LastStockoutReceipt[i] = 0;
        Emit(i, "waste_closure", RefuseClosureSummary(shop, district));
        CivicExampleFor(i, district, "waste_closure", 1, 0);
        return true;
    }

    private void CivicHousingRest(int i)
    {
        if (Town.Civic is not {} c) return;
        var p = residents[i];
        int district = DistrictOfTile(p.Home);
        var ward = c.Districts[district];
        if (ward.HousingWear - ward.Repairs <= Math.Max(1, ward.Residents / 4) ||
            (p.Home + tick / DayMinutes) % 3 != 0 || p.Fatigue == 100 || p.Place != p.Home) return;
        int fatigue = Math.Min(7, 100 - p.Fatigue);
        if (ProtectedHouseholdRest(i, district, fatigue)) return;
        residents[i] = p with { Fatigue = p.Fatigue + fatigue };
        ward.DisturbedNights++;
        Emit(i, "poor_housing_rest", PoorRest(district));
        WitnessNeighborRest(i, district, p.Fatigue, fatigue);
        CivicExampleFor(i, district, "poor_housing_rest", fatigue, 0);
        PostHouseholdRepair(i, district);
    }

    public object? CivicReport()
    {
        if (Town.Civic is not {} c) return null;
        var children = ChildrenByWard();
        return new { c.Policy, c.EnabledAt, c.PurchasesAtStart, c.LastOpeningDay, c.Treasury, c.Taxes, c.ContractsPaid,
            grossWagesPaid = c.Districts.Sum(w => w.CompletedWages),
            pendingWages = c.Orders.Sum(o => o?.Fee ?? 0),
            openContracts = c.Orders.Count(o => o != null),
            sanitationShifts = c.Districts.Sum(w => w.SanitationShifts),
            maintenanceShifts = c.Districts.Sum(w => w.MaintenanceShifts),
            refuseCollected = c.Districts.Sum(w => w.RefuseCollected), repairs = c.Districts.Sum(w => w.Repairs),
            closedVisits = c.Districts.Sum(w => w.ClosedVisits), disturbedNights = c.Districts.Sum(w => w.DisturbedNights),
            examples = c.Examples, districts = c.Districts.Select((w,id) => new {id, residents = w.Residents + children[id],
                w.OccupiedHomeTiles, w.RefuseGenerated, w.RefuseCollected, w.RefuseBooked, w.HousingWear,
                w.Repairs, w.RepairsBooked, w.ClosedVisits, w.DisturbedNights, w.TaxReceipts,
                w.CompletedWages, w.SanitationShifts, w.MaintenanceShifts}).ToArray() };
    }

    private void VerifyCivic()
    {
        if (Town.Civic is not {} c) return;
        int expectedOpening = LastMunicipalOpening(tick);
        if (c.Policy is not (Housing or Sanitation or Balanced) || c.Orders.Length != residents.Length ||
            c.Districts.Length != DistrictCount || c.LastOpeningDay != expectedOpening ||
            c.EnabledAt < 0 || c.EnabledAt > tick || c.PurchasesAtStart < 0 || c.PurchasesAtStart > purchases ||
            c.Taxes < 0 || c.ContractsPaid < 0 || c.Treasury < 0 ||
            c.Treasury != c.Taxes + MarketFees - c.ContractsPaid - (Town.District?.MaterialsSpent ?? 0) - (Town.District?.Needs?.PublicSpent ?? 0) - (Law?.GuardEscrow ?? 0) - NetShopAdvances)
            throw new InvalidDataException("Invalid municipal accounts or policy.");
        long availableWages = 0;
        int[] population = new int[DistrictCount];
        int[] occupiedCount = new int[DistrictCount];
        var occupied = new HashSet<int>();
        var bookings = new long[DistrictCount,2];
        for (int i = 0; i < residents.Length; i++)
        {
            int home = residents[i].Home, district = DistrictOfTile(home);
            population[district]++;
            if (occupied.Add(home)) occupiedCount[district]++;
            if (c.Orders[i] is not {} order) continue;
            if (order.Service is Patrol or Guard or ResearchInstall or FormParts or ReliefDuty)
            {
                if (order.Service == ReliefDuty) CheckReliefReservation(i, order);
                else if (order.Service == FormParts) CheckPartsReservation(i, order);
                else if (order.Service == ResearchInstall) CheckResearchReservation(i, order);
                else CheckJusticeReservation(i, order);
                availableWages += order.Fee;
                continue;
            }
            if (order.Service == RoutedWaste)
            {
                var trip = Town.District?.Waste?.Jobs.GetValueOrDefault(i) ??
                    throw new InvalidDataException("A paid waste shift needs its route.");
                if ((uint)order.District >= DistrictCount || order.Fee != Wage(i) || order.Fee != Town.HeldWage[i] ||
                    order.Units != trip.Units || order.District != trip.Ward || order.AwardTick != trip.Booked ||
                    Town.TemporaryShop[i] != -1 || Town.AssignedUnits[i] != 0)
                    throw new InvalidDataException("Invalid routed municipal reservation.");
                if (trip.Picked < 0) bookings[order.District,0] += order.Units;
                availableWages += order.Fee;
                continue;
            }
            if (order.District != DistrictOfTile(residents[i].Work) || order.Service is not (Housing or Sanitation or Waterworks) ||
                order.Service == Waterworks && (Town.District == null || order.Units != 1) ||
                order.Units < 1 || order.Units > (order.Service == Sanitation ? CollectionCapacity : RepairCapacity) ||
                order.AwardTick <= c.EnabledAt || order.AwardTick > tick || order.Fee != Wage(i) ||
                HouseholdRole(i) is not (2 or 5 or 6 or 7) ||
                Town.HeldWage[i] != order.Fee || Town.AssignedUnits[i] != 0 || Town.TemporaryShop[i] != -1 ||
                Town.Activity[i] is not ("going to work" or "working"))
                throw new InvalidDataException("Invalid municipal worker reservation.");
            if (order.Service != Waterworks) bookings[order.District,order.Service == Housing ? 1 : 0] += order.Units;
            availableWages += order.Fee;
        }
        for (int i = 0; i < DistrictCount; i++)
        {
            var w = c.Districts[i];
            long load = 2L * population[i] + occupiedCount[i];
            long physicalWear = (expectedOpening + 1L) * load / 12 - (LastMunicipalOpening(c.EnabledAt) + 1L) * load / 12;
            if (w.Residents != population[i] || w.OccupiedHomeTiles != occupiedCount[i] || w.HousingWear != physicalWear + ParcelWearCorrection(i, load) ||
                w.RefuseBooked != bookings[i,0] || w.RepairsBooked != bookings[i,1] + PrivateRepairBooked(i) ||
                w.RefuseCollected < 0 || w.Repairs < 0 || w.TaxReceipts < 0 || w.CompletedWages < 0 ||
                w.SanitationShifts < 0 || w.MaintenanceShifts < 0 || w.DisturbedNights < 0 || w.ClosedVisits < 0 ||
                w.RefuseGenerated - w.RefuseCollected < w.RefuseBooked || w.HousingWear - w.Repairs < w.RepairsBooked)
                throw new InvalidDataException("Invalid district service ledger.");
        }
        if (c.Districts.Sum(w => w.CompletedWages) + availableWages != c.ContractsPaid ||
            c.Districts.Sum(w => w.TaxReceipts) != c.Taxes ||
            c.Districts.Sum(w => w.RefuseGenerated) != purchases - c.PurchasesAtStart + (Law?.Taken ?? 0))
            throw new InvalidDataException("Municipal contracts and tax receipts do not reconcile.");
        foreach (var (key,e) in c.Examples)
            if (key != e.Kind || key is not ("civic_order" or "wage_levy" or "poor_housing_rest" or "waste_closure" or
                    "housing_repair" or "refuse_collection") || e.ResidentId < 1 || e.ResidentId > residents.Length ||
                e.Tick <= c.EnabledAt || e.Tick > tick || e.Place < 0 || e.Place >= Roads.Size * Roads.Size ||
                e.District < 0 || e.District >= DistrictCount || e.ReceiptId <= 0 || e.ReceiptId > eventId)
                throw new InvalidDataException("Invalid municipal example receipt.");
    }
}
