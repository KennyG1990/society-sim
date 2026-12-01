namespace Brickward.CombinedLoad;

public sealed class NeedsPerson
{
    public bool HasCar { get; set; }
    public int WalkLimit { get; set; }
    public int ShiftLimit { get; set; }
    public int LastBenefitDay { get; set; } = -1;
    public int Curiosity { get; set; }
    public int Adventure { get; set; }
    public int TimePreference { get; set; }
    public int StaffWard { get; set; } = -1;
    public int FitDay { get; set; }
    public int LastDecisionDay { get; set; } = -1;
    public int LastCareDenial { get; set; } = -100;
    public int LastWorkDenial { get; set; } = -100;
    public int SurveyedWards { get; set; }
    public long SupportReceived { get; set; }
    public long PracticeIncome { get; set; }
    public long CarePaid { get; set; }
    public int Consultations { get; set; }
    public int SupportedWorkOpportunities { get; set; }
    public int AdaptedJobs { get; set; }
    public FieldNote? LastFieldNote { get; set; }
    public int DeclinedShifts { get; set; }
}

public sealed class NeedsWard
{
    public int ClinicianId { get; set; }
    public int DeskAvailable { get; set; }
    public int Week { get; set; } = -1;
    public HashSet<int> CareSigners { get; set; } = [];
    public HashSet<int> WorkSigners { get; set; } = [];
    public int ExtendedThroughDay { get; set; } = -1;
    public int AssemblyDay { get; set; } = -1;
    public int LastAssemblyHeld { get; set; } = -1;
    public HashSet<int> Invited { get; set; } = [];
    public FieldNote? LastSurvey { get; set; }
    public FieldReview? LastReview { get; set; }
    public MixTrial?[] MaterialTrials { get; set; } = new MixTrial?[9];
}

public sealed record InletReading(int HeadMm, int GaugePa);
public sealed record FieldNote(int AuthorId, int Ward, int Tick, int HouseholdWaterUnits)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InletReading? Inlet { get; init; }
}
public sealed record FieldReview(FieldNote Prior, FieldNote Repeat, bool Agreed);
public sealed record CommunityVisit(string Purpose, int Ward, int Site, int Finish, bool Arrived, int OnSiteAt, bool PublicPayer)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ReliefProvider { get; init; }
}
public sealed record NeedWitness(int Tick, int ResidentId, int Ward, string Reason);
public sealed class ResidentNeeds
{
    public bool Supported { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ClinicStaffing? Staffing { get; set; }
    public int EnabledAt { get; set; }
    public NeedsPerson[] People { get; set; } = [];
    public NeedsWard[] Wards { get; set; } = [];
    public IDictionary<int, CommunityVisit> Visits { get; set; } = new Dictionary<int, CommunityVisit>();
    public CommunityVisit? VisitFor(int worker) => Visits.TryGetValue(worker, out var visit) ? visit : null;
    public Dictionary<string, NeedWitness> First { get; set; } = [];
    public long Episodes { get; set; }
    public long CareDenials { get; set; }
    public long WorkBarriers { get; set; }
    public long ShiftBarriers { get; set; }
    public long ReplicatedReadings { get; set; }
    public long RevisedReadings { get; set; }
    public long SickDays { get; set; }
    public long RestDays { get; set; }
    public long FieldNotes { get; set; }
    public long CarePetitions { get; set; }
    public long WorkPetitions { get; set; }
    public long AssemblyAttendances { get; set; }
    public long AssembliesHeld { get; set; }
    public long PublicSpent { get; set; }
    public long PublicFees { get; set; }
}

public sealed partial class CitySimulation
{
    private const int VisitFee = 120, ConsultMinutes = 25;
    private ResidentNeeds? Needs => Town.District?.Needs;

