using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

// One mandate has at most one funded shipment. The host owns motion and evidence of failure.
public sealed record Procurement(string Id,string Buyer,string Good,string Destination,int Requested,int Remaining,
    string State,long Due,long Price,long Wage,string[] ExcludedSellers,string[] ExcludedWorkers,
    string? OrderId=null,string? Replacement=null,string? BidId=null,string? ReplacementBid=null);

internal sealed record Dispatch(string State,string Proof,string? Offer=null,string? Bid=null);

public sealed partial class EngineSession
{
    private bool CanHire(string actor,string site,long at,string? holder=null)
    {
        if (Departed(actor) || !CanWorkLifecycle(actor) || social?.Attending(actor,at)==true || commerce!.LastWork(actor)>=at ||
            ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(actor)) return false;
        if (identities!=null ? !identities.Allows(actor,"paidWork") : image.Identities!=null) return false;
        if (behavior!=null) return behavior.FreightReady(actor,site,identities) &&
            (holder==null || behavior.OnTimeline(actor)==behavior.OnTimeline(holder));
        if (holder!=null && image.Behavior?.Autonomy?.Minds.Any(m=>m.Profile.ActorId==holder)==true) return false;
        return image.Behavior?.Autonomy?.Minds.Any(m=>m.Profile.ActorId==actor)!=true &&
            image.Behavior?.Actors.Any(a=>a.ActorId==actor && a.Last?.State=="pending")!=true;
    }

    private void CheckProcurement(Trade t,Commerce book)
    {
        bool policy=t.Kind is "procure" or "restock" or "freightBid" or "source" or "withdrawBid" or "stopProcurement"
            or "carrierFailed" or "supplierFailed";
        bool shipment=t.Reference!=null && book.Managed(t.Reference) &&
            t.Kind is "pickup" or "move" or "deliver" or "handover" or "cancel";
        if (!policy && !shipment) return;
        CheckParkedClock(t.Tick);
        if (economy==null) throw new ArgumentException("Enable economy for funded procurement.");
        if (t.Kind=="freightBid" && ((identities!=null ? !identities.Allows(t.ActorId,"paidWork") : image.Identities!=null) || !CanWorkLifecycle(t.ActorId)))
            throw new ArgumentException("A willing worker with paidWork is required.");
        if (t.Kind=="procure" && (identities!=null ? identities.Resolve(new(ActorId:t.ActorId))==null : image.Identities!=null))
            throw new ArgumentException("Unknown buyer.");
        if (!shipment || t.Kind=="cancel") return;
        if (book.LastWork(t.ActorId)>=t.Tick ||
            t.Kind=="handover" && !CanHire(t.Other!,t.Site!,t.Tick) ||
            t.Kind!="handover" && !CanHire(t.ActorId,book.Location(t),t.Tick))
            throw new ArgumentException("Unavailable carrier or conflicting labor.");
    }
}

internal sealed partial class Behavior
{
    internal bool FreightReady(string actor,string place,ActorIdentities? ids=null)
    {
        if (actors.GetValueOrDefault(actor)?.Last?.State=="pending") return false;
        if (!minds.TryGetValue(actor,out var m)) return true;
        return m.Place==place && m.RetiredAt==null && m.Step==null && m.BusyAt!=tick &&
            !HasSustainedOccupancy(actor) &&
            !carrying.ContainsKey(actor) && !HasActiveCommitment(m,tick,ids?.Resolve(new(ActorId:actor)));
    }
}

internal sealed partial class Commerce
{
    private sealed class Mandate(Trade policy)
    {
        public Trade Policy { get; }=policy;
        public static Trade Of(Trade restock)=>restock with { Kind="procure",Reference=null,Waste=0,BidId=null,Study=null,Evidence=null };
        public int Remaining=policy.Units;
        public string State="waiting";
        public string? Order;
        public Trade? Hire;
        public Trade? Relief;
        public long? Pickup;
        public readonly HashSet<string> FailedSellers=new(StringComparer.Ordinal);
        public readonly HashSet<string> FailedWorkers=new(StringComparer.Ordinal);
        public Procurement View()=>new(Policy.EventId,Policy.ActorId,Policy.Good!,Policy.Site!,Policy.Units,
            Remaining,State,Policy.Due!.Value,Policy.Price,Policy.Wage,
            FailedSellers.Order(StringComparer.Ordinal).ToArray(),FailedWorkers.Order(StringComparer.Ordinal).ToArray(),
            Order,Relief?.ActorId,Hire?.EventId,Relief?.EventId);
    }

