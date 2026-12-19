namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    private sealed record Offer(Route Path,Operation? Op,FacilityReport Report,string? Target,int Units);
    private sealed record SearchNode(string Place,string Condition,long At,Offer? First,HashSet<string> Visited,
        Dictionary<string,int> Used,LevelState[] Levels);

    private string? Cargo(string actor) => carrying.TryGetValue(actor,out var id) && batches[id].Deposit==null
        ? Hash(batches[id]) : null;

    // Explore known condition transitions. Only the first physical step may reserve anything.
    private Offer? FindWork(Mind m,BatchState state,ActorIdentity actor,Dictionary<string,Sighting> known,
        List<Route> routes,out string blocker,bool fastest=false,HashSet<string>? shortages=null)
    {
        var o=state.Order;
        var rules=procedures[(o.ProcedureId,o.Version)].Operations;
        string who=state.Holder;
        blocker="deadline";
        if (tick>=o.Deadline) return null;
        if (state.Deposit!=null) return FindPickup(m,state,routes,known,out blocker);
        var reportsHere=routes.Where(r=>reports.TryGetValue((who,r.Place),out var f) &&
                f.Source==(o.Source??o.Authority) && tick-f.Tick<World.Retention)
            .Select(r=>known.GetValueOrDefault(r.Place)??new Sighting(r.Place,tick,[],[]))
            .OrderBy(s=>s.SiteId,StringComparer.Ordinal).ToArray();
        // A qualified first worker may hand the batch to a different specialist.
        // Only start a prefix if a structural continuation exists within the time budget.
        var remaining=new Dictionary<string,long>(StringComparer.Ordinal) { [o.Final]=1 };
        for (int i=0;i<rules.Length;i++)
        {
            bool changed=false;
            foreach (var r in rules)
                if (remaining.TryGetValue(r.Output,out long cost) &&
                    remaining.GetValueOrDefault(r.Input,long.MaxValue)>cost+r.Duration)
                { remaining[r.Input]=cost+r.Duration; changed=true; }
            if (!changed) break;
        }
        Offer? prefix=null;
        long estimate=long.MaxValue;
        var paths=new Dictionary<string,List<Route>>(StringComparer.Ordinal) { [m.Place]=routes };
        var queue=new PriorityQueue<SearchNode,(long,int)>();
        int serial=0;
        queue.Enqueue(new(m.Place,state.Condition,tick,null,[state.Condition],new(),actors[who].Levels),(tick,0));
        int budget=4096;
        string failure=reportsHere.Length==0?"observation":"procedure";
        int deepest=-1;
        bool missedDeadline=false;
        void Missing(string reason,int depth)
        {
            if (reason=="deadline") missedDeadline=true;
            if (depth<=deepest) return;
            deepest=depth;
            failure=reason;
        }
        long best=long.MaxValue;
        Offer? answer=null;
        while (queue.TryDequeue(out var node,out _) && node.At<best)
        {
            if (!paths.TryGetValue(node.Place,out var exits))
                paths[node.Place]=exits=fastest ? WeightedRoutes(node.Place,known,null) : Routes(node.Place,known,who);
            int depth=node.Visited.Count;
            bool deliver=node.Condition==o.Final;
            if (deliver && node.First!=null)
            {
                // Delivery capacity may change in transit. Do not predict success or spend anything here.
                var last=exits.FirstOrDefault(r=>r.Place==o.Destination);
                if (last==null) { Missing("route",depth); continue; }
                if (node.At+last.Distance+1>o.Deadline && Journey(who)!=null)
                    last=WeightedRoutes(node.Place,known,null).First(r=>r.Place==o.Destination);
                long end=node.At+last.Distance+1;
                if (end>o.Deadline) { Missing("deadline",depth); continue; }
                if (end<best) { best=end; answer=node.First; }
                continue;
            }
            if (deliver && !reportsHere.Any(s=>s.SiteId==o.Destination)) Missing("observation",depth);
            IEnumerable<Operation?> candidates=deliver ? new Operation?[]{null} :
                rules.Where(r=>r.Input==node.Condition).Cast<Operation?>();
            foreach (var op in candidates)
            {
                if (op!=null)
                {
                    if (node.Visited.Contains(op.Output) || !remaining.ContainsKey(op.Output)) continue;
                    if (op.Capability!=null && !actor.Tags.Contains(op.Capability)) { Missing("capability",depth); continue; }
                    if (op.Knowledge!=null && !actor.Tags.Contains(op.Knowledge)) { Missing("knowledge",depth); continue; }
                }
                foreach (var sight in reportsHere)
                {
                    if (--budget<0) { blocker="searchLimit"; return answer; }
                    string site=sight.SiteId;
                    if (deliver && site!=o.Destination) continue;
                    var f=reports[(who,site)];
                    if (!f.Access) { Missing("access",depth); continue; }
                    if (deliver && !f.Accepting) { Missing("destinationFull",depth); continue; }
                    if (op?.Tool!=null && !f.Tools.Contains(op.Tool)) { Missing("equipment",depth); continue; }
                    if (state.Proof?.Failure is string reason && state.Last?.Step?.Work is {} failed &&
                        state.Last.ActorId==who && state.Last.SiteId==site &&
                        (state.Cancellation?.Survey??failed.Survey)==f.Revision &&
                        failed.Pickup==null && failed.Operation==op?.Id && failed.Assignment==state.Assignment)
                    { Missing(reason,depth); continue; }
                    var route=exits.FirstOrDefault(r=>r.Place==site);
                    if (route==null) { Missing("route",depth); continue; }
                    int duration=op?.Duration??1;
                    long until=Math.Min(o.Deadline-(op==null?0:remaining[op.Output]),op?.End??MaxTick);
                    if (node.At+route.Distance+duration>until && Journey(who)!=null)
                        route=WeightedRoutes(node.Place,known,null).First(r=>r.Place==site);
                    long start=node.At+route.Distance;
                    if (start<(op?.Start??0)) { Missing("window",depth); continue; }
                    long finish=start+duration;
                    if (finish>until) { Missing("deadline",depth); continue; }
                    var levels=OperationLevels(node.Levels,op,finish);
                    if (levels==null)
                    {
                        foreach (var e in op?.Effects??[])
                            if (e.Delta<0 && node.Levels.FirstOrDefault(l=>l.NeedId==e.NeedId) is {} l &&
                                Level(l,finish)+e.Delta<0) shortages?.Add(e.NeedId);
                        Missing("reserve",depth);
                        continue;
                    }
                    int units=(op?.Units??0)*o.Quantity;
                    string? target=null;
                    if (op?.Resource!=null)
                    {
                        target=sight.Targets.FirstOrDefault(t=>t.ResourceId==op.Resource &&
                            t.Available-node.Used.GetValueOrDefault(t.TargetId)>=units)?.TargetId;
                        // A report may justify inspecting a remote supply. Arrival must observe real units.
                        if (target==null && (site==m.Place || f.Resources?.Contains(op.Resource)!=true ||
                            known.ContainsKey(site) && f.Tick<=sight.Tick)) { Missing("stock",depth); continue; }
                    }
                    Offer first=node.First??new(route,op,f,target,units);
                    if (op==null) { blocker="";return first; }
                    if (node.First==null && finish+remaining[op.Output]<estimate &&
                        (op.Output!=o.Final || !known.ContainsKey(site)) &&
                        remaining[op.Output]<remaining[node.Condition])
                    { prefix=first; estimate=finish+remaining[op.Output]; }
                    if (finish>=best) continue;
                    if (serial>=256) { blocker="searchLimit";return answer; }
                    var used=new Dictionary<string,int>(node.Used);
                    if (target!=null) used[target]=used.GetValueOrDefault(target)+units;
                    var visited=new HashSet<string>(node.Visited,StringComparer.Ordinal) { op.Output };
                    queue.Enqueue(new(site,op.Output,finish,first,visited,used,levels),(finish,++serial));
                }
            }
        }
        // A preferred first leg can fit its own window but leave no time for the last mile.
        // Retry the whole chain before selecting partial work for a different specialist.
        if (answer==null && !fastest && Journey(who)!=null && (prefix!=null || missedDeadline))
            return FindWork(m,state,actor,known,WeightedRoutes(m.Place,known,null),out blocker,true,shortages);
        blocker=answer==null && prefix==null?failure:"";
        return answer??prefix;
    }

    private Mind BeginWork(Mind m,BatchState state,Offer offer,ActorIdentity actor)
    {
        var o=state.Order;
        var f=offer.Report;
        var op=offer.Op;
        var work=new WorkIntent(o.OrderId,o.SubjectId,o.Quantity,state.Condition,op?.Output??state.Condition,
            offer.Units,f.Source,f.Revision,state.Assignment,actor.Revision,tick,o.ProcedureId,o.Version,
            op?.Id,op?.Tool,offer.Target,op?.Effects==null?null:Hash(op.Effects),state.Pickup);
        var purpose=state.Deposit!=null?"collect":op==null?"deliver":"operate";
        var next=new PendingStep("",purpose,m.Place,tick+(op?.Duration??1))
            { Work=work,MapRevision=CurrentMapRevision==0?null:CurrentMapRevision,Cargo=Cargo(state.Holder) };
        next=next with { Token=TripToken(m,next) };
        ReserveWork(work);
        return m with { Step=next,Due=next.DueTick,Priority=0 };
    }

    private void ReserveWork(WorkIntent work)
    {
        if (work.Target is not string key) return;
        var store=targets[key];
        Require(work.Units>0 && store.Units-store.Reserved>=work.Units,"Unavailable work input.");
        targets[key]=store with { Reserved=store.Reserved+work.Units };
    }

    internal OrderView OrderStatus(OrderQuery q,ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(q);
        var b=batches[q.OrderId];
        var m=minds[b.Holder];
        bool done=b.Returned!=null || b.Last?.Kind=="delivered";
        string? blocker=null;
        string status=b.Returned!=null?"returned":done?"delivered":m.Step!=null ? m.Step.Work!=null?"pending":"busy":"ready";
        if (status=="ready")
        {
            var current=Look(m);
            var seen=current.Sightings.ToDictionary(s=>s.SiteId);
            if (FindWork(current,b,ids.Resolve(new(ActorId:b.Holder))!,seen,Routes(m.Place,seen,b.Holder),out var why)==null)
            { status="blocked"; blocker=why; }
        }
        string? recovery=blocker switch
        {
            null=>null,"knowledge" or "capability"=>"teachOrTransfer","stock"=>"supplyOrResurvey",
            "route"=>"observeRoute","deadline"=>"expired","window"=>"wait","searchLimit"=>"reduceAlternatives",
            "reserve"=>"recoverOrTransfer",
            _=>"refreshObservation"
        };
        string? holder=b.Deposit==null?b.Holder:null;
        return new(b.Order,holder,b.Deposit?.SiteId??b.Returned?.SiteId??(done?b.Order.Destination:m.Place),
            b.Condition,b.Completed,b.Assignment,status,blocker,recovery,done?null:m.Step?.Work,b.Last,
            done?null:b.Holder,done?null:holder,b.Deposit,b.Pickup,b.DepositRevision);
    }
}
