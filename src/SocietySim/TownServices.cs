namespace Brickward.CombinedLoad;

public sealed record ShoeRepairSale(int Tick, int BuyerId, int Firm, int Site, int ProducerId, int ProducerTick,
    long ProducerWageReceipt, int PriceCents, long BuyerBefore, long BuyerAfter, long FirmBefore,
    long FirmAfter, int WearBefore, int WearAfter, CityEvent Receipt)
{
    public long ReceiptId => Receipt.Id;
}

public sealed class EmployerServiceState
{
    public int EnabledAt { get; set; }
    public int[] WorkSiteByFirm { get; set; } = [];
    public long[] ProducedByFirm { get; set; } = [];
    public long[] UnsoldByFirm { get; set; } = [];
    public long[] SoldByFirm { get; set; } = [];
    public long[] RevenueByFirm { get; set; } = [];
    public long[] PayrollByFirm { get; set; } = [];
    public int[] FirstProducer { get; set; } = [];
    public long[] FirstWageReceipt { get; set; } = [];
    public int[] FirstProducerTick { get; set; } = [];
    public int[] LastRepairDay { get; set; } = [];
    public int[] NeedsMetByResident { get; set; } = [];
    public CityEvent?[] LastReceipt { get; set; } = [];
    public long UnitsPrepared { get; set; }
    public long UnitsSold { get; set; }
    public long RevenueCents { get; set; }
    public long ProductionShifts { get; set; }
    public long ServicePayrollCents { get; set; }
    public long NoStock { get; set; }
    public long Unaffordable { get; set; }
    public ShoeRepairSale? FirstSale { get; set; }
}

public sealed partial class CitySimulation
{
    // A worker can prepare three fitted replacement sole pairs per paid full shift.
    // Finished pairs can wait on site; fitting one consumes it and resets actual shoe wear.
    private const int RepairsPerShift = 3;
    private int[][]? repairFirmsAtTile;
    public bool HasEmployerServices => Town?.EmployerServices != null;
    private static bool IsWorkshopRole(int i) => HouseholdRole(i) is 2 or 5 or 6 or 7;
    private static int RepairPrice(int firm) => 4500 + 150 * (firm % 8);

    private int[] WorkshopSites()
    {
        var sites = Enumerable.Repeat(-1, EmployerCount).ToArray();
        for (int i = 0; i < residents.Length; i++)
        {
            if (!IsWorkshopRole(i)) continue;
            int firm = jobs[i].Employer, site = residents[i].Work;
            if (sites[firm] >= 0 && sites[firm] != site)
                throw new InvalidDataException("A single workshop is assigned two different sites.");
            sites[firm] = site;
        }
        return sites;
    }

    public void EnableEmployerServices()
    {
        if (Town?.Supply == null || hasPartialAdvance)
            throw new InvalidOperationException("An employer service market requires a completed citywide minute.");
        if (HasEmployerServices) return;
        int n = residents.Length;
        Town.EmployerServices = new EmployerServiceState {
            EnabledAt = tick, WorkSiteByFirm = WorkshopSites(), ProducedByFirm = new long[EmployerCount],
            SoldByFirm = new long[EmployerCount], RevenueByFirm = new long[EmployerCount],
            PayrollByFirm = new long[EmployerCount], UnsoldByFirm = new long[EmployerCount],
            FirstProducer = new int[EmployerCount], FirstWageReceipt = new long[EmployerCount],
            FirstProducerTick = new int[EmployerCount], NeedsMetByResident = new int[n],
            LastRepairDay = Enumerable.Repeat(-1, n).ToArray(), LastReceipt = new CityEvent?[n]
        };
    }

    private static int[][] IndexWorkshops(int[] sites)
    {
        var tiles = new int[Roads.Size * Roads.Size][];
        Array.Fill(tiles, Array.Empty<int>());
        foreach (var group in Enumerable.Range(0, sites.Length).Where(firm => sites[firm] >= 0).GroupBy(firm => sites[firm]))
            tiles[group.Key] = group.ToArray();
        return tiles;
    }

    private int ShoeWear(EmployerServiceState s, int i, int day)
    {
        int last = s.LastRepairDay[i];
        int initial = last < 0 ? (int)(SocialDraw(i + 1, residents[i].Home, residents[i].Work, 141) % 101) : 0;
        int elapsed = day - (last < 0 ? s.EnabledAt / DayMinutes : last);
        int dailyWear = 16 + (int)(SocialDraw(i + 1, residents[i].Home, residents[i].Work, 142) % 12);
        return (int)Math.Min(100L, initial + (long)elapsed * dailyWear);
    }

