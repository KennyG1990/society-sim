namespace Brickward.CombinedLoad;

// One retail-funded consignment belongs to one resident for the duration of both trips.
public sealed record FreightJob(int Shop, int Supplier, int Portions, long WholesaleCents, long BuyerBefore, long SupplierBefore,
    int BookedAt, int PickupDue, int PickedUpAt, int DropoffDue)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShopTransfer? Resale { get; init; }
}

public sealed record FreightReceipt(int WorkerId, int Shop, int Supplier, int FarmTile, int ShopTile,
    int BookedAt, int PickupDue, int PickedUpAt, int DeliveredAt, int Portions, long WholesaleCents, long WageCents);

public sealed class DistrictFreight
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShopExchange? Exchange { get; set; }
    public int[] FarmTiles { get; set; } = [];
    public SortedDictionary<int, FreightJob> Jobs { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FreightFleet? Vehicles { get; set; }
    public long PurchasedPortions { get; set; }
    public long OutstandingPortions { get; set; }
    public long WholesalePaid { get; set; }
    public long WagesPaid { get; set; }
    public long Deliveries { get; set; }
    public FreightReceipt? FirstBooking { get; set; }
    public FreightReceipt? FirstDelivery { get; set; }
}

public sealed partial class CitySimulation
{
    private const int CartCapacity = 24;
    private const int FreightFee = 450; // Fixed cents per completed job, irrespective of travel time.

    private int[] DistrictFarmTiles()
    {
        // Place one farm on a distinct road-grid parcel near each market. Some shops share
        // a tile in the historic census; neither another farm nor a shop can occupy a farm.
        var occupied = shops.ToHashSet();
        var farms = new int[ShopCount];
        for (int s = 0; s < ShopCount; s++)
        {
            int x = shops[s] % Roads.Size, y = shops[s] / Roads.Size;
            int desired = y * Roads.Size + (x < Roads.Size / 2 ? x + 4 : x - 4);
            int site = desired;
            while (!occupied.Add(site)) site = (site + 1) % (Roads.Size * Roads.Size);
            farms[s] = site;
        }
        return farms;
    }

    private void InitializeDistrictFreight()
    {
        if (tick != 0 || Town.Supply == null || Town.District!.Freight.FarmTiles.Length != 0)
            throw new InvalidOperationException("Freight starts at founding with citywide farm lots.");
        int[] farms = DistrictFarmTiles();
        Town.District.Freight.FarmTiles = farms;
        for (int i = 0; i < residents.Length; i++)
            if (HouseholdRole(i) == 3)
                residents[i] = residents[i] with { Work = farms[jobs[i].Shop] };
    }

    private bool TryDistrictFreight(int i, int offeredShop = -1)
    {
        if (Town.District is not {} district || HouseholdRole(i) != 6 || Town.HeldWage[i] != 0)
            return false;
        var f = district.Freight;
        if (f.Vehicles?.Carts[i + 1].Loss != null) return false;
        var supply = Town.Supply!;
        int count = offeredShop >= 0 ? 1 : ShopCount;
        for (int offset = 0; offset < count; offset++)
        {
            int shop = offeredShop >= 0 ? offeredShop : (jobs[i].Shop + offset) % ShopCount;
            long free = shopCash[shop] - Town.ShopReservedPayroll[shop];
            var selected = BookGroceryOrder(i, shop, free) ?? FreightQuote(shop, free);
            if (selected is not {} quote) continue;
            var (supplier, qty, value) = quote;
            int lot = shop * EmployerCount + supplier;
            long buyer = shopCash[shop], seller = employerCash[supplier];
            shopCash[shop] -= value;
            employerCash[supplier] += value;
            supply.FarmInventory[lot] -= qty;
            supply.AvailableAtMarket[shop] -= qty;
            supply.ReplacementOrders[shop] -= qty;
            supply.RevenueByFirm[supplier] += value;
            supply.Revenue += value;
            supply.SupplierCursor[shop] = (supplier + 1) % EmployerCount;
            var order = new FreightJob(shop, supplier, qty, value, buyer, seller, tick, -1, -1, -1);
            TraceFreightBooking(shop, supplier, i, qty);
            ReserveFreight(i,order);
            return true;
        }
        return false;
    }

