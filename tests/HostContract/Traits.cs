#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class TraitsContract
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

    private static string HexSha(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        int nl = Array.IndexOf(raw, (byte)'\n');
        return Convert.ToHexStringLower(SHA256.HashData(raw.AsSpan(nl + 1 + 32)));
    }

    private static HostManifest Manifest(
        string world,
        string[]? extraModules = null,
        string[]? extraProvides = null,
        string? encoding = null,
        CompactionPolicy? compaction = null)
    {
        var modules = new List<string> { "identity" };
        if (extraModules != null) modules.AddRange(extraModules);
        var cleanModules = modules.Distinct(StringComparer.Ordinal).ToArray();
        var provides = new List<string> { "actorIds" };
        if (cleanModules.Contains("behavior")) provides.AddRange(["opportunities", "actionOutcomes"]);
        if (extraProvides != null) provides.AddRange(extraProvides);
        return new(1, world, [.. provides.Distinct(StringComparer.Ordinal)], cleanModules)
        {
            CheckpointEncoding = encoding,
            Compaction = compaction
        };
    }

    private static void AdvanceExact(EngineSession s, long until, ref long batch)
    {
        for (int guard = 0; guard < 128; guard++)
        {
            var res = s.AdvanceAutonomy(new(until, 512, ++batch));
            if (res.Tick >= until && res.CaughtUp) return;
        }
        throw new Exception($"Autonomy did not catch up to tick {until}.");
    }

    private static void CheckCounterfactualChoicesAndAttribution(string root)
    {
        // 1a. Manual mode: single differing trait changes choice vs twin whose choice is unchanged.
        {
            string slot = Path.Combine(root, "cf-manual.sim");
            var mf = Manifest("cf-manual", ["behavior"], ["opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("plainA", "plainA", "person"));
            s.BindActor(new("gluttonB", "gluttonB", "person"));
            s.BindActor(new("sameA", "sameA", "person"));
            s.BindActor(new("sameB", "sameB", "person"));
            s.BindActor(new("mixC", "mixC", "person"));
            s.BindActor(new("bothD", "bothD", "person"));

            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineNeed(new("rest", 100, 0, 2));
            s.DefineResource(new("bread", 100));
            s.DefineResource(new("bed", 100));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 20)]) { Family = "kitchen" });
            s.DefineAction(new("nap", 1, "bed", 1, 1, [new("rest", 20)]) { Family = "sleep" });
            s.SupplyTarget(new("bakery", "bread", 50, 1));
            s.SupplyTarget(new("inn", "bed", 50, 1));

            // Base deficits: food missing=30 -> gain(food)=900-100=800*1=800; rest missing=25 -> gain(rest)=625-25=600*2=1200 => nap wins (1200 vs 800).
            foreach (string who in new[] { "plainA", "gluttonB", "mixC", "bothD" })
            {
                s.AddNeed(new(who, "food", 70));
                s.AddNeed(new(who, "rest", 75));
            }
            // Pair 2: rest=95 -> gain(rest)=(25-0)*2=50; food=50 -> gain(food)=2500-900=1600 => eat ALREADY wins easily (1600 vs 50).
            foreach (string who in new[] { "sameA", "sameB" })
            {
                s.AddNeed(new(who, "food", 50));
                s.AddNeed(new(who, "rest", 95));
            }

            s.DefineTrait(new("voracious", "diet", Public: false, NeedModifiers: [new("food", WeightBps: 40_000)]));
            s.DefineTrait(new("mild_nudge", "habit", Public: true, FamilyModifiers: [new("kitchen", 10_500)]));
            s.DefineTrait(new("redundant1", "over", Public: true, FamilyModifiers: [new("kitchen", 18_000)])); // +80%: 800*1.8=1440 > 1200
            s.DefineTrait(new("redundant2", "over2", Public: false, FamilyModifiers: [new("kitchen", 17_000)])); // +70%: 800*1.7=1360 > 1200

            s.SetTraits(new("gluttonB", ["voracious"]));
            s.SetTraits(new("sameB", ["voracious"]));
            s.SetTraits(new("mixC", ["voracious", "mild_nudge"]));
            s.SetTraits(new("bothD", ["redundant1", "redundant2"]));

            var opp = new Opportunity[] { new("bakery"), new("inn") };
            var dPlain = s.ChooseAction(new("plainA", 1, 0, opp));
            var dGlutton = s.ChooseAction(new("gluttonB", 1, 0, opp));
            Require(dPlain.Intent!.ActionId == "nap" && dPlain.TraitIds == null, $"Unexpected plainA: {dPlain}");
            Require(dGlutton.Intent!.ActionId == "eat" && dGlutton.TraitIds!.SequenceEqual(["voracious"]), $"Expected voracious on gluttonB, got {dGlutton}");

            var dSameA = s.ChooseAction(new("sameA", 1, 0, opp));
            var dSameB = s.ChooseAction(new("sameB", 1, 0, opp));
            Require(dSameA.Intent!.ActionId == "eat" && dSameB.Intent!.ActionId == "eat", "Expected same choice in pair 2.");
            Require(dSameB.Intent!.Score > dSameA.Intent!.Score && dSameA.TraitIds == null && dSameB.TraitIds == null,
                $"Expected no TraitIds when score increased without changing choice, got {dSameB}");

            // Single-decisive: removing mild_nudge still picks eat; removing voracious flips to nap => ONLY voracious named!
            var dMix = s.ChooseAction(new("mixC", 1, 0, opp));
            Require(dMix.Intent!.ActionId == "eat" && dMix.TraitIds!.SequenceEqual(["voracious"]),
                $"Expected only voracious on mixC, got [{string.Join(",", dMix.TraitIds ?? [])}]");

            // Redundant overdetermined: both redundant1 alone and redundant2 alone exceed nap(1200), while removing all falls back to nap(800<1200) => BOTH named!
            var dBoth = s.ChooseAction(new("bothD", 1, 0, opp));
            Require(dBoth.Intent!.ActionId == "eat" && dBoth.TraitIds!.SequenceEqual(["redundant1", "redundant2"]),
                $"Expected both redundant traits on bothD, got [{string.Join(",", dBoth.TraitIds ?? [])}]");

            // Check InspectActor ChoiceTraits & clearing after later trait-neutral choice.
            var inspGlutton = s.InspectActor(new("gluttonB", "world", AsOfTick: 0));
            Require(inspGlutton.Truth!.ChoiceTraits!.SequenceEqual(["voracious"]), "Missing Truth.ChoiceTraits on gluttonB.");
            Require(s.InspectActor(new("sameB", "world", AsOfTick: 0)).Truth!.ChoiceTraits == null, "Expected null ChoiceTraits on sameB.");

            s.ResolveAction(new("gluttonB", dGlutton.Intent.IntentId, 2, true));
            // Give gluttonB high food again and rest=10 so nap wins regardless -> ChoiceTraits clears on new turn!
            s.ReportNeedDelta(new("cf-manual", "rest-drop", "gluttonB", "rest", -65, 2, "host", "tired"));
            var dLater = s.ChooseAction(new("gluttonB", 2, 2, opp));
            Require(dLater.Intent!.ActionId == "nap" && dLater.TraitIds == null, "Expected null TraitIds on later neutral choice.");
            Require(s.InspectActor(new("gluttonB", "world", AsOfTick: 2)).Truth!.ChoiceTraits == null, "ChoiceTraits stayed stale after neutral turn.");
        }

        // 1b. Autonomous mode: StepAttribution "trait" causes + ChoiceReason.TraitIds + additive clamp check.
        {
            string slot = Path.Combine(root, "cf-auto.sim");
            var mf = Manifest("cf-auto", ["behavior"], ["actorIds", "habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineNeed(new("rest", 100, 0, 2));
            s.DefineResource(new("bread", 100));
            s.DefineResource(new("bed", 100));
            s.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 20)]) { Family = "kitchen" });
            s.DefineAction(new("nap", 1, "bed", 1, 2, [new("rest", 20)]) { Family = "sleep" });
            s.SupplyTarget(new("bakery", "bread", 50, 1));
            s.SupplyTarget(new("inn", "bed", 50, 1));
            s.SetupAutonomy(new([new("hall", [], ["bakery", "inn"])], Execution: "host") { AttributeCauses = true });

            foreach (string who in new[] { "autoNo", "autoFan", "autoSame" })
            {
                s.BindActor(new(who, who, "person"));
                s.AddNeed(new(who, "food", who == "autoSame" ? 50 : 70));
                s.AddNeed(new(who, "rest", who == "autoSame" ? 95 : 75));
            }
            s.DefineTrait(new("chef_soul", "work", Public: true, FamilyModifiers: [new("kitchen", 25_000)]));
            s.SetTraits(new("autoFan", ["chef_soul"]));
            s.SetTraits(new("autoSame", ["chef_soul"]));
            foreach (string who in new[] { "autoNo", "autoFan", "autoSame" })
                s.EnrollActor(new(who, "hall", Threshold: 99, Importance: 10));

            var adv = s.AdvanceAutonomy(new(5, 64, 1));
            var evNo = adv.Events.First(e => e.ActorId == "autoNo");
            var evFan = adv.Events.First(e => e.ActorId == "autoFan");
            var evSame = adv.Events.First(e => e.ActorId == "autoSame");
            Require(evNo.Step!.ActionId == "nap" && !evNo.Step.Attribution!.Causes.Any(c => c.Kind == "trait"), "autoNo unexpected trait cause.");
            Require(evFan.Step!.ActionId == "eat" && evFan.Step.Attribution!.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "chef_soul"),
                $"autoFan missing chef_soul StepCause: {evFan.Step.Attribution}");
            Require(s.ReadAutonomy(new("autoFan")).Actor!.Choice!.TraitIds!.SequenceEqual(["chef_soul"]), "Missing Mind.Choice.TraitIds on autoFan.");
            Require(evSame.Step!.ActionId == "eat" && !evSame.Step.Attribution!.Causes.Any(c => c.Kind == "trait") &&
                    s.ReadAutonomy(new("autoSame")).Actor!.Choice?.TraitIds == null,
                "autoSame chose same without trait change, should not name trait.");
        }
    }

    private static void CheckFractionalDecayTenThousandTickParity(string root)
    {
        static HostManifest MakeMf(string world, string? enc = null) =>
            Manifest(world, ["behavior"], ["opportunities", "actionOutcomes", "needDeltas"], enc);

        static void SetupThreeNeeds(EngineSession s)
        {
            s.DefineNeed(new("n3333", 10_000, 1, 1));
            s.DefineNeed(new("n5000", 10_000, 1, 1));
            s.DefineNeed(new("n12500", 10_000, 1, 1));
            s.DefineResource(new("dummy", 10));
            s.DefineAction(new("noop", 1, "dummy", 1, 1, [new("n3333", 1)]));
            s.SupplyTarget(new("d1", "dummy", 10, 1));
            s.DefineTrait(new("t3333", NeedModifiers: [new("n3333", DrainBps: 3_333)]));
            s.DefineTrait(new("t5000", NeedModifiers: [new("n5000", DrainBps: 5_000)]));
            s.DefineTrait(new("t12500", NeedModifiers: [new("n12500", DrainBps: 12_500)]));
            s.BindActor(new("p", "p", "person"));
            s.AddNeed(new("p", "n3333", 9_500));
            s.AddNeed(new("p", "n5000", 9_500));
            s.AddNeed(new("p", "n12500", 9_500));
            s.SetTraits(new("p", ["t3333", "t5000", "t12500"]));
        }

        // Exact fractional carry parity across 6,000 ticks (all three remain > 0: 9500 - 1999 = 7501, 9500 - 3000 = 6500, 9500 - 7500 = 2000)
        // plus 10,000-tick check for 3333/5000 bps and zero-clamp for 12500 bps.
        int[] expected6k = [9_500 - 1_999, 9_500 - 3_000, 9_500 - 7_500];
        int[] expected10k = [9_500 - 3_333, 9_500 - 5_000, 0];
        {
            using var s = EngineSession.Connect(MakeMf("frac-once"), Path.Combine(root, "frac-once.sim"));
            SetupThreeNeeds(s);
            s.ChooseAction(new("p", 1, 6_000, []));
            int[] got6k = s.ReadBehavior(new("p")).Levels!.Select(l => l.Level).ToArray();
            Require(got6k.SequenceEqual(expected6k), $"Mode 1 6k mismatch: got [{string.Join(",", got6k)}], expected [{string.Join(",", expected6k)}]");
            s.ChooseAction(new("p", 2, 10_000, []));
            int[] got10k = s.ReadBehavior(new("p")).Levels!.Select(l => l.Level).ToArray();
            Require(got10k.SequenceEqual(expected10k), $"Mode 1 10k mismatch: got [{string.Join(",", got10k)}], expected [{string.Join(",", expected10k)}]");
        }

        // Mode 2: One read per tick (ChooseAction(empty) advances tick 1..10_000 without mutating LevelState).
        {
            using var s = EngineSession.Connect(MakeMf("frac-readtick"), Path.Combine(root, "frac-readtick.sim"));
            SetupThreeNeeds(s);
            for (long t = 1; t <= 10_000; t++)
            {
                s.ChooseAction(new("p", t, t, []));
                var lvls = s.ReadBehavior(new("p")).Levels;
                if (t == 6_000)
                {
                    int[] got6k = lvls!.Select(l => l.Level).ToArray();
                    Require(got6k.SequenceEqual(expected6k), $"Mode 2 6k mismatch: got [{string.Join(",", got6k)}]");
                }
            }
            int[] got10k = s.ReadBehavior(new("p")).Levels!.Select(l => l.Level).ToArray();
            Require(got10k.SequenceEqual(expected10k), $"Mode 2 10k mismatch: got [{string.Join(",", got10k)}]");
        }

        // Mode 3: Non-clamping alternating delta (+5 / -5) on EVERY tick 1..6_000 (DecayCarry preserved across all 6k ticks!).
        {
            using var s = EngineSession.Connect(MakeMf("frac-deltatick"), Path.Combine(root, "frac-deltatick.sim"));
            SetupThreeNeeds(s);
            for (int t = 1; t <= 6_000; t++)
            {
                s.ChooseAction(new("p", t, t, []));
                int d = (t & 1) == 1 ? 5 : -5;
                s.ReportNeedDelta(new("frac-deltatick", $"d3-{t}", "p", "n3333", d, t, "host", "pulse"));
                s.ReportNeedDelta(new("frac-deltatick", $"d5-{t}", "p", "n5000", d, t, "host", "pulse"));
                s.ReportNeedDelta(new("frac-deltatick", $"d12-{t}", "p", "n12500", d, t, "host", "pulse"));
            }
            int[] got = s.ReadBehavior(new("p")).Levels!.Select(l => l.Level).ToArray();
            Require(got.SequenceEqual(expected6k), $"Mode 3 (delta every tick) mismatch: got [{string.Join(",", got)}]");
        }

        // Mode 4: Save & reopen EVERY tick 1..300 (br1 binary checkpoint in bytes, mutating every tick so DecayCarry is persisted 300 times)
        // then advance with deltas across 301..6_000 and verify exact parity with Modes 1..3.
        {
            string slot = Path.Combine(root, "frac-reopen.sim");
            var mf = MakeMf("frac-reopen", "br1");
            byte[] snapBytes;
            using (var s = EngineSession.Connect(mf, slot))
            {
                SetupThreeNeeds(s);
                s.Save();
            }
            snapBytes = File.ReadAllBytes(slot);
            for (int t = 1; t <= 300; t++)
            {
                using var s = EngineSession.OpenFromBytes(mf, snapBytes);
                s.ChooseAction(new("p", t, t, []));
                int d = (t & 1) == 1 ? 5 : -5;
                s.ReportNeedDelta(new("frac-reopen", $"r3-{t}", "p", "n3333", d, t, "host", "pulse"));
                s.ReportNeedDelta(new("frac-reopen", $"r5-{t}", "p", "n5000", d, t, "host", "pulse"));
                s.ReportNeedDelta(new("frac-reopen", $"r12-{t}", "p", "n12500", d, t, "host", "pulse"));
                snapBytes = s.ExportCheckpointBytes();
            }
            using var finalS = EngineSession.OpenFromBytes(mf, snapBytes);
            for (int t = 301; t <= 6_000; t++)
            {
                finalS.ChooseAction(new("p", t, t, []));
                int d = (t & 1) == 1 ? 5 : -5;
                finalS.ReportNeedDelta(new("frac-reopen", $"r3-{t}", "p", "n3333", d, t, "host", "pulse"));
                finalS.ReportNeedDelta(new("frac-reopen", $"r5-{t}", "p", "n5000", d, t, "host", "pulse"));
                finalS.ReportNeedDelta(new("frac-reopen", $"r12-{t}", "p", "n12500", d, t, "host", "pulse"));
            }
            int[] got = finalS.ReadBehavior(new("p")).Levels!.Select(l => l.Level).ToArray();
            Require(got.SequenceEqual(expected6k), $"Mode 4 (reopen every tick) mismatch: got [{string.Join(",", got)}]");
        }

        // Check autonomous wake crossing with 5000 bps (1/2 per tick, should NOT sleep too long OR wake prematurely at tick 1!).
        {
            string slot = Path.Combine(root, "frac-wake.sim");
            var mf = Manifest("frac-wake", ["behavior"], ["actorIds", "habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 1, 1));
            s.DefineResource(new("bread", 100));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 30)]));
            s.SupplyTarget(new("pantry", "bread", 50, 1));
            s.SetupAutonomy(new([new("home", [], ["pantry"])], Execution: "host"));
            s.BindActor(new("w", "w", "person"));
            s.DefineTrait(new("slow_meta", NeedModifiers: [new("food", DrainBps: 5_000)]));
            s.AddNeed(new("w", "food", 55));
            s.SetTraits(new("w", ["slow_meta"]));
            s.EnrollActor(new("w", "home", Threshold: 50, Importance: 10)); // Needs < 50 => drops from 55 to 49 = 6 points * 2 ticks = tick 12!
            var adv = s.AdvanceAutonomy(new(20, 64, 1));
            var actEv = adv.Events.FirstOrDefault(e => e.ActorId == "w" && e.Kind == "act");
            Require(actEv != null && actEv.Tick == 12,
                $"Expected wake+act at exact tick 12 under 5000 bps drain, got {(actEv?.Tick.ToString() ?? "none")}.");
        }
    }

    private static void CheckMidLifeTraitLeavesPastIntact(string root)
    {
        string slot = Path.Combine(root, "midlife.sim");
        var mf = Manifest("midlife", ["behavior", "affect", "skills"], ["actorIds", "habitat", "actions", "skillGains"]);
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("energy", 2_000, 2, 1));
        s.DefineResource(new("bed", 100));
        s.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 50)]));
        s.SupplyTarget(new("home_bed", "bed", 10, 1));
        s.SetupAutonomy(new([new("home", [], ["home_bed"])], Execution: "host"));
        s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 1, FallPerWindow: 1, SpeedWindowTicks: 1,
            NeedRules: [new("energy", 0, 20, -20)]));

        s.DefineTrait(new("fast_burn", NeedModifiers: [new("energy", DrainBps: 20_000)]));
        foreach (string who in new[] { "control", "late", "early" })
        {
            s.BindActor(new(who, who, "person"));
            s.AddNeed(new(who, "energy", 1_600));
        }
        s.SetTraits(new("early", ["fast_burn"], Tick: 0));
        long batch = 0;
        foreach (string who in new[] { "control", "late", "early" })
            s.EnrollActor(new(who, "home", Threshold: 5, Importance: 10)); // won't trigger before 600
        AdvanceExact(s, 100, ref batch);
        foreach (string who in new[] { "control", "late", "early" })
            s.SetStartingSkill(new($"sk-{who}", 100, who, "smith", 20, "background"));

        AdvanceExact(s, 500, ref batch);
        var m500 = s.AdvanceMood(new(500, EventId: "adv-500"));
        var behBeforeCtrl = s.ReadBehavior(new("control"));
        var behBeforeLate = s.ReadBehavior(new("late"));
        var behBeforeEarly = s.ReadBehavior(new("early"));
        var skBeforeLate = s.SkillStatus(new("late", AsOfTick: 500));
        var skBeforeCtrl = s.SkillStatus(new("control", AsOfTick: 500));
        var affBeforeCtrl = s.AffectStatus(new("control", AsOfTick: 500)).Actors[0];
        var affBeforeLate = s.AffectStatus(new("late", AsOfTick: 500)).Actors[0];
        var affBeforeEarly = s.AffectStatus(new("early", AsOfTick: 500)).Actors[0];

        Require(behBeforeLate.Levels![0].Level == 600 && behBeforeCtrl.Levels![0].Level == 600 &&
                behBeforeEarly.Levels![0].Level == 0,
            $"Unexpected tick-500 levels: ctrl={behBeforeCtrl.Levels![0].Level}, late={behBeforeLate.Levels![0].Level}, early={behBeforeEarly.Levels![0].Level}");
        Require(affBeforeLate.Morale == affBeforeCtrl.Morale && affBeforeLate.Morale > affBeforeEarly.Morale,
            "Late and control should share identical mood before tick 500 while early diverged.");

        // Assign fast_burn at tick 500: leaves tick 0..500 needs, mood, and skills completely untouched!
        s.SetTraits(new("late", ["fast_burn"], Tick: 500));
        var insp500Late = s.InspectActor(new("late", "world", AsOfTick: 500));
        var insp500Ctrl = s.InspectActor(new("control", "world", AsOfTick: 500));
        Require(insp500Late.Truth!.Needs![0].Level == insp500Ctrl.Truth!.Needs![0].Level, "Midlife assignment altered tick-500 need level!");
        Require(insp500Late.Epistemic.Affect!.Morale == insp500Ctrl.Epistemic.Affect!.Morale, "Midlife assignment altered tick-500 morale!");
        Require(s.SkillStatus(new("late", AsOfTick: 500)).Skills.SequenceEqual(skBeforeLate.Skills), "Midlife assignment altered prior skills!");
        Require(skBeforeLate.Skills.Select(k => k with { ActorId = "" }).SequenceEqual(skBeforeCtrl.Skills.Select(k => k with { ActorId = "" })),
            "Prior skills differ from control.");
        _ = m500;

        // Now advance 500 -> 580: control drops 80*2 = 160 -> 440; late drops 80*4 = 320 -> 280!
        AdvanceExact(s, 580, ref batch);
        s.AdvanceMood(new(580, EventId: "adv-580"));
        int lvlCtrlAfter = s.ReadBehavior(new("control")).Levels![0].Level;
        int lvlLateAfter = s.ReadBehavior(new("late")).Levels![0].Level;
        Require(lvlCtrlAfter == 440 && lvlLateAfter == 280,
            $"Expected post-500 divergence ctrl=440, late=280, got ctrl={lvlCtrlAfter}, late={lvlLateAfter}.");
    }

    private static void CheckDeterministicDrawBacktrackingAndRefusals(string root)
    {
        // 4a. 10,000 drawn actors, exclusion-free, limits respected, required categories satisfied, registration order invariant.
        var defsInOrder = new DefineTraitRequest[]
        {
            new("a1", "catA", Public: true), new("a2", "catA", Public: false), new("a3", "catA", Public: true),
            new("b1", "catB", Public: false), new("b2", "catB", Public: true), new("b3", "catB", Public: false),
            new("c1", "catC", Public: true), new("c2", "catC", Public: false), new("c3", "catC", Public: true),
            new("d1", "catD", Public: true), new("d2", "catD", Public: false), new("d3", null, Public: true),
        };
        var exclsInOrder = new TraitExclusionRequest[]
        {
            new("a1", "b1"), new("b2", "c2"), new("c1", "a2"), new("a3", "d1")
        };

        var drawnForward = new Dictionary<string, string[]>(StringComparer.Ordinal);
        {
            using var s = EngineSession.Connect(Manifest("draw-10k"), Path.Combine(root, "draw-10k.sim"));
            foreach (var d in defsInOrder) s.DefineTrait(d);
            foreach (var e in exclsInOrder) s.DefineTraitExclusion(e);

            var catOf = defsInOrder.Where(d => d.Category != null).ToDictionary(d => d.TraitId, d => d.Category!, StringComparer.Ordinal);
            var exSet = new HashSet<(string, string)>(exclsInOrder.Select(e =>
                string.CompareOrdinal(e.TraitA, e.TraitB) < 0 ? (e.TraitA, e.TraitB) : (e.TraitB, e.TraitA)));

            for (int i = 0; i < 10_000; i++)
            {
                string id = $"p{i:D5}";
                s.BindActor(new(id, id, "person"));
                var r = s.DrawTraits(new(id, Seed: 123456789L + i, MinCount: 3, MaxCount: 5, RequiredCategories: ["catA", "catB", "catC"]));
                Require(r.Applied && r.TraitIds.Length is >= 3 and <= 5, $"Bad count for {id}.");
                var catsPresent = new HashSet<string>(r.TraitIds.Where(t => catOf.ContainsKey(t)).Select(t => catOf[t]), StringComparer.Ordinal);
                Require(catsPresent.Contains("catA") && catsPresent.Contains("catB") && catsPresent.Contains("catC"),
                    $"Missing required category for {id}: [{string.Join(",", r.TraitIds)}]");
                for (int x = 0; x < r.TraitIds.Length; x++)
                    for (int y = x + 1; y < r.TraitIds.Length; y++)
                        Require(!exSet.Contains((r.TraitIds[x], r.TraitIds[y])), $"Exclusion violated on {id}");
                if (i < 200) drawnForward[id] = r.TraitIds;
            }
        }
        {
            using var s = EngineSession.Connect(Manifest("draw-rev"), Path.Combine(root, "draw-rev.sim"));
            foreach (var d in defsInOrder.Reverse()) s.DefineTrait(d);
            foreach (var e in exclsInOrder.Reverse()) s.DefineTraitExclusion(new(e.TraitB, e.TraitA));
            foreach (var kv in drawnForward.Reverse())
            {
                s.BindActor(new(kv.Key, kv.Key, "person"));
                var r = s.DrawTraits(new(kv.Key, Seed: 123456789L + int.Parse(kv.Key[1..]), MinCount: 3, MaxCount: 5,
                    RequiredCategories: ["catC", "catA", "catB"]));
                Require(r.TraitIds.SequenceEqual(kv.Value), $"Order dependence for {kv.Key}!");
            }
        }

        // 4b. Backtracking where greedy picks dead-end, plus unsatisfiable refusal leaving prior state unchanged.
        {
            using var s = EngineSession.Connect(Manifest("draw-bt"), Path.Combine(root, "draw-bt.sim"));
            // ca: a1, a2, a3; cb: b1, b2, b3.
            // Exclusions leave ONLY {a_win, b_win} compatible across ca x cb — 8 of 9 pairs blocked!
            foreach (var t in new[] { ("a1", "ca"), ("a2", "ca"), ("a3", "ca"), ("b1", "cb"), ("b2", "cb"), ("b3", "cb") })
                s.DefineTrait(new(t.Item1, t.Item2));
            foreach (string a in new[] { "a1", "a2", "a3" })
                foreach (string b in new[] { "b1", "b2", "b3" })
                    if (!(a == "a2" && b == "b3"))
                        s.DefineTraitExclusion(new(a, b));
            s.DefineTrait(new("keep", "extra"));
            s.BindActor(new("hero", "hero", "person"));
            s.SetTraits(new("hero", ["keep"]));

            // Try across 30 seeds — regardless of ranked first choice in ca or cb, MRV+backtracking MUST always find [a2, b3] (never get stuck!).
            for (long seed = 1; seed <= 30; seed++)
            {
                var d = s.DrawTraits(new("hero", Seed: seed, MinCount: 2, MaxCount: 2, RequiredCategories: ["ca", "cb"]));
                Require(d.TraitIds.SequenceEqual(["a2", "b3"]), $"Backtracking failed on seed {seed}: [{string.Join(",", d.TraitIds)}]");
            }

            // Now add exclusion ("a2", "keep")? Wait: hero doesn't have keep now; exclude ("a2", "b3")? Refused because hero has both!
            Reject<InvalidOperationException>(() => s.DefineTraitExclusion(new("a2", "b3")), "already has both");
            Reject<InvalidOperationException>(() => s.RemoveTrait(new("a2")), "assigned");
            // Unsatisfiable draw (req 3 categories with maxCount 2): leaves hero's ["a2", "b3"] unchanged!
            Reject<InvalidOperationException>(() => s.DrawTraits(new("hero", 99, 2, 2, ["ca", "cb", "extra"])), "More required");
            // All pairs incompatible when demanding ("ca", "cb", "extra") where keep excludes BOTH a2 and b3 -> refuses without mutating!
            s.DefineTraitExclusion(new("keep", "a2"));
            Reject<InvalidOperationException>(() => s.DrawTraits(new("hero", 99, 3, 3, ["ca", "cb", "extra"])), "satisfies");
            Require(s.TraitStatus(new("hero")).Actors.Single().TraitIds.SequenceEqual(["a2", "b3"]), "Refused DrawTraits mutated actor!");

            // Removing unused trait cleans exclusions cleanly; out-of-bounds rejected atomically.
            Reject<ArgumentException>(() => s.DefineTrait(new("bad_drain", NeedModifiers: [new("f", DrainBps: 40_001)])), "DrainBps");
            Reject<ArgumentException>(() => s.DefineTrait(new("bad_w", NeedModifiers: [new("f", WeightBps: 999)])), "WeightBps");
            Reject<ArgumentException>(() => s.DefineTrait(new("bad_p", FamilyModifiers: [new("fam", PreferenceBps: 25_001)])), "PreferenceBps");
            s.SetTraits(new("hero", []));
            Require(s.RemoveTrait(new("a1")).Applied, "Should remove unused trait.");
            Require(!s.RemoveTrait(new("a1")).Applied, "Repeated remove should return false.");
            Require(!s.TraitStatus().Exclusions.Any(x => x.TraitA == "a1" || x.TraitB == "a1"), "Exclusion for removed trait left behind.");
        }
    }

    private static void CheckExternalObserverByteParity(string root)
    {
        byte[] RunWorld(string name, bool withHidden)
        {
            string slot = Path.Combine(root, name + ".sim");
            var mf = Manifest(name, ["behavior"], ["opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 1, 1));
            s.DefineNeed(new("rest", 100, 1, 2));
            s.DefineResource(new("bread", 100));
            s.DefineResource(new("bed", 100));
            s.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 20)]) { Family = "kitchen" });
            s.DefineAction(new("nap", 1, "bed", 1, 2, [new("rest", 20)]) { Family = "sleep" });
            s.SupplyTarget(new("bakery", "bread", 50, 1));
            s.SupplyTarget(new("inn", "bed", 50, 1));
            s.BindActor(new("alice", "alice", "person"));
            s.BindActor(new("bob", "bob", "person"));
            s.AddNeed(new("alice", "food", 50));
            s.AddNeed(new("alice", "rest", 95));
            s.DefineTrait(new("tall", "build", Public: true));

            if (withHidden)
            {
                s.DefineTrait(new("secret_glut", "app", Public: false,
                    NeedModifiers: [new("food", WeightBps: 20_000)],
                    FamilyModifiers: [new("kitchen", 20_000)]));
                s.SetTraits(new("alice", ["secret_glut", "tall"]));
            }
            else
            {
                s.SetTraits(new("alice", ["tall"]));
            }

            // alice picks "eat" in both worlds, so action outcome & needs match; only hidden trait & score differ internally.
            var dec = s.ChooseAction(new("alice", 1, 0, [new("bakery"), new("inn")]));
            Require(dec.Intent!.ActionId == "eat" && dec.TraitIds == null, "Test setup should choose eat without trait delta.");

            // Self/World view differences only check non-external; external observer MUST get byte-identical JSON!
            object[] extViews =
            [
                s.InspectActor(new("alice", "actor", ObserverId: "bob", AsOfTick: 0)),
                s.TraitStatus(new(ActorId: "alice", ObserverId: "bob")),
                s.TraitStatus(new(ObserverId: "bob")),
                s.InclinationStatus(new(ActorId: "alice", ListenerId: "bob", AsOfTick: 0))
            ];
            return JsonSerializer.SerializeToUtf8Bytes(extViews);
        }

        byte[] cleanBytes = RunWorld("obs-clean", false);
        byte[] hiddenBytes = RunWorld("obs-hidden", true);
        Require(cleanBytes.SequenceEqual(hiddenBytes), "External observer received different bytes for actor with hidden traits!");

        // Also verify zero-hint privacy when ALL traits on alice are hidden AND a hidden trait decided the choice!
        byte[] RunZeroPublic(string name, bool withHidden)
        {
            string slot = Path.Combine(root, name + ".sim");
            using var s = EngineSession.Connect(Manifest(name, ["behavior"], ["opportunities", "actionOutcomes"]), slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineNeed(new("rest", 100, 0, 2));
            s.DefineResource(new("bread", 100));
            s.DefineResource(new("bed", 100));
            s.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 20)]) { Family = "kitchen" });
            s.DefineAction(new("nap", 1, "bed", 1, 2, [new("rest", 20)]) { Family = "sleep" });
            s.SupplyTarget(new("bakery", "bread", 50, 1));
            s.SupplyTarget(new("inn", "bed", 50, 1));
            s.BindActor(new("alice", "alice", "person"));
            s.BindActor(new("bob", "bob", "person"));
            s.AddNeed(new("alice", "food", withHidden ? 70 : 50));
            s.AddNeed(new("alice", "rest", withHidden ? 75 : 95));
            if (withHidden)
            {
                s.DefineTrait(new("hidden_chef", Public: false, FamilyModifiers: [new("kitchen", 25_000)]));
                s.SetTraits(new("alice", ["hidden_chef"]));
            }
            var dec = s.ChooseAction(new("alice", 1, 0, [new("bakery"), new("inn")]));
            Require(dec.Intent!.ActionId == "eat", "Both should choose eat.");
            if (withHidden)
            {
                Require(dec.TraitIds!.SequenceEqual(["hidden_chef"]), "Internal decision must name hidden_chef.");
                Require(s.InspectActor(new("alice", "actor", ObserverId: "alice", AsOfTick: 0)).Epistemic.ChoiceTraits!.SequenceEqual(["hidden_chef"]),
                    "Self view should see own hidden ChoiceTraits.");
            }
            object[] extViews =
            [
                s.TraitStatus(new(ActorId: "alice", ObserverId: "bob")),
                s.TraitStatus(new(ObserverId: "bob")),
                s.InspectActor(new("alice", "actor", ObserverId: "bob", AsOfTick: 0)).Epistemic with { Beliefs = [], Reports = [], Relationships = [], Groups = [] }
            ];
            return JsonSerializer.SerializeToUtf8Bytes(extViews);
        }
        Require(RunZeroPublic("z-none", false).SequenceEqual(RunZeroPublic("z-priv", true)),
            "Hidden ChoiceTraits or hidden TraitStatus leaked to external observer!");
    }

    private static void CheckPersistenceFoldingForksAndTamper(string root)
    {
        // 7a. br1, br2 with folding, ForkSession isolation, and parked identity round-trip.
        foreach (string enc in new[] { "br1", "br2" })
        {
            string slot = Path.Combine(root, $"persist-{enc}.sim");
            var mf = Manifest($"persist-{enc}", ["behavior", "memory"], ["actorIds", "witnesses", "habitat", "actions"],
                encoding: enc, compaction: enc == "br2" ? new(2, 2, 2) : null);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineNeed(new("food", 100, 1, 5));
                s.DefineResource(new("bread", 50));
                s.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 30)]));
                s.SupplyTarget(new("bakery", "bread", 30, 1));
                s.SetupAutonomy(new([new("town", [], ["bakery"])], Execution: "host"));
                s.BindActor(new("a1", "a1", "person"));
                s.AddNeed(new("a1", "food", 90));
                s.DefineTrait(new("fast_high_weight", "metab", Public: true,
                    NeedModifiers: [new("food", DrainBps: 15_000, WeightBps: 40_000)]));
                s.DefineTrait(new("alt_t", "other", Public: false));
                s.DefineTraitExclusion(new("fast_high_weight", "alt_t"));
                s.SetTraits(new("a1", ["fast_high_weight"]));
                s.EnrollActor(new("a1", "town", Threshold: 50, Importance: 100));

                long batch = 0;
                AdvanceExact(s, 3, ref batch);

                // ReadOnly fork refuses trait mutations; writable fork isolates mutations cleanly!
                var roFork = s.OpenFork(new(ReadOnly: true));
                var roSess = s.RequireFork(roFork.ForkId);
                Reject<InvalidOperationException>(() => roSess.SetTraits(new("a1", [])), "read-only");
                s.CloseFork(roFork.ForkId);

                var rwFork = s.OpenFork(new(ReadOnly: false, MaxOperations: 8, MaxTickAdvance: 10));
                var rwSess = s.RequireFork(rwFork.ForkId);
                rwSess.SetTraits(new("a1", ["alt_t"], Tick: 3));
                Require(rwSess.TraitStatus(new("a1")).Actors[0].TraitIds.SequenceEqual(["alt_t"]), "Writable fork trait mutation failed.");
                s.CloseFork(rwFork.ForkId);
                Require(s.TraitStatus(new("a1")).Actors[0].TraitIds.SequenceEqual(["fast_high_weight"]),
                    "Writable fork leaked into parent session!");

                // Sleep priority exceeds 101_000 under WeightBps=40_000 (verifies elevated AutonomyCheckpoint bound!).
                s.Save();
            }

            using (var r = EngineSession.OpenVerified(mf, slot, HexSha(slot)))
            {
                Require(r.TraitStatus(new("a1")).Actors[0].TraitIds.SequenceEqual(["fast_high_weight"]),
                    $"Reload {enc} lost traits.");
                // Park identity via memory-only Configure, save, reopen, re-enable identity!
                r.Configure(new(1, $"persist-{enc}", ["actorIds", "witnesses"], ["memory"]) { CheckpointEncoding = enc, Compaction = mf.Compaction });
                r.Save();
            }
            using (var parkedReopen = EngineSession.OpenVerified(mf, slot, HexSha(slot)))
            {
                Require(parkedReopen.TraitStatus(new("a1")).Actors[0].TraitIds.SequenceEqual(["fast_high_weight"]),
                    $"Unparking identity in {enc} lost traits!");
            }
        }

        // 7b. Single-field tamper suite on every saved field in TraitsImage, DecayCarry, Decision.TraitIds, ChoiceReason.TraitIds, Mind.Priority.
        {
            string slot = Path.Combine(root, "tamper-traits.sim");
            var mf = Manifest("tamper-traits", ["behavior"], ["opportunities", "actionOutcomes"]);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineNeed(new("food", 100, 1, 1));
                s.DefineNeed(new("rest", 100, 0, 2));
                s.DefineResource(new("bread", 50));
                s.DefineResource(new("bed", 50));
                s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 20)]));
                s.DefineAction(new("nap", 1, "bed", 1, 1, [new("rest", 20)]));
                s.SupplyTarget(new("bakery", "bread", 20, 1));
                s.SupplyTarget(new("inn", "bed", 20, 1));
                s.BindActor(new("a", "a", "person"));
                s.AddNeed(new("a", "food", 70));
                s.AddNeed(new("a", "rest", 75));
                s.DefineTrait(new("t1", "c1", Public: true, NeedModifiers: [new("food", DrainBps: 3_333, WeightBps: 40_000)]));
                s.DefineTrait(new("t2", "c2", Public: false));
                s.DefineTraitExclusion(new("t1", "t2"));
                s.SetTraits(new("a", ["t1"]));
                s.ChooseAction(new("a", 1, 1, [new("bakery"), new("inn")]));
                s.ReportNeedDelta(new("tamper-traits", "nd-1", "a", "food", 1, 1, "host", "nudge"));
                s.Save();
            }

            SaveEdits.Refuse(mf, slot, "Invalid traits checkpoint version or definitions.", doc => doc["traits"]!["version"] = 2);
            string tamperCat = "   ";
            SaveEdits.Refuse(mf, slot, "Supply a nonblank ID", doc => doc["traits"]!["definitions"]![0]!["category"] = tamperCat);
            SaveEdits.Refuse(mf, slot, "WeightBps must be between", doc => doc["traits"]!["definitions"]![0]!["needModifiers"]![0]!["weightBps"] = 50_000);
            SaveEdits.Refuse(mf, slot, "Saved trait definitions are out of order.", doc =>
            {
                var arr = doc["traits"]!["definitions"]!.AsArray();
                var second = arr[1]!.DeepClone();
                arr.RemoveAt(1);
                arr.Insert(0, second);
            });
            SaveEdits.Refuse(mf, slot, "Saved exclusion is not canonical.", doc =>
            {
                var ex = doc["traits"]!["exclusions"]![0]!.AsObject();
                ex["traitA"] = "t2";
                ex["traitB"] = "t1";
            });
            SaveEdits.Refuse(mf, slot, "Unknown actor 'ghost' in traits checkpoint.", doc => doc["traits"]!["actors"]![0]!["actorId"] = "ghost");
            SaveEdits.Refuse(mf, slot, "are mutually exclusive.", doc =>
                doc["traits"]!["actors"]![0]!["traitIds"] = JsonNode.Parse("[\"t1\",\"t2\"]"));
            SaveEdits.Refuse(mf, slot, "Invalid saved actor trait list.", doc =>
                doc["traits"]!["actors"]![0]!["traitIds"] = JsonNode.Parse("[]"));
            SaveEdits.Refuse(mf, slot, "Invalid saved level.", doc =>
                doc["behavior"]!["actors"]![0]!["levels"]![0]!["decayCarry"] = 10_000);
            SaveEdits.Refuse(mf, slot, "Invalid saved level.", doc =>
                doc["behavior"]!["actors"]![0]!["levels"]![1]!["decayCarry"] = 50);
            SaveEdits.Refuse(mf, slot, "Saved trait IDs must be strictly sorted and unique.", doc =>
                doc["behavior"]!["actors"]![0]!["last"]!["traitIds"] = JsonNode.Parse("[\"t2\",\"t1\"]"));
            SaveEdits.Refuse(mf, slot, "Invalid saved trait IDs.", doc =>
                doc["behavior"]!["actors"]![0]!["last"]!["traitIds"] = JsonNode.Parse("[]"));
            SaveEdits.Refuse(mf, slot, "Unknown saved trait 't1'.", doc =>
                doc.AsObject().Remove("traits"));
            var mfParked = new HostManifest(1, "tamper-traits", ["actorIds"], ["identity"]);
            SaveEdits.Refuse(mfParked, slot, "Unknown saved trait 't1'.", doc =>
                doc.AsObject().Remove("traits"));
            SaveEdits.Refuse(mf, slot, "Missing identity state for stored traits history.", doc =>
                doc.AsObject().Remove("identities"));
        }
        {
            // Verify Mind.Priority bounds: 101_001 refused without traits, accepted up to 401_000 with traits, 401_001 refused with traits!
            string slot = Path.Combine(root, "tamper-prio.sim");
            var mf = Manifest("tamper-prio", ["behavior"], ["actorIds", "habitat", "actions"]);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineNeed(new("food", 100, 0, 1));
                s.DefineResource(new("bread", 50));
                s.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 20)]));
                s.SupplyTarget(new("b", "bread", 20, 1));
                s.SetupAutonomy(new([new("h", [], ["b"])], Execution: "host"));
                s.BindActor(new("a", "a", "person"));
                s.AddNeed(new("a", "food", 90));
                s.BindActor(new("b", "b", "person"));
                s.AddNeed(new("b", "food", 90));
                s.DefineTrait(new("hiw", NeedModifiers: [new("food", WeightBps: 40_000)]));
                s.SetTraits(new("b", ["hiw"]));
                s.EnrollActor(new("a", "h", Threshold: 50, Importance: 10));
                s.EnrollActor(new("b", "h", Threshold: 50, Importance: 10));
                s.Save();
            }
            SaveEdits.Refuse(mf, slot, "Invalid saved schedule.", doc =>
                doc["behavior"]!["autonomy"]!["minds"]![0]!["priority"] = 101_001);
            SaveEdits.Refuse(mf, slot, "Invalid saved schedule.", doc =>
                doc["behavior"]!["autonomy"]!["minds"]![1]!["priority"] = 401_001);
        }
        {
            // Verify ChoiceReason.TraitIds & StepAttribution "trait" cause tampering are refused!
            string slot = Path.Combine(root, "tamper-choice.sim");
            var mf = Manifest("tamper-choice", ["behavior"], ["actorIds", "habitat", "actions"]);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineNeed(new("food", 100, 0, 1));
                s.DefineNeed(new("rest", 100, 0, 2));
                s.DefineResource(new("bread", 50));
                s.DefineResource(new("bed", 50));
                s.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 20)]) { Family = "kitchen" });
                s.DefineAction(new("nap", 1, "bed", 1, 2, [new("rest", 20)]));
                s.SupplyTarget(new("bakery", "bread", 20, 1));
                s.SupplyTarget(new("inn", "bed", 20, 1));
                s.SetupAutonomy(new([new("h", [], ["bakery", "inn"])], Execution: "host") { AttributeCauses = true });
                s.BindActor(new("a", "a", "person"));
                s.AddNeed(new("a", "food", 70));
                s.AddNeed(new("a", "rest", 75));
                s.DefineTrait(new("chef", FamilyModifiers: [new("kitchen", 25_000)]));
                s.SetTraits(new("a", ["chef"]));
                s.EnrollActor(new("a", "h", Threshold: 99, Importance: 10));
                long b = 0;
                AdvanceExact(s, 1, ref b);
                s.Save();
            }
            SaveEdits.Refuse(mf, slot, "Saved trait IDs must be strictly sorted and unique.", doc =>
                doc["behavior"]!["autonomy"]!["minds"]![0]!["choice"]!["traitIds"] = JsonNode.Parse("[\"z\",\"a\"]"));
            SaveEdits.Refuse(mf, slot, "Invalid saved trait IDs.", doc =>
                doc["behavior"]!["autonomy"]!["minds"]![0]!["choice"]!["traitIds"] = JsonNode.Parse("[]"));
            SaveEdits.Refuse(mf, slot, "Supply a nonblank ID", doc =>
            {
                var causes = doc["behavior"]!["autonomy"]!["minds"]![0]!["step"]!["attribution"]!["causes"]!.AsArray();
                foreach (var c in causes)
                    if ((string?)c!["kind"] == "trait") c["referenceId"] = "   ";
            });
            SaveEdits.Refuse(mf, slot, "Unknown saved trait 'chef'.", doc =>
                doc.AsObject().Remove("traits"));
            SaveEdits.Refuse(mf, slot, "Unknown saved trait 'chef'.", doc =>
            {
                doc.AsObject().Remove("traits");
                doc["behavior"]!["actors"]![0]!["last"]!.AsObject().Remove("traitIds");
                doc["behavior"]!["autonomy"]!["minds"]![0]!.AsObject().Remove("choice");
            });
            var mfParkedChoice = new HostManifest(1, "tamper-choice", ["actorIds"], ["identity"]);
            SaveEdits.Refuse(mfParkedChoice, slot, "Unknown saved trait 'chef'.", doc =>
            {
                doc.AsObject().Remove("traits");
                doc["behavior"]!["actors"]![0]!["last"]!.AsObject().Remove("traitIds");
                doc["behavior"]!["autonomy"]!["minds"]![0]!.AsObject().Remove("choice");
            });
        }
    }

    private static void CheckChallengerRegressions(string root)
    {
        // 1a. Unclaimed ShortageOrder + sustained suppression + traits (Finding 1).
        {
            string slot = Path.Combine(root, "reg-shortage.sim");
            var mf = Manifest("reg-shortage", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineNeed(new("rest", 100, 0, 1));
            s.DefineResource(new("slot", 20));
            s.SupplyTarget(new("bed", "slot", 10, 1));
            s.SetupAutonomy(new([new("hub", ["mill"], ["bed"]), new("mill", ["hub"], [])], Execution: "host")
            {
                AttributeCauses = true
            });
            s.DefineProcedure(new("craftWork", 1, [new("shape", "raw", "done", 1, Capability: "craft") { Family = "workshop" }]));
            s.DefineProcedure(new("haulWork", 1, [new("haul", "raw", "done", 1) { Family = "hauling" }]));
            s.BindActor(new("a", "a", "worker", Tags: ["craft"], Capabilities: ["witness"]));
            s.AddNeed(new("a", "food", 95));
            s.AddNeed(new("a", "rest", 95));
            s.DefineTrait(new("artisan", FamilyModifiers: [new("workshop", 25_000)]));
            s.SetTraits(new("a", ["artisan"]));
            s.EnrollActor(new("a", "hub", Threshold: 50, Importance: 10));
            s.DefineSustainedActivity(new("sleep", 1, "hub", IntervalTicks: 2, MinDuration: 2, MaxDuration: 10,
                [new("rest", 10)], TargetId: "bed", CheckInterval: 2, StopThreshold: 98));
            s.ReportFacility(new("a", "hub", "ops", 1, 0, true, true, []));

            // Unclaimed open shortages: trait swings "t-work" (50*100*2.5 = 12500) over "t-other" (60*100 = 6000) without KeyNotFoundException.
            Require(s.PostShortageOrder(new("t-other", "o-other", "sub1", 1, "raw", "haulWork", 1, "done", "hub", "ops", 50, Importance: 60)),
                "Expected unclaimed other shortage.");
            Require(s.PostShortageOrder(new("t-work", "o-work", "sub2", 1, "raw", "craftWork", 1, "done", "hub", "ops", 50, Importance: 50)),
                "Expected unclaimed workshop shortage.");

            long batch = 0;
            AdvanceExact(s, 0, ref batch);
            var aMind = s.ReadAutonomy(new("a")).Actor!;
            Require((aMind.Step?.Work?.OrderId == "o-work" || aMind.Choice?.GoalId == "o-work" ||
                s.OrderStatus(new("o-work")).Holder == "a") &&
                aMind.Choice?.TraitIds?.SequenceEqual(["artisan"]) == true &&
                aMind.Step?.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "artisan") == true,
                $"Expected artisan trait to claim/operate o-work with trait attribution without dryRun crash, got step={aMind.Step}, choice={aMind.Choice}.");
        }

        // 1b. Released/deposited shortage batch (Unclaimed = true in batches) evaluated via Claimed + traits (Finding 1).
        {
            string slot = Path.Combine(root, "reg-shortage-rel.sim");
            var mf = Manifest("reg-shortage-rel", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.SetupAutonomy(new([new("hub", ["mill"], []), new("mill", ["hub"], [])], Execution: "host")
            {
                AttributeCauses = true
            });
            s.DefineProcedure(new("twoStep", 1,
            [
                new("step1", "raw", "mid", 1) { Family = "workshop" },
                new("step2", "mid", "done", 1, Capability: "craft") { Family = "workshop" }
            ]));
            s.DefineProcedure(new("haulWork", 1, [new("haul", "raw", "done", 1, Capability: "craft") { Family = "hauling" }]));
            s.BindActor(new("b", "b", "worker", Capabilities: ["witness"]));
            s.BindActor(new("b2", "b2", "worker", Tags: ["craft"], Capabilities: ["witness"]));
            s.AddNeed(new("b", "food", 95));
            s.AddNeed(new("b2", "food", 95));
            s.DefineTrait(new("artisan", FamilyModifiers: [new("workshop", 25_000)]));
            s.SetTraits(new("b2", ["artisan"]));
            s.EnrollActor(new("b", "hub", Threshold: 50, Importance: 10));
            s.EnrollActor(new("b2", "hub", Threshold: 50, Importance: 10));
            s.ReportFacility(new("b", "hub", "ops", 1, 0, true, true, []));
            s.ReportFacility(new("b", "mill", "ops", 1, 0, true, true, []));
            s.ReportFacility(new("b2", "hub", "ops", 1, 0, true, true, []));
            s.ReportFacility(new("b2", "mill", "ops", 1, 0, true, true, []));

            s.PostShortageOrder(new("t-rel", "o-rel", "sub3", 1, "raw", "twoStep", 1, "done", "mill", "ops", 60, Importance: 55));
            Require(s.ClaimShortageOrder(new("t-rel", "b", "ops", 1, 0)), "b claim failed.");
            long batch = 0;
            AdvanceExact(s, 1, ref batch);
            var bStep = s.ReadAutonomy(new("b")).Actor!.Step!;
            Require(s.RespondAutonomy(new("b", bStep.Token, true) { Work = new("o-rel", "sub3", 1, "mid", "hub", "ops") }).Kind != "failed",
                "b mid step failed.");
            Require(s.ReleaseShortageOrder(new("t-rel", "b", "ops", 2, 1, "handoff", SiteId: "hub")),
                "Expected released partial ReleaseShortageOrder.");
            s.PostShortageOrder(new("t-alt", "o-alt", "sub4", 1, "raw", "haulWork", 1, "done", "mill", "ops", 60, Importance: 60));
            AdvanceExact(s, 2, ref batch);
            var b2Mind = s.ReadAutonomy(new("b2")).Actor!;
            Require(s.OrderStatus(new("o-alt")).Holder == null &&
                (s.OrderStatus(new("o-rel")).Holder == "b2" || b2Mind.Choice?.GoalId == "o-rel") &&
                b2Mind.Choice?.TraitIds?.SequenceEqual(["artisan"]) == true &&
                b2Mind.Step?.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "artisan") == true,
                $"Expected artisan b2 to evaluate Claimed over o-alt on released Unclaimed shortage with artisan attribution: altHolder={s.OrderStatus(new("o-alt")).Holder}, rel={s.OrderStatus(new("o-rel"))}, b2={b2Mind.Choice}/{b2Mind.Step}.");
        }

        // 2. socialVisit dwell completion + traits must NOT multiply Social.SpendTime or SocialExchangeDelta during dryRun (Finding 2).
        {
            (int GreetCount, string SocialJson) RunVisit(string worldName, bool withTrait)
            {
                string slot = Path.Combine(root, worldName + ".sim");
                var mf = Manifest(worldName, ["behavior", "social", "affect", "memory", "network"],
                    ["witnesses", "habitat", "actions"]);
                using var s = EngineSession.Connect(mf, slot);
                s.BeginDeltaFeed(new(128));
                s.DefineNeed(new("energy", 100, 0, 1));
                s.BindActor(new("hk-alice", "alice", "resident", Capabilities: ["witness"]));
                s.BindActor(new("hk-bob", "bob", "resident", Capabilities: ["witness"]));
                s.AddNeed(new("alice", "energy", 95));
                s.AddNeed(new("bob", "energy", 95));
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "sim"));
                s.EnrollActor(new("alice", "hub", Threshold: 40)
                {
                    Discretionary = new(Enabled: true, Cooldown: 10, DwellTicks: 1, SocialWeight: 120,
                        GatheringWeight: 0, SelfMaintenanceWeight: 0)
                });
                s.EnrollActor(new("bob", "hub", Threshold: 40));
                if (withTrait)
                {
                    s.DefineTrait(new("mild", NeedModifiers: [new("energy", WeightBps: 10_500)]));
                    s.SetTraits(new("alice", ["mild"]));
                }
                s.RecordSocial(new("talk-a", 0, "alice", "talk", Value: "on"));
                s.RecordSocial(new("talk-b", 0, "bob", "talk", Value: "on"));
                s.Observe(new("mem-bob", 0, "Pleasant greeting with bob.", ["alice"], Site: "hub", Kind: "social", Subject: "bob"));

                long batch = 0;
                AdvanceExact(s, 4, ref batch);
                var entries = s.PollDeltas(new(0, 128)).Entries;
                int compCount = entries.Count(e => e.Kind == "discretionaryCompleted" && e.ActorId == "alice" && e.SubjectId == "socialVisit");
                Require(compCount == 1, $"Expected exactly 1 socialVisit completion in {worldName}, got {compCount}.");
                int greetCount = entries.Count(e => e.Kind == "socialExchange" && e.ActorId == "alice" && e.ExchangeKind == "greet");
                return (greetCount, JsonSerializer.Serialize(s.ReadSocial(new("alice"))));
            }

            var noTrait = RunVisit("reg-sv-clean", false);
            var withTrait = RunVisit("reg-sv-trait", true);
            Require(withTrait.GreetCount == 1 && noTrait.GreetCount == 1,
                $"socialVisit dwell leaked extra SocialExchangeDelta greet on dryRun: clean={noTrait.GreetCount}, trait={withTrait.GreetCount}.");
            Require(withTrait.SocialJson == noTrait.SocialJson,
                "socialVisit dwell mutated Social relationship differently when dryRun passes executed.");
        }

        // 3. Counterfactual FindWork & Cooperation use evalActor.Levels rather than stale actors[who].Levels (Finding 3).
        {
            // 3a. Cook procedure waits for Start=2 so actors["alice"].Levels.At remains 0 while evalActor.Levels is materialized at tick 2 (35 < 50 vs unburned 55 >= 50).
            string slot = Path.Combine(root, "reg-findwork-levels.sim");
            var mf = Manifest("reg-findwork-levels", ["behavior"], ["witnesses", "habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 10, 1));
            s.DefineResource(new("bread", 50));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 40)]));
            s.SupplyTarget(new("bakery", "bread", 50, 1));
            s.SetupAutonomy(new([new("hub", [], ["bakery"])], Execution: "host") { AttributeCauses = true });
            s.DefineProcedure(new("cook", 1, [new("bake", "raw", "done", 1, Start: 2, Effects: [new("food", -26)])]));
            s.BindActor(new("hk-alice", "alice", "resident", Capabilities: ["witness"]));
            s.AddNeed(new("alice", "food", 75));
            s.DefineTrait(new("fast_burn", NeedModifiers: [new("food", DrainBps: 20_000)]));
            s.DefineTrait(new("benign", Public: true));
            s.SetTraits(new("alice", ["benign", "fast_burn"]));
            s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));
            s.ReportFacility(new("alice", "hub", "ops", 1, 0, true, true, []));
            s.OpenOrder(new("ord-c", "alice", "sub", 1, "raw", "cook", 1, "done", "hub", "ops", 40, Importance: 90));

            long batch = 0;
            AdvanceExact(s, 2, ref batch);
            var aChoice = s.ReadAutonomy(new("alice")).Actor!;
            Require(aChoice.Step?.ActionId == "eat" && aChoice.Choice?.TraitIds == null,
                $"Expected FindWork with evalActor.Levels (35) to pick eat cleanly without false TraitIds, got step={aChoice.Step}, choice={aChoice.Choice}.");
        }
        {
            // 3b. Same stale actors.At == 0 vs tick 2/3 evalActor.Levels across Cooperation WouldTryOrganize + TryOrganize.
            string slot = Path.Combine(root, "reg-coop-levels.sim");
            var mf = Manifest("reg-coop-levels",
                ["behavior", "economy", "social", "institutions", "cooperation"],
                ["witnesses", "habitat", "actions", "accountIds", "openingBalances"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 10, 1));
            s.SetupAutonomy(new([new("hub", [], [])], Execution: "sim") { AttributeCauses = true });
            s.BindActor(new("hk-alice", "alice", "resident", Capabilities: ["witness"]));
            s.BindActor(new("hk-bob", "bob", "resident", Capabilities: ["witness"]));
            s.AddNeed(new("alice", "food", 85));
            s.AddNeed(new("bob", "food", 99));
            s.OpenAccount(new("alice", "coin", 100));
            s.OpenAccount(new("bob", "coin", 100));
            s.DefineTrait(new("fast_burn", NeedModifiers: [new("food", DrainBps: 20_000)]));
            s.SetTraits(new("alice", ["fast_burn"]));
            s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));
            s.EnrollActor(new("bob", "hub", Threshold: 20, Importance: 10));
            s.RecordSocial(new("t-a", 0, "alice", "talk", Value: "on"));
            s.RecordSocial(new("t-b", 0, "bob", "talk", Value: "on"));
            s.RecordSocial(new("help-ba", 0, "bob", "help", Other: "alice"));
            s.SetCooperation(new("alice", "food", 1, 100, 0, 20, 0, 20, 1));
            s.SetCooperation(new("bob", "food", 1, 100, 0, 20, 0, 20, 1));

            long batch = 0;
            AdvanceExact(s, 3, ref batch);
            var aliceCoop = s.ReadCooperation(new("alice"));
            var aliceMind = s.ReadAutonomy(new("alice")).Actor!;
            Require(aliceCoop.Last != null && aliceMind.Choice?.TraitIds == null,
                $"Expected Cooperation WouldTryOrganize+TryOrganize to agree using evalActor.Levels (25), got last={aliceCoop.Last}, choice={aliceMind.Choice}.");
        }

        // 4. DeltaFeed IncludePrivate: false must hide private traits on remove, exclusion, and clear; Reject null traitId (Finding 4).
        {
            string pubSlot = Path.Combine(root, "reg-df-pub.sim");
            string privSlot = Path.Combine(root, "reg-df-priv.sim");
            var mfPub = Manifest("reg-df", ["behavior"]);
            using var sPub = EngineSession.Connect(mfPub, pubSlot);
            using var sPriv = EngineSession.Connect(mfPub, privSlot);
            sPub.BeginDeltaFeed(new(128, IncludePrivate: false));
            sPriv.BeginDeltaFeed(new(128, IncludePrivate: true));

            foreach (var s in new[] { sPub, sPriv })
            {
                s.BindActor(new("a", "a", "person"));
                s.DefineTrait(new("priv_t", Public: false));
                s.DefineTrait(new("pub_t", Public: true));
                s.DefineTraitExclusion(new("priv_t", "pub_t"));
                s.SetTraits(new("a", ["priv_t"]));
                s.SetTraits(new("a", []));
                s.RemoveTrait(new("priv_t"));
            }
            Reject<ArgumentException>(() => sPub.RemoveTrait(new(null!)));

            var pubDeltas = sPub.PollDeltas(new(0, 128)).Entries;
            Require(!pubDeltas.Any(e => e.SubjectId == "priv_t" || e.ReferenceId == "priv_t"),
                $"Public DeltaFeed leaked priv_t: {string.Join(", ", pubDeltas.Select(x => $"{x.Kind}:{x.SubjectId}/{x.ReferenceId}"))}.");
            Require(!pubDeltas.Any(e => e.Kind == "setTraits"),
                "Public DeltaFeed leaked setTraits transition involving private trait (assign or clear).");

            var privDeltas = sPriv.PollDeltas(new(0, 128)).Entries;
            Require(privDeltas.Any(e => e.Kind == "defineTrait" && e.SubjectId == "priv_t") &&
                    privDeltas.Any(e => e.Kind == "defineTraitExclusion" && e.SubjectId == "priv_t") &&
                    privDeltas.Count(e => e.Kind == "setTraits") == 2 &&
                    privDeltas.Any(e => e.Kind == "removeTrait" && e.SubjectId == "priv_t"),
                "Private DeltaFeed missed expected trait audit events.");
        }

        // 5. Parked behavior + live traits across Configure (skills/network) & SetTraits/DrawTraits guards (Finding 5).
        {
            string slot = Path.Combine(root, "reg-parked-beh.sim");
            var mfAll = new HostManifest(1, "reg-parked-beh",
                ["actorIds", "witnesses", "habitat", "actions", "opportunities", "actionOutcomes", "accountIds", "openingBalances"],
                ["identity", "behavior", "skills", "social", "economy", "commerce", "network"]);
            var mfParked = new HostManifest(1, "reg-parked-beh",
                ["actorIds", "witnesses", "accountIds", "openingBalances"],
                ["identity", "skills", "social", "economy", "commerce", "network"]);
            var mfNoSkillsNet = new HostManifest(1, "reg-parked-beh",
                ["actorIds", "witnesses", "accountIds", "openingBalances"],
                ["identity", "social", "economy", "commerce"]);

            using (var s = EngineSession.Connect(mfAll, slot))
            {
                s.DefineNeed(new("food", 100, 1, 5));
                s.DefineResource(new("bread", 50));
                s.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 20)]));
                s.SupplyTarget(new("bakery", "bread", 20, 1));
                s.SetupAutonomy(new([new("alpha", ["beta"], ["bakery"]), new("beta", ["alpha"], [])], Execution: "host"));
                s.BindActor(new("hk-a", "a", "person", Capabilities: ["witness"]));
                s.BindActor(new("hk-b", "b", "person", Capabilities: ["witness"]));
                s.AddNeed(new("a", "food", 99));
                s.AddNeed(new("b", "food", 99));
                s.DefineTrait(new("metab", NeedModifiers: [new("food", DrainBps: 15_000, WeightBps: 40_000)]));
                s.DefineTrait(new("plain_pub", Public: true));
                s.SetTraits(new("a", ["metab"]));
                s.EnrollActor(new("a", "alpha", Threshold: 50, Importance: 100));
                s.EnrollActor(new("b", "alpha", Threshold: 50, Importance: 10));
                long batch = 0;
                AdvanceExact(s, 3, ref batch);

                s.SetStartingSkill(new("sk-a", 3, "a", "smith", 20, "host"));
                s.DefineSettlement(new("def-alpha", 3, "alpha"));
                s.DefineSettlement(new("def-beta", 3, "beta"));
                s.DefineRoute(new("def-road", 3, "road", "alpha", "beta", 5, 4));
                s.ReportNeedDelta(new("reg-parked-beh", "nd-1", "a", "food", 1, 3, "host", "nudge"));
                Require(s.RetireActor(new("reg-parked-beh", "ret-b", "b", 1, 0, 3, "done")), "Retire b failed.");

                // Park behavior (identity+traits stay live, image.Traits becomes null, image.Skills + image.Network + image.Behavior non-null!).
                s.Configure(mfParked);

                // Toggling skills & network off and back on while behavior is parked must use live traits instead of throwing InvalidDataException!
                s.Configure(mfNoSkillsNet);
                s.Configure(mfParked);

                // Mutating traits on actor with parked behavior history must refuse; idempotent replay stays allowed; retired parked actor refused!
                Reject<InvalidOperationException>(() => s.SetTraits(new("a", [])), "parked behavior");
                Reject<InvalidOperationException>(() => s.DrawTraits(new("a", 1, 0, 0)), "parked behavior");
                Require(!s.SetTraits(new("a", ["metab"])).Applied, "Idempotent SetTraits replay on parked behavior actor failed.");
                Reject<ArgumentException>(() => s.SetTraits(new("b", ["plain_pub"])), "retired");
                Reject<ArgumentException>(() => s.DrawTraits(new("b", 2, 1, 2)), "retired");

                // New actor without parked behavior history can still receive traits cleanly, and unparking behavior preserves all state.
                s.BindActor(new("hk-c", "c", "person"));
                Require(s.SetTraits(new("c", ["plain_pub"])).Applied, "Fresh actor trait assignment while behavior parked failed.");
                s.Configure(mfAll);
                Require(s.TraitStatus(new("a")).Actors[0].TraitIds.SequenceEqual(["metab"]), "Unparking lost a's metab trait.");
            }
        }

        // 6. Trait-only InspectActor and bulk InclinationStatus visibility + neutral cancellation (Finding 6).
        {
            string slot = Path.Combine(root, "reg-inc-vis.sim");
            var mf = Manifest("reg-inc-vis", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            foreach (string id in new[] { "a", "b", "c", "bob" })
                s.BindActor(new(id, id, "person"));
            s.DefineTrait(new("fam_pref", FamilyModifiers: [new("craft", 18_000)]));
            s.DefineTrait(new("neut_a", FamilyModifiers: [new("craft", 12_000)]));
            s.DefineTrait(new("neut_b", FamilyModifiers: [new("craft", 8_000)]));
            s.SetTraits(new("a", ["fam_pref"]));
            s.SetTraits(new("c", ["neut_a", "neut_b"])); // 10000 + 2000 - 2000 == 10000 (neutral)

            var worldBulk = s.InclinationStatus();
            Require(worldBulk.Actors.Length == 1 && worldBulk.Actors[0].ActorId == "a" &&
                worldBulk.Actors[0].Factors!.Preferences.Single(p => p.Family == "craft").CombinedBps == 18_000,
                $"Expected only 'a' with 18000 bps in world bulk InclinationStatus, got {worldBulk.Actors.Length}.");

            var selfBulk = s.InclinationStatus(new(ListenerId: "a"));
            Require(selfBulk.Actors.Length == 1 && selfBulk.Actors[0].ActorId == "a",
                "Expected self bulk InclinationStatus(ListenerId: a) to include a.");
            Require(s.InclinationStatus(new(ListenerId: "bob")).Actors.Length == 0 &&
                    s.InclinationStatus(new("a", ListenerId: "bob")).Actors.Single() is { Perspective: "observer", Inclinations.Length: 0, FamilyExperience.Length: 0, Factors: null },
                "External observer must not see trait-only InclinationStatus data.");

            Require(s.InspectActor(new("a", "actor", ObserverId: "a")).Epistemic.Inclinations!.Factors!.Preferences
                .Single(p => p.Family == "craft").CombinedBps == 18_000,
                "InspectActor self view missing trait-only inclination preference.");
            Require(s.InspectActor(new("a", "actor", ObserverId: "bob")).Epistemic.Inclinations == null,
                "InspectActor external observer leaked trait-only inclination.");
        }

        // 7a. Deliberation 25_000 family preference clamp (beats capped 19_999 opponent) (Finding 7).
        {
            string slot = Path.Combine(root, "reg-delib-25k.sim");
            var mf = Manifest("reg-delib-25k", ["behavior", "deliberation"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineNeed(new("rest", 100, 0, 1));
            s.DefineResource(new("bread", 50));
            s.DefineResource(new("canvas", 50));
            // missing = 25 on both: paint (+14 -> 625-121=504, -1=503); cook (+11 -> 625-196=429, -1=428).
            // art has exp 15_000 * 13_333 = 19_999 -> paint score = 503 * 19_999 / 10_000 = 1005.
            // kitchen trait 25_000 -> 428 * 25_000 / 10_000 = 1070 > 1005 (whereas old 20_000 clamp -> 856 < 1005!).
            s.DefineAction(new("cook", 1, "bread", 1, 1, [new("food", 11)]) { Family = "kitchen" });
            s.DefineAction(new("paint", 1, "canvas", 1, 1, [new("rest", 14)]) { Family = "art" });
            s.SupplyTarget(new("kitchen", "bread", 20, 1));
            s.SupplyTarget(new("studio", "canvas", 20, 1));
            s.SetupAutonomy(new([new("hub", [], ["kitchen", "studio"])], Execution: "host") { AttributeCauses = true });
            s.BindActor(new("alice", "alice", "person"));
            s.AddNeed(new("alice", "food", 75));
            s.AddNeed(new("alice", "rest", 75));
            s.DefineTrait(new("kitchen_25k", FamilyModifiers: [new("kitchen", 25_000)]));
            s.SetTraits(new("alice", ["kitchen_25k"]));
            s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));
            s.SetInclination(new("alice", "art", 100, 1, 0, "host"));
            s.RecordFamilyExperience(new("exp-art-1", "alice", "art", 0, true, "memory"));
            Require(s.SetAmbition(new("alice", "food", 1, 20, Importance: 1, Depth: 3)
            {
                Rivals = [new Objective("rest", 20, Importance: 1)]
            }), "SetAmbition failed.");
            long batch = 0;
            AdvanceExact(s, 1, ref batch);
            var aView = s.ReadAutonomy(new("alice")).Actor!;
            Require(aView.Step?.ActionId == "cook" && aView.Choice?.TraitIds?.SequenceEqual(["kitchen_25k"]) == true,
                $"Expected Deliberation 25_000 clamp to select cook with kitchen_25k attribution, got step={aView.Step}, choice={aView.Choice}.");
        }

        // 7b. walkRef distinguishes same-site sustainedSeek targets on walk:seek counterfactuals (Finding 7).
        {
            string slot = Path.Combine(root, "reg-walkref.sim");
            var mf = Manifest("reg-walkref", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 10));
            s.DefineNeed(new("rest", 100, 0, 10));
            s.DefineNeed(new("calm", 100, 0, 8));
            s.DefineResource(new("bread", 50));
            s.DefineResource(new("slot", 20));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 80)]));
            s.SupplyTarget(new("bakery", "bread", 20, 1));
            s.SupplyTarget(new("spaBed", "slot", 10, 1));
            s.SetupAutonomy(new([new("hub", ["spa"], []), new("spa", ["hub"], ["bakery", "spaBed"])], Execution: "host")
            {
                AttributeCauses = true
            });
            s.BindActor(new("alice", "alice", "person"));
            s.AddNeed(new("alice", "food", 20));
            s.AddNeed(new("alice", "rest", 95));
            s.AddNeed(new("alice", "calm", 95));
            s.DefineTrait(new("calm_boost", NeedModifiers: [new("calm", WeightBps: 40_000)]));
            s.SetTraits(new("alice", ["calm_boost"]));
            s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));

            // Walk to spa at tick 0->1, eat at tick 1->2, walk home to hub at tick 2->3 so alice knows spa while standing at hub.
            long batch = 0;
            AdvanceExact(s, 1, ref batch);
            var walkToSpa = s.ReadAutonomy(new("alice")).Actor!.Step!;
            Require(walkToSpa.Purpose == "explore" && walkToSpa.Destination == "spa",
                $"Expected alice to explore spa at tick 1, got {walkToSpa}.");
            Require(s.RespondAutonomy(new("alice", walkToSpa.Token, true)).Kind != "failed", "walkToSpa failed.");

            AdvanceExact(s, 2, ref batch);
            var eatStep = s.ReadAutonomy(new("alice")).Actor!.Step!;
            Require(eatStep.ActionId == "eat", $"Expected alice to eat at spa at tick 2, got {eatStep}.");
            Require(s.RespondAutonomy(new("alice", eatStep.Token, true)).Kind != "failed", "eat completion failed.");

            AdvanceExact(s, 3, ref batch);
            var walkHome = s.ReadAutonomy(new("alice")).Actor!.Step!;
            Require(walkHome.Purpose == "return" && walkHome.Destination == "hub",
                $"Expected alice to return to hub at tick 3, got {walkHome}.");
            Require(s.RespondAutonomy(new("alice", walkHome.Token, true)).Kind != "failed", "walkHome failed.");

            s.DefineSustainedActivity(new("sa_low", 1, "spa", IntervalTicks: 1, MinDuration: 1, MaxDuration: 10,
                [new("rest", 10)], TargetId: "spaBed", CheckInterval: 1, StopThreshold: 90));
            s.DefineSustainedActivity(new("sa_high", 1, "spa", IntervalTicks: 1, MinDuration: 1, MaxDuration: 10,
                [new("calm", 10)], TargetId: "spaBed", CheckInterval: 1, StopThreshold: 90));
            s.ReportNeedDelta(new("reg-walkref", "nd-rest", "alice", "rest", -55, 3, "host", "nudge"));
            s.ReportNeedDelta(new("reg-walkref", "nd-calm", "alice", "calm", -55, 3, "host", "nudge"));
            AdvanceExact(s, 3, ref batch);

            var alice = s.ReadAutonomy(new("alice")).Actor!;
            Require(alice.Step?.Purpose == "seek" && alice.Step.Destination == "spa" &&
                alice.Choice?.Reason == "sustainedSeek" && alice.Choice.GoalId == "sa_high",
                $"Expected sustainedSeek walk to sa_high at spa, got step={alice.Step}, choice={alice.Choice}.");
            Require(alice.Choice!.TraitIds?.SequenceEqual(["calm_boost"]) == true &&
                alice.Step!.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "calm_boost") == true,
                $"Expected walkRef fallback to attribute calm_boost when sustainedSeek goalId changed at same site, got choice={alice.Choice}, attr={alice.Step?.Attribution}.");
        }

        // R2-1. Drain-rate trait drives food to 0 at tick=1 while counterfactual sees stale actors[id] > 0 alongside rest == 0 -> no KeyNotFoundException in WorthTheWait.
        {
            string slot = Path.Combine(root, "reg-r2-options-evalactor.sim");
            var mf = Manifest("reg-r2-options-evalactor", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 2, 10));
            s.DefineNeed(new("rest", 100, 1, 5));
            s.DefineResource(new("bell", 10));
            s.DefineResource(new("bread", 50));
            s.DefineResource(new("slot", 20));
            s.DefineAction(new("ring", 1, "bell", 1, 1, [new("food", 50)]));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 30)]));
            s.DefineAction(new("nap", 1, "slot", 1, 1, [new("rest", 30)]));
            s.SupplyTarget(new("bell-1", "bell", 5, 1));
            s.SupplyTarget(new("bakery", "bread", 20, 1));
            s.SupplyTarget(new("cot", "slot", 10, 1));
            s.SetupAutonomy(new([new("hub", [], ["bell-1", "bakery", "cot"])], Execution: "host")
            {
                AttributeCauses = true
            });
            s.BindActor(new("a", "a", "person"));
            s.AddNeed(new("a", "food", 3));
            s.AddNeed(new("a", "rest", 1));
            s.DefineTrait(new("fast_burn", NeedModifiers: [new("food", DrainBps: 20_000)]));
            s.SetTraits(new("a", ["fast_burn"]));
            s.EnrollActor(new("a", "hub", Threshold: 1, Importance: 10));
            Require(s.SetCommitment(new("a", "meal-prom", "guild", 1, "ring", 3, 5, 80, "bell-1")),
                "SetCommitment failed.");

            long batch = 0;
            AdvanceExact(s, 1, ref batch);
            var aView = s.ReadAutonomy(new("a")).Actor!;
            Require(aView.Step != null, $"Expected valid step at tick 1 without KeyNotFoundException, got {aView}.");
        }

        // R2-2. Deposited order + NeedDrainBps trait + lunch commitment exercises KeepsFrom(..., initialLevels: actor.Levels).
        {
            string slot = Path.Combine(root, "reg-r2-deposit-keepsfrom.sim");
            var mf = Manifest("reg-r2-deposit-keepsfrom", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("energy", 100, 10, 1));
            s.DefineNeed(new("food", 100, 1, 1));
            s.DefineResource(new("bell", 10));
            s.DefineAction(new("ring", 1, "bell", 1, 1, [new("food", 60)]));
            s.SupplyTarget(new("bell-1", "bell", 5, 1));
            s.SetupAutonomy(new([new("hub", ["mill"], ["bell-1"]), new("mill", ["hub"], [])], Execution: "host")
            {
                AttributeCauses = true
            });
            s.DefineProcedure(new("cook", 1, [new("bake", "raw", "done", 1, Effects: [new("energy", -30)])]));
            s.BindActor(new("a", "a", "worker", Capabilities: ["witness"]));
            s.AddNeed(new("a", "energy", 75));
            s.AddNeed(new("a", "food", 2));
            s.DefineTrait(new("fast_burn", NeedModifiers: [new("energy", DrainBps: 20_000)]));
            s.SetTraits(new("a", ["fast_burn"]));
            s.EnrollActor(new("a", "hub", Threshold: 1, Importance: 10));
            s.ReportFacility(new("a", "hub", "ops", 1, 0, true, true, []));
            s.OpenOrder(new("ord-dep", "a", "sub-dep", 1, "raw", "cook", 1, "done", "hub", "ops", 40, Importance: 50));
            Require(s.DepositOrder(new("ord-dep", "a", "sub-dep", 1, "raw", "hub", "ops", 0, 1, 0, 2, 1)),
                "DepositOrder failed.");
            Require(s.SetCommitment(new("a", "lunch", "guild", 1, "ring", 5, 7, 95, "bell-1")),
                "SetCommitment lunch failed.");

            long batch = 0;
            AdvanceExact(s, 2, ref batch);
            Require(s.ReportPickup(new("ord-dep", "a", "sub-dep", 1, "raw", "hub", "ops", 0, 1, 1, 2, 1, "ready")),
                "ReportPickup failed.");
            AdvanceExact(s, 2, ref batch);
            var aView = s.ReadAutonomy(new("a")).Actor!;
            Require(aView.Choice?.TraitIds == null,
                $"Expected KeepsFrom with evalActor.Levels (35) to match NoTraits without false TraitIds, got choice={aView.Choice}, step={aView.Step}.");
        }

        // R2-3. Remote discretionary walk includes ActionId/TargetId in choiceKey so family trait flipping remote selfMaintenance emits attribution.
        {
            string slot = Path.Combine(root, "reg-r2-disc-walk.sim");
            var mf = Manifest("reg-r2-disc-walk", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 10));
            s.DefineNeed(new("rest", 100, 0, 5));
            s.DefineResource(new("bread", 50));
            s.DefineResource(new("bench", 20));
            s.DefineResource(new("mat", 20));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 80)]));
            s.DefineAction(new("sit", 1, "bench", 1, 1, [new("rest", 25)]) { Discretionary = true, Family = "park" });
            s.DefineAction(new("stretch", 1, "mat", 1, 1, [new("rest", 24)]) { Discretionary = true, Family = "studio" });
            s.SupplyTarget(new("bakery", "bread", 20, 1));
            s.SupplyTarget(new("bench-1", "bench", 10, 1));
            s.SupplyTarget(new("mat-1", "mat", 10, 1));
            s.SetupAutonomy(new([new("hub", ["spa"], []), new("spa", ["hub"], ["bakery", "bench-1", "mat-1"])], Execution: "host")
            {
                AttributeCauses = true
            });
            s.BindActor(new("alice", "alice", "person"));
            s.AddNeed(new("alice", "food", 20));
            s.AddNeed(new("alice", "rest", 100));
            s.DefineTrait(new("studio_lover", FamilyModifiers: [new("studio", 25_000)]));
            s.SetTraits(new("alice", ["studio_lover"]));
            s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));

            // Visit spa to eat at tick 1->2, then return home to hub at tick 2->3 so alice knows spa's discretionary targets while standing at hub.
            long batch = 0;
            AdvanceExact(s, 1, ref batch);
            Require(s.RespondAutonomy(new("alice", s.ReadAutonomy(new("alice")).Actor!.Step!.Token, true)).Kind != "failed", "walk spa failed.");
            AdvanceExact(s, 2, ref batch);
            Require(s.RespondAutonomy(new("alice", s.ReadAutonomy(new("alice")).Actor!.Step!.Token, true)).Kind != "failed", "eat failed.");
            AdvanceExact(s, 3, ref batch);
            Require(s.RespondAutonomy(new("alice", s.ReadAutonomy(new("alice")).Actor!.Step!.Token, true)).Kind != "failed", "walk home failed.");

            s.ReportNeedDelta(new("reg-r2-disc-walk", "nd-rest", "alice", "rest", -20, 3, "host", "tired"));
            s.SetDiscretionaryPolicy(new("alice", 1, new(Enabled: true, Cooldown: 1, DwellTicks: 1, SocialWeight: 0,
                GatheringWeight: 0, SelfMaintenanceWeight: 120)));
            AdvanceExact(s, 3, ref batch);
            var alice = s.ReadAutonomy(new("alice")).Actor!;
            Require(alice.Step?.Purpose == "discretionary" && alice.Step.Destination == "spa" &&
                alice.Choice?.TraitIds?.SequenceEqual(["studio_lover"]) == true &&
                alice.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "studio_lover") == true,
                $"Expected remote discretionary walk to attribute studio_lover via ActionId/TargetId in choiceKey, got step={alice.Step}, choice={alice.Choice}.");
        }

        // R2-4. Multi-step art deliberation plan ignores unrelated workshop trait and cancelling art modifiers (keeps 20_000 inclination clamp).
        {
            (string? ActionId, string[]? TraitIds) RunClamp(string worldName, bool withNoiseTraits)
            {
                string slot = Path.Combine(root, worldName + ".sim");
                var mf = Manifest(worldName, ["behavior", "deliberation"], ["habitat", "actions"]);
                using var s = EngineSession.Connect(mf, slot);
                s.DefineNeed(new("food", 100, 0, 1));
                s.DefineNeed(new("rest", 100, 0, 1));
                s.DefineResource(new("brush", 20));
                s.DefineResource(new("stove", 20));
                s.DefineAction(new("paint", 1, "brush", 1, 1, [new("rest", 7)]) { Family = "art" });
                s.DefineAction(new("cook", 1, "stove", 1, 1, [new("food", 18)]) { Family = "kitchen" });
                s.SupplyTarget(new("easel", "brush", 10, 1));
                s.SupplyTarget(new("hearth", "stove", 10, 1));
                s.SetupAutonomy(new([new("hub", [], ["easel", "hearth"])], Execution: "host")
                {
                    AttributeCauses = true
                });
                s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]));
                s.AddNeed(new("alice", "food", 70));
                s.AddNeed(new("alice", "rest", 70));
                if (withNoiseTraits)
                {
                    s.DefineTrait(new("workshop_boost", FamilyModifiers: [new("workshop", 25_000)]));
                    s.DefineTrait(new("art_up", FamilyModifiers: [new("art", 15_000)]));
                    s.DefineTrait(new("art_down", FamilyModifiers: [new("art", 5_000)]));
                    s.SetTraits(new("alice", ["art_down", "art_up", "workshop_boost"]));
                }
                s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));
                s.SetInclination(new("alice", "art", 100, 1, 0, "host"));
                s.RecordFamilyExperience(new("exp-art-1", "alice", "art", 0, true, "memory"));
                Require(s.SetAmbition(new("alice", "food", 1, 20, Importance: 1, Depth: 3)
                {
                    Rivals = [new Objective("rest", 20, Importance: 1)]
                }), "SetAmbition failed.");
                long batch = 0;
                AdvanceExact(s, 1, ref batch);
                var aView = s.ReadAutonomy(new("alice")).Actor!;
                return (aView.Step?.ActionId, aView.Choice?.TraitIds);
            }

            var clean = RunClamp("reg-r2-clamp-clean", false);
            var noise = RunClamp("reg-r2-clamp-noise", true);
            Require(clean.ActionId == "cook" && noise.ActionId == "cook" && noise.TraitIds == null,
                $"Unrelated workshop trait or cancelling art traits altered art deliberation clamp or misattributed: clean={clean}, noise={noise}.");
        }

        // R3-1. Deposited unclaimed shortage claimed regardless of traits falls through identically in dryRun (Claimed) so fallback need choice is attributed.
        {
            string slot = Path.Combine(root, "reg-r3-dep-claimed.sim");
            var mf = Manifest("reg-r3-dep-claimed", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 2));
            s.DefineNeed(new("rest", 100, 0, 1));
            s.DefineResource(new("bread", 50));
            s.DefineResource(new("slot", 20));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 20)]));
            s.DefineAction(new("nap", 1, "slot", 1, 1, [new("rest", 20)]));
            s.SupplyTarget(new("bakery", "bread", 20, 1));
            s.SupplyTarget(new("cot", "slot", 20, 1));
            s.SetupAutonomy(new([new("hub", [], ["bakery", "cot"])], Execution: "host")
            {
                AttributeCauses = true
            });
            s.DefineProcedure(new("craftWork", 1, [new("bake", "raw", "done", 1)]));
            s.BindActor(new("b", "b", "worker", Capabilities: ["witness"]));
            s.BindActor(new("b2", "b2", "worker", Capabilities: ["witness"]));
            s.AddNeed(new("b", "food", 95));
            s.AddNeed(new("b", "rest", 95));
            s.AddNeed(new("b2", "food", 50));
            s.AddNeed(new("b2", "rest", 50));
            s.DefineTrait(new("rest_boost", NeedModifiers: [new("rest", WeightBps: 25_000)]));
            s.SetTraits(new("b2", ["rest_boost"]));
            s.EnrollActor(new("b", "hub", Threshold: 20, Importance: 10));
            s.EnrollActor(new("b2", "hub", Threshold: 80, Importance: 10));
            s.ReportFacility(new("b", "hub", "ops", 1, 0, true, true, []));
            s.ReportFacility(new("b2", "hub", "ops", 1, 0, true, true, []));

            s.PostShortageOrder(new("t-dep", "o-dep", "sub-dep", 1, "raw", "craftWork", 1, "done", "hub", "ops", 50, Importance: 90));
            Require(s.ClaimShortageOrder(new("t-dep", "b", "ops", 1, 0)), "b claim failed.");
            Require(s.DepositOrder(new("o-dep", "b", "sub-dep", 1, "raw", "hub", "ops", 0, 1, 0, 5, 1)), "b deposit failed.");
            Require(s.ReleaseShortageOrder(new("t-dep", "b", "ops", 2, 0, "handoff", SiteId: "hub", DepositRevision: 1)),
                "b release deposited failed.");
            Require(s.RetireActor(new("reg-r3-dep-claimed", "ret-b", "b", 1, 0, 0, "done")), "b retire failed.");

            long batch = 0;
            AdvanceExact(s, 0, ref batch);
            var b2 = s.ReadAutonomy(new("b2")).Actor!;
            Require(b2.Step?.ActionId == "nap" &&
                b2.Choice?.TraitIds?.SequenceEqual(["rest_boost"]) == true &&
                b2.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "rest_boost") == true,
                $"Expected Claimed dryRun to match live fallthrough to nap with rest_boost attribution, got step={b2.Step}, choice={b2.Choice}.");
        }

        // R3-2. Trait-flipped shelter step includes "trait" cause in Step.Attribution.
        {
            string slot = Path.Combine(root, "reg-r3-shelter-attr.sim");
            var mf = Manifest("reg-r3-shelter-attr", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineResource(new("bread", 50));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 10)]));
            s.SupplyTarget(new("bakery", "bread", 20, 1));
            s.SetupAutonomy(new([new("hub", ["refuge"], ["bakery"]), new("refuge", ["hub"], []) { Sheltered = true }], Execution: "host")
            {
                AttributeCauses = true
            });
            s.BindActor(new("a", "a", "person"));
            s.AddNeed(new("a", "food", 60));
            s.DefineTrait(new("low_drive", NeedModifiers: [new("food", WeightBps: 2_500)]));
            s.SetTraits(new("a", ["low_drive"]));
            s.EnrollActor(new("a", "hub", Threshold: 80, Importance: 10));
            Require(s.ReportHazard(new("storm", "site", 2, "storm", 0, 100, 1, "watch", ["hub"])), "ReportHazard failed.");

            long batch = 0;
            AdvanceExact(s, 0, ref batch);
            var a = s.ReadAutonomy(new("a")).Actor!;
            Require(a.Step?.Purpose == "shelter" && a.Step.Destination == "refuge" &&
                a.Choice?.TraitIds?.SequenceEqual(["low_drive"]) == true &&
                a.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "low_drive") == true,
                $"Expected trait-flipped shelter step to carry Choice.TraitIds and Step.Attribution trait cause, got step={a.Step}, choice={a.Choice}.");
        }

        // R3-3. Hazard-detour NextHop in walk AutonomyChoiceKey distinguishes shorter hazardous hop vs safe detour to same destination.
        // With food Weight=2, even baseline Wins=0..2 yields 10_200..15_300 > detour danger (9_000) and <= shortHaz danger (16_000),
        // so dryRun takes detourA while bold (4x, >= 40_800) takes shortHaz; only NextHop differs in AutonomyChoiceKey.
        {
            string slot = Path.Combine(root, "reg-r3-walk-nexthop.sim");
            var mf = Manifest("reg-r3-walk-nexthop", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 2));
            s.DefineNeed(new("rest", 100, 0, 1));
            s.DefineResource(new("bread", 50));
            s.DefineResource(new("slot", 20));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 30)]));
            s.DefineAction(new("nap", 1, "slot", 1, 1, [new("rest", 30)]));
            s.SupplyTarget(new("bakery", "bread", 50, 1));
            s.SupplyTarget(new("cot", "slot", 20, 1));
            s.SetupAutonomy(new([
                new("hub", ["detourA", "shortHaz"], []),
                new("shortHaz", ["hub", "goal"], []),
                new("detourA", ["hub", "detourB"], []),
                new("detourB", ["detourA", "goal"], ["cot"]),
                new("goal", ["shortHaz", "detourB"], ["bakery"])
            ], Execution: "host")
            {
                AttributeCauses = true
            });
            s.BindActor(new("alice", "alice", "person"));
            s.AddNeed(new("alice", "food", 35));
            s.AddNeed(new("alice", "rest", 35));
            s.DefineTrait(new("bold", NeedModifiers: [new("food", WeightBps: 40_000)]));
            s.SetTraits(new("alice", ["bold"]));
            s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));

            long batch = 0;
            bool ateAtGoal = false;
            bool closedDetour = false;
            for (int t = 1; t <= 15; t++)
            {
                AdvanceExact(s, t, ref batch);
                var cur = s.ReadAutonomy(new("alice")).Actor!;
                if (cur.Step is { } step)
                {
                    var res = s.RespondAutonomy(new("alice", step.Token, true));
                    Require(res.Kind != "failed", $"Step at tick {t} failed: {step}.");
                    if (step.ActionId == "eat" && cur.Place == "goal")
                    {
                        ateAtGoal = true;
                        if (!closedDetour)
                        {
                            Require(s.SetPassage(new("goal", "detourB", false, 1)), "Close goal->detourB failed.");
                            closedDetour = true;
                        }
                    }
                    cur = s.ReadAutonomy(new("alice")).Actor!;
                }
                if (ateAtGoal && !closedDetour && cur.Place == "goal")
                {
                    Require(s.SetPassage(new("goal", "detourB", false, 1)), "Close goal->detourB failed.");
                    closedDetour = true;
                }
                if (ateAtGoal && cur.Place == "hub" && cur.Step == null) break;
            }

            var discovered = s.ReadAutonomy(new("alice")).Actor!;
            Require(discovered.Place == "hub" && discovered.Step == null,
                $"Expected alice back idle at hub after eating, got place={discovered.Place}, step={discovered.Step}.");
            Require(discovered.Sightings.Length == 5 &&
                discovered.Sightings.FirstOrDefault(sg => sg.SiteId == "shortHaz")?.Exits.Contains("goal") == true,
                $"Expected alice to know all 5 diamond sites including shortHaz->goal, got sightings={string.Join(",", discovered.Sightings.Select(sg => sg.SiteId))}.");

            long curTick = s.ReadAutonomy(new()).Tick;
            int curFood = s.ReadBehavior(new(ActorId: "alice")).Levels!.Single(l => l.NeedId == "food").Level;
            s.ReportNeedDelta(new("reg-r3-walk-nexthop", "drop-food", "alice", "food", -curFood, curTick, "host", "starving"));
            Require(s.ReportHazard(new("haz-sh", "site", 80, "storm", curTick, 100, 1, "watch", ["shortHaz"])), "ReportHazard shortHaz failed.");
            Require(s.ReportHazard(new("haz-detour", "site", 45, "storm", curTick, 100, 1, "watch", ["detourA", "detourB"])), "ReportHazard detour failed.");

            AdvanceExact(s, curTick, ref batch);
            var alice = s.ReadAutonomy(new("alice")).Actor!;
            Require(alice.Step?.Purpose == "seek" && alice.Step.Destination == "shortHaz" &&
                alice.Choice?.Tick == curTick &&
                alice.Choice.TraitIds?.SequenceEqual(["bold"]) == true &&
                alice.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "bold") == true,
                $"Expected NextHop in walk AutonomyChoiceKey to attribute bold on hazard shortcut, got step={alice.Step}, choice={alice.Choice}.");
        }

        // R4-1. walkRef in walk AutonomyChoiceKey uses mind.Choice reason/goalId before carried order key (sustainedSeek vs order at same site).
        {
            string slot = Path.Combine(root, "reg-r4-walkref-order.sim");
            var mf = Manifest("reg-r4-walkref-order", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineNeed(new("rest", 100, 0, 1));
            s.DefineResource(new("bread", 50));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
            s.SupplyTarget(new("bakery", "bread", 50, 1));
            s.SetupAutonomy(new([
                new("hub", ["mill"], []),
                new("mill", ["hub"], ["bakery"])
            ], Execution: "host")
            {
                AttributeCauses = true
            });
            s.BindActor(new("w", "w", "worker", Capabilities: ["witness"]));
            s.AddNeed(new("w", "food", 30));
            s.AddNeed(new("w", "rest", 95));
            s.EnrollActor(new("w", "hub", Threshold: 60, Importance: 10));

            long batch = 0;
            bool ate = false;
            for (int t = 1; t <= 10; t++)
            {
                AdvanceExact(s, t, ref batch);
                var cur = s.ReadAutonomy(new("w")).Actor!;
                if (cur.Step is { } step)
                {
                    Require(s.RespondAutonomy(new("w", step.Token, true)).Kind != "failed", $"Discovery step {t} failed.");
                    if (step.ActionId == "eat") ate = true;
                    cur = s.ReadAutonomy(new("w")).Actor!;
                }
                if (ate && cur.Place == "hub" && cur.Step == null) break;
            }
            var ready = s.ReadAutonomy(new("w")).Actor!;
            Require(ready.Place == "hub" && ready.Step == null && ready.Sightings.Any(sg => sg.SiteId == "mill"),
                $"Setup discovery failed: place={ready.Place}, step={ready.Step}");

            long curTick = s.ReadAutonomy(new()).Tick;
            s.DefineProcedure(new("craft", 1, [new("sew", "raw", "done", 1)]));
            s.ReportFacility(new("w", "mill", "ops", 1, curTick, true, true, []));
            Require(s.OpenOrder(new("ord-1", "w", "sub-1", 1, "raw", "craft", 1, "done", "mill", "ops", curTick + 100, Importance: 40)), "OpenOrder failed.");
            s.DefineSustainedActivity(new("camp_nap", 1, "mill", 1, 1, 10, [new("rest", 10)], Importance: 50) { Family = "camp" });
            s.DefineTrait(new("camper", FamilyModifiers: [new("camp", 25_000)]));
            s.SetTraits(new("w", ["camper"]));

            int curRest = s.ReadBehavior(new(ActorId: "w")).Levels!.Single(l => l.NeedId == "rest").Level;
            s.ReportNeedDelta(new("reg-r4-walkref-order", "drop-rest", "w", "rest", 45 - curRest, curTick, "host", "tired"));

            AdvanceExact(s, curTick, ref batch);
            var w = s.ReadAutonomy(new("w")).Actor!;
            Require(w.Step?.Purpose == "seek" && w.Step.Destination == "mill" &&
                w.Choice?.Reason == "sustainedSeek" && w.Choice.GoalId == "camp_nap" &&
                w.Choice.TraitIds?.SequenceEqual(["camper"]) == true &&
                w.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "camper") == true,
                $"Expected sustainedSeek to distinguish walkRef from carried order key and attribute camper, got step={w.Step}, choice={w.Choice}.");
        }

        // R4-2. Cooperation WouldTryOrganize matches TryOrganize preconditions (< 3 peers falls through to explore with trait attribution).
        {
            string slot = Path.Combine(root, "reg-r4-coop-fallback.sim");
            var mf = Manifest("reg-r4-coop-fallback",
                ["behavior", "economy", "social", "institutions", "cooperation"],
                ["witnesses", "habitat", "actions", "accountIds", "openingBalances"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 2));
            s.DefineNeed(new("rest", 100, 0, 1));
            s.DefineResource(new("bread", 50));
            s.DefineResource(new("slot", 20));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 20)]));
            s.DefineAction(new("nap", 1, "slot", 1, 1, [new("rest", 20)]));
            s.SetupAutonomy(new([
                new("hub", ["west"], []),
                new("west", ["hub"], [])
            ], Execution: "sim")
            {
                AttributeCauses = true
            });
            Require(s.SetPassage(new("hub", "west", false, 1)), "Close hub->west at tick 0 failed.");
            s.BindActor(new("hk-alice", "alice", "resident", Capabilities: ["witness"]));
            s.BindActor(new("hk-bob", "bob", "resident", Capabilities: ["witness"]));
            s.AddNeed(new("alice", "food", 30));
            s.AddNeed(new("alice", "rest", 30));
            s.AddNeed(new("bob", "food", 95));
            s.AddNeed(new("bob", "rest", 95));
            s.OpenAccount(new("alice", "coin", 100));
            s.OpenAccount(new("bob", "coin", 100));
            s.DefineTrait(new("rest_boost", NeedModifiers: [new("rest", WeightBps: 25_000)]));
            s.SetTraits(new("alice", ["rest_boost"]));
            s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));
            s.EnrollActor(new("bob", "hub", Threshold: 20, Importance: 10));
            s.RecordSocial(new("t-a", 0, "alice", "talk", Value: "on"));
            s.RecordSocial(new("t-b", 0, "bob", "talk", Value: "on"));
            s.RecordSocial(new("help-ba", 0, "bob", "help", Other: "alice"));
            s.SetCooperation(new("alice", "food", 1, 100, 0, 20, 0, 20, 1));
            s.SetCooperation(new("bob", "food", 1, 100, 0, 20, 0, 20, 1));

            long batch = 0;
            AdvanceExact(s, 0, ref batch);
            Require(s.SetPassage(new("hub", "west", true, 2)), "Open hub->west at tick 1 failed.");
            AdvanceExact(s, 1, ref batch);
            var coopLast = s.ReadCooperation(new("alice")).Last;
            var alice = s.ReadAutonomy(new("alice")).Actor!;
            Require(coopLast?.Reason == "contact" &&
                alice.Step?.Purpose == "explore" && alice.Step.Destination == "west" &&
                alice.Choice?.GoalId == "rest" &&
                alice.Choice.TraitIds?.SequenceEqual(["rest_boost"]) == true &&
                alice.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "rest_boost") == true,
                $"Expected <3-peer TryOrganize failure fallback to attribute rest_boost on explore, got coop={coopLast}, step={alice.Step}, choice={alice.Choice}.");
        }

        // R4-3. shelter AutonomyChoiceKey includes TargetSiteId so choosing refugeB over refugeA behind shared first hop attributes trait.
        {
            string slot = Path.Combine(root, "reg-r4-shelter-target.sim");
            var mf = Manifest("reg-r4-shelter-target", ["behavior"], ["habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineResource(new("bread", 50));
            s.DefineResource(new("marker", 10));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 10)]));
            s.DefineAction(new("look", 1, "marker", 1, 1, [new("food", 1)]));
            s.SupplyTarget(new("bakery", "bread", 50, 1));
            s.SetupAutonomy(new([
                new("hub", ["bridge"], []),
                new("bridge", ["hub", "refugeA", "refugeB"], []),
                new("refugeA", ["bridge"], []) { Sheltered = true },
                new("refugeB", ["bridge", "workshop"], []) { Sheltered = true },
                new("workshop", ["refugeB"], ["bakery"])
            ], Execution: "host")
            {
                AttributeCauses = true
            });
            s.BindActor(new("alice", "alice", "person"));
            s.AddNeed(new("alice", "food", 90));
            s.DefineTrait(new("duty_boost", NeedModifiers: [new("food", WeightBps: 40_000)]));
            s.SetTraits(new("alice", ["duty_boost"]));
            s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));

            long batch = 0;
            long t = 0;
            foreach (string site in new[] { "refugeA", "workshop" })
            {
                long startT = t;
                Require(s.SetCommitment(new("alice", $"see-{site}", "guild", 1, "look", startT, startT + 40, 100, $"see-{site}")), $"Commit see-{site} failed.");
                Require(s.ReportDirection(new("alice", $"see-{site}", 1, 1, startT, startT + 40, site, $"see-{site}", "guild", "observed")), $"Lead see-{site} failed.");
                for (int guard = 0; guard < 10 && !s.ReadAutonomy(new("alice")).Actor!.Sightings.Any(sg => sg.SiteId == site); guard++)
                {
                    AdvanceExact(s, ++t, ref batch);
                    if (s.ReadAutonomy(new("alice")).Actor!.Step is { } st)
                        Require(s.RespondAutonomy(new("alice", st.Token, true)).Kind != "failed", $"Discover {site} step failed.");
                }
                Require(s.SetCommitment(new("alice", $"see-{site}", "guild", 2, "look", startT, startT + 40, 100, $"see-{site}", Active: false)), $"Clear see-{site} failed.");
            }
            for (int guard = 0; guard < 10 && s.ReadAutonomy(new("alice")).Actor is not { Place: "hub", Step: null }; guard++)
            {
                AdvanceExact(s, ++t, ref batch);
                if (s.ReadAutonomy(new("alice")).Actor!.Step is { } st)
                    Require(s.RespondAutonomy(new("alice", st.Token, true)).Kind != "failed", "Return hub failed.");
            }
            var ready = s.ReadAutonomy(new("alice")).Actor!;
            Require(ready.Place == "hub" && ready.Step == null && ready.Sightings.Length == 5,
                $"Expected all 5 sites discovered and idle at hub, got place={ready.Place}, step={ready.Step}, sights={ready.Sightings.Length}.");

            long curTick = s.ReadAutonomy(new()).Tick;
            int curFood = s.ReadBehavior(new(ActorId: "alice")).Levels!.Single(l => l.NeedId == "food").Level;
            if (curFood != 90)
                s.ReportNeedDelta(new("reg-r4-shelter-target", "set-food", "alice", "food", 90 - curFood, curTick, "host", "reset"));
            Require(s.ReportHazard(new("haz-hub", "global", 2, "storm", curTick, 100, 1, "watch")), "ReportHazard global storm failed.");
            Require(s.SetCommitment(new("alice", "duty", "guild", 1, "eat", curTick + 4, curTick + 5, 2, "bakery")), "Commit duty failed.");

            AdvanceExact(s, curTick, ref batch);
            var alice = s.ReadAutonomy(new("alice")).Actor!;
            Require(alice.Step?.Purpose == "shelter" && alice.Step.Destination == "bridge" &&
                alice.Shelter?.TargetSiteId == "refugeB" &&
                alice.Choice?.TraitIds?.SequenceEqual(["duty_boost"]) == true &&
                alice.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "duty_boost") == true,
                $"Expected shelter AutonomyChoiceKey to include TargetSiteId (refugeB vs refugeA behind bridge) and attribute duty_boost, got step={alice.Step}, shelter={alice.Shelter}, choice={alice.Choice}.");
        }

        // R5-1. Cancelling family traits in single-trait counterfactual (manual & autonomy).
        {
            // Manual ChooseAction
            {
                string slot = Path.Combine(root, "reg-r5-1-manual.sim");
                var mf = Manifest("reg-r5-1-manual", ["behavior"], ["opportunities", "actionOutcomes"]);
                using var s = EngineSession.Connect(mf, slot);
                s.BindActor(new("a", "a", "person"));
                s.DefineNeed(new("food", 100, 0, 1));
                s.DefineNeed(new("rest", 100, 0, 1));
                s.DefineResource(new("meal_res", 20));
                s.DefineResource(new("snack_res", 20));
                s.DefineResource(new("bed_res", 20));
                s.DefineAction(new("eat", 1, "meal_res", 1, 1, [new("food", 20)]) { Family = "kitchen" });
                s.DefineAction(new("snack", 1, "snack_res", 1, 1, [new("food", 22)]));
                s.DefineAction(new("nap", 1, "bed_res", 1, 1, [new("rest", 30)]));
                s.SupplyTarget(new("bakery", "meal_res", 10, 1));
                s.SupplyTarget(new("pantry", "snack_res", 10, 1));
                s.SupplyTarget(new("inn", "bed_res", 10, 1));
                s.AddNeed(new("a", "food", 60));
                s.AddNeed(new("a", "rest", 60));
                s.DefineTrait(new("t1", NeedModifiers: [new("food", WeightBps: 40_000)], FamilyModifiers: [new("kitchen", 15_000)]));
                s.DefineTrait(new("t2", FamilyModifiers: [new("kitchen", 5_000)]));
                s.SetTraits(new("a", ["t1", "t2"]));

                var dec = s.ChooseAction(new("a", 1, 0, [new("bakery"), new("pantry"), new("inn")]));
                Require(dec.Intent?.ActionId == "snack" && dec.TraitIds?.SequenceEqual(["t1", "t2"]) == true,
                    $"Expected manual Choice snack with both t1 and t2 attributed despite 15000+5000=10000 cancellation, got {dec}.");
            }

            // Autonomous mode
            {
                string slot = Path.Combine(root, "reg-r5-1-auto.sim");
                var mf = Manifest("reg-r5-1-auto", ["behavior"], ["actorIds", "habitat", "actions"]);
                using var s = EngineSession.Connect(mf, slot);
                s.DefineNeed(new("food", 100, 0, 1));
                s.DefineNeed(new("rest", 100, 0, 1));
                s.DefineResource(new("meal_res", 20));
                s.DefineResource(new("snack_res", 20));
                s.DefineResource(new("bed_res", 20));
                s.DefineAction(new("eat", 1, "meal_res", 1, 1, [new("food", 20)]) { Family = "kitchen" });
                s.DefineAction(new("snack", 1, "snack_res", 1, 1, [new("food", 22)]));
                s.DefineAction(new("nap", 1, "bed_res", 1, 1, [new("rest", 30)]));
                s.SupplyTarget(new("bakery", "meal_res", 10, 1));
                s.SupplyTarget(new("pantry", "snack_res", 10, 1));
                s.SupplyTarget(new("inn", "bed_res", 10, 1));
                s.SetupAutonomy(new([new("hub", [], ["bakery", "pantry", "inn"])], Execution: "host")
                {
                    AttributeCauses = true
                });
                s.BindActor(new("a", "a", "person"));
                s.AddNeed(new("a", "food", 60));
                s.AddNeed(new("a", "rest", 60));
                s.DefineTrait(new("t1", NeedModifiers: [new("food", WeightBps: 40_000)], FamilyModifiers: [new("kitchen", 15_000)]));
                s.DefineTrait(new("t2", FamilyModifiers: [new("kitchen", 5_000)]));
                s.SetTraits(new("a", ["t1", "t2"]));
                s.EnrollActor(new("a", "hub", Threshold: 90, Importance: 10));

                long batch = 0;
                AdvanceExact(s, 0, ref batch);
                var a = s.ReadAutonomy(new("a")).Actor!;
                Require(a.Step?.ActionId == "snack" &&
                    a.Choice?.TraitIds?.SequenceEqual(["t1", "t2"]) == true &&
                    a.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "t1") == true &&
                    a.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "t2") == true,
                    $"Expected autonomy snack with t1 and t2 attributed despite 15000+5000=10000 cancellation, got step={a.Step}, choice={a.Choice}.");
            }
        }

        // R5-2. walkRef distinguishes Discretionary 4D AllowExplore from "return" home even when both walk to home.
        {
            string slot = Path.Combine(root, "reg-r5-2-allow-explore.sim");
            var mf = Manifest("reg-r5-2-allow-explore", ["behavior"], ["actorIds", "habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineNeed(new("stamina", 100, 5, 1));
            s.DefineResource(new("bell", 10));
            s.DefineResource(new("track", 10));
            s.DefineAction(new("ring", 1, "bell", 1, 1, [new("food", 80)]));
            s.DefineAction(new("sprint", 1, "track", 1, 1, [new("stamina", -80), new("food", 1)]));
            s.SupplyTarget(new("t_out", "bell", 5, 1));
            s.SupplyTarget(new("t_home", "track", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["outpost"], ["t_home"]),
                new("outpost", ["home"], ["t_out"])
            ], Execution: "host", Retention: 2)
            {
                AttributeCauses = true
            });
            Require(s.ReviseHabitat(new(1, "connect", "outpost", "home", Cost: 2)), "Cost connect outpost->home failed.");
            s.BindActor(new("alice", "alice", "person"));
            s.AddNeed(new("alice", "food", 20));
            s.AddNeed(new("alice", "stamina", 100));
            s.DefineTrait(new("fast_drain", NeedModifiers: [new("stamina", DrainBps: 20_000)]));
            s.EnrollActor(new("alice", "home", Threshold: 50, Importance: 10));

            // Move to outpost and fulfill food there so home (tick 0) expires at tick 2 (Retention=2).
            long batch = 0;
            AdvanceExact(s, 1, ref batch);
            Require(s.RespondAutonomy(new("alice", s.ReadAutonomy(new("alice")).Actor!.Step!.Token, true)).Kind != "failed", "Walk to outpost failed.");
            AdvanceExact(s, 2, ref batch);
            Require(s.RespondAutonomy(new("alice", s.ReadAutonomy(new("alice")).Actor!.Step!.Token, true)).Kind != "failed", "Ring at outpost failed.");

            long curTick = s.ReadAutonomy(new()).Tick;
            int curStamina = s.ReadBehavior(new(ActorId: "alice")).Levels!.Single(l => l.NeedId == "stamina").Level;
            if (curStamina != 100)
                s.ReportNeedDelta(new("reg-r5-2-allow-explore", "nd-stam", "alice", "stamina", 100 - curStamina, curTick, "host", "rested"));

            Require(s.SetCommitment(new("alice", "g1", "guild", 1, "sprint", curTick + 3, curTick + 5, 100, "t_home")), "SetCommitment g1 failed.");
            Require(s.ReportDirection(new("alice", "g1", 1, 1, curTick, curTick + 10, "home", "t_home", "guild", "reported")), "ReportDirection g1 failed.");
            s.SetDiscretionaryPolicy(new("alice", 1, new(Enabled: true, Cooldown: 0, DwellTicks: 1, SocialWeight: 0,
                GatheringWeight: 0, SelfMaintenanceWeight: 0, AllowExplore: true)));
            s.SetTraits(new("alice", ["fast_drain"]));

            AdvanceExact(s, curTick, ref batch);
            var alice = s.ReadAutonomy(new("alice")).Actor!;
            Require(alice.Step?.Purpose == "return" && alice.Step.Destination == "home" &&
                alice.Choice?.Reason == "discretionary" && alice.Choice.GoalId == "explore" &&
                alice.Choice.TraitIds?.SequenceEqual(["fast_drain"]) == true &&
                alice.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "fast_drain") == true,
                $"Expected AllowExplore walk to home to be distinguished from plain return and attribute fast_drain, got step={alice.Step}, choice={alice.Choice}.");
        }

        // R5-3. "act" AutonomyChoiceKey includes plan.FollowUp so multi-step second-action flip attributes trait.
        {
            string slot = Path.Combine(root, "reg-r5-3-act-followup.sim");
            var mf = Manifest("reg-r5-3-act-followup", ["behavior"], ["actorIds", "habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("energy", 100, 0, 1));
            s.DefineNeed(new("food", 100, 0, 10));
            s.DefineNeed(new("warmth", 100, 0, 10));
            s.DefineResource(new("cot", 10));
            s.DefineResource(new("stove", 10));
            s.DefineResource(new("hearth", 10));
            s.DefineAction(new("rest_prep", 1, "cot", 1, 1, [new("energy", 20)]));
            s.DefineAction(new("cook_food", 1, "stove", 1, 1, [new("energy", -15), new("food", 32)]));
            s.DefineAction(new("light_fire", 1, "hearth", 1, 1, [new("energy", -15), new("warmth", 30)]));
            s.SupplyTarget(new("bed-1", "cot", 5, 1));
            s.SupplyTarget(new("stove-1", "stove", 5, 1));
            s.SupplyTarget(new("hearth-1", "hearth", 5, 1));
            s.SetupAutonomy(new([new("hub", [], ["bed-1", "stove-1", "hearth-1"])], Execution: "host")
            {
                AttributeCauses = true
            });
            s.BindActor(new("alice", "alice", "person"));
            s.AddNeed(new("alice", "energy", 10));
            s.AddNeed(new("alice", "food", 50));
            s.AddNeed(new("alice", "warmth", 50));
            s.DefineTrait(new("chilly", NeedModifiers: [new("warmth", WeightBps: 20_000)]));
            s.SetTraits(new("alice", ["chilly"]));
            s.EnrollActor(new("alice", "hub", Threshold: 95, Importance: 10));

            long batch = 0;
            AdvanceExact(s, 0, ref batch);
            var alice = s.ReadAutonomy(new("alice")).Actor!;
            Require(alice.Step?.ActionId == "rest_prep" && alice.Step.NextAction == "light_fire" &&
                alice.Choice?.TraitIds?.SequenceEqual(["chilly"]) == true &&
                alice.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "chilly") == true,
                $"Expected act FollowUp flip (light_fire vs cook_food) to attribute chilly, got step={alice.Step}, choice={alice.Choice}.");
        }

        // R5-4. "idle" AutonomyChoiceKey includes mind.Choice.GoalId when trait shifts which lead fails last.
        {
            string slot = Path.Combine(root, "reg-r5-4-idle-goalid.sim");
            var mf = Manifest("reg-r5-4-idle-goalid", ["behavior"], ["actorIds", "habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineNeed(new("stamina", 100, 5, 1));
            s.DefineResource(new("r_t1", 10));
            s.DefineResource(new("r_t2", 10));
            s.DefineAction(new("task1", 1, "r_t1", 1, 1, [new("stamina", -95), new("food", 1)]));
            s.DefineAction(new("task2", 1, "r_t2", 1, 1, [new("stamina", -80), new("food", 1)]));
            s.SupplyTarget(new("t_east", "r_t1", 5, 1));
            s.SupplyTarget(new("t_west", "r_t2", 5, 1));
            s.SetupAutonomy(new([
                new("hub", ["east", "west"], []),
                new("east", ["hub"], ["t_east"]),
                new("west", ["hub"], ["t_west"])
            ], Execution: "host"));
            s.BindActor(new("alice", "alice", "person"));
            s.AddNeed(new("alice", "food", 100));
            s.AddNeed(new("alice", "stamina", 100));
            s.DefineTrait(new("fast_drain", NeedModifiers: [new("stamina", DrainBps: 20_000)]));
            s.SetTraits(new("alice", ["fast_drain"]));
            s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));
            Require(s.SetCommitment(new("alice", "g1", "guild", 1, "task1", 3, 5, 1, "t_east")), "Commit g1 failed.");
            Require(s.SetCommitment(new("alice", "g2", "guild", 1, "task2", 3, 5, 1, "t_west")), "Commit g2 failed.");
            Require(s.ReportDirection(new("alice", "g1", 1, 1, 0, 10, "east", "t_east", "guild", "reported")), "Lead g1 failed.");
            Require(s.ReportDirection(new("alice", "g2", 1, 1, 0, 10, "west", "t_west", "guild", "reported")), "Lead g2 failed.");

            long batch = 0;
            AdvanceExact(s, 0, ref batch);
            var alice = s.ReadAutonomy(new("alice")).Actor!;
            Require(alice.Step == null &&
                alice.Choice?.Reason == "leadInfeasible" && alice.Choice.GoalId == "g2" &&
                alice.Choice.TraitIds?.SequenceEqual(["fast_drain"]) == true,
                $"Expected idle Choice GoalId shift g1->g2 to attribute fast_drain, got step={alice.Step}, choice={alice.Choice}.");
        }

        // R5-5. Autonomous shortage claim via trait while falling through to "act" preserves ClaimedShortageId in ChoiceKey.
        {
            string slot = Path.Combine(root, "reg-r5-5-shortage-act.sim");
            var mf = Manifest("reg-r5-5-shortage-act", ["behavior"], ["actorIds", "habitat", "actions"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("food", 100, 0, 1));
            s.DefineResource(new("meal", 50));
            s.DefineAction(new("eat", 1, "meal", 1, 1, [new("food", 10)]));
            s.SupplyTarget(new("pantry", "meal", 10, 1));
            s.SetupAutonomy(new([new("hub", [], ["pantry"])], Execution: "host")
            {
                AttributeCauses = true
            });
            s.DefineProcedure(new("smelt-proc", 1, [new("smelt", "ore", "bar", 1) { Family = "smithing" }]));
            s.BindActor(new("alice", "alice", "smith"));
            s.AddNeed(new("alice", "food", 90));
            s.DefineTrait(new("smith_love", FamilyModifiers: [new("smithing", 20_000)]));
            s.SetTraits(new("alice", ["smith_love"]));
            s.EnrollActor(new("alice", "hub", Threshold: 95, Importance: 10));
            Require(s.PostShortageOrder(new("tkt-1", "ord-1", "sub-1", 1, "ore", "smelt-proc", 1, "bar", "hub", "ops", 50, Importance: 1)),
                "PostShortageOrder tkt-1 failed.");

            long batch = 0;
            AdvanceExact(s, 0, ref batch);
            var alice = s.ReadAutonomy(new("alice")).Actor!;
            var ticket = s.ShortageStatus(new("tkt-1")).Tickets.Single();
            Require(alice.Step?.ActionId == "eat" &&
                ticket.Status == "claimed" && ticket.Claimant == "alice" &&
                alice.Choice?.TraitIds?.SequenceEqual(["smith_love"]) == true &&
                alice.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "smith_love") == true,
                $"Expected shortage claim during act fallthrough to attribute smith_love, got step={alice.Step}, ticket={ticket}, choice={alice.Choice}.");
        }

        // R6-P2. Preserve historical choice & attribution privacy when trait IDs are cleared, parked, saved, or overwritten.
        {
            // Part A: Manual ChooseAction (Decision.TraitIds), live + parked RemoveTrait refusal, then safe reuse after neutral decision.
            string manSlot = Path.Combine(root, "reg-r6-p2-manual.sim");
            var mfMan = Manifest("reg-r6-p2-manual", ["behavior"], ["opportunities", "actionOutcomes"]);
            var mfParkedMan = Manifest("reg-r6-p2-manual", [], ["actorIds"]);
            using (var s = EngineSession.Connect(mfMan, manSlot))
            {
                s.BindActor(new("alice", "alice", "person"));
                s.BindActor(new("bob", "bob", "person"));
                s.DefineNeed(new("food", 100, 0, 1));
                s.DefineNeed(new("rest", 100, 0, 2));
                s.DefineResource(new("bread", 50));
                s.DefineResource(new("bed", 50));
                s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 20)]));
                s.DefineAction(new("nap", 1, "bed", 1, 1, [new("rest", 20)]));
                s.SupplyTarget(new("bakery", "bread", 20, 1));
                s.SupplyTarget(new("inn", "bed", 20, 1));
                s.AddNeed(new("alice", "food", 70));
                s.AddNeed(new("alice", "rest", 75));
                s.DefineTrait(new("priv_man", Public: false, NeedModifiers: [new("food", WeightBps: 40_000)]));
                s.DefineTrait(new("other_t", Public: true));
                s.DefineTraitExclusion(new("priv_man", "other_t"));
                s.SetTraits(new("alice", ["priv_man"]));

                var dec1 = s.ChooseAction(new("alice", 1, 0, [new("bakery"), new("inn")]));
                Require(dec1.Intent?.ActionId == "eat" && dec1.TraitIds?.SequenceEqual(["priv_man"]) == true,
                    $"Expected eat with priv_man, got {dec1}.");
                Require(s.InspectActor(new("alice", "world", AsOfTick: 0)).Truth!.ChoiceTraits!.SequenceEqual(["priv_man"]),
                    "Expected world ChoiceTraits to include priv_man.");
                Require(s.InspectActor(new("alice", "actor", ObserverId: "alice", AsOfTick: 0)).Epistemic.ChoiceTraits!.SequenceEqual(["priv_man"]),
                    "Expected self ChoiceTraits to include priv_man.");
                Require(s.InspectActor(new("alice", "actor", ObserverId: "bob", AsOfTick: 0)).Epistemic.ChoiceTraits == null,
                    "External observer should not see priv_man.");

                s.SetTraits(new("alice", [], Tick: 0));
                Reject<InvalidOperationException>(() => s.RemoveTrait(new("priv_man")), "referenced in behavior history");
                Reject<ArgumentException>(() => s.DefineTrait(new("priv_man", Public: true)), "Conflicting definition");
                Require(s.TraitStatus().Exclusions.Any(x => x.TraitA == "other_t" && x.TraitB == "priv_man"),
                    "Refused RemoveTrait altered exclusions.");
                Require(s.InspectActor(new("alice", "actor", ObserverId: "bob", AsOfTick: 0)).Epistemic.ChoiceTraits == null,
                    "External observer leaked priv_man after clear.");

                // Park behavior module and confirm parked image reference still blocks RemoveTrait.
                s.Configure(mfParkedMan);
                Reject<InvalidOperationException>(() => s.RemoveTrait(new("priv_man")), "referenced in behavior history");
                s.Configure(mfMan);
                Require(s.InspectActor(new("alice", "actor", ObserverId: "bob", AsOfTick: 0)).Epistemic.ChoiceTraits == null,
                    "External observer leaked priv_man after unparking behavior.");

                // Settle dec1 (rest=75, food=90) and make a neutral choice -> clears Decision.TraitIds.
                var res1 = s.ResolveAction(new("alice", dec1.Intent!.IntentId, 1, true));
                Require(res1.State == "completed", $"Expected completed, got {res1}.");
                var dec2 = s.ChooseAction(new("alice", 2, 1, [new("bakery"), new("inn")]));
                Require(dec2.Intent?.ActionId == "nap" && dec2.TraitIds == null,
                    $"Expected neutral nap choice with null TraitIds, got {dec2}.");

                Require(s.RemoveTrait(new("priv_man")).Applied, "Expected unused priv_man to be removable once Decision.TraitIds cleared.");
                Require(!s.TraitStatus().Exclusions.Any(x => x.TraitA == "priv_man" || x.TraitB == "priv_man"),
                    "Expected exclusions referencing removed priv_man to be cleared.");
                Require(s.DefineTrait(new("priv_man", Public: true)).Applied,
                    "Expected clean re-definition once no behavior references remain.");
                Require(s.InspectActor(new("alice", "actor", ObserverId: "bob", AsOfTick: 0)).Epistemic.ChoiceTraits == null &&
                    s.InspectActor(new("alice", "actor", ObserverId: "bob", AsOfTick: 1)).Epistemic.ChoiceTraits == null &&
                    s.InspectActor(new("alice", "world", AsOfTick: 1)).Truth!.ChoiceTraits == null,
                    "Expected historical and current ChoiceTraits privacy to remain intact after clean re-definition.");
            }

            // Part B: Autonomous ChoiceReason.TraitIds & StepAttribution-only retention across CancelStep, Save/Reopen, and parked behavior.
            string autoSlot = Path.Combine(root, "reg-r6-p2-auto.sim");
            var mfAuto = Manifest("reg-r6-p2-auto", ["behavior"], ["actorIds", "habitat", "actions"]);
            var mfAutoParked = new HostManifest(1, "reg-r6-p2-auto", ["actorIds"], ["identity"]);
            using (var s = EngineSession.Connect(mfAuto, autoSlot))
            {
                s.DefineNeed(new("food", 100, 0, 1));
                s.DefineNeed(new("rest", 100, 0, 2));
                s.DefineResource(new("bread", 50));
                s.DefineResource(new("bed", 50));
                s.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 20)]) { Family = "kitchen" });
                s.DefineAction(new("nap", 1, "bed", 1, 2, [new("rest", 20)]));
                s.SupplyTarget(new("bakery", "bread", 20, 1));
                s.SupplyTarget(new("inn", "bed", 20, 1));
                s.SetupAutonomy(new([new("hub", [], ["bakery", "inn"])], Execution: "host")
                {
                    AttributeCauses = true
                });
                s.BindActor(new("alice", "alice", "person"));
                s.BindActor(new("bob", "bob", "person"));
                s.AddNeed(new("alice", "food", 70));
                s.AddNeed(new("alice", "rest", 75));
                s.DefineTrait(new("priv_auto", Public: false, FamilyModifiers: [new("kitchen", 25_000)]));
                s.SetTraits(new("alice", ["priv_auto"]));
                s.EnrollActor(new("alice", "hub", Threshold: 95, Importance: 10));

                long batch = 0;
                AdvanceExact(s, 0, ref batch);
                var a0 = s.ReadAutonomy(new("alice")).Actor!;
                Require(a0.Step?.ActionId == "eat" &&
                    a0.Choice?.TraitIds?.SequenceEqual(["priv_auto"]) == true &&
                    a0.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "priv_auto") == true,
                    $"Expected eat step with priv_auto choice+attribution, got step={a0.Step}, choice={a0.Choice}.");
                Require(s.InspectActor(new("alice", "actor", ObserverId: "bob", AsOfTick: 0)).Epistemic.ChoiceTraits == null,
                    "External observer should not see priv_auto.");

                // Cancel eat transiently and clear traits -> next choice picks neutral nap.
                s.CancelStep(new("alice", a0.Step!.Token, 0, "ev-c1", "switch-choice") { Disposition = "transient", RetryAfterTicks = 10 });
                s.SetTraits(new("alice", [], Tick: 0));
                Reject<InvalidOperationException>(() => s.RemoveTrait(new("priv_auto")), "referenced in behavior history");

                AdvanceExact(s, 0, ref batch);
                var aNap = s.ReadAutonomy(new("alice")).Actor!;
                Require(aNap.Step?.ActionId == "nap" && aNap.Choice?.TraitIds == null,
                    $"Expected neutral nap without TraitIds, got step={aNap.Step}, choice={aNap.Choice}.");

                // Advance to tick 2 and settle nap -> ChoiceReason.TraitIds, Decision.TraitIds, LastResult, and LastBatch all drop priv_auto;
                // only StepCancellations retains StepAttribution ("trait", "priv_auto")!
                AdvanceExact(s, 2, ref batch);
                var napDone = s.RespondAutonomy(new("alice", aNap.Step!.Token, true));
                Require(napDone.Kind == "completed", $"Expected nap completed, got {napDone}.");
                Reject<InvalidOperationException>(() => s.RemoveTrait(new("priv_auto")), "referenced in behavior history");
                s.Save();
            }

            using (var reopened = EngineSession.OpenVerified(mfAuto, autoSlot, HexSha(autoSlot)))
            {
                Reject<InvalidOperationException>(() => reopened.RemoveTrait(new("priv_auto")), "referenced in behavior history");
                reopened.Configure(mfAutoParked);
                reopened.Save();
            }

            using (var parkedOpen = EngineSession.OpenVerified(mfAutoParked, autoSlot, HexSha(autoSlot)))
            {
                Reject<InvalidOperationException>(() => parkedOpen.RemoveTrait(new("priv_auto")), "referenced in behavior history");
                parkedOpen.Configure(mfAuto);
                // Re-trigger neutral nap and cancel it so StepCancellations["alice"] is replaced with neutral step.
                parkedOpen.ReportNeedDelta(new("reg-r6-p2-auto", "drop-rest", "alice", "rest", -20, 2, "host", "tired"));
                long batch = parkedOpen.ReadAutonomy(new()).Batch;
                AdvanceExact(parkedOpen, 2, ref batch);
                var nap2 = parkedOpen.ReadAutonomy(new("alice")).Actor!;
                Require(nap2.Step?.ActionId == "nap" && nap2.Choice?.TraitIds == null,
                    $"Expected second neutral nap, got step={nap2.Step}, choice={nap2.Choice}.");
                parkedOpen.CancelStep(new("alice", nap2.Step!.Token, 2, "ev-c2", "replace-cancel"));
                // Wait: nap2's LastResult holds nap2 (no priv_auto), StepCancellations["alice"] now holds nap2 (no priv_auto), LastBatch held nap2.
                // Check clean removal succeeds once StepAttribution reference is overwritten.
                Require(parkedOpen.RemoveTrait(new("priv_auto")).Applied,
                    "Expected priv_auto to be removable once all Choice and StepAttribution references are replaced.");
                Require(parkedOpen.DefineTrait(new("priv_auto", Public: true)).Applied,
                    "Expected clean re-definition after all behavior references cleared.");
                Require(parkedOpen.InspectActor(new("alice", "actor", ObserverId: "bob", AsOfTick: 2)).Epistemic.ChoiceTraits == null,
                    "External observer should see null ChoiceTraits after neutral turn.");
            }

            // Part C: BatchState.OperationProgress.LastCheckpointEvent.Step retains StepAttribution after neutral CancelOperation,
            // across Save/OpenVerified, parked behavior, and tamper guards, then allows RemoveTrait once completed.
            string opSlot = Path.Combine(root, "reg-r6-p2-opprog.sim");
            var mfOp = Manifest("reg-r6-p2-opprog", ["behavior"], ["witnesses", "habitat", "actions"]);
            var mfOpParked = new HostManifest(1, "reg-r6-p2-opprog", ["actorIds", "witnesses"], ["identity"]);
            using (var s = EngineSession.Connect(mfOp, opSlot))
            {
                s.DefineNeed(new("food", 100, 0, 1));
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host")
                {
                    AttributeCauses = true
                });
                s.DefineProcedure(new("craftWork", 1, [new("shape", "raw", "done", 2, Capability: "craft") { Resumable = true, Family = "workshop" }]));
                s.DefineProcedure(new("haulWork", 1, [new("haul", "raw", "done", 2) { Family = "hauling" }]));
                s.BindActor(new("alice", "alice", "worker", Tags: ["craft"], Capabilities: ["witness"]));
                s.AddNeed(new("alice", "food", 95));
                s.DefineTrait(new("priv_op", Public: false, FamilyModifiers: [new("workshop", 25_000)]));
                s.SetTraits(new("alice", ["priv_op"]));
                s.EnrollActor(new("alice", "hub", Threshold: 50, Importance: 10));
                s.ReportFacility(new("alice", "hub", "ops", 1, 0, true, true, []));

                Require(s.PostShortageOrder(new("t-other", "o-other", "sub1", 1, "raw", "haulWork", 1, "done", "hub", "ops", 50, Importance: 60)),
                    "Expected unclaimed haul shortage.");
                Require(s.PostShortageOrder(new("t-work", "o-work", "sub2", 1, "raw", "craftWork", 1, "done", "hub", "ops", 50, Importance: 50)),
                    "Expected unclaimed craft shortage.");

                long batch = 0;
                AdvanceExact(s, 0, ref batch);
                var op0 = s.ReadAutonomy(new("alice")).Actor!;
                Require(op0.Step?.Purpose == "operate" && op0.Step.Work?.OrderId == "o-work" &&
                    op0.Step.DueTick == 2 &&
                    op0.Step.Attribution?.Causes.Any(c => c.Kind == "trait" && c.ReferenceId == "priv_op") == true,
                    $"Expected o-work operate step attributing priv_op, got step={op0.Step}, choice={op0.Choice}.");

                // Advance mid-operation to tick 1 and checkpoint with priv_op in LastCheckpointEvent.Step.
                AdvanceExact(s, 1, ref batch);
                long idRev = s.ResolveActor(new(ActorId: "alice"))!.Revision;
                var w0 = op0.Step!.Work!;
                var cpEv = s.CheckpointOperation(new("alice", "o-work", "sub2", "ops", w0.Assignment, idRev,
                    op0.Step.Token, "cp-op-1", 1, "hub", "ops", "craftWork", 1, "shape",
                    50, 1, "half", "pause"));
                Require(cpEv.Kind == "checkpointed" && cpEv.Step?.Token == op0.Step.Token,
                    $"Expected checkpointed event, got {cpEv}.");

                // Clear traits, continue to resume neutral step (no priv_op), and CancelOperation so b.Last/LastResult/LastBatch are neutral
                // while OperationProgress.LastCheckpointEvent.Step still cites priv_op.
                s.SetTraits(new("alice", [], Tick: 1));
                Require(s.ContinueOperation(new("alice", "o-work", "ops", w0.Assignment, "cp-op-1", "resume", 1)),
                    "ContinueOperation resume failed.");
                AdvanceExact(s, 1, ref batch);
                var resumed = s.ReadAutonomy(new("alice")).Actor!;
                Require(resumed.Step?.Purpose == "operate" && resumed.Step.Work?.CheckpointId == "cp-op-1" &&
                    resumed.Choice?.TraitIds == null &&
                    !resumed.Step.Attribution!.Causes.Any(c => c.Kind == "trait"),
                    $"Expected resumed neutral operate step without trait attribution, got step={resumed.Step}, choice={resumed.Choice}.");

                var cancelEv = s.CancelOperation(new("alice", resumed.Step!.Token, "o-work", "ops", w0.Assignment, idRev, 1,
                    "cancel-op-neutral", true, new("o-work", "sub2", 1, "half", "hub", "ops", Failure: "interrupted")));
                Require(cancelEv.Kind == "cancelled" &&
                    !cancelEv.Step!.Attribution!.Causes.Any(c => c.Kind == "trait"),
                    $"Expected neutral cancelled operation event, got {cancelEv}.");

                // Live RemoveTrait must be refused while OperationProgress.LastCheckpointEvent.Step retains priv_op.
                Reject<InvalidOperationException>(() => s.RemoveTrait(new("priv_op")), "referenced in behavior history");
                s.Save();
            }

            // Verify SaveEdits active-restore tamper check before parking, then reopen active behavior and park.
            SaveEdits.Refuse(mfOp, opSlot, "Unknown saved trait 'priv_op'.", doc => doc.AsObject().Remove("traits"));
            using (var reopenedOp = EngineSession.OpenVerified(mfOp, opSlot, HexSha(opSlot)))
            {
                Reject<InvalidOperationException>(() => reopenedOp.RemoveTrait(new("priv_op")), "referenced in behavior history");
                reopenedOp.Configure(mfOpParked);
                reopenedOp.Save();
            }
            SaveEdits.Refuse(mfOpParked, opSlot, "Unknown saved trait 'priv_op'.", doc => doc.AsObject().Remove("traits"));

            // Reopen parked behavior -> still refused; unpark and finish step so OperationProgress clears, then RemoveTrait succeeds.
            using (var parkedOp = EngineSession.OpenVerified(mfOpParked, opSlot, HexSha(opSlot)))
            {
                Reject<InvalidOperationException>(() => parkedOp.RemoveTrait(new("priv_op")), "referenced in behavior history");
                parkedOp.Configure(mfOp);
                parkedOp.ReportFacility(new("alice", "hub", "ops", 2, 1, true, true, []));
                long batch = parkedOp.ReadAutonomy(new()).Batch;
                AdvanceExact(parkedOp, 2, ref batch);
                var opFinal = parkedOp.ReadAutonomy(new("alice")).Actor!;
                Require(opFinal.Waiting && opFinal.Step?.Purpose == "operate" && opFinal.Step.Work?.CheckpointId == "cp-op-1",
                    $"Expected resumed operate awaiting completion at tick 2, got {opFinal.Step}.");
                var opDone = parkedOp.RespondAutonomy(new("alice", opFinal.Step!.Token, true)
                {
                    Work = new("o-work", "sub2", 1, "done", "hub", "ops", Witness: "alice")
                });
                Require(opDone.Kind == "processed" && parkedOp.OrderStatus(new("o-work")).OperationProgress == null,
                    $"Expected completed operation clearing OperationProgress, got {opDone}, status={parkedOp.OrderStatus(new("o-work"))}.");
                Require(parkedOp.RemoveTrait(new("priv_op")).Applied,
                    "Expected priv_op to be removable once OperationProgress cleared.");
            }
        }
    }

    public static void Check(string directory)
    {
        CheckCounterfactualChoicesAndAttribution(directory);
        CheckFractionalDecayTenThousandTickParity(directory);
        CheckMidLifeTraitLeavesPastIntact(directory);
        CheckDeterministicDrawBacktrackingAndRefusals(directory);
        CheckExternalObserverByteParity(directory);
        CheckPersistenceFoldingForksAndTamper(directory);
        CheckChallengerRegressions(directory);
        Console.WriteLine("PASS Traits (#436 Part 1a): counterfactual Choice/StepAttribution, 10k fractional decay, midlife immutability, 10k draw+backtracking, external observer byte parity, br1/br2/forks/parked, tamper guards, and Challenger regressions.");
    }
}
