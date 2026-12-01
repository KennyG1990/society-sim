namespace Brickward.CombinedLoad;

public sealed record BenchDatum(int Actor, int At, int Setting, int Bend, string Source);
public sealed record BenchPlan(int Actor, string Role, int Paper, int Setting, int Started, int? Forecast, int? Alternative);
public sealed record BenchRun(BenchPlan Plan, int Finished, int Measured, CityEvent Receipt);
public sealed record SciencePaper(int Number, int Author, int Filed, int Samples, int Budget, string Model, string Rival, CityEvent Receipt);
public sealed record Tutorial(int Paper, int Teacher, int Pupil, int Start, int End)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long Notice { get; init; }
}
public sealed record Taught(Tutorial Class, CityEvent PupilRecord, CityEvent TeacherRecord);
public sealed record SurveyUse(int Actor, int At, int Site, int Setting, int Pupil, int Paper, CityEvent Receipt);
public sealed class AcademyWard
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<BenchRun>? PersonalTrials { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StudyNotice? Notice { get; set; }
    public List<BenchRun> Log { get; set; } = [];
    public List<SciencePaper> Papers { get; set; } = [];
    public SortedDictionary<int,int> Requests { get; set; } = [];
    public List<Taught> Lessons { get; set; } = [];
    public SortedDictionary<int,int> OccupiedUntil { get; set; } = [];
    public BenchPlan? Bench { get; set; }
    public Tutorial? Class { get; set; }
    public SurveyUse? FirstUse { get; set; }
    public long SurveyUses { get; set; }
}
public sealed class AcademyState
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PracticeOpened { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SelfDirected { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CanPostMeeting { get; init; }
    public bool Teaching { get; set; }
    public bool Apply { get; set; } = true;
    public AcademyWard[] Wards { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private AcademyState? Academia => Library?.Academy;
    private const int MaxPapers = 8, MaxLessons = 64;
    private static int PaperNumber(int ward, int index) => 1001 + ward*MaxPapers + index;
    public void EnableAcademy(string mode, bool founding)
    {
        if (!founding || Library is not { Open: true } shelf || mode is not ("open" or "no-classes" or "field-peers" or "field-solo" or "field-circles"))
            throw new ArgumentException("Found an open field library and choose an academic or field learning profile.");
        shelf.Academy = new() { Teaching = mode is "open" or "field-peers" or "field-circles",
            SelfDirected = mode is "field-peers" or "field-solo" or "field-circles", CanPostMeeting = mode=="field-circles",
            Wards = Enumerable.Range(0,DistrictCount).Select(_ => new AcademyWard()).ToArray() };
    }
    public void SetAcademicPractice(string mode)
    {
        if (Academia is not {} a || mode is not ("on" or "off")) throw new ArgumentException("Choose --practice on|off in an academic town.");
        a.Apply = mode == "on";
    }
    private CityEvent AcademicReceipt(int id, string kind, string words)
    {
        Emit(id-1, kind, words);
        return Town.Memories[id-1][^1];
    }

    private List<BenchDatum> FiledData(int ward, int at)
    {
        var data = new List<BenchDatum>();
        foreach (var trial in Needs!.Wards[ward].MaterialTrials)
        {
            if (trial == null || trial.Tick >= at) continue;
            int flex = 8 - trial.StiffPieces;
            data.Add(new(trial.AuthorId,trial.Tick,flex,trial.AtOne,"materials paper"));
            data.Add(new(trial.AuthorId,trial.Tick,9+flex,trial.AtTwo,"materials paper"));
            if (trial.Review is {} peer && peer.Tick < at)
                data.Add(new(peer.ReviewerId,peer.Tick,18+flex,peer.Measured,"materials review"));
        }
        foreach (var r in Academia!.Wards[ward].Log.Where(r=>r.Finished<at))
            data.Add(new(r.Plan.Actor,r.Finished,r.Plan.Setting,r.Measured,"academic bench"));
        return data;
    }

    private static BenchRun? ReviewOf(AcademyWard w, int paper) =>
        w.Log.Find(r => r.Plan.Paper == paper && r.Plan.Role == "review");
    private static bool Passed(BenchRun r) => r.Plan.Forecast == r.Measured;
    private static BenchRun? AppliedEvidence(AcademyWard ward, int actor, int paper, int through)
    {
        bool Matches(BenchRun r) => r.Plan.Actor == actor && r.Plan.Paper == paper && r.Finished <= through && Passed(r);
        return ward.Log.Find(r => r.Plan.Role == "application" && Matches(r)) ?? ward.PersonalTrials?.Find(r => Matches(r));
    }
    private static bool Qualified(AcademyWard w, SciencePaper p, int id, BenchRun review, int through) =>
        id == p.Author || id == review.Plan.Actor || AppliedEvidence(w,id,p.Number,through) != null;
    private int SearchBudget(int reasoning) => Physics != null && reasoning >= 65 ? 7 : reasoning >= 35 ? 5 : 3;

    private bool TryClass(AcademyWard w, int ward, int arriving, SciencePaper p, BenchRun review, long notice=0)
    {
        if (!Academia!.Teaching || w.Class != null || w.Lessons.Count >= MaxLessons || w.Requests.Count < (Academia.SelfDirected ? 1 : 2)) return false;
        bool teaches = Qualified(w, p, arriving, review, tick);
        foreach (int present in Town.Culture!.Present[ward])
        {
            if (present == arriving || w.OccupiedUntil.GetValueOrDefault(present) >= tick ||
                Town.NextDue[present-1] - tick < 10 || Qualified(w,p,present,review,tick) == teaches) continue;
            int teacher = teaches ? arriving : present, pupil = teaches ? present : arriving;
            if (!w.Requests.TryGetValue(pupil, out int requested) || requested / DayMinutes >= tick / DayMinutes ||
                w.Lessons.Any(t => t.Class.Pupil == pupil && t.Class.Paper == p.Number)) continue;
            if (Academia.SelfDirected && (!MistakeBefore(w,pupil,p.Number,requested) ||
                DailyDraw(teacher-1,tick/DayMinutes,8239) >= Math.Clamp(SharingPreference(teacher-1)+20,15,95))) continue;
            w.Class = new(p.Number, teacher, pupil, tick, Math.Min(Town.NextDue[present-1],Town.NextDue[arriving-1])) { Notice=notice };
            w.OccupiedUntil[teacher] = Town.NextDue[teacher-1];
            w.OccupiedUntil[pupil] = Town.NextDue[pupil-1];
            return true;
        }
        return false;
    }

    private void StartAcademicVisit(int i, int ward)
    {
        if (Academia is not {} a) return;
        var w = a.Wards[ward];
        int id = i+1;
        if (w.OccupiedUntil.GetValueOrDefault(id) >= tick) return;
        if (VisitTimingRig(i, ward))
        {
            w.OccupiedUntil[id] = Town.NextDue[i];
            return;
        }
        int curiosity = Needs!.People[i].Curiosity, reasoning = DailyDraw(i,0,2741);
        bool investigates = DailyDraw(i,tick,3911) < 25 + (curiosity+reasoning)/3;
        if (!investigates && !a.CanPostMeeting) return;
        var p = w.Papers.LastOrDefault();
        var review = p == null ? null : ReviewOf(w,p.Number);
        bool supported = review != null && Passed(review);
        bool challenged = supported && w.Log.Count(r => r.Plan.Paper == p!.Number && r.Plan.Role == "application" && !Passed(r)) >= 2;
        if (a.CanPostMeeting && supported && !challenged && VisitStudyNotice(w,ward,id,p!,review!)) return;
        if (!investigates) return;
        if (p != null && supported && !challenged)
        {
            if (!Qualified(w,p,id,review!,tick) && w.Requests.Count < MaxLessons && (!a.SelfDirected ||
                MistakeBefore(w,id,p.Number,tick) && DailyDraw(i,tick/DayMinutes,8237) < 35+curiosity/2))
                w.Requests.TryAdd(id,tick);
            if (TryClass(w,ward,id,p,review!)) return;
        }
        if (w.Bench != null || FamilyUsingBench(ward)) return;
        if (a.PracticeOpened.HasValue && PlanPersonalTrial(w,ward,id,tick) is {} practice)
        {
            w.Bench = practice;
            w.OccupiedUntil[id] = Town.NextDue[i];
            return;
        }
        if (w.Papers.Count >= MaxPapers && review != null && !supported) return;
        int offset = (int)(SocialDraw(id,ward,tick,3917) % BenchExpressions.Cases);
        var data = FiledData(ward,tick);
        var fresh = BenchExpressions.FreshControls(data,offset).Where(k => !w.Log.Any(r => r.Plan.Setting == k)).ToArray();
        if (fresh.Length == 0) return;
        int setting = fresh[0];
        string role;
        if (data.Count < 5)
        {
            role = "measurement";
            if (data.Count == 1)
                setting = fresh.FirstOrDefault(k => BenchExpressions.Flexible(k) == BenchExpressions.Flexible(data[0].Setting),setting);
            if (data.Count == 2)
                setting = fresh.FirstOrDefault(k => BenchExpressions.Load(k) == BenchExpressions.Load(data[1].Setting) &&
                    BenchExpressions.Flexible(k) != BenchExpressions.Flexible(data[1].Setting),setting);
        }
        else if (p == null || review != null && (!supported || challenged))
        {
            if (w.Papers.Count >= MaxPapers) return;
            int budget = SearchBudget(reasoning);
            var (lead,rival) = BenchExpressions.Fit(data,budget);
            int number = PaperNumber(ward,w.Papers.Count);
            var receipt = AcademicReceipt(id,"science_paper",ProposalAccount(number, data.Count, lead, rival));
            w.Papers.Add(new(number,id,tick,data.Count,budget,lead.Code,rival.Code,receipt));
            w.OccupiedUntil[id] = Town.NextDue[i];
            return;
        }
        else if (review == null)
        {
            if (p.Author == id || p.Filed >= tick) return;
            role = "review";
            var lead = BenchExpressions.Lookup(p.Model);
            var rival = BenchExpressions.Lookup(p.Rival);
            var separating = fresh.Where(k => lead.Values[k] != rival.Values[k]).ToArray();
            if (separating.Length == 0) return;
            setting = separating[0];
        }
        else
        {
            bool hadLesson = w.Lessons.Any(l => l.Class.Pupil == id && l.Class.Paper == p.Number && l.Class.End/DayMinutes < tick/DayMinutes);
            if (!hadLesson && a.SelfDirected && supported && review!.Finished<tick && !Qualified(w,p,id,review,tick))
            {
                var previous = w.Log.LastOrDefault(r=>r.Plan.Actor==id && r.Plan.Role=="unaided" && r.Plan.Paper==p.Number);
                if (previous != null && (Passed(previous) || previous.Finished/DayMinutes >= tick/DayMinutes)) return;
                if (previous != null)
                    setting = fresh.FirstOrDefault(k=>BenchExpressions.Flexible(k)==BenchExpressions.Flexible(previous.Plan.Setting),setting);
                w.Bench = new(id,"unaided",p.Number,setting,tick,UnaidedForecast(data,previous,setting),null);
                w.OccupiedUntil[id] = Town.NextDue[i];
                return;
            }
            if (!hadLesson || w.Log.Any(r => r.Plan.Actor == id && r.Plan.Role == "application" && r.Plan.Paper == p.Number)) return;
            role = "application";
            // Civil field instruments need a support that bends near eighteen marks under the chosen load.
            // The pupil chooses a mix using the taught expression before anyone touches the rig.
            int load = BenchExpressions.Load(setting);
            setting = fresh.Where(k => BenchExpressions.Load(k)==load)
                .MinBy(k => Math.Abs(BenchExpressions.Lookup(p.Model).Values[k]-18));
        }
        w.Bench = new(id,role,p?.Number ?? 0,setting,tick,
            p == null ? null : BenchExpressions.Lookup(p.Model).Values[setting],
            p == null ? null : BenchExpressions.Lookup(p.Rival).Values[setting]);
        w.OccupiedUntil[id] = Town.NextDue[i];
    }

    private static bool MistakeBefore(AcademyWard ward,int learner,int paper,int when) =>
        ward.Log.Any(r=>r.Plan.Role=="unaided" && r.Plan.Actor==learner && r.Plan.Paper==paper &&
            !Passed(r) && r.Finished/DayMinutes<when/DayMinutes);

    private static int UnaidedForecast(List<BenchDatum> available, BenchRun? previous, int setting)
    {
        // A first attempt borrows a nearby public reading. After a miss, try scaling one's own reading by load.
        if (previous != null)
            return previous.Measured * BenchExpressions.Load(setting) / BenchExpressions.Load(previous.Plan.Setting);
        int Distance(BenchDatum datum) => Math.Abs(BenchExpressions.Load(datum.Setting)-BenchExpressions.Load(setting)) +
            Math.Abs(BenchExpressions.Flexible(datum.Setting)-BenchExpressions.Flexible(setting));
        return available.OrderBy(Distance).ThenByDescending(d=>d.At).First().Bend;
    }

    private bool FinishAcademicVisit(int i, int ward)
    {
        if (Academia is not {} a) return false;
        var w = a.Wards[ward];
        int id = i+1;
        FinishChoiceReading(i,ward);
        if (w.Class is {} lesson && lesson.End == tick && (lesson.Teacher == id || lesson.Pupil == id))
        {
            int other = lesson.Teacher == id ? lesson.Pupil : lesson.Teacher;
            if (!Town.Culture!.Present[ward].Contains(other) || residents[other-1].Place != residents[i].Place)
                throw new InvalidOperationException("A lesson requires both people at the shelf.");
            var p = w.Papers.Single(p => p.Number == lesson.Paper);
            w.Lessons.Add(new(lesson, AcademicReceipt(lesson.Pupil, "science_lesson", PupilAccount(ward, lesson, p)),
                AcademicReceipt(lesson.Teacher, "science_teaching", TeacherAccount(lesson, p))));
            w.Class = null;
        }
        if (w.Bench is {} b && b.Actor == id)
        {
            int load = BenchExpressions.Load(b.Setting), flex = BenchExpressions.Flexible(b.Setting);
            int actual = MeasureBeam(8-flex,load);
            string words = BenchAccount(ward,b,actual);
            var trial = new BenchRun(b,tick,actual,AcademicReceipt(id,"science_"+b.Role,words));
            if (b.Role == "practice") (w.PersonalTrials ??= []).Add(trial);
            else w.Log.Add(trial);
            w.Bench = null;
        }
        return w.OccupiedUntil.Remove(id);
    }

    private static string ProposalAccount(int number, int samples, BenchExpressions.Model lead, BenchExpressions.Model rival) =>
        $"I proposed {lead.Text} for bend from {samples} filed measurements. The competing expression was {rival.Text}. Field paper {number}.";

    private static string PupilAccount(int ward, Tutorial lesson, SciencePaper paper) =>
        $"Resident {lesson.Teacher} taught me {BenchExpressions.Lookup(paper.Model).Text} from field paper {paper.Number} at the ward {ward} shelf.";

    private static string TeacherAccount(Tutorial lesson, SciencePaper paper) =>
        $"I taught resident {lesson.Pupil} the tested expression {BenchExpressions.Lookup(paper.Model).Text} from field paper {paper.Number}.";

    private static string BenchAccount(int ward, BenchPlan b, int actual)
    {
        string expectation = b.Role=="unaided" ? $" Working on my own, I predicted {b.Forecast} before testing." :
            b.Forecast.HasValue ? $" I predicted {b.Forecast} before testing. The rival predicted {b.Alternative}." : "";
        int flexible=BenchExpressions.Flexible(b.Setting);
        string pieces=flexible==1 ? "piece" : "pieces";
        return $"I set {flexible} flexible {pieces} under load {BenchExpressions.Load(b.Setting)} in ward {ward}.{expectation} I measured {actual} marks of bend.";
    }

    private int SurveyCalibration(int i, int ward, int site)
    {
        if (Academia is not { Apply: true } a) return 0;
        var w = a.Wards[ward];
        var proof = w.Log.Find(r => (r.Plan.Role=="application" || a.SelfDirected && r.Plan.Role=="unaided") &&
            (!a.SelfDirected || r.Finished<tick) && Passed(r) && Math.Abs(r.Measured-18) <= 2);
        if (proof == null) return 0;
        w.SurveyUses++;
        if (w.FirstUse == null)
        {
            var receipt = AcademicReceipt(i+1,"science_use",proof.Plan.Role=="unaided" ?
                $"I reused resident {proof.Plan.Actor}'s independently measured setup at the ward bench, saving five minutes of alignment." :
                $"I reused resident {proof.Plan.Actor}'s checked survey setup from paper {proof.Plan.Paper}, saving five minutes of alignment.");
            w.FirstUse = new(i+1,tick,site,proof.Plan.Setting,proof.Plan.Actor,proof.Plan.Paper,receipt);
        }
        return 5;
    }
}
