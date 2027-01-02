using System.Text.Json.Serialization;

namespace SocietySim.Hosting;

public sealed record HazardReport
{
    [JsonConstructor]
    public HazardReport(
        string ConditionId,
        string Scope,
        int Severity,
        string Kind,
        long Tick,
        long Revision,
        string Source,
        string[]? SiteIds = null,
        bool Active = true)
    {
        this.ConditionId = ConditionId;
        this.Scope = Scope;
        this.Severity = Severity;
        this.Kind = Kind;
        this.Tick = Tick;
        this.Revision = Revision;
        this.Source = Source;
        this.SiteIds = SiteIds;
        this.Active = Active;
    }

    public HazardReport(
        string ConditionId,
        string Scope,
        int Severity,
        string Kind,
        long Tick,
        long? Until,
        long Revision,
        string Source,
        string[]? SiteIds = null,
        bool Active = true)
        : this(ConditionId, Scope, Severity, Kind, Tick, Revision, Source, SiteIds, Active)
    {
        this.Until = Until;
    }

    public string ConditionId { get; init; }
    public string Scope { get; init; }
    public int Severity { get; init; }
    public string Kind { get; init; }
    public long Tick { get; init; }
    public long? Until { get; init; }
    public long Revision { get; init; }
    public string Source { get; init; }
    public string[]? SiteIds { get; init; }
    public bool Active { get; init; } = true;
    public string? World { get; init; }
}

public sealed record HazardQuery(string? ConditionId = null, bool ActiveOnly = false, string? SiteId = null);

public sealed record ShelterState(
    string ConditionId,
    long Revision,
    string Status,
    string? TargetSiteId = null,
    string[]? CheckedSites = null,
    int MapRevision = 0)
{
    /// <summary>The roads at places on the list that they'd have forgotten by now.</summary>
    public ShelterRoads[]? Roads { get; init; }

    /// <summary>The score of the storm when they set off for the target. It stays worth that much to them until they get there.</summary>
    public long? Worth { get; init; }
}

public sealed record ShelterRoads(string SiteId, string[] Exits, RouteCost[]? Costs = null)
{
    public bool? Sheltered { get; init; }
}

public sealed record HazardView
{
    [JsonConstructor]
    public HazardView(
        string ConditionId,
        string Scope,
        string[] SiteIds,
        int Severity,
        string Kind,
        long Tick,
        long Revision,
        string Source,
        bool Active,
        bool Effective)
    {
        this.ConditionId = ConditionId;
        this.Scope = Scope;
        this.SiteIds = SiteIds;
        this.Severity = Severity;
        this.Kind = Kind;
        this.Tick = Tick;
        this.Revision = Revision;
        this.Source = Source;
        this.Active = Active;
        this.Effective = Effective;
    }

    public HazardView(
        string ConditionId,
        string Scope,
        string[] SiteIds,
        int Severity,
        string Kind,
        long Tick,
        long? Until,
        long Revision,
        string Source,
        bool Active,
        bool Effective)
        : this(ConditionId, Scope, SiteIds, Severity, Kind, Tick, Revision, Source, Active, Effective)
    {
        this.Until = Until;
    }

    public string ConditionId { get; init; }
    public string Scope { get; init; }
    public string[] SiteIds { get; init; }
    public int Severity { get; init; }
    public string Kind { get; init; }
    public long Tick { get; init; }
    public long? Until { get; init; }
    public long Revision { get; init; }
    public string Source { get; init; }
    public bool Active { get; init; }
    public bool Effective { get; init; }
}

public sealed record HazardActorExposure(
    string ActorId,
    string SiteId,
    bool Sheltered,
    string? ConditionId,
    int Severity,
    string? ShelterStatus,
    string? ShelterTargetId,
    bool HostInterruptSuggested);

public sealed record HazardStatusView(
    long Tick,
    HazardView[] Hazards,
    HazardActorExposure[] ExposedActors);

internal sealed record HazardRecord(
    string ConditionId,
    string Scope,
    string[] SiteIds,
    int Severity,
    string Kind,
    long Tick,
    long Revision,
    string Source,
    bool Active,
    bool ExpiryEmitted = false)
{
    public long? Until { get; init; }
}

public sealed partial class EngineSession
{
    public bool ReportHazard(HazardReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        CheckForkMutation(report.Tick);
        bool applied = Decisions.ReportHazard(report);
        if (applied) CommitForkMutation();
        return applied;
    }

    public HazardStatusView HazardStatus(HazardQuery? query = null) =>
        Decisions.HazardStatus(query ?? new HazardQuery());
}

internal sealed partial class Behavior
{
    internal const int MaxHazards = 256;
    private const int MaxCheckedShelterSites = MaxSites;
    private readonly Dictionary<string, HazardRecord> hazards = new(StringComparer.Ordinal);
    internal int? RuntimeRetainSettledHazards { get; set; }
    internal Action<long, string, string?, string?, string?, string?, long?>? HazardDelta { get; set; }

    private static long HazardScore(int severity) => severity <= 0 ? 0L : severity * 200L;

    private bool IsHazardEffective(HazardRecord h) => h.Active && tick >= h.Tick && (h.Until == null || tick < h.Until.Value);

    private static bool IsHazardEffectiveAt(HazardRecord h, long atTick) => h.Active && atTick >= h.Tick && (h.Until == null || atTick < h.Until.Value);

    private bool AnyActiveHazards()
    {
        foreach (var h in hazards.Values)
            if (IsHazardEffective(h))
                return true;
        return false;
    }

    private long? EarliestActiveHazardUntil()
    {
        long? earliest = null;
        foreach (var h in hazards.Values)
            if (IsHazardEffective(h) && h.Until is long u)
                earliest = earliest == null ? u : Math.Min(earliest.Value, u);
        return earliest;
    }

    private bool IsSiteTargetedBySiteHazard(string siteId) => DangersNow().At.ContainsKey(siteId);

    private int MaxHazardSeverityAt(string siteId, bool siteIsSheltered, out HazardRecord? dominant)
    {
        dominant = null;
        int bestSev = 0;
        foreach (var h in hazards.Values)
        {
            if (!IsHazardEffective(h)) continue;
            bool applies = (h.Scope == "global" && !siteIsSheltered) ||
                           (h.Scope == "site" && h.SiteIds.Contains(siteId, StringComparer.Ordinal));
            if (!applies) continue;
            if (h.Severity > bestSev ||
                (h.Severity == bestSev && dominant != null &&
                 string.CompareOrdinal(h.ConditionId, dominant.ConditionId) < 0))
            {
                bestSev = h.Severity;
                dominant = h;
            }
        }
        return bestSev;
    }

    private int MaxHazardSeverityAtTick(string siteId, bool siteIsSheltered, long atTick)
    {
        int bestSev = 0;
        foreach (var h in hazards.Values)
        {
            if (!IsHazardEffectiveAt(h, atTick)) continue;
            bool applies = (h.Scope == "global" && !siteIsSheltered) ||
                           (h.Scope == "site" && h.SiteIds.Contains(siteId, StringComparer.Ordinal));
            if (applies && h.Severity > bestSev)
                bestSev = h.Severity;
        }
        return bestSev;
    }

    private HazardRecord? DominantEffectiveHazard()
    {
        HazardRecord? dominant = null;
        int bestSev = 0;
        foreach (var h in hazards.Values)
        {
            if (!IsHazardEffective(h)) continue;
            if (h.Severity > bestSev ||
                (h.Severity == bestSev && dominant != null &&
                 string.CompareOrdinal(h.ConditionId, dominant.ConditionId) < 0))
            {
                bestSev = h.Severity;
                dominant = h;
            }
        }
        return dominant;
    }

