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
    private void CheckDeposit(BatchState b)
    {
        Require(b.DepositRevision is null or >0,"Invalid deposit generation.");
        if (b.Deposit is not {} d)
        {
            Require(b.Pickup==null,"Observation without stationary custody.");
            return;
        }
        var o=b.Order;
        Require(b.Returned==null && b.Last?.Kind!="delivered" && d.OrderId==o.OrderId &&
            d.SubjectId==o.SubjectId && d.Quantity==o.Quantity && d.Condition==b.Condition &&
            d.Source==(o.Source??o.Authority) && d.Assignment>=0 && d.Assignment<=b.Assignment &&
            d.Revision==b.DepositRevision && d.Tick>=0 && d.Tick<=tick &&
            d.ReadyAt>=d.Tick && d.ReadyAt<o.Deadline && !retiredSites.Contains(d.SiteId) &&
            reports.TryGetValue((d.ActorId,d.SiteId),out var f) && d.Survey>0 &&
            f.Revision>=d.Survey && (d.Assignment!=b.Assignment || d.ActorId==b.Holder),"Invalid deposit.");
        Require(!(d.CapacityClaimId!=null && d.CapacityId!=null),
            "Specify either capacityClaimId or capacityId on deposit, not both.");
        if (d.CapacityClaimId!=null) ModuleCatalog.CheckId(d.CapacityClaimId,"capacityClaimId");
        if (d.CapacityId!=null) ModuleCatalog.CheckId(d.CapacityId,"capacityId");
        Require(d.CapacitySlots==null || (d.CapacityId!=null && d.CapacitySlots is >=1 and <=10000),
            "Invalid deposit capacity slots.");
        if (b.Pickup is {} p) CheckPickup(b,p);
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
            reports.TryGetValue((b.Holder,m.Place),out var f) && f.Access && f.Source==d.Source &&
            f.Revision==d.Survey && tick-f.Tick<World.Retention,"Unconfirmed deposit.");
        var next=b with { Deposit=d,DepositRevision=d.Revision };
        CheckDeposit(next);
        CheckDepositCapacityBinding(next,d);
        batches[d.OrderId]=next;
        ApplyDepositCapacityBinding(next,d,m.Turns);
        WakeHolder(b.Holder);
        return true;
    }

    private void CheckPickup(BatchState b,PickupReport p)
    {
        Require(b.Deposit is {} d && p.OrderId==d.OrderId && p.ActorId==b.Holder &&
            p.SubjectId==d.SubjectId && p.Quantity==d.Quantity && p.Condition==d.Condition &&
            p.SiteId==d.SiteId && p.Source==d.Source && p.Assignment==b.Assignment &&
            p.DepositRevision==d.Revision && p.Revision>0 && p.Tick>=d.Tick && p.Tick<=tick &&
            p.State is "ready" or "missing" or "waiting" && (p.State!="ready" || p.Tick>=d.ReadyAt) &&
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
        if (!reports.TryGetValue((b.Holder,d.SiteId),out var f) || f.Source!=d.Source ||
            tick-f.Tick>=World.Retention) return "observation";
        if (!f.Access) return "access";
        if (b.Pickup is not {} p || p.Survey!=f.Revision || tick-p.Tick>=World.Retention)
            return "observation";
        if (p.State!="ready") return p.State;
        if (b.Last?.Step?.Work?.Pickup==p && b.Proof?.Failure is {} why) return why;
        return null;
    }

    private Offer? FindPickup(Mind m,BatchState b,List<Route> routes,Dictionary<string,Sighting> known,out string blocker)
    {
        string site=b.Deposit!.SiteId;
        blocker=PickupBlocker(b)??"";
        if (blocker!="") return null;
        var route=routes.FirstOrDefault(r=>r.Place==site);
        if (route==null) { blocker="route"; return null; }
        if (tick+route.Distance+1>b.Order.Deadline && Journey(b.Holder)!=null)
            route=WeightedRoutes(m.Place,known,null).First(r=>r.Place==site);
        if (tick+route.Distance+1>b.Order.Deadline) { blocker="deadline"; return null; }
        return new(route,null,reports[(b.Holder,site)],null,0);
    }
}
