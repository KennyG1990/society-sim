namespace Brickward.CombinedLoad;

public sealed record CareRoute(int From, int Arrival, int OriginalDeparture, int ParentDeparture, long LessonReceipt);
public sealed record CareLeg(SitterBooking Booking, bool Returning, int Due);
public sealed class ContactCare
{
    public SortedDictionary<int, CareLeg> Trips { get; set; } = [];
    public SortedSet<int> MorningVisitors { get; set; } = [];
    public long Invitations { get; set; }
    public long TooFar { get; set; }
    public long Departures { get; set; }
    public long Handoffs { get; set; }
    public long Returned { get; set; }
    public SitterBooking? FirstTrip { get; set; }
    public CareSettlement? FirstSettlement { get; set; }
}

public sealed partial class CitySimulation
{
    private ContactCare? CareContacts => CareMarket?.Coverage?.Contacts;
    private readonly Dictionary<int, int> displacedCareDepartures = [];

    private void TryContactCare(int g)
    {
        if (CareContacts is not {} contacts || Town.Culture is not {} culture ||
            !CareMarket!.Customers.TryGetValue(g + 1, out var customer) || customer.Sitter != 0 ||
            Town.PlayerDay == tick / DayMinutes && Town.PlayerFor == g + 1 ||
            !YoungDependent(g, tick / DayMinutes) || !CanParentWork(g) ||
            culture.Learnt[g] is not {} lesson || culture.Teacher[g] == 0) return;
        int i = culture.Teacher[g] - 1, home = residents[g].Home;
        if (residents[i].Home == home || CareMarket.Coverage!.Declined.GetValueOrDefault(g + 1)?.Contains(i + 1) == true) return;
        long fee = CareFee(g);
        if (fee < OpeningPay) return;
        contacts.Invitations++;
        if (!WillSit(i, g, tick / DayMinutes, fee, visiting: true)) return;
        int arrival = checked(tick + RouteMinutes(residents[i].Home, home));
        bool missesDeparture = arrival >= Town.NextDue[g];
        if (missesDeparture || Needs != null && !CanReach(i, home))
        {
            contacts.TooFar++;
            RememberCareDistance(g, i, lesson.Id, arrival - tick);
            customer.LastDecision = missesDeparture ? "My contact could not reach us before I had to leave." :
                "My contact had no transport for this journey.";
            return;
        }

        var route = new CareRoute(residents[i].Home, arrival, Town.NextDue[i], Town.NextDue[g], lesson.Id);
        var b = new SitterBooking(g + 1, g + 2, i + 1, home, tick, tick / DayMinutes, fee) { Route = route };
        displacedCareDepartures.Add(i, route.OriginalDeparture);
        BookCare(b);
        contacts.Trips.Add(b.Sitter, new(b, false, arrival));
        contacts.MorningVisitors.Add(b.Sitter);
        SettleCreativeDay(i);
        CivicHousingRest(i);
        contacts.FirstTrip ??= b;
        contacts.Departures++;
        customer.LastDecision = "My former teacher accepted my message and is on the way.";
        Emit(g, "childcare_contact", $"I messaged resident {b.Sitter}, who taught me at the plaza. We agreed on {fee} cents if they could cover care until noon.");
        BeginTrip(i, home, ActionKind.CareVisitArrive, $"I left my home to watch resident {b.Child} at building {home}.");
    }

    // All offers run in same-minute batches before ordinary departures. Remove displaced
    // appointments in one pass for the whole town, preserving priority and insertion order.
    private void FinishCareDispatch()
    {
        if (displacedCareDepartures.Count == 0) return;
        var remaining = calendar.UnorderedItems.Where(item =>
            item.Element.Kind != ActionKind.LeaveHome ||
            !displacedCareDepartures.TryGetValue(item.Element.Index, out int due) || due != item.Priority.Tick).ToArray();
        if (calendar.Count - remaining.Length != displacedCareDepartures.Count)
            throw new InvalidOperationException("A visiting sitter did not own a free morning departure.");
        displacedCareDepartures.Clear();
        calendar.Clear();
        calendar.EnqueueRange(remaining);
    }

