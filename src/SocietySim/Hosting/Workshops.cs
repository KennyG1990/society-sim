using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record WorkshopQuery(string EventId,long Tick,string Site,string Good);
public sealed record WorkshopDecision(string State,Trade? Batch=null,MaterialUse[]? Inputs=null);
public sealed record WorkshopStatus(Trade Permit,int Produced,decimal Expenses,decimal Revenue,bool Closed)
{
    public BusinessStatus? Business { get; init; }
}
public sealed record MethodEvidence(string Digest,string? Lesson=null)
{
    public long? Until { get; init; }
}

public sealed partial class EngineSession
{
    private bool ProductionShift(string worker,long tick)=>commerce?.BatchAt(worker,tick) ??
        parkedShifts?.GetValueOrDefault(worker,-1)>=tick;
    private IReadOnlyDictionary<string,long>? parkedShifts;

    private static void ValidateProduction(Image saved)
    {
        if (saved.Commerce==null) return;
        var shifts=saved.Commerce.Events.Select(e=>e.Input).Where(t=>t.Kind=="makeBatch" || t.Conversion!=null)
            .Select(t=>(Worker:Commerce.Worker(t)!,t.Tick)).ToHashSet();
        var roster=ScheduledActors(saved.Workday?.Setup).ToHashSet(StringComparer.Ordinal);
        if (shifts.Any(t=>roster.Contains(t.Worker)) || saved.Institution?.Entries.Any(r=>
            (r.Act.Kind is "serve" or "instruct" or "maintainUtility" or "serveFacility" && shifts.Contains((r.Act.Other!,r.Act.Tick))) ||
            r.Act.Kind=="instruct" && shifts.Contains((r.Act.Reference!,r.Act.Tick)))==true)
            throw new InvalidDataException("Production and service overlap.");
        var usingStudy=saved.Commerce.Events.Select(e=>e.Input)
            .Where(t=>t.Kind is "makeBatch" or "restock" && t.Study!=null).ToArray();
        if (usingStudy.Length==0) return;
        var evidence=(saved.Social?.Events??[]).Where(e=>e.Kind is "instruction" or "see")
            .ToDictionary(e=>e.EventId,StringComparer.Ordinal);
        var applicants=saved.Commerce.Events.Where(e=>e.Input.Kind=="applyWork")
            .ToDictionary(e=>e.Input.EventId,e=>e.Input.ActorId,StringComparer.Ordinal);
        var needed=usingStudy.Where(t=>t.Evidence!=null).Select(t=>(t.Study!,t.Evidence!.Digest)).ToHashSet();
        var known=Deliberation.HistoricalFindings(saved.Deliberation?.Readings??[],needed);
        foreach (var t in usingStudy)
        {
            string? worker=t.Kind=="makeBatch"?t.Other:applicants.GetValueOrDefault(t.BidId??"");
            int n=t.Kind=="makeBatch"?t.Units:1;
            if (worker==null || n<=0 || t.Waste%n!=0 || t.Evidence is not {} proof ||
                !known.TryGetValue((t.Study!,proof.Digest),out var result) ||
                result.Status!="replicated" || result.Prediction!=t.Waste/n)
                throw new InvalidDataException("Unsupported production method.");
            bool Expert(string who)=>who==result.Author || who==result.Replicator;
            if (proof.Lesson==null ? !Expert(worker) || proof.Until!=null :
                !evidence.TryGetValue(proof.Lesson,out var lesson) || lesson.Kind!="instruction" ||
                lesson.Other!=worker || lesson.Tick>=t.Tick ||
                !evidence.TryGetValue(lesson.Reference??"",out var origin) || origin.Kind!="see" ||
                origin.Subject!=t.Study || origin.Predicate!="method" || origin.Value!="waste" ||
                origin.Until<=t.Tick || proof.Until!=(t.Kind=="restock" && origin.Until<long.MaxValue ? origin.Until:null) ||
                !Expert(origin.ActorId))
                throw new InvalidDataException("Missing historical measurement or lesson.");
        }
    }

