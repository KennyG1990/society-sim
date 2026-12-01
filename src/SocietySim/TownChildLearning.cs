namespace Brickward.CombinedLoad;

public sealed record LearningSession(int Child, int Guardian, int Teacher, int Home, int Practice, int Start, int End,
    long Source, CityEvent Began);
public sealed record LearningResult(LearningSession Session, CityEvent ChildReceipt, CityEvent AdultReceipt);
public sealed class PupilRecord
{
    public int Missed { get; set; }
    public int Refused { get; set; }
    public int Performances { get; set; }
    public LearningSession? Current { get; set; }
    public LearningResult? Lesson { get; set; }
    public LearningResult? FirstUse { get; set; }
    public LearningResult? LatestUse { get; set; }
}
public sealed class ChildLearningState
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FamilyFieldState? Field { get; set; }
    public bool Open { get; init; }
    public int Opened { get; init; }
    public SortedDictionary<int,PupilRecord> Pupils { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const int FirstSchoolDay = 6 * YearDays, LessonMinutes = 24, PracticeMinutes = 12;
    private const string TeachingChild = "teaching at home";
    public ChildLearningState? ChildLearning => Families?.Learning;
    private PupilRecord? Pupil(CityChild c) => ChildLearning?.Pupils.GetValueOrDefault(c.Id);
    private static bool SchoolAge(CityChild c, int day) =>
        day - c.Birth.Tick / DayMinutes is >= FirstSchoolDay and < AdultDays;

    public void SetChildLessons(string mode)
    {
        if (mode is not ("open" or "closed") || Families is not { Proceed: true } f || Town.Culture == null || hasPartialAdvance)
            throw new ArgumentException("Choose --child-lessons closed or open on a settled town with births and plaza culture.");
        if (f.Learning is {} existing && existing.Open != (mode == "open"))
            throw new ArgumentException("Restore the original checkpoint to change child lessons.");
        f.Learning ??= new() { Open = mode == "open", Opened = tick };
    }

    private bool GuardianHomeUntil(CityChild c, int home, int end) =>
        residents[c.With - 1].Place == home && Town.Activity[c.With - 1] == "at home" && Town.NextDue[c.With - 1] > end;

    // Called on a real arrival after the resident has dealt with court and supper.
    private bool TryTeachAtHome(int i)
    {
        if (ChildLearning is not { Open: true } school || ChildOf(i+1) is not {} c || c.With == i+1 ||
            FamilyField?.Pupils.GetValueOrDefault(c.Id)?.Current!=null ||
            !SchoolAge(c, tick / DayMinutes) || TooWeakToStudy(c.Id) || Town.Culture!.Practice[i] == 0 || !FitForAppointment(i, LessonMinutes) ||
            tick % DayMinutes + LessonMinutes >= DayMinutes || residents[i].Place != residents[i].Home) return false;
        if (!school.Pupils.TryGetValue(c.Id, out var pupil)) school.Pupils.Add(c.Id, pupil = new());
        if (pupil.Current != null || pupil.Lesson != null) return false;
        int home = residents[i].Home, end = tick + LessonMinutes;
        if (home != ChildHome(c) || !GuardianHomeUntil(c, home, end)) { pupil.Missed++; return false; }
        int practice = Town.Culture.Practice[i];
        int taste = 1 + PlazaDraw(c.Id, c.BirthHome, 37) % 3;
        if (PlazaDraw(c.Id, tick / DayMinutes, 581) >= 55 + (taste == practice ? 20 : 0) - c.Hunger / 5 ||
            DailyDraw(i, tick / DayMinutes, 582) >= Math.Clamp(SharingPreference(i) + 15 - residents[i].Fatigue / 4, 10, 95))
        { pupil.Refused++; return false; }
        var start = HouseholdNote(i, "family_lesson_start", $"I set aside {LessonMinutes} minutes to teach child {c.Id} the {PracticeNames[practice]} at home.");
        pupil.Current = new(c.Id, c.With, i+1, home, practice, tick, end, Town.Culture.Learnt[i]?.Id ?? 0, start);
        Enqueue(ActionKind.FamilyLessonFinish, i, end);
        return true;
    }

    private void TryPracticeAtHome(CityChild c, int day)
    {
        if (!SchoolAge(c, day) || TooWeakToStudy(c.Id) || FamilyField?.Pupils.GetValueOrDefault(c.Id)?.Current!=null ||
            Pupil(c) is not { Lesson: {} learned, Current: null } pupil ||
            learned.ChildReceipt.Tick / DayMinutes >= day || pupil.LatestUse?.Session.Start / DayMinutes == day ||
            tick % DayMinutes < CareStart || tick % DayMinutes >= LastBooking ||
            !GuardianHomeUntil(c, ChildHome(c), tick + PracticeMinutes)) return;
        // The same daily preference applies at breakfast and on returning home. An unavailable
        // morning does not consume the opportunity, and repeated bookings cannot force a yes.
        if (PlazaDraw(c.Id, day, 583) >= 72 - c.Hunger / 3) return;
        int practice = learned.Session.Practice;
        var start = new CityEvent(++eventId, tick, c.Id, "family_practice_start", $"I chose to practice the {PracticeNames[practice]} at home today.");
        pupil.Current = new(c.Id, c.With, 0, ChildHome(c), practice, tick, tick+PracticeMinutes, learned.ChildReceipt.Id, start);
        // This appointment belongs to the child. It does not occupy the escort's calendar.
        Enqueue(ActionKind.ChildPracticeFinish, c.With-1, tick+PracticeMinutes);
    }

    private void FinishLearning(int i, bool teaching)
    {
        var child = ChildOf(i+1) ?? throw new InvalidDataException("Missing pupil for a home appointment.");
        var pupil = Pupil(child);
        if (pupil?.Current is not {} s || s.End != tick || (teaching ? s.Teacher : s.Guardian) != i+1 ||
            (s.Teacher > 0) != teaching || child.With != s.Guardian || !GuardianHomeUntil(child, s.Home, tick) ||
            residents[i].Place != s.Home) throw new InvalidDataException("Learning requires continuous attendance at home.");
        string name = PracticeNames[s.Practice];
        var own = new CityEvent(++eventId, tick, child.Id, teaching ? "family_learned" : "family_performed",
            teaching ? $"Resident {s.Teacher} showed me the {name} at home. We spent {LessonMinutes} minutes together."
                     : $"I spent {PracticeMinutes} minutes performing the {name} I learned from resident {pupil.Lesson!.Session.Teacher}.");
        var observed = HouseholdNote(i, teaching ? "family_taught" : "family_heard",
            teaching ? $"I finished teaching child {child.Id} the {name}." : $"I saw child {child.Id} practice the {name} at home.");
        var result = new LearningResult(s, own, observed);
        if (teaching) pupil.Lesson = result;
        else { pupil.FirstUse ??= result; pupil.LatestUse = result; pupil.Performances++; }
        pupil.Current = null;
    }

    private IEnumerable<CityEvent> LearningMemories(CityChild c, int id)
    {
        foreach (var receipt in FamilyFieldMemories(c,id)) yield return receipt;
        if (Pupil(c) is not {} p) yield break;
        if (p.Current?.Began is {} began && began.ResidentId == id) yield return began;
        foreach (var result in new[] {p.Lesson, p.FirstUse, p.LatestUse})
        {
            if (result == null) continue;
            if (result.Session.Began.ResidentId == id) yield return result.Session.Began;
            if (result.ChildReceipt.ResidentId == id) yield return result.ChildReceipt;
            if (result.AdultReceipt.ResidentId == id) yield return result.AdultReceipt;
        }
    }

    private void CheckTeacherDue(string kind, int index, int due)
    {
        if (ChildLearning == null && kind != nameof(ActionKind.FamilyLessonFinish)) return;
        var s = ChildOf(index+1) is {} c ? Pupil(c)?.Current : null;
        if ((kind == nameof(ActionKind.FamilyLessonFinish)) != (s?.Teacher == index+1) ||
            kind == nameof(ActionKind.FamilyLessonFinish) && s?.End != due)
            throw new InvalidDataException("Teacher calendar and household lesson disagree.");
    }

    private void CheckChildPracticeDue(DueImage e, HashSet<int> seen)
    {
        if (ChildOf(e.Index+1) is not {} child || Pupil(child)?.Current is not { Teacher: 0 } s ||
            s.Guardian != e.Index+1 || s.End != e.Tick || !seen.Add(child.Id))
            throw new InvalidDataException("Child practice calendar and family's attendance disagree.");
    }

    private void VerifyLearning()
    {
        if (ChildLearning is not {} school) return;
        VerifyFamilyField();
        if (Town.Culture is not {} culture || !Families!.Proceed || school.Opened < Families.Opened || school.Opened > tick ||
            !school.Open && school.Pupils.Count != 0) throw new InvalidDataException("Invalid home learning profile.");
        foreach (var (id,p) in school.Pupils)
        {
            if (BornResident(id) is not {} c || tick / DayMinutes - c.Birth.Tick / DayMinutes < FirstSchoolDay ||
                p.Performances < 0 || p.Missed < 0 || p.Refused < 0 || (p.FirstUse == null) != (p.Performances == 0) ||
                (p.LatestUse == null) != (p.Performances == 0) || p.FirstUse?.ChildReceipt.Id > p.LatestUse?.ChildReceipt.Id ||
                p.Performances == 1 && p.FirstUse != p.LatestUse ||
                p.Performances > 1 && p.FirstUse!.Session.Start / DayMinutes >= p.LatestUse!.Session.Start / DayMinutes)
                throw new InvalidDataException("Inconsistent pupil history.");
            void Session(LearningSession s, bool teaching)
            {
                int actor = teaching ? s.Teacher : id;
                if (s.Child != id || s.Guardian != c.Parent && s.Guardian != c.OtherParent || (s.Teacher > 0) != teaching ||
                    s.Start < school.Opened || s.Start > tick || !SchoolAge(c, s.Start / DayMinutes) ||
                    s.End != s.Start + (teaching ? LessonMinutes : PracticeMinutes) || s.End / DayMinutes != s.Start / DayMinutes ||
                    s.Practice is < 1 or > 3 || s.Began.ResidentId != actor || s.Began.Tick != s.Start ||
                    s.Began.Id <= c.Birth.Id || s.Began.Id > eventId || s.Began.Kind != (teaching ? "family_lesson_start" : "family_practice_start") ||
                    s.Home != HomeAtReceipt(s.Guardian, s.Start, s.Began.Id)) throw new InvalidDataException("Invalid child learning session.");
                if (teaching)
                {
                    if (s.Teacher != (s.Guardian == c.Parent ? c.OtherParent : c.Parent) ||
                        s.Home != HomeAtReceipt(s.Teacher, s.Start, s.Began.Id) ||
                        culture.Practice[s.Teacher-1] != s.Practice || s.Source != (culture.Learnt[s.Teacher-1]?.Id ?? 0) ||
                        s.Source >= s.Began.Id) throw new InvalidDataException("Lesson lacks a knowledgeable local teacher.");
                }
                else if (p.Lesson is not {} l || l.ChildReceipt.Id != s.Source || s.Practice != l.Session.Practice ||
                    s.Start / DayMinutes <= l.ChildReceipt.Tick / DayMinutes || s.Teacher != 0)
                    throw new InvalidDataException("Child performance lacks an earlier personal lesson.");
            }
            void Result(LearningResult r, bool teaching)
            {
                Session(r.Session, teaching);
                if (r.Session.End > tick || r.ChildReceipt.Kind != (teaching ? "family_learned" : "family_performed") ||
                    r.AdultReceipt.Kind != (teaching ? "family_taught" : "family_heard") ||
                    r.ChildReceipt.Tick != r.Session.End || r.ChildReceipt.ResidentId != id ||
                    r.AdultReceipt.Tick != r.Session.End || r.AdultReceipt.ResidentId != (teaching ? r.Session.Teacher : r.Session.Guardian) ||
                    r.ChildReceipt.Id <= r.Session.Began.Id || r.AdultReceipt.Id != r.ChildReceipt.Id+1 ||
                    r.AdultReceipt.Id > residents[r.AdultReceipt.ResidentId-1].LastEventId) throw new InvalidDataException("Invalid learning receipts.");
            }
            if (p.Current is {} active)
            {
                Session(active, active.Teacher != 0);
                if (active.End <= tick || c.With != active.Guardian || !GuardianHomeUntil(c, active.Home, active.End) ||
                    active.Teacher > 0 && (p.Lesson != null || residents[active.Teacher-1].Place != active.Home ||
                    Town.Activity[active.Teacher-1] != TeachingChild))
                    throw new InvalidDataException("Child learning appointment lost a participant.");
            }
            if (p.Lesson is {} lesson) Result(lesson, true);
            if (p.FirstUse is {} first) Result(first, false);
            if (p.LatestUse is {} last) Result(last, false);
        }
    }
}