    private (string, int) CareJourneySchedule(ActionKind kind, int i)
    {
        var b = CareContacts!.Trips[i + 1].Booking;
        return kind == ActionKind.CareVisitReturn ? ("returning from a care visit", b.Route!.From) :
            ("visiting a family for care", b.Home);
    }

    private void ArriveForContactCare(int i, ActionKind kind)
    {
        var contacts = CareContacts!;
        var leg = contacts.Trips[i + 1];
        var b = leg.Booking;
        var route = b.Route!;
        int g = b.Guardian - 1;
        if (kind == ActionKind.CareVisitReturn)
        {
            EndTrip(i, route.From, "I reached my own home after the childcare visit fell through.");
            contacts.Trips.Remove(b.Sitter);
            contacts.Returned++;
            if (tick <= route.OriginalDeparture)
                Enqueue(ActionKind.LeaveHome, i, route.OriginalDeparture);
            else
            {
                Emit(i, "missed_shift", "I returned after my normal departure time.");
                SpendFreeMorning(i);
            }
            return;
        }
        EndTrip(i, b.Home, $"I arrived at building {b.Home} to meet resident {b.Guardian}.");
        bool booked = CareMarket!.Bookings.GetValueOrDefault(b.Sitter) == b;
        if (!booked || !AtCareHome(g, b.Home, "providing care") || !AtCareHome(g + 1, b.Home, "receiving care") ||
            !FundedCareShift(g) || !FitForAppointment(i, CareEnd - tick % DayMinutes) || !AcceptCarePay(i, b.Fee) ||
            InCustody(i) || HasCourtAppointment(i) || Town.Civic!.Orders[i] != null)
        {
            if (booked) RefundCare(b, "The visit could no longer cover a funded shift when the sitter arrived.");
            int due = checked(tick + RouteMinutes(b.Home, route.From));
            contacts.Trips[b.Sitter] = new(b, true, due);
            BeginTrip(i, route.From, ActionKind.CareVisitReturn, "The family did not hand over care. I headed home.");
            return;
        }

        contacts.Trips.Remove(b.Sitter);
        contacts.Handoffs++;
        ReserveShift(g, Math.Min(24, UnfilledDemand(jobs[g].Shop)));
        CareMarket.Bookings[b.Sitter] = b with { Handoff = tick };
        // The guardian covered the interval between morning roll call and the physical handoff.
        if (CounterWork?.OffDuty is {} hours)
        {
            ref var row = ref hours.People[g];
            if (row.Day != b.Day) row = new() { Day = b.Day };
            row.Care += tick - Math.Max(b.OfferedAt, hours.EnabledAt);
            row.LastEnd = tick;
        }
        Town.Activity[g] = "at home";
        Emit(g, "care_covered", $"Resident {b.Sitter} reached us. I handed care over for the rest of the morning.");
        Emit(g + 1, "care_witness", $"I saw resident {b.Sitter} arrive and take over from resident {b.Guardian}.");
        Emit(i, "childcare_handoff", $"I took over care of resident {b.Child} from their guardian at building {b.Home}.");
        Enqueue(ActionKind.PaidCareFinish, i, checked(b.Day * DayMinutes + CareEnd));
    }

    private void CheckCareJourneyAppointment(string kind, int i, int due)
    {
        var trip = CareContacts?.Trips.GetValueOrDefault(i + 1);
        if (trip == null && kind is not ("CareVisitArrive" or "CareVisitReturn")) return;
        if (trip == null || kind != (trip.Returning ? "CareVisitReturn" : "CareVisitArrive") || due != trip.Due)
            throw new InvalidDataException("Care journey and resident calendar disagree.");
    }

