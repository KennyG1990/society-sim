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

// With skills on, finished work orders must still be cleaned up (#335).
internal static class SkillsOrderCleanupContract
{
    private const int Retain = 8, Limit = Retain + 64;
    private const string ReusedId = "granted skill", NoReceipt = "No verified completion receipt", Granted = "already granted";

    public static void Check(string root)
    {
        TestLongRun(root);
        TestGainInTheSameTick(root);
        TestOrderIdWithGainStaysTaken(root);
        TestSkillsSwitchedOff(root);
        TestSavedCompletionNeedsItsGain(root);
        Console.WriteLine("PASS: C# finished work orders are cleaned up with skills on, without changing earned skill.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject(Action attempt, string contains)
    {
        try { attempt(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            if (!ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Wrong exception text '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected a refusal with '{contains}'.");
    }

    private static HostManifest Manifest(string world, int? retain = Retain, string? encoding = "br2", bool skills = true) =>
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], skills ? ["identity", "behavior", "skills"] : ["identity", "behavior"])
        {
            CheckpointEncoding = encoding,
            Compaction = encoding == "br2" ? new CompactionPolicy(8, 8, 8) { RetainSettledOrders = retain } : null
        };

    private static EngineSession OpenShop(HostManifest manifest, string slot)
    {
        var s = EngineSession.Connect(manifest, slot);
        if (s.ReadBehavior(new()).Actors > 0) return s;
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([new("shop", [], [])], Execution: "host"));
        s.DefineProcedure(new("job", 1, [new Operation("cut", "raw", "cut", 1), new Operation("sand", "cut", "done", 1)]));
        foreach (string actor in (string[])["ada", "ben"])
        {
            s.BindActor(new(actor, actor, "person"));
            s.AddNeed(new(actor, "rest", 100));
            s.EnrollActor(new(actor, "shop"));
            s.ReportFacility(new(actor, "shop", "observer", 1, 0, true, true, []));
        }
        return s;
    }

    private static long Tick(EngineSession s) => s.ReadAutonomy(new()).Tick;

    private static void Advance(EngineSession s, int ticks = 1)
    {
        var now = s.ReadAutonomy(new());
        s.AdvanceAutonomy(new(now.Tick + ticks, 64, now.Batch + 1));
    }

    private static bool Open(EngineSession s, string id, string actor = "ada") =>
        s.OpenOrder(new(id, actor, $"item-{id}", 1, "raw", "job", 1, "done", "shop", "observer", Tick(s) + 500, Source: "observer"));

    // Returns the receipts of both operations and the delivery.
    private static string[] Finish(EngineSession s, string id, string actor = "ada", bool claimed = false)
    {
        if (!claimed) Open(s, id, actor);
        var receipts = new List<string>();
        for (int guard = 0; guard < 20; guard++)
        {
            if (s.ReadAutonomy(new(actor)).Actor is { Waiting: true, Step: { Work: { } w } step } mind)
            {
                string made = w.Operation switch { "cut" => "cut", _ => "done" };
                s.RespondAutonomy(new(actor, step.Token, true)
                {
                    Work = new WorkProof(w.OrderId, w.SubjectId, w.Quantity, made, mind.Place, "observer")
                });
                receipts.Add($"{id}/{step.Token}");
            }
            if (s.OrderStatus(new(id)).Status == "delivered")
            {
                Require(receipts.Count == 3, $"Setup: expected 3 receipts, got {receipts.Count}.");
                return [.. receipts];
            }
            Advance(s);
        }
        throw new Exception($"{id} was never delivered.");
    }

    // Orders that are opened and handed back at once, to push older ones out.
    private static void Fill(EngineSession s, string name)
    {
        for (int i = 0; i < Limit + 8; i++)
        {
            string id = $"{name}{i:D3}";
            Open(s, id, "ben");
            s.ReturnOrder(new(id, "ben", "observer", 0, "shop", $"item-{id}", 1, "raw"));
        }
    }

    private static bool Gain(EngineSession s, string id, string receipt, string actor = "ada") =>
        s.RecordSkillGain(new(id, Tick(s), actor, "joinery", "procedure", receipt, 1));

    private static bool Kept(EngineSession s, string id)
    {
        try { s.OrderStatus(new(id)); return true; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    private static string Skills(EngineSession s) => JsonSerializer.Serialize(s.SkillStatus());

    // Every order is delivered. In one world no gain is reported, in the other each order grants skill once.
    private static void TestLongRun(string root)
    {
        foreach (bool gains in (bool[])[false, true])
        {
            string name = gains ? "skills-gains" : "skills-idle", slot = Path.Combine(root, $"{name}.sim");
            using var all = OpenShop(Manifest(name, retain: null), Path.Combine(root, $"{name}-all.sim"));
            var s = OpenShop(Manifest(name), slot);
            try
            {
                var receipts = new List<string[]>();
                for (int i = 0; i < 200; i++)
                {
                    string id = $"job{i:D3}";
                    var fresh = new FacilityReport("ada", "shop", "observer", i + 2, Tick(s), true, true, []);
                    s.ReportFacility(fresh);
                    all.ReportFacility(fresh);
                    var mine = Finish(s, id);
                    Require(mine.SequenceEqual(Finish(all, id)), "Setup: both worlds must do the same work.");
                    receipts.Add(mine);
                    if (gains) Require(Gain(s, $"gain{i}", mine[i % 3]) && Gain(all, $"gain{i}", mine[i % 3]), "A gain was not recorded.");
                    if (i % 67 != 66) continue;
                    s.Save();
                    s.Dispose();
                    s = OpenShop(Manifest(name), slot);
                    Require(Skills(s) == Skills(all), "Skill changed when the world was opened again.");
                }
                int kept = Enumerable.Range(0, 200).Count(i => Kept(s, $"job{i:D3}"));
                Require(kept is >= Retain and <= Limit && !Kept(s, "job000") && Kept(s, "job199"),
                    $"{kept} of 200 finished orders were kept, expected at most {Limit}.");
                Require(Skills(s) == Skills(all), "Dropping finished orders changed a skill level.");

                Reject(() => Gain(s, "late", receipts[0][1]), NoReceipt);
                Require(Gain(s, "in-time", receipts[199][0]), "A kept order's completion was not accepted.");
                if (!gains) continue;
                Reject(() => Gain(s, "twice", receipts[0][0]), Granted);
                Reject(() => Gain(s, "other-actor", receipts[0][0], "ben"), NoReceipt);
                Require(!s.RecordSkillGain(new("gain199", Tick(s), "ada", "joinery", "procedure", receipts[199][1], 1)), "A repeated gain was not recognised.");

                var saved = Completions(ReadSave(s, slot));
                int without = saved.Count(c => !Kept(s, c!["orderId"]!.GetValue<string>()));
                Require(without == 200 - kept, $"{without} completions were kept for {200 - kept} dropped orders with one gain each.");
            }
            finally { s.Dispose(); }
        }
    }

    // Even when no finished order is kept, the host has the rest of the tick to report a gain.
    private static void TestGainInTheSameTick(string root)
    {
        using var s = OpenShop(Manifest("skills-tick", retain: 0), Path.Combine(root, "skills-tick.sim"));
        string[] first = Finish(s, "a-job");
        // The worker starts another order and stops at once, so its last receipt no longer holds on to "a-job".
        Open(s, "a-next");
        Advance(s, 0);
        var step = s.ReadAutonomy(new("ada")).Actor!.Step!;
        s.CancelOperation(new("ada", step.Token, "a-next", "observer", 0, 1, Tick(s), "stop", true,
            new("a-next", "item-a-next", 1, "raw", "shop", "observer", "interrupted")));
        Fill(s, "b"); // These sort after "a-job", so clean-up would take "a-job" first.
        Require(Kept(s, "a-job") && Gain(s, "gain", first[2]), "An order finished in this tick was dropped before its gain was reported.");
        Advance(s);
        Fill(s, "c");
        Require(!Kept(s, "a-job"), "A finished order was kept after its tick.");
        Reject(() => Gain(s, "late", first[0]), NoReceipt);
    }

    private static void TestOrderIdWithGainStaysTaken(string root)
    {
        string slot = Path.Combine(root, "skills-ids.sim");
        var manifest = Manifest("skills-ids");
        var s = OpenShop(manifest, slot);
        try
        {
            Gain(s, "gain", Finish(s, "a-skilled")[0]);
            s.PostShortageOrder(new("a-ticket", "a-shortage", "item-a-shortage", 1, "raw", "job", 1, "done", "shop", "observer", Tick(s) + 50));
            s.ClaimShortageOrder(new("a-ticket", "ada", "observer", 1, Tick(s)));
            Gain(s, "gain-shortage", Finish(s, "a-shortage", claimed: true)[2]);
            Finish(s, "a-plain");
            Finish(s, "last"); // A worker's latest order is always kept.
            Fill(s, "b");
            Require(!Kept(s, "a-skilled") && !Kept(s, "a-shortage") && !Kept(s, "a-plain"), "Setup: the orders must be gone.");
            for (int round = 0; round < 2; round++)
            {
                foreach (string id in (string[])["a-skilled", "a-shortage"])
                {
                    Reject(() => Open(s, id), ReusedId);
                    Reject(() => s.PostShortageOrder(new("a-ticket", id, "item", 1, "raw", "job", 1, "done", "shop", "observer", Tick(s) + 50)), ReusedId);
                }
                s.Save();
                s.Dispose();
                s = OpenShop(manifest, slot);
            }
            Finish(s, "a-plain");
            Require(Kept(s, "a-plain"), "The ID of a dropped order without a gain was not free again.");
        }
        finally { s.Dispose(); }
    }

    // Gains recorded before skills was switched off still hold on to their completion.
    private static void TestSkillsSwitchedOff(string root)
    {
        string slot = Path.Combine(root, "skills-off.sim");
        HostManifest on = Manifest("skills-off"), off = Manifest("skills-off", skills: false);
        var s = OpenShop(on, slot);
        try
        {
            string[] early = Finish(s, "a-early");
            Gain(s, "gain-early", early[0]);
            s.Configure(off);
            Finish(s, "b-last");
            Fill(s, "b");
            s.Configure(on);
            string[] late = Finish(s, "a-late");
            Gain(s, "gain-late", late[0]);
            string skills = Skills(s);
            Require(s.SkillStatus().Skills.Single().Completions == 2, "Setup: two gains must be recorded.");
            s.Save();
            s.Dispose();
            s = OpenShop(off, slot);
            Finish(s, "c-last");
            Fill(s, "c");
            Require(!Kept(s, "a-early") && !Kept(s, "a-late"), "Orders were not cleaned up while skills was off.");
            s.Save();
            s.Dispose();
            s = OpenShop(on, slot);
            Require(Skills(s) == skills, $"Skill changed while skills was off: {skills} became {Skills(s)}.");
            Reject(() => Gain(s, "twice", early[0]), Granted);
            Reject(() => Gain(s, "unused", late[1]), NoReceipt);
        }
        finally { s.Dispose(); }
    }

    // A saved completion may only miss its order when a saved skill gain relies on it.
    private static void TestSavedCompletionNeedsItsGain(string root)
    {
        string slot = Path.Combine(root, "skills-tamper.sim");
        var manifest = Manifest("skills-tamper");
        JsonObject saved;
        using (var s = OpenShop(manifest, slot))
        {
            string receipt = Finish(s, "a/job")[0];
            Advance(s);
            Gain(s, "gain", receipt);
            Finish(s, "kept");
            Fill(s, "b");
            s.PostShortageOrder(new("ticket", "wanted", "item", 1, "raw", "job", 1, "done", "shop", "observer", Tick(s) + 50));
            saved = ReadSave(s, slot);
            Require(!Kept(s, "a/job") && Kept(s, "kept") && Completions(saved).Count == 4, "Setup: one completion without and three with their order.");
        }

        JsonObject Lone(JsonObject save) => Completions(save)[0]!.AsObject();
        JsonObject Live(JsonObject save) => Completions(save)[^1]!.AsObject();
        JsonArray Events(JsonObject save) => save["skills"]!["events"]!.AsArray();
        JsonObject GainRow(JsonObject save) => Events(save)[0]!["gain"]!.AsObject();
        void Expect(string what, string? refusal, Action<JsonObject> change, HostManifest? open = null, string header = "E")
        {
            var copy = saved.DeepClone().AsObject();
            Require(Seal(copy) == saved["behavior"]!["autonomy"]!["work"]!["digest"]!.GetValue<string>(), "Setup: the test must compute the engine's digest.");
            change(copy);
            Seal(copy);
            WriteSave(slot, header, copy);
            string? refused = null;
            try { EngineSession.Connect(open ?? manifest, slot).Dispose(); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException) { refused = $"{ex.Message} {ex.InnerException?.Message}"; }
            Require(refusal == null ? refused == null : refused?.Contains(refusal) == true, $"{what}: expected '{refusal ?? "opened"}', got '{refused ?? "opened"}'.");
        }

        const string noGain = "no order and no skill gain";
        Expect("unchanged", null, _ => { });
        Expect("skills not enabled", null, _ => { }, Manifest("skills-tamper", skills: false));
        Expect("no gain", noGain, save => { Events(save).Clear(); save["skills"]!["skills"]!.AsArray().Clear(); });
        Expect("no skills state", noGain, save => save.Remove("skills"));
        Expect("no skills state, skills not enabled", noGain, save => save.Remove("skills"), Manifest("skills-tamper", skills: false));
        Expect("second completion without a gain", noGain, save =>
        {
            var extra = Lone(save).DeepClone().AsObject();
            extra["token"] = "forged";
            Completions(save).Insert(1, extra);
        });
        // Order "a" with token "job/T" reads the same as order "a/job" with token "T".
        const string badRecord = "Invalid saved completion record";
        Expect("completion borrows the gain of another order", badRecord, save =>
        {
            var extra = Lone(save).DeepClone().AsObject();
            extra["orderId"] = "a";
            extra["token"] = $"job/{Lone(save)["token"]}";
            Completions(save).Insert(1, extra);
        });
        Expect("kept order, token with a slash", badRecord, save => Live(save)["token"] = $"x/{Live(save)["token"]}");
        Expect("largest quantity", null, save => Lone(save)["quantity"] = 10_000);
        Expect("quantity too large", badRecord, save => Lone(save)["quantity"] = 10_001);
        Expect("order ID too long", badRecord, save =>
        {
            string longId = new('o', 257);
            GainRow(save)["receiptId"] = $"{longId}/{Lone(save)["token"]}";
            Lone(save)["orderId"] = longId;
        });
        Expect("operation ID too long", badRecord, save => Lone(save)["operationId"] = new string('o', 257));
        Expect("completion missing", NoReceipt, save => Completions(save).RemoveAt(0));
        Expect("other worker", NoReceipt, save => Lone(save)["actorId"] = "ben");
        Expect("unknown worker", "Invalid saved completion order reference", save => Lone(save)["actorId"] = "nobody");
        Expect("completed after the gain", NoReceipt, save => Lone(save)["tick"] = GainRow(save)["tick"]!.GetValue<long>() + 1);
        Expect("stored twice", "Duplicate saved completion", save => Completions(save).Insert(1, Lone(save).DeepClone()));
        Expect("open shortage uses the ID", "conflicts with a shortage order", save =>
        {
            GainRow(save)["receiptId"] = $"wanted/{Lone(save)["token"]}";
            Lone(save)["orderId"] = "wanted";
        });
        Expect("kept order, other quantity", "Invalid saved completion order reference", save => Live(save)["quantity"] = 2);
        Expect("kept order, other worker", "Invalid saved delivery completion", save => Live(save)["actorId"] = "ben");
        Expect("br1 save", "Unexpected epoch metadata", save => save.Remove("epoch"), Manifest("skills-tamper", encoding: "br1"), "B");
        Expect("plain save", "Unexpected epoch metadata", save => save.Remove("epoch"), Manifest("skills-tamper", encoding: null), "1");
    }

    // The engine hashes the orders together with the receipts of recent work.
    private static string Seal(JsonObject save)
    {
        var autonomy = save["behavior"]!["autonomy"]!;
        var work = autonomy["work"]!.AsObject();
        work["digest"] = "";
        var receipts = new JsonArray();
        foreach (var mind in autonomy["minds"]!.AsArray().OrderBy(m => m!["profile"]!["actorId"]!.GetValue<string>(), StringComparer.Ordinal))
            if (mind!["lastReceipt"]?["work"] != null || mind["lastResult"]?["kind"]?.GetValue<string>() is "cancelled" or "checkpointed")
                receipts.Add(new JsonObject { ["lastReceipt"] = mind["lastReceipt"]?.DeepClone(), ["lastResult"] = mind["lastResult"]?.DeepClone() });
        string text = new JsonObject { ["world"] = save["world"]!.DeepClone(), ["image"] = work.DeepClone(), ["receipts"] = receipts }.ToJsonString();
        string digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        work["digest"] = digest;
        return digest;
    }

    private static JsonArray Completions(JsonObject save) =>
        save["behavior"]!["autonomy"]!["work"]!["completions"]?.AsArray() ?? [];

    private static JsonObject ReadSave(EngineSession s, string slot)
    {
        s.Save();
        byte[] data = File.ReadAllBytes(slot);
        int body = Array.IndexOf(data, (byte)'\n') + 1 + SHA256.HashSizeInBytes;
        using var text = new BrotliStream(new MemoryStream(data, body, data.Length - body), CompressionMode.Decompress);
        return JsonNode.Parse(text)!.AsObject();
    }

    private static void WriteSave(string slot, string header, JsonObject save)
    {
        byte[] body = Encoding.UTF8.GetBytes(save.ToJsonString());
        if (header != "1")
        {
            using var packed = new MemoryStream();
            using (var brotli = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true)) brotli.Write(body);
            body = packed.ToArray();
        }
        File.WriteAllBytes(slot, [.. Encoding.UTF8.GetBytes($"SocietySim.Host/{header}\n"), .. SHA256.HashData(body), .. body]);
    }
}
