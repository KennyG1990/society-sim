namespace SocietySim.Hosting;

public sealed record Interruption(string ActorId,string Token,int Completed,string Reason,string Executor,
    long Revision=0,string? SessionId=null);
public sealed record Continuation(string ActorId,string Token,string Decision,long Revision=0,string? SessionId=null);
public sealed record ActivityProgress(string Token,string ActionId,int Version,string TargetId,int Completed,
    int Consumed,long Tick,string Reason,string Executor,long Revision,string State,string Proof);

public sealed partial class EngineSession
{
    public bool InterruptActivity(Interruption input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        return RecordApplied(Decisions.Interrupt(input,executionSession), CurrentMaxTick(), "behavior",
            "interruptActivity", actorId: input.ActorId, referenceId: input.Token);
    }
    public bool ContinueActivity(Continuation input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        return RecordApplied(Decisions.Continue(input,executionSession), CurrentMaxTick(), "behavior",
            "continueActivity", actorId: input.ActorId, subjectId: input.Decision, referenceId: input.Token);
    }
}

internal sealed partial class Behavior
{
    private static ActionRule Remaining(ActionRule rule,int? offset)
    {
        if (offset is not int n) return rule;
        Require(rule.Divisible==true && n>0 && n<rule.Duration,"Invalid progress.");
        int left=rule.Duration-n;
        return rule with { Duration=left,Units=rule.Units/rule.Duration*left,
            Effects=rule.Effects.Select(e=>e with { Delta=e.Delta/rule.Duration*left }).ToArray() };
    }

    private static string ProgressHash(string actor,ActivityProgress p) =>
        Hash(new { actor, receipt=p with { Proof="" } });

    private static ActivityProgress Transition(string actor,ActivityProgress prior,string state)
    {
        var next=prior with { State=state };
        return next with { Proof=ProgressHash(actor,next) };
    }

    internal bool Interrupt(Interruption r,string session)
    {
        ArgumentNullException.ThrowIfNull(r);
        var m=minds[r.ActorId];
        if (World.Execution=="mixed") CheckSession(session,r.SessionId);
        else Require(r.SessionId==null,"Unexpected session.");
        ModuleCatalog.CheckId(r.Reason,"reason");
        if (m.Progress is {} prior && prior.Token==r.Token)
        {
            Require(prior.Completed==r.Completed && prior.Reason==r.Reason && prior.Executor==r.Executor &&
                prior.Revision==r.Revision,"Conflicting interruption.");
            return false;
        }
        var actor=actors[r.ActorId];
        Require(m.Step?.ActionId!=null && m.Step.Token==r.Token && m.Step.Setting==null &&
            m.Progress?.State is not ("paused" or "ready") && !m.Waiting && tick<m.Due &&
            r.Executor==(HostExecutes(m)?"host":"sim") && r.Revision==(m.Owner?.Revision??0),
            "Confirm the current executor and an unfinished action.");
        var last=actor.Last!;
        var intent=last.Intent!;
        var rule=actions[intent.ActionId];
        int priorTicks=intent.Offset??0;
        int elapsed=checked((int)(tick-last.Tick));
        Require(rule.Divisible==true && !laws.ContainsKey(rule.ResourceId) &&
            detachedAt.GetValueOrDefault(intent.TargetId)<=(intent.MapRevision??0) &&
            r.Completed>priorTicks && r.Completed<=priorTicks+elapsed &&
            (r.Executor=="host" || r.Completed==priorTicks+elapsed) &&
            intent.CanInterrupt==true,
            "Invalid progress or indivisible work.");
        int delta=r.Completed-priorTicks;
        var levels=TryComputeInterruptedLevels(actor,rule,delta) ?? throw new ArgumentException("Missing input.");
        CommitInterruption(m,actor,last,intent,rule,levels,r.Token,r.Completed,delta,r.Reason,r.Executor,r.Revision,"paused");
        return true;
    }

    private LevelState[]? TryComputeInterruptedLevels(Participant actor,ActionRule rule,int delta,long? atTick=null)
    {
        long at=atTick??tick;
        var levels=actor.Levels.ToArray();
        foreach (var e in rule.Effects)
        {
            int i=Array.FindIndex(levels,l=>l.NeedId==e.NeedId);
            int level=Level(levels[i],at)+e.Delta/rule.Duration*delta;
            if (level<0 && !Learns(actor.ActorId)) return null;
            level=Math.Max(0,level);
            levels[i]=levels[i] with { At=at,Level=Math.Min(level,needs[e.NeedId].Capacity) };
        }
        return levels;
    }

