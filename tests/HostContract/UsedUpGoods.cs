#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>Goods that were eaten or worn out leave the world, and with them the lots that would pile up (#413).</summary>
internal static class UsedUpGoodsContract
{
    private static readonly string?[] Encodings = [null, "br1", "br2"];

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Check(string root)
    {
        BitByBit(root);
        RefusedCallsChangeNothing(root);
        StandingPolicy(root);
        BrokenTool(root);
        EatingTakesNoTime(root);
        EatenBread(root);
        EditedSave(root);
        LentTool();
        Console.WriteLine("PASS: #413 owners use up free lots, refusals change nothing, policies end with their lot, broken tools can go, eating takes no working time, and eaten bread leaves no lots behind, in every save format.");
    }

    private static HostManifest Manifest(string? encoding) =>
        new(1, "used-up", ["actorIds", "accountIds", "openingBalances"], ["identity", "economy", "commerce"]) { CheckpointEncoding = encoding };

    private static EngineSession Open(string slot, string? encoding = null) => EngineSession.Connect(Manifest(encoding), slot);

    // A save in which more was eaten than there was, or by somebody else, doesn't open.
    private static void EditedSave(string root)
    {
        Require(ModuleCatalog.Check(Manifest(null) with { RequiresCapabilities = new() { ["consume"] = 1 } }).Ready, "A host can't ask for consume 1.");
        Require(!ModuleCatalog.Check(Manifest(null) with { RequiresCapabilities = new() { ["consume"] = 2 } }).Ready, "consume 2 doesn't exist.");
        foreach (string? encoding in Encodings)
        {
            string slot = Path.Combine(root, $"used-up-edited-{encoding ?? "plain"}.sim");
            using (var game = Open(slot, encoding))
            {
                Trade(game, new("bread", "stock", "ann", 0, Site: "home", Good: "bread", Units: 5));
                Trade(game, new("bite", "consume", "ann", 1, "bread", Units: 2));
                game.Save();
            }
            SaveEdits.Refuse(Manifest(encoding), slot, "Use up 1 to 5 units", save => save["commerce"]!["events"]![1]!["input"]!["units"] = 6);
            SaveEdits.Refuse(Manifest(encoding), slot, "Only an owner", save => save["commerce"]!["events"]![1]!["input"]!["actorId"] = "bob");
            SaveEdits.Refuse(Manifest(encoding), slot, "no such lot", save => save["commerce"]!["events"]![1]!["input"]!["reference"] = "stone");
            SaveEdits.Open(Manifest(encoding), slot, save => save["commerce"]!["events"]![1]!["input"]!["units"] = 5, game => Require(game.ReadTrade().Lots.Length == 0, "All of it was eaten."));
        }
    }

    // A master can't throw away a tool that an apprentice has.
    private static void LentTool()
    {
        var book = new Commerce("lent");
        bool Do(Trade trade) => book.Execute(trade, null, null);
        Require(Do(new("saw", "stock", "ann", 0, Site: "home", Good: "saw", Units: 1)) && Do(new("lend", "apprenticeLoan", "ann", 1, "saw", "bob", "home", Tool: "contract")), "Setup: the saw wasn't lent.");
        foreach (string who in new[] { "ann", "bob" })
        {
            try { Do(new("junk", "consume", who, 2, "saw", Units: 1)); Require(false, $"{who} used up a lent saw."); }
            catch (ArgumentException e) { Require(e.Message.Contains("Only an owner", StringComparison.Ordinal), $"Unexpected refusal: {e.Message}"); }
        }
        Require(Do(new("back", "apprenticeReturn", "ann", 3, "saw", "bob", "home", Tool: "contract")) && Do(new("junk", "consume", "ann", 4, "saw", Units: 1)) && book.View().Lots.Length == 0, "Once it's back she can.");
    }

