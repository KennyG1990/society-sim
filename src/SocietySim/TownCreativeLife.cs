using System.Numerics;

namespace Brickward.CombinedLoad;

// A rhythm is eight beat/rest positions. A print is a four-by-four field of ink marks.
public sealed record Motif(int Author, int Tick, string Medium, int Marks);
public sealed record SeenMotif(Motif Work, int AtTick, int Plaza);
public sealed record CreativeWork(Motif Work, SeenMotif? Influence, long ReceiptId);
public sealed class CreativeResident
{
    public int Day { get; set; }
    public int EveningDay { get; set; } = -1;
    public int Mood { get; set; } = 50;
    public int Purpose { get; set; } = 50;
    public int RewardSum { get; set; }
    public int Experiences { get; set; }
    public int BestFit { get; set; }
    public int RhythmAffinity { get; set; }
    public int PrintAffinity { get; set; }
    public int Rhythms { get; set; }
    public int Prints { get; set; }
    public int Variations { get; set; }
    public int PreferenceChoices { get; set; }
    public int Withdrawals { get; set; }
    public int Rested { get; set; }
    public int Idle { get; set; }
    public int Shifts { get; set; }
    public int Care { get; set; }
    public int Audience { get; set; }
    public string LastExperience { get; set; } = "settling in";
    public int LastFit { get; set; }
    public CreativeWork? Latest { get; set; }
    public SeenMotif? Seen { get; set; }
}