    public void SetResidentNeeds(string access)
    {
        if (access is not ("standard" or "supported") || Town.District?.Housing?.Infill?.MixedSites != true || hasPartialAdvance)
            throw new ArgumentException("Resident needs require a settled mixed town and standard or supported access.");
        if (Needs == null)
        {
            var state = new ResidentNeeds { EnabledAt = tick, People = new NeedsPerson[residents.Length],
                Wards = Enumerable.Range(0, DistrictCount).Select(_ => new NeedsWard()).ToArray() };
            for (int i = 0; i < residents.Length; i++)
            {
                int Trait(int salt) => (int)(SocialDraw(i + 1, PersonalSeedHome(i), residents[i].Work, (uint)salt) % 100);
                var p = state.People[i] = new NeedsPerson { HasCar = Trait(401) < 55,
                    WalkLimit = Trait(403) < 24 ? 10 : 45, ShiftLimit = Trait(421) < 10 ? 150 : 600, Curiosity = Trait(407),
                    Adventure = Trait(409), TimePreference = Trait(419) };
                int ward = DistrictOfTile(residents[i].Home);
                if (HouseholdRole(i) >= 2 && p.ShiftLimit >= 510 && state.Wards[ward].ClinicianId == 0)
                {
                    state.Wards[ward].ClinicianId = i + 1;
                    p.StaffWard = ward;
                }
            }
            Town.District.Needs = state;
        }
        Needs!.Supported = access == "supported";
    }

    private void NeedReceipt(int i, int ward, string kind, string reason)
    {
        Emit(i, kind, reason);
        Needs!.First.TryAdd(kind, new(tick, i + 1, ward, reason));
    }

    private int DailyDraw(int i, int day, uint purpose) =>
        (int)(SocialDraw(i + 1, PersonalSeedHome(i), day, purpose) % 100);

    private long FreeMunicipalCash() => Town.Civic!.Treasury - Town.District!.ReservedWages;

    private void RecordBarrier(int i, int ward, bool care, string why, bool staffing = false)
    {
        var n = Needs!;
        var p = n.People[i];
        int day = tick / DayMinutes;
        int previous = care ? p.LastCareDenial : p.LastWorkDenial;
        if (care) { n.CareDenials++; p.LastCareDenial = day; }
        else { n.WorkBarriers++; p.LastWorkDenial = day; }
        NeedReceipt(i, ward, care ? "care_denied" : "work_access", why);
        if (staffing) NoteClinicTurnaway(i, ward);
        var w = n.Wards[ward];
        if (w.Week != day / 7)
        {
            w.Week = day / 7;
            w.CareSigners.Clear();
            w.WorkSigners.Clear();
        }
        var signatures = care ? w.CareSigners : w.WorkSigners;
        if (previous < day && day - previous <= 7 && signatures.Add(i + 1))
        {
            string cause = care ? "clinic access" : "access to work";
            NeedReceipt(i, ward, "petition_signed", $"I signed the ward {ward} petition about {cause} after a second missed opportunity.");
            if (signatures.Count == 3)
            {
                if (care) { n.CarePetitions++; w.ExtendedThroughDay = day + 2; }
                else
                {
                    n.WorkPetitions++;
                    w.AssemblyDay = day + 1;
                    w.Invited = new(signatures);
                }
                NeedReceipt(i, ward, care ? "clinic_petition" : "travel_petition",
                    $"Three residents have signed the {cause} petition in ward {ward}." +
                    (care ? " The clinic authorized longer desk hours for the next openings." : " The signers called a public meeting for tomorrow."));
            }
        }
        OfferIncomeSupport(i, ward);
    }

    private void OfferIncomeSupport(int i, int ward)
    {
        var n = Needs!;
        var p = n.People[i];
        int day = tick / DayMinutes;
        int price = GroceryPrice(jobs[i].Shop);
        long benefit = Math.Min(2L * price, 6L * price - residents[i].Cash);
        if (!n.Supported || p.LastBenefitDay == day || benefit <= 0 || FreeMunicipalCash() < benefit) return;
        p.LastBenefitDay = day;
        Town.Civic!.Treasury -= benefit;
        n.PublicSpent += benefit;
        p.SupportReceived += benefit;
        residents[i] = residents[i] with { Cash = residents[i].Cash + benefit };
        NeedReceipt(i, ward, "income_support", $"The city paid me {benefit} cents of income support from its available treasury.");
    }

    private bool CanReach(int i, int site)
    {
        var p = Needs!.People[i];
        return p.HasCar || RouteMinutes(residents[i].Place, site) <= p.WalkLimit;
    }

