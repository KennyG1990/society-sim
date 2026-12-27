namespace SocietySim.Hosting;

/// <summary>
/// Old trades go once nothing needs them any more (#413). What they did stays: goods, agreements, balances and prices.
/// It happens while the game runs, so that a running world and a reopened one give the same answers.
/// When the clock moves on, only what was over before goes. So a host can still read how something ended.
/// </summary>
internal sealed partial class Commerce
{
    // Null keeps every trade.
    private int? retain;
    private long dropped;
    // Dropping goes in batches: only once this many trades are there again.
    private int nextDrop;
    private static int NextDrop(int kept) => kept + Math.Max(16, kept / 2);
    // Who was booked for an order that is gone. Whoever worked is in lastWork.
    private readonly HashSet<string> carriers = new(StringComparer.Ordinal);

    internal long DroppedCount => dropped;
    internal static long DroppedTrades(CommerceImage? image) => image?.State is { } state ? state.Trades - image.Events.Length : 0;

    /// <summary>Whether somebody ever worked or was booked, also in trades that are gone.</summary>
    internal static bool Worked(CommerceImage? image, string actor) => image != null &&
        (image.State?.LastWork?.ContainsKey(actor) == true || image.State?.Carriers?.Contains(actor) == true ||
         image.Events.Any(e => Worker(e.Input) == actor || e.Input.Kind is "buy" or "handover" && e.Input.Other == actor));
    internal static long LastWork(CommerceImage? image, string actor) => image?.State?.LastWork?.GetValueOrDefault(actor, -1) ?? -1;

    /// <summary>Whether somebody may have worked at a tick in a trade that is gone. What they did after their last work is known: nothing.</summary>
    internal bool ForgotWork(string actor, long tick) => dropped > 0 && LastWork(actor) >= tick;
    internal static bool ForgotWork(CommerceImage? image, string actor, long tick) => DroppedTrades(image) > 0 && LastWork(image, actor) >= tick;

    // Once a book has a saved state it keeps one, also when a host later leaves out the setting.
    internal void KeepState(int? trades)
    {
        compact |= trades != null;
        if (retain == trades) return;
        retain = trades;
        nextDrop = 0;
    }

    // Other modules check their own records against these.
    private static bool CheckedElsewhere(Trade t) => t.Kind is "marketLot" or "contestLot" or "inherit" or
        "crewCommit" or "crewConsume" or "crewRefund" or "apprenticeLoan" or "apprenticeReturn" or
        "caravanLoad" or "caravanLoss" or "caravanDeliver" or "caravanReturn";

    /// <summary>The trades that may go when the clock moves on. Null when it isn't time yet.</summary>
    private List<Trade>? OldTrades(AccountLedger? bank)
    {
        // Some modules trade goods without the ledger. The next trade does it then.
        if (retain is not { } newest || log.Count <= newest || log.Count < nextDrop || bank == null && UsesAccounts) return null;
        var trades = log.Values.Select(e => e.Input).ToArray();
        int recent = trades.Length - newest;
        var needed = StillNeeded(trades, recent);
        return [.. trades.Take(recent).Where(t => !needed.Contains(t.EventId) && !CheckedElsewhere(t))];
    }

    // The names of trades that something still open goes back to.
    private HashSet<string> StillNeeded(Trade[] trades, int recent)
    {
        var needed = offers.Keys.Concat(policies.Keys).Concat(applications.Keys).Concat(bids.Keys).ToHashSet(StringComparer.Ordinal);
        foreach (string order in deliveries.Keys)
        {
            // A delivery looks up what kind of offer the goods came from.
            needed.Add(order);
            needed.Add(log[order].Selected!);
        }
        needed.UnionWith(loans.Values.Where(l => l.Balance > 0).Select(l => l.Id));
        needed.UnionWith(leaseRecords.Values.Where(l => l.Active).Select(l => l.LeaseId));
        needed.UnionWith(plans.Where(p => p.Value.State is not ("stopped" or "fulfilled")).Select(p => p.Key));
        needed.UnionWith(plans.Values.SelectMany(p => new[] { p.Hire, p.Relief }).OfType<Trade>().Select(bid => bid.EventId));
        // A closed workshop still earns from what it made.
        needed.UnionWith(shops.Values.Where(s => !s.Closed).Concat(shipments.Values)
            .Concat(production.Where(p => lots.ContainsKey(p.Key)).Select(p => p.Value)).Select(s => s.Permit.EventId));
        // Of all the reports somebody made of the same open shortage, the newest one stands for it.
        var reports = new HashSet<(string, string, string)>();
        for (int i = trades.Length - 1; i >= 0; i--)
            if (trades[i] is { Kind: "shortage" } t && shortages.TryGetValue((t.Good!, t.Site!), out var open) && open.Contains(t.ActorId) &&
                reports.Add((t.Good!, t.Site!, t.ActorId))) needed.Add(t.EventId);
        // What a workshop buys belongs to it, and a lesson that counted is checked through the worker's application.
        for (int i = 0; i < trades.Length; i++)
            if (trades[i] is { Kind: "restock" } t && (i >= recent || needed.Contains(t.EventId)))
            {
                needed.Add(t.Reference!);
                if (t.Study != null) needed.Add(t.BidId!);
            }
        return needed;
    }

