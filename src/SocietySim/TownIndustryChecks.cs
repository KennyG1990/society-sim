namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private void VerifyIndustry()
    {
        if (Industry is not {} industry) return;
        if (industry.Opened < Research!.OpenedAt || industry.Opened > tick ||
            industry.Wards.Length != DistrictCount || industry.Wards.Any(w => w == null) ||
            Assemblies is {} a && (industry.InheritedStocks || a.Grounds.Length != DistrictCount || a.Grounds.Any(g => g == null)))
            throw new InvalidDataException("Invalid industry opening or districts.");
        for (int d = 0; d < DistrictCount; d++)
        {
            var shop = industry.Wards[d];
            var ground = Assemblies?.Grounds[d];
            if (ground != null) VerifyGround(d, ground);
            if (ground != null && (shop.OpeningTimber != 0 || shop.OpeningFibre != 0) ||
                shop.Notes.Length != (ground == null ? 9 : 0) || shop.StartingParts != (industry.InheritedStocks ? 8 : 0) ||
                shop.OpeningTimber is < 0 or > 24 || shop.OpeningFibre is < 0 or > 24 ||
                shop.Timber < 0 || shop.Fibre < 0 || shop.FittedDesign < -1 || shop.FittedDesign >= DesignCount(d))
                throw new InvalidDataException("Invalid workshop stores or tool catalogue.");
            bool Visitor(int id) => (uint)(id - 1) < residents.Length &&
                (Needs!.People[id - 1].SurveyedWards & (1 << d)) != 0;
            for (int j = 0; j < shop.Notes.Length; j++)
            {
                if (shop.Notes[j] is not {} note) continue;
                if (!Visitor(note.Author) || note.Tested < industry.Opened || note.Tested > tick ||
                    note.Jaw != j / 3 || note.Wrap != j % 3 || note.Yield != JigYield(note.Jaw, note.Wrap) ||
                    (note.Reviewer == 0 ? note.Repeated != -1 || note.RepeatedYield != -1 :
                     !Visitor(note.Reviewer) || note.Reviewer == note.Author || note.Repeated <= note.Tested ||
                     note.Repeated > tick || note.RepeatedYield != note.Yield))
                    throw new InvalidDataException("Invalid workshop trial or independent measurement.");
            }
            int timber = shop.OpeningTimber, fibre = shop.OpeningFibre, fitted = -1, last = -1;
            long stiff = shop.StartingParts, flexible = shop.StartingParts;
            var build = Research.Wards[d].Order;
            bool allocated = false;
            void AllocateMaterials()
            {
                stiff -= build!.Paper.StiffPieces;
                flexible -= 8 - build.Paper.StiffPieces;
                if (stiff < 0 || flexible < 0) throw new InvalidDataException("Build consumed undelivered workshop parts.");
                allocated = true;
            }
            foreach (var batch in shop.Batches)
            {
                int i = batch.Worker - 1;
                if (build != null && !allocated && build.AwardedAt <= batch.Awarded) AllocateMaterials();
                var works = Research.Wards[d];
                var reading = ReadTool(d, batch.Design);
                if ((uint)i >= residents.Length || !IsWorkshopRole(i) || jobs[i].Employer != batch.Firm ||
                    works.FirstRefusal == null || works.FirstRefusal.Tick > batch.Awarded ||
                    batch.Awarded < industry.Opened || batch.Awarded > tick || last > batch.Awarded || last == int.MaxValue ||
                    batch.Gross <= 0 || batch.Gross != Wage(i) || reading is not {} note || note.Verified >= batch.Awarded ||
                    (uint)batch.TargetMix > 8 || Needs!.Wards[d].MaterialTrials[batch.TargetMix]?.Review is not { Agreed: true } target ||
                    target.Tick >= batch.Awarded || SeatsForResult(target.Measured) == 0 ||
                    batch.Stiff > Math.Max(0L, batch.TargetMix - stiff) || batch.Flexible > Math.Max(0L, 8 - batch.TargetMix - flexible) ||
                    batch.Stiff < 0 || batch.Flexible < 0 || (long)batch.Stiff + batch.Flexible > note.Capacity ||
                    batch.Stiff + batch.Flexible == 0 || batch.Design != Hand && fitted >= 0 && fitted != batch.Design && note.Capacity <= ReadTool(d, fitted)!.Value.Capacity ||
                    batch.Arrived < -1 || batch.Made < -1 || batch.Delivered < -1 ||
                    (batch.Made == -1 ? batch.Arrived != -1 || batch.Delivered != -1 :
                     batch.Arrived <= batch.Awarded || (long)batch.Arrived + jobs[i].DurationMinutes != batch.Made ||
                     batch.Made > tick || batch.Delivered >= 0 && (batch.Delivered <= batch.Made || batch.Delivered > tick)))
                    throw new InvalidDataException("Invalid workshop batch, review, wage or timeline.");
                int fitWood = fitted == batch.Design ? 0 : note.Wood, fitFibre = fitted == batch.Design ? 0 : note.Fibre;
                var availableLoads = ground?.Loads.Where(l => l.Unloaded >= 0 && l.Unloaded <= batch.Awarded);
                if (timber + (availableLoads?.Sum(l => l.Wood) ?? 0) < batch.Stiff + fitWood ||
                    fibre + (availableLoads?.Sum(l => l.Fibre) ?? 0) < batch.Flexible + fitFibre)
                    throw new InvalidDataException("Workshop claimed unavailable raw stock.");
                if (batch.Made >= 0)
                {
                    timber -= batch.Stiff + fitWood;
                    fibre -= batch.Flexible + fitFibre;
                    if (batch.Design != Hand) fitted = batch.Design;
                }
                if (build != null && !allocated && build.AwardedAt > batch.Awarded &&
                    (batch.Delivered == -1 || build.AwardedAt < batch.Delivered)) AllocateMaterials();
                if (batch.Delivered >= 0)
                {
                    stiff += batch.Stiff;
                    flexible += batch.Flexible;
                    last = batch.Delivered;
                }
                else
                {
                    if (Town.Civic!.Orders[i] is not {} order || order.District != d)
                        throw new InvalidDataException("Open workshop batch has no paid shift.");
                    CheckPartsReservation(i, order);
                    last = int.MaxValue;
                }
            }
            if (build != null && !allocated) AllocateMaterials();
            if (ground != null)
            {
                timber += ground.Loads.Where(l => l.Unloaded >= 0).Sum(l => l.Wood);
                fibre += ground.Loads.Where(l => l.Unloaded >= 0).Sum(l => l.Fibre);
            }
            if (shop.Timber != timber || shop.Fibre != fibre || shop.FittedDesign != fitted ||
                Research.Wards[d].StiffStock != stiff || Research.Wards[d].FlexibleStock != flexible)
                throw new InvalidDataException("Workshop raw stock, cargo and plaza inventory must balance.");
        }
    }

    private void CheckPartsReservation(int i, CivicOrder order)
    {
        if (Industry == null || (uint)order.District >= DistrictCount || order.Service != FormParts ||
            Industry.Wards[order.District].Batches.LastOrDefault() is not { Delivered: -1 } batch ||
            batch.Worker != i + 1 || batch.Gross != order.Fee || batch.Gross != Town.HeldWage[i] ||
            batch.Awarded != order.AwardTick || batch.Stiff + batch.Flexible != order.Units ||
            Town.TemporaryShop[i] != -1 || Town.AssignedUnits[i] != 0 ||
            Needs!.VisitFor(i) is not {} v || v.Ward != order.District ||
            (batch.Made == -1 ? v.Purpose != FormParts || v.Site != WorkshopSite(v.Ward) ||
             v.Arrived && (v.OnSiteAt <= batch.Awarded || v.Finish != v.OnSiteAt + jobs[i].DurationMinutes) :
             v.Purpose != CarryParts || v.Arrived || v.Site != Town.Culture!.Venue[v.Ward] ||
             residents[i].Place != WorkshopSite(v.Ward) || Town.NextDue[i] <= batch.Made))
            throw new InvalidDataException("Invalid workshop worker, cargo or appointment.");
    }
}
