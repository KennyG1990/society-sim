#nullable enable
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Goods can take over the name of others. What belonged to the others mustn't come along (#509), and what's known about the goods must (#454).
/// Trades from before these rules are replayed the way they were made, so that older saves open and stay the same.
/// </summary>
internal static partial class SavedTradeStateContract
{
    private const string Mark = "\"rules\":1";
    private static readonly int?[] Keeping = [null, 1_000, 0];

    private static void NewTradeRules()
    {
        OldSavesStayTheSame();
        OldRandomBooks();
        CakeIsNoFlour();
        ThreeKindsOfFlour();
        AShareEarnsNothingForTheWorkshop();
        AToolWorksOncePerTick();
        OneOfTwoSaws();
        NoBatchAfterAnotherUse();
        CakeInTheMeantime();
        NamesFromBefore();
        OldSavesGoOn();
        OldBooksGoOn();
        OrdersCalledLikeGoods();
        OnlyTheUsedSawWaits();
        OldTradesKnowNoRules();
        NamesOfShares();
        CakeCalledLikeADelivery();
        AFreshSawWithAUsedName();
        NoStandingOfferForCake();
        MarksThatDontFit();
        GoodsThatDontFit();
        WaysThatDontFit();
        SomethingMissing();
        OnTheWayForLong();
    }

    private static Town TradingVillage(int? keep, string world = "village")
    {
        var town = new Town(world);
        Settle(town.Bank);
        if (keep is { } n) town.Book.KeepState(n);
        return town;
    }

    private static void Do(Town town, params Trade?[] trades)
    {
        foreach (var t in trades)
        {
            string got = town.Do(t!);
            Require(got == "True", $"{t}: {got}");
        }
    }

    private static WorkshopDecision Batch(Town town, string id, long tick, string good = "bread") =>
        town.Book.Plan(new(id, tick, "s0", good), town.Bank, null, _ => true, who => town.Book.LastWork(who) < tick, (p, _) => (p.Waste, null));

    private static Trade? NextOrder(Town town, string id, long tick) => town.Book.Review(new(id, "shop", tick), town.Bank, forecast: (p, _) => (p.Waste, null)).Next;

    // Opens it again after every trade that matters. A book that keeps everything is replayed as well.
    private static void Reopen(Town town)
    {
        string save = town.Save();
        town.Open(save);
        Require(town.Save() == save, "Saved again, it's different.");
    }

    // Enough of everything that old trades go. As long as they are there, nothing else can have their names.
    private static void Later(Town town, ref long tick, int? keep)
    {
        if (keep == 0) town.Book.KeepState(0);
        for (int round = 0; round < 2; round++)
        {
            tick++;
            for (int i = 0; i < 40; i++) Do(town, new($"pay{tick}-{i}", "wage", "p0", tick, Other: "p6", Price: 1), new($"back{tick}-{i}", "wage", "p6", tick, Other: "p0", Price: 1));
        }
        tick++;
        Do(town, new Trade($"tax{tick}", "tax", "p6", tick, Other: "p0", Price: 1));
    }

    /// <summary>Somebody else works for the shop, and two people want what it makes.</summary>
    private static Trade[] Demand(string good) => [
        new("apply", "applyWork", "p4", 1, Site: "s0", Good: good, Units: 5, Wage: 1, Due: 9_999),
        new("n1", "shortage", "p2", 1, Site: "s0", Good: good), new("n2", "shortage", "p3", 1, Site: "s0", Good: good), new("n3", "shortage", "p6", 1, Site: "s0", Good: good)];

    /// <summary>A bakery works with flour/h1 and saw/h1, both inherited. Then its owner makes cake out of one of them and calls it the same.</summary>
    private static void Rename(Town town, bool business, string lot)
    {
        Trade[] will = [new("will", "inherit", "p1", 0) { Allocations = [new("p2", 5_000), new("p5", 5_000)] }];
        Do(town, new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 4), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 2), will[0],
            (business ? Bakery("soaking", 1) : Bakery(waste: 1)) with { ActorId = "p5", Tick = 1, Reference = "flour/h1", Tool = "saw/h1" });
        Do(town, Demand("bread"));
        Require(Batch(town, "bread", 1).State == "ready", "Setup: the bakery can bake.");
        Do(town, new Trade(lot, "produce", "p5", 2, lot, Good: "cake", Units: town.Book.View().Lots.Single(l => l.Id == lot).Units));
        Require(town.Book.View().Lots.Single(l => l.Id == lot).Good == "cake", $"Setup: {lot} is cake now.");
    }

    /// <summary>What was called wood/h0 and sold comes from the workshop. The wood/h0 after that is inherited.</summary>
    private static void SellBatchAndShare(Town town, bool business)
    {
        Trade Sale(string id, string offer, long tick, string buyer, int units, long price) => new(id, "buy", buyer, tick, offer, "p1", "s0", "wood", units, price, 1, 9_999);
        Do(town, new("grain", "stock", "p5", 0, Site: "s0", Good: "grain", Units: 9), new("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1),
            Bakery(business ? "soaking" : "") with { ActorId = "p5", Tick = 1, Reference = "grain", Good = "wood", Price = 20 });
        Do(town, Demand("wood"));
        Do(town, Batch(town, "wood/h0", 1, "wood").Batch);
        Do(town, Sale("buy1", "wood/h0", 1, "p2", 1, 20), new("up1", "pickup", "p1", 1, "buy1", Site: "s0"), new("here1", "deliver", "p1", 1, "buy1", Units: 1));
        Do(town, new("wood", "stock", "p0", 2, Site: "s0", Good: "wood", Units: 10), new("will", "inherit", "p0", 2) { Allocations = [new("p5", 7_000), new("p1", 3_000)] },
            new("offer", "offer", "p5", 2, "wood/h0", Units: 7, Price: 5), Sale("buy2", "offer", 2, "p3", 7, 5), new("up2", "pickup", "p1", 2, "buy2", Site: "s0"), new("here2", "deliver", "p1", 2, "buy2", Units: 7),
            new("n4", "shortage", "p0", 2, Site: "s0", Good: "wood"), new("n5", "shortage", "p1", 2, Site: "s0", Good: "wood"));
    }

    /// <summary>A workshop makes a batch with its saw at tick 1.</summary>
    private static void Saw(Town town, int saws = 1)
    {
        Do(town, new("flour", "stock", "p5", 0, Site: "s0", Good: "flour", Units: 9), new("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: saws), Bakery() with { ActorId = "p5", Tick = 1 });
        foreach (string who in new[] { "p1", "p2", "p5" })
            foreach (string site in Places) Do(town, new Trade($"wheat-{who}-{site}", "stock", who, 1, Site: site, Good: "wheat", Units: 9));
        Do(town, Demand("bread"));
        Do(town, Batch(town, "bread", 1).Batch);
    }

    // Everyone has wheat everywhere, so only the saw can be in the way.
    private static Trade Cut(string id, string who, long tick, string? saw, string site = "s0") => new(id, "produce", who, tick, $"wheat-{who}-{site}", Good: "chaff", Units: 1, Tool: saw);

    /// <summary>These saves come from the engine as it was before these rules (v6 at 873d83f). The methods above made them there.</summary>
    private static void OldSavesStayTheSame()
    {
        foreach (var (name, book, bank) in OldTradeSaves.All)
        {
            Require(!book.Contains("rules", StringComparison.Ordinal), $"Setup: {name} knows no rules.");
            var town = new Town("village");
            try { town.Open(book, bank); }
            catch (Exception e) { throw new Exception($"{name} has to open: {e.Message} {e.InnerException?.Message}"); }
            Require(town.Save() == book && town.SaveBank() == bank, $"{name}: saved again, it's different.");
            var view = town.Book.View();
            long at = town.Book.View().Tick + 1;
            if (name.StartsWith("cake", StringComparison.Ordinal))
            {
                // What was done stays, but nobody bakes with cake from now on. If the trades are gone, nothing tells any more.
                Require(view.Lots.Any(l => l.Id == "bread" && l.Good == "bread"), $"{name}: the bread made of cake is still there.");
                if (!name.EndsWith("/0", StringComparison.Ordinal)) Require(Batch(town, "more", at).State == "idle", $"{name}: a workshop doesn't bake with cake.");
            }
            if (name.StartsWith("wood", StringComparison.Ordinal)) Require(view.Workshops!.Single().Revenue == 55 && view.Lots.Any(l => l.Id == "second"), $"{name}: what the workshop earned stays.");
            if (name.StartsWith("everyday", StringComparison.Ordinal))
            {
                var now = TradingVillage(name.EndsWith("/null", StringComparison.Ordinal) ? null : 1_000);
                Everyday(now);
                Require(now.Save() == book && now.SaveBank() == bank, $"{name}: the same trades have to give the same save as before.");
            }
            Do(town, new Trade("after", "tax", "p6", at, Other: "p0", Price: 1));
            Reopen(town);
        }
        Require(OldTradeSaves.All.Length == 17, "Setup: all the old saves are there.");
    }

    /// <summary>A batch is made and sold, a saw changes hands later, and somebody leaves their goods to two others.</summary>
    private static void Everyday(Town town)
    {
        Saw(town);
        Do(town, new("buy", "buy", "p2", 1, "bread", "p1", "s0", "bread", 1, 30, 1, 9_999), new("up", "pickup", "p1", 1, "buy", Site: "s0"), new("here", "deliver", "p1", 1, "buy", Units: 1),
            new("lent", "give", "p5", 2, "saw", "p2", Units: 1), Cut("cut", "p2", 2, "lent"), new("ale", "stock", "p0", 2, Site: "s0", Good: "ale", Units: 5),
            new("will", "inherit", "p0", 3) { Allocations = [new("p1", 5_000), new("p2", 5_000)] });
    }

    // The same random trades as elsewhere, made the way they were made before.
    private static void OldRandomBooks() => Parallel.For(0, 12, seed =>
    {
        var rules = typeof(Commerce).GetField("newRules", Hidden)!;
        Town old = TradingVillage(null, $"town{seed}"), kept = TradingVillage(100_000, $"town{seed}");
        rules.SetValue(old.Book, false);
        rules.SetValue(kept.Book, false);
        var trader = new Trader(seed);
        for (int step = 0; step < 600; step++)
        {
            foreach (var trade in trader.Next(old)) Require(old.Do(trade) == kept.Do(trade), $"{seed}: {trade}");
            if (step % 100 != 99) continue;
            foreach (var town in new[] { old, kept })
            {
                string save = town.Save();
                Require(!save.Contains(Mark, StringComparison.Ordinal), $"Setup: {seed} knows no rules.");
                var opened = new Town($"town{seed}");
                opened.Open(save, town.SaveBank());
                Require(opened.Save() == save, $"{seed}, step {step}: saved again, it's different.");
                Require(JsonSerializer.Serialize(opened.Book.View()) is { Length: > 0 }, "It can be looked at.");
            }
        }
    });

    private static void CakeIsNoFlour()
    {
        foreach (int? keep in Keeping)
            foreach (bool business in new[] { false, true })
                foreach (string lot in new[] { "flour/h1", "saw/h1" })
                {
                    string name = $"{lot}, business {business}, keep {keep}";
                    var town = TradingVillage(keep == 0 ? 1_000 : keep);
                    Rename(town, business, lot);
                    long tick = 2;
                    for (int look = 0; look < 3; look++)
                    {
                        Require(Batch(town, "bread", tick).State == "idle", $"{name}: a workshop doesn't work with cake.");
                        if (business)
                        {
                            // It sees what's missing and orders that.
                            Require(NextOrder(town, "need", tick) is { Kind: "restock", Units: var n } need && need.Good == (lot == "saw/h1" ? "saw" : "flour") && n == (lot == "saw/h1" ? 1 : 2), $"{name}: it orders something else: {NextOrder(town, "need", tick)}");
                            Require(town.Book.View().Workshops!.Single().Business!.Materials.Any(m => m.LotId == lot) == false, $"{name}: cake isn't among its materials.");
                        }
                        if (look == 0) Reopen(town);
                        if (look == 1)
                        {
                            Later(town, ref tick, keep);
                            Reopen(town);
                        }
                    }
                    Require(town.Book.DroppedCount > 0 == (keep == 0), $"Setup, {name}: old trades are gone.");
                    var shop = JsonNode.Parse(town.Save())!["state"]?["shops"]![0]!.AsObject();
                    bool told = keep == 0 && !business;
                    Require((string?)shop?["input"] == (told ? "flour" : null) && (string?)shop?["equipment"] == (told ? "saw" : null), $"{name}: only what nothing else tells is saved: {shop}");
                    // Real flour of that name is fine again.
                    Do(town, new Trade("gone", "consume", "p5", tick, lot, Units: town.Book.View().Lots.Single(l => l.Id == lot).Units));
                    Reopen(town);
                    Require(Batch(town, "bread", tick).State == "idle", $"{name}: without it there's no bread either.");
                }
    }

    /// <summary>A business has cake that's called flour/h1, and real flour that was delivered. It works with the flour only, and orders more of it.</summary>
    private static void ThreeKindsOfFlour()
    {
        foreach (int? keep in new int?[] { null, 1_000 })
            foreach (string sack in new[] { "bag", "sack" })
            {
                var town = TradingVillage(keep);
                Do(town, new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 2), new("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1),
                    new("will", "inherit", "p1", 0) { Allocations = [new("p2", 5_000), new("p5", 5_000)] },
                    new("sacks", "stock", "p3", 0, Site: "s1", Good: "flour", Units: 9), new("offer", "offer", "p3", 0, "sacks", Units: 9, Price: 2),
                    Bakery("soaking", 1) with { ActorId = "p5", Tick = 1, Reference = "flour/h1" });
                Do(town, Demand("bread"));
                Do(town, new Trade("haul", "freightBid", "p0", 1, Site: "s1", Good: "flour", Units: 5, Wage: 1, Due: 9_999) { Destination = "s0", Transit = 1 });
                void Deliver(string id, long tick)
                {
                    var need = NextOrder(town, $"need-{id}", tick);
                    Require(need is { Kind: "restock", Good: "flour", Units: 1 }, $"{sack}: it needs one more: {need}");
                    Do(town, need);
                    Do(town, NextOrder(town, $"order-{id}", tick));
                    Reopen(town);
                    Do(town, new("up-" + id, "pickup", "p0", tick, $"order-{id}", Site: "s1"), new("on-" + id, "move", "p0", tick + 1, $"order-{id}", Site: "s0"), new(id, "deliver", "p0", tick + 2, $"order-{id}", Units: 1));
                }
                Deliver(sack, 1);
                Require(Batch(town, "bread", 3) is { State: "ready" } both && both.Inputs!.Length == 2, "Setup: its own flour and the delivered one are enough.");
                Do(town, new Trade("flour/h1", "produce", "p5", 4, "flour/h1", Good: "cake", Units: 1));
                Require(Batch(town, "bread", 4).State == "idle", $"{sack}: one flour isn't enough, and cake doesn't count.");
                Do(town, new Trade("haul2", "freightBid", "p6", 4, Site: "s1", Good: "flour", Units: 5, Wage: 1, Due: 9_999) { Destination = "s0", Transit = 1 });
                Deliver2(town, "tub", 4);
                var batch = Batch(town, "bread", 8);
                Require(batch.State == "ready" && batch.Inputs!.Select(m => m.LotId).Order(StringComparer.Ordinal).SequenceEqual(new[] { sack, "tub" }.Order(StringComparer.Ordinal)), $"{sack}: it bakes with both deliveries.");
                Do(town, batch.Batch);
                Reopen(town);
                Require(town.Book.View().Lots.Single(l => l.Id == "flour/h1") is { Good: "cake", Units: 1 } && town.Book.View().Lots.All(l => l.Id != sack && l.Id != "tub"), $"{sack}: the cake is still there, the flour isn't.");
                // Each of these saw the cake and passed it over, so each says so. The rest is as before.
                Require(Marked(town).SequenceEqual(["need-tub", "order-tub", "bread"]), $"{sack}: {string.Join(", ", Marked(town))}");
            }

        static void Deliver2(Town town, string id, long tick)
        {
            Do(town, NextOrder(town, $"need-{id}", tick));
            Do(town, NextOrder(town, $"order-{id}", tick));
            Reopen(town);
            string who = town.Book.View().Orders.Single(o => o.Id == $"order-{id}").Carrier;
            Do(town, new("up-" + id, "pickup", who, tick + 1, $"order-{id}", Site: "s1"), new("on-" + id, "move", who, tick + 2, $"order-{id}", Site: "s0"), new(id, "deliver", who, tick + 3, $"order-{id}", Units: 1));
        }
    }

    private static string[] Marked(Town town) => [.. JsonNode.Parse(town.Save())!["events"]!.AsArray().Where(e => e!["rules"] != null).Select(e => (string)e!["input"]!["eventId"]!)];

    private static void AShareEarnsNothingForTheWorkshop()
    {
        foreach (int? keep in Keeping)
            foreach (bool business in new[] { false, true })
            {
                string name = $"business {business}, keep {keep}";
                var town = TradingVillage(keep);
                SellBatchAndShare(town, business);
                Require(town.Book.View().Workshops!.Single() is { Revenue: 20, Produced: 1 } shop && (shop.Business?.Losses ?? 0) == 0, $"{name}: inherited goods aren't its own: {town.Book.View().Workshops!.Single()}");
                if (keep != 0) Require(Marked(town).SequenceEqual(["will"]), $"{name}: {string.Join(", ", Marked(town))}");
                Reopen(town);
                Do(town, Batch(town, "second", 3, "wood").Batch);
                Reopen(town);
                Require(town.Book.View().Workshops!.Single() is { Revenue: 20, Produced: > 1 }, $"{name}: it goes on.");
            }
    }

    private static void AToolWorksOncePerTick()
    {
        (string Name, Trade[] Trades, string Owner, string Lot, string Site)[] ways = [
            ("given", [new("lent", "give", "p5", 1, "saw", "p2", Units: 1)], "p2", "lent", "s0"),
            ("given twice", [new("lent", "give", "p5", 1, "saw", "p2", Units: 1), new("on", "give", "p2", 1, "lent", "p1", Units: 1)], "p1", "on", "s0"),
            ("given back", [new("lent", "give", "p5", 1, "saw", "p2", Units: 1), new("back", "give", "p2", 1, "lent", "p5", Units: 1)], "p5", "back", "s0"),
            ("market", [new("lent", "marketLot", "p5", 1, "saw", "p2", Units: 1)], "p2", "lent", "s0"),
            ("contest", [new("lent", "contestLot", "p5", 1, "saw", "p2", Units: 1)], "p2", "lent", "s0"),
            ("sold", [new("sell", "offer", "p5", 1, "saw", Units: 1, Price: 3), new("buy", "buy", "p2", 1, "sell", "p6", "s0", "saw", 1, 3, 0, 99), new("up", "pickup", "p6", 1, "buy", Site: "s0"), new("here", "deliver", "p6", 1, "buy", Units: 1)], "p2", "here", "s0"),
            ("canceled", [new("sell", "offer", "p5", 1, "saw", Units: 1, Price: 3), new("buy", "buy", "p2", 1, "sell", "p6", "s0", "saw", 1, 3, 0, 99), new("no", "cancel", "p2", 1, "buy")], "p5", "no", "s0"),
            ("crew", [new("crew", "crewCommit", "p5", 1, "saw", "stage", "s0", "saw", 1, Tool: "bridge"), new("back", "crewRefund", "p5", 1, "crew", "stage", "s0", "saw", 1, Tool: "bridge")], "p5", "back", "s0"),
            ("caravan back", [new("load", "caravanLoad", "p5", 1, "saw", "s1", "s0", "saw", 1, Tool: "caravan"), new("back", "caravanReturn", "p5", 1, "load", null, "s0", "saw", 1, Tool: "caravan")], "p5", "back", "s0"),
            ("caravan there", [new("load", "caravanLoad", "p5", 1, "saw", "s1", "s0", "saw", 1, Tool: "caravan"), new("there", "caravanDeliver", "p5", 1, "load", null, "s1", "saw", 1, Tool: "caravan")], "p5", "there", "s1"),
            ("inherited", [new("shut", "shutWorkshop", "p5", 1, "shop"), new("will", "inherit", "p5", 1) { Allocations = [new("p2", 100), new("p1", 9_900)] }], "p2", "saw/h0", "s0"),
            ("one heir", [new("shut", "shutWorkshop", "p5", 1, "shop"), new("will", "inherit", "p5", 1, Other: "p2")], "p2", "saw", "s0"),
            ("bartered", [new("swap", "barter", "p5", 1, "saw", "p2", Tool: "wheat-p2-s1")], "p2", "saw", "s0")];
        foreach (int? keep in Keeping)
            foreach (var way in ways)
                foreach (bool reopened in new[] { false, true })
                {
                    string name = $"{way.Name}, keep {keep}, reopened {reopened}";
                    var town = TradingVillage(keep);
                    Saw(town);
                    foreach (var t in way.Trades)
                    {
                        // A swap needs both at the same place.
                        Do(town, t.Kind == "barter" ? t with { Tool = "wheat-p2-s0" } : t);
                        if (reopened) Reopen(town);
                    }
                    Require(town.Book.View().Lots.Single(l => l.Id == way.Lot) is { Good: "saw", Units: 1 } saw && saw.Owner == way.Owner && saw.Holder == way.Owner && saw.Site == way.Site, $"Setup, {name}: {way.Lot}");
                    // Whoever swapped their wheat uses the other pile they have.
                    var cut = way.Name == "bartered" ? new Trade("", "produce", "p2", 0, "spare", Good: "chaff", Units: 1) : Cut("", way.Owner, 0, null, way.Site) with { Reference = way.Name is "inherited" or "one heir" ? $"wheat-{way.Owner}-s0" : $"wheat-{way.Owner}-{way.Site}" };
                    if (way.Name == "bartered") Do(town, new Trade("spare", "stock", "p2", 1, Site: "s0", Good: "wheat", Units: 9));
                    string before = town.Save();
                    Require(town.Do(cut with { EventId = "again", Tick = 1, Tool = way.Lot }) != "True", $"{name}: the saw has made its batch this tick.");
                    Require(town.Save() == before, $"{name}: a refused trade changes nothing.");
                    Do(town, cut with { EventId = "by-hand", Tick = 1 });
                    Do(town, cut with { EventId = "next", Tick = 2, Tool = way.Lot });
                    Reopen(town);
                }
    }

    /// <summary>Two saws in one pile make one batch per tick. Whoever gets one of them gets the one that hasn't worked.</summary>
    private static void OneOfTwoSaws()
    {
        foreach (int? keep in Keeping)
        {
            var town = TradingVillage(keep);
            Saw(town, 2);
            Do(town, new Trade("fresh", "give", "p5", 1, "saw", "p2", Units: 1));
            Require(!town.Save().Contains(Mark, StringComparison.Ordinal), "Nothing new about that.");
            Do(town, Cut("cut", "p2", 1, "fresh"));
            Require(town.Do(Cut("cut2", "p5", 1, "saw")) != "True", "The one that has worked stays.");
            Do(town, new Trade("used", "give", "p5", 1, "saw", "p1", Units: 1));
            Reopen(town);
            Require(town.Do(Cut("cut3", "p1", 1, "used")) != "True", "Now that one is gone, too.");
            Do(town, Cut("cut4", "p1", 2, "used"));

            // A day later nobody has to know.
            Do(town, new Trade("later", "give", "p2", 3, "fresh", "p5", Units: 1));

            // Neither does anybody if the name stays, too.
            var named = TradingVillage(keep == 0 ? 1_000 : keep);
            Do(named, new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 2), new("will", "inherit", "p1", 0) { Allocations = [new("p2", 5_000), new("p5", 5_000)] },
                new("wheat-p2-s0", "stock", "p2", 0, Site: "s0", Good: "wheat", Units: 9), Cut("cut", "p2", 0, "saw/h0"), new("saw/h0", "give", "p2", 0, "saw/h0", "p1", Units: 1));
            Require(!named.Save().Contains(Mark, StringComparison.Ordinal), "The saw is still called the same, so nothing has to be carried over.");
            if (keep != 0) Require(Marked(town).SequenceEqual(["used"]), $"Only one trade needs the rule: {string.Join(", ", Marked(town))}");

            // Four saws for two heirs: the first has the one that has worked.
            var heirs = TradingVillage(keep);
            Saw(heirs, 4);
            Do(heirs, new("shut", "shutWorkshop", "p5", 1, "shop"), new("will", "inherit", "p5", 1) { Allocations = [new("p2", 5_000), new("p1", 5_000)] });
            Reopen(heirs);
            Require(heirs.Do(Cut("first", "p2", 1, "saw/h0")) != "True", "The first heir has to wait.");
            Do(heirs, Cut("second", "p1", 1, "saw/h1"), Cut("first", "p2", 2, "saw/h0"));

            // Sold in two parts, the last one brings it.
            var parts = TradingVillage(keep);
            Saw(parts, 2);
            Do(parts, new("sell", "offer", "p5", 1, "saw", Units: 2, Price: 3), new("buy", "buy", "p2", 1, "sell", "p6", "s0", "saw", 2, 3, 0, 99), new("up", "pickup", "p6", 1, "buy", Site: "s0"),
                new("part1", "deliver", "p6", 1, "buy", Units: 1), new("part2", "deliver", "p6", 1, "buy", Units: 1));
            Reopen(parts);
            Require(parts.Do(Cut("cut", "p2", 1, "part2")) != "True", "The last part has worked.");
            Do(parts, Cut("cut", "p2", 1, "part1"));
        }
    }

    /// <summary>A saw that was only used can't make a batch in the same tick either, whoever has it by then.</summary>
    private static void NoBatchAfterAnotherUse()
    {
        foreach (int? keep in Keeping)
            foreach (var (used, crew) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                var town = TradingVillage(keep);
                Do(town, new("saw", "stock", "p2", 1, Site: "s0", Good: "saw", Units: 1), new("wheat-p2-s0", "stock", "p2", 1, Site: "s0", Good: "wheat", Units: 9), new("flour", "stock", "p5", 1, Site: "s0", Good: "flour", Units: 9));
                Do(town, Demand("bread"));
                if (used) Do(town, Cut("cut", "p2", 1, "saw"));
                Do(town, new Trade("lent", "give", "p2", 1, "saw", "p5", Units: 1));
                if (crew) Do(town, new("pool", "crewCommit", "p5", 1, "lent", "stage", "s0", "saw", 1, Tool: "bridge"), new("back", "crewRefund", "p5", 1, "pool", "stage", "s0", "saw", 1, Tool: "bridge"));
                Do(town, Bakery() with { ActorId = "p5", Tick = 1, Tool = crew ? "back" : "lent" });
                Reopen(town);
                Require(Batch(town, "bread", 1).State == (used ? "idle" : "ready"), $"keep {keep}, crew {crew}: the saw {(used ? "was used this tick" : "is free")}.");
                Do(town, Batch(town, "bread", 2).Batch);
                Reopen(town);
            }
    }

    /// <summary>The batch is agreed on, but before it's made, its flour or its saw becomes cake.</summary>
    private static void CakeInTheMeantime()
    {
        foreach (string lot in new[] { "flour/h1", "saw/h1" })
        {
            var town = TradingVillage(null);
            Do(town, new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 4), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 2), new("will", "inherit", "p1", 0) { Allocations = [new("p2", 5_000), new("p5", 5_000)] },
                Bakery(waste: 1) with { ActorId = "p5", Tick = 1, Reference = "flour/h1", Tool = "saw/h1" });
            Do(town, Demand("bread"));
            var agreed = Batch(town, "bread", 1).Batch!;
            Do(town, new Trade(lot, "produce", "p5", 1, lot, Good: "cake", Units: town.Book.View().Lots.Single(l => l.Id == lot).Units));
            string before = town.Save();
            Require(town.Do(agreed) != "True" && town.Save() == before, $"{lot} is cake, so there's no batch.");
            // Not even if somebody signs for the cake.
            var shop = ((System.Collections.IDictionary)typeof(Commerce).GetField("shops", Hidden)!.GetValue(town.Book)!)["shop"];
            string signed = (string)typeof(Commerce).GetMethod("Proof", Hidden)!.Invoke(town.Book, [agreed, shop])!;
            Require(signed != agreed.Proof && town.Do(agreed with { Proof = signed }) != "True" && town.Save() == before, $"{lot} is cake, so there's no batch, whatever the proof says.");
        }
    }

    /// <summary>The flour or the saw is used up, and the trades that say what it was are gone. Then cake with the same name is inherited.</summary>
    private static void NamesFromBefore()
    {
        foreach (string lot in new[] { "x/h1", "y/h1" })
            foreach (string saved in new[] { "never", "before it was gone", "after it was gone", "by an older engine" })
            {
                bool tool = lot == "y/h1", older = saved == "by an older engine";
                string name = $"{(tool ? "saw" : "flour")}, saved {saved}";
                var town = TradingVillage(1_000);
                Do(town, new("x/h1", "stock", "p5", 0, Site: "s0", Good: "flour", Units: 4), new("y/h1", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1), new(lot[..1], "stock", "p1", 0, Site: "s0", Good: "cake", Units: 8),
                    Bakery() with { ActorId = "p5", Tick = 1, Reference = "x/h1", Tool = "y/h1" });
                Do(town, Demand("bread"));
                long tick = 1;
                Later(town, ref tick, 0);
                Require(town.Book.DroppedCount > 0 && Batch(town, "bread", tick).State == "ready", $"Setup, {name}: old trades are gone.");
                Require(town.Save().Contains("\"input\":\"flour\",\"equipment\":\"saw\"", StringComparison.Ordinal), $"{name}: heirs can get both names, so the workshop says what it works with.");
                if (saved == "before it was gone") Reopen(town);
                if (older) town.Open(AsBefore(town.Save()));
                Do(town, new Trade("gone", "consume", "p5", tick, lot, Units: tool ? 1 : 4));
                if (saved == "after it was gone") Reopen(town);
                Do(town, new Trade("will", "inherit", "p1", tick) { Allocations = [new("p2", 5_000), new("p5", 5_000)] });
                Require(town.Book.View().Lots.Single(l => l.Id == lot) is { Good: "cake", Owner: "p5" }, $"Setup, {name}: cake has the name now.");
                var next = Batch(town, "bread", tick);
                // An older save can't tell, so there it goes on as it did.
                Require(next.State == (older ? "ready" : "idle"), $"{name}: {next.State}");
                if (next.Batch is { } batch)
                {
                    Do(town, batch);
                    Require(!town.Save().Contains(Mark, StringComparison.Ordinal), $"{name}: no rule was needed for it.");
                }
                Reopen(town);
            }
    }

    /// <summary>A bakery whose old trades are gone. Made by an older engine, nothing in there says what it opened with.</summary>
    private static Town LongAgo(string name)
    {
        var town = TradingVillage(1_000);
        if (name.StartsWith("ordinary", StringComparison.Ordinal))
        {
            Saw(town);
            Do(town, new Trade("gone", "consume", "p5", 1, "flour", Units: 8));
        }
        else
        {
            Do(town, new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 4), new("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1), new("will", "inherit", "p1", 0) { Allocations = [new("p2", 5_000), new("p5", 5_000)] },
                Bakery(waste: 1) with { ActorId = "p5", Tick = 1, Reference = "flour/h1" });
            Do(town, Demand("bread"));
            Do(town, name.StartsWith("bread", StringComparison.Ordinal) ? Batch(town, "flour/h1", 1).Batch : new Trade("gone", "consume", "p5", 1, "flour/h1", Units: 2));
        }
        long tick = 1;
        Later(town, ref tick, 0);
        return town;
    }

    /// <summary>Going on from an older save, a book that keeps running and one that's opened again after every trade do the same. It's what the older engine did, too.</summary>
    private static void OldSavesGoOn()
    {
        foreach (var (name, book, bank) in OldTradeSaves.All.Where(s => s.Name.EndsWith("/0", StringComparison.Ordinal)))
        {
            Town running = new("village"), opened = new("village");
            foreach (var town in new[] { running, opened }) town.Open(book, bank);
            long at = running.Book.View().Tick;
            void Both(params Trade[] trades)
            {
                foreach (var t in trades)
                {
                    Do(running, t);
                    Do(opened, t);
                    Reopen(opened);
                    Require(running.Save() == opened.Save(), $"{name}, {t.EventId}: opened again, it's different.");
                }
            }
            void Inherit(string good, string will) => Both(new("flour", "stock", "p1", at, Site: "s0", Good: good, Units: 4), new(will, "inherit", "p1", at) { Allocations = [new("p2", 5_000), new("p5", 5_000)] });
            void Bakes(string what)
            {
                foreach (var town in new[] { running, opened }) Require(Batch(town, "more", at).State == "ready", $"{name}, {what}: {Batch(town, "more", at).State}");
            }
            if (name.StartsWith("ordinary", StringComparison.Ordinal))
            {
                var now = LongAgo(name);
                Require(now.Save() == book && now.SaveBank() == bank, $"{name}: the same trades have to give the same save as before.");
                continue;
            }
            if (name.StartsWith("bread", StringComparison.Ordinal))
            {
                Both(new Trade("sale", "buy", "p2", at, "flour/h1", "p1", "s0", "bread", 1, 30, 1, 9_999));
                Require(running.Book.View().Lots.All(l => l.Id != "flour/h1"), $"Setup, {name}: all of it is sold.");
                continue;
            }
            // Nothing in there says what flour/h1 was, so whatever has the name will do.
            Require(running.Book.View().Lots.All(l => l.Id != "flour/h1"), $"Setup, {name}: nothing has the name.");
            Inherit("flour", "will2");
            Bakes("with flour");
            Both(new Trade("eaten2", "consume", "p5", at, "flour/h1", Units: 2), new Trade("eaten3", "consume", "p2", at, "flour/h0", Units: running.Book.View().Lots.Single(l => l.Id == "flour/h0").Units));
            long other = at;
            Later(running, ref at, null);
            Later(opened, ref other, null);
            Inherit("cake", "will3");
            Bakes("with cake");
            Both(Batch(running, "more", at).Batch!);
        }
    }

    // An older engine doesn't write what a workshop opened with.
    private static string AsBefore(string save, string world = "village")
    {
        var node = JsonNode.Parse(save)!.AsObject();
        if (node["state"]?["shops"] is not JsonArray shops) return save;
        foreach (var shop in shops) foreach (string part in new[] { "input", "equipment" }) shop!.AsObject().Remove(part);
        var image = JsonSerializer.Deserialize<CommerceImage>(node.ToJsonString(), EngineSession.Json)!;
        node["state"]!["digest"] = Commerce.StateDigest(world, image.Events, image.State!);
        return node.ToJsonString();
    }

    /// <summary>What brings a saw can be called like an heir's share. Whether the one or the other has worked is kept apart.</summary>
    private static void OrdersCalledLikeGoods()
    {
        Trade[] Sale(string saw, bool up) => [new("sell", "offer", "p5", 1, saw, Units: 1, Price: 3), new("axe/h1", "buy", "p2", 1, "sell", "p6", "s0", "saw", 1, 3, 0, 99), .. up ? new Trade[] { new("up", "pickup", "p6", 1, "axe/h1", Site: "s0") } : []];
        Trade Crew(string kind, string id, string from, long tick) => new(id, kind, "p5", tick, from, "stage", "s0", "saw", 1, Tool: "bridge");
        Trade Load(string saw) => new("axe/h1", "caravanLoad", "p5", 1, saw, "s1", "s0", "saw", 1, Tool: "caravan");
        (string Name, Func<string, Trade[]> Goes, Func<long, Trade> Comes, string? Owner, string Site)[] ways = [
            ("sold", saw => Sale(saw, true), tick => new("here", "deliver", "p6", tick, "axe/h1", Units: 1), "p2", "s0"),
            ("canceled", saw => Sale(saw, false), tick => new("here", "cancel", "p2", tick, "axe/h1"), "p5", "s0"),
            ("crew", saw => [Crew("crewCommit", "axe/h1", saw, 1)], tick => Crew("crewRefund", "here", "axe/h1", tick), "p5", "s0"),
            ("crew, used up", saw => [Crew("crewCommit", "axe/h1", saw, 1)], tick => Crew("crewConsume", "here", "axe/h1", tick), null, "s0"),
            ("caravan back", saw => [Load(saw)], tick => new("here", "caravanReturn", "p5", tick, "axe/h1", null, "s0", "saw", 1, Tool: "caravan"), "p5", "s0"),
            ("caravan there", saw => [Load(saw)], tick => new("here", "caravanDeliver", "p5", tick, "axe/h1", null, "s1", "saw", 1, Tool: "caravan"), "p5", "s1"),
            ("caravan, lost", saw => [Load(saw)], tick => new("here", "caravanLoss", "p5", tick, "axe/h1", Good: "saw", Units: 1, Tool: "caravan"), null, "s0")];
        // Once old trades are gone, no order can get the name of goods that are there. Goods can still get the name of an order.
        foreach (var (keep, first) in new (int?, bool)[] { (null, true), (null, false), (1_000, true), (1_000, false), (0, false) })
            foreach (var way in ways)
                foreach (bool worked in new[] { false, true })
                    foreach (bool sameTick in new[] { false, true })
                    {
                        string name = $"{way.Name}, keep {keep}, goods first {first}, worked {worked}, same tick {sameTick}";
                        var town = TradingVillage(keep);
                        Saw(town);
                        Trade[] share = [new("axe", "stock", "p0", 1, Site: "s0", Good: "saw", Units: 2), new("will", "inherit", "p0", 1) { Allocations = [new("p2", 5_000), new("p1", 5_000)] }];
                        Do(town, new Trade("spare", "stock", "p5", 1, Site: "s0", Good: "saw", Units: 1));
                        if (first) Do(town, share);
                        Do(town, way.Goes(worked ? "saw" : "spare"));
                        if (!first) Do(town, share);
                        Reopen(town);
                        bool OnTheWay() => town.Save().Contains("OnTheWay\":", StringComparison.Ordinal);
                        if (keep != null) Require(OnTheWay() == worked, $"{name}: on the way it's known.");
                        Do(town, Cut("fresh", "p1", 1, "axe/h1"));
                        long tick = sameTick ? 1 : 2;
                        Do(town, way.Comes(tick));
                        Reopen(town);
                        Require(!OnTheWay(), $"{name}: it isn't on its way any more.");
                        if (way.Owner is { } owner) Require((town.Do(Cut("again", owner, tick, "here", way.Site)) == "True") == !(worked && sameTick), $"{name}: a saw works once per tick.");
                        Reopen(town);
                    }
    }

    /// <summary>One of two saws has worked. The other one is lent out and comes back in the same tick. A tick later the first one is, too.</summary>
    private static void OnlyTheUsedSawWaits()
    {
        foreach (int? keep in Keeping)
        {
            var town = TradingVillage(keep);
            Saw(town, 2);
            for (long tick = 1; tick <= 2; tick++)
            {
                Do(town, new Trade($"pool{tick}", "crewCommit", "p5", tick, "saw", "stage", "s0", "saw", 1, Tool: "bridge"));
                Reopen(town);
                Do(town, new Trade($"back{tick}", "crewRefund", "p5", tick, $"pool{tick}", "stage", "s0", "saw", 1, Tool: "bridge"));
                Reopen(town);
                if (tick == 1) Require(town.Do(Cut("again", "p5", 1, "saw")) != "True", $"keep {keep}: this one has worked.");
                Do(town, Cut($"cut{tick}", "p5", tick, $"back{tick}"));
            }
            Require(!town.Save().Contains(Mark, StringComparison.Ordinal), $"keep {keep}: no rule was needed for it.");
        }
    }

    /// <summary>What an older engine did stays as it was: a used saw on its way can work again, and there's a standing offer for cake.</summary>
    private static void OldTradesKnowNoRules()
    {
        foreach (int? keep in Keeping)
        {
            Town Before()
            {
                var town = TradingVillage(keep);
                typeof(Commerce).GetField("newRules", Hidden)!.SetValue(town.Book, false);
                return town;
            }
            void After(Town town)
            {
                Require(!town.Save().Contains(Mark, StringComparison.Ordinal), $"keep {keep}: there were no rules.");
                Reopen(town);
            }
            var saw = Before();
            Saw(saw);
            Do(saw, new("pool", "crewCommit", "p5", 1, "saw", "stage", "s0", "saw", 1, Tool: "bridge"), new("back", "crewRefund", "p5", 1, "pool", "stage", "s0", "saw", 1, Tool: "bridge"), Cut("cut", "p5", 1, "back"));
            After(saw);
            var cake = Before();
            Do(cake, new("rye", "stock", "p1", 0, Site: "s0", Good: "rye", Units: 10), new("will", "inherit", "p1", 0) { Allocations = [new("p2", 5_000), new("p5", 5_000)] },
                new("policy", "supplyPolicy", "p5", 0, "rye/h1", Units: 5, Price: 6) { UnitCost = 1 }, new("rye/h1", "produce", "p5", 1, "rye/h1", Good: "cake", Units: 5), new("c1", "shortage", "p3", 1, Site: "s0", Good: "cake"), new("c2", "shortage", "p4", 1, Site: "s0", Good: "cake"));
            After(cake);
            Require(cake.Book.View().Offers.Any(o => o.LotId == "rye/h1"), $"keep {keep}: the cake is still on offer.");
        }
    }

    /// <summary>Only an heir's share can get a name that a workshop goes by. So a save only says what the workshop opened with if it has such a name.</summary>
    private static void NamesOfShares()
    {
        foreach (var (lot, share) in new[] { ("x/h0", true), ("x/h15", true), ("/h0", true), ("inh/0123456789abcdef/3", true), ("x/h", false), ("x/3", false), ("xh3", false), ("h0", false), ("inh/0123456789abcdef/", false), ("inh/x3", false), ("in/0123456789abcdef/3", false) })
            foreach (bool tool in new[] { false, true })
            {
                var town = TradingVillage(1_000);
                Do(town, new(tool ? "flour" : lot, "stock", "p5", 0, Site: "s0", Good: "flour", Units: 4), new(tool ? lot : "saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1), Bakery() with { ActorId = "p5", Tick = 1, Reference = tool ? "flour" : lot, Tool = tool ? lot : "saw" });
                long tick = 1;
                Later(town, ref tick, 0);
                Reopen(town);
                var shop = JsonNode.Parse(town.Save())!["state"]!["shops"]![0]!;
                Require((string?)shop["input"] == (share && !tool ? "flour" : null) && (string?)shop["equipment"] == (share && tool ? "saw" : null), $"{lot}, tool {tool}: {shop}");
            }
    }

    /// <summary>A business gets flour in a sack called x/h1. The sack is used up, and later the owner inherits cake that's called the same.</summary>
    private static void CakeCalledLikeADelivery()
    {
        foreach (int? keep in new int?[] { null, 1_000 })
        {
            var town = TradingVillage(keep);
            Do(town, new("meal", "stock", "p5", 0, Site: "s0", Good: "flour", Units: 1), new("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1),
                new("sacks", "stock", "p3", 0, Site: "s1", Good: "flour", Units: 9), new("offer", "offer", "p3", 0, "sacks", Units: 9, Price: 2), Bakery("soaking", 1) with { ActorId = "p5", Tick = 1, Reference = "meal" });
            Do(town, Demand("bread"));
            Do(town, new Trade("haul", "freightBid", "p0", 1, Site: "s1", Good: "flour", Units: 5, Wage: 1, Due: 9_999) { Destination = "s0", Transit = 1 });
            Do(town, NextOrder(town, "need", 1));
            Do(town, NextOrder(town, "order", 1));
            Do(town, new("up", "pickup", "p0", 1, "order", Site: "s1"), new("on", "move", "p0", 2, "order", Site: "s0"), new("x/h1", "deliver", "p0", 3, "order", Units: 1));
            Require(Batch(town, "bread", 3).State == "ready", "Setup: with the sack it's enough.");
            Do(town, new("eaten", "consume", "p5", 3, "x/h1", Units: 1), new("x", "stock", "p1", 3, Site: "s0", Good: "cake", Units: 8), new("will", "inherit", "p1", 3) { Allocations = [new("p2", 5_000), new("p5", 5_000)] });
            Require(town.Book.View().Lots.Single(l => l.Id == "x/h1") is { Good: "cake", Owner: "p5" }, "Setup: the cake is called like the sack.");
            for (int look = 0; look < 2; look++)
            {
                Require(Batch(town, "bread", 3).State == "idle", $"keep {keep}: a bakery doesn't bake with cake.");
                Reopen(town);
            }
        }
    }

    /// <summary>The saw that has worked is somebody else's by now. A new one gets its old name and can work at once.</summary>
    private static void AFreshSawWithAUsedName()
    {
        (string Name, Trade[] Trades, string Owner)[] ways = [
            ("stock", [new("saw/h1", "stock", "p1", 1, Site: "s0", Good: "saw", Units: 1)], "p1"),
            ("given", [new("saw/h1", "give", "p5", 1, "spare", "p1", Units: 1)], "p1"),
            ("market", [new("saw/h1", "marketLot", "p5", 1, "spare", "p1", Units: 1)], "p1"),
            ("made", [new("saw/h1", "produce", "p5", 1, "spare", Good: "saw", Units: 1)], "p5"),
            // A smithy makes it.
            ("a batch", [new("iron", "stock", "p1", 1, Site: "s0", Good: "iron", Units: 9), new("axe", "stock", "p1", 1, Site: "s0", Good: "saw", Units: 1), Bakery() with { EventId = "smithy", ActorId = "p1", Tick = 1, Reference = "iron", Tool = "axe", Good = "saw" },
                new("apply2", "applyWork", "p0", 1, Site: "s0", Good: "saw", Units: 5, Wage: 1, Due: 9_999), new("s1", "shortage", "p2", 1, Site: "s0", Good: "saw"), new("s2", "shortage", "p3", 1, Site: "s0", Good: "saw")], "p1"),
            ("sold", [new("sell", "offer", "p5", 1, "spare", Units: 2, Price: 3), new("buy", "buy", "p1", 1, "sell", "p6", "s0", "saw", 2, 3, 0, 99), new("up", "pickup", "p6", 1, "buy", Site: "s0"), new("saw/h1", "deliver", "p6", 1, "buy", Units: 2)], "p1"),
            ("sold in parts", [new("sell", "offer", "p5", 1, "spare", Units: 2, Price: 3), new("buy", "buy", "p1", 1, "sell", "p6", "s0", "saw", 2, 3, 0, 99), new("up", "pickup", "p6", 1, "buy", Site: "s0"), new("saw/h1", "deliver", "p6", 1, "buy", Units: 1)], "p1"),
            ("inherited", [new("saw", "stock", "p0", 1, Site: "s0", Good: "saw", Units: 2), new("will2", "inherit", "p0", 1) { Allocations = [new("p2", 5_000), new("p1", 5_000)] }], "p1")];
        foreach (int? keep in Keeping)
            foreach (var way in ways)
            {
                // The workshop still goes by the name, so once old trades are gone only an heir's share can get it.
                if (keep == 0 && way.Name != "inherited") continue;
                string name = $"{way.Name}, keep {keep}";
                var town = TradingVillage(keep);
                // A trade can get the name of an heir's share, and an heir's share that of a trade.
                Do(town, way.Name == "inherited"
                    ? [new("saws", "stock", "p0", 0, Site: "s0", Good: "saw", Units: 1), new("saw/h1", "give", "p0", 0, "saws", "p5", Units: 1)]
                    : [new("saw", "stock", "p0", 0, Site: "s0", Good: "saw", Units: 2), new("will", "inherit", "p0", 0) { Allocations = [new("p2", 5_000), new("p5", 5_000)] }]);
                Do(town, new("flour", "stock", "p5", 0, Site: "s0", Good: "flour", Units: 9), new("spare", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 2), Bakery() with { ActorId = "p5", Tick = 1, Tool = "saw/h1" });
                foreach (string who in new[] { "p1", "p2", "p5" }) Do(town, new Trade($"wheat-{who}-s0", "stock", who, 1, Site: "s0", Good: "wheat", Units: 9));
                Do(town, Demand("bread"));
                Do(town, Batch(town, "bread", 1).Batch, new("away", "give", "p5", 1, "saw/h1", "p2", Units: 1));
                Do(town, way.Trades);
                if (way.Name == "a batch")
                {
                    Do(town, Batch(town, "saw/h1", 1, "saw").Batch);
                    // What a workshop makes is for sale at first.
                    Do(town, town.Book.View().Offers.Where(o => o.LotId == "saw/h1").Select(o => new Trade("keep", "close", "p1", 1, o.Id)).ToArray());
                }
                Reopen(town);
                Require(town.Book.View().Lots.Single(l => l.Id == "saw/h1") is { Good: "saw" } saw && saw.Owner == way.Owner, $"Setup, {name}");
                Require(town.Do(Cut("again", "p2", 1, "away")) != "True", $"{name}: the used one has to wait.");
                Do(town, Cut("fresh", way.Owner, 1, "saw/h1"));
                Reopen(town);
            }
    }

    /// <summary>Somebody agreed to sell flour whenever it's needed. What they make out of all of it isn't for sale because of that, also if it's called the same.</summary>
    private static void NoStandingOfferForCake()
    {
        foreach (int? keep in Keeping)
            foreach (int eaten in new[] { 2, 5 })
            {
                var town = TradingVillage(keep);
                Do(town, new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 10), new("will", "inherit", "p1", 0) { Allocations = [new("p2", 5_000), new("p5", 5_000)] },
                    new("policy", "supplyPolicy", "p5", 0, "flour/h1", Units: 5, Price: 6) { UnitCost = 1 }, new(eaten == 5 ? "flour/h1" : "cake", "produce", "p5", 1, "flour/h1", Good: "cake", Units: eaten));
                foreach (string good in new[] { "cake", "flour" }) Do(town, new($"{good}1", "shortage", "p3", 1, Site: "s0", Good: good), new($"{good}2", "shortage", "p4", 1, Site: "s0", Good: good));
                Reopen(town);
                var view = town.Book.View();
                Require(string.Join(",", view.Offers.Select(o => view.Lots.Single(l => l.Id == o.LotId).Good)) == (eaten == 5 ? "" : "flour"), $"keep {keep}, {eaten} of 5: on offer are {string.Join(",", view.Offers.Select(o => o.ToString()))}.");
                Require(town.Save().Contains(Mark, StringComparison.Ordinal) == (eaten == 5), $"keep {keep}, {eaten} of 5: the rule is only needed for the name.");
                if (eaten == 5) Do(town, new Trade("policy2", "supplyPolicy", "p5", 1, "flour/h1", Units: 5, Price: 6) { UnitCost = 1 });
            }
    }

    private static string Sealed(string save, Action<JsonObject> edit)
    {
        var node = JsonNode.Parse(save)!.AsObject();
        edit(node["state"]!["shops"]![0]!.AsObject());
        var image = JsonSerializer.Deserialize<CommerceImage>(node.ToJsonString(), EngineSession.Json)!;
        node["state"]!["digest"] = Commerce.StateDigest("village", image.Events, image.State!);
        return node.ToJsonString();
    }

    /// <summary>
    /// Random trades in which goods often get a name that others had. They begin with an older engine and go on with this one.
    /// A book that keeps running and one that's opened again after every trade give the same answers and saves, and everything saved opens.
    /// </summary>
    private static void OldBooksGoOn()
    {
        int went = 0, needed = 0;
        var rules = typeof(Commerce).GetField("newRules", Hidden)!;
        var applied = typeof(Commerce).GetField("newRuleApplied", Hidden)!;
        Parallel.For(0, 16, seed =>
        {
            // A book that keeps every trade takes long to save, so there are only a few of those.
            int? keep = (seed % 8) switch { 0 => null, 1 => 100_000, 2 or 3 or 4 => 0, _ => 20 };
            string world = $"mixed{seed}";
            Town running = TradingVillage(keep, world), opened = new(world);
            rules.SetValue(running.Book, false);
            var trader = new Mixed(seed);
            for (int step = 0; step < 150; step++)
                foreach (var trade in trader.Next(running)) running.Do(trade);
            Require(keep is not (0 or 20) || running.Book.DroppedCount > 0, $"Setup, {seed}: old trades are gone.");
            string book = AsBefore(running.Save(), world), bank = running.SaveBank();
            Require(!book.Contains(Mark, StringComparison.Ordinal), $"Setup: {seed} knows no rules.");
            foreach (var town in new[] { running, opened }) town.Open(book, bank);
            Require(running.Save() == book, $"{seed}: saved again, it's different.");
            string before = book;
            for (int step = 0; step < (keep is 0 or 20 ? 50 : 20); step++)
                foreach (var trade in trader.Next(running))
                {
                    string got = running.Do(trade), other = opened.Do(trade), save = running.Save();
                    Require(got == other, $"{seed}, keep {keep}, step {step}: {trade}\nis '{got}' in one and '{other}' in the other.");
                    if (got != "True")
                    {
                        Require(save == before, $"{seed}, step {step}: refused, but it changed something: {trade}");
                        continue;
                    }
                    Require(save == opened.Save(), $"{seed}, keep {keep}, step {step}: opened again, it's different after {trade}");
                    try { opened.Open(save, opened.SaveBank()); }
                    catch (InvalidDataException e) { throw new Exception($"{seed}, keep {keep}, step {step}: doesn't open after {trade}: {e.Message} {e.InnerException?.Message}"); }
                    Require(opened.Save() == save, $"{seed}, step {step}: saved again, it's different.");
                    before = save;
                    Interlocked.Increment(ref went);
                    if ((bool)applied.GetValue(running.Book)!) Interlocked.Increment(ref needed);
                }
        });
        Require(went > 4_000 && needed > 40, $"Setup: {went} trades, and {needed} needed a rule.");
    }

    /// <summary>The usual random trades, and between them estates, saws that go on right after work, and goods made out of all of some others.</summary>
    private sealed class Mixed(int seed)
    {
        private static readonly string[] Makes = ["wheat", "flour", "bread", "saw", "cake"];
        private readonly Trader trader = new(seed);
        private readonly Random r = new(seed + 77);
        private int ids;

        internal IEnumerable<Trade> Next(Town town)
        {
            long now = 0;
            foreach (var trade in trader.Next(town))
            {
                now = trade.Tick;
                // An order or whatever is made gets a name that an heir could have.
                string name = $"x{r.Next(6)}/h{r.Next(2)}";
                bool named = r.Next(4) == 0 && trade.Proof == null && trade.Settlement == null && !town.Book.TryGetTrade(name, out _);
                yield return named ? trade with { EventId = name } : trade;
            }
            var view = town.Book.View();
            now = Math.Max(now, view.Tick);
            var free = view.Lots.Where(l => l.Condition > 0 && l.Owner == l.Holder && view.Offers.All(o => o.LotId != l.Id)).ToArray();
            var shares = free.Where(l => l.Id.Contains('/')).ToArray();
            string id = $"m{ids++}", who = People[r.Next(7)], other = People[r.Next(7)];
            Lot? share = shares.Length == 0 ? null : shares[r.Next(shares.Length)];
            bool fresh = share != null && !town.Book.TryGetTrade(share.Id, out _);
            switch (r.Next(10))
            {
                case 0 when fresh:
                    yield return new(share!.Id, "produce", share.Owner, now, share.Id, Good: Makes[r.Next(Makes.Length)], Units: share.Units);
                    break;
                case 1 or 2:
                    string estate = $"x{r.Next(6)}";
                    if (town.Book.TryGetTrade(estate, out _)) estate = id + "x";
                    yield return new(estate, "stock", "gran", now, Site: Places[0], Good: Makes[r.Next(Makes.Length)], Units: r.Next(1, 6));
                    if (who != other) yield return new(id, "inherit", "gran", now) { Allocations = [new(who, 5_000), new(other, 5_000)] };
                    break;
                case 3 or 4 when free.LastOrDefault(l => l.Good == "saw" && (l.Condition < 100 || r.Next(4) == 0)) is { } saw:
                    yield return new(r.Next(2) == 0 ? id : $"x{r.Next(6)}/h{r.Next(2)}", r.Next(2) == 0 ? "give" : "marketLot", saw.Owner, now, saw.Id, who, Units: r.Next(3) == 0 ? 1 : saw.Units);
                    break;
                case 5 when share != null:
                    yield return new(id, "consume", share.Owner, now, share.Id, Units: share.Units);
                    break;
                // Somebody makes something with a tool and gives the tool away in the same tick.
                case 8 or 9 when free.Where(l => l.Good == "saw").Select(l => (Saw: l, From: free.FirstOrDefault(x => x.Good != "saw" && x.Owner == l.Owner && x.Site == l.Site))).FirstOrDefault(p => p.From != null) is { From: { } stuff } pair:
                    yield return new(id, "produce", stuff.Owner, now, stuff.Id, Good: stuff.Good == "bread" ? "cake" : "bread", Units: 1, Tool: pair.Saw.Id);
                    yield return new(r.Next(2) == 0 ? id + "t" : $"x{r.Next(6)}/h{r.Next(2)}", "give", stuff.Owner, now, pair.Saw.Id, who, Units: pair.Saw.Units);
                    break;
                case 6 or 7 when share is { Good: not "saw" } && free.FirstOrDefault(l => l.Good == "saw" && l.Owner == share.Owner && l.Site == share.Site) is { } tool:
                    yield return new(id, "workshop", share.Owner, now, share.Id, Site: share.Site, Good: share.Good == "bread" ? "flour" : "bread", Units: 40, Price: 25, Wage: 3, Due: now + 200, Tool: tool.Id) { UnitCost = 1, Business = r.Next(3) == 0 ? new(4, 9, 2, 400, 3, 9) : null };
                    break;
            }
            // The workshops work, and then their tool often moves on in the same tick.
            foreach (var shop in view.Workshops ?? [])
            {
                var p = shop.Permit;
                if (shop.Closed || r.Next(2) == 0) continue;
                id = $"m{ids++}";
                yield return new(id + "a", "applyWork", People[r.Next(7)], now, Site: p.Site, Good: p.Good, Units: 5, Wage: 1, Due: now + 50);
                int first = r.Next(7);
                for (int i = 0; i < 3; i++) yield return new($"{id}n{i}", "shortage", People[(first + i) % 7], now, Site: p.Site, Good: p.Good);
                if (town.Book.Plan(new(id, now, p.Site!, p.Good!), town.Bank, null, _ => true, w => town.Book.LastWork(w) < now, (x, _) => (x.Waste, null)).Batch is not { } batch) continue;
                yield return batch;
                if (r.Next(2) == 0 && town.Book.View().Lots.FirstOrDefault(l => l.Id == p.Tool) is { } used)
                    yield return new(r.Next(2) == 0 ? id + "t" : $"x{r.Next(6)}/h{r.Next(2)}", "give", used.Owner, now, used.Id, People[r.Next(7)], Units: used.Units);
            }
        }
    }

    private static void GoodsThatDontFit()
    {
        var town = TradingVillage(1_000);
        Rename(town, false, "flour/h1");
        long tick = 2;
        Later(town, ref tick, 0);
        string save = town.Save(), bank = town.SaveBank();
        string? Refusal(string part, string good)
        {
            try { new Town("village").Open(Sealed(save, shop => shop[part] = good), bank); return null; }
            catch (InvalidDataException e) { return e.Message; }
        }
        Require(Refusal("input", "rye") == null && Refusal("equipment", "axe") == null, "Setup: any other good would do.");
        foreach (string part in new[] { "input", "equipment" })
            foreach (string bad in new[] { "", " ", new string('x', 257) }) Require(Refusal(part, bad) != null, $"{part} '{bad}' is no good.");
        Require(Refusal("input", "bread") != null, "Nobody bakes bread out of bread.");

        // No other goods can get a name that a trade gave, so there's nothing to save.
        var ordinary = TradingVillage(1_000);
        Saw(ordinary);
        tick = 1;
        Later(ordinary, ref tick, 0);
        (save, bank) = (ordinary.Save(), ordinary.SaveBank());
        Require(Refusal("input", "flour") != null && Refusal("equipment", "saw") != null, "It only belongs to the name of an heir's share.");
    }

    /// <summary>A save in which anything at all is missing opens or is refused, but never with another error. Here a bakery and a carpenter hold goods with the name of an heir's share.</summary>
    private static void SomethingMissing()
    {
        foreach (bool tool in new[] { false, true })
        {
            var town = TradingVillage(1_000);
            Rename(town, tool, tool ? "saw/h1" : "flour/h1");
            long tick = 2;
            Later(town, ref tick, 0);
            string save = town.Save(), bank = town.SaveBank();
            var fields = new List<string[]>();
            void Find(JsonNode? node, string[] at)
            {
                if (at.Length > 0) fields.Add(at);
                if (node is JsonObject o) foreach (var (name, value) in o) Find(value, [.. at, name]);
                if (node is JsonArray a) for (int i = 0; i < a.Count; i++) Find(a[i], [.. at, i.ToString()]);
            }
            Find(JsonNode.Parse(save)!["state"], []);
            Require(fields.Any(f => f[^1] == (tool ? "equipment" : "input")) && fields.Any(f => f[^1] == "reference"), $"Setup: a workshop with a share. {save}");
            int refused = 0;
            foreach (string[] field in fields)
                foreach (bool left in new[] { false, true })
                {
                    var node = JsonNode.Parse(save)!.AsObject();
                    JsonNode at = node["state"]!;
                    foreach (string step in field[..^1]) at = at is JsonArray rows ? rows[int.Parse(step)]! : at[step]!;
                    if (at is JsonArray list) { if (left) list.RemoveAt(int.Parse(field[^1])); else list[int.Parse(field[^1])] = null; }
                    else if (left) at.AsObject().Remove(field[^1]);
                    else at[field[^1]] = null;
                    // The text itself can't be read without some of them, or with an empty row.
                    CommerceImage image;
                    try { image = JsonSerializer.Deserialize<CommerceImage>(node.ToJsonString(), EngineSession.Json)!; }
                    catch (JsonException) { continue; }
                    node["state"]!["digest"] = Commerce.StateDigest("village", image.Events, image.State!);
                    try { new Town("village").Open(node.ToJsonString(), bank); }
                    catch (InvalidDataException) { refused++; }
                    catch (Exception e) { throw new Exception($"Without {string.Join('.', field)} ({(left ? "left out" : "null")}): {e.GetType().Name}: {e.Message}"); }
                }
            Require(refused >= 25, $"Setup: only {refused} of {2 * fields.Count} are refused.");
        }
    }

    /// <summary>A tool is only used up for one tick. Once old trades are dropped after that, the save doesn't mention it any more, even if it's still on its way.</summary>
    private static void OnTheWayForLong()
    {
        var town = TradingVillage(1_000);
        Saw(town);
        Do(town, new("sell", "offer", "p5", 1, "saw", Units: 1, Price: 3), new("buy", "buy", "p1", 1, "sell", "p6", "s0", "saw", 1, 3, 0, 99), new("up", "pickup", "p6", 1, "buy", Site: "s0"));
        Require(town.Save().Contains("\"batchOnTheWay\":{\"buy\":1}", StringComparison.Ordinal), $"Setup: the saw has worked and is on its way. {town.Save()}");
        long tick = 1;
        Later(town, ref tick, 0);
        Require(town.Book.View().Orders.Single().Id == "buy" && !town.Save().Contains("OnTheWay", StringComparison.Ordinal), $"The saw is still on its way, but not used up any more. {town.Save()}");
        Reopen(town);
    }

    /// <summary>What's known about a tool on its way belongs to something that's on its way, and to a tick that has been.</summary>
    private static void WaysThatDontFit()
    {
        var town = TradingVillage(1_000);
        Saw(town);
        Do(town, new("sell", "offer", "p5", 1, "saw", Units: 1, Price: 3), new("sale", "buy", "p2", 1, "sell", "p6", "s0", "saw", 1, 3, 0, 99));
        Require((long?)JsonNode.Parse(town.Save())!["state"]!["usedOnTheWay"]?["sale"] == 1, $"Setup: a used saw is on its way: {town.Save()}");
        // As long as all old trades are there, they say which one it is.
        long tick = 1;
        Later(town, ref tick, 0);
        string save = town.Save(), bank = town.SaveBank();
        bool Opens(string part, string order, long tick)
        {
            var node = JsonNode.Parse(save)!.AsObject();
            node["state"]![part] = new JsonObject { [order] = tick };
            var image = JsonSerializer.Deserialize<CommerceImage>(node.ToJsonString(), EngineSession.Json)!;
            node["state"]!["digest"] = Commerce.StateDigest("village", image.Events, image.State!);
            try { new Town("village").Open(node.ToJsonString(), bank); return true; }
            catch (InvalidDataException) { return false; }
        }
        foreach (string part in new[] { "usedOnTheWay", "batchOnTheWay" })
        {
            Require(Opens(part, "sale", 1) && Opens(part, "sale", 0), $"Setup, {part}: this could be.");
            Require(!Opens(part, "sell", 1) && !Opens(part, "saw", 1) && !Opens(part, "", 1), $"{part}: nothing of that name is on its way.");
            Require(!Opens(part, "sale", tick + 1) && !Opens(part, "sale", -1), $"{part}: there's no such tick yet.");
        }
    }

    private static void MarksThatDontFit()
    {
        foreach (int? keep in Keeping)
        {
            var town = TradingVillage(keep);
            Saw(town);
            Do(town, new Trade("lent", "give", "p5", 1, "saw", "p2", Units: 1));
            string save = town.Save(), bank = town.SaveBank();
            int events = JsonNode.Parse(save)!["events"]!.AsArray().Count, tried = 0;
            for (int i = 0; i < events; i++)
                foreach (int? rules in new int?[] { null, 0, 1, 2, -1 })
                {
                    var node = JsonNode.Parse(save)!.AsObject();
                    var e = node["events"]![i]!.AsObject();
                    if ((int?)e["rules"] == rules) continue;
                    e.Remove("rules");
                    if (rules is { } value) e["rules"] = value;
                    tried++;
                    bool opens = true;
                    try { new Town("village").Open(keep == null ? node.ToJsonString() : Sealed(node.ToJsonString(), _ => { }), bank); }
                    catch (InvalidDataException) { opens = false; }
                    // Without the mark it's what an older engine would have saved, if nothing else says what the saw did.
                    // Once old trades are gone, the ones that are left aren't made again, so there it doesn't matter.
                    Require(opens == (keep == null && rules == null || keep == 0 && rules is null or 1), $"keep {keep}: {(string)e["input"]!["eventId"]!} with rules {rules} {(opens ? "opens" : "doesn't open")}.");
                }
            Require(tried > 40, "Setup: every trade was tried.");
        }
    }
}
