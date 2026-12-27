namespace SocietySim.Hosting;

// Contact evidence and delivery belong to the adapter. Only HelpIntent may cross to a listener.
public sealed record HelpContact(string ActorId,string Outcome,bool Permitted)
{
    public long? IdentityRevision { get; init; }
}
public sealed record HelpPolicy(string ActorId,long Revision,long Tick,long Until,string NeedId,int Below,
    int Delay,string Outcome,HelpContact[] Contacts,int MinimumTrust=50,string? GoalId=null,bool Active=true);
public sealed record HelpQuery(string ActorId);
public sealed record HelpIntent(string ActorId,string EpisodeId,long Revision,string Recipient,string Reason,
    int Urgency,string Outcome,string Evidence);
public sealed record HelpReceipt(string ActorId,string EpisodeId,long Revision,string Recipient,long Tick,string Result);
public sealed record HelpState(HelpPolicy Policy,string State,string Proof,long? Since=null,
    string? EpisodeId=null,HelpIntent? Signal=null,HelpReceipt? Receipt=null,long Sequence=0);
public sealed record HelpConcern(string ActorId,string ConcernId,long Revision,long Tick,long Until,
    int Delay,string Outcome,HelpContact[] Contacts,int MinimumTrust=50,string? NeedId=null,
    int? Below=null,string? GoalId=null,string? OrderId=null,int Cooldown=0,bool Active=true)
{
    public string[]? Blockers { get; init; }
}
public sealed record HelpConcernState(HelpConcern Policy,string State,string Proof,long? Since=null,
    string? EpisodeId=null,HelpIntent? Signal=null,HelpReceipt? Receipt=null,long Sequence=0,
    long? CooldownUntil=null);

public sealed partial class EngineSession
{
    public bool SetHelpPolicy(HelpPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        CheckForkMutation(policy.Tick);
        return RecordApplied(Decisions.SetHelp(policy), policy.Tick, "behavior", "helpPolicy",
            actorId: policy.ActorId, subjectId: policy.NeedId, referenceId: policy.Outcome);
    }
    public bool SetHelpConcern(HelpConcern concern)
    {
        ArgumentNullException.ThrowIfNull(concern);
        CheckForkMutation(concern.Tick);
        return RecordApplied(Decisions.SetHelpConcern(concern), concern.Tick, "behavior", "helpConcern",
            actorId: concern.ActorId, subjectId: concern.NeedId ?? concern.OrderId ?? concern.GoalId,
            referenceId: concern.ConcernId);
    }
    public HelpIntent? ReadHelpIntent(HelpQuery query) => Decisions.HelpFor(query.ActorId,identities!);
    public bool RespondHelp(HelpReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        CheckForkMutation(receipt.Tick);
        return RecordApplied(Decisions.ReportHelp(receipt,identities!), receipt.Tick, "behavior", "helpReceipt",
            actorId: receipt.ActorId, otherActorId: receipt.Recipient, subjectId: receipt.Result, referenceId: receipt.EpisodeId);
    }
}

internal sealed partial class Behavior
{
    internal bool ParkedRelationships { get; set; }
    private static HelpPolicy CopyHelp(HelpPolicy p) => p with { Contacts=[..p.Contacts] };
    private static HelpConcern CopyConcern(HelpConcern c) =>
        c with { Contacts=[..c.Contacts], Blockers=c.Blockers?.ToArray() };
    private static HelpConcernState CopyConcernState(HelpConcernState h) =>
        h with { Policy=CopyConcern(h.Policy) };
    private HelpState SealHelp(HelpState h) => h with { Proof=Hash(new { world,help=h with { Proof="" } }) };
    private HelpConcernState SealConcern(HelpConcernState h) =>
        h with { Proof=Hash(new { world,concern=h with { Proof="" } }) };

    private void CheckContacts(string actorId,HelpContact[] contacts,string errorMessage)
    {
        Require(contacts is { Length:<=16 } &&
            contacts.All(c=>c!=null && c.ActorId!=actorId && ModuleCatalog.ValidId(c.ActorId)
                && (c.IdentityRevision is >0 || c.IdentityRevision==null && minds.ContainsKey(c.ActorId))
                && ModuleCatalog.ValidId(c.Outcome)) &&
            contacts.Select(c=>c.ActorId).Distinct().Count()==contacts.Length, errorMessage);
    }

    private void CheckPolicy(Mind m,HelpPolicy p)
    {
        ModuleCatalog.CheckId(p.Outcome,"outcome");
        Require(p.ActorId==m.Profile.ActorId && p.Revision>0 && p.Tick>=0 && p.Tick<=tick &&
            p.Until>p.Tick && p.Until<=MaxTick && p.Delay is >=1 and <=10000 &&
            p.MinimumTrust is >=0 and <=100 && actors[p.ActorId].Levels.Any(l=>l.NeedId==p.NeedId) &&
            p.Below>0 && p.Below<=needs[p.NeedId].Capacity,"Invalid help policy.");
        CheckContacts(p.ActorId,p.Contacts,"Invalid help policy.");
        if (p.GoalId!=null) ModuleCatalog.CheckId(p.GoalId,"goal");
    }

    private void CheckConcern(Mind m,HelpConcern c)
    {
        ModuleCatalog.CheckId(c.ConcernId,"concern");
        ModuleCatalog.CheckId(c.Outcome,"outcome");
        Require(c.ActorId==m.Profile.ActorId && c.Revision>0 && c.Tick>=0 && c.Tick<=tick &&
            c.Until>c.Tick && c.Until<=MaxTick && c.Delay is >=1 and <=10000 &&
            c.Cooldown is >=0 and <=10000 && c.MinimumTrust is >=0 and <=100,"Invalid help concern.");
        CheckContacts(c.ActorId,c.Contacts,"Invalid help concern.");
        if (c.NeedId!=null)
        {
            Require(c.OrderId==null && c.Blockers==null &&
                actors[c.ActorId].Levels.Any(l=>l.NeedId==c.NeedId) &&
                c.Below is int below && below>0 && below<=needs[c.NeedId].Capacity,"Invalid help concern.");
            if (c.GoalId!=null) ModuleCatalog.CheckId(c.GoalId,"goal");
        }
        else if (c.GoalId!=null)
        {
            Require(c.Below==null && c.OrderId==null && c.Blockers==null,"Invalid help concern.");
            ModuleCatalog.CheckId(c.GoalId,"goal");
        }
        else if (c.OrderId!=null)
        {
            Require(c.Below==null,"Invalid help concern.");
            ModuleCatalog.CheckId(c.OrderId,"order");
            Require(batches.ContainsKey(c.OrderId),"Unknown order for help concern.");
            if (c.Blockers!=null)
                Require(c.Blockers.Length is >0 and <=16 && c.Blockers.All(ModuleCatalog.ValidId) &&
                    c.Blockers.Distinct(StringComparer.Ordinal).Count()==c.Blockers.Length,"Invalid help concern.");
        }
        else Require(false,"Invalid help concern.");
    }

