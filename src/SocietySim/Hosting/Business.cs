namespace SocietySim.Hosting;

// Money is in the owner's currency. Limits cover purchases, never permission to mint stock.
public sealed record BusinessPolicy(long MaxInput,long MaxTool,long Freight,long Budget,int LossLimit,int DeliveryTicks);
public sealed record EmploymentTerm(string PermitId,int Shifts);
public sealed record BusinessQuery(string EventId,string PermitId,long Tick);
public sealed record BusinessDecision(string State,Trade? Next=null);
public sealed record MaterialUse(string LotId,int Units,long UnitCost);
public sealed record BusinessStatus(string Input,string Equipment,string CurrentTool,long Spent,int Losses,
    string? PendingId,string? ClosedBecause,MaterialUse[] Materials);

public sealed partial class EngineSession
{
    public BusinessDecision PlanBusiness(BusinessQuery request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var book=Enabled(commerce,"commerce");
        var bank=Enabled(economy,"economy");
        CheckParkedClock(request.Tick);
        if (behavior!=null && request.Tick!=behavior.Now || social?.Tick>request.Tick ||
            institution?.Tick>request.Tick || CoalitionsTick>request.Tick || NetworkTick>request.Tick)
            throw new ArgumentException("Use the shared tick.");
        return book.Review(request,bank,forecast:(p,who)=>
        {
            if (Departed(who) || NetworkInTransit(who) || ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(who) ||
                (identities!=null ? !identities.Allows(who,"paidWork") : image.Identities!=null)) return null;
            return MeasuredWaste(p,who,request.Tick,forecast:true);
        });
    }
}

internal sealed partial class Commerce
{
    private sealed class Business(Trade grant,string input,string equipment)
    {
        internal readonly string Input=input, Equipment=equipment;
        internal string Tool=grant.Tool!;
        internal readonly Dictionary<string,long> Costs=new(StringComparer.Ordinal) { [grant.Reference!]=grant.UnitCost!.Value };
        internal long Spent;
        internal int Losses;
        internal string? Reason;
        internal Mandate? Supply;
        internal bool Waiting=>Supply!=null && Supply.State is not ("stopped" or "fulfilled");
    }
    private sealed record Sale(int Units,decimal Cost);

    // Only output that actually changed hands realizes a result. Returns retain their original basis.
    private readonly Dictionary<string,Sale> bases=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Sale> selling=new(StringComparer.Ordinal);
    private readonly HashSet<string> recognized=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Shop> restocks=new(StringComparer.Ordinal);
    private readonly Dictionary<string,int> shiftsLeft=new(StringComparer.Ordinal);

    private void CloseShop(Shop s,string reason)
    {
        s.Closed=true;
        if (s.Company is {} b)
        {
            b.Reason=reason;
            if (b.Waiting && b.Supply!.Order==null) b.Supply.State="stopped";
            foreach (var bid in applications.Values.Where(a=>a.Term?.PermitId==s.Permit.EventId).ToArray())
                RemoveApplication(bid.EventId);
        }
        foreach (var o in offers.Values.Where(o=>production.GetValueOrDefault(o.LotId)==s && o.Id==o.LotId).ToArray())
            offers.Remove(o.Id);
    }

    private void CreditSale(Shop s,Cargo job,int units)
    {
        decimal earned=(decimal)job.Price*units;
        s.Revenue+=earned;
        if (selling.TryGetValue(job.Id,out var sale))
        {
            // Price is fixed per order. Compare against proportional cost without rounding,
            // recognizing the order once even if the host splits its delivery callbacks.
            if (!s.Closed && recognized.Add(job.Id))
            {
                var b=s.Company!;
                b.Losses=(decimal)job.Price*sale.Units<sale.Cost ? b.Losses+1 : 0;
                if (b.Losses>=s.Permit.Business!.LossLimit) CloseShop(s,"realizedLoss");
            }
            if (job.Units==units) { selling.Remove(job.Id); recognized.Remove(job.Id); }
        }
    }

    private void RemoveApplication(string id)
    {
        applications.Remove(id);
        shiftsLeft.Remove(id);
    }

    private void Enlist(Trade t)
    {
        if (t.Term is not {} term) return;
        ModuleCatalog.CheckId(term.PermitId,"permit");
        var s=shops[term.PermitId];
        var p=s.Permit;
        Check(!s.Closed && s.Company!=null && t.ActorId!=p.ActorId && p.Site==t.Site &&
            p.Good==t.Good && t.Wage<=p.Wage && t.Due<=p.Due && term.Shifts is >0 and <=10000);
        shiftsLeft.Add(t.EventId,term.Shifts);
    }

    private Trade CurrentBid(Trade bid)=>bid.Term is {} term ?
        bid with { Term=term with { Shifts=shiftsLeft[bid.EventId] } } : bid;
    private static bool Matches(Trade offer,Trade permit)=>offer.Term==null || offer.Term.PermitId==permit.EventId;