    private int PerceivedHazardSeverity(string siteId, Dictionary<string, Sighting> known, out HazardRecord? dominant)
    {
        // Use the actor's latest observed shelter attribute (current site is freshly observed via Look; remote sites stay non-telepathic).
        bool perceivedSheltered = known.TryGetValue(siteId, out var s) && s.Sheltered == true;
        return MaxHazardSeverityAt(siteId, perceivedSheltered, out dominant);
    }

    // Who decides right now, for what they've learned about the storm, and which ways would be risky for them.
    private Mind? outside;
    private readonly Dictionary<(string Place, int Distance), HashSet<(int Distance, string Place)>> risky = [];
    // When it could be calm for long enough for something they'd go for.
    private long? lookAgain;
    // The best thing that they'd go for if it were calm enough: what it's worth, and where it is.
    private (long Worth, string? Place) waitsFor;
    // The best thing that the storm itself kept them from under a roof in this decision, even if they don't remember the storm yet.
    private (long Worth, string? Place) keptByStorm;
    /// <summary>How bad it was when whoever is thinking right now set off for a roof, and how bad it is here now. Nothing if they aren't on the way to one.</summary>
    private long fledFrom, hereNow;
    private const int MaxGusts = 16;

    // Everybody whom this storm has driven back notices at once when it changes, and when it's over. They hear it under their roof as well.
    private void HearTheWind()
    {
        foreach (var m in minds.Values.Where(m => m.Storm != null).ToArray())
        {
            var storm = m.Storm!;
            int open = DangersNow().Open;
            if (AnyGlobalHazardActive() && open == storm.Severity) continue;
            minds[m.Profile.ActorId] = m with
            {
                Storm = !AnyGlobalHazardActive() ? null : storm with
                {
                    Severity = open, Since = tick,
                    Wind = tick == storm.Since ? storm.Wind : [.. storm.Wind.TakeLast(MaxGusts - 1), new(storm.Severity, (int)Math.Min(tick - storm.Since, int.MaxValue))]
                }
            };
        }
    }

    // Only trips that are risky tell them something that the wind doesn't.
    // The place that they walk to first can be safe enough, and only the next one is risky.
    private FeltStorm? SetsOff(Mind mind, Route way) => mind.Storm is { } storm && way.Open && (sites[mind.Place].Sheltered == true || fledFrom > 0)
        ? risky.GetValueOrDefault((way.Place, way.Distance)) is { Count: > 0 } goals && goals.OrderBy(g => g.Distance).ThenBy(g => g.Place, StringComparer.Ordinal).First() is var (ticks, goal)
            ? storm with { Risky = goal, Arrives = tick + ticks } : storm with { Risky = null, Arrives = null } : mind.Storm;

    private FeltStorm After(FeltStorm storm, bool won)
    {
        if (storm.Risky == null) return storm;
        storm = storm with { Risky = null, Arrives = null };
        if (storm.Wins + storm.Losses >= 64) storm = storm with { Wins = storm.Wins / 2, Losses = storm.Losses / 2 };
        return won ? storm with { Wins = storm.Wins + 1 } : storm with { Losses = storm.Losses + 1, FailedAt = tick };
    }

    // They were on their way to something, or just about to do it or to go on, and the storm is why they flee under a roof now. If it was worth more to them than the storm, it's something else that has kept them from it.
    private bool DrivenBack(Mind before, Mind now)
    {
        if (before.LastResult is not { Step: { Purpose: not ("shelter" or "return") } trip } last || last.Tick != tick || !(last.Kind is "arrived" or "interrupted" || last.Kind == "completed" && before.Storm?.Risky != null)) return false;
        int open = DangersNow().Open;
        // What a trip for a need is worth is written down with it. For everything else it's what they've chosen last.
        if (open == 0 || (trip.Worth ?? before.Choice?.Value) > HazardScore(open)) return false;
        // Whoever waits for an order that they can't go on with goes back there instead.
        if (now.Step?.Purpose == "shelter" || now is { WaitsAt: { } place, Step: { Purpose: "seek", NextAction: null, Work: null, Asset: null } } && sites[place.SiteId].Sheltered == true)
            return true;
        // Somebody who arrives under a roof on the way and turns back because a gust stops them from going on has learned about the storm, too (#656).
        if (keptByStorm is not { Worth: > 0, Place: { } goal } || sites[now.Place].Sheltered != true || now.Step is not { } step) return false;
        if (step.Purpose != "return" && (step.Worth ?? (now.Choice is { Tick: var ct } && ct == tick ? now.Choice.Value : null) ?? long.MaxValue) >= keptByStorm.Worth) return false;
        var known = BuildPlanningKnown(now);
        int needed = trip.NextAction is { } act && actions.TryGetValue(act, out var rule) ? rule.Units : 1;
        if (trip.TargetId != null &&
            (Map.HasTarget(now.Place, trip.TargetId) ||
             before.Sightings.Any(s => s.SiteId == now.Place && s.Targets.Any(t => t.TargetId == trip.TargetId))) &&
            (!known.TryGetValue(now.Place, out var hereSeen) || !hereSeen.Targets.Any(t => t.TargetId == trip.TargetId && t.Available >= needed)))
            return false;
        string id = now.Profile.ActorId;
        int fromHere = Routes(now.Place, known, id).FirstOrDefault(r => r.Place == goal)?.Distance ?? int.MaxValue;
        int fromNext = Routes(step.Destination, known, id).FirstOrDefault(r => r.Place == goal)?.Distance ?? int.MaxValue;
        return fromNext > fromHere;
    }

    // Somebody who gives up a trip because of a storm would set off again as soon as it's weaker, and give up again in the next gust, for good (#565). So from under a roof they only set off if it's likely to stay
    // calm for longer than the way takes. What's a gust depends on how much it's worth to them: one that they wouldn't go out in. They go by the last calms: the less often one was long enough, the more it has
    // to be worth. If none was ever more than just long enough, they go by how such trips went for them so far. If none of the calms that count now was long enough, but others were, they wait. And once it's been calm for longer than ever, and for
    // as long as the way takes, they go.
    // If hardly any calm is long enough, it can't be worth that much to them. Then many would never go, however hungry they are, so they try it and go by how it went (#661). That costs some of them, who would have waited for the long calm.
    // Whoever flees under a roof judges it the same way from wherever they are. Without a wind to remember they can't tell, and go on to the roof. They only try it for a single way: with several steps they'd
    // do the first one again and again, because the rest alone isn't worth a try any more.
    private bool StaysCalm(Route way, long value, Route setsOff, bool flees = false) =>
        StaysCalm(way, value, setsOff, flees, prefixWaits: false, recordRisky: true, out _, out _);

