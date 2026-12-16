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

public sealed partial class EngineSession
{
    public bool SetHelpPolicy(HelpPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        CheckForkMutation(policy.Tick);
        return RecordApplied(Decisions.SetHelp(policy), policy.Tick, "behavior", "helpPolicy",
            actorId: policy.ActorId, subjectId: policy.NeedId, referenceId: policy.Outcome);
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
    private HelpState SealHelp(HelpState h) => h with { Proof=Hash(new { world,help=h with { Proof="" } }) };

    private void CheckPolicy(Mind m,HelpPolicy p)
    {
        ModuleCatalog.CheckId(p.Outcome,"outcome");
        Require(p.ActorId==m.Profile.ActorId && p.Revision>0 && p.Tick>=0 && p.Tick<=tick &&
            p.Until>p.Tick && p.Until<=MaxTick && p.Delay is >=1 and <=10000 &&
            p.MinimumTrust is >=0 and <=100 && actors[p.ActorId].Levels.Any(l=>l.NeedId==p.NeedId) &&
            p.Below>0 && p.Below<=needs[p.NeedId].Capacity && p.Contacts is { Length:<=16 } &&
            p.Contacts.All(c=>c!=null && c.ActorId!=p.ActorId && ModuleCatalog.ValidId(c.ActorId)
                && (c.IdentityRevision is >0 || c.IdentityRevision==null && minds.ContainsKey(c.ActorId))
                && ModuleCatalog.ValidId(c.Outcome)) &&
            p.Contacts.Select(c=>c.ActorId).Distinct().Count()==p.Contacts.Length,"Invalid help policy.");
        if (p.GoalId!=null) ModuleCatalog.CheckId(p.GoalId,"goal");
    }

    internal bool SetHelp(HelpPolicy p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var m=minds[p.ActorId];
        CheckPolicy(m,p);
        var h=m.Help;
        if (h!=null && Hash(h.Policy)==Hash(p)) return false;
        Require(NetworkTransit?.Invoke(p.ActorId) != true, "In-transit participant cannot modify local help policy.");
        Require(!p.Active || p.Contacts.All(c=>c.IdentityRevision is not long rev || External(c.ActorId,rev)),
            "External contact needs a bound unscheduled identity.");
        Require(m.RetiredAt==null && p.Tick==tick && p.Revision-1==(h?.Policy.Revision??0) &&
            (!p.Active || DutyActive(m,p)),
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

    private int Measured(HelpPolicy p) =>
        Level(actors[p.ActorId].Levels.Single(l=>l.NeedId==p.NeedId),tick);

    private static bool DutyActive(Mind m,HelpPolicy p) => p.GoalId==null ||
        m.Goals?.Any(g=>g.Rule.GoalId==p.GoalId && g.Rule.Active)==true;

    private bool Available(Mind m) => m.Step==null && m.RetiredAt==null &&
        m.BusyAt!=tick && society?.Attending(m.Profile.ActorId,tick)!=true && NetworkTransit?.Invoke(m.Profile.ActorId)!=true;

    private int Trust(HelpPolicy p,string other) => society?.Preference(p.ActorId,other)??50;
    private bool Listener(Mind m,HelpPolicy p,HelpContact c) =>
        !ParkedRelationships && c.Permitted && c.Outcome==p.Outcome && Trust(p,c.ActorId)>=p.MinimumTrust &&
        (c.IdentityRevision is long rev ? CanReach(m,c,rev) :
            minds.TryGetValue(c.ActorId,out var peer) && peer.Place==m.Place && Available(peer));

    private Mind CheckRelief(Mind m)
    {
        var h=m.Help!;
        var p=h.Policy;
        if (h.State is "withdrawn" or "expired" or "resolved") return m;
        string? end=!DutyActive(m,p) ? "withdrawn" : tick>=p.Until ? "expired" :
            h.Since!=null && Measured(p)>=p.Below ? "resolved" : null;
        return end==null ? m : m with { Help=SealHelp(h with { State=end,Since=null,Signal=null }) };
    }

    private bool Missed(Mind m,HelpPolicy p)
    {
        if (p.GoalId==null || m.Goals?.FirstOrDefault(x=>x.Rule.GoalId==p.GoalId) is not {} g ||
            !g.Rule.Active || tick<g.Rule.End) return false;
        var c=g.Rule;
        long lastEnd=c.Period==0 ? c.End : c.End+(tick-c.End)/c.Period*c.Period;
        return g.Fulfilled==null || g.Fulfilled<lastEnd-(c.End-c.Start);
    }

    private Mind ConsiderHelp(Mind m)
    {
        m=CheckRelief(m);
        var h=m.Help!;
        var p=h.Policy;
        if (!p.Active || !DutyActive(m,p) || tick>=p.Until || Measured(p)>=p.Below ||
            h.State is "delivered" or "acknowledged" or "declined" or "deferred") return m;
        if (h.Since==null)
        {
            long seq=checked(h.Sequence+1);
            h=new(p,"watching","",tick,Hash(new { world,p.ActorId,p.NeedId,seq,tick }),Sequence:seq);
        }
        // Hold one offer through a temporary interruption. Only its original recipient can receive it.
        if (h.Signal!=null) return m;
        var listener=p.Contacts.Where(c=>Listener(m,p,c)).OrderByDescending(c=>Trust(p,c.ActorId))
            .ThenBy(c=>c.ActorId,StringComparer.Ordinal).FirstOrDefault();
        bool early=tick-h.Since!.Value<p.Delay;
        bool occupied=!Available(m) || Coordinator?.ReceivedAid(p.ActorId,tick)==true;
        if (early || occupied || listener==null)
        {
            string state=early ? "watching" : occupied ? "busy" : "noListener";
            if (m.Step==null && m.Due>tick+1)
                m=m with { Due=tick+1,Priority=Urgency(m.Profile,tick+1) };
            return m with { Help=SealHelp(h with { State=state,Signal=null }) };
        }
        string reason=Missed(m,p) ? "missedDuty" : "need";
        int urgency=Math.Max(1,100*(p.Below-Measured(p))/p.Below);
        string evidence=Hash(new { world,h.EpisodeId,p.Revision,m.Turns,tick,m.LastResult,m.Choice });
        var signal=new HelpIntent(p.ActorId,h.EpisodeId!,p.Revision,listener.ActorId,reason,urgency,p.Outcome,evidence);
        return m with { Help=SealHelp(h with { State="pending",Signal=signal }) };
    }

    // Recheck only what the actor could use here, even if stock changed between wake and delivery.
    // Do not persist a sighting, run another decision, or search other sites on a host poll.
    private bool LocalRemedy(Mind m,HelpPolicy p,ActorIdentities directory)
    {
        var actor=actors[p.ActorId];
        var identity=directory.Resolve(new(ActorId:p.ActorId))!;
        var local=Look(m).Sightings[^1];
        var known=new Dictionary<string,Sighting> { [m.Place]=local };
        var options=Options(m,identity,known,[new(m.Place,m.Place,0)],true)
            .Where(o=>o.Rule.Effects.Any(e=>e.NeedId==p.NeedId && e.Delta>0)).ToArray();
        if (options.Length==0) return false;
        if (m.Goals!=null && Arbitrate(ref m,actor,options,null,known)!=null) return true;
        return options.Any(o=>o.Rule.AgreementOnly!=true && tick+o.Rule.Duration<=MaxTick &&
            m.Goals?.Any(g=>Matches(g.Rule,o.Rule.ActionId,o.Target.TargetId))!=true &&
            Expected(m,o,Score(actor,o.Rule,tick,0))>0);
    }

    internal HelpIntent? HelpFor(string actor,ActorIdentities directory)
    {
        var m=minds[actor];
        if (m.Help is not { State:"pending",Signal:{} signal } h || !Available(m) ||
            tick>=h.Policy.Until || !DutyActive(m,h.Policy) || Measured(h.Policy)>=h.Policy.Below ||
            signal.Reason=="missedDuty" && !Missed(m,h.Policy) || LocalRemedy(m,h.Policy,directory) ||
            !h.Policy.Contacts.Any(c=>c.ActorId==signal.Recipient && Listener(m,h.Policy,c))) return null;
        return signal;
    }

    internal bool ReportHelp(HelpReceipt input,ActorIdentities directory)
    {
        ArgumentNullException.ThrowIfNull(input);
        var m=minds[input.ActorId];
        var h=m.Help??throw new ArgumentException("No help policy.");
        if (input==h.Receipt) return false;
        var p=h.Policy;
        bool follow=h.State=="delivered" && input.Result is "acknowledged" or "declined";
        Require(input.Tick==tick && tick<p.Until && DutyActive(m,p) && h.Signal is {} s && input.EpisodeId==s.EpisodeId &&
            input.Revision==s.Revision && input.Recipient==s.Recipient &&
            (follow ? Available(m) && Measured(p)<p.Below &&
                p.Contacts.Any(c=>c.ActorId==input.Recipient && Listener(m,p,c)) :
                input.Result is "delivered" or "deferred" or "declined" && HelpFor(input.ActorId,directory)!=null),
            "Stale help request, recipient, contact or result.");
        minds[input.ActorId]=m with { Help=SealHelp(h with { State=input.Result,Receipt=input }) };
        return true;
    }

    private void ValidateHelp(Mind m)
    {
        var h=m.Help!;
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
}
