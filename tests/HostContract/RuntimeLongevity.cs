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
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using SocietySim.Hosting;

internal static class RuntimeLongevityContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? contains = null) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            if (contains != null && !ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Wrong exception text '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static void RejectInner<TOuter>(Action attempt, string expectedInner) where TOuter : Exception
    {
        try { attempt(); }
        catch (TOuter ex)
        {
            string? inner = ex.InnerException?.Message;
            if (inner == null || !inner.Contains(expectedInner, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Wrong inner exception text '{inner ?? "<null>"}', expected '{expectedInner}'.");
            return;
        }
        throw new Exception($"Expected {typeof(TOuter).Name}.");
    }

    private static readonly JsonSerializerOptions TestDigestJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static string ComputeTestWorkDigest(JsonObject root, JsonObject work)
    {
        var imageClone = work.DeepClone().AsObject();
        imageClone["digest"] = "";
        var receipts = new JsonArray();
        if (root["behavior"]?["autonomy"]?["minds"] is JsonArray minds)
        {
            foreach (var mind in minds.OfType<JsonObject>()
                .OrderBy(x => x["profile"]?["actorId"]?.GetValue<string>(), StringComparer.Ordinal))
            {
                bool hasWork = mind["lastReceipt"]?["work"] != null;
                string? resKind = mind["lastResult"]?["kind"]?.GetValue<string>();
                if (!hasWork && resKind is not ("cancelled" or "checkpointed")) continue;
                var rec = new JsonObject();
                if (mind["lastReceipt"] is { } lr) rec["lastReceipt"] = lr.DeepClone();
                if (mind["lastResult"] is { } res) rec["lastResult"] = res.DeepClone();
                receipts.Add(rec);
            }
        }
        var payload = new JsonObject
        {
            ["world"] = root["world"]!.DeepClone(),
            ["image"] = imageClone,
            ["receipts"] = receipts
        };
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, TestDigestJson);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static string WriteTamperedWorkCheckpoint(string path, string? encoding, string sourcePath, Action<JsonObject> mutateWork)
    {
        WriteTamperedCheckpoint(path, encoding, sourcePath, root =>
        {
            var work = root["behavior"]!["autonomy"]!["work"]!.AsObject();
            string origDigest = work["digest"]!.GetValue<string>();
            string recomputed = ComputeTestWorkDigest(root, work);
            Require(recomputed == origDigest, $"WorkDigest recomputation mismatch before tamper: {recomputed} != {origDigest}");
            mutateWork(work);
            work["digest"] = ComputeTestWorkDigest(root, work);
        });
        return Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)[50..]));
    }

    internal static string ExtractJsonPayload(string checkpointPath)
    {
        byte[] raw = File.ReadAllBytes(checkpointPath);
        int nl = Array.IndexOf(raw, (byte)'\n');
        Require(nl > 0, "Invalid checkpoint header.");
        string header = Encoding.UTF8.GetString(raw, 0, nl + 1);
        byte[] body = raw[(nl + 1 + 32)..];
        if (header == "SocietySim.Host/1\n")
            return Encoding.UTF8.GetString(body);

        using var ms = new MemoryStream(body);
        using var br = new BrotliStream(ms, CompressionMode.Decompress);
        using var sr = new StreamReader(br, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    internal static void WriteTamperedCheckpoint(string path, string? encoding, string sourcePath, Action<JsonObject> mutate)
    {
        var root = JsonNode.Parse(ExtractJsonPayload(sourcePath))!.AsObject();
        mutate(root);
        byte[] rawJson = Encoding.UTF8.GetBytes(root.ToJsonString());
        byte[] payload = rawJson;
        if (encoding is "br1" or "br2")
        {
            using var ms = new MemoryStream();
            using (var br = new BrotliStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                br.Write(rawJson, 0, rawJson.Length);
            payload = ms.ToArray();
        }
        byte[] hdr = encoding switch
        {
            "br2" => "SocietySim.Host/E\n"u8.ToArray(),
            "br1" => "SocietySim.Host/B\n"u8.ToArray(),
            _ => "SocietySim.Host/1\n"u8.ToArray()
        };
        byte[] digest = SHA256.HashData(payload);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(hdr);
        fs.Write(digest);
        fs.Write(payload);
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }

    private sealed class EndlessZeroStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static AdvanceResult StepTo(EngineSession session, long until)
    {
        var all = new List<LifeEvent>();
        AdvanceResult last;
        do
        {
            long nextBatch = session.ReadAutonomy(new()).Batch + 1;
            last = session.AdvanceAutonomy(new(until, 256, nextBatch));
            all.AddRange(last.Events);
        }
        while (!last.CaughtUp);
        return last with { Events = [.. all] };
    }

    private static void TestCapabilitiesAndOptOutParity(string directory)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("needReconciliation", out var nrCap) && nrCap.Module == "behavior" && nrCap.Version == 1,
            "Missing needReconciliation capability.");
        Require(caps.TryGetValue("runtimeLongevity", out var rlCap) && rlCap.Module == "behavior" && rlCap.Version == 1,
            "Missing runtimeLongevity capability.");
        Require(caps.TryGetValue("locklessCheckpointExport", out var lxCap) && lxCap.Module == null && lxCap.Version == 1,
            "Missing locklessCheckpointExport capability.");

        foreach (string? enc in new[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            var mf = new HostManifest(1, $"rl-parity-{tag}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
            {
                CheckpointEncoding = enc,
                Compaction = enc == "br2" ? new CompactionPolicy(16, 16, 16) : null,
                RequiresCapabilities = new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["needReconciliation"] = 1,
                    ["runtimeLongevity"] = 1,
                    ["locklessCheckpointExport"] = 1
                }
            };
            Require(ModuleCatalog.Check(mf).Ready, $"Capability manifest failed for {tag}.");

            if (enc == null)
            {
                var badNonBr2 = new HostManifest(1, "rl-bad-comp", ["actorIds"], ["identity"])
                {
                    Compaction = new CompactionPolicy(8, 8, 8) { RetainSettledOrders = 10, RetainSettledHazards = 10 }
                };
                Require(!ModuleCatalog.Check(badNonBr2).Ready, "Compaction without br2 must fail validation.");
            }
            else
            {
                foreach (int badOrd in new[] { -1, 4097 })
                {
                    var badMf = mf with { Compaction = new CompactionPolicy(8, 8, 8) { RetainSettledOrders = badOrd } };
                    Require(!ModuleCatalog.Check(badMf).Ready, $"Out-of-range retainSettledOrders {badOrd} accepted.");
                }
                foreach (int badHz in new[] { -1, 257 })
                {
                    var badMf = mf with { Compaction = new CompactionPolicy(8, 8, 8) { RetainSettledHazards = badHz } };
                    Require(!ModuleCatalog.Check(badMf).Ready, $"Out-of-range retainSettledHazards {badHz} accepted.");
                }
            }

            string slotA = Path.Combine(directory, $"rl-zero-a-{tag}.sim");
            string slotB = Path.Combine(directory, $"rl-zero-b-{tag}.sim");
            foreach (string slot in new[] { slotA, slotB })
            {
                using var s = EngineSession.Connect(mf, slot);
                s.BindActor(new("hk-w1", "w1", "worker", Capabilities: ["witness"]));
                s.DefineNeed(new("energy", 100, 1));
                s.DefineResource(new("ration", 20));
                s.DefineAction(new("rest", 1, "ration", 1, 2, [new("energy", 40)]));
                s.SupplyTarget(new("bin", "ration", 10, 1));
                s.AddNeed(new("w1", "energy", 50));
                s.SetupAutonomy(new([new("s0", [], ["bin"])], Execution: "sim"));
                s.EnrollActor(new("w1", "s0", Threshold: 75));
                StepTo(s, 4);
                s.Save();
            }
            byte[] a = File.ReadAllBytes(slotA);
            byte[] b = File.ReadAllBytes(slotB);
            Require(a.SequenceEqual(b), $"Expected byte-identical opt-out parity for {tag}.");
            string json = ExtractJsonPayload(slotA);
            Require(!json.Contains("\"lastReconciliation\"", StringComparison.Ordinal) &&
                    !json.Contains("\"reconciliationRevision\"", StringComparison.Ordinal) &&
                    !json.Contains("\"compactedNeedDeltas\"", StringComparison.Ordinal),
                $"Unexpected longevity fields in opt-out {tag} save.");
        }
    }

    private static void TestNeedReconciliation(string directory)
    {
        string slot = Path.Combine(directory, "rl-reconcile.sim");
        var mf = new HostManifest(1, "rl-rec-w", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "network", "social"]);

        string savedSha;
        using (var s = EngineSession.Connect(mf, slot))
        {
            foreach (string id in new[] { "a1", "hlp", "lst", "disc", "ret", "dead", "car", "dep" })
                s.BindActor(new($"hk-{id}", id, "worker", Capabilities: ["witness"]));

            s.DefineNeed(new("energy", 100, 1));
            s.DefineNeed(new("focus", 100, 0));
            s.DefineResource(new("ration", 50));
            s.DefineAction(new("eat", 1, "ration", 1, 2, [new("energy", 40)]));
            s.DefineAction(new("roam", 1, "ration", 6, 6, [new("energy", 24)]) { Discretionary = true, Divisible = true });
            s.SupplyTarget(new("bin", "ration", 40, 1));

            foreach (string id in new[] { "a1", "hlp", "lst", "disc", "ret", "dead", "car", "dep" })
                s.AddNeed(new(id, "energy", 85));

            s.SetupAutonomy(new([new("s0", ["s1"], ["bin"]), new("s1", ["s0"], [])], Execution: "host")
            {
            });
            s.EnrollActor(new("a1", "s0", Threshold: 75));
            s.EnrollActor(new("hlp", "s0", Threshold: 50));
            s.EnrollActor(new("lst", "s0", Threshold: 50));
            s.EnrollActor(new("ret", "s0", Threshold: 50));
            s.EnrollActor(new("disc", "s0", Threshold: 60)
            {
                Discretionary = new(Enabled: true, Cooldown: 0, DwellTicks: 2, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });

            s.SetHelpPolicy(new("hlp", 1, 0, 200, "energy", 80, 1, "share", [new("lst", "share", true)]));
            StepTo(s, 1);

            s.BeginDeltaFeed(new(Capacity: 64));
            var rec1 = new NeedReconciliation(mf.World, "a1", "energy", 40, 1, 1, "gauge", "sync low");
            Require(s.ReconcileNeedLevel(rec1), "Initial ReconcileNeedLevel failed.");
            var deltas = s.PollDeltas(new(SinceCursor: 0, Limit: 16));
            Require(deltas.Entries.Any(e => e.Category == "behavior" && e.Kind == "reconcileNeedLevel" &&
                e.ActorId == "a1" && e.SubjectId == "energy" && e.ReferenceId == "gauge" && e.Amount == 40),
                "DeltaFeed missing reconcileNeedLevel event.");
            Require(!s.ReconcileNeedLevel(rec1), "Exact replay should return false.");
            Require(s.PollDeltas(new(SinceCursor: deltas.NextCursor, Limit: 16)).Entries.Length == 0,
                "Replay emitted duplicate delta.");

            // Wake = false updates level without resetting Due; Wake = true below threshold wakes sleeping actor
            Require(s.ReconcileNeedLevel(new(mf.World, "a1", "energy", 95, 2, 1, "gauge", "restored")),
                "Expected rev 2 restore.");
            StepTo(s, 2);
            var a1Sleep = s.ReadAutonomy(new("a1")).Actor!;
            Require(a1Sleep.Step == null && a1Sleep.Due > 2, "Expected a1 to sleep above threshold.");
            Require(s.ReconcileNeedLevel(new(mf.World, "a1", "energy", 45, 3, 2, "gauge", "quiet drain", Wake: false)),
                "Expected Wake=false reconciliation.");
            Require(s.ReadAutonomy(new("a1")).Actor!.Due > 2, "Wake=false woke sleeping actor.");
            Require(s.ReconcileNeedLevel(new(mf.World, "a1", "energy", 40, 4, 2, "gauge", "wake drain", Wake: true)),
                "Expected Wake=true reconciliation.");
            Require(s.ReadAutonomy(new("a1")).Actor!.Due == 2, "Wake=true did not set Due == tick.");

            // Help relief via ReconcileNeedLevel
            Require(s.ReconcileNeedLevel(new(mf.World, "hlp", "energy", 74, 1, 2, "gauge", "help trigger")),
                "Expected help trigger reconciliation.");
            StepTo(s, 3);
            var hlpState = s.ReadAutonomy(new("hlp")).Actor!;
            Require(hlpState.Help != null && hlpState.Help.State is "watching" or "delivered", "Expected active help state.");
            Require(s.ReconcileNeedLevel(new(mf.World, "hlp", "energy", 95, 2, 3, "gauge", "help resolved")),
                "Expected help relief reconciliation.");
            Require(s.ReadAutonomy(new("hlp")).Actor!.Help!.State == "resolved", "ReconcileNeedLevel did not resolve help.");

            // High-volume gauge updates (up to rev 2200) do NOT consume NeedDelta quota or throw
            for (long r = 5; r <= 2200; r++)
            {
                int lvl = (int)(76 + (r % 24));
                Require(s.ReconcileNeedLevel(new(mf.World, "a1", "energy", lvl, r, 3, "gauge", "periodic sync")),
                    $"High-volume reconciliation failed at rev {r}.");
            }
            var status = s.ReadBehavior(new BehaviorQuery(ActorId: "a1"));
            Require(status.Levels!.Single(l => l.NeedId == "energy").ReconciliationRevision == 2200,
                "ReconciliationRevision mismatch.");

            // Exact replay after tick advance
            var lastRec = new NeedReconciliation(mf.World, "a1", "energy", 76 + (2200 % 24), 2200, 3, "gauge", "periodic sync");
            StepTo(s, 4);
            Require(!s.ReconcileNeedLevel(lastRec), "Exact replay after tick advance failed.");

            // Negative controls: conflict, skipped rev, stale rev, invalid bounds, wrong world, unknown, wrong tick, retired, departed, dead, transit, readonly fork
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(lastRec with { Level = 50 }), "Conflicting need reconciliation revision");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "a1", "energy", 50, 2202, 4, "gauge", "skip")), "Expected next");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "a1", "energy", 50, 2199, 4, "gauge", "stale")), "Expected next");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "a1", "energy", -1, 2201, 4, "gauge", "neg")), "Invalid need reconciliation level");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "a1", "energy", 101, 2201, 4, "gauge", "over")), "Invalid need reconciliation level");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new("other", "a1", "energy", 50, 2201, 4, "gauge", "world")), "world mismatch");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "missing", "energy", 50, 1, 4, "gauge", "unk")), "Unknown actor");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "a1", "focus", 50, 1, 4, "gauge", "untracked")), "does not track");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "a1", "energy", 50, 2201, 3, "gauge", "old tick")), "must match the behavior clock");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "a1", "energy", 50, 2201, 4, "gauge", "  ")), "reason");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "a1", "energy", 50, 2201, 4, "gauge", new string('x', 257))), "reason");

            // Retire, Death, Exit, In-Transit checks
            var retSync = new NeedReconciliation(mf.World, "ret", "energy", 60, 1, 4, "gauge", "pre-retire");
            Require(s.ReconcileNeedLevel(retSync), "Pre-retire sync failed.");
            s.RetireActor(new(mf.World, "ret-ev", "ret", 1, 0, 4, "offline"));
            Require(!s.ReconcileNeedLevel(retSync), "Post-retire exact replay should return false.");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(retSync with { Revision = 2 }), "departed");

            s.RecordLifecycle(new("lc-seed", 4, "dead", "seed", Stage: "adult", HomeSite: "s0"));
            var deadSync = new NeedReconciliation(mf.World, "dead", "energy", 55, 1, 4, "gauge", "pre-death");
            Require(s.ReconcileNeedLevel(deadSync), "Pre-death sync failed.");
            s.RecordLifecycle(new("lc-die", 4, "dead", "death", Reason: "ended"));
            Require(!s.ReconcileNeedLevel(deadSync), "Post-death exact replay should return false.");
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(deadSync with { Revision = 2 }), "departed");

            s.RecordSocial(new("soc-exit", 4, "dep", "exit", Subject: "left"));
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "dep", "energy", 50, 1, 4, "gauge", "dep")), "departed");

            s.DefineSettlement(new("st-a", 4, "s0"));
            s.DefineSettlement(new("st-b", 4, "s1"));
            s.DefineRoute(new("rt-ab", 4, "r01", "s0", "s1", 1, 3));
            s.DispatchCaravan(new("car-1", 4, "convoy-1", "r01", "s0", "s1", "car"));
            Reject<ArgumentException>(() => s.ReconcileNeedLevel(new(mf.World, "car", "energy", 50, 1, 4, "gauge", "transit")), "In-transit");

            using var roFork = s.Fork(new ForkOptions(ReadOnly: true));
            Reject<InvalidOperationException>(() => roFork.ReconcileNeedLevel(new(mf.World, "a1", "energy", 50, 2201, 4, "gauge", "fork")));

            savedSha = s.ExportCheckpoint(slot + ".snap");
        }

        // Tamper checks on persisted LastReconciliation
        foreach (var mutator in new Action<JsonObject>[]
        {
            o => FindLevel(o, "a1", "energy")["lastReconciliation"]!["tick"] = 999,
            o => FindLevel(o, "a1", "energy")["lastReconciliation"]!["level"] = 101,
            o => FindLevel(o, "a1", "energy")["lastReconciliation"]!["revision"] = 0,
            o => FindLevel(o, "a1", "energy")["lastReconciliation"]!["world"] = "wrong"
        })
        {
            string bad = Path.Combine(directory, $"bad-rec-{Guid.NewGuid():N}.sim");
            WriteTamperedCheckpoint(bad, null, slot + ".snap", mutator);
            string badSha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(bad)[50..]));
            Reject<InvalidDataException>(() => { using var _ = EngineSession.OpenVerified(mf, bad, badSha); });
            File.Delete(bad);
        }

        using (var reopened = EngineSession.OpenVerified(mf, slot + ".snap", savedSha))
        {
            Require(reopened.ReadBehavior(new BehaviorQuery(ActorId: "a1")).Levels!.Single(l => l.NeedId == "energy").ReconciliationRevision == 2200,
                "Reopened ReconciliationRevision mismatch.");
            Reject<ArgumentException>(() => reopened.ReconcileNeedLevel(new(mf.World, "a1", "energy", 10, 2200, 4, "gauge", "conflict")),
                "Conflicting need reconciliation revision");
            Require(reopened.ReconcileNeedLevel(new(mf.World, "a1", "energy", 88, 2201, 4, "gauge", "post-reopen")),
                "Expected post-reopen rev 2201 to succeed.");
        }

        // Sim-execution discretionary preemption via Wake=true ReconcileNeedLevel
        var simMf = new HostManifest(1, "rl-rec-sim", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        using (var sim = EngineSession.Connect(simMf))
        {
            sim.BindActor(new("hk-d", "d", "worker"));
            sim.DefineNeed(new("energy", 100, 1));
            sim.DefineResource(new("ration", 50));
            sim.DefineAction(new("roam", 1, "ration", 6, 6, [new("energy", 24)]) { Discretionary = true, Divisible = true });
            sim.SupplyTarget(new("bin", "ration", 40, 1));
            sim.AddNeed(new("d", "energy", 85));
            sim.SetupAutonomy(new([new("s0", [], ["bin"])], Execution: "sim"));
            sim.EnrollActor(new("d", "s0", Threshold: 60)
            {
                Discretionary = new(Enabled: true, Cooldown: 0, DwellTicks: 2, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });
            StepTo(sim, 1);
            var activeBefore = sim.DiscretionaryStatus(new("d")).Actors.Single();
            Require(activeBefore.Active != null && sim.ReadAutonomy(new("d")).Actor!.Step != null,
                "Expected active sim discretionary step.");
            Require(sim.ReconcileNeedLevel(new(simMf.World, "d", "energy", 40, 1, 1, "gauge", "preempt need", Wake: true)),
                "Expected sim discretionary preemption reconciliation.");
            var afterPreempt = sim.DiscretionaryStatus(new("d")).Actors.Single();
            Require(afterPreempt.Active == null && afterPreempt.LastPreemptReason == "need",
                $"Expected sim discretionary preemption by need, got active={afterPreempt.Active}, reason={afterPreempt.LastPreemptReason}.");
        }
    }

    private static JsonObject FindLevel(JsonObject root, string actorId, string needId)
    {
        var actors = root["behavior"]!["actors"]!.AsArray();
        var actor = actors.First(a => a!["actorId"]!.GetValue<string>() == actorId)!.AsObject();
        return actor["levels"]!.AsArray().First(l => l!["needId"]!.GetValue<string>() == needId)!.AsObject();
    }

    private static void TestRuntimeNeedDeltaCompaction(string directory)
    {
        // 1. Mid-session folding without saving (RetainNeedDeltas = 8)
        string br2Slot = Path.Combine(directory, "rl-fold-br2.sim");
        var mf8 = new HostManifest(1, "rl-fold-8", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(16, 16, 16) { RetainNeedDeltas = 8 }
        };
        string sha8;
        using (var s = EngineSession.Connect(mf8, br2Slot))
        {
            s.BindActor(new("hk-w1", "w1", "worker"));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("w1", "energy", 50));
            for (int i = 0; i < 400; i++)
            {
                int delta = i % 2 == 0 ? 1 : -1;
                Require(s.ReportNeedDelta(new(mf8.World, $"nd-{i}", "w1", "energy", delta, 0, "work", "cycle")),
                    $"Delta nd-{i} failed.");
            }
            var preSaveEpoch = s.ReadStats().Epoch!;
            Require(preSaveEpoch.FoldedNeedDeltas is > 0, "Expected in-memory runtime NeedDelta folding before Save().");
            Require(!s.ReportNeedDelta(new(mf8.World, "nd-0", "w1", "energy", 1, 0, "work", "cycle")),
                "Folded delta replay before Save() must return false.");
            Reject<InvalidOperationException>(() => s.ReportNeedDelta(new(mf8.World, "nd-0", "w1", "energy", 2, 0, "work", "cycle")),
                "Conflicting");

            string t = s.BeginSave();
            while (s.SaveStatus(t).State == "writing") Thread.Sleep(1);
            var rc = s.SaveStatus(t);
            Require(rc.State == "durable", "BeginSave did not reach durable.");
            sha8 = rc.PayloadSha256!;
            var postSave = s.ReadStats().Epoch!;
            Require(postSave.FoldedNeedDeltas == 392 && postSave.Sequence == 1,
                $"Expected 392 folded deltas at seq 1, got {postSave.FoldedNeedDeltas}.");
        }
        using (var r = EngineSession.OpenVerified(mf8, br2Slot, sha8))
        {
            Require(!r.ReportNeedDelta(new(mf8.World, "nd-0", "w1", "energy", 1, 0, "work", "cycle")),
                "Folded delta replay after OpenVerified failed.");
            Reject<InvalidOperationException>(() => r.ReportNeedDelta(new(mf8.World, "nd-100", "w1", "energy", 9, 0, "work", "cycle")),
                "Conflicting");
        }

        // 2. Burst > MaxNeedDeltas (66,000 deltas) in br2 without intermediate saves
        string burstSlot = Path.Combine(directory, "rl-burst.sim");
        var mf16 = new HostManifest(1, "rl-burst-w", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(16, 16, 16) { RetainNeedDeltas = 16 }
        };
        string burstSha;
        using (var s = EngineSession.Connect(mf16, burstSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker"));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("w1", "energy", 50));
            for (int i = 0; i < 66_000; i++)
            {
                int delta = i % 2 == 0 ? 1 : -1;
                Require(s.ReportNeedDelta(new(mf16.World, $"b-{i}", "w1", "energy", delta, 0, "loop", "stress")),
                    $"Burst delta b-{i} failed.");
            }
            s.Save();
            burstSha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(burstSlot)[50..]));
            Require(s.ReadStats().Epoch!.FoldedNeedDeltas == 65_984,
                $"Expected 65984 folded deltas after 66000 burst, got {s.ReadStats().Epoch!.FoldedNeedDeltas}.");
        }
        using (var r = EngineSession.OpenVerified(mf16, burstSlot, burstSha))
        {
            Require(!r.ReportNeedDelta(new(mf16.World, "b-0", "w1", "energy", 1, 0, "loop", "stress")),
                "Burst folded replay b-0 failed.");
            Require(!r.ReportNeedDelta(new(mf16.World, "b-65999", "w1", "energy", -1, 0, "loop", "stress")),
                "Burst retained replay b-65999 failed.");
            Reject<InvalidOperationException>(() => r.ReportNeedDelta(new(mf16.World, "b-30000", "w1", "energy", 5, 0, "loop", "stress")),
                "Conflicting");
        }

        // 3. Plain mode rejects compactedNeedDeltas on restore
        string plainSlot = Path.Combine(directory, "rl-plain-nofold.sim");
        var plainMf = new HostManifest(1, "rl-plain-nf", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        using (var s = EngineSession.Connect(plainMf, plainSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker"));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("w1", "energy", 50));
            s.ReportNeedDelta(new(plainMf.World, "p-0", "w1", "energy", 1, 0, "src", "plain"));
            s.Save();
        }
        string tamperedPlain = Path.Combine(directory, "rl-plain-badfold.sim");
        WriteTamperedCheckpoint(tamperedPlain, null, plainSlot, o =>
        {
            o["behavior"]!["compactedNeedDeltas"] = new JsonObject
            {
                ["foldedCount"] = 1,
                ["foldedHashes"] = new JsonObject { ["x"] = new string('a', 32) }
            };
        });
        string badPlainSha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(tamperedPlain)[50..]));
        Reject<InvalidDataException>(() => { using var _ = EngineSession.OpenVerified(plainMf, tamperedPlain, badPlainSha); });

        // 4. Crossing MaxFoldedNeedDeltas (1,000,000) clamps cleanly at both save-time and runtime
        byte[] nearMaxBytes;
        string nearMaxSha;
        using (var seed = EngineSession.Connect(mf8))
        {
            seed.BindActor(new("hk-w1", "w1", "worker"));
            seed.DefineNeed(new("energy", 100, 0));
            seed.AddNeed(new("w1", "energy", 50));
            for (int i = 0; i < 9; i++)
                Require(seed.ReportNeedDelta(new(mf8.World, $"seed-fold-{i}", "w1", "energy", i % 2 == 0 ? 1 : -1, 0, "work", "seed")),
                    $"Seed delta {i} failed.");
            byte[] seedRaw = seed.ExportCheckpointBytes();
            string seedJson;
            using (var msIn = new MemoryStream(seedRaw, 50, seedRaw.Length - 50, writable: false))
            using (var brIn = new BrotliStream(msIn, CompressionMode.Decompress))
            using (var sr = new StreamReader(brIn, Encoding.UTF8))
                seedJson = sr.ReadToEnd();

            const string epMarker = "\"foldedNeedDeltas\":1";
            const string hashesMarker = "\"foldedCount\":1,\"foldedHashes\":{";
            int epIdx = seedJson.IndexOf(epMarker, StringComparison.Ordinal);
            int hashIdx = seedJson.IndexOf(hashesMarker, StringComparison.Ordinal);
            Require(hashIdx > 0 && epIdx > hashIdx, "Missing expected br2 foldedNeedDeltas markers in seed payload.");

            var sb = new StringBuilder(48 * 1024 * 1024);
            sb.Append(seedJson, 0, hashIdx);
            sb.Append("\"foldedCount\":999990,\"foldedHashes\":{");
            for (int i = 0; i < 999_989; i++)
                sb.Append("\"f").Append(i).Append("\":\"00000000000000000000000000000000\",");
            sb.Append(seedJson, hashIdx + hashesMarker.Length, epIdx - (hashIdx + hashesMarker.Length));
            sb.Append("\"foldedNeedDeltas\":999990");
            sb.Append(seedJson, epIdx + epMarker.Length, seedJson.Length - (epIdx + epMarker.Length));

            byte[] utf8 = Encoding.UTF8.GetBytes(sb.ToString());
            using var compMs = new MemoryStream();
            using (var brOut = new BrotliStream(compMs, CompressionLevel.Fastest, leaveOpen: true))
                brOut.Write(utf8, 0, utf8.Length);
            byte[] payload = compMs.ToArray();
            byte[] digest = SHA256.HashData(payload);
            nearMaxSha = Convert.ToHexStringLower(digest);
            nearMaxBytes = new byte[18 + 32 + payload.Length];
            "SocietySim.Host/E\n"u8.CopyTo(nearMaxBytes);
            digest.CopyTo(nearMaxBytes.AsSpan(18));
            payload.CopyTo(nearMaxBytes.AsSpan(50));
        }

        // 4a. Save-time clamp below runtime trigger (999,990 + 25 -> 1,000,000 folded + 23 live retained)
        byte[] clampedSaveBytes;
        string clampedSaveSha;
        using (var sA = EngineSession.OpenFromBytes(mf8, nearMaxBytes, nearMaxSha))
        {
            Require(sA.ReadStats().Epoch!.FoldedNeedDeltas == 999_990, "Seed 999,990 epoch mismatch.");
            for (int i = 0; i < 25; i++)
                Require(sA.ReportNeedDelta(new(mf8.World, $"cap-a-{i}", "w1", "energy", i % 2 == 0 ? 1 : -1, 0, "work", "cap")),
                    $"Save-clamp delta cap-a-{i} failed.");
            clampedSaveBytes = sA.ExportCheckpointBytes(out clampedSaveSha);
        }
        using (var rA = EngineSession.OpenFromBytes(mf8, clampedSaveBytes, clampedSaveSha))
        {
            Require(rA.ReadStats().Epoch!.FoldedNeedDeltas == 1_000_000,
                $"Expected save-time clamp at 1,000,000, got {rA.ReadStats().Epoch!.FoldedNeedDeltas}.");
            Require(!rA.ReportNeedDelta(new(mf8.World, "cap-a-0", "w1", "energy", 1, 0, "work", "cap")),
                "Save-clamped folded replay failed.");
            Reject<InvalidOperationException>(() => rA.ReportNeedDelta(new(mf8.World, "cap-a-0", "w1", "energy", 9, 0, "work", "cap")),
                "Conflicting");
            Require(!rA.ReportNeedDelta(new(mf8.World, "cap-a-24", "w1", "energy", 1, 0, "work", "cap")),
                "Save-clamped live replay failed.");
            Reject<InvalidOperationException>(() => rA.ReportNeedDelta(new(mf8.World, "cap-a-24", "w1", "energy", 9, 0, "work", "cap")),
                "Conflicting");
        }

        // 4b. Runtime compaction clamp across trigger (999,990 + 300 -> 1,000,000 folded + 298 live preserved across export/reopen)
        byte[] clampedRtBytes;
        string clampedRtSha;
        using (var sB = EngineSession.OpenFromBytes(mf8, nearMaxBytes, nearMaxSha))
        {
            for (int i = 0; i < 300; i++)
                Require(sB.ReportNeedDelta(new(mf8.World, $"cap-b-{i}", "w1", "energy", i % 2 == 0 ? 1 : -1, 0, "work", "cap")),
                    $"Runtime-clamp delta cap-b-{i} failed.");
            Require(!sB.ReportNeedDelta(new(mf8.World, "cap-b-0", "w1", "energy", 1, 0, "work", "cap")),
                "In-memory folded replay failed.");
            Reject<InvalidOperationException>(() => sB.ReportNeedDelta(new(mf8.World, "cap-b-0", "w1", "energy", 9, 0, "work", "cap")),
                "Conflicting");
            clampedRtBytes = sB.ExportCheckpointBytes(out clampedRtSha);
            Require(sB.ReadStats().Epoch!.FoldedNeedDeltas == 1_000_000 && sB.ReadStats().Epoch!.Sequence == 2,
                $"Expected exported runtime clamp at 1,000,000 (seq 2), got {sB.ReadStats().Epoch!.FoldedNeedDeltas} (seq {sB.ReadStats().Epoch!.Sequence}).");
        }
        using (var rB = EngineSession.OpenFromBytes(mf8, clampedRtBytes, clampedRtSha))
        {
            Require(rB.ReadStats().Epoch!.FoldedNeedDeltas == 1_000_000,
                $"Expected reopened runtime+save clamp at 1,000,000, got {rB.ReadStats().Epoch!.FoldedNeedDeltas}.");
            Require(!rB.ReportNeedDelta(new(mf8.World, "cap-b-0", "w1", "energy", 1, 0, "work", "cap")),
                "Runtime-clamped folded replay failed.");
            Reject<InvalidOperationException>(() => rB.ReportNeedDelta(new(mf8.World, "cap-b-0", "w1", "energy", 9, 0, "work", "cap")),
                "Conflicting");
            Require(!rB.ReportNeedDelta(new(mf8.World, "cap-b-299", "w1", "energy", -1, 0, "work", "cap")),
                "Runtime-clamped live replay failed.");
            Reject<InvalidOperationException>(() => rB.ReportNeedDelta(new(mf8.World, "cap-b-299", "w1", "energy", 9, 0, "work", "cap")),
                "Conflicting");
        }
    }

    private static void TestOpenEndedHazardsAndEviction(string directory)
    {
        // 1. Open-ended Until=null across 500 ticks, shelter + sim preemption + Discretionary compatibility + save/reopen + clear
        string slot = Path.Combine(directory, "rl-hazard-open.sim");
        var mf = new HostManifest(1, "rl-hz-open", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("hk-sim", "simA", "worker", Tags: ["ok"]));
            s.BindActor(new("hk-disc", "discB", "worker", Tags: ["ok"]));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("ration", 50));
            s.DefineAction(new("gather", 1, "ration", 4, 4, [new("energy", 40)], RequiredTag: "ok") { Divisible = true });
            s.DefineAction(new("patrol", 1, "ration", 4, 4, [new("energy", 12)], RequiredTag: "ok") { Discretionary = true, Divisible = true });
            s.SupplyTarget(new("bin", "ration", 40, 1));
            s.AddNeed(new("simA", "energy", 50));
            s.AddNeed(new("discB", "energy", 95));
            s.SetupAutonomy(new(
            [
                new("open", ["shelter"], ["bin"]),
                new("shelter", ["open"], []) { Sheltered = true }
            ], Execution: "sim"));
            s.EnrollActor(new("simA", "open", Threshold: 80));
            s.EnrollActor(new("discB", "shelter", Threshold: 60) { Discretionary = new(Enabled: true, Cooldown: 5) });

            // Start divisible gather step on simA at tick 0 (takes 4 ticks), then trigger open-ended hazard at tick 1
            StepTo(s, 0);
            Require(s.ReadAutonomy(new("simA")).Actor!.Step?.ActionId == "gather", "Expected simA to begin gather.");
            Require(s.ReportHazard(new("hz-open-1", "site", 50, "storm", 0, null, 1, "beacon", ["open"], Active: true)) == true,
                "Expected open-ended hazard to apply.");
            var hzInit = s.HazardStatus(new(ConditionId: "hz-open-1", ActiveOnly: true)).Hazards.Single();
            Require(hzInit.Until == null && hzInit.Effective, "Expected open-ended effective hazard.");

            // Advance 500 ticks cleanly without renewal or Discretionary crash/spin
            StepTo(s, 500);
            var hz500 = s.HazardStatus(new(ConditionId: "hz-open-1", ActiveOnly: true)).Hazards.Single();
            Require(hz500.Until == null && hz500.Effective, "Open-ended hazard expired prematurely.");
            Require(s.ReadAutonomy(new("simA")).Actor!.Place == "shelter", "simA did not shelter from open-ended hazard.");
            s.Save();
        }
        // Negative tamper on active Until=null with ExpiryEmitted=true
        string badHz = Path.Combine(directory, "rl-bad-hz.sim");
        WriteTamperedCheckpoint(badHz, null, slot, o =>
        {
            o["behavior"]!["autonomy"]!["hazards"]![0]!["expiryEmitted"] = true;
        });
        string badHzSha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(badHz)[50..]));
        Reject<InvalidDataException>(() => { using var _ = EngineSession.OpenVerified(mf, badHz, badHzSha); });

        using (var r = EngineSession.Connect(mf, slot))
        {
            Require(r.HazardStatus(new("hz-open-1", ActiveOnly: true)).Hazards.Single().Until == null,
                "Reopened open-ended hazard lost Until=null.");
            Require(r.ReportHazard(new("hz-open-1", "site", 0, "storm", 500, null, 2, "beacon", ["open"], Active: false)),
                "Clearing open-ended hazard failed.");
            Require(r.HazardStatus(new("hz-open-1", ActiveOnly: true)).Hazards.Length == 0,
                "Cleared open-ended hazard still active.");
            Reject<ArgumentException>(() => r.ReportHazard(new("hz-bad-fin", "global", 20, "gust", 500, 500, 1, "b", Active: true)),
                "finite positive duration");
            Reject<ArgumentException>(() => r.ReportHazard(new("hz-bad-clr", "global", 0, "gust", 500, 499, 1, "b", Active: false)),
                "until >= tick");
        }

        // 2. MaxHazards = 256 opt-out non-eviction + br2 RetainSettledHazards eviction & Mind.Shelter pinning
        string optOutHzSlot = Path.Combine(directory, "rl-hz-optout.sim");
        using (var s = EngineSession.Connect(mf, optOutHzSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker"));
            s.SetupAutonomy(new([new("s0", [], [])], Execution: "host", Retention: 5000));
            for (int i = 0; i < 256; i++)
                Require(s.ReportHazard(new($"hz-oo-{i:D3}", "global", 0, "gust", 0, null, 1, "b", Active: false)),
                    $"Opt-out cleared hazard {i} failed.");
            Reject<ArgumentException>(() => s.ReportHazard(new("hz-oo-256", "global", 0, "gust", 0, null, 1, "b", Active: false)),
                "The limit 'hazards' is reached: 256. Set compaction.retainSettledHazards below 256 to go on.");
        }

        var hzPruneMf = mf with
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(16, 16, 16) { RetainSettledHazards = 12 }
        };
        string evictSlot = Path.Combine(directory, "rl-hz-evict.sim");
        using (var s = EngineSession.Connect(hzPruneMf, evictSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker"));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("w1", "energy", 90));
            s.SetupAutonomy(new([new("open", ["shelter"], []), new("shelter", ["open"], []) { Sheltered = true }], Execution: "host"));
            s.EnrollActor(new("w1", "open", Threshold: 50));

            // Pin w1.Shelter onto "hz-pin" while host step is pending
            Require(s.ReportHazard(new("hz-pin", "site", 60, "storm", 0, null, 1, "beacon", ["open"], Active: true)),
                "Pin hazard failed.");
            var advPin = StepTo(s, 0);
            Require(advPin.Events.Single().Step!.Purpose == "shelter", "Expected shelter step referencing hz-pin.");
            StepTo(s, 1);
            // Clear hz-pin while Step is still waiting -> w1.Shelter stays pinned to "hz-pin"
            Require(s.ReportHazard(new("hz-pin", "site", 0, "storm", 1, null, 2, "beacon", ["open"], Active: false)),
                "Clear pinned hazard failed.");

            // Fill remaining 255 slots + overflow 20 more with settled hazards at tick=2 (> settle tick=1 of hz-pin)
            StepTo(s, 2);
            for (int i = 0; i < 275; i++)
            {
                Require(s.ReportHazard(new($"hz-fill-{i:D3}", "global", 0, "gust", 2, null, 1, "beacon", Active: false)),
                    $"Settled fill hazard {i} failed.");
            }
            // Earliest non-pinned hazards pruned while latest retained and hz-pin preserved
            Require(s.HazardStatus(new("hz-fill-000")).Hazards.Length == 0, "Expected earliest settled hazard pruned.");
            Require(s.HazardStatus(new("hz-fill-274")).Hazards.Length == 1, "Expected latest settled hazard retained.");
            Require(s.HazardStatus(new("hz-pin")).Hazards.Length == 1, "Pinned Mind.Shelter hazard was evicted!");
            s.Save();
        }
        using (var reopened = EngineSession.Connect(hzPruneMf, evictSlot))
        {
            Require(reopened.HazardStatus(new("hz-pin")).Hazards.Length == 1, "Reopened pinned hazard missing.");
        }

        // Verify 256 simultaneously ACTIVE hazards still reject #257 even with RetainSettledHazards=0
        string fullActiveSlot = Path.Combine(directory, "rl-hz-activecap.sim");
        var hzZeroMf = hzPruneMf with { Compaction = new CompactionPolicy(16, 16, 16) { RetainSettledHazards = 0 } };
        using (var s = EngineSession.Connect(hzZeroMf, fullActiveSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker"));
            s.SetupAutonomy(new([new("s0", [], [])], Execution: "host", Retention: 5000));
            for (int i = 0; i < 256; i++)
                Require(s.ReportHazard(new($"hz-act-{i:D3}", "global", 10, "storm", 0, 500, 1, "b", Active: true)),
                    $"Active hazard {i} failed.");
            Reject<ArgumentException>(() => s.ReportHazard(new("hz-act-256", "global", 10, "storm", 0, 500, 1, "b", Active: true)),
                "The limit 'hazards' is reached: 256.");
        }
    }

    private static void TestWorkOrderAndShortageEviction(string directory)
    {
        string slot = Path.Combine(directory, "rl-work-evict.sim");
        var mf = new HostManifest(1, "rl-work-evict", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(16, 16, 16) { RetainSettledOrders = 32 }
        };

        using (var s = EngineSession.Connect(mf, slot))
        {
            const int workerCount = 16;
            for (int w = 0; w < workerCount; w++)
                s.BindActor(new($"hk-w{w}", $"w{w}", "worker"));
            s.DefineNeed(new("energy", 100, 0));
            for (int w = 0; w < workerCount; w++)
                s.AddNeed(new($"w{w}", "energy", 95));

            s.SetupAutonomy(new([new("s0", [], [])], Execution: "host", Retention: 5000));
            for (int w = 0; w < workerCount; w++)
                s.EnrollActor(new($"w{w}", "s0", Threshold: 50));

            s.DefineProcedure(new("p-fast", 1, [new("op", "raw", "done", 1)]));
            s.DefineProcedure(new("p-res", 1, [new("op", "raw", "done", 2) { Resumable = true }]));
            s.DefineProcedure(new("p-pass", 1, [new("op", "cured", "done", 1)])
            {
                PassiveTransitions = [new("cure", "raw", "cured")]
            });

            // Open, deposit, apply passive transition, pickup, operate, checkpoint/resume, return/deliver, and cancel early orders
            long tickNow = 0;
            for (int w = 0; w < workerCount; w++)
                Require(s.ReportFacility(new($"w{w}", "s0", "host", 1, 0, true, true, [])), "Facility failed.");

            // Direct ReturnOrder with Last == null uses ReturnedAt=0 rather than Deadline=50000 for eviction ranking
            Require(s.OpenOrder(new("ord-ret-imm", "w1", "subj-ret-imm", 1, "done", "p-fast", 1, "done", "s0", "auth", 50000, Source: "host")),
                "ord-ret-imm open failed.");
            Require(s.ReturnOrder(new("ord-ret-imm", "w1", "auth", 0, "s0", "subj-ret-imm", 1, "done")),
                "ord-ret-imm return failed.");

            // Flexible-endpoint shortage with deadline shortened to 1 uses EffectiveShortageDeadline=1 rather than Order.Deadline=50000
            Require(s.PostShortageOrder(new("sh-ep-exp", "ord-ep-exp", "subj-ep-exp", 1, "raw", "p-fast", 1, "done", "s0", "auth", 50000,
                Source: "host", RequiredCapability: "witness") { Endpoints = [new("s0")] }),
                "sh-ep-exp post failed.");
            Require(s.UpdateOrderEndpoints(new("ord-ep-exp", "auth", 1, 0, [new("s0")], Deadline: 1)),
                "sh-ep-exp deadline update failed.");

            // Order 0: exercise PassiveChange cleanup upon eventual eviction
            Require(s.OpenOrder(new("ord-pass-0", "w0", "subj-pass-0", 1, "raw", "p-pass", 1, "done", "s0", "auth", 50000, Source: "host")),
                "ord-pass-0 failed.");
            Require(s.DepositOrder(new("ord-pass-0", "w0", "subj-pass-0", 1, "raw", "s0", "host", 0, 1, 0, 0, 1)),
                "Deposit ord-pass-0 failed.");
            Require(s.ReportPassiveChange(new("ord-pass-0", "obs-pass-0", "host", 0, "s0", 1, "subj-pass-0", 1, "raw", "cured")),
                "PassiveChange ord-pass-0 failed.");
            Require(s.ReportPickup(new("ord-pass-0", "w0", "subj-pass-0", 1, "cured", "s0", "host", 0, 1, 1, 0, 1, "ready")),
                "Pickup ord-pass-0 failed.");
            var collectEv = StepTo(s, tickNow).Events.Single(e => e.ActorId == "w0");
            tickNow++;
            StepTo(s, tickNow);
            Require(s.RespondAutonomy(new("w0", collectEv.Step!.Token, true) { Work = new("ord-pass-0", "subj-pass-0", 1, "cured", "s0", "host") }).Kind == "collected",
                "Collect ord-pass-0 failed.");
            Require(s.ReturnOrder(new("ord-pass-0", "w0", "auth", 0, "s0", "subj-pass-0", 1, "cured", DepositRevision: 1)),
                "Return ord-pass-0 failed.");

            // Order 0b: exercise OperationCheckpoint + CheckpointHistory cleanup upon eventual eviction
            Require(s.OpenOrder(new("ord-cp-0", "w0", "subj-cp-0", 1, "raw", "p-res", 1, "done", "s0", "auth", 50000, Source: "host")),
                "ord-cp-0 failed.");
            var cpStart = StepTo(s, tickNow).Events.Single(e => e.ActorId == "w0");
            tickNow++;
            StepTo(s, tickNow);
            long w0Rev = s.ResolveActor(new(ActorId: "w0"))!.Revision;
            Require(s.CheckpointOperation(new("w0", "ord-cp-0", "subj-cp-0", "auth", 0, w0Rev, cpStart.Step!.Token, "cp-ev-0",
                tickNow, "s0", "host", "p-res", 1, "op", 50, 1, "half", "pause")).Kind == "checkpointed",
                "Checkpoint ord-cp-0 failed.");
            Require(s.ContinueOperation(new("w0", "ord-cp-0", "auth", 0, "cp-ev-0", "resume", tickNow)),
                "Continue ord-cp-0 failed.");
            var cpResume = StepTo(s, tickNow).Events.Single(e => e.ActorId == "w0");
            tickNow++;
            StepTo(s, tickNow);
            Require(s.RespondAutonomy(new("w0", cpResume.Step!.Token, true)
                { Work = new("ord-cp-0", "subj-cp-0", 1, "done", "s0", "host") }).Kind == "processed",
                "Complete ord-cp-0 op failed.");
            var cpDeliv = StepTo(s, tickNow).Events.Single(e => e.ActorId == "w0");
            tickNow++;
            StepTo(s, tickNow);
            Require(s.RespondAutonomy(new("w0", cpDeliv.Step!.Token, true)
                { Work = new("ord-cp-0", "subj-cp-0", 1, "done", "s0", "host") }).Kind == "delivered",
                "Deliver ord-cp-0 failed.");
            tickNow++;
            StepTo(s, tickNow);

            // Order 1..20: unbatched cancelled ShortageOrders (must evict cleanly past 4,096)
            for (int c = 0; c < 20; c++)
            {
                string cid = $"sh-cancel-{c}";
                Require(s.PostShortageOrder(new(cid, $"ord-sc-{c}", $"subj-sc-{c}", 1, "raw", "p-fast", 1, "done", "s0", "auth", 50000, Source: "host")),
                    "Cancel shortage post failed.");
                Require(s.CancelShortageOrder(new(cid, "auth", tickNow, "obsolete")), "Cancel shortage failed.");
            }

            // Cycle 4,112 orders across 16 workers via fast operate -> deliver loop (2 ticks per wave)
            int totalCycled = 0;
            const int waves = 257; // 257 * 16 = 4,112 batches (+1 ord-pass-0 + 20 cancelled shortages = 4,133 > 4,096!)
            for (int wave = 0; wave < waves; wave++)
            {
                for (int w = 0; w < workerCount; w++)
                {
                    int ordIdx = wave * workerCount + w;
                    Require(s.OpenOrder(new($"ord-{ordIdx:D5}", $"w{w}", $"subj-{ordIdx:D5}", 1, "raw", "p-fast", 1, "done", "s0", "auth", 50000, Source: "host")),
                        $"OpenOrder ord-{ordIdx} failed.");
                    totalCycled++;
                }
                var opBatch = StepTo(s, tickNow);
                tickNow++;
                StepTo(s, tickNow);
                int opCount = 0;
                foreach (var ev in opBatch.Events)
                {
                    if (ev.Step?.Work?.Operation == "op")
                    {
                        var wk = ev.Step.Work;
                        var res = s.RespondAutonomy(new(ev.ActorId, ev.Step.Token, true)
                        {
                            Work = new(wk.OrderId, wk.SubjectId, wk.Quantity, "done", "s0", "host")
                        });
                        Require(res.Kind == "processed", "Expected processed.");
                        opCount++;
                    }
                }
                Require(opCount == workerCount, $"Wave {wave}: expected {workerCount} op receipts, got {opCount}.");
                var delivBatch = StepTo(s, tickNow);
                tickNow++;
                StepTo(s, tickNow);
                int delivCount = 0;
                foreach (var ev in delivBatch.Events)
                {
                    if (ev.Step?.Work != null && ev.Step.Work.Operation == null)
                    {
                        var wk = ev.Step.Work;
                        var res = s.RespondAutonomy(new(ev.ActorId, ev.Step.Token, true)
                        {
                            Work = new(wk.OrderId, wk.SubjectId, wk.Quantity, "done", "s0", "host")
                        });
                        Require(res.Kind == "delivered", "Expected delivered.");
                        delivCount++;
                    }
                }
                Require(delivCount == workerCount, $"Wave {wave}: expected {workerCount} deliver receipts, got {delivCount}.");
                tickNow++;
                StepTo(s, tickNow);
            }
            Require(totalCycled == 4112, "Unexpected cycle count.");
            // Verify earliest settled ord-ret-imm, sh-ep-exp, ord-pass-0 and ord-cp-0 were evicted while latest ord-04111 survived
            Reject<KeyNotFoundException>(() => s.OrderStatus(new("ord-ret-imm")));
            Reject<KeyNotFoundException>(() => s.ShortageStatus(new(TicketId: "sh-ep-exp")));
            Reject<KeyNotFoundException>(() => s.OrderStatus(new("ord-pass-0")));
            Reject<KeyNotFoundException>(() => s.OrderStatus(new("ord-cp-0")));
            Require(s.OrderStatus(new($"ord-{totalCycled - 1:D5}")).Status == "delivered", "Latest delivered order missing.");
            s.Save();
        }
        using (var reopened = EngineSession.Connect(mf, slot))
        {
            Require(reopened.OrderStatus(new("ord-04111")).Status == "delivered", "Reopened latest delivered order missing.");
        }

        // Verify 4,096 simultaneously active/unclaimed ShortageOrders still reject #4,097 even with RetainSettledOrders=0
        string fullSlot = Path.Combine(directory, "rl-work-full.sim");
        var fullOrdMf = mf with { Compaction = new CompactionPolicy(16, 16, 16) { RetainSettledOrders = 0 } };
        using (var s = EngineSession.Connect(fullOrdMf, fullSlot))
        {
            s.BindActor(new("hk-w0", "w0", "worker"));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("w0", "energy", 95));
            s.SetupAutonomy(new([new("s0", [], [])], Execution: "host", Retention: 5000));
            s.EnrollActor(new("w0", "s0", Threshold: 50));
            s.DefineProcedure(new("p-fast", 1, [new("op", "raw", "done", 1)]));
            for (int i = 0; i < 4096; i++)
                Require(s.PostShortageOrder(new($"tk-{i:D4}", $"o-{i:D4}", $"sub-{i:D4}", 1, "raw", "p-fast", 1, "done", "s0", "auth", 10000)),
                    $"Active shortage {i} failed.");
            Reject<ArgumentException>(() => s.PostShortageOrder(new("tk-4096", "o-4096", "sub-4096", 1, "raw", "p-fast", 1, "done", "s0", "auth", 10000)),
                "The limit 'orders' is reached: 4096.");
            Reject<ArgumentException>(() => s.OpenOrder(new("o-extra", "w0", "sub-extra", 1, "raw", "p-fast", 1, "done", "s0", "auth", 10000)),
                "The limit 'orders' is reached: 4096.");
        }

        // Verify pinning protects settled orders referenced by LastReceipt and AssetLoan.DueOnOrderId
        string pinSlot = Path.Combine(directory, "rl-work-pin.sim");
        using (var s = EngineSession.Connect(mf, pinSlot))
        {
            s.BindActor(new("hk-w0", "w0", "worker"));
            s.BindActor(new("hk-w1", "w1", "worker"));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("w0", "energy", 95));
            s.AddNeed(new("w1", "energy", 95));
            s.SetupAutonomy(new([new("s0", [], [])], Execution: "host", Retention: 5000));
            s.EnrollActor(new("w0", "s0", Threshold: 50));
            s.EnrollActor(new("w1", "s0", Threshold: 50));
            s.DefineProcedure(new("p-fast", 1, [new("op", "raw", "done", 1)]));
            s.ReportFacility(new("w0", "s0", "host", 1, 0, true, true, []));
            s.ReportFacility(new("w1", "s0", "host", 1, 0, true, true, []));

            // Settle ord-pin-loan on w1 (returned while active AssetLoan on w1 pins DueOnOrderId = "ord-pin-loan")
            Require(s.OpenOrder(new("ord-pin-loan", "w1", "sub-pin-loan", 1, "done", "p-fast", 1, "done", "s0", "auth", 50000, Source: "host")),
                "ord-pin-loan failed.");
            Require(s.BorrowAsset(new("ast-1", "kit", "w0", "w0", "w1", "auth", "ev-b1", 0, "s0", "intact", 500,
                [new("s0")], ["w0"], DueOnOrderId: "ord-pin-loan", Source: "host")),
                "BorrowAsset pinning ord-pin-loan failed.");
            Require(s.ReturnOrder(new("ord-pin-loan", "w1", "auth", 0, "s0", "sub-pin-loan", 1, "done")),
                "Return ord-pin-loan failed.");

            // Settle ord-pin-receipt on w0 via deliver so w0.LastReceipt references ord-pin-receipt
            Require(s.OpenOrder(new("ord-pin-receipt", "w0", "sub-pin-rec", 1, "done", "p-fast", 1, "done", "s0", "auth", 50000, Source: "host")),
                "ord-pin-receipt failed.");
            var dEv = StepTo(s, 0).Events.Single(e => e.ActorId == "w0");
            StepTo(s, 1);
            Require(s.RespondAutonomy(new("w0", dEv.Step!.Token, true)
                { Work = new("ord-pin-receipt", "sub-pin-rec", 1, "done", "s0", "host") }).Kind == "delivered",
                "Deliver ord-pin-receipt failed.");

            // Fill remaining 4,094 slots with cancelled unbatched shortages at tick 2 (later settle tick = 2 > tick = 0/1)
            StepTo(s, 2);
            for (int i = 0; i < 4094; i++)
            {
                Require(s.PostShortageOrder(new($"tk-u-{i:D4}", $"ou-{i:D4}", $"su-{i:D4}", 1, "raw", "p-fast", 1, "done", "s0", "auth", 50000, Source: "host")),
                    "Unbatched shortage failed.");
                Require(s.CancelShortageOrder(new($"tk-u-{i:D4}", "auth", 2, "clear")), "Cancel failed.");
            }
            // Add 10 more -> evicts tk-u-* instead of ord-pin-loan or ord-pin-receipt
            for (int i = 4094; i < 4104; i++)
            {
                Require(s.PostShortageOrder(new($"tk-u-{i:D4}", $"ou-{i:D4}", $"su-{i:D4}", 1, "raw", "p-fast", 1, "done", "s0", "auth", 50000, Source: "host")),
                    "Overflow post failed.");
                Require(s.CancelShortageOrder(new($"tk-u-{i:D4}", "auth", 2, "clear")), "Overflow cancel failed.");
            }
            Require(s.OrderStatus(new("ord-pin-loan")).Status == "returned", "Pinned DueOnOrderId order was evicted!");
            Require(s.OrderStatus(new("ord-pin-receipt")).Last?.Kind == "delivered", "Pinned LastReceipt order was evicted!");
            s.Save();
        }
        using (var reopened = EngineSession.Connect(mf, pinSlot))
        {
            Require(reopened.OrderStatus(new("ord-pin-loan")).Status == "returned", "Reopen failed for pinned loan order.");
        }

        // Reject tampered ReturnedAt values behind valid WorkDigest (exercising RestoreWork field-level guards)
        string badRetUnexpected = Path.Combine(directory, "rl-work-badret1.sim");
        string badRetSha1 = WriteTamperedWorkCheckpoint(badRetUnexpected, "br2", pinSlot, work =>
        {
            var batches = work["batches"]!.AsArray();
            var delivered = batches.First(b => b!["order"]!["orderId"]!.GetValue<string>() == "ord-pin-receipt")!.AsObject();
            delivered["returnedAt"] = 1;
        });
        RejectInner<InvalidDataException>(() => { using var _ = EngineSession.OpenVerified(mf, badRetUnexpected, badRetSha1); },
            "Unexpected return tick");

        string badRetFuture = Path.Combine(directory, "rl-work-badret2.sim");
        string badRetSha2 = WriteTamperedWorkCheckpoint(badRetFuture, "br2", pinSlot, work =>
        {
            var batches = work["batches"]!.AsArray();
            var returned = batches.First(b => b!["order"]!["orderId"]!.GetValue<string>() == "ord-pin-loan")!.AsObject();
            returned["returnedAt"] = 99999;
        });
        RejectInner<InvalidDataException>(() => { using var _ = EngineSession.OpenVerified(mf, badRetFuture, badRetSha2); },
            "Bad return");

        string badRetNeg = Path.Combine(directory, "rl-work-badret3.sim");
        string badRetSha3 = WriteTamperedWorkCheckpoint(badRetNeg, "br2", pinSlot, work =>
        {
            var batches = work["batches"]!.AsArray();
            var returned = batches.First(b => b!["order"]!["orderId"]!.GetValue<string>() == "ord-pin-loan")!.AsObject();
            returned["returnedAt"] = -1;
        });
        RejectInner<InvalidDataException>(() => { using var _ = EngineSession.OpenVerified(mf, badRetNeg, badRetSha3); },
            "Bad return");

        // Reject ReturnedAt < b.Last.Tick behind valid WorkDigest
        string retAfterSlot = Path.Combine(directory, "rl-work-retafter.sim");
        var retAfterMf = mf with { Compaction = new CompactionPolicy(8, 8, 8) { RetainSettledOrders = 8 } };
        using (var s = EngineSession.Connect(retAfterMf, retAfterSlot))
        {
            s.BindActor(new("hk-w0", "w0", "worker"));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("w0", "energy", 95));
            s.SetupAutonomy(new([new("s0", [], [])], Execution: "host", Retention: 5000));
            s.EnrollActor(new("w0", "s0", Threshold: 50));
            s.DefineProcedure(new("p-pass", 1, [new("op", "cured", "done", 1)]) { PassiveTransitions = [new("cure", "raw", "cured")] });
            s.ReportFacility(new("w0", "s0", "host", 1, 0, true, true, []));
            s.OpenOrder(new("ord-ret-after", "w0", "sub-ret-after", 1, "raw", "p-pass", 1, "done", "s0", "auth", 50000, Source: "host"));
            s.DepositOrder(new("ord-ret-after", "w0", "sub-ret-after", 1, "raw", "s0", "host", 0, 1, 0, 0, 1));
            s.ReportPassiveChange(new("ord-ret-after", "obs-ra", "host", 0, "s0", 1, "sub-ret-after", 1, "raw", "cured"));
            s.ReportPickup(new("ord-ret-after", "w0", "sub-ret-after", 1, "cured", "s0", "host", 0, 1, 1, 0, 1, "ready"));
            var collectEv = StepTo(s, 0).Events.Single(e => e.ActorId == "w0");
            StepTo(s, 1);
            Require(s.RespondAutonomy(new("w0", collectEv.Step!.Token, true)
                { Work = new("ord-ret-after", "sub-ret-after", 1, "cured", "s0", "host") }).Kind == "collected",
                "Collect ord-ret-after failed.");
            Require(s.ReturnOrder(new("ord-ret-after", "w0", "auth", 0, "s0", "sub-ret-after", 1, "cured", DepositRevision: 1)),
                "Return ord-ret-after failed.");
            s.Save();
        }
        string badRetBeforeLast = Path.Combine(directory, "rl-work-badret4.sim");
        string badRetSha4 = WriteTamperedWorkCheckpoint(badRetBeforeLast, "br2", retAfterSlot, work =>
        {
            var batches = work["batches"]!.AsArray();
            var returned = batches.First(b => b!["order"]!["orderId"]!.GetValue<string>() == "ord-ret-after")!.AsObject();
            returned["returnedAt"] = 0; // < b.Last.Tick (1)
        });
        RejectInner<InvalidDataException>(() => { using var _ = EngineSession.OpenVerified(retAfterMf, badRetBeforeLast, badRetSha4); },
            "Bad return");
    }

    private static void TestLocklessExportAndStreamRestore(string directory)
    {
        foreach (string? enc in new[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            var mf = new HostManifest(1, $"rl-exp-{tag}", ["actorIds", "witnesses"], ["identity", "memory"])
            {
                CheckpointEncoding = enc,
                Compaction = enc == "br2" ? new CompactionPolicy(8, 8, 8) : null
            };
            string liveSlot = Path.Combine(directory, $"rl-live-{tag}.sim");
            string exportPath = Path.Combine(directory, $"rl-export-{tag}.sim");

            using var live = EngineSession.Connect(mf, liveSlot);
            live.BindActor(new("hk-w1", "w1", "worker", Capabilities: ["witness"]));
            live.Observe(new("e-1", 0, "Signal observed.", ["w1"]));
            string sha1 = live.ExportCheckpoint(exportPath);
            Require(!File.Exists(exportPath + ".lock"), $"ExportCheckpoint created .lock sidecar for {tag}!");

            // Live session's own lock stays held
            Reject<IOException>(() =>
            {
                using var _ = new FileStream(liveSlot + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            });
            Reject<ArgumentException>(() => live.ExportCheckpoint(liveSlot), "slot");
            Reject<ArgumentException>(() => live.ExportCheckpoint(liveSlot + ".lock"), "lock");
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
                Reject<ArgumentException>(() => live.ExportCheckpoint(liveSlot + ".LOCK"), "lock");

            // Repeated overwrite export
            live.Observe(new("e-2", 1, "Second signal observed.", ["w1"]));
            string sha2 = live.ExportCheckpoint(exportPath);
            Require(sha2 != sha1 && !File.Exists(exportPath + ".lock"), "Overwrite export failed or left .lock.");
            using (var v = EngineSession.OpenVerified(mf, exportPath, sha2))
                Require(v.Recall("w1").Length == 2, "OpenVerified missing exported memories.");

            // ExportCheckpoint(non-seekable Stream) + ExportCheckpointBytes(out sha) + OpenFromBytes + OpenFromStream (offset + non-seekable)
            using var rawStream = new MemoryStream();
            using (var nsOut = new NonSeekableStream(rawStream))
            {
                string streamSha = live.ExportCheckpoint(nsOut);
                Require(streamSha == sha2 || enc == "br2", "Stream export digest mismatch."); // br2 epoch increments
                byte[] exportedBytes = rawStream.ToArray();
                string actualSha = Convert.ToHexStringLower(SHA256.HashData(exportedBytes[50..]));
                Require(actualSha == streamSha, "Exported stream bytes SHA mismatch.");

                // Non-seekable OpenFromStream
                using var nsIn = new NonSeekableStream(new MemoryStream(exportedBytes, writable: false));
                using (var sStream = EngineSession.OpenFromStream(mf, nsIn, actualSha))
                    Require(sStream.Recall("w1").Length == 2, "Non-seekable OpenFromStream recall mismatch.");

                // Seekable OpenFromStream at non-zero starting offset
                byte[] prefixed = [.. new byte[] { 1, 2, 3, 4, 5, 6, 7 }, .. exportedBytes];
                using var offsetMs = new MemoryStream(prefixed, writable: false);
                offsetMs.Position = 7;
                using (var sOffset = EngineSession.OpenFromStream(mf, offsetMs, actualSha))
                    Require(sOffset.Recall("w1").Length == 2, "Offset OpenFromStream recall mismatch.");

                // OpenFromBytes & ExportCheckpointBytes
                byte[] rawBytes = live.ExportCheckpointBytes(out string bytesSha);
                using var sBytes = EngineSession.OpenFromBytes(mf, rawBytes, bytesSha);
                Require(sBytes.Recall("w1").Length == 2, "OpenFromBytes recall mismatch.");

                // Corrupted byte, wrong SHA, malformed SHA
                byte[] corrupt = [.. rawBytes];
                corrupt[^1] ^= 0xFF;
                Reject<InvalidDataException>(() => EngineSession.OpenFromBytes(mf, corrupt));
                Reject<InvalidDataException>(() => EngineSession.OpenFromBytes(mf, rawBytes, new string('0', 64)));
                Reject<ArgumentException>(() => EngineSession.OpenFromBytes(mf, rawBytes, "not-a-sha"));
            }

            if (enc == "br2")
            {
                Require(live.ReadStats().Epoch!.Sequence >= 2, "br2 export did not increment epoch sequence.");
            }
        }

        // In-memory session (slot == null) can export without disk slot
        var memMf = new HostManifest(1, "rl-inmem", ["actorIds", "witnesses"], ["identity", "memory"]);
        using (var inMem = EngineSession.Connect(memMf))
        {
            inMem.BindActor(new("hk-m1", "m1", "worker", Capabilities: ["witness"]));
            inMem.Observe(new("me-1", 0, "In memory.", ["m1"]));
            string memExport = Path.Combine(directory, "rl-inmem-exp.sim");
            string memSha = inMem.ExportCheckpoint(memExport);
            Require(!File.Exists(memExport + ".lock"), "In-memory ExportCheckpoint created .lock.");
            using var reopened = EngineSession.OpenVerified(memMf, memExport, memSha);
            Require(reopened.Recall("m1").Single().EventId == "me-1", "Reopened in-memory export mismatch.");

            // Reject export on Fork, export to existing directory, non-writable stream
            using var roFork = inMem.Fork(new ForkOptions(ReadOnly: true));
            Reject<InvalidOperationException>(() => roFork.ExportCheckpoint(memExport), "ephemeral");
            Reject<InvalidOperationException>(() => roFork.ExportCheckpointBytes(), "ephemeral");
            Reject<ArgumentException>(() => inMem.ExportCheckpoint(directory), "directory");
            using var readOnlyMs = new MemoryStream(new byte[16], writable: false);
            Reject<ArgumentException>(() => inMem.ExportCheckpoint(readOnlyMs), "writable");
        }

        // Truncated & oversized non-seekable streams fail cleanly before OOM
        byte[] hdr = "SocietySim.Host/1\n"u8.ToArray();
        byte[] zeroHash = new byte[32];
        Reject<InvalidDataException>(() =>
        {
            using var s = EngineSession.OpenFromStream(memMf, new NonSeekableStream(new MemoryStream([1, 2, 3])));
        }, "Invalid checkpoint length");
        Reject<InvalidDataException>(() =>
        {
            using var s = EngineSession.OpenFromStream(memMf, new NonSeekableStream(new MemoryStream([.. hdr, .. zeroHash[..5]])));
        }, "Invalid checkpoint length");
        Reject<InvalidDataException>(() =>
        {
            using var s = EngineSession.OpenFromStream(memMf, new NonSeekableStream(new MemoryStream([.. hdr, .. zeroHash])));
        }, "Invalid checkpoint length");
        Reject<InvalidDataException>(() =>
        {
            // Prefix valid header + hash followed by endless stream -> stops at 128 MiB limit
            var prefixStream = new ConcatHeaderStream([.. hdr, .. zeroHash], new EndlessZeroStream());
            using var s = EngineSession.OpenFromStream(memMf, prefixStream);
        }, "Invalid checkpoint length");

        // Export blocked while BeginSave() writer holds background capture lock
        var pair = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, maxConcurrencyLevel: 1);
        var scheduler = pair.ExclusiveScheduler;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        string bgSlot = Path.Combine(directory, "rl-bg-export.sim");
        using (var s = EngineSession.Connect(memMf, bgSlot))
        {
            s.BindActor(new("hk-m1", "m1", "worker", Capabilities: ["witness"]));
            Task held = Task.Factory.StartNew(() => { entered.Set(); release.Wait(); },
                CancellationToken.None, TaskCreationOptions.None, scheduler);
            try
            {
                Require(entered.Wait(TimeSpan.FromSeconds(30)), "Scheduler gate timeout.");
                string ticket = s.BeginSave(scheduler);
                Reject<InvalidOperationException>(() => s.ExportCheckpoint(bgSlot + ".exp"), "still writing");
                Reject<InvalidOperationException>(() => s.ExportCheckpointBytes(), "still writing");
                release.Set();
                held.GetAwaiter().GetResult();
                Require(SpinWait.SpinUntil(() => s.SaveStatus(ticket).State != "writing", TimeSpan.FromSeconds(10)),
                    "Background save timeout.");
            }
            finally
            {
                release.Set();
                pair.Complete();
                pair.Completion.GetAwaiter().GetResult();
            }
        }
    }

    private sealed class ConcatHeaderStream(byte[] prefix, Stream tail) : Stream
    {
        private int pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (pos < prefix.Length)
            {
                int copy = Math.Min(count, prefix.Length - pos);
                Array.Copy(prefix, pos, buffer, offset, copy);
                pos += copy;
                return copy;
            }
            return tail.Read(buffer, offset, count);
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    public static void Check(string directory)
    {
        string workDir = Path.Combine(directory, "runtime-longevity");
        Directory.CreateDirectory(workDir);
        TestCapabilitiesAndOptOutParity(workDir);
        TestNeedReconciliation(workDir);
        TestRuntimeNeedDeltaCompaction(workDir);
        TestOpenEndedHazardsAndEviction(workDir);
        TestWorkOrderAndShortageEviction(workDir);
        TestLocklessExportAndStreamRestore(workDir);
        Console.WriteLine("PASS: runtime longevity (reconcileNeedLevel, br2 folding, open-ended hazards, hazard/order eviction, lockless export).");
    }
}