    private int Wellbeing(int i)
    {
        var r = residents[i];
        return Math.Clamp(100 - r.Hunger / 2 - r.Fatigue / 3 -
            (Needs!.People[i].FitDay > tick / DayMinutes ? 20 : 0), 0, 100);
    }

    private void RecognizeIllness(int i, int day, int ward)
    {
        if (Needs is not {} n || n.People[i].FitDay > day || DailyDraw(i, day, 431) >= 5) return;
        n.People[i].FitDay = day + 3;
        n.Episodes++;
        NeedReceipt(i, ward, "unwell", "I feel too unwell for a regular shift today.");
    }

    private bool ChooseNeedsActivity(int i)
    {
        if (Needs is not {} n) return false;
        var p = n.People[i];
        int day = tick / DayMinutes, ward = DistrictOfTile(residents[i].Home);
        if (p.LastDecisionDay == day) return false;
        p.LastDecisionDay = day;
        RecognizeIllness(i, day, ward);
        if (p.FitDay > day)
        {
            n.SickDays++;
            OfferIncomeSupport(i, ward);
            int site = Town.Culture!.Venue[ward];
            int provider = n.Wards[ward].ClinicianId;
            bool hasProvider = provider != 0 && provider != i + 1 || OtherClinicCoverage(i, ward);
            if (hasProvider && (n.Supported || CanReach(i, site)))
                StartCommunityVisit(i, "patient", ward, site);
            else
            {
                RecordBarrier(i, ward, true, provider == i + 1 ? "I am the ward clinician and have no covering colleague to treat me." :
                    "I needed care but had no reachable clinic with an assigned clinician.");
                SpendFreeMorning(i);
            }
            return true;
        }

        if (p.StaffWard >= 0 && (n.Supported || CanReach(i, Town.Culture!.Venue[p.StaffWard])))
        {
            StartCommunityVisit(i, "clinician", p.StaffWard, Town.Culture!.Venue[p.StaffWard]);
            return true;
        }
        if (TryReliefShift(i, ward)) return true;
        var local = n.Wards[ward];
        if (local.AssemblyDay == day && local.Invited.Contains(i + 1) && residents[i].Hunger < 85 &&
            DailyDraw(i, day, 461) < 80 && (n.Supported || CanReach(i, Town.Culture!.Venue[ward])))
        {
            StartCommunityVisit(i, "assembly", ward, Town.Culture!.Venue[ward]);
            return true;
        }
        // Look for a reachable short call before rejecting the ordinary workplace commute.
        if (FamilyField!=null && ConsiderFamilyField(i)) return true;
        if (Exchange!=null && TryShopTransfer(i)) return true;
        if (p.ShiftLimit < jobs[i].DurationMinutes && TryLocalJob(i))
        {
            p.AdaptedJobs++;
            return true;
        }
        if (p.ShiftLimit < jobs[i].DurationMinutes && TryHouseholdRepair(i))
        {
            p.AdaptedJobs++;
            NeedReceipt(i, ward, "short_work", "A short booked repair fits the amount of time I can work today.");
            return true;
        }
        // This is eligibility for the ordinary workday. Pre-existing paid and care commitments take precedence.
        if (!CanReach(i, residents[i].Work))
        {
            if (!n.Supported)
            {
                RecordBarrier(i, ward, false, "I could not reach my assigned workplace within my walking range today.");
                SpendFreeMorning(i);
                return true;
            }
            p.SupportedWorkOpportunities++;
            NeedReceipt(i, ward, "travel_access", "An accessible connection put my workplace within reach today.");
        }
        if (p.ShiftLimit < jobs[i].DurationMinutes)
        {
            n.ShiftBarriers++;
            RecordBarrier(i, ward, false, "My assigned shift exceeds my working capacity and no suitable short repair was available.");
            SpendFreeMorning(i);
            return true;
        }
        if (GuardBooking(i)) return false;
        long cushion = 18L * GroceryPrice(jobs[i].Shop);
        if (residents[i].Cash < cushion || Wellbeing(i) < 55 || DailyDraw(i, day, 439) >= p.TimePreference / 5)
            return false;
        p.DeclinedShifts++;
        if (DailyDraw(i, day, 443) < p.Curiosity)
        {
            int dest = p.Adventure > 50 ? (ward + 1 + DailyDraw(i, day, 449) % (DistrictCount - 1)) % DistrictCount : ward;
            int site = Town.Culture!.Venue[dest];
            if ((p.SurveyedWards & (1 << dest)) == 0 && (CanReach(i, site) || n.Supported))
            {
                StartCommunityVisit(i, "survey", dest, site);
                return true;
            }
        }
        n.RestDays++;
        NeedReceipt(i, ward, "personal_day", "I have grocery savings and chose a day of my own over seeking paid work.");
        SpendFreeMorning(i);
        return true;
    }

