using System.Diagnostics;

namespace Brickward.CombinedLoad;

/// <summary>A deterministic, single-owner city workload with a mutable road graph and finite ledgers.</summary>
public sealed partial class CitySimulation
{
    private const int DayMinutes = 1440;
    private const int FirstRoadClosure = 720;
    private const int RoadReopening = 2 * DayMinutes + 600;
    private const int EmployerCount = 64;
    private const int ShopCount = 48;
    private const long InitialEmployerCash = 50_000_000;
    private const long InitialResidentCash = 15_000;

    private readonly ResidentState[] residents;
    private readonly Job[] jobs;
    private readonly int[] shops;
    private readonly long[] shopStock;
    private readonly long[] employerCash;
    private readonly long[] shopCash;
    private readonly long initialStock;
    private readonly long initialMoney;
    private readonly PriorityQueue<ScheduledAction, (int Tick, long Order)> calendar = new();
    private readonly List<CityEvent> pending = new();
    private readonly BenchMetrics metrics;
    private readonly Roads roads = new();
    private readonly Dictionary<(int From, int To), int> routeCache = new();
    private readonly bool cacheRoutes;
    private int tick;
    private bool hasPartialAdvance;
    private long scheduleOrder;
    private long eventId;
    private long measuredLeafTicks;
    private long commutesStarted;
    private long commutesCompleted;
    private long shiftsPaid;
    private long wagesCents;
    private long purchases;
    private long purchaseCents;
    private long stockUnitsSold;
    private long missedPurchases;
    private long routeSearches;
    private long routeCacheHits;
    private long roadClosures;

    public CitySimulation(int residentCount, int seed, long historyEvents, bool cacheRoutes, BenchMetrics metrics, long firstResidentEndowment = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firstResidentEndowment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(residentCount);
        ArgumentOutOfRangeException.ThrowIfNegative(historyEvents);
        this.metrics = metrics;
        this.cacheRoutes = cacheRoutes;
        eventId = historyEvents;
        residents = new ResidentState[residentCount];
        jobs = new Job[residentCount];
        shops = new int[ShopCount];
        shopStock = new long[ShopCount];
        employerCash = Enumerable.Repeat(InitialEmployerCash, EmployerCount).ToArray();
        shopCash = new long[ShopCount];

        // Keep neighborhoods on both sides of a canal. Only three bridges cross it.
        var random = new Random(seed);
        int[] workplaces = Enumerable.Range(0, EmployerCount)
            .Select(index => Locate(random, right: index % 2 == 0)).ToArray();
        for (int i = 0; i < ShopCount; i++)
        {
            shops[i] = Locate(random, right: i % 2 == 0);
            shopStock[i] = i % 11 == 0 ? 60 : 2_400 + random.Next(600);
        }

        initialStock = shopStock.Sum();
        initialMoney = checked(residentCount * InitialResidentCash + employerCash.Sum() + firstResidentEndowment);
        for (int i = 0; i < residentCount; i++)
        {
            int id = i + 1;
            bool homeRight = i % 2 == 0;
            bool workRight = i % 4 == 0 ? homeRight : !homeRight;
            int employer = 2 * random.Next(EmployerCount / 2) + (workRight ? 0 : 1);
            int home = Locate(random, homeRight);
            int work = workplaces[employer];
            int shop = 2 * random.Next(ShopCount / 2) + (homeRight ? 0 : 1);
            residents[i] = new ResidentState(id, home, work, home, InitialResidentCash + (i == 0 ? firstResidentEndowment : 0),
                38 + random.Next(35), 12 + random.Next(12), 0);
            jobs[i] = new Job(employer, shop, 1_590 + random.Next(1_100), 420 + random.Next(41), 390 + random.Next(95));
            Enqueue(ActionKind.LeaveHome, i, jobs[i].DepartureMinute);
        }

        Enqueue(ActionKind.CloseBridge, -1, FirstRoadClosure);
        Enqueue(ActionKind.ReopenBridge, -1, RoadReopening);
    }

