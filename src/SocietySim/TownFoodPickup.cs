namespace Brickward.CombinedLoad;

public sealed record PickupLabor(int WorkerId, int Tick, long StockReceipt, long WageReceipt,
    long StockedPortions, int Slots, int Remaining);
public sealed record PickupWitness(int Shop, int Place, string Reason, PickupLabor PreparedBy,
    CityEvent FailedVisit, CityEvent Meal, long BackroomBefore, long Reserved, int HungerBefore, int HungerAfter)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ChildEater { get; init; }
}

public sealed class PickupShop
{
    public int Day { get; set; } = -1;
    public int PreparedToday { get; set; }
    public int ServedToday { get; set; }
    public long Prepared { get; set; }
    public long Served { get; set; }
    public long StockedPortions { get; set; }
    public long LastWageReceipt { get; set; }
    public List<PickupLabor> Lots { get; set; } = [];
}

public sealed class FoodPickupState
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FamilyPickupPolicy? Family { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RestockWaitState? RestockWait { get; set; }
    public int EnabledAt { get; set; }
    public long MissesAtStart { get; set; }
    public long RestockedAtStart { get; set; }
    public long Attempts { get; set; }
    public long BelowNeed { get; set; }
    public long AlreadyServed { get; set; }
    public long NoStaffSlots { get; set; }
    public long NoFreeStock { get; set; }
    public long Consumed { get; set; }
    public long AfterClosure { get; set; }
    public long AfterEmptyShelves { get; set; }
    public long AfterInsufficientCash { get; set; }
    public PickupShop[] Shops { get; set; } = [];
    public long[] LastAttempt { get; set; } = [];
    public CityEvent?[] LastMeal { get; set; } = [];
    public CityEvent?[] LastFailedVisit { get; set; } = [];
    public PickupWitness? First { get; set; }
}

public sealed partial class CitySimulation
{
    private const int PickupDailyLimit = 32;
    public bool HasFoodPickup => Town?.FoodPickup != null;

    public void EnableFoodPickup()
    {
        if (Town?.Supply == null || hasPartialAdvance || HasFoodPickup)
            throw new InvalidOperationException("Open food pickup once, at a completed citywide minute.");
        Town.FoodPickup = new FoodPickupState { EnabledAt = tick, MissesAtStart = missedPurchases,
            RestockedAtStart = Town.RestockUnits, Shops = Enumerable.Range(0, ShopCount).Select(_ => new PickupShop()).ToArray(),
            LastAttempt = new long[residents.Length], LastMeal = new CityEvent?[residents.Length],
            LastFailedVisit = new CityEvent?[residents.Length] };
    }

    // A completed shelf shift can prepare one self-service pickup slot per six
    // portions handled, rounding up. Slots expire at midnight. Actual food stays
    // shop-owned and available to prior retail reservations until someone eats it.
    private void RecordPickupStaff(int workerIndex, int shop, long stockedPortions)
    {
        if (Town.FoodPickup is not {} p) return;
        var store = p.Shops[shop];
        var own = Town.Memories[workerIndex];
        int worker = workerIndex + 1, day = tick / DayMinutes;
        if (stockedPortions <= 0 || residents[workerIndex].Place != shops[shop] || own.Count < 2 ||
            own[^1] is not { Kind: "wage" } wage || own[^2] is not { Kind: "stock" } stock ||
            wage.Tick != tick || stock.Tick != tick || wage.ResidentId != worker || stock.ResidentId != worker ||
            stock.Id >= wage.Id || store.LastWageReceipt >= wage.Id)
            throw new InvalidOperationException("Pickup labor requires a newly paid, on-site shelf shift.");
        if (store.Day != day)
        {
            store.Day = day;
            store.PreparedToday = store.ServedToday = 0;
            store.Lots.Clear();
        }
        store.LastWageReceipt = wage.Id;
        store.StockedPortions += stockedPortions;
        int slots = (int)Math.Min(PickupDailyLimit - store.PreparedToday, (stockedPortions + 5) / 6);
        if (slots == 0) return;
        store.Lots.Add(new PickupLabor(worker, tick, stock.Id, wage.Id, stockedPortions, slots, slots));
        store.PreparedToday += slots;
        store.Prepared += slots;
    }