    private static string VisitReason(CommunityVisit v) => v.Purpose switch {
        "patient" => "I am seeking primary care at my ward clinic.",
        ReliefDuty => "I am going to the clinic for my funded relief shift.",
        "clinician" => "I am covering the ward clinic.",
        GatherReturn => "I am carrying gathered wood and fibre to the ward workshop.",
        FormParts => "I am going to form parts at the ward workshop.",
        CarryParts => "I am carrying the finished parts to the plaza.",
        ResearchInstall => "I am travelling to install the reviewed support at the ward plaza.",
        "assembly" => "I signed the travel petition and chose to attend the ward meeting.",
        _ => "I chose to survey the ward's water supply." };

    private void StartCommunityVisit(int i, string purpose, int ward, int site)
    {
        var visit = new CommunityVisit(purpose, ward, site, -1, false, -1, purpose == "patient" && Needs!.Supported);
        Needs!.Visits.Add(i, visit);
        BeginTrip(i, site, ActionKind.CommunityArrive, VisitReason(visit));
    }

    private (string, int) NeedsSchedule(string kind, int i)
    {
        var v = Needs?.VisitFor(i) ?? throw new InvalidDataException("Missing community appointment.");
        return kind == "CommunityArrive" ? ($"travelling: {v.Purpose}", v.Site) : ($"on site: {v.Purpose}", -1);
    }

