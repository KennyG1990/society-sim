namespace SocietySim.Hosting;

public sealed record Objective(string NeedId,long Deadline,int Importance=2,int Confidence=100,long OpportunityCost=0);
public sealed record ActionAdvice(string ActorId,long Revision,string AdviceId,string ActionId,long Until,int Cost);
internal sealed record ProposalReceipt(ActionAdvice Input,long Accepted,int Version);

internal sealed partial class Deliberation
{
    private readonly Dictionary<string,ProposalReceipt> advice=new(StringComparer.Ordinal);
    internal static long Horizon(Ambition goal) =>
        goal.Rivals?.Aggregate(goal.Deadline,(last,item)=>Math.Max(last,item.Deadline))??goal.Deadline;

    internal ActionAdvice? Advice(string actor,long now,Behavior behavior) =>
        advice.TryGetValue(actor,out var r) && now<r.Input.Until &&
        behavior.AdviceDefinition(r.Input)==(r.Version,true) ? r.Input : null;

    // One asynchronous result per authorized revision. Only the host talks to a provider.
    public bool Suggest(ActionAdvice input,Behavior behavior,ProposalReceipt? restore=null)
    {
        ModuleCatalog.CheckId(input.AdviceId,"advice");
        var goal=Goal(input.ActorId);
        var at=restore?.Accepted??behavior.Now;
        if (restore==null && advice.TryGetValue(input.ActorId,out var existing) && existing.Input==input) return false;
        var (current,eligible)=behavior.AdviceDefinition(input);
        int version=restore?.Version??current;
        if (goal?.AdviceLimit is not int limit || goal.Revision!=input.Revision || input.Cost<0 || input.Cost>limit ||
            at<0 || at>behavior.Now || input.Until<=at || input.Until>Horizon(goal) ||
            version<=0 || version>current || current==version && !eligible ||
            !advice.TryAdd(input.ActorId,new(input,at,version)))
            throw new ArgumentException("Invalid or already consumed action suggestion.");
        if (restore==null) behavior.WakeProject(input.ActorId);
        return true;
    }
}

internal sealed partial class Behavior
{
    internal void CheckProject(Ambition goal,bool restore)
    {
        if (goal.AdviceLimit is <0 or >1000000 || goal.AdviceLimit!=null && goal.Suggestion!=null ||
            goal.Rivals is { Length:>7 }) throw new ArgumentException("Invalid advice policy or objective count.");
        var seen=new HashSet<string>(StringComparer.Ordinal){goal.NeedId};
        foreach (var item in goal.Rivals??[])
            if (item==null || !seen.Add(item.NeedId) || item.Deadline<(restore?0:tick) ||
                item.Deadline>MaxTick || item.Importance is <1 or >10 || item.Confidence is <1 or >100 ||
                item.OpportunityCost is <0 or >1000000000000 ||
                !actors[goal.ActorId].Levels.Any(l=>l.NeedId==item.NeedId))
                throw new ArgumentException("Invalid or duplicate objective.");
    }

    internal (int Version,bool Eligible) AdviceDefinition(ActionAdvice input)
    {
        if (!actions.TryGetValue(input.ActionId,out var rule) || !actors.TryGetValue(input.ActorId,out var actor))
            return (0,false);
        return (rule.Version,rule.AgreementOnly!=true && rule.Effects.All(e=>actor.Levels.Any(l=>l.NeedId==e.NeedId)));
    }

    internal void WakeProject(string actor)
    {
        var m=minds[actor];
        if (m.RetiredAt==null && m.Step==null && m.Due>tick)
            WakeDecision(m,m with { Search=null });
    }

    private bool Outstanding(Participant actor,Ambition? goal)
    {
        if (goal?.Rivals==null) return false;
        bool Open(string id,long until) => tick<until &&
            Level(actor.ActorId,actor.Levels.First(l=>l.NeedId==id),tick)<needs[id].Capacity;
        return Open(goal.NeedId,goal.Deadline) || goal.Rivals.Any(r=>Open(r.NeedId,r.Deadline));
    }

    // Reserve immediate recovery when a decaying level would otherwise reach zero.
    private bool Recovery(Participant actor,Plan? ordinary)
    {
        if (ordinary==null) return false;
        // They may only do something small first, and need the other thing as urgently as before.
        if (Recovery(actor,ordinary.Best)) return true;
        var option=ordinary.First;
        long end=tick+option.Rule.Duration+option.Route.Distance;
        return actor.Levels.Any(l=>HasNeedDecay(actor.ActorId,l.NeedId) && Level(actor.ActorId,l,end)==0 &&
            option.Rule.Effects.Any(e=>e.NeedId==l.NeedId && e.Delta>0));
    }
}