    private bool Assigned(string id)=>shops.Values.Any(s=>!s.Closed &&
        (s.Tool==id || (s.Company?.Costs.ContainsKey(id)??(s.Permit.Reference==id))));

    private MaterialUse[] Inputs(Shop s)
    {
        var p=s.Permit;
        if (s.Company==null) return Ready(p.Reference!,p)
            ? [new(p.Reference!,lots[p.Reference!].Units,p.UnitCost!.Value)] : [];
        // Dictionary insertion order changes on removal, so use a stable explicit order.
        return s.Company.Costs.Where(x=>Ready(x.Key,p)).OrderBy(x=>x.Key,StringComparer.Ordinal)
            .Select(x=>new MaterialUse(x.Key,lots[x.Key].Units,x.Value)).ToArray();
    }

    private static MaterialUse[] TakeInputs(MaterialUse[] supplies,int needed)
    {
        var uses=new List<MaterialUse>();
        foreach (var part in supplies)
        {
            int n=Math.Min(needed,part.Units);
            uses.Add(part with { Units=n });
            needed-=n;
            if (needed==0) return uses.ToArray();
        }
        throw new ArgumentException("Insufficient workshop inventory.");
    }

    private WorkshopStatus Status(Shop s)
    {
        if (s.Company is not {} b) return s.View();
        return s.View() with { Business=new(b.Input,b.Equipment,b.Tool,b.Spent,b.Losses,
            b.Waiting?b.Supply!.Policy.EventId:null,b.Reason,Inputs(s)) };
    }

    private static void StartCompany(Shop s,Lot input,Lot tool)
    {
        if (s.Permit.Business is not {} terms) return;
        Check(terms.MaxInput is >0 and <=1000000000 && terms.MaxTool is >0 and <=1000000000 &&
            terms.Freight is >0 and <=1000000000 && terms.Budget>0 &&
            terms.LossLimit is >0 and <=10000 && terms.DeliveryTicks is >=3 and <=10000 &&
            input.Good!=tool.Good && s.Permit.Good!=tool.Good && tool.Units==1);
        s.Company=new(s.Permit,input.Good,tool.Good);
    }

    private static bool Equipment(Shop s,Mandate plan)=>plan.Policy.Good==s.Company!.Equipment;

    // Determine the next shortage from material actually available. A permit can have only one
    // live procurement mandate. The host schedules this query but never selects its carrier.
    internal string? Supplying(string? planId)=>planId==null ? null : restocks.GetValueOrDefault(planId)?.Permit.EventId;