    private bool RunNeedsVisit(ScheduledAction action)
    {
        if (action.Kind is not (ActionKind.CommunityArrive or ActionKind.CommunityFinish)) return false;
        int i = action.Index, day = tick / DayMinutes;
        var n = Needs!;
        var v = n.Visits[i];
        var w = n.Wards[v.Ward];
        int closes = ClinicClosing(v.Ward, day);
        if (action.Kind == ActionKind.CommunityArrive)
        {
            EndTrip(i, v.Site, VisitReason(v));
            if (v.Purpose == CarryParts) { DeliverParts(i, v); return true; }
            int finish = v.Purpose switch {
                "clinician" => Math.Max(tick + 1, closes),
                FormParts or ResearchInstall or ReliefDuty => checked(tick + jobs[i].DurationMinutes),
                "survey" => tick + SurveyMinutes(i, v.Ward, v.Site),
                GatherReturn => tick + 30,
                "assembly" => Math.Max(tick + 1, day * DayMinutes + 610),
                _ => Math.Max(Math.Max(tick, day * DayMinutes + 530), w.DeskAvailable) + ConsultMinutes };
            if (v.Purpose == "patient" && TryReliefDesk(i, v, finish, closes, out int relief, out int secondFinish))
            {
                v = v with { ReliefProvider = relief };
                finish = secondFinish;
            }
            if (v.Purpose == "patient" && finish >= closes)
            {
                RecordBarrier(i, v.Ward, true, "All remaining appointment time at the ward clinic was booked.", staffing: true);
            }
            else
            {
                if (v.Purpose == "patient" && v.ReliefProvider == 0) w.DeskAvailable = finish;
                n.Visits[i] = v with { Finish = finish, Arrived = true, OnSiteAt = tick };
                Enqueue(ActionKind.CommunityFinish, i, finish);
                return true;
            }
        }
        else if (v.Purpose == GatherReturn) UnloadAndExperiment(i, v);
        else if (v.Purpose == FormParts) { LoadParts(i, v); return true; }
        else if (v.Purpose is ResearchInstall or ReliefDuty) SettlePublicSiteShift(i, v);
        else if (v.Purpose == "patient") SettleConsultation(i, v);
        else if (v.Purpose == "assembly")
        {
            n.AssemblyAttendances++;
            if (w.LastAssemblyHeld != day)
            {
                foreach (var (other, visit) in n.Visits)
                {
                    if (other == i || visit.Purpose != "assembly" || !visit.Arrived || visit.Ward != v.Ward ||
                        visit.OnSiteAt >= tick || v.OnSiteAt >= tick) continue;
                    w.LastAssemblyHeld = day;
                    n.AssembliesHeld++;
                    NeedReceipt(i, v.Ward, "public_assembly", $"Resident {other + 1} and I met in ward {v.Ward} to protest the work-access barrier we signed about.");
                    NeedReceipt(other, v.Ward, "assembly_witness", $"I joined resident {i + 1} at the public meeting about access to work.");
                    break;
                }
            }
        }
        else if (v.Purpose == "survey")
        {
            n.People[i].SurveyedWards |= 1 << v.Ward;
            n.FieldNotes++;
            RegisterExperience(i, "fieldwork", 40 + n.People[i].Curiosity / 2);
            int water = Town.District!.Wards[v.Ward].HomeAllowance;
            var note = new FieldNote(i + 1, v.Ward, tick, water) { Inlet = ReadInlet(v.Ward) };
            n.People[i].LastFieldNote = note;
            if (w.LastSurvey is {} prior && prior.AuthorId != i + 1 && prior.Tick < tick)
            {
                bool agreed = prior.HouseholdWaterUnits == water;
                w.LastReview = new(prior, note, agreed);
                if (agreed) n.ReplicatedReadings++; else n.RevisedReadings++;
                NeedReceipt(i, v.Ward, "field_review", $"I compared my reading of {water} units with resident {prior.AuthorId}'s earlier reading of {prior.HouseholdWaterUnits}.");
            }
            w.LastSurvey = note;
            UseMaterialsBench(i, v.Ward);
            string gauge = note.Inlet is {} reading ? $" The inlet head was {reading.HeadMm} mm and the pressure gauge read {reading.GaugePa} Pa." : "";
            NeedReceipt(i, v.Ward, "field_observation", $"I measured a household water allowance of {water} units at ward {v.Ward} on day {day}." + gauge);
            if (PickFromGround(i, v)) return true;
        }
        n.Visits.Remove(i);
        if (v.Purpose is ResearchInstall or ReliefDuty) StartShopping(i); else SpendFreeMorning(i);
        return true;
    }

    private void SettleConsultation(int i, CommunityVisit v)
    {
        var n = Needs!;
        int staff = (v.ReliefProvider == 0 ? n.Wards[v.Ward].ClinicianId : v.ReliefProvider) - 1;
        bool attended = staff != i && staff >= 0 && n.Visits.TryGetValue(staff, out var duty) &&
            duty.Purpose == (v.ReliefProvider == 0 ? "clinician" : ReliefDuty) && duty.Arrived && duty.Site == v.Site && duty.OnSiteAt <= tick - ConsultMinutes &&
            v.OnSiteAt <= tick - ConsultMinutes && residents[staff].Place == v.Site;
        bool funded = v.PublicPayer ? FreeMunicipalCash() >= VisitFee : residents[i].Cash >= VisitFee;
        if (!attended || !funded)
        {
            RecordBarrier(i, v.Ward, true, attended ? "My appointment had no funded payer." : "My clinician was absent when my appointment came due.", staffing: !attended);
            return;
        }
        if (v.PublicPayer)
        {
            Town.Civic!.Treasury -= VisitFee;
            n.PublicSpent += VisitFee;
            n.PublicFees += VisitFee;
        }
        else
        {
            residents[i] = residents[i] with { Cash = residents[i].Cash - VisitFee };
            n.People[i].CarePaid += VisitFee;
        }
        residents[staff] = residents[staff] with { Cash = residents[staff].Cash + VisitFee };
        n.People[staff].PracticeIncome += VisitFee;
        int originalFit = n.People[i].FitDay;
        n.People[i].Consultations++;
        n.People[i].FitDay = tick / DayMinutes + 1;
        NeedReceipt(i, v.Ward, "clinic_care", $"Clinician {staff + 1} saw me in ward {v.Ward}. I can return to ordinary activity tomorrow.");
        long patientReceipt = residents[i].LastEventId;
        NeedReceipt(staff, v.Ward, "clinic_income", $"I treated resident {i + 1} and received {VisitFee} cents.");
        if (v.ReliefProvider != 0) RecordReliefTreatment(i, staff, v, originalFit, patientReceipt);
    }