    private readonly Dictionary<string,Mandate> plans=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Mandate> managedOrders=new(StringComparer.Ordinal);
    private readonly Dictionary<string,long> freightTicks=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Trade> bids=new(StringComparer.Ordinal);
    private void CheckLaborTick(string actor,long at,bool managed) =>
        Check(managed ? LastWork(actor)<at : !freightTicks.TryGetValue(actor,out long last) || last<at);

    internal bool Managed(string order)=>managedOrders.ContainsKey(order);
    private IEnumerable<string> ProcurementOwners()=>plans.Values
        .Where(p=>p.State is not ("fulfilled" or "stopped")).Select(p=>p.Policy.ActorId)
        .Concat(bids.Values.Select(b=>b.ActorId))
        .Concat(managedOrders.Values.Where(p=>p.Relief!=null).Select(p=>p.Relief!.ActorId));

    internal bool Hired(string who)=>managedOrders.Values.Any(p=>
        p.Hire?.ActorId==who || p.Relief?.ActorId==who);

    private static bool Simple(Trade t)=>t.Reference!=null && t==new Trade(t.EventId,t.Kind,t.ActorId,t.Tick,t.Reference);

    private bool FitsBid(Mandate plan,Trade bid,string site,string seller,long now)
    {
        var p=plan.Policy;
        return bid.Site==site && bid.Destination==p.Site && bid.Good==p.Good &&
            bid.Units>=plan.Remaining && bid.Wage<=p.Wage && bid.Due>=p.Due &&
            bid.ActorId!=p.ActorId && bid.ActorId!=seller && !plan.FailedWorkers.Contains(bid.ActorId) &&
            LastWork(bid.ActorId)<now && !Hired(bid.ActorId) && !deliveries.Values.Any(j=>j.Carrier==bid.ActorId) &&
            p.Due!.Value-now>=bid.Transit!.Value+1L;
    }

