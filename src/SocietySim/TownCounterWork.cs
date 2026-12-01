using System.Text.Json.Serialization;

namespace Brickward.CombinedLoad;

public sealed record CounterBooking(int Resident, int Shop, long IdleReceipt, long MissedReceipt,
    int StartedAt, long Portions, long UnassignedBefore, long FreeTillBefore)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TimeAtCounter? EarlierDay { get; init; }
}
public sealed record CounterPayment(CounterBooking Job, long WageReceipt, int PaidAt,
    long WalletBefore, long WalletAfterLevy);
public sealed record CounterPurchase(long Receipt, long Portions, long WalletBefore, long WalletAfter,
    long ShelfBefore, long ShelfAfter, int HungerBefore, int HungerAfter);
public sealed class CounterWorkState
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OffDutyWork? OffDuty { get; set; }
    public SortedDictionary<int, CounterBooking> Working { get; set; } = [];
    public long Offers { get; set; }
    public long NoMissedShift { get; set; }
    public long PriorCommitment { get; set; }
    public long InsufficientTimeOrHealth { get; set; }
    public long DeclinedFatigue { get; set; }
    public long Paid { get; set; }
    public long Stocked { get; set; }
    public long BoughtByWorkers { get; set; }
    public CounterPayment? FirstPayment { get; set; }
    public CounterPurchase? FirstWorkersCheckout { get; set; }
}

public sealed partial class CitySimulation
{
    private CounterWorkState? CounterWork => Town?.District?.CounterWork;

    public object? CounterWorkReport() => CounterWork is {} c ? new {
        c.Offers, c.NoMissedShift, c.PriorCommitment, c.InsufficientTimeOrHealth, c.DeclinedFatigue, working = c.Working.Count, c.Paid,
        c.Stocked, c.BoughtByWorkers, c.FirstPayment, c.FirstWorkersCheckout
    } : null;

    public void AllowCounterWork(string mode)
    {
        if (mode == "off" && CounterWork == null) return;
        if (mode is not ("on" or "flexible" or "curfew" or "calendar") || !MixedHousing || Town.District?.FoodTrades == null)
            throw new ArgumentException("Choose --counter-work on, flexible, curfew or calendar in a mixed district, or restore the original save for off.");
        if (CounterWork is {} existing)
        {
            string saved = existing.OffDuty == null ? "on" : existing.OffDuty.Evening is not {} e ? "flexible" :
                e.UseCalendar ? "calendar" : "curfew";
            if (mode != saved)
                throw new ArgumentException("Restore the original save to change --counter-work eligibility.");
            return;
        }
        var market = Town.District.CounterWork = new();
        if (mode != "on") StartFlexibleHours(market);
        if (mode is "curfew" or "calendar") market.OffDuty!.Evening = new() { UseCalendar = mode == "calendar" };
    }

