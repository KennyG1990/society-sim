namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    internal Func<string,long,bool>? ProductionShift { get; set; }
    internal Func<string,long,bool>? SkillsShift { get; set; }
    internal Func<string,bool>? NetworkTransit { get; set; }
    private sealed record Route(string Place, string First, int Distance, long Preference=0);
    private sealed record Option(Route Route, SeenTarget Target, ActionRule Rule, string? FamilyOverride = null);
    private sealed record Plan(Option First, long Value, string? FollowUp = null);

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
        var current = new Sighting(mind.Place, tick, exits, seen)
        {
            Sheltered = site.Sheltered == true ? true : null,
            Tags = site.Tags?.ToArray()
        };
        var retained = mind.Sightings.Where(s => s.SiteId != mind.Place && tick - s.Tick < World.Retention);
        if (CurrentMapRevision > 0 || passages.Count > 0)
            current=ObserveMap(current,site,mind.Sightings.FirstOrDefault(s=>s.SiteId==mind.Place && tick-s.Tick<World.Retention),retained);
        var updated = CheckDirections(mind with { Sightings = [.. retained, current] },current);
        if (discretionaryActors.Count > 0) updated = UpdateSeenPeers(updated);
        return updated;
    }

    // A remembered exit is enough to explore. Stock and further exits stay hidden until a visit.
    private List<Route> Routes(string origin, Dictionary<string, Sighting> known,string actor)
    {
        var book=Journey(actor);
        if (book!=null || known.Values.Any(s=>s.Costs!=null || s.Removed!=null)) return WeightedRoutes(origin,known,book,actor);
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

    private IEnumerable<Option> Options(Mind mind, ActorIdentity identity, Dictionary<string, Sighting> known, List<Route> routes, bool includeGoals=false, bool includeRights=false)
    {
        var actor = actors[identity.ActorId];
        foreach (var route in routes)
        {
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
                    if (!includeGoals && rule.AgreementOnly==true)
                    {
                        if (!includeRights || !FindLiveLinkedRight(identity.ActorId, rule.ActionId, rule.Version,
                            target.TargetId, tick + route.Distance, tick + route.Distance + rule.Duration,
                            route.Place, out _, out liveRight, identity))
                            continue;
                    }
                    if (mind.Progress is { State:"paused" or "ready" } p && p.ActionId==rule.ActionId && p.TargetId==target.TargetId)
                    {
                        if (p.State!="ready" || p.Version!=rule.Version) continue;
                        rule=Remaining(rule,p.Completed);
                    }
                    if (!includeGoals && liveRight==null && mind.Goals?.Any(g=>Matches(g.Rule,rule.ActionId,target.TargetId))==true) continue;
                    if (target.Available < rule.Units || (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag))) continue;
                    if (actor.Avoid is { } avoid && avoid.Until > tick && avoid.TargetId == target.TargetId &&
                        avoid.ActionId == rule.ActionId && avoid.Version == rule.Version) continue;
                    if (IsSuppressed(mind, rule.ActionId, rule.Version, target.TargetId)) continue;
                    if (!rule.Effects.All(e => actor.Levels.Any(l => l.NeedId == e.NeedId))) continue;
                    yield return new(route, target, rule, liveRight?.Family);
                }
            }
        }
    }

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
            var stageState = ApplyDeltaToLevel(actor.ActorId, level, middle, a?.Delta ?? 0, clampUnderflow: false, out _);
            if (stageState == null) return 0;
            var finalState = ApplyDeltaToLevel(actor.ActorId, stageState, end, b?.Delta ?? 0, clampUnderflow: false, out _);
            if (finalState == null) return 0;
            long before = rule.Capacity - Level(actor.ActorId, level, tick);
            long after = Math.Max(0, Math.Max(0, before - (a?.Delta ?? 0)) - (b?.Delta ?? 0));
            value += ScaleNeedUtility(actor.ActorId, level.NeedId, rule.Weight * (before * before - after * after));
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

    private Plan? Search(Mind mind, Participant actor, IEnumerable<Option> options, Dictionary<string, Sighting> known,
        bool hazardActive = false, long hereHazardScore = 0) =>
        Search(mind, actor, options, known, null, hazardActive, hereHazardScore).Best;

    // The best plan, and the best one they may start now. If those differ, the best one waits for a later commitment.
    private (Plan? Best, Plan? Now) Search(Mind mind, Participant actor, IEnumerable<Option> options, Dictionary<string, Sighting> known,
        Func<List<Appointment>>? later, bool hazardActive, long hereHazardScore)
    {
        Plan? best = null;
        var found = later == null ? null : new List<(Option First, Option? Second, long Arrival, long Gain, int Walk)>();
        int walk = 0;
        // Of plans worth the same, the one with less to walk wins. A dislike can press several of them down to the lowest value.
        void Consider(Option first, long gain, int distance, string? followUp = null)
        {
            if (gain <= 0 || gain < best?.Value || gain == best?.Value && distance >= walk) return;
            (best, walk) = (new(first, gain, followUp), distance);
        }
        // Direct scoring visits every known candidate. Bound only the more expensive pair expansion.
        var beam = new List<Option>(32);
        foreach (var option in options)
        {
            long arrival = tick + option.Route.Distance;
            if (arrival + option.Rule.Duration > MaxTick) continue;
            if (beam.Count < 32) beam.Add(option);
            long gain = Expected(mind, option, Score(actor, option.Rule, arrival, option.Route.Distance, option.FamilyOverride));
            if (hazardActive && !HazardAllows(option.Route.Place, gain, known, hereHazardScore)) continue;
            if (gain > 0) found?.Add((option, null, arrival, gain, option.Route.Distance));
            Consider(option, gain, option.Route.Distance);
        }
        // Consider enabling actions even when the first step alone has negative utility.
        foreach (var first in beam)
        {
            Dictionary<string, int>? onward = null;
            foreach (var second in beam)
            {
                if (!second.Rule.Effects.Any(b => b.Delta < 0 &&
                    first.Rule.Effects.Any(a => a.Delta > 0 && a.NeedId == b.NeedId))) continue;
                onward ??= Routes(first.Route.Place, known,mind.Profile.ActorId).ToDictionary(p => p.Place, p => p.Distance);
                if (!onward.TryGetValue(second.Route.Place, out int distance)) continue;
                long due = tick + first.Route.Distance + first.Rule.Duration + distance + second.Rule.Duration;
                // A viable direct action doesn't need this extra preparation.
                if (!second.Rule.Effects.Any(b => b.Delta < 0 &&
                    Level(actor.ActorId, actor.Levels.First(l => l.NeedId == b.NeedId), due) + b.Delta < 0)) continue;
                long joint = Project(actor, first, second, distance);
                if (joint > 0)
                {
                    if ((first.FamilyOverride ?? first.Rule.Family) is string f1)
                    {
                        int bps1 = FamilyPreferenceBps(mind.Profile.ActorId, f1, tick);
                        if (bps1 != 10_000) joint = Math.Max(1L, (long)((System.Numerics.BigInteger)joint * bps1 / 10_000));
                    }
                    if ((second.FamilyOverride ?? second.Rule.Family) is string f2)
                    {
                        int bps2 = FamilyPreferenceBps(mind.Profile.ActorId, f2, tick);
                        if (bps2 != 10_000) joint = Math.Max(1L, (long)((System.Numerics.BigInteger)joint * bps2 / 10_000));
                    }
                }
                long gain = Expected(mind, first, Expected(mind, second, joint));
                if (hazardActive && (!HazardAllows(first.Route.Place, gain, known, hereHazardScore) ||
                    !HazardAllows(second.Route.Place, gain, known, hereHazardScore))) continue;
                if (gain > 0) found?.Add((first, second, due - second.Rule.Duration, gain, first.Route.Distance + distance));
                Consider(first, gain, first.Route.Distance + distance, second.Rule.ActionId);
            }
        }
        if (best == null || found == null) return (best, best);
        var ahead = later!();
        if (ahead.All(a => a.Value <= best.Value)) return (best, best);
        // The most valuable first, and the one with less to walk of those worth the same. So the first one that may start is the best.
        foreach (var (first, second, arrival, gain, _) in found.OrderByDescending(f => f.Gain).ThenBy(f => f.Walk))
        {
            var last = second ?? first;
            if (!MayStart(ahead, gain, last.Route.Place, arrival, last.Rule.Duration, second == null ? first.Rule.Effects : [.. first.Rule.Effects, .. second.Rule.Effects], known, actor)) continue;
            var now = new Plan(first, gain, second?.Rule.ActionId);
            return gain == best.Value ? (now, now) : (best, now);
        }
        return (best, null);
    }

    private Dictionary<string, Sighting> BuildPlanningKnown(Mind mind)
    {
        var known = mind.Sightings.ToDictionary(s => s.SiteId, StringComparer.Ordinal);
        if (mind.LastResult is { Kind: "blocked", Step: { } blocked } last && last.Tick == tick &&
            known.TryGetValue(mind.Place, out var here))
        {
            known[mind.Place] = here with { Exits = here.Exits.Where(x => x != blocked.Destination).ToArray() };
        }
        return known;
    }

    private bool HasDefinedReliefForNeed(string needId, Participant actor, ActorIdentity identity)
    {
        foreach (var rule in actions.Values)
        {
            if (rule.Discretionary == true) continue;
            if (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag)) continue;
            if (rule.AgreementOnly == true && agreements.Count == 0) continue;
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

    private Route? NextExplorableRoute(string id, List<Route> routes, Dictionary<string, Sighting> known, bool hazardActive, Func<Route, bool>? also = null)
    {
        bool Open(Route r) => !known.ContainsKey(r.Place) && (!hazardActive || SafeToExplore(r.Place, known)) && also?.Invoke(r) != false;
        return routes.FirstOrDefault(r => Open(r) && society?.Avoid(id, r.Place, tick) != true) ?? routes.FirstOrDefault(Open);
    }

    // Where someone looks around for the sake of a need. They only go where they can still be on time for every later
    // commitment that is worth more than the need, less the way (#425).
    private Route? ExploreInTime(Mind mind, Dictionary<string, Sighting> known, List<Route> routes, List<Appointment> later, long need, bool hazardActive) =>
        NextExplorableRoute(mind.Profile.ActorId, routes, known, hazardActive, r => later.All(a => a.Value <= need - r.Distance || LeavesTimeFor(a, r, known)));

    // Everything they start leaves time for every later commitment that is worth more (#427). With two steps, that's the end
    // of the second. What helps a need at 0 doesn't wait, for the same reason as exploring.
    private bool MayStart(List<Appointment>? later, long value, string place, long arrival, int duration, NeedEffect[] effects, Dictionary<string, Sighting> known, Participant actor) =>
        later == null || later.All(a => a.Value <= value || LeavesTimeFor(a, place, arrival, known, duration)) || HelpsAtZero(actor, effects);

    private bool HelpsAtZero(Participant actor, NeedEffect[] effects) =>
        effects.Any(e => e.Delta > 0 && actor.Levels.Any(l => l.NeedId == e.NeedId && Level(actor.ActorId, l, tick) == 0));

    private (Plan? Best, Plan? Now) PlanForNeeds(Mind mind, Participant actor, ActorIdentity identity, Dictionary<string, Sighting> known,
        List<Route> routes, Func<List<Appointment>> later, bool hazardActive, long hereHazardScore) =>
        Search(mind, actor, Options(mind, identity, known, routes, includeRights: agreements.Count > 0), known, mind.Goals == null ? null : later, hazardActive, hereHazardScore);

    // What the best thing for a need is worth while it waits for a later commitment, otherwise 0. An order or a return worth
    // less waits as well, so it's no reason to get up either.
    private long WaitingNeed(Mind mind, Participant actor, ActorIdentity identity, Dictionary<string, Sighting> known,
        List<Route> routes, bool hazardActive, long hereHazardScore)
    {
        if (mind.Goals == null || !(actor.Levels.Any(l => Level(mind.Profile.ActorId, l, tick) * 100 < needs[l.NeedId].Capacity * mind.Profile.Threshold)
            || HasActiveNeedWatchBelow(mind, actor, tick))) return 0;
        var (best, now) = PlanForNeeds(mind, actor, identity, known, routes,
            () => Ahead(mind, actor, identity, known, routes, hazardActive, hereHazardScore), hazardActive, hereHazardScore);
        return ReferenceEquals(best, now) ? 0 : best!.Value;
    }

    // Whether there is an unseen place they'd go to now, for a need or for an open commitment they know no place for.
    // A later commitment worth more can rule out all of them. Then it's no reason to get up, or to stay up. Someone with an
    // order in hand works on that instead, and waits if they can't, unless they've handed it in.
    private bool WouldExplore(Mind mind, Participant actor, ActorIdentity identity, Dictionary<string, Sighting> known,
        List<Route> routes, Func<List<Appointment>> later, bool hazardActive, long hereHazardScore)
    {
        string id = mind.Profile.ActorId;
        bool assigned = carrying.TryGetValue(id, out var key);
        if (NextExplorableRoute(id, routes, known, hazardActive) == null) return false;
        if (!hazardActive && assigned && batches[key!].Deposit == null) return FindWork(mind, batches[key!], identity, known, routes, out _) != null;
        return FindUncoveredNeedExploration(mind, actor, identity, known, routes, null, later, hazardActive, hereHazardScore, 0,
                out _, out _, out _, out bool nothingLeft) ||
            nothingLeft || ExploreInTime(mind, known, routes, later(), 0, hazardActive) != null ||
            !assigned && FindPlaceSearch(mind, actor, identity, known, routes, 0, later, hazardActive, hereHazardScore) != null;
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
        ActionRule? told = null)
    {
        nothingLeft = false;
        exploreScore = 0;
        exploreNeedId = null;
        string id = mind.Profile.ActorId;
        exploreRoute = NextExplorableRoute(id, routes, known, hazardActive);
        if (exploreRoute == null) return false;

        var coveredNeeds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var opt in Options(mind, identity, known, routes, includeRights: agreements.Count > 0))
        {
            long s = Score(actor, opt.Rule, tick + opt.Route.Distance, opt.Route.Distance, opt.FamilyOverride);
            if (s <= 0) continue;
            if (hazardActive && !HazardAllows(opt.Route.Place, s, known, hereHazardScore)) continue;
            foreach (var e in opt.Rule.Effects)
                if (e.Delta > 0)
                    coveredNeeds.Add(e.NeedId);
        }
        if (plan != null)
        {
            foreach (var e in plan.First.Rule.Effects)
                if (e.Delta > 0)
                    coveredNeeds.Add(e.NeedId);
            if (plan.FollowUp != null && actions.TryGetValue(plan.FollowUp, out var followRule))
            {
                foreach (var e in followRule.Effects)
                    if (e.Delta > 0)
                        coveredNeeds.Add(e.NeedId);
            }
        }
        if (told != null)
            foreach (var e in told.Effects)
                if (e.Delta > 0)
                    coveredNeeds.Add(e.NeedId);
        if (sustainedRulesByVersion.Count > 0)
            AddSustainedCoveredNeeds(mind, actor, identity, known, routes, hazardActive, hereHazardScore, coveredNeeds);

        long bestScore = 0;
        string? bestNeed = null;
        foreach (var l in actor.Levels)
        {
            if (coveredNeeds.Contains(l.NeedId)) continue;
            var nRule = needs[l.NeedId];
            int level = Level(id, l, tick);
            bool belowNeed = (long)level * 100L < (long)nRule.Capacity * mind.Profile.Threshold || level < WatchBelow(mind, l.NeedId, tick);
            if (!belowNeed) continue;
            if (!HasDefinedReliefForNeed(l.NeedId, actor, identity)) continue;
            nothingLeft |= level == 0;
            long missing = Math.Max(0, nRule.Capacity - level);
            long score = ScaleNeedUtility(id, l.NeedId, (long)nRule.Weight * missing * missing) - exploreRoute.Distance;
            if (score > 0 && (bestNeed == null || score > bestScore || (score == bestScore && string.CompareOrdinal(l.NeedId, bestNeed) < 0)))
            {
                bestScore = score;
                bestNeed = l.NeedId;
            }
        }
        if (bestNeed == null) return false;
        int nearest = exploreRoute.Distance;
        // A need at 0 doesn't wait. If commitments come up so often that the way never fits in between, it would stay at 0 for good.
        if (!nothingLeft)
            exploreRoute = ExploreInTime(mind, known, routes, later(), bestScore + nearest, hazardActive);
        if (exploreRoute == null) return false;
        bestScore -= exploreRoute.Distance - nearest;
        if (bestScore <= 0) return false;
        if (hazardActive && hereSeverity > 0 && !HazardAllows(exploreRoute.Place, bestScore, known, hereHazardScore))
            return false;

        exploreScore = bestScore;
        exploreNeedId = bestNeed;
        return true;
    }

    private Mind Think(Mind previous, string? context, ActorIdentities directory, PersonalMemory? memory)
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
        if (society != null)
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
                    SocialExchangeDelta?.Invoke(tick, exchange.Speaker, exchange.Listener, mind.Place, exchange.ExchangeKind, exchange.SubjectId);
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
            if (!hazardActive && mind.Shelter != null)
                mind = mind with { Shelter = null };
            else if (hazardActive)
            {
                hereSeverity = PerceivedHazardSeverity(mind.Place, known, out hereHazard);
                hereHazardScore = HazardScore(hereSeverity);
                if (hereSeverity == 0 && (sites[mind.Place].Sheltered == true || mind.Shelter != null))
                {
                    var domOut = DominantEffectiveHazard();
                    mind = mind with
                    {
                        Shelter = domOut != null
                            ? new(domOut.ConditionId, domOut.Revision, "sheltered", mind.Place, null, CurrentMapRevision)
                            : null
                    };
                }
            }
        }
        string[]? decisiveTraits = null;
        if (Traits != null && Traits.ActorHasTraits(id))
        {
            var evalActor = MaterializeParticipantSnapshot(actor, tick);
            var actorTraitIds = Traits.ActorTraitIds(id);
            var savedDiscDelta = DiscretionaryDelta;
            try
            {
                DiscretionaryDelta = null;
                SelectAndMaybeCommit(mind, evalActor, identity, directory, known, routes, context, memory,
                    hazardActive, hereHazard, hereSeverity, hereHazardScore, dryRun: true, decisiveTraits: null, out var realKey);
                traitCfActor = id;
                traitCfIgnoreAll = true;
                traitCfIgnoreSingle = null;
                SelectAndMaybeCommit(mind, evalActor, identity, directory, known, routes, context, memory,
                    hazardActive, hereHazard, hereSeverity, hereHazardScore, dryRun: true, decisiveTraits: null, out var noTraitsKey);
                if (noTraitsKey != realKey)
                {
                    traitCfIgnoreAll = false;
                    var decisive = new List<string>(actorTraitIds.Length);
                    foreach (string tid in actorTraitIds)
                    {
                        traitCfIgnoreSingle = tid;
                        SelectAndMaybeCommit(mind, evalActor, identity, directory, known, routes, context, memory,
                            hazardActive, hereHazard, hereSeverity, hereHazardScore, dryRun: true, decisiveTraits: null, out var singleKey);
                        if (singleKey != realKey)
                            decisive.Add(tid);
                    }
                    decisiveTraits = decisive.Count > 0 ? [.. decisive] : actorTraitIds;
                }
            }
            finally
            {
                traitCfActor = null;
                traitCfIgnoreAll = false;
                traitCfIgnoreSingle = null;
                DiscretionaryDelta = savedDiscDelta;
            }
        }
        return SelectAndMaybeCommit(mind, actor, identity, directory, known, routes, context, memory,
            hazardActive, hereHazard, hereSeverity, hereHazardScore, dryRun: false, decisiveTraits: decisiveTraits, out _);
    }

    private readonly record struct AutonomyChoiceKey(
        string Kind,
        string? ActionId,
        int Version,
        string? TargetId,
        string? SiteId,
        string? RefId);

    private Mind SelectAndMaybeCommit(
        Mind mind,
        Participant actor,
        ActorIdentity identity,
        ActorIdentities directory,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        string? context,
        PersonalMemory? memory,
        bool hazardActive,
        HazardRecord? hereHazard,
        int hereSeverity,
        long hereHazardScore,
        bool dryRun,
        string[]? decisiveTraits,
        out AutonomyChoiceKey choiceKey)
    {
        ChoiceReason? WithTraits(ChoiceReason? reason) =>
            decisiveTraits == null ? reason : (reason ?? new(tick, "need")) with { TraitIds = decisiveTraits };

        string id = mind.Profile.ActorId;
        bool wants = actor.Levels.Any(l => Level(id, l, tick) * 100 < needs[l.NeedId].Capacity * mind.Profile.Threshold)
            || HasActiveNeedWatchBelow(mind, actor, tick);
        List<Appointment>? later = null;
        List<Appointment> Later() => later ??= Ahead(mind, actor, identity, known, routes, hazardActive, hereHazardScore);
        var (bestForNeeds, plan) = wants ? PlanForNeeds(mind, actor, identity, known, routes, Later, hazardActive, hereHazardScore) : default;
        // The best thing for a need can wait for a commitment. Whatever doesn't leave time for that itself still has to be worth more than what waits.
        long waiting = ReferenceEquals(bestForNeeds, plan) ? 0 : bestForNeeds!.Value;
        if (Planner!=null)
        {
            var project=Planner.Goal(id);
            bool active=Outstanding(actor,project);
            if (wants || active || project?.Rivals!=null)
                plan=Extend(ref mind,actor,identity,known,routes,plan,Later);
            if (hazardActive && plan != null && !HazardAllows(plan.First.Route.Place, plan.Value, known, hereHazardScore))
                plan = null;
            wants|=active;
        }
        if (mind.Goals!=null)
        {
            var options=Options(mind,identity,known,routes,true);
            plan=Arbitrate(ref mind,actor,options,plan,known,hazardActive,hereHazardScore,identity,Later);
        }
        Route? carryingRoute=null;
        long depart=MaxTick;
        var assetPlan = HasBorrowedAsset(id)
            ? PlanDueAssetReturn(mind, directory, known, routes, hazardActive, hereHazardScore)
            : default;
        var assetOffer = assetPlan.Offer;
        var rawAssetOffer = assetOffer;
        if (assetOffer != null && (plan != null || waiting > 0) && assetOffer.Score <= Math.Max(plan?.Value ?? 0, waiting))
            assetOffer = null;
        long assetValue = assetOffer?.Score ?? 0;

        HashSet<string>? blockedOrderNeeds = null;
        long orderScore = 0;
        bool orderActionable = false;
        bool orderPreemptsSus = false;
        bool checkedSus = false;
        SustainedCandidate? bestSus = null;
        bool IsSustainedSuppressed(SustainedCandidate candidate) =>
            orderPreemptsSus ||
            (mind.Choice?.Reason == "commitment" && plan != null &&
             mind.Choice.GoalId is string cgId &&
             mind.Goals?.FirstOrDefault(g => g.Rule.GoalId == cgId)?.Rule is { } cgRule &&
             cgRule.Importance >= candidate.Rule.Importance) ||
            (wants && plan == null && waiting == 0 && FindDueSustainedObligation(mind, candidate.Rule.Importance, identity) != null &&
             WouldExplore(mind, actor, identity, known, routes, Later, hazardActive, hereHazardScore)) ||
            (Planner != null && mind.Goals != null &&
             FindActionableSustainedObligation(mind, actor, identity, known, routes, candidate.Rule.Importance, hazardActive, hereHazardScore) != null) ||
            (rawAssetOffer != null && rawAssetOffer.Score > waiting && rawAssetOffer.Asset.ActiveLoan is { } susLoan &&
             (susLoan.Importance >= candidate.Rule.Importance || susLoan.DueTick <= tick));

        ShortageTicketState? simulatedShortage = null;
        if (shortages.Count>0)
        {
            if (!dryRun) RefreshShortagePool(directory);
            if (!carrying.ContainsKey(id))
            {
                long shortageFloor = Math.Max(Math.Max(plan?.Value ?? 0, waiting), assetValue);
                if (sustainedRulesByVersion.Count > 0)
                {
                    bestSus = BestSustainedCandidate(mind, actor, identity, known, routes, hazardActive, hereHazardScore, null);
                    checkedSus = true;
                    if (bestSus != null && IsSustainedSuppressed(bestSus))
                        bestSus = null;
                    if (bestSus != null && bestSus.Score > shortageFloor)
                        shortageFloor = bestSus.Score;
                }
                if (dryRun)
                    simulatedShortage = PeekAutonomousShortage(mind, identity, shortageFloor, known, hazardActive, hereHazardScore);
                else
                    TryClaimAutonomousShortage(mind,identity,shortageFloor,known,hazardActive,hereHazardScore);
            }
        }

        bool thinking = Planner?.Goal(id)?.Rivals != null && mind.Search?.Cursor != null;
        // An open commitment or a right they chose, or a goal of their own. They don't explore for a need instead.
        bool Protected() => (mind.Choice?.Tick == tick && mind.Choice.Reason is "commitment" or "right")
            || plan?.First.Rule.AgreementOnly == true
            || (Planner != null && plan != null && Outstanding(actor, Planner.Goal(id)));
        // If nothing they know of helps a need, they would explore for it. That can be worth more than a search or a lead.
        // It's 0 if they wouldn't do it now: in danger they would rather take shelter, unless there's something else to do.
        // If they have been told where to do something about a need, that's a better chance than looking around.
        long Unmet(bool idle, bool kept, ActionRule? told = null) => wants && assetOffer == null && !thinking && !kept && (plan != null || bestSus != null || idle && hereSeverity == 0) &&
            FindUncoveredNeedExploration(mind, actor, identity, known, routes, plan, Later,
                hazardActive, hereHazardScore, hereSeverity, out _, out long worth, out _, out _, told) ? worth : 0;
        bool assigned = carrying.TryGetValue(id, out var key) || simulatedShortage != null;
        if (assigned)
        {
            BatchState b = simulatedShortage != null
                ? batches[simulatedShortage.Order.OrderId] with { Holder = id }
                : batches[key!];
            if (simulatedShortage != null) key = simulatedShortage.Order.OrderId;
            long bDeadline=EffectiveDeadline(b);
            var required=new HashSet<string>(StringComparer.Ordinal);
            var choice=FindWork(mind,b,identity,known,routes,out string blocker,shortages:required);
            // Work ends a visit even while it can't start. Otherwise the order interrupts the same visit again and again (#391).
            string workReason=b.ShortageTicketId!=null ? "shortage" : "order";
            if (blocker=="capacityHeld" && b.Deposit==null && assetOffer==null)
            {
                choiceKey = new("capacityHeld", null, 0, key, mind.Place, b.ShortageTicketId);
                if (dryRun) return mind;
                return ClearDiscretionaryForPreemption(mind,workReason) with { Due=tick+1,Priority=Urgency(mind.Profile,tick+1),
                    Choice=WithTraits(new(tick,"capacityHeld",key,bDeadline)) };
            }
            // A costly step can require recovery above the ordinary low-need threshold.
            if (choice==null && plan==null && waiting==0 && required.Count>0)
            {
                blockedOrderNeeds = required;
                plan=Search(mind,actor,Options(mind,identity,known,routes,includeRights:agreements.Count>0).Where(o=>
                    o.Rule.Effects.Any(e=>e.Delta>0 && required.Contains(e.NeedId))),known,hazardActive,hereHazardScore);
            }
            if (assetOffer != null && (plan != null || waiting > 0) && assetOffer.Score <= Math.Max(plan?.Value ?? 0, waiting))
            {
                assetOffer = null;
                assetValue = 0;
            }
            long value = b.ShortageTicketId is string tid && shortages.TryGetValue(tid, out var shortageState)
                ? ShortageOrderScore(mind, identity, shortageState, b.Order.Importance * 100L)
                : b.Order.Importance * 100L;
            if (sustainedRulesByVersion.Count > 0)
            {
                bestSus = BestSustainedCandidate(mind, actor, identity, known, routes, hazardActive, hereHazardScore, blockedOrderNeeds);
                checkedSus = true;
            }
            if (choice != null && (!hazardActive || HazardAllows(choice.Path.Place, value, known, hereHazardScore)) &&
                bestSus != null && b.Order.Importance >= bestSus.Rule.Importance && value > waiting)
            {
                orderPreemptsSus = true;
            }
            if (bestSus != null && IsSustainedSuppressed(bestSus))
                bestSus = null;
            // Compare before starting work. Investigating reserves neither the operation
            // nor the rumored target. TripToken binds the actual cargo across the detour.
            long threshold=Math.Max(Math.Max(Math.Max(Math.Max(plan?.Value??0, waiting), assetValue), choice==null ? 0 : value), bestSus?.Score ?? 0);
            bool works=choice!=null && value>Math.Max(Math.Max(plan?.Value??0, waiting), assetValue) &&
                (!hazardActive || HazardAllows(choice.Path.Place,value,known,hereHazardScore));
            bool kept=Protected();
            if (mind.Directions!=null &&
                Investigate(ref mind,identity,actor,known,routes,threshold,ref depart,choice?.Path ?? bestSus?.Route,hazardActive,hereHazardScore,Later,
                    told => works ? 0 : Unmet(waiting==0 && (hazardActive || b.Deposit!=null), kept, told)) is {} lead)
            {
                carryingRoute=lead;
                plan=null;
                bestSus=null;
            }
            else if (works && choice!=null)
            {
                // A higher-valued lead may have a later opening but an earlier last departure.
                // Do not start a non-interruptible step across that departure.
                if (depart<MaxTick && (choice.Path.Distance>0 || depart<tick+(choice.Op?.Duration??1)))
                {
                    long wakeAt=depart;
                    if (b.ShortageTicketId is string depTid && shortages.TryGetValue(depTid,out var depTicket) &&
                        IsUntouchedShortageBatch(b,depTicket.Order,mind))
                    {
                        long depDeadline=EffectiveShortageDeadline(depTicket);
                        if (depDeadline>tick) wakeAt=Math.Min(wakeAt,depDeadline);
                        if (depTicket.ClaimExpiresAt is long exp && exp>tick) wakeAt=Math.Min(wakeAt,exp);
                    }
                    choiceKey = new("awaitDeparture", choice.Op?.Id, b.Order.Version, key, choice.Path.Place, b.ShortageTicketId);
                    if (dryRun) return mind;
                    return ClearDiscretionaryForPreemption(mind,workReason) with { Due=wakeAt,Priority=Urgency(mind.Profile,wakeAt),
                        Choice=WithTraits(new(tick,"awaitDeparture",key,depart)) };
                }
                orderScore = value;
                orderActionable = true;
                if (bestSus == null || bestSus.Score <= value || b.Order.Importance >= bestSus.Rule.Importance)
                {
                    bestSus = null;
                    mind=mind with { Choice=WithTraits(new(tick,"order",key,bDeadline,value)),
                        Shelter=hazardActive && hereSeverity>0 ? null : mind.Shelter };
                    if (choice.Path.Distance==0)
                    {
                        choiceKey = new("work", choice.Op?.Id, b.Order.Version, key, choice.Path.Place, b.ShortageTicketId);
                        if (dryRun) return mind;
                        return BeginWork(ClearDiscretionaryForPreemption(mind,workReason),b,choice,identity,hereHazard,memory,decisiveTraits);
                    }
                    carryingRoute=choice.Path;
                    plan=null;
                }
            }
            else if (plan!=null && mind.Goals==null && assetOffer==null)
                mind=mind with { Choice=new(tick,"need",Value:plan.Value) };
            else if (!hazardActive && plan==null && waiting==0 && b.Deposit==null && assetOffer==null && bestSus == null)
            {
                choiceKey = new("orderBlocker", null, 0, key, mind.Place, blocker);
                if (dryRun) return mind;
                return ClearDiscretionaryForPreemption(mind,workReason) with { Due=tick+1,Priority=Urgency(mind.Profile,tick+1),
                    Choice=WithTraits(new(tick,blocker,key,bDeadline)) };
            }
        }
        if (!checkedSus && sustainedRulesByVersion.Count > 0)
        {
            bestSus = BestSustainedCandidate(mind, actor, identity, known, routes, hazardActive, hereHazardScore, blockedOrderNeeds);
            if (bestSus != null && IsSustainedSuppressed(bestSus))
                bestSus = null;
        }
        long topCompetitor = Math.Max(plan?.Value ?? 0, Math.Max(assetValue, orderActionable ? orderScore : 0));
        if (bestSus != null && (bestSus.Score <= topCompetitor || bestSus.Score <= waiting && !HelpsAtZero(actor, bestSus.Rule.EffectsPerInterval)))
            bestSus = null;
        long rival = Math.Max(Math.Max(plan?.Value??0, assetValue), bestSus?.Score ?? 0);
        var search = assigned || thinking ? null
            : FindPlaceSearch(mind,actor,identity,known,routes,rival,Later,hazardActive,hereHazardScore);
        bool commitmentProtected = Protected();
        if (search != null && Unmet(true, commitmentProtected) >= search.Value)
            search = null;
        string? searchGoalId = null;
        Route? trip = assigned || carryingRoute!=null || mind.Directions==null ? null
            : Investigate(ref mind,identity,actor,known,routes,search?.Value ?? rival,ref depart,assetOffer?.Path ?? bestSus?.Route,hazardActive,hereHazardScore,Later,told => Unmet(true, commitmentProtected, told));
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
        Route? exploreOverrideRoute = null;
        string? exploreNeedId = null;
        bool canConsiderUncoveredExplore = wants && carryingRoute == null && assetOffer == null && !orderActionable &&
            !thinking && !commitmentProtected;
        if (canConsiderUncoveredExplore && (bestSus != null || plan != null) &&
            FindUncoveredNeedExploration(mind, actor, identity, known, routes, plan, Later,
                hazardActive, hereHazardScore, hereSeverity,
                out var uncRoute, out long uncScore, out string? uncNeed, out _) &&
            uncScore > Math.Max(plan?.Value ?? 0, bestSus?.Score ?? 0))
        {
            bestSus = null;
            plan = null;
            exploreOverrideRoute = uncRoute;
            exploreNeedId = uncNeed;
        }
        if (bestSus != null)
        {
            plan = null;
            assetOffer = null;
            carryingRoute = null;
            if (bestSus.Route.Distance == 0)
            {
                choiceKey = new("sustained", null, 0, bestSus.Rule.ActivityId, bestSus.Route.Place, null);
                if (dryRun) return mind;
                return BeginSustainedStart(mind, bestSus, decisiveTraits);
            }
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
                mind = mind with { Shelter = null };
            if (assetOffer.Immediate)
            {
                choiceKey = new("returnAsset", null, 0, assetOffer.AssetId, assetOffer.Path.Place, null);
                if (dryRun) return mind;
                return BeginAssetReturn(mind, assetOffer, directory, hereHazard, memory, decisiveTraits);
            }
            carryingRoute = assetOffer.Path;
            plan = null;
            mind = mind with { Choice = new(tick, "returnAsset", assetOffer.AssetId, assetOffer.Asset.ActiveLoan!.DueTick, assetOffer.Score) };
        }
        bool blockedForShelter = false;
        Route? route = carryingRoute ?? plan?.First.Route ?? exploreOverrideRoute;
        if (hazardActive && route == null)
        {
            if (hereSeverity > 0)
            {
                var shelterPlan = TryPlanShelter(mind, known, routes, hereHazard!, hereHazardScore, context, memory);
                if (shelterPlan.Step != null)
                {
                    choiceKey = new("shelter", null, 0, hereHazard!.ConditionId, shelterPlan.Step.Destination, null);
                    if (dryRun) return shelterPlan;
                    shelterPlan = ClearDiscretionaryForPreemption(shelterPlan, "hazard");
                    return decisiveTraits == null ? shelterPlan : shelterPlan with { Choice = WithTraits(shelterPlan.Choice) };
                }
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
        if (!assigned && carryingRoute==null && !blockedForShelter && Coordinator != null &&
            (dryRun ? Coordinator.WouldTryOrganize(mind, plan == null && waiting == 0 && exploreOverrideRoute == null)
                    : Coordinator.TryOrganize(mind, plan == null && waiting == 0 && exploreOverrideRoute == null)))
        {
            choiceKey = new("shared", null, 0, null, mind.Place, null);
            if (dryRun) return mind;
            var organized = ClearDiscretionaryForPreemption(mind, "shared") with { Due = tick + 1, Priority = Urgency(mind.Profile, tick + 1) };
            return decisiveTraits == null ? organized : organized with { Choice = WithTraits(organized.Choice) };
        }
        // With an order in hand they wait where they are.
        bool staysPut = assigned && waiting > 0;
        if (route == null && wants && !thinking && !blockedForShelter && !staysPut)
        {
            if (FindUncoveredNeedExploration(mind, actor, identity, known, routes, null, Later,
                    hazardActive, hereHazardScore, hereSeverity,
                    out var uncFallbackRoute, out _, out string? uncFallbackNeed, out bool nothingLeft))
            {
                route = uncFallbackRoute;
                exploreNeedId = uncFallbackNeed;
            }
            else if (waiting == 0)
            {
                // Nothing they know of would help, or not enough to be worth the way. So any commitment is worth more.
                route = nothingLeft ? NextExplorableRoute(id, routes, known, hazardActive) : ExploreInTime(mind, known, routes, Later(), 0, hazardActive);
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
        else if (route == null && plan == null && !thinking && IsDiscretionaryEnabled(mind))
        {
            var (discRoute, discPlan, dwellingMind) = TryPlanDiscretionary(
                mind, actor, identity, known, memory, hazardActive, depart, out mind, out discretionaryWalk, directory);
            if (dwellingMind != null)
            {
                choiceKey = new("dwell", null, 0, dwellingMind.Choice?.GoalId, mind.Place, dwellingMind.Discretionary?.Active?.PeerActorId);
                if (dryRun) return dwellingMind;
                return decisiveTraits == null ? dwellingMind : dwellingMind with { Choice = WithTraits(dwellingMind.Choice) };
            }
            if (discPlan != null) { plan = discPlan; route = discPlan.First.Route; }
            else if (discRoute != null) route = discRoute;
        }
        else if (mind.Discretionary?.Active != null)
        {
            mind = ClearDiscretionaryForPreemption(mind, !IsDiscretionaryEnabled(mind) ? "policy" : "priority");
        }
        if (route == null && plan == null && !thinking && !blockedForShelter)
        {
            if (mind.Place != mind.Profile.Home && !staysPut && (!hazardActive || PerceivedHazardSeverity(mind.Profile.Home, known, out _) == 0))
                route = routes.FirstOrDefault(r => r.Place == mind.Profile.Home);
            // They can be far from home, or close to where they have to be next. Going home first could make them late.
            if (!assigned || staysPut)
            {
                if (route != null && Later().Any(a => !CanGoHome(a, route, known))) route = null;
                if (route == null)
                    foreach (var a in Later().OrderByDescending(a => a.Value))
                    {
                        long leave = LeaveAt(a, mind.Place, a.Route.Distance, mind.Profile.Home);
                        if (leave > tick)
                        {
                            if (leave < a.Start) depart = Math.Min(depart, leave);
                            continue;
                        }
                        // At a dangerous place on the way they would look for shelter again. So they only go through there when it's time to work.
                        if (hazardActive && a.Route.First != a.Route.Place && PerceivedHazardSeverity(a.Route.First, known, out _) > 0) continue;
                        // One that starts sooner must not make them miss one worth more.
                        if (Later().Any(b => b.Value > a.Value && b.Rule.GoalId != a.Rule.GoalId && !LeavesTimeFor(b, a.Route, known, actions[a.Rule.ActionId].Duration))) continue;
                        carryingRoute = route = a.Route;
                        mind = mind with { Choice = new(tick, "investigate", a.Rule.GoalId, Math.Min(a.Start + a.Rule.End - a.Rule.Start, GoalHorizonEnd(a.Rule)), a.Value) };
                        break;
                    }
            }
        }
        if (route is { Distance: > 0 } && tick <= MaxTick-Travel(known[mind.Place],route.First))
        {
            if (mind.Shelter != null)
                mind = mind with { Shelter = null };
            string purpose = discretionaryWalk ? "discretionary"
                : searchGoalId != null ? "explore"
                : plan != null || carryingRoute != null ? "seek"
                : exploreNeedId != null ? "explore"
                : route.Place == mind.Profile.Home ? "return"
                : "explore";
            string? walkRef = discretionaryWalk ? mind.Discretionary?.Active?.Kind : (exploreNeedId ?? searchGoalId ?? key);
            choiceKey = new("walk:" + purpose, plan?.First.Rule.ActionId, plan?.First.Rule.Version ?? 0, plan?.First.Target.TargetId, route.Place, walkRef);
            if (dryRun) return mind;
            if (decisiveTraits != null)
                mind = mind with { Choice = (mind.Choice?.Tick == tick ? mind.Choice : new(tick, purpose, exploreNeedId ?? searchGoalId)) with { TraitIds = decisiveTraits } };
            var walk = new PendingStep("", purpose, route.First, tick + Travel(known[mind.Place],route.First), plan?.First.Target.TargetId,
                NextAction: plan?.First.Rule.ActionId, ContextId: context) { MapRevision=CurrentMapRevision==0?null:CurrentMapRevision,
                    TravelTicks=Journey(id)==null?null:Travel(known[mind.Place],route.First),
                    JourneyProof=Journey(id)?.Proof, Cargo=Cargo(id),
                    Attribution=BuildWalkAttribution(mind,actor,purpose,route,discretionaryWalk,
                        mind.Choice?.Reason=="order" && mind.Choice.Tick==tick ? key : null,
                        mind.Choice?.Reason=="returnAsset" && mind.Choice.Tick==tick ? assetOffer : null,
                        mind.Choice?.Reason=="sustainedSeek" && mind.Choice.Tick==tick ? bestSus : null,
                        plan,RelevantWalkHazard(hereHazard,hereSeverity,route.Place,known),memory,identity,exploreNeedId,searchGoalId,decisiveTraits) };
            walk = walk with { Token = TripToken(mind, walk) };
            return mind with { Step = walk, Due = walk.DueTick, Priority = 0 };
        }
        if (plan != null)
        {
            if (hazardActive && hereSeverity > 0)
                mind = mind with { Shelter = null };
            var rule = plan.First.Rule;
            string target = plan.First.Target.TargetId;
            int? setting = TrialSetting(mind, rule.ResourceId);
            long due = tick + rule.Duration;
            choiceKey = new("act", rule.ActionId, rule.Version, target, mind.Place, mind.Choice?.GoalId);
            if (dryRun) return mind;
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
            var intent = new Intent("", rule.ActionId, rule.Version, target, rule.Units, due, plan.Value)
                { MapRevision=CurrentMapRevision==0?null:CurrentMapRevision };
            if (rule.Divisible==true)
                intent=intent with { CanInterrupt=!laws.ContainsKey(rule.ResourceId) &&
                    !(mind.Goals?.Any(g=>Matches(g.Rule,rule.ActionId,target) && Fits(g,tick,due,identity) && !g.Rule.Interruptible)??false) };
            if (mind.Progress is { State:"ready" } p && p.ActionId==rule.ActionId && p.TargetId==target)
            {
                intent=intent with { Offset=p.Completed };
                mind=mind with { Progress=Transition(id,p,"resuming") };
            }
            var decision = CommitChoice(actor, (actor.Last?.Turn ?? 0) + 1, tick, input, intent, decisiveTraits);
            if (decisiveTraits != null)
                mind = mind with { Choice = (mind.Choice?.Tick == tick ? mind.Choice : new(tick, "need", rule.ActionId, due, plan.Value)) with { TraitIds = decisiveTraits } };
            var step = new PendingStep(decision.Intent!.IntentId, setting == null ? "act" : "test", mind.Place,
                due, target, rule.ActionId, setting, plan.FollowUp)
            {
                MapRevision=CurrentMapRevision==0?null:CurrentMapRevision,
                RightProposalId=rightProposalId,
                RightId=rightId,
                Attribution=BuildPlanAttribution(mind,actor,rule,target,rightProposalId,rightId,hereHazard,memory,decisiveTraits)
            };
            return mind with { Step = step, Due = due, Priority = 0 };
        }

        choiceKey = new("idle", null, 0, null, mind.Place, mind.Choice?.Tick == tick ? mind.Choice.Reason : null);
        if (dryRun) return mind;
        if (decisiveTraits != null)
            mind = mind with { Choice = (mind.Choice?.Tick == tick ? mind.Choice : new(tick, "idle")) with { TraitIds = decisiveTraits } };
        // Sleep until a need will cross its threshold, with a bounded recheck for environmental changes.
        long delay = ComputeSleepDelay(mind, actor, wants, blockedForShelter, depart, identity, directory);
        long nextAssetDue = NextActorAssetDueTick(id);
        if (nextAssetDue > tick && nextAssetDue - tick < delay)
            delay = nextAssetDue - tick;
        long nextSusStart = NextSustainedStartTick(mind, actor, identity, known, tick + delay);
        if (nextSusStart > tick && nextSusStart - tick < delay)
            delay = nextSusStart - tick;
        return mind with { Due = tick + delay, Priority = Urgency(mind.Profile, tick + delay) };
    }
}
