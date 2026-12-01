namespace Brickward.CombinedLoad;

public sealed record HouseholdRepairOrder(int Ward, int PayerId, int Home, int Shop, long WalletBefore, int PostedAt,
    CityEvent Need, CityEvent Offer, int WorkerId = 0, int Firm = -1, int BookedAt = -1, int ArrivedAt = -1,
    CityEvent? Booking = null, CityEvent? Arrival = null);
public sealed record HouseholdRepairPayment(HouseholdRepairOrder Job, int PaidAt, int QuoteCents, int GrossWageCents,
    int LevyCents, int MarginCents, long FirmBefore, long FirmAfter, long WorkerBefore, long WorkerAfter,
    long WardRepairsBefore, long WardRepairsAfter, CityEvent Wage, CityEvent Buyer, CityEvent Finished);
public sealed record RoofRepair(int Home, int Ward, int PayerId, int WorkerId, int Firm, int PaidAt, CityEvent Completion);
public sealed record RoofRest(int ResidentId, int Home, int Ward, int Tick, int FatigueBefore, int FatigueAfter,
    int AvoidedFatigue, RoofRepair Repair, CityEvent Witness);
public sealed class HouseholdRepairMarket
{
    public bool Enabled { get; set; }
    public int EnabledAt { get; set; }
    // One advertised or active appointment per ward. A slot owns one reserved unit of existing deterioration.
    public HouseholdRepairOrder?[] Slots { get; set; } = [];
    public long[] UnitsByWard { get; set; } = [];
    public long Posted { get; set; }
    public long Expired { get; set; }
    public long EscrowCents { get; set; }
    public HouseholdRepairPayment? FirstCompleted { get; set; }
    public SortedDictionary<int, RoofRepair> LastRepairByBuilding { get; set; } = [];
    public SortedDictionary<int, int> LastProtectedDay { get; set; } = [];
    public long ProtectedRests { get; set; }
    public RoofRest? FirstProtectedRest { get; set; }
    public RoofRest? FirstExposedNeighbor { get; set; }
}

public sealed partial class CitySimulation
{
    private const int CallMinutes = 20, CallHourlyRate = 1500, CallWage = CallMinutes * CallHourlyRate / 60,
        CallMargin = 50, CallPrice = CallWage + CallMargin, CallLevy = CallWage / 25;
    private const string GoingToRepairHome = "travelling to a household repair", RepairingHome = "repairing a resident's home";
    private long HouseholdRepairEscrow => Town.District?.HouseholdRepairs?.EscrowCents ?? 0;
    private static string PoorRest(int ward) => $"I woke tired at home. Housing repairs in district {ward} are overdue.";
    private static string CallOffer(int tile, long wallet, long need) =>
        $"After losing sleep (my record {need}), I put {CallPrice} cents from my {wallet}-cent wallet in escrow for one repair at my home, tile {tile}.";
    private static string CallBooking(HouseholdRepairOrder job, int firm) =>
        $"Firm {firm} booked me to do one repair for resident {job.PayerId} at home tile {job.Home} for {CallWage} cents.";
    private static string CallArrival(HouseholdRepairOrder job) =>
        $"I reached resident {job.PayerId}'s home at tile {job.Home} for the repair.";
    private static string CallFinish(HouseholdRepairOrder job) =>
        $"I repaired one unit at home tile {job.Home} for resident {job.PayerId}. Firm {job.Firm} paid my {CallWage}-cent gross wage.";
    private static string CallPaid(HouseholdRepairOrder job) =>
        $"Firm {job.Firm} reported that resident {job.WorkerId} completed my repair at tile {job.Home}. My {CallPrice}-cent deposit paid the bill.";
    private static bool UnderRoofWarranty(RoofRepair roof, int when) =>
        when >= roof.PaidAt && when / DayMinutes <= roof.PaidAt / DayMinutes + 3;
    // The morning an invoice is settled, the resident has already slept. The first
    // otherwise-disturbed night this repair can improve ends on the following date.
    private static bool CoversNight(RoofRepair roof, int when) =>
        when / DayMinutes > roof.PaidAt / DayMinutes && UnderRoofWarranty(roof, when);
    private static long RepairOfferExpiry(int posted) => ((long)posted / DayMinutes + 1) * DayMinutes + CareStart;
    private static string ProtectedRestSummary(RoofRepair roof) =>
        $"I slept under the repaired roof at tile {roof.Home}. Its repair on day {roof.PaidAt / DayMinutes} spared me the disruption in district {roof.Ward}.";

