namespace Brickward.CombinedLoad;

public sealed record ShopAsk(int Seller,int Ward,int Posted,int Expires,int Price,int Offered);
public sealed record TransferLead(int Driver,int Buyer,int ReadAt,ShopAsk Ask,PayingMiss Customer);
public sealed record ShelfWork(int Clerk, int Tick, long Stocked, long Gross, long Receipt);
public sealed record ResaleMeal(int Buyer, int Tick, long Bought, long Eaten, long WalletBefore, long WalletAfter,
    long ShelfBefore, long ShelfAfter, long TillBefore, long TillAfter, long Receipt);
public sealed record ShopTransfer(TransferLead Lead,int Quantity,long Price,long BuyerBefore,long SellerBefore,
    int Booked,int Loaded=-1,int Unloaded=-1,long WageReceipt=0)
{
    public bool IsolatedLot { get; init; }
    public ShelfWork? Stocking { get; init; }
    public ResaleMeal? Meal { get; init; }
}
public sealed class ShopExchange
{
    public int Opened { get; init; }
    public bool Published { get; init; }
    public SortedDictionary<int,ShopAsk> Offers { get; set; } = [];
    public SortedDictionary<int,TransferLead> Leads { get; set; } = [];
    public SortedDictionary<int,ShopTransfer> FirstOrders { get; set; } = [];
    public long PortionsBought { get; set; }
    public long PortionsDelivered { get; set; }
    public long WholesalePaid { get; set; }
    public long Deliveries { get; set; }
    public long ReadAtCounters { get; set; }
}

public sealed partial class CitySimulation
{
    public ShopExchange? Exchange => Town.District?.Freight.Exchange;

    public void SetShopExchange(string mode)
    {
        if (Applications==null || Fleet==null || hasPartialAdvance || mode is not ("local" or "unpublished"))
            throw new ArgumentException("Choose --shop-exchange local|unpublished in a settled cart town with grocer checkout observations.");
        var freight=Town.District!.Freight;
        if (freight.Exchange is {} existing && existing.Published!=(mode=="local"))
            throw new ArgumentException("Restore the pre-exchange checkpoint to change publication.");
        freight.Exchange??=new() { Opened=tick, Published=mode=="local" };
    }

    private int PickupTile(FreightJob job) => job.Resale is {} t ? shops[t.Lead.Ask.Seller] : Town.District!.Freight.FarmTiles[job.Shop];

    // The seller keeps a cartload for its own customers. Take surplus from the back of its unreserved inventory.
    private long SellableBackroom(int shop)
    {
        long retained=Math.Max(CartCapacity,Town.Reserved[shop]);
        if (Town.District!.FoodTrails?[shop] is {Stage:"backroom"} trace)
            retained=Math.Max(retained,trace.Ahead+1);
        return Math.Max(0,Town.Backroom[shop]-retained);
    }

    private void PostWholesaleOffers()
    {
        if (Exchange is not {} market) return;
        foreach(var (id,lead) in market.Leads.ToArray())
            if (lead.Ask.Expires<=tick) market.Leads.Remove(id);
        for(int s=0;s<ShopCount;s++)
        {
            if (market.Offers.TryGetValue(s,out var old) && old.Expires>tick) continue;
            market.Offers.Remove(s);
            long room=SellableBackroom(s);
            if (room<CartCapacity || shopCash[s]-Town.ShopReservedPayroll[s]>=OpeningPay || ShopClosedForWaste(s)) continue;
            market.Offers[s]=new(s,DistrictOfTile(shops[s]),tick,tick+2*DayMinutes,GroceryPrice(s)/2,CartCapacity);
        }
    }

