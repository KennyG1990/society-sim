namespace SocietySim.Hosting;

public sealed record Trade(string EventId, string Kind, string ActorId, long Tick, string? Reference = null,
    string? Other = null, string? Site = null, string? Good = null, int Units = 0, long Price = 0,
    long Wage = 0, long? Due = null, int InterestBps = 0, string? Tool = null, int Waste = 0)
{
    public long? UnitCost { get; init; }
    public SettlementConsent? Settlement { get; init; }
    public string? Destination { get; init; }
    public int? Transit { get; init; }
    public string? Study { get; init; }
    public string? BidId { get; init; }
    public string? Proof { get; init; }
    public MethodEvidence? Evidence { get; init; }
    public BusinessPolicy? Business { get; init; }
    public EmploymentTerm? Term { get; init; }
    public Conversion? Conversion { get; init; }
    public LeaseTerms? Lease { get; init; }
    public string? FirmId { get; init; }
    public HeirAllocation[]? Allocations { get; init; }
}
public sealed record Lot(string Id, string Owner, string Holder, string Site, string Good, int Units, int Condition = 100);
public sealed record Offer(string Id, string Seller, string LotId, long Price, int Units);
public sealed record Cargo(string Id, string Buyer, string Seller, string Good, int Units, string Site,
    string Destination, string Carrier, long Price, long Wage, long Due, int Condition, bool Picked = false);
public sealed record Funding(string Id, string Kind, string Creditor, string Debtor, long Balance, long Due, bool Defaulted = false)
{
    public SettledClaim? Settlement { get; init; }
}
public sealed record TradeView(long Tick, Lot[] Lots, Offer[] Offers, Cargo[] Orders, Funding[] Agreements,
    decimal Held, string[] OpenFirms)
{
    public Trade[]? SupplyPolicies { get; init; }
    public Trade[]? FreightBids { get; init; }
    public Procurement[]? Procurement { get; init; }
    public WorkshopStatus[]? Workshops { get; init; }
    public Trade[]? Applications { get; init; }
    public FirmView[]? Firms { get; init; }
    public LeaseView[]? Leases { get; init; }
}
internal sealed record Exchange(Trade Input, string? Selected = null, Dispatch? Dispatch = null)
{
    // Only there if a rule newer than v6.0.0 changed what the trade did. Without it, the trade is replayed the way it was made.
    public int? Rules { get; init; }
}
internal sealed record CommerceImage(Exchange[] Events)
{
    public TradeState? State { get; init; }
}
internal sealed record CrewPoolLot(string CommitId, string ProjectId, string StageId, string ContributorId,
    string Site, string Good, int Units, int Condition);
internal sealed record CaravanCargoLot(string Key, string CaravanId, string OriginalLotId, string Owner,
    string OriginSite, string DestinationSite, string Good, int RemainingUnits, int Condition);

internal sealed partial class Commerce(string world)
{
    private static readonly Limit PolicyLimit=new("supplyPolicies",64);
    private static readonly Limit MandateLimit=new("procurementMandates",64);
    private static readonly Limit BidLimit=new("freightBids",256);
    private static readonly Limit ApplicationLimit=new("workApplications",256);
    private static readonly Limit WorkshopLimit=new("workshops",64);
    private int OpenMandates=>plans.Values.Count(p=>p.State is not ("fulfilled" or "stopped"));
    private int OpenShops=>shops.Values.Count(s=>!s.Closed);
    internal LimitUse[] Limits()=>[PolicyLimit.Use(policies.Count),MandateLimit.Use(OpenMandates),BidLimit.Use(bids.Count),
        ApplicationLimit.Use(applications.Count),WorkshopLimit.Use(OpenShops)];

