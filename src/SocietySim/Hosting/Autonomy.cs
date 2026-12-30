namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    private Habitat? habitat;
    internal const int MaxSites = 2048;
    internal const int MaxNeighborsPerSite = 64;
    internal const int MaxTargetsPerSite = 256;
    internal const int MaxHabitatChanges = 65_536;
    private readonly Dictionary<string, Site> sites = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TrialLaw> laws = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), Passage> passages = new();
    private readonly ActorTable<Mind> minds = new();
    private readonly SortedSet<Wake> queue = [];
    private AdvanceRequest? lastRequest;
    private AdvanceResult? lastBatch;
    private int waiting;
    private Habitat World => habitat ?? throw new InvalidOperationException("Call setupAutonomy first.");

    public bool Setup(Habitat input) => Install(input, false);

    private bool Install(Habitat input, bool restoring)
    {
        ArgumentNullException.ThrowIfNull(input);
        Require(input.Sites is { Length: > 0 and <= MaxSites } && input.Retention is > 0 and <= MaxCost &&
            input.Execution is "sim" or "host" or "mixed" && (input.Trials?.Length ?? 0) <= 32, "Invalid habitat limits or execution mode.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var map = new List<Site>();
        foreach (var site in input.Sites)
        {
            ArgumentNullException.ThrowIfNull(site);
            ModuleCatalog.CheckId(site.SiteId, "siteId");
            if (restoring) Require(site.Sheltered != false, "Invalid saved site shelter flag.");
            Require(names.Add(site.SiteId) && site.Neighbors is { Length: <= MaxNeighborsPerSite } &&
                site.Targets is { Length: <= MaxTargetsPerSite },
                "Duplicate site or invalid site size.");
            foreach (string id in site.Targets)
            {
                ModuleCatalog.CheckId(id, "targetId");
                Require(placed.Add(id), "A target may occupy only one site.");
            }
            var tags = NormalizeSiteTags(site.Tags, restoring);
            var attributes = Levels(site.Attributes, MaxSiteAttributes, MaxPoints, "attributes");
            Require(!restoring || Same(attributes, site.Attributes), "Invalid saved site attributes.");
            map.Add(new(site.SiteId, site.Neighbors.Order(StringComparer.Ordinal).ToArray(),
                site.Targets.Order(StringComparer.Ordinal).ToArray())
            {
                Sheltered = site.Sheltered == true ? true : null,
                Tags = tags,
                Attributes = attributes,
                Relations = site.Relations is { Length: > 0 } ? site.Relations : null
            });
        }
        foreach (var site in map)
            Require(site.Neighbors.All(s => s != site.SiteId && names.Contains(s)) &&
                site.Neighbors.Distinct(StringComparer.Ordinal).Count() == site.Neighbors.Length, "Invalid or duplicate exit.");
        var related = map.ToDictionary(s => s.SiteId, StringComparer.Ordinal);
        AddRelations(related, restoring);
        var experiments = input.Trials ?? [];
        var trialIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var law in experiments)
        {
            ArgumentNullException.ThrowIfNull(law);
            ModuleCatalog.CheckId(law.ResourceId, "resourceId");
            Require(trialIds.Add(law.ResourceId) && law.Leverage is > 0 and <= 10000 &&
                law.Resistance > 0 && law.Resistance <= law.Leverage * 100, "Invalid trial law.");
        }
        if (restoring) Require(input.AttributeCauses != false, "Invalid saved attribution flag.");
        var normalized = input with { Sites = related.Values.OrderBy(s => s.SiteId, StringComparer.Ordinal).ToArray(),
            Trials = experiments.OrderBy(t => t.ResourceId, StringComparer.Ordinal).ToArray(),
            AttributeCauses = input.AttributeCauses == true ? true : null };
        if (habitat != null)
        {
            Require(Hash(normalized) == Hash(habitat), "This world already has a different habitat.");
            return false;
        }
        Require(restoring || pending == 0, "Settle pending manual actions first.");
        habitat = normalized;
        foreach (var site in normalized.Sites) sites.Add(site.SiteId, site);
        foreach (var law in normalized.Trials) laws.Add(law.ResourceId, law);
        return true;
    }

    // In each tick, first everybody arrives or gets done with something. Then they think, and if anybody here likes company, those with free time do it after the others.
    // Otherwise it would depend on their names who comes along.
    private static Wake Key(Mind mind) =>
        new(mind.Due, mind.Step != null ? 0 : mind.Priority < 0 ? 2 : 1, mind.Priority, mind.Profile.ActorId);

    private int Urgency(Enrollment profile, long at)
    {
        int peak = 0;
        foreach (var state in actors[profile.ActorId].Levels)
        {
            var rule = needs[state.NeedId];
            int missing = rule.Capacity - Level(state, at);
            peak = Math.Max(peak, 1000 * missing / rule.Capacity * rule.Weight);
        }
        return peak + profile.Importance;
    }

    private void Validate(Enrollment profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ModuleCatalog.CheckId(profile.ActorId, "actorId");
        ModuleCatalog.CheckId(profile.Home, "home");
        Require(actors.ContainsKey(profile.ActorId) && sites.ContainsKey(profile.Home), "Unknown home or actor without needs.");
        Require(profile.Threshold is > 0 and <= 100 && profile.Importance is >= 0 and <= 1000, "Invalid motivation.");
    }

    public bool Enroll(Enrollment profile)
    {
        _ = World;
        Validate(profile);
        profile = NormalizeEnrollment(profile, restoring: false);
        if (minds.TryGetValue(profile.ActorId, out var prior))
        {
            Require(prior.Profile == profile, "Conflicting enrollment.");
            return false;
        }
        ActorLimit.Require(minds.Count);
        Require(!retiredSites.Contains(profile.Home),"Cannot start at a retired site.");
        var actor = actors[profile.ActorId];
        Require(actor.Last?.State != "pending" && (actor.Last?.Turn ?? 0) < long.MaxValue - MaxTick,
            "Actor cannot enter autonomous scheduling.");
        var mind = new Mind(profile, profile.Home, tick, 0, Urgency(profile, tick), [], [], [])
        {
            Owner = World.Execution == "mixed" ? InitialOwner : null,
            Discretionary = profile.Discretionary == null ? null : new DiscretionaryState(0, profile.Discretionary)
        };
        minds.Add(profile.ActorId, mind);
        TrackDiscretionaryActor(mind);
        PlaceContact(mind, true);
        queue.Add(Key(mind));
        ShareNewsWith(profile.ActorId);
        return true;
    }

    public bool MoveHome(HomeMove move)
    {
        _ = World;
        ArgumentNullException.ThrowIfNull(move);
        ModuleCatalog.CheckId(move.ActorId, "actorId");
        ModuleCatalog.CheckId(move.Home, "home");
        Require(minds.TryGetValue(move.ActorId, out var mind), "Unknown autonomous actor.");
        if (mind!.Moved is { } last && last == new MovedHome(move.Home, move.Revision)) return false;
        Require(move.Revision > 0 && move.Revision - 1 == (mind.Moved?.Revision ?? 0), "Expected next home revision.");
        Require(mind.RetiredAt == null, "Actor has departed.");
        Require(sites.ContainsKey(move.Home) && !retiredSites.Contains(move.Home), "Unknown or retired home.");
        // Whatever they're doing goes on. If they only wait for something to do, they can set off now.
        WakeDecision(mind, mind with { Moved = new(move.Home, move.Revision) });
        return true;
    }

    // Where somebody thinks that a person lives. Whoever follows the news about homes goes by that. Otherwise everybody knows.
    private string LivesAt(string who, Mind person) =>
        person.Moved == null || !FollowsHomes ? person.Home : HomeFor(who, person.Profile.ActorId) is { } heard && sites.ContainsKey(heard) ? heard : person.Profile.Home;

    public bool ChangePassage(Passage change)
    {
        _ = World;
        ArgumentNullException.ThrowIfNull(change);
        ModuleCatalog.CheckId(change.From, "from");
        ModuleCatalog.CheckId(change.To, "to");
        Require(sites.ContainsKey(change.From) && Map.HasExit(change.From, change.To), "Unknown passage.");
        var key = (change.From, change.To);
        var prior = passages.GetValueOrDefault(key);
        if (prior == change) return false;
        Require(change.Revision > 0 && change.Revision - 1 == (prior?.Revision ?? 0), "Expected next passage revision.");
        passages[key] = change;
        if (change.Open)
        {
            if (hazards.Count > 0) OnShelterTopologyChanged(change.From, clearCheckedSites: true);
            WakeDueAssetHoldersOnMapChange();
            WakeAllSustained();
        }
        return true;
    }

    private bool Open(string from, string to) => !retiredSites.Contains(to) && !disconnected.Contains((from,to)) &&
        (passages.GetValueOrDefault((from, to))?.Open ?? true);

    private bool OpenFor(string actorId, string from, string to) =>
        Open(from, to) && !HiddenFrom(actorId, from, to);

    // Nobody sees a way that a border closes to them, or whether it's still there.
    private bool HiddenFrom(string actorId, string from, string to) => RegionTransitBlocked?.Invoke(actorId, from, to) == true;

    internal void WakeForRegionSites(HashSet<string> affectedSites, long wakeTick)
    {
        if (affectedSites.Count == 0 || habitat == null || minds.Count == 0) return;
        long wakeAt = Math.Max(tick, wakeTick);
        // Many can be at the same place or remember it, so its answer is kept.
        var leading = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool LeadsToOne(string siteId)
        {
            if (!leading.TryGetValue(siteId, out bool leads))
                leading.Add(siteId, leads = sites.ContainsKey(siteId) && affectedSites.Any(to => Map.HasExit(siteId, to)));
            return leads;
        }
        foreach (string siteId in affectedSites)
            WakeSustainedAtSite(siteId, wakeAt);
        foreach (string id in minds.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[id];
            if (m.RetiredAt != null || NetworkTransit?.Invoke(id) == true) continue;
            if (activeSustainedByActor.TryGetValue(id, out var susOcc) && susOcc.State == "releasing") continue;
            bool relevant =
                affectedSites.Contains(m.Place) ||
                affectedSites.Contains(m.Home) ||
                carrying.ContainsKey(id) ||
                HasBorrowedAsset(id) ||
                m.Goals != null ||
                m.Directions != null ||
                LeadsToOne(m.Place) ||
                m.Sightings.Any(s => affectedSites.Contains(s.SiteId) || LeadsToOne(s.SiteId));
            if (!relevant) continue;

            if (!HostExecutes(m) && IsRunningDiscretionaryAction(m) &&
                affectedSites.Contains(m.Place) &&
                RegionOperationBlocked?.Invoke(id, m.Place) == true)
            {
                TryPreemptDiscretionaryStep(m, "policy");
                continue;
            }

            if (m.Step == null && !m.Waiting && DecidesAt(m) > wakeAt && queue.Contains(Key(m)))
            {
                queue.Remove(Key(m));
                var woken = m with { Due = wakeAt, Priority = Urgency(m.Profile, wakeAt) };
                minds[id] = woken;
                queue.Add(Key(woken));
            }
        }
    }

    internal IEnumerable<(long Tick, string SiteId)> OwnSightingsAtOrBefore(
        string actorId,
        string? targetId,
        string? siteId,
        string? regionId,
        long asOfTick,
        Func<string, string?>? siteToRegion)
    {
        if (!minds.TryGetValue(actorId, out var mind) || mind.RetiredAt != null)
            yield break;
        if (tick <= asOfTick &&
            (siteId == null || mind.Place == siteId) &&
            (regionId == null || siteToRegion?.Invoke(mind.Place) == regionId) &&
            (targetId == null || (sites.ContainsKey(mind.Place) &&
                                  !detached.Contains(targetId) && Map.HasTarget(mind.Place, targetId))))
        {
            yield return (tick, mind.Place);
        }
        foreach (var s in mind.Sightings)
        {
            if (s.Tick > asOfTick || tick - s.Tick >= World.Retention) continue;
            if (siteId != null && s.SiteId != siteId) continue;
            if (regionId != null && siteToRegion?.Invoke(s.SiteId) != regionId) continue;
            if (targetId != null && !s.Targets.Any(t => t.TargetId == targetId)) continue;
            yield return (s.Tick, s.SiteId);
        }
    }

    internal void WakeForSensorAffiliation(
        string affiliationId,
        HashSet<string> affectedSites,
        long wakeTick,
        ActorIdentities ids,
        bool wakeAllAffiliationSites = false)
    {
        if (habitat == null || minds.Count == 0) return;
        long wakeAt = Math.Max(tick, wakeTick);
        foreach (string id in minds.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[id];
            if (m.RetiredAt != null || NetworkTransit?.Invoke(id) == true) continue;
            var affs = ids.AffiliationsUnsafe(id);
            if (affs == null || Array.BinarySearch(affs, affiliationId, StringComparer.Ordinal) < 0) continue;
            if (activeSustainedByActor.TryGetValue(id, out var susOcc) && susOcc.State == "releasing") continue;
            bool relevant = wakeAllAffiliationSites || affectedSites.Count == 0 ||
                affectedSites.Contains(m.Place) ||
                affectedSites.Contains(m.Home) ||
                m.Sightings.Any(s => affectedSites.Contains(s.SiteId));
            if (!relevant) continue;
            if (m.Step == null && !m.Waiting && DecidesAt(m) > wakeAt && queue.Contains(Key(m)))
            {
                queue.Remove(Key(m));
                var woken = m with { Due = wakeAt, Priority = Urgency(m.Profile, wakeAt) };
                minds[id] = woken;
                queue.Add(Key(woken));
            }
        }
    }

    internal void WakeForSupply(HashSet<string> affectedActors, HashSet<string> affectedSites, long wakeTick)
    {
        if (habitat == null || minds.Count == 0) return;
        if (affectedActors.Count == 0 && affectedSites.Count == 0) return;
        long wakeAt = Math.Max(tick, wakeTick);
        foreach (string siteId in affectedSites)
            WakeSustainedAtSite(siteId, wakeAt);
        foreach (string id in minds.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[id];
            if (m.RetiredAt != null || NetworkTransit?.Invoke(id) == true) continue;
            if (activeSustainedByActor.TryGetValue(id, out var susOcc) && susOcc.State == "releasing") continue;
            bool relevant =
                affectedActors.Contains(id) ||
                affectedSites.Contains(m.Place) ||
                affectedSites.Contains(m.Home) ||
                m.Sightings.Any(s => affectedSites.Contains(s.SiteId));
            if (!relevant) continue;
            if (m.Step == null && !m.Waiting && DecidesAt(m) > wakeAt && queue.Contains(Key(m)))
            {
                queue.Remove(Key(m));
                var woken = m with { Due = wakeAt, Priority = Urgency(m.Profile, wakeAt) };
                minds[id] = woken;
                queue.Add(Key(woken));
            }
        }
    }

    internal void WakeForDiplomacy(
        HashSet<string> wakeActors,
        HashSet<string> wakeSites,
        HashSet<string> wakeAffiliations,
        long wakeTick,
        ActorIdentities? ids,
        bool wakeAll = false)
    {
        if ((!wakeAll && wakeActors.Count == 0 && wakeSites.Count == 0 && wakeAffiliations.Count == 0) || habitat == null || minds.Count == 0) return;
        long wakeAt = Math.Max(tick, wakeTick);
        if (wakeAll)
        {
            foreach (string siteId in sites.Keys)
                WakeSustainedAtSite(siteId, wakeAt);
        }
        else
        {
            foreach (string siteId in wakeSites)
                WakeSustainedAtSite(siteId, wakeAt);
        }
        foreach (string id in minds.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[id];
            if (m.RetiredAt != null || NetworkTransit?.Invoke(id) == true) continue;
            if (activeSustainedByActor.TryGetValue(id, out var susOcc) && susOcc.State == "releasing") continue;
            bool affMatch = false;
            if (!wakeAll && wakeAffiliations.Count > 0 && ids != null)
            {
                var affs = ids.AffiliationsUnsafe(id);
                if (affs != null)
                {
                    foreach (string aff in affs)
                    {
                        if (wakeAffiliations.Contains(aff)) { affMatch = true; break; }
                    }
                }
            }
            bool relevant =
                wakeAll ||
                wakeActors.Contains(id) ||
                affMatch ||
                wakeSites.Contains(m.Place) ||
                wakeSites.Contains(m.Home);
            if (!relevant) continue;
            if (m.Step == null && !m.Waiting && DecidesAt(m) > wakeAt && queue.Contains(Key(m)))
            {
                queue.Remove(Key(m));
                var woken = m with { Due = wakeAt, Priority = Urgency(m.Profile, wakeAt) };
                minds[id] = woken;
                queue.Add(Key(woken));
            }
        }
    }

    internal void WakeForQueues(HashSet<string> wakeActors, HashSet<string> wakeSites, long wakeTick)
    {
        if ((wakeActors.Count == 0 && wakeSites.Count == 0) || habitat == null || minds.Count == 0) return;
        long wakeAt = Math.Max(tick, wakeTick);
        foreach (string siteId in wakeSites)
            WakeSustainedAtSite(siteId, wakeAt);
        foreach (string id in minds.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[id];
            if (m.RetiredAt != null || NetworkTransit?.Invoke(id) == true) continue;
            if (activeSustainedByActor.TryGetValue(id, out var susOcc) && susOcc.State == "releasing") continue;
            bool relevant =
                wakeActors.Contains(id) ||
                wakeSites.Contains(m.Place) ||
                wakeSites.Contains(m.Home);
            if (!relevant) continue;
            if (m.Step == null && !m.Waiting && DecidesAt(m) > wakeAt && queue.Contains(Key(m)))
            {
                queue.Remove(Key(m));
                var woken = m with { Due = wakeAt, Priority = Urgency(m.Profile, wakeAt) };
                minds[id] = woken;
                queue.Add(Key(woken));
            }
        }
    }

    // What a host reads is its own. The engine shares these lists between a site and everybody who has seen it.
    private static Sighting CopySighting(Sighting s) => s with
    {
        Hidden = null, Exits = [.. s.Exits], Targets = [.. s.Targets], Costs = s.Costs?.ToArray(), Closed = s.Closed?.ToArray(), Removed = s.Removed?.ToArray(),
        Tags = s.Tags?.ToArray(), Attributes = s.Attributes == null ? null : new(s.Attributes, StringComparer.Ordinal), Relations = s.Relations?.ToArray()
    };

    private static ShelterState? CopyShelter(ShelterState? s) => s == null ? null : s with
    {
        CheckedSites = s.CheckedSites?.ToArray(), Roads = CopyRoads(s.Roads)
    };
    private static ShelterRoads[]? CopyRoads(ShelterRoads[]? roads) => roads?.Select(r => r with { Exits = [.. r.Exits], Costs = r.Costs?.ToArray() }).ToArray();

    public AutonomyView Status(MindQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _ = World;
        Mind? actor = query.ActorId == null ? null : minds[query.ActorId];
        return new(tick, lastRequest?.Batch ?? 0, minds.Count, waiting, queue.Count == 0 ? null : queue.Min.Due,
            actor == null ? null : actor with
            {
                Sightings = actor.Sightings.Select(CopySighting).ToArray(),
                Techniques = [.. actor.Techniques], Experience = [.. actor.Experience], Stays = actor.Stays?.ToArray(), Storm = actor.Storm is { } storm ? storm with { Wind = [.. storm.Wind] } : null,
                Goals=actor.Goals?.ToArray(), Directions=actor.Directions?.ToArray(),
                Lookout=actor.Lookout is {} looks ? looks with { Needs=[.. looks.Needs], Places=[.. looks.Places] } : null,
                Help=actor.Help is {} h ? h with { Policy=CopyHelp(h.Policy) } : null,
                HelpConcerns=actor.HelpConcerns?.Select(CopyConcernState).ToArray(),
                Shelter=CopyShelter(actor.Shelter), Looked=CopyShelter(actor.Looked),
                WaitsAt=actor.WaitsAt is {} waits ? waits with { Roads=CopyRoads(waits.Roads) } : null,
                Discretionary=actor.Discretionary is {} disc ? CopyDiscretionaryState(disc) : null,
                Suppressions=actor.Suppressions?.ToArray(),
                Delayed=actor.Delayed is {} d ? d with { Pending=[.. d.Pending], Settled=[.. d.Settled] } : null
            });
    }

    private void Schedule(Mind mind, ActorIdentities? directory = null)
    {
        if (minds.TryGetValue(mind.Profile.ActorId, out var previous))
        {
            if (mind.Help!=null || mind.HelpConcerns!=null) mind=CheckRelief(mind, directory);
            IndexTeacher(previous, false);
            PlaceContact(previous, false);
        }
        PlaceContact(mind, true);
        minds[mind.Profile.ActorId] = mind;
        IndexTeacher(mind, true);
        if (mind.Waiting) waiting++;
        else queue.Add(Key(mind));
        if (previous != null && companions.Count > 0 && mind.Step?.Token != previous.Step?.Token) SeenByCompany(mind);
        if (mind.Step is not { ActionId: null } && (previous == null || previous.Place != mind.Place || previous.Step is { ActionId: null })) ShareNewsWith(mind.Profile.ActorId);
    }

    // Stable total order. Never move time past a deferred event, including midway through a tied group.
    public AdvanceResult Advance(AdvanceRequest request, string session, ActorIdentities directory, PersonalMemory? memory) =>
        Advance(request, session, directory, memory, out _);

    internal AdvanceResult Advance(AdvanceRequest request, string session, ActorIdentities directory, PersonalMemory? memory, out bool replayed)
    {
        BeginRounds();
        try { return AdvanceEvents(request, session, directory, memory, out replayed); }
        finally { EndRounds(); }
    }

    private AdvanceResult AdvanceEvents(AdvanceRequest request, string session, ActorIdentities directory, PersonalMemory? memory, out bool replayed)
    {
        replayed = false;
        ArgumentNullException.ThrowIfNull(request);
        if (World.Execution == "mixed")
        {
            CheckSession(session, request.SessionId);
            request = request with { SessionId = null };
        }
        else Require(request.SessionId == null, "Only mixed worlds use a session fence.");
        if (request == lastRequest)
        {
            replayed = true;
            return lastBatch! with { Events = [.. lastBatch!.Events] };
        }
        Require(request.Batch > 0 && request.Batch - 1 == (lastRequest?.Batch ?? 0), "Expected next autonomy batch.");
        Require(request.Until >= tick && request.Until <= MaxTick && request.Budget is > 0 and <= 512,
            "Invalid autonomy time or budget.");
        if (request.ContextId != null) ModuleCatalog.CheckId(request.ContextId, "contextId");
        if (hazards.Count > 0) RefreshHazards();
        if (replenishingTargets.Count > 0) RefreshTargetReplenishments();
        if (discretionaryActors.Count > 0) RefreshDiscretionaryPreemptions(directory);
        if (shortages.Count > 0) RefreshShortagePool(directory);
        if (assets.Count > 0) WakeDueAssetHolders();
        if (groups.Count > 0) ReviewGroups(directory);
        var events = new List<LifeEvent>();
        bool awaiting = false;
        bool refreshedAtUntil = false;
        while (events.Count < request.Budget)
        {
            long nextHazard = hazards.Count > 0 ? NextHazardEventTick(request.Until) : long.MaxValue;
            long nextPreempt = discretionaryActors.Count > 0 ? NextDiscretionaryPreemptTick(request.Until, directory) : long.MaxValue;
            long nextAsset = assets.Count > 0 ? NextAssetDueTick(request.Until) : long.MaxValue;
            long nextRegen = replenishingTargets.Count > 0 && HasOpenShortage() ? NextTargetReplenishmentTick(request.Until) : long.MaxValue;
            long nextEvent = Math.Min(Math.Min(nextHazard, nextPreempt), Math.Min(nextAsset, nextRegen));
            long nextQueue = queue.Count > 0 ? queue.Min.Due : long.MaxValue;
            if (!awaiting && nextEvent <= request.Until && nextEvent < nextQueue)
            {
                bool moved = nextEvent > tick;
                tick = nextEvent;
                bool refreshed = RefreshHazards();
                if (replenishingTargets.Count > 0) refreshed |= RefreshTargetReplenishments();
                if (discretionaryActors.Count > 0) refreshed |= RefreshDiscretionaryPreemptions(directory);
                if (assets.Count > 0) refreshed |= WakeDueAssetHolders();
                if (shortages.Count > 0 && nextEvent == request.Until && !refreshedAtUntil)
                {
                    refreshedAtUntil = true;
                    refreshed |= RefreshShortagePool(directory);
                }
                if (queue.Count > 0 && queue.Min.Due <= request.Until) continue;
                // A stop that changed nothing is no reason to give up while the clock still moves.
                if (nextEvent == request.Until || (!refreshed && !moved)) break;
                continue;
            }
            if (queue.Count == 0 || queue.Min.Due > request.Until)
            {
                if (awaiting || (shortages.Count == 0 && hazards.Count == 0 && discretionaryActors.Count == 0 && assets.Count == 0) || refreshedAtUntil) break;
                tick = request.Until;
                if (replenishingTargets.Count > 0) RefreshTargetReplenishments();
                refreshedAtUntil = true;
                bool anyWake = hazards.Count > 0 && RefreshHazards();
                if (discretionaryActors.Count > 0) anyWake |= RefreshDiscretionaryPreemptions(directory);
                if (assets.Count > 0) anyWake |= WakeDueAssetHolders();
                if (shortages.Count > 0) anyWake |= RefreshShortagePool(directory);
                if (!anyWake || queue.Count == 0 || queue.Min.Due > request.Until) break;
                continue;
            }
            var key = companions.Count > 0 ? InFront(queue.Min) : queue.Min;
            // Give the host a chance to settle before later events can consume a prerequisite.
            // A new batch deliberately defers any unanswered requests.
            if (awaiting && (key.Due != tick || key.Stage != 0)) break;
            queue.Remove(key);
            tick = key.Due;
            if (hazards.Count > 0) RefreshHazards();
            if (replenishingTargets.Count > 0) RefreshTargetReplenishments();
            if (discretionaryActors.Count > 0) RefreshDiscretionaryPreemptions(directory);
            if (shortages.Count > 0) RefreshShortagePool(directory);
            if (assets.Count > 0) WakeDueAssetHolders();
            var mind = minds[key.Actor];
            if (mind.Step == null)
            {
                var next = Think(mind, request.ContextId, directory, memory);
                if (hasFreeTime)
                {
                    // They've only found out that nothing else is to be done, and have talked to whoever is here and learned from them.
                    minds[key.Actor] = mind = mind with { Priority = mind.Priority - Last, ContactCursor = next.ContactCursor, Techniques = next.Techniques };
                    queue.Add(Key(mind));
                    continue;
                }
                if ((next.Help!=null || next.HelpConcerns!=null) && next.Turns>mind.Turns)
                    next=ConsiderHelp(next, directory);
                Schedule(next, directory);
                if (groups.Count > 0) SeeCounts(key.Actor, mind.Place, directory);
                string kind = next.Step?.Purpose ??
                    (next.Choice?.Tick == tick && next.Choice.Reason is "sustainedStart" or "sustainedRelease"
                        ? next.Choice.Reason
                        : Coordinator?.ReceivedAid(key.Actor,tick)==true ? "shared" :
                          next.Choice?.Reason == "discretionary" && next.Discretionary?.Active != null ? "discretionary" : "idle");
                events.Add(new(key.Actor, tick, kind, mind.Place, next.Step));
            }
            else if (HostExecutes(mind))
            {
                awaiting = true;
                Schedule(mind with { Waiting = true }, directory);
                events.Add(new(key.Actor, tick, "awaiting", mind.Place, mind.Step));
            }
            else events.Add(Finish(mind, true, directory, memory, null));
        }
        bool earlierHazard = hazards.Count > 0 && NextHazardEventTick(request.Until) < request.Until;
        bool earlierPreempt = discretionaryActors.Count > 0 && NextDiscretionaryPreemptTick(request.Until, directory) < request.Until;
        bool earlierAsset = assets.Count > 0 && NextAssetDueTick(request.Until) < request.Until;
        bool earlierRegen = replenishingTargets.Count > 0 && HasOpenShortage() && NextTargetReplenishmentTick(request.Until) < request.Until;
        bool caught = (!awaiting || tick == request.Until) && (queue.Count == 0 || queue.Min.Due > request.Until) && !earlierHazard && !earlierPreempt && !earlierAsset && !earlierRegen;
        if (caught)
        {
            tick = request.Until;
            if (replenishingTargets.Count > 0) RefreshTargetReplenishments();
            if ((shortages.Count > 0 || hazards.Count > 0 || discretionaryActors.Count > 0 || assets.Count > 0) && !refreshedAtUntil)
            {
                if (hazards.Count > 0) RefreshHazards();
                if (discretionaryActors.Count > 0) RefreshDiscretionaryPreemptions(directory);
                if (shortages.Count > 0) RefreshShortagePool(directory);
                if (assets.Count > 0) WakeDueAssetHolders();
                caught = (!awaiting || tick == request.Until) && (queue.Count == 0 || queue.Min.Due > request.Until) &&
                    (hazards.Count == 0 || NextHazardEventTick(request.Until) > request.Until) &&
                    (discretionaryActors.Count == 0 || NextDiscretionaryPreemptTick(request.Until, directory) > request.Until) &&
                    (assets.Count == 0 || NextAssetDueTick(request.Until) > request.Until) &&
                    (replenishingTargets.Count == 0 || !HasOpenShortage() || NextTargetReplenishmentTick(request.Until) > request.Until);
            }
        }
        lastRequest = request;
        lastBatch = new(request.Batch, tick, caught, waiting, events.ToArray());
        return lastBatch with { Events = [.. lastBatch.Events] };
    }

    public LifeEvent Respond(HostResult result, ActorIdentities directory, PersonalMemory? memory) =>
        Respond(result, directory, memory, out _);

    internal LifeEvent Respond(HostResult result, ActorIdentities directory, PersonalMemory? memory, out bool replayed)
    {
        ArgumentNullException.ThrowIfNull(result);
        Require(World.Execution == "host", "Only fixed host worlds accept respondAutonomy.");
        ModuleCatalog.CheckId(result.ActorId, "actorId");
        return ApplyReceipt(result, minds[result.ActorId], directory, memory, out replayed);
    }

    private LifeEvent ApplyReceipt(HostResult result, Mind mind, ActorIdentities directory, PersonalMemory? memory, out bool replayed)
    {
        if (mind.LastReceipt == result)
        {
            replayed = true;
            return mind.LastResult!;
        }
        replayed = false;
        Require(mind.Waiting && mind.Step?.Token == result.Token, "Unknown, premature or stale host receipt.");
        CheckElapsed(mind.Step!,result,tick);
        ValidateRejectionMetadata(result.Success, result.Disposition, result.RetryAfterTicks, result.ReasonCode);
        ValidateClampNeedUnderflow(result.Success, result.ClampNeedUnderflow);
        ValidateOutcomePending(mind, mind.Step!, result.Success, result.OutcomePending);
        return Finish(mind, result.Success, directory, memory, result);
    }

    private static void CheckElapsed(PendingStep step,HostResult receipt,long at)
    {
        Require((step.Work==null)==(receipt.Work==null),"Work receipt type mismatch.");
        Require((step.Asset==null)==(receipt.Asset==null),"Asset receipt type mismatch.");
        if (receipt.Elapsed is int elapsed)
            Require(step.TravelTicks is int duration && elapsed is >0 and <=10000 &&
                elapsed<=at-step.DueTick+duration,"Expected confirmed elapsed travel ticks.");
    }
}
