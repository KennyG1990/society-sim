#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Goods are named after the trade that made them, but an heir's share has a name that never was a trade's (#502).</summary>
internal static partial class SavedTradeStateContract
{
    private const string Share = "wood/h1";

    /// <summary>Wood, split between two heirs. From then on goods have the name <see cref="Share"/>.</summary>
    private static Stall Inherited(int keep = 1_000, int wood = 50)
    {
        var s = new Stall(keep);
        s.Do(new Trade("wood", "stock", "p1", 0, Site: "s0", Good: "wood", Units: wood), new Trade("will", "inherit", "p1", 0) { Allocations = [new("p2", 6_000), new("p3", 4_000)] });
        Require(s.Town.Book.View().Lots.Any(l => l.Id == Share), $"Setup: there must be goods called {Share}.");
        return s;
    }

    /// <summary>Whoever makes goods with a name that's taken is refused before anything has changed.</summary>
    private static void GoodsWithATakenName()
    {
        Trade ale = new("ale", "stock", "p5", 0, Site: "s0", Good: "ale", Units: 9), flour = ale with { EventId = "flour", Good = "flour" }, saw = ale with { EventId = "saw", Good = "saw", Units = 1 };
        Trade sale = new("sale", "offer", "p5", 0, "ale", Units: 9, Price: 3), order = new("order", "buy", "p4", 0, "sale", "p6", "s0", "ale", 4, 3, 1, 9_999), up = new("up", "pickup", "p6", 0, "order", Site: "s0");
        Trade crew = new("crew", "crewCommit", "p5", 0, "ale", "stage", "s0", "ale", 2, Tool: "bridge"), load = new("load", "caravanLoad", "p5", 0, "ale", "s1", "s0", "ale", 3, Tool: "caravan");
        var made = new List<string>();
        foreach (var (before, trade) in new (Trade[], Trade)[]
        {
            ([], ale),
            ([ale], new("", "give", "p5", 0, "ale", "p6", Units: 4)),
            ([ale], new("", "marketLot", "p5", 0, "ale", "p6", Units: 4)),
            ([ale], new("", "contestLot", "p5", 0, "ale", "p6", Units: 4)),
            ([flour, saw], new("", "produce", "p5", 0, "flour", "p6", Good: "bread", Units: 2, Wage: 1, Tool: "saw")),
            ([flour, saw, Bakery() with { ActorId = "p5" }, new("apply", "applyWork", "p4", 0, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999), new("n1", "shortage", "p3", 0, Site: "s0", Good: "bread"), new("n2", "shortage", "p6", 0, Site: "s0", Good: "bread")],
                new("", "makeBatch", "p5", 0)),
            ([ale, sale, order, up], new("", "deliver", "p6", 0, "order", Units: 3)),
            ([ale, sale, order, up], new("", "deliver", "p6", 0, "order", Units: 4)),
            ([ale, sale, order], new("", "cancel", "p4", 0, "order")),
            ([ale, sale, new("haul", "freightBid", "p6", 0, Site: "s0", Good: "ale", Units: 9, Wage: 1, Due: 9_999) { Destination = "s1", Transit = 1 }, new("plan", "procure", "p4", 0, Site: "s1", Good: "ale", Units: 2, Price: 5, Wage: 2, Due: 9_999), new("order", "source", "p4", 0, "plan")],
                new("", "supplierFailed", "p4", 0, "order")),
            ([ale, crew], new("", "crewRefund", "p5", 0, "crew", "stage", "s0", "ale", 2, Tool: "bridge")),
            ([ale, load], new("", "caravanDeliver", "p5", 0, "load", null, "s1", "ale", 3, Tool: "caravan")),
            ([ale, load], new("", "caravanReturn", "p5", 0, "load", null, "s0", "ale", 3, Tool: "caravan"))
        })
        {
            // The share is as large as what the trade uses, but it uses other goods.
            var s = Inherited(wood: trade.Kind switch { "makeBatch" => 3, "produce" => 5, _ => 10 });
            Require(s.Town.Book.View().Lots.Single(l => l.Id == Share).Units == (trade.Kind == "makeBatch" ? 1 : trade.Kind == "produce" ? 2 : 4), "Setup: the size of the share.");
            s.Do(before);
            made.Add(trade.Kind);
            Trade Called(string name) => trade.Kind == "makeBatch"
                ? s.Town.Book.Plan(new(name, s.At, "s0", "bread"), s.Town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!
                : trade with { EventId = name, Tick = s.At };
            var taken = Called("made") with { EventId = Share };
            foreach (bool opened in new[] { false, true })
            {
                if (opened) s.Town.Open(s.Town.Save());
                string book = s.Town.Save(), bank = s.Town.SaveBank();
                s.Refused(taken, StillUsed);
                Require(s.Town.Save() == book && s.Town.SaveBank() == bank, $"{trade.Kind} was refused, but something has changed.");
            }
            int goods = s.Town.Book.View().Lots.Length;
            s.Do(Called("made"));
            Require(s.Town.Book.View().Lots.Any(l => l.Id == "made"), $"Setup: {trade.Kind} makes goods, so with a free name it has to work. {goods} before.");
            s.Town.Open(s.Town.Save());
        }
        Require(made.Distinct().Count() == 12, $"Setup: {made.Distinct().Count()} kinds of trade make goods here.");

        // Whatever makes no goods can have such a name as before, or books that open today wouldn't any more.
        var free = Inherited();
        free.Do(new Trade(Share, "wage", "p5", 0, Other: "p6", Price: 1));
        free.Town.Open(free.Town.Save());
    }

    /// <summary>Whoever hands on or works up all of some goods can call what comes out of it the same. If something is left over, they can't.</summary>
    private static void AWholeShareKeepsItsName()
    {
        foreach (int? keep in new int?[] { null, 1_000 })
            foreach (string kind in new[] { "give", "marketLot", "contestLot", "produce", "additive", "makeBatch" })
                foreach (int left in new[] { 0, 1 })
                {
                    var town = new Town("whole");
                    Settle(town.Bank);
                    if (keep is { } n) town.Book.KeepState(n);
                    void Do(params Trade[] trades) { foreach (var t in trades) Require(town.Do(t) is "True", $"Setup: {kind}, {t.EventId}: {town.Do(t)}"); }
                    // The first batch is one loaf, and as much flour again is wasted. Of anything that's added, a process takes one.
                    int used = kind == "additive" ? 1 : 2;
                    Do(new Trade("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 4 * (used + left)), new Trade("will", "inherit", "p1", 0) { Allocations = [new("p2", 7_500), new("p5", 2_500)] },
                        new Trade("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1), new Trade("clay", "stock", "p5", 0, Site: "s0", Good: "clay", Units: 6));
                    Lot Now(string id) => town.Book.View().Lots.Single(l => l.Id == id);
                    const string Flour = "flour/h1";
                    Require(Now(Flour) is { Owner: "p5" } share && share.Units == used + left, $"Setup: {Now(Flour)}.");
                    if (kind == "makeBatch")
                        Do(Bakery(waste: 1) with { ActorId = "p5", Tick = 1, Reference = Flour },
                            new("apply", "applyWork", "p4", 1, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 999), new("n1", "shortage", "p3", 1, Site: "s0", Good: "bread"), new("n2", "shortage", "p6", 1, Site: "s0", Good: "bread"));
                    Trade Called(string name)
                    {
                        if (kind == "makeBatch") return town.Book.Plan(new(name, 1, "s0", "bread"), town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!;
                        if (kind == "produce") return new(name, "produce", "p5", 1, Flour, Good: "bread", Units: used);
                        if (kind != "additive") return new(name, kind, "p5", 1, Flour, "p6", Units: used);
                        var pots = new Trade(name, "produce", "p5", 1, "clay", Site: "s0", Good: "pot", Units: 6, Tool: "saw", Waste: 1) { Conversion = new("fire", Now("clay"), Now("saw"), Now(Flour)) };
                        return pots with { Proof = town.Book.ConversionProof(pots) };
                    }
                    var trade = Called(Flour);
                    string book = town.Save(), bank = town.SaveBank(), at = $"{kind}, keep {keep}, {left} left";
                    string answer = town.Do(trade);
                    if (left > 0)
                    {
                        Require(answer.EndsWith(StillUsed, StringComparison.Ordinal) && town.Save() == book && town.SaveBank() == bank, $"{at}: it must be refused and change nothing, but: {answer}.");
                        Do(trade = Called("made"));
                    }
                    else Require(answer == "True", $"{at}: {answer}");
                    var made = Now(trade.EventId);
                    Require(made.Units == (kind switch { "additive" => 6, "makeBatch" => 1, _ => used }) && made.Good == (kind switch { "produce" or "makeBatch" => "bread", "additive" => "pot", _ => "flour" }), $"{at}: {made}.");
                    Require(left == 0 || Now(Flour).Units == left, $"{at}: {left} must be left over.");
                    // Such books were saved before this was checked, so they have to open.
                    book = town.Save();
                    town.Open(book);
                    Require(town.Save() == book, $"{at}: it must be the same once it's opened.");
                }
    }

    /// <summary>A business keeps a whole share's name too, even when combined with a delivered lot sorting before or after it (#509).</summary>
    private static void BusinessAndManyLotsKeepTheirName()
    {
        const string Flour = "flour/h1";
        Require(string.CompareOrdinal("bag", Flour) < 0 && string.CompareOrdinal("sack", Flour) > 0, "Setup: sort order.");
        foreach (int? keep in new int?[] { null, 1_000 })
            foreach (string delivered in new[] { "bag", "sack" })
            {
                var town = new Town($"biz-{keep}-{delivered}");
                Settle(town.Bank);
                if (keep is { } n) town.Book.KeepState(n);
                void Do(params Trade[] trades)
                {
                    foreach (var t in trades)
                    {
                        string res = town.Do(t);
                        Require(res == "True", $"{delivered}: {t.EventId}: {res}");
                    }
                }
                Do(new Trade("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 4),
                    new Trade("will", "inherit", "p1", 0) { Allocations = [new("p2", 7_500), new("p5", 2_500)] },
                    new Trade("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1),
                    new Trade("sacks", "stock", "p3", 0, Site: "s1", Good: "flour", Units: 1),
                    new Trade("o2", "offer", "p3", 0, "sacks", Units: 1, Price: 2),
                    Bakery("soaking", waste: 1) with { ActorId = "p5", Tick = 1, Reference = Flour },
                    new("apply", "applyWork", "p4", 1, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 999),
                    new("n1", "shortage", "p0", 1, Site: "s0", Good: "bread"),
                    new("n2", "shortage", "p6", 1, Site: "s0", Good: "bread"),
                    new("n3", "shortage", "p2", 1, Site: "s0", Good: "bread"));
                Trade Next(string id, long tick) => town.Book.Review(new(id, "shop", tick), town.Bank, forecast: (p, _) => (p.Waste, null)).Next!;
                var order = Next("restock-plan", 1);
                Require(order.Kind == "restock" && order.Units == 1 && order.Good == "flour", $"Setup: restock {order}");
                Do(order,
                    new("haul", "freightBid", "p6", 1, Site: "s1", Good: "flour", Units: 1, Wage: 1, Due: 999) { Destination = "s0", Transit = 1 });
                Do(Next("restock-order", 1),
                    new("up", "pickup", "p6", 1, "restock-order", Site: "s1"),
                    new("on", "move", "p6", 2, "restock-order", Site: "s0"),
                    new(delivered, "deliver", "p6", 3, "restock-order", Units: 1));
                var batch = town.Book.Plan(new(Flour, 3, "s0", "bread"), town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!;
                Do(batch);
                var made = town.Book.View().Lots.Single(l => l.Id == Flour);
                Require(made is { Good: "bread", Units: 1 } && town.Book.View().Lots.All(l => l.Id != delivered), $"{delivered}: {made}");
                string book = town.Save();
                town.Open(book);
                Require(town.Save() == book, $"{delivered}: reopened must match.");
            }
        // With leftovers on a single-lot business, reusing the share's name is refused.
        var left = new Town("biz-left");
        Settle(left.Bank);
        foreach (var t in new[]
        {
            new Trade("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 12),
            new Trade("will", "inherit", "p1", 0) { Allocations = [new("p2", 7_500), new("p5", 2_500)] },
            new Trade("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1),
            Bakery("soaking", waste: 1) with { ActorId = "p5", Tick = 1, Reference = Flour },
            new Trade("apply", "applyWork", "p4", 1, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 999),
            new Trade("n1", "shortage", "p0", 1, Site: "s0", Good: "bread"),
            new Trade("n2", "shortage", "p6", 1, Site: "s0", Good: "bread")
        })
            Require(left.Do(t) == "True", $"Setup left: {t.EventId}: {left.Do(t)}");
        var batchLeft = left.Book.Plan(new(Flour, 1, "s0", "bread"), left.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!;
        string beforeBook = left.Save(), beforeBank = left.SaveBank();
        Require(left.Do(batchLeft).EndsWith(StillUsed, StringComparison.Ordinal) && left.Save() == beforeBook && left.SaveBank() == beforeBank, "Leftover share name must be refused on a business.");
    }

    /// <summary>Once a workshop batch sells out, an heir's share with the same ID must not inherit its revenue (#509).</summary>
    private static void SoldOutBatchDoesNotMatchHeirShare()
    {
        foreach (int? keep in new int?[] { null, 0, 1_000 })
        {
            var town = new Town($"sold-share-{keep}");
            Settle(town.Bank);
            if (keep is { } n) town.Book.KeepState(n);
            void Do(params Trade[] trades)
            {
                foreach (var t in trades)
                {
                    string res = town.Do(t);
                    Require(res == "True", $"{keep}: {t.EventId}: {res}");
                }
            }
            Do(new Trade("grain", "stock", "p5", 0, Site: "s0", Good: "grain", Units: 2),
                new Trade("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1),
                Bakery() with { ActorId = "p5", Reference = "grain", Good = "wood", Price = 20 },
                new("apply", "applyWork", "p4", 0, Site: "s0", Good: "wood", Units: 5, Wage: 1, Due: 999),
                new("n1", "shortage", "p2", 0, Site: "s0", Good: "wood"),
                new("n2", "shortage", "p3", 0, Site: "s0", Good: "wood"));
            var batch = town.Book.Plan(new("wood/h0", 0, "s0", "wood"), town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!;
            Do(batch,
                new("buy1", "buy", "p2", 0, "wood/h0", "p6", "s0", "wood", 1, 20, 1, 999),
                new("up1", "pickup", "p6", 0, "buy1", Site: "s0"),
                new("dlv1", "deliver", "p6", 0, "buy1", Units: 1),
                new Trade("wood", "stock", "p0", 1, Site: "s0", Good: "wood", Units: 10),
                new Trade("will", "inherit", "p0", 1) { Allocations = [new("p5", 7_000), new("p1", 3_000)] });
            Require(town.Book.View().Lots.Single(l => l.Id == "wood/h0") is { Owner: "p5", Units: 7 }, "Setup: heir share must get name wood/h0.");
            Do(new("off2", "offer", "p5", 1, "wood/h0", Units: 7, Price: 5),
                new("buy2", "buy", "p3", 1, "off2", "p6", "s0", "wood", 7, 5, 1, 999),
                new("up2", "pickup", "p6", 1, "buy2", Site: "s0"),
                new("dlv2", "deliver", "p6", 1, "buy2", Units: 7));
            Require(town.Book.View().Workshops!.Single().Revenue == 20, $"Sold heir share must not inflate workshop revenue: {town.Book.View().Workshops!.Single()}");
            string book = town.Save();
            town.Open(book);
            Require(town.Save() == book, "Reopened sold-share book must match.");
        }
    }

    /// <summary>A workshop must check the actual good of its material even if another good takes the lot's ID (#509).</summary>
    private static void WorkshopChecksMaterialGood()
    {
        const string Flour = "flour/h1";
        foreach (int? keep in new int?[] { null, 1_000 })
            foreach (bool business in new[] { false, true })
            {
                string world = $"renamed-good-{keep}-{business}";
                var town = new Town(world);
                Settle(town.Bank);
                if (keep is { } n) town.Book.KeepState(n);
                void Do(params Trade[] trades)
                {
                    foreach (var t in trades)
                    {
                        string res = town.Do(t);
                        Require(res == "True", $"{business}: {t.EventId}: {res}");
                    }
                }
                Do(new Trade("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 8),
                    new Trade("will", "inherit", "p1", 0) { Allocations = [new("p2", 7_500), new("p5", 2_500)] },
                    new Trade("saw", "stock", "p5", 0, Site: "s0", Good: "saw", Units: 1),
                    (business ? Bakery("soaking", waste: 1) : Bakery(waste: 1)) with { ActorId = "p5", Tick = 1, Reference = Flour },
                    new("apply", "applyWork", "p4", 1, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 999),
                    new("n1", "shortage", "p3", 1, Site: "s0", Good: "bread"),
                    new("n2", "shortage", "p6", 1, Site: "s0", Good: "bread"),
                    new(Flour, "produce", "p5", 2, Flour, Good: "cake", Units: 2));
                Require(town.Book.View().Lots.Single(l => l.Id == Flour).Good == "cake", "Setup: flour/h1 now holds cake.");
                Require(town.Book.Plan(new("bread", 2, "s0", "bread"), town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).State == "idle",
                    $"{business}: workshop must not bake bread out of cake.");
                string book = town.Save();
                town.Open(book);
                Require(town.Save() == book, $"{business}: reopened book must match.");
                if (keep != null)
                {
                    // Legacy pre-#509 br2 saves without shop.input only skip full-replay check once old trades have dropped.
                    town.Book.KeepState(0);
                    Do(new Trade("drop", "tax", "p5", 3, Other: "p6", Price: 1));
                    Require(town.Book.DroppedCount > 0, "Setup: old trades must drop for legacy br2 open.");
                    var legacy = JsonNode.Parse(town.Save())!.AsObject();
                    var shopNode = legacy["state"]!["shops"]![0]!.AsObject();
                    if (business)
                    {
                        Require(shopNode["input"] == null, "Business shops omit redundant shop.input.");
                        town.Open(legacy.ToJsonString());
                        Require(town.Book.Plan(new("bread", 3, "s0", "bread"), town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).State == "idle",
                            "Legacy business save must still check Company.Input against cake.");
                    }
                    else
                    {
                        Require(shopNode.Remove("input"), "Plain shop saves shop.input when set.");
                        var image = JsonSerializer.Deserialize<CommerceImage>(legacy.ToJsonString(), EngineSession.Json)!;
                        legacy["state"]!["digest"] = Commerce.StateDigest(world, image.Events, image.State!);
                        town.Open(legacy.ToJsonString());
                    }
                }
            }
    }

    /// <summary>Goods called the same again and again, each time left to heirs who keep them.</summary>
    private static void TheSameEstateAgain()
    {
        var s = Inherited(0);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 1; i <= 4; i++)
        {
            string[] shares = [.. s.Town.Book.View().Lots.Where(l => l.Good == "wood").Select(l => l.Id)];
            Require(shares.Length == 2 * i && shares.All(id => id.StartsWith("inh/", StringComparison.Ordinal) || id is "wood/h0" or Share), $"After {i}: {string.Join(" ", shares)}.");
            Require(names.IsSubsetOf(shares), "What the heirs of before have keeps its name.");
            names.UnionWith(shares);
            s.Wait();
            s.Do(new Trade("wood", "stock", "p1", 0, Site: "s0", Good: "wood", Units: 50), new Trade($"will{i}", "inherit", "p1", 0) { Allocations = [new("p2", 6_000), new("p3", 4_000)] });
        }
        Require(s.Town.Book.View().Lots.Where(l => l.Good == "wood").Sum(l => l.Units) == 250, "No wood may get lost.");

        // Later trades in a save refer to these names, so they can't change any more.
        Require(names.IsSupersetOf(["wood/h0", Share, "inh/629d697f7231b2ad/0", "inh/4bd8f9683e0d5aed/1", "inh/d223650e38db6e3a/0", "inh/8eb8a71a65831a87/1"]), $"The names are {string.Join(" ", names)}.");

        // An ID has up to 256 characters. Up to there a share is named after its goods.
        foreach (int length in new[] { 253, 254 })
        {
            string lot = new('w', length);
            s = new Stall();
            s.Do(new Trade(lot, "stock", "p1", 0, Site: "s0", Good: "wood", Units: 50), new Trade("will", "inherit", "p1", 0) { Allocations = [new("p2", 6_000), new("p3", 4_000)] });
            string[] shares = length == 253 ? [$"{lot}/h0", $"{lot}/h1"] : ["inh/ac6a1bc4ff815030/0", "inh/875c7ccebc1c0b66/1"];
            Require(s.Town.Book.View().Lots.Select(l => l.Id).ToHashSet().SetEquals(shares), $"Shares of goods with a name of {length} characters: {string.Join(" ", s.Town.Book.View().Lots.Select(l => l.Id))}.");
        }
    }

    /// <summary>The same in whole games, also when a save only holds the trades.</summary>
    private static void TakenNameInAGame(string root)
    {
        foreach (var (encoding, keep) in new (string?, int?)[] { (null, null), ("br1", null), ("br2", null), ("br2", 1_000) })
        {
            string slot = Path.Combine(root, $"taken-{encoding ?? "plain"}-{keep}.sim");
            string Saved()
            {
                var save = Payload(slot);
                // It counts how often the game was saved.
                save.Remove("epoch");
                return save.ToJsonString();
            }
            using (var game = Village(keep, slot, encoding))
            {
                game.OpenAccount(new("fund", "coin", 0));
                game.RecordSocial(new("found", 4, "mara", "found", Subject: "guild"));
                foreach (string who in new[] { "olga", "hein", "cato" })
                {
                    game.RecordSocial(new($"join-{who}", 4, who, "join", Subject: "guild"));
                    game.RecordSocial(new($"vote-{who}", 4, who, "support", Subject: "guild", Other: "mara"));
                }
                game.Govern(new("charter", 4, "guild", "mara", "charter", Site: "town", Account: "fund"));
                game.Govern(new("help", 4, "guild", "mara", "volunteer"));
                foreach (string who in new[] { "hein", "cato" }) game.Govern(new($"child-{who}", 4, "guild", "mara", "dependent", Other: who));
                game.Govern(new("will", 4, "guild", "olga", "nominate") { Allocations = [new("hein", 6_000), new("cato", 4_000)] });
                foreach (string who in new[] { "hein", "cato" })
                {
                    game.Govern(new($"grown-{who}", 4, "guild", "mara", "mature", Other: who));
                    game.Govern(new($"yes-{who}", 4, "guild", who, "acceptEstate", Other: "olga", Reference: "will"));
                }
                Require(game.Govern(new("end", 9, "guild", "olga", "settleEstate", Reference: "will", Amount: 500)), "Setup: the estate.");
                game.Save();
                string before = Saved();
                try
                {
                    game.Trade(new(Share, "give", "hein", 10, "wood/h0", "mara", Units: 2));
                    throw new Exception($"{encoding}: a gift got a name that's taken.");
                }
                catch (ArgumentException e) when (e.Message == StillUsed) { }
                game.Save();
                Require(Saved() == before, $"{encoding}: a refused gift changed the save.");
                Require(game.Trade(new("gift", "give", "hein", 10, "wood/h0", "mara", Units: 2)), $"{encoding}: a gift with its own name.");
                game.Save();
            }
            using var again = EngineSession.Connect(Manifest(keep, encoding), slot);
            Require(again.ReadTrade().Lots.Where(l => l.Good == "wood").OrderBy(l => l.Id, StringComparer.Ordinal).Select(l => (l.Id, l.Owner, l.Units))
                .SequenceEqual([("gift", "mara", 2), ("wood/h0", "hein", 4), (Share, "cato", 3)]), $"{encoding}: no wood may get lost.");
        }
    }
}
