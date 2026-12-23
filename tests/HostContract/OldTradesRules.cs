#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Rules about old trades that only show at a certain moment, such as right after some have gone (#413, part 3).</summary>
internal static partial class SavedTradeStateContract
{
    private static void Moments()
    {
        // Who worked and who was booked. While every trade is there, nothing is forgotten.
        var s = new Stall(1_000);
        s.Do(new("ale", "stock", "p1", 0, Site: "s0", Good: "ale", Units: 5), new("sale", "offer", "p1", 0, "ale", Units: 5, Price: 1),
            new("booked", "buy", "p2", 0, "sale", "p4", "s1", "ale", 1, 1, 1, 999), new("carried", "buy", "p2", 0, "sale", "p6", "s0", "ale", 1, 1, 1, 999), new("up", "pickup", "p6", 0, "carried", Site: "s0"));
        s.At++;
        s.Do(new("there", "deliver", "p6", 0, "carried", Units: 1), new("never", "cancel", "p2", 0, "booked"));
        long last = s.At;
        var image = s.Town.Book.Capture();
        Require(Commerce.Worked(image, "p4") && Commerce.Worked(image, "p6") && !Commerce.Worked(image, "p5"), "Being booked counts, also while the order is still in the book.");
        Require(!s.Town.Book.ForgotWork("p6", last) && !Commerce.ForgotWork(image, "p6", last), "Nothing is gone yet, so nothing is forgotten.");
        s.Town.Book.KeepState(0);
        s.Gone("booked", "carried", "up", "there", "never");
        image = s.Town.Book.Capture();
        foreach (var (who, at, forgot) in new[] { ("p6", last - 1, true), ("p6", last, true), ("p6", last + 1, false), ("p4", last, false), ("p5", last, false) })
            Require(s.Town.Book.ForgotWork(who, at) == forgot && Commerce.ForgotWork(image, who, at) == forgot, $"May {who} have worked at {at - last} from the last delivery on?");
        Require(image.State!.Carriers!.SequenceEqual(["p4"]), "Whoever worked isn't listed as booked as well.");

        // Trades go in batches, and a new setting counts right away.
        var ten = new Stall(10);
        int rounds = 0, i = 0;
        void Day()
        {
            long gone = ten.Town.Book.DroppedCount;
            ten.At++;
            ten.Do(new Trade($"t{i}", "wage", "p5", 0, Other: "p6", Price: 1), new Trade($"u{i++}", "wage", "p6", 0, Other: "p5", Price: 1));
            if (ten.Town.Book.DroppedCount > gone) rounds++;
        }
        while (i < 200) Day();
        Require(rounds is > 5 and <= 25, $"In 200 days trades went {rounds} times. Every time costs as much as the whole book.");
        for (int before = rounds; rounds == before;) Day();
        ten.Town.Book.KeepState(0);
        ten.At++;
        ten.Do(new Trade("next", "tax", "p5", 0, Other: "p6", Price: 1));
        Require(ten.Town.Book.Capture().Events.Length == 1, "A smaller number has to count right away.");

        // Some modules move goods without the ledger. Then nothing goes, or its payments would be left over.
        s = new Stall();
        s.Do(new Trade("wheat", "stock", "p1", 0, Site: "s0", Good: "wheat", Units: 9));
        s.Wait();
        s.At++;
        s.Do(new Trade("paid", "wage", "p5", 0, Other: "p6", Price: 1));
        for (int n = 0; n < 40; n++) s.Do(new Trade($"w{n}", "wage", "p6", 0, Other: "p5", Price: 1));
        s.At++;
        Require(s.Town.Book.Execute(new("gift", "give", "p1", s.At, "wheat", "p3", Units: 1), null, null), "Setup: a gift without the ledger.");
        s.Town.Open(s.Town.Save());
        Require(s.Has("paid"), "A payment can't go without the ledger.");
        s.At++;
        s.Do(new Trade("then", "tax", "p5", 0, Other: "p6", Price: 1));
        Require(!s.Has("paid") && !s.Has("gift"), "The next trade must make up for it.");

        // A name is free as soon as its trade is gone, without opening the book anew. What other modules paid under it stays.
        s = new Stall();
        s.Do(new Trade("pay", "wage", "p1", 0, Other: "p2", Price: 7));
        s.Town.Bank.Settle("contest", "pay", "p1", "p2", 3);
        long had = s.Town.Bank.Balance("p1").Amount;
        s.Round();
        s.Round();
        Require(!s.Has("pay") && !s.Town.Bank.HasSettlementKey("trade", "pay") && s.Town.Bank.HasSettlementKey("contest", "pay"), "Only the payment of the trade goes with it.");
        s.Do(new Trade("pay", "wage", "p1", 0, Other: "p2", Price: 7));
        Require(s.Town.Bank.Balance("p1").Amount == had - 7, "A name that is free again must pay again.");
        s.Town.Open(s.Town.Save());

        // Caravans hold their coins under names that a trade can have too.
        s = new Stall();
        long rich = s.Town.Bank.Balance("p1").Amount;
        s.Town.Bank.Settle("caravan", "sent", "p1", "p1", 20, order: "caravan/c1", reserve: true);
        s.Do(new("caravan/c1", "stock", "p2", 0, Site: "s0", Good: "ale", Units: 5), new("sale", "offer", "p2", 0, "caravan/c1", Units: 5, Price: 1),
            new("order", "buy", "p3", 0, "sale", "p4", "s0", "ale", 5, 1, 1, 999), new("up", "pickup", "p4", 0, "order", Site: "s0"));
        s.At++;
        s.Do(new Trade("there", "deliver", "p4", 0, "order", Units: 5));
        s.Gone("sale", "order", "up", "there");
        Require(s.Town.Bank.HeldOrZero("caravan/c1") == 20 && s.Town.Bank.CaravanEscrows.Count() == 1, "What a caravan holds isn't the trade's to drop.");
        s.At++;
        s.Do(new Trade("caravan/c2", "wage", "p5", 0, Other: "p6", Price: 1));
        s.Town.Bank.Settle("caravan", "sent2", "p1", "p1", 5, order: "caravan/c2", reserve: true);
        s.Gone("caravan/c2");
        s.Town.Bank.Settle("caravan", "back", "p1", "p1", 20, order: "caravan/c1");
        s.Town.Bank.Settle("caravan", "back2", "p1", "p1", 5, order: "caravan/c2");
        Require(s.Town.Bank.Balance("p1").Amount == rich, "Both caravans must get their coins back.");

        // A mandate that was stopped is over.
        s.Do(new Trade("plan", "procure", "p4", 0, Site: "s1", Good: "salt", Units: 2, Price: 5, Wage: 2, Due: 9_999));
        s.Kept("It's still wanted", "plan");
        s.Do(new Trade("stop", "stopProcurement", "p4", 0, "plan"));
        s.Gone("plan", "stop");
        Require(s.Town.Book.View().Procurement == null, "A stopped mandate goes with its trade.");
    }