    private void Drop(List<Trade> old, AccountLedger? bank)
    {
        if (old.Count == 0)
        {
            // As long as every trade is there, the book has to stay what they made it. Only the next look has to wait.
            nextDrop = NextDrop(log.Count);
            return;
        }
        var gone = old.Select(t => t.EventId).ToHashSet(StringComparer.Ordinal);
        // Filled anew, because a dictionary puts later rows into the gaps.
        var kept = log.Where(e => !gone.Contains(e.Key)).ToArray();
        log.Clear();
        foreach (var (id, e) in kept) log.Add(id, e);
        nextDrop = NextDrop(log.Count);
        dropped += old.Count;
        foreach (var t in old)
        {
            if (t.Kind == "buy" && !lastWork.ContainsKey(t.Other!)) carriers.Add(t.Other!);
            DropFinished(t.EventId);
        }
        foreach (string lot in production.Keys.Where(id => !lots.ContainsKey(id)).ToArray())
        {
            production.Remove(lot);
            bases.Remove(lot);
        }
        // A tool is only busy for the tick it's used in.
        foreach (var ticks in Uses.SelectMany(u => new[] { u.Here, u.OnTheWay }))
            foreach (string tool in ticks.Where(t => t.Value < Tick).Select(t => t.Key).ToArray()) ticks.Remove(tool);
        bank?.Forget(gone);
        MentionAll(bank);
    }

    // The names that a trade still here goes back to. If a new trade had one of those that are gone, the old one would mean that.
    private readonly HashSet<string> mentioned = new(StringComparer.Ordinal);

    private void MentionAll(AccountLedger? bank)
    {
        mentioned.Clear();
        foreach (var e in log.Values) Mention(e, bank);
    }
    private void Mention(Exchange e, AccountLedger? bank)
    {
        var t = e.Input;
        // These don't go back to anything, so a host can note there what it wants.
        if (t.Kind is not ("stock" or "loan" or "deposit" or "equity" or "wage" or "tax" or "shortage" or "satisfied" or "openFirm" or "addBranch" or "grantLease")) Mention(t.Reference);
        // For some trades this is a contract or a project instead of goods.
        if (t.Kind is "workshop" or "makeBatch" or "produce" or "barter") Mention(t.Tool);
        Mention(t.Conversion?.Additive?.Id);
        Mention(t.BidId);
        Mention(e.Selected);
        Mention(e.Dispatch?.Bid);
        if (t.Kind == "settleDebts") foreach (var claim in bank!.Settlement(t.EventId).Claims) Mention(claim.Id);
    }
    private void Mention(string? name)
    {
        if (name != null) mentioned.Add(name);
    }

    // Whatever a trade started and is over goes with it.
    private void DropFinished(string id)
    {
        loans.Remove(id);
        if (plans.Remove(id, out var plan) && restocks.Remove(id, out var buyer) && buyer.Company!.Supply == plan) buyer.Company.Supply = null;
        shops.Remove(id);
        if (leaseRecords.Remove(id, out var lease) && lease.FirmId != null) firmRecords[lease.FirmId].LeaseIds.Remove(id);
    }

    // Goods outlast the trade that named them. A workshop goes by the names of what was delivered to it, also when that is used up.
    private bool Named(string id) => lots.ContainsKey(id) || production.ContainsKey(id) || mentioned.Contains(id) ||
        shops.Values.Any(s => s.Company is { } b && (b.Tool == id || b.Costs.ContainsKey(id)));
}
