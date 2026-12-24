using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record SettlementRequest(string EventId, string ActorId, long Tick, string Priority, string Authority);
public sealed record SettlementConsent(string Priority, string Authority, string Token);
public sealed record SettledClaim(string EventId, long Paid, long Loss);
public sealed record DebtClaim(string Id, string Kind, string Creditor, long Due, bool Defaulted,
    long Balance, long Paid, long Loss);
public sealed record DebtPlan(SettlementRequest Request, string Currency, long Available, DebtClaim[] Claims, string Token);

public sealed partial class EngineSession
{
    public DebtPlan PreviewSettlement(SettlementRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckSettlementClock(request.ActorId,request.Tick);
        return Enabled(commerce,"commerce").Preview(request, Enabled(economy,"economy"));
    }

    private void CheckSettlementClock(string actor,long at)
    {
        ModuleCatalog.CheckId(actor,"debtor");
        if (Departed(actor) || NetworkInTransit(actor) || behavior!=null && behavior.Now!=at ||
            image.Behavior!=null && image.Behavior.Tick!=at ||
            (social?.Tick??image.Social?.Events.LastOrDefault()?.Tick??0)>at ||
            (institution?.Tick??0)>at || NetworkTick>at)
            throw new ArgumentException("Use an active debtor and the current shared tick.");
    }

    // The two ordered journals must agree, even when a provider is parked. A zero-cash
    // discharge still needs a receipt at the correct point among other money movements.
    private static void ValidateSettlementHistory(Image image)
    {
        var transactions=image.Commerce?.Events??[];
        var journal=image.Economy?.Transfers??[];
        if (!transactions.Any(x=>x.Input.Kind=="settleDebts") &&
            !journal.Any(p=>p.Port is "settlement" or "trade" || p.Settlement!=null)) return;
        var positions=new Dictionary<string,int>(StringComparer.Ordinal);
        int settlements=0;
        for (int i=0;i<transactions.Length;i++)
        {
            var request=transactions[i].Input;
            positions.Add(AccountLedger.TransferKey(request.EventId),i);
            if (request.Kind=="settleDebts") settlements++;
        }
        int last=-1;
        foreach (var row in journal)
        {
            if (row.Port is not ("trade" or "settlement")) continue;
            string key=row.EventId.EndsWith("/pay",StringComparison.Ordinal) ? row.EventId[..^4] : row.EventId;
            if (row.Workday!=null || !positions.TryGetValue(key,out int index) || index<last ||
                (row.Port=="settlement")!=(transactions[index].Input.Kind=="settleDebts"))
                throw new InvalidDataException("Inconsistent market payment order.");
            if (row.Port=="settlement") settlements--;
            last=index;
        }
        if (settlements!=0) throw new InvalidDataException("Missing or orphaned settlement.");
    }
}

internal sealed partial class Commerce
{
    private readonly HashSet<string> authorizations=new(StringComparer.Ordinal);

    internal DebtPlan Preview(SettlementRequest request,AccountLedger bank,DebtPlan? prior=null)
    {
        ModuleCatalog.CheckId(request.EventId,"event");
        ModuleCatalog.CheckId(request.Authority,"authority");
        ModuleCatalog.CheckId(request.ActorId,"debtor");
        Check(request.Tick>=Tick &&
            request.Priority is "equal" or "depositsFirst" &&
            !log.ContainsKey(request.EventId) && !authorizations.Contains(request.Authority));
        var debtor=bank.Balance(request.ActorId);
        long available=prior?.Available??debtor.Amount;
        var claims=loans.Values.Where(x=>x.Debtor==request.ActorId && x.Kind!="equity" &&
                x.Balance>0 && x.Due<request.Tick)
            .OrderBy(x=>x.Id,StringComparer.Ordinal)
            .Select(x=>new DebtClaim(x.Id,x.Kind,x.Creditor,x.Due,x.Defaulted,x.Balance,0,x.Balance)).ToArray();
        if (claims.Aggregate(BigInteger.Zero,(sum,c)=>sum+c.Balance)<=available)
            throw new ArgumentException("Settlement requires overdue debt greater than available cash.");
        long remaining=available;
        foreach (var tier in Enumerable.Range(0,claims.Length)
            .GroupBy(i=>request.Priority=="depositsFirst" && claims[i].Kind!="deposit" ? 1 : 0)
            .OrderBy(g=>g.Key))
        {
            if (remaining==0) break;
            var total=tier.Aggregate(BigInteger.Zero,(sum,i)=>sum+claims[i].Balance);
            long pool=(long)BigInteger.Min(total,remaining);
            long remainder=pool;
            var fractions=new List<(int Index,BigInteger Fraction)>();
            foreach (int i in tier)
            {
                var claim=claims[i];
                long paid=(long)BigInteger.DivRem((BigInteger)pool*claim.Balance,total,out var fraction);
                claims[i]=claim with { Paid=paid,Loss=claim.Balance-paid };
                remainder-=paid;
                fractions.Add((i,fraction));
            }
            // Largest fractional remainder first, with ordinal agreement ID for exact ties.
            foreach (var (i,_) in fractions.OrderByDescending(f=>f.Fraction).ThenBy(f=>f.Index).Take(checked((int)remainder)))
                claims[i]=claims[i] with { Paid=claims[i].Paid+1,Loss=claims[i].Loss-1 };
            remaining-=pool;
        }
        var data=JsonSerializer.SerializeToUtf8Bytes(new { version=1,world,request,debtor.Currency,available,claims },EngineSession.Json);
        var plan=new DebtPlan(request,debtor.Currency,available,claims,Convert.ToHexString(SHA256.HashData(data)));
        if (prior==null) bank.PrepareCredits(plan);
        return plan;
    }

