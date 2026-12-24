#nullable enable
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static partial class SavedTradeStateContract
{
    /// <summary>
    /// Takes away a row or changes a value, one at a time, for every kind of row and value a state has.
    /// As long as every trade is there, none of it can pass.
    /// </summary>
    private static void EveryChange(List<Sample> samples)
    {
        var opened = Opening(samples, 300);
        Require(opened.Length == 0, $"{opened.Length} changed states opened, such as {string.Join("; ", opened.Take(5).Select(o => o.Where))}");
    }

    private static (string Name, string Where)[] Opening(List<Sample> samples, int atLeast)
    {
        int most = int.Parse(Environment.GetEnvironmentVariable("TRADE_STATE_CHANGES") ?? "3");
        var all = new List<(Sample Sample, string Name, string Where, Action<JsonNode> Do)>();
        foreach (var sample in samples)
        {
            var changes = new List<(string, string, Action<JsonNode>)>();
            Changes(JsonNode.Parse(sample.Book)!["state"]!, "", "", n => n, changes);
            all.AddRange(changes.Select(c => (sample, c.Item1, c.Item2, c.Item3)));
        }
        var kinds = all.GroupBy(c => c.Name, StringComparer.Ordinal).ToArray();
        Require(kinds.Length > atLeast, $"Setup: only {kinds.Length} kinds of changes.");
        // Some from the start, the middle and the end.
        var picked = kinds.SelectMany(k => k.Where((_, i) => k.Count() <= most || i * (long)most / k.Count() != (i - 1) * (long)most / k.Count() || i == 0));
        var opened = new ConcurrentBag<(string Name, string Where)>();
        Parallel.ForEach(picked, c =>
        {
            var book = JsonNode.Parse(c.Sample.Book)!.AsObject();
            c.Do(book["state"]!);
            if (Sealed(c.Sample, book) is { } text && Try(c.Sample, text) == null) opened.Add((c.Name, $"{c.Sample.World}{c.Where}"));
        });
        return [.. opened.OrderBy(o => o.Where, StringComparer.Ordinal)];
    }

    // What only trades that are gone could tell. A change to anything else is noticed, also without them.
    private static readonly string[] OnlyOldTradesKnew = [
        "applications -", "authorizations -", "bases", "batchTicks", "batchTools", "bids -", "caravanCargo.condition", "carriers -", "crewPool.condition",
        "deliveries.carrier", "deliveries.condition", "deliveries.picked", "deliveries.site", "firmRecords", "firms -", "freightTicks", "lastWork",
        "leases.active", "leases.repairsPaid", "loans.balance", "loans.defaulted", "lots", "nextDrop", "offers -", "offers.units", "plans.failed", "plans.hire",
        "plans.pickup", "plans.remaining", "policies -", "policies.units", "production -", "recognized -", "selling", "served", "shiftsLeft",
        "shipments -", "shops.closed", "shops.company", "shops.expenses", "shops.produced", "shops.revenue", "shortages -", "shortages.buyers -", "usedTools"];

    private static void EveryChangeAfterDropping()
    {
        var samples = BooksWithoutOldTrades();
        foreach (var sample in samples) Require(Try(sample, sample.Book) == null, $"Setup: {sample.World} opens. {Try(sample, sample.Book)}");
        var opened = Opening(samples, 200).Where(o => !OnlyOldTradesKnew.Any(k => o.Name.StartsWith(k, StringComparison.Ordinal))).ToArray();
        Require(opened.Length == 0, $"{opened.Length} changed states opened without old trades, such as {string.Join("; ", opened.Take(5).Select(o => o.Where))}");
    }

    private static List<Sample> BooksWithoutOldTrades()
    {
        var samples = new ConcurrentBag<(int Seed, int Step, Sample Sample)>();
        Parallel.ForEach(Enumerable.Range(0, 12), seed =>
        {
            var town = new Town($"gone{seed}");
            Settle(town.Bank);
            town.Book.KeepState(new[] { 0, 5, 50 }[seed % 3]);
            var trader = new Trader(seed);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int step = 0; step < 900; step++)
            {
                foreach (var trade in trader.Next(town)) town.Do(trade);
                if (step % 5 != 4 || town.Book.DroppedCount == 0) continue;
                string save = town.Save();
                int before = seen.Count;
                Collect(JsonNode.Parse(save)!["state"]!, "", seen);
                if (seen.Count > before || step % 300 == 299) samples.Add((seed, step, new($"gone{seed}", save, town.SaveBank())));
            }
        });
        return [.. samples.OrderBy(s => s.Seed).ThenBy(s => s.Step).Select(s => s.Sample)];
    }

    /// <summary>
    /// Changes every value of the trades that are left. What a trade says about something that's over may pass,
    /// but opening never crashes on it, and no trade can have a negative amount.
    /// </summary>
    private static void EveryTradeAfterDropping()
    {
        var all = new List<(Sample Sample, string Name, string Book)>();
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var sample in BooksWithoutOldTrades())
        {
            var events = JsonNode.Parse(sample.Book)!["events"]!.AsArray();
            for (int i = 0; i < events.Count; i++)
            {
                var changes = new List<(string, string, Action<JsonNode>)>();
                Changes(events[i]!, "", "", n => n, changes);
                foreach (var (name, _, edit) in changes)
                {
                    string kind = $"{(string)events[i]!["input"]!["kind"]!}: {name}";
                    if ((count[kind] = count.GetValueOrDefault(kind) + 1) > 3) continue;
                    var book = JsonNode.Parse(sample.Book)!.AsObject();
                    var trade = book["events"]!.AsArray()[i]!;
                    edit(trade);
                    if (trade["input"] is JsonObject input && input.Any(v => v.Value?.GetValueKind() == JsonValueKind.Number && v.Value.ToJsonString()[0] == '-')) kind += ", negative";
                    if (Sealed(sample, book) is { } text) all.Add((sample, kind, text));
                }
            }
        }
        Require(count.Count > 1000, $"Setup: only {count.Count} kinds of changed trades.");
        var wrong = new ConcurrentBag<string>();
        Parallel.ForEach(all, c =>
        {
            try { if (Try(c.Sample, c.Book) == null && c.Name.EndsWith("negative", StringComparison.Ordinal)) wrong.Add($"{c.Name} opened"); }
            catch (Exception e) { wrong.Add($"{c.Name} {e.GetType().Name}"); }
        });
        Require(wrong.IsEmpty, $"{wrong.Count} changed trades weren't refused, such as {string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(5))}");
    }

    /// <summary>Takes away a payment, makes one up or changes one, for every kind of trade that pays.</summary>
    private static void EveryPayment(List<Sample> books)
    {
        foreach (bool gone in new[] { false, true })
        {
            var all = new List<(Sample Sample, string Name, string Bank)>();
            foreach (var sample in gone ? BooksWithoutOldTrades() : books)
            {
                var trades = JsonNode.Parse(sample.Book)!["events"]!.AsArray().ToDictionary(e => AccountLedger.TransferKey((string)e!["input"]!["eventId"]!), e => e!.AsObject());
                string[] ids = [.. JsonNode.Parse(sample.Bank)!["transfers"]!.AsArray().Select(p => (string?)p!["port"] == "trade" ? (string)p["eventId"]! : "")];
                for (int i = 0; i < ids.Length; i++)
                {
                    if (ids[i].Length == 0) continue;
                    bool carrier = ids[i].EndsWith("/pay", StringComparison.Ordinal);
                    var trade = trades[carrier ? ids[i][..^4] : ids[i]];
                    // Whether the save still has the trade this one goes back to.
                    string kind = (string)trade["input"]!["kind"]!, about = (string?)trade["input"]!["reference"] is { } id && !trades.ContainsKey(AccountLedger.TransferKey(id)) ? $"{kind} for something gone" : kind;
                    if (carrier) about += ", carrier";
                    foreach (var (what, edit) in PaymentEdits)
                    {
                        var bank = JsonNode.Parse(sample.Bank)!;
                        var rows = bank["transfers"]!.AsArray();
                        if (edit(rows, i)) all.Add((sample, $"{about}: {what}", bank.ToJsonString()));
                    }
                }
            }
            var kinds = all.GroupBy(c => c.Name, StringComparer.Ordinal).ToArray();
            Require(kinds.Length > 100, $"Setup: only {kinds.Length} kinds of changed payments.");
            var opened = new ConcurrentBag<string>();
            Parallel.ForEach(kinds.SelectMany(k => k.Take(4).Concat(k.TakeLast(4)).Distinct()), c =>
            {
                try
                {
                    if (Try(c.Sample with { Bank = c.Bank }, c.Sample.Book) == null && !(gone && OnlyOldTradesKnewPayment.Any(k => c.Name.StartsWith(k, StringComparison.Ordinal)))) opened.Add($"{c.Sample.World} {c.Name}");
                }
                // The accounts themselves don't add up.
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or ArgumentException or OverflowException) { }
            });
            Require(opened.IsEmpty, $"{opened.Count} changed payments passed{(gone ? " without old trades" : "")}, such as {string.Join("; ", opened.Order(StringComparer.Ordinal).Take(5))}");
        }
    }

    // The price of an order, and who sold or bought it, once the order or the offer is gone.
    private static readonly string[] OnlyOldTradesKnewPayment = [
        "deliver for something gone: one coin", "deliver for something gone: from", "deliver for something gone: to", "deliver for something gone, carrier: one coin",
        "deliver for something gone, carrier: missing", "deliver: to", "cancel for something gone: one coin", "source: one coin", "supplierFailed: one coin"];

    private static readonly (string, Func<JsonArray, int, bool>)[] PaymentEdits =
    [
        ("missing", (rows, i) => { rows.RemoveAt(i); return true; }),
        ("one coin more", (rows, i) => { rows[i]!["amount"] = (long)rows[i]!["amount"]! + 1; return true; }),
        ("one coin less", (rows, i) => { rows[i]!["amount"] = (long)rows[i]!["amount"]! - 1; return (long)rows[i]!["amount"]! > 0; }),
        ("from somebody else", (rows, i) => { rows[i]!["from"] = Another(rows[i]!); return true; }),
        ("to somebody else", (rows, i) => { rows[i]!["to"] = Another(rows[i]!); return true; }),
        ("for another order", (rows, i) => { bool order = rows[i]!["order"] != null; rows[i]!["order"] = "e0x"; return order; }),
        ("held or not", (rows, i) => { bool order = rows[i]!["order"] != null; if (order) rows[i]!["hold"] = !(bool)rows[i]!["hold"]!; return order; }),
        ("paid a carrier, too", (rows, i) =>
        {
            string id = (string)rows[i]!["eventId"]!;
            if (id.EndsWith("/pay", StringComparison.Ordinal) || i + 1 < rows.Count && (string?)rows[i + 1]!["eventId"] == id + "/pay") return false;
            var pay = rows[i]!.DeepClone();
            pay["eventId"] = id + "/pay";
            rows.Insert(i + 1, pay);
            return true;
        })
    ];

    private static string Another(JsonNode payment) => People.First(p => p != (string?)payment["from"] && p != (string?)payment["to"]);

    // Nothing when a row lacks something it can't do without, or when what's gone is what counts without it.
    private static string? Sealed(Sample sample, JsonObject book)
    {
        CommerceImage image;
        try { image = JsonSerializer.Deserialize<CommerceImage>(book.ToJsonString(), EngineSession.Json)!; }
        catch (JsonException) { return null; }
        string digest = Commerce.StateDigest(sample.World, image.Events, image.State!);
        if (digest == (string?)book["state"]!["digest"]) return null;
        book["state"]!["digest"] = digest;
        return book.ToJsonString();
    }

    private static void Changes(JsonNode node, string name, string where, Func<JsonNode, JsonNode> find, List<(string, string, Action<JsonNode>)> into)
    {
        if (node is JsonArray rows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                int k = i;
                into.Add(($"{name} -", $"{where}[{rows[k]!.ToJsonString()}]", root =>
                {
                    var list = find(root).AsArray();
                    list.RemoveAt(k);
                    // Nothing is saved as nothing at all.
                    if (list.Count == 0 && list.Parent is JsonObject owner && name is not ("shortages.buyers" or "firmRecords.sites" or "firmRecords.leaseIds")) owner.Remove(list.GetPropertyName());
                }));
                if (rows[k] is JsonObject row) Changes(row, name, $"{where}[{k}]", root => find(root).AsArray()[k]!, into);
            }
            return;
        }
        foreach (var (key, value) in node.AsObject())
        {
            bool map = Maps.Contains(name) || name == "shops.company.costs";
            string deeper = map ? name : name.Length == 0 ? key : $"{name}.{key}", there = $"{where}.{key}";
            // How many trades to keep is the host's decision.
            if (deeper is "retain" or "digest" or "version" or "trades" or "tick" or "usesAccounts") continue;
            if (map || value is not (JsonObject or JsonArray))
                into.Add(($"{deeper} -", there, root =>
                {
                    var row = find(root).AsObject();
                    row.Remove(key);
                    if (map && row.Count == 0 && row.Parent is JsonObject owner && name != "shops.company.costs") owner.Remove(row.GetPropertyName());
                }));
            if (value is JsonObject or JsonArray) Changes(value, deeper, there, root => find(root)[key]!, into);
            else if (value is JsonValue v)
                foreach (var (sign, other) in Others(v))
                    into.Add(($"{deeper} {sign}", $"{there} {v.ToJsonString()} -> {other.ToJsonString()}", root => find(root)[key] = other.DeepClone()));
        }
    }

    private static IEnumerable<(string, JsonNode)> Others(JsonValue v) => v.GetValueKind() switch
    {
        JsonValueKind.True or JsonValueKind.False => [("!", JsonValue.Create(!v.GetValue<bool>()))],
        JsonValueKind.Number => [("+1", JsonValue.Create(decimal.Parse(v.ToJsonString()) + 1)), ("-1", JsonValue.Create(decimal.Parse(v.ToJsonString()) - 1))],
        _ => [("other", JsonValue.Create("zz"))]
    };
}
