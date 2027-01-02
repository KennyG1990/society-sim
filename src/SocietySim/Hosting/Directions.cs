namespace SocietySim.Hosting;

// The adapter attests the sender and evidence. A direction is never an offer of stock.
public sealed record DirectionReport(string ActorId,string GoalId,long GoalRevision,long Revision,long Tick,
    long Until,string SiteId,string TargetId,string Source,string Basis,bool Active=true,long? FacilityRevision=null);
public sealed record DirectionState(DirectionReport Report,string Proof,long? CheckedAt=null);

public sealed partial class EngineSession
{
    public bool ReportDirection(DirectionReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        return RecordApplied(Decisions.Direction(input), input.Tick, "behavior", "direction",
            actorId: input.ActorId, siteId: input.SiteId, subjectId: input.TargetId, referenceId: input.GoalId);
    }
}

internal sealed partial class Behavior
{
    private DirectionState SealDirection(DirectionReport report,long? at=null) =>
        new(report,Hash(new { world,report,at }),at);

    private void CheckDirection(Mind m,DirectionReport d)
    {
        ModuleCatalog.CheckId(d.Source,"source");
        var goal=m.Goals?.SingleOrDefault(g=>g.Rule.GoalId==d.GoalId)?.Rule;
        Require(goal is { Active:true } && goal.Revision==d.GoalRevision && goal.TargetId==d.TargetId &&
            d.TargetId!=null && d.ActorId==m.Profile.ActorId && sites.ContainsKey(d.SiteId) &&
            d.Revision>0 && d.Tick>=0 && d.Tick<=tick && d.Tick<d.Until && d.Until<=MaxTick &&
            d.Basis is "observed" or "reported" && d.FacilityRevision is not <=0,
            "Expected a sourced direction for an active, targeted commitment.");
    }

    private void ValidateDirections(Mind m)
    {
        if (m.Directions is not {} rows) return;
        Require(rows.Length is >0 and <=32 && rows.Select(r=>r.Report.GoalId).Distinct().Count()==rows.Length,
            "Invalid direction count.");
        foreach (var row in rows)
        {
            CheckDirection(m,row.Report);
            Require(row==SealDirection(row.Report,row.CheckedAt) &&
                (row.CheckedAt is not long at || at>=row.Report.Tick && at<=tick),"Invalid direction history.");
        }
    }

    private void WakeDecision(Mind old,Mind next)
    {
        if (old.Step==null && DecidesAt(old)>tick)
        {
            Require(queue.Remove(Key(old)),"Missing decision.");
            next=next with { Due=tick,Priority=Urgency(old.Profile,tick) };
            queue.Add(Key(next));
        }
        minds[old.Profile.ActorId]=next;
    }

    internal bool Direction(DirectionReport d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var m=minds[d.ActorId];
        CheckDirection(m,d);
        var rows=m.Directions??[];
        var prior=rows.SingleOrDefault(r=>r.Report.GoalId==d.GoalId);
        if (prior?.Report==d) return false;
        Require(NetworkTransit?.Invoke(d.ActorId) != true, "In-transit participant cannot receive local directions.");
        Require(m.RetiredAt==null && d.Tick==tick && d.Revision-1==(prior?.Report.Revision??0) &&
            (prior==null ? d.Active : d.Source==prior.Report.Source),"Wrong source, time or direction revision.");
        if (d.FacilityRevision is long revision)
            Require(reports.TryGetValue((d.ActorId,d.SiteId),out var f) && f.Source==d.Source &&
                f.Revision==revision && f.Tick==tick && f.Access &&
                f.Resources?.Contains(actions[m.Goals!.Single(g=>g.Rule.GoalId==d.GoalId).Rule.ActionId].ResourceId)==true,
                "Missing supporting facility report.");
        var updated=rows.Where(r=>r!=prior).Append(SealDirection(d))
            .OrderBy(r=>r.Report.GoalId,StringComparer.Ordinal).ToArray();
        WakeDecision(m,m with { Directions=updated });
        return true;
    }

