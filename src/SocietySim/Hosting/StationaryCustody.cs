namespace SocietySim.Hosting;

public sealed record DepositReceipt(string OrderId,string ActorId,string SubjectId,int Quantity,string Condition,
    string SiteId,string Source,long Assignment,long Revision,long Tick,long ReadyAt,long Survey)
{
    public string? CapacityClaimId { get; init; }
    public string? CapacityId { get; init; }
    public int? CapacitySlots { get; init; }
}
public sealed record PickupReport(string OrderId,string ActorId,string SubjectId,int Quantity,string Condition,
    string SiteId,string Source,long Assignment,long DepositRevision,long Revision,long Tick,long Survey,string State);

public sealed partial class EngineSession
{
    public bool DepositOrder(DepositReceipt input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (NetworkInTransit(input.ActorId))
            throw new ArgumentException("In-transit participant cannot deposit local work orders.");
        if (input.Tick < NetworkTick)
            throw new ArgumentException("Deposit predates existing settlement network history.");
        return RecordApplied(Decisions.DepositOrder(input), input.Tick, "behavior", "depositOrder",
            actorId: input.ActorId, siteId: input.SiteId, subjectId: input.SubjectId, referenceId: input.OrderId);
    }
    public bool ReportPickup(PickupReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (NetworkInTransit(input.ActorId))
            throw new ArgumentException("In-transit participant cannot report local pickups.");
        if (input.Tick < NetworkTick)
            throw new ArgumentException("Pickup report predates existing settlement network history.");
        return RecordApplied(Decisions.ReportPickup(input), input.Tick, "behavior", "reportPickup",
            actorId: input.ActorId, siteId: input.SiteId, subjectId: input.SubjectId, referenceId: input.OrderId);
    }
}

internal sealed partial class Behavior
{
    private void CheckDeposit(BatchState b,bool restoring=false)
    {
        Require(b.DepositRevision is null or >0,"Invalid deposit generation.");
        if (b.Deposit is not {} d)
        {
            Require(b.Pickup==null,"Observation without stationary custody.");
            return;
        }
        var o=b.Order;
        long maxReadyAt=restoring && b.EndpointRevision!=null ? MaxTick : EffectiveDeadline(b);
        Require(b.Returned==null && b.Last?.Kind!="delivered" && d.OrderId==o.OrderId &&
            d.SubjectId==o.SubjectId && d.Quantity==o.Quantity &&
            d.Source==(o.Source??o.Authority) && d.Assignment>=0 && d.Assignment<=b.Assignment &&
            d.Revision==b.DepositRevision && d.Tick>=0 && d.Tick<=tick &&
            d.ReadyAt>=d.Tick && d.ReadyAt<maxReadyAt && !retiredSites.Contains(d.SiteId) &&
            reports.TryGetValue((d.ActorId,d.SiteId),out var f) && d.Survey>0 &&
            f.Revision>=d.Survey && (d.Assignment!=b.Assignment || d.ActorId==b.Holder),"Invalid deposit.");
        var chain=DepositPassiveChain(o.OrderId,d.Revision);
        if (chain==null || chain.Count==0)
            Require(d.Condition==b.Condition,"Invalid deposit.");
        else
        {
            var firstTrans=procedures[(o.ProcedureId,o.Version)].PassiveTransitions?.FirstOrDefault(t=>
                t.Input==chain[0].PriorCondition && t.Output==chain[0].ObservedCondition);
            Require(chain[0].PriorCondition==d.Condition && chain[^1].ObservedCondition==b.Condition &&
                chain[0].Tick>=d.Tick &&
                (firstTrans?.MinElapsed==null || chain[0].Tick-d.Tick>=firstTrans.MinElapsed.Value) &&
                chain.All(x=>x.SiteId==d.SiteId && x.Source==d.Source && x.SubjectId==d.SubjectId &&
                    x.Quantity==d.Quantity && (x.ExpiresAt==null || x.ExpiresAt.Value>=d.Tick)) &&
                b.LastPassiveChange==chain[^1],
                "Invalid deposit.");
        }
        Require(!(d.CapacityClaimId!=null && d.CapacityId!=null),
            "Specify either capacityClaimId or capacityId on deposit, not both.");
        if (d.CapacityClaimId!=null) ModuleCatalog.CheckId(d.CapacityClaimId,"capacityClaimId");
        if (d.CapacityId!=null) ModuleCatalog.CheckId(d.CapacityId,"capacityId");
        Require(d.CapacitySlots==null || (d.CapacityId!=null && d.CapacitySlots is >=1 and <=10000),
            "Invalid deposit capacity slots.");
        if (b.Pickup is {} p) CheckPickup(b,p,live:false);
    }

