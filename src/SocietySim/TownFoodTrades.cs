namespace Brickward.CombinedLoad;

public sealed record FoodTrade(int Shop, int Firm, int Portions, int Fee, bool Harvest, int BookedAt);
public sealed record FoodTradeWitness(int WorkerId, int Shop, int Firm, int WorkTile, int Portions,
    int WageCents, int CompletedAt, long WageReceipt);
public sealed record WorkerGroceryReceipt(int WorkerId, int Shop, int Portions, long PriceCents,
    int HungerBefore, int HungerAfter, int Tick, long Receipt);

public sealed class FoodTradeState
{
    public int EnabledAt { get; set; }
    public SortedDictionary<int,FoodTrade> Jobs { get; set; } = [];
    public SortedDictionary<int,FoodTradeWitness> RecentWorkers { get; set; } = [];
    public int[] BookedWater { get; set; } = [];
    public int[] FarmOrders { get; set; } = [];
    public long[] HarvestedByShop { get; set; } = [];
    public long[] StockedByShop { get; set; } = [];
    public long Advanced { get; set; }
    public long FarmWages { get; set; }
    public long ShelfWages { get; set; }
    public long Harvested { get; set; }
    public long Stocked { get; set; }
    public FoodTradeWitness? Grower { get; set; }
    public FoodTradeWitness? Clerk { get; set; }
    public WorkerGroceryReceipt? GrowerMeal { get; set; }
    public WorkerGroceryReceipt? ClerkMeal { get; set; }
}

public sealed partial class CitySimulation
{
    public void EnableFoodTrades()
    {
        var d = Town.District ?? throw new InvalidOperationException("Market contracts need a unified town.");
        if (d.FoodTrades != null) return;
        if (hasPartialAdvance || tick % DayMinutes != 0 || Town.HeldWage.Where((v,i)=>v != 0 && HouseholdRole(i) == 3).Any())
            throw new InvalidOperationException("Open the market at midnight after all old farm shifts have cleared.");
        d.FoodTrades = new FoodTradeState {
            EnabledAt = tick, BookedWater = new int[DistrictCount], FarmOrders = new int[ShopCount],
            HarvestedByShop = new long[ShopCount], StockedByShop = new long[ShopCount]
        };
    }

    private static int FoodFee(int shop, int units, bool harvest) =>
        units * (GroceryPrice(shop) / (harvest ? 5 : 10));

    private static int FoodWorkMinutes(FoodTrade job) => job.Portions * (job.Harvest ? 2 : 1);

    private bool BeginFoodTrade(int i)
    {
        if (Town.District?.FoodTrades is not {} market || HouseholdRole(i) is not (0 or 3 or 4) ||
            Town.HeldWage[i] != 0) return false;
        if (tick % DayMinutes < CareStart)
        {
            Enqueue(ActionKind.LeaveHome, i, tick / DayMinutes * DayMinutes + CareStart + 1);
            return true;
        }
        var district = Town.District;
        int shop = jobs[i].Shop, firm = jobs[i].Employer, ward = DistrictOfTile(residents[i].Work);
        bool harvest = HouseholdRole(i) == 3;
        var supply = Town.Supply!;
        long demand = harvest ? supply.ReplacementOrders[shop] - supply.AvailableAtMarket[shop] - market.FarmOrders[shop]
            : UnfilledDemand(shop);
        int capacity = harvest ? Math.Min(FullGardenShift, district.Wards[ward].FarmRemaining - market.BookedWater[ward]) : 24;
        long cash = shopCash[shop] - Town.ShopReservedPayroll[shop];
        int units = (int)Math.Max(0, Math.Min(Math.Min(capacity, demand), cash / FoodFee(shop, 1, harvest)));
        int fee = FoodFee(shop, units, harvest);
        if (units == 0)
        {
            Emit(i,"no_market_order","My market had no funded work with available materials today.");
            SpendFreeMorning(i);
            return true;
        }
        // The shop advances a labor-only fee to the employee's employer. The firm
        // holds every cent for this shift. Crop ownership and wholesale sale are separate.
        shopCash[shop] -= fee;
        employerCash[firm] += fee;
        Town.HeldWage[i] = fee;
        Town.ReservedPayroll[firm] += fee;
        market.Advanced += fee;
        if (harvest)
        {
            market.BookedWater[ward] += units;
            market.FarmOrders[shop] += units;
        }
        else
        {
            Town.AssignedUnits[i] = units;
            Town.Reserved[shop] += units;
        }
        market.Jobs.Add(i, new FoodTrade(shop, firm, units, fee, harvest, tick));
        Emit(i, "food_contract", $"Shop {shop} funded {fee} cents of work on {units} food portions.");
        BeginTrip(i,residents[i].Work,ActionKind.ArriveWork,"I am travelling to fill the market's food order.");
        return true;
    }

