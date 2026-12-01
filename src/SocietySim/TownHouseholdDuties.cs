namespace Brickward.CombinedLoad;

public sealed record SupperPurchase(int Buyer, int Shop, int At, long Receipt, long Portions, long Wallet, long Paid);
public sealed record SupperPrep(int Cook, int For, int Home, int Started, SupperPurchase Food, CityEvent Note);
public sealed record FamilyDish(SupperPrep Prep, int Ready);
public sealed record FamilyServing(FamilyDish Dish, CityEvent Eaten, int HungerBefore, int HungerAfter);
public sealed record DutyAnswer(int Guardian, int Child, int Home, CityEvent Majority, CityEvent Offer,
    CityEvent Answer, long EarlierMeals, FamilyServing Example, int Draw, int Threshold, bool Accepted);
public sealed class FamilyKitchen
{
    public SupperPurchase? Purchase { get; set; }
    public SupperPrep? Preparing { get; set; }
    public FamilyDish? Dish { get; set; }
    public FamilyServing? FirstGuardianMeal { get; set; }
    public FamilyServing? LastGuardianMeal { get; set; }
    public FamilyServing? FirstSuccessorMeal { get; set; }
    public DutyAnswer? FirstDecline { get; set; }
    public DutyAnswer? LastAnswer { get; set; }
    public long GuardianMeals { get; set; }
    public long SuccessorMeals { get; set; }
    public long Prepared { get; set; }
    public long Spoiled { get; set; }
}
public sealed class HouseholdDuties
{
    public bool AllowHandoff { get; set; }
    public int Opened { get; set; }
    public SortedDictionary<int, FamilyKitchen> Kitchens { get; set; } = [];
    public long PortionsUsed { get; set; }
}

public sealed partial class CitySimulation
{
    private const int SupperMinutes = 15;
    private const string MakingSupper = "preparing the household meal";
    private HouseholdDuties? Kitchens => Town?.Social?.History?.Duties;

    public void SetHouseholdDuties(string mode)
    {
        if (mode is not ("guardian" or "handoff") || Town.Social?.History is not {} history || hasPartialAdvance)
            throw new ArgumentException("Choose --family-duty guardian or handoff in a settled district with household history.");
        if (history.Duties is {} known && known.AllowHandoff != (mode == "handoff"))
            throw new ArgumentException("Restore the original slot to change household duties.");
        history.Duties ??= new() { Opened = tick, AllowHandoff = mode == "handoff" };
    }

    private int SupperGuardian(int i)
    {
        if (Kitchens == null) return 0;
        var people = Town.Social!.History!.People;
        return people[i].GuardianId != 0 ? people[i].GuardianId :
            i + 1 < people.Length && people[i + 1].GuardianId == i + 1 ? i + 1 : 0;
    }

    private static int CookFor(int g, FamilyKitchen k) => k.LastAnswer is { Accepted: true } ? g + 1 : g;

    private void TrackSupperPurchase(int i, int shop, long receipt, long portions, long wallet, long after)
    {
        int g = SupperGuardian(i);
        if (g == 0) return;
        var duties = Kitchens!;
        if (!duties.Kitchens.TryGetValue(g, out var k))
        {
            if (g != i + 1 || !YoungDependent(i, tick / DayMinutes)) return;
            duties.Kitchens.Add(g, k = new());
        }
        if (CookFor(g, k) == i + 1)
            k.Purchase = new(i + 1, shop, tick, receipt, portions, wallet, wallet - after);
    }

