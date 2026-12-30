namespace SocietySim.Hosting;

// A window authorizes a specific action. One completion can satisfy multiple relevant goals.
public sealed record Commitment(string ActorId, string GoalId, string Authority, long Revision, string ActionId,
    long Start, long End, int Importance, string? TargetId=null, int Period=0, int Urgency=0,
    int EstimatedCost=0, bool Interruptible=false, bool Active=true,string? ProposalId=null)
{
    public string? Family { get; init; }
    public long? Until { get; init; }
    public bool? ReleaseOnFulfillment { get; init; }
    /// <summary>The project of a group that this is work for (<see cref="GroupPlan"/>). The group gives it to its members and takes it back. Nobody else can set or change it.</summary>
    public string? ProjectId { get; init; }
}
public sealed record GoalState(Commitment Rule,long? Fulfilled=null,long IssuedTurn=0)
{
    public long? FulfilledAt { get; init; }
    /// <summary>When a commitment was revoked. Missing for one revoked by an older engine.</summary>
    public long? RevokedAt { get; init; }
    /// <summary>When the actor began to look for a place to do this. A new window allows a new search.</summary>
    public long? SearchedAt { get; init; }
}
public sealed record ChoiceReason(long Tick,string Reason,string? GoalId=null,long? WindowEnd=null,long? Value=null);

public sealed record CommitmentConflictQuery(
    string ActorId,
    long Start,
    long End,
    int Period = 0,
    long? Until = null,
    string? IgnoreGoalId = null,
    string? IgnoreProposalId = null);

public sealed record CommitmentReservationView(
    string GoalId,
    string ProposalId,
    string Authority,
    string ActionId,
    string WindowPolicy,
    long Start,
    long End,
    int Period,
    long? Until,
    bool Fulfilled,
    long? FulfilledAt,
    bool ReservationActive,
    long ReservedUntil,
    long? FreedAt,
    string Status);

public sealed record CommitmentConflictView(
    string ActorId,
    long Tick,
    long Start,
    long End,
    bool Conflicts,
    CommitmentReservationView[] BlockingReservations,
    CommitmentReservationView[] RelevantReservations,
    long? ReservedUntil,
    long? FreedAt)
{
    public bool Equals(CommitmentConflictView? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Tick == other.Tick &&
        Start == other.Start &&
        End == other.End &&
        Conflicts == other.Conflicts &&
        ReservedUntil == other.ReservedUntil &&
        FreedAt == other.FreedAt &&
        BlockingReservations.SequenceEqual(other.BlockingReservations) &&
        RelevantReservations.SequenceEqual(other.RelevantReservations);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActorId, StringComparer.Ordinal);
        hash.Add(Tick);
        hash.Add(Start);
        hash.Add(End);
        hash.Add(Conflicts);
        hash.Add(ReservedUntil);
        hash.Add(FreedAt);
        foreach (var b in BlockingReservations) hash.Add(b);
        foreach (var r in RelevantReservations) hash.Add(r);
        return hash.ToHashCode();
    }
}

public sealed partial class EngineSession
{
    public bool SetCommitment(Commitment input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        if (ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(input.ActorId))
            throw new ArgumentException("The workday already owns this actor's schedule.");
        if (input.ProjectId != null) throw new ArgumentException("Only a group gives its members work on a project.");
        return RecordApplied(Decisions.SetGoal(input, ids: identities), CurrentMaxTick(), "behavior", "commitment",
            actorId: input.ActorId, subjectId: input.ActionId, referenceId: input.GoalId);
    }

    public CommitmentConflictView CheckCommitmentConflict(CommitmentConflictQuery query) =>
        Decisions.CheckCommitmentConflict(query);
}

internal sealed partial class Behavior
{
    internal void CheckLabor(string who)
    {
        Require(NetworkTransit?.Invoke(who) != true, "Participant is in transit.");
        Require(!HasSustainedOccupancy(who), "Participant is in sustained occupancy.");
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
        HasSustainedOccupancy(who) ||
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
        if (c.ProjectId!=null) ModuleCatalog.CheckId(c.ProjectId,"project");
        Require(c.ActorId==actor && c.Revision>0 && actions.ContainsKey(c.ActionId) &&
            actions[c.ActionId].Discretionary != true &&
            c.Start>=0 && c.End>c.Start && c.End<=MaxTick &&
            c.Period is >=0 and <=MaxCost && (c.Period==0 || c.End-c.Start<=c.Period) &&
            c.Importance is >=1 and <=100 && c.Urgency is >=0 and <=100 &&
            c.EstimatedCost is >=0 and <=MaxCost &&
            (c.Until == null || (c.ProposalId != null && c.Until >= c.End && c.Until <= MaxTick)) &&
            (c.ReleaseOnFulfillment == null || (c.ReleaseOnFulfillment == true && c.ProposalId != null && c.Period == 0)),
            "Invalid commitment window, score or action.");
    }

    // The last tick in which a commitment could still matter. A recurring one goes on until it is revoked.
    // An older engine didn't save when it was revoked, so that one counts as the oldest. What a group takes back makes room at once, because it may already have something else for them.
    private static long? CommitmentOver(GoalState g) => g.Rule.ProposalId!=null ? null :
        !g.Rule.Active ? (g.RevokedAt??-1)-(g.Rule.ProjectId!=null ? 1 : 0) : g.Rule.Period==0 ? g.Rule.End : null;

    // Once its window is over, a commitment can no longer be fulfilled. But if the step that began in it fails,
    // that still counts for its family. Help about a missed duty needs it as well, but can't ask about a revoked one.
    private bool CommitmentInUse(Mind m,GoalState g) =>
        m.Step is {} step && (m.Choice is { Reason:"commitment" or "investigate" } choice && choice.GoalId==g.Rule.GoalId ||
            g.Rule.Family!=null && g.IssuedTurn<m.Turns && step.ActionId is string act && Matches(g.Rule,act,step.TargetId??"") &&
            actors[m.Profile.ActorId].Last is {} last && BeganInWindow(g,last.Tick)) ||
        g.Rule.Active && HelpHolds(m,g.Rule.GoalId);

    // Help keeps naming a commitment that was dropped. It would start again for any other one with the same ID.
    private bool HelpNames(Mind m,string goalId) =>
        m.Help is { Policy:{ Active:true } p } && p.GoalId==goalId && tick<p.Until ||
        m.HelpConcerns?.Any(c=>c.Policy.Active && c.Policy.GoalId==goalId && tick<c.Policy.Until)==true;

    private bool CommitmentCanGo(Mind m,GoalState g) => CommitmentOver(g)<tick && !CommitmentInUse(m,g);

    // Somebody still finishes a share that was taken back. It doesn't take up a place any more, or the next project couldn't have them.
    private static bool OnlyFinished(GoalState g) => g.Rule.ProjectId!=null && !g.Rule.Active;

    private int CommitmentsInUse(Mind m) => m.Goals?.Count(g=>IsGoalLiveForCap(g.Rule,tick) && !OnlyFinished(g) && !CommitmentCanGo(m,g)) ?? 0;

    // A full agenda gives up the commitments that ended longest ago. Returns null if too few can go.
    private GoalState[]? MakeRoom(Mind m,GoalState[] goals,int needed)
    {
        while (goals.Length+needed>CommitmentLimit.Allowed)
        {
            var oldest=goals.Where(g=>CommitmentCanGo(m,g))
                .OrderBy(CommitmentOver).ThenBy(g=>g.Rule.GoalId,StringComparer.Ordinal).FirstOrDefault();
            if (oldest==null) return goals.Count(g=>!OnlyFinished(g))+needed<=CommitmentLimit.Allowed ? goals : null;
            goals=goals.Where(g=>g!=oldest).ToArray();
        }
        return goals;
    }

    internal bool SetGoal(Commitment c,bool authorized=false,ActorIdentities? ids=null)
    {
        var m=minds[c.ActorId];
        CheckGoal(c,m.Profile.ActorId);
        Require(authorized==(c.ProposalId!=null) && authorized==(actions[c.ActionId].AgreementOnly==true) &&
            (authorized || (c.Until == null && c.ReleaseOnFulfillment == null)),
            "An agreement requires authorization.");
        var goals=m.Goals??[];
        if (authorized) goals=goals.Where(g=>g.Rule.ProposalId==null || IsGoalLiveForCap(g.Rule,tick)).ToArray();
        else goals=goals.Where(g=>g.FulfilledAt==null).ToArray();
        var old=goals.FirstOrDefault(g=>g.Rule.GoalId==c.GoalId);
        if (old?.Rule==c) return false;
        Require(old==null || old.Rule.ProjectId==c.ProjectId,"That's work for a group. Report the project or give the group another plan instead.");
        if (!authorized && old==null && goals.Length>=CommitmentLimit.Allowed)
            goals=goals.Where(g=>g.Rule.ProposalId==null || IsGoalLiveForCap(g.Rule,tick)).ToArray();
        // A group can do without somebody who is on the way. It gives work only to those who are there.
        Require(c.ProjectId!=null || NetworkTransit?.Invoke(c.ActorId) != true, "In-transit participant cannot accept local commitments.");
        bool ReservedAgreementGoalId(string actorId, string goalId) =>
            agreements.Values.Any(a => a.Terms.ActorId == actorId &&
                (GoalKey(a.Terms) == goalId ||
                 a.Terms.Terms.Any(t => IsLinkedTerm(t) && t.Duties?.Any(d => LinkedGoalKey(a.Terms, d.DutyId) == goalId) == true)));
        Require(old?.Rule.ProposalId==null && (authorized || !ReservedAgreementGoalId(c.ActorId, c.GoalId)) &&
            (!c.Active || !goals.Any(g=>g.Rule.ProposalId!=null &&
            IsGoalLiveForCap(g.Rule,tick) && CommitmentsOverlap(g.Rule,c,tick))),"Conflicting authorized commitment.");
        Require(old!=null || c.Revision==1,"Unknown commitment. A new one starts at revision 1.");
        // A late repeat must not bring back a commitment that was dropped after its window.
        Require(old!=null || authorized || c.Period!=0 || c.End>tick,"The window of this commitment is already over.");
        Require(old!=null || authorized || !HelpNames(m,c.GoalId),"Help for an earlier commitment with this ID is still on. Switch that help off first.");
        Require(m.RetiredAt==null && c.Revision-1==(old?.Rule.Revision??0) &&
            (old==null ? c.Active :
            old.Rule.Authority==c.Authority && c.ActionId==old.Rule.ActionId && c.TargetId==old.Rule.TargetId &&
            c.Family==old.Rule.Family &&
            c.Start==old.Rule.Start && c.Period==old.Rule.Period && c.End==old.Rule.End),
            "Wrong owner, definition or revision.");
        // A share that comes back while they're still finishing it takes up a place again, like a new one.
        if (old==null || OnlyFinished(old)) goals=MakeRoom(m,goals,1) ?? throw new ArgumentException(CommitmentLimit.Reached(c.ActorId));
        var next=goals.Where(g=>g!=old).Append(new GoalState(c,old?.Fulfilled,c.ProjectId!=null && old!=null ? old.IssuedTurn : m.Turns)
            {
                FulfilledAt=old?.FulfilledAt,
                RevokedAt=c.Active ? null : old is { Rule.Active:false } ? old.RevokedAt : tick
            })
            .OrderBy(g=>g.Rule.GoalId,StringComparer.Ordinal).ToArray();
        var kept=m.Directions?.Where(d=>next.Any(g=>g.Rule.GoalId==d.Report.GoalId &&
            g.Rule.Revision==d.Report.GoalRevision)).ToArray();
        var updated=m with { Goals=next, Choice=m.Step==null ? null : m.Choice,
            Directions=kept is { Length:>0 } ? kept : null };
        if (m.Step==null && DecidesAt(m)>tick)
        {
            queue.Remove(Key(m));
            updated=updated with { Due=tick,Priority=Urgency(m.Profile,tick) };
            queue.Add(Key(updated));
        }
        minds[c.ActorId]=updated;
        WakeSustainedActor(c.ActorId);
        if (discretionaryActors.Count > 0 && IsRunningDiscretionaryAction(updated) &&
            HasActiveCommitment(updated, tick, ids?.Resolve(new(ActorId: c.ActorId))))
            TryPreemptDiscretionaryStep(updated, "commitment");
        return true;
    }