    public WorkshopDecision PlanWorkshop(WorkshopQuery q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var book=Enabled(commerce,"commerce");
        var wallet=Enabled(economy,"economy");
        CheckParkedClock(q.Tick);
        if (behavior!=null && q.Tick!=behavior.Now || SocialTick>q.Tick ||
            institution?.Tick>q.Tick || CoalitionsTick>q.Tick || SkillsTick>q.Tick || NetworkTick>q.Tick)
            throw new ArgumentException("Align production with the shared clock.");
        return book.Plan(q,wallet,social,actor=>!Departed(actor) &&
            (identities!=null ? identities.Resolve(new(ActorId:actor))!=null : image.Identities==null),
            worker=>CanHire(worker,q.Site,q.Tick) && !SkillsBusyAt(worker, q.Tick) && !NetworkInTransit(worker) && institution?.Worked(worker,q.Tick)!=true &&
                image.Institution?.Entries.Any(e=>e.Act.Tick==q.Tick &&
                    (e.Act.Kind is "serve" or "maintainUtility" or "serveFacility" && e.Act.Other==worker ||
                    e.Act.Kind=="instruct" && (e.Act.Other==worker || e.Act.Reference==worker)))!=true,
            (permit,worker)=>MeasuredWaste(permit,worker,q.Tick),
            blockedPair: (a, b, site) => coalitions?.BlocksUnrestricted(a, b, site, q.Tick, ActiveDepSeq) == true,
            blockedLabor: (worker, employer, site, wage) => coalitions?.BlocksLabor(worker, employer, site, null, wage, q.Tick, ActiveDepSeq) == true);
    }

    private (int Waste,MethodEvidence? Evidence) MeasuredWaste(Trade permit,string worker,long tick,bool forecast=false)
    {
        var baseline=(permit.Waste,(MethodEvidence?)null);
        if (permit.Study==null || deliberation==null) return baseline;
        Finding result;
        try { result=deliberation.View(new(permit.Study,1)); }
        catch (KeyNotFoundException) { return baseline; }
        if (result?.Status!="replicated" || result.Prediction is not long loss ||
            loss<0 || loss>=permit.Waste) return baseline;
        SocialReport? lesson=null;
        if (result.Author!=worker && result.Replicator!=worker)
        {
            lesson=social?.TaughtMethod(worker,permit.Study,result,tick);
            if (lesson==null) return baseline;
        }
        return ((int)loss,new(deliberation.Digest(permit.Study),lesson?.Receipt)
            { Until=forecast && lesson?.Until<long.MaxValue ? lesson.Until : null });
    }

    private void AuthorizeWork(Trade t)
    {
        var permit=t.Kind=="restock"?t.Reference:t.Kind=="source"?commerce!.Supplying(t.Reference):null;
        if (permit!=null && PlanBusiness(new(t.EventId,permit,t.Tick)).Next!=t)
            throw new ArgumentException("Refresh the supply decision.");
        if (t.Kind is not ("workshop" or "applyWork" or "shutWorkshop" or "withdrawWork" or "makeBatch")) return;
        CheckParkedClock(t.Tick);
        if (t.Kind=="makeBatch")
        {
            if (PlanWorkshop(new(t.EventId,t.Tick,t.Site!,t.Good!)).Batch!=t)
                throw new ArgumentException("Refresh the production decision before committing work.");
        }
        else if (t.Kind is "workshop" or "applyWork" && (identities==null ? image.Identities!=null :
            identities.Resolve(new(ActorId:t.ActorId))==null ||
            t.Kind=="applyWork" && !identities.Allows(t.ActorId,"paidWork")))
            throw new ArgumentException("Unknown owner or worker without paidWork.");
    }
}

