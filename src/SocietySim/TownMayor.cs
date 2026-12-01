namespace Brickward.CombinedLoad;

public sealed class MayorTile
{
    public string Kind { get; set; } = "empty";
    public int Level { get; set; }
    public int Store { get; set; } = -1;
    public int NextPass { get; set; }
    public int Traffic { get; set; }
    public int Delay { get; set; }
}

public sealed class MayorState
{
    public int Seed { get; set; }
    public MayorTile[] Tiles { get; set; } = [];
    public int[] Homes { get; set; } = [];
    public int[] Commutes { get; set; } = [];
    public bool[] Worked { get; set; } = [];
    public long[] Earned { get; set; } = [];
    public long[] CommuteReceipt { get; set; } = [];
    public int[] DeliverAt { get; set; } = [];
    public int[] Delivered { get; set; } = [];
    public int[] DeliveryMisses { get; set; } = [];
    public long[] Sales { get; set; } = [];
    public int[] Transactions { get; set; } = [];
    public long Treasury { get; set; }
    public long Construction { get; set; }
    public long Operations { get; set; }
    public long IncomeTax { get; set; }
    public long SalesTax { get; set; }
    public long Wholesale { get; set; }
    public int MissedShifts { get; set; }
    public bool UtilitiesFunded { get; set; } = true;
    public string Reason { get; set; } = "Extend a street from West Gate and zone a neighborhood.";
}

public sealed partial class CitySimulation
{
    private const int MapW = 12, MapH = 8, Gate = 4 * MapW, RiverX = 5, MarketLimit = 4;
    private const int Grant = 180000, HousingCapacity = 4, EmployerSeats = 8, Deposit = 3000;
    private static readonly Dictionary<string, int> MayorPrices = new() {
        ["road"] = 5000, ["residential"] = 2500, ["commercial"] = 2500,
        ["power"] = 22000, ["water"] = 16000, ["widen"] = 30000
    };
    private MayorState Charter => Town.Mayor ?? throw new InvalidOperationException("This is not a mayor town.");
    private static int WorldTile(int tile) => tile / MapW * Roads.Size + tile % MapW;
    private static bool IsStreet(MayorTile t) => t.Kind is "gate" or "road" or "bridge";
    private static IEnumerable<int> Neighbors(int tile)
    {
        if (tile % MapW > 0) yield return tile - 1;
        if (tile % MapW + 1 < MapW) yield return tile + 1;
        if (tile >= MapW) yield return tile - MapW;
        if (tile + MapW < MapW * MapH) yield return tile + MapW;
    }
    private static string MayorName(int index) => index switch {
        0 => "Ellis Reed", 1 => "Bo Chen", 2 => "June Rivers", 3 => "Mara Vale", 4 => "Ren Ames",
        5 => "Ali Park", 6 => "Kit Silva", 7 => "Leo West", _ => $"Resident {index + 1}"
    };

    public static CitySimulation CreateMayor(int seed)
    {
        var city = new CitySimulation(24, seed, 0, true, new BenchMetrics());
        city.EnableTown(0);
        var m = new MayorState {
            Seed = seed, Tiles = Enumerable.Range(0, MapW * MapH).Select(_ => new MayorTile()).ToArray(),
            Homes = Enumerable.Repeat(-1, city.residents.Length).ToArray(), Commutes = new int[24],
            Worked = new bool[24], Earned = new long[24], CommuteReceipt = new long[24],
            DeliverAt = new int[MarketLimit], Delivered = new int[MarketLimit], DeliveryMisses = new int[MarketLimit],
            Sales = new long[MarketLimit], Transactions = new int[MarketLimit], Treasury = Grant
        };
        city.Town.Mayor = m;
        city.calendar.Clear();
        city.employerCash[^1] -= Grant; // The region transfers the founding grant from an existing account.
        m.Tiles[Gate] = new MayorTile { Kind = "gate", Level = 2 };
        // The entire fixture's opening food is at the regional depot. A new shop opens with an empty shelf.
        long regionalStock = city.shopStock.Sum() + city.Town.Backroom.Sum();
        Array.Clear(city.shopStock);
        Array.Clear(city.Town.Backroom);
        city.Town.Backroom[^1] = regionalStock;
        city.Enqueue(ActionKind.MayorOpen, -1, 420);
        city.VerifyTown();
        return city;
    }