    private void ValidateGoals(Mind m)
    {
        Require(m.BusyAt is not <0 && !(m.BusyAt>tick),"Invalid labor tick.");
        if (m.Goals==null) return;
        Require(m.Goals.Length is >0 and <=64 && m.Goals.Count(g=>!OnlyFinished(g))<=32 && m.Goals.Select(g=>g.Rule.GoalId).Distinct().Count()==m.Goals.Length,
            "Invalid saved agenda.");
        foreach (var g in m.Goals)
        {
            CheckGoal(g.Rule,m.Profile.ActorId);
            Require(g.IssuedTurn>=0 && g.IssuedTurn<=m.Turns,"Invalid commitment turn.");
            Require(g.RevokedAt==null || !g.Rule.Active && g.RevokedAt>=0 && g.RevokedAt<=tick,
                "Invalid commitment revocation.");
            if (g.SearchedAt is long search)
                Require(g.Rule.Active && (g.Rule.Until==null || search<g.Rule.Until) && search>=g.Rule.Start && search<=tick && search<Window(g.Rule,search)+(g.Rule.End-g.Rule.Start) &&
                    (g.Fulfilled==null || g.Fulfilled<Window(g.Rule,search)),"Invalid commitment search.");
            if (g.Fulfilled is long at)
                Require(at>=g.Rule.Start && at<=tick && Window(g.Rule,at)==at,"Invalid fulfilled window.");
            if (g.FulfilledAt is long fat)
                Require(g.Rule.ReleaseOnFulfillment == true && g.Fulfilled == g.Rule.Start &&
                    fat >= g.Rule.Start && fat <= tick && fat <= (g.Rule.Until ?? g.Rule.End),
                    "Invalid goal release timestamp.");
            else if (g.Rule.ReleaseOnFulfillment == true)
                Require(g.Fulfilled == null, "Missing release timestamp on fulfilled goal.");
        }
    }

    private static bool Matches(Commitment c,string action,string target) =>
        c.ActionId==action && (c.TargetId==null || c.TargetId==target);

    // The window that's open or comes next, in which they haven't kept the commitment yet. None if it's over.
    private long? StillToCome(GoalState g)
    {
        var c=g.Rule;
        if (!c.Active || c.Period==0 && (g.Fulfilled!=null || tick>=c.End)) return null;
        long window=Window(c,tick);
        return c.Period>0 && (g.Fulfilled==window || tick>=window+(c.End-c.Start)) ? window+c.Period : window;
    }

    // What somebody has promised to do later, they don't do for a need before. Once it's over it no longer matters,
    // a recurring commitment with enough stock and strength for both now and the next share stays free until its next
    // window is too close, and a need at 0 only waits when the promise comes soon or something else helps as soon (#579, #679).
    private bool KeptForPromise(Mind m,Participant actor,ActionRule rule,SeenTarget target,int distance,ActorIdentity identity,Dictionary<string,Sighting> known,List<Route> routes,long? hereHazardScore=null) =>
        Promised(m,rule,target.TargetId) &&
        (MeantForSoon(m,actor,rule,target.TargetId,distance,identity) ||
         MissesItHere(m,actor,rule,target.TargetId,distance,identity,known,routes,hereHazardScore) ||
         KeptByPromise(m,actor,rule,target,distance,identity) && (!HelpsAtZero(actor,rule.Effects) || OthersHelpAsSoon(m,actor,rule,distance,identity,known,routes,hereHazardScore)));

    // Somewhere else they'd still be in time for the window that's open or comes next. If they do it here now, they come too late for that.
    private bool MissesItHere(Mind m,Participant actor,ActionRule rule,string target,int distance,ActorIdentity identity,Dictionary<string,Sighting> known,List<Route> routes,long? hereHazardScore)
    {
        if (distance==0) return false; // Nothing is closer than here.
        long there=tick+distance, done=there+rule.Duration;
        var own=m.Goals!.Where(g=>g.Rule.ProjectId==null && Matches(g.Rule,rule.ActionId,target)).ToArray();
        return !own.Any(g=>Fits(g,there,done,identity)) && own.Any(g=>StillToCome(g) is {} opens && opens<done && !Fits(g,done,done+rule.Duration,identity) &&
            InTimeSomewhere(m,actor,identity,known,routes,hereHazardScore).Contains(g.Rule.GoalId));
    }

    // What they've promised and can still keep in the window that's open or comes next, wherever that is. A later window doesn't count, and neither does one for which they won't have the strength any more.
    private HashSet<string> InTimeSomewhere(Mind m,Participant actor,ActorIdentity identity,Dictionary<string,Sighting> known,List<Route> routes,long? hereHazardScore)
    {
        var seen=Survey(m,identity,known,routes);
        bool danger=hazards.Count>0 && AnyActiveHazards();
        long here=hereHazardScore ?? CurrentHereHazardScore(m,known,danger);
        if (seen.InTime is {} before && before.Here==here) return before.Goals;
        using var probe=new PureHazardProbe(this);
        var goals=new HashSet<string>(StringComparer.Ordinal);
        bool vary=danger || Journey(identity.ActorId)!=null;
        foreach (var o in seen.All)
        {
            if (NeverWorked(m,o.Rule,o.Target)) continue;
            foreach (var g in m.Goals!)
                if (!goals.Contains(g.Rule.GoalId) && Matches(g.Rule,o.Rule.ActionId,o.Target.TargetId) && StillToCome(g) is {} opens &&
                    Ways(o.Route,m.Place,known,identity.ActorId,vary).Any(way=>Math.Max(opens,tick+way.Distance) is var start && start+o.Rule.Duration<=opens+(g.Rule.End-g.Rule.Start) &&
                        Fits(g,start,start+o.Rule.Duration,identity) && HasStrengthFor(actor,AsPromised(m,actor,o.Rule),start+o.Rule.Duration) && (!danger || HazardAllows(way,WorthThen(m,actor,g,o,way),here))))
                    goals.Add(g.Rule.GoalId);
        }
        seen.InTime=(here,goals);
        return goals;
    }

    // Work for a group isn't kept, because there's always a next share. Otherwise whoever gathers for the others would go hungry.
    private bool Promised(Mind m,ActionRule rule,string target) => m.Goals?.Any(g=>g.Rule.ProjectId==null && Matches(g.Rule,rule.ActionId,target) && StillToCome(g)!=null)==true;

    // A single commitment keeps its action at that target; a recurring one only keeps it if doing it now would leave
    // too little stock or strength for the next scheduled share(s) (#679).
    private bool KeptByPromise(Mind m,Participant actor,ActionRule rule,SeenTarget target,int distance,ActorIdentity identity)
    {
        if (m.Goals==null) return false;
        var full=AsPromised(m,actor,actions[rule.ActionId]);
        long there=tick+distance, done=there+rule.Duration;
        Span<long> nexts=stackalloc long[m.Goals.Length];
        int recurring=0;
        foreach (var g in m.Goals)
        {
            if (g.Rule.ProjectId!=null || !Matches(g.Rule,rule.ActionId,target.TargetId) || StillToCome(g) is not {} opens) continue;
            if (g.Rule.Period==0) return true;
            long nextOpens=opens<=tick || Fits(g,there,done,identity) ||
                g.Rule.TargetId!=null && !Fits(g,Math.Max(opens,there),Math.Max(opens,there)+full.Duration,identity)
                ? opens+g.Rule.Period : opens;
            if (!Fits(g,nextOpens,nextOpens+full.Duration,identity)) continue;
            nexts[recurring++]=nextOpens;
        }
        return recurring>0 && (target.Available<rule.Units+(long)recurring*full.Units ||
            CostsStrengthForNext(actor,rule,full,done,nexts[..recurring]));
    }

