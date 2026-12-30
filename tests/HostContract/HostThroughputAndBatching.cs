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

internal static class HostThroughputAndBatching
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

    private static List<LifeEvent> AdvanceToTick(EngineSession s, long until, ref long batch, string? sessionId = null, int budget = 32)
    {
        var all = new List<LifeEvent>();
        for (int guard = 0; guard < 32; guard++)
        {
            var res = s.AdvanceAutonomy(new(until, budget, ++batch) { SessionId = sessionId });
            all.AddRange(res.Events);
            if (res.Tick >= until && res.CaughtUp) return all;
        }
        throw new Exception($"AdvanceToTick failed to reach {until}.");
    }

    private static string ExtractJsonPayload(string checkpointPath)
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

    private static void WriteTamperedCheckpoint(string path, string? encoding, string sourcePath, Action<JsonObject> mutate)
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

    private static string Sha256File(string path) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        CheckCapabilitiesAndParity(root);
        CheckApplyHostFrameAtomicityAndForks(root);
        CheckZeroAllocScalarLookups(root);
        CheckClampAndSafeResponses(root);
        CheckBatchStatusesAndPlacementDeltas(root);
        Console.WriteLine("PASS: HostThroughputAndBatching (#270/#286) all 5 contract suites verified.");
    }

    private static void CheckCapabilitiesAndParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("hostFrameBatch", out var hf) && hf == new CapabilityInfo(null, 1),
            "Missing session capability hostFrameBatch=1.");
        Require(caps.TryGetValue("batchStatus", out var bs) && bs == new CapabilityInfo("behavior", 1),
            "Missing behavior capability batchStatus=1.");
        Require(caps.TryGetValue("safeResponse", out var sr) && sr == new CapabilityInfo("behavior", 1),
            "Missing behavior capability safeResponse=1.");

        var behSpec = ModuleCatalog.Describe().First(m => m.Id == "behavior");
        Require(behSpec.BatchStatusVersion == 1 && behSpec.SafeResponseVersion == 1,
            "Behavior ModuleSpec missing batchStatusVersion/safeResponseVersion.");
        Require(new[] { "behaviorStatuses", "autonomyStatuses", "tryRespondAutonomy", "tryRespondExecution" }
            .All(op => behSpec.Operations.Contains(op)), "Behavior operations missing Sprint C ops.");

        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            var comp = enc == "br2" ? new CompactionPolicy() { RetainNeedDeltas = 8 } : null;
            string pSeq = Path.Combine(root, $"parity-seq-{tag}.sim");
            string pObs = Path.Combine(root, $"parity-obs-{tag}.sim");

            HostManifest Cfg() => new(1, "parity-w",
                ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
                ["identity", "memory", "behavior"])
            { Judgment = "exact",
                CheckpointEncoding = enc,
                Compaction = comp,
                RequiresCapabilities = new Dictionary<string, int>
                {
                    ["hostFrameBatch"] = 1,
                    ["batchStatus"] = 1,
                    ["safeResponse"] = 1
                }
            };

            var b1 = new ActorBinding("hk-a1", "a1", "worker", Tags: ["ops"], Capabilities: ["witness"]);
            var b2 = new ActorBinding("hk-a2", "a2", "worker", Tags: ["ops"]);
            var tRec = new TargetReconciliation("parity-w", "t1", 9, 1, 0, "host", "sync");
            var nRec = new NeedReconciliation("parity-w", "a1", "focus", 42, 1, 0, "host", "sync");
            var nDelta = new NeedDelta("parity-w", "nd-1", "a2", "focus", -5, 0, "host", "work", Wake: true);
            var obs1 = new Observation("ob-1", 0, "Depot stocked.", ["a1"], Site: "hub", Kind: "stock", Subject: "t1");

            void InitCommon(EngineSession s)
            {
                s.DefineNeed(new("focus", 100, 1, Weight: 2));
                s.DefineResource(new("tool", 20));
                s.DefineAction(new("craft", 1, "tool", 1, 2, [new("focus", 30)], RequiredTag: "ops"));
                s.SupplyTarget(new("t1", "tool", 10, 1));
                s.SetupAutonomy(new([new("hub", ["outpost"], ["t1"]), new("outpost", ["hub"], [])], Execution: "host"));
                s.BindActor(new("hk-init", "init", "worker", Tags: ["ops"], Capabilities: ["witness"]));
                s.AddNeed(new("a1", "focus", 60));
                s.AddNeed(new("a2", "focus", 60));
                s.EnrollActor(new("a1", "hub"));
                s.EnrollActor(new("a2", "hub"));
            }

            // Session A: standalone sequential calls, no batch queries/lookups
            using (var s = EngineSession.Connect(Cfg(), pSeq))
            {
                s.BindActor(b1);
                s.BindActor(b2);
                InitCommon(s);
                Require(s.ReconcileTarget(tRec), "Seq ReconcileTarget failed.");
                Require(s.ReconcileNeedLevel(nRec), "Seq ReconcileNeedLevel failed.");
                Require(s.ReportNeedDelta(nDelta), "Seq ReportNeedDelta failed.");
                Require(s.Observe(obs1), "Seq Observe failed.");
                long batch = 0;
                AdvanceToTick(s, 1, ref batch);
                s.Save();
            }

            // Session B: identical calls + read lookups & batch statuses (must be read-only / opt-out neutral)
            using (var s = EngineSession.Connect(Cfg(), pObs))
            {
                s.BindActor(b1);
                s.BindActor(b2);
                InitCommon(s);
                s.ReconcileTarget(tRec);
                s.ReconcileNeedLevel(nRec);
                s.ReportNeedDelta(nDelta);
                s.Observe(obs1);
                Require(s.TryGetNeedLevel("a1", "focus", out int lv) && lv == 42, "Lookup focus mismatch.");
                Require(s.TryGetTargetStock("t1", out int u, out _) && u == 9, "Lookup stock mismatch.");
                Require(s.TryGetActorPlace("a1", out string? pl) && pl == "hub", "Lookup place mismatch.");
                var bsView = s.ReadBehaviorStatuses();
                var auView = s.ReadAutonomyStatuses(new(IncludeSightings: true));
                Require(bsView.ActorSnapshots.Length == 2 && auView.Actors.Length == 2, "Batch view count mismatch.");
                long batch = 0;
                AdvanceToTick(s, 1, ref batch);
                s.Save();
            }

            // Compare frame containing BindActors + ReconcileTargets + ReconcileNeeds + NeedDeltas + Observations against sequential standalone order:
            string pSeqOrder = Path.Combine(root, $"parity-seq-ord-{tag}.sim");
            string pFrmOrder = Path.Combine(root, $"parity-frm-ord-{tag}.sim");
            DeltaBatch seqOrdDeltas;
            DeltaBatch frmOrdDeltas;
            using (var s = EngineSession.Connect(Cfg(), pSeqOrder))
            {
                s.BindActor(new("hk-a1", "a1", "worker", Tags: ["ops"]));
                s.BindActor(b2);
                s.DefineNeed(new("focus", 100, 1, Weight: 2));
                s.DefineResource(new("tool", 20));
                s.DefineAction(new("craft", 1, "tool", 1, 2, [new("focus", 30)], RequiredTag: "ops"));
                s.SupplyTarget(new("t1", "tool", 10, 1));
                s.SetupAutonomy(new([new("hub", ["outpost"], ["t1"]), new("outpost", ["hub"], [])], Execution: "host"));
                s.AddNeed(new("a1", "focus", 60));
                s.AddNeed(new("a2", "focus", 60));
                s.EnrollActor(new("a1", "hub"));
                s.EnrollActor(new("a2", "hub"));
                s.BeginDeltaFeed(new(IncludePrivate: true));
                Require(s.BindActor(b1 with { ExpectedRevision = 1 }), "Seq BindActor rev1 failed.");
                Require(s.ReconcileTarget(tRec), "Seq ReconcileTarget failed.");
                Require(s.ReconcileNeedLevel(nRec), "Seq ReconcileNeedLevel failed.");
                Require(s.ReportNeedDelta(nDelta), "Seq ReportNeedDelta failed.");
                Require(s.Observe(obs1), "Seq Observe failed.");
                seqOrdDeltas = s.PollDeltas(new(SinceCursor: 0));
                long batch = 0;
                AdvanceToTick(s, 1, ref batch);
                s.Save();
            }
            using (var s = EngineSession.Connect(Cfg(), pFrmOrder))
            {
                s.BindActor(new("hk-a1", "a1", "worker", Tags: ["ops"]));
                s.BindActor(b2);
                s.DefineNeed(new("focus", 100, 1, Weight: 2));
                s.DefineResource(new("tool", 20));
                s.DefineAction(new("craft", 1, "tool", 1, 2, [new("focus", 30)], RequiredTag: "ops"));
                s.SupplyTarget(new("t1", "tool", 10, 1));
                s.SetupAutonomy(new([new("hub", ["outpost"], ["t1"]), new("outpost", ["hub"], [])], Execution: "host"));
                s.AddNeed(new("a1", "focus", 60));
                s.AddNeed(new("a2", "focus", 60));
                s.EnrollActor(new("a1", "hub"));
                s.EnrollActor(new("a2", "hub"));
                s.BeginDeltaFeed(new(IncludePrivate: true));
                var fr = s.ApplyHostFrame(new(
                    0,
                    BindActors: [b1 with { ExpectedRevision = 1 }],
                    ReconcileTargets: [tRec],
                    ReconcileNeeds: [nRec],
                    NeedDeltas: [nDelta],
                    Observations: [obs1]));
                Require(fr.ActorsBound == 1 && fr.TargetsReconciled == 1 && fr.NeedsReconciled == 1 &&
                    fr.NeedDeltasApplied == 1 && fr.ObservationsRecorded == 1 && fr.TotalApplied == 5,
                    $"Unexpected HostFrameResult: {fr}");
                frmOrdDeltas = s.PollDeltas(new(SinceCursor: 0));
                long batch = 0;
                AdvanceToTick(s, 1, ref batch);
                s.Save();
            }

            Require(ExtractJsonPayload(pSeq) == ExtractJsonPayload(pObs) && Sha256File(pSeq) == Sha256File(pObs),
                $"Opt-out parity mismatch ({tag}): lookups/batch reads changed checkpoint.");
            Require(ExtractJsonPayload(pSeqOrder) == ExtractJsonPayload(pFrmOrder) && Sha256File(pSeqOrder) == Sha256File(pFrmOrder),
                $"ApplyHostFrame vs standalone parity mismatch ({tag}).");
            Require(seqOrdDeltas.Entries.Length == frmOrdDeltas.Entries.Length, "DeltaFeed count mismatch between seq and ApplyHostFrame.");
            for (int i = 0; i < seqOrdDeltas.Entries.Length; i++)
                Require(seqOrdDeltas.Entries[i] == frmOrdDeltas.Entries[i], $"DeltaFeed entry[{i}] mismatch.");
        }
    }

    private static void CheckApplyHostFrameAtomicityAndForks(string root)
    {
        var cfg = new HostManifest(1, "hf-atom",
            ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "behavior"])
        { Judgment = "exact",
            CheckpointEncoding = "br2",
            Compaction = new() { RetainNeedDeltas = 2 }
        };
        using (var s = EngineSession.Connect(cfg, Path.Combine(root, "hf-atom.sim")))
        {
            s.BindActor(new("hk-w1", "w1", "worker", Capabilities: ["witness"]));
            s.BindActor(new("hk-gone", "gone", "worker", Capabilities: ["witness"]));
            s.DefineNeed(new("focus", 100, 0, Weight: 2));
            s.DefineResource(new("tool", 50));
            s.SupplyTarget(new("t1", "tool", 20, 1));
            s.SetupAutonomy(new([new("hub", [], ["t1"])], Execution: "host"));
            s.AddNeed(new("w1", "focus", 80));
            s.EnrollActor(new("w1", "hub"));
            s.BeginDeltaFeed(new(IncludePrivate: true));

            // Bounds checks
            Reject<ArgumentException>(() => s.ApplyHostFrame(new(-1)), "range");
            Reject<ArgumentException>(() => s.ApplyHostFrame(new(1_000_000_000_001)), "range");
            var tooMany = Enumerable.Range(0, 4097)
                .Select(i => new Observation($"ob-m-{i}", 0, "ok", ["w1"]))
                .ToArray();
            Reject<ArgumentException>(() => s.ApplyHostFrame(new(0, Observations: tooMany)), "4096");
            Reject<ArgumentException>(() => s.ApplyHostFrame(new(0,
                NeedDeltas: [new NeedDelta("hf-atom", "nd-bad-t", "w1", "focus", -1, 1, "host", "bad")])), "host frame tick");

            // Intra-frame witness revocation MUST cause observation validation failure AND zero mutations across earlier sections
            Reject<InvalidOperationException>(() => s.ApplyHostFrame(new(
                0,
                BindActors: [new ActorBinding("hk-w1", "w1", "worker", Capabilities: [], ExpectedRevision: 1)],
                ReconcileTargets: [new TargetReconciliation("hf-atom", "t1", 15, 1, 0, "host", "rev1")],
                ReconcileNeeds: [new NeedReconciliation("hf-atom", "w1", "focus", 55, 1, 0, "host", "rev1")],
                NeedDeltas: [new NeedDelta("hf-atom", "nd-fail", "w1", "focus", -5, 0, "host", "hit")],
                Observations: [new Observation("ob-revoked", 0, "Should fail.", ["w1"])]
            )), "witness");

            // Verify zero mutations occurred
            Require(s.ResolveActor(new(ActorId: "w1"))!.Capabilities.SequenceEqual(["witness"]), "w1 capability mutated on failed frame.");
            Require(s.TryGetTargetStock("t1", out int tUnits, out _, out _, out long? tRecRev) && tUnits == 20 && tRecRev == null,
                "Target mutated on failed frame.");
            Require(s.TryGetNeedLevel("w1", "focus", out int wLv, out long? nRecRev) && wLv == 80 && nRecRev == null,
                "Need mutated on failed frame.");
            Require(s.PollDeltas(new(SinceCursor: 0)).Entries.Length == 0, "Delta emitted on failed frame.");

            // Sequential intra-frame BindActors + sequential TargetReconciliation + sequential NeedReconciliation + intra-frame witness grant
            var okRes = s.ApplyHostFrame(new(
                0,
                BindActors:
                [
                    new ActorBinding("hk-new", "newW", "worker", Capabilities: []),
                    new ActorBinding("hk-new", "newW", "worker", Capabilities: ["witness"], ExpectedRevision: 1)
                ],
                ReconcileTargets:
                [
                    new TargetReconciliation("hf-atom", "t1", 15, 1, 0, "host", "r1"),
                    new TargetReconciliation("hf-atom", "t1", 12, 2, 0, "host", "r2")
                ],
                ReconcileNeeds:
                [
                    new NeedReconciliation("hf-atom", "w1", "focus", 60, 1, 0, "host", "r1"),
                    new NeedReconciliation("hf-atom", "w1", "focus", 50, 2, 0, "host", "r2")
                ],
                NeedDeltas:
                [
                    new NeedDelta("hf-atom", "nd-1", "w1", "focus", -5, 0, "host", "d1"),
                    new NeedDelta("hf-atom", "nd-2", "w1", "focus", -5, 0, "host", "d2")
                ],
                Observations:
                [
                    new Observation("ob-new", 0, "Newly witnessed.", ["newW"], Site: "hub", Kind: "note"),
                    new Observation("ob-new", 0, "Newly witnessed.", ["newW"], Site: "hub", Kind: "note") // idempotent duplicate in same frame
                ]));
            Require(okRes.ActorsBound == 2 && okRes.TargetsReconciled == 2 && okRes.NeedsReconciled == 2 &&
                okRes.NeedDeltasApplied == 2 && okRes.ObservationsRecorded == 1 && okRes.TotalApplied == 9,
                $"Unexpected multi-item result: {okRes}");
            Require(s.TryGetTargetStock("t1", out int tu2, out _, out _, out long? tr2) && tu2 == 12 && tr2 == 2, "Target post-frame mismatch.");
            Require(s.TryGetNeedLevel("w1", "focus", out int wl2, out long? nr2) && wl2 == 40 && nr2 == 2, "Need post-frame mismatch.");
            Require(s.Recall("newW", 4).Length == 1, "Intra-frame observation not stored for newly bound witness.");

            // Conflicting duplicate id in NeedDeltas must roll back atomically
            Reject<InvalidOperationException>(() => s.ApplyHostFrame(new(
                0,
                ReconcileTargets: [new TargetReconciliation("hf-atom", "t1", 10, 3, 0, "host", "r3")],
                NeedDeltas: [new NeedDelta("hf-atom", "nd-2", "w1", "focus", -9, 0, "host", "conflict")]
            )), "Conflicting need delta");
            Require(s.TryGetTargetStock("t1", out int tu3, out _, out _, out long? tr3) && tu3 == 12 && tr3 == 2,
                "ReconcileTarget committed despite NeedDelta conflict.");

            // Fork tests: ReadOnly fork rejects, Writable fork charges 1 op if applied and 0 ops on replay
            using (var roFork = s.Fork(new(ReadOnly: true)))
            {
                Reject<InvalidOperationException>(() => roFork.ApplyHostFrame(new(0, NeedDeltas: [new("hf-atom", "nd-f0", "w1", "focus", -1, 0, "host", "ro")])),
                    "read-only");
            }

            // RuntimeRetainNeedDeltas=2 triggers folding at trigger = max(4, 258) = 258; verify batch crossing 258 folds without error
            var foldBatch = Enumerable.Range(0, 265)
                .Select(i => new NeedDelta("hf-atom", $"nd-fold-{i}", "w1", "focus", 1, 0, "host", "fold"))
                .ToArray();
            var foldRes = s.ApplyHostFrame(new(0, NeedDeltas: foldBatch));
            Require(foldRes.NeedDeltasApplied == 265, $"Expected 265 folded deltas applied, saw {foldRes.NeedDeltasApplied}.");
            // Replaying first folded id must idempotently skip, and conflicting must throw!
            var replayFoldRes = s.ApplyHostFrame(new(0, NeedDeltas: [foldBatch[0]]));
            Require(replayFoldRes.TotalApplied == 0, "Replay of runtime-folded delta should apply 0.");
            Reject<InvalidOperationException>(() => s.ApplyHostFrame(new(0, NeedDeltas: [foldBatch[0] with { Delta = 2 }])), "Conflicting");

            // Check writable fork budget on forked session
            using (var wrFork = s.Fork(new(ReadOnly: false, MaxOperations: 1)))
            {
                // Idempotent frame (TotalApplied == 0) must NOT spend the single fork op
                var noopRes = wrFork.ApplyHostFrame(new(0, Observations: [new("ob-new", 0, "Newly witnessed.", ["newW"], Site: "hub", Kind: "note")]));
                Require(noopRes.TotalApplied == 0, "Expected idempotent fork frame to apply 0.");

                var fApply = wrFork.ApplyHostFrame(new(0,
                    NeedDeltas: [new("hf-atom", "nd-fk-1", "w1", "focus", -1, 0, "host", "fk")],
                    Observations: [new("ob-fk-1", 0, "Fork note.", ["newW"])]));
                Require(fApply.TotalApplied == 2, "Expected 2 items applied inside fork.");
                Reject<InvalidOperationException>(() => wrFork.ApplyHostFrame(new(0, NeedDeltas: [new("hf-atom", "nd-fk-2", "w1", "focus", -1, 0, "host", "fk2")])),
                    "budget exceeded");
            }
        }

        // Disabled-module checks (minimal identity + behavior without memory)
        var minCfg = new HostManifest(1, "hf-min", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(minCfg, Path.Combine(root, "hf-min.sim")))
        {
            Reject<InvalidOperationException>(() => s.ApplyHostFrame(new(0, Observations: [new("ob-x", 0, "x", ["a"])])), "memory");
            Require(s.ApplyHostFrame(new(0)).TotalApplied == 0, "Empty ApplyHostFrame should apply 0.");
        }
        var memOnlyCfg = new HostManifest(1, "hf-mem", ["actorIds", "witnesses"], ["identity", "memory"]);
        using (var s = EngineSession.Connect(memOnlyCfg, Path.Combine(root, "hf-mem.sim")))
        {
            Reject<InvalidOperationException>(() => s.ApplyHostFrame(new(0, ReconcileTargets: [new("hf-mem", "t", 1, 1, 0, "host", "r")])), "behavior");
        }
    }

    private static void CheckZeroAllocScalarLookups(string root)
    {
        var cfg = new HostManifest(1, "zero-alloc", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
        using var s = EngineSession.Connect(cfg, Path.Combine(root, "zero-alloc.sim"));
        s.BindActor(new("hk-z1", "z1", "worker"));
        s.DefineNeed(new("focus", 100, 2, Weight: 2));
        s.DefineNeed(new("energy", 100, 1, Weight: 1));
        s.DefineResource(new("tool", 50));
        s.SupplyTarget(new("tz-1", "tool", 15, 1));
        s.SetupAutonomy(new([new("hub", [], ["tz-1"])], Execution: "host"));
        s.AddNeed(new("z1", "focus", 80));
        s.AddNeed(new("z1", "energy", 60));
        s.EnrollActor(new("z1", "hub"));
        long batch = 0;
        AdvanceToTick(s, 3, ref batch);
        s.ReconcileNeedLevel(new("zero-alloc", "z1", "energy", 55, 1, 3, "host", "sync"));
        s.ReconcileTarget(new("zero-alloc", "tz-1", 18, 1, 3, "host", "sync"));

        // Correctness checks before alloc check
        Require(s.TryGetNeedLevel("z1", "focus", out int fLv, out long? fRev) && fLv == 74 && fRev == null,
            $"Expected decayed focus=74, saw {fLv}.");
        Require(s.TryGetNeedLevel("z1", "energy", out int eLv, out long? eRev) && eLv == 55 && eRev == 1,
            $"Expected reconciled energy=55 rev=1, saw {eLv} rev={eRev}.");
        Require(!s.TryGetNeedLevel("z1", "unknownNeed", out _, out _), "Unknown need should return false.");
        Require(!s.TryGetNeedLevel("nobody", "focus", out _, out _), "Unknown actor should return false.");
        Require(s.TryGetTargetStock("tz-1", out int tU, out int tR, out long sRev, out long? recRev) &&
            tU == 18 && tR == 0 && sRev == 1 && recRev == 1, "Target lookup mismatch.");
        Require(!s.TryGetTargetStock("no-tgt", out _, out _, out _, out _), "Unknown target should return false.");
        Require(s.TryGetActorPlace("z1", out string? pl) && pl == "hub", "Place lookup mismatch.");
        Require(!s.TryGetActorPlace("nobody", out string? pl2) && pl2 == null, "Unknown place should return false.");
        Reject<ArgumentException>(() => s.TryGetNeedLevel("", "focus", out _), "nonblank ID");
        Reject<ArgumentException>(() => s.TryGetTargetStock(" ", out _, out _), "nonblank ID");
        Reject<ArgumentException>(() => s.TryGetActorPlace("", out _), "nonblank ID");

        // Warm up JIT cleanly
        for (int i = 0; i < 10; i++)
        {
            s.TryGetNeedLevel("z1", "energy", out _, out _);
            s.TryGetNeedLevel("nobody", "focus", out _);
            s.TryGetTargetStock("tz-1", out _, out _, out _, out _);
            s.TryGetTargetStock("no-tgt", out _, out _);
            s.TryGetActorPlace("z1", out _);
            s.TryGetActorPlace("nobody", out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        int sum = 0;
        for (int i = 0; i < 1000; i++)
        {
            if (s.TryGetNeedLevel("z1", "energy", out int v, out _)) sum += v;
            if (s.TryGetNeedLevel("z1", "missing", out _, out _)) sum++;
            if (s.TryGetTargetStock("tz-1", out int u, out _, out _, out _)) sum += u;
            if (s.TryGetTargetStock("missing", out _, out _)) sum++;
            if (s.TryGetActorPlace("z1", out string? place) && place != null) sum += place.Length;
            if (s.TryGetActorPlace("missing", out _)) sum++;
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        Require(sum > 0 && after == before, $"Expected 0 allocated bytes on scalar lookup fast path, saw {after - before} bytes.");
    }

    private static void CheckClampAndSafeResponses(string root)
    {
        // 1. Standalone Choice/ResolveAction underflow clamp in "sim" + wrongExecutionMode checks
        var simManualCfg = new HostManifest(1, "clamp-man", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(simManualCfg, Path.Combine(root, "clamp-man.sim")))
        {
            s.BindActor(new("hk-m1", "m1", "worker"));
            s.DefineNeed(new("focus", 100, 0, Weight: 3));
            s.DefineNeed(new("energy", 100, 0, Weight: 1));
            s.DefineResource(new("tool", 10));
            s.DefineAction(new("heavy", 1, "tool", 1, 2, [new("focus", 40), new("energy", -20)]));
            s.SupplyTarget(new("tm-1", "tool", 10, 1));
            s.AddNeed(new("m1", "focus", 50));
            s.AddNeed(new("m1", "energy", 25));

            var dec = s.ChooseAction(new("m1", 1, 0, [new("tm-1")]));
            string intentId = dec.Intent!.IntentId;
            // Reduce energy below cost (-20) while action is in progress (25 - 20 = 5 < 20)
            s.ReconcileNeedLevel(new("clamp-man", "m1", "energy", 5, 1, 0, "host", "damage"));

            Reject<ArgumentException>(() => s.ResolveAction(new("m1", intentId, 2, true)), "Insufficient level");
            Reject<ArgumentException>(() => s.ResolveAction(new("m1", intentId, 2, true) { ClampNeedUnderflow = false }), "clampNeedUnderflow");
            Reject<ArgumentException>(() => s.ResolveAction(new("m1", intentId, 2, false) { ClampNeedUnderflow = true }), "only to successful");

            var clamped = s.ResolveAction(new("m1", intentId, 2, true) { ClampNeedUnderflow = true });
            Require(clamped.State == "completed" && clamped.Outcome?.ClampNeedUnderflow == true, "Expected completed outcome with clamp.");
            Require(s.TryGetNeedLevel("m1", "energy", out int eAfter) && eAfter == 0, $"Expected clamped energy=0, saw {eAfter}.");
            Require(s.TryGetNeedLevel("m1", "focus", out int fAfter) && fAfter == 90, $"Expected focus=90, saw {fAfter}.");
        }

        // 2. Host-mode TryRespondAutonomy: every ErrorCode, atomicity, replay idempotency, Work ClampNeedUnderflow, and tamper guards
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string hSlot = Path.Combine(root, $"clamp-host-{tag}.sim");
            var hCfg = new HostManifest(1, "clamp-host",
                ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
            { Judgment = "exact",
                CheckpointEncoding = enc,
                RequiresCapabilities = new Dictionary<string, int> { ["safeResponse"] = 1 }
            };
            using (var s = EngineSession.Connect(hCfg, hSlot))
            {
                s.BindActor(new("hk-h1", "h1", "worker", Tags: ["ops"]));
                s.BindActor(new("hk-h2", "h2", "worker", Tags: ["ops"]));
                s.BindActor(new("hk-w", "hw", "worker", Tags: ["ops"]));
                s.BindActor(new("hk-a", "ha", "worker", Tags: ["ops"]));
                s.BindActor(new("hk-own", "owner", "worker"));
                s.DefineNeed(new("focus", 100, 0, Weight: 3));
                s.DefineNeed(new("energy", 100, 0, Weight: 1));
                s.DefineResource(new("tool", 20));
                s.DefineAction(new("heavy", 1, "tool", 1, 2, [new("focus", 40), new("energy", -20)], RequiredTag: "ops"));
                s.SupplyTarget(new("th-1", "tool", 10, 1));
                s.SupplyTarget(new("th-2", "tool", 10, 1));
                s.SetupAutonomy(new([
                    new("hub", ["outpost"], ["th-1"]),
                    new("outpost", ["hub"], ["th-2"])
                ], Execution: "host"));
                s.DefineProcedure(new("p-clamp", 1, [new("op1", "raw", "done", 2, Effects: [new("energy", -15)])]));

                s.AddNeed(new("h1", "focus", 40));
                s.AddNeed(new("h1", "energy", 30));
                s.AddNeed(new("h2", "focus", 95));
                s.AddNeed(new("h2", "energy", 50));
                s.AddNeed(new("hw", "focus", 90));
                s.AddNeed(new("hw", "energy", 25)); // >= 15 to start op1, then drained below 15 before settlement
                s.AddNeed(new("ha", "focus", 90));
                s.AddNeed(new("ha", "energy", 50));
                s.AddNeed(new("owner", "focus", 90));

                s.EnrollActor(new("h1", "hub", Threshold: 80));
                s.EnrollActor(new("h2", "outpost", Threshold: 80));
                s.EnrollActor(new("hw", "hub", Threshold: 80));
                s.EnrollActor(new("ha", "hub", Threshold: 80));
                s.EnrollActor(new("owner", "hub", Threshold: 80));

                // Prepare work & asset actors
                s.OpenOrder(new("ord-c", "hw", "crate", 1, "raw", "p-clamp", 1, "done", "hub", "ops", 20));
                s.ReportFacility(new("hw", "hub", "ops", 1, 0, true, true, []));
                s.BorrowAsset(new("ast-c", "kit", "owner", "owner", "ha", "ops", "ba-1", 0, "hub", "good", 0,
                    [new AssetReturnSite("hub")], ["owner"], Importance: 95));
                s.ReportFacility(new("ha", "hub", "ops", 1, 0, true, true, []));

                s.BeginDeltaFeed();
                var thinkEvs = s.AdvanceAutonomy(new(0, 16, 1)).Events.Where(e => e.Step != null).ToDictionary(e => e.ActorId, e => e.Step!);
                Require(thinkEvs["h1"].ActionId == "heavy" && thinkEvs["hw"].Work != null && thinkEvs["ha"].Asset != null,
                    "Expected h1 action, hw work, ha asset.");

                // Drain deltas from advance
                long cur = s.PollDeltas(new(SinceCursor: 0)).NextCursor;

                // Error classification checks on TryRespondAutonomy & TryRespondExecution
                var rUnknown = s.TryRespondAutonomy(new("nobody", thinkEvs["h1"].Token, true));
                Require(!rUnknown.Accepted && rUnknown.ErrorCode == "unknownActor", $"Expected unknownActor, got {rUnknown}");

                var rMixedErr = s.TryRespondExecution(new("bad-sid", "h1", 0, thinkEvs["h1"].Token, true));
                Require(!rMixedErr.Accepted && rMixedErr.ErrorCode == "wrongExecutionMode", $"Expected wrongExecutionMode, got {rMixedErr}");

                var rNotDue = s.TryRespondAutonomy(new("h1", thinkEvs["h1"].Token, true));
                Require(!rNotDue.Accepted && rNotDue.ErrorCode == "staleReceipt", $"Expected staleReceipt before awaiting, got {rNotDue}");

                long batch = 1;
                AdvanceToTick(s, 1, ref batch);
                cur = s.PollDeltas(new(SinceCursor: cur)).NextCursor;

                // Settle due-1 asset return step for ha at tick 1 before advancing to tick 2
                var haDue1 = s.ReadAutonomy(new("ha")).Actor!;
                Require(haDue1.Waiting && haDue1.Step?.Asset != null, "Expected ha asset step waiting at tick 1.");
                var rAssetMiss = s.TryRespondAutonomy(new("ha", haDue1.Step!.Token, true));
                Require(!rAssetMiss.Accepted && rAssetMiss.ErrorCode == "assetRejection", $"Expected assetRejection, got {rAssetMiss}");
                var okHa = s.TryRespondAutonomy(new("ha", haDue1.Step!.Token, true)
                {
                    Asset = new AssetProof("ast-c", "ha", "owner", "hub", "good", "ops", 1, true)
                });
                Require(okHa.Accepted && okHa.Event?.Kind == "assetReturned", "Asset return should accept.");
                cur = s.PollDeltas(new(SinceCursor: cur)).NextCursor;

                var rBadWorkEarly = s.TryRespondAutonomy(new("h1", "bad-tok", true));
                Require(!rBadWorkEarly.Accepted && rBadWorkEarly.ErrorCode == "staleReceipt", "Bad token should be staleReceipt.");

                AdvanceToTick(s, 2, ref batch);
                cur = s.PollDeltas(new(SinceCursor: cur)).NextCursor;

                var h1Due = s.ReadAutonomy(new("h1")).Actor!;
                Require(h1Due.Waiting, "h1 should be waiting at t=2.");
                // Drop energy via delta before completion -> would throw insufficient level without ClampNeedUnderflow
                s.ReportNeedDelta(new("clamp-host", "nd-drop", "h1", "energy", -25, 2, "host", "drain"));
                s.ReportNeedDelta(new("clamp-host", "nd-drop-hw", "hw", "energy", -20, 2, "host", "drain"));
                cur = s.PollDeltas(new(SinceCursor: cur)).NextCursor;

                var rBadClampFalse = s.TryRespondAutonomy(new("h1", h1Due.Step!.Token, true) { ClampNeedUnderflow = false });
                Require(!rBadClampFalse.Accepted && rBadClampFalse.ErrorCode == "invalidReceipt", $"Expected invalidReceipt, got {rBadClampFalse}");
                var rBadClampFail = s.TryRespondAutonomy(new("h1", h1Due.Step!.Token, false) { ClampNeedUnderflow = true });
                Require(!rBadClampFail.Accepted && rBadClampFail.ErrorCode == "invalidReceipt", $"Expected invalidReceipt, got {rBadClampFail}");
                var rBadTag = s.TryRespondAutonomy(new("h1", h1Due.Step!.Token, false) { ReasonCode = " " });
                Require(!rBadTag.Accepted && rBadTag.ErrorCode == "invalidReceipt", $"Expected invalidReceipt on blank reasonCode, got {rBadTag}");
                var rInsuff = s.TryRespondAutonomy(new("h1", h1Due.Step!.Token, true));
                Require(!rInsuff.Accepted && rInsuff.ErrorCode == "insufficientNeedLevel", $"Expected insufficientNeedLevel, got {rInsuff}");

                // Missing required tag error
                s.BindActor(new("hk-h1", "h1", "worker", Tags: [], ExpectedRevision: 1));
                cur = s.PollDeltas(new(SinceCursor: cur)).NextCursor;
                var rMissTag = s.TryRespondAutonomy(new("h1", h1Due.Step!.Token, true) { ClampNeedUnderflow = true });
                Require(!rMissTag.Accepted && rMissTag.ErrorCode == "missingRequiredTag", $"Expected missingRequiredTag, got {rMissTag}");
                // Restore tag!
                s.BindActor(new("hk-h1", "h1", "worker", Tags: ["ops"], ExpectedRevision: 2));
                cur = s.PollDeltas(new(SinceCursor: cur)).NextCursor;

                // Assert zero delta emission during all rejected TryRespondAutonomy calls above!
                Require(s.PollDeltas(new(SinceCursor: cur)).Entries.Length == 0, "Rejected TryRespondAutonomy emitted deltas.");

                // Infrastructure-guard checks on TryRespondAutonomy: fork ReadOnly and MaxOperations budget propagation
                using (var roFork = s.Fork(new ForkOptions(ReadOnly: true)))
                    Reject<InvalidOperationException>(() => roFork.TryRespondAutonomy(new("h1", h1Due.Step!.Token, true)), "read-only");
                using (var budFork = s.Fork(new ForkOptions(MaxOperations: 1)))
                {
                    var rejected = budFork.TryRespondAutonomy(new("h1", "bad-tok", true));
                    Require(!rejected.Accepted && rejected.ErrorCode == "staleReceipt", "Rejected call on budget fork should classify cleanly.");
                    var spent = budFork.TryRespondAutonomy(new("h1", h1Due.Step!.Token, true) { ClampNeedUnderflow = true });
                    Require(spent.Accepted && !spent.Replayed, "First valid TryRespondAutonomy should spend the 1 allowed fork op.");
                    Reject<InvalidOperationException>(() => budFork.TryRespondAutonomy(new("h1", h1Due.Step!.Token, true)), "budget");
                }

                // Now succeed with ClampNeedUnderflow = true!
                var okH1 = s.TryRespondAutonomy(new("h1", h1Due.Step!.Token, true) { ClampNeedUnderflow = true });
                Require(okH1.Accepted && !okH1.Replayed && okH1.Event?.Kind == "completed", $"Expected accepted h1 completion, got {okH1}");
                Require(s.TryGetNeedLevel("h1", "energy", out int h1E) && h1E == 0, $"Expected clamped h1 energy=0, saw {h1E}.");
                Require(s.PollDeltas(new(SinceCursor: cur)).Entries.Length == 1, "Accepted TryRespondAutonomy should emit 1 delta.");
                cur = s.PollDeltas(new(SinceCursor: cur)).NextCursor;

                // Replay idempotency: Replayed == true, zero extra deltas
                var repH1 = s.TryRespondAutonomy(new("h1", h1Due.Step!.Token, true) { ClampNeedUnderflow = true });
                Require(repH1.Accepted && repH1.Replayed && repH1.Event == okH1.Event, "Expected replayed TryRespondAutonomy.");
                Require(s.PollDeltas(new(SinceCursor: cur)).Entries.Length == 0, "Replayed TryRespondAutonomy must emit 0 deltas.");

                // Check work rejection & work ClampNeedUnderflow = true
                var hwDue = s.ReadAutonomy(new("hw")).Actor!;
                var rWorkMiss = s.TryRespondAutonomy(new("hw", hwDue.Step!.Token, true));
                Require(!rWorkMiss.Accepted && rWorkMiss.ErrorCode == "workRejection", $"Expected workRejection, got {rWorkMiss}");
                var rWorkInsuff = s.TryRespondAutonomy(new("hw", hwDue.Step!.Token, true)
                {
                    Work = new WorkProof("ord-c", "crate", 1, "done", "hub", "ops")
                });
                Require(!rWorkInsuff.Accepted && rWorkInsuff.ErrorCode == "insufficientNeedLevel", $"Expected work insufficientNeedLevel, got {rWorkInsuff}");
                var okHw = s.TryRespondAutonomy(new("hw", hwDue.Step!.Token, true)
                {
                    Work = new WorkProof("ord-c", "crate", 1, "done", "hub", "ops"),
                    ClampNeedUnderflow = true
                });
                Require(okHw.Accepted && s.TryGetNeedLevel("hw", "energy", out int hwE) && hwE == 0, "Work clamp failed.");

                s.Save();
            }

            // Reopen checkpoint and test tamper rejections on ClampNeedUnderflow
            using (var s = EngineSession.Connect(hCfg, hSlot))
            {
                var h1 = s.ReadAutonomy(new("h1")).Actor!;
                Require(h1.LastReceipt?.ClampNeedUnderflow == true, "ClampNeedUnderflow lost after reload.");
            }

            string tFalse = Path.Combine(root, $"clamp-bad-false-{tag}.sim");
            WriteTamperedCheckpoint(tFalse, enc, hSlot, r =>
            {
                foreach (var a in r["behavior"]!["actors"]!.AsArray())
                {
                    if (a?["actorId"]?.GetValue<string>() == "h1")
                        a["last"]!["outcome"]!["clampNeedUnderflow"] = false;
                }
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(hCfg, tFalse); });

            string tFailClamp = Path.Combine(root, $"clamp-bad-fail-{tag}.sim");
            WriteTamperedCheckpoint(tFailClamp, enc, hSlot, r =>
            {
                foreach (var m in r["behavior"]!["autonomy"]!["minds"]!.AsArray())
                {
                    if (m?["profile"]?["actorId"]?.GetValue<string>() == "hw")
                    {
                        m["lastReceipt"]!["success"] = false;
                        m["lastReceipt"]!["clampNeedUnderflow"] = true;
                    }
                }
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(hCfg, tFailClamp); });

            string tMismatch = Path.Combine(root, $"clamp-bad-mismatch-{tag}.sim");
            WriteTamperedCheckpoint(tMismatch, enc, hSlot, r =>
            {
                foreach (var m in r["behavior"]!["autonomy"]!["minds"]!.AsArray())
                {
                    if (m?["profile"]?["actorId"]?.GetValue<string>() == "h1")
                        m["lastReceipt"]!.AsObject().Remove("clampNeedUnderflow");
                }
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(hCfg, tMismatch); });
        }

        // 3. Mixed execution: TryRespondExecution staleOwnership + passageClosed + targetDetached + ClampNeedUnderflow roundtrip
        string mSlot = Path.Combine(root, "clamp-mixed.sim");
        var mCfg = new HostManifest(1, "clamp-mixed", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        { Judgment = "exact",
            CheckpointEncoding = "br2"
        };
        using (var s = EngineSession.Connect(mCfg, mSlot))
        {
            s.BindActor(new("hk-m1", "m1", "worker"));
            s.BindActor(new("hk-m2", "m2", "worker"));
            s.DefineNeed(new("focus", 100, 0, Weight: 3));
            s.DefineNeed(new("energy", 100, 0, Weight: 1));
            s.DefineResource(new("tool", 10));
            s.DefineAction(new("heavy", 1, "tool", 1, 2, [new("focus", 40), new("energy", -20)]));
            s.SupplyTarget(new("tm-1", "tool", 10, 1));
            s.SetupAutonomy(new([new("hub", ["outpost"], ["tm-1"]), new("outpost", ["hub"], [])], Execution: "mixed"));
            s.AddNeed(new("m1", "focus", 40));
            s.AddNeed(new("m1", "energy", 30));
            s.AddNeed(new("m2", "focus", 40));
            s.AddNeed(new("m2", "energy", 30));
            s.EnrollActor(new("m1", "hub", Threshold: 80));
            s.EnrollActor(new("m2", "outpost", Threshold: 80));

            string sid = s.ReadExecution(new()).SessionId;
            s.SetExecutor(new(sid, "m1", "host", 1, 0, 0));
            s.SetExecutor(new(sid, "m2", "host", 1, 0, 0));
            long batch = 0;
            AdvanceToTick(s, 0, ref batch, sid);

            var m1Step = s.ReadExecution(new("m1")).Step!;
            var m2Step = s.ReadExecution(new("m2")).Step!;
            Require(m1Step.ActionId == "heavy" && m2Step.ActionId == null && m2Step.Destination == "hub",
                "Expected m1 act and m2 walk.");

            // Check TryRespondExecution mode, ownership, passageClosed, and targetDetached classification
            var rWrongSess = s.TryRespondExecution(new("wrong", "m1", 1, m1Step.Token, true));
            Require(!rWrongSess.Accepted && rWrongSess.ErrorCode == "wrongExecutionMode", "Bad sessionId should be wrongExecutionMode.");
            var rStaleRev = s.TryRespondExecution(new(sid, "m1", 99, m1Step.Token, true));
            Require(!rStaleRev.Accepted && rStaleRev.ErrorCode == "staleOwnership", $"Expected staleOwnership, got {rStaleRev}");

            AdvanceToTick(s, 2, ref batch, sid);
            // Passage closed & target detached!
            s.SetPassage(new("outpost", "hub", false, 1));
            var rPass = s.TryRespondExecution(new(sid, "m2", 1, m2Step.Token, true));
            Require(!rPass.Accepted && rPass.ErrorCode == "passageClosed", $"Expected passageClosed, got {rPass}");

            s.ReviseHabitat(new(1, "detach", "hub", Other: "tm-1"));
            var rDet = s.TryRespondExecution(new(sid, "m1", 1, m1Step.Token, true));
            Require(!rDet.Accepted && rDet.ErrorCode == "targetDetached", $"Expected targetDetached, got {rDet}");

            // Complete m1 cleanly with ClampNeedUnderflow = true AFTER failing & adjusting need
            // Reopen a fresh mixed session for clean action + ClampNeedUnderflow save/reload proof
        }
        string mCleanSlot = Path.Combine(root, "clamp-mixed-clean.sim");
        using (var s = EngineSession.Connect(mCfg, mCleanSlot))
        {
            s.BindActor(new("hk-mc", "mc", "worker"));
            s.DefineNeed(new("focus", 100, 0, Weight: 3));
            s.DefineNeed(new("energy", 100, 0, Weight: 1));
            s.DefineResource(new("tool", 10));
            s.DefineAction(new("heavy", 1, "tool", 1, 2, [new("focus", 40), new("energy", -20)]));
            s.SupplyTarget(new("tmc-1", "tool", 10, 1));
            s.SetupAutonomy(new([new("hub", [], ["tmc-1"])], Execution: "mixed"));
            s.AddNeed(new("mc", "focus", 40));
            s.AddNeed(new("mc", "energy", 30));
            s.EnrollActor(new("mc", "hub", Threshold: 80));
            string sid = s.ReadExecution(new()).SessionId;
            s.SetExecutor(new(sid, "mc", "host", 1, 0, 0));
            long batch = 0;
            AdvanceToTick(s, 0, ref batch, sid);
            AdvanceToTick(s, 2, ref batch, sid);
            s.ReportNeedDelta(new("clamp-mixed", "nd-mc", "mc", "energy", -25, 2, "host", "drain"));
            string tok = s.ReadExecution(new("mc")).Step!.Token;

            // Infrastructure-guard checks on TryRespondExecution: fork ReadOnly and MaxOperations budget propagation
            using (var roFork = s.Fork(new ForkOptions(ReadOnly: true)))
            {
                string roSid = roFork.ReadExecution(new()).SessionId;
                Reject<InvalidOperationException>(() => roFork.TryRespondExecution(new(roSid, "mc", 1, tok, true)), "read-only");
            }
            using (var budFork = s.Fork(new ForkOptions(MaxOperations: 1)))
            {
                string budSid = budFork.ReadExecution(new()).SessionId;
                var rejected = budFork.TryRespondExecution(new(budSid, "mc", 99, tok, true));
                Require(!rejected.Accepted && rejected.ErrorCode == "staleOwnership", "Rejected execution call should not spend fork budget.");
                var spent = budFork.TryRespondExecution(new(budSid, "mc", 1, tok, true) { ClampNeedUnderflow = true });
                Require(spent.Accepted && !spent.Replayed, "Valid TryRespondExecution should spend the 1 allowed fork op.");
                Reject<InvalidOperationException>(() => budFork.TryRespondExecution(new(budSid, "mc", 1, tok, true)), "budget");
            }

            var res = s.TryRespondExecution(new(sid, "mc", 1, tok, true) { ClampNeedUnderflow = true });
            Require(res.Accepted && !res.Replayed && res.Event?.Kind == "completed", "Mixed TryRespondExecution clamp failed.");
            Require(s.TryGetNeedLevel("mc", "energy", out int eMc) && eMc == 0, "Mixed clamp energy != 0.");
            s.Save();
        }
        using (var s = EngineSession.Connect(mCfg, mCleanSlot))
        {
            Require(s.ReadAutonomy(new("mc")).Actor!.LastReceipt?.ClampNeedUnderflow == true, "Mixed reload lost ClampNeedUnderflow.");
        }

        // 4. Null-argument, disabled-behavior-module, and disposed-session exception propagation
        var idOnlyCfg = new HostManifest(1, "id-only", ["actorIds"], ["identity"]);
        EngineSession? disposedCheck = null;
        using (var s = EngineSession.Connect(idOnlyCfg, Path.Combine(root, "clamp-id-only.sim")))
        {
            disposedCheck = s;
            Reject<ArgumentNullException>(() => s.TryRespondAutonomy(null!));
            Reject<ArgumentNullException>(() => s.TryRespondExecution(null!));
            Reject<InvalidOperationException>(() => s.TryRespondAutonomy(new("a", "tok", true)), "is disabled");
            Reject<InvalidOperationException>(() => s.TryRespondExecution(new("sid", "a", 1, "tok", true)), "is disabled");
        }
        Reject<ObjectDisposedException>(() => disposedCheck.TryRespondAutonomy(new("a", "tok", true)));
        Reject<ObjectDisposedException>(() => disposedCheck.TryRespondExecution(new("sid", "a", 1, "tok", true)));
    }

    private static void CheckBatchStatusesAndPlacementDeltas(string root)
    {
        var cfg = new HostManifest(1, "batch-place", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int>
            {
                ["batchStatus"] = 1,
                ["stepAttribution"] = 1
            }
        };

        // 1. "mixed" execution + sim walk + host walk + retired actor + defensive copy immutability + actorMoved deltas
        string pMixed = Path.Combine(root, "bp-mixed.sim");
        using (var s = EngineSession.Connect(cfg, pMixed))
        {
            s.BindActor(new("hk-a1", "a1", "worker"));
            s.BindActor(new("hk-a2", "a2", "worker"));
            s.BindActor(new("hk-r", "ret1", "worker"));
            s.DefineNeed(new("focus", 100, 0, Weight: 3));
            s.DefineResource(new("tool", 10));
            s.DefineAction(new("craft", 1, "tool", 1, 2, [new("focus", 30)]));
            s.SupplyTarget(new("td-1", "tool", 10, 1));
            s.SetupAutonomy(new([
                new("hub", ["outpost", "ridge"], []),
                new("outpost", ["hub", "ridge"], ["td-1"]),
                new("ridge", ["hub", "outpost"], [])
            ], Execution: "mixed") { AttributeCauses = true });
            s.AddNeed(new("a1", "focus", 40));
            s.AddNeed(new("a2", "focus", 40));
            s.AddNeed(new("ret1", "focus", 40));
            s.EnrollActor(new("a1", "hub", Threshold: 80));
            s.EnrollActor(new("a2", "hub", Threshold: 80));
            s.EnrollActor(new("ret1", "ridge", Threshold: 80));

            s.ReportHazard(new HazardReport("haz-r", "site", 5, "storm", 0, 20L, 1, "ops", SiteIds: ["ridge"]) { World = "batch-place" });
            string sid = s.ReadExecution(new()).SessionId;
            s.SetExecutor(new(sid, "ret1", "host", 1, 0, 0));
            s.RetireActor(new("batch-place", "ret-ev", "ret1", 1, 1, 0, "done", SessionId: sid));

            // Put a2 in host control at tick 0 so a2 produces a host walk step; leave a1 in sim control
            s.SetExecutor(new(sid, "a2", "host", 1, 0, 0));

            s.BeginDeltaFeed(new(Capacity: 64) { Kinds = ["actorMoved"] });
            long batch = 0;
            AdvanceToTick(s, 0, ref batch, sid);

            // While a1/a2 are walking (step in progress with AttributeCauses = true), verify ReadAutonomyStatuses & defensive copies!
            var explicitView = s.ReadAutonomyStatuses(new(ActorIds: ["a2", "a1"], IncludeSightings: true, IncludeNeedLevels: true));
            Require(explicitView.Actors.Select(a => a.ActorId).SequenceEqual(["a2", "a1"]),
                "Explicit ActorIds must preserve caller order.");
            var a2Snap = explicitView.Actors[0];
            var a1Snap = explicitView.Actors[1];
            Require(a2Snap.Executor == "host" && a1Snap.Executor == "sim" && a1Snap.Step != null && a2Snap.Step != null,
                "Snapshot executors/steps mismatch.");
            // Mutate returned arrays and verify internal engine state is untouched!
            a1Snap.NeedLevels![0] = new("tampered", 999);
            a1Snap.Sightings![0].Exits[0] = "tampered";
            a1Snap.Step!.Attribution!.Causes[0] = new("need", "tampered");
            var singleA1 = s.ReadAutonomy(new("a1")).Actor!;
            Require(singleA1.Sightings[0].Exits[0] != "tampered" && singleA1.Step!.Attribution!.Causes[0].ReferenceId != "tampered",
                "Mutating AutonomyBatchView corrupted internal state.");

            // Default (IncludeRetired = false) excludes ret1; IncludeRetired = true includes ret1; explicit ActorIds finds ret1
            var activeOnly = s.ReadAutonomyStatuses();
            Require(activeOnly.Actors.Select(a => a.ActorId).SequenceEqual(["a1", "a2"]), "Default should omit retired and sort ordinal.");
            var withRetired = s.ReadAutonomyStatuses(new(IncludeRetired: true, IncludeNeedLevels: false));
            Require(withRetired.Actors.Select(a => a.ActorId).SequenceEqual(["a1", "a2", "ret1"]) &&
                withRetired.Actors[2].RetiredAt == 0 && withRetired.Actors[0].NeedLevels == null,
                "IncludeRetired/IncludeNeedLevels mismatch.");
            var emptyExplicit = s.ReadAutonomyStatuses(new(ActorIds: []));
            Require(emptyExplicit.Actors.Length == 0, "Empty ActorIds should return empty array.");
            Reject<ArgumentException>(() => s.ReadAutonomyStatuses(new(ActorIds: ["a1", "a1"])), "Duplicate");
            Reject<ArgumentException>(() => s.ReadAutonomyStatuses(new(ActorIds: ["nobody"])), "Unknown");

            // Complete both walks: first Advance to 1 (sim a1 arrives at one neighbor, host a2 enters Waiting at t=1)
            AdvanceToTick(s, 1, ref batch, sid);
            var a2Wait = s.ReadExecution(new("a2"));
            if (a2Wait.Step != null)
            {
                var rExec = s.TryRespondExecution(new(sid, "a2", 1, a2Wait.Step.Token, true));
                Require(rExec.Accepted, "Mixed walk completion failed.");
                // Idempotent replay of Advance and TryRespondExecution MUST NOT emit duplicate actorMoved deltas
                _ = s.AdvanceAutonomy(new(1, 32, batch) { SessionId = sid });
                _ = s.TryRespondExecution(new(sid, "a2", 1, a2Wait.Step.Token, true));
            }
            // Check actorMoved deltas emitted cleanly (no duplicates!)
            var moved = s.PollDeltas(new(SinceCursor: 0));
            Require(moved.Entries.Any(e => e.Category == "behavior" && e.Kind == "actorMoved" &&
                e.ActorId == "a1" && e.SubjectId == "hub" && e.ReferenceId == "arrived"),
                "Expected sim actorMoved arrived delta for a1.");
            Require(moved.Entries.Count(e => e.ActorId == "a1" && e.Kind == "actorMoved") == 1,
                "Unexpected duplicate actorMoved for a1.");
            Require(moved.Entries.Any(e => e.Category == "behavior" && e.Kind == "actorMoved" &&
                e.ActorId == "a2" && e.SubjectId == "hub" && e.ReferenceId == "arrived"),
                "Expected host/mixed actorMoved arrived delta for a2.");
            Require(moved.Entries.Count(e => e.ActorId == "a2" && e.Kind == "actorMoved") == 1,
                "Unexpected duplicate actorMoved for a2.");

            // Check BehaviorBatchView vs ReadBehavior parity & IncludeDecisions & ordering
            var behFull = s.ReadBehaviorStatuses(new(IncludeDecisions: true));
            Require(behFull.ActorSnapshots.Select(a => a.ActorId).SequenceEqual(["a1", "a2", "ret1"]) &&
                behFull.TargetSnapshots.Select(t => t.TargetId).SequenceEqual(["td-1"]),
                "BehaviorBatchView default sorting mismatch.");
            var behRev = s.ReadBehaviorStatuses(new(ActorIds: ["ret1", "a1"], TargetIds: [], IncludeDecisions: false));
            Require(behRev.ActorSnapshots.Select(a => a.ActorId).SequenceEqual(["ret1", "a1"]) &&
                behRev.ActorSnapshots[0].LastDecision == null && behRev.TargetSnapshots.Length == 0,
                "BehaviorBatchView explicit order / empty TargetIds mismatch.");
            Reject<ArgumentException>(() => s.ReadBehaviorStatuses(new(TargetIds: ["td-1", "td-1"])), "Duplicate");
            Reject<ArgumentException>(() => s.ReadBehaviorStatuses(new(TargetIds: ["nope"])), "Unknown");

            string[] tooMany = Enumerable.Range(0, 4097).Select(i => $"id-{i}").ToArray();
            Reject<ArgumentException>(() => s.ReadAutonomyStatuses(new(ActorIds: tooMany)), "4096");
            Reject<ArgumentException>(() => s.ReadBehaviorStatuses(new(ActorIds: tooMany)), "4096");
            Reject<ArgumentException>(() => s.ReadBehaviorStatuses(new(TargetIds: tooMany)), "4096");

            s.Save();
        }

        // Reopening checkpoint must NEVER emit actorMoved
        using (var s = EngineSession.Connect(cfg, pMixed))
        {
            s.BeginDeltaFeed();
            Require(s.PollDeltas(new(SinceCursor: 0)).Entries.Length == 0, "Checkpoint restore emitted deltas.");
        }

        // 2. Host StopJourney ("journeyStopped") emits actorMoved once and never on replay
        using (var s = EngineSession.Connect(cfg, Path.Combine(root, "bp-stop.sim")))
        {
            s.BindActor(new("hk-j1", "j1", "worker"));
            s.DefineNeed(new("focus", 100, 0, Weight: 3));
            s.DefineResource(new("tool", 10));
            s.DefineAction(new("craft", 1, "tool", 1, 2, [new("focus", 30)]));
            s.SupplyTarget(new("ts-1", "tool", 10, 1));
            s.SetupAutonomy(new([
                new("hub", ["outpost", "relay"], []),
                new("relay", ["hub", "outpost"], []),
                new("outpost", ["hub", "relay"], ["ts-1"])
            ], Execution: "host"));
            s.AddNeed(new("j1", "focus", 40));
            s.EnrollActor(new("j1", "hub", Threshold: 80));

            s.BeginDeltaFeed(new() { Kinds = ["actorMoved", "stopJourney"] });
            var step = s.AdvanceAutonomy(new(0, 8, 1)).Events.Single(e => e.ActorId == "j1").Step!;
            Require(step.ActionId == null && step.Destination == "outpost", "Expected walk step to outpost.");
            Require(s.StopJourney(new("batch-place", "st-1", "j1", 0, step.Token, "hub", "outpost", "relay", 0, 0, "divert")),
                "StopJourney failed.");
            // Replay StopJourney must return false and emit 0 extra deltas
            Require(!s.StopJourney(new("batch-place", "st-1", "j1", 0, step.Token, "hub", "outpost", "relay", 0, 0, "divert")),
                "Replay StopJourney should return false.");

            var deltas = s.PollDeltas(new(SinceCursor: 0)).Entries;
            Require(deltas.Length == 2 &&
                deltas[0].Kind == "actorMoved" && deltas[0].SubjectId == "hub" && deltas[0].SiteId == "relay" &&
                deltas[0].ReferenceId == "journeyStopped" &&
                deltas[1].Kind == "stopJourney",
                $"Expected [actorMoved(journeyStopped), stopJourney], saw [{string.Join(", ", deltas.Select(d => d.Kind))}].");
        }

        // 3. Step.Work nested arrays (Tools and InputReservations) defensive-copy immutability
        using (var s = EngineSession.Connect(cfg, Path.Combine(root, "bp-work-copy.sim")))
        {
            s.BindActor(new("hk-w1", "w1", "worker", Tags: ["caster"]));
            s.DefineNeed(new("focus", 100, 0, Weight: 3));
            s.DefineResource(new("ore", 20));
            s.DefineResource(new("flux", 20));
            s.SupplyTarget(new("bin-ore", "ore", 10, 1));
            s.SupplyTarget(new("bin-flux", "flux", 10, 1));
            s.SetupAutonomy(new([new("bay", [], ["bin-ore", "bin-flux"])], Execution: "host"));
            s.AddNeed(new("w1", "focus", 100));
            s.EnrollActor(new("w1", "bay", Threshold: 80));

            var op = new Operation("cast", "raw", "done", 2, Capability: "caster")
            {
                Inputs = [new("ore", 1), new("flux", 1)],
                Tools = ["crucible", "tongs"]
            };
            s.DefineProcedure(new("proc-copy", 1, [op]));
            s.OpenOrder(new("ord-copy", "w1", "batch-1", 1, "raw", "proc-copy", 1, "done", "bay", "ops", 20));
            s.ReportFacility(new("w1", "bay", "ops", 1, 0, true, true, ["crucible", "tongs"]));

            var adv = s.AdvanceAutonomy(new(0, 8, 1));
            var workStep = adv.Events.Single(e => e.ActorId == "w1").Step!;
            Require(workStep.Work?.Tools?.Length == 2 && workStep.Work?.InputReservations?.Length == 2,
                "Expected populated Work.Tools and Work.InputReservations.");

            var snap = s.ReadAutonomyStatuses(new(ActorIds: ["w1"])).Actors[0];
            snap.Step!.Work!.Tools![0] = "tampered";
            snap.Step!.Work!.InputReservations![0] = new("tampered", "tampered", 999);

            var fresh = s.ReadAutonomy(new("w1")).Actor!.Step!.Work!;
            Require(fresh.Tools![0] == "crucible" &&
                fresh.InputReservations![0].ResourceId != "tampered" &&
                fresh.InputReservations![0].Units != 999,
                "Mutating Step.Work nested arrays from ReadAutonomyStatuses corrupted internal state.");
        }
    }
}

