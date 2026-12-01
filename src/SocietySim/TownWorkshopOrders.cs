namespace Brickward.CombinedLoad;

public sealed class WorkshopOrders
{
    public int Opened { get; set; }
    public long OpeningProduction { get; set; }
    public long OpeningWages { get; set; }
    public long OpeningRevenue { get; set; }
    public int[] OutstandingByFirm { get; set; } = [];
    public bool[] WorkerBooked { get; set; } = [];
    public long Bookings { get; set; }
    public long Completed { get; set; }
    public long InventoryFull { get; set; }
    public long BelowCost { get; set; }
}

public sealed partial class CitySimulation
{
    public void EnableWorkshopOrders()
    {
        var d = Town.District ?? throw new InvalidOperationException("Workshop orders require a unified district.");
        if (d.Workshops != null) return;
        if (Town.EmployerServices is not {} s || tick % DayMinutes != 0 || hasPartialAdvance ||
            Enumerable.Range(0,residents.Length).Any(i => IsWorkshopRole(i) && Town.HeldWage[i] != 0))
            throw new InvalidOperationException("Open workshop ordering at a settled midnight.");
        d.Workshops = new WorkshopOrders { Opened = tick, OpeningProduction = s.ProductionShifts,
            OpeningWages = s.ServicePayrollCents, OpeningRevenue = s.RevenueCents,
            OutstandingByFirm = new int[EmployerCount], WorkerBooked = new bool[residents.Length] };
    }

    // The first batch is the shop's display stock. Paid fittings consume it and open space for real replacements.
    private bool WithholdWorkshopShift(int i)
    {
        if (Town.District?.Workshops is not {} orders || !IsWorkshopRole(i)) return false;
        int firm = jobs[i].Employer;
        long expected = Town.EmployerServices!.UnsoldByFirm[firm] + orders.OutstandingByFirm[firm] * (long)RepairsPerShift;
        if (expected < RepairsPerShift && Wage(i) <= RepairPrice(firm) * (long)RepairsPerShift) return false;
        if (expected >= RepairsPerShift)
        {
            orders.InventoryFull++;
            Emit(i, "workshop_order_declined", "The workshop already had enough finished or booked soles to fill its display.");
        }
        else
        {
            orders.BelowCost++;
            Emit(i, "workshop_order_declined", "Selling this batch would pay less than the wage for my shift.");
        }
        SpendFreeMorning(i);
        return true;
    }

    private void BookWorkshopShift(int i)
    {
        if (Town.District?.Workshops is not {} orders || !IsWorkshopRole(i)) return;
        if (orders.WorkerBooked[i]) throw new InvalidOperationException("Workshop worker is already booked.");
        orders.WorkerBooked[i] = true;
        orders.OutstandingByFirm[jobs[i].Employer]++;
        orders.Bookings++;
    }

    private void CloseWorkshopOrder(int i)
    {
        if (Town.District?.Workshops is not {} orders) return;
        if (!orders.WorkerBooked[i]) throw new InvalidOperationException("Production has no matching funded order.");
        orders.WorkerBooked[i] = false;
        orders.OutstandingByFirm[jobs[i].Employer]--;
        orders.Completed++;
    }

    private void VerifyWorkshopOrders()
    {
        if (Town.District?.Workshops is not {} o) return;
        var s = Town.EmployerServices!;
        if (o.OutstandingByFirm.Length != EmployerCount || o.WorkerBooked.Length != residents.Length ||
            o.Opened < 0 || o.Opened > tick || o.OpeningProduction < 0 || o.OpeningWages < 0 || o.OpeningRevenue < 0 ||
            o.OpeningWages > s.ServicePayrollCents || o.OpeningRevenue > s.RevenueCents || o.InventoryFull < 0 ||
            o.BelowCost < 0 || o.Completed < 0 || o.Completed != s.ProductionShifts - o.OpeningProduction)
            throw new InvalidDataException("Invalid workshop order history.");
        var expected = new int[EmployerCount];
        for (int i = 0; i < residents.Length; i++)
        {
            bool ordinaryShift = IsWorkshopRole(i) && Town.HeldWage[i] > 0 && Town.TemporaryShop[i] < 0 &&
                Town.Civic!.Orders[i] == null && Town.Activity[i] is "going to work" or "working";
            if (o.WorkerBooked[i] != ordinaryShift || ordinaryShift && Town.HeldWage[i] != Wage(i))
                throw new InvalidDataException("The workshop order roster differs from funded resident appointments.");
            if (ordinaryShift) expected[jobs[i].Employer]++;
        }
        if (!expected.SequenceEqual(o.OutstandingByFirm) || o.Bookings != o.Completed + expected.Sum())
            throw new InvalidDataException("Workshop bookings disagree with worker capacity.");
    }

    private object? WorkshopOrderReport() => Town.District?.Workshops is not {} o ? null : new {
        o.Opened, o.Bookings, o.Completed, o.InventoryFull, o.BelowCost, currentBookings = o.OutstandingByFirm.Sum(),
        earnedCents = Town.EmployerServices!.RevenueCents - o.OpeningRevenue,
        wageCents = Town.EmployerServices.ServicePayrollCents - o.OpeningWages,
        unsold = Town.EmployerServices.UnsoldByFirm.Sum()
    };
}