internal sealed partial class Commerce
{
    private sealed class Shop(Trade permit)
    {
        public readonly Trade Permit=permit;
        // What its material and its tool were when it opened, if other goods can have their names since then.
        public string? Input,Equipment;
        public Business? Company;
        public string Tool=>Company?.Tool??Permit.Tool!;
        public int Produced;
        public decimal Expenses, Revenue;
        public bool Closed;
        public WorkshopStatus View()=>new(Permit,Produced,Expenses,Revenue,Closed);
    }
    private readonly Dictionary<string,Shop> shops=new(StringComparer.Ordinal);
    private readonly Dictionary<string,long> batchTicks=new(StringComparer.Ordinal);
    internal IReadOnlyDictionary<string,long> BatchTicks=>batchTicks;
    private readonly Dictionary<string,long> usedTools=new(StringComparer.Ordinal);
    private readonly Dictionary<string,long> batchTools=new(StringComparer.Ordinal);
    internal bool BatchAt(string id,long tick)=>batchTicks.GetValueOrDefault(id,-1)>=tick;
    private readonly Dictionary<string,Trade> applications=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Shop> production=new(StringComparer.Ordinal), shipments=new(StringComparer.Ordinal);
    private readonly HashSet<(string Good,string Site,string Buyer)> served=[];
    private IEnumerable<string> WorkshopOwners()=>shops.Values.Where(s=>!s.Closed).Select(s=>s.Permit.ActorId)
        .Concat(applications.Values.Select(a=>a.ActorId));
    private void ReleaseDemand(string good,string site,string who)=>served.Remove((good,site,who));

    private void RegisterWork(Trade t,AccountLedger ledger)
    {
        var who=t.ActorId;
        _=ledger.Balance(who);
        if (t.Kind=="withdrawWork")
        {
            Check(Simple(t) && applications[t.Reference!].ActorId==who);
            RemoveApplication(t.Reference!);
            return;
        }
        if (t.Kind=="shutWorkshop")
        {
            var shop=shops[t.Reference!];
            Check(Simple(t) && shop.Permit.ActorId==who && !shop.Closed);
            CloseShop(shop,"withdrawn");
            return;
        }
        Check(t.Site!=null && t.Good!=null && t.Units is >=1 and <=10000 &&
            t.Wage is >0 and <=1000000000 && t.Other==null && t.InterestBps==0 && t.Due>=t.Tick);
        if (t.Kind=="applyWork")
        {
            Check(t.Reference==null && t.Price==0 && t.Waste==0 &&
                t.Tool==null && !applications.Values.Any(x=>x.ActorId==who && x.Site==t.Site && x.Good==t.Good));
            ApplicationLimit.Require(applications.Count);
            Enlist(t);
            applications.Add(t.EventId,t);
            return;
        }
        Check(t.Reference!=null && t.Tool!=null && t.Tool!=t.Reference && t.Price is >0 and <=1000000000 &&
            t.UnitCost is >=0 and <=1000000000 && t.Waste<=1000 &&
            !shops.Values.Any(s=>!s.Closed &&
                (s.Permit.Reference==t.Reference || s.Permit.Tool==t.Tool)));
        if (t.Business!=null) Check(!Assigned(t.Reference!) && !Assigned(t.Tool!));
        else Check(!shops.Values.Any(s=>!s.Closed && s.Company is {} b &&
            (b.Tool==t.Reference || b.Tool==t.Tool || b.Costs.ContainsKey(t.Reference!) || b.Costs.ContainsKey(t.Tool!))));
        if (t.Study!=null) ModuleCatalog.CheckId(t.Study,"study");
        var input=Free(t.Reference!,who);
        Check(input.Site==t.Site && input.Good!=t.Good && Free(t.Tool!,who).Site==t.Site);
        WorkshopLimit.Require(OpenShops);
        var created=new Shop(t) { Input=Watched(t,t.Reference!),Equipment=Watched(t,t.Tool!) };
        StartCompany(created,input,lots[t.Tool!]);
        shops.Add(t.EventId,created);
    }

    // While it's open, the trade that opened it keeps all names taken but those of an heir's share. A business gets more goods later.
    private string? Watched(Trade permit,string lot)=>permit.Business!=null || MayBeShare(lot) ? lots[lot].Good : null;

    private bool Ready(string id,Trade p,string? good)=>lots.TryGetValue(id,out var l) && l.Site==p.Site &&
        l.Owner==p.ActorId && l.Holder==p.ActorId && l.Condition>0 && !Listed(id) &&
        !policies.Values.Any(x=>x.Reference==id) && Still(l,good);

    // Whoever works up all of some goods can call what comes out of it the same.
    private bool Still(Lot lot,string? good)
    {
        if (!newRules || good==null || lot.Good==good) return true;
        newRuleApplied=true;
        return false;
    }