    private void SettleDebts(Trade t,AccountLedger bank,bool replay)
    {
        var consent=t.Settlement??throw new ArgumentException("Preview the settlement and supply host authority first.");
        Check(t==new Trade(t.EventId,"settleDebts",t.ActorId,t.Tick){ Settlement=consent });
        var request=new SettlementRequest(t.EventId,t.ActorId,t.Tick,consent.Priority,consent.Authority);
        var prior=replay ? bank.Settlement(t.EventId) : null;
        var plan=Preview(request,bank,prior);
        Check(plan.Token==consent.Token);
        if (prior==null) bank.Distribute(plan);
        else if (prior with { Claims=plan.Claims }!=plan || !plan.Claims.SequenceEqual(prior.Claims))
            throw new InvalidDataException("Settlement does not match the accepted terms.");
        foreach (var c in plan.Claims)
            loans[c.Id]=loans[c.Id] with { Balance=0,Defaulted=c.Defaulted || c.Loss>0,
                Settlement=new(t.EventId,c.Paid,c.Loss) };
        authorizations.Add(consent.Authority);
    }
}

internal sealed partial class AccountLedger
{
    internal int TradePaymentCount => ordered.Count(p=>p.Port=="trade");
    // What a trade paid, and what it paid a carrier.
    internal (LedgerPayment? Paid,LedgerPayment? Wage) TradePayment(string id)
    {
        string key=TransferKey(id);
        return (transfers.GetValueOrDefault((false,key,"trade")),transfers.GetValueOrDefault((false,key+"/pay","trade")));
    }

    // Drops the payments of trades that are gone. What they moved stays in the balances, which a save then holds as they are.
    internal void Forget(IEnumerable<string> trades)
    {
        var keys=new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in trades)
        {
            string key=TransferKey(id);
            keys.Add(key);
            // Only an order holds coins under its own name. A caravan can hold some under the name of any other trade.
            if (transfers.TryGetValue((false,key,"trade"),out var paid) && paid.Order==id) escrow.Remove(id);
        }
        int before=ordered.Count;
        ordered.RemoveAll(p=>p.Port is "trade" or "settlement" &&
            keys.Contains(p.EventId.EndsWith("/pay",StringComparison.Ordinal) ? p.EventId[..^4] : p.EventId) &&
            transfers.Remove((false,p.EventId,p.Port)));
        if (ordered.Count==before) return;
        foldedTransfers=More(foldedTransfers,before-ordered.Count);
        balancesOnly=true;
    }

    internal static string TransferKey(string id) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)));

    internal DebtPlan Settlement(string id) =>
        transfers.GetValueOrDefault((false,TransferKey(id),"settlement"))?.Settlement
        ?? throw new InvalidDataException("Missing settlement journal entry.");

    // Work on copies of touched balances only. A repeated creditor can overflow in aggregate.
    internal Dictionary<string,long> PrepareCredits(DebtPlan plan)
    {
        string debtor=plan.Request.ActorId;
        if (!Accepts(debtor,plan.Currency) || Balance(debtor).Amount!=plan.Available || plan.Claims.Length==0)
            throw new InvalidDataException("Settlement does not match spendable cash.");
        var credits=new Dictionary<string,long>(StringComparer.Ordinal);
        long remaining=plan.Available;
        foreach (var c in plan.Claims)
        {
            if (c==null || c.Creditor==debtor || !Accepts(c.Creditor,plan.Currency) ||
                c.Paid<0 || c.Paid>remaining || c.Loss<0 || c.Balance<=0 || c.Balance-c.Paid!=c.Loss)
                throw new InvalidDataException("Invalid settlement allocation.");
            remaining-=c.Paid;
            credits[c.Creditor]=checked(credits.GetValueOrDefault(c.Creditor,balances[c.Creditor])+c.Paid);
        }
        if (remaining!=0) throw new InvalidDataException("Settlement did not distribute the entire pool.");
        return credits;
    }

    private static LedgerPayment Receipt(DebtPlan plan) =>
        new(TransferKey(plan.Request.EventId),plan.Request.ActorId,plan.Request.ActorId,plan.Available,
            Port:"settlement") { Settlement=plan };

    internal void Distribute(DebtPlan plan) => ApplySettlement(Receipt(plan));

    private bool ApplySettlement(LedgerPayment payment)
    {
        var key=(false,payment.EventId,"settlement");
        var plan=payment.Settlement;
        if (plan==null || payment!=Receipt(plan) || transfers.ContainsKey(key))
            throw new InvalidDataException("Inconsistent settlement receipt.");
        var credits=PrepareCredits(plan);
        balances[payment.From]=0;
        foreach (var (account,total) in credits) balances[account]=total;
        transfers.Add(key,payment);
        ordered.Add(payment);
        return true;
    }
}
