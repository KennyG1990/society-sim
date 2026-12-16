namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    private sealed record CapacityOffer(string SiteId,string CapacityId,string? Kind,long Revision,int Slots,string Scope);
    private sealed record Offer(Route Path,Operation? Op,FacilityReport Report,string? Target,int Units,
        WorkInputReservation[]? InputReservations=null,CapacityOffer? Capacity=null);
    private sealed record SearchNode(string Place,string Condition,long At,Offer? First,HashSet<string> Visited,
        Dictionary<string,int> Used,LevelState[] Levels,long PrefScore=0);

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
        if (state.ConditionTerminal==true) { blocker="unrecoverable"; return null; }
        if (state.ConditionExpiresAt is long expNow && tick>=expNow) { blocker="expired"; return null; }
        if (ActiveClaimForOrder(o.OrderId) is { State: "held" }) { blocker="capacityHeld"; return null; }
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
        if (state.Condition!=o.Final && !remaining.ContainsKey(state.Condition) && HasAnyPassiveHistory(o.OrderId))
        { blocker="unrecoverable"; return null; }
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
                if (hasFamilyPref)
                {
                    if (end<best) best=end;
                    long rank=end*2_000L-node.PrefScore;
                    if (rank<bestRank || (rank==bestRank && end<answerEnd))
                    {
                        bestRank=rank;
                        answerEnd=end;
                        answer=node.First;
                    }
                }
                else if (end<best) { best=end; answer=node.First; }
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
                    if (op.Capacity!=null && RequiredCapacitySlots(op.Capacity,o.Quantity)==int.MaxValue)
                    { Missing("capacity",depth); continue; }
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
                    if (op?.Tools is { } reqTools && !reqTools.All(t=>f.Tools.Contains(t)))
                    { Missing("equipment",depth); continue; }
                    if (op?.Capacity==null && state.Proof?.Failure is string reason && state.Last?.Step?.Work is {} failed &&
                        state.Last.ActorId==who && state.Last.SiteId==site &&
                        (state.Cancellation?.Survey??failed.Survey)==f.Revision &&
                        failed.Pickup==null && failed.Operation==op?.Id && failed.Assignment==state.Assignment)
                    { Missing(reason,depth); continue; }
                    CapacityOffer? capOffer=null;
                    if (op?.Capacity is {} capReq)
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
                                state.Last.ActorId==who && state.Last.SiteId==site &&
                                (state.Cancellation?.Survey??prevWork.Survey)==f.Revision &&
                                prevWork.Pickup==null && prevWork.Operation==op.Id && prevWork.Assignment==state.Assignment &&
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
                    var route=exits.FirstOrDefault(r=>r.Place==site);
                    if (route==null) { Missing("route",depth); continue; }
                    int duration=op?.Duration??1;
                    long until=Math.Min(o.Deadline-(op==null?0:remaining[op.Output]),op?.End??MaxTick);
                    long maxFinish=node.First==null && state.ConditionExpiresAt is long condExp
                        ? Math.Min(until,condExp-1)
                        : until;
                    if (node.At+route.Distance+duration>maxFinish && Journey(who)!=null)
                        route=WeightedRoutes(node.Place,known,null).First(r=>r.Place==site);
                    long start=node.At+route.Distance;
                    if (start<(op?.Start??0)) { Missing("window",depth); continue; }
                    long finish=start+duration;
                    if (finish>maxFinish)
                    {
                        Missing(node.First==null && state.ConditionExpiresAt is long ce && finish>=ce && finish<=until
                            ? "expired" : "deadline",depth);
                        continue;
                    }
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
                    WorkInputReservation[]? inputReservations=null;
                    Dictionary<string,int>? stepUsed=null;
                    if (op?.Inputs is { } bomInputs)
                    {
                        stepUsed=new Dictionary<string,int>(node.Used,StringComparer.Ordinal);
                        var resolved=new List<WorkInputReservation>(bomInputs.Length);
                        bool missingStock=false;
                        bool needsInspection=false;
                        foreach (var inp in bomInputs)
                        {
                            int reqUnits=inp.Units*o.Quantity;
                            var chosen=sight.Targets.FirstOrDefault(t=>t.ResourceId==inp.ResourceId &&
                                t.Available-stepUsed.GetValueOrDefault(t.TargetId)>=reqUnits);
                            if (chosen!=null)
                            {
                                stepUsed[chosen.TargetId]=stepUsed.GetValueOrDefault(chosen.TargetId)+reqUnits;
                                resolved.Add(new(inp.ResourceId,chosen.TargetId,reqUnits));
                            }
                            else if (site==m.Place || f.Resources?.Contains(inp.ResourceId)!=true ||
                                known.ContainsKey(site) && f.Tick<=sight.Tick)
                            {
                                missingStock=true;
                                break;
                            }
                            else needsInspection=true;
                        }
                        if (missingStock) { Missing("stock",depth); continue; }
                        if (!needsInspection) inputReservations=resolved.ToArray();
                    }
                    else if (op?.Resource!=null)
                    {
                        target=sight.Targets.FirstOrDefault(t=>t.ResourceId==op.Resource &&
                            t.Available-node.Used.GetValueOrDefault(t.TargetId)>=units)?.TargetId;
                        // A report may justify inspecting a remote supply. Arrival must observe real units.
                        if (target==null && (site==m.Place || f.Resources?.Contains(op.Resource)!=true ||
                            known.ContainsKey(site) && f.Tick<=sight.Tick)) { Missing("stock",depth); continue; }
                    }
                    Offer first=node.First??new(route,op,f,target,units,inputReservations,capOffer);
                    if (op==null) { blocker="";return first; }
                    long opPref=hasFamilyPref && op.Family!=null ? FamilyPreferenceBps(who,op.Family,start)-10_000L : 0L;
                    long nextPref=node.PrefScore+opPref;
                    if (node.First==null && (op.Output!=o.Final || !known.ContainsKey(site)) &&
                        remaining[op.Output]<remaining[node.Condition])
                    {
                        long candEst=hasFamilyPref ? (finish+remaining[op.Output])*2_000L-opPref : finish+remaining[op.Output];
                        if (candEst<estimate) { prefix=first; estimate=candEst; }
                    }
                    if (hasFamilyPref ? best!=long.MaxValue && finish>best+8 : finish>=best) continue;
                    if (serial>=256) { blocker="searchLimit";return answer; }
                    var used=stepUsed??new Dictionary<string,int>(node.Used);
                    if (target!=null) used[target]=used.GetValueOrDefault(target)+units;
                    var visited=new HashSet<string>(node.Visited,StringComparer.Ordinal) { op.Output };
                    queue.Enqueue(new(site,op.Output,finish,first,visited,used,levels,nextPref),(finish,++serial));
                }
            }
        }
        // A preferred first leg can fit its own window but leave no time for the last mile.
        // Retry the whole chain before selecting partial work for a different specialist.
        if (answer==null && !fastest && Journey(who)!=null && (prefix!=null || missedDeadline))
            return FindWork(m,state,actor,known,WeightedRoutes(m.Place,known,null),out blocker,true,shortages);
        if (failure=="noCapacity") failure="capacity";
        blocker=answer==null && prefix==null?failure:"";
        return answer??prefix;
    }

    private Mind BeginWork(Mind m,BatchState state,Offer offer,ActorIdentity actor)
    {
        var o=state.Order;
        var f=offer.Report;
        var op=offer.Op;
        CapacityClaim? capClaim=state.Deposit!=null
            ? (ActiveClaimForOrder(o.OrderId) is {} depClaim ? depClaim with { Revoked=null } : null)
            : offer.Capacity is {} capOffer
                ? CreateCapacityClaim(capOffer.SiteId,capacityReports[(capOffer.SiteId,capOffer.CapacityId)],
                    o.OrderId,op!.Id,state.Assignment,capOffer.Slots,state.Holder,m.Turns,null,"active")
                : null;
        var work=new WorkIntent(o.OrderId,o.SubjectId,o.Quantity,state.Condition,op?.Output??state.Condition,
            offer.Units,f.Source,f.Revision,state.Assignment,actor.Revision,tick,o.ProcedureId,o.Version,
            op?.Id,op?.Tool,offer.Target,op?.Effects==null?null:Hash(op.Effects),state.Pickup)
        {
            Tools=op?.Tools?.ToArray(),
            InputReservations=offer.InputReservations,
            CapacityClaim=capClaim
        };
        var purpose=state.Deposit!=null?"collect":op==null?"deliver":"operate";
        var next=new PendingStep("",purpose,m.Place,tick+(op?.Duration??1))
            { Work=work,MapRevision=CurrentMapRevision==0?null:CurrentMapRevision,Cargo=Cargo(state.Holder) };
        next=next with { Token=TripToken(m,next) };
        ReserveWork(work);
        return m with { Step=next,Due=next.DueTick,Priority=0 };
    }

    private void ReserveWork(WorkIntent work,bool restore=false)
    {
        if (!restore && work.Operation!=null && work.CapacityClaim is {} capClaim)
            ValidateCapacityReservation(work,capClaim);
        bool touchedStock=false;
        if (work.InputReservations is { } reservations)
        {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in reservations)
            {
                ArgumentNullException.ThrowIfNull(r);
                Require(seen.Add(r.TargetId) && r.Units>0 && targets.TryGetValue(r.TargetId,out var store) &&
                    store.Last.ResourceId==r.ResourceId && store.Units-store.Reserved>=r.Units,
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
            Require(work.Units>0 && single.Units-single.Reserved>=work.Units,"Unavailable work input.");
            targets[key]=single with { Reserved=single.Reserved+work.Units };
            touchedStock=true;
        }
        if (!restore && work.Operation!=null && work.CapacityClaim is {} addClaim)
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
                var emptyOrder=new WorkOrder(so.OrderId,"",so.SubjectId,so.Quantity,so.Condition,so.ProcedureId,
                    so.Version,so.Final,so.Destination,so.Authority,so.Deadline,so.Importance,so.Source);
                return new(emptyOrder,null,so.Destination,so.Condition,0,st.BatchAssignment,st.Status,null,null,
                    null,null,null,null,null,null,null);
            }
            throw new KeyNotFoundException($"Unknown order '{q.OrderId}'.");
        }
        if (b.Unclaimed==true)
        {
            var st=shortages[b.ShortageTicketId!];
            return new(b.Order with { ActorId="" },null,
                b.Deposit?.SiteId??b.PickupSiteId??st.LastRelease?.SiteId??b.Last?.SiteId??b.Order.Destination,
                b.Condition,b.Completed,b.Assignment,st.Status,null,null,null,b.Last,null,null,b.Deposit,b.Pickup,
                b.DepositRevision)
            {
                CapacityClaim=ActiveClaimForOrder(q.OrderId),
                ConditionExpiresAt=b.ConditionExpiresAt,
                LastPassiveChange=b.LastPassiveChange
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
            "reserve"=>"recoverOrTransfer","capacity"=>"waitOrRelease","capacityHeld"=>"depositOrRelease",
            _=>"refreshObservation"
        };
        string? holder=b.Deposit==null?b.Holder:null;
        return new(b.Order,holder,b.Deposit?.SiteId??b.Returned?.SiteId??(done?b.Order.Destination:m.Place),
            b.Condition,b.Completed,b.Assignment,status,blocker,recovery,done?null:m.Step?.Work,b.Last,
            done?null:b.Holder,done?null:holder,b.Deposit,b.Pickup,b.DepositRevision)
        {
            CapacityClaim=ActiveClaimForOrder(b.Order.OrderId),
            ConditionExpiresAt=done?null:b.ConditionExpiresAt,
            LastPassiveChange=b.LastPassiveChange
        };
    }
}
