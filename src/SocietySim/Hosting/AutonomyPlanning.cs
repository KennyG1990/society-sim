namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    internal Func<string,long,bool>? ProductionShift { get; set; }
    internal Func<string,long,bool>? SkillsShift { get; set; }
    internal Func<string,bool>? NetworkTransit { get; set; }
    // Danger is what the worst place on the way is worth avoiding, the destination included. It's 0 when nothing is known to be wrong.
    private sealed record Route(string Place, string First, int Distance, long Preference=0, long Danger=0)
    {
        /// <summary>It leads through the storm, as far as they know where there's a roof.</summary>
        internal bool Open { get; init; }
        /// <summary>Worst site-scoped hazard score along this route (excluding global storms).</summary>
        internal long SiteDanger { get; init; }
    }
    private sealed record Option(Route Route, SeenTarget Target, ActionRule Rule, string? FamilyOverride = null)
    {
        // A right can be over by the time they get there another way.
        internal Func<Route, bool>? InTime { get; init; }
    }
    // Everything else is compared with its value. If they go on to something small because they're nearly there, that's the value of the best thing they could do instead, and then it has one of its own.
    // Whatever counts the way as well has to take both from the same thing, so the best one is kept with it.
    private sealed record Plan(Option First, long Value, string? FollowUp = null)
    {
        internal long? Own { get; init; }
        internal Plan? Best { get; init; }
    }

    private string TripToken(Mind mind, PendingStep trip) =>
        Hash(new { world, mind.Profile.ActorId, mind.Turns, mind.Place, trip = trip with { Token = "" } });

    // Observation is the only read of actual stock during search. Remote sightings are snapshots.
    private Mind Look(Mind mind)
    {
        var site = sites[mind.Place];
        var exits = Map.Exits(site.SiteId).Where(n => OpenFor(mind.Profile.ActorId, site.SiteId, n)).ToArray();
        var seen = Map.Targets(site.SiteId).Where(id=>targets.ContainsKey(id) && !detached.Contains(id)).Select(id =>
        {
            var supply = targets[id];
            return new SeenTarget(id, supply.Last.ResourceId, EffectiveTargetUnits(id, supply, tick) - supply.Reserved);
        }).ToArray();
        var old = mind.Sightings.FirstOrDefault(s => s.SiteId == mind.Place && tick - s.Tick < World.Retention);
        var current = new Sighting(mind.Place, tick, exits, seen)
        {
            Sheltered = site.Sheltered == true ? true : null,
            Tags = site.Tags?.ToArray(),
            Attributes = site.Attributes,
            Relations = site.Relations,
            // Only groups ask for it, and only borders hide something.
            Hidden = ladders.Count == 0 || RegionSites?.Invoke() is not { Count: > 0 } bound ? null
                : [.. Map.ExitsAmong(site.SiteId, bound).Where(to => HiddenFrom(mind.Profile.ActorId, site.SiteId, to)).Order(StringComparer.Ordinal)]
        };
        var retained = mind.Sightings.Where(s => s.SiteId != mind.Place && tick - s.Tick < World.Retention);
        if (CurrentMapRevision > 0 || passages.Count > 0 || RegionTransitBlocked != null)
            current=ObserveMap(mind.Profile.ActorId,current,site,old,retained);
        (mind, current) = Compare(mind, old, current);
        var updated = CheckDirections(KeepRoads(mind) with { Sightings = [.. retained, current] },current);
        if (discretionaryActors.Count > 0) updated = UpdateSeenPeers(updated);
        return updated;
    }

    // A remembered exit is enough to explore. Stock and further exits stay hidden until a visit.
    private List<Route> Routes(string origin, Dictionary<string, Sighting> known,string actor,bool careful=true)
    {
        var book=Journey(actor);
        careful&=hazards.Count>0 && AnyActiveHazards();
        if (book!=null || careful || known.Values.Any(s=>s.Costs!=null || s.Removed!=null)) return WeightedRoutes(origin,known,book,actor,careful);
        var visited = new HashSet<string>(StringComparer.Ordinal) { origin };
        var paths = new List<Route> { new(origin, origin, 0) };
        for (int i = 0; i < paths.Count; i++)
        {
            var here = paths[i];
            if (!known.TryGetValue(here.Place, out var map)) continue;
            foreach (string next in map.Exits)
                if (RegionTransitBlocked?.Invoke(actor, here.Place, next) != true && visited.Add(next))
                    paths.Add(new(next, i == 0 ? next : here.First, here.Distance + 1));
        }
        return paths;
    }

    private IEnumerable<Option> Options(Mind mind, ActorIdentity identity, Dictionary<string, Sighting> known, List<Route> routes, bool includeGoals=false, bool includeRights=false, HashSet<string>? lacks=null)
    {
        var actor = actors[identity.ActorId];
        lacks = InTheWay(mind, actor, lacks);
        bool danger = hazards.Count > 0 && AnyActiveHazards();
        bool careful = includeRights && !includeGoals && danger;
        long here = !includeGoals && danger ? CurrentHereHazardScore(mind, known, true) : 0;
        foreach (var liked in routes)
        {
            var route = liked;
            if (!known.TryGetValue(route.Place, out var sight)) continue;
            if (route.Distance > 0 && society?.Avoid(identity.ActorId, route.Place, tick) == true) continue;
            if (RegionOperationBlocked?.Invoke(identity.ActorId, route.Place) == true) continue;
            foreach (var target in sight.Targets)
            {
                if (route.Place != mind.Place &&
                    SensorSightingDisproven?.Invoke(identity.ActorId, target.TargetId, route.Place, sight.Tick, tick) == true)
                    continue;
                if (!byResource.TryGetValue(target.ResourceId, out var rules)) continue;
                foreach (var original in rules)
                {
                    var rule=original;
                    if (rule.Discretionary==true) continue;
                    LinkedRight? liveRight = null;
                    route = liked;
                    if (!includeGoals && rule.AgreementOnly==true)
                    {
                        if (!includeRights || Ways(liked, routes[0].Place, known, identity.ActorId, careful)
                            .FirstOrDefault(way => InTimeForRight(identity, rule, target, way, out liveRight)) is not { } inTime) continue;
                        route = inTime;
                    }
                    if (mind.Progress is { State:"paused" or "ready" } p && p.ActionId==rule.ActionId && p.TargetId==target.TargetId)
                    {
                        if (p.State!="ready" || p.Version!=rule.Version) continue;
                        rule=Remaining(rule,p.Completed);
                    }
                    if (target.Available < rule.Units || (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag))) continue;
                    if (actor.Avoid is { } avoid && avoid.Until > tick && avoid.TargetId == target.TargetId &&
                        avoid.ActionId == rule.ActionId && avoid.Version == rule.Version) continue;
                    if (IsSuppressed(mind, rule.ActionId, rule.Version, target.TargetId)) continue;
                    if (!rule.Effects.All(e => actor.Levels.Any(l => l.NeedId == e.NeedId))) continue;
                    rule = AsTheySeeIt(mind, actor, rule, lacks, route.Distance);
                    if (!includeGoals && liveRight==null && mind.Goals != null)
                    {
                        int effDist = danger && HelpsAtZero(actor, rule.Effects)
                            ? FirstAllowedDistance(mind, actor, identity, known, route, target, rule, danger, here)
                            : route.Distance;
                        if (KeptForPromise(mind, actor, rule, target, effDist, identity, known, routes, here) ||
                            PromiseHelpsSooner(mind, actor, rule, effDist, identity, known, routes, here)) continue;
                    }
                    yield return new(route, target, rule, liveRight?.Family) { InTime = liveRight == null ? null : way => InTimeForRight(identity, rule, target, way, out _) };
                }
            }
        }
    }

    private int FirstAllowedDistance(Mind mind, Participant actor, ActorIdentity identity, Dictionary<string, Sighting> known,
        Route route, SeenTarget target, ActionRule rule, bool danger, long hereHazardScore)
    {
        Option? probe = null;
        using var stormProbe = new PureHazardProbe(this);
        foreach (var way in Ways(route, mind.Place, known, identity.ActorId, true))
        {
            long arrival = tick + way.Distance;
            if (arrival + rule.Duration > MaxTick) continue;
            probe ??= new(route, target, rule);
            long gain = Expected(mind, probe, Score(actor, rule, arrival, way.Distance));
            if (gain <= 0 || danger && !HazardAllows(way, gain, hereHazardScore)) continue;
            return way.Distance;
        }
        return route.Distance;
    }

    // Whether they have a right to the action when they get there this way.
    private bool InTimeForRight(ActorIdentity identity, ActionRule rule, SeenTarget target, Route way, out LinkedRight? right) =>
        FindLiveLinkedRight(identity.ActorId, rule.ActionId, rule.Version, target.TargetId, tick + way.Distance, tick + way.Distance + rule.Duration,
            way.Place, out _, out right, identity);

    // Both actions have to be possible with the levels at that time. Their worth is what they give back of what is
    // missing now, as for a single action.
    // No projected state, reward or observation enters the live world.
    private long Project(Participant actor, Option first, Option second, int distance)
    {
        if (first.Target.TargetId == second.Target.TargetId &&
            first.Target.Available < first.Rule.Units + second.Rule.Units) return 0;
        long middle = tick + first.Route.Distance + first.Rule.Duration;
        long end = middle + distance + second.Rule.Duration;
        if (end > MaxTick) return 0;
        long value = -first.Rule.Cost - second.Rule.Cost - first.Route.Distance - distance;
        foreach (var level in actor.Levels)
        {
            var a = first.Rule.Effects.FirstOrDefault(e => e.NeedId == level.NeedId);
            var b = second.Rule.Effects.FirstOrDefault(e => e.NeedId == level.NeedId);
            if (a == null && b == null) continue;
            var rule = needs[level.NeedId];
            int stage = Math.Min(rule.Capacity, Level(level, middle) + (a?.Delta ?? 0));
            if (stage < 0) return 0;
            long final = Math.Max(0, stage - (end - middle) * rule.Decay) + (b?.Delta ?? 0);
            if (final < 0) return 0;
            long before = rule.Capacity - Level(level, tick);
            long after = Math.Max(0, Math.Max(0, before - (a?.Delta ?? 0)) - (b?.Delta ?? 0));
            value += rule.Weight * (before * before - after * after);
        }
        return value;
    }

    private static long Expected(Mind mind, Option option, long utility)
    {
        if (utility <= 0) return 0;
        var record = mind.Experience.FirstOrDefault(e => e.TargetId == option.Target.TargetId &&
            e.ActionId == option.Rule.ActionId && e.Version == option.Rule.Version);
        return record == null ? utility : utility * 2 * (record.Wins + 1) / (record.Wins + record.Losses + 2);
    }

    // They have tried it a few times, it hasn't worked once, and by now they'd give it less than even odds. That fades like what they've seen
    // of places. Otherwise whoever forgets places faster than they can look at all of them would walk around for good, past something that
    // works by now.
    private bool NeverWorked(Mind mind, ActionRule rule, SeenTarget target) => mind.Experience.Any(e => e.TargetId == target.TargetId &&
        e.ActionId == rule.ActionId && e.Version == rule.Version && e.Losses > 2 && e.FailedAt is long at && tick - at < World.Retention);

    private Plan? Search(Mind mind, Participant actor, IEnumerable<Option> options, Dictionary<string, Sighting> known,
        bool hazardActive = false, long hereHazardScore = 0, bool observeStorm = false) =>
        Search(mind, actor, options, known, null, hazardActive, hereHazardScore, observeStorm).Best;

    // The best plan, and the best one they may start now. If those differ, the best one waits for a later commitment.
    private (Plan? Best, Plan? Now) Search(Mind mind, Participant actor, IEnumerable<Option> options, Dictionary<string, Sighting> known,
        Func<List<Appointment>>? later, bool hazardActive, long hereHazardScore, bool observeStorm = false,
        List<(Route Way, long Gain, Route? SetsOff, long Time, Option First)>? deferredStorm = null)
    {
        Plan? best = null;
        string? trip = mind.LastResult is { Kind: "arrived", Step: { Purpose: "seek", NextAction: not null, TargetId: { } aim } } ? aim : null;
        var homeDists = HomeDistances(mind.Profile.ActorId, known);
        // While they're in danger themselves, they take the best, and nothing else counts.
        bool picky = Judges && hereHazardScore == 0;
        var stormBlocked = (observeStorm || deferredStorm != null) && hazardActive
            ? new List<(Route Way, long Gain, Route? SetsOff, string Place, long Arrival, int Duration, NeedEffect[] Effects, Option First)>()
            : null;
        var found = later == null && trip == null && !picky ? null
            : new List<(Start First, IEnumerable<Start> All, List<(Route Way, long Gain, Route? SetsOff, string Place, long Arrival, int Duration, NeedEffect[] Effects, Option First)>? Blocked)>();
        int walk = 0;
        // Of plans worth the same, the one with less to walk wins. A dislike can press several of them down to the lowest value.
        void Consider(IEnumerable<Start> ways, List<(Route Way, long Gain, Route? SetsOff, string Place, long Arrival, int Duration, NeedEffect[] Effects, Option First)>? optBlocked = null)
        {
            if (ways.FirstOrDefault() is not { } first)
            {
                if (optBlocked is { Count: > 0 }) stormBlocked!.AddRange(optBlocked);
                return;
            }
            found?.Add((first, ways, optBlocked));
            if (first.Gain < best?.Value || first.Gain == best?.Value && first.Walk >= walk) return;
            (best, walk) = (first.Plan, first.Walk);
        }
        // Every way to do it that's of use to them and worth its danger. The one they like best comes first.
        IEnumerable<Start> Alone(Option option, bool checkDanger = true, List<(Route Way, long Gain, Route? SetsOff, string Place, long Arrival, int Duration, NeedEffect[] Effects, Option First)>? optBlocked = null)
        {
            optBlocked?.Clear();
            IEnumerable<Route> ways = Ways(option.Route, mind.Place, known, mind.Profile.ActorId, hazardActive);
            if (!checkDanger) ways = [.. ways];
            // Leaving danger aside, only the safest ways count. If one leads through a fire and the other doesn't, they wouldn't take the first one anyway.
            long safest = checkDanger ? 0 : ways.Min(w => w.Danger);
            foreach (var way in ways)
            {
                long arrival = tick + way.Distance;
                if (arrival + option.Rule.Duration > MaxTick) continue;
                long gain = Expected(mind, option, Score(actor, option.Rule, arrival, way.Distance, option.FamilyOverride));
                if (gain > 0 && homeDists != null)
                    gain += HomeAttachmentScoreDelta(mind.Profile.ActorId, mind.Place, way.Place, homeDists);
                if (gain <= 0 || !Keeps(option, way)) continue;
                if (hazardActive)
                {
                    if (checkDanger ? !HazardAllows(way, gain, hereHazardScore) : way.Danger > safest)
                    {
                        if (checkDanger)
                            optBlocked?.Add((way, gain, null, option.Route.Place, arrival, option.Rule.Duration, option.Rule.Effects, option));
                        continue;
                    }
                }
                yield return new(By(option, way), null, arrival, gain, way.Distance);
            }
        }
        static Option By(Option option, Route way) => ReferenceEquals(way, option.Route) ? option : option with { Route = way };
        static bool Keeps(Option option, Route way) => ReferenceEquals(way, option.Route) || option.InTime?.Invoke(way) != false;
        // Direct scoring visits every known candidate. Bound only the more expensive pair expansion.
        var beam = new List<Option>(32);
        foreach (var option in options)
        {
            if (!hazardActive && tick + option.Route.Distance + option.Rule.Duration > MaxTick) continue;
            if (beam.Count < 32) beam.Add(option);
            var optBlocked = stormBlocked != null ? new List<(Route Way, long Gain, Route? SetsOff, string Place, long Arrival, int Duration, NeedEffect[] Effects, Option First)>() : null;
            Consider(Alone(option, optBlocked: optBlocked), optBlocked);
        }
        // Consider enabling actions even when the first step alone has negative utility.
        // Whether something is worth it to them with what they have: right now, and if it weren't for the danger.
        var alone = new Dictionary<Option, (bool Now, bool Calm)>(ReferenceEqualityComparer.Instance);
        (bool Now, bool Calm) Works(Option option)
        {
            if (!alone.TryGetValue(option, out var works)) alone.Add(option, works = (Alone(option).Any(), Alone(option, checkDanger: false).Any()));
            return works;
        }
        foreach (var first in beam)
        {
            Dictionary<string, Route>? onward = null;
            foreach (var second in beam)
            {
                if (!second.Rule.Effects.Any(b => b.Delta < 0 &&
                    first.Rule.Effects.Any(a => a.Delta > 0 && a.NeedId == b.NeedId))) continue;
                // If the second one is worth it to them right away with what they have, they don't need the first (#612). Nor if only the danger on the safest way speaks against it, or they'd prepare again and again (#644).
                // But if the first is good for something by itself as well, both together can be worth the danger.
                if (Works(second) is var works && (works.Now || works.Calm && !Works(first).Calm)) continue;
                onward ??= Routes(first.Route.Place, known,mind.Profile.ActorId).ToDictionary(p => p.Place);
                if (onward.TryGetValue(second.Route.Place, out var next))
                {
                    var pairBlocked = stormBlocked != null ? new List<(Route Way, long Gain, Route? SetsOff, string Place, long Arrival, int Duration, NeedEffect[] Effects, Option First)>() : null;
                    Consider(Both(first, second, next, pairBlocked), pairBlocked);
                }
            }
        }
        IEnumerable<Start> Both(Option one, Option second, Route liked, List<(Route Way, long Gain, Route? SetsOff, string Place, long Arrival, int Duration, NeedEffect[] Effects, Option First)>? optBlocked = null)
        {
            optBlocked?.Clear();
            foreach (var way in Ways(one.Route, mind.Place, known, mind.Profile.ActorId, hazardActive))
            foreach (var next in Ways(liked, one.Route.Place, known, mind.Profile.ActorId, hazardActive))
            {
                if (!Keeps(one, way)) continue;
                var first = By(one, way);
                int distance = next.Distance;
                long due = tick + way.Distance + first.Rule.Duration + distance + second.Rule.Duration;
                long joint = Project(actor, first, second, distance);
                if (joint > 0)
                {
                    foreach (var step in new[] { first, second })
                        if (FondnessBps(mind.Profile.ActorId, step.Rule, step.FamilyOverride, tick) is var fondness and not 10_000)
                            joint = Math.Max(1L, (long)((System.Numerics.BigInteger)joint * fondness / 10_000));
                }
                long gain = Expected(mind, first, Expected(mind, second, joint));
                if (gain > 0 && homeDists != null)
                    gain += HomeAttachmentScoreDelta(mind.Profile.ActorId, mind.Place, second.Route.Place, homeDists);
                if (gain <= 0) continue;
                if (hazardActive)
                {
                    if (!HazardAllows(way, gain, hereHazardScore))
                    {
                        optBlocked?.Add((way, gain, null, second.Route.Place, due - second.Rule.Duration, second.Rule.Duration, [.. first.Rule.Effects, .. second.Rule.Effects], first));
                        continue;
                    }
                    var secondLeg = distance == 0 || UnderARoof(first.Route.Place, known) ? next : next with { Distance = way.Distance + first.Rule.Duration + distance };
                    if (!HazardAllows(secondLeg, gain, hereHazardScore, way))
                    {
                        optBlocked?.Add((secondLeg, gain, way, second.Route.Place, due - second.Rule.Duration, second.Rule.Duration, [.. first.Rule.Effects, .. second.Rule.Effects], first));
                        continue;
                    }
                }
                yield return new(first, second, due - second.Rule.Duration, gain, way.Distance + distance, next.Danger);
            }
        }
        // Whoever is already on the way only turns around for something that brings more for the time it still takes. Otherwise they'd turn back right in front of a small meal for a drink that's far away, each time (#617).
        // That goes for everything they could do there, also if it's only the first of two steps.
        var going = found?.Where(f => f.First.First.Target.TargetId == trip).Select(f => f.First).ToArray() ?? [];
        // Of what's about as good, they stay with what they're on the way to, and otherwise take what they like. From here on, that's the best for them.
        Start? liked = null;
        if (picky && best != null)
        {
            var ideas = found!.OrderByDescending(f => f.First.Gain).ThenBy(f => f.First.Walk).Select(f => f.First.Idea(tick)).ToList();
            liked = Favourite(actor.ActorId, ideas, Leeway(actor, ideas[0].What.Effects, tick), s => going.Contains(s, ReferenceEqualityComparer.Instance));
            best = liked.Plan;
        }
        // But only for what brings at least as much for its time as the best thing overall. A quick bite is no reason to begin a slow meal there.
        var most = going.Length == 0 ? null : liked ?? found!.Select(f => f.First).OrderByDescending(s => s.Gain).ThenBy(s => s.Walk).First();
        long Lasts(Start s) => s.Lasts(tick);
        bool WorthIt(Start s) => going.Contains(s, ReferenceEqualityComparer.Instance) ? (Int128)s.Gain * Lasts(most!) >= (Int128)most!.Gain * Lasts(s)
            : going.All(g => (Int128)s.Gain * Lasts(g) > (Int128)g.Gain * Lasts(s));
        static Plan Instead(Plan plan, Plan best) => plan.Value == best.Value ? plan : plan with { Value = best.Value, Own = plan.Value, Best = best };
        void FlushStorm(Plan? result, List<Appointment>? ahead)
        {
            if (stormBlocked == null) return;
            long floor = result?.Value ?? 0;
            foreach (var blk in stormBlocked)
                if ((deferredStorm != null || blk.Gain > floor) &&
                    (going.Length == 0 || going.All(g => (Int128)blk.Gain * Lasts(g) > (Int128)g.Gain * (blk.Arrival - tick + blk.Duration))) &&
                    (ahead == null || MayStart(ahead, blk.Gain, blk.Place, blk.Arrival, blk.Duration, blk.Effects, known, actor)))
                {
                    if (deferredStorm != null)
                        deferredStorm.Add((blk.Way, blk.Gain, blk.SetsOff, blk.Arrival - tick + blk.Duration, blk.First));
                    else
                        NoteStormBlock(blk.Way, blk.Gain, blk.SetsOff);
                }
        }
        if (best == null || later == null && going.Length == 0)
        {
            FlushStorm(best, stormBlocked is { Count: > 0 } ? later?.Invoke() : null);
            return (best, best);
        }
        var ahead = later?.Invoke() ?? [];
        if (going.Length == 0 && ahead.All(a => a.Value <= best.Value))
        {
            FlushStorm(best, ahead);
            return (best, best);
        }
        // The most valuable first, and the one with less to walk of those worth the same. So the first one that may start is the best.
        var order = found!.OrderByDescending(f => ReferenceEquals(f.First, liked)).ThenByDescending(f => f.First.Gain).ThenBy(f => f.First.Walk).ToArray();
        var chosen = order.First(f => WorthIt(f.First));
        if (ahead.All(a => a.Value <= chosen.First.Gain)) { var now = Instead(chosen.First.Plan, best); FlushStorm(now, ahead); return (now, now); }
        // The way they like best can take too long for that.
        Start? Now((Start First, IEnumerable<Start> All, List<(Route Way, long Gain, Route? SetsOff, string Place, long Arrival, int Duration, NeedEffect[] Effects, Option First)>? Blocked) f) =>
            f.All.FirstOrDefault(s => MayStart(ahead, s.Gain, (s.Second ?? s.First).Route.Place, s.Arrival, (s.Second ?? s.First).Rule.Duration,
                s.Second == null ? s.First.Rule.Effects : [.. s.First.Rule.Effects, .. s.Second.Rule.Effects], known, actor));
        foreach (var top in order)
        {
            if (Now(top) is not { } start)
            {
                if (top.Blocked is { Count: > 0 }) stormBlocked!.AddRange(top.Blocked);
                continue;
            }
            var small = going.Length == 0 ? start : order.Where(f => WorthIt(f.First)).Select(Now).FirstOrDefault(s => s != null) ?? start;
            var now = Instead(small.Plan, start.Plan);
            FlushStorm(now, ahead);
            return top.First.Gain == best.Value ? (now, now) : (best, now);
        }
        FlushStorm(null, ahead);
        return (best, null);
    }

    // One action, or two in a row, by certain ways: when the last one begins, what it's worth, how far they walk, and the danger between the two.
    private sealed record Start(Option First, Option? Second, long Arrival, long Gain, int Walk, long Between = 0)
    {
        internal Plan Plan => new(First, Gain, Second?.Rule.ActionId);
        internal long Lasts(long now) => Arrival - now + (Second ?? First).Rule.Duration;
        internal IEnumerable<NeedEffect> Effects => Second == null ? First.Rule.Effects : First.Rule.Effects.Concat(Second.Rule.Effects);
        internal Idea<Start> Idea(long now) => new(this, Gain, Walk, Lasts(now) - Walk, (Second ?? First).Rule.ActionId, (Second ?? First).Target.TargetId, Math.Max(First.Route.Danger, Between));
    }

    private Dictionary<string, Sighting> BuildPlanningKnown(Mind mind)
    {
        var known = mind.Sightings.ToDictionary(s => s.SiteId, s => AsTheyExpect(mind, s), StringComparer.Ordinal);
        if (mind.LastResult is { Kind: "blocked", Step: { } blocked } last && last.Tick == tick &&
            known.TryGetValue(mind.Place, out var here))
        {
            known[mind.Place] = here with { Exits = here.Exits.Where(x => x != blocked.Destination).ToArray() };
        }
        return known;
    }

    private bool HasDefinedReliefForNeed(string needId, Mind mind, Participant actor, ActorIdentity identity)
    {
        // They can't know that nothing helps.
        if (mind.Profile.Learns == true) return true;
        foreach (var rule in actions.Values)
        {
            if (rule.Discretionary == true) continue;
            if (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag)) continue;
            if (rule.AgreementOnly == true && !HasRightTo(actor.ActorId, rule)) continue;
            bool hasPos = false;
            bool tracksAll = true;
            foreach (var e in rule.Effects)
            {
                if (!actor.Levels.Any(l => l.NeedId == e.NeedId))
                {
                    tracksAll = false;
                    break;
                }
                if (e.NeedId == needId && e.Delta > 0)
                    hasPos = true;
            }
            if (tracksAll && hasPos) return true;
        }
        return HasDefinedSustainedReliefForNeed(needId, actor, identity);
    }

    // The nearest place they could look at. For a need that they've already looked for in vain, it's the one whose turn it is.
    private Route? NextExplorableRoute(Mind mind, List<Route> routes, Dictionary<string, Sighting> known, bool hazardActive, Func<Route, bool>? also = null, string? need = null)
    {
        string id = mind.Profile.ActorId;
        // In a storm they look for a roof first. Any other danger is weighed like that on a way they know (#618).
        if (hazardActive && AnyGlobalHazardActive()) return null;
        Route? Open(Route r) => also == null ? r : Ways(r, routes[0].Place, known, id, hazardActive).FirstOrDefault(also);
        long? since = need == null ? null : mind.Lookout?.Needs.FirstOrDefault(s => s.NeedId == need)?.Since;
        var places = since == null ? null : SeenPlaces(mind.Lookout!);
        // Where they've found a bite helps with one need. If they also look for something else, a few more of the others have their turn before that, the more often they've been back: 1, 2 to 3, 4 to 7 … times.
        // Otherwise they'd never get further than that if they soon forget what they've seen (#608).
        bool othersTurn = mind.Lookout is { } looks && (looks.Again == true || looks.Breaks is int breaks && looks.Needs.Length > 1 && (looks.Vain ?? 0) <= System.Numerics.BitOperations.Log2((uint)breaks) + 1);
        var attachment = HomeAttachmentOf(id);
        bool limitExplore = attachment is { Strength: >= 75 } && !Array.Exists(actors[id].Levels, l => Level(l, tick) == 0);
        var homeDists = limitExplore ? HomeDistances(id, known) : null;
        bool OutsideComfort(string place) => homeDists != null && (!homeDists.TryGetValue(place, out int d) || d > attachment!.ComfortRadius);
        Turn Next(Route r) => TurnOf(r, since ?? tick, places, othersTurn, society?.Avoid(id, r.Place, tick) == true) is var turn && known.ContainsKey(r.Place) ? turn with { Way = Again * turn.Way } : turn;
        Route? best = null;
        Turn? first = null;
        foreach (var r in routes)
        {
            if (OutsideComfort(r.Place) || !WorthALook(mind, routes, known, r, need)) continue;
            var turn = Next(r);
            if (first is { } other && !turn.Before(other) || Open(r) is not { } way) continue;
            best = way;
            first = turn;
            // The ways get longer from here on.
            if (!turn.Later && !known.ContainsKey(r.Place)) break;
        }
        // Of the places they've never seen that are about as near, everybody begins with another one, but never with a dangerous one. With nothing left, or in danger, they take the nearest.
        if (Judges && first is { Later: false } near && need != null && !Array.Exists(actors[id].Levels, l => Level(l, tick) == 0) &&
            (!hazardActive || PerceivedHazardSeverity(mind.Place, known, out _) == 0))
        {
            // They go on to where they've set off for. What's about as near is something else at every step, so they could turn around each time and never get anywhere.
            // But not if it's become much farther than they thought, because a road is closed or it burns there.
            if (mind.Lookout?.Toward is { } aim && routes.Find(r => r.Place == aim) is { } on && !OutsideComfort(aim) && WorthALook(mind, routes, known, on, need) &&
                !Next(on).Later && Open(on) is { Danger: 0 } further && AboutAsFar(further.Distance, mind.Lookout.Way ?? further.Distance)) return further;
            int most = -1;
            foreach (var r in routes)
            {
                int draws = Own("looks", id, r.Place, 1_000);
                if (draws <= most || OutsideComfort(r.Place) || !WorthALook(mind, routes, known, r, need)) continue;
                var turn = Next(r);
                if (!turn.Later && AboutAsFar(turn.Way, near.Way) && Open(r) is { Danger: 0 } way) (most, best) = (draws, way);
            }
        }
        return best;
    }

    // Where someone looks around for the sake of a need. They only go where they can still be on time for every later
    // commitment that is worth more than the need, less the way (#425).
    private Route? ExploreInTime(Mind mind, Dictionary<string, Sighting> known, List<Route> routes, List<Appointment> later, long worth, bool hazardActive, long hereHazardScore, string? need, Func<Route, bool>? also = null) =>
        NextExplorableRoute(mind, routes, known, hazardActive, r => (also == null || also(r)) && HazardAllows(r, worth - r.Distance, hereHazardScore) &&
            later.All(a => a.Value <= worth - r.Distance || LeavesTimeFor(a, r, known, worth - r.Distance)), need);

    // Nothing they know of would help, or not enough to be worth the way. So any commitment is worth more, and no danger is worth it.
    private Route? LookAnywhere(Mind mind, Dictionary<string, Sighting> known, List<Route> routes, Func<List<Appointment>> later, bool nothingLeft, bool hazardActive, string? need = null) =>
        nothingLeft ? NextExplorableRoute(mind, routes, known, hazardActive, r => r.Danger == 0, need)
            : ExploreInTime(mind, known, routes, later(), 0, hazardActive, 0, need);

    // Everything they start leaves time for every later commitment that is worth more (#427). With two steps, that's the end
    // of the second. What helps a need at 0 doesn't wait, for the same reason as exploring.
    private bool MayStart(List<Appointment>? later, long value, string place, long arrival, int duration, NeedEffect[] effects, Dictionary<string, Sighting> known, Participant actor) =>
        later == null || later.All(a => a.Remembered || a.Value <= value || LeavesTimeFor(a, place, arrival, known, value, duration)) || HelpsAtZero(actor, effects);

    // Something right here for a need with nothing left, and they're about to go for something else. After one bite they only take another one if nothing else runs out over it, or they'd never get away from two that are too small or undo each other.
    private bool IsBite(Mind mind, Participant actor, Option option, IEnumerable<NeedEffect> goingFor) => option.Route.Distance == 0 && !NeverWorked(mind, option.Rule, option.Target) &&
        option.Rule.Effects.Any(e => HelpsAtZero(actor, [e]) && !goingFor.Any(g => g.NeedId == e.NeedId && g.Delta > 0)) &&
        !(mind.LastResult is { Kind: "completed" } last && last.Tick == tick && Array.Exists(actor.Levels, l => Level(l, tick) > 0 && Level(l, tick + option.Rule.Duration) + option.Rule.Effects.Where(e => e.NeedId == l.NeedId).Sum(e => e.Delta) <= 0));

    // What they've set off for, if they've just come here for it or on the way to it.
    private static string? CameFor(Mind mind) => mind.LastResult is { Kind: "arrived", Step: { Purpose: "seek", NextAction: { } next } } ? next : null;

    private bool HelpsAtZero(Participant actor, NeedEffect[] effects) =>
        effects.Any(e => e.Delta > 0 && actor.Levels.Any(l => l.NeedId == e.NeedId && Level(l, tick) == 0));

    private (Plan? Best, Plan? Now) PlanForNeeds(Mind mind, Participant actor, ActorIdentity identity, Dictionary<string, Sighting> known,
        List<Route> routes, Func<List<Appointment>> later, bool hazardActive, long hereHazardScore, bool observeStorm = false,
        List<(Route Way, long Gain, Route? SetsOff, long Time, Option First)>? deferredStorm = null) =>
        Search(mind, actor, Options(mind, identity, known, routes, includeRights: agreements.Count > 0), known, mind.Goals == null ? null : later, hazardActive, hereHazardScore, observeStorm, deferredStorm);

    // What the best thing for a need is worth while it waits for a later commitment, otherwise 0. An order or a return worth
    // less waits as well, so it's no reason to get up either.
    private long WaitingNeed(Mind mind, Participant actor, ActorIdentity identity, Dictionary<string, Sighting> known,
        List<Route> routes, bool hazardActive, long hereHazardScore)
    {
        if (mind.Goals == null || !(actor.Levels.Any(l => Level(l, tick) * 100 < needs[l.NeedId].Capacity * Bothers(mind.Profile, l.NeedId))
            || HasActiveNeedWatchBelow(mind, actor, tick))) return 0;
        var (best, now) = PlanForNeeds(mind, actor, identity, known, routes,
            () => Ahead(mind, actor, identity, known, routes, hazardActive, hereHazardScore), hazardActive, hereHazardScore);
        return ReferenceEquals(best, now) ? 0 : best!.Value;
    }

    // Whether there is an unseen place they'd go to now, for a need or for an open commitment they know no place for.
    // A later commitment worth more can rule out all of them. Then it's no reason to get up, or to stay up. Someone with an
    // order in hand works on that instead, and waits if they can't, unless they've handed it in, it's dangerous where they are, or a need is at 0.
    private bool WouldExplore(Mind mind, Participant actor, ActorIdentity identity, Dictionary<string, Sighting> known,
        List<Route> routes, Func<List<Appointment>> later, bool hazardActive, long hereHazardScore)
    {
        string id = mind.Profile.ActorId;
        bool assigned = carrying.TryGetValue(id, out var key);
        if (NextExplorableRoute(mind, routes, known, hazardActive) == null) return false;
        if (hereHazardScore == 0 && assigned && batches[key!] is { Deposit: null } order)
        {
            long value = OrderValue(mind, identity, order);
            return FindWork(mind, order, identity, known, routes, out _, dares: hazardActive ? way => HazardAllows(way, value, 0) : null) != null ||
                FindUncoveredNeedExploration(mind, actor, identity, known, routes, null, later, hazardActive, 0, 0, out _, out _, out _, out bool atZero) && atZero;
        }
        return FindUncoveredNeedExploration(mind, actor, identity, known, routes, null, later, hazardActive, hereHazardScore, 0,
                out _, out _, out _, out bool nothingLeft) ||
            // In danger they look for shelter before they look around for no particular reason.
            hereHazardScore == 0 && PromisedSoon(mind, actor, identity, known, routes, hereHazardScore).Count == 0 && LookAnywhere(mind, known, routes, later, nothingLeft, hazardActive) != null ||
            !assigned && FindPlaceSearch(mind, actor, identity, known, routes, 0, later, hazardActive, hereHazardScore) != null;
    }

    // The needs at 0 that something helps which they know of, and have promised for a moment that comes soon. They don't look around for these before that.
    private HashSet<string> PromisedSoon(Mind mind, Participant actor, ActorIdentity identity, Dictionary<string, Sighting> known, List<Route> routes, long hereHazardScore)
    {
        if (mind.Goals == null || !actor.Levels.Any(l => Level(l, tick) == 0)) return [];
        var seen = Survey(mind, identity, known, routes);
        if (seen.Soon is { } before && before.Here == hereHazardScore) return before.Needs;
        using var stormProbe = new PureHazardProbe(this);
        var soon = new HashSet<string>(StringComparer.Ordinal);
        bool danger = hazards.Count > 0 && AnyActiveHazards();
        bool vary = danger || Journey(identity.ActorId) != null;
        foreach (var o in seen.All)
        {
            var helped = o.Rule.Effects.Where(e => HelpsAtZero(actor, [e])).Select(e => e.NeedId).ToArray();
            if (helped.Length == 0 || NeverWorked(mind, o.Rule, o.Target)) continue;
            bool ok = false;
            foreach (var way in Ways(o.Route, mind.Place, known, identity.ActorId, vary))
            {
                long there = tick + way.Distance;
                if (there + o.Rule.Duration > MaxTick ||
                    Expected(mind, o, Score(actor, o.Rule, there, way.Distance, o.FamilyOverride)) <= 0) continue;
                if (SoonFor(mind, actor, o.Rule, o.Target.TargetId, way.Distance, identity, leaving: true)
                    .Any(g => StillToCome(g) is { } opens && Math.Max(opens, there) is var start &&
                        Fits(g, start, start + o.Rule.Duration, identity) &&
                        (!danger || HazardAllows(way, WorthThen(mind, actor, g, o, way), hereHazardScore))))
                {
                    ok = true;
                    break;
                }
            }
            if (ok) soon.UnionWith(helped);
        }
        seen.Soon = (hereHazardScore, soon);
        return soon;
    }

    private bool FindUncoveredNeedExploration(
        Mind mind,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        Plan? plan,
        Func<List<Appointment>> later,
        bool hazardActive,
        long hereHazardScore,
        int hereSeverity,
        out Route? exploreRoute,
        out long exploreScore,
        out string? exploreNeedId,
        out bool nothingLeft,
        ActionRule? told = null,
        long rival = 0,
        int? rivalWay = null,
        long? rivalOwn = null)
    {
        nothingLeft = false;
        exploreScore = 0;
        exploreNeedId = null;
        string id = mind.Profile.ActorId;
        exploreRoute = NextExplorableRoute(mind, routes, known, hazardActive);
        if (exploreRoute == null) return false;

        var coveredNeeds = new HashSet<string>(StringComparer.Ordinal);
        // What has never worked for them doesn't keep them from looking for something else (#501). It stays in the running, by what they expect of it.
        bool second = false;
        Dictionary<string, Route>? onward = null;
        foreach (var opt in Options(mind, identity, known, routes, includeRights: agreements.Count > 0))
        {
            bool failed = NeverWorked(mind, opt.Rule, opt.Target);
            second = second || !failed && opt.Rule.ActionId == plan?.FollowUp && CanFollow(actor, plan.First, opt, known, hazardActive, onward ??= Routes(plan.First.Route.Place, known, id).ToDictionary(r => r.Place, StringComparer.Ordinal));
            if (failed) continue;
            if (!Ways(opt.Route, mind.Place, known, id, hazardActive).Any(way =>
                Score(actor, opt.Rule, tick + way.Distance, way.Distance, opt.FamilyOverride) is > 0 and var s && (!hazardActive || HazardAllows(way, s, hereHazardScore)))) continue;
            foreach (var e in opt.Rule.Effects)
                if (e.Delta > 0)
                    coveredNeeds.Add(e.NeedId);
        }
        if (plan != null && !NeverWorked(mind, plan.First.Rule, plan.First.Target))
        {
            foreach (var e in plan.First.Rule.Effects)
                if (e.Delta > 0)
                    coveredNeeds.Add(e.NeedId);
            if (second && plan.FollowUp != null && actions.TryGetValue(plan.FollowUp, out var followRule))
            {
                foreach (var e in AsTheySeeIt(mind, actor, followRule).Effects)
                    if (e.Delta > 0)
                        coveredNeeds.Add(e.NeedId);
            }
        }
        if (told != null)
            foreach (var e in told.Effects)
                if (e.Delta > 0)
                    coveredNeeds.Add(e.NeedId);
        coveredNeeds.UnionWith(PromisedSoon(mind, actor, identity, known, routes, hereHazardScore));
        if (sustainedRulesByVersion.Count > 0)
            AddSustainedCoveredNeeds(mind, actor, identity, known, routes, hazardActive, hereHazardScore, coveredNeeds);

        long bestScore = 0, most = 0;
        string? bestNeed = null;
        foreach (var l in actor.Levels)
        {
            if (coveredNeeds.Contains(l.NeedId)) continue;
            var nRule = needs[l.NeedId];
            int level = Level(l, tick);
            bool belowNeed = (long)level * 100L < (long)nRule.Capacity * Bothers(mind.Profile, l.NeedId) || level < WatchBelow(mind, l.NeedId, tick);
            if (!belowNeed) continue;
            if (!HasDefinedReliefForNeed(l.NeedId, mind, actor, identity)) continue;
            nothingLeft |= level == 0;
            long missing = Math.Max(0, nRule.Capacity - level);
            long score = (long)nRule.Weight * missing * missing - exploreRoute.Distance;
            if (score + exploreRoute.Distance > most)
            {
                most = score + exploreRoute.Distance;
                exploreNeedId = l.NeedId;
            }
            if (score > 0 && (bestNeed == null || score > bestScore || (score == bestScore && string.CompareOrdinal(l.NeedId, bestNeed) < 0)))
            {
                bestScore = score;
                bestNeed = l.NeedId;
            }
        }
        if (bestNeed == null) return false;
        int nearest = exploreRoute.Distance;
        // A need at 0 doesn't wait. If commitments come up so often that the way never fits in between, it would stay at 0 for good.
        long worth = bestScore + nearest;
        // The one whose turn it is can be far away. If they'd rather do something else than go that far, there may still be a nearer one.
        long expected = Expected(mind.Lookout, worth);
        // If they could do something about another need at 0, they compare what each is worth for each tick of the way. So at home they soon eat, and far from it they look around a bit more
        // before they go all the way back. Each break makes a long way count half as much, or they'd turn back in front of it each time (#608).
        bool WorthIt(Route r)
        {
            if (worth - r.Distance <= rival) return false;
            return rivalWay is not int way || (Int128)expected * (way + 1) > (Int128)(rivalOwn ?? rival) * Math.Max(1, r.Distance >> (mind.Lookout?.Breaks ?? 0));
        }
        exploreRoute = nothingLeft
            ? NextExplorableRoute(mind, routes, known, hazardActive, r => WorthIt(r) && HazardAllows(r, worth - r.Distance, hereHazardScore), bestNeed)
            : ExploreInTime(mind, known, routes, later(), worth, hazardActive, hereHazardScore, bestNeed, WorthIt);
        if (exploreRoute == null) return false;
        exploreScore = worth - exploreRoute.Distance;
        exploreNeedId = bestNeed;
        return true;
    }

    // Whether what the first action gives them would still be enough by the time they get to the second.
    private bool CanFollow(Participant actor, Option first, Option second, Dictionary<string, Sighting> known, bool hazardActive, Dictionary<string, Route> onward) =>
        onward.TryGetValue(second.Route.Place, out var liked) &&
        Ways(liked, first.Route.Place, known, actor.ActorId, hazardActive).Any(way => Project(actor, first, second, way.Distance) > 0);

    private Mind Think(Mind previous, string? context, ActorIdentities directory, PersonalMemory? memory)
    {
        hasFreeTime = false;
        var looks = StillLooking(previous, actors[previous.Profile.ActorId]);
        // Before they plan anything else: how did the last trip go? It worked out if they've done something there, under a roof or not. If they come home for any other reason than the storm, it says nothing.
        if (previous.Storm is { Risky: { } goal } felt && previous.LastResult is { } last && last.Tick == tick)
        {
            if (last.SiteId == goal && tick >= felt.Arrives && last.Kind is ("completed" or "collected" or "processed" or "delivered" or "assetReturned")) previous = previous with { Storm = After(felt, won: true) };
            else if (last is { Kind: "arrived", Step.Purpose: "shelter" or "return" } && sites[last.SiteId].Sheltered == true) previous = previous with { Storm = felt with { Risky = null, Arrives = null } };
        }
        outside = previous;
        lookAgain = null;
        waitsFor = default;
        // Reset per-decision storm scratch at the start of every decision pass (including any counterfactual pass).
        keptByStorm = default;
        fledFrom = hereNow = 0;
        risky.Clear();
        var next = Decide(previous.Lookout == null ? previous : previous with { Lookout = looks }, context, directory, memory);
        outside = null;
        if (hasFreeTime) return next;
        if (DrivenBack(previous, next)) next = next with { Storm = After(next.Storm ?? new(DangersNow().Open, tick, [], 0, 0), won: false) };
        // What keeps them can also be over just because it has stayed calm for long enough. Then they look again, whatever they wanted to go for.
        if (next is { Step: null, Waiting: false } && lookAgain is long again && again < next.Due) next = next with { Due = again, Priority = Urgency(next.Profile, again) };
        // If they do anything else now, they've turned back.
        return looks?.Toward != null && ReferenceEquals(next.Lookout, looks) ? next with { Lookout = TurnBack(looks) } : next;
    }

    private Mind Decide(Mind previous, string? context, ActorIdentities directory, PersonalMemory? memory)
    {
        string id = previous.Profile.ActorId;
        Mind? resumedAfterCancel = null;
        if (activeSustainedByActor.TryGetValue(id, out var activeOcc))
        {
            var sm = Listen(Look(previous), directory, memory) with { Turns = previous.Turns + 1 };
            if (hazards.Count > 0) RefreshHazards();
            var susMind = HandleActiveSustainedInThink(sm, activeOcc, actors[id], directory.Resolve(new(ActorId: id))!,
                directory, BuildPlanningKnown(sm));
            if (susMind.Choice?.Reason != "sustainedCancel")
                return susMind;
            resumedAfterCancel = susMind with { Choice = null };
        }
        if (society?.Attending(id,tick)==true || ProductionShift?.Invoke(id,tick)==true ||
            SkillsShift?.Invoke(id,tick)==true || NetworkTransit?.Invoke(id)==true ||
            (previous.Goals!=null || carrying.ContainsKey(id) || HasBorrowedAsset(id)) && previous.BusyAt==tick)
            return ClearDiscretionaryForPreemption(previous, "otherWork") with { Due=tick+1,Priority=Urgency(previous.Profile,tick+1),Choice=new(tick,"otherWork") };
        var actor = actors[id];
        var identity = directory.Resolve(new(ActorId: id))!;
        var mind = PruneInactiveSuppressions(
            resumedAfterCancel ?? (Listen(Look(previous), directory, memory) with { Turns = previous.Turns + 1 }));
        // Whoever has only waited for the others to decide has already talked to them.
        if (society != null && previous.Priority >= 0)
        {
            if (society.Talks(id) && contacts.TryGetValue(mind.Place, out var local))
            {
                var after = mind.ContactCursor;
                var page = (after == null || string.CompareOrdinal(after,local.Max)>=0 ? local : local.GetViewBetween(after,local.Max!)
                    .Where(x=>string.CompareOrdinal(x,after)>0)).Take(8).ToList();
                if (page.Count < 8) page.AddRange(local.Take(8-page.Count));
                bool captureExchange = SocialExchangeActive?.Invoke() == true;
                if (society.Converse(id, page.Distinct().Where(x => NetworkTransit?.Invoke(x) != true && !HasSustainedOccupancy(x)), mind.Turns, tick, directory, captureExchange, out var exchange) &&
                    captureExchange)
                    SocialExchangeDelta?.Invoke(tick, exchange.Speaker, exchange.Listener, mind.Place, exchange.ExchangeKind, exchange.SubjectId, exchange.Private);
                mind=mind with { ContactCursor=page.LastOrDefault() };
            }
            var here = mind.Sightings[^1];
            if (here.Targets.Length == 1 && directory.Allows(id, "witness"))
                society.CheckAvailability(id, mind.Place, here.Targets.Any(t => t.Available > 0), tick, directory);
        }
        var known = BuildPlanningKnown(mind);
        var routes = Routes(mind.Place, known,id);
        bool hazardActive = false;
        HazardRecord? hereHazard = null;
        int hereSeverity = 0;
        long hereHazardScore = 0;
        if (hazards.Count > 0)
        {
            RefreshHazards();
            hazardActive = AnyActiveHazards();
            if (mind.Looked != null && !AnyGlobalHazardActive())
                mind = mind with { Looked = null };
            if (!hazardActive && mind.Shelter != null)
                mind = mind with { Shelter = null };
            else if (hazardActive)
            {
                hereSeverity = PerceivedHazardSeverity(mind.Place, known, out hereHazard);
                hereHazardScore = DangerScore(mind, hereSeverity);
                if (hereSeverity > 0) (fledFrom, hereNow) = (SetOffAt(mind), HazardScore(hereSeverity));
                if (hereSeverity == 0 && (sites[mind.Place].Sheltered == true || mind.Shelter != null))
                {
                    var domOut = DominantEffectiveHazard();
                    mind = mind with
                    {
                        Shelter = domOut != null
                            ? new(domOut.ConditionId, domOut.Revision, "sheltered", mind.Place, null, CurrentMapRevision)
                            : null,
                        Looked = null
                    };
                }
            }
        }
        bool wants = actor.Levels.Any(l => Level(l, tick) * 100 < needs[l.NeedId].Capacity * Bothers(mind.Profile, l.NeedId))
            || HasActiveNeedWatchBelow(mind, actor, tick);
        List<Appointment>? later = null;
        List<Appointment>? ahead = null;
        List<Appointment> All() => ahead ??= Ahead(mind, actor, identity, known, routes, hazardActive, hereHazardScore, observeStorm: true);
        // With an order in hand or a goal to think about they don't look for places.
        var promised = PromisesOf(mind, actor, identity, known, routes, All, hazardActive, hereHazardScore,
            () => !carrying.ContainsKey(id) && !(hereSeverity == 0 && Planner?.Goal(id)?.Rivals != null && mind.Search?.Cursor != null));
        List<Appointment> Later() => later ??= Followed(All(), promised, known);
        var project = Planner?.Goal(id);
        bool activeProject = project != null && Outstanding(actor, project);
        bool willExtend = project != null && (wants || activeProject || project.Rivals != null);
        List<(Route Way, long Gain, Route? SetsOff, long Time, Option First)>? searchStormBlocked = willExtend && hazardActive ? [] : null;
        var (bestForNeeds, plan) = wants ? PlanForNeeds(mind, actor, identity, known, routes, Later, hazardActive, hereHazardScore, observeStorm: !willExtend, deferredStorm: searchStormBlocked) : default;
        var bigger = waitsFor;
        // The best thing for a need can wait for a commitment. Whatever doesn't leave time for that itself still has to be worth more than what waits.
        long waitingNeed = ReferenceEquals(bestForNeeds, plan) ? 0 : bestForNeeds!.Value;
        var lunch = WaitsFor(mind, actor, identity, known, routes, Later, hereHazardScore);
        long waiting = Math.Max(waitingNeed, lunch?.Value ?? 0), all = waiting;
        // A loan that they can bring back in time doesn't have to wait for lunch.
        long HoldsBackWay(Route way, long score, string siteId) =>
            !KeepsFrom(lunch, score, way, (siteId, tick + way.Distance + 1), known) ? waitingNeed : all;
        long HoldsBack(AssetReturnOffer? offer) => offer != null ? HoldsBackWay(offer.Path, offer.Score, offer.SiteId) : all;
        // They don't lie down if they'd do without something better for it, or sleep through lunch.
        bool WaitsUp(SustainedCandidate bed) => !HelpsAtZero(actor, bed.Rule.EffectsPerInterval) &&
            (bed.Score <= waitingNeed || lunch?.All.Any(l => bed.Score <= l.Value && (SleepsThrough(l, bed.Rule, tick + bed.Route.Distance, known) || !StillWaits(l, bed.Route, bed.Score, known))) == true);
        Plan? forGoal = null;
        if (willExtend)
        {
            plan = Extend(ref mind, actor, identity, known, routes, plan, Later, hazardActive, hereHazardScore, observeStorm: true, searchStormBlocked: searchStormBlocked);
            if (project != null) forGoal = plan;
            wants |= activeProject;
        }
        // Somebody who waits for calm under a roof that isn't home doesn't take a step back from it for something smaller that they lack. Otherwise they'd go home for that and start all over again.
        // For a goal they look at whole plans. If the rest of one doesn't need the first step, only that step counts: they could do the rest from here just as well.
        long Leaves(Plan p) => p.FollowUp is { } next && actions.TryGetValue(next, out var rest) && !AsTheySeeIt(mind, actor, rest).Effects.Any(b => b.Delta < 0 && p.First.Rule.Effects.Any(a => a.Delta > 0 && a.NeedId == b.NeedId))
            ? Score(actor, p.First.Rule, tick + p.First.Route.Distance, p.First.Route.Distance, p.First.FamilyOverride) : p.Value;
        bool StepBack(string place, string? target) => (Routes(place, known, id).FirstOrDefault(r => r.Place == target)?.Distance ?? int.MaxValue) > (routes.FirstOrDefault(r => r.Place == target)?.Distance ?? int.MaxValue);
        if (plan is { First.Route: { Distance: > 0 } first } && mind.Place != mind.Profile.Home && bigger.Worth > Leaves(plan) && StepBack(first.Place, bigger.Place)) forGoal = plan = null;
        if (mind.Goals!=null)
        {
            var options=Options(mind,identity,known,routes,true);
            plan=Arbitrate(ref mind,actor,options,plan,known,hazardActive,hereHazardScore,identity,Later,routes,promised,observeStorm:true);
        }
        Route? carryingRoute=null;
        long depart=MaxTick;
        List<(Route Way, long Score, string SiteId)>? assetStormBlocked = null;
        var assetPlan = HasBorrowedAsset(id)
            ? PlanDueAssetReturn(mind, directory, known, routes, hazardActive, hereHazardScore, assetStormBlocked = [])
            : default;
        var assetOffer = assetPlan.Offer;
        var rawAssetOffer = assetOffer;
        if (assetOffer != null && (plan != null || HoldsBack(assetOffer) > 0) && assetOffer.Score <= Math.Max(plan?.Value ?? 0, HoldsBack(assetOffer)))
            assetOffer = null;
        long assetValue = assetOffer?.Score ?? 0;

        HashSet<string>? blockedOrderNeeds = null;
        long orderScore = 0;
        bool orderActionable = false;
        bool orderPreemptsSus = false;
        bool checkedSus = false;
        SustainedCandidate? bestSus = null;
        SustainedCandidate? rawBestSus = null;
        List<SustainedCandidate>? susStormBlocked = null;
        bool hasOrderChoice = false;
        bool orderCame = false;
        // A bed they don't go to because of lunch doesn't keep them from an order either.
        bool IsSustainedNonOrderSuppressed(SustainedCandidate candidate) =>
            lunch != null && WaitsUp(candidate) ||
            (mind.Choice?.Reason == "commitment" && plan != null &&
             mind.Choice.GoalId is string cgId &&
             mind.Goals?.FirstOrDefault(g => g.Rule.GoalId == cgId)?.Rule is { } cgRule &&
             cgRule.Importance >= candidate.Rule.Importance) ||
            (wants && plan == null && waiting == 0 && FindDueSustainedObligation(mind, candidate.Rule.Importance, identity) != null &&
             WouldExplore(mind, actor, identity, known, routes, Later, hazardActive, hereHazardScore)) ||
            ((Planner != null || mind.Directions is { Length: > 0 }) && mind.Goals is { Length: > 0 } &&
             FindActionableSustainedObligation(mind, actor, identity, known, routes, candidate.Rule.Importance, hazardActive, hereHazardScore, directory) != null) ||
            (rawAssetOffer != null && rawAssetOffer.Score > HoldsBack(rawAssetOffer) && rawAssetOffer.Asset.ActiveLoan is { } susLoan &&
             (susLoan.Importance >= candidate.Rule.Importance || susLoan.DueTick <= tick));
        bool IsSustainedSuppressed(SustainedCandidate candidate) =>
            orderPreemptsSus || IsSustainedNonOrderSuppressed(candidate);

        if (shortages.Count>0)
        {
            RefreshShortagePool(directory);
            if (!carrying.ContainsKey(id))
            {
                // Whoever has left for a commitment doesn't take on work that's worth less. They would only carry it along.
                long left = previous.Choice?.Reason == "investigate" ? Later().FirstOrDefault(HasLeftFor)?.Value ?? 0 : 0;
                long shortageFloor = Math.Max(Math.Max(Math.Max(plan?.Value ?? 0, waitingNeed), assetValue), left);
                if (sustainedRulesByVersion.Count > 0)
                {
                    rawBestSus = bestSus = BestSustainedCandidate(mind, actor, identity, known, routes, hazardActive, hereHazardScore, null, susStormBlocked = []);
                    checkedSus = true;
                    if (bestSus != null && IsSustainedSuppressed(bestSus))
                        bestSus = null;
                    if (bestSus != null && bestSus.Score > shortageFloor)
                        shortageFloor = bestSus.Score;
                }
                TryClaimAutonomousShortage(mind,identity,shortageFloor,known,hazardActive,hereHazardScore,routes,lunch);
            }
        }

        // Nobody stops to think while they are in danger, or when they already have a plan.
        bool Thinking() => hereSeverity == 0 && plan == null && bestSus == null && assetOffer == null &&
            Planner?.Goal(id)?.Rivals != null && mind.Search?.Cursor != null;
        // An open commitment or a right they chose. They don't explore for a need instead.
        bool Protected() => (mind.Choice?.Tick == tick && mind.Choice.Reason is "commitment" or "right")
            || plan?.First.Rule.AgreementOnly == true;
        // If nothing they know of helps a need, they would explore for it. That can be worth more than a search or a lead.
        // It's 0 if they wouldn't do it now.
        // If they have been told where to do something about a need, that's a better chance than looking around.
        long Unmet(bool idle, bool kept, ActionRule? told = null) => (plan != null || bestSus != null || hereSeverity > 0 || idle) && Looks(kept, told, out long worth, out _) ? worth : 0;
        bool Looks(bool kept, ActionRule? told, out long worth, out bool atZero)
        {
            worth = 0;
            atZero = false;
            return wants && assetOffer == null && !Thinking() && !kept && FindUncoveredNeedExploration(mind, actor, identity, known, routes, plan, Later,
                hazardActive, hereHazardScore, hereSeverity, out _, out worth, out _, out atZero, told);
        }
        bool assigned=carrying.TryGetValue(id,out var key);
        // As long as they have work to do for an order, they stay with it if they can't go on. Nobody stays where it's dangerous.
        bool holds=assigned && batches[key!].Deposit==null && hereSeverity==0;
        bool stuck=false;
        // While they're stuck with their order, they look for something for a need at 0.
        bool lacks=false;
        Route? back=null;
        // What their order is worth, and when they'd be done with it.
        long orderWorth=0;
        if (mind.WaitsAt!=null && mind.WaitsAt.OrderId!=key) mind=mind with { WaitsAt=null };
        var times=new OrderTimes();
        Func<Route,bool>? worthTheWay=null;
        int? staying=null;
        Dictionary<Appointment,bool>? inTime=null;
        List<(Route Way, Route? SetsOff)>? orderStormBlocked = null;
        long orderWaiting = 0;
        bool orderUnderWay = false;
        bool orderDefersToMeal = false;
        if (assigned)
        {
            var b=batches[key!];
            long bDeadline=EffectiveDeadline(b);
            var required=new HashSet<string>(StringComparer.Ordinal);
            long value=orderWorth=OrderValue(mind,identity,b);
            if (hazardActive) worthTheWay=way=>HazardAllows(way,value,hereHazardScore);
            // They know the way back to where they waited, also if they'd have forgotten it by now.
            var ways=mind.WaitsAt?.Roads is {} old ? With(known,old) : known;
            var wayRoutes = ReferenceEquals(ways, known) ? routes : Routes(mind.Place, ways, id);
            var choice=FindWork(mind,b,identity,ways,wayRoutes,out string blocker,shortages:required,dares:worthTheWay,times:times,stormBlocked:hazardActive ? (orderStormBlocked = []) : null);
            hasOrderChoice = choice != null;
            // Neither does an order.
            if (choice!=null && !KeepsFrom(lunch,value,mind,b,identity,choice,times,ways,wayRoutes)) waiting=waitingNeed;
            // Work ends a visit even while it can't start. Otherwise the order interrupts the same visit again and again (#391).
            string workReason=b.ShortageTicketId!=null ? "shortage" : "order";
            if (blocker=="capacityHeld" && b.Deposit==null && assetOffer==null)
                return ClearDiscretionaryForPreemption(mind,workReason) with { Due=tick+1,Priority=Urgency(mind.Profile,tick+1),
                    Choice=new(tick,"capacityHeld",key,bDeadline) };
            // A costly step can require recovery above the ordinary low-need threshold.
            if (choice==null && plan==null && waiting==0 && required.Count>0)
            {
                blockedOrderNeeds = required;
                plan=Search(mind,actor,Options(mind,identity,known,routes,includeRights:agreements.Count>0,lacks:required).Where(o=>
                    o.Rule.Effects.Any(e=>e.Delta>0 && required.Contains(e.NeedId))),known,hazardActive,hereHazardScore,observeStorm:true);
            }
            if (assetOffer != null && (plan != null || HoldsBack(assetOffer) > 0) && assetOffer.Score <= Math.Max(plan?.Value ?? 0, HoldsBack(assetOffer)))
            {
                assetOffer = null;
                assetValue = 0;
            }
            if (sustainedRulesByVersion.Count > 0)
            {
                rawBestSus = bestSus = BestSustainedCandidate(mind, actor, identity, known, routes, hazardActive, hereHazardScore, blockedOrderNeeds, susStormBlocked = []);
                checkedSus = true;
            }
            if (choice != null && bestSus != null && b.Order.Importance >= bestSus.Rule.Importance && value > waiting)
            {
                orderPreemptsSus = true;
            }
            if (bestSus != null && IsSustainedSuppressed(bestSus))
                bestSus = null;
            // Compare before starting work. Investigating reserves neither the operation
            // nor the rumored target. TripToken binds the actual cargo across the detour.
            long threshold=Math.Max(Math.Max(Math.Max(Math.Max(plan?.Value??0, waiting), assetValue), choice==null ? 0 : value), bestSus?.Score ?? 0);
            // Whoever has left for a commitment goes on, even if they could work on their order again by now. They only turn back if the order
            // is worth more than whatever they'd have to leave for now. If they can start right here and there's time for all of the order, they do that first.
            var goingTo=choice!=null && previous.Choice?.Reason=="investigate" && ToLeaveFor() is {} next && next.Value>=value ? next : null;
            bool underWay=goingTo!=null && !(choice!.Path.Distance==0 && times.Done is {} done && LeavesTimeFor(goingTo,done.Site,tick,known,value,done.At-tick));
            // They don't stop for anything else that's worth less. They'd do the order after it and come too late. Only a need at 0 doesn't wait.
            if (plan!=null && plan.Value<=goingTo?.Value && !HelpsAtZero(actor,plan.First.Rule.Effects)) plan=null;
            bool works=choice!=null && !underWay && value>Math.Max(Math.Max(plan?.Value??0, waiting), assetValue);
            if (orderStormBlocked is { Count: > 0 })
            {
                var nextGoal = previous.Choice?.Reason == "investigate" && ToLeaveFor() is { } ng && ng.Value >= value ? ng : null;
                bool mealCheck = plan is { First: { } mCheck } && !(mind.Goals != null && mind.Choice?.Reason == "commitment") &&
                    mind.LastResult?.Step?.NextAction == mCheck.Rule.ActionId;
                bool needClear = (lunch != null && value <= lunch.Value) || nextGoal != null || mealCheck;
                OrderTimes? clearTimes = needClear ? new OrderTimes() : null;
                Offer? clearOffer = needClear ? FindWork(mind, b, identity, ways, wayRoutes, out _, times: clearTimes) : null;
                orderWaiting = lunch != null && value <= lunch.Value &&
                    (clearOffer == null || KeepsFrom(lunch, value, mind, b, identity, clearOffer, clearTimes!, ways, wayRoutes))
                    ? all : waitingNeed;
                orderUnderWay = nextGoal != null &&
                    !(clearOffer is { Path.Distance: 0 } && clearTimes!.Done is { } cd && LeavesTimeFor(nextGoal, cd.Site, tick, known, value, cd.At - tick));
                orderDefersToMeal = mealCheck && plan is { First: { } mealPlan } && clearOffer is { Path.Distance: > 0 } &&
                    tick + mealPlan.Route.Distance + mealPlan.Rule.Duration is var fedAt &&
                    ApplyNeedEffects(actor.Levels, mealPlan.Rule.Effects, fedAt) is { } afterMeal &&
                    GetsTo(mind, b, identity, ways, null, new(mealPlan.Route.Place, fedAt, afterMeal, [], false)) >=
                    GetsTo(mind, b, identity, ways, null, new(mind.Place, tick, actor.Levels, [], false));
            }
            // Where it's too dangerous for the order, they don't have to look every tick whether they could go on.
            stuck=choice==null && b.Deposit==null && value>hereHazardScore;
            bool kept=Protected();
            // Whoever has set off for a meal eats first, unless they'd get less of the order done that way. A workshop that opens and closes would have them
            // walk back and forth for good.
            if (works && choice!.Path.Distance>0 && plan is { First: { } meal } && !(mind.Goals!=null && mind.Choice?.Reason=="commitment") &&
                mind.LastResult?.Step?.NextAction==meal.Rule.ActionId &&
                tick+meal.Route.Distance+meal.Rule.Duration is var fed && ApplyNeedEffects(actor.Levels,meal.Rule.Effects,fed) is {} after &&
                Done(meal.Route.Place,fed,after)>=Done(mind.Place,tick,actor.Levels))
                works=false;
            Route? WayBack() => (ReferenceEquals(ways,known) ? routes : Routes(mind.Place,ways,id)).FirstOrDefault(r=>r.Place==mind.WaitsAt!.SiteId);
            int Done(string place,long at,LevelState[] levels) => GetsTo(mind,b,identity,ways,worthTheWay,new(place,at,levels,[],false));
            // Whoever has come for the order waits for it here. If they left for something they don't know of, or for something that has never worked, they'd
            // have to turn around once more when the workshop opens. But they only wait half as long as they remember a place, so that they still know others.
            bool came=choice==null && required.Count==0 && previous.Choice?.GoalId==key && mind.LastResult is { Kind: "arrived", Step.Purpose: "seek" } last &&
                2*(tick-last.Tick)<World.Retention;
            orderCame = came;
            if (came && plan!=null && NeverWorked(mind,plan.First.Rule,plan.First.Target)) plan=null;
            if (came && bestSus?.Score<=value) bestSus=null;
            if (!works && !came)
            {
                bool worthIt=Looks(kept,null,out _,out bool nothingLeft);
                lacks=nothingLeft && (worthIt || LookAnywhere(mind,known,routes,Later,true,hazardActive)!=null);
            }
            if (works && choice!.Path.Distance==0 || mind.Place==mind.WaitsAt?.SiteId) mind=mind with { WaitsAt=null };
            // Whoever has set off to go on with it waits there, also if it closes again while they're on the way.
            else if (works && mind.WaitsAt is {} left) mind=mind with { WaitsAt=left with { SiteId=choice!.Path.Place } };
            // If a road is closed here that they'd need for the order, this is where they'd see it open again, so they wait here. But only if they know how it goes
            // on behind it, because whoever waits here forgets the roads that they've only kept for the way back.
            else if (stuck && mind.WaitsAt!=null && known[mind.Place] is { Closed: { } shut } look)
            {
                var open=new Dictionary<string,Sighting>(known,StringComparer.Ordinal) { [mind.Place]=look with { Exits=[..look.Exits,..shut] } };
                if (FindWork(mind,b,identity,open,WeightedRoutes(mind.Place,open,null),out _)!=null) mind=mind with { WaitsAt=mind.WaitsAt with { SiteId=mind.Place } };
            }
            if (lacks) holds=false;
            // Whoever has left meanwhile comes back to where they waited. If they know when the order can go on, that mustn't make it any later.
            else if (stuck && plan==null && assetOffer==null && mind.WaitsAt!=null)
            {
                // Behind a one-way road they may not know any way back. Then they look for one, as long as that leaves time for what they've promised.
                // If there's nothing left to look at, they wait where a road is closed that they'd need.
                back=WayBack() is not {} liked ? LookAnywhere(mind,known,routes,Later,false,hazardActive) ?? ToClosedRoad()
                    : Ways(liked,mind.Place,ways,id,hazardActive).FirstOrDefault(r=>r.Danger==0 && Later().All(a=>CanGoHome(a,r,ways)) &&
                        (Finished(mind.Place,tick) is not {} soonest || Finished(r.Place,tick+r.Distance)<=soonest));
                Route? ToClosedRoad()
                {
                    var open=ways.ToDictionary(p=>p.Key,p=>p.Value.Closed is {} shut ? p.Value with { Exits=[..p.Value.Exits,..shut] } : p.Value,StringComparer.Ordinal);
                    return WeightedRoutes(mind.Place,open,null).FirstOrDefault(r=>r.Place==mind.WaitsAt!.SiteId) is {} way && known[mind.Place].Exits.Contains(way.First) &&
                        way.Danger==0 && Later().All(a=>CanGoHome(a,way,open)) ? way : null;
                }
                long? Finished(string place,long at)
                {
                    var when=new OrderTimes();
                    FindWork(mind,b,identity,ways,Routes(place,ways,id),out _,dares:worthTheWay,times:when,then:new(place,at,actor.Levels,[],true));
                    return when.Done?.At;
                }
            }
            int stepDuration = choice?.Op != null && b.OperationProgress is { View.State: "ready" } rp && rp.View.OperationId == choice.Op.Id
                ? rp.View.RemainingDuration : (choice?.Op?.Duration ?? 1);
            bool orderWins = works && choice != null &&
                (bestSus == null || bestSus.Score <= value || b.Order.Importance >= bestSus.Rule.Importance || WaitsUp(bestSus));
            var susDetour = !orderWins && bestSus != null && bestSus.Score > Math.Max(Math.Max(plan?.Value ?? 0, waiting), assetValue) && !WaitsUp(bestSus)
                ? bestSus : null;
            if (mind.Directions!=null &&
                Investigate(ref mind,identity,actor,known,routes,threshold,ref depart,
                    orderWins ? choice!.Path : (susDetour?.Route ?? assetOffer?.Path),hazardActive,hereHazardScore,Later,
                    told => orderWins ? 0 : Unmet(lacks || waiting==0 && b.Deposit!=null, kept, told),plan,
                    orderWins ? stepDuration : (susDetour != null ? 0 : (assetOffer != null ? 1 : 0)),
                    orderWins ? value : (susDetour?.Score ?? assetOffer?.Score ?? 0),promised) is {} lead)
            {
                carryingRoute=lead;
                plan=null;
                bestSus=null;
            }
            else if (orderWins && choice != null)
            {
                // A higher-valued lead may have a later opening but an earlier last departure.
                // Do not start a non-interruptible step across that departure.
                if (depart<MaxTick && (choice.Path.Distance>0 || depart<tick+stepDuration))
                {
                    long wakeAt=depart;
                    if (b.ShortageTicketId is string depTid && shortages.TryGetValue(depTid,out var depTicket) &&
                        IsUntouchedShortageBatch(b,depTicket.Order,mind))
                    {
                        long depDeadline=EffectiveShortageDeadline(depTicket);
                        if (depDeadline>tick) wakeAt=Math.Min(wakeAt,depDeadline);
                        if (depTicket.ClaimExpiresAt is long exp && exp>tick) wakeAt=Math.Min(wakeAt,exp);
                    }
                    return ClearDiscretionaryForPreemption(mind,workReason) with { Due=wakeAt,Priority=Urgency(mind.Profile,wakeAt),
                        Choice=new(tick,"awaitDeparture",key,depart) };
                }
                orderScore = value;
                orderActionable = true;
                bestSus = null;
                mind=(hazardActive && hereSeverity>0 ? StopLooking(mind, stays: true) : mind) with { Choice=new(tick,"order",key,bDeadline,value) };
                if (choice.Path.Distance==0)
                    return BeginWork(ClearDiscretionaryForPreemption(mind,workReason),b,choice,identity,hereHazard,memory);
                carryingRoute=choice.Path;
                plan=null;
            }
            // They could work on it, so they don't go exploring, even if a long activity comes first.
            else if (works && choice!=null)
            {
                orderScore = value;
                orderActionable = true;
            }
            else if (plan!=null && mind.Goals==null && assetOffer==null)
                mind=mind with { Choice=new(tick,"need",Value:plan.Own??plan.Value) };
            else if (back!=null)
            {
                mind=mind with { Choice=new(tick,blocker,key,bDeadline) };
                carryingRoute=back;
            }
            else if (holds && plan==null && waiting==0 && assetOffer==null && bestSus == null && ToLeaveFor()==null)
                return ClearDiscretionaryForPreemption(mind,workReason) with { Due=tick+1,Priority=Urgency(mind.Profile,tick+1),
                    Choice=new(tick,blocker,key,bDeadline) };
        }
        if (!checkedSus && sustainedRulesByVersion.Count > 0)
        {
            rawBestSus = bestSus = BestSustainedCandidate(mind, actor, identity, known, routes, hazardActive, hereHazardScore, blockedOrderNeeds, susStormBlocked = []);
            if (bestSus != null && IsSustainedSuppressed(bestSus))
                bestSus = null;
        }
        long topCompetitor = Math.Max(plan?.Value ?? 0, Math.Max(assetValue, orderActionable ? orderScore : 0));
        if (bestSus != null && (bestSus.Score <= topCompetitor || WaitsUp(bestSus)))
            bestSus = null;
        if (susStormBlocked != null)
        {
            foreach (var sb in susStormBlocked)
                if (sb.Score > topCompetitor &&
                    (rawBestSus == null || sb.Score > rawBestSus.Score ||
                     sb.Score == rawBestSus.Score && sb.Route.Distance < rawBestSus.Route.Distance) &&
                    !WaitsUp(sb) && !IsSustainedNonOrderSuppressed(sb) &&
                    !(hasOrderChoice && batches[key!].Order.Importance >= sb.Rule.Importance && orderWorth > waiting) &&
                    !(orderCame && sb.Score <= orderWorth))
                    NoteStormBlock(sb.Route, sb.Score);
        }
        long rival = Math.Max(Math.Max(plan?.Value??0, assetValue), bestSus?.Score ?? 0);
        var search = assigned || Thinking() ? null
            : FindPlaceSearch(mind,actor,identity,known,routes,rival,Later,hazardActive,hereHazardScore,promised);
        bool commitmentProtected = Protected();
        if (search != null && Unmet(true, commitmentProtected) >= search.Value)
            search = null;
        string? searchGoalId = null;
        Route? trip = assigned || carryingRoute!=null || mind.Directions==null ? null
            : Investigate(ref mind,identity,actor,known,routes,search?.Value ?? rival,ref depart,bestSus?.Route ?? assetOffer?.Path,hazardActive,hereHazardScore,Later,told => Unmet(true, commitmentProtected, told),plan,
                bestSus != null ? 0 : (assetOffer != null ? 1 : 0), bestSus?.Score ?? assetOffer?.Score ?? 0,promised);
        // The search already leaves time for everything later that is worth more. Only a lead worth more that they can follow now comes first.
        if (search!=null && trip==null)
        {
            mind=mind with { Goals=search.Goals, Choice=search.Reason };
            searchGoalId=search.Reason.GoalId;
            trip=search.Route;
        }
        if (trip!=null)
        {
            carryingRoute=trip;
            plan=null;
            bestSus=null;
        }
        long leadScore = carryingRoute != null && mind.Choice is { Tick: var ct, Value: long cv } && ct == tick ? cv : 0;
        if (assetStormBlocked != null)
        {
            long assetPlanFloor = Math.Max(Math.Max(plan?.Value ?? 0, orderActionable ? orderScore : 0), leadScore);
            foreach (var blk in assetStormBlocked)
            {
                long hold = HoldsBackWay(blk.Way, blk.Score, blk.SiteId);
                if ((plan != null || orderActionable || leadScore > 0 || hold > 0) && blk.Score <= Math.Max(assetPlanFloor, hold))
                    continue;
                NoteStormBlock(blk.Way, blk.Score);
            }
        }
        if (orderStormBlocked is { Count: > 0 } && !orderUnderWay && !orderDefersToMeal &&
            orderWorth > Math.Max(Math.Max(plan?.Value ?? 0, orderWaiting), Math.Max(assetValue, leadScore)) &&
            !(bestSus != null && bestSus.Score > orderWorth && batches[key!].Order.Importance < bestSus.Rule.Importance))
            foreach (var (w, firstLeg) in orderStormBlocked)
                NoteStormBlock(w, orderWorth, firstLeg);
        Route? exploreOverrideRoute = null;
        // What they'd look for even if it isn't worth much.
        string? exploreNeedId = null, looksFor = null;
        bool canConsiderUncoveredExplore = wants && carryingRoute == null && assetOffer == null && !orderActionable &&
            !Thinking() && !commitmentProtected;
        var knows = plan;
        // In danger they decide this before they look for shelter. If it was worth going in, it's worth going on.
        if (canConsiderUncoveredExplore && (bestSus != null || plan != null || hereSeverity > 0) &&
            FindUncoveredNeedExploration(mind, actor, identity, known, routes, plan, Later,
                hazardActive, hereHazardScore, hereSeverity,
                out var uncRoute, out _, out string? uncNeed, out _, rival: Math.Max(plan?.Value ?? 0, bestSus?.Score ?? 0),
                rivalWay: plan == null || bestSus?.Score > plan.Value ? bestSus != null && HelpsAtZero(actor, bestSus.Rule.EffectsPerInterval) && !HardlyGetsIn(mind, bestSus.Rule) ? bestSus.Route.Distance : null
                    // What has never worked for them is no reason to stay, and neither is where they hardly get in.
                    : (HelpsAtZero(actor, plan.First.Rule.Effects) || plan.Best is { } best && HelpsAtZero(actor, best.First.Rule.Effects)) && !NeverWorked(mind, plan.First.Rule, plan.First.Target) ? plan.First.Route.Distance : null,
                // The way is the one to what they do first, so what that brings by itself belongs to it.
                rivalOwn: plan == null || bestSus?.Score > plan.Value ? null : plan.Own))
        {
            bestSus = null;
            plan = null;
            exploreOverrideRoute = uncRoute;
            exploreNeedId = uncNeed;
        }
        // Whatever they're about to set off for, they don't walk past a bite (#650, #778). But once they're on their way to something, they'd forget that over it. So then it's only what they've come for, however long it takes.
        if (canConsiderUncoveredExplore && knows != null && hereHazardScore == 0)
        {
            var (way, stay, goingFor) = bestSus != null ? (bestSus.Route, bestSus.Rule.MinDuration, (IEnumerable<NeedEffect>)bestSus.Rule.EffectsPerInterval)
                : exploreOverrideRoute != null ? (exploreOverrideRoute, 0, [new(exploreNeedId!, 1)])
                : (plan!.First.Route, plan.First.Rule.Duration, plan.FollowUp is { } next ? plan.First.Rule.Effects.Concat(AsTheySeeIt(mind, actor, actions[next]).Effects) : plan.First.Rule.Effects);
            // The longer they've been looking in vain, the longer it may take.
            long most = way.Distance * (exploreOverrideRoute != null ? (mind.Lookout?.Vain ?? 0) + 1L : 1L) / BiteShare;
            string? aim = CameFor(mind);
            if ((most > 0 || aim != null) && Search(mind, actor, Options(mind, identity, known, routes.FindAll(r => r.Distance == 0), includeRights: agreements.Count > 0)
                .Where(o => (aim != null ? o.Rule.ActionId == aim : o.Rule.Duration <= most) && IsBite(mind, actor, o, goingFor)), known) is { } bite &&
                // It doesn't make them late for what they've promised, and the bed is still free when they get there.
                (bestSus == null || tick + bite.First.Rule.Duration + way.Distance + stay <= bestSus.WindowEnd) &&
                Later().All(a => a.Value <= bite.Value || !LeavesTimeFor(a, way, known, bite.Value, stay) || LeavesTimeFor(a, way.Place, tick + bite.First.Rule.Duration + way.Distance, known, bite.Value, stay)))
            {
                plan = bite with { Value = Math.Max(bite.Value, knows.Value), Own = bite.Value, Best = knows };
                bestSus = null;
                exploreOverrideRoute = null;
                exploreNeedId = null;
            }
        }
        if (bestSus != null)
        {
            plan = null;
            assetOffer = null;
            carryingRoute = null;
            if (bestSus.Route.Distance == 0)
                return BeginSustainedStart(mind, bestSus);
            carryingRoute = bestSus.Route;
            mind = ClearDiscretionaryForPreemption(mind, "sustained") with
            {
                Choice = new(tick, "sustainedSeek", bestSus.Rule.ActivityId, bestSus.WindowEnd, bestSus.Score)
            };
        }
        if (assetOffer != null && carryingRoute == null)
        {
            mind = ClearDiscretionaryForPreemption(mind, "priority");
            if (hazardActive && hereSeverity > 0)
                mind = StopLooking(mind, stays: true);
            if (assetOffer.Immediate) return BeginAssetReturn(mind, assetOffer, directory, hereHazard, memory);
            carryingRoute = assetOffer.Path;
            plan = null;
            mind = mind with { Choice = new(tick, "returnAsset", assetOffer.AssetId, assetOffer.Asset.ActiveLoan!.DueTick, assetOffer.Score) };
        }
        bool blockedForShelter = false;
        Route? route = carryingRoute ?? plan?.First.Route ?? exploreOverrideRoute;
        // In a shelter or with an order they wait as they would at home. Whoever has set off in danger or with an order goes on, even if there would
        // still be time to wait. In danger they wait somewhere safe once they are there.
        long EndOf(Appointment a) => Math.Min(a.Start + a.Rule.End - a.Rule.Start, GoalHorizonEnd(a.Rule));
        // For this window. If they come too late for it, they haven't left for the next one yet.
        bool HasLeftFor(Appointment a) => previous.Choice is { Reason: "investigate" } going && going.GoalId == a.Rule.GoalId && going.WindowEnd == EndOf(a);
        long LeavesAt(Appointment a) =>
            (holds || hereSeverity > 0 && a.Route.Distance > 0) && HasLeftFor(a) ? tick
                : LeaveAt(a, mind.Place, a.Route.Distance, holds || mind.Shelter != null ? mind.Place : mind.Profile.Home);
        // For an order that's worth more they'd turn back as soon as they can go on with it. If that's before they could start there, they don't leave.
        // They don't either if they wouldn't get as far with the order afterwards as if they stayed. A lead isn't compared with the order (#500).
        bool InTimeForOrder(Appointment a)
        {
            if (a.Value >= orderWorth || a.Lead || batches[key!].Deposit != null) return true;
            inTime ??= new(ReferenceEqualityComparer.Instance);
            if (!inTime.TryGetValue(a, out bool fits)) inTime.Add(a, fits = Fits());
            return fits;

            int With(string place, long at, LevelState[] levels, Dictionary<string, int> used, bool waits, bool follow = true) =>
                GetsTo(mind, batches[key!], identity, known, worthTheWay, new(place, at, levels, used, waits), follow);
            bool Fits()
            {
                staying ??= With(mind.Place, tick, actor.Levels, [], true);
                if (staying == 0) return true;
                string place = mind.Place, there = a.Route.Place;
                long at = tick, start = Math.Max(a.Start, tick + a.Route.Distance);
                Route? NextWay(string origin, long atTick)
                {
                    Route? Pick(List<Route> exits)
                    {
                        if (exits.FirstOrDefault(r => r.Place == there) is not { } liked) return null;
                        long hereDanger = hazardActive ? DangerAt(origin, known) : 0;
                        foreach (var cand in Ways(liked, origin, known, id, hazardActive))
                            if (Math.Max(a.Start, atTick + cand.Distance) <= a.Latest &&
                                (!hazardActive || HazardAllows(cand, a.Value, hereDanger)))
                                return cand;
                        return null;
                    }
                    return Pick(Routes(origin, known, id)) ?? (Journey(id) != null ? Pick(WeightedRoutes(origin, known, null, id)) : null);
                }
                // They look at the order again at every place on the way. While something else for a need waits that's worth more, they don't go on with it.
                if (waiting < orderWorth)
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal) { place };
                    for (Route? way = a.Route; place != there && way != null; way = NextWay(place, at))
                    {
                        at += Travel(known[place], way.First);
                        place = way.First;
                        if (place != there && With(place, at, actor.Levels, [], false, follow: false) > 0) return false;
                        if (!seen.Add(place)) break;
                    }
                    if (With(there, start, actor.Levels, [], false, follow: false) > 0) return false;
                }
                // Afterwards they take the first work they can get to, or wait. What the commitment uses up is gone by then.
                var rule = AsPromised(mind, actor, actions[a.Rule.ActionId]);
                long done = start + rule.Duration;
                var used = new Dictionary<string, int>();
                if (Serving(mind, a.Rule, known[there], rule.Units, start).MaxBy(t => Expected(mind, new Option(a.Route, t, rule), a.Value)) is { } target) used.Add(target.TargetId, rule.Units);
                if (ApplyNeedEffects(actor.Levels, rule.Effects, done) is not { } left) return false;
                int then = With(there, done, left, used, false);
                return (then > 0 ? then : With(there, done, left, used, true)) >= staying;
            }
        }
        // The later commitment it's time to leave for. One that starts sooner must not make them miss one worth more.
        bool ComesBefore(Appointment b, Appointment a) => !b.Remembered && b.Rule.GoalId != a.Rule.GoalId && ComesFirst(b, a, promised, known) &&
            !LeavesTimeFor(b, a.Route.Place, Math.Max(tick, LeavesAt(a)) + a.Route.Distance, known, a.Value, actions[a.Rule.ActionId].Duration);
        // What they give up for something else is no reason to leave or to stay. For people with free time, what they give up themselves is no reason to give up something else either.
        // Group work that they may not begin yet is neither. But if they may by the time it opens, they stay close enough for it in their free time.
        List<Appointment> Kept(bool then = false)
        {
            var kept = new List<Appointment>();
            foreach (var a in Later().OrderByDescending(a => a.Value)) if ((then ? MayBeginThen(a, promised, known) : MayBegin(a, promised, known)) && !kept.Any(b => ComesBefore(b, a))) kept.Add(a);
            return kept;
        }
        Appointment? ToLeaveFor() => (IsDiscretionaryEnabled(mind) ? Kept() : Later().OrderByDescending(a => a.Value).Where(a => LeavesAt(a) <= tick && InTimeForOrder(a) && MayBegin(a, promised, known) && !Later().Any(b => ComesBefore(b, a))))
            .FirstOrDefault(a => LeavesAt(a) <= tick && InTimeForOrder(a));
        Route? LeaveForLater()
        {
            if (ToLeaveFor() is { } a)
            {
                mind = mind with { Choice = new(tick, "investigate", a.Rule.GoalId, EndOf(a), a.Value) };
                return carryingRoute = a.Route;
            }
            foreach (var later in Later())
                if (LeavesAt(later) is var leave && leave > tick && leave < later.Start) depart = Math.Min(depart, leave);
            return null;
        }
        // Whoever goes through danger to be on time goes on instead of looking for shelter, even with something left to think about.
        if (hereSeverity > 0 && route == null) route = LeaveForLater();
        if (hazardActive && route == null)
        {
            if (hereSeverity > 0)
            {
                // Coming back through a danger like the one they're in is no worse than staying.
                var shelterPlan = TryPlanShelter(mind, known, routes, hereHazard!, hereHazardScore, context,
                    r => Later().All(a => LeavesTimeFor(a, r, known, hereHazardScore + 1)), memory);
                if (shelterPlan.Step != null) return ClearDiscretionaryForPreemption(shelterPlan, "hazard");
                mind = shelterPlan;
                blockedForShelter = true;
            }
            else if (sites[mind.Place].Sheltered == true || mind.Shelter != null)
            {
                var domOut = DominantEffectiveHazard();
                if (domOut != null)
                    mind = mind with
                    {
                        Choice = new(tick, "sheltered", domOut.ConditionId, domOut.Until, HazardScore(domOut.Severity)),
                        Shelter = new(domOut.ConditionId, domOut.Revision, "sheltered", mind.Place, null, CurrentMapRevision)
                    };
            }
        }
        if (!assigned && carryingRoute==null && !blockedForShelter && Coordinator != null && Coordinator.TryOrganize(mind, plan == null && waitingNeed == 0 && exploreOverrideRoute == null))
            return ClearDiscretionaryForPreemption(mind, "shared") with { Due = tick + 1, Priority = Urgency(mind.Profile, tick + 1) };
        // With an order in hand they wait where they are, or leave for a commitment. They don't go home, and they only look around for a need at 0.
        // The same if what helps a need at 0 is promised for a moment that comes soon. Then they only look around for something else they need.
        bool soon = wants && PromisedSoon(mind, actor, identity, known, routes, hereHazardScore).Count > 0;
        bool staysPut = holds || assigned && waiting > 0 && !lacks;
        if (route == null && wants && !Thinking() && !blockedForShelter && !staysPut)
        {
            if (FindUncoveredNeedExploration(mind, actor, identity, known, routes, null, Later,
                    hazardActive, hereHazardScore, hereSeverity,
                    out var uncFallbackRoute, out _, out string? uncFallbackNeed, out bool nothingLeft))
            {
                route = uncFallbackRoute;
                exploreNeedId = uncFallbackNeed;
            }
            else if (waiting == 0 && !soon)
            {
                route = LookAnywhere(mind, known, routes, Later, nothingLeft, hazardActive, uncFallbackNeed);
                if (route != null) looksFor = uncFallbackNeed;
            }
        }
        bool higherPriorityActive = wants || assigned || plan != null || carryingRoute != null || blockedForShelter ||
            HasActiveCommitment(mind, tick, identity) || (hazardActive && (hereSeverity > 0 || AnyGlobalHazardActive()));
        bool discretionaryWalk = false;
        if (higherPriorityActive)
        {
            string preemptReason = blockedForShelter || (hazardActive && hereSeverity > 0) ? "hazard"
                : wants ? "need"
                : assigned ? (batches[key!].ShortageTicketId != null ? "shortage" : "order")
                : HasActiveCommitment(mind, tick, identity) ? "commitment"
                : hazardActive ? "hazard"
                : "priority";
            mind = ClearDiscretionaryForPreemption(mind, preemptReason);
        }
        else if (route == null && plan == null && !Thinking() && IsDiscretionaryEnabled(mind))
        {
            // Free time ends when they have to leave for something they've promised, and nobody goes where they couldn't get away from in time.
            var kept = Kept(then: true);
            long leave = kept.Select(LeavesAt).Append(depart).Min();
            // From a place they don't know yet, they reckon with the roads they know lead there, as if those went both ways.
            bool InTime(Route way, long stay) => kept.All(a => Between(way.Place, a, known, 0).Any(back => tick + way.Distance + stay <= LeaveAt(a, way.Place, back, mind.Profile.Home)));
            // It also ends if they only have to be close to something by then that they may not begin yet.
            if (leave <= tick || ToLeaveFor() != null) mind = ClearDiscretionaryForPreemption(mind, "commitment");
            else if (companions.Count > 0 && previous.Priority >= 0)
            {
                hasFreeTime = true;
                return mind;
            }
            else
            {
                // Somebody is coming along and isn't here yet. They wait before they decide what to do next, not after.
                if (SlowCompany(mind) is var (who, until) && Math.Min(until, leave) is var end && end > tick)
                {
                    long wake = Math.Min(end, tick + ComputeSleepDelay(mind, actor, wants: false, blockedForShelter: false, depart, identity, directory));
                    return mind with { Due = wake, Priority = Urgency(mind.Profile, wake), Choice = new(tick, "company", who, end) };
                }
                var (discRoute, discPlan, dwellingMind) = TryPlanDiscretionary(
                    mind, actor, identity, known, memory, hazardActive, leave, InTime, out mind, out discretionaryWalk, directory);
                if (dwellingMind != null) return dwellingMind;
                if (discPlan != null) { plan = discPlan; route = discPlan.First.Route; }
                else if (discRoute != null) route = discRoute;
            }
        }
        else if (mind.Discretionary?.Active != null)
        {
            mind = ClearDiscretionaryForPreemption(mind, !IsDiscretionaryEnabled(mind) ? "policy" : "priority");
        }
        if (route == null && plan == null && !blockedForShelter)
        {
            var upcoming = Later();
            // Whoever only waits here until it's calm for long enough stays, unless home isn't any farther from that.
            if (mind.Place != mind.Profile.Home && !staysPut && !soon && !Thinking() && (waitsFor.Worth == 0 || !StepBack(mind.Profile.Home, waitsFor.Place)))
                route = routes.Where(r => r.Place == mind.Profile.Home).SelectMany(r => Ways(r, mind.Place, known, id, hazardActive)).FirstOrDefault(r => r.Danger == 0);
            // They can be far from home, or close to where they have to be next. Going home first could make them late.
            if (route != null && upcoming.Any(a => !CanGoHome(a, route, known))) route = null;
            route ??= LeaveForLater();
        }
        if (route is { Distance: > 0 } && tick <= MaxTick-Travel(known[mind.Place],route.First))
        {
            mind = StopLooking(mind);
            string purpose = discretionaryWalk ? "discretionary"
                : searchGoalId != null ? "explore"
                : plan != null || carryingRoute != null ? "seek"
                : exploreNeedId != null ? "explore"
                : route.Place == mind.Profile.Home ? "return"
                : "explore";
            if (stuck && (lacks || mind.Choice?.Reason == "need")) mind = mind with { WaitsAt = mind.WaitsAt ?? new(mind.Place, key!) };
            var walk = new PendingStep("", purpose, route.First, tick + Travel(known[mind.Place],route.First), plan?.First.Target.TargetId,
                NextAction: plan?.First.Rule.ActionId, ContextId: context) { MapRevision=CurrentMapRevision==0?null:CurrentMapRevision,
                    TravelTicks=Journey(id)==null?null:Travel(known[mind.Place],route.First),
                    Worth=hazardActive && plan!=null && (ReferenceEquals(plan,forGoal) || DangersNow().Open>0) ? plan.Own??plan.Value : null,
                    JourneyProof=Journey(id)?.Proof, Cargo=Cargo(id),
                    Attribution=BuildWalkAttribution(mind,actor,purpose,route,discretionaryWalk,
                        mind.Choice?.Reason=="order" && mind.Choice.Tick==tick ? key : null,
                        mind.Choice?.Reason=="returnAsset" && mind.Choice.Tick==tick ? assetOffer : null,
                        mind.Choice?.Reason=="sustainedSeek" && mind.Choice.Tick==tick ? bestSus : null,
                        plan,RelevantWalkHazard(hereHazard,hereSeverity,route.Place,known),memory,identity,exploreNeedId,searchGoalId) };
            walk = walk with { Token = TripToken(mind, walk) };
            looksFor ??= exploreNeedId;
            return mind with { Step = walk, Due = walk.DueTick, Priority = 0, Storm = SetsOff(mind, route), Lookout = looksFor == null ? mind.Lookout : LookFor(mind, actor, looksFor, route) };
        }
        if (plan != null)
        {
            if (hazardActive && hereSeverity > 0)
                mind = StopLooking(mind, stays: true);
            var rule = plan.First.Rule;
            string target = plan.First.Target.TargetId;
            int? setting = TrialSetting(mind, rule.ResourceId);
            long due = tick + rule.Duration;
            string input = Hash(new { world, id, mind.Turns, tick, context, mind.Place, target, setting });
            string? rightProposalId = null;
            string? rightId = null;
            if (rule.AgreementOnly==true)
            {
                GoalState? duty=mind.Choice?.Reason=="commitment"
                    ? mind.Goals?.FirstOrDefault(g=>g.Rule.GoalId==mind.Choice.GoalId &&
                        g.Rule.ProposalId!=null && Matches(g.Rule,rule.ActionId,target) && Fits(g,tick,due,identity))
                    : null;
                if (duty!=null)
                {
                    var consent=agreements[duty.Rule.ProposalId!].Receipt!;
                    input=Hash(new { input,duty.Rule.GoalId,consent.Token });
                }
                else
                {
                    Require(FindLiveLinkedRight(id,rule.ActionId,rule.Version,target,tick,due,mind.Place,
                        out var rightAgreement,out var linkedRight,identity),"Missing active agreement right.");
                    var consent=rightAgreement.Receipt!;
                    rightProposalId=rightAgreement.Terms.ProposalId;
                    rightId=linkedRight.RightId;
                    input=Hash(new { input,rightAgreement.Terms.ProposalId,linkedRight.RightId,consent.Token });
                }
            }
            var intent = new Intent("", rule.ActionId, rule.Version, target, rule.Units, due, plan.Own ?? plan.Value)
                { MapRevision=CurrentMapRevision==0?null:CurrentMapRevision };
            if (rule.Divisible==true)
                intent=intent with { CanInterrupt=!laws.ContainsKey(rule.ResourceId) &&
                    !(mind.Goals?.Any(g=>Matches(g.Rule,rule.ActionId,target) && Fits(g,tick,due,identity) && !g.Rule.Interruptible)??false) };
            if (mind.Progress is { State:"ready" } p && p.ActionId==rule.ActionId && p.TargetId==target)
            {
                intent=intent with { Offset=p.Completed };
                mind=mind with { Progress=Transition(id,p,"resuming") };
            }
            var decision = CommitChoice(actor, (actor.Last?.Turn ?? 0) + 1, tick, input, intent);
            var step = new PendingStep(decision.Intent!.IntentId, setting == null ? "act" : "test", mind.Place,
                due, target, rule.ActionId, setting, plan.FollowUp)
            {
                MapRevision=CurrentMapRevision==0?null:CurrentMapRevision,
                RightProposalId=rightProposalId,
                RightId=rightId,
                Attribution=BuildPlanAttribution(mind,actor,rule,target,rightProposalId,rightId,hereHazard,memory)
            };
            return mind with { Step = step, Due = due, Priority = 0 };
        }

        // Sleep until a need will cross its threshold, with a bounded recheck for environmental changes.
        // Nothing else tells them when they can go on with an order.
        long delay = stuck ? 1 : ComputeSleepDelay(mind, actor, wants, blockedForShelter, depart, identity, directory);
        long nextAssetDue = NextActorAssetDueTick(id);
        if (nextAssetDue > tick && nextAssetDue - tick < delay)
            delay = nextAssetDue - tick;
        long nextSusStart = NextSustainedStartTick(mind, actor, identity, known, tick + delay);
        if (nextSusStart > tick && nextSusStart - tick < delay)
            delay = nextSusStart - tick;
        return mind with { Due = tick + delay, Priority = Urgency(mind.Profile, tick + delay) };
    }
}
