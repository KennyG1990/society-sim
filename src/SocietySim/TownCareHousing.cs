namespace Brickward.CombinedLoad;

public sealed record CareAccessReply(int Guardian, int Sitter, int Home, int From, long Lesson,
    long Receipt, int At, int Departure, int Journey, int TravelLimit);
public sealed record CareAccessHistory(CareAccessReply Latest, CareAccessReply? Previous);
public sealed record CareMoveReason(CareAccessHistory History, int EstimatedMinutes);
public sealed class CareHousing
{
    public bool ConsiderAccess { get; set; }
    public SortedDictionary<int, CareAccessHistory> Replies { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const int CareRecallDays = 14;
    public object? CareHousingReport(int id) => HousingPlan?.Care is {} care ? new {
        care.ConsiderAccess, householdsWithReplies = care.Replies.Count,
        recentReplies = care.Replies.GetValueOrDefault(id),
        permit = HousingPlan.Sites.FirstOrDefault(p => p.BuyerId == id && p.CareReason != null)
    } : null;

    public void EnableCareHousing(string mode)
    {
        if (mode is not ("commute" or "access")) throw new ArgumentException("Choose --care-housing commute or access.");
        EnableCareCoverage("contacts");
        if (HousingPlan!.Care is {} prior && prior.ConsiderAccess != (mode == "access"))
            throw new ArgumentException("Restore the original slot to change --care-housing.");
        HousingPlan.Care ??= new() { ConsiderAccess = mode == "access" };
    }

    private void RememberCareDistance(int g, int sitter, long lesson, int minutes)
    {
        if (HousingPlan?.Care is not {} care) return;
        care.Replies.TryGetValue(g + 1, out var prior);
        if (prior?.Latest.At == tick) return;
        Emit(g, "care_access", $"Resident {sitter + 1} was willing. Their trip from {residents[sitter].Home} to my home would take {minutes} minutes.");
        var adult = Needs?.People[sitter];
        var reply = new CareAccessReply(g + 1, sitter + 1, residents[g].Home, residents[sitter].Home, lesson,
            residents[g].LastEventId, tick, Town.NextDue[g], minutes, adult is { HasCar: false } ? adult.WalkLimit : int.MaxValue);
        var previous = prior?.Latest;
        if (previous != null && !SameCareRoute(previous, reply)) previous = null;
        care.Replies[g + 1] = new(reply, previous);
    }

    private static bool SameCareRoute(CareAccessReply a, CareAccessReply b) =>
        a.Guardian == b.Guardian && a.Sitter == b.Sitter && a.Home == b.Home && a.From == b.From && a.Lesson == b.Lesson;

    private static bool ReachableForCare(CareAccessReply reply, int journey) =>
        journey < reply.Departure - reply.At && journey <= reply.TravelLimit;

    private CareMoveReason? CareReason(int i, int destination)
    {
        if (HousingPlan?.Care is not { ConsiderAccess: true } care || !care.Replies.TryGetValue(i + 1, out var h) ||
            h.Previous is not {} earlier || tick - earlier.At > CareRecallDays * DayMinutes ||
            residents[i].Home != h.Latest.Home || !YoungDependent(i, tick / DayMinutes) ||
            Town.Social!.PartnerId[i] != i + 2 || residents[h.Latest.Sitter - 1].Home != h.Latest.From) return null;
        int current = roads.Find(h.Latest.From, residents[i].Home);
        if (ReachableForCare(h.Latest, current) && ReachableForCare(earlier, current)) return null;
        int journey = roads.Find(h.Latest.From, destination);
        return ReachableForCare(h.Latest, journey) && ReachableForCare(earlier, journey) ? new(h, journey) : null;
    }

    private void VerifyCareHousing()
    {
        if (HousingPlan?.Care is not {} care) return;
        if (CareContacts == null || care.Replies == null || care.Replies.Count > residents.Length)
            throw new InvalidDataException("Invalid care housing profile.");
        var historical = new Roads();
        int Distance(int from, int to, int at)
        {
            historical.CenterBridgeClosed = at >= FirstRoadClosure && at < RoadReopening;
            return historical.Find(from, to);
        }
        bool Valid(CareAccessReply r, int id)
        {
            if (r.Guardian != id || (uint)(id - 1) >= residents.Length - 1 || (uint)(r.Sitter - 1) >= residents.Length ||
                (uint)r.Home >= Roads.Size * Roads.Size || (uint)r.From >= Roads.Size * Roads.Size || r.Home == r.From ||
                r.At < 0 || r.At > tick || r.At % DayMinutes != CareStart || r.Departure < r.At ||
                r.Departure >= r.At - CareStart + CareEnd || !YoungDependent(id - 1, r.At / DayMinutes) || !DueForCare(id - 1, r.At / DayMinutes) ||
                Town.Culture?.Teacher[id - 1] != r.Sitter || Town.Culture.Learnt[id - 1] is not {} lesson ||
                r.Lesson != lesson.Id || lesson.Tick > r.At || r.Receipt <= lesson.Id || r.Receipt > residents[id - 1].LastEventId ||
                r.Home != HomeAtReceipt(id, r.At, r.Receipt) || r.From != HomeAtReceipt(r.Sitter, r.At, r.Receipt) ||
                r.Journey != Distance(r.From, r.Home, r.At)) return false;
            var adult = Needs?.People[r.Sitter - 1];
            return r.TravelLimit == (adult is { HasCar: false } ? adult.WalkLimit : int.MaxValue) &&
                !ReachableForCare(r, r.Journey);
        }
        bool ValidHistory(CareAccessHistory h, int id) => h != null && h.Latest != null && Valid(h.Latest, id) &&
            (h.Previous == null || Valid(h.Previous, id) && SameCareRoute(h.Previous, h.Latest) &&
                h.Previous.At < h.Latest.At && h.Previous.Receipt < h.Latest.Receipt);
        foreach (var (id, h) in care.Replies)
            if (!ValidHistory(h, id)) throw new InvalidDataException("Invalid household care route history.");
        foreach (var p in HousingPlan.Sites)
        {
            if (p.CareReason is not {} reason) continue;
            var h = reason.History;
            if (!care.ConsiderAccess || !ValidHistory(h, p.BuyerId) || h.Previous is not {} previous ||
                p.PartnerId != p.BuyerId + 1 || p.Origin != h.Latest.Home || h.Latest.At >= p.PermitTick ||
                h.Latest.Receipt >= p.PermitReceipt || HomeAtReceipt(h.Latest.Sitter, p.PermitTick, p.PermitReceipt) != h.Latest.From ||
                p.PermitTick - previous.At > CareRecallDays * DayMinutes ||
                reason.EstimatedMinutes != Distance(h.Latest.From, p.Tile, p.PermitTick) ||
                !ReachableForCare(h.Latest, reason.EstimatedMinutes) || !ReachableForCare(previous, reason.EstimatedMinutes) ||
                ReachableForCare(h.Latest, Distance(h.Latest.From, p.Origin, p.PermitTick)) &&
                ReachableForCare(previous, Distance(h.Latest.From, p.Origin, p.PermitTick)))
                throw new InvalidDataException("Invalid care-motivated housing permit.");
        }
    }
}
