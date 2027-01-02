namespace SocietySim.Hosting;

/// <summary>What the way to other places counts, and how far it may be or has to be. Of several places, the nearest one counts.</summary>
public sealed record RubricWay
{
    /// <summary>To this place.</summary>
    public string? SiteId { get; init; }
    /// <summary>To places of this kind, as far as the actor knows what kind they are.</summary>
    public string? Kind { get; init; }
    /// <summary>To the homes of people whom the actor likes.</summary>
    public bool? Peers { get; init; }
    public int? Min { get; init; }
    public int? Max { get; init; }
    /// <summary>What one tick is worth, usually below zero.</summary>
    public int? Points { get; init; }
    /// <summary>How many percent of the points a full leaning (100) adds.</summary>
    public Dictionary<string, int>? Leanings { get; init; }
}

/// <summary>A way from an option to another one, or to a site. It takes as long in both directions.</summary>
public sealed record PlaceWay(string Other, int Ticks);

internal sealed partial class Behavior
{
    internal const int MaxWay = 1_000, MaxPlaceWays = 64;

    private static RubricWay[]? Checked(RubricWay[]? ways)
    {
        if (ways is not { Length: > 0 }) return null;
        var result = new List<RubricWay>();
        foreach (var w in ways)
        {
            ArgumentNullException.ThrowIfNull(w);
            if (w.SiteId != null) ModuleCatalog.CheckId(w.SiteId, "siteId");
            if (w.Kind != null) ModuleCatalog.CheckId(w.Kind, "kind");
            Require((w.SiteId != null ? 1 : 0) + (w.Kind != null ? 1 : 0) + (w.Peers == true ? 1 : 0) == 1, "Name a site, a kind or peers for a way, and only one of them.");
            Require(w.Points != null || w.Min != null || w.Max != null, "A way needs points, a min or a max.");
            Require(w.Min is null or (>= 0 and <= MaxWay) && w.Max is null or (>= 0 and <= MaxWay) && !(w.Min > w.Max), $"Min and max of a way go from 0 to {MaxWay} ticks, and min can't be above max.");
            Require(Math.Abs((long)(w.Points ?? 0)) <= MaxPoints && (w.Points != null || w.Leanings is not { Count: > 0 }), $"Points go up to {MaxPoints}, and leanings need points.");
            result.Add(w with { Peers = w.Peers == true ? true : null, Leanings = Levels(w.Leanings, MaxLeanings, 1_000, "effects of leanings") });
        }
        Require(result.Count <= MaxSiteAttributes && result.DistinctBy(w => (w.SiteId, w.Kind, w.Peers)).Count() == result.Count, $"A rubric has up to {MaxSiteAttributes} ways, and each of them once.");
        return [.. result.OrderBy(w => w.SiteId, StringComparer.Ordinal).ThenBy(w => w.Kind, StringComparer.Ordinal)];
    }

    private static PlaceWay[]? Checked(PlaceWay[]? ways, string id)
    {
        if (ways is not { Length: > 0 }) return null;
        Require(ways.Length <= MaxPlaceWays, $"Up to {MaxPlaceWays} ways are allowed.");
        foreach (var w in ways)
        {
            ArgumentNullException.ThrowIfNull(w);
            ModuleCatalog.CheckId(w.Other, "other");
            Require(w.Other != id && w.Ticks is >= 1 and <= MaxPoints, "A way leads to another place and takes at least one tick.");
        }
        Require(ways.Select(w => w.Other).Distinct(StringComparer.Ordinal).Count() == ways.Length, "Name each way once.");
        return [.. ways.OrderBy(w => w.Other, StringComparer.Ordinal)];
    }

