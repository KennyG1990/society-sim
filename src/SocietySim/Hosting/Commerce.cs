namespace SocietySim.Hosting;

public sealed record Trade(string EventId, string Kind, string ActorId, long Tick, string? Reference = null,
    string? Other = null, string? Site = null, string? Good = null, int Units = 0, long Price = 0,
    long Wage = 0, long? Due = null, int InterestBps = 0, string? Tool = null, int Waste = 0);
public sealed record Lot(string Id, string Owner, string Holder, string Site, string Good, int Units, int Condition = 100);
public sealed record Offer(string Id, string Seller, string LotId, long Price, int Units);
public sealed record Cargo(string Id, string Buyer, string Seller, string Good, int Units, string Site,
    string Destination, string Carrier, long Price, long Wage, long Due, int Condition, bool Picked = false);
public sealed record Funding(string Id, string Kind, string Creditor, string Debtor, long Balance, long Due, bool Defaulted = false);
public sealed record TradeView(long Tick, Lot[] Lots, Offer[] Offers, Cargo[] Orders, Funding[] Agreements,
    decimal Held, string[] OpenFirms);
internal sealed record Exchange(Trade Input, string? Selected = null);
internal sealed record CommerceImage(Exchange[] Events);

internal sealed class Commerce
{
    private readonly Dictionary<string, Exchange> log = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Lot> lots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Offer> offers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Cargo> deliveries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Funding> loans = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), HashSet<string>> shortages = [];
    private readonly HashSet<string> firms = new(StringComparer.Ordinal);
    internal long Tick { get; private set; }
    internal bool Funded => deliveries.Count != 0 || loans.Values.Any(l => l.Balance > 0 && !l.Defaulted);
    internal bool UsesAccounts { get; private set; }
    internal string Location(Trade t) => t.Kind=="deliver" ? deliveries[t.Reference!].Destination : t.Site??"";
    internal bool Repeated(Trade t) => log.TryGetValue(t.EventId,out var prior) && prior.Input==t;
    internal bool Committed(string account) => deliveries.Values.Any(o=>o.Buyer==account || o.Carrier==account || o.Seller==account)
        || loans.Values.Any(l=>l.Balance>0 && (l.Creditor==account || l.Debtor==account))
        || offers.Values.Any(o=>o.Seller==account) || lots.Values.Any(l=>l.Owner==account || l.Holder==account);
    private static void Check(bool ok)
    {
        if (!ok) throw new ArgumentException("Invalid terms, ownership, custody, site, deadline or quantity.");
    }
    private bool Listed(string lot) => offers.Values.Any(a => a.LotId == lot);
    private Lot Free(string id, string owner)
    {
        var lot = lots[id];
        Check(lot.Owner == owner && lot.Holder == owner && !Listed(id) && lot.Condition > 0);
        return lot;
    }
    private void Remove(Lot lot, int n)
    {
        if (n == lot.Units) lots.Remove(lot.Id);
        else lots[lot.Id] = lot with { Units = lot.Units - n };
    }

    public bool Execute(Trade t, AccountLedger? ledger, Social? social, bool restore = false, string? choice = null)
    {
        ArgumentNullException.ThrowIfNull(t);
        ModuleCatalog.CheckId(t.ActorId,"actorId");
        ModuleCatalog.CheckId(t.EventId,"eventId");
        if (log.TryGetValue(t.EventId, out var prior)) { Check(t == prior.Input); return false; }
        foreach (var field in new[] { t.EventId, t.ActorId, t.Other, t.Reference, t.Site, t.Good, t.Tool })
            if (field != null) ModuleCatalog.CheckId(field, "trade");
        string id = t.EventId, a = t.ActorId, b = t.Other ?? "", source = t.Reference ?? "";
        Check(restore || ledger == null || !ledger.Protected(a) && !ledger.Protected(b));
        Check(t.Tick >= Tick && t.Price >= 0 && t.Wage >= 0 && t.Units >= 0 && t.Waste >= 0 &&
            t.InterestBps is >= 0 and <= 10000 && (restore || social == null || social.Tick <= t.Tick && social.Present(a)));
        var n = t.Units;
        AccountLedger Bank() => ledger ?? throw new InvalidOperationException("Enable economy for cash transactions.");
        void Pay(string from, string to, long amount, string? order = null, bool hold = false, string? worker = null, long wage = 0)
        {
            Bank().Settle("trade", id, from, to, amount, order, hold, worker, wage, restore);
            UsesAccounts = true;
        }
        switch (t.Kind)
        {
            case "stock":
                Check(n > 0 && t.Site != null && t.Good != null);
                lots.Add(id, new(id, a, a, t.Site!, t.Good!, n)); break;
            case "barter":
                var ours = Free(source, a);
                var theirs = Free(t.Tool!, b);
                Check(a != b && ours.Site == theirs.Site);
                lots[source] = ours with { Owner=b, Holder=b };
                lots[theirs.Id] = theirs with { Owner=a, Holder=a }; break;
            case "give":
                var gift = Free(source, a);
                Check(a != b && b.Length > 0 && n > 0 && n <= gift.Units);
                Remove(gift,n);
                lots.Add(id, gift with { Id=id, Owner=b, Holder=b, Units=n }); break;
            case "produce":
                var input = Free(source, a);
                var tool = t.Tool == null ? null : Free(t.Tool, a);
                Check(n > 0 && n <= input.Units && t.Good != null && t.Waste < n &&
                    (tool == null || tool.Id != source && tool.Site == input.Site));
                if (t.Wage > 0) Pay(a, b, t.Wage);
                if (tool != null) lots[tool.Id] = tool with { Condition=tool.Condition-1 };
                Remove(input,n);
                lots.Add(id,new(id, a, a, input.Site, t.Good!, n-t.Waste)); break;
            case "shortage":
                Check(t.Good != null && t.Site != null);
                var k = (t.Good!,t.Site!);
                if (!shortages.TryGetValue(k,out var demand)) shortages.Add(k,demand = new(StringComparer.Ordinal));
                demand.Add(a); break;
            case "offer": case "venture":
                var lot = Free(source,a);
                Check(n > 0 && n <= lot.Units && t.Price > 0);
                if (t.Kind == "venture")
                {
                    Check(shortages.TryGetValue((lot.Good,lot.Site),out var gap) && gap.Count >= 2 && t.Price > t.Wage);
                    firms.Add(a);
                    shortages.Remove((lot.Good,lot.Site));
                }
                offers.Add(id,new(id,a,source,t.Price,n)); break;
            case "close":
                Check(offers[source].Seller == a);
                offers.Remove(source);
                if (!offers.Values.Any(x => x.Seller == a)) firms.Remove(a);
                break;
            case "buy":
                Check(t.Site != null && t.Due >= t.Tick && n > 0 && b.Length > 0 && t.Good != null);
                var available = offers.Values.Where(o => o.Seller != a && o.Price <= t.Price && o.Units >= n &&
                    lots[o.LotId].Good == t.Good && (t.Reference == null || t.Reference == o.Id));
                var selected = restore ? available.FirstOrDefault(o => o.Id == choice) :
                    available.Where(o => social?.Present(o.Seller) != false &&
                        Bank().Accepts(o.Seller,Bank().Balance(a).Currency)).OrderBy(o => o.Price)
                    .ThenByDescending(o => social?.Preference(a,o.Seller) ?? 50).ThenBy(o => o.Id,StringComparer.Ordinal).FirstOrDefault();
                if (selected == null) throw new InvalidOperationException("No matching offer.");
                choice = selected.Id;
                var goods = lots[selected.LotId];
                Check(Bank().Balance(a).Currency == Bank().Balance(selected.Seller).Currency &&
                    (t.Wage == 0 || Bank().Balance(a).Currency == Bank().Balance(b).Currency));
                Pay(a,a,checked((selected.Price+t.Wage)*n),id,true);
                Remove(goods,n);
                if (selected.Units == n) offers.Remove(choice);
                else offers[choice] = selected with { Units=selected.Units-n };
                deliveries.Add(id,new(id,a,selected.Seller,goods.Good,n,goods.Site,t.Site!,b,selected.Price,t.Wage,t.Due!.Value,goods.Condition));
                break;
            case "pickup": case "move": case "handover": case "deliver": case "cancel":
                var job = deliveries[source];
                if (t.Kind == "cancel")
                {
                    Check(a == job.Buyer && (!job.Picked || t.Tick > job.Due));
                    Pay(a,a,checked((job.Price+job.Wage)*job.Units),source);
                    lots.Add(id,new(id,job.Seller,job.Picked ? job.Carrier : job.Seller,job.Site,job.Good,job.Units,job.Condition));
                    deliveries.Remove(source);
                    break;
                }
                Check(a == job.Carrier && (job.Picked || t.Kind == "pickup"));
                if (t.Kind == "pickup")
                {
                    Check(!job.Picked && t.Site == job.Site);
                    deliveries[source] = job with { Picked=true };
                }
                else if (t.Kind == "handover")
                {
                    Check(b.Length > 0 && b != a && t.Site == job.Site &&
                        (job.Wage == 0 || Bank().Balance(b).Currency == Bank().Balance(job.Buyer).Currency));
                    deliveries[source] = job with { Carrier=b };
                }
                else if (t.Kind == "move")
                {
                    Check(t.Site != null);
                    deliveries[source] = job with { Site=t.Site! };
                }
                else
                {
                    Check(n > 0 && n <= job.Units && job.Site == job.Destination && t.Tick <= job.Due);
                    Pay(job.Buyer,job.Seller,checked(job.Price*n),source,false,a,checked(job.Wage*n));
                    lots.Add(id,new(id,job.Buyer,job.Buyer,job.Site,job.Good,n,job.Condition));
                    if (n == job.Units) deliveries.Remove(source);
                    else deliveries[source] = job with { Units=job.Units-n };
                }
                break;
            case "return":
                var held = lots[source];
                Check(held.Holder == a && held.Owner != a && held.Site == t.Site);
                lots[source] = held with { Holder=held.Owner }; break;
            case "loan": case "deposit": case "equity":
                Check(t.Due > t.Tick && t.Price > 0 && (t.Kind != "equity" || t.InterestBps == 0));
                long owed = checked(t.Price + t.Price * t.InterestBps / 10000);
                Pay(a,b,t.Price);
                loans.Add(id,new(id,t.Kind,a,b,owed,t.Due!.Value)); break;
            case "repay": case "default": case "dividend":
                var debt = loans[source];
                Check(debt.Debtor == a && debt.Balance > 0 && !debt.Defaulted);
                if (t.Kind=="default")
                {
                    Check(t.Tick > debt.Due && (restore || Bank().Balance(a).Amount < debt.Balance));
                    loans[source] = debt with { Defaulted=true };
                }
                else
                {
                    Check(t.Price > 0 && (t.Kind=="dividend" ? debt.Kind=="equity" : t.Price <= debt.Balance));
                    if (debt.Kind=="equity") Check(!loans.Values.Any(d => d.Debtor==a && d.Kind!="equity" && d.Balance>0 && d.Due<=t.Tick));
                    Pay(a,debt.Creditor,t.Price);
                    if (t.Kind=="repay") loans[source] = debt with { Balance=debt.Balance-t.Price };
                }
                break;
            case "tax": case "wage": Pay(a,b,t.Price); break;
            default: throw new ArgumentException("Unknown trade.");
        }
        log.Add(id,new(t,choice));
        Tick=t.Tick;
        return true;
    }

    public TradeView View() => new(Tick,lots.Values.ToArray(),offers.Values.ToArray(),deliveries.Values.ToArray(),
        loans.Values.ToArray(),deliveries.Values.Sum(d => (decimal)d.Units*(d.Price+d.Wage)),firms.Order(StringComparer.Ordinal).ToArray());
    public CommerceImage Capture() => new(log.Values.ToArray());
    public static Commerce Restore(CommerceImage image, AccountLedger? bank)
    {
        var book = new Commerce();
        try
        {
            foreach (var e in image.Events)
                if (!book.Execute(e.Input,bank,null,true,e.Selected)) throw new InvalidDataException("Duplicate trade.");
            foreach (var e in book.log.Values.Where(x=>x.Input.Kind=="buy"))
            {
                var d=book.deliveries.GetValueOrDefault(e.Input.EventId);
                long needed=d==null?0:checked(d.Units*(d.Price+d.Wage));
                if (bank!.Held(e.Input.EventId)!=needed) throw new InvalidDataException("Escrow mismatch.");
            }
        }
        catch (Exception e) when(e is ArgumentException or InvalidOperationException or OverflowException or KeyNotFoundException)
        { throw new InvalidDataException("Invalid market history.",e); }
        return book;
    }
}