    public void MayorCommand(string action, int x, int y)
    {
        var m = Charter;
        if (tick % DayMinutes != 0) throw new InvalidOperationException("Finish the service day before editing.");
        if (action == "advance") { AdvanceTo(checked(tick + DayMinutes)); VerifyTown(); return; }
        if (!MayorPrices.TryGetValue(action, out int cost)) throw new ArgumentException("Unknown planning tool.");
        if ((uint)x >= MapW || (uint)y >= MapH) throw new ArgumentException("Select a cell inside the district.");
        int index = y * MapW + x;
        var tile = m.Tiles[index];
        if (action == "widen")
        {
            if (tile.Kind is not ("road" or "bridge") || tile.Level != 1)
                throw new InvalidOperationException("Choose an existing single-lane road or bridge.");
        }
        else
        {
            if (tile.Kind != "empty") throw new InvalidOperationException("That parcel is already occupied.");
            if (x == RiverX && action != "road") throw new InvalidOperationException("Only a bridge can occupy the river.");
            if (action == "road" && !Neighbors(index).Any(p => IsStreet(m.Tiles[p])))
                throw new InvalidOperationException("Extend a road from an existing street or the gate.");
        }
        if (cost > m.Treasury) throw new InvalidOperationException("The city cannot fund this work.");
        m.Treasury -= cost;
        m.Construction += cost;
        employerCash[^2] += cost; // Local works contractor.
        if (action == "widen") tile.Level = 2;
        else { tile.Kind = action == "road" && x == RiverX ? "bridge" : action; tile.Level = 1; }
        VerifyTown();
    }

    private int[] StreetDistances()
    {
        var m = Charter;
        var distance = Enumerable.Repeat(-1, m.Tiles.Length).ToArray();
        var frontier = new Queue<int>(); frontier.Enqueue(Gate); distance[Gate] = 0;
        while (frontier.TryDequeue(out int here))
        {
            foreach (int next in Neighbors(here))
                if (distance[next] < 0 && IsStreet(m.Tiles[next]))
                { distance[next] = distance[here] + 1; frontier.Enqueue(next); }
        }
        return distance;
    }

    private sealed record MayorCoverage(bool[] Access, bool[] Power, bool[] Water);
    private MayorCoverage Coverage()
    {
        var m = Charter;
        var streets = StreetDistances();
        bool[] access = streets.Select((d, i) => d >= 0 || Neighbors(i).Any(v => streets[v] >= 0)).ToArray();
        bool[] Reach(string utility)
        {
            var distance = Enumerable.Repeat(-1, streets.Length).ToArray();
            var queue = new Queue<int>();
            for (int i = 0; i < streets.Length; i++)
                if (m.Tiles[i].Kind == utility && access[i] && m.UtilitiesFunded)
                    foreach (int n in Neighbors(i))
                        if (streets[n] >= 0 && distance[n] < 0) { distance[n] = 0; queue.Enqueue(n); }
            while (queue.TryDequeue(out int here))
                if (distance[here] < 10)
                    foreach (int n in Neighbors(here))
                        if (streets[n] >= 0 && distance[n] < 0) { distance[n] = distance[here] + 1; queue.Enqueue(n); }
            return distance.Select((d, i) => d >= 0 || Neighbors(i).Any(n => distance[n] >= 0)).ToArray();
        }
        return new(access, Reach("power"), Reach("water"));
    }

