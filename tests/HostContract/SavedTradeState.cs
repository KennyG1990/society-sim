#nullable enable
using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// With retainTrades a br2 save holds what the trade book knows, so that it opens without replaying every trade (#413, part 2).
/// </summary>
internal static partial class SavedTradeStateContract
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        string root = Path.Combine(directory, "trade-state");
        Directory.CreateDirectory(root);
        EveryFieldIsKnown();
        var books = RandomBooks();
        DamagedStates(books);
        EveryChange(books);
        EveryChangeAfterDropping();
        EveryTradeAfterDropping();
        EveryPayment(books);
        WhatOnlyOneRuleNotices();
        Options(root);
        Estate(root);
        DropsNothingNeeded();
        SmallestAmounts();
        WhatStays();
        Workshops();
        Repeats();
        Moments();
        WorkshopMoments();
        OutlastedTrades();
        StopsGrowing();
        OldTradesInAGame(root);
        DamagedLedgers(root);
        DamagedSettlement(root);
        SettingTurnedOff(root);
        FailedEstate(root);
        WhoWorked(root);
        LateShifts(root);
        OldBridges(root);
        EveryBridgeHasItsTrade(root);
        NamesInUse();
        RandomNames();
        NothingToDrop();
        GoodsFitTheirTrade();
        BalancesAreThere(root);
        WhatAWorkshopWorksWith();
        UsedBeforeAnEstate();
        InheritedNames();
        MaterialForNothing();
        BreaksLater();
        HeldForOpenOrders();
        OrdersOnTheirWay();
        BalancesNeedNoSaving(root);
        GoodsWithATakenName();
        AWholeShareKeepsItsName();
        BusinessAndManyLotsKeepTheirName();
        TheSameEstateAgain();
        TakenNameInAGame(root);
        SumsOfALease();
        RefusedInheritKeepsFirm();
        NewTradeRules();
        Console.WriteLine("PASS: #413 a saved trade state is the same as replaying every trade");
    }

    // A new field has to be saved, or worked out when the save is opened. Add it here once that's done.
    private static void EveryFieldIsKnown()
    {
        var known = new Dictionary<Type, string>
        {
            [typeof(Commerce)] = "world log lots offers deliveries loans crewPool caravanCargo apprenticeTools shortages firms policies tick usesAccounts bases selling recognized restocks shiftsLeft plans freightTicks bids shops batchTicks usedTools batchTools usedOnTheWay batchOnTheWay applications production shipments served firmRecords leaseRecords authorizations lastWork "
                + "retain dropped nextDrop mentioned carriers suppliers managedOrders activeSiteLeases compact verifiedPayments newRules newRuleApplied",
            [Inner("Shop")] = "permit input equipment company produced expenses revenue closed",
            [Inner("Business")] = "input equipment tool costs spent losses reason supply",
            [Inner("Sale")] = "units cost",
            [Inner("Mandate")] = "policy remaining state order hire relief pickup failedSellers failedWorkers",
            [Inner("FirmRecord")] = "firmId owner sites leaseIds rentPaid repairsPaid defaulted",
            [Inner("LeaseState")] = "leaseId landlord tenant site firmId rent period repairCost termEnd maxMissed nextDue missed active defaulted rentPaid repairsPaid"
        };
        foreach (var (type, names) in known)
        {
            string[] unknown = [.. type.GetFields(Hidden).Select(Name).Except(names.Split(' '), StringComparer.OrdinalIgnoreCase)];
            Require(unknown.Length == 0, $"{type.Name} has something new: {string.Join(", ", unknown)}. Does TradeState save it?");
        }
    }

    private static Type Inner(string name) => typeof(Commerce).GetNestedType(name, BindingFlags.NonPublic) ?? throw new Exception($"There is no {name}.");

    private static string Name(FieldInfo field)
    {
        string name = field.Name;
        if (name.StartsWith('<')) name = name[1..name.IndexOf('>')];
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>Compares everything two objects hold, also what no answer shows.</summary>
    private static void Same(object? a, object? b, string path)
    {
        if (a == null || b == null)
        {
            Require(a == null && b == null, $"{path}: {a ?? "nothing"} or {b ?? "nothing"}?");
            return;
        }
        if (a is string or decimal || a.GetType().IsPrimitive) Require(a.Equals(b), $"{path}: {a} or {b}?");
        else if (a is IDictionary left && b is IDictionary right)
        {
            foreach (object key in left.Keys.Cast<object>().Union(right.Keys.Cast<object>()))
            {
                // Nobody left who reports a shortage is the same as no report.
                object? x = left.Contains(key) ? left[key] : null, y = right.Contains(key) ? right[key] : null;
                Same(x is HashSet<string> { Count: 0 } ? null : x, y is HashSet<string> { Count: 0 } ? null : y, $"{path}[{key}]");
            }
        }
        else if (a is IEnumerable one && b is IEnumerable two)
        {
            string[] x = Texts(one), y = Texts(two);
            Require(x.SequenceEqual(y), $"{path}: {string.Join(", ", x)} or {string.Join(", ", y)}?");
        }
        else
            foreach (var field in a.GetType().GetFields(Hidden).Where(f => Name(f) is not ("compact" or "verifiedPayments" or "log" or "retain" or "nextDrop" or "newRuleApplied")))
                Same(field.GetValue(a), field.GetValue(b), $"{path}.{Name(field)}");
    }

    private static string[] Texts(IEnumerable rows) => [.. rows.Cast<object>().Select(r => r as string ?? JsonSerializer.Serialize(r, r.GetType(), EngineSession.Json)).Order(StringComparer.Ordinal)];

    /// <summary>One book with its bank. Two of them get the same trades, and one is saved and opened all the time.</summary>
    private sealed class Town(string world)
    {
        internal AccountLedger Bank = new();
        internal Commerce Book = new(world);

        internal string Do(Trade t)
        {
            try
            {
                return Book.Execute(t, Bank, null, eligible: (who, _, _) => Book.LastWork(who) < t.Tick, absent: _ => false).ToString();
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException or OverflowException)
            {
                return $"{e.GetType().Name}: {e.Message}";
            }
        }

        internal string Save() => JsonSerializer.Serialize(Book.Capture(), EngineSession.Json);

        internal string SaveBank() => JsonSerializer.Serialize(Bank.Capture(), EngineSession.Json);

        internal void Open(string save, string? bank = null)
        {
            // A save names every caravan that left, also when its coins are all paid out.
            var caravans = (Bank.Capture().Compacted?.Current?.Held ?? []).Where(h => h.Trade == null && h.Order.StartsWith("caravan/", StringComparison.Ordinal))
                .Select(h => new NetworkJournalEntry(DispatchCaravan: new("go", 0, h.Order["caravan/".Length..], "road", "hub", "mill", "leader", CoinEscrow: 1))).ToArray();
            Bank = AccountLedger.Restore(JsonSerializer.Deserialize<LedgerImage>(bank ?? SaveBank(), EngineSession.Json)!, new(caravans, null!));
            Book = Commerce.Restore(JsonSerializer.Deserialize<CommerceImage>(save, EngineSession.Json)!, Bank, world);
        }
    }

    private sealed record Sample(string World, string Book, string Bank);

    /// <returns>Books as they were when something first came up.</returns>
    private static List<Sample> RandomBooks()
    {
        var samples = new List<Sample>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int seed = 0; seed < 12; seed++)
        {
            string world = $"town{seed}";
            Town running = new(world), opened = new(world);
            opened.Book.KeepState(100_000);
            foreach (var town in new[] { running, opened }) Settle(town.Bank);
            var trader = new Trader(seed);
            for (int step = 0; step < 900; step++)
            {
                bool look = step % 15 == 14;
                foreach (var trade in trader.Next(running))
                {
                    // Half-delivered orders and hired helpers don't last long.
                    look |= trade.Kind is "deliver" or "source";
                    string expected = running.Do(trade), got = opened.Do(trade);
                    Require(expected == got, $"{world}, step {step}: {trade}\nis '{expected}' in one and '{got}' in the other.");
                }
                if (!look) continue;
                string save = opened.Save();
                opened.Open(save);
                Require(opened.Save() == save, $"{world}, step {step}: saved again, it's different.");
                Same(running.Book, opened.Book, world);
                int before = seen.Count;
                Collect(JsonNode.Parse(save)!["state"]!, "", seen);
                if (seen.Count > before) samples.Add(new(world, save, opened.SaveBank()));
                if (step % 150 != 149) continue;
                // The same trades without a saved state, replayed from the start.
                var replayed = new Town(world) { Bank = running.Bank };
                replayed.Open(running.Save());
                Same(replayed.Book, opened.Book, world);
            }
        }
        // These come with trades that go. See DropsNothingNeeded, Repeats and NewTradeRules.
        string[] all = [.. Properties(typeof(TradeState), "").Except(["nextDrop", "carriers", "shops.input", "shops.equipment", "usedOnTheWay", "batchOnTheWay"])];
        Require(all.Length > 60, "Setup: the list of what a state can hold is too short.");
        Require(!all.Except(seen).Any(), $"These random books never had: {string.Join(", ", all.Except(seen))}");
        return samples;
    }

    // Names every part of a save, such as shops.company.reason. What a map holds goes by the map's name.
    private static void Collect(JsonNode? node, string path, HashSet<string> into)
    {
        if (path.Length > 0) into.Add(path);
        if (node is JsonArray rows) foreach (var row in rows) Collect(row, path, into);
        if (node is JsonObject row2) foreach (var (key, value) in row2) Collect(value, Maps.Contains(path) ? path : path.Length == 0 ? key : $"{path}.{key}", into);
    }

    private static readonly HashSet<string> Maps = [.. typeof(TradeState).GetProperties().Where(p => p.PropertyType.Name.StartsWith("Dictionary", StringComparison.Ordinal)).Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)), "shops.company.costs"];

    private static IEnumerable<string> Properties(Type type, string path)
    {
        foreach (var p in type.GetProperties())
        {
            string name = path + JsonNamingPolicy.CamelCase.ConvertName(p.Name);
            yield return name;
            var inner = p.PropertyType.IsArray ? p.PropertyType.GetElementType()! : p.PropertyType;
            // Trades and lots are records of their own, tested elsewhere.
            if (inner.Namespace == typeof(TradeState).Namespace && inner.IsNotPublic)
                foreach (string deeper in Properties(inner, name + ".")) yield return deeper;
        }
    }

    private static readonly string[] People = ["p0", "p1", "p2", "p3", "p4", "p5", "p6"], Places = ["s0", "s1"], Goods = ["wheat", "flour", "bread", "salt"];

    private static void Settle(AccountLedger bank)
    {
        for (int i = 0; i < People.Length; i++) bank.Open(new(People[i], "coin", 40 + 130 * i));
    }

    /// <summary>Picks trades that mostly make sense, of every kind there is. A few are wrong on purpose.</summary>
    private sealed class Trader(int seed, bool small = false)
    {
        private readonly Random r = new(seed);
        private static readonly int[] Workshop = [0, 2, 5, 14, 14, 16, 16, 16, 25, 26, 28, 28];
        private readonly List<Trade> away = [];
        private long t;
        private int ids;

        private T One<T>(IReadOnlyList<T> rows) => rows[r.Next(rows.Count)];
        private string Id() => $"e{ids++}";
        // The smallest amount there may be, every other time.
        private int Or(int least, int usual) => small && r.Next(2) == 0 ? least : usual;
        private int Some(int max) => r.Next(12) == 0 ? max + 1 : r.Next(1, max + 1);

        internal Trade[] Next(Town town)
        {
            if (r.Next(5) == 0) t += r.Next(1, 3);
            var v = town.Book.View();
            string a = One(People), b = One(People), site = One(Places), good = One(Goods);
            var free = v.Lots.Where(l => l.Condition > 0 && l.Owner == l.Holder && v.Offers.All(o => o.LotId != l.Id)).ToArray();
            var lot = free.Length > 0 ? One(free) : null;
            var saw = lot == null ? null : free.FirstOrDefault(l => l.Good == "saw" && l.Owner == lot.Owner && l.Site == lot.Site && l.Id != lot.Id);
            // What a workshop made comes first, or few would ever buy it.
            var offer = v.Offers.LastOrDefault(o => o.Id == o.LotId && r.Next(2) == 0) ?? (v.Offers.Length > 0 ? One(v.Offers) : null);
            var open = v.Workshops?.Where(w => !w.Closed).Select(w => w.Permit).ToArray() ?? [];
            var shop = open.Length > 0 ? One(open) : null;
            var debts = v.Agreements.Where(l => l.Balance > 0 && !l.Defaulted).ToArray();
            var plans = v.Procurement?.Where(p => p.State is not ("fulfilled" or "stopped")).ToArray() ?? [];
            Trade? Try(Func<Trade?> plan)
            {
                try { return plan(); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException) { return null; }
            }
            // Every other book is mostly about workshops: goods, reports, permits, workers, batches, sales and deliveries.
            Trade?[] trades = (seed % 2 == 1 && r.Next(3) > 0 ? One(Workshop) : r.Next(34)) switch
            {
                0 or 1 => [new(Id(), "stock", a, t, Site: site, Good: good, Units: r.Next(1, 13))],
                2 => [new(Id(), "stock", lot?.Owner ?? a, t, Site: lot?.Site ?? site, Good: "saw", Units: 1)],
                3 when lot != null => [r.Next(2) == 0 ? new(Id(), "give", lot.Owner, t, lot.Id, b, Units: Some(lot.Units)) : new(Id(), "consume", lot.Owner, t, lot.Id, Units: Some(lot.Units))],
                4 when lot != null => [new(Id(), "produce", lot.Owner, t, lot.Id, b, Good: good, Units: Some(lot.Units), Wage: r.Next(3), Tool: saw?.Id)],
                5 or 6 or 7 => [.. People.Where(_ => r.Next(2) == 0).Select(p => new Trade(Id(), "shortage", p, t, Site: shop?.Site ?? site, Good: shop?.Good ?? good))],
                8 => [new(Id(), "satisfied", a, t, Site: site, Good: good)],
                9 when lot != null => [new(Id(), "supplyPolicy", lot.Owner, t, lot.Id, Units: Some(lot.Units), Price: r.Next(6, 12)) { UnitCost = Or(0, r.Next(1, 6)) }],
                10 when v.SupplyPolicies != null => [One(v.SupplyPolicies) is var p ? new(Id(), "retirePolicy", p.ActorId, t, p.EventId) : null],
                11 or 12 when lot != null => [new(Id(), r.Next(4) == 0 ? "venture" : "offer", lot.Owner, t, lot.Id, Units: Some(lot.Units), Price: Or(1, r.Next(2, 9)), Wage: Or(0, 1))],
                13 when offer != null => [new(Id(), "close", offer.Seller, t, offer.Id)],
                14 or 15 when offer != null => [new(Id(), "buy", a, t, offer.Id, b, site, v.Lots.First(l => l.Id == offer.LotId).Good, Some(offer.Units), offer.Price, r.Next(3), t + Or(0, r.Next(1, 60)))],
                16 or 17 or 18 or 19 or 20 when v.Orders.Length > 0 => Move(v.Orders.FirstOrDefault(o => open.Any(w => w.Business != null && w.ActorId == o.Seller) && r.Next(3) > 0) ?? One(v.Orders), v, b),
                21 when v.Lots.FirstOrDefault(l => l.Holder != l.Owner) is { } held => [new(Id(), "return", held.Holder, t, held.Id, Site: held.Site)],
                22 => [One(new[] { "loan", "deposit", "equity" }) is var kind ? new(Id(), kind, a, t, Other: b, Price: r.Next(1, 60), Due: t + Or(1, r.Next(1, 20)), InterestBps: kind == "equity" ? 0 : small ? One([0, 1, 10_000]) : 500) : null],
                23 when debts.Length > 0 => [Pay(debts.FirstOrDefault(d => d.Kind != "equity" && d.Due < t && d.Balance > town.Bank.Balance(d.Debtor).Amount) ?? One(debts), town, Try)],
                24 => [new(Id(), One(new[] { "wage", "tax" }), a, t, Other: b, Price: r.Next(1, 20))],
                25 when lot != null && saw != null => [new(Id(), "workshop", lot.Owner, t, lot.Id, Site: lot.Site, Good: lot.Good == "bread" ? "flour" : "bread", Units: Or(1, r.Next(2, 40)), Price: r.Next(14, 30), Wage: Or(1, r.Next(1, 4)), Due: t + r.Next(60, 220), Tool: saw.Id, Waste: r.Next(4) / 3)
                    { UnitCost = Or(0, r.Next(1, 3)), Business = r.Next(3) == 0 ? null : new(Or(1, 4), Or(1, 9), Or(1, 2), r.Next(20, 400), Or(1, r.Next(1, 3)), r.Next(3, 12)) }],
                26 when shop != null => [new(Id(), "applyWork", a, t, Site: shop.Site, Good: shop.Good, Units: Or(1, r.Next(1, 9)), Wage: r.Next(1, (int)shop.Wage + 1), Due: shop.Due) { Term = shop.Business != null && r.Next(2) == 0 ? new(shop.EventId, Or(1, r.Next(1, 5))) : null }],
                27 => [r.Next(9) == 0 && shop != null ? new(Id(), "shutWorkshop", shop.ActorId, t, shop.EventId) : r.Next(9) == 0 && v.Applications != null ? One(v.Applications) is var work ? new(Id(), "withdrawWork", work.ActorId, t, work.EventId) : null : null],
                28 or 29 or 30 when shop != null => [Try(() => shop.Business != null && r.Next(2) == 0
                    ? town.Book.Review(new(Id(), shop.EventId, t), town.Bank, forecast: (permit, _) => (permit.Waste, null)).Next
                    : town.Book.Plan(new(Id(), t, shop.Site!, shop.Good!), town.Bank, null, _ => true, who => town.Book.LastWork(who) < t, (permit, _) => (permit.Waste, null)).Batch)],
                31 => Order(plans, offer, v, a, site, good),
                32 => [Rent(v, a, b, site)],
                33 => [Away(lot, a, b)],
                _ => []
            };
            return [.. trades.OfType<Trade>()];
        }

        private Trade?[] Move(Cargo job, TradeView v, string b)
        {
            var plan = v.Procurement?.FirstOrDefault(p => p.OrderId == job.Id);
            // Somebody else offers to carry it on, and the buyer looks for them right away.
            if (plan?.State == "ordered" && r.Next(6) == 0)
                return [new(Id(), "carrierFailed", job.Carrier, t, job.Id),
                    new(Id(), "freightBid", b, t, Site: job.Site, Good: job.Good, Units: job.Units + 5, Wage: 1, Due: job.Due + 5) { Destination = job.Destination, Transit = 1 },
                    new(Id(), "source", job.Buyer, t, plan.Id)];
            return [Carry(job, plan, b)];
        }

        private Trade Carry(Cargo job, Procurement? plan, string b)
        {
            if (plan != null && r.Next(job.Picked ? 20 : 4) == 0) return job.Picked ? new(Id(), "carrierFailed", job.Carrier, t, job.Id) : new(Id(), "supplierFailed", job.Buyer, t, job.Id);
            if (!job.Picked) return r.Next(12) == 0 ? new(Id(), "cancel", job.Buyer, t, job.Id) : new(Id(), "pickup", job.Carrier, t, job.Id, Site: job.Site);
            if (plan?.State == "handover" || r.Next(8) == 0) return new(Id(), "handover", job.Carrier, t, job.Id, plan?.Replacement ?? b, job.Site);
            if (job.Site != job.Destination) return new(Id(), "move", job.Carrier, t, job.Id, Site: job.Destination);
            return t > job.Due ? new(Id(), "cancel", job.Buyer, t, job.Id) : new(Id(), "deliver", job.Carrier, t, job.Id, Units: r.Next(3) > 0 ? 1 : Some(job.Units));
        }

        private Trade? Pay(Funding debt, Town town, Func<Func<Trade?>, Trade?> attempt) => r.Next(4) switch
        {
            0 => new(Id(), "default", debt.Debtor, t, debt.Id),
            1 when debt.Kind == "equity" => new(Id(), "dividend", debt.Debtor, t, debt.Id, Price: r.Next(1, 9)),
            2 => attempt(() =>
            {
                string id = Id();
                return new(id, "settleDebts", debt.Debtor, t) { Settlement = new("equal", $"court{id}", town.Book.Preview(new(id, debt.Debtor, t, "equal", $"court{id}"), town.Bank).Token) };
            }),
            _ => new(Id(), "repay", debt.Debtor, t, debt.Id, Price: r.Next(1, (int)Math.Min(debt.Balance, 30) + 1))
        };

        private Trade?[] Order(Procurement[] plans, Offer? offer, TradeView v, string a, string site, string good)
        {
            if (offer != null) (good, site) = v.Lots.First(l => l.Id == offer.LotId) is var l ? (l.Good, l.Site) : (good, site);
            string to = Places.First(p => p != site);
            if (plans.Length == 0 || r.Next(4) == 0)
                return [new(Id(), "procure", a, t, Site: to, Good: good, Units: r.Next(1, 1 + Math.Min(7, offer?.Units ?? 7)), Price: (offer?.Price ?? 2) + Or(0, r.Next(5)), Wage: Or(1, r.Next(2, 4)), Due: t + Or(6, r.Next(20, 90)))];
            var plan = plans.FirstOrDefault(p => p.State == "stranded") ?? One(plans);
            if (r.Next(15) == 0) return [new(Id(), "stopProcurement", plan.Buyer, t, plan.Id)];
            if (r.Next(15) == 0 && v.FreightBids != null) return [One(v.FreightBids) is var bid ? new(Id(), "withdrawBid", bid.ActorId, t, bid.EventId) : null];
            string from = plan.OrderId == null ? v.Lots.FirstOrDefault(x => x.Good == plan.Good && x.Site != plan.Destination)?.Site ?? site : v.Orders.First(o => o.Id == plan.OrderId).Site;
            return [new(Id(), "freightBid", a, t, Site: from, Good: plan.Good, Units: plan.Requested, Wage: 1, Due: plan.Due + 5) { Destination = plan.Destination, Transit = 1 },
                new(Id(), "source", plan.Buyer, t, plan.Id)];
        }

        private Trade? Rent(TradeView v, string a, string b, string site)
        {
            var firm = v.Firms is { Length: > 0 } firms ? One(firms) : null;
            var lease = v.Leases?.Where(l => l.Active).ToArray() is { Length: > 0 } leases ? One(leases) : null;
            return r.Next(8) switch
            {
                0 => new(Id(), "openFirm", a, t, Site: site) { FirmId = $"f{r.Next(40)}" },
                1 when firm != null => new(Id(), "addBranch", firm.Owner, t, Site: site) { FirmId = firm.FirmId },
                2 or 3 => new(Id(), "grantLease", a, t, Other: firm?.Owner ?? b, Site: firm?.Sites[0] ?? site, Due: t + Or(1, r.Next(5, 60))) { Lease = new(Or(1, r.Next(1, 40)), Or(1, r.Next(2, 8)), Or(0, 1), Or(1, r.Next(1, 3)), r.Next(2) == 0 ? firm?.FirmId : null) },
                4 or 5 when lease != null => new(Id(), r.Next(3) == 0 ? "endLease" : "defaultLease", lease.Landlord, t, lease.LeaseId),
                6 when lease != null => new(Id(), "payRepair", lease.Tenant, t, lease.LeaseId, b, Price: r.Next(1, 5)),
                7 when lease != null => new(Id(), "payRent", lease.Tenant, t, lease.LeaseId),
                _ => null
            };
        }

        // What other modules do with goods: crews, apprentices, caravans, markets, contests, workdays and estates.
        private Trade? Away(Lot? lot, string a, string b)
        {
            if (away.Count > 0 && r.Next(3) == 0)
            {
                var out1 = One(away);
                away.Remove(out1);
                string next = out1.Kind switch { "crewCommit" => One(new[] { "crewConsume", "crewRefund" }), "apprenticeLoan" => "apprenticeReturn", _ => One(new[] { "caravanLoss", "caravanDeliver", "caravanReturn" }) };
                return out1 with { EventId = Id(), Kind = next, Tick = t, Reference = out1.Kind == "apprenticeLoan" ? out1.Reference : out1.EventId, Site = next == "caravanDeliver" ? out1.Other : out1.Site, Units = out1.Units };
            }
            if (lot == null) return null;
            int units = r.Next(1, lot.Units + 1);
            var trade = r.Next(9) switch
            {
                0 or 1 => new Trade(Id(), "crewCommit", lot.Owner, t, lot.Id, "stage", lot.Site, lot.Good, units, Tool: "bridge"),
                2 or 3 => new(Id(), "apprenticeLoan", lot.Owner, t, lot.Id, b, lot.Site, Tool: $"contract{r.Next(9)}"),
                4 or 5 => new(Id(), "caravanLoad", lot.Owner, t, lot.Id, "far", lot.Site, lot.Good, units, Tool: "caravan"),
                6 => new(Id(), One(new[] { "contestLot", "marketLot" }), lot.Owner, t, lot.Id, b, Units: units),
                7 => new(Id(), "exportWorkday", lot.Owner, t, lot.Id, Site: lot.Site, Good: lot.Good, Units: units),
                _ => r.Next(2) == 0 ? new(Id(), "inherit", a, t, Other: b) : new(Id(), "inherit", a, t) { Allocations = [.. People.Where(p => p != a).Take(2).Select(p => new HeirAllocation(p, 5000))] }
            };
            if (trade.Kind is "crewCommit" or "apprenticeLoan" or "caravanLoad") away.Add(trade);
            return trade;
        }
    }
}
