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

    internal bool Revise(HabitatChange c)
    {
        _=World;
        ArgumentNullException.ThrowIfNull(c);
        if (c.Revision>0 && c.Revision<=changes.Count)
        {
            Require(changes[c.Revision-1]==c,"Conflicting habitat revision.");
            return false;
        }
        string id=c.SiteId;
        ModuleCatalog.CheckId(id,"site");
        bool needsOther=c.Kind is "connect" or "disconnect" or "attach" or "detach";
        if (needsOther) ModuleCatalog.CheckId(c.Other,"other");
        string b=c.Other??"";
        Require(changes.Count<4096 && c.Revision==changes.Count+1 && needsOther==(c.Other!=null) &&
            c.Cost is >=1 and <=10000 && (c.Kind=="connect" || c.Cost==1) &&
            (sites.ContainsKey(id) || c.Kind=="add") && !retiredSites.Contains(id),"Invalid habitat revision.");
        switch (c.Kind)
        {
            case "add":
                Require(sites.Count<128 && !sites.ContainsKey(id),"Duplicate or excess site.");
                sites.Add(id,new(id,[],[]));
                break;
            case "retire":
                Require(!batches.Values.Any(x=>x.Deposit?.SiteId==id),"Resolve stationary custody first.");
                Require(!minds.Values.Any(m=>m.RetiredAt==null && m.Place==id),"Move occupants before retirement.");
                retiredSites.Add(id);
                break;
            case "connect": case "disconnect":
                var s=sites[id];
                Require(id!=b && sites.ContainsKey(b) && !retiredSites.Contains(b),"Missing endpoint.");
                if (c.Kind=="disconnect")
                {
                    Require(s.Neighbors.Contains(b) && disconnected.Add((id,b)),"Not connected.");
                    brokenAt[(id,b)]=c.Revision;
                    break;
                }
                if (!s.Neighbors.Contains(b))
                {
                    Require(s.Neighbors.Length<16,"Exit limit.");
                    sites[id]=s with { Neighbors=s.Neighbors.Append(b).Order(StringComparer.Ordinal).ToArray() };
                }
                disconnected.Remove((id,b));
                travel[(id,b)]=c.Cost;
                break;
            case "attach": case "detach":
                var place=sites[id];
                if (c.Kind=="detach")
                {
                    Require(place.Targets.Contains(b) && detached.Add(b),"Missing active target.");
                    detachedAt[b]=c.Revision;
                    break;
                }
                Require(targets.ContainsKey(b),"Supply this target first.");
                if (place.Targets.Contains(b)) Require(detached.Remove(b),"Target already attached.");
                else
                {
                    Require(place.Targets.Length<16 && !sites.Values.Any(x=>x.Targets.Contains(b)),"Occupied or duplicate target.");
                    sites[id]=place with { Targets=place.Targets.Append(b).Order(StringComparer.Ordinal).ToArray() };
                }
                break;
            default: throw new ArgumentException("Unknown habitat change.");
        }
        changes.Add(c);
        return true;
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

    private Sighting ObserveMap(Sighting now,Site site,Sighting? old)
    {
        var costs=now.Exits.Where(x=>travel.GetValueOrDefault((site.SiteId,x),1)>1)
            .Select(x=>new RouteCost(x,travel[(site.SiteId,x)])).ToArray();
        var prior=(old?.Exits??[]).Concat(old?.Closed??[]).Concat(old?.Removed??[]).ToHashSet();
        var missing=site.Neighbors.Where(x=>prior.Contains(x) && !now.Exits.Contains(x)).ToArray();
        var closed=missing.Where(x=>!retiredSites.Contains(x)).ToArray();
        var removed=missing.Where(retiredSites.Contains).ToArray();
        return now with { Costs=costs.Length>0?costs:null,Closed=closed.Length>0?closed:null,Removed=removed.Length>0?removed:null };
    }

    private static int Travel(Sighting s,string to) => s.Costs?.FirstOrDefault(c=>c.To==to)?.Ticks??1;

    private List<Route> WeightedRoutes(string origin,Dictionary<string,Sighting> known,RouteBook? book)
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
                int cost=Travel(map,next);
                long rank=here.Preference+Rank(book,here.Place,next,cost);
                order.Enqueue(new(next,here.Distance==0?next:here.First,here.Distance+cost,rank),(rank,++sequence));
            }
        }
        return result;
    }
}
