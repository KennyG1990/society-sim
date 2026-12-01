namespace Brickward.CombinedLoad;

public sealed record ToddlerDecision(int Day, int Child, int Incumbent, int Other, int IncumbentPlace, int OtherPlace,
    int Responsible, string Outcome, int Trust, int Fatigue, int Threshold, int Draw, CityEvent? Request, CityEvent? Answer);
public sealed record ToddlerVisit(ToddlerDecision Decision, InfantVisit Care);
public sealed class ToddlerHousehold
{
    public SortedDictionary<string, int> Decisions { get; set; } = [];
    public SortedDictionary<string, ToddlerDecision> First { get; set; } = [];
    public ToddlerDecision? Latest { get; set; }
    public int Completed { get; set; }
    public int SharedVisits { get; set; }
    public ToddlerVisit? FirstVisit { get; set; }
    public ToddlerVisit? FirstSharedVisit { get; set; }
}
public sealed class ToddlerCarePolicy
{
    public bool AllowHandoff { get; init; }
    public int Opened { get; init; }
    public SortedDictionary<int, ToddlerHousehold> Households { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const string CaringForToddler = "caring for my toddler";
    public ToddlerCarePolicy? ToddlerCare => Families?.ToddlerCare;

    public void SetToddlerCare(string mode)
    {
        if (mode is not ("retain" or "share") || Families is not { Proceed: true } f || hasPartialAdvance)
            throw new ArgumentException("Use --toddler-care retain or share with an open family register in a settled town.");
        if (ToddlerCare is {} p && p.AllowHandoff != (mode == "share"))
            throw new ArgumentException("Restore the original slot to change toddler care.");
        f.ToddlerCare ??= new() { Opened = tick, AllowHandoff = mode == "share" };
    }

    private bool IsToddler(CityChild c, int day) => ToddlerCare != null &&
        day - c.Birth.Tick / DayMinutes is >= YearDays and < 3 * YearDays;
    private string CareActivity(int i) => ChildOf(i + 1)?.Active?.Began.Kind switch { "school_care_start" => HomeCoverage, "toddler_care_start" => CaringForToddler, _ => CaringForInfant };
    private bool FreeForToddler(int i) => AvailableForInfant(i) && FitForAppointment(i, InfantCareMinutes) &&
        !GuardBooking(i) && Town.Civic!.Orders[i] == null;

    private void ArrangeToddlerCare(CityChild child, int day)
    {
        var p = ToddlerCare!;
        if (!p.Households.TryGetValue(child.Id, out var row)) p.Households.Add(child.Id, row = new());
        if (row.Latest?.Day == day || child.Active != null) return;
        int original = child.With, other = original == child.Parent ? child.OtherParent : child.Parent;
        int a = original-1, b = other-1;
        // A morning care commitment must not let a parent skip the town's ordinary illness onset.
        ObserveHealthAtHome(a);
        ObserveHealthAtHome(b);
        void ObserveHealthAtHome(int i)
        {
            if (Needs is {} needs && needs.People[i].LastDecisionDay != day && AtBreakfast(i))
                RecognizeIllness(i, day, DistrictOfTile(residents[i].Home));
        }
        int trust = Town.Social!.Trust[b], fatigue = residents[b].Fatigue;
        int threshold = Math.Clamp(SharingPreference(b) + 4 * trust - fatigue / 3, 5, 95);
        int draw = DailyDraw(b, day, 2357);
        CityEvent? request = null, answer = null;
        string outcome;
        if (!p.AllowHandoff) outcome = "retain";
        else if (residents[a].Place != residents[a].Home || residents[b].Place != residents[a].Home ||
            residents[a].Home != residents[b].Home) outcome = "apart";
        else if (!AtBreakfast(a) || !AtCareHome(b, residents[a].Home) || !FreeForToddler(b) ||
            Town.NextDue[b] != day * DayMinutes + jobs[b].DepartureMinute || Town.NextDue[b] < tick) outcome = "unavailable";
        else
        {
            request = HouseholdNote(a, "toddler_care_request", $"I asked resident {other} here at home to take today's care for child {child.Id}.");
            bool agrees = draw < threshold;
            answer = HouseholdNote(b, agrees ? "toddler_care_yes" : "toddler_care_no", agrees
                ? $"I took responsibility for child {child.Id} here with resident {original}."
                : $"I told resident {original} I would leave today's care for child {child.Id} with them.");
            outcome = agrees ? "handoff" : "declined";
            // They occupy the same tile. Subsequent movement uses the existing live occupant index.
            if (agrees) child.With = other;
        }
        var decision = new ToddlerDecision(day, child.Id, original, other, residents[a].Place, residents[b].Place,
            child.With, outcome, trust, fatigue, threshold, draw, request, answer);
        row.Decisions[outcome] = row.Decisions.GetValueOrDefault(outcome) + 1;
        row.First.TryAdd(outcome, decision);
        row.Latest = decision;
    }

    private void FinishToddlerVisit(CityChild child, InfantVisit visit)
    {
        var row = ToddlerCare!.Households[child.Id];
        if (row.Latest is not {} choice || choice.Day != visit.Visit.Start / DayMinutes || choice.Responsible != visit.Visit.Guardian)
            throw new InvalidOperationException("Toddler supervision lacks that caregiver's morning duty.");
        var completed = new ToddlerVisit(choice, visit);
        row.FirstVisit ??= completed;
        row.Completed++;
        if (choice.Outcome == "handoff")
        {
            row.FirstSharedVisit ??= completed;
            row.SharedVisits++;
        }
    }

    private IEnumerable<CityEvent> ToddlerMemories(CityChild c, int id)
    {
        if (ToddlerCare?.Households.GetValueOrDefault(c.Id) is not {} r) yield break;
        foreach (var choice in r.First.Values.Append(r.Latest).Append(r.FirstSharedVisit?.Decision))
        {
            if (choice?.Request is {} req && req.ResidentId == id) yield return req;
            if (choice?.Answer is {} ans && ans.ResidentId == id) yield return ans;
        }
        if (r.FirstSharedVisit?.Care.Finished is {} end && end.ResidentId == id) yield return end;
    }

    private void VerifyToddlerCare()
    {
        if (ToddlerCare is not {} p) return;
        if (p.Opened < Families!.Opened || p.Opened > tick || !Families.Proceed)
            throw new InvalidDataException("Invalid toddler care opening.");
        foreach (var (id, r) in p.Households)
        {
            if (BornResident(id) is not {} c || r.Latest is not {} latest || r.Completed < r.SharedVisits ||
                r.SharedVisits < 0 || r.SharedVisits > r.Decisions.GetValueOrDefault("handoff") ||
                r.Completed > c.Visits || r.Decisions.Any(x => x.Value < 1) ||
                !r.First.Keys.SequenceEqual(r.Decisions.Keys) || r.Completed > r.Decisions.Values.Sum() ||
                (r.Completed == 0) != (r.FirstVisit == null) || (r.SharedVisits == 0) != (r.FirstSharedVisit == null) ||
                (Division?.Families.GetValueOrDefault(id)?.Latest?.Carer ?? latest.Responsible) != c.With ||
                !r.First.ContainsKey(latest.Outcome))
                throw new InvalidDataException("Unreconciled toddler caregiver or supervision ledger.");
            void Decision(ToddlerDecision d)
            {
                bool asked = d.Outcome is "handoff" or "declined";
                if (d.Child != c.Id || !IsToddler(c, d.Day) || d.Day < p.Opened / DayMinutes || d.Day > latest.Day || d.Day > tick / DayMinutes ||
                    d.Incumbent != c.Parent && d.Incumbent != c.OtherParent || d.Other != (d.Incumbent == c.Parent ? c.OtherParent : c.Parent) ||
                    d.Responsible != (d.Outcome == "handoff" ? d.Other : d.Incumbent) || (uint)d.IncumbentPlace >= MapSize*MapSize ||
                    (uint)d.OtherPlace >= MapSize*MapSize || d.Outcome is not ("handoff" or "declined" or "apart" or "unavailable" or "retain") ||
                    p.AllowHandoff == (d.Outcome == "retain") || d.Trust is < -6 or > 6 || d.Fatigue is < 0 or > 100 ||
                    d.Draw != DailyDraw(d.Other-1, d.Day, 2357) || d.Threshold != Math.Clamp(SharingPreference(d.Other-1) + 4*d.Trust - d.Fatigue/3, 5, 95) ||
                    asked != d.Request.HasValue || asked != d.Answer.HasValue)
                    throw new InvalidDataException("Invalid toddler household decision.");
                if (asked && (d.Request is not {} req || d.Answer is not {} ans || req.Kind != "toddler_care_request" ||
                    (d.Draw < d.Threshold) != (d.Outcome == "handoff") || ans.Kind != (d.Outcome == "handoff" ? "toddler_care_yes" : "toddler_care_no") ||
                    req.ResidentId != d.Incumbent || ans.ResidentId != d.Other || req.Tick != ans.Tick || req.Tick / DayMinutes != d.Day ||
                    req.Tick < p.Opened || req.Tick > tick || req.Id <= c.Birth.Id || ans.Id != req.Id+1 ||
                    req.Id > residents[d.Incumbent-1].LastEventId || ans.Id > residents[d.Other-1].LastEventId ||
                    d.IncumbentPlace != d.OtherPlace || d.IncumbentPlace != HomeAtReceipt(d.Incumbent, req.Tick, req.Id) ||
                    d.OtherPlace != HomeAtReceipt(d.Other, ans.Tick, ans.Id)))
                    throw new InvalidDataException("Toddler handoff lacks both parents' receipts at the same home.");
            }
            Decision(latest);
            foreach (var (reason,d) in r.First)
            {
                if (reason != d.Outcome) throw new InvalidDataException("Wrong first toddler decision.");
                Decision(d);
            }
            void Completed(ToddlerVisit v)
            {
                Decision(v.Decision);
                var appointment = v.Care.Visit;
                VerifyCompletedCare(c, v.Care);
                if (appointment.Guardian != v.Decision.Responsible || appointment.Start / DayMinutes != v.Decision.Day ||
                    appointment.Began.Kind != "toddler_care_start" || appointment.Began.Id <= (v.Decision.Answer?.Id ?? c.Birth.Id))
                    throw new InvalidDataException("Toddler supervision lacks an elapsed interval or meal accounting.");
            }
            if (r.FirstVisit is {} first) Completed(first);
            if (r.FirstSharedVisit is {} shared)
            {
                if (shared.Decision.Outcome != "handoff") throw new InvalidDataException("A retained duty counted as a transfer.");
                Completed(shared);
            }
            if (c.Active is { Began.Kind: "toddler_care_start" } active && (active.Guardian != latest.Responsible || active.Start / DayMinutes != latest.Day))
                throw new InvalidDataException("Active supervision disagrees with toddler custody.");
        }
    }
}
