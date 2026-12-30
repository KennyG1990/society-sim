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

[RunsAlone]
internal static class SensorContactsContract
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
        bool includeSensors = true)
    {
        string[] enable = includeSensors
            ? ["identity", "sensors", .. (extraModules ?? [])]
            : ["identity", .. (extraModules ?? [])];
        string[] provides = ["actorIds", .. (extraProvides ?? [])];
        return new(1, world, provides, enable) { Judgment = "exact", CheckpointEncoding = encoding };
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

    public static void Check(string root)
    {
        CheckCatalogAndOptOutParity(root);
        CheckFidelityValidationAndReplay(root);
        CheckClosedFormAgingAndPolicyReanchor(root);
        CheckCleanSweepsAndRegionSynergy(root);
        CheckSharingAndCrossAffiliationIsolation(root);
        CheckBehaviorAutonomyPacketsDialogueInspectorAndDeltas(root);
        CheckPersistenceParkingForksLifecycleAndTamper(root);
        CheckRound2RegressionFixes(root);
        CheckLongHorizonRolloverAndTamper(root);
        CheckDefaultCleanSweepAndVillagerMeals(root);
        CheckDecisionPacketContactCaps(root);
        CheckGlobalPolicyWakesAfterSweeps(root);
        CheckDroppedSweepWakes(root);
        CheckDroppedTrackWakes(root);
        CheckScopedStatusAndPerformance(root);
        Console.WriteLine("PASS: SensorContacts (#261 V6-S3) fidelity, closed-form aging, sweeps, sharing, zero-leak POV barrier, parity & tamper checks.");
    }

    private static void CheckCatalogAndOptOutParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("sensors", out var cap) && cap.Module == "sensors" && cap.Version == 1,
            "Missing sensors v1 capability.");
        var spec = ModuleCatalog.Describe().Single(m => m.Id == "sensors");
        Require(spec.RequiresModules!.SequenceEqual(["identity"]), "Unexpected sensors module dependencies.");
        Require(spec.Owns.Order(StringComparer.Ordinal).SequenceEqual(["epistemicVisibility", "sensorContacts"]),
            "Unexpected sensors module ownership.");

        var planBad = ModuleCatalog.Check(new(1, "w-bad", [], ["sensors"]));
        Require(!planBad.Ready && planBad.Problems.Any(p => p.Module == "sensors" && p.Code == "missingModule"),
            "sensors must require identity.");

        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string s1 = Path.Combine(root, $"opt-{tag}-1.sim");
            string s2 = Path.Combine(root, $"opt-{tag}-2.sim");
            var mf = Manifest($"w-opt-{tag}", ["behavior", "deliberation"], ["opportunities", "actionOutcomes"], enc, includeSensors: false);
            foreach (string slot in new[] { s1, s2 })
            {
                using var s = EngineSession.Connect(mf, slot);
                s.DefineNeed(new("energy", 100, 1));
                s.DefineResource(new("cell", 100));
                s.DefineAction(new("recharge", 1, "cell", 1, 1, [new("energy", 10)]));
                s.BindActor(new("hk-a1", "a1", "surveyor", Affiliations: ["guild-a"]));
                s.AddNeed(new("a1", "energy", 50));
                s.SupplyTarget(new("t1", "cell", 5, 1));
                var pkt = s.PrepareDecision(new("a1", 0));
                Require(pkt.VisibleContacts == null, "Disabled sensors populated DecisionPacket.VisibleContacts.");
                var insp = s.InspectActor(new("a1", View: "actor"));
                Require(insp.Epistemic.SensorContacts == null, "Disabled sensors populated ActorEpistemicSection.SensorContacts.");
                s.Save();
            }
            byte[] b1 = File.ReadAllBytes(s1);
            byte[] b2 = File.ReadAllBytes(s2);
            Require(b1.SequenceEqual(b2), "Opt-out saves must be byte-identical.");
            var jsonRoot = ReadCheckpointRoot(s1);
            Require(!jsonRoot.ContainsKey("sensors"), "Opt-out checkpoint must omit sensors field.");
        }

        // Opt-out session preserves unmodified Learn behavior for intelligence cards using sensors/ prefix
        string sMemOpt = Path.Combine(root, "opt-learn-sensors.sim");
        var mfMemOpt = Manifest("w-opt-learn", ["memory", "retrieval"], ["witnesses"], includeSensors: false);
        using (var so = EngineSession.Connect(mfMemOpt, sMemOpt))
        {
            so.BindActor(new("hk-o1", "o1", "surveyor", Affiliations: ["guild-a"]));
            Require(so.Learn(new("sensors/host-card-1", "intelligence", "reported", "host", 0, "Host card allowed without sensors.", ["o1"])),
                "Opt-out session must permit custom intelligence cards with sensors/ prefix.");
        }
    }

    private static void CheckFidelityValidationAndReplay(string root)
    {
        string slot = Path.Combine(root, "sensor-val.sim");
        var mf = Manifest("w-val");
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("hk-obs-a", "obs-a", "surveyor", Affiliations: ["guild-a"]));
        s.BindActor(new("hk-obs-b", "obs-b", "surveyor", Affiliations: ["guild-b"]));
        s.BindActor(new("hk-dep", "obs-dep", "surveyor", Affiliations: ["guild-a"]));
        s.RecordLifecycle(new("lc-1", 0, "obs-dep", "arrive", HomeSite: "outpost-1"));
        s.RecordLifecycle(new("lc-2", 0, "obs-dep", "migrate"));

        Reject<ArgumentException>(() => s.ReportSensorDetection(new("e-bad-1", 0, "trk-x", "guild-a", "contact", 0, SiteId: "outpost-1")), "1..100");
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("e-bad-2", 0, "trk-x", "guild-a", "contact", 50)), "siteId or regionId");
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("e-bad-3", 0, "trk-x", "guild-a", "contact", 50, SiteId: "outpost-1", SubjectId: "subj-1")), "identified");
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("e-bad-4", 0, "trk-x", "guild-a", "signature", 50, SiteId: "outpost-1")), "signature");
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("e-bad-5", 0, "trk-x", "guild-a", "classified", 50, SiteId: "outpost-1")), "category");
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("e-bad-6", 0, "trk-x", "guild-a", "identified", 50, SiteId: "outpost-1")), "subjectId");
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("e-bad-7", 0, "trk-x", "guild-a", "contact", 50, SiteId: "outpost-1", ObserverActorId: "obs-b")), "affiliation");
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("e-bad-8", 0, "trk-x", "guild-a", "contact", 50, SiteId: "outpost-1", ObserverActorId: "obs-dep")), "Departed");
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("e-bad-9", 0, new string('t', 241), "guild-a", "contact", 50, SiteId: "outpost-1")), "240");

        var det1 = new SensorDetectionRequest(
            "det-1", 2, "trk-sig", "guild-a", "signature", 85,
            SiteId: "site-north", Signature: "acoustic-04", EstimatedCount: 3, ObserverActorId: "obs-a",
            Properties: [new("bearing", "045"), new("altitude", "high")]);
        Require(s.ReportSensorDetection(det1), "Expected initial detection.");
        Require(!s.ReportSensorDetection(det1), "Expected idempotent replay false.");
        Reject<InvalidOperationException>(() => s.ReportSensorDetection(det1 with { Confidence = 86 }), "Conflicting");
        Reject<InvalidOperationException>(() =>
            s.ReportSensorDetection(new("det-bad-aff", 2, "trk-sig", "guild-b", "contact", 70, SiteId: "site-north")),
            "another affiliation");
    }

    private static void CheckClosedFormAgingAndPolicyReanchor(string root)
    {
        // Exact closed-form sparse-vs-dense equivalence and policy re-anchoring
        string slotDense = Path.Combine(root, "age-dense.sim");
        string slotSparse = Path.Combine(root, "age-sparse.sim");
        var mf = Manifest("w-age");

        void Seed(EngineSession s)
        {
            s.BindActor(new("hk-a", "obs-a", "surveyor", Affiliations: ["aff-a"]));
            s.BindActor(new("hk-b", "obs-b", "surveyor", Affiliations: ["aff-b"]));
            Require(s.ReportSensorDetection(new("det-a1", 0, "trk-a1", "aff-a", "identified", 80, SiteId: "s-1", SubjectId: "tgt-1", SubjectKind: "target", ObserverActorId: "obs-a")),
                "det-a1 failed");
            Require(s.ReportSensorDetection(new("det-a2", 0, "trk-a2", "aff-a", "classified", 62, SiteId: "s-2", Category: "vessel", ObserverActorId: "obs-a")),
                "det-a2 failed");
            Require(s.SetSensorPolicy(new("pol-b", 0, AffiliationId: "aff-b", StaleAfterTicks: 6, LostAfterTicks: 15, ConfidenceDecayPerTick: 5, StaleConfidenceThreshold: 40, LostConfidenceThreshold: 10)),
                "pol-b failed");
            Require(s.ReportSensorDetection(new("det-b1", 0, "trk-b1", "aff-b", "signature", 75, SiteId: "s-3", Signature: "sig-b", ObserverActorId: "obs-b")),
                "det-b1 failed");
        }

        SensorStatusView denseEnd, sparseEnd;
        using (var sd = EngineSession.Connect(mf, slotDense))
        {
            Seed(sd);
            // trk-a2 conf=62 decay=2 -> conf<=50 at dt=6 (tick 6, conf=50 -> stale trigger confidence)
            // trk-a2 conf=62 decay=2 -> conf<=10 at dt=26 (tick 26, lost trigger confidence)
            // trk-a1 age=10 -> tick 10 stale (trigger age, conf=60), age=30 -> tick 30 lost (trigger age)
            // trk-b1 decay=5, age=6 -> tick 6 stale (conf=45), conf<=10 at dt=13 (tick 13 -> lost)
            for (int t = 1; t <= 32; t++)
            {
                if (t == 12)
                {
                    // Relax aff-a threshold at tick 12: trk-a1 is ALREADY stale, must stay stale (monotonic)!
                    sd.SetSensorPolicy(new("pol-a-relax", 12, AffiliationId: "aff-a", StaleAfterTicks: 25, StaleConfidenceThreshold: 30, LostAfterTicks: 30));
                }
                sd.AdvanceSensors(new($"adv-{t}", t));
            }
            denseEnd = sd.SensorStatus(new(IncludeHistory: true));
            sd.Save();
        }

        using (var ss = EngineSession.Connect(mf, slotSparse))
        {
            Seed(ss);
            var res1 = ss.AdvanceSensors(new("adv-jump-12", 12));
            Require(res1.Transitions.Any(x => x.TrackId == "trk-a2" && x.NewState == "stale" && x.Trigger == "confidence" && x.Tick == 6 && x.Confidence == 50),
                "Missing trk-a2 confidence stale transition.");
            Require(res1.Transitions.Any(x => x.TrackId == "trk-a1" && x.NewState == "stale" && x.Trigger == "age" && x.Tick == 10 && x.Confidence == 60),
                "Missing trk-a1 age stale transition.");
            Require(res1.Transitions.Any(x => x.TrackId == "trk-b1" && x.NewState == "stale" && x.Trigger == "age" && x.Tick == 6 && x.Confidence == 45),
                "Missing trk-b1 stale transition.");
            ss.SetSensorPolicy(new("pol-a-relax", 12, AffiliationId: "aff-a", StaleAfterTicks: 25, StaleConfidenceThreshold: 30, LostAfterTicks: 30));
            var res2 = ss.AdvanceSensors(new("adv-jump-32", 32));
            Require(res2.Transitions.Any(x => x.TrackId == "trk-b1" && x.NewState == "lost" && x.Trigger == "confidence" && x.Tick == 13),
                "Missing trk-b1 confidence lost transition.");
            Require(res2.Transitions.Any(x => x.TrackId == "trk-a2" && x.NewState == "lost" && x.Trigger == "confidence" && x.Tick == 26),
                "Missing trk-a2 confidence lost transition.");
            Require(res2.Transitions.Any(x => x.TrackId == "trk-a1" && x.NewState == "lost" && x.Trigger == "age" && x.Tick == 30),
                "Missing trk-a1 age lost transition.");
            sparseEnd = ss.SensorStatus(new(IncludeHistory: true));
            ss.Save();
        }

        Require(denseEnd.Tick == sparseEnd.Tick && denseEnd.TransitionSequence == sparseEnd.TransitionSequence,
            "Sparse-vs-dense transition sequence or tick diverged.");
        Require(denseEnd.Tracks.Length == sparseEnd.Tracks.Length, "Track count diverged.");
        for (int i = 0; i < denseEnd.Tracks.Length; i++)
        {
            var dt = denseEnd.Tracks[i];
            var st = sparseEnd.Tracks[i];
            Require(dt.TrackId == st.TrackId && dt.State == st.State && dt.Confidence == st.Confidence &&
                    dt.LastStateChangeTick == st.LastStateChangeTick,
                $"Sparse-vs-dense track divergence on {dt.TrackId}: {dt} vs {st}.");
        }
        Require(denseEnd.RecentTransitions!.SequenceEqual(sparseEnd.RecentTransitions!),
            "Sparse-vs-dense RecentTransitions diverged.");

        using var checkReload = EngineSession.Connect(mf, slotSparse);
        var a1 = checkReload.SensorStatus().Tracks.Single(t => t.TrackId == "trk-a1");
        Require(a1.State == "lost" && a1.Confidence == 0 && a1.LastStateChangeTick == 30, "Lost state not persisted cleanly.");

        // Historical query fidelity (H1): relay penalty preservation, prior policy spans, and no future LastStateChangeTick leak
        string slotHist = Path.Combine(root, "age-history.sim");
        using (var sh = EngineSession.Connect(mf, slotHist))
        {
            sh.BindActor(new("hk-a", "obs-a", "surveyor", Affiliations: ["aff-a"]));
            sh.BindActor(new("hk-b", "obs-b", "surveyor", Affiliations: ["aff-b"]));
            sh.ReportSensorDetection(new("d-orig", 0, "trk-src", "aff-a", "identified", 90,
                SiteId: "s-1", SubjectId: "tgt-1", ObserverActorId: "obs-a"));
            sh.ReportSensorDetection(new("d-pol", 0, "trk-pol", "aff-a", "contact", 80, SiteId: "s-2"));
            // Share at tick 4: 90 - 4*2 - 20 = 62 confidence at ReceivedTick=4
            sh.ShareSensorTrack(new("sh-hist", 4, "trk-src", "trk-rel", "aff-a", "aff-b",
                SenderActorId: "obs-a", RecipientActorId: "obs-b", ConfidencePenalty: 20));
            // Policy updates at tick 10 (aff-b) and tick 12 (aff-a tightening LostAfterTicks=5)
            sh.SetSensorPolicy(new("pol-b-10", 10, AffiliationId: "aff-b", LostAfterTicks: 14, ConfidenceDecayPerTick: 2));
            sh.SetSensorPolicy(new("pol-a-12", 12, AffiliationId: "aff-a", StaleAfterTicks: 3, LostAfterTicks: 5));

            // Pre-AnchorTick query on shared track preserves relay penalty (62 - (6-4)*2 = 58, NOT 90 - 12 = 78)
            var bAt3 = sh.QuerySensorContacts(new(ActorId: "obs-b", AsOfTick: 3));
            Require(bAt3.Contacts.Length == 0, "Shared track leaked before ReceivedTick=4.");
            var bAt6 = sh.QuerySensorContacts(new(ActorId: "obs-b", AsOfTick: 6)).Contacts.Single();
            Require(bAt6.State == "confirmed" && bAt6.Confidence == 58 && bAt6.LastStateChangeTick == 4,
                $"Shared historical query corrupted relay confidence/state: {bAt6}.");

            // Pre-policy historical query on tightened aff-a track evaluates under pre-12 policy, not retroactively lost at tick 5
            var aAt8 = sh.QuerySensorContacts(new(ActorId: "obs-a", AsOfTick: 8, IncludeLost: true)).Contacts
                .Single(c => c.TrackId == "trk-pol");
            Require(aAt8.State == "confirmed", $"Tightened policy leaked retroactively to tick 8: {aAt8}.");
            var aAt12 = sh.QuerySensorContacts(new(ActorId: "obs-a", AsOfTick: 12, IncludeLost: true)).Contacts
                .Single(c => c.TrackId == "trk-pol");
            Require(aAt12.State == "lost" && aAt12.LastStateChangeTick == 12, $"Policy-induced loss tick wrong: {aAt12}.");
            sh.Save();
        }
        using (var shReload = EngineSession.Connect(mf, slotHist))
        {
            var bAt6R = shReload.QuerySensorContacts(new(ActorId: "obs-b", AsOfTick: 6)).Contacts.Single();
            Require(bAt6R.Confidence == 58 && bAt6R.LastStateChangeTick == 4, "Prior policy spans lost on reload.");
        }

        // Refreshed track -> stale -> policy relax -> disproven: historical queries stay exact without future LastStateChangeTick leaks
        string slotHist2 = Path.Combine(root, "age-history-ref.sim");
        using (var sh2 = EngineSession.Connect(mf, slotHist2))
        {
            sh2.BindActor(new("hk-a", "obs-a", "surveyor", Affiliations: ["aff-a"]));
            sh2.ReportSensorDetection(new("d-r0", 0, "trk-ref", "aff-a", "contact", 80, SiteId: "s-ref"));
            sh2.ReportSensorDetection(new("d-r4", 4, "trk-ref", "aff-a", "contact", 85, SiteId: "s-ref")); // confirmed since tick 0
            sh2.AdvanceSensors(new("adv-15", 15)); // becomes stale at 4 + 10 = 14
            sh2.SetSensorPolicy(new("pol-rlx", 15, AffiliationId: "aff-a", StaleAfterTicks: 25)); // monotonic stale=14
            sh2.ReportAreaSweep(new("sw-20", 20, "aff-a", SiteId: "s-ref")); // becomes disproven at 20

            var q8 = sh2.QuerySensorContacts(new(ActorId: "obs-a", AsOfTick: 8, IncludeDisproven: true)).Contacts.Single();
            Require(q8.State == "confirmed" && q8.LastStateChangeTick == 0 && q8.Confidence == 77,
                $"Historical confirmed query leaked future state tick: {q8}.");
            var q17 = sh2.QuerySensorContacts(new(ActorId: "obs-a", AsOfTick: 17, IncludeDisproven: true)).Contacts.Single();
            Require(q17.State == "stale" && q17.LastStateChangeTick == 14,
                $"Post-relax historical query failed to stay stale after later disproof: {q17}.");
            sh2.Save();
        }

        // P1: 2-step policy-stale span ([0,5) confirmed -> [5,8) policy-stale at 5 -> relax at 8 -> reload succeeds!)
        string slotSpanReload = Path.Combine(root, "age-span-reload.sim");
        using (var sp = EngineSession.Connect(mf, slotSpanReload))
        {
            sp.BindActor(new("hk-a", "obs-a", "surveyor", Affiliations: ["aff-a"]));
            sp.ReportSensorDetection(new("d-sp", 0, "trk-sp", "aff-a", "contact", 90, SiteId: "s-sp"));
            sp.SetSensorPolicy(new("pol-sp-5", 5, AffiliationId: "aff-a", StaleAfterTicks: 3, LostAfterTicks: 30));
            sp.SetSensorPolicy(new("pol-sp-8", 8, AffiliationId: "aff-a", StaleAfterTicks: 20, LostAfterTicks: 30));
            sp.Save();
        }
        using (var spR = EngineSession.Connect(mf, slotSpanReload))
        {
            var q3 = spR.QuerySensorContacts(new(ActorId: "obs-a", AsOfTick: 3)).Contacts.Single();
            var q6 = spR.QuerySensorContacts(new(ActorId: "obs-a", AsOfTick: 6)).Contacts.Single();
            Require(q3.State == "confirmed", $"Expected confirmed at tick 3 across multi-span reload, got {q3}.");
            Require(q6.State == "stale" && q6.LastStateChangeTick == 5,
                $"Expected stale since tick 5 across multi-span reload, got {q6}.");
        }

        // P2: Post-loss policy relaxation reload & historical accuracy before LostAtTick
        string slotPostLoss = Path.Combine(root, "age-post-loss.sim");
        using (var sl = EngineSession.Connect(mf, slotPostLoss))
        {
            sl.BindActor(new("hk-a", "obs-a", "surveyor", Affiliations: ["aff-a"]));
            sl.SetSensorPolicy(new("pol-l0", 0, AffiliationId: "aff-a", StaleAfterTicks: 4, LostAfterTicks: 10));
            sl.ReportSensorDetection(new("d-l0", 0, "trk-l", "aff-a", "contact", 90, SiteId: "s-l"));
            sl.AdvanceSensors(new("adv-10", 10)); // lost at 10 under pre-15 policy
            sl.SetSensorPolicy(new("pol-l15", 15, AffiliationId: "aff-a", StaleAfterTicks: 30, LostAfterTicks: 100));
            sl.Save();
        }
        using (var slR = EngineSession.Connect(mf, slotPostLoss))
        {
            var q6 = slR.QuerySensorContacts(new(ActorId: "obs-a", AsOfTick: 6, IncludeLost: true)).Contacts.Single();
            var q10 = slR.QuerySensorContacts(new(ActorId: "obs-a", AsOfTick: 10, IncludeLost: true)).Contacts.Single();
            Require(q6.State == "stale" && q6.LastStateChangeTick == 4,
                $"Post-loss policy relaxation leaked into historical tick 6: {q6}.");
            Require(q10.State == "lost" && q10.LastStateChangeTick == 10,
                $"Expected lost at tick 10 across post-loss relaxation reload, got {q10}.");
        }
    }

    private static void CheckCleanSweepsAndRegionSynergy(string root)
    {
        string slot = Path.Combine(root, "sensor-sweeps.sim");
        var mf = Manifest("w-sweeps", ["regions", "memory"], ["witnesses"]);
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("hk-a", "obs-a", "surveyor", Affiliations: ["aff-a"], Capabilities: ["witness"]));
        s.BindActor(new("hk-b", "obs-b", "surveyor", Affiliations: ["aff-b"], Capabilities: ["witness"]));
        s.DefineRegion(new("reg-def", 0, "sector-west", SiteIds: ["site-w1", "site-w2"]));
        s.DefineRegion(new("reg-def-2", 0, "sector-east", SiteIds: ["site-e1"]));

        // Reject invalid region / mismatched or unbound site->region bindings before advancing clock (L1)
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("det-badreg", 5, "t-bad", "aff-a", "contact", 80, RegionId: "no-such-region")));
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("det-mismatch", 5, "t-bad", "aff-a", "contact", 80, SiteId: "site-w1", RegionId: "sector-east")));
        Reject<ArgumentException>(() => s.ReportSensorDetection(new("det-unbound", 5, "t-bad", "aff-a", "contact", 80, SiteId: "site-unbound", RegionId: "sector-west")), "not bound");
        Reject<ArgumentException>(() => s.ReportAreaSweep(new("sw-unbound", 5, "aff-a", SiteId: "site-unbound", RegionId: "sector-west")), "not bound");

        s.ReportSensorDetection(new("d1", 1, "trk-w1-a", "aff-a", "classified", 90, SiteId: "site-w1", Category: "carrier", ObserverActorId: "obs-a"));
        s.ReportSensorDetection(new("d2", 1, "trk-w2-a", "aff-a", "classified", 85, SiteId: "site-w2", Category: "beacon", ObserverActorId: "obs-a"));
        s.ReportSensorDetection(new("d3", 1, "trk-w1-b", "aff-b", "classified", 90, SiteId: "site-w1", Category: "carrier", ObserverActorId: "obs-b"));

        // Category-filtered sweep for aff-a at site-w1 does NOT record unfiltered coverage and leaves beacon & aff-b intact
        var catSweep = s.ReportAreaSweep(new("sw-cat", 3, "aff-a", SiteId: "site-w1", CategoryFilter: "beacon", ObserverActorId: "obs-a"));
        Require(catSweep.DisprovenTrackIds.Length == 0, "Category-filtered sweep should not disprove carrier.");

        // Rival sweep at region sector-west disproves aff-b track, NEVER aff-a tracks
        var rivalSweep = s.ReportAreaSweep(new("sw-b", 4, "aff-b", RegionId: "sector-west", ObserverActorId: "obs-b"));
        Require(rivalSweep.DisprovenTrackIds.SequenceEqual(["trk-w1-b"]), "Rival sweep should only disprove aff-b.");
        var aVisibleAt4 = s.QuerySensorContacts(new(AffiliationId: "aff-a"));
        Require(aVisibleAt4.Contacts.Length == 2, "Rival sweep must not disprove aff-a contacts.");

        // Affiliation aff-a region sweep preserving trk-w1-a in observedTrackIds -> disproves trk-w2-a at bound site-w2!
        var aSweep = s.ReportAreaSweep(new("sw-a", 5, "aff-a", RegionId: "sector-west", ObservedTrackIds: ["trk-w1-a"], ObserverActorId: "obs-a"));
        Require(aSweep.DisprovenTrackIds.SequenceEqual(["trk-w2-a"]), "Expected bound site track trk-w2-a disproven by region sweep.");
        Require(s.ReportAreaSweep(new("sw-a", 5, "aff-a", RegionId: "sector-west", ObservedTrackIds: ["trk-w1-a"], ObserverActorId: "obs-a")).Applied == false,
            "Expected idempotent sweep replay.");
        Reject<InvalidOperationException>(() => s.ReportAreaSweep(new("sw-a", 5, "aff-a", RegionId: "sector-west", ObserverActorId: "obs-a")));

        // Check visibility & query response for disproven
        var visW2 = s.EvaluateSensorVisibility(new(ActorId: "obs-a", SiteId: "site-w2"));
        Require(!visW2.Visible && visW2.Reason == "disproven", "Expected disproven visibility reason after clean sweep.");
        var qAll = s.QuerySensorContacts(new(AffiliationId: "aff-a", IncludeDisproven: true));
        Require(qAll.Contacts.Single(c => c.TrackId == "trk-w2-a") is { State: "disproven", DisprovenAtTick: 5, DisprovenByEventId: "sw-a" },
            "Expected disproven metadata preserved.");

        // H2.1 + M3.1 + M3.2: Personal sightings retain SiteId across null-SiteId / RegionId queries & multi-sweep history, no cross-site over-invalidation
        s.SetSensorPolicy(new("pol-untracked-w", 6, AffiliationId: "aff-a", SweepDisprovesUntrackedSightings: true));
        s.Observe(new("mem-w2", 6, "Saw target tgt-m at site-w2.", ["obs-a"], Site: "site-w2", Kind: "sighting", Subject: "tgt-m"));
        s.Observe(new("mem-e1", 6, "Saw target tgt-e at site-e1.", ["obs-a"], Site: "site-e1", Kind: "sighting", Subject: "tgt-e"));
        Require(s.EvaluateSensorVisibility(new(ActorId: "obs-a", SubjectId: "tgt-m", AsOfTick: 6)).Visible, "Pre-sweep sighting should be visible.");
        // First sweep at tick 10 (west), cross-site disproof at 11..12 (site-w1 only), second sweep at tick 20 (site-w2)
        s.ReportAreaSweep(new("sw-w2-10", 10, "aff-a", SiteId: "site-w2", ObserverActorId: "obs-a"));
        s.ReportSensorDetection(new("d-xe", 11, "trk-xe-w1", "aff-a", "identified", 80, SiteId: "site-w1", SubjectId: "tgt-e"));
        s.ReportAreaSweep(new("sw-w1-12", 12, "aff-a", SiteId: "site-w1", ObserverActorId: "obs-a"));
        s.ReportAreaSweep(new("sw-w2-20", 20, "aff-a", SiteId: "site-w2", ObserverActorId: "obs-a"));
        // Querying SubjectId without SiteId at AsOfTick=15 STILL sees tick-10 disproof (not masked by tick-20 sweep or missing SiteId!)
        var visNullSite = s.EvaluateSensorVisibility(new(ActorId: "obs-a", SubjectId: "tgt-m", AsOfTick: 15));
        Require(!visNullSite.Visible && visNullSite.Reason == "disproven",
            $"Null-SiteId visibility bypassed sweep or failed multi-sweep history: {visNullSite}.");
        var visRegOnly = s.EvaluateSensorVisibility(new(ActorId: "obs-a", RegionId: "sector-west", AsOfTick: 15));
        Require(!visRegOnly.Visible && visRegOnly.Reason == "disproven",
            $"RegionId-only visibility bypassed sweep coverage: {visRegOnly}.");
        // Disproven track of tgt-e at site-w1 does NOT invalidate independent sighting of tgt-e at site-e1 (M3.1)
        var visCrossSite = s.EvaluateSensorVisibility(new(ActorId: "obs-a", SubjectId: "tgt-e", SiteId: "site-e1", AsOfTick: 15));
        Require(visCrossSite.Visible && visCrossSite.OwnObservation, "Cross-site sweep falsely invalidated sighting at site-e1.");
    }

    private static void CheckSharingAndCrossAffiliationIsolation(string root)
    {
        string slot = Path.Combine(root, "sensor-share.sim");
        var mf = Manifest("w-share");
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("hk-a", "a1", "analyst", Affiliations: ["aff-a"]));
        s.BindActor(new("hk-b", "b1", "analyst", Affiliations: ["aff-b"]));
        s.BindActor(new("hk-c", "c1", "analyst", Affiliations: ["aff-c"]));

        s.ReportSensorDetection(new("d1", 2, "trk-orig", "aff-a", "identified", 90,
            SiteId: "hub-alpha", SubjectId: "tgt-99", SubjectKind: "target", ObserverActorId: "a1", Summary: "High-energy beacon."));

        // Advance to tick 5 (aff-a confidence becomes 90 - 3*2 = 84) and share with penalty 15 -> 69
        Require(s.ShareSensorTrack(new("sh-1", 5, "trk-orig", "trk-relayed", "aff-a", "aff-b",
            SenderActorId: "a1", RecipientActorId: "b1", ConfidencePenalty: 15)), "Expected share succeed.");
        Require(!s.ShareSensorTrack(new("sh-1", 5, "trk-orig", "trk-relayed", "aff-a", "aff-b",
            SenderActorId: "a1", RecipientActorId: "b1", ConfidencePenalty: 15)), "Expected share idempotent false.");

        // Historical POV: aff-b cannot see trk-relayed BEFORE ReceivedTick (5), but can see at >= 5
        var bAt4 = s.QuerySensorContacts(new(ActorId: "b1", AsOfTick: 4));
        Require(bAt4.Contacts.Length == 0, "Future shared track leaked before ReceivedTick.");
        var bAt5 = s.QuerySensorContacts(new(ActorId: "b1", AsOfTick: 5));
        Require(bAt5.Contacts.Length == 1 && bAt5.Contacts[0] is
        {
            TrackId: "trk-relayed",
            Confidence: 69,
            FirstObservedTick: 2,
            LastObservedTick: 2,
            ReceivedTick: 5,
            Hops: 1,
            SharedFromAffiliationId: "aff-a",
            OriginTrackId: "trk-orig",
            ObserverActorId: null
        }, "Unexpected shared track view fields.");

        // aff-c sees ZERO tracks
        Require(s.QuerySensorContacts(new(ActorId: "c1")).Contacts.Length == 0, "Cross-affiliation leak to aff-c.");
        Require(!s.EvaluateSensorVisibility(new(ActorId: "c1", SubjectId: "tgt-99")).Visible, "Visibility leaked to aff-c.");

        // Sharing preserves age: aff-b default LostAfterTicks=30 counts from LastObservedTick=2, so it expires at 32 (not 35)!
        var bAt31 = s.QuerySensorContacts(new(ActorId: "b1", AsOfTick: 31));
        var bAt32 = s.QuerySensorContacts(new(ActorId: "b1", AsOfTick: 32));
        Require(bAt31.Contacts.Length == 1 && bAt32.Contacts.Length == 0, "Shared track failed to preserve original observation age.");

        // Independent sweep of aff-b leaves aff-a's original track intact
        var sweepB = s.ReportAreaSweep(new("sw-b", 6, "aff-b", SiteId: "hub-alpha", ObserverActorId: "b1"));
        Require(sweepB.DisprovenTrackIds.SequenceEqual(["trk-relayed"]), "Sweep should disprove aff-b track only.");
        Require(s.EvaluateSensorVisibility(new(ActorId: "a1", SubjectId: "tgt-99")).Visible, "Sweep of aff-b disproved aff-a track.");
    }

    private static void CheckBehaviorAutonomyPacketsDialogueInspectorAndDeltas(string root)
    {
        // Part A: Manual Behavior + DecisionPackets + Retrieval/Dialogue + Inspector + DeltaFeed zero-leak
        string slotA = Path.Combine(root, "sensor-epistemic-a.sim");
        var mfA = Manifest("w-epi-a", ["behavior", "deliberation", "memory", "retrieval"],
            ["opportunities", "actionOutcomes", "witnesses"]);
        using (var s = EngineSession.Connect(mfA, slotA))
        {
            var df = s.BeginDeltaFeed(new DeltaFeedOptions(64, Categories: ["sensors"], IncludePrivate: false));
            Require(df.Active, "Delta feed inactive.");

            s.DefineNeed(new("need-x", 100, 1, 10));
            s.DefineResource(new("res-x", 100));
            s.DefineAction(new("act-x", 1, "res-x", 1, 1, [new("need-x", 20)]));

            s.BindActor(new("hk-a1", "a1", "agent", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            s.BindActor(new("hk-a2", "a2", "agent", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            s.BindActor(new("hk-b1", "b1", "agent", Affiliations: ["aff-b"], Capabilities: ["witness"]));
            s.BindActor(new("hk-u1", "u1", "agent", Affiliations: ["aff-b"], Capabilities: ["witness"]));

            s.AddNeed(new("a1", "need-x", 40));
            s.AddNeed(new("a2", "need-x", 40));
            s.AddNeed(new("b1", "need-x", 40));
            s.SupplyTarget(new("tgt-secret", "res-x", 10, 1));

            // Enable behavior visibility enforcement on both affiliations
            s.SetSensorPolicy(new("pol-enf", 0, EnforceBehaviorVisibility: true, StaleAfterTicks: 4, LostAfterTicks: 10, ConfidenceDecayPerTick: 5));

            // Without identified track for aff-b, b1 cannot select tgt-secret either via ChooseAction or DecisionPacket
            var bNoMoves = s.PrepareDecision(new("b1", 0));
            Require(bNoMoves.LegalMoves.Length == 0 && bNoMoves.VisibleContacts!.Length == 0, "b1 saw hidden target without track.");
            var bChoose0 = s.ChooseAction(new("b1", 1, 0, [new("tgt-secret", 0)]));
            Require(bChoose0.State == "idle", "ChooseAction selected hidden target without track.");

            // aff-a detects tgt-secret via observer a1 -> unlocks a1/a2 ONLY, NEVER b1!
            s.ReportSensorDetection(new("det-a1", 0, "trk-sec-a1", "aff-a", "identified", 90,
                SiteId: "site-hid", SubjectId: "tgt-secret", SubjectKind: "target", ObserverActorId: "a1",
                Summary: "beacon-77 active at depot."));
            // Confirm private sensors deltas are hidden from IncludePrivate=false feed
            Require(s.PollDeltas().Entries.Length == 0, "Private sensor delta leaked onto public DeltaFeed.");

            // a1 & a2 (teammates in aff-a) can see tgt-secret; b1 still cannot!
            var pktA2Self = s.PrepareDecision(new("a2", 0));
            Require(pktA2Self.LegalMoves.Single().TargetId == "tgt-secret" &&
                    pktA2Self.VisibleContacts!.Single().TrackId == "trk-sec-a1" &&
                    pktA2Self.VisibleEvidence.Any(e => e.Id == "sensors/trk-sec-a1"),
                "Teammate a2 missing affiliated track in DecisionPacket.");
            var pktA2ToA1 = s.PrepareDecision(new("a2", 0, ListenerId: "a1"));
            Require(pktA2ToA1.VisibleContacts!.Length == 1 && pktA2ToA1.VisibleEvidence.Any(e => e.Id == "sensors/trk-sec-a1"),
                "Shared-affiliation listener a1 should see shared contact.");
            var pktA2ToB1 = s.PrepareDecision(new("a2", 0, ListenerId: "b1"));
            Require(pktA2ToB1.VisibleContacts!.Length == 0 && !pktA2ToB1.VisibleEvidence.Any(e => e.Id == "sensors/trk-sec-a1"),
                "Cross-affiliation listener b1 leaked private sensor track in DecisionPacket!");

            // Dialogue & ReadAccount epistemic barrier + spoofing rejection
            Reject<ArgumentException>(() => s.Learn(new("sensors/spoof-1", "intelligence", "canon", "canon", 0, "Spoofed", [], Public: true)), "sensors module");
            Require(s.SearchContext(new("b1", "beacon-77", 0, Domain: "intelligence")).Hits.Length == 0,
                "b1 SearchContext leaked aff-a sensor track.");
            Require(s.CompileContext(new("a1", "beacon-77", 0, ListenerId: "b1", Domain: "intelligence")).Outcome == "no-match",
                "CompileContext leaked aff-a sensor track to rival listener b1.");
            Require(s.ReadAccount(new("b1", 0, new("intelligence", "sensors/trk-sec-a1"))).Status == "unknown",
                "ReadAccount leaked trk-sec-a1 to rival b1.");
            var rdOwn = s.ReadAccount(new("a1", 0, new("intelligence", "sensors/trk-sec-a1")));
            var rdPeer = s.ReadAccount(new("a2", 0, new("intelligence", "sensors/trk-sec-a1")));
            Require(rdOwn.Status == "account" && rdOwn.Citation!.Basis == "witnessed", "Observer a1 read must be witnessed.");
            Require(rdPeer.Status == "account" && rdPeer.Citation!.Basis == "reported" && rdPeer.Citation.Source == "a1",
                "Teammate a2 read must be attributed reported.");

            var turnA1 = s.PrepareReply(new PrepareReplyRequest(new ContextQuery("a1", "What is at site-hid for beacon-77?", 0, ListenerId: "a2"), Presentation: "sourced"));
            Require(turnA1.Options.Any(o => o.Account.Id == "sensors/trk-sec-a1" && o.Account.Basis == "witnessed"),
                "PrepareReply for a1->a2 missing witnessed sensor option.");
            var turnLeaked = s.PrepareReply(new PrepareReplyRequest(new ContextQuery("a1", "What is at site-hid for beacon-77?", 0, ListenerId: "b1"), Presentation: "sourced"));
            Require(turnLeaked.Options.Length == 0, "PrepareReply to rival b1 leaked sensor track.");

            // ActorInspector isolation: tracks of u1 held by aff-a vs aff-b
            s.ReportSensorDetection(new("det-u1-by-a", 0, "trk-u1-a", "aff-a", "identified", 80,
                SiteId: "site-hid", SubjectId: "u1", SubjectKind: "actor", ObserverActorId: "a1"));
            var inspWorld = s.InspectActor(new("u1", View: "world"));
            Require(inspWorld.Epistemic.SensorContacts!.Length == 0, "u1 self/world should not see aff-a's private track targeting u1.");
            var inspObsA1 = s.InspectActor(new("u1", View: "actor", ObserverId: "a1"));
            Require(inspObsA1.Epistemic.SensorContacts!.Single().TrackId == "trk-u1-a",
                "Observer a1 missing own track targeting u1.");
            var inspObsB1OnA1 = s.InspectActor(new("a1", View: "actor", ObserverId: "b1"));
            Require(inspObsB1OnA1.Epistemic.SensorContacts!.Length == 0,
                "External observer b1 leaked a1's private affiliation contacts!");

            // Track ages into stale at tick 4 -> advance behavior clock to 4 -> blocked under AllowStaleTargetSelection=false
            s.AdvanceSensors(new("adv-4", 4));
            var bAdvance = s.ChooseAction(new("b1", 2, 4, []));
            Require(bAdvance.State == "idle", "b1 still blocked from tgt-secret at tick 4.");
            var stalePkt = s.PrepareDecision(new("a1", 4));
            Require(stalePkt.VisibleContacts!.All(c => c.State == "stale") &&
                    stalePkt.LegalMoves.Length == 0,
                "Stale track unlocked target without AllowStaleTargetSelection.");

            // Switching AllowStaleTargetSelection=true unlocks target, then clean sweep re-locks & attributes DisprovenBySource (L2)!
            s.SetSensorPolicy(new("pol-stale-ok", 4, AffiliationId: "aff-a", AllowStaleTargetSelection: true));
            Require(s.PrepareDecision(new("a1", 4)).LegalMoves.Single().TargetId == "tgt-secret",
                "AllowStaleTargetSelection did not unlock stale target.");
            s.ReportAreaSweep(new("sw-clr", 4, "aff-a", SiteId: "site-hid", ObserverActorId: "a2", Source: "sweep-unit-7"));
            Require(s.PrepareDecision(new("a1", 4)).LegalMoves.Length == 0,
                "Sweep did not re-lock target selection.");
            var rdDispA1 = s.ReadAccount(new("a1", 4, new("intelligence", "sensors/trk-sec-a1")));
            var rdDispA2 = s.ReadAccount(new("a2", 4, new("intelligence", "sensors/trk-sec-a1")));
            Require(rdDispA2.Status == "account" && rdDispA2.Citation!.Basis == "witnessed" && rdDispA2.Citation.Source == "a2",
                "Sweep observer a2 must read witnessed disproof.");
            Require(rdDispA1.Status == "account" && rdDispA1.Citation!.Basis == "reported" && rdDispA1.Citation.Source == "sweep-unit-7",
                $"Non-observer disproof read must attribute sweep source, got {rdDispA1.Citation}.");
        }

        // Part A2 (H2.2 + M3.1): Behavior + PersonalMemory sweep disproof WITHOUT habitat module (habitat == null)
        string slotNoHab = Path.Combine(root, "sensor-nohab.sim");
        var mfNoHab = Manifest("w-nohab", ["behavior", "deliberation", "memory"], ["opportunities", "actionOutcomes", "witnesses"]);
        using (var s = EngineSession.Connect(mfNoHab, slotNoHab))
        {
            s.DefineNeed(new("need-h", 100, 1, 10));
            s.DefineResource(new("res-h", 100));
            s.DefineAction(new("act-h", 1, "res-h", 1, 1, [new("need-h", 20)]));
            s.BindActor(new("hk-h1", "h1", "agent", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            s.AddNeed(new("h1", "need-h", 50));
            s.SupplyTarget(new("tgt-mem-1", "res-h", 10, 1));
            s.SupplyTarget(new("tgt-mem-2", "res-h", 10, 1));
            s.SetSensorPolicy(new("pol-nh", 0, EnforceBehaviorVisibility: true, SweepDisprovesUntrackedSightings: true));
            s.Observe(new("mem-h1", 0, "Witnessed tgt-mem-1 at site-alpha.", ["h1"], Site: "site-alpha", Kind: "sighting", Subject: "tgt-mem-1"));
            s.Observe(new("mem-h2", 0, "Witnessed tgt-mem-2 at site-beta.", ["h1"], Site: "site-beta", Kind: "sighting", Subject: "tgt-mem-2"));

            var pre = s.PrepareDecision(new("h1", 0));
            Require(pre.LegalMoves.Select(m => m.TargetId).Order().SequenceEqual(["tgt-mem-1", "tgt-mem-2"]),
                "Expected both witnessed memory targets visible without habitat before sweep.");

            // Sweeping site-alpha removes ONLY tgt-mem-1 while preserving tgt-mem-2 at site-beta!
            s.ReportAreaSweep(new("sw-nh", 1, "aff-a", SiteId: "site-alpha", ObserverActorId: "h1"));
            // Offering swept tgt-mem-1 to ChooseAction must stay idle (clock still advances to tick 1); surviving tgt-mem-2 remains selectable!
            var chosenSwept = s.ChooseAction(new("h1", 1, 1, [new("tgt-mem-1", 0)]));
            Require(chosenSwept.State == "idle", "ChooseAction failed to block swept tgt-mem-1 without habitat!");
            var post = s.PrepareDecision(new("h1", 1));
            Require(post.LegalMoves.Select(m => m.TargetId).SequenceEqual(["tgt-mem-2"]),
                "Clean sweep at site-alpha failed without habitat or over-invalidated site-beta!");
            var chosenSurviving = s.ChooseAction(new("h1", 2, 1, [new("tgt-mem-2", 0)]));
            Require(chosenSurviving.State == "pending" && chosenSurviving.Intent?.TargetId == "tgt-mem-2",
                "ChooseAction wrongly blocked surviving tgt-mem-2 at unswept site-beta!");
        }

        // Part B: Autonomous planning remote-sighting sweep disproof & affiliation-scoped wakeups
        string slotB = Path.Combine(root, "sensor-epistemic-b.sim");
        var mfB = Manifest("w-epi-b", ["behavior"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfB, slotB))
        {
            var df = s.BeginDeltaFeed(new DeltaFeedOptions(64, Categories: ["sensors"], IncludePrivate: true));
            Require(df.IncludePrivate, "Expected IncludePrivate delta feed.");

            s.DefineNeed(new("focus", 100, 5, 50));
            s.DefineNeed(new("rest", 100, 10, 5));
            s.DefineResource(new("data", 100));
            s.DefineResource(new("bed", 100));
            s.DefineAction(new("collect", 1, "data", 1, 1, [new("focus", 50)]));
            s.DefineAction(new("rest_act", 1, "bed", 1, 1, [new("rest", 50)]));

            s.BindActor(new("hk-a", "aut-a", "drone", Affiliations: ["aff-a"]));
            s.BindActor(new("hk-b", "aut-b", "drone", Affiliations: ["aff-b"]));
            s.SetSensorPolicy(new("pol-b-sw", 0, AffiliationId: "aff-a", SweepDisprovesUntrackedSightings: true));
            s.AddNeed(new("aut-a", "focus", 80));
            s.AddNeed(new("aut-a", "rest", 90));
            s.AddNeed(new("aut-b", "focus", 80));
            s.AddNeed(new("aut-b", "rest", 90));
            s.SupplyTarget(new("tgt-remote", "data", 10, 1));
            s.SupplyTarget(new("cot-shared", "bed", 20, 1));
            s.SetupAutonomy(new([
                new("s-home", ["s-out"], ["cot-shared"]),
                new("s-out", ["s-home"], ["tgt-remote"])
            ], Execution: "sim"));
            s.EnrollActor(new("aut-a", "s-home", Threshold: 85, Importance: 5));
            s.EnrollActor(new("aut-b", "s-home", Threshold: 85, Importance: 5));

            long batch = 0;
            // Tick 0->1 move s-out, 1->2 collect tgt-remote, 2->3 return s-home, 3->4 complete rest_act and sleep until tick 6!
            StepTo(s, 4, ref batch);
            var stA = s.ReadAutonomy(new("aut-a")).Actor!;
            var stB = s.ReadAutonomy(new("aut-b")).Actor!;
            Require(stA.Place == "s-home" && stB.Place == "s-home", "Actors should have returned home by tick 4.");
            Require(stA.Sightings.Any(x => x.SiteId == "s-out") && stB.Sightings.Any(x => x.SiteId == "s-out"),
                "Actors should have observed s-out remotely.");
            Require(stA.Step == null && stA.Due > 4 && stB.Step == null && stB.Due > 4, "Actors should be sleeping at tick 4.");
            long prevDueB = stB.Due;

            // Clean sweep for aff-a at s-out at tick 4 wakes ONLY aut-a (Due == 4), leaving aut-b Due untouched!
            s.ReportAreaSweep(new("sw-aut-a", 4, "aff-a", SiteId: "s-out", ObserverActorId: "aut-a"));

            // Ensure IncludePrivate=true delta feed received reportAreaSweep
            var deltas = s.PollDeltas();
            Require(deltas.Entries.Any(e => e.Category == "sensors" && e.Kind == "reportAreaSweep" && e.Private),
                "IncludePrivate=true DeltaFeed missing private sensor delta.");

            var afterSweepA = s.ReadAutonomy(new("aut-a")).Actor!;
            var afterSweepB = s.ReadAutonomy(new("aut-b")).Actor!;
            Require(afterSweepA.Due == 4, "Sweep did not wake affiliated sleeping actor aut-a at tick 4.");
            Require(afterSweepB.Due == prevDueB, "Rival actor aut-b was wrongly woken by aff-a sweep!");

            // Step forward: aut-a must NEVER collect disproven tgt-remote at s-out, while aut-b STILL uses its un-swept sighting!
            var evs = StepTo(s, 14, ref batch);
            Require(!evs.Any(e => e.ActorId == "aut-a" && e.Step?.ActionId == "collect"),
                "aut-a targeted a sighting disproven by its affiliation's clean sweep!");
            Require(evs.Any(e => e.ActorId == "aut-b" && e.Step?.ActionId == "collect" && e.SiteId == "s-out"),
                "aut-b was wrongly blocked by rival aff-a clean sweep!");
        }

        // Part C (M3.3): Region-only sweep expands bound sites into wakeSites even when AdvanceTo also populates unrelated site
        string slotRegWake = Path.Combine(root, "sensor-reg-wake.sim");
        var mfRegWake = Manifest("w-reg-wake", ["behavior", "regions"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfRegWake, slotRegWake))
        {
            s.DefineNeed(new("focus", 100, 5, 50));
            s.DefineNeed(new("rest", 100, 10, 5));
            s.DefineResource(new("data", 100));
            s.DefineResource(new("bed", 100));
            s.DefineAction(new("collect", 1, "data", 1, 1, [new("focus", 50)]));
            s.DefineAction(new("rest_act", 1, "bed", 1, 1, [new("rest", 50)]));
            s.BindActor(new("hk-ra", "aut-ra", "drone", Affiliations: ["aff-a"]));
            s.AddNeed(new("aut-ra", "focus", 80));
            s.AddNeed(new("aut-ra", "rest", 90));
            s.SupplyTarget(new("tgt-rw", "data", 10, 1));
            s.SupplyTarget(new("cot-rw", "bed", 20, 1));
            s.DefineRegion(new("reg-rw-def", 0, "sector-rw", SiteIds: ["s-out-rw"]));
            s.SetSensorPolicy(new("pol-rw", 0, AffiliationId: "aff-a", StaleAfterTicks: 1, LostAfterTicks: 2, SweepDisprovesUntrackedSightings: true));
            s.SetupAutonomy(new([
                new("s-home-rw", ["s-out-rw"], ["cot-rw"]),
                new("s-out-rw", ["s-home-rw"], ["tgt-rw"])
            ], Execution: "sim"));
            s.EnrollActor(new("aut-ra", "s-home-rw", Threshold: 85, Importance: 5));

            long batch = 0;
            StepTo(s, 4, ref batch);
            var stView = s.ReadAutonomy(new("aut-ra"));
            var stSleep = stView.Actor!;
            Require(stSleep.Step == null && stSleep.Due > 4, "aut-ra should sleep after tick 4.");
            long swTick = stView.Tick;
            // Register short-lived unrelated track at s-other-rw that goes stale at swTick+1 so AdvanceTo populates wakeSites
            s.ReportSensorDetection(new("d-other-rw", swTick, "trk-other-rw", "aff-a", "contact", 80, SiteId: "s-other-rw"));
            Require(s.ReadAutonomy(new("aut-ra")).Actor!.Due > swTick + 1,
                "Unrelated-site detection should not wake aut-ra.");
            // Sweep region sector-rw at swTick+1: triggers stale transition on s-other-rw AND must expand bound s-out-rw into wakeSites!
            s.ReportAreaSweep(new("sw-reg-wake", swTick + 1, "aff-a", RegionId: "sector-rw", ObserverActorId: "aut-ra"));
            Require(s.ReadAutonomy(new("aut-ra")).Actor!.Due == swTick + 1,
                "Region sweep failed to expand bound site s-out-rw into wakeSites alongside unrelated site transition!");
        }
    }

    private static void CheckPersistenceParkingForksLifecycleAndTamper(string root)
    {
        string slot = Path.Combine(root, "sensor-persist.sim");
        var mfBr2 = Manifest("w-pers", ["memory", "retrieval", "social"], ["witnesses"], encoding: "br2");
        var mfParked = Manifest("w-pers", ["social"], [], encoding: "br2", includeSensors: false);

        using (var s = EngineSession.Connect(mfBr2, slot))
        {
            s.BindActor(new("hk-a", "obs-a", "surveyor", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            s.BindActor(new("hk-a2", "obs-a2", "surveyor", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            s.BindActor(new("hk-b", "obs-b", "surveyor", Affiliations: ["aff-b"], Capabilities: ["witness"]));
            s.BindActor(new("hk-e", "obs-empty", "surveyor", Affiliations: ["aff-b"], Capabilities: ["witness"]));
            s.RecordLifecycle(new("lc-arr", 5, "obs-a", "arrive", HomeSite: "site-p"));
            s.RecordLifecycle(new("lc-arr2", 5, "obs-a2", "arrive", HomeSite: "site-p"));
            s.RecordLifecycle(new("lc-arrb", 5, "obs-b", "arrive", HomeSite: "site-p"));
            s.RecordLifecycle(new("lc-arre", 5, "obs-empty", "arrive", HomeSite: "site-p"));
            s.ReportSensorDetection(new("d1", 10, "trk-p1", "aff-a", "identified", 92,
                SiteId: "site-p", SubjectId: "subj-p", ObserverActorId: "obs-a", Summary: "Persistent anomaly."));
            // Overwrite observer with obs-a2 at tick 11 and share with Sender/Recipient at 12, then empty sweep at 13 (M1)
            s.ReportSensorDetection(new("d1-ref", 11, "trk-p1", "aff-a", "identified", 94,
                SiteId: "site-p", SubjectId: "subj-p", ObserverActorId: "obs-a2", Summary: "Refreshed anomaly."));
            s.ShareSensorTrack(new("sh-p1", 12, "trk-p1", "trk-p1-b", "aff-a", "aff-b",
                SenderActorId: "obs-a2", RecipientActorId: "obs-b", ConfidencePenalty: 10));
            s.ReportAreaSweep(new("sw-empty", 13, "aff-b", SiteId: "site-empty", ObserverActorId: "obs-empty"));

            // Reject lifecycle & social exit departure earlier than sensor participant ticks!
            Reject<ArgumentException>(() => s.RecordLifecycle(new("lc-bad-dep", 9, "obs-a", "migrate")), "sensor observation");
            Reject<ArgumentException>(() => s.RecordSocial(new("soc-exit-1", 9, "obs-a", "exit")), "sensor observation");
            Reject<ArgumentException>(() => s.RecordLifecycle(new("lc-bad-share-dep", 11, "obs-b", "death")), "sensor observation");
            Reject<ArgumentException>(() => s.RecordLifecycle(new("lc-bad-sweep-dep", 12, "obs-empty", "migrate")), "sensor observation");

            // Read-only fork isolation & bounded mutation isolation
            var roFork = s.OpenFork(new ForkOptions(ReadOnly: true));
            Reject<InvalidOperationException>(() =>
                s.RequireFork(roFork.ForkId).AdvanceSensors(new("adv-ro", 14)), "read-only");
            s.CloseFork(roFork.ForkId);

            var rwFork = s.OpenFork(new ForkOptions(MaxOperations: 8, MaxTickAdvance: 5));
            var forkSess = s.RequireFork(rwFork.ForkId);
            forkSess.AdvanceSensors(new("adv-fk", 15));
            Reject<InvalidOperationException>(() => forkSess.AdvanceSensors(new("adv-fk-2", 19)), "tick advance");
            s.CloseFork(rwFork.ForkId);

            // Live session unaffected by fork
            Require(s.SensorStatus().Tick == 13, "Fork mutation leaked into live session.");

            // Park sensors via configure
            s.Configure(mfParked);
            Reject<InvalidOperationException>(() => s.SensorStatus(), "disabled");
            // Parked lifecycle & exit guards still block departure before parked sensor activity ticks!
            Reject<ArgumentException>(() => s.RecordLifecycle(new("lc-bad-dep-2", 9, "obs-a", "death")), "sensor observation");
            Reject<ArgumentException>(() => s.RecordSocial(new("soc-exit-2", 12, "obs-empty", "exit")), "sensor observation");
            s.Save();
        }

        // Re-enable sensors from parked br2 checkpoint and verify state intact
        using (var s = EngineSession.Connect(mfBr2, slot))
        {
            var st = s.SensorStatus(new(IncludeHistory: true));
            Require(st.Tick == 13 && st.Tracks.Length == 2, "Parked br2 save/reload lost sensor tracks.");
            s.Save();
        }

        // Separate session with behavior + network verifying RetireActor & DispatchCaravan migrant checks (M1) live AND parked
        string slotRetMig = Path.Combine(root, "sensor-ret-mig.sim");
        var mfRetMig = Manifest("w-ret-mig", ["behavior", "social", "network"], ["opportunities", "actionOutcomes"], encoding: "br2");
        var mfRetMigParked = Manifest("w-ret-mig", ["behavior", "social", "network"], ["opportunities", "actionOutcomes"], encoding: "br2", includeSensors: false);
        using (var s = EngineSession.Connect(mfRetMig, slotRetMig))
        {
            s.DefineNeed(new("energy", 100, 1, 10));
            s.DefineResource(new("ration", 30));
            s.DefineAction(new("work", 1, "ration", 1, 5, [new("energy", 30)]));
            s.SupplyTarget(new("bin-rm", "ration", 20, 1));
            s.BindActor(new("hk-lead", "lead", "courier", Affiliations: ["aff-a"]));
            s.BindActor(new("hk-ma", "mig-a", "surveyor", Affiliations: ["aff-a"]));
            s.BindActor(new("hk-ra", "ret-a", "surveyor", Affiliations: ["aff-a"]));
            s.RecordLifecycle(new("lc-arr-m", 0, "mig-a", "arrive", HomeSite: "origin"));
            s.SetupAutonomy(new([new("origin", [], ["bin-rm"])], Execution: "host"));
            s.AddNeed(new("mig-a", "energy", 80));
            s.AddNeed(new("ret-a", "energy", 80));
            s.EnrollActor(new("mig-a", "origin", Threshold: 20));
            s.EnrollActor(new("ret-a", "origin", Threshold: 20));
            s.DefineSettlement(new("ds-1", 0, "origin"));
            s.DefineSettlement(new("ds-2", 0, "dest"));
            s.DefineRoute(new("dr-1", 0, "r-1", "origin", "dest", 1, 3));
            long rmBatch = 0;
            StepTo(s, 9, ref rmBatch);
            Require(s.ReadAutonomy(new("ret-a")).Actor!.Step == null && s.ReadAutonomy(new("mig-a")).Actor!.Step == null,
                "Test actors must remain sleeping without a pending step at tick 9.");

            s.ReportSensorDetection(new("d-rm", 10, "trk-rm", "aff-a", "contact", 80, SiteId: "origin", ObserverActorId: "ret-a"));
            s.ReportAreaSweep(new("sw-rm", 12, "aff-a", SiteId: "origin", ObserverActorId: "mig-a"));

            Reject<InvalidOperationException>(() =>
                s.RetireActor(new("w-ret-mig", "ret-fail", "ret-a", 1, 0, 9, "retire")), "existing obligations");
            Reject<ArgumentException>(() =>
                s.DispatchCaravan(new("dc-fail", 9, "c-1", "r-1", "origin", "dest", "lead", MigrantIds: ["mig-a"])),
                "sensor observation");

            s.Configure(mfRetMigParked);
            Reject<InvalidOperationException>(() =>
                s.RetireActor(new("w-ret-mig", "ret-fail-p", "ret-a", 1, 0, 9, "retire")), "existing obligations");
            Reject<ArgumentException>(() =>
                s.DispatchCaravan(new("dc-fail-p", 9, "c-2", "r-1", "origin", "dest", "lead", MigrantIds: ["mig-a"])),
                "sensor observation");
            s.Save();
        }

        // Raw corrupted digest rejected
        byte[] orig = File.ReadAllBytes(slot);
        string corruptSlot = Path.Combine(root, "sensor-corrupt.sim");
        byte[] corrupted = [.. orig];
        corrupted[^1] ^= 1;
        File.WriteAllBytes(corruptSlot, corrupted);
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(mfBr2, corruptSlot); });

        // The sensor section has a checksum of its own.
        SaveEdits.Refuse(mfBr2, slot, "Sensors checkpoint digest mismatch.", json =>
        {
            json["sensors"]!["tracks"]![0]!["summary"] = "forged";
        }, seal: false);

        // Forged-SHA256 structural/semantic tampers all rejected on br2 (M2)!
        SaveEdits.Refuse(mfBr2, slot, "Sensor track terminalPolicy presence disagrees with state in checkpoint.", json =>
        {
            json["sensors"]!["tracks"]![0]!["state"] = "disproven";
        });
        SaveEdits.Refuse(mfBr2, slot, "Active sensor track disagrees with confidence decay or lost threshold.", json =>
        {
            json["sensors"]!["tick"] = 50;
        });
        SaveEdits.Refuse(mfBr2, slot, "Unshared sensor track carries invalid relay or reception metadata in checkpoint.", json =>
        {
            json["sensors"]!["tracks"]![0]!["sharedFromAffiliationId"] = "aff-z";
        });
        SaveEdits.Refuse(mfBr2, slot, "Invalid sensor track record in checkpoint.", json =>
        {
            json["sensors"]!["tracks"]![0]!["observerActorId"] = "ghost-actor";
        });
        SaveEdits.Refuse(mfBr2, slot, "Invalid sensor track record in checkpoint.", json =>
        {
            json["sensors"]!["tracks"]![0]!["receivedTick"] = 12;
        });
        SaveEdits.Refuse(mfBr2, slot, "Unshared sensor track carries invalid relay or reception metadata in checkpoint.", json =>
        {
            json["sensors"]!["tracks"]![0]!["receivedTick"] = 12;
            json["sensors"]!["tracks"]![0]!["anchorTick"] = 12;
        });
        SaveEdits.Refuse(mfBr2, slot, "Sensor track missing prior policy spans or anchor confidence in checkpoint.", json =>
        {
            json["sensors"]!["tracks"]![0]!["anchorTick"] = 13;
        });
        SaveEdits.Refuse(mfBr2, slot, "Invalid disproven sensor track metadata in checkpoint.", json =>
        {
            var trk = json["sensors"]!["tracks"]![1]!.AsObject();
            trk["state"] = "disproven";
            trk["currentConfidence"] = 0;
            trk["disprovenAtTick"] = 11;
            trk["lastStateChangeTick"] = 11;
            trk["disprovenByEventId"] = "sw-forged";
            trk["terminalPolicy"] = json["sensors"]!["defaultPolicy"]!.DeepClone();
        });
        SaveEdits.Refuse(mfBr2, slot, "Invalid lost sensor track confidence or timing in checkpoint.", json =>
        {
            var trk = json["sensors"]!["tracks"]![0]!.AsObject();
            trk["state"] = "lost";
            trk["currentConfidence"] = 0;
            trk["lastStateChangeTick"] = 13;
            trk["terminalPolicy"] = json["sensors"]!["defaultPolicy"]!.DeepClone();
        });
        SaveEdits.Refuse(mfBr2, slot, "Sensor track terminalPolicy presence disagrees with state in checkpoint.", json =>
        {
            // Active confirmed track carrying terminalPolicy rejected
            var trk = json["sensors"]!["tracks"]![0]!.AsObject();
            trk["terminalPolicy"] = json["sensors"]!["defaultPolicy"]!.DeepClone();
        });
        SaveEdits.Refuse(mfBr2, slot, "Invalid sensor sweep coverage record in checkpoint.", json =>
        {
            json["sensors"]!["sweepCoverage"]![0]!["ticks"] = new JsonArray();
        });
        foreach (var (track, refusal) in new[] { ((string?)null, "A row is empty."), (" ", "Invalid sweep result payload in sensor checkpoint.") })
            SaveEdits.Refuse(mfBr2, slot, refusal, json =>
            {
                var ev = json["sensors"]!["events"]!.AsArray()
                    .First(e => (string?)e!["kind"] == "sweep")!.AsObject();
                ev["sweepResult"]!["disprovenTrackIds"] = new JsonArray((JsonNode?)track);
            });
    }

    private static void CheckRound2RegressionFixes(string root)
    {
        // R2-1 & R2-2: Overwrite preserving stale/lost & same-tick tighten-then-relax SetSensorPolicy across Save/Connect/Fork
        string slotR12 = Path.Combine(root, "sensor-r2-12.sim");
        var mfR12 = Manifest("w-r2-12");
        using (var s = EngineSession.Connect(mfR12, slotR12))
        {
            s.BindActor(new("hk-o1", "obs-1", "surveyor", Affiliations: ["aff-a"]));
            s.SetSensorPolicy(new("p-base", 0, StaleAfterTicks: 20, LostAfterTicks: 40,
                ConfidenceDecayPerTick: 1, StaleConfidenceThreshold: 50, LostConfidenceThreshold: 15));

            // R2-1 stale->stale overwrite
            s.ReportSensorDetection(new("d-st1", 0, "trk-ss", "aff-a", "contact", 45, SiteId: "s1", ObserverActorId: "obs-1"));
            s.AdvanceSensors(new("adv-3", 3));
            s.ReportSensorDetection(new("d-st2", 3, "trk-ss", "aff-a", "contact", 42, SiteId: "s1", ObserverActorId: "obs-1"));
            var ssView = s.SensorStatus().Tracks.Single(t => t.TrackId == "trk-ss");
            var ssQ = s.QuerySensorContacts(new(AffiliationId: "aff-a", AsOfTick: 3)).Contacts.Single(t => t.TrackId == "trk-ss");
            Require(ssView.State == "stale" && ssView.LastStateChangeTick == 3 && ssQ.LastStateChangeTick == 3,
                $"Expected stale->stale overwrite LastStateChangeTick==3, got status={ssView.LastStateChangeTick}, query={ssQ.LastStateChangeTick}.");

            // R2-1 lost->lost overwrite
            s.ReportSensorDetection(new("d-ls1", 3, "trk-ll", "aff-a", "contact", 10, SiteId: "s1", ObserverActorId: "obs-1"));
            s.ReportSensorDetection(new("d-ls2", 5, "trk-ll", "aff-a", "contact", 12, SiteId: "s1", ObserverActorId: "obs-1"));
            var llView = s.SensorStatus().Tracks.Single(t => t.TrackId == "trk-ll");
            var llQ = s.QuerySensorContacts(new(AffiliationId: "aff-a", AsOfTick: 5, IncludeLost: true)).Contacts.Single(t => t.TrackId == "trk-ll");
            Require(llView.State == "lost" && llView.LastStateChangeTick == 5 && llQ.LastStateChangeTick == 5,
                $"Expected lost->lost overwrite LastStateChangeTick==5, got status={llView.LastStateChangeTick}, query={llQ.LastStateChangeTick}.");

            // R2-2 same-tick tighten-then-relax SetSensorPolicy (clean track starting at tick 5)
            s.ReportSensorDetection(new("d-tr5", 5, "trk-tr", "aff-a", "contact", 100, SiteId: "s1", ObserverActorId: "obs-1"));
            s.SetSensorPolicy(new("p-tight", 7, AffiliationId: "aff-a", StaleAfterTicks: 1));
            s.SetSensorPolicy(new("p-relax", 7, AffiliationId: "aff-a", ClearAffiliationOverride: true));
            var tr7 = s.SensorStatus().Tracks.Single(t => t.TrackId == "trk-tr");
            Require(tr7.State == "stale" && tr7.LastStateChangeTick == 7,
                "Expected same-tick tighten-then-relax track to remain stale at tick 7.");

            var fk = s.OpenFork(new ForkOptions());
            var fkTr = s.RequireFork(fk.ForkId).QuerySensorContacts(new(AffiliationId: "aff-a", AsOfTick: 6)).Contacts
                .Single(t => t.TrackId == "trk-tr");
            Require(fkTr.State == "confirmed", "Historical query before tick 7 should still see confirmed.");
            s.CloseFork(fk.ForkId);
            s.Save();
        }
        using (var s = EngineSession.Connect(mfR12, slotR12))
        {
            Require(s.QuerySensorContacts(new(AffiliationId: "aff-a", AsOfTick: 6)).Contacts.Single(t => t.TrackId == "trk-tr").State == "confirmed",
                "Reloaded PriorSpans lost tick-6 confirmed state after tighten-then-relax.");
            Require(s.QuerySensorContacts(new(AffiliationId: "aff-a", AsOfTick: 7)).Contacts.Single(t => t.TrackId == "trk-tr").State == "stale",
                "Reloaded track lost tick-7 stale transition.");
            s.SetSensorPolicy(new("p-later", 9, AffiliationId: "aff-a", StaleAfterTicks: 30));
            s.Save();
        }
        using (var s = EngineSession.Connect(mfR12, slotR12))
        {
            Require(s.SensorStatus().Tracks.Single(t => t.TrackId == "trk-tr").LastStateChangeTick == 7,
                "Reloaded third policy change corrupted PriorSpans monotonic stale state.");
        }

        // R2-3: Discretionary planner filters disproven remote sightings in BOTH DiscretionaryOptions & ResolveActiveMaintenanceOption
        string slotDisc = Path.Combine(root, "sensor-r2-disc.sim");
        var mfDisc = Manifest("w-r2-disc", ["behavior"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfDisc, slotDisc))
        {
            s.DefineNeed(new("energy", 100, 1, 5));
            s.DefineNeed(new("vital", 100, 2, 20));
            s.DefineResource(new("probe_res", 100));
            s.DefineResource(new("tonic", 100));
            s.DefineAction(new("probe", 1, "probe_res", 1, 1, [new("energy", 5)]));
            s.DefineAction(new("rest_disc", 1, "tonic", 1, 1, [new("vital", 40)]) { Discretionary = true });
            s.BindActor(new("hk-da", "d-act", "drone", Affiliations: ["aff-d"]));
            s.BindActor(new("hk-dc", "d-ctrl", "drone", Affiliations: ["aff-ctrl"]));
            foreach (string id in new[] { "d-act", "d-ctrl" })
            {
                s.AddNeed(new(id, "energy", 95));
                s.AddNeed(new(id, "vital", 60));
            }
            s.SupplyTarget(new("bin-probe", "probe_res", 20, 1));
            s.SupplyTarget(new("bin-do", "tonic", 20, 1));
            s.SetupAutonomy(new([
                new("d-home", ["d-mid", "d-out"], []),
                new("d-mid", ["d-home", "d-out"], []),
                new("d-out", ["d-home", "d-mid"], ["bin-probe", "bin-do"])
            ], Execution: "sim"));
            s.EnrollActor(new("d-act", "d-home", Threshold: 10, Importance: 5));
            s.EnrollActor(new("d-ctrl", "d-home", Threshold: 10, Importance: 5));
            s.SetDiscretionaryPolicy(new("d-act", 1, new DiscretionaryPolicy(Enabled: false)));
            s.SetDiscretionaryPolicy(new("d-ctrl", 1, new DiscretionaryPolicy(Enabled: false)));
            s.SetCommitment(new("d-act", "g-p-a", "auth", 1, "probe", 0, 4, 100, TargetId: "bin-probe"));
            s.SetCommitment(new("d-ctrl", "g-p-c", "auth", 1, "probe", 0, 4, 100, TargetId: "bin-probe"));
            s.ReportDirection(new("d-act", "g-p-a", 1, 1, 0, 5, "d-out", "bin-probe", "auth", "observed"));
            s.ReportDirection(new("d-ctrl", "g-p-c", 1, 1, 0, 5, "d-out", "bin-probe", "auth", "observed"));
            long batch = 0;
            // Tick 0->1 move d-out, 1->2 probe (caches d-out at tick 1), 2->3 return to Profile.Home d-home!
            StepTo(s, 3, ref batch);
            var stAct3 = s.ReadAutonomy(new("d-act")).Actor!;
            var stCtrl3 = s.ReadAutonomy(new("d-ctrl")).Actor!;
            Require(stAct3.Place == "d-home" && stCtrl3.Place == "d-home" &&
                    stAct3.Sightings.Any(sg => sg.SiteId == "d-out") &&
                    stCtrl3.Sightings.Any(sg => sg.SiteId == "d-out"),
                "Both discretionary actors should be at d-home with cached d-out sightings at tick 3.");
            var onPol = new DiscretionaryPolicy(Enabled: true, Cooldown: 1, DwellTicks: 1,
                SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 200);
            s.SetSensorPolicy(new("pol-disc-sw", 3, AffiliationId: "aff-d", SweepDisprovesUntrackedSightings: true));
            s.ReportAreaSweep(new("sw-disc-1", 3, "aff-d", SiteId: "d-out", ObserverActorId: "d-act"));
            s.SetDiscretionaryPolicy(new("d-act", 2, onPol));
            s.SetDiscretionaryPolicy(new("d-ctrl", 2, onPol));
            var discEvents = StepTo(s, 10, ref batch);
            Require(!discEvents.Any(e => e.ActorId == "d-act" && e.Step?.ActionId == "rest_disc"),
                "DiscretionaryOptions still targeted remote sighting at d-out disproven by sweep!");
            Require(discEvents.Any(e => e.ActorId == "d-ctrl" && e.Step?.ActionId == "rest_disc" && e.SiteId == "d-out"),
                "Unswept control actor d-ctrl should have executed discretionary rest_disc at d-out.");
        }

        // R2-3b: ResolveActiveMaintenanceOption preempts an already-active remote selfMaintenance walk after sweep while unswept control finishes!
        string slotDiscB = Path.Combine(root, "sensor-r2-discb.sim");
        var mfDiscB = Manifest("w-r2-discb", ["behavior"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfDiscB, slotDiscB))
        {
            s.DefineNeed(new("energy", 100, 1, 5));
            s.DefineNeed(new("vital", 100, 1, 20));
            s.DefineResource(new("probe_res", 100));
            s.DefineResource(new("tonic", 100));
            s.DefineAction(new("probe", 1, "probe_res", 1, 1, [new("energy", 5)]));
            s.DefineAction(new("rest_disc", 1, "tonic", 1, 1, [new("vital", 40)]) { Discretionary = true });
            s.BindActor(new("hk-db", "d-mid-act", "drone", Affiliations: ["aff-d"]));
            s.BindActor(new("hk-dbc", "d-mid-ctrl", "drone", Affiliations: ["aff-ctrl"]));
            foreach (string id in new[] { "d-mid-act", "d-mid-ctrl" })
            {
                s.AddNeed(new(id, "energy", 95));
                s.AddNeed(new(id, "vital", 60));
            }
            s.SupplyTarget(new("bin-m1", "probe_res", 20, 1));
            s.SupplyTarget(new("bin-m2", "probe_res", 20, 1));
            s.SupplyTarget(new("bin-pb", "probe_res", 20, 1));
            s.SupplyTarget(new("bin-dob", "tonic", 20, 1));
            s.SetupAutonomy(new([
                new("dh-b", ["dm1-b"], []),
                new("dm1-b", ["dh-b", "dm2-b"], ["bin-m1"]),
                new("dm2-b", ["dm1-b", "do-b"], ["bin-m2"]),
                new("do-b", ["dm2-b"], ["bin-pb", "bin-dob"])
            ], Execution: "sim"));
            s.EnrollActor(new("d-mid-act", "dh-b", Threshold: 10, Importance: 5));
            s.EnrollActor(new("d-mid-ctrl", "dh-b", Threshold: 10, Importance: 5));
            s.SetDiscretionaryPolicy(new("d-mid-act", 1, new DiscretionaryPolicy(Enabled: false)));
            s.SetDiscretionaryPolicy(new("d-mid-ctrl", 1, new DiscretionaryPolicy(Enabled: false)));
            foreach (string id in new[] { "d-mid-act", "d-mid-ctrl" })
            {
                s.SetCommitment(new(id, "g-m1", "auth", 1, "probe", 0, 3, 100, TargetId: "bin-m1"));
                s.ReportDirection(new(id, "g-m1", 1, 1, 0, 4, "dm1-b", "bin-m1", "auth", "observed"));
                s.SetCommitment(new(id, "g-m2", "auth", 1, "probe", 2, 5, 100, TargetId: "bin-m2"));
                s.ReportDirection(new(id, "g-m2", 1, 1, 0, 6, "dm2-b", "bin-m2", "auth", "observed"));
                s.SetCommitment(new(id, "g-pb", "auth", 1, "probe", 4, 7, 100, TargetId: "bin-pb"));
                s.ReportDirection(new(id, "g-pb", 1, 1, 0, 8, "do-b", "bin-pb", "auth", "observed"));
            }
            long batch = 0;
            // Tick 0->8: step across dh-b -> dm1-b -> dm2-b -> do-b (probe tick 4->5), then return dh-b by tick 8..9!
            StepTo(s, 9, ref batch);
            Require(s.ReadAutonomy(new("d-mid-act")).Actor!.Place == "dh-b" &&
                    s.ReadAutonomy(new("d-mid-ctrl")).Actor!.Place == "dh-b",
                "Expected both 3-hop actors at dh-b at tick 9.");
            var onPolB = new DiscretionaryPolicy(Enabled: true, Cooldown: 1, DwellTicks: 1,
                SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 200);
            s.SetDiscretionaryPolicy(new("d-mid-act", 2, onPolB));
            s.SetDiscretionaryPolicy(new("d-mid-ctrl", 2, onPolB));
            // Tick 9->10: start active selfMaintenance toward do-b, arrive dm1-b at tick 10, walking toward dm2-b (due tick 11)
            StepTo(s, 10, ref batch);
            Require(s.DiscretionaryStatus(new("d-mid-act")).Actors.Single().Active?.Kind == "selfMaintenance" &&
                    s.DiscretionaryStatus(new("d-mid-ctrl")).Actors.Single().Active?.Kind == "selfMaintenance",
                "Expected active selfMaintenance intent on both actors at tick 10.");
            // Sweep do-b at tick 10 while both are mid-corridor (dm1-b->dm2-b): ResolveActiveMaintenanceOption drops d-mid-act at tick 11 while d-mid-ctrl completes at tick 13!
            s.SetSensorPolicy(new("pol-discb-sw", 10, AffiliationId: "aff-d", SweepDisprovesUntrackedSightings: true));
            s.ReportAreaSweep(new("sw-discb", 10, "aff-d", SiteId: "do-b", ObserverActorId: "d-mid-act"));
            var discBEvents = StepTo(s, 15, ref batch);
            Require(!discBEvents.Any(e => e.ActorId == "d-mid-act" && e.Step?.ActionId == "rest_disc"),
                "ResolveActiveMaintenanceOption continued an active selfMaintenance trip after do-b sweep!");
            Require(discBEvents.Any(e => e.ActorId == "d-mid-ctrl" && e.Step?.ActionId == "rest_disc" && e.SiteId == "do-b"),
                "Unswept control actor d-mid-ctrl should have completed rest_disc at do-b.");
        }

        // R2-4a: OrderPlanning.FindWork filters disproven remote sightings on BOTH single-resource & BOM Inputs
        string slotOrd = Path.Combine(root, "sensor-r2-ord.sim");
        var mfOrd = Manifest("w-r2-ord", ["behavior"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfOrd, slotOrd))
        {
            s.DefineNeed(new("energy", 100, 1, 5));
            s.DefineResource(new("probe_res", 100));
            s.DefineResource(new("ore", 100));
            s.DefineAction(new("probe", 1, "probe_res", 1, 1, [new("energy", 5)]));
            s.BindActor(new("hk-oa", "o-act", "drone", Affiliations: ["aff-o"]));
            s.BindActor(new("hk-ob", "o-bom", "drone", Affiliations: ["aff-o"]));
            s.AddNeed(new("o-act", "energy", 95));
            s.AddNeed(new("o-bom", "energy", 95));
            s.SupplyTarget(new("bin-oprobe", "probe_res", 20, 1));
            s.SupplyTarget(new("bin-oo", "ore", 20, 1));
            s.SetupAutonomy(new([
                new("o-home", ["o-out"], []),
                new("o-out", ["o-home"], ["bin-oprobe", "bin-oo"])
            ], Execution: "host"));
            s.DefineProcedure(new("proc-single", 1, [new("op1", "start", "done", 1, Resource: "ore", Units: 1)]));
            s.DefineProcedure(new("proc-bom", 1, [new("opb", "start", "done", 1) { Inputs = [new("ore", 1)] }]));
            s.EnrollActor(new("o-act", "o-home", Threshold: 10, Importance: 5));
            s.EnrollActor(new("o-bom", "o-home", Threshold: 10, Importance: 5));
            s.SetCommitment(new("o-act", "g-oh-1", "auth", 1, "probe", 0, 4, 100, TargetId: "bin-oprobe"));
            s.SetCommitment(new("o-bom", "g-oh-2", "auth", 1, "probe", 0, 4, 100, TargetId: "bin-oprobe"));
            s.ReportDirection(new("o-act", "g-oh-1", 1, 1, 0, 5, "o-out", "bin-oprobe", "auth", "observed"));
            s.ReportDirection(new("o-bom", "g-oh-2", 1, 1, 0, 5, "o-out", "bin-oprobe", "auth", "observed"));
            long batch = 0;
            for (int t = 1; t <= 3; t++)
            {
                s.AdvanceAutonomy(new(t, 64, ++batch));
                foreach (string aid in new[] { "o-act", "o-bom" })
                {
                    var actSt = s.ReadAutonomy(new(aid)).Actor!;
                    if (actSt.Waiting && actSt.Step != null)
                        s.RespondAutonomy(new(aid, actSt.Step.Token, true));
                }
                if (t == 2)
                {
                    s.ReportFacility(new("o-act", "o-out", "auth", 1, 2, Access: true, Accepting: true, Tools: [], Resources: ["ore"]));
                    s.ReportFacility(new("o-bom", "o-out", "auth", 1, 2, Access: true, Accepting: true, Tools: [], Resources: ["ore"]));
                }
            }
            Require(s.ReadAutonomy(new("o-act")).Actor!.Place == "o-home" &&
                    s.ReadAutonomy(new("o-bom")).Actor!.Place == "o-home" &&
                    s.ReadAutonomy(new("o-act")).Actor!.Step == null &&
                    s.ReadAutonomy(new("o-bom")).Actor!.Step == null,
                "Order actors should be idle at o-home at tick 3.");
            s.ReportFacility(new("o-act", "o-home", "auth", 1, 3, Access: true, Accepting: true, Tools: [], Resources: []));
            s.ReportFacility(new("o-bom", "o-home", "auth", 1, 3, Access: true, Accepting: true, Tools: [], Resources: []));
            s.OpenOrder(new("ord-single", "o-act", "item-1", 1, "start", "proc-single", 1, "done", "o-home", "auth", 20, 5));
            s.OpenOrder(new("ord-bom", "o-bom", "item-2", 1, "start", "proc-bom", 1, "done", "o-home", "auth", 20, 5));
            Require(s.OrderStatus(new("ord-single")).Status == "ready" && s.OrderStatus(new("ord-bom")).Status == "ready",
                "Both single and BOM orders should initially be ready against cached o-out sighting.");
            s.SetSensorPolicy(new("pol-ord-sw", 3, AffiliationId: "aff-o", SweepDisprovesUntrackedSightings: true));
            s.ReportAreaSweep(new("sw-ord", 3, "aff-o", SiteId: "o-out", ObserverActorId: "o-act"));
            var ordSingleAfter = s.OrderStatus(new("ord-single"));
            var ordBomAfter = s.OrderStatus(new("ord-bom"));
            Require(ordSingleAfter.Status == "blocked" && ordSingleAfter.Blocker == "stock",
                $"FindWork (single resource) failed to mark swept stock missing (status={ordSingleAfter.Status}, blocker={ordSingleAfter.Blocker}).");
            Require(ordBomAfter.Status == "blocked" && ordBomAfter.Blocker == "stock",
                $"FindWork (BOM Inputs) failed to mark swept stock missing (status={ordBomAfter.Status}, blocker={ordBomAfter.Blocker}).");
        }

        // R2-4b: Directions.Investigate filters disproven checked remote lead while unswept control departs
        string slotDir = Path.Combine(root, "sensor-r2-dir.sim");
        var mfDir = Manifest("w-r2-dir", ["behavior"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfDir, slotDir))
        {
            s.DefineNeed(new("energy", 100, 1, 5));
            s.DefineResource(new("probe_res", 100));
            s.DefineResource(new("sample", 100));
            s.DefineAction(new("probe", 1, "probe_res", 1, 1, [new("energy", 5)]));
            s.DefineAction(new("scan", 1, "sample", 1, 1, [new("energy", 40)]));
            s.BindActor(new("hk-dra", "dr-act", "drone", Affiliations: ["aff-dr"]));
            s.BindActor(new("hk-drc", "dr-ctrl", "drone", Affiliations: ["aff-ctrl"]));
            s.AddNeed(new("dr-act", "energy", 95));
            s.AddNeed(new("dr-ctrl", "energy", 95));
            s.SupplyTarget(new("bin-dr-p", "probe_res", 20, 1));
            s.SupplyTarget(new("bin-dro", "sample", 20, 1));
            s.SetupAutonomy(new([
                new("dr-home", ["dr-out"], []),
                new("dr-out", ["dr-home"], ["bin-dr-p", "bin-dro"])
            ], Execution: "sim"));
            s.EnrollActor(new("dr-act", "dr-home", Threshold: 10, Importance: 5));
            s.EnrollActor(new("dr-ctrl", "dr-home", Threshold: 10, Importance: 5));
            // Probe at dr-out at tick 1 checks g-dr-scan direction (CheckedAt=1), then actors return to Profile.Home dr-home by tick 3!
            s.SetCommitment(new("dr-act", "g-dr-scan-a", "auth", 1, "scan", 10, 13, 50, TargetId: "bin-dro"));
            s.ReportDirection(new("dr-act", "g-dr-scan-a", 1, 1, 0, 15, "dr-out", "bin-dro", "auth", "observed"));
            s.SetCommitment(new("dr-act", "g-dr-probe-a", "auth", 1, "probe", 0, 4, 100, TargetId: "bin-dr-p"));
            s.ReportDirection(new("dr-act", "g-dr-probe-a", 1, 1, 0, 5, "dr-out", "bin-dr-p", "auth", "observed"));
            s.SetCommitment(new("dr-ctrl", "g-dr-scan-c", "auth", 1, "scan", 10, 13, 50, TargetId: "bin-dro"));
            s.ReportDirection(new("dr-ctrl", "g-dr-scan-c", 1, 1, 0, 15, "dr-out", "bin-dro", "auth", "observed"));
            s.SetCommitment(new("dr-ctrl", "g-dr-probe-c", "auth", 1, "probe", 0, 4, 100, TargetId: "bin-dr-p"));
            s.ReportDirection(new("dr-ctrl", "g-dr-probe-c", 1, 1, 0, 5, "dr-out", "bin-dr-p", "auth", "observed"));
            long batch = 0;
            StepTo(s, 3, ref batch);
            Require(s.ReadAutonomy(new("dr-act")).Actor!.Place == "dr-home" &&
                    s.ReadAutonomy(new("dr-ctrl")).Actor!.Place == "dr-home",
                "Both direction actors should have returned to dr-home at tick 3.");
            Require(s.ReadAutonomy(new("dr-act")).Actor!.Directions!.Single(d => d.Report.GoalId == "g-dr-scan-a").CheckedAt == 1,
                "Expected g-dr-scan-a CheckedAt == 1.");
            s.SetSensorPolicy(new("pol-dir-sw", 3, AffiliationId: "aff-dr", SweepDisprovesUntrackedSightings: true));
            s.ReportAreaSweep(new("sw-dir", 3, "aff-dr", SiteId: "dr-out", ObserverActorId: "dr-act"));
            var dirEvents = StepTo(s, 14, ref batch);
            Require(!dirEvents.Any(e => e.ActorId == "dr-act" && e.Step?.ActionId == "scan"),
                "Directions.Investigate departed toward checked remote lead disproven by sweep!");
            Require(dirEvents.Any(e => e.ActorId == "dr-ctrl" && e.Step?.ActionId == "scan" && e.SiteId == "dr-out"),
                "Unswept control actor dr-ctrl should have executed scan at dr-out.");
        }

        // R2-5: Succession.SettleEstate rejects exit predating SensorsObserverTick (live AND parked)
        string slotEst = Path.Combine(root, "sensor-r2-est.sim");
        var mfEst = Manifest("w-r2-est", ["economy", "social", "institutions"], ["accountIds", "openingBalances"]);
        var mfEstParked = Manifest("w-r2-est", ["economy", "social", "institutions"], ["accountIds", "openingBalances"], includeSensors: false);
        using (var s = EngineSession.Connect(mfEst, slotEst))
        {
            foreach (var (id, bal) in new[] { ("owner", 10L), ("heir", 0L), ("peer", 5L) })
            {
                s.BindActor(new($"hk-{id}", id, "member", Affiliations: ["aff-a"]));
                s.RecordLifecycle(new($"lc-s-{id}", 0, id, "seed", Stage: "adult", HomeSite: "siteA"));
                s.OpenAccount(new(id, "coin", bal));
            }
            s.OpenAccount(new("est-fund", "coin", 0));
            s.RecordSocial(new("soc-f", 0, "peer", "found", Subject: "g1"));
            s.RecordSocial(new("soc-j1", 0, "owner", "join", Subject: "g1"));
            s.RecordSocial(new("soc-j2", 0, "heir", "join", Subject: "g1"));
            s.RecordSocial(new("soc-v1", 0, "owner", "support", Subject: "g1", Other: "peer"));
            s.RecordSocial(new("soc-v2", 0, "heir", "support", Subject: "g1", Other: "peer"));
            s.Govern(new("civ-ch", 0, "g1", "peer", "charter", Site: "siteA", Account: "est-fund"));
            s.Govern(new("civ-con", 0, "g1", "peer", "contribute", Amount: 2, Reference: "fund"));
            s.Govern(new("civ-vol", 0, "g1", "peer", "volunteer"));
            s.Govern(new("civ-dep", 0, "g1", "peer", "dependent", Other: "heir"));
            s.Govern(new("civ-nom", 0, "g1", "owner", "nominate", Other: "heir"));
            s.Govern(new("civ-mat", 0, "g1", "peer", "mature", Other: "heir"));
            s.Govern(new("civ-acc", 0, "g1", "heir", "acceptEstate", Other: "owner", Reference: "civ-nom"));
            s.ReportSensorDetection(new("d-est", 10, "trk-est", "aff-a", "contact", 80, SiteId: "siteA", ObserverActorId: "owner"));

            Reject<ArgumentException>(() =>
                s.Govern(new("est-bad-live", 9, "g1", "owner", "settleEstate", Other: "heir", Reference: "civ-nom", Amount: 10)),
                "sensor observation");

            s.Configure(mfEstParked);
            Reject<ArgumentException>(() =>
                s.Govern(new("est-bad-parked", 9, "g1", "owner", "settleEstate", Other: "heir", Reference: "civ-nom", Amount: 10)),
                "sensor observation");
        }

        // R2-6: Pre-Configure Learn("intelligence", "sensors/...") prevents enabling sensors; tampered checkpoint rejected
        string slotCfg = Path.Combine(root, "sensor-r2-cfg.sim");
        var mfNoSens = Manifest("w-r2-cfg", ["memory", "retrieval"], ["witnesses"], includeSensors: false);
        var mfWithSens = Manifest("w-r2-cfg", ["memory", "retrieval"], ["witnesses"], includeSensors: true);
        using (var s = EngineSession.Connect(mfNoSens, slotCfg))
        {
            s.BindActor(new("hk-ca", "cfg-a", "surveyor", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            Require(s.Learn(new("sensors/manual-1", "intelligence", "reported", "host", 0, "Manual card.", ["cfg-a"])),
                "Opt-out Learn should permit sensors/ before sensors is enabled.");
            Reject<InvalidOperationException>(() => s.Configure(mfWithSens), "sensors/");
        }

        // R2-7: Region-only ReportSensorDetection & ShareSensorTrack expand sitesInRegion into wakeSites
        string slotReg7 = Path.Combine(root, "sensor-r2-reg7.sim");
        var mfReg7 = Manifest("w-r2-reg7", ["behavior", "regions"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfReg7, slotReg7))
        {
            s.DefineNeed(new("focus", 100, 5, 50));
            s.DefineNeed(new("rest", 100, 10, 5));
            s.DefineResource(new("data", 100));
            s.DefineResource(new("bed", 100));
            s.DefineAction(new("collect", 1, "data", 1, 1, [new("focus", 50)]));
            s.DefineAction(new("rest_act", 1, "bed", 1, 1, [new("rest", 50)]));
            s.BindActor(new("hk-r7a", "aut-r7a", "drone", Affiliations: ["aff-a"]));
            s.BindActor(new("hk-r7b", "aut-r7b", "drone", Affiliations: ["aff-b"]));
            s.AddNeed(new("aut-r7a", "focus", 80));
            s.AddNeed(new("aut-r7a", "rest", 90));
            s.AddNeed(new("aut-r7b", "focus", 80));
            s.AddNeed(new("aut-r7b", "rest", 90));
            s.SupplyTarget(new("tgt-r7", "data", 10, 1));
            s.SupplyTarget(new("cot-r7", "bed", 20, 1));
            s.DefineRegion(new("reg-r7", 0, "sector-r7", SiteIds: ["s-out-r7"]));
            s.SetSensorPolicy(new("pol-r7", 0, AffiliationId: "aff-a", StaleAfterTicks: 1, LostAfterTicks: 2));
            s.SetupAutonomy(new([
                new("s-home-r7", ["s-out-r7"], ["cot-r7"]),
                new("s-out-r7", ["s-home-r7"], ["tgt-r7"])
            ], Execution: "sim"));
            s.EnrollActor(new("aut-r7a", "s-home-r7", Threshold: 85, Importance: 5));
            s.EnrollActor(new("aut-r7b", "s-home-r7", Threshold: 85, Importance: 5));
            long batch = 0;
            StepTo(s, 4, ref batch);
            long tNow = s.ReadAutonomy(new("aut-r7a")).Tick;
            s.ReportSensorDetection(new("d-u1", tNow, "trk-u1", "aff-a", "contact", 80, SiteId: "s-other-r7"));
            s.ReportSensorDetection(new("d-r7", tNow + 1, "trk-r7", "aff-a", "contact", 80, RegionId: "sector-r7", ObserverActorId: "aut-r7a"));
            Require(s.ReadAutonomy(new("aut-r7a")).Actor!.Due == tNow + 1,
                "Region-only ReportSensorDetection did not wake aut-r7a when unrelated site transitioned.");
            s.ReportSensorDetection(new("d-u2", tNow + 1, "trk-u2", "aff-a", "contact", 80, SiteId: "s-other-r7b"));
            s.ShareSensorTrack(new("sh-r7", tNow + 2, "trk-r7", "trk-r7-b", "aff-a", "aff-b",
                SenderActorId: "aut-r7a", RecipientActorId: "aut-r7b", ConfidencePenalty: 10));
            Require(s.ReadAutonomy(new("aut-r7b")).Actor!.Due == tNow + 2,
                "Region-only ShareSensorTrack did not wake aut-r7b when unrelated site transitioned.");
        }

        // R2-7b: Region-only ReportSensorDetection without "regions" module sets wakeAllSites=true fallback even with unrelated site in wakeSites
        string slotReg7b = Path.Combine(root, "sensor-r2-reg7b.sim");
        var mfReg7b = Manifest("w-r2-7b", ["behavior"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfReg7b, slotReg7b))
        {
            s.DefineNeed(new("focus", 100, 5, 50));
            s.DefineNeed(new("rest", 100, 10, 5));
            s.DefineResource(new("data", 100));
            s.DefineResource(new("bed", 100));
            s.DefineAction(new("collect", 1, "data", 1, 1, [new("focus", 50)]));
            s.DefineAction(new("rest_act", 1, "bed", 1, 1, [new("rest", 50)]));
            s.BindActor(new("hk-7ba", "aut-7ba", "drone", Affiliations: ["aff-a"]));
            s.AddNeed(new("aut-7ba", "focus", 80));
            s.AddNeed(new("aut-7ba", "rest", 90));
            s.SupplyTarget(new("tgt-7b", "data", 10, 1));
            s.SupplyTarget(new("cot-7b", "bed", 20, 1));
            s.SetSensorPolicy(new("pol-7b", 0, AffiliationId: "aff-a", StaleAfterTicks: 1, LostAfterTicks: 2));
            s.SetupAutonomy(new([
                new("s-home-7b", ["s-out-7b"], ["cot-7b"]),
                new("s-out-7b", ["s-home-7b"], ["tgt-7b"])
            ], Execution: "sim"));
            s.EnrollActor(new("aut-7ba", "s-home-7b", Threshold: 85, Importance: 5));
            long batch = 0;
            StepTo(s, 4, ref batch);
            long tNow = s.ReadAutonomy(new("aut-7ba")).Tick;
            s.ReportSensorDetection(new("d-u7b", tNow, "trk-u7b", "aff-a", "contact", 80, SiteId: "s-other-7b"));
            Require(s.ReadAutonomy(new("aut-7ba")).Actor!.Due > tNow + 1, "aut-7ba should be asleep before region detection.");
            s.ReportSensorDetection(new("d-reg7b", tNow + 1, "trk-reg7b", "aff-a", "contact", 80, RegionId: "opaque-sector", ObserverActorId: "aut-7ba"));
            Require(s.ReadAutonomy(new("aut-7ba")).Actor!.Due == tNow + 1,
                "Region-only detection with disabled regions module must fall back to wakeAllSites.");
        }

        // R2-8: Forged-SHA256 AdvanceResult transition validation, Hops>0 ConfirmedSinceTick, AnchorStaleSinceTick, State=stale check, memory conflict
        string slotR8 = Path.Combine(root, "sensor-r2-8.sim");
        var mfR8 = Manifest("w-r2-8", ["memory", "retrieval"], ["witnesses"]);
        using (var s = EngineSession.Connect(mfR8, slotR8))
        {
            s.BindActor(new("hk-8a", "a8", "surveyor", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            s.BindActor(new("hk-8b", "b8", "surveyor", Affiliations: ["aff-b"], Capabilities: ["witness"]));
            s.SetSensorPolicy(new("p-8", 0, StaleAfterTicks: 2, LostAfterTicks: 10));
            s.ReportSensorDetection(new("d-8", 0, "trk-8", "aff-a", "contact", 90, SiteId: "s8", ObserverActorId: "a8"));
            s.AdvanceSensors(new("adv-8", 2));
            s.ShareSensorTrack(new("sh-8", 2, "trk-8", "trk-8b", "aff-a", "aff-b", SenderActorId: "a8", RecipientActorId: "b8", ConfidencePenalty: 5));
            s.Save();
        }
        SaveEdits.Refuse(mfR8, slotR8, "Invalid advance result transition payload in sensor checkpoint.", json =>
        {
            var adv = json["sensors"]!["events"]!.AsArray()
                .First(e => (string?)e!["kind"] == "advance")!.AsObject();
            adv["advanceResult"]!["transitions"]![0]!["trigger"] = "detection";
        });
        SaveEdits.Refuse(mfR8, slotR8, "Invalid shared sensor track provenance in checkpoint.", json =>
        {
            var trkB = json["sensors"]!["tracks"]!.AsArray()
                .First(t => (string?)t!["trackId"] == "trk-8b")!.AsObject();
            trkB["confirmedSinceTick"] = 0;
        });
        SaveEdits.Refuse(mfR8, slotR8, "Invalid staleSinceTick at sensor anchor in checkpoint.", json =>
        {
            var trkB = json["sensors"]!["tracks"]!.AsArray()
                .First(t => (string?)t!["trackId"] == "trk-8b")!.AsObject();
            trkB["anchorStaleSinceTick"] = 0;
        });
        SaveEdits.Refuse(mfR8, slotR8, "Sensor track state 'stale' disagrees with stale transition tick.", json =>
        {
            json["sensors"]!["defaultPolicy"]!["staleConfidenceThreshold"] = 99;
            var trkA = json["sensors"]!["tracks"]!.AsArray()
                .First(t => (string?)t!["trackId"] == "trk-8")!.AsObject();
            trkA["lastStateChangeTick"] = 0;
        });
        SaveEdits.Refuse(mfR8, slotR8, "Stored sensors history conflicts with manual 'sensors/' intelligence cards in memory.", json =>
        {
            json["memory"]!["cards"] = new JsonArray(new JsonObject
            {
                ["recordId"] = "sensors/forged-card",
                ["domain"] = "intelligence",
                ["basis"] = "reported",
                ["source"] = "host",
                ["tick"] = 0,
                ["text"] = "Forged manual sensors card.",
                ["knownTo"] = new JsonArray("a8"),
                ["public"] = false
            });
        });

        // R3-1 (PR #210 x V6-S3): AdditionalListeners audience scoping across VisibleContacts and VisibleEvidence
        string slotR3Multi = Path.Combine(root, "sensor-r3-multi.sim");
        var mfR3Multi = Manifest("w-r3-multi", ["behavior", "deliberation", "memory", "retrieval"],
            ["opportunities", "actionOutcomes", "witnesses"]);
        using (var s = EngineSession.Connect(mfR3Multi, slotR3Multi))
        {
            s.DefineNeed(new("need-m", 100, 1, 10));
            s.DefineResource(new("res-m", 100));
            s.DefineAction(new("act-m", 1, "res-m", 1, 1, [new("need-m", 20)]));
            s.BindActor(new("hk-m1", "a1", "agent", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            s.BindActor(new("hk-m2", "a2", "agent", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            s.BindActor(new("hk-m3", "a3", "agent", Affiliations: ["aff-a"], Capabilities: ["witness"]));
            s.BindActor(new("hk-mb1", "b1", "agent", Affiliations: ["aff-b"], Capabilities: ["witness"]));
            s.AddNeed(new("a1", "need-m", 40));
            s.SupplyTarget(new("tgt-multi", "res-m", 10, 1));
            s.SetSensorPolicy(new("pol-m", 0, EnforceBehaviorVisibility: true));
            s.ReportSensorDetection(new("det-m1", 0, "trk-multi", "aff-a", "identified", 90,
                SiteId: "site-m", SubjectId: "tgt-multi", SubjectKind: "target", ObserverActorId: "a1"));

            var sameAff = s.PrepareDecision(new("a1", 0, ListenerId: "a2") { AdditionalListeners = ["a3"] });
            Require(sameAff.VisibleContacts!.Select(c => c.TrackId).SequenceEqual(["trk-multi"]) &&
                    sameAff.VisibleEvidence.Any(e => e.Id == "sensors/trk-multi"),
                "Same-affiliation AdditionalListeners dropped shared sensor contact or evidence.");

            var mixedAff = s.PrepareDecision(new("a1", 0, ListenerId: "a2") { AdditionalListeners = ["a3", "b1"] });
            Require(mixedAff.VisibleContacts!.Length == 0 &&
                    !mixedAff.VisibleEvidence.Any(e => e.Id == "sensors/trk-multi"),
                "Cross-affiliation AdditionalListeners leaked private sensor contact or evidence!");
        }

        // R3-2 (PR #210 x V6-S3): Sensors without memory module in PrepareDecision + Digest sweep invalidation
        string slotR3NoMem = Path.Combine(root, "sensor-r3-nomem.sim");
        var mfR3NoMem = Manifest("w-r3-nomem", ["behavior", "deliberation"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfR3NoMem, slotR3NoMem))
        {
            s.DefineNeed(new("need-nm", 100, 1, 10));
            s.DefineResource(new("res-nm", 100));
            s.DefineAction(new("act-nm", 1, "res-nm", 1, 1, [new("need-nm", 20)]));
            s.BindActor(new("hk-nm", "a1", "agent", Affiliations: ["aff-a"]));
            s.AddNeed(new("a1", "need-nm", 40));
            s.SupplyTarget(new("tgt-nomem", "res-nm", 10, 1));
            s.SetSensorPolicy(new("pol-nm", 0, EnforceBehaviorVisibility: true));
            s.ReportSensorDetection(new("det-nm", 0, "trk-nomem", "aff-a", "identified", 90,
                SiteId: "site-nm", SubjectId: "tgt-nomem", SubjectKind: "target", ObserverActorId: "a1"));

            var pktAuto = s.PrepareDecision(new("a1", 0));
            Require(pktAuto.VisibleContacts!.Select(c => c.TrackId).SequenceEqual(["trk-nomem"]) &&
                    pktAuto.VisibleEvidence.Any(e => e.Id == "sensors/trk-nomem"),
                "PrepareDecision without memory missed automatic sensor contact or evidence.");

            var pkt = s.PrepareDecision(new("a1", 0) { Question = "Check tgt-nomem track status" });
            Require(pkt.VisibleContacts!.Select(c => c.TrackId).SequenceEqual(["trk-nomem"]) &&
                    pkt.VisibleEvidence.Any(e => e.Id == "sensors/trk-nomem"),
                "PrepareDecision without memory missed queried sensor contact or evidence.");

            s.ReportAreaSweep(new("sw-nm", 0, "aff-a", SiteId: "site-nm", ObserverActorId: "a1"));
            Reject<InvalidOperationException>(() => s.ResolveDecision(new(pkt.PacketId, "{\"choice\":1}")),
                "Stale decision packet");
        }
    }

    private static void CheckLongHorizonRolloverAndTamper(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";

            // 1. Sweeps rollover (> 256 per location) + save/reopen + tamper guards
            string swSlot = Path.Combine(root, $"roll-sweeps-{tag}.sim");
            var swMf = Manifest($"w-roll-sw-{tag}", ["memory"], ["witnesses"], enc);
            using (var s = EngineSession.Connect(swMf, swSlot))
            {
                s.BindActor(new("hk-a", "a1", "guard", Affiliations: ["aff-a"], Capabilities: ["witness"]));
                s.SetSensorPolicy(new("pol-sw-roll", 0, AffiliationId: "aff-a", SweepDisprovesUntrackedSightings: true));
                for (int t = 1; t <= 270; t++)
                    s.ReportAreaSweep(new($"sw-{t}", t, "aff-a", SiteId: "gate", ObserverActorId: "a1"));
                Require(s.SensorStatus().FoldedSweepTicks == 14, $"Expected 14 folded sweeps, got {s.SensorStatus().FoldedSweepTicks}.");
                s.Observe(new("mem-old", 5, "Saw crate at gate", ["a1"], Site: "gate"));
                s.Observe(new("mem-mid", 20, "Saw crate later at gate", ["a1"], Site: "gate"));
                // Oldest retained sweep is tick 15 (270 - 256 + 1 = 15): mem-old loses pre-eviction tick-6 coverage, mem-mid stays disproven by newer sweeps!
                Require(s.EvaluateSensorVisibility(new(ActorId: "a1", SiteId: "gate", AsOfTick: 10)).Visible,
                    "Expected tick<=14 sweep coverage to have rolled off leaving tick-10 pre-retention lookup visible.");
                Require(!s.EvaluateSensorVisibility(new(ActorId: "a1", SiteId: "gate", AsOfTick: 270)).Visible,
                    "Expected recent sweep coverage at gate to disprove sighting at tick 270.");
                s.Save();
            }
            using (var s = EngineSession.Connect(swMf, swSlot))
            {
                Require(s.SensorStatus().FoldedSweepTicks == 14, "Lost foldedSweepTicks after reload.");
                Require(s.ReportAreaSweep(new("sw-5000", 5000, "aff-a", SiteId: "gate", ObserverActorId: "a1")).Applied,
                    "Sweep at tick 5000 failed after rollover.");
                Require(s.SensorStatus().FoldedSweepTicks == 15, "Expected foldedSweepTicks == 15.");
            }
            SaveEdits.Refuse(swMf, swSlot, "Invalid sensors checkpoint header or counts.", json => json["sensors"]!["foldedSweepTicks"] = 0);
            SaveEdits.Refuse(swMf, swSlot, "Invalid sensors checkpoint header or counts.", json => json["sensors"]!["foldedSweepTicks"] = SensorsBook.MaxFoldedSensors + 1);
            SaveEdits.Refuse(swMf, swSlot, "Saved sensor sweep folding requires at least one full sweep log or full location table.", json =>
            {
                var ticks = json["sensors"]!["sweepCoverage"]![0]!["ticks"]!.AsArray();
                ticks.RemoveAt(0);
            });

            // 2. Contacts rollover (8,192 max) with live refusal, sparse vs dense parity, evicted-ID cross-affiliation reuse, and tamper checks
            string trkDenseSlot = Path.Combine(root, $"roll-trks-d-{tag}.sim");
            string trkSparseSlot = Path.Combine(root, $"roll-trks-s-{tag}.sim");
            var trkMf = Manifest($"w-roll-trk-{tag}", encoding: enc);
            using (var s = EngineSession.Connect(trkMf, trkDenseSlot))
            {
                s.BindActor(new("hk-a", "a1", "unit", Affiliations: ["aff-a"]));
                s.BindActor(new("hk-b", "b1", "unit", Affiliations: ["aff-b"]));
                s.SetSensorPolicy(new("pol-trk-roll", 0, StaleAfterTicks: 50, LostAfterTicks: 100));
                for (int i = 0; i < 8192; i++)
                    s.ReportSensorDetection(new($"d-{i}", 0, $"trk-{i:D4}", "aff-a", "contact", 90,
                        SiteId: i == 7500 ? "s-vic-1" : i == 7501 ? "s-vic-2" : i == 7502 ? "s-vic-3" : "s-base",
                        ObserverActorId: "a1"));
                // All 8,192 live -> 8,193rd must fail!
                Reject<ArgumentException>(() =>
                    s.ReportSensorDetection(new("d-over", 1, "trk-over", "aff-a", "contact", 90, SiteId: "s-base", ObserverActorId: "a1")),
                    "The limit 'sensorTracks' is reached: 8192.");
                // Disprove trk-7500..7502 at tick 1 (their transitions stay inside recentTransitions[1024]!). All other 8,189 stay confirmed!
                s.ReportAreaSweep(new("sw-vic-1", 1, "aff-a", SiteId: "s-vic-1", ObserverActorId: "a1"));
                s.ReportAreaSweep(new("sw-vic-2", 1, "aff-a", SiteId: "s-vic-2", ObserverActorId: "a1"));
                s.ReportAreaSweep(new("sw-vic-3", 1, "aff-a", SiteId: "s-vic-3", ObserverActorId: "a1"));
                // Adding trk-new-a evicts trk-7500; aff-b detects "trk-7500" evicting trk-7501; aff-a shares trk-0000 -> "trk-7501" evicting trk-7502!
                for (int t = 2; t <= 4; t++) s.AdvanceSensors(new($"adv-d-{t}", t));
                LimitProbe.Room(s, "sensorTracks", 3);
                Require(s.ReportSensorDetection(new("d-new-a", 4, "trk-new-a", "aff-a", "contact", 90, SiteId: "s-base", ObserverActorId: "a1")),
                    "Expected eviction of oldest terminal track trk-7500.");
                Require(s.ReportSensorDetection(new("d-reuse-b", 4, "trk-7500", "aff-b", "contact", 85, SiteId: "s-base", ObserverActorId: "b1")),
                    "Expected aff-b to reuse evicted trackId trk-7500 while evicting trk-7501.");
                Require(s.ShareSensorTrack(new("sh-reuse-b", 4, "trk-0000", "trk-7501", "aff-a", "aff-b", SenderActorId: "a1", RecipientActorId: "b1")),
                    "Expected ShareSensorTrack to reuse evicted trackId trk-7501 while evicting trk-7502.");
                LimitProbe.Room(s, "sensorTracks", 0);
                Require(s.SensorStatus().FoldedTracks == 3 && s.SensorStatus().Tracks.Length == 8192,
                    "Expected FoldedTracks==3 and retained count==8192.");
                s.Save();
            }
            using (var ss = EngineSession.Connect(trkMf, trkSparseSlot))
            {
                ss.BindActor(new("hk-a", "a1", "unit", Affiliations: ["aff-a"]));
                ss.BindActor(new("hk-b", "b1", "unit", Affiliations: ["aff-b"]));
                ss.SetSensorPolicy(new("pol-trk-roll", 0, StaleAfterTicks: 50, LostAfterTicks: 100));
                for (int i = 0; i < 8192; i++)
                    ss.ReportSensorDetection(new($"d-{i}", 0, $"trk-{i:D4}", "aff-a", "contact", 90,
                        SiteId: i == 7500 ? "s-vic-1" : i == 7501 ? "s-vic-2" : i == 7502 ? "s-vic-3" : "s-base",
                        ObserverActorId: "a1"));
                ss.ReportAreaSweep(new("sw-vic-1", 1, "aff-a", SiteId: "s-vic-1", ObserverActorId: "a1"));
                ss.ReportAreaSweep(new("sw-vic-2", 1, "aff-a", SiteId: "s-vic-2", ObserverActorId: "a1"));
                ss.ReportAreaSweep(new("sw-vic-3", 1, "aff-a", SiteId: "s-vic-3", ObserverActorId: "a1"));
                ss.AdvanceSensors(new("adv-s-4", 4));
                ss.ReportSensorDetection(new("d-new-a", 4, "trk-new-a", "aff-a", "contact", 90, SiteId: "s-base", ObserverActorId: "a1"));
                ss.ReportSensorDetection(new("d-reuse-b", 4, "trk-7500", "aff-b", "contact", 85, SiteId: "s-base", ObserverActorId: "b1"));
                ss.ShareSensorTrack(new("sh-reuse-b", 4, "trk-0000", "trk-7501", "aff-a", "aff-b", SenderActorId: "a1", RecipientActorId: "b1"));
                ss.Save();
            }
            using (var ds = EngineSession.Connect(trkMf, trkDenseSlot))
            using (var ss = EngineSession.Connect(trkMf, trkSparseSlot))
            {
                var dSt = ds.SensorStatus(new(IncludeHistory: true));
                var sSt = ss.SensorStatus(new(IncludeHistory: true));
                Require(dSt.TransitionSequence == sSt.TransitionSequence &&
                        dSt.FoldedTracks == sSt.FoldedTracks &&
                        dSt.Tracks.Select(t => (t.TrackId, t.AffiliationId, t.State)).SequenceEqual(sSt.Tracks.Select(t => (t.TrackId, t.AffiliationId, t.State))),
                    "Sparse vs dense contact eviction diverged!");
                Require(!ds.QuerySensorContacts(new(AffiliationId: "aff-a", IncludeDisproven: true)).Contacts.Any(t => t.TrackId is "trk-7500" or "trk-7501" or "trk-7502"),
                    "Evicted tracks still present under aff-a.");
                var affBIds = ss.QuerySensorContacts(new(AffiliationId: "aff-b")).Contacts
                    .Select(c => c.TrackId).Order(StringComparer.Ordinal).ToArray();
                Require(affBIds.SequenceEqual(["trk-7500", "trk-7501"]),
                    $"Reused trackIds trk-7500/trk-7501 missing for aff-b: {string.Join(',', affBIds)}.");
            }
            SaveEdits.Refuse(trkMf, trkSparseSlot, "Invalid sensor transition history entry in checkpoint.", json => json["sensors"]!.AsObject().Remove("foldedTracks"));
            SaveEdits.Refuse(trkMf, trkSparseSlot, "Invalid sensors checkpoint header or counts.", json => json["sensors"]!["tracks"]!.AsArray().RemoveAt(0));
            SaveEdits.Refuse(trkMf, trkSparseSlot, "Invalid sensors checkpoint header or counts.", json => json["sensors"]!["foldedTracks"] = SensorsBook.MaxFoldedSensors + 1);
            SaveEdits.Refuse(trkMf, trkSparseSlot, "Invalid sensors checkpoint header or counts.", json => json["sensors"]!["foldedTracks"] = 200);
            SaveEdits.Refuse(trkMf, trkSparseSlot, "Affiliation transition sequences do not sum to transitionSequence in sensor checkpoint.", json => json["sensors"]!["affiliationSequences"]![0]!["sequence"] = 1);

            // 3. Events rollover (65,536 max): Ordinal min-tick eviction, same-tick refusal, clock-backward on evicted replay, save/reopen, tick-0 burst tamper
            string evSlot = Path.Combine(root, $"roll-events-{tag}.sim");
            var evMf = Manifest($"w-roll-ev-{tag}", encoding: enc);
            using (var s = EngineSession.Connect(evMf, evSlot))
            {
                s.AdvanceSensors(new("ev-a", 0));
                s.AdvanceSensors(new("ev-A", 0));
                for (int i = 0; i < 65534; i++)
                    s.AdvanceSensors(new($"ev-{i}", 1));
                // Now eventLog has 2 events at tick 0 ("ev-A" < "ev-a" Ordinal) and 65,534 at tick 1. Calling at tick 1 evicts "ev-A"!
                Require(s.AdvanceSensors(new("ev-roll-1", 1)).Applied, "Expected ordinal-first tick-0 event evicted on tick 1.");
                Require(!s.AdvanceSensors(new("ev-a", 0)).Applied, "Expected tick-0 ev-a to still be retained after ev-A eviction.");
                Reject<ArgumentException>(() => s.AdvanceSensors(new("ev-A", 0)), "cannot move backward");
                // Evict remaining tick-0 event "ev-a"
                Require(s.AdvanceSensors(new("ev-roll-1b", 1)).Applied, "Expected second tick-0 event evicted on tick 1.");
                // Now ALL 65,536 retained events are at tick 1 -> another new event at tick 1 must fail!
                Reject<InvalidOperationException>(() => s.AdvanceSensors(new("ev-same-tick-fail", 1)), "capacity reached");
                // Advancing to tick 2 succeeds (foldedEvents == 3), evicting one tick-1 event.
                Require(s.AdvanceSensors(new("ev-roll-2", 2)).Applied, "Expected tick 2 advance after rollover.");
                Require(s.SensorStatus().FoldedEvents == 3, $"Expected 3 folded events, got {s.SensorStatus().FoldedEvents}.");
                // Current-tick replay still idempotent; evicted tick-0 replay now hits clock check!
                Require(!s.AdvanceSensors(new("ev-roll-2", 2)).Applied, "Expected idempotent current-tick replay.");
                Reject<ArgumentException>(() => s.AdvanceSensors(new("ev-a", 0)), "cannot move backward");
                s.Save();
            }
            using (var s = EngineSession.Connect(evMf, evSlot))
            {
                Require(s.SensorStatus().FoldedEvents == 3, "Lost foldedEvents after reload.");
                Require(s.AdvanceSensors(new("ev-roll-3", 3)).Applied && s.SensorStatus().FoldedEvents == 4,
                    "Post-reload event rollover failed.");
            }
            SaveEdits.Refuse(evMf, evSlot, "Invalid sensors checkpoint header or counts.", json => json["sensors"]!["foldedEvents"] = long.MaxValue);
            SaveEdits.Refuse(evMf, evSlot, "Invalid sensors checkpoint header or counts.", json =>
            {
                json["sensors"]!["events"]!.AsArray().RemoveAt(0);
            });
            // Tick-0 full log cannot have foldedEvents > 0
            string evBurstSlot = Path.Combine(root, $"roll-ev-burst-{tag}.sim");
            using (var s = EngineSession.Connect(evMf, evBurstSlot))
            {
                for (int i = 0; i < 65536; i++) s.AdvanceSensors(new($"b-{i}", 0));
                s.Save();
            }
            SaveEdits.Refuse(evMf, evBurstSlot, "Saved sensor event folding exceeds what its ticks allow.", json => json["sensors"]!["foldedEvents"] = 1);
        }
    }

    private static void CheckDefaultCleanSweepAndVillagerMeals(string root)
    {
        int RunVillager(bool sweepEvery7, bool optInUntracked)
        {
            string slot = Path.Combine(root, $"villager-{sweepEvery7}-{optInUntracked}.sim");
            var mf = Manifest($"w-vil-{sweepEvery7}-{optInUntracked}", ["behavior"], ["opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("hunger", 100, 3, 25));
            s.DefineResource(new("food", 10000));
            s.DefineAction(new("eat", 1, "food", 1, 1, [new("hunger", 35)]));
            s.BindActor(new("hk-v", "villager", "villager", Affiliations: ["aff-v"]));
            s.BindActor(new("hk-g", "guard", "guard", Affiliations: ["aff-v"]));
            s.AddNeed(new("villager", "hunger", 60));
            s.SupplyTarget(new("bakery", "food", 1000, 1));
            s.SetupAutonomy(new([
                new("home", ["market"], []),
                new("market", ["home"], ["bakery"])
            ], Execution: "sim"));
            s.EnrollActor(new("villager", "home", Threshold: 30, Importance: 5));
            if (optInUntracked)
                s.SetSensorPolicy(new("pol-vil-opt", 0, AffiliationId: "aff-v", SweepDisprovesUntrackedSightings: true));
            int meals = 0;
            long batch = 0;
            for (int t = 1; t <= 400; t++)
            {
                if (sweepEvery7 && t % 7 == 0)
                    s.ReportAreaSweep(new($"sw-g-{t}", t, "aff-v", SiteId: "market", ObserverActorId: "guard"));
                foreach (var ev in StepTo(s, t, ref batch))
                    if (ev.ActorId == "villager" && ev.Step?.ActionId == "eat")
                        meals++;
            }
            return meals;
        }

        int controlMeals = RunVillager(false, false);
        int defaultSweptMeals = RunVillager(true, false);
        int optInSweptMeals = RunVillager(true, true);
        Require(controlMeals > 50 && defaultSweptMeals == controlMeals,
            $"Routine clean sweeps harmed villager meals under default policy: control={controlMeals}, swept={defaultSweptMeals}.");
        Require(optInSweptMeals < controlMeals / 2,
            $"Opt-in SweepDisprovesUntrackedSightings did not suppress remote market visits: optIn={optInSweptMeals} vs control={controlMeals}.");

        // Identified disproven track IS still avoided even with default SweepDisprovesUntrackedSightings=false
        string slotDis = Path.Combine(root, "vil-disproven-subj.sim");
        var mfDis = Manifest("w-vil-dis", ["behavior"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfDis, slotDis))
        {
            s.DefineNeed(new("hunger", 100, 3, 40));
            s.DefineNeed(new("curiosity", 100, 0, 1));
            s.DefineResource(new("food", 1000));
            s.DefineResource(new("marker", 1000));
            s.DefineAction(new("eat", 1, "food", 1, 1, [new("hunger", 40)]));
            s.DefineAction(new("visit", 1, "marker", 1, 1, [new("curiosity", 1)]));
            s.BindActor(new("hk-v", "villager", "villager", Affiliations: ["aff-v"]));
            s.BindActor(new("hk-g", "guard", "guard", Affiliations: ["aff-v"]));
            s.AddNeed(new("villager", "hunger", 100));
            s.AddNeed(new("villager", "curiosity", 95));
            s.SupplyTarget(new("spoiled_crate", "food", 100, 1));
            s.SupplyTarget(new("good_bakery", "food", 100, 1));
            s.SupplyTarget(new("m-home", "marker", 100, 1));
            s.SupplyTarget(new("m-lane", "marker", 100, 1));
            s.SupplyTarget(new("m-mkt", "marker", 100, 1));
            s.SupplyTarget(new("m-spoil", "marker", 100, 1));
            s.SetupAutonomy(new([
                new("home", ["spoiled_site", "lane"], ["m-home"]),
                new("spoiled_site", ["home"], ["spoiled_crate", "m-spoil"]),
                new("lane", ["home", "market"], ["m-lane"]),
                new("market", ["lane"], ["good_bakery", "m-mkt"])
            ], Execution: "sim"));
            s.EnrollActor(new("villager", "home", Threshold: 50, Importance: 5));
            long batch = 0;
            // Seeding tour uses "visit" so "eat" never enters mind.Goals (AutonomyPlanning excludes committed action+target pairs)
            s.SetCommitment(new("villager", "g-lane", "auth", 1, "visit", 0, 4, 100, TargetId: "m-lane"));
            s.ReportDirection(new("villager", "g-lane", 1, 1, 0, 4, "lane", "m-lane", "auth", "observed"));
            StepTo(s, 4, ref batch);
            s.SetCommitment(new("villager", "g-mkt", "auth", 1, "visit", 4, 8, 100, TargetId: "m-mkt"));
            s.ReportDirection(new("villager", "g-mkt", 1, 1, 4, 8, "market", "m-mkt", "auth", "observed"));
            StepTo(s, 8, ref batch);
            s.SetCommitment(new("villager", "g-spoil", "auth", 1, "visit", 8, 13, 100, TargetId: "m-spoil"));
            s.ReportDirection(new("villager", "g-spoil", 1, 1, 8, 13, "spoiled_site", "m-spoil", "auth", "observed"));
            StepTo(s, 13, ref batch);
            s.SetCommitment(new("villager", "g-home", "auth", 1, "visit", 13, 16, 100, TargetId: "m-home"));
            s.ReportDirection(new("villager", "g-home", 1, 1, 13, 16, "home", "m-home", "auth", "observed"));
            StepTo(s, 16, ref batch);
            var mind16 = s.ReadAutonomy(new("villager")).Actor!;
            Require(mind16.Place == "home",
                $"Expected villager back at home at tick 16, was at {mind16.Place}.");
            Require(mind16.Sightings.Any(x => x.SiteId == "market" && x.Targets.Any(t => t.TargetId == "good_bakery")),
                "Missing market/good_bakery sighting at tick 16.");
            Require(mind16.Sightings.Any(x => x.SiteId == "spoiled_site" && x.Targets.Any(t => t.TargetId == "spoiled_crate")),
                "Missing spoiled_site/spoiled_crate sighting at tick 16.");
            // Guard identifies and disproves ONLY spoiled_crate at tick 16, and sweeps market clean at tick 16!
            s.ReportSensorDetection(new("d-spoil", 16, "trk-spoil", "aff-v", "identified", 90,
                SiteId: "spoiled_site", SubjectId: "spoiled_crate", SubjectKind: "target", ObserverActorId: "guard"));
            s.ReportAreaSweep(new("sw-spoil", 16, "aff-v", SiteId: "spoiled_site", ObserverActorId: "guard"));
            s.ReportAreaSweep(new("sw-mkt", 16, "aff-v", SiteId: "market", ObserverActorId: "guard"));
            Require(s.EvaluateSensorVisibility(new(ActorId: "guard", SubjectId: "spoiled_crate", SiteId: "spoiled_site")).Reason == "disproven",
                "Expected disproven identified track for spoiled_crate.");
            Require(s.EvaluateSensorVisibility(new(AffiliationId: "aff-v", TrackId: "trk-spoil", SubjectId: "other_target")).Reason == "unobserved",
                "TrackId+mismatched SubjectId should not match disproven track.");
            var after = StepTo(s, 50, ref batch);
            Require(!after.Any(e => e.ActorId == "villager" && e.SiteId == "spoiled_site"),
                "Villager returned to target whose own identified contact was disproven!");
            Require(after.Any(e => e.ActorId == "villager" && e.Step?.TargetId == "good_bakery"),
                "Villager failed to eat from untracked good_bakery after routine market sweep!");
        }
    }

    // What a sweep has ruled out counts or doesn't, depending on the policy. So a new policy for everybody
    // also concerns planners whose affiliation has nothing but sweeps on record (#485).
    private static void CheckGlobalPolicyWakesAfterSweeps(string root)
    {
        string slot = Path.Combine(root, "sensor-sweep-only.sim");
        var manifest = Manifest("w-sweep-only", ["behavior"], ["opportunities", "actionOutcomes"]);
        var s = TwoSleepers(manifest, slot);
        try
        {
            long batch = 0;
            long Due(string actor) => s.ReadAutonomy(new(actor)).Actor!.Due;
            void Change(long tick, SensorPolicyRequest policy, bool wakes)
            {
                StepTo(s, tick, ref batch);
                var (a, b) = (Due("aut-a"), Due("aut-b"));
                Require(a > tick && b > tick, $"Setup: both sleep at tick {tick}, not until {a} and {b}.");
                Require(s.SetSensorPolicy(policy), "Setup: the policy must apply.");
                Require(Due("aut-a") == (wakes ? tick : a), $"{policy.EventId} must {(wakes ? "" : "not ")}wake aut-a at tick {tick}, who is due at {Due("aut-a")}.");
                Require(Due("aut-b") == b, $"{policy.EventId} changes nothing for aut-b, whose side has no sweeps.");
            }
            StepTo(s, 1, ref batch);
            s.ReportAreaSweep(new("sweep", 1, "aff-a", SiteId: "s-out"));
            Change(2, new("only-ages", 2, StaleAfterTicks: 7, AllowStaleTargetSelection: true, EnforceBehaviorVisibility: true), wakes: false);
            Change(3, new("on", 3, SweepDisprovesUntrackedSightings: true), wakes: true);
            s.Save();
            s.Dispose();
            s = EngineSession.Connect(manifest, slot);
            Change(4, new("off", 4, SweepDisprovesUntrackedSightings: false), wakes: true);
            Change(5, new("off-again", 5, SweepDisprovesUntrackedSightings: false), wakes: false);

            // With a track, the other settings count, too. But not for a side with a policy of its own.
            StepTo(s, 6, ref batch);
            s.ReportSensorDetection(new("seen", 6, "track", "aff-a", "contact", 90, SiteId: "elsewhere"));
            Change(7, new("no-stale", 7, AllowStaleTargetSelection: false), wakes: true);
            StepTo(s, 8, ref batch);
            Require(s.SetSensorPolicy(new("own", 8, "aff-a", StaleAfterTicks: 7)), "Setup: aff-a has a policy of its own.");
            Change(9, new("stale-again", 9, AllowStaleTargetSelection: true), wakes: false);
            Change(10, new("on-again", 10, SweepDisprovesUntrackedSightings: true), wakes: false);
        }
        finally { s.Dispose(); }
    }

    private static EngineSession TwoSleepers(HostManifest manifest, string slot, bool region = false, int focus = 100)
    {
        var s = EngineSession.Connect(manifest, slot);
        s.DefineNeed(new("focus", 100, 0));
        s.DefineResource(new("data", 100));
        s.DefineAction(new("collect", 1, "data", 1, 1, [new("focus", 50)]));
        s.SupplyTarget(new("tgt", "data", 10, 1));
        if (region)
        {
            s.DefineRegion(new("north-def", 0, "north", SiteIds: ["s-out"]));
            s.DefineRegion(new("empty-def", 0, "empty"));
        }
        s.SetupAutonomy(new([new("s-home", ["s-out"], []), new("s-out", ["s-home"], ["tgt"])], Execution: "sim"));
        foreach (string side in new[] { "a", "b" })
        {
            s.BindActor(new($"hk-{side}", $"aut-{side}", "drone", Affiliations: [$"aff-{side}"]));
            s.AddNeed(new($"aut-{side}", "focus", focus));
            s.EnrollActor(new($"aut-{side}", "s-home"));
        }
        return s;
    }

    /// <summary>Both have been to the place once, are home again and sleep. Then something is dropped to make room, and whoever can count on the place again decides right away.</summary>
    private static void Dropped(string root, string name, string what, bool regions, Action<EngineSession> before, Action<EngineSession> fill, Action<EngineSession> last, bool wakesA, bool wakesB = false)
    {
        using var s = TwoSleepers(Manifest(name, regions ? ["behavior", "regions"] : ["behavior"], ["opportunities", "actionOutcomes"]), Path.Combine(root, name + ".sim"), regions, focus: 60);
        long batch = 0;
        long Due(string actor) => s.ReadAutonomy(new(actor)).Actor!.Due;
        long Folded() => (s.SensorStatus().FoldedSweepTicks ?? 0) + (s.SensorStatus().FoldedTracks ?? 0);
        StepTo(s, 10, ref batch);
        foreach (string who in new[] { "aut-a", "aut-b" })
            Require(s.ReadAutonomy(new(who)).Actor is { Place: "s-home" } m && m.Sightings.Any(x => x.SiteId == "s-out"), $"Setup: {who} is home and remembers the place.");
        before(s);
        StepTo(s, 11, ref batch);
        fill(s);
        StepTo(s, 12, ref batch);
        var (a, b) = (Due("aut-a"), Due("aut-b"));
        Require(a > 12 && b > 12 && Folded() == 0, $"Setup, {what}: both sleep, not until {a} and {b}, and nothing is gone.");
        last(s);
        Require(Folded() == 1, $"Setup, {what}: one is gone.");
        Require(Due("aut-a") == (wakesA ? 12 : a), $"{what}: aut-a {(wakesA ? "can count on the place again" : "notices nothing")}, but is due at {Due("aut-a")}.");
        Require(Due("aut-b") == (wakesB ? 12 : b), $"{what}: aut-b {(wakesB ? "hears of the sweep" : "notices nothing")}, but is due at {Due("aut-b")}.");
    }

    // Only so many sweeps are kept. When the oldest one goes, what it had ruled out counts again (#489).
    private static void CheckDroppedSweepWakes(string root)
    {
        int id = 0;
        void Drop(string what, SensorSweepRequest first, SensorSweepRequest last, bool wakesA, bool wakesB = false, bool counts = true, string? only = null, bool regions = true) =>
            Dropped(root, $"dropped-sweep-{++id}", what, regions,
                s =>
                {
                    s.SetSensorPolicy(new("counts", 10, only, StaleAfterTicks: 9, SweepDisprovesUntrackedSightings: counts));
                    s.ReportAreaSweep(first);
                },
                // Somebody else sweeps everywhere else, until there's no more room.
                s => { for (int i = 1; i < 4_096; i++) s.ReportAreaSweep(new($"sweep{i}", 11, "aff-c", SiteId: $"elsewhere{i}")); },
                s => s.ReportAreaSweep(last), wakesA, wakesB);
        var place = new SensorSweepRequest("first", 10, "aff-a", SiteId: "s-out");
        var region = new SensorSweepRequest("first", 10, "aff-a", RegionId: "north");
        var elsewhere = new SensorSweepRequest("one more", 12, "aff-c", SiteId: "elsewhere");
        foreach (bool counts in new[] { true, false })
        {
            Drop($"A place, sweeps count: {counts}", place, elsewhere, wakesA: counts, counts: counts);
            Drop($"A region, sweeps count: {counts}", region, elsewhere, wakesA: counts, counts: counts);
        }
        // What was dropped only matters to its own side, and the new sweep only to the side that swept.
        Drop("They don't know the dropped place, only the new one of the others", place with { SiteId = "far" }, elsewhere with { AffiliationId = "aff-b", SiteId = "s-out" }, wakesA: false, wakesB: true);
        Drop("The others know the dropped place, but not their new one", place, elsewhere with { AffiliationId = "aff-b" }, wakesA: true);
        Drop("A region without places", region with { RegionId = "empty" }, elsewhere, wakesA: false, only: "aff-a");
        Drop("A region, but nobody knows what's in it", region, elsewhere, wakesA: false, regions: false);
        Drop("A region, but nobody knows what's in it, and the others sweep", region, elsewhere with { AffiliationId = "aff-b" }, wakesA: false, regions: false);
    }

    // The same for finished tracks that had ruled out what they followed (#551).
    private static void CheckDroppedTrackWakes(string root)
    {
        int id = 0;
        void Drop(string what, SensorDetectionRequest first, bool swept, bool wakes, bool shared = false, bool regions = true) =>
            Dropped(root, $"dropped-track-{++id}", what, regions,
                s =>
                {
                    s.SetSensorPolicy(new("short", first.Tick, "aff-a", StaleAfterTicks: 1, LostAfterTicks: swept ? 100 : 2));
                    s.ReportSensorDetection(first);
                    if (swept) s.ReportAreaSweep(new("swept", 10, "aff-a", first.SiteId, first.RegionId));
                    Require(s.QuerySensorContacts(new(AffiliationId: "aff-a", IncludeDisproven: true)).Contacts.Single().State == (swept ? "disproven" : "confirmed"), $"Setup, {what}: the track.");
                },
                s => { for (int i = 1; i < 8_192; i++) s.ReportSensorDetection(new($"seen{i}", 11, $"other{i}", "aff-c", "contact", 90, SiteId: "elsewhere")); },
                s =>
                {
                    if (shared) s.ShareSensorTrack(new("shared", 12, "other1", "theirs", "aff-c", "aff-d"));
                    else s.ReportSensorDetection(new("one more", 12, "other", "aff-c", "contact", 90, SiteId: "elsewhere"));
                    Require(!s.QuerySensorContacts(new(AffiliationId: "aff-a", IncludeDisproven: true)).Contacts.Any(), $"Setup, {what}: the oldest track is gone.");
                }, wakes);
        var known = new SensorDetectionRequest("found", 10, "first", "aff-a", "identified", 90, SiteId: "s-out", SubjectId: "tgt");
        Drop("It ruled out the target", known, swept: true, wakes: true);
        Drop("It ruled out the target, and a shared one takes its place", known, swept: true, wakes: true, shared: true);
        Drop("It ruled out the target in a region", known with { SiteId = null, RegionId = "north" }, swept: true, wakes: true);
        Drop("It ruled out the target in a region, but nobody knows what's in it", known with { SiteId = null, RegionId = "north" }, swept: true, wakes: false, regions: false);
        Drop("They only lost it, a tick before", known with { Tick = 9 }, swept: false, wakes: false);
        Drop("Nobody knew what it was", known with { Fidelity = "contact", SubjectId = null }, swept: true, wakes: false);
    }

    private static void CheckDecisionPacketContactCaps(string root)
    {
        string slot = Path.Combine(root, "decision-caps.sim");
        var mf = Manifest("w-caps", ["behavior", "deliberation"], ["opportunities", "actionOutcomes"], "br2");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("hk-a1", "a1", "scout", Affiliations: ["aff-a"]));
            s.DefineNeed(new("n", 100, 1, 10));
            s.AddNeed(new("a1", "n", 50));
            s.SetSensorPolicy(new("pol-c", 0, StaleAfterTicks: 2, LostAfterTicks: 100));
            for (int i = 0; i < 50; i++)
                s.ReportSensorDetection(new($"d-{i}", i < 20 ? 0 : 2, $"trk-{i:D2}", "aff-a", "contact", 50 + (i % 50), SiteId: "s1", ObserverActorId: "a1"));
            s.ChooseAction(new("a1", 1, 2, []));
            var defPkt = s.PrepareDecision(new("a1", 2));
            Require(defPkt.VisibleContacts!.Length == 16 && defPkt.OmittedContacts == 34,
                $"Expected 16/34 default contact bounds, got {defPkt.VisibleContacts.Length}/{defPkt.OmittedContacts}.");
            // First entries must be confirmed (not stale) and highest confidence
            Require(defPkt.VisibleContacts[0].State == "confirmed" && defPkt.VisibleContacts[0].Confidence >= defPkt.VisibleContacts[15].Confidence,
                "Expected best-ranked confirmed contacts first.");
            var p5 = s.PrepareDecision(new("a1", 2) { MaxContacts = 5 });
            Require(p5.VisibleContacts!.Length == 5 && p5.OmittedContacts == 45, "Expected 5/45 for MaxContacts=5.");
            var p0 = s.PrepareDecision(new("a1", 2) { MaxContacts = 0 });
            Require(p0.VisibleContacts!.Length == 0 && p0.OmittedContacts == 50, "Expected 0/50 for MaxContacts=0.");
            var p100 = s.PrepareDecision(new("a1", 2) { MaxContacts = 100 });
            Require(p100.VisibleContacts!.Length == 50 && p100.OmittedContacts == 0, "Expected 50/0 for MaxContacts=100.");
            Reject<ArgumentException>(() => s.PrepareDecision(new("a1", 2) { MaxContacts = -1 }), "MaxContacts");
            Reject<ArgumentException>(() => s.PrepareDecision(new("a1", 2) { MaxContacts = 129 }), "MaxContacts");
        }

        var mfNoSens = Manifest("w-nosens", ["behavior", "deliberation"], ["opportunities", "actionOutcomes"], includeSensors: false);
        using (var s = EngineSession.Connect(mfNoSens))
        {
            s.BindActor(new("hk-a1", "a1", "scout"));
            s.DefineNeed(new("n", 100, 1, 10));
            s.AddNeed(new("a1", "n", 50));
            var noSensPkt = s.PrepareDecision(new("a1", 0));
            Require(noSensPkt.VisibleContacts == null && noSensPkt.OmittedContacts == null,
                "Expected null VisibleContacts/OmittedContacts when sensors disabled.");
        }
    }

    private static void CheckScopedStatusAndPerformance(string root)
    {
        // S1: actor and affiliation sensorStatus views must hide rival transition cadence & global folded counts
        string RunScoped(bool withRival)
        {
            string slot = Path.Combine(root, $"scoped-{withRival}.sim");
            var mf = Manifest($"w-scoped-{withRival}");
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("hk-a1", "a1", "scout", Affiliations: ["aff-a"]));
            s.BindActor(new("hk-b1", "b1", "scout", Affiliations: ["aff-b"]));
            s.SetSensorPolicy(new("pol-s", 0, StaleAfterTicks: 2, LostAfterTicks: 5));
            s.ReportSensorDetection(new("da-1", 0, "trk-a1", "aff-a", "contact", 90, SiteId: "s1", ObserverActorId: "a1"));
            var mismatch = s.EvaluateSensorVisibility(new(AffiliationId: "aff-a", TrackId: "trk-a1", SubjectId: "nonexistent"));
            Require(!mismatch.Visible && mismatch.Reason == "unobserved",
                "TrackId with non-null SubjectId must not match null-subject contact track.");
            if (withRival)
            {
                for (int i = 0; i < 40; i++)
                    s.ReportSensorDetection(new($"db-{i}", 0, $"trk-b-{i}", "aff-b", "contact", 80, SiteId: "s2", ObserverActorId: "b1"));
            }
            s.AdvanceSensors(new("adv-2", 2));
            s.ReportAreaSweep(new("sw-a", 3, "aff-a", SiteId: "s1", ObserverActorId: "a1"));
            var stAct = s.SensorStatus(new(View: "actor", ActorId: "a1", IncludeHistory: true));
            var stAff = s.SensorStatus(new(View: "affiliation", AffiliationId: "aff-a", IncludeHistory: true));
            var stWorld = s.SensorStatus(new(View: "world", IncludeHistory: true));
            Require(stAct.TransitionSequence == 3 && stAff.TransitionSequence == 3 &&
                    stAct.FoldedEvents == null && stAct.FoldedTracks == null && stAct.FoldedSweepTicks == null &&
                    stAff.RecentTransitions!.Select(x => x.Sequence).SequenceEqual([1L, 2L, 3L]),
                $"Scoped view leaked sequence or folded count: seq={stAct.TransitionSequence}");
            Require(!withRival || stWorld.TransitionSequence > 40, "World view missing rival transitions.");
            return JsonSerializer.Serialize(new { stAct, stAff });
        }
        Require(RunScoped(false) == RunScoped(true), "Rival sensor activity changed actor/affiliation sensorStatus payload!");

        // S2: Indexed planning with 100 actors, 100 ticks, and 1,000 rival tracks stays fast
        string perfSlot = Path.Combine(root, "perf-100x100.sim");
        var mfPerf = Manifest("w-perf", ["behavior"], ["opportunities", "actionOutcomes"]);
        using (var s = EngineSession.Connect(mfPerf, perfSlot))
        {
            s.DefineNeed(new("energy", 100, 1, 20));
            s.DefineResource(new("cell", 10000));
            s.DefineAction(new("charge", 1, "cell", 1, 1, [new("energy", 30)]));
            s.SupplyTarget(new("bin-cell", "cell", 10000, 1));
            s.SetupAutonomy(new([new("hub", ["outpost"], []), new("outpost", ["hub"], ["bin-cell"])], Execution: "sim"));
            for (int i = 0; i < 100; i++)
            {
                string id = $"bot-{i:D3}";
                s.BindActor(new($"hk-{id}", id, "bot", Affiliations: ["aff-a"]));
                s.AddNeed(new(id, "energy", 50));
                s.EnrollActor(new(id, "hub", Threshold: 20, Importance: 5));
            }
            s.BindActor(new("hk-r", "rival", "bot", Affiliations: ["aff-b"]));
            for (int k = 0; k < 1000; k++)
                s.ReportSensorDetection(new($"d-r-{k}", 0, $"trk-r-{k}", "aff-b", "identified", 90,
                    SiteId: "outpost", SubjectId: $"subj-{k}", ObserverActorId: "rival"));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long batch = 0;
            StepTo(s, 100, ref batch, budget: 512);
            sw.Stop();
            Console.WriteLine($"PASS S2 indexed 100-actor 100-tick planning with 1000 tracks in {sw.ElapsedMilliseconds}ms.");
            Require(sw.ElapsedMilliseconds < 5000, $"Indexed 100-actor planning too slow: {sw.ElapsedMilliseconds}ms.");
        }
    }
}
