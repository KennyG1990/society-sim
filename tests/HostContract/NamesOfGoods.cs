#nullable enable
using SocietySim.Hosting;

/// <summary>Goods are named after the trade that made them, but an heir's share has a name that never was a trade's (#502).</summary>
internal static partial class SavedTradeStateContract
{
    private const string Share = "wood/h1";

    /// <summary>Wood, split between two heirs. From then on goods have the name <see cref="Share"/>.</summary>
    private static Stall Inherited(int keep = 1_000)
    {
        var s = new Stall(keep);
        s.Do(new Trade("wood", "stock", "p1", 0, Site: "s0", Good: "wood", Units: 50), new Trade("will", "inherit", "p1", 0) { Allocations = [new("p2", 6_000), new("p3", 4_000)] });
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
            var s = Inherited();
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

        // An ID has up to 256 characters. Up to there a share is named after its goods.
        foreach (int length in new[] { 253, 254 })
        {
            string lot = new('w', length);
            s = new Stall();
            s.Do(new Trade(lot, "stock", "p1", 0, Site: "s0", Good: "wood", Units: 50), new Trade("will", "inherit", "p1", 0) { Allocations = [new("p2", 6_000), new("p3", 4_000)] });
            Require(s.Town.Book.View().Lots.All(l => l.Id.StartsWith(lot, StringComparison.Ordinal) == length <= 253), $"Shares of goods with a name of {length} characters: {string.Join(" ", s.Town.Book.View().Lots.Select(l => l.Id))}.");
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