    internal bool SetHelp(HelpPolicy p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var m=minds[p.ActorId];
        CheckPolicy(m,p);
        Require(m.HelpConcerns==null,"Use setHelpConcern or setHelpPolicy exclusively per actor.");
        var h=m.Help;
        if (h!=null && Hash(h.Policy)==Hash(p)) return false;
        Require(NetworkTransit?.Invoke(p.ActorId) != true, "In-transit participant cannot modify local help policy.");
        Require(!p.Active || p.Contacts.All(c=>c.IdentityRevision is not long rev || External(c.ActorId,rev)),
            "External contact needs a bound unscheduled identity.");
        Require(m.RetiredAt==null && p.Tick==tick && p.Revision-1==(h?.Policy.Revision??0) &&
            (!p.Active || DutyWatchActive(m,p.GoalId,tick)),
            "Expected current time, next policy revision and a personal duty.");
        // A contact refresh cannot start a new episode or replay a delivered message.
        bool same=h!=null && h.Policy.Active && tick<h.Policy.Until && p.Active &&
            p.NeedId==h.Policy.NeedId && p.Below==h.Policy.Below && p.Outcome==h.Policy.Outcome &&
            p.GoalId==h.Policy.GoalId;
        var next=same && h!.State is "delivered" or "acknowledged"
            ? h with { Policy=CopyHelp(p) }
            : new HelpState(CopyHelp(p),p.Active?"watching":"withdrawn","",
                same?h!.Since:null,same?h!.EpisodeId:null,Sequence:h?.Sequence??0);
        WakeDecision(m,m with { Help=SealHelp(next) });
        return true;
    }

    internal bool SetHelpConcern(HelpConcern c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var m=minds[c.ActorId];
        CheckConcern(m,c);
        Require(m.Help==null,"Use setHelpConcern or setHelpPolicy exclusively per actor.");
        var list=m.HelpConcerns??[];
        var existing=list.FirstOrDefault(x=>x.Policy.ConcernId==c.ConcernId);
        if (existing!=null && Hash(existing.Policy)==Hash(c)) return false;
        Require(NetworkTransit?.Invoke(c.ActorId)!=true,"In-transit participant cannot modify local help policy.");
        Require(!c.Active || c.Contacts.All(ct=>ct.IdentityRevision is not long rev || External(ct.ActorId,rev)),
            "External contact needs a bound unscheduled identity.");
        Require(m.RetiredAt==null && c.Tick==tick && c.Revision-1==(existing?.Policy.Revision??0) &&
            (!c.Active || ConcernSubjectActive(m,c)),
            "Expected current time, next concern revision and an active subject.");
        if (existing==null) ConcernLimit.Require(list.Length,c.ActorId);
        bool same=existing!=null && existing.Policy.Active && tick<existing.Policy.Until && c.Active &&
            SameConcernSubject(existing.Policy,c);
        HelpConcernState next;
        if (same && existing!.State is "delivered" or "acknowledged")
        {
            long? nextCd=existing.State=="acknowledged" && existing.CooldownUntil is long prevCd && c.Cooldown>0
                ? (existing.Receipt is {} rec ? Math.Min(MaxTick,Math.Min(prevCd,rec.Tick+c.Cooldown)) : prevCd)
                : null;
            next=existing with { Policy=CopyConcern(c), CooldownUntil=nextCd };
        }
        else if (same && existing!.State is "watching" or "busy" or "noListener" or "pending" or "declined" or "deferred")
        {
            next=new HelpConcernState(CopyConcern(c),"watching","",existing.Since,existing.EpisodeId,
                Signal:null,Receipt:null,Sequence:existing.Sequence,CooldownUntil:null);
        }
        else
        {
            next=new HelpConcernState(CopyConcern(c),c.Active?"watching":"withdrawn","",
                null,null,Signal:null,Receipt:null,Sequence:existing?.Sequence??0,CooldownUntil:null);
        }
        var updatedList=list.Where(x=>x!=existing).Append(SealConcern(next))
            .OrderBy(x=>x.Policy.ConcernId,StringComparer.Ordinal).ToArray();
        var updated=m with { HelpConcerns=updatedList };
        WakeDecision(m,updated);
        updated=minds[c.ActorId];
        WakeSustainedActor(c.ActorId);
        if (discretionaryActors.Count>0 && IsRunningDiscretionaryAction(updated) &&
            HasUrgentNeedOrWatch(updated,actors[c.ActorId],tick))
            TryPreemptDiscretionaryStep(updated,"need");
        return true;
    }

    private int Measured(string actorId,string needId) =>
        Level(actorId,actors[actorId].Levels.Single(l=>l.NeedId==needId),tick);

    private bool DutyActive(Mind m,string? goalId)
    {
        if (goalId==null) return true;
        var g=m.Goals?.FirstOrDefault(x=>x.Rule.GoalId==goalId && x.Rule.Active);
        if (g==null || g.FulfilledAt!=null) return false;
        if (g.Rule.ProposalId is string pid && agreements.TryGetValue(pid,out var ag))
            return !IsAgreementTerminatedAt(ag,tick);
        return true;
    }

