namespace Brickward.CombinedLoad;

public sealed record SitterBooking(int Guardian, int Child, int Sitter, int Home, int OfferedAt,
    int Day, long Fee, int Handoff = -1)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CareRoute? Route { get; init; }
}
public sealed record CareSettlement(SitterBooking Booking, int Tick, string Outcome, long Before, long After);
public sealed class CareCustomer
{
    public int LastOfferDay { get; set; } = -1;
    public int Sitter { get; set; }
    public string LastDecision { get; set; } = "";
    public CareSettlement? LastSettlement { get; set; }
}
public sealed class PaidCareMarket
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CareCoverage? Coverage { get; set; }
    public SortedDictionary<int, CareCustomer> Customers { get; set; } = [];
    public SortedDictionary<int, SitterBooking> Bookings { get; set; } = [];
    public long Escrow { get; set; }
    public long Completed { get; set; }
    public long Refunded { get; set; }
}

public sealed partial class CitySimulation
{
    private const string NeighborCare = "providing paid neighbor care";
    private PaidCareMarket? CareMarket => Town.District?.PaidCare;
    private long CareEscrow => CareMarket?.Escrow ?? 0;
    private bool YoungDependent(int g, int day) => IsCarer(g) && Town.Social?.History is { } h &&
        h.People[g + 1].GuardianId == g + 1 && AgeInDays(h.People[g + 1], day) < AdultDays;

    public void PermitPaidCare(int guardianId)
    {
        int g = guardianId - 1, day = tick / DayMinutes;
        if (Town.District?.Housing?.Infill?.MixedSites != true || !YoungDependent(g, day))
            throw new InvalidOperationException("Paid childcare requires a shared district and a guardian living with a minor.");
        var market = Town.District.PaidCare ??= new();
        if (!market.Customers.TryAdd(guardianId, new())) return;
        if (tick % DayMinutes < CareStart) OfferCare(g, Enumerable.Range(0, residents.Length));
    }

    private bool AtCareHome(int i, int home, string activity = "at home") => residents[i].Home == home && residents[i].Place == home &&
        Town.Activity[i] == activity && Town.HeldWage[i] == 0 && !InCustody(i) && !HasCourtAppointment(i) &&
        Town.Civic!.Orders[i] == null;

    private bool HasCourtAppointment(int i) => Law?.Cases.GetValueOrDefault(i + 1) is
    { Decision.Outcome: "order", Appeared: < 0 } c && tick < c.Until;

    private bool FitForAppointment(int i, int minutes) => Needs == null ||
        Needs.People[i].StaffWard < 0 && Needs.People[i].FitDay <= tick / DayMinutes && Needs.People[i].ShiftLimit >= minutes;

    private bool CanParentWork(int g) => AtCareHome(g, residents[g].Home) && AtCareHome(g + 1, residents[g].Home) && FundedCareShift(g);

    private bool FundedCareShift(int g) => FitForAppointment(g, jobs[g].DurationMinutes) && (Needs == null || Needs.Supported || CanReach(g, residents[g].Work)) &&
        CanPay(g) && UnfilledDemand(jobs[g].Shop) > 0;

    private bool WillSit(int i, int g, int day, long fee, bool visiting = false)
    {
        if (ChildOf(i + 1) is {} child && child.With == i + 1 && (Infant(child) || IsToddler(child, day)) ||
            i == g || i == g + 1 || !AtCareHome(i, visiting ? residents[i].Home : residents[g].Home) ||
            AgeInDays(Town.Social!.History!.People[i], day) < AdultDays || HouseholdRole(i) == 1 ||
            IsCarer(i) && DueForCare(i, day) || !FitForAppointment(i, CareEnd - CareStart) ||
            Town.NextDue[i] <= day * DayMinutes + CareStart || Town.NextDue[i] >= day * DayMinutes + CareEnd ||
            CareMarket!.Bookings.ContainsKey(i + 1) || Law?.Guard == i + 1 || Law?.Officer == i + 1 ||
            Town.District!.Wards.Any(w => w.EngineerId == i + 1 && w.RequestedTick >= 0 && w.StartedTick < 0)) return false;
        return AcceptCarePay(i, fee);
    }

    private bool AcceptCarePay(int i, long fee)
    {
        bool baseOffer = CanPay(i) && FitForAppointment(i, jobs[i].DurationMinutes) &&
            (HouseholdRole(i) is not (0 or 4) || UnfilledDemand(jobs[i].Shop) > 0);
        return !baseOffer || fee >= Wage(i);
    }

    private long CareFee(int g) => Math.Min(residents[g].Cash, (Wage(g) - Wage(g) / 25) / 2);

