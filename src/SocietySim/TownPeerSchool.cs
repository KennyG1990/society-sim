namespace Brickward.CombinedLoad;

public sealed record ChildQuestion(int Shop, CityEvent Posted);
public sealed record StudyVisit(int Actor, int Child, int Shop, bool Tutor, long Source, CityEvent QuestionSeen, int Until, CityEvent Arrival);
public sealed record PeerSession(StudyVisit Family, StudyVisit Teacher, int Start, int End);
public sealed record PeerExplanation(PeerSession Session, CityEvent Learner, CityEvent Teacher, CityEvent Guardian);
public sealed class ChildInquiry
{
    public long FamilyStops { get; set; }
    public long TeacherStops { get; set; }
    public StudyVisit? FirstFamilyStop { get; set; }
    public StudyVisit? FirstTeacherStop { get; set; }
    public FieldOutcome? First { get; set; }
    public FieldOutcome? Retry { get; set; }
    public FieldOutcome? Independent { get; set; }
    public FieldOutcome? Applied { get; set; }
    public ChildQuestion? Question { get; set; }
    public CityEvent? Renewal { get; set; }
    public PeerSession? Pending { get; set; }
    public PeerExplanation? Lesson { get; set; }
}
public sealed class PeerSchoolState
{
    public int Opened { get; init; }
    public bool Share { get; init; }
    public bool FamilyTeaching { get; init; }
    public SortedDictionary<int,ChildInquiry> Pupils { get; set; } = [];
    public SortedDictionary<int,StudyVisit> Waiting { get; set; } = [];
}

public sealed partial class CitySimulation
{
    public PeerSchoolState? PeerSchool => FamilyField?.Neighbors;
    private const string PeerCounterActivity = "discussing field notes at the shop";
    private const int CounterMinutes = 35, MinimumTeachingMinutes = 10;
    private const int QuestionLifetime = 7*DayMinutes;
    private SortedSet<int>[]? schoolBoard;
    private Dictionary<(int Child,bool Tutor),StudyVisit>? counterVisits;
    private Dictionary<int,List<CityEvent>>? teacherRecollections;

    // Both indexes derive entirely from the save. A shop visit consults one child's appointments.
    private Dictionary<(int Child,bool Tutor),StudyVisit> CounterVisits() =>
        counterVisits??=PeerSchool!.Waiting.Values.ToDictionary(v=>(v.Child,v.Tutor));

    public void SetPeerSchool(string mode)
    {
        if (FamilyField is not {Outings:true} field || hasPartialAdvance || mode is not ("neighbors" or "family" or "solo"))
            throw new ArgumentException("Choose --peer-school neighbors|family|solo in a settled town with family field visits.");
        if (field.Neighbors is {} current && (current.Share!=(mode=="neighbors") || current.FamilyTeaching!=(mode!="solo")))
            throw new ArgumentException("Restore the pre-enquiry town to change access to peer instruction.");
        field.Neighbors??=new() { Opened=tick, Share=mode=="neighbors", FamilyTeaching=mode!="solo" };
    }

    private bool OfferParentMethod(CityChild child,int guardian,Taught? source)
    {
        if (PeerSchool is not {FamilyTeaching:true} school || source==null ||
            school.Pupils.GetValueOrDefault(child.Id) is not {First:{} first,Lesson:null} ||
            first.Trip.Prediction==first.Measured || first.Trip.Paper!=source.Class.Paper ||
            first.Learner.Tick/DayMinutes>=tick/DayMinutes) return false;
        return DailyDraw(guardian,tick/DayMinutes,8563)<SharingPreference(guardian) &&
            PlazaDraw(child.Id,tick/DayMinutes,8567)<50;
    }

