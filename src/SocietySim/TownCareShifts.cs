namespace Brickward.CombinedLoad;

public sealed record MissedCareShift(int Resident, int Child, int Employer, int Shop, int Day, int MissedAt,
    long MorningGross, long MorningPortions, CityEvent Care);
public sealed record LaterBooking(MissedCareShift Miss, int OfferedAt, int Arrival, int Minutes, long Portions,
    long Gross, TimeAtCounter Time);
public sealed record LaterSettlement(LaterBooking Booking, int FinishedAt, long WageReceipt, long WalletBefore,
    long WalletAfter, long FirmBefore, long FirmAfter, long BackBefore, long BackAfter, long ShelfBefore, long ShelfAfter);
public sealed record LaterRefusal(MissedCareShift Miss, CityEvent Decision);
public sealed class CareShiftPolicy
{
    public required bool Rebook { get; init; }
    public SortedDictionary<int, MissedCareShift> AwaitNoon { get; set; } = [];
    public SortedDictionary<int, LaterBooking> Working { get; set; } = [];
    public SortedDictionary<string, long> Passed { get; set; } = [];
    public SortedDictionary<string, LaterRefusal> FirstRefusals { get; set; } = [];
    public long Missed { get; set; }
    public long Paid { get; set; }
    public long GrossCents { get; set; }
    public long Stocked { get; set; }
    public LaterSettlement? FirstPayment { get; set; }
}

public sealed partial class CitySimulation
{
    private CareShiftPolicy? CareShifts => CounterWork?.OffDuty?.Evening?.CareShifts;
    private LaterBooking? LaterShift(int i) => CareShifts?.Working.GetValueOrDefault(i + 1);

    public void EnableCareShifts(string mode)
    {
        if (mode is not ("fixed" or "rebook") || !MixedHousing || Town.Social?.History == null)
            throw new ArgumentException("Choose --care-shifts fixed or rebook in a shared district with household history.");
        AllowCounterWork("calendar");
        var calendarWork = CounterWork!.OffDuty!.Evening!;
        if (calendarWork.CareShifts is {} existing && existing.Rebook != (mode == "rebook"))
            throw new ArgumentException("Restore the original slot to change --care-shifts.");
        calendarWork.CareShifts ??= new() { Rebook = mode == "rebook" };
    }

    private void NoteMissedShift(int i)
    {
        int day = tick / DayMinutes;
        if (CareShifts is not {} policy || !YoungDependent(i, day) ||
            !AtCareHome(i, residents[i].Home, "providing care") || !FundedCareShift(i)) return;
        var care = Town.Memories[i].LastOrDefault(e => e.Kind == "care" && e.Tick == day * DayMinutes + CareStart);
        if (care.Id == 0) return;
        var job = jobs[i];
        policy.AwaitNoon.Add(i + 1, new(i + 1, i + 2, job.Employer, job.Shop, day, tick, Wage(i),
            Math.Min(CartCapacity, UnfilledDemand(job.Shop)), care));
        policy.Missed++;
    }

    private static int StockMinutes(long portions) => checked((int)((portions * OpeningShiftMinutes + CartCapacity - 1) / CartCapacity));

