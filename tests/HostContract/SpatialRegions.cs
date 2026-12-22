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

internal static class SpatialRegionsContract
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
        bool includeRegions = true)
    {
        string[] enable = includeRegions
            ? ["identity", "regions", .. (extraModules ?? [])]
            : ["identity", .. (extraModules ?? [])];
        string[] provides = ["actorIds", .. (extraProvides ?? [])];
        return new(1, world, provides, enable) { CheckpointEncoding = encoding };
    }

    private static List<LifeEvent> StepTo(EngineSession s, long until, ref long batch, int budget = 128)
    {
        var all = new List<LifeEvent>();
        for (int guard = 0; guard < 128; guard++)
        {
            var res = s.AdvanceAutonomy(new(until, budget, ++batch));
            all.AddRange(res.Events);
            if (res.Tick >= until && res.CaughtUp) return all;
        }
        throw new Exception($"Autonomy did not catch up to tick {until}.");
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

    private static void TamperAndExpectReject(HostManifest mf, string slot, Action<JsonObject> mutate)
    {
        string badSlot = slot + "." + Guid.NewGuid().ToString("N")[..8] + ".tamper.sim";
        var root = ReadCheckpointRoot(slot);
        mutate(root);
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
            });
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
        CheckGraphSpilloverHysteresisAndInvariance(root);
        CheckZoneGatingAndWakeups(root);
        CheckCrossModuleGatingContracts(root);
        CheckDeltasForksParkingAtomicAndTamper(root);
        Console.WriteLine("PASS: SpatialRegions (#260 V6-S2) graph, spillover/hysteresis, sparse-vs-dense invariance, gating/wakeups, forks, parking, parity & tamper checks.");
    }

    private static void CheckCatalogAndOptOutParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps["regions"] == new CapabilityInfo("regions", 1), "Missing regions capability v1.");
        var spec = ModuleCatalog.Describe().Single(m => m.Id == "regions");
        Require(spec.RegionsVersion == 1 &&
                (spec.RequiresModules ?? []).SequenceEqual(["identity"]) &&
                spec.Owns.SequenceEqual(["spatialRegions", "territorialControl"]) &&
                spec.Operations.Length == 10 &&
                spec.Operations.Contains("defineRegion") &&
                spec.Operations.Contains("regionRoute"),
            "Incomplete regions ModuleSpec.");

        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slotA = Path.Combine(root, $"optout-reg-a-{tag}.sim");
            string slotB = Path.Combine(root, $"optout-reg-b-{tag}.sim");
            var m = Manifest("w-reg-opt", ["behavior"], ["opportunities", "actionOutcomes"], enc, includeRegions: false);
            using (var s = EngineSession.Connect(m, slotA))
            {
                s.BindActor(new("hk-1", "a1", "agent", Affiliations: ["groupA"]));
                s.DefineNeed(new("energy", 100, 1));
                s.DefineResource(new("item", 20));
                s.DefineAction(new("act1", 1, "item", 1, 1, [new("energy", 20)]));
                s.SupplyTarget(new("t1", "item", 10, 1));
                s.SetupAutonomy(new([new("s1", [], ["t1"])]));
                s.AddNeed(new("a1", "energy", 50));
                s.EnrollActor(new("a1", "s1"));
                long b = 0;
                StepTo(s, 3, ref b);
                s.Save();
            }
            using (var s = EngineSession.Connect(m, slotB))
            {
                s.BindActor(new("hk-1", "a1", "agent", Affiliations: ["groupA"]));
                s.DefineNeed(new("energy", 100, 1));
                s.DefineResource(new("item", 20));
                s.DefineAction(new("act1", 1, "item", 1, 1, [new("energy", 20)]));
                s.SupplyTarget(new("t1", "item", 10, 1));
                s.SetupAutonomy(new([new("s1", [], ["t1"])]));
                s.AddNeed(new("a1", "energy", 50));
                s.EnrollActor(new("a1", "s1"));
                long b = 0;
                StepTo(s, 3, ref b);
                s.Save();
            }
            Require(File.ReadAllBytes(slotA).SequenceEqual(File.ReadAllBytes(slotB)),
                $"Opt-out parity mismatch ({tag}).");
            Require(!ReadCheckpointRoot(slotA).ContainsKey("regions"),
                $"Opt-out {tag} checkpoint must omit 'regions' key.");
        }
    }

    private static void SetupInvarianceWorld(EngineSession s)
    {
        s.BindActor(new("hk-red", "red-rep", "envoy", Affiliations: ["red"]));
        s.BindActor(new("hk-blue", "blue-rep", "envoy", Affiliations: ["blue"]));
        s.BindActor(new("hk-gold", "gold-rep", "envoy", Affiliations: ["gold"]));

        s.DefineRegion(new("def-n", 0, "reg-north", Weight: 100, MaxInfluence: 100,
            CaptureThreshold: 80, HoldThreshold: 50, ContestThreshold: 30, DecayPerTick: 2,
            SpilloverBps: 1500, GateTransit: true, AllowNeutralAccess: true, AllowContestedAccess: false,
            InitialControllerId: "red", InitialInfluence: 90, SiteIds: ["n1"]));
        s.DefineRegion(new("def-h", 0, "reg-hub", Weight: 100, MaxInfluence: 100,
            CaptureThreshold: 80, HoldThreshold: 50, ContestThreshold: 30, DecayPerTick: 2,
            SpilloverBps: 1000, GateOperations: true, GateFacilities: true, GateTransit: true,
            AllowNeutralAccess: true, AllowContestedAccess: false, AllowedAffiliations: ["ally"],
            SiteIds: ["h1"]));
        s.DefineRegion(new("def-e", 0, "reg-east", Weight: 100, MaxInfluence: 100,
            CaptureThreshold: 80, HoldThreshold: 50, ContestThreshold: 30, DecayPerTick: 2,
            SpilloverBps: 0, SiteIds: ["e1"]));
        s.DefineRegion(new("def-iso", 0, "reg-iso", Weight: 50, SiteIds: ["i1"]));

        s.DefineRegionEdge(new("ed-nh", 0, "e-nh", "reg-north", "reg-hub", Cost: 2, Open: true, Bidirectional: true));
        s.DefineRegionEdge(new("ed-he", 0, "e-he", "reg-hub", "reg-east", Cost: 3, Open: true, Bidirectional: true));
        s.DefineRegionEdge(new("ed-ne", 0, "e-ne", "reg-north", "reg-east", Cost: 9, Open: true, Bidirectional: true, SpilloverBps: 0));
    }

    private static void CheckGraphSpilloverHysteresisAndInvariance(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string sparseSlot = Path.Combine(root, $"reg-sparse-{tag}.sim");
            string denseSlot = Path.Combine(root, $"reg-dense-{tag}.sim");
            var m = Manifest($"w-inv-{tag}", encoding: enc);

            using (var sp = EngineSession.Connect(m, sparseSlot))
            using (var dn = EngineSession.Connect(m, denseSlot))
            {
                SetupInvarianceWorld(sp);
                SetupInvarianceWorld(dn);

                // Route & access baseline checks
                var rt0 = sp.RegionRoute(new("reg-north", "reg-east"));
                Require(rt0.Reachable && rt0.TotalCost == 5 && rt0.RegionIds.SequenceEqual(["reg-north", "reg-hub", "reg-east"]),
                    "Expected shortest path via reg-hub.");
                Require(sp.RegionRoute(new("reg-north", "reg-iso")) is { Reachable: false, BlockedReason: "disconnected" },
                    "Expected disconnected route.");
                Require(sp.EvaluateRegionAccess(new("operation", ActorId: "red-rep", RegionId: "reg-hub")).Allowed,
                    "Expected neutral allowed on reg-hub.");
                Require(sp.EvaluateRegionAccess(new("operation", AffiliationId: "ally", SiteId: "h1")) is { Allowed: true, Reason: "whitelisted" },
                    "Expected whitelisted affiliation allowed.");
                Require(sp.EvaluateRegionAccess(new("operation", AffiliationId: "red", SiteId: "unbound-x")) is { Allowed: true, Reason: "unboundSite" },
                    "Expected unbound site open.");

                // At t=0: reg-north spills +15 red into reg-hub.
                // Sparse jumps to t=6 directly; Dense advances tick 1..6
                for (int t = 1; t <= 6; t++)
                    dn.AdvanceRegions(new($"dn-adv-{t}", t));
                var spAdv6 = sp.AdvanceRegions(new("sp-adv-6", 6));
                Require(spAdv6.Applied && spAdv6.Transitions.Length == 1 &&
                        spAdv6.Transitions[0].NewState == "controlled" &&
                        spAdv6.Transitions[0].NewControllerId == "red" &&
                        spAdv6.Transitions[0].Tick == 6,
                    $"Expected sparse spillover capture of reg-hub at tick 6, got {JsonSerializer.Serialize(spAdv6)}.");

                // Replay AdvanceRegions returns cached transitions with Applied=false
                var spRep = sp.AdvanceRegions(new("sp-adv-6", 6));
                Require(!spRep.Applied && spRep.Transitions.Length == 1 && spRep.Transitions[0].Tick == 6,
                    "AdvanceRegions replay must preserve transitions with Applied=false.");

                // Both at t=6: blockade e-nh (stops spillover!) and inject blue=10, gold=10? Let's contest reg-hub at t=6!
                // Wait: at t=6, reg-hub has red=90, State="controlled"(red).
                // Let blue add presence 45 at t=6 in reg-hub -> red gets -45/tick! And clear red/blockade e-nh.
                sp.UpdateRegionEdge(new("blk-6", 6, "e-nh", Open: false, BlockadeReason: "barrier"));
                dn.UpdateRegionEdge(new("blk-6", 6, "e-nh", Open: false, BlockadeReason: "barrier"));
                sp.ReportRegionPresence(new("p-blue-6", 6, "reg-hub", "blue", 30, Source: "radar"));
                dn.ReportRegionPresence(new("p-blue-6", 6, "reg-hub", "blue", 30, Source: "radar"));

                // With e-nh blockaded, shortest route reg-north -> reg-east must use direct cost-9 edge e-ne
                var rtBlk = sp.RegionRoute(new("reg-north", "reg-east"));
                Require(rtBlk.Reachable && rtBlk.TotalCost == 9 && rtBlk.EdgeIds.SequenceEqual(["e-ne"]),
                    "Expected reroute via e-ne when e-nh blockaded.");
                // RespectGating denies blue transit into red-controlled reg-hub (though e-nh is blockaded anyway; check direct entry via e-he)
                var rtDeny = sp.RegionRoute(new("reg-east", "reg-hub", ActorId: "blue-rep", RespectGating: true));
                Require(!rtDeny.Reachable && rtDeny.BlockedReason == "deniedTransit",
                    $"Expected deniedTransit for blue into red reg-hub, got {rtDeny}.");

                // t=6 -> t=9: blue grows +30/tick => 30 (t=7) => 60 (t=8) => 90 (t=9); red loses 30/tick => 90 -> 60 -> 30 -> 0!
                // At t=7: red=60 (>=30), blue=30 (>=30) => CONTESTED!
                // At t=8: red=30 (>=30), blue=60 (>=30) => still CONTESTED!
                // At t=9: red=0, blue=90 (>=80) => CONTROLLED(blue)!
                for (int t = 7; t <= 9; t++)
                    dn.AdvanceRegions(new($"dn-adv-{t}", t));
                sp.AdvanceRegions(new("sp-adv-9", 9));

                var hub9 = sp.RegionStatus(new(RegionId: "reg-hub")).Regions.Single();
                Require(hub9.State == "controlled" && hub9.ControllerId == "blue",
                    $"Expected blue capture at t=9, got {hub9.State}/{hub9.ControllerId}");

                // Stop blue presence at t=9 -> blue decays at DecayPerTick=2/tick:
                // t=9: inf=90 -> stays controlled
                // t=14: inf=80 -> stays controlled
                // t=15..29: inf=78..50 (hysteresis band [50,80)) -> stays controlled("blue")!
                // t=30: inf=48 (< Hold 50) -> transitions to "neutral" at EXACT tick 30!
                sp.ReportRegionPresence(new("p-blue-0", 9, "reg-hub", "blue", 0));
                dn.ReportRegionPresence(new("p-blue-0", 9, "reg-hub", "blue", 0));

                for (int t = 10; t <= 29; t++)
                    dn.AdvanceRegions(new($"dn-adv-{t}", t));
                sp.AdvanceRegions(new("sp-adv-29", 29));
                var hub29 = sp.RegionStatus(new(RegionId: "reg-hub")).Regions.Single();
                Require(hub29.State == "controlled" && hub29.ControllerId == "blue" &&
                        hub29.Influences.Single(x => x.AffiliationId == "blue").Weight == 50,
                    $"Expected hysteresis hold at inf=50 on tick 29, got {hub29}.");

                dn.AdvanceRegions(new("dn-adv-30", 30));
                var spAdv30 = sp.AdvanceRegions(new("sp-adv-30", 30));
                Require(spAdv30.Transitions.Any(x => x.RegionId == "reg-hub" && x.NewState == "neutral" && x.Tick == 30),
                    "Expected drop to neutral at tick 30 when inf drops from 50 to 48.");

                // Policy test: set HoldThreshold above Contest & test maxInfluence clamp + 2-region state comparison
                sp.SetRegionPolicy(new("pol-30", 30, "reg-north", DecayPerTick: 0));
                dn.SetRegionPolicy(new("pol-30", 30, "reg-north", DecayPerTick: 0));

                var spView = sp.RegionStatus(new(IncludeHistory: true));
                var dnView = dn.RegionStatus(new(IncludeHistory: true));
                Require(JsonSerializer.Serialize(spView, EngineSession.Json) ==
                        JsonSerializer.Serialize(dnView, EngineSession.Json),
                    $"Sparse-vs-dense RegionStatus divergence in {tag}!");

                // Huge tick jump check (verifies O(1) fixed-point / event-jumping scalability)
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var huge = sp.AdvanceRegions(new("sp-huge", 1_000_000));
                sw.Stop();
                Require(huge.Applied && sp.RegionStatus().Tick == 1_000_000 && sw.ElapsedMilliseconds < 1000,
                    $"Huge advance failed or too slow ({sw.ElapsedMilliseconds} ms).");

                sp.Save();
                dn.Save();
            }
        }

        // Fixed-point large jump determinism check: two-region oscillating boundary vs tick-by-tick convergence?
        // Also test direct cycle-skip path on 10,000+ ticks parity when possible.
        using (var sCycle = EngineSession.Connect(Manifest("w-huge-sanity"), Path.Combine(root, "huge-sanity.sim")))
        {
            sCycle.DefineRegion(new("r0", 0, "r-a", DecayPerTick: 1, InitialControllerId: "a", InitialInfluence: 80, SpilloverBps: 500));
            sCycle.DefineRegion(new("r1", 0, "r-b", DecayPerTick: 1));
            sCycle.DefineRegionEdge(new("e0", 0, "e-ab", "r-a", "r-b", Open: true));
            var res = sCycle.AdvanceRegions(new("adv-500k", 500_000));
            Require(res.Applied && sCycle.RegionStatus().Regions.All(r => r.State == "neutral" && r.Influences.Length == 0),
                "Expected full decay to neutral at tick 500,000.");
        }
    }

    private static void CheckZoneGatingAndWakeups(string root)
    {
        // 1. Operations + Transit + BindActor wakeup + mid-step operation/transit refusal (host mode)
        using (var s = EngineSession.Connect(
            Manifest("w-gate-ops", ["behavior"], ["opportunities", "actionOutcomes"]),
            Path.Combine(root, "gate-ops.sim")))
        {
            s.BindActor(new("hk-op", "w1", "worker", Affiliations: ["guild"], Capabilities: ["witness"]));
            s.BindActor(new("hk-tr", "w2", "worker", Affiliations: ["guild"], Capabilities: ["witness"]));
            s.BindActor(new("hk-rebind", "w3", "worker", Affiliations: ["outsider"]));

            s.DefineNeed(new("energy", 100, 1, Weight: 3));
            s.DefineResource(new("ration", 100));
            s.DefineAction(new("eat", 1, "ration", 1, 2, [new("energy", 50)]));
            s.SupplyTarget(new("bin-mine", "ration", 40, 1));
            s.SupplyTarget(new("bin-spring", "ration", 40, 1));

            // Isolate site-mine from site-home/site-spring so w1 stays at site-mine and w2/w3 only consider site-spring
            s.SetupAutonomy(new([
                new("site-home", ["site-spring"], []),
                new("site-mine", [], ["bin-mine"]),
                new("site-spring", ["site-home"], ["bin-spring"])
            ], Retention: 50, Execution: "host"));

            s.DefineRegion(new("r-h", 0, "reg-home", SiteIds: ["site-home"]));
            s.DefineRegion(new("r-m", 0, "reg-mine", CaptureThreshold: 80, HoldThreshold: 50, ContestThreshold: 30,
                DecayPerTick: 10, GateOperations: true, AllowNeutralAccess: false,
                InitialControllerId: "hostile", InitialInfluence: 85, SiteIds: ["site-mine"]));
            s.DefineRegion(new("r-s", 0, "reg-spring", GateTransit: true, AllowNeutralAccess: false,
                InitialControllerId: "guild", InitialInfluence: 90, SiteIds: ["site-spring"]));
            s.DefineRegionEdge(new("e-hs", 0, "e-hs", "reg-home", "reg-spring", Open: false, BlockadeReason: "rockslide"));

            s.AddNeed(new("w1", "energy", 60));
            s.EnrollActor(new("w1", "site-mine", Threshold: 80));
            s.AddNeed(new("w2", "energy", 60));
            s.EnrollActor(new("w2", "site-home", Threshold: 80));
            s.AddNeed(new("w3", "energy", 75));
            s.EnrollActor(new("w3", "site-home", Threshold: 80));

            long batch = 0;
            // Tick 0..2: w1 at site-mine is operation-blocked -> sleeps; w2 & w3 see site-spring blocked by rockslide -> sleep
            var ev0 = StepTo(s, 2, ref batch);
            Require(ev0.All(e => e.ActorId != "w1" || e.Kind == "idle"),
                "Expected w1 idle while site-mine is hostile operation-gated.");
            Require(ev0.All(e => e.ActorId != "w2" || e.Kind == "idle"),
                "Expected w2 idle while e-hs is blockaded.");

            // Unblock e-hs at tick 3 -> w2 (guild) wakes and starts walk toward site-spring! w3 (outsider) stays blocked by GateTransit!
            s.AdvanceRegions(new("adv-2", 2));
            s.UpdateRegionEdge(new("unblk-3", 3, "e-hs", Open: true));
            var ev3 = StepTo(s, 3, ref batch);
            var w2Start = ev3.FirstOrDefault(e => e.ActorId == "w2" && e.Step != null && e.Step.Destination == "site-spring");
            Require(w2Start != null && w2Start.Tick == 3 && w2Start.Step!.DueTick == 4,
                $"Expected w2 immediate wakeup & walk to site-spring upon edge unblock, saw {JsonSerializer.Serialize(ev3)}.");
            Require(ev3.All(e => e.ActorId != "w3" || e.Kind == "idle"),
                "Expected outsider w3 still blocked from site-spring despite edge open.");

            // Mid-walk blockade: before w2 finishes walk at tick 4, close edge e-hs -> StepTo(4) emits awaiting, confirming success MUST reject!
            s.AdvanceRegions(new("adv-3", 3));
            s.UpdateRegionEdge(new("reblk-4", 4, "e-hs", Open: false, BlockadeReason: "ambush"));
            var ev4 = StepTo(s, 4, ref batch);
            var w2Await = ev4.FirstOrDefault(e => e.ActorId == "w2" && e.Kind == "awaiting" && e.Step?.Token == w2Start!.Step!.Token);
            Require(w2Await != null, $"Expected w2 awaiting at tick 4, saw {JsonSerializer.Serialize(ev4)}.");
            Reject<ArgumentException>(() => s.RespondAutonomy(new("w2", w2Await!.Step!.Token, true)),
                "Passage closed");
            var blkRes = s.RespondAutonomy(new("w2", w2Await!.Step!.Token, false) { ReasonCode = "blockaded" });
            Require(blkRes.Kind == "blocked", $"Expected blocked arrival after mid-walk blockade, got {blkRes.Kind}.");

            // BindActor switches w3 from outsider -> guild at tick 4 and reopen e-hs -> w3 wakes immediately!
            s.BindActor(new("hk-rebind", "w3", "worker", Affiliations: ["guild"], ExpectedRevision: 1));
            s.UpdateRegionEdge(new("reopen-4", 4, "e-hs", Open: true));
            var ev4After = StepTo(s, 4, ref batch);
            Require(ev4After.Any(e => e.ActorId == "w3" && e.Step != null && e.Step.Destination == "site-spring" && e.Tick == 4),
                $"Expected w3 to wake immediately after BindActor affiliation switch + edge unblock, saw {JsonSerializer.Serialize(ev4After)}.");

            // Flip reg-mine control to guild at tick 5 (guild presence 100 at t=4 => hostile 85->0, guild 0->100 at t=5!)
            s.ReportRegionPresence(new("cap-guild-4", 4, "reg-mine", "guild", 100));
            var adv5 = s.AdvanceRegions(new("adv-5", 5));
            Require(adv5.Transitions.Any(t => t.RegionId == "reg-mine" && t.NewControllerId == "guild" && t.Tick == 5),
                "Expected reg-mine ownership flip to guild at tick 5.");

            // Advance autonomy to tick 5 -> w1 must wake IMMEDIATELY at tick 5 and start "eat" (kind == "act", due == 7)!
            var ev5 = StepTo(s, 5, ref batch);
            var w1Start = ev5.FirstOrDefault(e => e.ActorId == "w1" && e.Kind == "act" && e.Step?.ActionId == "eat");
            Require(w1Start != null && w1Start.Tick == 5 && w1Start.Step!.DueTick == 7,
                $"Expected w1 immediate wakeup at exact flip tick 5, saw {JsonSerializer.Serialize(ev5)}.");

            // Advance to tick 7 so host receives awaiting receipt request for w1, then flip reg-mine back to hostile by tick 8!
            var ev7 = StepTo(s, 7, ref batch);
            Require(ev7.Any(e => e.ActorId == "w1" && e.Kind == "awaiting" && e.Step?.Token == w1Start!.Step!.Token),
                "Expected w1 awaiting receipt at tick 7.");
            s.ReportRegionPresence(new("takeover-7", 7, "reg-mine", "guild", 0));
            s.ReportRegionPresence(new("takeover-7b", 7, "reg-mine", "hostile", 100));
            var adv8 = s.AdvanceRegions(new("adv-8", 8));
            Require(adv8.Transitions.Any(t => t.RegionId == "reg-mine" && t.NewControllerId == "hostile" && t.Tick == 8),
                "Expected reg-mine flip back to hostile at tick 8.");
            StepTo(s, 8, ref batch);
            Reject<ArgumentException>(() => s.RespondAutonomy(new("w1", w1Start!.Step!.Token, true)),
                "Regional control blocks");
            var declined = s.RespondAutonomy(new("w1", w1Start!.Step!.Token, false) { Disposition = "structural", ReasonCode = "denied" });
            Require(declined.Kind == "declined", $"Expected declined after hostile flip mid-action, got {declined.Kind}.");
        }

        // 2. Facility Gating + Sustained Activity "accessLost" + Discretionary Exclusion
        using (var s = EngineSession.Connect(
            Manifest("w-gate-fac", ["behavior"], ["opportunities", "actionOutcomes"]),
            Path.Combine(root, "gate-fac.sim")))
        {
            s.BindActor(new("hk-f1", "f1", "smith", Affiliations: ["guild"], Capabilities: ["witness"]));
            s.BindActor(new("hk-sus", "s1", "guard", Affiliations: ["guild"]));
            s.BindActor(new("hk-d1", "d1", "guest", Affiliations: ["guild"]));

            s.DefineNeed(new("focus", 100, 1, Weight: 3));
            s.DefineResource(new("tea", 50));
            s.DefineAction(new("sip", 1, "tea", 1, 1, [new("focus", 25)]) { Discretionary = true });
            s.SupplyTarget(new("bin-tea", "tea", 20, 1));

            s.SetupAutonomy(new([
                new("site-forge", [], []),
                new("site-lounge", [], ["bin-tea"])
            ], Retention: 50, Execution: "host"));

            s.DefineProcedure(new("smelt", 1, [
                new Operation("melt", "ore", "ingot", 2, Tool: "forge")
            ]));

            s.DefineRegion(new("r-fg", 0, "reg-forge", GateFacilities: true, AllowNeutralAccess: false,
                InitialControllerId: "hostile", InitialInfluence: 90, SiteIds: ["site-forge"]));
            s.DefineRegion(new("r-lg", 0, "reg-lounge", GateOperations: true, AllowNeutralAccess: false,
                InitialControllerId: "hostile", InitialInfluence: 90, SiteIds: ["site-lounge"]));

            s.AddNeed(new("f1", "focus", 90));
            s.EnrollActor(new("f1", "site-forge", Threshold: 50));

            s.AddNeed(new("d1", "focus", 90));
            s.EnrollActor(new("d1", "site-lounge", Threshold: 50));
            s.SetDiscretionaryPolicy(new("d1", 1, new DiscretionaryPolicy(Enabled: true, Cooldown: 1)));

            s.AddNeed(new("s1", "focus", 20));
            s.EnrollActor(new("s1", "site-forge", Threshold: 90));
            s.DefineSustainedActivity(new("sus-shift", 1, "site-forge", 1, 1, 10,
                [new("focus", 10)], CheckInterval: 1, StopThreshold: 95, SafeInterruptInterval: 1, Importance: 50));

            s.ReportFacility(new("f1", "site-forge", "guild-mgr", 1, 0, Access: true, Accepting: true, Tools: ["forge"]));
            s.OpenOrder(new("ord-1", "f1", "batch-1", 1, "ore", "smelt", 1, "ingot", "site-forge", "guild-mgr", 50));

            long batch = 0;
            // Tick 0: f1 & s1 blocked from facility (site-forge hostile) AND d1 blocked from discretionary tea (site-lounge hostile)!
            var ev0 = StepTo(s, 0, ref batch);
            Require(s.OrderStatus(new("ord-1")).Blocker == "access",
                $"Expected facility gating blocker 'access', got {s.OrderStatus(new("ord-1")).Blocker}.");
            Require(ev0.All(e => (e.ActorId != "f1" && e.ActorId != "d1" && e.ActorId != "s1") || e.Kind == "idle"),
                "Expected f1, s1, and d1 idle with gated facility and gated discretionary site.");

            // Flip reg-forge & reg-lounge -> guild at tick 2 -> s1 starts sustained, f1 starts operate, d1 sips tea!
            s.ReportRegionPresence(new("fg-g1", 1, "reg-forge", "guild", 100));
            s.ReportRegionPresence(new("lg-g1", 1, "reg-lounge", "guild", 100));
            var ev1 = StepTo(s, 1, ref batch);
            Require(ev1.All(e => (e.ActorId != "f1" && e.ActorId != "d1" && e.ActorId != "s1") || e.Kind == "idle"),
                "Expected f1, s1, and d1 still idle at tick 1 before ownership flips.");
            var advF2 = s.AdvanceRegions(new("fg-adv2", 2));
            Require(advF2.Transitions.Any(t => t.RegionId == "reg-forge" && t.NewControllerId == "guild") &&
                    advF2.Transitions.Any(t => t.RegionId == "reg-lounge" && t.NewControllerId == "guild"),
                "Expected reg-forge and reg-lounge controlled by guild at tick 2.");
            var ev2 = StepTo(s, 2, ref batch);
            var f1WorkStart = ev2.FirstOrDefault(e => e.ActorId == "f1" && e.Kind == "operate" && e.Step?.Work != null && e.Tick == 2);
            var s1Start = ev2.FirstOrDefault(e => e.ActorId == "s1" && e.Kind == "sustainedStart" && e.Tick == 2);
            var d1Start = ev2.FirstOrDefault(e => e.ActorId == "d1" && e.Step?.ActionId == "sip" && e.Tick == 2);
            Require(f1WorkStart != null && s1Start != null && d1Start != null,
                $"Expected f1 operate, s1 sustainedStart, and d1 discretionary sip at exact tick 2, saw {JsonSerializer.Serialize(ev2)}.");

            string occId = s.SustainedActivityStatus(new(ActorId: "s1")).Active.Single().OccurrenceId;
            var enterRes = s.ReportSustainedActivity(new("w-gate-fac", "ev-s1-in", "s1", occId, "sus-shift",
                "entered", 2, 0));
            Require(enterRes.Applied && enterRes.State == "occupied", "Expected s1 entered occupied.");

            // Advance to tick 3, then flip reg-forge to hostile by tick 4 ->
            // ReportSustainedActivity("occupied") returns endEarly/accessLost, and f1 awaiting receipt rejects success!
            s.AdvanceRegions(new("fg-adv3", 3));
            StepTo(s, 3, ref batch);
            s.SetRegionPolicy(new("fg-lock3", 3, "reg-forge", ClearAllowedAffiliations: true, GateFacilities: true));
            s.ReportRegionPresence(new("fg-h3", 3, "reg-forge", "guild", 0));
            s.ReportRegionPresence(new("fg-h3b", 3, "reg-forge", "hostile", 100));
            s.AdvanceRegions(new("fg-adv4", 4));
            var ev4 = StepTo(s, 4, ref batch);
            Require(ev4.Any(e => e.ActorId == "f1" && e.Kind == "awaiting" && e.Step?.Token == f1WorkStart!.Step!.Token),
                "Expected f1 awaiting at tick 4.");

            var occLost = s.ReportSustainedActivity(new("w-gate-fac", "ev-s1-occ", "s1", occId, "sus-shift",
                "occupied", 4, 2));
            Require(occLost.Applied && occLost.Decision == "endEarly" && occLost.Reason == "accessLost",
                $"Expected sustained accessLost when region flipped hostile, got {occLost}.");

            Reject<ArgumentException>(() => s.RespondAutonomy(new("f1", f1WorkStart!.Step!.Token, true)
                { Work = new("ord-1", "batch-1", 1, "ingot", "site-forge", "guild-mgr") }),
                "Changed permission");
        }
    }

    private static void CheckCrossModuleGatingContracts(string root)
    {
        // H1: Hazards.SafeShelterRoutes must respect RegionTransitBlocked (no shortcut through closed edge to known shelter)
        using (var s = EngineSession.Connect(
            Manifest("w-h1-shelter", ["behavior"], ["opportunities", "actionOutcomes"]),
            Path.Combine(root, "h1-shelter.sim")))
        {
            s.BindActor(new("hk-h1", "h1", "scout", Affiliations: ["guild"]));
            s.DefineNeed(new("energy", 100, 1, Weight: 3));
            s.DefineResource(new("ration", 50));
            s.DefineAction(new("eat", 1, "ration", 1, 1, [new("energy", 50)]));
            s.SupplyTarget(new("t-blk", "ration", 20, 1));

            s.SetupAutonomy(new([
                new("s-blk", ["s-mid"], ["t-blk"]) { Sheltered = true },
                new("s-mid", ["s-blk", "s-hub"], []),
                new("s-hub", ["s-mid", "s-alt"], []),
                new("s-alt", ["s-hub"], []) { Sheltered = true }
            ], Retention: 50, Execution: "sim"));

            s.DefineRegion(new("r-h1-blk", 0, "reg-blk", SiteIds: ["s-blk"]));
            s.DefineRegion(new("r-h1-mid", 0, "reg-mid", SiteIds: ["s-mid"]));
            s.DefineRegion(new("r-h1-hub", 0, "reg-hub", SiteIds: ["s-hub"]));
            s.DefineRegion(new("r-h1-open", 0, "reg-open", SiteIds: ["s-alt"]));
            s.DefineRegionEdge(new("e-h1-mb", 0, "e-mid-blk", "reg-mid", "reg-blk", Open: true, Bidirectional: true));
            s.DefineRegionEdge(new("e-h1-ha", 0, "e-hub-alt", "reg-hub", "reg-open", Open: false, Bidirectional: true, BlockadeReason: "sealed"));

            s.AddNeed(new("h1", "energy", 60));
            s.EnrollActor(new("h1", "s-hub", Threshold: 80));

            long batch = 0;
            StepTo(s, 5, ref batch);
            var h1Home = s.ReadAutonomy(new("h1")).Actor!;
            Require(h1Home.Place == "s-hub" && h1Home.Step == null &&
                    h1Home.Sightings.Any(si => si.SiteId == "s-blk" && si.Sheltered == true),
                $"Expected h1 idle at home s-hub after caching sheltered s-blk, got {JsonSerializer.Serialize(h1Home)}.");

            s.AdvanceRegions(new("adv-h1-5", 5));
            s.UpdateRegionEdge(new("open-h1-5", 5, "e-hub-alt", Open: true));
            s.UpdateRegionEdge(new("blk-h1-5", 5, "e-mid-blk", Open: false, BlockadeReason: "collapse"));
            s.ReportHazard(new("hz-storm", "global", 80, "storm", 5, 20L, 1L, "weather"));

            var ev5After = StepTo(s, 5, ref batch);
            var shelterWalk = ev5After.FirstOrDefault(e =>
                e.ActorId == "h1" && e.Step?.Purpose == "shelter" && e.Tick == 5);
            Require(shelterWalk != null && shelterWalk.Step!.Destination == "s-alt",
                $"Expected SafeShelterRoutes to bypass blocked e-mid-blk and route to s-alt, saw {JsonSerializer.Serialize(ev5After)}.");
            StepTo(s, 6, ref batch);
            Require(s.ReadAutonomy(new("h1")).Actor!.Place == "s-alt",
                "Expected h1 to reach legal open shelter s-alt at tick 6.");
        }

        // H2: BorrowedAssets.FindAssetReturn and SettleAsset must enforce RegionFacilityBlocked
        using (var s = EngineSession.Connect(
            Manifest("w-h2-asset", ["behavior"], ["opportunities", "actionOutcomes"]),
            Path.Combine(root, "h2-asset.sim")))
        {
            s.BindActor(new("hk-b1", "b1", "holder", Affiliations: ["guild"]));
            s.BindActor(new("hk-kp", "keeper", "custodian", Affiliations: ["guild"]));
            s.DefineNeed(new("energy", 100, 0));
            s.SetupAutonomy(new([new("site-depot", [], [])], Retention: 50, Execution: "host"));
            s.DefineRegion(new("r-dep", 0, "reg-depot", GateFacilities: true, AllowNeutralAccess: false,
                InitialControllerId: "guild", InitialInfluence: 90, SiteIds: ["site-depot"]));

            s.AddNeed(new("b1", "energy", 90));
            s.EnrollActor(new("b1", "site-depot", Threshold: 50));
            s.AddNeed(new("keeper", "energy", 90));
            s.EnrollActor(new("keeper", "site-depot", Threshold: 50));

            s.ReportFacility(new("b1", "site-depot", "mgr", 1, 0, Access: true, Accepting: true, Tools: []));
            s.BorrowAsset(new("ast-1", "instrument", "keeper", "keeper", "b1", "mgr", "tr-1", 0,
                "site-depot", "good", 1, [new("site-depot")], ["keeper"], Source: "mgr"));

            long batch = 0;
            StepTo(s, 0, ref batch);

            // Flip reg-depot to hostile at tick 1 -> AssetStatus blocker must be "access" despite fresh Access:true FacilityReport!
            s.ReportRegionPresence(new("h2-g0", 0, "reg-depot", "guild", 0));
            s.ReportRegionPresence(new("h2-h0", 0, "reg-depot", "hostile", 100));
            var adv1 = s.AdvanceRegions(new("h2-adv1", 1));
            Require(adv1.Transitions.Any(t => t.RegionId == "reg-depot" && t.NewControllerId == "hostile"),
                "Expected reg-depot hostile at tick 1.");

            var ev1 = StepTo(s, 1, ref batch);
            Require(ev1.All(e => e.ActorId != "b1" || e.Step?.Asset == null),
                "Expected b1 not to start asset return when reg-depot GateFacilities blocks access.");
            Require(s.AssetStatus(new(AssetId: "ast-1")).Assets.Single().Blocker == "access",
                $"Expected AssetStatus Blocker == 'access', got {s.AssetStatus(new(AssetId: "ast-1")).Assets.Single().Blocker}.");

            // Flip reg-depot back to guild at tick 2 -> b1 starts asset return at tick 2 (DueTick == 3)
            s.ReportRegionPresence(new("h2-h1", 1, "reg-depot", "hostile", 0));
            s.ReportRegionPresence(new("h2-g1", 1, "reg-depot", "guild", 100));
            var adv2 = s.AdvanceRegions(new("h2-adv2", 2));
            Require(adv2.Transitions.Any(t => t.RegionId == "reg-depot" && t.NewControllerId == "guild"),
                "Expected reg-depot guild at tick 2.");

            var ev2 = StepTo(s, 2, ref batch);
            var retStart = ev2.FirstOrDefault(e => e.ActorId == "b1" && e.Step?.Asset != null && e.Tick == 2);
            Require(retStart != null, $"Expected b1 asset return start at tick 2, saw {JsonSerializer.Serialize(ev2)}.");

            // Advance to tick 3 (awaiting) and flip reg-depot hostile mid-step -> SettleAsset MUST reject Success=true!
            var ev3 = StepTo(s, 3, ref batch);
            Require(ev3.Any(e => e.ActorId == "b1" && e.Kind == "awaiting" && e.Step?.Token == retStart!.Step!.Token),
                "Expected b1 awaiting asset return confirmation at tick 3.");
            s.ReportRegionPresence(new("h2-g2", 2, "reg-depot", "guild", 0));
            s.ReportRegionPresence(new("h2-h2", 2, "reg-depot", "hostile", 100));
            var adv3 = s.AdvanceRegions(new("h2-adv3", 3));
            Require(adv3.Transitions.Any(t => t.RegionId == "reg-depot" && t.NewControllerId == "hostile"),
                "Expected reg-depot hostile again at tick 3.");

            Reject<ArgumentException>(() => s.RespondAutonomy(new("b1", retStart!.Step!.Token, true)
            {
                Asset = new("ast-1", "b1", "keeper", "site-depot", "good", "mgr", 1)
            }), "Confirmed return");
        }

        // M1: StationaryCustody DepositOrder/PickupBlocker & ReusableCapacity.CapacityPermitted enforce RegionFacilityBlocked
        using (var s = EngineSession.Connect(
            Manifest("w-m1-custody", ["behavior"], ["opportunities", "actionOutcomes"]),
            Path.Combine(root, "m1-custody.sim")))
        {
            s.BindActor(new("hk-c1", "c1", "specialist", Affiliations: ["guild"]));
            s.DefineNeed(new("energy", 100, 0));
            s.SetupAutonomy(new([new("site-vault", [], [])], Retention: 50, Execution: "host"));
            s.DefineProcedure(new("cure", 1, [new Operation("bake", "raw", "cured", 2, Tool: "kiln")]));
            s.DefineRegion(new("r-vlt", 0, "reg-vault", GateFacilities: true, AllowNeutralAccess: false,
                InitialControllerId: "hostile", InitialInfluence: 90, SiteIds: ["site-vault"]));

            s.AddNeed(new("c1", "energy", 90));
            s.EnrollActor(new("c1", "site-vault", Threshold: 50));
            s.ReportFacility(new("c1", "site-vault", "mgr", 1, 0, Access: true, Accepting: true, Tools: ["press"]));
            s.ReportCapacity(new("site-vault", "rack-1", "mgr", 1, 0, Slots: 2, Access: true, Scope: "custody"));
            s.OpenOrder(new("ord-c1", "c1", "lot-1", 1, "raw", "cure", 1, "cured", "site-vault", "mgr", 50));

            Reject<ArgumentException>(() => s.DepositOrder(new("ord-c1", "c1", "lot-1", 1, "raw", "site-vault", "mgr", 0, 1, 0, 0, 1)
            {
                CapacityId = "rack-1",
                CapacitySlots = 1
            }), "Unconfirmed deposit");

            s.ReportRegionPresence(new("m1-h0", 0, "reg-vault", "hostile", 0));
            s.ReportRegionPresence(new("m1-g0", 0, "reg-vault", "guild", 100));
            var adv1 = s.AdvanceRegions(new("m1-adv1", 1));
            Require(adv1.Transitions.Any(t => t.RegionId == "reg-vault" && t.NewControllerId == "guild"),
                "Expected reg-vault controlled by guild at tick 1.");

            long batch = 0;
            StepTo(s, 1, ref batch);
            Require(s.DepositOrder(new("ord-c1", "c1", "lot-1", 1, "raw", "site-vault", "mgr", 0, 1, 1, 1, 1)
            {
                CapacityId = "rack-1",
                CapacitySlots = 1
            }), "Expected DepositOrder to succeed when reg-vault allows guild.");
            Require(s.ReportPickup(new("ord-c1", "c1", "lot-1", 1, "raw", "site-vault", "mgr", 0, 1, 1, 1, 1, "ready")),
                "Expected ReportPickup ready at tick 1.");

            s.ReportRegionPresence(new("m1-g1", 1, "reg-vault", "guild", 0));
            s.ReportRegionPresence(new("m1-h1", 1, "reg-vault", "hostile", 100));
            var adv2 = s.AdvanceRegions(new("m1-adv2", 2));
            Require(adv2.Transitions.Any(t => t.RegionId == "reg-vault" && t.NewControllerId == "hostile"),
                "Expected reg-vault hostile again at tick 2.");

            var ev2 = StepTo(s, 2, ref batch);
            Require(s.OrderStatus(new("ord-c1")).Blocker == "access",
                $"Expected PickupBlocker == 'access', got {s.OrderStatus(new("ord-c1")).Blocker}.");
            Require(ev2.All(e => e.ActorId != "c1" || e.Step?.Work == null),
                "Expected c1 not to collect from GateFacilities-blocked site-vault.");
        }

        // M2: Directions.AccessDenied must enforce RegionOperationBlocked on future commitment leads
        using (var s = EngineSession.Connect(
            Manifest("w-m2-dir", ["behavior"], ["opportunities", "actionOutcomes"]),
            Path.Combine(root, "m2-dir.sim")))
        {
            s.BindActor(new("hk-dr1", "dr1", "agent", Affiliations: ["guild"]));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("supply", 20));
            s.DefineAction(new("task-a", 1, "supply", 1, 2, [new("energy", 10)]));
            s.SupplyTarget(new("bin-goal", "supply", 10, 1));
            s.SetupAutonomy(new([
                new("site-base", ["site-tgt"], []),
                new("site-tgt", ["site-base"], ["bin-goal"])
            ], Retention: 50, Execution: "host"));
            s.DefineRegion(new("r-tgt", 0, "reg-tgt", GateOperations: true, GateTransit: false, AllowNeutralAccess: false,
                InitialControllerId: "hostile", InitialInfluence: 90, SiteIds: ["site-tgt"]));

            s.AddNeed(new("dr1", "energy", 95));
            s.EnrollActor(new("dr1", "site-base", Threshold: 50));
            s.SetCommitment(new("dr1", "duty-1", "mgr", 1, "task-a", Start: 5, End: 12, Importance: 60, TargetId: "bin-goal"));
            s.ReportDirection(new("dr1", "duty-1", 1, 1, 0, 12, "site-tgt", "bin-goal", "mgr", "reported"));

            long batch = 0;
            StepTo(s, 0, ref batch);
            var drActor = s.ReadAutonomy(new("dr1")).Actor!;
            Require(drActor.Step == null && drActor.Choice?.Reason == "leadUnavailable",
                $"Expected Direction leadUnavailable when destination is GateOperations-blocked, got {JsonSerializer.Serialize(drActor)}.");
        }

        // M3 (Host): DiscretionaryStatus must report HostInterruptSuggested & PreemptReason="policy" on GateOperations denial
        using (var s = EngineSession.Connect(
            Manifest("w-m3-host", ["behavior"], ["opportunities", "actionOutcomes"]),
            Path.Combine(root, "m3-host.sim")))
        {
            s.BindActor(new("hk-d1", "d1", "guest", Affiliations: ["guild"]));
            s.DefineNeed(new("focus", 100, 1, Weight: 3));
            s.DefineResource(new("tea", 50));
            s.DefineAction(new("sip", 1, "tea", 4, 4, [new("focus", 24)]) { Discretionary = true, Divisible = true });
            s.SupplyTarget(new("bin-lounge", "tea", 20, 1));
            s.SetupAutonomy(new([new("site-lounge", [], ["bin-lounge"])], Retention: 50, Execution: "host"));
            s.DefineRegion(new("r-lng", 0, "reg-lounge", GateOperations: true, AllowNeutralAccess: false,
                InitialControllerId: "guild", InitialInfluence: 90, SiteIds: ["site-lounge"]));

            s.AddNeed(new("d1", "focus", 90));
            s.EnrollActor(new("d1", "site-lounge", Threshold: 50));
            s.SetDiscretionaryPolicy(new("d1", 1, new DiscretionaryPolicy(Enabled: true, Cooldown: 1)));

            long batch = 0;
            var ev0 = StepTo(s, 0, ref batch);
            Require(ev0.Any(e => e.ActorId == "d1" && e.Step?.ActionId == "sip" && e.Step.DueTick == 4),
                "Expected host d1 to start divisible discretionary sip at tick 0.");

            s.ReportRegionPresence(new("m3h-g0", 0, "reg-lounge", "guild", 0));
            s.ReportRegionPresence(new("m3h-h0", 0, "reg-lounge", "hostile", 100));
            s.AdvanceRegions(new("m3h-adv1", 1));
            StepTo(s, 1, ref batch);

            var status = s.DiscretionaryStatus(new("d1")).Actors.Single();
            Require(status.HostInterruptSuggested && status.PreemptReason == "policy",
                $"Expected HostInterruptSuggested=true and PreemptReason='policy', got {JsonSerializer.Serialize(status)}.");
        }

        // M3 (Sim): same-tick SetRegionPolicy preempts at elapsed>=1 via GetPreemptionReason, and BindActor preempts via OnActorIdentityChanged
        using (var s = EngineSession.Connect(
            Manifest("w-m3-sim", ["behavior"], ["opportunities", "actionOutcomes"]),
            Path.Combine(root, "m3-sim.sim")))
        {
            s.BindActor(new("hk-d2", "d2", "guest", Affiliations: ["guild"]));
            s.BindActor(new("hk-d3", "d3", "guest", Affiliations: ["guild"]));
            s.DefineNeed(new("focus", 100, 1, Weight: 3));
            s.DefineResource(new("tea", 50));
            s.DefineAction(new("sip", 1, "tea", 4, 4, [new("focus", 24)]) { Discretionary = true, Divisible = true });
            s.SupplyTarget(new("bin-lounge", "tea", 20, 1));
            s.SupplyTarget(new("bin-club", "tea", 20, 1));
            s.SetupAutonomy(new([
                new("site-lounge", [], ["bin-lounge"]),
                new("site-club", [], ["bin-club"])
            ], Retention: 50, Execution: "sim"));
            s.DefineRegion(new("r-lng", 0, "reg-lounge", GateOperations: true, AllowNeutralAccess: false,
                InitialControllerId: "guild", InitialInfluence: 90, SiteIds: ["site-lounge"]));
            s.DefineRegion(new("r-clb", 0, "reg-club", GateOperations: false, SiteIds: ["site-club"]));

            s.AddNeed(new("d2", "focus", 90));
            s.EnrollActor(new("d2", "site-lounge", Threshold: 50));
            s.SetDiscretionaryPolicy(new("d2", 1, new DiscretionaryPolicy(Enabled: true, Cooldown: 1)));

            s.AddNeed(new("d3", "focus", 90));
            s.EnrollActor(new("d3", "site-club", Threshold: 50));
            s.SetDiscretionaryPolicy(new("d3", 1, new DiscretionaryPolicy(Enabled: true, Cooldown: 1)));

            long batch = 0;
            var ev0 = StepTo(s, 0, ref batch);
            Require(ev0.Any(e => e.ActorId == "d2" && e.Step?.ActionId == "sip") &&
                    ev0.Any(e => e.ActorId == "d3" && e.Step?.ActionId == "sip"),
                "Expected sim d2 and d3 to start divisible discretionary sip at tick 0.");

            // Same-tick policy block on reg-club -> cannot interrupt at elapsed=0, MUST preempt at tick 1 via GetPreemptionReason!
            s.SetRegionPolicy(new("pol-club-0", 0, "reg-club", GateOperations: true, AllowNeutralAccess: false));

            StepTo(s, 1, ref batch);
            var d3Actor = s.ReadAutonomy(new("d3")).Actor!;
            var d3Disc = s.DiscretionaryStatus(new("d3")).Actors.Single();
            Require(d3Actor.Step == null && d3Disc.LastPreemptReason == "policy",
                $"Expected d3 preempted at tick 1 with 'policy', got step={d3Actor.Step?.ActionId}, reason={d3Disc.LastPreemptReason}.");
            Require(s.ReadAutonomy(new("d2")).Actor!.Step?.ActionId == "sip",
                "Expected d2 still running sip at tick 1 prior to affiliation change.");

            // Affiliation change on BindActor at tick 1 (elapsed==1) must preempt d2 immediately with 'policy'!
            s.BindActor(new("hk-d2", "d2", "guest", Affiliations: ["outsider"], ExpectedRevision: 1));
            var d2Actor = s.ReadAutonomy(new("d2")).Actor!;
            var d2Disc = s.DiscretionaryStatus(new("d2")).Actors.Single();
            Require(d2Actor.Step == null && d2Disc.LastPreemptReason == "policy",
                $"Expected d2 preempted immediately on BindActor affiliation flip with 'policy', got step={d2Actor.Step?.ActionId}, reason={d2Disc.LastPreemptReason}.");
        }
    }

    private static string RecomputeRegionDigestWithNulls(JsonObject regObj)
    {
        // Match SpatialRegions DigestJson (Web defaults without WhenWritingNull) over anonymous payload:
        // { tick, transitionSeq, regs, edgeList, recents, evs }
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var regs = new JsonArray();
        foreach (var node in regObj["regions"]!.AsArray())
        {
            var r = node!.AsObject();
            regs.Add(new JsonObject
            {
                ["regionId"] = r["regionId"]!.DeepClone(),
                ["weight"] = r["weight"]!.DeepClone(),
                ["state"] = r["state"]!.DeepClone(),
                ["lastStateChangeTick"] = r["lastStateChangeTick"]!.DeepClone(),
                ["maxInfluence"] = r["maxInfluence"]!.DeepClone(),
                ["captureThreshold"] = r["captureThreshold"]!.DeepClone(),
                ["holdThreshold"] = r["holdThreshold"]!.DeepClone(),
                ["contestThreshold"] = r["contestThreshold"]!.DeepClone(),
                ["decayPerTick"] = r["decayPerTick"]!.DeepClone(),
                ["spilloverBps"] = r["spilloverBps"]!.DeepClone(),
                ["gateOperations"] = r["gateOperations"]!.DeepClone(),
                ["gateFacilities"] = r["gateFacilities"]!.DeepClone(),
                ["gateTransit"] = r["gateTransit"]!.DeepClone(),
                ["allowNeutralAccess"] = r["allowNeutralAccess"]!.DeepClone(),
                ["allowContestedAccess"] = r["allowContestedAccess"]!.DeepClone(),
                ["allowedAffiliations"] = r["allowedAffiliations"]!.DeepClone(),
                ["siteIds"] = r["siteIds"]!.DeepClone(),
                ["tags"] = r["tags"]!.DeepClone(),
                ["presence"] = r["presence"]!.DeepClone(),
                ["influences"] = r["influences"]!.DeepClone(),
                ["controllerId"] = r.TryGetPropertyValue("controllerId", out var c) ? c?.DeepClone() : null,
                ["lastControllerId"] = r.TryGetPropertyValue("lastControllerId", out var lc) ? lc?.DeepClone() : null,
            });
        }
        var edgeList = new JsonArray();
        foreach (var node in regObj["edges"]!.AsArray())
        {
            var e = node!.AsObject();
            edgeList.Add(new JsonObject
            {
                ["edgeId"] = e["edgeId"]!.DeepClone(),
                ["fromRegionId"] = e["fromRegionId"]!.DeepClone(),
                ["toRegionId"] = e["toRegionId"]!.DeepClone(),
                ["cost"] = e["cost"]!.DeepClone(),
                ["open"] = e["open"]!.DeepClone(),
                ["bidirectional"] = e["bidirectional"]!.DeepClone(),
                ["updatedTick"] = e["updatedTick"]!.DeepClone(),
                ["tags"] = e["tags"]!.DeepClone(),
                ["spilloverBps"] = e.TryGetPropertyValue("spilloverBps", out var sb) ? sb?.DeepClone() : null,
                ["blockadeReason"] = e.TryGetPropertyValue("blockadeReason", out var br) ? br?.DeepClone() : null,
            });
        }
        var recents = new JsonArray();
        foreach (var node in regObj["recentTransitions"]!.AsArray())
        {
            var t = node!.AsObject();
            recents.Add(new JsonObject
            {
                ["sequence"] = t["sequence"]!.DeepClone(),
                ["tick"] = t["tick"]!.DeepClone(),
                ["regionId"] = t["regionId"]!.DeepClone(),
                ["previousState"] = t["previousState"]!.DeepClone(),
                ["newState"] = t["newState"]!.DeepClone(),
                ["trigger"] = t["trigger"]!.DeepClone(),
                ["previousControllerId"] = t.TryGetPropertyValue("previousControllerId", out var pc) ? pc?.DeepClone() : null,
                ["newControllerId"] = t.TryGetPropertyValue("newControllerId", out var nc) ? nc?.DeepClone() : null,
            });
        }
        var evs = new JsonArray();
        foreach (var node in regObj["events"]!.AsArray())
        {
            var ev = node!.AsObject();
            evs.Add(new JsonObject
            {
                ["eventId"] = ev["eventId"]!.DeepClone(),
                ["tick"] = ev["tick"]!.DeepClone(),
                ["kind"] = ev["kind"]!.DeepClone(),
                ["requestHash"] = ev["requestHash"]!.DeepClone(),
                ["advanceResult"] = ev.TryGetPropertyValue("advanceResult", out var ar) ? ar?.DeepClone() : null,
            });
        }
        var envelope = new JsonObject
        {
            ["tick"] = regObj["tick"]!.DeepClone(),
            ["transitionSeq"] = regObj["transitionSequence"]!.DeepClone(),
            ["regs"] = regs,
            ["edgeList"] = edgeList,
            ["recents"] = recents,
            ["evs"] = evs,
        };
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(envelope, opts)));
    }

    private static void CheckDeltasForksParkingAtomicAndTamper(string root)
    {
        string slot = Path.Combine(root, "reg-dfp.sim");
        var m = Manifest("w-dfp", ["behavior"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(m, slot))
        {
            s.BeginDeltaFeed(new(Categories: ["regions"]));
            s.BindActor(new("hk-a", "a1", "actor", Affiliations: ["alpha"]));
            s.DefineRegion(new("df-1", 0, "reg-1", GateOperations: true, SiteIds: ["s1"]));
            s.DefineRegion(new("df-2", 0, "reg-2", InitialControllerId: "beta", InitialInfluence: 85));
            s.DefineRegionEdge(new("df-e1", 0, "e12", "reg-1", "reg-2", Bidirectional: true));

            // Fork isolation (writable fork + read-only fork enforcement)
            using (var fk = s.Fork(new(MaxOperations: 8, MaxTickAdvance: 50, ReadOnly: false)))
            {
                var fkRes = fk.AdvanceRegions(new("fk-adv", 5));
                Require(fkRes.Applied && fkRes.Tick == 5, "Fork advance should run.");
                Require(s.RegionStatus().Tick == 0, "Fork mutation leaked into parent session.");
            }
            using (var roFk = s.Fork(new(ReadOnly: true)))
            {
                Reject<InvalidOperationException>(() => roFk.AdvanceRegions(new("ro-adv", 1)), "read-only");
            }

            // Atomic validation: failed ops at future tick 40 MUST NOT advance Tick from 0!
            Reject<ArgumentException>(() => s.ReportRegionPresence(new("bad-pres", 40, "reg-1", "alpha", -5)));
            Reject<ArgumentException>(() => s.DefineRegion(new("bad-reg", 40, "reg-bad", SiteIds: ["s1"])));
            Reject<ArgumentException>(() => s.BindRegionSite(new("bad-bind", 40, "reg-2", "s1", "bind")));
            Reject<ArgumentException>(() => s.SetRegionPolicy(new("bad-pol", 40, "reg-1", CaptureThreshold: 20, HoldThreshold: 50)));
            Require(s.RegionStatus().Tick == 0, "Failed future-tick call mutated region clock!");

            // Replay conflict vs identical retry
            Require(!s.DefineRegion(new("df-1", 0, "reg-1", GateOperations: true, SiteIds: ["s1"])), "Identical retry should return false.");
            Reject<ArgumentException>(() => s.DefineRegion(new("df-1", 0, "reg-1", GateOperations: false, SiteIds: ["s1"])),
                "Conflicting");

            // Trigger control flip & check deltas
            s.ReportRegionPresence(new("pr-1", 1, "reg-1", "alpha", 80));
            var adv2 = s.AdvanceRegions(new("adv-2", 2));
            Require(adv2.Transitions.Any(t => t.RegionId == "reg-1" && t.NewState == "controlled"),
                "Expected reg-1 controlled at tick 2.");

            var deltas = s.PollDeltas(new(Categories: ["regions"]));
            Require(deltas.Entries.Any(d => d.Kind == "defineRegion") &&
                    deltas.Entries.Any(d => d.Kind == "regionControlled" && d.SubjectId == "reg-1" && d.ActorId == "alpha"),
                "Missing expected regions DeltaFeed entries.");

            // Park regions via Configure & save
            s.Configure(new(1, "w-dfp", ["actorIds"], ["identity"]));
            s.Save();
        }

        // Tamper checks while regions is parked in enable:["identity"]
        var parkedMf = new HostManifest(1, "w-dfp", ["actorIds"], ["identity"]);
        TamperAndExpectReject(parkedMf, slot, r =>
        {
            r["regions"]!["tick"] = 999;
        });
        TamperAndExpectReject(parkedMf, slot, r =>
        {
            var rNode = r["regions"]!["regions"]![0]!.AsObject();
            rNode["state"] = "neutral";
            rNode["controllerId"] = null;
        });

        // Reconnect and re-enable regions -> full history preserved + clean tamper checks on plain & br2
        using (var s = EngineSession.Connect(m, slot))
        {
            var st = s.RegionStatus(new(IncludeHistory: true));
            Require(st.Tick == 2 && st.Regions.Length == 2 &&
                    st.Regions.Single(r => r.RegionId == "reg-1").State == "controlled" &&
                    st.RecentTransitions!.Length >= 2,
                "Re-enabling parked regions lost state.");
            s.BindRegionSite(new("unbind-s1", 2, "reg-1", "s1", "unbind"));
            s.BindRegionSite(new("bind-s1", 2, "reg-2", "s1", "bind"));
            s.Save();
        }

        // Structural post-digest tamper test (with valid recomputed regions.digest -> hysteresis check must reject!)
        string structSlot = Path.Combine(root, "reg-tamper-struct.sim");
        var structMf = Manifest("w-struct");
        using (var s = EngineSession.Connect(structMf, structSlot))
        {
            s.DefineRegion(new("s1", 0, "r-x", InitialControllerId: "a", InitialInfluence: 85, SiteIds: ["sx"]));
            s.Save();
        }
        TamperAndExpectReject(structMf, structSlot, r =>
        {
            var regRoot = r["regions"]!.AsObject();
            var rx = regRoot["regions"]![0]!.AsObject();
            rx["state"] = "neutral";
            rx.Remove("controllerId");
            regRoot["digest"] = RecomputeRegionDigestWithNulls(regRoot);
        });

        // Verify br2 tamper rejection on active regions and unsorted region rejection on plain
        string br2Slot = Path.Combine(root, "reg-tamper-br2.sim");
        var br2Mf = Manifest("w-br2-t", encoding: "br2");
        using (var s = EngineSession.Connect(br2Mf, br2Slot))
        {
            s.DefineRegion(new("t1", 0, "r-x", InitialControllerId: "a", InitialInfluence: 80, SiteIds: ["sx"]));
            s.DefineRegion(new("t2", 0, "r-y", SiteIds: ["sy"]));
            s.Save();
        }
        TamperAndExpectReject(br2Mf, br2Slot, r =>
        {
            var regRoot = r["regions"]!.AsObject();
            var ry = regRoot["regions"]![1]!.AsObject();
            ry["siteIds"] = new JsonArray("sx");
            regRoot["digest"] = RecomputeRegionDigestWithNulls(regRoot);
        });
        TamperAndExpectReject(Manifest("w-inv-plain"), Path.Combine(root, "reg-sparse-plain.sim"), r =>
        {
            var arr = r["regions"]!["regions"]!.AsArray();
            var tmp = arr[0]!.DeepClone();
            arr[0] = arr[1]!.DeepClone();
            arr[1] = tmp;
        });
    }
}
