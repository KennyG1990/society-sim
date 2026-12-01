namespace Brickward.CombinedLoad;

public sealed record GroceryWaitBooking(int Resident, int Shop, int Tile, int StartedAt, int RetryAt,
    int Hunger, int Fatigue, long WalletCents, long ShelfPortions, CityEvent Closure, CityEvent Decision);

public sealed record GroceryWaitOutcome(GroceryWaitBooking Booking, CityEvent Outcome, int HungerBefore, long Portions,
    long ShelfBefore, long ShelfAfter, long WalletBefore, long WalletAfter);

public sealed class GroceryWaitState
{
    public bool Enabled { get; set; }
    public int EnabledAt { get; set; }
    public long Started { get; set; }
    public long PurchasedVisits { get; set; }
    public long MissedVisits { get; set; }
    public long PurchasedPortions { get; set; }
    public SortedDictionary<int, GroceryWaitBooking> Bookings { get; set; } = [];
    public GroceryWaitOutcome? FirstCompleted { get; set; }
}

public sealed partial class CitySimulation
{
    private const string WaitingForShop = "waiting for the shop to reopen";
    private static string WaitDecisionSummary(int shop, int opening) =>
        $"I was hungry and saw shop {shop} closed for refuse collection. I decided to stay here until minute {opening} for one more chance to buy food.";

    public void SetClosureWait(bool enabled)
    {
        if (hasPartialAdvance || Town.District is not { Housing.Infill.MixedSites: true, FoodTrades: not null } d || !HasFoodPickup)
            throw new InvalidOperationException("Shop reopening decisions require a settled mixed-housing world.");
        if (d.ClosureWait == null && enabled) d.ClosureWait = new GroceryWaitState { EnabledAt = tick };
        if (d.ClosureWait != null) d.ClosureWait.Enabled = enabled;
    }

    private bool TryWaitForGrocer(int i, int shop, CityEvent closure, MorningPlan? morning = null)
    {
        if (Town.District?.ClosureWait is not { Enabled: true } state) return false;
        var person = residents[i];
        int minutes = 30 - tick % 30;
        if (person.Hunger < 55 || minutes > 100 - person.Fatigue) return false;
        if (morning != null && tick % DayMinutes + minutes + RouteMinutes(person.Place, person.Home) > LatestHome(morning))
            return false;
        int opening = checked(tick + minutes);
        int remainingDay = DayMinutes - tick % DayMinutes - minutes;
        // Any home is reachable via a permanent river crossing in at most three map
        // widths, at up to three minutes per edge. Only late shoppers need a route quote.
        if (remainingDay <= 0 || remainingDay <= 9 * Roads.Size &&
            Math.Max(1, roads.Find(person.Place, person.Home)) >= remainingDay) return false;
        if (closure.Kind != "waste_closure" || closure.Tick != tick || closure.ResidentId != person.Id ||
            Town.FoodPickup!.LastAttempt[i] != closure.Id || Town.Memories[i][^1] != closure ||
            person.Place != shops[shop] || Town.GroceryShop[i] != shop || person.Cash < GroceryPrice(shop) ||
            shopStock[shop] < 1 || (tick / 30 + shop) % 4 != 0)
            throw new InvalidOperationException("Waiting requires this shopper's witnessed closure and unsuccessful pickup.");
        Emit(i, "grocery_wait", WaitDecisionSummary(shop, opening));
        state.Bookings.Add(person.Id, new(person.Id, shop, person.Place, tick, opening, person.Hunger,
            person.Fatigue, person.Cash, shopStock[shop], closure, Town.Memories[i][^1]));
        state.Started++;
        Enqueue(ActionKind.TownGroceryRetry, i, opening);
        return true;
    }

    private GroceryWaitBooking ReopeningAppointment(int i)
    {
        if (Town.District?.ClosureWait is not {} state || !state.Bookings.TryGetValue(i + 1, out var booking) || booking == null ||
            booking.RetryAt != tick || booking.Shop != Town.GroceryShop[i] || booking.Tile != residents[i].Place)
            throw new InvalidDataException("The shopper has no appointment at this reopening.");
        return booking;
    }

    private void SettleGroceryWait(GroceryWaitBooking booking, CityEvent outcome, int hunger, long portions, long wallet, long shelf)
    {
        var state = Town.District!.ClosureWait!;
        state.Bookings.Remove(booking.Resident);
        if (portions > 0) state.PurchasedVisits++;
        else state.MissedVisits++;
        state.PurchasedPortions += portions;
        state.FirstCompleted ??= new(booking, outcome, hunger, portions, shelf, shopStock[booking.Shop],
            wallet, residents[booking.Resident - 1].Cash);
    }

    private IEnumerable<CityEvent> PersonalWaitReceipts(int id)
    {
        if (Town.District?.ClosureWait is not {} state) yield break;
        if (state.Bookings.TryGetValue(id, out var pending))
        {
            yield return pending.Closure;
            yield return pending.Decision;
        }
        if (state.FirstCompleted is {} first && first.Booking.Resident == id)
        {
            yield return first.Booking.Closure;
            yield return first.Booking.Decision;
            yield return first.Outcome;
        }
    }

    private object ClosureWaitReport()
    {
        var state = Town.District?.ClosureWait;
        var first = state?.FirstCompleted;
        return new {
            enabled = state?.Enabled ?? false, started = state?.Started ?? 0,
            completed = (state?.PurchasedVisits ?? 0) + (state?.MissedVisits ?? 0),
            purchasedVisits = state?.PurchasedVisits ?? 0, missedVisits = state?.MissedVisits ?? 0,
            purchasedPortions = state?.PurchasedPortions ?? 0, pending = state?.Bookings.Count ?? 0,
            firstCompleted = first == null ? null : new {
                first.Booking.Resident, first.Booking.Shop, first.Booking.Tile, first.Booking.StartedAt,
                first.Booking.RetryAt, first.Booking.Closure, first.Booking.Decision, first.Outcome, first.Portions,
                priceCents = GroceryPrice(first.Booking.Shop), first.HungerBefore, first.ShelfBefore, first.ShelfAfter,
                first.WalletBefore, first.WalletAfter, debitCents = first.WalletBefore - first.WalletAfter
            }
        };
    }

