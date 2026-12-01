namespace Brickward.CombinedLoad;

public sealed class DistrictState
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CounterWorkState? CounterWork { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CompanyDecisionScope { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MunicipalBallot? Government { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GrocerBook[]? Grocers { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PrivateCapitalMarket? Capital { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StockServiceMarket? StockServices { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PaidCareMarket? PaidCare { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LocalTradeState? LocalTrade { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NeighborhoodMarkets? Markets { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorldPhysics? Physics { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NatureState? Nature { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TownJustice? Justice { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ResidentNeeds? Needs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CreativeLife? Creative { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorkshopOrders? Workshops { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FoodTrail?[]? FoodTrails { get; set; }
    public WaterDistrict[] Wards { get; set; } = [];
    public long ReservedWages { get; set; }
    public long MaterialsSpent { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HousingDevelopment? Housing { get; set; }
    public DistrictFreight Freight { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WasteDispatch? Waste { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FoodTradeState? FoodTrades { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GroceryWaitState? ClosureWait { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HouseholdRepairMarket? HouseholdRepairs { get; set; }
}

public sealed class WaterDistrict
{
    public int Residents { get; set; }
    public int Growers { get; set; }
    public int EngineerId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int OriginalEngineerId { get; set; }
    public int RequestedTick { get; set; } = -1;
    public int StartedTick { get; set; } = -1;
    public CivicExample? Commission { get; set; }
    public CivicExample? FirstDry { get; set; }
    public int HomeAllowance { get; set; }
    public int HomeRemaining { get; set; }
    public int FarmRemaining { get; set; }
    public long UnitsWithdrawn { get; set; }
    public long UnitsSpilled { get; set; }
    public long HouseholdNeed { get; set; }
    public long HouseholdDelivered { get; set; }
    public long FarmRequested { get; set; }
    public long FarmDelivered { get; set; }
}

public sealed partial class CitySimulation
{
    private const string Waterworks = "waterworks";
    private const int CentsPerPart = 100;
    private const int FullGardenShift = 16;
    private int[]? homeServiceOrdinal;

    // One inlet feeds each ward. Daily duty cycles are sized for its founding homes and gardens.
    // One unit supplies one resident's household allocation or one portion of produce.
    private static int Demand(WaterDistrict w) => w.Residents + FullGardenShift * w.Growers;
    private static int Cycles(WaterDistrict w) =>
        (Demand(w) + DistrictWaterPlan.PublishedCapacity - 1) / DistrictWaterPlan.PublishedCapacity;
    private static int BaseRate(int district) => 4 + district * 7 % 6;
    private static int RatedRate(int district) => Math.Max(BaseRate(district), DistrictWaterPlan.Rated(district));
    private static int SourceAllowance(int district, WaterDistrict w) =>
        Cycles(w) * (DistrictWaterPlan.PublishedCapacity - district % 3);
    private int CommissionedRate(int district)
    {
        int device = DistrictWaterPlan.Rated(district);
        if (Physics is not {} laws) return device;
        int supplyPerCycle = DistrictWaterPlan.PublishedCapacity - district % 3;
        return Math.Min(device, Math.Min(supplyPerCycle, laws.MeteredUnitsPerCycle(district)));
    }

    private int Intake(int district, WaterDistrict w, bool installed)
    {
        int rate = installed ? RatedRate(district) : BaseRate(district);
        if (Physics is {} laws) rate = Math.Min(rate, laws.MeteredUnitsPerCycle(district));
        return Math.Min(SourceAllowance(district, w), Cycles(w) * rate);
    }
    private static int HouseholdQuota(WaterDistrict w, int intake) => Demand(w) == 0 ? 0 :
        Math.Min(w.Residents, (int)((long)intake * w.Residents / Demand(w)));

    public void EnableDistrict()
    {
        if (Town?.Civic == null || Town.Supply == null || Town.Mayor != null || Town.District != null ||
            tick != 0 || hasPartialAdvance)
            throw new InvalidOperationException("District utilities require a citywide town at its founding minute.");
        var state = new DistrictState {
            FoodTrails = new FoodTrail?[ShopCount],
            Wards = Enumerable.Range(0, DistrictCount).Select(_ => new WaterDistrict()).ToArray()
        };
        Town.District = state;
        InitializeDistrictFreight();
        for (int i = 0; i < residents.Length; i++)
        {
            state.Wards[DistrictOfTile(residents[i].Home)].Residents++;
            var workplace = state.Wards[DistrictOfTile(residents[i].Work)];
            int role = HouseholdRole(i);
            if (role == 3) workplace.Growers++;
            if (role is 2 or 5 or 6 or 7 &&
                (workplace.EngineerId == 0 || Wage(i) < Wage(workplace.EngineerId - 1)))
                workplace.EngineerId = i + 1;
        }
    }

    public void EnableWorldDevelopment(bool defaultDispatch)
    {
        EnableInfill(keepVacantLots: true);
        EnableFoodTrades();
        if (defaultDispatch) SetWasteDispatch("fair");
    }

    private int[] HomeServiceOrdinals()
    {
        if (homeServiceOrdinal != null) return homeServiceOrdinal;
        int[] counts = new int[DistrictCount];
        homeServiceOrdinal = new int[residents.Length];
        for (int i = 0; i < residents.Length; i++)
            homeServiceOrdinal[i] = counts[DistrictOfTile(residents[i].Home)]++;
        return homeServiceOrdinal;
    }

    private void OpenDistrictWater()
    {
        if (Town.District is not {} d) return;
        for (int district = 0; district < d.Wards.Length; district++)
        {
            var w = d.Wards[district];
            w.UnitsSpilled += w.HomeRemaining + w.FarmRemaining;
            int intake = Intake(district, w, w.Commission != null);
            w.UnitsWithdrawn += intake;
            w.HomeAllowance = HouseholdQuota(w, intake);
            w.HomeRemaining = w.HomeAllowance;
            w.FarmRemaining = intake - w.HomeAllowance;
        }
    }

    private void DeliverDistrictWater(int start, int end)
    {
        if (Town.District is not {} d) return;
        int day = tick / DayMinutes;
        int[] ordinals = HomeServiceOrdinals();
        for (int i = start; i < end; i++)
        {
            var p = residents[i];
            int district = DistrictOfTile(p.Home);
            var w = d.Wards[district];
            w.HouseholdNeed++;
            // Rotate the first served address every day across the stable local roster.
            int rank = (ordinals[i] - day % w.Residents + w.Residents) % w.Residents;
            if (rank < w.HomeAllowance)
            {
                w.HomeRemaining--;
                w.HouseholdDelivered++;
            }
            else if (p.Place == p.Home && Town.Activity[i] is "at home" or "receiving care" or "providing care")
            {
                residents[i] = p with { Fatigue = Math.Min(100, p.Fatigue + 6) };
                // The household meter runs while people are out. Only a resident at home can witness it.
                if (w.FirstDry == null)
                {
                    Emit(i, "water_shortage", $"My home in district {district} had no mains water this morning.");
                    w.FirstDry = new CivicExample(i + 1, district, p.Home, tick, "water_shortage", residents[i].LastEventId, 0, 0);
                }
            }
        }
    }

    private int HomeWhenWaterObserved(CivicExample evidence)
    {
        return HomeAtReceipt(evidence.ResidentId, evidence.Tick, evidence.ReceiptId);
    }

    private int HomeAtReceipt(int id, int at, long receipt)
    {
        int home = residents[id - 1].Home;
        var deed = HousingPlan?.Sites.FirstOrDefault(p => p.Tile == home && p.DeedTick >= 0 &&
            (p.BuyerId == id || p.PartnerId == id));
        if (deed != null && (at < deed.DeedTick || at == deed.DeedTick && receipt < deed.DeedReceipt)) return deed.Origin;
        return home;
    }

    private int WaterForHarvest(int i, int requested)
    {
        if (Town.District is not {} d) return requested;
        int parcel = residents[i].Work;
        if (residents[i].Place != parcel || parcel != d.Freight.FarmTiles[jobs[i].Shop])
            throw new InvalidOperationException("Irrigation requires the assigned grower on their farm parcel.");
        var w = d.Wards[DistrictOfTile(parcel)];
        int delivered = Math.Min(requested, w.FarmRemaining);
        w.FarmRequested += requested;
        w.FarmRemaining -= delivered;
        w.FarmDelivered += delivered;
        return delivered;
    }

    private int WaterBid(int district)
    {
        var w = Town.District!.Wards[district];
        if (Markets == null || Needs is not {} needs || w.RequestedTick >= 0 || w.EngineerId == 0) return w.EngineerId;
        bool Available(int i) => needs.People[i].ShiftLimit >= jobs[i].DurationMinutes && needs.People[i].StaffWard < 0 &&
            (needs.Supported || CanReach(i,residents[i].Work)) && !InCustody(i) && Law?.Officer != i+1 && Law?.Guard != i+1;
        if (Available(w.EngineerId-1)) return w.EngineerId;
        int winner = 0;
        for (int i=0; i<residents.Length; i++)
            if (DistrictOfTile(residents[i].Work) == district && HouseholdRole(i) is 2 or 5 or 6 or 7 &&
                Available(i) && (winner == 0 || Wage(i) < Wage(winner-1))) winner=i+1;
        return winner;
    }

    public void DistrictCommand(string action, int district)
    {
        var d = Town?.District ?? throw new InvalidOperationException("District services are not enabled.");
        if (action != "repair" || (uint)district >= DistrictCount)
            throw new ArgumentException("Choose repair and a district from 0 through 15.");
        if (hasPartialAdvance) throw new InvalidOperationException("Finish the current minute before issuing a contract.");
        var w = d.Wards[district];
        if (w.RequestedTick >= 0 || w.EngineerId == 0)
            throw new InvalidOperationException("This district already has a waterworks order or lacks a local crew.");
        int contractor = WaterBid(district);
        if (contractor == 0) throw new InvalidOperationException("No available local engineer can work the quoted shift.");
        int i = contractor - 1;
        long fee = Wage(i);
        int materials = DistrictWaterPlan.Parts * CentsPerPart;
        var c = Town.Civic!;
        if (c.Treasury - d.ReservedWages < materials + fee)
            throw new InvalidOperationException("Uncommitted municipal receipts cannot cover these parts and payroll.");
        if (contractor != w.EngineerId)
        {
            w.OriginalEngineerId = w.EngineerId;
            w.EngineerId = contractor;
        }
        c.Treasury -= materials;
        employerCash[jobs[i].Employer] += materials;
        d.MaterialsSpent += materials;
        d.ReservedWages += fee;
        w.RequestedTick = tick;
    }

    private bool TryDistrictRepair(int i)
    {
        if (Town.District is not {} d) return false;
        int district = DistrictOfTile(residents[i].Work);
        var w = d.Wards[district];
        if (w.EngineerId != i + 1 || w.RequestedTick < 0 || w.StartedTick >= 0 ||
            Town.HeldWage[i] != 0 || Town.TemporaryShop[i] >= 0) return false;
        var c = Town.Civic!;
        long wage = Wage(i);
        if (d.ReservedWages < wage || c.Treasury < wage || c.Orders[i] != null)
            throw new InvalidOperationException("A waterworks shift is missing its protected municipal wage or free worker.");
        d.ReservedWages -= wage;
        c.Treasury -= wage;
        c.ContractsPaid += wage;
        employerCash[jobs[i].Employer] += wage;
        ReserveShift(i, 0);
        c.Orders[i] = new CivicOrder(district, Waterworks, 1, tick, wage);
        w.StartedTick = tick;
        Emit(i, "waterworks_order", $"I took the funded district {district} installation using paper {DistrictWaterPlan.Paper}.");
        BeginTrip(i, residents[i].Work, ActionKind.ArriveWork, "I am travelling to install and test the local waterworks.");
        return true;
    }

    private void CompleteDistrictRepair(int i, CivicOrder order, long gross)
    {
        var w = Town.District!.Wards[order.District];
        if (w.EngineerId != i + 1 || w.StartedTick != order.AwardTick || w.Commission != null)
            throw new InvalidOperationException("Commissioning requires the original engineer and an open work order.");
        int measured = CommissionedRate(order.District);
        Emit(i, "waterworks_test", $"I installed {DistrictWaterPlan.Paper} in district {order.District}; the field test delivered {measured} units per cycle.");
        w.Commission = new CivicExample(i + 1, order.District, residents[i].Place, tick, "waterworks_test",
            residents[i].LastEventId, measured, gross);
    }

    public object? DistrictReport()
    {
        if (Town.District is not {} d) return null;
        var children = ChildrenByWard();
        return new {
            paper = DistrictWaterPlan.Paper, author = DistrictWaterPlan.Author, reviewer = DistrictWaterPlan.Reviewer,
            publishedCapacity = DistrictWaterPlan.PublishedCapacity, parts = DistrictWaterPlan.Parts,
            treasury = Town.Civic!.Treasury, d.ReservedWages, d.MaterialsSpent,
            districts = d.Wards.Select((w,id) => {
                int bidder = WaterBid(id);
                return new {
                id, residents = w.Residents + children[id], domesticServiceAccounts = w.Residents, w.Growers,
                w.EngineerId, w.OriginalEngineerId, quotedEngineerId = bidder, cycles = Cycles(w),
                repairQuoteCents = bidder > 0 ?
                    Wage(bidder - 1) + CentsPerPart * DistrictWaterPlan.Parts : (long?)null,
                dailyDomesticGain = HouseholdQuota(w, Intake(id, w, true)) - HouseholdQuota(w, Intake(id, w, false)),
                baseCapacity = BaseRate(id), siteCapacity = DistrictWaterPlan.Rated(id),
                dailySource = SourceAllowance(id, w), w.UnitsWithdrawn, w.HouseholdNeed, w.HouseholdDelivered,
                w.FarmRequested, w.FarmDelivered, w.UnitsSpilled, available = w.HomeRemaining + w.FarmRemaining,
                unmetHousehold = w.HouseholdNeed - w.HouseholdDelivered, unmetFarm = w.FarmRequested - w.FarmDelivered,
                marketWater = Markets?.Wards[id].LicenseDays ?? 0,
                installed = w.Commission != null, workerId = w.RequestedTick < 0 ? 0 : w.EngineerId,
                supplierFirm = w.RequestedTick < 0 ? -1 : jobs[w.EngineerId - 1].Employer,
                crewBase = w.EngineerId == 0 ? -1 : residents[w.EngineerId - 1].Work, w.RequestedTick, w.StartedTick,
                completedTick = w.Commission?.Tick ?? -1, materialCents = w.RequestedTick < 0 ? 0 : CentsPerPart * DistrictWaterPlan.Parts,
                wagesCents = w.Commission?.Cents ?? 0, w.FirstDry, w.Commission
            }; }).ToArray(), freight = DistrictFreightReport(), foodTrails = d.FoodTrails?.OfType<FoodTrail>().ToArray(),
            foodTrades = FoodTradesReport(), workshopOrders = WorkshopOrderReport(), wasteRoutes = d.Waste,
            closureWait = ClosureWaitReport(), householdRepairs = HouseholdRepairReport()
        };
    }

    public object WardWaterObservation()
    {
        var d = Town.District ?? throw new InvalidOperationException("District meters are required.");
        return new { tick, wards = d.Wards.Select((w, id) => new { id, w.HouseholdNeed, w.HouseholdDelivered,
            w.FarmRequested, w.FarmDelivered }).ToArray() };
    }

    public void VerifyDistrict()
    {
        if (Town.District is not {} d) return;
        if (Town.Civic is not {} civic || civic.EnabledAt != 0 || Town.Supply == null || Town.Mayor != null ||
            d.Wards == null || d.Wards.Length != DistrictCount || d.Wards.Any(w => w == null) ||
            d.ReservedWages > civic.Treasury || d.ReservedWages < 0)
            throw new InvalidDataException("Invalid district water services or unbacked obligations.");
        VerifyFoodTrails();
        VerifyMarkets();
        VerifyLocalTrade();
        VerifyGovernment();
        VerifyPaidCare();
        VerifyVentures();
        VerifyCapital();
        VerifyWasteDispatch();
        VerifyWorkshopOrders();
        VerifyClosureWait();
        VerifyHouseholdRepairs();
        int[] growers = new int[DistrictCount], engineers = new int[DistrictCount];
        for (int i = 0; i < residents.Length; i++)
        {
            int site = DistrictOfTile(residents[i].Work);
            if (HouseholdRole(i) == 3) growers[site]++;
            if (HouseholdRole(i) is 2 or 5 or 6 or 7 && (engineers[site] == 0 || Wage(i) < Wage(engineers[site] - 1)))
                engineers[site] = i + 1;
            if (civic.Orders[i] is { Service: Waterworks } order &&
                (d.Wards[site].EngineerId != i + 1 || d.Wards[site].StartedTick != order.AwardTick || d.Wards[site].Commission != null))
                throw new InvalidDataException("Unclaimed municipal waterworks appointment.");
        }
        long reserved = 0, materials = 0, harvested = 0;
        long days = civic.LastOpeningDay + 1L;
        for (int id = 0; id < DistrictCount; id++)
        {
            var w = d.Wards[id];
            if (w == null || w.Residents != civic.Districts[id].Residents || growers[id] != w.Growers ||
                engineers[id] != (w.OriginalEngineerId > 0 ? w.OriginalEngineerId : w.EngineerId) ||
                w.OriginalEngineerId < 0 || w.OriginalEngineerId > 0 && (Markets == null || w.RequestedTick < 0 ||
                    w.OriginalEngineerId == w.EngineerId || (uint)(w.EngineerId-1) >= residents.Length ||
                    DistrictOfTile(residents[w.EngineerId-1].Work) != id || HouseholdRole(w.EngineerId-1) is not (2 or 5 or 6 or 7) ||
                    Needs == null || Needs.People[w.EngineerId-1].ShiftLimit < jobs[w.EngineerId-1].DurationMinutes) ||
                w.RequestedTick is < -1 || w.RequestedTick > tick || w.StartedTick is < -1 || w.StartedTick > tick)
                throw new InvalidDataException("Invalid waterworks roster, ward or work dates.");
            if (w.RequestedTick >= 0)
            {
                if (w.EngineerId == 0 || w.StartedTick >= 0 && w.StartedTick < w.RequestedTick)
                    throw new InvalidDataException("Waterworks order lacks a worker or predates its funding.");
                materials += CentsPerPart * DistrictWaterPlan.Parts;
                if (w.StartedTick == -1) reserved += Wage(w.EngineerId - 1);
                else if (w.Commission == null && civic.Orders[w.EngineerId - 1] is not {Service: Waterworks})
                    throw new InvalidDataException("The outstanding engineer cannot be located on the calendar.");
            }
            else if (w.StartedTick >= 0 || w.Commission != null)
                throw new InvalidDataException("Unfunded waterworks installation.");
            long installedDays = 0;
            if (w.Commission is {} e)
            {
                if (w.StartedTick < 0 || e.Kind != "waterworks_test" || e.District != id ||
                    e.ResidentId != w.EngineerId || e.ReceiptId <= 0 || e.ReceiptId > eventId ||
                    e.Tick <= w.StartedTick || e.Tick > tick || e.Place != residents[w.EngineerId - 1].Work ||
                    e.Units != CommissionedRate(id) || e.Cents != Wage(w.EngineerId - 1))
                    throw new InvalidDataException("Invalid on-site commissioning or wage receipt.");
                installedDays = civic.LastOpeningDay - LastMunicipalOpening(e.Tick);
            }
            long baseDays = days - installedDays;
            int standpipe = Intake(id, w, false), replica = Intake(id, w, true);
            int lastIntake = installedDays > 0 ? replica : standpipe;
            long household = baseDays * HouseholdQuota(w, standpipe) + installedDays * HouseholdQuota(w, replica);
            if (w.UnitsWithdrawn != baseDays * standpipe + installedDays * replica ||
                w.UnitsSpilled < 0 || w.HomeAllowance != (days == 0 ? 0 : HouseholdQuota(w, lastIntake)) ||
                w.HomeRemaining != 0 || w.FarmRemaining < 0 || w.FarmRemaining > (days == 0 ? 0 : lastIntake - w.HomeAllowance) ||
                w.HouseholdNeed != days * w.Residents || w.HouseholdDelivered != household ||
                w.FarmRequested < 0 || d.FoodTrades == null && w.FarmRequested % FullGardenShift != 0 ||
                w.FarmRequested > days * w.Growers * FullGardenShift ||
                w.FarmDelivered < 0 || w.FarmDelivered > w.FarmRequested ||
                w.UnitsWithdrawn != w.UnitsSpilled + w.HouseholdDelivered + w.FarmDelivered + w.HomeRemaining + w.FarmRemaining + (Markets?.Wards[id].LicenseDays ?? 0))
                throw new InvalidDataException("Local source, daily water allocations and metered use do not reconcile.");
            if (w.FirstDry is {} dry && (dry.Kind != "water_shortage" || dry.District != id || dry.ResidentId < 1 ||
                dry.ResidentId > residents.Length || dry.Place != HomeWhenWaterObserved(dry) || DistrictOfTile(dry.Place) != id ||
                dry.Tick < CareStart || dry.Tick > tick || dry.Tick % DayMinutes != CareStart || dry.ReceiptId <= 0 ||
                dry.ReceiptId > eventId || dry.Units != 0 || dry.Cents != 0 || w.HouseholdDelivered >= w.HouseholdNeed))
                throw new InvalidDataException("Invalid household water-shortage evidence.");
            harvested += w.FarmDelivered;
        }
        if (materials != d.MaterialsSpent || reserved != d.ReservedWages || harvested != Town.ProducedUnits)
            throw new InvalidDataException("District purchases, reserved wages or harvested food fail to balance.");
        VerifyFoodTrades();
    }
}
