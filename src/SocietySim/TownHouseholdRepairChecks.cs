namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private void CheckRepairReceipt(CityEvent? receipt, int id, int when, string kind, string text)
    {
        if ((uint)(id - 1) >= residents.Length || receipt is not {} e || e.ResidentId != id || e.Tick != when ||
            e.Kind != kind || e.Summary != text || e.Id < 1 || e.Id > residents[id - 1].LastEventId ||
            Town.Memories[id - 1].Any(p => p.Id == e.Id && p != e))
            throw new InvalidDataException("The household repair receipt does not match its owner, time or work.");
    }

    // Undo this resident's subsequent same-ward moves; same-minute deed receipts preserve event ordering.
    private int AddressAtRepairReceipt(int id, long receipt)
    {
        int address = residents[id - 1].Home;
        foreach (var p in HousingPlan!.Sites.Where(p => p.DeedReceipt > receipt && (p.BuyerId == id || p.PartnerId == id))
                     .OrderByDescending(p => p.DeedReceipt))
            address = p.Origin;
        return address;
    }

    private void CheckRepairOrder(HouseholdRepairOrder j, int ward, int enabledAt, bool settled)
    {
        if ((uint)ward >= DistrictCount || j.Ward != ward || (uint)(j.PayerId - 1) >= residents.Length ||
            (uint)j.Home >= Roads.Size * Roads.Size || DistrictOfTile(j.Home) != ward || (uint)j.Shop >= ShopCount ||
            j.PostedAt < enabledAt || j.PostedAt > tick || (j.Home + j.PostedAt / DayMinutes) % 3 != 0 ||
            j.WalletBefore < CallPrice + 6 * GroceryPrice(j.Shop) || j.WalletBefore > initialMoney ||
            j.Need.Id + 1 != j.Offer.Id || j.Home != AddressAtRepairReceipt(j.PayerId, j.Need.Id) ||
            !settled && residents[j.PayerId - 1].Home != j.Home)
            throw new InvalidDataException("Invalid household repair resident, address, need or food reserve.");
        CheckRepairReceipt(j.Need, j.PayerId, j.PostedAt, "poor_housing_rest", PoorRest(ward));
        CheckRepairReceipt(j.Offer, j.PayerId, j.PostedAt, "household_repair_offer", CallOffer(j.Home, j.WalletBefore, j.Need.Id));
        if (j.WorkerId == 0)
        {
            if (settled || j.Firm != -1 || j.BookedAt != -1 || j.ArrivedAt != -1 || j.Booking != null || j.Arrival != null ||
                !Town.District!.HouseholdRepairs!.Enabled || tick >= RepairOfferExpiry(j.PostedAt))
                throw new InvalidDataException("Invalid unclaimed household repair deposit.");
            return;
        }
        int i = j.WorkerId - 1;
        if ((uint)i >= residents.Length || j.WorkerId == j.PayerId || !IsWorkshopRole(i) || jobs[i].Employer != j.Firm ||
            DistrictOfTile(residents[i].Work) != ward || j.BookedAt < j.PostedAt || j.BookedAt > tick ||
            j.BookedAt >= RepairOfferExpiry(j.PostedAt) ||
            j.Booking is not {} booked || booked.Id <= j.Offer.Id || AddressAtRepairReceipt(j.WorkerId, booked.Id) == j.Home)
            throw new InvalidDataException("The household repair lacks an eligible worker or local firm.");
        CheckRepairReceipt(booked, j.WorkerId, j.BookedAt, "household_repair_booking", CallBooking(j, j.Firm));
        int origin = AddressAtRepairReceipt(j.WorkerId, booked.Id);
        var graph = new Roads { CenterBridgeClosed = j.BookedAt >= FirstRoadClosure && j.BookedAt < RoadReopening };
        long arrival = (long)j.BookedAt + Math.Max(1, graph.Find(origin, j.Home));
        if (j.ArrivedAt < 0)
        {
            if (settled || j.ArrivedAt != -1 || j.Arrival != null || residents[i].Place != origin ||
                Town.Activity[i] != GoingToRepairHome || Town.NextDue[i] != arrival)
                throw new InvalidDataException("Invalid pending travel to a household repair.");
        }
        else
        {
            if (j.ArrivedAt != arrival || j.ArrivedAt > tick || j.Arrival is not {} attended || attended.Id <= booked.Id ||
                !settled && (residents[i].Place != j.Home || Town.Activity[i] != RepairingHome ||
                    Town.NextDue[i] != (long)j.ArrivedAt + CallMinutes))
                throw new InvalidDataException("Household repair work must follow physical travel to the customer's address.");
            CheckRepairReceipt(attended, j.WorkerId, j.ArrivedAt, "household_repair_arrival", CallArrival(j));
        }
        if (!settled && (Town.HeldWage[i] != 0 || Town.TemporaryShop[i] != -1 || Town.AssignedUnits[i] != 0 ||
                        Town.Civic!.Orders[i] != null || Town.Destination[i] != (j.ArrivedAt < 0 ? j.Home : -1)))
            throw new InvalidDataException("A household repair worker has a conflicting shift or destination.");
    }

    private void CheckRoof(RoofRepair roof, int enabledAt)
    {
        if (roof == null || (uint)roof.Home >= Roads.Size * Roads.Size || DistrictOfTile(roof.Home) != roof.Ward ||
            (uint)(roof.WorkerId - 1) >= residents.Length || (uint)(roof.PayerId - 1) >= residents.Length ||
            roof.WorkerId == roof.PayerId || roof.PaidAt <= enabledAt || roof.PaidAt > tick ||
            !IsWorkshopRole(roof.WorkerId - 1) || jobs[roof.WorkerId - 1].Employer != roof.Firm ||
            DistrictOfTile(residents[roof.WorkerId - 1].Work) != roof.Ward ||
            AddressAtRepairReceipt(roof.PayerId, roof.Completion.Id) != roof.Home)
            throw new InvalidDataException("Invalid repaired roof or contractor identity.");
        CheckRepairReceipt(roof.Completion, roof.WorkerId, roof.PaidAt, "household_repair_finished",
            $"I repaired one unit at home tile {roof.Home} for resident {roof.PayerId}. Firm {roof.Firm} paid my {CallWage}-cent gross wage.");
    }

    private void CheckRest(RoofRest r, HouseholdRepairMarket m, bool protectedRest)
    {
        CheckRoof(r.Repair, m.EnabledAt);
        int delta = Math.Min(7, 100 - r.FatigueBefore);
        if ((uint)(r.ResidentId - 1) >= residents.Length || (uint)r.Home >= Roads.Size * Roads.Size ||
            r.Home != AddressAtRepairReceipt(r.ResidentId, r.Witness.Id) || r.Ward != DistrictOfTile(r.Home) ||
            r.Ward != r.Repair.Ward || (r.Home == r.Repair.Home) != protectedRest ||
            !m.LastRepairByBuilding.TryGetValue(r.Repair.Home, out var latest) || latest.PaidAt < r.Repair.PaidAt ||
            (latest.PaidAt == r.Repair.PaidAt && latest != r.Repair) || r.Witness.Id <= r.Repair.Completion.Id ||
            !CoversNight(r.Repair, r.Tick) || r.Tick > tick || (r.Home + r.Tick / DayMinutes) % 3 != 0 ||
            r.FatigueBefore is < 0 or >= 100 || r.AvoidedFatigue != (protectedRest ? delta : 0) ||
            r.FatigueAfter != r.FatigueBefore + (protectedRest ? 0 : delta))
            throw new InvalidDataException("The roof's rest receipt conflicts with the address, eligibility or fatigue change.");
        CheckRepairReceipt(r.Witness, r.ResidentId, r.Tick, protectedRest ? "household_repair_rest_saved" : "poor_housing_rest",
            protectedRest ? ProtectedRestSummary(r.Repair) : PoorRest(r.Ward));
    }

    private void VerifyHouseholdRepairs()
    {
        if (Town.District?.HouseholdRepairs is not {} m) return;
        var wards = Town.Civic!.Districts;
        if (!MixedHousing || Town.District.FoodTrades == null || Town.EmployerServices == null || !HasFoodPickup ||
            m.EnabledAt < 0 || m.EnabledAt > tick || m.Slots is not { Length: DistrictCount } ||
            m.UnitsByWard is not { Length: DistrictCount } || m.LastRepairByBuilding == null ||
            m.LastRepairByBuilding.Count > Roads.Size * Roads.Size || m.LastProtectedDay == null ||
            m.LastProtectedDay.Count > residents.Length || m.ProtectedRests < m.LastProtectedDay.Count ||
            (m.ProtectedRests > 0) != (m.LastProtectedDay.Count > 0) ||
            m.LastProtectedDay.Any(p => (uint)(p.Key - 1) >= residents.Length ||
                p.Value <= m.EnabledAt / DayMinutes || p.Value > tick / DayMinutes) ||
            (m.ProtectedRests > 0) != (m.FirstProtectedRest != null) ||
            m.Posted < 0 || m.Posted > wards.Sum(w => w.DisturbedNights) || m.Expired < 0 || m.Expired > m.Posted)
            throw new InvalidDataException("Invalid household repair market or orders.");
        int open = m.Slots.Count(j => j != null);
        for (int w = 0; w < DistrictCount; w++)
        {
            if (m.UnitsByWard[w] < 0 || m.UnitsByWard[w] > wards[w].Repairs || m.UnitsByWard[w] > m.Posted)
                throw new InvalidDataException("Private housing work disagrees with completed ward repairs.");
            if (m.Slots[w] is {} job)
            {
                CheckRepairOrder(job, w, m.EnabledAt, settled: false);
                if (m.LastRepairByBuilding.TryGetValue(job.Home, out var roof) && UnderRoofWarranty(roof, job.PostedAt))
                    throw new InvalidDataException("A covered roof cannot have a second repair deposit.");
            }
        }
        long completed = m.UnitsByWard.Sum();
        if (m.EscrowCents != open * CallPrice || m.Posted - m.Expired - open != completed ||
            (completed > 0) != (m.FirstCompleted != null) || completed < m.LastRepairByBuilding.Count ||
            (completed > 0) != (m.LastRepairByBuilding.Count > 0))
            throw new InvalidDataException("Household repair escrow, completed work or returns disagree.");
        var roofCounts = new int[DistrictCount];
        foreach (var (tile, roof) in m.LastRepairByBuilding)
        {
            CheckRoof(roof, m.EnabledAt);
            if (tile != roof.Home || ++roofCounts[roof.Ward] > m.UnitsByWard[roof.Ward])
                throw new InvalidDataException("A repaired tile lacks corresponding ward work.");
        }
        if (m.FirstProtectedRest is {} rested)
        {
            CheckRest(rested, m, protectedRest: true);
            if (!m.LastProtectedDay.TryGetValue(rested.ResidentId, out int last) || last < rested.Tick / DayMinutes)
                throw new InvalidDataException("The resident's first repaired night must appear in their rest history.");
        }
        if (m.FirstExposedNeighbor is {} neighbor)
        {
            CheckRest(neighbor, m, protectedRest: false);
            if (m.FirstProtectedRest == null || neighbor.Repair != m.FirstProtectedRest.Repair ||
                neighbor.Witness.Id <= m.FirstProtectedRest.Witness.Id)
                throw new InvalidDataException("The neighboring building lacks a comparable active roof repair.");
        }
        if (m.FirstCompleted is not {} p) return;
        if (p.Job == null) throw new InvalidDataException("Missing household repair order on the first payment.");
        var j = p.Job;
        CheckRepairOrder(j, j.Ward, m.EnabledAt, settled: true);
        if (p.PaidAt != (long)j.ArrivedAt + CallMinutes || p.PaidAt > tick || p.QuoteCents != CallPrice ||
            p.GrossWageCents != CallWage || p.LevyCents != CallLevy || p.MarginCents != CallMargin ||
            p.FirmBefore < 0 || p.FirmAfter > initialMoney || p.FirmAfter - p.FirmBefore != CallMargin ||
            p.WorkerBefore < 0 || p.WorkerAfter > initialMoney || p.WorkerAfter - p.WorkerBefore != CallWage - CallLevy ||
            p.WardRepairsBefore < 0 || p.WardRepairsAfter > wards[j.Ward].Repairs ||
            p.WardRepairsAfter - p.WardRepairsBefore != 1 || p.Wage.Id <= j.Arrival!.Value.Id ||
            p.Finished.Id != p.Wage.Id + 1 || p.Buyer.Id != p.Finished.Id + 1 ||
            !m.LastRepairByBuilding.TryGetValue(j.Home, out var roofAtSite) || roofAtSite.PaidAt < p.PaidAt ||
            roofAtSite.PaidAt == p.PaidAt && roofAtSite.Completion != p.Finished)
            throw new InvalidDataException("Household repair settlement lacks the matched invoice, wage, tax or repaired unit.");
        CheckRepairReceipt(p.Wage, j.WorkerId, p.PaidAt, "wage", "Completed the assigned shift and received wages.");
        CheckRepairReceipt(p.Finished, j.WorkerId, p.PaidAt, "household_repair_finished", CallFinish(j));
        CheckRepairReceipt(p.Buyer, j.PayerId, p.PaidAt, "household_repair_paid", CallPaid(j));
    }
}
