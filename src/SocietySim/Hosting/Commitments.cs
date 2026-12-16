namespace SocietySim.Hosting;

// A window authorizes a specific action. One completion can satisfy multiple relevant goals.
public sealed record Commitment(string ActorId, string GoalId, string Authority, long Revision, string ActionId,
    long Start, long End, int Importance, string? TargetId=null, int Period=0, int Urgency=0,
    int EstimatedCost=0, bool Interruptible=false, bool Active=true,string? ProposalId=null)
{
    public string? Family { get; init; }
    public long? Until { get; init; }
}
public sealed record GoalState(Commitment Rule,long? Fulfilled=null,long IssuedTurn=0);
public sealed record ChoiceReason(long Tick,string Reason,string? GoalId=null,long? WindowEnd=null,long? Value=null);

public sealed partial class EngineSession
{
    public bool SetCommitment(Commitment input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        if (ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(input.ActorId))
            throw new ArgumentException("The workday already owns this actor's schedule.");
        return RecordApplied(Decisions.SetGoal(input, ids: identities), CurrentMaxTick(), "behavior", "commitment",
            actorId: input.ActorId, subjectId: input.ActionId, referenceId: input.GoalId);
    }
}

internal sealed partial class Behavior
{
    internal void CheckLabor(string who)
    {
        Require(NetworkTransit?.Invoke(who) != true, "Participant is in transit.");
        if (!minds.TryGetValue(who,out var m) || m.Goals==null && !carrying.ContainsKey(who)) return;
        Require(m.Step==null && m.BusyAt!=tick && m.RetiredAt==null,"Conflicting timeline work.");
    }

    internal bool HasOpenWorkOrder(string who) => carrying.ContainsKey(who);

    internal void BookLabor(string who)
    {
        if (!minds.TryGetValue(who,out var m)) return;
        minds[who]=m with { BusyAt=tick };
    }

    internal bool HasSkillsConflict(string who, long atTick) =>
        actors.GetValueOrDefault(who)?.Last?.State == "pending" ||
        (minds.TryGetValue(who, out var m) && (m.Step != null || m.BusyAt == atTick || m.RetiredAt != null));

    internal bool HasSkillsRestoreConflict(string who, long atTick) =>
        (actors.TryGetValue(who, out var actor) && actor.Last?.State == "pending" && actor.Last.Tick <= atTick) ||
        (minds.TryGetValue(who, out var m) &&
            ((atTick == tick && (m.Step != null || m.BusyAt != atTick)) ||
             (m.Step?.Work is { } w && w.Started <= atTick) ||
             (m.RetiredAt != null && m.RetiredAt < atTick)));

    internal bool OnTimeline(string actor) => minds.ContainsKey(actor);

    private static long Window(Commitment c,long now) =>
        c.Period==0 || now<c.Start ? c.Start : c.Start+(now-c.Start)/c.Period*c.Period;

    private void CheckGoal(Commitment c,string actor)
    {
        ModuleCatalog.CheckId(c.GoalId,"goal");
        ModuleCatalog.CheckId(c.Authority,"authority");
        if (c.TargetId!=null) ModuleCatalog.CheckId(c.TargetId,"target");
        if (c.Family!=null) ModuleCatalog.CheckId(c.Family,"family");
        Require(c.ActorId==actor && c.Revision>0 && actions.ContainsKey(c.ActionId) &&
            actions[c.ActionId].Discretionary != true &&
            c.Start>=0 && c.End>c.Start && c.End<=MaxTick &&
            c.Period is >=0 and <=MaxCost && (c.Period==0 || c.End-c.Start<=c.Period) &&
            c.Importance is >=1 and <=100 && c.Urgency is >=0 and <=100 &&
            c.EstimatedCost is >=0 and <=MaxCost &&
            (c.Until == null || (c.ProposalId != null && c.Until >= c.End && c.Until <= MaxTick)),
            "Invalid commitment window, score or action.");
    }

    internal bool SetGoal(Commitment c,bool authorized=false,ActorIdentities? ids=null)
    {
        var m=minds[c.ActorId];
        CheckGoal(c,m.Profile.ActorId);
        Require(authorized==(c.ProposalId!=null) && authorized==(actions[c.ActionId].AgreementOnly==true) &&
            (authorized || c.Until == null),
            "An agreement requires authorization.");
        var goals=m.Goals??[];
        if (authorized) goals=goals.Where(g=>g.Rule.ProposalId==null || IsGoalLiveForCap(g.Rule,tick)).ToArray();
        var old=goals.FirstOrDefault(g=>g.Rule.GoalId==c.GoalId);
        if (old?.Rule==c) return false;
        Require(NetworkTransit?.Invoke(c.ActorId) != true, "In-transit participant cannot accept local commitments.");
        Require(old?.Rule.ProposalId==null && (!c.Active || !goals.Any(g=>g.Rule.ProposalId!=null &&
            IsGoalLiveForCap(g.Rule,tick) && CommitmentsOverlap(g.Rule,c,tick))),"Conflicting authorized commitment.");
        Require(m.RetiredAt==null && c.Revision-1==(old?.Rule.Revision??0) &&
            (old==null ? goals.Length<32 && c.Active :
            old.Rule.Authority==c.Authority && c.ActionId==old.Rule.ActionId && c.TargetId==old.Rule.TargetId &&
            c.Family==old.Rule.Family &&
            c.Start==old.Rule.Start && c.Period==old.Rule.Period && c.End==old.Rule.End),
            "Wrong owner, definition, revision or goal limit.");
        var next=goals.Where(g=>g!=old).Append(new GoalState(c,old?.Fulfilled,m.Turns))
            .OrderBy(g=>g.Rule.GoalId,StringComparer.Ordinal).ToArray();
        var kept=m.Directions?.Where(d=>next.Any(g=>g.Rule.GoalId==d.Report.GoalId &&
            g.Rule.Revision==d.Report.GoalRevision)).ToArray();
        var updated=m with { Goals=next, Choice=m.Step==null ? null : m.Choice,
            Directions=kept is { Length:>0 } ? kept : null };
        if (m.Step==null && m.Due>tick)
        {
            queue.Remove(Key(m));
            updated=updated with { Due=tick,Priority=Urgency(m.Profile,tick) };
            queue.Add(Key(updated));
        }
        minds[c.ActorId]=updated;
        if (discretionaryActors.Count > 0 && IsRunningDiscretionaryAction(updated) &&
            HasActiveCommitment(updated, tick, ids?.Resolve(new(ActorId: c.ActorId))))
            TryPreemptDiscretionaryStep(updated, "commitment");
        return true;
    }

