#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>What the first independent review found (#413, part 3): names used again, batches that drop nothing, goods and balances that don't fit.</summary>
internal static partial class SavedTradeStateContract
{
    private static Trade Bid(string name, string who, int wage) => new(name, "freightBid", who, 0, Site: "s0", Good: "salt", Units: 9, Wage: wage, Due: 9_999) { Destination = "s1", Transit = 1 };

    /// <summary>As long as a trade that is still there goes back to an old one, nothing else can have its name.</summary>
    private static void NamesInUse()
    {
        Trade[] mandate = [new("salt", "stock", "p2", 0, Site: "s0", Good: "salt", Units: 9), new("sale", "offer", "p2", 0, "salt", Units: 9, Price: 2),
            new("plan", "procure", "p4", 0, Site: "s1", Good: "salt", Units: 2, Price: 5, Wage: 2, Due: 9_999), Bid("haul", "p6", 1)];
        Trade[] sale = [new("ale", "stock", "p2", 0, Site: "s0", Good: "ale", Units: 4), new("sale", "offer", "p2", 0, "ale", Units: 4, Price: 2)];
        Trade[] order = [.. sale, new("order", "buy", "p4", 0, null, "p6", "s0", "ale", 4, 2, 1, 999)];
        Trade up = new("up", "pickup", "p6", 0, "order", Site: "s0"), there = new("there", "deliver", "p6", 0, "order", Units: 4);
        var lease = new Trade("lease", "grantLease", "p2", 0, Other: "p4", Site: "s0", Due: 9_999) { Lease = new(1, 500) };
        // What happened long ago, what happened just now, and the old names that mean something in the later trades.
        foreach (var (what, before, now, names) in new (string, Trade[], Trade[], string[])[]
        {
            ("a loan and what was paid back", [new("loan", "loan", "p3", 0, Other: "p1", Price: 20, Due: 999)], [new("rest", "repay", "p1", 0, "loan", Price: 20)], ["loan"]),
            ("a lease and its rent", [lease], [new("rent", "payRent", "p4", 0, "lease"), new("out", "endLease", "p2", 0, "lease")], ["lease"]),
            // An order names no offer, but it remembers which one it took.
            ("an offer and who took it", sale, [order[^1], up, there], ["sale"]),
            ("an order and its delivery", [.. order, up], [there], ["order"]),
            ("a mandate and its last look", mandate[..3], [new("look", "source", "p4", 0, "plan"), new("stop", "stopProcurement", "p4", 0, "plan")], ["plan"]),
            ("goods that are used up", [sale[0]], [new("drunk", "consume", "p2", 0, "ale", Units: 4)], ["ale"]),
            ("a tool that broke", [new("wood", "stock", "p1", 0, Site: "s0", Good: "wood", Units: 2), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1)],
                [new("planks", "produce", "p1", 0, "wood", "p5", Good: "planks", Units: 2, Wage: 1, Tool: "saw"), new("broke", "give", "p1", 0, "saw", "p4", Units: 1)], ["wood", "saw"]),
            ("what two swapped", [sale[0], new("salt", "stock", "p4", 0, Site: "s0", Good: "salt", Units: 3)],
                [new("swap", "barter", "p2", 0, "ale", "p4", Tool: "salt"), new("a", "give", "p4", 0, "ale", "p5", Units: 4), new("b", "give", "p2", 0, "salt", "p5", Units: 3)], ["ale", "salt"]),
        })
        {
            var s = new Stall();
            s.Do(before);
            s.Round();
            s.Round();
            s.At++;
            s.Do(now);
            // The next trade drops everything but what's from this tick and the last few.
            s.Town.Book.KeepState(now.Length);
            s.At++;
            s.Do(new Trade("later", "tax", "p5", 0, Other: "p6", Price: 1));
            s.Town.Book.KeepState(1_000);
            foreach (var t in before.Where(t => names.Contains(t.EventId))) Require(!s.Has(t.EventId) && now.Any(n => s.Has(n.EventId)), $"Setup: {what}: {t.EventId} must be gone, but not what goes back to it.");
            foreach (bool opened in new[] { false, true })
            {
                if (opened) s.Town.Open(s.Town.Save());
                foreach (string name in names)
                {
                    Require(s.Town.Book.HasEvent(name), $"{what}: other modules must see that {name} is taken.");
                    foreach (var t in new Trade[] { new(name, "wage", "p5", s.At, Other: "p6", Price: 1), new(name, "loan", "p3", s.At, Other: "p1", Price: 5, Due: 9_999), new(name, "stock", "p5", s.At, Site: "s0", Good: "ale", Units: 1), Bid(name, "p1", 2) with { Tick = s.At } })
                        s.Refused(t, "Something from an earlier trade still has this ID.");
                }
            }
            // Once those have gone too, the name is free.
            s.Town.Book.KeepState(0);
            s.Round();
            s.Round();
            foreach (string name in names)
            {
                Require(!s.Town.Book.HasEvent(name), $"{what}: {name} must be free again.");
                s.Do(new Trade(name, "wage", "p5", 0, Other: "p6", Price: 1));
            }
            s.Town.Open(s.Town.Save());
        }

