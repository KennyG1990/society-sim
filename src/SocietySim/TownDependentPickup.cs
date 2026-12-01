namespace Brickward.CombinedLoad;

public sealed class DependentShopVisits
{
    public long PaidVisits { get; set; }
    public long TheftVisits { get; set; }
    public long UnstaffedWithStock { get; set; }
    public long CouldPayOneShift { get; set; }
    public long MetPostingReserve { get; set; }
    public SortedDictionary<string,long> Failed { get; set; } = [];
}
public sealed class PickupAgePolicy
{
    public int Opened { get; init; }
    public bool IncludeDependents { get; init; }
    public SortedDictionary<int,DependentShopVisits> Visits { get; set; } = [];
    public SortedDictionary<string,FamilyPickupVisit> First { get; set; } = [];
    public FamilyPickupVisit? FirstUnstaffedWithStock { get; set; }
    public PickupTill? FirstUnstaffedTill { get; set; }
}
public sealed record PickupTill(long FailedVisit, int Shop, long Cash, long CommittedPayroll, int ShiftPay, int RequiredForPosting);

public sealed partial class CitySimulation
{
    public PickupAgePolicy? PickupAges => FamilyPickup?.Ages;

    public void SetPickupAges(string mode)
    {
        if (mode is not ("infant" or "dependent") || FamilyPickup is not { CanShare: true } family || hasPartialAdvance)
            throw new ArgumentException("Use --pickup-ages infant or dependent with family pickup in a settled town.");
        if (PickupAges is {} prior && prior.IncludeDependents != (mode == "dependent"))
            throw new ArgumentException("Restore the original checkpoint to change dependent pickup eligibility.");
        family.Ages ??= new() { Opened = tick, IncludeDependents = mode == "dependent" };
    }

    private static bool OlderDependentAt(CityChild c, int at) =>
        at / DayMinutes - c.Birth.Tick / DayMinutes is >= YearDays and < AdultDays;

    private bool PickupCompanionAt(CityChild c, int at) => at >= c.Birth.Tick &&
        (at / DayMinutes - c.Birth.Tick / DayMinutes < YearDays ||
         PickupAges is {} p && at >= p.Opened && OlderDependentAt(c, at));

    private bool PickupAgeEligible(CityChild c, int at) => PickupCompanionAt(c, at) &&
        (!OlderDependentAt(c, at) || PickupAges is { IncludeDependents: true });

    private static DependentShopVisits PickupVisitsFor(PickupAgePolicy policy, int id)
    {
        if (!policy.Visits.TryGetValue(id, out var visits)) policy.Visits.Add(id, visits = new());
        return visits;
    }

    private void VerifyPickupAges(FamilyPickupPolicy family, Action<FamilyPickupVisit,string> checkVisit)
    {
        if (family.Ages is not {} p) return;
        if (!family.CanShare || p.Opened < family.Opened || p.Opened > tick)
            throw new InvalidDataException("Invalid dependent pickup opening.");
        long failed = 0, unstaffed = 0;
        foreach (var (id,row) in p.Visits)
        {
            long misses = row.Failed.Values.Sum();
            if (BornResident(id) is not {} c || tick / DayMinutes - c.Birth.Tick / DayMinutes < YearDays ||
                row.PaidVisits < 0 || row.TheftVisits < 0 || row.UnstaffedWithStock < 0 || row.UnstaffedWithStock > misses ||
                row.MetPostingReserve < 0 || row.MetPostingReserve > row.CouldPayOneShift || row.CouldPayOneShift > row.UnstaffedWithStock ||
                row.PaidVisits + row.TheftVisits + misses == 0 || row.Failed.Any(v =>
                    v.Key is not ("closed" or "empty shelf" or "insufficient cash") || v.Value < 1) ||
                misses > (family.Children.GetValueOrDefault(id)?.Counts.Values.Sum() ?? 0))
                throw new InvalidDataException("Invalid dependent store visit counts.");
            failed += misses;
            unstaffed += row.UnstaffedWithStock;
        }
        if ((failed == 0) != (p.First.Count == 0) || (unstaffed == 0) != (p.FirstUnstaffedWithStock == null) ||
            (p.FirstUnstaffedTill == null) != (p.FirstUnstaffedWithStock == null))
            throw new InvalidDataException("Missing dependent visit witness.");
        void Check(FamilyPickupVisit v, string reason)
        {
            checkVisit(v, reason);
            if (BornResident(v.Child) is not {} c || !OlderDependentAt(c, v.Failure.Tick) ||
                v.Failure.Tick < p.Opened || !p.Visits.ContainsKey(c.Id))
                throw new InvalidDataException("Dependent pickup witness outside its policy period.");
        }
        foreach (var (reason, visit) in p.First) Check(visit, reason);
        if (p.FirstUnstaffedWithStock is {} first)
        {
            Check(first, first.Outcome);
            if (first.Outcome is not ("expired slots" or "no prepared slots today") || first.BackroomBefore <= first.Reserved)
                throw new InvalidDataException("Unstaffed pickup had no freely available stock.");
            var till = p.FirstUnstaffedTill!;
            if (till.FailedVisit != first.Failure.Id || till.Shop != first.Shop || till.CommittedPayroll < 0 ||
                till.Cash < till.CommittedPayroll || till.ShiftPay != OpeningPay || till.RequiredForPosting != 2 * OpeningPay)
                throw new InvalidDataException("Pickup staffing observation lacks a reconciled till.");
        }
    }
}