    private bool ProtectedHouseholdRest(int i, int district, int fatigue)
    {
        if (Town.District?.HouseholdRepairs is not {} m) return false;
        var p = residents[i];
        if (!m.LastRepairByBuilding.TryGetValue(p.Home, out var roof) || !CoversNight(roof, tick)) return false;
        // A market worker can try to leave before opening, then resume the same
        // morning routine after the market opens. Both appointments follow one night.
        int day = tick / DayMinutes;
        if (m.LastProtectedDay.TryGetValue(p.Id, out int last) && last == day) return true;
        m.LastProtectedDay[p.Id] = day;
        Emit(i, "household_repair_rest_saved", ProtectedRestSummary(roof));
        m.ProtectedRests++;
        m.FirstProtectedRest ??= new(p.Id, p.Home, district, tick, p.Fatigue, p.Fatigue, fatigue, roof, Town.Memories[i][^1]);
        return true;
    }

    private void WitnessNeighborRest(int i, int ward, int before, int increase)
    {
        if (Town.District?.HouseholdRepairs is not { FirstProtectedRest: {} saved, FirstExposedNeighbor: null } m ||
            saved.Ward != ward || !CoversNight(saved.Repair, tick) || saved.Home == residents[i].Home) return;
        m.FirstExposedNeighbor = new(i + 1, residents[i].Home, ward, tick, before, before + increase, 0, saved.Repair, Town.Memories[i][^1]);
    }

    public void SetHouseholdRepairs(bool enabled)
    {
        if (hasPartialAdvance || Town.District is not { Housing.Infill.MixedSites: true, FoodTrades: not null } d ||
            Town.EmployerServices == null || !HasFoodPickup)
            throw new InvalidOperationException("Household repair orders require a settled mixed-housing world.");
        if (d.HouseholdRepairs == null && enabled)
            d.HouseholdRepairs = new() { EnabledAt = tick, Slots = new HouseholdRepairOrder?[DistrictCount], UnitsByWard = new long[DistrictCount] };
        if (d.HouseholdRepairs is not {} market) return;
        market.Enabled = enabled;
        if (!enabled) RefundUnclaimedRepairs(expireOnly: false);
    }

    private int PrivateRepairBooked(int ward) =>
        Town.District?.HouseholdRepairs?.Slots is { Length: DistrictCount } slots && slots[ward] != null ? 1 : 0;

    private bool HasPendingRepairAtHome(int id) =>
        Town.District?.HouseholdRepairs?.Slots[DistrictOfTile(residents[id - 1].Home)]?.PayerId == id;

    private HouseholdRepairOrder? ActiveHouseholdRepair(int i)
    {
        if (Town.District?.HouseholdRepairs is not {} m) return null;
        var job = m.Slots[DistrictOfTile(residents[i].Work)];
        return job?.WorkerId == i + 1 ? job : null;
    }