    private bool DutyWatchActive(Mind m,string? goalId,long atTick)
    {
        if (goalId==null) return true;
        var g=m.Goals?.FirstOrDefault(x=>x.Rule.GoalId==goalId && x.Rule.Active);
        if (g==null) return false;
        if (g.FulfilledAt is long relAt && atTick>=relAt) return false;
        if (g.Rule.ProposalId is string pid && agreements.TryGetValue(pid,out var ag))
        {
            if (IsAgreementTerminatedAt(ag,atTick)) return false;
            if (g.Rule.Until!=null && atTick>=AgreementEffectiveEnd(ag)) return false;
        }
        return true;
    }

    private long DutyWatchExpiry(Mind m,string? goalId,long policyUntil)
    {
        if (goalId!=null && m.Goals?.FirstOrDefault(x=>x.Rule.GoalId==goalId && x.Rule.Active) is { } g)
        {
            if (g.FulfilledAt is long relAt) policyUntil=Math.Min(policyUntil,relAt);
            if (g.Rule.ProposalId is string pid && g.Rule.Until!=null &&
                agreements.TryGetValue(pid,out var ag))
                return Math.Min(policyUntil,AgreementEffectiveEnd(ag));
        }
        return policyUntil;
    }

    private bool OrderConcernActive(Mind m,string? orderId) => orderId==null ||
        (batches.TryGetValue(orderId,out var b) && b.Unclaimed!=true && b.Holder==m.Profile.ActorId &&
         carrying.GetValueOrDefault(m.Profile.ActorId)==orderId && b.Returned==null && b.Last?.Kind!="delivered");

    private bool ConcernSubjectActive(Mind m,HelpConcern c) =>
        (c.NeedId!=null ? DutyWatchActive(m,c.GoalId,tick) : DutyActive(m,c.GoalId)) && OrderConcernActive(m,c.OrderId);

    private static bool SameConcernSubject(HelpConcern a,HelpConcern b) =>
        a.NeedId==b.NeedId && a.Below==b.Below && a.GoalId==b.GoalId &&
        a.OrderId==b.OrderId && a.Outcome==b.Outcome &&
        (a.Blockers==null ? b.Blockers==null : b.Blockers!=null &&
            a.Blockers.Order(StringComparer.Ordinal).SequenceEqual(b.Blockers.Order(StringComparer.Ordinal),StringComparer.Ordinal));

    private static object ConcernSubjectKey(HelpConcern p) => p.NeedId!=null
        ? new { p.NeedId, p.Below, p.GoalId, p.Outcome }
        : p.GoalId!=null
            ? new { p.GoalId, p.Outcome }
            : new { p.OrderId, p.Outcome, Blockers = p.Blockers?.Order(StringComparer.Ordinal).ToArray() };

    internal int WatchBelow(Mind m,string needId,long atTick)
    {
        int below=0;
        if (m.Help is { Policy: { Active: true } hp } && atTick<hp.Until &&
            hp.NeedId==needId && DutyWatchActive(m,hp.GoalId,atTick))
            below=hp.Below;
        if (m.HelpConcerns!=null)
        {
            foreach (var h in m.HelpConcerns)
            {
                var p=h.Policy;
                if (p.Active && atTick<p.Until && p.NeedId==needId &&
                    p.Below is int b && DutyWatchActive(m,p.GoalId,atTick) && b>below)
                    below=b;
            }
        }
        return below;
    }

    internal bool HasActiveNeedWatchBelow(Mind m,Participant actor,long atTick)
    {
        if (m.Help==null && m.HelpConcerns==null) return false;
        foreach (var l in actor.Levels)
        {
            int below=WatchBelow(m,l.NeedId,atTick);
            if (below>0 && Level(m.Profile.ActorId,l,atTick)<below) return true;
        }
        return false;
    }

    internal long WatchCrossingTick(Mind m,LevelState l,int baseCutoff,long minTick,long maxTick)
    {
        int w=WatchBelow(m,l.NeedId,minTick);
        int cutoff=w>baseCutoff ? w : baseCutoff;
        if (Level(m.Profile.ActorId,l,minTick)<cutoff) return minTick;
        if (cutoff<=0 || !HasNeedDecay(m.Profile.ActorId,l.NeedId)) return long.MaxValue;
        long dt=TicksUntilLevelAtMost(m.Profile.ActorId,l,minTick,cutoff-1);
        long bounded=dt>=long.MaxValue-minTick ? long.MaxValue : minTick+dt;
        if (w>baseCutoff)
        {
            long earliestExpiry=long.MaxValue;
            if (m.Help is { Policy: { Active: true } hp } && minTick<hp.Until && hp.NeedId==l.NeedId &&
                hp.Below==w && DutyWatchActive(m,hp.GoalId,minTick))
                earliestExpiry=Math.Min(earliestExpiry,DutyWatchExpiry(m,hp.GoalId,hp.Until));
            if (m.HelpConcerns!=null)
            {
                foreach (var h in m.HelpConcerns)
                {
                    var p=h.Policy;
                    if (p.Active && minTick<p.Until && p.NeedId==l.NeedId && p.Below==w && DutyWatchActive(m,p.GoalId,minTick))
                        earliestExpiry=Math.Min(earliestExpiry,DutyWatchExpiry(m,p.GoalId,p.Until));
                }
            }
            if (bounded>=earliestExpiry && earliestExpiry<=maxTick)
            {
                long nextRecalc=WatchCrossingTick(m,l,baseCutoff,earliestExpiry,maxTick);
                return nextRecalc;
            }
        }
        return bounded<=maxTick ? bounded : long.MaxValue;
    }

    private bool Available(Mind m) => m.Step==null && m.RetiredAt==null && !HasSustainedOccupancy(m.Profile.ActorId) &&
        m.BusyAt!=tick && society?.Attending(m.Profile.ActorId,tick)!=true && NetworkTransit?.Invoke(m.Profile.ActorId)!=true;

    private int Trust(string actorId,string other) => society?.Preference(actorId,other,tick)??50;
    private bool Listener(Mind m,string actorId,string outcome,int minTrust,HelpContact c) =>
        !ParkedRelationships && c.Permitted && c.Outcome==outcome && Trust(actorId,c.ActorId)>=minTrust &&
        (c.IdentityRevision is long rev ? CanReach(m,c,rev) :
            minds.TryGetValue(c.ActorId,out var peer) && peer.Place==m.Place && Available(peer));