    // Every way that leads into a place, and where it comes from. People only know the ways that they remember, and take none over a place that they know is gone.
    private Dictionary<string, List<(string From, int Ticks)>> WaysInto(string who, IReadOnlyDictionary<string, Sighting> known, HashSet<string> gone, IEnumerable<Candidate> options)
    {
        var into = new Dictionary<string, List<(string, int)>>(StringComparer.Ordinal);
        void Add(string from, string to, int ticks)
        {
            if (!into.TryGetValue(to, out var all)) into.Add(to, all = []);
            all.Add((from, ticks));
        }
        foreach (var here in known.Values.Where(s => !gone.Contains(s.SiteId)))
            foreach (string next in here.Exits)
                if (!gone.Contains(next) && RegionTransitBlocked?.Invoke(who, here.SiteId, next) != true) Add(here.SiteId, next, Travel(here, next));
        foreach (var option in options)
            foreach (var way in option.Ways ?? [])
            {
                Add(option.Id, way.Other, way.Ticks);
                Add(way.Other, option.Id, way.Ticks);
            }
        return into;
    }

    // From everywhere to the two nearest of these places. A place that's one of them itself wants to know about another one.
    private static Dictionary<string, List<(string Other, int Ticks)>> Nearest(IEnumerable<string> places, Dictionary<string, List<(string From, int Ticks)>> into)
    {
        var found = new Dictionary<string, List<(string, int)>>(StringComparer.Ordinal);
        var next = new PriorityQueue<(string Place, string Goal), (int Ticks, string Goal)>(Comparer<(int Ticks, string Goal)>.Create((a, b) =>
            a.Ticks != b.Ticks ? a.Ticks.CompareTo(b.Ticks) : string.CompareOrdinal(a.Goal, b.Goal)));
        foreach (string place in places) next.Enqueue((place, place), (0, place));
        while (next.TryDequeue(out var at, out var way))
        {
            if (!found.TryGetValue(at.Place, out var here)) found.Add(at.Place, here = []);
            if (here.Count == 2 || here.Any(h => h.Item1 == at.Goal)) continue;
            here.Add((at.Goal, way.Ticks));
            foreach (var (from, ticks) in into.GetValueOrDefault(at.Place) ?? [])
                if (way.Ticks + ticks < MaxWay) next.Enqueue((from, at.Goal), (way.Ticks + ticks, at.Goal));
        }
        return found;
    }

    /// <summary>What the actor knows about the places around: which kinds they are, which are homes of people they like, and how far it is.</summary>
    private sealed class Surroundings(Func<string, string[]?> kinds, HashSet<string> homes, IEnumerable<string> places, Func<Dictionary<string, List<(string From, int Ticks)>>> into)
    {
        private readonly Dictionary<RubricWay, Dictionary<string, List<(string Other, int Ticks)>>> found = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, Dictionary<string, List<(string Other, int Ticks)>>> fromOrigin = new(StringComparer.Ordinal);
        private Dictionary<string, List<(string From, int Ticks)>>? all;

        internal bool Is(string place, string kind) => kinds(place)?.Contains(kind, StringComparer.Ordinal) == true;
        internal bool Home(string place) => homes.Contains(place);

        // Shortest tick distance from a candidate place to a specific origin site (e.g., an actor's home anchor,
        // traversed over incoming edges; symmetric on bidirectional graphs), or null if the origin is not present
        // in the actor's known graph.
        internal int? DistanceFrom(string origin, string place)
        {
            if (origin == place) return 0;
            var graph = all ??= into();
            if (!graph.ContainsKey(origin) && !places.Contains(origin, StringComparer.Ordinal)) return null;
            if (!fromOrigin.TryGetValue(origin, out var near))
                fromOrigin.Add(origin, near = Nearest([origin], graph));
            foreach (var (other, ticks) in near.GetValueOrDefault(place) ?? [])
                if (other == origin) return ticks;
            return MaxWay;
        }

        // To the nearest place that the rubric asks about. If there's none, or it's farther, it counts as far as it goes.
        internal (int Value, string? Other) Way(RubricWay asked, string place)
        {
            if (!found.TryGetValue(asked, out var near))
                found.Add(asked, near = Nearest(asked.SiteId != null ? [asked.SiteId] : asked.Kind != null ? places.Where(p => Is(p, asked.Kind)) : homes, all ??= into()));
            foreach (var (other, ticks) in near.GetValueOrDefault(place) ?? [])
                if (other != place) return (ticks, other);
            return (MaxWay, null);
        }
    }
}
