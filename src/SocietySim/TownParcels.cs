namespace Brickward.CombinedLoad;

// Each ward can release one surveyed vacant site in this first development phase.
// A deed is an address. Physical arrival at that address is recorded separately.
public sealed class HousingParcel
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool InfillSite { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int BuildingDelta { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long DeedReceipt { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CareMoveReason? CareReason { get; set; }
    public int Tile { get; set; }
    public bool Residential { get; set; }
    public int BuyerId { get; set; }
    public int PartnerId { get; set; }
    public int Origin { get; set; } = -1;
    public int NeighborsAtPermit { get; set; }
    public int OriginalTravel { get; set; }
    public int ProspectiveTravel { get; set; }
    public long BuyerCashBefore { get; set; }
    public int PermitTick { get; set; } = -1;
    public long PermitReceipt { get; set; }
    public int BuilderId { get; set; }
    public int AwardTick { get; set; } = -1;
    public int OnsiteTick { get; set; } = -1;
    public int BuiltTick { get; set; } = -1;
    public long WageReceipt { get; set; }
    public int DeedTick { get; set; } = -1;
    public bool AddedOccupiedBuilding { get; set; }
    public int BuyerArrival { get; set; } = -1;
    public int PartnerArrival { get; set; } = -1;
}

public sealed class HousingDevelopment
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InfillRegistry? Infill { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CareHousing? Care { get; set; }
    public HousingParcel[] Sites { get; set; } = [];
    public int NextApplicant { get; set; }
    public long Escrow { get; set; }
    public long BuyerPaid { get; set; }
    public long ContractorReceipts { get; set; }
    public long GrossBuilderWages { get; set; }
}

public sealed partial class CitySimulation
{
    private const int BuildMinutes = 180, BuildRate = 1500, BuildWage = BuildMinutes * BuildRate / 60;
    private const int BuildQuote = BuildWage + 600;
    private const int MinimumSavings = 1500, AccessImprovement = 6, CrowdingThreshold = 4;
    private int[]? housingResidentsAt;
    private int[][]? buildersByWard;
    private HousingParcel?[]? housingSitesByTile;
    private HousingDevelopment? HousingPlan => Town?.District?.Housing;

    private int[] CensusHomeCounts()
    {
        if (housingResidentsAt != null) return housingResidentsAt;
        housingResidentsAt = new int[Roads.Size * Roads.Size];
        foreach (var p in residents) housingResidentsAt[p.Home]++;
        if (Families is {} f) foreach (var child in f.Children.Where(c => !IsDeceased(c.Id))) housingResidentsAt[ChildHome(child)]++;
        return housingResidentsAt;
    }

    public void EnableParcelDevelopment(bool residential)
    {
        if (Town?.District == null || Town.Social == null || tick != 0 || hasPartialAdvance || HousingPlan != null)
            throw new InvalidOperationException("Land must be surveyed once at the founding district census.");
        var occupied = residents.Select(p => p.Home).Concat(residents.Select(p => p.Work))
            .Concat(shops).Concat(Town.District.Freight.FarmTiles).Concat(Town.Culture!.Venue).ToHashSet();
        Town.District.Housing = new HousingDevelopment {
            Sites = SurveyHousingSites(occupied).Select(tile => new HousingParcel { Tile = tile, Residential = residential }).ToArray()
        };
    }

    private static IEnumerable<int> SurveyHousingSites(HashSet<int> occupied)
    {
        // One site per ward nearest its center; ties use the existing road-node identity.
        return Enumerable.Range(0, Roads.Size * Roads.Size).Where(i => !occupied.Contains(i))
            .GroupBy(DistrictOfTile).OrderBy(g => g.Key)
            .Select(g => g.OrderBy(i => Math.Abs(i % Roads.Size % DistrictSide - DistrictSide / 2)
                + Math.Abs(i / Roads.Size % DistrictSide - DistrictSide / 2)).ThenBy(i => i).First());
    }

    private int HouseholdTravel(int home, int buyer, int partnerId) =>
        roads.Find(home, residents[buyer].Work) + (partnerId > 0 ? roads.Find(home, residents[partnerId - 1].Work) : 0);

    private bool HasBuildingCrew(int ward, int buyer, int partner)
    {
        if (buildersByWard == null)
        {
            var list = Enumerable.Range(0, residents.Length).Where(i => HouseholdRole(i) == 7)
                .ToLookup(i => DistrictOfTile(residents[i].Work), i => i + 1);
            buildersByWard = Enumerable.Range(0, DistrictCount).Select(d => list[d].ToArray()).ToArray();
        }
        return buildersByWard[ward].Any(id => id != buyer && id != partner);
    }

    // Sharing preference and hunger-to-ask are seeded traits. A deed changes address,
    // so use the birth census address for this existing seed after a household moves.
    private int PersonalSeedHome(int i)
    {
        int home = residents[i].Home;
        if (HousingPlan is not {} h) return home;
        if (housingSitesByTile == null)
        {
            housingSitesByTile = new HousingParcel?[Roads.Size * Roads.Size];
            foreach (var p in h.Sites) housingSitesByTile[p.Tile] = p;
        }
        var site = housingSitesByTile[home];
        return site?.DeedTick >= 0 && (site.BuyerId == i + 1 || site.PartnerId == i + 1) ? site.Origin : home;
    }

    private const int DailyApplicationWindow = 128;

    private (HousingParcel? Parcel,int Neighbors,int Before,int After,CareMoveReason? Care) HousingChoice(int i,int[] occupancy,int allowTile = -1)
    {
        var h = HousingPlan!;
        var resident = residents[i];
        int partner = Town.Social!.PartnerId[i];
        int ward = DistrictOfTile(resident.Home);
        if (partner > 0 && partner < resident.Id || resident.Cash < BuildQuote + MinimumSavings ||
            h.Sites.Any(p => p.BuyerId == resident.Id) || !HasBuildingCrew(ward,resident.Id,partner))
            return default;
        int neighbors = occupancy[resident.Home] - (partner == 0 ? 1 : 2);
        int before = -1, after = int.MaxValue;
        HousingParcel? parcel = null;
        CareMoveReason? reason = null;
        foreach (var candidate in h.Sites)
        {
            if ((!candidate.Residential && candidate.Tile != allowTile) || candidate.BuyerId != 0 ||
                DistrictOfTile(candidate.Tile) != ward || candidate.Tile == resident.Home) continue;
            if (ExistingBuilding(candidate) && h.Sites.Any(s => s.DeedTick >= 0 && s.Origin == candidate.Tile)) continue;
            if (before < 0) before = HouseholdTravel(resident.Home,i,partner);
            int travel = HouseholdTravel(candidate.Tile,i,partner);
            var care = CareReason(i, candidate.Tile);
            if (care == null && before - travel < AccessImprovement && (Infill != null || neighbors < CrowdingThreshold || travel > before)) continue;
            // A household with two missed care opportunities first considers homes that make care reachable.
            if (care != null && reason == null || (care == null) == (reason == null) && travel < after)
            {
                parcel = candidate;
                after = travel;
                reason = care;
            }
        }
        return (parcel,neighbors,before,after,reason);
    }

    public object HousingDemand()
    {
        var h = HousingPlan ?? throw new InvalidOperationException("Housing demand needs surveyed district parcels.");
        int window = Math.Min(residents.Length,DailyApplicationWindow);
        int[] occupancy = CensusHomeCounts();
        var sites = h.Sites.Select(site => {
            int ward = DistrictOfTile(site.Tile), interested = 0;
            if (site.BuyerId == 0)
                for (int offset=0; offset<window; offset++)
                {
                    int i = (h.NextApplicant+offset) % residents.Length;
                    if (DistrictOfTile(residents[i].Home) == ward && HousingChoice(i,occupancy,site.Tile).Parcel == site) interested++;
                }
            return new { site.Tile,ward,infill=ExistingBuilding(site),site.Residential,committed=site.BuyerId>0,interestedIfZoned=interested };
        }).ToArray();
        return new { tick,applicationResidents=window,permitCents=BuildQuote,minimumSavingsCents=MinimumSavings,sites };
    }

    private void OpenParcelApplications()
    {
        if (HousingPlan is not {} h || !h.Sites.Any(p => p.Residential && p.BuyerId == 0)) return;
        int[] occupancy = CensusHomeCounts();
        for (int count = 0; count < Math.Min(residents.Length, DailyApplicationWindow); count++)
        {
            int i = h.NextApplicant;
            h.NextApplicant = (i + 1) % residents.Length;
            int partner = Town.Social!.PartnerId[i];
            var resident = residents[i];
            var (parcel,neighbors,before,after,reason) = HousingChoice(i,occupancy);
            if (parcel == null) continue;
            parcel.CareReason = reason;
            parcel.BuyerId = resident.Id;
            parcel.PartnerId = partner;
            parcel.BuyerCashBefore = resident.Cash;
            parcel.Origin = resident.Home;
            parcel.NeighborsAtPermit = neighbors;
            parcel.OriginalTravel = before;
            parcel.ProspectiveTravel = after;
            parcel.PermitTick = tick;
            residents[i] = resident with { Cash = resident.Cash - BuildQuote };
            h.Escrow += BuildQuote;
            h.BuyerPaid += BuildQuote;
            Emit(i, "housing_permit", $"I funded a residential permit for parcel {parcel.Tile}. Our work trips total {before} minutes from here and {after} there. We currently share our building with {neighbors} others.");
            parcel.PermitReceipt = residents[i].LastEventId;
            if (reason != null) Emit(i, "care_housing_choice", $"After two missed visits, I chose a home where resident {reason.History.Latest.Sitter} could reach us in {reason.EstimatedMinutes} minutes.");
        }
    }

    private bool TryParcelBuild(int i)
    {
        if (HousingPlan is not {} h || HouseholdRole(i) != 7 || Town.HeldWage[i] != 0
            || Town.Civic!.Orders[i] != null || Town.TemporaryShop[i] >= 0) return false;
        int district = DistrictOfTile(residents[i].Work), id = i + 1;
        var parcel = h.Sites.FirstOrDefault(p => p.BuyerId > 0 && p.BuilderId == 0 && DistrictOfTile(p.Tile) == district
            && p.BuyerId != id && p.PartnerId != id);
        if (parcel == null) return false;
        int firm = jobs[i].Employer;
        h.Escrow -= BuildQuote;
        h.ContractorReceipts += BuildQuote;
        employerCash[firm] += BuildQuote;
        Town.ReservedPayroll[firm] += BuildWage;
        Town.HeldWage[i] = BuildWage;
        parcel.BuilderId = id;
        parcel.AwardTick = tick;
        Emit(i, "building_contract", $"My employer received {BuildQuote} cents for parcel {parcel.Tile} and reserved my {BuildWage}-cent shift.");
        BeginTrip(i, parcel.Tile, ActionKind.ParcelSite, "I am travelling to the permitted building site.");
        return true;
    }

    private HousingParcel? BuilderParcel(int i) =>
        HousingPlan?.Sites.FirstOrDefault(p => p.BuilderId == i + 1 && p.BuiltTick < 0);

    private (string,int) ParcelSchedule(string kind, int i)
    {
        var p = BuilderParcel(i) ?? throw new InvalidDataException("Building appointment has no active contract.");
        return kind switch {
            "ParcelSite" when p.OnsiteTick < 0 => ("travelling to building site", p.Tile),
            "ParcelFinish" when p.OnsiteTick >= 0 => ("building housing", -1),
            _ => throw new InvalidDataException("Building appointment disagrees with site attendance.")
        };
    }

    private bool RunParcelBuild(ScheduledAction action)
    {
        if (action.Kind is not (ActionKind.ParcelSite or ActionKind.ParcelFinish)) return false;
        int i = action.Index;
        var p = BuilderParcel(i) ?? throw new InvalidDataException("Missing permitted building site.");
        if (action.Kind == ActionKind.ParcelSite)
        {
            EndTrip(i, p.Tile, "I arrived at the permitted site to build the dwelling.");
            p.OnsiteTick = tick;
            Enqueue(ActionKind.ParcelFinish, i, checked(tick + BuildMinutes));
            return true;
        }
        if (p.OnsiteTick < 0 || tick != p.OnsiteTick + BuildMinutes || residents[i].Place != p.Tile || Town.HeldWage[i] != BuildWage)
            throw new InvalidOperationException("Completion requires elapsed construction time and the funded builder on site.");
        PayShift(i, jobs[i] with { DurationMinutes = BuildMinutes, WagePerHour = BuildRate }, worksite: p.Tile);
        p.WageReceipt = residents[i].LastEventId;
        CivicAfterWage(i, BuildWage);
        Town.HeldWage[i] = 0;
        Town.ReservedPayroll[jobs[i].Employer] -= BuildWage;
        HousingPlan!.GrossBuilderWages += BuildWage;
        p.BuiltTick = tick;
        OpenInfillDoor(p);
        Emit(i, "home_completed", $"I completed the dwelling at {p.Tile} for resident {p.BuyerId}.");
        StartShopping(i);
        return true;
    }

    // Called at the grocer after the current resident's arrival and before their home trip is booked.
    private void TryRegisterParcelHome(int i)
    {
        if (HousingPlan is not {} h) return;
        var p = h.Sites.FirstOrDefault(p => p.BuiltTick >= 0 && p.DeedTick < 0 && (p.BuyerId == i + 1 || p.PartnerId == i + 1));
        if (p == null) return;
        bool AwayAndAvailable(int id)
        {
            int person = id - 1;
            return residents[person].Home == p.Origin && residents[person].Place != p.Origin && !HasPendingRepairAtHome(id)
                && (Town.Activity[person] is ("working" or "going to work" or "going shopping" or "building housing" or "travelling to building site")
                    || person == i && Town.Activity[person] == WaitingForShop && Town.NextDue[person] == tick)
                && !(Town.PlayerFor == id && Town.PlayerDay == tick / DayMinutes && tick % DayMinutes < CareEnd);
        }
        if (!AwayAndAvailable(p.BuyerId) || p.PartnerId > 0 && !AwayAndAvailable(p.PartnerId)) return;
        int size = (p.PartnerId > 0 ? 2 : 1) + (ChildOf(p.BuyerId) != null ? 1 : 0);
        int[] counts = CensusHomeCounts();
        if (!ExistingBuilding(p) && counts[p.Tile] != 0 || counts[p.Origin] < size) throw new InvalidOperationException("Parcel cannot receive this household.");
        TransferDoor(p);
        int occupancyDelta = (counts[p.Tile] == 0 ? 1 : 0) - (counts[p.Origin] == size ? 1 : 0);
        counts[p.Origin] -= size;
        counts[p.Tile] += size;
        p.AddedOccupiedBuilding = occupancyDelta > 0;
        if (MixedHousing) p.BuildingDelta = occupancyDelta;
        Town.Civic!.Districts[DistrictOfTile(p.Tile)].OccupiedHomeTiles += occupancyDelta;
        p.DeedTick = tick;
        void Deed(int id)
        {
            residents[id-1] = residents[id-1] with { Home = p.Tile };
            Emit(id-1, "home_deed", $"My new address is {p.Tile}. My next return trip will take me there.");
        }
        Deed(p.BuyerId);
        if (MixedHousing) p.DeedReceipt = residents[p.BuyerId-1].LastEventId;
        if (p.PartnerId > 0) Deed(p.PartnerId);
    }

    private void RecordParcelArrival(int i)
    {
        if (HousingPlan is not {} h) return;
        var p = h.Sites.FirstOrDefault(p => p.DeedTick >= 0 &&
            (p.BuyerId == i + 1 && p.BuyerArrival < 0 || p.PartnerId == i + 1 && p.PartnerArrival < 0));
        if (p == null) return;
        if (residents[i].Place != p.Tile || residents[i].Home != p.Tile)
            throw new InvalidDataException("Housing move requires an actual trip to the registered address.");
        if (p.BuyerId == i + 1) p.BuyerArrival = tick; else p.PartnerArrival = tick;
        Emit(i, "moved_home", $"I reached my new home on parcel {p.Tile}.");
    }

    // Civic wear originally projected all previous openings using today's building count.
    // At most one new building per ward: reconstruct prior openings with the actual earlier load.
    private long ParcelWearCorrection(int ward, long currentLoad)
    {
        if (HousingPlan is not {} h) return 0;
        long correction = 0;
        foreach (var p in h.Sites.Where(p => p.DeedTick >= 0 && DistrictOfTile(p.Tile) == ward).OrderByDescending(p => p.DeedReceipt))
        {
            int delta = MixedHousing ? p.BuildingDelta : p.AddedOccupiedBuilding ? 1 : Infill != null && CensusHomeCounts()[p.Origin] == 0 ? -1 : 0;
            long openings = LastMunicipalOpening(p.DeedTick) + 1L;
            correction += openings * (currentLoad - delta) / 12 - openings * currentLoad / 12;
            currentLoad -= delta;
        }
        return correction;
    }
}
