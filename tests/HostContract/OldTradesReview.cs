#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>What the second independent review found (#413, part 3): what a workshop works with, inherited goods, money that is held, and orders on their way.</summary>
internal static partial class SavedTradeStateContract
{
    /// <summary>A workshop goes by the names of its tool and material. New goods with one of those names would become part of it.</summary>
    private static void WhatAWorkshopWorksWith()
    {
        var plain = new Stall();
        plain.Do(new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 9), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1), Bakery(),
            new("n1", "shortage", "p3", 0, Site: "s0", Good: "bread"), new("n2", "shortage", "p4", 0, Site: "s0", Good: "bread"), new("sold", "consume", "p1", 0, "saw", Units: 1), new("eaten", "consume", "p1", 0, "flour", Units: 9));
        plain.Gone("flour", "saw", "sold", "eaten");
        Taken(plain, "saw", "flour");
        plain.Do(new Trade("shut", "shutWorkshop", "p1", 0, "shop"));
        plain.Gone("shop");
        FreeAgain(plain, "saw", "flour");

        // A business has its tool and its flour delivered.
        var s = new Stall();
        s.Do(new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 1), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1), Bakery("soaking", waste: 1),
            new("apply", "applyWork", "p2", 0, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999), new("n1", "shortage", "p3", 0, Site: "s0", Good: "bread"), new("n2", "shortage", "p4", 0, Site: "s0", Good: "bread"),
            new("n3", "shortage", "p0", 0, Site: "s0", Good: "bread"), new("sold", "consume", "p1", 0, "saw", Units: 1),
            new("saws", "stock", "p3", 0, Site: "s1", Good: "saw", Units: 1), new("sacks", "stock", "p3", 0, Site: "s1", Good: "flour", Units: 9), new("o1", "offer", "p3", 0, "saws", Units: 1, Price: 5), new("o2", "offer", "p3", 0, "sacks", Units: 9, Price: 2));
        Trade Next(string id) => s.Town.Book.Review(new(id, "shop", s.At), s.Town.Bank, forecast: (permit, _) => (permit.Waste, null)).Next ?? throw new Exception($"Setup: nothing to buy at {id}.");
        void Deliver(string what, string good)
        {
            var order = Next($"{what}-plan");
            Require(order.Kind == "restock" && order.Good == good, $"Setup: {order} should buy {good}.");
            s.Do(order, new Trade($"{what}-haul", "freightBid", "p6", 0, Site: "s1", Good: good, Units: 9, Wage: 1, Due: 9_999) { Destination = "s0", Transit = 1 });
            s.Do(Next($"{what}-order"));
            s.Do(new Trade($"{what}-up", "pickup", "p6", 0, $"{what}-order", Site: "s1"));
            s.At++;
            s.Do(new Trade($"{what}-on", "move", "p6", 0, $"{what}-order", Site: "s0"));
            s.At++;
            s.Do(new Trade(what, "deliver", "p6", 0, $"{what}-order", Units: order.Units));
            s.At++;
        }
        Deliver("tool", "saw");
        Deliver("sack", "flour");
        s.Do(s.Town.Book.Plan(new("batch", s.At, "s0", "bread"), s.Town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!);
        Deliver("bag", "flour");
        var company = s.Town.Book.Capture().State!.Shops!.Single().Company!;
        Require(company.Tool == "tool" && company.Costs.ContainsKey("bag"), $"Setup: the workshop should work with what was delivered, not with {company.Tool} and {string.Join(", ", company.Costs.Keys)}.");
        s.Do(new("broken", "consume", "p1", 0, "tool", Units: 1), new("eaten", "consume", "p1", 0, "bag", Units: s.Town.Book.View().Lots.Single(l => l.Id == "bag").Units));
        s.Gone("tool", "bag", "broken", "eaten");
        Taken(s, "tool", "bag");
        // Closed, but its bread isn't sold yet.
        s.Do(new Trade("shut", "shutWorkshop", "p1", 0, "shop"));
        s.Kept("Its bread isn't sold", "shop");
        Taken(s, "tool", "bag");
        s.Do(new Trade("bread", "consume", "p1", 0, "batch", Units: s.Town.Book.View().Lots.Single(l => l.Id == "batch").Units));
        s.Gone("shop");
        FreeAgain(s, "tool", "bag");

        // A process says what was added to it.
        var fire = new Stall(1);
        fire.Do(new("clay", "stock", "p5", 0, Site: "s0", Good: "clay", Units: 6), new("sand", "stock", "p5", 0, Site: "s0", Good: "sand", Units: 1), new("kiln", "stock", "p5", 0, Site: "s0", Good: "kiln", Units: 1));
        fire.Round();
        fire.Round();
        Lot Now(string id) => fire.Town.Book.View().Lots.Single(l => l.Id == id);
        var pots = new Trade("pots", "produce", "p5", fire.At, "clay", Site: "s0", Good: "pot", Units: 6, Tool: "kiln", Waste: 1) { Conversion = new("fire", Now("clay"), Now("kiln"), Now("sand")) };
        fire.Do(pots with { Proof = fire.Town.Book.ConversionProof(pots) });
        fire.At++;
        fire.Do(new Trade("later", "tax", "p5", 0, Other: "p6", Price: 1));
        Require(fire.Has("pots") && !fire.Has("sand") && fire.Town.Book.View().Lots.All(l => l.Id != "sand"), "Setup: the sand is used up, and only the process remembers it.");
        Taken(fire, "sand", "clay");
    }

    /// <summary>An estate gives everything new names, and no trade says so. Whoever used the old ones since still counts.</summary>
    private static void UsedBeforeAnEstate()
    {
        Trade will = new("will", "inherit", "p1", 0) { Allocations = [new("p2", 6_000), new("p3", 4_000)] };
        Trade saw = new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1), flour = new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 9);
        foreach (string kind in new[] { "produce", "barter", "makeBatch" })
        {
            var s = new Stall();
            s.Round();
            s.Round();
            if (kind == "barter") s.Do(flour, saw with { ActorId = "p2" });
            else s.Do(flour, saw);
            if (kind == "makeBatch") s.Do(Bakery(), new("apply", "applyWork", "p2", 0, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999), new("n1", "shortage", "p3", 0, Site: "s0", Good: "bread"), new("n2", "shortage", "p4", 0, Site: "s0", Good: "bread"));
            Trade use = kind switch
            {
                "produce" => new("use", kind, "p1", 0, "flour", "p5", Good: "bread", Units: 2, Wage: 1, Tool: "saw"),
                "barter" => new("use", kind, "p1", 0, "flour", "p2", Tool: "saw"),
                _ => s.Town.Book.Plan(new("use", s.At, "s0", "bread"), s.Town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!
            };
            Trade[] shut = kind == "makeBatch" ? [new("shut", "shutWorkshop", "p1", 0, "shop"), new("eaten", "consume", "p1", 0, "use", Units: use.Units)] : [];
            s.Do([use, .. shut, will]);
            s.Town.Book.KeepState(2 + shut.Length);
            s.At++;
            s.Do(new Trade("later", "tax", "p5", 0, Other: "p6", Price: 1));
            s.Town.Book.KeepState(1_000);
            Require(s.Has("use") && !s.Has("saw") && !s.Has("shop") && s.Town.Book.View().Lots.Any(l => l.Id == "saw/h0") && s.Town.Book.View().Lots.All(l => l.Id != "saw"), $"Setup: {kind}: the saw has a new name, and only what it was used for remembers the old one.");
            Taken(s, "saw");
            s.Town.Book.KeepState(0);
            s.Round();
            s.Round();
            FreeAgain(s, "saw");
        }

        // For some trades it says what they belong to. That isn't the name of a trade, and nobody has it.
        var c = new Stall();
        c.Do(new Trade("wood", "stock", "p1", 0, Site: "s0", Good: "wood", Units: 9), saw);
        c.Do(new("crew", "crewCommit", "p1", 0, "wood", "walls", "s0", "wood", 2, Tool: "roof"), new("lent", "apprenticeLoan", "p1", 0, "saw", "p2", "s0", Tool: "lessons"), new("load", "caravanLoad", "p1", 0, "wood", "s1", "s0", "wood", 2, Tool: "wagon"));
        c.Kept("They aren't over", "crew", "lent", "load");
        foreach (string name in new[] { "roof", "lessons", "wagon" }) Require(!c.Town.Book.HasEvent(name), $"There's no trade {name}.");
        FreeAgain(c, "roof", "lessons", "wagon");
    }

    private static void Taken(Stall s, params string[] names)
    {
        foreach (bool opened in new[] { false, true })
        {
            if (opened) s.Town.Open(s.Town.Save());
            foreach (string name in names)
            {
                Require(!s.Has(name) && s.Town.Book.HasEvent(name), $"Setup: the trade {name} must be gone, and other modules must see that its name is taken.");
                s.Refused(new(name, "stock", "p1", s.At, Site: "s0", Good: "ale", Units: 7), StillUsed);
                s.Refused(new(name, "wage", "p5", s.At, Other: "p6", Price: 1), StillUsed);
            }
        }
    }

    private static void FreeAgain(Stall s, params string[] names)
    {
        foreach (string name in names)
        {
            Require(!s.Town.Book.HasEvent(name), $"Nothing needs {name} any more.");
            s.Do(new Trade(name, "stock", "p1", 0, Site: "s0", Good: "ale", Units: 7));
        }
        s.Town.Open(s.Town.Save());
    }

    /// <summary>What heirs get is named after the goods they come from, whatever else has that name. Such a book has to open.</summary>
    private static void InheritedNames()
    {
        string[] twice = ["wood/h0", "wood/h1"];
        foreach (var (what, trades) in new (string, Func<string, Trade[]>)[]
        {
            ("a wage", name => [new(name, "wage", "p5", 0, Other: "p6", Price: 1)]),
            ("a tax", name => [new(name, "tax", "p5", 0, Other: "p6", Price: 1)]),
            ("a debt", name => [new(name, "loan", "p3", 0, Other: "p4", Price: 1, Due: 9_999)]),
            ("a shortage", name => [new(name, "shortage", "p3", 0, Site: "s0", Good: "ale")]),
            ("other goods that are used up", name => [new(name, "stock", "p5", 0, Site: "s1", Good: "ale", Units: 1), new($"{name}/used", "consume", "p5", 0, name, Units: 1)]),
            ("other goods that are still there", name => [new(name, "stock", "p5", 0, Site: "s1", Good: "ale", Units: 1)])
        })
            foreach (int keep in new[] { 0, 8, 1_000 })
            {
                var s = new Stall(keep);
                Trade will = new("will", "inherit", "p1", 0) { Allocations = [new("p2", 6_000), new("p3", 4_000)] };
                s.Round();
                s.Do(new Trade("wood", "stock", "p1", 0, Site: "s0", Good: "wood", Units: 50));
                foreach (string name in twice) s.Do(trades(name));
                s.Do(will);
                var shares = s.Town.Book.View().Lots.Where(l => l.Good == "wood").OrderByDescending(l => l.Units).ToArray();
                Require(shares.Select(l => (l.Owner, l.Units)).SequenceEqual([("p2", 30), ("p3", 20)]), $"Setup: {what}, {keep} kept: {string.Join(", ", shares.Select(l => l.ToString()))}.");
                Require(shares.All(l => twice.Contains(l.Id) != (what == "other goods that are still there")), $"Setup: {what} should have the name of an heir's share.");
                for (int i = 0; i < 3; i++)
                {
                    s.At++;
                    s.Do(new Trade($"later{i}", "tax", "p5", 0, Other: "p6", Price: 1));
                    string save = s.Town.Save();
                    s.Town.Open(save);
                    Require(s.Town.Save() == save, $"{what}, {keep} kept: opened and saved again, it's different.");
                }
                // Those shares are goods like any others.
                s.Do(new Trade("mine", "consume", "p2", 0, shares[0].Id, Units: 30));
                s.Wait();
            }

        // With a name this long the engine shortens it. And not every estate has as many heirs.
        foreach (string wood in new[] { "wood", new string('w', 254) })
            foreach (int[] estates in new[] { new[] { 2, 4 }, [4, 2] })
            {
                string[] Shares(params string[] taken)
                {
                    var s = new Stall(1_000);
                    s.Round();
                    s.Do([.. taken.Select(name => new Trade(name, "wage", "p5", 0, Other: "p6", Price: 1))]);
                    var got = new List<string>();
                    foreach (int heirs in estates)
                    {
                        string lot = $"{heirs}{wood}";
                        s.Do(new Trade(lot, "stock", "p1", 0, Site: "s0", Good: $"wood{heirs}", Units: 40),
                            new Trade($"will{heirs}", "inherit", "p1", 0) { Allocations = [.. Enumerable.Range(0, heirs).Select(i => new HeirAllocation($"p{i + 2}", 10_000 / heirs))] });
                        got.AddRange(s.Town.Book.View().Lots.Where(l => l.Good == $"wood{heirs}").Select(l => l.Id));
                    }
                    s.Town.Book.KeepState(12);
                    s.At++;
                    s.Do(new Trade("later", "tax", "p5", 0, Other: "p6", Price: 1));
                    Require(s.Town.Book.DroppedCount > 0 && taken.All(s.Has), "Setup: some trades are gone, but none of these.");
                    s.Town.Open(s.Town.Save());
                    return [.. got];
                }
                string[] shares = Shares();
                Require(shares.Length == 6 && shares.All(id => id.StartsWith("inh/", StringComparison.Ordinal) == wood.Length > 9), $"Setup: {string.Join(" ", shares)}.");
                Require(Shares(shares).SequenceEqual(shares), "What the heirs get has the same names, whatever else has them.");
            }

        // A name that no heir's share can have still tells what the goods are.
        foreach (string name in new[] { "wood/h2", "wood/h", "h0", "wood/1", "wood", "inh/wood", "inh/wood/2", "inh/wood/1/" })
        {
            var s = new Stall(20);
            s.Round();
            s.Do(new Trade("inn", "stock", "p1", 0, Site: "s0", Good: "ale", Units: 5));
            s.Do(new Trade("will", "inherit", "p1", 0) { Allocations = [new("p2", 6_000), new("p3", 4_000)] }, new Trade(name, "stock", "p4", 0, Site: "s0", Good: "wood", Units: 50));
            s.At++;
            s.Do(new Trade("later", "tax", "p5", 0, Other: "p6", Price: 1));
            Require(s.Town.Book.DroppedCount > 0 && s.Has(name), "Setup: some trades are gone, but not this one.");
            var sample = new Sample("stall", s.Town.Save(), s.Town.SaveBank());
            var book = JsonNode.Parse(sample.Book)!.AsObject();
            var lot = book["state"]!["lots"]!.AsArray().Single(l => (string?)l!["id"] == name)!;
            lot["units"] = 51;
            Require(Try(sample, sample.Book) == null && Try(sample, Sealed(sample, book)!) != null, $"51 units of {name} opened, and its trade says 50.");
        }
    }

    /// <summary>Flour from their own field costs a business nothing. That's the smallest a cost can be, and such a book has to open.</summary>
    private static void MaterialForNothing()
    {
        foreach (long cost in new[] { 0, 1 })
        {
            var s = new Stall();
            s.Do(new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 9), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1), Bakery("soaking", waste: 1) with { UnitCost = cost },
                new("apply", "applyWork", "p2", 0, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999), new("n1", "shortage", "p3", 0, Site: "s0", Good: "bread"), new("n2", "shortage", "p4", 0, Site: "s0", Good: "bread"));
            s.Kept("It's open", "shop");
            s.Do(s.Town.Book.Plan(new("batch", s.At, "s0", "bread"), s.Town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!);
            s.Kept("Its bread isn't sold", "shop");
            var shop = s.Town.Book.Capture().State!.Shops!.Single();
            int made = shop.Produced;
            Require(made > 0 && shop.Company!.Costs["flour"] == cost && shop.Expenses == made * (1 + 2 * cost), $"Material for {cost}: {made} made for {shop.Expenses}.");
        }
    }

    /// <summary>What only shows long after opening: a value that a later trade can't cope with, or one that contradicts what's still there.</summary>
    private static void BreaksLater()
    {
        var s = new Stall(9);
        s.Do(new Trade("firm", "openFirm", "p1", 0, Site: "s0") { FirmId = "f" }, new("ale", "stock", "p2", 0, Site: "s0", Good: "ale", Units: 9), new("sale", "offer", "p2", 0, "ale", Units: 9, Price: 3));
        s.Do(new Trade("open", "grantLease", "p2", 0, Other: "p1", Site: "s0", Due: 9_999) { Lease = new(1, 500, FirmId: "f") }, new Trade("ended", "grantLease", "p2", 0, Other: "p3", Site: "s1", Due: 9_999) { Lease = new(1, 500) });
        s.Round();
        s.Round();
        s.Do(new("order", "buy", "p4", 0, "sale", "p6", "s1", "ale", 4, 3, 1, 9_999), new("never", "cancel", "p4", 0, "order"), new("over", "endLease", "p2", 0, "ended"));
        Require(s.Town.Book.DroppedCount > 0 && s.Has("order") && s.Has("over"), "Setup: some trades are gone, but none of these.");
        var sample = new Sample("stall", s.Town.Save(), s.Town.SaveBank());
        Require(Try(sample, sample.Book) == null, $"Setup: it opens unchanged. {Try(sample, sample.Book)}");
        JsonObject Row(JsonNode book, string rows, string id, string name) => book["state"]![rows]!.AsArray().Single(r => (string?)r![id] == name)!.AsObject();
        foreach (var (what, edit) in new (string, Action<JsonNode>)[]
        {
            ("an order that is over, without a carrier", b => b["events"]!.AsArray().Select(e => e!["input"]!).Single(t => (string?)t["eventId"] == "order")["other"] = null),
            ("as many trades as there are numbers", b => b["state"]!["trades"] = long.MaxValue),
            ("an ended lease that goes on", b => Row(b, "leases", "leaseId", "ended")["active"] = true),
            ("a lease of somebody else's firm", b => Row(b, "firmRecords", "firmId", "f")["owner"] = "p3"),
            ("a lease where its firm isn't", b => Row(b, "firmRecords", "firmId", "f")["sites"] = new JsonArray("s1"))
        })
        {
            var book = JsonNode.Parse(sample.Book)!.AsObject();
            edit(book);
            // The trade that opened the firm would say who it belongs to.
            Require(!s.Has("firm") && Try(sample, Sealed(sample, book)!) != null, $"A save with {what} opened.");
        }
    }

    /// <summary>Every coin that is held is for an order that is open, and belongs to whoever gave it.</summary>
    private static void HeldForOpenOrders()
    {
        foreach (string order in new[] { "order", "caravan/c1" })
        {
            var s = new Stall(6);
            s.Do(new("ale", "stock", "p2", 0, Site: "s0", Good: "ale", Units: 9), new("sale", "offer", "p2", 0, "ale", Units: 9, Price: 3));
            s.Round();
            s.Round();
            s.Do(new(order, "buy", "p4", 0, "sale", "p6", "s0", "ale", 4, 3, 1, 9_999), new("done", "buy", "p4", 0, "sale", "p6", "s0", "ale", 1, 3, 1, 9_999), new("up", "pickup", "p6", 0, "done", Site: "s0"), new("there", "deliver", "p6", 0, "done", Units: 1));
            Require(s.Town.Book.DroppedCount > 0 && s.Has("done"), "Setup: some trades are gone, but not the order that was just delivered.");
            var sample = new Sample("stall", s.Town.Save(), s.Town.SaveBank());
            string? Opens(Action<JsonArray, Action<string, long>> edit)
            {
                var bank = JsonNode.Parse(sample.Bank)!;
                var current = bank["compacted"]!["current"]!;
                edit(current["held"]!.AsArray(), (who, coins) =>
                {
                    var account = current["balances"]!.AsArray().Single(b => (string?)b!["account"] == who)!;
                    account["amount"] = (long)account["amount"]! + coins;
                });
                return Try(sample with { Bank = bank.ToJsonString() }, sample.Book);
            }
            JsonObject Row(JsonArray held, string of) => held.Single(h => (string?)h!["order"] == of)!.AsObject();
            JsonObject Held(string of, string who, long coins) => new() { ["order"] = of, ["buyer"] = who, ["funds"] = coins };
            Require(Opens((_, _) => { }) == null, $"Setup: it opens unchanged. {Opens((_, _) => { })}");
            foreach (var (what, edit) in new (string, Action<JsonArray, Action<string, long>>)[]
            {
                ("coins for an order that doesn't exist", (held, pay) => { held.Add(Held("ghost", "p4", 5)); pay("p4", -5); }),
                ("coins for an offer", (held, pay) => { held.Add(Held("sale", "p2", 5)); pay("p2", -5); }),
                ("no coins, for an order that doesn't exist", (held, _) => held.Add(Held("ghost", "p4", 0))),
                ("coins of somebody else", (held, _) => Row(held, order)["buyer"] = "p5"),
                ("an order that is over, by somebody else", (held, _) => Row(held, "done")["buyer"] = "p5"),
                ("one coin more", (held, pay) => { Row(held, order)["funds"] = 17; pay("p4", -1); }),
                ("one coin less", (held, pay) => { Row(held, order)["funds"] = 15; pay("p4", 1); }),
                ("coins for an order that is over", (held, pay) => { Row(held, "done")["funds"] = 1; pay("p4", -1); }),
                ("nothing for an open order", (held, pay) => { held.Remove(Row(held, order)); pay("p4", 16); }),
                ("not even an empty row for an order that is over", (held, _) => held.Remove(Row(held, "done"))),
                ("an order's coins under another name", (held, _) => Row(held, order)["order"] = "ghost"),
                ("the empty row under another name", (held, _) => Row(held, "done")["order"] = "ghost"),
                ("the same row twice", (held, _) => held.Add(Held("done", "p4", 0)))
            })
                Require(Opens(edit) != null, $"{order}: a save with {what} opened.");
            // A book that says it never used an account would stop dropping trades without a bank.
            var book = JsonNode.Parse(sample.Book)!.AsObject();
            book["state"]!["usesAccounts"] = false;
            Require(Try(sample, Sealed(sample, book)!) != null, $"{order}: a book with orders that says it uses no accounts opened.");
        }
    }

    /// <summary>An order is where its last trip took it, with whoever brought it there. As long as that trade is there, the save can't say anything else.</summary>
    private static void OrdersOnTheirWay()
    {
        Trade up = new("up", "pickup", "p6", 0, "order", Site: "s0"), on = new("on", "move", "p6", 0, "order", Site: "s1"), over = new("over", "handover", "p6", 0, "order", "p5", "s1"), half = new("half", "deliver", "p5", 0, "order", Units: 1);
        foreach (var (what, trips, picked, site, carrier, units) in new (string, Trade[], bool, string, string, int)[]
        {
            ("not picked up", [], false, "s0", "p6", 4), ("picked up", [up], true, "s0", "p6", 4), ("moved", [up, on], true, "s1", "p6", 4),
            ("handed over", [up, on, over], true, "s1", "p5", 4), ("partly delivered", [up, on, over, half], true, "s1", "p5", 3), ("twice", [up, on, over, half, half with { EventId = "more", Units = 2 }], true, "s1", "p5", 1)
        })
        {
            var s = new Stall(12);
            s.Do(new("ale", "stock", "p2", 0, Site: "s0", Good: "ale", Units: 9), new("sale", "offer", "p2", 0, "ale", Units: 9, Price: 3));
            s.Round();
            s.Round();
            s.Do(new Trade("order", "buy", "p4", 0, "sale", "p6", "s1", "ale", 4, 3, 1, 9_999));
            s.Do(trips);
            Require(s.Town.Book.DroppedCount > 0 && trips.All(t => s.Has(t.EventId)), "Setup: some trades are gone, but none of these.");
            var sample = new Sample("stall", s.Town.Save(), s.Town.SaveBank());
            string? Opens(Action<JsonNode> edit, int less = 0)
            {
                var book = JsonNode.Parse(sample.Book)!.AsObject();
                edit(book["state"]!["deliveries"]!.AsArray().Single()!);
                var bank = JsonNode.Parse(sample.Bank)!;
                var current = bank["compacted"]!["current"]!;
                // What isn't on its way isn't paid for.
                var row = current["held"]!.AsArray().Single(h => (string?)h!["order"] == "order")!;
                row["funds"] = (long)row["funds"]! + 4 * less;
                var buyer = current["balances"]!.AsArray().Single(b => (string?)b!["account"] == "p4")!;
                buyer["amount"] = (long)buyer["amount"]! - 4 * less;
                return Try(sample with { Bank = bank.ToJsonString() }, Sealed(sample, book) ?? sample.Book);
            }
            Require(Opens(o => (o["picked"], o["site"], o["carrier"], o["units"]) = (picked, site, carrier, units)) == null, $"{what}: it should open as it is.");
            Require(Opens(o => o["units"] = units + 1, 1) != null, $"{what}: more is still to come than was ordered.");
            Require(Opens(o => o["carrier"] = "p3") != null, $"{what}: somebody else has it.");
            if (!picked) continue;
            Require(Opens(o => o["picked"] = false) != null, $"{what}: it could be picked up again.");
            foreach (string other in new[] { "s0", "s1", "s7" }.Where(p => p != site)) Require(Opens(o => o["site"] = other) != null, $"{what}: it's at {site}, not at {other}.");
        }
    }

    /// <summary>Balances are only saved as they are once trades are gone. Before that, the payments tell.</summary>
    private static void BalancesNeedNoSaving(string root)
    {
        foreach (string[] modules in new[] { new[] { "identity", "economy", "commerce" }, ["identity", "economy"] })
        {
            string slot = Path.Combine(root, $"needless{modules.Length}.sim");
            var manifest = new HostManifest(1, "needless", ["actorIds", "accountIds", "openingBalances"], modules) { CheckpointEncoding = "br2", Compaction = new CompactionPolicy(RetainTransfers: 1) { RetainTrades = modules.Length > 2 ? 500 : null } };
            using (var game = EngineSession.Connect(manifest, slot))
            {
                foreach (string who in new[] { "hein", "mara" })
                {
                    game.BindActor(new(who, who, "person"));
                    game.OpenAccount(new(who, "coin", 500));
                }
                for (int i = 0; i < 9; i++) Require(game.Transfer(new($"gift{i}", "hein", "mara", 5)), "Setup: a gift.");
                if (modules.Length > 2) Require(game.Trade(new("rent", "wage", "mara", 1, Other: "hein", Price: 1)), "Setup: rent.");
                game.Save();
            }
            SaveEdits.Refuse(manifest, slot, "br2 epoch metadata", save =>
            {
                var compacted = save["economy"]!["compacted"]!;
                compacted["anchoredBalances"] = new JsonArray();
                compacted["current"] = new JsonObject
                {
                    ["balances"] = new JsonArray(new JsonObject { ["account"] = "hein", ["amount"] = 450 }, new JsonObject { ["account"] = "mara", ["amount"] = 545 }),
                    ["held"] = new JsonArray(new JsonObject { ["order"] = "ghost", ["buyer"] = "mara", ["funds"] = 5 })
                };
            });
        }
    }
}
