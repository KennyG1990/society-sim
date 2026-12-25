#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

[RunsAlone]
internal static class SupplyLinesContract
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
                throw new Exception($"Wrong exception '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest Manifest(
        string world,
        string[]? extraModules = null,
        string[]? extraProvides = null,
        string? encoding = null,
        bool includeSupply = true)
    {
        string[] enable = includeSupply
            ? ["identity", "supply", .. (extraModules ?? [])]
            : ["identity", .. (extraModules ?? [])];
        string[] provides = ["actorIds", .. (extraProvides ?? [])];
        return new(1, world, provides, enable) { CheckpointEncoding = encoding };
    }

    private static JsonObject ReadCheckpointRoot(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        Require(nl > 0, "Invalid checkpoint header.");
        string header = Encoding.UTF8.GetString(raw, 0, nl + 1);
        byte[] body = raw[(nl + 1 + 32)..];
        string jsonText;
        if (header == "SocietySim.Host/1\n")
        {
            jsonText = Encoding.UTF8.GetString(body);
        }
        else
        {
            using var ms = new MemoryStream(body);
            using var br = new BrotliStream(ms, CompressionMode.Decompress);
            using var sr = new StreamReader(br, Encoding.UTF8);
            jsonText = sr.ReadToEnd();
        }
        return JsonNode.Parse(jsonText)!.AsObject();
    }

    private static void TamperAndExpectReject(
        HostManifest mf,
        string slot,
        Action<JsonObject> mutate,
        bool recomputeSupplyDigest = false,
        string? expectedContains = null)
    {
        string badSlot = slot + "." + Guid.NewGuid().ToString("N")[..8] + ".tamper.sim";
        var root = ReadCheckpointRoot(slot);
        mutate(root);
        if (recomputeSupplyDigest)
        {
            var img = JsonSerializer.Deserialize<SupplyImage>(root["supply"]!.ToJsonString(), EngineSession.Json)!;
            root["supply"]!["digest"] = SupplyBook.ComputeImageDigest(img);
        }
        byte[] plain = Encoding.UTF8.GetBytes(root.ToJsonString());
        byte[] payload;
        byte[] header;
        if (mf.CheckpointEncoding == "br2")
        {
            using var ms = new MemoryStream();
            using (var br = new BrotliStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                br.Write(plain, 0, plain.Length);
            payload = ms.ToArray();
            header = Encoding.UTF8.GetBytes("SocietySim.Host/E\n");
        }
        else
        {
            payload = plain;
            header = Encoding.UTF8.GetBytes("SocietySim.Host/1\n");
        }
        byte[] digest = SHA256.HashData(payload);
        using (var fs = File.Create(badSlot))
        {
            fs.Write(header, 0, header.Length);
            fs.Write(digest, 0, digest.Length);
            fs.Write(payload, 0, payload.Length);
        }
        try
        {
            Reject<InvalidDataException>(() =>
            {
                using var _ = EngineSession.Connect(mf, badSlot);
            }, expectedContains);
        }
        finally
        {
            File.Delete(badSlot);
            File.Delete(badSlot + ".lock");
        }
    }

    public static void Check(string root)
    {
        CheckCatalogAndOptOutParity(root);
        CheckMultiCommodityAffiliationPreemptionAndBottlenecks(root);
        CheckCongestionInterdictionRerouteAndDepletion(root);
        CheckRegimeMultipliersAndSparseDenseParity(root);
        CheckWakeupsDeltasForksParkingLongevityAndTamper(root);
        CheckBidirectionalBulkTransitionsAndMutatorAdvance(root);
        CheckReviewHardeningCases(root);
        CheckNodeAndEdgeRollover(root);
        Console.WriteLine("PASS: SupplyLines (#262 V6-S4) multi-commodity flow, affiliation isolation, priority preemption, regime multipliers, sparse-vs-dense parity, wakeups, longevity & tamper checks.");
    }

    private static void CheckCatalogAndOptOutParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps["supply"] == new CapabilityInfo("supply", 1), "Missing supply capability v1.");
        var spec = ModuleCatalog.Describe().Single(m => m.Id == "supply");
        Require(spec.SupplyVersion == 1 &&
                (spec.RequiresModules ?? []).SequenceEqual(["identity"]) &&
                spec.Owns.SequenceEqual(["supplyLines", "upkeepBuffers"]) &&
                spec.Operations.Length == 9 &&
                spec.Operations.Contains("defineSupplyNode") &&
                spec.Operations.Contains("querySupplyFlow") &&
                spec.Operations.Contains("setSupplyRegime"),
            "Incomplete supply ModuleSpec.");

        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slotA = Path.Combine(root, $"optout-sup-a-{tag}.sim");
            string slotB = Path.Combine(root, $"optout-sup-b-{tag}.sim");
            var m = Manifest("w-sup-opt", encoding: enc, includeSupply: false);
            foreach (string slot in new[] { slotA, slotB })
            {
                using var s = EngineSession.Connect(m, slot);
                s.BindActor(new("hk1", "a1", "worker"));
                s.Save();
            }
            Require(File.ReadAllBytes(slotA).SequenceEqual(File.ReadAllBytes(slotB)),
                $"Opt-out parity failed for {tag}.");
        }
    }

    private static void CheckMultiCommodityAffiliationPreemptionAndBottlenecks(string root)
    {
        string slot = Path.Combine(root, "sup-flow.sim");
        using var s = EngineSession.Connect(Manifest("w-sup-flow"), slot);
        s.BindActor(new("hk-a1", "a1", "courier", Affiliations: ["aff-a"]));
        s.BindActor(new("hk-b1", "b1", "courier", Affiliations: ["aff-b"]));

        // Two commodities ('rations' and 'fuel') plus neutral shared relay node between aff-a and aff-b:
        // s-a (aff-a, cap 20) -> r-shared (neutral, cap 12) -> d-a (aff-a)
        //                                                 -> d-b (aff-b)
        // Also s-b (aff-b, cap 5) -> r-shared (ensuring aff-b can NEVER consume s-a's aff-a-only source!)
        s.DefineSupplyNode(new("dn1", 0, "s-a", "source", "rations", 20, AffiliationId: "aff-a", SiteId: "site-src-a"));
        s.DefineSupplyNode(new("dn2", 0, "s-b", "source", "rations", 5, AffiliationId: "aff-b", SiteId: "site-src-b"));
        s.DefineSupplyNode(new("dn3", 0, "r-shared", "relay", "rations", 12, SiteId: "site-relay"));
        s.DefineSupplyNode(new("dn4", 0, "d-a", "depot", "rations", 0, AffiliationId: "aff-a", SiteId: "site-da"));
        s.DefineSupplyNode(new("dn5", 0, "d-b", "depot", "rations", 0, AffiliationId: "aff-b", SiteId: "site-db"));
        s.DefineSupplyNode(new("dn6", 0, "s-fuel", "source", "fuel", 30, AffiliationId: "aff-b"));
        s.DefineSupplyNode(new("dn7", 0, "d-fuel-b", "depot", "fuel", 0, AffiliationId: "aff-b"));

        s.DefineSupplyEdge(new("de1", 0, "e-sa-r", "s-a", "r-shared", "rations", 20, Cost: 1));
        s.DefineSupplyEdge(new("de2", 0, "e-sb-r", "s-b", "r-shared", "rations", 20, Cost: 1));
        s.DefineSupplyEdge(new("de3", 0, "e-r-da", "r-shared", "d-a", "rations", 20, Cost: 1));
        s.DefineSupplyEdge(new("de4", 0, "e-r-db", "r-shared", "d-b", "rations", 20, Cost: 1));
        s.DefineSupplyEdge(new("de5", 0, "e-sf-dfb", "s-fuel", "d-fuel-b", "fuel", 15, Cost: 1));

        // Reject cross-commodity / bad endpoints cleanly with zero state mutation
        Reject<ArgumentException>(() => s.DefineSupplyEdge(new("bad-e1", 0, "e-cross", "s-a", "d-fuel-b", "rations", 10)), "match both");
        Reject<ArgumentException>(() => s.DefineSupplyEdge(new("bad-e2", 0, "e-self", "s-a", "s-a", "rations", 10)), "differ");
        Reject<ArgumentException>(() => s.RegisterSupplyConsumer(new("bad-c1", 0, "c-cross", "d-fuel-b", "rations", 5, 10)), "match its node");

        // Register consumers:
        // c-a-hi (aff-a, priority 200): consumption 6, target 20, current 10, refill 10 (needs 10 refill in Pass 2)
        // c-a-lo (aff-a, priority 100): consumption 6, target 10, current 10 (needs 0 refill)
        // c-b    (aff-b, priority 150): consumption 8, target 10, current 10 (only s-b cap 5 is accessible to aff-b!)
        // Even though r-shared only has cap 12, aff-b has priority 150 > aff-a-lo 100:
        // Pass 1 allocates in priority order: c-a-hi gets 6 (r-shared rem=6, s-a rem=14), c-b gets 5 from s-b (r-shared rem=1, s-a stays 14 untouched by aff-b!), c-a-lo gets 1 (r-shared rem=0).
        // Pass 2 gives c-a-hi 0 refill because r-shared rem=0! Verify Pass 1 priority 100 beats Pass 2 priority 200 AND s-a never leaks to aff-b!
        s.RegisterSupplyConsumer(new("dc1", 0, "c-a-hi", "d-a", "rations", 6, 20, InitialBuffer: 10, TargetBuffer: 20, RefillRatePerTick: 10, Priority: 200, ActorId: "a1", AffiliationId: "aff-a"));
        s.RegisterSupplyConsumer(new("dc2", 0, "c-a-lo", "d-a", "rations", 6, 10, InitialBuffer: 10, Priority: 100, AffiliationId: "aff-a"));
        s.RegisterSupplyConsumer(new("dc3", 0, "c-b", "d-b", "rations", 8, 10, InitialBuffer: 10, Priority: 150, ActorId: "b1", AffiliationId: "aff-b"));
        s.RegisterSupplyConsumer(new("dc4", 0, "c-fuel", "d-fuel-b", "fuel", 10, 50, InitialBuffer: 50, Priority: 50, AffiliationId: "aff-b"));

        var flow = s.QuerySupplyFlow();
        var caHi = flow.Consumers.Single(c => c.ConsumerId == "c-a-hi");
        var cb = flow.Consumers.Single(c => c.ConsumerId == "c-b");
        var caLo = flow.Consumers.Single(c => c.ConsumerId == "c-a-lo");
        var cf = flow.Consumers.Single(c => c.ConsumerId == "c-fuel");
        var relay = flow.Nodes.Single(n => n.NodeId == "r-shared");

        Require(caHi.SteadyDelivered == 6 && caHi.RefillDelivered == 0, $"Unexpected c-a-hi flow: {caHi}");
        Require(cb.SteadyDelivered == 5 && cb.UnmetSteadyDemand == 3, $"aff-b leaked from aff-a or misrouted: {cb}");
        Require(caLo.SteadyDelivered == 1 && caLo.UnmetSteadyDemand == 5, $"Pass 1 preemption failed: {caLo}");
        Require(cf.SteadyDelivered == 10 && cf.ProjectedStatus == "supplied", $"Fuel isolation failed: {cf}");
        Require(relay.FlowUsed == 12 && relay.Bottlenecked, $"Expected r-shared bottleneck at 12: {relay}");
        Require(flow.Nodes.Single(n => n.NodeId == "s-a").FlowUsed == 7, "Expected s-a used == 7 (never leaked to aff-b).");
    }

    private static void CheckCongestionInterdictionRerouteAndDepletion(string root)
    {
        string slot = Path.Combine(root, "sup-interdict.sim");
        var mf = Manifest("w-sup-route", encoding: "br2");
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("hk1", "u1", "unit", Affiliations: ["team-1"]));

        s.DefineSupplyNode(new("n1", 0, "src", "source", "munitions", 20, AffiliationId: "team-1"));
        s.DefineSupplyNode(new("n2", 0, "mid", "relay", "munitions", 0, AffiliationId: "team-1"));
        s.DefineSupplyNode(new("n3", 0, "dst", "depot", "munitions", 0, AffiliationId: "team-1", SiteId: "front"));
        // Primary direct corridor: cost 1, cap 10; Alternate detour: src -> mid -> dst total cost 4, cap 10
        s.DefineSupplyEdge(new("e1", 0, "e-fast", "src", "dst", "munitions", 10, Cost: 1));
        s.DefineSupplyEdge(new("e2", 0, "e-alt1", "src", "mid", "munitions", 10, Cost: 2));
        s.DefineSupplyEdge(new("e3", 0, "e-alt2", "mid", "dst", "munitions", 10, Cost: 2));
        s.RegisterSupplyConsumer(new("c1", 0, "unit-1", "dst", "munitions",
            BaseConsumptionPerTick: 6, BufferCapacity: 12, InitialBuffer: 12, TargetBuffer: 12, RefillRatePerTick: 4,
            StrainThreshold: 4, Priority: 100, AttritionPerShortfallUnit: 5, MaxReadinessPenalty: 100, ReadinessRecoveryPerTick: 4,
            ActorId: "u1", AffiliationId: "team-1"));

        var f0 = s.QuerySupplyFlow();
        Require(f0.Edges.Single(e => e.EdgeId == "e-fast").ForwardFlowUsed == 6 &&
                f0.Edges.Single(e => e.EdgeId == "e-alt1").ForwardFlowUsed == 0,
            "Expected shortest cost-1 edge to carry flow initially.");

        // Interdict e-fast -> automatic detour over e-alt1 + e-alt2 keeps unit supplied
        s.UpdateSupplyEdge(new("u1", 1, "e-fast", Interdicted: true, InterdictionReason: "blocked_corridor"));
        var f1 = s.QuerySupplyFlow();
        Require(f1.Edges.Single(e => e.EdgeId == "e-alt1").ForwardFlowUsed == 6 &&
                f1.Edges.Single(e => e.EdgeId == "e-alt2").ForwardFlowUsed == 6,
            "Expected automatic detour around interdicted edge.");

        // Congest detour and interdict e-alt2 -> cutoff! Buffer 12 -> 6 ('strained') -> 0 ('cutOff') -> attrition!
        s.UpdateSupplyEdge(new("u2", 1, "e-alt2", CongestionBps: 5000)); // eff cap 5 < demand 6
        var fCong = s.QuerySupplyFlow();
        Require(fCong.Edges.Single(e => e.EdgeId == "e-alt2").EffectiveCapacityPerTick == 5 &&
                fCong.Consumers.Single().SteadyDelivered == 5 &&
                fCong.Consumers.Single().ProjectedStatus == "strained",
            "Expected congestion 5000bps to cut throughput to 5 and project strained.");

        var a2 = s.AdvanceSupply(new("adv2", 2));
        Require(a2.Transitions.Single() is { PreviousStatus: "supplied", NewStatus: "strained", Trigger: "shortfall", Buffer: 11 },
            $"Unexpected strained transition: {a2.Transitions.FirstOrDefault()}");

        // Full cutOff on tick 2 -> drains remaining buffer 11 -> 5 -> 0 (2 ticks), then penalty climbs at 6*5=30/tick
        s.UpdateSupplyEdge(new("u3", 2, "e-alt2", Interdicted: true, InterdictionReason: "cut"));
        var a3 = s.AdvanceSupply(new("adv3", 3)); // buffer 11 - 6 = 5, still strained
        Require(a3.Transitions.Length == 0 && s.SupplyStatus().Consumers.Single().CurrentBuffer == 5,
            "Expected reserve buffer to hold strained at tick 3.");
        var a4 = s.AdvanceSupply(new("adv4", 4)); // buffer 5 - 5 = 0, shortfall = 1 -> cutOff, penalty 5
        Require(a4.Transitions.Single() is { PreviousStatus: "strained", NewStatus: "cutOff", Trigger: "cutOff", Buffer: 0, ReadinessPenalty: 5 },
            $"Unexpected cutOff transition: {a4.Transitions.FirstOrDefault()}");
        var a5 = s.AdvanceSupply(new("adv5", 5)); // empty buffer, shortfall 6 -> penalty 5 + 30 = 35
        Require(s.SupplyStatus().Consumers.Single() is { ReadinessPenalty: 35, CumulativeShortfall: 7, ConsecutiveShortfallTicks: 2 },
            "Expected readiness penalty 35 at tick 5.");

        // Reopen fast route & replenish buffer partially -> transitions cutOff -> strained -> supplied and penalty recovers
        s.UpdateSupplyEdge(new("u4", 5, "e-fast", Interdicted: false, ClearInterdictionReason: true));
        s.ReplenishSupplyBuffer(new("rep1", 5, "unit-1", 4, Source: "airdrop"));
        var a6 = s.AdvanceSupply(new("adv6", 6)); // flow=6, refill=4 -> buf=4+4=8 < 12 -> cutOff -> strained, pen=35-4=31
        Require(a6.Transitions.Single() is { PreviousStatus: "cutOff", NewStatus: "strained", Buffer: 8, ReadinessPenalty: 31 },
            $"Unexpected cutOff->strained recovery: {a6.Transitions.FirstOrDefault()}");
        var a7 = s.AdvanceSupply(new("adv7", 7)); // flow=6, refill=4 -> buf=8+4=12 == target -> strained -> supplied, pen=27
        Require(a7.Transitions.Single() is { PreviousStatus: "strained", NewStatus: "supplied", Trigger: "recovery", Buffer: 12, ReadinessPenalty: 27 },
            $"Unexpected strained->supplied recovery: {a7.Transitions.FirstOrDefault()}");
        s.Save();
    }

    private static void CheckRegimeMultipliersAndSparseDenseParity(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slotDense = Path.Combine(root, $"sup-dense-{tag}.sim");
            string slotSparse = Path.Combine(root, $"sup-sparse-{tag}.sim");
            var mf = Manifest($"w-sup-par-{tag}", encoding: enc);

            static void SetupWorld(EngineSession s)
            {
                s.BindActor(new("hk1", "c1", "worker", Affiliations: ["g1"]));
                s.DefineSupplyNode(new("n1", 0, "src", "source", "stores", 25, AffiliationId: "g1", RegionId: "reg-north", SiteId: "hub-1"));
                s.DefineSupplyNode(new("n2", 0, "rel", "relay", "stores", 14, AffiliationId: "g1", RegionId: "reg-north"));
                s.DefineSupplyNode(new("n3", 0, "dst1", "depot", "stores", 0, AffiliationId: "g1", RegionId: "reg-north", SiteId: "outpost-1"));
                s.DefineSupplyNode(new("n4", 0, "dst2", "depot", "stores", 0, AffiliationId: "g1", RegionId: "reg-south", SiteId: "outpost-2"));
                s.DefineSupplyEdge(new("e1", 0, "e-sr", "src", "rel", "stores", 25, Cost: 1));
                s.DefineSupplyEdge(new("e2", 0, "e-r1", "rel", "dst1", "stores", 20, Cost: 1));
                s.DefineSupplyEdge(new("e3", 0, "e-r2", "rel", "dst2", "stores", 20, Cost: 1));

                s.RegisterSupplyConsumer(new("c1", 0, "keep-1", "dst1", "stores",
                    BaseConsumptionPerTick: 4, BufferCapacity: 200, InitialBuffer: 120, TargetBuffer: 100, RefillRatePerTick: 5,
                    StrainThreshold: 30, Priority: 200, AttritionPerShortfallUnit: 3, MaxReadinessPenalty: 120, ReadinessRecoveryPerTick: 2,
                    ActorId: "c1", AffiliationId: "g1", SiteId: "outpost-1"));
                s.RegisterSupplyConsumer(new("c2", 0, "keep-2", "dst2", "stores",
                    BaseConsumptionPerTick: 8, BufferCapacity: 150, InitialBuffer: 40, TargetBuffer: 80, RefillRatePerTick: 4,
                    StrainThreshold: 15, Priority: 100, AttritionPerShortfallUnit: 2, MaxReadinessPenalty: 90, ReadinessRecoveryPerTick: 1,
                    AffiliationId: "g1", SiteId: "outpost-2"));

                // All 5 scopes (#306/#311 regime multipliers):
                // Global 1.5x consumption until tick 120; Site 1.5x target buffer on outpost-1 until tick 180;
                // Consumer 2.0x attrition on keep-1 until tick 250; Region 1.0x neutral no-op; Affiliation 0.5x recovery window
                s.SetSupplyRegime(new("rg1", 0, "reg-global-surge", "global", SupplyKind: "stores",
                    ConsumptionMultiplierBps: 15_000, UntilTick: 120, Reason: "surge"));
                s.SetSupplyRegime(new("rg2", 0, "reg-site-reserve", "site", ScopeId: "outpost-1",
                    TargetBufferMultiplierBps: 15_000, UntilTick: 180, Reason: "stockpile"));
                s.SetSupplyRegime(new("rg3", 0, "reg-con-attr", "consumer", ScopeId: "keep-1",
                    AttritionMultiplierBps: 20_000, UntilTick: 250));
                s.SetSupplyRegime(new("rg4", 0, "reg-region", "region", ScopeId: "reg-north",
                    TargetBufferMultiplierBps: 10_000));
                s.SetSupplyRegime(new("rg5", 0, "reg-aff", "affiliation", ScopeId: "g1",
                    ConsumptionMultiplierBps: 10_000, UntilTick: 400));
            }

            using (var dense = EngineSession.Connect(mf, slotDense))
            using (var sparse = EngineSession.Connect(mf, slotSparse))
            {
                SetupWorld(dense);
                SetupWorld(sparse);

                // Verify effective regime scaling at tick 0 (keep-1: base 4*1.5=6, target 100*1.5=150)
                var d0 = dense.SupplyStatus(new() { ConsumerId = "keep-1" }).Consumers.Single();
                Require(d0.EffectiveConsumptionPerTick == 6 && d0.EffectiveTargetBuffer == 150,
                    $"Unexpected initial regime scaling: {d0}");

                // Phase 1: ticks 1..200 (crosses regime deadlines 120 & 180, relay cap 14 bottleneck, StrainThreshold & buffer drain)
                for (long t = 1; t <= 200; t++)
                    dense.AdvanceSupply(new($"adv-{t}", t));
                sparse.AdvanceSupply(new("adv-s1", 200));

                // Phase 2: mid-run congestion + replenish at tick 200, then advance to tick 360 (crossing attrition deadline 250 & recovery)
                dense.UpdateSupplyEdge(new("ue-mid", 200, "e-sr", CongestionBps: 4000));
                sparse.UpdateSupplyEdge(new("ue-mid", 200, "e-sr", CongestionBps: 4000));
                dense.ReplenishSupplyBuffer(new("rp-mid", 200, "keep-2", 60));
                sparse.ReplenishSupplyBuffer(new("rp-mid", 200, "keep-2", 60));
                for (long t = 201; t <= 360; t++)
                    dense.AdvanceSupply(new($"adv-{t}", t));
                sparse.AdvanceSupply(new("adv-s2", 360));

                // Phase 3: clear congestion & jump 360..500 in 140-tick dense vs single jump (crossing remaining 400 regime & refill to cap)
                dense.UpdateSupplyEdge(new("ue-clr", 360, "e-sr", CongestionBps: 0));
                sparse.UpdateSupplyEdge(new("ue-clr", 360, "e-sr", CongestionBps: 0));
                for (long t = 361; t <= 500; t++)
                    dense.AdvanceSupply(new($"adv-{t}", t));
                sparse.AdvanceSupply(new("adv-s3", 500));

                var stD = dense.SupplyStatus(new() { IncludeHistory = true });
                var stS = sparse.SupplyStatus(new() { IncludeHistory = true });
                Require(stD.Tick == stS.Tick && stD.TransitionSequence == stS.TransitionSequence,
                    $"Seq/Tick mismatch ({tag}): D={stD.TransitionSequence} S={stS.TransitionSequence}");
                Require(stD.RecentTransitions.SequenceEqual(stS.RecentTransitions),
                    $"RecentTransitions diverged between dense and sparse ({tag}).");
                for (int i = 0; i < stD.Consumers.Length; i++)
                {
                    Require(stD.Consumers[i] == stS.Consumers[i],
                        $"Consumer state diverged ({tag}): D={stD.Consumers[i]} S={stS.Consumers[i]}");
                }
                Require(stD.RecentTransitions.Length > 0, "Expected state transitions during 500-tick parity run.");

                var fD = dense.QuerySupplyFlow();
                var fS = sparse.QuerySupplyFlow();
                Require(fD.Consumers.SequenceEqual(fS.Consumers), "QuerySupplyFlow diverged between dense and sparse.");

                dense.Save();
                sparse.Save();
            }

            // Reopen parity check
            using (var rD = EngineSession.Connect(mf, slotDense))
            using (var rS = EngineSession.Connect(mf, slotSparse))
            {
                var stD = rD.SupplyStatus(new() { IncludeHistory = true });
                var stS = rS.SupplyStatus(new() { IncludeHistory = true });
                Require(stD.Consumers.SequenceEqual(stS.Consumers) &&
                        stD.RecentTransitions.SequenceEqual(stS.RecentTransitions),
                    $"Post-reopen parity mismatch ({tag}).");
            }
        }
    }

    private static void CheckWakeupsDeltasForksParkingLongevityAndTamper(string root)
    {
        // 1. Wakeups (behavior), DeltaFeed, ForkSession, Configure park/unpark
        string slotWake = Path.Combine(root, "sup-wake.sim");
        var mfWake = Manifest("w-sup-wake", ["behavior", "deliberation"], ["opportunities", "actionOutcomes"], "br2");
        using (var s = EngineSession.Connect(mfWake, slotWake))
        {
            s.DefineNeed(new("energy", 100, 1, 10));
            s.DefineResource(new("food", 100));
            s.DefineAction(new("eat", 1, "food", 1, 1, [new("energy", 30)]));
            s.SetupAutonomy(new([new("outpost", [], ["pantry"])]));
            s.SupplyTarget(new("pantry", "food", 10, 1));
            s.BindActor(new("hk-w", "w1", "worker", Affiliations: ["g1"]));
            s.AddNeed(new("w1", "energy", 95));
            s.EnrollActor(new("w1", "outpost", Threshold: 75));

            s.AdvanceAutonomy(new(1, 16, 1));
            var beforeWake = s.ReadAutonomy(new("w1")).Actor!;
            Require(beforeWake.Due > 10, $"Expected sleeping actor Due > 10, got {beforeWake.Due}.");
            long sleepDue = beforeWake.Due;

            s.DefineSupplyNode(new("dn1", 1, "src", "source", "food", 5, AffiliationId: "g1"));
            s.DefineSupplyNode(new("dn2", 1, "dst", "depot", "food", 0, AffiliationId: "g1", SiteId: "outpost"));
            s.DefineSupplyEdge(new("de1", 1, "lane", "src", "dst", "food", 5));
            s.RegisterSupplyConsumer(new("dc1", 1, "c-w1", "dst", "food",
                BaseConsumptionPerTick: 5, BufferCapacity: 5, InitialBuffer: 5, ActorId: "w1", AffiliationId: "g1", SiteId: "outpost"));

            long cursor = s.BeginDeltaFeed(new(Categories: ["supply"])).NextCursor;

            // Interdict + deplete -> should wake sleeping actor before sleepDue AND emit supply delta!
            s.UpdateSupplyEdge(new("ue1", 1, "lane", Interdicted: true, InterdictionReason: "cut"));
            var adv = s.AdvanceSupply(new("adv2", 2));
            Require(adv.Transitions.Any(t => t.NewStatus == "cutOff"), "Expected cutOff transition.");

            var afterWake = s.ReadAutonomy(new("w1")).Actor!;
            Require(afterWake.Due < sleepDue && afterWake.Due <= 2,
                $"Expected WakeForSupply to wake sleeping actor at <=2, got {afterWake.Due} (was {sleepDue}).");

            var deltas = s.PollDeltas(new(cursor, 100)).Entries;
            Require(deltas.Any(d => d.Category == "supply" && d.Kind == "supplyCutOff" && d.SubjectId == "c-w1"),
                "Missing supplyCutOff delta feed entry.");

            // Fork isolation
            using (var fork = s.Fork(new ForkOptions(MaxOperations: 8)))
            {
                fork.UpdateSupplyEdge(new("fk1", 2, "lane", Interdicted: false, ClearInterdictionReason: true));
                fork.AdvanceSupply(new("fk2", 3));
                Require(fork.SupplyStatus().Tick == 3, "Fork supply clock did not advance.");
            }
            Require(s.SupplyStatus().Tick == 2 &&
                    s.SupplyStatus().Edges.Single().Interdicted,
                "Fork mutated parent supply state.");

            s.Save();
        }

        // Park and unpark supply via Configure
        using (var parked = EngineSession.Connect(Manifest("w-sup-wake", encoding: "br2", includeSupply: false), slotWake))
        {
            Reject<InvalidOperationException>(() => parked.SupplyStatus(), "disabled");
            parked.Configure(Manifest("w-sup-wake", ["behavior"], ["opportunities", "actionOutcomes"], "br2"));
            Require(parked.SupplyStatus().Consumers.Single().Status == "cutOff", "Unpark lost supply state.");
        }

        // 2. Rollover at MaxRegimes (256) and MaxConsumers (4096)
        string slotRoll = Path.Combine(root, "sup-rollover.sim");
        var mfRoll = Manifest("w-sup-roll");
        using (var s = EngineSession.Connect(mfRoll, slotRoll))
        {
            s.DefineSupplyNode(new("n1", 0, "src", "source", "grain", 10));
            s.DefineSupplyNode(new("n2", 0, "dst", "depot", "grain", 0));
            s.DefineSupplyEdge(new("e1", 0, "edge", "src", "dst", "grain", 10));

            for (int i = 0; i < SupplyBook.MaxRegimes; i++)
            {
                s.SetSupplyRegime(new($"rg-ev-{i}", i + 1, $"r-{i:D4}", "global", UntilTick: i + 1));
            }
            // Active regime at tick 256 cannot evict same-tick regime r-0255 if none strictly prior — all 0..254 are < 257!
            Require(s.SetSupplyRegime(new("rg-over", 257, "r-extra", "global")), "Failed to roll over expired regime at tick 257.");
            Require(s.SupplyStatus(new() { IncludeInactive = true }).Regimes.Length == SupplyBook.MaxRegimes &&
                    !s.SupplyStatus(new() { IncludeInactive = true }).Regimes.Any(r => r.RegimeId == "r-0000"),
                "Expected oldest expired regime r-0000 to be evicted.");

            // Fill remaining 255 slots with active live regimes (evicting r-0001..r-0255 while r-extra remains active)
            for (int i = 0; i < SupplyBook.MaxRegimes - 1; i++)
            {
                s.SetSupplyRegime(new($"rg-live-{i}", 300, $"rl-{i:D4}", "global", Active: true));
            }
            // Now all 256 slots hold active regimes without UntilTick: overflow must refuse
            Reject<ArgumentException>(() =>
                s.SetSupplyRegime(new("rg-live-full", 301, "rl-overflow", "global")),
                "The limit 'supplyRegimes' is reached: 256.");

            // Inactive consumer rollover at MaxConsumers (using sequential RegisterConsumer in batches)
            // Register 1 live + 4095 inactive at tick 301..4396, then register 4097th at tick 4400
            s.RegisterSupplyConsumer(new("con-live", 301, "c-live", "dst", "grain", 2, 10));
            for (int i = 0; i < SupplyBook.MaxConsumers - 1; i++)
            {
                long tick = 302 + i;
                s.RegisterSupplyConsumer(new($"con-in-{i}", tick, $"ci-{i:D4}", "dst", "grain", 1, 10, Active: false));
            }
            Require(s.RegisterSupplyConsumer(new("con-roll", 4400, "c-new", "dst", "grain", 2, 10)),
                "Failed to roll over oldest inactive consumer ci-0000.");
            var stRoll = s.SupplyStatus(new() { IncludeInactive = true });
            Require(stRoll.Consumers.Length == SupplyBook.MaxConsumers &&
                    stRoll.Consumers.Any(c => c.ConsumerId == "c-live") &&
                    !stRoll.Consumers.Any(c => c.ConsumerId == "ci-0000"),
                "Expected c-live preserved and ci-0000 evicted.");
            s.Save();
        }
        using (var reopened = EngineSession.Connect(mfRoll, slotRoll))
        {
            Require(reopened.SupplyStatus(new() { IncludeInactive = true }).Consumers.Length == SupplyBook.MaxConsumers,
                "Rolled-over supply save failed to reopen cleanly.");
        }

        // 3. Tamper rejection checks on plain checkpoint
        string slotTamper = Path.Combine(root, "sup-tamper.sim");
        var mfTamper = Manifest("w-sup-tamper");
        using (var s = EngineSession.Connect(mfTamper, slotTamper))
        {
            s.BindActor(new("hk1", "a1", "worker", Affiliations: ["g1"]));
            s.DefineSupplyNode(new("n1", 0, "src", "source", "water", 10, AffiliationId: "g1"));
            s.DefineSupplyNode(new("n2", 0, "dst", "depot", "water", 0, AffiliationId: "g1"));
            s.DefineSupplyEdge(new("e1", 0, "lane", "src", "dst", "water", 10));
            s.RegisterSupplyConsumer(new("c1", 0, "c-a1", "dst", "water", 5, 10, InitialBuffer: 0, ActorId: "a1", AffiliationId: "g1"));
            s.UpdateSupplyEdge(new("u1", 1, "lane", Interdicted: true, InterdictionReason: "dry"));
            s.AdvanceSupply(new("a2", 2));
            s.Save();
        }

        TamperAndExpectReject(mfTamper, slotTamper, r => r["supply"]!["digest"] = "00", expectedContains: "digest mismatch");
        TamperAndExpectReject(mfTamper, slotTamper, r =>
        {
            r["supply"]!["edges"]![0]!["interdicted"] = false;
            // Leaves interdictionReason non-null while interdicted=false (validated directly inside Restore)
        }, recomputeSupplyDigest: true, expectedContains: "Invalid supply edge");
        TamperAndExpectReject(mfTamper, slotTamper, r =>
        {
            r["supply"]!["consumers"]![0]!["actorId"] = "ghost-actor";
        }, recomputeSupplyDigest: true, expectedContains: "Invalid supply consumer");
        TamperAndExpectReject(mfTamper, slotTamper, r =>
        {
            r["supply"]!["consumers"]![0]!["currentBuffer"] = 99;
        }, expectedContains: "digest mismatch");

        // Pre-rollover saves omit foldedNodes/foldedEdges and fail closed if tampered
        var tamperRoot = ReadCheckpointRoot(slotTamper);
        Require(!tamperRoot["supply"]!.AsObject().ContainsKey("foldedNodes") &&
                !tamperRoot["supply"]!.AsObject().ContainsKey("foldedEdges"),
            "Expected pre-rollover supply save to omit foldedNodes and foldedEdges.");
        TamperAndExpectReject(mfTamper, slotTamper, r => r["supply"]!["foldedNodes"] = 0, recomputeSupplyDigest: true, expectedContains: "Invalid supply checkpoint header");
        TamperAndExpectReject(mfTamper, slotTamper, r => r["supply"]!["foldedEdges"] = 0, recomputeSupplyDigest: true, expectedContains: "Invalid supply checkpoint header");
        TamperAndExpectReject(mfTamper, slotTamper, r => r["supply"]!["foldedNodes"] = 1, recomputeSupplyDigest: true, expectedContains: "Invalid supply checkpoint header");
        TamperAndExpectReject(mfTamper, slotTamper, r => r["supply"]!["foldedEdges"] = 1, recomputeSupplyDigest: true, expectedContains: "Invalid supply checkpoint header");
        TamperAndExpectReject(mfTamper, slotTamper, r => r["supply"]!["foldedConsumers"] = 1, recomputeSupplyDigest: true, expectedContains: "Invalid supply checkpoint header");
        TamperAndExpectReject(mfTamper, slotTamper, r => r["supply"]!["foldedNodes"] = 1, recomputeSupplyDigest: false, expectedContains: "Invalid supply checkpoint header");
    }

    private static void CheckBidirectionalBulkTransitionsAndMutatorAdvance(string root)
    {
        // 1. Bidirectional edge shared capacity, Bottlenecked check, QueryFlow NodeId edge filter, and null EventId
        string slotBi = Path.Combine(root, "sup-bi.sim");
        using (var s = EngineSession.Connect(Manifest("w-sup-bi"), slotBi))
        {
            Reject<ArgumentException>(() => s.DefineSupplyNode(new(null!, 0, "n", "source", "fuel", 5)), "eventId");
            s.DefineSupplyNode(new("n1", 0, "s1", "source", "fuel", 20, AffiliationId: "east"));
            s.DefineSupplyNode(new("n2", 0, "s2", "source", "fuel", 20, AffiliationId: "west"));
            s.DefineSupplyNode(new("n3", 0, "r1", "relay", "fuel", 0));
            s.DefineSupplyNode(new("n4", 0, "r2", "relay", "fuel", 0));
            s.DefineSupplyNode(new("n5", 0, "d1", "depot", "fuel", 0));
            s.DefineSupplyNode(new("n6", 0, "d2", "depot", "fuel", 0));

            s.DefineSupplyEdge(new("e1", 0, "e-s1-r1", "s1", "r1", "fuel", 20));
            s.DefineSupplyEdge(new("e2", 0, "e-s2-r2", "s2", "r2", "fuel", 20));
            s.DefineSupplyEdge(new("e3", 0, "e-r1-d1", "r1", "d1", "fuel", 20));
            s.DefineSupplyEdge(new("e4", 0, "e-r2-d2", "r2", "d2", "fuel", 20));
            // Shared bidirectional corridor r1 <-> r2 capped at 10 total!
            s.DefineSupplyEdge(new("ebi", 0, "e-bi", "r1", "r2", "fuel", 10, Cost: 1, Bidirectional: true));

            s.RegisterSupplyConsumer(new("c2", 0, "c-east", "d2", "fuel", 6, 10, InitialBuffer: 10, Priority: 200, AffiliationId: "east"));
            s.RegisterSupplyConsumer(new("c1", 0, "c-west", "d1", "fuel", 6, 10, InitialBuffer: 10, Priority: 100, AffiliationId: "west"));

            var flow = s.QuerySupplyFlow();
            var ce = flow.Consumers.Single(c => c.ConsumerId == "c-east");
            var cw = flow.Consumers.Single(c => c.ConsumerId == "c-west");
            var ebi = flow.Edges.Single(e => e.EdgeId == "e-bi");
            Require(ce.SteadyDelivered == 6 && cw.SteadyDelivered == 4 && cw.UnmetSteadyDemand == 2,
                $"Bidirectional shared capacity leaked: east={ce}, west={cw}");
            Require(ebi.ForwardFlowUsed == 6 && ebi.ReverseFlowUsed == 4 && ebi.Bottlenecked,
                $"Bidirectional edge accounting wrong: {ebi}");

            var filtered = s.QuerySupplyFlow(new(NodeId: "s1"));
            Require(filtered.Edges.Length == 1 && filtered.Edges[0].EdgeId == "e-s1-r1",
                $"QueryFlow NodeId failed to filter edges: {filtered.Edges.Length}");
        }

        // 2. Bulk simultaneous transitions (> MaxTransitionHistory = 1024) save/reopen & tamper checks
        string slotBulk = Path.Combine(root, "sup-bulk.sim");
        var mfBulk = Manifest("w-sup-bulk");
        using (var s = EngineSession.Connect(mfBulk, slotBulk))
        {
            s.DefineSupplyNode(new("dn-iso", 0, "iso-depot", "depot", "water", 0));
            for (int i = 0; i < 1030; i++)
                s.RegisterSupplyConsumer(new($"cb-{i:D4}", 0, $"cb-{i:D4}", "iso-depot", "water", 5, 0, InitialBuffer: 0));
            var adv = s.AdvanceSupply(new("adv-bulk", 1));
            Require(adv.TransitionsPruned &&
                    adv.Transitions.Length == SupplyBook.MaxTransitionHistory &&
                    s.SupplyStatus().TransitionSequence == 1030 &&
                    s.SupplyStatus(new() { IncludeHistory = true }).RecentTransitions.Length == SupplyBook.MaxTransitionHistory,
                $"Expected pruned 1024 transitions with sequence 1030, got len={adv.Transitions.Length}, pruned={adv.TransitionsPruned}");
            s.Save();
        }
        using (var reopened = EngineSession.Connect(mfBulk, slotBulk))
        {
            Require(reopened.SupplyStatus(new() { IncludeHistory = true }).RecentTransitions[^1].Sequence == 1030,
                "Bulk transition checkpoint reopen failed.");
        }
        TamperAndExpectReject(mfBulk, slotBulk, r => r["supply"]!["foldedEvents"] = 1, recomputeSupplyDigest: true, expectedContains: "Invalid supply checkpoint header");
        TamperAndExpectReject(mfBulk, slotBulk, r =>
        {
            var recents = r["supply"]!["recentTransitions"]!.AsArray();
            recents.RemoveAt(0);
        }, recomputeSupplyDigest: true, expectedContains: "Invalid supply recent transition history length");

        // 3. Mutators advance clock before mutating: parity against 1-tick dense stepping
        string slotMutA = Path.Combine(root, "sup-mut-a.sim");
        string slotMutB = Path.Combine(root, "sup-mut-b.sim");
        static void SeedMutWorld(EngineSession s)
        {
            s.DefineSupplyNode(new("n1", 0, "src", "source", "grain", 10));
            s.DefineSupplyNode(new("n2", 0, "dst", "depot", "grain", 0));
            s.DefineSupplyEdge(new("e1", 0, "lane", "src", "dst", "grain", 0));
            s.RegisterSupplyConsumer(new("c1", 0, "con", "dst", "grain", 5, 20, InitialBuffer: 12, TargetBuffer: 20));
        }
        using (var ma = EngineSession.Connect(Manifest("w-sup-mut"), slotMutA))
        using (var mb = EngineSession.Connect(Manifest("w-sup-mut"), slotMutB))
        {
            SeedMutWorld(ma);
            SeedMutWorld(mb);

            // World A jumps straight to UpdateSupplyEdge(tick: 5) without calling AdvanceSupply first
            ma.BeginDeltaFeed(new(Categories: ["supply"]));
            ma.UpdateSupplyEdge(new("ue-5", 5, "lane", CapacityPerTick: 10));

            // World B advances tick by tick 1..5 and then updates edge at tick 5
            mb.BeginDeltaFeed(new(Categories: ["supply"]));
            for (long t = 1; t <= 5; t++) mb.AdvanceSupply(new($"a-{t}", t));
            mb.UpdateSupplyEdge(new("ue-5", 5, "lane", CapacityPerTick: 10));

            Require(JsonSerializer.Serialize(ma.SupplyStatus(new() { IncludeHistory = true })) ==
                    JsonSerializer.Serialize(mb.SupplyStatus(new() { IncludeHistory = true })),
                "Mutator clock jump diverged from tick-by-tick AdvanceSupply.");
            var mutDeltas = ma.PollDeltas(new(0, 100)).Entries;
            Require(mutDeltas.Any(d => d.Kind == "supplyStrained" && d.Tick == 1 && d.SubjectId == "con") &&
                    mutDeltas.Any(d => d.Kind == "supplyCutOff" && d.Tick == 3 && d.SubjectId == "con"),
                "Mutator clock advance failed to emit strained/cutOff deltas.");
        }
    }

    private static void CheckReviewHardeningCases(string root)
    {
        // 1. Slow bottleneck-limited refill sparse jump (Finding #2 / Codex P2)
        // Buffer=1_000_000_000, default RefillRate=1_000_000_000, cons=1, cap=2 => actual refill=1/tick -> must jump in O(1) solves!
        string slotFastJump = Path.Combine(root, "sup-slow-refill.sim");
        using (var s = EngineSession.Connect(Manifest("w-sup-slow-refill"), slotFastJump))
        {
            s.DefineSupplyNode(new("n1", 0, "src", "source", "fuel", 2));
            s.DefineSupplyNode(new("n2", 0, "dst", "depot", "fuel", 0));
            s.DefineSupplyEdge(new("e1", 0, "lane", "src", "dst", "fuel", 2));
            s.RegisterSupplyConsumer(new("c1", 0, "con-1b", "dst", "fuel",
                BaseConsumptionPerTick: 1, BufferCapacity: 1_000_000_000, InitialBuffer: 0));

            var sw = Stopwatch.StartNew();
            var adv = s.AdvanceSupply(new("adv-1b", 1_000_000_000L));
            sw.Stop();
            Require(sw.ElapsedMilliseconds < 2_000, $"Slow refill jump took too long ({sw.ElapsedMilliseconds} ms).");

            var con = s.SupplyStatus(new() { IncludeHistory = true });
            Require(con.Consumers.Single() is
            {
                CurrentBuffer: 1_000_000_000,
                Status: "supplied",
                CumulativeFlowDelivered: 2_000_000_000L,
                CumulativeShortfall: 0
            }, $"Unexpected 1e9 refill outcome: {con.Consumers.Single()}");
            Require(adv.Transitions.Length == 2 &&
                    adv.Transitions[0] is { Tick: 1, PreviousStatus: "supplied", NewStatus: "strained" } &&
                    adv.Transitions[1] is { Tick: 1_000_000_000L, PreviousStatus: "strained", NewStatus: "supplied" },
                $"Unexpected transitions during slow refill jump: {string.Join(", ", adv.Transitions.Select(t => $"{t.Tick}:{t.PreviousStatus}->{t.NewStatus}"))}");
        }

        // Multi-consumer shared bottleneck refill parity: dense 1-tick vs sparse jump across target completion & residual release
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string sd = Path.Combine(root, $"sup-mref-d-{tag}.sim");
            string ss = Path.Combine(root, $"sup-mref-s-{tag}.sim");
            var mf = Manifest($"w-sup-mref-{tag}", encoding: enc);
            static void SeedMref(EngineSession s)
            {
                s.DefineSupplyNode(new("n1", 0, "src", "source", "ore", 5));
                s.DefineSupplyNode(new("n2", 0, "dst", "depot", "ore", 0));
                s.DefineSupplyEdge(new("e1", 0, "lane", "src", "dst", "ore", 5));
                // Pass 1 consumes 1+1=2 leaving 3 residual. Hi fills 3/tick to 100 (exact at tick 34 where last 1 leaves 2 for Lo!).
                s.RegisterSupplyConsumer(new("c1", 0, "con-hi", "dst", "ore",
                    BaseConsumptionPerTick: 1, BufferCapacity: 100, InitialBuffer: 0, TargetBuffer: 100, RefillRatePerTick: 5, StrainThreshold: 40, Priority: 200));
                s.RegisterSupplyConsumer(new("c2", 0, "con-lo", "dst", "ore",
                    BaseConsumptionPerTick: 1, BufferCapacity: 100, InitialBuffer: 0, TargetBuffer: 100, RefillRatePerTick: 5, StrainThreshold: 20, Priority: 100));
            }
            using (var dense = EngineSession.Connect(mf, sd))
            using (var sparse = EngineSession.Connect(mf, ss))
            {
                SeedMref(dense);
                SeedMref(sparse);
                for (long t = 1; t <= 150; t++) dense.AdvanceSupply(new($"d-{t}", t));
                sparse.AdvanceSupply(new("s-150", 150));

                var stD = dense.SupplyStatus(new() { IncludeHistory = true });
                var stS = sparse.SupplyStatus(new() { IncludeHistory = true });
                Require(stD.Consumers.SequenceEqual(stS.Consumers) &&
                        stD.RecentTransitions.SequenceEqual(stS.RecentTransitions),
                    $"Multi-consumer refill dense-vs-sparse mismatch ({tag}).");
            }
        }

        // 2. Behavior-off bulk registration & unrelated-edit 0-wakeup guarantee (Findings #3 & #4)
        string slotBehaviorOff = Path.Combine(root, "sup-no-beh.sim");
        using (var s = EngineSession.Connect(Manifest("w-sup-nobeh"), slotBehaviorOff))
        {
            var sw = Stopwatch.StartNew();
            for (int n = 0; n < 200; n++)
            {
                s.DefineSupplyNode(new($"nd-{n}", 0, $"node-{n}", n == 0 ? "source" : "depot", "grain", n == 0 ? 100 : 0));
                for (int k = 0; k < 2; k++)
                    s.RegisterSupplyConsumer(new($"cn-{n}-{k}", 0, $"con-{n}-{k}", $"node-{n}", "grain", 1, 10));
            }
            sw.Stop();
            Require(s.SupplyStatus().Consumers.Length == 400 && sw.ElapsedMilliseconds < 2_500,
                $"Behavior-off 400-consumer setup unexpected: count={s.SupplyStatus().Consumers.Length}, ms={sw.ElapsedMilliseconds}");
        }

        string slotWakeFilter = Path.Combine(root, "sup-wake-filter.sim");
        using (var s = EngineSession.Connect(Manifest("w-sup-wf", ["behavior"], ["opportunities", "actionOutcomes"]), slotWakeFilter))
        {
            s.DefineNeed(new("energy", 100, 1, 10));
            s.DefineResource(new("food", 100));
            s.DefineAction(new("eat", 1, "food", 1, 1, [new("energy", 30)]));
            s.SetupAutonomy(new([new("outpost", [], ["pantry"])]));
            s.SupplyTarget(new("pantry", "food", 10, 1));
            s.BindActor(new("hk-w", "w1", "worker", Affiliations: ["g1"]));
            s.AddNeed(new("w1", "energy", 95));
            s.EnrollActor(new("w1", "outpost", Threshold: 75));

            s.DefineSupplyNode(new("n1", 0, "src-food", "source", "food", 5, AffiliationId: "g1"));
            s.DefineSupplyNode(new("n2", 0, "dst-food", "depot", "food", 0, AffiliationId: "g1", SiteId: "outpost"));
            s.DefineSupplyEdge(new("e1", 0, "lane-food", "src-food", "dst-food", "food", 5, Interdicted: true, InterdictionReason: "cut"));
            s.RegisterSupplyConsumer(new("c1", 0, "c-w1", "dst-food", "food",
                BaseConsumptionPerTick: 5, BufferCapacity: 5, InitialBuffer: 0, ActorId: "w1", AffiliationId: "g1", SiteId: "outpost"));
            // Advance supply to tick 1 (puts c-w1 in cutOff) AND advance autonomy so w1 sleeps past tick 10
            s.AdvanceSupply(new("as1", 1));
            s.AdvanceAutonomy(new(1, 16, 1));
            long sleepDue = s.ReadAutonomy(new("w1")).Actor!.Due;
            Require(sleepDue > 10, $"Expected sleeping actor Due > 10, got {sleepDue}.");

            // Setup unrelated ore source + disconnected food island, mutate repeatedly -> must NOT wake w1!
            s.DefineSupplyNode(new("iso1", 1, "iso-food", "source", "food", 5));
            s.DefineSupplyNode(new("iso2", 1, "iso-dst", "depot", "food", 0));
            s.DefineSupplyEdge(new("iso-e", 1, "iso-lane", "iso-food", "iso-dst", "food", 5));
            s.RegisterSupplyConsumer(new("iso-c", 1, "con-iso", "iso-dst", "food", 2, 10, InitialBuffer: 5));
            for (int i = 0; i < 10; i++)
                s.DefineSupplyNode(new($"ore-{i}", 1, $"ore-s-{i}", "source", "ore", 10 + i));
            s.UpdateSupplyEdge(new("iso-u", 1, "iso-lane", CapacityPerTick: 1));
            Require(s.ReadAutonomy(new("w1")).Actor!.Due == sleepDue,
                $"Unrelated edits woke sleeping actor w1 (before={sleepDue}, after={s.ReadAutonomy(new("w1")).Actor!.Due}).");

            // Restoring w1's own corridor MUST change its projected status and wake w1 immediately!
            s.UpdateSupplyEdge(new("fix-w1", 2, "lane-food", Interdicted: false, ClearInterdictionReason: true));
            long wokeDue = s.ReadAutonomy(new("w1")).Actor!.Due;
            Require(wokeDue < sleepDue && wokeDue <= 2,
                $"Restoring w1 supply failed to wake w1 (was {sleepDue}, now {wokeDue}).");
        }

        // 2b. Challenger regression: DefineNode SiteId attachment & RegisterConsumer ActorId reassignment on strained/cutOff consumers
        string slotReassign = Path.Combine(root, "sup-reassign-wake.sim");
        using (var s = EngineSession.Connect(Manifest("w-sup-re", ["behavior"], ["opportunities", "actionOutcomes"]), slotReassign))
        {
            s.DefineNeed(new("energy", 100, 1, 10));
            s.DefineResource(new("water", 100));
            s.DefineAction(new("drink", 1, "water", 1, 1, [new("energy", 30)]));
            s.SetupAutonomy(new([new("site-attach", ["site-watch"], ["pump"]), new("site-watch", ["site-attach"], ["well"])]));
            s.SupplyTarget(new("pump", "water", 10, 1));
            s.SupplyTarget(new("well", "water", 10, 1));
            s.BindActor(new("hk-1", "w-attach", "worker"));
            s.BindActor(new("hk-2", "w-other", "worker"));
            s.BindActor(new("hk-3", "w-unrel", "worker"));
            s.AddNeed(new("w-attach", "energy", 95));
            s.AddNeed(new("w-other", "energy", 95));
            s.AddNeed(new("w-unrel", "energy", 95));
            s.EnrollActor(new("w-attach", "site-attach", Threshold: 75));
            s.EnrollActor(new("w-other", "site-watch", Threshold: 75));
            s.EnrollActor(new("w-unrel", "site-watch", Threshold: 75));

            s.AdvanceAutonomy(new(1, 16, 1));
            long dueAttach = s.ReadAutonomy(new("w-attach")).Actor!.Due;
            long dueOther = s.ReadAutonomy(new("w-other")).Actor!.Due;
            long dueUnrel = s.ReadAutonomy(new("w-unrel")).Actor!.Due;
            Require(dueAttach > 10 && dueOther > 10 && dueUnrel > 10, "Expected all test actors asleep past tick 10.");

            // Consumer initially has NO ActorId and NO SiteId (on a node without SiteId), yet has a site-regime waiting on site-attach:
            // Setting SiteId: "site-attach" on the node must detect projected flip (via includeIncomingWakeable) and wake site-attach!
            s.DefineSupplyNode(new("rn-src", 1, "rw-src", "source", "water", 5));
            s.DefineSupplyNode(new("rn-dst", 1, "rw-dst", "depot", "water", 0));
            s.DefineSupplyEdge(new("rn-e", 1, "rw-lane", "rw-src", "rw-dst", "water", 5));
            s.RegisterSupplyConsumer(new("rc-1", 1, "con-unwake", "rw-dst", "water", BaseConsumptionPerTick: 5, BufferCapacity: 10, InitialBuffer: 10));
            s.SetSupplyRegime(new("rg-sa", 1, "reg-sa", "site", ScopeId: "site-attach", ConsumptionMultiplierBps: 20_000));
            Require(s.ReadAutonomy(new("w-attach")).Actor!.Due == dueAttach, "Unattached consumer regime should not wake w-attach yet.");

            s.DefineSupplyNode(new("rn-attach", 1, "rw-dst", "depot", "water", 0, SiteId: "site-attach"));
            Require(s.ReadAutonomy(new("w-attach")).Actor!.Due < dueAttach && s.ReadAutonomy(new("w-attach")).Actor!.Due <= 1,
                $"DefineNode attaching SiteId failed to wake site-attach actor (was {dueAttach}, got {s.ReadAutonomy(new("w-attach")).Actor!.Due}).");

            // Cut off supply completely at tick 2, verify already-cutOff consumer reassigning ActorId to sleeping w-other wakes w-other ONLY (not w-unrel)
            s.UpdateSupplyEdge(new("rn-cut", 1, "rw-lane", Interdicted: true, InterdictionReason: "dry"));
            s.AdvanceSupply(new("rn-a3", 3));
            Require(s.SupplyStatus(new(ConsumerId: "con-unwake")).Consumers.Single().Status == "cutOff", "Expected con-unwake cutOff at tick 3.");

            s.RegisterSupplyConsumer(new("rc-re", 3, "con-unwake", "rw-dst", "water",
                BaseConsumptionPerTick: 5, BufferCapacity: 10, InitialBuffer: 0, ActorId: "w-other"));
            Require(s.ReadAutonomy(new("w-other")).Actor!.Due < dueOther && s.ReadAutonomy(new("w-other")).Actor!.Due <= 3,
                $"Reassigning ActorId on already-cutOff consumer failed to wake w-other (was {dueOther}, got {s.ReadAutonomy(new("w-other")).Actor!.Due}).");
            Require(s.ReadAutonomy(new("w-unrel")).Actor!.Due == dueUnrel,
                "ActorId-only reassignment falsely woke unrelated actor at same site.");

            // DefineNode changing node SiteId to "site-watch" while con-unwake remains cutOff must wake w-unrel at site-watch!
            s.DefineSupplyNode(new("rn-move", 3, "rw-dst", "depot", "water", 0, SiteId: "site-watch"));
            Require(s.ReadAutonomy(new("w-unrel")).Actor!.Due < dueUnrel && s.ReadAutonomy(new("w-unrel")).Actor!.Due <= 3,
                $"DefineNode reassigning SiteId on already-cutOff consumer failed to wake site-watch actor (was {dueUnrel}, got {s.ReadAutonomy(new("w-unrel")).Actor!.Due}).");
        }

        // 3. Bounded cached advance transitions across 800-tick flapping 1,000-consumer world + tamper checks (Finding #5)
        string slotFlap = Path.Combine(root, "sup-flap-800.sim");
        var mfFlap = Manifest("w-sup-flap");
        using (var s = EngineSession.Connect(mfFlap, slotFlap))
        {
            s.DefineSupplyNode(new("fn1", 0, "src", "source", "water", 10_000));
            s.DefineSupplyNode(new("fn2", 0, "dst", "depot", "water", 0));
            s.DefineSupplyEdge(new("fe1", 0, "lane", "src", "dst", "water", 10_000, Open: false));
            for (int i = 0; i < 1_000; i++)
                s.RegisterSupplyConsumer(new($"fc-{i:D4}", 0, $"c-{i:D4}", "dst", "water", 5, 0, InitialBuffer: 0));

            for (long t = 1; t <= 800; t++)
            {
                s.UpdateSupplyEdge(new($"ue-f-{t}", t - 1, "lane", Open: (t % 2) == 0));
                var ar = s.AdvanceSupply(new($"adv-f-{t}", t));
                Require(!ar.TransitionsPruned && ar.Transitions.Length == 1_000,
                    $"Expected 1000 transitions at flapping tick {t}, got len={ar.Transitions.Length}, pruned={ar.TransitionsPruned}");
            }
            s.Save();
        }
        long saveBytes = new FileInfo(slotFlap).Length;
        Require(saveBytes < 25L * 1024 * 1024, $"Flapping plain save bloated unexpectedly: {saveBytes} bytes.");

        using (var reopened = EngineSession.Connect(mfFlap, slotFlap))
        {
            var repRecent = reopened.AdvanceSupply(new("adv-f-800", 800));
            Require(!repRecent.Applied && !repRecent.TransitionsPruned && repRecent.Transitions.Length == 1_000,
                $"Recent cached advance replay mismatch: applied={repRecent.Applied}, pruned={repRecent.TransitionsPruned}, len={repRecent.Transitions.Length}");
            var repPruned = reopened.AdvanceSupply(new("adv-f-1", 1));
            Require(!repPruned.Applied && repPruned.TransitionsPruned && repPruned.Transitions.Length == 0,
                $"Pruned old advance replay mismatch: applied={repPruned.Applied}, pruned={repPruned.TransitionsPruned}, len={repPruned.Transitions.Length}");
            Reject<InvalidOperationException>(() => reopened.AdvanceSupply(new("adv-f-1", 999)), "Conflicting supply eventId");
        }

        // Tamper checks with recomputed inner SupplyImage digest exercising Restore invariants directly
        TamperAndExpectReject(mfFlap, slotFlap, r =>
        {
            var evs = r["supply"]!["events"]!.AsArray();
            var adv800 = evs.First(e => e!["eventId"]!.GetValue<string>() == "adv-f-800")!;
            adv800["advanceResult"]!["transitions"]!.AsArray().RemoveAt(0);
            adv800["advanceResult"]!["transitionsPruned"] = true;
            // TransitionsPruned=true with 999 (neither 0 nor 1024) transitions must be rejected by Restore directly
        }, recomputeSupplyDigest: true, expectedContains: "Invalid advance event payload");
        TamperAndExpectReject(mfFlap, slotFlap, r =>
        {
            var evs = r["supply"]!["events"]!.AsArray();
            var adv796 = evs.First(e => e!["eventId"]!.GetValue<string>() == "adv-f-796")!;
            var adv800 = evs.First(e => e!["eventId"]!.GetValue<string>() == "adv-f-800")!;
            // Copy 1000 cached transitions back into pruned adv-796 (with tick=796) -> total cached 5000 > 4096
            adv796["advanceResult"]!["transitionsPruned"] = false;
            var cloned = JsonNode.Parse(adv800["advanceResult"]!["transitions"]!.ToJsonString())!.AsArray();
            foreach (var tr in cloned) tr!["tick"] = 796;
            adv796["advanceResult"]!["transitions"] = cloned;
        }, recomputeSupplyDigest: true, expectedContains: "exceeds cached advance transition budget");
        TamperAndExpectReject(mfFlap, slotFlap, r =>
        {
            var evs = r["supply"]!["events"]!.AsArray();
            var adv795 = evs.First(e => e!["eventId"]!.GetValue<string>() == "adv-f-795")!;
            var adv799 = evs.First(e => e!["eventId"]!.GetValue<string>() == "adv-f-799")!;
            // Monotonicity breach: newer adv-799 pruned while older adv-795 keeps transitions (total stays 4000 <= 4096)
            adv795["advanceResult"]!["transitionsPruned"] = false;
            var cloned = JsonNode.Parse(adv799["advanceResult"]!["transitions"]!.ToJsonString())!.AsArray();
            foreach (var tr in cloned) tr!["tick"] = 795;
            adv795["advanceResult"]!["transitions"] = cloned;
            adv799["advanceResult"]!["transitionsPruned"] = true;
            adv799["advanceResult"]!["transitions"] = new JsonArray();
        }, recomputeSupplyDigest: true, expectedContains: "exceeds cached advance transition budget");

        // 4. Affiliation isolation on edges (incl. half-neutral rival edge) & regimes (incl. site/region/neutral-on-rival-consumer) (Finding #6)
        string slotAffIso = Path.Combine(root, "sup-aff-iso.sim");
        using (var s = EngineSession.Connect(Manifest("w-sup-aff-iso"), slotAffIso))
        {
            s.DefineSupplyNode(new("n1", 0, "b-src", "source", "fuel", 10, AffiliationId: "blue"));
            s.DefineSupplyNode(new("n2", 0, "r-src", "source", "fuel", 10, AffiliationId: "red", SiteId: "red-bunker", RegionId: "red-sector"));
            s.DefineSupplyNode(new("n3", 0, "rel1", "relay", "fuel", 0, SiteId: "shared-hub")); // neutral shared site
            s.DefineSupplyNode(new("n4", 0, "rel2", "relay", "fuel", 0)); // neutral
            s.DefineSupplyNode(new("n5", 0, "b-dst", "depot", "fuel", 0, AffiliationId: "blue"));
            s.DefineSupplyNode(new("n6", 0, "r-dst", "depot", "fuel", 0, AffiliationId: "red"));

            s.DefineSupplyEdge(new("eb", 0, "e-blue", "b-src", "rel1", "fuel", 10));
            s.DefineSupplyEdge(new("en", 0, "e-neu", "rel1", "rel2", "fuel", 10));
            s.DefineSupplyEdge(new("ebd", 0, "e-blue-dst", "rel2", "b-dst", "fuel", 10));
            s.DefineSupplyEdge(new("er-half", 0, "e-red-half", "r-src", "rel1", "fuel", 10, Interdicted: true, InterdictionReason: "mined_by_red"));
            s.DefineSupplyEdge(new("er-priv", 0, "e-red-priv", "r-src", "r-dst", "fuel", 10, Interdicted: true, InterdictionReason: "red_secret_lane"));

            s.RegisterSupplyConsumer(new("cb", 0, "con-blue", "b-dst", "fuel", 4, 10, AffiliationId: "blue"));
            s.RegisterSupplyConsumer(new("cr", 0, "con-red", "r-dst", "fuel", 4, 10, AffiliationId: "red"));
            s.RegisterSupplyConsumer(new("cnr", 0, "con-neu-red", "r-dst", "fuel", 2, 10, AffiliationId: null));

            s.SetSupplyRegime(new("rb", 0, "rg-blue", "affiliation", ScopeId: "blue", Reason: "blue_ok"));
            s.SetSupplyRegime(new("rr", 0, "rg-red", "affiliation", ScopeId: "red", Reason: "red_secret_regime"));
            s.SetSupplyRegime(new("rrc", 0, "rg-red-con", "consumer", ScopeId: "con-red", Reason: "red_con_secret"));
            s.SetSupplyRegime(new("rnrc", 0, "rg-neu-red-con", "consumer", ScopeId: "con-neu-red", Reason: "neu_red_con_secret"));
            s.SetSupplyRegime(new("rrs", 0, "rg-red-site", "site", ScopeId: "red-bunker", Reason: "red_site_secret"));
            s.SetSupplyRegime(new("rrr", 0, "rg-red-reg", "region", ScopeId: "red-sector", Reason: "red_region_secret"));
            s.SetSupplyRegime(new("rss", 0, "rg-shared-site", "site", ScopeId: "shared-hub", Reason: "shared_weather"));
            s.SetSupplyRegime(new("rg", 0, "rg-global", "global", Reason: "global_weather"));

            var blueStatus = s.SupplyStatus(new(AffiliationId: "blue"));
            var blueFlow = s.QuerySupplyFlow(new(AffiliationId: "blue"));
            Require(blueStatus.Edges.Select(e => e.EdgeId).Order().SequenceEqual(["e-blue", "e-blue-dst", "e-neu"]),
                $"Blue SupplyStatus leaked rival edges: {string.Join(", ", blueStatus.Edges.Select(e => e.EdgeId))}");
            Require(blueFlow.Edges.Select(e => e.EdgeId).Order().SequenceEqual(["e-blue", "e-blue-dst", "e-neu"]),
                $"Blue QuerySupplyFlow leaked rival edges: {string.Join(", ", blueFlow.Edges.Select(e => e.EdgeId))}");
            Require(blueStatus.Regimes.Select(r => r.RegimeId).Order().SequenceEqual(["rg-blue", "rg-global", "rg-shared-site"]),
                $"Blue SupplyStatus leaked rival regimes: {string.Join(", ", blueStatus.Regimes.Select(r => r.RegimeId))}");
        }
    }

    private static void CheckNodeAndEdgeRollover(string root)
    {
        foreach (string? enc in new string?[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";

            // 1. Closed-edge rollover & protection
            string edgeSlot = Path.Combine(root, $"sup-edge-roll-{tag}.sim");
            var mfEdge = Manifest($"w-sup-eroll-{tag}", encoding: enc);
            using (var s = EngineSession.Connect(mfEdge, edgeSlot))
            {
                s.DefineSupplyNode(new("n-src", 0, "src", "source", "grain", 10));
                s.DefineSupplyNode(new("n-dst", 0, "dst", "depot", "grain", 0));
                s.DefineSupplyEdge(new("e-live-1", 0, "e-live", "src", "dst", "grain", 5, Open: true));
                s.DefineSupplyEdge(new("e-int-1", 0, "e-int", "src", "dst", "grain", 5, Open: true, Interdicted: true, InterdictionReason: "contested"));
                for (int i = 0; i < SupplyBook.MaxEdges - 2; i++)
                    s.DefineSupplyEdge(new($"ec-{i}", 1, $"ec-{i:D4}", "src", "dst", "grain", 5, Open: false));

                // Same-tick closed edges cannot evict on tick 1
                LimitProbe.Room(s, "supplyEdges", 0);
                Reject<ArgumentException>(() =>
                    s.DefineSupplyEdge(new("e-st", 1, "e-same-tick", "src", "dst", "grain", 5, Open: false)),
                    "The limit 'supplyEdges' is reached: 4096.");
                Require(s.SupplyStatus().Tick == 1, "Failed same-tick edge overflow mutated clock.");

                // Roll over oldest closed edge at tick 2 while preserving open & interdicted edges
                Require(s.DefineSupplyEdge(new("e-over", 2, "e-over", "src", "dst", "grain", 5, Open: true)),
                    "Failed to roll over oldest closed edge ec-0000.");
                LimitProbe.Room(s, "supplyEdges", SupplyBook.MaxEdges - 3);
                var st = s.SupplyStatus(new() { IncludeInactive = true });
                Require(st.Edges.Length == SupplyBook.MaxEdges &&
                        !st.Edges.Any(e => e.EdgeId == "ec-0000") &&
                        st.Edges.Any(e => e.EdgeId == "e-live") &&
                        st.Edges.Any(e => e.EdgeId == "e-int") &&
                        st.Edges.Any(e => e.EdgeId == "e-over"),
                    "Closed-edge rollover state mismatch.");
                s.Save();
            }
            if (enc == null)
            {
                var eJson = ReadCheckpointRoot(edgeSlot)["supply"]!.AsObject();
                Require(eJson["foldedEdges"]!.GetValue<long>() == 1 && !eJson.ContainsKey("foldedNodes"),
                    "Expected foldedEdges=1 and omitted foldedNodes in edge-rollover checkpoint.");
            }
            using (var re = EngineSession.Connect(mfEdge, edgeSlot))
            {
                var stRe = re.SupplyStatus(new() { IncludeInactive = true });
                Require(stRe.Edges.Length == SupplyBook.MaxEdges &&
                        !stRe.Edges.Any(e => e.EdgeId == "ec-0000") &&
                        stRe.Edges.Any(e => e.EdgeId == "e-over"),
                    "Reopened edge-rollover save lost state.");
            }

            // All-open edge cap refuses cleanly before AdvanceTo without advancing clock
            string edgeFullSlot = Path.Combine(root, $"sup-edge-full-{tag}.sim");
            using (var sf = EngineSession.Connect(Manifest($"w-sup-efull-{tag}", encoding: enc), edgeFullSlot))
            {
                sf.DefineSupplyNode(new("n1", 0, "src", "source", "fuel", 10));
                sf.DefineSupplyNode(new("n2", 0, "dst", "depot", "fuel", 0));
                for (int i = 0; i < SupplyBook.MaxEdges; i++)
                    sf.DefineSupplyEdge(new($"ef-{i}", 1, $"ef-{i:D4}", "src", "dst", "fuel", 5, Open: true));
                Reject<ArgumentException>(() =>
                    sf.DefineSupplyEdge(new("ef-over", 4, "ef-over", "src", "dst", "fuel", 5, Open: true)),
                    "The limit 'supplyEdges' is reached: 4096.");
                Require(sf.SupplyStatus().Tick == 1, "Failed all-open edge overflow mutated clock.");
            }

            // 2. Disabled-node rollover, active/same-tick protection, cascade folding & ordering
            string nodeSlot = Path.Combine(root, $"sup-node-roll-{tag}.sim");
            var mfNode = Manifest($"w-sup-nroll-{tag}", encoding: enc);
            using (var s = EngineSession.Connect(mfNode, nodeSlot))
            {
                s.DefineSupplyNode(new("nd-anc", 0, "n-anchor", "relay", "fuel", 0, Enabled: true));
                s.DefineSupplyNode(new("nd-live", 0, "n-live", "source", "fuel", 10, Enabled: true));
                s.DefineSupplyNode(new("nd-open", 0, "n-open-edge", "depot", "fuel", 0, Enabled: false));
                s.DefineSupplyNode(new("nd-openo", 0, "n-open-out", "depot", "fuel", 0, Enabled: false));
                s.DefineSupplyNode(new("nd-con", 0, "n-active-con", "depot", "fuel", 0, Enabled: false));
                s.DefineSupplyNode(new("nd-same", 0, "n-same-tick", "depot", "fuel", 0, Enabled: false));
                s.DefineSupplyNode(new("nd-samec", 0, "n-same-con", "depot", "fuel", 0, Enabled: false));
                s.DefineSupplyNode(new("nd-cas", 0, "n-cascade", "depot", "fuel", 0, Enabled: false));
                s.DefineSupplyNode(new("nd-pln", 0, "n-plain", "depot", "fuel", 0, Enabled: false));

                s.DefineSupplyEdge(new("eo", 0, "e-open", "n-anchor", "n-open-edge", "fuel", 5, Open: true));
                s.DefineSupplyEdge(new("eoo", 0, "e-open-out", "n-open-out", "n-anchor", "fuel", 5, Open: true));
                s.RegisterSupplyConsumer(new("ca", 0, "c-act", "n-active-con", "fuel", 1, 10, Active: true));
                s.DefineSupplyNode(new("np-upd", 1, "n-plain", "depot", "fuel", 0, Enabled: false));
                s.DefineSupplyEdge(new("ec", 2, "e-cas", "n-anchor", "n-cascade", "fuel", 5, Open: false));
                s.DefineSupplyEdge(new("eco", 2, "e-cas-out", "n-cascade", "n-anchor", "fuel", 5, Open: false));
                s.RegisterSupplyConsumer(new("cc", 3, "c-cas", "n-cascade", "fuel", 1, 10, Active: false));
                for (int i = 0; i < SupplyBook.MaxNodes - 9; i++)
                    s.DefineSupplyNode(new($"nz-{i}", 10, $"nz-{i:D4}", "depot", "fuel", 0, Enabled: false));
                s.DefineSupplyEdge(new("es", 20, "e-same", "n-anchor", "n-same-tick", "fuel", 5, Open: false));
                s.RegisterSupplyConsumer(new("cs", 20, "c-same", "n-same-con", "fuel", 1, 10, Active: false));

                Require(s.DefineSupplyNode(new("nnew-1", 20, "n-new-1", "depot", "fuel", 0, Enabled: true)),
                    "Failed to roll over oldest RetiredTick disabled node n-plain.");
                var st1 = s.SupplyStatus(new() { IncludeInactive = true });
                Require(st1.Nodes.Length == SupplyBook.MaxNodes &&
                        !st1.Nodes.Any(n => n.NodeId == "n-plain") &&
                        st1.Nodes.Any(n => n.NodeId == "n-cascade") &&
                        st1.Edges.Any(e => e.EdgeId == "e-cas") &&
                        st1.Edges.Any(e => e.EdgeId == "e-cas-out") &&
                        st1.Consumers.Any(c => c.ConsumerId == "c-cas") &&
                        st1.Nodes.Any(n => n.NodeId == "n-open-edge") &&
                        st1.Nodes.Any(n => n.NodeId == "n-open-out") &&
                        st1.Edges.Any(e => e.EdgeId == "e-open-out") &&
                        st1.Nodes.Any(n => n.NodeId == "n-active-con") &&
                        st1.Nodes.Any(n => n.NodeId == "n-same-tick") &&
                        st1.Nodes.Any(n => n.NodeId == "n-same-con") &&
                        st1.Consumers.Any(c => c.ConsumerId == "c-same") &&
                        st1.Nodes.Any(n => n.NodeId == "n-new-1"),
                    "Disabled-node rollover evicted wrong node (expected n-plain with RetiredTick 1 < n-cascade RetiredTick 3).");

                Require(s.DefineSupplyNode(new("nnew-2", 20, "n-new-2", "depot", "fuel", 0, Enabled: true)),
                    "Failed to roll over second oldest disabled node n-cascade.");
                var st2 = s.SupplyStatus(new() { IncludeInactive = true });
                Require(st2.Nodes.Length == SupplyBook.MaxNodes &&
                        !st2.Nodes.Any(n => n.NodeId == "n-cascade") &&
                        !st2.Edges.Any(e => e.EdgeId == "e-cas") &&
                        !st2.Edges.Any(e => e.EdgeId == "e-cas-out") &&
                        !st2.Consumers.Any(c => c.ConsumerId == "c-cas") &&
                        st2.Nodes.Any(n => n.NodeId == "n-open-edge") &&
                        st2.Nodes.Any(n => n.NodeId == "n-open-out") &&
                        st2.Nodes.Any(n => n.NodeId == "n-active-con") &&
                        st2.Nodes.Any(n => n.NodeId == "n-same-tick") &&
                        st2.Nodes.Any(n => n.NodeId == "n-same-con") &&
                        st2.Edges.Any(e => e.EdgeId == "e-open") &&
                        st2.Edges.Any(e => e.EdgeId == "e-open-out") &&
                        st2.Edges.Any(e => e.EdgeId == "e-same") &&
                        st2.Consumers.Any(c => c.ConsumerId == "c-act") &&
                        st2.Consumers.Any(c => c.ConsumerId == "c-same") &&
                        st2.Nodes.Any(n => n.NodeId == "n-new-2"),
                    "Second disabled-node rollover failed to evict n-cascade or cascade closed incoming/outgoing edges and inactive consumer.");
                s.Save();
            }
            if (enc == null)
            {
                var nJson = ReadCheckpointRoot(nodeSlot)["supply"]!.AsObject();
                Require(nJson["foldedNodes"]!.GetValue<long>() == 2 &&
                        nJson["foldedEdges"]!.GetValue<long>() == 2 &&
                        nJson["foldedConsumers"]!.GetValue<long>() == 1,
                    $"Unexpected node-rollover folded counters: {nJson}");
                TamperAndExpectReject(mfNode, nodeSlot, r => r["supply"]!["foldedNodes"] = 3, recomputeSupplyDigest: false, expectedContains: "digest mismatch");
                TamperAndExpectReject(mfNode, nodeSlot, r => r["supply"]!.AsObject().Remove("foldedNodes"), recomputeSupplyDigest: true, expectedContains: "Invalid supply checkpoint header");
            }
            using (var rn = EngineSession.Connect(mfNode, nodeSlot))
            {
                var stRn = rn.SupplyStatus(new() { IncludeInactive = true });
                Require(stRn.Nodes.Length == SupplyBook.MaxNodes &&
                        stRn.Edges.Length == 3 &&
                        !stRn.Edges.Any(e => e.EdgeId == "e-cas" || e.EdgeId == "e-cas-out") &&
                        stRn.Edges.Any(e => e.EdgeId == "e-open-out") &&
                        stRn.Consumers.Length == 2 &&
                        stRn.Nodes.Any(n => n.NodeId == "n-new-2"),
                    "Reopened node-rollover save state mismatch.");
                Reject<ArgumentException>(() => rn.UpdateSupplyEdge(new("ue-folded", 21, "e-cas-out", Open: true)),
                    "Unknown supply edge");
                Require(rn.DefineSupplyNode(new("n-redef", 21, "n-cascade", "depot", "fuel", 0, Enabled: true)),
                    "Redefining folded nodeId n-cascade failed after eviction of nz-0000.");
                var stRedef = rn.SupplyStatus(new() { IncludeInactive = true });
                Require(stRedef.Nodes.Any(n => n.NodeId == "n-cascade" && n.Enabled) &&
                        !stRedef.Edges.Any(e => e.EdgeId == "e-cas" || e.EdgeId == "e-cas-out") &&
                        !stRedef.Consumers.Any(c => c.ConsumerId == "c-cas"),
                    "Redefined folded node resurrected folded edges or consumers.");
            }

            // Full-enabled node capacity check rejects before AdvanceTo without advancing clock
            string nodeFullSlot = Path.Combine(root, $"sup-node-full-{tag}.sim");
            using (var nf = EngineSession.Connect(Manifest($"w-sup-nfull-{tag}", encoding: enc), nodeFullSlot))
            {
                for (int i = 0; i < SupplyBook.MaxNodes; i++)
                    nf.DefineSupplyNode(new($"nf-{i}", 1, $"nf-{i:D4}", "depot", "fuel", 0, Enabled: true));
                Reject<ArgumentException>(() =>
                    nf.DefineSupplyNode(new("nf-over", 5, "nf-over", "depot", "fuel", 0, Enabled: true)),
                    "The limit 'supplyNodes' is reached: 1024.");
                Require(nf.SupplyStatus().Tick == 1, "Failed all-enabled node overflow mutated clock.");
            }
        }

        // Surgical M1 isolation checks (unmasked against FromNodeId protection, same-tick node updates, edge-only RetiredTick, and consumer-only RetiredTick)
        // Case A: Only an open outgoing edge (FromNodeId == victim) protects a disabled node
        using (var ca = EngineSession.Connect(Manifest("w-sup-m1a", encoding: null), Path.Combine(root, "sup-m1a.sim")))
        {
            ca.DefineSupplyNode(new("ca-anc", 0, "n-anc", "relay", "fuel", 0, Enabled: true));
            for (int i = 0; i < SupplyBook.MaxNodes - 2; i++)
                ca.DefineSupplyNode(new($"ca-f-{i}", 0, $"n-fill-{i:D4}", "depot", "fuel", 0, Enabled: true));
            ca.DefineSupplyNode(new("ca-out", 0, "n-out-only", "depot", "fuel", 0, Enabled: false));
            ca.DefineSupplyEdge(new("ca-eo", 0, "e-out-only", "n-out-only", "n-anc", "fuel", 5, Open: true));
            LimitProbe.Room(ca, "supplyNodes", 0);

            Reject<ArgumentException>(() =>
                ca.DefineSupplyNode(new("ca-over", 5, "n-over", "depot", "fuel", 0, Enabled: true)),
                "The limit 'supplyNodes' is reached: 1024.");
            Require(ca.SupplyStatus().Tick == 0 &&
                    ca.SupplyStatus(new() { IncludeInactive = true }).Nodes.Any(n => n.NodeId == "n-out-only"),
                "Open outgoing edge failed to protect disabled node n-out-only.");
        }

        // Case B: All disabled nodes updated at current tick cannot roll over on that tick
        using (var cb = EngineSession.Connect(Manifest("w-sup-m1b", encoding: null), Path.Combine(root, "sup-m1b.sim")))
        {
            for (int i = 0; i < SupplyBook.MaxNodes; i++)
                cb.DefineSupplyNode(new($"cb-{i}", 5, $"ns-{i:D4}", "depot", "fuel", 0, Enabled: false));

            Reject<ArgumentException>(() =>
                cb.DefineSupplyNode(new("cb-same", 5, "ns-over", "depot", "fuel", 0, Enabled: true)),
                "The limit 'supplyNodes' is reached: 1024.");
            Require(cb.SupplyStatus().Tick == 5 &&
                    cb.SupplyStatus(new() { IncludeInactive = true }).Nodes.Length == SupplyBook.MaxNodes,
                "Disabled node from the current tick was spuriously rolled over.");

            Require(cb.DefineSupplyNode(new("cb-next", 6, "ns-next", "depot", "fuel", 0, Enabled: true)),
                "Expected disabled node rollover at strictly later tick.");
            LimitProbe.Room(cb, "supplyNodes", SupplyBook.MaxNodes - 1);
            var stCb = cb.SupplyStatus(new() { IncludeInactive = true });
            Require(stCb.Nodes.Length == SupplyBook.MaxNodes &&
                    !stCb.Nodes.Any(n => n.NodeId == "ns-0000") &&
                    stCb.Nodes.Any(n => n.NodeId == "ns-next"),
                "Failed to evict ns-0000 on later tick.");
        }

        // Case C: Edge-only RetiredTick ordering (closed outgoing edge updated later than node.UpdatedTick beats bare disabled node)
        string caseCSlot = Path.Combine(root, "sup-m1c.sim");
        var mfC = Manifest("w-sup-m1c", encoding: null);
        using (var cc = EngineSession.Connect(mfC, caseCSlot))
        {
            cc.DefineSupplyNode(new("cc-anc", 0, "n-anc", "relay", "fuel", 0, Enabled: true));
            for (int i = 0; i < SupplyBook.MaxNodes - 3; i++)
                cc.DefineSupplyNode(new($"cc-f-{i}", 0, $"cf-{i:D4}", "depot", "fuel", 0, Enabled: true));
            cc.DefineSupplyNode(new("cc-el", 1, "n-edge-late", "depot", "fuel", 0, Enabled: false));
            cc.DefineSupplyNode(new("cc-bm", 3, "n-bare-mid", "depot", "fuel", 0, Enabled: false));
            cc.DefineSupplyEdge(new("cc-ed", 5, "e-late", "n-edge-late", "n-anc", "fuel", 5, Open: false));

            Require(cc.DefineSupplyNode(new("cc-add1", 10, "n-add-1", "depot", "fuel", 0, Enabled: true)),
                "Failed Case C first rollover.");
            var stC1 = cc.SupplyStatus(new() { IncludeInactive = true });
            Require(!stC1.Nodes.Any(n => n.NodeId == "n-bare-mid") &&
                    stC1.Nodes.Any(n => n.NodeId == "n-edge-late") &&
                    stC1.Edges.Any(e => e.EdgeId == "e-late"),
                "RetiredTick ignored closed edge update tick on n-edge-late.");

            Require(cc.DefineSupplyNode(new("cc-add2", 10, "n-add-2", "depot", "fuel", 0, Enabled: true)),
                "Failed Case C second rollover.");
            var stC2 = cc.SupplyStatus(new() { IncludeInactive = true });
            Require(!stC2.Nodes.Any(n => n.NodeId == "n-edge-late") &&
                    !stC2.Edges.Any(e => e.EdgeId == "e-late") &&
                    stC2.Nodes.Any(n => n.NodeId == "n-add-2"),
                "Second Case C rollover failed to evict n-edge-late and cascade e-late.");
            cc.Save();
        }
        using (var rcc = EngineSession.Connect(mfC, caseCSlot))
        {
            var stRc = rcc.SupplyStatus(new() { IncludeInactive = true });
            Require(stRc.Nodes.Length == SupplyBook.MaxNodes &&
                    stRc.Edges.Length == 0 &&
                    stRc.Nodes.Any(n => n.NodeId == "n-add-2"),
                "Reopened Case C save retained dangling outgoing edge.");
        }

        // Case D: Consumer-only RetiredTick ordering (inactive consumer updated later than node.UpdatedTick beats bare disabled node)
        using (var cd = EngineSession.Connect(Manifest("w-sup-m1d", encoding: null), Path.Combine(root, "sup-m1d.sim")))
        {
            for (int i = 0; i < SupplyBook.MaxNodes - 2; i++)
                cd.DefineSupplyNode(new($"cd-f-{i}", 0, $"df-{i:D4}", "depot", "fuel", 0, Enabled: true));
            cd.DefineSupplyNode(new("cd-cl", 1, "n-con-late", "depot", "fuel", 0, Enabled: false));
            cd.DefineSupplyNode(new("cd-bm", 3, "n-bare-mid", "depot", "fuel", 0, Enabled: false));
            cd.RegisterSupplyConsumer(new("cd-co", 5, "c-late", "n-con-late", "fuel", 1, 10, Active: false));

            Require(cd.DefineSupplyNode(new("cd-add1", 10, "n-add-1", "depot", "fuel", 0, Enabled: true)),
                "Failed Case D first rollover.");
            var stD1 = cd.SupplyStatus(new() { IncludeInactive = true });
            Require(!stD1.Nodes.Any(n => n.NodeId == "n-bare-mid") &&
                    stD1.Nodes.Any(n => n.NodeId == "n-con-late") &&
                    stD1.Consumers.Any(c => c.ConsumerId == "c-late"),
                "RetiredTick ignored inactive consumer update tick on n-con-late.");

            Require(cd.DefineSupplyNode(new("cd-add2", 10, "n-add-2", "depot", "fuel", 0, Enabled: true)),
                "Failed Case D second rollover.");
            var stD2 = cd.SupplyStatus(new() { IncludeInactive = true });
            Require(!stD2.Nodes.Any(n => n.NodeId == "n-con-late") &&
                    !stD2.Consumers.Any(c => c.ConsumerId == "c-late") &&
                    stD2.Nodes.Any(n => n.NodeId == "n-add-2"),
                "Second Case D rollover failed to evict n-con-late and cascade c-late.");
        }
    }
}
