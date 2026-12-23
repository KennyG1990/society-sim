namespace SocietySim.Hosting;

// A window authorizes a specific action. One completion can satisfy multiple relevant goals.
public sealed record Commitment(string ActorId, string GoalId, string Authority, long Revision, string ActionId,
    long Start, long End, int Importance, string? TargetId=null, int Period=0, int Urgency=0,
    int EstimatedCost=0, bool Interruptible=false, bool Active=true,string? ProposalId=null)
{
    public string? Family { get; init; }
    public long? Until { get; init; }
    public bool? ReleaseOnFulfillment { get; init; }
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
    // An older engine didn't save when it was revoked, so that one counts as the oldest.
    private static long? CommitmentOver(GoalState g) => g.Rule.ProposalId!=null ? null :
        !g.Rule.Active ? g.RevokedAt??-1 : g.Rule.Period==0 ? g.Rule.End : null;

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

    // A full agenda gives up the commitments that ended longest ago. Returns null if too few can go.
    // Any commitment keeps its action out of free choice, so the last one for an action goes only when no other can.
    private GoalState[]? MakeRoom(Mind m,GoalState[] goals,int needed,Commitment? coming=null)
    {
        static bool Covers(Commitment by,Commitment c) =>
            by.ActionId==c.ActionId && (by.TargetId==null || by.TargetId==c.TargetId);
        while (goals.Length+needed>32)
        {
            var oldest=goals.Where(g=>CommitmentOver(g)<tick && !CommitmentInUse(m,g))
                .OrderBy(g=>coming!=null && Covers(coming,g.Rule) || goals.Any(o=>o!=g && Covers(o.Rule,g.Rule)) ? 0 : 1)
                .ThenBy(CommitmentOver).ThenBy(g=>g.Rule.GoalId,StringComparer.Ordinal).FirstOrDefault();
            if (oldest==null) return null;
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
        if (!authorized && old==null && goals.Length>=32)
            goals=goals.Where(g=>g.Rule.ProposalId==null || IsGoalLiveForCap(g.Rule,tick)).ToArray();
        Require(NetworkTransit?.Invoke(c.ActorId) != true, "In-transit participant cannot accept local commitments.");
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
        if (old==null) goals=MakeRoom(m,goals,1,c) ?? throw new ArgumentException("Commitment limit reached.");
        var next=goals.Where(g=>g!=old).Append(new GoalState(c,old?.Fulfilled,m.Turns)
            {
                FulfilledAt=old?.FulfilledAt,
                RevokedAt=c.Active ? null : old is { Rule.Active:false } ? old.RevokedAt : tick
            })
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
        Require(m.Goals.Length is >0 and <=32 && m.Goals.Select(g=>g.Rule.GoalId).Distinct().Count()==m.Goals.Length,
            "Invalid saved agenda.");
        foreach (var g in m.Goals)
        {
            CheckGoal(g.Rule,m.Profile.ActorId);
            Require(g.IssuedTurn>=0 && g.IssuedTurn<=m.Turns,"Invalid commitment turn.");
            Require(g.RevokedAt==null || !g.Rule.Active && g.RevokedAt>=0 && g.RevokedAt<=tick,
                "Invalid commitment revocation.");
            if (g.SearchedAt is long search)
                Require(search>=g.Rule.Start && search<=tick && search<Window(g.Rule,search)+(g.Rule.End-g.Rule.Start) &&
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
        return m with { Goals=m.Goals.Select(g=>g.IssuedTurn<m.Turns && Matches(g.Rule,intent.ActionId,intent.TargetId) && Fits(g,started,tick,identity)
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
        if (known.Values.Any(s=>Serves(m,c,s,0))) return true;
        return m.Directions?.Any(d=>d.Report.GoalId==c.GoalId && d.Report.Active && d.CheckedAt==null &&
            tick<d.Report.Until && routes.Any(r=>r.Place==d.Report.SiteId))==true;
    }

    private bool Serves(Mind m,Commitment c,Sighting s,int available)
    {
        string resource=actions[c.ActionId].ResourceId;
        return s.Targets.Any(t=>t.ResourceId==resource && (c.TargetId==null || c.TargetId==t.TargetId) && t.Available>=available &&
            (s.SiteId==m.Place || SensorSightingDisproven?.Invoke(c.ActorId,t.TargetId,s.SiteId,s.Tick,tick)!=true));
    }

    private sealed record Appointment(Commitment Rule,Route Route,long Start,long Latest,long Value);

    // They have every need the action changes, and enough left at the end for what it costs.
    private bool HasStrengthFor(Participant actor,ActionRule rule,long finish) => rule.Effects.All(e=>
        actor.Levels.FirstOrDefault(l=>l.NeedId==e.NeedId) is {} level && (e.Delta>=0 || Level(level,finish)+e.Delta>=0));

    // The next commitment that opens later, is worth more than something else and has a place the actor remembers.
    // They can start it at Latest at the latest, and could do it as things are now.
    private Appointment? NextAppointment(Mind m,Participant actor,ActorIdentity identity,Dictionary<string,Sighting> known,
        List<Route> routes,long above)
    {
        Appointment? next=null;
        foreach (var g in m.Goals!)
        {
            var c=g.Rule;
            var rule=actions[c.ActionId];
            long start=Window(c,tick);
            if (start<=tick)
            {
                if (c.Period==0) continue;
                start+=c.Period;
            }
            if (!Fits(g,start,start+rule.Duration,identity) || rule.RequiredTag!=null && !identity.Tags.Contains(rule.RequiredTag)) continue;
            var route=routes.Where(r=>known.TryGetValue(r.Place,out var seen) && Serves(m,c,seen,rule.Units)).MinBy(r=>r.Distance);
            if (route==null) continue;
            long latest=Math.Min(start+(c.End-c.Start),GoalHorizonEnd(c))-rule.Duration, arrival=Math.Max(start,tick+route.Distance);
            if (arrival>latest || !HasStrengthFor(actor,rule,arrival+rule.Duration)) continue;
            long value=Score(actor,rule,arrival,route.Distance,c.Family)+c.Importance*100L+c.Urgency*100L/(1+latest-arrival)-c.EstimatedCost;
            if (value>above && (next==null || latest-route.Distance<next.Latest-next.Route.Distance)) next=new(c,route,start,latest,value);
        }
        return next;
    }

    // They can walk to the place, stay a while and still be on time from there. This counts the whole way, not just the first road.
    // Otherwise they would set off, see halfway that it's too far, turn back and set off again.
    private bool LeavesTimeFor(Appointment next,Route place,List<Route> fromNext,int stay=0) =>
        fromNext.FirstOrDefault(r=>r.Place==place.Place) is {} back && tick+(long)place.Distance+stay+back.Distance<=next.Latest;

    // The way there, a while there and the way back fit between two windows, however late they start work. If it doesn't, waiting is pointless:
    // it would never fit, and a need that only this place can help would stay low for good.
    private bool FitsBetween(Appointment next,Route place,List<Route> fromNext,int stay=0) => next.Rule.Period==0 ||
        fromNext.FirstOrDefault(r=>r.Place==place.Place) is {} way && 2L*way.Distance+stay+actions[next.Rule.ActionId].Duration<=next.Rule.Period;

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
        List<Route> routes,long best,bool hazardActive,long hereHazardScore)
    {
        if (m.Goals==null) return null;
        bool Searched(GoalState g) => g.SearchedAt>=Window(g.Rule,tick);
        var open=m.Goals.Where(g=>Fits(g,tick,tick+1,identity) && (!Searched(g) || tick-g.SearchedAt<World.Retention) &&
            !KnowsPlaceFor(m,g.Rule,known,routes)).ToArray();
        if (open.Length==0) return null;
        string id=m.Profile.ActorId;
        var route=NextExplorableRoute(id,routes,known,hazardActive);
        if (route==null) return null;
        long arrival=tick+route.Distance;
        long Value(GoalState g)
        {
            var c=g.Rule;
            var rule=actions[c.ActionId];
            if (rule.RequiredTag!=null && !identity.Tags.Contains(rule.RequiredTag) ||
                rule.Effects.Any(e=>!actor.Levels.Any(l=>l.NeedId==e.NeedId))) return 0;
            long finish=arrival+rule.Duration, window=Window(c,tick), urgent=0;
            bool today=false;
            if (finish<=MaxTick && Fits(g,tick,finish,identity) && HasStrengthFor(actor,rule,finish))
            {
                today=true;
                urgent=c.Urgency*100L/(1+Math.Min(window+(c.End-c.Start),GoalHorizonEnd(c))-finish);
            }
            // Too late for this window. It still helps if they remember the place when the next one opens. But
            // it can wait, so they only do it if there's nothing else to do.
            else if (c.Period==0 || window+c.Period>=GoalHorizonEnd(c) || window+c.Period-arrival>=World.Retention) return 0;
            long value=Score(actor,rule,arrival,route.Distance,c.Family)+c.Importance*100L+urgent-c.EstimatedCost;
            return today ? value : Math.Min(value,1);
        }
        var worth=open.Select(g=>(Goal:g,Value:Value(g))).Where(x=>x.Value>0)
            .OrderByDescending(x=>x.Value).ThenBy(x=>x.Goal.Rule.GoalId,StringComparer.Ordinal).ToArray();
        if (worth.Length==0 || worth[0].Value<=best ||
            hazardActive && !HazardAllows(route.Place,worth[0].Value,known,hereHazardScore)) return null;
        var later=NextAppointment(m,actor,identity,known,routes,worth[0].Value);
        var first=worth[0].Goal;
        // Several places can be equally near. Each search takes them in another order. Otherwise someone who
        // forgets before the next search sees the same few places every time.
        long began=Searched(first) ? first.SearchedAt!.Value : tick;
        bool shunned=society?.Avoid(id,route.Place,tick)==true;
        // They also go no farther than they can come back from in time for something that is worth more. Equally near
        // places can be on the way there or in the other direction, so each one is checked.
        var fromLater=later==null ? null : WeightedRoutes(later.Route.Place,known,null,id);
        route=routes.Where(r=>r.Distance==route.Distance && r.Preference==route.Preference && !known.ContainsKey(r.Place) &&
                (society?.Avoid(id,r.Place,tick)==true)==shunned && (!hazardActive || SafeToExplore(r.Place,known)) &&
                (later==null || LeavesTimeFor(later,r,fromLater!)))
            .MinBy(r=>SearchOrder(id,r.Place,began));
        if (route==null) return null;
        // One walk looks for all of them.
        return new(route,m.Goals.Select(g=>!Searched(g) && worth.Any(x=>x.Goal==g) ? g with { SearchedAt=tick } : g).ToArray(),
            new(tick,"search",first.Rule.GoalId,
                Math.Min(Window(first.Rule,tick)+(first.Rule.End-first.Rule.Start),GoalHorizonEnd(first.Rule)),worth[0].Value),
            worth[0].Value);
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
                    fastest??=WeightedRoutes(m.Place,known,null,m.Profile.ActorId);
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
