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
    private const int MaxEarlierStops=4_096;
    private readonly Dictionary<string,(long Order,StopRecord Row)> stops = new(StringComparer.Ordinal);
    // Every stop but each actor's latest, oldest first. They only answer repeats.
    private readonly SortedDictionary<long,string> earlierStops = [];
    private long stopOrder;

    private void AddStop(StopRecord row,JourneyStop? before)
    {
        stops.Add(row.Stop.EventId,(++stopOrder,row));
        if (before!=null) earlierStops.Add(stops[before.EventId].Order,before.EventId);
    }

    // A stop counts only in its own tick, so a repeat of a dropped one is refused.
    private void DropOldStops()
    {
        while (earlierStops.Count>MaxEarlierStops)
        {
            var (order,id)=earlierStops.First();
            if (stops[id].Row.Stop.Tick>=tick) return;
            earlierStops.Remove(order);
            stops.Remove(id);
        }
    }

    // The save must list them in the order they happened. The last one of an actor is its latest.
    private StopRecord[]? CaptureStops() =>
        stops.Count==0 ? null : stops.Values.OrderBy(s=>s.Order).Select(s=>s.Row).ToArray();

    private bool Segment(string from,string to,int revision)
    {
        if (revision == 0)
            return World.Sites.Any(s=>s.SiteId==from && s.Neighbors.Contains(to));
        var edge=changes.Take(revision - foldedThrough).LastOrDefault(c=>c.SiteId==from && c.Other==to &&
            c.Kind is "connect" or "disconnect");
        if (edge != null) return edge.Kind == "connect";
        if (foldedMap is { } fm)
            return fm.Sites.FirstOrDefault(s => s.SiteId == from)?.Neighbors.Contains(to) == true &&
                !fm.Disconnected.Contains(new(from, to));
        return World.Sites.Any(s=>s.SiteId==from && s.Neighbors.Contains(to));
    }

    private void ValidateStop(JourneyStop r, Mind m, PendingStep trip, long turns)
    {
        ModuleCatalog.CheckId(r.EventId,"eventId");
        ModuleCatalog.CheckId(r.Reason,"reason");
        // A stop from before the folded changes was checked when it happened. Its map is gone, so only its own facts are checked again.
        bool mapGone = r.MapRevision > 0 && r.MapRevision < foldedThrough;
        bool retiredAtStop = r.MapRevision > 0 && !mapGone &&
            (foldedMap?.RetiredSites.Contains(r.SiteId, StringComparer.Ordinal) == true ||
             changes.Take(Math.Max(0, r.MapRevision - foldedThrough)).Any(c => c.SiteId == r.SiteId && c.Kind == "retire"));
        Require(r.World==world && r.SessionId==null && r.ActorId==m.Profile.ActorId &&
            r.Revision>=0 && r.Revision<=(m.Owner?.Revision??0) && World.Execution!="sim" &&
            trip.ActionId==null && trip.Work==null && trip.Asset==null && trip.Token==r.Token &&
            trip.Destination==r.Destination && r.Origin!=r.SiteId && r.SiteId!=r.Destination &&
            (trip.MapRevision??0)>=0 && r.MapRevision>=(trip.MapRevision??0) && r.MapRevision<=CurrentMapRevision &&
            sites.ContainsKey(r.SiteId) && sites.ContainsKey(r.Origin) && sites.ContainsKey(r.Destination) &&
            !retiredAtStop &&
            (mapGone || Segment(r.Origin,r.SiteId,r.MapRevision) && Segment(r.SiteId,r.Destination,r.MapRevision)) &&
            turns>0 && turns<=m.Turns && TripToken(m with { Place=r.Origin,Turns=turns },trip)==r.Token,
            "Expected a confirmed intermediate site on the original journey.");
        // Repricing a passage during transit cannot change when this trip started.
        int tripRev = trip.MapRevision ?? 0;
        int cost;
        if (trip.TravelTicks is int tt) cost = tt;
        else if (tripRev == 0) cost = 1;
        else if (tripRev < foldedThrough) cost = (int)Math.Clamp(trip.DueTick, 1, 10000);
        else
        {
            cost = changes.Take(tripRev - foldedThrough)
                .LastOrDefault(c => c.Kind == "connect" && c.SiteId == r.Origin && c.Other == r.Destination)?.Cost
                ?? foldedMap?.TravelCosts.FirstOrDefault(tc => tc.From == r.Origin && tc.To == r.Destination)?.Ticks
                ?? 1;
        }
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
            Require(old.Row.Stop==r,"Conflicting stop receipt.");
            return false;
        }
        Require(HostExecutes(m) && r.Revision==(m.Owner?.Revision??0) && r.Tick==tick &&
            r.MapRevision==CurrentMapRevision && m.Step!=null && m.Place==r.Origin &&
            m.Step.Cargo==Cargo(r.ActorId) && !retiredSites.Contains(r.SiteId),
            "Expected current owner, clock, route and cargo.");
        var trip=m.Step!;
        string fromPlace = m.Place;
        ValidateStop(r,m,trip,m.Turns);
        var record=new StopRecord(r,trip,m.Turns,"");
        var next=Look(m with { Place=r.SiteId,Due=tick,Waiting=false,Step=null,LastReceipt=null,
            Shelter=m.Shelter?.Status=="sheltered"?null:m.Shelter,
            LastStop=r,Priority=Urgency(m.Profile,tick),LastResult=new(r.ActorId,tick,"stopped",r.SiteId,trip) });
        if (m.Waiting) waiting--;
        else Require(queue.Remove(Key(m)),"Missing journey.");
        AddStop(record with { Proof=Hash(record) },m.LastStop);
        DropOldStops();
        Schedule(next);
        MoveBorrowedAssets(r.ActorId, r.SiteId);
        if (fromPlace != r.SiteId)
            PlacementDelta?.Invoke(tick, r.ActorId, fromPlace, r.SiteId, "journeyStopped");
        return true;
    }

    private void RestoreStops(StopRecord[]? saved)
    {
        const string invalid="Invalid stop history.";
        var latest=new Dictionary<string,StopRecord>(StringComparer.Ordinal);
        var tokens=new HashSet<string>(StringComparer.Ordinal);
        JourneyStop? last=null;
        foreach (var row in saved??[])
        {
            ArgumentNullException.ThrowIfNull(row);
            var r=row.Stop;
            var m=minds[r.ActorId];
            // The order decides which stop is an actor's latest and which one is dropped first, so it must be the real one.
            Require(last==null || last.Tick<=r.Tick && last.MapRevision<=r.MapRevision,invalid);
            if (latest.TryGetValue(r.ActorId,out var before))
                Require(before.Turns<row.Turns && before.Stop.Revision<=r.Revision,invalid);
            last=r;
            ValidateStop(r,m,row.Trip,row.Turns);
            Require(row.Proof==Hash(row with { Proof="" }) && tokens.Add(r.Token) &&
                m.Step?.Token!=r.Token && !stops.ContainsKey(r.EventId),invalid);
            AddStop(row,before?.Stop);
            latest[r.ActorId]=row;
        }
        foreach (var m in minds.Values)
        {
            Require(m.LastStop==latest.GetValueOrDefault(m.Profile.ActorId)?.Stop,"Missing stop receipt.");
            if (m.LastResult is { Kind:"stopped" } e)
                Require(m.LastStop is {} r && e==new LifeEvent(r.ActorId,r.Tick,"stopped",r.SiteId,stops[r.EventId].Row.Trip)
                    && m.Place==r.SiteId,"Incorrect stopped position.");
        }
    }
}