    private Mind CheckRelief(Mind m,ActorIdentities? directory=null)
    {
        if (m.Help is {} h)
        {
            var p=h.Policy;
            if (h.State is "withdrawn" or "expired" or "resolved") return m;
            string? end=!DutyWatchActive(m,p.GoalId,tick) ? "withdrawn" : tick>=p.Until ? "expired" :
                h.Since!=null && Measured(p.ActorId,p.NeedId)>=p.Below ? "resolved" : null;
            return end==null ? m : m with { Help=SealHelp(h with { State=end,Since=null,Signal=null }) };
        }
        if (m.HelpConcerns is not {} concerns) return m;
        HelpConcernState[]? updated=null;
        for (int i=0;i<concerns.Length;i++)
        {
            var c=concerns[i];
            if (c.State is "withdrawn" or "expired" or "resolved") continue;
            var p=c.Policy;
            string? end=null;
            if (!p.Active) end="withdrawn";
            else if (p.GoalId!=null && !(p.NeedId!=null ? DutyWatchActive(m,p.GoalId,tick) : DutyActive(m,p.GoalId))) end="withdrawn";
            else if (p.OrderId!=null)
            {
                var b=batches[p.OrderId];
                if (b.Returned!=null || b.Last?.Kind=="delivered") end="resolved";
                else if (!OrderConcernActive(m,p.OrderId)) end="withdrawn";
                else if (tick>=p.Until) end="expired";
                else if (c.Since!=null && directory!=null && !IsConcernTriggered(m,p,directory,out _,out _))
                    end="resolved";
            }
            else if (tick>=p.Until) end="expired";
            else if (p.NeedId!=null && c.Since!=null && Measured(p.ActorId,p.NeedId)>=p.Below!.Value) end="resolved";
            else if (p.NeedId==null && p.GoalId!=null && c.Since!=null && !Missed(m,p.GoalId,directory)) end="resolved";
            if (end!=null)
                (updated??=[..concerns])[i]=SealConcern(c with { State=end,Since=null,Signal=null,CooldownUntil=null });
        }
        return updated==null ? m : m with { HelpConcerns=updated };
    }

    private bool TryLastEndedGoalWindow(Commitment c, long effectiveTick, out long lastStart, out long lastEnd)
    {
        lastStart = 0;
        lastEnd = 0;
        long dur = c.End - c.Start;
        long horizon = GoalHorizonEnd(c);
        if (c.Period == 0)
        {
            long clippedEnd = Math.Min(c.End, horizon);
            if (effectiveTick < clippedEnd || clippedEnd - c.Start < actions[c.ActionId].Duration) return false;
            lastStart = c.Start;
            lastEnd = clippedEnd;
            return true;
        }
        long fullK = effectiveTick < c.End ? -1 : (effectiveTick - c.End) / c.Period;
        if (effectiveTick >= horizon)
        {
            long clipK = horizon <= c.Start ? -1 : (horizon - 1 - c.Start) / c.Period;
            if (clipK > fullK)
            {
                long clipStart = c.Start + clipK * c.Period;
                long clipEnd = Math.Min(clipStart + dur, horizon);
                if (clipEnd - clipStart >= actions[c.ActionId].Duration)
                {
                    lastStart = clipStart;
                    lastEnd = clipEnd;
                    return true;
                }
            }
        }
        if (fullK < 0) return false;
        lastStart = c.Start + fullK * c.Period;
        lastEnd = c.End + fullK * c.Period;
        return lastEnd <= horizon && lastEnd - lastStart >= actions[c.ActionId].Duration;
    }

    private bool Missed(Mind m,string? goalId,ActorIdentities? directory=null)
    {
        if (goalId==null || m.Goals?.FirstOrDefault(x=>x.Rule.GoalId==goalId) is not {} g ||
            !g.Rule.Active) return false;
        var c=g.Rule;
        long effectiveTick=Math.Min(tick,GoalHorizonEnd(c));
        if (!TryLastEndedGoalWindow(c,effectiveTick,out long lastStart,out long lastEnd)) return false;
        var identity=directory?.Resolve(new(ActorId:m.Profile.ActorId));
        if (c.ProposalId!=null && (!agreements.TryGetValue(c.ProposalId,out var ag) ||
            IsAgreementTerminatedAt(ag,tick) || !IsAgreementLive(ag,lastEnd-1,identity)))
            return false;
        return g.Fulfilled==null || g.Fulfilled<lastStart;
    }

    private sealed record HelpCandidate(int Index,HelpContact Listener,int ListenerTrust,string Reason,int Urgency,
        long WaitDuration,string? Blocker,bool SwitchedRecipient=false);

