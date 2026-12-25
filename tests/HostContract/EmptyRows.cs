#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>#514: a save with null in place of a row is refused like any other broken save, whichever list the row is in.</summary>
internal static class EmptyRowsContract
{
    private static readonly string?[] Encodings = [null, "br1", "br2"];
    // Some of the names in a save are numbers, so this fits everywhere.
    private const string Name = "1";
    private static readonly JsonSerializerOptions Parts = new(EngineSession.Json) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        EveryList();
        OnlyIdentity(directory);
    }

    /// <summary>A save made up of one row in every list a save can have. What's in it makes no sense, but it can be read.</summary>
    private static void EveryList()
    {
        var type = typeof(EngineSession).GetNestedType("Image", BindingFlags.NonPublic)!;
        var full = Filled(type, [])!;
        Require(JsonSerializer.Deserialize(full, type, EngineSession.Json) != null, "Setup: it can be read.");
        var rows = new List<string>();
        Rows(full, "", rows);
        foreach (string row in new[] { "/civic/0", "/identities/0", "/commerce/events/0", "/behavior/autonomy/minds/0/sightings/0/exits/0", "/behavior/autonomy/minds/0/sightings/0/targets/0" })
            Require(rows.Contains(row), $"Setup: {row} is one of the {rows.Count} rows.");
        Require(rows.Count > 350 && rows.Any(r => r.EndsWith("/1", StringComparison.Ordinal)), $"Setup: only {rows.Count} rows, such as {string.Join(" ", rows.Take(5))}.");
        var wrong = new ConcurrentBag<string>();
        void Try(string row, bool before)
        {
            var save = full.DeepClone();
            if (!Replace(save, row, before)) return;
            foreach (var encoding in before ? [null] : Encodings)
                if (Refusal(save, encoding) is var got && got != "Invalid checkpoint content or encoding. > A row is empty.") wrong.Add($"{row} ({encoding ?? "plain"}{(before ? ", with a good one after it" : "")}): {got}");
        }
        Parallel.ForEach(rows, row => { Try(row, false); Try(row, true); });
        Require(wrong.IsEmpty, $"{wrong.Count} of {rows.Count * Encodings.Length} saves weren't refused as they should, such as {string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(5))}");
    }

    /// <summary>The save from the issue: a world that only has identity, and an empty row for a module that's off.</summary>
    private static void OnlyIdentity(string directory)
    {
        foreach (var encoding in Encodings)
        {
            var manifest = new HostManifest(1, "empty", ["actorIds"], ["identity"]) { CheckpointEncoding = encoding };
            string slot = Path.Combine(directory, $"identity-{encoding}.sim");
            using (var game = EngineSession.Connect(manifest, slot))
            {
                game.BindActor(new("body", "ann", "carrier"));
                game.Save();
            }
            string before = WithoutEpoch(slot);
            SaveEdits.Refuse(manifest, slot, "A row is empty.", save => save["civic"] = new JsonArray((JsonNode?)null));
            SaveEdits.Refuse(manifest, slot, "A row is empty.", save => save["identities"]!.AsArray().Add((JsonNode?)null));
            // No list at all is something else. That module hasn't been used yet.
            SaveEdits.Open(manifest, slot, save => save["civic"] = null);
            using (var game = EngineSession.Connect(manifest, slot)) game.Save();
            Require(WithoutEpoch(slot) == before, $"{encoding ?? "plain"}: a save without empty rows stays the same: {before} and {WithoutEpoch(slot)}.");
        }
    }

    /// <summary>A shortened save counts how often it was written. Everything else has to stay.</summary>
    private static string WithoutEpoch(string slot)
    {
        var save = SaveEdits.Read(slot);
        save.Remove("epoch");
        return save.ToJsonString();
    }

    private static string? Refusal(JsonNode save, string? encoding)
    {
        byte[] body = Encoding.UTF8.GetBytes(save.ToJsonString());
        if (encoding != null)
        {
            using var packed = new MemoryStream();
            using (var brotli = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true)) brotli.Write(body);
            body = packed.ToArray();
        }
        byte[] header = Encoding.UTF8.GetBytes($"SocietySim.Host/{encoding switch { null => "1", "br1" => "B", _ => "E" }}\n");
        try
        {
            using var game = EngineSession.OpenFromBytes(new(1, "x", ["actorIds"], ["identity"]) { CheckpointEncoding = encoding }, [.. header, .. SHA256.HashData(body), .. body]);
            return "opened";
        }
        catch (InvalidDataException e) { return e.Message + " > " + e.InnerException?.Message; }
        catch (Exception e) { return e.GetType().Name; }
    }

    /// <summary>One value of this type, with one row in every list. A list inside a row of its own kind stays empty.</summary>
    private static JsonNode? Filled(Type type, Type[] around)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        var info = Parts.GetTypeInfo(type);
        if (info.Kind == JsonTypeInfoKind.Object)
        {
            if (around.Contains(type)) return null;
            var made = new JsonObject();
            foreach (var part in info.Properties)
                if (Filled(part.PropertyType, [.. around, type]) is { } value) made[part.Name] = value;
            return made;
        }
        if (info.Kind == JsonTypeInfoKind.Enumerable)
            return Filled(info.ElementType!, around) is { } row ? new JsonArray(row) : new JsonArray();
        if (info.Kind == JsonTypeInfoKind.Dictionary)
            return Filled(info.ElementType!, around) is { } value ? new JsonObject { [Name] = value } : new JsonObject();
        if (type == typeof(string)) return "x";
        if (type == typeof(bool)) return true;
        return type == typeof(JsonElement) ? new JsonObject() : 1;
    }

    /// <summary>Every row of every list, and every entry that has a name. Numbers can't be empty anyway, so those are left out.</summary>
    private static void Rows(JsonNode? node, string path, List<string> rows)
    {
        if (node is JsonObject parts)
            foreach (var (name, value) in parts)
            {
                if (name == Name && value!.GetValueKind() is not (JsonValueKind.Number or JsonValueKind.True)) rows.Add($"{path}/{name}");
                Rows(value, $"{path}/{name}", rows);
            }
        else if (node is JsonArray list)
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i]!.GetValueKind() != JsonValueKind.Number) rows.Add($"{path}/{i}");
                Rows(list[i], $"{path}/{i}", rows);
            }
    }

    /// <summary>Leaves the row empty, or puts an empty one before it. Returns false if there's no order, because entries have names.</summary>
    private static bool Replace(JsonNode save, string row, bool before)
    {
        var steps = row.Split('/')[1..];
        JsonNode at = save;
        foreach (string step in steps[..^1]) at = at is JsonArray list ? list[int.Parse(step)]! : at[step]!;
        if (at is not JsonArray rows)
        {
            at[steps[^1]] = null;
            return !before;
        }
        if (before) rows.Insert(int.Parse(steps[^1]), null);
        else rows[int.Parse(steps[^1])] = null;
        return true;
    }
}
