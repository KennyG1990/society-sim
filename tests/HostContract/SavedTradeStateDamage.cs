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
        int most = int.Parse(Environment.GetEnvironmentVariable("TRADE_STATE_CHANGES") ?? "3");
        var all = new List<(Sample Sample, string Name, string Where, Action<JsonNode> Do)>();
        foreach (var sample in samples)
        {
            var changes = new List<(string, string, Action<JsonNode>)>();
            Changes(JsonNode.Parse(sample.Book)!["state"]!, "", "", n => n, changes);
            all.AddRange(changes.Select(c => (sample, c.Item1, c.Item2, c.Item3)));
        }
        var kinds = all.GroupBy(c => c.Name, StringComparer.Ordinal).ToArray();
        Require(kinds.Length > 300, $"Setup: only {kinds.Length} kinds of changes.");
        // Some from the start, the middle and the end.
        var picked = kinds.SelectMany(k => k.Where((_, i) => k.Count() <= most || i * (long)most / k.Count() != (i - 1) * (long)most / k.Count() || i == 0));
        var opened = new ConcurrentBag<string>();
        Parallel.ForEach(picked, c =>
        {
            var book = JsonNode.Parse(c.Sample.Book)!.AsObject();
            c.Do(book["state"]!);
            if (Sealed(c.Sample, book) is { } text && Try(c.Sample, text) == null) opened.Add($"{c.Sample.World}{c.Where}");
        });
        Require(opened.IsEmpty, $"{opened.Count} changed states opened, such as {string.Join("; ", opened.Order(StringComparer.Ordinal).Take(5))}");
    }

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
            if (deeper is "digest" or "version" or "trades" or "tick" or "usesAccounts") continue;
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