    private int BuyerLot(int shop,ShopAsk ask)
    {
        long free=shopCash[shop]-Town.ShopReservedPayroll[shop];
        if (shop==ask.Seller || shops[shop]==shops[ask.Seller] || ask.Ward!=DistrictOfTile(shops[shop]) ||
            ask.Expires<=tick || shopStock[shop]!=0 || Town.Backroom[shop]!=0 || ShopClosedForWaste(shop) ||
            Town.District!.Freight.Jobs.Values.Any(j=>j.Shop==shop)) return 0;
        long quantity=Math.Min(ask.Offered,Town.Supply!.ReplacementOrders[shop]);
        int shelfFee=FoodFee(shop,1,false);
        quantity=Math.Min(quantity,Math.Max(0,free-FreightFee)/(ask.Price+shelfFee));
        return quantity*(GroceryPrice(shop)-ask.Price-shelfFee)>FreightFee ? (int)quantity : 0;
    }

    private void ReadTransferLead(int i,int shop)
    {
        if (Exchange is not {Published:true} market || HouseholdRole(i)!=6 || residents[i].Place!=shops[shop] ||
            Applications!.Books.GetValueOrDefault(shop)?.Latest is not {} customer || tick-customer.Tick>DayMinutes ||
            Fleet!.Carts[i+1].Loss!=null) return;
        // Each ward has its own commercial bulletin, accessible at its shop counters.
        foreach(var ask in market.Offers.Values.Where(a=>a.Ward==DistrictOfTile(shops[shop])).OrderBy(a=>a.Price).ThenBy(a=>a.Seller))
        {
            if (BuyerLot(shop,ask)==0) continue;
            market.Leads[i+1]=new(i+1,shop,tick,ask,customer);
            market.ReadAtCounters++;
            return;
        }
    }

    private bool TryShopTransfer(int i)
    {
        if (Exchange is not {Published:true} market || !market.Leads.TryGetValue(i+1,out var lead) ||
            lead.ReadAt/DayMinutes>=tick/DayMinutes || Town.HeldWage[i]!=0 || residents[i].Place!=residents[i].Home ||
            Fleet!.Carts[i+1].Loss!=null || Town.TemporaryShop[i]>=0 || Town.Civic!.Orders[i]!=null || InCustody(i) ||
            GuardBooking(i) || Law?.Officer==i+1 || Law?.Guard==i+1 ||
            !market.Offers.TryGetValue(lead.Ask.Seller,out var ask) || ask!=lead.Ask) return false;
        int buyer=lead.Buyer,seller=ask.Seller;
        int quantity=BuyerLot(buyer,ask);
        int haul=RouteMinutes(shops[seller],shops[buyer]);
        int minutes=RouteMinutes(residents[i].Home,shops[seller])+haul+CartUnloadingMinutes;
        if (quantity==0 || ShopClosedForWaste(seller) || SellableBackroom(seller)<quantity ||
            !FitForAppointment(i,minutes) || Needs is {Supported:false} needs && !needs.People[i].HasCar &&
            (!CanReach(i,shops[seller]) || haul>needs.People[i].WalkLimit || !CanReach(i,shops[buyer])) ||
            DailyDraw(i,tick/DayMinutes,8521)>=Math.Clamp(75+residents[i].Hunger/5-residents[i].Fatigue/4,25,95)) return false;
        var farm=FreightQuote(buyer,shopCash[buyer]-Town.ShopReservedPayroll[buyer]-FoodFee(buyer,quantity,false));
        if (farm is {} direct && direct.Portions>=quantity && direct.Price<=ask.Price*(long)direct.Portions) return false;
        long value=(long)ask.Price*quantity;
        var transfer=new ShopTransfer(lead,quantity,value,shopCash[buyer],shopCash[seller],tick);
        shopCash[buyer]-=value;
        shopCash[seller]+=value;
        Town.Backroom[seller]-=quantity;
        Town.Supply!.ReplacementOrders[buyer]-=quantity;
        market.PortionsBought+=quantity;
        market.WholesalePaid+=value;
        market.Offers.Remove(seller);
        market.Leads.Remove(i+1);
        var job=new FreightJob(buyer,-1,quantity,value,transfer.BuyerBefore,transfer.SellerBefore,tick,-1,-1,-1){Resale=transfer};
        ReserveFreight(i,job);
        market.FirstOrders.TryAdd(buyer,transfer);
        return true;
    }

