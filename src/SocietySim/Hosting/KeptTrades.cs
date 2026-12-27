namespace SocietySim.Hosting;

/// <summary>
/// A save whose old trades are gone can't be replayed. So what is left has to fit together (#413):
/// every row with the trade that started it, and every trade with what it paid.
/// </summary>
internal sealed partial class Commerce
{
    private void CheckKept(AccountLedger? bank)
    {
        CheckStarted();
        CheckHeld();
        CheckOrders();
        CheckTraces(bank);
        CheckPayments(bank);
    }

    private void CheckStarted()
    {
        // The terms of a trade stay sound, also when it's over.
        Check(log.Values.All(e => e.Input is var t && (t.Kind != "buy" || t.Other != null && t.Due >= t.Tick) && (t.Kind != "supplyPolicy" || t.UnitCost >= 0 && t.UnitCost < t.Price)));
        int heirs = log.Values.Max(e => e.Input.Allocations?.Length) ?? 0;
        Check(lots.Values.All(l => !log.TryGetValue(l.Id, out var e) || MayBeShare(l.Id, heirs) || Made(e.Input) is var made && l.Units <= made.Units &&
            (made.Good ?? l.Good) == l.Good && (made.Site ?? l.Site) == l.Site && (l.Owner == l.Holder || made.Returned || apprenticeTools.ContainsKey(l.Id))));
        Check(offers.Values.All(o => log[o.Id].Input is var t && t.ActorId == o.Seller && o.LotId == (t.Kind == "makeBatch" ? t.EventId : t.Reference) &&
            (t.Kind == "supplyPolicy" ? policies.ContainsKey(o.Id) : t.Kind is "offer" or "venture" or "makeBatch" && o.Price == t.Price && o.Units <= t.Units)));
        Check(policies.Values.All(p => log[p.EventId].Input is var t && p.Units <= t.Units && p with { Units = t.Units } == t));
        Check(bids.Values.Concat(applications.Values).Concat(shops.Values.Select(s => s.Permit)).All(p => log[p.EventId].Input == p));
        Check(shops.Values.All(s => s is { Expenses: >= 0, Revenue: >= 0, Company: null or { Spent: >= 0, Losses: >= 0 } } && s.Company?.Costs.Values.All(c => c >= 0) != false));
        Check(shiftsLeft.All(s => s.Value <= applications[s.Key].Term!.Shifts));
        Check(plans.Values.All(p => log[p.Policy.EventId].Input is var t && p.Remaining <= p.Policy.Units && p.Policy == (t.Kind == "restock" ? Mandate.Of(t) : t)));
        Check(loans.Values.All(l => log[l.Id].Input is var t && (t.Kind, t.ActorId, t.Other, t.Due) == (l.Kind, l.Creditor, l.Debtor, l.Due)));
        Check(leaseRecords.Values.All(l => log[l.LeaseId].Input is { Kind: "grantLease", Lease: { } terms } t &&
            (t.ActorId, t.Other, t.Site, t.Due) == (l.Landlord, l.Tenant, l.Site, l.TermEnd) && terms == new LeaseTerms(l.Rent, l.Period, l.RepairCost, l.MaxMissed, l.FirmId) &&
            l.Defaulted == (l.Missed == l.MaxMissed) && l.RentPaid % l.Rent == 0 && (l.NextDue - t.Tick) % l.Period == 0 &&
            (l.NextDue - t.Tick) / l.Period > l.RentPaid / l.Rent + l.Missed && l.NextDue - l.Period <= l.TermEnd));
        Check(firmRecords.Values.All(f => f.RentPaid >= f.LeaseIds.Sum(id => leaseRecords[id].RentPaid) && f.RepairsPaid >= f.LeaseIds.Sum(id => leaseRecords[id].RepairsPaid)));
        // An open shortage keeps its newest report.
        var reports = log.Values.Where(e => e.Input.Kind == "shortage").Select(e => (e.Input.Good, e.Input.Site, e.Input.ActorId)).ToHashSet();
        Check(shortages.All(s => s.Value.All(buyer => reports.Contains((s.Key.Item1, s.Key.Item2, buyer)))));
    }

    // The goods a trade made or handed on, as far as it says. They stay where they are and only get fewer.
    private (long Units, string? Good, string? Site, bool Returned) Made(Trade t)
    {
        switch (t.Kind)
        {
            case "stock" or "makeBatch" or "crewRefund" or "caravanDeliver" or "caravanReturn": return (t.Units, t.Good, t.Site, false);
            case "produce": return ((long)t.Units + (t.Conversion?.Additive == null ? 0 : 1) - t.Waste, t.Good, null, false);
            case "give" or "marketLot" or "contestLot": return (t.Units, null, null, false);
            case "deliver" or "cancel" or "supplierFailed":
                bool back = t.Kind != "deliver";
                var terms = log.GetValueOrDefault(t.Reference!)?.Input;
                if (terms is { Kind: "source" }) terms = log.GetValueOrDefault(terms.Reference!)?.Input;
                // Whoever carried them when an order was cancelled still has them, wherever that was.
                return (back ? terms?.Units ?? int.MaxValue : t.Units, terms?.Good, back ? null : terms?.Site, back);
            default: return default;
        }
    }

