namespace Brickward.CombinedLoad;

// The visitor files their failed checkout at this shop. The report contains only facts available there.
public sealed record PickupRequest(int Shop, int Place, int Child, CityEvent Failure, int Prepared, int Taken,
    long FreeCents, long FreeStock);
public sealed record PickupService(NoticePayment Payment, PickupLabor Labor, CityEvent Failure, CityEvent Collection,
    int Eater, long BackroomBefore, long Reserved);
public sealed class PickupHiringSite
{
    public long Reports { get; set; }
    public long Unfunded { get; set; }
    public long Offers { get; set; }
    public long Booked { get; set; }
    public long Paid { get; set; }
    public long Prepared { get; set; }
    public long Served { get; set; }
    public long ChildrenFed { get; set; }
    public PickupRequest? FirstReport { get; set; }
    public PickupRequest? FirstUnfunded { get; set; }
    public PickupRequest? Offer { get; set; }
    public NoticeJob? LastBooking { get; set; }
    public NoticePayment? LastPayment { get; set; }
    public PickupService? FirstService { get; set; }
    public PickupService? FirstChildService { get; set; }
}
public sealed class PickupHiring
{
    public int Opened { get; init; }
    public bool Respond { get; init; }
    public SortedDictionary<int, PickupHiringSite> Sites { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private PickupHiring? PickupJobs => FamilyPickup?.Hiring;

    public void SetPickupHiring(string mode)
    {
        if (mode is not ("observe" or "respond") || FamilyPickup is not { CanShare: true } family ||
            Town.District == null || hasPartialAdvance)
            throw new ArgumentException("Use --pickup-hiring observe or respond with family food pickup in a settled district.");
        if (family.Hiring is {} old && old.Respond != (mode == "respond"))
            throw new ArgumentException("Restore the source to change pickup hiring.");
        family.Hiring ??= new() { Opened = tick, Respond = mode == "respond" };
        Town.District.LocalTrade ??= new();
    }

    private void ReportPickupShortfall(CityChild child, int shop, CityEvent failure)
    {
        if (PickupJobs is not {} market) return;
        var store = Town.FoodPickup!.Shops[shop];
        var report = new PickupRequest(shop, shops[shop], child.Id, failure, store.PreparedToday, store.ServedToday,
            shopCash[shop] - Town.ShopReservedPayroll[shop], Town.Backroom[shop] - Town.Reserved[shop]);
        if (!market.Sites.TryGetValue(shop, out var site)) market.Sites.Add(shop, site = new());
        site.Reports++;
        site.FirstReport ??= report;
        if (!market.Respond) return;
        if (report.FreeCents < 2 * OpeningPay)
        {
            site.Unfunded++;
            site.FirstUnfunded ??= report;
            return;
        }
        if (report.FreeStock < 2 || site.Offer is {} pending && tick - pending.Failure.Tick <= 2 * DayMinutes) return;
        LocalTrade!.Sites.TryAdd(shop, new());
        site.Offers++;
        site.Offer = report;
    }

    private bool ReadPickupOpening(int i, int shop)
    {
        if (PickupJobs?.Sites.GetValueOrDefault(shop)?.Offer is not {} offer ||
            tick - offer.Failure.Tick > 2 * DayMinutes || residents[i].Place != shops[shop] || ShopClosedForWaste(shop))
            return false;
        LocalTrade!.LastNotice[i] = new(shop, tick) { Pickup = offer };
        LocalTrade.Sites[shop].Sightings++;
        return true;
    }

    private bool PickupOpeningAvailable(int shop, PickupRequest report) =>
        PickupJobs is { Respond: true } m && m.Sites.TryGetValue(shop, out var site) && site.Offer == report &&
        tick - report.Failure.Tick <= 2 * DayMinutes && site.LastBooking?.BookedAt / DayMinutes != tick / DayMinutes &&
        shopCash[shop] - Town.ShopReservedPayroll[shop] >= 2 * OpeningPay;

    private void BookPickupOpening(int shop, NoticeJob booking)
    {
        var site = PickupJobs!.Sites[shop];
        site.Booked++;
        site.Offer = null;
        site.LastBooking = booking;
    }

    private void FinishPickupOpening(int shop, NoticePayment payment)
    {
        var site = PickupJobs!.Sites[shop];
        if (site.LastBooking != payment.Booking) throw new InvalidOperationException("Wrong worker settled the pickup shift.");
        site.Paid++;
        site.LastPayment = payment;
        var lot = Town.FoodPickup!.Shops[shop].Lots.LastOrDefault();
        if (lot?.WageReceipt == payment.WageReceipt) site.Prepared += lot.Slots;
    }

    private void RecordHiredPickup(int shop, PickupLabor labor, CityEvent failure, CityEvent meal, int? child, long stock, long reserved)
    {
        if (PickupJobs?.Sites.GetValueOrDefault(shop) is not {} site || site.LastPayment is not {} pay ||
            labor.WageReceipt != pay.WageReceipt) return;
        site.Served++;
        if (child.HasValue) site.ChildrenFed++;
        if (site.FirstService != null && (!child.HasValue || site.FirstChildService != null)) return;
        var served = new PickupService(pay, labor, failure, meal, child ?? meal.ResidentId, stock, reserved);
        site.FirstService ??= served;
        if (child.HasValue) site.FirstChildService ??= served;
    }

    private bool ValidRequest(PickupRequest r, int shop) => PickupJobs is {} m && (uint)shop < shops.Length &&
        r.Shop == shop && r.Place == shops[shop] && BornResident(r.Child) is {} c &&
        (r.Failure.ResidentId == c.Parent || r.Failure.ResidentId == c.OtherParent) &&
        r.Failure.Kind is "purchase_missed" or "waste_closure" && r.Failure.Tick >= c.Birth.Tick &&
        PickupAgeEligible(c, r.Failure.Tick) &&
        r.Failure.Tick >= m.Opened && r.Failure.Tick <= tick && r.Failure.Id > c.Birth.Id &&
        r.Failure.Id <= residents[r.Failure.ResidentId-1].LastEventId &&
        !Town.Memories[r.Failure.ResidentId-1].Any(e => e.Id == r.Failure.Id && e != r.Failure) &&
        r.Prepared > 0 && r.Prepared <= PickupDailyLimit && r.Taken == r.Prepared && r.FreeCents >= 0 && r.FreeStock >= 0;

    private bool ValidLocalLead(int shop, int seenAt, int founder, PickupRequest? r) =>
        r == null ? ValidNotice(shop, seenAt, founder) : founder == 0 && PickupJobs is { Respond: true } m &&
        m.Sites.ContainsKey(shop) && LocalTrade!.Sites.ContainsKey(shop) && ValidRequest(r, shop) &&
        r.FreeCents >= 2 * OpeningPay && r.FreeStock >= 2 && seenAt >= r.Failure.Tick && seenAt - r.Failure.Tick <= 2 * DayMinutes;

    private void VerifyPickupHiring()
    {
        if (PickupJobs is not {} m) return;
        if (LocalTrade == null || FamilyPickup is not { CanShare: true } f || m.Opened < f.Opened || m.Opened > tick)
            throw new InvalidDataException("Pickup hiring has no shared family or employment ledger.");
        long reports = 0;
        foreach (var (shop, s) in m.Sites)
        {
            reports += s.Reports;
            if (s.FirstReport is not {} first || !ValidRequest(first, shop) || s.Reports < 1 ||
                s.Unfunded < 0 || s.Offers < 0 || s.Unfunded + s.Offers > s.Reports || s.Paid < 0 ||
                s.Paid > s.Booked || s.Booked > s.Offers || s.Prepared < s.Served || s.Served < s.ChildrenFed ||
                s.ChildrenFed < 0 || s.Prepared > 4 * s.Paid || !m.Respond && s.Unfunded + s.Offers != 0 ||
                (s.Unfunded == 0) != (s.FirstUnfunded == null) ||
                s.FirstUnfunded is {} poor && (!ValidRequest(poor, shop) || poor.FreeCents >= 2 * OpeningPay) ||
                s.Offer is {} offer && (s.Offers <= s.Booked || !ValidLocalLead(shop, offer.Failure.Tick, 0, offer)) ||
                (s.Booked == 0) != (s.LastBooking == null) || (s.Paid == 0) != (s.LastPayment == null) ||
                (s.Served == 0) != (s.FirstService == null) || (s.ChildrenFed == 0) != (s.FirstChildService == null))
                throw new InvalidDataException("Shop pickup reports, paid work and servings disagree.");
            if (s.LastBooking is {} b)
            {
                CheckJob(b, shop);
                bool active = LocalTrade.Bookings.GetValueOrDefault(b.Resident - 1) == b;
                if (s.Booked - s.Paid != (active ? 1 : 0) || !active && s.LastPayment?.Booking != b)
                    throw new InvalidDataException("A pickup shift lost its funded booking.");
            }
            if (s.LastPayment is {} paid) CheckPay(paid, shop);
            if (s.FirstService is {} served) CheckService(served, shop, false);
            if (s.FirstChildService is {} childService) CheckService(childService, shop, true);
        }
        if (reports > f.Children.Values.Sum(c => c.Counts.GetValueOrDefault("today's slots exhausted")))
            throw new InvalidDataException("More shortfall reports than local visits.");

        void CheckJob(NoticeJob b, int shop)
        {
            if (b.Pickup == null || b.Freight || b.Shop != shop || !ValidLocalLead(shop, b.SawAt, b.VentureOwner, b.Pickup) ||
                b.Resident < 1 || b.Resident > residents.Length || b.SawAt > b.BookedAt || b.BookedAt > tick ||
                b.BookedAt - b.Pickup.Failure.Tick > 2 * DayMinutes)
                throw new InvalidDataException("Pickup job lacks a valid local report and sighting.");
        }
        void CheckPay(NoticePayment p, int shop)
        {
            CheckJob(p.Booking, shop);
            if (p.Portions is < 1 or > 24 || p.PaidAt < p.Booking.BookedAt + OpeningShiftMinutes)
                throw new InvalidDataException("Work exceeds the pickup batch or was paid before the shift finished.");
            VerifyNoticePayment(p, shop, false, p.Portions);
        }
        void CheckService(PickupService s, int shop, bool infantOnly)
        {
            CheckPay(s.Payment, shop);
            int i = s.Collection.ResidentId - 1;
            int? child = s.Eater == i + 1 ? null : s.Eater;
            if ((uint)i >= residents.Length || infantOnly && !child.HasValue || s.Labor.WageReceipt != s.Payment.WageReceipt ||
                s.Labor.WorkerId != s.Payment.Booking.Resident || s.Labor.Tick != s.Payment.PaidAt ||
                s.Labor.StockedPortions != s.Payment.Portions || s.Labor.WageReceipt >= s.Failure.Id ||
                !ValidPickupLabor(s.Labor, m.Opened, s.Collection.Tick / DayMinutes) ||
                !ValidPickupPair(s.Failure, s.Collection, i, m.Opened) || !ValidChildCollection(i+1, child, s.Collection) ||
                s.Reserved < 0 || s.BackroomBefore <= s.Reserved)
                throw new InvalidDataException("Pickup service lacks the extra worker's paid lot.");
        }
    }
}