        // Whoever carries something for a mandate does so by their offer. It stays until they're done.
        var m = new Stall();
        m.Do(mandate);
        m.Do(new Trade("found", "source", "p4", 0, "plan"));
        m.Kept("They were hired for it", "haul");
        m.Refused(Bid("haul", "p1", 2) with { Tick = m.At }, "Invalid terms");
        m.Do(new Trade("up", "pickup", "p6", 0, "found", Site: "s0"), new Trade("ill", "carrierFailed", "p6", 0, "found"), Bid("help", "p1", 2));
        m.At++;
        m.Do(new Trade("again", "source", "p4", 0, "plan"));
        m.Kept("One was hired and the other takes over", "haul", "help");
        m.Do(new Trade("here", "handover", "p6", 0, "found", "p1", "s0"));
        m.Kept("Now only the other one carries it", "help");
        m.Round();
        Require(!m.Has("haul"), "Whoever handed it over is done.");
        m.Refused(Bid("haul", "p6", 1) with { Tick = m.At }, "still has this ID");
        m.Town.Open(m.Town.Save());

        // A workshop buys goods for a worker who applied. That they've left since doesn't make them somebody else.
        var w = new Stall();
        w.Do(new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 1), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1), Bakery("soaking", waste: 2),
            new("apply", "applyWork", "p2", 0, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999), new("n1", "shortage", "p3", 0, Site: "s0", Good: "bread"), new("n2", "shortage", "p4", 0, Site: "s0", Good: "bread"));
        Trade restock = w.Town.Book.Review(new("restock", "shop", w.At), w.Town.Bank, forecast: (permit, _) => (permit.Waste, null)).Next!;
        Require(restock is { Kind: "restock", Study: null, BidId: "apply" }, $"Setup: {restock}.");
        w.Do(restock, new Trade("leave", "withdrawWork", "p2", 0, "apply"));
        w.Gone("apply", "leave");
        w.Kept("The workshop still waits for its goods", "restock", "shop");
        w.Refused(new("apply", "applyWork", "p5", w.At, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999), "still has this ID");

        // Whom a settlement paid shows only in its payment.
        {
            var s = new Stall();
            s.Do(new Trade("debt", "deposit", "p3", 0, Other: "p0", Price: 10, Due: 2));
            s.Do(new Trade("spent", "wage", "p0", 0, Other: "p3", Price: s.Town.Bank.Balance("p0").Amount - 4));
            s.Round();
            s.At++;
            s.Do(new Trade("court", "settleDebts", "p0", 0) { Settlement = new("equal", "judge", s.Town.Book.Preview(new("court", "p0", s.At, "equal", "judge"), s.Town.Bank).Token) });
            s.Town.Book.KeepState(1);
            s.At++;
            s.Do(new Trade("later", "tax", "p5", 0, Other: "p6", Price: 1));
            s.Town.Book.KeepState(1_000);
            Require(!s.Has("debt") && s.Has("court"), "Setup: the debt must be gone, but not the settlement.");
            for (int i = 0; i < 2; i++)
            {
                s.Refused(new("debt", "deposit", "p3", s.At, Other: "p1", Price: 10, Due: 9_999), "still has this ID");
                s.Town.Open(s.Town.Save());
            }
        }

        // What a host notes on a payment is its own business.
        var note = new Stall(1);
        note.Do(new Trade("job", "tax", "p5", 0, Other: "p6", Price: 1));
        note.Round();
        note.Round();
        foreach (var t in new Trade[] { new("", "wage", "p5", 0, Other: "p6", Price: 1), new("", "tax", "p5", 0, Other: "p6", Price: 1), new("", "stock", "p5", 0, Site: "s0", Good: "ale", Units: 1),
            new("", "shortage", "p5", 0, Site: "s0", Good: "ale"), new("", "satisfied", "p5", 0, Site: "s0", Good: "ale"), new("", "loan", "p3", 0, Other: "p1", Price: 5, Due: 9_999), new("", "deposit", "p3", 0, Other: "p1", Price: 5, Due: 9_999),
            new("", "equity", "p3", 0, Other: "p1", Price: 5, Due: 9_999), new("", "openFirm", "p3", 0, Site: "s0") { FirmId = "firm" }, new("", "addBranch", "p3", 0, Site: "s1") { FirmId = "firm" }, lease })
            note.Do(t with { EventId = "for-" + t.Kind, Reference = "job" });
        Require(!note.Has("job") && !note.Town.Book.HasEvent("job"), "A note doesn't take a name.");
        note.Do(new Trade("job", "tax", "p5", 0, Other: "p6", Price: 1));
        note.Town.Open(note.Town.Save());
    }

    /// <summary>Random towns that give new trades old names wherever that's allowed. They must always open, and answer the same when they were just opened.</summary>
    private static void RandomNames()
    {
        int used = 0, taken = 0, shares = 0;
        Parallel.ForEach(Enumerable.Range(0, 24), seed =>
        {
            var (running, opened) = (new Town($"names{seed}"), new Town($"names{seed}"));
            foreach (var town in new[] { running, opened })
            {
                Settle(town.Bank);
                town.Book.KeepState(new[] { 0, 5, 20, 100 }[seed % 4]);
            }
            var trader = new Trader(seed);
            var r = new Random(seed);
            var names = new List<string>();
            for (int step = 0; step < 900; step++)
                foreach (var next in trader.Next(running).Concat(step % 20 == 7 ? Estate(step, running.Book.Capture().State!.Tick, r) : []))
                {
                    var trade = next;
                    if (running.Book.DroppedCount > 0 && !next.EventId.StartsWith("old", StringComparison.Ordinal) && r.Next(2) == 0 && names[r.Next(names.Count)] is var name && !running.Book.TryGetTrade(name, out _)) trade = next with { EventId = name };
                    string before = trade.EventId == next.EventId ? "" : running.Save();
                    string expected = running.Do(trade), got = opened.Do(trade);
                    Require(expected != "True" || before.Length == 0 || running.Book.DroppedCount == 0 || !Mentions(JsonNode.Parse(before), trade.EventId), $"names{seed}, step {step}: {trade} got a name that the book still uses.");
                    if (trade.Allocations != null && expected == "True") Interlocked.Add(ref shares, running.Book.View().Lots.Count(l => running.Book.TryGetTrade(l.Id, out var t) && t.Good != l.Good));
                    Require(expected == got, $"names{seed}, step {step}: {trade} is '{expected}', but '{got}' when it was just opened.");
                    if (expected.Contains("still has this ID", StringComparison.Ordinal)) Interlocked.Increment(ref taken);
                    if (expected != "True") continue;
                    names.Add(trade.EventId);
                    if (trade.EventId != next.EventId) Interlocked.Increment(ref used);
                    else if (step % 10 != 9) continue;
                    try { opened.Open(opened.Save()); }
                    catch (InvalidDataException e) { throw new InvalidOperationException($"names{seed}, step {step}: the book doesn't open after {trade}.", e); }
                }
            Require(running.Save() == opened.Save() && running.SaveBank() == opened.SaveBank(), $"names{seed}: a running world and a reopened one save differently.");
        });
        Require(used > 1_000 && taken > 100 && shares > 0, $"Setup: {used} names were used again, {taken} were still taken, and {shares} shares have the name of a trade.");
    }

    // Somebody dies who has nothing but goods. Others trade under the names that the heirs' shares get.
    private static Trade[] Estate(int step, long tick, Random r)
    {
        string wood = $"old{step}";
        Trade Named(int heir) => r.Next(3) switch
        {
            0 => new($"{wood}/h{heir}", "shortage", "p6", tick, Site: "s0", Good: "salt"),
            1 => new($"{wood}/h{heir}", "wage", "p6", tick, Other: "p5", Price: 1),
            _ => new($"{wood}/h{heir}", "stock", "p6", tick, Site: "s1", Good: "salt", Units: 2)
        };
        return [new(wood, "stock", "gran", tick, Site: "s0", Good: "wheat", Units: 12), Named(0), Named(1), new($"{wood}/will", "inherit", "gran", tick) { Allocations = [new("p1", 6_000), new("p2", 4_000)] }];
    }

    // Whether a book says a name anywhere, except where a host notes what it wants.
    private static bool Mentions(JsonNode? node, string name) => node switch
    {
        JsonArray rows => rows.Any(row => Mentions(row, name)),
        JsonObject row => row.Any(v => v.Key == name || !(v.Key == "reference" && Notes.Contains((string?)row["kind"])) && Mentions(v.Value, name)),
        JsonValue v => v.GetValueKind() == System.Text.Json.JsonValueKind.String && (string?)v == name,
        _ => false
    };
    private static readonly string?[] Notes = ["stock", "loan", "deposit", "equity", "wage", "tax", "shortage", "satisfied", "openFirm", "addBranch", "grantLease"];

    /// <summary>When it's time to drop trades but every one is needed, the book has to stay what they made it.</summary>
    private static void NothingToDrop()
    {
        var s = new Stall();
        s.Do(new Trade("lease", "grantLease", "p2", 0, Other: "p4", Site: "s0", Due: 9_999) { Lease = new(1, 5_000) },
            new("wood", "stock", "p1", 0, Site: "s0", Good: "wood", Units: 50), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1));
        s.At++;
        s.Do(new Trade("planks", "produce", "p1", 0, "wood", "p5", Good: "planks", Units: 1, Wage: 1, Tool: "saw"));
        s = new Stall();
        s.Do(new Trade("wood", "stock", "p1", 0, Site: "s0", Good: "wood", Units: 50), new Trade("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1));
        s.Do(new Trade("planks", "produce", "p1", 0, "wood", "p5", Good: "planks", Units: 1, Wage: 1, Tool: "saw"));
        Require(s.Town.Book.DroppedCount == 0, "Setup: nothing is gone yet.");
        for (int n = 0; n < 60; n++)
        {
            s.At++;
            // A standing loan is needed, and so is nearly everything else here. So the first times nothing goes.
            s.Town.Open(s.Town.Save());
            s.Do(new Trade($"loan{n}", "loan", "p3", 0, Other: "p1", Price: 1, Due: 9_999));
        }
        s = new Stall();
        for (int n = 0; n < 60; n++)
        {
            s.At++;
            s.Do(new Trade($"loan{n}", "loan", "p3", 0, Other: "p1", Price: 1, Due: 9_999));
            s.Town.Open(s.Town.Save());
        }
        Require(s.Town.Book.DroppedCount == 0, "Loans that aren't paid back stay.");
    }

    /// <summary>Goods can't be more than their trade says, or something else, or somewhere else, as long as that trade is there.</summary>
    private static void GoodsFitTheirTrade()
    {
        var s = new Stall(100);
        s.Round();
        s.Round();
        s.Do(new("wood", "stock", "p1", 0, Site: "s0", Good: "wood", Units: 50), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1), new("gift", "give", "p1", 0, "wood", "p3", Units: 7),
            new("planks", "produce", "p1", 0, "wood", "p5", Good: "planks", Units: 9, Wage: 1, Tool: "saw", Waste: 2), new("sale", "offer", "p1", 0, "wood", Units: 30, Price: 1),
            new("clay", "stock", "p5", 0, Site: "s0", Good: "clay", Units: 6), new("loam", "stock", "p5", 0, Site: "s0", Good: "clay", Units: 6), new("sand", "stock", "p5", 0, Site: "s0", Good: "sand", Units: 1),
            new("kiln", "stock", "p5", 0, Site: "s0", Good: "kiln", Units: 1), new("oven", "stock", "p4", 0, Site: "s0", Good: "kiln", Units: 1), new("dough", "stock", "p4", 0, Site: "s0", Good: "clay", Units: 6),
            new("order", "buy", "p2", 0, "sale", "p6", "s1", "wood", 5, 1, 1, 9_999), new("never", "buy", "p2", 0, "sale", "p4", "s1", "wood", 3, 1, 1, 9_999), new("up", "pickup", "p6", 0, "order", Site: "s0"));
        s.At++;
        s.Do(new Trade("on", "move", "p6", 0, "order", Site: "s1"));
        s.At++;
        s.Do(new Trade("there", "deliver", "p6", 0, "order", Units: 4), new("off", "cancel", "p2", 0, "never"));
        // What is added to a process makes one more.
        void Fire(string name, string who, string what, string kiln, string? added)
        {
            Lot Now(string id) => s.Town.Book.View().Lots.Single(l => l.Id == id);
            var t = new Trade(name, "produce", who, s.At, what, Site: "s0", Good: "pot", Units: 6, Tool: kiln, Waste: 1) { Conversion = new("fire", Now(what), Now(kiln), added == null ? null : Now(added)) };
            s.Do(t with { Proof = s.Town.Book.ConversionProof(t) });
        }
        Fire("pots", "p5", "clay", "kiln", "sand");
        Fire("bricks", "p4", "dough", "oven", null);
        Require(s.Town.Book.DroppedCount > 0, "Setup: some trades must be gone.");
        var save = JsonNode.Parse(s.Town.Save())!;
        string bank = s.Town.SaveBank();
        string? Opens(Action<JsonNode> edit)
        {
            var changed = save.DeepClone();
            edit(changed["state"]!["lots"]!);
            var sample = new Sample("stall", s.Town.Save(), bank);
            return Try(sample, Sealed(sample, changed.AsObject()) ?? sample.Book);
        }
        Require(Opens(_ => { }) == null, $"Setup: it must open unchanged. {Opens(_ => { })}");
        JsonNode Lot(JsonNode lots, string id) => lots.AsArray().Single(l => (string?)l!["id"] == id)!;
        foreach (var (lot, units, good, site) in new[] { ("wood", 50, true, true), ("gift", 7, false, false), ("planks", 7, true, false), ("pots", 6, true, false), ("bricks", 5, true, false), ("there", 4, true, true), ("off", 3, true, false) })
        {
            Require(Opens(l => Lot(l, lot)["units"] = units) == null, $"{lot}: {units} units are what the trade says.");
            Require(Opens(l => Lot(l, lot)["units"] = units + 1) != null, $"{lot}: {units + 1} units are more than the trade says.");
            Require(!good || Opens(l => Lot(l, lot)["good"] = "gold") != null, $"{lot} can't turn to gold.");
            Require(!site || Opens(l => Lot(l, lot)["site"] = "s7") != null, $"{lot} can't be somewhere else.");
            if (lot != "wood") Require((Opens(l => Lot(l, lot)["holder"] = "p7") == null) == (lot == "off"), $"{lot}: who can hold somebody else's goods?");
        }
        Require(Opens(l => Lot(l, "gift")["id"] = "sale") != null, "An offer makes no goods.");
    }

    /// <summary>Once payments are gone, the balances can't be worked out any more. A save without them must not open with others.</summary>
    private static void BalancesAreThere(string root)
    {
        string slot = Path.Combine(root, "balances.sim");
        var manifest = new HostManifest(1, "balances", ["actorIds", "accountIds", "openingBalances"], ["identity", "economy", "commerce"]) { CheckpointEncoding = "br2", Compaction = new CompactionPolicy { RetainTrades = 5 } };
        using (var game = EngineSession.Connect(manifest, slot))
        {
            foreach (string who in new[] { "hein", "mara" })
            {
                game.BindActor(new(who, who, "person"));
                game.OpenAccount(new(who, "coin", 500));
            }
            for (int day = 0; day < 40; day++) game.Trade(new($"rent{day}", "wage", "mara", day, Other: "hein", Price: 1));
            game.Save();
        }
        JsonObject Compacted(JsonObject save) => save["economy"]!["compacted"]!.AsObject();
        Require(Compacted(SaveEdits.Read(slot))["current"] != null, "Setup: payments must be gone.");
        SaveEdits.Refuse(manifest, slot, "Invalid ledger epoch", save => Compacted(save).Remove("current"));
        SaveEdits.Refuse(manifest, slot, "Invalid ledger epoch", save => Compacted(save)["current"] = null);
        SaveEdits.Refuse(manifest, slot, "Invalid checkpoint content", save => Compacted(save)["current"]!["held"] = null);
        SaveEdits.Refuse(manifest, slot, "Invalid checkpoint content", save => Compacted(save)["current"]!["balances"] = null);
        SaveEdits.Refuse(manifest, slot, "Invalid ledger epoch", save => Compacted(save)["anchoredBalances"] = Compacted(save)["current"]!["balances"]!.DeepClone());
        SaveEdits.Refuse(manifest, slot, "A saved trade or payment is empty.", save => save["economy"]!["transfers"]![0] = null);
        SaveEdits.Refuse(manifest, slot, "A saved trade or payment is empty.", save => save["commerce"]!["events"]![0] = null);
    }
}