    // Remember the check even after the observation falls out of the perception cache.
    private Mind CheckDirections(Mind m,Sighting here)
    {
        if (m.Directions==null) return m;
        DirectionState[]? changed=null;
        for (int i=0;i<m.Directions.Length;i++)
        {
            var row=m.Directions[i];
            var d=row.Report;
            if (row.CheckedAt!=null || !d.Active || tick>=d.Until ||
                here.SiteId!=d.SiteId && !here.Targets.Any(t=>t.TargetId==d.TargetId)) continue;
            (changed??=m.Directions.ToArray())[i]=SealDirection(d,tick);
        }
        return changed==null ? m : m with { Directions=changed };
    }

    private bool AccessDenied(DirectionReport d) =>
        RegionOperationBlocked?.Invoke(d.ActorId, d.SiteId) == true ||
        (reports.TryGetValue((d.ActorId,d.SiteId),out var f) && tick-f.Tick<World.Retention && !f.Access);

    // The commitment they would go to if they followed this lead. If they can't, the problem says why. If no way fits, it's the first one that is in time.
    private Appointment? ReadLead(Mind m,DirectionState row,ActorIdentity identity,Participant actor,
        Dictionary<string,Sighting> known,List<Route> routes,out string? problem,out long end,bool evenHere=false,
        Func<Appointment,bool>? fits=null)
    {
        problem=null;
        end=0;
        var d=row.Report;
        if (!d.Active || tick>=d.Until) return null;
        var g=m.Goals!.Single(x=>x.Rule.GoalId==d.GoalId);
        var c=g.Rule;
        var rule=AsPromised(m,actor,actions[c.ActionId]);
        long horizon=GoalHorizonEnd(c);
        if (!c.Active || tick>=horizon) return null;
        // A real visit replaces the guess. An earlier positive sighting still permits timely departure.
        bool isHere=d.SiteId==m.Place;
        if (row.CheckedAt!=null && (!known.TryGetValue(d.SiteId,out var seen) ||
            !seen.Targets.Any(t=>t.TargetId==d.TargetId && t.ResourceId==rule.ResourceId &&
                t.Available>=rule.Units &&
                (isHere || SensorSightingDisproven?.Invoke(d.ActorId,t.TargetId,d.SiteId,seen.Tick,tick)!=true)))) return null;
        long start=Window(c,tick);
        if (g.Fulfilled==start || tick+rule.Duration>Math.Min(start+c.End-c.Start,horizon))
        {
            if (c.Period==0) return null;
            start+=c.Period;
        }
        end=Math.Min(start+c.End-c.Start,horizon);
        if (start>=d.Until || start>=horizon || start>MaxTick) return null;
        var route=routes.FirstOrDefault(r=>r.Place==d.SiteId);
        bool unsafeSite=society?.Avoid(d.ActorId,d.SiteId,tick)==true || AccessDenied(d);
        if (route==null || unsafeSite || rule.RequiredTag!=null && !identity.Tags.Contains(rule.RequiredTag))
        {
            problem=unsafeSite?"leadUnavailable":"leadUnreachable";
            return null;
        }
        if (route.Distance==0 && !evenHere || row.CheckedAt!=null && tick>=start) return null;
        bool late=tick+route.Distance+rule.Duration>end || tick+route.Distance>=d.Until;
        bool refused=false;
        foreach (var way in Ways(route,m.Place,known,d.ActorId,late ? CanHurry(d.ActorId) : fits!=null))
        {
            long arrival=Math.Max(start,tick+way.Distance);
            long finish=arrival+rule.Duration;
            if (c.ProposalId!=null && (!agreements.TryGetValue(c.ProposalId,out var ag) || !IsAgreementLiveAtRange(ag,arrival,finish,identity)))
            {
                problem="leadUnavailable";
                continue;
            }
            if (finish>end || finish>MaxTick || arrival>=d.Until || rule.Effects.Any(e=>
                actor.Levels.FirstOrDefault(l=>l.NeedId==e.NeedId) is not {} l || Level(l,finish)+e.Delta<0))
            {
                problem="leadInfeasible";
                continue;
            }
            long value=Score(actor,rule,arrival,way.Distance,c.Family)+c.Importance*100L+
                c.Urgency*100L/(1+end-finish)-c.EstimatedCost;
            // How often it worked before counts here too, just as it will when they get there.
            value=Expected(m,new Option(way,new SeenTarget(d.TargetId,rule.ResourceId,rule.Units),rule),value);
            if (d.Basis=="reported" && row.CheckedAt==null) value=value*2/3;
            var lead=new Appointment(c,way,start,Math.Min(end-rule.Duration,d.Until-1),value,true);
            if (fits?.Invoke(lead)==false) { refused=true; continue; }
            problem=null;
            return lead;
        }
        if (refused) problem=null;
        return null;
    }

