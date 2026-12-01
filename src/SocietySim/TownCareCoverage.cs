namespace Brickward.CombinedLoad;

public sealed record ReplacementCare(CareSettlement Refund, string Reason, SitterBooking Replacement);
public sealed record CareCoverageSummary(bool SeekReplacement, long Searches, long Rebooked, ReplacementCare? First,
    CareSettlement? FirstOutcome, int Enrolled, int Booked, long Escrow, long Completed, long Refunded)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ContactCare? Contacts { get; init; }
}
public sealed class CareCoverage
{
    public required bool SeekReplacement { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ContactCare? Contacts { get; init; }
    public int Day { get; set; }
    public SortedDictionary<int, SortedSet<int>> Declined { get; set; } = [];
    public long Searches { get; set; }
    public long Rebooked { get; set; }
    public ReplacementCare? First { get; set; }
    public CareSettlement? FirstOutcome { get; set; }

    public void StartDay(int day)
    {
        if (Day == day) return;
        Declined.Clear();
        Contacts?.MorningVisitors.Clear();
        Day = day;
    }
}

public sealed partial class CitySimulation
{
    public void EnableCareCoverage(string mode)
    {
        if (mode is not ("first" or "replacement" or "contacts") || Town.District?.Housing?.Infill?.MixedSites != true ||
            Town.Social?.History == null)
            throw new ArgumentException("Choose --care-cover first, replacement or contacts in a mixed district with household history.");
        var market = Town.District.PaidCare ??= new();
        if (market.Coverage is {} previous)
        {
            if (previous.SeekReplacement != (mode != "first") || (previous.Contacts != null) != (mode == "contacts"))
                throw new ArgumentException("Restore the original slot to change --care-cover.");
            return;
        }
        market.Coverage = new() { SeekReplacement = mode != "first", Contacts = mode == "contacts" ? new() : null, Day = tick / DayMinutes };
        if (tick % DayMinutes < CareStart) OpenCareOffers();
    }

    public CareCoverageSummary? CareCoverageReport() => CareMarket?.Coverage is {} c ?
        new CareCoverageSummary(c.SeekReplacement, c.Searches, c.Rebooked, c.First, c.FirstOutcome,
            CareMarket.Customers.Count, CareMarket.Bookings.Count, CareMarket.Escrow,
            CareMarket.Completed, CareMarket.Refunded) { Contacts = c.Contacts } : null;

    private bool SeekAnotherSitter(SitterBooking previous)
    {
        if (CareMarket?.Coverage is not { SeekReplacement: true } cover) return false;
        int g = previous.Guardian - 1;
        if (Town.PlayerDay == previous.Day && Town.PlayerFor == previous.Guardian ||
            !YoungDependent(g, previous.Day) || !DueForCare(g, previous.Day) || !CanParentWork(g)) return false;
        var customer = CareMarket.Customers[previous.Guardian];
        var refund = customer.LastSettlement!;
        string reason = customer.LastDecision;
        cover.StartDay(previous.Day);
        if (!cover.Declined.TryGetValue(previous.Guardian, out var refused))
            cover.Declined.Add(previous.Guardian, refused = []);
        refused.Add(previous.Sitter);
        cover.Searches++;
        // Only physically present adults can hear the new offer. WillSit rechecks residence,
        // ability, competing paid work and commitments. The original applicant remains free to leave.
        OfferCare(g, FoundersAt(residents[g].Home).Select(id => id - 1), refused);
        if (customer.Sitter == 0) return false;
        cover.Rebooked++;
        cover.First ??= new(refund, reason, CareMarket.Bookings[customer.Sitter]);
        return true;
    }

    private void SettleFirstReplacement(CareSettlement result)
    {
        if (CareContacts is { FirstTrip: {} trip, FirstSettlement: null } contacts &&
            (result.Booking with { Handoff = -1 }) == trip)
            contacts.FirstSettlement = result;
        if (CareMarket?.Coverage is not { First: {} first, FirstOutcome: null } cover) return;
        if ((result.Booking with { Handoff = -1 }) == first.Replacement) cover.FirstOutcome = result;
    }

    private void VerifyCareCoverage(PaidCareMarket market, CareCoverage cover)
    {
        int day = tick / DayMinutes;
        if (cover.Day < 0 || cover.Day > day || cover.Day < day - (tick % DayMinutes < CareStart ? 1 : 0) ||
            cover.Searches < 0 || cover.Searches > market.Refunded ||
            cover.Rebooked < 0 || cover.Rebooked > cover.Searches || (cover.First != null) != (cover.Rebooked > 0) ||
            !cover.SeekReplacement && (cover.Searches != 0 || cover.Declined.Count != 0))
            throw new InvalidDataException("Invalid replacement care totals.");
        foreach (var (guardian, sitters) in cover.Declined)
            if (!market.Customers.TryGetValue(guardian, out var customer) || sitters.Count == 0 ||
                sitters.Any(id => (uint)(id - 1) >= residents.Length || id == guardian || id == guardian + 1 || id == customer.Sitter))
                throw new InvalidDataException("Invalid withdrawn care candidates.");
        if (cover.First is not {} first)
        {
            if (cover.FirstOutcome != null) throw new InvalidDataException("Unbooked replacement care outcome.");
            return;
        }
        var old = first.Refund.Booking;
        var next = first.Replacement;
        if (string.IsNullOrWhiteSpace(first.Reason) || !market.Customers.ContainsKey(old.Guardian) || old.Child != old.Guardian + 1 ||
            (uint)(old.Child - 1) >= residents.Length || (uint)(old.Sitter - 1) >= residents.Length ||
            (uint)(next.Sitter - 1) >= residents.Length || old.Sitter == next.Sitter ||
            old.Sitter == old.Guardian || old.Sitter == old.Child || next.Sitter == old.Guardian || next.Sitter == old.Child ||
            old.Child != next.Child || old.Guardian != next.Guardian || next.Home != old.Home ||
            old.Day != next.Day || first.Refund.Outcome != "refunded" || old.Fee < OpeningPay || next.Fee < OpeningPay ||
            first.Refund.Before < 0 || first.Refund.After - first.Refund.Before != old.Fee ||
            first.Refund.Tick != next.OfferedAt || old.OfferedAt > next.OfferedAt || next.OfferedAt > tick ||
            next.OfferedAt / DayMinutes != next.Day || next.OfferedAt % DayMinutes > CareStart || old.Handoff != -1 || next.Handoff != -1)
            throw new InvalidDataException("Invalid replacement care agreement.");
        if (cover.FirstOutcome is {} outcome)
        {
            var b = outcome.Booking;
            if ((b with { Handoff = -1 }) != next || outcome.Tick < next.OfferedAt || outcome.Tick > tick || outcome.Before < 0 ||
                !(outcome.Outcome == "paid" && b.Handoff == (long)b.Day * DayMinutes + CareStart &&
                  outcome.Tick == (long)b.Day * DayMinutes + CareEnd && outcome.After - outcome.Before == b.Fee - b.Fee / 25 ||
                  outcome.Outcome == "refunded" && b.Handoff == -1 && outcome.Tick <= (long)b.Day * DayMinutes + CareStart &&
                  outcome.After - outcome.Before == b.Fee))
                throw new InvalidDataException("Invalid replacement care settlement.");
        }
        else if (!market.Bookings.TryGetValue(next.Sitter, out var current) || (current with { Handoff = -1 }) != next)
            throw new InvalidDataException("Replacement lost before care settlement.");
    }
}
