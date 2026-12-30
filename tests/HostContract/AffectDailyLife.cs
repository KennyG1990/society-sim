#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class AffectDailyLifeContract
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
        CompactionPolicy? compaction = null,
        bool includeAffect = true)
    {
        string[] enable = includeAffect
            ? ["identity", "affect", .. (extraModules ?? [])]
            : ["identity", .. (extraModules ?? [])];
        string[] provides = ["actorIds", .. (extraProvides ?? [])];
        return new(1, world, provides, enable)
        { Judgment = "exact",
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

    private static void AssertAdditiveReasons(ActorAffectView v)
    {
        Require(v.BaselineMorale != null && v.TargetMorale != null && v.UncappedTargetMorale != null && v.Reasons != null,
            $"Daily mood view missing target breakdown for {v.ActorId}.");
        int sum = v.BaselineMorale!.Value + v.Reasons!.Sum(r => r.Contribution);
        Require(sum == v.UncappedTargetMorale!.Value,
            $"Additive reasons mismatch for {v.ActorId}: {sum} != {v.UncappedTargetMorale}.");
        int expectedTarget = Math.Clamp(v.UncappedTargetMorale.Value, 0, 100);
        Require(v.TargetMorale!.Value == expectedTarget,
            $"Clamped target mismatch for {v.ActorId}: {v.TargetMorale} != {expectedTarget}.");
    }

    private static void CheckLegacyZeroDiffParity(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slotOff = Path.Combine(root, $"legacy-off-{tag}.sim");
            string slotOn = Path.Combine(root, $"legacy-on-{tag}.sim");

            void RunWorld(string slot, bool withAffect)
            {
                var mf = Manifest($"legacy-parity-{tag}", ["memory", "social", "behavior", "deliberation"],
                    ["witnesses", "opportunities", "actionOutcomes"], enc,
                    enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null,
                    includeAffect: withAffect);
                using var s = EngineSession.Connect(mf, slot);
                s.BindActor(new("a1", "a1", "person", Capabilities: ["witness"]));
                s.BindActor(new("a2", "a2", "person", Capabilities: ["witness"]));
                s.DefineNeed(new("rest", 100, 1));
                s.DefineResource(new("bed", 10));
                s.DefineAction(new("sleep", 1, "bed", 1, 1, [new("rest", 25)]));
                s.AddNeed(new("a1", "rest", 50));
                s.SupplyTarget(new("bed-1", "bed", 4, 1));
                s.Observe(new("obs-1", 0, "Cold rain in yard.", ["a1"], Site: "yard", Kind: "hardship"));
                if (withAffect)
                {
                    s.RecordAffect(new("af-1", 0, "a1", "hardship", "obs-1", Site: "yard", Intensity: 2));
                }
                var pkt = s.PrepareDecision(new("a1", 0, ListenerId: "a1"));
                if (!withAffect)
                {
                    Require(pkt.Affect == null, "Disabled affect leaked into decision packet.");
                }
                else
                {
                    var st = s.AffectStatus(new("a1", 0)).Actors.Single();
                    Require(st.BaselineMorale == null && st.TargetMorale == null && st.Reasons == null && st.Stages == null,
                        "Legacy affect emitted daily fields without daily policy.");
                    string json = JsonSerializer.Serialize(st, EngineSession.Json);
                    Require(!json.Contains("baselineMorale", StringComparison.Ordinal) &&
                            !json.Contains("reasons", StringComparison.Ordinal),
                        "Legacy affect JSON included daily properties.");
                }
                s.Save();
            }

            RunWorld(slotOff, false);
            RunWorld(slotOn, true);
            byte[] offBytes = File.ReadAllBytes(slotOff);
            byte[] onBytes = File.ReadAllBytes(slotOn);
            Require(offBytes.Length > 0 && onBytes.Length > 0, "Checkpoints must exist.");
            // Verify unused daily section does not pollute checkpoints when setMoodPolicy/defineMoodCause were never called.
            string rawOn = Encoding.UTF8.GetString(onBytes);
            Require(!rawOn.Contains("\"daily\":", StringComparison.Ordinal) || enc == "br2",
                "Unused daily section leaked into plain checkpoint.");
        }

        // Exact parity between affect-off and affect-on (with zero mood policy / zero causes) on identical decision sequence:
        string sOff = Path.Combine(root, "nop-off.sim");
        string sOn = Path.Combine(root, "nop-on.sim");
        string RunBehaviorParity(string slot, bool withAffect)
        {
            var mf = Manifest("nop", ["behavior", "deliberation"], ["opportunities", "actionOutcomes"], includeAffect: withAffect);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("v1", "v1", "person"));
            s.DefineNeed(new("rest", 100, 1));
            s.DefineResource(new("bed", 5));
            s.DefineAction(new("rest", 1, "bed", 1, 1, [new("rest", 20)]));
            s.AddNeed(new("v1", "rest", 40));
            s.SupplyTarget(new("b1", "bed", 5, 1));
            var pkt = s.PrepareDecision(new("v1", 0));
            s.Save();
            return JsonSerializer.Serialize(pkt.LegalMoves, EngineSession.Json);
        }
        Require(RunBehaviorParity(sOff, false) == RunBehaviorParity(sOn, true),
            "Enabling affect without policy or events altered behavior scores.");
    }

    private static void CheckNoBedDropAndRecoveryWithAdditiveReasons(string root)
    {
        // Done-when #1: No bed drops morale across set days, recovers after getting a bed, reasons add up at every step.
        string slot = Path.Combine(root, "nobed-recovery.sim");
        var mf = Manifest("w-nobed", ["behavior"], ["opportunities", "actionOutcomes"]);
        using var s = EngineSession.Connect(mf, slot);
        s.SetupAutonomy(new([new("camp", [], [])], Execution: "host"));
        s.BindActor(new("villager", "villager", "person"));
        s.DefineNeed(new("rest", 100, 0));
        s.AddNeed(new("villager", "rest", 15)); // Critically tired while sleeping rough -> low rest rule triggers!
        s.EnrollActor(new("villager", "camp"));

        // 1 day = 24 ticks. FallPerWindow=10/day, RisePerWindow=10/day -> target 15 reached over 3.5 days, NOT in 1 day.
        s.DefineMoodCause(new("slept_outside", -20, 48, RepeatMode: "replace"));
        s.DefineMoodCause(new("warm_meal", +10, 24, RepeatMode: "replace"));
        s.SetMoodPolicy(new(
            Tick: 0,
            BaselineMorale: 50,
            RisePerWindow: 10,
            FallPerWindow: 10,
            SpeedWindowTicks: 24,
            NeedRules: [new("rest", 0, 25, -15, Code: "low_rest")]));

        s.RecordMoodCause(new("mc-out-0", 0, "villager", "slept_outside"));
        long batch = 0;

        // Day 1 (tick 24): drops gradually from 50 -> 40 (NOT all the way to target 15 on day 1).
        AdvanceExact(s, 24, ref batch);
        var adv1 = s.AdvanceMood(new(24));
        var a1 = adv1.Actors.Single();
        Require(a1.Morale == 40 && a1.TargetMorale == 15 && a1.UncappedTargetMorale == 15,
            $"Expected day-1 morale 40 -> target 15, got {a1.Morale} -> {a1.TargetMorale}.");
        AssertAdditiveReasons(s.AffectStatus(new("villager", 24)).Actors.Single());

        // Day 2 (tick 48): refresh slept_outside? Wait: mc-out-0 lasted 48 ticks (expires at 48!). Record again for day 2->4:
        s.RecordMoodCause(new("mc-out-2", 24, "villager", "slept_outside"));
        AdvanceExact(s, 48, ref batch);
        var adv2 = s.AdvanceMood(new(48));
        var a2 = adv2.Actors.Single();
        Require(a2.Morale == 30 && a2.TargetMorale == 15, $"Expected day-2 morale 30, got {a2.Morale}.");
        AssertAdditiveReasons(s.AffectStatus(new("villager", 48)).Actors.Single());

        // Day 3 (tick 72): morale 30 -> 20; mc-out-2 (24 + 48 = 72) expires at tick 72, leaving low_rest (-15 -> target 35).
        AdvanceExact(s, 72, ref batch);
        var a3 = s.AdvanceMood(new(72)).Actors.Single();
        Require(a3.Morale == 20 && a3.TargetMorale == 35, $"Expected day-3 morale 20 -> target 35, got {a3.Morale} -> {a3.TargetMorale}.");
        AssertAdditiveReasons(s.AffectStatus(new("villager", 72)).Actors.Single());

        // Villager gets a bed & warm meal at tick 72! Restore rest -> 90%, let slept_outside expire (at 72!).
        s.ReconcileNeedLevel(new("w-nobed", "villager", "rest", 90, 1, 72, "host", "got_bed"));
        s.RecordMoodCause(new("mc-meal", 72, "villager", "warm_meal"));
        var vAt72 = s.AffectStatus(new("villager", 72)).Actors.Single();
        Require(vAt72.TargetMorale == 60 && vAt72.Reasons!.Single().Code == "warm_meal",
            $"Expected meal reason target 60, got {vAt72.TargetMorale}.");
        AssertAdditiveReasons(vAt72);

        // Day 4 (tick 96): morale climbs 20 -> 30 while target is 60 until 96 then 50 after meal expires!
        AdvanceExact(s, 96, ref batch);
        var a4 = s.AdvanceMood(new(96)).Actors.Single();
        Require(a4.Morale == 30 && a4.TargetMorale == 50, $"Expected recovery morale 30 -> baseline 50, got {a4.Morale} -> {a4.TargetMorale}.");
        AssertAdditiveReasons(s.AffectStatus(new("villager", 96)).Actors.Single());

        // Day 6 (tick 144): recovers smoothly back to baseline 50.
        AdvanceExact(s, 144, ref batch);
        var a6 = s.AdvanceMood(new(144)).Actors.Single();
        Require(a6.Morale == 50 && a6.TargetMorale == 50 && a6.Reasons!.Length == 0,
            $"Expected full recovery morale 50 with no active reasons, got {a6.Morale}.");
        AssertAdditiveReasons(s.AffectStatus(new("villager", 144)).Actors.Single());

        // Extreme negative/positive reasons preserve exact uncapped sum while clamping target to 0..100.
        s.DefineMoodCause(new("severe_loss", -90, 10, RepeatMode: "replace"));
        s.DefineMoodCause(new("grand_feast", +90, 10, RepeatMode: "replace"));
        s.RecordMoodCause(new("mc-clamp-low", 144, "villager", "severe_loss"));
        var lowSnap = s.AffectStatus(new("villager", 144)).Actors.Single();
        Require(lowSnap.UncappedTargetMorale == -40 && lowSnap.TargetMorale == 0, $"Expected -40 -> 0 clamp, got {lowSnap.UncappedTargetMorale}->{lowSnap.TargetMorale}.");
        AssertAdditiveReasons(lowSnap);

        s.DefineMoodCause(new("extra_joy", +80, 10, RepeatMode: "replace"));
        s.RecordMoodCause(new("mc-clamp-hi1", 144, "villager", "grand_feast"));
        s.RecordMoodCause(new("mc-clamp-hi2", 144, "villager", "extra_joy"));
        var hiSnap = s.AffectStatus(new("villager", 144)).Actors.Single();
        Require(hiSnap.UncappedTargetMorale == 130 && hiSnap.TargetMorale == 100, $"Expected 130 -> 100 clamp, got {hiSnap.UncappedTargetMorale}->{hiSnap.TargetMorale}.");
        AssertAdditiveReasons(hiSnap);
    }

    private static void CheckThirtyDayNormalCareStability(string root)
    {
        // Done-when #2: 30 days (720 ticks) with normal care stay stable for 20 actors.
        string slot = Path.Combine(root, "thirty-days-20.sim");
        var mf = Manifest("w-30d", ["behavior"], ["opportunities", "actionOutcomes"]);
        using var s = EngineSession.Connect(mf, slot);
        s.SetupAutonomy(new([new("village", [], [])], Execution: "host"));
        s.DefineNeed(new("food", 100, 1));
        s.DefineNeed(new("rest", 100, 1));

        for (int i = 0; i < 20; i++)
        {
            string id = $"v-{i:D2}";
            s.BindActor(new(id, id, "person"));
            s.AddNeed(new(id, "food", 85));
            s.AddNeed(new(id, "rest", 85));
            s.EnrollActor(new(id, "village"));
        }

        s.DefineMoodCause(new("warm_meal", +10, 24, RepeatMode: "replace"));
        s.SetMoodPolicy(new(
            Tick: 0,
            BaselineMorale: 55,
            RisePerWindow: 4,
            FallPerWindow: 4,
            SpeedWindowTicks: 24,
            NeedRules:
            [
                new("food", 0, 30, -20, Code: "hungry"),
                new("rest", 0, 30, -20, Code: "exhausted")
            ],
            Stages:
            [
                new("break_down", 25, MinDurationTicks: 48, WarningAfterTicks: 24, ExitMorale: 40,
                    Options: [new("refuse_disliked_work"), new("leave_settlement")])
            ]));

        long batch = 0;
        long rev = 0;
        for (int day = 1; day <= 30; day++)
        {
            long dayTick = day * 24L;
            AdvanceExact(s, dayTick, ref batch);
            rev++;
            for (int i = 0; i < 20; i++)
            {
                string id = $"v-{i:D2}";
                s.ReconcileNeedLevel(new("w-30d", id, "food", 90, rev, dayTick, "host", "daily_meal"));
                s.ReconcileNeedLevel(new("w-30d", id, "rest", 90, rev, dayTick, "host", "daily_sleep"));
                s.RecordMoodCause(new($"meal-{day}-{i}", dayTick, id, "warm_meal"));
            }
            var adv = s.AdvanceMood(new(dayTick));
            Require(adv.ActorsEvaluated == 20 && adv.WarningsTriggered == 0 && adv.StagesEntered == 0,
                $"Normal care triggered unintended mood stage on day {day}.");
            foreach (var av in s.AffectStatus(new(AsOfTick: dayTick)).Actors)
            {
                AssertAdditiveReasons(av);
                Require(av.Morale is >= 55 and <= 65, $"Actor {av.ActorId} drifted out of stable band on day {day}: {av.Morale}.");
                Require(av.Stages!.Single().State == "inactive", $"Actor {av.ActorId} entered unexpected stage on day {day}.");
            }
        }
    }

    private static void CheckSparseVsDenseInvarianceAndRepeatModes(string root)
    {
        // Step-invariance across need thresholds, timed cause expirations, stage warnings & entries!
        static (ActorAffectView Status, DeltaEntry[] Deltas) RunTrajectory(string slot, int[] stepSchedule)
        {
            var mf = Manifest("w-step", ["behavior"], ["opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BeginDeltaFeed(new(256, Categories: ["affect"]));
            s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
            s.BindActor(new("a1", "a1", "person"));
            s.DefineNeed(new("rest", 100, 2)); // 90 -> 25% (val 25) happens around tick (90-25)/2 = 33!
            s.AddNeed(new("a1", "rest", 90));
            s.EnrollActor(new("a1", "hub"));

            s.DefineMoodCause(new("shock", -25, 45, RepeatMode: "replace"));
            s.DefineMoodCause(new("boost", +30, 30, RepeatMode: "stack", MaxStacks: 2, MaxTotalContribution: 50));
            s.SetMoodPolicy(new(
                Tick: 0,
                BaselineMorale: 50,
                RisePerWindow: 7,
                FallPerWindow: 9,
                SpeedWindowTicks: 10,
                NeedRules: [new("rest", 0, 25, -20, Code: "need_rest")],
                Stages:
                [
                    new("low_spirit", 35, MinDurationTicks: 12, WarningAfterTicks: 4, ExitMorale: 42,
                        Options: [new("rest_strike")])
                ]));

            s.RecordMoodCause(new("ev-shock", 0, "a1", "shock"));
            long batch = 0;
            long cursor = 0;
            foreach (int dt in stepSchedule)
            {
                cursor += dt;
                AdvanceExact(s, cursor, ref batch);
                if (cursor == 30)
                {
                    // Mid-run boost stack tested identically across both schedules that hit 30.
                    s.RecordMoodCause(new("ev-b1", 30, "a1", "boost"));
                }
                s.AdvanceMood(new(cursor));
            }
            var finalStatus = s.AffectStatus(new("a1", cursor)).Actors.Single();
            var deltas = s.PollDeltas(new(0, 256)).Entries;
            return (finalStatus, deltas);
        }

        // Dense hits every 1 tick; sparse jumps across 0->30->60->100 (hitting exact need threshold, expiry 45, stage warning & entry!)
        int[] dense = [.. Enumerable.Repeat(1, 100)];
        int[] sparse = [30, 70];
        var rDense = RunTrajectory(Path.Combine(root, "step-dense.sim"), dense);
        var rSparse = RunTrajectory(Path.Combine(root, "step-sparse.sim"), sparse);

        Require(JsonSerializer.Serialize(rDense.Status, EngineSession.Json) == JsonSerializer.Serialize(rSparse.Status, EngineSession.Json),
            $"Sparse vs dense daily mood state diverged!\nDense:  {JsonSerializer.Serialize(rDense.Status, EngineSession.Json)}\nSparse: {JsonSerializer.Serialize(rSparse.Status, EngineSession.Json)}");
        Require(rDense.Deltas.Length == rSparse.Deltas.Length && rDense.Deltas.Length >= 2,
            $"Sparse vs dense stage delta count diverged: {rDense.Deltas.Length} vs {rSparse.Deltas.Length}.");
        for (int i = 0; i < rDense.Deltas.Length; i++)
        {
            var d1 = rDense.Deltas[i] with { Cursor = 0 };
            var d2 = rSparse.Deltas[i] with { Cursor = 0 };
            Require(d1 == d2, $"Delta #{i} diverged between dense and sparse:\n{d1}\n{d2}");
        }

        // Test replace / extend / stack + MaxTotalContribution + MaxStacks + idempotency + validation caps!
        string repSlot = Path.Combine(root, "repeat-modes.sim");
        using var rs = EngineSession.Connect(Manifest("w-rep"), repSlot);
        rs.BindActor(new("p1", "p1", "person"));
        rs.DefineMoodCause(new("c_rep", -10, 10, RepeatMode: "replace"));
        rs.DefineMoodCause(new("c_ext", -10, 10, RepeatMode: "extend"));
        rs.DefineMoodCause(new("c_stk", +15, 20, RepeatMode: "stack", MaxStacks: 3, MaxTotalContribution: 35));
        rs.SetMoodPolicy(new(0, BaselineMorale: 50));

        // Idempotency: defineMoodCause identical -> false; different -> throw; reserve auto/ prefix rejected.
        Require(!rs.DefineMoodCause(new("c_rep", -10, 10, RepeatMode: "replace")), "Identical defineMoodCause must return false.");
        Reject<InvalidOperationException>(() => rs.DefineMoodCause(new("c_rep", -20, 10, RepeatMode: "replace")), "already defined");
        Reject<ArgumentException>(() => rs.DefineMoodCause(new("c_zero", 0, 10)), "non-zero");
        Reject<ArgumentException>(() => rs.DefineMoodCause(new("c_bad_ms", -5, 10, RepeatMode: "replace", MaxStacks: 2)), "maxStacks == 1");
        Reject<ArgumentException>(() => rs.SetMoodPolicy(new(0, NeedRules: [new("a", 0, 50, -5), new("a", 40, 80, -10)])), "Overlapping");

        Require(rs.RecordMoodCause(new("r1", 0, "p1", "c_rep")), "Record replace #1 failed.");
        Require(!rs.RecordMoodCause(new("r1", 0, "p1", "c_rep")), "Idempotent repeat must return false.");
        Reject<InvalidOperationException>(() => rs.RecordMoodCause(new("r1", 0, "p1", "c_ext")), "already identifies a different");

        rs.RecordMoodCause(new("r2", 0, "p1", "c_rep", Strength: -25, DurationTicks: 15)); // replace overwrites to -25 until 15
        rs.RecordMoodCause(new("e1", 0, "p1", "c_ext")); // until 10
        rs.RecordMoodCause(new("e2", 0, "p1", "c_ext")); // extends 10 -> 20, still 1 stack (-10)
        rs.RecordMoodCause(new("s1", 0, "p1", "c_stk")); // +15
        rs.RecordMoodCause(new("s2", 0, "p1", "c_stk")); // +30
        rs.RecordMoodCause(new("s3", 0, "p1", "c_stk")); // +45 capped to +35 (MaxTotalContribution=35)
        rs.RecordMoodCause(new("s4", 0, "p1", "c_stk", DurationTicks: 30)); // 4th evicts earliest expiring stack -> still 3 stacks capped at +35

        var vRep = rs.AffectStatus(new("p1", 0)).Actors.Single();
        AssertAdditiveReasons(vRep);
        var byCode = vRep.Reasons!.ToDictionary(x => x.Code, StringComparer.Ordinal);
        Require(byCode["c_rep"].Contribution == -25 && byCode["c_rep"].UntilTick == 15, "Replace failed.");
        Require(byCode["c_ext"].Contribution == -10 && byCode["c_ext"].Stacks == 1 && byCode["c_ext"].UntilTick == 20, "Extend failed.");
        Require(byCode["c_stk"].Contribution == 35 && byCode["c_stk"].Stacks == 3 && byCode["c_stk"].UntilTick == 30, "Stack cap failed.");
        // Total = 50 - 25 - 10 + 35 = 50.
        Require(vRep.UncappedTargetMorale == 50 && vRep.TargetMorale == 50, "Expected balanced 50.");

        // Advance to tick 21 -> c_rep (15) & c_ext (20) expired; 2 stacks of c_stk stayed (+30, wait: 1 stack had Until 30, others had Until 20 -> expired!).
        var adv21 = rs.AdvanceMood(new(21)).Actors.Single();
        var sLeft = adv21.Reasons.Single();
        Require(sLeft.Code == "c_stk" && sLeft.Stacks == 1 && sLeft.Contribution == 15, $"Expected 1 surviving stack, got {sLeft}.");

        // Enforce 256 cause definition cap & 64 active cause bucket cap cleanly (c_stk already holds 1 active slot).
        for (int i = 3; i < 256; i++)
            rs.DefineMoodCause(new($"cap_{i:D3}", +1, 100));
        Reject<InvalidOperationException>(() => rs.DefineMoodCause(new("cap_overflow", +1, 100)), "The limit 'moodCauses' is reached: 256.");
        for (int i = 3; i < 66; i++)
            rs.RecordMoodCause(new($"rec-cap-{i}", 21, "p1", $"cap_{i:D3}"));
        Reject<InvalidOperationException>(() => rs.RecordMoodCause(new("rec-cap-over", 21, "p1", "cap_066")), "The limit 'activeMoodCauses' of actor 'p1' is reached: 64.");
    }

    private static void CheckStagesWarningsTraitsAndExitHysteresis(string root)
    {
        string slot = Path.Combine(root, "stages-traits.sim");
        var mf = Manifest("w-stage", ["social"]);
        using var s = EngineSession.Connect(mf, slot);
        s.BeginDeltaFeed(new(256, Categories: ["affect"]));
        // Actor "loyal_guard" has guard role + high loyalty -> chooses "refuse_disliked_work".
        // Actor "drifter" has wanderer tag + low loyalty, high self-interest -> chooses "leave_settlement".
        s.BindActor(new("loyal_guard", "loyal_guard", "person", Roles: ["guard"], Tags: ["rooted"]));
        s.BindActor(new("drifter", "drifter", "person", Roles: ["worker"], Tags: ["nomad"]));
        s.BindActor(new("recoverer", "recoverer", "person"));
        s.RecordSocial(new("p-guard", 0, "loyal_guard", "personality") { Personality = new(Honesty: 90, SelfInterest: 20, Loyalty: 90, Caution: 80) });
        s.RecordSocial(new("p-drift", 0, "drifter", "personality") { Personality = new(Honesty: 40, SelfInterest: 90, Loyalty: 15, Caution: 30) });

        s.DefineMoodCause(new("misery", -30, 50, RepeatMode: "replace"));
        s.DefineMoodCause(new("joy", +40, 20, RepeatMode: "replace"));
        s.DefineMoodCause(new("elation", +45, 30, RepeatMode: "replace"));
        s.SetMoodPolicy(new(
            Tick: 0,
            BaselineMorale: 50,
            RisePerWindow: 2,
            FallPerWindow: 2,
            SpeedWindowTicks: 1,
            Stages:
            [
                new("despair", ThresholdMorale: 30, MinDurationTicks: 6, WarningAfterTicks: 2, ExitMorale: 40, Direction: "atOrBelow",
                    Options:
                    [
                        new("refuse_disliked_work", BaseWeight: 100, PreferredTags: ["guard", "rooted"], TagBonus: 60, MinLoyalty: 60, DispositionBonus: 50),
                        new("leave_settlement", BaseWeight: 100, PreferredTags: ["nomad"], AvoidedTags: ["rooted"], TagBonus: 60, MaxLoyalty: 40, DispositionBonus: 50)
                    ]),
                new("inspired", ThresholdMorale: 80, MinDurationTicks: 2, WarningAfterTicks: 0, ExitMorale: 70, Direction: "atOrAbove",
                    Options: [new("rally_peers")])
            ]));

        // Both cross 30 at tick 10 (50 -> 20 in 15? Wait: -30 from 50 = target 20, fall 2/tick -> reaches 30 at tick 10!).
        s.RecordMoodCause(new("m-g", 0, "loyal_guard", "misery"));
        s.RecordMoodCause(new("m-d", 0, "drifter", "misery"));

        // At tick 11: loyal_guard and drifter are in band (ElapsedTicks = 1 < WarningAfterTicks 2 -> "pending"), recoverer stays inactive!
        var adv11 = s.AdvanceMood(new(11));
        Require(adv11.WarningsTriggered == 0 &&
                adv11.Actors.Where(a => a.ActorId is "loyal_guard" or "drifter")
                    .All(a => a.Stages[0].State == "pending" && a.Stages[0].ElapsedTicks == 1) &&
                adv11.Actors.Single(a => a.ActorId == "recoverer").Stages[0].State == "inactive",
            "Expected pending stage before WarningAfterTicks.");

        // First test clearing a warning before MinDurationTicks using drifter recovery? Let's advance to 12 to emit moodStageWarning!
        var adv12 = s.AdvanceMood(new(12));
        Require(adv12.WarningsTriggered == 2, $"Expected 2 warnings at tick 12, got {adv12.WarningsTriggered}.");

        // Advance to tick 16 (Elapsed = 6 == MinDurationTicks) -> both enter "active" with DIFFERENT trait-chosen options!
        var adv16 = s.AdvanceMood(new(16));
        Require(adv16.StagesEntered == 2, $"Expected 2 stage entries at tick 16, got {adv16.StagesEntered}.");
        string guardOpt = adv16.Actors.Single(a => a.ActorId == "loyal_guard").Stages[0].ChosenOptionId!;
        string driftOpt = adv16.Actors.Single(a => a.ActorId == "drifter").Stages[0].ChosenOptionId!;
        Require(guardOpt == "refuse_disliked_work" && driftOpt == "leave_settlement",
            $"Expected divergent trait choices, got guard='{guardOpt}', drifter='{driftOpt}'.");

        // Boost morale slightly to 36 (> Threshold 30, < ExitMorale 40): hysteresis keeps stage active!
        s.RecordMoodCause(new("j-g", 16, "loyal_guard", "joy", DurationTicks: 10)); // 50 - 30 + 40 = 60 -> climbs 2/tick from 20!
        // At tick 24: morale = 20 + 8*2 = 36 (between 30 and 40) -> STILL active due to ExitMorale 40!
        var adv24 = s.AdvanceMood(new(24));
        var gStage24 = adv24.Actors.Single(a => a.ActorId == "loyal_guard").Stages[0];
        Require(adv24.Actors.Single(a => a.ActorId == "loyal_guard").Morale == 36 && gStage24.State == "active",
            "Exit hysteresis failed: stage exited prematurely before ExitMorale 40.");

        // At tick 26: morale = 40 == ExitMorale -> exits stage!
        var adv26 = s.AdvanceMood(new(26));
        var gStage26 = adv26.Actors.Single(a => a.ActorId == "loyal_guard").Stages[0];
        Require(adv26.StagesExited >= 1 && gStage26.State == "inactive" && gStage26.ChosenOptionId == null,
            $"Expected stage exit at ExitMorale 40, got {gStage26}.");

        // High-mood stage ("atOrAbove" 80): misery expires at tick 50 -> drifter climbs from 20 toward 95 at +2/tick (hits 80 at tick 80, activates at 82).
        s.RecordMoodCause(new("el-d", 50, "drifter", "elation", DurationTicks: 40));
        // On clean actor "recoverer", drop <= 30 (tick 60), hit warning (tick 62), then rescue before MinDurationTicks (tick 66 -> clears at 65)!
        s.RecordMoodCause(new("rec-warn-misery", 50, "recoverer", "misery", DurationTicks: 30));
        s.AdvanceMood(new(62));
        var recWarnSnap = s.AffectStatus(new("recoverer", 62)).Actors.Single();
        Require(recWarnSnap.Stages!.Single(st => st.StageId == "despair").State == "warning",
            "Recoverer should be in despair warning at tick 62.");
        s.RecordMoodCause(new("rec-warn-clear", 62, "recoverer", "elation"));
        var adv68 = s.AdvanceMood(new(68));
        var recEndStage = adv68.Actors.Single(a => a.ActorId == "recoverer").Stages.Single(st => st.StageId == "despair");
        Require(recEndStage.State == "inactive" && recEndStage.EnteredAtTick == null,
            $"Recoverer should clear despair warning cleanly before activation, got {recEndStage}.");

        var adv82 = s.AdvanceMood(new(82));
        Require(adv82.Actors.Single(a => a.ActorId == "drifter").Stages.Single(st => st.StageId == "inspired").State == "active",
            "Drifter failed to activate atOrAbove stage 'inspired'.");

        var deltas = s.PollDeltas(new(0, 256)).Entries;
        Require(deltas.Any(d => d.Kind == "moodStageWarning" && d.Tick == 12 && d.SubjectId == "despair"), "Missing moodStageWarning.");
        Require(deltas.Any(d => d.Kind == "moodStageEntered" && d.Tick == 16 && d.ActorId == "loyal_guard" && d.ReferenceId == "refuse_disliked_work"), "Missing moodStageEntered.");
        Require(deltas.Any(d => d.Kind == "moodStageExited" && d.Tick == 26 && d.ActorId == "loyal_guard" && d.ReferenceId == "refuse_disliked_work"), "Missing moodStageExited.");
        Require(deltas.Any(d => d.Kind == "moodStageWarningCleared" && d.ActorId == "recoverer" && d.SubjectId == "despair"), "Missing moodStageWarningCleared.");
    }

    private static void CheckRelationWeightedLossSpread(string root)
    {
        // Both RecordLifecycle(death) AND explicit RecordMoodCause(SpreadByRelation: true)!
        string slot = Path.Combine(root, "loss-spread.sim");
        var mf = Manifest("w-loss", ["memory", "social"], ["witnesses"]);
        using var s = EngineSession.Connect(mf, slot);
        s.BeginDeltaFeed(new(256, Categories: ["affect"]));
        foreach (string a in new[] { "victim", "ward", "hh_a", "hh_b", "bestie", "acquaint", "stranger", "rival" })
            s.BindActor(new(a, a, "person", Capabilities: ["witness"]));

        s.RecordLifecycle(new("lc-v", 0, "victim", "arrive", HomeSite: "hub"));
        s.RecordLifecycle(new("lc-w", 0, "ward", "arrive", Stage: "child", NeedsCare: true, CanWork: false, GuardianId: "victim", HomeSite: "hub"));
        // Household pair hh_a <-> hh_b (living household ties tested with SpreadByRelation since lifecycle death requires closing active household holdings first).
        s.RecordHousehold(new("hh-form", 0, "hh1", "form", ActorId: "hh_a", Site: "hub"));
        s.RecordHousehold(new("hh-join", 0, "hh1", "join", ActorId: "hh_b"));

        // Close friend (high trust & affinity >= 40/50), acquaintance (>= 10/15), stranger (0/0), rival (rivalry):
        for (int k = 0; k < 5; k++)
        {
            s.RecordSocial(new($"helped-b-{k}", 0, "victim", "help", Other: "bestie"));
            s.RecordSocial(new($"helped-b2-{k}", 0, "bestie", "help", Other: "victim"));
        }
        s.RecordSocial(new("helped-acq", 0, "victim", "help", Other: "acquaint")); // trust +10, affinity +12 -> meets acq 10/15? Add 1 more help:
        s.RecordSocial(new("helped-acq2", 0, "victim", "help", Other: "acquaint")); // trust +20, affinity +24
        s.RecordSocial(new("dec-riv", 0, "victim", "deception", Other: "rival")); // negative affinity & low trust!

        // Add friend ties between hh_a and bestie so explicit SpreadByRelation: true reaches both household co-member hh_b (-40) and bestie (-30).
        for (int k = 0; k < 5; k++)
        {
            s.RecordSocial(new($"rm-b1-{k}", 0, "hh_a", "help", Other: "bestie"));
            s.RecordSocial(new($"rm-b2-{k}", 0, "bestie", "help", Other: "hh_a"));
        }

        s.DefineMoodCause(new("bereaved_loss", -40, 100, RepeatMode: "stack", MaxStacks: 2, MaxTotalContribution: 60));
        s.SetMoodPolicy(new(
            Tick: 0,
            BaselineMorale: 60,
            RisePerWindow: 2,
            FallPerWindow: 2,
            SpeedWindowTicks: 1,
            LossSpread: new(
                CauseCode: "bereaved_loss",
                BaseStrength: -40,
                DurationTicks: 80,
                CloseKinWeightBps: 10_000,    // -40
                CloseFriendWeightBps: 7_500,  // -30
                AcquaintanceWeightBps: 3_000, // -12
                StrangerWeightBps: 0,         //   0
                RivalWeightBps: 0,            //   0
                MaxAffectedActors: 4)));

        // Trigger automatic relation-weighted death loss spread!
        s.RecordLifecycle(new("die-v", 2, "victim", "death", HomeSite: "hub", Reason: "raid"));

        int ContribOf(string actorId, long atTick = 2) =>
            s.AffectStatus(new(actorId, atTick)).Actors.Single().Reasons!
                .Where(r => r.Code == "bereaved_loss" && r.Source == "loss")
                .Sum(r => r.Contribution);

        Require(ContribOf("ward") == -40, $"Ward expected -40, got {ContribOf("ward")}.");
        Require(ContribOf("bestie") == -30, $"Close friend expected -30, got {ContribOf("bestie")}.");
        Require(ContribOf("acquaint") == -12, $"Acquaintance expected -12, got {ContribOf("acquaint")}.");
        Require(ContribOf("stranger") == 0, $"Stranger must not be hit by bereavement loss spread, got {ContribOf("stranger")}.");
        Require(ContribOf("rival") == 0, $"Rival must not be hit by bereavement loss spread, got {ContribOf("rival")}.");

        // Dead actor cannot receive normal recordMoodCause or explicit advanceMood!
        Reject<ArgumentException>(() => s.RecordMoodCause(new("bad-dead", 2, "victim", "bereaved_loss")), "died");
        Reject<ArgumentException>(() => s.AdvanceMood(new(2, ActorIds: ["victim"])), "died");

        // Verify explicit SpreadByRelation: true reaches household co-member hh_b (-40) and stacks onto bestie (-30 + -30 = -60) while leaving stranger/rival untouched.
        int bestieBefore = ContribOf("bestie", 2);
        s.RecordMoodCause(new("explicit-spread", 3, "hh_a", "bereaved_loss", Strength: -40, DurationTicks: 50, SpreadByRelation: true));
        Require(ContribOf("hh_b", 3) == -40 && ContribOf("bestie", 3) == -60 && ContribOf("stranger", 3) == 0 && ContribOf("rival", 3) == 0,
            $"Explicit SpreadByRelation failed: hh_b={ContribOf("hh_b", 3)}, bestieBefore={bestieBefore}, bestieAfter={ContribOf("bestie", 3)}.");
        var lossDeltas = s.PollDeltas(new(0, 256)).Entries.Where(d => d.Kind == "moodLossSpread" && d.ReferenceId == "die-v").ToArray();
        Require(lossDeltas.Length == 3, $"Expected 3 moodLossSpread deltas for die-v, got {lossDeltas.Length}.");
    }

    private static void ForgeDailyDigest(JsonObject doc)
    {
        var dailyNode = doc["affect"]!["daily"]!.AsObject();
        var parsed = JsonSerializer.Deserialize<AffectDailyImage>(dailyNode.ToJsonString(), EngineSession.Json)!;
        var clean = parsed with { Digest = "" };
        string hex = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(clean, EngineSession.Json)));
        dailyNode["digest"] = hex;
    }

    private static void CheckPrivacyPersistenceForkParkedAndTamper(string root)
    {
        foreach (string? enc in new string?[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"persist-{tag}.sim");
            var mf = Manifest($"w-per-{tag}", ["memory", "retrieval", "social", "behavior", "deliberation"],
                ["witnesses", "opportunities", "actionOutcomes"], enc,
                enc == "br2" ? new CompactionPolicy(RetainObservations: 1, RetainTransfers: 2, RetainUses: 2) : null);

            using (var s = EngineSession.Connect(mf, slot))
            {
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]));
                s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
                s.DefineNeed(new("rest", 100, 1));
                s.DefineResource(new("task", 5));
                s.DefineAction(new("rest", 1, "task", 1, 1, [new("rest", 20)]));
                s.AddNeed(new("alice", "rest", 80));
                s.EnrollActor(new("alice", "hub"));
                s.SupplyTarget(new("t1", "task", 5, 1));

                s.DefineMoodCause(new("pub_joy", +20, 40, RepeatMode: "replace", Private: false));
                s.DefineMoodCause(new("secret_shame", -30, 40, RepeatMode: "replace", Private: true));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1));
                s.RecordMoodCause(new("mc-pub", 0, "alice", "pub_joy"));
                s.RecordMoodCause(new("mc-priv", 0, "alice", "secret_shame"));

                // Private isolation: listener "bob" must NOT see "secret_shame" OR infer its contribution from TargetMorale / UncappedTargetMorale!
                var own = s.AffectStatus(new("alice", 0, ListenerId: "alice")).Actors.Single();
                var peer = s.AffectStatus(new("alice", 0, ListenerId: "bob")).Actors.Single();
                Require(own.UncappedTargetMorale == 40 && own.TargetMorale == 40 && own.Reasons!.Length == 2, "Owner view incomplete.");
                Require(peer.UncappedTargetMorale == 70 && peer.TargetMorale == 70 && peer.Reasons!.Single().Code == "pub_joy",
                    $"Private daily cause leaked via listener TargetMorale or Reasons: target={peer.TargetMorale}, reasons={peer.Reasons!.Length}.");

                // ReadAccount isolation on persona/affect/alice/summary: own sees secret_shame; bob and null listener see pub_joy only!
                var raOwn = s.ReadAccount(new("alice", 0, new("persona", "affect/alice/summary"), ListenerId: "alice"));
                var raBob = s.ReadAccount(new("alice", 0, new("persona", "affect/alice/summary"), ListenerId: "bob"));
                var raNull = s.ReadAccount(new("alice", 0, new("persona", "affect/alice/summary")));
                Require(raOwn.Text.Contains("secret_shame", StringComparison.Ordinal) &&
                        !raBob.Text.Contains("secret_shame", StringComparison.Ordinal) && raBob.Text.Contains("pub_joy", StringComparison.Ordinal) &&
                        !raNull.Text.Contains("secret_shame", StringComparison.Ordinal) && raNull.Text.Contains("pub_joy", StringComparison.Ordinal),
                    $"ReadAccount leaked secret_shame: own='{raOwn.Text}' bob='{raBob.Text}' null='{raNull.Text}'.");

                // DecisionPacket isolates private daily reasons for outsider listener, while owner sees own causes cleanly & advance changes morale!
                var pktBob = s.PrepareDecision(new("alice", 0, ListenerId: "bob"));
                Require(pktBob.Affect!.Reasons!.Length == 1 && pktBob.Affect.TargetMorale == 70, "DecisionPacket leaked private daily reason.");

                // Fork isolation: mutating fork leaves parent untouched!
                var fk = s.OpenFork(new ForkOptions(MaxOperations: 8, MaxTickAdvance: 20));
                var fs = s.RequireFork(fk.ForkId);
                fs.AdvanceAutonomy(new(0, 16, 1));
                fs.RecordMoodCause(new("fk-cause", 0, "alice", "pub_joy", Strength: +15));
                Require(fs.AffectStatus(new("alice", 0)).Actors.Single().TargetMorale != 40, "Fork edit failed.");
                s.CloseFork(fk.ForkId);
                Require(s.AffectStatus(new("alice", 0)).Actors.Single().TargetMorale == 40, "Fork leaked into parent.");

                // Advance to tick 5 (morale drops 50 -> 40, PublicMorale climbs 50 -> 60!)
                long b = 0;
                AdvanceExact(s, 5, ref b);
                s.AdvanceMood(new(5));
                var alice5 = s.AffectStatus(new("alice", 5, ListenerId: "alice")).Actors.Single();
                var peer5 = s.AffectStatus(new("alice", 5, ListenerId: "bob")).Actors.Single();
                Require(alice5.Morale == 40 && peer5.Morale == 60,
                    $"Expected alice private morale 40 & listener public morale 60, got {alice5.Morale} & {peer5.Morale}.");
                s.Save();
            }

            // Reopen verified & confirm state + idempotent event replay + PublicTone safety!
            using (var r = EngineSession.Connect(mf, slot))
            {
                var aliceRe = r.AffectStatus(new("alice", 5, ListenerId: "alice")).Actors.Single();
                Require(aliceRe.Morale == 40 && aliceRe.TargetMorale == 40, "Daily mood state failed roundtrip.");
                Require(!r.RecordMoodCause(new("mc-priv", 0, "alice", "secret_shame")), "Dedup receipt lost across save/reopen.");
                Reject<InvalidOperationException>(() => r.RecordMoodCause(new("mc-priv", 0, "alice", "pub_joy")), "already identifies a different");

                // Parked affect: disabling affect keeps daily image intact across save, blocks retireActor when daily history exists!
                var parkedMf = Manifest($"w-per-{tag}", ["memory", "retrieval", "social", "behavior"],
                    ["witnesses", "opportunities", "actionOutcomes"], enc, compaction: mf.Compaction, includeAffect: false);
                r.Configure(parkedMf);
                Reject<InvalidOperationException>(() => r.AffectStatus(), "disabled");
                r.Save();
            }

            // Tamper checks (on plain slot to inspect JSON cleanly)
            if (enc == null)
            {
                // Corrupt digest directly (unsealed)
                SaveEdits.Refuse(mf, slot, "Daily mood checkpoint digest mismatch.", doc =>
                {
                    doc["affect"]!["daily"]!["actors"]![0]!["currentMorale"] = 99;
                }, seal: false);

                // Reseal outer file + stale inner digest still rejected
                SaveEdits.Refuse(mf, slot, "Daily mood checkpoint digest mismatch.", doc =>
                {
                    doc["affect"]!["daily"]!["actors"]![0]!["lastTargetMorale"] = 99;
                }, seal: true);

                // Forged inner digest + out-of-range bounds rejected by semantic validation!
                SaveEdits.Refuse(mf, slot, "Out-of-range daily mood bounds", doc =>
                {
                    doc["affect"]!["daily"]!["actors"]![0]!["currentMorale"] = 105;
                    ForgeDailyDigest(doc);
                }, seal: true);

                // Forged inner digest + forged reasons/target mismatch rejected!
                SaveEdits.Refuse(mf, slot, "reasons disagree with target morale", doc =>
                {
                    doc["affect"]!["daily"]!["actors"]![0]!["lastTargetMorale"] = 99;
                    ForgeDailyDigest(doc);
                }, seal: true);

                // Parked affect rejects bad retireActor when image.Affect.Daily != null
                var parkedNoSocMf = Manifest($"w-per-{tag}", ["behavior"], ["opportunities", "actionOutcomes"], null, includeAffect: false);
                using var pr = EngineSession.Connect(parkedNoSocMf, slot);
                Reject<InvalidOperationException>(() => pr.RetireActor(new($"w-per-{tag}", "ret-1", "alice", 1, 0, 5, "loss")),
                    "Restore social context");
            }
        }
    }

    private static string CheckpointDigestHex(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        return Convert.ToHexStringLower(raw.AsSpan(nl + 1, 32));
    }

    private static void CheckBehaviorNeedMutationHooks(string root)
    {
        // 1. InterruptActivity (CommitInterruption) syncs pre-interrupt morale before updating Need level.
        {
            string slot = Path.Combine(root, "hook-interrupt.sim");
            var mf = Manifest("hook-int", ["behavior"], ["opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([new("hub", [], ["kettle"])], Execution: "host"));
            s.BindActor(new("a1", "a1", "person"));
            s.DefineNeed(new("rest", 100, 0));
            s.DefineResource(new("tea", 10));
            s.DefineAction(new("brewTea", 1, "tea", 4, 4, [new("rest", 80)]) { Divisible = true });
            s.SupplyTarget(new("kettle", "tea", 10, 1));
            s.AddNeed(new("a1", "rest", 20));
            s.EnrollActor(new("a1", "hub", Threshold: 100));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                NeedRules: [new("rest", 0, 50, -25), new("rest", 60, 100, +10)]));

            var ev0 = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single();
            s.AdvanceAutonomy(new(2, 16, 2));
            Require(s.InterruptActivity(new("a1", ev0.Step!.Token, 2, "pause", "host")), "InterruptActivity failed.");
            var v2 = s.AffectStatus(new("a1", 2)).Actors.Single();
            Require(v2.Morale == 46 && v2.TargetMorale == 60,
                $"Expected tick-2 pre-interrupt morale 46 and post-interrupt target 60, got morale={v2.Morale}, target={v2.TargetMorale}.");
            long bInt = 2;
            AdvanceExact(s, 4, ref bInt);
            s.AdvanceMood(new(4));
            Require(s.AffectStatus(new("a1", 4)).Actors.Single().Morale == 50, "Expected recovery to 50 by tick 4.");
        }

        // 2. SettleWork (OrderSettlement) syncs morale at order settlement before Need Effects apply.
        {
            string slot = Path.Combine(root, "hook-order.sim");
            var mf = Manifest("hook-ord", ["behavior"], ["opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
            s.BindActor(new("w", "w", "worker"));
            s.DefineNeed(new("rest", 100, 0));
            s.DefineProcedure(new("p1", 1, [new("op1", "raw", "done", 5, Effects: [new("rest", -40)])]));
            s.AddNeed(new("w", "rest", 80));
            s.EnrollActor(new("w", "hub", Threshold: 75));
            s.ReportFacility(new("w", "hub", "ops", 1, 0, true, true, []));
            s.OpenOrder(new("ord-1", "w", "subj-1", 1, "raw", "p1", 1, "done", "hub", "ops", 100, Importance: 40, Source: "ops"));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                NeedRules: [new("rest", 0, 50, -25), new("rest", 60, 100, +10)]));

            var ev0 = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single();
            s.AdvanceAutonomy(new(5, 16, 2));
            var ow = ev0.Step!.Work!;
            var res = s.RespondAutonomy(new("w", ev0.Step.Token, true)
            {
                Work = new(ow.OrderId, ow.SubjectId, ow.Quantity, ow.Output, "hub", ow.Source)
            });
            Require(res.Kind == "processed" && s.ReadBehavior(new("w")).Levels!.Single().Level == 40,
                $"Order step settlement failed: kind={res.Kind}.");
            var v5 = s.AffectStatus(new("w", 5)).Actors.Single();
            Require(v5.Morale == 60 && v5.TargetMorale == 25,
                $"Expected tick-5 order climb 60 and post-effect target 25, got morale={v5.Morale}, target={v5.TargetMorale}.");
            long bOrd = 2;
            for (int g = 0; g < 8; g++)
            {
                s.AdvanceAutonomy(new(6, 16, ++bOrd));
                if (s.ReadAutonomy(new("w")).Actor!.Waiting) break;
            }
            var delStep = s.ReadAutonomy(new("w")).Actor!.Step!;
            var delRes = s.RespondAutonomy(new("w", delStep.Token, true)
            {
                Work = new(ow.OrderId, ow.SubjectId, ow.Quantity, ow.Output, "hub", ow.Source)
            });
            Require(delRes.Kind == "delivered", $"Expected delivered, got {delRes.Kind}.");
            AdvanceExact(s, 7, ref bOrd);
            s.AdvanceMood(new(7));
            Require(s.AffectStatus(new("w", 7)).Actors.Single().Morale == 56, "Expected post-order decline to 56.");
        }

        // 3. Cooperation (ShareLevel) syncs both donor and recipient before transfer mutates Need levels.
        {
            string slot = Path.Combine(root, "hook-coop.sim");
            var mf = Manifest("hook-coop", ["economy", "social", "institutions", "cooperation", "behavior"],
                ["accountIds", "openingBalances", "opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("charge", 100, 0));
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("hall", [], [])], Execution: "sim"));
            foreach (var (id, charge, init, contrib, maxShare, fee) in new (string, int, int, int, int, int)[]
            {
                ("a", 95, 80, 5, 0, 0),
                ("b", 95, 60, 5, 0, 0),
                ("w", 85, 40, 0, 12, 5),
                ("r", 70, 0, 0, 0, 0)
            })
            {
                s.BindActor(new($"hk-{id}", id, "unit"));
                s.OpenAccount(new(id, "coin", 20));
                s.AddNeed(new(id, "charge", charge));
                s.AddNeed(new(id, "rest", 95));
                s.EnrollActor(new(id, "hall", 75));
                s.SetCooperation(new(id, "charge", 1, init, 25, contrib, 5, maxShare, fee));
            }
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                NeedRules: [new("charge", 0, 74, -20), new("charge", 81, 100, +10)]));
            s.AdvanceAutonomy(new(0, 16, 1));
            s.AdvanceAutonomy(new(1, 16, 2));
            Require(s.ReadCooperation(new("r")).Last is { Reason: "served", Worker: "w", Units: 5 }, "Expected cooperation share.");
            var vw = s.AffectStatus(new("w", 1)).Actors.Single();
            var vr = s.AffectStatus(new("r", 1)).Actors.Single();
            Require(vw.Morale == 52 && vw.TargetMorale == 50, $"Donor w mismatch: morale={vw.Morale}, target={vw.TargetMorale}.");
            Require(vr.Morale == 48 && vr.TargetMorale == 50, $"Recipient r mismatch: morale={vr.Morale}, target={vr.TargetMorale}.");
        }

        // 4. Multi-interval CreditSustainedIntervals hooks per interval tick so boundary crossings stay step-invariant.
        {
            ActorAffectView RunSustained(string name, bool jump)
            {
                string slot = Path.Combine(root, $"hook-sus-{name}.sim");
                var mf = Manifest($"hook-sus-{name}", ["behavior"], ["opportunities", "actionOutcomes"]);
                using var s = EngineSession.Connect(mf, slot);
                s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
                s.BindActor(new("a", "a", "unit"));
                s.DefineNeed(new("rest", 100, 0));
                s.AddNeed(new("a", "rest", 35));
                s.EnrollActor(new("a", "bay", 75));
                s.DefineSustainedActivity(new("nap", 1, "bay", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
                    [new("rest", 20)], CheckInterval: 20, StopThreshold: 90, SafeInterruptInterval: 2));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                    NeedRules: [new("rest", 0, 50, -25), new("rest", 70, 100, +10)]));

                s.AdvanceAutonomy(new(0, 16, 1));
                long bSus = 1;
                string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
                s.ReportSustainedActivity(new(mf.World, "ev-en", "a", occId, "nap", "entered", 0));
                if (!jump)
                {
                    AdvanceExact(s, 2, ref bSus);
                    s.ReportSustainedActivity(new(mf.World, "ev-2", "a", occId, "nap", "occupied", 2, Elapsed: 2, SafeInterrupt: true));
                    AdvanceExact(s, 4, ref bSus);
                    s.ReportSustainedActivity(new(mf.World, "ev-4", "a", occId, "nap", "occupied", 4, Elapsed: 4, SafeInterrupt: true));
                }
                else
                {
                    AdvanceExact(s, 4, ref bSus);
                    s.ReportSustainedActivity(new(mf.World, "ev-4", "a", occId, "nap", "occupied", 4, Elapsed: 4, SafeInterrupt: true));
                }
                return s.AffectStatus(new("a", 4)).Actors.Single();
            }

            var piece = RunSustained("piece", jump: false);
            var jump = RunSustained("jump", jump: true);
            Require(piece.Morale == 50 && piece.TargetMorale == 60 &&
                    jump.Morale == piece.Morale && jump.TargetMorale == piece.TargetMorale,
                $"Multi-interval sustained drift diverged: piece=({piece.Morale},{piece.TargetMorale}) jump=({jump.Morale},{jump.TargetMorale}).");
        }
    }

    private static void CheckPolicyUpdatesAndDepartedInvariants(string root)
    {
        // 1. SetMoodPolicy preserving SpeedWindowTicks with MoveAccumulator > 0 keeps accumulator invariants valid across Save/OpenVerified.
        {
            string slot = Path.Combine(root, "pol-acc.sim");
            var mf = Manifest("pol-acc", encoding: "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("alice", "alice", "person"));
                s.DefineMoodCause(new("p", +10, 100));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 3, FallPerWindow: 3, SpeedWindowTicks: 10));
                s.RecordMoodCause(new("mc-0", 0, "alice", "p"));
                s.AdvanceMood(new(2)); // acc = 6, dir = +1, morale = 50
                s.SetMoodPolicy(new(2, BaselineMorale: 50, RisePerWindow: 3, FallPerWindow: 3, SpeedWindowTicks: 10));
                s.Save();
            }
            using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                s.AdvanceMood(new(4)); // 6 + 6 = 12 => morale = 51, acc = 2, dir = +1
                Require(s.AffectStatus(new("alice", 4)).Actors.Single().Morale == 51, "Expected acc carried across unchanged window.");
                s.SetMoodPolicy(new(4, BaselineMorale: 41, RisePerWindow: 3, FallPerWindow: 3, SpeedWindowTicks: 10)); // target = 41 + 10 = 51 == current (dir = 0)
                s.Save();
            }
            using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                s.AdvanceMood(new(5));
                Require(s.AffectStatus(new("alice", 5)).Actors.Single().Morale == 51, "Expected cleared accumulator when direction stopped.");
            }
        }

        // 2. SetMoodPolicy after actor departs shrinks window and drops stage/need rules cleanly with zero post-mortem deltas.
        {
            string slot = Path.Combine(root, "pol-dep.sim");
            var mf = Manifest("pol-dep", ["behavior", "social"], ["opportunities", "actionOutcomes"]);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                s.BindActor(new("gone", "gone", "person"));
                s.RecordLifecycle(new("lc-gone", 0, "gone", "arrive", HomeSite: "hub"));
                s.BindActor(new("stay", "stay", "person"));
                s.DefineNeed(new("rest", 100, 0));
                s.AddNeed(new("gone", "rest", 20));
                s.AddNeed(new("stay", "rest", 80));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 10, FallPerWindow: 10, SpeedWindowTicks: 100,
                    NeedRules: [new("rest", 0, 50, -25)],
                    Stages: [new("s1", 49, 10, WarningAfterTicks: 0)]));
                long bDep = 0;
                AdvanceExact(s, 25, ref bDep);
                s.AdvanceMood(new(25)); // gone moves 25*10=250 => morale=48, acc=50, s1=warning
                s.RecordLifecycle(new("die-gone", 25, "gone", "death"));
                s.BeginDeltaFeed(new(IncludePrivate: true));
                AdvanceExact(s, 26, ref bDep);
                s.SetMoodPolicy(new(26, BaselineMorale: 55, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 5,
                    NeedRules: [], Stages: [new("s2", 70, 5, Direction: "atOrAbove")]));
                var postDeltas = s.PollDeltas().Entries.Where(d => d.ActorId == "gone").ToArray();
                Require(postDeltas.Length == 0, $"Departed actor emitted {postDeltas.Length} post-mortem stage deltas.");
                var vg = s.AffectStatus(new("gone", 26)).Actors.Single();
                Require(vg.Morale == 48 && vg.TargetMorale == 55 && vg.Reasons!.Length == 0 && vg.Stages!.Single().StageId == "s2",
                    $"Departed view invalid after policy change: morale={vg.Morale}, target={vg.TargetMorale}, reasons={vg.Reasons!.Length}.");
                s.Save();
            }
            using var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot));
            Require(r.AffectStatus(new("gone", 26)).Actors.Single().Morale == 48, "Departed reopen failed.");
        }
    }

    private static void CheckOverflowHistoricalFallbackAndReplay(string root)
    {
        // 1. DeltaFeed IncludePrivate honors inherited def.Private == true.
        foreach (bool includePriv in new[] { false, true })
        {
            string slot = Path.Combine(root, $"df-priv-{includePriv}.sim");
            using var s = EngineSession.Connect(Manifest($"df-priv-{includePriv}"), slot);
            s.BindActor(new("alice", "alice", "person"));
            s.BeginDeltaFeed(new(IncludePrivate: includePriv));
            s.DefineMoodCause(new("priv_d", -10, 20, Private: true));
            s.SetMoodPolicy(new(0));
            s.RecordMoodCause(new("mc-priv", 0, "alice", "priv_d"));
            var matched = s.PollDeltas().Entries.Where(e => e.EventId == "mc-priv").ToArray();
            if (includePriv) Require(matched.Length == 1 && matched[0].Private, "IncludePrivate: true missed inherited private cause.");
            else Require(matched.Length == 0, "IncludePrivate: false leaked inherited private cause.");
        }

        // 2. Near-long.MaxValue AsOfTick through SearchContext + ReadAccount does not overflow Int128 steps or Behavior.Level.
        {
            string slot = Path.Combine(root, "huge-tick.sim");
            var mf = Manifest("huge-tick", ["memory", "retrieval", "behavior"], ["witnesses", "opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]));
            s.DefineNeed(new("rest", 100, 1));
            s.AddNeed(new("alice", "rest", 80));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 10, FallPerWindow: 10, SpeedWindowTicks: 1,
                NeedRules: [new("rest", 0, 20, -25)]));
            const long HugeTick = 9_223_372_036_854_775_700L;
            var raHuge = s.ReadAccount(new("alice", HugeTick, new("persona", "affect/alice/summary")));
            Require(raHuge.Status == "account" && raHuge.Text.Contains("morale 25", StringComparison.Ordinal),
                $"Near-MaxValue ReadAccount failed: '{raHuge.Text}'.");
            var srHuge = s.SearchContext(new("alice", "affect morale", HugeTick, ListenerId: "alice"));
            Require(srHuge.Hits.Any(h => h.Evidence.Domain == "persona"), "Near-MaxValue SearchContext missed persona affect.");
        }

        // 3. Historical AsOfTick < daily.Tick falls back cleanly in Retrieval/Inclination/DecisionPackets while AffectStatus rejects.
        {
            string slot = Path.Combine(root, "hist-fallback.sim");
            var mf = Manifest("hist-fb", ["memory", "retrieval", "social", "behavior", "deliberation"],
                ["witnesses", "opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]));
            s.DefineNeed(new("rest", 100, 0));
            s.DefineResource(new("tea", 5));
            s.DefineAction(new("brewTea", 1, "tea", 1, 1, [new("rest", 20)]) { Family = "restFam" });
            s.SupplyTarget(new("t1", "tea", 5, 1));
            s.AddNeed(new("alice", "rest", 50));
            s.Observe(new("obs-0", 0, "Cold morning.", ["alice"], Kind: "hardship"));
            s.RecordAffect(new("af-0", 0, "alice", "hardship", "obs-0"));
            s.SetupAutonomy(new([new("hub", [], ["t1"])], Execution: "host"));
            long bFb = 0;
            AdvanceExact(s, 5, ref bFb);
            s.SetMoodPolicy(new(5));

            var srHist = s.SearchContext(new("alice", "hardship", 2, ListenerId: "alice"));
            var raHist = s.ReadAccount(new("alice", 2, new("persona", "affect/alice/summary"), ListenerId: "alice"));
            var incHist = s.InclinationStatus(new("alice", AsOfTick: 2));
            var pkt5 = s.PrepareDecision(new("alice", 5, ListenerId: "alice"));
            Require(srHist.Hits.Length > 0 && raHist.Status == "account" && !raHist.Text.Contains("daily reasons", StringComparison.Ordinal) &&
                    incHist.Actors.Length == 1 && pkt5.Affect!.TargetMorale == 43 &&
                    pkt5.Affect.Reasons!.Any(r => r.Code == "affect:morale" && r.Source == "affect" && r.Contribution == -7),
                "Historical pre-policy fallback or current PrepareDecision returned unexpected daily fields.");
            Reject<ArgumentException>(() => s.AffectStatus(new("alice", AsOfTick: 2)), "before the latest daily mood tick");
        }

        // 4. Idempotent replay after clock advance & death, auto/ rejection, cross-op mismatch, and AffectTick backdate without Behavior.
        {
            string slot = Path.Combine(root, "replay-checks.sim");
            var mf = Manifest("rep-chk", ["memory", "social"], ["witnesses"]);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("a", "a", "person", Capabilities: ["witness"]));
                s.BindActor(new("b", "b", "person", Capabilities: ["witness"]));
                s.RecordLifecycle(new("lc-a", 0, "a", "arrive", HomeSite: "hub"));
                s.Observe(new("o1", 5, "rain", ["a"], Kind: "hardship"));
                s.RecordAffect(new("af1", 5, "a", "hardship", "o1"));

                Reject<ArgumentException>(() => s.SetMoodPolicy(new(4)), "precede existing affect");
                s.DefineMoodCause(new("c1", +10, 50));
                Reject<ArgumentException>(() => s.RecordMoodCause(new("mc4", 4, "a", "c1")), "precede existing affect");
                Reject<ArgumentException>(() => s.AdvanceMood(new(4)), "precede existing affect");

                Reject<ArgumentException>(() => s.SetMoodPolicy(new(5, EventId: "auto/bad")), "auto/");
                s.SetMoodPolicy(new(5, EventId: "pol-5"));
                s.RecordMoodCause(new("mc-5", 5, "a", "c1"));
                Reject<ArgumentException>(() => s.AdvanceMood(new(6, EventId: "auto/bad")), "auto/");
                var adv6 = s.AdvanceMood(new(6, ActorIds: ["b", "a"], EventId: "adv-6"));
                Require(adv6.Applied && adv6.ActorsEvaluated == 2, "Expected initial advanceMood applied.");
                s.RecordLifecycle(new("die-a", 8, "a", "death"));
                s.Save();
            }
            using (var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                var repAdv = r.AdvanceMood(new(6, ActorIds: ["a", "b"], EventId: "adv-6"));
                Require(!repAdv.Applied && repAdv.Tick == 6 && repAdv.ActorsEvaluated == 2,
                    $"Expected cached advanceMood replay, got applied={repAdv.Applied}, tick={repAdv.Tick}, actors={repAdv.ActorsEvaluated}.");
                Require(!r.SetMoodPolicy(new(5, EventId: "pol-5")), "Expected SetMoodPolicy replay after clock advance.");
                Reject<InvalidOperationException>(() => r.AdvanceMood(new(6, ActorIds: ["b"], EventId: "adv-6")), "already identifies a different");
                Reject<InvalidOperationException>(() => r.RecordMoodCause(new("adv-6", 8, "b", "c1")), "already identifies a different");
                Reject<InvalidOperationException>(() => r.SetMoodPolicy(new(8, EventId: "adv-6")), "already identifies a different");
            }
        }
    }

    private static void CheckAtomicityStagesAndTamperGuards(string root)
    {
        // 1. Pre-policy failed AdvanceMood preserves zero-diff daily == null checkpoint.
        {
            string slot = Path.Combine(root, "pre-adv-null.sim");
            using (var s = EngineSession.Connect(Manifest("pre-adv"), slot))
            {
                s.BindActor(new("a", "a", "person"));
                Reject<InvalidOperationException>(() => s.AdvanceMood(new(0)), "setMoodPolicy");
                s.Save();
            }
            Require(SaveEdits.Read(slot)["affect"]?["daily"] == null, "Failed pre-policy advanceMood leaked daily image.");
        }

        // 2. ApplyLossSpreadCore fails atomically without partial mutation when a second target hits MaxActorActiveCauses.
        {
            string slot = Path.Combine(root, "spread-atom.sim");
            var mf = Manifest("spread-atom", ["social"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("victim", "victim", "person"));
            s.BindActor(new("a", "a", "person"));
            s.BindActor(new("z", "z", "person"));
            s.RecordSocial(new("h-va", 0, "victim", "help", Other: "a"));
            s.RecordSocial(new("h-vz", 0, "victim", "help", Other: "z"));
            s.DefineMoodCause(new("bereaved", -30, 50));
            s.SetMoodPolicy(new(0, LossSpread: new("bereaved", CloseFriendAffinity: 10, CloseFriendTrust: 60, MaxAffectedActors: 2)));
            for (int i = 0; i < 64; i++)
            {
                s.DefineMoodCause(new($"c{i}", +1, 100));
                s.RecordMoodCause(new($"mc{i}", 0, "z", $"c{i}"));
            }
            Reject<InvalidOperationException>(() => s.RecordMoodCause(new("sp-fail", 1, "victim", "bereaved", SpreadByRelation: true)),
                "The limit 'activeMoodCauses' of actor 'z' is reached: 64.");
            Require(s.AffectStatus(new("a", 1)).Actors.Single().Reasons!.Length == 0,
                "Partial mutation leaked onto first target 'a' before second target 'z' failed cap check.");
        }

        // 3. atOrAbove hysteresis exit, MinDurationTicks == 0 pending->active without warning, and uncapped stack > +/-100 roundtrip.
        {
            string slot = Path.Combine(root, "at-above-stack.sim");
            var mf = Manifest("at-above", encoding: null);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("alice", "alice", "person"));
                s.DefineMoodCause(new("joy", +30, 100));
                s.DefineMoodCause(new("damp", -15, 100));
                s.DefineMoodCause(new("heavy", -40, 100, RepeatMode: "stack", MaxStacks: 5));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1,
                    Stages:
                    [
                        new("elated", 70, 4, WarningAfterTicks: 0, ExitMorale: 65, Direction: "atOrAbove"),
                        new("pendingZero", 65, 10, WarningAfterTicks: 6, Direction: "atOrAbove")
                    ]));
                s.BeginDeltaFeed(new(IncludePrivate: true));
                s.RecordMoodCause(new("g1", 0, "alice", "joy"));
                s.AdvanceMood(new(4)); // morale 70 => elated warns, pendingZero enters pending
                s.SetMoodPolicy(new(4, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1,
                    Stages:
                    [
                        new("elated", 70, 4, WarningAfterTicks: 0, ExitMorale: 65, Direction: "atOrAbove"),
                        new("pendingZero", 65, 0, WarningAfterTicks: null, Direction: "atOrAbove")
                    ]));
                var pWarnings = s.PollDeltas().Entries.Where(e => e.SubjectId == "pendingZero" && e.Kind == "moodStageWarning").ToArray();
                var pEntered = s.PollDeltas().Entries.Where(e => e.SubjectId == "pendingZero" && e.Kind == "moodStageEntered").ToArray();
                Require(pWarnings.Length == 0 && pEntered.Length == 1,
                    $"Expected direct pending->active with 0 warnings, got warnings={pWarnings.Length}, entered={pEntered.Length}.");

                s.AdvanceMood(new(8)); // morale 80, elated entered at tick 8
                s.RecordMoodCause(new("d1", 8, "alice", "damp"));
                s.DefineMoodCause(new("nudge", +3, 100));
                s.RecordMoodCause(new("n1", 8, "alice", "nudge")); // target = 68 (above exitMorale 65)
                s.AdvanceMood(new(11)); // morale drops 80 -> 68 (> 65, stays active!)
                var st11 = s.AffectStatus(new("alice", 11)).Actors.Single().Stages!.Single(st => st.StageId == "elated");
                Require(st11.State == "active", $"Expected elated to remain active above exit hysteresis 65, got {st11.State}.");

                s.DefineMoodCause(new("chill", -3, 100));
                s.RecordMoodCause(new("d-ex", 11, "alice", "chill")); // target = 65 <= ExitMorale 65
                s.AdvanceMood(new(12)); // morale drops 68 -> 65, exits elated!
                var ex12 = s.AffectStatus(new("alice", 12)).Actors.Single().Stages!.Single(st => st.StageId == "elated");
                Require(ex12.State == "inactive", $"Expected elated exit at hysteresis 65, got {ex12.State}.");

                // Uncapped 3 stacks of -40 = -120 (< -100) must save and reopen cleanly, plus save advanceCache for tamper test!
                s.RecordMoodCause(new("h1", 12, "alice", "heavy"));
                s.RecordMoodCause(new("h2", 12, "alice", "heavy"));
                s.RecordMoodCause(new("h3", 12, "alice", "heavy"));
                s.AdvanceMood(new(13, EventId: "adv-13"));
                s.Save();
            }
            using (var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                var al = r.AffectStatus(new("alice", 13)).Actors.Single();
                Require(al.Reasons!.Single(x => x.Code == "heavy").Contribution == -120 && al.TargetMorale == 0,
                    "Expected stacked -120 daily mood contribution across save/reopen.");
            }

            // 4. Forged-digest Restore guards on forged LastReasons, over-max duration stack, and corrupt RecentAdvances.
            SaveEdits.Refuse(mf, slot, "no matching policy rule", doc =>
            {
                var actor = doc["affect"]!["daily"]!["actors"]![0]!.AsObject();
                var reasons = actor["lastReasons"]!.AsArray();
                reasons.Add(JsonSerializer.SerializeToNode(new MoodReasonView("forged_need", "need", +5), EngineSession.Json));
                actor["lastUncappedTargetMorale"] = actor["lastUncappedTargetMorale"]!.GetValue<int>() + 5;
                actor["lastTargetMorale"] = Math.Clamp(actor["lastUncappedTargetMorale"]!.GetValue<int>(), 0, 100);
                ForgeDailyDigest(doc);
            }, seal: true);

            SaveEdits.Refuse(mf, slot, "Invalid saved cause stack", doc =>
            {
                var bucket = doc["affect"]!["daily"]!["actors"]![0]!["activeCauses"]![0]!.AsObject();
                var sk = bucket["stacks"]![0]!.AsObject();
                sk["untilTick"] = sk["appliedTick"]!.GetValue<long>() + 10_000_001L;
                ForgeDailyDigest(doc);
            }, seal: true);

            SaveEdits.Refuse(mf, slot, "Invalid cached mood advance view", doc =>
            {
                doc["affect"]!["daily"]!["recentAdvances"]![0]!["actorsEvaluated"] = -1;
                ForgeDailyDigest(doc);
            }, seal: true);
        }
    }

    private static void CheckRound2ChallengerRegressions(string root)
    {
        // 1. Single-target RecordMoodCause hitting 64-cause cap must not advance actor ahead of daily.Tick or brick saves.
        {
            string slot = Path.Combine(root, "r2-single-cap.sim");
            var mf = Manifest("r2-single-cap");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("a", "a", "person"));
                s.BindActor(new("b", "b", "person"));
                s.DefineMoodCause(new("pos", +10, 100));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1));
                for (int i = 0; i < 64; i++)
                {
                    s.DefineMoodCause(new($"c{i}", +1, 100));
                    s.RecordMoodCause(new($"mc{i}", 0, "a", $"c{i}"));
                }
                s.AdvanceMood(new(5, ActorIds: ["b"])); // daily.Tick == 5 while a.LastMoodTick == 0
                s.DefineMoodCause(new("extra", +1, 100));
                Reject<InvalidOperationException>(() => s.RecordMoodCause(new("over", 5, "a", "extra")), "The limit 'activeMoodCauses' of actor 'a' is reached: 64.");
                Require(s.AffectStatus(new("a", 5)).Actors.Single().Reasons!.Length == 64, "Failed cause mutated active count.");
                s.Save();
            }
            using var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot));
            Require(r.AffectStatus(new("a", 5)).Actors.Single().Reasons!.Length == 64, "Reopen after failed 65th cause failed.");
        }

        // 2. Same-tick need change + FreezeActorAt + departed owner vs outsider/ReadAccount consistency after cause expiry.
        {
            string slot = Path.Combine(root, "r2-freeze-view.sim");
            var mf = Manifest("r2-freeze", ["memory", "retrieval", "social", "behavior"],
                ["witnesses", "opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
            s.BindActor(new("gone", "gone", "person", Capabilities: ["witness"]));
            s.BindActor(new("stay", "stay", "person", Capabilities: ["witness"]));
            s.RecordLifecycle(new("lc-gone", 0, "gone", "arrive", HomeSite: "hub"));
            s.DefineNeed(new("rest", 100, 0));
            s.AddNeed(new("gone", "rest", 20));
            s.DefineMoodCause(new("pub_good", +15, 3, Private: false));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                NeedRules: [new("rest", 0, 50, -25), new("rest", 60, 100, +10)]));
            long b = 0;
            AdvanceExact(s, 2, ref b);
            s.RecordMoodCause(new("pg-2", 2, "gone", "pub_good")); // expires at 5
            s.ReportNeedDelta(new(mf.World, "r2-nd", "gone", "rest", +60, 2, "test", "restored"));
            s.RecordLifecycle(new("die-gone", 2, "gone", "death"));

            var own2 = s.AffectStatus(new("gone", 2, ListenerId: "gone")).Actors.Single();
            var peer2 = s.AffectStatus(new("gone", 2, ListenerId: "stay")).Actors.Single();
            Require(own2.TargetMorale == 65 && peer2.TargetMorale == 65 &&
                    own2.Reasons!.Single().Code == "pub_good" && peer2.Reasons!.Single().Code == "pub_good",
                $"Departed own/peer diverged at freeze tick 2: own=({own2.TargetMorale},{own2.Reasons!.Length}) peer=({peer2.TargetMorale},{peer2.Reasons!.Length}).");

            AdvanceExact(s, 10, ref b);
            s.AdvanceMood(new(10));
            var own10 = s.AffectStatus(new("gone", 10, ListenerId: "gone")).Actors.Single();
            var peer10 = s.AffectStatus(new("gone", 10, ListenerId: "stay")).Actors.Single();
            var ra10 = s.ReadAccount(new("gone", 10, new("persona", "affect/gone/summary"), ListenerId: "stay"));
            Require(own10.TargetMorale == 65 && peer10.TargetMorale == 65 &&
                    own10.Reasons!.Single().Code == "pub_good" && peer10.Reasons!.Single().Code == "pub_good" &&
                    ra10.Text.Contains("pub_good(+15)", StringComparison.Ordinal),
                $"Departed own/peer/ReadAccount diverged after cause expiry: peerTarget={peer10.TargetMorale}, text='{ra10.Text}'.");
        }

        // 3. Atomic RecordLifecycle("death") rollback when loss spread hits survivor at 64 active causes, plus exact EventId retry.
        {
            string slot = Path.Combine(root, "r2-death-atomic.sim");
            var mf = Manifest("r2-death-atom", ["social"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("victim", "victim", "person"));
            s.BindActor(new("bestie", "bestie", "person"));
            s.RecordLifecycle(new("lc-v", 0, "victim", "arrive", HomeSite: "hub"));
            s.RecordLifecycle(new("lc-b", 0, "bestie", "arrive", HomeSite: "hub"));
            s.RecordSocial(new("h-vb", 0, "victim", "help", Other: "bestie"));
            s.DefineMoodCause(new("bereaved", -30, 50));
            s.DefineMoodCause(new("short_c", +1, 2));
            s.SetMoodPolicy(new(0, LossSpread: new("bereaved", CloseFriendAffinity: 10, CloseFriendTrust: 60)));
            s.RecordMoodCause(new("mc-short", 0, "bestie", "short_c")); // expires at tick 2
            for (int i = 1; i < 64; i++)
            {
                s.DefineMoodCause(new($"c{i}", +1, 100));
                s.RecordMoodCause(new($"mc{i}", 0, "bestie", $"c{i}"));
            }
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("die-v", 1, "victim", "death")), "The limit 'activeMoodCauses' of actor 'bestie' is reached: 64.");
            Require(s.LifecycleStatus(new("victim")).Actors.Single().Status == "active",
                "Failed loss spread half-committed victim death.");

            // At tick 2 short_c has expired, so retrying exact same EventId succeeds!
            Require(s.RecordLifecycle(new("die-v", 2, "victim", "death")), "Expected die-v retry after short_c expiry to apply.");
            Require(s.AffectStatus(new("bestie", 2)).Actors.Single().Reasons!.Any(r => r.Code == "bereaved" && r.Source == "loss"),
                "Retry did not apply loss spread onto bestie.");
        }

        // 4. Defensive copies on AdvanceMood / SetMoodPolicy and 256-char NeedId implicit code roundtrip.
        {
            string slot = Path.Combine(root, "r2-clone-longneed.sim");
            string longNeed = new string('n', 256);
            var mf = Manifest("r2-clone", ["behavior"], ["opportunities", "actionOutcomes"]);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("a", "a", "person"));
                s.DefineNeed(new(longNeed, 100, 0));
                s.AddNeed(new("a", longNeed, 10));
                var rules = new MoodNeedRule[] { new(longNeed, 0, 50, -15) };
                s.SetMoodPolicy(new(0, NeedRules: rules));
                rules[0] = new(longNeed, 0, 50, +99);

                var adv = s.AdvanceMood(new(0, ActorIds: ["a"], EventId: "adv-clone"));
                var origReason = adv.Actors[0].Reasons[0];
                adv.Actors[0].Reasons[0] = new("tampered", "cause", +50);
                adv.Actors[0] = null!;

                var replay = s.AdvanceMood(new(0, ActorIds: ["a"], EventId: "adv-clone"));
                Require(!replay.Applied && replay.ActorsEvaluated == 1 && replay.Actors.Length == 0,
                    $"Expected compact AdvanceMood replay with empty Actors, got applied={replay.Applied}, evaluated={replay.ActorsEvaluated}, actors={replay.Actors.Length}.");
                s.Save();
            }
            using var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot));
            Require(r.AffectStatus(new("a", 0)).Actors.Single().TargetMorale == 35,
                "256-char NeedId or cloned NeedRules failed OpenVerified roundtrip.");
        }
    }

    private static void CheckRound3ChallengerRegressions(string root)
    {
        // 1. migrate -> arrive re-entry clears Departed, re-anchors without absence drift, restores BeforeNeedMutation and later death freeze,
        //    and blocks migrate ahead of behavior.Now when daily policy is active.
        {
            string slot = Path.Combine(root, "r3-migrate-arrive.sim");
            var mf = Manifest("r3-mig", ["social", "behavior"], ["opportunities", "actionOutcomes"]);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                s.BindActor(new("m", "m", "person"));
                s.BindActor(new("p", "p", "person"));
                s.BindActor(new("pre", "pre", "person"));
                s.RecordLifecycle(new("lc-m", 0, "m", "arrive", HomeSite: "hub"));
                s.RecordLifecycle(new("lc-pre", 0, "pre", "arrive", HomeSite: "hub"));
                s.DefineNeed(new("rest", 100, 0));
                s.AddNeed(new("m", "rest", 20));
                s.AddNeed(new("p", "rest", 80));
                s.AddNeed(new("pre", "rest", 20));
                s.DefineMoodCause(new("temp", +10, 4, Private: false));
                long b = 0;
                AdvanceExact(s, 1, ref b);
                s.RecordLifecycle(new("mig-pre", 1, "pre", "migrate", HomeSite: "hub"));
                AdvanceExact(s, 2, ref b);

                // Policy configured after "pre" already migrated at tick 1.
                s.SetMoodPolicy(new(2, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                    NeedRules: [new("rest", 0, 50, -25), new("rest", 60, 100, +10)]));
                s.RecordMoodCause(new("tmp-m", 2, "m", "temp")); // expires at 6
                // Reject migrate ahead of behavior.Now when daily policy is active.
                Reject<ArgumentException>(() => s.RecordLifecycle(new("mig-ahead", 5, "m", "migrate", HomeSite: "hub")),
                    "clock conflicts");

                AdvanceExact(s, 4, ref b);
                s.AdvanceMood(new(4)); // m target = 50-25+10 = 35; morale: 50 -> 46
                Require(s.AffectStatus(new("m", 4)).Actors.Single().Morale == 46, "Expected m=46 at tick 4.");
                s.RecordLifecycle(new("mig-m", 4, "m", "migrate", HomeSite: "hub"));

                AdvanceExact(s, 10, ref b);
                s.AdvanceMood(new(10));
                Require(s.AffectStatus(new("m", 10)).Actors.Single().Morale == 46, "Migrated actor drifted while away.");

                // Both "m" and "pre" return at tick 10!
                s.RecordLifecycle(new("arr-m", 10, "m", "arrive", HomeSite: "hub"));
                s.RecordLifecycle(new("arr-pre", 10, "pre", "arrive", HomeSite: "hub"));

                var mOwn10 = s.AffectStatus(new("m", 10, ListenerId: "m")).Actors.Single();
                var mPeer10 = s.AffectStatus(new("m", 10, ListenerId: "p")).Actors.Single();
                Require(mOwn10.Morale == 46 && mOwn10.TargetMorale == 25 && mPeer10.TargetMorale == 25 &&
                        mOwn10.Reasons!.Single().Code == "need:rest:0-50" && mPeer10.Reasons!.Single().Code == "need:rest:0-50",
                    $"Re-entered own/peer mismatch at tick 10: own=({mOwn10.Morale},{mOwn10.TargetMorale},{mOwn10.Reasons!.Length}) peer=({mPeer10.TargetMorale},{mPeer10.Reasons!.Length}).");

                AdvanceExact(s, 12, ref b);
                s.ReportNeedDelta(new(mf.World, "nd-m12", "m", "rest", +60, 12, "test", "fed")); // syncs [10,12]: 46 -> 42; target flips to 60!
                s.AdvanceMood(new(12));
                var m12 = s.AffectStatus(new("m", 12, ListenerId: "p")).Actors.Single();
                Require(m12.Morale == 42 && m12.TargetMorale == 60 && s.AffectStatus(new("pre", 12)).Actors.Single().Morale == 46,
                    $"Post-arrival sync/pre-policy drift mismatch: m12=({m12.Morale},{m12.TargetMorale}), pre12={s.AffectStatus(new("pre", 12)).Actors.Single().Morale}.");

                // Returned actor later dies at tick 14: FreezeActorAt must NOT skip due to stale Departed flag!
                AdvanceExact(s, 14, ref b);
                s.RecordLifecycle(new("die-m", 14, "m", "death", HomeSite: "hub"));
                var mDeadOwn = s.AffectStatus(new("m", 14, ListenerId: "m")).Actors.Single();
                var mDeadPeer = s.AffectStatus(new("m", 14, ListenerId: "p")).Actors.Single();
                Require(mDeadOwn.Morale == 46 && mDeadOwn.TargetMorale == 50 && mDeadPeer.TargetMorale == 50 &&
                        mDeadOwn.Reasons!.Length == 0 && mDeadPeer.Reasons!.Length == 0,
                    $"Post-return death freeze failed: own=({mDeadOwn.Morale},{mDeadOwn.TargetMorale},{mDeadOwn.Reasons!.Length}) peer=({mDeadPeer.TargetMorale},{mDeadPeer.Reasons!.Length}).");
                s.Save();
            }
            using var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot));
            Require(r.AffectStatus(new("m", 14)).Actors.Single().Morale == 46 &&
                    r.AffectStatus(new("pre", 14)).Actors.Single().Morale == 42,
                "Migrate->arrive roundtrip reopen failed.");
        }

        // 2. Caravan DispatchCaravan freeze + ArriveCaravan & ReportCaravanEvent("abort") re-anchor.
        {
            string slot = Path.Combine(root, "r3-caravan-mig.sim");
            var mf = Manifest("r3-caravan", ["behavior", "social", "network"], ["opportunities", "actionOutcomes"]);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.SetupAutonomy(new([new("alpha", [], [])], Execution: "host"));
                foreach (string a in new[] { "lead1", "lead2", "cm", "ab", "stay" })
                    s.BindActor(new(a, a, "person"));
                s.RecordLifecycle(new("lc-cm", 0, "cm", "arrive", HomeSite: "alpha"));
                s.RecordLifecycle(new("lc-ab", 0, "ab", "arrive", HomeSite: "alpha"));
                s.RecordLifecycle(new("lc-st", 0, "stay", "arrive", HomeSite: "alpha"));
                s.DefineNeed(new("rest", 100, 0));
                foreach (string a in new[] { "cm", "ab", "stay" })
                    s.AddNeed(new(a, "rest", 20));
                s.DefineSettlement(new("s-a", 0, "alpha"));
                s.DefineSettlement(new("s-b", 0, "beta"));
                s.DefineRoute(new("rt-1", 0, "r-ab", "alpha", "beta", LatencyTicks: 1, TravelTicks: 6));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                    NeedRules: [new("rest", 0, 50, -25)]));

                long b = 0;
                AdvanceExact(s, 2, ref b);
                s.AdvanceMood(new(2)); // cm=46, ab=46, stay=46
                s.DispatchCaravan(new("dc-1", 2, "c-1", "r-ab", "alpha", "beta", "lead1", MigrantIds: ["cm"]));
                s.DispatchCaravan(new("dc-2", 2, "c-2", "r-ab", "alpha", "beta", "lead2", MigrantIds: ["ab"]));

                AdvanceExact(s, 6, ref b);
                s.AdvanceMood(new(6)); // cm=46, ab=46, stay=38
                s.ReportCaravanEvent(new("ce-abort", 6, "c-2", "abort"));

                AdvanceExact(s, 8, ref b);
                s.AdvanceMood(new(8)); // ab resumed [6,8] -> 42; cm still 46; stay=34
                s.ArriveCaravan(new("ca-1", 8, "c-1"));

                AdvanceExact(s, 10, ref b);
                s.AdvanceMood(new(10)); // cm resumed [8,10] -> 42; ab -> 38; stay -> 30
                Require(s.AffectStatus(new("cm", 10)).Actors.Single().Morale == 42 &&
                        s.AffectStatus(new("ab", 10)).Actors.Single().Morale == 38 &&
                        s.AffectStatus(new("stay", 10)).Actors.Single().Morale == 30,
                    $"Caravan migrant mood mismatch: cm={s.AffectStatus(new("cm", 10)).Actors.Single().Morale}, ab={s.AffectStatus(new("ab", 10)).Actors.Single().Morale}, stay={s.AffectStatus(new("stay", 10)).Actors.Single().Morale}.");
                s.Save();
            }
            using var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot));
            Require(r.AffectStatus(new("cm", 10)).Actors.Single().Morale == 42, "Caravan reopen failed.");
        }
    }

    private static void CheckClaudeReviewRegressionsAndMutations(string root)
    {
        // 1. Private stages never leak via AffectStatus listener views, delta feeds, or SetMoodPolicy reconfiguration,
        //    and PublicStageStates survives persistence & tamper validation step-invariantly.
        {
            string slot = Path.Combine(root, "r4-private-stages.sim");
            var mf = Manifest("r4-priv-stg", ["social"]);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("alice", "alice", "person"));
                s.BindActor(new("bob", "bob", "person"));
                s.DefineMoodCause(new("secret_blow", -45, 50, Private: true));
                s.DefineMoodCause(new("public_dip", -35, 50, Private: false));
                s.SetMoodPolicy(new(0, BaselineMorale: 60, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1,
                    Stages:
                    [
                        new("breakdown", 25, 3, WarningAfterTicks: 0, ExitMorale: 30,
                            Options: [new("cry", BaseWeight: 100)])
                    ]));
                s.BeginDeltaFeed(new(256, IncludePrivate: false, Categories: ["affect"]));
                s.RecordMoodCause(new("mc-sec", 0, "alice", "secret_blow"));

                // Tick 7: Morale reaches 25 => warning; tick 10: Morale reaches 15 => active (cry).
                // PublicMorale stays 60 => listener must see breakdown inactive + 0 public deltas!
                s.AdvanceMood(new(10));
                var own10 = s.AffectStatus(new("alice", 10, ListenerId: "alice")).Actors.Single();
                var peer10 = s.AffectStatus(new("alice", 10, ListenerId: "bob")).Actors.Single();
                Require(own10.Morale == 15 && own10.TargetMorale == 15 &&
                        own10.Stages!.Single().State == "active" && own10.Stages!.Single().ChosenOptionId == "cry",
                    $"Owner breakdown stage mismatch: morale={own10.Morale}, stage={own10.Stages!.Single()}.");
                Require(peer10.Morale == 60 && peer10.TargetMorale == 60 && peer10.Reasons!.Length == 0 &&
                        peer10.Stages!.Single().State == "inactive" &&
                        peer10.Stages!.Single().EnteredAtTick == null &&
                        peer10.Stages!.Single().ChosenOptionId == null,
                    $"Listener saw secret breakdown stage: morale={peer10.Morale}, stage={peer10.Stages!.Single()}.");

                var pubDeltas = s.PollDeltas(new(0, 256)).Entries;
                Require(pubDeltas.Length == 0,
                    $"Public delta feed leaked private stage delta: {string.Join(",", pubDeltas.Select(d => $"{d.Kind}:{d.Private}:{d.Amount}"))}");

                // Switch delta feed to IncludePrivate: true on a fresh run / verify private deltas ARE recorded as Private: true,
                // and reconfigure SetMoodPolicy removing 'breakdown' -> exit delta must also be Private: true!
                s.EndDeltaFeed();
                s.BeginDeltaFeed(new(256, IncludePrivate: true, Categories: ["affect"]));
                s.SetMoodPolicy(new(10, BaselineMorale: 60, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1, Stages: []));
                var privExitDeltas = s.PollDeltas(new(0, 256)).Entries.Where(d => d.Kind == "moodStageExited").ToArray();
                Require(privExitDeltas.Length == 1 && privExitDeltas[0].Private && privExitDeltas[0].Amount == 15,
                    $"Removing secret stage must emit Private=true exit delta, got {privExitDeltas.Length}.");

                // Re-arm breakdown + public_dip on bob -> pure public cause emits Private: false deltas and visible listener stage!
                s.SetMoodPolicy(new(10, BaselineMorale: 60, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1,
                    Stages:
                    [
                        new("breakdown", 25, 2, WarningAfterTicks: 0, ExitMorale: 30,
                            Options: [new("cry", BaseWeight: 100)])
                    ]));
                s.RecordMoodCause(new("mc-pub-bob", 10, "bob", "public_dip")); // public target 25 => at 17 enters warning, at 19 active
                s.AdvanceMood(new(19));
                var bobPeer = s.AffectStatus(new("bob", 19, ListenerId: "alice")).Actors.Single();
                Require(bobPeer.Morale == 25 && bobPeer.Stages!.Single().State == "active" &&
                        bobPeer.Stages!.Single().ChosenOptionId == "cry",
                    $"Listener failed to see pure public stage: stage={bobPeer.Stages!.Single()}.");
                var bobDeltas = s.PollDeltas(new(0, 256)).Entries.Where(d => d.ActorId == "bob").ToArray();
                Require(bobDeltas.Any(d => d.Kind == "moodStageWarning" && !d.Private && d.Amount == 25) &&
                        bobDeltas.Any(d => d.Kind == "moodStageEntered" && !d.Private && d.Amount == 25),
                    "Pure public stage transition must emit Private=false deltas.");
                s.Save();
            }
            using (var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                var bobRe = r.AffectStatus(new("bob", 19, ListenerId: "alice")).Actors.Single();
                Require(bobRe.Stages!.Single().State == "active", "PublicStages lost across save/reopen.");
            }
            // Tampering PublicStageStates with forged digest is rejected on OpenVerified.
            SaveEdits.Refuse(mf, slot, "Invalid public stage", doc =>
            {
                doc["affect"]!["daily"]!["actors"]![0]!["publicStageStates"]![0]!["state"] = "forged";
                ForgeDailyDigest(doc);
            }, seal: true);
        }

        // Verify delta privacy when BOTH private and public trigger, plus step-invariance of Private: true stage deltas (1-tick vs jump).
        {
            string s1 = Path.Combine(root, "r4-priv-jump.sim");
            string s2 = Path.Combine(root, "r4-priv-step.sim");
            var mf = Manifest("r4-priv-step");
            foreach (var (slot, stepOne) in new[] { (s1, false), (s2, true) })
            {
                using var s = EngineSession.Connect(mf, slot);
                s.BindActor(new("a", "a", "person"));
                s.BindActor(new("v", "v", "person"));
                s.DefineMoodCause(new("sec", -45, 50, Private: true));
                s.SetMoodPolicy(new(0, BaselineMorale: 60, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1,
                    Stages: [new("breakdown", 25, 3, WarningAfterTicks: 0, Options: [new("cry", BaseWeight: 100)])]));
                s.BeginDeltaFeed(new(128, IncludePrivate: true, Categories: ["affect"]));
                s.RecordMoodCause(new("sec-0", 0, "a", "sec"));
                if (stepOne)
                {
                    for (long t = 1; t <= 10; t++) s.AdvanceMood(new(t));
                }
                else
                {
                    s.AdvanceMood(new(10));
                }
                var ds = s.PollDeltas(new(0, 128)).Entries;
                Require(ds.Any(d => d.Kind == "moodStageWarning" && d.Tick == 7 && d.Private && d.Amount == 25) &&
                        ds.Any(d => d.Kind == "moodStageEntered" && d.Tick == 10 && d.Private && d.Amount == 15 && d.ReferenceId == "cry"),
                    $"Private stage deltas mismatch (stepOne={stepOne}): {string.Join(",", ds.Select(d => $"{d.Kind}@{d.Tick}:{d.Private}:{d.Amount}"))}");
                var peer = s.AffectStatus(new("a", 10, ListenerId: "v")).Actors.Single();
                Require(peer.Morale == 60 && peer.Stages!.Single().State == "inactive", "Listener saw private stage.");
                s.Save();
            }
            var jA = SaveEdits.Read(s1)["affect"]!["daily"]!;
            var jB = SaveEdits.Read(s2)["affect"]!["daily"]!;
            Require(jA.ToJsonString() == jB.ToJsonString(), "Private stage 1-jump vs 1-tick daily snapshot diverged.");
        }

        // 2. Compact advanceMood receipts prevent save bloat with 40 actors across 60 days while preserving replay counts.
        {
            string slot = Path.Combine(root, "r4-compact-adv.sim");
            var mf = Manifest("r4-compact", encoding: "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                for (int i = 0; i < 40; i++)
                    s.BindActor(new($"a{i:D2}", $"a{i:D2}", "person"));
                s.SetMoodPolicy(new(0, BaselineMorale: 55, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                    Stages: [new("low", 40, 2, WarningAfterTicks: 0)]));
                for (long day = 1; day <= 30; day++)
                    s.AdvanceMood(new(day, EventId: $"adv-{day}"));
                s.Save();
            }
            long sizeDay30 = new FileInfo(slot).Length;
            using (var s = EngineSession.Connect(mf, slot))
            {
                for (long day = 31; day <= 60; day++)
                    s.AdvanceMood(new(day, EventId: $"adv-{day}"));
                var rep = s.AdvanceMood(new(60, EventId: "adv-60"));
                Require(!rep.Applied && rep.Tick == 60 && rep.ActorsEvaluated == 40 && rep.Actors.Length == 0,
                    $"Compact replay mismatch: applied={rep.Applied}, eval={rep.ActorsEvaluated}, actors={rep.Actors.Length}.");
                Reject<InvalidOperationException>(() => s.AdvanceMood(new(60, ActorIds: ["a00"], EventId: "adv-60")),
                    "already identifies a different");
                s.Save();
            }
            long sizeDay60 = new FileInfo(slot).Length;
            Require(sizeDay60 < 250_000 && sizeDay60 - sizeDay30 < 60_000,
                $"advanceMood receipts bloated save: day30={sizeDay30} bytes, day60={sizeDay60} bytes.");
        }

        // 3. Legacy recordAffect & supportAffect contribute additive 'affect:morale' reasons (with privacy, mid-stream sync, and step-invariance).
        {
            string sJump = Path.Combine(root, "r4-legacy-jump.sim");
            string sStep = Path.Combine(root, "r4-legacy-step.sim");
            var mf = Manifest("r4-leg-aff", ["memory", "social"], ["witnesses"]);
            foreach (var (slot, stepOne) in new[] { (sJump, false), (sStep, true) })
            {
                using var s = EngineSession.Connect(mf, slot);
                s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]));
                s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
                s.BindActor(new("pal", "pal", "person", Capabilities: ["witness"]));
                s.RecordSocial(new("trust-pa", 0, "alice", "help", Other: "pal"));
                s.RecordSocial(new("trust-pa2", 0, "alice", "help", Other: "pal"));
                s.RecordSocial(new("trust-pa3", 0, "alice", "help", Other: "pal"));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1));
                s.Observe(new("o-hard", 0, "Rough winter morning.", ["alice"], Kind: "hardship"));
                s.Observe(new("o-priv", 0, "Secret setback.", ["bob"], Kind: "hardship"));

                // Policy active: recordAffect(hardship, intensity: 3) takes target to 32 (-18), decaying +1/tick!
                s.RecordAffect(new("af-a", 0, "alice", "hardship", "o-hard", Intensity: 3));
                s.RecordAffect(new("af-b", 0, "bob", "hardship", "o-priv", Intensity: 3, Private: true));
                var a0 = s.AffectStatus(new("alice", 0, ListenerId: "alice")).Actors.Single();
                Require(a0.TargetMorale == 32 && a0.Stress == 30 &&
                        a0.Reasons!.Single(r => r.Source == "affect").Code == "affect:morale" &&
                        a0.Reasons!.Single(r => r.Source == "affect").Contribution == -18 &&
                        a0.Reasons!.Single(r => r.Source == "affect").UntilTick == 18,
                    $"Legacy recordAffect under policy failed: target={a0.TargetMorale}, reasons={a0.Reasons!.Length}.");

                // Private recordAffect moves owner's target (32) and morale, while peer sees baseline 50 & empty reasons!
                var bOwn = s.AffectStatus(new("bob", 0, ListenerId: "bob")).Actors.Single();
                var bPeer = s.AffectStatus(new("bob", 0, ListenerId: "alice")).Actors.Single();
                Require(bOwn.TargetMorale == 32 && bPeer.TargetMorale == 50 && bPeer.Reasons!.Length == 0,
                    $"Private recordAffect leaked to listener: own={bOwn.TargetMorale}, peer={bPeer.TargetMorale}.");

                if (stepOne)
                {
                    for (long t = 1; t <= 4; t++) s.AdvanceMood(new(t));
                }
                else
                {
                    s.AdvanceMood(new(4));
                }
                // supportAffect(+12 morale) at tick 4 settles [0, 4] before adding +12 on top of decayed -14 => -2!
                s.SupportAffect(new("sup-a", 4, "pal", "alice", Strength: 2));
                var a4 = s.AffectStatus(new("alice", 4, ListenerId: "alice")).Actors.Single();
                Require(a4.TargetMorale == 48 && a4.Reasons!.Single().Contribution == -2,
                    $"Post-support daily reason mismatch: target={a4.TargetMorale}, contrib={a4.Reasons!.SingleOrDefault()?.Contribution}.");

                if (stepOne)
                {
                    for (long t = 5; t <= 6; t++) s.AdvanceMood(new(t));
                }
                else
                {
                    s.AdvanceMood(new(6));
                }
                var a6 = s.AffectStatus(new("alice", 6)).Actors.Single();
                Require(a6.Morale == 46 && a6.TargetMorale == 50,
                    $"Expected alice midpoint recovery morale=46, target=50 at tick 6, got ({a6.Morale},{a6.TargetMorale}).");

                if (stepOne)
                {
                    for (long t = 7; t <= 12; t++) s.AdvanceMood(new(t));
                }
                else
                {
                    s.AdvanceMood(new(12));
                }
                s.Save();
            }
            using (var rJ = EngineSession.OpenVerified(mf, sJump, CheckpointDigestHex(sJump)))
            using (var rS = EngineSession.OpenVerified(mf, sStep, CheckpointDigestHex(sStep)))
            {
                var vj = rJ.AffectStatus(new("alice", 12)).Actors.Single();
                var vs = rS.AffectStatus(new("alice", 12)).Actors.Single();
                Require(vj.Morale == vs.Morale && vj.TargetMorale == vs.TargetMorale && vj.Morale == 50 && vj.TargetMorale == 50,
                    $"Legacy+daily 1-jump vs 1-tick diverged: j=({vj.Morale},{vj.TargetMorale}), s=({vs.Morale},{vs.TargetMorale}).");
                var vbOwn = rJ.AffectStatus(new("bob", 12, ListenerId: "bob")).Actors.Single();
                var vbPeer = rJ.AffectStatus(new("bob", 12, ListenerId: "alice")).Actors.Single();
                Require(vbOwn.Morale < 50 && vbPeer.Morale == 50,
                    $"Private recordAffect bled into PublicMorale: own={vbOwn.Morale}, peer={vbPeer.Morale}.");
            }
            // Tampered affect:morale contribution in LastReasons rejected on OpenVerified.
            SaveEdits.Refuse(mf, sJump, "disagrees with affect state", doc =>
            {
                var bobNode = doc["affect"]!["daily"]!["actors"]!.AsArray().First(n => n!["actorId"]!.GetValue<string>() == "bob")!.AsObject();
                var reasons = bobNode["lastReasons"]!.AsArray();
                reasons[0]!["contribution"] = -99;
                bobNode["lastUncappedTargetMorale"] = 50 - 99;
                bobNode["lastTargetMorale"] = 0;
                ForgeDailyDigest(doc);
            }, seal: true);
        }

        // 4. Planted mutations #1-#3: settling mood before need mutation in AddNeed, ResolveAction, and ReconcileNeedLevel.
        {
            string slot = Path.Combine(root, "r4-settle-hooks.sim");
            var mf = Manifest("r4-hooks", ["behavior"], ["opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("clk", "clk", "person"));
            s.BindActor(new("addA", "addA", "person"));
            s.BindActor(new("resA", "resA", "person"));
            s.BindActor(new("recA", "recA", "person"));
            s.DefineNeed(new("rest", 100, 0));
            s.DefineResource(new("bed", 10));
            s.DefineAction(new("sleep", 1, "bed", 1, 5, [new("rest", 60)]));
            s.SupplyTarget(new("bed-1", "bed", 10, 1));
            s.AddNeed(new("clk", "rest", 50));
            s.AddNeed(new("resA", "rest", 20));
            s.AddNeed(new("recA", "rest", 20));
            // Policy: baseline 70 without rest; rest 0..50 (-45 => target 25); rise 1/tick, fall 2/tick.
            s.SetMoodPolicy(new(0, BaselineMorale: 70, RisePerWindow: 1, FallPerWindow: 2, SpeedWindowTicks: 1,
                NeedRules: [new("rest", 0, 50, -45)]));

            // At tick 0: resA starts sleep (due at tick 5).
            var ch0 = s.ChooseAction(new("resA", 1, 0, [new("bed-1", 0)]));
            Require(ch0.State == "pending" && ch0.Intent != null, "Expected pending sleep action.");

            // Advance Behavior clock to tick 5 WITHOUT calling AdvanceMood(5) first:
            s.ChooseAction(new("clk", 1, 5, []));
            // At tick 5:
            // - addA gets AddNeed("rest", 10): settles [0, 5] at target 70 (stays 70), then drops target to 25 => [5, 10] falls 70 -> 60!
            // - resA gets ResolveAction(success -> rest=80): settles [0, 5] at target 25 (70 -> 60), then rises toward 70 => [5, 10] rises 60 -> 65!
            // - recA gets ReconcileNeedLevel(80): settles [0, 5] at target 25 (70 -> 60), then rises toward 70 => [5, 10] rises 60 -> 65!
            s.AddNeed(new("addA", "rest", 10));
            s.ResolveAction(new("resA", ch0.Intent!.IntentId, 5, true));
            s.ReconcileNeedLevel(new("r4-hooks", "recA", "rest", 80, 1, 5, "host", "rested"));

            s.ChooseAction(new("clk", 2, 10, []));
            s.AdvanceMood(new(10));
            int mAdd = s.AffectStatus(new("addA", 10)).Actors.Single().Morale;
            int mRes = s.AffectStatus(new("resA", 10)).Actors.Single().Morale;
            int mRec = s.AffectStatus(new("recA", 10)).Actors.Single().Morale;
            // Without settle hooks, AddNeed would yield 50, and Resolve & Reconcile would yield 70!
            Require(mAdd == 60, $"AddNeed missed BeforeNeedMutation settle: expected 60, got {mAdd}.");
            Require(mRes == 65, $"ResolveAction missed BeforeNeedMutation settle: expected 65, got {mRes}.");
            Require(mRec == 65, $"ReconcileNeedLevel missed BeforeNeedMutation settle: expected 65, got {mRec}.");
        }

        // 5. Planted mutation #4: decisions use daily mood (both Discretionary AffectState AND Behavior/Deliberation AffectBias).
        {
            string slotDis = Path.Combine(root, "r4-decisions-dis.sim");
            var mfDis = Manifest("r4-dec", ["social", "behavior", "deliberation"], ["opportunities", "actionOutcomes"]);
            using (var s = EngineSession.Connect(mfDis, slotDis))
            {
                s.SetupAutonomy(new([new("plaza", [], ["t-care"]) { Tags = ["plaza"] }], Execution: "host"));
                s.BindActor(new("clk", "clk", "person"));
                s.BindActor(new("happy", "happy", "person"));
                s.BindActor(new("glum", "glum", "person"));
                s.DefineNeed(new("rest", 100, 0));
                s.DefineResource(new("kit", 10));
                s.DefineAction(new("tend", 1, "kit", 1, 1, [new("rest", 1)]) { Discretionary = true });
                s.DefineAction(new("nap", 1, "kit", 1, 1, [new("rest", 20)]));
                s.SupplyTarget(new("t-care", "kit", 10, 1));
                s.AddNeed(new("clk", "rest", 100));
                s.AddNeed(new("happy", "rest", 100));
                s.AddNeed(new("glum", "rest", 100));
                s.EnrollActor(new("clk", "plaza"));

                s.DefineMoodCause(new("elate", +50, 100));
                s.DefineMoodCause(new("bleak", -50, 100));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1));
                s.RecordMoodCause(new("mc-hap", 0, "happy", "elate"));
                s.RecordMoodCause(new("mc-glm", 0, "glum", "bleak"));

                long b = 0;
                AdvanceExact(s, 10, ref b); // happy morale=100, glum morale=0 (with zero legacy recordAffect calls!)
                s.AdvanceMood(new(10));
                var discPol = new DiscretionaryPolicy(Enabled: true, Cooldown: 1, DwellTicks: 1, SocialWeight: 0,
                    GatheringWeight: 100, SelfMaintenanceWeight: 130, GatheringTags: ["plaza"]);
                s.EnrollActor(new("happy", "plaza") { Discretionary = discPol });
                s.EnrollActor(new("glum", "plaza") { Discretionary = discPol });
                s.BeginDeltaFeed(new(128, Categories: ["behavior"]));
                AdvanceExact(s, 11, ref b);
                var started = s.PollDeltas(new(0, 128)).Entries.Where(d => d.Kind == "discretionaryStarted").ToDictionary(d => d.ActorId!);
                Require(started["happy"].SubjectId == "gathering" && started["glum"].SubjectId == "selfMaintenance",
                    $"Discretionary ignored daily mood: happy={started.GetValueOrDefault("happy")?.SubjectId}, glum={started.GetValueOrDefault("glum")?.SubjectId}.");
            }

            // Host-directed Behavior.ChooseAction & Deliberation.PrepareDecision reflect daily QuickMorale in AffectBias (ScoreMultiplierBps).
            string slotCh = Path.Combine(root, "r4-decisions-choose.sim");
            var mfCh = Manifest("r4-dec-ch", ["behavior", "deliberation"], ["opportunities", "actionOutcomes"]);
            using var sc = EngineSession.Connect(mfCh, slotCh);
            sc.BindActor(new("clk", "clk", "person"));
            sc.BindActor(new("chHappy", "chHappy", "person"));
            sc.BindActor(new("chGlum", "chGlum", "person"));
            sc.DefineNeed(new("rest", 100, 0));
            sc.DefineResource(new("kit", 10));
            sc.DefineAction(new("nap", 1, "kit", 1, 1, [new("rest", 20)]));
            sc.SupplyTarget(new("t-care", "kit", 10, 1));
            sc.AddNeed(new("clk", "rest", 50));
            sc.AddNeed(new("chHappy", "rest", 50));
            sc.AddNeed(new("chGlum", "rest", 50));
            sc.DefineMoodCause(new("elate", +50, 100));
            sc.DefineMoodCause(new("bleak", -50, 100));
            sc.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1));
            sc.RecordMoodCause(new("mc-chap", 0, "chHappy", "elate"));
            sc.RecordMoodCause(new("mc-cglm", 0, "chGlum", "bleak"));
            sc.ChooseAction(new("clk", 1, 10, []));
            sc.AdvanceMood(new(10));

            var chH = sc.ChooseAction(new("chHappy", 1, 10, [new("t-care", 0)]));
            var chG = sc.ChooseAction(new("chGlum", 1, 10, [new("t-care", 0)]));
            var pktH = sc.PrepareDecision(new("chHappy", 10));
            var pktG = sc.PrepareDecision(new("chGlum", 10));
            Require(chH.Intent!.Score > chG.Intent!.Score &&
                    pktH.LegalMoves.Single().DeterministicScore > pktG.LegalMoves.Single().DeterministicScore,
                $"AffectBias ignored daily mood: choose=({chH.Intent.Score},{chG.Intent.Score}) pkt=({pktH.LegalMoves[0].DeterministicScore},{pktG.LegalMoves[0].DeterministicScore}).");
        }

        // 6. Planted mutation #5: tick a need leaves its band (dtExit) is an exact evaluation knot.
        {
            string sJump = Path.Combine(root, "r4-dtexit-jump.sim");
            string sStep = Path.Combine(root, "r4-dtexit-step.sim");
            var mf = Manifest("r4-dtexit", ["behavior"], ["opportunities", "actionOutcomes"]);
            foreach (var (slot, stepOne) in new[] { (sJump, false), (sStep, true) })
            {
                using var s = EngineSession.Connect(mf, slot);
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                s.BindActor(new("a", "a", "person"));
                s.DefineNeed(new("rest", 100, 5));
                s.AddNeed(new("a", "rest", 70)); // exits [40, 80] after tick 6 (at tick 7 level=35)
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 4, FallPerWindow: 4, SpeedWindowTicks: 1,
                    NeedRules: [new("rest", 40, 80, +30)]));
                long b = 0;
                if (stepOne)
                {
                    for (long t = 1; t <= 14; t++)
                    {
                        AdvanceExact(s, t, ref b);
                        s.AdvanceMood(new(t));
                    }
                }
                else
                {
                    AdvanceExact(s, 14, ref b);
                    s.AdvanceMood(new(14));
                }
                var a14 = s.AffectStatus(new("a", 14)).Actors.Single();
                Require(a14.Morale == 50 && a14.TargetMorale == 50,
                    $"Need band exit knot missed (stepOne={stepOne}): expected morale=50, got {a14.Morale}.");
                s.Save();
            }
            var dJ = SaveEdits.Read(sJump)["affect"]!["daily"]!;
            var dS = SaveEdits.Read(sStep)["affect"]!["daily"]!;
            Require(dJ.ToJsonString() == dS.ToJsonString(), "dtExit single-jump vs 1-tick daily snapshot diverged.");
        }

        // 7. Planted mutations #6 & #7: direction flip clears MoveAccumulator, and PublicMorale preserves PublicMoveAccumulator.
        {
            string slot = Path.Combine(root, "r4-accumulators.sim");
            var mf = Manifest("r4-acc");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("a", "a", "person"));
                s.BindActor(new("b", "b", "person"));
                s.BindActor(new("v", "v", "person"));
                s.DefineMoodCause(new("up", +20, 3, Private: false));
                s.DefineMoodCause(new("down", -20, 10, Private: false));
                s.DefineMoodCause(new("pubUp", +20, 10, Private: false));
                s.DefineMoodCause(new("privDown", -40, 10, Private: true));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 3, FallPerWindow: 3, SpeedWindowTicks: 10));

                // Actor 'a': rises [0, 3] => acc=9, dir=+1, morale=50. Then 'up' expires & 'down' starts at tick 3!
                s.RecordMoodCause(new("mc-a-up", 0, "a", "up"));
                // Actor 'b': public +20, private -40 => AdvanceMood(2) reaches pubAcc=6, save/reopen, then AdvanceMood(4) reaches pubMorale=51!
                s.RecordMoodCause(new("mc-b-pub", 0, "b", "pubUp"));
                s.RecordMoodCause(new("mc-b-prv", 0, "b", "privDown"));

                s.AdvanceMood(new(2));
                s.Save();
            }
            using (var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                r.AdvanceMood(new(3));
                r.RecordMoodCause(new("mc-a-dn", 3, "a", "down"));
                r.AdvanceMood(new(4));
                var a4 = r.AffectStatus(new("a", 4)).Actors.Single();
                var b4Peer = r.AffectStatus(new("b", 4, ListenerId: "v")).Actors.Single();
                Require(a4.Morale == 50, $"Direction change failed to clear MoveAccumulator: expected 50 at tick 4, got {a4.Morale}.");
                Require(b4Peer.Morale == 51, $"PublicMorale lost PublicMoveAccumulator across step/save: expected 51, got {b4Peer.Morale}.");
                r.AdvanceMood(new(7));
                Require(r.AffectStatus(new("a", 7)).Actors.Single().Morale == 49, "Expected a=49 by tick 7 after full fall window.");
            }
        }

        // 8. Planted mutations #8 & #9: Disposition and Roles both determine stage ChosenOptionId (even with empty Tags).
        {
            string slot = Path.Combine(root, "r4-opt-disp-role.sim");
            var mf = Manifest("r4-opt", ["social"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("cautious", "cautious", "person", Roles: [], Tags: []));
            s.BindActor(new("bold", "bold", "person", Roles: [], Tags: []));
            s.BindActor(new("medic", "medic", "person", Roles: ["healer"], Tags: []));
            s.BindActor(new("guard", "guard", "person", Roles: ["warden"], Tags: []));
            s.RecordSocial(new("p-c", 0, "cautious", "personality") { Personality = new(Honesty: 50, SelfInterest: 50, Loyalty: 20, Caution: 90) });
            s.RecordSocial(new("p-b", 0, "bold", "personality") { Personality = new(Honesty: 50, SelfInterest: 50, Loyalty: 90, Caution: 10) });
            s.DefineMoodCause(new("shock", -20, 20));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                Stages:
                [
                    new("crisis", 45, 0, Options:
                    [
                        new("opt_hide", BaseWeight: 100, MinCaution: 70, DispositionBonus: 40),
                        new("opt_stand", BaseWeight: 100, MinLoyalty: 70, DispositionBonus: 40)
                    ]),
                    new("duty", 45, 0, Options:
                    [
                        new("opt_mend", BaseWeight: 100, PreferredTags: ["healer"], TagBonus: 50),
                        new("opt_patrol", BaseWeight: 100, PreferredTags: ["warden"], TagBonus: 50)
                    ])
                ]));
            foreach (string id in new[] { "cautious", "bold", "medic", "guard" })
                s.RecordMoodCause(new($"mc-{id}", 0, id, "shock"));
            s.AdvanceMood(new(3)); // morale 44 <= 45, both MinDuration 0 stages activate immediately!
            string cOpt = s.AffectStatus(new("cautious", 3)).Actors.Single().Stages!.Single(x => x.StageId == "crisis").ChosenOptionId!;
            string bOpt = s.AffectStatus(new("bold", 3)).Actors.Single().Stages!.Single(x => x.StageId == "crisis").ChosenOptionId!;
            string mOpt = s.AffectStatus(new("medic", 3)).Actors.Single().Stages!.Single(x => x.StageId == "duty").ChosenOptionId!;
            string gOpt = s.AffectStatus(new("guard", 3)).Actors.Single().Stages!.Single(x => x.StageId == "duty").ChosenOptionId!;
            Require(cOpt == "opt_hide" && bOpt == "opt_stand",
                $"Disposition option choice failed: cautious={cOpt}, bold={bOpt}.");
            Require(mOpt == "opt_mend" && gOpt == "opt_patrol",
                $"Role option choice failed: medic={mOpt}, guard={gOpt}.");
        }

        // 9. Per-(actor, tick) QuickMorale / QuickPublicMorale cache invalidation on future-tick warming + same-tick mutations vs cold-cache twin.
        {
            string slot = Path.Combine(root, "r4-quickcache.sim");
            var mf = Manifest("r4-qcache", ["memory", "retrieval", "social", "behavior", "deliberation"], ["witnesses", "opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            foreach (string id in new[] { "clk", "a", "c", "p" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.DefineNeed(new("rest", 100, 0));
            s.DefineResource(new("kit", 10));
            s.DefineAction(new("tend", 1, "kit", 1, 1, [new("rest", 20)]));
            s.SupplyTarget(new("t1", "kit", 10, 1));
            s.AddNeed(new("clk", "rest", 50));
            s.AddNeed(new("a", "rest", 20));
            s.AddNeed(new("c", "rest", 20));
            s.DefineMoodCause(new("boost", +50, 50));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                NeedRules: [new("rest", 0, 50, -25), new("rest", 60, 100, +30)]));

            s.ChooseAction(new("clk", 1, 2, []));
            s.AdvanceMood(new(2)); // a & c at tick 2: Morale = 46, target = 25

            // Warm quickCache[(a, 2)] at tick 2 while 'c' stays uncached!
            var warmA = s.PrepareDecision(new("a", 2));
            Require(warmA.LegalMoves!.Length == 1, "Expected legal move in warmA.");

            // Mutate BOTH a and c identically at tick 2 -> must invalidate quickCache[(a, 5)] cleanly.
            s.ReportNeedDelta(new(mf.World, "nd-a2", "a", "rest", +60, 2, "test", "fed"));
            s.ReportNeedDelta(new(mf.World, "nd-c2", "c", "rest", +60, 2, "test", "fed"));
            s.RecordMoodCause(new("mc-a2", 2, "a", "boost"));
            s.RecordMoodCause(new("mc-c2", 2, "c", "boost"));
            s.Observe(new("obs-a2", 2, "Good news a.", ["a"], Kind: "recognition"));
            s.Observe(new("obs-c2", 2, "Good news c.", ["c"], Kind: "recognition"));
            s.RecordAffect(new("af-a2", 2, "a", "recognition", "obs-a2", Intensity: 2));
            s.RecordAffect(new("af-c2", 2, "c", "recognition", "obs-c2", Intensity: 2));

            s.ChooseAction(new("clk", 2, 5, []));
            s.AdvanceMood(new(5));
            var pktA5 = s.PrepareDecision(new("a", 5));
            var pktC5 = s.PrepareDecision(new("c", 5));
            var chA5 = s.ChooseAction(new("a", 1, 5, [new("t1", 0)]));
            var chC5 = s.ChooseAction(new("c", 1, 5, [new("t1", 0)]));
            Require(pktA5.Affect!.Morale == 52 && pktC5.Affect!.Morale == 52 &&
                    pktA5.LegalMoves!.Single().DeterministicScore == pktC5.LegalMoves!.Single().DeterministicScore &&
                    chA5.Intent!.Score == chC5.Intent!.Score,
                $"Warmed cache disagreed with cold twin at tick 5: a=({pktA5.Affect!.Morale},{pktA5.LegalMoves![0].DeterministicScore},{chA5.Intent!.Score}) vs c=({pktC5.Affect!.Morale},{pktC5.LegalMoves![0].DeterministicScore},{chC5.Intent!.Score}).");
        }

        // 10. Round 1 Challenger regressions:
        //     (a) Configure disabling behavior invalidates quickCache so EvaluateCommand sees neutral morale (not stale need penalty).
        //     (b) Implicit AdvanceMood with > 4096 actors and EventId saves and reopens without hitting MaxActorsPerAdvance.
        {
            string slot = Path.Combine(root, "r4-chal-cfg-cache.sim");
            var mfFull = Manifest("r4-cfg", ["behavior", "command"], ["opportunities", "actionOutcomes"]);
            var mfNoBeh = Manifest("r4-cfg", ["command"]);
            using var s = EngineSession.Connect(mfFull, slot);
            s.BindActor(new("a", "a", "person", Affiliations: ["red"]));
            s.DefineNeed(new("rest", 100, 1));
            s.AddNeed(new("a", "rest", 80));
            s.DefineCommandGroup(new("ev-g1", 0, "g1", "a", AffiliationId: "red", Members: [new("a", "chief")]));
            s.SetStandingDirective(new("ev-sd1", 0, "dir1", "g1", "a", 1, "hold", Priority: 100,
                Triggers: [new("moraleBelow", 40, "regroup", Priority: 500)]));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                NeedRules: [new("rest", 0, 50, -30)]));

            var evWithBeh = s.EvaluateCommand(new("a", 40, "g1"));
            Require(evWithBeh.RecommendedAction == "regroup" && evWithBeh.ObservedValue == 30,
                $"Expected regroup at morale 30 with behavior enabled, got {evWithBeh}.");

            s.Configure(mfNoBeh);
            var evNoBeh = s.EvaluateCommand(new("a", 40, "g1"));
            Require(evNoBeh.RecommendedAction == "hold" && evNoBeh.TriggerMetric == null,
                $"Stale quickCache leaked behavior penalty after Configure disabled behavior: {evNoBeh}.");
        }
        {
            string slot = Path.Combine(root, "r4-chal-4097.sim");
            var mf = Manifest("r4-4097", encoding: "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                for (int i = 0; i < 4097; i++)
                {
                    string id = $"p{i:D4}";
                    s.BindActor(new(id, id, "person"));
                }
                s.SetMoodPolicy(new(0));
                var adv = s.AdvanceMood(new(1, EventId: "adv-big"));
                Require(adv.Applied && adv.ActorsEvaluated == 4097, $"Expected 4097 actors evaluated, got {adv.ActorsEvaluated}.");
                s.Save();
            }
            using var r = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot));
            var rep = r.AdvanceMood(new(1, EventId: "adv-big"));
            Require(!rep.Applied && rep.ActorsEvaluated == 4097 && rep.Actors.Length == 0,
                $"Expected 4097 compact replay after reopen, got applied={rep.Applied}, eval={rep.ActorsEvaluated}, actors={rep.Actors.Length}.");
        }
    }

    public static void Check(string directory)
    {
        CheckLegacyZeroDiffParity(directory);
        CheckNoBedDropAndRecoveryWithAdditiveReasons(directory);
        CheckThirtyDayNormalCareStability(directory);
        CheckSparseVsDenseInvarianceAndRepeatModes(directory);
        CheckStagesWarningsTraitsAndExitHysteresis(directory);
        CheckRelationWeightedLossSpread(directory);
        CheckPrivacyPersistenceForkParkedAndTamper(directory);
        CheckBehaviorNeedMutationHooks(directory);
        CheckPolicyUpdatesAndDepartedInvariants(directory);
        CheckOverflowHistoricalFallbackAndReplay(directory);
        CheckAtomicityStagesAndTamperGuards(directory);
        CheckRound2ChallengerRegressions(directory);
        CheckRound3ChallengerRegressions(directory);
        CheckClaudeReviewRegressionsAndMutations(directory);
        AffectDailyLifeRegressions.Run(directory);
        Console.WriteLine("PASS AffectDailyLife: parity, no-bed drop/recovery, 30-day stability, step invariance, repeat modes, stages+traits, relation-weighted loss, privacy, br1/br2 persistence, challenger regressions, and tamper guards.");
    }
}