    private Mind ConsiderHelp(Mind m,ActorIdentities directory)
    {
        if (m.Help!=null) return ConsiderLegacyHelp(m,directory);
        if (m.HelpConcerns==null) return m;
        m=CheckRelief(m,directory);
        var arr=m.HelpConcerns!.ToArray();
        bool changed=false;
        var candidates=new List<HelpCandidate>(arr.Length);
        int currentPending=-1;
        string? pendingFallbackState=null;
        bool needNextTick=false;
        long nextCooldownWake=long.MaxValue;

        for (int i=0;i<arr.Length;i++)
        {
            var h=arr[i];
            var p=h.Policy;
            if (h.State is "withdrawn" or "expired") continue;
            if (h.State=="delivered") continue;
            if (h.State is "acknowledged" or "declined" or "deferred")
            {
                if (h.CooldownUntil is not long cd) continue;
                if (tick<cd)
                {
                    nextCooldownWake=Math.Min(nextCooldownWake,cd);
                    continue;
                }
                if (!IsConcernTriggered(m,p,directory,out _,out _))
                {
                    arr[i]=SealConcern(h with { State="resolved",Since=null,Signal=null,CooldownUntil=null });
                    changed=true;
                    continue;
                }
                long nextSeq=checked(h.Sequence+1);
                string ep=Hash(new { world,p.ActorId,p.ConcernId,Subject=ConcernSubjectKey(p),seq=nextSeq,tick });
                h=SealConcern(h with { State="watching",Since=h.Since??tick,EpisodeId=ep,
                    Signal=null,Receipt=null,Sequence=nextSeq,CooldownUntil=null });
                arr[i]=h;
                changed=true;
            }
            if (!p.Active || tick>=p.Until || !ConcernSubjectActive(m,p)) continue;
            if (!IsConcernTriggered(m,p,directory,out var blocker,out var shortages))
            {
                if (h.State!="resolved" && (h.State is not "watching" || h.Signal!=null))
                {
                    arr[i]=SealConcern(h with { State="watching",Since=null,Signal=null });
                    changed=true;
                }
                continue;
            }
            if (h.Since==null)
            {
                long seq=checked(h.Sequence+1);
                string ep=Hash(new { world,p.ActorId,p.ConcernId,Subject=ConcernSubjectKey(p),seq,tick });
                h=SealConcern(h with { State="watching",Since=tick,EpisodeId=ep,
                    Signal=null,Receipt=null,CooldownUntil=null,Sequence=seq });
                arr[i]=h;
                changed=true;
            }
            if (h.Signal!=null) currentPending=i;
            bool selfRemedy=HasSelfRemedy(m,p,directory,blocker,shortages);
            bool early=tick-h.Since!.Value<p.Delay;
            bool occupied=!Available(m) || Coordinator?.ReceivedAid(p.ActorId,tick)==true;
            bool switched=false;
            HelpContact? listener=null;
            if (h.Signal!=null)
            {
                listener=p.Contacts.FirstOrDefault(c=>c.ActorId==h.Signal.Recipient &&
                    Listener(m,p.ActorId,p.Outcome,p.MinimumTrust,c));
                if (listener==null)
                {
                    listener=p.Contacts.Where(c=>Listener(m,p.ActorId,p.Outcome,p.MinimumTrust,c))
                        .OrderByDescending(c=>Trust(p.ActorId,c.ActorId))
                        .ThenBy(c=>c.ActorId,StringComparer.Ordinal).FirstOrDefault();
                    switched=listener!=null;
                }
            }
            else
            {
                listener=p.Contacts.Where(c=>Listener(m,p.ActorId,p.Outcome,p.MinimumTrust,c))
                    .OrderByDescending(c=>Trust(p.ActorId,c.ActorId))
                    .ThenBy(c=>c.ActorId,StringComparer.Ordinal).FirstOrDefault();
            }
            if (early || selfRemedy || occupied || listener==null)
            {
                needNextTick=true;
                string nonState=early || selfRemedy ? "watching" : occupied ? "busy" : "noListener";
                if (h.Signal!=null)
                {
                    pendingFallbackState=nonState;
                }
                else if (h.State!=nonState)
                {
                    arr[i]=SealConcern(h with { State=nonState,Signal=null });
                    changed=true;
                }
                continue;
            }
            var (reason,urgency)=ComputeConcernUrgency(m,p,blocker,directory);
            int lTrust=Trust(p.ActorId,listener.ActorId);
            candidates.Add(new(i,listener,lTrust,reason,urgency,tick-h.Since.Value,blocker,switched));
        }

        if (candidates.Count>0)
        {
            var winner=candidates
                .OrderByDescending(c=>c.Urgency)
                .ThenByDescending(c=>c.ListenerTrust)
                .ThenByDescending(c=>c.WaitDuration)
                .ThenBy(c=>c.Reason switch { "need"=>0,"missedDuty"=>1,_=>2 })
                .ThenBy(c=>arr[c.Index].Policy.ConcernId,StringComparer.Ordinal)
                .First();
            if (candidates.Count>1) needNextTick=true;
            foreach (var cand in candidates)
            {
                if (cand.Index==winner.Index || cand.Index==currentPending) continue;
                var nonWin=arr[cand.Index];
                if (nonWin.State!="watching" || nonWin.Signal!=null)
                {
                    arr[cand.Index]=SealConcern(nonWin with { State="watching",Signal=null });
                    changed=true;
                }
            }
            if (currentPending>=0 && currentPending!=winner.Index)
            {
                var oldPending=arr[currentPending];
                long demoteSeq=checked(oldPending.Sequence+1);
                string demoteEp=Hash(new { world,oldPending.Policy.ActorId,oldPending.Policy.ConcernId,
                    Subject=ConcernSubjectKey(oldPending.Policy),seq=demoteSeq,tick });
                arr[currentPending]=SealConcern(oldPending with { State=pendingFallbackState??"watching",
                    EpisodeId=demoteEp,Signal=null,Sequence=demoteSeq });
                changed=true;
            }
            var winState=arr[winner.Index];
            bool staleReason=winState.Signal!=null && winState.Signal.Reason=="missedDuty" && winner.Reason!="missedDuty";
            if (winState.State!="pending" || winState.Signal==null || winner.SwitchedRecipient || staleReason)
            {
                if (winner.SwitchedRecipient || staleReason)
                {
                    long nextSeq=checked(winState.Sequence+1);
                    string freshEp=Hash(new { world,winState.Policy.ActorId,winState.Policy.ConcernId,
                        Subject=ConcernSubjectKey(winState.Policy),seq=nextSeq,tick });
                    winState=winState with { Sequence=nextSeq,EpisodeId=freshEp };
                }
                var wp=winState.Policy;
                string evidence=Hash(new { world,winState.EpisodeId,wp.ConcernId,wp.Revision,m.Turns,tick,
                    m.LastResult,m.Choice,winner.Blocker });
                var signal=new HelpIntent(wp.ActorId,winState.EpisodeId!,wp.Revision,winner.Listener.ActorId,
                    winner.Reason,winner.Urgency,wp.Outcome,evidence);
                arr[winner.Index]=SealConcern(winState with { State="pending",Signal=signal });
                changed=true;
            }
        }

        if (changed) m=m with { HelpConcerns=arr };
        long minDue=long.MaxValue;
        if (needNextTick) minDue=tick+1;
        if (nextCooldownWake<long.MaxValue) minDue=Math.Min(minDue,nextCooldownWake);
        if (m.Step==null && !HasSustainedOccupancy(m.Profile.ActorId) && minDue<long.MaxValue && m.Due>minDue)
            m=m with { Due=minDue,Priority=Urgency(m.Profile,minDue) };
        return m;
    }

