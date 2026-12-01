namespace Brickward.CombinedLoad;

public sealed record CounterStay(int Shop, CityEvent Miss, long Shelf, int Slots, long PreviousWage,
    int Until, bool Studying);
public sealed record RecheckedSale(CounterStay Stay, int Tick, long NewWage, long ShelfBefore,
    int SlotsBefore, long Bought, CityEvent? Pickup);
public sealed class RestockWaitState
{
    public int Opened { get; init; }
    public SortedDictionary<int,CounterStay> Waiting { get; set; } = [];
    public long Finished { get; set; }
    public long Retried { get; set; }
    public long Bought { get; set; }
    public long Pickups { get; set; }
    public List<RecheckedSale> Examples { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const string WaitingForStock = "waiting for the shelves to be stocked";
    public RestockWaitState? RestockWait => Town.FoodPickup?.RestockWait;

    public void ObserveRestocking()
    {
        if (Town.FoodPickup is not {} pickup || HousingPlan?.Infill?.MixedSites!=true || hasPartialAdvance)
            throw new ArgumentException("Observing restocks requires food pickup in a settled mixed district.");
        pickup.RestockWait??=new() { Opened=tick };
    }

    private int RemainingSlots(PickupShop station) => station.Day==tick/DayMinutes ? station.PreparedToday-station.ServedToday : 0;

    private bool CanUseCounter(int i,int shop,bool retail,bool pickup)
    {
        var person=residents[i];
        var child=AccompanyingPickupChild(i,shop);
        int need=Math.Max(55,HungerToAsk(i)), day=tick/DayMinutes;
        bool hungryChild=child!=null && Town.FoodPickup!.Family!.CanShare && PickupAgeEligible(child,tick) &&
            child.Hunger>=need && Town.FoodPickup.Family.Children.GetValueOrDefault(child.Id)?.LastChildCollection?.Tick/DayMinutes!=day;
        if (person.Hunger<need && !hungryChild) return false;
        return retail && person.Cash>=GroceryPrice(shop) ||
            pickup && Town.FoodPickup!.LastMeal[i]?.Tick/DayMinutes!=day;
    }

    private void ObserveCounterStay(int i,int shop,CityEvent miss,int until,bool studying)
    {
        var station=Town.FoodPickup!.Shops[shop];
        RestockWait!.Waiting.Add(i+1,new(shop,miss,shopStock[shop],RemainingSlots(station),
            station.LastWageReceipt,until,studying));
    }

    private bool WaitForStocker(int i,int shop,CityEvent miss)
    {
        if (Town.HeldWage[i]!=0 || InCustody(i) || ShopClosedForWaste(shop) ||
            !CanUseCounter(i,shop,shopStock[shop]==0,true)) return false;
        EnsureOccupants();
        if (occupants[shops[shop]] is not {} local) return false;
        int next=int.MaxValue;
        foreach (int id in local)
        {
            int j=id-1;
            if (j<0 || j>=residents.Length || Town.Activity[j]!="working" || Town.AssignedUnits[j]<=0 ||
                Town.HeldWage[j]<=0 || (Town.TemporaryShop[j]>=0 ? Town.TemporaryShop[j] : jobs[j].Shop)!=shop) continue;
            next=Math.Min(next,Town.NextDue[j]);
        }
        // Allow one minute for already queued transactions at the completion of the observed shift.
        if (next<=tick || (long)next+1-tick>CounterMinutes || next%DayMinutes+1>=LastBooking ||
            next/DayMinutes!=tick/DayMinutes || !FitForAppointment(i,next+1-tick)) return false;
        ObserveCounterStay(i,shop,miss,next+1,false);
        Enqueue(ActionKind.RestockWaitFinish,i,next+1);
        return true;
    }

    private bool RevisitStockedCounter(int i)
    {
        if (RestockWait is not {} policy || !policy.Waiting.Remove(i+1,out var stay)) return false;
        int shop=stay.Shop;
        if (tick!=stay.Until || residents[i].Place!=shops[shop])
            throw new InvalidDataException("A customer left the counter before observing the restock.");
        policy.Finished++;
        var pickup=Town.FoodPickup!;
        var station=pickup.Shops[shop];
        int slots=RemainingSlots(station);
        long shelf=shopStock[shop], wage=station.LastWageReceipt;
        if (wage<=stay.PreviousWage || ShopClosedForWaste(shop) ||
            !CanUseCounter(i,shop,shelf>stay.Shelf,slots>stay.Slots && Town.Backroom[shop]>Town.Reserved[shop])) return false;
        long sales=stockUnitsSold,served=pickup.Consumed;
        // A completed neighborhood-market trip has already restored tomorrow's usual grocer.
        // Settle this visit at the physical counter and keep that separate preference intact.
        int usual=Town.GroceryShop[i];
        Town.GroceryShop[i]=shop;
        VisitGrocer(i,null,rechecking:true);
        if (usual!=shop)
        {
            Town.GroceryShop[i]=usual;
            Town.LastStockoutReceipt[i]=0;
        }
        long bought=stockUnitsSold-sales;
        CityEvent? meal=served==pickup.Consumed ? null : pickup.LastMeal[i];
        policy.Retried++;
        policy.Bought+=bought;
        if (meal!=null) policy.Pickups++;
        if (policy.Examples.Count(x=>x.Stay.Studying==stay.Studying)<8)
            policy.Examples.Add(new(stay,tick,wage,shelf,slots,bought,meal));
        return true;
    }

    private void CheckRestockWait()
    {
        if (RestockWait is not {} p) return;
        if (p.Opened<0 || p.Opened>tick || p.Finished<p.Retried || p.Retried<0 || p.Pickups<0 ||
            p.Bought<0 || p.Bought>(p.Retried-p.Pickups)*3 || p.Examples.Count>p.Retried ||
            p.Examples.GroupBy(x=>x.Stay.Studying).Any(g=>g.Count()>8)) throw new InvalidDataException("Invalid restock totals.");
        bool Valid(CounterStay s) => (uint)s.Shop<ShopCount && s.Miss.Kind=="purchase_missed" && s.Miss.Tick>=p.Opened &&
            s.Miss.Tick<=tick && s.Miss.Id>0 && s.Miss.Id<=eventId && s.Miss.ResidentId>=1 && s.Miss.ResidentId<=residents.Length &&
            s.Until>s.Miss.Tick && s.Until-s.Miss.Tick<=CounterMinutes && s.Shelf>=0 && s.Slots>=0 &&
            s.Slots<=PickupDailyLimit && s.PreviousWage>=0 && s.PreviousWage<s.Miss.Id;
        foreach (var (id,s) in p.Waiting)
            if (!Valid(s) || s.Miss.ResidentId!=id || s.Until<=tick || Town.NextDue[id-1]!=s.Until ||
                Town.FoodPickup!.LastAttempt[id-1]!=s.Miss.Id ||
                residents[id-1].Place!=shops[s.Shop] || Town.HeldWage[id-1]!=0 ||
                Town.Activity[id-1]!=(s.Studying?PeerCounterActivity:WaitingForStock))
                throw new InvalidDataException("Invalid on-site wait for stock.");
        foreach (var e in p.Examples)
            if (!Valid(e.Stay) || e.Tick!=e.Stay.Until || e.Tick>tick || e.NewWage<=e.Stay.Miss.Id ||
                e.NewWage>eventId || e.ShelfBefore<0 || e.SlotsBefore<0 || e.SlotsBefore>PickupDailyLimit ||
                e.ShelfBefore<=e.Stay.Shelf && e.SlotsBefore<=e.Stay.Slots || e.Bought<0 ||
                e.Bought>Math.Min(3,e.ShelfBefore) || e.Pickup is {} m && (e.Bought!=0 ||
                m.Kind is not ("food_pickup" or "family_food_pickup") || m.Tick!=e.Tick || m.ResidentId!=e.Stay.Miss.ResidentId ||
                m.Id<=e.NewWage || m.Id>eventId || e.SlotsBefore==0))
                throw new InvalidDataException("Invalid restock checkout receipt.");
    }
}