    public object? ResidentNeedsReport(int id)
    {
        if (Needs is not {} n) return null;
        var people = n.People;
        int i = id - 1;
        return new { n.Supported, n.EnabledAt, n.Episodes, n.SickDays, n.CareDenials, n.WorkBarriers, n.RestDays,
            n.FieldNotes, n.ReplicatedReadings, n.RevisedReadings, n.ShiftBarriers, n.CarePetitions, n.WorkPetitions, n.PublicSpent, n.PublicFees, n.First,
            n.AssemblyAttendances, n.AssembliesHeld, adaptedJobs = people.Sum(p => (long)p.AdaptedJobs), wardRecords = n.Wards,
            consultations = people.Sum(p => (long)p.Consultations), support = people.Sum(p => p.SupportReceived),
            privateFees = people.Sum(p => p.CarePaid), clinicalIncome = people.Sum(p => p.PracticeIncome),
            supportedWorkOpportunities = people.Sum(p => (long)p.SupportedWorkOpportunities),
            voluntaryDays = people.Sum(p => (long)p.DeclinedShifts), activeVisits = n.Visits.Count,
            meanWellbeing = Enumerable.Range(0, people.Length).Average(Wellbeing),
            resident = new { id, wellbeing = Wellbeing(i), profile = people[i], visit = n.VisitFor(i) } };
    }

    private void CheckNeedsAppointment(string kind, int i, int due)
    {
        var visit = Needs?.VisitFor(i);
        if ((kind is "CommunityArrive" or "CommunityFinish") != (visit != null) ||
            visit != null && (visit.Arrived != (kind == "CommunityFinish") ||
            visit.Arrived && (visit.Finish != due || residents[i].Place != visit.Site)))
            throw new InvalidDataException("Resident needs appointment disagrees with the saved calendar.");
    }

