namespace Brickward.CombinedLoad;

public sealed record PlazaLesson(int Tick, int TeacherId, int LearnerId, int PlazaNode, string Practice, long ReceiptId);
public sealed record PlazaReturn(int Tick, int ResidentId, int PlazaNode, long LessonReceiptId, long ChoiceReceiptId,
    int Draw, int BaseThreshold, int LearnedThreshold);

public sealed class TownCultureState
{
    public int[] Venue { get; set; } = [];
    public int[] Capacity { get; set; } = [];
    public int[] Booked { get; set; } = [];
    public List<int>[] Present { get; set; } = [];
    public long[] Visits { get; set; } = [];
    public long[] Lessons { get; set; } = [];
    public int[] Taste { get; set; } = [];
    public int[] Practice { get; set; } = [];
    public int[] Reservation { get; set; } = [];
    public CityEvent?[] Learnt { get; set; } = [];
    public int[] Teacher { get; set; } = [];
    public long AtCapacity { get; set; }
    public long PrioritizedNeeds { get; set; }
    public long MemoryChangedBookings { get; set; }
    public PlazaLesson? FirstLesson { get; set; }
    public PlazaReturn? FirstChangedBooking { get; set; }
}

public sealed partial class CitySimulation
{
    private const int EveningOpen = 1080;
    private const int LastBooking = 1230;
    private const int PlazaMinutes = 42;
    private static readonly string[] PracticeNames = ["", "circle song", "line dance", "story circle"];

    public void EnableCulture()
    {
        if (Town is null || hasPartialAdvance)
            throw new InvalidOperationException("Enable plaza life at a completed town minute.");
        if (Town.Culture != null) return;
        int n = residents.Length;
        var c = new TownCultureState {
            Venue = new int[DistrictCount], Capacity = new int[DistrictCount], Booked = new int[DistrictCount],
            Visits = new long[DistrictCount], Lessons = new long[DistrictCount],
            Present = Enumerable.Range(0, DistrictCount).Select(_ => new List<int>()).ToArray(),
            Taste = new int[n], Practice = new int[n], Reservation = Enumerable.Repeat(-1, n).ToArray(),
            Learnt = new CityEvent?[n], Teacher = new int[n]
        };
        var homes = new int[DistrictCount];
        for (int i = 0; i < n; i++)
        {
            var p = residents[i];
            homes[DistrictOfTile(p.Home)]++;
            c.Taste[i] = 1 + PlazaDraw(p.Id, p.Home, 37) % 3;
            // Initial local traditions are authored. Later residents learn by attending.
            if (PlazaDraw(p.Id, p.Work, 91) < 22) c.Practice[i] = c.Taste[i];
        }
        for (int d = 0; d < DistrictCount; d++)
        {
            c.Venue[d] = (d / DistrictsAcross * DistrictSide + DistrictSide / 2) * Roads.Size +
                         d % DistrictsAcross * DistrictSide + DistrictSide / 2;
            c.Capacity[d] = Math.Clamp(2 + homes[d] / 13, 3, 32);
        }
        Town.Culture = c;
    }

    // A named, repeatable decision draw, independent of attention budget and earlier choices.
    private static int PlazaDraw(int resident, int day, int purpose)
    {
        uint bits = unchecked((uint)resident * 0x9e3779b9U ^ (uint)day * 0x85ebca6bU ^ (uint)purpose);
        bits = unchecked((bits ^ (bits >> 16)) * 0x7feb352dU);
        return (int)((bits ^ (bits >> 15)) % 100);
    }

    partial void AfterReturnHome(int index, ref bool scheduled)
    {
        if (Division != null) ProviderReturns(index);
        if (FamilyStores != null) DeliverFamilyStore(index);
        RecordParcelArrival(index);
        HomeBallot(index);
        ReflectAtHome(index);
        if (TryCourtAppearance(index)) { scheduled = true; return; }
        if (SupperOnReturning(index)) { scheduled = true; return; }
        if (TryTeachAtHome(index)) { scheduled = true; return; }
        ScheduleHomeEvening(index, ref scheduled);
    }