    private void OpenMayorDay()
    {
        var m = Charter;
        Array.Clear(m.Commutes); Array.Clear(m.Worked); Array.Clear(m.Earned); Array.Clear(m.CommuteReceipt);
        Array.Clear(m.Delivered); Array.Clear(m.DeliveryMisses); Array.Clear(m.Sales); Array.Clear(m.Transactions);
        m.MissedShifts = 0;
        foreach (var t in m.Tiles) { t.Delay = 0; t.Traffic = 0; t.NextPass = tick; }
        int maintenance = m.Tiles.Count(t => t.Kind is "power" or "water") * 250;
        m.UtilitiesFunded = maintenance <= m.Treasury;
        if (m.UtilitiesFunded) { m.Treasury -= maintenance; m.Operations += maintenance; employerCash[^2] += maintenance; }
        var coverage = Coverage();
        bool Served(int i) => coverage.Access[i] && coverage.Power[i] && coverage.Water[i];
        int[] lots = Enumerable.Range(0, m.Tiles.Length).Where(i => m.Tiles[i].Kind == "residential" && Served(i)).ToArray();
        int[] stores = Enumerable.Range(0, m.Tiles.Length).Where(i => m.Tiles[i].Kind == "commercial" && Served(i)).ToArray();
        int servedCapacity = lots.Length * HousingCapacity;
        int established = m.Tiles.Count(t => t.Store >= 0);
        int applicants = Enumerable.Range(0, residents.Length).Count(i => m.Homes[i] < 0 && residents[i].Cash >= Deposit);
        int population = m.Homes.Count(v => v >= 0);
        foreach (int site in stores)
        {
            if (m.Tiles[site].Store >= 0 || established >= MarketLimit ||
                Math.Min(population + applicants, servedCapacity) <= established * EmployerSeats) continue;
            const int shopFitOut = 20000, workingCapital = 10000;
            if (employerCash[established] < shopFitOut + workingCapital) continue;
            employerCash[established] -= shopFitOut + workingCapital;
            employerCash[^2] += shopFitOut;
            shopCash[established] += workingCapital;
            Town.ShopOpeningCapital += workingCapital;
            m.Tiles[site].Store = established;
            shops[established++] = WorldTile(site);
        }
        int moved = 0;
        foreach (int home in lots)
        {
            int spaces = HousingCapacity - m.Homes.Count(h => h == home);
            while (spaces > 0 && moved < 4)
            {
                int i = Enumerable.Range(0, residents.Length)
                    .FirstOrDefault(r => m.Homes[r] < 0 && residents[r].Cash >= Deposit, -1);
                if (i < 0) break;
                int site = stores.FirstOrDefault(site => m.Tiles[site].Store >= 0 &&
                    Enumerable.Range(0,residents.Length).Count(r => m.Homes[r] >= 0 && jobs[r].Shop == m.Tiles[site].Store) < EmployerSeats, -1);
                if (site < 0) break;
                int slot = m.Tiles[site].Store;
                m.Homes[i] = home; moved++; spaces--;
                employerCash[^2] += Deposit;
                residents[i] = residents[i] with { Home = WorldTile(home), Place = WorldTile(home), Work = WorldTile(site),
                    Cash = residents[i].Cash - Deposit };
                jobs[i] = new Job(slot, slot, jobs[i].WagePerHour, 360, 480);
                Town.GroceryShop[i] = slot;
                Town.Activity[i] = "at home";
                Emit(i, "moved_in", $"I paid the housing deposit and moved into parcel ({home % MapW},{home / MapW}).");
            }
        }
        m.Reason = moved > 0 ? $"{moved} residents moved into serviced homes." :
            !m.UtilitiesFunded ? "The city cannot fund utility operations." :
            !m.Tiles.Any(t => t.Kind == "residential") ? "Zone homes for incoming households." :
            !m.Tiles.Any(t => t.Kind == "commercial") ? "Zone a shop to create funded workplaces." :
            !lots.Any() || !stores.Any() ? "Both homes and shops need street access, power and water." :
            "Growth is limited by available homes, funded applicants and shop jobs.";
        for (int i = 0; i < m.Homes.Length; i++)
            if (m.Homes[i] >= 0)
                Enqueue(ActionKind.MayorDepart, i, tick + 60 + i / 8);
        foreach (int site in stores)
            if (m.Tiles[site].Store >= 0) Enqueue(ActionKind.MayorDispatch, m.Tiles[site].Store, tick + 65);
        Enqueue(ActionKind.MayorOpen, -1, checked(tick + DayMinutes));
    }