    private bool ValidAsk(ShopAsk a) => (uint)a.Seller<ShopCount && a.Ward==DistrictOfTile(shops[a.Seller]) &&
        a.Posted>=Exchange!.Opened && a.Posted<=tick && a.Expires==a.Posted+2*DayMinutes &&
        a.Offered==CartCapacity && a.Price==GroceryPrice(a.Seller)/2;

    private bool ValidLead(TransferLead l) => ValidAsk(l.Ask) && (uint)l.Buyer<ShopCount && l.Buyer!=l.Ask.Seller &&
        l.Driver>0 && l.Driver<=residents.Length && HouseholdRole(l.Driver-1)==6 && shops[l.Buyer]!=shops[l.Ask.Seller] &&
        DistrictOfTile(shops[l.Buyer])==l.Ask.Ward && l.ReadAt>=l.Ask.Posted && l.ReadAt<l.Ask.Expires && l.ReadAt<=tick &&
        l.Customer.Tick<=l.ReadAt && l.ReadAt-l.Customer.Tick<=DayMinutes && l.Customer.Buyer>0 &&
        l.Customer.Buyer<=residents.Length && l.Customer.Receipt>0 && l.Customer.Receipt<=residents[l.Customer.Buyer-1].LastEventId &&
        l.Customer.Wallet>=GroceryPrice(l.Buyer) && l.Customer.Hunger is >=0 and <=100 &&
        l.Customer.Portions==Math.Min(1+l.Customer.Hunger/40,l.Customer.Wallet/GroceryPrice(l.Buyer));

    private bool ValidSale(ShopTransfer sale) => Exchange is {Published:true} && ValidLead(sale.Lead) &&
        sale.Booked/DayMinutes>sale.Lead.ReadAt/DayMinutes && sale.Booked<sale.Lead.Ask.Expires && sale.Booked<=tick &&
        sale.Quantity>0 && sale.Quantity<=sale.Lead.Ask.Offered && sale.Price==sale.Quantity*(long)sale.Lead.Ask.Price &&
        sale.BuyerBefore>=sale.Price+FreightFee+FoodFee(sale.Lead.Buyer,sale.Quantity,false) && sale.SellerBefore>=0 &&
        (sale.Loaded==-1 || sale.Loaded>sale.Booked && sale.Loaded<=tick) &&
        (sale.Unloaded==-1 ? sale.WageReceipt==0 : sale.Loaded>=0 && sale.Unloaded>sale.Loaded && sale.Unloaded<=tick &&
            sale.WageReceipt>sale.Lead.Customer.Receipt && sale.WageReceipt<=residents[sale.Lead.Driver-1].LastEventId) &&
        (!sale.IsolatedLot || sale.Unloaded>=0) && (sale.Stocking is not {} work ||
            work.Tick>=sale.Unloaded && sale.Unloaded>=0 && work.Tick<=tick && work.Stocked>0 && work.Stocked<=sale.Quantity &&
            work.Gross>0 && work.Clerk>0 && work.Clerk<=residents.Length && work.Receipt>sale.WageReceipt &&
            work.Receipt<=residents[work.Clerk-1].LastEventId) &&
        (sale.Meal is not {} meal || sale.IsolatedLot && sale.Stocking is {} staff && meal.Tick>=staff.Tick && meal.Tick<=tick &&
            meal.Buyer>0 && meal.Buyer<=residents.Length && meal.Receipt>staff.Receipt && meal.Receipt<=residents[meal.Buyer-1].LastEventId &&
            meal.Bought>=meal.Eaten && meal.Eaten>0 && meal.ShelfBefore-meal.ShelfAfter==meal.Bought && meal.ShelfAfter>=0 &&
            meal.WalletAfter>=0 && meal.TillBefore>=0 && meal.WalletBefore-meal.WalletAfter==meal.Bought*GroceryPrice(sale.Lead.Buyer) &&
            meal.TillAfter-meal.TillBefore==meal.WalletBefore-meal.WalletAfter);