    private bool CostsStrengthForNext(Participant actor,ActionRule nowRule,ActionRule fullRule,long done,Span<long> nextOpens)
    {
        bool hasCost=false;
        foreach (var e in fullRule.Effects)
            if (e.Delta<0) { hasCost=true; break; }
        if (!hasCost) return false;
        int valid=0;
        for (int i=0;i<nextOpens.Length;i++)
            if (HasStrengthFor(actor,fullRule,nextOpens[i]+fullRule.Duration))
                nextOpens[valid++]=nextOpens[i];
        if (valid==0) return false;
        var upcoming=nextOpens[..valid];
        if (valid>1) upcoming.Sort();
        static long AfterStep(long level,long from,long to,int decay,int delta)
        {
            if (decay>0 && to>from)
            {
                Int128 drop=(Int128)(to-from)*decay;
                level=drop>=level ? 0 : level-(long)drop;
            }
            return level+delta;
        }
        foreach (var e in fullRule.Effects)
        {
            if (e.Delta>=0 || actor.Levels.FirstOrDefault(l=>l.NeedId==e.NeedId) is not {} level) continue;
            int nowDelta=nowRule.Effects.FirstOrDefault(x=>x.NeedId==e.NeedId)?.Delta ?? 0;
            if (nowDelta>=0) continue;
            long withNow=Level(level,done)+nowDelta;
            if (withNow<0) continue;
            int decay=needs[e.NeedId].Decay;
            long withoutNow=Level(level,tick), prev0=tick, prev1=done;
            foreach (long next in upcoming)
            {
                long f=next+fullRule.Duration;
                withoutNow=AfterStep(withoutNow,prev0,f,decay,e.Delta); prev0=f;
                if (withoutNow<0) break;
                withNow=AfterStep(withNow,prev1,f,decay,e.Delta); prev1=Math.Max(prev1,f);
                if (withNow<0) return true;
            }
        }
        return false;
    }

    // With nothing left, they compare when each thing they could do would help (#603). If something that they've promised for soon helps before they'd be done with this one, they wait for it.
    private bool PromiseHelpsSooner(Mind m,Participant actor,ActionRule rule,int distance,ActorIdentity identity,Dictionary<string,Sighting> known,List<Route> routes,long? hereHazardScore=null) =>
        m.Goals!=null && HelpsAtZero(actor,rule.Effects) && WhenItHelps(m,actor,identity,known,routes,hereHazardScore) is var helps &&
        rule.Effects.All(e=>!HelpsAtZero(actor,[e]) || helps[e.NeedId].Soon<tick+distance+rule.Duration);

    // And as long as something else helps sooner than this, what they've promised stays kept. Otherwise they'd set off for the bread, have nothing left when they get there, and turn around for the stew.
    // If that's promised as well, it also has to give them as much for the time it takes. Otherwise they'd live on the small meal right here and never go to the big one next door.
    private bool OthersHelpAsSoon(Mind m,Participant actor,ActionRule rule,int distance,ActorIdentity identity,Dictionary<string,Sighting> known,List<Route> routes,long? hereHazardScore=null)
    {
        var helps=WhenItHelps(m,actor,identity,known,routes,hereHazardScore);
        long takes=(long)distance+rule.Duration;
        return rule.Effects.All(e=>!HelpsAtZero(actor,[e]) || helps[e.NeedId] is var help && (help.Free<tick+takes ||
            help.Promised.Any(p=>p.Takes<takes && (Int128)p.Gives*takes>=(Int128)e.Delta*p.Takes)));
    }

    /// <summary>What helps with a need at 0.</summary>
    private sealed class Help
    {
        /// <summary>When the first thing helps that they've promised for soon or for now. For soon, it also says which promise that is.</summary>
        internal long Soon=long.MaxValue;
        internal string? Goal;
        /// <summary>What that would be worth to them if they hadn't promised it.</summary>
        internal long Itself;
        /// <summary>When the first thing helps that they haven't promised.</summary>
        internal long Free=long.MaxValue;
        /// <summary>What they've promised for another time, how long that takes and how much it gives.</summary>
        internal readonly List<(long Takes,int Gives)> Promised=[];
        /// <summary>What the best other thing would be worth to them.</summary>
        internal long Else;
        /// <summary>Whether what they've promised comes before everything else that helps.</summary>
        internal bool ComesFirst(long now) => Soon<=Free && Promised.All(p=>Soon<=now+p.Takes);
    }

    private long CurrentHereHazardScore(Mind m,Dictionary<string,Sighting> known,bool danger) =>
        danger ? DangerScore(m,PerceivedHazardSeverity(m.Place,known,out _)) : 0;

    /// <summary>Saves and restores storm probe scratch fields when evaluating candidate routes outside active search selection.</summary>
    private ref struct PureHazardProbe
    {
        private readonly Behavior owner;
        private readonly (long Worth,string? Place) waitsFor;
        private readonly long? lookAgain;
        private readonly Dictionary<(string Place,int Distance),HashSet<(int Distance,string Place)>>? risky;

        internal PureHazardProbe(Behavior owner)
        {
            this.owner=owner;
            waitsFor=owner.waitsFor;
            lookAgain=owner.lookAgain;
            if (owner.outside?.Storm!=null)
            {
                risky=new(owner.risky.Count);
                foreach (var kv in owner.risky)
                    risky.Add(kv.Key,[.. kv.Value]);
            }
            else
                risky=null;
        }

        public void Dispose()
        {
            owner.waitsFor=waitsFor;
            owner.lookAgain=lookAgain;
            if (risky!=null)
            {
                owner.risky.Clear();
                foreach (var kv in risky)
                    owner.risky[kv.Key]=kv.Value;
            }
        }
    }

    private Dictionary<string,Help> WhenItHelps(Mind m,Participant actor,ActorIdentity identity,Dictionary<string,Sighting> known,List<Route> routes,long? hereHazardScore=null)
    {
        var seen=Survey(m,identity,known,routes);
        bool danger=hazards.Count>0 && AnyActiveHazards();
        long here=hereHazardScore ?? CurrentHereHazardScore(m,known,danger);
        if (seen.Helps is {} before && before.Here==here) return before.Helps;
        using var probe=new PureHazardProbe(this);
        var helps=actor.Levels.Where(l=>Level(l,tick)==0).ToDictionary(l=>l.NeedId,_=>new Help(),StringComparer.Ordinal);
        bool vary=danger || Journey(identity.ActorId)!=null;
        foreach (var o in seen.All)
        {
            if (!HelpsAtZero(actor,o.Rule.Effects) || NeverWorked(m,o.Rule,o.Target)) continue;
            var own=m.Goals!.Where(g=>Matches(g.Rule,o.Rule.ActionId,o.Target.TargetId) && StillToCome(g)!=null).ToArray();
            (long Done,string? Goal,long Itself) soon=(long.MaxValue,null,0);
            long bestElseWorth=0, bestElseDone=long.MaxValue;
            bool firstAllowedSeen=false;
            HashSet<(string GoalId,long Window)>? matchedWindows=null;
            bool hurry=own.Length>0 && vary;
            foreach (var way in Ways(o.Route,m.Place,known,identity.ActorId,danger || hurry))
            {
                long there=tick+way.Distance, done=there+o.Rule.Duration;
                if (done>MaxTick) continue;
                long worth=Expected(m,o,Score(actor,o.Rule,there,way.Distance,o.FamilyOverride));
                if (worth<=0) continue;
                bool waySoon=false;
                bool anyOpen=false;
                foreach (var g in own)
                {
                    if (!Fits(g,there,done,identity)) continue;
                    anyOpen=true;
                    long win=Window(g.Rule,there);
                    if (matchedWindows?.Contains((g.Rule.GoalId,win))==true) { waySoon=true; continue; }
                    if (!danger && !ReferenceEquals(way,o.Route) && Fits(g,tick,tick+o.Route.Distance+o.Rule.Duration,identity)) continue;
                    if (!danger || HazardAllows(way,WorthThen(m,actor,g,o,way),here))
                    {
                        (matchedWindows??=[]).Add((g.Rule.GoalId,win));
                        waySoon=true;
                        if (done<soon.Done || done==soon.Done && (soon.Goal!=null || worth>soon.Itself)) soon=(done,null,worth);
                    }
                }
                // If they'd only get there after it has opened, and it's too late then, there's nothing to wait for.
                if (!anyOpen) foreach (var g in SoonFor(m,actor,o.Rule,o.Target.TargetId,way.Distance,identity))
                {
                    if (StillToCome(g) is not {} opens || opens<there) continue;
                    if (matchedWindows?.Contains((g.Rule.GoalId,opens))==true) { waySoon=true; continue; }
                    if (!danger || HazardAllows(way,WorthThen(m,actor,g,o,way),here))
                    {
                        (matchedWindows??=[]).Add((g.Rule.GoalId,opens));
                        waySoon=true;
                        long end=opens+o.Rule.Duration;
                        if (end<soon.Done) soon=(end,g.Rule.GoalId,worth);
                    }
                }
                if (!firstAllowedSeen && (danger || ReferenceEquals(way,o.Route)) && (o.Rule.AgreementOnly!=true || InTimeForRight(identity,o.Rule,o.Target,way,out _)) && (!danger || HazardAllows(way,worth,here)))
                {
                    firstAllowedSeen=true;
                    if (!waySoon)
                    {
                        bestElseWorth=worth;
                        bestElseDone=done;
                    }
                }
            }
            if (soon.Done==long.MaxValue && bestElseDone==long.MaxValue) continue;
            foreach (var e in o.Rule.Effects.Where(e=>HelpsAtZero(actor,[e])))
            {
                var help=helps[e.NeedId];
                if (soon.Done<=bestElseDone) { if (soon.Done<help.Soon) (help.Soon,help.Goal,help.Itself)=(soon.Done,soon.Goal,soon.Itself); continue; }
                help.Else=Math.Max(help.Else,bestElseWorth);
                if (!KeptByPromise(m,actor,o.Rule,o.Target,(int)(bestElseDone-tick-o.Rule.Duration),identity)) help.Free=Math.Min(help.Free,bestElseDone);
                else help.Promised.Add((bestElseDone-tick,e.Delta));
            }
        }
        seen.Helps=(here,helps);
        return helps;
    }

