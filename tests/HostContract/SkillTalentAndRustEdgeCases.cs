#nullable enable
using System.Diagnostics;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static partial class SkillTalentAndRustContract
{
    private static void CheckEdgeCasesCapsAndScaling(string root)
    {
        CheckGrantMasteryAndMath(root);
        CheckDecayedLevelEligibility(root);
        CheckGlobalSplitsInterleavedTransitionsAndPeakFloor(root);
        CheckHistoricalStartingPeakSameTickAndPolicies(root);
        CheckCapsScalingDomainOrderAndSourceReplay(root);
    }

    private static long AdvanceExact(EngineSession s, long targetTick)
    {
        for (int guard = 0; guard < 200; guard++)
        {
            var cur = s.ReadAutonomy(new());
            if (cur.Tick >= targetTick)
            {
                Require(cur.Tick == targetTick, $"Expected exact tick {targetTick}, got {cur.Tick}.");
                return cur.Tick;
            }
            s.AdvanceAutonomy(new(targetTick, 512, cur.Batch + 1));
        }
        throw new Exception($"AdvanceExact failed to reach tick {targetTick} (at {s.ReadAutonomy(new()).Tick}).");
    }

    private static void CheckGrantMasteryAndMath(string root)
    {
        string slot = Path.Combine(root, "grant-math.sim");
        var mf = new HostManifest(1, "w-gm", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "skills"]);
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([new("hall", [], [])], Execution: "host"));
        s.DefineProcedure(new("craft", 1, [new Operation("make", "raw", "done", 1)]));

        foreach (string a in (string[])["m0", "rnd", "minlo", "minhi"])
        {
            s.BindActor(new("h-" + a, a, "person"));
            s.AddNeed(new(a, "rest", 100));
            s.EnrollActor(new(a, "hall"));
            s.ReportFacility(new(a, "hall", "obs", 1, 0, true, true, []));
        }

        // 1. GrantMastery must use EvaluateDecay under custom "no rust" (not legacy RustDecay)
        s.SetSkillRustPolicy(new("p-norust-gm", 0, "smithing", GraceTicks: 0, TicksPerDecay: 0, FloorMode: "none"));
        string rec1 = CompleteOp(s, "ord-gm1", "m0", "hall", 0);
        long t1 = s.ReadAutonomy(new()).Tick;
        s.RecordSkillGain(new("g-gm1", t1, "m0", "smithing", "procedure", rec1, 20)); // Level = 20

        long tWait = AdvanceExact(s, t1 + 120);
        s.ReportFacility(new("m0", "hall", "obs", 2, tWait, true, true, []));
        string rec2 = CompleteOp(s, "ord-gm2", "m0", "hall", tWait);
        long t2 = s.ReadAutonomy(new()).Tick;
        Require(t2 - t1 >= 120, $"Expected >= 120 ticks between gains, got {t2 - t1}.");
        s.RecordSkillGain(new("g-gm2", t2, "m0", "smithing", "procedure", rec2, 20)); // 20 + 20 = 40 (old RustDecay would rust 20 -> 0!)
        Require(s.SkillStatus(new("m0", "smithing")).Skills.Single().Level == 40,
            "GrantMastery failed to use custom no-rust EvaluateDecay policy across idle gap.");

        // 8. Single-rounding integer math: baseGain=5, level=250 (tierPct=75), talent=15000 -> 5*75*15000/1_000_000 = 5 (double-rounding gives 4)
        s.SetStartingSkill(new("ss-rnd", t2, "rnd", "rounding", 250, "guild"));
        s.SetSkillTalent(new("tl-rnd", t2, "rnd", "rounding", 15_000, "apt"));
        s.ReportFacility(new("rnd", "hall", "obs", 2, t2, true, true, []));
        string recRnd = CompleteOp(s, "ord-rnd", "rnd", "hall", t2);
        long tRnd = s.ReadAutonomy(new()).Tick;
        s.RecordSkillGain(new("g-rnd", tRnd, "rnd", "rounding", "procedure", recRnd, 5));
        int rndLvl = s.SkillStatus(new("rnd", "rounding")).Skills.Single().Level;
        Require(rndLvl == 255, $"Expected single-rounded gain +5 (255), got {rndLvl}.");

        // 9. Minimum gain of 1 even when baseGain=1 and talentBps=1000
        s.SetSkillTalent(new("tl-minlo", tRnd, "minlo", "minf", 1_000, "slow"));
        s.ReportFacility(new("minlo", "hall", "obs", 2, tRnd, true, true, []));
        string recMinLo = CompleteOp(s, "ord-mlo", "minlo", "hall", tRnd);
        long tMinLo = s.ReadAutonomy(new()).Tick;
        s.RecordSkillGain(new("g-minlo", tMinLo, "minlo", "minf", "procedure", recMinLo, 1));
        Require(s.SkillStatus(new("minlo", "minf")).Skills.Single().Level == 1,
            "Minimum gain of 1 at novice level failed.");

        s.SetStartingSkill(new("ss-minhi", tMinLo, "minhi", "minf", 800, "master"));
        s.SetSkillTalent(new("tl-minhi", tMinLo, "minhi", "minf", 1_000, "slow"));
        s.ReportFacility(new("minhi", "hall", "obs", 2, tMinLo, true, true, []));
        string recMinHi = CompleteOp(s, "ord-mhi", "minhi", "hall", tMinLo);
        long tMinHi = s.ReadAutonomy(new()).Tick;
        s.RecordSkillGain(new("g-minhi", tMinHi, "minhi", "minf", "procedure", recMinHi, 1));
        Require(s.SkillStatus(new("minhi", "minf")).Skills.Single().Level == 801,
            "Minimum gain of 1 at master level failed.");
    }

    private static void CheckDecayedLevelEligibility(string root)
    {
        // 2. DecayedLevel must use EvaluateDecay under "no rust" for apprenticeship and crew eligibility
        string slot = Path.Combine(root, "decayed-elig.sim");
        var mf = new HostManifest(1, "w-elig", ["actorIds"], ["identity", "skills"]);
        using var s = EngineSession.Connect(mf, slot);
        foreach (string a in (string[])["oldmaster", "rustmaster", "app", "coord"])
            s.BindActor(new("h-" + a, a, "person"));

        s.SetSkillRustPolicy(new("p-forge-nr", 0, "forge", GraceTicks: 0, TicksPerDecay: 0, FloorMode: "none"));
        s.SetStartingSkill(new("ss-oldm", 0, "oldmaster", "forge", 850, "guild-roll"));
        s.SetSkillRustPolicy(new("p-rust-decay", 0, "rustdom", GraceTicks: 0, TicksPerDecay: 1, FloorMode: "none"));
        s.SetStartingSkill(new("ss-rustm", 0, "rustmaster", "rustdom", 850, "guild-roll"));
        const long tFuture = 2_000;
        Require(s.StartApprenticeship(new("ap-oldm", tFuture, "c-oldm", "oldmaster", "app", "forge", "hall", 2, MinMasterLevel: 800)),
            "Master under no-rust policy must remain eligible for StartApprenticeship after long idle gap.");
        Require(s.CreateCrewProject(new("cp-oldm", tFuture, "p-oldm", "coord", "Vault", [new("s1", "forge", 800, "hall")])),
            "CreateCrewProject failed.");
        Require(s.AssignCrewMember(new("as-oldm", tFuture, "p-oldm", "s1", "oldmaster", "coord")),
            "Master under no-rust policy must remain eligible for AssignCrewMember after long idle gap.");

        // Negative control: raw st.Level=850 that rusted below 800 must be rejected by DecayedLevel
        Reject<InvalidOperationException>(
            () => s.StartApprenticeship(new("ap-rustm", tFuture, "c-rustm", "rustmaster", "app", "rustdom", "hall", 2, MinMasterLevel: 800)),
            "Master lacks");
        Require(s.CreateCrewProject(new("cp-rustm", tFuture, "p-rustm", "coord", "Vault2", [new("s1", "rustdom", 800, "hall")])),
            "CreateCrewProject failed.");
        Reject<InvalidOperationException>(
            () => s.AssignCrewMember(new("as-rustm", tFuture, "p-rustm", "s1", "rustmaster", "coord")),
            "lacks required");
    }

    private static void CheckGlobalSplitsInterleavedTransitionsAndPeakFloor(string root)
    {
        string slot = Path.Combine(root, "splits-peak.sim");
        var mf = new HostManifest(1, "w-sp", ["actorIds"], ["identity", "skills"]);
        using var s = EngineSession.Connect(mf, slot);
        foreach (string a in (string[])["ga", "ia", "pa"])
            s.BindActor(new("h-" + a, a, "person"));

        // 3 & 4a & 4b setup: t=0 global (Grace: 0, TicksPerDecay: 10), t=10 pottery override, t=20 global change, t=40 carving override
        s.SetSkillRustPolicy(new("pg-0", 0, null, GraceTicks: 0, TicksPerDecay: 10, FloorMode: "none"));
        s.SetStartingSkill(new("ss-ga", 0, "ga", "weaving", 300, "src"));
        s.SetStartingSkill(new("ss-pot", 0, "ia", "pottery", 300, "src"));
        s.SetStartingSkill(new("ss-carv", 0, "ia", "carving", 300, "src"));
        s.SetSkillRustPolicy(new("ptd-0", 0, "td", GraceTicks: 0, TicksPerDecay: 1, FloorMode: "none"));
        s.SetStartingSkill(new("ss-pa", 0, "pa", "td", 520, "src"));

        // Domain-first ("pottery") at t=10 -> global at t=20 -> domain ("carving") at t=40 -> second global at t=70 -> td floor at t=70
        s.SetSkillRustPolicy(new("p-pot-10", 10, "pottery", GraceTicks: 0, TicksPerDecay: 2, FloorMode: "none"));
        s.SetSkillRustPolicy(new("pg-20", 20, null, GraceTicks: 0, TicksPerDecay: 1, FloorMode: "fixed", FloorLevel: 260));
        s.SetSkillRustPolicy(new("p-carv-40", 40, "carving", GraceTicks: 0, TicksPerDecay: 0, FloorMode: "none"));
        s.SetSkillRustPolicy(new("p-td-70", 70, "td", GraceTicks: 0, TicksPerDecay: 1, FloorMode: "tier"));
        s.SetSkillRustPolicy(new("pg-70", 70, null, GraceTicks: 0, TicksPerDecay: 1, FloorMode: "fixed", FloorLevel: 245));

        // 10. SetSkillTalent must refuse backward tick (tested without behavior module so SkillsBook enforces its own clock)
        Reject<ArgumentException>(
            () => s.SetSkillTalent(new("tl-back", 69, "ga", "weaving", 12_000, "back")),
            "backward");

        // 3. Global policy change splits idle time cleanly for "weaving" (no domain override):
        // [0,20): 20/10=2 -> 298; [20,70): 50/1=50 capped at fixed floor 260 -> 260; [70,100): 30/1=30 capped at floor 245 -> 245
        Require(s.SkillStatus(new("ga", "weaving", AsOfTick: 20)).Skills.Single().Level == 298, "Global split at t=20 mismatch.");
        Require(s.SkillStatus(new("ga", "weaving", AsOfTick: 50)).Skills.Single().Level == 268, "Global split at t=50 mismatch.");
        Require(s.SkillStatus(new("ga", "weaving", AsOfTick: 70)).Skills.Single().Level == 260, "Global split floor 260 at t=70 mismatch.");
        Require(s.SkillStatus(new("ga", "weaving", AsOfTick: 100)).Skills.Single().Level == 245, "Global split second change at t=100 mismatch.");

        // 4a. Domain-first ("pottery") followed by global updates: [0,10) under global = -1 -> 299; [10,50) under domain = -20 -> 279; unaffected by pg-20!
        int pot50 = s.SkillStatus(new("ia", "pottery", AsOfTick: 50)).Skills.Single().Level;
        Require(pot50 == 279, $"Domain-first transition failed under later global updates: got {pot50}, expected 279.");

        // 4b. Global transition at t=20 BEFORE domain override at t=40 ("carving"):
        // [0,20) global TicksPerDecay=10 -> -2 (298); [20,40) global TicksPerDecay=1 -> -20 (278); [40,80) domain no-rust -> 278
        int carv80 = s.SkillStatus(new("ia", "carving", AsOfTick: 80)).Skills.Single().Level;
        Require(carv80 == 278, $"Chronological global-then-domain transition failed: got {carv80}, expected 278.");

        // 5. Tier floor derived from PeakLevel (520 -> tier floor 500), NOT current Level (450 -> tier 200)
        var pa70 = s.SkillStatus(new("pa", "td", AsOfTick: 70)).Skills.Single();
        Require(pa70.Level == 450 && pa70.PeakLevel == 520, $"Expected pa at 70 to be 450/peak 520, got {pa70}.");
        var pa200 = s.SkillStatus(new("pa", "td", AsOfTick: 200)).Skills.Single();
        Require(pa200.Level == 450 && pa200.FloorLevel == 450 && pa200.PeakLevel == 520,
            $"Tier floor must use PeakLevel 520 (min(450,500)=450), not current Level 450 (200): {pa200}.");
    }

    private static void CheckHistoricalStartingPeakSameTickAndPolicies(string root)
    {
        string slot = Path.Combine(root, "hist-start-peak-same.sim");
        var mf = new HostManifest(1, "w-hsp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "skills"]);
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([new("hall", [], [])], Execution: "host"));
        s.DefineProcedure(new("craft", 1, [new Operation("make", "raw", "done", 1)]));

        s.BindActor(new("h-hist", "histActor", "person"));
        s.AddNeed(new("histActor", "rest", 100));
        s.EnrollActor(new("histActor", "hall"));
        s.ReportFacility(new("histActor", "hall", "obs", 1, 0, true, true, []));
        s.BindActor(new("h-bak", "baker", "person"));

        // 11. RustPolicies must respect historical AsOfTick
        AdvanceExact(s, 10);
        s.SetSkillRustPolicy(new("p-h1", 10, null, GraceTicks: 20, TicksPerDecay: 8, FloorMode: "none"));
        Require(s.SkillStatus(new(AsOfTick: 5)).RustPolicies == null, "AsOfTick before first policy must have null RustPolicies.");
        var pol15 = s.SkillStatus(new(AsOfTick: 15)).RustPolicies!.Single();
        Require(pol15.GraceTicks == 20 && pol15.TicksPerDecay == 8 && pol15.UpdatedTick == 10,
            $"AsOfTick=15 returned wrong global policy: {pol15}.");

        // 6 & 7: SetStartingSkill at t=10 (185), Gain #1 within grace crosses 200 -> 210 under tier floor, wait & Gain #2 at later tick
        s.SetSkillRustPolicy(new("p-hist", 10, "hist", GraceTicks: 5, TicksPerDecay: 1, FloorMode: "tier"));
        s.SetStartingSkill(new("ss-hist", 10, "histActor", "hist", 185, "guild-roll"));

        AdvanceExact(s, 12);
        string rec1 = CompleteOp(s, "ord-h1", "histActor", "hall", 12);
        long tGain1 = s.ReadAutonomy(new()).Tick;
        Require(tGain1 - 10 <= 5, $"Expected Gain #1 within grace (<=5), got tGain1={tGain1}.");
        s.RecordSkillGain(new("g-h1", tGain1, "histActor", "hist", "procedure", rec1, 25)); // 185 + 25 = 210

        long tMidGap = tGain1 + 25;
        long tGain2Tick = AdvanceExact(s, tGain1 + 35);
        s.ReportFacility(new("histActor", "hall", "obs", 2, tGain2Tick, true, true, []));
        string rec2 = CompleteOp(s, "ord-h2", "histActor", "hall", tGain2Tick);
        long tGain2 = s.ReadAutonomy(new()).Tick;
        s.RecordSkillGain(new("g-h2", tGain2, "histActor", "hist", "procedure", rec2, 20)); // from floor 200 -> 200 + 20*75/100 = 215
        var vNow2 = s.SkillStatus(new("histActor", "hist")).Skills.Single();
        Require(vNow2.Level == 215 && vNow2.PeakLevel == 215 && vNow2.Completions == 2,
            $"Expected GrantMastery after idle rust to floor 200 to yield 215, got {vNow2}.");

        // Now ask historical views (all AsOfTick < tGain2 trigger full replay from St.History!):
        var vBefore = s.SkillStatus(new("histActor", "hist", AsOfTick: 5)).Skills.Single();
        Require(vBefore.Level == 0 && vBefore.StartingLevel == null && vBefore.PeakLevel == null && vBefore.FloorLevel == null,
            $"Pre-starting AsOfTick=5 mismatch: {vBefore}.");

        var vStart = s.SkillStatus(new("histActor", "hist", AsOfTick: 11)).Skills.Single();
        Require(vStart.Level == 185 && vStart.PeakLevel == 185 && vStart.StartingLevel == 185 && vStart.Completions == 0,
            $"Historical view between StartingTick and Gain #1 must start from StartingLevel 185, got {vStart}.");

        var vAfter1 = s.SkillStatus(new("histActor", "hist", AsOfTick: tGain1)).Skills.Single();
        Require(vAfter1.Level == 210 && vAfter1.PeakLevel == 210 && vAfter1.Completions == 1,
            $"Historical view at Gain #1 must raise PeakLevel to 210, got {vAfter1}.");

        var vRustedToTierFloor = s.SkillStatus(new("histActor", "hist", AsOfTick: tMidGap)).Skills.Single();
        Require(vRustedToTierFloor.Level == 200 && vRustedToTierFloor.PeakLevel == 210 && vRustedToTierFloor.FloorLevel == 200,
            $"Historical view between gains must keep PeakLevel=210 and enforce tier floor 200: {vRustedToTierFloor}.");

        // Second global policy at later tick must not leak into earlier AsOfTick=15
        long tPol2 = AdvanceExact(s, tGain2 + 5);
        s.SetSkillRustPolicy(new("p-h2", tPol2, null, GraceTicks: 5, TicksPerDecay: 2, FloorMode: "none"));
        var pol15After = s.SkillStatus(new(AsOfTick: 15)).RustPolicies!.First(p => p.SkillDomain == null);
        Require(pol15After.GraceTicks == 20 && pol15After.TicksPerDecay == 8 && pol15After.UpdatedTick == 10,
            $"Future global policy leaked into historical AsOfTick=15: {pol15After}.");
        var polLate = s.SkillStatus(new(AsOfTick: tPol2 + 5)).RustPolicies!.First(p => p.SkillDomain == null);
        Require(polLate.GraceTicks == 5 && polLate.TicksPerDecay == 2 && polLate.UpdatedTick == tPol2,
            $"AsOfTick after second policy mismatch: {polLate}.");

        // 12. Two policies on the exact same tick: the last one wins
        s.SetSkillRustPolicy(new("p-same-1", tPol2, "baking", GraceTicks: 0, TicksPerDecay: 100, FloorMode: "none"));
        s.SetSkillRustPolicy(new("p-same-2", tPol2, "baking", GraceTicks: 0, TicksPerDecay: 1, FloorMode: "fixed", FloorLevel: 50));
        s.SetStartingSkill(new("ss-bak", tPol2, "baker", "baking", 80, "oven"));
        var bakPol = s.SkillStatus(new(SkillDomain: "baking", AsOfTick: tPol2)).RustPolicies!.Single(p => p.SkillDomain == "baking");
        Require(bakPol.TicksPerDecay == 1 && bakPol.FloorMode == "fixed" && bakPol.FloorLevel == 50,
            $"Same-tick second policy must win in view: {bakPol}.");
        int bakLevel = s.SkillStatus(new("baker", "baking", AsOfTick: tPol2 + 40)).Skills.Single().Level;
        Require(bakLevel == 50, $"Same-tick second policy must govern decay (expected 50, got {bakLevel}).");
    }

    private static void CheckCapsScalingDomainOrderAndSourceReplay(string root)
    {
        // 13. Caps (1024 policies, 256 talent updates) + O(P) scaling (1000 actors x 1024 policy changes)
        string capSlot = Path.Combine(root, "caps-scale.sim");
        var mfCap = new HostManifest(1, "w-caps", ["actorIds"], ["identity", "skills"]);
        using (var s = EngineSession.Connect(mfCap, capSlot))
        {
            for (int i = 0; i < 1000; i++)
            {
                string id = $"a-{i}";
                s.BindActor(new($"h-{i}", id, "person"));
                s.SetStartingSkill(new($"ss-{i}", 0, id, "smithing", 1000, "guild"));
            }

            // 1,024 global policy changes across ticks 1..1024: alternate TicksPerDecay=4 (odd) and TicksPerDecay=2 (even)
            long expectedLost = 0;
            for (int i = 1; i <= 1024; i++)
            {
                int td = (i & 1) == 1 ? 4 : 2;
                s.SetSkillRustPolicy(new($"pol-{i}", i, null, GraceTicks: 0, TicksPerDecay: td, FloorMode: "none"));
                long segStart = i;
                long segEnd = i < 1024 ? i + 1 : 2000;
                expectedLost += (segEnd / td) - (segStart / td);
            }
            Reject<InvalidOperationException>(
                () => s.SetSkillRustPolicy(new("pol-1025", 1025, null, GraceTicks: 0, TicksPerDecay: 2)),
                "1024");

            int expectedLevel = Math.Max(0, 1000 - (int)expectedLost);
            var sw = Stopwatch.StartNew();
            var status = s.SkillStatus(new(SkillDomain: "smithing", AsOfTick: 2000));
            sw.Stop();
            Require(status.Skills.Length == 1000, $"Expected 1000 actor skill rows, got {status.Skills.Length}.");
            for (int i = 0; i < status.Skills.Length; i++)
            {
                Require(status.Skills[i].Level == expectedLevel,
                    $"Actor {status.Skills[i].ActorId} level mismatch: {status.Skills[i].Level} != {expectedLevel}.");
            }
            Console.WriteLine($"#437 O(P) benchmark: 1000 actors x 1024 policy changes SkillStatus in {sw.ElapsedMilliseconds} ms (level={expectedLevel}).");
            Require(sw.ElapsedMilliseconds < 500,
                $"SkillStatus over 1000 actors x 1024 policies took {sw.ElapsedMilliseconds}ms (expected O(P) < 500ms).");

            // 256 talent updates cap per (actorId, skillDomain), independent across domains
            for (int i = 0; i < 256; i++)
                Require(s.SetSkillTalent(new($"tl-{i}", 1024, "a-0", "smithing", 10_000 + (i % 50), "train")), $"talent {i} failed");
            Reject<InvalidOperationException>(
                () => s.SetSkillTalent(new("tl-256", 1024, "a-0", "smithing", 12_000, "over-cap")),
                "256");
            Require(s.SetSkillTalent(new("tl-other-dom", 1024, "a-0", "weaving", 12_000, "fresh-domain")),
                "Talent cap must be isolated per (actorId, skillDomain).");
        }

        // 14. Deterministic RustPolicies save order + out-of-order rejection, and 15. repeated setStartingSkill with different source
        string ordSlot = Path.Combine(root, "policy-order.sim");
        var mfOrd = new HostManifest(1, "w-ord", ["actorIds"], ["identity", "skills"]);
        using (var s = EngineSession.Connect(mfOrd, ordSlot))
        {
            s.BindActor(new("h-b", "b", "person"));
            s.SetSkillRustPolicy(new("pz", 0, "z-craft", GraceTicks: 1, TicksPerDecay: 2));
            s.SetSkillRustPolicy(new("pa", 0, "a-craft", GraceTicks: 2, TicksPerDecay: 3));
            s.SetSkillRustPolicy(new("pm", 0, "m-craft", GraceTicks: 3, TicksPerDecay: 4));
            s.SetSkillRustPolicy(new("pg", 0, null, GraceTicks: 4, TicksPerDecay: 5));

            // 15. Repeated SetStartingSkill with identical vs different Source
            Require(s.SetStartingSkill(new("ss-src", 1, "b", "craft", 200, "src-1")), "initial SetStartingSkill failed");
            Require(!s.SetStartingSkill(new("ss-src", 1, "b", "craft", 200, "src-1")), "identical SetStartingSkill replay must return false");
            Reject<InvalidOperationException>(
                () => s.SetStartingSkill(new("ss-src", 1, "b", "craft", 200, "src-2")),
                "already identifies a different record");
            s.Save();
        }

        var doc = SaveEdits.Read(ordSlot);
        var savedPols = doc["skills"]!["rustPolicies"]!.AsArray();
        string?[] domains = savedPols.Select(n => (string?)n!["skillDomain"]).ToArray();
        Require(domains.SequenceEqual([null, "a-craft", "m-craft", "z-craft"]),
            $"Unexpected saved rustPolicies domain ordering: [{string.Join(", ", domains.Select(d => d ?? "null"))}].");

        SaveEdits.Refuse(mfOrd, ordSlot, "Invalid skills rust policy domain ordering", json =>
        {
            var arr = json["skills"]!["rustPolicies"]!.AsArray();
            var aNode = arr[1]!.DeepClone();
            var mNode = arr[2]!.DeepClone();
            arr[1] = mNode;
            arr[2] = aNode;
        });
        SaveEdits.Refuse(mfOrd, ordSlot, "Invalid skills rust policy ordering", json =>
        {
            var arr = json["skills"]!["rustPolicies"]!.AsArray();
            var gNode = arr[0]!.DeepClone();
            var aNode = arr[1]!.DeepClone();
            arr[0] = aNode;
            arr[1] = gNode;
        });
    }
}