    internal bool DepositOrder(DepositReceipt d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var b=batches[d.OrderId];
        if (b.Deposit==d) return false;
        var m=minds[b.Holder];
        Require(b.Unclaimed!=true && b.Deposit==null && d.ActorId==b.Holder && d.Assignment==b.Assignment &&
            carrying.GetValueOrDefault(b.Holder)==d.OrderId && m.Place==d.SiteId && m.Step==null &&
            m.BusyAt!=tick && d.Tick==tick && d.Revision>0 && d.Revision-1==(b.DepositRevision??0) &&
            reports.TryGetValue((b.Holder,m.Place),out var f) && f.Access &&
            RegionFacilityBlocked?.Invoke(b.Holder, m.Place) != true && f.Source==d.Source &&
            f.Revision==d.Survey && tick-f.Tick<World.Retention,"Unconfirmed deposit.");
        Require(b.ConditionTerminal!=true && (b.ConditionExpiresAt is not long exp || tick<exp),
            "Cannot deposit an expired or unrecoverable batch.");
        var next=b with { Deposit=d,DepositRevision=d.Revision,
            LastPassiveChange=b.ConditionExpiresAt==null ? null : b.LastPassiveChange };
        CheckDeposit(next);
        CheckDepositCapacityBinding(next,d);
        batches[d.OrderId]=next;
        ApplyDepositCapacityBinding(next,d,m.Turns);
        WakeHolder(b.Holder);
        return true;
    }

    private void CheckPickup(BatchState b,PickupReport p,bool live=true)
    {
        if (b.Deposit is not {} d) throw new ArgumentException("Invalid pickup observation.");
        bool conditionOk=p.Condition==b.Condition;
        if (!conditionOk && !live && DepositPassiveChain(d.OrderId,d.Revision) is { Count:>0 } chain)
        {
            conditionOk=p.Condition==d.Condition && p.Tick<=chain[0].Tick;
            for (int i=0;!conditionOk && i<chain.Count;i++)
                if (chain[i].ObservedCondition==p.Condition && p.Tick>=chain[i].Tick &&
                    (i+1==chain.Count || p.Tick<=chain[i+1].Tick))
                    conditionOk=true;
        }
        bool readyTimeOk=p.State!="ready" || p.Tick>=d.ReadyAt || HasPassiveChangeForDeposit(d.OrderId,d.Revision);
        Require(p.OrderId==d.OrderId && p.ActorId==b.Holder &&
            p.SubjectId==d.SubjectId && p.Quantity==d.Quantity && conditionOk &&
            p.SiteId==d.SiteId && p.Source==d.Source && p.Assignment==b.Assignment &&
            p.DepositRevision==d.Revision && p.Revision>0 && p.Tick>=d.Tick && p.Tick<=tick &&
            p.State is "ready" or "missing" or "waiting" && readyTimeOk &&
            reports.TryGetValue((b.Holder,d.SiteId),out var f) && p.Survey>0 && p.Survey<=f.Revision,
            "Invalid pickup observation.");
    }

    internal bool ReportPickup(PickupReport p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var b=batches[p.OrderId];
        if (b.Pickup==p) return false;
        Require(b.Unclaimed!=true,"Invalid pickup observation.");
        CheckPickup(b,p);
        var f=reports[(b.Holder,p.SiteId)];
        Require(p.Tick==tick && p.Revision-1==(b.Pickup?.Revision??0) && p.Survey==f.Revision &&
            p.Source==f.Source && tick-f.Tick<World.Retention,"Stale pickup observation.");
        batches[p.OrderId]=b with { Pickup=p };
        WakeHolder(b.Holder);
        return true;
    }

    private string? PickupBlocker(BatchState b)
    {
        var d=b.Deposit!;
        if (b.ConditionTerminal==true) return "unrecoverable";
        if (b.ConditionExpiresAt is long exp && tick>=exp) return "expired";
        if (!reports.TryGetValue((b.Holder,d.SiteId),out var f) || f.Source!=d.Source ||
            tick-f.Tick>=World.Retention) return "observation";
        if (!f.Access || RegionFacilityBlocked?.Invoke(b.Holder, d.SiteId) == true) return "access";
        if (b.Pickup is not {} p || p.Condition!=b.Condition || p.Survey!=f.Revision || tick-p.Tick>=World.Retention)
            return "observation";
        if (p.State!="ready") return p.State;
        if (b.Last?.Step?.Work?.Pickup==p && b.Proof?.Failure is {} why) return why;
        return null;
    }