    private void ScheduleHomeEvening(int index, ref bool scheduled)
    {
        if (Town?.Culture is null) return;
        int day = tick / DayMinutes;
        int district = DistrictOfTile(residents[index].Home);
        if (tick % DayMinutes >= LastBooking) return;
        if ((day + district) % 7 == 6)
        {
            CreativeEvening(index, false);
            return;
        }
        int decisionTick = day * DayMinutes + EveningOpen + PlazaDraw(index + 1, day, 194);
        Enqueue(ActionKind.TownPlazaDecide, index, Math.Max(tick + 1, decisionTick));
        scheduled = true;
    }

    private void ScheduleTomorrow(int i) =>
        Enqueue(ActionKind.LeaveHome, i, checked((tick / DayMinutes + 1) * DayMinutes + jobs[i].DepartureMinute));

    private (string, int) CultureSchedule(ActionKind kind, int i)
    {
        int plaza = Town.Culture!.Venue[DistrictOfTile(residents[i].Home)];
        return kind switch {
            ActionKind.TownPlazaDecide => ("at home", -1),
            ActionKind.TownPlazaArrive => ("going to the plaza", plaza),
            ActionKind.TownPlazaFinish => ("at the plaza", -1),
            ActionKind.TownPlazaHome => ("returning from the plaza", residents[i].Home),
            _ => throw new InvalidDataException("Unknown plaza appointment.")
        };
    }

    private (string, int) CultureSchedule(string kind, int i)
    {
        if (!Enum.TryParse<ActionKind>(kind, out var action) || action.ToString() != kind || Town.Culture is null)
            throw new InvalidDataException("Unknown or disabled plaza appointment.");
        return CultureSchedule(action, i);
    }

    private bool RunCultureAction(ScheduledAction a)
    {
        if (a.Kind is not (ActionKind.TownPlazaDecide or ActionKind.TownPlazaArrive or
                           ActionKind.TownPlazaFinish or ActionKind.TownPlazaHome)) return false;
        var c = Town.Culture ?? throw new InvalidDataException("A plaza appointment requires a cultural district.");
        int i = a.Index, id = i + 1, d = DistrictOfTile(residents[i].Home);
        switch (a.Kind)
        {
            case ActionKind.TownPlazaDecide:
                ChoosePlaza(i, d, c);
                break;
            case ActionKind.TownPlazaArrive:
                if (c.Reservation[i] != d) throw new InvalidDataException("No seat reserved.");
                EndTrip(i, c.Venue[d], "I reached the district plaza.");
                c.Present[d].Add(id);
                RecordNewSeatUse(i, d);
                c.Visits[d]++;
                if (FieldWardForGuardian(i) is { Current:{} trip } family)
                {
                    Enqueue(ActionKind.TownPlazaFinish,i,tick+PlazaMinutes);
                    ArriveFamilyField(i,family,trip);
                    break;
                }
                RequestFoodAtPlaza(i, d, c);
                EncounterAtPlaza(i, d, c);
                CreativeEvening(i, true);
                Enqueue(ActionKind.TownPlazaFinish, i, tick + PlazaMinutes);
                StartAcademicVisit(i, d);
                break;
            case ActionKind.TownPlazaFinish:
                if (c.Reservation[i] != d || residents[i].Place != c.Venue[d] || !c.Present[d].Remove(id))
                    throw new InvalidDataException("A plaza visit cannot finish without attendance.");
                if (FieldWardForGuardian(i) is { Current:{} leaving } visitor)
                {
                    FinishFamilyField(i,visitor,leaving);
                    c.Booked[d]--; // release the dependent's seat as well as the adult's below
                }
                else if (!FinishAcademicVisit(i, d)) VisitLibrary(i, d);
                c.Booked[d]--;
                c.Reservation[i] = -1;
                residents[i] = residents[i] with { Hunger = Math.Min(100, residents[i].Hunger + 2) };
                BeginTrip(i, residents[i].Home, ActionKind.TownPlazaHome, "I headed home after the plaza gathering.");
                break;
            case ActionKind.TownPlazaHome:
                EndTrip(i, residents[i].Home, "I came home from the district plaza.");
                if (FieldWardForGuardian(i) is { Current:not null, Returning:true } returned)
                {
                    returned.Current=null;
                    returned.Returning=false;
                    StartShopping(i);
                    break;
                }
                if (Customs is {} custom) custom.Carrying[i]=false;
                ReflectAtHome(i);
                ScheduleTomorrow(i);
                break;
        }
        return true;
    }