    private bool TryFoodPickup(int i, int shop)
    {
        if (Town.FoodPickup is not {} p) return false;
        var person = residents[i];
        var own = Town.Memories[i];
        if (own.Count == 0 || own[^1] is not { Kind: "purchase_missed" or "waste_closure" } failure ||
            failure.Tick != tick || failure.ResidentId != person.Id || failure.Id <= p.LastAttempt[i]) return false;
        if (person.Place != shops[shop] || Town.GroceryShop[i] != shop)
            throw new InvalidOperationException("The failed visitor must physically reach the pickup shop.");
        p.LastAttempt[i] = failure.Id;
        p.Attempts++;
        int day = tick / DayMinutes;
        var store = p.Shops[shop];
        long backroom = Town.Backroom[shop], reserved = Town.Reserved[shop];
        var child = AccompanyingPickupChild(i, shop);
        int childBefore = child?.Hunger ?? 0, threshold = Math.Max(55, HungerToAsk(i));
        bool adultEligible = person.Hunger >= threshold;
        bool childEligible = child != null && p.Family!.CanShare && PickupAgeEligible(child, tick) && childBefore >= threshold;
        bool Denied(string reason)
        {
            RecordFamilyPickup(child, i, shop, failure, reason, person.Hunger, childBefore, backroom, reserved);
            return false;
        }
        if (!adultEligible && !childEligible) { p.BelowNeed++; return Denied("below need"); }
        if (p.LastMeal[i] is {} last && last.Tick / DayMinutes == day) { p.AlreadyServed++; return Denied("claim already used"); }
        if (childEligible && p.Family!.Children.GetValueOrDefault(child!.Id)?.LastChildCollection?.Tick / DayMinutes == day)
        {
            if (!adultEligible) { p.AlreadyServed++; return Denied("child already served"); }
            childEligible = false;
        }
        if (store.Day != day || store.Lots.Count == 0)
        {
            p.NoStaffSlots++;
            return Denied(store.Day == day ? "today's slots exhausted" :
                store.PreparedToday > store.ServedToday ? "expired slots" : "no prepared slots today");
        }
        if (backroom <= reserved) { p.NoFreeStock++; return Denied(backroom == 0 ? "empty backroom" : "stock reserved"); }

        var labor = store.Lots[0];
        if (labor.Remaining == 1) store.Lots.RemoveAt(0);
        else store.Lots[0] = labor with { Remaining = labor.Remaining - 1 };
        store.ServedToday++;
        store.Served++;
        p.Consumed++;
        RemoveOrderPickup(shop, reserved);
        Town.Backroom[shop]--;
        bool share = childEligible && (!adultEligible || childBefore + SharingPreference(i) - 50 >= person.Hunger);
        if (share)
        {
            child!.Hunger -= PortionRelief;
            child.Meals++;
            Ate(child.Id, 1, "outside pickup");
        }
        else
        {
            residents[i] = person with { Hunger = person.Hunger - PortionRelief };
            Ate(person.Id, 1, "outside pickup");
            p.Family?.AdultEaters.Add(person.Id);
        }
        string reason;
        if (failure.Kind == "waste_closure") { reason = "waste_closure"; p.AfterClosure++; }
        else if (shopStock[shop] == 0) { reason = "empty_shelves"; p.AfterEmptyShelves++; }
        else { reason = "insufficient_cash"; p.AfterInsufficientCash++; }
        if (share) Emit(i, "family_food_pickup", $"I could not buy groceries at shop {shop}. I gave its pickup portion to child {child!.Id} here.");
        else Emit(i, "food_pickup", $"I could not buy groceries at shop {shop}. I ate a free portion at its outside pickup point.");
        var meal = own[^1];
        int? childEater = share ? child!.Id : null;
        RecordHiredPickup(shop, labor, failure, meal, childEater, backroom, reserved);
        TracePickup(shop, i, reserved, labor, meal, childEater);
        p.LastMeal[i] = meal;
        p.LastFailedVisit[i] = failure;
        int before = share ? childBefore : person.Hunger;
        p.First ??= new(shop, shops[shop], reason, labor, failure, meal, backroom, reserved, before, before - PortionRelief) { ChildEater = childEater };
        RecordFamilyPickup(child, i, shop, failure, share ? "child ate" : "adult ate", person.Hunger, childBefore, backroom, reserved, labor, meal);
        return true;
    }

