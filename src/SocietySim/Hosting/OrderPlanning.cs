namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    private sealed record CapacityOffer(string SiteId,string CapacityId,string? Kind,long Revision,int Slots,string Scope);
    private sealed record Offer(Route Path,Operation? Op,FacilityReport Report,string? Target,int Units,
        WorkInputReservation[]? InputReservations=null,CapacityOffer? Capacity=null);
    private sealed record SearchNode(string Place,string Condition,long At,Offer? First,HashSet<string> Visited,
        Dictionary<string,int> Used,LevelState[] Levels,long PrefScore=0);

    private string? Cargo(string actor) => carrying.TryGetValue(actor,out var id) && batches[id].Deposit==null
        ? Hash(batches[id] with {
            EndpointRevision=null,Endpoints=null,EndpointDeadline=null,LastEndpointUpdate=null,
            OperationProgress=batches[id].OperationProgress is { } opProg
                ? opProg with { View=opProg.View with { State="paused" },LastContinuation=null }
                : null })
        : null;

    // Explore known condition transitions. Only the first physical step may reserve anything.
    private long OrderValue(Mind m,ActorIdentity actor,BatchState b) =>
        b.ShortageTicketId is string id && shortages.TryGetValue(id,out var ticket)
            ? ShortageOrderScore(m,actor,ticket,b.Order.Importance*100L) : b.Order.Importance*100L;

    // In danger they only take ways that are worth it (dares), all the way to the end. If danger is all that keeps them from finishing,
    // they don't start, and the blocker is "danger".
    // Where and when they'd be done with all of an order, if they can go on with it.
    private sealed class OrderTimes
    {
        internal (string Site,long At)? Done;
        internal (string Condition,string Place,long At,LevelState[] Levels,Dictionary<string,int> Used)? After;
    }

    // They look at an order as if they were somewhere else by then, with what they'd have left. If they wait, an operation that opens later is no obstacle.
    private sealed record Later(string Place,long At,LevelState[] Levels,Dictionary<string,int> Used,bool Waits);

    // How far they'd get with the order: 2 if they'd finish it, 1 if they could only do a part of it, 0 if they couldn't go on.
    private int GetsTo(Mind m,BatchState state,ActorIdentity actor,Dictionary<string,Sighting> known,Func<Route,bool>? dares,Later then,bool follow=true)
    {
        var times=new OrderTimes();
        var offer=FindWork(m,state,actor,known,Routes(then.Place,known,state.Holder),out _,dares:dares,times:times,then:then);
        if (offer==null) return 0;
        if (times.Done!=null) return 2;
        if (follow && !then.Waits && times.After is {} after)
        {
            var next=state with { Condition=after.Condition, ConditionExpiresAt=null, OperationProgress=null };
            var cont=new OrderTimes();
            if (FindWork(m,next,actor,known,Routes(after.Place,known,state.Holder),out _,dares:dares,times:cont,
                    then:new(after.Place,after.At,after.Levels,after.Used,true))!=null && cont.Done!=null)
                return 2;
        }
        return 1;
    }

    private Offer? FindWork(Mind m,BatchState state,ActorIdentity actor,Dictionary<string,Sighting> known,
        List<Route> routes,out string blocker,HashSet<string>? shortages=null,Func<Route,bool>? dares=null,OrderTimes? times=null,Later? then=null,
        List<(Route Way,Route? SetsOff)>? stormBlocked=null)
    {
        List<(Route Way,Route? SetsOff)>? localBlocked=stormBlocked!=null && dares!=null ? [] : null;
        var offer=FindWork(m,state,actor,known,routes,false,out blocker,out bool finishes,out bool late,shortages,dares,times,then,localBlocked);
        if (!finishes && late && CanHurry(state.Holder))
        {
            var quickTimes=times==null ? null : new OrderTimes();
            var quick=FindWork(m,state,actor,known,routes,true,out string why,out finishes,out _,shortages,dares,quickTimes,then,localBlocked);
            // In danger, if they can't finish it either way, there's no reason to hurry with the first step.
            if (!(dares!=null && offer!=null && !finishes))
            {
                blocker=why;
                offer=quick;
                if (times!=null && quickTimes!=null)
                {
                    times.Done=quickTimes.Done;
                    times.After=quickTimes.After;
                }
            }
        }
        // Only handing it in is left.
        if (times!=null && state.Deposit==null && offer is { Op: null }) times.Done=(offer.Path.Place,(then?.At??tick)+offer.Path.Distance+1);
        if (offer==null && blocker=="danger" && localBlocked!=null)
            stormBlocked!.AddRange(localBlocked);
        return offer;
    }

    private Offer? FindWork(Mind m,BatchState state,ActorIdentity actor,Dictionary<string,Sighting> known,List<Route> routes,bool fastest,
        out string blocker,out bool finishes,out bool late,HashSet<string>? shortages,Func<Route,bool>? dares,OrderTimes? times,Later? then,
        List<(Route Way,Route? SetsOff)>? stormBlocked)
    {
        long now=then?.At??tick;
        // For later, the news has to be good until then.
        bool Fresh(FacilityReport f,long at) => (then==null ? tick : at)-f.Tick<World.Retention;
        string place=then?.Place??m.Place;
        finishes=late=false;
        var o=state.Order;
        var rules=procedures[(o.ProcedureId,o.Version)].Operations;
        string who=state.Holder;
        var activeEndpoints=ActiveEndpoints(state);
        long effDeadline=EffectiveDeadline(state);
        long? effEndpointRev=EffectiveEndpointRevision(state);
        blocker="deadline";
        if (now>=effDeadline) return null;
        Offer? pickup=null;
        if (state.Deposit!=null)
        {
            List<Route>? pickupBlocked=dares!=null && stormBlocked!=null ? [] : null;
            Func<Route,bool>? pickupDares=pickupBlocked==null ? dares : w => { if (dares!(w)) return true; pickupBlocked.Add(w); return false; };
            pickup=FindPickup(m,state,routes,known,fastest,pickupDares,out blocker);
            if (pickup==null && blocker=="danger" && pickupBlocked!=null)
                foreach (var w in pickupBlocked) stormBlocked!.Add((w,null));
            if (pickup==null || dares==null) return pickup;
        }
        if (state.ConditionTerminal==true) { blocker="unrecoverable"; return null; }
        if (state.ConditionExpiresAt is long expNow && now>=expNow) { blocker="expired"; return null; }
        if (ActiveClaimForOrder(o.OrderId) is { State: "held" }) { blocker="capacityHeld"; return null; }
        if (state.OperationProgress is { View.State: "paused" }) { blocker="paused"; return null; }
        var resumingProg=state.OperationProgress is { View.State: "ready" } rp ? rp : null;
        var resumingOp=resumingProg!=null ? rules.FirstOrDefault(r=>r.Id==resumingProg.View.OperationId) : null;
        var reportsHere=routes.Where(r=>reports.TryGetValue((who,r.Place),out var f) &&
                f.Source==(o.Source??o.Authority) && Fresh(f,now+r.Distance))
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
        if (resumingOp!=null && remaining.TryGetValue(resumingOp.Output,out long resOutCost))
        {
            long resNeed=resOutCost+resumingProg!.View.RemainingDuration;
            if (remaining.GetValueOrDefault(resumingProg.View.IntermediateCondition,long.MaxValue)>resNeed)
                remaining[resumingProg.View.IntermediateCondition]=resNeed;
        }
        if (state.Condition!=o.Final && !remaining.ContainsKey(state.Condition) &&
            (HasAnyPassiveHistory(o.OrderId) || state.OperationProgress?.View.State=="abandoned"))
        { blocker="unrecoverable"; return null; }
        Offer? prefix=null;
        long estimate=long.MaxValue;
        var paths=new Dictionary<string,List<Route>>(StringComparer.Ordinal) { [place]=routes };
        var queue=new PriorityQueue<SearchNode,(long,int)>();
        int serial=0;
        long from=pickup==null ? now : now+pickup.Path.Distance+1;
        queue.Enqueue(new(pickup?.Path.Place??place,state.Condition,from,pickup,[state.Condition],then?.Used??new(),then?.Levels??actors[who].Levels),(from,0));
        bool nearDanger=false, danger=false;
        int budget=4096;
        string failure=reportsHere.Length==0?"observation":"procedure";
        int deepest=-1;
        bool missedDeadline=false;
        // The way they like best if nothing is against it, otherwise the first of the others. If there's something against all of them, that's the reason.
        (Route? Way,string? Reason,List<Route>? DangerWays) Choose(string from,List<Route> exits,string to,Func<Route,string?> against)
        {
            if (exits.FirstOrDefault(r=>r.Place==to) is not {} liked) return (null,"route",null);
            string? reason=null;
            List<Route>? dangerWays=null;
            foreach (var way in fastest && AllWays(from,known,who).TryGetValue(to,out var all) ? all.OrderBy(w=>w.Distance) : Ways(liked,from,known,who,CanHurry(who)))
            {
                string? no=against(way);
                if (no==null) return (way,null,null);
                if (no=="danger" && stormBlocked!=null) (dangerWays ??= []).Add(way);
                if (dares==null && no is not ("deadline" or "expired")) return (null,no,dangerWays);
                if (reason!="danger") reason=no;
            }
            return (null,reason,dangerWays);
        }
        void Missing(string reason,int depth)
        {
            if (reason is "deadline" or "expired") missedDeadline=true;
            if (depth<deepest) return;
            if (depth==deepest && !(failure=="noCapacity" && reason!="noCapacity")) return;
            deepest=depth;
            failure=reason;
        }
        bool hasFamilyPref=HasAnyFamilyPreference(who) && rules.Any(r=>HasFamilySignal(who,r.Family));
        long bestRank=long.MaxValue;
        long best=long.MaxValue;
        long answerEnd=long.MaxValue;
        Offer? answer=null;
        while (queue.TryDequeue(out var node,out _) && (hasFamilyPref ? best==long.MaxValue || node.At<=best+8 : node.At<best))
        {
            if (!paths.TryGetValue(node.Place,out var exits))
                paths[node.Place]=exits=Routes(node.Place,known,who);
            int depth=node.Visited.Count;
            bool deliver=node.Condition==o.Final;
            // The first piece of work, also if they have to pick it up before.
            bool firstWork=depth==1;
            if (deliver && node.First!=null)
            {
                // Delivery capacity may change in transit. Do not predict success or spend anything here.
                DeliveryEndpoint? chosenOpen=null;
                long chosenOpenEnd=long.MaxValue;
                DeliveryEndpoint? chosenAny=null;
                long chosenAnyEnd=long.MaxValue;
                string? depMiss=null;
                foreach (var ep in activeEndpoints)
                {
                    if (retiredSites.Contains(ep.SiteId)) { depMiss??="route"; continue; }
                    if (ep.Capacity is {} depCap && RequiredCapacitySlots(depCap,o.Quantity)==int.MaxValue)
                    { depMiss??="capacity"; continue; }
                    var (last,against,dWays)=Choose(node.Place,exits,ep.SiteId,way=>
                        node.At+way.Distance+1>effDeadline ? "deadline" : dares?.Invoke(way)==false ? "danger" : null);
                    if (last==null)
                    {
                        if (against=="deadline") depMiss=against; else depMiss??="route";
                        if (against=="danger")
                        {
                            danger=true;
                            bool skipEp=o.Endpoints!=null && activeEndpoints.Length>1 &&
                                (RegionFacilityBlocked?.Invoke(who,ep.SiteId)==true ||
                                 reports.TryGetValue((who,ep.SiteId),out var dRep) && dRep.Source==(o.Source??o.Authority) &&
                                 Fresh(dRep,node.At) && (!dRep.Access || !dRep.Accepting));
                            if (!skipEp && dWays!=null)
                                foreach (var w in dWays) stormBlocked?.Add((w,node.First.Path));
                        }
                        continue;
                    }
                    if (then!=null && reports.TryGetValue((who,ep.SiteId),out var news) && !Fresh(news,node.At+last.Distance)) { depMiss??="observation"; continue; }
                    long epEnd=node.At+last.Distance+1;
                    if (chosenAny==null || ep.Preference>chosenAny.Preference ||
                        (ep.Preference==chosenAny.Preference &&
                         (epEnd<chosenAnyEnd || (epEnd==chosenAnyEnd && StringComparer.Ordinal.Compare(ep.SiteId,chosenAny.SiteId)<0))))
                    {
                        chosenAny=ep;
                        chosenAnyEnd=epEnd;
                    }
                    if (o.Endpoints!=null && activeEndpoints.Length>1)
                    {
                        bool regBlocked = RegionFacilityBlocked?.Invoke(who, ep.SiteId) == true;
                        bool repDenied = reports.TryGetValue((who, ep.SiteId), out var rep) &&
                            rep.Source==(o.Source??o.Authority) && Fresh(rep,node.At) &&
                            (!rep.Access || !rep.Accepting);
                        if (regBlocked || repDenied)
                        {
                            depMiss ??= (regBlocked || !rep!.Access) ? "access" : "destinationFull";
                            continue;
                        }
                    }
                    if (chosenOpen==null || ep.Preference>chosenOpen.Preference ||
                        (ep.Preference==chosenOpen.Preference &&
                         (epEnd<chosenOpenEnd || (epEnd==chosenOpenEnd && StringComparer.Ordinal.Compare(ep.SiteId,chosenOpen.SiteId)<0))))
                    {
                        chosenOpen=ep;
                        chosenOpenEnd=epEnd;
                    }
                }
                if (chosenAny==null) { Missing(depMiss??"route",depth); continue; }
                long end=chosenOpen!=null?chosenOpenEnd:chosenAnyEnd;
                void Answer()
                {
                    answer=node.First;
                    if (times!=null) times.Done=((chosenOpen??chosenAny).SiteId,end);
                }
                if (hasFamilyPref)
                {
                    if (end<best) best=end;
                    long rank=end*2_000L-node.PrefScore;
                    if (rank<bestRank || (rank==bestRank && end<answerEnd))
                    {
                        bestRank=rank;
                        answerEnd=end;
                        Answer();
                    }
                }
                else if (end<best) { best=end; Answer(); }
                continue;
            }
            if (deliver)
            {
                if (AllEndpointsRetired(activeEndpoints)) Missing("route",depth);
                else if (o.Endpoints!=null && activeEndpoints.All(ep=>retiredSites.Contains(ep.SiteId) ||
                    (reports.TryGetValue((who,ep.SiteId),out var rf) &&
                     rf.Source==(o.Source??o.Authority) && Fresh(rf,now) &&
                     routes.All(r=>r.Place!=ep.SiteId))))
                    Missing("route",depth);
                else if (!activeEndpoints.Any(ep=>!retiredSites.Contains(ep.SiteId) && reportsHere.Any(s=>s.SiteId==ep.SiteId)))
                    Missing("observation",depth);
            }
            IEnumerable<Operation?> candidates=deliver ? new Operation?[]{null} :
                (firstWork && resumingOp!=null ? new Operation?[]{resumingOp} :
                 rules.Where(r=>r.Input==node.Condition).Cast<Operation?>());
            foreach (var op in candidates)
            {
                bool isResuming=firstWork && !deliver && resumingOp!=null && op==resumingOp;
                if (op!=null)
                {
                    if (node.Visited.Contains(op.Output) || !remaining.ContainsKey(op.Output)) continue;
                    if (op.Capability!=null && !actor.Tags.Contains(op.Capability)) { Missing("capability",depth); continue; }
                    if (op.Knowledge!=null && !actor.Tags.Contains(op.Knowledge)) { Missing("knowledge",depth); continue; }
                    if (op.Capacity!=null && RequiredCapacitySlots(op.Capacity,o.Quantity)==int.MaxValue)
                    { Missing("capacity",depth); continue; }
                }
                DeliveryEndpoint? bestDeliverEp=null;
                Offer? bestDeliverOffer=null;
                long bestDeliverFinish=long.MaxValue;
                string? bestDeliverSite=null;
                foreach (var sight in reportsHere)
                {
                    if (--budget<0) { blocker="searchLimit"; return answer??pickup; }
                    string site=sight.SiteId;
                    var depEp=deliver ? FindEndpoint(activeEndpoints,site) : null;
                    if (deliver && depEp==null) continue;
                    if (deliver && retiredSites.Contains(site)) { Missing("route",depth); continue; }
                    if (deliver && depEp!.Capacity is {} depCapReq &&
                        RequiredCapacitySlots(depCapReq,o.Quantity)==int.MaxValue)
                    { Missing("capacity",depth); continue; }
                    var f=reports[(who,site)];
                    if (!f.Access || RegionFacilityBlocked?.Invoke(who, site) == true) { Missing("access",depth); continue; }
                    if (deliver && !f.Accepting) { Missing("destinationFull",depth); continue; }
                    if (op?.Tool!=null && !f.Tools.Contains(op.Tool)) { Missing("equipment",depth); continue; }
                    if (op?.Tools is { } reqTools && !reqTools.All(t=>f.Tools.Contains(t)))
                    { Missing("equipment",depth); continue; }
                    var capReq=op?.Capacity ?? (deliver ? depEp!.Capacity : null);
                    if (capReq==null && state.Proof?.Failure is string reason && state.Last?.Step?.Work is {} failed &&
                        state.Last.Kind!="checkpointed" && state.Last.ActorId==who && state.Last.SiteId==site &&
                        (state.Cancellation?.Survey??failed.Survey)==f.Revision &&
                        failed.Pickup==null && failed.Operation==op?.Id && failed.Assignment==state.Assignment &&
                        failed.CheckpointId==(isResuming?resumingProg!.View.CheckpointId:null) &&
                        (!deliver || (failed.EndpointRevision??0)==(effEndpointRev??0)))
                    { Missing(reason,depth); continue; }
                    CapacityOffer? capOffer=null;
                    if (capReq!=null)
                    {
                        int reqSlots=RequiredCapacitySlots(capReq,o.Quantity);
                        var matching=capacityReports.Values
                            .Where(c=>c.SiteId==site && c.Source==(o.Source??o.Authority) && CapacityMatches(c,capReq.CapacityId))
                            .OrderBy(c=>c.CapacityId,StringComparer.Ordinal)
                            .ToArray();
                        if (matching.Length==0) { Missing("noCapacity",depth); continue; }
                        var fresh=matching.Where(c=>tick-c.Tick<World.Retention).ToArray();
                        if (fresh.Length==0) { Missing("observation",depth); continue; }
                        var permitted=fresh.Where(c=>CapacityPermitted(c,who)).ToArray();
                        if (permitted.Length==0) { Missing("access",depth); continue; }
                        string? skippedReason=null;
                        bool sawFull=false;
                        CapacityReport? chosenCap=null;
                        foreach (var c in permitted)
                        {
                            if (state.Proof?.Failure is string capFailReason && state.Last?.Step?.Work is {} prevWork &&
                                state.Last.Kind!="checkpointed" && state.Last.ActorId==who && state.Last.SiteId==site &&
                                (state.Cancellation?.Survey??prevWork.Survey)==f.Revision &&
                                prevWork.Pickup==null && prevWork.Operation==op?.Id && prevWork.Assignment==state.Assignment &&
                                prevWork.CheckpointId==(isResuming?resumingProg!.View.CheckpointId:null) &&
                                (!deliver || (prevWork.EndpointRevision??0)==(effEndpointRev??0)) &&
                                (prevWork.CapacityClaim is not {} fc ||
                                 (fc.CapacityId==c.CapacityId && (state.Cancellation?.CapacityRevision??fc.CapacityRevision)==c.Revision)))
                            {
                                skippedReason=capFailReason;
                                continue;
                            }
                            bool fits=node.First==null
                                ? AvailableSlots(site,c.CapacityId)>=reqSlots
                                : c.Slots>=reqSlots;
                            if (!fits) { sawFull=true; continue; }
                            chosenCap=c;
                            break;
                        }
                        if (chosenCap==null)
                        {
                            Missing(sawFull ? "capacity" : skippedReason ?? "capacity",depth);
                            continue;
                        }
                        capOffer=new(site,chosenCap.CapacityId,chosenCap.Kind,chosenCap.Revision,reqSlots,chosenCap.Scope);
                    }
                    int duration=isResuming ? resumingProg!.View.RemainingDuration : (op?.Duration??1);
                    long until=Math.Min(effDeadline-(op==null?0:remaining[op.Output]),op?.End??MaxTick);
                    long maxFinish=firstWork && state.ConditionExpiresAt is long condExp
                        ? Math.Min(until,condExp-1)
                        : until;
                    var stepEffects=isResuming ? resumingProg!.View.RemainingEffects : op?.Effects;
                    long finish=0;
                    LevelState[]? levels=null;
                    var (route,no,dWays)=Choose(node.Place,exits,site,way=>
                    {
                        long start=node.At+way.Distance;
                        if (start<(op?.Start??0))
                        {
                            if (then?.Waits!=true) return "window";
                            start=op!.Start;
                        }
                        finish=start+duration;
                        if (finish>maxFinish)
                            return firstWork && state.ConditionExpiresAt is long ce && finish>=ce && finish<=until ? "expired" : "deadline";
                        levels=ApplyNeedEffects(node.Levels,stepEffects,finish);
                        if (levels==null)
                        {
                            foreach (var e in stepEffects??[])
                                if (e.Delta<0 && node.Levels.FirstOrDefault(l=>l.NeedId==e.NeedId) is {} l &&
                                    Level(l,finish)+e.Delta<0) shortages?.Add(e.NeedId);
                            return "reserve";
                        }
                        return dares?.Invoke(way)==false ? "danger" : null;
                    });
                    int units=isResuming ? resumingProg!.View.RemainingUnits : (op?.Units??0)*o.Quantity;
                    // There would have been enough, but not after what they do before. A report can't make up for that.
                    bool TheyUsedIt(string resource,int enough) => then!=null &&
                        sight.Targets.Any(t=>t.ResourceId==resource && t.Available>=enough && then.Used.ContainsKey(t.TargetId));
                    // What they'd use there, or nothing if they know that it isn't there.
                    (string? Target,WorkInputReservation[]? Inputs,Dictionary<string,int>? Used)? Stock()
                    {
                        if (op?.Inputs is { } bomInputs)
                        {
                            var stepUsed=new Dictionary<string,int>(node.Used,StringComparer.Ordinal);
                            var resolved=new List<WorkInputReservation>(bomInputs.Length);
                            bool needsInspection=false;
                            for (int idx=0;idx<bomInputs.Length;idx++)
                            {
                                var inp=bomInputs[idx];
                                int reqUnits=isResuming ? resumingProg!.View.RemainingInputs![idx].Units : inp.Units*o.Quantity;
                                if (reqUnits==0) continue;
                                var chosen=sight.Targets.FirstOrDefault(t=>t.ResourceId==inp.ResourceId &&
                                    t.Available-stepUsed.GetValueOrDefault(t.TargetId)>=reqUnits &&
                                    (site==m.Place || SensorSightingDisproven?.Invoke(who,t.TargetId,site,sight.Tick,tick)!=true));
                                if (chosen!=null)
                                {
                                    stepUsed[chosen.TargetId]=stepUsed.GetValueOrDefault(chosen.TargetId)+reqUnits;
                                    resolved.Add(new(inp.ResourceId,chosen.TargetId,reqUnits));
                                }
                                else if (site==m.Place || TheyUsedIt(inp.ResourceId,reqUnits) || f.Resources?.Contains(inp.ResourceId)!=true ||
                                    known.ContainsKey(site) && f.Tick<=sight.Tick) return null;
                                else needsInspection=true;
                            }
                            return (null,!needsInspection && resolved.Count>0 ? resolved.ToArray() : null,stepUsed);
                        }
                        if (op?.Resource==null || units<=0) return (null,null,null);
                        string? target=sight.Targets.FirstOrDefault(t=>t.ResourceId==op.Resource &&
                            t.Available-node.Used.GetValueOrDefault(t.TargetId)>=units &&
                            (site==m.Place || SensorSightingDisproven?.Invoke(who,t.TargetId,site,sight.Tick,tick)!=true))?.TargetId;
                        // A report may justify inspecting a remote supply. Arrival must observe real units.
                        if (target==null && (site==m.Place || TheyUsedIt(op.Resource,units) || f.Resources?.Contains(op.Resource)!=true ||
                            known.ContainsKey(site) && f.Tick<=sight.Tick)) return null;
                        return (target,null,null);
                    }
                    if (route==null || levels==null)
                    {
                        if (no=="danger")
                        {
                            nearDanger=true;
                            danger|=!firstWork;
                            if (dWays!=null && stormBlocked!=null && Stock()!=null)
                                foreach (var w in dWays) stormBlocked.Add((w,node.First?.Path));
                        }
                        else Missing(no!,depth);
                        continue;
                    }
                    if (Stock() is not var (target,inputReservations,stepUsed)) { Missing("stock",depth); continue; }
                    Offer first=node.First??new(route,op,f,target,units,inputReservations,capOffer);
                    if (op==null)
                    {
                        if (o.Endpoints==null) { blocker="";finishes=true;return first; }
                        if (bestDeliverEp==null || depEp!.Preference>bestDeliverEp.Preference ||
                            (depEp.Preference==bestDeliverEp.Preference &&
                             (finish<bestDeliverFinish || (finish==bestDeliverFinish && StringComparer.Ordinal.Compare(site,bestDeliverSite)<0))))
                        {
                            bestDeliverEp=depEp;
                            bestDeliverOffer=first;
                            bestDeliverFinish=finish;
                            bestDeliverSite=site;
                        }
                        continue;
                    }
                    long opPref=hasFamilyPref && op.Family!=null ? FamilyPreferenceBps(who,op.Family,tick)-10_000L : 0L;
                    long nextPref=node.PrefScore+opPref;
                    if (firstWork && (op.Output!=o.Final || !known.ContainsKey(site)) &&
                        (isResuming || remaining[op.Output]<remaining[node.Condition]))
                    {
                        long candEst=hasFamilyPref ? (finish+remaining[op.Output])*2_000L-opPref : finish+remaining[op.Output];
                        if (candEst<estimate)
                        {
                            prefix=first;
                            estimate=candEst;
                            if (times!=null)
                            {
                                var afterUsed=new Dictionary<string,int>(stepUsed??node.Used,StringComparer.Ordinal);
                                if (target!=null) afterUsed[target]=afterUsed.GetValueOrDefault(target)+units;
                                times.After=(op.Output,site,finish,levels,afterUsed);
                            }
                        }
                    }
                    if (hasFamilyPref ? best!=long.MaxValue && finish>best+8 : finish>=best) continue;
                    if (serial>=256) { blocker="searchLimit";return answer??pickup; }
                    var used=stepUsed??new Dictionary<string,int>(node.Used);
                    if (target!=null) used[target]=used.GetValueOrDefault(target)+units;
                    var visited=new HashSet<string>(node.Visited,StringComparer.Ordinal) { op.Output };
                    queue.Enqueue(new(site,op.Output,finish,first,visited,used,levels,nextPref),(finish,++serial));
                }
                if (bestDeliverOffer!=null) { blocker=""; finishes=true; return bestDeliverOffer; }
            }
        }
        bool stopped=answer==null && (danger || prefix==null && nearDanger);
        finishes=answer!=null;
        late=missedDeadline || prefix!=null && Journey(who)!=null;
        if (pickup!=null && !stopped) return pickup;
        if (stopped) { blocker="danger"; return null; }
        if (failure=="noCapacity") failure="capacity";
        blocker=answer==null && prefix==null?failure:"";
        return answer??prefix;
    }

    private Mind BeginWork(Mind m,BatchState state,Offer offer,ActorIdentity actor,HazardRecord? activeHazard=null,PersonalMemory? memory=null)
    {
        var o=state.Order;
        var f=offer.Report;
        var op=offer.Op;
        var resumingProg=op!=null && state.OperationProgress is { View.State: "ready" } rp &&
            rp.View.OperationId==op.Id ? rp : null;
        int duration=resumingProg!=null ? resumingProg.View.RemainingDuration : (op?.Duration??1);
        var stepEffects=resumingProg!=null ? resumingProg.View.RemainingEffects : op?.Effects;
        CapacityClaim? capClaim=state.Deposit!=null
            ? (ActiveClaimForOrder(o.OrderId) is {} depClaim ? depClaim with { Revoked=null } : null)
            : offer.Capacity is {} capOffer
                ? CreateCapacityClaim(capOffer.SiteId,capacityReports[(capOffer.SiteId,capOffer.CapacityId)],
                    o.OrderId,op?.Id,state.Assignment,capOffer.Slots,state.Holder,m.Turns,null,"active")
                : null;
        var work=new WorkIntent(o.OrderId,o.SubjectId,o.Quantity,state.Condition,op?.Output??state.Condition,
            offer.Units,f.Source,f.Revision,state.Assignment,actor.Revision,tick,o.ProcedureId,o.Version,
            op?.Id,op?.Tool,offer.Target,stepEffects==null?null:Hash(stepEffects),state.Pickup)
        {
            Tools=op?.Tools?.ToArray(),
            InputReservations=offer.InputReservations,
            CapacityClaim=capClaim,
            EndpointRevision=EffectiveEndpointRevision(state),
            EndpointDeadline=state.EndpointDeadline,
            CheckpointId=resumingProg?.View.CheckpointId
        };
        var purpose=state.Deposit!=null?"collect":op==null?"deliver":"operate";
        string workKind=state.ShortageTicketId!=null?"shortage":"order";
        string workId=state.ShortageTicketId??o.OrderId;
        var next=new PendingStep("",purpose,m.Place,tick+duration)
            { Work=work,MapRevision=CurrentMapRevision==0?null:CurrentMapRevision,Cargo=Cargo(state.Holder),
              Attribution=BuildAttribution(state.Holder,workKind,workId,
                  new(workKind,workId,SubjectId:o.SubjectId,SiteId:m.Place,Tick:tick,Weight:o.Importance),
                  activeHazard,memory) };
        next=next with { Token=TripToken(m,next) };
        ReserveWork(work);
        return m with { Step=next,Due=next.DueTick,Priority=0 };
    }

    private void ReserveWork(WorkIntent work,bool restore=false)
    {
        if (!restore && work.Pickup==null && work.CapacityClaim is {} capClaim)
            ValidateCapacityReservation(work,capClaim);
        bool touchedStock=false;
        if (work.InputReservations is { } reservations)
        {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in reservations)
            {
                ArgumentNullException.ThrowIfNull(r);
                Require(seen.Add(r.TargetId) && r.Units>0 && targets.TryGetValue(r.TargetId,out var store) &&
                    store.Last.ResourceId==r.ResourceId && EffectiveTargetUnits(r.TargetId, store, tick)-store.Reserved>=r.Units,
                    "Unavailable work input.");
            }
            foreach (var r in reservations)
            {
                var store=targets[r.TargetId];
                targets[r.TargetId]=store with { Reserved=store.Reserved+r.Units };
            }
            touchedStock=true;
        }
        if (work.Target is string key)
        {
            var single=targets[key];
            Require(work.Units>0 && EffectiveTargetUnits(key, single, tick)-single.Reserved>=work.Units,"Unavailable work input.");
            targets[key]=single with { Reserved=single.Reserved+work.Units };
            touchedStock=true;
        }
        if (!restore && work.Pickup==null && work.CapacityClaim is {} addClaim)
            capacityClaims.Add(addClaim.ClaimId,addClaim);
        if (!restore && touchedStock && shortages.Count>0) EvaluateThresholdShortages();
    }

    internal OrderView OrderStatus(OrderQuery q,ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(q);
        if (!batches.TryGetValue(q.OrderId,out var b))
        {
            if (shortagesByOrderId.TryGetValue(q.OrderId,out var tid) && shortages.TryGetValue(tid,out var st))
            {
                var so=st.Order;
                var active=ActiveShortageEndpoints(st);
                var emptyOrder=new WorkOrder(so.OrderId,"",so.SubjectId,so.Quantity,so.Condition,so.ProcedureId,
                    so.Version,so.Final,so.Destination,so.Authority,so.Deadline,so.Importance,so.Source)
                {
                    Endpoints=CopyEndpoints(so.Endpoints)
                };
                bool hasFlexShortage=so.Endpoints!=null || st.EndpointRevision!=null;
                return new(emptyOrder,null,PreferredEndpointSite(active,so.Destination),so.Condition,0,
                    st.BatchAssignment,st.Status,null,null,null,null,null,null,null,null,null)
                {
                    Endpoints=hasFlexShortage?CopyEndpoints(active):null,
                    EndpointRevision=EffectiveShortageEndpointRevision(st),
                    EffectiveDeadline=hasFlexShortage?EffectiveShortageDeadline(st):null
                };
            }
            throw new KeyNotFoundException($"Unknown order '{q.OrderId}'.");
        }
        if (b.Unclaimed==true)
        {
            var st=shortages[b.ShortageTicketId!];
            var activeUnclaimed=ActiveEndpoints(b);
            bool hasFlexUnclaimed=b.Order.Endpoints!=null || b.EndpointRevision!=null;
            return new(CopyOrder(b.Order) with { ActorId="" },null,
                b.Deposit?.SiteId??b.PickupSiteId??st.LastRelease?.SiteId??b.Last?.SiteId??PreferredEndpointSite(activeUnclaimed,b.Order.Destination),
                b.Condition,b.Completed,b.Assignment,st.Status,null,null,null,b.Last,null,null,b.Deposit,b.Pickup,
                b.DepositRevision)
            {
                CapacityClaim=ActiveClaimForOrder(q.OrderId),
                ConditionExpiresAt=b.ConditionExpiresAt,
                LastPassiveChange=b.LastPassiveChange,
                Endpoints=hasFlexUnclaimed?CopyEndpoints(activeUnclaimed):null,
                EndpointRevision=EffectiveEndpointRevision(b),
                EffectiveDeadline=hasFlexUnclaimed?EffectiveDeadline(b):null,
                OperationProgress=CopyOperationProgressView(b.OperationProgress?.View)
            };
        }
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
            "route"=>"observeRoute","deadline"=>"expired","expired" or "unrecoverable"=>"returnOrder","window"=>"wait","searchLimit"=>"reduceAlternatives",
            "reserve"=>"recoverOrTransfer","capacity"=>"waitOrRelease","capacityHeld"=>"depositOrRelease","paused"=>"resumeOrAbandon",
            _=>"refreshObservation"
        };
        string? holder=b.Deposit==null?b.Holder:null;
        bool hasFlex=b.Order.Endpoints!=null || b.EndpointRevision!=null;
        string? deliveredSite=b.Last?.Kind=="delivered"?b.Last.SiteId:null;
        return new(CopyOrder(b.Order),holder,b.Deposit?.SiteId??b.Returned?.SiteId??(b.Last?.Kind=="delivered"?b.Last.SiteId:m.Place),
            b.Condition,b.Completed,b.Assignment,status,blocker,recovery,done?null:m.Step?.Work,b.Last,
            done?null:b.Holder,done?null:holder,b.Deposit,b.Pickup,b.DepositRevision)
        {
            CapacityClaim=ActiveClaimForOrder(b.Order.OrderId),
            ConditionExpiresAt=done?null:b.ConditionExpiresAt,
            LastPassiveChange=b.LastPassiveChange,
            Endpoints=hasFlex?CopyEndpoints(ActiveEndpoints(b)):null,
            EndpointRevision=EffectiveEndpointRevision(b),
            EffectiveDeadline=hasFlex?EffectiveDeadline(b):null,
            DeliveredSiteId=deliveredSite,
            OperationProgress=CopyOperationProgressView(b.OperationProgress?.View)
        };
    }
}
