#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Edits a save and expects the engine to refuse it for a named reason. Every checksum is recomputed after the edit,
/// so the edit reaches the check it was written for.
/// </summary>
internal static class SaveEdits
{
    /// <param name="reason">Part of the message of the check that must refuse the edit.</param>
    /// <param name="seal">False when the edit is about the section's own checksum.</param>
    internal static void Refuse(HostManifest manifest, string slot, string reason, Action<JsonObject> edit, bool seal = true)
    {
        string? refused = TryOpen(manifest, slot, edit, seal);
        if (refused?.Contains(reason, StringComparison.Ordinal) != true)
            throw new Exception($"Expected an edited save to be refused with '{reason}', got '{refused ?? "opened"}'.");
    }

    internal static void Open(HostManifest manifest, string slot, Action<JsonObject> edit, Action<EngineSession>? use = null)
    {
        if (TryOpen(manifest, slot, edit, true, use) is { } refused)
            throw new Exception($"Expected an edited save to open, got '{refused}'.");
    }

    private static string? TryOpen(HostManifest manifest, string slot, Action<JsonObject> edit, bool seal, Action<EngineSession>? use = null)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int body = Array.IndexOf(raw, (byte)'\n') + 1;
        bool plain = Encoding.UTF8.GetString(raw, 0, body) == "SocietySim.Host/1\n";
        using var source = new MemoryStream(raw, body + 32, raw.Length - body - 32);
        using Stream text = plain ? source : new BrotliStream(source, CompressionMode.Decompress);
        var save = JsonNode.Parse(text)!.AsObject();
        string before = save.ToJsonString();
        Seal(save);
        if (save.ToJsonString() != before) throw new Exception("Setup: resealing an unedited save must not change it.");

        edit(save);
        if (seal) Seal(save);
        if (save.ToJsonString() == before) throw new Exception("Setup: the edit must change the save.");

        byte[] payload = Encoding.UTF8.GetBytes(save.ToJsonString());
        if (!plain)
        {
            using var packed = new MemoryStream();
            using (var brotli = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true)) brotli.Write(payload);
            payload = packed.ToArray();
        }
        string copy = $"{slot}.{Guid.NewGuid():N}.edit.sim";
        File.WriteAllBytes(copy, [.. raw[..body], .. SHA256.HashData(payload), .. payload]);
        try
        {
            EngineSession session;
            try { session = EngineSession.Connect(manifest, copy); }
            catch (InvalidDataException ex)
            {
                string why = ex.Message;
                for (var inner = ex.InnerException; inner != null; inner = inner.InnerException) why += " > " + inner.Message;
                return why;
            }
            using (session) use?.Invoke(session);
            return null;
        }
        finally
        {
            File.Delete(copy);
            File.Delete(copy + ".lock");
        }
    }

    private static void Seal(JsonObject save)
    {
        SealImage<CommandImage>(save, "command", x => CommandBook.ComputeDigest(x.Tick, x.Groups, x.Delegations, x.Directives, x.Orders, x.Successions, x.Events));
        SealImage<SensorsImage>(save, "sensors", SensorsBook.ComputeImageDigest);
        SealImage<RegionsImage>(save, "regions", RegionsBook.ComputeImageDigest);
        SealImage<SupplyImage>(save, "supply", SupplyBook.ComputeImageDigest);
        if (save["behavior"] is not JsonObject behavior) return;
        if (behavior["inclinations"] is JsonObject inclinations) inclinations["digest"] = Hash(Unsealed(inclinations));
        if (behavior["autonomy"] is not JsonObject autonomy) return;
        var minds = autonomy["minds"]!.AsArray().OfType<JsonObject>()
            .OrderBy(m => (string?)m["profile"]?["actorId"], StringComparer.Ordinal).ToArray();
        JsonNode? world = save["world"];

        JsonArray Receipts(string part, params string[] kinds) => new([.. minds
            .Where(m => m["lastReceipt"]?[part] != null || kinds.Contains((string?)m["lastResult"]?["kind"]))
            .Select(m => Fields(("lastReceipt", m["lastReceipt"]), ("lastResult", m["lastResult"])))]);
        if (autonomy["work"] is JsonObject work)
            work["digest"] = Hash(Fields(("world", world), ("image", Unsealed(work)), ("receipts", Receipts("work", "cancelled", "checkpointed"))));
        if (autonomy["assets"] is JsonObject assets)
            assets["digest"] = Hash(Fields(("world", world), ("image", Unsealed(assets)), ("receipts", Receipts("asset", "assetReturned", "assetReturnRefused"))));
        if (autonomy["sustained"] is JsonObject s)
            s["digest"] = Hash(Fields(("world", world), ("rules", s["rules"]), ("active", s["active"]), ("history", s["history"]), ("events", s["events"]), ("denials", s["denials"])));
        if (autonomy["agreements"] is JsonObject agreements) SealAgreements(agreements, minds, world);
    }

    private static void SealAgreements(JsonObject agreements, JsonObject[] minds, JsonNode? world)
    {
        var rows = agreements["entries"]!.AsArray();
        JsonNode?[] Duties(JsonNode? row) => [.. (minds.FirstOrDefault(m => (string?)m["profile"]?["actorId"] == (string?)row!["terms"]!["actorId"])?["goals"] as JsonArray ?? [])
            .Where(g => (string?)g!["rule"]!["proposalId"] == (string?)row!["terms"]!["proposalId"])];
        var signed = rows.Where(r => (bool?)r?["receipt"]?["approved"] == true).ToArray();
        // Offers with linked terms list every duty, plain ones only the first.
        bool linked = agreements["entitlements"] != null || JsonSerializer.Deserialize<AgreementImage>(agreements, EngineSession.Json)!.Entries
            .Any(a => Behavior.HasLinkedTerms(a.Terms));
        agreements["digest"] = Hash(linked
            ? Fields(("world", world), ("rows", rows), ("duties", new JsonArray([.. signed.Select(r => new JsonArray([.. Duties(r)
                .OrderBy(g => (string?)g!["rule"]!["goalId"], StringComparer.Ordinal).Select(g => g!.DeepClone())]))])), ("entitlements", agreements["entitlements"] ?? new JsonArray()))
            : Fields(("world", world), ("rows", rows), ("duties", new JsonArray([.. signed.Select(r => Duties(r).FirstOrDefault()?.DeepClone())]))));
    }

    private static void SealImage<T>(JsonObject save, string section, Func<T, string> digest)
    {
        if (save[section] is not JsonObject part) return;
        T image;
        try { image = part.Deserialize<T>(EngineSession.Json)!; }
        catch (JsonException) { return; } // The engine can't read it either.
        part["digest"] = digest(image);
    }

    private static JsonObject Unsealed(JsonObject part)
    {
        var copy = part.DeepClone().AsObject();
        copy["digest"] = "";
        return copy;
    }

    private static JsonObject Fields(params (string Name, JsonNode? Value)[] fields) =>
        new(fields.Where(f => f.Value != null).Select(f => KeyValuePair.Create<string, JsonNode?>(f.Name, f.Value!.DeepClone())));

    private static string Hash(JsonObject value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToJsonString())));
}