    // What they've promised is worth as much to them as anything else that would help, if it helps first. Otherwise they'd wait for lunch, and then not eat it.
    private long WorthTheWait(Mind m,Participant actor,ActionRule rule,long done,ActorIdentity? identity,Dictionary<string,Sighting> known,List<Route>? routes,long? hereHazardScore=null)
    {
        if (identity==null || routes==null || !HelpsAtZero(actor,rule.Effects)) return 0;
        var helps=WhenItHelps(m,actor,identity,known,routes,hereHazardScore);
        return rule.Effects.Where(e=>HelpsAtZero(actor,[e]) && done<=helps[e.NeedId].Soon && helps[e.NeedId].ComesFirst(tick)).Select(e=>helps[e.NeedId].Else).DefaultIfEmpty(0).Max();
    }

    // What they wait for with nothing left: a promise that isn't open yet and helps before everything else. Its value includes what they do without for it. With nothing left in two ways it can be more than one.
    private Appointment? WaitsFor(Mind m,Participant actor,ActorIdentity identity,Dictionary<string,Sighting> known,List<Route> routes,Func<List<Appointment>> later,long? hereHazardScore=null)
    {
        if (m.Goals==null || !actor.Levels.Any(l=>Level(l,tick)==0)) return null;
        var soon=WhenItHelps(m,actor,identity,known,routes,hereHazardScore).Values.Where(h=>h.Goal!=null && h.ComesFirst(tick)).ToArray();
        return soon.Length==0 ? null : AllOf(later().Where(a=>soon.Any(h=>h.Goal==a.Rule.GoalId)).Select(a=>a with { Itself=soon.Where(h=>h.Goal==a.Rule.GoalId).Max(h=>h.Itself) }));
    }

    // The most valuable one, and the others with it.
    private static Appointment? AllOf(IEnumerable<Appointment> promises)
    {
        var all=promises.OrderByDescending(a=>a.Value).ToArray();
        return all.Length==0 ? null : all[0] with { Also=all[1..] };
    }

    // Until then, an order or a loan has to be worth more than that, or they have to be done with it and back in time. Otherwise it keeps them from lunch.
    private bool KeepsFrom(Appointment? lunch,long worth,Route? way,(string Site,long At)? done,Dictionary<string,Sighting> known) =>
        lunch!=null && lunch.All.Any(l=>worth<=l.Value && !(way!=null && done is {} end && StillWaits(l,way,worth,known) && LeavesTimeFor(l,end.Site,tick,known,worth,end.At-tick)));

    // The same for an order. If they have to collect it first, it counts from there when they'd be done with all of it.
    private bool KeepsFrom(Appointment? lunch,long worth,Mind m,BatchState b,ActorIdentity actor,Offer? work,OrderTimes times,Dictionary<string,Sighting> known,List<Route> routes)
    {
        if (lunch==null || worth>lunch.Value) return false;
        var way=work?.Path ?? routes.FirstOrDefault(r=>r.Place==b.Deposit?.SiteId);
        if (b.Deposit!=null && times.Done==null && way!=null)
            FindWork(m,b with { Deposit=null,Pickup=null },actor,known,Routes(way.Place,known,b.Holder),out _,times:times,then:new(way.Place,tick+way.Distance+1,actors[b.Holder].Levels,[],true));
        return KeepsFrom(lunch,worth,way,times.Done,known);
    }

    // If it's already time to leave for lunch when they get there, they'd turn around at once. As long as it isn't open yet, they only do that if the food by itself is worth more to them than what they've come for. From there it's farther away, so it isn't if both are worth the same now.
    private bool StillWaits(Appointment lunch,Route way,long worth,Dictionary<string,Sighting> known) =>
        worth>=lunch.Itself && tick+way.Distance<lunch.Start || Between(way.Place,lunch,known,lunch.Value).Any(back=>tick+way.Distance+back<lunch.Start);

    // Whoever lies down there then has to get up for it, and be back in time. Some long activities can only be interrupted at certain moments.
    private bool SleepsThrough(Appointment lunch,SustainedActivityRule rest,long lies,Dictionary<string,Sighting> known)
    {
        long least=Math.Max(lunch.Start-lies,rest.SafeToInterruptBeforeMin ? 0 : rest.MinDuration), every=rest.SafeInterruptInterval, up=lies+(least+every-1)/every*every;
        return lunch.Rule.Importance<rest.Importance || !Between(rest.SiteId,lunch,known,lunch.Value).Any(back=>up+back<=lunch.Latest);
    }

    // Everything they know of. What they've promised is compared with it for every place where they could do it, so it's only put together once for each decision.
    private sealed class Overview(GoalState[] goals,Dictionary<string,Sighting> known,List<Route> routes,long at,Option[] all)
    {
        internal readonly Option[] All=all;
        internal (long Here,HashSet<string> Needs)? Soon;
        internal (long Here,Dictionary<string,Help> Helps)? Helps;
        internal (long Here,HashSet<string> Goals)? InTime;
        internal bool IsFor(Mind m,Dictionary<string,Sighting> now,List<Route> ways,long tick) => ReferenceEquals(goals,m.Goals) && ReferenceEquals(known,now) && ReferenceEquals(routes,ways) && at==tick;
    }
    private Overview? overview;
    private Overview Survey(Mind m,ActorIdentity identity,Dictionary<string,Sighting> known,List<Route> routes) => overview?.IsFor(m,known,routes,tick)==true ? overview
        : overview=new(m.Goals!,known,routes,tick,[..Options(m,identity,known,routes,true)]);

    // Whoever does it as soon as they get there would miss the window in which they've promised it: they'd be busy when it opens or only arrive then, with no
    // time for it afterwards. With nothing left just before each window they'd miss it every time.
    private bool MeantForSoon(Mind m,Participant actor,ActionRule rule,string target,int distance,ActorIdentity identity) =>
        SoonFor(m,actor,rule,target,distance,identity,own:true).Any();

    // The promises that it's meant for. If they'd be there just in time, there's nothing to wait for any more, but it's time to leave.
    // There's no point in waiting if they'd only get there after it has opened and be too late, or won't have the strength for it any more by then.
    // With own, work for a group doesn't count.
    private IEnumerable<GoalState> SoonFor(Mind m,Participant actor,ActionRule rule,string target,int distance,ActorIdentity identity,bool leaving=false,bool own=false)
    {
        long there=tick+distance, done=there+rule.Duration;
        var promised=m.Goals!.Where(g=>!(own && g.Rule.ProjectId!=null) && Matches(g.Rule,rule.ActionId,target)).ToArray();
        if (promised.Any(g=>Fits(g,there,done,identity)))
            return leaving ? promised.Where(g=>Fits(g,there,done,identity) && StillToCome(g)>tick) : [];
        return promised.Where(g=>StillToCome(g) is {} opens && opens>there && opens<done && !Fits(g,done,done+rule.Duration,identity) &&
            Fits(g,opens,opens+rule.Duration,identity) && HasStrengthFor(actor,AsPromised(m,actor,rule),opens+rule.Duration));
    }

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

    private bool BeganInWindow(GoalState g,long start,ActorIdentity? identity=null)
    {
        long window=Window(g.Rule,start);
        return IsGoalLiveAt(g.Rule,start,identity) && g.Fulfilled!=window && start>=window &&
            start<Math.Min(window+(g.Rule.End-g.Rule.Start),GoalHorizonEnd(g.Rule));
    }

    private GoalState CreditGoal(GoalState g, long started)
    {
        long win = Window(g.Rule, started);
        if (g.Rule.ReleaseOnFulfillment == true && g.Rule.ProposalId is string pid)
        {
            RecordAgreementDutyRelease(pid, g.Rule.GoalId, tick);
            return g with { Fulfilled = win, FulfilledAt = tick, SearchedAt = null };
        }
        return g with { Fulfilled = win, SearchedAt = null };
    }

    private Mind Credit(Mind m,Intent intent,long started,ActorIdentity? identity=null)
    {
        if (m.Goals==null) return m;
        // A share for a group counts even if the project has to wait right now. It can go on in the next moment.
        GoalState Meant(GoalState g)=>g.Rule.ProjectId!=null ? g with { Rule=g.Rule with { Active=true } } : g;
        return m with { Goals=m.Goals.Select(g=>g.IssuedTurn<m.Turns && Matches(Meant(g).Rule,intent.ActionId,intent.TargetId) && Fits(Meant(g),started,tick,identity)
            ? CreditGoal(g, started) : g).ToArray() };
    }

