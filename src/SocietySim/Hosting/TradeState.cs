using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

/// <summary>
/// What the trade book knows after its last trade (#413). With it a save opens without replaying every trade.
/// Rows are sorted by ID, and what is empty is left out.
/// </summary>
internal sealed record TradeState(int Version, string Digest, long Trades, long Tick, bool UsesAccounts)
{
    // Trades counts those that are gone, too.
    public int? Retain { get; init; }
    public int? NextDrop { get; init; }
    public string[]? Carriers { get; init; }
    public Lot[]? Lots { get; init; }
    public Offer[]? Offers { get; init; }
    public Cargo[]? Deliveries { get; init; }
    public Funding[]? Loans { get; init; }
    public CrewPoolLot[]? CrewPool { get; init; }
    public CaravanCargoLot[]? CaravanCargo { get; init; }
    public LentTool[]? ApprenticeTools { get; init; }
    public Shortage[]? Shortages { get; init; }
    public string[]? Firms { get; init; }
    public Trade[]? Policies { get; init; }
    public MandateState[]? Plans { get; init; }
    public Trade[]? Bids { get; init; }
    public ShopState[]? Shops { get; init; }
    public Trade[]? Applications { get; init; }
    public Dictionary<string, int>? ShiftsLeft { get; init; }
    public ServedBuyer[]? Served { get; init; }
    public Dictionary<string, Basis>? Bases { get; init; }
    public Dictionary<string, Basis>? Selling { get; init; }
    public string[]? Recognized { get; init; }
    // Which workshop a mandate, a lot or an order belongs to, by the workshop's permit.
    public Dictionary<string, string>? Restocks { get; init; }
    public Dictionary<string, string>? Production { get; init; }
    public Dictionary<string, string>? Shipments { get; init; }
    public FirmState[]? FirmRecords { get; init; }
    public LeaseRow[]? Leases { get; init; }
    public string[]? Authorizations { get; init; }
    public Dictionary<string, long>? LastWork { get; init; }
    public Dictionary<string, long>? FreightTicks { get; init; }
    public Dictionary<string, long>? BatchTicks { get; init; }
    public Dictionary<string, long>? UsedTools { get; init; }
    public Dictionary<string, long>? BatchTools { get; init; }
}
internal sealed record LentTool(string LotId, string ContractId, string Owner, string Apprentice);
internal sealed record Shortage(string Good, string Site, string[] Buyers);
internal sealed record ServedBuyer(string Good, string Site, string Buyer);
internal sealed record Basis(int Units, decimal Cost);
internal sealed record MandateState(Trade Policy, int Remaining, string State)
{
    public string? Order { get; init; }
    public Trade? Hire { get; init; }
    public Trade? Relief { get; init; }
    public long? Pickup { get; init; }
    public string[]? FailedSellers { get; init; }
    public string[]? FailedWorkers { get; init; }
}
internal sealed record ShopState(Trade Permit, int Produced, decimal Expenses, decimal Revenue, bool Closed)
{
    public CompanyState? Company { get; init; }
}
internal sealed record CompanyState(string Input, string Equipment, string Tool, Dictionary<string, long> Costs, long Spent, int Losses)
{
    public string? Reason { get; init; }
    public string? Supply { get; init; }
}
internal sealed record FirmState(string FirmId, string Owner, string[] Sites, string[] LeaseIds, long RentPaid, long RepairsPaid, bool Defaulted);
internal sealed record LeaseRow(string LeaseId, string Landlord, string Tenant, string Site, long Rent, long Period, long RepairCost,
    long TermEnd, int MaxMissed, long NextDue, int Missed, bool Active, bool Defaulted, long RentPaid, long RepairsPaid, string? FirmId = null);

internal sealed partial class Commerce
{
    private const int StateVersion = 1;
    private bool compact;

