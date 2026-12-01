namespace Brickward.CombinedLoad;

public sealed record BreakfastPromise(int Giver, int Recipient, int Home, int Day, CityEvent SharedMeal,
    CityEvent Offered, CityEvent Accepted);
public sealed record BreakfastOutcome(BreakfastPromise Appointment, int Tick, string Outcome,
    int GiverPantryBefore, int RecipientPantryBefore, bool GiverPresent, bool RecipientPresent,
    CityEvent? GiverMemory, CityEvent? RecipientMemory);
public sealed record PromiseDecision(int Recipient, CityEvent Previous, int Tick, int Draw, int Baseline, int Remembered, bool Accepted);
public sealed class HouseholdBiography
{
    public int BirthDay { get; set; }
    public int GuardianId { get; set; }
    public int KeptForMe { get; set; }
    public int MissedForMe { get; set; }
    public CityEvent? LastMeeting { get; set; }
    public CityEvent? LastRecipientOutcome { get; set; }
    public CityEvent? LastAgreement { get; set; }
    public CityEvent? Reflection { get; set; }
    public CityEvent? Majority { get; set; }
}

public sealed class HouseholdHistoryState
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FamilyRegister? Families { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HouseholdDuties? Duties { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FoodCustoms? FoodCustoms { get; set; }
    public int StartedDay { get; set; }
    public HouseholdBiography[] People { get; set; } = [];
    public SortedDictionary<int, BreakfastPromise> Pending { get; set; } = new();
    public long Offers { get; set; }
    public long Accepted { get; set; }
    public long Delivered { get; set; }
    public long Broken { get; set; }
    public long ChangedDecisions { get; set; }
    public long Adulthoods { get; set; }
    public BreakfastOutcome? FirstKept { get; set; }
    public BreakfastOutcome? FirstBroken { get; set; }
    public PromiseDecision? FirstChanged { get; set; }
}

public sealed partial class CitySimulation
{
    private const int YearDays = 365, AdultDays = 18 * YearDays;
    private static int AgeInDays(HouseholdBiography p, int day) => day - p.BirthDay;
    private static string LifeStage(HouseholdBiography p, int day) => AgeInDays(p, day) switch {
        < AdultDays => "youth", >= 65 * YearDays => "older adult", _ => "adult" };

    private void EnableHouseholdHistory()
    {
        var s = Town.Social ?? throw new InvalidOperationException("Household history needs resident homes and pantries.");
        if (s.History != null) return;
        int day = tick / DayMinutes;
        var h = new HouseholdHistoryState { StartedDay = day, People = new HouseholdBiography[residents.Length] };
        for (int i = 0; i < h.People.Length; i++)
        {
            uint draw = SocialDraw(i + 1, PersonalSeedHome(i), residents[i].Work, 1223);
            // The founding census supplies ages; they then advance one day per town day. Some
            // care pairs are guardians and youths. Existing adult care relationships keep their service.
            bool youth = i > 0 && IsCarer(i - 1) && (draw % 3 != 0);
            int ageDays = youth ? 16 * YearDays + (int)(draw % (2 * YearDays)) :
                (IsCarer(i) ? 36 : 18) * YearDays + (int)(draw % ((IsCarer(i) ? 24 : 63) * YearDays));
            h.People[i] = new() { BirthDay = day - ageDays, GuardianId = youth ? i : 0 };
        }
        s.History = h;
    }

    private bool FamilyCareRequired(int caregiver, int day)
    {
        if (Town.Social?.History is not {} h || day <= h.StartedDay) return true;
        var dependent = h.People[caregiver + 1];
        return dependent.GuardianId == 0 || AgeInDays(dependent, day) < AdultDays;
    }

    private static bool IsHouseholdMemory(string kind) =>
        kind.StartsWith("promise_", StringComparison.Ordinal) || kind == "family_majority";

    private CityEvent HouseholdNote(int index, string kind, string message)
    {
        Emit(index, kind, message);
        return new CityEvent(residents[index].LastEventId, tick, index + 1, kind, message);
    }

    private static IEnumerable<CityEvent> HouseholdMemories(HouseholdBiography person)
    {
        if (person.LastAgreement is {} agreement) yield return agreement;
        if (person.LastMeeting is {} meeting) yield return meeting;
        if (person.LastRecipientOutcome is {} observed) yield return observed;
        if (person.Reflection is {} reflection) yield return reflection;
        if (person.Majority is {} majority) yield return majority;
    }

    private void OfferAfterSharedMeal(SocialLifeState s, int giver, int recipient)
    {
        if (s.History is not {} h) return;
        int day = tick / DayMinutes, key = Math.Min(giver, recipient);
        var beneficiary = h.People[recipient];
        if (AgeInDays(h.People[giver], day) < AdultDays || AgeInDays(beneficiary, day) < AdultDays ||
            h.Pending.ContainsKey(key) || s.LastEncounter[giver] is not { Kind: "meal_shared" } source ||
            source.Tick != tick || !AtBreakfast(giver) || !AtBreakfast(recipient)) return;
        if (SocialDraw(giver + 1, recipient + 1, day, 1259) % 100 >= SharingPreference(giver) + 18) return;
        var offered = HouseholdNote(giver, "promise_offer", $"After sharing breakfast with resident {recipient+1}, I offered to bring one portion to this home tomorrow morning.");
        h.People[giver].LastAgreement = offered;
        h.Offers++;
        int baseline = Math.Clamp(50 + residents[recipient].Hunger / 5, 5, 95);
        // Only the beneficiary's own earlier meetings carry weight. A private reflection is grounded
        // in observed outcomes; no view into a partner's hunger, finances or unobserved intentions.
        int trust = Math.Clamp(beneficiary.KeptForMe - beneficiary.MissedForMe, -3, 3);
        int weighted = Math.Clamp(baseline + 13 * trust, 5, 95);
        int draw = (int)(SocialDraw(recipient+1, giver+1, day, 1277) % 100);
        bool accepted = draw < weighted;
        if (accepted != (draw < baseline) && beneficiary.LastRecipientOutcome is {} prior)
        {
            h.ChangedDecisions++;
            h.FirstChanged ??= new(recipient+1, prior, tick, draw, baseline, weighted, accepted);
        }
        string reason = trust == 0 ? "" : $" My own earlier meetings with them affected my decision.";
        var answer = HouseholdNote(recipient, accepted ? "promise_accepted" : "promise_declined",
            $"I {(accepted ? "accepted" : "declined")} resident {giver+1}'s offer for tomorrow at home." + reason);
        beneficiary.LastAgreement = answer;
        if (!accepted) return;
        h.Pending.Add(key, new(giver+1, recipient+1, residents[giver].Home, day+1, source, offered, answer));
        h.Accepted++;
    }

    private bool SettleHouseholdMorning(SocialLifeState s, int first, int second, int day)
    {
        if (s.History is not {} h || second < 0) return false;
        int child = h.People[first].GuardianId > 0 ? first : second;
        var young = h.People[child];
        if (young.GuardianId != 0 && young.Majority == null && AgeInDays(young, day) >= AdultDays)
        {
            young.Majority = HouseholdNote(child, "family_majority", "I reached adulthood. The care mornings reserved on the basis of my age have ended.");
            h.Adulthoods++;
        }
        if (!h.Pending.TryGetValue(first, out var appointment) || appointment.Day > day) return false;
        h.Pending.Remove(first);
        int giver = appointment.Giver-1, recipient = appointment.Recipient-1;
        int from = s.Pantry[giver], to = s.Pantry[recipient];
        bool there = AtBreakfast(giver) && residents[giver].Home == appointment.Home;
        bool waiting = AtBreakfast(recipient) && residents[recipient].Home == appointment.Home;
        string outcome = !there || !waiting ? "missed meeting" : from == 0 ? "no packed portion" :
            to != 0 ? "recipient pantry full" : residents[giver].Hunger >= 80 ? "needed own portion" : "delivered";
        bool kept = outcome == "delivered";
        if (kept)
        {
            s.Pantry[giver]--;
            s.Pantry[recipient]++;
            h.Delivered++;
        }
        else h.Broken++;
        CityEvent? authorMemory = there ? HouseholdNote(giver, kept ? "promise_delivered" : "promise_unfilled",
            kept ? $"I handed my packed portion to resident {recipient+1} at our breakfast appointment." :
            $"My breakfast promise to resident {recipient+1} went unfilled ({outcome}).") : null;
        CityEvent? beneficiaryMemory = waiting ? HouseholdNote(recipient, kept ? "promise_received" : "promise_missed",
            kept ? $"At our appointment I received one packed portion from resident {giver+1}." :
            $"I went to our appointment and received no portion from resident {giver+1}.") : null;
        if (authorMemory.HasValue) h.People[giver].LastMeeting = authorMemory;
        if (beneficiaryMemory.HasValue)
        {
            var person = h.People[recipient];
            person.LastMeeting = beneficiaryMemory;
            // Declining because my own pantry is full says nothing about the other person's reliability.
            if (to == 0)
            {
                person.LastRecipientOutcome = beneficiaryMemory;
                if (kept) person.KeptForMe++; else person.MissedForMe++;
            }
            if (to == 0 && person.KeptForMe + person.MissedForMe >= 2)
                person.Reflection = HouseholdNote(recipient, "promise_reflection",
                    $"At my own meetings with resident {giver+1}, I received food {person.KeptForMe} times and went without it {person.MissedForMe} times.");
        }
        var result = new BreakfastOutcome(appointment, tick, outcome, from, to, there, waiting, authorMemory, beneficiaryMemory);
        if (kept) h.FirstKept ??= result; else h.FirstBroken ??= result;
        return kept;
    }

    public object? HouseholdHistoryReport(int residentId)
    {
        if (Town.Social?.History is not {} h) return null;
        if (BornResident(residentId) is {} child) return new { resident = ChildProfile(child) };
        int day = tick / DayMinutes, i = ResidentIndex(residentId);
        var p = h.People[i];
        return new { h.StartedDay, h.Offers, h.Accepted, h.Delivered, h.Broken, pending = h.Pending.Count,
            h.ChangedDecisions, h.FirstChanged, h.FirstKept, h.FirstBroken, h.Adulthoods,
            resident = new { residentId, p.BirthDay, stage = LifeStage(p, day), p.GuardianId,
                p.KeptForMe, p.MissedForMe, p.Reflection, p.Majority } };
    }

    private void VerifyHouseholdHistory(SocialLifeState s)
    {
        if ((s.History == null) != (Law == null))
            throw new InvalidDataException("Household history and the city institutions must belong to the same profile.");
        if (s.History is not {} h) return;
        int n = residents.Length, day = tick / DayMinutes;
        bool Receipt(CityEvent e, int owner) => e.ResidentId == owner && e.Tick <= tick && e.Tick >= h.StartedDay * DayMinutes &&
            e.Id > 0 && e.Id <= residents[owner-1].LastEventId;
        bool Appointment(BreakfastPromise a) => (uint)(a.Giver-1) < n && (uint)(a.Recipient-1) < n &&
            s.PartnerId[a.Giver-1] == a.Recipient && (uint)a.Home < Roads.Size * Roads.Size &&
            a.Day == a.Offered.Tick / DayMinutes + 1 && Receipt(a.SharedMeal, a.Giver) && a.SharedMeal.Kind == "meal_shared" &&
            Receipt(a.Offered, a.Giver) && a.Offered.Kind == "promise_offer" && Receipt(a.Accepted, a.Recipient) &&
            a.Accepted.Kind == "promise_accepted" && a.SharedMeal.Tick == a.Offered.Tick && a.Offered.Tick == a.Accepted.Tick &&
            a.SharedMeal.Id < a.Offered.Id && a.Offered.Id < a.Accepted.Id;
        if (h.People.Length != n || h.StartedDay != Law!.Enabled / DayMinutes || h.StartedDay < 0 || h.StartedDay > day ||
            h.Delivered < 0 || h.Broken < 0 ||
            h.Accepted != h.Delivered+h.Broken+h.Pending.Count || h.Offers < h.Accepted ||
            h.ChangedDecisions < 0 || h.ChangedDecisions > h.Offers || h.Adulthoods < 0 ||
            (h.FirstKept != null) != (h.Delivered > 0) || (h.FirstBroken != null) != (h.Broken > 0) ||
            (h.FirstChanged != null) != (h.ChangedDecisions > 0))
            throw new InvalidDataException("Invalid household promise ledger.");
        foreach (var (key, a) in h.Pending)
            if (!Appointment(a) || key != Math.Min(a.Giver, a.Recipient)-1 || a.Day < day || a.Day > day+1 ||
                a.Day == day && s.LastBreakfastDay[key] >= day)
                throw new InvalidDataException("Invalid pending household promise.");
        foreach (var o in new[] { h.FirstKept, h.FirstBroken })
            if (o != null && (!Appointment(o.Appointment) || o.Tick / DayMinutes != o.Appointment.Day || o.Tick > tick ||
                o.GiverPantryBefore is < 0 or > 1 || o.RecipientPantryBefore is < 0 or > 1 ||
                o.Outcome is not ("delivered" or "missed meeting" or "no packed portion" or "recipient pantry full" or "needed own portion") ||
                (o.Outcome == "delivered") != (o == h.FirstKept) || o.Outcome == "delivered" &&
                (!o.GiverPresent || !o.RecipientPresent || o.GiverPantryBefore != 1 || o.RecipientPantryBefore != 0) ||
                o.GiverPresent != o.GiverMemory.HasValue || o.RecipientPresent != o.RecipientMemory.HasValue ||
                o.GiverMemory is {} gm && (!Receipt(gm, o.Appointment.Giver) || gm.Tick != o.Tick || gm.Id <= o.Appointment.Accepted.Id ||
                    gm.Kind != (o.Outcome == "delivered" ? "promise_delivered" : "promise_unfilled")) ||
                o.RecipientMemory is {} rm && (!Receipt(rm, o.Appointment.Recipient) || rm.Tick != o.Tick || rm.Id <= o.Appointment.Accepted.Id ||
                    rm.Kind != (o.Outcome == "delivered" ? "promise_received" : "promise_missed"))))
                throw new InvalidDataException("Invalid household handover evidence.");
        if (h.FirstChanged is {} decision && ((uint)(decision.Recipient-1) >= n || !Receipt(decision.Previous, decision.Recipient) ||
            decision.Previous.Kind is not ("promise_received" or "promise_missed") || decision.Previous.Tick >= decision.Tick ||
            decision.Tick > tick || decision.Draw is < 0 or > 99 || decision.Baseline is < 5 or > 95 || decision.Remembered is < 5 or > 95 ||
            decision.Accepted != (decision.Draw < decision.Remembered) || decision.Accepted == (decision.Draw < decision.Baseline)))
            throw new InvalidDataException("Invalid household reliability decision.");
        int majorities = 0;
        long kept = 0, missed = 0;
        for (int i=0; i<n; i++)
        {
            var p = h.People[i];
            if (p.BirthDay > h.StartedDay - 16 * YearDays || p.BirthDay < h.StartedDay - 82 * YearDays ||
                p.GuardianId != 0 && (p.GuardianId != i || i == 0 || !IsCarer(i-1) || s.PartnerId[i] != p.GuardianId) ||
                p.GuardianId != 0 && (AgeInDays(p, h.StartedDay) >= AdultDays || h.People[p.GuardianId-1].BirthDay > p.BirthDay - AdultDays ||
                    ((s.LastBreakfastDay[i] >= p.BirthDay + AdultDays) != p.Majority.HasValue)) ||
                p.Majority is {} age && (p.GuardianId == 0 || age.Kind != "family_majority" ||
                    age.Tick / DayMinutes != p.BirthDay + AdultDays) ||
                p.KeptForMe < 0 || p.MissedForMe < 0 ||
                (p.KeptForMe != 0 || p.MissedForMe != 0) != p.LastRecipientOutcome.HasValue ||
                p.LastRecipientOutcome is {} memory && memory.Kind is not ("promise_received" or "promise_missed") ||
                HouseholdMemories(p).Any(note => !Receipt(note, i+1) || !IsHouseholdMemory(note.Kind)))
                throw new InvalidDataException("Invalid resident biography or household memory.");
            if (p.Majority.HasValue) majorities++;
            kept += p.KeptForMe;
            missed += p.MissedForMe;
        }
        if (h.Adulthoods != majorities || h.Delivered != kept || missed > h.Broken)
            throw new InvalidDataException("Household life stages and witnessed outcomes do not reconcile.");
    }
}