    private void ValidateGoals(Mind m)
    {
        Require(m.BusyAt is not <0 && !(m.BusyAt>tick),"Invalid labor tick.");
        if (m.Goals==null) return;
        Require(m.Goals.Length is >0 and <=32 && m.Goals.Select(g=>g.Rule.GoalId).Distinct().Count()==m.Goals.Length,
            "Invalid saved agenda.");
        foreach (var g in m.Goals)
        {
            CheckGoal(g.Rule,m.Profile.ActorId);
            Require(g.IssuedTurn>=0 && g.IssuedTurn<=m.Turns,"Invalid commitment turn.");
            if (g.Fulfilled is long at)
                Require(at>=g.Rule.Start && at<=tick && Window(g.Rule,at)==at,"Invalid fulfilled window.");
        }
    }

    private static bool Matches(Commitment c,string action,string target) =>
        c.ActionId==action && (c.TargetId==null || c.TargetId==target);

    private bool Fits(GoalState g,long start,long finish,ActorIdentity? identity=null)
    {
        var c=g.Rule;
        if (!c.Active) return false;
        long horizon=GoalHorizonEnd(c);
        if (start>=horizon || finish>horizon) return false;
        if (c.ProposalId!=null && (!agreements.TryGetValue(c.ProposalId,out var a) ||
            !IsAgreementLiveAtRange(a,start,finish,identity)))
            return false;
        long window=Window(c,start);
        long winEnd=Math.Min(window+(c.End-c.Start),horizon);
        return start>=window && g.Fulfilled!=window && finish<=winEnd;
    }

    private Mind Credit(Mind m,Intent intent,long started,ActorIdentity? identity=null)
    {
        if (m.Goals==null) return m;
        return m with { Goals=m.Goals.Select(g=>g.IssuedTurn<m.Turns && Matches(g.Rule,intent.ActionId,intent.TargetId) && Fits(g,started,tick,identity)
            ? g with { Fulfilled=Window(g.Rule,started) } : g).ToArray() };
    }

    private Plan? Arbitrate(ref Mind m,Participant actor,IEnumerable<Option> options,Plan? ordinary,
        Dictionary<string,Sighting> known,bool hazardActive=false,long hereHazardScore=0,ActorIdentity? identity=null)
    {
        var goals=m.Goals!;
        List<Route>? fastest=null;
        Plan? best=ordinary;
        ChoiceReason report=new(tick,ordinary==null?"noFeasibleGoal":"need",Value:ordinary?.Value);
        foreach (var option in options)
        {
            var rule=option.Rule;
            foreach (var g in goals)
            {
                var c=g.Rule;
                if (!Matches(c,rule.ActionId,option.Target.TargetId)) continue;
                var route=option.Route;
                if (m.Directions?.Any(d=>d.Report.GoalId==c.GoalId && d.Report.Active &&
                    d.Report.SiteId==route.Place && AccessDenied(d.Report))==true) continue;
                long finish=tick+route.Distance+rule.Duration;
                if (!Fits(g,tick,finish,identity) && Journey(m.Profile.ActorId)!=null)
                {
                    fastest??=WeightedRoutes(m.Place,known,null);
                    route=fastest.First(r=>r.Place==option.Route.Place);
                    finish=tick+route.Distance+rule.Duration;
                }
                if (finish>MaxTick || !Fits(g,tick,finish,identity) || rule.Effects.Any(e=>e.Delta<0 &&
                    Level(actor.Levels.First(l=>l.NeedId==e.NeedId),finish)+e.Delta<0)) continue;
                long arrival=finish-rule.Duration;
                long end=Math.Min(Window(c,tick)+(c.End-c.Start),GoalHorizonEnd(c));
                long bonus=c.Importance*100L+c.Urgency*100L/(1+end-finish);
                long value=Expected(m,option,Score(actor,rule,arrival,route.Distance,c.Family)+bonus-c.EstimatedCost);
                if (hazardActive && !HazardAllows(route.Place,value,known,hereHazardScore)) continue;
                if (value<=(best?.Value??0)) continue;
                best=new(option with { Route=route },value);
                report=new(tick,"commitment",c.GoalId,end,value);
            }
        }
        m=m with { Choice=report };
        return best;
    }
}