    private (string Kind,int Paper,long Source,int Setting)? PlanChildInquiry(CityChild child,int ward)
    {
        var pupil=PeerSchool!.Pupils.GetValueOrDefault(child.Id);
        if (pupil?.First is not {} first)
            return ("unaided",0,0,PlazaDraw(child.Id,tick/DayMinutes,8317)%BenchExpressions.Cases);
        if (first.Trip.Ward!=ward || first.Trip.Prediction==first.Measured || pupil.Applied!=null) return null;
        if (pupil.Lesson is {} learned)
        {
            if (learned.Learner.Tick/DayMinutes>=tick/DayMinutes) return null;
            int step=pupil.Independent==null ? 2 : 3;
            return ("application",first.Trip.Paper,learned.Learner.Id,(first.Trip.Setting+step)%BenchExpressions.Cases);
        }
        if (pupil.Retry is {} retry)
        {
            if (pupil.Independent!=null || retry.Learner.Tick/DayMinutes>=tick/DayMinutes) return null;
            return ("independent",first.Trip.Paper,retry.Learner.Id,(first.Trip.Setting+2)%BenchExpressions.Cases);
        }
        if (first.Learner.Tick/DayMinutes>=tick/DayMinutes) return null;
        // Change load while retaining the mix, so the child's own reading offers a testable guess.
        return ("retry",first.Trip.Paper,first.Learner.Id,(first.Trip.Setting+9)%BenchExpressions.Cases);
    }

    private FamilyFieldTrip? OpenChildBench(FamilyFieldTrip trip)
    {
        if (trip.Inquiry=="unaided")
        {
            var room=Academia!.Wards[trip.Ward];
            var reading=room.Log.LastOrDefault(x=>x.Plan.Role=="review" && Passed(x) && x.Finished<tick);
            if (reading==null) return null;
            trip=trip with { Paper=reading.Plan.Paper,Source=reading.Receipt.Id,
                Setting=trip.Setting==reading.Plan.Setting ? (trip.Setting+1)%BenchExpressions.Cases : trip.Setting };
        }
        return trip with {Arrived=tick,Prediction=ChildForecast(trip)};
    }

    private int ChildForecast(FamilyFieldTrip t)
    {
        var room=Academia!.Wards[t.Ward];
        if (t.Inquiry=="unaided") return room.Log.Single(r=>r.Receipt.Id==t.Source).Measured;
        if (t.Inquiry=="application") return BenchExpressions.Lookup(room.Papers.Single(p=>p.Number==t.Paper).Model).Values[t.Setting];
        var pupil=PeerSchool!.Pupils[t.Child];
        var prior=t.Inquiry=="independent" ? pupil.Retry! : pupil.First!;
        return prior.Measured*BenchExpressions.Load(t.Setting)/BenchExpressions.Load(prior.Trip.Setting);
    }

    private void RecordChildInquiry(FieldOutcome outcome)
    {
        var pupils=PeerSchool!.Pupils;
        if (!pupils.TryGetValue(outcome.Trip.Child,out var pupil)) pupils.Add(outcome.Trip.Child,pupil=new());
        switch (outcome.Trip.Inquiry)
        {
            case "unaided": pupil.First=outcome; break;
            case "retry": pupil.Retry=outcome; break;
            case "independent": pupil.Independent=outcome; break;
            case "application": pupil.Applied=outcome; break;
            default: throw new InvalidDataException("Unknown child investigation.");
        }
    }

    private SortedSet<int>[] SchoolBoards()
    {
        if (schoolBoard!=null) return schoolBoard;
        schoolBoard=Enumerable.Range(0,ShopCount).Select(_=>new SortedSet<int>()).ToArray();
        foreach (var (child,pupil) in PeerSchool!.Pupils)
            if (pupil.Question is {} q && pupil.Lesson==null && FamilyField!.Pupils[child].Lesson==null &&
                !IsDeceased(child)) schoolBoard[q.Shop].Add(child);
        return schoolBoard;
    }

    // A tutor can explain a specific paper they actually wrote, reviewed, applied, or were taught.
    private CityEvent? TeacherSource(FieldOutcome first,int id,int before)
    {
        var room=Academia!.Wards[first.Trip.Ward];
        int number=first.Trip.Paper;
        var paper=room.Papers.Single(p=>p.Number==number);
        if (paper.Author==id && paper.Filed<before) return paper.Receipt;
        var run=room.Log.Find(r=>r.Plan.Paper==number && r.Plan.Actor==id &&
            r.Plan.Role is "review" or "application" && Passed(r) && r.Finished<before);
        if (run!=null) return run.Receipt;
        return room.Lessons.Find(l=>l.Class.Paper==number && l.Class.Pupil==id && l.Class.End<before)?.PupilRecord;
    }