    private void ReserveFreight(int i,FreightJob order)
    {
        var f=Town.District!.Freight;
        int shop=order.Shop;
        f.PurchasedPortions+=order.Portions;
        f.OutstandingPortions+=order.Portions;
        f.WholesalePaid+=order.WholesaleCents;
        Town.TemporaryShop[i]=shop;
        Town.HeldWage[i]=FreightFee;
        Town.ShopReservedPayroll[shop]+=FreightFee;
        f.Jobs.Add(i,order);
        string seller=order.Resale is {} transfer ? $"shop {transfer.Lead.Ask.Seller}" : $"firm {order.Supplier}";
        Emit(i,"freight_order",$"Shop {shop} reserved my {FreightFee}-cent delivery fee and purchased {order.Portions} portions from {seller} for {order.WholesaleCents} cents.");
        BeginTrip(i,PickupTile(order),ActionKind.DistrictPickup,order.Resale!=null ?
            "I left for the selling shop to collect the paid consignment." : "I left for the grower's parcel to collect the market's paid order.");
        order=order with { PickupDue=Town.NextDue[i] };
        f.Jobs[i]=order;
        if(order.Resale==null) f.FirstBooking??=FreightSlip(i,order,-1);
    }

    // Quoting neither books cargo nor advances the supplier cursor.
    private (int Supplier, int Portions, long Price)? FreightQuote(int shop, long availableCash, int maxPortions = CartCapacity)
    {
        var supply = Town.Supply!;
        if (supply.AvailableAtMarket[shop] == 0 || supply.ReplacementOrders[shop] == 0) return null;
        int retail = GroceryPrice(shop), wholesale = retail / 2;
        long possible = Math.Min(maxPortions, Math.Min(supply.ReplacementOrders[shop], (availableCash - FreightFee) / wholesale));
        if (possible <= 0) return null;
        int margin = retail - wholesale;
        if (Town.District!.FoodTrades != null) margin -= FoodFee(shop, 1, true) + FoodFee(shop, 1, false);
        for (int j = 0; j < EmployerCount; j++)
        {
            int supplier = (supply.SupplierCursor[shop] + j) % EmployerCount;
            int qty = (int)Math.Min(possible, supply.FarmInventory[shop * EmployerCount + supplier]);
            if (qty * margin >= FreightFee) return (supplier, qty, qty * (long)wholesale);
        }
        return null;
    }

    private FreightReceipt FreightSlip(int i, FreightJob job, int completion) =>
        new(i + 1, job.Shop, job.Supplier, Town.District!.Freight.FarmTiles[job.Shop], shops[job.Shop],
            job.BookedAt, job.PickupDue, job.PickedUpAt, completion, job.Portions, job.WholesaleCents, FreightFee);

    private (string, int) FreightSchedule(string kind, int i)
    {
        if (Town.District is not {} d || !d.Freight.Jobs.TryGetValue(i, out var j) || (uint)j.Shop >= ShopCount)
            throw new InvalidDataException("A freight appointment needs its resident and market order.");
        return kind switch {
            "DistrictPickup" when j.PickedUpAt < 0 => ("collecting freight", PickupTile(j)),
            "DistrictDropoff" when d.Freight.Vehicles?.Carts[i + 1].DockedAt >= 0 => ("unloading freight", -1),
            "DistrictDropoff" when j.PickedUpAt >= 0 => ("delivering freight", shops[j.Shop]),
            _ => throw new InvalidDataException("The freight appointment does not match the cargo phase.")
        };
    }

    private void CheckFreightAppointment(string kind, int i)
    {
        bool booking = Town.District?.Freight.Jobs.ContainsKey(i) == true;
        if (booking != (kind is "DistrictPickup" or "DistrictDropoff"))
            throw new InvalidDataException("A freight shift and its sole resident appointment disagree.");
    }

