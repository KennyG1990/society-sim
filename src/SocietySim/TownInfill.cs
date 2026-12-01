namespace Brickward.CombinedLoad;

// A door survives vacancy: its identity and street address never change.
public sealed record DwellingDoor(int Id, int Tile, int FoundingHousehold, int Occupant, int ProjectId);
public sealed class InfillRegistry
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool MixedSites { get; set; }
    public DwellingDoor[] FoundingDoors { get; set; } = [];
    public SortedDictionary<int,DwellingDoor> AddedDoors { get; set; } = [];
    public int[] LegalDoors { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const int InfillProjectsPerWard = 1;
    private InfillRegistry? Infill => HousingPlan?.Infill;
    private bool MixedHousing => Infill?.MixedSites == true;
    private bool ExistingBuilding(HousingParcel site) => Infill != null && (!MixedHousing || site.InfillSite);

    // Every legal household starts in its own dwelling, although many can share a street node.
    public void EnableInfill(bool keepVacantLots = false)
    {
        EnableParcelDevelopment(keepVacantLots);
        var units = new List<DwellingDoor>();
        for (int i = 0; i < residents.Length; i++)
        {
            int owner = i+1, partner = Town.Social!.PartnerId[i];
            if (partner > 0 && partner < owner) continue;
            units.Add(new DwellingDoor(owner, residents[i].Home, owner, owner, 0));
        }
        var registry = new InfillRegistry { FoundingDoors = units.ToArray(), LegalDoors = new int[DistrictCount], MixedSites = keepVacantLots };
        HousingPlan!.Infill = registry;
        var existing = InfillSites(registry).Select(tile => new HousingParcel { Tile = tile, InfillSite = keepVacantLots }).ToArray();
        HousingPlan.Sites = keepVacantLots ? HousingPlan.Sites.Concat(existing).ToArray() : existing;
        foreach (var p in existing) registry.LegalDoors[DistrictOfTile(p.Tile)] = FoundingDoorsAt(p.Tile);
    }

    private IEnumerable<int> InfillSites(InfillRegistry registry)
    {
        var reserved = residents.Select(p => p.Work).Concat(shops).Concat(Town.District!.Freight.FarmTiles)
            .Concat(Town.Culture!.Venue).ToHashSet();
        // Each ward nominates its largest wholly residential building. This is a real parcel
        // with current tenants, not a synthetic vacancy or an entitlement to new construction.
        return registry.FoundingDoors.GroupBy(d => d.Tile).Where(g => !reserved.Contains(g.Key))
            .GroupBy(g => DistrictOfTile(g.Key)).OrderBy(g => g.Key)
            .Select(g => g.OrderByDescending(building => building.Count()).ThenBy(building => building.Key).First().Key);
    }

    private int FoundingDoorsAt(int tile) => Infill!.FoundingDoors.Count(d => d.Tile == tile);
    private int ProjectDoor(HousingParcel site) => checked(residents.Length + ProjectId(site));
    private int ProjectId(HousingParcel site) => 1 + DistrictOfTile(site.Tile) + (ExistingBuilding(site) ? 0 : DistrictCount);

    private void ZoneInfill(HousingParcel site, bool residential)
    {
        if (Infill is not {} r || !ExistingBuilding(site)) return;
        int baseline = FoundingDoorsAt(site.Tile);
        // A funded permit vests even if the ward later stops accepting applications.
        r.LegalDoors[DistrictOfTile(site.Tile)] = baseline + (residential || site.BuyerId != 0 ? InfillProjectsPerWard : 0);
    }

    private void OpenInfillDoor(HousingParcel site)
    {
        if (Infill is not {} r) return;
        int door = ProjectDoor(site), ward = DistrictOfTile(site.Tile);
        if (ExistingBuilding(site) && r.LegalDoors[ward] <= FoundingDoorsAt(site.Tile) || r.AddedDoors.ContainsKey(door))
            throw new InvalidOperationException("Structural completion requires a separate legal dwelling slot.");
        r.AddedDoors.Add(door, new DwellingDoor(door, site.Tile, 0, 0, ProjectId(site)));
    }

    private void TransferDoor(HousingParcel site)
    {
        if (Infill is not {} r) return;
        int doorId = ProjectDoor(site);
        var next = r.AddedDoors[doorId];
        int oldIndex = Array.FindIndex(r.FoundingDoors, d => d.Id == site.BuyerId);
        if (oldIndex < 0) throw new InvalidDataException("The household has no prior door.");
        var old = r.FoundingDoors[oldIndex];
        if (next.Occupant != 0 || old.Occupant != site.BuyerId || old.Tile != site.Origin)
            throw new InvalidDataException("A move requires the named household's previous door and one vacant new door.");
        r.FoundingDoors[oldIndex] = old with { Occupant = 0 };
        r.AddedDoors[doorId] = next with { Occupant = site.BuyerId };
    }

    private void VerifyInfill()
    {
        if (Infill is not {} r) return;
        if (r.FoundingDoors == null || r.AddedDoors == null || r.LegalDoors?.Length != DistrictCount)
            throw new InvalidDataException("Invalid dwelling registry.");
        var owners = new HashSet<int>();
        int index = 0;
        for (int i = 0; i < residents.Length; i++)
        {
            int id = i+1, partner = Town.Social!.PartnerId[i];
            if (partner > 0 && partner < id) continue;
            if (index >= r.FoundingDoors.Length) throw new InvalidDataException("Founding household has no door.");
            var door = r.FoundingDoors[index++];
            var moved = HousingPlan!.Sites.FirstOrDefault(p => p.BuyerId == id && p.DeedTick >= 0);
            int expectedAddress = moved?.Origin ?? residents[i].Home;
            if (door.Id != id || door.FoundingHousehold != id || door.ProjectId != 0 || door.Tile != expectedAddress
                || door.Occupant != (moved == null ? id : 0))
                throw new InvalidDataException("The stable founding door and household history disagree.");
            if (door.Occupant > 0) owners.Add(door.Occupant);
        }
        var proposals = HousingPlan!.Sites;
        if (index != r.FoundingDoors.Length || !proposals.Where(ExistingBuilding).Select(p => p.Tile).SequenceEqual(InfillSites(r))
            || proposals.Select(ProjectId).Distinct().Count() != proposals.Length)
            throw new InvalidDataException("The infill nomination must use actual original buildings.");
        int[] legal = new int[DistrictCount];
        int built = 0;
        foreach (var site in HousingPlan.Sites)
        {
            int district = DistrictOfTile(site.Tile), baseline = FoundingDoorsAt(site.Tile);
            if (ExistingBuilding(site)) legal[district] = baseline + (site.Residential || site.BuyerId != 0 ? InfillProjectsPerWard : 0);
            if (site.BuiltTick < 0) continue;
            built++;
            int id = ProjectDoor(site), occupant = site.DeedTick < 0 ? 0 : site.BuyerId;
            if (!r.AddedDoors.TryGetValue(id, out var door) || door != new DwellingDoor(id,site.Tile,0,occupant,ProjectId(site))
                || occupant > 0 && (!owners.Add(occupant) || residents[occupant-1].Home != site.Tile))
                throw new InvalidDataException("The completed project produced a duplicate or misallocated door.");
        }
        if (r.AddedDoors.Count != built || owners.Count != r.FoundingDoors.Length || !legal.SequenceEqual(r.LegalDoors))
            throw new InvalidDataException("Door occupants or legal density exceed the finite registry.");
    }

    public object? InfillReport() => Infill is not {} r ? null : new {
        foundingDoors = r.FoundingDoors.Length, addedDoors = r.AddedDoors.Count,
        vacantFoundingDoors = r.FoundingDoors.Count(d => d.Occupant == 0), vacantNewDoors = r.AddedDoors.Values.Count(d => d.Occupant == 0),
        greenfield = HousingPlan!.Sites.Where(p => !ExistingBuilding(p)).Select(p => new {
            ward = DistrictOfTile(p.Tile), p.Tile, legalDoors = p.Residential || p.BuyerId != 0 ? 1 : 0, projectId = p.BuyerId == 0 ? 0 : ProjectId(p),
            household = p.BuyerId, p.PermitTick, p.BuiltTick, p.DeedTick, door = r.AddedDoors.GetValueOrDefault(ProjectDoor(p))
        }),
        wards = HousingPlan.Sites.Where(ExistingBuilding).Select(s => new {
            ward = DistrictOfTile(s.Tile), s.Tile, existingDoors = FoundingDoorsAt(s.Tile), legalDoors = r.LegalDoors[DistrictOfTile(s.Tile)],
            permit = s.PermitTick, projectId = s.BuyerId == 0 ? 0 : ProjectId(s), oldDoorId = s.BuyerId,
            door = r.AddedDoors.GetValueOrDefault(ProjectDoor(s)), coResidents = r.FoundingDoors.Where(d=>d.Tile==s.Tile && d.Occupant>0).Select(d=>d.Id).Take(4)
        })
    };
}
