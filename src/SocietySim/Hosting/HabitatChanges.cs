namespace SocietySim.Hosting;

public sealed record HabitatChange(int Revision,string Kind,string SiteId,string? Other=null,int Cost=1)
{
    /// <summary>The number that measure or relate sets.</summary>
    public int? Value { get; init; }
    /// <summary>For relate: what this site is to the other one.</summary>
    public string? Relation { get; init; }
}
public sealed record RouteCost(string To,int Ticks);
public sealed record SiteQuery(string ActorId,string SiteId);
public sealed record SiteKnowledge(string State,int? TravelTicks=null,long? LastVisit=null);

public sealed partial class EngineSession
{
    public bool ReviseHabitat(HabitatChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        CheckForkMutation();
        bool applied = RecordApplied(Decisions.Revise(change), CurrentMaxTick(), "behavior", "reviseHabitat",
            siteId: change.SiteId, subjectId: change.Kind, referenceId: change.Other);
        if (applied && change.Kind is "measure" or "unmeasure") Decisions.SeeCounts(change.SiteId, identities!);
        return applied;
    }
    public SiteKnowledge KnownSite(SiteQuery query) => Decisions.KnownSite(query);
}

internal sealed partial class Behavior
{
    // Preserve the initial map and historical IDs. Only topology is replayed, never the population.
    private readonly List<HabitatChange> changes=[];
    private readonly HashSet<string> retiredSites=new(StringComparer.Ordinal);
    private readonly HashSet<(string,string)> disconnected=[];
    private readonly Dictionary<(string,string),int> travel=[];
    private readonly Dictionary<(string,string),int> brokenAt=[];
    private readonly HashSet<string> detached=new(StringComparer.Ordinal);
    private readonly Dictionary<string,int> detachedAt=new(StringComparer.Ordinal);
    private FoldedPast? foldedMap;
    private MapLists? mapLists;
    private MapLists Map => mapLists ??= new(sites, retiredSites, disconnected, detached);
    private int foldedThrough => foldedMap?.Through ?? 0;
    private MapPast? pastMap;
    internal int? RuntimeRetainHabitatChanges { get; set; }
    private Habitat? cachedTargetHabitat;
    private Dictionary<string, string>? targetSiteCache;
    internal int CurrentMapRevision => foldedThrough + changes.Count;
    internal int FoldedHabitatChanges => foldedThrough;