    private int ReserveMayorRoute(int from, int to)
    {
        var m = Charter;
        IEnumerable<int> Entrances(int parcel) => IsStreet(m.Tiles[parcel])
            ? [parcel] : Neighbors(parcel).Where(v => IsStreet(m.Tiles[v]));
        var exits = Entrances(to).ToHashSet();
        var ready = new PriorityQueue<int, (int Minute, int Node)>();
        var best = Enumerable.Repeat(int.MaxValue, m.Tiles.Length).ToArray();
        var previous = Enumerable.Repeat(-1, m.Tiles.Length).ToArray();
        foreach (int node in Entrances(from))
        {
            int start = Math.Max(tick + 1, m.Tiles[node].NextPass);
            best[node] = start; ready.Enqueue(node, (start, node));
        }
        while (ready.TryDequeue(out int here, out var p))
        {
            if (best[here] != p.Minute) continue;
            if (exits.Contains(here))
            {
                // Reserve only the chosen path. The next traveler sees the actual queue and may detour.
                for (int n = here; n != -1; n = previous[n])
                {
                    var t = m.Tiles[n];
                    int step = t.Level == 2 ? 1 : 2;
                    int arrival = previous[n] < 0 ? tick + 1 : best[previous[n]] + step;
                    t.Delay = Math.Max(t.Delay, best[n] - arrival);
                    t.Traffic++;
                    int headway = t.Kind == "bridge" ? (t.Level == 2 ? 2 : 11) : 0;
                    if (headway > 0) t.NextPass = best[n] + headway;
                }
                return best[here] + 1;
            }
            foreach (int n in Neighbors(here))
            {
                var t = m.Tiles[n];
                if (!IsStreet(t)) continue;
                int pass = Math.Max(p.Minute + (t.Level == 2 ? 1 : 2), t.NextPass);
                if (pass >= best[n]) continue;
                best[n] = pass; previous[n] = here; ready.Enqueue(n, (pass, n));
            }
        }
        throw new InvalidOperationException("An occupied parcel is disconnected from its route.");
    }

    private int ActiveMarket(int store) => Array.FindIndex(Charter.Tiles,t => t.Store == store);

    private void ExecuteMayor(ScheduledAction action)
    {
        var m = Charter;
        int i = action.Index;
        switch (action.Kind)
        {
            case ActionKind.MayorOpen:
                OpenMayorDay();
                break;
            case ActionKind.MayorDepart:
            {
                int arrival = ReserveMayorRoute(m.Homes[i], ActiveMarket(jobs[i].Shop));
                m.Commutes[i] = arrival - tick; commutesStarted++;
                Town.Activity[i] = "going to work";
                Emit(i, "commute", "I left home for the market shift.");
                Enqueue(ActionKind.MayorArriveWork, i, arrival);
                break;
            }
            case ActionKind.MayorArriveWork:
            {
                EndTrip(i, residents[i].Work, "I reached my neighborhood workplace.");
                bool onTime = m.Commutes[i] <= 32;
                bool funded = employerCash[jobs[i].Employer] - Town.ReservedPayroll[jobs[i].Employer] >= Wage(i);
                if (onTime && funded)
                {
                    Town.HeldWage[i] = Wage(i);
                    Town.ReservedPayroll[jobs[i].Employer] += Wage(i);
                    Town.Activity[i] = "working";
                    Emit(i, "mayor_commute", $"My commute took {m.Commutes[i]} minutes. I arrived in time for my funded shift.");
                    Enqueue(ActionKind.MayorFinish, i, tick + jobs[i].DurationMinutes);
                }
                else
                {
                    m.MissedShifts++;
                    residents[i] = residents[i] with { Hunger = Math.Min(100, residents[i].Hunger + 20) };
                    Town.Activity[i] = "waiting at the market";
                    Emit(i, "mayor_commute", onTime ? "I arrived on time, but the shop could not fund my shift." :
                        $"My commute took {m.Commutes[i]} minutes. I missed the 32-minute hiring window.");
                    Enqueue(ActionKind.MayorShop, i, Math.Max(tick + 1, tick / DayMinutes * DayMinutes + 870));
                }
                m.CommuteReceipt[i] = residents[i].LastEventId;
                break;
            }
            case ActionKind.MayorFinish:
            {
                long pay = Town.HeldWage[i];
                PayShift(i, jobs[i]);
                Town.HeldWage[i] = 0; Town.ReservedPayroll[jobs[i].Employer] -= pay;
                long levy = pay / 20;
                residents[i] = residents[i] with { Cash = residents[i].Cash - levy };
                m.Treasury += levy; m.IncomeTax += levy;
                m.Worked[i] = true; m.Earned[i] = pay;
                Enqueue(ActionKind.MayorShop, i, tick + 1);
                break;
            }
            case ActionKind.MayorShop:
            {
                int store = jobs[i].Shop;
                long previousSales = purchaseCents, previousCount = purchases;
                BuyGroceries(i, store);
                long sales = purchaseCents - previousSales, tax = sales / 10;
                m.Sales[store] += sales; m.Transactions[store] += (int)(purchases - previousCount);
                shopCash[store] -= tax; m.Treasury += tax; m.SalesTax += tax;
                int arrival = ReserveMayorRoute(ActiveMarket(store), m.Homes[i]);
                commutesStarted++; Town.Activity[i] = "going home";
                Enqueue(ActionKind.MayorHome, i, arrival);
                break;
            }
            case ActionKind.MayorHome:
                EndTrip(i, residents[i].Home, "I returned home from the market district.");
                Town.Activity[i] = "at home";
                break;
            case ActionKind.MayorDispatch:
            {
                int arrival = ReserveMayorRoute(Gate, ActiveMarket(i));
                m.DeliverAt[i] = tick;
                Enqueue(ActionKind.MayorDelivery, i, arrival);
                break;
            }
            case ActionKind.MayorDelivery:
            {
                if (tick - m.DeliverAt[i] > 52) { m.DeliveryMisses[i]++; break; }
                const int unitCost = 75;
                int demand = Math.Max(0, EmployerSeats * 3 - (int)shopStock[i]);
                long units = Math.Min(demand, Math.Min(Town.Backroom[^1], shopCash[i] / unitCost));
                long price = units * unitCost;
                Town.Backroom[^1] -= units; shopStock[i] += units;
                shopCash[i] -= price; employerCash[^3] += price;
                m.Wholesale += price; m.Delivered[i] += (int)units;
                break;
            }
            default: throw new InvalidDataException("Unexpected appointment in the mayor district.");
        }
    }