    // Crews, caravans and lent tools. Other modules need their trades, so these are all still here.
    private void CheckHeld()
    {
        var crews = new Dictionary<string, Trade>(StringComparer.Ordinal);
        var cargo = new Dictionary<string, (Trade Load, int Units)>(StringComparer.Ordinal);
        var tools = new Dictionary<string, (string, string, string)>(StringComparer.Ordinal);
        foreach (var t in log.Values.Select(e => e.Input))
            switch (t.Kind)
            {
                case "crewCommit": crews.Add(t.EventId, t); break;
                case "crewConsume" or "crewRefund": Check(crews.Remove(t.Reference!)); break;
                case "caravanLoad": cargo.Add(t.EventId, (t, t.Units)); break;
                case "caravanLoss":
                    var before = cargo[t.Reference!];
                    if (before.Units == t.Units) cargo.Remove(t.Reference!);
                    else cargo[t.Reference!] = before with { Units = before.Units - t.Units };
                    break;
                case "caravanDeliver" or "caravanReturn": Check(cargo.Remove(t.Reference!)); break;
                case "apprenticeLoan": tools.Add(t.Reference!, (t.Tool!, t.ActorId, t.Other!)); break;
                case "apprenticeReturn": Check(tools.Remove(t.Reference!)); break;
            }
        Check(crewPool.Count == crews.Count && crewPool.Values.All(c => crews.TryGetValue(c.CommitId, out var t) && c.Condition is > 0 and <= 100 &&
            (t.Tool, t.Other, t.ActorId, t.Site, t.Good, t.Units) == (c.ProjectId, c.StageId, c.ContributorId, c.Site, c.Good, c.Units)));
        Check(caravanCargo.Count == cargo.Count && caravanCargo.Values.All(c => cargo.TryGetValue(c.Key, out var of) && c.Condition is > 0 and <= 100 && of.Units == c.RemainingUnits &&
            (of.Load.Tool, of.Load.Reference, of.Load.ActorId, of.Load.Site, of.Load.Other, of.Load.Good) == (c.CaravanId, c.OriginalLotId, c.Owner, c.OriginSite, c.DestinationSite, c.Good)));
        Check(apprenticeTools.Count == tools.Count && apprenticeTools.All(t => tools.GetValueOrDefault(t.Key) == t.Value));
    }

    private void CheckOrders()
    {
        // Where the trades that are left say an open order is, with whom, and how much of it was delivered.
        var trips = new Dictionary<string, (string Carrier, string? Site, int Delivered)>(StringComparer.Ordinal);
        foreach (var t in log.Values.Select(e => e.Input))
            if (t.Kind is "pickup" or "move" or "handover" or "deliver" && deliveries.TryGetValue(t.Reference!, out var of))
                trips[of.Id] = (t.Kind == "handover" ? t.Other! : t.ActorId, t.Kind == "deliver" ? of.Destination : t.Site,
                    checked(trips.GetValueOrDefault(of.Id).Delivered + (t.Kind == "deliver" ? t.Units : 0)));
        foreach (var d in deliveries.Values)
        {
            var e = log[d.Id];
            bool started = trips.TryGetValue(d.Id, out var trip);
            Check(started ? d.Picked && (d.Carrier, d.Site) == (trip.Carrier, trip.Site) : d.Picked || managedOrders.ContainsKey(d.Id) || d.Carrier == e.Input.Other);
            var plan = managedOrders.GetValueOrDefault(d.Id);
            Check(plan == null || plan.Policy.EventId == e.Input.Reference);
            var t = plan?.Policy ?? e.Input;
            Check(d.Condition is > 0 and <= 100 && (d.Buyer, d.Good, d.Destination, d.Wage, d.Due) == (t.ActorId, t.Good, t.Site, t.Wage, t.Due) && d.Seller == log[e.Selected!].Input.ActorId &&
                (plan == null ? d.Units <= t.Units - trip.Delivered : d.Units == plan.Remaining && d.Carrier == plan.Hire!.ActorId && d.Picked == (plan.Pickup != null) && (d.Picked || d.Site == plan.Hire.Site)));
            Check(plan?.Pickup is not { } at || at >= e.Input.Tick && at <= Tick);
            Check(shipments.GetValueOrDefault(d.Id)?.Permit is not { } maker || maker.ActorId == d.Seller && maker.Good == d.Good);
        }
        foreach (var p in plans.Values)
        {
            Check(p.Order == null ? p.State is "waiting" or "noSupplier" or "noCarrier" or "unfunded" or "expired" or "stopped" && p.Pickup == null || p.State == "fulfilled" && p.Pickup >= p.Policy.Tick && p.Pickup <= Tick :
                p.State is "ordered" or "stranded" or "handover" or "expired");
            Check((p.State != "handover" || p.Relief != null) && (p.Relief == null || p.State is "handover" or "expired") && (p.State == "fulfilled") == (p.Remaining == 0));
            foreach (var bid in new[] { p.Hire, p.Relief })
                Check(bid == null || Suits(bid, p) && log[bid.EventId].Input == bid);
        }
    }

