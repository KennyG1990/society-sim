namespace SocietySim.Hosting;

/// <summary>What they look for as long as they get nothing of it, and when they were where in the meantime.</summary>
/// <param name="Places">The oldest first.</param>
public sealed record Lookout(NeedSearch[] Needs, SeenPlace[] Places)
{
    /// <summary>Where they're on their way to.</summary>
    public string? Toward { get; init; }
    /// <summary>How far that was when they set off.</summary>
    public int? Way { get; init; }
}

/// <param name="Level">The lowest level of the need since they've been looking. Once it rises, it's over.</param>
public sealed record NeedSearch(string NeedId, int Level, long Since);

public sealed record SeenPlace(string SiteId, long Tick)
{
    /// <summary>Set if they didn't get there, but turned back at this tick: how far it was when they set off.</summary>
    public int? From { get; init; }
}

internal sealed partial class Behavior
{
    internal const int MaxSeenPlaces = 256;

    // Where they look for the sake of a need. First where they haven't been since they started looking, and near places first. Then the one with the most time since they were
    // there for each tick of the way. So everywhere they can get to has its turn, however large the map is and however soon they forget what they've seen (#559).
    private readonly record struct Turn(bool Later, long Way, long Age)
    {
        internal bool Before(Turn other) => Later != other.Later ? other.Later : Later ? (Int128)Way * other.Age < (Int128)other.Way * Age : Way < other.Way;
    }

    private Turn TurnOf(Route r, long since, Dictionary<string, SeenPlace>? places, bool avoided)
    {
        // Danger counts like a longer way.
        long way = r.Preference > 0 ? r.Preference : 100L * r.Distance;
        // If they turned back before they got there, they can still try from nearer.
        if (places != null && places.TryGetValue(r.Place, out var seen) && seen.Tick >= since && !(r.Distance < seen.From)) return new(true, way, tick - seen.Tick);
        // Somebody has told them that there's nothing. That's as if they had been there when they started looking.
        return avoided ? new(true, way, tick - since) : new(false, way, 0);
    }

    // Before they think. They see where they are now, and whether they've got any of what they look for.
    private Lookout? StillLooking(Mind mind, Participant actor)
    {
        if (mind.Lookout is not { } looks) return null;
        var left = new List<NeedSearch>();
        foreach (var s in looks.Needs)
            if (Array.Find(actor.Levels, l => l.NeedId == s.NeedId) is { } need && Level(need, tick) is var level && level <= s.Level) left.Add(s with { Level = level });
        if (left.Count == 0) return null;
        // If they were stopped on the way, that's as if they had turned back.
        if (looks.Toward == mind.Place) looks = looks with { Toward = null, Way = null };
        else if (mind.LastResult?.Kind != "arrived") looks = TurnBack(looks);
        return Put(looks with { Needs = [.. left] }, new(mind.Place, tick));
    }

    // They look for this need, or go on with it.
    private Lookout LookFor(Mind mind, Participant actor, string need, Route route)
    {
        var looks = mind.Lookout ?? new([], [new(mind.Place, tick)]);
        if (looks.Needs.All(s => s.NeedId != need)) looks = looks with { Needs = [.. looks.Needs, new(need, Level(actor.Levels.First(l => l.NeedId == need), tick), tick)] };
        // A new object in any case, so that it shows that they're looking.
        return looks.Toward == route.Place ? looks with { } : looks with { Toward = route.Place, Way = route.Distance };
    }

    // Something else is more important, or they can't go on. They'd never look anywhere else if they always tried the same place again.
    private Lookout TurnBack(Lookout looks) => looks.Toward is not { } place ? looks : Put(looks with { Toward = null, Way = null }, new(place, tick) { From = looks.Way });

    // Where they were before they started looking no longer matters.
    private static Lookout Put(Lookout looks, SeenPlace place)
    {
        long since = looks.Needs.Min(s => s.Since);
        var places = new List<SeenPlace>(looks.Places.Length + 1);
        foreach (var p in looks.Places)
            if (p.Tick >= since && p.SiteId != place.SiteId) places.Add(p);
        if (places.Count == MaxSeenPlaces) places.RemoveAt(0);
        places.Add(place);
        return looks with { Places = [.. places] };
    }

    // One decision asks for it a few times.
    private (Lookout Of, Dictionary<string, SeenPlace> Places)? seenPlaces;
    private Dictionary<string, SeenPlace> SeenPlaces(Lookout looks)
    {
        if (seenPlaces is not { } last || !ReferenceEquals(last.Of, looks)) seenPlaces = last = (looks, looks.Places.ToDictionary(p => p.SiteId, StringComparer.Ordinal));
        return last.Places;
    }

    private void ValidateLookout(Mind mind)
    {
        if (mind.Lookout is not { } looks) return;
        const string Wrong = "Invalid search for a need.";
        var levels = actors[mind.Profile.ActorId].Levels;
        Require(looks.Needs is { Length: > 0 } && looks.Needs.All(s => s != null && levels.Any(l => l.NeedId == s.NeedId) && s.Level >= 0 && s.Level <= needs[s.NeedId].Capacity && s.Since >= 0 && s.Since <= tick) &&
            looks.Needs.DistinctBy(s => s.NeedId, StringComparer.Ordinal).Count() == looks.Needs.Length, Wrong);
        long since = looks.Needs.Min(s => s.Since);
        Require(looks.Places is { Length: > 0 and <= MaxSeenPlaces } && looks.Places.All(p => p != null && p.SiteId != null && sites.ContainsKey(p.SiteId) && p.Tick >= since && p.Tick <= tick && !(p.From <= 0)) &&
            looks.Places.Zip(looks.Places.Skip(1)).All(p => p.First.Tick <= p.Second.Tick) &&
            looks.Places.DistinctBy(p => p.SiteId, StringComparer.Ordinal).Count() == looks.Places.Length, Wrong);
        Require(looks.Toward == null ? looks.Way == null : sites.ContainsKey(looks.Toward) && looks.Way > 0, Wrong);
    }
}