    private bool RunDistrictFreight(ScheduledAction action)
    {
        if (action.Kind is not (ActionKind.DistrictPickup or ActionKind.DistrictDropoff)) return false;
        int i = action.Index;
        if (Town.District is not {} d || !d.Freight.Jobs.TryGetValue(i, out var j))
            throw new InvalidDataException("A freight appointment has no matching booking.");
        var f = d.Freight;
        if (action.Kind == ActionKind.DistrictPickup)
        {
            if (j.PickedUpAt >= 0 || tick != j.PickupDue)
                throw new InvalidOperationException("Cargo cannot be collected a second time or early.");
            EndTrip(i, PickupTile(j), j.Resale!=null ? "I reached the selling shop's stockroom." : "I arrived at the producer to load the retailer's consignment.");
            Emit(i, "freight_load", j.Resale is {} sale ? $"I loaded {j.Portions} portions from shop {sale.Lead.Ask.Seller} for shop {j.Shop}." :
                $"I loaded {j.Portions} portions from grower {j.Supplier} for shop {j.Shop}.");
            if(j.Resale!=null && Exchange!.FirstOrders[j.Shop].Booked==j.BookedAt)
                Exchange.FirstOrders[j.Shop]=Exchange.FirstOrders[j.Shop] with { Loaded=tick };
            f.Jobs[i] = j with { PickedUpAt = tick };
            BeginTrip(i, shops[j.Shop], ActionKind.DistrictDropoff, "I am carrying the purchased food to the receiving shop.");
            f.Jobs[i] = f.Jobs[i] with { DropoffDue = Town.NextDue[i] };
            return true;
        }
        var cart = f.Vehicles?.Carts[i + 1];
        bool docked = cart is { DockedAt: >= 0 };
        if (j.PickedUpAt < 0 || tick != j.DropoffDue || residents[i].Place != (docked ? shops[j.Shop] : PickupTile(j))
            || Town.HeldWage[i] != FreightFee || Town.TemporaryShop[i] != j.Shop)
            throw new InvalidOperationException("Delivery cannot settle without a funded worker and their loaded cargo.");
        if (!docked) EndTrip(i, shops[j.Shop], "I reached the grocery receiving bay with the market's consignment.");
        if (cart != null && !docked)
        {
            DockFreightCart(i, cart, j);
            return true;
        }
        if (cart != null)
        {
            UndockFreightCart(i, cart, j.Shop);
            if (cart.Loss != null)
            {
                Town.ShopReservedPayroll[j.Shop] -= FreightFee;
                Town.HeldWage[i] = 0;
                Town.TemporaryShop[i] = -1;
                f.Jobs.Remove(i);
                Emit(i, "freight_failed", $"I could not unload the missing cart. Shop {j.Shop} did not pay me its delivery fee.");
                MarkOrderCartLost(i, j);
                RecordMissedUnload(cart, j);
                Town.District?.LocalTrade?.Bookings.Remove(i);
                StartShopping(i);
                return true;
            }
        }
        if (Exchange!=null) ObserveExchangeArrival(j);
        if (j.Resale==null) TraceFreightArrival(j.Shop, i);
        Town.Backroom[j.Shop] += j.Portions;
        if(j.Resale==null)
        {
            Town.Supply!.Delivered += j.Portions;
            Town.Supply.FirstDelivery ??= new WholesaleDelivery(j.BookedAt, j.Shop, j.Supplier, j.Portions, j.WholesaleCents,
                j.BuyerBefore, j.BuyerBefore - j.WholesaleCents, j.SupplierBefore, j.SupplierBefore + j.WholesaleCents);
        }
        else { Exchange!.PortionsDelivered+=j.Portions; Exchange.Deliveries++; }
        f.OutstandingPortions -= j.Portions;
        Emit(i, "freight_delivery", $"I delivered {j.Portions} portions to shop {j.Shop}'s backroom; a stocking shift can now move them to the shelf.");
        // PayShift is the normal city's debit, credit, wage receipt and attendance entry.
        var fee = jobs[i] with { DurationMinutes = 60, WagePerHour = FreightFee };
        long wallet = residents[i].Cash;
        long carrierReceipt = PayShift(i, fee, j.Shop);
        if(j.Resale==null) ReceiveOrderLot(i, j, carrierReceipt);
        else if(Exchange!.FirstOrders[j.Shop].Booked==j.BookedAt)
            Exchange.FirstOrders[j.Shop]=Exchange.FirstOrders[j.Shop] with { Unloaded=tick,WageReceipt=carrierReceipt };
        long wageReceipt = residents[i].LastEventId;
        CivicAfterWage(i, FreightFee);
        Town.ShopReservedPayroll[j.Shop] -= FreightFee;
        Town.ShopWages += FreightFee;
        Town.HeldWage[i] = 0;
        Town.TemporaryShop[i] = -1;
        f.Jobs.Remove(i);
        f.Deliveries++;
        f.WagesPaid += FreightFee;
        if (RefreshShelfOffer(j.Shop)) Grocers![j.Shop].DeliveryPostings++;
        SettleLocalJob(i, j.Shop, j.Portions, FreightFee, wallet, wageReceipt);
        if(j.Resale==null) f.FirstDelivery ??= FreightSlip(i, j, tick);
        StartShopping(i);
        return true;
    }

