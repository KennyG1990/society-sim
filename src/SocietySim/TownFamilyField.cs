namespace Brickward.CombinedLoad;

public sealed record FamilyFieldTrip(int Child, int Guardian, int Ward, int Home, int Paper, long Source, long WageOpportunity,
    CityEvent Invitation, CityEvent Accepted, bool Testing, int Setting, int Arrived = -1, int? Prediction = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Inquiry { get; init; }
}
public sealed record FieldOutcome(FamilyFieldTrip Trip, CityEvent Learner, CityEvent Guardian, int Measured);
public sealed class FieldPupil
{
    public int NeededRest { get; set; }
    public int Declined { get; set; }
    public int NoSeat { get; set; }
    public int BusyBench { get; set; }
    public int Trials { get; set; }
    public FamilyFieldTrip? Current { get; set; }
    public bool Returning { get; set; }
    public FieldOutcome? Lesson { get; set; }
    public FieldOutcome? FirstTrial { get; set; }
    public FieldOutcome? LastTrial { get; set; }
}
public sealed class FamilyFieldState
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PeerSchoolState? Neighbors { get; set; }
    public bool Outings { get; init; }
    public int Opened { get; init; }
    public SortedDictionary<int,FieldPupil> Pupils { get; set; } = [];
}

public sealed partial class CitySimulation
{
    public FamilyFieldState? FamilyField => ChildLearning?.Field;

    public void SetFamilyField(string mode)
    {
        if (ChildLearning is not { Open:true } school || Academia == null || hasPartialAdvance || mode is not ("home" or "visits"))
            throw new ArgumentException("Choose --family-field home|visits in a settled town with child learning and an open field library.");
        if (school.Field is {} existing && existing.Outings != (mode=="visits"))
            throw new ArgumentException("Restore the pre-outing save to change family field visits.");
        school.Field ??= new() { Opened=tick, Outings=mode=="visits" };
    }

    private FieldPupil? FieldWardForGuardian(int i)
    {
        if (FamilyField==null || ChildOf(i+1) is not {} child || child.With!=i+1) return null;
        return FamilyField.Pupils.GetValueOrDefault(child.Id);
    }

    private bool FamilyUsingBench(int ward) => FamilyField!=null && Town.Culture!.Present[ward].Any(id=>
        FieldWardForGuardian(id-1) is {Current.Arrived:>=0,Returning:false});

