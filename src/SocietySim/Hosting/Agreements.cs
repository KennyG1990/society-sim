namespace SocietySim.Hosting;

// Each option names the complete permitted exchange. Signed effects belong to that version of the action.
public sealed record OfferTerm(string TermId,string ActionId,int Version,string TargetId,long Start,long End)
{
    public string? Family { get; init; }
}
public sealed record Proposal(string ProposalId,long Revision,string ActorId,string Other,string Authority,
    long Expires,OfferTerm[] Terms)
{
    public long? IdentityRevision { get; init; }
}
public sealed record ProposalRef(string ProposalId,long Revision,string ActorId,string Authority);
public sealed record Endorsement(string ProposalId,long Revision,string ActorId,string Authority,
    string TermId,string Token,bool Approved);
public sealed record OfferDecision(string ProposalId,long Revision,string ActorId,string Other,long Tick,long Expires,
    string Decision,string Reason,string? TermId=null,string? Token=null);
public sealed record ProposalView(string Status,OfferDecision? Response,string? GoalId);
internal sealed record Agreement(Proposal Terms,string Definitions,OfferDecision? Response=null,
    Endorsement? Receipt=null,bool Withdrawn=false);
internal sealed record AgreementImage(Agreement[] Entries,string Digest);

public sealed partial class EngineSession
{
    public bool SubmitOffer(Proposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        CheckForkMutation();
        if (ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(proposal.ActorId))
            throw new ArgumentException("The workday owns this actor.");
        return RecordApplied(Decisions.SubmitOffer(proposal,identities!), CurrentMaxTick(), "behavior",
            "submitOffer", actorId: proposal.ActorId, otherActorId: proposal.Other, referenceId: proposal.ProposalId);
    }
    private void CheckAgreementContext()
    {
        if (social==null && image.Social!=null)
            throw new InvalidOperationException("Restore the saved social context before evaluating consent.");
    }

    public OfferDecision ConsiderOffer(ProposalRef request)
    {
        CheckForkMutation();
        CheckAgreementContext();
        var dec = Decisions.ConsiderOffer(request, identities!, out bool replayed);
        if (replayed) return dec;
        return RecordMutation(dec, dec.Tick, "behavior", "considerOffer", actorId: dec.ActorId,
            otherActorId: dec.Other, subjectId: dec.Decision, referenceId: dec.ProposalId);
    }
    public bool WithdrawOffer(ProposalRef request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation();
        return RecordApplied(Decisions.WithdrawOffer(request), CurrentMaxTick(), "behavior",
            "withdrawOffer", actorId: request.ActorId, referenceId: request.ProposalId);
    }
    public bool AuthorizeOffer(Endorsement receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        CheckForkMutation();
        if (receipt.Approved) CheckAgreementContext();
        return RecordApplied(Decisions.AuthorizeOffer(receipt,identities!), CurrentMaxTick(), "behavior",
            "authorizeOffer", actorId: receipt.ActorId, subjectId: receipt.TermId, referenceId: receipt.ProposalId);
    }
    public ProposalView OfferStatus(ProposalRef request) => Decisions.OfferStatus(request);
}

internal sealed partial class Behavior
{
    private readonly Dictionary<string,Agreement> agreements=new(StringComparer.Ordinal);

    private bool PinnedAction(string id) => agreements.Values.Any(a=>a.Receipt is { Approved:true } r &&
        a.Terms.Terms.Any(t=>t.TermId==r.TermId && t.End>tick && t.ActionId==id));

    private static bool Overlap(long start,long end,Commitment c)
    {
        if (!c.Active || end<=c.Start) return false;
        long window=Window(c,start);
        return window+(c.End-c.Start)>start || c.Period>0 && window+c.Period<end;
    }

    private static string GoalKey(Proposal p) => "agreement-"+Hash(new { p.ProposalId,p.Revision });
    private static Commitment Duty(Proposal p,OfferTerm term) =>
        new(p.ActorId,GoalKey(p),p.Authority,1,term.ActionId,term.Start,term.End,50,term.TargetId,
            ProposalId:p.ProposalId) { Family = term.Family };

