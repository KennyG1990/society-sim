namespace Brickward.CombinedLoad;

public sealed record ParenthoodDecision(CityEvent Meeting, CityEvent First, CityEvent Second, int Home,
    int FirstDraw, int SecondDraw, int FirstThreshold, int SecondThreshold);
public sealed class FamilyPlan
{
    public required ParenthoodDecision Decision { get; init; }
    public int Due { get; init; }
    public int ExpectantParent { get; init; }
    public int ChildId { get; set; }
}
public sealed record InfantCare(int Guardian, int Child, int Address, int Start, int Finish, CityEvent Began);
public sealed record InfantVisit(InfantCare Visit, CityEvent Finished, int HungerBefore, int HungerAfter, int PackedBefore);
public sealed record ChildGroceryMeal(int Buyer, int Child, int Shop, CityEvent Purchase, long Bought, long Paid,
    int ChildBefore, int ChildAfter, int AdultBefore, int AdultAfter);
public sealed class CityChild
{
    public int Id { get; init; }
    public int Parent { get; init; }
    public int OtherParent { get; init; }
    public int With { get; set; }
    public required CityEvent Birth { get; init; }
    public required CityEvent ParentBirth { get; init; }
    public int BirthPlace { get; init; }
    public int BirthHome { get; init; }
    public int Hunger { get; set; } = 25;
    public int LastCareDay { get; set; } = -1;
    public InfantCare? Active { get; set; }
    public InfantVisit? FirstCare { get; set; }
    public InfantVisit? LastCare { get; set; }
    public int Visits { get; set; }
    public int Meals { get; set; }
    public int ShopMeals { get; set; }
    public ChildGroceryMeal? FirstShopMeal { get; set; }
    public int DetailVisits { get; set; }
    public int UnavailableDays { get; set; }
    public int LastUnavailableDay { get; set; } = -1;
}
public sealed class FamilyRegister
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PersonalNutrition? Nutrition { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ToddlerCarePolicy? ToddlerCare { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ChildLearningState? Learning { get; set; }
    public bool Proceed { get; init; }
    public int Opened { get; init; }
    public SortedDictionary<int, FamilyPlan> Families { get; set; } = [];
    public List<CityChild> Children { get; set; } = [];
    public ParenthoodDecision? FirstRefusal { get; set; }
    public long Portions { get; set; }
}

public sealed partial class CitySimulation
{
    private const int PregnancyDays = 270, InfantCareMinutes = 240;
    private const string CaringForInfant = "caring for my infant";
    private FamilyRegister? Families => Town?.Social?.History?.Families;
    public int FoundingPopulation => residents.Length;
    private CityChild? BornResident(int id) => Families is {} f && id > residents.Length && id - residents.Length <= f.Children.Count
        ? f.Children[id - residents.Length - 1] : null;

    private CityChild? ChildOf(int id)
    {
        if (Families is not {} f) return null;
        int partner = Town.Social!.PartnerId[id - 1];
        return partner != 0 && f.Families.TryGetValue(Math.Min(id, partner), out var p) && !IsDeceased(p.ChildId) ? BornResident(p.ChildId) : null;
    }
    private int ChildHome(CityChild child) => Loss(child.Id)?.Home ?? residents[child.Parent - 1].Home;
    private int[] ChildrenByWard()
    {
        var counts = new int[DistrictCount];
        if (Families is {} f)
            foreach (var child in f.Children.Where(c => !IsDeceased(c.Id))) counts[DistrictOfTile(ChildHome(child))]++;
        return counts;
    }
    private int ChildPlace(CityChild child) => Loss(child.Id)?.Place ?? residents[child.With - 1].Place;
    private bool Infant(CityChild child) => tick / DayMinutes - child.Birth.Tick / DayMinutes < YearDays;
    private string ChildStage(CityChild child) => (tick / DayMinutes - child.Birth.Tick / DayMinutes) switch
        { < YearDays => "infant", < 3 * YearDays when ToddlerCare != null => "toddler", < AdultDays => "child", _ => "adult" };

    public void SetFamilyPlans(string mode)
    {
        if (mode is not ("defer" or "open") || Town.Social?.History is not {} h || !MixedHousing || hasPartialAdvance)
            throw new ArgumentException("Choose --family-plans defer or open in the settled shared town.");
        if (h.Families is {} f && f.Proceed != (mode == "open"))
            throw new ArgumentException("Restore the original checkpoint to change family planning.");
        h.Families ??= new() { Opened = tick, Proceed = mode == "open" };
    }

    private void FamilyMorning(int i, int j, int day)
    {
        if (Families is not {} f || j <= i || HouseholdRole(i) is 0 or 1 || HouseholdRole(j) is 0 or 1) return;
        if (f.Families.TryGetValue(i + 1, out var plan))
        {
            if (!f.Proceed) return;
            if (plan.ChildId == 0 && tick >= plan.Due) RegisterBirth(plan);
            if (!IsDeceased(plan.ChildId) && BornResident(plan.ChildId) is {} child)
            {
                if (child.Birth.Tick < tick) child.Hunger = Math.Min(100, child.Hunger + 12);
                if (Nutrition is { CaregiverOffers:true })
                {
                    OfferPackedRation(i,child);
                    OfferPackedRation(j,child);
                }
                if (ChildLearning != null) TryPracticeAtHome(child, day);
                if (IsToddler(child, day)) ArrangeToddlerCare(child, day);
                // Transfer physical care only across the same kitchen table.
                if (Infant(child) && child.Active == null && AtBreakfast(i) && AtBreakfast(j) && residents[i].Home == residents[j].Home)
                {
                    int prefer = (day % 2 == 0 ? i : j);
                    if (AvailableForInfant(prefer)) child.With = prefer + 1;
                    else if (AvailableForInfant(prefer == i ? j : i)) child.With = (prefer == i ? j : i) + 1;
                }
                if (GuardianFood?.ContributionsFrom!=null) OfferShoppingMoney(child);
            }
            return;
        }
        // Only a monthly opportunity to discuss parenthood. Both adults must have personally
        // experienced a shared meal, be present, and have resources for another household member.
        var social = Town.Social!;
        if ((day + i) % 30 != 0 || !AtBreakfast(i) || !AtBreakfast(j) || residents[i].Home != residents[j].Home ||
            social.LastEncounter[i] is not {} met || met.Kind is not ("meal_shared" or "meal_received") ||
            social.LastEncounter[j] is not {} other || other.Tick != met.Tick ||
            social.History!.People[i].GuardianId != 0 || social.History.People[j].GuardianId != 0) return;
        int youngest = Math.Min(AgeInDays(social.History.People[i], day), AgeInDays(social.History.People[j], day));
        if (youngest < AdultDays || youngest >= 46 * YearDays) return;
        int Threshold(int index) => residents[index].Cash < 2 * GroceryPrice(Town.GroceryShop[index]) || residents[index].Hunger >= 85
            ? 0 : Math.Clamp(SharingPreference(index) + 4 * social.Trust[index] - residents[index].Fatigue / 3, 5, 95);
        int a = DailyDraw(i, day, 2333), b = DailyDraw(j, day, 2333), ta = Threshold(i), tb = Threshold(j);
        CityEvent Choice(int index, bool yes) => HouseholdNote(index, yes ? "parenthood_yes" : "parenthood_wait",
            yes ? "I told my housemate I would like to raise a child together." : "I decided to wait before raising a child.");
        var decision = new ParenthoodDecision(met, Choice(i, a < ta), Choice(j, b < tb), residents[i].Home, a, b, ta, tb);
        if (a >= ta || b >= tb) { f.FirstRefusal ??= decision; return; }
        int expectant = AgeInDays(social.History.People[i], day) < 46 * YearDays ? i + 1 : j + 1;
        f.Families.Add(i + 1, new() { Decision = decision, ExpectantParent = expectant,
            Due = f.Proceed ? checked(tick + PregnancyDays * DayMinutes) : -1 });
    }

    private void RegisterBirth(FamilyPlan plan)
    {
        var f = Families!;
        int p = plan.Decision.First.ResidentId, q = plan.Decision.Second.ResidentId;
        int id = checked(residents.Length + f.Children.Count + 1);
        int carrier = plan.ExpectantParent, place = residents[carrier - 1].Place;
        var note = HouseholdNote(carrier - 1, "child_born", $"My child, resident {id}, was born today.");
        var child = new CityChild { Id = id, Parent = p, OtherParent = q, With = carrier, ParentBirth = note,
            Birth = new(++eventId, tick, id, "birth", $"Resident {id} was born at tile {place}."),
            BirthPlace = place, BirthHome = residents[carrier - 1].Home };
        f.Children.Add(child);
        Nutrition?.People.Add(NewNutritionRow(tick, 0));
        plan.ChildId = id;
        if (occupants != null) (occupants[ChildPlace(child)] ??= []).Add(id);
        if (housingResidentsAt != null) housingResidentsAt[ChildHome(child)]++;
    }

    private bool AvailableForInfant(int i) => Town.HeldWage[i] == 0 && !InCustody(i) && !HasCourtAppointment(i) &&
        !Sitting(i) && CareMarket?.Bookings.ContainsKey(i + 1) != true && (Needs == null || Needs.People[i].FitDay <= tick / DayMinutes);

    private bool ShareCheckoutWithChild(int i, int shop, long receipt, long unitsSold, long paid, int adultBefore)
    {
        if (unitsSold < 1 || ChildOf(i + 1) is not {} c || c.With != i + 1 || c.Hunger < PortionRelief ||
            c.Hunger + (SharingPreference(i) - 50) < adultBefore && !PrioritizeChild(i,c) || residents[i].Place != shops[shop]) return false;
        var sale = Town.Memories[i].LastOrDefault(e => e.Id == receipt && e.Kind == "purchase");
        if (sale.Id == 0 || paid != unitsSold * GroceryPrice(shop))
            throw new InvalidDataException("A family checkout meal needs an actual paid sale.");
        int before = c.Hunger;
        c.Hunger -= PortionRelief;
        // Reserve one unit of this sale for the child. The buyer consumes the rest.
        residents[i] = residents[i] with { Hunger = Math.Max(0, adultBefore - ((int)unitsSold - 1) * PortionRelief) };
        Town.Social!.Packed++;
        Families!.Portions++;
        c.Meals++;
        c.ShopMeals++;
        Ate(c.Id, 1, "family checkout");
        c.FirstShopMeal ??= new(i + 1, c.Id, shop, sale, unitsSold, paid, before, c.Hunger, adultBefore, residents[i].Hunger);
        return true;
    }

    private bool BeginFamilyCare(int i)
    {
        if (ChildOf(i + 1) is not {} child || child.With != i + 1 ||
            child.LastCareDay == tick / DayMinutes) return false;
        bool toddler = IsToddler(child, tick / DayMinutes);
        var split = TodaysDivision(child);
        bool covering = split?.Carer == i+1;
        if (!covering && !Infant(child) && (!toddler || ToddlerCare!.Households.GetValueOrDefault(child.Id)?.Latest?.Day != tick / DayMinutes))
            return false;
        if (residents[i].Place != residents[i].Home || !(covering ? FreeForHomeCoverage(i) : toddler ? FreeForToddler(i) : AvailableForInfant(i)))
        {
            if (child.LastUnavailableDay != tick / DayMinutes) child.UnavailableDays++;
            child.LastUnavailableDay = tick / DayMinutes;
            return false;
        }
        int duration = covering ? split!.CareEnds - tick : InfantCareMinutes;
        if (duration <= 0) return false;
        string kind = covering ? "school_care_start" : toddler ? "toddler_care_start" : "infant_care_start";
        var note = HouseholdNote(i, kind, covering ? $"I stayed home with child {child.Id} while resident {split!.Provider} sought food or earnings." : $"I set aside four hours at home to care for child {child.Id}.");
        if (covering) Division!.Families[child.Id].CareStarts++;
        child.LastCareDay = tick / DayMinutes;
        child.Active = new(i + 1, child.Id, residents[i].Home, tick, checked(tick + duration), note);
        // Both ages use the same timed appointment, including its persisted historical name.
        Enqueue(ActionKind.FinishInfantCare, i, child.Active.Finish);
        return true;
    }

    private void CompleteFamilyCare(int i)
    {
        var child = ChildOf(i + 1) ?? throw new InvalidDataException("Missing child on the care calendar.");
        if (child.Active is not {} visit || child.With != i + 1 || visit.Finish != tick || ChildPlace(child) != visit.Address)
            throw new InvalidDataException("Infant care requires the same guardian, child, place and time.");
        var social = Town.Social!;
        int hunger = child.Hunger, packed = social.Pantry[i];
        if (packed > 0 && hunger >= PortionRelief)
        {
            social.Pantry[i]--;
            child.Hunger -= PortionRelief;
            child.Meals++;
            Ate(child.Id, 1, "family pantry");
            Families!.Portions++;
        }
        bool toddler = visit.Began.Kind == "toddler_care_start";
        bool covering = visit.Began.Kind == "school_care_start";
        var note = HouseholdNote(i, covering ? "school_care_done" : toddler ? "toddler_care_done" : "infant_care_done", $"I spent {visit.Finish - visit.Start} minutes caring for child {child.Id}." +
            (hunger != child.Hunger ? " I used one portion from my groceries for their meal." : ""));
        child.LastCare = new(visit, note, hunger, child.Hunger, packed);
        if (covering) Division!.Families[child.Id].CareCompleted++;
        if (toddler) FinishToddlerVisit(child, child.LastCare);
        child.FirstCare ??= child.LastCare;
        child.Visits++;
        child.Active = null;
        Town.HouseholdCare++;
        if (Creativity != null) RegisterExperience(i, "care", 35 + DailyDraw(i, 0, 733) / 2);
        residents[i] = residents[i] with { Hunger = Math.Min(100, residents[i].Hunger + 23) };
        StartShopping(i);
    }

    private string ChildActivity(CityChild child) => Pupil(child)?.Current switch
    {
        _ when PeerSchool?.Pupils.GetValueOrDefault(child.Id)?.Pending!=null => "learning from a neighbor at the shop",
        _ when PeerSchool?.Waiting.GetValueOrDefault(child.With) is {Tutor:false} wait && wait.Child==child.Id =>
            "waiting with a guardian for help with a field question",
          _ when RestockWait?.Waiting.GetValueOrDefault(child.With) is {Studying:false} => "waiting with a guardian for food to be stocked",
          _ when FamilyField?.Pupils.GetValueOrDefault(child.Id)?.Current is {} visit =>
            Town.Activity[visit.Guardian-1]=="at the plaza" && visit.Arrived>=0 ?
                visit.Testing ? "testing a prediction at the field bench" : "learning at the field bench" : "on a family field visit",
        { Teacher: 0 } => "practicing at home",
        not null => "learning at home",
        _ when child.Active != null => "receiving family care",
        _ => "with a parent"
    };

    private IEnumerable<CityEvent> FamilyMemories(int id)
    {
        if (Families is not {} f) yield break;
        int partner = Town.Social!.PartnerId[id - 1];
        if (partner <= 0 || !f.Families.TryGetValue(Math.Min(id, partner), out var plan)) yield break;
        yield return id == plan.Decision.First.ResidentId ? plan.Decision.First : plan.Decision.Second;
        if (BornResident(plan.ChildId) is not {} c) yield break;
        if (c.ParentBirth.ResidentId == id) yield return c.ParentBirth;
        if (c.Active is {} active && active.Guardian == id) yield return active.Began;
        if (c.FirstCare is {} first && first.Visit.Guardian == id) yield return first.Finished;
        if (c.LastCare is {} last && last.Visit.Guardian == id) yield return last.Finished;
        foreach (var receipt in LearningMemories(c, id)) yield return receipt;
        foreach (var receipt in ToddlerMemories(c, id)) yield return receipt;
    }
    private TownActor ChildActor(CityChild child, bool detailed)
    {
        int i = child.With - 1, dest = Town.Destination[i];
        return new(child.Id, ChildActivity(child), detailed, PointAt(ChildPlace(child)),
            dest >= 0 ? PointAt(dest) : null, dest >= 0 ? Town.NextDue[i] : null);
    }
    private object ChildProfile(CityChild c) => new { residentId = c.Id, stage = IsDeceased(c.Id) ? "deceased" : ChildStage(c), death = Loss(c.Id), birthDay = c.Birth.Tick / DayMinutes,
        ageDays = (Loss(c.Id)?.Tick ?? tick) / DayMinutes - c.Birth.Tick / DayMinutes, home = ChildHome(c), place = ChildPlace(c), guardianId = c.With,
        c.Parent, c.OtherParent, c.Birth, c.Hunger, assignedJob = (int?)null, wageCents = 0, c.Active, c.Visits, c.Meals };

    public object? FamilyLifeReport(int id) => Families is {} f ? new { f.Opened, f.Proceed, f.FirstRefusal,
        agreed = f.Families.Count, expecting = f.Families.Values.Count(p => p.Due >= 0 && p.ChildId == 0),
        births = f.Children.Count, careVisits = f.Children.Sum(c => (long)c.Visits), f.Portions,
        selected = (BornResident(id) ?? ChildOf(id)) is {} child ? ChildProfile(child) : null,
        first = f.Children.Count == 0 ? null : ChildProfile(f.Children[0]) } : null;
}