    internal CommitmentConflictView CheckCommitmentConflict(CommitmentConflictQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _ = World;
        ModuleCatalog.CheckId(query.ActorId, "actorId");
        if (query.IgnoreGoalId != null) ModuleCatalog.CheckId(query.IgnoreGoalId, "goalId");
        if (query.IgnoreProposalId != null) ModuleCatalog.CheckId(query.IgnoreProposalId, "proposalId");
        if (!minds.TryGetValue(query.ActorId, out var m))
            throw new ArgumentException("Unknown actor.");
        Require(query.Start >= 0 && query.End > query.Start && query.End <= MaxTick &&
            query.Period is >= 0 and <= MaxCost && (query.Period == 0 || query.End - query.Start <= query.Period) &&
            (query.Until == null || (query.Until >= query.End && query.Until <= MaxTick)),
            "Invalid conflict query window.");

        long candUntil = query.Until ?? (query.Period == 0 ? query.End : MaxTick);
        var blocking = new List<CommitmentReservationView>();
        var relevant = new List<CommitmentReservationView>();

        void ConsiderDuty(Agreement a, Commitment c, string policy, long? releasedAt)
        {
            if (query.IgnoreGoalId != null && c.GoalId == query.IgnoreGoalId) return;
            long nominalEnd = c.Period == 0 ? Math.Min(c.End, c.Until ?? c.End) : (c.Until ?? MaxTick);
            long effHorizon = GoalHorizonEnd(c);
            bool active = IsGoalLiveForCap(c, tick);

            string status;
            long reservedUntil;
            long? freedAt;
            if (active)
            {
                status = "reserved";
                reservedUntil = effHorizon;
                freedAt = null;
            }
            else if (releasedAt is long rel)
            {
                status = "releasedOnFulfillment";
                reservedUntil = rel;
                freedAt = rel;
            }
            else if (a.TerminatedAt is long te)
            {
                long t = Math.Min(nominalEnd, te);
                status = "terminated";
                reservedUntil = t;
                freedAt = t;
            }
            else if (a.Withdrawn || a.WithdrawnEffectiveAt != null)
            {
                long w = Math.Min(nominalEnd, a.WithdrawnEffectiveAt ?? nominalEnd);
                status = "withdrawn";
                reservedUntil = w;
                freedAt = w;
            }
            else
            {
                status = "expired";
                reservedUntil = nominalEnd;
                freedAt = nominalEnd;
            }

            var gs = m.Goals?.FirstOrDefault(g => g.Rule.GoalId == c.GoalId && g.Rule.ProposalId == a.Terms.ProposalId);
            bool fulfilled = releasedAt != null || gs?.Fulfilled != null;
            long? fulfilledAt = releasedAt ?? gs?.FulfilledAt;
            bool blocks = active && RecurringOverlap(c.Start, c.End, c.Period, effHorizon,
                query.Start, query.End, query.Period, candUntil, tick);
            bool overlapsNominal = RecurringOverlap(c.Start, c.End, c.Period, nominalEnd,
                query.Start, query.End, query.Period, candUntil, 0);
            if (!blocks && !overlapsNominal) return;

            var view = new CommitmentReservationView(c.GoalId, a.Terms.ProposalId, a.Terms.Authority, c.ActionId, policy,
                c.Start, c.End, c.Period, c.Until, fulfilled, fulfilledAt, active, reservedUntil, freedAt, status);
            if (blocks) blocking.Add(view);
            relevant.Add(view);
        }

        foreach (var a in agreements.Values.OrderBy(x => x.Terms.ProposalId, StringComparer.Ordinal))
        {
            if (a.Terms.ActorId != query.ActorId || a.Receipt is not { Approved: true }) continue;
            if (query.IgnoreProposalId != null && a.Terms.ProposalId == query.IgnoreProposalId) continue;
            if (SelectedTerm(a) is not { } sel) continue;
            if (!IsLinkedTerm(sel))
                ConsiderDuty(a, Duty(a.Terms, sel), sel.WindowPolicy ?? "exclusiveThroughEnd", a.ReleasedAt);
            else if (sel.Duties != null)
            {
                foreach (var d in sel.Duties)
                {
                    var c = LinkedDutyGoal(a.Terms, sel, d);
                    long? rel = a.DutyReleases?.FirstOrDefault(dr => dr.GoalId == c.GoalId)?.ReleasedAt;
                    ConsiderDuty(a, c, d.WindowPolicy ?? "exclusiveThroughEnd", rel);
                }
            }
        }

        blocking.Sort((x, y) =>
        {
            int cmp = x.Start.CompareTo(y.Start);
            if (cmp != 0) return cmp;
            cmp = StringComparer.Ordinal.Compare(x.ProposalId, y.ProposalId);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(x.GoalId, y.GoalId);
        });
        relevant.Sort((x, y) =>
        {
            int cmp = x.Start.CompareTo(y.Start);
            if (cmp != 0) return cmp;
            cmp = StringComparer.Ordinal.Compare(x.ProposalId, y.ProposalId);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(x.GoalId, y.GoalId);
        });

        bool conflicts = blocking.Count > 0;
        long? topReservedUntil = conflicts ? blocking.Max(b => b.ReservedUntil) : null;
        long? topFreedAt = !conflicts && relevant.Count > 0 ? relevant.Max(r => r.FreedAt) : null;
        return new(query.ActorId, tick, query.Start, query.End, conflicts,
            [.. blocking], [.. relevant], topReservedUntil, topFreedAt);
    }

    // A remembered place counts even if it is empty or closed right now. Someone who was told where to go
    // has a place as well, as long as they know a way there and haven't been there to find it wrong.
    private bool KnowsPlaceFor(Mind m,Commitment c,Dictionary<string,Sighting> known,List<Route> routes)
    {
        if (known.Values.Any(s=>Serves(m,c,s,0,null))) return true;
        return m.Directions?.Any(d=>d.Report.GoalId==c.GoalId && d.Report.Active && d.CheckedAt==null &&
            tick<d.Report.Until && routes.Any(r=>r.Place==d.Report.SiteId))==true;
    }

    // With a tick, only targets count that they would use at that time.
    private bool Serves(Mind m,Commitment c,Sighting s,int available,long? at) => Serving(m,c,s,available,at).Any();

    private IEnumerable<SeenTarget> Serving(Mind m,Commitment c,Sighting s,int available,long? at)
    {
        var rule=actions[c.ActionId];
        return s.Targets.Where(t=>t.ResourceId==rule.ResourceId && (c.TargetId==null || c.TargetId==t.TargetId) && t.Available>=available &&
            (at==null || !IsSuppressed(m,rule.ActionId,rule.Version,t.TargetId) && !(actors[c.ActorId].Avoid is {} avoid && avoid.Until>at &&
                avoid.TargetId==t.TargetId && avoid.ActionId==rule.ActionId && avoid.Version==rule.Version)) &&
            (s.SiteId==m.Place || SensorSightingDisproven?.Invoke(c.ActorId,t.TargetId,s.SiteId,s.Tick,tick)!=true));
    }

    // A commitment that opens later and that they could do as things are now, from Start and by Latest. Someone who
    // follows a lead wants to be there when it opens. For a place they remember it's enough to be on time.
    private sealed record Appointment(Commitment Rule,Route Route,long Start,long Latest,long Value,bool Lead)
    {
        internal Dictionary<string,List<(int Distance,long Danger)>>? From;
        /// <summary>What it would be worth to them without the promise, for whoever waits for it with nothing left.</summary>
        internal long Itself { get; init; }
        /// <summary>A lead to something they remember a place for as well. So it's enough for them to be on time there.</summary>
        internal bool Remembered { get; init; }
        /// <summary>What else they wait for.</summary>
        internal Appointment[] Also { get; init; } = [];
        internal IEnumerable<Appointment> All => Also.Prepend(this);
    }

    // What a promise will be worth to them once its time comes, as in Ahead.
    private long WorthThen(Mind m,Participant actor,GoalState g,Option o,Route way)
    {
        var c=g.Rule;
        long start=Math.Max(StillToCome(g)!.Value,tick+way.Distance), opens=Window(c,start), latest=Math.Min(opens+(c.End-c.Start),GoalHorizonEnd(c))-o.Rule.Duration;
        return Expected(m,o,Score(actor,AsPromised(m,actor,o.Rule),start,way.Distance,c.Family)+c.Importance*100L+c.Urgency*100L/(1+Math.Max(0,latest-start))-c.EstimatedCost);
    }

    // They have every need the action changes, and enough left at the end for what it costs.
    private bool HasStrengthFor(Participant actor,ActionRule rule,long finish) => rule.Effects.All(e=>
        actor.Levels.FirstOrDefault(l=>l.NeedId==e.NeedId) is {} level && (e.Delta>=0 || Level(level,finish)+e.Delta>=0));

    // Every commitment of theirs that opens later and has a place they remember or were told about.
    private List<Appointment> Ahead(Mind m,Participant actor,ActorIdentity identity,Dictionary<string,Sighting> known,
        List<Route> routes,bool hazardActive,long hereHazardScore)
    {
        var all=new List<Appointment>();
        foreach (var g in m.Goals??[])
        {
            var c=g.Rule;
            var rule=AsPromised(m,actor,actions[c.ActionId]);
            long start=Window(c,tick);
            if (start<=tick)
            {
                if (c.Period==0) continue;
                start+=c.Period;
            }
            if (!Fits(g,start,start+rule.Duration,identity) || rule.RequiredTag!=null && !identity.Tags.Contains(rule.RequiredTag)) continue;
            long latest=Math.Min(start+(c.End-c.Start),GoalHorizonEnd(c))-rule.Duration;
            // Whether they'd be too late on these ways.
            bool Late(List<Route> ways)
            {
                foreach (var liked in ways.Where(r=>known.TryGetValue(r.Place,out var seen) &&
                    Serves(m,c,seen,rule.Units,Math.Max(start,tick+r.Distance)) && MayWorkAt(m,c,r)).OrderBy(r=>r.Distance))
                {
                    foreach (var route in Ways(liked,m.Place,known,c.ActorId,hazardActive))
                    {
                        long arrival=Math.Max(start,tick+route.Distance);
                        if (arrival>latest)
                        {
                            if (hazardActive) continue;
                            return true;
                        }
                        if (!HasStrengthFor(actor,rule,arrival+rule.Duration)) continue;
                        long value=Score(actor,rule,arrival,route.Distance,c.Family)+c.Importance*100L+c.Urgency*100L/(1+latest-arrival)-c.EstimatedCost;
                        // How often it worked before counts just as it will when they decide to do it.
                        value=Serving(m,c,known[route.Place],rule.Units,arrival).Max(t=>Expected(m,new Option(route,t,rule),value));
                        if (value<=0 || hazardActive && !HazardAllows(route,value,hereHazardScore)) continue;
                        value=Math.Max(value,WorthTheWait(m,actor,rule,arrival+rule.Duration,identity,known,routes,hereHazardScore));
                        all.Add(new(c,route,start,latest,value,false));
                        return false;
                    }
                    // In danger there may be another place that's worth it.
                    if (!hazardActive) return false;
                }
                return false;
            }
            // The road they like best can be too slow.
            if (Late(routes) && Journey(c.ActorId)!=null) Late(WeightedRoutes(m.Place,known,null,c.ActorId));
        }
        // A lead still counts as one after they've been there and seen the target: they go back to be there when it opens.
        var leads=new List<Appointment>();
        foreach (var row in m.Directions??[])
            if (ReadLead(m,row,identity,actor,known,routes,out _,out _,evenHere:true,hazardActive ? a=>HazardAllows(a.Route,a.Value,hereHazardScore) : null) is {} lead &&
                lead.Start>tick && lead.Value>0 && Remembered(all,lead) is var own && (own==null || !LeadsAway(own,lead,known))) leads.Add(lead with { Remembered=own!=null });
        // They won't follow a lead that makes them miss something worth more, so it doesn't keep them from anything either. For work for a group, see Followed.
        foreach (var lead in leads.OrderByDescending(l=>l.Value))
        {
            if (KeepsAll(all.Where(a=>a.Rule.GoalId!=lead.Rule.GoalId && a.Rule.ProjectId==null),lead,null,known)) all.Add(lead);
        }
        return all;
    }