    public void AdvanceTo(int targetTick)
    {
        while (!AdvanceEvents(targetTick, int.MaxValue, long.MaxValue, out _)) { }
    }

    // A host may yield between complete events. Calendar priority and insertion
    // order remain authoritative if several events are due at the same minute.
    internal bool AdvanceEvents(int targetTick, int maxEvents, long deadline, out int executed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(targetTick, tick);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEvents);
        long start = Stopwatch.GetTimestamp();
        executed = 0;
        bool complete = true;
        measuredLeafTicks = 0;
        while (calendar.TryPeek(out _, out var priority) && priority.Tick <= targetTick)
        {
            if (executed == maxEvents || executed > 0 && deadline != long.MaxValue && Stopwatch.GetTimestamp() >= deadline)
            {
                complete = false;
                break;
            }
            ScheduledAction action = calendar.Dequeue();
            if (priority.Tick > tick) BeforeClockMoves();
            tick = priority.Tick;
            Execute(action);
            executed++;
        }
        hasPartialAdvance = !complete;
        if (complete && targetTick > tick)
        {
            BeforeClockMoves();
            tick = targetTick;
        }
        long elapsed = Stopwatch.GetTimestamp() - start;
        metrics.Add("scheduler", Math.Max(0, elapsed - measuredLeafTicks) * 1000.0 / Stopwatch.Frequency, executed);
        return complete;
    }

    public CitySnapshot Snapshot()
    {
        return new CitySnapshot(tick, (ResidentState[])residents.Clone(), employerCash.Sum(), shopCash.Sum(),
            shopStock.Sum(), new CityCounters(commutesStarted, commutesCompleted, shiftsPaid, wagesCents,
                purchases, purchaseCents, stockUnitsSold, missedPurchases, routeSearches, routeCacheHits, roadClosures));
    }

    public IReadOnlyList<CityEvent> DrainEvents()
    {
        CityEvent[] events = pending.ToArray();
        pending.Clear();
        return events;
    }

    public void VerifyInvariants()
    {
        long residentMoney = residents.Sum(person => person.Cash);
        long additionalSupply = 0;
        long shopCashAdjustment = 0;
        bool requireOriginalWorkload = true;
        long civicCash = 0;
        TownAccounting(ref additionalSupply, ref shopCashAdjustment, ref civicCash, ref requireOriginalWorkload);
        if (residentMoney + employerCash.Sum() + shopCash.Sum() + civicCash != initialMoney ||
            shopCash.Sum() != purchaseCents + shopCashAdjustment || initialStock + additionalSupply - shopStock.Sum() != stockUnitsSold ||
            residents.Any(person => person.Cash < 0) || employerCash.Any(balance => balance < 0) ||
            shopStock.Any(stock => stock < 0) || commutesCompleted > commutesStarted)
        {
            throw new InvalidOperationException("Money, stock, or trip accounting did not reconcile.");
        }

        if (requireOriginalWorkload && tick >= DayMinutes && (shiftsPaid < residents.Length || purchases == 0 ||
            commutesCompleted < residents.Length * 2L || roadClosures != 1))
        {
            throw new InvalidOperationException("The combined fixture did not exercise work, travel, shopping, and the actual closure.");
        }
    }

    private void Execute(ScheduledAction action)
    {
        bool handled = false;
        ExecuteTown(action, ref handled);
        if (handled) return;
        if (action.Kind is ActionKind.CloseBridge or ActionKind.ReopenBridge)
        {
            UpdateBridge(action.Kind == ActionKind.CloseBridge);
            return;
        }

        int index = action.Index;
        ref ResidentState person = ref residents[index];
        Job job = jobs[index];
        switch (action.Kind)
        {
            case ActionKind.LeaveHome:
                BeginTrip(index, person.Work, ActionKind.ArriveWork, "Started the commute to work.");
                break;
            case ActionKind.ArriveWork:
                EndTrip(index, person.Work, "Finished the commute and reached work.");
                Enqueue(ActionKind.FinishShift, index, tick + job.DurationMinutes);
                break;
            case ActionKind.FinishShift:
                PayShift(index, job);
                BeginTrip(index, shops[job.Shop], ActionKind.ArriveShop, "Started the commute from work to the grocery shop.");
                break;
            case ActionKind.ArriveShop:
                EndTrip(index, shops[job.Shop], "Finished the commute to the grocery shop.");
                BuyGroceries(index, job.Shop);
                BeginTrip(index, person.Home, ActionKind.ArriveHome, "Started the commute home after shopping.");
                break;
            case ActionKind.ArriveHome:
                EndTrip(index, person.Home, "Finished the commute home.");
                person = person with { Fatigue = Math.Max(12, person.Fatigue - 36) };
                bool scheduled = false;
                AfterReturnHome(index, ref scheduled);
                if (scheduled) break;
                Enqueue(ActionKind.LeaveHome, index, checked((tick / DayMinutes + 1) * DayMinutes + job.DepartureMinute));
                break;
        }
    }

    private void BeginTrip(int index, int destination, ActionKind arrival, string reason)
    {
        long start = Stopwatch.GetTimestamp();
        int duration = RouteMinutes(residents[index].Place, destination);
        FinishPhase("routing", start);
        commutesStarted++;
        Emit(index, "commute", reason);
        Enqueue(arrival, index, checked(tick + duration));
    }

    private void EndTrip(int index, int destination, string reason)
    {
        ref ResidentState person = ref residents[index];
        IndexResidentMove(person.Id, person.Place, destination);
        person = person with { Place = destination, Fatigue = Math.Min(100, person.Fatigue + 4) };
        commutesCompleted++;
        Emit(index, "commute", reason);
    }

    private long PayShift(int index, Job job, int? payingShop = null, int? worksite = null, int hungerCost = 31, int fatigueCost = 24)
    {
        long start = Stopwatch.GetTimestamp();
        ref ResidentState person = ref residents[index];
        long wage = job.WagePerHour * job.DurationMinutes / 60L;
        long[] payer = payingShop.HasValue ? shopCash : employerCash;
        int account = payingShop ?? job.Employer;
        int workplace = worksite ?? (payingShop.HasValue ? shops[account] : person.Work);
        if (person.Place != workplace || payer[account] < wage)
            throw new InvalidOperationException("A completed shift lacks either its workplace or a funded employer.");

        payer[account] -= wage;
        person = person with
        {
            Cash = person.Cash + wage,
            Hunger = Math.Min(100, person.Hunger + hungerCost),
            Fatigue = Math.Min(100, person.Fatigue + fatigueCost)
        };
        RecordPaidWork(index, wage, "Completed the assigned shift and received wages.");
        long receipt = person.LastEventId;
        AfterPaidShift(index);
        FinishPhase("wages", start);
        return receipt;
    }

    private void RecordPaidWork(int index, long gross, string account)
    {
        shiftsPaid++;
        wagesCents += gross;
        Emit(index, "wage", account);
    }

    private const int GroceryMealRelief = 27;
    private static int GroceryPrice(int shop) => 180 + shop * 7 % 90;
    private static string CheckoutSummary(long portions, bool emptyShelf) => portions > 0
        ? "Made a grocery purchase with available cash and shop stock."
        : emptyShelf ? "The grocery shop had no stock for the purchase." : "There was insufficient cash for a grocery purchase.";

    private void BuyGroceries(int index, int shop)
    {
        long start = Stopwatch.GetTimestamp();
        ref ResidentState person = ref residents[index];
        if (person.Place != shops[shop])
            throw new InvalidOperationException("A purchase lacks a resident at the shop.");

        long price = GroceryPrice(shop);
        long requested = 1 + person.Hunger / 40;
        long units = Math.Min(requested, Math.Min(person.Cash / price, shopStock[shop]));
        if (units > 0)
        {
            long pricePaid = price * units;
            shopStock[shop] -= units;
            shopCash[shop] += pricePaid;
            person = person with { Cash = person.Cash - pricePaid, Hunger = Math.Max(0, person.Hunger - (int)units * GroceryMealRelief) };
            purchases++;
            purchaseCents += pricePaid;
            stockUnitsSold += units;
            Emit(index, "purchase", CheckoutSummary(units, shopStock[shop] == 0));
        }
        else
        {
            missedPurchases++;
            Emit(index, "purchase_missed", CheckoutSummary(0, shopStock[shop] == 0));
        }
        FinishPhase("purchases", start);
    }

    private void UpdateBridge(bool closed)
    {
        int from = Roads.CenterBridgeRow * Roads.Size + Roads.Size / 2 - 1;
        long start = Stopwatch.GetTimestamp();
        int previous = roads.Find(from, from + 1);
        roads.CenterBridgeClosed = closed;
        int updated = roads.Find(from, from + 1);
        routeCache.Clear();
        FinishPhase("routing", start);
        if (closed ? updated <= previous : updated >= previous)
            throw new InvalidOperationException("The actual graph closure did not change the central bridge's shortest path.");
        if (closed)
            roadClosures++;
    }

    private int RouteMinutes(int from, int to)
    {
        var key = (Math.Min(from, to), Math.Max(from, to));
        if (cacheRoutes && routeCache.TryGetValue(key, out int duration))
        {
            routeCacheHits++;
            return duration;
        }

        routeSearches++;
        duration = Math.Max(1, roads.Find(from, to));
        if (cacheRoutes && routeCache.Count < 32_768)
            routeCache.Add(key, duration);
        return duration;
    }

    private void Emit(int index, string kind, string summary)
    {
        long id = ++eventId;
        ref ResidentState person = ref residents[index];
        person = person with { LastEventId = id };
        CityEvent receipt = new(id, tick, person.Id, kind, summary);
        bool retainBatch = true;
        ObserveTown(receipt, ref retainBatch);
        if (retainBatch) pending.Add(receipt);
    }

    private void Enqueue(ActionKind kind, int index, int dueTick)
    {
        calendar.Enqueue(new ScheduledAction(kind, index), (dueTick, ++scheduleOrder));
        ScheduledTown(kind, index, dueTick);
    }

    partial void IndexResidentMove(int residentId, int from, int to);
    partial void ExecuteTown(ScheduledAction action, ref bool handled);
    partial void ScheduledTown(ActionKind kind, int index, int dueTick);
    partial void ObserveTown(CityEvent receipt, ref bool retainBatch);
    partial void TownAccounting(ref long additionalSupply, ref long shopCashAdjustment, ref long civicCash, ref bool requireOriginalWorkload);
    partial void BeforeClockMoves();
    partial void AfterPaidShift(int index);
    partial void AfterReturnHome(int index, ref bool scheduled);

    private void FinishPhase(string name, long start)
    {
        long elapsed = Stopwatch.GetTimestamp() - start;
        measuredLeafTicks += elapsed;
        metrics.Add(name, elapsed * 1000.0 / Stopwatch.Frequency);
    }

    private static int Locate(Random random, bool right)
    {
        int x = (right ? Roads.Size / 2 : 0) + random.Next(Roads.Size / 2);
        return random.Next(Roads.Size) * Roads.Size + x;
    }

    private readonly record struct Job(int Employer, int Shop, int WagePerHour, int DurationMinutes, int DepartureMinute);
    private readonly record struct ScheduledAction(ActionKind Kind, int Index);
    private enum ActionKind { LeaveHome, ArriveWork, FinishShift, ArriveShop, ArriveHome, CloseBridge, ReopenBridge,
        TownRotate, TownCareDone, TownDependentReady, TownPlayerArrival, TownPlayerCareDone, TownCareStart, TownCareBatch,
        TownPlazaDecide, TownPlazaArrive, TownPlazaFinish, TownPlazaHome,
        MayorOpen, MayorDepart, MayorArriveWork, MayorFinish, MayorShop, MayorHome, MayorDispatch, MayorDelivery,
        DistrictPickup, DistrictDropoff, ParcelSite, ParcelFinish, WastePickup, WasteDepot, TownGroceryRetry,
        HouseholdRepairSite, HouseholdRepairFinish, CommunityArrive, CommunityFinish,
        JusticeDutyArrive, JusticeDutyFinish, JusticeAppear, JusticeRelease, NaturePulse, PaidCareFinish, CareVisitArrive, CareVisitReturn, FamilySupperFinish, FinishInfantCare, FamilyLessonFinish, ChildPracticeFinish, PeerCounterFinish, RestockWaitFinish }

    private sealed class Roads
    {
        public const int Size = 40;
        public const int CenterBridgeRow = 20;
        public bool CenterBridgeClosed { get; set; }

        private readonly int[] seenAt = new int[Size * Size];
        private readonly int[] best = new int[Size * Size];
        private readonly PriorityQueue<(int Node, int Cost), (int Score, int Node)> open = new(Size * 2);
        private int generation;
        private int[]?[][]? distancesByClosure;

        public int Find(int from, int to)
        {
            if (from == to)
                return 0;
            if (distancesByClosure != null)
            {
                var sites = distancesByClosure[CenterBridgeClosed ? 1 : 0];
                if (sites[from] is { } outbound) return outbound[to];
                if (sites[to] is { } inbound) return inbound[from];
            }
            return Search(from, to);
        }

        // The fixture has two road configurations. Each table uses the same weighted edges
        // as individual trips, and symmetric costs allow a return trip to use the same row.
        public void PrepareSites(IEnumerable<int> sites)
        {
            int[] unique = sites.Distinct().Order().ToArray();
            var tables = new int[2][][];
            bool previous = CenterBridgeClosed;
            try
            {
                for (int state = 0; state < tables.Length; state++)
                {
                    CenterBridgeClosed = state == 1;
                    tables[state] = new int[Size * Size][];
                    foreach (int site in unique)
                    {
                        Search(site, -1);
                        tables[state][site] = (int[])best.Clone();
                    }
                }
                distancesByClosure = tables;
            }
            finally { CenterBridgeClosed = previous; }
        }

        private int Search(int from, int to)
        {
            generation++;
            open.Clear();
            seenAt[from] = generation;
            best[from] = 0;
            open.Enqueue((from, 0), (to < 0 ? 0 : Estimate(from, to), from));
            while (open.TryDequeue(out var current, out _))
            {
                if (best[current.Node] != current.Cost)
                    continue;
                if (current.Node == to)
                    return current.Cost;

                int x = current.Node % Size;
                int y = current.Node / Size;
                if (x > 0 && (x != Size / 2 || BridgeOpen(y)))
                    Visit(current.Node - 1, current, to);
                if (x < Size - 1 && (x != Size / 2 - 1 || BridgeOpen(y)))
                    Visit(current.Node + 1, current, to);
                if (y > 0)
                    Visit(current.Node - Size, current, to);
                if (y < Size - 1)
                    Visit(current.Node + Size, current, to);
            }

            if (to < 0 && seenAt.All(stamp => stamp == generation)) return 0;
            throw new InvalidOperationException("The fixture neighborhoods must remain connected.");
        }

        private bool BridgeOpen(int row) =>
            row is 7 or 32 || (row == CenterBridgeRow && !CenterBridgeClosed);

        private void Visit(int neighbor, (int Node, int Cost) origin, int goal)
        {
            // Symmetric positive road costs allow a reverse trip to reuse the same cached distance.
            int distance = origin.Cost + 1 + (neighbor + origin.Node) % 3;
            if (seenAt[neighbor] == generation && best[neighbor] <= distance)
                return;

            seenAt[neighbor] = generation;
            best[neighbor] = distance;
            int estimate = goal < 0 ? 0 : Estimate(neighbor, goal);
            open.Enqueue((neighbor, distance), (distance + estimate, neighbor));
        }

        private static int Estimate(int from, int to) =>
            Math.Abs(from % Size - to % Size) + Math.Abs(from / Size - to / Size);
    }
}