    private IEnumerable<CityEvent> FoodPickupMemories(int i)
    {
        if (Town.FoodPickup is not {} p) yield break;
        if (p.LastFailedVisit[i] is {} failure) yield return failure;
        if (p.LastMeal[i] is {} meal) yield return meal;
        if (PickupAges is {} ages)
            foreach (var visit in ages.First.Values)
                if (visit.Visitor == i + 1)
                {
                    yield return visit.Failure;
                    if (visit.Collection is {} collection) yield return collection;
                }
        if (p.Family != null && ChildOf(i + 1) is {} child && p.Family.Children.GetValueOrDefault(child.Id)?.FirstMeal is {} firstChild &&
            firstChild.Visitor == i + 1 && firstChild.Collection is {} given) yield return given;
        if (p.First is {} first && first.Meal.ResidentId == i + 1)
        {
            yield return first.FailedVisit;
            yield return first.Meal;
        }
    }

    public object? FoodPickupReport()
    {
        if (Town.FoodPickup is not {} p) return null;
        var stores = p.Shops.Select((s, shop) => new { shop, district = DistrictOfTile(shops[shop]),
            s.Prepared, s.Served, s.StockedPortions, remainingToday = s.Day == tick / DayMinutes ? s.PreparedToday - s.ServedToday : 0 }).ToArray();
        long available = stores.Sum(s => (long)s.remainingToday), prepared = stores.Sum(s => s.Prepared);
        return new { p.EnabledAt, p.MissesAtStart, p.RestockedAtStart, p.Attempts, p.BelowNeed, p.AlreadyServed,
            p.NoStaffSlots, p.NoFreeStock, p.Consumed, p.AfterClosure, p.AfterEmptyShelves, p.AfterInsufficientCash,
            distinctRecipients = p.Family is {} f ? f.AdultEaters.Count + f.Children.Values.Count(r => r.LastChildCollection.HasValue) :
                p.LastMeal.Count(e => e.HasValue), prepared, available, expired = prepared - p.Consumed - available,
            first = p.First, shops = stores };
    }

