namespace SocietySim.Hosting;

// Each option names the complete permitted exchange. Signed effects belong to that version of the action.
public sealed record OfferTerm(string TermId,string ActionId="",int Version=0,string TargetId="",long Start=0,long End=0)
{
    public string? Family { get; init; }
    public string? WindowPolicy { get; init; }
    public LinkedDuty[]? Duties { get; init; }
    public LinkedRight[]? Rights { get; init; }
    public long? ValidUntil { get; init; }
    public WithdrawalPolicy? Withdrawal { get; init; }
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
public sealed record ProposalView(string Status,OfferDecision? Response,string? GoalId)
{
    public string[]? GoalIds { get; init; }
    public string[]? RightIds { get; init; }
    public long? ValidUntil { get; init; }
    public AgreementWithdrawal? Withdrawal { get; init; }
    public long? WithdrawnEffectiveAt { get; init; }
    public long? TerminatedAt { get; init; }
    public RightStatusView[]? Rights { get; init; }
    public string? WindowPolicy { get; init; }
    public bool? ReservationActive { get; init; }
    public long? ReservedUntil { get; init; }
    public long? ReleasedAt { get; init; }
}
internal sealed record DutyRelease(string GoalId, long ReleasedAt);
internal sealed record Agreement(Proposal Terms,string Definitions,OfferDecision? Response=null,
    Endorsement? Receipt=null,bool Withdrawn=false)
{
    public AgreementWithdrawal? Withdrawal { get; init; }
    public long? WithdrawnEffectiveAt { get; init; }
    public long? TerminatedAt { get; init; }
    public RightUsage[]? RightUses { get; init; }
    public long? ReleasedAt { get; init; }
    public DutyRelease[]? DutyReleases { get; init; }
}
internal sealed record AgreementImage(Agreement[] Entries,string Digest)
{
    public EntitlementReport[]? Entitlements { get; init; }
}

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
    public ProposalView OfferStatus(ProposalRef request) => Decisions.OfferStatus(request, identities);
}

internal sealed partial class Behavior
{
    private const int MaxAgreements=4096;
    private readonly Dictionary<string,Agreement> agreements=new(StringComparer.Ordinal);

    private bool PinnedAction(string id) => agreements.Values.Any(a => a.Receipt is { Approved: true } r &&
        a.Terms.Terms.FirstOrDefault(t => t.TermId == r.TermId) is { } t &&
        (IsLinkedTerm(t)
            ? AgreementEffectiveEnd(a) > tick && !IsAgreementTerminatedAt(a, tick) &&
              ((t.Duties?.Any(d => d.ActionId == id && GoalHorizonEnd(LinkedDutyGoal(a.Terms, t, d)) > tick) == true) ||
               (t.Rights?.Any(right => right.ActionId == id && Math.Min(right.End, AgreementEffectiveEnd(a)) > tick) == true))
            : t.End > tick && a.ReleasedAt == null && t.ActionId == id));

    private static bool Overlap(long start,long end,Commitment c)
    {
        if (!c.Active || end<=c.Start) return false;
        long window=Window(c,start);
        return window+(c.End-c.Start)>start || c.Period>0 && window+c.Period<end;
    }

