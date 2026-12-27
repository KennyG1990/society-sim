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
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        string? refused = TryOpen(manifest, slot, edit, seal);
        if (refused?.Contains(reason, StringComparison.Ordinal) != true)
            throw new Exception($"Expected an edited save to be refused with '{reason}', got '{refused ?? "opened"}'.");
    }

    internal static void Open(HostManifest manifest, string slot, Action<JsonObject> edit, Action<EngineSession>? use = null)
    {
        if (TryOpen(manifest, slot, edit, true, use) is { } refused)
            throw new Exception($"Expected an edited save to open, got '{refused}'.");
    }

    /// <summary>What a save of any encoding says.</summary>
    internal static JsonObject Read(string slot) => Text(File.ReadAllBytes(slot));

    internal static JsonObject Text(byte[] save) => Read(save, out _, out _);

    private static JsonObject Read(byte[] raw, out int body, out bool plain)
    {
        body = Array.IndexOf(raw, (byte)'\n') + 1;
        if (body == 0 || raw.Length < body + 32) throw new Exception("Setup: the save has no header or checksum.");
        plain = Encoding.UTF8.GetString(raw, 0, body) == "SocietySim.Host/1\n";
        using var source = new MemoryStream(raw, body + 32, raw.Length - body - 32);
        using Stream text = plain ? source : new BrotliStream(source, CompressionMode.Decompress);
        return JsonNode.Parse(text)!.AsObject();
    }

    /// <summary>The same save with something else in it. If it can't be sealed any more, the engine will find that out itself.</summary>
    internal static byte[] Edited(byte[] raw, Action<JsonObject> edit)
    {
        var save = Read(raw, out int body, out bool plain);
        edit(save);
        try { Seal(save); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        return Packed(raw[..body], save, plain);
    }

    private static byte[] Packed(byte[] header, JsonObject save, bool plain)
    {
        byte[] payload = Encoding.UTF8.GetBytes(save.ToJsonString());
        if (!plain)
        {
            using var packed = new MemoryStream();
            using (var brotli = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true)) brotli.Write(payload);
            payload = packed.ToArray();
        }
        return [.. header, .. SHA256.HashData(payload), .. payload];
    }

    private static string? TryOpen(HostManifest manifest, string slot, Action<JsonObject> edit, bool seal, Action<EngineSession>? use = null)
    {
        byte[] raw = File.ReadAllBytes(slot);
        var save = Read(raw, out int body, out bool plain);
        string before = save.ToJsonString();
        Seal(save);
        if (save.ToJsonString() != before) throw new Exception("Setup: resealing an unedited save must not change it.");

        edit(save);
        if (seal) Seal(save);
        if (save.ToJsonString() == before) throw new Exception("Setup: the edit must change the save.");

        string copy = $"{slot}.{Guid.NewGuid():N}.edit.sim";
        File.WriteAllBytes(copy, Packed(raw[..body], save, plain));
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
        if (save["commerce"]?["state"] is JsonObject trades)
            try
            {
                var book = save["commerce"].Deserialize<CommerceImage>(EngineSession.Json)!;
                trades["digest"] = Commerce.StateDigest((string)save["world"]!, book.Events, book.State!);
            }
            catch (JsonException) { } // The engine can't read it either.
        if (save["behavior"] is not JsonObject behavior) return;
        BehaviorImage image;
        try { image = behavior.Deserialize<BehaviorImage>(EngineSession.Json)!; }
        catch (JsonException) { return; } // The engine can't read it either.
        if (image.Inclinations is { } inclinations) behavior["inclinations"]!["digest"] = Hash(inclinations with { Digest = "" });
        if (image.Autonomy is not { } autonomy) return;
        string? world = (string?)save["world"];
        var part = behavior["autonomy"]!;
        var minds = autonomy.Minds.Where(m => m != null).OrderBy(m => m.Profile.ActorId, StringComparer.Ordinal).ToArray();
        if (autonomy.Work is { } work)
        {
            var receipts = minds.Where(m => m.LastReceipt?.Work != null || m.LastResult?.Kind is "cancelled" or "checkpointed")
                .Select(m => new { m.LastReceipt, m.LastResult });
            part["work"]!["digest"] = Hash(new { world, image = work with { Digest = "" }, receipts });
        }
        if (autonomy.Assets is { } assets)
        {
            var receipts = minds.Where(m => m.LastReceipt?.Asset != null || m.LastResult?.Kind is "assetReturned" or "assetReturnRefused")
                .Select(m => new { m.LastReceipt, m.LastResult });
            part["assets"]!["digest"] = Hash(new { world, image = assets with { Digest = "" }, receipts });
        }
        if (autonomy.Sustained is { } s)
            part["sustained"]!["digest"] = Hash(new { world, rules = s.Rules, active = s.Active, history = s.History, events = s.Events, denials = s.Denials });
        if (autonomy.Agreements is { } agreements) part["agreements"]!["digest"] = AgreementDigest(agreements, minds, world);
    }

    private static string AgreementDigest(AgreementImage image, Mind[] minds, string? world)
    {
        var rows = image.Entries.Where(a => a != null).OrderBy(a => a.Terms.ProposalId, StringComparer.Ordinal).ToArray();
        var signed = rows.Where(a => a.Receipt?.Approved == true);
        GoalState[] Duties(Agreement a) => [.. (minds.FirstOrDefault(m => m.Profile.ActorId == a.Terms.ActorId)?.Goals ?? [])
            .Where(g => g.Rule.ProposalId == a.Terms.ProposalId)];
        var entitlements = (image.Entitlements ?? []).Where(e => e != null).OrderBy(e => e.EntitlementId, StringComparer.Ordinal).ToArray();
        // Offers with linked terms list every duty, plain ones only the first.
        if (entitlements.Length == 0 && !rows.Any(a => Behavior.HasLinkedTerms(a.Terms)))
            return Hash(new { world, rows, duties = signed.Select(a => Duties(a).FirstOrDefault()) });
        var duties = signed.Select(a => Duties(a).OrderBy(g => g.Rule.GoalId, StringComparer.Ordinal).ToArray());
        return Hash(new { world, rows, duties, entitlements });
    }

    private static void SealImage<T>(JsonObject save, string section, Func<T, string> digest)
    {
        if (save[section] is not JsonObject part) return;
        T image;
        try { image = part.Deserialize<T>(EngineSession.Json)!; }
        catch (JsonException) { return; } // The engine can't read it either.
        part["digest"] = digest(image);
    }

    // The engine hashes its records, not the saved text, so property order and explicit nulls in an edit make no difference.
    private static string Hash<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, EngineSession.Json)));
}
