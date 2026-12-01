namespace Brickward.CombinedLoad;

public sealed class NutritionRow
{
    public int Since { get; init; }
    public int LastReview { get; set; }
    public int Reserve { get; set; }
    public int EmptyDays { get; set; }
    public int ImpairedDays { get; set; }
    public int StartingMeals { get; init; }
    public long Eaten { get; set; }
    public long Unassessed { get; set; }
    public int? LastAte { get; set; }
    public int CaregiverMeals { get; set; }
    public FamilyRation? FirstRation { get; set; }
}

public sealed record FamilyRation(int Child, int Giver, int Place, int Tick, int PantryBefore, int PantryAfter,
    int ChildReserve, int GiverReserve, int ChildHungerBefore, int ChildHungerAfter, CityEvent Witness);
public sealed record NutritionDeath(int Id, int Tick, int Place, int Home, long Eaten,
    int LifetimeMeals, CityEvent Witness);

public sealed class PersonalNutrition
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FamilyStoreState? Stores { get; set; }
    public int Opened { get; init; }
    public bool Consequences { get; init; }
    public bool CaregiverOffers { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HouseholdCoverage? Coverage { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GuardianFoodState? FoodMemory { get; set; }
    public List<NutritionRow> People { get; set; } = [];
    public SortedDictionary<string,long> Portions { get; set; } = [];
    public SortedDictionary<int,NutritionDeath> Deaths { get; set; } = [];
}

public sealed partial class CitySimulation
{
    // Game balance units. Neither a portion nor an update interval represents a clinical prognosis.
    private const int InitialReserve = 12, MaxReserve = 16, LowReserve = 3, CriticalDays = 3;
    public PersonalNutrition? Nutrition => Families?.Nutrition;
    private NutritionDeath? Loss(int id) => Nutrition?.Deaths.GetValueOrDefault(id);
    private bool IsDeceased(int id) => Nutrition?.Deaths.ContainsKey(id) == true;
    private bool TooWeakToStudy(int id) => Nutrition is { Consequences: true } n && n.People[id-1].Reserve <= LowReserve;

    private static NutritionRow NewNutritionRow(int now, int priorMeals) => new()
        { Since=now, LastReview=now, Reserve=InitialReserve, StartingMeals=priorMeals };

    public void SetNutrition(string policy)
    {
        if (Families is not {} f || Needs == null || hasPartialAdvance || policy is not ("observe" or "existing-care" or "active"))
            throw new ArgumentException("Choose resident nutrition observe, existing-care or active in a settled family town with resident needs.");
        if (f.Nutrition is {} existing)
        {
            if (existing.Consequences != (policy != "observe") || existing.CaregiverOffers != (policy == "active"))
                throw new ArgumentException("Restore the pre-nutrition save to change consequences.");
            return;
        }
        var ledger = new PersonalNutrition { Opened=tick, Consequences=policy!="observe", CaregiverOffers=policy=="active" };
        for (int id=1; id<=LastResidentId; id++)
            ledger.People.Add(NewNutritionRow(tick,BornResident(id)?.Meals ?? 0));
        f.Nutrition = ledger;
    }

    private void Ate(int id, long portions, string source)
    {
        if (Nutrition is not {} n || portions == 0) return;
        if (portions < 0 || IsDeceased(id)) throw new InvalidOperationException("Invalid nutrition intake.");
        var row = n.People[id-1];
        row.Eaten += portions;
        row.Unassessed += portions;
        row.LastAte = tick;
        if (GuardianFood!=null) SawChildEat(id);
        n.Portions[source] = n.Portions.GetValueOrDefault(source) + portions;
    }

    private bool PrioritizeChild(int giver, CityChild child)
    {
        if (Nutrition is not { CaregiverOffers:true } n || IsDeceased(child.Id)) return false;
        var kid = n.People[child.Id-1];
        var adult = n.People[giver];
        long need = kid.Reserve + kid.Unassessed, own = adult.Reserve + adult.Unassessed;
        return need <= 6 && (own > need || own == need && SharingPreference(giver) >= 50);
    }

    private void OfferPackedRation(int giver, CityChild child, bool arrived = false)
    {
        if (!PrioritizeChild(giver,child) || child.Hunger < PortionRelief || Town.Social!.Pantry[giver] != 1 ||
            Customs?.Carrying[giver] == true || (!arrived && !AtBreakfast(giver)) || residents[giver].Place != residents[giver].Home ||
            ChildPlace(child) != residents[giver].Home) return;
        var history = Town.Social.History!;
        int partner = Town.Social.PartnerId[giver];
        if (history.Pending.TryGetValue(Math.Min(giver+1,partner)-1, out var promise) && promise.Giver == giver+1) return;
        var n = Nutrition!;
        var row = n.People[child.Id-1];
        int hunger = child.Hunger;
        Town.Social.Pantry[giver]--;
        Families!.Portions++;
        child.Meals++;
        child.Hunger -= PortionRelief;
        row.CaregiverMeals++;
        Ate(child.Id,1,"caregiver pantry");
        var receipt = HouseholdNote(giver,"shared_ration",$"I gave my packed portion to resident {child.Id} at home and saw them eat it.");
        row.FirstRation ??= new(child.Id,giver+1,ChildPlace(child),tick,1,0,row.Reserve,n.People[giver].Reserve,hunger,child.Hunger,receipt);
    }

    private void ReviewNutrition()
    {
        if (Nutrition is not {} n) return;
        for (int i=0; i<n.People.Count; i++)
        {
            var row = n.People[i];
            if (tick - row.LastReview < DayMinutes || IsDeceased(i+1)) continue;
            row.LastReview = tick;
            row.Reserve = (int)Math.Clamp(row.Reserve + row.Unassessed - 1, 0, MaxReserve);
            row.EmptyDays = row.Reserve == 0 && row.Unassessed == 0 ? row.EmptyDays + 1 : 0;
            row.Unassessed = 0;
            if (!n.Consequences || row.Reserve > LowReserve) continue;
            row.ImpairedDays++;
            if (i < residents.Length)
            {
                // Use the existing fitness/clinic decision. Care and prior obligations retain their calendars.
                var person = Needs!.People[i];
                person.FitDay = Math.Max(person.FitDay, tick / DayMinutes + 1);
            }
            else if (row.EmptyDays >= CriticalDays && BornResident(i+1) is {} child &&
                child.Active == null && Pupil(child)?.Current == null)
                RegisterNutritionDeath(n, child, row);
        }
    }

    private void RegisterNutritionDeath(PersonalNutrition n, CityChild child, NutritionRow row)
    {
        int home = ChildHome(child), place = ChildPlace(child), guardian = child.With;
        var witness = HouseholdNote(guardian-1, "witnessed_death",
            $"I was with resident {child.Id} at tile {place} when they died.");
        n.Deaths.Add(child.Id, new(child.Id,tick,place,home,row.Eaten,child.Meals,witness));
        occupants?[place]?.Remove(child.Id);
        if (housingResidentsAt != null) housingResidentsAt[home]--;
        if (Town.FocusId == child.Id) Town.FocusId = null;
        int slot = Array.IndexOf(Town.ActiveIds,child.Id);
        if (slot >= 0)
        {
            // The detail budget cannot exceed the founding roster, so a living replacement exists.
            int replacement = Enumerable.Range(1,residents.Length).First(id => !Town.ActiveIds.Contains(id));
            Town.ActiveIds[slot] = replacement;
            Town.Details[slot] = MaterializeResident(replacement-1);
            Town.VisitsByResident[replacement-1]++;
            Town.LastViewedRotation[replacement-1] = Town.Rotations;
            Town.DetailVisits++;
        }
    }

    public object? NutritionReport(int id) => Nutrition is {} n ? new {
        n.Opened, n.Consequences, n.CaregiverOffers, registered = n.People.Count, living = TownPopulation,
        n.Portions, n.Deaths, criticallyDepleted = n.People.Where((r,i)=>!IsDeceased(i+1) && r.Reserve==0).Count(),
        selected = id >= 1 && id <= n.People.Count ? n.People[id-1] : null, guardianFood = GuardianFoodReport(id),
        familyStore = StoreReport(id)
    } : null;

    private void VerifyNutrition(FamilyRegister f)
    {
        if (f.Nutrition is not {} n) return;
        VerifyFamilyCoverage();
        CheckGuardianFood();
        VerifyFamilyStores(f,n);
        if (Needs == null || n.Opened < f.Opened || n.Opened > tick || n.People.Count != LastResidentId ||
            n.Portions.Any(x => x.Value <= 0 || x.Key is not ("checkout" or "family checkout" or "family pantry" or
             "outside pickup" or "prepared dish" or "pantry" or "caregiver pantry" or "shared at home" or "shared at plaza" or "unpaid shelf portion" or "adult home store" or "dependent home store")) ||
            n.CaregiverOffers && !n.Consequences || n.People.Sum(r=>(long)r.CaregiverMeals) != n.Portions.GetValueOrDefault("caregiver pantry") ||
            n.Portions.Values.Sum() != n.People.Sum(r=>r.Eaten) || !n.Consequences && n.Deaths.Count != 0)
            throw new InvalidDataException("Invalid personal nutrition ledger.");
        for (int i=0; i<n.People.Count; i++)
        {
            var r = n.People[i];
            var child = BornResident(i+1);
            if (r.CaregiverMeals < 0 || r.CaregiverMeals > r.Eaten || (r.FirstRation == null) != (r.CaregiverMeals == 0) ||
                r.FirstRation is {} meal && (child == null || !n.CaregiverOffers || meal.Child != child.Id ||
                 meal.Giver != child.Parent && meal.Giver != child.OtherParent || meal.PantryBefore != 1 || meal.PantryAfter != 0 ||
                 meal.ChildReserve is < 0 or > 6 || meal.GiverReserve is < 0 or > MaxReserve || meal.Tick < r.Since ||
                 meal.Tick > tick || meal.ChildHungerBefore - meal.ChildHungerAfter != PortionRelief ||
                 meal.Witness.Kind != "shared_ration" || meal.Witness.ResidentId != meal.Giver || meal.Witness.Tick != meal.Tick ||
                 meal.Witness.Id <= child.Birth.Id || meal.Witness.Id > residents[meal.Giver-1].LastEventId))
                throw new InvalidDataException("Invalid caregiver food transfer.");
            if (r.Since != Math.Max(n.Opened,child?.Birth.Tick ?? 0) || r.LastReview < r.Since || r.LastReview > tick ||
                r.Reserve is < 0 or > MaxReserve || r.EmptyDays < 0 || r.EmptyDays > (r.LastReview-r.Since)/DayMinutes ||
                r.EmptyDays > 0 && r.Reserve != 0 || r.ImpairedDays < 0 || !n.Consequences && r.ImpairedDays > 0 ||
                r.Eaten < 0 || r.Unassessed < 0 || r.Unassessed > r.Eaten || (r.LastAte == null) != (r.Eaten == 0) ||
                r.LastAte < r.Since || r.LastAte > tick || r.StartingMeals < 0 ||
                (child == null ? r.StartingMeals != 0 : r.StartingMeals+r.Eaten != child.Meals))
                throw new InvalidDataException("Invalid individual intake or reserve history.");
        }
        foreach (var (id, death) in n.Deaths)
        {
            if (BornResident(id) is not {} c || death.Id != id || !n.Consequences || death.Tick < c.Birth.Tick ||
                death.Tick > tick || death.Tick != n.People[id-1].LastReview ||
                n.People[id-1].EmptyDays < CriticalDays || n.People[id-1].Reserve != 0 || n.People[id-1].Unassessed != 0 ||
                n.People[id-1].LastAte > death.Tick || n.People[id-1].Eaten != death.Eaten || c.Meals != death.LifetimeMeals ||
                c.Active != null || Pupil(c)?.Current != null || (uint)death.Place >= Roads.Size*Roads.Size ||
                (uint)death.Home >= Roads.Size*Roads.Size || death.Witness.ResidentId != c.With ||
                death.Witness.Kind != "witnessed_death" || death.Witness.Tick != death.Tick ||
                death.Witness.Id <= c.Birth.Id || death.Witness.Id > residents[c.With-1].LastEventId)
                throw new InvalidDataException("Invalid civil death or subsequent activity.");
        }
    }
}