    private bool StaysCalm(Route way, long value, Route setsOff, bool flees, bool prefixWaits, bool recordRisky, out bool stormWaits, out (int Distance, string Place)? risk)
    {
        stormWaits = false;
        risk = null;
        // Whoever is out in it anyway goes on.
        if (outside is not { Storm: { } storm } || !flees && (!way.Open || sites[outside.Place].Sheltered != true)) return !flees;
        long calm = tick - storm.Since, now = HazardScore(storm.Severity);
        int last = storm.Wind.Length - 1;
        for (; last >= 0 && HazardScore(storm.Wind[last].Severity) < value; last--) calm += storm.Wind[last].Ticks;
        // No gust that they remember would keep them.
        if (last < 0) return true;
        var calms = CalmsBefore(storm, value);
        // What came after a calm like the last one tells them more than the rest.
        List<int> next = [.. calms.Where((_, i) => i > 0 && calms[i - 1] == calms[^1])];
        // If all of them have repeated themselves, they know which one it is this time. Otherwise some would set off in the same wrong one each time (#661). Less than two whole rounds isn't enough for that: in changeable weather it's only chance.
        if (Enumerable.Range(1, calms.Count / 2).FirstOrDefault(every => calms.Skip(every).SequenceEqual(calms.SkipLast(every))) is > 0 and var turns) next = [calms[^turns]];
        if (!next.Exists(c => c >= calm)) next = calms;
        int longer = next.Count(c => c >= calm), enough = next.Count(c => c > calm + way.Distance);
        bool just = next.Contains((int)Math.Min(calm + way.Distance, int.MaxValue));
        bool hasCalm = calms.Exists(c => c >= way.Distance);
        // With more than one place to go to, they'd set off for the first one.
        var first = (setsOff.Place, setsOff.Distance);
        bool likely = longer == 0 ? calm >= way.Distance : (Int128)value * enough > (Int128)now * longer;
        bool tryIt = !likely && !(flees && first != (way.Place, way.Distance)) && longer > 0 && (enough > 0 || just || !prefixWaits && !hasCalm);
        bool goes = likely || tryIt && WouldTry(storm, value, now);
        if (goes)
        {
            // A longer round can come by a place a second time, so it's also about when they'd be there.
            // Whoever turns around has just been caught. So it says something each time how that goes.
            if (tryIt || flees)
            {
                risk = (way.Distance, way.Place);
                if (recordRisky) (risky.TryGetValue(first, out var goals) ? goals : risky[first] = []).Add(risk.Value);
            }
            return true;
        }
        if (!flees && !likely && longer > 0 && enough == 0 && !just && hasCalm) stormWaits = true;
        // This can only change when this calm gets longer than one of the others, or as long as the way.
        long wait = calms.Select(c => c + 1L).Append(way.Distance).Where(c => c > calm).DefaultIfEmpty(long.MaxValue).Min();
        if (wait < long.MaxValue) lookAgain = Math.Min(lookAgain ?? long.MaxValue, tick + wait - calm);
        return false;
    }

    // How long it stayed calm each time before a gust, the latest last. This calm isn't one of them until it's over.
    private static List<int> CalmsBefore(FeltStorm storm, long value)
    {
        List<int> calms = [];
        long run = 0;
        foreach (var (severity, ticks) in storm.Wind.Append(new(storm.Severity, 0)))
        {
            if (HazardScore(severity) < value) { run += ticks; continue; }
            if (run > 0) calms.Add((int)Math.Min(run, int.MaxValue));
            run = 0;
        }
        return calms;
    }

    // They go by how such trips went. What has failed fades like everything else. After that they try it once more. If the wind is different each time, that's as soon as they've forgotten the wind they had then. If it keeps repeating itself, it would only fail again.
    private bool WouldTry(FeltStorm storm, long value, long danger) =>
        storm.FailedAt is long at && (tick - at >= World.Retention || at < storm.Since - storm.Wind.Sum(g => (long)g.Ticks) && !Repeats(storm.Wind)) ||
        (Int128)value * 2 * (storm.Wins + 1) > (Int128)danger * (storm.Wins + storm.Losses + 2);

    private static bool Repeats(Gust[] wind) => Enumerable.Range(1, wind.Length / 2).Any(every => wind.Skip(every).SequenceEqual(wind.SkipLast(every)));

    private void NoteStormBlock(Route route, long candidateValue, Route? setsOff = null)
    {
        if (candidateValue <= keptByStorm.Worth || outside == null || !route.Open) return;
        long siteDanger = Math.Max(Math.Max(route.SiteDanger, setsOff?.SiteDanger ?? 0), SiteDangerAt(outside.Place));
        string stormGoal = setsOff is { Open: true } && setsOff.Place != outside.Place ? setsOff.Place : route.Place;
        if (stormGoal != outside.Place && sites[outside.Place].Sheltered == true &&
            DangersNow().Open is > 0 and var open && route.Danger <= HazardScore(open) &&
            candidateValue > siteDanger)
            keptByStorm = (candidateValue, stormGoal);
    }

    // The way counts like the destination. Otherwise they would set off, find it isn't worth the danger and turn back, again and again (#458).
    // What they do on the spot turns nobody back. So it only has to be worth the danger there is right now, not the one they set off in (DangerScore).
    private bool HazardAllows(Route route, long candidateValue, long hereHazardScore, Route? setsOff = null) =>
        HazardAllows(route, candidateValue, hereHazardScore, setsOff, prefixWaits: false, recordRisky: true, out _, out _);

    private bool HazardAllows(Route route, long candidateValue, long hereHazardScore, Route? setsOff, bool prefixWaits, bool recordRisky, out bool stormWaits, out (int Distance, string Place)? risk)
    {
        long required = Math.Max(route.Distance == 0 ? Math.Min(hereHazardScore, DangerNow(route.Place)) : hereHazardScore, route.Danger);
        stormWaits = false;
        risk = null;
        bool allowed = (required <= 0 || candidateValue > required) && StaysCalm(route, candidateValue, setsOff ?? route, false, prefixWaits, recordRisky, out stormWaits, out risk);
        // Whoever flees under a roof goes on when it's weaker for a moment (DangerScore). But if they know this wind, they can tell whether it stays calm for long enough to turn around. They're out in it either way.
        if (!allowed && fledFrom > 0 && candidateValue > Math.Max(hereNow, route.Danger) && StaysCalm(route, candidateValue, setsOff ?? route, true, prefixWaits, recordRisky, out _, out risk)) allowed = true;
        if (allowed) stormWaits = false;
        if (!allowed && candidateValue > waitsFor.Worth && OnlyTheStorm(route, candidateValue, !prefixWaits)) waitsFor = (candidateValue, route.Place);
        return allowed;
    }

    // They're under a roof, nothing worse than the storm is in the way, and it can work from here: one of the calms before was longer than the way, or they'd still try it. Otherwise they'd wait for good for something they've given up on.
    private bool OnlyTheStorm(Route route, long value, bool allowWithoutCalm = true)
    {
        if (outside is not { Storm: { } storm } || !route.Open || sites[outside.Place].Sheltered != true || route.Danger > HazardScore(storm.Severity)) return false;
        var calms = CalmsBefore(storm, value);
        return calms.Exists(c => c > route.Distance) || (allowWithoutCalm || calms.Exists(c => c >= route.Distance)) && calms.Count > 0 && WouldTry(storm, value, storm.Wind.Min(g => HazardScore(g.Severity)));
    }

    // For a place that may not be on any way they know.
    private bool HazardAllows(string dest, long candidateValue, Dictionary<string, Sighting> known, long hereHazardScore, List<Route> routes, string actor) =>
        routes.FirstOrDefault(r => r.Place == dest) is { } liked
            ? Ways(liked, routes[0].Place, known, actor, true).Any(way => HazardAllows(way, candidateValue, hereHazardScore))
            : HazardAllows(new Route(dest, dest, 1, Danger: DangerAt(dest, known)) { Open = OutInIt(dest, known), SiteDanger = SiteDangerAt(dest) }, candidateValue, hereHazardScore);

    // The way they prefer can be longer than the fastest one, because of what they remember about roads or because of danger.
    private bool CanHurry(string actor) => Journey(actor) != null || hazards.Count > 0 && AnyActiveHazards();

    internal bool ReportHazard(HazardReport input)
    {
        _ = World;
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.ConditionId, "conditionId");
        ModuleCatalog.CheckId(input.Kind, "kind");
        ModuleCatalog.CheckId(input.Source, "source");
        if (input.World != null && input.World != world)
            throw new ArgumentException("Hazard world mismatch.");
        Require(input.Scope is "global" or "site", "Hazard scope must be 'global' or 'site'.");
        Require(input.Revision > 0, "Hazard revision must be positive.");