    private void VerifyContactCare(PaidCareMarket market)
    {
        var contacts = CareContacts;
        void VerifyRoute(SitterBooking b)
        {
            var r = b.Route;
            if (contacts == null || r == null || (uint)(b.Guardian - 1) >= residents.Length ||
                (uint)(b.Sitter - 1) >= residents.Length || b.Child != b.Guardian + 1 || b.Child > residents.Length ||
                (uint)r.From >= Roads.Size * Roads.Size || (uint)b.Home >= Roads.Size * Roads.Size ||
                r.From == b.Home || Town.Culture?.Teacher[b.Guardian - 1] != b.Sitter ||
                Town.Culture.Learnt[b.Guardian - 1] is not {} lesson || r.LessonReceipt != lesson.Id || lesson.Tick > b.OfferedAt ||
                b.OfferedAt != (long)b.Day * DayMinutes + CareStart || b.OfferedAt > tick ||
                r.Arrival <= b.OfferedAt || r.Arrival >= r.ParentDeparture ||
                r.ParentDeparture > (long)b.Day * DayMinutes + CareEnd || r.OriginalDeparture <= b.OfferedAt ||
                r.OriginalDeparture >= (long)b.Day * DayMinutes + CareEnd || b.Fee < OpeningPay)
                throw new InvalidDataException("Invalid contact care route or lesson.");
        }
        foreach (var b in market.Bookings.Values)
            if (b.Route != null)
            {
                VerifyRoute(b);
                if (b.Handoff < 0 && contacts!.Trips.GetValueOrDefault(b.Sitter)?.Booking != b)
                    throw new InvalidDataException("Traveling care appointment lost its sitter.");
            }
        if (contacts == null) return;
        if (market.Coverage?.SeekReplacement != true || contacts.Invitations < 0 || contacts.TooFar < 0 ||
            contacts.MorningVisitors.Any(id => (uint)(id - 1) >= residents.Length) ||
            contacts.MorningVisitors.Count > contacts.Departures ||
            contacts.Departures < 0 || contacts.Departures > contacts.Invitations - contacts.TooFar ||
            contacts.Handoffs < 0 || contacts.Returned < 0 ||
            contacts.Departures != contacts.Trips.Count + contacts.Handoffs + contacts.Returned ||
            (contacts.Departures > 0) != (contacts.FirstTrip != null))
            throw new InvalidDataException("Invalid contact care totals.");
        if (contacts.FirstTrip is {} first) VerifyRoute(first);
        if (contacts.FirstSettlement is {} outcome &&
            ((outcome.Booking with { Handoff = -1 }) != contacts.FirstTrip || outcome.Before < 0 ||
             outcome.Tick < outcome.Booking.OfferedAt || outcome.Tick > tick ||
             !(outcome.Outcome == "paid" && outcome.Booking.Handoff == outcome.Booking.Route!.Arrival &&
               outcome.Tick == (long)outcome.Booking.Day * DayMinutes + CareEnd &&
               outcome.After - outcome.Before == outcome.Booking.Fee - outcome.Booking.Fee / 25 ||
               outcome.Outcome == "refunded" && outcome.Booking.Handoff == -1 && outcome.Tick <= outcome.Booking.Route!.Arrival &&
               outcome.After - outcome.Before == outcome.Booking.Fee)))
            throw new InvalidDataException("Invalid first contact care settlement.");
        foreach (var (id, leg) in contacts.Trips)
        {
            var b = leg.Booking;
            VerifyRoute(b);
            var r = b.Route!;
            bool booked = market.Bookings.TryGetValue(id, out var live);
            bool refunded = market.Customers.GetValueOrDefault(b.Guardian)?.LastSettlement is { Outcome: "refunded" } last &&
                last.Booking == b && last.After - last.Before == b.Fee && last.Tick >= b.OfferedAt && last.Tick <= tick;
            if (id != b.Sitter || !contacts.MorningVisitors.Contains(id) || b.Handoff >= 0 || residents[id - 1].Home != r.From ||
                (!booked && !refunded || booked && live != b) ||
                residents[id - 1].Place != (leg.Returning ? b.Home : r.From) ||
                leg.Due <= tick || leg.Returning && (tick < r.Arrival || booked) ||
                !leg.Returning && (leg.Due != r.Arrival || Town.NextDue[b.Guardian - 1] != r.ParentDeparture))
                throw new InvalidDataException("Invalid contact care trip in progress.");
        }
    }
}