    private static string GoalKey(Proposal p) => "agreement-"+Hash(new { p.ProposalId,p.Revision });
    private static Commitment Duty(Proposal p,OfferTerm term) =>
        new(p.ActorId,GoalKey(p),p.Authority,1,term.ActionId,term.Start,term.End,50,term.TargetId,
            ProposalId:p.ProposalId)
        {
            Family = term.Family,
            ReleaseOnFulfillment = term.WindowPolicy == "releaseOnFulfillment" ? true : null
        };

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
            if (IsLinkedTerm(t))
            {
                CheckLinkedTerm(p,t,restoring,seen);
                continue;
            }
            if (t.Family!=null) ModuleCatalog.CheckId(t.Family,"family");
            Require(seen.Add(t.TermId) && t.Version>0 && t.Start>=0 && t.Start<t.End && t.End<=MaxTick &&
                (t.WindowPolicy == null || t.WindowPolicy is "exclusiveThroughEnd" or "releaseOnFulfillment") &&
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
            (prior==null || prior.Receipt?.Approved!=true &&
                p.ActorId==prior.Terms.ActorId && p.Other==prior.Terms.Other && p.Authority==prior.Terms.Authority),
            "Conflicting, expired or authorized proposal.");
        if (prior==null && agreements.Count>=MaxAgreements) DropOldestAgreement();
        var stored=CopyProposal(p);
        agreements[p.ProposalId]=new(stored,TermDefinitions(stored));
        return true;
    }

    private long AgreementOver(Agreement a)=>Math.Max(a.Terms.Expires,AgreementEffectiveEnd(a));

    private bool AgreementCanGo(Agreement a,out (bool Last,long End) at)
    {
        at=(false,AgreementOver(a));
        return at.End<tick && !AgreementInUse(a,out at.Last);
    }

    // Once a proposal has expired it can't be submitted again, so forgetting it can't bring it back.
    private void DropOldestAgreement()
    {
        Agreement? drop=null;
        (bool Last,long End) best=default;
        foreach (var a in agreements.Values)
        {
            if (!AgreementCanGo(a,out var at)) continue;
            int order=at.CompareTo(best);
            if (drop!=null && (order>0 || order==0 && string.CompareOrdinal(a.Terms.ProposalId,drop.Terms.ProposalId)>0)) continue;
            drop=a;
            best=at;
        }
        Require(drop!=null,AgreementLimit.Reached());
        Forget(drop!);
    }

    private void Forget(Agreement a)
    {
        string id=a.Terms.ProposalId;
        agreements.Remove(id);
        var m=minds[a.Terms.ActorId];
        if (m.Goals?.Any(g=>g.Rule.ProposalId==id)!=true) return;
        var goals=m.Goals.Where(g=>g.Rule.ProposalId!=id).ToArray();
        var directions=m.Directions?.Where(d=>goals.Any(g=>g.Rule.GoalId==d.Report.GoalId)).ToArray();
        minds[a.Terms.ActorId]=m with { Goals=goals is { Length:>0 } ? goals : null,
            Directions=directions is { Length:>0 } ? directions : null };
    }

    // An ended agreement still matters while its actor's step may be judged by it, or while a help policy names its duty.
    // An actor without an agenda can take a second job in one tick or during a step, so the last duty goes only when no other
    // agreement can, and not while the actor is busy. `together` holds the agreements that would go in the same step.
    private bool AgreementInUse(Agreement a,out bool last,HashSet<string>? together=null)
    {
        string id=a.Terms.ProposalId;
        var m=minds[a.Terms.ActorId];
        last=false;
        if (m.RetiredAt!=null) return false;
        if (m.Step?.RightProposalId==id) return true;
        if (m.Goals?.Any(g=>g.Rule.ProposalId==id)!=true) return false;
        last=m.Goals.All(g=>g.Rule.ProposalId is {} other && (other==id || together?.Contains(other)==true));
        if (m.Step?.ActionId is string act && actions[act].AgreementOnly==true ||
            last && (m.Step!=null || m.BusyAt==tick)) return true;
        return m.Goals.Any(g=>g.Rule.ProposalId==id && HelpHolds(m,g.Rule.GoalId));
    }

    // Help can ask about the duty it names until its time is up. An actor that is asleep or busy shows that later.
    // Resolved help starts again when the need falls once more.
    private bool HelpHolds(Mind m,string goalId)
    {
        bool Open(string state,long until) => tick<until && state!="withdrawn";
        return m.Help is {} h && h.Policy.GoalId==goalId && Open(h.State,h.Policy.Until) ||
            m.HelpConcerns?.Any(c=>c.Policy.GoalId==goalId && Open(c.State,c.Policy.Until))==true;
    }

    private Agreement LookupProposal(ProposalRef key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var a=agreements[key.ProposalId];
        Require(a.Terms.ActorId==key.ActorId && a.Terms.Revision==key.Revision &&
            a.Terms.Authority==key.Authority,"Incorrect proposal reference.");
        return a;
    }

    internal ProposalView OfferStatus(ProposalRef key,ActorIdentities? ids=null)
    {
        var a=LookupProposal(key);
        if (!HasLinkedTerms(a.Terms) || (SelectedTerm(a) is { } legacySel && !IsLinkedTerm(legacySel)))
        {
            string status=a.Withdrawn?"withdrawn":a.Receipt is {} r?r.Approved?"authorized":"vetoed":
                tick>=a.Terms.Expires?"expired":a.Response?.Decision??"open";
            var selLegacy = a.Receipt?.Approved == true ? SelectedTerm(a) : null;
            if (selLegacy != null && !IsLinkedTerm(selLegacy) && (selLegacy.WindowPolicy != null || a.ReleasedAt != null))
            {
                return new(status, a.Response, GoalKey(a.Terms))
                {
                    WindowPolicy = selLegacy.WindowPolicy ?? "exclusiveThroughEnd",
                    ReservationActive = a.ReleasedAt == null && tick < selLegacy.End,
                    ReservedUntil = a.ReleasedAt ?? selLegacy.End,
                    ReleasedAt = a.ReleasedAt
                };
            }
            return new(status,a.Response,a.Receipt?.Approved==true?GoalKey(a.Terms):null);
        }
        var sel=SelectedTerm(a);
        var identity=ids?.Resolve(new(ActorId:a.Terms.ActorId));
        string linkedStatus;
        if (a.Withdrawn) linkedStatus="withdrawn";
        else if (a.Receipt is { Approved:false }) linkedStatus="vetoed";
        else if (a.Receipt is { Approved:true } && sel!=null)
        {
            if (a.TerminatedAt!=null) linkedStatus="terminated";
            else if (a.Withdrawal!=null && a.WithdrawnEffectiveAt is long we)
                linkedStatus=tick>=we?"withdrawn":"withdrawing";
            else if (tick>=sel.ValidUntil!.Value) linkedStatus="expired";
            else if (!IsAgreementLive(a,tick,identity)) linkedStatus="suspended";
            else linkedStatus="authorized";
        }
        else linkedStatus=tick>=a.Terms.Expires?"expired":a.Response?.Decision??"open";

        string[]? goalIds=null;
        string[]? rightIds=null;
        RightStatusView[]? rightViews=null;
        if (a.Receipt is { Approved:true } && sel!=null)
        {
            goalIds=(sel.Duties??[]).Select(d=>LinkedGoalKey(a.Terms,d.DutyId)).ToArray();
            rightIds=(sel.Rights??[]).Select(r=>r.RightId).ToArray();
            bool agLive=!IsAgreementTerminatedAt(a,tick) && tick<AgreementEffectiveEnd(a);
            rightViews=(sel.Rights??[]).Select(r=>
            {
                bool rLive=agLive && tick<Math.Min(r.End,AgreementEffectiveEnd(a)) &&
                    EntitlementLiveForActor(r,a.Terms,a.Terms.ActorId,tick,identity,checkSiteAccess:true,inclusiveFinish:false);
                return new RightStatusView(r.RightId,r.EntitlementId,r.Exclusive,r.Start,r.End,
                    RightUseCount(a,r.RightId),r.MaxUses,rLive);
            }).ToArray();
        }
        return new(linkedStatus,a.Response,goalIds is { Length:1 }?goalIds[0]:null)
        {
            GoalIds=goalIds,
            RightIds=rightIds,
            ValidUntil=sel?.ValidUntil,
            Withdrawal=a.Withdrawal,
            WithdrawnEffectiveAt=a.WithdrawnEffectiveAt,
            TerminatedAt=a.TerminatedAt,
            Rights=rightViews
        };
    }

    internal bool WithdrawOffer(ProposalRef key)
    {
        var a=LookupProposal(key);
        if (a.Withdrawn) return false;
        Require(a.Receipt==null,"Resolved authorization.");
        agreements[key.ProposalId]=a with { Withdrawn=true };
        return true;
    }

    private string TermDefinitions(Proposal p)
    {
        if (!HasLinkedTerms(p)) return Hash(p.Terms.Select(t=>actions[t.ActionId]));
        var defs=new List<ActionRule>();
        foreach (var t in p.Terms)
        {
            if (!IsLinkedTerm(t)) defs.Add(actions[t.ActionId]);
            else
            {
                if (t.Duties!=null) foreach (var d in t.Duties) defs.Add(actions[d.ActionId]);
                if (t.Rights!=null) foreach (var r in t.Rights) defs.Add(actions[r.ActionId]);
            }
        }
        return Hash(defs);
    }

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
            MakeRoom(m,goals.Where(g=>IsGoalLiveForCap(g.Rule,tick)).ToArray(),1)==null ||
            goals.Any(g=>g.Rule.GoalId==GoalKey(p) || (g.Rule.ProposalId==p.ProposalId && IsGoalLiveForCap(g.Rule,tick))))
            return Decide(p,tick,"defer","unavailable");
        var identity=ids.Resolve(new(ActorId:p.ActorId))!;
        var known=Look(m).Sightings.ToDictionary(s=>s.SiteId);
        // A danger today says nothing about the way on the day of the job.
        var routes=Routes(m.Place,known,p.ActorId,careful:false);
        var neededPairs=new HashSet<(string ActionId,string TargetId)>();
        foreach (var t in p.Terms)
        {
            if (!IsLinkedTerm(t)) neededPairs.Add((t.ActionId,t.TargetId));
            else
            {
                if (t.Duties!=null) foreach (var d in t.Duties) neededPairs.Add((d.ActionId,d.TargetId));
                if (t.Rights!=null) foreach (var r in t.Rights) neededPairs.Add((r.ActionId,r.TargetId));
            }
        }
        var options=Options(m,identity,known,routes,true)
            .Where(o=>o.Rule.AgreementOnly==true && neededPairs.Contains((o.Rule.ActionId,o.Target.TargetId))).ToArray();
        var actor=actors[p.ActorId];
        int trust=Math.Clamp(society?.Preference(p.ActorId,p.Other,tick)??50,0,100);
        OfferTerm? best=null;
        long highest=0;
        bool uncertain=false;
        foreach (var term in p.Terms)
        {
            if (IsLinkedTerm(term))
            {
                var (feasible,termUncertain,termValue)=EvaluateLinkedTerm(p,term,m,actor,identity,known,options,goals,trust);
                if (termUncertain) uncertain=true;
                if (!feasible || termValue<=highest) continue;
                highest=termValue;
                best=term;
                continue;
            }
            var rule=AsTheySeeIt(m,actor,actions[term.ActionId]);
            if (rule.Version!=term.Version || rule.RequiredTag!=null && !identity.Tags.Contains(rule.RequiredTag)) continue;
            var option=options.FirstOrDefault(o=>o.Rule.ActionId==term.ActionId && o.Target.TargetId==term.TargetId);
            if (option==null || goals.Any(g=>g.Rule.ProjectId==null && IsGoalLiveForCap(g.Rule,tick) &&
                (g.Rule.Until!=null
                    ? RecurringOverlap(term.Start,term.End,0,term.End,g.Rule.Start,g.Rule.End,g.Rule.Period,GoalHorizonEnd(g.Rule),tick)
                    : Overlap(term.Start,term.End,g.Rule))))
            { uncertain=true; continue; }
            long arrival=Math.Max(tick,term.Start)+option.Route.Distance;
            if (arrival+rule.Duration>term.End) continue;
            long score=Expected(m,option,Score(actor,rule,arrival,option.Route.Distance,term.Family));
            // A less reliable counterparty raises the minimum benefit. Never authorize a losing exchange.
            long value=score*trust/50-Math.Max(0,50-trust)*10L-HomeOfferPenalty(p.ActorId,option.Route.Place,known);
            if (value<=highest) continue;
            highest=value;
            best=term;
        }
        if (best==null) return uncertain?Decide(p,tick,"defer","unavailable"):Decide(p,tick,"decline","unsuitable");
        return best.TermId==p.Terms[0].TermId?Decide(p,tick,"accept","suitable",best.TermId):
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
            if (IsLinkedTerm(term)) ActivateLinkedTerm(p,term,ids);
            else Require(SetGoal(Duty(p,term),true,ids),"Duplicate agreement.");
        }
        agreements[p.ProposalId]=a with { Receipt=r };
        return true;
    }

    private void RecordAgreementDutyRelease(string proposalId, string goalId, long releasedAt)
    {
        var a = agreements[proposalId];
        if (SelectedTerm(a) is not { } term) return;
        if (!IsLinkedTerm(term))
        {
            agreements[proposalId] = a with { ReleasedAt = a.ReleasedAt ?? releasedAt };
            return;
        }
        var existing = a.DutyReleases ?? [];
        if (existing.Any(dr => dr.GoalId == goalId)) return;
        var next = existing.Append(new DutyRelease(goalId, releasedAt))
            .OrderBy(dr => dr.GoalId, StringComparer.Ordinal)
            .ToArray();
        agreements[proposalId] = a with { DutyReleases = next };
    }
}