    private readonly Dictionary<string, Exchange> log = new(StringComparer.Ordinal);
    private int verifiedPayments;
    private readonly Dictionary<string,long> lastWork = new(StringComparer.Ordinal);
    internal long LastWork(string actor) => lastWork.GetValueOrDefault(actor,-1);
    internal static string? Worker(Trade request) => request.Kind switch
    {
        "produce" or "makeBatch"=>request.Other??request.ActorId,
        "pickup" or "move" or "handover" or "deliver" or "return"=>request.ActorId,
        _=>null
    };
    private readonly Dictionary<string, Lot> lots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Offer> offers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Cargo> deliveries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Funding> loans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CrewPoolLot> crewPool = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CaravanCargoLot> caravanCargo = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string ContractId, string Owner, string Apprentice)> apprenticeTools = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), HashSet<string>> shortages = [];
    private readonly HashSet<string> firms = new(StringComparer.Ordinal);
    private readonly Dictionary<string,Trade> policies = new(StringComparer.Ordinal);
    private readonly HashSet<string> suppliers = new(StringComparer.Ordinal);
    internal long Tick { get; private set; }
    internal bool Funded => deliveries.Count != 0 || caravanCargo.Count != 0 || loans.Values.Any(l => l.Balance > 0 && !l.Defaulted);
    internal bool UsesAccounts { get; private set; }
    internal string Location(Trade t) => t.Kind=="deliver" ? deliveries[t.Reference!].Destination : t.Site??"";
    internal bool Repeated(Trade t) => log.TryGetValue(t.EventId,out var prior) && SameTrade(prior.Input,t);
    internal bool HasEvent(string id) => log.ContainsKey(id) || dropped > 0 && Named(id);
    internal bool HasOpenShortage(string referenceId)
    {
        if (plans.TryGetValue(referenceId, out var plan))
            return plan.State is not ("fulfilled" or "stopped" or "expired");
        if (log.TryGetValue(referenceId, out var entry) && entry.Input is { Kind: "shortage", Good: not null, Site: not null } t)
            return shortages.TryGetValue((t.Good!, t.Site!), out var demand) && demand.Contains(t.ActorId);
        return false;
    }
    internal bool TryGetTrade(string eventId, out Trade trade)
    {
        if (log.TryGetValue(eventId, out var ex))
        {
            trade = ex.Input;
            return true;
        }
        trade = null!;
        return false;
    }
    internal IEnumerable<Trade> MarketLotTrades => log.Values.Select(e => e.Input).Where(t => t.Kind == "marketLot");
    internal IEnumerable<Trade> SkillsTrades => log.Values.Select(e => e.Input)
        .Where(t => t.Kind is "crewCommit" or "crewConsume" or "crewRefund" or "apprenticeLoan" or "apprenticeReturn");
    internal IEnumerable<Trade> NetworkTrades => log.Values.Select(e => e.Input)
        .Where(t => t.Kind is "caravanLoad" or "caravanLoss" or "caravanDeliver" or "caravanReturn");
    internal bool TryGetCrewPoolLot(string commitId, out CrewPoolLot lot) => crewPool.TryGetValue(commitId, out lot!);
    internal bool TryGetCaravanCargoLot(string key, out CaravanCargoLot lot) => caravanCargo.TryGetValue(key, out lot!);
    internal bool HasFreeCargoLot(string lotId, string owner, string site, string good, int units) =>
        lots.TryGetValue(lotId, out var lot) && lot.Owner == owner && lot.Holder == owner &&
        lot.Site == site && lot.Good == good && lot.Condition > 0 && units > 0 && lot.Units >= units &&
        !Listed(lotId) && !apprenticeTools.ContainsKey(lotId) && !policies.Values.Any(p => p.Reference == lotId);
    internal bool HasFreeToolLot(string lotId, string owner, string site) =>
        lots.TryGetValue(lotId, out var lot) && lot.Owner == owner && lot.Holder == owner &&
        lot.Site == site && lot.Condition > 0 && !Listed(lotId) && !apprenticeTools.ContainsKey(lotId) &&
        !policies.Values.Any(p => p.Reference == lotId);
    internal bool HasSkillsOrShiftWorkAt(string actor, long tick) =>
        log.Values.Any(e => e.Input.Tick == tick && (Worker(e.Input) == actor ||
            (e.Input.Kind == "handover" && e.Input.Other == actor)));
    internal bool HasScheduleHistory(string actor) =>
        lastWork.GetValueOrDefault(actor, -1) >= 0 || Hired(actor) ||
        deliveries.Values.Any(d => d.Carrier == actor) ||
        carriers.Contains(actor) || log.Values.Any(e => e.Input.Kind is "buy" or "handover" && e.Input.Other == actor);
    internal HashSet<string> Commitments() => lots.Values.SelectMany(l=>new[]{l.Owner,l.Holder})
        .Concat(firmRecords.Values.Where(f=>!f.Defaulted).Select(f=>f.Owner))
        .Concat(leaseRecords.Values.Where(l=>l.Active).SelectMany(l=>new[]{l.Landlord,l.Tenant}))
        .Concat(ProcurementOwners()).Concat(WorkshopOwners()).Concat(shortages.Values.SelectMany(s=>s))
        .Concat(offers.Values.Select(o=>o.Seller))
        .Concat(caravanCargo.Values.Select(c => c.Owner))
        .Concat(deliveries.Values.SelectMany(o=>new[]{o.Buyer,o.Seller,o.Carrier}))
        .Concat(loans.Values.Where(l=>l.Balance>0).SelectMany(l=>new[]{l.Creditor,l.Debtor})).ToHashSet(StringComparer.Ordinal);
    internal bool Committed(string account) => HasActiveFirmOrLease(account)
        || deliveries.Values.Any(o=>o.Buyer==account || o.Carrier==account || o.Seller==account)
        || caravanCargo.Values.Any(c => c.Owner == account)
        || loans.Values.Any(l=>l.Balance>0 && (l.Creditor==account || l.Debtor==account))
        || offers.Values.Any(o=>o.Seller==account) || lots.Values.Any(l=>l.Owner==account || l.Holder==account)
        || shortages.Values.Any(s=>s.Contains(account)) || ProcurementOwners().Contains(account) || WorkshopOwners().Contains(account);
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
    internal bool CanTransferFreeLot(string lotId, string owner, string site, string good, int units) =>
        lots.TryGetValue(lotId, out var lot) && lot.Owner == owner && lot.Holder == owner &&
        lot.Site == site && lot.Good == good && lot.Condition > 0 && !Listed(lotId) && units > 0 && lot.Units >= units;
    internal bool CanExportToWorkday(string lotId, string actor, string site, string good, int units) =>
        lots.TryGetValue(lotId, out var lot) && lot.Owner == actor && lot.Holder == actor &&
        lot.Site == site && lot.Good == good && lot.Condition == 100 && !Listed(lotId) && units > 0 && lot.Units >= units;
    private void Remove(Lot lot, int n)
    {
        if (n == lot.Units) lots.Remove(lot.Id);
        else lots[lot.Id] = lot with { Units = lot.Units - n };
    }

    // Trades from before a rule was there are replayed without it, or older saves wouldn't open.
    private bool newRules=true, newRuleApplied;

    // Goods on their way have the name of what brings them, and that can be the name of other goods, too. So this is kept apart.
    private readonly Dictionary<string,long> usedOnTheWay=new(StringComparer.Ordinal), batchOnTheWay=new(StringComparer.Ordinal);
    private (Dictionary<string,long> Here, Dictionary<string,long> OnTheWay)[] Uses => [(usedTools, usedOnTheWay), (batchTools, batchOnTheWay)];

    // A tool makes one batch per tick, whoever has it. Goods that move on get a new name, so what's known about the tool has to go along.
    // If only some of the goods go, the used one stays behind. What's known about goods that had the new name before stays with those.
    private void NameUse(string to, long now, string? from = null, bool arrived = false)
    {
        if (newRules && (from != to || arrived))
            foreach (var (here, onTheWay) in Uses)
            {
                bool used = from != null && (arrived || !lots.ContainsKey(from)) && (arrived ? onTheWay : here).GetValueOrDefault(from, -1) == now;
                if (used == (here.GetValueOrDefault(to, -1) == now)) continue;
                if (used) here[to] = now;
                else here.Remove(to);
                newRuleApplied = true;
            }
        if (arrived) ForgetUse(from!);
    }

    private void SendUse(string from, string order, long now)
    {
        if (!newRules || lots.ContainsKey(from)) return;
        foreach (var (here, onTheWay) in Uses)
            if (here.GetValueOrDefault(from, -1) == now)
            {
                onTheWay[order] = now;
                newRuleApplied = true;
            }
    }

    private void ForgetUse(string order)
    {
        usedOnTheWay.Remove(order);
        batchOnTheWay.Remove(order);
    }

    // Rebuild only the small, opt-in book. The same accepted trade stream drives restore.
    private void Quote()
    {
        suppliers.Clear();
        foreach (var p in policies.Values.ToArray())
        {
            if (!lots.TryGetValue(p.Reference!,out var lot) || lot.Owner!=p.ActorId ||
                lot.Holder!=p.ActorId || lot.Condition<=0)
            {
                policies.Remove(p.EventId);
                offers.Remove(p.EventId);
                continue;
            }
            var demand=shortages.GetValueOrDefault((lot.Good,lot.Site));
            int buyers=(demand?.Count??0)-(demand?.Contains(p.ActorId)==true ? 1 : 0);
            if (buyers<2)
            {
                offers.Remove(p.EventId);
                continue;
            }
            long cost=p.UnitCost!.Value;
            long price=cost+Math.Min(p.Price-cost,buyers-1L);
            offers[p.EventId]=new(p.EventId,p.ActorId,lot.Id,price,Math.Min(lot.Units,p.Units));
            suppliers.Add(p.ActorId);
        }
    }

    // What any trade has to look like, whatever is going on in the world.
    private static void CheckFields(Trade t)
    {
        foreach (var field in new[] { t.EventId, t.ActorId, t.Other, t.Reference, t.Site, t.Good, t.Tool })
            if (field != null) ModuleCatalog.CheckId(field, "trade");
        Check(t.Price >= 0 && t.Wage >= 0 && t.Units >= 0 && t.Waste >= 0 && t.InterestBps is >= 0 and <= 10000);
        Check((t.Kind=="workshop" || t.Business==null) && (t.Kind=="applyWork" || t.Term==null));
        Check(t.Kind is "supplyPolicy" or "workshop" || t.UnitCost==null);
        Check(t.Kind is "workshop" or "makeBatch" or "restock" || t.Study==null);
        Check(t.Conversion==null || t.Kind=="produce");
        Check(t.Kind=="makeBatch" || (t.Proof==null || t.Conversion!=null) &&
            (t.Kind=="restock" || t.BidId==null && t.Evidence==null));
        Check(t.Kind=="settleDebts" || t.Settlement==null);
        Check(t.Kind=="freightBid" || t.Destination==null && t.Transit==null);
        Check(t.Lease==null || t.Kind=="grantLease");
        Check(t.FirmId==null || t.Kind is "openFirm" or "addBranch");
        Check(t.Allocations==null || t.Kind=="inherit");
    }

    /// <summary>The goods get the ID of the trade.</summary>
    private static bool MakesGoods(Trade t) => t.Kind is "stock" or "give" or "marketLot" or "contestLot" or "produce" or "makeBatch" or
        "deliver" or "cancel" or "supplierFailed" or "crewRefund" or "caravanDeliver" or "caravanReturn";

    /// <summary>Whoever hands on or works up all of some goods can call what comes out of it the same.</summary>
    private bool UsesUp(Trade t, Lot lot) => t.Kind switch
    {
        "give" or "marketLot" or "contestLot" => t.Reference == lot.Id && t.Units == lot.Units,
        "produce" => t.Reference == lot.Id && t.Units == lot.Units || t.Conversion?.Additive?.Id == lot.Id && lot.Units == 1,
        "makeBatch" => shops.TryGetValue(t.Reference ?? "", out var shop) && TakeInputs(Inputs(shop), t.Units + t.Waste).Any(p => p.LotId == lot.Id && p.Units == lot.Units),
        _ => false
    };

    public bool Execute(Trade t, AccountLedger? ledger, Social? social, bool restore = false, string? choice = null,
        Dispatch? dispatch=null,Func<string,string,string?,bool>? eligible=null,Func<string,bool>? absent=null,
        int maxSiteConcessions = 1,
        Func<string, string, string?, string?, bool>? blockedTrade = null,
        Func<string, string, string?, long, bool>? blockedLabor = null,
        Func<string, string, string?, bool>? blockedPair = null)
    {
        ArgumentNullException.ThrowIfNull(t);
        ModuleCatalog.CheckId(t.ActorId,"actorId");
        ModuleCatalog.CheckId(t.EventId,"eventId");
        if (log.TryGetValue(t.EventId, out var prior)) { Check(SameTrade(t, prior.Input)); return false; }
        newRuleApplied = false;
        // An heir's share has a name that never was a trade's. Found out later, the trade would be half done.
        if (dropped > 0 && Named(t.EventId) || MakesGoods(t) && lots.TryGetValue(t.EventId, out var same) && !UsesUp(t, same)) throw new ArgumentException("Something from an earlier trade still has this ID.");
        CheckFields(t);
        string id = t.EventId, a = t.ActorId, b = t.Other ?? "", source = t.Reference ?? "";
        Check(restore || ledger == null || !ledger.Protected(a) &&
            (t.Kind is "caravanLoad" or "caravanLoss" or "caravanDeliver" or "caravanReturn" || !ledger.Protected(b)));
        Check(t.Tick >= Tick && (restore || social == null || social.Tick <= t.Tick && social.Present(a)));
        var n = t.Units;
        Check(t.Kind=="source" || dispatch==null);
        var inputTrade=t;
        var managed=managedOrders.GetValueOrDefault(source);
        // Check both directions during replay too. Legacy manual-only jobs keep their old timing.
        if (Worker(t) is {} labor) CheckLaborTick(labor,t.Tick,managed!=null);
        if (t.Kind=="handover") CheckLaborTick(b,t.Tick,managed!=null);
        if (t.Kind=="source")
        {
            var plan=plans[source];
            if (plan.Order==null && restocks.TryGetValue(source,out var shop))
                Check(Review(new(t.EventId,shop.Permit.EventId,t.Tick),ledger!,restore).Next==t);
            dispatch=Decide(t,plan,ledger!,social,eligible,absent,restore,dispatch,blockedTrade,blockedLabor,blockedPair);
            if (dispatch.State=="ordered")
            {
                var policy=plan.Policy;
                var bid=bids[dispatch.Bid!];
                b=bid.ActorId;
                source=dispatch.Offer!;
                n=plan.Remaining;
                t=new(id,"buy",a,t.Tick,source,b,policy.Site,policy.Good,n,policy.Price,policy.Wage,policy.Due);
                Check(!restore || source==choice);
            }
        }
        if (t.Kind=="supplierFailed")
        {
            Check(managed!=null && !deliveries[source].Picked && Simple(t));
            t=t with { Kind="cancel" };
        }
        // Only confirmation for the same shipment may consume its pending hire.
        if (t.Kind=="buy" || t.Kind=="handover" && managed==null) Check(!Hired(b));
        if (managed!=null && t.Kind is "pickup" or "move" or "handover" or "deliver" or "cancel")
            CheckShipment(t,managed,deliveries[source]);
        // An estate is settled on a copy of this book first, and the ledger isn't a copy.
        var old=t.Tick>Tick && t.Kind!="inherit" ? OldTrades(ledger) : null;
        AccountLedger Bank() => ledger ?? throw new InvalidOperationException("Enable economy for cash transactions.");
        void Pay(string from, string to, long amount, string? order = null, bool hold = false, string? worker = null, long wage = 0)
        {
            Bank().Settle("trade", id, from, to, amount, order, hold, worker, wage, restore);
            if (restore) verifiedPayments+=wage==0 ? 1 : 2;
            UsesAccounts = true;
        }
        switch (t.Kind)
        {
            case "restock":
                Check(choice==null);
                Restock(t,Bank(),restore);
                UsesAccounts=true;
                break;
            case "workshop": case "applyWork": case "withdrawWork": case "shutWorkshop":
                RegisterWork(t,Bank());
                UsesAccounts=true;
                break;
            case "makeBatch":
                Check(choice==null);
                var batch=CheckBatch(t);
                Pay(a,b,t.Wage);
                CompleteBatch(batch,t);
                break;
            case "procure": case "freightBid": case "withdrawBid": case "stopProcurement":
            case "carrierFailed": case "source":
                ApplyPolicy(t,Bank(),dispatch);
                UsesAccounts=true;
                break;
            case "settleDebts":
                Check(choice==null);
                SettleDebts(t,Bank(),restore);
                UsesAccounts=true;
                break;
            case "stock":
                Check(n > 0 && t.Site != null && t.Good != null);
                NameUse(id, t.Tick);
                lots.Add(id, new(id, a, a, t.Site!, t.Good!, n)); break;
            case "exportWorkday":
                Check(n > 0 && source.Length > 0);
                var back = Free(source, a);
                Check(back.Site == t.Site && back.Good == t.Good && back.Condition == 100 && n <= back.Units);
                Remove(back, n); break;
            case "contestLot": case "marketLot":
                TransferContestLot(id, a, b, source, n, t.Tick);
                break;
            case "crewCommit":
            {
                var poolSrc = Free(source, a);
                Check(n > 0 && n <= poolSrc.Units && t.Site != null && poolSrc.Site == t.Site &&
                    t.Good != null && poolSrc.Good == t.Good && !string.IsNullOrEmpty(t.Tool) && b.Length > 0);
                Remove(poolSrc, n);
                SendUse(source, id, t.Tick);
                crewPool.Add(id, new(id, t.Tool!, b, a, poolSrc.Site, poolSrc.Good, n, poolSrc.Condition));
                break;
            }
            case "crewConsume":
            {
                if (!crewPool.TryGetValue(source, out var pooled) || pooled.ProjectId != t.Tool ||
                    pooled.StageId != b || pooled.Site != t.Site || pooled.Good != t.Good || pooled.Units != n)
                    throw new ArgumentException("Invalid crew pool consume request.");
                crewPool.Remove(source);
                ForgetUse(source);
                break;
            }
            case "crewRefund":
            {
                if (!crewPool.TryGetValue(source, out var pooled) || pooled.ProjectId != t.Tool ||
                    pooled.StageId != b || pooled.Site != t.Site || pooled.Good != t.Good || pooled.Units != n)
                    throw new ArgumentException("Invalid crew pool refund request.");
                crewPool.Remove(source);
                NameUse(id, t.Tick, source, arrived: true);
                lots.Add(id, new(id, a, a, pooled.Site, pooled.Good, pooled.Units, pooled.Condition));
                break;
            }
            case "apprenticeLoan":
            {
                var toolLot = Free(source, a);
                Check(a != b && b.Length > 0 && toolLot.Site == t.Site && !string.IsNullOrEmpty(t.Tool) &&
                    !apprenticeTools.ContainsKey(source));
                lots[source] = toolLot with { Holder = b };
                apprenticeTools[source] = (t.Tool!, a, b);
                break;
            }
            case "apprenticeReturn":
            {
                if (!apprenticeTools.TryGetValue(source, out var loan) || loan.ContractId != t.Tool ||
                    loan.Apprentice != b || !lots.TryGetValue(source, out var heldTool) ||
                    heldTool.Holder != b || heldTool.Site != t.Site)
                    throw new ArgumentException("Invalid apprenticeship tool return request.");
                apprenticeTools.Remove(source);
                lots[source] = heldTool with { Owner = a, Holder = a };
                break;
            }
            case "caravanLoad":
            {
                var cargoSrc = Free(source, a);
                Check(n > 0 && n <= cargoSrc.Units && t.Site != null && cargoSrc.Site == t.Site &&
                    t.Good != null && cargoSrc.Good == t.Good && !string.IsNullOrEmpty(t.Tool) && b.Length > 0);
                Remove(cargoSrc, n);
                SendUse(source, id, t.Tick);
                caravanCargo.Add(id, new(id, t.Tool!, source, a, cargoSrc.Site, b, cargoSrc.Good, n, cargoSrc.Condition));
                break;
            }
            case "caravanLoss":
            {
                if (!caravanCargo.TryGetValue(source, out var cargo) || cargo.CaravanId != t.Tool ||
                    cargo.Owner != a || cargo.Good != t.Good || n <= 0 || n > cargo.RemainingUnits)
                    throw new ArgumentException("Invalid caravan cargo loss request.");
                if (n == cargo.RemainingUnits)
                {
                    caravanCargo.Remove(source);
                    ForgetUse(source);
                }
                else caravanCargo[source] = cargo with { RemainingUnits = cargo.RemainingUnits - n };
                break;
            }
            case "caravanDeliver":
            {
                if (!caravanCargo.TryGetValue(source, out var cargo) || cargo.CaravanId != t.Tool ||
                    cargo.Owner != a || cargo.Good != t.Good || cargo.DestinationSite != t.Site || n <= 0 || n != cargo.RemainingUnits)
                    throw new ArgumentException("Invalid caravan cargo delivery request.");
                caravanCargo.Remove(source);
                NameUse(id, t.Tick, source, arrived: true);
                lots.Add(id, new(id, a, a, cargo.DestinationSite, cargo.Good, n, cargo.Condition));
                break;
            }
            case "caravanReturn":
            {
                if (!caravanCargo.TryGetValue(source, out var cargo) || cargo.CaravanId != t.Tool ||
                    cargo.Owner != a || cargo.Good != t.Good || cargo.OriginSite != t.Site || n <= 0 || n != cargo.RemainingUnits)
                    throw new ArgumentException("Invalid caravan cargo return request.");
                caravanCargo.Remove(source);
                NameUse(id, t.Tick, source, arrived: true);
                lots.Add(id, new(id, a, a, cargo.OriginSite, cargo.Good, n, cargo.Condition));
                break;
            }
            case "inherit":
                InheritLots(t, a, b);
                break;
            case "openFirm": case "addBranch": case "grantLease": case "payRent": case "payRepair": case "defaultLease": case "endLease":
                ApplyFirmOrLease(t, Bank(), restore, maxSiteConcessions);
                break;
            case "barter":
                var ours = Free(source, a);
                var theirs = Free(t.Tool!, b);
                Check(a != b && ours.Site == theirs.Site);
                if (!restore && (blockedTrade?.Invoke(a, b, ours.Site, ours.Good) == true ||
                    blockedTrade?.Invoke(a, b, theirs.Site, theirs.Good) == true ||
                    blockedTrade?.Invoke(b, a, ours.Site, ours.Good) == true ||
                    blockedTrade?.Invoke(b, a, theirs.Site, theirs.Good) == true))
                    throw new InvalidOperationException("Active boycott or ostracism blocks barter.");
                lots[source] = ours with { Owner=b, Holder=b };
                lots[theirs.Id] = theirs with { Owner=a, Holder=a }; break;
            case "give":
                var gift = Free(source, a);
                Check(a != b && b.Length > 0 && n > 0 && n <= gift.Units);
                Remove(gift,n);
                NameUse(id,t.Tick,source);
                lots.Add(id, gift with { Id=id, Owner=b, Holder=b, Units=n }); break;
            case "consume":
                // Free would refuse worn-out goods. They can be thrown away, or they would stay for good.
                if (!lots.TryGetValue(source, out var used)) throw new ArgumentException("There is no such lot.");
                if (used.Owner != a || used.Holder != a)
                    throw new ArgumentException("Only an owner who holds the lot can use it up.");
                if (Listed(source)) throw new ArgumentException("This lot is on offer.");
                if (n < 1 || n > used.Units) throw new ArgumentException($"Use up 1 to {used.Units} units of this lot.");
                if (t != new Trade(id, "consume", a, t.Tick, source, Site: t.Site, Good: t.Good, Units: n) ||
                    (t.Site ?? used.Site) != used.Site || (t.Good ?? used.Good) != used.Good)
                    throw new ArgumentException("Consume takes a reference and units. A site or good has to match the lot.");
                Remove(used, n); break;
            case "produce":
                var input = Free(source, a);
                var tool = t.Tool == null ? null : Free(t.Tool, a);
                if (tool!=null) Check(batchTools.GetValueOrDefault(tool.Id,-1)<t.Tick);
                var extra=t.Conversion==null ? null : ValidateConversion(t,input,tool);
                long madeUnits=(long)n+(extra==null?0:1)-t.Waste;
                Check(n > 0 && n <= input.Units && t.Good != null && madeUnits is >0 and <=int.MaxValue &&
                    (tool == null || tool.Id != source && tool.Site == input.Site));
                if (t.Wage > 0) Pay(a, b, t.Wage);
                if (tool != null)
                {
                    lots[tool.Id] = tool with { Condition=tool.Condition-1 };
                    usedTools[tool.Id]=t.Tick;
                }
                Remove(input,n);
                if (extra!=null) Remove(extra,1);
                if (t.Conversion!=null)
                {
                    batchTools[tool!.Id]=t.Tick;
                    batchTicks[a]=t.Tick;
                    freightTicks[a]=t.Tick;
                }
                NameUse(id,t.Tick);
                // Whoever wanted to sell the old goods hasn't said so about what they became.
                if (newRules && policies.Values.FirstOrDefault(p=>p.Reference==id) is { } standing)
                {
                    policies.Remove(standing.EventId);
                    newRuleApplied=true;
                }
                lots.Add(id,new(id, a, a, input.Site, t.Good!, (int)madeUnits)); break;
            case "supplyPolicy":
                var holding=Free(source,a);
                Check(n>0 && n<=holding.Units && t.UnitCost>=0 && t.Price>t.UnitCost &&
                    !policies.Values.Any(p=>p.Reference==source));
                PolicyLimit.Require(policies.Count);
                _=Bank().Balance(a);
                UsesAccounts=true;
                policies.Add(id,t);
                break;
            case "retirePolicy":
                Check(policies.TryGetValue(source,out var policy) && policy.ActorId==a);
                policies.Remove(source);
                offers.Remove(source);
                break;
            case "satisfied":
                Check(t.Good!=null && t.Site!=null && shortages.TryGetValue((t.Good,t.Site),out var reports)
                    && reports.Remove(a));
                ReleaseDemand(t.Good!,t.Site!,a);
                break;
            case "shortage":
                Check(t.Good != null && t.Site != null);
                var k = (t.Good!,t.Site!);
                if (!shortages.TryGetValue(k,out var demand)) shortages.Add(k,demand = new(StringComparer.Ordinal));
                demand.Add(a); break;
            case "offer": case "venture":
                var lot = Free(source,a);
                Check(n > 0 && n <= lot.Units && t.Price > 0 && !policies.Values.Any(p=>p.Reference==source));
                if (t.Kind == "venture")
                {
                    Check(shortages.TryGetValue((lot.Good,lot.Site),out var gap) && gap.Count >= 2 && t.Price > t.Wage);
                    firms.Add(a);
                    foreach (string buyer in gap!) ReleaseDemand(lot.Good,lot.Site,buyer);
                    shortages.Remove((lot.Good,lot.Site));
                }
                offers.Add(id,new(id,a,source,t.Price,n)); break;
            case "close":
                Check(offers[source].Seller == a && !policies.ContainsKey(source));
                offers.Remove(source);
                if (!offers.Values.Any(x => x.Seller == a)) firms.Remove(a);
                break;
            case "buy":
                Check(t.Site != null && t.Due >= t.Tick && n > 0 && b.Length > 0 && t.Good != null);
                var available = offers.Values.Where(o => o.Seller != a && o.Price <= t.Price && o.Units >= n &&
                    lots[o.LotId].Good == t.Good && (t.Reference == null || t.Reference == o.Id));
                var selected = restore ? available.FirstOrDefault(o => o.Id == choice) :
                    available.Where(o => social?.Present(o.Seller) != false &&
                        blockedTrade?.Invoke(a, o.Seller, lots[o.LotId].Site, lots[o.LotId].Good) != true &&
                        blockedTrade?.Invoke(o.Seller, a, lots[o.LotId].Site, lots[o.LotId].Good) != true &&
                        Bank().Accepts(o.Seller,Bank().Balance(a).Currency)).OrderBy(o => o.Price)
                    .ThenByDescending(o => social?.Preference(a,o.Seller) ?? 50).ThenBy(o => o.Id,StringComparer.Ordinal).FirstOrDefault();
                if (selected == null) throw new InvalidOperationException("No matching offer.");
                choice = selected.Id;
                var goods = lots[selected.LotId];
                if (!restore && (blockedLabor?.Invoke(b, a, t.Site, t.Wage) == true ||
                    blockedLabor?.Invoke(b, a, goods.Site, t.Wage) == true ||
                    blockedPair?.Invoke(a, b, t.Site) == true ||
                    blockedPair?.Invoke(a, b, goods.Site) == true))
                    throw new InvalidOperationException("Active strike, boycott, or ostracism blocks carrier hiring.");
                Check(Bank().Balance(a).Currency == Bank().Balance(selected.Seller).Currency &&
                    (t.Wage == 0 || Bank().Balance(a).Currency == Bank().Balance(b).Currency));
                Pay(a,a,checked((selected.Price+t.Wage)*n),id,true);
                Remove(goods,n);
                SendUse(goods.Id,id,t.Tick);
                if (policies.TryGetValue(choice,out var consent))
                {
                    // Capacity is cumulative. Refreshing a quote must never refill a seller's mandate.
                    if (consent.Units==n) policies.Remove(choice);
                    else policies[choice]=consent with { Units=consent.Units-n };
                }
                if (selected.Units == n) offers.Remove(choice);
                else offers[choice] = selected with { Units=selected.Units-n };
                deliveries.Add(id,new(id,a,selected.Seller,goods.Good,n,goods.Site,t.Site!,b,selected.Price,t.Wage,t.Due!.Value,goods.Condition));
                if (production.TryGetValue(goods.Id,out var origin) && origin.Permit.ActorId==goods.Owner)
                {
                    shipments.Add(id,origin);
                    if (bases.TryGetValue(goods.Id,out var basis)) selling.Add(id,basis);
                }
                if (dispatch!=null) Book(plans[inputTrade.Reference!],id,dispatch);
                break;
            case "pickup": case "move": case "handover": case "deliver": case "cancel":
                var job = deliveries[source];
                if (t.Kind == "cancel")
                {
                    Check(a == job.Buyer && (!job.Picked || t.Tick > job.Due));
                    Pay(a,a,checked((job.Price+job.Wage)*job.Units),source);
                    NameUse(id,t.Tick,source,arrived:true);
                    lots.Add(id,new(id,job.Seller,job.Picked ? job.Carrier : job.Seller,job.Site,job.Good,job.Units,job.Condition));
                    deliveries.Remove(source);
                    if (shipments.Remove(source,out var cancelled)) production[id]=cancelled;
                    if (selling.Remove(source,out var returned)) bases[id]=returned;
                    recognized.Remove(source);
                    if (managed!=null) CancelShipment(managed,job,inputTrade.Kind=="supplierFailed");
                    if (managed!=null && restocks.GetValueOrDefault(managed.Policy.EventId)?.Closed==true)
                        managed.State="stopped";
                    break;
                }
                Check(a == job.Carrier && (job.Picked || t.Kind == "pickup"));
                if (t.Kind == "pickup")
                {
                    Check(!job.Picked && t.Site == job.Site);
                    deliveries[source] = job with { Picked=true };
                    if (managed!=null) managed.Pickup=t.Tick;
                }
                else if (t.Kind == "handover")
                {
                    Check(b.Length > 0 && b != a && t.Site == job.Site &&
                        (job.Wage == 0 || Bank().Balance(b).Currency == Bank().Balance(job.Buyer).Currency));
                    if (!restore && (blockedLabor?.Invoke(b, job.Buyer, t.Site, job.Wage) == true ||
                        blockedPair?.Invoke(job.Buyer, b, t.Site) == true))
                        throw new InvalidOperationException("Active strike, boycott, or ostracism blocks carrier handover.");
                    deliveries[source] = job with { Carrier=b };
                    if (managed!=null) ConfirmRelief(managed,t.Tick);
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
                    bool made=shipments.TryGetValue(source,out var seller);
                    if (made)
                    {
                        CreditSale(seller!,job,n);
                        if (n==job.Units) shipments.Remove(source);
                    }
                    if (n==job.Units && (made || log[log[job.Id].Selected!].Input.Kind=="supplyPolicy"))
                    {
                        shortages.GetValueOrDefault((job.Good,job.Destination))?.Remove(job.Buyer);
                        ReleaseDemand(job.Good,job.Destination,job.Buyer);
                    }
                    lots.Add(id,new(id,job.Buyer,job.Buyer,job.Site,job.Good,n,job.Condition));
                    if (n == job.Units)
                    {
                        deliveries.Remove(source);
                        NameUse(id,t.Tick,source,arrived:true);
                    }
                    else
                    {
                        deliveries[source] = job with { Units=job.Units-n };
                        NameUse(id,t.Tick);
                    }
                    if (managed!=null)
                    {
                        ReceiveSupply(managed,job,lots[id]);
                        CreditShipment(managed,job,n);
                    }
                }
                break;
            case "return":
                var held = lots[source];
                Check(held.Holder == a && held.Owner != a && held.Site == t.Site && !apprenticeTools.ContainsKey(source));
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
        if (policies.Count!=0 || suppliers.Count!=0) Quote();
        var done=new Exchange(inputTrade,choice,dispatch) { Rules=newRuleApplied ? 1 : null };
        log.Add(id,done);
        if (dropped>0) Mention(done,ledger);
        if (Worker(t) is string worker) lastWork[worker]=t.Tick;
        if (t.Kind=="handover") lastWork[t.Other!]=t.Tick;
        if (managed!=null && Worker(t) is {} freight)
        {
            freightTicks[freight]=t.Tick;
            if (t.Kind=="handover") freightTicks[t.Other!]=t.Tick;
        }
        Tick=t.Tick;
        if (old!=null) Drop(old,ledger);
        return true;
    }

    public TradeView View() => new(Tick,Rows(lots).ToArray(),Rows(offers).ToArray(),Rows(deliveries).ToArray(),
        Rows(loans).ToArray(),deliveries.Values.Sum(d => (decimal)d.Units*(d.Price+d.Wage)),
        firms.Union(suppliers,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray())
        { SupplyPolicies=policies.Count==0 ? null : Rows(policies).ToArray(),
            Workshops=shops.Count==0 ? null : Rows(shops).Select(Status).ToArray(),
            Applications=applications.Count==0 ? null : Rows(applications).Select(CurrentBid).ToArray(),
            FreightBids=bids.Count==0 ? null : Rows(bids).ToArray(),
            Procurement=plans.Count==0 ? null : Rows(plans).Select(p=>p.View()).ToArray(),
            Firms=firmRecords.Count==0 ? null : firmRecords.Values.OrderBy(f=>f.FirmId,StringComparer.Ordinal).Select(f=>f.View()).ToArray(),
            Leases=leaseRecords.Count==0 ? null : leaseRecords.Values.OrderBy(l=>l.LeaseId,StringComparer.Ordinal).Select(l=>l.View()).ToArray() };
    public CommerceImage Capture() => compact ? CaptureCompact() : new(log.Values.ToArray());
    public static Commerce Restore(CommerceImage image, AccountLedger? bank, string world)
    {
        try
        {
            if (image.State is not {} state) return Replay(image.Events,bank,world);
            var book = new Commerce(world);
            book.LoadState(image.Events,state,bank);
            return book;
        }
        catch (Exception e) when(e is ArgumentException or InvalidOperationException or OverflowException or KeyNotFoundException)
        { throw new InvalidDataException("Invalid market history.",e); }
    }

    private static Commerce Replay(Exchange[] events, AccountLedger? bank, string world)
    {
        var book = new Commerce(world);
        foreach (var e in events)
        {
            book.newRules=e.Rules!=null;
            if (!book.Execute(e.Input,bank,null,true,e.Selected,e.Dispatch)) throw new InvalidDataException("Duplicate trade.");
            if (book.log[e.Input.EventId].Rules!=e.Rules) throw new InvalidDataException("A trade names rules that changed nothing.");
        }
        book.newRules=true;
        // Settle verified each expected leg by identity and amount. A surplus row has no cause.
        if (book.verifiedPayments!=(bank?.TradePaymentCount??0))
            throw new InvalidDataException("Unmatched market payment.");
        foreach (var e in book.log.Values.Where(x=>x.Input.Kind=="buy" || x.Dispatch?.State=="ordered"))
        {
            var d=book.deliveries.GetValueOrDefault(e.Input.EventId);
            long needed=d==null?0:checked(d.Units*(d.Price+d.Wage));
            if (bank!.Held(e.Input.EventId)!=needed) throw new InvalidDataException("Escrow mismatch.");
        }
        return book;
    }
}
