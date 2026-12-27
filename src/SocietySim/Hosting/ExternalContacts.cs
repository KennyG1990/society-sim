namespace SocietySim.Hosting;

public sealed record ContactReach(string World,string ActorId,string Listener,long IdentityRevision,
    long Revision,long Tick,long Until,string SiteId,string Outcome,bool Available,bool Permitted);
internal sealed record ExternalFence(string Kind,string Scope,string Other,long Revision,string Digest)
{
    /// <summary>When the permitted offer ends, for kind "offer". Records from older engines have none.</summary>
    public long? Expires { get; init; }
}

public sealed partial class EngineSession
{
    private bool Unscheduled(string id,long revision,bool withdraw) =>
        identities?.Resolve(new(ActorId:id))?.Revision==revision && (withdraw || !Departed(id) &&
        !NetworkInTransit(id) &&
        !ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(id) &&
        commerce?.Hired(id)!=true && parkedOwners?.Contains(id)!=true &&
        social?.Attending(id,Decisions.Now)!=true && institution?.Worked(id,Decisions.Now)!=true &&
        (commerce?.LastWork(id)??-1)<Decisions.Now &&
        image.Commerce?.Events.Any(e=>e.Input.Tick==Decisions.Now &&
            (Commerce.Worker(e.Input)==id || e.Input.Kind=="handover" && e.Input.Other==id))!=true);

    public void DisconnectAdapter()
    {
        behavior?.ClearExternalEvidence();
        DisposeForks();
    }

    public bool ReportReach(ContactReach observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        CheckForkMutation(observation.Tick);
        return RecordApplied(Decisions.ReportReach(observation), observation.Tick, "behavior", "reach",
            actorId: observation.ActorId, otherActorId: observation.Listener, siteId: observation.SiteId,
            subjectId: observation.Outcome);
    }
}

internal sealed partial class Behavior
{
    // Only revision floors survive reconnect. An old save cannot assert current presence.
    private const int MaxFloors=65_536;
    private readonly Dictionary<(string Kind,string Scope,string Other),ExternalFence> floors=[];
    // Ended records in the order they go, listed when the limit was reached. Those that end later come after all of them.
    private readonly Queue<(long End,string Kind,string Scope,string Other)> endedFloors=[];
    private readonly Dictionary<(string Actor,string Listener),ContactReach> reach=[];
    internal Func<string,long,bool,bool>? Unscheduled { get; set; }

    internal void ClearExternalEvidence()
    {
        reach.Clear();
        permits.Clear();
    }

    // Withdrawing evidence still requires the same identity. A new job cannot veto revocation.
    private bool External(string id,long revision,bool withdraw=false) =>
        revision>0 && (withdraw || !minds.ContainsKey(id) &&
            actors.GetValueOrDefault(id)?.Last?.State!="pending") &&
        Unscheduled?.Invoke(id,revision,withdraw)==true;

    private bool ObserveFence(string kind,string scope,string other,long revision,string digest,bool live,long? expires=null)
    {
        var key=(kind,scope,other);
        var prior=floors.GetValueOrDefault(key);
        var next=new ExternalFence(kind,scope,other,revision,digest)
            { Expires=expires is long end ? Math.Max(end,prior?.Expires??0) : null };
        if (live && next==prior) return false;
        // A host can't see that a permission was dropped, so an unknown one may start at any revision.
        Require(revision>0 && (prior==null && kind=="offer" || revision-1==(prior?.Revision??0)),
            "Use the next observation revision. Reconnect requires fresh evidence.");
        if (prior==null && floors.Count>=MaxFloors) DropEndedFloor();
        floors[key]=next;
        return true;
    }

    // An offer that has expired can't be permitted again, and a retired actor can't be reached again.
    private long? FloorEnd(ExternalFence f) =>
        f.Kind=="offer" ? f.Expires : minds.GetValueOrDefault(f.Scope)?.RetiredAt;