    private void PostHouseholdRepair(int i, int district)
    {
        if (Town.District?.HouseholdRepairs is not { Enabled: true } market || market.Slots[district] != null) return;
        var person = residents[i];
        var ward = Town.Civic!.Districts[district];
        int shop = Town.GroceryShop[i];
        if (ward.HousingWear - ward.Repairs - ward.RepairsBooked < 1 || person.Cash < CallPrice + 6 * GroceryPrice(shop) ||
            market.LastRepairByBuilding.TryGetValue(person.Home, out var previous) && UnderRoofWarranty(previous, tick)) return;
        var need = Town.Memories[i][^1];
        if (need.ResidentId != person.Id || need.Tick != tick || need.Kind != "poor_housing_rest" || person.Place != person.Home)
            throw new InvalidOperationException("A resident must witness poor rest at this address before commissioning repairs.");
        residents[i] = person with { Cash = person.Cash - CallPrice };
        market.EscrowCents += CallPrice;
        ward.RepairsBooked++;
        Emit(i, "household_repair_offer", CallOffer(person.Home, person.Cash, need.Id));
        market.Slots[district] = new(district, person.Id, person.Home, shop, person.Cash, tick, need, Town.Memories[i][^1]);
        market.Posted++;
    }

    private void RefundUnclaimedRepairs(bool expireOnly)
    {
        if (Town.District?.HouseholdRepairs is not {} market) return;
        foreach (var job in market.Slots)
        {
            if (job is not { WorkerId: 0 } || expireOnly && tick < RepairOfferExpiry(job.PostedAt)) continue;
            int i = job.PayerId - 1;
            residents[i] = residents[i] with { Cash = residents[i].Cash + CallPrice };
            market.EscrowCents -= CallPrice;
            Town.Civic!.Districts[job.Ward].RepairsBooked--;
            market.Slots[job.Ward] = null;
            market.Expired++;
            Emit(i, "household_repair_refund", $"My unclaimed repair deposit of {CallPrice} cents for tile {job.Home} was returned.");
        }
    }

    private bool TryHouseholdRepair(int i)
    {
        if (Town.District?.HouseholdRepairs is not { Enabled: true } market || !IsWorkshopRole(i) ||
            Town.HeldWage[i] != 0 || Town.TemporaryShop[i] != -1 || Town.Civic!.Orders[i] != null) return false;
        int ward = DistrictOfTile(residents[i].Work);
        if (market.Slots[ward] is not { WorkerId: 0 } offer || tick >= RepairOfferExpiry(offer.PostedAt) || offer.PayerId == i + 1 ||
            residents[i].Home == offer.Home || residents[i].Place != residents[i].Home) return false;
        if (Needs is { Supported: false } && !CanReach(i, offer.Home)) return false;
        int firm = jobs[i].Employer;
        Emit(i, "household_repair_booking", CallBooking(offer, firm));
        market.Slots[ward] = offer with { WorkerId = i + 1, Firm = firm, BookedAt = tick, Booking = Town.Memories[i][^1] };
        BeginTrip(i, offer.Home, ActionKind.HouseholdRepairSite, "I am heading to my customer's home to do their repair.");
        return true;
    }

    private (string, int) HouseholdRepairSchedule(string kind, int i)
    {
        var job = ActiveHouseholdRepair(i) ?? throw new InvalidDataException("A repair worker needs an active household order.");
        return kind switch {
            "HouseholdRepairSite" when job.ArrivedAt == -1 => (GoingToRepairHome, job.Home),
            "HouseholdRepairFinish" when job.ArrivedAt >= 0 => (RepairingHome, -1),
            _ => throw new InvalidDataException("Household repair travel and work stages disagree.")
        };
    }

