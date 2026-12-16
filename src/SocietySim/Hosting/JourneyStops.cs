namespace SocietySim.Hosting;

// The adapter attests actual occupancy. A stop never settles work or grants arrival.
public sealed record JourneyStop(string World, string EventId, string ActorId, long Revision,
    string Token, string Origin, string Destination, string SiteId, long Tick, int MapRevision,
    string Reason, int? Elapsed = null, string? SessionId = null);
internal sealed record StopRecord(JourneyStop Stop, PendingStep Trip, long Turns, string Proof);

public sealed partial class EngineSession
{
    public bool StopJourney(JourneyStop receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        CheckForkMutation(receipt.Tick);
        return RecordApplied(Decisions.StopJourney(receipt, executionSession), receipt.Tick, "behavior",
            "stopJourney", eventId: receipt.EventId, actorId: receipt.ActorId, siteId: receipt.SiteId,
            referenceId: receipt.Reason);
    }
}

internal sealed partial class Behavior
{
    private readonly Dictionary<string,StopRecord> stops = new(StringComparer.Ordinal);

    private bool Segment(string from,string to,int revision)
    {
        var edge=changes.Take(revision).LastOrDefault(c=>c.SiteId==from && c.Other==to &&
            c.Kind is "connect" or "disconnect");
        return edge!=null ? edge.Kind=="connect" :
            World.Sites.Any(s=>s.SiteId==from && s.Neighbors.Contains(to));
    }

    private void ValidateStop(JourneyStop r, Mind m, PendingStep trip, long turns)
    {
        ModuleCatalog.CheckId(r.EventId,"eventId");
        ModuleCatalog.CheckId(r.Reason,"reason");
        Require(r.World==world && r.SessionId==null && r.ActorId==m.Profile.ActorId &&
            r.Revision>=0 && r.Revision<=(m.Owner?.Revision??0) && World.Execution!="sim" &&
            trip.ActionId==null && trip.Work==null && trip.Token==r.Token &&
            trip.Destination==r.Destination && r.Origin!=r.SiteId && r.SiteId!=r.Destination &&
            r.MapRevision>=(trip.MapRevision??0) && r.MapRevision<=changes.Count &&
            sites.ContainsKey(r.SiteId) && sites.ContainsKey(r.Origin) && sites.ContainsKey(r.Destination) &&
            !changes.Take(r.MapRevision).Any(c=>c.SiteId==r.SiteId && c.Kind=="retire") &&
            Segment(r.Origin,r.SiteId,r.MapRevision) && Segment(r.SiteId,r.Destination,r.MapRevision) &&
            turns>0 && turns<=m.Turns && TripToken(m with { Place=r.Origin,Turns=turns },trip)==r.Token,
            "Expected a confirmed intermediate site on the original journey.");
        // Repricing a passage during transit cannot change when this trip started.
        var cost=trip.TravelTicks ?? changes.Take(trip.MapRevision??0).LastOrDefault(c=>
            c.Kind=="connect" && c.SiteId==r.Origin && c.Other==r.Destination)?.Cost ?? 1;
        long start=trip.DueTick-cost;
        Require(start>=0 && r.Tick>=start && r.Tick<=tick &&
            (r.Elapsed==null || r.Elapsed is >0 and <=10000 && r.Elapsed<=r.Tick-start),
            "Inconsistent elapsed travel.");
    }

    internal bool StopJourney(JourneyStop input, string session)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (World.Execution=="mixed") CheckSession(session,input.SessionId);
        else Require(input.SessionId==null && World.Execution=="host","Expected host execution.");
        var r=input with { SessionId=null };
        var m=minds[r.ActorId];
        if (stops.TryGetValue(r.EventId,out var old))
        {
            Require(old.Stop==r,"Conflicting stop receipt.");
            return false;
        }
        Require(HostExecutes(m) && r.Revision==(m.Owner?.Revision??0) && r.Tick==tick &&
            r.MapRevision==changes.Count && m.Step!=null && m.Place==r.Origin &&
            m.Step.Cargo==Cargo(r.ActorId) && !retiredSites.Contains(r.SiteId),
            "Expected current owner, clock, route and cargo.");
        var trip=m.Step!;
        ValidateStop(r,m,trip,m.Turns);
        var record=new StopRecord(r,trip,m.Turns,"");
        var next=Look(m with { Place=r.SiteId,Due=tick,Waiting=false,Step=null,LastReceipt=null,
            LastStop=r,Priority=Urgency(m.Profile,tick),LastResult=new(r.ActorId,tick,"stopped",r.SiteId,trip) });
        if (m.Waiting) waiting--;
        else Require(queue.Remove(Key(m)),"Missing journey.");
        stops.Add(r.EventId,record with { Proof=Hash(record) });
        Schedule(next);
        return true;
    }

    private void RestoreStops(StopRecord[]? saved)
    {
        var latest=new Dictionary<string,JourneyStop>(StringComparer.Ordinal);
        var tokens=new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in saved??[])
        {
            var r=row.Stop;
            var m=minds[r.ActorId];
            ValidateStop(r,m,row.Trip,row.Turns);
            Require(row.Proof==Hash(row with { Proof="" }) && tokens.Add(r.Token) &&
                m.Step?.Token!=r.Token && stops.TryAdd(r.EventId,row),"Invalid stop history.");
            latest[r.ActorId]=r;
        }
        foreach (var m in minds.Values)
        {
            Require(m.LastStop==latest.GetValueOrDefault(m.Profile.ActorId),"Missing stop receipt.");
            if (m.LastResult is { Kind:"stopped" } e)
                Require(m.LastStop is {} r && e==new LifeEvent(r.ActorId,r.Tick,"stopped",r.SiteId,stops[r.EventId].Trip)
                    && m.Place==r.SiteId,"Incorrect stopped position.");
        }
    }
}