    private bool ConsiderFamilyField(int i)
    {
        if (FamilyField is not { Outings:true } field || ChildOf(i+1) is not {} child || child.With!=i+1 ||
            child.Active!=null || Pupil(child)?.Current!=null || !SchoolAge(child,tick/DayMinutes) ||
            Town.HeldWage[i]!=0 || residents[i].Place!=residents[i].Home || TodaysDivision(child)!=null ||
            GuardBooking(i) || Needs!.People[i].StaffWard>=0) return false;
        int ward=DistrictOfTile(residents[i].Home);
        var room=Academia!.Wards[ward];
        var source=room.Lessons.FirstOrDefault(l=>l.Class.Pupil==i+1 && l.Class.End<tick);
        bool inquire=PeerSchool!=null && (!field.Pupils.TryGetValue(child.Id,out var prior) || prior.Lesson==null) &&
            !OfferParentMethod(child,i,source);
        if (source==null && !inquire) return false;
        if (!field.Pupils.TryGetValue(child.Id,out var pupil)) field.Pupils.Add(child.Id,pupil=new());
        if (pupil.Current!=null || pupil.LastTrial is {} last && last.Trip.Prediction==last.Measured ||
            pupil.Trials>=3 || pupil.Lesson is {} taught && taught.Trip.Guardian!=i+1) return false;
        if (TooWeakToStudy(child.Id) || TooWeakToStudy(i+1) || !FitForAppointment(i,PlazaMinutes))
        { pupil.NeededRest++; return false; }
        var study=inquire ? PlanChildInquiry(child,ward) : null;
        if (inquire && study==null) return false;
        bool testing=pupil.Lesson!=null;
        int day=tick/DayMinutes;
        if ((pupil.LastTrial ?? pupil.Lesson)?.Learner.Tick/DayMinutes>=day) return false;
        long quote=KnownShiftQuote(i);
        int threshold=Math.Clamp(SharingPreference(i)+20-(quote>0 ? 25:0)-residents[i].Fatigue/5,5,90);
        if ((quote>0 && residents[i].Cash<=2*GroceryPrice(Town.GroceryShop[i])) ||
            DailyDraw(i,day,8309)>=threshold || PlazaDraw(child.Id,day,8311)>=65-child.Hunger/4)
        { pupil.Declined++; return false; }
        var plaza=Town.Culture!;
        if (plaza.Booked[ward]+2>plaza.Capacity[ward] || !Needs.Supported && !CanReach(i,plaza.Venue[ward]) || PlazaClosedByDamage(i,ward))
        { pupil.NoSeat++; return false; }
        int setting=testing ? (pupil.LastTrial?.Trip.Setting+1 ?? pupil.Lesson!.Trip.Setting+1)%BenchExpressions.Cases :
            PlazaDraw(child.Id,day,8317)%BenchExpressions.Cases;
        if (study is {} offer) setting=offer.Setting;
        var invitation=HouseholdNote(i,"field_invitation",inquire ? $"I offered to accompany resident {child.Id} to test a reading at our ward bench." : $"I offered to take resident {child.Id} to the ward {ward} bench for paper {source!.Class.Paper}, which resident {source.Class.Teacher} taught me.");
        var accepted=new CityEvent(++eventId,tick,child.Id,"field_outing",inquire ? "I chose to test my prediction on the ward bench." : testing ?
            "I chose to try the method myself on another setup." : "I accepted a trip to the bench to see the method for myself.");
        pupil.Current=new(child.Id,i+1,ward,residents[i].Home,study?.Paper??source!.Class.Paper,study?.Source??source!.PupilRecord.Id,quote,
            invitation,accepted,testing||inquire,setting) { Inquiry=study?.Kind };
        plaza.Booked[ward]+=2;
        plaza.Reservation[i]=ward;
        BeginTrip(i,plaza.Venue[ward],ActionKind.TownPlazaArrive,"I took my child to the ward bench for our appointment.");
        return true;
    }

    private void ArriveFamilyField(int i,FieldPupil pupil,FamilyFieldTrip trip)
    {
        var room=Academia!.Wards[trip.Ward];
        room.OccupiedUntil[i+1]=Town.NextDue[i];
        if (room.Bench!=null || FamilyUsingBench(trip.Ward))
        { pupil.BusyBench++; pupil.Returning=true; return; }
        if (trip.Inquiry!=null)
        {
            if (OpenChildBench(trip) is {} inquiry) pupil.Current=inquiry;
            else { pupil.BusyBench++; pupil.Returning=true; }
            return;
        }
        var paper=room.Papers.Single(p=>p.Number==trip.Paper);
        int? forecast=trip.Testing ? BenchExpressions.Lookup(paper.Model).Values[trip.Setting] : null;
        pupil.Current=trip with { Arrived=tick, Prediction=forecast };
    }

    private void FinishFamilyField(int i,FieldPupil pupil,FamilyFieldTrip trip)
    {
        if (!Academia!.Wards[trip.Ward].OccupiedUntil.Remove(i+1)) throw new InvalidDataException("Missing escort time.");
        if (pupil.Returning) return; // The family found the instrument occupied.
        if (trip.Arrived+PlazaMinutes!=tick || residents[i].Place!=Town.Culture!.Venue[trip.Ward])
            throw new InvalidDataException("Field lesson lost its time or instrument.");
        int actual=MeasureBeam(8-BenchExpressions.Flexible(trip.Setting),BenchExpressions.Load(trip.Setting));
        string words=FieldWords(trip,actual);
        var child=new CityEvent(++eventId,tick,trip.Child,trip.Testing?"child_field_test":"child_field_lesson",words);
        var adult=HouseholdNote(i,"field_witness",WitnessWords(trip.Child,actual));
        var outcome=new FieldOutcome(trip,child,adult,actual);
        if (trip.Inquiry!=null) RecordChildInquiry(outcome);
        else if (trip.Testing) { pupil.Trials++; pupil.FirstTrial??=outcome; pupil.LastTrial=outcome; }
        else pupil.Lesson=outcome;
        pupil.Returning=true;
    }