    private static EngineSession Reopen(EngineSession game, string slot, string? encoding = null)
    {
        string before = View(game);
        game.Save();
        game.Dispose();
        game = Open(slot, encoding);
        Require(View(game) == before, $"Reopening the {encoding ?? "plain"} save changed the trade book.");
        return game;
    }

    private static string View(EngineSession game) => JsonSerializer.Serialize(game.ReadTrade());
    private static Lot? Find(EngineSession game, string id) => game.ReadTrade().Lots.SingleOrDefault(l => l.Id == id);

    private static void Trade(EngineSession game, Trade trade) => Require(game.Trade(trade), $"{trade.EventId} wasn't applied.");

    private static void BitByBit(string root)
    {
        foreach (string? encoding in Encodings)
        {
            string slot = Path.Combine(root, $"used-up-{encoding ?? "plain"}.sim");
            var game = Open(slot, encoding);
            Trade(game, new("bread", "stock", "ann", 0, Site: "home", Good: "bread", Units: 5));
            Trade(game, new("jam", "stock", "ann", 0, Site: "home", Good: "jam", Units: 1));
            var bite = new Trade("bite", "consume", "ann", 1, "bread", Units: 2);
            Trade(game, bite);
            Require(Find(game, "bread") is { Units: 3, Owner: "ann", Holder: "ann", Condition: 100 }, "Two of five loaves should be gone.");

            string after = View(game);
            Require(!game.Trade(bite) && View(game) == after, "The same call again ate more bread.");
            try { game.Trade(bite with { Units = 1 }); Require(false, "The same ID was accepted with other units."); }
            catch (ArgumentException) { }
            Require(View(game) == after, "A changed repeat changed something.");

            game = Reopen(game, slot, encoding);
            Require(!game.Trade(bite) && View(game) == after, "The same call again ate more bread after reopening.");
            Trade(game, new("rest", "consume", "ann", 2, "bread", Site: "home", Good: "bread", Units: 3));
            Require(Find(game, "bread") == null && Find(game, "jam")?.Units == 1, "Only the bread should be gone.");
            game = Reopen(game, slot, encoding);
            Require(Find(game, "bread") == null, "The bread is back after reopening.");
            game.Dispose();
        }
    }