    private void PrepareShoeRepairs(int i, long wage)
    {
        if (Town.EmployerServices is not { } s || !IsWorkshopRole(i) || Town.Civic!.Orders[i] != null) return;
        int firm = jobs[i].Employer;
        var receipt = Town.Memories[i][^1];
        if (residents[i].Place != s.WorkSiteByFirm[firm] || receipt.Kind != "wage" ||
            receipt.ResidentId != i + 1 || receipt.Tick != tick || wage != Wage(i))
            throw new InvalidOperationException("A workshop must pay its worker on site before booking finished work.");
        if (s.ProducedByFirm[firm] == 0)
        {
            s.FirstProducer[firm] = i + 1;
            s.FirstWageReceipt[firm] = receipt.Id;
            s.FirstProducerTick[firm] = tick;
        }
        s.ProducedByFirm[firm] += RepairsPerShift;
        s.UnsoldByFirm[firm] += RepairsPerShift;
        s.PayrollByFirm[firm] += wage;
        s.ProductionShifts++;
        CloseWorkshopOrder(i);
        s.ServicePayrollCents += wage;
        s.UnitsPrepared += RepairsPerShift;
    }

    private void OfferShoeRepair(int i)
    {
        if (Town.EmployerServices is not { } s) return;
        repairFirmsAtTile ??= IndexWorkshops(s.WorkSiteByFirm);
        var person = residents[i];
        var firms = repairFirmsAtTile[person.Place];
        if (firms.Length == 0) return;
        int day = tick / DayMinutes;
        int wear = ShoeWear(s, i, day);
        int threshold = 45 + (int)(SocialDraw(person.Id, person.Home, person.Work, 143) % 35);
        if (wear < threshold) return;
        long cashFloor = (person.Hunger >= 65 ? 6 : 4) * GroceryPrice(jobs[i].Shop);
        int seller = -1;
        bool stocked = false;
        foreach (int firm in firms)
        {
            if (s.UnsoldByFirm[firm] == 0) continue;
            stocked = true;
            if (person.Cash - cashFloor < RepairPrice(firm)) continue;
            if (seller < 0 || RepairPrice(firm) < RepairPrice(seller)) seller = firm;
        }
        if (seller < 0)
        {
            if (stocked) s.Unaffordable++; else s.NoStock++;
            return;
        }
        int price = RepairPrice(seller);
        long firmBefore = employerCash[seller];
        employerCash[seller] += price;
        residents[i] = person with { Cash = person.Cash - price };
        s.UnsoldByFirm[seller]--;
        s.SoldByFirm[seller]++;
        s.RevenueByFirm[seller] += price;
        s.UnitsSold++;
        s.RevenueCents += price;
        s.NeedsMetByResident[i]++;
        s.LastRepairDay[i] = day;
        Emit(i, "shoe_repair", $"I paid workshop {seller} {price} cents to fit new soles at tile {person.Place} because my shoes were worn.");
        var receipt = Town.Memories[i][^1];
        s.LastReceipt[i] = receipt;
        s.FirstSale ??= new(tick, person.Id, seller, person.Place, s.FirstProducer[seller], s.FirstProducerTick[seller],
            s.FirstWageReceipt[seller], price, person.Cash, residents[i].Cash, firmBefore,
            employerCash[seller], wear, 0, receipt);
    }

    public object? EmployerServiceReport()
    {
        if (Town?.EmployerServices is not { } s) return null;
        return new { s.EnabledAt, s.ProductionShifts, s.ServicePayrollCents, s.UnitsPrepared, s.UnitsSold,
            s.RevenueCents, s.NoStock, s.Unaffordable, availableUnits = s.UnsoldByFirm.Sum(),
            firmsPaid = s.SoldByFirm.Count(u => u > 0), buyers = s.NeedsMetByResident.Count(u => u > 0),
            s.FirstSale };
    }

