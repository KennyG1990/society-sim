namespace Brickward.CombinedLoad;

public sealed record FamilyPickupVisit(int Visitor, int Child, int Shop, int Place, CityEvent Failure,
    string Outcome, int Eater, int AdultBefore, int AdultAfter, int ChildBefore, int ChildAfter, int Preference,
    int StoreDay, int Prepared, int ServedBefore, long BackroomBefore, long BackroomAfter, long Reserved,
    PickupLabor? Labor, CityEvent? Collection, CityEvent? PriorCollection);

public sealed class ChildPickups
{
    public SortedDictionary<string, long> Counts { get; set; } = [];
    public CityEvent? LastChildCollection { get; set; }
    public FamilyPickupVisit? FirstMeal { get; set; }
}
public sealed class FamilyPickupPolicy
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PickupHiring? Hiring { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PickupAgePolicy? Ages { get; set; }
    public bool CanShare { get; init; }
    public int Opened { get; init; }
    public long PreviouslyConsumed { get; init; }
    public long ChildMeals { get; set; }
    public SortedSet<int> AdultEaters { get; set; } = [];
    public SortedDictionary<int, ChildPickups> Children { get; set; } = [];
    public SortedDictionary<string, FamilyPickupVisit> First { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private FamilyPickupPolicy? FamilyPickup => Town?.FoodPickup?.Family;

    public void SetFamilyPickup(string mode)
    {
        if (mode is not ("adult" or "family") || Families == null || Town.FoodPickup is not {} p || hasPartialAdvance)
            throw new ArgumentException("Use --family-pickup adult or family in a settled town with births and food pickup.");
        if (p.Family is {} prior && prior.CanShare != (mode == "family"))
            throw new ArgumentException("Restore the original checkpoint to change family pickup.");
        p.Family ??= new() { CanShare = mode == "family", Opened = tick, PreviouslyConsumed = p.Consumed,
            AdultEaters = new(p.LastMeal.Where(e => e.HasValue).Select(e => e!.Value.ResidentId)) };
    }

    private CityChild? AccompanyingPickupChild(int i, int shop) => FamilyPickup != null && ChildOf(i + 1) is {} child &&
        PickupCompanionAt(child, tick) && child.With == i + 1 && ChildPlace(child) == shops[shop] ? child : null;

    private long ReliefMeals(int childId) =>
        FamilyPickup?.Children.GetValueOrDefault(childId)?.Counts.GetValueOrDefault("child ate") ?? 0;

    public object? FamilyPickupReport(int id)
    {
        if (FamilyPickup is not {} f) return null;
        var child = BornResident(id) ?? ChildOf(id);
        return new { f.Opened, f.CanShare, f.ChildMeals, accompaniedChildren = f.Children.Count,
            groceryPortions = Families!.Portions, totalChildMeals = Families.Portions + f.ChildMeals,
            infantsFed = f.Children.Values.Count(r => r.FirstMeal is {} first && !OlderDependentAt(BornResident(first.Child)!, first.Failure.Tick)), f.First,
            selected = child == null ? null : f.Children.GetValueOrDefault(child.Id) };
    }

    private bool ValidChildCollection(int claimant, int? childId, CityEvent receipt) =>
        childId == null ? receipt.Kind == "food_pickup" : receipt.Kind == "family_food_pickup" &&
            FamilyPickup is { CanShare: true } f && receipt.Tick >= f.Opened && BornResident(childId.Value) is {} child &&
            (child.Parent == claimant || child.OtherParent == claimant) && child.Birth.Tick <= receipt.Tick &&
            PickupAgeEligible(child, receipt.Tick);

    private void RecordFamilyPickup(CityChild? child, int i, int shop, CityEvent failure, string outcome,
        int adultBefore, int childBefore, long stockBefore, long reserved, PickupLabor? labor = null, CityEvent? receipt = null)
    {
        if (child == null) return;
        if (GuardianFood!=null) RememberHungryChild(i,shop,child,failure,outcome);
        if (outcome == "today's slots exhausted" && PickupAgeEligible(child, tick)) ReportPickupShortfall(child, shop, failure);
        var f = FamilyPickup!;
        if (!f.Children.TryGetValue(child.Id, out var row)) f.Children.Add(child.Id, row = new());
        CityEvent? prior = outcome == "claim already used" ? Town.FoodPickup!.LastMeal[i] :
            row.LastChildCollection is {} earlier && earlier.Tick / DayMinutes == tick / DayMinutes ? earlier : null;
        row.Counts[outcome] = row.Counts.GetValueOrDefault(outcome) + 1;
        bool childAte = outcome == "child ate";
        if (childAte)
        {
            f.ChildMeals++;
            row.LastChildCollection = receipt;
        }
        var ages = OlderDependentAt(child, tick) ? PickupAges : null;
        bool unstaffedStock = stockBefore > reserved && outcome is ("expired slots" or "no prepared slots today");
        if (ages != null)
        {
            var visits = PickupVisitsFor(ages, child.Id);
            string cause = failure.Kind == "waste_closure" ? "closed" : shopStock[shop] == 0 ? "empty shelf" : "insufficient cash";
            visits.Failed[cause] = visits.Failed.GetValueOrDefault(cause) + 1;
            if (unstaffedStock)
            {
                visits.UnstaffedWithStock++;
                long free = shopCash[shop] - Town.ShopReservedPayroll[shop];
                if (free >= OpeningPay) visits.CouldPayOneShift++;
                if (free >= 2 * OpeningPay) visits.MetPostingReserve++;
            }
        }
        if (f.First.ContainsKey(outcome) && (!childAte || row.FirstMeal != null) &&
            (ages == null || ages.First.ContainsKey(outcome) && (!unstaffedStock || ages.FirstUnstaffedWithStock != null))) return;
        var store = Town.FoodPickup!.Shops[shop];
        var example = new FamilyPickupVisit(i + 1, child.Id, shop, residents[i].Place, failure, outcome,
            childAte ? child.Id : receipt.HasValue ? i + 1 : 0, adultBefore, residents[i].Hunger,
            childBefore, child.Hunger, SharingPreference(i), store.Day, store.PreparedToday,
            store.ServedToday - (receipt.HasValue ? 1 : 0), stockBefore, Town.Backroom[shop], reserved, labor, receipt, prior);
        f.First.TryAdd(outcome, example);
        if (ages != null)
        {
            ages.First.TryAdd(outcome, example);
            if (unstaffedStock && ages.FirstUnstaffedWithStock == null)
            {
                ages.FirstUnstaffedWithStock = example;
                ages.FirstUnstaffedTill = new(failure.Id, shop, shopCash[shop], Town.ShopReservedPayroll[shop], OpeningPay, 2 * OpeningPay);
            }
        }
        if (childAte) row.FirstMeal ??= example;
    }

    private void VerifyFamilyPickup(FoodPickupState p)
    {
        if (p.Family is not {} f) return;
        if (Families == null || f.Opened < Families.Opened || f.Opened < p.EnabledAt || f.Opened > tick ||
            f.PreviouslyConsumed < 0 || f.ChildMeals < 0 || f.PreviouslyConsumed + f.ChildMeals > p.Consumed ||
            f.ChildMeals != f.Children.Values.Sum(r => r.Counts.GetValueOrDefault("child ate")) ||
            !f.CanShare && f.ChildMeals != 0 || f.AdultEaters.Any(id => id < 1 || id > residents.Length || p.LastMeal[id - 1] == null) ||
            p.LastMeal.Any(e => e is { Kind: "food_pickup" } meal && !f.AdultEaters.Contains(meal.ResidentId)))
            throw new InvalidDataException("Family relief recipients disagree with the store ledger.");
        foreach (var (id, r) in f.Children)
        {
            long meals = r.Counts.GetValueOrDefault("child ate");
            if (BornResident(id) is not {} c || r.Counts.Count == 0 ||
                r.Counts.Any(pair => pair.Value < 1 || !f.First.ContainsKey(pair.Key)) ||
                (meals == 0) != (r.FirstMeal == null) || (meals == 0) != (r.LastChildCollection == null) || meals > c.Meals)
                throw new InvalidDataException("Unreconciled child pickup history.");
            if (r.FirstMeal is {} first)
            {
                VerifyVisit(first, "child ate");
                if (first.Child != id || r.LastChildCollection is not {} last || !ValidChildCollection(last.ResidentId, id, last) ||
                    last.Id < first.Collection!.Value.Id || last.Tick > tick || last.Id > residents[last.ResidentId-1].LastEventId ||
                    meals > last.Tick / DayMinutes - first.Failure.Tick / DayMinutes + 1 || meals == 1 && last != first.Collection)
                    throw new InvalidDataException("Invalid daily child pickup eligibility.");
            }
        }
        foreach (var (reason, visit) in f.First) VerifyVisit(visit, reason);
        VerifyPickupAges(f, VerifyVisit);

        void VerifyVisit(FamilyPickupVisit v, string reason)
        {
            if (v.Outcome != reason || BornResident(v.Child) is not {} c ||
                v.Visitor != c.Parent && v.Visitor != c.OtherParent || (uint)v.Shop >= shops.Length || v.Place != shops[v.Shop] ||
                v.Failure.ResidentId != v.Visitor || v.Failure.Id < 1 || v.Failure.Id > residents[v.Visitor-1].LastEventId ||
                v.Failure.Tick < f.Opened || v.Failure.Tick < c.Birth.Tick || v.Failure.Tick > tick ||
                !PickupCompanionAt(c, v.Failure.Tick) ||
                v.Failure.Kind is not ("purchase_missed" or "waste_closure") || v.Preference != SharingPreference(v.Visitor - 1) ||
                v.ChildBefore is < 0 or > 100 || v.AdultBefore is < 0 or > 100 || v.BackroomAfter < 0 ||
                v.Reserved < 0 || v.Reserved > v.BackroomBefore || v.ServedBefore < 0 || v.ServedBefore > v.Prepared ||
                v.Prepared > PickupDailyLimit || v.StoreDay > v.Failure.Tick / DayMinutes)
                throw new InvalidDataException("Invalid family pickup visit.");
            bool mayFeedChild = f.CanShare && PickupAgeEligible(c, v.Failure.Tick);
            bool childAte = reason == "child ate", adultAte = reason == "adult ate", served = childAte || adultAte;
            int threshold = Math.Max(55, HungerToAsk(v.Visitor - 1));
            if (v.Eater != (childAte ? c.Id : adultAte ? v.Visitor : 0) || v.AdultAfter != v.AdultBefore - (adultAte ? PortionRelief : 0) ||
                v.ChildAfter != v.ChildBefore - (childAte ? PortionRelief : 0) || v.BackroomAfter != v.BackroomBefore - (served ? 1 : 0) ||
                served != v.Collection.HasValue || served != (v.Labor != null) ||
                childAte && (!mayFeedChild || v.ChildBefore < threshold || v.AdultBefore >= threshold &&
                    v.ChildBefore + v.Preference - 50 < v.AdultBefore) || adultAte && v.AdultBefore < threshold)
                throw new InvalidDataException("The family relief portion and hunger consequences disagree.");
            int day = v.Failure.Tick / DayMinutes;
            if (v.PriorCollection is {} earlier && (earlier.Id < 1 || earlier.Id >= v.Failure.Id ||
                earlier.Tick / DayMinutes != day || earlier.Tick > v.Failure.Tick ||
                (reason == "claim already used" ? earlier.ResidentId != v.Visitor || earlier.Kind is not ("food_pickup" or "family_food_pickup")
                    : !ValidChildCollection(earlier.ResidentId, c.Id, earlier))))
                throw new InvalidDataException("Invalid prior collection for a daily pickup claim.");
            bool valid = reason switch {
                "child ate" or "adult ate" => v.Labor is {} paid && ValidPickupLabor(paid, p.EnabledAt, day) &&
                    v.StoreDay == day && v.Prepared > v.ServedBefore && v.BackroomBefore > v.Reserved &&
                    paid.WageReceipt < v.Failure.Id && v.Collection is {} collection && ValidPickupPair(v.Failure, collection, v.Visitor - 1, p.EnabledAt) &&
                    ValidChildCollection(v.Visitor, childAte ? c.Id : null, collection) &&
                    (childAte ? v.PriorCollection == null : !mayFeedChild || v.PriorCollection != null ||
                        v.ChildBefore < threshold || v.ChildBefore + v.Preference - 50 < v.AdultBefore),
                "below need" => v.AdultBefore < threshold && (!mayFeedChild || v.ChildBefore < threshold),
                "claim already used" => v.PriorCollection != null,
                "child already served" => v.PriorCollection != null && mayFeedChild && v.ChildBefore >= threshold && v.AdultBefore < threshold,
                "no prepared slots today" => v.StoreDay < day && (v.Prepared == v.ServedBefore || v.StoreDay < 0),
                "expired slots" => v.StoreDay >= 0 && v.StoreDay < day && v.Prepared > v.ServedBefore,
                "today's slots exhausted" => v.StoreDay == day && v.Prepared == v.ServedBefore,
                "empty backroom" => v.BackroomBefore == 0 && v.StoreDay == day && v.Prepared > v.ServedBefore,
                "stock reserved" => v.BackroomBefore > 0 && v.BackroomBefore == v.Reserved && v.StoreDay == day && v.Prepared > v.ServedBefore,
                _ => false };
            if (!valid) throw new InvalidDataException("Family pickup outcome lacks a supporting local receipt.");
        }
    }
}
