namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private string TheoryText(AcademyWard ward, SciencePaper p)
    {
        var review = ReviewOf(ward,p.Number);
        var status = review == null ? "An independent test is outstanding." :
            $"Resident {review.Plan.Actor} set load {BenchExpressions.Load(review.Plan.Setting)} with " +
            $"{BenchExpressions.Flexible(review.Plan.Setting)} flexible pieces. I predicted {review.Plan.Forecast}, " +
            $"the alternative predicted {review.Plan.Alternative}, and the measured bend was {review.Measured}.";
        var applications = ward.Log.Where(r => r.Plan.Role=="application" && r.Plan.Paper==p.Number).ToArray();
        string pupils = string.Join("\n", applications.Select(r => $"- Resident {r.Plan.Actor} at {WhenRead(r.Finished)}. " +
            $"Predicted {r.Plan.Forecast}, observed {r.Measured} with load {BenchExpressions.Load(r.Plan.Setting)} and {BenchExpressions.Flexible(r.Plan.Setting)} flexible pieces."));
        var next = ward.Papers.Find(other => other.Number==p.Number+1);
        string revision = next == null ? "" : $"\n\nA revised proposal was filed as paper {next.Number}.";
        return $"# A rule for beam deflection\n\nField paper {p.Number} by resident {p.Author}, filed {WhenRead(p.Filed)}.\n\n" +
            $"From {p.Samples} local measurements I propose bend = {BenchExpressions.Lookup(p.Model).Text}. " +
            $"My alternative was {BenchExpressions.Lookup(p.Rival).Text}.\n\n{status}\n\n" +
            (Physics == null ? "These measurements cover the town bench and the settings recorded here." :
                "Each load step is a 100 g test mass. The gauge reads vertical movement in millimetres.") +
            (applications.Length == 0 ? "" : "\n\n## Independent student work\n\n" + pupils) + revision;
    }

    private IEnumerable<(SciencePaper Paper, AcademyWard Ward)> AcademicPapers()
    {
        if (Academia is not {} a) yield break;
        foreach (var w in a.Wards)
            foreach (var p in w.Papers) yield return (p,w);
    }

    public object AcademicReport(int? ward)
    {
        var a = Academia ?? throw new ArgumentException("This town has no academic experiment.");
        if (ward is {} d) return new { ward=d, site=Town.Culture!.Venue[d], record=a.Wards[d] };
        return new { tick, a.Teaching, a.Apply, wards=a.Wards.Select((w,d) => new {ward=d, papers=w.Papers.Count,
            measurements=w.Log.Count, refuted=w.Log.Count(r => r.Plan.Role=="review" && !Passed(r)),
            requests=w.Requests.Count, unaided=w.Log.Count(r=>r.Plan.Role=="unaided"),
            lessons=w.Lessons.Count, teachers=w.Lessons.Select(l=>l.Class.Teacher).Distinct().Count(),
            applications=w.Log.Count(r=>r.Plan.Role=="application"), w.SurveyUses, w.FirstUse }) };
    }

    private IEnumerable<(string Basis, CityEvent Source)> AcademicEvidence(int id)
    {
        if (Academia is not {} a) yield break;
        foreach (var e in DropEvidence(id)) yield return e;
        foreach (var w in a.Wards)
        {
            foreach (var p in w.Papers.Where(p=>p.Author==id)) yield return ("my hypothesis",p.Receipt);
            if (w.Notice is {} notice && notice.Founder==id) yield return ("my invitation",notice.Receipt);
            foreach (var r in w.Log.Where(r=>r.Plan.Actor==id)) yield return ("my measurement",r.Receipt);
            if (w.PersonalTrials != null)
                foreach (var r in w.PersonalTrials.Where(r => r.Plan.Actor == id)) yield return ("my practice measurement",r.Receipt);
            foreach (var t in w.Lessons)
            {
                if (t.Class.Pupil==id) yield return ("taught to me",t.PupilRecord);
                if (t.Class.Teacher==id) yield return ("my teaching",t.TeacherRecord);
            }
            if (w.FirstUse is {} use && use.Actor==id) yield return ("my fieldwork",use.Receipt);
        }
    }

    public object AcademicVoice(int id, string question)
    {
        if (question.Length > 400) throw new ArgumentException("Choose a question of at most 400 characters.");
        var terms = question.ToLowerInvariant().Split([' ','.',',','?','!'],StringSplitOptions.RemoveEmptyEntries);
        var words = terms.Where(s=>s.Length>2 && s is not ("the" or "who" or "and" or "are" or "you" or "your" or "from"))
            .Distinct(StringComparer.Ordinal).ToArray();
        bool asksTeacher = terms.Contains("who") && (terms.Contains("taught") || terms.Contains("teacher"));
        var pool = AcademicEvidence(id).Concat(FoodCustomMemories(id-1).Select(e=>(Basis:"my plaza experience",Source:e))).Concat(InquiryMemories(id).Select(e => (Basis:e.Kind switch {
            "library_read" => "read by me", "inner_reflection" => "my reflection", _ => "my record" },Source:e)))
            .Concat(Town.Memories[id-1].Select(e=>(Basis:"my record",Source:e)));
        var selected = pool.Where(e=>e.Source.ResidentId==id && e.Source.Tick<=tick).DistinctBy(e=>e.Source.Id)
            .OrderByDescending(e=>asksTeacher && e.Basis=="taught to me")
            .ThenByDescending(e=>words.Count(term=>e.Source.Summary.Contains(term,StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(e=>e.Source.Tick).ThenByDescending(e=>e.Source.Id).Take(6)
            .Select(e=>new { basis=e.Basis, receipt=e.Source.Id, at=e.Source.Tick, statement=e.Source.Summary }).ToArray();
        return new { schema="brickward.speaker.v1", speaker=id, asOf=tick, question, activity=Town.Activity[id-1],
            instructions="Answer in the first person from the supplied evidence. Attribute lessons and readings. Describe uncertainty or conflicting measurements. If evidence is missing, say so.",
            evidence=selected, responseContract=new { utterance="string", citedReceipts="subset of supplied receipt IDs" } };
    }

    private void CheckAcademy()
    {
        if (Academia is not {} a) return;
        if (a.CanPostMeeting && (!a.SelfDirected || !a.Teaching)) throw new InvalidDataException("Invalid open meeting profile.");
        if (a.PracticeOpened is int opened && (!a.SelfDirected || !a.Teaching || opened < 0 || opened > tick))
            throw new InvalidDataException("Invalid opening time for bench practice.");
        if (Library?.Open != true || a.Wards.Length != DistrictCount) throw new InvalidDataException("Invalid academy.");
        bool Person(int id) => id>0 && id<=residents.Length;
        bool Receipt(CityEvent e,int id,int time,string kind) => Person(id) && e.ResidentId==id && e.Tick==time &&
            time>=0 && time<=tick && e.Kind==kind && e.Id>0 && e.Id<=residents[id-1].LastEventId;
        for (int d=0; d<DistrictCount; d++)
        {
            var w=a.Wards[d];
            if (w.PersonalTrials is {} repeats && (a.PracticeOpened == null || repeats.Count > w.Lessons.Count ||
                repeats.Any(r => r.Plan.Role != "practice") ||
                repeats.Select(r => (r.Plan.Actor,r.Plan.Paper)).Distinct().Count() != repeats.Count) ||
                w.Log.Any(r => r.Plan.Role == "practice")) throw new InvalidDataException("Invalid personal practice archive.");
            if (w.Papers.Count>MaxPapers || w.Log.Count>BenchExpressions.Cases || w.Lessons.Count>MaxLessons ||
                w.Requests.Count>MaxLessons || w.Requests.Any(x=>!Person(x.Key)||x.Value<0||x.Value>tick) ||
                w.Log.Select(r=>r.Plan.Setting).Distinct().Count()!=w.Log.Count)
                throw new InvalidDataException("Invalid academic archive.");
            foreach (var (p,index) in w.Papers.Select((p,index)=>(p,index)))
            {
                var data=FiledData(d,p.Filed);
                if (p.Number!=PaperNumber(d,index) || p.Samples!=data.Count || p.Samples<5 ||
                    !Receipt(p.Receipt,p.Author,p.Filed,"science_paper") ||
                    p.Budget!=SearchBudget(DailyDraw(p.Author-1,0,2741)))
                    throw new InvalidDataException("Invalid academic manuscript.");
                var pair=BenchExpressions.Fit(data,p.Budget);
                if (p.Model!=pair.Lead.Code || p.Rival!=pair.Rival.Code ||
                    p.Receipt.Summary!=ProposalAccount(p.Number, p.Samples, pair.Lead, pair.Rival))
                    throw new InvalidDataException("Unsupported academic expression.");
            }
            void Plan(BenchPlan b)
            {
                if (!Person(b.Actor) || (uint)b.Setting>=BenchExpressions.Cases || b.Started<0 || b.Started>tick)
                    throw new InvalidDataException("Invalid bench intervention.");
                if (b.Role == "practice")
                {
                    if (PlanPersonalTrial(w,d,b.Actor,b.Started) != b) throw new InvalidDataException("Invalid personal bench forecast.");
                    return;
                }
                if (FiledData(d,b.Started).Any(x=>x.Setting==b.Setting)) throw new InvalidDataException("Bench setting had already been published.");
                if (b.Role=="measurement" && b.Paper==0 && b.Forecast==null && b.Alternative==null) return;
                var p=w.Papers.Find(p=>p.Number==b.Paper);
                if (b.Role=="unaided" && a.SelfDirected && p!=null)
                {
                    var reviewed=ReviewOf(w,p.Number);
                    var previous=w.Log.LastOrDefault(r=>r.Plan.Role=="unaided" && r.Plan.Actor==b.Actor &&
                        r.Plan.Paper==b.Paper && r.Finished<b.Started);
                    if (reviewed==null || !Passed(reviewed) || reviewed.Finished>=b.Started || p.Author==b.Actor ||
                        reviewed.Plan.Actor==b.Actor || w.Lessons.Any(l=>l.Class.Paper==p.Number && l.Class.Pupil==b.Actor &&
                            l.Class.End/DayMinutes<b.Started/DayMinutes) ||
                        previous!=null && (Passed(previous) || previous.Finished/DayMinutes>=b.Started/DayMinutes) ||
                        b.Alternative!=null || b.Forecast!=UnaidedForecast(FiledData(d,b.Started),previous,b.Setting))
                        throw new InvalidDataException("Unaided prediction lacks its earlier readings.");
                    return;
                }
                if (p==null || b.Started<p.Filed || b.Forecast!=BenchExpressions.Lookup(p.Model).Values[b.Setting] ||
                    b.Alternative!=BenchExpressions.Lookup(p.Rival).Values[b.Setting] ||
                    !(b.Role=="review" && p.Author!=b.Actor && b.Forecast!=b.Alternative ||
                    b.Role=="application" && w.Lessons.Any(l=>l.Class.Pupil==b.Actor && l.Class.Paper==p.Number &&
                    l.Class.End/DayMinutes<b.Started/DayMinutes)))
                    throw new InvalidDataException("Invalid scientific prediction or attribution.");
            }
            foreach (var r in w.Log.Concat(w.PersonalTrials ?? []))
            {
                Plan(r.Plan);
                if (r.Finished!=r.Plan.Started+PlazaMinutes || !Receipt(r.Receipt,r.Plan.Actor,r.Finished,"science_"+r.Plan.Role) ||
                    r.Measured!=MeasureBeam(8-BenchExpressions.Flexible(r.Plan.Setting),BenchExpressions.Load(r.Plan.Setting)) ||
                    r.Receipt.Summary!=BenchAccount(d,r.Plan,r.Measured))
                    throw new InvalidDataException("Invalid measured bench response.");
            }
            if (a.SelfDirected && w.Requests.Any(entry=>!w.Papers.Any(p=>MistakeBefore(w,entry.Key,p.Number,entry.Value))))
                throw new InvalidDataException("Request lacks a personal mistake on a previous day.");
            if (w.Notice is {} notice && (!a.CanPostMeeting || !Receipt(notice.Receipt,notice.Founder,notice.At,"study_notice") ||
                !ValidStudyNotice(w,notice))) throw new InvalidDataException("Invalid recurring study notice.");
            bool Present(int id) => Person(id) && Town.Culture!.Present[d].Contains(id) && residents[id-1].Place==Town.Culture.Venue[d];
            if (w.OccupiedUntil.Any(k=>!Present(k.Key)||Town.NextDue[k.Key-1]!=k.Value||k.Value<tick))
                throw new InvalidDataException("Invalid academic time reservation.");
            if (w.Bench is {} pending)
            {
                Plan(pending);
                if (w.OccupiedUntil.GetValueOrDefault(pending.Actor)!=pending.Started+PlazaMinutes ||
                    pending.Role != "practice" && w.Log.Any(r=>r.Plan.Setting==pending.Setting)) throw new InvalidDataException("Invalid pending experiment.");
            }
            void Lesson(Tutorial c)
            {
                var p=w.Papers.Find(p=>p.Number==c.Paper);
                var peer=ReviewOf(w,c.Paper);
                if (!a.Teaching || !Person(c.Teacher) || !Person(c.Pupil) || c.Teacher==c.Pupil ||
                    c.Notice!=0 && (w.Notice is not {} advert || advert.Receipt.Id!=c.Notice ||
                        advert.Paper!=c.Paper || !MeetingWindow(advert,c.Start)) ||
                    c.End-c.Start is <10 or >PlazaMinutes || p==null || peer==null || !Passed(peer) || peer.Finished>c.Start ||
                    !w.Requests.TryGetValue(c.Pupil,out int request) || request/DayMinutes>=c.Start/DayMinutes ||
                    a.SelfDirected && !MistakeBefore(w,c.Pupil,c.Paper,request) ||
                    !Qualified(w,p,c.Teacher,peer,c.Start))
                    throw new InvalidDataException("Invalid academic teacher or lesson.");
            }
            foreach (var l in w.Lessons)
            {
                Lesson(l.Class);
                var paper = w.Papers.Single(p => p.Number == l.Class.Paper);
                if (!Receipt(l.PupilRecord,l.Class.Pupil,l.Class.End,"science_lesson") ||
                    !Receipt(l.TeacherRecord,l.Class.Teacher,l.Class.End,"science_teaching") ||
                    l.PupilRecord.Summary != PupilAccount(d,l.Class,paper) ||
                    l.TeacherRecord.Summary != TeacherAccount(l.Class,paper))
                    throw new InvalidDataException("Invalid lesson receipts.");
            }
            if (w.Class is {} active)
            {
                Lesson(active);
                if (active.Start>tick || active.End<tick || !Present(active.Pupil) || !Present(active.Teacher) ||
                    w.OccupiedUntil.GetValueOrDefault(active.Teacher)<active.End || w.OccupiedUntil.GetValueOrDefault(active.Pupil)<active.End)
                    throw new InvalidDataException("Invalid pending class.");
            }
            if ((w.FirstUse==null)!=(w.SurveyUses==0) || w.SurveyUses<0 || w.FirstUse is {} u &&
                (!Receipt(u.Receipt,u.Actor,u.At,"science_use") || u.Site!=Town.Culture!.Venue[d] ||
                !w.Log.Any(r=>(r.Plan.Role=="application" || a.SelfDirected && r.Plan.Role=="unaided") && r.Plan.Actor==u.Pupil && r.Plan.Paper==u.Paper &&
                    r.Plan.Setting==u.Setting && r.Finished<u.At && Passed(r) && Math.Abs(r.Measured-18)<=2)))
                throw new InvalidDataException("Unproven civil calibration.");
        }
    }
}