    private bool RunHouseholdRepair(ScheduledAction a)
    {
        if (a.Kind is not (ActionKind.HouseholdRepairSite or ActionKind.HouseholdRepairFinish)) return false;
        int i = a.Index;
        var market = Town.District!.HouseholdRepairs!;
        var job = ActiveHouseholdRepair(i) ?? throw new InvalidDataException("The worker has no accepted household repair.");
        if (a.Kind == ActionKind.HouseholdRepairSite)
        {
            EndTrip(i, job.Home, "I reached the address on the household repair order.");
            Emit(i, "household_repair_arrival", CallArrival(job));
            market.Slots[job.Ward] = job with { ArrivedAt = tick, Arrival = Town.Memories[i][^1] };
            Enqueue(ActionKind.HouseholdRepairFinish, i, checked(tick + CallMinutes));
            return true;
        }
        var ward = Town.Civic!.Districts[job.Ward];
        if (job.ArrivedAt < 0 || tick != job.ArrivedAt + CallMinutes || residents[i].Place != job.Home ||
            residents[job.PayerId - 1].Home != job.Home || ward.RepairsBooked < 1 || market.EscrowCents < CallPrice)
            throw new InvalidDataException("The paid repair requires the attended home, reserved wear and customer deposit.");
        long firmBefore = employerCash[job.Firm], workerBefore = residents[i].Cash, repairsBefore = ward.Repairs;
        market.EscrowCents -= CallPrice;
        employerCash[job.Firm] += CallPrice;
        PayShift(i, jobs[i] with { DurationMinutes = CallMinutes, WagePerHour = CallHourlyRate }, worksite: job.Home,
            hungerCost: 2, fatigueCost: 1);
        var wage = Town.Memories[i][^1];
        CivicAfterWage(i, CallWage);
        ward.RepairsBooked--;
        ward.Repairs++;
        market.UnitsByWard[job.Ward]++;
        Emit(i, "household_repair_finished", CallFinish(job));
        var finished = Town.Memories[i][^1];
        Emit(job.PayerId - 1, "household_repair_paid", CallPaid(job));
        var buyer = Town.Memories[job.PayerId - 1][^1];
        market.LastRepairByBuilding[job.Home] = new(job.Home, job.Ward, job.PayerId, job.WorkerId, job.Firm, tick, finished);
        market.FirstCompleted ??= new(job, tick, CallPrice, CallWage, CallLevy, CallMargin, firmBefore, employerCash[job.Firm],
            workerBefore, residents[i].Cash, repairsBefore, ward.Repairs, wage, buyer, finished);
        market.Slots[job.Ward] = null;
        StartShopping(i);
        return true;
    }

    private IEnumerable<CityEvent> PersonalRepairReceipts(int id)
    {
        if (Town.District?.HouseholdRepairs is not {} market) yield break;
        var active = market.Slots.Where(o => o != null).Select(o => o!);
        if (market.FirstCompleted is {} first)
        {
            active = active.Append(first.Job);
            if (first.Job.PayerId == id) yield return first.Buyer;
            if (first.Job.WorkerId == id) { yield return first.Wage; yield return first.Finished; }
        }
        if (market.FirstProtectedRest?.ResidentId == id) yield return market.FirstProtectedRest.Witness;
        if (market.FirstExposedNeighbor?.ResidentId == id) yield return market.FirstExposedNeighbor.Witness;
        foreach (var job in active)
        {
            if (job.PayerId == id) { yield return job.Need; yield return job.Offer; }
            if (job.WorkerId == id && job.Booking is {} booked) yield return booked;
            if (job.WorkerId == id && job.Arrival is {} arrived) yield return arrived;
        }
    }

    private object HouseholdRepairReport()
    {
        var m = Town.District?.HouseholdRepairs;
        long done = m?.UnitsByWard.Sum() ?? 0;
        var current = m?.Slots.Where(j => j != null).Select(j => new { job = j,
            nextDue = j!.WorkerId == 0 ? (int?)null : Town.NextDue[j.WorkerId - 1] }).ToArray();
        return new { enabled = m?.Enabled ?? false, posted = m?.Posted ?? 0, expired = m?.Expired ?? 0, completed = done,
            pendingOffers = m?.Slots.Count(j => j is { WorkerId: 0 }) ?? 0, activeJobs = m?.Slots.Count(j => j is { WorkerId: > 0 }) ?? 0,
            escrowCents = HouseholdRepairEscrow, grossWagesCents = done * CallWage, contractorReceiptsCents = done * CallPrice,
            marginCents = done * CallMargin, unitsRepaired = done, unitsByWard = m?.UnitsByWard, firstCompleted = m?.FirstCompleted, current,
            protectedRests = m?.ProtectedRests ?? 0, firstProtectedRest = m?.FirstProtectedRest, firstExposedNeighbor = m?.FirstExposedNeighbor };
    }
}
