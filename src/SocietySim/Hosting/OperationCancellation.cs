namespace SocietySim.Hosting;

// The trusted adapter authenticates the journal entry. Never use this for an unknown physical outcome.
public sealed record OperationCancellation(string ActorId,string Token,string OrderId,string Authority,
    long Assignment,long Identity,long Tick,string EvidenceId,bool Unconsumed,WorkProof Work,
    string? SessionId=null,long? Revision=null);
internal sealed record CancellationRecord(OperationCancellation Request,long Survey)
{
    public long? CapacityRevision { get; init; }
}

public sealed partial class EngineSession
{
    public LifeEvent CancelOperation(OperationCancellation request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        if (NetworkInTransit(request.ActorId))
            throw new ArgumentException("In-transit participant cannot cancel local operations.");
        if (request.Tick < NetworkTick)
            throw new ArgumentException("Operation cancellation predates existing settlement network history.");
        var ev = Decisions.CancelOperation(request, executionSession, identities!, out bool replayed);
        if (replayed) return ev;
        return RecordMutation(ev, request.Tick, "behavior", "cancelOperation", eventId: request.EvidenceId,
            actorId: request.ActorId, siteId: ev.SiteId, referenceId: request.OrderId);
    }
}

internal sealed partial class Behavior
{
    private static void CheckUnconsumed(OperationCancellation r,WorkOrder order,PendingStep pending,string site)
    {
        ModuleCatalog.CheckId(r.EvidenceId,"evidence");
        Require(r.Unconsumed && r.Authority==order.Authority && r.OrderId==order.OrderId &&
            r.Token==pending.Token && pending.Purpose=="operate" && pending.Destination==site &&
            pending.Work is { Operation:not null, Pickup:null } w &&
            r.Tick>=w.Started && r.Tick<pending.DueTick && r.Assignment==w.Assignment && r.Identity==w.Identity &&
            r.Work is { Witness:null } proof && proof.Failure is "interrupted" or "unavailable" or "access" &&
            proof.OrderId==r.OrderId && proof.SiteId==site && proof.Source==w.Source &&
            proof.SubjectId==w.SubjectId && proof.Quantity==w.Quantity && proof.Condition==w.Input,
            "Expected a pre-due, unchanged and unconsumed operation receipt.");
    }

    internal LifeEvent CancelOperation(OperationCancellation r, string session, ActorIdentities ids) =>
        CancelOperation(r, session, ids, out _);

    internal LifeEvent CancelOperation(OperationCancellation r, string session, ActorIdentities ids, out bool replayed)
    {
        replayed = false;
        ArgumentNullException.ThrowIfNull(r);
        var m=minds[r.ActorId];
        if (World.Execution=="mixed") CheckSession(session,r.SessionId);
        else Require(r.SessionId==null,"Unexpected execution session.");
        var b=batches[r.OrderId];
        Require(b.Unclaimed!=true && HostExecutes(m) && r.Revision==m.Owner?.Revision && b.Holder==r.ActorId &&
            carrying.GetValueOrDefault(r.ActorId)==r.OrderId && r.Assignment==b.Assignment &&
            ids.Resolve(new(ActorId:r.ActorId))?.Revision==r.Identity,"Stale assignment or execution owner.");
        var durable=r with { SessionId=null };
        if (b.Cancellation?.Request==durable)
        {
            replayed = true;
            return b.Last!;
        }
        var step=m.Step??throw new ArgumentException("No scheduled operation.");
        CheckUnconsumed(r,b.Order,step,m.Place);
        Require(r.Tick==tick && !m.Waiting && queue.Contains(Key(m)) &&
            b.Cancellation?.Request.EvidenceId!=r.EvidenceId,"Stale or conflicting cancellation.");

        // Only after validation release the requested reservation. No early completion, learning or credit.
        // They think again at once, because another way may work. If another operation was already
        // cancelled for them in this tick, wait until the next tick so the clock moves on (#645).
        bool cancelledThisTick =
            (b.Cancellation?.Request is { ActorId: var prevActor, Tick: var prevTick } && prevActor == r.ActorId && prevTick == tick) ||
            (m.LastResult is { Kind: "cancelled", Tick: var lastTick } && lastTick == tick);
        long? capRev=step.Work?.CapacityClaim is {} wc ? capacityReports[(wc.SiteId,wc.CapacityId)].Revision : null;
        var record=new CancellationRecord(durable,reports[(r.ActorId,m.Place)].Revision) { CapacityRevision=capRev };
        SettleWork(m,step,new HostResult(r.ActorId,r.Token,false) { Work=r.Work },ids,record);
        var result=batches[r.OrderId].Last!;
        queue.Remove(Key(m));
        long again = cancelledThisTick ? tick + 1 : tick;
        Schedule(m with { Step=null,Due=again,Priority=Urgency(m.Profile,again),Choice=null,
            LastResult=result,LastReceipt=null }, ids);
        WakeDueAssetHoldersForOrder(r.OrderId, r.ActorId);
        return result;
    }

    private void CheckCancellation(BatchState b)
    {
        Require((b.Last?.Kind=="cancelled")== (b.Cancellation!=null),"Missing cancellation evidence.");
        if (b.Cancellation is not {} record) return;
        var r=record.Request;
        var last=b.Last!;
        CheckUnconsumed(r,b.Order,last.Step!,last.SiteId);
        Require(r.SessionId==null && r.ActorId==last.ActorId && r.Tick==last.Tick && r.Work==b.Proof &&
            r.Assignment<=b.Assignment && r.Identity>0 &&
            (World.Execution=="mixed"?r.Revision is >0:r.Revision==null) &&
            reports.TryGetValue((r.ActorId,last.SiteId),out var f) &&
            record.Survey>=last.Step!.Work!.Survey && record.Survey<=f.Revision,
            "Invalid saved cancellation.");
        if (last.Step!.Work!.CapacityClaim is {} wc)
            Require(record.CapacityRevision is long cr &&
                capacityReports.TryGetValue((wc.SiteId,wc.CapacityId),out var cap) &&
                cr>=wc.CapacityRevision && cr<=cap.Revision,
                "Invalid saved capacity cancellation revision.");
        else
            Require(record.CapacityRevision==null,"Unexpected saved capacity cancellation revision.");
    }
}