    private Route? Investigate(ref Mind m,ActorIdentity identity,Participant actor,
        Dictionary<string,Sighting> known,List<Route> routes,long best,ref long depart,Route? detour=null,
        bool hazardActive=false,long hereHazardScore=0,Func<List<Appointment>>? ahead=null,Func<ActionRule,long>? unmet=null,Plan? before=null,
        long detourStay=0,long detourWorth=0,Promises? promised=null)
    {
        Route? chosen=null;
        foreach (var row in m.Directions!)
        {
            var d=row.Report;
            // Don't leave for this one if another one comes first and they'd miss it.
            bool Keeps(Appointment a) => MayBegin(a,promised,known) && ahead?.Invoke().Any(b=>b.Rule.GoalId!=d.GoalId && ComesFirst(b,a,promised,known) &&
                !LeavesTimeFor(b,a.Route,known,a.Value,actions[a.Rule.ActionId].Duration))!=true;
            List<Appointment>? stormBlocked=null;
            if (ReadLead(m,row,identity,actor,known,routes,out string? problem,out long end,fits:hazardActive ? a=>
            {
                if (!Keeps(a)) return false;
                if (HazardAllows(a.Route,a.Value,hereHazardScore)) return true;
                if (tick+a.Route.Distance>=a.Start && a.Value>best) (stormBlocked ??= []).Add(a);
                return false;
            } : null) is not {} lead)
            {
                if (stormBlocked!=null)
                    foreach (var blk in stormBlocked)
                        if (!(unmet?.Invoke(actions[blk.Rule.ActionId])>=blk.Value) &&
                            !(before!=null && LeavesTimeFor(blk,before.First.Route,known,before.Own??before.Value,before.First.Rule.Duration)))
                            NoteStormBlock(blk.Route,blk.Value);
                if (problem!=null && best==0) m=m with { Choice=new(tick,problem,d.GoalId,end) };
                continue;
            }
            var (_,route,start,_,value,_)=lead;
            if (value<=best || unmet?.Invoke(AsPromised(m,actor,actions[lead.Rule.ActionId]))>=value) continue;
            if (tick+route.Distance<start)
            {
                // A short leg can still strand the worker on the wrong side of the map.
                if (detour is { Distance: >0 } &&
                    Between(detour.Place,lead,known,detourWorth).Any(back=>tick+detour.Distance+detourStay+back<=start))
                    continue;
                depart=Math.Min(depart,start-route.Distance);
                continue;
            }
            if (!Keeps(lead) || ahead!=null && CanWait(lead,ahead(),before,known)) continue;
            // It's time to leave by the way they like best. In danger another one can still leave them time for what they were about to do.
            if (hazardActive && before!=null && LeavesTimeFor(lead,before.First.Route,known,before.Own??before.Value,before.First.Rule.Duration)) continue;
            chosen=route;
            best=value;
            m=m with { Choice=new(tick,"investigate",d.GoalId,end,value) };
        }
        return chosen;
    }
}