    // Quote at the till after an affordable purchase failed. This customer is already on site.
    private bool TryCounterWork(int i, int shop, long missed)
    {
        if (CounterWork is not {} market || missed <= 0) return false;
        long units = Math.Min(CartCapacity, UnfilledDemand(shop));
        long free = shopCash[shop] - Town.ShopReservedPayroll[shop];
        if (free < OpeningPay || units * GroceryPrice(shop) < OpeningPay || ShopClosedForWaste(shop)) return false;

        var person = residents[i];
        int day = tick / DayMinutes;
        market.Offers++;
        var idle = Town.Memories[i].LastOrDefault(e => e.Tick / DayMinutes == day &&
            e.Kind is "no_shift" or "no_wage_budget" or "wage" or "counter_work");
        bool missedShift = idle.Kind is "no_shift" or "no_wage_budget";
        var time = TimeForCounter(i, shop);
        if (time == null && market.OffDuty?.Evening is { UseCalendar: true } calendarWork)
        {
            calendarWork.UnobservedDay++;
            return false;
        }
        if (!missedShift && time == null)
        {
            market.NoMissedShift++;
            return false;
        }
        if (person.Place != shops[shop] || HouseholdRole(i) == 1 ||
            Town.Social?.History is {} h && AgeInDays(h.People[i], day) < AdultDays ||
            Town.HeldWage[i] != 0 || Town.TemporaryShop[i] >= 0 || Town.Civic!.Orders[i] != null ||
            InCustody(i) || HasCourtAppointment(i) || GuardBooking(i) ||
            Sitting(i) || IsCarer(i) && DueForCare(i, day) && tick % DayMinutes < CareEnd &&
            (time == null || !(Town.PlayerFor == i + 1 && Town.PlayerHandoverDay == day || PaidHandoff(i + 1))))
        {
            market.PriorCommitment++;
            NoteCounterChoice("commitment", i, shop, missed, time);
            return false;
        }
        int minutes = OpeningShiftMinutes + (time?.HomeTravel ?? RouteMinutes(shops[shop], person.Home));
        bool unfit = time == null ? !FitForAppointment(i, minutes) :
            Needs?.People[i].FitDay > day || UsedMinutes(time) + minutes > time.Limit;
        int homeAt = tick % DayMinutes + minutes;
        bool pastCurfew = homeAt >= EveningOpen;
        bool tired = person.Fatigue >= 75 && person.Cash >= 2L * GroceryPrice(shop);
        bool wantsFreeTime = !missedShift && time != null && PrefersFreeTime(i, shop, time);
        bool tooLate = pastCurfew;
        bool useCalendar = market.OffDuty?.Evening?.UseCalendar == true && time?.Morning != null;
        if (time?.Morning is {} morning && market.OffDuty?.Evening is {} evening)
        {
            if (pastCurfew || morning.Care && evening.FirstCareMorning == null ||
                morning.BreakfastAgreement > 0 && evening.FirstPromisedBreakfast == null)
                NoteEveningOffer(evening, new(i + 1, shop, tick, missed, time, Needs?.People[i].FitDay > day, tired, wantsFreeTime), pastCurfew);
            if (useCalendar) tooLate = homeAt > LatestHome(morning);
        }
        if (unfit || tooLate)
        {
            market.InsufficientTimeOrHealth++;
            string constraint = Needs?.People[i].FitDay > day ? "health" : !tooLate ? "dailyLimit" :
                !useCalendar ? "homeTime" : homeAt >= DayMinutes ? "dayEnded" : "rest";
            NoteCounterChoice(constraint, i, shop, missed, time);
            return false;
        }
        if (tired)
        {
            market.DeclinedFatigue++;
            NoteCounterChoice("fatigue", i, shop, missed, time);
            return false;
        }
        if (wantsFreeTime)
        {
            NoteCounterChoice("leisure", i, shop, missed, time);
            return false;
        }
        var job = new CounterBooking(i + 1, shop, missedShift ? idle.Id : 0, missed, tick, units,
            Town.Backroom[shop] - Town.Reserved[shop], free) { EarlierDay = time };
        long fromBoard = Math.Min(Town.OpenOrders[shop], units);
        Town.OpenOrders[shop] -= fromBoard;
        Town.PostedPortions += units - fromBoard;
        ReserveOpeningShift(i, shop, units);
        market.Working.Add(i, job);
        string reason = missedShift ? "My shift fell through." : "I had time before I needed to go home.";
        Emit(i, "counter_work", $"{reason} At shop {shop} I found the shelf empty and accepted {OpeningPay} cents to stock {units} portions.");
        NoteCounterChoice("accepted", i, shop, missed, time);
        Enqueue(ActionKind.FinishShift, i, checked(tick + OpeningShiftMinutes));
        return true;
    }

    private CounterPayment? FinishCounterWork(int i, int shop, long units, long wallet, long receipt)
    {
        if (CounterWork is not {} market || !market.Working.Remove(i, out var job)) return null;
        if (job.Shop != shop || job.Portions != units || tick - job.StartedAt != OpeningShiftMinutes ||
            residents[i].Place != shops[shop] || residents[i].Cash - wallet != OpeningPay - OpeningPay / 25)
            throw new InvalidOperationException("Same-visit stocking failed to settle the promised work or pay.");
        var payment = new CounterPayment(job, receipt, tick, wallet, residents[i].Cash);
        market.Paid++;
        market.Stocked += units;
        market.FirstPayment ??= payment;
        if (market.OffDuty is {} hours && hours.FirstShifts.Count < 8)
            hours.FirstShifts.Add(new(payment, null));
        return payment;
    }

    private void RecordCounterPurchase(CounterPayment payment, long receipt, long bought, long wallet, long after,
        long shelf, long shelfAfter, int hunger, int hungerAfter)
    {
        var market = CounterWork!;
        market.BoughtByWorkers += bought;
        bool sampled = market.OffDuty?.FirstShifts is { Count: > 0 } list && list[^1].Payment == payment;
        if (sampled || payment == market.FirstPayment)
        {
            var sale = new CounterPurchase(receipt, bought, wallet, after, shelf, shelfAfter, hunger, hungerAfter);
            if (payment == market.FirstPayment) market.FirstWorkersCheckout = sale;
            if (sampled) market.OffDuty!.FirstShifts[^1] = new(payment, sale);
        }
    }

