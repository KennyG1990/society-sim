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

internal static class PersistentWorldResilience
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

    private static List<LifeEvent> AdvanceToTick(EngineSession s, long until, ref long batch, string? sessionId = null, int budget = 256)
    {
        var all = new List<LifeEvent>();
        for (int guard = 0; guard < 128; guard++)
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
        string json = ExtractJsonPayload(sourcePath);
        var root = JsonNode.Parse(json)!.AsObject();
        mutate(root);
        byte[] plain = Encoding.UTF8.GetBytes(root.ToJsonString());
        byte[] payload;
        string header;
        if (encoding == "br2")
        {
            using var ms = new MemoryStream();
            using (var br = new BrotliStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                br.Write(plain);
            payload = ms.ToArray();
            header = "SocietySim.Host/E\n";
        }
        else
        {
            payload = plain;
            header = "SocietySim.Host/1\n";
        }
        byte[] hash = SHA256.HashData(payload);
        using var fs = File.Create(path);
        fs.Write(Encoding.UTF8.GetBytes(header));
        fs.Write(hash);
        fs.Write(payload);
    }

    public static void Check(string root)
    {
        CheckCapabilitiesAndOptOutParity(root);
        CheckMultiHopExplorationFix(root);
        CheckSustainedEventCompaction(root);
        CheckExecutionPreemption(root);
        CheckTargetReplenishment(root);
        Console.WriteLine("PASS: PersistentWorldResilience (#284/#285/#287/#288) all 5 contract suites verified.");
    }

    private static void CheckCapabilitiesAndOptOutParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps["sustainedEventCompaction"] == new CapabilityInfo("behavior", 1), "Missing sustainedEventCompaction.");
        Require(caps["executionPreemption"] == new CapabilityInfo("behavior", 1), "Missing executionPreemption.");
        Require(caps["targetReplenishment"] == new CapabilityInfo("behavior", 1), "Missing targetReplenishment.");
        Require(caps["runtimeLongevity"] == new CapabilityInfo("behavior", 1), "runtimeLongevity must stay v1.");

        var behSpec = ModuleCatalog.Describe().Single(m => m.Id == "behavior");
        Require(behSpec.SustainedEventCompactionVersion == 1 &&
                behSpec.ExecutionPreemptionVersion == 1 &&
                behSpec.TargetReplenishmentVersion == 1 &&
                behSpec.Operations.Contains("preemptExecution") &&
                behSpec.Operations.Contains("setTargetReplenishment"),
            "Catalog behavior metadata incomplete.");

        var badComp = ModuleCatalog.Check(new HostManifest(1, "bad-c", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy { RetainSustainedEvents = 32769 }
        });
        Require(!badComp.Ready && badComp.Problems.Any(p => p.Code == "invalidCompaction"), "Expected > 32768 rejection.");

        var negComp = ModuleCatalog.Check(new HostManifest(1, "neg-c", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy { RetainSustainedEvents = -1 }
        });
        Require(!negComp.Ready && negComp.Problems.Any(p => p.Code == "invalidCompaction"), "Expected -1 rejection.");

        // Opt-out checkpoint parity: plain & br2 omit all new fields cleanly
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"optout-{tag}.sim");
            var cfg = new HostManifest(1, "opt-pw", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
            {
                CheckpointEncoding = enc
            };
            using (var s = EngineSession.Connect(cfg, slot))
            {
                s.BindActor(new("hk-a", "a", "worker"));
                s.DefineNeed(new("energy", 100, 1, Weight: 2));
                s.DefineResource(new("ration", 10));
                s.DefineAction(new("eat", 1, "ration", 1, 2, [new("energy", 40)]));
                s.SupplyTarget(new("bin-1", "ration", 10, 1));
                s.SetupAutonomy(new([new("hub", [], ["bin-1"])], Execution: "mixed"));
                s.AddNeed(new("a", "energy", 50));
                s.EnrollActor(new("a", "hub", Threshold: 80));
                string sid = s.ReadExecution(new()).SessionId;
                long batch = 0;
                AdvanceToTick(s, 5, ref batch, sid);
                s.Save();
            }
            string json = ExtractJsonPayload(slot);
            Require(!json.Contains("\"replenishment\"", StringComparison.Ordinal) &&
                    !json.Contains("\"lastReplenishmentChange\"", StringComparison.Ordinal) &&
                    !json.Contains("\"executionPreemptions\"", StringComparison.Ordinal) &&
                    !json.Contains("\"regenUnits\"", StringComparison.Ordinal),
                $"Opt-out {tag} checkpoint leaked Sprint D JSON fields.");
        }
    }

    private static void CheckMultiHopExplorationFix(string root)
    {
        var baseCfg = new HostManifest(1, "exp-fix", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2"
        };

        // 1. Exact #284 4-site 16-actor x 1000-tick reproduction with Retention=100 -> 0 hydration starvation!
        using (var s = EngineSession.Connect(baseCfg, Path.Combine(root, "exp-16x1000.sim")))
        {
            s.DefineNeed(new("satiety", 100, 1, Weight: 1));
            s.DefineNeed(new("hydration", 100, 1, Weight: 2));
            s.DefineNeed(new("rest", 100, 1, Weight: 1));
            s.DefineResource(new("r-nap", 1000));
            s.DefineResource(new("r-browse", 1000));
            s.DefineResource(new("r-water", 1000));
            s.DefineAction(new("nap", 1, "r-nap", 1, 2, [new("rest", 40)]));
            s.DefineAction(new("forage", 1, "r-browse", 1, 2, [new("satiety", 45), new("rest", -8)]));
            s.DefineAction(new("drink", 1, "r-water", 1, 2, [new("hydration", 45), new("rest", -4)]));

            s.SupplyTarget(new("tgt-den-0", "r-nap", 500, 1) { RegenUnits = 40, RegenIntervalTicks = 5, RegenCap = 1000 });
            s.SupplyTarget(new("tgt-browse-0", "r-browse", 500, 1) { RegenUnits = 40, RegenIntervalTicks = 5, RegenCap = 1000 });
            s.SupplyTarget(new("tgt-browse-1", "r-browse", 500, 1) { RegenUnits = 40, RegenIntervalTicks = 5, RegenCap = 1000 });
            s.SupplyTarget(new("tgt-water-0", "r-water", 500, 1) { RegenUnits = 40, RegenIntervalTicks = 5, RegenCap = 1000 });

            s.SetupAutonomy(new([
                new("site-den-0", ["site-forage-0", "site-roam-0"], ["tgt-den-0"]) { Sheltered = true },
                new("site-forage-0", ["site-den-0", "site-water-0", "site-roam-0"], ["tgt-browse-0"]),
                new("site-water-0", ["site-forage-0", "site-roam-0"], ["tgt-water-0"]),
                new("site-roam-0", ["site-den-0", "site-forage-0", "site-water-0"], ["tgt-browse-1"])
            ], Retention: 100) { AttributeCauses = true });

            for (int i = 0; i < 16; i++)
            {
                string aid = $"actor-{i:D2}";
                s.BindActor(new($"hk-{aid}", aid, "forager"));
                s.AddNeed(new(aid, "satiety", 80));
                s.AddNeed(new(aid, "hydration", 80));
                s.AddNeed(new(aid, "rest", 90));
                s.EnrollActor(new(aid, "site-den-0", Threshold: 75));
            }

            long batch = 0;
            AdvanceToTick(s, 500, ref batch, budget: 512);
            int starvedAt500 = Enumerable.Range(0, 16)
                .Count(i => s.TryGetNeedLevel($"actor-{i:D2}", "hydration", out int h) && h == 0);
            Require(starvedAt500 == 0, $"Expected 0 actors starved for hydration at tick 500, saw {starvedAt500}.");

            AdvanceToTick(s, 1000, ref batch, budget: 512);
            int starvedAt1000 = Enumerable.Range(0, 16)
                .Count(i => s.TryGetNeedLevel($"actor-{i:D2}", "hydration", out int h) && h == 0);
            Require(starvedAt1000 == 0, $"Expected 0 actors starved for hydration at tick 1000, saw {starvedAt1000}.");
        }

        // 2. 4-hop exploration + explore/need attribution + negative controls
        var attrCfg = new HostManifest(1, "exp-chain", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            RequiresCapabilities = new Dictionary<string, int> { ["stepAttribution"] = 1 }
        };
        using (var s = EngineSession.Connect(attrCfg, Path.Combine(root, "exp-chain.sim")))
        {
            s.BindActor(new("hk-c1", "c1", "worker"));
            s.BindActor(new("hk-neg", "neg", "worker"));
            s.BindActor(new("hk-urg", "urg", "worker"));
            s.DefineNeed(new("rest", 100, 1, Weight: 1));
            s.DefineNeed(new("hydration", 100, 1, Weight: 2));
            s.DefineNeed(new("unrestorable", 100, 0, Weight: 5));
            s.DefineResource(new("r-nap", 100));
            s.DefineResource(new("r-water", 100));
            s.DefineAction(new("nap", 1, "r-nap", 1, 1, [new("rest", 40)]));
            s.DefineAction(new("drink", 1, "r-water", 1, 1, [new("hydration", 60)]));
            s.DefineAction(new("hobby", 1, "r-nap", 1, 1, [new("unrestorable", 20)]) { Discretionary = true });
            s.SupplyTarget(new("bin-nap", "r-nap", 50, 1));
            s.SupplyTarget(new("bin-water", "r-water", 50, 1));

            s.SetupAutonomy(new([
                new("s0", ["s1"], ["bin-nap"]),
                new("s1", ["s0", "s2"], []),
                new("s2", ["s1", "s3"], []),
                new("s3", ["s2", "s4"], []),
                new("s4", ["s3"], ["bin-water"])
            ], Retention: 100, Execution: "host") { AttributeCauses = true });

            // c1 at s0: rest=85 (trivial known nap available!), hydration=10 (uncovered) -> must explore instead of nap!
            s.AddNeed(new("c1", "rest", 85));
            s.AddNeed(new("c1", "hydration", 10));
            s.EnrollActor(new("c1", "s0", Threshold: 90));

            // neg at s0: rest=60 (known nap), unrestorable=0 (only discretionary hobby exists -> NOT defined relief) -> must nap, NOT explore!
            s.AddNeed(new("neg", "rest", 60));
            s.AddNeed(new("neg", "unrestorable", 0));
            s.EnrollActor(new("neg", "s0", Threshold: 90));

            // urg at s0: rest=5 (weight 1 -> missing=95, utility ~9000), hydration=70 (weight 2 -> uncovered score 1799) -> nap FIRST!
            s.AddNeed(new("urg", "rest", 5));
            s.AddNeed(new("urg", "hydration", 70));
            s.EnrollActor(new("urg", "s0", Threshold: 90));

            var ev0 = s.AdvanceAutonomy(new(0, 16, 1)).Events.ToDictionary(e => e.ActorId, e => e.Step!);
            Require(ev0["c1"].Purpose == "explore" && ev0["c1"].Destination == "s1", $"Expected c1 explore -> s1, got {ev0["c1"]}");
            Require(ev0["c1"].Attribution is { PrimaryKind: "explore" } attrC1 &&
                    attrC1.Causes.Any(c => c is { Kind: "need", ReferenceId: "hydration" }),
                $"Expected explore + need(hydration) attribution on c1, got {ev0["c1"].Attribution}");

            Require(ev0["neg"].ActionId == "nap", $"Un-restorable need must not trigger exploration; got {ev0["neg"]}");
            Require(ev0["urg"].ActionId == "nap", $"Urgent known rest=5 must beat mild uncovered hydration=70; got {ev0["urg"]}");

            // Walk c1 step-by-step across s1 -> s2 -> s3 -> s4 in host mode and drink
            long batch = 1;
            var s0Step = ev0["c1"];
            for (int hop = 1; hop <= 4; hop++)
            {
                if (hop > 1)
                {
                    var nextEv = AdvanceToTick(s, hop - 1, ref batch).First(e => e.ActorId == "c1" && e.Kind != "awaiting" && e.Step != null);
                    s0Step = nextEv.Step!;
                    Require(s0Step.ActionId == null, $"Expected walk hop {hop}, got {s0Step}");
                }
                AdvanceToTick(s, hop, ref batch);
                s.RespondAutonomy(new("c1", s0Step.Token, true));
            }
            var drinkEv = AdvanceToTick(s, 4, ref batch).First(e => e.ActorId == "c1" && e.Step?.ActionId == "drink");
            AdvanceToTick(s, 5, ref batch);
            s.RespondAutonomy(new("c1", drinkEv.Step!.Token, true));
            Require(s.TryGetNeedLevel("c1", "hydration", out int c1Hyd) && c1Hyd > 50, $"Expected c1 to drink at s4, hyd={c1Hyd}");
        }

        // 3. Sustained activity competitor preempted by urgent uncovered exploration
        using (var s = EngineSession.Connect(baseCfg, Path.Combine(root, "exp-sus.sim")))
        {
            s.BindActor(new("hk-sa", "sa", "worker"));
            s.DefineNeed(new("satiety", 100, 0, Weight: 1));
            s.DefineNeed(new("hydration", 100, 0, Weight: 2));
            s.DefineResource(new("r-water", 20));
            s.DefineAction(new("drink", 1, "r-water", 1, 1, [new("hydration", 50)]));
            s.SupplyTarget(new("bin-water", "r-water", 10, 1));
            s.SetupAutonomy(new([
                new("s0", ["s1"], []),
                new("s1", ["s0"], ["bin-water"])
            ], Retention: 100));
            s.DefineSustainedActivity(new("idleRest", 1, "s0", 1, 2, 10, [new("satiety", 10)], StopThreshold: 95, Importance: 50));
            s.AddNeed(new("sa", "satiety", 70));
            s.AddNeed(new("sa", "hydration", 10));
            s.EnrollActor(new("sa", "s0", Threshold: 80));

            var ev0 = s.AdvanceAutonomy(new(0, 8, 1)).Events.Single(e => e.ActorId == "sa");
            Require(ev0.Kind == "explore" && ev0.Step?.Destination == "s1",
                $"Urgent uncovered hydration should outrank low-urgency sustained activity; saw {ev0}");
        }

        // 4. Held work order never overridden by uncovered need exploration
        using (var s = EngineSession.Connect(baseCfg, Path.Combine(root, "exp-order.sim")))
        {
            s.BindActor(new("hk-ord", "ord", "worker"));
            s.DefineNeed(new("rest", 100, 0, Weight: 1));
            s.DefineNeed(new("hydration", 100, 0, Weight: 2));
            s.DefineResource(new("r-water", 20));
            s.DefineAction(new("drink", 1, "r-water", 1, 1, [new("hydration", 50)]));
            s.SupplyTarget(new("bin-water", "r-water", 10, 1));
            s.SetupAutonomy(new([
                new("s0", ["s1"], []),
                new("s1", ["s0"], ["bin-water"])
            ], Execution: "host"));
            s.DefineProcedure(new("proc-ord", 1, [new("workOp", "raw", "done", 2)]));
            s.AddNeed(new("ord", "rest", 90));
            s.AddNeed(new("ord", "hydration", 20));
            s.EnrollActor(new("ord", "s0", Threshold: 80));
            s.OpenOrder(new("ord-1", "ord", "batch-1", 1, "raw", "proc-ord", 1, "done", "s0", "ops", 20, Importance: 95));
            s.ReportFacility(new("ord", "s0", "ops", 1, 0, true, true, []));

            var ev0 = s.AdvanceAutonomy(new(0, 8, 1)).Events.Single(e => e.ActorId == "ord");
            Require(ev0.Step?.Work?.OrderId == "ord-1", $"Held order must outrank uncovered exploration; saw {ev0}");
        }

        // 5. Expired Home explored for an uncovered need must report purpose == "explore" and carry need cause (LOW-3)
        using (var s = EngineSession.Connect(attrCfg, Path.Combine(root, "exp-home.sim")))
        {
            s.BindActor(new("hk-h", "h", "worker"));
            s.DefineNeed(new("rest", 100, 0, Weight: 5));
            s.DefineNeed(new("hydration", 100, 20, Weight: 4));
            s.DefineResource(new("r-nap", 100));
            s.DefineResource(new("r-water", 100));
            s.DefineAction(new("nap", 1, "r-nap", 1, 2, [new("rest", 40)]));
            s.DefineAction(new("drink", 1, "r-water", 1, 1, [new("hydration", 50)]));
            s.SupplyTarget(new("bin-nap", "r-nap", 50, 1));
            s.SupplyTarget(new("bin-water", "r-water", 50, 1));
            s.SetupAutonomy(new([
                new("s0", ["s1"], []),
                new("s1", ["s0"], ["bin-nap"]),
                new("s2", [], ["bin-water"])
            ], Retention: 2) { AttributeCauses = true });
            s.AddNeed(new("h", "rest", 20));
            s.AddNeed(new("h", "hydration", 95));
            s.EnrollActor(new("h", "s0", Threshold: 90));

            long batch = 0;
            // Tick 0: walks s0 -> s1 (due 1). Tick 1: starts nap at s1 (due 3). Tick 3: nap finishes, s0 (seen at 0) expired -> explores back to s0!
            AdvanceToTick(s, 3, ref batch);
            var backStep = s.ReadAutonomy(new("h")).Actor!.Step!;
            Require(backStep.Purpose == "explore" && backStep.Destination == "s0" &&
                    backStep.Attribution is { PrimaryKind: "explore", PrimaryId: "s0" } attrH &&
                    attrH.Causes.Any(c => c is { Kind: "need", ReferenceId: "hydration" }),
                $"Expected expired Home exploration to label 'explore' with hydration cause, got {backStep}");
        }
    }

    private static void CheckSustainedEventCompaction(string root)
    {
        var compCfg = new HostManifest(1, "sus-compact", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(RetainObservations: 8, RetainTransfers: 8, RetainUses: 8)
            {
                RetainSustainedEvents = 4
            },
            RequiresCapabilities = new Dictionary<string, int>
            {
                ["sustainedActivity"] = 1,
                ["sustainedEventCompaction"] = 1,
                ["runtimeLongevity"] = 1
            }
        };

        // 1. Pure BeginSave compaction + live active replay preservation + runtime compaction past 300+ reports + reload
        string compSlot = Path.Combine(root, "sus-comp.sim");
        string activeOccId = "";
        string firstChurnOccId = "";
        string activeLastEventId = "";
        string newestSettledEventId = "";
        string newestSettledOccId = "";
        long tickNow = 0;

        using (var s = EngineSession.Connect(compCfg, compSlot))
        {
            s.BindActor(new("hk-act", "act", "worker"));
            s.BindActor(new("hk-churn", "churn", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 2));
            s.DefineResource(new("slot", 10));
            s.SupplyTarget(new("bin-slot", "slot", 1, 1));
            s.SetupAutonomy(new([new("bay", [], ["bin-slot"])], Execution: "host"));
            s.DefineSustainedActivity(new("restBay", 1, "bay", 1, 1, 1000, [new("energy", 10)],
                WindowStart: 0, WindowEnd: 2000, StopThreshold: 99, Importance: 90, SafeToInterruptBeforeMin: true));

            s.AddNeed(new("act", "energy", 20));
            s.AddNeed(new("churn", "energy", 20));
            s.EnrollActor(new("act", "bay", Threshold: 80));
            s.EnrollActor(new("churn", "bay", Threshold: 80));

            // Advance tick 0 -> both start entering restBay
            long batch = 0;
            AdvanceToTick(s, 0, ref batch);
            var activeBefore = s.SustainedActivityStatus();
            var actDec = activeBefore.Active.Single(a => a.ActorId == "act");
            var churnDec = activeBefore.Active.Single(a => a.ActorId == "churn");
            activeOccId = actDec.OccurrenceId;
            firstChurnOccId = churnDec.OccurrenceId;

            s.ReportSustainedActivity(new("sus-compact", "ev-act-enter", "act", activeOccId, "restBay", "entered", 0));
            // Churn goes through 10 quick settled cycles before BeginSave (20 settled events > RetainSustainedEvents=4)
            s.ReportSustainedActivity(new("sus-compact", "ev-ch-enter-0", "churn", churnDec.OccurrenceId, "restBay", "entered", 0));
            for (int c = 1; c <= 10; c++)
            {
                tickNow = c;
                AdvanceToTick(s, tickNow, ref batch);
                string relEv = $"ev-ch-rel-{c - 1}";
                s.ReportSustainedActivity(new("sus-compact", relEv, "churn", churnDec.OccurrenceId, "restBay", "released", tickNow, Elapsed: 1, Reason: "manual"));
                newestSettledEventId = relEv;
                newestSettledOccId = churnDec.OccurrenceId;
                s.ReconcileNeedLevel(new("sus-compact", "churn", "energy", 20, c, tickNow, "host", "reset"));
                AdvanceToTick(s, tickNow, ref batch);
                churnDec = s.SustainedActivityStatus(new(ActorId: "churn")).Active.Single();
                s.ReportSustainedActivity(new("sus-compact", $"ev-ch-enter-{c}", "churn", churnDec.OccurrenceId, "restBay", "entered", tickNow));
            }
            activeLastEventId = "ev-act-occ-10";
            s.ReportSustainedActivity(new("sus-compact", activeLastEventId, "act", activeOccId, "restBay", "occupied", tickNow, Elapsed: 5));

            // BeginSave produces compacted checkpoint on disk WITHOUT mutating live in-memory events!
            string saveTicket = s.BeginSave();
            while (true)
            {
                var st = s.SaveStatus(saveTicket);
                if (st.State == "durable") break;
                Require(st.State == "writing", $"Unexpected save state {st.State}");
                System.Threading.Thread.Sleep(5);
            }
            // Live old settled event STILL replays in memory because BeginSave was pure!
            var pureLiveReplay = s.ReportSustainedActivity(new("sus-compact", "ev-ch-enter-0", "churn", firstChurnOccId, "restBay", "entered", 0));
            Require(!pureLiveReplay.Applied, "Expected pure CaptureSustained not to evict live settled event before runtime trigger.");

            string savedJson = ExtractJsonPayload(compSlot);
            var savedEvents = JsonNode.Parse(savedJson)!["behavior"]!["autonomy"]!["sustained"]!["events"]!.AsArray();
            int savedSettledCount = savedEvents.Count(ev => ev!["report"]!["occurrenceId"]!.GetValue<string>() != activeOccId &&
                ev["report"]!["occurrenceId"]!.GetValue<string>() != churnDec.OccurrenceId);
            Require(savedSettledCount == 4, $"Expected 4 settled events in br2 checkpoint, got {savedSettledCount}.");
            Require(savedEvents.Any(ev => ev!["report"]!["eventId"]!.GetValue<string>() == "ev-act-enter") &&
                    savedEvents.Any(ev => ev!["report"]!["eventId"]!.GetValue<string>() == activeLastEventId),
                "Active occurrence events missing from br2 compacted save.");

            // Continue past runtime compaction trigger (RetainSustainedEvents=4 -> trigger=260) up to 310 total settled events!
            for (int c = 11; c <= 165; c++)
            {
                tickNow = c;
                AdvanceToTick(s, tickNow, ref batch);
                string relEv = $"ev-ch-rel-{c - 1}";
                s.ReportSustainedActivity(new("sus-compact", relEv, "churn", churnDec.OccurrenceId, "restBay", "released", tickNow, Elapsed: 1, Reason: "manual"));
                newestSettledEventId = relEv;
                newestSettledOccId = churnDec.OccurrenceId;
                if (c == 129)
                {
                    // Count == 260 (trigger) BEFORE compacting; a rejected report MUST NOT prematurely evict ev-ch-enter-0!
                    Reject<ArgumentException>(() => s.ReportSustainedActivity(new("sus-compact", "ev-bad-tick", "churn", churnDec.OccurrenceId, "restBay", "entered", tickNow + 999)));
                    var preCompactReplay = s.ReportSustainedActivity(new("sus-compact", "ev-ch-enter-0", "churn", firstChurnOccId, "restBay", "entered", 0));
                    Require(!preCompactReplay.Applied, "Failed ReportSustainedActivity prematurely evicted older settled event.");
                }
                s.ReconcileNeedLevel(new("sus-compact", "churn", "energy", 20, c, tickNow, "host", "reset"));
                AdvanceToTick(s, tickNow, ref batch);
                churnDec = s.SustainedActivityStatus(new(ActorId: "churn")).Active.Single();
                s.ReportSustainedActivity(new("sus-compact", $"ev-ch-enter-{c}", "churn", churnDec.OccurrenceId, "restBay", "entered", tickNow));
            }
            // Active occurrence's old events MUST STILL replay idempotently after runtime pruning!
            var actReplay = s.ReportSustainedActivity(new("sus-compact", "ev-act-enter", "act", activeOccId, "restBay", "entered", 0));
            Require(!actReplay.Applied && actReplay.OccurrenceId == activeOccId, "Active occurrence event evicted by runtime compaction.");

            s.Save();
        }

        // Reopen compacted checkpoint and report another cycle -> newest + active replay intact
        using (var s = EngineSession.Connect(compCfg, compSlot))
        {
            var actReplayReload = s.ReportSustainedActivity(new("sus-compact", activeLastEventId, "act", activeOccId, "restBay", "occupied", 10, Elapsed: 5));
            Require(!actReplayReload.Applied && actReplayReload.OccurrenceId == activeOccId, "Active event lost on compacted reload.");
            var settledNewestReplay = s.ReportSustainedActivity(new("sus-compact", newestSettledEventId, "churn", newestSettledOccId, "restBay", "released", tickNow, Elapsed: 1, Reason: "manual"));
            Require(!settledNewestReplay.Applied, "Newest retained settled event lost on reload.");

            string reloadJson = ExtractJsonPayload(compSlot);
            var reloadedEvents = JsonNode.Parse(reloadJson)!["behavior"]!["autonomy"]!["sustained"]!["events"]!.AsArray();
            Require(reloadedEvents.Count <= 20, $"Expected compact reloaded sustained events, got {reloadedEvents.Count}.");
        }

        // Tamper rejection: corrupt Sustained.Events order on br2 checkpoint
        string badSus = Path.Combine(root, "sus-bad.sim");
        WriteTamperedCheckpoint(badSus, "br2", compSlot, r =>
        {
            var arr = r["behavior"]!["autonomy"]!["sustained"]!["events"]!.AsArray();
            var first = arr[0]!.DeepClone();
            arr.RemoveAt(0);
            arr.Add(first);
        });
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(compCfg, badSus); });

        // Emergency trim path when active-occurrence events exceed MaxSustainedEvents (32,768)
        string emergSlot = Path.Combine(root, "sus-emerg.sim");
        var emergCfg = new HostManifest(1, "sus-emerg", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(RetainObservations: 8, RetainTransfers: 8, RetainUses: 8)
            {
                RetainSustainedEvents = 4
            },
            RequiresCapabilities = new Dictionary<string, int>
            {
                ["sustainedActivity"] = 1,
                ["sustainedEventCompaction"] = 1
            }
        };
        string? em0OccId = null;
        using (var s = EngineSession.Connect(emergCfg, emergSlot))
        {
            s.BindActor(new("hk-em", "em-000", "worker"));
            s.DefineNeed(new("energy", 1000, 0, Weight: 2));
            s.DefineResource(new("slot", 10));
            s.SupplyTarget(new("bin-slot", "slot", 1, 1));
            s.SetupAutonomy(new([new("bay", [], ["bin-slot"])], Execution: "host"));
            s.DefineSustainedActivity(new("restBay", 1, "bay", 100, 1, 1000, [new("energy", 1)],
                WindowStart: 0, WindowEnd: 2000, StopThreshold: 99, Importance: 90, SafeToInterruptBeforeMin: true));
            for (int i = 0; i < 128; i++)
            {
                string aid = $"em-{i:D3}";
                if (i > 0) s.BindActor(new($"hk-{aid}", aid, "worker"));
                s.AddNeed(new(aid, "energy", 10));
                s.EnrollActor(new(aid, "bay", Threshold: 80));
            }
            long eBatch = 0;
            AdvanceToTick(s, 0, ref eBatch, budget: 256);
            var activeMap = s.SustainedActivityStatus().Active.ToDictionary(a => a.ActorId, a => a.OccurrenceId, StringComparer.Ordinal);
            em0OccId = activeMap["em-000"];
            for (int i = 0; i < 128; i++)
            {
                string aid = $"em-{i:D3}";
                s.ReportSustainedActivity(new("sus-emerg", $"em-ent-{i}", aid, activeMap[aid], "restBay", "entered", 0));
            }
            for (int t = 1; t <= 257; t++)
            {
                AdvanceToTick(s, t, ref eBatch, budget: 256);
                for (int i = 0; i < 128; i++)
                {
                    string aid = $"em-{i:D3}";
                    s.ReportSustainedActivity(new("sus-emerg", $"em-occ-{t}-{i}", aid, activeMap[aid], "restBay", "occupied", t, Elapsed: t));
                }
            }
            var emEntReplay = s.ReportSustainedActivity(new("sus-emerg", "em-ent-0", "em-000", em0OccId, "restBay", "entered", 0));
            Require(!emEntReplay.Applied && emEntReplay.OccurrenceId == em0OccId, "Emergency trim dropped active entered event.");
            var emLatestReplay = s.ReportSustainedActivity(new("sus-emerg", "em-occ-257-0", "em-000", em0OccId, "restBay", "occupied", 257, Elapsed: 257));
            Require(!emLatestReplay.Applied && emLatestReplay.OccurrenceId == em0OccId, "Emergency trim dropped latest occupied event.");
            s.Save();
        }
        using (var s = EngineSession.Connect(emergCfg, emergSlot))
        {
            var emEntReload = s.ReportSustainedActivity(new("sus-emerg", "em-ent-0", "em-000", em0OccId!, "restBay", "entered", 0));
            Require(!emEntReload.Applied && emEntReload.OccurrenceId == em0OccId, "Reload lost active entered event after emergency trim.");
            var emLatReload = s.ReportSustainedActivity(new("sus-emerg", "em-occ-257-0", "em-000", em0OccId!, "restBay", "occupied", 257, Elapsed: 257));
            Require(!emLatReload.Applied && emLatReload.OccurrenceId == em0OccId, "Reload lost latest occupied event after emergency trim.");
        }
    }

    private static void CheckExecutionPreemption(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"preempt-{tag}.sim");
            var cfg = new HostManifest(1, "pre-w", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
            {
                CheckpointEncoding = enc,
                RequiresCapabilities = new Dictionary<string, int>
                {
                    ["executionPreemption"] = 1,
                    ["sustainedActivity"] = 1,
                    ["stepAttribution"] = 1
                }
            };

            string pWalkSlot = slot;
            using (var s = EngineSession.Connect(cfg, pWalkSlot))
            {
                s.BindActor(new("hk-u1", "u1", "worker"));
                s.BindActor(new("hk-u2", "u2", "worker"));
                s.BindActor(new("hk-cust", "cust", "worker"));
                s.DefineNeed(new("energy", 100, 0, Weight: 2));
                s.DefineResource(new("tool", 20));
                s.DefineAction(new("craft", 1, "tool", 1, 2, [new("energy", 30)]));
                s.SupplyTarget(new("bin-t", "tool", 10, 1));
                s.SetupAutonomy(new([
                    new("hub", ["outpost"], ["bin-t"]),
                    new("outpost", ["hub"], [])
                ], Execution: "mixed") { AttributeCauses = true });
                s.DefineSustainedActivity(new("dock", 1, "hub", 1, 1, 20, [new("energy", 15)],
                    WindowStart: 0, WindowEnd: 4, StopThreshold: 99, Importance: 80, SafeToInterruptBeforeMin: true));

                s.AddNeed(new("u1", "energy", 20));
                s.AddNeed(new("u2", "energy", 20));
                s.AddNeed(new("cust", "energy", 95));
                s.EnrollActor(new("u1", "hub", Threshold: 80));
                s.EnrollActor(new("u2", "hub", Threshold: 80));
                s.EnrollActor(new("cust", "hub", Threshold: 80));

                s.DefineProcedure(new("p-hold", 1, [new("op", "raw", "done", 2)]));
                string sid = s.ReadExecution(new()).SessionId;
                Require(s.PreemptExecution(new(sid, "pe-cust-host", "cust", "host", 1, 0, "custSetup")).Applied, "Failed to transfer cust to host.");
                s.OpenOrder(new("ord-hold", "cust", "b-hold", 1, "raw", "p-hold", 1, "done", "hub", "ops", 50));

                s.BeginDeltaFeed();

                // Guard failures before any mutations
                Reject<ArgumentNullException>(() => s.PreemptExecution(null!));
                Reject<KeyNotFoundException>(() => s.PreemptExecution(new(sid, "pe-miss", "nobody", "host", 1, 0, "why")));
                Reject<ArgumentException>(() => s.PreemptExecution(new("bad-sid", "pe-s", "u1", "host", 1, 0, "why")), "mixed execution session");
                Reject<ArgumentException>(() => s.PreemptExecution(new(sid, "pe-sd", "u1", "host", 1, 0, "why") { SettleDueStep = true }), "returning execution to sim");
                Reject<ArgumentException>(() => s.PreemptExecution(new(sid, "pe-se", "u1", "host", 1, 0, "why") { SustainedElapsed = 1 }), "releaseSustained");
                Reject<ArgumentException>(() => s.PreemptExecution(new(sid, "pe-cu", "cust", "sim", 2, 0, "why")), "custody");

                // Tick 0: u1 enters dock (Wait=0, State=entering); test sim->host atomic denial on entering!
                // First pause u2 out of hub so only u1 triggers entering OR check both: let both enter dock!
                long batch = 0;
                AdvanceToTick(s, 0, ref batch, sid);

                // Must fail cleanly without ReleaseSustained = true
                Reject<ArgumentException>(() => s.PreemptExecution(new(sid, "pe-nosus", "u1", "host", 1, 0, "alert")), "sustained occupancy");

                // 1) Preempt u1 in "entering" -> denied + host owns rev 1
                var rEnter = s.PreemptExecution(new(sid, "pe-1", "u1", "host", 1, 0, "urgentInterrupt")
                {
                    ReleaseSustained = true,
                    ReasonCode = "alert"
                });
                Require(rEnter.Applied && rEnter.Executor == "host" && rEnter.Revision == 1 &&
                        rEnter.SustainedRelease?.State == "denied" && rEnter.SustainedRelease.Reason == "alert" &&
                        s.ReadExecution(new("u1")).Executor == "host",
                    $"Preempt entering failed: {rEnter}");
                s.ReconcileNeedLevel(new("pre-w", "u1", "energy", 90, 1, 0, "host", "standby"));

                // 2) u2 progresses to "occupied" across ticks 0..3 -> sim->host preemption credits 3 intervals!
                var u2Sus = s.SustainedActivityStatus(new(ActorId: "u2")).Active.Single();
                s.ReportSustainedActivity(new("pre-w", "ev-u2-ent", "u2", u2Sus.OccurrenceId, "dock", "entered", 0, SessionId: sid));
                AdvanceToTick(s, 3, ref batch, sid);
                // Invalid elapsed rejected atomically without releasing u2
                Reject<ArgumentException>(() => s.PreemptExecution(new(sid, "pe-badel", "u2", "host", 1, 3, "bad")
                {
                    ReleaseSustained = true,
                    SustainedElapsed = 99
                }), "elapsed");
                Require(s.SustainedActivityStatus(new(ActorId: "u2")).Active.Length == 1, "Failed PreemptExecution mutated sustained state.");

                var rOcc = s.PreemptExecution(new(sid, "pe-2", "u2", "host", 1, 3, "redeploy")
                {
                    ReleaseSustained = true,
                    SustainedElapsed = 3,
                    ReasonCode = "redeploy"
                });
                Require(rOcc.Applied && rOcc.SustainedRelease?.State == "released" &&
                        rOcc.SustainedRelease.CreditedIntervals == 3 &&
                        s.TryGetNeedLevel("u2", "energy", out int u2En) && u2En == 65,
                    $"Expected u2 credited 3x15 -> 65 energy: {rOcc}");
                s.ReconcileNeedLevel(new("pre-w", "u2", "energy", 90, 1, 3, "host", "standby"));
                AdvanceToTick(s, 4, ref batch, sid);
                s.ReconcileNeedLevel(new("pre-w", "u1", "energy", 20, 2, 4, "host", "needCraft"));

                // 3) Host runs u1 action "craft" due at tick 6 -> Waiting at 6; host->sim PreemptExecution settles as "declined" + frees reserved stock!
                var u1Plan = AdvanceToTick(s, 4, ref batch, sid).First(e => e.ActorId == "u1" && e.Step != null).Step!;
                Require(u1Plan.ActionId == "craft" && u1Plan.DueTick == 6, $"Expected u1 craft step due at 6, got {u1Plan}");
                AdvanceToTick(s, 5, ref batch, sid);
                var rPreDue = s.PreemptExecution(new(sid, "pe-predue", "u1", "sim", 2, 5, "handbackPreDue"));
                Require(rPreDue.Applied && rPreDue.ActiveStep?.Token == u1Plan.Token && rPreDue.SettledStep == null,
                    "Expected pre-due ActiveStep preserved.");
                var rTake = s.PreemptExecution(new(sid, "pe-take2", "u1", "host", 3, 5, "retake"));
                Require(rTake.Applied && rTake.ActiveStep?.Token == u1Plan.Token, "Expected active step on retake.");

                AdvanceToTick(s, 6, ref batch, sid);
                Require(s.ReadExecution(new("u1")).Waiting == true &&
                        s.TryGetTargetStock("bin-t", out int btU, out int btR) && btU == 10 && btR == 1,
                    "Expected waiting action and reserved stock at tick 6.");
                // Must reject without SettleDueStep
                Reject<ArgumentException>(() => s.PreemptExecution(new(sid, "pe-nodue", "u1", "sim", 4, 6, "why")), "Reconcile the due host step");

                var rDueAct = s.PreemptExecution(new(sid, "pe-due-act", "u1", "sim", 4, 6, "redirect")
                {
                    SettleDueStep = true,
                    Disposition = "transient",
                    ReasonCode = "redirect"
                });
                Require(rDueAct.Applied && rDueAct.SettledStep?.Kind == "declined" && rDueAct.ActiveStep == null &&
                        s.TryGetTargetStock("bin-t", out _, out int btRAfter) && btRAfter == 0 &&
                        s.ReadExecution(new("u1")).Executor == "sim",
                    $"Expected due action settled declined + stock freed: {rDueAct}");

                // 4) Replay pe-due-act (Applied=false) & conflict check
                var rRep = s.PreemptExecution(new(sid, "pe-due-act", "u1", "sim", 4, 6, "redirect")
                {
                    SettleDueStep = true,
                    Disposition = "transient",
                    ReasonCode = "redirect"
                });
                Require(!rRep.Applied && rRep.SettledStep?.Kind == "declined", "Replay PreemptExecution failed.");
                Reject<ArgumentException>(() => s.PreemptExecution(new(sid, "pe-due-act", "u1", "sim", 4, 6, "different")));

                // 5) Test due HOST WALK step preemption via SettleDueStep (settles Kind == "blocked") using unpopped Budget=1 queue!
                s.ReconcileTarget(new("pre-w", "bin-t", 0, 1, 6, "host", "empty"));
                s.ReconcileNeedLevel(new("pre-w", "u2", "energy", 20, 2, 6, "host", "drain"));
                var walkEvs = AdvanceToTick(s, 6, ref batch, sid);
                var u2Walk = walkEvs.First(e => e.ActorId == "u2" && e.Step != null).Step!;
                Require(u2Walk.ActionId == null && u2Walk.Destination == "outpost" && u2Walk.DueTick == 7,
                    $"Expected u2 walk step due at 7, got {u2Walk}");
                var resBud1 = s.AdvanceAutonomy(new(7, 1, ++batch) { SessionId = sid });
                Require(resBud1.Tick == 7 && s.ReadExecution(new("u2")).Waiting == false,
                    "Expected u1 popped first at tick 7 leaving u2 unpopped in queue.");
                var rDueWalk = s.PreemptExecution(new(sid, "pe-due-walk", "u2", "sim", 2, 7, "walkCancel")
                {
                    SettleDueStep = true,
                    Disposition = "transient"
                });
                Require(rDueWalk.Applied && rDueWalk.SettledStep?.Kind == "blocked" && rDueWalk.SettledStep.Step?.ActionId == null,
                    $"Expected due walk step to settle as blocked: {rDueWalk}");

                var deltas = s.PollDeltas(new(SinceCursor: 0)).Entries;
                Require(deltas.Any(d => d.Kind == "preemptExecution" && d.EventId == "pe-due-walk") &&
                        deltas.Count(d => d.EventId == "pe-due-act") == 1,
                    "DeltaFeed should emit preemptExecution once per non-replayed event.");

                s.Save();
            }

            // Reload plain & br2 checkpoints and verify ExecutionPreemptions replay + tamper rejection!
            using (var s = EngineSession.Connect(cfg, pWalkSlot))
            {
                string sid2 = s.ReadExecution(new()).SessionId;
                var repWalk = s.PreemptExecution(new(sid2, "pe-due-walk", "u2", "sim", 2, 7, "walkCancel")
                {
                    SettleDueStep = true,
                    Disposition = "transient"
                });
                Require(!repWalk.Applied && repWalk.SettledStep?.Kind == "blocked", "Reloaded blocked preemption replay failed.");
                long batch = s.ReadAutonomy(new()).Batch;
                AdvanceToTick(s, 9, ref batch, sid2);
            }

            string tPre = Path.Combine(root, $"pre-tamper-{tag}.sim");
            WriteTamperedCheckpoint(tPre, enc, pWalkSlot, r =>
            {
                var arr = r["behavior"]!["autonomy"]!["executionPreemptions"]!.AsArray();
                arr[0]!["result"]!["executor"] = arr[0]!["result"]!["executor"]!.GetValue<string>() == "host" ? "sim" : "host";
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(cfg, tPre); });

            string tPreDest = Path.Combine(root, $"pre-tamper-dest-{tag}.sim");
            WriteTamperedCheckpoint(tPreDest, enc, pWalkSlot, r =>
            {
                var arr = r["behavior"]!["autonomy"]!["executionPreemptions"]!.AsArray();
                var dueRec = arr.First(n => n!["result"]!["settledStep"] != null)!;
                dueRec!["result"]!["settledStep"]!["step"]!["destination"] = "ghost-site";
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(cfg, tPreDest); });

            string tPreActiveSus = Path.Combine(root, $"pre-tamper-act-{tag}.sim");
            WriteTamperedCheckpoint(tPreActiveSus, enc, pWalkSlot, r =>
            {
                var arr = r["behavior"]!["autonomy"]!["executionPreemptions"]!.AsArray();
                var susRec = arr.First(n => n!["result"]!["sustainedRelease"] != null)!;
                susRec!["result"]!["activeStep"] = new JsonObject
                {
                    ["token"] = "fake",
                    ["purpose"] = "explore",
                    ["destination"] = "hub",
                    ["dueTick"] = 1
                };
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(cfg, tPreActiveSus); });

            string tPreBadTok = Path.Combine(root, $"pre-tamper-tok-{tag}.sim");
            WriteTamperedCheckpoint(tPreBadTok, enc, pWalkSlot, r =>
            {
                var arr = r["behavior"]!["autonomy"]!["executionPreemptions"]!.AsArray();
                var dueRec = arr.First(n => n!["result"]!["settledStep"] != null)!;
                dueRec!["result"]!["settledStep"]!["step"]!["token"] = "not-hex";
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(cfg, tPreBadTok); });

            string tPreBadEl = Path.Combine(root, $"pre-tamper-el-{tag}.sim");
            WriteTamperedCheckpoint(tPreBadEl, enc, pWalkSlot, r =>
            {
                var arr = r["behavior"]!["autonomy"]!["executionPreemptions"]!.AsArray();
                var deniedRec = arr.First(n => n!["result"]!["sustainedRelease"]?["state"]?.GetValue<string>() == "denied")!;
                deniedRec!["request"]!["sustainedElapsed"] = 5;
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(cfg, tPreBadEl); });

            string tPreNoSusEl = Path.Combine(root, $"pre-tamper-nosusel-{tag}.sim");
            WriteTamperedCheckpoint(tPreNoSusEl, enc, pWalkSlot, r =>
            {
                var arr = r["behavior"]!["autonomy"]!["executionPreemptions"]!.AsArray();
                var noSusRec = arr.First(n => n!["result"]!["settledStep"] != null && n!["result"]!["sustainedRelease"] == null)!;
                noSusRec!["request"]!["releaseSustained"] = true;
                noSusRec!["request"]!["sustainedElapsed"] = 1;
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(cfg, tPreNoSusEl); });

            string tPreRelEl = Path.Combine(root, $"pre-tamper-relel-{tag}.sim");
            WriteTamperedCheckpoint(tPreRelEl, enc, pWalkSlot, r =>
            {
                var arr = r["behavior"]!["autonomy"]!["executionPreemptions"]!.AsArray();
                var relRec = arr.First(n => n!["result"]!["sustainedRelease"]?["state"]?.GetValue<string>() == "released")!;
                relRec!["request"]!["sustainedElapsed"] = -1;
            });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(cfg, tPreRelEl); });
        }

        // Infrastructure exception propagation checks
        var disCfg = new HostManifest(1, "pre-dis", ["actorIds"], ["identity"]);
        EngineSession? dispRef;
        using (var s = EngineSession.Connect(disCfg, Path.Combine(root, "pre-dis.sim")))
        {
            dispRef = s;
            Reject<InvalidOperationException>(() => s.PreemptExecution(new("sid", "ev", "a", "host", 1, 0, "why")));
        }
        Reject<ObjectDisposedException>(() => dispRef.PreemptExecution(new("sid", "ev", "a", "host", 1, 0, "why")));
    }

    private static void CheckTargetReplenishment(string root)
    {
        // 1. Sparse vs Frequent bit-for-bit checkpoint parity (plain AND br2), non-clamping above cap, zero-alloc TryGetTargetStock
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            var cfg = new HostManifest(1, "rep-par", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
            {
                CheckpointEncoding = enc,
                RequiresCapabilities = new Dictionary<string, int>
                {
                    ["targetReplenishment"] = 1,
                    ["hostFrameBatch"] = 1
                }
            };

            string pSparse = Path.Combine(root, $"rep-sparse-{tag}.sim");
            string pFreq = Path.Combine(root, $"rep-freq-{tag}.sim");

            void RunScenario(string path, bool frequent)
            {
                using var s = EngineSession.Connect(cfg, path);
                s.BindActor(new("hk-a1", "a1", "worker"));
                s.DefineNeed(new("thirst", 100, 1, Weight: 2));
                s.DefineResource(new("water", 20));
                s.DefineAction(new("drink", 1, "water", 2, 1, [new("thirst", 45)]));
                s.SupplyTarget(new("spring", "water", 4, 1) { RegenUnits = 2, RegenIntervalTicks = 5, RegenCap = 10 });
                s.SupplyTarget(new("surplus", "water", 15, 1) { RegenUnits = 2, RegenIntervalTicks = 5, RegenCap = 8 });
                s.SetupAutonomy(new([new("hub", [], ["spring"])]));
                s.AddNeed(new("a1", "thirst", 40));
                s.EnrollActor(new("a1", "hub", Threshold: 80));

                long batch = 0;
                if (!frequent)
                {
                    AdvanceToTick(s, 17, ref batch);
                }
                else
                {
                    for (long t = 1; t <= 17; t++)
                        AdvanceToTick(s, t, ref batch);
                }
                s.SetTargetReplenishment(new("rep-par", "spring", 1, 17, "ops", "seasonalBoost", 3, 4, 12));
                if (!frequent)
                {
                    AdvanceToTick(s, 37, ref batch);
                }
                else
                {
                    for (long t = 18; t <= 37; t++)
                        AdvanceToTick(s, t, ref batch);
                }

                // Above-cap stock NEVER clamped down by replenishment!
                Require(s.TryGetTargetStock("surplus", out int surUnits, out _) && surUnits == 15,
                    $"Expected surplus target above RegenCap not to clamp down; got {surUnits}.");

                // Warm & measure TryGetTargetStock zero-alloc!
                s.TryGetTargetStock("spring", out _, out _);
                s.TryGetTargetStock("surplus", out _, out _);
                long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++)
                {
                    s.TryGetTargetStock("spring", out _, out _);
                    s.TryGetTargetStock("surplus", out _, out _);
                }
                long afterAlloc = GC.GetAllocatedBytesForCurrentThread();
                Require(afterAlloc == beforeAlloc, $"TryGetTargetStock allocated {afterAlloc - beforeAlloc} bytes!");

                s.Save();
            }

            RunScenario(pSparse, frequent: false);
            RunScenario(pFreq, frequent: true);
            string CanonicalSemanticState(string path)
            {
                var rootNode = JsonNode.Parse(ExtractJsonPayload(path))!.AsObject();
                var aut = rootNode["behavior"]!["autonomy"]!.AsObject();
                aut.Remove("lastRequest");
                aut.Remove("lastBatch");
                return rootNode.ToJsonString();
            }
            string sSparse = CanonicalSemanticState(pSparse);
            string sFreq = CanonicalSemanticState(pFreq);
            Require(sSparse == sFreq, $"Sparse/frequent semantic parity mismatch for {tag}.");
        }

        // 2. Detach/attach/retire freeze, ReconcileTarget materialization, SetTargetReplenishment disable & shortages wake, manual mode
        var advCfg = new HostManifest(1, "rep-ops", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            RequiresCapabilities = new Dictionary<string, int>
            {
                ["targetReplenishment"] = 1,
                ["batchStatus"] = 1,
                ["shortageDispatch"] = 1
            }
        };
        string pOps = Path.Combine(root, "rep-ops.sim");
        int savedRetUnits;
        using (var s = EngineSession.Connect(advCfg, pOps))
        {
            s.BindActor(new("hk-w1", "w1", "worker"));
            s.DefineNeed(new("focus", 100, 0, Weight: 2));
            s.DefineResource(new("ore", 30));
            s.DefineAction(new("mine", 1, "ore", 1, 1, [new("focus", 30)]));
            s.SupplyTarget(new("vein-a", "ore", 1, 1) { RegenUnits = 2, RegenIntervalTicks = 5, RegenCap = 12 });
            s.SupplyTarget(new("vein-ret", "ore", 1, 1) { RegenUnits = 3, RegenIntervalTicks = 4, RegenCap = 15 });
            s.SetupAutonomy(new([
                new("hub", ["rim"], ["vein-a"]),
                new("rim", ["hub"], ["vein-ret"])
            ], Execution: "host"));
            s.DefineProcedure(new("smelt", 1, [new("op1", "raw", "done", 2, Resource: "ore", Units: 4)]));
            s.AddNeed(new("w1", "focus", 100));
            s.EnrollActor(new("w1", "hub", Threshold: 80));
            s.ReportFacility(new("w1", "hub", "ops", 1, 0, true, true, []));

            s.BeginDeltaFeed();
            // Post shortage needing 4 ore while vein-a starts at 1 -> wakes at tick 10 (1 + 2*2 = 5 units at tick 10!)
            s.PostShortageOrder(new("st-ore", "ord-ore", "ingot-1", 1, "raw", "smelt", 1, "done", "hub", "ops", 50, Importance: 90));

            long batch = 0;
            // Tick 9: vein-a has 3 units (1 + 2 at tick 5), insufficient for 4-ore smelt so w1 has no active step yet
            AdvanceToTick(s, 9, ref batch);
            Require(s.TryGetTargetStock("vein-a", out int vein9, out _) && vein9 == 3 &&
                    s.ReadAutonomy(new("w1")).Actor?.Step == null,
                $"Expected w1 blocked on 4-ore requirement at tick 9 (vein-a={vein9}).");

            // Advance sparsely to tick 10 -> regen tick 10 brings vein-a to 5 and wakes w1 to claim st-ore and start op1 (due 12)
            AdvanceToTick(s, 10, ref batch);
            var st = s.ShortageStatus(new("st-ore")).Tickets.Single();
            var opStepAt10 = s.ReadAutonomy(new("w1")).Actor!.Step!;
            bool hasVein10 = s.TryGetTargetStock("vein-a", out int vein10, out int res10);
            Require(hasVein10 && st.Status == "claimed" && st.Claimant == "w1" &&
                    opStepAt10.Work?.Operation == "op1" && opStepAt10.Work.Units == 4 && opStepAt10.DueTick == 12 &&
                    vein10 == 5 && res10 == 4,
                $"Expected shortage auto-woken, claimed & op1 started at regen tick 10: {st}, step={opStepAt10}, vein=({vein10},{res10})");

            // Finish op1 (tick 12) and delivery (tick 12 -> 13) cleanly before detach test at tick 15
            AdvanceToTick(s, 12, ref batch);
            var opStep = s.ReadAutonomy(new("w1")).Actor!.Step!;
            s.RespondAutonomy(new("w1", opStep.Token, true) { Work = new WorkProof("ord-ore", "ingot-1", 1, "done", "hub", "ops") });
            AdvanceToTick(s, 12, ref batch);
            var delivStep = s.ReadAutonomy(new("w1")).Actor!.Step!;
            AdvanceToTick(s, 13, ref batch);
            s.RespondAutonomy(new("w1", delivStep.Token, true) { Work = new WorkProof("ord-ore", "ingot-1", 1, "done", "hub", "ops") });
            AdvanceToTick(s, 15, ref batch);

            // ReconcileTarget at tick 12/15 materializes cadence grid & preserves rule
            s.ReconcileTarget(new("rep-ops", "vein-a", 6, 1, 15, "host", "sync"));
            var bView = s.ReadBehavior(new(TargetId: "vein-a")).Stock!;
            Require(bView.Units == 6 && bView.Replenishment is { RegenUnits: 2, RegenIntervalTicks: 5, RegenCap: 12 }, "Reconcile lost rule.");

            // Detach vein-a at tick 15 -> freeze across ticks 15..25 -> attach at tick 25 -> 0 accrued during detach, resumes from 25!
            s.ReviseHabitat(new(1, "detach", "hub", Other: "vein-a"));
            // Finish pending w1 step if any before advancing or just advance to 25
            AdvanceToTick(s, 25, ref batch);
            Require(s.TryGetTargetStock("vein-a", out int froz, out _) && froz == 6, $"Detached target regrew while frozen: {froz}");
            s.ReviseHabitat(new(2, "attach", "hub", Other: "vein-a"));
            AdvanceToTick(s, 29, ref batch);
            Require(s.TryGetTargetStock("vein-a", out int midAtt, out _) && midAtt == 6, $"Resumed too early after attach: {midAtt}");
            AdvanceToTick(s, 30, ref batch);
            Require(s.TryGetTargetStock("vein-a", out int afAtt, out _) && afAtt == 8, $"Did not resume after attach + 5 ticks: {afAtt}");

            // Retire rim -> freezes vein-ret!
            Require(s.TryGetTargetStock("vein-ret", out int beforeRet, out _) && beforeRet > 1, "vein-ret regrew before retire.");
            s.ReviseHabitat(new(3, "retire", "rim"));
            int atRet = s.TryGetTargetStock("vein-ret", out int rVal, out _) ? rVal : -1;
            savedRetUnits = atRet;
            AdvanceToTick(s, 42, ref batch);
            Require(s.TryGetTargetStock("vein-ret", out int afterRet, out _) && afterRet == atRet, "Retired site target still regrew.");
            bool hasAt42 = s.TryGetTargetStock("vein-a", out int at42, out _);
            Require(hasAt42 && at42 == 12, $"Expected vein-a capped at 12 by tick 42, got {at42}.");
            s.ReconcileTarget(new("rep-ops", "vein-a", 4, 2, 42, "host", "testDisable"));

            // SetTargetReplenishment update, disable, re-enable + idempotent replay + DeltaFeed
            Require(s.SetTargetReplenishment(new("rep-ops", "vein-a", 1, 42, "ctrl", "disable")), "Disable failed.");
            Require(!s.SetTargetReplenishment(new("rep-ops", "vein-a", 1, 42, "ctrl", "disable")), "Replay disable should return false.");
            Reject<ArgumentException>(() => s.SetTargetReplenishment(new("rep-ops", "vein-a", 1, 42, "ctrl", "conflict")));
            var bv = s.ReadBehaviorStatuses(new(TargetIds: ["vein-a"])).TargetSnapshots[0];
            Require(bv.Replenishment == null && bv.ReplenishmentRevision == 1, "Expected disabled replenishment + rev 1.");
            Require(s.PollDeltas(new(SinceCursor: 0)).Entries.Any(d => d.Kind == "setTargetReplenishment"), "Missing delta.");

            AdvanceToTick(s, 52, ref batch);
            bool hasStill4 = s.TryGetTargetStock("vein-a", out int still4, out _);
            Require(hasStill4 && still4 == 4, $"Disabled target still regrew: {still4}");
            Require(s.SetTargetReplenishment(new("rep-ops", "vein-a", 2, 52, "ctrl", "reenable", 2, 3, 12)), "Re-enable failed.");
            AdvanceToTick(s, 55, ref batch);
            bool hasRegrown6 = s.TryGetTargetStock("vein-a", out int regrown6, out _);
            Require(hasRegrown6 && regrown6 == 6, $"Expected re-enabled target to regrow to 6, got {regrown6}.");

            s.Save();
        }

        // Clean reopen of pOps verifies attach & retire history replay does NOT corrupt stock or cadence phase (HIGH-1)
        using (var s = EngineSession.Connect(advCfg, pOps))
        {
            bool hasRetReopen = s.TryGetTargetStock("vein-ret", out int retReopen, out _);
            Require(hasRetReopen && retReopen == savedRetUnits, $"Reload inflated retired vein-ret from {savedRetUnits} to {retReopen}.");
            bool hasReopen55 = s.TryGetTargetStock("vein-a", out int va55, out _);
            Require(hasReopen55 && va55 == 6, $"Reload changed vein-a from 6 to {va55}.");
            long batch = s.ReadAutonomy(new()).Batch;
            AdvanceToTick(s, 57, ref batch);
            bool hasReopen57 = s.TryGetTargetStock("vein-a", out int va57, out _);
            Require(hasReopen57 && va57 == 6, $"Reload shifted attach/reenable phase early: {va57}.");
            AdvanceToTick(s, 58, ref batch);
            bool hasReopen58 = s.TryGetTargetStock("vein-a", out int va58, out _);
            Require(hasReopen58 && va58 == 8, $"Expected vein-a to regrow to 8 at tick 58 after reload, got {va58}.");
        }

        // Plain checkpoint detach reload test verifies detach replay does NOT credit frozen target (HIGH-1)
        string pDetPlain = Path.Combine(root, "rep-det-plain.sim");
        var plainDetCfg = new HostManifest(1, "rep-det", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        using (var s = EngineSession.Connect(plainDetCfg, pDetPlain))
        {
            s.BindActor(new("hk-d", "d", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 1));
            s.DefineResource(new("cell", 20));
            s.SupplyTarget(new("t-det", "cell", 2, 1) { RegenUnits = 2, RegenIntervalTicks = 5, RegenCap = 20 });
            s.SetupAutonomy(new([new("hub", [], ["t-det"])]));
            s.AddNeed(new("d", "energy", 100));
            s.EnrollActor(new("d", "hub", Threshold: 80));
            long batch = 0;
            AdvanceToTick(s, 5, ref batch);
            Require(s.TryGetTargetStock("t-det", out int td5, out _) && td5 == 4, $"Expected t-det=4 at tick 5, got {td5}.");
            s.ReviseHabitat(new(1, "detach", "hub", Other: "t-det"));
            AdvanceToTick(s, 20, ref batch);
            Require(s.TryGetTargetStock("t-det", out int td20, out _) && td20 == 4, $"Detached t-det regrew before save: {td20}.");
            s.Save();
        }
        using (var s = EngineSession.Connect(plainDetCfg, pDetPlain))
        {
            bool hasTdReload = s.TryGetTargetStock("t-det", out int tdReload, out _);
            Require(hasTdReload && tdReload == 4, $"Plain reopen of detached target corrupted stock: {tdReload}.");
        }

        // Manual Choose/Resolve mode replenishment check + cross-interval settlement (HIGH-2) + atomic SupplyTarget guard (LOW-2)
        using (var s = EngineSession.Connect(new HostManifest(1, "rep-man", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]),
                   Path.Combine(root, "rep-man.sim")))
        {
            s.BindActor(new("hk-m", "m", "worker"));
            s.BindActor(new("hk-m2", "m2", "worker"));
            s.BindActor(new("hk-m3", "m3", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 2));
            s.DefineResource(new("cell", 10));
            s.DefineAction(new("charge", 1, "cell", 2, 1, [new("energy", 30)]));
            s.SupplyTarget(new("pad", "cell", 1, 1) { RegenUnits = 1, RegenIntervalTicks = 2, RegenCap = 10 });
            s.SupplyTarget(new("pad2", "cell", 2, 1) { RegenUnits = 2, RegenIntervalTicks = 2, RegenCap = 2 });
            s.SupplyTarget(new("pad9", "cell", 9, 1) { RegenUnits = 2, RegenIntervalTicks = 2, RegenCap = 10 });
            s.SupplyTarget(new("padD", "cell", 2, 1) { RegenUnits = 2, RegenIntervalTicks = 2, RegenCap = 10 });
            s.AddNeed(new("m", "energy", 50));
            s.AddNeed(new("m2", "energy", 50));
            s.AddNeed(new("m3", "energy", 50));

            // Case A: Choose at 0 -> Resolve(true) at 2 (crosses interval, cap=2) -> must NOT leak 2 phantom units
            var dA0 = s.ChooseAction(new("m2", 1, 0, [new("pad2")]));
            Require(dA0.State == "pending" && dA0.Intent != null, "Expected pad2 pending at tick 0.");
            // Case B: Choose on pad9 at 0 -> Resolve(true) at 2 (min(10, 9+2) - 2 == 8)
            var dB0 = s.ChooseAction(new("m3", 1, 0, [new("pad9")]));
            Require(dB0.State == "pending" && dB0.Intent != null, "Expected pad9 pending at tick 0.");
            // Case C: Choose on padD at 0 -> Resolve(false) at 2 -> must preserve 2+2=4 units and LastTick=2
            var d0 = s.ChooseAction(new("m", 1, 0, [new("padD")]));
            Require(d0.State == "pending" && d0.Intent != null, "Expected padD pending at tick 0.");

            s.ResolveAction(new("m2", dA0.Intent!.IntentId, 2, true));
            bool hasPad2End = s.TryGetTargetStock("pad2", out int pad2Units, out int pad2Res);
            Require(hasPad2End && pad2Units == 0 && pad2Res == 0, $"Expected pad2=(0,0) at tick 2, got ({pad2Units},{pad2Res}).");
            Require(s.ChooseAction(new("m2", 2, 2, [new("pad2")])).State == "idle", "pad2 leaked phantom units at tick 2.");

            s.ResolveAction(new("m3", dB0.Intent!.IntentId, 2, true));
            bool hasPad9End = s.TryGetTargetStock("pad9", out int pad9Units, out int pad9Res);
            Require(hasPad9End && pad9Units == 8 && pad9Res == 0, $"Expected pad9=(8,0) at tick 2, got ({pad9Units},{pad9Res}).");

            s.ResolveAction(new("m", d0.Intent!.IntentId, 2, false));
            bool hasPadDEnd = s.TryGetTargetStock("padD", out int padDUnits, out int padDRes);
            Require(hasPadDEnd && padDUnits == 4 && padDRes == 0 && s.ReadBehavior(new(TargetId: "padD")).Stock!.Units == 4,
                $"Expected padD=(4,0) on declined cross-interval settle, got ({padDUnits},{padDRes}).");

            // pad was 1 at tick 0, now 2 at tick 2 -> Consume it and also verify rejected SupplyTarget leaves zero side effects (LOW-2)
            var dPadIdle = s.ChooseAction(new("m2", 3, 2, [new("pad")]));
            Require(dPadIdle.State == "pending" && dPadIdle.Intent != null, "Tick 2 pad should replenish to 2 and succeed.");
            s.ResolveAction(new("m2", dPadIdle.Intent!.IntentId, 3, true));
            Require(s.TryGetTargetStock("pad", out int padEnd, out _) && padEnd == 0, $"Expected padEnd=0, got {padEnd}");

            // Advance to tick 4 via idle check on pad (1 < 2), then verify rejected SupplyTarget is atomic (LOW-2)
            var dPadAt4 = s.ChooseAction(new("m2", 4, 4, [new("pad")]));
            Require(dPadAt4.State == "idle", $"Expected pad=1 < 2 at tick 4 to be idle, got {dPadAt4.State}.");
            Reject<ArgumentException>(() => s.SupplyTarget(new("pad9", "cell", 1, 2)), "capacity exceeded");
            Reject<ArgumentException>(() => s.SupplyTarget(new("padD", "cell", 5, 2)), "capacity exceeded");
            Require(s.SupplyTarget(new("padD", "cell", 4, 2)), "Expected valid SupplyTarget rev 2 after rejected over-cap attempt.");
            bool hasPadDMax = s.TryGetTargetStock("padD", out int padDMax, out _);
            Require(hasPadDMax && padDMax == 10, $"Expected padD=10 after materialized SupplyTarget, got {padDMax}.");
        }

        // Tamper rejection on Replenishment
        string tBadRep = Path.Combine(root, "rep-tamper.sim");
        WriteTamperedCheckpoint(tBadRep, "br2", pOps, r =>
        {
            r["behavior"]!["targets"]![0]!["replenishment"] = new JsonObject
            {
                ["regenUnits"] = 0,
                ["regenIntervalTicks"] = 5,
                ["regenCap"] = 10,
                ["lastTick"] = 0
            };
        });
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(advCfg, tBadRep); });

        string tStaleLastTick = Path.Combine(root, "rep-tamper-lasttick.sim");
        WriteTamperedCheckpoint(tStaleLastTick, "br2", pOps, r =>
        {
            var veinNode = r["behavior"]!["targets"]!.AsArray()
                .First(n => n!["last"]!["targetId"]!.GetValue<string>() == "vein-a")!;
            veinNode["replenishment"]!["lastTick"] = 45;
        });
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(advCfg, tStaleLastTick); });
    }
}