    private void CheckProposal(Proposal p,bool restoring)
    {
        ModuleCatalog.CheckId(p.ProposalId,"proposal");
        ModuleCatalog.CheckId(p.Authority,"authority");
        Require(p.Revision>0 && p.Expires>0 && p.Expires<=MaxTick && p.ActorId!=p.Other &&
            minds.ContainsKey(p.ActorId) && ModuleCatalog.ValidId(p.Other) &&
            (p.IdentityRevision is >0 || p.IdentityRevision==null && minds.ContainsKey(p.Other)) &&
            p.Terms is { Length: >0 and <=8 },
            "Invalid proposal, expiration or parties.");
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in p.Terms)
        {
            ArgumentNullException.ThrowIfNull(t);
            ModuleCatalog.CheckId(t.TermId,"term");
            if (t.Family!=null) ModuleCatalog.CheckId(t.Family,"family");
            Require(seen.Add(t.TermId) && t.Version>0 && t.Start>=0 && t.Start<t.End && t.End<=MaxTick &&
                p.Expires<=t.End && actions.TryGetValue(t.ActionId,out var rule) &&
                rule.AgreementOnly==true && targets.TryGetValue(t.TargetId,out var target) &&
                (restoring && rule.Version>t.Version || rule.Version==t.Version &&
                    !laws.ContainsKey(rule.ResourceId) && target.Last.ResourceId==rule.ResourceId &&
                    t.End-t.Start>=rule.Duration),"Invalid proposed term.");
        }
    }

    private void CheckParties(Proposal p,ActorIdentities ids)
    {
        Require(NetworkTransit?.Invoke(p.ActorId)!=true && NetworkTransit?.Invoke(p.Other)!=true &&
            minds[p.ActorId].RetiredAt==null &&
            (p.IdentityRevision is long rev ? Permitted(p,rev) : minds[p.Other].RetiredAt==null) &&
            ids.Resolve(new(ActorId:p.ActorId))!=null && ids.Resolve(new(ActorId:p.Other))!=null,"Unavailable party.");
    }

    internal bool SubmitOffer(Proposal p,ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(p);
        var prior=agreements.GetValueOrDefault(p.ProposalId);
        if (prior!=null && Hash(p)==Hash(prior.Terms)) return false;
        CheckProposal(p,false);
        CheckParties(p,ids);
        Require(p.Expires>tick && p.Revision-1==(prior?.Terms.Revision??0) &&
            (prior==null ? agreements.Count<4096 : prior.Receipt?.Approved!=true &&
                p.ActorId==prior.Terms.ActorId && p.Other==prior.Terms.Other && p.Authority==prior.Terms.Authority),
            "Conflicting, expired, authorized or excess proposal.");
        agreements[p.ProposalId]=new(p with { Terms=[..p.Terms] },TermDefinitions(p));
        return true;
    }

    private Agreement LookupProposal(ProposalRef key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var a=agreements[key.ProposalId];
        Require(a.Terms.ActorId==key.ActorId && a.Terms.Revision==key.Revision &&
            a.Terms.Authority==key.Authority,"Incorrect proposal reference.");
        return a;
    }

    internal ProposalView OfferStatus(ProposalRef key)
    {
        var a=LookupProposal(key);
        string status=a.Withdrawn?"withdrawn":a.Receipt is {} r?r.Approved?"authorized":"vetoed":
            tick>=a.Terms.Expires?"expired":a.Response?.Decision??"open";
        return new(status,a.Response,a.Receipt?.Approved==true?GoalKey(a.Terms):null);
    }

    internal bool WithdrawOffer(ProposalRef key)
    {
        var a=LookupProposal(key);
        if (a.Withdrawn) return false;
        Require(a.Receipt==null,"Resolved authorization.");
        agreements[key.ProposalId]=a with { Withdrawn=true };
        return true;
    }

    private string TermDefinitions(Proposal p) => Hash(p.Terms.Select(t=>actions[t.ActionId]));

    private OfferDecision Decide(Proposal p,long at,string decision,string reason,string? term=null)
    {
        var consent=term==null?null:Hash(new { world,p,at,decision,term,agreements[p.ProposalId].Definitions });
        return new(p.ProposalId,p.Revision,p.ActorId,p.Other,at,p.Expires,decision,reason,term,consent);
    }

    private OfferDecision Evaluate(Proposal p,ActorIdentities ids)
    {
        CheckParties(p,ids);
        var m=minds[p.ActorId];
        var goals=m.Goals??[];
        if (m.Step!=null || m.BusyAt==tick || carrying.ContainsKey(p.ActorId) ||
            goals.Count(g=>g.Rule.ProposalId==null || g.Rule.End>tick)>=32 ||
            goals.Any(g=>g.Rule.GoalId==GoalKey(p)))
            return Decide(p,tick,"defer","unavailable");
        var identity=ids.Resolve(new(ActorId:p.ActorId))!;
        var known=Look(m).Sightings.ToDictionary(s=>s.SiteId);
        var routes=Routes(m.Place,known,p.ActorId);
        var options=Options(m,identity,known,routes,true)
            .Where(o=>o.Rule.AgreementOnly==true && p.Terms.Any(t=>t.ActionId==o.Rule.ActionId &&
                t.TargetId==o.Target.TargetId)).ToArray();
        var actor=actors[p.ActorId];
        int trust=Math.Clamp(society?.Preference(p.ActorId,p.Other)??50,0,100);
        OfferTerm? best=null;
        long highest=0;
        bool uncertain=false;
        foreach (var term in p.Terms)
        {
            var rule=actions[term.ActionId];
            if (rule.Version!=term.Version || rule.RequiredTag!=null && !identity.Tags.Contains(rule.RequiredTag)) continue;
            var option=options.FirstOrDefault(o=>o.Rule.ActionId==term.ActionId && o.Target.TargetId==term.TargetId);
            if (option==null || goals.Any(g=>Overlap(term.Start,term.End,g.Rule)))
            { uncertain=true; continue; }
            long arrival=Math.Max(tick,term.Start)+option.Route.Distance;
            if (arrival+rule.Duration>term.End) continue;
            long score=Expected(m,option,Score(actor,rule,arrival,option.Route.Distance,term.Family));
            // A less reliable counterparty raises the minimum benefit. Never authorize a losing exchange.
            long value=score*trust/50-Math.Max(0,50-trust)*10L;
            if (value<=highest) continue;
            highest=value;
            best=term;
        }
        if (best==null) return uncertain?Decide(p,tick,"defer","unavailable"):Decide(p,tick,"decline","unsuitable");
        return best==p.Terms[0]?Decide(p,tick,"accept","suitable",best.TermId):
            Decide(p,tick,"counter","alternative",best.TermId);
    }

    internal OfferDecision ConsiderOffer(ProposalRef key, ActorIdentities ids) =>
        ConsiderOffer(key, ids, out _);

    internal OfferDecision ConsiderOffer(ProposalRef key, ActorIdentities ids, out bool replayed)
    {
        replayed = false;
        var a=LookupProposal(key);
        Require(!a.Withdrawn && a.Receipt==null && tick<a.Terms.Expires,"Inactive proposal.");
        CheckParties(a.Terms,ids);
        if (a.Response!=null)
        {
            replayed = true;
            return a.Response;
        }
        var result=Evaluate(a.Terms,ids);
        agreements[key.ProposalId]=a with { Response=result };
        return result;
    }

    internal bool AuthorizeOffer(Endorsement r,ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(r);
        var a=LookupProposal(new(r.ProposalId,r.Revision,r.ActorId,r.Authority));
        if (a.Receipt==r) return false;
        var p=a.Terms;
        Require(!a.Withdrawn && a.Receipt==null && tick<p.Expires && a.Response is { Token:not null } d &&
            d.TermId==r.TermId && d.Token==r.Token,"Consent missing, expired or mismatched.");
        CheckParties(p,ids);
        if (r.Approved)
        {
            Require(Evaluate(p,ids).TermId==r.TermId,"Circumstances changed.");
            var term=p.Terms.Single(t=>t.TermId==r.TermId);
            Require(SetGoal(Duty(p,term),true),"Duplicate agreement.");
        }
        agreements[p.ProposalId]=a with { Receipt=r };
        return true;
    }
}