    private void CheckWaitBooking(GroceryWaitBooking b, int enabledAt)
    {
        if (b is null || (uint)(b.Resident - 1) >= residents.Length || (uint)b.Shop >= ShopCount ||
            b.Tile != shops[b.Shop] || b.StartedAt < enabledAt || b.StartedAt > tick ||
            b.RetryAt != (long)b.StartedAt + (30 - b.StartedAt % 30) || b.RetryAt / DayMinutes != b.StartedAt / DayMinutes ||
            (b.StartedAt / 30 + b.Shop) % 4 != 0 || b.Hunger is < 55 or > 100 || b.Fatigue is < 0 or > 100 ||
            b.RetryAt - b.StartedAt > 100 - b.Fatigue || b.ShelfPortions < 1 || b.WalletCents < GroceryPrice(b.Shop) ||
            b.Closure.Kind != "waste_closure" || b.Decision.Kind != "grocery_wait" || b.Closure.Id <= 0 ||
            b.Decision.Id != b.Closure.Id + 1 || b.Decision.Id > residents[b.Resident - 1].LastEventId ||
            b.Closure.ResidentId != b.Resident || b.Decision.ResidentId != b.Resident ||
            b.Closure.Tick != b.StartedAt || b.Decision.Tick != b.StartedAt ||
            b.Closure.Summary != RefuseClosureSummary(b.Shop, DistrictOfTile(b.Tile)) ||
            b.Decision.Summary != WaitDecisionSummary(b.Shop, b.RetryAt))
            throw new InvalidDataException("Invalid shop closure evidence, owner or reopening time.");
    }

    private void VerifyClosureWait()
    {
        if (Town.District?.ClosureWait is not {} state) return;
        if (Town.District.Housing?.Infill?.MixedSites != true || Town.District.FoodTrades == null || !HasFoodPickup ||
            state.EnabledAt < 0 || state.EnabledAt > tick || state.Bookings == null || state.Bookings.Count > residents.Length ||
            state.Started < 0 || state.Started > Town.Civic!.Districts.Sum(w => w.ClosedVisits) ||
            state.PurchasedVisits < 0 || state.PurchasedVisits > purchases || state.MissedVisits < 0 ||
            state.MissedVisits > missedPurchases || state.PurchasedPortions < state.PurchasedVisits ||
            state.PurchasedPortions > stockUnitsSold || state.PurchasedPortions > 3 * state.PurchasedVisits ||
            state.Started != state.Bookings.Count + state.PurchasedVisits + state.MissedVisits ||
            (state.FirstCompleted == null) != (state.Started == state.Bookings.Count))
            throw new InvalidDataException("Shop wait counters or world profile disagree.");
        foreach (var (id, b) in state.Bookings)
        {
            CheckWaitBooking(b, state.EnabledAt);
            int i = id - 1;
            if (id != b.Resident || b.RetryAt <= tick || Town.Activity[i] != WaitingForShop ||
                Town.NextDue[i] != b.RetryAt || Town.Destination[i] != -1 || residents[i].Place != b.Tile ||
                Town.GroceryShop[i] != b.Shop || residents[i].Hunger != b.Hunger || residents[i].Fatigue != b.Fatigue ||
                Town.HeldWage[i] != 0 ||
                Town.TemporaryShop[i] != -1 || Town.Civic!.Orders[i] != null || Town.FoodPickup!.LastAttempt[i] != b.Closure.Id ||
                !Town.Memories[i].Contains(b.Decision) || !Town.Memories[i].Contains(b.Closure))
                throw new InvalidDataException("A waiting shopper must remain available at the original shop.");
        }
        if (state.FirstCompleted is not {} first) return;
        var booking = first.Booking;
        CheckWaitBooking(booking, state.EnabledAt);
        int price = GroceryPrice(booking.Shop);
        long expected = Math.Min(1 + first.HungerBefore / 40, Math.Min(first.WalletBefore / price, first.ShelfBefore));
        if (first.Outcome.Tick != booking.RetryAt || first.Outcome.Tick > tick || first.Outcome.ResidentId != booking.Resident ||
            first.Outcome.Id <= booking.Decision.Id || first.Outcome.Id > residents[booking.Resident - 1].LastEventId ||
            first.Outcome.Kind != (first.Portions > 0 ? "purchase" : "purchase_missed") ||
            first.Outcome.Summary != CheckoutSummary(first.Portions, first.ShelfBefore == 0) ||
            first.HungerBefore is < 0 or > 100 || first.WalletBefore < 0 || first.ShelfBefore < 0 || first.ShelfAfter < 0 ||
            first.WalletAfter < 0 || first.Portions != expected || first.ShelfBefore - first.ShelfAfter != expected ||
            first.WalletBefore - first.WalletAfter != expected * price ||
            (expected > 0 ? state.PurchasedVisits == 0 || expected > state.PurchasedPortions : state.MissedVisits == 0))
            throw new InvalidDataException("The reopening receipt does not reconcile with actual shelf stock and payment.");
        foreach (var witness in new[] { booking.Closure, booking.Decision, first.Outcome })
            if (Town.Memories[booking.Resident - 1].Any(e => e.Id == witness.Id && e != witness))
                throw new InvalidDataException("The reopening evidence conflicts with the resident's own record.");
    }
}