        string[] normalizedSites;
        if (input.Scope == "global")
        {
            Require(input.SiteIds is null or { Length: 0 }, "Global hazard cannot target explicit siteIds.");
            normalizedSites = [];
        }
        else
        {
            Require(input.SiteIds is { Length: > 0 and <= 256 }, "Site hazard requires 1..256 siteIds.");
            var unique = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string siteId in input.SiteIds!)
            {
                ModuleCatalog.CheckId(siteId, "siteId");
                Require(unique.Add(siteId), "Duplicate siteId in hazard report.");
            }
            normalizedSites = [.. unique];
        }

        hazards.TryGetValue(input.ConditionId, out var prev);
        if (prev != null)
        {
            if (input.Revision == prev.Revision)
            {
                bool same = prev.Scope == input.Scope &&
                            prev.SiteIds.SequenceEqual(normalizedSites, StringComparer.Ordinal) &&
                            prev.Severity == input.Severity &&
                            prev.Kind == input.Kind &&
                            prev.Tick == input.Tick &&
                            prev.Until == input.Until &&
                            prev.Source == input.Source &&
                            prev.Active == input.Active;
                Require(same, "Conflicting hazard revision.");
                return false;
            }
            Require(input.Revision > prev.Revision, "Stale hazard revision.");
        }

        Require(input.Tick == tick, "Hazard report tick must match the behavior clock.");
        Require(input.Until == null || input.Until.Value <= MaxTick, "Hazard expiry exceeds simulation range.");
        if (input.Active)
        {
            Require(input.Severity is >= 1 and <= 100 &&
                    (input.Until == null || (input.Until.Value > input.Tick && input.Until.Value - input.Tick <= MaxCost)),
                "Active hazard requires severity in 1..100 and either open-ended or finite positive duration.");
        }
        else
        {
            Require(input.Severity is >= 0 and <= 100 && (input.Until == null || input.Until.Value >= input.Tick),
                "Cleared hazard requires severity in 0..100 and open-ended or until >= tick.");
        }
        if (input.Scope == "site")
            Require(normalizedSites.All(s => sites.ContainsKey(s) && !retiredSites.Contains(s)),
                "Unknown or retired hazard site.");
        if (!hazards.ContainsKey(input.ConditionId))
        {
            if (RuntimeRetainSettledHazards is int retainHazards && retainHazards < MaxHazards)
            {
                int trigger = Math.Min(MaxHazards, Math.Max(retainHazards * 2, retainHazards + 16));
                if (hazards.Count >= trigger) PruneSettledHazards(retainHazards);
            }
            HazardLimit.Require(hazards.Count, null, RuntimeRetainSettledHazards);
        }

        var nextRecord = new HazardRecord(
            input.ConditionId, input.Scope, normalizedSites, input.Severity, input.Kind,
            input.Tick, input.Revision, input.Source, input.Active, ExpiryEmitted: !input.Active)
        {
            Until = input.Until
        };
        bool stormed = AnyGlobalHazardActive();
        hazards[input.ConditionId] = nextRecord;
        hazardChanges++;
        if (input.Scope == "global" || prev?.Scope == "global") HearTheWind();
        // It's a new storm unless one was still going on. However it changes until then, the places where they have looked stay the same (#493).
        if (!stormed && AnyGlobalHazardActive())
            foreach (var m in minds.Values.Where(m => m.Shelter != null || m.Looked != null).ToArray())
                minds[m.Profile.ActorId] = m with { Shelter = m.Shelter == null ? null : m.Shelter with { CheckedSites = null, Roads = null, Worth = null }, Looked = null };

        string? singleSite = normalizedSites.Length == 1 ? normalizedSites[0] : null;
        HazardDelta?.Invoke(tick, input.Active ? "hazardReported" : "hazardCleared", null, singleSite,
            input.Kind, input.ConditionId, input.Severity);

        if (input.Active)
        {
            // However strong a fire is and however long it lasts, the places where they have looked for shelter stay the same (#493).
            // If it had run out, it's a new one, also for those who are still on the way.
            if (prev != null && IsHazardEffective(prev) && prev.SiteIds.SequenceEqual(nextRecord.SiteIds, StringComparer.Ordinal))
                foreach (var m in minds.Values.Where(m => m.Shelter is { } s && s.ConditionId == input.ConditionId && s.Revision == prev.Revision).ToArray())
                    minds[m.Profile.ActorId] = m with { Shelter = m.Shelter! with { Revision = input.Revision } };
            PreemptAndWakeForHazards(input.ConditionId);
            if (prev != null && (nextRecord.Severity < prev.Severity || prev.Scope != nextRecord.Scope ||
                !prev.SiteIds.SequenceEqual(nextRecord.SiteIds, StringComparer.Ordinal)))
                WakeDueAssetHoldersForHazardRecord(prev);
        }
        else
        {
            WakeAfterHazardClear(input.ConditionId);
            if (prev != null && (prev.Scope != nextRecord.Scope ||
                !prev.SiteIds.SequenceEqual(nextRecord.SiteIds, StringComparer.Ordinal)))
                WakeDueAssetHoldersForHazardRecord(prev);
        }
        // One that has run out isn't there any more. So it's a change if it comes back the same.
        static int Now(HazardRecord? h) => h is { ExpiryEmitted: false } ? h.Severity : 0;
        if (Now(prev) != Now(nextRecord) || Now(nextRecord) > 0 && !prev!.SiteIds.SequenceEqual(nextRecord.SiteIds, StringComparer.Ordinal))
            WakeWhoCouldBeLate(nextRecord, prev);
        WakeAllSustained();
        return true;
    }

    internal HazardStatusView HazardStatus(HazardQuery query)
    {
        _ = World;
        ArgumentNullException.ThrowIfNull(query);
        if (query.ConditionId != null) ModuleCatalog.CheckId(query.ConditionId, "conditionId");
        if (query.SiteId != null) ModuleCatalog.CheckId(query.SiteId, "siteId");

        var matchedHazards = new List<HazardView>();
        foreach (var h in hazards.Values.OrderBy(x => x.ConditionId, StringComparer.Ordinal))
        {
            if (query.ConditionId != null && h.ConditionId != query.ConditionId) continue;
            bool effective = IsHazardEffective(h);
            if (query.ActiveOnly && !effective) continue;
            if (query.SiteId != null)
            {
                bool siteMatch = h.Scope == "global"
                    ? (sites.TryGetValue(query.SiteId, out var siteObj) && siteObj.Sheltered != true)
                    : h.SiteIds.Contains(query.SiteId, StringComparer.Ordinal);
                if (!siteMatch) continue;
            }
            matchedHazards.Add(new(h.ConditionId, h.Scope, [.. h.SiteIds], h.Severity, h.Kind,
                h.Tick, h.Until, h.Revision, h.Source, h.Active, effective));
        }

        var exposedActors = new List<HazardActorExposure>();
        foreach (string id in minds.Keys.Order(StringComparer.Ordinal))
        {
            var m = minds[id];
            if (m.RetiredAt != null || NetworkTransit?.Invoke(id) == true) continue;
            if (query.SiteId != null && m.Place != query.SiteId) continue;
            bool siteSheltered = sites[m.Place].Sheltered == true;
            HazardRecord? dom;
            int sev;
            if (query.ConditionId != null)
            {
                if (hazards.TryGetValue(query.ConditionId, out var fh) && IsHazardEffective(fh) &&
                    ((fh.Scope == "global" && !siteSheltered) ||
                     (fh.Scope == "site" && fh.SiteIds.Contains(m.Place, StringComparer.Ordinal))))
                {
                    dom = fh;
                    sev = fh.Severity;
                }
                else
                {
                    dom = null;
                    sev = 0;
                }
                if (sev <= 0 && m.Shelter?.ConditionId != query.ConditionId) continue;
            }
            else
            {
                sev = MaxHazardSeverityAt(m.Place, siteSheltered, out dom);
            }
            if (sev <= 0 && m.Shelter == null) continue;
            if (query.ActiveOnly && sev <= 0 && !AnyActiveHazards()) continue;

            bool hostSuggest = false;
            int effectiveSev = query.ConditionId != null
                ? MaxHazardSeverityAt(m.Place, siteSheltered, out _)
                : sev;
            if (effectiveSev > 0 && HostExecutes(m) && !m.Waiting && m.Step != null && tick < m.Due &&
                m.Progress?.State is not ("paused" or "ready"))
            {
                if (m.Step.ActionId != null && m.Step.Setting == null &&
                    actors[id].Last?.Intent is { } intent &&
                    HazardScore(effectiveSev) > intent.Score &&
                    intent.CanInterrupt == true &&
                    actions[intent.ActionId].Divisible == true &&
                    !laws.ContainsKey(actions[intent.ActionId].ResourceId) &&
                    detachedAt.GetValueOrDefault(intent.TargetId) <= (intent.MapRevision ?? 0))
                {
                    hostSuggest = true;
                }
                else if (m.Step.Work is { Operation: not null, Pickup: null } w &&
                         batches.TryGetValue(w.OrderId, out var wb) &&
                         HazardScore(effectiveSev) > wb.Order.Importance * 100L)
                {
                    hostSuggest = true;
                }
            }

            exposedActors.Add(new(
                id,
                m.Place,
                siteSheltered,
                dom?.ConditionId ?? m.Shelter?.ConditionId,
                sev,
                m.Shelter?.Status,
                m.Shelter?.TargetSiteId,
                hostSuggest));
        }

        return new(tick, [.. matchedHazards], [.. exposedActors]);
    }

    private bool CanAutoPreemptSimStep(Mind m, int hazardSeverity, out Participant actor,
        out Decision last, out Intent intent, out ActionRule rule, out int completed, out int delta,
        out LevelState[] levels)
    {
        actor = actors[m.Profile.ActorId];
        last = actor.Last!;
        intent = last?.Intent!;
        rule = null!;
        completed = 0;
        delta = 0;
        levels = [];
        if (HostExecutes(m) || m.Waiting || m.Step?.ActionId == null || m.Step.Setting != null ||
            m.Progress?.State is "paused" or "ready" || tick >= m.Due)
            return false;
        if (last?.Intent == null || HazardScore(hazardSeverity) <= intent.Score || intent.CanInterrupt != true)
            return false;
        rule = actions[intent.ActionId];
        if (rule.Divisible != true || laws.ContainsKey(rule.ResourceId) ||
            detachedAt.GetValueOrDefault(intent.TargetId) > (intent.MapRevision ?? 0))
            return false;
        int priorTicks = intent.Offset ?? 0;
        int elapsed = checked((int)(tick - last.Tick));
        if (elapsed <= 0) return false;
        completed = priorTicks + elapsed;
        delta = elapsed;
        var computed = TryComputeInterruptedLevels(actor, rule, delta);
        if (computed == null) return false;
        levels = computed;
        return true;
    }

    private bool CanAutoPreemptSimStepAtNextTick(Mind m, int hazardSeverity, out long candidateTick)
    {
        candidateTick = long.MaxValue;
        if (HostExecutes(m) || m.Waiting || m.Step?.ActionId == null || m.Step.Setting != null ||
            m.Progress?.State is "paused" or "ready" || tick >= m.Due)
            return false;
        var actor = actors[m.Profile.ActorId];
        var last = actor.Last;
        if (last?.Intent is not { } intent || HazardScore(hazardSeverity) <= intent.Score || intent.CanInterrupt != true)
            return false;
        var rule = actions[intent.ActionId];
        if (rule.Divisible != true || laws.ContainsKey(rule.ResourceId) ||
            detachedAt.GetValueOrDefault(intent.TargetId) > (intent.MapRevision ?? 0))
            return false;
        if (last.Tick < tick) return false;
        long nextTick = last.Tick + 1;
        if (nextTick >= m.Due) return false;
        foreach (var e in rule.Effects)
        {
            var st = Array.Find(actor.Levels, l => l.NeedId == e.NeedId);
            if (st == null) return false;
            int level = Level(st, nextTick) + e.Delta / rule.Duration;
            if (level < 0 && !Learns(actor.ActorId)) return false;
        }
        candidateTick = nextTick;
        return true;
    }

    private bool PreemptAndWakeForHazards(string? updatedConditionId = null)
    {
        bool changed = false;
        foreach (string id in ActorsToCheck(hazardRound, minds.Keys))
        {
            if (!minds.TryGetValue(id, out var m) || m.RetiredAt != null || NetworkTransit?.Invoke(id) == true) continue;
            // Between changes only running steps are checked. Somebody without a step has already decided about these hazards
            // and waits for a change. Waking them again would stop the clock (#391) or let the host's pace decide.
            if (updatedConditionId == null && m.Step == null) continue;
            int sev = MaxHazardSeverityAt(m.Place, sites[m.Place].Sheltered == true, out var dom);
            if (sev <= 0)
            {
                if (updatedConditionId != null && m.Shelter?.ConditionId == updatedConditionId &&
                    m.Step == null && !m.Waiting && DecidesAt(m) > tick && queue.Contains(Key(m)))
                {
                    queue.Remove(Key(m));
                    var cleared = !AnyActiveHazards() ? null : m.Shelter;
                    var w = m with { Due = tick, Priority = Urgency(m.Profile, tick), Shelter = cleared };
                    minds[id] = w;
                    queue.Add(Key(w));
                    changed = true;
                }
                continue;
            }

            if (m.Step == null && !m.Waiting)
            {
                if (activeSustainedByActor.TryGetValue(id, out var susOcc) && susOcc.State == "releasing")
                    continue;
                if (DecidesAt(m) > tick && queue.Contains(Key(m)))
                {
                    queue.Remove(Key(m));
                    var w = m with { Due = tick, Priority = Urgency(m.Profile, tick) };
                    minds[id] = w;
                    queue.Add(Key(w));
                    changed = true;
                }
                continue;
            }

            if (CanAutoPreemptSimStep(m, sev, out var actor, out var last, out var intent, out var rule,
                out int completed, out int delta, out var levels))
            {
                string nextProgressState = rule.Discretionary == true ? "abandoned" : "ready";
                CommitInterruption(m, actor, last, intent, rule, levels, m.Step!.Token, completed, delta,
                    "hazard", "sim", m.Owner?.Revision ?? 0, nextProgressState);
                HazardDelta?.Invoke(tick, "hazardInterrupted", id, m.Place, dom!.Kind, dom.ConditionId, sev);
                changed = true;
            }
        }
        return changed;
    }

    private bool WakeAfterHazardClear(string conditionId)
    {
        bool anyActive = AnyActiveHazards();
        bool changed = false;
        foreach (string id in minds.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[id];
            if (m.RetiredAt != null) continue;
            bool hadThisShelter = m.Shelter?.ConditionId == conditionId;
            // The end of one hazard can open the way out of another.
            bool relevant = hadThisShelter || (!anyActive && m.Shelter != null) ||
                m.Progress?.State is "ready" or "paused" || IsExposedAndIdle(m);
            if (!relevant) continue;

            var next = m.Step == null && m.Shelter != null && (!anyActive || hadThisShelter) ? StopLooking(m, stays: true) : m;
            if (m.Step == null && !m.Waiting && DecidesAt(m) > tick && queue.Contains(Key(m)))
            {
                queue.Remove(Key(m));
                next = next with { Due = tick, Priority = Urgency(m.Profile, tick) };
                queue.Add(Key(next));
                changed = true;
            }
            minds[id] = next;
        }
        if (hazards.TryGetValue(conditionId, out var clearedHazard))
            changed |= WakeDueAssetHoldersForHazardRecord(clearedHazard);
        return changed;
    }

    // A danger on the way can keep them from an order, a ticket, a return or a job. When it changes, they decide again at once. Otherwise
    // they could notice too late (#458).
    private void WakeWhoCouldBeLate(HazardRecord hazard, HazardRecord? before = null)
    {
        bool everywhere = hazard.Scope == "global" || before?.Scope == "global";
        var places = hazard.SiteIds.Concat(before?.SiteIds ?? []).ToHashSet(StringComparer.Ordinal);
        bool tickets = shortages.Values.Any(t => t.Status == "open");
        foreach (string id in minds.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[id];
            // Whoever is already getting up decides again once the host says that they're up.
            if (m.Step != null || DecidesAt(m) <= tick || NetworkTransit?.Invoke(id) == true ||
                activeSustainedByActor.TryGetValue(id, out var nap) && nap.State == "releasing" ||
                !everywhere && !m.Sightings.Any(s => places.Contains(s.SiteId) || s.Exits.Any(places.Contains))) continue;
            if (!tickets && !carrying.ContainsKey(id) && !(borrowedByHolder.GetValueOrDefault(id)?.Count > 0) &&
                m.Goals?.Any(g => NextCall(g, tick, null) < MaxTick) != true) continue;
            if (!queue.Remove(Key(m))) continue;
            var woken = m with { Due = tick, Priority = Urgency(m.Profile, tick) };
            minds[id] = woken;
            queue.Add(Key(woken));
        }
    }

    private bool IsExposedAndIdle(Mind m) =>
        m.Step == null && NetworkTransit?.Invoke(m.Profile.ActorId) != true &&
        !(activeSustainedByActor.TryGetValue(m.Profile.ActorId, out var occupancy) && occupancy.State == "releasing") &&
        MaxHazardSeverityAt(m.Place, sites[m.Place].Sheltered == true, out _) > 0;

    private long NextHazardEventTick(long until)
    {
        if (hazards.Count == 0) return long.MaxValue;
        long earliest = long.MaxValue;
        bool anyActive = false;
        foreach (var h in hazards.Values)
        {
            if (h.Active && !h.ExpiryEmitted)
            {
                if (h.Until is long hu)
                {
                    if (hu <= until)
                        earliest = Math.Min(earliest, Math.Max(tick, hu));
                    if (tick >= h.Tick && tick < hu) anyActive = true;
                }
                else if (tick >= h.Tick)
                {
                    anyActive = true;
                }
            }
        }
        if (!anyActive) return earliest;
        foreach (string id in ActorsToCheck(nextHazardRound, minds.Keys))
            nextHazardRound.SetNext(id, minds.TryGetValue(id, out var m) ? HazardPreemptTick(m, until) : long.MaxValue);
        return Math.Min(earliest, nextHazardRound.Next);
    }

    private long HazardPreemptTick(Mind m, long until)
    {
        if (m.RetiredAt != null || HostExecutes(m) || m.Waiting || m.Step?.ActionId == null ||
            m.Step.Setting != null || tick >= m.Due || NetworkTransit?.Invoke(m.Profile.ActorId) == true)
            return long.MaxValue;
        int sev = MaxHazardSeverityAt(m.Place, sites[m.Place].Sheltered == true, out var dom);
        if (sev <= 0 || dom == null) return long.MaxValue;
        return CanAutoPreemptSimStepAtNextTick(m, sev, out long candTick) &&
            (dom.Until == null || candTick < dom.Until.Value) && candTick <= until ? candTick : long.MaxValue;
    }

    private bool RefreshHazards()
    {
        if (hazards.Count == 0) return false;
        bool changed = false;
        foreach (string cid in hazards.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var h = hazards[cid];
            if (h.Active && !h.ExpiryEmitted && h.Until is long hu && tick >= hu)
            {
                hazards[cid] = h with { ExpiryEmitted = true };
                string? singleSite = h.SiteIds.Length == 1 ? h.SiteIds[0] : null;
                HazardDelta?.Invoke(tick, "hazardExpired", null, singleSite, h.Kind, cid, h.Severity);
                changed |= WakeAfterHazardClear(cid);
                WakeWhoCouldBeLate(h);
                changed = true;
            }
        }
        if (changed) HearTheWind();
        if (AnyActiveHazards())
            changed |= PreemptAndWakeForHazards();
        return changed;
    }

    private void OnShelterTopologyChanged(string? affectedSiteId, bool clearCheckedSites)
    {
        if (hazards.Count == 0) return;
        foreach (string id in minds.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[id];
            if (m.RetiredAt != null) continue;
            if (!clearCheckedSites && m.Place != affectedSiteId) continue;
            var updated = m;
            if (clearCheckedSites && m.Shelter is { CheckedSites: not null } sh)
                updated = updated with { Shelter = sh with { CheckedSites = null, Roads = null, MapRevision = CurrentMapRevision } };
            if (clearCheckedSites && m.Looked is { } was)
                updated = updated with { Looked = was.TargetSiteId == null ? null : was with { CheckedSites = null, Roads = null } };
            if (m.Step == null && !m.Waiting && DecidesAt(m) > tick && queue.Contains(Key(m)))
            {
                queue.Remove(Key(m));
                updated = updated with { Due = tick, Priority = Urgency(m.Profile, tick) };
                queue.Add(Key(updated));
            }
            minds[id] = updated;
        }
    }

    private List<Route> SafeShelterRoutes(string origin, Dictionary<string, Sighting> known, string actor)
    {
        var book = Journey(actor);
        var order = new PriorityQueue<Route, (long, int)>();
        var result = new List<Route>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var removed = known.Values.SelectMany(s => s.Removed ?? []).ToHashSet(StringComparer.Ordinal);
        int sequence = 0;
        order.Enqueue(new(origin, origin, 0), (0, 0));
        while (order.TryDequeue(out var here, out _))
        {
            if (!visited.Add(here.Place)) continue;
            result.Add(here);
            if (!known.TryGetValue(here.Place, out var map)) continue;
            foreach (string next in map.Exits)
            {
                if (visited.Contains(next) || removed.Contains(next) || IsSiteTargetedBySiteHazard(next)) continue;
                if (RegionTransitBlocked?.Invoke(actor, here.Place, next) == true) continue;
                int cost = Travel(map, next);
                long rank = here.Preference + (book != null ? Rank(book, here.Place, next, cost) : 100L * cost);
                order.Enqueue(new(next, here.Distance == 0 ? next : here.First, here.Distance + cost, rank),
                    (rank, ++sequence));
            }
        }
        return result;
    }

    // They do something else now. While the storm goes on, they still know where they have looked for a roof (#495), and that includes this place.
    // If they stay here for it, they still know where they were going, too.
    private Mind StopLooking(Mind mind, bool stays = false)
    {
        if ((mind.Shelter ?? mind.Looked) is not { } search || mind.Shelter != null && !AnyGlobalHazardActive()) return mind with { Shelter = null };
        bool aims = stays && search.Status == "seeking" && search.TargetSiteId != mind.Place;
        string[]? looked = search.CheckedSites;
        if (mind.Shelter != null && sites[mind.Place].Sheltered != true && looked?.Contains(mind.Place, StringComparer.Ordinal) == false)
            looked = [.. looked.Append(mind.Place).Order(StringComparer.Ordinal)];
        return mind with
        {
            Shelter = null,
            Looked = aims ? search with { CheckedSites = looked } : looked == null ? null : search with { Status = "blocked", TargetSiteId = null, CheckedSites = looked, Worth = null }
        };
    }

    // While they look for a roof in a storm, they don't forget the roads at places where they have looked or have seen one. Otherwise they couldn't
    // get to a roof behind a place they have forgotten.
    private Mind KeepRoads(Mind mind)
    {
        // The same goes for the way back to where they wait for an order (#503).
        if (mind.WaitsAt is { } waits) mind = mind with { WaitsAt = waits with { Roads = Kept(mind, waits.Roads, _ => true) } };
        if ((mind.Shelter ?? mind.Looked) is not { CheckedSites: { } looked } search || !AnyGlobalHazardActive()) return mind;
        search = search with { Roads = Kept(mind, search.Roads, s => s.Sheltered == true || looked.Contains(s.SiteId, StringComparer.Ordinal)) };
        return mind.Shelter != null ? mind with { Shelter = search } : mind with { Looked = search };
    }

    private ShelterRoads[]? Kept(Mind mind, ShelterRoads[]? roads, Func<Sighting, bool> which)
    {
        var forgotten = mind.Sightings.Where(s => tick - s.Tick >= World.Retention && which(s)).Select(s => new ShelterRoads(s.SiteId, s.Exits, s.Costs) { Sheltered = s.Sheltered }).ToArray();
        if (forgotten.Length == 0 && roads?.Any(r => r.SiteId == mind.Place) != true) return roads;
        roads = [.. forgotten.Concat(roads ?? []).Where(r => r.SiteId != mind.Place).DistinctBy(r => r.SiteId, StringComparer.Ordinal).OrderBy(r => r.SiteId, StringComparer.Ordinal)];
        return roads.Length == 0 ? null : roads;
    }

    private Dictionary<string, Sighting> With(Dictionary<string, Sighting> known, ShelterRoads[] roads)
    {
        known = new(known, StringComparer.Ordinal);
        foreach (var r in roads) known.TryAdd(r.SiteId, new(r.SiteId, tick, r.Exits, []) { Costs = r.Costs, Sheltered = r.Sheltered });
        return known;
    }

    // Whoever has set off to look for a roof goes on to that place, even if the storm is weaker for a moment. Otherwise they'd turn back and forth
    // between it and what's worth going out for in the weaker one (#495).
    private long DangerScore(Mind mind, int severity) => severity > 0 ? Math.Max(HazardScore(severity), SetOffAt(mind)) : HazardScore(severity);

    private long SetOffAt(Mind mind) => (mind.Shelter ?? mind.Looked) is { TargetSiteId: { } aim, Worth: { } worth } && aim != mind.Place && AnyGlobalHazardActive() ? worth : 0;

    // They don't go where they would be late for something that's worth more than the danger (inTime).
    private Mind TryPlanShelter(Mind mind, Dictionary<string, Sighting> known, List<Route> allRoutes,
        HazardRecord dom, long hazardScore, string? context, Func<Route, bool> inTime, PersonalMemory? memory = null)
    {
        string id = mind.Profile.ActorId;
        var checkedSet = new HashSet<string>(StringComparer.Ordinal);
        ShelterRoads[]? roads = null;
        bool hasGlobal = AnyGlobalHazardActive();
        // In a storm a roof that's no use right now can be later, so it doesn't count as looked at. Older saves can have some on the list.
        bool Counts(string place) => !hasGlobal || sites[place].Sheltered != true;
        // On the way another danger can become the worst one. Until they are out of danger, they remember where they have looked (#458).
        if ((mind.Shelter ?? mind.Looked) is { CheckedSites: not null } prev && prev.MapRevision == CurrentMapRevision &&
            (hasGlobal || hazards.TryGetValue(prev.ConditionId, out var since) && prev.Revision == since.Revision))
        {
            foreach (string s in prev.CheckedSites.Where(Counts)) checkedSet.Add(s);
            if (hasGlobal) roads = prev.Roads;
        }
        if (checkedSet.Count < MaxCheckedShelterSites && Counts(mind.Place))
            checkedSet.Add(mind.Place);
        long? worth = hasGlobal ? Math.Max(HazardScore(hazards.Values.Where(h => h.Scope == "global" && IsHazardEffective(h)).Max(h => h.Severity)), SetOffAt(mind)) : null;
        string[] nextChecked = [.. checkedSet.Order(StringComparer.Ordinal)];
        if (roads != null)
        {
            known = With(known, roads);
            allRoutes = Routes(mind.Place, known, id);
        }

        var safeRoutes = SafeShelterRoutes(mind.Place, known, id);
        Route? SelectSafe(IEnumerable<Route> pool) => pool
            .Where(r => r.Distance > 0 &&
                        !retiredSites.Contains(r.Place) &&
                        !IsSiteTargetedBySiteHazard(r.Place) &&
                        (!hasGlobal || (known.TryGetValue(r.Place, out var s) && s.Sheltered == true)) &&
                        inTime(r))
            .OrderBy(r => r.Distance)
            .ThenBy(r => r.Preference)
            .ThenBy(r => known.TryGetValue(r.Place, out var ks) && ks.Sheltered == true ? 0 : 1)
            .ThenBy(r => r.Place == mind.Profile.Home ? 0 : 1)
            .ThenBy(r => r.Place, StringComparer.Ordinal)
            .FirstOrDefault();

        Route? SelectUnchecked(IEnumerable<Route> pool) => pool
            .Where(r => r.Distance > 0 &&
                        !retiredSites.Contains(r.Place) &&
                        !IsSiteTargetedBySiteHazard(r.Place) &&
                        !checkedSet.Contains(r.Place) &&
                        inTime(r))
            .OrderBy(r => r.Distance)
            .ThenBy(r => r.Preference)
            .ThenBy(r => r.Place, StringComparer.Ordinal)
            .FirstOrDefault();

        // The way they like best can be too slow.
        IEnumerable<Route> Others() => AllWays(mind.Place, known, id).Values.Select(ways => ways.FirstOrDefault(inTime)).OfType<Route>();
        Route? target = SelectSafe(safeRoutes) ?? SelectSafe(allRoutes) ?? SelectSafe(Others());
        if (target == null && hasGlobal && checkedSet.Count < MaxCheckedShelterSites)
            target = SelectUnchecked(safeRoutes) ?? SelectUnchecked(allRoutes) ?? SelectUnchecked(Others());

        if (target != null && tick <= MaxTick - Travel(known[mind.Place], target.First))
        {
            var walk = new PendingStep("", "shelter", target.First, tick + Travel(known[mind.Place], target.First),
                ContextId: context)
            {
                MapRevision = CurrentMapRevision == 0 ? null : CurrentMapRevision,
                TravelTicks = Journey(id) == null ? null : Travel(known[mind.Place], target.First),
                JourneyProof = Journey(id)?.Proof,
                Cargo = Cargo(id),
                Attribution = BuildAttribution(id, "hazard", dom.ConditionId,
                    new("hazard", dom.ConditionId, SubjectId: dom.Kind,
                        SiteId: dom.SiteIds?.FirstOrDefault(), Tick: dom.Tick, Weight: dom.Severity),
                    dom, memory)
            };
            walk = walk with { Token = TripToken(mind, walk) };
            return mind with
            {
                Step = walk,
                Due = walk.DueTick,
                Priority = 0,
                Choice = new(tick, "shelter", dom.ConditionId, dom.Until, hazardScore),
                Shelter = new(dom.ConditionId, dom.Revision, "seeking", target.Place, nextChecked, CurrentMapRevision) { Roads = roads, Worth = worth },
                Looked = null
            };
        }

        return mind with
        {
            Choice = new(tick, "shelterBlocked", dom.ConditionId, dom.Until, hazardScore),
            Shelter = new(dom.ConditionId, dom.Revision, "blocked", null, nextChecked, CurrentMapRevision) { Roads = roads },
            Looked = null
        };
    }

    // The hazards that must stay. With the setting off all do.
    private int HazardsInUse => hazards.Count - (HazardLimit.On(RuntimeRetainSettledHazards) ? SettledHazards().Count : 0);

    private List<(long SettledAt, long Tick, string ConditionId)> SettledHazards()
    {
        HashSet<string>? pinned = null;
        List<(long SettledAt, long Tick, string ConditionId)> candidates = [];
        foreach (var h in hazards.Values)
        {
            if (h.Active && (!h.ExpiryEmitted || h.Until is not long hu || tick < hu))
                continue;
            if (pinned == null)
            {
                pinned = new HashSet<string>(StringComparer.Ordinal);
                foreach (var m in minds.Values)
                    if ((m.Shelter ?? m.Looked)?.ConditionId is string scid)
                        pinned.Add(scid);
            }
            if (pinned.Contains(h.ConditionId))
                continue;
            long settledAt = !h.Active ? h.Tick : (h.Until ?? h.Tick);
            candidates.Add((settledAt, h.Tick, h.ConditionId));
        }
        return candidates;
    }

    private void PruneSettledHazards(int retain)
    {
        var candidates = SettledHazards();
        if (candidates.Count == 0) return;
        int overCap = Math.Max(0, hazards.Count - (MaxHazards - 1));
        int toRemove = Math.Min(candidates.Count, Math.Max(Math.Max(0, candidates.Count - retain), overCap));
        if (toRemove == 0) return;
        candidates.Sort((a, b) =>
        {
            int c = a.SettledAt.CompareTo(b.SettledAt);
            if (c != 0) return c;
            c = a.Tick.CompareTo(b.Tick);
            return c != 0 ? c : string.CompareOrdinal(a.ConditionId, b.ConditionId);
        });
        for (int i = 0; i < toRemove; i++)
            hazards.Remove(candidates[i].ConditionId);
    }

    private HazardRecord[]? CaptureHazards() => hazards.Count == 0
        ? null
        : hazards.Values.OrderBy(h => h.ConditionId, StringComparer.Ordinal)
            .Select(h => h with { SiteIds = [.. h.SiteIds] })
            .ToArray();

    private void RestoreHazards(HazardRecord[]? saved)
    {
        if (saved == null) return;
        Require(saved.Length <= MaxHazards, "Too many saved hazards.");
        foreach (var h in saved)
        {
            ArgumentNullException.ThrowIfNull(h);
            ModuleCatalog.CheckId(h.ConditionId, "conditionId");
            ModuleCatalog.CheckId(h.Kind, "kind");
            ModuleCatalog.CheckId(h.Source, "source");
            Require(h.Scope is "global" or "site", "Invalid saved hazard scope.");
            Require(h.Revision > 0 && h.Tick >= 0 && h.Tick <= tick && (h.Until == null || h.Until.Value <= MaxTick),
                "Invalid saved hazard revision or timestamps.");
            Require(h.SiteIds != null, "Missing saved hazard siteIds.");
            if (h.Scope == "global")
                Require(h.SiteIds!.Length == 0, "Invalid siteIds on saved global hazard.");
            else
            {
                Require(h.SiteIds!.Length is > 0 and <= 256, "Invalid siteIds on saved site hazard.");
                string? prev = null;
                foreach (string s in h.SiteIds)
                {
                    ModuleCatalog.CheckId(s, "siteId");
                    Require(sites.ContainsKey(s) && (prev == null || string.CompareOrdinal(prev, s) < 0),
                        "Invalid or unsorted siteId on saved hazard.");
                    prev = s;
                }
            }
            if (h.Active)
            {
                Require(h.Severity is >= 1 and <= 100 &&
                        (h.Until == null
                            ? !h.ExpiryEmitted
                            : (h.Until.Value > h.Tick && h.Until.Value - h.Tick <= MaxCost && (!h.ExpiryEmitted || tick >= h.Until.Value))),
                    "Invalid active saved hazard.");
            }
            else
            {
                Require(h.Severity is >= 0 and <= 100 && (h.Until == null || h.Until.Value >= h.Tick) && h.ExpiryEmitted,
                    "Invalid cleared saved hazard.");
            }
            Require(hazards.TryAdd(h.ConditionId, h with { SiteIds = [.. h.SiteIds] }),
                "Duplicate saved hazard.");
        }
    }

    private void ValidateShelter(Mind m)
    {
        if (m.RetiredAt != null)
        {
            Require(m.Shelter == null && m.Looked == null, "Retired actor cannot retain shelter state.");
            return;
        }
        Require(m.Looked is null or { Status: "seeking" } or { Status: "blocked", CheckedSites: not null } && (m.Shelter == null || m.Looked == null), "Invalid places where they have looked for shelter.");
        if ((m.Shelter ?? m.Looked) is not { } sh) return;
        ModuleCatalog.CheckId(sh.ConditionId, "conditionId");
        Require(hazards.TryGetValue(sh.ConditionId, out var h) && sh.Revision > 0 && sh.Revision <= h.Revision,
            "Unknown or stale shelter hazard reference.");
        Require(sh.Status is "seeking" or "sheltered" or "blocked", "Invalid shelter status.");
        Require(sh.MapRevision >= 0 && sh.MapRevision <= CurrentMapRevision, "Invalid shelter map revision.");
        if (sh.Status == "blocked")
        {
            Require(sh.TargetSiteId == null, "Blocked shelter cannot specify a target site.");
        }
        else if (sh.Status == "sheltered")
        {
            Require(sh.TargetSiteId == m.Place, "Sheltered target must match actor location.");
        }
        else
        {
            Require(sh.TargetSiteId != null && sites.ContainsKey(sh.TargetSiteId),
                "Seeking shelter requires a known valid target site.");
        }
        Require(sh.Worth == null || sh.Status == "seeking" && sh.Worth is > 0 and <= 20_000, "Invalid worth of going on to shelter.");
        if (sh.CheckedSites != null)
        {
            Require(sh.CheckedSites.Length <= MaxCheckedShelterSites, "Too many checked shelter sites.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string cs in sh.CheckedSites)
            {
                ModuleCatalog.CheckId(cs, "siteId");
                Require(sites.ContainsKey(cs) && seen.Add(cs), "Invalid checked shelter site.");
            }
        }
        if (sh.Roads != null) CheckRoads(sh.Roads, r => r.Sheltered == true || sh.CheckedSites?.Contains(r.SiteId, StringComparer.Ordinal) == true, "Invalid roads on the way to shelter.");
    }

    private void CheckRoads(ShelterRoads[] roads, Func<ShelterRoads, bool> belongs, string message)
    {
        string? before = null;
        foreach (var r in roads)
        {
            Require(r is { SiteId: not null, Exits: not null, Sheltered: not false } && belongs(r) &&
                (before == null || string.CompareOrdinal(before, r.SiteId) < 0) && r.Exits.Length <= MaxNeighborsPerSite &&
                r.Exits.All(x => x != null && Map.HasExit(r.SiteId, x)) && r.Exits.Distinct(StringComparer.Ordinal).Count() == r.Exits.Length &&
                (r.Costs ?? []).All(c => c != null && r.Exits.Contains(c.To) && c.Ticks is > 1 and <= 10_000) &&
                (r.Costs ?? []).Select(c => c.To).Distinct(StringComparer.Ordinal).Count() == (r.Costs?.Length ?? 0), message);
            before = r.SiteId;
        }
        Require(roads.Length > 0, message);
    }
}