    private void VerifyFoodPickup()
    {
        if (Town.FoodPickup is not {} p) return;
        CheckRestockWait();
        int n = residents.Length, day = tick / DayMinutes;
        if (Town.Supply == null || p.EnabledAt < 0 || p.EnabledAt > tick ||
            p.Shops.Length != ShopCount || p.LastMeal.Length != n || p.LastAttempt.Length != n || p.LastFailedVisit.Length != n ||
            p.MissesAtStart < 0 || p.RestockedAtStart < 0 || p.Attempts != missedPurchases - p.MissesAtStart ||
            p.Shops.Sum(s => s.StockedPortions) != Town.RestockUnits - p.RestockedAtStart ||
            p.BelowNeed < 0 || p.AlreadyServed < 0 || p.NoStaffSlots < 0 || p.NoFreeStock < 0 || p.Consumed < 0 ||
            p.AfterClosure < 0 || p.AfterEmptyShelves < 0 || p.AfterInsufficientCash < 0 ||
            p.Attempts != p.BelowNeed + p.AlreadyServed + p.NoStaffSlots + p.NoFreeStock + p.Consumed ||
            p.Consumed != p.AfterClosure + p.AfterEmptyShelves + p.AfterInsufficientCash ||
            p.Consumed != p.Shops.Sum(s => s.Served) || (p.Consumed == 0) != (p.First == null))
            throw new InvalidDataException("Food pickup meals, unsuccessful visits and paid stocking disagree.");
        foreach (var s in p.Shops)
        {
            if (s.Day < -1 || s.Day > day || s.Served < 0 || s.Prepared < s.Served || s.StockedPortions < s.Prepared ||
                s.ServedToday < 0 || s.ServedToday > s.Served || s.PreparedToday < s.ServedToday || s.PreparedToday > PickupDailyLimit ||
                s.PreparedToday > s.Prepared || s.Lots.Sum(l => l.Remaining) != s.PreparedToday - s.ServedToday ||
                (s.Day == -1) != (s.LastWageReceipt == 0) || s.LastWageReceipt < 0 || s.LastWageReceipt > eventId ||
                s.Lots.Any(l => !ValidPickupLabor(l, p.EnabledAt, s.Day) || l.WageReceipt > s.LastWageReceipt))
                throw new InvalidDataException("Local pickup slots disagree with credited store labor.");
        }
        for (int i = 0; i < n; i++)
        {
            if (p.LastAttempt[i] < 0 || p.LastAttempt[i] > residents[i].LastEventId ||
                (p.LastMeal[i] is null) != (p.LastFailedVisit[i] is null) ||
                p.LastMeal[i] is {} meal && (p.LastFailedVisit[i] is not {} failure ||
                    !ValidPickupPair(failure, meal, i, p.EnabledAt) || failure.Id > p.LastAttempt[i]))
                throw new InvalidDataException("A food pickup receipt lacks its owner's earlier failed shop visit.");
        }
        if (p.First is {} f && (f.Shop < 0 || f.Shop >= ShopCount || f.Place != shops[f.Shop] ||
            f.Meal.ResidentId < 1 || f.Meal.ResidentId > n || !ValidPickupPair(f.FailedVisit, f.Meal, f.Meal.ResidentId - 1, p.EnabledAt) ||
            !ValidPickupLabor(f.PreparedBy, p.EnabledAt, f.Meal.Tick / DayMinutes) || f.PreparedBy.WageReceipt >= f.FailedVisit.Id ||
            !ValidChildCollection(f.Meal.ResidentId, f.ChildEater, f.Meal) ||
            f.Reserved < 0 || f.BackroomBefore <= f.Reserved || f.HungerBefore < 55 || f.HungerBefore > 100 ||
            f.HungerAfter != f.HungerBefore - PortionRelief || f.Reason is not ("waste_closure" or "empty_shelves" or "insufficient_cash") ||
            (f.Reason == "waste_closure") != (f.FailedVisit.Kind == "waste_closure")))
            throw new InvalidDataException("The first meal lacks a valid local stock, labor or hunger trace.");
        VerifyFamilyPickup(p);
        VerifyPickupHiring();
    }

    private bool ValidPickupLabor(PickupLabor l, int opened, int day) => l.WorkerId >= 1 && l.WorkerId <= residents.Length &&
        l.Tick > opened && l.Tick <= tick && l.Tick / DayMinutes == day && l.StockReceipt > 0 &&
        l.StockReceipt < l.WageReceipt && l.WageReceipt <= residents[l.WorkerId - 1].LastEventId &&
        l.StockedPortions > 0 && l.Slots > 0 && l.Slots <= PickupDailyLimit && l.Slots <= (l.StockedPortions + 5) / 6 &&
        l.Remaining > 0 && l.Remaining <= l.Slots;

    private bool ValidPickupPair(CityEvent failure, CityEvent meal, int i, int opened) =>
        (meal.Kind == "food_pickup" || meal.Kind == "family_food_pickup" && FamilyPickup is { CanShare: true } f && meal.Tick >= f.Opened) &&
        failure.Kind is "waste_closure" or "purchase_missed" &&
        meal.Tick > opened && meal.Tick <= tick && failure.Tick == meal.Tick && failure.ResidentId == i + 1 &&
        meal.ResidentId == i + 1 && failure.Id > 0 && failure.Id < meal.Id && meal.Id <= residents[i].LastEventId;
}