    // The same commitment at a place that they remember. With a tip they want to be there when it opens, because they may have to look around first. If they know their way, they still do so when they've nothing else to do, but whatever else is worth something to them doesn't have to give way to that.
    private static Appointment? Remembered(List<Appointment> later,Appointment tip) => later.FirstOrDefault(a=>!a.Lead && a.Rule.GoalId==tip.Rule.GoalId);

    // The tip names another place. If it isn't there, they'd be too late for the one they remember.
    private bool LeadsAway(Appointment own,Appointment tip,Dictionary<string,Sighting> known) => own.Route.Place!=tip.Route.Place &&
        !Between(tip.Route.Place,own,known,tip.Value).Any(way=>Math.Max(tip.Start,tick+tip.Route.Distance)+way<=own.Latest);

    // Following the tip right away would cost them something that they could do first and still be in time, because they know their way.
    private bool CanWait(Appointment tip,List<Appointment> later,Plan? before,Dictionary<string,Sighting> known)
    {
        if (tip.Start<=tick || Remembered(later,tip) is not {} own) return false;
        if (LeadsAway(own,tip,known)) return true;
        if (before!=null && LeavesTimeFor(own,before.First.Route,known,before.Own??before.Value,before.First.Rule.Duration)) return true;
        long Stay(Appointment a) => actions[a.Rule.ActionId].Duration;
        return later.Any(a=>a.Rule.GoalId!=tip.Rule.GoalId && !LeavesTimeFor(a,tip.Route.Place,Math.Max(tip.Start,tick+tip.Route.Distance),known,tip.Value,Stay(tip)) &&
            LeavesTimeFor(own,a.Route.Place,Math.Max(a.Start,tick+a.Route.Distance),known,a.Value,Stay(a)));
    }

    private bool MayWorkAt(Mind m,Commitment c,Route r) =>
        (r.Distance==0 || society?.Avoid(c.ActorId,r.Place,tick)!=true) && RegionOperationBlocked?.Invoke(c.ActorId,r.Place)!=true &&
        m.Directions?.Any(d=>d.Report.GoalId==c.GoalId && d.Report.Active && d.Report.SiteId==r.Place && AccessDenied(d.Report))!=true;

    // How far it is to a place from everywhere else, along the roads they remember. A road back can be longer than
    // the road there, or closed. From a place they haven't seen they can go back the way they came, as far as they know.
    // In danger these are all the ways that make sense (see AllWays). Without it's just the fastest.
    private Dictionary<string,List<(int Distance,long Danger)>> WaysTo(string target,Dictionary<string,Sighting> known,string actorId)
    {
        bool dangerous=hazards.Count>0 && AnyActiveHazards();
        var into=new Dictionary<string,List<(string From,int Cost)>>(StringComparer.Ordinal);
        var removed=known.Values.SelectMany(s=>s.Removed??[]).ToHashSet(StringComparer.Ordinal);
        void Road(string from,string to,int cost)
        {
            if (removed.Contains(to) || RegionTransitBlocked?.Invoke(actorId,from,to)==true) return;
            if (!into.TryGetValue(to,out var roads)) into.Add(to,roads=[]);
            roads.Add((from,cost));
        }
        foreach (var (place,map) in known)
            foreach (string next in map.Exits)
            {
                int cost=Travel(map,next);
                if (next==target || known.ContainsKey(next)) Road(place,next,cost);
                if (!known.ContainsKey(next) && !removed.Contains(next)) Road(next,place,cost);
            }
        var found=new Dictionary<string,List<(int Distance,long Danger)>>(StringComparer.Ordinal);
        var order=new PriorityQueue<(string Place,int Distance,long Danger),(int,long)>();
        order.Enqueue((target,0,0),(0,0));
        while (order.TryDequeue(out var way,out _))
        {
            // The faster ones came before. This one only counts if it's less dangerous.
            if (!found.TryGetValue(way.Place,out var before)) found.Add(way.Place,before=[]);
            else if (before[^1].Danger<=way.Danger) continue;
            before.Add((way.Distance,way.Danger));
            if (!into.TryGetValue(way.Place,out var roads)) continue;
            // The place they leave from doesn't count. They're there already.
            long worst=dangerous ? Math.Max(way.Danger,DangerAt(way.Place,known)) : 0;
            foreach (var (from,cost) in roads)
                if (!found.TryGetValue(from,out var others) || others[^1].Danger>worst)
                    order.Enqueue((from,way.Distance+cost,worst),(way.Distance+cost,worst));
        }
        return found;
    }

    // How long each way from the place to the other commitment takes, if they'd take it. It may be more dangerous than the one they'd take from here
    // as long as what they do before (worth) is worth that.
    private IEnumerable<int> Between(string place,Appointment later,Dictionary<string,Sighting> known,long worth) =>
        (later.From??=WaysTo(later.Route.Place,known,later.Rule.ActorId)).TryGetValue(place,out var ways)
            ? ways.Where(w=>w.Danger<=later.Route.Danger || w.Danger<worth).Select(w=>w.Distance) : [];

    // They can go to the place, do something there and still be on time for the other one. This counts the whole way, not
    // just the first road, and they get there before the other one opens. Otherwise they would turn back halfway.
    private bool LeavesTimeFor(Appointment later,Route place,Dictionary<string,Sighting> known,long worth,long stay=0) =>
        LeavesTimeFor(later,place.Place,tick+place.Distance,known,worth,stay);

    private bool LeavesTimeFor(Appointment later,string place,long arrival,Dictionary<string,Sighting> known,long worth,long stay) =>
        arrival+Math.Min(stay,1)<=later.Start && Between(place,later,known,worth).Any(back=>arrival+stay+back<=later.Latest &&
            arrival+(later.Lead ? back : 0)+Math.Min(stay,1)<=later.Start);

    // Two of their commitments get in each other's way. The one that's worth more comes first. But work for a group can wait: a share that only opens later
    // never comes before their word, and before anything else only if they'd really begin it then.
    private bool ComesFirst(Appointment one,Appointment other,Promises? promised,Dictionary<string,Sighting> known) => one.Value>other.Value &&
        (one.Rule.ProjectId==null || other.Rule.ProposalId==null && MayBegin(one,promised,known));

    // One whose time has come.
    private Appointment Open(Commitment c,Route route,long value) => new(c,route,tick,Math.Min(Window(c,tick)+(c.End-c.Start),GoalHorizonEnd(c))-actions[c.ActionId].Duration,value,false);

    // Everything somebody has taken on besides work for a group: what they could do now, what they've only been told about or have to look for first, and what comes later.
    private sealed class Promises(string place,string home,Func<IEnumerable<Appointment>> everything,Func<Commitment,bool> knowsPlace)
    {
        internal readonly string Place=place;
        internal readonly string Home=home;
        internal bool KnowsPlace(Commitment rule) => knowsPlace(rule);
        private Appointment[]? all;
        internal Appointment[] All => all??=[.. everything().Where(a=>a.Rule.ProjectId==null)];
        // Whether they'd begin a share that opens later: as things are now, and whether they still might once it opens.
        internal readonly Dictionary<Appointment,(bool Now,bool Then)> Later=new(ReferenceEqualityComparer.Instance);
    }

    // Only for those who have work for a group. Everybody else decides without it.
    private Promises? PromisesOf(Mind m,Participant actor,ActorIdentity identity,Dictionary<string,Sighting> known,List<Route> routes,
        Func<List<Appointment>> later,bool hazardActive,long hereHazardScore,Func<bool>? looks=null)
    {
        if (m.Goals?.Any(g=>g.Rule.ProjectId!=null)!=true) return null;
        IEnumerable<Appointment> Everything()
        {
            foreach (var option in Options(m,identity,known,routes,true))
                foreach (var g in m.Goals.Where(g=>g.Rule.ProjectId==null))
                    foreach (var now in Chances(m,actor,identity,known,routes,option,g,hazardActive,hereHazardScore).Take(1)) yield return now;
            foreach (var row in m.Directions??[])
                if (ReadLead(m,row,identity,actor,known,routes,out _,out _,fits:hazardActive ? a=>HazardAllows(a.Route,a.Value,hereHazardScore) : null) is {} lead &&
                    lead.Start<=tick && lead.Value>0) yield return lead;
            // They can't know how long they'll have to look, so they have to start right away. Whether a share keeps them from it is what's being asked here.
            List<Appointment> Own() => [.. later().Where(a=>a.Rule.ProjectId==null)];
            foreach (var g in looks?.Invoke()!=false ? m.Goals.Where(g=>g.Rule.ProjectId==null) : [])
                if (FindPlaceSearch(m,actor,identity,known,routes,0,Own,hazardActive,hereHazardScore,only:g) is {} look)
                    yield return Open(g.Rule,look.Route,look.Value) with { Latest=tick+look.Route.Distance };
            foreach (var a in later()) yield return a;
            // If they don't know the place of a later one, they want to be at home when it opens, so that they have all the time to look for it.
            // If they've seen every place, there's nothing left to look for.
            if (routes.FirstOrDefault(r=>r.Place==m.Profile.Home) is {} home && routes.Any(r=>!known.ContainsKey(r.Place)))
                foreach (var g in m.Goals.Where(g=>g.Rule.ProjectId==null && !KnowsPlaceFor(m,g.Rule,known,routes)))
                {
                    long start=Window(g.Rule,tick);
                    if (start<=tick) start+=g.Rule.Period;
                    var rule=AsPromised(m,actor,actions[g.Rule.ActionId]);
                    if (start>tick && Fits(g,start,start+rule.Duration,identity))
                        yield return new(g.Rule,home,start,start,Score(actor,rule,start,0,g.Rule.Family)+g.Rule.Importance*100L-g.Rule.EstimatedCost,false);
                }
        }
        return new(m.Place,m.Profile.Home,Everything,rule=>KnowsPlaceFor(m,rule,known,routes));
    }

