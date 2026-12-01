namespace Brickward.CombinedLoad;

public sealed record PlazaUse(int ResidentId, int Tick, int People);
public sealed record BeamOrder(int WorkerId, int Firm, int Site, MixTrial Paper, int AwardedAt,
    long Fee, int AddedSeats, long AwardReceipt);
public sealed record InstalledBeam(int ArrivedAt, int Tick, long WageReceipt, long InstallReceipt)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? SiteGaugeMm { get; init; }
}
public sealed class PlazaWorks
{
    public int OpeningCapacity { get; set; }
    // A finite opening stores inventory, distinct from the reusable laboratory samples.
    public int StiffStock { get; set; } = 8;
    public int FlexibleStock { get; set; } = 8;
    public PlazaUse? FirstRefusal { get; set; }
    public BeamOrder? Order { get; set; }
    public InstalledBeam? Installation { get; set; }
    public PlazaUse? FirstExtraSeat { get; set; }
    public long ExtraSeatArrivals { get; set; }
}

public sealed class ResearchContracts
{
    public int OpenedAt { get; set; }
    public PlazaWorks[] Wards { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LocalIndustry? Industry { get; set; }
}

public sealed partial class CitySimulation
{
    private const string ResearchInstall = "plaza construction";
    private ResearchContracts? Research => Town.District?.Justice?.Research;

    public void EnableResearchContracts()
    {
        if (Research != null) return;
        if (Town.District?.Justice == null || Needs == null || Town.Culture == null || hasPartialAdvance)
            throw new InvalidOperationException("Public research contracts require a settled town with its own materials bench and plaza.");
        Town.District.Justice.Research = new ResearchContracts { OpenedAt = tick,
            Wards = Town.Culture.Capacity.Select(seats => new PlazaWorks { OpeningCapacity = seats }).ToArray() };
    }

    private void RecordPlazaTurnaway(int i, int ward)
    {
        if (Research is {} r)
            r.Wards[ward].FirstRefusal ??= new(i + 1, tick, Town.Culture!.Booked[ward]);
    }

    private int AddedPlazaSeats(int ward) => Research?.Wards is { Length: DistrictCount } wards &&
        wards[ward]?.Installation != null ? wards[ward].Order?.AddedSeats ?? 0 : 0;

    private void RecordNewSeatUse(int i, int ward)
    {
        if (Research is not {} r) return;
        var site = r.Wards[ward];
        int present = PlazaAttendance(ward);
        if (site.Installation == null || present <= site.OpeningCapacity) return;
        site.ExtraSeatArrivals++;
        site.FirstExtraSeat ??= new(i + 1, tick, present);
    }

    // Maximum accepted deflection of this in-game seat support under the bench's third load.
    // Better measured stiffness permits a wider span: one to three additional places.
    private static int SeatsForResult(int measured) => Math.Clamp((30 - measured) / 3, 0, 3);

    private bool TryResearchContract(int i)
    {
        if (Research is not {} r || !IsWorkshopRole(i) || Town.HeldWage[i] != 0 || Town.TemporaryShop[i] >= 0 ||
            Town.Civic!.Orders[i] != null || residents[i].Place != residents[i].Home) return false;
        int ward = DistrictOfTile(residents[i].Home);
        var works = r.Wards[ward];
        if (works.FirstRefusal == null || works.Order != null) return false;
        var c = Town.Civic!;
        int site = Town.Culture!.Venue[ward];
        long fee = Wage(i);
        if (fee <= 0 || FreeMunicipalCash() < fee || !Needs!.Supported && !CanReach(i, site) ||
            Needs.People[i].ShiftLimit < jobs[i].DurationMinutes) return false;
        // Choose among actual filed, independently confirmed findings. The mix number is not a tech unlock.
        MixTrial? selected = null;
        foreach (var paper in Needs.Wards[ward].MaterialTrials)
        {
            if (paper?.Review is not { Agreed: true } review || review.Tick >= tick ||
                SeatsForResult(review.Measured) == 0 || works.StiffStock < paper.StiffPieces ||
                works.FlexibleStock < 8 - paper.StiffPieces) continue;
            if (selected == null || review.Measured < selected.Review!.Measured) selected = paper;
        }
        if (selected == null) return false;
        int firm = jobs[i].Employer, seats = SeatsForResult(selected.Review!.Measured);
        c.Treasury -= fee;
        c.ContractsPaid += fee;
        employerCash[firm] += fee;
        ReserveShift(i, 0);
        c.Orders[i] = new CivicOrder(ward, ResearchInstall, seats, tick, fee);
        // From award to installation these exact pieces are reserved at this site.
        works.StiffStock -= selected.StiffPieces;
        works.FlexibleStock -= 8 - selected.StiffPieces;
        Emit(i, "plaza_build_order", PlazaBuildOrder(selected));
        works.Order = new(i + 1, firm, site, selected, tick, fee, seats, residents[i].LastEventId);
        StartCommunityVisit(i, ResearchInstall, ward, site);
        return true;
    }

