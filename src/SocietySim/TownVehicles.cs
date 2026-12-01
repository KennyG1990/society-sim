namespace Brickward.CombinedLoad;

// Cities give founding carriers their own handcart. Both the cart and its holder have stable IDs.
// A retailer still owns its purchased food when somebody else has physical possession of the cart.
public sealed class FreightCart
{
    public int OwnerId { get; set; }
    public int HolderId { get; set; }
    public int DockedAt { get; set; } = -1;
    public CartLoss? Loss { get; set; }
}

public sealed record CartEncounter(int Tick, int ShopperId, int CartId, int Tile, int Shop);
public sealed record CartFailure(int Tick, long OrdersBefore, long OrdersAfter, long ShopBackroom, long ReleasedFee, CityEvent Worker);
public sealed record CartLoss(CartEncounter Encounter, FreightJob Load, int DockedAt,
    CityEvent Taking, FoodTrail? TracedPortion, CartFailure? Failure = null);
public sealed record CartIntent(int CartId, bool Take);
public sealed class FreightFleet
{
    public SortedDictionary<int, FreightCart> Carts { get; set; } = [];
    public SortedDictionary<int, CartIntent> Intentions { get; set; } = [];
    public int EnabledAt { get; set; }
    public long MissingPortions { get; set; }
    public long ReorderedPortions { get; set; }
    public long Encounters { get; set; }
    public CartEncounter? FirstEncounter { get; set; }
    public int FirstMissingCart { get; set; }
}

public sealed partial class CitySimulation
{
    private const int CartUnloadingMinutes = 30;
    private FreightFleet? Fleet => Town?.District?.Freight.Vehicles;
    // Only an overdue, failed unload prompts the retailer to order again.
    private long MissingVehiclePortions => Fleet?.ReorderedPortions ?? 0;

    // Derived indexes contain IDs only. Rebuilding these after restore leaves the authoritative save identical.
    private SortedSet<int>[]? dockIndex;
    private Dictionary<int, int>? otherCartHolders;

    public void EnableFreightVehicles()
    {
        if (hasPartialAdvance || Town.District?.Housing?.Infill?.MixedSites != true)
            throw new InvalidOperationException("Freight property requires a settled mixed town.");
        var freight = Town.District.Freight;
        if (freight.Vehicles != null) return;
        var fleet = new FreightFleet { EnabledAt = tick };
        for (int i = 0; i < residents.Length; i++)
            if (HouseholdRole(i) == 6) fleet.Carts.Add(i + 1, new() { OwnerId = i + 1, HolderId = i + 1 });
        freight.Vehicles = fleet;
    }

    private void BuildCartIndexes()
    {
        if (dockIndex != null) return;
        dockIndex = Enumerable.Range(0, ShopCount).Select(_ => new SortedSet<int>()).ToArray();
        otherCartHolders = [];
        foreach (var cart in Fleet!.Carts.Values)
        {
            if (cart.HolderId != cart.OwnerId) otherCartHolders.Add(cart.HolderId, cart.OwnerId);
            if (cart.DockedAt >= 0 && cart.Loss == null)
                dockIndex[Town.District!.Freight.Jobs[cart.OwnerId - 1].Shop].Add(cart.OwnerId);
        }
    }

    private void DockFreightCart(int i, FreightCart cart, FreightJob order)
    {
        BuildCartIndexes();
        cart.DockedAt = tick;
        dockIndex![order.Shop].Add(cart.OwnerId);
        int due = checked(tick + CartUnloadingMinutes);
        Town.District!.Freight.Jobs[i] = order with { DropoffDue = due };
        Enqueue(ActionKind.DistrictDropoff, i, due);
    }

    private void UndockFreightCart(int i, FreightCart cart, int shop)
    {
        BuildCartIndexes();
        dockIndex![shop].Remove(i + 1);
        cart.DockedAt = -1;
    }

    // Player and autonomous choices use the same opportunity. Input submitted in advance cannot move any item.
    public void FreightVehicleIntent(int residentId, int vehicleId, bool take)
    {
        int i = ResidentIndex(residentId);
        var fleet = Fleet;
        if (hasPartialAdvance || fleet == null || InCustody(i) || !fleet.Carts.TryGetValue(vehicleId, out var cart) ||
            cart.Loss != null || HouseholdRole(i) == 6)
            throw new InvalidOperationException("Choose an available freight cart and a resident without their own cart.");
        BuildCartIndexes();
        if (otherCartHolders!.ContainsKey(residentId) || !fleet.Intentions.TryAdd(residentId, new(vehicleId, take)))
            throw new InvalidOperationException("This resident already has a cart or a pending cart decision.");
    }

