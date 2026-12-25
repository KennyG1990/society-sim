#nullable enable
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static partial class SavedTradeStateContract
{
    private const string StillUsed = "Something from an earlier trade still has this ID.";

    /// <summary>A small book that forgets as much as it may. Time passes with payments that nobody needs.</summary>
    private sealed class Stall
    {
        internal readonly Town Town = new("stall");
        internal long At = 1;
        private int filler;

        internal Stall(int keep = 0)
        {
            Settle(Town.Bank);
            Town.Book.KeepState(keep);
        }

        internal void Do(params Trade[] trades)
        {
            foreach (var t in trades) Require(Town.Do(t with { Tick = At }) == "True", $"Setup: {t} is {Town.Do(t with { Tick = At })}.");
        }

        internal void Refused(Trade t, string reason)
        {
            string got = Town.Do(t);
            Require(got.Contains(reason, StringComparison.Ordinal), $"{t} should be refused with '{reason}', got '{got}'.");
        }

        /// <summary>Long enough for two rounds of dropping. Then the book is saved and opened.</summary>
        internal void Wait()
        {
            Round();
            Round();
            Town.Open(Town.Save());
        }

        internal void Round()
        {
            At++;
            for (int i = 0; i < 40; i++) Do(new Trade($"pay{filler++}", "wage", "p5", 0, Other: "p6", Price: 1), new Trade($"back{filler}", "wage", "p6", 0, Other: "p5", Price: 1));
            At++;
            Do(new Trade($"tick{filler}", "tax", "p6", 0, Other: "p5", Price: 1));
        }

        internal bool Has(string id) => Town.Book.TryGetTrade(id, out _);

        internal void Kept(string why, params string[] ids)
        {
            Wait();
            foreach (string id in ids) Require(Has(id), $"{why}, so {id} has to stay.");
        }

        internal void Gone(params string[] ids)
        {
            Wait();
            foreach (string id in ids) Require(!Has(id), $"Nothing needs {id} any more, and it's still there.");
        }
    }

    private static void WhatStays()
    {
        var s = new Stall();
        // Goods don't need the trade they came from.
        s.Do(new("wheat", "stock", "p1", 0, Site: "s0", Good: "wheat", Units: 90), new("salt", "stock", "p2", 0, Site: "s0", Good: "salt", Units: 9),
            new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1), new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 60));
        s.Gone("wheat", "salt", "saw");
        Require(s.Town.Book.View().Lots.Length == 4, "Dropping trades must not drop goods.");

        // An agreement stays until it's repaid. Its first instalment doesn't.
        s.Do(new("loan", "loan", "p3", 0, Other: "p1", Price: 20, Due: 999), new("part", "repay", "p1", 0, "loan", Price: 5));
        s.Kept("Something is owed", "loan");
        Require(!s.Has("part"), "An instalment stayed.");
        s.At++;
        s.Do(new Trade("rest", "repay", "p1", 0, "loan", Price: 15));
        Require(s.Town.Book.View().Agreements.Single() is { Id: "loan", Balance: 0 }, "A host must still be able to read what just ended.");
        s.Gone("loan", "rest");
        Require(s.Town.Book.View().Agreements.Length == 0, "A repaid agreement goes with its trade.");

        // A settlement tells what everybody got, until the clock has moved on again.
        s.Do(new Trade("debt", "deposit", "p3", 0, Other: "p0", Price: 10, Due: s.At + 1));
        s.Do(new Trade("spent", "wage", "p0", 0, Other: "p3", Price: s.Town.Bank.Balance("p0").Amount - 4));
        s.Kept("Something is owed", "debt");
        s.At++;
        var claim = new SettlementRequest("court", "p0", s.At, "equal", "judge");
        s.Do(new Trade("court", "settleDebts", "p0", 0) { Settlement = new("equal", "judge", s.Town.Book.Preview(claim, s.Town.Bank).Token) });
        Require(s.Town.Book.View().Agreements.Single().Settlement is { EventId: "court", Paid: 4, Loss: 6 }, "A host must be able to read a settlement.");
        s.Gone("debt", "court");
        s.Refused(new Trade("court2", "settleDebts", "p0", s.At) { Settlement = new("equal", "judge", "x") }, "Invalid terms");
        Require(s.Town.Bank.TradePaymentCount > 0 && !s.Town.SaveBank().Contains("settlement\"", StringComparison.Ordinal), "The receipt of a dropped settlement stayed.");

        // An offer, and what a delivery on the way was bought from.
        s.Do(new Trade("sale", "offer", "p2", 0, "salt", Units: 4, Price: 2));
        s.Kept("It's still on offer", "sale");
        s.Do(new("order", "buy", "p4", 0, "sale", "p6", "s0", "salt", 4, 2, 1, 999), new("fetch", "pickup", "p6", 0, "order", Site: "s0"));
        s.Kept("The order isn't delivered", "order", "sale");
        Require(!s.Has("fetch"), "A step of the way stayed.");
        s.Do(new Trade("half", "deliver", "p6", 0, "order", Units: 2));
        s.Kept("Half is still to come", "order", "sale");
        s.At++;
        s.Do(new Trade("done", "deliver", "p6", 0, "order", Units: 2));
        s.Gone("order", "sale", "half", "done");
        Require(s.Town.Bank.HeldForOrder("order") == null && s.Town.Book.View().Held == 0, "Nothing is held any more.");
        s.Do(new Trade("sale2", "offer", "p2", 0, "salt", Units: 4, Price: 2), new Trade("off", "close", "p2", 0, "sale2"));
        s.Gone("sale2", "off");

        // Reports: the newest of each person stands for the shortage. A standing offer waits for buyers.
        s.Do(new Trade("need1", "shortage", "p3", 0, Site: "s0", Good: "wheat"));
        s.At++;
        s.Do(new("need2", "shortage", "p3", 0, Site: "s0", Good: "wheat"), new("need3", "shortage", "p4", 0, Site: "s0", Good: "wheat"),
            new Trade("policy", "supplyPolicy", "p1", 0, "wheat", Units: 5, Price: 9) { UnitCost = 2 }, new("full3", "satisfied", "p3", 0, Site: "s0", Good: "wheat"), new("need4", "shortage", "p3", 0, Site: "s0", Good: "wheat"));
        s.Kept("The shortage is open", "need3", "need4", "policy");
        Require(!s.Has("need1") && !s.Has("need2"), "Older reports of the same shortage stayed.");
        Require(s.Town.Book.HasOpenShortage("need4") && !s.Town.Book.HasOpenShortage("need2"), "The newest report stands for the shortage.");
        s.Do(new Trade("full4", "satisfied", "p4", 0, Site: "s0", Good: "wheat"));
        Require(s.Town.Book.View().Offers.Length == 0, "Setup: with one buyer there's no offer.");
        s.Kept("It offers again when there are buyers", "policy", "need4");
        Require(!s.Has("need3"), "A satisfied report stayed.");
        s.Do(new Trade("need5", "shortage", "p4", 0, Site: "s0", Good: "wheat"));
        Require(s.Town.Book.View().Offers.Single().Id == "policy", "The standing offer must come back.");
        // Delivered from a standing offer, a shortage is over. The delivery finds that out from the policy.
        s.Do(new Trade("bread", "buy", "p4", 0, null, "p6", "s0", "wheat", 5, 9, 0, 999), new Trade("up", "pickup", "p6", 0, "bread", Site: "s0"));
        s.Kept("The order isn't delivered", "bread", "policy");
        s.Do(new Trade("there", "deliver", "p6", 0, "bread", Units: 5));
        s.Gone("bread", "policy", "need5");
        Require(!s.Town.Book.HasOpenShortage("need5"), "The delivery must end the shortage.");
        s.Do(new Trade("full5", "satisfied", "p3", 0, Site: "s0", Good: "wheat"));

        // A mandate and an offer to carry.
        s.Do(new Trade("plan", "procure", "p4", 0, Site: "s1", Good: "salt", Units: 2, Price: 5, Wage: 2, Due: 9_999),
            new Trade("haul", "freightBid", "p6", 0, Site: "s0", Good: "salt", Units: 9, Wage: 1, Due: 9_999) { Destination = "s1", Transit = 1 });
        s.Kept("It's still wanted", "plan", "haul");
        s.Do(new Trade("salt2", "offer", "p2", 0, "salt", Units: 3, Price: 3), new Trade("found", "source", "p4", 0, "plan"));
        s.Kept("The order isn't delivered", "plan", "found", "salt2");
        s.Do(new Trade("up2", "pickup", "p6", 0, "found", Site: "s0"));
        s.At++;
        s.Do(new Trade("on", "move", "p6", 0, "found", Site: "s1"));
        s.At++;
        s.Do(new Trade("there2", "deliver", "p6", 0, "found", Units: 2));
        Require(s.Town.Book.View().Procurement!.Single().State == "fulfilled", "A host must be able to read that a mandate is fulfilled.");
        s.Gone("plan", "found", "there2");
        Require(s.Town.Book.View().Procurement == null, "A fulfilled mandate goes with its trade.");
        s.Do(new Trade("off2", "close", "p2", 0, "salt2"));
        s.Gone("haul", "salt2");

        // Rent
        s.Do(new Trade("firm", "openFirm", "p4", 0, Site: "s0") { FirmId = "bakery" },
            new Trade("lease", "grantLease", "p2", 0, Other: "p4", Site: "s0", Due: 9_999) { Lease = new(1, 500, FirmId: "bakery") });
        s.Kept("Somebody rents it", "lease");
        Require(s.Town.Book.View().Firms!.Single() is { FirmId: "bakery", LeaseIds: ["lease"] } && !s.Has("firm"), "A firm doesn't need the trade that founded it.");
        s.Do(new Trade("out", "endLease", "p2", 0, "lease"));
        s.Gone("lease", "out");
        Require(s.Town.Book.View() is { Leases: null, Firms: [{ LeaseIds: [] }] }, "An ended lease goes with its trade.");

        // Other modules look these up. Nothing else does.
        s.Do(new("m", "marketLot", "p1", 0, "wheat", "p2", Units: 1), new("c", "contestLot", "p1", 0, "wheat", "p2", Units: 1),
            new("crew", "crewCommit", "p1", 0, "wheat", "stage", "s0", "wheat", 2, Tool: "bridge"), new("used", "crewConsume", "p1", 0, "crew", "stage", "s0", "wheat", 2, Tool: "bridge"),
            new("crew2", "crewCommit", "p1", 0, "wheat", "stage", "s0", "wheat", 2, Tool: "bridge"), new("refund", "crewRefund", "p1", 0, "crew2", "stage", "s0", "wheat", 2, Tool: "bridge"),
            new("lend", "apprenticeLoan", "p1", 0, "saw", "p2", "s0", Tool: "contract"), new("home", "apprenticeReturn", "p1", 0, "saw", "p2", "s0", Tool: "contract"),
            new("load", "caravanLoad", "p1", 0, "wheat", "far", "s0", "wheat", 3, Tool: "caravan"), new("lost", "caravanLoss", "p1", 0, "load", null, "s0", "wheat", 1, Tool: "caravan"),
            new("sold", "caravanDeliver", "p1", 0, "load", null, "far", "wheat", 2, Tool: "caravan"), new("load2", "caravanLoad", "p1", 0, "wheat", "far", "s0", "wheat", 3, Tool: "caravan"),
            new("back", "caravanReturn", "p1", 0, "load2", null, "s0", "wheat", 3, Tool: "caravan"), new("heir", "inherit", "p2", 0, Other: "p3"),
            new("out2", "exportWorkday", "p1", 0, "wheat", Site: "s0", Good: "wheat", Units: 1), new("gift", "give", "p1", 0, "wheat", "p3", Units: 1));
        s.Kept("Another module checks its records against it", "m", "c", "crew", "used", "crew2", "refund", "lend", "home", "load", "lost", "sold", "load2", "back", "heir");
        Require(!s.Has("out2") && !s.Has("gift"), "Only those are kept for other modules.");
    }

    private static void Workshops()
    {
        var s = new Stall();
        s.Do(new("flour", "stock", "p1", 0, Site: "s0", Good: "flour", Units: 60), new("saw", "stock", "p1", 0, Site: "s0", Good: "saw", Units: 1),
            new Trade("shop", "workshop", "p1", 0, "flour", Site: "s0", Good: "bread", Units: 40, Price: 9, Wage: 2, Due: 9_999, Tool: "saw") { UnitCost = 1 },
            new Trade("apply", "applyWork", "p2", 0, Site: "s0", Good: "bread", Units: 5, Wage: 1, Due: 9_999), new("n1", "shortage", "p3", 0, Site: "s0", Good: "bread"), new("n2", "shortage", "p4", 0, Site: "s0", Good: "bread"));
        s.Kept("It's open", "shop", "apply");
        Trade batch = s.Town.Book.Plan(new("batch", s.At, "s0", "bread"), s.Town.Bank, null, _ => true, _ => true, (p, _) => (p.Waste, null)).Batch!;
        s.Do(batch);
        s.Do(new Trade("shut", "shutWorkshop", "p1", 0, "shop"), new Trade("leave", "withdrawWork", "p2", 0, "apply"));
        // What it made can still be sold for its account.
        s.Kept("Its goods aren't sold", "shop");
        Require(!s.Has("batch") && !s.Has("apply") && s.Town.Book.View().Workshops!.Single() is { Closed: true, Revenue: 0 }, "The batch and the application can go.");
        s.Do(new("last", "offer", "p1", 0, "batch", Units: batch.Units, Price: 9), new("bought", "buy", "p3", 0, "last", "p6", "s0", "bread", batch.Units, 9, 0, 999), new("up", "pickup", "p6", 0, "bought", Site: "s0"));
        s.Kept("Its goods are on the way", "shop");
        s.At++;
        s.Do(new Trade("there", "deliver", "p6", 0, "bought", Units: batch.Units));
        Require(s.Town.Book.View().Workshops!.Single().Revenue == 9 * batch.Units, "A closed workshop must still earn from what it made.");
        s.Gone("shop", "bought", "there");
        Require(s.Town.Book.View().Workshops == null, "A closed workshop goes once its goods are sold.");
        // The saw remembers nothing of a workshop that is gone.
        s.Do(new Trade("shop", "workshop", "p1", 0, "flour", Site: "s0", Good: "bread", Units: 40, Price: 9, Wage: 2, Due: 9_999, Tool: "saw") { UnitCost = 1 });
        Require(s.Town.Book.View().Workshops!.Single() is { Closed: false, Produced: 0, Expenses: 0 }, "A new workshop with an old name starts anew.");
    }

    private static void Repeats()
    {
        var s = new Stall();
        s.Do(new Trade("bread", "stock", "p1", 0, Site: "s0", Good: "bread", Units: 5), new Trade("pay", "wage", "p1", 0, Other: "p2", Price: 7), new Trade("loan", "loan", "p3", 0, Other: "p1", Price: 20, Due: 999));
        long then = s.At;
        long had = s.Town.Bank.Balance("p1").Amount;
        s.Gone("bread", "pay");
        long now = s.At;
        // Its time is over, so it can't happen twice.
        s.Refused(new("pay", "wage", "p1", then, Other: "p2", Price: 7), "Invalid terms");
        Require(s.Town.Do(new("loan", "loan", "p3", then, Other: "p1", Price: 20, Due: 999)) == "False", "A repeat of a trade that's still there is recognized.");
        Require(s.Town.Bank.Balance("p1").Amount == had, "A repeat paid again.");
        s.Refused(new("bread", "stock", "p2", now, Site: "s1", Good: "salt", Units: 1), StillUsed);
        s.Refused(new("bread", "loan", "p3", now, Other: "p2", Price: 1, Due: now + 9), StillUsed);
        s.Do(new Trade("eaten", "consume", "p1", 0, "bread", Units: 5), new Trade("pay", "wage", "p1", 0, Other: "p2", Price: 7));
        // As long as the book says who ate the bread, nothing else is called that.
        s.Refused(new("bread", "stock", "p2", now, Site: "s1", Good: "salt", Units: 1), StillUsed);
        s.Gone("eaten");
        s.Do(new Trade("bread", "stock", "p2", 0, Site: "s1", Good: "salt", Units: 1));
        Require(s.Town.Bank.Balance("p1").Amount == had - 7, "A name that is free again must work.");
        s.Town.Open(s.Town.Save());

        // A carrier who never set out has no work to show for it, but was booked.
        s.Do(new("ale", "stock", "p1", 0, Site: "s0", Good: "ale", Units: 5), new("sale", "offer", "p1", 0, "ale", Units: 5, Price: 1),
            new("order", "buy", "p2", 0, "sale", "p4", "s1", "ale", 1, 1, 1, 999), new("never", "cancel", "p2", 0, "order"));
        s.Gone("order", "never");
        Require(s.Town.Book.HasScheduleHistory("p4") && !s.Town.Book.HasScheduleHistory("p5"), "The book forgot who was booked.");
        var image = s.Town.Book.Capture();
        Require(image.State!.Carriers!.SequenceEqual(["p4"]), "The save must name who was booked and never worked, and nobody else.");
        Require(Commerce.Worked(image, "p4") && !Commerce.Worked(image, "p5") && !Commerce.Worked(null, "p4"), "The save forgot who was booked.");

        // A newest trade that's old stays, however many there are of the current tick.
        var ten = new Stall(10);
        for (int i = 0; i < 200; i++)
        {
            ten.At = i + 1;
            ten.Do(new Trade($"t{i}", "wage", "p5", 0, Other: "p6", Price: 1), new Trade($"u{i}", "wage", "p6", 0, Other: "p5", Price: 1));
            for (int back = Math.Max(0, i - 5); back <= i; back++) Require(ten.Has($"t{back}") && ten.Has($"u{back}"), $"Trade {back} of {i} went, and it's one of the newest ten.");
        }
        Require(!ten.Has("t170") || !ten.Has("t150"), "Old trades stayed.");
        int left = ten.Town.Book.Capture().Events.Length;
        Require(left is >= 10 and <= 40, $"{left} trades are left of 400.");
        // Without the setting nothing more goes. What's gone stays gone.
        ten.Town.Book.KeepState(null);
        long before = ten.Town.Book.DroppedCount;
        for (int i = 200; i < 260; i++) { ten.At = i + 1; ten.Do(new Trade($"t{i}", "wage", "p5", 0, Other: "p6", Price: 1), new Trade($"u{i}", "wage", "p6", 0, Other: "p5", Price: 1)); }
        Require(ten.Town.Book.DroppedCount == before && ten.Town.Book.Capture() is { State.Retain: null, Events.Length: var all } && all == left + 120, "Without the setting trades still go.");
        ten.Town.Open(ten.Town.Save());
        // A smaller number counts right away.
        ten.Town.Book.KeepState(0);
        ten.At++;
        ten.Do(new Trade("next", "tax", "p5", 0, Other: "p6", Price: 1));
        Require(ten.Town.Book.Capture().Events.Length == 1, "With 0 only the trades of this tick stay.");
    }

    /// <summary>The save, the memory and the time per trade stop growing.</summary>
    private static void StopsGrowing()
    {
        var s = new Stall(100);
        var sizes = new List<int>();
        var times = new List<double>();
        int n = 0;
        s.Do(new Trade("grain", "stock", "p1", 0, Site: "s0", Good: "wheat", Units: 1_000_000_000));
        for (int part = 0; part < 4; part++)
        {
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 6_000; i++)
            {
                s.At++;
                string id = $"{n++}";
                s.Do(new($"o{id}", "offer", "p1", 0, "grain", Units: 1, Price: 1), new($"b{id}", "buy", "p2", 0, $"o{id}", "p3", "s0", "wheat", 1, 1, 1, s.At + 9), new($"p{id}", "pickup", "p3", 0, $"b{id}", Site: "s0"),
                    new($"d{id}", "deliver", "p3", 0, $"b{id}", Units: 1), new($"e{id}", "consume", "p2", 0, $"d{id}", Units: 1), new($"l{id}", "loan", "p1", 0, Other: "p2", Price: 1, Due: s.At + 9),
                    new($"r{id}", "repay", "p2", 0, $"l{id}", Price: 1), new($"w{id}", "wage", "p3", 0, Other: "p2", Price: 1), new($"t{id}", "tax", "p1", 0, Other: "p2", Price: 1));
            }
            times.Add(clock.Elapsed.TotalMilliseconds);
            string book = s.Town.Save(), bank = s.Town.SaveBank();
            sizes.Add(book.Length + bank.Length);
            s.Town.Open(book, bank);
            Require(s.Town.Book.DroppedCount + s.Town.Book.Capture().Events.Length == 1 + 54_000L * (part + 1), "Every trade counts, also those that are gone.");
        }
        Require(sizes[3] < sizes[0] * 1.1 && sizes[3] < 200_000, $"The save grows: {string.Join(", ", sizes)} characters.");
        Require(times[3] < times[0] * 3 + 200, $"Trading gets slower: {string.Join(", ", times.Select(t => (int)t))} ms.");
    }

    /// <summary>Days go by. People pay each other, and the host moves money, too.</summary>
    private static void Days(EngineSession game, int from, int to)
    {
        for (int day = from; day < to; day++)
        {
            Require(game.Trade(new($"rent{day}", "wage", "mara", day, Other: "hein", Price: 3)) && game.Trade(new($"back{day}", "tax", "hein", day, Other: "mara", Price: 1)), $"Setup: day {day}.");
            Require(game.Transfer(new($"gift{day}", "hein", "mara", 1)), $"Setup: gift {day}.");
        }
    }

    private static HostManifest Forgetful(int? transfers = null) => Manifest(0) with { Compaction = new CompactionPolicy(RetainTransfers: transfers ?? 5) { RetainTrades = 0 } };

    private static void OldTradesInAGame(string root)
    {
        string slot = Path.Combine(root, "days.sim"), all = Path.Combine(root, "all-days.sim");
        string shown;
        using (var game = Village(null, all))
        {
            Days(game, 4, 200);
            shown = Money(game);
        }
        using (var game = VillageOf(Forgetful(), slot))
        {
            Days(game, 4, 100);
            Require(Money(game) != shown, "Setup: every day changes how much they have.");
            Require(game.ReadStats().Epoch is { FoldedTrades: > 150, Sequence: 0 }, $"A host must see that trades go before the first save, not {game.ReadStats().Epoch}.");
            game.Save();
            Days(game, 100, 200);
            Require(Money(game) == shown, "Without old trades the money is different.");
            game.Save();
            Require(game.ReadStats().Epoch is { FoldedTrades: > 370 } epoch && epoch.FoldedTrades == Dropped(slot), "The number of dropped trades is wrong.");
        }
        var save = Payload(slot);
        Require(save["commerce"]!["events"]!.AsArray().Count < 24, "Old trades are still in the save.");
        var ledger = save["economy"]!.AsObject();
        Require(ledger["transfers"]!.AsArray().Count(p => p!["port"] == null) == 5, "Of the host's own transfers the newest five stay.");
        Require(ledger["transfers"]!.AsArray().Count(p => (string?)p!["port"] == "trade") < 24, "Payments of old trades are still in the save.");
        Require((int)ledger["compacted"]!["foldedTransfers"]! == (int)save["epoch"]!["foldedTransfers"]! && (int)ledger["compacted"]!["foldedTransfers"]! > 191 + 370, "Every payment that is gone counts.");
        using (var game = EngineSession.Connect(Forgetful(), slot))
        {
            Require(Money(game) == shown && game.ReadStats().Epoch?.FoldedTrades == Dropped(slot), "It opens as something else.");
            // The host's own transfers are recognized, however old.
            Require(!game.Transfer(new("gift9", "hein", "mara", 1)) && !game.Transfer(new("gift199", "hein", "mara", 1)), "A repeated transfer paid again.");
            try { game.Transfer(new("gift9", "hein", "mara", 2)); Require(false, "A changed transfer was accepted."); }
            catch (InvalidOperationException) { }
        }
    }

    private static string Money(EngineSession game) => JsonSerializer.Serialize(new { lots = game.ReadTrade().Lots.OrderBy(l => l.Id, StringComparer.Ordinal), game.ReadTrade().Orders, game.ReadTrade().Held, game.ReadTrade().Agreements,
        money = new[] { "olga", "hein", "mara", "cato" }.Select(w => game.Balance(w)) }, EngineSession.Json);

    private static long Dropped(string slot) => Payload(slot) is var save ? (long)save["commerce"]!["state"]!["trades"]! - save["commerce"]!["events"]!.AsArray().Count : 0;

    /// <summary>Saves whose money, held funds or counts were tampered with.</summary>
    private static void DamagedLedgers(string root)
    {
        string slot = Path.Combine(root, "ledger.sim");
        var manifest = Forgetful();
        using (var game = VillageOf(manifest, slot))
        {
            game.OpenAccount(new("vault", "gold", 5));
            Days(game, 4, 60);
            game.Save();
        }
        static JsonObject Kept(JsonObject save) => save["economy"]!["compacted"]!.AsObject();
        static JsonObject Balance(JsonObject save, string who) => Kept(save)["current"]!["balances"]!.AsArray().Single(b => (string?)b!["account"] == who)!.AsObject();
        static JsonObject Payment(JsonObject save, Func<JsonNode, bool> which) => save["economy"]!["transfers"]!.AsArray().First(p => which(p!))!.AsObject();
        static void More(JsonObject row, string field, long by) => row[field] = (long)row[field]! + by;
        Require(Payload(slot) is var fine && Kept(fine)["current"]!["held"]!.AsArray().Single()!["funds"] is { } held && (long)held == 14, "Setup: the order holds 14.");
        SaveEdits.Open(manifest, slot, save =>
        {
            save["economy"]!["compacted"]!["foldedTransfers"] = int.MaxValue - 3;
            save["epoch"]!["foldedTransfers"] = int.MaxValue - 3;
        }, game =>
        {
            // Such a count stops at the end instead of turning negative.
            Days(game, 60, 100);
            game.Save();
            Require(game.ReadStats().Epoch?.FoldedTransfers == int.MaxValue, "The count of payments went over the edge.");
        });
        (string Name, string Reason, Action<JsonObject> Edit)[] edits =
        [
            ("money from nowhere", "conservation", s => More(Balance(s, "olga"), "amount", 1)),
            ("money that went missing", "conservation", s => More(Balance(s, "olga"), "amount", -1)),
            ("debt", "anchored balance", s => { More(Balance(s, "mara"), "amount", (long)Balance(s, "olga")["amount"]! + 1); Balance(s, "olga")["amount"] = -1; }),
            ("an account without a balance", "epoch compaction metadata", s => Kept(s)["current"]!["balances"]!.AsArray().RemoveAt(0)),
            ("held funds that are only claimed", "conservation", s => More(Kept(s)["current"]!["held"]![0]!.AsObject(), "funds", 1)),
            ("more held than the order costs", "Escrow mismatch", s => { More(Kept(s)["current"]!["held"]![0]!.AsObject(), "funds", 1); More(Balance(s, "olga"), "amount", -1); }),
            ("nothing held for the order", "Escrow mismatch", s => { Kept(s)["current"]!["held"]!.AsArray().Clear(); More(Balance(s, "hein"), "amount", 14); }),
            ("less than nothing held", "held funds", s => { Kept(s)["current"]!["held"]![0]!["funds"] = -1; More(Balance(s, "olga"), "amount", 15); }),
            ("funds held for nobody", "held funds", s => Kept(s)["current"]!["held"]![0]!["buyer"] = "nobody"),
            ("funds held twice", "held funds", s => Kept(s)["current"]!["held"]!.AsArray().Add(Kept(s)["current"]!["held"]![0]!.DeepClone())),
            ("a hole among the held funds", "A row is empty.", s => Kept(s)["current"]!["held"]!.AsArray().Add(null)),
            ("a payment to nobody", "Invalid payment", s => Payment(s, p => p["port"] == null)["to"] = "nobody"),
            ("a payment from nobody", "Invalid payment", s => Payment(s, p => p["port"] == null)["from"] = "nobody"),
            ("a payment of nothing", "Invalid payment", s => Payment(s, p => p["port"] == null)["amount"] = 0),
            ("a payment in another currency", "Invalid payment", s => Payment(s, p => p["port"] == null)["to"] = "vault"),
            ("a payment to oneself", "Invalid payment", s => Payment(s, p => p["port"] == null)["to"] = "hein"),
            ("a payment twice", "Duplicate transfer", s => s["economy"]!["transfers"]!.AsArray().Add(Payment(s, p => p["port"] == null).DeepClone())),
            ("an order without a hold", "Invalid payment", s => Payment(s, p => p["order"] != null).Remove("hold")),
            ("a hold without an order", "Invalid payment", s => Payment(s, p => (string?)p["port"] == "trade" && p["order"] == null)["hold"] = true),
            ("a host's order", "Invalid payment", s => { var p = Payment(s, p => p["order"] != null); p.Remove("port"); }),
            ("a payment as a settlement", "Inconsistent market payment order", s => Payment(s, p => p["port"] == null)["port"] = "settlement"),
            ("a payment without its trade", "Inconsistent market payment order", s =>
            {
                s["commerce"]!["events"]!.AsArray().RemoveAt(s["commerce"]!["events"]!.AsArray().Count - 1);
                More(s["commerce"]!["state"]!.AsObject(), "trades", -1);
            }),
            ("a trade without its payment", "Unmatched payment", s => s["economy"]!["transfers"]!.AsArray().Remove(s["economy"]!["transfers"]!.AsArray().Last(p => (string?)p!["port"] == "trade"))),
            ("another number of dropped trades", "br2 epoch metadata", s => More(s["epoch"]!.AsObject(), "foldedTrades", 1)),
            ("no number of dropped trades", "br2 epoch metadata", s => s["epoch"]!.AsObject().Remove("foldedTrades")),
            ("no dropped trades", "br2 epoch metadata", s => s["epoch"]!["foldedTrades"] = 0),
            ("fewer trades than there are", "br2 epoch metadata", s => { s["commerce"]!["state"]!["trades"] = 1; s["epoch"]!.AsObject().Remove("foldedTrades"); }),
            ("a negative setting", Terms, s => s["commerce"]!["state"]!["retain"] = -1),
            ("a negative batch", Terms, s => s["commerce"]!["state"]!["nextDrop"] = -1)
        ];
        var wrong = new List<string>();
        foreach (var (name, reason, edit) in edits)
        {
            try
            {
                SaveEdits.Refuse(manifest, slot, reason, edit);
            }
            catch (Exception e) { wrong.Add($"A ledger with {name}: {e.Message}"); }
        }
        Require(wrong.Count == 0, string.Join(" ", wrong));
    }

    /// <summary>An estate that isn't settled in the end must leave the ledger alone.</summary>
    private static void FailedEstate(string root)
    {
        string slot = Path.Combine(root, "failed-estate.sim");
        using (var game = Village(0, slot))
        {
            game.OpenAccount(new("fund", "coin", 0));
            game.RecordSocial(new("found", 4, "mara", "found", Subject: "guild"));
            foreach (string who in new[] { "olga", "hein" })
            {
                game.RecordSocial(new($"join-{who}", 4, who, "join", Subject: "guild"));
                game.RecordSocial(new($"vote-{who}", 4, who, "support", Subject: "guild", Other: "mara"));
            }
            game.Govern(new("charter", 4, "guild", "mara", "charter", Site: "town", Account: "fund"));
            game.Govern(new("help", 4, "guild", "mara", "volunteer"));
            game.Govern(new("child", 4, "guild", "mara", "dependent", Other: "hein"));
            game.Govern(new("will", 4, "guild", "olga", "nominate", Other: "hein"));
            game.Govern(new("grown", 4, "guild", "mara", "mature", Other: "hein"));
            game.Govern(new("yes", 4, "guild", "hein", "acceptEstate", Other: "olga", Reference: "will"));
            for (int i = 0; i < 40; i++) Require(game.Trade(new($"p{i}", "wage", "mara", 5, Other: "hein", Price: 1)), "Setup: a payment.");
            string before = Show(game);
            try
            {
                game.Govern(new("end", 9, "guild", "olga", "settleEstate", Other: "hein", Reference: "will", Amount: 499));
                Require(false, "Setup: with a wrong amount an estate must fail.");
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
            Require(Show(game) == before, "A refused estate changed something.");
            game.Save();
            using (var again = EngineSession.Connect(Manifest(0), Copy(slot, "-1"))) Require(Show(again) == before, "It opens as something else.");
            Require(game.Govern(new("end", 9, "guild", "olga", "settleEstate", Other: "hein", Reference: "will", Amount: 500)), "The estate wasn't settled.");
            long gone = game.ReadStats().Epoch!.FoldedTrades ?? 0;
            Require(game.Trade(new("next", "wage", "mara", 10, Other: "hein", Price: 1)), "Setup: a payment after the estate.");
            game.Save();
            Require(game.ReadStats().Epoch!.FoldedTrades >= gone + 40, $"The next trade must make up for it: {gone}, then {game.ReadStats().Epoch}.");
        }
        using (EngineSession.Connect(Manifest(0), slot)) { }
    }

    private static string Copy(string slot, string suffix)
    {
        File.Copy(slot, slot + suffix, true);
        return slot + suffix;
    }

    /// <summary>Who worked in a trade that is gone has still worked, also while commerce is switched off.</summary>
    private static void WhoWorked(string root)
    {
        string slot = Path.Combine(root, "worked.sim");
        var on = new HostManifest(1, "worked", ["actorIds", "accountIds", "openingBalances", "witnesses", "placeIds", "goodIds"], ["identity", "social", "economy", "commerce", "institutions", "workday"])
            { CheckpointEncoding = "br2", Compaction = new CompactionPolicy { RetainTrades = 0 } };
        var off = on with { Enable = [.. on.Enable.Where(m => m != "commerce")] };
        var roster = new WorkdaySetup([new("cato", "town", "cato")], [new("r", "town", "farm", "ore", "mara", 5, 1, 1, 1, 1)]);
        void Blocked(EngineSession game, string who, string why)
        {
            var theirs = roster with { Residents = [new(who, "town", who)] };
            try { game.SetUpWorkday(theirs); Require(false, $"{who} {why}, and still got another schedule."); }
            catch (ArgumentException e) { Require(e.Message.Contains("timeline", StringComparison.Ordinal), $"{who}: {e.Message}"); }
        }
        void Lesson(EngineSession game, string teacher, long at, bool busy)
        {
            try { game.Govern(new($"lesson{teacher}{at}", at, "guild", "mara", "instruct", Site: "town", Other: teacher, Reference: "hein", Service: "baking", Amount: 1)); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                Require(busy == e.Message.Contains("Reconcile other scheduled work", StringComparison.Ordinal), $"A lesson by {teacher} at {at}: {e.Message}");
                return;
            }
            Require(false, "Setup: nobody can teach here.");
        }
        using (var game = EngineSession.Connect(on, slot))
        {
            foreach (string who in new[] { "olga", "hein", "mara", "cato", "zita" })
            {
                game.BindActor(new(who, who, "person", Capabilities: ["paidWork", "witness"]));
                game.OpenAccount(new(who, "coin", 500));
            }
            Trade[] trades =
            [
                new("ale", "stock", "mara", 0, Site: "farm", Good: "ale", Units: 5), new("sale", "offer", "mara", 1, "ale", Units: 4, Price: 6),
                new("order", "buy", "hein", 1, "sale", "cato", "town", "ale", 2, 6, 1, 9), new("fetch", "pickup", "cato", 2, "order", Site: "farm"),
                new("never", "buy", "hein", 2, "sale", "olga", "town", "ale", 2, 6, 1, 9), new("no", "cancel", "hein", 2, "never")
            ];
            foreach (var trade in trades) Require(game.Trade(trade), $"Setup: {trade.EventId}.");
            for (int day = 3; day < 90; day++)
            {
                Require(game.Trade(new($"rent{day}", "wage", "mara", day, Other: "hein", Price: 1)), "Setup: rent.");
                if (day == 20) Require(game.Trade(new("late", "cancel", "hein", day, "order")), "Setup: the order came too late.");
            }
            Blocked(game, "cato", "carried goods");
            Blocked(game, "olga", "was booked");
            Lesson(game, "cato", 2, true);
            game.Configure(off);
            game.Save();
            string[] left = [.. Payload(slot)["commerce"]!["events"]!.AsArray().Select(e => (string)e!["input"]!["eventId"]!)];
            Require(!left.Contains("fetch") && !left.Contains("never"), "Setup: these trades are gone.");
        }
        using (var game = EngineSession.Connect(off, slot))
        {
            Blocked(game, "cato", "carried goods");
            Blocked(game, "olga", "was booked");
            Lesson(game, "cato", 2, true);
            Lesson(game, "cato", 3, false);
            Lesson(game, "olga", 2, false);
            game.SetUpWorkday(roster with { Residents = [new("zita", "town", "zita")] });
            game.Save();
        }
        // The same goes for a save that claims both.
        foreach (string list in new[] { "carriers", "lastWork" })
            SaveEdits.Refuse(off, slot, "Duplicate workday and commitment schedule", save =>
            {
                var state = save["commerce"]!["state"]!;
                if (list == "carriers") state[list]!.AsArray().Add("zita");
                else state[list]!["zita"] = 2;
            });
    }

    /// <summary>A shift can be reported late. Once trades are gone, the book can't tell whether somebody was free back then.</summary>
    private static void LateShifts(string root)
    {
        var all = new HostManifest(1, "shifts", ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"], ["identity", "economy", "commerce", "skills"]) { CheckpointEncoding = "br2" };
        foreach (int? keep in new int?[] { null, 0 })
        {
            string slot = Path.Combine(root, $"shifts-{keep}.sim");
            var on = all with { Compaction = new CompactionPolicy { RetainTrades = keep } };
            var off = on with { Enable = [.. on.Enable.Where(m => m != "commerce")] };
            int shift = 0;
            void Shift(EngineSession game, long at, string? refused)
            {
                string got = "";
                try { Require(game.CompleteApprenticeshipShift(new($"shift{shift++}", at, "learn", "town")), "Setup: a new shift."); }
                catch (ArgumentException e) { got = e.Message; }
                Require(refused == null ? got.Length == 0 : got.Contains(refused, StringComparison.Ordinal), $"With {keep?.ToString() ?? "every"} trades, a shift at {at} should be {refused ?? "fine"}, got '{got}'.");
            }
            const string Busy = "already occupies this tick", Unknown = "no longer keeps what this actor did";
            using (var game = EngineSession.Connect(on, slot))
            {
                foreach (string who in new[] { "mara", "hein", "cato", "zita" })
                {
                    game.BindActor(new(who, who, "person", Capabilities: ["paidWork"]));
                    game.OpenAccount(new(who, "coin", 500));
                }
                game.StartApprenticeship(new("start", 0, "learn", "cato", "zita", "carting", "town", 9));
                Require(game.Trade(new("ale", "stock", "mara", 0, Site: "farm", Good: "ale", Units: 9)) && game.Trade(new("sale", "offer", "mara", 0, "ale", Units: 9, Price: 6)), "Setup: ale.");
                for (int day = 1; day < 40; day++)
                {
                    Require(game.Trade(new($"rent{day}", "wage", "mara", day, Other: "hein", Price: 1)), "Setup: rent.");
                    if (day == 8) Shift(game, 8, null);
                    if (day is not (5 or 30)) continue;
                    Require(game.Trade(new($"order{day}", "buy", "hein", day, "sale", "cato", "town", "ale", 1, 6, 1, day + 5)) && game.Trade(new($"fetch{day}", "pickup", "cato", day, $"order{day}", Site: "farm")), "Setup: an order.");
                    Require(game.Trade(new($"move{day}", "move", "cato", day + 1, $"order{day}", Site: "town")) && game.Trade(new($"got{day}", "deliver", "cato", day + 2, $"order{day}", Units: 1)), "Setup: a delivery.");
                    day += 2;
                }
                Shift(game, 21, keep == null ? null : Unknown);
                Shift(game, 30, keep == null ? Busy : "tick");
                game.Save();
            }
            // A shift that was fine when it was reported stays fine.
            using (var game = EngineSession.Connect(on, slot))
            {
                Shift(game, 31, keep == null ? Busy : "tick");
                game.Configure(off);
                game.Save();
            }
            using (var game = EngineSession.Connect(off, slot))
            {
                Shift(game, 22, keep == null ? null : Unknown);
                Shift(game, 32, keep == null ? Busy : "tick");
                Shift(game, 33, null);
                game.Save();
            }
            using (EngineSession.Connect(on, slot)) { }
        }
    }

    /// <summary>Goods that came from a workday shelf arrive as a trade. The shelf remembers them, also once that trade is gone.</summary>
    private static void OldBridges(string root)
    {
        string slot = Path.Combine(root, "bridge.sim");
        var manifest = new HostManifest(1, "bridge", ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"], ["identity", "economy", "commerce", "workday"])
            { CheckpointEncoding = "br2", Compaction = new CompactionPolicy { RetainTrades = 0 } };
        var there = new WorkdayStockBridge("there", "toCommerce", "mara", 0, "farm", "ore", 4);
        var back = new WorkdayStockBridge("back", "toWorkday", "mara", 1, "farm", "ore", 1, "there");
        var last = new WorkdayStockBridge("last", "toCommerce", "mara", 60, "farm", "ore", 1);
        using (var game = EngineSession.Connect(manifest, slot))
        {
            foreach (string who in new[] { "mara", "hein", "cato" })
            {
                game.BindActor(new(who, who, "person", Capabilities: ["paidWork"]));
                game.OpenAccount(new(who, "coin", 500));
            }
            game.SetUpWorkday(new([new("cato", "town", "cato")], [new("r", "town", "farm", "ore", "mara", 9, 1, 1, 1, 1, 9)]));
            Require(game.TransferWorkdayStock(there) && game.TransferWorkdayStock(back), "Setup: goods went from the shelf and back.");
            for (int day = 2; day < 60; day++) Require(game.Trade(new($"rent{day}", "wage", "mara", day, Other: "hein", Price: 1)), "Setup: rent.");
            Require(game.TransferWorkdayStock(last), "Setup: more goods.");
            game.Save();
        }
        string[] left = [.. Payload(slot)["commerce"]!["events"]!.AsArray().Select(e => (string)e!["input"]!["eventId"]!)];
        Require(!left.Contains("there") && !left.Contains("back") && left.Contains("last"), "Setup: only the last one is still a trade.");
        using (var game = EngineSession.Connect(manifest, slot))
        {
            Require(!game.TransferWorkdayStock(there) && !game.TransferWorkdayStock(back) && !game.TransferWorkdayStock(last), "A repeat moved goods again.");
            Require(game.ReadTrade().Lots.Sum(l => l.Units) == 4, "Goods got lost.");
        }
        // One of the last tick must still have its trade, and one that has it must agree with it. While every trade is there, that goes for all.
        SaveEdits.Refuse(manifest, slot, "Workday bridge disagrees", save => save["workday"]!["bridges"]!.AsArray().Single(b => (string?)b!["eventId"] == "last")!["eventId"] = "lost");
        SaveEdits.Refuse(manifest, slot, "Workday bridge disagrees", save =>
        {
            var row = save["workday"]!["bridges"]!.AsArray().Single(b => (string?)b!["eventId"] == "last")!;
            row["units"] = 3;
        });
        // The name of an old one can belong to a later trade. That isn't its trade, and it's no reason to move goods again.
        using (var game = EngineSession.Connect(manifest, slot))
        {
            Require(game.Trade(new("back", "stock", "mara", 61, Site: "farm", Good: "ore", Units: 2)), "The name must be free.");
            game.Save();
        }
        using (var game = EngineSession.Connect(manifest, slot))
        {
            Require(!game.TransferWorkdayStock(there) && !game.TransferWorkdayStock(back) && game.ReadTrade().Lots.Sum(l => l.Units) == 6, "A repeat moved goods again.");
            Require(game.TransferWorkdayStock(new("home", "toWorkday", "mara", 62, "farm", "ore", 1, "last")), "Setup: goods go back to the shelf.");
            Require(game.TransferWorkdayStock(new("more", "toCommerce", "mara", 62, "farm", "ore", 1)) && game.Trade(new("rent64", "wage", "mara", 64, Other: "hein", Price: 1)), "Setup: time goes on.");
            game.Save();
        }
        // Only a later trade can have taken the name of an old one.
        SaveEdits.Refuse(manifest, slot, "Workday bridge disagrees", save => save["workday"]!["bridges"]!.AsArray().Single(b => (string?)b!["eventId"] == "more")!["tick"] = 63);
        // Goods can't go to the shelf without a bridge.
        SaveEdits.Refuse(manifest, slot, "Orphaned workday export", save => save["workday"]!["bridges"]!.AsArray().Single(b => (string?)b!["eventId"] == "home")!["tick"] = 60);
    }
}
