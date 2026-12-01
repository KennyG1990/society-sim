namespace Brickward.CombinedLoad;

public struct ResidentTimeUse
{
    public int Day { get; set; }
    public int Work { get; set; }
    public int Care { get; set; }
    public int Travel { get; set; }
    public int Appointments { get; set; }
    public int LastEnd { get; set; }
    public int? StartedAt { get; set; }
}

public sealed record TimeAtCounter(int Day, int Work, int Care, int Travel, int Appointments,
    int LastEnd, int HomeTravel, int Limit)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MorningPlan? Morning { get; init; }
}
public sealed record CounterDecision(int Resident, int Shop, int Tick, long Receipt, long DecisionReceipt, int Hunger,
    int Fatigue, long Wallet, TimeAtCounter Time);
public sealed record OffDutySettlement(CounterPayment Payment, CounterPurchase? Checkout, CityEvent? Closure = null);
public sealed class CounterChoices
{
    public long Count { get; set; }
    public required CounterDecision First { get; init; }
}
public sealed class OffDutyWork
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EveningWork? Evening { get; set; }
    public int EnabledAt { get; set; }
    public ResidentTimeUse[] People { get; set; } = [];
    public SortedDictionary<string, CounterChoices> Decisions { get; set; } = [];
    public List<OffDutySettlement> FirstShifts { get; set; } = [];
    public SortedDictionary<int, CityEvent> LastDecline { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private enum Occupation { None, Work, Care, Travel, Appointment }
    private static Occupation TimeUseFor(ActionKind kind) => kind switch {
        ActionKind.FinishShift or ActionKind.JusticeDutyFinish or ActionKind.HouseholdRepairFinish or
        ActionKind.ParcelFinish or ActionKind.DistrictPickup or ActionKind.DistrictDropoff or
        ActionKind.WastePickup or ActionKind.WasteDepot => Occupation.Work,
        ActionKind.TownCareDone or ActionKind.PaidCareFinish or ActionKind.FamilySupperFinish or ActionKind.FinishInfantCare => Occupation.Care,
        ActionKind.ArriveWork or ActionKind.ArriveShop or ActionKind.JusticeDutyArrive or
        ActionKind.HouseholdRepairSite or ActionKind.ParcelSite or ActionKind.CommunityArrive or
        ActionKind.JusticeAppear or ActionKind.CareVisitArrive or ActionKind.CareVisitReturn => Occupation.Travel,
        ActionKind.RestockWaitFinish or ActionKind.PeerCounterFinish or ActionKind.FamilyLessonFinish or ActionKind.CommunityFinish or ActionKind.TownGroceryRetry => Occupation.Appointment,
        _ => Occupation.None
    };

    private void StartFlexibleHours(CounterWorkState market)
    {
        market.OffDuty = new() { EnabledAt = tick, People = new ResidentTimeUse[residents.Length] };
        foreach (var (action, _) in calendar.UnorderedItems)
            StartDutyClock(action.Kind, action.Index);
    }

    private void StartDutyClock(ActionKind kind, int i)
    {
        if (CounterWork?.OffDuty is not {} hours) return;
        var use = TimeUseFor(kind);
        if (use == Occupation.None) return;
        ref var row = ref hours.People[i];
        if (row.StartedAt.HasValue) throw new InvalidOperationException("The resident already has a timed obligation.");
        // Household care begins at the observed handoff, before the guardian's usual departure appointment.
        int start = tick;
        if (kind is ActionKind.TownCareDone or ActionKind.PaidCareFinish)
        {
            var booking = CareMarket?.Bookings.GetValueOrDefault(i + 1);
            start = booking is { Handoff: >= 0 } ? booking.Handoff : tick / DayMinutes * DayMinutes + CareStart;
        }
        row.StartedAt = Math.Max(hours.EnabledAt, start);
    }

    private void FinishDutyClock(ActionKind kind, int i)
    {
        if (CounterWork?.OffDuty is not {} hours) return;
        var use = TimeUseFor(kind);
        if (use == Occupation.None) return;
        ref var row = ref hours.People[i];
        int start = row.StartedAt ?? throw new InvalidOperationException("A completed duty lacks a start time.");
        int day = tick / DayMinutes;
        if (row.Day != day) row = new() { Day = day };
        start = Math.Max(start, day * DayMinutes);
        if (start < row.LastEnd || start > tick) throw new InvalidOperationException("Resident time intervals overlap.");
        int elapsed = tick - start;
        switch (use)
        {
            case Occupation.Work: row.Work += elapsed; break;
            case Occupation.Travel: row.Travel += elapsed; break;
            case Occupation.Care: row.Care += elapsed; break;
            case Occupation.Appointment: row.Appointments += elapsed; break;
        }
        row.LastEnd = tick;
        row.StartedAt = null;
    }

    private TimeAtCounter? TimeForCounter(int i, int shop)
    {
        if (CounterWork?.OffDuty is not {} hours) return null;
        int day = tick / DayMinutes;
        // Do not equate hours before mid-day activation with free time.
        if (hours.EnabledAt > day * DayMinutes) return null;
        var time = hours.People[i];
        if (time.Day != day || time.LastEnd == 0 || time.StartedAt.HasValue) return null;
        return new(day, time.Work, time.Care, time.Travel, time.Appointments, time.LastEnd,
            RouteMinutes(shops[shop], residents[i].Home), Needs?.People[i].ShiftLimit ?? 600)
        { Morning = hours.Evening == null ? null : PlanForMorning(i, day + 1) };
    }

    private static long UsedMinutes(TimeAtCounter day) => (long)day.Work + day.Care + day.Travel + day.Appointments;

    public object? OffDutyReport() => CounterWork?.OffDuty is {} h ? new { h.EnabledAt, h.Decisions, h.FirstShifts } : null;
    public EveningWork? EveningWorkReport() => CounterWork?.OffDuty?.Evening;

    private void RecordCounterClosure(CounterPayment payment, CityEvent receipt)
    {
        if (CounterWork?.OffDuty?.FirstShifts is { Count: > 0 } samples && samples[^1].Payment == payment)
            samples[^1] = new(payment, null, receipt);
    }

    private void NoteCounterChoice(string reason, int i, int shop, long receipt, TimeAtCounter? time)
    {
        if (time == null) return;
        if (reason != "accepted")
        {
            string why = reason switch {
                "commitment" => "I wasn't available for this job.",
                "health" => "I was too unwell to take the shift.",
                "homeTime" => "Working another shift would get me home too late.",
                "rest" => "The job and the journey home would leave too little time at home before tomorrow.",
                "dayEnded" => "The shift and trip home would run into the next service day.",
                "dailyLimit" => $"I had already used {UsedMinutes(time)} of my {time.Limit} minutes. The job and trip home needed {OpeningShiftMinutes + time.HomeTravel} more.",
                "fatigue" => "I was tired and had enough money to pass up the wage.",
                "leisure" => "I wanted to keep the rest of the day free.",
                _ => throw new InvalidOperationException("Unknown counter decision.")
            };
            Emit(i, "counter_declined", $"I passed up the stocking shift at shop {shop}. {why}");
        }
        var choices = CounterWork!.OffDuty!.Decisions;
        if (!choices.TryGetValue(reason, out var group))
        {
            var p = residents[i];
            choices.Add(reason, group = new() { First = new(i + 1, shop, tick, receipt, p.LastEventId, p.Hunger, p.Fatigue, p.Cash, time) });
        }
        group.Count++;
    }

    private bool PrefersFreeTime(int i, int shop, TimeAtCounter time)
    {
        var p = residents[i];
        if (p.Hunger >= 55 || p.Cash < 2L * GroceryPrice(shop)) return false;
        // A long day or an established practice gives this resident a reason to keep the time.
        return UsedMinutes(time) >= time.Limit / 2 || Town.Culture?.Practice[i] > 0;
    }

    private static bool ValidTimeAtCounter(TimeAtCounter t, int at) =>
        t.Day == at / DayMinutes && t.Work >= 0 && t.Care >= 0 && t.Travel >= 0 && t.Appointments >= 0 &&
        t.LastEnd >= t.Day * DayMinutes && t.LastEnd <= at && UsedMinutes(t) <= t.LastEnd % DayMinutes &&
        t.HomeTravel >= 0 && t.Limit is > 0 and <= DayMinutes;

    private void VerifyOffDuty(OffDutyWork hours)
    {
        if (hours.EnabledAt < 0 || hours.EnabledAt > tick || hours.People.Length != residents.Length)
            throw new InvalidDataException("Invalid resident time ledger dimensions.");
        foreach (var row in hours.People)
            if (row.Day < 0 || row.Day > tick / DayMinutes || row.Work < 0 || row.Care < 0 || row.Travel < 0 ||
                row.Appointments < 0 || row.LastEnd < 0 || row.LastEnd > tick || row.LastEnd / DayMinutes != row.Day ||
                (long)row.Work + row.Care + row.Travel + row.Appointments > row.LastEnd % DayMinutes ||
                row.StartedAt is int since && (since < hours.EnabledAt || since < row.LastEnd || since > tick))
                throw new InvalidDataException("Invalid elapsed resident time.");
        foreach (var (reason, group) in hours.Decisions)
        {
            var e = group.First;
            if (reason is not ("accepted" or "commitment" or "health" or "homeTime" or "rest" or "dayEnded" or "dailyLimit" or "fatigue" or "leisure") || group.Count <= 0 ||
                (uint)(e.Resident-1) >= residents.Length || (uint)e.Shop >= ShopCount || e.Tick < hours.EnabledAt ||
                e.Tick > tick || e.Receipt <= 0 || e.DecisionReceipt <= e.Receipt || e.DecisionReceipt > residents[e.Resident-1].LastEventId ||
                e.Hunger is < 0 or > 100 || e.Fatigue is < 0 or > 100 || e.Wallet < 0 ||
                !ValidTimeAtCounter(e.Time, e.Tick) || !ValidMorning(e.Time, e.Resident) ||
                (reason is "rest" or "dayEnded") && hours.Evening?.UseCalendar != true)
                throw new InvalidDataException("Invalid off-duty decision receipt.");
        }
        long Count(string reason) => hours.Decisions.GetValueOrDefault(reason)?.Count ?? 0;
        var market = CounterWork!;
        if (Count("accepted") > market.Paid + market.Working.Count ||
            Count("commitment") > market.PriorCommitment || Count("fatigue") > market.DeclinedFatigue ||
            Count("dailyLimit") + Count("health") + Count("homeTime") + Count("rest") + Count("dayEnded") > market.InsufficientTimeOrHealth)
            throw new InvalidDataException("Off-duty decisions exceed funded offers.");
        if (hours.Evening is {} evening) VerifyEvening(evening, market.Offers);
        if (hours.FirstShifts.Count != Math.Min(CounterWork!.Paid, 8))
            throw new InvalidDataException("Invalid number of sampled counter shifts.");
        long previousWage = 0;
        foreach (var sample in hours.FirstShifts)
        {
            VerifyCounterPayment(sample.Payment);
            if (sample.Payment.WageReceipt <= previousWage) throw new InvalidDataException("Duplicate or out-of-order counter payment.");
            previousWage = sample.Payment.WageReceipt;
            if (sample.Checkout is {} checkout) VerifyCounterPurchase(sample.Payment, checkout);
            if (sample.Closure is {} closure && (sample.Checkout != null || closure.Kind != "waste_closure" ||
                closure.ResidentId != sample.Payment.Job.Resident || closure.Tick != sample.Payment.PaidAt ||
                closure.Id <= sample.Payment.WageReceipt || closure.Id > residents[closure.ResidentId-1].LastEventId))
                throw new InvalidDataException("Invalid shop closure following an off-duty shift.");
        }
        foreach (var (resident, receipt) in hours.LastDecline)
            if ((uint)(resident - 1) >= residents.Length || receipt.ResidentId != resident || receipt.Kind != "counter_declined" ||
                receipt.Id <= 0 || receipt.Id > residents[resident - 1].LastEventId || receipt.Tick < hours.EnabledAt || receipt.Tick > tick)
                throw new InvalidDataException("Invalid resident's private counter decision.");
    }
}