    private void VisitFreightVehicles(int i, int shop)
    {
        if (Fleet is not {} fleet) return;
        int id = i + 1;
        fleet.Intentions.Remove(id, out var intent);
        if (HouseholdRole(i) == 6 || Town.HeldWage[i] != 0 || InCustody(i) || residents[i].Place != shops[shop]) return;
        BuildCartIndexes();
        if (otherCartHolders!.ContainsKey(id) || dockIndex![shop].Count == 0) return;
        int cartId = intent?.CartId ?? dockIndex[shop].Min;
        if (!dockIndex[shop].Contains(cartId)) return;
        var cart = fleet.Carts[cartId];
        int driver = cart.OwnerId - 1;
        var order = Town.District!.Freight.Jobs[driver];
        if (cart.HolderId != cart.OwnerId || cart.Loss != null || cart.DockedAt < 0 || order.Shop != shop ||
            order.PickedUpAt < 0 || residents[driver].Place != residents[i].Place || Town.Activity[driver] != "unloading freight")
            throw new InvalidOperationException("Cart index disagrees with the driver, cargo and receiving bay.");
        var meeting = new CartEncounter(tick, id, cartId, residents[i].Place, shop);
        fleet.FirstEncounter ??= meeting;
        fleet.Encounters++;
        bool inclined = DailyDraw(i, 0, 891) < 14 && DailyDraw(i, tick / DayMinutes, 893) < 28;
        if (!(intent?.Take ?? inclined)) return;
        Emit(i, "vehicle_taken", $"I took resident {cartId}'s loaded handcart at shop {shop}.");
        var receipt = Town.Memories[i][^1];
        FoodTrail? tracer = null;
        if (Town.District.FoodTrails?[shop] is { Stage: "cart" } trail && trail.Carrier == cartId)
        {
            tracer = trail;
            Town.District.FoodTrails[shop] = null;
        }
        cart.Loss = new(meeting, order, cart.DockedAt, receipt, tracer);
        cart.HolderId = id;
        fleet.MissingPortions += order.Portions;
        if (fleet.FirstMissingCart == 0) fleet.FirstMissingCart = cartId;
        otherCartHolders.Add(id, cartId);
        dockIndex[shop].Remove(cartId);
        WitnessVehicleLoss(i, shop, cartId, receipt.Id);
    }

    private void RecordMissedUnload(FreightCart cart, FreightJob job)
    {
        long before = Town.Supply!.ReplacementOrders[job.Shop];
        OrderReplacement(job.Shop, job.Portions);
        Fleet!.ReorderedPortions += job.Portions;
        cart.Loss = cart.Loss! with { Failure = new(tick, before, Town.Supply.ReplacementOrders[job.Shop],
            Town.Backroom[job.Shop], FreightFee, Town.Memories[cart.OwnerId-1][^1]) };
    }

    private IEnumerable<CityEvent> VehicleMemories(int residentId)
    {
        if (Fleet is not {} fleet) yield break;
        BuildCartIndexes();
        if (otherCartHolders!.TryGetValue(residentId, out int owner)) yield return fleet.Carts[owner].Loss!.Taking;
        if (fleet.Carts.GetValueOrDefault(residentId)?.Loss?.Failure is {} missed) yield return missed.Worker;
    }

    public object FreightVehicle(int vehicleId)
    {
        if (Fleet == null || !Fleet.Carts.TryGetValue(vehicleId, out var cart))
            throw new ArgumentException("Unknown cart in this town.");
        int holder = cart.HolderId - 1;
        var liveOrder = Town.District!.Freight.Jobs.GetValueOrDefault(cart.OwnerId - 1);
        var order = cart.Loss?.Load ?? liveOrder;
        string status = cart.Loss != null ? "interrupted" : cart.DockedAt >= 0 ? "unloading" :
            order == null ? "available" : order.PickedUpAt < 0 ? "awaiting pickup" : "in transit";
        return new { vehicleId, cart.OwnerId, cart.HolderId, tile = residents[holder].Place,
            destination = Town.Destination[holder], nextAppointment = Town.NextDue[holder], status, cart.DockedAt,
            driverId = order == null ? (int?)null : cart.OwnerId, buyerShop = order?.Shop,
            supplierFirm = order?.Resale==null ? order?.Supplier : null, sellerShop = order?.Resale?.Lead.Ask.Seller,
            ordered = order?.Portions ?? 0, cargo = order is { PickedUpAt: >= 0 } ? order.Portions : 0,
            bookedAt = order?.BookedAt, pickedUpAt = order?.PickedUpAt, feeHeld = liveOrder != null ? Town.HeldWage[cart.OwnerId - 1] : 0,
            cart.Loss };
    }

    private object? FreightFleetReport() => Fleet is not {} fleet ? null : new {
        fleet.EnabledAt, count = fleet.Carts.Count, fleet.Encounters, fleet.FirstEncounter, fleet.MissingPortions, fleet.ReorderedPortions,
        interruptions = fleet.Carts.Values.Count(c => c.Loss != null), firstInterrupted = fleet.FirstMissingCart == 0 ?
            null : FreightVehicle(fleet.FirstMissingCart) };