    public object MayorView()
    {
        var m = Charter;
        var c = Coverage();
        int population = m.Homes.Count(h => h >= 0);
        var tiles = m.Tiles.Select((t,i) => {
            int count = m.Homes.Count(h => h == i);
            return new { x = i % MapW, y = i / MapW, terrain = i % MapW == RiverX ? "river" : "land",
                kind = t.Kind, level = t.Level, developed = count > 0 || t.Store >= 0,
                occupants = count, access = c.Access[i], powered = c.Power[i], watered = c.Water[i],
                traffic = t.Traffic, delay = t.Delay };
        }).ToArray();
        int choke = Enumerable.Range(0, tiles.Length).OrderByDescending(i => tiles[i].delay)
            .ThenByDescending(i => tiles[i].traffic).First();
        const int who = 3;
        long id = m.CommuteReceipt[who];
        string receipt = Town.Memories[who].LastOrDefault(e => e.Id == id).Summary ??
            (m.Homes[who] < 0 ? "Waiting for an accessible, serviced home and a funded job." : "My first shift is coming up.");
        int number = m.Tiles.Count(t => t.Store >= 0);
        return new { seed = m.Seed, day = tick / DayMinutes, tick, width = MapW, height = MapH, population, tiles,
            prices = new Dictionary<string,int>(MayorPrices),
            budget = new { treasuryCents = m.Treasury, taxCents = m.IncomeTax + m.SalesTax,
                wageTaxCents = m.IncomeTax, salesTaxCents = m.SalesTax,
                constructionCents = m.Construction, operatingCents = m.Operations, grantCents = Grant },
            traffic = new { missedShifts = m.MissedShifts, missedDeliveries = m.DeliveryMisses.Sum(),
                commuteMinutes = population > 0 ? Math.Round((double)m.Commutes.Sum()/population,1) : 0,
                bottleneckX = tiles[choke].delay > 0 ? choke % MapW : -1,
                bottleneckY = tiles[choke].delay > 0 ? choke / MapW : -1, peakDelay = tiles[choke].delay },
            resident = new { id = who+1, name = MayorName(who), movedIn = m.Homes[who] >= 0,
                commuteMinutes = m.Commutes[who], worked = m.Worked[who], wageCents = m.Earned[who],
                cashCents = residents[who].Cash, receiptId = id, receipt },
            shop = new { name = "Gate Street Market", open = number > 0, stock = shopStock[0], delivered = m.Delivered[0],
                salesCents = m.Sales[0], transactions = m.Transactions[0], missedDeliveries = m.DeliveryMisses[0],
                shopCashCents = shopCash[0] },
            growth = new { applicantCount = residents.Length - population, openHomes = m.Homes.Where(h => h >= 0).Distinct().Count(),
                openShops = number, reason = m.Reason } };
    }

