namespace SocietySim.Hosting;

/// <summary>What they look for because they know of nothing that helps, and when they were where in the meantime.</summary>
/// <param name="Places">The oldest first.</param>
public sealed record Lookout(NeedSearch[] Needs, SeenPlace[] Places)
{
    /// <summary>Where they're on their way to.</summary>
    public string? Toward { get; init; }
    /// <summary>How far that was when they set off.</summary>
    public int? Way { get; init; }
    /// <summary>The place they went to last was one where they had found something before. So now it's the turn of the others.</summary>
    public bool? Again { get; init; }
    /// <summary>How many places in a row they've looked at in vain, without doing anything else in between.</summary>
    public int? Vain { get; init; }
    /// <summary>How often they've done something else in between. Each time a long way puts them off half as much.</summary>
    public int? Breaks { get; init; }
}

/// <param name="Level">The level of the need when they thought about it last.</param>
public sealed record NeedSearch(string NeedId, int Level, long Since)
{
    /// <summary>Since when they've had enough, so that they aren't looking right now.</summary>
    public long? Enough { get; init; }
}

public sealed record SeenPlace(string SiteId, long Tick)
{
    /// <summary>Set if they didn't get there, but turned back at this tick: how far it was when they set off.</summary>
    public int? From { get; init; }
    /// <summary>They found something there, but it wasn't enough.</summary>
    public bool? Found { get; init; }
}

internal sealed partial class Behavior
{
    internal const int MaxSeenPlaces = 256, MaxVain = 1_000_000, MaxBreaks = 30;

    // Where they look for the sake of a need. First where they haven't been since they started looking, and near places first. Then the one with the most time since they were
    // there for each tick of the way. So everywhere they can get to has its turn, however large the map is and however soon they forget what they've seen (#559).
    private readonly record struct Turn(bool Later, long Way, long Age)
    {
        internal bool Before(Turn other) => Later != other.Later ? other.Later : Later ? (Int128)Way * other.Age < (Int128)other.Way * Age : Way < other.Way;
    }

    // Where they've found something, but not enough, they look again as if they hadn't been there. But only every second time, or a few such places would keep them for good.
    private Turn TurnOf(Route r, long since, Dictionary<string, SeenPlace>? places, bool again, bool avoided)
    {
        // Danger counts like a longer way.
        long way = r.Preference > 0 ? r.Preference : 100L * r.Distance;
        // If they turned back before they got there, they can still try from nearer. Otherwise it's as if they had been there, whatever they've found there earlier. Perhaps they can't get in any more.
        if (places != null && places.TryGetValue(r.Place, out var seen) && seen.Tick >= since && !(r.Distance < seen.From) && (again || seen.Found != true || seen.From != null)) return new(true, way, tick - seen.Tick);
        // Somebody has told them that there's nothing. That's as if they had been there when they started looking.
        return avoided ? new(true, way, tick - since) : new(false, way, 0);
    }

    // Before they think. They see where they are now, and whether they've found any of what they look for. If somebody gives them a little, they still have to look. Otherwise they'd start
    // with the near places again each time.
    private Lookout? StillLooking(Mind mind, Participant actor, ActorIdentity identity)
    {
        if (mind.Lookout is not { } looks) return null;
        var left = new List<NeedSearch>();
        bool found = false;
        foreach (var s in looks.Needs)
        {
            if (Array.Find(actor.Levels, l => l.NeedId == s.NeedId) is not { } need) continue;
            int level = Level(need, tick);
            bool enough = level * 100L >= (long)needs[s.NeedId].Capacity * mind.Profile.Threshold && level >= WatchBelow(mind, s.NeedId, tick), helped = level > s.Level && FoundHere(mind, s.NeedId);
            if (helped && enough || s.Enough is long since && tick - since >= World.Retention) continue;
            found |= helped;
            left.Add(s with { Level = level, Enough = enough ? s.Enough ?? tick : null });
        }
        if (left.Count == 0) return null;
        // If they were stopped on the way, that's as if they had turned back.
        if (looks.Toward == mind.Place) looks = looks with { Toward = null, Way = null, Vain = Math.Min(MaxVain, (looks.Vain ?? 0) + 1), Again = Array.Exists(looks.Places, p => p.SiteId == mind.Place && p.Found == true) ? true : null };
        else if (mind.LastResult?.Kind != "arrived") looks = TurnBack(looks);
        if (mind.LastResult is { Kind: "completed" } did && did.Tick == tick) looks = Afresh(looks, fresh: !KnowsReliefAtZero(mind, actor, identity));
        // As long as they stay, they've still found it.
        bool stayed = looks.Places[^1] is { Found: true } last && last.SiteId == mind.Place;
        return Put(looks with { Needs = [.. left] }, new(mind.Place, tick) { Found = found || stayed ? true : null });
    }