    private void VerifyDistrictFreight()
    {
        if (Town.District is not {} d) return;
        var f = d.Freight;
        var supply = Town.Supply!;
        if (f == null || f.FarmTiles == null || !f.FarmTiles.SequenceEqual(DistrictFarmTiles()) || f.Jobs == null
            || f.OutstandingPortions < 0 || f.PurchasedPortions < 0 || f.Deliveries < 0
            || f.Deliveries > f.PurchasedPortions || f.Deliveries > long.MaxValue / FreightFee
            || f.WagesPaid != f.Deliveries * FreightFee || f.WholesalePaid != supply.Revenue+(Exchange?.WholesalePaid??0)
            || f.PurchasedPortions != supply.Delivered + f.OutstandingPortions+(Exchange?.PortionsDelivered??0)
            || (f.PurchasedPortions != (Exchange?.PortionsBought??0)) != (f.FirstBooking != null)
            || (f.Deliveries != (Exchange?.Deliveries??0)) != (f.FirstDelivery != null))
            throw new InvalidDataException("District freight parcels, purchases, cargo or fees disagree.");
        if (f.FirstBooking != null) CheckFreightReceipt(f.FirstBooking, false);
        if (f.FirstDelivery != null)
        {
            CheckFreightReceipt(f.FirstDelivery, true);
            var first = supply.FirstDelivery;
            var delivery = f.FirstDelivery;
            if (first == null || first.Tick != delivery.BookedAt || first.Shop != delivery.Shop
                || first.Employer != delivery.Supplier || first.Portions != delivery.Portions || first.Cents != delivery.WholesaleCents
                || first.BuyerBefore < first.Cents + FreightFee || first.BuyerAfter != first.BuyerBefore - first.Cents
                || first.SupplierBefore < 0 || first.SupplierAfter != first.SupplierBefore + first.Cents)
                throw new InvalidDataException("The delivery receipt must reconcile to the buyer and supplier.");
        }
        else if (supply.FirstDelivery != null)
            throw new InvalidDataException("The wholesale delivery receipt requires a completed dropoff.");
        for (int i = 0; i < residents.Length; i++)
            if (HouseholdRole(i) == 3 && residents[i].Work != f.FarmTiles[jobs[i].Shop])
                throw new InvalidDataException("A grower's workplace must match the physical farm supplying the market.");
        long outstanding = VerifyFreightVehicles();
        foreach (var (i, j) in f.Jobs)
        {
            if (j == null || (uint)i >= residents.Length || HouseholdRole(i) != 6 || (uint)j.Shop >= ShopCount
                || !ValidFreightTerms(i,j)
                || j.BuyerBefore < j.WholesaleCents + FreightFee || j.SupplierBefore < 0
                || j.BookedAt < 0 || j.BookedAt > tick || j.PickupDue <= j.BookedAt
                || Town.HeldWage[i] != FreightFee || Town.TemporaryShop[i] != j.Shop || Town.AssignedUnits[i] != 0
                || Town.Civic?.Orders[i] != null)
                throw new InvalidDataException("A freight worker must own one funded eligible purchase.");
            bool collected = j.PickedUpAt != -1;
            int due = collected ? j.DropoffDue : j.PickupDue;
            var (activity,destination) = FreightSchedule(collected ? "DistrictDropoff" : "DistrictPickup", i);
            if (collected && (j.PickedUpAt != j.PickupDue || j.PickedUpAt > tick || j.DropoffDue <= j.PickedUpAt
                              || residents[i].Place != (f.Vehicles?.Carts[i + 1].DockedAt >= 0 ? shops[j.Shop] : PickupTile(j)))
                || !collected && (j.DropoffDue != -1 || residents[i].Place != residents[i].Home)
                || Town.NextDue[i] != due || due < tick || Town.Activity[i] != activity || Town.Destination[i] != destination)
                throw new InvalidDataException("Cargo position and worker appointment disagree.");
            outstanding += j.Portions;
        }
        VerifyExchange();
        if (outstanding != f.OutstandingPortions)
            throw new InvalidDataException("Booked freight is not in the custody of its listed workers.");
    }