    private void BookCare(SitterBooking b)
    {
        var market = CareMarket!;
        int g = b.Guardian - 1;
        market.Bookings.Add(b.Sitter, b);
        market.Customers[b.Guardian].Sitter = b.Sitter;
        market.Escrow += b.Fee;
        residents[g] = residents[g] with { Cash = residents[g].Cash - b.Fee };
    }

    private void OfferCare(int g, IEnumerable<int> neighbors, SortedSet<int>? declined = null)
    {
        var market = CareMarket!;
        var customer = market.Customers[g + 1];
        int day = tick / DayMinutes;
        if (customer.Sitter != 0 || declined == null && customer.LastOfferDay == day) return;
        customer.LastOfferDay = day;
        customer.LastDecision = "No funded shift and eligible care appointment at this home.";
        if (!YoungDependent(g, day) || !DueForCare(g, day) || !CanParentWork(g)) return;
        // The household offers half of its expected take-home pay, capped by its present wallet.
        long fee = CareFee(g);
        customer.LastDecision = "The household could not cover the minimum fee.";
        if (fee < OpeningPay) return;
        customer.LastDecision = "No available adult in the building accepted the offer.";
        foreach (int i in neighbors)
        {
            if (declined?.Contains(i + 1) == true || !WillSit(i, g, day, fee)) continue;
            var b = new SitterBooking(g + 1, g + 2, i + 1, residents[g].Home, tick, day, fee);
            BookCare(b);
            customer.LastDecision = "A neighbor heard the offer at home and accepted.";
            Emit(g, "childcare_offer", $"I reserved {fee} cents for resident {i + 1} to stay with resident {g + 2} this morning.");
            Emit(i, "childcare_booking", $"At our building resident {g + 1} offered me {fee} cents to watch resident {g + 2}. I accepted.");
            return;
        }
    }

    private void OpenCareOffers()
    {
        if (CareMarket is not { } market) return;
        if (market.Coverage is {} coverage)
        {
            int day = tick / DayMinutes;
            coverage.StartDay(day);
            foreach (int g in CaregiverIndices())
                if (YoungDependent(g, day) && DueForCare(g, day) && CanParentWork(g))
                    market.Customers.TryAdd(g + 1, new());
        }
        var pending = market.Customers.Where(k => k.Value.LastOfferDay != tick / DayMinutes).Select(k => k.Key - 1).ToArray();
        if (pending.Length == 0) return;
        var homes = pending.Select(g => residents[g].Home).ToHashSet();
        var neighbors = Enumerable.Range(0, residents.Length).Where(i => homes.Contains(residents[i].Home)).ToLookup(i => residents[i].Home);
        foreach (int g in pending) OfferCare(g, neighbors[residents[g].Home]);
    }

    public void WithdrawCare(int sitterId)
    {
        if (CareMarket?.Bookings.GetValueOrDefault(sitterId) is not { } b || b.Handoff >= 0)
            throw new InvalidOperationException("Only a sitter with a booking before handoff can withdraw.");
        RefundCare(b, "The sitter withdrew before handoff.");
        SeekAnotherSitter(b);
    }

    private void RefundCare(SitterBooking b, string reason)
    {
        var m = CareMarket!;
        int g = b.Guardian - 1;
        long before = residents[g].Cash;
        residents[g] = residents[g] with { Cash = before + b.Fee };
        m.Escrow -= b.Fee;
        m.Refunded++;
        m.Bookings.Remove(b.Sitter);
        var c = m.Customers[b.Guardian];
        c.Sitter = 0;
        c.LastDecision = reason;
        c.LastSettlement = new(b, tick, "refunded", before, residents[g].Cash);
        SettleFirstReplacement(c.LastSettlement);
        Emit(g, "childcare_refund", $"{reason} My {b.Fee} cents were returned.");
    }