    private Mind ConsiderLegacyHelp(Mind m,ActorIdentities? directory=null)
    {
        m=CheckRelief(m,directory);
        var h=m.Help!;
        var p=h.Policy;
        if (!p.Active || !DutyWatchActive(m,p.GoalId,tick) || tick>=p.Until || Measured(p.ActorId,p.NeedId)>=p.Below ||
            h.State is "delivered" or "acknowledged" or "declined" or "deferred") return m;
        if (h.Since==null)
        {
            long seq=checked(h.Sequence+1);
            h=new(p,"watching","",tick,Hash(new { world,p.ActorId,p.NeedId,seq,tick }),Sequence:seq);
        }
        // Hold one offer through a temporary interruption. Only its original recipient can receive it.
        if (h.Signal!=null) return m;
        var listener=p.Contacts.Where(c=>Listener(m,p.ActorId,p.Outcome,p.MinimumTrust,c))
            .OrderByDescending(c=>Trust(p.ActorId,c.ActorId))
            .ThenBy(c=>c.ActorId,StringComparer.Ordinal).FirstOrDefault();
        bool early=tick-h.Since!.Value<p.Delay;
        bool occupied=!Available(m) || Coordinator?.ReceivedAid(p.ActorId,tick)==true;
        if (early || occupied || listener==null)
        {
            string state=early ? "watching" : occupied ? "busy" : "noListener";
            if (m.Step==null && !HasSustainedOccupancy(m.Profile.ActorId) && m.Due>tick+1)
                m=m with { Due=tick+1,Priority=Urgency(m.Profile,tick+1) };
            return m with { Help=SealHelp(h with { State=state,Signal=null }) };
        }
        string reason=Missed(m,p.GoalId,directory) ? "missedDuty" : "need";
        int urgency=Math.Max(1,100*(p.Below-Measured(p.ActorId,p.NeedId))/p.Below);
        string evidence=Hash(new { world,h.EpisodeId,p.Revision,m.Turns,tick,m.LastResult,m.Choice });
        var signal=new HelpIntent(p.ActorId,h.EpisodeId!,p.Revision,listener.ActorId,reason,urgency,p.Outcome,evidence);
        return m with { Help=SealHelp(h with { State="pending",Signal=signal }) };
    }

    // Recheck only what the actor could use here, even if stock changed between wake and delivery.
    // Do not persist a sighting, run another decision, or search other sites on a host poll.
    private bool LocalRemedy(Mind m,string actorId,string needId,ActorIdentities directory)
    {
        var actor=actors[actorId];
        var identity=directory.Resolve(new(ActorId:actorId))!;
        var local=Look(m).Sightings[^1];
        var known=new Dictionary<string,Sighting> { [m.Place]=local };
        var options=Options(m,identity,known,[new(m.Place,m.Place,0)],true)
            .Where(o=>o.Rule.Effects.Any(e=>e.NeedId==needId && e.Delta>0)).ToArray();
        if (options.Length==0) return false;
        if (m.Goals!=null && Arbitrate(ref m,actor,options,null,known,identity:identity)!=null) return true;
        return options.Any(o=>(o.Rule.AgreementOnly!=true || HasLiveLinkedRight(actorId,o.Rule.ActionId,o.Rule.Version,o.Target.TargetId,tick,tick+o.Rule.Duration,m.Place,identity)) &&
            tick+o.Rule.Duration<=MaxTick &&
            (o.Rule.AgreementOnly==true || HelpsAtZero(actor,o.Rule.Effects) || !Promised(m,o.Rule,o.Target.TargetId)) &&
            Expected(m,o,Score(actor,o.Rule,tick,0))>0);
    }

    private bool LocalCommitmentRemedy(Mind m,string goalId,ActorIdentities directory)
    {
        if (m.Goals?.FirstOrDefault(x=>x.Rule.GoalId==goalId) is not {} g || !g.Rule.Active) return false;
        var c=g.Rule;
        var actor=actors[m.Profile.ActorId];
        var identity=directory.Resolve(new(ActorId:m.Profile.ActorId))!;
        var local=Look(m).Sightings[^1];
        var known=new Dictionary<string,Sighting> { [m.Place]=local };
        foreach (var o in Options(m,identity,known,[new(m.Place,m.Place,0)],true))
        {
            if (!Matches(c,o.Rule.ActionId,o.Target.TargetId)) continue;
            if (m.Directions?.Any(d=>d.Report.GoalId==c.GoalId && d.Report.Active &&
                d.Report.SiteId==m.Place && AccessDenied(d.Report))==true) continue;
            long finish=tick+o.Rule.Duration;
            if (finish>MaxTick || !Fits(g,tick,finish,identity)) continue;
            if (o.Rule.Effects.Any(e=>e.Delta<0 &&
                Level(m.Profile.ActorId,actor.Levels.First(l=>l.NeedId==e.NeedId),finish)+e.Delta<0)) continue;
            return true;
        }
        return false;
    }

    private string? OrderBlocker(Mind m,string orderId,ActorIdentities directory,out HashSet<string>? shortages)
    {
        shortages=null;
        if (!OrderConcernActive(m,orderId)) return null;
        var b=batches[orderId];
        var current=Look(m);
        var seen=current.Sightings.ToDictionary(s=>s.SiteId,StringComparer.Ordinal);
        var routes=Routes(m.Place,seen,b.Holder);
        var req=new HashSet<string>(StringComparer.Ordinal);
        var offer=FindWork(current,b,directory.Resolve(new(ActorId:b.Holder))!,seen,routes,out string why,shortages:req);
        if (offer!=null) return null;
        shortages=req;
        return why;
    }

    private bool IsConcernTriggered(Mind m,HelpConcern p,ActorIdentities directory,
        out string? blocker,out HashSet<string>? shortages)
    {
        blocker=null;
        shortages=null;
        if (p.NeedId!=null) return Measured(p.ActorId,p.NeedId)<p.Below!.Value;
        if (p.GoalId!=null) return Missed(m,p.GoalId,directory);
        blocker=OrderBlocker(m,p.OrderId!,directory,out shortages);
        return blocker!=null && (p.Blockers==null || p.Blockers.Contains(blocker,StringComparer.Ordinal));
    }