    private bool TryLaterShift(int i)
    {
        if (CareShifts is not {} policy || !policy.AwaitNoon.Remove(i + 1, out var miss)) return false;
        bool Pass(string reason, string? message = null)
        {
            policy.Passed[reason] = policy.Passed.GetValueOrDefault(reason) + 1;
            if (message != null)
            {
                Emit(i, "later_shift_passed", message);
                if (!policy.FirstRefusals.ContainsKey(reason))
                    policy.FirstRefusals.Add(reason, new(miss, Town.Memories[i][^1]));
            }
            return false;
        }
        if (!policy.Rebook) return Pass("fixedRoster");
        int shop = miss.Shop;
        long units = Math.Min(miss.MorningPortions, UnfilledDemand(shop));
        if (units == 0 || ShopClosedForWaste(shop)) return Pass("noOpenWork", "My employer had no open stocking work for me after care.");
        if (!AtCareHome(i, residents[i].Home, "providing care") || GuardBooking(i) ||
            OrderReturnShop(i) is int other && other != shop) return Pass("otherCommitment", "I already had another commitment when my care shift ended.");
        var time = TimeForCounter(i, shop);
        if (time?.Morning == null || time.Care != CareEnd - CareStart) return Pass("unobservedCare");
        bool needsConnection = Needs != null && !CanReach(i, shops[shop]);
        if (!FitForAppointment(i, 1) || needsConnection && Needs!.Supported == false)
            return Pass("healthOrAccess", "I could not take the trip and stocking work today.");
        var person = residents[i];
        if (person.Fatigue >= 75 && person.Cash >= 2L * GroceryPrice(shop))
            return Pass("fatigue", "I was tired after caring this morning and could afford to pass up the extra pay.");
        if (PrefersFreeTime(i, shop, time))
            return Pass("leisure", "After caring this morning, I wanted the rest of the day for myself.");
        // Outbound and return use the same town roads. The worker can shop at the worksite.
        long travel = 2L * time.HomeTravel;
        long minutesAvailable = Math.Min(time.Limit - UsedMinutes(time) - travel,
            LatestHome(time.Morning) - tick % DayMinutes - travel);
        long maxUnits = Math.Max(0, minutesAvailable) * CartCapacity / OpeningShiftMinutes;
        units = Math.Min(units, maxUnits);
        if (units == 0) return Pass("timeBudget", "The shift and the trip home would leave too little time in my calendar.");
        long free = employerCash[miss.Employer] - Town.ReservedPayroll[miss.Employer];
        int minutes = StockMinutes(units);
        long gross = jobs[i].WagePerHour * (long)minutes / 60;
        while (units > 0 && (gross > free || units * GroceryPrice(shop) < gross))
        {
            units--;
            minutes = StockMinutes(units);
            gross = jobs[i].WagePerHour * (long)minutes / 60;
        }
        if (units == 0 || gross == 0) return Pass("payrollOrCost", "My employer could not offer a funded shift for the remaining goods.");
        var b = new LaterBooking(miss, tick, checked(tick + time.HomeTravel), minutes, units, gross, time);
        ReserveShift(i, units, gross);
        policy.Working.Add(i + 1, b);
        if (needsConnection)
        {
            Needs!.People[i].SupportedWorkOpportunities++;
            NeedReceipt(i, DistrictOfTile(person.Home), "travel_access", "An accessible connection let me reach my later shift.");
        }
        Emit(i, "shift_rebooked", $"After caring for resident {miss.Child}, I agreed with employer {miss.Employer} to stock {units} portions for {gross} cents at shop {shop}.");
        BeginTrip(i, person.Work, ActionKind.ArriveWork, "I left home for the stocking work my employer still needed.");
        return true;
    }

    private void FinishLaterShift(int i, LaterBooking b, long receipt, long wallet, long firm, long back, long shelf)
    {
        var p = CareShifts!;
        int shop = b.Miss.Shop;
        var paid = new LaterSettlement(b, tick, receipt, wallet, residents[i].Cash, firm, employerCash[b.Miss.Employer],
            back, Town.Backroom[shop], shelf, shopStock[shop]);
        CheckLaterSettlement(paid);
        p.Working.Remove(i + 1);
        p.Paid++;
        p.GrossCents += b.Gross;
        p.Stocked += b.Portions;
        p.FirstPayment ??= paid;
    }

    private void CheckMissedShift(MissedCareShift m)
    {
        int i = m.Resident - 1;
        if ((uint)i >= residents.Length || !IsCarer(i) || m.Child != m.Resident + 1 || m.Day < 0 ||
            m.Employer != jobs[i].Employer || m.Shop != jobs[i].Shop || m.MorningGross != Wage(i) ||
            m.MorningPortions is < 1 or > CartCapacity || m.Care.Kind != "care" || m.Care.ResidentId != m.Resident ||
            m.Care.Id <= 0 || m.Care.Id > residents[i].LastEventId || m.Care.Tick != (long)m.Day * DayMinutes + CareStart ||
            m.MissedAt < m.Care.Tick || m.MissedAt > tick || m.MissedAt >= (long)m.Day * DayMinutes + CareEnd)
            throw new InvalidDataException("Invalid missed work and care receipt.");
    }

    private void CheckLaterBooking(LaterBooking b)
    {
        var m = b.Miss;
        CheckMissedShift(m);
        int i = m.Resident - 1;
        var t = b.Time;
        if (b.OfferedAt != (long)m.Day * DayMinutes + CareEnd || b.OfferedAt > tick ||
            t.Morning == null || !ValidTimeAtCounter(t, b.OfferedAt) || !ValidMorning(t, m.Resident) ||
            t.LastEnd != b.OfferedAt || t.Care != CareEnd - CareStart || b.Portions < 1 || b.Portions > m.MorningPortions ||
            t.HomeTravel <= 0 || b.Arrival != (long)b.OfferedAt + t.HomeTravel ||
            b.Minutes != StockMinutes(b.Portions) || b.Gross < 1 || b.Gross != (long)jobs[i].WagePerHour * b.Minutes / 60 ||
            b.Gross > b.Portions * GroceryPrice(m.Shop) || UsedMinutes(t) + 2L * t.HomeTravel + b.Minutes > t.Limit ||
            CareEnd + 2L * t.HomeTravel + b.Minutes > LatestHome(t.Morning))
            throw new InvalidDataException("Invalid later shift quote or time budget.");
    }