    // Stop attributing food to the first consignment when another source enters the bin.
    private void ObserveExchangeArrival(FreightJob job)
    {
        if (Exchange is not {} market || !market.FirstOrders.TryGetValue(job.Shop,out var first) || first.Meal!=null) return;
        bool own=job.Resale!=null && first.Booked==job.BookedAt;
        market.FirstOrders[job.Shop]=first with { IsolatedLot=own && shopStock[job.Shop]==0 && Town.Backroom[job.Shop]==0 };
    }

    private void ObserveExchangeWork(int shop,int worker,long units,long gross,long receipt)
    {
        if (units>0 && Exchange?.FirstOrders.GetValueOrDefault(shop) is { IsolatedLot:true,Stocking:null } first)
            Exchange.FirstOrders[shop]=first with { Stocking=new(worker+1,tick,units,gross,receipt) };
    }

    private void ObserveExchangeMeal(int shop,int buyer,long bought,long eaten,long wallet,long paidWallet,
        long shelf,long till,long paidTill,long receipt)
    {
        if (eaten>0 && Exchange?.FirstOrders.GetValueOrDefault(shop) is {IsolatedLot:true,Stocking:not null,Meal:null} first)
            Exchange.FirstOrders[shop]=first with { Meal=new(buyer+1,tick,bought,eaten,wallet,paidWallet,shelf,
                shopStock[shop],till,paidTill,receipt) };
    }

    private bool ValidFreightTerms(int index,FreightJob job)
    {
        if (job.Portions is <1 or >CartCapacity) return false;
        if (job.Resale is not {} sale)
            return (uint)job.Supplier<EmployerCount && job.WholesaleCents==job.Portions*(GroceryPrice(job.Shop)/2L);
        return ValidSale(sale) && sale.Lead.Driver==index+1 && sale.Lead.Buyer==job.Shop && job.Supplier==-1 &&
            job.BookedAt==sale.Booked && sale.Quantity==job.Portions && sale.Price==job.WholesaleCents &&
            sale.Loaded==-1 && sale.Unloaded==-1 && job.BuyerBefore==sale.BuyerBefore && job.SupplierBefore==sale.SellerBefore;
    }

    private void VerifyExchange()
    {
        if (Exchange is not {} e) return;
        var freight=Town.District!.Freight;
        long active=freight.Jobs.Values.Where(j=>j.Resale!=null).Sum(j=>(long)j.Portions);
        long lost=Fleet?.Carts.Values.Where(c=>c.Loss is {Failure:not null,Load.Resale:not null})
            .Sum(c=>(long)c.Loss!.Load.Portions)??0;
        if (Applications==null || Fleet==null || e.Opened<0 || e.Opened>tick ||
            e.Offers.Any(x=>!ValidAsk(x.Value) || x.Key!=x.Value.Seller) ||
            e.Leads.Any(x=>!ValidLead(x.Value) || x.Key!=x.Value.Driver) ||
            e.FirstOrders.Any(x=>!ValidSale(x.Value) || x.Key!=x.Value.Lead.Buyer) ||
            e.FirstOrders.Values.Sum(x=>(long)x.Quantity)>e.PortionsBought ||
            e.FirstOrders.Values.Sum(x=>x.Price)>e.WholesalePaid ||
            e.FirstOrders.Values.LongCount(x=>x.Unloaded>=0)>e.Deliveries ||
            e.ReadAtCounters<e.Leads.Count || !e.Published && (e.ReadAtCounters!=0 || e.PortionsBought!=0) ||
            e.PortionsBought<0 || e.PortionsBought>freight.PurchasedPortions || e.PortionsDelivered<0 ||
            e.PortionsBought-e.PortionsDelivered!=active+lost || e.Deliveries<0 || e.Deliveries>freight.Deliveries ||
            e.Deliveries>e.PortionsDelivered || e.WholesalePaid<0 || e.WholesalePaid>freight.WholesalePaid ||
            (e.PortionsBought>0)!=(e.FirstOrders.Count>0))
            throw new InvalidDataException("Invalid shop transfer, offer, or cargo settlement.");
    }
}