    private void FinishFoodTrade(int i, FoodTrade job)
    {
        var m = Town.District!.FoodTrades!;
        var wage = Town.Memories[i][^1];
        if (wage.Kind != "wage" || wage.Tick != tick || residents[i].Place != residents[i].Work)
            throw new InvalidOperationException("A market contract must settle on site after its wage is paid.");
        if (job.Harvest)
        {
            m.Harvested += job.Portions;
            m.HarvestedByShop[job.Shop] += job.Portions;
            m.BookedWater[DistrictOfTile(residents[i].Work)] -= job.Portions;
            m.FarmOrders[job.Shop] -= job.Portions;
            m.FarmWages += job.Fee;
        }
        else
        {
            m.Stocked += job.Portions;
            m.StockedByShop[job.Shop] += job.Portions;
            m.ShelfWages += job.Fee;
        }
        if ((job.Harvest ? m.GrowerMeal : m.ClerkMeal) == null && job.Fee >= GroceryPrice(Town.GroceryShop[i]))
            m.RecentWorkers[i] = new FoodTradeWitness(i+1,job.Shop,job.Firm,residents[i].Work,job.Portions,job.Fee,tick,wage.Id);
        m.Jobs.Remove(i);
    }

    private void WitnessFoodPurchase(int i,int shop,long portions,int hungerBefore)
    {
        if (Town.District?.FoodTrades is not {} m || !m.RecentWorkers.Remove(i,out var witness) || portions <= 0) return;
        bool farmer = HouseholdRole(i) == 3;
        if (witness.CompletedAt / DayMinutes != tick / DayMinutes ||
            (farmer ? m.GrowerMeal : m.ClerkMeal) != null || witness.WageCents < portions * GroceryPrice(shop)) return;
        var p = residents[i];
        var r = new WorkerGroceryReceipt(i+1,shop,(int)portions,portions * GroceryPrice(shop),hungerBefore,p.Hunger,tick,p.LastEventId);
        if (farmer) { m.GrowerMeal = r; m.Grower = witness; }
        else { m.ClerkMeal = r; m.Clerk = witness; }
    }

    private object? FoodTradesReport() => Town.District?.FoodTrades is not {} m ? null :
        new { m.EnabledAt, m.Advanced, m.FarmWages,m.ShelfWages, m.Harvested,m.Stocked, active = m.Jobs.Count,
            protectedLaborCents = m.Jobs.Values.Sum(v => (long)v.Fee), m.Grower,m.Clerk,m.GrowerMeal,m.ClerkMeal };