    private bool HandoffCare(int g)
    {
        if (CareMarket?.Customers.GetValueOrDefault(g + 1) is not { Sitter: > 0 } customer) return false;
        var b = CareMarket.Bookings[customer.Sitter];
        int i = b.Sitter - 1;
        bool canHandOff = b.Home == residents[g].Home && CanParentWork(g) && AtCareHome(i, b.Home) &&
            FitForAppointment(i, CareEnd - CareStart) && !(Town.PlayerDay == b.Day && Town.PlayerFor == b.Guardian);
        bool prefersRegularPay = canHandOff && CareMarket.Coverage != null && !AcceptCarePay(i, b.Fee);
        if (!canHandOff || prefersRegularPay)
        {
            string reason = UnfilledDemand(jobs[g].Shop) <= 0 ? "The parent's stocking order was no longer available." :
                !CanPay(g) ? "The employer could no longer fund the parent's shift." :
                Town.PlayerDay == b.Day && Town.PlayerFor == b.Guardian ? "The player had already reserved this care shift." :
                !AtCareHome(i, b.Home) ? "The sitter was unavailable at the agreed home." :
                prefersRegularPay ? "The sitter withdrew because their regular work now offered more pay." :
                "The participants' presence, health or work commitments no longer permitted the handoff.";
            if (prefersRegularPay)
                Emit(i, "childcare_withdrawn", "My regular job could pay more this morning. I told the family I would pass up the care fee.");
            RefundCare(b, reason);
            if (!SeekAnotherSitter(b)) return false;
            b = CareMarket.Bookings[customer.Sitter];
            i = b.Sitter - 1;
        }
        ReserveShift(g, Math.Min(24, UnfilledDemand(jobs[g].Shop)));
        CareMarket.Bookings[b.Sitter] = b with { Handoff = tick };
        Town.Activity[i] = NeighborCare;
        Emit(i, "childcare_handoff", $"I stayed with resident {b.Child} when their guardian handed care to me.");
        Emit(g, "care_covered", $"Resident {b.Sitter} arrived for our care appointment. I could leave for my funded shift.");
        Emit(g + 1, "care_witness", $"Resident {b.Sitter} stayed here with me while my guardian went to work.");
        return true;
    }

    private bool PaidHandoff(int guardian) => CareMarket?.Customers.GetValueOrDefault(guardian) is { Sitter: > 0 } c &&
        CareMarket.Bookings[c.Sitter].Handoff >= 0;
    private bool Sitting(int index) => CareMarket?.Bookings.GetValueOrDefault(index + 1) is { Handoff: >= 0 };

    private void FinishPaidCare(int i)
    {
        var m = CareMarket!;
        var b = m.Bookings[i + 1];
        if (b.Handoff != (b.Route?.Arrival ?? b.Day * DayMinutes + CareStart) || tick != b.Day * DayMinutes + CareEnd || residents[i].Place != b.Home)
            throw new InvalidOperationException("The paid care interval was not completed at home.");
        HousingPlan?.Care?.Replies.Remove(b.Guardian);
        long before = residents[i].Cash;
        m.Escrow -= b.Fee;
        residents[i] = residents[i] with { Cash = before + b.Fee };
        RecordPaidWork(i, b.Fee, $"I earned {b.Fee} cents for covering resident {b.Child}'s morning care.");
        CivicAfterWage(i, b.Fee);
        var c = m.Customers[b.Guardian];
        c.LastSettlement = new(b, tick, "paid", before, residents[i].Cash);
        SettleFirstReplacement(c.LastSettlement);
        c.LastDecision = "The care was completed and paid.";
        c.Sitter = 0;
        m.Bookings.Remove(i + 1);
        m.Completed++;
        Emit(i, "childcare_paid", $"I stayed with resident {b.Child} until midday and received {residents[i].Cash - before} cents after levy.");
        residents[i] = residents[i] with { Hunger = Math.Min(100, residents[i].Hunger + 23) };
        StartShopping(i);
    }

    private void VerifyPaidCare()
    {
        if (CareMarket is not { } m) return;
        if (m.Coverage != null) VerifyCareCoverage(m, m.Coverage);
        VerifyContactCare(m);
        bool Valid(int id) => id > 0 && id <= residents.Length;
        if (Town.Social?.History == null || m.Escrow != m.Bookings.Values.Sum(b => b.Fee) || m.Completed < 0 || m.Refunded < 0 ||
            m.Customers.Any(p => !Valid(p.Key) || !IsCarer(p.Key - 1) || p.Value.LastOfferDay > tick / DayMinutes ||
                p.Value.Sitter != 0 && m.Bookings.GetValueOrDefault(p.Value.Sitter)?.Guardian != p.Key))
            throw new InvalidDataException("Invalid childcare accounts.");
        foreach (var (id, b) in m.Bookings)
            if (b.Sitter != id || !Valid(id) || !Valid(b.Guardian) || !Valid(b.Child) || b.Child != b.Guardian + 1 ||
                id == b.Child || id == b.Guardian || m.Customers.GetValueOrDefault(b.Guardian)?.Sitter != id ||
                b.Fee < OpeningPay || b.Day != tick / DayMinutes || b.OfferedAt > b.Day * DayMinutes + CareStart ||
                b.OfferedAt > tick || !YoungDependent(b.Guardian - 1, b.Day) ||
                (b.Handoff >= 0 ? b.Handoff != (b.Route?.Arrival ?? b.Day * DayMinutes + CareStart) || tick < b.Handoff || tick >= b.Day * DayMinutes + CareEnd ||
                    residents[id - 1].Place != b.Home || Town.Activity[id - 1] != NeighborCare : tick >= (b.Route?.Arrival ?? b.Day * DayMinutes + CareStart)))
                throw new InvalidDataException("Invalid booked sitter or care interval.");
    }
}