    // Only a bid that covers the whole job is taken.
    private bool Suits(Trade bid, Mandate p) =>
        bid == new Trade(bid.EventId, "freightBid", bid.ActorId, bid.Tick, Site: bid.Site, Good: p.Policy.Good, Units: bid.Units, Wage: bid.Wage, Due: bid.Due) { Destination = p.Policy.Site, Transit = bid.Transit } &&
        bid.ActorId != p.Policy.ActorId && bid.Tick >= 0 && bid.Tick <= Tick && bid.Transit is >= 1 and <= 10000 && bid.Units >= p.Remaining && bid.Wage > 0 && bid.Wage <= p.Policy.Wage && bid.Due >= p.Policy.Due;

    // What a trade did shows somewhere.
    private void CheckTraces(AccountLedger? bank)
    {
        var repaid = new Dictionary<string, long>(StringComparer.Ordinal);
        var rent = new Dictionary<string, long>(StringComparer.Ordinal);
        var repairs = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (id, e) in log)
        {
            var t = e.Input;
            Check(t.Kind switch
            {
                "loan" or "deposit" or "equity" => loans.ContainsKey(id),
                "procure" => plans.ContainsKey(id),
                "restock" => restocks.GetValueOrDefault(id)?.Permit.EventId == t.Reference,
                "workshop" => shops.ContainsKey(id),
                "makeBatch" => production.GetValueOrDefault(id) is not { } maker || maker.Permit.EventId == t.Reference,
                "grantLease" => leaseRecords.ContainsKey(id),
                "openFirm" => firmRecords.GetValueOrDefault(t.FirmId!)?.Owner == t.ActorId,
                "addBranch" => firmRecords.GetValueOrDefault(t.FirmId!)?.Sites.Contains(t.Site!) == true,
                "default" => loans.GetValueOrDefault(t.Reference!)?.Defaulted != false,
                "endLease" => leaseRecords.GetValueOrDefault(t.Reference!)?.Active != true,
                "settleDebts" => t.Settlement != null && authorizations.Contains(t.Settlement.Authority) &&
                    bank?.Settlement(id)?.Claims.All(c => !loans.TryGetValue(c.Id, out var l) || l.Settlement == new SettledClaim(id, c.Paid, c.Loss)) == true,
                "stock" or "marketLot" or "contestLot" or "inherit" or "barter" or "give" or "consume" or "produce" or "exportWorkday" or "return" or
                "offer" or "venture" or "close" or "supplyPolicy" or "retirePolicy" or "shortage" or "satisfied" or
                "buy" or "source" or "pickup" or "move" or "handover" or "deliver" or "cancel" or "supplierFailed" or "carrierFailed" or
                "freightBid" or "withdrawBid" or "stopProcurement" or "applyWork" or "withdrawWork" or "shutWorkshop" or
                "payRent" or "payRepair" or "defaultLease" or "repay" or "dividend" or "tax" or "wage" or
                "crewCommit" or "crewConsume" or "crewRefund" or "apprenticeLoan" or "apprenticeReturn" or
                "caravanLoad" or "caravanLoss" or "caravanDeliver" or "caravanReturn" => true,
                _ => false
            });
            if (t.Kind == "repay") repaid[t.Reference!] = checked(repaid.GetValueOrDefault(t.Reference!) + t.Price);
            if (t.Kind == "payRent" && leaseRecords.TryGetValue(t.Reference!, out var lease)) rent[t.Reference!] = checked(rent.GetValueOrDefault(t.Reference!) + lease.Rent);
            if (t.Kind == "payRepair") repairs[t.Reference!] = checked(repairs.GetValueOrDefault(t.Reference!) + t.Price);
            if (Worker(t) is { } worker) Check(LastWork(worker) >= t.Tick);
            if (t.Kind == "handover") Check(LastWork(t.Other!) >= t.Tick);
        }
        Check(loans.Values.All(l => log[l.Id].Input is var t && (l.Settlement != null ? l.Balance == 0 : l.Balance <= t.Price + t.Price * t.InterestBps / 10000 - repaid.GetValueOrDefault(l.Id))));
        Check(leaseRecords.Values.All(l => l.RentPaid >= rent.GetValueOrDefault(l.LeaseId) && l.RepairsPaid >= repairs.GetValueOrDefault(l.LeaseId)));
    }

    // Every payment belongs to a trade, every trade that pays has paid just that, and what is held is what open orders still cost.
    private void CheckPayments(AccountLedger? bank)
    {
        int rows = 0, orders = 0;
        foreach (var e in log.Values)
        {
            var t = e.Input;
            bool order = t.Kind == "buy" || e.Dispatch?.State == "ordered";
            if (!order && t.Kind is not ("loan" or "deposit" or "equity" or "repay" or "dividend" or "tax" or "wage" or "payRent" or "payRepair" or
                "makeBatch" or "deliver" or "cancel" or "supplierFailed") && (t.Kind != "produce" || t.Wage == 0)) continue;
            var (paid, wage) = bank?.TradePayment(t.EventId) ?? default;
            var lease = t.Kind == "payRent" ? leaseRecords.GetValueOrDefault(t.Reference!) : null;
            if (paid == null || !(order ? Holds() : t.Kind switch
            {
                "deliver" => Delivers(),
                "cancel" or "supplierFailed" => Moves(t.ActorId, t.ActorId, null, t.Reference, false) && wage == null && Unit(t.Reference!) is var unit && (unit == null || paid.Amount % unit == 0),
                "makeBatch" or "produce" => Pays(t.Other, t.Wage),
                "repay" or "dividend" => Pays(loans.GetValueOrDefault(t.Reference!)?.Creditor, t.Price),
                "payRent" => Pays(lease?.Landlord, lease?.Rent),
                _ => Pays(t.Other, t.Price)
            })) throw new InvalidDataException("Unmatched payment.");
            rows += wage == null ? 1 : 2;
            if (order)
            {
                if (bank!.HeldForOrder(t.EventId) != (t.ActorId, deliveries.TryGetValue(t.EventId, out var open) ? checked(open.Units * (open.Price + open.Wage)) : 0))
                    throw new InvalidDataException("Escrow mismatch.");
                orders++;
            }

            // Whoever or whatever isn't known any more can be anything.
            bool Moves(string? from, string? to, long? amount, string? of, bool? hold) => paid.Order == of && paid.Hold == hold &&
                (from == null || paid.From == from) && (to == null || paid.To == to) && (amount == null || paid.Amount == amount);
            bool Pays(string? to, long? amount) => Moves(t.ActorId, to, amount, null, null) && wage == null;
            bool Holds()
            {
                if (!Moves(t.ActorId, t.ActorId, null, t.EventId, true) || wage != null) return false;
                // How many units a mandate ordered shows only while the order is open.
                if (Unit(t.EventId) is not { } unit) return t.Kind == "source";
                if (t.Kind == "source") return paid.Amount % unit == 0;
                long price = unit - t.Wage;
                return paid.Amount == checked(unit * t.Units) && price > 0 && price <= t.Price &&
                    (!log.TryGetValue(e.Selected!, out var offer) || offer.Input.Kind == "supplyPolicy" || offer.Input.Price == price);
            }
            bool Delivers()
            {
                var of = log.GetValueOrDefault(t.Reference!);
                var seller = of == null ? null : log.GetValueOrDefault(of.Selected!)?.Input.ActorId;
                if (!Moves(of?.Input.ActorId, seller, null, t.Reference, false) || t.Units <= 0 || paid.Amount % t.Units != 0 ||
                    wage != null && ((wage.From, wage.To, wage.Order, wage.Hold) != (paid.From, t.ActorId, t.Reference, false) || wage.Amount % t.Units != 0)) return false;
                if (of == null) return true;
                long carrier = wage?.Amount ?? 0, each = (paid.Amount + carrier) / t.Units;
                // A mandate always pays a carrier.
                if ((of.Input.Kind == "buy" ? of : log.GetValueOrDefault(of.Input.Reference!)) is { } terms ? carrier != checked(terms.Input.Wage * t.Units) : carrier == 0) return false;
                return Unit(t.Reference!) is { } unit ? each == unit : bank!.TradePayment(t.Reference!).Paid is { } held && held.Amount % each == 0;
            }
        }
        if (rows != (bank?.TradePaymentCount ?? 0) || rows > 0 && !UsesAccounts) throw new InvalidDataException("Unmatched market payment.");
        if (orders != (bank?.OrdersHeld ?? 0)) throw new InvalidDataException("Escrow mismatch.");

        // What one unit of an order costs, with the carrier.
        long? Unit(string id) => deliveries.TryGetValue(id, out var d) ? d.Price + d.Wage :
            log.GetValueOrDefault(id)?.Input is { Kind: "buy", Units: > 0 } t && bank?.TradePayment(id).Paid is { } held ? held.Amount / t.Units : null;
    }
}