    private void VerifyResidentNeeds()
    {
        if (Needs is not {} n) return;
        if (n.Episodes < 0 || n.SickDays < 0 || n.CareDenials < 0 || n.WorkBarriers < 0 ||
            n.RestDays < 0 || n.FieldNotes < 0 || n.PublicFees < 0 || n.PublicSpent < n.PublicFees ||
            n.CarePetitions < 0 || n.WorkPetitions < 0 || n.ShiftBarriers < 0 || n.ShiftBarriers > n.WorkBarriers ||
            n.ReplicatedReadings < 0 || n.RevisedReadings < 0 || n.ReplicatedReadings + n.RevisedReadings > n.FieldNotes ||
            Town.District?.Housing?.Infill?.MixedSites != true || n.People.Length != residents.Length ||
            n.Wards.Length != DistrictCount || n.EnabledAt < 0 || n.EnabledAt > tick ||
            n.People.Any(p => p.Curiosity is < 0 or > 99 || p.Adventure is < 0 or > 99 || p.TimePreference is < 0 or > 99 ||
                p.WalkLimit is not (10 or 45) || p.ShiftLimit is not (150 or 600) || p.PracticeIncome < 0 || p.SupportReceived < 0 || p.CarePaid < 0 ||
                p.Consultations < 0 || p.DeclinedShifts < 0 || p.SupportedWorkOpportunities < 0 || p.AdaptedJobs < 0 || p.FitDay < 0 ||
                p.LastDecisionDay > tick / DayMinutes || p.StaffWard < -1 || p.StaffWard >= DistrictCount) ||
            n.Visits.Any(k => (uint)k.Key >= residents.Length || (uint)k.Value.Ward >= DistrictCount ||
                k.Value.Site != (k.Value.Purpose is FormParts or GatherReturn ? WorkshopSite(k.Value.Ward) : Town.Culture!.Venue[k.Value.Ward]) ||
                k.Value.Purpose is not ("clinician" or "patient" or "survey" or "assembly" or ReliefDuty or ResearchInstall or FormParts or CarryParts or GatherReturn) ||
                k.Value.Purpose == GatherReturn && !HasGatheredLoad(k.Key, k.Value.Ward) ||
                k.Value.Purpose is FormParts or CarryParts && Town.Civic!.Orders[k.Key]?.Service != FormParts ||
                k.Value.Purpose == ReliefDuty && Town.Civic!.Orders[k.Key]?.Service != ReliefDuty ||
                k.Value.ReliefProvider != 0 && !ValidReliefBooking(k.Key, k.Value) ||
                k.Value.Purpose == ResearchInstall && Town.Civic!.Orders[k.Key]?.Service != ResearchInstall ||
                k.Value.Purpose == "assembly" && !n.Wards[k.Value.Ward].Invited.Contains(k.Key + 1) ||
                k.Value.PublicPayer && k.Value.Purpose != "patient" ||
                k.Value.Purpose == "clinician" && n.Wards[k.Value.Ward].ClinicianId != k.Key + 1 ||
                (k.Value.Arrived ? k.Value.OnSiteAt < n.EnabledAt || k.Value.OnSiteAt > tick ||
                    k.Value.Finish < tick : k.Value.OnSiteAt != -1 || k.Value.Finish != -1)) ||
            n.PublicSpent != n.PublicFees + n.People.Sum(p => p.SupportReceived) ||
            n.People.Sum(p => p.PracticeIncome) != n.PublicFees + n.People.Sum(p => p.CarePaid) ||
            n.People.Sum(p => p.PracticeIncome) != VisitFee * n.People.Sum(p => (long)p.Consultations))
            throw new InvalidDataException("Invalid resident needs, appointments or cash ledger.");
        VerifyClinicStaffing();
        bool ValidNote(FieldNote note, int ward) => note.Ward == ward && (uint)ward < DistrictCount &&
            note.AuthorId >= 1 && note.AuthorId <= residents.Length && note.Tick >= n.EnabledAt && note.Tick <= tick &&
            note.Inlet == ReadInlet(ward) && note.HouseholdWaterUnits >= 0 && (n.People[note.AuthorId - 1].SurveyedWards & (1 << ward)) != 0;
        for (int i = 0; i < n.People.Length; i++)
        {
            var p = n.People[i];
            if (p.StaffWard >= 0 && n.Wards[p.StaffWard].ClinicianId != i + 1 ||
                (p.SurveyedWards != 0) != (p.LastFieldNote != null) || (uint)p.SurveyedWards >= 1u << DistrictCount ||
                p.LastFieldNote is {} note && (!ValidNote(note, note.Ward) || note.AuthorId != i + 1))
                throw new InvalidDataException("Invalid resident field record or clinic roster.");
        }
        for (int d = 0; d < n.Wards.Length; d++)
        {
            var w = n.Wards[d];
            VerifyMaterialsBench(w.MaterialTrials, d, n);
            if (w.LastSurvey is {} note && !ValidNote(note, d) ||
                w.LastReview is {} review && (!ValidNote(review.Prior, d) || !ValidNote(review.Repeat, d) ||
                    review.Prior.AuthorId == review.Repeat.AuthorId || review.Prior.Tick >= review.Repeat.Tick ||
                    review.Agreed != (review.Prior.HouseholdWaterUnits == review.Repeat.HouseholdWaterUnits)) ||
                w.ClinicianId < 0 || w.ClinicianId > residents.Length ||
                w.ClinicianId > 0 && n.People[w.ClinicianId - 1].StaffWard != d ||
                w.CareSigners.Concat(w.WorkSigners).Concat(w.Invited).Any(id => id < 1 || id > residents.Length))
                throw new InvalidDataException("Invalid ward clinic or petition signatures.");
        }
    }
}