    internal BusinessDecision Review(BusinessQuery q,AccountLedger bank,bool replay=false,
        Trade? historical=null,Func<Trade,string,(int Waste,MethodEvidence? Evidence)?>? forecast=null)
    {
        ModuleCatalog.CheckId(q.EventId,"event");
        ModuleCatalog.CheckId(q.PermitId,"permit");
        Check(!log.ContainsKey(q.EventId) && q.Tick>=Tick && q.Tick<=1_000_000_000_000);
        var s=shops[q.PermitId];
        var b=s.Company??throw new ArgumentException("Permit has no business policy.");
        var p=s.Permit;
        var limits=p.Business!;
        var pending=b.Waiting ? b.Supply : null;
        Trade Pulse(string kind)=>new(q.EventId,kind,p.ActorId,q.Tick,pending!.Policy.EventId);
        if (pending?.Order!=null)
            return pending.State=="stranded" && q.Tick<=pending.Policy.Due
                ? new("replaceCarrier",Pulse("source")) : new("inTransit");
        BusinessDecision Pause(string state)=>pending==null ? new(state) : new(state,Pulse("stopProcurement"));
        if (s.Closed) return new("closed");
        if (p.Due<q.Tick || p.Units==s.Produced)
        {
            if (offers.Values.Any(o=>production.GetValueOrDefault(o.LotId)==s))
                return Pause("sellThrough");
            return new("retire",new(q.EventId,"shutWorkshop",p.ActorId,q.Tick,q.PermitId));
        }
        if (pending!=null && q.Tick>pending.Policy.Due) return Pause("timeout");
        if (Demand(p.Good!,p.Site!,p.ActorId).Length==0) return Pause("noDemand");
        var inputs=Inputs(s);
        bool replaceTool=!Ready(s.Tool,p);
        int available=inputs.Sum(x=>x.Units);
        string currency=bank.Balance(p.ActorId).Currency;
        var original=pending==null?null:log[pending.Policy.EventId].Input;
        if (forecast==null) historical??=original;
        var candidates=new List<(Trade Bid,int Waste,MethodEvidence? Evidence,int Trips)>();
        foreach (var a in applications.Values)
        {
            if (a.ActorId==p.ActorId || a.Site!=p.Site || a.Good!=p.Good || a.Wage>p.Wage || !Matches(a,p) ||
                bank.Balance(a.ActorId).Currency!=currency || !replay && bank.Protected(a.ActorId)) continue;
            int loss;
            MethodEvidence? evidence;
            if (forecast!=null)
            {
                if (forecast(p,a.ActorId) is not {} known) continue;
                (loss,evidence)=known;
            }
            else
            {
                if (historical==null || a.EventId!=historical.BidId) continue;
                loss=historical.Waste;
                evidence=historical.Evidence;
                Check(loss==p.Waste && evidence==null && historical.Study==null ||
                    loss<p.Waste && evidence!=null && p.Study!=null && historical.Study==p.Study);
            }
            int trips=(replaceTool?1:0)+(available<=loss?1:0);
            if (evidence?.Until<=q.Tick+3L*trips)
            {
                // Price the ordinary process if the lesson cannot survive even the fastest delivery.
                loss=p.Waste;
                evidence=null;
                trips=(replaceTool?1:0)+(available<=loss?1:0);
            }
            if (a.Due>=q.Tick+3L*trips) candidates.Add((a,loss,evidence,trips));
        }
        if (candidates.Count==0) return Pause("noWorker");
        var best=candidates.OrderBy(c=>c.Waste).ThenByDescending(c=>c.Bid.Due)
            .ThenBy(c=>c.Bid.EventId,StringComparer.Ordinal).First();
        int gross=1+best.Waste;
        int missing=Math.Max(0,gross-available);
        if (!replaceTool && missing==0) return Pause("supplied");
        if (p.Due<q.Tick+3L*best.Trips) return Pause("tooLate");
        if (original!=null && (original.BidId!=best.Bid.EventId || original.Evidence!=best.Evidence ||
            original.Waste!=best.Waste)) return Pause("requirementsChanged");
        if (replaceTool && lots.TryGetValue(s.Tool,out var machine) && machine.Owner==p.ActorId &&
            machine.Condition>0) return Pause("equipmentCommitted");
        if (pending!=null && (Equipment(s,pending)!=replaceTool ||
            pending.Remaining!=(replaceTool?1:missing))) return Pause("requirementsChanged");
        long lastUse=Math.Min(p.Due!.Value,best.Bid.Due!.Value);
        if (best.Evidence?.Until is long expiry) lastUse=Math.Min(lastUse,expiry-1);
        long latest=lastUse-3L*(best.Trips-1);
        long due=pending?.Policy.Due??Math.Min(latest,q.Tick+limits.DeliveryTicks);
        if (due-q.Tick<3) return Pause("tooLate");
        long raw=limits.MaxInput+limits.Freight;
        long tool=replaceTool?limits.MaxTool+limits.Freight:0;
        long reserve=raw*missing+tool;
        if (limits.Budget-b.Spent<reserve) return Pause("budget");
        if (!replay && bank.Balance(p.ActorId).Amount<reserve+p.Wage) return Pause("unfunded");
        long material=Math.Max(raw,inputs.Length==0 ? 0 : inputs.Max(x=>x.UnitCost));
        // A new tool must be recoverable within the authorized remaining output at one unit per shift.
        long use=Math.Min(100,p.Units-s.Produced);
        if ((p.Price-p.Wage-material*gross)*use<=tool) return Pause("noMargin");
        if (pending!=null) return new("source",Pulse("source"));
        return new(replaceTool?"equipment":"materials",new(q.EventId,"restock",p.ActorId,q.Tick,
            q.PermitId,Site:p.Site,Good:replaceTool?b.Equipment:b.Input,Units:replaceTool?1:missing,
            Price:replaceTool?limits.MaxTool:limits.MaxInput,Wage:limits.Freight,Due:due,Waste:best.Waste)
            { BidId=best.Bid.EventId,Evidence=best.Evidence,Study=best.Evidence==null?null:p.Study });
    }

    private void Restock(Trade t,AccountLedger bank,bool replay)
    {
        var s=shops[t.Reference!];
        Check(Review(new(t.EventId,t.Reference!,t.Tick),bank,replay,t).Next==t);
        var mandate=t with { Kind="procure",Reference=null,Waste=0,BidId=null,Study=null,Evidence=null };
        ApplyPolicy(mandate,bank,null);
        restocks.Add(t.EventId,s);
        s.Company!.Supply=plans[t.EventId];
    }

    private void ReceiveSupply(Mandate plan,Cargo job,Lot lot)
    {
        if (!restocks.TryGetValue(plan.Policy.EventId,out var s)) return;
        var b=s.Company!;
        long unit=job.Price+job.Wage;
        b.Spent+=unit*lot.Units;
        if (Equipment(s,plan))
        {
            b.Tool=lot.Id;
            s.Expenses+=unit;
        }
        else b.Costs[lot.Id]=unit;
    }
}