    internal static string StateDigest(string world, Exchange[] events, TradeState state) => Convert.ToHexStringLower(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { world, events, state = state with { Digest = "" } }, EngineSession.Json)));

    private CommerceImage CaptureCompact()
    {
        var events = log.Values.ToArray();
        var state = CaptureState();
        return new(events) { State = state with { Digest = StateDigest(world, events, state) } };
    }

    private IEnumerable<T> Rows<T>(Dictionary<string, T> rows) =>
        compact ? rows.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Value) : rows.Values;

    private static T[]? Saved<T>(Dictionary<string, T> rows) =>
        rows.Count == 0 ? null : [.. rows.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Value)];
    private static TRow[]? Saved<T, TRow>(Dictionary<string, T> rows, Func<string, T, TRow> save) =>
        rows.Count == 0 ? null : [.. rows.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => save(r.Key, r.Value))];
    private static Dictionary<string, TValue>? SavedMap<T, TValue>(Dictionary<string, T> rows, Func<T, TValue> save) =>
        rows.Count == 0 ? null : new(rows.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => KeyValuePair.Create(r.Key, save(r.Value))), StringComparer.Ordinal);
    private static string[]? Saved(HashSet<string> names) => names.Count == 0 ? null : [.. names.Order(StringComparer.Ordinal)];

    private TradeState CaptureState()
    {
        return new(StateVersion, "", dropped + log.Count, Tick, UsesAccounts)
        {
            Retain = retain,
            NextDrop = nextDrop == 0 ? null : nextDrop,
            Carriers = Saved(carriers),
            Lots = Saved(lots),
            Offers = Saved(offers),
            Deliveries = Saved(deliveries),
            Loans = Saved(loans),
            CrewPool = Saved(crewPool),
            CaravanCargo = Saved(caravanCargo),
            ApprenticeTools = Saved(apprenticeTools, (lot, t) => new LentTool(lot, t.ContractId, t.Owner, t.Apprentice)),
            // An empty report is the same as none.
            Shortages = shortages.Values.All(s => s.Count == 0) ? null : [.. shortages.Where(s => s.Value.Count != 0)
                .OrderBy(s => s.Key.Item1, StringComparer.Ordinal).ThenBy(s => s.Key.Item2, StringComparer.Ordinal)
                .Select(s => new Shortage(s.Key.Item1, s.Key.Item2, Saved(s.Value)!))],
            Firms = Saved(firms),
            Policies = Saved(policies),
            Plans = Saved(plans, (_, p) => new MandateState(p.Policy, p.Remaining, p.State)
            {
                Order = p.Order, Hire = p.Hire, Relief = p.Relief, Pickup = p.Pickup,
                FailedSellers = Saved(p.FailedSellers), FailedWorkers = Saved(p.FailedWorkers)
            }),
            Bids = Saved(bids),
            Shops = Saved(shops, (_, s) => new ShopState(s.Permit, s.Produced, s.Expenses, s.Revenue, s.Closed)
            {
                Company = s.Company is not { } b ? null : new(b.Input, b.Equipment, b.Tool, SavedMap(b.Costs, c => c) ?? [], b.Spent, b.Losses)
                {
                    Reason = b.Reason, Supply = b.Supply?.Policy.EventId
                }
            }),
            Applications = Saved(applications),
            ShiftsLeft = SavedMap(shiftsLeft, n => n),
            Served = served.Count == 0 ? null : [.. served.OrderBy(s => s.Good, StringComparer.Ordinal).ThenBy(s => s.Site, StringComparer.Ordinal)
                .ThenBy(s => s.Buyer, StringComparer.Ordinal).Select(s => new ServedBuyer(s.Good, s.Site, s.Buyer))],
            Bases = SavedMap(bases, b => new Basis(b.Units, b.Cost)),
            Selling = SavedMap(selling, b => new Basis(b.Units, b.Cost)),
            Recognized = Saved(recognized),
            Restocks = SavedMap(restocks, s => s.Permit.EventId),
            Production = SavedMap(production, s => s.Permit.EventId),
            Shipments = SavedMap(shipments, s => s.Permit.EventId),
            FirmRecords = Saved(firmRecords, (_, f) => new FirmState(f.FirmId, f.Owner, [.. f.Sites.Order(StringComparer.Ordinal)],
                [.. f.LeaseIds.Order(StringComparer.Ordinal)], f.RentPaid, f.RepairsPaid, f.Defaulted)),
            Leases = Saved(leaseRecords, (_, l) => new LeaseRow(l.LeaseId, l.Landlord, l.Tenant, l.Site, l.Rent, l.Period, l.RepairCost,
                l.TermEnd, l.MaxMissed, l.NextDue, l.Missed, l.Active, l.Defaulted, l.RentPaid, l.RepairsPaid, l.FirmId)),
            Authorizations = Saved(authorizations),
            LastWork = SavedMap(lastWork, n => n),
            FreightTicks = SavedMap(freightTicks, n => n),
            BatchTicks = SavedMap(batchTicks, n => n),
            UsedTools = SavedMap(usedTools, n => n),
            BatchTools = SavedMap(batchTools, n => n)
        };
    }

    // JSON can hold null where a row belongs.
    private static IEnumerable<T> Each<T>(T[]? rows)
    {
        foreach (var row in rows ?? [])
        {
            Check(row is not null);
            yield return row;
        }
    }
    private static void Load<T>(T[]? rows, Dictionary<string, T> into, Func<T, string> id)
    {
        foreach (var row in Each(rows)) into.Add(id(row), row);
    }
    private static void Load<TRow, T>(Dictionary<string, TRow>? rows, Dictionary<string, T> into, Func<TRow, T> load)
    {
        foreach (var (id, row) in rows ?? [])
        {
            Check(row is not null);
            into.Add(id, load(row));
        }
    }
    private static void Load(string[]? names, HashSet<string> into)
    {
        foreach (string name in Each(names)) Check(into.Add(name));
    }

    // The save is checked as a whole first. Then every row has to fit the others, and the book must save as exactly this again.
    private void LoadState(Exchange[] events, TradeState state, AccountLedger? bank)
    {
        if (state.Version != StateVersion || state.Digest != StateDigest(world, events, state)) throw new InvalidDataException("Invalid saved trade state.");
        compact = true;
        long last = 0;
        foreach (var e in Each(events))
        {
            ModuleCatalog.CheckId(e.Input.EventId, "eventId");
            if (!log.TryAdd(e.Input.EventId, e)) throw new InvalidDataException("Duplicate trade.");
            Check(e.Input.Tick >= last);
            last = e.Input.Tick;
        }
        Tick = state.Tick;
        UsesAccounts = state.UsesAccounts;
        retain = state.Retain;
        nextDrop = state.NextDrop ?? 0;
        dropped = state.Trades - log.Count;
        Load(state.Carriers, carriers);
        Check(dropped >= 0 && retain is null or >= 0 && nextDrop >= 0 && nextDrop <= NextDrop(log.Count) && Tick == last && (bank != null || !UsesAccounts));
        Load(state.Lots, lots, l => l.Id);
        Load(state.Offers, offers, o => o.Id);
        Load(state.Deliveries, deliveries, d => d.Id);
        Load(state.Loans, loans, l => l.Id);
        Load(state.CrewPool, crewPool, c => c.CommitId);
        Load(state.CaravanCargo, caravanCargo, c => c.Key);
        foreach (var t in Each(state.ApprenticeTools)) apprenticeTools.Add(t.LotId, (t.ContractId, t.Owner, t.Apprentice));
        foreach (var s in Each(state.Shortages))
        {
            var buyers = new HashSet<string>(StringComparer.Ordinal);
            Load(s.Buyers, buyers);
            shortages.Add((s.Good, s.Site), buyers);
        }
        Load(state.Firms, firms);
        Load(state.Policies, policies, p => p.EventId);
        foreach (var row in Each(state.Plans))
        {
            var plan = new Mandate(row.Policy) { Remaining = row.Remaining, State = row.State, Order = row.Order, Hire = row.Hire, Relief = row.Relief, Pickup = row.Pickup };
            Load(row.FailedSellers, plan.FailedSellers);
            Load(row.FailedWorkers, plan.FailedWorkers);
            plans.Add(row.Policy.EventId, plan);
            if (plan.Order != null) managedOrders.Add(plan.Order, plan);
        }
        Load(state.Bids, bids, b => b.EventId);
        foreach (var row in Each(state.Shops))
        {
            var shop = new Shop(row.Permit) { Produced = row.Produced, Expenses = row.Expenses, Revenue = row.Revenue, Closed = row.Closed };
            Check((row.Company == null) == (row.Permit.Business == null));
            if (row.Company is { } c)
            {
                shop.Company = new(row.Permit, c.Input, c.Equipment) { Tool = c.Tool, Spent = c.Spent, Losses = c.Losses, Reason = c.Reason, Supply = c.Supply == null ? null : plans[c.Supply] };
                shop.Company.Costs.Clear();
                Load(c.Costs, shop.Company.Costs, n => n);
            }
            shops.Add(row.Permit.EventId, shop);
        }
        Load(state.Applications, applications, a => a.EventId);
        Load(state.ShiftsLeft, shiftsLeft, n => n);
        foreach (var s in Each(state.Served)) Check(served.Add((s.Good, s.Site, s.Buyer)));
        Load(state.Bases, bases, b => new Sale(b.Units, b.Cost));
        Load(state.Selling, selling, b => new Sale(b.Units, b.Cost));
        Load(state.Recognized, recognized);
        Load(state.Restocks, restocks, permit => shops[permit]);
        Load(state.Production, production, permit => shops[permit]);
        Load(state.Shipments, shipments, permit => shops[permit]);
        foreach (var row in Each(state.FirmRecords))
        {
            Check(row.Sites.Length > 0);
            var firm = new FirmRecord(row.FirmId, row.Owner, row.Sites[0]) { RentPaid = row.RentPaid, RepairsPaid = row.RepairsPaid, Defaulted = row.Defaulted };
            firm.Sites.AddRange(Each(row.Sites).Skip(1));
            firm.LeaseIds.AddRange(Each(row.LeaseIds));
            firmRecords.Add(row.FirmId, firm);
        }
        foreach (var row in Each(state.Leases))
        {
            leaseRecords.Add(row.LeaseId, new(row.LeaseId, row.Landlord, row.Tenant, row.Site, row.FirmId, row.Rent, row.Period, row.RepairCost, row.NextDue, row.TermEnd, row.MaxMissed)
            {
                Missed = row.Missed, Active = row.Active, Defaulted = row.Defaulted, RentPaid = row.RentPaid, RepairsPaid = row.RepairsPaid
            });
            if (!row.Active) continue;
            if (!activeSiteLeases.TryGetValue(row.Site, out var there)) activeSiteLeases.Add(row.Site, there = new(StringComparer.Ordinal));
            there.Add(row.LeaseId);
        }
        Load(state.Authorizations, authorizations);
        Load(state.LastWork, lastWork, n => n);
        Load(state.FreightTicks, freightTicks, n => n);
        Load(state.BatchTicks, batchTicks, n => n);
        Load(state.UsedTools, usedTools, n => n);
        Load(state.BatchTools, batchTools, n => n);
        CheckState();
        // Standing offers follow from the policies, so this changes nothing in a sound save.
        if (policies.Count != 0) Quote();
        if (!Text(CaptureState()).AsSpan().SequenceEqual(Text(state with { Digest = "" }))) throw new InvalidDataException("The saved trade state isn't in order.");
        CheckPayments(bank);
    }

    private static byte[] Text(TradeState state) => JsonSerializer.SerializeToUtf8Bytes(state, EngineSession.Json);

    private void CheckState()
    {
        Check(lots.Values.All(l => l is { Units: > 0, Condition: >= 0 and <= 100 }));
        Check(offers.Values.All(o => o is { Units: > 0, Price: > 0 } && lots.TryGetValue(o.LotId, out var lot) &&
            lot.Owner == o.Seller && lot.Holder == o.Seller && lot.Units >= o.Units));
        Check(offers.Values.Select(o => o.LotId).Distinct(StringComparer.Ordinal).Count() == offers.Count);
        Check(deliveries.Values.All(d => d is { Units: > 0, Price: > 0, Wage: >= 0 } && log.TryGetValue(d.Id, out var order) &&
            order.Selected != null && log.ContainsKey(order.Selected)));
        Check(loans.Values.All(l => l.Balance >= 0));
        // These never outlast the trade that started them.
        Check(offers.Keys.Concat(policies.Keys).Concat(applications.Keys).Concat(bids.Keys).Concat(loans.Keys).Concat(plans.Keys).Concat(shops.Keys).Concat(leaseRecords.Keys).All(log.ContainsKey));
        Check(crewPool.Values.All(c => c.Units > 0) && caravanCargo.Values.All(c => c.RemainingUnits > 0));
        Check(apprenticeTools.All(t => lots.TryGetValue(t.Key, out var lot) && lot.Holder == t.Value.Apprentice));
        Check(policies.Values.All(p => p is { Kind: "supplyPolicy", Units: > 0, UnitCost: not null, Reference: not null } && lots.ContainsKey(p.Reference)));
        Check(plans.Values.All(p => p is { Policy.Kind: "procure", Policy.Due: not null, Remaining: >= 0 } &&
            (p.Order == null ? p.Hire == null && p.Relief == null : p.Hire != null && deliveries.ContainsKey(p.Order))));
        Check(bids.Values.All(b => b is { Kind: "freightBid", Transit: not null, Due: not null }));
        Check(applications.Values.All(a => a is { Kind: "applyWork", Due: not null } && (a.Term != null) == shiftsLeft.ContainsKey(a.EventId)));
        Check(shiftsLeft.All(s => s.Value > 0 && applications.ContainsKey(s.Key)));
        Check(shops.Values.All(s => s is { Permit.Kind: "workshop", Permit.Due: not null, Permit.UnitCost: not null } && s.Produced >= 0 && s.Produced <= s.Permit.Units));
        Check(restocks.All(r => plans.ContainsKey(r.Key) && r.Value.Company != null));
        Check(shops.Values.All(s => s.Company?.Supply is not { } plan || restocks.GetValueOrDefault(plan.Policy.EventId) == s));
        Check(shipments.Keys.All(deliveries.ContainsKey) && selling.Keys.All(shipments.ContainsKey) && recognized.All(selling.ContainsKey));
        Check(bases.Keys.All(production.ContainsKey) && bases.Values.Concat(selling.Values).All(b => b is { Units: > 0, Cost: >= 0 }));
        Check(leaseRecords.Values.All(l => l.FirmId == null || firmRecords.TryGetValue(l.FirmId, out var firm) && firm.LeaseIds.Contains(l.LeaseId)));
        Check(firmRecords.Values.All(f => f.LeaseIds.All(id => leaseRecords.TryGetValue(id, out var lease) && lease.FirmId == f.FirmId)));
        Check(new[] { lastWork, freightTicks, batchTicks, usedTools, batchTools }.All(ticks => ticks.Values.All(at => at >= 0 && at <= Tick)));
    }

    // Every payment belongs to a trade, every trade that pays has its payment, and what is held is what open orders still cost.
    private void CheckPayments(AccountLedger? bank)
    {
        int rows = 0;
        foreach (var (id, e) in log)
        {
            var t = e.Input;
            bool order = t.Kind == "buy" || e.Dispatch?.State == "ordered";
            bool pays = order || t.Kind is "makeBatch" or "deliver" or "cancel" or "supplierFailed" or "loan" or "deposit" or "equity" or "repay" or "dividend"
                or "tax" or "wage" or "payRent" or "payRepair" || t.Kind == "produce" && t.Wage > 0;
            if (!pays) continue;
            int paid = bank?.TradeRows(id) ?? 0;
            string? to = t.Kind switch
            {
                "loan" or "deposit" or "equity" or "tax" or "wage" or "payRepair" or "makeBatch" or "produce" => t.Other,
                "repay" or "dividend" => loans.GetValueOrDefault(t.Reference!)?.Creditor,
                "payRent" => leaseRecords.GetValueOrDefault(t.Reference!)?.Landlord,
                _ => null
            };
            long amount = t.Kind switch { "makeBatch" or "produce" => t.Wage, "payRent" => leaseRecords.GetValueOrDefault(t.Reference!)?.Rent ?? 0, _ => t.Price };
            if (paid == 0 || to != null && !bank!.HasExactSettlement("trade", id, t.ActorId, to, amount)) throw new InvalidDataException("Unmatched payment.");
            rows += paid;
            if (!order) continue;
            long needed = deliveries.TryGetValue(id, out var d) ? checked(d.Units * (d.Price + d.Wage)) : 0;
            if (bank!.HeldForOrder(id) != needed) throw new InvalidDataException("Escrow mismatch.");
        }
        if (rows != (bank?.TradePaymentCount ?? 0)) throw new InvalidDataException("Unmatched market payment.");
    }
}