    private bool TryPeerCounter(int i,int shop)
    {
        if (PeerSchool is not {Share:true} school || residents[i].Place!=shops[shop] || ShopClosedForWaste(shop) ||
            Town.HeldWage[i]!=0 || tick%DayMinutes+CounterMinutes>=LastBooking || InCustody(i)) return false;
        int id=i+1;
        var boards=SchoolBoards();
        var child=ChildOf(id);
        if (child!=null && child.With==id && SchoolAge(child,tick/DayMinutes) && !IsDeceased(child.Id) &&
            !TooWeakToStudy(child.Id) && school.Pupils.GetValueOrDefault(child.Id) is {First:{} first,Lesson:null} pupil &&
            first.Trip.Prediction!=first.Measured && FamilyField!.Pupils[child.Id].Lesson==null)
        {
            if (pupil.Question==null)
            {
                // A puzzled child can keep experimenting privately and reconsider on another day.
                int interest=70-child.Hunger/5;
                if (PlazaDraw(child.Id,tick/DayMinutes,8573)>=interest) return false;
                var note=new CityEvent(++eventId,tick,child.Id,"child_question",QuestionText(first,shop));
                pupil.Question=new(shop,note);
                boards[shop].Add(child.Id);
            }
            if (pupil.Question.Shop==shop && CanStay(id,child.Id))
            {
                var note=pupil.Renewal??pupil.Question.Posted;
                if (tick-note.Tick>=QuestionLifetime)
                    pupil.Renewal=note=new(++eventId,tick,child.Id,"child_question",QuestionText(first,shop));
                return JoinCounter(child,id,shop,false,note.Id);
            }
        }
        // An escort with their own dependent cannot also take a tutor booking for a different family.
        if (child?.With==id || boards[shop].Count==0 || !CanStay(id,0)) return false;
        foreach (int learner in boards[shop].ToArray())
        {
            var candidate=BornResident(learner)!;
            if (IsDeceased(learner) || FamilyField!.Pupils[learner].Lesson!=null) { boards[shop].Remove(learner); continue; }
            var notes=school.Pupils[learner];
            var note=notes.Renewal??notes.Question!.Posted;
            if (candidate.Parent==id || candidate.OtherParent==id || !SchoolAge(candidate,tick/DayMinutes) ||
                notes.Pending!=null || note.Tick>=tick || tick-note.Tick>=QuestionLifetime ||
                CounterVisits().ContainsKey((learner,true)) || TeacherSource(notes.First!,id,tick) is not {} source) continue;
            return JoinCounter(candidate,id,shop,true,source.Id);
        }
        return false;
    }

    private bool CanStay(int id,int child) => FitForAppointment(id-1,CounterMinutes) && !TooWeakToStudy(id) &&
        DailyDraw(id-1,tick/DayMinutes,(uint)(child==0?8549:8543))<
        Math.Clamp(SharingPreference(id-1)+30-residents[id-1].Fatigue/5,15,90);

    private bool JoinCounter(CityChild child,int id,int shop,bool tutor,long source)
    {
        var school=PeerSchool!;
        var pupil=school.Pupils[child.Id];
        var visits=CounterVisits();
        var other=visits.GetValueOrDefault((child.Id,!tutor));
        var arrived=HouseholdNote(id-1,"study_counter",tutor ?
            $"I stopped at shop {shop} to offer help with resident {child.Id}'s field question." :
            $"I stayed with resident {child.Id} at shop {shop} to look for someone familiar with the measurement.");
        var visit=new StudyVisit(id,child.Id,shop,tutor,source,pupil.Renewal??pupil.Question!.Posted,tick+CounterMinutes,arrived);
        if (tutor) { pupil.TeacherStops++; pupil.FirstTeacherStop??=visit; }
        else { pupil.FamilyStops++; pupil.FirstFamilyStop??=visit; }
        school.Waiting.Add(id,visit);
        visits.Add((child.Id,tutor),visit);
        Enqueue(ActionKind.PeerCounterFinish,id-1,visit.Until);
        if (other!=null && other.Shop==shop && other.Until-tick>=MinimumTeachingMinutes)
            pupil.Pending=new(tutor?other:visit,tutor?visit:other,tick,Math.Min(other.Until,visit.Until));
        return true;
    }