    private Offer? FindPickup(Mind m,BatchState b,List<Route> routes,Dictionary<string,Sighting> known,bool fastest,Func<Route,bool>? dares,out string blocker)
    {
        var o=b.Order;
        var proc=procedures[(o.ProcedureId,o.Version)];
        var remaining=new Dictionary<string,long>(StringComparer.Ordinal) { [o.Final]=1 };
        for (int i=0;i<proc.Operations.Length;i++)
        {
            bool changed=false;
            foreach (var r in proc.Operations)
                if (remaining.TryGetValue(r.Output,out long cost) &&
                    remaining.GetValueOrDefault(r.Input,long.MaxValue)>cost+r.Duration)
                { remaining[r.Input]=cost+r.Duration; changed=true; }
            if (!changed) break;
        }
        if (b.ConditionTerminal==true) { blocker="unrecoverable"; return null; }
        if (b.ConditionExpiresAt is long expNow && tick>=expNow) { blocker="expired"; return null; }
        if (b.OperationProgress is { View.State: "paused" }) { blocker="paused"; return null; }
        if (b.OperationProgress is { View.State: "ready" } resProg &&
            proc.Operations.FirstOrDefault(r=>r.Id==resProg.View.OperationId) is {} resOp &&
            remaining.TryGetValue(resOp.Output,out long resOutCost))
        {
            long resNeed=resOutCost+resProg.View.RemainingDuration;
            if (remaining.GetValueOrDefault(resProg.View.IntermediateCondition,long.MaxValue)>resNeed)
                remaining[resProg.View.IntermediateCondition]=resNeed;
        }
        string site=b.Deposit!.SiteId;
        if (!remaining.ContainsKey(b.Condition))
        {
            if (b.OperationProgress?.View.State!="abandoned" && CanReachViaPassive(proc,b.Condition,[..remaining.Keys]))
            {
                blocker=PickupBlocker(b)??"waiting";
                return null;
            }
            blocker="unrecoverable";
            return null;
        }
        blocker=PickupBlocker(b)??"";
        if (blocker!="") return null;
        var route=routes.FirstOrDefault(r=>r.Place==site);
        if (route==null) { blocker="route"; return null; }
        long effDeadline=EffectiveDeadline(b);
        var activeEndpoints=ActiveEndpoints(b);
        long MinFirstStep(bool fast)
        {
            if (b.Condition!=o.Final)
                return b.OperationProgress is { View.State: "ready" } rp
                    ? rp.View.RemainingDuration
                    : proc.Operations.Where(op=>op.Input==b.Condition && remaining.ContainsKey(op.Output)).Min(op=>op.Duration);
            if (o.Endpoints==null)
                return site==o.Destination ? 1 : ((fast
                    ? WeightedRoutes(site,known,null,b.Holder)
                    : Routes(site,known,b.Holder))
                    .FirstOrDefault(r=>r.Place==o.Destination)?.Distance??1)+1;
            var rs=fast ? WeightedRoutes(site,known,null,b.Holder) : Routes(site,known,b.Holder);
            int? bestDist=null;
            foreach (var ep in activeEndpoints)
            {
                if (retiredSites.Contains(ep.SiteId)) continue;
                int? d=ep.SiteId==site ? 0 : rs.FirstOrDefault(r=>r.Place==ep.SiteId)?.Distance;
                if (d!=null && (bestDist==null || d.Value<bestDist.Value)) bestDist=d.Value;
            }
            return (bestDist??1)+1;
        }
        string? Against(Route way,bool fast)
        {
            long collectEnd=tick+way.Distance+1;
            if (collectEnd>effDeadline) return "deadline";
            if (b.ConditionExpiresAt is long exp && (collectEnd>=exp || collectEnd+MinFirstStep(fast)>=exp)) return "expired";
            return dares?.Invoke(way)==false ? "danger" : null;
        }
        string? against=fastest ? "deadline" : Against(route,false);
        if (against!=null && CanHurry(b.Holder))
        {
            var ways=AllWays(m.Place,known,b.Holder)[site];
            if (fastest) ways=[..ways.OrderBy(w=>w.Distance)];
            foreach (var way in ways)
            {
                string? now=Against(way,true);
                if (now==null) { (route,against)=(way,null); break; }
                if (against!="danger" || now=="danger") against=now;
            }
        }
        if (against!=null) { blocker=against; return null; }
        return new(route,null,reports[(b.Holder,site)],null,0);
    }
}