    private void ChoosePlaza(int i, int d, TownCultureState c)
    {
        var p = residents[i];
        if (p.Place != p.Home || c.Reservation[i] >= 0) throw new InvalidDataException("Invalid leisure choice.");
        if (p.Hunger >= 72 || p.Fatigue >= 78)
        {
            c.PrioritizedNeeds++;
            CreativeEvening(i, false);
            ScheduleTomorrow(i);
            return;
        }
        int day = tick / DayMinutes;
        int featured = 1 + (day + d) % 3;
        int chance = Math.Clamp(42 + (c.Taste[i] == featured ? 18 : 0) - p.Hunger / 4 - p.Fatigue / 5, 5, 85);
        CityEvent? lesson = c.Learnt[i];
        int withLearning = lesson.HasValue && lesson.Value.Tick / DayMinutes < day && c.Practice[i] == featured
            ? Math.Min(95, chance + 24) : chance;
        int draw = PlazaDraw(p.Id, day, 273);
        if (draw >= withLearning || c.Booked[d] >= c.Capacity[d])
        {
            if (draw < withLearning)
            {
                c.AtCapacity++;
                RecordPlazaTurnaway(i, d);
            }
            CreativeEvening(i, false);
            ScheduleTomorrow(i);
            return;
        }
        if (PlazaClosedByDamage(i, d))
        {
            CreativeEvening(i, false);
            ScheduleTomorrow(i);
            return;
        }
        c.Reservation[i] = d;
        c.Booked[d]++;
        if (draw >= chance && lesson is { } prior)
        {
            Emit(i, "plaza_choice", $"I wanted to practice {PracticeNames[c.Practice[i]]} again after learning it from resident {c.Teacher[i]}.");
            c.MemoryChangedBookings++;
            c.FirstChangedBooking ??= new(tick, p.Id, c.Venue[d], prior.Id, residents[i].LastEventId,
                                          draw, chance, withLearning);
        }
        PackForPlaza(i);
        BeginTrip(i, c.Venue[d], ActionKind.TownPlazaArrive, "I set out for the evening gathering in my district.");
    }

    private void EncounterAtPlaza(int i, int d, TownCultureState c)
    {
        // One arrival gives two people time for one exchange. Only completed arrivals are present.
        foreach (int otherId in c.Present[d])
        {
            int j = otherId - 1;
            if (j == i || (c.Practice[i] == 0) == (c.Practice[j] == 0)) continue;
            int teacher = c.Practice[i] != 0 ? i : j;
            int learner = teacher == i ? j : i;
            int practice = c.Practice[teacher];
            if (c.Taste[learner] != practice &&
                PlazaDraw(learner + 1, tick / DayMinutes, teacher + 977) >= 40) continue;
            if (residents[teacher].Place != c.Venue[d] || residents[learner].Place != c.Venue[d])
                throw new InvalidDataException("A lesson requires both people at this plaza.");
            Emit(teacher, "plaza_teach", $"I showed resident {learner + 1} the {PracticeNames[practice]} at our district plaza.");
            Emit(learner, "plaza_learn", $"Resident {teacher + 1} taught me the {PracticeNames[practice]} at our district plaza.");
            var memory = Town.Memories[learner][^1];
            c.Practice[learner] = practice;
            c.Teacher[learner] = teacher + 1;
            c.Learnt[learner] = memory;
            c.Lessons[d]++;
            c.FirstLesson ??= new(tick, teacher + 1, learner + 1, c.Venue[d], PracticeNames[practice], memory.Id);
            break;
        }
    }

    private int PlazaAttendance(int ward)
    {
        var adults=Town.Culture!.Present[ward];
        return FamilyField==null ? adults.Count : adults.Count+adults.Count(id=>FieldWardForGuardian(id-1)?.Current!=null);
    }

