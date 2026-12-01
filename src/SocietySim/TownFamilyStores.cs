namespace Brickward.CombinedLoad;

public sealed record StoredPortion(CityEvent Purchase, int Shop, long Bought, long Price, long WalletBefore,
    long WalletAfter, bool ForChild, int? Address = null, CityEvent? Arrival = null);
public sealed record StoredMeal(StoredPortion Portion, int Eater, CityEvent Served, CityEvent? Received, int HungerBefore, int HungerAfter);
public sealed record StoreCheckout(CityEvent Receipt,int Shop,long Wallet,long Shelf,long FreeBackroom,long FreePayroll);
public sealed class FamilyShopVisits
{
    public int Paid { get; set; }
    public int EmptyOnly { get; set; }
    public int EmptyOnlyWithBackroom { get; set; }
    public int EmptyOnlyWithBackroomAndPayroll { get; set; }
    public int CashOnly { get; set; }
    public int Both { get; set; }
    public int Closed { get; set; }
    public StoreCheckout? LastDenied { get; set; }
}
public sealed class FamilyBin
{
    public List<StoredPortion> Lots { get; set; } = [];
    public long Packed { get; set; }
    public long PackedBeforeBirth { get; set; }
    public long Delivered { get; set; }
    public int ChildMeals { get; set; }
    public int AdultMeals { get; set; }
    public StoredMeal? FirstChildMeal { get; set; }
    public StoredMeal? FirstAdultMeal { get; set; }
}
public sealed class FamilyStoreState
{
    public int Opened { get; init; }
    public bool Earmarking { get; init; }
    public SortedDictionary<int,FamilyBin> Homes { get; set; } = [];
    public SortedDictionary<int,FamilyShopVisits> VisitsAfterBirth { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const int FamilyStoreCapacity = 7;
    public FamilyStoreState? FamilyStores => Nutrition?.Stores;
    public void SetFamilyStore(string policy)
    {
        if (Nutrition is not {CaregiverOffers:true} n || Families is not {Proceed:true} || hasPartialAdvance ||
            policy is not ("shared" or "earmark")) throw new ArgumentException("Choose --family-store shared|earmark in an active family nutrition town.");
        if (n.Stores is {} stores && stores.Earmarking != (policy == "earmark"))
            throw new ArgumentException("Restore the pre-store household checkpoint to change the policy.");
        n.Stores ??= new() { Opened=tick, Earmarking=policy=="earmark" };
    }

    private int StoreKey(int index) => Math.Min(index+1,Town.Social!.PartnerId[index]);
    private static string ArrivalText(int shop,int home) =>
        $"I carried a portion I paid for at shop {shop} to our home at tile {home}.";
    private static string ServiceText(int home,long purchase,int eater) =>
        $"At home on tile {home}, I used the portion from purchase {purchase} for resident {eater}'s meal.";
    private static string ReceivedText(int giver,int home) =>
        $"Resident {giver} gave me a portion from our food store at home on tile {home}.";

    private enum StoreBarrier { Closed, Empty, Cash, Both }
    private static StoreBarrier BarrierAt(StoreCheckout c)
    {
        if (c.Receipt.Kind=="waste_closure") return StoreBarrier.Closed;
        if (c.Receipt.Kind!="purchase_missed") throw new InvalidDataException("Missing family shopper's denial.");
        bool shortOfCash=c.Wallet<GroceryPrice(c.Shop);
        if (c.Shelf==0) return shortOfCash ? StoreBarrier.Both : StoreBarrier.Empty;
        if (shortOfCash) return StoreBarrier.Cash;
        throw new InvalidDataException("No reason for the rejected family checkout.");
    }

    private void ObserveStoreCheckout(int i,int shop,long wallet,long shelf,CityEvent checkout)
    {
        if (FamilyStores is not {} stores || ChildOf(i+1) is not {} child) return;
        if (!stores.VisitsAfterBirth.TryGetValue(child.Parent,out var visits)) stores.VisitsAfterBirth.Add(child.Parent,visits=new());
        if (checkout.Kind=="purchase") { visits.Paid++; return; }
        visits.LastDenied=new(checkout,shop,wallet,shelf,Town.Backroom[shop]-Town.Reserved[shop],shopCash[shop]-Town.ShopReservedPayroll[shop]);
        switch (BarrierAt(visits.LastDenied))
        {
            case StoreBarrier.Closed: visits.Closed++; break;
            case StoreBarrier.Empty:
                visits.EmptyOnly++;
                if (visits.LastDenied.FreeBackroom>0)
                {
                    visits.EmptyOnlyWithBackroom++;
                    if (visits.LastDenied.FreePayroll>=OpeningPay) visits.EmptyOnlyWithBackroomAndPayroll++;
                }
                break;
            case StoreBarrier.Cash: visits.CashOnly++; break;
            case StoreBarrier.Both: visits.Both++; break;
        }
    }

    private bool PackForHomeStore(int i,int shop,long units,long receipt,long wallet,long after,int hunger)
    {
        if (FamilyStores is not {} stores || units==0 || Families!.Families.GetValueOrDefault(StoreKey(i)) is not {} plan ||
            IsDeceased(plan.ChildId) || units==1 && (hunger >= PortionRelief || Nutrition!.People[i].Reserve <= LowReserve)) return false;
        int key=plan.Decision.First.ResidentId;
        var bin=stores.Homes.GetValueOrDefault(key);
        if (bin!=null && (bin.Lots.Count>=FamilyStoreCapacity || bin.Lots.Any(l=>l.Arrival==null && l.Purchase.ResidentId==i+1))) return false;
        if (DailyDraw(i,tick/DayMinutes,8611)>=SharingPreference(i)) return false;
        var purchase=Town.Memories[i].LastOrDefault(e=>e.Id==receipt && e.Kind=="purchase");
        long price=GroceryPrice(shop);
        if (purchase.Id==0 || wallet-after!=units*price || residents[i].Place!=shops[shop])
            throw new InvalidOperationException("Family provisions require a paid portion in the buyer's custody.");
        if (bin==null) stores.Homes.Add(key,bin=new());
        bool protect=stores.Earmarking && DailyDraw(i,tick/DayMinutes,8617)<SharingPreference(i);
        bin.Lots.Add(new(purchase,shop,units,price,wallet,after,protect));
        bin.Packed++;
        if (plan.ChildId==0) bin.PackedBeforeBirth++;
        Town.Social!.Packed++;
        residents[i]=residents[i] with { Hunger=Math.Max(0,hunger-((int)units-1)*PortionRelief) };
        return true;
    }

    private void DeliverFamilyStore(int i)
    {
        if (FamilyStores?.Homes.GetValueOrDefault(StoreKey(i)) is not {} bin || residents[i].Place!=residents[i].Home) return;
        int slot=bin.Lots.FindIndex(l=>l.Arrival==null && l.Purchase.ResidentId==i+1);
        if (slot>=0)
        {
            var lot=bin.Lots[slot];
            var arrived=HouseholdNote(i,"store_arrival",ArrivalText(lot.Shop,residents[i].Home));
            bin.Lots[slot]=lot with { Address=residents[i].Home, Arrival=arrived };
            bin.Delivered++;
        }
        ServeFamilyStore(i);
    }

    private void ServeFamilyStore(int i)
    {
        if (FamilyStores?.Homes.GetValueOrDefault(StoreKey(i)) is not {} bin || bin.Lots.Count==0 ||
            residents[i].Place!=residents[i].Home || InCustody(i)) return;
        int home=residents[i].Home, eater=i+1, hunger=residents[i].Hunger;
        var plan=Families!.Families[StoreKey(i)];
        var child=BornResident(plan.ChildId);
        bool present=child!=null && !IsDeceased(child.Id) && ChildPlace(child)==home;
        bool Hungry(int id,int amount,int level) => amount>=PortionRelief && Nutrition!.People[id-1].Reserve<=level &&
            Nutrition.People[id-1].Unassessed==0;
        bool serveChild=present && Hungry(child!.Id,child.Hunger,6);
        if (serveChild) { eater=child!.Id; hunger=child.Hunger; }
        else if (!Hungry(eater,hunger,LowReserve)) return;
        // Earmarked portions remain available for their dependent, or revert to shared stock after a death.
        int slot=bin.Lots.FindIndex(l=>l.Address==home && l.Arrival is {} arrival && arrival.Tick<tick &&
            (serveChild || !l.ForChild || IsDeceased(plan.ChildId)));
        if (slot<0) return;
        var portion=bin.Lots[slot];
        bin.Lots.RemoveAt(slot);
        int after=hunger-PortionRelief;
        if (serveChild) { child!.Hunger=after; child.Meals++; Families.Portions++; bin.ChildMeals++; }
        else { residents[i]=residents[i] with { Hunger=after }; bin.AdultMeals++; }
        Ate(eater,1,serveChild?"dependent home store":"adult home store");
        var served=HouseholdNote(i,"store_meal",ServiceText(home,portion.Purchase.Id,eater));
        CityEvent? received=serveChild ? new(++eventId,tick,eater,"store_received",ReceivedText(i+1,home)) : null;
        var meal=new StoredMeal(portion,eater,served,received,hunger,after);
        if (serveChild) bin.FirstChildMeal ??= meal;
        else bin.FirstAdultMeal ??= meal;
    }

    private IEnumerable<CityEvent> StoreMemories(int id)
    {
        int parent=BornResident(id)?.Parent ?? id;
        if (FamilyStores?.Homes.GetValueOrDefault(StoreKey(parent-1)) is not {} bin) yield break;
        var meals=new[]{bin.FirstChildMeal,bin.FirstAdultMeal}.OfType<StoredMeal>();
        foreach (var lot in bin.Lots.Concat(meals.Select(m=>m.Portion)))
        {
            if (lot.Purchase.ResidentId==id) yield return lot.Purchase;
            if (lot.Arrival is {} delivered && delivered.ResidentId==id) yield return delivered;
        }
        foreach (var meal in meals)
        {
            if (meal.Served.ResidentId==id) yield return meal.Served;
            if (meal.Received is {} own && own.ResidentId==id) yield return own;
        }
    }

    private object? StoreReport(int resident) => FamilyStores is {} stores ? new {
        stores.Opened, stores.Earmarking, households=stores.Homes.Count, capacity=FamilyStoreCapacity,
        packed=stores.Homes.Values.Sum(b=>b.Packed), delivered=stores.Homes.Values.Sum(b=>b.Delivered),
        onHand=stores.Homes.Values.Sum(b=>b.Lots.Count(l=>l.Arrival!=null)),
        inTransit=stores.Homes.Values.Sum(b=>b.Lots.Count(l=>l.Arrival==null)),
        adultMeals=stores.Homes.Values.Sum(b=>b.AdultMeals), childMeals=stores.Homes.Values.Sum(b=>b.ChildMeals),
        selected=resident>0 && resident<=LastResidentId ? stores.Homes.GetValueOrDefault(StoreKey((BornResident(resident)?.Parent??resident)-1)) : null
    } : null;

    private void VerifyFamilyStores(FamilyRegister families,PersonalNutrition nutrition)
    {
        var stores=nutrition.Stores;
        long adults=nutrition.Portions.GetValueOrDefault("adult home store"),children=nutrition.Portions.GetValueOrDefault("dependent home store");
        if (adults!=(stores?.Homes.Values.Sum(b=>(long)b.AdultMeals)??0) || children!=(stores?.Homes.Values.Sum(b=>(long)b.ChildMeals)??0))
            throw new InvalidDataException("Family store intake does not match the nutrition ledger.");
        if (stores==null) return;
        if (!families.Proceed || !nutrition.CaregiverOffers || stores.Opened<nutrition.Opened || stores.Opened>tick)
            throw new InvalidDataException("Invalid family store opening.");
        foreach (var (key,v) in stores.VisitsAfterBirth)
        {
            var plan=families.Families.GetValueOrDefault(key);
            if (plan==null || BornResident(plan.ChildId) is not {} child || v.Paid<0 || v.EmptyOnly<0 || v.CashOnly<0 ||
                v.EmptyOnlyWithBackroomAndPayroll<0 || v.EmptyOnlyWithBackroomAndPayroll>v.EmptyOnlyWithBackroom || v.EmptyOnlyWithBackroom>v.EmptyOnly ||
                v.Both<0 || v.Closed<0 || (v.LastDenied==null)!=(v.EmptyOnly+v.CashOnly+v.Both+v.Closed==0) ||
                v.LastDenied is {} last && ((uint)last.Shop>=ShopCount || last.Wallet<0 || last.Shelf<0 || last.FreeBackroom<0 || last.FreePayroll<0 ||
                    last.Receipt.ResidentId!=key && last.Receipt.ResidentId!=child.OtherParent ||
                    last.Receipt.Id<=child.Birth.Id || last.Receipt.Id>eventId || last.Receipt.Tick<Math.Max(child.Birth.Tick,stores.Opened) ||
                    last.Receipt.Tick>tick || Loss(child.Id) is {} death && last.Receipt.Id>=death.Witness.Id ||
                    (BarrierAt(last) switch {StoreBarrier.Closed=>v.Closed, StoreBarrier.Empty=>v.EmptyOnly,
                        StoreBarrier.Cash=>v.CashOnly, _=>v.Both})==0))
                throw new InvalidDataException("Invalid family's post-birth shopping evidence.");
        }
        var accounted=new HashSet<long>();
        foreach (var (key,bin) in stores.Homes)
        {
            if (!families.Families.TryGetValue(key,out var plan)) throw new InvalidDataException("Unregistered family store.");
            bool Parent(int id) => id==key || id==plan.Decision.Second.ResidentId;
            bool ValidLot(StoredPortion lot)
            {
                var sale=lot.Purchase;
                if (!accounted.Add(sale.Id) || !Parent(sale.ResidentId) || sale.Kind!="purchase" || sale.Summary!=CheckoutSummary(lot.Bought,false) || sale.Tick<stores.Opened ||
                    sale.Tick<plan.Decision.Second.Tick || sale.Id<=plan.Decision.Second.Id || sale.Id>residents[sale.ResidentId-1].LastEventId ||
                    sale.Tick>tick || (uint)lot.Shop>=ShopCount || lot.Bought is <1 or >3 || lot.Price!=GroceryPrice(lot.Shop) ||
                    lot.WalletAfter<0 || lot.WalletBefore<lot.WalletAfter || lot.WalletBefore-lot.WalletAfter!=lot.Bought*lot.Price ||
                    DailyDraw(sale.ResidentId-1,sale.Tick/DayMinutes,8611)>=SharingPreference(sale.ResidentId-1) ||
                    lot.ForChild != (stores.Earmarking && DailyDraw(sale.ResidentId-1,sale.Tick/DayMinutes,8617)<SharingPreference(sale.ResidentId-1)))
                    return false;
                if (lot.Arrival is not {} at) return lot.Address==null;
                return at.Kind=="store_arrival" && at.ResidentId==sale.ResidentId && at.Tick>sale.Tick && at.Tick<=tick &&
                    at.Id>sale.Id && at.Id<=residents[at.ResidentId-1].LastEventId && lot.Address==HomeAtReceipt(at.ResidentId,at.Tick,at.Id) &&
                    at.Summary==ArrivalText(lot.Shop,lot.Address.Value);
            }
            bool ValidMeal(StoredMeal m,bool dependent)
            {
                var e=m.Served;
                return ValidLot(m.Portion) && m.Portion.Arrival is {} at && e.Kind=="store_meal" && Parent(e.ResidentId) &&
                    e.Tick>at.Tick && e.Tick<=tick && e.Id>at.Id && e.Id<=residents[e.ResidentId-1].LastEventId &&
                    m.Portion.Address is int home && home==HomeAtReceipt(e.ResidentId,e.Tick,e.Id) &&
                    e.Summary==ServiceText(home,m.Portion.Purchase.Id,m.Eater) && m.HungerBefore is >=PortionRelief and <=100 &&
                    m.HungerAfter==m.HungerBefore-PortionRelief && (dependent ? m.Eater==plan.ChildId &&
                        m.Received is {} own && own.ResidentId==m.Eater && own.Kind=="store_received" &&
                        own.Tick==e.Tick && own.Id==e.Id+1 && own.Id<=eventId && own.Summary==ReceivedText(e.ResidentId,home) &&
                        BornResident(m.Eater) is {} c && c.Birth.Id<e.Id && (Loss(m.Eater) is not {} death || e.Id<death.Witness.Id) :
                        m.Received==null && m.Eater==e.ResidentId && (!m.Portion.ForChild || Loss(plan.ChildId) is {} lost && lost.Witness.Id<e.Id));
            }
            if (bin.Packed<1 || bin.PackedBeforeBirth<0 || bin.PackedBeforeBirth>bin.Packed ||
                bin.Packed-bin.PackedBeforeBirth>(stores.VisitsAfterBirth.GetValueOrDefault(key)?.Paid??0) ||
                plan.ChildId==0 && bin.PackedBeforeBirth!=bin.Packed || bin.Lots.Count>FamilyStoreCapacity || bin.AdultMeals<0 || bin.ChildMeals<0 ||
                bin.Packed!=bin.Lots.Count+(long)bin.AdultMeals+bin.ChildMeals ||
                bin.Delivered!=bin.Packed-bin.Lots.Count(l=>l.Arrival==null) ||
                bin.Lots.Any(l=>!ValidLot(l)) ||
                bin.Lots.Where(l=>l.Arrival==null).GroupBy(l=>l.Purchase.ResidentId).Any(group=>group.Count()>1) ||
                (bin.AdultMeals==0)!=(bin.FirstAdultMeal==null) || (bin.ChildMeals==0)!=(bin.FirstChildMeal==null) ||
                bin.FirstAdultMeal is {} adult && !ValidMeal(adult,false) || bin.FirstChildMeal is {} kid && !ValidMeal(kid,true))
                throw new InvalidDataException("Invalid family store purchase, custody or meal.");
        }
    }
}
