namespace Brickward.CombinedLoad;

public sealed record MissedChildMeal(int Child,int Shop,int ChildHunger,CityEvent Checkout);
public sealed record GuardianChoice(MissedChildMeal Earlier,MissedChildMeal Later,int Shop,int Until,CityEvent Action);
public sealed class FoodRecollections
{
    public MissedChildMeal? Earlier { get; set; }
    public MissedChildMeal? Latest { get; set; }
    public long QueueChoices { get; set; }
    public long Grants { get; set; }
    public long GrantedCents { get; set; }
    public FamilyShoppingGrant? FirstGrant { get; set; }
    public FamilyShoppingGrant? LatestGrant { get; set; }
    public FamilyShoppingGrant? FirstChildPurchase { get; set; }
    public GuardianChoice? FirstQueue { get; set; }
}
public sealed class GuardianFoodState
{
    public int Opened { get; init; }
    public int? ResponsesFrom { get; set; }
    public int? ContributionsFrom { get; set; }
    public SortedDictionary<int,FoodRecollections> Guardians { get; set; } = [];
}

public sealed partial class CitySimulation
{
    public GuardianFoodState? GuardianFood => Nutrition?.FoodMemory;

    private object? GuardianFoodReport(int resident) => GuardianFood is {} p ? new {
        p.Opened, p.ResponsesFrom, p.ContributionsFrom, rememberingGuardians=p.Guardians.Count,
        choicesToQueue=p.Guardians.Values.Sum(r=>r.QueueChoices), householdContributions=p.Guardians.Values.Sum(r=>r.Grants),
        contributedCents=p.Guardians.Values.Sum(r=>r.GrantedCents), selected=p.Guardians.GetValueOrDefault(resident)
    } : null;

    public void SetGuardianFood(string mode)
    {
        if (mode is not ("remember" or "respond" or "cooperate") || Nutrition is not {CaregiverOffers:true} n ||
            FamilyPickup is not {CanShare:true} || HousingPlan?.Infill?.MixedSites!=true || hasPartialAdvance ||
            mode!="remember" && RestockWait==null)
            throw new ArgumentException("Guardian food memory requires active nutrition and family pickup; responding also requires observed restocks.");
        var policy=n.FoodMemory??=new() {Opened=tick};
        if (mode!="remember") policy.ResponsesFrom??=tick;
        else if (policy.ResponsesFrom!=null) throw new ArgumentException("Restore the prior save to turn off guardian responses.");
        if (mode=="cooperate") policy.ContributionsFrom??=tick;
        else if (policy.ContributionsFrom!=null) throw new ArgumentException("Restore the previous save to turn off family contributions.");
    }

    private void RememberHungryChild(int i,int shop,CityChild child,CityEvent failure,string outcome)
    {
        if (GuardianFood is not {} p || !PickupAgeEligible(child,tick) || child.Hunger<Math.Max(55,HungerToAsk(i)) ||
            outcome is "child ate" or "below need" or "child already served") return;
        if (!p.Guardians.TryGetValue(i+1,out var row)) p.Guardians.Add(i+1,row=new());
        if (row.Latest is {} last)
        {
            if (last.Child!=child.Id) row.Earlier=null;
            else if (last.Checkout.Tick/DayMinutes==tick/DayMinutes) return;
            else row.Earlier=last;
        }
        row.Latest=new(child.Id,shop,child.Hunger,failure);
    }

    private void SawChildEat(int id)
    {
        if (GuardianFood is not {} p || id<=residents.Length || BornResident(id) is not {} child) return;
        // The escort witnesses the meal. The other parent may still remember an unsuccessful trip.
        if (p.Guardians.GetValueOrDefault(child.With) is {} row && row.Latest?.Child==id)
            row.Earlier=row.Latest=null;
    }

    private FoodRecollections? RecallUnfedChild(int i,CityChild child)
    {
        if (GuardianFood?.ResponsesFrom==null || child.With!=i+1 || IsDeceased(child.Id) ||
            GuardianFood.Guardians.GetValueOrDefault(i+1) is not {Earlier:{} a,Latest:{} b} row ||
            b.Child!=child.Id || tick-a.Checkout.Tick>7*DayMinutes || child.Hunger<Math.Max(55,HungerToAsk(i))) return null;
        return row;
    }