    private void CommitInterruption(Mind m,Participant actor,Decision last,Intent intent,ActionRule rule,
        LevelState[] levels,string token,int completed,int delta,string reason,string executor,long revision,string targetState)
    {
        MaterializeTargetAt(intent.TargetId, tick);
        var t=targets[intent.TargetId];
        int units=rule.Units/rule.Duration;
        var p=new ActivityProgress(token,rule.ActionId,rule.Version,intent.TargetId,completed,
            units*completed,tick,reason,executor,revision,targetState,"");
        p=p with { Proof=ProgressHash(m.Profile.ActorId,p) };
        Require(queue.Remove(Key(m)),"Missing activity.");
        targets[intent.TargetId]=t with { Units=t.Units-units*delta,Reserved=t.Reserved-intent.Units };
        if (delta > 0) BeforeNeedMutation?.Invoke(m.Profile.ActorId, tick);
        actors[m.Profile.ActorId]=actor with { Levels=levels,Last=last with { State="interrupted" } };
        activeRules[rule.ActionId]--;
        pending--;
        var nextDisc = m.Discretionary?.Active != null
            ? m.Discretionary with { Active = null, LastDiscretionaryTick = tick, LastPreemptReason = reason }
            : m.Discretionary;
        if (delta > 0) m=FindOut(m,rule,delta,actor.Levels,levels);
        Schedule(m with { Step=null,Due=tick,Priority=Urgency(m.Profile,tick),Progress=p,LastReceipt=null,
            Discretionary=nextDisc,
            LastResult=new(m.Profile.ActorId,tick,"interrupted",m.Place,m.Step) });
    }

    internal bool Continue(Continuation r,string session)
    {
        ArgumentNullException.ThrowIfNull(r);
        var m=minds[r.ActorId];
        var p=m.Progress;
        if (World.Execution=="mixed") CheckSession(session,r.SessionId);
        else Require(r.SessionId==null,"Unexpected session.");
        Require(r.Revision==(m.Owner?.Revision??0),"Stale execution owner.");
        Require(p!=null && p.Token==r.Token && r.Decision is "resume" or "abandon","Unknown progress.");
        string state=r.Decision=="resume"?"ready":"abandoned";
        if (p!.State==state) return false;
        Require(p.State=="paused" || p.State=="ready" && state=="abandoned","Activity already resolved.");
        if (state=="ready") Require(actions[p.ActionId].Version==p.Version,"Action changed. Abandon this remainder.");
        var updated=m with { Progress=Transition(r.ActorId,p,state) };
        if (m.Step==null && DecidesAt(m)>tick)
        {
            queue.Remove(Key(m));
            updated=updated with { Due=tick,Priority=Urgency(m.Profile,tick) };
            queue.Add(Key(updated));
        }
        minds[r.ActorId]=updated;
        return true;
    }

    private void ValidateProgress(Mind m)
    {
        var id=m.Profile.ActorId;
        var last=actors[id].Last;
        var p=m.Progress;
        if (last?.State=="interrupted") Require(p?.Token==last.Intent!.IntentId,"Missing progress receipt.");
        bool resuming=last?.State=="pending" && last.Intent?.Offset!=null;
        Require((p?.State=="resuming")==resuming,"Missing resumed activity.");
        if (p==null) return;
        var rule=actions[p.ActionId];
        Require(p.Proof==ProgressHash(id,p) && p.Tick>=0 && p.Tick<=tick && p.Completed>0 &&
            p.Consumed>0 && p.Version>0 && p.Version<=rule.Version && targets.ContainsKey(p.TargetId) &&
            p.State is "paused" or "ready" or "resuming" or "finished" or "abandoned" &&
            (p.Version!=rule.Version || rule.Divisible==true && p.Completed<rule.Duration &&
                p.Consumed==p.Completed*(rule.Units/rule.Duration)) &&
            (!resuming || last!.Intent!.Offset==p.Completed && last.Intent.ActionId==p.ActionId &&
                last.Intent.TargetId==p.TargetId && last.Intent.Version==p.Version),"Invalid progress receipt.");
    }
}
