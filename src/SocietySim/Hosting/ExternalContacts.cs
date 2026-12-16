namespace SocietySim.Hosting;

public sealed record ContactReach(string World,string ActorId,string Listener,long IdentityRevision,
    long Revision,long Tick,long Until,string SiteId,string Outcome,bool Available,bool Permitted);
internal sealed record ExternalFence(string Kind,string Scope,string Other,long Revision,string Digest);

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
    private readonly Dictionary<(string Kind,string Scope,string Other),ExternalFence> floors=[];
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

    private bool ObserveFence(string kind,string scope,string other,long revision,string digest,bool live)
    {
        var key=(kind,scope,other);
        var prior=floors.GetValueOrDefault(key);
        var next=new ExternalFence(kind,scope,other,revision,digest);
        if (live && next==prior) return false;
        Require(revision>0 && revision-1==(prior?.Revision??0) && (prior!=null || floors.Count<65536),
            "Use the next observation revision. Reconnect requires fresh evidence.");
        floors[key]=next;
        return true;
    }

    private ExternalFence[]? CaptureFences()=>floors.Count==0 ? null : floors.Values
        .OrderBy(f=>f.Kind,StringComparer.Ordinal).ThenBy(f=>f.Scope,StringComparer.Ordinal)
        .ThenBy(f=>f.Other,StringComparer.Ordinal).ToArray();

    private void RestoreFences(ExternalFence[]? saved)
    {
        Require(saved==null || saved.Length<=65536,"Excess external scopes.");
        foreach (var f in saved??[])
            Require(f.Kind is "reach" or "offer" && ModuleCatalog.ValidId(f.Scope) && ModuleCatalog.ValidId(f.Other) &&
                f.Revision>0 && f.Digest.Length==64 && f.Digest.All(Uri.IsHexDigit) &&
                floors.TryAdd((f.Kind,f.Scope,f.Other),f),"Invalid external observation.");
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