    private void CheckFreightReceipt(FreightReceipt receipt, bool completed)
    {
        if (receipt.WorkerId < 1 || receipt.WorkerId > residents.Length || HouseholdRole(receipt.WorkerId - 1) != 6
            || (uint)receipt.Shop >= ShopCount || (uint)receipt.Supplier >= EmployerCount
            || receipt.FarmTile != Town.District!.Freight.FarmTiles[receipt.Shop] || receipt.ShopTile != shops[receipt.Shop]
            || receipt.Portions is < 1 or > CartCapacity || receipt.WholesaleCents != receipt.Portions * (GroceryPrice(receipt.Shop) / 2L)
            || receipt.WageCents != FreightFee || receipt.BookedAt < 0 || receipt.BookedAt > tick
            || receipt.PickupDue <= receipt.BookedAt
            || (completed ? receipt.PickedUpAt != receipt.PickupDue || receipt.DeliveredAt <= receipt.PickedUpAt || receipt.DeliveredAt > tick
                          : receipt.PickedUpAt != -1 || receipt.DeliveredAt != -1))
            throw new InvalidDataException("The district freight receipt has an invalid worker, sale or travel timeline.");
    }

    public object? DistrictFreightReport()
    {
        if (Town.District is not {} d) return null;
        var f = d.Freight;
        return new {
            purchasedPortions = f.PurchasedPortions, deliveredPortions = Town.Supply!.Delivered+(Exchange?.PortionsDelivered??0),
            awaitingPickupPortions = f.Jobs.Values.Where(j => j.PickedUpAt < 0).Sum(j => (long)j.Portions),
            inTransitPortions = f.Jobs.Where(pair => pair.Value.PickedUpAt >= 0 && f.Vehicles?.Carts[pair.Key + 1].Loss == null)
                .Sum(pair => (long)pair.Value.Portions), heldAwayPortions = f.Vehicles?.MissingPortions ?? 0, vehicles = FreightFleetReport(),
            wholesalePaidCents = f.WholesalePaid, wagesPaidCents = f.WagesPaid, deliveries = f.Deliveries,
            activeJobs = f.Jobs.Count, firstBooking = f.FirstBooking, firstDelivery = f.FirstDelivery, shopExchange = f.Exchange,
            producerInventory = Town.Supply.AvailableAtMarket.Sum(), replacementOrders = Town.Supply.ReplacementOrders.Sum()
        };
    }
}