    // A report grants at most one opportunity until satisfied. Outstanding quotes and
    // incoming orders also compete for demand, even when they came from a manual seller.
    private string[] Demand(string good,string site,string owner)
    {
        if (!shortages.TryGetValue((good,site),out var reports)) return [];
        int count=reports.Count-(reports.Contains(owner)?1:0);
        if (count<2) return [];
        long supply=offers.Values.Where(o=>lots[o.LotId].Good==good && lots[o.LotId].Site==site)
            .Sum(o=>(long)o.Units)+deliveries.Values.Where(o=>o.Good==good && o.Destination==site).Sum(o=>(long)o.Units);
        return reports.Where(r=>r!=owner && !served.Contains((good,site,r))).Order(StringComparer.Ordinal)
            .Take((int)Math.Max(0,count-supply)).ToArray();
    }

    private static int Capacity(Shop s,Trade bid,int waste,MaterialUse[] inputs,int gap)
    {
        var p=s.Permit;
        if (inputs.Length==0 || !Matches(bid,p)) return 0;
        int available=inputs.Sum(x=>x.Units);
        long cost=(1L+waste)*inputs.Max(x=>x.UnitCost)+bid.Wage;
        if (cost>=p.Price || bid.Wage>p.Wage) return 0;
        // Risk one initial unit. Additional capacity must be backed by past realized surplus.
        decimal limit=1+decimal.Floor(Math.Max(0,s.Revenue-s.Expenses)/cost);
        return (int)Math.Min(limit,Math.Min(Math.Min(gap,p.Units-s.Produced),Math.Min(available/(1+waste),bid.Units)));
    }

    internal WorkshopDecision Plan(WorkshopQuery q,AccountLedger bank,Social? social,Func<string,bool> active,
        Func<string,bool> ready,Func<Trade,string,(int Waste,MethodEvidence? Evidence)> waste,
        Func<string,string,string?,bool>? blockedPair=null,
        Func<string,string,string?,long,bool>? blockedLabor=null)
    {
        foreach (string value in new[]{q.EventId,q.Site,q.Good}) ModuleCatalog.CheckId(value,"workshop");
        Check(q.Tick>=Tick && !log.ContainsKey(q.EventId));
        var pairs=new List<(Trade Batch,long Cost,int Trust)>();
        var workers=new Dictionary<string,bool>(StringComparer.Ordinal);
        foreach (var s in shops.Values)
        {
            var p=s.Permit;
            if (s.Closed || p.Site!=q.Site || p.Good!=q.Good || p.Due<q.Tick || p.Units<=s.Produced ||
                usedTools.GetValueOrDefault(s.Tool,-1)>=q.Tick ||
                !active(p.ActorId) || bank.Protected(p.ActorId) || !Ready(s.Tool,p,s.Equipment)) continue;
            var inputs=Inputs(s);
            if (inputs.Length==0) continue;
            var gap=Demand(q.Good,q.Site,p.ActorId);
            if (gap.Length==0) continue;
            var cash=bank.Balance(p.ActorId);
            foreach (var bid in applications.Values)
            {
                string who=bid.ActorId;
                if (who==p.ActorId || bid.Site!=p.Site || bid.Good!=p.Good || bid.Due<q.Tick ||
                    !bank.Accepts(who,cash.Currency) ||
                    blockedLabor?.Invoke(who,p.ActorId,p.Site,bid.Wage)==true ||
                    blockedPair?.Invoke(p.ActorId,who,p.Site)==true ||
                    blockedPair?.Invoke(who,p.ActorId,p.Site)==true) continue;
                if (!workers.TryGetValue(who,out bool free))
                    workers[who]=free=!Hired(who) && !deliveries.Values.Any(d=>d.Carrier==who) && ready(who);
                if (!free) continue;
                var (loss,evidence)=waste(p,who);
                int n=Capacity(s,bid,loss,inputs,gap.Length);
                n=(int)Math.Min(n,Math.Min(cash.Amount,long.MaxValue-bank.Balance(who).Amount)/bid.Wage);
                if (n<=0) continue;
                var t=new Trade(q.EventId,"makeBatch",p.ActorId,q.Tick,p.EventId,who,p.Site,p.Good,n,
                    p.Price,bid.Wage*n,Tool:s.Tool,Waste:n*loss)
                    { BidId=bid.EventId,Study=loss==p.Waste?null:p.Study,Evidence=evidence };
                pairs.Add((t,(1L+loss)*inputs.Max(x=>x.UnitCost)+bid.Wage,social?.Recruit(p.ActorId,who,q.Tick)??50));
            }
        }
        var winner=pairs.OrderBy(r=>r.Batch.Price).ThenBy(r=>r.Cost).ThenByDescending(r=>r.Trust)
            .ThenBy(r=>r.Batch.Reference,StringComparer.Ordinal).ThenBy(r=>r.Batch.BidId,StringComparer.Ordinal)
            .FirstOrDefault().Batch;
        if (winner==null) return new("idle");
        var selected=shops[winner.Reference!];
        return new("ready",winner with { Proof=Proof(winner,selected) },
            selected.Company==null ? null : TakeInputs(Inputs(selected),winner.Units+winner.Waste));
    }