    // They won't follow a lead either if a share for their group comes first. Then it doesn't keep them from anything.
    private List<Appointment> Followed(List<Appointment> later,Promises? promised,Dictionary<string,Sighting> known)
    {
        if (promised==null) return later;
        var shares=later.Where(a=>a.Rule.ProjectId!=null).ToArray();
        return later.All(a=>!a.Lead || KeepsAll(shares,a,promised,known)) ? later : [.. later.Where(a=>!a.Lead || KeepsAll(shares,a,promised,known))];
    }

    // What they'd get done of it from there and then, and when. As always, what's worth most of what's open comes first if it leaves time for the later ones worth more.
    // Nobody knows yet which of two that are worth about the same they'll prefer by then, so one of them can count for less.
    private List<(Appointment What,long Done)> GetsDone(Promises promised,IEnumerable<Appointment> next,string place,long at,Dictionary<string,Sighting> known,string? less=null)
    {
        long Worth(Appointment a) => a.Value-(a.Rule.GoalId==less ? 1_000 : 0);
        var done=new List<(Appointment What,long Done)>();
        var left=next.ToList();
        long Begins(Appointment a,string from,long then) => Between(from,a,known,a.Value).Select(way=>Math.Max(a.Start,Math.Max(then,LeaveAt(a,from,way,promised.Home))+way)).FirstOrDefault(MaxTick);
        while (true)
        {
            var can=left.Select(a=>(What:a,Begins:Begins(a,place,at))).Where(a=>a.Begins<=a.What.Latest).ToArray();
            bool Leaves((Appointment What,long Begins) a) => can.All(b=>b.What.Start<=at || Worth(b.What)<=Worth(a.What) || b.What.Rule.GoalId==a.What.Rule.GoalId ||
                LeavesTimeFor(b.What,a.What.Route.Place,a.Begins,known,a.What.Value,actions[a.What.Rule.ActionId].Duration));
            var first=can.Where(Leaves).OrderBy(a=>Math.Max(a.What.Start,at)).ThenByDescending(a=>Worth(a.What)).FirstOrDefault();
            if (first.What==null) return done;
            // Of two that are open, they may do the other one first. See GoesFirst.
            long After((Appointment What,long Begins) one,Appointment then) => Begins(then,one.What.Route.Place,one.Begins+actions[one.What.Rule.ActionId].Duration);
            bool GoesFirst((Appointment What,long Begins) other) => other.What.Rule.GoalId!=first.What.Rule.GoalId && can.All(o=>o.What.Rule.GoalId!=other.What.Rule.GoalId || After(first,o.What)>o.What.Latest) && After(other,first.What) is var then && then<=first.What.Latest &&
                KeepAsMuch(can.Select(b=>b.What).Where(b=>Worth(b)>Worth(other.What)),first.What,first.Begins,then,at,known);
            if (first.What.Start<=at && can.Where(o=>o.What.Start<=at && Leaves(o) && GoesFirst(o)).OrderByDescending(o=>Worth(o.What)).FirstOrDefault() is { What: not null } sooner) first=sooner;
            place=first.What.Route.Place;
            at=first.Begins+actions[first.What.Rule.ActionId].Duration;
            done.Add((first.What,at));
            left.RemoveAll(a=>a.Rule.GoalId==first.What.Rule.GoalId);
        }
    }

    // A share for their group must not cost them their word. It must not cost them anything else either, unless it's worth more and there'd be no time for it afterwards.
    // The same goes for one that only opens later.
    private bool MayBegin(Appointment share,Promises? promised,Dictionary<string,Sighting> known)
    {
        if (share.Rule.ProjectId==null || promised==null) return true;
        return share.Start<=tick ? Begins(share,promised,known).Now : BeginsLater(share,promised,known).Now;
    }

    // If it would only cost them something that they'd have to look for first, they may still begin it once it opens, because nobody knows how that turns out.
    private bool MayBeginThen(Appointment share,Promises? promised,Dictionary<string,Sighting> known) =>
        share.Rule.ProjectId==null || promised==null || (share.Start<=tick ? Begins(share,promised,known) : BeginsLater(share,promised,known)).Then;

    private (bool Now,bool Then) BeginsLater(Appointment share,Promises promised,Dictionary<string,Sighting> known)
    {
        if (!promised.Later.TryGetValue(share,out var begins)) promised.Later.Add(share,begins=Begins(share,promised,known));
        return begins;
    }

    private (bool Now,bool Then) Begins(Appointment share,Promises promised,Dictionary<string,Sighting> known)
    {
        if (promised.All.Length==0) return (true,true);
        long done=Math.Max(share.Start,Math.Max(tick,LeaveAt(share,promised.Place,share.Route.Distance,promised.Home))+share.Route.Distance)+actions[share.Rule.ActionId].Duration;
        // Only the next ones matter, and nothing small must hide an agreement. What they could do without the share has to work out after it as well, even if they'd rather do something else by then.
        var next=promised.All.GroupBy(a=>a.Rule.GoalId,StringComparer.Ordinal).OrderBy(g=>g.Min(a=>a.Latest)).ThenBy(g=>g.Key,StringComparer.Ordinal)
            .GroupBy(g=>g.First().Rule.ProposalId!=null).SelectMany(kind=>kind.Take(8)).ToArray();
        var all=next.SelectMany(g=>g).ToArray();
        var still=next.Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
        foreach (string? less in next.Select(g=>(string?)g.Key).Append(null))
            still.IntersectWith(GetsDone(promised,all,share.Route.Place,done,known,less).Select(a=>a.What.Rule.GoalId));
        var lost=GetsDone(promised,all,promised.Place,tick,known).Where(a=>!still.Contains(a.What.Rule.GoalId)).ToArray();
        bool now=lost.Length==0 || lost.All(a=>a.What.Rule.ProposalId==null && a.What.Value<share.Value) &&
            !Between(lost[^1].What.Route.Place,share,known,share.Value).Any(back=>lost[^1].Done+back<=share.Latest);
        return (now,now || lost.All(a=>!promised.KnowsPlace(a.What.Rule)));
    }

    // When they'd begin the second one if they do the first one now.
    private long BeginsAfter(Appointment first,Appointment second,Dictionary<string,Sighting> known) =>
        Between(first.Route.Place,second,known,second.Value).Select(way=>tick+first.Route.Distance+actions[first.Rule.ActionId].Duration+way).FirstOrDefault(MaxTick);

    // They'd be too late for the other one if they did the best one first, but in time for the best one after the other. So they do the other one first and get both done.
    // It must not cost them anything else that's worth more than the other one, whether that's open already or comes later. So there has to be strength for all of it, and enough on the shelf.
    private bool GoesFirst((Appointment What,Option How) other,(Appointment What,Option How) best,Participant actor,Func<IEnumerable<Appointment>> rest,Dictionary<string,Sighting> known)
    {
        long begins=BeginsAfter(other.What,best.What,known), finish=begins+best.How.Rule.Duration;
        if (begins>best.What.Latest || ApplyNeedEffects(actor.Levels,other.How.Rule.Effects,tick+other.What.Route.Distance+other.How.Rule.Duration) is not {} left) return false;
        var more=rest().Where(a=>a.Value>other.What.Value && a.Rule.GoalId!=other.What.Rule.GoalId && a.Rule.GoalId!=best.What.Rule.GoalId).ToArray();
        var each=more.DistinctBy(a=>a.Rule.GoalId).Select(a=>actions[a.Rule.ActionId]).ToArray();
        long Takes(ActionRule rule,string need) => rule.Effects.Where(e=>e.NeedId==need && e.Delta<0).Sum(e=>(long)-e.Delta);
        bool Strength(LevelState level) => (Takes(best.How.Rule,level.NeedId)+(Takes(other.How.Rule,level.NeedId)>0 ? each.Sum(rule=>Takes(rule,level.NeedId)) : 0)) is var takes && (takes==0 || Level(level,finish)>=takes);
        string shelf=other.How.Target.TargetId;
        long taken=other.How.Rule.Units+(best.How.Target.TargetId==shelf ? best.How.Rule.Units : 0)+more.Where(a=>a.Rule.TargetId==shelf).DistinctBy(a=>a.Rule.GoalId).Sum(a=>(long)actions[a.Rule.ActionId].Units);
        return other.How.Target.Available>=taken && left.All(Strength) && KeepAsMuch(more,best.What,tick+best.What.Route.Distance,begins,tick,known);
    }

    // Whether they still make it to all the others if they begin this one then instead of now, apart from those that they'd miss anyway.
    private bool KeepAsMuch(IEnumerable<Appointment> others,Appointment what,long now,long then,long at,Dictionary<string,Sighting> known)
    {
        long stay=actions[what.Rule.ActionId].Duration;
        bool InTime(Appointment a,long arrival) => a.Start>at ? LeavesTimeFor(a,what.Route.Place,arrival,known,what.Value,stay) : Between(what.Route.Place,a,known,what.Value).Any(way=>arrival+stay+way<=a.Latest);
        return others.Where(a=>a.Rule.GoalId!=what.Rule.GoalId).GroupBy(a=>a.Rule.GoalId,StringComparer.Ordinal).All(g=>g.Any(a=>InTime(a,then)) || !g.Any(a=>InTime(a,now)));
    }

    // They won't miss any later one that comes first.
    private bool KeepsAll(IEnumerable<Appointment>? later,Appointment now,Promises? promised,Dictionary<string,Sighting> known) => later==null || later.All(a=>a.Remembered || !ComesFirst(a,now,promised,known) ||
        LeavesTimeFor(a,now.Route.Place,Math.Max(now.Start,tick+now.Route.Distance),known,now.Value,actions[now.Rule.ActionId].Duration));

    // At home they wait until it opens if that's early enough. Everywhere else they leave so that they arrive when it opens.
    private long LeaveAt(Appointment later,string place,int distance,string home) =>
        place==home && !later.Lead && later.Start+distance<=later.Latest ? later.Start : later.Start-distance;

    // They only go home if they get there before they would have to leave again. It isn't worth any danger they wouldn't have from here.
    private bool CanGoHome(Appointment later,Route home,Dictionary<string,Sighting> known)
    {
        bool InTime(int back) => tick+home.Distance<=LeaveAt(later,home.Place,back,home.Place);
        // From home they take the road they like best. It can be longer than the shortest one.
        if (CanHurry(later.Rule.ActorId) && Routes(home.Place,known,later.Rule.ActorId).FirstOrDefault(r=>r.Place==later.Route.Place) is {} way)
            return way.Danger<=later.Route.Danger && InTime(way.Distance);
        return Between(home.Place,later,known,0).Take(1).Any(InTime);
    }