    private static Trade Bakery(string study = "", int waste = 0) => new("shop", "workshop", "p1", 0, "flour", Site: "s0", Good: "bread", Units: 40, Price: 30, Wage: 2, Due: 9_999, Tool: "saw", Waste: waste)
        { UnitCost = 1, Study = study.Length == 0 ? null : study, Business = study.Length == 0 ? null : new(4, 9, 2, 400, 1, 9) };

    private static void WorkshopMoments()
    {
        var s = new Stall();
        void Open(int flour, Trade permit) => s.Do(new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: flour), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1), permit,
            new Trade("apply", "applyWork", "p2", 0, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999), new("n1", "shortage", "p3", 0, Site: "s0", Good: "bread"), new("n2", "shortage", "p4", 0, Site: "s0", Good: "bread"));
        Open(60, Bakery());
        Trade batch = s.Town.Book.Plan(new("batch", s.At, "s0", "bread"), s.Town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!;
        s.Do(batch);
        Require(s.Town.Book.Capture().State is { UsedTools: not null, BatchTools: not null }, "Setup: the saw was used.");
        s.Do(new Trade("shut", "shutWorkshop", "p1", 0, "shop"));
        s.Wait();
        Require(s.Town.Book.Capture().State is { UsedTools: null, BatchTools: null }, "The saw is free again, so nobody needs to know when it was used.");
        s.At++;
        s.Do(new Trade("eaten", "consume", "p1", 0, "batch", Units: batch.Units));
        // Its name still belongs to the workshop until the next round, or somebody else's goods would earn for it.
        s.Refused(new("batch", "stock", "p2", s.At, Site: "s0", Good: "salt", Units: 1), StillUsed);
        s.Round();
        Require(!s.Has("shop"), "Nothing it made is left, so the closed workshop goes in the same round.");
        s.Do(new Trade("batch", "stock", "p2", 0, Site: "s0", Good: "salt", Units: 1));

        // Old trades go with a batch. The saw it used is still busy for the next worker.
        s = new Stall();
        Open(60, Bakery());
        s.Do(new Trade("second", "applyWork", "p5", 0, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999));
        Trade? Next(string id) => s.Town.Book.Plan(new(id, s.At, "s0", "bread"), s.Town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch;
        s.At++;
        Require(Next("b1") is { Units: 1 } first && s.Town.Book.DroppedCount == 0 && s.Town.Do(first) == "True" && s.Town.Book.DroppedCount > 0, "Setup: a batch lets old trades go.");
        Require(Next("b2") == null, "A saw makes one batch per tick.");
        s.At++;
        Require(Next("b2") != null, "The saw is free again one tick later.");

        // A lesson that counted is checked through the worker's application, also once that's withdrawn.
        s = new Stall();
        Open(1, Bakery("soaking", waste: 2));
        Trade restock = s.Town.Book.Review(new("restock", "shop", s.At), s.Town.Bank, forecast: (_, _) => (1, new("digest"))).Next!;
        Require(restock is { Kind: "restock", Study: "soaking", BidId: "apply" }, $"Setup: {restock}.");
        s.Do(restock, new Trade("leave", "withdrawWork", "p2", 0, "apply"));
        s.Kept("A lesson counted", "restock", "apply", "shop");

        // What a process is planned on counts every trade, also those that are gone.
        Town all = new("stall"), less = new("stall");
        foreach (var town in new[] { all, less }) Settle(town.Bank);
        less.Book.KeepState(0);
        long at = 1;
        void Both(Trade t) => Require(all.Do(t with { Tick = at }) == "True" && less.Do(t with { Tick = at }) == "True", $"Setup: {t}.");
        Both(new("log", "stock", "p1", 0, Site: "s0", Good: "log", Units: 9));
        Both(new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1));
        for (; at < 40; at++) Both(new($"t{at}", at % 2 == 0 ? "wage" : "tax", at % 2 == 0 ? "p5" : "p6", 0, Other: at % 2 == 0 ? "p6" : "p5", Price: 1));
        Require(less.Book.DroppedCount > 20, "Setup: trades went.");
        var query = new ProcessQuery("cut", "p1", at, "log", "saw", "flat", [new("log", ["wood"]), new("saw", ["sharp"]), new("plank", ["flat"])], [new("cutting", "wood", "sharp", "plank")]);
        Trade cut = all.Book.Process(query).Next!, same = less.Book.Process(query).Next!;
        Require(cut.Proof != null && cut.Proof == same.Proof && less.Do(same) == "True", $"Without old trades the process is another one: {cut} or {same}.");
    }

    /// <summary>Saves in which something open outlasted the trade that started it.</summary>
    private static void OutlastedTrades()
    {
        var s = new Stall(1_000);
        s.Do(new("wheat", "stock", "p1", 0, Site: "s0", Good: "wheat", Units: 90), new("salt", "stock", "p2", 0, Site: "s0", Good: "salt", Units: 9), new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 9), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1),
            new Trade("policy", "supplyPolicy", "p1", 0, "wheat", Units: 5, Price: 9) { UnitCost = 2 }, Bakery(), new Trade("apply", "applyWork", "p2", 0, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999),
            new Trade("haul", "freightBid", "p6", 0, Site: "s0", Good: "wheat", Units: 9, Wage: 1, Due: 9_999) { Destination = "s1", Transit = 1 }, new Trade("plan", "procure", "p4", 0, Site: "s1", Good: "wheat", Units: 2, Price: 5, Wage: 2, Due: 9_999),
            new Trade("lease", "grantLease", "p2", 0, Other: "p4", Site: "s0", Due: 9_999) { Lease = new(1, 500) }, new Trade("debt", "loan", "p3", 0, Other: "p1", Price: 20, Due: 999),
            new Trade("sale", "offer", "p2", 0, "salt", Units: 4, Price: 2), new Trade("order", "buy", "p4", 0, "sale", "p6", "s0", "salt", 4, 2, 1, 999), new Trade("open", "offer", "p2", 0, "salt", Units: 2, Price: 2));
        Require(s.Town.Book.View().Offers.All(o => o.Id != "sale"), "Setup: the first offer is used up.");
        var sample = new Sample("stall", s.Town.Save(), s.Town.SaveBank());
        Require(Try(sample, sample.Book) == null, "Setup: the book opens.");
        foreach (string id in new[] { "policy", "shop", "apply", "haul", "plan", "lease", "debt", "sale", "open" })
            Refused([sample], $"{id}, but not the trade that started it", Terms, (book, _) =>
            {
                var events = book["events"]!.AsArray();
                events.Remove(events.Single(e => (string?)e!["input"]!["eventId"] == id));
                return true;
            });
    }

    /// <summary>A host that leaves out the setting keeps what is left. Without dropped trades a save may not claim any.</summary>
    private static void SettingTurnedOff(string root)
    {
        string slot = Path.Combine(root, "turned-off.sim");
        var off = Forgetful() with { Compaction = new CompactionPolicy(RetainTransfers: 5) };
        using (var game = VillageOf(Forgetful(), slot))
        {
            Days(game, 4, 60);
            game.Save();
        }
        using (var game = EngineSession.Connect(off, slot))
        {
            long? gone = game.ReadStats().Epoch?.FoldedTrades;
            Days(game, 60, 120);
            Require(gone > 50 && game.ReadStats().Epoch?.FoldedTrades == gone, $"{gone} trades were gone when the setting was turned off, now {game.ReadStats().Epoch?.FoldedTrades}.");
            game.Save();
        }
        using (var game = EngineSession.Connect(off, slot)) Days(game, 120, 125);
        slot = Path.Combine(root, "never-on.sim");
        using (var game = VillageOf(off, slot))
        {
            Days(game, 4, 60);
            game.Save();
            Require(game.ReadStats().Epoch is { FoldedTransfers: > 0, FoldedTrades: null }, "Setup: transfers are gone, trades aren't.");
        }
        SaveEdits.Refuse(off, slot, "br2 epoch metadata", save => save["epoch"]!["foldedTrades"] = 0);
    }

    /// <summary>While every trade is there, goods from a workday shelf need theirs, however old.</summary>
    private static void EveryBridgeHasItsTrade(string root)
    {
        string slot = Path.Combine(root, "all-bridges.sim");
        var manifest = new HostManifest(1, "bridge", ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"], ["identity", "economy", "commerce", "workday"])
            { CheckpointEncoding = "br2", Compaction = new CompactionPolicy { RetainTrades = 1_000 } };
        using (var game = EngineSession.Connect(manifest, slot))
        {
            foreach (string who in new[] { "mara", "hein", "cato" })
            {
                game.BindActor(new(who, who, "person", Capabilities: ["paidWork"]));
                game.OpenAccount(new(who, "coin", 500));
            }
            game.SetUpWorkday(new([new("cato", "town", "cato")], [new("r", "town", "farm", "ore", "mara", 9, 1, 1, 1, 1, 9)]));
            Require(game.TransferWorkdayStock(new("there", "toCommerce", "mara", 0, "farm", "ore", 4)), "Setup: goods from the shelf.");
            for (int day = 2; day < 9; day++) Require(game.Trade(new($"rent{day}", "wage", "mara", day, Other: "hein", Price: 1)), "Setup: rent.");
            game.Save();
        }
        SaveEdits.Refuse(manifest, slot, "Workday bridge disagrees", save =>
        {
            var events = save["commerce"]!["events"]!.AsArray();
            events.Remove(events.Single(e => (string?)e!["input"]!["eventId"] == "there"));
            save["commerce"]!["state"]!["trades"] = events.Count;
        });
    }

    /// <summary>A settlement of the last tick and its payment have to agree.</summary>
    private static void DamagedSettlement(string root)
    {
        string slot = Path.Combine(root, "settlement.sim");
        using (var game = VillageOf(Forgetful(), slot))
        {
            Days(game, 4, 60);
            Require(game.Trade(new("owed", "deposit", "olga", 60, Other: "cato", Price: 10, Due: 61)), "Setup: a debt.");
            Require(game.Trade(new("gone", "wage", "cato", 60, Other: "olga", Price: game.Balance("cato").Amount - 4)), "Setup: hardly any money.");
            Require(game.Trade(new("late", "tax", "hein", 62, Other: "mara", Price: 1)), "Setup: time passes.");
            string token = game.PreviewSettlement(new("court", "cato", 62, "equal", "judge")).Token;
            Require(game.Trade(new Trade("court", "settleDebts", "cato", 62) { Settlement = new("equal", "judge", token) }), "Setup: a settlement.");
            Require(game.Transfer(new("last", "hein", "mara", 1)), "Setup: a transfer.");
            game.Save();
        }
        static JsonObject Row(JsonObject save, string? port) => save["economy"]!["transfers"]!.AsArray().Last(p => (string?)p!["port"] == port)!.AsObject();
        Require(Payload(slot)["epoch"]!["foldedTrades"] != null && Row(Payload(slot), "settlement")["settlement"] != null, "Setup: a settlement without old trades.");
        (string Name, Action<JsonObject> Edit)[] edits =
        [
            ("without what everybody got", save => Row(save, "settlement").Remove("settlement")),
            ("of another amount", save => Row(save, "settlement")["amount"] = 5),
            ("that is a plain transfer", save => Row(save, null)["settlement"] = Row(save, "settlement")["settlement"]!.DeepClone())
        ];
        foreach (var (name, edit) in edits)
        {
            try { SaveEdits.Refuse(Forgetful(), slot, "Invalid payment", edit); }
            catch (Exception e) { throw new Exception($"A settlement {name}: {e.Message}"); }
        }
    }
}