    private bool HasSelfRemedy(Mind m,HelpConcern p,ActorIdentities directory,
        string? blocker,HashSet<string>? shortages)
    {
        if (p.NeedId!=null) return LocalRemedy(m,p.ActorId,p.NeedId,directory);
        if (p.GoalId!=null) return LocalCommitmentRemedy(m,p.GoalId,directory);
        return blocker=="reserve" && shortages is { Count:>0 } &&
            shortages.Any(nid=>LocalRemedy(m,p.ActorId,nid,directory));
    }

    private (string Reason,int Urgency) ComputeConcernUrgency(Mind m,HelpConcern p,string? blocker,ActorIdentities? directory=null)
    {
        if (p.NeedId!=null)
        {
            string reason=p.GoalId!=null && Missed(m,p.GoalId,directory) ? "missedDuty" : "need";
            var state=actors[p.ActorId].Levels.Single(l=>l.NeedId==p.NeedId);
            int level=Level(p.ActorId,state,tick);
            int below=p.Below!.Value;
            int baseU=Math.Max(1,100*(below-level)/below);
            long dtZero=HasNeedDecay(p.ActorId,p.NeedId) ? TicksUntilLevelAtMost(p.ActorId,state,tick,0) : long.MaxValue;
            int decayBonus=dtZero<long.MaxValue ? Math.Clamp((int)(20-Math.Min(20L,dtZero)),0,20) : 0;
            int dutyBonus=reason=="missedDuty"
                ? m.Goals!.First(g=>g.Rule.GoalId==p.GoalId).Rule.Importance/5 : 0;
            return (reason,Math.Clamp(baseU+decayBonus+dutyBonus,1,100));
        }
        if (p.GoalId!=null)
        {
            var c=m.Goals!.First(g=>g.Rule.GoalId==p.GoalId).Rule;
            long effectiveTick=Math.Min(tick,GoalHorizonEnd(c));
            long lastEnd=TryLastEndedGoalWindow(c,effectiveTick,out _,out long foundEnd) ? foundEnd : c.End;
            long overdue=Math.Max(0,tick-lastEnd);
            int urgency=Math.Clamp((c.Importance*60+c.Urgency*30)/100+(int)Math.Min(10,1+overdue/2),1,100);
            return ("missedDuty",urgency);
        }
        var heldBatch=batches[p.OrderId!];
        var o=heldBatch.Order;
        long ticksLeft=Math.Max(0,EffectiveDeadline(heldBatch)-tick);
        int timePressure=ticksLeft==0 ? 40 : ticksLeft<=20 ? (int)((20-ticksLeft)*2) : 0;
        return ("blockedOrder",Math.Clamp(o.Importance*60/100+timePressure,1,100));
    }

    internal HelpIntent? HelpFor(string actor,ActorIdentities directory)
    {
        var m=minds[actor];
        if (m.HelpConcerns is {} concerns)
        {
            if (!Available(m)) return null;
            var h=concerns.FirstOrDefault(c=>c.State=="pending" && c.Signal!=null);
            if (h?.Signal is not {} signal) return null;
            var p=h.Policy;
            if (!p.Active || tick>=p.Until || !ConcernSubjectActive(m,p) ||
                !IsConcernTriggered(m,p,directory,out var blocker,out var shortages) ||
                HasSelfRemedy(m,p,directory,blocker,shortages) ||
                (signal.Reason=="missedDuty" && !Missed(m,p.GoalId,directory)) ||
                !p.Contacts.Any(c=>c.ActorId==signal.Recipient && Listener(m,p.ActorId,p.Outcome,p.MinimumTrust,c)))
                return null;
            return signal;
        }
        if (m.Help is not { State:"pending",Signal:{} legacy } lh || !Available(m) ||
            tick>=lh.Policy.Until || !DutyWatchActive(m,lh.Policy.GoalId,tick) || Measured(lh.Policy.ActorId,lh.Policy.NeedId)>=lh.Policy.Below ||
            legacy.Reason=="missedDuty" && !Missed(m,lh.Policy.GoalId,directory) || LocalRemedy(m,lh.Policy.ActorId,lh.Policy.NeedId,directory) ||
            !lh.Policy.Contacts.Any(c=>c.ActorId==legacy.Recipient && Listener(m,lh.Policy.ActorId,lh.Policy.Outcome,lh.Policy.MinimumTrust,c))) return null;
        return legacy;
    }

    private void RescheduleEarlierWake(Mind old,Mind next,long minWakeTick)
    {
        if (old.Step==null && !old.Waiting && !HasSustainedOccupancy(old.Profile.ActorId) && old.Due>minWakeTick)
        {
            Require(queue.Remove(Key(old)),"Missing decision.");
            next=next with { Due=minWakeTick,Priority=Urgency(old.Profile,minWakeTick) };
            queue.Add(Key(next));
        }
        minds[old.Profile.ActorId]=next;
    }