    // Choose a pair, never pay the cheapest seller before checking the route and worker.
    private Dispatch Decide(Trade t,Mandate plan,AccountLedger bank,Social? social,
        Func<string,string,string?,bool>? eligible,Func<string,bool>? absent,bool restore,Dispatch? saved,
        Func<string,string,string?,string?,bool>? blockedTrade=null,
        Func<string,string,string?,long,bool>? blockedLabor=null,
        Func<string,string,string?,bool>? blockedPair=null)
    {
        var p=plan.Policy;
        Check(Simple(t) && t.ActorId==p.ActorId && plan.State is not ("fulfilled" or "stopped"));
        var job=plan.Order==null ? null : deliveries[plan.Order];
        var wallet=bank.Balance(p.ActorId);
        Dispatch Result(string state,Offer? offer=null,Trade? bid=null)
        {
            string proof=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { world,t,p,prior=plan.View(),job,state,offer,bid },EngineSession.Json)));
            var result=new Dispatch(state,proof,offer?.Id,bid?.EventId);
            Check(!restore || saved==result);
            return result;
        }
        if (t.Tick>p.Due) return Result("expired");
        if (job!=null && plan.State!="stranded") return Result("unchanged");
        bool Valid(Offer o)=>o.Seller!=p.ActorId && o.Price<=p.Price && o.Units>=plan.Remaining &&
            (!restocks.TryGetValue(p.EventId,out var restock) || !Equipment(restock,plan) || lots[o.LotId].Condition==100) &&
            lots[o.LotId].Good==p.Good && !plan.FailedSellers.Contains(o.Seller) &&
            bank.Balance(o.Seller).Currency==wallet.Currency;
        // Historical availability and personal preferences can change. Replay the bound decision,
        // checking its terms, bid, goods and exact debit against the two journals.
        if (restore)
        {
            Check(saved!=null);
            if (saved!.Bid==null)
            {
                Check(saved.State is "noSupplier" or "noCarrier" or "unfunded");
                return Result(saved.State);
            }
            var bid=bids[saved.Bid];
            Check(bank.Balance(bid.ActorId).Currency==wallet.Currency);
            if (job!=null)
            {
                Check(FitsBid(plan,bid,job.Site,job.Seller,t.Tick));
                return Result(job.Picked?"handover":"rehired",bid:bid);
            }
            var o=offers[saved.Offer!];
            Check(Valid(o) && FitsBid(plan,bid,lots[o.LotId].Site,o.Seller,t.Tick));
            return Result("ordered",o,bid);
        }
        int Preference(string actor)=>social?.Preference(p.ActorId,actor,t.Tick)??50;
        var willing=bids.Values.Where(b=>bank.Accepts(b.ActorId,wallet.Currency) &&
            eligible!(b.ActorId,b.Site!,job?.Picked==true?job.Carrier:null) &&
            blockedLabor?.Invoke(b.ActorId,p.ActorId,b.Site,b.Wage)!=true &&
            blockedLabor?.Invoke(b.ActorId,p.ActorId,p.Site,b.Wage)!=true &&
            blockedPair?.Invoke(p.ActorId,b.ActorId,b.Site)!=true &&
            blockedPair?.Invoke(p.ActorId,b.ActorId,p.Site)!=true).OrderByDescending(b=>Preference(b.ActorId))
            .ThenBy(b=>b.Wage).ThenBy(b=>b.EventId,StringComparer.Ordinal).ToLookup(b=>b.Site!,StringComparer.Ordinal);
        Trade? Candidate(string site,string seller)=>willing[site].FirstOrDefault(b=>FitsBid(plan,b,site,seller,t.Tick));
        if (job!=null)
        {
            var relief=Candidate(job.Site,job.Seller);
            return relief==null ? Result("noCarrier") : Result(job.Picked?"handover":"rehired",bid:relief);
        }
        var suppliers=offers.Values.Where(o=>bank.Accepts(o.Seller,wallet.Currency) && Valid(o) &&
            !absent!(o.Seller) &&
            blockedTrade?.Invoke(p.ActorId,o.Seller,lots[o.LotId].Site,p.Good)!=true &&
            blockedTrade?.Invoke(o.Seller,p.ActorId,lots[o.LotId].Site,p.Good)!=true).ToArray();
        if (suppliers.Length==0) return Result("noSupplier");
        var pair=suppliers.Select(o=>(offer:o,hire:Candidate(lots[o.LotId].Site,o.Seller)))
            .Where(x=>x.hire!=null).OrderBy(x=>x.offer.Price)
            .ThenByDescending(x=>Preference(x.offer.Seller)).ThenByDescending(x=>Preference(x.hire!.ActorId))
            .ThenBy(x=>x.hire!.Wage).ThenBy(x=>x.offer.Id,StringComparer.Ordinal)
            .ThenBy(x=>x.hire!.EventId,StringComparer.Ordinal).FirstOrDefault();
        if (pair.hire==null) return Result("noCarrier");
        if ((decimal)pair.offer.Price+p.Wage>wallet.Amount/plan.Remaining) return Result("unfunded");
        return Result("ordered",pair.offer,pair.hire);
    }

    private void ApplyPolicy(Trade t,AccountLedger bank,Dispatch? result)
    {
        string id=t.EventId,who=t.ActorId,key=t.Reference??"";
        switch(t.Kind)
        {
            case "procure":
            case "freightBid":
                bool hire=t.Kind=="freightBid";
                Check(t.Good!=null && t.Site!=null && t.Units>0 && t.Wage>0 && t.Due>t.Tick &&
                    t.Reference==null && t.Other==null && t.Tool==null && t.InterestBps==0 && t.Waste==0);
                _=bank.Balance(who);
                if (hire)
                {
                    ModuleCatalog.CheckId(t.Destination,"destination");
                    Check(t.Transit is >=1 and <=10000 && t.Price==0);
                    BidLimit.Require(bids.Count);
                    bids.Add(id,t);
                }
                else
                {
                    Check(t.Price>0);
                    MandateLimit.Require(OpenMandates);
                    plans.Add(id,new(t));
                }
                break;
            case "withdrawBid":
                Check(Simple(t));
                if (bids.TryGetValue(key,out var old))
                {
                    Check(old.ActorId==who);
                    bids.Remove(key);
                }
                else
                {
                    var reserved=managedOrders.Values.SingleOrDefault(p=>p.Relief?.EventId==key);
                    Check(reserved?.Relief?.ActorId==who);
                    reserved!.Relief=null;
                    reserved.State="stranded";
                }
                break;
            case "stopProcurement":
                var stop=plans[key];
                Check(Simple(t) && stop.Policy.ActorId==who && stop.Order==null && stop.State is not ("stopped" or "fulfilled"));
                stop.State="stopped";
                break;
            case "carrierFailed":
                var failed=managedOrders[key];
                Check(Simple(t) && failed.State=="ordered" && failed.Hire?.ActorId==who);
                failed.FailedWorkers.Add(who);
                failed.State="stranded";
                break;
            case "source":
                var active=plans[key];
                if (result!.State=="unchanged") break;
                if (result.Bid==null)
                {
                    if (active.Order==null || result.State=="expired") active.State=result.State;
                    break;
                }
                var worker=bids[result.Bid];
                bids.Remove(result.Bid);
                if (result.State=="handover")
                {
                    active.Relief=worker;
                    active.State="handover";
                }
                else
                {
                    deliveries[active.Order!]=deliveries[active.Order!] with { Carrier=worker.ActorId };
                    active.Hire=worker;
                    active.State="ordered";
                }
                break;
        }
    }

    private void Book(Mandate plan,string order,Dispatch result)
    {
        plan.Order=order;
        plan.Hire=bids[result.Bid!];
        bids.Remove(result.Bid!);
        plan.State="ordered";
        managedOrders.Add(order,plan);
    }

    private static void CheckShipment(Trade t,Mandate p,Cargo job)
    {
        if (t.Kind=="cancel") return;
        Check(t.Tick<=job.Due);
        if (t.Kind=="handover")
        {
            Check(p.State=="handover" && p.Relief?.ActorId==t.Other &&
                job.Due-t.Tick>=p.Relief!.Transit!.Value+1L);
            return;
        }
        Check(p.State=="ordered" && p.Hire?.ActorId==t.ActorId);
        if (t.Kind=="pickup") Check(job.Due-t.Tick>=p.Hire!.Transit!.Value+1L);
        if (t.Kind=="move" && t.Site==job.Destination)
            Check(p.Pickup is long start && t.Tick-start>=p.Hire!.Transit!.Value);
        if (t.Kind=="deliver") Check(p.Pickup is long at && t.Tick-at>=p.Hire!.Transit!.Value+1L);
    }

    private static void ConfirmRelief(Mandate p,long tick)
    {
        p.Hire=p.Relief;
        p.Relief=null;
        p.State="ordered";
        p.Pickup=tick;
    }

    private void CancelShipment(Mandate p,Cargo job,bool failure)
    {
        if (failure) p.FailedSellers.Add(job.Seller);
        p.State=failure?"waiting":"stopped";
        p.Order=null;
        p.Hire=p.Relief=null;
        p.Pickup=null;
        managedOrders.Remove(job.Id);
    }

    private void CreditShipment(Mandate p,Cargo job,int units)
    {
        p.Remaining-=units;
        if (p.Remaining!=0) return;
        p.State="fulfilled";
        p.Order=null;
        p.Hire=null;
        managedOrders.Remove(job.Id);
    }
}