    private static void RefusedCallsChangeNothing(string root)
    {
        string slot = Path.Combine(root, "used-up-refused.sim");
        using var game = Open(slot);
        foreach (string who in new[] { "ann", "bob", "cat" }) game.OpenAccount(new(who, "coin", 50));
        Trade(game, new("bread", "stock", "ann", 0, Site: "home", Good: "bread", Units: 5));
        Trade(game, new("cake", "stock", "ann", 0, Site: "home", Good: "cake", Units: 4));
        Trade(game, new("sale", "offer", "ann", 0, "cake", Units: 2, Price: 3));
        // Cancelled on the way: the goods are Ann's, but the carrier still has them.
        Trade(game, new("soup", "stock", "ann", 0, Site: "home", Good: "soup", Units: 1));
        Trade(game, new("soupSale", "offer", "ann", 0, "soup", Units: 1, Price: 3));
        Trade(game, new("order", "buy", "bob", 0, "soupSale", "cat", "town", "soup", 1, 3, 1, 1));
        Trade(game, new("fetch", "pickup", "cat", 1, "order", Site: "home"));
        Trade(game, new("late", "cancel", "bob", 2, "order"));
        Require(Find(game, "late") is { Owner: "ann", Holder: "cat" }, "The carrier should still have the soup.");

        game.Save();
        byte[] saved = File.ReadAllBytes(slot);
        string before = View(game);
        var eat = new Trade("eat", "consume", "ann", 3, "bread", Units: 1);
        foreach (var (wrong, reason) in new (Trade, string)[]
        {
            (eat with { Reference = null }, "no such lot"),
            (eat with { Reference = "stone" }, "no such lot"),
            (eat with { ActorId = "bob" }, "Only an owner"),
            (eat with { Reference = "late" }, "Only an owner"),
            (eat with { Reference = "late", ActorId = "cat" }, "Only an owner"),
            (eat with { Reference = "cake" }, "on offer"),
            (eat with { Units = 0 }, "1 to 5 units"),
            (eat with { Units = 6 }, "1 to 5 units"),
            (eat with { Site = "town" }, "has to match"),
            (eat with { Good = "cake" }, "has to match"),
            (eat with { Other = "bob" }, "takes a reference and units"),
            (eat with { Price = 1 }, "takes a reference and units"),
            (eat with { Wage = 1 }, "takes a reference and units"),
            (eat with { Waste = 1 }, "takes a reference and units"),
            (eat with { Due = 9 }, "takes a reference and units"),
            (eat with { Tool = "cake" }, "takes a reference and units"),
            (eat with { InterestBps = 1 }, "takes a reference and units"),
            (eat with { Units = -1 }, ""),
            (eat with { Tick = 1 }, ""),
        })
        {
            try { game.Trade(wrong); throw new InvalidOperationException($"Accepted {wrong}."); }
            catch (ArgumentException e) { Require(e.Message.Contains(reason, StringComparison.Ordinal), $"Expected '{reason}', got '{e.Message}'."); }
            Require(View(game) == before, $"Refusing {wrong} changed the trade book.");
        }
        game.Save();
        Require(File.ReadAllBytes(slot).AsSpan().SequenceEqual(saved), "Refused calls changed the save.");

        // Each of them works once the reason is gone.
        Trade(game, new("back", "return", "cat", 3, "late", Site: "home"));
        Trade(game, new("noSale", "close", "ann", 3, "sale"));
        Trade(game, new("eatSoup", "consume", "ann", 3, "late", Units: 1));
        Trade(game, new("eatCake", "consume", "ann", 3, "cake", Units: 4));
        Trade(game, eat);
        Require(game.ReadTrade().Lots is [{ Id: "bread", Units: 4 }], "Only four loaves should be left.");
        Require(game.Balance("ann").Amount + game.Balance("bob").Amount + game.Balance("cat").Amount == 150, "Eating changed someone's money.");
    }

    private static void StandingPolicy(string root)
    {
        string slot = Path.Combine(root, "used-up-policy.sim");
        var game = Open(slot);
        game.OpenAccount(new("ann", "coin", 0));
        Trade(game, new("bread", "stock", "ann", 0, Site: "home", Good: "bread", Units: 5));
        Trade(game, new("policy", "supplyPolicy", "ann", 0, "bread", Units: 5, Price: 6) { UnitCost = 3 });
        Trade(game, new("lunch", "consume", "ann", 1, "bread", Units: 3));
        foreach (string who in new[] { "bob", "cat" }) game.BindActor(new(who, who, "resident"));
        foreach (string who in new[] { "bob", "cat" }) Trade(game, new("need-" + who, "shortage", who, 1, Site: "home", Good: "bread"));
        Require(game.ReadTrade().Offers is [{ Id: "policy", Units: 2 }], "The policy should offer the two loaves that are left.");
        try { game.Trade(new("snack", "consume", "ann", 1, "bread", Units: 1)); Require(false, "Bread on offer was eaten."); }
        catch (ArgumentException) { }

        Trade(game, new("fed", "satisfied", "cat", 2, Site: "home", Good: "bread"));
        Require(game.ReadTrade().Offers.Length == 0 && game.ReadTrade().SupplyPolicies?.Length == 1, "With one report left the policy should wait.");
        Trade(game, new("dinner", "consume", "ann", 2, "bread", Units: 2));
        game = Reopen(game, slot);
        Require(game.ReadTrade() is { Lots.Length: 0, Offers.Length: 0, SupplyPolicies: null }, "The policy should end with its lot.");
        Trade(game, new("need-again", "shortage", "cat", 3, Site: "home", Good: "bread"));
        Require(game.ReadTrade().Offers.Length == 0, "Bread that is gone was offered.");
        game.Dispose();
    }

