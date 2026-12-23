namespace SocietySim.Hosting;

public sealed record HabitatChange(int Revision,string Kind,string SiteId,string? Other=null,int Cost=1);
public sealed record RouteCost(string To,int Ticks);
public sealed record SiteQuery(string ActorId,string SiteId);
public sealed record SiteKnowledge(string State,int? TravelTicks=null,long? LastVisit=null);

public sealed partial class EngineSession
{
    public bool ReviseHabitat(HabitatChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        CheckForkMutation();
        return RecordApplied(Decisions.Revise(change), CurrentMaxTick(), "behavior", "reviseHabitat",
            siteId: change.SiteId, subjectId: change.Kind, referenceId: change.Other);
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
    private FoldedHabitat? foldedMap;
    private int foldedThrough;
    private MapWork? replaying;
    private MapPast? pastMap;
    private int nextHabitatFold;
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
            foreach (var s in sites.Values)
                foreach (var tid in s.Targets)
                    map[tid] = s.SiteId;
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
            // Some older changes are still held for the next fold or for someone under way. Reopening could drop them, so they don't count.
            Require(c.Revision > Math.Max(foldedThrough, retain is int newest ? CurrentMapRevision - newest : 0),
                "This habitat revision is older than the changes that are still known.");
            Require(changes[c.Revision - foldedThrough - 1] == c, "Conflicting habitat revision.");
            return false;
        }
        string id=c.SiteId;
        ModuleCatalog.CheckId(id,"site");
        bool needsOther=c.Kind is "connect" or "disconnect" or "attach" or "detach" or "tag" or "untag";
        if (needsOther) ModuleCatalog.CheckId(c.Other,"other");
        string b=c.Other??"";
        Require(!retiredSites.Contains(id), "This site is retired. A retired site ID can't be used again.");
        Require((changes.Count < MaxHabitatChanges || retain is int most && FoldableThrough(most) > foldedThrough) &&
            CurrentMapRevision < int.MaxValue && c.Revision == CurrentMapRevision + 1 && needsOther == (c.Other != null) &&
            c.Cost is >=1 and <=10000 && (c.Kind=="connect" || c.Cost==1) &&
            (sites.ContainsKey(id) || c.Kind=="add"),"Invalid habitat revision.");
        if (!restoring)
        {
            if (c.Kind == "detach" && replenishingTargets.Contains(b))
                MaterializeTargetAt(b, tick);
            else if (c.Kind == "retire" && replenishingTargets.Count > 0 && sites.TryGetValue(id, out var retireSite))
            {
                foreach (string tid in retireSite.Targets)
                    if (replenishingTargets.Contains(tid))
                        MaterializeTargetAt(tid, tick);
            }
        }
        ApplyHabitatChange(c, sites, retiredSites, disconnected, travel, brokenAt, detached, detachedAt,
            checkRetireGuards: true, targetExists: targets.ContainsKey,
            activeCustodyAt: sId => batches.Values.Any(x => x.Deposit?.SiteId == sId || x.PickupSiteId == sId) || HasActiveCapacityAt(sId) || HasAvailableAssetAt(sId),
            activeOccupantAt: sId => minds.Values.Any(m => m.RetiredAt == null && m.Place == sId),
            targetSiteMap: c.Kind == "attach" ? EnsureTargetSiteCache() : null, work: replaying);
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

    // The limits count what is in use. A world that runs for years leaves any number of places and targets behind.
    private static int ExitsInUse(Site site, HashSet<string> retired) => site.Neighbors.Count(n => !retired.Contains(n));
    private static int TargetsInUse(Site site, HashSet<string> detached) => site.Targets.Count(t => !detached.Contains(t));