    private void VerifyCounterWork()
    {
        if (CounterWork is not {} market) return;
        if (market.OffDuty is {} hours) VerifyOffDuty(hours);
        VerifyCareShifts();
        long leisure = market.OffDuty?.Decisions.GetValueOrDefault("leisure")?.Count ?? 0;
        if (!MixedHousing || Town.District?.FoodTrades == null ||
            market.Offers < 0 || market.NoMissedShift < 0 || market.PriorCommitment < 0 ||
            market.InsufficientTimeOrHealth < 0 || market.DeclinedFatigue < 0 ||
            market.Paid < 0 || market.Stocked < market.Paid || market.Stocked > market.Paid * CartCapacity ||
            market.BoughtByWorkers < 0 || market.BoughtByWorkers > 3 * market.Paid ||
            market.Offers != market.NoMissedShift + market.PriorCommitment + market.InsufficientTimeOrHealth +
                market.DeclinedFatigue + leisure + (market.OffDuty?.Evening?.UnobservedDay ?? 0) + market.Working.Count + market.Paid ||
            (market.FirstPayment != null) != (market.Paid > 0))
            throw new InvalidDataException("Invalid same-visit shop work ledger.");
        foreach (var (i, job) in market.Working)
        {
            VerifyCounterBooking(job);
            if (i != job.Resident - 1 || Town.TemporaryShop[i] != job.Shop || Town.HeldWage[i] != OpeningPay ||
                Town.AssignedUnits[i] != job.Portions || residents[i].Place != shops[job.Shop] ||
                Town.GroceryShop[i] != job.Shop || Town.Activity[i] != "working" ||
                Town.NextDue[i] != (long)job.StartedAt + OpeningShiftMinutes)
                throw new InvalidDataException("Counter worker lost the reserved shift or its appointment.");
        }
        if (market.FirstPayment is {} p) VerifyCounterPayment(p);
        if (market.FirstWorkersCheckout is {} c)
            VerifyCounterPurchase(market.FirstPayment ?? throw new InvalidDataException("Missing stocking wage."), c);
    }

    private void VerifyCounterPayment(CounterPayment p)
    {
        VerifyCounterBooking(p.Job);
        if (p.PaidAt != (long)p.Job.StartedAt + OpeningShiftMinutes || p.PaidAt > tick ||
            p.WageReceipt <= p.Job.MissedReceipt || p.WageReceipt > residents[p.Job.Resident - 1].LastEventId ||
            p.WalletBefore < 0 || p.WalletAfterLevy - p.WalletBefore != OpeningPay - OpeningPay / 25)
            throw new InvalidDataException("Invalid same-visit stocking wage receipt.");
    }

    private void VerifyCounterPurchase(CounterPayment paid, CounterPurchase c)
    {
        if (c.Receipt <= paid.WageReceipt || c.Receipt > residents[paid.Job.Resident-1].LastEventId ||
            c.Portions is < 0 or > 3 || c.Portions > CounterWork!.BoughtByWorkers || c.WalletBefore != paid.WalletAfterLevy ||
            c.WalletAfter < 0 || c.ShelfAfter < 0 || c.WalletBefore - c.WalletAfter != c.Portions * GroceryPrice(paid.Job.Shop) ||
            c.ShelfBefore - c.ShelfAfter != c.Portions || c.HungerBefore is < 0 or > 100 ||
            c.HungerAfter != Math.Max(0, c.HungerBefore - c.Portions * GroceryMealRelief))
            throw new InvalidDataException("Invalid worker's post-shift grocery receipt.");
    }

    private void VerifyCounterBooking(CounterBooking b)
    {
        if (b.Resident < 1 || b.Resident > residents.Length || (uint)b.Shop >= ShopCount ||
            b.IdleReceipt < 0 || b.IdleReceipt == 0 && b.EarlierDay == null ||
            b.EarlierDay is {} day && (CounterWork?.OffDuty == null || !ValidTimeAtCounter(day, b.StartedAt) ||
                UsedMinutes(day) + OpeningShiftMinutes + day.HomeTravel > day.Limit || !ValidMorning(day, b.Resident) ||
                day.Morning is {} morning && (long)b.StartedAt % DayMinutes + OpeningShiftMinutes + day.HomeTravel >
                    (CounterWork.OffDuty.Evening!.UseCalendar ? LatestHome(morning) : EveningOpen - 1)) ||
            b.MissedReceipt <= b.IdleReceipt || b.MissedReceipt > residents[b.Resident-1].LastEventId ||
            b.StartedAt < 0 || b.StartedAt > tick || b.Portions is < 1 or > CartCapacity ||
            b.Portions * GroceryPrice(b.Shop) < OpeningPay || b.Portions > b.UnassignedBefore || b.FreeTillBefore < OpeningPay)
            throw new InvalidDataException("Invalid same-visit stocking agreement.");
    }
}