    private IEnumerable<CityEvent> FamilyFieldMemories(CityChild c,int id)
    {
        foreach (var receipt in ChildInquiryMemories(c.Id,id)) yield return receipt;
        if (FamilyField?.Pupils.GetValueOrDefault(c.Id) is not {} p) yield break;
        foreach(var result in new[]{p.Lesson,p.FirstTrial,p.LastTrial})
        {
            if (result==null) continue;
            if (id==result.Trip.Child) { yield return result.Trip.Accepted; yield return result.Learner; }
            if (id==result.Trip.Guardian) { yield return result.Trip.Invitation; yield return result.Guardian; }
        }
        if (p.Current is {} trip)
        { if (id==trip.Child) yield return trip.Accepted; if (id==trip.Guardian) yield return trip.Invitation; }
    }

    private void VerifyFamilyField()
    {
        if (FamilyField is not {} field) return;
        if (ChildLearning is not { Open:true } school || Academia==null || field.Opened<school.Opened ||
            field.Opened>tick || !field.Outings && field.Pupils.Count!=0)
            throw new InvalidDataException("Invalid family field policy.");
        VerifyPeerSchool();
        var occupied=new HashSet<int>();
        foreach (var (id,pupil) in field.Pupils)
        {
            var child=BornResident(id) ?? throw new InvalidDataException("Missing civil record for field pupil.");
            if (pupil.Trials is <0 or >3 || pupil.Declined<0 || pupil.NeededRest<0 || pupil.NoSeat<0 || pupil.BusyBench<0 ||
                (pupil.Trials==0)!=(pupil.FirstTrial==null) || (pupil.Trials==0)!=(pupil.LastTrial==null) ||
                pupil.Trials==1 && pupil.FirstTrial!=pupil.LastTrial || pupil.Trials>1 && pupil.FirstTrial!.Learner.Id>=pupil.LastTrial!.Learner.Id)
                throw new InvalidDataException("Invalid family field attendance or trials.");

            void Trip(FamilyFieldTrip t)
            {
                int start=t.Invitation.Tick;
                if (t.Child!=id || t.Guardian!=child.Parent && t.Guardian!=child.OtherParent ||
                    (uint)t.Ward>=DistrictCount || t.Ward!=DistrictOfTile(t.Home) || (uint)t.Setting>=BenchExpressions.Cases ||
                    t.Home!=HomeAtReceipt(t.Guardian,start,t.Invitation.Id) || start<field.Opened || start>tick ||
                    !SchoolAge(child,start/DayMinutes) || t.Invitation.Kind!="field_invitation" || t.Invitation.ResidentId!=t.Guardian ||
                    t.Invitation.Id<=child.Birth.Id || t.Invitation.Id>residents[t.Guardian-1].LastEventId ||
                    t.Accepted.Kind!="field_outing" || t.Accepted.ResidentId!=id || t.Accepted.Tick!=start ||
                    t.Accepted.Id!=t.Invitation.Id+1 || t.Accepted.Id>eventId || t.WageOpportunity<0 ||
                    t.Arrived != -1 && (t.Arrived<start || t.Arrived>tick))
                    throw new InvalidDataException("Invalid field trip consent, time or household.");
                var room=Academia.Wards[t.Ward];
                if (t.Inquiry!=null)
                {
                    ValidateInquiryTrip(t,child);
                    return;
                }
                var source=room.Lessons.Find(l=>l.PupilRecord.Id==t.Source);
                if (source==null || source.Class.Paper!=t.Paper || source.Class.Pupil!=t.Guardian || source.Class.End>=start ||
                    t.Invitation.Summary!=$"I offered to take resident {id} to the ward {t.Ward} bench for paper {t.Paper}, which resident {source.Class.Teacher} taught me.")
                    throw new InvalidDataException("Field tutor lacks the prior personal source.");
                if (t.Testing && (pupil.Lesson is not {} lesson || lesson.Trip.Guardian!=t.Guardian ||
                    lesson.Trip.Paper!=t.Paper || lesson.Learner.Tick/DayMinutes>=start/DayMinutes || lesson.Trip.Setting==t.Setting))
                    throw new InvalidDataException("Child prediction lacks a prior field lesson.");
                int? prediction=t.Testing && t.Arrived>=0 ?
                    BenchExpressions.Lookup(room.Papers.Single(p=>p.Number==t.Paper).Model).Values[t.Setting] : null;
                if (prediction!=t.Prediction) throw new InvalidDataException("Invalid prospective child prediction.");
            }
            void Result(FieldOutcome r,bool testing)
            {
                var t=r.Trip;
                Trip(t);
                int actual=MeasureBeam(8-BenchExpressions.Flexible(t.Setting),BenchExpressions.Load(t.Setting));
                int finish=t.Arrived+PlazaMinutes;
                if (t.Testing!=testing || t.Arrived<0 || finish>tick || r.Measured!=actual || r.Learner.Tick!=finish ||
                    r.Learner.ResidentId!=id || r.Learner.Kind!=(testing?"child_field_test":"child_field_lesson") ||
                    r.Learner.Id<=t.Accepted.Id || r.Guardian.Tick!=finish || r.Guardian.Kind!="field_witness" ||
                    r.Guardian.ResidentId!=t.Guardian || r.Guardian.Id!=r.Learner.Id+1 || r.Guardian.Id>residents[t.Guardian-1].LastEventId ||
                    r.Learner.Summary!=FieldWords(t,actual) || r.Guardian.Summary!=WitnessWords(id,actual))
                    throw new InvalidDataException("Invalid field measurement or witness receipt.");
            }
            if (PeerSchool?.Pupils.GetValueOrDefault(id) is {} research)
                foreach (var outcome in new[] {research.First,research.Retry,research.Independent,research.Applied})
                    if (outcome!=null) Result(outcome,true);
            if (pupil.Lesson is {} taught) Result(taught,false);
            if (pupil.FirstTrial is {} first) Result(first,true);
            if (pupil.LastTrial is {} last) Result(last,true);
            if (pupil.Current is not {} trip)
            {
                if (pupil.Returning) throw new InvalidDataException("Missing returning household.");
                continue;
            }
            Trip(trip);
            int index=trip.Guardian-1;
            if (IsDeceased(id) || child.With!=trip.Guardian || child.Active!=null || Pupil(child)?.Current!=null)
                throw new InvalidDataException("Field pupil is unavailable.");
            string activity=Town.Activity[index];
            bool returning=activity=="returning from the plaza";
            bool here=activity=="at the plaza";
            if (!here && !returning && (activity!="going to the plaza" || pupil.Returning || trip.Arrived!=-1) ||
                returning && !pupil.Returning || !returning && Town.Culture!.Reservation[index]!=trip.Ward ||
                here && (residents[index].Place!=Town.Culture!.Venue[trip.Ward] ||
                    Academia.Wards[trip.Ward].OccupiedUntil.GetValueOrDefault(trip.Guardian)!=Town.NextDue[index] ||
                    (trip.Arrived<0)!=pupil.Returning || !pupil.Returning && (trip.Arrived+PlazaMinutes!=Town.NextDue[index] ||
                        Academia.Wards[trip.Ward].Bench!=null || !occupied.Add(trip.Ward))))
                throw new InvalidDataException("Escorted field appointment disagrees with the calendar.");
        }
    }

    private static string FieldWords(FamilyFieldTrip trip,int actual) => trip.Testing ?
        $"I predicted {trip.Prediction} and measured {actual} on setting {trip.Setting}." :
        $"Resident {trip.Guardian} showed me paper {trip.Paper} at the ward bench. I saw {actual} on setting {trip.Setting}.";
    private static string WitnessWords(int child,int actual) => $"I was at the bench with resident {child} and saw the reading of {actual}.";
}