    private static void ApplyHabitatChange(
        HabitatChange c,
        Dictionary<string, Site> sitesMap,
        HashSet<string> retiredMap,
        HashSet<(string, string)> disconnectedMap,
        Dictionary<(string, string), int> travelMap,
        Dictionary<(string, string), int> brokenAtMap,
        HashSet<string> detachedMap,
        Dictionary<string, int> detachedAtMap,
        bool checkRetireGuards,
        Func<string, bool>? targetExists,
        Func<string, bool>? activeCustodyAt = null,
        Func<string, bool>? activeOccupantAt = null,
        Dictionary<string, string>? targetSiteMap = null,
        MapWork? work = null)
    {
        string id = c.SiteId;
        string b = c.Other ?? "";
        switch (c.Kind)
        {
            case "add":
                Require(sitesMap.Count - retiredMap.Count < MaxSites && !sitesMap.ContainsKey(id), "Duplicate or excess site.");
                sitesMap.Add(id, new(id, [], []));
                break;
            case "retire":
                if (checkRetireGuards)
                {
                    if (activeCustodyAt != null) Require(!activeCustodyAt(id), "Resolve stationary custody first.");
                    if (activeOccupantAt != null) Require(!activeOccupantAt(id), "Move occupants before retirement.");
                }
                if (retiredMap.Add(id)) work?.Retired(id);
                break;
            case "connect":
            case "disconnect":
                var s = sitesMap[id];
                Require(id != b && sitesMap.ContainsKey(b) && !retiredMap.Contains(b), "Missing endpoint.");
                bool leadsThere = work?.HasExit(id, b) ?? Lists(s.Neighbors, b);
                if (c.Kind == "disconnect")
                {
                    Require(leadsThere && disconnectedMap.Add((id, b)), "Not connected.");
                    brokenAtMap[(id, b)] = c.Revision;
                    break;
                }
                if (!leadsThere)
                {
                    Require((work?.OpenExits(id) ?? ExitsInUse(s, retiredMap)) < MaxNeighborsPerSite, "Exit limit.");
                    if (work != null) work.AddExit(id, b);
                    else sitesMap[id] = s with { Neighbors = Insert(s.Neighbors, b) };
                }
                disconnectedMap.Remove((id, b));
                travelMap[(id, b)] = c.Cost;
                break;
            case "attach":
            case "detach":
                var place = sitesMap[id];
                bool here = work?.HasTarget(id, b) ?? Lists(place.Targets, b);
                if (c.Kind == "detach")
                {
                    Require(here && detachedMap.Add(b), "Missing active target.");
                    work?.Detached(id);
                    detachedAtMap[b] = c.Revision;
                    break;
                }
                if (targetExists != null) Require(targetExists(b), "Supply this target first.");
                Require(!here || detachedMap.Contains(b), "Target already attached.");
                Require((work?.OpenTargets(id) ?? TargetsInUse(place, detachedMap)) < MaxTargetsPerSite, "Target limit.");
                if (here)
                {
                    detachedMap.Remove(b);
                    work?.Reattached(id);
                }
                else
                {
                    Require(targetSiteMap != null ? !targetSiteMap.ContainsKey(b) : !sitesMap.Values.Any(x => Lists(x.Targets, b)),
                        "Occupied or duplicate target.");
                    if (work != null) work.AddTarget(id, b);
                    else sitesMap[id] = place with { Targets = Insert(place.Targets, b) };
                    if (targetSiteMap != null) targetSiteMap[b] = id;
                }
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
                Require(!cur.Contains(b, StringComparer.Ordinal) && cur.Length < MaxSiteTags,
                    "Duplicate or excess site tag.");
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

    private Sighting ObserveMap(Sighting now,Site site,Sighting? old,IEnumerable<Sighting> elsewhere)
    {
        var costs=now.Exits.Where(x=>travel.GetValueOrDefault((site.SiteId,x),1)>1)
            .Select(x=>new RouteCost(x,travel[(site.SiteId,x)])).ToArray();
        var prior=(old?.Exits??[]).Concat(old?.Closed??[]).Concat(old?.Removed??[]).ToHashSet();
        var missing=site.Neighbors.Where(x=>prior.Contains(x) && !now.Exits.Contains(x)).ToArray();
        var closed=missing.Where(x=>!retiredSites.Contains(x)).ToArray();
        var removed=missing.Where(retiredSites.Contains).ToArray();
        if (removed.Length>MaxNeighborsPerSite)
        {
            // Over the years a busy place loses any number of neighbors. Keep what is new and what another memory still leads to.
            var matters=(old?.Exits??[]).Concat(old?.Closed??[])
                .Concat(elsewhere.SelectMany(s=>s.Exits.Concat(s.Closed??[]).Append(s.SiteId))).ToHashSet(StringComparer.Ordinal);
            removed=removed.Where(matters.Contains).ToArray();
        }
        return now with { Costs=costs.Length>0?costs:null,Closed=closed.Length>0?closed:null,Removed=removed.Length>0?removed:null };
    }

    private static int Travel(Sighting s,string to) => s.Costs?.FirstOrDefault(c=>c.To==to)?.Ticks??1;

    private List<Route> WeightedRoutes(string origin,Dictionary<string,Sighting> known,RouteBook? book,string? actorId=null)
    {
        var order=new PriorityQueue<Route,(long,int)>();
        var result=new List<Route>();
        var visited=new HashSet<string>();
        var removed=known.Values.SelectMany(s=>s.Removed??[]).ToHashSet(StringComparer.Ordinal);
        int sequence=0;
        order.Enqueue(new(origin,origin,0),(0,0));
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
                long rank=here.Preference+Rank(book,here.Place,next,cost);
                order.Enqueue(new(next,here.Distance==0?next:here.First,here.Distance+cost,rank),(rank,++sequence));
            }
        }
        return result;
    }
}
