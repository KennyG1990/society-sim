namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    private AgreementImage? CaptureAgreements()
    {
        if (agreements.Count==0) return null;
        var rows=agreements.Values.OrderBy(a=>a.Terms.ProposalId,StringComparer.Ordinal).ToArray();
        var duties=rows.Where(a=>a.Receipt?.Approved==true).Select(a=>
            minds[a.Terms.ActorId].Goals?.FirstOrDefault(g=>g.Rule.ProposalId==a.Terms.ProposalId));
        return new(rows,Hash(new { world,rows,duties }));
    }

    private void RestoreAgreements(AgreementImage? image)
    {
        Require(image==null || image.Entries is { Length: >0 and <=4096 },"Invalid agreement count.");
        foreach (var a in image?.Entries??[])
        {
            var p=a.Terms;
            CheckProposal(p,true);
            Require(a.Definitions is { Length:64 } && (p.Terms.Any(t=>actions[t.ActionId].Version!=t.Version) ||
                a.Definitions==TermDefinitions(p)),"Changed exchange definitions.");
            Require(agreements.TryAdd(p.ProposalId,a),"Duplicate proposal.");
            if (a.Response is {} d)
            {
                var term=p.Terms.FirstOrDefault(t=>t.TermId==d.TermId);
                var expected=d.Decision switch
                {
                    "accept" when term==p.Terms[0] => Decide(p,d.Tick,"accept","suitable",d.TermId),
                    "counter" when term!=null && term!=p.Terms[0] => Decide(p,d.Tick,"counter","alternative",d.TermId),
                    "defer" => Decide(p,d.Tick,"defer","unavailable"),
                    "decline" => Decide(p,d.Tick,"decline","unsuitable"),
                    _ => throw new ArgumentException("Unknown decision.")
                };
                Require(d==expected && d.Tick>=0 && d.Tick<=tick && d.Tick<p.Expires,"Invalid proposal response.");
            }
            if (a.Receipt is not {} r) continue;
            Require(!a.Withdrawn && a.Response is { Token:not null } response && response.Token==r.Token &&
                r.TermId==response.TermId && r.ActorId==p.ActorId && r.Revision==p.Revision &&
                r.ProposalId==p.ProposalId && r.Authority==p.Authority,"Invalid agreement receipt.");
            var selected=p.Terms.Single(t=>t.TermId==r.TermId);
            if (r.Approved && selected.End>tick)
                Require(actions[selected.ActionId].Version==selected.Version &&
                    minds[p.ActorId].Goals?.Any(g=>g.Rule==Duty(p,selected))==true,"Missing authorized duty.");
        }
        foreach (var m in minds.Values)
            foreach (var goal in m.Goals??[])
            {
                var c=goal.Rule;
                Require((c.ProposalId!=null)==(actions[c.ActionId].AgreementOnly==true),"Authorization mismatch.");
                if (c.ProposalId is not {} id) continue;
                Require(agreements.TryGetValue(id,out var a) && a.Receipt is { Approved:true } r &&
                    c==Duty(a.Terms,a.Terms.Terms.Single(t=>t.TermId==r.TermId)),"Unbacked agreement.");
            }
        Require(CaptureAgreements()?.Digest==image?.Digest,"Invalid agreement checkpoint.");
    }
}
