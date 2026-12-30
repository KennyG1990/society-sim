namespace SocietySim.Hosting;

public sealed record DiscretionaryPolicy(
    bool Enabled = false,
    int Cooldown = 4,
    int DwellTicks = 2,
    int SocialWeight = 100,
    int GatheringWeight = 80,
    int SelfMaintenanceWeight = 60,
    int MinPeerTrust = 35,
    int MinPeerAffinity = -10,
    int MaxPeerResentment = 25,
    int MinStockReserve = 0,
    string[]? GatheringTags = null,
    bool AllowExplore = false)
{
    /// <summary>How many percent of their affinity count when somebody decides whom to visit. 50 if left out.</summary>
    public int? AffinityWeight { get; init; }
    /// <summary>How many percent of how it goes between two count when they choose where to go: they'd rather visit somebody who gives way to them, and keep away from places where somebody is to whom they give way. 0 if left out.</summary>
    public int? StandoffWeight { get; init; }
    /// <summary>How much they want to go along with somebody they like who sets off, compared with <see cref="SocialWeight"/>. 0 if left out.</summary>
    public int? CompanyWeight { get; init; }

    public bool Equals(DiscretionaryPolicy? other) =>
        other is not null &&
        Enabled == other.Enabled &&
        Cooldown == other.Cooldown &&
        DwellTicks == other.DwellTicks &&
        SocialWeight == other.SocialWeight &&
        GatheringWeight == other.GatheringWeight &&
        SelfMaintenanceWeight == other.SelfMaintenanceWeight &&
        MinPeerTrust == other.MinPeerTrust &&
        MinPeerAffinity == other.MinPeerAffinity &&
        MaxPeerResentment == other.MaxPeerResentment &&
        MinStockReserve == other.MinStockReserve &&
        AllowExplore == other.AllowExplore &&
        AffinityWeight == other.AffinityWeight &&
        StandoffWeight == other.StandoffWeight &&
        CompanyWeight == other.CompanyWeight &&
        (GatheringTags == null
            ? other.GatheringTags == null
            : other.GatheringTags != null && GatheringTags.SequenceEqual(other.GatheringTags, StringComparer.Ordinal));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Enabled);
        hash.Add(Cooldown);
        hash.Add(DwellTicks);
        hash.Add(SocialWeight);
        hash.Add(GatheringWeight);
        hash.Add(SelfMaintenanceWeight);
        hash.Add(MinPeerTrust);
        hash.Add(MinPeerAffinity);
        hash.Add(MaxPeerResentment);
        hash.Add(MinStockReserve);
        hash.Add(AllowExplore);
        hash.Add(AffinityWeight);
        hash.Add(StandoffWeight);
        hash.Add(CompanyWeight);
        if (GatheringTags != null)
            foreach (var tag in GatheringTags) hash.Add(tag, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

public sealed record DiscretionaryPolicyUpdate(string ActorId, long Revision, DiscretionaryPolicy Policy);
public sealed record DiscretionaryQuery(string? ActorId = null, bool ActiveOnly = false);
public sealed record PeerSighting(string ActorId, string SiteId, long Tick);
public sealed record DiscretionaryPreference(string Kind, string Key, int Wins, int Losses, long LastTick);
public sealed record DiscretionaryIntent(
    string Kind,
    string TargetSiteId,
    long StartedTick,
    long Score,
    string? PeerActorId = null,
    string? ActionId = null,
    string? TargetId = null,
    long? DwellUntil = null)
{
    /// <summary>They have come to a place together. Only for <c>goAlong</c>.</summary>
    public bool? Together { get; init; }
}

public sealed record DiscretionaryState(
    long Revision,
    DiscretionaryPolicy Policy,
    long? LastDiscretionaryTick = null,
    DiscretionaryIntent? Active = null,
    PeerSighting[]? SeenPeers = null,
    DiscretionaryPreference[]? Preferences = null,
    string? LastPreemptReason = null)
{
    public bool Equals(DiscretionaryState? other) =>
        other is not null &&
        Revision == other.Revision &&
        Policy.Equals(other.Policy) &&
        LastDiscretionaryTick == other.LastDiscretionaryTick &&
        Equals(Active, other.Active) &&
        LastPreemptReason == other.LastPreemptReason &&
        (SeenPeers == null ? other.SeenPeers == null : other.SeenPeers != null && SeenPeers.SequenceEqual(other.SeenPeers)) &&
        (Preferences == null ? other.Preferences == null : other.Preferences != null && Preferences.SequenceEqual(other.Preferences));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Revision);
        hash.Add(Policy);
        hash.Add(LastDiscretionaryTick);
        hash.Add(Active);
        hash.Add(LastPreemptReason, StringComparer.Ordinal);
        if (SeenPeers != null) foreach (var s in SeenPeers) hash.Add(s);
        if (Preferences != null) foreach (var p in Preferences) hash.Add(p);
        return hash.ToHashCode();
    }
}

public sealed record DiscretionaryActorView(
    string ActorId,
    string SiteId,
    long Revision,
    DiscretionaryPolicy Policy,
    long? LastDiscretionaryTick,
    DiscretionaryIntent? Active,
    PeerSighting[] SeenPeers,
    DiscretionaryPreference[] Preferences,
    string? LastPreemptReason,
    bool HostInterruptSuggested,
    string? PreemptReason);

public sealed record DiscretionaryStatusView(long Tick, DiscretionaryActorView[] Actors);

public sealed partial class EngineSession
{
    public bool SetDiscretionaryPolicy(DiscretionaryPolicyUpdate input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        return RecordApplied(Decisions.SetDiscretionaryPolicy(input), CurrentMaxTick(), "behavior",
            "discretionaryPolicy", actorId: input.ActorId);
    }

    public DiscretionaryStatusView DiscretionaryStatus(DiscretionaryQuery? query = null) =>
        Decisions.DiscretionaryStatus(query ?? new DiscretionaryQuery(), identities!);
}

internal sealed partial class Behavior
{
    private const int MaxSiteTags = 16;
    private const int MaxSeenPeers = 16;
    private const int MaxDiscretionaryPrefs = 16;
    private const long MaxDiscretionaryScore = 150L;

    private readonly HashSet<string> discretionaryActors = new(StringComparer.Ordinal);
    private Dictionary<string, SortedSet<string>>? occupants;

    internal Action<long, string, string?, string?, string?, string?, long?>? DiscretionaryDelta { get; set; }
    internal Func<string, string, string?, long, bool>? SocialBlocked { get; set; }
    internal Func<string, string, long, bool>? SiteBlocked { get; set; }
    internal Func<string, long, (int Stress, int Grief, int Resentment, int Morale, string Mood)>? AffectState { get; set; }
    internal Func<string, string, long, int>? AffectPeerResentment { get; set; }

    private void EnsureOccupantsIndex()
    {
        if (occupants != null) return;
        occupants = new(StringComparer.Ordinal);
        foreach (var m in minds.Values)
            TrackOccupant(m, true);
    }

    private void TrackOccupant(Mind mind, bool present)
    {
        if (occupants == null || mind.RetiredAt != null) return;
        if (mind.Discretionary?.Active is { Kind: "goAlong", PeerActorId: { } front }) Index(company, front, mind.Profile.ActorId, present);
        Index(mind.Step is { ActionId: null } ? setOut : occupants, mind.Place, mind.Profile.ActorId, present);
    }

    private void TrackDiscretionaryActor(Mind mind)
    {
        if (mind.Discretionary != null && mind.RetiredAt == null)
        {
            discretionaryActors.Add(mind.Profile.ActorId);
            EnsureOccupantsIndex();
        }
        else
        {
            discretionaryActors.Remove(mind.Profile.ActorId);
        }
        if (SeeksCompany(mind)) companions.Add(mind.Profile.ActorId);
        else companions.Remove(mind.Profile.ActorId);
    }

    private void UntrackDiscretionaryActor(string actorId)
    {
        discretionaryActors.Remove(actorId);
        companions.Remove(actorId);
    }

