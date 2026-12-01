namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    public void ZoneHousing(int ward, bool residential, bool? existing = null)
    {
        if (HousingPlan == null || (uint)ward >= DistrictCount || hasPartialAdvance)
            throw new ArgumentException("Select a surveyed ward at a completed minute.");
        bool selectExisting = existing ?? (Infill != null);
        var p = HousingPlan.Sites.SingleOrDefault(p => DistrictOfTile(p.Tile) == ward && ExistingBuilding(p) == selectExisting)
            ?? throw new InvalidOperationException("No surveyed housing site of that type exists in this ward.");
        SetParcelZoning(p, residential);
    }

    public void ZoneHousingAt(int tile, bool residential)
    {
        if (HousingPlan == null || (uint)tile >= Roads.Size * Roads.Size || hasPartialAdvance)
            throw new ArgumentException("Select a surveyed housing tile at a completed minute.");
        var parcel = HousingPlan.Sites.SingleOrDefault(site => site.Tile == tile)
            ?? throw new InvalidOperationException("There is no surveyed housing parcel at this tile.");
        SetParcelZoning(parcel, residential);
    }

    private void SetParcelZoning(HousingParcel parcel, bool residential)
    {
        parcel.Residential = residential; // Issued permits and deposits survive subsequent changes.
        ZoneInfill(parcel, residential);
    }

    private void CheckParcelAppointment(string kind, int i)
    {
        if ((BuilderParcel(i) != null) != (kind is "ParcelSite" or "ParcelFinish"))
            throw new InvalidDataException("A building worker must have exactly one construction appointment.");
    }

    private void VerifyParcels()
    {
        if (HousingPlan is not {} h) return;
        if (Town.Social == null || Town.District == null || h.Sites == null || h.Sites.Length > (MixedHousing ? 2 * DistrictCount : DistrictCount)
            || h.NextApplicant < 0 || h.NextApplicant >= residents.Length)
            throw new InvalidDataException("Invalid parcel survey or application queue.");
        int[] occupancy = new int[Roads.Size * Roads.Size];
        foreach (var person in residents) occupancy[person.Home]++;
        int[] founding = (int[])occupancy.Clone();
        var buyers = new HashSet<int>();
        var historicalRoads = new Roads();
        long paid = 0, awarded = 0, wages = 0;
        foreach (var p in h.Sites)
        {
            if (p == null || p.CareReason != null && (h.Care == null || p.PermitTick < 0) || (uint)p.Tile >= occupancy.Length || p.PermitTick < -1 || p.PermitTick > tick
                || !MixedHousing && (p.InfillSite || p.BuildingDelta != 0 || p.DeedReceipt != 0)
                || MixedHousing && ((p.DeedTick >= 0) != (p.DeedReceipt > 0) || p.DeedReceipt > eventId
                    || p.BuildingDelta is < -1 or > 1 || p.DeedTick < 0 && p.BuildingDelta != 0)
                || p.AwardTick < -1 || p.AwardTick > tick || p.OnsiteTick < -1 || p.OnsiteTick > tick
                || p.BuiltTick < -1 || p.BuiltTick > tick || p.DeedTick < -1 || p.DeedTick > tick
                || p.BuyerArrival < -1 || p.BuyerArrival > tick || p.PartnerArrival < -1 || p.PartnerArrival > tick
                || (p.PermitTick >= 0) != (p.BuyerId > 0) || (p.AwardTick >= 0) != (p.BuilderId > 0)
                || p.OnsiteTick >= 0 && p.AwardTick < 0 || p.BuiltTick >= 0 && p.OnsiteTick < 0
                || p.DeedTick >= 0 && p.BuiltTick < 0 || p.DeedTick < 0 && (p.AddedOccupiedBuilding || p.BuyerArrival >= 0 || p.PartnerArrival >= 0)
                || (p.BuiltTick >= 0) != (p.WageReceipt > 0))
                throw new InvalidDataException("The parcel development timeline is invalid.");
            if (p.PermitTick < 0)
            {
                if (p.BuyerId != 0 || p.PartnerId != 0 || p.BuilderId != 0 || p.AwardTick >= 0
                    || p.Origin != -1 || p.PermitReceipt != 0 || p.BuyerCashBefore != 0 || !ExistingBuilding(p) && occupancy[p.Tile] > 0)
                    throw new InvalidDataException("An unpermitted site must be vacant and unfunded.");
                continue;
            }
            if (p.BuyerId < 1 || p.BuyerId > residents.Length || p.PartnerId != Town.Social.PartnerId[p.BuyerId - 1]
                || (p.PartnerId > 0 && p.PartnerId <= p.BuyerId) || !buyers.Add(p.BuyerId)
                || p.PartnerId > 0 && !buyers.Add(p.PartnerId) || (uint)p.Origin >= occupancy.Length
                || p.Tile == p.Origin || DistrictOfTile(p.Origin) != DistrictOfTile(p.Tile)
                || p.PermitReceipt <= 0 || p.PermitReceipt > residents[p.BuyerId-1].LastEventId
                || p.BuyerCashBefore < BuildQuote + MinimumSavings || p.NeighborsAtPermit < 0
                || p.OriginalTravel <= 0 || p.ProspectiveTravel <= 0 || p.CareReason == null && p.OriginalTravel - p.ProspectiveTravel < AccessImprovement
                    && (Infill != null || p.NeighborsAtPermit < CrowdingThreshold || p.ProspectiveTravel > p.OriginalTravel))
                throw new InvalidDataException("The permit must belong to a motivated, funded census household.");
            int address = p.DeedTick < 0 ? p.Origin : p.Tile;
            int size = p.PartnerId == 0 ? 1 : 2;
            historicalRoads.CenterBridgeClosed = p.PermitTick >= FirstRoadClosure && p.PermitTick < RoadReopening;
            int TravelAtPermit(int from) => historicalRoads.Find(from, residents[p.BuyerId - 1].Work)
                + (p.PartnerId > 0 ? historicalRoads.Find(from, residents[p.PartnerId - 1].Work) : 0);
            if (p.OriginalTravel != TravelAtPermit(p.Origin) || p.ProspectiveTravel != TravelAtPermit(p.Tile)
                || !HasBuildingCrew(DistrictOfTile(p.Tile), p.BuyerId, p.PartnerId))
                throw new InvalidDataException("The permit's commute estimate and available crew must match its census and roads.");
            if (residents[p.BuyerId-1].Home != address || p.PartnerId > 0 && residents[p.PartnerId-1].Home != address
                || !ExistingBuilding(p) && occupancy[p.Tile] != (p.DeedTick < 0 ? 0 : size))
                throw new InvalidDataException("The title and authoritative household addresses disagree.");
            paid += BuildQuote;
            if (p.BuilderId > 0)
            {
                int wi = p.BuilderId - 1;
                if ((uint)wi >= residents.Length || HouseholdRole(wi) != 7 || DistrictOfTile(residents[wi].Work) != DistrictOfTile(p.Tile)
                    || p.BuilderId == p.BuyerId || p.BuilderId == p.PartnerId || p.AwardTick < p.PermitTick
                    || p.OnsiteTick >= 0 && p.OnsiteTick <= p.AwardTick
                    || p.BuiltTick >= 0 && (p.BuiltTick != p.OnsiteTick + BuildMinutes || p.WageReceipt > residents[wi].LastEventId))
                    throw new InvalidDataException("Construction requires a local worker, real attendance and paid hours.");
                awarded += BuildQuote;
                if (p.BuiltTick < 0)
                {
                    var (activity, destination) = ParcelSchedule(p.OnsiteTick < 0 ? "ParcelSite" : "ParcelFinish", wi);
                    if (Town.HeldWage[wi] != BuildWage || Town.AssignedUnits[wi] != 0 || Town.TemporaryShop[wi] >= 0
                        || Town.Civic!.Orders[wi] != null || Town.Activity[wi] != activity || Town.Destination[wi] != destination
                        || p.OnsiteTick >= 0 && (residents[wi].Place != p.Tile || Town.NextDue[wi] != p.OnsiteTick + BuildMinutes))
                        throw new InvalidDataException("Builder commitment and actual appointment disagree.");
                }
                else wages += BuildWage;
            }
            if (p.DeedTick >= 0)
            {
                if (p.DeedTick < p.BuiltTick || !MixedHousing && p.AddedOccupiedBuilding != (Infill == null && occupancy[p.Origin] > 0)
                    || p.BuyerArrival >= 0 && p.BuyerArrival <= p.DeedTick
                    || p.PartnerArrival >= 0 && (p.PartnerId == 0 || p.PartnerArrival <= p.DeedTick))
                    throw new InvalidDataException("Arrival or occupied building count predates the actual move.");
                founding[p.Origin] += size;
                founding[p.Tile] -= size;
            }
            if (!MixedHousing && p.NeighborsAtPermit != founding[p.Origin] - size)
                throw new InvalidDataException("The applicant's crowdedness must match the founding building census.");
        }
        var occupied = Enumerable.Range(0, founding.Length).Where(i => founding[i] > 0).Concat(residents.Select(p => p.Work))
            .Concat(shops).Concat(Town.District.Freight.FarmTiles).Concat(Town.Culture!.Venue).ToHashSet();
        if ((Infill == null || MixedHousing) && !h.Sites.Where(p => !ExistingBuilding(p)).Select(p => p.Tile).SequenceEqual(SurveyHousingSites(occupied)) || h.BuyerPaid != paid
            || h.ContractorReceipts != awarded || h.Escrow != paid - awarded || h.GrossBuilderWages != wages)
            throw new InvalidDataException("Founding sites, purchase deposits, contractor receipts or wages diverged.");
        VerifyCareHousing();
        VerifyInfill();
        if (MixedHousing) VerifyAddressChanges(h, founding, occupancy);
    }

    private static void VerifyAddressChanges(HousingDevelopment housing, int[] founding, int[] current)
    {
        // Permit and deed IDs disambiguate same-minute projects sharing one building or ward.
        var ledger = housing.Sites.Where(p => p.PermitTick >= 0).Select(p => (parcel:p, deed:false, tick:p.PermitTick, receipt:p.PermitReceipt))
            .Concat(housing.Sites.Where(p => p.DeedTick >= 0).Select(p => (parcel:p, deed:true, tick:p.DeedTick, receipt:p.DeedReceipt)))
            .OrderBy(e => e.tick).ThenBy(e => e.receipt);
        long previous = 0;
        foreach (var e in ledger)
        {
            var p = e.parcel;
            int size = p.PartnerId == 0 ? 1 : 2;
            if (e.receipt <= previous || founding[p.Origin] < size)
                throw new InvalidDataException("Household addresses or receipt order were inconsistent.");
            previous = e.receipt;
            if (!e.deed)
            {
                if (p.NeighborsAtPermit != founding[p.Origin] - size)
                    throw new InvalidDataException("Observed crowding disagrees with the household census at permit time.");
                continue;
            }
            int delta = (founding[p.Tile] == 0 ? 1 : 0) - (founding[p.Origin] == size ? 1 : 0);
            if (p.BuildingDelta != delta || p.AddedOccupiedBuilding != (delta > 0))
                throw new InvalidDataException("The deed did not reconcile historical occupied building totals.");
            founding[p.Origin] -= size;
            founding[p.Tile] += size;
        }
        if (!founding.SequenceEqual(current)) throw new InvalidDataException("Deeds do not reconstruct current addresses.");
    }

    public object? ParcelReport() => HousingPlan is not {} h ? null : new {
        sites = h.Sites.Length, zoned = h.Sites.Count(p => p.Residential), permits = h.Sites.Count(p => p.PermitTick >= 0),
        awarded = h.Sites.Count(p => p.AwardTick >= 0), completed = h.Sites.Count(p => p.BuiltTick >= 0),
        deeded = h.Sites.Count(p => p.DeedTick >= 0), movedResidents = h.Sites.Sum(p => (p.BuyerArrival >= 0 ? 1 : 0) + (p.PartnerArrival >= 0 ? 1 : 0)),
        h.Escrow, h.BuyerPaid, h.ContractorReceipts, h.GrossBuilderWages, quoteCents = BuildQuote, wageCents = BuildWage,
        workMinutes = BuildMinutes, parcels = h.Sites
    };
}