    private static void BrokenTool(string root)
    {
        string slot = Path.Combine(root, "used-up-tool.sim");
        var game = Open(slot);
        Trade(game, new("saw", "stock", "ann", 0, Site: "yard", Good: "saw", Units: 1));
        Trade(game, new("wood", "stock", "ann", 0, Site: "yard", Good: "wood", Units: 200));
        for (int i = 1; i <= 100; i++) Trade(game, new("plank" + i, "produce", "ann", i, "wood", Good: "plank", Units: 1, Tool: "saw"));
        Require(Find(game, "saw")?.Condition == 0, "The saw should be worn out.");
        try { game.Trade(new("gift", "give", "ann", 101, "saw", "bob", Units: 1)); Require(false, "A worn-out saw was given away."); }
        catch (ArgumentException) { }
        Trade(game, new("scrap", "consume", "ann", 101, "saw", Units: 1));
        game = Reopen(game, slot);
        Require(Find(game, "saw") == null && Find(game, "wood")?.Units == 100, "The saw should be gone, and the wood still there.");
        game.Dispose();
    }

    private static void EatingTakesNoTime(string root)
    {
        using var game = EngineSession.Connect(new(1, "used-up", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "commerce"]),
            Path.Combine(root, "used-up-time.sim"));
        game.DefineNeed(new("pay", 100, 0));
        game.DefineResource(new("desk", 10));
        game.DefineAction(new("work", 1, "desk", 1, 1, [new("pay", 1)]));
        game.SupplyTarget(new("office", "desk", 10, 1));
        game.SetupAutonomy(new([new("home", [], ["office"])]));
        game.BindActor(new("ann", "ann", "resident"));
        game.AddNeed(new("ann", "pay", 0));
        game.EnrollActor(new("ann", "home"));
        game.SetCommitment(new("ann", "job", "boss", 1, "work", 0, 9, 50, "office"));
        Trade(game, new("bread", "stock", "ann", 0, Site: "home", Good: "bread", Units: 2));
        Trade(game, new("bite", "consume", "ann", 0, "bread", Units: 1));
        Trade(game, new("bite2", "consume", "ann", 0, "bread", Units: 1));
        Trade(game, new("wood", "stock", "ann", 0, Site: "home", Good: "wood", Units: 1));
        Trade(game, new("plank", "produce", "ann", 0, "wood", Good: "plank", Units: 1));
    }

    private static void EatenBread(string root)
    {
        const int Sales = 2000;
        string slot = Path.Combine(root, "used-up-shop.sim");
        var game = Open(slot, "br2");
        game.OpenAccount(new("baker", "coin", 0));
        game.OpenAccount(new("boy", "coin", 0));
        for (int i = 0; i < 20; i++) game.OpenAccount(new("c" + i, "coin", 1000));
        Trade(game, new("batch", "stock", "baker", 0, Site: "shop", Good: "bread", Units: Sales));
        Trade(game, new("sale", "offer", "baker", 0, "batch", Units: Sales, Price: 2));
        for (int i = 1; i <= Sales; i++)
        {
            string who = "c" + i % 20;
            Trade(game, new("buy" + i, "buy", who, i, "sale", "boy", "shop", "bread", 1, 2, 1, i));
            Trade(game, new("fetch" + i, "pickup", "boy", i, "buy" + i, Site: "shop"));
            Trade(game, new("got" + i, "deliver", "boy", i, "buy" + i, Units: 1));
            Trade(game, new("ate" + i, "consume", who, i, "got" + i, Units: 1));
            Require(game.ReadTrade().Lots.Length == (i < Sales ? 1 : 0), $"Lots piled up after sale {i}.");
        }
        game = Reopen(game, slot, "br2");
        Require(game.ReadTrade() is { Lots.Length: 0, Offers.Length: 0, Orders.Length: 0, Held: 0 } &&
            game.Balance("baker").Amount == 2 * Sales && game.Balance("boy").Amount == Sales, "The books don't add up.");
        game.Dispose();
    }
}