    private static string[]? NormalizeSiteTags(string[]? tags, bool restoring)
    {
        if (tags == null) return null;
        if (tags.Length == 0)
        {
            if (restoring) throw new ArgumentException("Invalid empty tag array in checkpoint.");
            return null;
        }
        Require(tags.Length <= MaxSiteTags, "Too many site tags.");
        if (restoring)
        {
            string? prev = null;
            foreach (string t in tags)
            {
                ModuleCatalog.CheckId(t, "tag");
                Require(prev == null || string.CompareOrdinal(prev, t) < 0, "Unsorted or duplicate saved tag.");
                prev = t;
            }
            return [.. tags];
        }
        var unique = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string t in tags)
        {
            ModuleCatalog.CheckId(t, "tag");
            unique.Add(t);
        }
        return unique.Count == 0 ? null : [.. unique];
    }

    private static DiscretionaryPolicy NormalizeDiscretionaryPolicy(DiscretionaryPolicy policy, bool restoring)
    {
        ArgumentNullException.ThrowIfNull(policy);
        Require(policy.Cooldown is >= 0 and <= 1000 &&
                policy.DwellTicks is >= 1 and <= 32 &&
                policy.SocialWeight is >= 0 and <= 200 &&
                policy.GatheringWeight is >= 0 and <= 200 &&
                policy.SelfMaintenanceWeight is >= 0 and <= 200 &&
                policy.MinPeerTrust is >= 0 and <= 100 &&
                policy.MinPeerAffinity is >= -100 and <= 100 &&
                policy.MaxPeerResentment is >= 1 and <= 100 &&
                policy.AffinityWeight is null or >= 0 and <= 1_000 &&
                policy.StandoffWeight is null or >= 0 and <= 1_000 &&
                policy.CompanyWeight is null or >= 0 and <= 200 &&
                policy.MinStockReserve is >= 0 and <= 1_000_000,
            "Invalid discretionary policy bounds.");
        var tags = NormalizeSiteTags(policy.GatheringTags, restoring);
        return policy with { GatheringTags = tags };
    }

    private static Enrollment NormalizeEnrollment(Enrollment given, bool restoring) =>
        NormalizeLearning(given, restoring) is var profile && profile.Discretionary == null
            ? profile
            : profile with { Discretionary = NormalizeDiscretionaryPolicy(profile.Discretionary, restoring) };

    private static bool IsDiscretionaryEnabled(Mind mind) => mind.Discretionary?.Policy.Enabled == true;

    private static bool IsDiscretionaryActionStep(Mind m, Dictionary<string, ActionRule> actionMap) =>
        m.Step?.ActionId is string aid && actionMap.TryGetValue(aid, out var rule) && rule.Discretionary == true;

    private bool IsRunningDiscretionaryAction(Mind m) => IsDiscretionaryActionStep(m, actions);

    private static DiscretionaryState CopyDiscretionaryState(DiscretionaryState d) => d with
    {
        Policy = d.Policy with { GatheringTags = d.Policy.GatheringTags?.ToArray() },
        SeenPeers = d.SeenPeers?.ToArray(),
        Preferences = d.Preferences?.ToArray()
    };

    internal bool SetDiscretionaryPolicy(DiscretionaryPolicyUpdate input)
    {
        _ = World;
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        var m = minds[input.ActorId];
        Require(m.RetiredAt == null && input.Revision > 0, "Retired actor or invalid discretionary revision.");
        var normalized = NormalizeDiscretionaryPolicy(input.Policy, restoring: false);

        var curState = m.Discretionary;
        long curRev = curState?.Revision ?? 0;
        var curPolicy = curState?.Policy ?? m.Profile.Discretionary;
        if (input.Revision == curRev && curPolicy != null && curPolicy.Equals(normalized))
            return false;
        Require(input.Revision == curRev + 1, "Expected next discretionary policy revision.");

        var nextActive = !normalized.Enabled && m.Step == null ? null : curState?.Active;
        var nextState = curState == null
            ? new DiscretionaryState(input.Revision, normalized)
            : curState with { Revision = input.Revision, Policy = normalized, Active = nextActive };
        var updated = m with { Discretionary = nextState };
        if (m.Step == null && !m.Waiting && DecidesAt(m) > tick && queue.Contains(Key(m)) &&
            (normalized.Enabled || curState?.Active != null))
        {
            queue.Remove(Key(m));
            updated = updated with { Due = tick, Priority = Urgency(updated.Profile, tick) };
            queue.Add(Key(updated));
        }
        minds[input.ActorId] = updated;
        TrackDiscretionaryActor(updated);
        return true;
    }

    private Mind UpdateSeenPeers(Mind mind)
    {
        if (!IsDiscretionaryEnabled(mind)) return mind;
        string actorId = mind.Profile.ActorId;
        var current = mind.Discretionary!;
        var local = occupants?.GetValueOrDefault(mind.Place);
        // Where they've last seen those with whom it's settled who gives way, they never forget because of others. Otherwise it would depend on names who's still remembered in a crowd.
        var settled = current.Policy.StandoffWeight > 0 ? society?.SettledWith(actorId, tick) : null;
        var before = settled == null ? null : current.SeenPeers?.ToDictionary(s => s.ActorId, StringComparer.Ordinal);
        Mind Seen(IEnumerable<PeerSighting> others)
        {
            PeerSighting? Where(string peer) => local?.Contains(peer) == true && IsVisiblePeer(actorId, peer) ? new(peer, mind.Place, tick)
                : before?.GetValueOrDefault(peer) is { } s && s.SiteId != mind.Place && tick - s.Tick < World.Retention ? s : null;
            PeerSighting[] all = [.. others.Concat((settled ?? []).Select(Where).OfType<PeerSighting>()).OrderBy(x => x.ActorId, StringComparer.Ordinal)];
            return mind with { Discretionary = current with { SeenPeers = all.Length == 0 ? null : all } };
        }
        if (local?.Count > MaxSeenPeers && current.SeenPeers?.Any(p => p.Tick >= tick && p.SiteId != mind.Place) != true)
        {
            // Those here are seen now, which beats every older sighting. So the first of them in ID order fill the list.
            var first = new List<PeerSighting>(MaxSeenPeers);
            foreach (string peerId in local)
            {
                if (!IsVisiblePeer(actorId, peerId) || settled?.Contains(peerId) == true) continue;
                first.Add(new(peerId, mind.Place, tick));
                if (first.Count == MaxSeenPeers) return Seen(first);
            }
        }
        var byPeer = new Dictionary<string, PeerSighting>(StringComparer.Ordinal);
        if (current.SeenPeers != null)
        {
            foreach (var ps in current.SeenPeers)
            {
                if (ps.SiteId == mind.Place || tick - ps.Tick >= World.Retention) continue;
                byPeer[ps.ActorId] = ps;
            }
        }
        if (local != null)
        {
            foreach (string peerId in local)
                if (IsVisiblePeer(actorId, peerId)) byPeer[peerId] = new(peerId, mind.Place, tick);
        }
        return Seen(byPeer.Values
            .Where(x => settled?.Contains(x.ActorId) != true)
            .OrderByDescending(x => x.Tick)
            .ThenBy(x => x.ActorId, StringComparer.Ordinal)
            .Take(MaxSeenPeers));
    }

    // They've just had it out, or have watched. If it's settled now with one of the others, they know where that was.
    internal void SeesTheOthers(string[] people)
    {
        foreach (string who in people)
            if (minds.TryGetValue(who, out var m) && m.RetiredAt == null && m.Discretionary?.Policy.StandoffWeight > 0) minds[who] = UpdateSeenPeers(m);
    }

    private bool IsVisiblePeer(string actorId, string peerId) =>
        peerId != actorId && NetworkTransit?.Invoke(peerId) != true && !HasSustainedOccupancy(peerId) &&
        minds.TryGetValue(peerId, out var peer) && peer.RetiredAt == null;

    private bool IsExcludedPeer(string actorId, string peerId, string? siteId, DiscretionaryPolicy policy)
    {
        if (peerId == actorId || ActorDeparted?.Invoke(peerId) == true || NetworkTransit?.Invoke(peerId) == true)
            return true;
        if (!minds.TryGetValue(peerId, out var pm) || pm.RetiredAt != null)
            return true;
        return Avoids(actorId, peerId, siteId, policy);
    }

    // Whether they want nothing to do with them, wherever the other one is now. Somebody who's only gone doesn't close the place they were last seen at (#716).
    private bool Avoids(string actorId, string peerId, string? siteId, DiscretionaryPolicy policy)
    {
        if (SocialBlocked?.Invoke(actorId, peerId, siteId, tick) == true)
            return true;
        if (society != null)
        {
            var sig = society.RelationshipSignals(actorId, peerId, tick);
            if (sig.Ostracized || sig.Rivalry || sig.Trust < policy.MinPeerTrust || sig.Affinity < policy.MinPeerAffinity)
                return true;
        }
        if (AffectPeerResentment?.Invoke(actorId, peerId, tick) is int peerRes && peerRes >= policy.MaxPeerResentment)
            return true;
        return false;
    }

    private bool IsSiteExcludedForDiscretionary(
        string actorId,
        string siteId,
        Dictionary<string, Sighting> known,
        DiscretionaryPolicy policy,
        bool hazardActive,
        bool isOrigin)
    {
        if (retiredSites.Contains(siteId)) return true;
        if (hazardActive && (IsSiteTargetedBySiteHazard(siteId) || PerceivedHazardSeverity(siteId, known, out _) > 0))
            return true;
        if (society?.HasEmbargoBelief(actorId, siteId, tick) == true) return true;
        if (SiteBlocked?.Invoke(actorId, siteId, tick) == true) return true;
        if (RegionOperationBlocked?.Invoke(actorId, siteId) == true) return true;
        if (!isOrigin)
        {
            if (society?.Avoid(actorId, siteId, tick) == true) return true;
            var dState = minds[actorId].Discretionary;
            if (dState?.SeenPeers != null)
            {
                foreach (var ps in dState.SeenPeers)
                {
                    if (ps.SiteId == siteId && tick - ps.Tick < World.Retention &&
                        Avoids(actorId, ps.ActorId, siteId, policy))
                        return true;
                }
            }
        }
        else if (occupants != null && occupants.TryGetValue(siteId, out var local))
        {
            foreach (string peerId in local)
            {
                if (peerId != actorId && NetworkTransit?.Invoke(peerId) != true && !HasSustainedOccupancy(peerId) &&
                    IsExcludedPeer(actorId, peerId, siteId, policy))
                    return true;
            }
        }
        return false;
    }

    private List<Route> DiscretionaryRoutes(
        string origin,
        Dictionary<string, Sighting> known,
        string actorId,
        DiscretionaryPolicy policy,
        bool hazardActive)
    {
        var book = Journey(actorId);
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
                if (visited.Contains(next) || removed.Contains(next) || retiredSites.Contains(next)) continue;
                if (RegionTransitBlocked?.Invoke(actorId, here.Place, next) == true) continue;
                if (IsSiteExcludedForDiscretionary(actorId, next, known, policy, hazardActive, isOrigin: false))
                    continue;
                int cost = Travel(map, next);
                long rank = here.Preference + (book != null ? Rank(book, here.Place, next, cost) : 100L * cost);
                order.Enqueue(new(next, here.Distance == 0 ? next : here.First, here.Distance + cost, rank),
                    (rank, ++sequence));
            }
        }
        return result;
    }

    private bool IsTargetProtectedForDiscretionary(string targetId, int units, int effectiveFloor, bool atSite, int observedAvailable)
    {
        if (observedAvailable - units < effectiveFloor) return true;
        if (atSite && targets.TryGetValue(targetId, out var store))
        {
            if (store.Reserved > 0) return true;
            if (EffectiveTargetUnits(targetId, store, tick) - store.Reserved - units < effectiveFloor) return true;
        }
        foreach (var st in shortages.Values)
        {
            if (st.Order.ShortageTargetId != targetId) continue;
            if (st.Status is "open" or "claimed") return true;
            if (st.Status == "waiting" && st.Order.ShortageThreshold is int thresh)
            {
                int currentAvail = atSite && targets.TryGetValue(targetId, out var ls)
                    ? EffectiveTargetUnits(targetId, ls, tick) - ls.Reserved
                    : observedAvailable;
                if (currentAvail - units <= thresh) return true;
            }
        }
        foreach (var b in batches.Values)
        {
            if (b.Unclaimed == true || b.Returned != null || b.Last?.Kind == "delivered") continue;
            var hm = minds[b.Holder];
            if (hm.Step?.Work is not { } w) continue;
            if (w.Target == targetId || (w.InputReservations != null && w.InputReservations.Any(ir => ir.TargetId == targetId)))
                return true;
        }
        return false;
    }

    private static DiscretionaryState RecordPreference(DiscretionaryState state, string kind, string key, bool win, long atTick)
    {
        var list = state.Preferences?.ToList() ?? [];
        var prior = list.FirstOrDefault(p => p.Kind == kind && p.Key == key) ?? new(kind, key, 0, 0, atTick);
        var (wins, losses) = StepPreferenceCounter(prior.Wins, prior.Losses, win);
        var updated = new DiscretionaryPreference(kind, key, wins, losses, atTick);
        list.RemoveAll(p => p.Kind == kind && p.Key == key);
        if (list.Count >= MaxDiscretionaryPrefs)
        {
            var oldest = list.OrderBy(p => p.LastTick)
                .ThenBy(p => p.Kind, StringComparer.Ordinal)
                .ThenBy(p => p.Key, StringComparer.Ordinal)
                .First();
            list.Remove(oldest);
        }
        list.Add(updated);
        var sorted = list.OrderBy(p => p.Kind, StringComparer.Ordinal)
            .ThenBy(p => p.Key, StringComparer.Ordinal)
            .ToArray();
        return state with { Preferences = sorted };
    }

    private static long PreferenceMultiplier(DiscretionaryState state, string kind, string key, long score)
    {
        if (score <= 0 || state.Preferences == null) return score;
        var rec = state.Preferences.FirstOrDefault(p => p.Kind == kind && p.Key == key);
        return rec == null ? score : ApplyPreferenceRatio(score, rec.Wins, rec.Losses);
    }

    private bool HasActiveCommitment(Mind m, long atTick, ActorIdentity? identity = null)
    {
        if (m.Goals == null) return false;
        foreach (var g in m.Goals)
        {
            var c = g.Rule;
            if (!IsGoalLiveAt(c, atTick, identity)) continue;
            long horizon = GoalHorizonEnd(c);
            long window = Window(c, atTick);
            long winEnd = Math.Min(window + (c.End - c.Start), horizon);
            if (atTick >= window && atTick < winEnd && g.Fulfilled != window)
                return true;
        }
        return false;
    }

    private long NextCommitmentStart(Mind m, long atTick, ActorIdentity? identity = null)
    {
        long next = MaxTick;
        foreach (var g in m.Goals ?? [])
            if (NextCall(g, atTick, identity) is long call && call > atTick) next = Math.Min(next, call);
        return next;
    }

    /// <summary>The first tick from this one on at which the goal wants its action done: this tick, a later one or never (MaxTick).</summary>
    private long NextCall(GoalState g, long atTick, ActorIdentity? identity)
    {
        var c = g.Rule;
        long horizon = GoalHorizonEnd(c), live = GoalLiveFrom(c, atTick, identity);
        if (live >= horizon) return MaxTick;
        long window = Window(c, live);
        if (live >= window && live < Math.Min(window + (c.End - c.Start), horizon) && g.Fulfilled != window) return live;
        if (live >= window) window = c.Period > 0 ? window + c.Period : MaxTick;
        return window < horizon ? window : MaxTick;
    }

    private bool HasUrgentNeedOrWatch(Mind m, Participant actor, long atTick) =>
        actor.Levels.Any(l => Level(l, atTick) * 100 < needs[l.NeedId].Capacity * Bothers(m.Profile, l.NeedId)) ||
        HasActiveNeedWatchBelow(m, actor, atTick);

    private bool HasClaimableOpenShortage(Mind mind, ActorIdentities directory, Dictionary<string, Sighting>? known = null)
    {
        if (shortages.Count == 0 || !HostExecutes(mind)) return false;
        string actorId = mind.Profile.ActorId;
        if (carrying.ContainsKey(actorId) || mind.RetiredAt != null || mind.BusyAt == tick) return false;
        if (WorkdayOwned?.Invoke(actorId) == true || ActorDeparted?.Invoke(actorId) == true ||
            NetworkTransit?.Invoke(actorId) == true || HasSustainedOccupancy(actorId))
            return false;
        var identity = directory.Resolve(new(ActorId: actorId));
        if (identity == null) return false;

        bool hazardActive = hazards.Count > 0 && AnyActiveHazards();
        long hereHazardScore = 0;
        Dictionary<string, Sighting>? sightMap = known;
        List<Route>? routes = null;
        if (hazardActive)
        {
            sightMap ??= mind.Sightings.ToDictionary(s => s.SiteId, StringComparer.Ordinal);
            hereHazardScore = HazardScore(PerceivedHazardSeverity(mind.Place, sightMap, out _));
            routes = Routes(mind.Place, sightMap, actorId);
        }

        foreach (var st in shortages.Values)
        {
            if (st.Status != "open") continue;
            var activeEndpoints = ActiveShortageEndpoints(st);
            if (tick >= EffectiveShortageDeadline(st) || AllEndpointsRetired(activeEndpoints)) continue;
            if (st.LastTimeoutActor == actorId && st.LastTimeoutTick is long lt &&
                tick < lt + Math.Max(1L, st.Order.ClaimTimeout ?? 1L))
                continue;
            if (EligibleForShortage(mind, identity, st, CurrentShortageCondition(st)) &&
                (sightMap == null || routes == null || DaresShortage(mind, identity, st, sightMap, routes, hereHazardScore)))
                return true;
        }
        return false;
    }

    private bool AnyGlobalHazardActive()
    {
        foreach (var h in hazards.Values)
            if (IsHazardEffective(h) && h.Scope == "global")
                return true;
        return false;
    }

    // Orders, shortages and loans only concern people the host runs. They are always checked for the current tick.
    private string? GetPreemptionReason(Mind m, ActorIdentities directory, Dictionary<string, Sighting>? known = null, long? atTick = null)
    {
        long at = atTick ?? tick;
        if (hazards.Count > 0)
        {
            if (MaxHazardSeverityAtTick(m.Place, sites[m.Place].Sheltered == true, at) > 0) return "hazard";
            string? targetSite = m.Discretionary?.Active?.TargetSiteId;
            foreach (var h in hazards.Values)
                if (IsHazardEffectiveAt(h, at) &&
                    (h.Scope == "global" || targetSite != null && h.Scope == "site" && h.SiteIds.Contains(targetSite, StringComparer.Ordinal)))
                    return "hazard";
        }
        if ((IsRunningDiscretionaryAction(m) && RegionOperationBlocked?.Invoke(m.Profile.ActorId, m.Place) == true) ||
            (m.Discretionary?.Active is { TargetSiteId: string dSite } &&
             RegionOperationBlocked?.Invoke(m.Profile.ActorId, dSite) == true) ||
            (m.Step is { ActionId: null, Purpose: "discretionary", Destination: string walkDest } &&
             RegionTransitBlocked?.Invoke(m.Profile.ActorId, m.Place, walkDest) == true))
            return "policy";
        var actor = actors[m.Profile.ActorId];
        var identity = directory.Resolve(new(ActorId: m.Profile.ActorId));
        if (HasUrgentNeedOrWatch(m, actor, at)) return "need";
        if (HasActiveCommitment(m, at, identity)) return "commitment";
        if (carrying.ContainsKey(m.Profile.ActorId)) return "order";
        if (HasClaimableOpenShortage(m, directory, known)) return "shortage";
        if (HasActionableDueBorrowedAsset(m, directory, known)) return "priority";
        return null;
    }

    private bool TryPreemptDiscretionaryStep(Mind m, string reason)
    {
        if (HostExecutes(m) || m.Waiting || m.Step?.ActionId == null || m.Step.Setting != null ||
            m.Progress?.State is "paused" or "ready" || tick >= m.Due)
            return false;
        string id = m.Profile.ActorId;
        var actor = actors[id];
        var last = actor.Last;
        if (last?.Intent is not { } intent || intent.CanInterrupt != true) return false;
        var rule = actions[intent.ActionId];
        if (rule.Discretionary != true || rule.Divisible != true || laws.ContainsKey(rule.ResourceId) ||
            detachedAt.GetValueOrDefault(intent.TargetId) > (intent.MapRevision ?? 0))
            return false;
        int priorTicks = intent.Offset ?? 0;
        int elapsed = checked((int)(tick - last.Tick));
        if (elapsed <= 0) return false;
        int completed = priorTicks + elapsed;
        var levels = TryComputeInterruptedLevels(actor, rule, elapsed);
        if (levels == null) return false;
        CommitInterruption(m, actor, last, intent, rule, levels, m.Step.Token, completed, elapsed,
            reason, "sim", m.Owner?.Revision ?? 0, "abandoned");
        DiscretionaryDelta?.Invoke(tick, "discretionaryPreempted", id, m.Place, "selfMaintenance", reason, intent.Score);
        return true;
    }

    private bool RefreshDiscretionaryPreemptions(ActorIdentities directory)
    {
        if (discretionaryActors.Count == 0) return false;
        bool changed = false;
        foreach (string id in ActorsToCheck(preemptRound, discretionaryActors))
        {
            if (!discretionaryActors.Contains(id) || !minds.TryGetValue(id, out var m)) continue;
            if (m.RetiredAt != null || m.Waiting || NetworkTransit?.Invoke(id) == true || HasSustainedOccupancy(id))
                continue;
            if (!HostExecutes(m) && IsRunningDiscretionaryAction(m))
            {
                if (GetPreemptionReason(m, directory) is string reason && TryPreemptDiscretionaryStep(m, reason))
                    changed = true;
            }
            else if (m.Step == null && m.Discretionary?.Active != null && m.Due > tick && queue.Contains(Key(m)))
            {
                if (GetPreemptionReason(m, directory) != null)
                {
                    queue.Remove(Key(m));
                    var woken = m with { Due = tick, Priority = Urgency(m.Profile, tick) };
                    minds[id] = woken;
                    queue.Add(Key(woken));
                    changed = true;
                }
            }
        }
        return changed;
    }

    private long NextDiscretionaryPreemptTick(long until, ActorIdentities directory)
    {
        if (discretionaryActors.Count == 0) return long.MaxValue;
        foreach (string id in ActorsToCheck(nextPreemptRound, discretionaryActors))
        {
            if (!discretionaryActors.Contains(id) || !minds.TryGetValue(id, out var m))
            {
                nextPreemptRound.SetNext(id, long.MaxValue);
                continue;
            }
            nextPreemptRound.SetNext(id, DiscretionaryPreemptTick(m, until, directory));
        }
        return nextPreemptRound.Next;
    }

    private long DiscretionaryPreemptTick(Mind m, long until, ActorIdentities directory)
    {
        string id = m.Profile.ActorId;
        if (m.RetiredAt != null || HostExecutes(m) || m.Waiting ||
            m.Step?.ActionId == null || m.Step.Setting != null || m.Progress?.State is "paused" or "ready" ||
            tick >= m.Due || NetworkTransit?.Invoke(id) == true || !IsRunningDiscretionaryAction(m))
            return long.MaxValue;
        var actor = actors[id];
        var last = actor.Last;
        if (last?.Intent is not { } intent || intent.CanInterrupt != true) return long.MaxValue;
        var rule = actions[intent.ActionId];
        if (rule.Divisible != true || laws.ContainsKey(rule.ResourceId) ||
            detachedAt.GetValueOrDefault(intent.TargetId) > (intent.MapRevision ?? 0))
            return long.MaxValue;

        long minTick = Math.Max(tick, last.Tick + 1);
        long maxTick = Math.Min(until, m.Due - 1);
        if (minTick > maxTick) return long.MaxValue;
        // When a need can't pay for the part that is done by then, the interruption is refused at that tick and at every
        // later one, so waiting for it would never end (#392). The action runs to its end instead.
        long IfPayable(long at) =>
            at <= maxTick && TryComputeInterruptedLevels(actor, rule, checked((int)(at - last.Tick)), at) != null ? at : long.MaxValue;
        // What counts is the first tick at which the action can stop, not now. A reason can be over by then, or only begin then.
        if (GetPreemptionReason(m, directory, atTick: minTick) != null) return IfPayable(minTick);

        long cand = long.MaxValue;
        foreach (var l in actor.Levels)
        {
            var nr = needs[l.NeedId];
            int baseCutoff = (nr.Capacity * Bothers(m.Profile, l.NeedId) + 99) / 100;
            long bounded = WatchCrossingTick(m, l, baseCutoff, minTick, maxTick, nr.Decay);
            if (bounded <= maxTick) cand = Math.Min(cand, bounded);
        }
        if (m.Goals != null)
        {
            var identity = directory.Resolve(new(ActorId: id));
            cand = Math.Min(cand, NextCommitmentStart(m, minTick, identity));
        }
        return IfPayable(cand);
    }

    private long ComputeSleepDelay(Mind mind, Participant actor, bool wants, bool blockedForShelter, long depart,
        ActorIdentity? identity = null, ActorIdentities? directory = null)
    {
        identity ??= directory?.Resolve(new(ActorId: mind.Profile.ActorId));
        long delay = depart > tick ? Math.Min(!blockedForShelter && wants ? 1 : 16, depart - tick) : 1;
        foreach (var g in mind.Goals ?? [])
        {
            long call = NextCall(g, tick, identity);
            delay = Math.Min(delay, Math.Max(1, call - tick));
        }
        if (!wants)
            foreach (var l in actor.Levels)
            {
                var rule = needs[l.NeedId];
                if (rule.Decay == 0) continue;
                int threshold = (rule.Capacity * Bothers(mind.Profile, l.NeedId) + 99) / 100;
                long cross = WatchCrossingTick(mind, l, threshold, tick, tick + delay, rule.Decay);
                if (cross < long.MaxValue) delay = Math.Min(delay, cross - tick);
            }
        if (mind.HelpConcerns != null)
        {
            foreach (var hc in mind.HelpConcerns)
            {
                if (hc.State is "withdrawn" or "expired" or "resolved" or "delivered") continue;
                if (hc.State is "acknowledged" or "declined" or "deferred")
                {
                    if (hc.CooldownUntil is long cd && cd > tick) delay = Math.Min(delay, cd - tick);
                    continue;
                }
                var hp = hc.Policy;
                if (!hp.Active || tick >= hp.Until) continue;
                if (hc.Since != null)
                {
                    delay = 1;
                    break;
                }
                if (hp.NeedId == null && hp.GoalId != null)
                {
                    if (Missed(mind, hp.GoalId, directory)) { delay = 1; break; }
                    if (mind.Goals?.FirstOrDefault(g => g.Rule.GoalId == hp.GoalId && g.Rule.Active) is { } gs &&
                        IsGoalLiveAt(gs.Rule, tick, identity))
                    {
                        long wStart = Window(gs.Rule, tick);
                        long wHorizon = GoalHorizonEnd(gs.Rule);
                        if (wStart < wHorizon)
                        {
                            long wEnd = Math.Min(wStart + (gs.Rule.End - gs.Rule.Start), wHorizon);
                            if (wEnd > tick) delay = Math.Min(delay, wEnd - tick);
                        }
                    }
                }
                else if (hp.OrderId != null && OrderConcernActive(mind, hp.OrderId))
                {
                    delay = 1;
                    break;
                }
            }
        }
        if (carrying.TryGetValue(mind.Profile.ActorId, out var heldOrderId) &&
            batches.TryGetValue(heldOrderId, out var heldBatch) &&
            heldBatch.ShortageTicketId != null && EffectiveDeadline(heldBatch) > tick)
            delay = Math.Min(delay, EffectiveDeadline(heldBatch) - tick);
        if (hazards.Count > 0 && AnyActiveHazards() && EarliestActiveHazardUntil() is long nextHazardUntil && nextHazardUntil > tick)
            delay = Math.Min(delay, nextHazardUntil - tick);
        if (mind.Discretionary?.Active?.DwellUntil is long du && du > tick)
            delay = Math.Min(delay, du - tick);
        else if (IsDiscretionaryEnabled(mind) &&
                 mind.Discretionary?.LastDiscretionaryTick is long ldt &&
                 ldt + mind.Discretionary.Policy.Cooldown > tick)
            delay = Math.Min(delay, ldt + mind.Discretionary.Policy.Cooldown - tick);
        if (mind.Suppressions != null)
        {
            foreach (var sup in mind.Suppressions)
            {
                if (sup.Until is long su && su > tick && su - tick < delay)
                    delay = su - tick;
            }
        }
        return Math.Max(1L, delay);
    }

    private Mind ClearDiscretionaryForPreemption(Mind mind, string reason)
    {
        if (mind.Discretionary is not { } d) return mind;
        if (d.Active is { } act)
        {
            DiscretionaryDelta?.Invoke(tick, "discretionaryPreempted", mind.Profile.ActorId, mind.Place,
                act.Kind, reason, act.Score);
            return mind with { Discretionary = d with { Active = null, LastDiscretionaryTick = tick, LastPreemptReason = reason } };
        }
        return mind;
    }

    private (Route? Route, Plan? Plan, Mind? DwellingMind) TryPlanDiscretionary(
        Mind mind,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        PersonalMemory? memory,
        bool hazardActive,
        long depart,
        Func<Route, long, bool> inTime,
        out Mind updatedMind,
        out bool discretionaryWalk,
        ActorIdentities? directory = null)
    {
        updatedMind = mind;
        discretionaryWalk = false;
        var dState = mind.Discretionary!;
        var policy = dState.Policy;
        string id = mind.Profile.ActorId;
        long nextCommit = NextCommitmentStart(mind, tick, identity);
        long departCap = Math.Min(depart, nextCommit);
        if (departCap <= tick) return (null, null, null);

        Dictionary<string, List<(int Distance, long Danger)>>? back = null;
        var routes = DiscretionaryRoutes(mind.Place, known, id, policy, hazardActive);
        var routeMap = routes.ToDictionary(r => r.Place, StringComparer.Ordinal);

        // 1. Continue or settle active discretionary intent.
        if (dState.Active is { } active)
        {
            if (active.Kind is "goAlong" or "socialVisit" && mind.Place == active.TargetSiteId)
            {
                string friend = active.PeerActorId!;
                bool along = active.Kind == "goAlong";
                if (along && active.Together != true && minds.TryGetValue(friend, out var ahead) && ahead.RetiredAt == null && ahead.Place == mind.Place && NetworkTransit?.Invoke(friend) != true)
                {
                    society?.SpendTime(id, friend, tick);
                    active = active with { Together = true };
                    dState = dState with { Active = active };
                    updatedMind = mind = mind with { Discretionary = dState };
                }
                // The one they're with sets off, so they go too.
                if (WayWith(mind, actor, friend, known, policy, hazardActive, departCap, inTime, ref back) is { } on)
                {
                    if (!along)
                    {
                        dState = RecordPreference(dState, "peer", friend, win: true, tick);
                        DiscretionaryDelta?.Invoke(tick, "discretionaryCompleted", id, mind.Place, "socialVisit", friend, active.Score);
                        DiscretionaryDelta?.Invoke(tick, "discretionaryStarted", id, on.Place, "goAlong", friend, active.Score);
                    }
                    updatedMind = mind with
                    {
                        Discretionary = dState with { Active = new("goAlong", on.Place, along ? active.StartedTick : tick, active.Score, PeerActorId: friend) { Together = active.Together } },
                        Choice = new(tick, "discretionary", "goAlong", null, active.Score)
                    };
                    discretionaryWalk = true;
                    return (on, null, null);
                }
            }
            if (active.Kind == "goAlong")
            {
                string friend = active.PeerActorId!;
                long? wait = mind.Place == active.TargetSiteId && !IsExcludedPeer(id, friend, mind.Place, policy) &&
                    !IsSiteExcludedForDiscretionary(id, mind.Place, known, policy, hazardActive, isOrigin: true) ? WaitsFor(mind, active, policy) : null;
                if (wait is long end && Math.Min(end, departCap) is var until && until > tick)
                {
                    updatedMind = mind with { Discretionary = dState with { Active = active with { DwellUntil = until } } };
                    long wake = tick + ComputeSleepDelay(updatedMind, actor, wants: false, blockedForShelter: false, depart, identity, directory);
                    updatedMind = updatedMind with { Due = wake, Priority = Urgency(mind.Profile, wake), Choice = new(tick, "discretionary", "goAlong", until, active.Score) };
                    return (null, null, updatedMind);
                }
                bool together = active.Together == true;
                updatedMind = mind with { Discretionary = RecordPreference(dState, "peer", friend, together, tick) with { Active = null, LastDiscretionaryTick = tick } };
                DiscretionaryDelta?.Invoke(tick, together ? "discretionaryCompleted" : "discretionaryMissed", id, mind.Place, "goAlong", friend, active.Score);
                return (null, null, null);
            }

            if (active.Kind == "socialVisit")
            {
                string peerId = active.PeerActorId!;
                if (IsExcludedPeer(id, peerId, active.TargetSiteId, policy) ||
                    IsSiteExcludedForDiscretionary(id, active.TargetSiteId, known, policy, hazardActive, active.TargetSiteId == mind.Place))
                {
                    updatedMind = mind with
                    {
                        Discretionary = RecordPreference(dState, "peer", peerId, win: false, tick) with
                        {
                            Active = null,
                            LastDiscretionaryTick = tick,
                            LastPreemptReason = "excluded"
                        }
                    };
                    DiscretionaryDelta?.Invoke(tick, "discretionaryMissed", id, mind.Place, "socialVisit", peerId, active.Score);
                    return (null, null, null);
                }

                if (mind.Place == active.TargetSiteId)
                {
                    bool peerHere = occupants != null && occupants.TryGetValue(mind.Place, out var hereSet) &&
                        hereSet.Contains(peerId) && NetworkTransit?.Invoke(peerId) != true && !HasSustainedOccupancy(peerId) &&
                        minds.TryGetValue(peerId, out var pm) && pm.RetiredAt == null;
                    if (!peerHere)
                    {
                        updatedMind = mind with
                        {
                            Discretionary = RecordPreference(dState, "peer", peerId, win: false, tick) with
                            {
                                Active = null,
                                LastDiscretionaryTick = tick
                            }
                        };
                        DiscretionaryDelta?.Invoke(tick, "discretionaryMissed", id, mind.Place, "socialVisit", peerId, active.Score);
                        return (null, null, null);
                    }
                    if (active.DwellUntil is long du)
                    {
                        if (tick >= du)
                        {
                            updatedMind = mind with
                            {
                                Discretionary = RecordPreference(dState, "peer", peerId, win: true, tick) with
                                {
                                    Active = null,
                                    LastDiscretionaryTick = tick
                                }
                            };
                            society?.SpendTime(id, peerId, tick);
                            DiscretionaryDelta?.Invoke(tick, "discretionaryCompleted", id, mind.Place, "socialVisit", peerId, active.Score);
                            if (society != null && society.Talks(id) && society.Talks(peerId) &&
                                NetworkTransit?.Invoke(id) != true && NetworkTransit?.Invoke(peerId) != true &&
                                !HasSustainedOccupancy(id) && !HasSustainedOccupancy(peerId) &&
                                SocialExchangeActive?.Invoke() == true)
                                SocialExchangeDelta?.Invoke(tick, id, peerId, mind.Place, "greet", null, false);
                            return (null, null, null);
                        }
                        long delay = ComputeSleepDelay(mind, actor, wants: false, blockedForShelter: false, depart, identity, directory);
                        long wake = tick + delay;
                        updatedMind = mind with
                        {
                            Due = wake,
                            Priority = Urgency(mind.Profile, wake),
                            Choice = new(tick, "discretionary", "socialVisit", du, active.Score)
                        };
                        return (null, null, updatedMind);
                    }
                    long nextDwell = Math.Min(tick + policy.DwellTicks, departCap);
                    if (nextDwell <= tick)
                    {
                        updatedMind = mind with { Discretionary = dState with { Active = null } };
                        return (null, null, null);
                    }
                    var dwellingActive = active with { DwellUntil = nextDwell };
                    updatedMind = mind with { Discretionary = dState with { Active = dwellingActive } };
                    long dwellDelay = ComputeSleepDelay(updatedMind, actor, wants: false, blockedForShelter: false, depart, identity, directory);
                    long dwellWake = tick + dwellDelay;
                    updatedMind = updatedMind with
                    {
                        Due = dwellWake,
                        Priority = Urgency(updatedMind.Profile, dwellWake),
                        Choice = new(tick, "discretionary", "socialVisit", nextDwell, active.Score)
                    };
                    return (null, null, updatedMind);
                }

                if (routeMap.TryGetValue(active.TargetSiteId, out var walkRoute) &&
                    tick + Travel(known[mind.Place], walkRoute.First) <= departCap && inTime(walkRoute, 0))
                {
                    updatedMind = mind with { Choice = new(tick, "discretionary", "socialVisit", null, active.Score) };
                    discretionaryWalk = true;
                    return (walkRoute, null, null);
                }

                updatedMind = mind with
                {
                    Discretionary = RecordPreference(dState, "peer", peerId, win: false, tick) with
                    {
                        Active = null,
                        LastDiscretionaryTick = tick
                    }
                };
                DiscretionaryDelta?.Invoke(tick, "discretionaryMissed", id, mind.Place, "socialVisit", peerId, active.Score);
                return (null, null, null);
            }

            if (active.Kind == "gathering")
            {
                bool siteStillValid = !IsSiteExcludedForDiscretionary(id, active.TargetSiteId, known, policy, hazardActive, active.TargetSiteId == mind.Place) &&
                    policy.GatheringTags != null &&
                    (active.TargetSiteId == mind.Place
                        ? sites[mind.Place].Tags?.Any(t => policy.GatheringTags.Contains(t, StringComparer.Ordinal)) == true
                        : known.TryGetValue(active.TargetSiteId, out var ks) &&
                          ks.Tags?.Any(t => policy.GatheringTags.Contains(t, StringComparer.Ordinal)) == true);
                if (!siteStillValid)
                {
                    updatedMind = mind with
                    {
                        Discretionary = RecordPreference(dState, "site", active.TargetSiteId, win: false, tick) with
                        {
                            Active = null,
                            LastDiscretionaryTick = tick,
                            LastPreemptReason = "excluded"
                        }
                    };
                    DiscretionaryDelta?.Invoke(tick, "discretionaryMissed", id, mind.Place, "gathering", active.TargetSiteId, active.Score);
                    return (null, null, null);
                }

                if (mind.Place == active.TargetSiteId)
                {
                    if (active.DwellUntil is long du)
                    {
                        if (tick >= du)
                        {
                            updatedMind = mind with
                            {
                                Discretionary = RecordPreference(dState, "site", active.TargetSiteId, win: true, tick) with
                                {
                                    Active = null,
                                    LastDiscretionaryTick = tick
                                }
                            };
                            DiscretionaryDelta?.Invoke(tick, "discretionaryCompleted", id, mind.Place, "gathering", active.TargetSiteId, active.Score);
                            return (null, null, null);
                        }
                        long delay = ComputeSleepDelay(mind, actor, wants: false, blockedForShelter: false, depart, identity, directory);
                        long wake = tick + delay;
                        updatedMind = mind with
                        {
                            Due = wake,
                            Priority = Urgency(mind.Profile, wake),
                            Choice = new(tick, "discretionary", "gathering", du, active.Score)
                        };
                        return (null, null, updatedMind);
                    }
                    long nextDwell = Math.Min(tick + policy.DwellTicks, departCap);
                    if (nextDwell <= tick)
                    {
                        updatedMind = mind with { Discretionary = dState with { Active = null } };
                        return (null, null, null);
                    }
                    var dwellingActive = active with { DwellUntil = nextDwell };
                    updatedMind = mind with { Discretionary = dState with { Active = dwellingActive } };
                    long dwellDelay = ComputeSleepDelay(updatedMind, actor, wants: false, blockedForShelter: false, depart, identity, directory);
                    long dwellWake = tick + dwellDelay;
                    updatedMind = updatedMind with
                    {
                        Due = dwellWake,
                        Priority = Urgency(updatedMind.Profile, dwellWake),
                        Choice = new(tick, "discretionary", "gathering", nextDwell, active.Score)
                    };
                    return (null, null, updatedMind);
                }

                if (routeMap.TryGetValue(active.TargetSiteId, out var gatherWalk) &&
                    tick + Travel(known[mind.Place], gatherWalk.First) <= departCap && inTime(gatherWalk, 0))
                {
                    updatedMind = mind with { Choice = new(tick, "discretionary", "gathering", null, active.Score) };
                    discretionaryWalk = true;
                    return (gatherWalk, null, null);
                }

                updatedMind = mind with
                {
                    Discretionary = RecordPreference(dState, "site", active.TargetSiteId, win: false, tick) with
                    {
                        Active = null,
                        LastDiscretionaryTick = tick
                    }
                };
                DiscretionaryDelta?.Invoke(tick, "discretionaryMissed", id, mind.Place, "gathering", active.TargetSiteId, active.Score);
                return (null, null, null);
            }

            if (active.Kind == "selfMaintenance")
            {
                var opt = ResolveActiveMaintenanceOption(mind, actor, identity, known, routeMap, policy, hazardActive, departCap, active);
                if (opt != null)
                {
                    if (opt.Route.Distance == 0)
                    {
                        updatedMind = mind with { Choice = new(tick, "discretionary", active.ActionId, tick + opt.Rule.Duration, active.Score) };
                        return (null, new(opt, active.Score), null);
                    }
                    if (tick + Travel(known[mind.Place], opt.Route.First) <= departCap && inTime(opt.Route, opt.Rule.Duration))
                    {
                        updatedMind = mind with { Choice = new(tick, "discretionary", active.ActionId, null, active.Score) };
                        discretionaryWalk = true;
                        return (opt.Route, null, null);
                    }
                }
                updatedMind = mind with
                {
                    Discretionary = RecordPreference(dState, "action", active.ActionId!, win: false, tick) with
                    {
                        Active = null,
                        LastDiscretionaryTick = tick
                    }
                };
                DiscretionaryDelta?.Invoke(tick, "discretionaryMissed", id, mind.Place, "selfMaintenance", active.ActionId, active.Score);
                return (null, null, null);
            }
        }

        // 2. Respect cooldown between discretionary episodes (except when resuming a host-authorized ready action).
        bool resumingReady = mind.Progress is { State: "ready" } rp &&
            actions.TryGetValue(rp.ActionId, out var resumeRule) && resumeRule.Discretionary == true;
        bool inCooldown = dState.LastDiscretionaryTick is long lastDone && tick < lastDone + policy.Cooldown;
        if (inCooldown && !resumingReady)
            return (null, null, null);

        // 3. Gather bounded memory signals and affect mood.
        var (stress, grief, resentment, morale, _) = AffectState?.Invoke(id, tick) ?? (0, 0, 0, 50, "steady");
        var siteMemoryValence = new Dictionary<string, int>(StringComparer.Ordinal);
        var peerMemoryValence = new Dictionary<string, int>(StringComparer.Ordinal);
        var rememberedPeerSite = new Dictionary<string, (string SiteId, long Tick)>(StringComparer.Ordinal);
        if (memory != null)
        {
            foreach (var r in memory.RecallAsOf(id, tick, 16))
            {
                if (tick - r.Tick >= World.Retention) continue;
                int delta = r.Kind switch
                {
                    "hazard" or "betrayal" or "hardship" or "conflict" or "crime" or "declined" => -12,
                    "social" or "gathering" or "support" or "recognition" or "lesson" or "discovery" or "behavior" or null => 4,
                    _ => 0
                };
                if (r.Site != null && delta != 0)
                {
                    int cur = siteMemoryValence.GetValueOrDefault(r.Site) + delta;
                    siteMemoryValence[r.Site] = Math.Clamp(cur, -36, 16);
                }
                if (r.Subject != null && minds.ContainsKey(r.Subject) && r.Subject != id)
                {
                    if (delta != 0)
                    {
                        int cur = peerMemoryValence.GetValueOrDefault(r.Subject) + delta;
                        peerMemoryValence[r.Subject] = Math.Clamp(cur, -36, 16);
                    }
                    if (r.Site != null && routeMap.ContainsKey(r.Site) &&
                        (!rememberedPeerSite.TryGetValue(r.Subject, out var prevMem) || r.Tick > prevMem.Tick))
                        rememberedPeerSite[r.Subject] = (r.Site, r.Tick);
                }
            }
        }

        long bestRaw = 0;
        int bestDist = int.MaxValue;
        int bestKindRank = int.MaxValue;
        string bestKey = "";
        DiscretionaryIntent? bestIntent = null;
        Route? bestRoute = null;
        Plan? bestPlan = null;

        var ideas = new List<Idea<(DiscretionaryIntent What, Route? Way, Plan? There)>>();
        void Consider(long raw, int dist, int kindRank, string candKey, DiscretionaryIntent intent, Route? route, Plan? plan)
        {
            if (raw <= 0) return;
            if (Judges) ideas.Add(new((intent, route, plan), raw, dist, intent.ActionId == null ? policy.DwellTicks : actions[intent.ActionId].Duration, intent.ActionId ?? intent.PeerActorId ?? intent.Kind, intent.TargetId ?? intent.TargetSiteId));
            bool better = raw > bestRaw ||
                (raw == bestRaw && (dist < bestDist ||
                    (dist == bestDist && (kindRank < bestKindRank ||
                        (kindRank == bestKindRank && string.CompareOrdinal(candKey, bestKey) < 0)))));
            if (!better) return;
            bestRaw = raw;
            bestDist = dist;
            bestKindRank = kindRank;
            bestKey = candKey;
            bestIntent = intent;
            bestRoute = route;
            bestPlan = plan;
        }

        // Who is where, as far as they know, and to whom of them they give way. The one they visit counts by itself.
        List<(string Peer, string Site, int Way)>? wary = null;
        long Standing(string site, string? visits = null)
        {
            if (policy.StandoffWeight is not > 0 || society == null) return 0;
            wary ??= WaryOf(id, mind, dState);
            long sum = visits == null ? 0 : society.WayWith(id, visits, tick);
            foreach (var (peer, at, way) in wary) if (at == site && peer != visits) sum += way;
            return sum * policy.StandoffWeight.Value / 100;
        }

        // How much they'd like to be with somebody.
        long Drawn(string peerId, int much)
        {
            var sig = society?.RelationshipSignals(id, peerId, tick) ?? (50, 0, false, false, 0);
            long baseScore = Math.Max(10L, sig.Trust + (policy.AffinityWeight is int weight ? sig.Affinity * weight / 100 : sig.Affinity / 2));
            int affectBps = 10_000 + (morale - 50) * 30 - resentment * 40;
            if (sig.Trust >= 65 && (stress + grief) > 0) affectBps += (stress + grief) * 20;
            else affectBps -= (stress + grief) * 15;
            affectBps = Math.Clamp(affectBps, 5_000, 14_000);
            return PreferenceMultiplier(dState, "peer", peerId, baseScore * much / 100L * affectBps / 10_000L);
        }

        // 4A. Evaluate social visit candidates.
        if (!inCooldown && policy.SocialWeight > 0)
        {
            var peerLocations = new Dictionary<string, (string SiteId, long Tick)>(StringComparer.Ordinal);
            if (society != null)
            {
                foreach (string peerId in society.KnownPeers(id))
                {
                    if (!peerLocations.ContainsKey(peerId) &&
                        minds.TryGetValue(peerId, out var pm) && pm.RetiredAt == null &&
                        known.ContainsKey(pm.Profile.Home))
                        peerLocations[peerId] = (pm.Profile.Home, 0);
                }
            }
            foreach (var kv in rememberedPeerSite)
                peerLocations[kv.Key] = kv.Value;
            if (dState.SeenPeers != null)
            {
                foreach (var ps in dState.SeenPeers)
                {
                    if (tick - ps.Tick >= World.Retention) continue;
                    if (!peerLocations.TryGetValue(ps.ActorId, out var prev) || ps.Tick >= prev.Tick)
                        peerLocations[ps.ActorId] = (ps.SiteId, ps.Tick);
                }
            }
            if (occupants != null && occupants.TryGetValue(mind.Place, out var herePeers))
            {
                foreach (string peerId in herePeers)
                    if (peerId != id && NetworkTransit?.Invoke(peerId) != true && !HasSustainedOccupancy(peerId))
                        peerLocations[peerId] = (mind.Place, tick);
            }

            foreach (var (peerId, loc) in peerLocations.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (!routeMap.TryGetValue(loc.SiteId, out var route)) continue;
                if (loc.SiteId == mind.Place && (HasSustainedOccupancy(peerId) || policy.CompanyWeight > 0 && Leaving(peerId, mind.Place) != null)) continue;
                if (IsExcludedPeer(id, peerId, loc.SiteId, policy)) continue;
                if (IsSiteExcludedForDiscretionary(id, loc.SiteId, known, policy, hazardActive, loc.SiteId == mind.Place)) continue;
                int minNeedFinish = loc.SiteId == mind.Place ? 1 : Travel(known[mind.Place], route.First);
                if (tick + minNeedFinish > departCap || !inTime(route, 1)) continue;
                if (actor.Levels.Any(l => needs[l.NeedId].Decay > 0 &&
                    Level(l, tick + route.Distance + policy.DwellTicks) * 100 < needs[l.NeedId].Capacity * Bothers(mind.Profile, l.NeedId)))
                    continue;

                long raw = Drawn(peerId, policy.SocialWeight);
                raw += siteMemoryValence.GetValueOrDefault(loc.SiteId) + peerMemoryValence.GetValueOrDefault(peerId) + Standing(loc.SiteId, peerId);
                raw -= route.Distance * 12L;
                if (raw <= 0) continue;

                long clamped = Math.Clamp(raw, 1L, MaxDiscretionaryScore);
                var cand = new DiscretionaryIntent("socialVisit", loc.SiteId, tick, clamped, PeerActorId: peerId);
                Consider(raw, route.Distance, 0, peerId, cand, route.Distance > 0 ? route : null, null);
            }
        }

        // 4B. Evaluate gathering site candidates.
        if (!inCooldown && policy.GatheringWeight > 0 && policy.GatheringTags is { Length: > 0 } gTags)
        {
            foreach (var route in routes)
            {
                string siteId = route.Place;
                string[]? siteTags = siteId == mind.Place
                    ? sites[siteId].Tags
                    : known.TryGetValue(siteId, out var ks) ? ks.Tags : null;
                if (siteTags == null || !siteTags.Any(t => gTags.Contains(t, StringComparer.Ordinal))) continue;
                if (IsSiteExcludedForDiscretionary(id, siteId, known, policy, hazardActive, siteId == mind.Place)) continue;
                int minStep = siteId == mind.Place ? 1 : Travel(known[mind.Place], route.First);
                if (tick + minStep > departCap || !inTime(route, 1)) continue;
                if (actor.Levels.Any(l => needs[l.NeedId].Decay > 0 &&
                    Level(l, tick + route.Distance + policy.DwellTicks) * 100 < needs[l.NeedId].Capacity * Bothers(mind.Profile, l.NeedId)))
                    continue;

                int friendlyCount = 0;
                if (siteId == mind.Place && occupants != null && occupants.TryGetValue(siteId, out var localSet))
                {
                    foreach (string peerId in localSet)
                        if (peerId != id && !HasSustainedOccupancy(peerId) && !IsExcludedPeer(id, peerId, siteId, policy))
                            friendlyCount++;
                }
                else if (dState.SeenPeers != null)
                {
                    foreach (var ps in dState.SeenPeers)
                        if (ps.SiteId == siteId && tick - ps.Tick < World.Retention &&
                            !IsExcludedPeer(id, ps.ActorId, siteId, policy))
                            friendlyCount++;
                }

                long baseScore = policy.GatheringWeight + Math.Min(friendlyCount, 4) * 15L;
                int affectBps = Math.Clamp(10_000 + (morale - 50) * 35 - resentment * 30 - (stress + grief) * 20, 5_000, 14_000);
                long raw = baseScore * affectBps / 10_000L;
                raw = PreferenceMultiplier(dState, "site", siteId, raw);
                raw += siteMemoryValence.GetValueOrDefault(siteId) + Standing(siteId);
                raw -= route.Distance * 12L;
                if (raw <= 0) continue;

                long clamped = Math.Clamp(raw, 1L, MaxDiscretionaryScore);
                var cand = new DiscretionaryIntent("gathering", siteId, tick, clamped);
                Consider(raw, route.Distance, 1, siteId, cand, route.Distance > 0 ? route : null, null);
            }
        }

        // 4C. Evaluate opt-in discretionary self-maintenance actions.
        if (policy.SelfMaintenanceWeight > 0)
        {
            foreach (var option in DiscretionaryOptions(mind, actor, identity, known, routes, policy, hazardActive, departCap))
            {
                if (inCooldown && !(mind.Progress is { State: "ready" } rpd &&
                    rpd.ActionId == option.Rule.ActionId && rpd.TargetId == option.Target.TargetId))
                    continue;
                int firstCost = option.Route.Distance == 0 ? option.Rule.Duration : Travel(known[mind.Place], option.Route.First);
                if (tick + firstCost > departCap || !inTime(option.Route, option.Rule.Duration)) continue;
                long needRelief = 0;
                foreach (var e in option.Rule.Effects)
                {
                    var st = actor.Levels.First(l => l.NeedId == e.NeedId);
                    var nr = needs[e.NeedId];
                    int cur = Level(st, tick);
                    int next = Math.Clamp(cur + e.Delta, 0, nr.Capacity);
                    if (e.Delta > 0) needRelief += Math.Max(0, next - cur) * nr.Weight / Math.Max(1, nr.Capacity / 25);
                }
                long baseScore = policy.SelfMaintenanceWeight + needRelief;
                int effort = option.Rule.Cost + option.Rule.Duration;
                int affectBps = 10_000 + (morale - 50) * 15;
                if (effort <= 3) affectBps += (stress + grief + resentment) * 35;
                else affectBps -= (stress + grief) * 25;
                affectBps = Math.Clamp(affectBps, 6_000, 14_000);
                long raw = baseScore * affectBps / 10_000L;
                raw = Expected(mind, option, raw);
                raw = PreferenceMultiplier(dState, "action", option.Rule.ActionId, raw);
                if (option.Rule.Family is string actFam)
                {
                    int famBps = FamilyPreferenceBps(id, actFam, tick);
                    if (famBps != 10_000) raw = Math.Max(1L, raw * famBps / 10_000L);
                }
                raw += siteMemoryValence.GetValueOrDefault(option.Route.Place) + Standing(option.Route.Place);
                raw -= option.Rule.Cost + option.Route.Distance * 12L;
                if (raw <= 0) continue;

                long clamped = Math.Clamp(raw, 1L, MaxDiscretionaryScore);
                var cand = new DiscretionaryIntent("selfMaintenance", option.Route.Place, tick, clamped,
                    ActionId: option.Rule.ActionId, TargetId: option.Target.TargetId);
                string key = option.Rule.ActionId + "/" + option.Target.TargetId;
                Consider(raw, option.Route.Distance, 2, key, cand,
                    option.Route.Distance > 0 ? option.Route : null,
                    option.Route.Distance == 0 ? new(option, clamped) : null);
            }
        }

        // 4D. Somebody they like is leaving, and they go along. How far it is doesn't matter to them, only whom they're with.
        if (!inCooldown && policy.CompanyWeight is > 0 and int much && setOut.TryGetValue(mind.Place, out var leaving))
        {
            foreach (string peerId in leaving)
            {
                if (peerId == id || WayWith(mind, actor, peerId, known, policy, hazardActive, departCap, inTime, ref back) is not { } way) continue;
                long raw = Drawn(peerId, much) + peerMemoryValence.GetValueOrDefault(peerId) + Standing(way.Place, peerId);
                if (raw > 0) Consider(raw, way.Distance, 3, peerId, new("goAlong", way.Place, tick, Math.Clamp(raw, 1L, MaxDiscretionaryScore), PeerActorId: peerId), way, null);
            }
        }

        // Free time is when they do what they like.
        if (bestIntent != null && Judges)
            (bestIntent, bestRoute, bestPlan) = Favourite(id, ideas.OrderByDescending(i => ReferenceEquals(i.What.What, bestIntent)).ToArray(), Taste * 100);
        if (bestIntent != null)
        {
            updatedMind = mind with
            {
                Discretionary = dState with { Active = bestIntent, LastPreemptReason = null },
                Choice = new(tick, "discretionary", bestIntent.Kind, null, bestIntent.Score)
            };
            DiscretionaryDelta?.Invoke(tick, "discretionaryStarted", id, bestIntent.TargetSiteId, bestIntent.Kind,
                bestIntent.PeerActorId ?? bestIntent.ActionId ?? bestIntent.TargetSiteId, bestIntent.Score);
            if (bestRoute != null)
            {
                discretionaryWalk = true;
                return (bestRoute, null, null);
            }
            if (bestPlan != null) return (null, bestPlan, null);

            long nextDwell = Math.Min(tick + policy.DwellTicks, departCap);
            var dwellingActive = bestIntent with { DwellUntil = nextDwell };
            updatedMind = updatedMind with { Discretionary = updatedMind.Discretionary! with { Active = dwellingActive } };
            long dwellDelay = ComputeSleepDelay(updatedMind, actor, wants: false, blockedForShelter: false, depart, identity, directory);
            long dwellWake = tick + dwellDelay;
            updatedMind = updatedMind with
            {
                Due = dwellWake,
                Priority = Urgency(updatedMind.Profile, dwellWake),
                Choice = new(tick, "discretionary", bestIntent.Kind, nextDwell, bestIntent.Score)
            };
            return (null, null, updatedMind);
        }

        // 4E. Optional safe exploration if enabled and idle (emits standard "explore" purpose, not "discretionary").
        if (!inCooldown && policy.AllowExplore && !hazardActive)
        {
            var frontier = routes.FirstOrDefault(r => r.Distance > 0 && !known.ContainsKey(r.Place) &&
                !retiredSites.Contains(r.Place) &&
                !IsSiteExcludedForDiscretionary(id, r.Place, known, policy, hazardActive, isOrigin: false) &&
                tick + Travel(known[mind.Place], r.First) <= departCap && inTime(r, 0));
            if (frontier != null)
            {
                updatedMind = mind with
                {
                    Choice = new(tick, "discretionary", "explore", null, 1),
                    Discretionary = dState with { LastDiscretionaryTick = tick }
                };
                return (frontier, null, null);
            }
        }

        return (null, null, null);
    }

    // Those they give way to, where they see them now or have seen them last.
    private List<(string Peer, string Site, int Way)> WaryOf(string id, Mind mind, DiscretionaryState state)
    {
        // What they've seen has just been brought up to date.
        return [.. (state.SeenPeers ?? []).Select(s => (Peer: s.ActorId, Site: s.SiteId, Way: society!.WayWith(id, s.ActorId, tick))).Where(p => p.Way < 0)];
    }

    private IEnumerable<Option> DiscretionaryOptions(
        Mind mind,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        DiscretionaryPolicy policy,
        bool hazardActive,
        long departCap)
    {
        foreach (var route in routes)
        {
            if (!known.TryGetValue(route.Place, out var sight)) continue;
            if (IsSiteExcludedForDiscretionary(identity.ActorId, route.Place, known, policy, hazardActive, route.Distance == 0))
                continue;
            foreach (var target in sight.Targets)
            {
                if (route.Place != mind.Place &&
                    SensorSightingDisproven?.Invoke(identity.ActorId, target.TargetId, route.Place, sight.Tick, tick) == true)
                    continue;
                if (!byResource.TryGetValue(target.ResourceId, out var rules)) continue;
                foreach (var original in rules)
                {
                    var rule = original;
                    if (rule.Discretionary != true || rule.AgreementOnly == true) continue;
                    if (mind.Progress is { State: "paused" or "ready" } p &&
                        p.ActionId == rule.ActionId && p.TargetId == target.TargetId)
                    {
                        if (p.State != "ready" || p.Version != rule.Version) continue;
                        rule = Remaining(rule, p.Completed);
                    }
                    if (target.Available < rule.Units ||
                        (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag)))
                        continue;
                    if (actor.Avoid is { } avoid && avoid.Until > tick && avoid.TargetId == target.TargetId &&
                        avoid.ActionId == rule.ActionId && avoid.Version == rule.Version)
                        continue;
                    if (IsSuppressed(mind, rule.ActionId, rule.Version, target.TargetId))
                        continue;
                    if (!rule.Effects.All(e => actor.Levels.Any(l => l.NeedId == e.NeedId))) continue;
                    rule = AsTheySeeIt(mind, actor, rule);
                    long finish = tick + route.Distance + rule.Duration;
                    if (finish > MaxTick || finish > departCap) continue;
                    if (rule.Effects.Any(e => e.Delta < 0 &&
                        Level(actor.Levels.First(l => l.NeedId == e.NeedId), finish) + e.Delta < 0))
                        continue;
                    long needHorizon = tick + route.Distance + (rule.Divisible == true ? 1 : rule.Duration);
                    if (actor.Levels.Any(l => needs[l.NeedId].Decay > 0 &&
                        Level(l, needHorizon) * 100 < needs[l.NeedId].Capacity * Bothers(mind.Profile, l.NeedId)))
                        continue;
                    int floor = Math.Max(rule.ReserveFloor ?? 0, policy.MinStockReserve);
                    if (IsTargetProtectedForDiscretionary(target.TargetId, rule.Units, floor,
                        route.Distance == 0, target.Available))
                        continue;
                    yield return new(route, target, rule);
                }
            }
        }
    }

    private Option? ResolveActiveMaintenanceOption(
        Mind mind,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        Dictionary<string, Route> routeMap,
        DiscretionaryPolicy policy,
        bool hazardActive,
        long departCap,
        DiscretionaryIntent active)
    {
        if (active.ActionId == null || active.TargetId == null) return null;
        if (!actions.TryGetValue(active.ActionId, out var original) || original.Discretionary != true || original.AgreementOnly == true)
            return null;
        var rule = original;
        if (!routeMap.TryGetValue(active.TargetSiteId, out var route) || !known.TryGetValue(route.Place, out var sight))
            return null;
        if (IsSiteExcludedForDiscretionary(identity.ActorId, route.Place, known, policy, hazardActive, route.Distance == 0))
            return null;
        var target = sight.Targets.FirstOrDefault(t => t.TargetId == active.TargetId &&
            (route.Place == mind.Place ||
             SensorSightingDisproven?.Invoke(identity.ActorId, t.TargetId, route.Place, sight.Tick, tick) != true));
        if (target == null || target.ResourceId != rule.ResourceId) return null;
        if (mind.Progress is { State: "paused" or "ready" } p &&
            p.ActionId == rule.ActionId && p.TargetId == target.TargetId)
        {
            if (p.State != "ready" || p.Version != rule.Version) return null;
            rule = Remaining(rule, p.Completed);
        }
        if (target.Available < rule.Units) return null;
        if (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag)) return null;
        if (actor.Avoid is { } avoid && avoid.Until > tick && avoid.TargetId == target.TargetId &&
            avoid.ActionId == rule.ActionId && avoid.Version == rule.Version)
            return null;
        if (IsSuppressed(mind, rule.ActionId, rule.Version, target.TargetId))
            return null;
        long finish = tick + route.Distance + rule.Duration;
        if (finish > MaxTick || finish > departCap) return null;
        if (!rule.Effects.All(e => actor.Levels.Any(l => l.NeedId == e.NeedId))) return null;
        rule = AsTheySeeIt(mind, actor, rule);
        if (rule.Effects.Any(e => e.Delta < 0 &&
            Level(actor.Levels.First(l => l.NeedId == e.NeedId), finish) + e.Delta < 0))
            return null;
        long needHorizon = tick + route.Distance + (rule.Divisible == true ? 1 : rule.Duration);
        if (actor.Levels.Any(l => needs[l.NeedId].Decay > 0 &&
            Level(l, needHorizon) * 100 < needs[l.NeedId].Capacity * Bothers(mind.Profile, l.NeedId)))
            return null;
        int floor = Math.Max(rule.ReserveFloor ?? 0, policy.MinStockReserve);
        if (IsTargetProtectedForDiscretionary(target.TargetId, rule.Units, floor, route.Distance == 0, target.Available))
            return null;
        return new(route, target, rule);
    }

    private static bool LeftForShelterOrWork(PendingStep step) => step.Purpose == "shelter" || step.Work != null;

    // Before #390 an actor could leave a visit, or the way to one, for shelter or work without ending it. The save kept both.
    // Runs once the whole save has been checked, so it hides nothing that has to be refused.
    private void EndLeftVisits()
    {
        foreach (var m in minds.Values.ToArray())
        {
            if (m is not { Step: { } step, Discretionary: { Active: { } visit } d } || !LeftForShelterOrWork(step)) continue;
            long left = step.Work?.Started ?? m.Choice?.Tick ?? tick;
            minds[m.Profile.ActorId] = m with
            {
                Discretionary = d with
                {
                    Active = null,
                    LastDiscretionaryTick = Math.Clamp(left, Math.Max(visit.StartedTick, d.LastDiscretionaryTick ?? 0), tick),
                    LastPreemptReason = step.Work == null ? "hazard"
                        : batches[step.Work.OrderId].ShortageTicketId != null ? "shortage" : "order"
                }
            };
        }
    }

    private void ValidateDiscretionary(Mind m, HashSet<string> knownMindIds)
    {
        if (m.RetiredAt != null)
        {
            Require(m.Discretionary == null, "Retired actor cannot retain discretionary state.");
            return;
        }
        if (m.Discretionary is not { } d) return;
        string id = m.Profile.ActorId;
        Require(d.Revision >= 0, "Invalid discretionary revision.");
        NormalizeDiscretionaryPolicy(d.Policy, restoring: true);
        if (d.LastDiscretionaryTick is long ldt)
            Require(ldt >= 0 && ldt <= tick, "Invalid last discretionary tick.");
        if (d.LastPreemptReason != null)
            ModuleCatalog.CheckId(d.LastPreemptReason, "reason");
        if (d.SeenPeers != null)
        {
            // Those they give way to come on top of the others, so there's no fixed limit. Nobody is in it twice.
            Require(d.SeenPeers.Length > 0, "Invalid saved seenPeers length.");
            string? prev = null;
            foreach (var ps in d.SeenPeers)
            {
                ArgumentNullException.ThrowIfNull(ps);
                ModuleCatalog.CheckId(ps.ActorId, "actorId");
                ModuleCatalog.CheckId(ps.SiteId, "siteId");
                Require(ps.ActorId != id && knownMindIds.Contains(ps.ActorId) && sites.ContainsKey(ps.SiteId) &&
                        ps.Tick >= 0 && ps.Tick <= tick &&
                        (prev == null || string.CompareOrdinal(prev, ps.ActorId) < 0),
                    "Invalid or unsorted saved seenPeer.");
                prev = ps.ActorId;
            }
        }
        if (d.Preferences != null)
        {
            Require(d.Preferences.Length is > 0 and <= MaxDiscretionaryPrefs, "Invalid saved discretionary preferences length.");
            (string Kind, string Key)? prev = null;
            foreach (var p in d.Preferences)
            {
                ArgumentNullException.ThrowIfNull(p);
                ModuleCatalog.CheckId(p.Key, "key");
                Require(p.Kind is "peer" or "site" or "action" &&
                        p.Wins is >= 0 and <= 64 && p.Losses is >= 0 and <= 64 &&
                        p.Wins + p.Losses is > 0 and <= 64 &&
                        p.LastTick >= 0 && p.LastTick <= tick,
                    "Invalid saved discretionary preference.");
                bool knownKey = p.Kind switch
                {
                    "peer" => p.Key != id && knownMindIds.Contains(p.Key),
                    "site" => sites.ContainsKey(p.Key),
                    _ => actions.ContainsKey(p.Key)
                };
                Require(knownKey, "Unknown key in saved discretionary preference.");
                if (prev is { } pr)
                {
                    int cmpKind = string.CompareOrdinal(pr.Kind, p.Kind);
                    Require(cmpKind < 0 || (cmpKind == 0 && string.CompareOrdinal(pr.Key, p.Key) < 0),
                        "Unsorted or duplicate saved discretionary preference.");
                }
                prev = (p.Kind, p.Key);
            }
        }
        if (d.Active is { } act)
        {
            ModuleCatalog.CheckId(act.TargetSiteId, "siteId");
            Require(act.Kind is "socialVisit" or "gathering" or "selfMaintenance" or "goAlong" && act.Together is null or true && (act.Together == null || act.Kind == "goAlong") &&
                    sites.ContainsKey(act.TargetSiteId) &&
                    act.StartedTick >= 0 && act.StartedTick <= tick &&
                    act.Score is >= 1 and <= MaxDiscretionaryScore,
                "Invalid active discretionary intent.");
            if (act.DwellUntil is long du)
                Require((m.Step == null || LeftForShelterOrWork(m.Step)) && act.ActionId == null &&
                        du >= act.StartedTick && du <= MaxTick && du - tick <= 32,
                    "Invalid active discretionary dwell window.");
            switch (act.Kind)
            {
                case "socialVisit" or "goAlong":
                    Require(act.PeerActorId != null && act.PeerActorId != id && knownMindIds.Contains(act.PeerActorId) &&
                            act.ActionId == null && act.TargetId == null,
                        "Invalid active socialVisit or goAlong intent.");
                    break;
                case "gathering":
                    Require(act.PeerActorId == null && act.ActionId == null && act.TargetId == null,
                        "Invalid active gathering intent.");
                    break;
                case "selfMaintenance":
                    Require(act.PeerActorId == null && act.DwellUntil == null &&
                            act.ActionId != null && actions.TryGetValue(act.ActionId, out var aRule) &&
                            aRule.Discretionary == true &&
                            act.TargetId != null && targets.ContainsKey(act.TargetId),
                        "Invalid active selfMaintenance intent.");
                    if (m.Step?.ActionId != null)
                        Require(m.Step.ActionId == act.ActionId && m.Step.TargetId == act.TargetId,
                            "Pending discretionary step contradicts active intent.");
                    break;
            }
        }
        if (m.Step?.ActionId != null && actions[m.Step.ActionId].Discretionary == true)
            Require(d.Active is { Kind: "selfMaintenance" } sa &&
                    sa.ActionId == m.Step.ActionId && sa.TargetId == m.Step.TargetId,
                "Missing active discretionary record for running action.");
    }

    internal DiscretionaryStatusView DiscretionaryStatus(DiscretionaryQuery query, ActorIdentities directory)
    {
        _ = World;
        ArgumentNullException.ThrowIfNull(query);
        if (query.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");

        var list = new List<DiscretionaryActorView>();
        IEnumerable<string> ids = query.ActorId != null
            ? (minds.ContainsKey(query.ActorId) ? [query.ActorId] : [])
            : discretionaryActors.Order(StringComparer.Ordinal);
        foreach (string id in ids)
        {
            var m = minds[id];
            if (m.RetiredAt != null) continue;
            if (m.Discretionary is not { } d) continue;
            if (query.ActiveOnly && d.Active == null) continue;

            string? preempt = null;
            bool hostSuggest = false;
            if (NetworkTransit?.Invoke(id) != true && !HasSustainedOccupancy(id))
            {
                bool activeAction = IsRunningDiscretionaryAction(m);
                bool activeWalk = m.Step is { ActionId: null, Purpose: "discretionary" };
                if (activeAction || activeWalk || d.Active != null)
                    preempt = GetPreemptionReason(m, directory);
                if (preempt != null && HostExecutes(m) && !m.Waiting && m.Step != null && tick < m.Due &&
                    activeAction && m.Step.Setting == null && m.Progress?.State is not ("paused" or "ready") &&
                    actors[id].Last?.Intent is { CanInterrupt: true } intent &&
                    actions[intent.ActionId].Divisible == true &&
                    !laws.ContainsKey(actions[intent.ActionId].ResourceId) &&
                    detachedAt.GetValueOrDefault(intent.TargetId) <= (intent.MapRevision ?? 0))
                {
                    hostSuggest = true;
                }
            }

            list.Add(new(
                id,
                m.Place,
                d.Revision,
                d.Policy with { GatheringTags = d.Policy.GatheringTags?.ToArray() },
                d.LastDiscretionaryTick,
                d.Active,
                d.SeenPeers?.ToArray() ?? [],
                d.Preferences?.ToArray() ?? [],
                d.LastPreemptReason,
                hostSuggest,
                preempt));
        }
        return new(tick, [.. list]);
    }
}