    private Dictionary<string, string>? EnsureTargetSiteCache()
    {
        if (habitat == null) return null;
        if (!ReferenceEquals(cachedTargetHabitat, habitat) || targetSiteCache == null)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string id in sites.Keys)
                foreach (string tid in Map.AllTargets(id))
                    map[tid] = id;
            targetSiteCache = map;
            cachedTargetHabitat = habitat;
        }
        return targetSiteCache;
    }

    internal bool Revise(HabitatChange c, bool restoring = false)
    {
        _=World;
        ArgumentNullException.ThrowIfNull(c);
        int? retain = !restoring && RuntimeRetainHabitatChanges is int r && r < MaxHabitatChanges ? r : null;
        if (c.Revision > 0 && c.Revision <= CurrentMapRevision)
        {
            // Some older changes are still held for the next fold. Reopening could drop them, so they don't count.
            Require(c.Revision > Math.Max(foldedThrough, retain is int newest ? CurrentMapRevision - newest : 0),
                "This habitat revision is older than the changes that are still known.");
            Require(changes[c.Revision - foldedThrough - 1] == c, "Conflicting habitat revision.");
            return false;
        }
        string id=c.SiteId;
        ModuleCatalog.CheckId(id,"site");
        bool needsOther=c.Kind is "connect" or "disconnect" or "attach" or "detach" or "tag" or "untag" or "measure" or "unmeasure" or "relate";
        if (needsOther) ModuleCatalog.CheckId(c.Other,"other");
        string b=c.Other??"";
        Require(!retiredSites.Contains(id), "This site is retired. A retired site ID can't be used again.");
        Require(CurrentMapRevision < int.MaxValue && c.Revision == CurrentMapRevision + 1 && needsOther == (c.Other != null) &&
            c.Cost is >=1 and <=10000 && (c.Kind=="connect" || c.Cost==1) &&
            (c.Kind is "measure" or "relate")==(c.Value!=null) && (c.Kind=="relate")==(c.Relation!=null) &&
            (sites.ContainsKey(id) || c.Kind=="add"),"Invalid habitat revision.");
        if (retain == null) HabitatChangeLimit.Require(changes.Count);
        if (!restoring)
        {
            if (c.Kind == "detach" && replenishingTargets.Contains(b))
                MaterializeTargetAt(b, tick);
            else if (c.Kind == "retire" && replenishingTargets.Count > 0)
            {
                foreach (string tid in Map.AllTargets(id).Where(replenishingTargets.Contains))
                    MaterializeTargetAt(tid, tick);
            }
        }
        ApplyHabitatChange(c, sites, retiredSites, disconnected, travel, brokenAt, detached, detachedAt, Map,
            checkRetireGuards: true, targetExists: targets.ContainsKey,
            activeCustodyAt: sId => batches.Values.Any(x => x.Deposit?.SiteId == sId || x.PickupSiteId == sId) || HasActiveCapacityAt(sId) || HasAvailableAssetAt(sId),
            activeOccupantAt: sId => minds.Values.Any(m => m.RetiredAt == null && m.Place == sId),
            targetSiteMap: c.Kind == "attach" ? EnsureTargetSiteCache() : null);
        if (retain is int keep) FoldHabitatChangesInMemory(keep);
        changes.Add(c);
        if (!restoring)
        {
            if (c.Kind == "attach" && targets.TryGetValue(b, out var attachStore) && attachStore.Replenishment is { } attRep)
                targets[b] = attachStore with { Replenishment = attRep with { LastTick = tick } };
            if (c.Kind == "detach" && shortages.Count > 0) EvaluateThresholdShortages();
            if (hazards.Count > 0 && c.Kind is "connect" or "shelter" or "expose")
                OnShelterTopologyChanged(c.SiteId, clearCheckedSites: c.Kind != "expose");
            if (c.Kind is "connect" or "add")
                WakeDueAssetHoldersOnMapChange();
            if (c.Kind is "retire" or "detach" or "connect" or "disconnect")
                WakeAllSustained();
        }
        return true;
    }

    private static void ApplyHabitatChange(
        HabitatChange c,
        Dictionary<string, Site> sitesMap,
        HashSet<string> retiredMap,
        HashSet<(string, string)> disconnectedMap,
        Dictionary<(string, string), int> travelMap,
        Dictionary<(string, string), int> brokenAtMap,
        HashSet<string> detachedMap,
        Dictionary<string, int> detachedAtMap,
        MapLists lists,
        bool checkRetireGuards,
        Func<string, bool>? targetExists,
        Func<string, bool>? activeCustodyAt = null,
        Func<string, bool>? activeOccupantAt = null,
        Dictionary<string, string>? targetSiteMap = null)
    {
        string id = c.SiteId;
        string b = c.Other ?? "";
        switch (c.Kind)
        {
            case "add":
                Require(!sitesMap.ContainsKey(id), "Duplicate site.");
                SiteLimit.Require(sitesMap.Count - retiredMap.Count);
                sitesMap.Add(id, new(id, [], []));
                break;
            case "retire":
                if (checkRetireGuards)
                {
                    if (activeCustodyAt != null) Require(!activeCustodyAt(id), "Resolve stationary custody first.");
                    if (activeOccupantAt != null) Require(!activeOccupantAt(id), "Move occupants before retirement.");
                }
                retiredMap.Add(id);
                ForgetRelations(sitesMap, id);
                break;
            case "connect":
            case "disconnect":
                Require(id != b && sitesMap.ContainsKey(b) && !retiredMap.Contains(b), "Missing endpoint.");
                bool leadsThere = lists.HasExit(id, b);
                if (c.Kind == "disconnect")
                {
                    Require(leadsThere && !disconnectedMap.Contains((id, b)), "Not connected.");
                    lists.RemoveExit(id, b);
                    disconnectedMap.Add((id, b));
                    brokenAtMap[(id, b)] = c.Revision;
                    break;
                }
                if (!leadsThere || disconnectedMap.Contains((id, b)))
                {
                    ExitLimit.Require(lists.ExitsInUse(id), id);
                    lists.AddExit(id, b);
                    disconnectedMap.Remove((id, b));
                }
                travelMap[(id, b)] = c.Cost;
                break;
            case "attach":
            case "detach":
                bool here = lists.HasTarget(id, b);
                if (c.Kind == "detach")
                {
                    Require(here && detachedMap.Add(b), "Missing active target.");
                    lists.RemoveTarget(id, b);
                    detachedAtMap[b] = c.Revision;
                    break;
                }
                if (targetExists != null) Require(targetExists(b), "Supply this target first.");
                Require(!here || detachedMap.Contains(b), "Target already attached.");
                TargetLimit.Require(lists.TargetsInUse(id), id);
                if (!here) Require(targetSiteMap?.TryAdd(b, id) != false, "Occupied or duplicate target.");
                lists.AddTarget(id, b);
                detachedMap.Remove(b);
                break;
            case "shelter":
                Require(sitesMap[id].Sheltered != true, "Site is already sheltered.");
                sitesMap[id] = sitesMap[id] with { Sheltered = true };
                break;
            case "expose":
                Require(sitesMap[id].Sheltered == true, "Site is not sheltered.");
                sitesMap[id] = sitesMap[id] with { Sheltered = null };
                break;
            case "tag":
            {
                var cur = sitesMap[id].Tags ?? [];
                Require(!cur.Contains(b, StringComparer.Ordinal), "Duplicate site tag.");
                TagLimit.Require(cur.Length, id);
                sitesMap[id] = sitesMap[id] with { Tags = [.. cur.Append(b).Order(StringComparer.Ordinal)] };
                break;
            }
            case "untag":
            {
                var cur = sitesMap[id].Tags;
                Require(cur != null && cur.Contains(b, StringComparer.Ordinal), "Missing site tag.");
                var next = cur!.Where(t => t != b).ToArray();
                sitesMap[id] = sitesMap[id] with { Tags = next.Length == 0 ? null : next };
                break;
            }
            // A sighting shares these numbers with the site, so a change makes new ones.
            case "measure":
            {
                var cur = sitesMap[id].Attributes ?? [];
                if (!cur.ContainsKey(b)) SiteAttributeLimit.Require(cur.Count, id);
                sitesMap[id] = sitesMap[id] with { Attributes = Levels(new(cur) { [b] = c.Value!.Value }, MaxSiteAttributes, MaxPoints, "attributes") };
                break;
            }
            case "unmeasure":
            {
                var cur = sitesMap[id].Attributes;
                Require(cur != null && cur.ContainsKey(b), "Missing site attribute.");
                sitesMap[id] = sitesMap[id] with { Attributes = Levels(cur!.Where(a => a.Key != b).ToDictionary(), MaxSiteAttributes, MaxPoints, "attributes") };
                break;
            }
            case "relate":
                ModuleCatalog.CheckId(c.Relation, "relation");
                Require(id != b && sitesMap.ContainsKey(b) && !retiredMap.Contains(b), "Missing endpoint.");
                Require(c.Value is >= 0 and <= MaxRelation, $"A relation goes from 0 to {MaxRelation}.");
                Relate(sitesMap, id, b, c.Relation!, c.Value!.Value);
                break;
            default:
                throw new ArgumentException("Unknown habitat change.");
        }
    }

    internal SiteKnowledge KnownSite(SiteQuery q)
    {
        ArgumentNullException.ThrowIfNull(q);
        ModuleCatalog.CheckId(q.SiteId,"site");
        var m=minds[q.ActorId];
        if (m.Place==q.SiteId) return new("here",0,tick);
        var seen=m.Sightings.Where(s=>tick-s.Tick<World.Retention).ToDictionary(s=>s.SiteId);
        long? visit=seen.GetValueOrDefault(q.SiteId)?.Tick;
        if (seen.Values.Any(s=>s.Removed?.Contains(q.SiteId)==true)) return new("removed",null,visit);
        var route=Routes(m.Place,seen,q.ActorId).FirstOrDefault(r=>r.Place==q.SiteId);
        if (route!=null) return new("reachable",route.Distance,visit);
        return visit!=null || seen.Values.Any(s=>s.Closed?.Contains(q.SiteId)==true || s.Exits.Contains(q.SiteId))
            ? new("unreachable",null,visit) : new("unknown");
    }

    private Sighting ObserveMap(string actorId,Sighting now,Site site,Sighting? old,IEnumerable<Sighting> elsewhere)
    {
        var costs=now.Exits.Where(x=>travel.GetValueOrDefault((site.SiteId,x),1)>1)
            .Select(x=>new RouteCost(x,travel[(site.SiteId,x)])).ToArray();
        var prior=(old?.Exits??[]).Concat(old?.Closed??[]).Concat(old?.Removed??[]).ToHashSet();
        var missing=prior.Where(x=>!now.Exits.Contains(x)).Order(StringComparer.Ordinal).ToArray();
        // Behind a border, nobody can tell whether a place is still there. Who knew before still knows.
        var removed=missing.Where(x=>retiredSites.Contains(x) && (old!.Removed?.Contains(x)==true || !HiddenFrom(actorId,site.SiteId,x) || elsewhere.Any(s=>s.Removed?.Contains(x)==true))).ToArray();
        var closed=missing.Except(removed).ToArray();
        bool lostMany=removed.Length>MaxNeighborsPerSite, closedMany=now.Exits.Length+closed.Length>MaxNeighborsPerSite;
        if (lostMany || closedMany)
        {
            // Over the years a busy place loses any number of neighbors. Keep what is new and what another memory still leads to.
            // A closed edge leads nowhere. If two places kept each other's notes about one, neither would ever go.
            var matters=(old?.Exits??[]).Concat(elsewhere.SelectMany(s=>s.Exits.Append(s.SiteId))).ToHashSet(StringComparer.Ordinal);
            if (closedMany) closed=closed.Where(matters.Contains).ToArray();
            matters.UnionWith((old?.Closed??[]).Concat(elsewhere.SelectMany(s=>s.Closed??[])));
            if (lostMany) removed=removed.Where(matters.Contains).ToArray();
        }
        return now with { Costs=costs.Length>0?costs:null,Closed=closed.Length>0?closed:null,Removed=removed.Length>0?removed:null };
    }

    private static int Travel(Sighting s,string to) => s.Costs?.FirstOrDefault(c=>c.To==to)?.Ticks??1;

    // Without careful they take the fastest way. Otherwise the danger at every place they pass counts like its ticks do. The costs add up,
    // so whoever takes one step of a way still finds the rest of it best.
    private List<Route> WeightedRoutes(string origin,Dictionary<string,Sighting> known,RouteBook? book,string? actorId=null,bool careful=false)
    {
        bool dangerous=hazards.Count>0 && AnyActiveHazards();
        // Of ways that are as good, the one with the least dangerous worst place.
        var order=new PriorityQueue<Route,(long,long,int)>();
        var result=new List<Route>();
        var visited=new HashSet<string>();
        var removed=known.Values.SelectMany(s=>s.Removed??[]).ToHashSet(StringComparer.Ordinal);
        int sequence=0;
        order.Enqueue(new(origin,origin,0),(0,0,0));
        while (order.TryDequeue(out var here,out _))
        {
            if (!visited.Add(here.Place)) continue;
            result.Add(here);
            if (!known.TryGetValue(here.Place,out var map)) continue;
            foreach (string next in map.Exits)
            {
                if (visited.Contains(next) || removed.Contains(next)) continue;
                if (actorId != null && RegionTransitBlocked?.Invoke(actorId, here.Place, next) == true) continue;
                int cost=Travel(map,next);
                long rank=here.Preference+Rank(book,here.Place,next,cost), danger=dangerous ? DangerAt(next,known) : 0;
                if (careful) rank+=100L*danger;
                order.Enqueue(new(next,here.Distance==0?next:here.First,here.Distance+cost,rank,danger=Math.Max(here.Danger,danger)) { Open=here.Open || dangerous && OutInIt(next,known), SiteDanger=dangerous ? Math.Max(here.SiteDanger,SiteDangerAt(next)) : 0 },(rank,danger,++sequence));
            }
        }
        return result;
    }
}
