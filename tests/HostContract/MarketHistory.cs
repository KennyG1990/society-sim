#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>A br2 world can keep only its newest price signals. Prices must not notice (#291).</summary>
internal static class MarketHistoryContract
{
    private const string Late = "Market tick cannot move backward.";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(int? keep, string? encoding = "br2") =>
        new(1, "history", ["actorIds", "accountIds", "openingBalances", "witnesses"],
            ["identity", "social", "economy", "commerce", "institutions", "markets", "network"])
        { CheckpointEncoding = encoding, Compaction = keep is int n ? new CompactionPolicy { RetainMarketSignals = n } : null };

    private static EngineSession Start(int? keep, string? slot = null, string? encoding = "br2")
    {
        var game = EngineSession.Connect(Manifest(keep, encoding), slot);
        foreach (string id in new[] { "buyer", "seller", "mayor" }) game.BindActor(new(id, id, "person"));
        foreach (string id in new[] { "buyer", "seller" }) game.OpenAccount(new(id, "coin", 1_000_000_000));
        game.OpenAccount(new("fund", "coin", 0));
        game.RecordSocial(new("found", 0, "mayor", "found", Subject: "town"));
        foreach (string id in new[] { "buyer", "seller" })
        {
            game.RecordSocial(new($"join-{id}", 0, id, "join", Subject: "town"));
            game.RecordSocial(new($"vote-{id}", 0, id, "support", Subject: "town", Other: "mayor"));
        }
        game.Govern(new("charter", 0, "town", "mayor", "charter", Site: "hub", Account: "fund"));
        game.DefineSettlement(new("s-hub", 0, "hub"));
        game.DefineSettlement(new("s-mill", 0, "mill"));
        return game;
    }

    private static EngineSession Reopen(EngineSession game, int? keep, string slot)
    {
        game.Save();
        game.Dispose();
        return EngineSession.Connect(Manifest(keep), slot);
    }

    private static void Market(EngineSession game, string good, string site = "hub", int? reference = 100, int? revert = 50, long tick = 0) =>
        Require(game.ConfigureMarket(new($"cfg-{site}-{good}", tick, site, good, 1_000, 500, 2_000, 1_000, reference, revert)), "Setup: market.");

    private static MarketSignalRequest Signal(string id, long tick, int units, string good = "ore", string site = "hub") =>
        new(id, tick, site, good, units > 0 ? "shortage" : "surplus", Math.Abs(units));

    private static string Answer(Func<object> ask)
    {
        try { return JsonSerializer.Serialize(ask()); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return ex.Message; }
    }

    private static string Look(EngineSession game, long asOf) => Answer(() => game.SettlementSignals(new(AsOfTick: asOf, IncludeSurplus: true)));

    // All three save formats: a header line, a checksum and the text, packed except in the plain one.
    private static JsonObject Payload(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int start = Array.IndexOf(raw, (byte)'\n') + 33;
        Stream text = new MemoryStream(raw, start, raw.Length - start);
        if (!Plain(raw)) text = new BrotliStream(text, CompressionMode.Decompress);
        using (text) return JsonNode.Parse(text)!.AsObject();
    }

    private static bool Plain(byte[] raw) => raw.AsSpan().StartsWith("SocietySim.Host/1\n"u8);

    private static JsonObject Markets(string slot) => Payload(slot)["markets"]!.AsObject();

    private static int Signals(string slot) => Markets(slot)["events"]!.AsArray().Count(e => e!["signal"] != null);