    // Whether they still know viable relief for another need at 0, so a break for something else doesn't erase what they learned in vain (#650).
    private bool KnowsReliefAtZero(
        Mind mind,
        Participant actor,
        ActorIdentity identity,
        NeedEffect[]? except = null,
        Dictionary<string, Sighting>? known = null,
        List<Route>? routes = null,
        bool? hazardActive = null)
    {
        var zeros = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in actor.Levels)
        {
            if (Level(l, tick) != 0) continue;
            if (except != null && except.Any(e => e.NeedId == l.NeedId && e.Delta > 0)) continue;
            zeros.Add(l.NeedId);
        }
        if (zeros.Count == 0) return false;
        var prevOutside = outside;
        var prevLookAgain = lookAgain;
        var prevWaitsFor = waitsFor;
        var prevFledFrom = fledFrom;
        var prevHereNow = hereNow;
        lookAgain = null;
        waitsFor = default;
        fledFrom = hereNow = 0;
        risky.Clear();
        try
        {
            if (known == null || routes == null || hazardActive == null)
            {
                if (hazards.Count > 0) RefreshHazards();
                if (known == null) mind = Look(mind);
                known ??= BuildPlanningKnown(mind);
                routes ??= Routes(mind.Place, known, identity.ActorId);
                hazardActive ??= hazards.Count > 0 && AnyActiveHazards();
            }
            outside = mind;
            bool danger = hazardActive.Value;
            int hereSev = danger ? PerceivedHazardSeverity(mind.Place, known, out _) : 0;
            long scoreHere = danger ? DangerScore(mind, hereSev) : 0;
            if (danger && hereSev > 0) (fledFrom, hereNow) = (SetOffAt(mind), HazardScore(hereSev));
            if (PromisedSoon(mind, actor, identity, known, routes, scoreHere).Overlaps(zeros)) return true;
            var options = Options(mind, identity, known, routes, includeRights: agreements.Count > 0);
            var alone = new Dictionary<Option, bool>(ReferenceEqualityComparer.Instance);
            bool CanAlone(Option opt) => alone.TryGetValue(opt, out bool can) ? can
                : alone[opt] = Ways(opt.Route, mind.Place, known, identity.ActorId, danger).Any(way => AloneGain(mind, actor, opt, way, danger, scoreHere) > 0);
            var beam = new List<Option>(32);
            foreach (var opt in options)
            {
                if (tick + opt.Route.Distance + opt.Rule.Duration > MaxTick) continue;
                if (beam.Count < 32) beam.Add(opt);
                if (NeverWorked(mind, opt.Rule, opt.Target) || !opt.Rule.Effects.Any(e => e.Delta > 0 && zeros.Contains(e.NeedId))) continue;
                if (CanAlone(opt)) return true;
            }
            foreach (var first in beam)
            {
                if (NeverWorked(mind, first.Rule, first.Target)) continue;
                Dictionary<string, Route>? onward = null;
                foreach (var second in beam)
                {
                    if (NeverWorked(mind, second.Rule, second.Target)) continue;
                    if (!first.Rule.Effects.Any(e => e.Delta > 0 && zeros.Contains(e.NeedId)) &&
                        !second.Rule.Effects.Any(e => e.Delta > 0 && zeros.Contains(e.NeedId))) continue;
                    if (!second.Rule.Effects.Any(b => b.Delta < 0 && first.Rule.Effects.Any(a => a.Delta > 0 && a.NeedId == b.NeedId))) continue;
                    if (CanAlone(second)) continue;
                    onward ??= Routes(first.Route.Place, known, identity.ActorId).ToDictionary(r => r.Place);
                    if (!onward.TryGetValue(second.Route.Place, out var liked)) continue;
                    foreach (var way in Ways(first.Route, mind.Place, known, identity.ActorId, danger))
                    foreach (var next in Ways(liked, first.Route.Place, known, identity.ActorId, danger))
                        if (TwoStepGain(mind, actor, first, way, second, next, known, danger, scoreHere, out _) > 0)
                            return true;
                }
            }
            if (sustainedRulesByVersion.Count > 0)
            {
                var covered = new HashSet<string>(StringComparer.Ordinal);
                AddSustainedCoveredNeeds(mind, actor, identity, known, routes, danger, scoreHere, covered);
                if (covered.Overlaps(zeros)) return true;
            }
            return false;
        }
        finally
        {
            outside = prevOutside;
            lookAgain = prevLookAgain;
            waitsFor = prevWaitsFor;
            fledFrom = prevFledFrom;
            hereNow = prevHereNow;
            risky.Clear();
        }
    }

    // Whether they've just done something here that raises the need. If somebody gives them something while they stand at an empty stall, they haven't found it there.
    private bool FoundHere(Mind mind, string need)
    {
        bool Raises(NeedEffect[] effects) => effects.Any(e => e.NeedId == need && e.Delta > 0);
        bool Stayed(SustainedOccurrenceState o) => o.ActorId == mind.Profile.ActorId && o.CreditedIntervals > 0 && Raises(RuleForOccurrence(o).EffectsPerInterval);
        if (mind.LastResult is { Kind: "completed" or "interrupted", Step: { } step } last && last.Tick == tick && step.ActionId is { } done && actions.TryGetValue(done, out var rule) && Raises(rule.Effects) ||
            activeSustainedByActor.TryGetValue(mind.Profile.ActorId, out var stay) && Stayed(stay)) return true;
        // A long activity that has just ended.
        for (int i = sustainedHistory.Count - 1; i >= 0 && sustainedHistory[i].EndedAt == tick; i--)
            if (Stayed(sustainedHistory[i])) return true;
        return false;
    }

    // What they expect of the next place, if they have something else to do. They learn from looking in vain as they do from an action that failed (#608).
    private static long Expected(Lookout? looks, long worth) => looks?.Vain is int vain ? worth * 2 / (vain + 2) : worth;

    // They've done something else in the meantime, so they look with fresh courage unless another need at 0 still has known relief. And they dare to go further than last time. Otherwise they'd turn back in front of the same long road each time.
    private static Lookout Afresh(Lookout looks, bool fresh = true) => looks with { Vain = fresh ? null : looks.Vain, Breaks = Math.Min(MaxBreaks, (looks.Breaks ?? 0) + 1) };

    // They look for this need, or go on with it.
    private Lookout LookFor(Mind mind, Participant actor, string need, Route route)
    {
        var looks = mind.Lookout ?? new([], [new(mind.Place, tick)]);
        if (looks.Needs.All(s => s.NeedId != need)) looks = looks with { Needs = [.. looks.Needs, new(need, Level(actor.Levels.First(l => l.NeedId == need), tick), tick)] };
        // A new object in any case, so that it shows that they're looking.
        return looks.Toward == route.Place ? looks with { } : looks with { Toward = route.Place, Way = route.Distance };
    }

    // Something else is more important, or they can't go on. They'd never look anywhere else if they always tried the same place again. They still know where they've found something, and whose turn it is.
    private Lookout TurnBack(Lookout looks, bool vain = false) => looks.Toward is not { } place ? looks
        : Put(looks with { Toward = null, Way = null, Vain = vain ? Math.Min(MaxVain, (looks.Vain ?? 0) + 1) : looks.Vain },
            new(place, tick) { From = looks.Way, Found = Array.Find(looks.Places, p => p.SiteId == place)?.Found });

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
        Require(looks.Needs is { Length: > 0 } && looks.Needs.All(s => s != null && levels.Any(l => l.NeedId == s.NeedId) && s.Level >= 0 && s.Level <= needs[s.NeedId].Capacity && s.Since >= 0 && s.Since <= tick && !(s.Enough < s.Since) && !(s.Enough > tick)) &&
            looks.Needs.DistinctBy(s => s.NeedId, StringComparer.Ordinal).Count() == looks.Needs.Length, Wrong);
        long since = looks.Needs.Min(s => s.Since);
        Require(looks.Places is { Length: > 0 and <= MaxSeenPlaces } && looks.Places.All(p => p != null && p.SiteId != null && sites.ContainsKey(p.SiteId) && p.Tick >= since && p.Tick <= tick && !(p.From <= 0) && p.Found != false) &&
            looks.Places.Zip(looks.Places.Skip(1)).All(p => p.First.Tick <= p.Second.Tick) &&
            looks.Places.DistinctBy(p => p.SiteId, StringComparer.Ordinal).Count() == looks.Places.Length, Wrong);
        Require(looks.Again != false && !(looks.Vain is < 1 or > MaxVain) && !(looks.Breaks is < 1 or > MaxBreaks) && (looks.Toward == null ? looks.Way == null : sites.ContainsKey(looks.Toward) && looks.Way > 0), Wrong);
    }
}