    private void DiscussSupper(int g, FamilyKitchen k, int returning = -1)
    {
        if (Kitchens is not { AllowHandoff: true } || k.GuardianMeals < 2 || k.Preparing != null || k.Dish != null ||
            k.LastAnswer is { Accepted: true } || k.LastAnswer is {} last && tick - last.Answer.Tick < 7 * DayMinutes ||
            Town.Social!.History!.People[g].Majority is not {} birthday || k.FirstGuardianMeal is not {} first || first.Eaten.Id >= birthday.Id) return;
        bool Here(int i) => i == returning ? residents[i].Place == residents[i].Home : AtBreakfast(i);
        if (!Here(g - 1) || !Here(g) || residents[g - 1].Home != residents[g].Home) return;
        int day = tick / DayMinutes;
        int threshold = Math.Clamp(SharingPreference(g) + 4 * Town.Social.Trust[g] - residents[g].Fatigue / 3, 5, 95);
        int draw = DailyDraw(g, day, 1931);
        bool fit = Needs == null || Needs.People[g].FitDay <= day;
        bool accept = fit && draw < threshold;
        var offer = HouseholdNote(g - 1, "supper_handoff_offer", $"I asked resident {g + 1} to take over our household meals. I had cooked for them {k.GuardianMeals} times.");
        string reason = !fit ? "I am ill and cannot take this on now." : "I want to keep my free time.";
        var answer = HouseholdNote(g, accept ? "supper_handoff_accepted" : "supper_handoff_declined", accept ?
            $"I agreed with resident {g} to take over preparing food for our household when I can." : reason);
        k.LastAnswer = new(g, g + 1, residents[g].Home, birthday, offer, answer, k.GuardianMeals, k.LastGuardianMeal!,
            draw, threshold, accept);
        if (accept) k.Purchase = null;
        else k.FirstDecline ??= k.LastAnswer;
    }

    private void EatFamilyDish(int g, FamilyKitchen k, int i)
    {
        if (k.Dish is not {} dish || dish.Prep.For != i + 1 || tick / DayMinutes - dish.Ready / DayMinutes >= 2 || residents[i].Place != dish.Prep.Home ||
            residents[i].Home != dish.Prep.Home || residents[i].Hunger < PortionRelief) return;
        int hunger = residents[i].Hunger;
        residents[i] = residents[i] with { Hunger = hunger - PortionRelief };
        var note = HouseholdNote(i, "household_meal_eaten", $"At home I ate one portion prepared by resident {dish.Prep.Cook}.");
        Ate(i + 1, 1, "prepared dish");
        var serving = new FamilyServing(dish, note, hunger, residents[i].Hunger);
        k.Dish = null;
        if (dish.Prep.Cook == g)
        {
            k.FirstGuardianMeal ??= serving;
            k.LastGuardianMeal = serving;
            k.GuardianMeals++;
        }
        else
        {
            k.FirstSuccessorMeal ??= serving;
            k.SuccessorMeals++;
        }
    }

    private void SupperMorning(int i, int j, int day)
    {
        if (Kitchens == null || j != i + 1 || !Kitchens.Kitchens.TryGetValue(i + 1, out var k)) return;
        if (k.Dish is {} dish && day - dish.Ready / DayMinutes >= 2)
        {
            k.Dish = null;
            k.Spoiled++;
        }
        if (AtBreakfast(i)) EatFamilyDish(i + 1, k, i);
        if (AtBreakfast(j)) EatFamilyDish(i + 1, k, j);
        DiscussSupper(i + 1, k);
    }

    private bool SupperOnReturning(int i)
    {
        int g = SupperGuardian(i);
        if (g == 0 || !Kitchens!.Kitchens.TryGetValue(g, out var k)) return false;
        EatFamilyDish(g, k, i);
        DiscussSupper(g, k, i);
        int day = tick / DayMinutes;
        if (CookFor(g, k) != i + 1 || residents[i].Place != residents[i].Home || k.Purchase is not {} buy || buy.Buyer != i + 1 || buy.At / DayMinutes != day ||
            k.Dish != null || k.Preparing != null || Town.Social!.Pantry[i] != 1 || residents[i].Hunger >= 80 ||
            residents[i].Fatigue >= 80 || Needs != null && Needs.People[i].FitDay > day ||
            tick % DayMinutes < CareStart || tick % DayMinutes + SupperMinutes >= DayMinutes ||
            Town.Social.History!.Pending.ContainsKey(g - 1)) return false;
        int other = i + 1 == g ? g + 1 : g;
        var note = HouseholdNote(i, "household_meal_started", $"I set aside fifteen minutes and a portion from my groceries to prepare a meal for resident {other}.");
        k.Preparing = new(i + 1, other, residents[i].Home, tick, buy, note);
        k.Purchase = null;
        Enqueue(ActionKind.FamilySupperFinish, i, checked(tick + SupperMinutes));
        return true;
    }

