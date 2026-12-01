namespace Brickward.CombinedLoad;

public sealed record WetSurvey(int Worker, int Ward, int Site, int Arrived, int Due);
public sealed record GroundShock(int Tick, int Tile, string Kind, int Radius, int[] ClosedWards);
public sealed class NatureState
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WardLibrary? Library { get; set; }
    public int Seed { get; set; }
    public bool Shocks { get; set; }
    public bool OpenSky { get; set; }
    public bool Inquiry { get; set; }
    public int[] ClosedUntil { get; set; } = [];
    public SortedSet<int> Craters { get; set; } = [];
    public List<GroundShock> RecentShocks { get; set; } = [];
    public long Quakes { get; set; }
    public long Impacts { get; set; }
    public long WetSurveys { get; set; }
    public WetSurvey? FirstWetSurvey { get; set; }
    public long MissedVisits { get; set; }
    public CityEvent? FirstClosure { get; set; }
    public SortedDictionary<int, InquiryJournal> Journals { get; set; } = [];
    public SortedSet<int> Awaiting { get; set; } = [];
    public SortedDictionary<string, InquiryTally> Channels { get; set; } = [];
    public CityEvent? FirstReflection { get; set; }
    public long Reflections { get; set; }
    public long ChangedAttention { get; set; }
    public long DeferredForEvidence { get; set; }
}

public sealed partial class CitySimulation
{
    private const int FirstReading = 1130, LastReading = 1190, ReadingInterval = 5;
    private NatureState? Nature => Town?.District?.Nature;

    public void ConfigureNature(string? mode, string? view, string? thinking, int seed, bool founding)
    {
        if (!founding || mode is not ("on" or "quiet") || view is not (null or "open" or "screened") ||
            thinking is not (null or "on" or "off") || Needs == null || Town.District?.Housing?.Infill?.MixedSites != true)
            throw new ArgumentException("Found a new institutional town with --nature on|quiet, --perception open|screened and --inquiry on|off.");
        Town.District.Nature = new() { Seed = seed, Shocks = mode == "on", OpenSky = view != "screened",
            Inquiry = thinking != "off", ClosedUntil = new int[DistrictCount] };
        Enqueue(ActionKind.NaturePulse, -1, NextNaturePulse(tick));
    }

    private static int NextNaturePulse(int now)
    {
        int minute = now % DayMinutes, midnight = now - minute;
        if (minute < FirstReading) return midnight + FirstReading;
        if (minute >= LastReading) return checked(midnight + DayMinutes + FirstReading);
        return midnight + FirstReading + ((minute - FirstReading) / ReadingInterval + 1) * ReadingInterval;
    }

    private int Weather(int ward, int day)
    {
        int front = (int)(SocialDraw(Nature!.Seed, 0, day, 2701) % 75);
        return front + (int)(SocialDraw(Nature.Seed, ward, day, 2707) % 26);
    }

    private int SurveyMinutes(int i, int ward, int site)
    {
        int minutes = 40 - SurveyCalibration(i,ward,site);
        if (Nature == null || Weather(ward, tick / DayMinutes) < 65) return minutes;
        Nature.WetSurveys++;
        Nature.FirstWetSurvey ??= new(i + 1, ward, site, tick, tick + minutes + 15);
        return minutes + 15;
    }

    private bool PlazaClosedByDamage(int i, int ward)
    {
        if (Nature == null || Nature.ClosedUntil[ward] <= tick) return false;
        Emit(i, "venue_closed", "The district posted a closure. I could not book my usual plaza visit.");
        Nature.FirstClosure ??= Town.Memories[i][^1];
        Nature.MissedVisits++;
        return true;
    }

    private static int DistanceBetween(int a, int b) =>
        Math.Abs(a % MapSize - b % MapSize) + Math.Abs(a / MapSize - b / MapSize);

    private void ShockIfDue(int day, int period, string kind, uint salt, List<GroundShock> now)
    {
        var n = Nature!;
        // One disturbance in each broad interval. Placement and timing do not depend on residents.
        int epoch = day / period;
        if (day % period != SocialDraw(n.Seed, epoch, 0, salt) % period ||
            tick % DayMinutes != FirstReading + ReadingInterval * (SocialDraw(n.Seed, epoch, 1, salt) % 13)) return;
        int tile = (int)(SocialDraw(n.Seed, epoch, 2, salt) % (MapSize * MapSize));
        bool impact = kind == "impact";
        int radius = impact ? 7 : 11;
        var wards = Enumerable.Range(0, DistrictCount)
            .Where(d => DistanceBetween(tile, Town.Culture!.Venue[d]) <= radius).ToArray();
        foreach (int d in wards) n.ClosedUntil[d] = Math.Max(n.ClosedUntil[d], tick + 2 * DayMinutes);
        if (impact) { n.Craters.Add(tile); n.Impacts++; } else n.Quakes++;
        var shock = new GroundShock(tick, tile, kind, radius, wards);
        n.RecentShocks.Add(shock);
        if (n.RecentShocks.Count > 32) n.RecentShocks.RemoveAt(0);
        now.Add(shock);
    }

    private void ObserveEnvironment()
    {
        var n = Nature!;
        var culture = Town.Culture!;
        int day = tick / DayMinutes;
        var shocks = new List<GroundShock>(2);
        if (n.Shocks)
        {
            ShockIfDue(day, 13, "quake", 2711, shocks);
            ShockIfDue(day, 19, "impact", 2713, shocks);
        }
        var due = n.Awaiting.ToArray();
        for (int ward = 0; ward < DistrictCount; ward++)
        {
            int plaza = culture.Venue[ward];
            foreach (int id in culture.Present[ward])
                if (residents[id - 1].Place == plaza)
                    Notice(id - 1, plaza, PlazaAttendance(ward), false, shocks);
        }
        // A rotating sample of homes with evening window exposure keeps sensing work bounded.
        int first = (int)(SocialDraw(n.Seed, 0, day, 2729) % (MapSize * MapSize));
        for (int k = 0; k < 48; k++)
        {
            int tile = (first + 73*k) % (MapSize*MapSize);
            foreach (int id in FoundersAt(tile))
                if (residents[id-1].Home == tile && Town.Activity[id-1] == "at home")
                    Notice(id-1, tile, 0, true, shocks);
        }
        foreach (int id in due)
        {
            var journal = n.Journals[id];
            if (journal.Pending is {} forecast && forecast.Due <= tick)
            {
                n.Channels[forecast.Source.Channel].Unseen++;
                journal.Pending = null;
                n.Awaiting.Remove(id);
            }
        }
        Enqueue(ActionKind.NaturePulse, -1, NextNaturePulse(tick));
    }

    public object? NatureReport() => Nature is {} n ? new { n.Seed, n.Shocks, n.OpenSky, n.Inquiry, n.Quakes,
        n.Impacts, n.Craters, n.RecentShocks, n.WetSurveys, n.FirstWetSurvey, n.MissedVisits, n.FirstClosure, n.Channels,
        observers = n.Journals.Count, n.Reflections, n.FirstReflection, n.ChangedAttention, n.DeferredForEvidence,
        pending = n.Awaiting.Count } : null;
}
