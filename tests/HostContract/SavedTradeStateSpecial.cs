#nullable enable
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static partial class SavedTradeStateContract
{
    /// <summary>A save without its old trades, taken apart.</summary>
    private sealed class Parts(string book, string bank)
    {
        internal readonly JsonObject Book = JsonNode.Parse(book)!.AsObject(), Bank = JsonNode.Parse(bank)!.AsObject();
        internal IEnumerable<JsonObject> Rows(string name) => Book["state"]![name] is JsonArray rows ? rows.Select(r => r!.AsObject()) : [];
        internal IEnumerable<JsonObject> Trades(params string[] kinds) => Book["events"]!.AsArray().Select(e => e!["input"]!.AsObject()).Where(t => kinds.Contains((string)t["kind"]!));
        internal JsonObject? Trade(JsonNode? id) => id == null ? null : Book["events"]!.AsArray().Select(e => e!["input"]!.AsObject()).FirstOrDefault(t => (string)t["eventId"]! == (string)id!);
        internal JsonObject? Paid(JsonNode? id, bool carrier = false) => id == null ? null :
            Bank["transfers"]!.AsArray().Select(p => p!.AsObject()).FirstOrDefault(p => (string?)p["port"] == "trade" && (string)p["eventId"]! == AccountLedger.TransferKey((string)id!) + (carrier ? "/pay" : ""));
        internal long Tick => (long)Book["state"]!["tick"]!;
    }

    private static bool Yes(JsonNode? v) => v != null && (bool)v;
    private static long N(JsonNode? v) => v == null ? 0 : (long)v;
    private static bool Same(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);

    // Changes that fit everything else in the save, so only the one rule they break can tell. Each changes the first row it finds.
    private static readonly (string Name, Func<Parts, bool> Do)[] Special =
    [
        ("a lease that ended well counts as broken", p => First(p.Rows("leases").Where(l => !Yes(l["active"]) && !Yes(l["defaulted"])), l => l["defaulted"] = true)),
        ("a firm paid less rent than its leases", p => First(p.Rows("firmRecords").Where(f => N(f["rentPaid"]) > 0), f => f["rentPaid"] = 0)),
        ("a lease got less rent than was paid", p => First(p.Rows("leases").Where(l => p.Trades("payRent").Any(t => Same(t["reference"], l["leaseId"]))), l => l["rentPaid"] = 0)),
        ("a lease got fewer repairs than were paid", p => First(p.Rows("leases").Where(l => p.Trades("payRepair").Any(t => Same(t["reference"], l["leaseId"]))), l => l["repairsPaid"] = 0)),
        ("an open mandate needs less than was ordered", p => First(p.Rows("plans").Where(m => m["order"] != null && N(m["remaining"]) > 1), m => m["remaining"] = N(m["remaining"]) - 1)),
        ("a mandate is done before it began", p => First(p.Rows("plans").Where(m => m["order"] == null && (string)m["state"]! == "fulfilled" && N(m["policy"]!["tick"]) > 0), m => m["pickup"] = N(m["policy"]!["tick"]) - 1)),
        ("a mandate is done tomorrow", p => First(p.Rows("plans").Where(m => m["order"] == null && (string)m["state"]! == "fulfilled"), m => m["pickup"] = p.Tick + 1)),
        ("somebody takes over, but nobody knows who", p => First(p.Rows("plans").Where(m => (string)m["state"]! == "stranded"), m => m["state"] = "handover")),
        ("somebody takes over what nobody left", p => First(p.Rows("plans").Where(m => (string)m["state"]! == "ordered"), m => m["relief"] = m["hire"]!.DeepClone())),
        ("they hired themselves", p => First(p.Rows("plans").Where(m => m["hire"] != null), m =>
        {
            var me = m["policy"]!["actorId"]!;
            if (p.Trade(m["hire"]!["eventId"]) is { } bid) bid["actorId"] = me.DeepClone();
            foreach (var d in p.Rows("deliveries").Where(d => Same(d["id"], m["order"]))) d["carrier"] = me.DeepClone();
            m["hire"]!["actorId"] = me.DeepClone();
        })),
        ("a workshop sends what it doesn't make", p =>
        {
            foreach (var d in p.Rows("deliveries"))
                if (p.Book["state"]!["shipments"]?[(string)d["id"]!] is { } maker && p.Rows("shops").FirstOrDefault(s => Same(s["permit"]!["actorId"], d["seller"]) && !Same(s["permit"]!["good"], d["good"])) is { } other)
                { p.Book["state"]!["shipments"]![(string)d["id"]!] = other["permit"]!["eventId"]!.DeepClone(); return true; }
            return false;
        }),
        ("an order for somebody else's mandate", p =>
        {
            foreach (var m in p.Rows("plans"))
                if (p.Trade(m["order"]) is { } order && p.Trades("procure", "restock").FirstOrDefault(t => !Same(t["eventId"], order["reference"])) is { } other)
                { order["reference"] = other["eventId"]!.DeepClone(); return true; }
            return false;
        }),
        ("a debt nobody pays counts as sound", p => First(p.Rows("loans").Where(l => Yes(l["defaulted"]) && l["settlement"] == null && p.Trades("default").Any(t => Same(t["reference"], l["id"]))), l => l["defaulted"] = false)),
        // The seller gets the carrier's pay, too.
        ("a mandate's carrier gets nothing", p =>
        {
            foreach (var t in p.Trades("deliver"))
                if (p.Trade(t["reference"]) is { } of && (string)of["kind"]! == "source" && p.Trade(of["reference"]) == null && p.Paid(t["eventId"]) is { } paid && p.Paid(t["eventId"], true) is { } wage)
                { paid["amount"] = N(paid["amount"]) + N(wage["amount"]); p.Bank["transfers"]!.AsArray().Remove(wage); return true; }
            return false;
        }),
        ("a carrier gets more than was agreed", p =>
        {
            foreach (var t in p.Trades("deliver"))
                if (p.Trade(t["reference"]) is { } of && ((string)of["kind"]! == "buy" || p.Trade(of["reference"]) != null) && p.Paid(t["eventId"]) is { } paid && p.Paid(t["eventId"], true) is { } wage && N(paid["amount"]) > N(t["units"]))
                { paid["amount"] = N(paid["amount"]) - N(t["units"]); wage["amount"] = N(wage["amount"]) + N(t["units"]); return true; }
            return false;
        }),
        ("an order that costs nothing but the carrier", p =>
        {
            foreach (var t in p.Trades("cancel", "supplierFailed"))
                if (p.Trade(t["reference"]) is { } buy && (string)buy["kind"]! == "buy" && N(buy["wage"]) == 1 && p.Paid(buy["eventId"]) is { } held && p.Book["events"]!.AsArray().First(e => Same(e!["input"]!["eventId"], buy["eventId"]))!["selected"] is { } offer && p.Trade(offer) == null)
                { held["amount"] = N(buy["units"]); return true; }
            return false;
        }),
        ("debts settled on no terms", p => First(p.Trades("settleDebts"), t => t.Remove("settlement"))),
        ("an offer that teaches", p => First(p.Trades("offer"), t => t["study"] = "soil")),
        ("an offer that makes something", p => First(p.Trades("offer"), t => t["conversion"] = JsonSerializer.SerializeToNode(
            new Conversion("bake", new("a", "ann", "ann", "shop", "corn", 1), new("b", "ann", "ann", "shop", "oven", 1)), EngineSession.Json))),
        ("an offer with heirs", p => First(p.Trades("offer"), t => t["allocations"] = new JsonArray(new JsonObject { ["heirId"] = "bob", ["shareBps"] = 10_000 }))),
    ];

    private static bool First(IEnumerable<JsonObject> rows, Action<JsonObject> edit)
    {
        if (rows.FirstOrDefault() is not { } row) return false;
        edit(row);
        return true;
    }

    private static void WhatOnlyOneRuleNotices()
    {
        var tried = new ConcurrentDictionary<string, int>();
        var opened = new ConcurrentBag<string>();
        // In book 68 a mandate is gone, but not yet the order somebody delivered for it.
        Parallel.ForEach(Enumerable.Range(0, 30).Append(68), seed =>
        {
            var town = new Town($"gone{seed}");
            Settle(town.Bank);
            town.Book.KeepState(new[] { 0, 5, 50 }[seed % 3]);
            var trader = new Trader(seed);
            var mine = new Dictionary<string, int>();
            for (int step = 0; step < 900; step++)
            {
                foreach (var trade in trader.Next(town)) town.Do(trade);
                if ((step + 1) % (seed == 68 ? 4 : 15) != 0 || town.Book.DroppedCount == 0) continue;
                string book = town.Save(), bank = town.SaveBank();
                foreach (var (name, change) in Special)
                {
                    if (mine.GetValueOrDefault(name) >= 2) continue;
                    var parts = new Parts(book, bank);
                    var sample = new Sample($"gone{seed}", book, bank);
                    if (!change(parts) || (Sealed(sample, parts.Book) ?? (JsonNode.DeepEquals(parts.Bank, JsonNode.Parse(bank)) ? null : book)) is not { } text) continue;
                    mine[name] = mine.GetValueOrDefault(name) + 1;
                    tried.AddOrUpdate(name, 1, (_, n) => n + 1);
                    if (Try(sample with { Bank = parts.Bank.ToJsonString() }, text) == null) opened.Add($"{name} ({sample.World}, step {step})");
                }
            }
        });
        Require(opened.IsEmpty, $"{opened.Count} saves opened: {string.Join("; ", opened.Order(StringComparer.Ordinal).Take(9))}");
        foreach (var (name, _) in Special) Require(tried.ContainsKey(name), $"Setup: no book for \"{name}\".");
    }
}