    private void FinishSupper(int i)
    {
        int g = SupperGuardian(i);
        var duties = Kitchens!;
        var k = duties.Kitchens[g];
        if (k.Preparing is not {} prep || prep.Cook != i + 1 || tick != prep.Started + SupperMinutes ||
            residents[i].Place != prep.Home || Town.Social!.Pantry[i] != 1 || k.Dish != null)
            throw new InvalidOperationException("Cooking requires the same cook, address, time and paid portion.");
        Town.Social.Pantry[i]--;
        duties.PortionsUsed++;
        k.Prepared++;
        k.Dish = new(prep, tick);
        k.Preparing = null;
        HouseholdNote(i, "household_meal_ready", $"I left the portion I prepared at home for resident {prep.For}.");
        if (AtBreakfast(prep.For - 1)) EatFamilyDish(g, k, prep.For - 1);
        if (residents[i].Home != prep.Home)
        {
            // A partner can register a deed during preparation. The meal stays in the original kitchen.
            BeginTrip(i, residents[i].Home, ActionKind.ArriveHome, "I left the prepared portion here and set off for our new home.");
            return;
        }
        bool scheduled = false;
        ScheduleHomeEvening(i, ref scheduled);
        if (!scheduled) ScheduleTomorrow(i);
    }

    public object? FamilyDutyReport(int id)
    {
        if (Kitchens is not {} d) return null;
        int g = SupperGuardian(id - 1);
        return new { d.AllowHandoff, d.Opened, d.PortionsUsed, households = d.Kitchens.Count,
            transferred = d.Kitchens.Values.Count(k => k.LastAnswer is { Accepted: true }),
            guardianMeals = d.Kitchens.Values.Sum(k => k.GuardianMeals), successorMeals = d.Kitchens.Values.Sum(k => k.SuccessorMeals),
            spoiled = d.Kitchens.Values.Sum(k => k.Spoiled), family = d.Kitchens.GetValueOrDefault(g) };
    }

    private void CheckSupperCalendar(string kind, int i, int due)
    {
        var prep = Kitchens?.Kitchens.GetValueOrDefault(SupperGuardian(i))?.Preparing;
        bool cooking = prep?.Cook == i + 1;
        if ((kind == nameof(ActionKind.FamilySupperFinish)) != cooking ||
            cooking && (due != prep!.Started + SupperMinutes || residents[i].Place != prep.Home || Town.Social!.Pantry[i] != 1))
            throw new InvalidDataException("Household cook, pantry and calendar disagree.");
    }