    private void SettlePublicSiteShift(int i, CommunityVisit visit)
    {
        var civic = Town.Civic!.Orders[i] ?? throw new InvalidDataException("Public shift lacks its wage reservation.");
        if (visit.Purpose == ReliefDuty) CheckReliefReservation(i, civic);
        else CheckResearchReservation(i, civic);
        if (!visit.Arrived || visit.Finish != tick || tick != visit.OnSiteAt + jobs[i].DurationMinutes ||
            residents[i].Place != visit.Site)
            throw new InvalidOperationException("Public payroll requires the contracted worker to finish the shift on site.");
        PayShift(i, jobs[i], worksite: visit.Site);
        Town.ReservedPayroll[jobs[i].Employer] -= civic.Fee;
        CivicAfterWage(i, civic.Fee);
        Town.HeldWage[i] = 0;
    }

    private void FinishResearchContract(int i, CivicOrder civic, long gross)
    {
        var works = Research!.Wards[civic.District];
        var job = works.Order!;
        var visit = Needs!.Visits[i];
        var wage = Town.Memories[i][^1];
        if (job.WorkerId != i + 1 || job.Fee != gross || works.Installation != null ||
            !visit.Arrived || visit.Site != job.Site || wage.Kind != "wage" || wage.Tick != tick ||
            residents[i].Place != job.Site || Town.Culture!.Capacity[civic.District] != works.OpeningCapacity)
            throw new InvalidOperationException("The actual plaza, materials, worker and paid shift must match the accepted contract.");
        int? siteGauge = Physics?.SupportTravelMm(job.Paper.StiffPieces, 3);
        int seats = siteGauge is int reading ? SeatsForResult(reading) : job.AddedSeats;
        Town.Culture.Capacity[civic.District] += seats;
        Emit(i, "plaza_built", PlazaBuildFinished(job));
        works.Installation = new(visit.OnSiteAt, tick, wage.Id, residents[i].LastEventId) { SiteGaugeMm = siteGauge };
    }

    private static string PlazaBuildOrder(MixTrial paper) =>
        $"My funded plaza job calls for the mix tested by resident {paper.AuthorId} and independently reviewed by resident {paper.Review!.ReviewerId}.";

    private static string PlazaBuildFinished(BeamOrder job) =>
        $"I installed the reviewed {job.Paper.StiffPieces}/8 support at plaza {job.Site}, making room for {job.AddedSeats} more people.";

    private IEnumerable<CityEvent> PersonalResearchReceipts(int id)
    {
        if (Research is not {} r) yield break;
        foreach (var site in r.Wards)
        {
            if (site.Order is not {} job || job.WorkerId != id) continue;
            yield return new(job.AwardReceipt, job.AwardedAt, id, "plaza_build_order", PlazaBuildOrder(job.Paper));
            if (site.Installation is {} installation)
                yield return new(installation.InstallReceipt, installation.Tick, id, "plaza_built", PlazaBuildFinished(job));
        }
    }

    private void CheckResearchReservation(int i, CivicOrder order)
    {
        if (Research == null || (uint)order.District >= DistrictCount ||
            Research.Wards[order.District] is not { Order: {} job, Installation: null } ||
            order.Service != ResearchInstall || job.WorkerId != i + 1 || job.AwardedAt != order.AwardTick ||
            Town.HeldWage[i] != order.Fee || job.Fee != order.Fee || job.AddedSeats != order.Units ||
            Town.TemporaryShop[i] != -1 || Town.AssignedUnits[i] != 0 ||
            Needs!.VisitFor(i) is not { Purpose: ResearchInstall } v || v.Site != job.Site || v.Ward != order.District ||
            v.Arrived && (residents[i].Place != v.Site || v.Finish != v.OnSiteAt + jobs[i].DurationMinutes))
            throw new InvalidDataException("Invalid funded plaza reservation or worker appointment.");
    }

