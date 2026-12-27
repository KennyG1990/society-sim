#nullable enable
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static partial class SavedTradeStateContract
{
    private const string Terms = "Invalid terms", Order = "isn't in order", Payment = "Unmatched payment", Surplus = "Unmatched market payment", Story = "doesn't match its trades", Seal = "Invalid saved trade state";

    /// <summary>Every edit breaks one rule. The checksum is right again afterwards, so the rule itself has to notice.</summary>
    private static void DamagedStates(List<Sample> samples)
    {
        static JsonObject? Row(JsonObject state, string list, Func<JsonObject, bool>? fits = null) =>
            (state[list] as JsonArray)?.Select(r => r!.AsObject()).FirstOrDefault(r => fits?.Invoke(r) ?? true);
        // Changes a field of the first row that fits. False when this book has none.
        static Func<JsonObject, bool> Set(string list, string field, JsonNode? value, Func<JsonObject, bool>? fits = null) => state =>
        {
            if (Row(state, list, fits) is not { } row) return false;
            row[field] = value?.DeepClone();
            return true;
        };
        static Func<JsonObject, bool> Put(string map, string? key, Func<JsonNode> value) => state =>
        {
            if (state[map] is not JsonObject rows || rows.Count == 0) return false;
            rows[key ?? rows.First().Key] = value();
            return true;
        };
        static Func<JsonObject, bool> Twice(string list) => state =>
        {
            if (state[list] is not JsonArray { Count: > 0 } rows) return false;
            rows.Insert(0, rows[0]!.DeepClone());
            return true;
        };
        static Func<JsonObject, bool> Hole(string list) => state =>
        {
            if (state[list] is not JsonArray rows) return false;
            rows.Add(null);
            return true;
        };
        static Func<JsonObject, bool> Head(string field, JsonNode value) => state =>
        {
            state[field] = value.DeepClone();
            return true;
        };
        // Takes away one cost, or gives one to goods of a workshop that doesn't count any.
        static bool Without(JsonObject state, string costs)
        {
            if (state[costs] is not JsonObject rows) return false;
            rows.Remove(rows.First().Key);
            if (rows.Count == 0) state.Remove(costs);
            return true;
        }
        static bool Moved(JsonObject state, string goods, string costs)
        {
            var rows = state[costs] as JsonObject ?? [];
            if ((state[goods] as JsonObject)?.FirstOrDefault(g => !rows.ContainsKey(g.Key)).Key is not { } plain) return false;
            rows[plain] = new JsonObject { ["units"] = 1, ["cost"] = 1 };
            if (rows.Parent == null) state[costs] = rows;
            return true;
        }
        static string First(JsonObject state, string map) => state[map]!.AsObject().First().Key;

        (string Name, string Reason, Func<JsonObject, bool> Edit)[] edits =
        [
            ("another version", Seal, Head("version", 2)),
            ("a trade too few", Terms, s => { s["trades"] = (int)s["trades"]! - 1; return true; }),
            ("a next round that never comes", Terms, Head("nextDrop", int.MaxValue)),
            ("a next round in the past", Terms, Head("nextDrop", -1)),
            ("fewer than no trades to keep", Terms, Head("retain", -1)),
            ("somebody booked twice", Terms, Head("carriers", new JsonArray("cato", "cato"))),
            ("nobody booked", Terms, Head("carriers", new JsonArray((JsonNode?)null))),
            ("bookings in another order", "isn't in order", Head("carriers", new JsonArray("zita", "cato"))),
            ("an empty list of bookings", "isn't in order", Head("carriers", new JsonArray())),
            ("a later clock", Terms, s => { s["tick"] = (long)s["tick"]! + 1; return true; }),
            ("an empty lot", Terms, Set("lots", "units", 0)),
            ("a lot better than new", Terms, Set("lots", "condition", 101)),
            ("a lot twice", "same key", Twice("lots")),
            ("no lot", Terms, Hole("lots")),
            ("an offer without a lot", Terms, Set("offers", "lotId", "nowhere")),
            ("an offer for somebody else's lot", Terms, Set("offers", "seller", "stranger")),
            ("an offer for goods only held for somebody", Terms, s =>
            {
                if (Row(s, "offers") is not { } offer) return false;
                Row(s, "lots", l => (string?)l["id"] == (string?)offer["lotId"])!["owner"] = "stranger";
                return true;
            }),
            ("an offer of something broken", Terms, s =>
            {
                if (Row(s, "offers") is not { } offer) return false;
                Row(s, "lots", l => (string?)l["id"] == (string?)offer["lotId"])!["condition"] = 0;
                return true;
            }),
            ("an offer for more than there is", Terms, Set("offers", "units", 1_000_000)),
            ("a free offer", Terms, Set("offers", "price", 0)),
            ("an empty offer", Terms, Set("offers", "units", 0)),
            ("two offers for one lot", Terms, s =>
            {
                if (Row(s, "offers") is not { } offer) return false;
                var second = offer.DeepClone().AsObject();
                second["id"] = "zz";
                s["offers"]!.AsArray().Add(second);
                return true;
            }),
            ("an offer of what a carrier holds", Terms, s =>
            {
                if (Row(s, "offers") is not { } offer) return false;
                Row(s, "lots", l => (string?)l["id"] == (string?)offer["lotId"])!["holder"] = "stranger";
                return true;
            }),
            ("an order nobody made", Terms, Set("deliveries", "id", "e0x")),
            ("an empty order", Terms, Set("deliveries", "units", 0)),
            ("a free order", Terms, Set("deliveries", "price", 0)),
            ("an order that costs the carrier", Terms, Set("deliveries", "wage", -1)),
            ("a smaller order", Story, Set("deliveries", "units", 1, d => (int)d["units"]! > 1)),
            ("a loan nobody made", Terms, Set("loans", "id", "e0x")),
            ("a loan below 0", Terms, Set("loans", "balance", -1)),
            ("a repayment to somebody else", Story, s =>
            {
                if (Row(s, "loans", l => (long)l["balance"]! == 0) is not { } loan) return false;
                loan["creditor"] = "stranger";
                return true;
            }),
            ("a crew without goods", Terms, Set("crewPool", "units", 0)),
            ("a caravan without cargo", Terms, Set("caravanCargo", "remainingUnits", 0)),
            ("a lent tool that is gone", Terms, Set("apprenticeTools", "lotId", "nowhere")),
            ("a lent tool that somebody else has", Terms, Set("apprenticeTools", "apprentice", "stranger")),
            ("a lent tool of somebody else", Terms, Set("apprenticeTools", "owner", "stranger")),
            ("a tool lent to its owner", Terms, s =>
            {
                if (Row(s, "apprenticeTools") is not { } tool) return false;
                Row(s, "lots", l => (string?)l["id"] == (string?)tool["lotId"])!["owner"] = (string?)tool["apprentice"];
                tool["owner"] = (string?)tool["apprentice"];
                return true;
            }),
            ("no lent tool", Terms, Hole("apprenticeTools")),
            ("nobody who is short of something", Terms, Hole("shortages")),
            ("the same buyer twice", Terms, s =>
            {
                if (Row(s, "shortages") is not { } row) return false;
                var buyers = row["buyers"]!.AsArray();
                buyers.Add(buyers[0]!.DeepClone());
                return true;
            }),
            ("a policy without a lot", Terms, Set("policies", "reference", "nowhere")),
            ("a policy for nothing", Terms, Set("policies", "units", 0)),
            ("a policy of another kind", Terms, Set("policies", "kind", "stock")),
            ("a policy without a cost", Terms, Set("policies", "unitCost", null)),
            ("a policy with a cost below 0", Terms, Set("policies", "unitCost", -1)),
            ("a policy that earns nothing", Terms, s => { if (Row(s, "policies") is not { } p) return false; p["unitCost"] = (long)p["price"]!; return true; }),
            ("two policies for one lot", Terms, s =>
            {
                if (Row(s, "policies") is not { } policy) return false;
                var second = policy.DeepClone().AsObject();
                second["eventId"] = "zz";
                s["policies"]!.AsArray().Add(second);
                return true;
            }),
            ("somebody else's offer for a policy's lot", Terms, s =>
            {
                if (Row(s, "offers", o => Row(s, "policies", p => (string?)p["eventId"] == (string?)o["id"]) != null) is not { } o) return false;
                o["id"] = "zz";
                return true;
            }),
            ("a plan below 0", Terms, Set("plans", "remaining", -1)),
            ("a plan without an end", Terms, s => { if (Row(s, "plans") is not { } p) return false; p["policy"]!["due"] = null; return true; }),
            ("a plan of another kind", Terms, s => { if (Row(s, "plans") is not { } p) return false; p["policy"]!["kind"] = "stock"; return true; }),
            ("a plan without a carrier", Terms, s => { if (Row(s, "plans", p => p["order"] != null) is not { } p) return false; p.Remove("hire"); return true; }),
            ("a carrier without an order", Terms, s => { if (Row(s, "plans", p => p["order"] != null) is not { } p) return false; p.Remove("order"); return true; }),
            ("a helper without an order", Terms, s => { if (Row(s, "plans", p => p["relief"] != null) is not { } p) return false; p.Remove("order"); p.Remove("hire"); return true; }),
            ("a plan whose order is gone", Terms, Set("plans", "order", "e0x", p => p["order"] != null)),
            ("no plan", Terms, Hole("plans")),
            ("a bid of another kind", Terms, Set("bids", "kind", "stock")),
            ("a bid without a way", Terms, Set("bids", "transit", null)),
            ("a bid without an end", Terms, Set("bids", "due", null)),
            ("an application of another kind", Terms, Set("applications", "kind", "stock")),
            ("an application without an end", Terms, Set("applications", "due", null)),
            ("a contract without shifts", Terms, s => s.Remove("shiftsLeft")),
            ("shifts without a contract", Terms, Set("applications", "term", null, a => a["term"] != null)),
            ("no shift left", Terms, Put("shiftsLeft", null, () => 0)),
            ("shifts of nobody", Terms, Put("shiftsLeft", "zz", () => 3)),
            ("a workshop that made too much", Terms, Set("shops", "produced", 1_000_000)),
            ("a workshop below 0", Terms, Set("shops", "produced", -1)),
            ("a workshop of another kind", Terms, s => { if (Row(s, "shops") is not { } p) return false; p["permit"]!["kind"] = "stock"; return true; }),
            ("a workshop without an end", Terms, s => { if (Row(s, "shops") is not { } p) return false; p["permit"]!["due"] = null; return true; }),
            ("a workshop without a cost", Terms, s => { if (Row(s, "shops") is not { } p) return false; p["permit"]!["unitCost"] = null; return true; }),
            ("a business without its books", Terms, s => { if (Row(s, "shops", p => p["company"] != null) is not { } p) return false; p.Remove("company"); return true; }),
            ("no workshop", Terms, Hole("shops")),
            ("a workshop that waits for nobody's plan", Terms, s => { if (Row(s, "shops", p => p["company"]?["supply"] != null) == null) return false; s.Remove("restocks"); return true; }),
            ("a workshop that waits for a plan that is gone", "not present", s => { if (Row(s, "shops", p => p["company"]?["supply"] != null) is not { } p) return false; p["company"]!["supply"] = "zz"; return true; }),
            ("supplies nobody planned", Terms, s => Put("restocks", "zz", () => s["restocks"]!.AsObject().First().Value!.DeepClone())(s)),
            ("supplies for a plain workshop", Terms, s =>
            {
                if (s["restocks"] is not JsonObject r || Row(s, "shops", p => p["company"] == null) is not { } plain) return false;
                r[Row(s, "plans", p => !r.ContainsKey((string)p["policy"]!["eventId"]!)) is { } free ? (string)free["policy"]!["eventId"]! : First(s, "restocks")] = (string)plain["permit"]!["eventId"]!;
                return true;
            }),
            ("goods of a workshop that isn't there", "not present", Put("production", null, () => "nowhere")),
            ("a shipment nobody ordered", Terms, s => Put("shipments", "zz", () => s["shipments"]!.AsObject().First().Value!.DeepClone())(s)),
            ("a sale nobody ships", Terms, s => Put("selling", "zz", () => s["selling"]!.AsObject().First().Value!.DeepClone())(s)),
            ("a counted sale that isn't there", Terms, s => { if (s["recognized"] is not JsonArray r) return false; r.Add("zz"); return true; }),
            ("goods of a business without their cost", Terms, s => Without(s, "bases")),
            ("a sale of a business without its cost", Terms, s => Without(s, "selling")),
            ("goods of a plain workshop with a cost", Terms, s => Moved(s, "production", "bases")),
            ("a sale of a plain workshop with a cost", Terms, s => Moved(s, "shipments", "selling")),
            ("a cost of nothing", Terms, s => Put("bases", "zz", () => s["bases"]!.AsObject().First().Value!.DeepClone())(s)),
            ("a cost below 0", Terms, s => { if (s["bases"] is not JsonObject b) return false; b.First().Value!["cost"] = -1; return true; }),
            ("a cost of no units", Terms, s => { if (s["selling"] is not JsonObject b) return false; b.First().Value!["units"] = 0; return true; }),
            ("a missing cost", Terms, Put("bases", null, () => null!)),
            ("a lease of a firm that isn't there", Terms, Set("leases", "firmId", "nowhere")),
            ("a lease the firm doesn't know", Terms, s => { if (Row(s, "firmRecords", f => f["leaseIds"]!.AsArray().Count > 0) is not { } f) return false; f["leaseIds"] = new JsonArray(); return true; }),
            ("a firm that lists somebody else's lease", Terms, s =>
            {
                if (Row(s, "firmRecords") is not { } f || Row(s, "leases", l => (string?)l["firmId"] != (string?)f["firmId"]) is not { } other) return false;
                f["leaseIds"]!.AsArray().Add((string)other["leaseId"]!);
                return true;
            }),
            ("a firm's lease that isn't there", Terms, s => { if (Row(s, "firmRecords") is not { } f) return false; f["leaseIds"]!.AsArray().Add("zz"); return true; }),
            ("a lease for nothing", Terms, Set("leases", "rent", 0)),
            ("a lease without a period", Terms, Set("leases", "period", 0)),
            ("a lease with a repair below 0", Terms, Set("leases", "repairCost", -1)),
            ("a lease that allows no delay", Terms, Set("leases", "maxMissed", 0)),
            ("a lease that allows any delay", Terms, Set("leases", "maxMissed", 101)),
            ("a lease with less than no delay", Terms, Set("leases", "missed", -1)),
            ("a lease with too much delay", Terms, s => { if (Row(s, "leases") is not { } l) return false; l["missed"] = (int)l["maxMissed"]! + 1; return true; }),
            ("a lease with rent below 0", Terms, Set("leases", "rentPaid", -1)),
            ("a lease with repairs below 0", Terms, Set("leases", "repairsPaid", -1)),
            ("a lease with oneself", Terms, s => { if (Row(s, "leases") is not { } l) return false; l["tenant"] = (string?)l["landlord"]; return true; }),
            ("a lease that goes on after a default", Terms, Set("leases", "defaulted", true, l => (bool)l["active"]!)),
            ("a firm with rent below 0", Terms, Set("firmRecords", "rentPaid", -1)),
            ("a firm with repairs below 0", Terms, Set("firmRecords", "repairsPaid", -1)),
            ("a firm with a site twice", Terms, s => { if (Row(s, "firmRecords") is not { } f) return false; f["sites"]!.AsArray().Insert(0, f["sites"]![0]!.DeepClone()); return true; }),
            ("a firm with a lease twice", Terms, s =>
            {
                if (Row(s, "firmRecords", f => f["leaseIds"]!.AsArray().Count > 0) is not { } f) return false;
                f["leaseIds"]!.AsArray().Insert(0, f["leaseIds"]![0]!.DeepClone());
                return true;
            }),
            ("a firm without a site", Terms, Set("firmRecords", "sites", new JsonArray())),
            ("a lease with another rent", Story, s =>
            {
                if (Row(s, "leases", l => (long)l["rentPaid"]! > 0) is not { } l) return false;
                l["rent"] = (long)l["rent"]! + 1;
                return true;
            }),
            ("work that is still to come", Terms, s => Put("lastWork", null, () => (long)s["tick"]! + 1)(s)),
            ("freight that is still to come", Terms, s => Put("freightTicks", null, () => (long)s["tick"]! + 1)(s)),
            ("a batch that is still to come", Terms, s => Put("batchTicks", null, () => (long)s["tick"]! + 1)(s)),
            ("a tool used before the start", Terms, Put("usedTools", null, () => -1)),
            ("a tool used later", Terms, s => Put("batchTools", null, () => (long)s["tick"]! + 1)(s)),
            ("lots in another order", Order, s =>
            {
                if (s["lots"] is not JsonArray { Count: > 1 } rows) return false;
                var first = rows[0]!;
                rows.RemoveAt(0);
                rows.Add(first);
                return true;
            }),
            ("an empty list", Order, s => { if (s.ContainsKey("bids")) return false; s["bids"] = new JsonArray(); return true; }),
            ("a standing offer that is gone", Order, s =>
            {
                if (Row(s, "offers", o => Row(s, "policies", p => (string?)p["eventId"] == (string?)o["id"]) != null) is not { } o) return false;
                s["offers"]!.AsArray().Remove(o);
                if (s["offers"]!.AsArray().Count == 0) s.Remove("offers");
                return true;
            })
        ];
        foreach (var (name, reason, change) in edits)
            Refused(samples, name, reason, (book, _) => change(book["state"]!.AsObject()));

        // The trades and the payments next to the state.
        static JsonObject? Entry(JsonObject book, Func<JsonObject, bool> fits) => book["events"]!.AsArray().Select(e => e!["input"]!.AsObject()).FirstOrDefault(fits);
        Refused(samples, "a trade twice", "Duplicate trade", (book, _) =>
        {
            var events = book["events"]!.AsArray();
            events.Insert(0, events[0]!.DeepClone());
            book["state"]!["trades"] = events.Count;
            return true;
        });
        Refused(samples, "no trade", Terms, (book, _) =>
        {
            book["events"]!.AsArray().Insert(0, null);
            return true;
        });
        Refused(samples, "a trade before the one before it", Terms, (book, _) =>
        {
            var events = book["events"]!.AsArray();
            events[0]!["input"]!["tick"] = (long)events[^1]!["input"]!["tick"]! + 1;
            return true;
        });
        Refused(samples, "a trade without a name", "Invalid", (book, _) =>
        {
            Entry(book, t => (string?)t["kind"] == "stock")!["eventId"] = "";
            return true;
        });
        Refused(samples, "a higher wage than was paid", Payment, (book, _) =>
        {
            if (Entry(book, t => (string?)t["kind"] == "wage") is not { } wage) return false;
            wage["price"] = (long)wage["price"]! + 1;
            return true;
        });
        Refused(samples, "a payment without its trade", Surplus, (book, _) =>
        {
            // A tax leaves nothing behind in the trade book.
            var events = book["events"]!.AsArray();
            if (events.SkipLast(1).FirstOrDefault(e => (string?)e!["input"]!["kind"] == "tax") is not { } tax) return false;
            events.Remove(tax);
            book["state"]!["trades"] = events.Count;
            return true;
        });
        Refused(samples, "a trade that was never paid", Payment, (book, _) =>
        {
            var events = book["events"]!.AsArray();
            if (events.FirstOrDefault(e => (string?)e!["input"]!["kind"] == "tax") is not { } tax) return false;
            var second = tax.DeepClone();
            second["input"]!["eventId"] = "zz";
            second["input"]!["tick"] = (long)events[^1]!["input"]!["tick"]!;
            events.Add(second);
            book["state"]!["trades"] = events.Count;
            return true;
        });
        // Without the new checksum nothing gets that far.
        var sample = samples[^1];
        foreach (string part in new[] { "state", "events" })
        {
            var book = JsonNode.Parse(sample.Book)!.AsObject();
            if (part == "state") book["state"]!["usesAccounts"] = false;
            else book["events"]![0]!["input"]!["units"] = 77;
            Require(Try(sample, book.ToJsonString()) is { } why && why.Contains(Seal, StringComparison.Ordinal), $"An edit of the {part} passed with the old checksum.");
        }
        Require(Try(sample with { World = "elsewhere" }, sample.Book)?.Contains(Seal, StringComparison.Ordinal) == true, "A state from another world was accepted.");
        Require(Try(sample, sample.Book, bank: false)?.Contains(Terms, StringComparison.Ordinal) == true, "Trades with payments were opened without accounts.");
    }

    private static void Refused(List<Sample> samples, string name, string reason, Func<JsonObject, JsonObject, bool> edit)
    {
        foreach (var sample in samples)
        {
            var book = JsonNode.Parse(sample.Book)!.AsObject();
            if (!edit(book, book["state"]!.AsObject())) continue;
            string text = book.ToJsonString();
            try
            {
                var image = JsonSerializer.Deserialize<CommerceImage>(text, WithEmptyRows)!;
                book["state"]!["digest"] = Commerce.StateDigest(sample.World, image.Events, image.State!);
            }
            catch (JsonException) { throw new Exception($"Setup: {name} can't even be read."); }
            string? why = Try(sample, book.ToJsonString());
            Require(why?.Contains(reason, StringComparison.Ordinal) == true, $"A book with {name} must be refused with '{reason}', got '{why ?? "opened"}'.");
            return;
        }
        throw new Exception($"Setup: no book for {name}.");
    }

    // A save with an empty row is refused before it gets this far (#514). Here the trades have to notice it themselves.
    private static readonly JsonSerializerOptions WithEmptyRows = new(EngineSession.Json) { TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver() };

    private static string? Try(Sample sample, string book, bool bank = true)
    {
        try
        {
            var ledger = bank ? AccountLedger.Restore(JsonSerializer.Deserialize<LedgerImage>(sample.Bank, EngineSession.Json)!, null) : null;
            Commerce.Restore(JsonSerializer.Deserialize<CommerceImage>(book, WithEmptyRows)!, ledger, sample.World);
            return null;
        }
        catch (InvalidDataException e)
        {
            return $"{e.Message} {e.InnerException?.Message}";
        }
    }

    private static HostManifest Manifest(int? keep, string? encoding = "br2") =>
        new(1, "trade-state", ["actorIds", "accountIds", "openingBalances", "witnesses"], ["identity", "social", "economy", "commerce", "institutions"])
        { CheckpointEncoding = encoding, Compaction = keep is int n ? new CompactionPolicy { RetainTrades = n } : null };

    private static EngineSession Village(int? keep, string slot, string? encoding = "br2") => VillageOf(Manifest(keep, encoding), slot);

    private static EngineSession VillageOf(HostManifest manifest, string slot)
    {
        var game = EngineSession.Connect(manifest, slot);
        foreach (string who in new[] { "olga", "hein", "mara", "cato" })
        {
            game.BindActor(new(who, who, "person", Capabilities: ["paidWork", "witness"]));
            game.OpenAccount(new(who, "coin", 500));
        }
        Trade[] trades =
        [
            new("wood", "stock", "olga", 0, Site: "farm", Good: "wood", Units: 9),
            new("saw", "stock", "olga", 0, Site: "farm", Good: "saw", Units: 1),
            new("ale", "stock", "mara", 0, Site: "farm", Good: "ale", Units: 5),
            new("sale", "offer", "mara", 1, "ale", Units: 4, Price: 6),
            new("order", "buy", "hein", 1, "sale", "cato", "town", "ale", 2, 6, 1, 9),
            new("fetch", "pickup", "cato", 2, "order", Site: "farm"),
            new("loan", "loan", "mara", 2, Other: "cato", Price: 40, Due: 30, InterestBps: 500),
            new("some", "repay", "cato", 3, "loan", Price: 10),
            new("tip", "wage", "hein", 3, Other: "cato", Price: 3)
        ];
        foreach (var trade in trades) Require(game.Trade(trade), $"Setup: {trade.EventId}.");
        return game;
    }

    private static string Show(EngineSession game) => JsonSerializer.Serialize(new { trade = game.ReadTrade(), money = new[] { "olga", "hein", "mara", "cato" }.Select(w => game.Balance(w)) });

    private static JsonObject Payload(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int start = Array.IndexOf(raw, (byte)'\n') + 33;
        Stream text = new MemoryStream(raw, start, raw.Length - start);
        if (!raw.AsSpan().StartsWith("SocietySim.Host/1\n"u8)) text = new BrotliStream(text, CompressionMode.Decompress);
        using (text) return JsonNode.Parse(text)!.AsObject();
    }

    private static bool HasState(string slot) => Payload(slot)["commerce"]!["state"] != null;

    private static void Options(string root)
    {
        Require(ModuleCatalog.Describe().Single(m => m.Id == "commerce").TradeStateVersion == 2, "Hosts must be able to see that old trades go.");
        Require(ModuleCatalog.Check(Manifest(0) with { RequiresCapabilities = new() { ["tradeState"] = 2 } }).Ready, "A host can't ask for tradeState 2.");
        Require(!ModuleCatalog.Check(Manifest(0) with { RequiresCapabilities = new() { ["tradeState"] = 3 } }).Ready, "tradeState 3 doesn't exist.");
        foreach (int keep in new[] { -1, 100_001 })
            Require(ModuleCatalog.Check(Manifest(keep)).Problems.Any(p => p.Code == "invalidCompaction" && p.Detail.Contains("retainTrades", StringComparison.Ordinal)), $"retainTrades {keep} was accepted.");
        foreach (int keep in new[] { 0, 100_000 }) Require(ModuleCatalog.Check(Manifest(keep)).Ready, $"retainTrades {keep} was refused.");

        string without = Path.Combine(root, "without.sim"), with = Path.Combine(root, "with.sim");
        using (var game = Village(null, without)) game.Save();
        Require(!HasState(without), "Without the option a save must stay as it was.");
        string shown, kept;
        using (var game = Village(0, with))
        {
            shown = Show(game);
            game.Save();
        }
        Require(HasState(with), "The option must save the trade state.");
        byte[] first = File.ReadAllBytes(with);
        // Repeats are still known, and changed ones refused.
        using (var game = EngineSession.Connect(Manifest(0), with))
        {
            Require(Show(game) == shown, "Reopening changed something.");
            var loan = new Trade("loan", "loan", "mara", 2, Other: "cato", Price: 40, Due: 30, InterestBps: 500);
            Require(!game.Trade(loan), "A repeat counted again.");
            try { game.Trade(loan with { Price = 41 }); Require(false, "A changed repeat was accepted."); }
            catch (ArgumentException) { }
            using (var fork = game.Fork())
            {
                Require(fork.Trade(new("eat", "consume", "olga", 4, "wood", Units: 1)), "A fork can't trade.");
                Require(fork.ReadTrade().Lots.Single(l => l.Id == "wood").Units == 8, "A fork shows something else.");
            }
            Require(Show(game) == shown, "Repeats or a fork changed something.");
        }
        // Once saved it stays, also without the option and while commerce is switched off.
        string closed = Path.Combine(root, "closed.sim");
        File.Copy(with, closed);
        using (var game = EngineSession.Connect(Manifest(null), closed))
        {
            Require(game.Trade(new("town", "move", "cato", 4, "order", Site: "town")) && game.Trade(new("there", "deliver", "cato", 5, "order", Units: 2)), "Trading must go on.");
            Require(game.Trade(new("rest", "repay", "cato", 5, "loan", Price: game.ReadTrade().Agreements.Single().Balance)), "The loan can't be repaid.");
            kept = Show(game);
            game.Save();
        }
        Require(HasState(closed), "Without the option the next save lost the state.");
        var off = Manifest(null) with { Enable = ["identity", "social", "economy"] };
        using (var game = EngineSession.Connect(Manifest(null), closed))
        {
            Require(Show(game) == kept, "The later trades are gone.");
            game.Configure(off);
            game.Save();
        }
        Require(HasState(closed), "Switching commerce off lost the state.");
        using (var game = EngineSession.Connect(off, closed))
        {
            game.Configure(Manifest(null));
            Require(Show(game) == kept, "Commerce came back with something else.");
        }

        // Worlds from before get it with their next save.
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string old = Path.Combine(root, $"old-{encoding ?? "plain"}.sim");
            using (var game = Village(null, old, encoding)) game.Save();
            using (var game = EngineSession.Connect(Manifest(0), old))
            {
                Require(Show(game) == shown, $"An older {encoding ?? "plain"} world shows something else.");
                game.Save();
            }
            Require(HasState(old), $"An older {encoding ?? "plain"} world got no state.");
            using (var game = EngineSession.Connect(Manifest(0), old)) Require(Show(game) == shown, "It opens as something else.");
        }
        // Only br2 has it.
        var state = Payload(with)["commerce"]!["state"]!;
        foreach (string? encoding in new[] { null, "br1" })
        {
            string slot = Path.Combine(root, $"other-{encoding ?? "plain"}.sim");
            Require(!ModuleCatalog.Check(Manifest(0, encoding)).Ready, $"retainTrades was accepted for {encoding ?? "plain"} saves.");
            using (var game = Village(null, slot, encoding)) game.Save();
            SaveEdits.Refuse(Manifest(null, encoding), slot, "Unexpected epoch metadata", save => save["commerce"]!["state"] = state.DeepClone());
        }
        // Damage reaches the same checks in a whole save.
        SaveEdits.Refuse(Manifest(0), with, Seal, save => save["commerce"]!["state"]!["digest"] = "", seal: false);
        SaveEdits.Refuse(Manifest(0), with, Terms, save => save["commerce"]!["state"]!["lots"]![0]!["units"] = 0);
        SaveEdits.Refuse(Manifest(0), with, Seal, save => save["commerce"]!["state"]!["version"] = 2);
        Require(first.AsSpan().StartsWith("SocietySim.Host/E\n"u8), "Setup: this isn't a br2 save.");
    }

    // Settling an estate works on a second book, made from what a save would hold.
    private static void Estate(string root)
    {
        string[] shown = new string[2];
        for (int i = 0; i < 2; i++)
        {
            int? keep = i == 0 ? null : 0;
            string slot = Path.Combine(root, $"estate-{i}.sim");
            var game = Village(keep, slot);
            try
            {
                game.OpenAccount(new("fund", "coin", 0));
                game.RecordSocial(new("found", 4, "mara", "found", Subject: "guild"));
                foreach (string who in new[] { "olga", "hein" })
                {
                    game.RecordSocial(new($"join-{who}", 4, who, "join", Subject: "guild"));
                    game.RecordSocial(new($"vote-{who}", 4, who, "support", Subject: "guild", Other: "mara"));
                }
                game.Govern(new("charter", 4, "guild", "mara", "charter", Site: "town", Account: "fund"));
                game.Govern(new("give", 4, "guild", "mara", "contribute", Amount: 2, Reference: "fund"));
                game.Govern(new("help", 4, "guild", "mara", "volunteer"));
                game.Govern(new("child", 4, "guild", "mara", "dependent", Other: "hein"));
                game.Govern(new("will", 4, "guild", "olga", "nominate", Other: "hein"));
                game.Govern(new("grown", 4, "guild", "mara", "mature", Other: "hein"));
                game.Govern(new("yes", 4, "guild", "hein", "acceptEstate", Other: "olga", Reference: "will"));
                Require(game.Govern(new("end", 5, "guild", "olga", "settleEstate", Other: "hein", Reference: "will", Amount: 500)), "The estate wasn't settled.");
                var lots = game.ReadTrade().Lots;
                Require(lots.Count(l => l.Owner == "hein" && l.Good is "wood" or "saw") == 2 && lots.All(l => l.Owner != "olga"), "The heir didn't get the goods.");
                game.Save();
                game.Dispose();
                game = EngineSession.Connect(Manifest(keep), slot);
                Require(HasState(slot) == (keep != null), "Only the option saves the state.");
                var view = game.ReadTrade();
                shown[i] = JsonSerializer.Serialize(new { view.Tick, lots = view.Lots.OrderBy(l => l.Id, StringComparer.Ordinal), view.Orders, view.Agreements, money = game.Balance("hein") });
            }
            finally { game.Dispose(); }
        }
        Require(shown[0] == shown[1], $"The option changed an estate:\n{shown[0]}\n{shown[1]}");
    }
}