    private void VerifyFoodTrades()
    {
        if (Town.District?.FoodTrades is not {} m) return;
        if (m.EnabledAt < 0 || m.EnabledAt > tick || m.EnabledAt % DayMinutes != 0 || m.BookedWater.Length != DistrictCount ||
            m.FarmOrders.Length != ShopCount || m.HarvestedByShop.Length != ShopCount || m.StockedByShop.Length != ShopCount ||
            m.Advanced < 0 || m.FarmWages < 0 || m.ShelfWages < 0 ||
            m.Harvested < 0 || m.Harvested > Town.ProducedUnits || m.Stocked < 0 || m.Stocked > Town.RestockUnits)
            throw new InvalidDataException("Invalid market accounts or capacity.");
        var water = new int[DistrictCount];
        var farmOrders = new int[ShopCount];
        long pendingFees = 0;
        foreach (var (i,j) in m.Jobs)
        {
            if ((uint)i >= residents.Length || j.Firm != jobs[i].Employer || j.Shop != jobs[i].Shop ||
                j.BookedAt < m.EnabledAt || j.BookedAt > tick || j.Portions < 1 ||
                j.Portions > (j.Harvest ? FullGardenShift : 24) || j.Harvest != (HouseholdRole(i) == 3) ||
                HouseholdRole(i) is not (0 or 3 or 4) || j.Fee != FoodFee(j.Shop,j.Portions,j.Harvest) ||
                Town.Activity[i] is not ("going to work" or "working") || Town.HeldWage[i] != j.Fee ||
                Town.AssignedUnits[i] != (j.Harvest ? 0 : j.Portions) || Town.TemporaryShop[i] != -1)
                throw new InvalidDataException("Invalid worker or district food contract.");
            if (j.Harvest)
            {
                water[DistrictOfTile(residents[i].Work)] += j.Portions;
                farmOrders[j.Shop] += j.Portions;
            }
            pendingFees += j.Fee;
        }
        if (!water.SequenceEqual(m.BookedWater) || !farmOrders.SequenceEqual(m.FarmOrders) ||
            water.Where((v,ward) => v > Town.District.Wards[ward].FarmRemaining).Any() ||
            m.HarvestedByShop.Any(q => q < 0) || m.StockedByShop.Any(q => q < 0) ||
            m.HarvestedByShop.Sum() != m.Harvested || m.StockedByShop.Sum() != m.Stocked ||
            m.HarvestedByShop.Select((q,s)=>q * FoodFee(s,1,true)).Sum() != m.FarmWages ||
            m.StockedByShop.Select((q,s)=>q * FoodFee(s,1,false)).Sum() != m.ShelfWages ||
            m.Advanced != m.FarmWages + m.ShelfWages + pendingFees)
            throw new InvalidDataException("Market cash, grower orders or reserved water do not reconcile.");
        foreach (var (i,worker) in m.RecentWorkers)
        {
            if ((uint)i >= residents.Length || worker.WorkerId != i+1)
                throw new InvalidDataException("A recent food contract has the wrong owner.");
            CheckFoodWorker(worker,m.EnabledAt,HouseholdRole(i)==3);
        }
        CheckEarnedMeal(m.Grower, m.GrowerMeal, m.EnabledAt, true);
        CheckEarnedMeal(m.Clerk, m.ClerkMeal, m.EnabledAt, false);
    }

    private void CheckFoodWorker(FoodTradeWitness worker,int enabled,bool farm)
    {
        int i = worker.WorkerId - 1;
        if ((uint)i >= residents.Length || (farm ? HouseholdRole(i) != 3 : HouseholdRole(i) is not (0 or 4)) ||
            worker.Shop != jobs[i].Shop || worker.Firm != jobs[i].Employer || worker.WorkTile != residents[i].Work ||
            worker.Portions < 1 || worker.Portions > (farm ? FullGardenShift : 24) ||
            worker.WageCents != FoodFee(worker.Shop,worker.Portions,farm) || worker.CompletedAt <= enabled ||
            worker.CompletedAt > tick || worker.WageReceipt <= 0 || worker.WageReceipt > residents[i].LastEventId)
            throw new InvalidDataException("The market wage has no matching order or physical workplace.");
    }

    private void CheckEarnedMeal(FoodTradeWitness? worker, WorkerGroceryReceipt? meal, int enabled, bool farm)
    {
        if ((worker == null) != (meal == null)) throw new InvalidDataException("An earned meal needs its wage and purchase.");
        if (worker == null || meal == null) return;
        CheckFoodWorker(worker,enabled,farm);
        if (meal.WorkerId != worker.WorkerId || (uint)meal.Shop >= ShopCount || meal.Portions <= 0 ||
            meal.PriceCents != (long)meal.Portions * GroceryPrice(meal.Shop) || meal.PriceCents > worker.WageCents ||
            meal.Tick < worker.CompletedAt || meal.Tick > tick || meal.Tick / DayMinutes != worker.CompletedAt / DayMinutes ||
            meal.Receipt <= worker.WageReceipt || meal.Receipt > residents[meal.WorkerId-1].LastEventId ||
            meal.HungerBefore is < 0 or > 100 || meal.HungerAfter < 0 || meal.HungerAfter > meal.HungerBefore)
            throw new InvalidDataException("A market worker's pay cannot support their recorded purchase.");
    }
}