    internal bool ReportHelp(HelpReceipt input,ActorIdentities directory)
    {
        ArgumentNullException.ThrowIfNull(input);
        var m=minds[input.ActorId];
        if (m.HelpConcerns is {} concerns)
        {
            int idx=Array.FindIndex(concerns,c=>c.EpisodeId==input.EpisodeId);
            if (idx<0) throw new ArgumentException("Stale help request, recipient, contact or result.");
            var h=concerns[idx];
            if (input==h.Receipt) return false;
            var p=h.Policy;
            bool follow=h.State=="delivered" && input.Result is "acknowledged" or "declined";
            Require(input.Tick==tick && p.Active && tick<p.Until && ConcernSubjectActive(m,p) &&
                h.Signal is {} s && input.EpisodeId==s.EpisodeId &&
                input.Revision==s.Revision && input.Recipient==s.Recipient &&
                (follow ? Available(m) && IsConcernTriggered(m,p,directory,out _,out _) &&
                    p.Contacts.Any(c=>c.ActorId==input.Recipient && Listener(m,p.ActorId,p.Outcome,p.MinimumTrust,c)) :
                    h.State=="pending" && input.Result is "delivered" or "deferred" or "declined" &&
                    HelpFor(input.ActorId,directory)==s),
                "Stale help request, recipient, contact or result.");
            long? cooldownUntil=input.Result is "acknowledged" or "declined" or "deferred" && p.Cooldown>0
                ? Math.Min(MaxTick,tick+p.Cooldown) : null;
            var updatedArr=concerns.ToArray();
            updatedArr[idx]=SealConcern(h with { State=input.Result,Receipt=input,CooldownUntil=cooldownUntil });
            var nextMind=m with { HelpConcerns=updatedArr };
            long minWake=long.MaxValue;
            if (updatedArr.Any(x=>x.Policy.Active && tick<x.Policy.Until &&
                x.State is "watching" or "busy" or "noListener" &&
                (x.Since!=null || (x.Policy.NeedId==null && x.Policy.GoalId!=null && Missed(m,x.Policy.GoalId,directory)) ||
                 (x.Policy.OrderId!=null && OrderConcernActive(m,x.Policy.OrderId)))))
                minWake=tick+1;
            if (cooldownUntil is long cd) minWake=Math.Min(minWake,cd);
            if (minWake<long.MaxValue) RescheduleEarlierWake(m,nextMind,minWake);
            else minds[input.ActorId]=nextMind;
            return true;
        }
        var lh=m.Help??throw new ArgumentException("No help policy.");
        if (input==lh.Receipt) return false;
        var lp=lh.Policy;
        bool lfollow=lh.State=="delivered" && input.Result is "acknowledged" or "declined";
        Require(input.Tick==tick && tick<lp.Until && DutyWatchActive(m,lp.GoalId,tick) && lh.Signal is {} ls && input.EpisodeId==ls.EpisodeId &&
            input.Revision==ls.Revision && input.Recipient==ls.Recipient &&
            (lfollow ? Available(m) && Measured(lp.ActorId,lp.NeedId)<lp.Below &&
                lp.Contacts.Any(c=>c.ActorId==input.Recipient && Listener(m,lp.ActorId,lp.Outcome,lp.MinimumTrust,c)) :
                input.Result is "delivered" or "deferred" or "declined" && HelpFor(input.ActorId,directory)!=null),
            "Stale help request, recipient, contact or result.");
        minds[input.ActorId]=m with { Help=SealHelp(lh with { State=input.Result,Receipt=input }) };
        return true;
    }

    private void ValidateHelp(Mind m)
    {
        Require(m.Help==null || m.HelpConcerns==null,"Invalid mixed help state.");
        if (m.Help is {} h)
        {
            var p=h.Policy;
            CheckPolicy(m,p);
            Require(h.Proof==SealHelp(h).Proof && h.Sequence>=0 && h.Since is not <0 && !(h.Since>tick) &&
                h.State is "watching" or "busy" or "noListener" or "pending" or "delivered" or
                    "acknowledged" or "deferred" or "declined" or "resolved" or "expired" or "withdrawn" &&
                (h.Since==null || h.EpisodeId is { Length:64 }) &&
                (h.State!="pending" || h.Signal!=null && h.Signal.Revision==p.Revision && h.Receipt==null &&
                    p.Contacts.Any(c=>c.ActorId==h.Signal.Recipient && c.Permitted && c.Outcome==p.Outcome)) &&
                (h.Signal==null || h.Signal.ActorId==p.ActorId && h.Signal.EpisodeId==h.EpisodeId &&
                    h.Signal.Outcome==p.Outcome && h.Signal.Reason is "need" or "missedDuty" &&
                    h.Signal.Urgency is >=1 and <=100 && h.Signal.Evidence.Length==64) &&
                (h.Receipt==null || h.Receipt.Tick<=tick && h.Receipt.EpisodeId==h.EpisodeId &&
                    h.Receipt.ActorId==p.ActorId),"Invalid help episode.");
        }
        if (m.HelpConcerns is not {} concerns) return;
        Require(concerns.Length is >0 and <=16,"Invalid concern count.");
        int pendingCount=0;
        string? prevConcernId=null;
        var seenEpisodes=new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in concerns)
        {
            ArgumentNullException.ThrowIfNull(c);
            var p=c.Policy;
            CheckConcern(m,p);
            Require(prevConcernId==null || string.CompareOrdinal(prevConcernId,p.ConcernId)<0,"Unsorted help concerns.");
            prevConcernId=p.ConcernId;
            if (c.EpisodeId!=null) Require(seenEpisodes.Add(c.EpisodeId),"Duplicate help episode.");
            if (c.State=="pending") pendingCount++;
            Require(c.Proof==SealConcern(c).Proof && c.Sequence>=0 && c.Since is not <0 && !(c.Since>tick) &&
                c.State is "watching" or "busy" or "noListener" or "pending" or "delivered" or
                    "acknowledged" or "deferred" or "declined" or "resolved" or "expired" or "withdrawn" &&
                (c.Since==null || c.EpisodeId is { Length:64 }) &&
                (c.CooldownUntil==null || (p.Cooldown>0 &&
                    c.State is "acknowledged" or "declined" or "deferred" &&
                    c.Receipt!=null && c.CooldownUntil>=c.Receipt.Tick &&
                    c.CooldownUntil<=Math.Min(MaxTick,c.Receipt.Tick+p.Cooldown))) &&
                (c.State!="pending" || c.Signal!=null && c.Signal.Revision==p.Revision && c.Receipt==null &&
                    p.Contacts.Any(ct=>ct.ActorId==c.Signal.Recipient && ct.Permitted && ct.Outcome==p.Outcome)) &&
                (c.Signal==null || c.Signal.ActorId==p.ActorId && c.Signal.EpisodeId==c.EpisodeId &&
                    c.Signal.Outcome==p.Outcome && c.Signal.Urgency is >=1 and <=100 && c.Signal.Evidence.Length==64 &&
                    ((p.NeedId!=null && c.Signal.Reason is "need" or "missedDuty") ||
                     (p.NeedId==null && p.GoalId!=null && c.Signal.Reason=="missedDuty") ||
                     (p.OrderId!=null && c.Signal.Reason=="blockedOrder"))) &&
                (c.Receipt==null || c.Receipt.Tick<=tick && c.Receipt.EpisodeId==c.EpisodeId &&
                    c.Receipt.ActorId==p.ActorId),"Invalid help concern episode.");
        }
        Require(pendingCount<=1,"At most one pending help concern allowed.");
    }
}