    private void CheckLaterSettlement(LaterSettlement p)
    {
        var b = p.Booking;
        CheckLaterBooking(b);
        if (p.FinishedAt != (long)b.Arrival + b.Minutes || p.FinishedAt > tick ||
            p.WageReceipt <= b.Miss.Care.Id || p.WageReceipt > residents[b.Miss.Resident - 1].LastEventId ||
            p.WalletBefore < 0 || p.FirmAfter < 0 || p.BackAfter < 0 || p.ShelfBefore < 0 ||
            p.WalletAfter - p.WalletBefore != b.Gross - b.Gross / 25 || p.FirmBefore - p.FirmAfter != b.Gross ||
            p.BackBefore - p.BackAfter != b.Portions || p.ShelfAfter - p.ShelfBefore != b.Portions)
            throw new InvalidDataException("Invalid later shift payroll or stock settlement.");
    }

    private void CheckLaterCalendar(string kind, int i, int due)
    {
        if (CareShifts?.AwaitNoon.GetValueOrDefault(i + 1) is {} miss &&
            (kind != "TownCareDone" || due != (long)miss.Day * DayMinutes + CareEnd))
            throw new InvalidDataException("Missed shift lost the care appointment.");
        if (LaterShift(i) is not {} b) return;
        if (!(kind == "ArriveWork" && due == b.Arrival || kind == "FinishShift" && due == (long)b.Arrival + b.Minutes))
            throw new InvalidDataException("Later shift and resident appointment disagree.");
    }

    private void VerifyCareShifts()
    {
        if (CareShifts is not {} p) return;
        if (CounterWork?.OffDuty?.Evening?.UseCalendar != true || p.Missed < 0 || p.Paid < 0 ||
            p.Missed != p.AwaitNoon.Count + p.Working.Count + p.Paid + p.Passed.Values.Sum() ||
            p.Passed.Values.Any(x => x < 1) || (p.FirstPayment != null) != (p.Paid > 0) ||
            p.Stocked < p.Paid || p.Stocked > p.Paid * CartCapacity || p.GrossCents < p.Paid ||
            !p.Rebook && (p.Working.Count > 0 || p.Paid > 0 || p.Passed.Keys.Any(k => k != "fixedRoster")) ||
            p.Rebook && p.Passed.ContainsKey("fixedRoster") ||
            p.Passed.Keys.Any(k => k is not ("fixedRoster" or "unobservedCare") && !p.FirstRefusals.ContainsKey(k)))
            throw new InvalidDataException("Invalid later shift accounts.");
        foreach (var (reason, sample) in p.FirstRefusals)
        {
            CheckMissedShift(sample.Miss);
            var e = sample.Decision;
            if (!p.Passed.ContainsKey(reason) || e.Kind != "later_shift_passed" || e.ResidentId != sample.Miss.Resident ||
                e.Tick != (long)sample.Miss.Day * DayMinutes + CareEnd || e.Tick > tick ||
                e.Id <= sample.Miss.Care.Id || e.Id > residents[e.ResidentId - 1].LastEventId)
                throw new InvalidDataException("Invalid later shift refusal.");
        }
        foreach (var (id, m) in p.AwaitNoon)
        {
            CheckMissedShift(m);
            if (id != m.Resident || tick >= (long)m.Day * DayMinutes + CareEnd || Town.Activity[id - 1] != "providing care" ||
                residents[id - 1].Place != residents[id - 1].Home)
                throw new InvalidDataException("Invalid pending family care before rebooking.");
        }
        foreach (var (id, b) in p.Working)
        {
            CheckLaterBooking(b);
            int i = id - 1;
            if (id != b.Miss.Resident || Town.HeldWage[i] != b.Gross || Town.AssignedUnits[i] != b.Portions ||
                Town.TemporaryShop[i] >= 0 || residents[i].Work != shops[b.Miss.Shop] ||
                !(tick < b.Arrival && Town.Activity[i] == "going to work" && residents[i].Place == residents[i].Home ||
                  tick >= b.Arrival && tick < (long)b.Arrival + b.Minutes && Town.Activity[i] == "working" && residents[i].Place == residents[i].Work))
                throw new InvalidDataException("Later shift lacks its worker, payroll or stock.");
        }
        if (p.FirstPayment != null) CheckLaterSettlement(p.FirstPayment);
    }
}