    private void VerifyResearchContracts()
    {
        if (Research is not {} r) return;
        if (Needs == null || Town.Culture == null || r.OpenedAt < Needs.EnabledAt || r.OpenedAt > tick ||
            r.Wards.Length != DistrictCount || r.Wards.Any(w => w == null)) throw new InvalidDataException("Invalid public research works.");
        bool Resident(int id) => (uint)(id - 1) < residents.Length;
        for (int d = 0; d < DistrictCount; d++)
        {
            var site = r.Wards[d];
            var job = site.Order;
            if (job != null && job.Paper == null) throw new InvalidDataException("Missing local reviewed publication.");
            int stiff = job?.Paper.StiffPieces ?? 0, flexible = job == null ? 0 : 8 - stiff;
            if (site.OpeningCapacity is < 1 or > 32 || site.StiffStock < 0 || site.FlexibleStock < 0 ||
                Industry == null && (site.StiffStock != 8 - stiff || site.FlexibleStock != 8 - flexible) ||
                Town.Culture.Capacity[d] != site.OpeningCapacity + AddedPlazaSeats(d) ||
                site.FirstRefusal is {} denial && (!Resident(denial.ResidentId) || denial.Tick < r.OpenedAt ||
                    denial.Tick > tick || denial.People != site.OpeningCapacity) ||
                site.ExtraSeatArrivals < 0 || (site.ExtraSeatArrivals == 0) != (site.FirstExtraSeat == null) ||
                site.FirstExtraSeat is {} use && (!Resident(use.ResidentId) || site.Installation == null ||
                    use.Tick < site.Installation.Tick || use.Tick > tick || use.People <= site.OpeningCapacity ||
                    use.People > Town.Culture.Capacity[d]))
                throw new InvalidDataException("Invalid plaza inventory, demand or capacity.");
            if (job == null)
            {
                if (site.Installation != null) throw new InvalidDataException("Installed plaza lacks a contract.");
                continue;
            }
            if ((uint)stiff > 8 || !Resident(job.WorkerId) || !IsWorkshopRole(job.WorkerId - 1) ||
                job.Firm != jobs[job.WorkerId - 1].Employer || job.Site != Town.Culture.Venue[d] ||
                job.Paper.Review is not { Agreed: true } peer || Needs.Wards[d].MaterialTrials[stiff] != job.Paper ||
                peer.Tick >= job.AwardedAt || site.FirstRefusal == null || site.FirstRefusal.Tick > job.AwardedAt ||
                job.AwardedAt > tick || job.Fee <= 0 || job.Fee != Wage(job.WorkerId - 1) || job.AddedSeats < 1 ||
                job.AddedSeats != SeatsForResult(peer.Measured) || job.AwardReceipt <= 0 ||
                job.AwardReceipt > residents[job.WorkerId - 1].LastEventId)
                throw new InvalidDataException("Invalid research publication, worker or funded build.");
            if (site.Installation is {} installed)
            {
                if (installed.SiteGaugeMm != Physics?.SupportTravelMm(stiff, 3) ||
                    installed.SiteGaugeMm is int reading && SeatsForResult(reading) != job.AddedSeats ||
                    installed.ArrivedAt <= job.AwardedAt || installed.Tick != installed.ArrivedAt + jobs[job.WorkerId - 1].DurationMinutes ||
                    installed.Tick > tick || installed.WageReceipt <= job.AwardReceipt || installed.InstallReceipt != installed.WageReceipt + 1 ||
                    installed.InstallReceipt > residents[job.WorkerId - 1].LastEventId)
                    throw new InvalidDataException("Invalid installation or wage receipt.");
            }
            else if (Town.Civic!.Orders[job.WorkerId - 1] is not {} order)
                throw new InvalidDataException("Plaza materials reserved without a live municipal contract.");
            else CheckResearchReservation(job.WorkerId - 1, order);
        }
    }

    public object? ResearchContractsReport() => Research is not {} r ? null : new {
        r.OpenedAt, offered = r.Wards.Count(w => w.Order != null), installed = r.Wards.Count(w => w.Installation != null),
        occupiedExtraSeats = r.Wards.Sum(w => w.ExtraSeatArrivals), wards = r.Wards };
}