    public object? CultureReport()
    {
        if (Town.Culture is not { } c) return null;
        return new { seededPractitioners = c.Practice.Count(p => p > 0) - c.Lessons.Sum(),
            learnedPractitioners = c.Lessons.Sum(), visits = c.Visits.Sum(), c.AtCapacity, c.PrioritizedNeeds,
            lessonsTaughtByLearners = c.Teacher.Count(id => id > 0 && c.Learnt[id - 1].HasValue),
            c.MemoryChangedBookings, c.FirstLesson, c.FirstChangedBooking,
            districts = Enumerable.Range(0, DistrictCount).Select(d => new { id = d, plazaNode = c.Venue[d],
                capacity = c.Capacity[d], reserved = c.Booked[d], present = PlazaAttendance(d),
                visits = c.Visits[d], lessons = c.Lessons[d] }).ToArray() };
    }

    public void VerifyCulture()
    {
        if (Town.Culture is not { } c) return;
        int n = residents.Length;
        if (c.Venue.Length != DistrictCount || c.Capacity.Length != DistrictCount || c.Booked.Length != DistrictCount ||
            c.Present.Length != DistrictCount || c.Visits.Length != DistrictCount || c.Lessons.Length != DistrictCount ||
            c.Taste.Length != n || c.Practice.Length != n || c.Reservation.Length != n || c.Learnt.Length != n ||
            c.Teacher.Length != n) throw new InvalidDataException("Invalid plaza state dimensions.");
        var booked = new int[DistrictCount];
        var onsite = new HashSet<int>();
        for (int d = 0; d < DistrictCount; d++)
        {
            if (DistrictOfTile(c.Venue[d]) != d || c.Capacity[d] < 1 || c.Capacity[d] > 32 + AddedPlazaSeats(d) || c.Booked[d] < 0 ||
                c.Booked[d] > c.Capacity[d] || c.Present[d].Count > c.Booked[d] || c.Lessons[d] < 0 || c.Visits[d] < c.Lessons[d])
                throw new InvalidDataException("Invalid plaza capacity or history.");
            foreach (int id in c.Present[d])
                if (id < 1 || id > n || !onsite.Add(id) || c.Reservation[id-1] != d ||
                    Town.Activity[id-1] != "at the plaza" || residents[id-1].Place != c.Venue[d])
                    throw new InvalidDataException("Attendance contains an absent or duplicated resident.");
        }
        for (int i = 0; i < n; i++)
        {
            int d = c.Reservation[i];
            if (d < -1 || d >= DistrictCount || c.Practice[i] is < 0 or > 3 || c.Taste[i] is < 1 or > 3)
                throw new InvalidDataException("Invalid leisure preference or seat.");
            if (d >= 0)
            {
                booked[d]++;
                if (FieldWardForGuardian(i)?.Current!=null) booked[d]++;
                if (d != DistrictOfTile(residents[i].Home) || !(onsite.Contains(i+1) || Town.Activity[i] == "going to the plaza"))
                    throw new InvalidDataException("Reserved attendance lacks a real trip or meeting.");
            }
            else if (Town.Activity[i] is "at the plaza" or "going to the plaza")
                throw new InvalidDataException("A local meeting is missing its seat.");
            if (c.Learnt[i] is { } m)
            {
                int teacher = c.Teacher[i] - 1;
                if (m.ResidentId != i + 1 || m.Kind != "plaza_learn" || m.Tick < 0 || m.Tick > tick || m.Id <= 0 ||
                    m.Id > residents[i].LastEventId || (uint)teacher >= n || teacher == i || c.Practice[i] == 0 ||
                    c.Practice[teacher] != c.Practice[i] || DistrictOfTile(residents[i].Home) != DistrictOfTile(residents[teacher].Home) ||
                    m.Summary != $"Resident {teacher + 1} taught me the {PracticeNames[c.Practice[i]]} at our district plaza." ||
                    (c.Learnt[teacher] is { } parent && (parent.Id >= m.Id || parent.Tick > m.Tick)))
                    throw new InvalidDataException("Invalid learned tradition or firsthand episode.");
            }
            else if (c.Teacher[i] != 0) throw new InvalidDataException("Cultural source without a lesson.");
        }
        if (!booked.SequenceEqual(c.Booked) || c.Lessons.Sum() != c.Learnt.LongCount(m => m.HasValue))
            throw new InvalidDataException("Plaza reservation or learning ledger disagrees.");
    }
}
