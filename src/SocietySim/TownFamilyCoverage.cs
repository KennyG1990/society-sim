namespace Brickward.CombinedLoad;

public sealed record CoverageAgreement(int Day,int Tick,int Child,int Home,int Carer,int Provider,int CareEnds,
    long CarerWageQuote,long ProviderWageQuote,long ProviderWallet,string Basis,CityEvent? PreviousReturn,CityEvent CarerConsent,CityEvent ProviderConsent);
public sealed record CoveredPay(CoverageAgreement Plan,InfantCare Care,CityEvent Wage,int Workplace);
public sealed record ReturnWithFood(CoverageAgreement Plan,CityEvent Checkout,CityEvent Return,int Portions,int PantryBefore,int PantryAfter);
public sealed class CoverageFamily
{
    public int LastConsideredDay { get; set; } = -1;
    public int ApartOrOccupied { get; set; }
    public int NoKnownMeans { get; set; }
    public int Declined { get; set; }
    public int Agreements { get; set; }
    public int CareStarts { get; set; }
    public int CareCompleted { get; set; }
    public int OverlappingPaydays { get; set; }
    public int Packed { get; set; }
    public int HandedOver { get; set; }
    public int TriedDifferentProvider { get; set; }
    public CoverageAgreement? Latest { get; set; }
    public CoverageAgreement? FirstChange { get; set; }
    public CoveredPay? FirstPay { get; set; }
    public CityEvent? Checkout { get; set; }
    public bool Carrying { get; set; }
    public ReturnWithFood? LastReturn { get; set; }
    public ReturnWithFood? FirstDelivery { get; set; }
}
public sealed class HouseholdCoverage
{
    public bool Coordinate { get; init; }
    public int Opened { get; init; }
    public SortedDictionary<int,CoverageFamily> Families { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const string HomeCoverage = "looking after my child at home";
    public HouseholdCoverage? Division => Nutrition?.Coverage;
    public void SetFamilyCoverage(string mode)
    {
        if (Nutrition is not { CaregiverOffers:true } n || hasPartialAdvance || mode is not ("usual" or "coordinate"))
            throw new ArgumentException("Choose usual or coordinate in a settled town with active nutrition.");
        if (n.Coverage is {} p && p.Coordinate != (mode=="coordinate"))
            throw new ArgumentException("Restore the pre-coverage save to change household planning.");
        n.Coverage ??= new() { Opened=tick, Coordinate=mode=="coordinate" };
    }

    private CoverageAgreement? TodaysDivision(CityChild child) =>
        Division?.Families.GetValueOrDefault(child.Id)?.Latest is {} plan && plan.Day==tick/DayMinutes ? plan : null;

    private bool FreeForHomeCoverage(int i) => AtCareHome(i,residents[i].Home) && !GuardBooking(i) && !Sitting(i) &&
        CareMarket?.Bookings.ContainsKey(i+1)!=true && Needs!.People[i].StaffWard < 0;
    private long KnownShiftQuote(int i)
    {
        if (!FitForAppointment(i,jobs[i].DurationMinutes) || !CanPay(i) ||
            Needs is { Supported:false } && !CanReach(i,residents[i].Work) ||
            HouseholdRole(i) is 0 or 4 && UnfilledDemand(jobs[i].Shop)==0) return 0;
        return Wage(i);
    }

    private void ConsiderCoverage(int first)
    {
        if (Division is not {} p || ChildOf(first+1) is not {} child || child.Active!=null ||
            Pupil(child)?.Current!=null || FamilyField?.Pupils.GetValueOrDefault(child.Id)?.Current!=null || child.Hunger < 55) return;
        int day=tick/DayMinutes, age=day-child.Birth.Tick/DayMinutes;
        if (age is < 3*YearDays or >= 12*YearDays) return;
        if (!p.Families.TryGetValue(child.Id,out var f)) p.Families.Add(child.Id,f=new());
        if (f.LastConsideredDay==day) return;
        f.LastConsideredDay=day;
        int other=(first+1==child.Parent?child.OtherParent:child.Parent)-1, home=residents[first].Home;
        if (home!=residents[other].Home || !FreeForHomeCoverage(first) || !FreeForHomeCoverage(other) ||
            Town.NextDue[other]<tick || tick%DayMinutes>=LastBooking)
        { f.ApartOrOccupied++; return; }
        long a=KnownShiftQuote(first), b=KnownShiftQuote(other);
        bool canShop(int i) => residents[i].Cash>=GroceryPrice(Town.GroceryShop[i]) || Town.Social!.Pantry[i]>0;
        if (a==0 && b==0 && !canShop(first) && !canShop(other)) { f.NoKnownMeans++; return; }
        if (!p.Coordinate) return;
        int provider = a!=b ? (a>b?first:other) : canShop(first)!=canShop(other) ?
            (canShop(first)?first:other) : child.With==first+1?other:first;
        string basis = a!=b ? "available shift" : "food trip";
        // The runner can recount their own unsuccessful trip at this meeting.
        if (f.LastReturn is { Portions:0 } failed && failed.Plan.Provider==provider+1 &&
            failed.Plan.Day==day-1 && (provider==first ? b>0 || canShop(other) : a>0 || canShop(first)))
        { provider=provider==first?other:first; basis="try another provider after an empty trip"; }
        int carer=provider==first?other:first;
        int Willingness(int person,int urgency) => Math.Clamp(SharingPreference(person) + urgency +
            Town.Social!.Trust[person]*3 - residents[person].Fatigue/5,5,95);
        int urgency=child.Hunger/3 + (Nutrition!.People[child.Id-1].Reserve<=6 ? 15 : 0);
        if (DailyDraw(carer,day,7883)>=Willingness(carer,urgency) ||
            DailyDraw(provider,day,7889)>=Willingness(provider,urgency))
        { f.Declined++; return; }
        int duration=Math.Max(InfantCareMinutes,jobs[provider].DurationMinutes+2*RouteMinutes(home,residents[provider].Work));
        int end=Math.Min(day*DayMinutes+LastBooking,Math.Max(tick,Town.NextDue[carer])+duration);
        if (end<=Math.Max(tick,Town.NextDue[carer])) { f.ApartOrOccupied++; return; }
        var stay=HouseholdNote(carer,"coverage_agreed",$"I agreed to stay home with resident {child.Id} until minute {end}.");
        var go=HouseholdNote(provider,"provision_agreed",$"I agreed to look for earnings or food for resident {child.Id}. Our reason was {basis}.");
        f.Latest=new(day,tick,child.Id,home,carer+1,provider+1,end,carer==first?a:b,provider==first?a:b,
            residents[provider].Cash,basis,basis.StartsWith("try another",StringComparison.Ordinal)?f.LastReturn?.Return:null,stay,go);
        if (basis.StartsWith("try another",StringComparison.Ordinal)) { f.TriedDifferentProvider++; f.FirstChange??=f.Latest; }
        f.Agreements++;
        child.With=carer+1;
        f.Checkout=null;
        f.Carrying=false;
    }

    private void NoteCoverageWage(int i,CityEvent wage)
    {
        if (ChildOf(i+1) is not {} c || TodaysDivision(c) is not {} plan || plan.Provider!=i+1 ||
            c.Active is not { Began.Kind:"school_care_start" } care || ChildPlace(c)!=plan.Home || care.Guardian!=plan.Carer) return;
        var f=Division!.Families[c.Id];
        f.OverlappingPaydays++;
        f.FirstPay??=new(plan,care,wage,residents[i].Place);
    }

    private bool TryPackForDependent(int i,long bought,int before,long receipt)
    {
        if (Division is not { Coordinate:true } || ChildOf(i+1) is not {} c || TodaysDivision(c) is not {} plan ||
            plan.Provider!=i+1 || c.With!=plan.Carer || ChildPlace(c)!=plan.Home) return false;
        var evidence=Town.Memories[i].LastOrDefault(e=>e.Id==receipt && e.Kind is "purchase" or "purchase_missed");
        if (evidence.Id==0) return false;
        var f=Division.Families[c.Id];
        f.Checkout=evidence;
        if (bought<1 || Town.Social!.Pantry[i]!=0 || !PrioritizeChild(i,c)) return false;
        Town.Social.Pantry[i]=1;
        Town.Social.Packed++;
        residents[i]=residents[i] with { Hunger=Math.Max(0,before-((int)bought-1)*PortionRelief) };
        f.Packed++;
        f.Carrying=true;
        return true;
    }

    private void ProviderReturns(int i)
    {
        if (ChildOf(i+1) is not {} c || TodaysDivision(c) is not {} plan || plan.Provider!=i+1 ||
            residents[i].Place!=plan.Home || ChildPlace(c)!=plan.Home) return;
        var f=Division!.Families[c.Id];
        if (f.Checkout is not {} bought || bought.Tick>tick || f.LastReturn?.Checkout.Id==bought.Id) return;
        int before=Town.Social!.Pantry[i];
        int eaten=c.Meals;
        if (f.Carrying && before==1) OfferPackedRation(i,c,arrived:true);
        int portions=c.Meals-eaten;
        var said=HouseholdNote(i,"provision_return",portions>0?
            $"I brought a paid portion home to {c.Id} and watched them eat.":
            $"I returned to {c.Id} at home. I did not deliver a meal this trip.");
        f.LastReturn=new(plan,bought,said,portions,before,Town.Social.Pantry[i]);
        f.Carrying=false;
        if (portions>0) { f.HandedOver++; f.FirstDelivery??=f.LastReturn; }
    }

    private void VerifyFamilyCoverage()
    {
        if (Division is not {} p) return;
        if (Nutrition is not { CaregiverOffers:true } n || p.Opened<n.Opened || p.Opened>tick) throw new InvalidDataException("Invalid family coverage profile.");
        foreach(var (id,f) in p.Families)
        {
            if (BornResident(id) is not {} c || f.LastConsideredDay>tick/DayMinutes || f.ApartOrOccupied<0 || f.NoKnownMeans<0 ||
                f.Agreements<0 || f.CareCompleted<0 || f.CareStarts-f.CareCompleted is < 0 or > 1 ||
                f.CareStarts>f.Agreements || (f.Agreements>0)!=(f.Latest!=null) || !p.Coordinate && f.Agreements>0 ||
                f.OverlappingPaydays<0 || (f.FirstPay!=null)!=(f.OverlappingPaydays>0) || f.Packed<f.HandedOver ||
                f.HandedOver<0 || (f.FirstDelivery!=null)!=(f.HandedOver>0) ||
                f.FirstDelivery is {} served && (served.Portions!=1 || served.PantryBefore!=1 || served.PantryAfter!=0 ||
                  served.Checkout.Kind!="purchase" || served.Return.Tick<served.Checkout.Tick || served.Return.ResidentId!=served.Plan.Provider))
                throw new InvalidDataException("Invalid household coverage or meal ledger.");
            void CheckPlan(CoverageAgreement a)
            {
                if (a.Child!=id || a.Carer==a.Provider || (a.Carer!=c.Parent && a.Carer!=c.OtherParent) ||
                (a.Provider!=c.Parent && a.Provider!=c.OtherParent) || a.Tick<p.Opened || a.Tick>tick || a.Tick/DayMinutes!=a.Day ||
                a.CareEnds<=a.Tick || a.CareEnds/DayMinutes!=a.Day || a.CarerConsent.ResidentId!=a.Carer ||
                a.ProviderConsent.ResidentId!=a.Provider || a.CarerConsent.Tick!=a.Tick || a.ProviderConsent.Tick!=a.Tick ||
                a.CarerConsent.Kind!="coverage_agreed" || a.ProviderConsent.Kind!="provision_agreed" ||
                a.ProviderConsent.Id!=a.CarerConsent.Id+1 || a.CarerConsent.Id<=c.Birth.Id ||
                a.ProviderConsent.Id>residents[a.Provider-1].LastEventId || a.CarerConsent.Id>residents[a.Carer-1].LastEventId ||
                a.Home!=HomeAtReceipt(a.Carer,a.Tick,a.CarerConsent.Id) || a.Home!=HomeAtReceipt(a.Provider,a.Tick,a.ProviderConsent.Id) ||
                a.CarerWageQuote<0 || a.ProviderWageQuote<0 || a.ProviderWallet<0 ||
                (a.PreviousReturn!=null)!=(a.Basis=="try another provider after an empty trip") ||
                a.PreviousReturn is {} last && (last.ResidentId!=a.Carer || last.Kind!="provision_return" ||
                    last.Tick/DayMinutes!=a.Day-1 || last.Id>=a.CarerConsent.Id))
                    throw new InvalidDataException("Invalid household agreement.");
            }
            if (f.Latest is {} latest) CheckPlan(latest);
            if (c.Active is { Began.Kind:"school_care_start" } current &&
                (f.Latest is not {} today || today.Day!=current.Start/DayMinutes || today.Carer!=current.Guardian ||
                 today.Home!=current.Address || today.Tick>current.Start || today.CareEnds!=current.Finish))
                throw new InvalidDataException("Active care disagrees with the household agreement.");
            if (f.FirstChange is {} changed) CheckPlan(changed);
            if ((f.FirstChange!=null)!=(f.TriedDifferentProvider>0) || f.TriedDifferentProvider<0 || f.TriedDifferentProvider>f.Agreements)
                throw new InvalidDataException("Invalid change of household roles.");
            if (f.FirstPay is {} pay)
            {
                CheckPlan(pay.Plan);
                VerifyCareAppointment(c,pay.Care);
                if (pay.Care.Guardian!=pay.Plan.Carer || pay.Care.Address!=pay.Plan.Home || pay.Care.Start<pay.Plan.Tick ||
                    pay.Care.Finish!=pay.Plan.CareEnds || pay.Wage.Tick<pay.Care.Start || pay.Wage.Tick>pay.Care.Finish ||
                    pay.Wage.ResidentId!=pay.Plan.Provider || pay.Wage.Kind!="wage" ||
                    pay.Wage.Id<=pay.Care.Began.Id || pay.Wage.Id>residents[pay.Plan.Provider-1].LastEventId)
                    throw new InvalidDataException("Payday did not overlap the other parent's care.");
            }
            void CheckReturn(ReturnWithFood trip)
            {
                CheckPlan(trip.Plan);
                if (trip.Checkout.ResidentId!=trip.Plan.Provider || trip.Checkout.Kind is not ("purchase" or "purchase_missed") ||
                    trip.Return.Kind!="provision_return" || trip.Return.ResidentId!=trip.Plan.Provider ||
                    trip.Return.Id<=trip.Checkout.Id || trip.Checkout.Id<=trip.Plan.ProviderConsent.Id ||
                    trip.Return.Tick<trip.Checkout.Tick || trip.Return.Tick/DayMinutes!=trip.Plan.Day ||
                    trip.Portions is < 0 or > 1 || trip.PantryBefore is < 0 or > 1 || trip.PantryAfter<0 ||
                    trip.PantryBefore-trip.PantryAfter!=trip.Portions || trip.Portions==1 && trip.Checkout.Kind!="purchase")
                    throw new InvalidDataException("Invalid provider return or meal.");
            }
            if (f.LastReturn is {} ret) CheckReturn(ret);
            if (f.FirstDelivery is {} first) CheckReturn(first);
        }
    }
}
