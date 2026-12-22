namespace SocietySim.Hosting;

// The adapter authenticates the controller. Permission covers one exact proposal only.
public sealed record OfferPermit(string World,Proposal Proposal,long Revision,long Tick,long Until,bool Permitted);

public sealed partial class EngineSession
{
    public bool PermitOffer(OfferPermit grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        CheckForkMutation(grant.Tick);
        return RecordApplied(Decisions.PermitOffer(grant), grant.Tick, "behavior", "permitOffer",
            actorId: grant.Proposal?.ActorId, otherActorId: grant.Proposal?.Other, referenceId: grant.Proposal?.ProposalId);
    }
}

internal sealed partial class Behavior
{
    private sealed record Permission(string Terms,long Until,bool Permitted);
    private readonly Dictionary<(string Id,string Other),Permission> permits=[];

    internal bool PermitOffer(OfferPermit grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var p=grant.Proposal;
        ArgumentNullException.ThrowIfNull(p);
        CheckProposal(p,false);
        Require(grant.World==world && grant.Tick==tick && grant.Until>tick &&
            grant.Until<=Math.Min(p.Expires,tick+1000) && p.IdentityRevision is long rev &&
            External(p.Other,rev,!grant.Permitted) && minds[p.ActorId].RetiredAt==null &&
            (!grant.Permitted || NetworkTransit?.Invoke(p.ActorId)!=true),
            "Expected live external offer authority.");
        var key=(p.ProposalId,p.Other);
        var terms=Hash(p);
        if (!ObserveFence("offer",p.ProposalId,p.Other,grant.Revision,Hash(grant),permits.ContainsKey(key),p.Expires))
            return false;
        permits[key]=new(terms,grant.Until,grant.Permitted);
        return true;
    }

    private bool Permitted(Proposal p,long revision) =>
        permits.TryGetValue((p.ProposalId,p.Other),out var permit) && permit.Permitted &&
        tick<permit.Until && External(p.Other,revision) && permit.Terms==Hash(p);
}
