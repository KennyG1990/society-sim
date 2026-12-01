namespace Brickward.CombinedLoad;

public sealed record DistrictCensus(int Id, MapArea Area, int HomeResidents, int PresentResidents,
    int Travelling, int Working, int ProvidingCare, int ReceivingCare, int Hungry, int AssignedJobs,
    int Shops, long FoodOnShelves, IReadOnlyList<TownActor> Sample);

public sealed record CityCensusReport(int Schema, int Tick, int Population, int HomeTotal,
    int PresentTotal, int AssignedJobTotal, int ShopTotal, bool Reconciled, IReadOnlyList<DistrictCensus> Districts);

public sealed partial class CitySimulation
{
    public const int DistrictCount = 16;
    private const int DistrictsAcross = 4;
    private const int DistrictSide = Roads.Size / DistrictsAcross;
    private const int SamplesPerDistrict = 4;

    public int[] ShopTiles() => (int[])shops.Clone();

    public static int DistrictOfTile(int node)
    {
        if ((uint)node >= Roads.Size * Roads.Size) throw new ArgumentOutOfRangeException(nameof(node));
        return node % Roads.Size / DistrictSide + node / Roads.Size / DistrictSide * DistrictsAcross;
    }

    private sealed class DistrictTotals
    {
        public int Home, Present, Trips, Work, GiveCare, GetCare, Hungry, Jobs, Shops, Samples;
        public long Food;
    }

    // Compute on the simulation owner at a closed minute. People in transit count at
    // their last confirmed tile. Individual private facts never enter the public sample.
    public CityCensusReport CityCensus()
    {
        if (Town is null || hasPartialAdvance)
            throw new InvalidOperationException("A city census requires a complete town update.");
        var totals = Enumerable.Range(0, DistrictCount).Select(_ => new DistrictTotals()).ToArray();
        var sampleIds = new List<int>(DistrictCount * SamplesPerDistrict);
        // Rotate the start of the scan without touching the town RNG or changing attention.
        int start = (int)((long)(tick / 5) * (DistrictCount * SamplesPerDistrict) % residents.Length);
        for (int j = 0; j < residents.Length; j++)
        {
            int i = (start + j) % residents.Length;
            var p = residents[i];
            totals[DistrictOfTile(p.Home)].Home++;
            // The base job slot is assigned geographically even when no shift is worked.
            totals[DistrictOfTile(p.Work)].Jobs++;
            var here = totals[DistrictOfTile(p.Place)];
            here.Present++;
            if (Town.Destination[i] >= 0) here.Trips++;
            switch (Town.Activity[i])
            {
                case "working": here.Work++; break;
                case "providing care": here.GiveCare++; break;
                case NeighborCare: case CaringForInfant: case HomeCoverage: here.GiveCare++; break;
                case "receiving care": here.GetCare++; break;
            }
            if (p.Hunger >= 55) here.Hungry++; // Same threshold as the resident's meal intention.
            if (here.Samples < SamplesPerDistrict)
            {
                sampleIds.Add(p.Id);
                here.Samples++;
            }
        }
        if (Families is {} f)
            foreach (var child in f.Children)
            {
                if (IsDeceased(child.Id)) continue;
                totals[DistrictOfTile(ChildHome(child))].Home++;
                var here = totals[DistrictOfTile(ChildPlace(child))];
                here.Present++;
                if (child.Active != null) here.GetCare++;
                else if (Town.Destination[child.With - 1] >= 0) here.Trips++;
                if (child.Hunger >= 55) here.Hungry++;
                if (here.Samples < SamplesPerDistrict) { sampleIds.Add(child.Id); here.Samples++; }
            }
        for (int s = 0; s < shops.Length; s++)
        {
            var district = totals[DistrictOfTile(shops[s])];
            district.Shops++;
            district.Food += shopStock[s];
        }
        var samples = Frame(sampleIds).Residents.ToLookup(p => DistrictOfTile(p.LastConfirmedPlace.Node));
        var districts = new DistrictCensus[DistrictCount];
        for (int i = 0; i < districts.Length; i++)
        {
            var t = totals[i];
            var area = new MapArea(i % DistrictsAcross * DistrictSide, i / DistrictsAcross * DistrictSide, DistrictSide, DistrictSide);
            districts[i] = new(i, area, t.Home, t.Present, t.Trips, t.Work, t.GiveCare, t.GetCare,
                t.Hungry, t.Jobs, t.Shops, t.Food, Array.AsReadOnly(samples[i].ToArray()));
        }
        int homes = districts.Sum(d => d.HomeResidents), present = districts.Sum(d => d.PresentResidents);
        int assignments = districts.Sum(d => d.AssignedJobs), stores = districts.Sum(d => d.Shops);
        bool reconciled = homes == TownPopulation && present == homes && assignments == jobs.Length &&
                          stores == shops.Length && districts.Sum(d => d.FoodOnShelves) == shopStock.Sum() &&
                          districts.All(d => d.Travelling + d.Working + d.ProvidingCare + d.ReceivingCare <= d.PresentResidents);
        if (!reconciled) throw new InvalidDataException("Public census disagrees with the town roster or food ledger.");
        return new(1, tick, TownPopulation, homes, present, assignments, stores, true, Array.AsReadOnly(districts));
    }
}