    private void VerifyMayor()
    {
        var m = Charter;
        bool Shape(Array a, int n) => a.Length == n;
        if (HasCitywideSystems || residents.Length != 24 || m.Tiles.Length != MapW * MapH ||
            m.Tiles[Gate].Kind != "gate" || m.Treasury < 0 || m.Construction < 0 || m.Operations < 0 ||
            m.IncomeTax < 0 || m.SalesTax < 0 || m.Wholesale < 0 ||
            m.Treasury != Grant + m.IncomeTax + m.SalesTax - m.Construction - m.Operations ||
            new Array[]{m.Homes,m.Commutes,m.Worked,m.Earned,m.CommuteReceipt}.Any(a => !Shape(a,residents.Length)) ||
            new Array[]{m.DeliverAt,m.Delivered,m.DeliveryMisses,m.Sales,m.Transactions}.Any(a => !Shape(a,MarketLimit)))
            throw new InvalidDataException("The municipal ledger or census is inconsistent.");
        var stores = new HashSet<int>();
        long built = 0;
        int[] paths = StreetDistances();
        for (int i = 0; i < m.Tiles.Length; i++)
        {
            var t = m.Tiles[i];
            bool river = i % MapW == RiverX;
            if ((t.Kind == "gate" && i != Gate) || t.Store is < -1 or >= MarketLimit ||
                (t.Store >= 0 && (t.Kind != "commercial" || !stores.Add(t.Store) || shops[t.Store] != WorldTile(i))) ||
                (river && t.Kind is not ("empty" or "bridge")) || (!river && t.Kind == "bridge") ||
                t.Delay < 0 || t.Traffic < 0 || (IsStreet(t) && paths[i] < 0))
                throw new InvalidDataException("Invalid parcel, market or disconnected street.");
            if (t.Kind == "empty") {if (t.Level != 0) throw new InvalidDataException("Empty parcel has a building."); continue;}
            if (i == Gate) continue;
            string tool = t.Kind == "bridge" ? "road" : t.Kind;
            if (!MayorPrices.TryGetValue(tool, out int cost) || tool == "widen" ||
                t.Level < 1 || t.Level > (IsStreet(t) ? 2 : 1)) throw new InvalidDataException("Unknown municipal development.");
            built += cost + (t.Level == 2 ? MayorPrices["widen"] : 0);
        }
        if (built != m.Construction || !stores.SetEquals(Enumerable.Range(0,stores.Count)))
            throw new InvalidDataException("Parcel construction and the municipal accounts disagree.");
        for (int i = 0; i < residents.Length; i++)
        {
            int home = m.Homes[i];
            if (home < -1 || home >= m.Tiles.Length || (home >= 0 && (m.Tiles[home].Kind != "residential" ||
                residents[i].Home != WorldTile(home) || !stores.Contains(jobs[i].Shop) ||
                residents[i].Work != shops[jobs[i].Shop] || m.Homes.Count(h => h == home) > HousingCapacity)) ||
                m.Commutes[i] < 0 || m.Earned[i] < 0 || m.Worked[i] != (m.Earned[i] > 0) ||
                m.CommuteReceipt[i] < 0 || m.CommuteReceipt[i] > residents[i].LastEventId ||
                Town.Memories[i].Any(e => e.ResidentId != i+1 || e.Tick > tick))
                throw new InvalidDataException("A household or personal receipt is inconsistent.");
        }
    }

    private void CheckMayorCalendar(DueImage[] due)
    {
        var m = Charter;
        int nextOpening = (tick / DayMinutes + (tick % DayMinutes >= 420 ? 1 : 0)) * DayMinutes + 420;
        if (due.Count(e => e.Kind == "MayorOpen" && e.Index == -1 && e.Tick == nextOpening) != 1 ||
            due.Any(e => e.Kind switch {
                "MayorOpen" => e.Tick != nextOpening || e.Index != -1,
                "MayorDispatch" or "MayorDelivery" => e.Index < 0 || e.Index >= MarketLimit || ActiveMarket(e.Index) < 0,
                "MayorDepart" or "MayorArriveWork" or "MayorFinish" or "MayorShop" or "MayorHome" =>
                    e.Index < 0 || e.Index >= residents.Length || m.Homes[e.Index] < 0,
                _ => true }) || tick % DayMinutes == 0 && due.Length != 1)
            throw new InvalidDataException("Unexpected mayor district appointment.");
    }
}