    private sealed record PlaceSearch(Route Route,GoalState[] Goals,ChoiceReason Reason,long Value);

    private static uint SearchOrder(string actor,string place,long began)
    {
        uint h=2166136261;
        foreach (char c in actor) h=(h^c)*16777619;
        h=(h^(uint)began)*16777619;
        foreach (char c in place) h=(h^c)*16777619;
        h^=h>>16; h*=0x85ebca6b; h^=h>>13; h*=0xc2b2ae35;
        return h^h>>16;
    }

    // Someone with an open commitment and no idea where to do it looks at places they haven't seen (#382).
    // One search per window, and no longer than they remember a place. After that they would walk in circles.
    // Looking counts as much as the work itself would, so a stronger need still comes first.
    private PlaceSearch? FindPlaceSearch(Mind m,Participant actor,ActorIdentity identity,Dictionary<string,Sighting> known,
        List<Route> routes,long best,Func<List<Appointment>> ahead,bool hazardActive,long hereHazardScore,Promises? promised=null,GoalState? only=null)
    {
        if (m.Goals==null) return null;
        bool Searched(GoalState g) => g.SearchedAt>=Window(g.Rule,tick);
        var open=m.Goals.Where(g=>(only==null || g==only) && Fits(g,tick,tick+1,identity) && (!Searched(g) || tick-g.SearchedAt<World.Retention) &&
            !KnowsPlaceFor(m,g.Rule,known,routes)).ToArray();
        if (open.Length==0) return null;
        string id=m.Profile.ActorId;
        long Value(GoalState g,int distance)
        {
            var c=g.Rule;
            var rule=AsPromised(m,actor,actions[c.ActionId]);
            long arrival=tick+distance, finish=arrival+rule.Duration, window=Window(c,tick), next=window+c.Period, urgent=0;
            if (rule.RequiredTag!=null && !identity.Tags.Contains(rule.RequiredTag) || !HasStrengthFor(actor,rule,finish)) return 0;
            bool today=finish<=MaxTick && Fits(g,tick,finish,identity);
            if (today) urgent=c.Urgency*100L/(1+Math.Min(window+(c.End-c.Start),GoalHorizonEnd(c))-finish);
            // Too late for this window. It still helps if they remember the place when the next one opens. But
            // it can wait, so they only do it if there's nothing else to do.
            else
            {
                long start=Math.Max(next,arrival);
                if (c.Period==0 || !Fits(g,start,start+rule.Duration,identity) || next-arrival>=World.Retention) return 0;
            }
            long value=Score(actor,rule,arrival,distance,c.Family)+c.Importance*100L+urgent-c.EstimatedCost;
            return today ? value : Math.Min(value,1);
        }
        var worthAt=new Dictionary<int,(GoalState Goal,long Value)[]>();
        (GoalState Goal,long Value)[] Worth(int distance)
        {
            if (!worthAt.TryGetValue(distance,out var all))
                worthAt.Add(distance,all=open.Select(g=>(Goal:g,Value:Value(g,distance))).Where(x=>x.Value>0)
                    .OrderByDescending(x=>x.Value).ThenBy(x=>x.Goal.Rule.GoalId,StringComparer.Ordinal).ToArray());
            return all;
        }
        bool Keeps(Appointment looking) => ahead().All(a=>!ComesFirst(a,looking,promised,known) || LeavesTimeFor(a,looking.Route,known,looking.Value)) && MayBegin(looking,promised,known);
        // They also go no farther than they can come back from in time for something that comes first. Equally near
        // places can be on the way there or in the other direction, so each one is checked.
        (GoalState Goal,long Value) For(Route r) => Worth(r.Distance).FirstOrDefault(x=>x.Value>best && (!hazardActive || HazardAllows(r,x.Value,hereHazardScore)) && Keeps(Open(x.Goal.Rule,r,x.Value)));
        // The nearest places come first, and those they avoid come last.
        foreach (var near in routes.Where(r=>!known.ContainsKey(r.Place) && (!hazardActive || !AnyGlobalHazardActive()))
            .GroupBy(r=>(Avoided:society?.Avoid(id,r.Place,tick)==true,r.Distance,r.Preference)).OrderBy(g=>g.Key.Avoided))
        {
            // Several places can be equally near. Each search takes them in another order. Otherwise someone who
            // forgets before the next search sees the same few places every time.
            var route=near.Select(r=>Ways(r,m.Place,known,id,hazardActive).FirstOrDefault(way=>For(way).Goal!=null)).OfType<Route>()
                .MinBy(r=>SearchOrder(id,r.Place,For(r).Goal is var g && Searched(g) ? g.SearchedAt!.Value : tick));
            if (route==null) continue;
            var worth=Worth(route.Distance);
            var (first,value)=For(route);
            // One walk looks for all of them.
            return new(route,m.Goals.Select(g=>!Searched(g) && worth.Any(x=>x.Goal==g) ? g with { SearchedAt=tick } : g).ToArray(),
                new(tick,"search",first.Rule.GoalId,
                    Math.Min(Window(first.Rule,tick)+(first.Rule.End-first.Rule.Start),GoalHorizonEnd(first.Rule)),value),value);
        }
        return null;
    }

    // The ways in which they could keep this commitment now with this option, the one they like best first.
    private IEnumerable<Appointment> Chances(Mind m,Participant actor,ActorIdentity? identity,Dictionary<string,Sighting> known,List<Route>? routes,Option option,GoalState g,bool hazardActive,long hereHazardScore)
    {
        var (c,rule)=(g.Rule,AsPromised(m,actor,option.Rule));
        if (!Matches(c,rule.ActionId,option.Target.TargetId)) yield break;
        if (m.Directions?.Any(d=>d.Report.GoalId==c.GoalId && d.Report.Active &&
            d.Report.SiteId==option.Route.Place && AccessDenied(d.Report))==true) yield break;
        bool late=!Fits(g,tick,tick+option.Route.Distance+rule.Duration,identity);
        foreach (var route in Ways(option.Route,m.Place,known,m.Profile.ActorId,late ? CanHurry(m.Profile.ActorId) : hazardActive))
        {
            long finish=tick+route.Distance+rule.Duration;
            if (finish>MaxTick || !Fits(g,tick,finish,identity) || rule.Effects.Any(e=>e.Delta<0 &&
                Level(actor.Levels.First(l=>l.NeedId==e.NeedId),finish)+e.Delta<0)) continue;
            long arrival=finish-rule.Duration;
            long end=Math.Min(Window(c,tick)+(c.End-c.Start),GoalHorizonEnd(c));
            long bonus=c.Importance*100L+c.Urgency*100L/(1+end-finish);
            long value=Expected(m,option,Score(actor,rule,arrival,route.Distance,c.Family)+bonus-c.EstimatedCost);
            if (hazardActive && !HazardAllows(route,value,hereHazardScore)) continue;
            value=Math.Max(value,WorthTheWait(m,actor,rule,finish,identity,known,routes,hereHazardScore));
            // If it's worth nothing by the road they like best, they don't look at the others.
            if (value<=0) yield break;
            yield return Open(c,route,value);
        }
    }

    private Plan? Arbitrate(ref Mind m,Participant actor,IEnumerable<Option> options,Plan? ordinary,
        Dictionary<string,Sighting> known,bool hazardActive=false,long hereHazardScore=0,ActorIdentity? identity=null,
        Func<List<Appointment>>? later=null,List<Route>? routes=null,Promises? promised=null)
    {
        var mind=m;
        var goals=m.Goals!;
        // The first way to do it now that's worth more than that and costs nothing that comes first.
        (Appointment What,Option How)? Now(Option option,GoalState g,long more)
        {
            foreach (var now in Chances(mind,actor,identity,known,routes,option,g,hazardActive,hereHazardScore))
            {
                if (now.Value<=more) return null;
                if (!MayBegin(now,promised,known)) continue;
                // An open one leaves time for a later one that comes first, too.
                if (!KeepsAll(later?.Invoke(),now,promised,known) && !HelpsAtZero(actor,option.Rule.Effects)) continue;
                return (now,option with { Route=now.Route });
            }
            return null;
        }
        long need=ordinary?.Value??0;
        (Appointment What,Option How)? best=null, sooner=null;
        var all=options.ToArray(); Appointment[]? rest=null;
        foreach (var option in all)
            foreach (var g in goals) best=Now(option,g,best?.What.Value??need)??best;
        if (best is {} most)
            foreach (var g in goals.Where(g=>g.Rule.GoalId!=most.What.Rule.GoalId))
            {
                // If there's still time for it afterwards, here or somewhere else, it can wait.
                if (all.Any(o=>Chances(mind,actor,identity,known,routes,o,g,hazardActive,hereHazardScore).Any(now=>BeginsAfter(most.What,now,known)<=now.Latest))) continue;
                foreach (var option in all)
                    if (Now(option,g,sooner?.What.Value??need) is {} other && GoesFirst(other,most,actor,Rest,known)) sooner=other;
            }
        // Everything else they could do now, and what comes later.
        IEnumerable<Appointment> Rest() => rest??=[.. all.SelectMany(o=>goals.SelectMany(g=>Chances(mind,actor,identity,known,routes,o,g,hazardActive,hereHazardScore))).Concat(later?.Invoke()??[])];
        if ((sooner??best) is not {} chosen)
        {
            m=m with { Choice=new(tick,ordinary==null?"noFeasibleGoal":"need",Value:ordinary?.Own??ordinary?.Value) };
            return ordinary;
        }
        m=m with { Choice=new(tick,"commitment",chosen.What.Rule.GoalId,chosen.What.Latest+chosen.How.Rule.Duration,chosen.What.Value) };
        var plan=new Plan(best!.Value.How,best.Value.What.Value);
        return sooner is {} first ? new(first.How,plan.Value) { Own=first.What.Value,Best=plan } : plan;
    }
}
