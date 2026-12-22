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

// #293: opt-in signal size, return to base price and surplus score. Without them nothing may change.
internal static class MarketPricingContract
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string contains) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            Require(ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase), $"Wrong exception '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name} containing '{contains}'.");
    }

    private static void Trade(EngineSession s, string good, long tick, long unitPrice)
    {
        string id = $"trade-{++events}";
        s.Trade(new(EventId: $"lot-{id}", Kind: "stock", ActorId: "seller", Tick: tick, Site: "hub", Good: good, Units: 1));
        s.MarketTrade(new(id, tick, "buyer", "seller", "hub", good, $"lot-{id}", 1, unitPrice));
    }

    private static HostManifest Manifest(string? encoding = null) =>
        new(1, "market-pricing", ["actorIds", "accountIds", "openingBalances", "witnesses"],
            ["identity", "social", "economy", "commerce", "institutions", "markets", "network"]) { CheckpointEncoding = encoding };

    private static EngineSession Open(string? slot = null, string? encoding = null)
    {
        var s = EngineSession.Connect(Manifest(encoding), slot);
        if (s.NetworkStatus().Settlements.Length > 0) return s;
        s.DefineSettlement(new("site", 0, "hub"));
        foreach (string id in new[] { "buyer", "seller" })
        {
            s.BindActor(new(id, id, "person"));
            s.OpenAccount(new(id, "coin", 1_000_000));
        }
        return s;
    }

    private static void Market(EngineSession s, string good, int stepBps = 1_000, int? reference = null, int? revert = null,
        long basePrice = 100, long min = 50, long max = 200, long tick = 0) =>
        Require(s.ConfigureMarket(new($"cfg-{good}", tick, "hub", good, basePrice, min, max, stepBps, reference, revert)), $"{good} was not configured.");

    private static long Price(EngineSession s, string good, long? asOf = null) =>
        s.MarketStatus(new(Good: good, AsOfTick: asOf)).Quotes.Single().CurrentPrice;

    private static int events;
    private static void Signal(EngineSession s, string good, long tick, int units) =>
        s.RecordMarketSignal(new($"sig-{++events}", tick, "hub", good, units > 0 ? "shortage" : "surplus", Math.Abs(units)));

    private static JsonObject Saved(string slot, out string header)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        header = Encoding.UTF8.GetString(raw, 0, nl + 1);
        Stream body = new MemoryStream(raw[(nl + 1 + 32)..]);
        if (header != "SocietySim.Host/1\n") body = new BrotliStream(body, CompressionMode.Decompress);
        using var text = new StreamReader(body, Encoding.UTF8);
        return JsonNode.Parse(text.ReadToEnd())!.AsObject();
    }

    private static void CheckDefaults(string root)
    {
        string slot = Path.Combine(root, "pricing-defaults.sim");
        using (var s = Open(slot))
        {
            foreach (string good in new[] { "small", "huge", "glut" }) Market(s, good);
            Signal(s, "small", 1, 1);
            Signal(s, "huge", 1, 1_000);
            Require(Price(s, "small") == 110 && Price(s, "huge") == 110, "Without referenceUnits every signal must move one step.");
            for (int i = 0; i < 8; i++) Signal(s, "small", 2, 1);
            Require(Price(s, "small") == 200 && Price(s, "small", 1_000_000) == 200, "Without a return rate the price must stay where it is.");
            Signal(s, "glut", 3, -1);
            Signal(s, "glut", 3, -1);
            Require(Price(s, "glut") == 81, $"Two surplus steps gave {Price(s, "glut")}.");
            string reply = JsonSerializer.Serialize(s.MarketStatus(), Web) + JsonSerializer.Serialize(s.SettlementSignals(), Web);
            foreach (string field in new[] { "referenceUnits", "meanReversionBpsPerTick", "marketSurplusScore" })
                Require(!reply.Contains(field), $"{field} appeared without being asked for.");
            s.Save();
        }
        string saved = Saved(slot, out _)["markets"]!.ToJsonString();
        Require(!saved.Contains("referenceUnits") && !saved.Contains("meanReversionBpsPerTick"), "Unused options changed the saved market.");
        Require(ModuleCatalog.Describe().Single(m => m.Id == "markets").MarketPricingVersion == 1, "Missing marketPricingVersion.");
    }

    private static void CheckSignalSize()
    {
        using var s = Open();
        foreach (var (good, units, expected) in new[] { ("half", 50, 105), ("one", 100, 110), ("three", 300, 130), ("ten", 1_000, 200), ("drop", -200, 80), ("crash", -5_000, 50) })
        {
            Market(s, good, reference: 100);
            Signal(s, good, 0, units);
            Require(Price(s, good) == expected, $"{units} units moved {good} to {Price(s, good)}, expected {expected}.");
        }
        // One unit is a tenth of a coin here. It must neither vanish nor move a whole coin.
        Market(s, "drip", reference: 100);
        for (int i = 1; i <= 10; i++)
        {
            Signal(s, "drip", 0, 1);
            Require(Price(s, "drip") == (i < 10 ? 100 : 101), $"{i} small shortages gave {Price(s, "drip")}.");
        }
        Market(s, "leak", reference: 100);
        for (int i = 0; i < 10; i++) Signal(s, "leak", 0, -1);
        Require(Price(s, "leak") == 99, "Small surpluses did not add up.");
        Market(s, "even", reference: 100);
        for (int i = 0; i < 9; i++) Signal(s, "even", 0, 1);
        for (int i = 0; i < 18; i++) Signal(s, "even", 0, -1);
        Require(Price(s, "even") == 100, "Opposite small signals did not cancel.");
        Signal(s, "even", 0, -1);
        Require(Price(s, "even") == 99, "The remainder was lost when small signals changed direction.");
        // At a limit, small signals back into the range still add up. One unit is a fifth of a coin at 200.
        Market(s, "ceiling", reference: 100);
        Signal(s, "ceiling", 0, 5_000);
        for (int i = 0; i < 5; i++) Signal(s, "ceiling", 0, -1);
        Require(Price(s, "ceiling") == 199, $"Five small surpluses left a capped price at {Price(s, "ceiling")}, expected 199.");
        Market(s, "floor", reference: 100, basePrice: 50);
        for (int i = 0; i < 20; i++) Signal(s, "floor", 0, 1);
        Require(Price(s, "floor") == 51, $"Twenty small shortages left a floor price at {Price(s, "floor")}, expected 51.");
        // Reaching a limit by trade or by return drops what points past it, exactly as a signal does.
        Market(s, "traded", reference: 100);
        for (int i = 0; i < 9; i++) Signal(s, "traded", 0, 1);
        Trade(s, "traded", 0, 300);
        Require(Price(s, "traded") == 200, "Trade setup is wrong.");
        Signal(s, "traded", 0, -5);
        Require(Price(s, "traded") == 199, $"After a trade to the limit, one coin of surplus gave {Price(s, "traded")}, expected 199.");
        // A price held at its limit keeps no hidden remainder.
        Market(s, "capped", reference: 100);
        Signal(s, "capped", 0, 5_009);
        Signal(s, "capped", 0, -5);
        Require(Price(s, "capped") == 199, $"A capped price fell to {Price(s, "capped")}, expected 199.");
        Market(s, "extreme", stepBps: 5_000, reference: 1, basePrice: 1_000_000_000, min: 1, max: 1_000_000_000);
        Signal(s, "extreme", 0, -int.MaxValue);
        Require(Price(s, "extreme") == 1, "The largest surplus overflowed.");
        Signal(s, "extreme", 0, int.MaxValue);
        Require(Price(s, "extreme") == 1_000_000_000, "The largest shortage overflowed.");
    }

    private static void CheckReturn(string root)
    {
        string slot = Path.Combine(root, "pricing-return.sim");
        using var s = Open(slot);
        Market(s, "high", reference: 100, revert: 100);
        Market(s, "low", reference: 100, revert: 100);
        Signal(s, "high", 10, 1_000);
        Signal(s, "low", 10, -1_000);
        Require(Price(s, "high") == 200 && Price(s, "low") == 50, "Setup prices are wrong.");
        s.Save();
        byte[] before = File.ReadAllBytes(slot);
        foreach (var (at, high, low) in new[] { (11L, 199L, 51L), (50L, 160L, 90L), (60L, 150L, 100L), (110L, 100L, 100L), (1_000_000_000_000L, 100L, 100L), (12L, 198L, 52L) })
            Require(Price(s, "high", at) == high && Price(s, "low", at) == low, $"At tick {at} prices are {Price(s, "high", at)}/{Price(s, "low", at)}, expected {high}/{low}.");
        s.Save();
        Require(before.SequenceEqual(File.ReadAllBytes(slot)), "Reading prices changed the save.");
        Require(Price(s, "high") == 200, "The default must be the market clock.");
        Reject<ArgumentException>(() => s.MarketStatus(new(AsOfTick: 9)), "look back");
        Reject<ArgumentException>(() => s.MarketStatus(new(AsOfTick: 1_000_000_000_001)), "asOfTick");
        // Another good's signal moves the market clock, so the default reading moves with it.
        Market(s, "other", tick: 40);
        Require(Price(s, "high") == 170 && s.MarketStatus(new(Good: "high")).Quotes.Single().LastTick == 10, "The default did not follow the market clock.");
        // The next signal starts from the returned price, not from the old peak.
        Signal(s, "high", 60, 100);
        Require(Price(s, "high") == 165, $"A signal on 150 gave {Price(s, "high")}, expected 165.");

        // Base is the maximum here, so the price returns to a limit. What pointed past it is dropped.
        Market(s, "peak", reference: 200, revert: 100, basePrice: 200, min: 50, max: 200, tick: 60);
        Signal(s, "peak", 60, -100);
        Signal(s, "peak", 60, 5);
        Require(Price(s, "peak") == 190 && Price(s, "peak", 65) == 200, $"Peak setup is wrong: {Price(s, "peak")}.");
        Signal(s, "peak", 65, -2);
        for (int i = 0; i < 4; i++) Signal(s, "peak", 65, -2);
        Require(Price(s, "peak") == 199, $"After returning to the limit, one coin of surplus gave {Price(s, "peak")}, expected 199.");

        // Half a coin per tick with activity every tick. Rounding each gap on its own would never move.
        Market(s, "slow", reference: 1_000_000, revert: 500, basePrice: 10, min: 1, max: 100, tick: 100);
        Signal(s, "slow", 100, 9_000_000);
        long start = Price(s, "slow");
        Require(start == 19, $"Slow setup gave {start}.");
        for (long t = 101; t <= 110; t++) Signal(s, "slow", t, t % 2 == 0 ? 1 : -1);
        Require(Price(s, "slow") == 14, $"Ten busy ticks at half a coin gave {Price(s, "slow")}, expected 14.");
    }

    private static void CheckSurplus()
    {
        using var s = Open();
        Market(s, "glut");
        Signal(s, "glut", 1, -1);
        Signal(s, "glut", 1, -1);
        var plain = s.SettlementSignals();
        var asked = s.SettlementSignals(new(IncludeSurplus: true));
        Require(plain.Settlements.Single() is { MarketStressScore: 0, MarketSurplusScore: null }, "Surplus must be absent unless asked for.");
        Require(asked.Settlements.Single() is { MarketStressScore: 0, MarketSurplusScore: 19 }, $"Price 81 gave surplus {asked.Settlements.Single().MarketSurplusScore}.");
        Require(plain.SignalsDigest != asked.SignalsDigest && s.SettlementSignals(new(IncludeSurplus: false)).SignalsDigest == plain.SignalsDigest, "The digest must cover surplus only when present.");
        Require(s.SettlementSignals(new(AsOfTick: 0, IncludeSurplus: true)).Settlements.Single().MarketSurplusScore == 0, "Looking back must show the time before the glut.");
        Market(s, "need", tick: 1);
        for (int i = 0; i < 2; i++) Signal(s, "need", 1, 1);
        Require(s.SettlementSignals(new(IncludeSurplus: true)).Settlements.Single() is { MarketStressScore: 10, MarketSurplusScore: 9 }, "A shortage and a glut must not cancel.");
        using var none = EngineSession.Connect(new(1, "no-market", ["actorIds"], ["identity", "network"]));
        none.DefineSettlement(new("site", 0, "hub"));
        Require(none.SettlementSignals(new(IncludeSurplus: true)).Settlements.Single().MarketSurplusScore == 0, "Surplus without markets must be zero.");
    }

    // A deliberately simple model: exact fractions, one tick at a time.
    private sealed class Model(long basePrice, long min, long max, int step, int? reference, int? rate, long start)
    {
        private readonly long home = basePrice, began = start;
        private long price = basePrice, tick = start;
        private decimal rest;
        public long Price => price;
        public bool AtLimit => min < max && (price == min || price == max);
        // The exact price, whole coins plus remainder, never leaves the limits.
        private void Settle() => rest = Math.Clamp(price + rest, min, max) - price;
        public void Trade(long unitPrice)
        {
            price = Math.Clamp((price + unitPrice) / 2, min, max);
            Settle();
        }
        public void To(long target)
        {
            while (tick < target)
            {
                tick++;
                long due = (long)Math.Floor((decimal)home * (rate ?? 0) * (tick - began) / 10_000m) - (long)Math.Floor((decimal)home * (rate ?? 0) * (tick - 1 - began) / 10_000m);
                price += Math.Sign(home - price) * Math.Min(due, Math.Abs(home - price));
                Settle();
            }
        }
        public void Signal(int units)
        {
            if (reference is int r)
            {
                decimal exact = rest + (decimal)price * step * units / (10_000m * r);
                price += (long)decimal.Truncate(exact);
                rest = exact - decimal.Truncate(exact);
            }
            else price += Math.Sign(units) * Math.Max(1, price * step / 10_000);
            if (price < min || price > max) (price, rest) = (Math.Clamp(price, min, max), 0);
            Settle();
        }
    }

    private static void CheckRandomHistories(string root)
    {
        int moved = 0, returned = 0, traded = 0, limited = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var r = new Random(seed);
            string slot = Path.Combine(root, $"pricing-random-{seed}.sim");
            string? encoding = seed % 2 == 0 ? null : "br2";
            var s = Open(slot, encoding);
            var goods = new Dictionary<string, (Model Model, long Base)>();
            for (int g = 0; g < 3; g++)
            {
                // Powers of two keep the model's fractions exact.
                long b = r.Next(1, 400), min = Math.Max(1, b - r.Next(0, 300)), max = b + r.Next(0, 600);
                int step = r.Next(10, 5_001);
                int? reference = r.Next(3) == 0 ? null : 1 << r.Next(0, 9), rate = r.Next(3) == 0 ? null : r.Next(1, 800);
                Market(s, $"g{g}", step, reference, rate, b, min, max);
                goods[$"g{g}"] = (new(b, min, max, step, reference, rate, 0), b);
            }
            var seen = new List<(long Tick, int Stress, int Surplus)>();
            long tick = 0;
            for (int i = 0; i < 80; i++)
            {
                tick += r.Next(3) == 0 ? r.Next(1, 40) : r.Next(0, 2);
                foreach (var (name, (model, basePrice)) in goods)
                {
                    long old = model.Price;
                    model.To(tick);
                    if (model.Price != old) returned++;
                    if (r.Next(2) == 0)
                    {
                        int units = r.Next(1, r.Next(2) == 0 ? 4 : 200) * (r.Next(2) == 0 ? 1 : -1);
                        old = model.Price;
                        model.Signal(units);
                        if (model.Price != old) moved++;
                        Signal(s, name, tick, units);
                    }
                    if (r.Next(12) == 0)
                    {
                        long unitPrice = r.Next(1, 1_200);
                        model.Trade(unitPrice);
                        Trade(s, name, tick, unitPrice);
                        traded++;
                    }
                    if (model.AtLimit) limited++;
                }
                foreach (var (name, (model, _)) in goods)
                    Require(Price(s, name, tick) == model.Price, $"seed {seed} tick {tick} {name}: {Price(s, name, tick)}, model {model.Price}.");
                var pct = goods.Values.Select(g => (g.Model.Price - g.Base) * 100 / g.Base).ToArray();
                var expected = (Tick: tick, Stress: (int)(pct.Sum(p => Math.Clamp(p, 0, 100)) / 3), Surplus: (int)(-pct.Sum(p => Math.Min(p, 0)) / 3));
                seen.RemoveAll(x => x.Tick == tick);
                seen.Add(expected);
                if (r.Next(10) == 0)
                {
                    s.Save();
                    s.Dispose();
                    s = Open(slot, encoding);
                }
            }
            foreach (var (at, stress, surplus) in seen)
            {
                var view = s.SettlementSignals(new(AsOfTick: at, IncludeSurplus: true)).Settlements.Single();
                Require(view.MarketStressScore == stress && view.MarketSurplusScore == surplus,
                    $"seed {seed}: looking back to {at} gives {view.MarketStressScore}/{view.MarketSurplusScore}, it was {stress}/{surplus}.");
            }
            s.Dispose();
        }
        Require(moved > 1_000 && returned > 500 && traded > 500 && limited > 1_000,
            $"The random histories hardly used the options: {moved} moves, {returned} returns, {traded} trades, {limited} times at a limit.");
    }

    private static void CheckRefusals(string root)
    {
        foreach (string? encoding in new[] { null, "br2" })
        {
            string slot = Path.Combine(root, $"pricing-refused-{encoding ?? "plain"}.sim");
            using (var s = Open(slot, encoding))
            {
                foreach (int bad in new[] { 0, -1 })
                    Reject<ArgumentException>(() => Market(s, "bad", reference: bad), "referenceUnits");
                foreach (int bad in new[] { -1, 10_001 })
                    Reject<ArgumentException>(() => Market(s, "bad", revert: bad), "meanReversionBpsPerTick");
                Require(s.MarketStatus().Quotes.Length == 0, "A refused market was kept.");
                Market(s, "ore", reference: 100, revert: 0);
                var again = new MarketConfigRequest("cfg-ore", 0, "hub", "ore", 100, 50, 200, 1_000, 100);
                Require(!s.ConfigureMarket(again) && !s.ConfigureMarket(again with { MeanReversionBpsPerTick = 0 }), "A zero return rate must equal leaving it out.");
                Reject<InvalidOperationException>(() => s.ConfigureMarket(again with { ReferenceUnits = 99 }), "different action");
                Reject<InvalidOperationException>(() => s.ConfigureMarket(again with { MeanReversionBpsPerTick = 5 }), "different action");
                Signal(s, "ore", 1, 50);
                s.Save();
            }
            byte[] good = File.ReadAllBytes(slot);
            Resign(slot, _ => { });
            using (var s = Open(slot, encoding)) Require(Price(s, "ore") == 105, "Control: a re-signed save must open unchanged.");
            foreach (var (field, value) in new[] { ("referenceUnits", 0), ("referenceUnits", -5), ("meanReversionBpsPerTick", 10_001), ("meanReversionBpsPerTick", -1) })
            {
                File.WriteAllBytes(slot, good);
                Resign(slot, config => config[field] = value);
                Reject<InvalidDataException>(() => Open(slot, encoding).Dispose(), "markets history");
            }
        }
    }

    private static void Resign(string slot, Action<JsonObject> mutate)
    {
        var world = Saved(slot, out string header);
        mutate(world["markets"]!["events"]!.AsArray().Select(e => e!["config"]).First(c => c != null)!.AsObject());
        byte[] body = Encoding.UTF8.GetBytes(world.ToJsonString());
        if (header != "SocietySim.Host/1\n")
        {
            using var packed = new MemoryStream();
            using (var br = new BrotliStream(packed, CompressionMode.Compress, leaveOpen: true)) br.Write(body);
            body = packed.ToArray();
        }
        File.WriteAllBytes(slot, [.. Encoding.UTF8.GetBytes(header), .. SHA256.HashData(body), .. body]);
    }

    public static void Check(string root)
    {
        CheckDefaults(root);
        CheckSignalSize();
        CheckReturn(root);
        CheckSurplus();
        CheckRandomHistories(root);
        CheckRefusals(root);
        Console.WriteLine("PASS: #293 opt-in signal size, return to base price and surplus score match a tick-by-tick model across saves, and change nothing when unused.");
    }
}