    private bool QueueForDependent(int i,int shop,CityEvent failure)
    {
        if (AccompanyingPickupChild(i,shop) is not {} child || RecallUnfedChild(i,child) is not {} row ||
            child.Hunger+SharingPreference(i)<120 || !WaitForStocker(i,shop,failure)) return false;
        var action=HouseholdNote(i,"guardian_food_queue",
            $"I waited at shop {shop} for its stocker. I had seen {child.Id} go without a meal on two different days.");
        row.QueueChoices++;
        row.FirstQueue??=new(row.Earlier!,row.Latest!,shop,Town.NextDue[i],action);
        return true;
    }

    private IEnumerable<CityEvent> GuardianMemories(int id)
    {
        if (GuardianFood?.Guardians.GetValueOrDefault(id) is not {} row) yield break;
        if (row.Earlier is {} a) yield return a.Checkout;
        if (row.Latest is {} b) yield return b.Checkout;
        if (row.FirstQueue is {} choice)
        {
            yield return choice.Earlier.Checkout;
            yield return choice.Later.Checkout;
            yield return choice.Action;
        }
    }

    private void CheckGuardianFood()
    {
        if (GuardianFood is not {} p) return;
        if (Nutrition is not {CaregiverOffers:true} || FamilyPickup is not {CanShare:true} ||
            p.Opened<Nutrition.Opened || p.Opened>tick || p.ResponsesFrom is int from &&
            (RestockWait==null || from<Math.Max(p.Opened,RestockWait.Opened) || from>tick) || p.ContributionsFrom is int pooled &&
            (p.ResponsesFrom==null || pooled<p.ResponsesFrom || pooled>tick))
            throw new InvalidDataException("Guardian food memory is outside the family policy.");
        foreach (var (id,row) in p.Guardians)
        {
            bool Saw(MissedChildMeal m) => BornResident(m.Child) is {} child && (child.Parent==id || child.OtherParent==id) &&
                m.Checkout.ResidentId==id && m.Checkout.Id>0 && m.Checkout.Id<=eventId &&
                m.Checkout.Kind is ("purchase_missed" or "waste_closure") && m.Checkout.Tick>=p.Opened &&
                m.Checkout.Tick<=tick && PickupAgeEligible(child,m.Checkout.Tick) && (uint)m.Shop<ShopCount && m.ChildHunger is >=55 and <=100;
            bool Pair(MissedChildMeal first,MissedChildMeal second) => Saw(first) && Saw(second) && first.Child==second.Child &&
                first.Checkout.Id<second.Checkout.Id && first.Checkout.Tick/DayMinutes<second.Checkout.Tick/DayMinutes;
            bool Good(GuardianChoice c) => p.ResponsesFrom is int on && Pair(c.Earlier,c.Later) &&
                (uint)c.Shop<ShopCount && c.Action.Tick>=on && c.Action.Tick>=c.Later.Checkout.Tick && c.Action.Tick<=tick &&
                c.Action.Tick-c.Earlier.Checkout.Tick<=7*DayMinutes && c.Action.Id>c.Later.Checkout.Id && c.Action.Id<=eventId &&
                c.Action.ResidentId==id && c.Action.Kind=="guardian_food_queue" &&
                c.Until>c.Action.Tick && c.Until-c.Action.Tick<=CounterMinutes;
            if (id<1 || id>residents.Length || row.Latest is {} last && !Saw(last) ||
                row.Earlier is {} first && (row.Latest==null || !Pair(first,row.Latest)) ||
                row.QueueChoices<0 || (row.QueueChoices>0)!=(row.FirstQueue!=null) ||
                row.FirstQueue is {} q && !Good(q))
                throw new InvalidDataException("Invalid guardian food memory or decision.");
            VerifyFamilyGrants(id,row,Pair);
        }
    }
}
