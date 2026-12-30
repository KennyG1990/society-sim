#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class NeedDeltasContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        string slot = Path.Combine(directory, "need-deltas.sim");
        var manifest = new HostManifest(
            1,
            "v4-need-deltas",
            ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "network"]) { Judgment = "exact" };

        using (var session = EngineSession.Connect(manifest, slot))
        {
            foreach (string id in new[] { "a1", "a2", "trader", "deceased" })
                session.BindActor(new($"hk-{id}", id, "worker", [], [], [], []));

            session.DefineNeed(new("energy", 100, 1));
            session.DefineNeed(new("warmth", 80, 1));
            session.DefineResource(new("food", 20));
            session.DefineAction(new("eat", 1, "food", 1, 2, [new("energy", 40)]));

            session.AddNeed(new("a1", "energy", 80));
            session.AddNeed(new("a2", "energy", 50));
            session.AddNeed(new("trader", "energy", 60));
            session.AddNeed(new("deceased", "energy", 60));
            session.SupplyTarget(new("bin", "food", 10, 1));

            // 1. Clamping & DeltaFeed verification
            session.BeginDeltaFeed(new(Capacity: 32));
            Require(session.ReportNeedDelta(new(manifest.World, "nd-1", "a1", "energy", 50, 0, "host", "stew")),
                "Expected initial ReportNeedDelta to apply.");
            var levels1 = session.ReadBehavior(new BehaviorQuery(ActorId: "a1")).Levels!;
            Require(levels1.Single(l => l.NeedId == "energy").Level == 100, "Positive NeedDelta did not clamp at Capacity.");

            var feed = session.PollDeltas(new(SinceCursor: 0, Limit: 16));
            Require(feed.Entries.Length == 1 &&
                    feed.Entries[0].Category == "behavior" &&
                    feed.Entries[0].Kind == "needDelta" &&
                    feed.Entries[0].EventId == "nd-1" &&
                    feed.Entries[0].ActorId == "a1" &&
                    feed.Entries[0].SiteId == null &&
                    feed.Entries[0].SubjectId == "energy" &&
                    feed.Entries[0].ReferenceId == "host" &&
                    feed.Entries[0].Amount == 50,
                "DeltaFeed did not capture expected needDelta entry.");

            // Exact replay -> false & no duplicate delta
            Require(!session.ReportNeedDelta(new(manifest.World, "nd-1", "a1", "energy", 50, 0, "host", "stew")),
                "Exact replay at same tick must return false.");
            Require(session.PollDeltas(new(SinceCursor: feed.NextCursor, Limit: 16)).Entries.Length == 0,
                "Idempotent replay emitted duplicate delta.");

            // Negative clamping down to 0
            Require(session.ReportNeedDelta(new(manifest.World, "nd-2", "a1", "energy", -100, 0, "weather", "freeze")),
                "Max-capacity negative NeedDelta should apply.");
            Require(session.ReadBehavior(new BehaviorQuery(ActorId: "a1")).Levels!.Single(l => l.NeedId == "energy").Level == 0,
                "Negative NeedDelta did not clamp to 0.");

            // Conflicting EventId throws InvalidOperationException
            bool conflict = false;
            try { session.ReportNeedDelta(new(manifest.World, "nd-1", "a1", "energy", 10, 0, "host", "stew")); }
            catch (InvalidOperationException) { conflict = true; }
            Require(conflict, "Conflicting EventId payload must throw InvalidOperationException.");

            // In-transit rejection via network caravan
            session.DefineSettlement(new("s-a", 0, "alpha"));
            session.DefineSettlement(new("s-b", 0, "beta"));
            session.DefineRoute(new("rt-ab", 0, "r-ab", "alpha", "beta", 2, 4));
            session.DispatchCaravan(new("car-ev", 0, "car-1", "r-ab", "alpha", "beta", "trader"));
            bool transitRejected = false;
            try { session.ReportNeedDelta(new(manifest.World, "nd-transit", "trader", "energy", -10, 0, "host", "cold")); }
            catch (ArgumentException) { transitRejected = true; }
            Require(transitRejected, "In-transit participant accepted ReportNeedDelta.");

            // Pre-death delta replay succeeds cleanly after lifecycle death; new event or conflict rejects
            session.RecordLifecycle(new("lc-arr", 0, "deceased", "arrive"));
            Require(session.ReportNeedDelta(new(manifest.World, "nd-pre-death", "deceased", "energy", 10, 0, "host", "aid")),
                "Pre-death delta failed.");
            session.RecordLifecycle(new("lc-die", 0, "deceased", "death", Reason: "illness"));
            Require(!session.ReportNeedDelta(new(manifest.World, "nd-pre-death", "deceased", "energy", 10, 0, "host", "aid")),
                "Idempotent replay of pre-death delta should return false.");
            bool deadRejected = false;
            try { session.ReportNeedDelta(new(manifest.World, "nd-post-death", "deceased", "energy", 10, 0, "host", "aid")); }
            catch (ArgumentException) { deadRejected = true; }
            Require(deadRejected, "Deceased actor accepted new ReportNeedDelta.");
            bool deadConflict = false;
            try { session.ReportNeedDelta(new(manifest.World, "nd-pre-death", "deceased", "energy", 20, 0, "host", "aid")); }
            catch (InvalidOperationException) { deadConflict = true; }
            Require(deadConflict, "Deceased actor allowed conflicting EventId replay.");

            // General negative controls
            foreach (var bad in new NeedDelta[]
            {
                new("other-world", "bad-1", "a2", "energy", 10, 0, "host", "world"),
                new(manifest.World, "bad-2", "missing", "energy", 10, 0, "host", "actor"),
                new(manifest.World, "bad-3", "a2", "missing-need", 10, 0, "host", "need"),
                new(manifest.World, "bad-4", "a2", "warmth", 10, 0, "host", "untracked"),
                new(manifest.World, "bad-5", "a2", "energy", 0, 0, "host", "zero"),
                new(manifest.World, "bad-6", "a2", "energy", 101, 0, "host", "over-cap"),
                new(manifest.World, "bad-7", "a2", "energy", -101, 0, "host", "under-cap"),
                new(manifest.World, "bad-8", "a2", "energy", 10, 1, "host", "future tick"),
                new(manifest.World, "bad-9", "a2", "energy", 10, 0, "host", "   "),
                new(manifest.World, "bad-10", "a2", "energy", 10, 0, "host", new string('r', 257)),
            })
            {
                bool rejected = false;
                try { session.ReportNeedDelta(bad); }
                catch (ArgumentException) { rejected = true; }
                Require(rejected, $"Expected invalid ReportNeedDelta rejection: {bad.Reason}");
            }

            using (var ro = session.Fork(new ForkOptions(ReadOnly: true)))
            {
                bool roRejected = false;
                try { ro.ReportNeedDelta(new(manifest.World, "nd-ro", "a2", "energy", 5, 0, "host", "fork")); }
                catch (InvalidOperationException) { roRejected = true; }
                Require(roRejected, "Read-only fork accepted ReportNeedDelta.");
            }

            session.Save();
        }

        // 2. Autonomy wake, positive relief preventing consumption, help relief, Step preservation & br2 compaction
        string br2Slot = Path.Combine(directory, "need-deltas-br2.sim");
        var br2Manifest = new HostManifest(
            1,
            "v4-nd-auto",
            ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior"])
        { Judgment = "exact",
            CheckpointEncoding = "br2",
            Compaction = new(16, 16, 16) { RetainNeedDeltas = 10 }
        };

        string sha;
        using (var session = EngineSession.Connect(br2Manifest, br2Slot))
        {
            session.BindActor(new("hk-a1", "a1", "worker", [], [], [], []));
            session.BindActor(new("hk-a2", "a2", "worker", [], [], [], []));
            session.DefineNeed(new("energy", 100, 1));
            session.DefineResource(new("food", 20));
            session.DefineAction(new("eat", 1, "food", 1, 2, [new("energy", 40)]));
            session.AddNeed(new("a1", "energy", 90));
            session.AddNeed(new("a2", "energy", 90));
            session.SupplyTarget(new("bin", "food", 10, 1));
            session.SetupAutonomy(new([new("s0", [], ["bin"])], Execution: "sim"));
            session.EnrollActor(new("a1", "s0", Threshold: 75, Importance: 0));
            session.EnrollActor(new("a2", "s0", Threshold: 75, Importance: 0));

            session.AdvanceAutonomy(new(0, 8, 1));
            Require(session.ReadAutonomy(new("a1")).Actor!.Due == 16 && session.ReadBehavior(new(TargetId: "bin")).Stock!.Units == 10,
                "Expected actors to start sleeping until tick 16.");

            session.AdvanceAutonomy(new(5, 8, 2));

            // Wake=false refreshes priority without waking early
            Require(session.ReportNeedDelta(new(br2Manifest.World, "wake-off", "a1", "energy", -30, 5, "weather", "chill", Wake: false)),
                "Wake=false delta should apply.");
            var afterNoWake = session.ReadAutonomy(new("a1")).Actor!;
            Require(afterNoWake.Due == 16 && afterNoWake.Priority > 0,
                "Wake=false altered Due unexpectedly or failed to update Priority.");

            // Wake=true schedules immediate decision at tick 5 & emits siteId to DeltaFeed
            session.BeginDeltaFeed(new(Capacity: 16));
            Require(session.ReportNeedDelta(new(br2Manifest.World, "wake-on", "a1", "energy", -5, 5, "weather", "frost", Wake: true)),
                "Wake=true delta should apply.");
            var df = session.PollDeltas(new(SinceCursor: 0, Limit: 8));
            Require(df.Entries.Length == 1 && df.Entries[0].SiteId == "s0", "Expected SiteId='s0' on NeedDelta DeltaFeed entry.");
            session.EndDeltaFeed();
            Require(session.ReadAutonomy(new("a1")).Actor!.Due == 5, "Wake=true did not wake actor to current tick 5.");

            // Advancing through tick 5 lets a1 consume 1 food; later clock replay of wake-on still returns false!
            session.AdvanceAutonomy(new(5, 8, 3));
            Require(session.ReadAutonomy(new("a1")).Actor!.Step != null, "Woken actor did not start eating at tick 5.");
            Require(!session.ReportNeedDelta(new(br2Manifest.World, "wake-on", "a1", "energy", -5, 5, "weather", "frost", Wake: true)),
                "Replay after clock advance must return false.");

            // Pending Step must stay intact during NeedDelta
            string activeToken = session.ReadAutonomy(new("a1")).Actor!.Step!.Token;
            Require(session.ReportNeedDelta(new(br2Manifest.World, "during-step", "a1", "energy", 5, 5, "host", "snack")),
                "NeedDelta during active Step failed.");
            Require(session.ReadAutonomy(new("a1")).Actor!.Step!.Token == activeToken,
                "NeedDelta disturbed active pending Step.");

            // Advance to tick 7 so a1 settles (bin units: 10 -> 9), and verify a2 relief skips consumption
            session.AdvanceAutonomy(new(7, 8, 4));
            Require(session.ReadBehavior(new(TargetId: "bin")).Stock!.Units == 9, "Expected a1 consumption to reduce bin to 9.");
            Require(session.ReportNeedDelta(new(br2Manifest.World, "a2-drain", "a2", "energy", -30, 7, "weather", "cold")),
                "a2 drain failed.");
            Require(session.ReportNeedDelta(new(br2Manifest.World, "a2-feed", "a2", "energy", 35, 7, "host", "stew")),
                "a2 relief failed.");
            session.AdvanceAutonomy(new(8, 8, 5));
            Require(session.ReadBehavior(new(TargetId: "bin")).Stock!.Units == 9,
                "Positive external NeedDelta did not prevent redundant target consumption.");

            // br2 RetainNeedDeltas=10 across two epochs
            for (int i = 0; i < 40; i++)
                Require(session.ReportNeedDelta(new(br2Manifest.World, $"batch-{i}", "a2", "energy", i % 2 == 0 ? -1 : 1, 8, "host", "tick")),
                    $"Batch delta {i} failed.");

            session.Save();
            var ep1 = session.ReadStats().Epoch!;
            Require(ep1.FoldedNeedDeltas == 35, $"Expected 35 folded need deltas (45 total - 10 retained), got {ep1.FoldedNeedDeltas}.");

            for (int i = 40; i < 45; i++)
                Require(session.ReportNeedDelta(new(br2Manifest.World, $"batch-{i}", "a2", "energy", 1, 8, "host", "tick2")),
                    $"Batch delta {i} failed.");

            var tkt = session.BeginSave();
            CheckpointReceipt rec;
            while ((rec = session.SaveStatus(tkt)).State == "writing")
                System.Threading.Thread.Sleep(5);
            Require(rec.State == "durable", "Expected durable br2 need-delta save.");
            Require(session.ReadStats().Epoch!.FoldedNeedDeltas == 40, "Expected 40 folded need deltas in epoch 2.");
            sha = rec.PayloadSha256!;
        }

        using (var reopened = EngineSession.OpenVerified(br2Manifest, br2Slot, sha))
        {
            Require(reopened.ReadStats().Epoch!.FoldedNeedDeltas == 40, "Reopen lost FoldedNeedDeltas.");
            Require(!reopened.ReportNeedDelta(new(br2Manifest.World, "batch-0", "a2", "energy", -1, 8, "host", "tick")),
                "Idempotent replay of folded NeedDelta should return false.");
            bool foldedConflict = false;
            try { reopened.ReportNeedDelta(new(br2Manifest.World, "batch-0", "a2", "energy", -2, 8, "host", "tick")); }
            catch (InvalidOperationException) { foldedConflict = true; }
            Require(foldedConflict, "Conflicting replay of folded NeedDelta must throw InvalidOperationException.");
        }

        // Tampered Epoch.FoldedNeedDeltas mismatch must be rejected
        byte[] header = "SocietySim.Host/E\n"u8.ToArray();
        byte[] raw = File.ReadAllBytes(br2Slot);
        string jsonText;
        using (var ms = new MemoryStream(raw, header.Length + 32, raw.Length - header.Length - 32))
        using (var br = new BrotliStream(ms, CompressionMode.Decompress))
        using (var sr = new StreamReader(br, Encoding.UTF8))
            jsonText = sr.ReadToEnd();
        var rootNode = JsonNode.Parse(jsonText)!.AsObject();
        rootNode["epoch"]!["foldedNeedDeltas"] = 39;
        var pms = new MemoryStream();
        using (var bw = new BrotliStream(pms, CompressionLevel.Fastest, true))
        using (var sw = new StreamWriter(bw, new UTF8Encoding(false)))
            sw.Write(rootNode.ToJsonString());
        byte[] payload = pms.ToArray();
        byte[] digest = SHA256.HashData(payload);
        string badSlot = Path.Combine(directory, "bad-epoch-need.sim");
        using (var fs = File.Create(badSlot)) { fs.Write(header); fs.Write(digest); fs.Write(payload); }
        bool rejectedEpoch = false;
        try { EngineSession.OpenVerified(br2Manifest, badSlot, Convert.ToHexStringLower(digest)); }
        catch (InvalidDataException) { rejectedEpoch = true; }
        Require(rejectedEpoch, "Mismatched Epoch.FoldedNeedDeltas was accepted.");

        // 3. sim-mode negative-effect drain recovery (HIGH 1) & tightened sleep wake (LOW 2)
        string simSlot = Path.Combine(directory, "need-deltas-sim.sim");
        var simManifest = new HostManifest(1, "v4-nd-sim", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
        using (var sim = EngineSession.Connect(simManifest, simSlot))
        {
            sim.BindActor(new("hk-s1", "s1", "worker", [], [], [], []));
            sim.BindActor(new("hk-slp", "slp", "worker", [], [], [], []));
            sim.DefineNeed(new("energy", 100, 1));
            sim.DefineNeed(new("hydration", 100, 0));
            sim.DefineResource(new("food", 20));
            sim.DefineResource(new("water", 20));
            sim.DefineAction(new("dine", 1, "food", 1, 2, [new("energy", 40), new("hydration", -15)]));
            sim.DefineAction(new("sip", 1, "water", 1, 1, [new("hydration", 30)]));
            sim.AddNeed(new("s1", "energy", 50));
            sim.AddNeed(new("s1", "hydration", 85));
            sim.AddNeed(new("slp", "energy", 95));
            sim.AddNeed(new("slp", "hydration", 100));
            sim.SupplyTarget(new("bin", "food", 10, 1));
            sim.SupplyTarget(new("well", "water", 10, 1));
            sim.SetupAutonomy(new([new("s0", [], ["bin", "well"])], Execution: "sim"));
            sim.EnrollActor(new("s1", "s0", Threshold: 75, Importance: 0));
            sim.EnrollActor(new("slp", "s0", Threshold: 75, Importance: 0));

            sim.AdvanceAutonomy(new(0, 8, 1));
            Require(sim.ReadAutonomy(new("s1")).Actor!.Step?.ActionId == "dine" &&
                    sim.ReadBehavior(new(TargetId: "bin")).Stock!.Reserved == 1,
                "Expected s1 to start dine in sim mode.");
            Require(sim.ReadAutonomy(new("slp")).Actor!.Due == 16, "Expected slp to sleep until tick 16.");

            // Drain hydration below dine cost (-15) while dine is in flight
            Require(sim.ReportNeedDelta(new(simManifest.World, "sim-hyd-drain", "s1", "hydration", -75, 0, "heat", "dry", Wake: false)),
                "Expected sim-mode hydration drain to apply.");

            // Advance to tick 1 and test tightened wake on negative drain staying above threshold (94 -> 79 >= 75 -> Due 6)
            sim.AdvanceAutonomy(new(1, 8, 2));
            Require(sim.ReportNeedDelta(new(simManifest.World, "slp-tighten", "slp", "energy", -15, 1, "work", "fatigue", Wake: true)),
                "Expected partial negative drain on sleeper to apply.");
            Require(sim.ReadAutonomy(new("slp")).Actor!.Due == 6,
                $"Expected Due tightened to 6, got {sim.ReadAutonomy(new("slp")).Actor!.Due}.");

            // Advance to tick 2: dine MUST decline cleanly rather than throwing and corrupting queue
            sim.AdvanceAutonomy(new(2, 8, 3));
            var s1After = sim.ReadAutonomy(new("s1")).Actor!;
            var binAfter = sim.ReadBehavior(new(TargetId: "bin")).Stock!;
            Require(s1After.LastResult?.Kind == "declined" && binAfter.Units == 10 && binAfter.Reserved == 0,
                "Expected sim-mode unaffordable dine to decline cleanly and release reservation.");

            // Verify queue & actor remain healthy and complete follow-up sip at tick 3
            sim.AdvanceAutonomy(new(3, 8, 4));
            Require(sim.ReadBehavior(new(TargetId: "well")).Stock!.Units == 9,
                "Expected recovered actor in queue to consume follow-up sip cleanly.");
        }

        Console.WriteLine("PASS: reportNeedDelta bounds, replay/conflict, wake/relief, sim-drain recovery, br2 folding, and tamper rejection.");
    }
}
