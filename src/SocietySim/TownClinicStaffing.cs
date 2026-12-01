namespace Brickward.CombinedLoad;

public sealed record ClinicRefusal(int Patient, int At, long Receipt);
public sealed record ClinicRequest(ClinicRefusal First, ClinicRefusal Second);
public sealed record ClinicShift(int Worker, int At, long Gross, ClinicRequest Request);
public sealed record ReliefConsult(int Patient, int Staff, int Site, int Arrived, int Finished, int PriorDenialDay,
    int OriginalFitDay, int FitDay, bool PublicPayer, long Paid, long PatientReceipt, long StaffReceipt);
public sealed class ReliefWard
{
    public ClinicRefusal? LastRefusal { get; set; }
    public ClinicRequest? Request { get; set; }
    public ClinicShift? LastShift { get; set; }
    public int DeskUntil { get; set; }
    public long Shifts { get; set; }
    public long CompletedShifts { get; set; }
    public long Wages { get; set; }
    public long Treated { get; set; }
    public ReliefConsult? FirstTreatment { get; set; }
    public ReliefConsult? FirstReturning { get; set; }
}
public sealed class ClinicStaffing
{
    public int OpenedAt { get; set; }
    public bool Recruit { get; set; }
    public ReliefWard[] Wards { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const string ReliefDuty = "clinic relief";
    private ClinicStaffing? Relief => Needs?.Staffing;

    public void SetClinicStaffing(string mode)
    {
        if (mode is not ("single" or "relief") || Needs == null || Town.Social?.History == null || hasPartialAdvance)
            throw new ArgumentException("Choose --clinic-staff single or relief in a settled town with resident needs and household history.");
        if (Relief is {} previous && previous.Recruit != (mode == "relief"))
            throw new ArgumentException("Restore the original checkpoint to change clinic staffing.");
        Needs.Staffing ??= new() { OpenedAt = tick, Recruit = mode == "relief",
            Wards = Enumerable.Range(0, DistrictCount).Select(_ => new ReliefWard()).ToArray() };
    }

    private void NoteClinicTurnaway(int i, int ward)
    {
        if (Relief is not {} policy) return;
        var row = policy.Wards[ward];
        var refusal = new ClinicRefusal(i + 1, tick, residents[i].LastEventId);
        var previous = row.LastRefusal;
        row.LastRefusal = refusal;
        if (previous == null || previous.Patient == refusal.Patient || tick - previous.At > 3 * DayMinutes ||
            row.Request != null && tick / DayMinutes <= row.Request.Second.At / DayMinutes + 2) return;
        row.Request = new(previous, refusal);
    }

    // The founding workforce includes some adults trained for relief duty. They keep their usual jobs.
    private bool QualifiedForRelief(int i, int day) => Needs!.People[i].StaffWard < 0 && HouseholdRole(i) >= 2 &&
        AgeInDays(Town.Social!.History!.People[i], day) >= AdultDays &&
        SocialDraw(i + 1, PersonalSeedHome(i), residents[i].Work, 1919) % 6 == 0;

    private bool TryReliefShift(int i, int ward)
    {
        if (Relief is not { Recruit: true } policy) return false;
        var row = policy.Wards[ward];
        int day = tick / DayMinutes;
        if (row.Request is not {} request || day <= request.Second.At / DayMinutes || day > request.Second.At / DayMinutes + 2 ||
            row.LastShift?.At / DayMinutes == day || !QualifiedForRelief(i, day) || Needs!.People[i].FitDay > day ||
            Needs.People[i].ShiftLimit < jobs[i].DurationMinutes || Town.Civic!.Orders[i] != null ||
            Town.HeldWage[i] != 0 || Town.TemporaryShop[i] >= 0 || Town.AssignedUnits[i] != 0 ||
            residents[i].Place != residents[i].Home || InCustody(i) || HasCourtAppointment(i) ||
            Law?.Guard == i + 1 || Law?.Officer == i + 1 ||
            Town.District!.Wards.Any(w => w.EngineerId == i + 1 && w.RequestedTick >= 0 && w.StartedTick < 0)) return false;
        int site = Town.Culture!.Venue[ward];
        if (!Needs.Supported && !CanReach(i, site) || tick % DayMinutes + RouteMinutes(residents[i].Place, site) +
            ConsultMinutes >= ClinicClosing(ward, day) % DayMinutes) return false;
        long fee = Wage(i);
        if (fee <= 0 || FreeMunicipalCash() < fee) return false;
        var c = Town.Civic;
        c.Treasury -= fee;
        c.ContractsPaid += fee;
        employerCash[jobs[i].Employer] += fee;
        ReserveShift(i, 0);
        c.Orders[i] = new(ward, ReliefDuty, 1, tick, fee);
        row.LastShift = new(i + 1, tick, fee, request);
        row.Shifts++;
        NeedReceipt(i, ward, "clinic_relief_shift", $"I accepted a {fee}-cent clinic shift in ward {ward} after residents {request.First.Patient} and {request.Second.Patient} missed care.");
        StartCommunityVisit(i, ReliefDuty, ward, site);
        return true;
    }

    private int ClinicClosing(int ward, int day) => day * DayMinutes + 720 +
        (Needs!.Wards[ward].ExtendedThroughDay >= day ? 90 : 0);

    private bool OtherClinicCoverage(int i, int ward) =>
        Relief?.Wards[ward].LastShift is {} s && s.Worker != i + 1 &&
        Town.Civic!.Orders[s.Worker - 1] is { Service: ReliefDuty } order && order.District == ward;

    private bool TryReliefDesk(int i, CommunityVisit patient, int firstFinish, int closes, out int worker, out int finish)
    {
        worker = finish = 0;
        if (Relief is not { Recruit: true } policy) return false;
        var row = policy.Wards[patient.Ward];
        if (row.LastShift is not {} shift || shift.Worker == i + 1 ||
            Needs!.VisitFor(shift.Worker - 1) is not { Purpose: ReliefDuty, Arrived: true } duty ||
            duty.Site != patient.Site || residents[shift.Worker - 1].Place != patient.Site) return false;
        finish = Math.Max(Math.Max(tick, tick / DayMinutes * DayMinutes + 530), row.DeskUntil) + ConsultMinutes;
        if (finish >= closes || finish >= duty.Finish) return false;
        // Preserve the regular desk when it can serve this patient as early as the second one.
        int primary = Needs.Wards[patient.Ward].ClinicianId - 1;
        if (firstFinish <= finish && primary != i && primary >= 0 &&
            Needs.VisitFor(primary) is { Purpose: "clinician", Arrived: true } regular && regular.Site == patient.Site &&
            firstFinish < regular.Finish) return false;
        worker = shift.Worker;
        row.DeskUntil = finish;
        return true;
    }

    private void CheckReliefReservation(int i, CivicOrder order)
    {
        if (Relief is not { Recruit: true, Wards.Length: DistrictCount } policy || (uint)order.District >= DistrictCount ||
            policy.Wards[order.District]?.LastShift is not {} s || s.Worker != i + 1 || s.At != order.AwardTick ||
            s.Gross != Wage(i) || s.Gross != order.Fee || Town.HeldWage[i] != s.Gross || order.Units != 1 ||
            Town.AssignedUnits[i] != 0 || Town.TemporaryShop[i] != -1 ||
            Needs!.VisitFor(i) is not { Purpose: ReliefDuty } v || v.Ward != order.District ||
            v.Site != Town.Culture!.Venue[v.Ward] || v.Arrived && v.Finish != v.OnSiteAt + jobs[i].DurationMinutes)
            throw new InvalidDataException("Invalid clinic relief payroll or attendance.");
    }

    private void RecordReliefTreatment(int i, int staff, CommunityVisit visit, int originalFit, long receipt)
    {
        var row = Relief!.Wards[visit.Ward];
        var p = Needs!.People[i];
        var paid = new ReliefConsult(i + 1, staff + 1, visit.Site, visit.OnSiteAt, tick, p.LastCareDenial,
            originalFit, p.FitDay, visit.PublicPayer, VisitFee, receipt, residents[staff].LastEventId);
        row.Treated++;
        row.FirstTreatment ??= paid;
        if (paid.PriorDenialDay >= 0) row.FirstReturning ??= paid;
    }

    private bool ValidReliefBooking(int patient, CommunityVisit v)
    {
        if (Relief is not { Recruit: true, Wards.Length: DistrictCount } policy || v.Purpose != "patient" || !v.Arrived ||
            v.ReliefProvider == patient + 1 || (uint)(v.ReliefProvider - 1) >= residents.Length ||
            policy.Wards[v.Ward] is not {} row || row.LastShift?.Worker != v.ReliefProvider ||
            Needs!.VisitFor(v.ReliefProvider - 1) is not { Purpose: ReliefDuty, Arrived: true } duty) return false;
        return duty.Ward == v.Ward && duty.Site == v.Site && residents[v.ReliefProvider - 1].Place == v.Site &&
            v.Finish - ConsultMinutes >= Math.Max(duty.OnSiteAt, v.OnSiteAt) && v.Finish < duty.Finish &&
            v.Finish <= row.DeskUntil && v.Finish < ClinicClosing(v.Ward, v.Finish / DayMinutes);
    }

    private void VerifyClinicStaffing()
    {
        if (Relief is not {} policy) return;
        if (policy.OpenedAt < Needs!.EnabledAt || policy.OpenedAt > tick || policy.Wards is not { Length: DistrictCount } ||
            Town.Social?.History == null) throw new InvalidDataException("Invalid clinic staffing profile.");
        bool Refusal(ClinicRefusal f, int ward) => f != null && (uint)(f.Patient - 1) < residents.Length &&
            f.At >= policy.OpenedAt && f.At <= tick && f.Receipt > 0 && f.Receipt <= residents[f.Patient - 1].LastEventId &&
            DistrictOfTile(HomeAtReceipt(f.Patient, f.At, f.Receipt)) == ward;
        bool Request(ClinicRequest r, int ward) => r != null && Refusal(r.First, ward) && Refusal(r.Second, ward) &&
            r.First.Patient != r.Second.Patient && r.First.Receipt < r.Second.Receipt && r.First.At <= r.Second.At &&
            r.Second.At - r.First.At <= 3 * DayMinutes;
        bool Treatment(ReliefConsult c, int ward) => (uint)(c.Patient - 1) < residents.Length &&
            (uint)(c.Staff - 1) < residents.Length && c.Patient != c.Staff && c.Paid == VisitFee &&
            c.Site == Town.Culture!.Venue[ward] && c.Arrived >= policy.OpenedAt && c.Finished >= c.Arrived + ConsultMinutes &&
            c.Finished <= tick && c.OriginalFitDay > c.Finished / DayMinutes && c.FitDay == c.Finished / DayMinutes + 1 &&
            c.PatientReceipt > 0 && c.PatientReceipt <= residents[c.Patient - 1].LastEventId &&
            c.StaffReceipt > c.PatientReceipt && c.StaffReceipt <= residents[c.Staff - 1].LastEventId &&
            QualifiedForRelief(c.Staff - 1, c.Finished / DayMinutes) && c.PriorDenialDay <= c.Finished / DayMinutes;
        for (int d = 0; d < DistrictCount; d++)
        {
            var row = policy.Wards[d];
            if (row == null || row.LastRefusal is {} f && !Refusal(f, d) ||
                row.Request is {} r && (!Request(r, d) || row.LastRefusal == null || row.LastRefusal.Receipt < r.Second.Receipt) ||
                row.Shifts < 0 || row.CompletedShifts < 0 || row.Treated < 0 || row.Wages < 0 ||
                (row.CompletedShifts > 0) != (row.Wages > 0) || (row.Shifts > 0) != (row.LastShift != null) ||
                (row.Treated > 0) != (row.FirstTreatment != null) || row.DeskUntil < 0 ||
                row.Shifts == 0 && (row.CompletedShifts != 0 || row.DeskUntil != 0 || row.Treated != 0) ||
                row.FirstTreatment is {} first && !Treatment(first, d) ||
                row.FirstReturning is {} ret && (!Treatment(ret, d) || ret.PriorDenialDay < 0 || row.FirstTreatment == null))
                throw new InvalidDataException("Invalid clinic request, treatment or wages.");
            if (row.LastShift is not {} s) continue;
            if (!policy.Recruit || !Request(s.Request, d) || row.Request == null || (uint)(s.Worker - 1) >= residents.Length ||
                !QualifiedForRelief(s.Worker - 1, s.At / DayMinutes) || s.At > tick || s.Gross != Wage(s.Worker - 1) ||
                s.At / DayMinutes <= s.Request.Second.At / DayMinutes || s.At / DayMinutes > s.Request.Second.At / DayMinutes + 2 ||
                row.Shifts - row.CompletedShifts != (Town.Civic!.Orders[s.Worker - 1] is { Service: ReliefDuty } o &&
                    o.District == d && o.AwardTick == s.At ? 1 : 0))
                throw new InvalidDataException("Invalid clinic staffing shift.");
        }
        foreach (var desk in Needs.Visits.Values.Where(v => v.ReliefProvider > 0).GroupBy(v => v.ReliefProvider))
        {
            int end = 0;
            foreach (var v in desk.OrderBy(v => v.Finish))
            {
                if (v.Finish - ConsultMinutes < end) throw new InvalidDataException("Overlapping relief clinic appointments.");
                end = v.Finish;
            }
        }
    }
}