    private string Proof(Trade t,Shop s)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
        new { world, sequence=dropped+log.Count, terms=t with { Proof=null }, permit=Status(s), bid=CurrentBid(applications[t.BidId!]),
            input=s.Company==null?lots[s.Permit.Reference!]:null,tool=lots[t.Tool!],reports=Demand(t.Good!,t.Site!,t.ActorId).Take(t.Units) },
        EngineSession.Json)));

    // Restore checks historical terms, never the final cash balance or today's social preferences.
    private Shop CheckBatch(Trade t)
    {
        var s=shops[t.Reference!];
        var p=s.Permit;
        var bid=applications[t.BidId!];
        Check(!s.Closed && usedTools.GetValueOrDefault(s.Tool,-1)<t.Tick &&
            (t.Study==null)==(t.Evidence==null) && p.ActorId==t.ActorId && s.Tool==t.Tool && bid.ActorId==t.Other &&
            t.Other!=t.ActorId && t.Site==p.Site && t.Site==bid.Site && t.Good==p.Good && t.Good==bid.Good &&
            t.Price==p.Price && t.Tick<=bid.Due && t.Tick<=p.Due && t.Units is >0 and <=10000 &&
            t.Wage==t.Units*bid.Wage && t.Waste%t.Units==0 && Ready(s.Tool,p,s.Equipment) &&
            LastWork(bid.ActorId)<t.Tick && !Hired(bid.ActorId) && !deliveries.Values.Any(d=>d.Carrier==bid.ActorId));
        int loss=t.Waste/t.Units;
        Check((loss==p.Waste && t.Study==null || loss<p.Waste && t.Study!=null && t.Study==p.Study) &&
            t.Units<=Capacity(s,bid,loss,Inputs(s),Demand(t.Good!,t.Site!,t.ActorId).Length) &&
            t.Proof==Proof(t,s));
        return s;
    }

    private void CompleteBatch(Shop s,Trade t)
    {
        foreach (string who in Demand(t.Good!,t.Site!,t.ActorId).Take(t.Units)) served.Add((t.Good!,t.Site!,who));
        var p=s.Permit;
        decimal cost=t.Wage;
        foreach (var part in TakeInputs(Inputs(s),t.Units+t.Waste))
        {
            Remove(lots[part.LotId],part.Units);
            if (!lots.ContainsKey(part.LotId)) s.Company?.Costs.Remove(part.LotId);
            cost+=part.UnitCost*part.Units;
        }
        if (s.Company!=null) bases.Add(t.EventId,new(t.Units,cost));
        if (shiftsLeft.ContainsKey(t.BidId!) && --shiftsLeft[t.BidId!]==0) RemoveApplication(t.BidId!);
        var tool=lots[s.Tool];
        lots[tool.Id]=tool with { Condition=tool.Condition-1 };
        NameUse(t.EventId,t.Tick);
        lots.Add(t.EventId,new(t.EventId,t.ActorId,t.ActorId,t.Site!,t.Good!,t.Units));
        offers.Add(t.EventId,new(t.EventId,t.ActorId,t.EventId,t.Price,t.Units));
        production[t.EventId]=s;
        s.Produced+=t.Units;
        s.Expenses+=cost;
        freightTicks[t.Other!]=t.Tick;
        batchTicks[t.Other!]=t.Tick;
        usedTools[tool.Id]=t.Tick;
        batchTools[tool.Id]=t.Tick;
    }
}