public sealed class CreativeLife
{
    public bool Materials { get; set; }
    public CreativeResident[] People { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private CreativeLife? Creativity => Town?.District?.Creative;

    public void SetCreativeLife(string mode)
    {
        if (mode is not ("open" or "limited") || Needs == null || Town.Culture == null || hasPartialAdvance)
            throw new ArgumentException("Creative life requires a settled town with resident needs and open or limited materials.");
        Town.District!.Creative ??= new CreativeLife {
            People = Enumerable.Range(0, residents.Length)
                .Select(_ => new CreativeResident { Day = tick / DayMinutes }).ToArray()
        };
        Creativity!.Materials = mode == "open";
    }

    // Mood responds to yesterday's mix. Purpose moves more slowly with experiences the person values.
    private void SettleCreativeDay(int i)
    {
        if (Creativity is not {} life) return;
        var p = life.People[i];
        while (p.Day < tick / DayMinutes)
        {
            int satisfaction = p.Experiences > 0 ? p.RewardSum / p.Experiences : 43;
            p.Mood = (2 * p.Mood + satisfaction + 1) / 3;
            p.Purpose = (5 * p.Purpose + (p.Experiences > 0 ? p.BestFit : 40) + 3) / 6;
            p.RewardSum = p.Experiences = p.BestFit = 0;
            p.Day++;
        }
    }

    private void RegisterExperience(int i, string activity, int fit)
    {
        if (Creativity is not {} life) return;
        SettleCreativeDay(i);
        var p = life.People[i];
        p.LastExperience = activity;
        p.LastFit = Math.Clamp(fit, 0, 100);
        p.RewardSum += p.LastFit;
        p.BestFit = Math.Max(p.BestFit, p.LastFit);
        p.Experiences++;
        if (activity == "care") p.Care++;
    }

    partial void AfterPaidShift(int index)
    {
        if (Creativity is not {} life) return;
        life.People[index].Shifts++;
        // Predictability suits some people. Fatigue reduces the value of the same work.
        RegisterExperience(index, "paid work", 30 + DailyDraw(index, 0, 739) * 2 / 3 - residents[index].Fatigue / 5);
    }

    private void CreativeEvening(int i, bool plaza)
    {
        if (Creativity is not {} life) return;
        SettleCreativeDay(i);
        var p = life.People[i];
        int day = tick / DayMinutes;
        if (p.EveningDay == day) return;
        p.EveningDay = day;
        if (plaza) ExchangeWorks(i);
        int fatigue = residents[i].Fatigue;
        var needs = Needs!.People[i];
        if (!plaza && (residents[i].Hunger >= 72 || fatigue >= 65))
        {
            p.Rested++;
            RegisterExperience(i, "quiet recovery", 46 + fatigue / 3);
            return;
        }
        int initiative = 18 + needs.Curiosity / 3 + p.Mood / 4 + Math.Max(p.RhythmAffinity, p.PrintAffinity) / 2;
        initiative += (50 - p.Purpose) * needs.Curiosity / 200;
        if (life.Materials && DailyDraw(i, day, 743) < initiative)
        {
            MakeWork(i, day);
            if (plaza) ShowWork(i);
            return;
        }
        if (plaza)
            RegisterExperience(i, "plaza gathering", 35 + DailyDraw(i, 0, 751) / 2);
        else if (DailyDraw(i, day, 757) < needs.TimePreference / 2 + fatigue / 4)
        {
            p.Rested++;
            RegisterExperience(i, "chosen quiet time", 45 + needs.TimePreference / 3);
        }
        else
        {
            bool withdraw = p.Mood < 45 && DailyDraw(i, day, 761) > p.Mood;
            if (withdraw) p.Withdrawals++;
            p.Idle++;
            RegisterExperience(i, withdraw ? "kept to myself" : "unoccupied evening", 32 - needs.Curiosity / 5);
        }
    }

    // Exchange only at a completed plaza arrival. The witness remembers the author's own work.
    private void ExchangeWorks(int i)
    {
        var present = Town.Culture!.Present[DistrictOfTile(residents[i].Home)];
        foreach (int id in present)
        {
            if (id == i + 1) continue;
            ShowTo(id - 1, i);
            ShowTo(i, id - 1);
        }
    }

    private void ShowWork(int i)
    {
        foreach (int id in Town.Culture!.Present[DistrictOfTile(residents[i].Home)])
            if (id != i + 1) ShowTo(i, id - 1);
    }

    private void ShowTo(int author, int witness)
    {
        var people = Creativity!.People;
        if (people[author].Latest?.Work is not {} work || people[witness].Seen?.Work == work) return;
        people[witness].Seen = new(work, tick, residents[witness].Place);
        people[witness].Audience++;
    }

    private void MakeWork(int i, int day)
    {
        var p = Creativity!.People[i];
        int choice = DailyDraw(i, day, 769);
        bool rhythm = choice < Math.Clamp(50 + p.RhythmAffinity - p.PrintAffinity, 15, 85);
        if (rhythm != (choice < 50)) p.PreferenceChoices++;
        string medium = rhythm ? "rhythm" : "print";
        int width = rhythm ? 8 : 16;
        uint bits = SocialDraw(i + 1, PersonalSeedHome(i), day, 773);
        int mask = (1 << width) - 1;
        var influence = p.Seen is {} seen && seen.Work.Medium == medium ? seen : null;
        int bit = (int)(bits % (uint)width);
        int marks = (int)(bits & (uint)mask);
        if (influence != null)
        {
            marks = influence.Work.Marks ^ (1 << bit);
            if (marks == 0 || marks == mask)
                marks = influence.Work.Marks ^ (1 << ((bit + 1) % width));
        }
        else if (marks == 0 || marks == mask) marks ^= 1 << bit;
        var work = new Motif(i + 1, tick, medium, marks);
        int density = BitOperations.PopCount((uint)marks) * 100 / width;
        int ideal = 15 + DailyDraw(i, 0, rhythm ? 787u : 797u) * 7 / 10;
        int fit = Math.Clamp(88 - Math.Abs(density - ideal), 10, 94);
        int learned = Math.Clamp((fit - 56) / 4, -8, 8);
        if (rhythm) { p.Rhythms++; p.RhythmAffinity = Math.Clamp(p.RhythmAffinity + learned, -30, 30); }
        else { p.Prints++; p.PrintAffinity = Math.Clamp(p.PrintAffinity + learned, -30, 30); }
        if (influence != null) p.Variations++;
        RegisterExperience(i, rhythm ? "made a rhythm" : "made a print", fit);
        Emit(i, "creative_work", WorkDescription(work, influence));
        p.Latest = new(work, influence, residents[i].LastEventId);
    }

    private static string WorkDescription(Motif work, SeenMotif? source) =>
        $"I made a {work.Medium} ({Notation(work)})" +
        (source == null ? "." : $" after seeing resident {source.Work.Author}'s work at the plaza.");

    private static CityEvent CreativeReceipt(CreativeWork piece) =>
        new(piece.ReceiptId, piece.Work.Tick, piece.Work.Author, "creative_work", WorkDescription(piece.Work, piece.Influence));

    private static string Notation(Motif work)
    {
        bool rhythm = work.Medium == "rhythm";
        string bits = Convert.ToString(work.Marks, 2).PadLeft(rhythm ? 8 : 16, '0');
        return rhythm ? bits.Replace('1', 'x').Replace('0', '.') :
            string.Join("/", bits.Chunk(4).Select(row => new string(row).Replace('1', '#').Replace('0', '.')));
    }

    public object? CreativeReport(int id)
    {
        if (Creativity is not {} life) return null;
        var people = life.People;
        var p = people[id - 1];
        return new { life.Materials, rhythms = people.Sum(x => (long)x.Rhythms), prints = people.Sum(x => (long)x.Prints),
            makers = people.Count(x => x.Latest != null), variations = people.Sum(x => (long)x.Variations),
            preferenceChoices = people.Sum(x => (long)x.PreferenceChoices),
            viewings = people.Sum(x => (long)x.Audience), quietEvenings = people.Sum(x => (long)x.Rested),
            unoccupiedEvenings = people.Sum(x => (long)x.Idle), withdrawals = people.Sum(x => (long)x.Withdrawals),
            mood = new { min = people.Min(x => x.Mood), max = people.Max(x => x.Mood), mean = people.Average(x => x.Mood) },
            purpose = new { min = people.Min(x => x.Purpose), max = people.Max(x => x.Purpose), mean = people.Average(x => x.Purpose) },
            resident = new { id, profile = p, notation = p.Latest is {} piece ? Notation(piece.Work) : null } };
    }

    private void VerifyCreativeLife()
    {
        if (Creativity is not {} life) return;
        if (Needs == null || Town.Culture == null || life.People.Length != residents.Length)
            throw new InvalidDataException("Invalid creative town.");
        bool Valid(Motif work) => work.Author >= 1 && work.Author <= residents.Length && work.Tick >= 0 && work.Tick <= tick &&
            (work.Medium == "rhythm" && work.Marks is > 0 and < 255 || work.Medium == "print" && work.Marks is > 0 and < 65535);
        bool Witness(SeenMotif s, int owner) => Valid(s.Work) && s.Work.Author != owner && s.AtTick >= s.Work.Tick &&
            s.AtTick <= tick && Town.Culture.Venue.Contains(s.Plaza);
        for (int i = 0; i < life.People.Length; i++)
        {
            var p = life.People[i];
            if (p.Day < 0 || p.Day > tick / DayMinutes || p.EveningDay < -1 || p.EveningDay > p.Day ||
                p.Mood is < 0 or > 100 || p.Purpose is < 0 or > 100 || p.LastFit is < 0 or > 100 ||
                p.RhythmAffinity is < -30 or > 30 || p.PrintAffinity is < -30 or > 30 ||
                p.Experiences < 0 || p.BestFit is < 0 or > 100 || p.RewardSum < p.BestFit || p.RewardSum > 100L * p.Experiences ||
                p.Rhythms < 0 || p.Prints < 0 || p.Care < 0 || p.Shifts < 0 || p.Rested < 0 || p.Withdrawals < 0 ||
                p.Idle < p.Withdrawals || p.Audience < 0 || p.Variations < 0 || p.Variations > (long)p.Rhythms + p.Prints ||
                p.PreferenceChoices < 0 || p.PreferenceChoices > (long)p.Rhythms + p.Prints ||
                (p.Latest == null) != (p.Rhythms == 0 && p.Prints == 0) || (p.Seen == null) != (p.Audience == 0) ||
                p.Seen is {} seen && !Witness(seen, i + 1) ||
                p.Latest is {} piece && (!Valid(piece.Work) || piece.Work.Author != i + 1 ||
                    piece.ReceiptId <= 0 || piece.ReceiptId > residents[i].LastEventId ||
                    piece.Influence is {} parent && (!Witness(parent, i + 1) || p.Variations == 0 ||
                        parent.AtTick > piece.Work.Tick || parent.Work.Medium != piece.Work.Medium ||
                        BitOperations.PopCount((uint)(parent.Work.Marks ^ piece.Work.Marks)) != 1)))
                throw new InvalidDataException("Invalid resident creative history.");
        }
    }
}
