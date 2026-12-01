namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private void CheckFamilyCareAppointment(string kind, int index, int due)
    {
        var care = ChildOf(index + 1)?.Active;
        bool scheduled = care?.Guardian == index + 1;
        if (scheduled != (kind == nameof(ActionKind.FinishInfantCare)) || scheduled && care!.Finish != due)
            throw new InvalidDataException("Infant supervision and caregiver appointment disagree.");
    }

    private void VerifyFamilies()
    {
        if (Families is not {} f) return;
        VerifyNutrition(f);
        if (f.Opened < 0 || f.Opened > tick || f.Portions + (FamilyPickup?.ChildMeals ?? 0) != f.Children.Sum(c => (long)c.Meals) ||
            f.Children.Count != f.Families.Values.Count(p => p.ChildId > 0))
            throw new InvalidDataException("Invalid civil register or household food balance.");
        var social = Town.Social!;
        void Decision(ParenthoodDecision choice, bool agreed)
        {
            var a = choice.First;
            var b = choice.Second;
            if (a.ResidentId < 1 || b.ResidentId <= a.ResidentId || b.ResidentId > residents.Length ||
                social.PartnerId[a.ResidentId - 1] != b.ResidentId || choice.Meeting.ResidentId != a.ResidentId ||
                choice.Meeting.Kind is not ("meal_shared" or "meal_received") || choice.Meeting.Id < 1 ||
                choice.Meeting.Id >= a.Id || choice.Meeting.Tick > a.Tick || a.Tick < f.Opened || b.Id <= a.Id ||
                b.Tick != a.Tick || b.Id > eventId || b.Tick > tick ||
                choice.Home != HomeAtReceipt(a.ResidentId, a.Tick, a.Id) || choice.Home != HomeAtReceipt(b.ResidentId, b.Tick, b.Id) ||
                choice.FirstDraw != DailyDraw(a.ResidentId - 1, a.Tick / DayMinutes, 2333) ||
                choice.SecondDraw != DailyDraw(b.ResidentId - 1, b.Tick / DayMinutes, 2333) ||
                choice.FirstThreshold is < 0 or > 95 || choice.SecondThreshold is < 0 or > 95 ||
                a.Kind != (choice.FirstDraw < choice.FirstThreshold ? "parenthood_yes" : "parenthood_wait") ||
                b.Kind != (choice.SecondDraw < choice.SecondThreshold ? "parenthood_yes" : "parenthood_wait") ||
                agreed != (a.Kind == "parenthood_yes" && b.Kind == "parenthood_yes"))
                throw new InvalidDataException("Family plan lacks independent adult choices at their home.");
        }
        if (f.FirstRefusal is {} refusal) Decision(refusal, false);
        foreach (var (id, plan) in f.Families)
        {
            Decision(plan.Decision, true);
            if (id != plan.Decision.First.ResidentId || plan.ExpectantParent != id && plan.ExpectantParent != plan.Decision.Second.ResidentId ||
                AgeInDays(social.History!.People[plan.ExpectantParent - 1], plan.Decision.First.Tick / DayMinutes) is < AdultDays or >= 46 * YearDays ||
                plan.Due != (f.Proceed ? plan.Decision.First.Tick + PregnancyDays * DayMinutes : -1) ||
                (plan.ChildId != 0) != (plan.Due >= 0 && plan.Due <= tick) ||
                plan.ChildId != 0 && BornResident(plan.ChildId)?.Parent != id)
                throw new InvalidDataException("A due birth and the registered child disagree.");
        }
        for (int index = 0; index < f.Children.Count; index++)
        {
            var c = f.Children[index];
            long homeMeals=c.Meals-c.ShopMeals-ReliefMeals(c.Id)-(Nutrition?.People[residents.Length+index].CaregiverMeals??0)
                -(FamilyStores?.Homes.GetValueOrDefault(c.Parent)?.ChildMeals??0);
            if (c.Id != residents.Length + index + 1 || !f.Families.TryGetValue(c.Parent, out var p) || p.ChildId != c.Id ||
                p.Decision.Second.ResidentId != c.OtherParent || c.With != c.Parent && c.With != c.OtherParent ||
                c.Birth.Kind != "birth" || c.Birth.ResidentId != c.Id || c.Birth.Tick != p.Due || c.Birth.Tick > tick ||
                c.ParentBirth.Kind != "child_born" || c.ParentBirth.ResidentId != p.ExpectantParent || c.ParentBirth.Tick != c.Birth.Tick ||
                p.Decision.Second.Id >= c.ParentBirth.Id || c.Birth.Id != c.ParentBirth.Id + 1 || c.Birth.Id > eventId ||
                (uint)c.BirthPlace >= Roads.Size * Roads.Size || c.BirthHome != HomeAtReceipt(c.Parent, c.Birth.Tick, c.Birth.Id) ||
                c.Hunger is < 0 or > 100 || c.Visits < 0 || c.Meals < 0 || c.ShopMeals < 0 || c.Meals < c.ShopMeals + ReliefMeals(c.Id) ||
                homeMeals<0 || homeMeals>c.Visits || (c.FirstShopMeal == null) != (c.ShopMeals == 0) || c.DetailVisits < 0 ||
                c.LastCareDay > tick / DayMinutes || c.UnavailableDays < 0 || c.LastUnavailableDay > tick / DayMinutes ||
                (c.Visits == 0) != (c.FirstCare == null) || (c.Visits == 0) != (c.LastCare == null))
                throw new InvalidDataException("Invalid newborn identity, family, birth receipt or care history.");
            if (c.FirstCare is {} first) VerifyCompletedCare(c, first);
            if (c.LastCare is {} last) VerifyCompletedCare(c, last);
            if (c.FirstShopMeal is {} food && (food.Child != c.Id || food.Buyer != c.Parent && food.Buyer != c.OtherParent ||
                (uint)food.Shop >= shops.Length || food.Bought is < 1 or > 3 || food.Paid != food.Bought * GroceryPrice(food.Shop) ||
                food.Purchase.ResidentId != food.Buyer || food.Purchase.Kind != "purchase" || food.Purchase.Id <= c.Birth.Id ||
                food.Purchase.Id > eventId || food.Purchase.Tick < c.Birth.Tick || food.Purchase.Tick > tick ||
                food.ChildBefore is < PortionRelief or > 100 || food.ChildBefore - food.ChildAfter != PortionRelief ||
                food.AdultBefore is < 0 or > 100 || food.AdultAfter != Math.Max(0, food.AdultBefore - (food.Bought - 1) * PortionRelief)))
                throw new InvalidDataException("Invalid family grocery sale or twice-counted portion.");
            if (c.Active is {} active)
            {
                VerifyCareAppointment(c, active);
                if (active.Guardian != c.With || ChildPlace(c) != active.Address || active.Finish <= tick ||
                    active.Start / DayMinutes != c.LastCareDay || Town.Activity[c.With - 1] != CareActivity(c.With - 1))
                    throw new InvalidDataException("A registered care interval requires both people at the site.");
            }
        }
        VerifyToddlerCare();
        VerifyLearning();
    }

    private void VerifyCareAppointment(CityChild c, InfantCare v)
    {
        bool toddler = IsToddler(c, v.Start / DayMinutes);
        bool school = v.Began.Kind == "school_care_start";
        if (v.Child != c.Id || v.Guardian != c.Parent && v.Guardian != c.OtherParent ||
            (school ? Division is not { Coordinate: true } || v.Finish <= v.Start || v.Finish - v.Start > DayMinutes || v.Start / DayMinutes != v.Finish / DayMinutes : v.Finish != v.Start + InfantCareMinutes) || v.Start < c.Birth.Tick || v.Start > tick ||
            v.Began.Id <= c.Birth.Id || v.Began.Id > eventId || v.Began.Kind != (school ? "school_care_start" : toddler ? "toddler_care_start" : "infant_care_start") ||
            school && v.Start / DayMinutes - c.Birth.Tick / DayMinutes is < 3*YearDays or >= 12*YearDays ||
            !school && !toddler && v.Start / DayMinutes - c.Birth.Tick / DayMinutes >= YearDays ||
            v.Began.Tick != v.Start || v.Began.ResidentId != v.Guardian || v.Address != HomeAtReceipt(v.Guardian, v.Start, v.Began.Id))
            throw new InvalidDataException("Invalid family care interval or caregiver.");
    }
    private void VerifyCompletedCare(CityChild c, InfantVisit v)
    {
        VerifyCareAppointment(c, v.Visit);
        int relief = v.PackedBefore == 1 && v.HungerBefore >= PortionRelief ? PortionRelief : 0;
        if (v.Finished.Tick != v.Visit.Finish || v.Finished.Tick > tick ||
            v.Finished.Kind != (v.Visit.Began.Kind == "school_care_start" ? "school_care_done" : v.Visit.Began.Kind == "toddler_care_start" ? "toddler_care_done" : "infant_care_done") ||
            v.Finished.ResidentId != v.Visit.Guardian || v.Finished.Id <= v.Visit.Began.Id || v.Finished.Id > residents[v.Visit.Guardian-1].LastEventId ||
            v.PackedBefore is < 0 or > 1 || v.HungerBefore is < 0 or > 100 || v.HungerAfter != v.HungerBefore - relief)
            throw new InvalidDataException("Invalid family care settlement.");
    }
}