    private void VerifyEmployerServices()
    {
        var s = Town.EmployerServices!;
        int n = residents.Length;
        if (Town.Supply == null || s.EnabledAt < 0 || s.EnabledAt > tick ||
            !s.WorkSiteByFirm.SequenceEqual(WorkshopSites()) || s.ProducedByFirm.Length != EmployerCount ||
            s.UnsoldByFirm.Length != EmployerCount || s.SoldByFirm.Length != EmployerCount ||
            s.RevenueByFirm.Length != EmployerCount || s.PayrollByFirm.Length != EmployerCount ||
            s.FirstProducer.Length != EmployerCount || s.FirstWageReceipt.Length != EmployerCount ||
            s.FirstProducerTick.Length != EmployerCount || s.LastRepairDay.Length != n ||
            s.NeedsMetByResident.Length != n || s.LastReceipt.Length != n || s.Unaffordable < 0 || s.NoStock < 0 ||
            s.UnitsPrepared != s.ProducedByFirm.Sum() || s.UnitsPrepared != s.ProductionShifts * RepairsPerShift ||
            s.UnitsSold != s.SoldByFirm.Sum() || s.RevenueCents != s.RevenueByFirm.Sum() ||
            s.ServicePayrollCents != s.PayrollByFirm.Sum() || s.ServicePayrollCents > wagesCents ||
            s.UnitsSold != s.NeedsMetByResident.Sum(v => (long)v) || (s.FirstSale == null) != (s.UnitsSold == 0))
            throw new InvalidDataException("Workshop stock, wages, income or customer repairs disagree.");
        for (int firm = 0; firm < EmployerCount; firm++)
        {
            long made = s.ProducedByFirm[firm], sold = s.SoldByFirm[firm], payroll = s.PayrollByFirm[firm];
            int producer = s.FirstProducer[firm] - 1;
            if (sold < 0 || sold > made || made % RepairsPerShift != 0 ||
                s.UnsoldByFirm[firm] != made - sold || s.RevenueByFirm[firm] != sold * RepairPrice(firm) ||
                payroll < 0 || (made == 0) != (payroll == 0) ||
                (made == 0 ? producer != -1 || s.FirstWageReceipt[firm] != 0 || s.FirstProducerTick[firm] != 0 :
                    (uint)producer >= n || !IsWorkshopRole(producer) || jobs[producer].Employer != firm ||
                    s.FirstProducerTick[firm] <= s.EnabledAt || s.FirstProducerTick[firm] > tick ||
                    s.FirstWageReceipt[firm] <= 0 || s.FirstWageReceipt[firm] > residents[producer].LastEventId))
                throw new InvalidDataException("A workshop has unbacked inventory, payment or production.");
        }
        for (int i = 0; i < n; i++)
        {
            int count = s.NeedsMetByResident[i], last = s.LastRepairDay[i];
            if (count < 0 || (count == 0) != (last == -1) || (count == 0) != (s.LastReceipt[i] == null) ||
                last > tick / DayMinutes || count > 0 && last < s.EnabledAt / DayMinutes ||
                s.LastReceipt[i] is { } m && (m.ResidentId != i + 1 || m.Kind != "shoe_repair" || m.Tick > tick ||
                    m.Tick <= s.EnabledAt || m.Tick / DayMinutes != last || m.Id <= 0 || m.Id > residents[i].LastEventId))
                throw new InvalidDataException("A resident's shoe repair history disagrees with their purchases.");
        }
        if (s.FirstSale is { } f && ((uint)f.Firm >= EmployerCount || (uint)(f.BuyerId - 1) >= n ||
            f.Site != s.WorkSiteByFirm[f.Firm] || f.ProducerId != s.FirstProducer[f.Firm] ||
            f.ProducerTick != s.FirstProducerTick[f.Firm] || f.ProducerWageReceipt != s.FirstWageReceipt[f.Firm] ||
            f.ProducerTick > f.Tick || f.ProducerWageReceipt >= f.ReceiptId || f.Tick > tick ||
            f.PriceCents != RepairPrice(f.Firm) || f.BuyerAfter < 0 || f.FirmBefore < 0 ||
            f.BuyerBefore - f.BuyerAfter != f.PriceCents || f.FirmAfter - f.FirmBefore != f.PriceCents ||
            f.WearAfter != 0 || f.WearBefore is < 45 or > 100 || f.Receipt.Kind != "shoe_repair" ||
            f.Receipt.ResidentId != f.BuyerId || f.Receipt.Tick != f.Tick || f.ReceiptId > residents[f.BuyerId - 1].LastEventId))
            throw new InvalidDataException("The first workshop payment lacks on-site paid production or a buyer receipt.");
    }
}