    private void VerifyHouseholdDuties()
    {
        if (Kitchens is not {} d) return;
        if (d.Opened < 0 || d.Opened > tick || d.PortionsUsed != d.Kitchens.Values.Sum(k => k.Prepared))
            throw new InvalidDataException("Household preparations do not reconcile with packed portions.");
        foreach (var (g, k) in d.Kitchens)
        {
            if (g < 1 || g >= residents.Length || Town.Social!.History!.People[g].GuardianId != g ||
                k.Prepared != k.GuardianMeals + k.SuccessorMeals + k.Spoiled + (k.Dish == null ? 0 : 1) ||
                k.GuardianMeals < 0 || k.SuccessorMeals < 0 || k.Spoiled < 0 ||
                (k.GuardianMeals == 0) != (k.FirstGuardianMeal == null) || (k.GuardianMeals == 0) != (k.LastGuardianMeal == null) ||
                (k.SuccessorMeals == 0) != (k.FirstSuccessorMeal == null) || k.Preparing != null && k.Dish != null ||
                k.SuccessorMeals > 0 && CookFor(g, k) == g || k.FirstDecline is { Accepted: true })
                throw new InvalidDataException("Invalid household responsibility or meal totals.");

            void Purchase(SupperPurchase b, int cook)
            {
                if (b.Buyer != cook || b.Shop < 0 || b.Shop >= shops.Length || b.At < d.Opened || b.At > tick ||
                    b.Receipt <= 0 || b.Receipt > residents[cook - 1].LastEventId || b.Portions is < 2 or > 3 ||
                    b.Paid != b.Portions * GroceryPrice(b.Shop) || b.Paid > b.Wallet)
                    throw new InvalidDataException("Household meal lacks a paid grocery portion.");
            }
            void Preparation(SupperPrep p, int cook)
            {
                Purchase(p.Food, cook);
                if (p.Cook != cook || p.For != (cook == g ? g + 1 : g) || p.Started != p.Note.Tick ||
                    p.Note.Kind != "household_meal_started" || p.Note.ResidentId != cook || p.Note.Id > eventId ||
                    p.Food.Receipt >= p.Note.Id || p.Food.At > p.Started || p.Note.Tick > tick ||
                    p.Food.At / DayMinutes != p.Started / DayMinutes || p.Home != HomeAtReceipt(cook, p.Started, p.Note.Id))
                    throw new InvalidDataException("Invalid cook, grocery receipt or address.");
            }
            void Dish(FamilyDish meal, int cook)
            {
                Preparation(meal.Prep, cook);
                if (meal.Ready != meal.Prep.Started + SupperMinutes || meal.Ready > tick)
                    throw new InvalidDataException("Household meal time did not elapse.");
            }
            void Serving(FamilyServing s, int cook)
            {
                Dish(s.Dish, cook);
                var eaten = s.Eaten;
                if (eaten.Kind != "household_meal_eaten" || eaten.ResidentId != s.Dish.Prep.For ||
                    eaten.Id <= s.Dish.Prep.Note.Id || eaten.Id > eventId || eaten.Tick < s.Dish.Ready || eaten.Tick > tick ||
                    eaten.Tick / DayMinutes - s.Dish.Ready / DayMinutes >= 2 ||
                    HomeAtReceipt(eaten.ResidentId, eaten.Tick, eaten.Id) != s.Dish.Prep.Home ||
                    s.HungerBefore > 100 || s.HungerAfter < 0 || s.HungerBefore - s.HungerAfter != PortionRelief)
                    throw new InvalidDataException("Household meal lacks a recipient or hunger consequence.");
            }
            void Agreement(DutyAnswer a)
            {
                Serving(a.Example, g);
                if (!d.AllowHandoff || a.Guardian != g || a.Child != g + 1 || a.Majority != Town.Social.History.People[g].Majority ||
                    a.EarlierMeals < 2 || a.EarlierMeals > k.GuardianMeals || k.FirstGuardianMeal!.Eaten.Id >= a.Majority.Id ||
                    a.Example.Eaten.Id >= a.Offer.Id || a.Majority.Id >= a.Offer.Id || a.Answer.Id <= a.Offer.Id ||
                    a.Answer.Id > eventId || a.Answer.Tick != a.Offer.Tick || a.Answer.Tick > tick ||
                    a.Offer.ResidentId != g || a.Answer.ResidentId != g + 1 || a.Offer.Kind != "supper_handoff_offer" ||
                    a.Answer.Kind != (a.Accepted ? "supper_handoff_accepted" : "supper_handoff_declined") ||
                    a.Home != HomeAtReceipt(g, a.Offer.Tick, a.Offer.Id) || a.Home != HomeAtReceipt(g + 1, a.Answer.Tick, a.Answer.Id) ||
                    a.Draw != DailyDraw(g, a.Answer.Tick / DayMinutes, 1931) || a.Threshold is < 5 or > 95 ||
                    a.Accepted && a.Draw >= a.Threshold)
                    throw new InvalidDataException("Household responsibility lacks its earlier service or in-person agreement.");
            }
            int holder = CookFor(g, k);
            if (k.Purchase is {} purchase) Purchase(purchase, holder);
            if (k.Preparing is {} prep) Preparation(prep, holder);
            if (k.Dish is {} dish) Dish(dish, holder);
            if (k.FirstGuardianMeal is {} first) Serving(first, g);
            if (k.LastGuardianMeal is {} last) Serving(last, g);
            if (k.FirstDecline is {} decline) Agreement(decline);
            if (k.LastAnswer is {} answer) Agreement(answer);
            if (k.FirstSuccessorMeal is {} successor)
            {
                Serving(successor, g + 1);
                if (successor.Dish.Prep.Food.Receipt <= k.LastAnswer!.Answer.Id)
                    throw new InvalidDataException("The successor must buy a portion after accepting responsibility.");
            }
        }
    }
}
