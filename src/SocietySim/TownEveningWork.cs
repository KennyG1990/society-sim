namespace Brickward.CombinedLoad;

// Local minutes after midnight. A promise and a care handoff can fall on the same morning.
public sealed record MorningPlan(int Departure, bool Care, long BreakfastAgreement);
public sealed record EveningOffer(int Resident, int Shop, int Tick, long Receipt, TimeAtCounter Time,
    bool Unwell, bool Tired, bool WantsFreeTime);
public sealed class EveningOfferGroup
{
    public long Count { get; set; }
    public required EveningOffer First { get; init; }
}
public sealed class EveningWork
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CareShiftPolicy? CareShifts { get; set; }
    public required bool UseCalendar { get; init; }
    public long UnobservedDay { get; set; }
    public SortedDictionary<string, EveningOfferGroup> LateOffers { get; set; } = new(StringComparer.Ordinal);
    public EveningOffer? FirstCareMorning { get; set; }
    public EveningOffer? FirstPromisedBreakfast { get; set; }
}

public sealed partial class CitySimulation
{
    private const int OvernightMinutes = 8 * 60;

    private MorningPlan PlanForMorning(int i, int day)
    {
        bool care = IsCarer(i) && DueForCare(i, day);
        long breakfast = 0;
        if (Town.Social is { History: {} history } social && social.PartnerId[i] > 0)
        {
            int key = Math.Min(i, social.PartnerId[i] - 1);
            if (history.Pending.TryGetValue(key, out var meeting) && meeting.Day == day &&
                (meeting.Giver == i + 1 || meeting.Recipient == i + 1))
                breakfast = meeting.Giver == i + 1 ? meeting.Offered.Id : meeting.Accepted.Id;
        }
        return new(jobs[i].DepartureMinute, care, breakfast);
    }

    private static int LatestHome(MorningPlan plan)
    {
        return Math.Min(DayMinutes - 1, LatestHomeForRest(plan));
    }

    private static int LatestHomeForRest(MorningPlan plan) => DayMinutes - OvernightMinutes +
        (plan.Care || plan.BreakfastAgreement > 0 ? Math.Min(plan.Departure, CareStart) : plan.Departure);

    // The quote is historical. Future changes to the worker's roster cannot invalidate a settled job.
    private bool ValidMorning(TimeAtCounter time, int id) => CounterWork?.OffDuty?.Evening == null ?
        time.Morning == null : time.Morning is { Departure: >= 0 and < DayMinutes, BreakfastAgreement: >= 0 } plan &&
            plan.BreakfastAgreement <= residents[id - 1].LastEventId;

    [Flags]
    private enum LateConstraints { Available = 0, DailyCapacity = 1, Overnight = 2, Health = 4, Fatigue = 8, Leisure = 16, DayEnded = 32 }

    private static LateConstraints ConstraintsAtOffer(EveningOffer offer)
    {
        var t = offer.Time;
        long needed = OpeningShiftMinutes + (long)t.HomeTravel;
        var result = LateConstraints.Available;
        if (UsedMinutes(t) + needed > t.Limit) result |= LateConstraints.DailyCapacity;
        long homeAt = offer.Tick % DayMinutes + needed;
        if (homeAt > LatestHomeForRest(t.Morning!)) result |= LateConstraints.Overnight;
        if (homeAt >= DayMinutes) result |= LateConstraints.DayEnded;
        if (offer.Unwell) result |= LateConstraints.Health;
        if (offer.Tired) result |= LateConstraints.Fatigue;
        if (offer.WantsFreeTime) result |= LateConstraints.Leisure;
        return result;
    }

    private static void NoteEveningOffer(EveningWork evening, EveningOffer offer, bool pastCurfew)
    {
        if (offer.Time.Morning!.Care) evening.FirstCareMorning ??= offer;
        if (offer.Time.Morning.BreakfastAgreement > 0) evening.FirstPromisedBreakfast ??= offer;
        if (!pastCurfew) return;
        string key = ConstraintsAtOffer(offer).ToString();
        if (!evening.LateOffers.TryGetValue(key, out var group))
            evening.LateOffers.Add(key, group = new() { First = offer });
        group.Count++;
    }

    private void VerifyEvening(EveningWork evening, long totalOffers)
    {
        if (evening.UnobservedDay < 0 || evening.UnobservedDay > totalOffers || !evening.UseCalendar && evening.UnobservedDay != 0)
            throw new InvalidDataException("Invalid count of offers without an observed working day.");
        bool Valid(EveningOffer e) => (uint)(e.Resident - 1) < residents.Length && (uint)e.Shop < ShopCount &&
            e.Receipt > 0 && e.Receipt <= residents[e.Resident - 1].LastEventId &&
            e.Tick >= CounterWork!.OffDuty!.EnabledAt && e.Tick <= tick &&
            ValidTimeAtCounter(e.Time, e.Tick) && ValidMorning(e.Time, e.Resident) &&
            e.Time.Morning!.BreakfastAgreement < e.Receipt;
        if (evening.FirstCareMorning is {} care && (!Valid(care) || !care.Time.Morning!.Care) ||
            evening.FirstPromisedBreakfast is {} meal && (!Valid(meal) || meal.Time.Morning!.BreakfastAgreement == 0))
            throw new InvalidDataException("Invalid household commitment in the morning calendar.");
        long remaining = totalOffers;
        foreach (var (reason, group) in evening.LateOffers)
        {
            var e = group.First;
            if (group.Count <= 0 || group.Count > remaining || !Valid(e) ||
                e.Tick % DayMinutes + (long)OpeningShiftMinutes + e.Time.HomeTravel < EveningOpen ||
                reason != ConstraintsAtOffer(e).ToString())
                throw new InvalidDataException("Invalid evening offer or morning calendar.");
            remaining -= group.Count;
        }
    }
}