    private static void Edit(string slot, string target, Action<JsonObject> edit)
    {
        byte[] raw = File.ReadAllBytes(slot);
        var save = Payload(slot);
        edit(save);
        byte[] body = Encoding.UTF8.GetBytes(save.ToJsonString());
        if (!Plain(raw))
        {
            using var packed = new MemoryStream();
            using (var writer = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true)) writer.Write(body);
            body = packed.ToArray();
        }
        File.WriteAllBytes(target, [.. raw.AsSpan(0, Array.IndexOf(raw, (byte)'\n') + 1), .. SHA256.HashData(body), .. body]);
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("same prices", SamePrices), ("late repeat", LateRepeat), ("same tick", SameTick), ("size", Size),
        ("older saves", OlderSaves), ("switched off", SwitchedOff), ("caravans", Caravans), ("options", Options), ("shortage orders", ShortageOrders), ("edited saves", EditedSaves)
    ];

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (var (_, run) in Sections) run(root);
        Console.WriteLine("PASS: MarketHistory (#291) old price signals leave the save, prices and scores stay exact.");
    }

    internal static int Seed = 1;
    internal static (int Dropped, int Refused, int Looked) Seen;

    // One world keeps everything, one keeps a few signals, and one of those is saved, reopened and forked all the time.
    private static void SamePrices(string root)
    {
        var random = new Random(Seed);
        int keep = random.Next(0, 12), bought = 0;
        string slotA = Path.Combine(root, "history-a.sim"), slotB = Path.Combine(root, "history-b.sim");
        using var full = Start(null);
        using var steady = Start(keep, slotA);
        var reopened = Start(keep, slotB);
        try
        {
            var kept = new List<long>();
            long tick = 0, from = 0;
            int dropped = 0, refused = 0, looked = 0;
            var markets = new List<(string Site, string Good)>();
            string All(Func<EngineSession, object> call, string what)
            {
                string a = Answer(() => call(full)), b = Answer(() => call(steady)), c = Answer(() => call(reopened));
                Require(a == b && b == c, $"Seed {Seed}, keeping {keep}, tick {tick}: {what} gave {a}, {b} and {c}.");
                return a;
            }
            for (int i = 0; i < 400; i++)
            {
                int roll = random.Next(100);
                if (roll < 30) tick += random.Next(1, 4);
                if (markets.Count == 0 || roll > 97 && markets.Count < 6)
                {
                    var next = (Site: random.Next(2) == 0 ? "hub" : "mill", Good: $"g{markets.Count}");
                    int? reference = random.Next(3) > 0 ? random.Next(1, 500) : null, revert = random.Next(3) > 0 ? random.Next(1, 300) : null;
                    All(g => g.ConfigureMarket(new($"cfg{markets.Count}", tick, next.Site, next.Good, 1_000, 500, 2_000, 700, reference, revert)), "a new market");
                    markets.Add(next);
                }
                else
                {
                    var (site, good) = markets[random.Next(markets.Count)];
                    if (roll % 10 < 6)
                    {
                        var signal = Signal($"s{i}", tick, random.Next(1, 400) * (random.Next(2) * 2 - 1), good, site);
                        Require(All(g => g.RecordMarketSignal(signal), "a signal") == "true", "Setup: signal.");
                        kept.Add(tick);
                    }
                    else if (roll % 10 < 9)
                    {
                        string lot = $"lot{bought++}";
                        long price = random.Next(400, 2_500);
                        bool covert = random.Next(4) == 0;
                        All(g => g.Trade(new(lot, "stock", "seller", tick, Site: site, Good: good, Units: 3)), "stock");
                        Require(All(g => g.MarketTrade(new($"t{i}", tick, "buyer", "seller", site, good, lot, 2, price, covert)), "a trade") == "true", "Setup: trade.");
                    }
                    else
                    {
                        var tax = new TaxPolicyRequest($"tax{i}", tick, "town", "mayor", "hub", 300, random.Next(2) == 0 ? null : good);
                        Require(All(g => g.SetTaxPolicy(tax), "a tax") == "true", "Setup: tax.");
                    }
                }
                while (kept.Count > keep && kept[0] < tick)
                {
                    from = kept[0];
                    kept.RemoveAt(0);
                    dropped++;
                }
                All(g => g.MarketStatus(new("world", AsOfTick: tick + i % 7)), "the market status");
                long asOf = random.NextInt64(0, tick + 2);
                string b = Look(steady, asOf), c = Look(reopened, asOf);
                Require(b == c, $"Seed {Seed}: looking back to {asOf} gave {b}, and {c} after reopening.");
                if (dropped > 0 && asOf < from)
                {
                    Require(b == $"Market prices from before tick {from} are no longer kept.", $"Seed {Seed}: looking back to {asOf}, before {from}, gave {b}.");
                    refused++;
                }
                else
                {
                    Require(b == Look(full, asOf), $"Seed {Seed}: looking back to {asOf} gave {b}, but {Look(full, asOf)} with everything kept.");
                    if (asOf < tick) looked++;
                }
                if (random.Next(12) == 0) reopened = Reopen(reopened, keep, slotB);
                if (random.Next(40) == 0)
                {
                    using var fork = reopened.Fork();
                    Require(Look(fork, asOf) == b && Answer(() => fork.MarketStatus()) == Answer(() => full.MarketStatus()), $"Seed {Seed}: a fork answers differently.");
                }
            }
            steady.Save();
            reopened.Save();
            Require(Markets(slotA).ToJsonString() == Markets(slotB).ToJsonString(), $"Seed {Seed}: the two saves differ.");
            Require(Signals(slotA) == kept.Count && (steady.ReadStats().Epoch!.FoldedMarketSignals ?? 0) == dropped, $"Seed {Seed}: {Signals(slotA)} signals saved, {kept.Count} expected.");
            Seen = (dropped, refused, looked);
            Require(Seed != 1 || dropped > 100 && refused > 50 && looked > 10, $"Setup: {Seen}.");
        }
        finally { reopened.Dispose(); }
    }

    // A dropped signal is always from an earlier tick, so sending it again can't move the price twice.
    private static void LateRepeat(string root)
    {
        string slot = Path.Combine(root, "history-late.sim");
        var game = Start(1, slot);
        try
        {
            Market(game, "ore");
            var first = Signal("first", 1, 300);
            Require(game.RecordMarketSignal(first) && !game.RecordMarketSignal(first), "Setup: a repeat in time must be recognised.");
            game.RecordMarketSignal(Signal("second", 2, 100));
            string before = Answer(() => game.MarketStatus());
            for (int pass = 0; pass < 2; pass++)
            {
                Require(Answer(() => game.RecordMarketSignal(first)) == Late, "A late repeat of a dropped signal must be refused.");
                Require(Answer(() => game.RecordMarketSignal(first with { Units = 5 })) == Late, "So must a changed one.");
                Require(!game.RecordMarketSignal(Signal("second", 2, 100)), "A kept signal must still be recognised.");
                Require(Answer(() => game.MarketStatus()) == before, "None of this may move the price.");
                game = Reopen(game, 1, slot);
            }
            Require(game.RecordMarketSignal(first with { Tick = 3 }), "The ID of a dropped signal must be free for a new one.");
        }
        finally { game.Dispose(); }
    }

    private static void SameTick(string root)
    {
        string slot = Path.Combine(root, "history-tick.sim");
        using var game = Start(0, slot);
        Market(game, "ore");
        for (int i = 0; i < 50; i++) game.RecordMarketSignal(Signal($"s{i}", 7, 10));
        game.Save();
        Require(Signals(slot) == 50 && !game.RecordMarketSignal(Signal("s0", 7, 10)), "Signals from the current tick must all stay.");
        Require(Markets(slot)["folded"] == null && game.ReadStats().Epoch!.FoldedMarketSignals == null, "Nothing was dropped, so nothing may be reported.");
        // Any market event moves the clock on, not only a signal.
        game.SetTaxPolicy(new("tax", 8, "town", "mayor", "hub", 300));
        game.Save();
        Require(Signals(slot) == 0 && game.ReadStats().Epoch!.FoldedMarketSignals == 50, "They must go when the market moves on.");
        Require(Look(game, 6).StartsWith("Market prices from before tick 7", StringComparison.Ordinal) && Look(game, 7).StartsWith('{'), "The tick of the last dropped signal is the first that can be asked about.");
    }

    private static void Size(string root)
    {
        string slot = Path.Combine(root, "history-size.sim");
        using var game = Start(64, slot);
        Market(game, "ore");
        var sizes = new List<long>();
        for (int tick = 1; tick <= 4_000; tick++)
        {
            game.RecordMarketSignal(Signal($"signal-{tick * 7919 % 100_003:D6}", tick, tick * 37 % 400 - 200 is var u && u == 0 ? 1 : u));
            if (tick % 1_000 == 0) { game.Save(); sizes.Add(new FileInfo(slot).Length); }
        }
        Require(Signals(slot) == 64 && sizes[3] < sizes[0] + 40, $"The save must stop growing: {string.Join(", ", sizes)} bytes.");
    }

    // A save from before the option shrinks when it is opened with it. A save that dropped signals keeps working without it.
    private static void OlderSaves(string root)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string slot = Path.Combine(root, $"history-older-{encoding ?? "plain"}.sim");
            string before, look;
            using (var old = Start(null, slot, encoding))
            {
                Market(old, "ore");
                Market(old, "tin", "mill", null, null);
                for (int i = 1; i <= 40; i++) old.RecordMarketSignal(Signal($"s{i}", i, i * 7 % 90 + 1, i % 3 == 0 ? "tin" : "ore", i % 3 == 0 ? "mill" : "hub"));
                (before, look) = (Answer(() => old.MarketStatus()), Look(old, 37));
                old.Save();
            }
            for (int pass = 0; pass < 2; pass++)
            {
                using var game = EngineSession.Connect(Manifest(5), slot);
                Require(Answer(() => game.MarketStatus()) == before && Look(game, 37) == look && Look(game, 34).StartsWith("Market prices", StringComparison.Ordinal), "Opening an older save must change no price.");
                game.Save();
                Require(Signals(slot) == 5, "An older save must shrink on the first save.");
            }
            using (var game = EngineSession.Connect(Manifest(null), slot))
            {
                Require(Answer(() => game.MarketStatus()) == before && Look(game, 34).StartsWith("Market prices", StringComparison.Ordinal), "What was dropped stays dropped without the option.");
                for (int i = 41; i <= 60; i++) game.RecordMarketSignal(Signal($"s{i}", i, 20));
                game.Save();
                Require(Signals(slot) == 25, "Without the option nothing more may be dropped.");
            }
        }
    }

    private static void SwitchedOff(string root)
    {
        string slot = Path.Combine(root, "history-off.sim");
        var game = Start(2, slot);
        try
        {
            Market(game, "ore");
            for (int i = 1; i <= 9; i++) game.RecordMarketSignal(Signal($"s{i}", i, 30 * i));
            string before = Answer(() => game.MarketStatus());
            var on = Manifest(2);
            var off = on with { Enable = ["identity", "social", "economy", "commerce", "institutions"] };
            game.Configure(off);
            game.Save();
            Require(Signals(slot) == 2 && Markets(slot)["folded"] != null, "A save with markets switched off must keep the saved prices.");
            game.Dispose();
            game = EngineSession.Connect(off, slot);
            game.Configure(on);
            Require(Answer(() => game.MarketStatus()) == before, "Switching markets off and on must change no price.");
        }
        finally { game.Dispose(); }
    }

    // Fingerprints of caravans can be worked out again from the events, and the network digest covers them all.
    private static void Caravans(string root)
    {
        string slotA = Path.Combine(root, "history-caravans-all.sim"), slotB = Path.Combine(root, "history-caravans.sim");
        var bare = Manifest(null) with { Compaction = new CompactionPolicy { OmitCaravanManifests = true } };
        var off = bare with { Enable = ["identity", "social", "economy", "commerce", "institutions", "markets"] };
        const string Tampered = "Tampered or mismatched settlement network summary in checkpoint.";
        static JsonArray Listed(string slot) => Payload(slot)["network"]!["summary"]!["caravanManifests"]!.AsArray();
        static string Open(HostManifest manifest, string slot)
        {
            try { using var game = EngineSession.Connect(manifest, slot); return JsonSerializer.Serialize(game.NetworkStatus()); }
            catch (InvalidDataException ex) { return ex.Message; }
        }
        static void Fill(string slot, string? encoding = "br2")
        {
            using var game = Start(null, slot, encoding);
            game.DefineRoute(new("road", 0, "road", "hub", "mill", 1, 2));
            for (int i = 0; i < 40; i++)
            {
                string from = i % 2 == 0 ? "hub" : "mill", to = i % 2 == 0 ? "mill" : "hub";
                game.DispatchCaravan(new($"go{i}", i * 3, $"caravan{i}", "road", from, to, "buyer"));
                if (i < 39) game.ArriveCaravan(new($"there{i}", i * 3 + 2, $"caravan{i}"));
            }
            game.Save();
        }
        Fill(slotA);
        Fill(slotB);
        string all = Open(bare, slotB);
        using (var game = EngineSession.Connect(bare, slotB)) game.Save();
        Require(Listed(slotA).Count == 40 && Listed(slotB).Count == 0, "Only the option may leave the list out.");
        Require(all.StartsWith('{') && Open(bare, slotB) == all && Open(Manifest(null), slotA) == all, "The answers must stay the same.");
        Require(new FileInfo(slotB).Length < new FileInfo(slotA).Length * 0.7, $"The save must be much smaller: {new FileInfo(slotB).Length} of {new FileInfo(slotA).Length} bytes.");
        // With the network switched off, the saved list is left out as well.
        File.Copy(slotA, slotA + ".off");
        using (var game = EngineSession.Connect(bare, slotA + ".off")) { game.Configure(off); game.Save(); }
        Require(Listed(slotA + ".off").Count == 0, "The list must go with the network switched off too.");
        using (var game = EngineSession.Connect(off, slotA + ".off")) { game.Configure(bare); Require(JsonSerializer.Serialize(game.NetworkStatus()) == all, "Switching the network off and on must change no answer."); }
        // Other formats always have the list, so an empty one was edited.
        foreach (string? encoding in new[] { null, "br1" })
        {
            string slot = slotA + "." + (encoding ?? "plain");
            Fill(slot, encoding);
            Require(Open(Manifest(null, encoding), slot) == all, $"A save in {encoding ?? "plain"} must open.");
            Edit(slot, slot + ".edited", save => save["network"]!["summary"]!["caravanManifests"]!.AsArray().Clear());
            Require(Open(Manifest(null, encoding), slot + ".edited") == "Only br2 checkpoints can leave out the caravan list.", $"A save in {encoding ?? "plain"} without its list must be refused.");
            // A network without caravans has an empty list in every format.
            string roads = slotA + ".roads." + (encoding ?? "plain");
            using (var game = Start(null, roads, encoding)) { game.DefineRoute(new("road", 0, "road", "hub", "mill", 1, 2)); game.Save(); }
            Require(Open(Manifest(null, encoding), roads).StartsWith('{'), $"A network without caravans must open in {encoding ?? "plain"}.");
        }
        // What the list guarded is still guarded.
        Edit(slotB, slotB + ".edited", save => save["network"]!["events"]!.AsArray().Select(e => e!["dispatchCaravan"]).First(d => (string?)d?["caravanId"] == "caravan5")!["leaderId"] = "seller");
        Require(Open(bare, slotB + ".edited") == Tampered, "An edited caravan must be refused without the list.");
        Edit(slotA, slotA + ".edited", save => save["network"]!["summary"]!["caravanManifests"]!.AsArray().RemoveAt(7));
        Require(Open(bare, slotA + ".edited") == Tampered, "A list with a gap must be refused.");
        using (var game = EngineSession.Connect(Manifest(null), slotB)) { Require(JsonSerializer.Serialize(game.NetworkStatus()) == all, "The save must open without the option."); game.Save(); }
        Require(Listed(slotB).ToJsonString() == Listed(slotA).ToJsonString(), "Without the option the full list must come back.");
    }

    // An order names a signal only when it is posted. It is carried out in the same way after the signal has left the save.
    private static void ShortageOrders(string root)
    {
        static HostManifest With(int? keep) => Manifest(keep) with
        {
            Enable = [.. Manifest(keep).Enable, "behavior"], Provides = [.. Manifest(keep).Provides, "opportunities", "actionOutcomes"]
        };
        static ShortageOrder Order(string id, string signal) =>
            new(id, "o-" + id, "part-" + id, 1, "raw", "craft", 1, "plate", "hub", "ops", 60, CommerceReference: signal);
        var worlds = new[] { (int?)null, 2 }.Select(keep =>
        {
            string slot = Path.Combine(root, $"history-orders-{keep}.sim");
            using (var game = Start(null, slot)) game.Save();
            using (var start = EngineSession.Connect(With(keep), slot))
            {
                start.DefineNeed(new("energy", 100, 0));
                start.AddNeed(new("buyer", "energy", 100));
                start.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                start.EnrollActor(new("buyer", "hub"));
                start.DefineProcedure(new("craft", 1, [new("melt", "raw", "plate", 2)]));
                Market(start, "ore");
                for (int i = 0; i < 9; i++)
                {
                    if (i > 0) start.AdvanceAutonomy(new(i, 16, i));
                    start.RecordMarketSignal(Signal($"s{i}", i, 40));
                    if (i == 0) Require(start.PostShortageOrder(Order("first", "s0")), "Setup: order.");
                }
                start.Save();
            }
            return EngineSession.Connect(With(keep), slot);
        }).ToArray();
        try
        {
            string Both(Func<EngineSession, object> call, string what)
            {
                string all = Answer(() => call(worlds[0])), few = Answer(() => call(worlds[1]));
                Require(all == few, $"{what}: {all} or {few}.");
                return all;
            }
            Require(Look(worlds[1], 0).Contains("no longer kept", StringComparison.Ordinal), "Setup: the first signals must be gone.");
            Require(Both(g => g.PostShortageOrder(Order("first", "s0")), "Repeating the order") == "false", "A repeated order must be recognized.");
            string kept = Both(g => g.PostShortageOrder(Order("second", "s8")), "An order for a kept signal");
            Require(kept == "true", $"A kept signal must be accepted: {kept}");
            Require(Answer(() => worlds[0].PostShortageOrder(Order("third", "s1"))) == "true" &&
                    Answer(() => worlds[1].PostShortageOrder(Order("third", "s1"))) == "Unknown or inactive commerce/market shortage reference.", "A dropped signal must be refused for a new order.");
            // The buyer has already taken the order, and only now hears that the place can be used.
            long now = worlds[0].ReadAutonomy(new()).Tick;
            Require(Both(g => g.ReportFacility(new("buyer", "hub", "ops", 1, now, true, true, [])), "A report on the place") == "true", "Setup: facility.");
            for (int i = 0; i < 12 && worlds[0].OrderStatus(new("o-first")).Status != "delivered"; i++)
            {
                Both(g => g.AdvanceAutonomy(new(g.ReadAutonomy(new()).Tick + 1, 16, g.ReadAutonomy(new()).Batch + 1)), "Time passing");
                Both(g => g.ReadAutonomy(new("buyer")).Actor!.Step is { } step && step.DueTick <= g.ReadAutonomy(new()).Tick
                    ? g.RespondAutonomy(new("buyer", step.Token, true) { Work = new("o-first", "part-first", 1, "plate", "hub", "ops") }) : "waiting", "A step");
            }
            Require(Both(g => g.OrderStatus(new("o-first")).Status, "The finished order") == "\"delivered\"", "The order must be carried out.");
            Both(g => g.ShortageStatus(new("first")), "The finished ticket");
        }
        finally { foreach (var world in worlds) world.Dispose(); }
    }

    private static void Options(string root)
    {
        Require(ModuleCatalog.Describe().Single(m => m.Id == "markets").MarketHistoryVersion == 1, "Missing marketHistoryVersion.");
        foreach (var (keep, encoding, ok) in new (int, string?, bool)[] { (0, "br2", true), (100_000, "br2", true), (-1, "br2", false), (100_001, "br2", false), (5, "br1", false), (5, null, false) })
            Require((ModuleCatalog.Check(Manifest(keep, encoding)).Problems.Length == 0) == ok, $"Keeping {keep} with {encoding ?? "plain"} must be {(ok ? "accepted" : "refused")}.");
        foreach (var (encoding, ok) in new (string?, bool)[] { ("br2", true), ("br1", false), (null, false) })
            Require((ModuleCatalog.Check(Manifest(null, encoding) with { Compaction = new CompactionPolicy { OmitCaravanManifests = true } }).Problems.Length == 0) == ok,
                $"Leaving out the caravan list with {encoding ?? "plain"} must be {(ok ? "accepted" : "refused")}.");
    }

    private static void EditedSaves(string root)
    {
        string slot = Path.Combine(root, "history-edit.sim"), edited = slot + ".edited";
        using (var game = Start(2, slot))
        {
            Market(game, "ore");
            Market(game, "tin", "hub", null, null);
            Market(game, "zinc", "mill");
            game.Trade(new("lot", "stock", "seller", 1, Site: "hub", Good: "ore", Units: 1));
            game.MarketTrade(new("sale", 3, "buyer", "seller", "hub", "ore", "lot", 1, 1_100));
            game.SetTaxPolicy(new("tax", 4, "town", "mayor", "hub", 300));
            for (int i = 4; i <= 12; i++) game.RecordMarketSignal(Signal($"s{i}", i, 33, i % 2 == 0 ? "tin" : "ore"));
            game.Save();
        }
        static long Dropped(JsonObject m) => Quotes(m).Sum(q => (long?)q?["signals"] ?? 0);
        string Open(Action<JsonObject> edit)
        {
            Edit(slot, edited, edit);
            try { EngineSession.Connect(Manifest(2), edited).Dispose(); return "opened"; }
            catch (InvalidDataException ex) { return ex.Message + " " + ex.InnerException?.Message; }
        }
        // The save states the number of dropped signals twice. Both must be edited to reach the check of the prices.
        void Try(string what, bool opens, Action<JsonObject> edit, string refusal = "saved market price")
        {
            string answer = Open(save =>
            {
                edit(save["markets"]!.AsObject());
                save["epoch"]!["foldedMarketSignals"] = Dropped(save["markets"]!.AsObject()) is var n && n == 0 ? null : n;
            });
            Require(opens ? answer == "opened" : answer.Contains(refusal, StringComparison.Ordinal), $"{what}: {answer}");
        }
        static JsonArray Quotes(JsonObject m) => m["folded"]!["quotes"]!.AsArray();
        static JsonNode Ore(JsonObject m) => Quotes(m)[0]!;
        Try("Untouched", true, _ => { });
        Try("Another price within the limits", true, m => Ore(m)["price"] = 1_234);
        Try("Price above the highest", false, m => Ore(m)["price"] = 2_001);
        Try("Price below the lowest", false, m => Ore(m)["price"] = 499);
        Try("Largest part of a coin", true, m => Ore(m)["carry"] = 999_999);
        Try("A whole coin carried", false, m => Ore(m)["carry"] = 1_000_000);
        Try("A whole coin owed", false, m => Ore(m)["carry"] = -1_000_000);
        Try("Part of a coin above the highest price", false, m => { Ore(m)["price"] = 2_000; Ore(m)["carry"] = 1; });
        Try("Part of a coin below the lowest price", false, m => { Ore(m)["price"] = 500; Ore(m)["carry"] = -1; });
        Try("Part of a coin without a reference", false, m => Quotes(m)[1]!["carry"] = 1);
        Try("Changed before its last trade", false, m => Ore(m)["lastTick"] = 2);
        Try("Unknown good", false, m => Ore(m)["good"] = "gold");
        Try("Quotes in the wrong order", false, m => { var first = Quotes(m)[0]; Quotes(m).RemoveAt(0); Quotes(m).Add(first); });
        Try("The same quote twice", false, m => Quotes(m).Insert(0, Ore(m).DeepClone()));
        Try("Nothing kept before the prices", false, m => m["folded"]!["kept"] = 0);
        Try("Everything before the prices", false, m => m["folded"]!["kept"] = m["events"]!.AsArray().Count);
        Try("A signal before the prices", false, m => { m["folded"]!["kept"] = m["events"]!.AsArray().Count - 1; Ore(m)["lastTick"] = 11; });
        Try("Prices from before a kept event", false, m => { Ore(m)["lastTick"] = 3; Quotes(m)[1]!["lastTick"] = 0; });
        Try("Prices from after the last event", false, m => { Ore(m)["lastTick"] = 12; Quotes(m)[1]!["lastTick"] = 12; foreach (var e in m["events"]!.AsArray()) if (e!["signal"] is { } s) s["tick"] = 12; });
        Try("No dropped signal", false, m => Ore(m)["signals"] = 0L);
        Try("The most signals a save can state", true, m => { Ore(m)["signals"] = (1L << 53) - 1; Quotes(m)[1]!["signals"] = 1L; });
        // Numbers that are too large must not get in by adding up to a small one.
        foreach (var (counts, stated) in new (long[] Counts, long? Stated)[] {
            ([1L << 53, 1], (1L << 53) + 1), ([long.MaxValue, 1], long.MinValue), ([long.MaxValue, long.MaxValue], -2), ([long.MaxValue, -1], long.MaxValue - 1),
            ([6_148_914_691_236_517_206, 6_148_914_691_236_517_206, 6_148_914_691_236_517_206], 2), ([1L << 62, 1L << 62, 1L << 62, 1L << 62], null), ([long.MinValue, long.MinValue], null) })
        {
            string answer = Open(save =>
            {
                var quotes = Quotes(save["markets"]!.AsObject());
                while (quotes.Count < counts.Length) quotes.Add(quotes[1]!.DeepClone());
                for (int i = 0; i < counts.Length; i++) quotes[i]!["signals"] = counts[i];
                save["epoch"]!["foldedMarketSignals"] = stated;
            });
            Require(answer.Contains("Invalid br2 epoch metadata", StringComparison.Ordinal), $"Signal counts {string.Join(", ", counts)}: {answer}");
        }
        Try("Too many signals, made up for by a negative number", false, m => { Ore(m)["signals"] = (1L << 53) + 5; Quotes(m)[1]!["signals"] = -5L; });
        Try("An empty quote", false, m => Quotes(m)[0] = null, "A row is empty.");
        Try("No quotes", false, m => m["folded"]!["quotes"] = new JsonArray());
        Try("No quotes and only the setup before them", false, m => { m["folded"]!["quotes"] = new JsonArray(); m["folded"]!["kept"] = 3; });
        foreach (var edit in new Action<JsonObject>[] { save => Ore(save["markets"]!.AsObject())["signals"] = 1L, save => save["markets"]!["folded"] = null, save => save["epoch"]!["foldedMarketSignals"] = 0 })
            Require(Open(edit).Contains("Invalid br2 epoch metadata", StringComparison.Ordinal), "Two different numbers of dropped signals must be refused.");
        // A save in another format has no epoch, so it can't have dropped anything.
        var plain = Payload(slot);
        plain.Remove("epoch");
        string other = slot + ".plain";
        byte[] text = Encoding.UTF8.GetBytes(plain.ToJsonString());
        File.WriteAllBytes(other, [.. "SocietySim.Host/1\n"u8, .. SHA256.HashData(text), .. text]);
        string refusal = "opened";
        try { EngineSession.Connect(Manifest(null, null), other).Dispose(); }
        catch (InvalidDataException ex) { refusal = ex.Message; }
        Require(refusal != "opened", "Only br2 saves may have dropped signals.");
        plain["markets"]!.AsObject().Remove("folded");
        text = Encoding.UTF8.GetBytes(plain.ToJsonString());
        File.WriteAllBytes(other, [.. "SocietySim.Host/1\n"u8, .. SHA256.HashData(text), .. text]);
        EngineSession.Connect(Manifest(null, null), other).Dispose();
        using (var game = Start(null, slot + ".none")) game.Save();
        Edit(slot + ".none", edited, save => save["epoch"]!["foldedMarketSignals"] = 0);
        try { EngineSession.Connect(Manifest(2), edited).Dispose(); refusal = "opened"; }
        catch (InvalidDataException ex) { refusal = ex.Message + " " + ex.InnerException?.Message; }
        Require(refusal.Contains("Invalid br2 epoch metadata", StringComparison.Ordinal), $"No dropped signals must be left out, not saved as 0: {refusal}");
    }
}