    private void FinishPeerCounter(int i)
    {
        var school=PeerSchool!;
        var visit=school.Waiting[i+1];
        var pupil=school.Pupils[visit.Child];
        if (pupil.Pending is {} meet && meet.End==tick)
        {
            var child=BornResident(visit.Child)!;
            int teacher=meet.Teacher.Actor,guardian=meet.Family.Actor,place=shops[visit.Shop];
            if (child.With!=guardian || ChildPlace(child)!=place || residents[teacher-1].Place!=place ||
                !school.Waiting.ContainsKey(guardian) || !school.Waiting.ContainsKey(teacher))
                throw new InvalidDataException("A field discussion lost an attendee.");
            var learned=new CityEvent(++eventId,tick,child.Id,"neighbor_lesson",PeerLessonText(pupil.First!,teacher));
            var taught=HouseholdNote(teacher-1,"neighbor_teaching",$"I explained the field method to resident {child.Id} at shop {visit.Shop}.");
            var observed=HouseholdNote(guardian-1,"neighbor_witness",$"I heard resident {teacher} explain the measurement to resident {child.Id}.");
            pupil.Lesson=new(meet,learned,taught,observed);
            if (teacherRecollections!=null)
            {
                if (!teacherRecollections.TryGetValue(teacher,out var own)) teacherRecollections.Add(teacher,own=[]);
                own.Add(taught);
            }
            pupil.Pending=null;
            SchoolBoards()[visit.Shop].Remove(child.Id);
        }
        CounterVisits().Remove((visit.Child,visit.Tutor));
        school.Waiting.Remove(i+1);
        if (RevisitStockedCounter(i)) return;
        BeginTrip(i,residents[i].Home,ActionKind.ArriveHome,"I headed home after the time I set aside for the field question.");
    }

    private IEnumerable<CityEvent> ChildInquiryMemories(int child,int actor)
    {
        if (PeerSchool?.Pupils.GetValueOrDefault(child) is not {} p) yield break;
        foreach (var r in new[]{p.First,p.Retry,p.Independent,p.Applied})
        {
            if (r==null) continue;
            if (child==actor) yield return r.Learner;
            if (r.Trip.Guardian==actor) yield return r.Guardian;
        }
        if (actor==child && p.Question is {} q) yield return q.Posted;
        if (actor==child && p.Renewal is {} reminder) yield return reminder;
        if (p.Lesson is not {} lesson) yield break;
        if (actor==child) yield return lesson.Learner;
        if (actor==lesson.Session.Family.Actor) yield return lesson.Guardian;
    }

    private IEnumerable<CityEvent> OutsideTeacherMemories(int id)
    {
        teacherRecollections??=PeerSchool!.Pupils.Values.Where(p=>p.Lesson!=null)
            .Select(p=>p.Lesson!.Teacher).GroupBy(r=>r.ResidentId).ToDictionary(g=>g.Key,g=>g.ToList());
        return teacherRecollections.TryGetValue(id,out var own) ? own : [];
    }

    private static string QuestionText(FieldOutcome first,int shop) =>
        $"I left my question about paper {first.Trip.Paper} at shop {shop}. I had expected {first.Trip.Prediction} and measured {first.Measured}.";

    private string PeerLessonText(FieldOutcome first,int teacher)
    {
        var paper=Academia!.Wards[first.Trip.Ward].Papers.Single(p=>p.Number==first.Trip.Paper);
        return $"Resident {teacher} showed me {BenchExpressions.Lookup(paper.Model).Text} from paper {paper.Number} after I predicted {first.Trip.Prediction} and measured {first.Measured}.";
    }
}