    private void DropEndedFloor()
    {
        for (int pass=0; pass<2; pass++)
        {
            while (endedFloors.TryDequeue(out var next))
            {
                var key=(next.Kind,next.Scope,next.Other);
                if (!floors.TryGetValue(key,out var f) || FloorEnd(f)!=next.End) continue;
                floors.Remove(key);
                if (next.Kind=="offer") permits.Remove((next.Scope,next.Other));
                else reach.Remove((next.Scope,next.Other));
                return;
            }
            if (pass==0)
                foreach (var row in floors.Values.Where(f=>FloorEnd(f)<tick).Select(f=>(End:FloorEnd(f)!.Value,f.Kind,f.Scope,f.Other))
                    .OrderBy(f=>f.End).ThenBy(f=>f.Kind,StringComparer.Ordinal).ThenBy(f=>f.Scope,StringComparer.Ordinal)
                    .ThenBy(f=>f.Other,StringComparer.Ordinal))
                    endedFloors.Enqueue(row);
        }
        throw new ArgumentException(ExternalObservationLimit.Reached());
    }

    private ExternalFence[]? CaptureFences()=>floors.Count==0 ? null : floors.Values
        .OrderBy(f=>f.Kind,StringComparer.Ordinal).ThenBy(f=>f.Scope,StringComparer.Ordinal)
        .ThenBy(f=>f.Other,StringComparer.Ordinal).ToArray();

    private void RestoreFences(ExternalFence[]? saved)
    {
        Require(saved==null || saved.Length<=MaxFloors,"Excess external scopes.");
        foreach (var f in saved??[])
        {
            Require(f.Kind is "reach" or "offer" && ModuleCatalog.ValidId(f.Scope) && ModuleCatalog.ValidId(f.Other) &&
                f.Revision>0 && f.Digest.Length==64 && f.Digest.All(Uri.IsHexDigit) &&
                floors.TryAdd((f.Kind,f.Scope,f.Other),f),"Invalid external observation.");
            var held=f.Kind=="offer" && agreements.GetValueOrDefault(f.Scope) is {} a && a.Terms.Other==f.Other &&
                a.Terms.IdentityRevision!=null ? a.Terms.Expires : 0;
            Require(f.Expires==null || f.Kind=="offer" && f.Expires>0 && f.Expires<=MaxTick && f.Expires>=held,
                "Invalid saved permission expiry.");
            // A record without an expiry counts as ended in the tick it is first opened, unless its offer is still held.
            if (f.Kind=="offer" && f.Expires==null)
                floors[(f.Kind,f.Scope,f.Other)]=f with { Expires=Math.Max(1,Math.Max(tick,held)) };
        }
    }

    internal bool ReportReach(ContactReach r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var m=minds[r.ActorId];
        Require(r.World==world && r.Tick==tick && r.Until>tick && r.Until<=Math.Min(MaxTick,tick+1000) &&
            m.RetiredAt==null && ((!r.Permitted || !r.Available) || NetworkTransit?.Invoke(r.ActorId)!=true) &&
            sites.ContainsKey(r.SiteId) && !retiredSites.Contains(r.SiteId) &&
            ModuleCatalog.ValidId(r.Outcome) && External(r.Listener,r.IdentityRevision,!r.Permitted || !r.Available) &&
            (m.Help?.Policy.Contacts.Any(c=>c.ActorId==r.Listener && c.IdentityRevision==r.IdentityRevision)==true ||
             m.HelpConcerns?.Any(h=>h.Policy.Contacts.Any(c=>c.ActorId==r.Listener && c.IdentityRevision==r.IdentityRevision))==true),
            "Expected current scoped contact evidence.");
        var key=(r.ActorId,r.Listener);
        if (!ObserveFence("reach",r.ActorId,r.Listener,r.Revision,Hash(r),reach.ContainsKey(key))) return false;
        reach[key]=r;
        return true;
    }

    private bool CanReach(Mind m,HelpContact c,long revision) =>
        reach.TryGetValue((m.Profile.ActorId,c.ActorId),out var r) && r.IdentityRevision==revision &&
        r.Permitted && r.Available && r.SiteId==m.Place && tick<r.Until && r.Outcome==c.Outcome &&
        External(c.ActorId,revision);
}