    // Return missing stocks whose original wage appointment has already ended. Other open loads are counted in Jobs.
    private long VerifyFreightVehicles()
    {
        if ((Law == null) != (Fleet == null)) throw new InvalidDataException("Missing institution or freight property state.");
        if (Fleet is not {} fleet) return 0;
        bool Person(int id) => id > 0 && id <= residents.Length;
        var freight = Town.District!.Freight;
        long missing = 0, settled = 0;
        var holders = new HashSet<int>();
        if (fleet.EnabledAt < 0 || fleet.EnabledAt > tick || fleet.Encounters < 0 ||
            (fleet.FirstEncounter == null) != (fleet.Encounters == 0) ||
            fleet.FirstEncounter is {} first && (!Person(first.ShopperId) || HouseholdRole(first.ShopperId - 1) == 6 ||
                !fleet.Carts.ContainsKey(first.CartId) || first.Tick < fleet.EnabledAt || first.Tick > tick ||
                (uint)first.Shop >= ShopCount || first.Tile != shops[first.Shop]) ||
            fleet.Carts.Count != Enumerable.Range(0, residents.Length).Count(i => HouseholdRole(i) == 6))
            throw new InvalidDataException("Invalid handcart registry.");
        foreach (var (id, cart) in fleet.Carts)
        {
            if (!Person(id) || HouseholdRole(id - 1) != 6 || cart.OwnerId != id || !Person(cart.HolderId) ||
                !holders.Add(cart.HolderId) || cart.DockedAt < -1 || cart.DockedAt > tick)
                throw new InvalidDataException("Invalid registered handcart ownership or possession.");
            var job = freight.Jobs.GetValueOrDefault(id - 1);
            if (cart.DockedAt >= 0 && (job == null || job.PickedUpAt < 0 || job.PickedUpAt >= cart.DockedAt ||
                job.DropoffDue != cart.DockedAt + CartUnloadingMinutes || residents[id-1].Place != shops[job.Shop]))
                throw new InvalidDataException("Invalid cart unloading commitment.");
            if (cart.Loss is not {} loss)
            {
                if (cart.HolderId != id) throw new InvalidDataException("Unrecorded change in cart possession.");
                continue;
            }
            var e = loss.Encounter;
            var order = loss.Load;
            if (cart.HolderId == id || HouseholdRole(cart.HolderId - 1) == 6 || e.CartId != id ||
                e.ShopperId != cart.HolderId || (uint)e.Shop >= ShopCount || order.Shop != e.Shop || e.Tile != shops[e.Shop] ||
                order.BookedAt < 0 || order.PickupDue <= order.BookedAt || order.PickedUpAt != order.PickupDue ||
                !ValidFreightTerms(id-1,order) ||
                order.PickedUpAt >= loss.DockedAt || e.Tick < loss.DockedAt || e.Tick > order.DropoffDue || e.Tick > tick ||
                order.DropoffDue != loss.DockedAt + CartUnloadingMinutes || e.Tick < fleet.EnabledAt ||
                !ValidTrailEvent(loss.Taking, cart.HolderId, "vehicle_taken", e.Tick) ||
                (job == null) != (loss.Failure != null) ||
                loss.Failure is {} fail && (fail.Tick != order.DropoffDue || fail.Tick > tick || fail.OrdersBefore < 0 ||
                    fail.OrdersAfter - fail.OrdersBefore != order.Portions || fail.ShopBackroom < 0 || fail.ReleasedFee != FreightFee ||
                    !ValidTrailEvent(fail.Worker, id, "freight_failed", fail.Tick)) ||
                job != null && (job != order || cart.DockedAt != loss.DockedAt) ||
                loss.TracedPortion is {} trail && (trail.Carrier != id || trail.Shop != e.Shop || trail.Stage != "cart" ||
                    trail.Supplier != order.Supplier || trail.Booked != order.BookedAt || trail.Ahead < 0 || trail.Ahead >= order.Portions))
                throw new InvalidDataException("Invalid interrupted cart, custody, cargo or freight receipt.");
            missing += order.Portions;
            if (job == null) settled += order.Portions;
        }
        if (missing != fleet.MissingPortions || settled != fleet.ReorderedPortions || (missing == 0) != (fleet.FirstMissingCart == 0) ||
            fleet.FirstMissingCart != 0 && fleet.Carts.GetValueOrDefault(fleet.FirstMissingCart)?.Loss == null ||
            fleet.Intentions.Any(pair => !Person(pair.Key) || HouseholdRole(pair.Key - 1) == 6 ||
                !fleet.Carts.ContainsKey(pair.Value.CartId) || holders.Contains(pair.Key)))
            throw new InvalidDataException("Handcart losses or pending choices disagree.");
        return settled;
    }
}
