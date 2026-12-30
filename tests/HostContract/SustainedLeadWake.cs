#nullable enable
using System;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

internal static class SustainedLeadWakeContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest MakeManifest(string world, string? encoding = null) =>
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = encoding
        };

    private static string CheckpointDigestHex(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        Require(nl > 0 && raw.Length >= nl + 1 + 32, "Invalid checkpoint header.");
        return Convert.ToHexStringLower(raw.AsSpan(nl + 1, 32));
    }

    private static void PumpTick(EngineSession s, long tick, ref long batch) =>
        PumpTickFor(s, "a", tick, ref batch);

    private static void PumpTickFor(EngineSession s, string actorId, long tick, ref long batch)
    {
        while (true)
        {
            var adv = s.AdvanceAutonomy(new(tick, 16, ++batch));
            bool answered = false;
            foreach (var ev in adv.Events)
            {
                if (ev.Kind == "awaiting" && ev.Step != null)
                {
                    s.RespondAutonomy(new(ev.ActorId ?? actorId, ev.Step.Token, true));
                    answered = true;
                }
            }
            if (!answered && adv.CaughtUp) break;
        }
    }

    private static EngineSession CreateBaseWorld(
        string slot,
        string world,
        bool shelteredHome = false,
        int foodDecay = 0,
        bool addBreadAtHome = false,
        int dutyWeight = 1,
        string? encoding = null)
    {
        var s = EngineSession.Connect(MakeManifest(world, encoding), slot);
        s.DefineNeed(new("energy", 100, 0));
        s.DefineNeed(new("duty", 100, 0, Weight: dutyWeight));
        if (foodDecay > 0 || addBreadAtHome)
            s.DefineNeed(new("food", 100, foodDecay, Weight: 30));
        s.DefineResource(new("slot", 10));
        s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
        s.SupplyTarget(new("post", "slot", 5, 1));
        if (addBreadAtHome)
        {
            s.DefineResource(new("bread", 10));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
            s.SupplyTarget(new("loaf", "bread", 5, 1));
        }
        s.SetupAutonomy(new([
            new("home", ["yard"], addBreadAtHome ? ["loaf"] : []) { Sheltered = shelteredHome },
            new("yard", ["home"], ["post"])
        ], Execution: "host", Retention: 200));
        s.ReviseHabitat(new(1, "connect", "home", "yard", 5));
        s.ReviseHabitat(new(2, "connect", "yard", "home", 5));
        s.BindActor(new("hk-a", "a", "unit"));
        s.AddNeed(new("a", "energy", 20));
        s.AddNeed(new("a", "duty", 80));
        if (foodDecay > 0 || addBreadAtHome)
            s.AddNeed(new("a", "food", 90));
        s.EnrollActor(new("a", "home", 75));
        return s;
    }

    private static void TestScenarioA_PreExistingLeadWakesAndFulfills(string directory)
    {
        string slot = Path.Combine(directory, "slw-scen-a.sim");
        using var s = CreateBaseWorld(slot, "slw-a");
        s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
            [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
            Importance: 30, SafeToInterruptBeforeMin: true));
        s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
        s.ReportDirection(new("a", "duty-1", 1, 1, 0, 14, "yard", "post", "scout", "reported"));

        long batch = 0;
        var adv0 = s.AdvanceAutonomy(new(0, 16, ++batch));
        Require(adv0.Events.Any(e => e.Kind == "sustainedStart"), "Expected nap sustainedStart at t=0.");
        string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        var decEn = s.ReportSustainedActivity(new("slw-a", "ev-en", "a", occId, "nap", "entered", 0));
        Require(decEn.Decision == "continue" && s.ReadAutonomy(new("a")).Actor!.Due == 5,
            $"Expected entered nap to wake at depart tick 5, got Due={s.ReadAutonomy(new("a")).Actor!.Due}.");

        long turnsAfterEnter = s.ReadAutonomy(new("a")).Actor!.Turns;
        for (int t = 1; t <= 4; t++)
        {
            var advIdle = s.AdvanceAutonomy(new(t, 16, ++batch));
            Require(advIdle.Events.Length == 0 && advIdle.CaughtUp, $"Expected no wake events before t=5, got t={t}.");
        }
        Require(s.ReadAutonomy(new("a")).Actor!.Turns == turnsAfterEnter,
            "Occupied actor must not spin before departure tick 5.");

        var adv5 = s.AdvanceAutonomy(new(5, 16, ++batch));
        Require(adv5.Events.All(e => e.Kind is not ("seek" or "act")), "Must not seek while still occupied.");
        var st5 = s.SustainedActivityStatus(new("a")).Active.Single();
        Require(st5.PendingReleaseReason == "obligation" && st5.Resume.CommitmentGoalId == "duty-1",
            $"Expected pending obligation release for duty-1 at t=5, got {st5}.");

        var dec5 = s.ReportSustainedActivity(new("slw-a", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
        Require(dec5.State == "releasing" && dec5.Decision == "endEarly" && dec5.Reason == "obligation" &&
            dec5.Resume.CommitmentGoalId == "duty-1" && dec5.Resume.Reason == "obligation",
            $"Expected endEarly obligation release for duty-1 at t=5, got {dec5}.");

        s.ReportSustainedActivity(new("slw-a", "ev-rel-5", "a", occId, "nap", "released", 5, Elapsed: 5));
        var advPostRel = s.AdvanceAutonomy(new(5, 16, ++batch));
        Require(advPostRel.Events.Any(e => e.Kind == "seek" && e.Step?.Destination == "yard"),
            $"Expected immediate seek to yard after release (not re-entering nap), got {string.Join(",", advPostRel.Events.Select(e => e.Kind))}.");
        Require(s.ReadAutonomy(new("a")).Actor!.Choice is { Reason: "investigate", GoalId: "duty-1" },
            $"Expected investigate choice for duty-1, got {s.ReadAutonomy(new("a")).Actor!.Choice}.");

        for (int t = 6; t <= 12; t++)
            PumpTick(s, t, ref batch);

        var goal = s.ReadAutonomy(new("a")).Actor!.Goals!.Single();
        Require(goal.Fulfilled == 10, $"Expected duty-1 fulfilled at window 10, got {goal.Fulfilled}.");
    }

    private static void TestScenarioB_LeadReportedWhileOccupied(string directory)
    {
        string slot = Path.Combine(directory, "slw-scen-b.sim");
        using var s = CreateBaseWorld(slot, "slw-b");
        s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
            [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
            Importance: 30, SafeToInterruptBeforeMin: true));

        long batch = 0;
        s.AdvanceAutonomy(new(0, 16, ++batch));
        string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new("slw-b", "ev-en", "a", occId, "nap", "entered", 0));
        Require(s.ReadAutonomy(new("a")).Actor!.Due >= 40, $"Expected initial Due >= 40 before lead, got {s.ReadAutonomy(new("a")).Actor!.Due}.");

        s.AdvanceAutonomy(new(1, 16, ++batch));
        s.AdvanceAutonomy(new(2, 16, ++batch));
        s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
        s.ReportDirection(new("a", "duty-1", 1, 1, 2, 14, "yard", "post", "scout", "reported"));

        // Wake via ReportDirection at t=2 triggers HandleActiveSustainedInThink -> reschedules Due=5 without ending nap early.
        s.AdvanceAutonomy(new(2, 16, ++batch));
        var st2 = s.SustainedActivityStatus(new("a")).Active.Single();
        long due2 = s.ReadAutonomy(new("a")).Actor!.Due;
        Require(st2.State == "occupied" && st2.Decision == "continue" && st2.PendingReleaseReason == null && due2 == 5,
            $"Expected HandleActiveSustainedInThink to schedule depart wake at 5 without premature release, got state={st2.State}, due={due2}.");

        long turns2 = s.ReadAutonomy(new("a")).Actor!.Turns;
        s.AdvanceAutonomy(new(3, 16, ++batch));
        s.AdvanceAutonomy(new(4, 16, ++batch));
        Require(s.ReadAutonomy(new("a")).Actor!.Turns == turns2, "No spin expected on t=3..4.");

        s.AdvanceAutonomy(new(5, 16, ++batch));
        var dec5 = s.ReportSustainedActivity(new("slw-b", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
        Require(dec5.State == "releasing" && dec5.Decision == "endEarly" && dec5.Reason == "obligation" &&
            dec5.Resume.CommitmentGoalId == "duty-1", $"Expected release for duty-1 at t=5, got {dec5}.");

        s.ReportSustainedActivity(new("slw-b", "ev-rel-5", "a", occId, "nap", "released", 5, Elapsed: 5));
        PumpTick(s, 5, ref batch);
        for (int t = 6; t <= 12; t++)
            PumpTick(s, t, ref batch);

        Require(s.ReadAutonomy(new("a")).Actor!.Goals!.Single().Fulfilled == 10,
            "Expected Scenario B lead commitment fulfilled at window 10.");
    }

    private static void TestLowerImportanceLeadDoesNotWakeOccupiedActor(string directory)
    {
        string slot = Path.Combine(directory, "slw-low-imp.sim");
        using var s = CreateBaseWorld(slot, "slw-li");
        s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
            [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
            Importance: 50, SafeToInterruptBeforeMin: true));
        s.SetCommitment(new("a", "duty-low", "ops", 1, "patrol", 10, 14, Importance: 20, TargetId: "post"));
        s.ReportDirection(new("a", "duty-low", 1, 1, 0, 14, "yard", "post", "scout", "reported"));

        long batch = 0;
        s.AdvanceAutonomy(new(0, 16, ++batch));
        string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new("slw-li", "ev-en", "a", occId, "nap", "entered", 0));
        Require(s.ReadAutonomy(new("a")).Actor!.Due != 5 && s.ReadAutonomy(new("a")).Actor!.Due >= 10,
            $"Lower-importance lead must not pull Due to 5, got {s.ReadAutonomy(new("a")).Actor!.Due}.");

        s.AdvanceAutonomy(new(5, 16, ++batch));
        var dec5 = s.ReportSustainedActivity(new("slw-li", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
        Require(dec5.State == "occupied" && dec5.Decision == "continue" && dec5.PendingReleaseReason == null,
            $"Lower-importance lead must not release occupied nap at t=5, got {dec5}.");

        // Also re-report lead at t=6 to verify HandleActiveSustainedInThink ignores lower-importance lead too.
        s.AdvanceAutonomy(new(6, 16, ++batch));
        s.SetCommitment(new("a", "duty-low-2", "ops", 1, "patrol", 12, 16, Importance: 20, TargetId: "post"));
        s.ReportDirection(new("a", "duty-low-2", 1, 1, 6, 16, "yard", "post", "scout", "reported"));
        s.AdvanceAutonomy(new(6, 16, ++batch));
        long due6 = s.ReadAutonomy(new("a")).Actor!.Due;
        Require(due6 != 7, $"HandleActiveSustainedInThink must not schedule depart wake at 7 for lower-importance lead, got {due6}.");
    }

    private static void TestHigherValuedNeedOrLaterCommitmentSuppressesLeadWake(string directory)
    {
        // 4a: Higher-valued known need (hunger drops to 0 by t=5) suppresses lead wake & preserves read-only purity.
        string slotNeed = Path.Combine(directory, "slw-need.sim");
        using (var s = CreateBaseWorld(slotNeed, "slw-nd", foodDecay: 20, addBreadAtHome: true))
        {
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 0, 14, "yard", "post", "scout", "reported"));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-nd", "ev-en", "a", occId, "nap", "entered", 0));

            s.AdvanceAutonomy(new(5, 16, ++batch));
            var dec5 = s.ReportSustainedActivity(new("slw-nd", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
            Require(dec5.State == "occupied" && dec5.Decision == "continue" &&
                dec5.PendingReleaseReason == null && dec5.Resume.CommitmentGoalId == null,
                $"Higher-valued urgent eat plan must suppress duty-1 lead wake/resume, got {dec5}.");

            // Verify no spin on t=6..9 after lead suppression
            long turns5 = s.ReadAutonomy(new("a")).Actor!.Turns;
            for (int t = 6; t <= 9; t++)
            {
                var advIdle = s.AdvanceAutonomy(new(t, 16, ++batch));
                Require(advIdle.Events.Length == 0 && advIdle.CaughtUp, $"Subcase 4a expected no spin at t={t}.");
            }
            Require(s.ReadAutonomy(new("a")).Actor!.Turns == turns5, "Subcase 4a must not spin on t=6..9.");

            s.Save();
            string dBefore = CheckpointDigestHex(slotNeed);
            _ = s.SustainedActivityStatus(new("a"));
            s.Save();
            string dAfter = CheckpointDigestHex(slotNeed);
            Require(dBefore == dAfter, "SustainedActivityStatus / BuildSustainedResume must be strictly read-only.");
        }

        // 4b: Later higher-valued commitment that lead would make actor miss (!Keeps) suppresses lead wake.
        EngineSession OpenLaterCommitmentWorld(string path, string world)
        {
            var s = EngineSession.Connect(MakeManifest(world), path);
            s.DefineNeed(new("energy", 100, 0));
            s.DefineNeed(new("duty", 100, 0, Weight: 1));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
            s.DefineAction(new("deskWork", 1, "slot", 1, 1, [new("duty", 10)]));
            s.SupplyTarget(new("post", "slot", 5, 1));
            s.SupplyTarget(new("desk", "slot", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["yard"], ["desk"]),
                new("yard", ["home"], ["post"])
            ], Execution: "host", Retention: 200));
            s.ReviseHabitat(new(1, "connect", "home", "yard", 5));
            s.ReviseHabitat(new(2, "connect", "yard", "home", 5));
            s.BindActor(new("hk-a", "a", "unit"));
            s.AddNeed(new("a", "energy", 20));
            s.AddNeed(new("a", "duty", 80));
            s.EnrollActor(new("a", "home", 75));
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));
            return s;
        }

        using (var s = OpenLaterCommitmentWorld(Path.Combine(directory, "slw-later.sim"), "slw-lt"))
        {
            // big-2 at [12, 16) at home has Importance=95. Going to yard at t=5 finishes patrol at t=11 and returns at 16 (> 15 latest start).
            s.SetCommitment(new("a", "big-2", "ops", 1, "deskWork", 12, 16, Importance: 95, TargetId: "desk"));
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 70, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 0, 14, "yard", "post", "scout", "reported"));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-lt", "ev-en", "a", occId, "nap", "entered", 0));
            Require(s.ReadAutonomy(new("a")).Actor!.Due == 10,
                $"Lead blocked by Keeps (later higher-valued commitment) must not schedule depart wake at 5; Due={s.ReadAutonomy(new("a")).Actor!.Due}.");

            s.AdvanceAutonomy(new(5, 16, ++batch));
            var dec5 = s.ReportSustainedActivity(new("slw-lt", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
            Require(dec5.State == "occupied" && dec5.Decision == "continue" &&
                dec5.PendingReleaseReason == null && dec5.Resume.CommitmentGoalId == null,
                $"Lead blocked by Keeps must not release nap at t=5, got {dec5}.");
        }

        // Also verify HandleActiveSustainedInThink respects Keeps when lead is reported at t=2.
        using (var s2 = OpenLaterCommitmentWorld(Path.Combine(directory, "slw-later2.sim"), "slw-lt2"))
        {
            s2.SetCommitment(new("a", "big-2", "ops", 1, "deskWork", 12, 16, Importance: 95, TargetId: "desk"));
            long b2 = 0;
            s2.AdvanceAutonomy(new(0, 16, ++b2));
            string occ2 = s2.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s2.ReportSustainedActivity(new("slw-lt2", "ev-en", "a", occ2, "nap", "entered", 0));
            s2.AdvanceAutonomy(new(1, 16, ++b2));
            s2.AdvanceAutonomy(new(2, 16, ++b2));
            s2.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 70, TargetId: "post"));
            s2.ReportDirection(new("a", "duty-1", 1, 1, 2, 14, "yard", "post", "scout", "reported"));
            s2.AdvanceAutonomy(new(2, 16, ++b2));
            Require(s2.ReadAutonomy(new("a")).Actor!.Due == 10,
                $"HandleActiveSustainedInThink must respect Keeps and keep Due=10, got {s2.ReadAutonomy(new("a")).Actor!.Due}.");
        }
    }

    private static void TestHazardousExpiredOrAccessDeniedLeadDoesNotWake(string directory)
    {
        // 5a: Global storm Severity=80 (16_000 > lead.Value) while home is Sheltered=true and yard is unsheltered
        using (var s = CreateBaseWorld(Path.Combine(directory, "slw-hz.sim"), "slw-hz", shelteredHome: true))
        {
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 0, 14, "yard", "post", "scout", "reported"));
            s.ReportHazard(new("storm-1", "global", 80, "storm", 0, 30, 1, "env"));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-hz", "ev-en", "a", occId, "nap", "entered", 0));
            Require(s.ReadAutonomy(new("a")).Actor!.Due == 10, "Hazard-blocked lead must not wake at t=5.");

            s.AdvanceAutonomy(new(5, 16, ++batch));
            var dec5 = s.ReportSustainedActivity(new("slw-hz", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
            Require(dec5.State == "occupied" && dec5.Decision == "continue" && dec5.PendingReleaseReason == null,
                $"Hazard-blocked lead must not release nap, got {dec5}.");
        }

        // 5b: Lead expired before arrival (Until=9 vs arrival=10)
        using (var s = CreateBaseWorld(Path.Combine(directory, "slw-exp.sim"), "slw-exp"))
        {
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 0, 9, "yard", "post", "scout", "reported"));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-exp", "ev-en", "a", occId, "nap", "entered", 0));
            Require(s.ReadAutonomy(new("a")).Actor!.Due == 10, "Expired lead must not wake at t=5.");

            s.AdvanceAutonomy(new(5, 16, ++batch));
            var dec5 = s.ReportSustainedActivity(new("slw-exp", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
            Require(dec5.State == "occupied" && dec5.Decision == "continue" && dec5.PendingReleaseReason == null,
                $"Expired lead must not release nap, got {dec5}.");
        }

        // 5c: Access denied on destination site
        using (var s = CreateBaseWorld(Path.Combine(directory, "slw-acc.sim"), "slw-acc"))
        {
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 0, 14, "yard", "post", "scout", "reported"));
            s.ReportFacility(new("a", "yard", "gate", 1, 0, false, true, []));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-acc", "ev-en", "a", occId, "nap", "entered", 0));
            Require(s.ReadAutonomy(new("a")).Actor!.Due == 10, "Access-denied lead must not wake at t=5.");

            s.AdvanceAutonomy(new(5, 16, ++batch));
            var dec5 = s.ReportSustainedActivity(new("slw-acc", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
            Require(dec5.State == "occupied" && dec5.Decision == "continue" && dec5.PendingReleaseReason == null,
                $"Access-denied lead must not release nap, got {dec5}.");
        }
    }

    private static void TestSafeInterruptAndMinDurationGatedOnPreDepartureLead(string directory)
    {
        string slot = Path.Combine(directory, "slw-gate.sim");
        using var s = CreateBaseWorld(slot, "slw-gt");
        s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 2, MinDuration: 6, MaxDuration: 40,
            [new("energy", 5)], StopThreshold: 95, CheckInterval: 1, SafeInterruptInterval: 2,
            Importance: 30, SafeToInterruptBeforeMin: false));
        s.SetCommitment(new("a", "duty-gated", "ops", 1, "patrol", 10, 18, Importance: 80, TargetId: "post"));
        s.ReportDirection(new("a", "duty-gated", 1, 1, 0, 18, "yard", "post", "scout", "reported"));

        long batch = 0;
        s.AdvanceAutonomy(new(0, 16, ++batch));
        string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new("slw-gt", "ev-en", "a", occId, "nap", "entered", 0));
        Require(s.ReadAutonomy(new("a")).Actor!.Due == 5, "Expected wake scheduled for t=5.");

        // At t=5: Elapsed=5 < MinDuration=6 -> holds PendingReleaseReason="obligation", Continue!
        s.AdvanceAutonomy(new(5, 16, ++batch));
        var dec5 = s.ReportSustainedActivity(new("slw-gt", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
        Require(dec5.State == "occupied" && dec5.Decision == "continue" &&
            dec5.PendingReleaseReason == "obligation" && dec5.Resume.CommitmentGoalId == "duty-gated",
            $"Before MinDuration=6, must stay occupied with pending obligation, got {dec5}.");

        // At t=6: Elapsed=6 >= 6, SafeInterruptInterval=2 matches, but SafeInterrupt=false -> still holds pending!
        s.AdvanceAutonomy(new(6, 16, ++batch));
        var dec6 = s.ReportSustainedActivity(new("slw-gt", "ev-occ-6", "a", occId, "nap", "occupied", 6, Elapsed: 6, SafeInterrupt: false));
        Require(dec6.State == "occupied" && dec6.Decision == "continue" &&
            dec6.PendingReleaseReason == "obligation" && dec6.Resume.CommitmentGoalId == "duty-gated",
            $"When SafeInterrupt=false, must stay occupied with pending obligation, got {dec6}.");

        // At t=8: Elapsed=8 >= 6, interval 2 matches, SafeInterrupt=true -> endEarly obligation!
        s.AdvanceAutonomy(new(8, 16, ++batch));
        var dec8 = s.ReportSustainedActivity(new("slw-gt", "ev-occ-8", "a", occId, "nap", "occupied", 8, Elapsed: 8, SafeInterrupt: true));
        Require(dec8.State == "releasing" && dec8.Decision == "endEarly" && dec8.Reason == "obligation" &&
            dec8.Resume.CommitmentGoalId == "duty-gated",
            $"Expected release at safe point t=8, got {dec8}.");

        s.ReportSustainedActivity(new("slw-gt", "ev-rel-8", "a", occId, "nap", "released", 8, Elapsed: 8));
        PumpTick(s, 8, ref batch);
        for (int t = 9; t <= 15; t++)
            PumpTick(s, t, ref batch);

        Require(s.ReadAutonomy(new("a")).Actor!.Goals!.Single().Fulfilled == 10,
            "Expected duty-gated fulfilled at window 10 after gated release at t=8.");
    }

    private static void TestReopenParityAndNoSpinAcrossFormats(string directory)
    {
        foreach (string? enc in new[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            string world = $"slw-par-{tag}";

            string RunReopenedFlow(string path)
            {
                long batch = 0;
                using (var s = CreateBaseWorld(path, world, encoding: enc))
                {
                    s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                        [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                        Importance: 30, SafeToInterruptBeforeMin: true));
                    s.AdvanceAutonomy(new(0, 16, ++batch));
                    string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
                    s.ReportSustainedActivity(new(world, "ev-en", "a", occId, "nap", "entered", 0));
                    s.AdvanceAutonomy(new(1, 16, ++batch));
                    s.AdvanceAutonomy(new(2, 16, ++batch));
                    s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
                    s.ReportDirection(new("a", "duty-1", 1, 1, 2, 14, "yard", "post", "scout", "reported"));
                    s.AdvanceAutonomy(new(2, 16, ++batch));
                    Require(s.ReadAutonomy(new("a")).Actor!.Due == 5, $"[{tag}] Expected Due=5 at t=2.");
                    s.Save();
                }

                string digest2 = CheckpointDigestHex(path);
                using var active = EngineSession.OpenVerified(MakeManifest(world, enc), path, digest2);

                long turns2 = active.ReadAutonomy(new("a")).Actor!.Turns;
                active.AdvanceAutonomy(new(3, 16, ++batch));
                active.AdvanceAutonomy(new(4, 16, ++batch));
                Require(active.ReadAutonomy(new("a")).Actor!.Turns == turns2, $"[{tag}] Reopened actor spun on t=3..4.");

                active.AdvanceAutonomy(new(5, 16, ++batch));
                string occActive = active.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
                var dec5 = active.ReportSustainedActivity(new(world, "ev-occ-5", "a", occActive, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
                Require(dec5.State == "releasing" && dec5.Reason == "obligation" && dec5.Resume.CommitmentGoalId == "duty-1",
                    $"[{tag}] Reopened actor failed wake/release at t=5: {dec5}.");
                active.ReportSustainedActivity(new(world, "ev-rel-5", "a", occActive, "nap", "released", 5, Elapsed: 5));
                PumpTick(active, 5, ref batch);
                for (int t = 6; t <= 12; t++)
                    PumpTick(active, t, ref batch);
                Require(active.ReadAutonomy(new("a")).Actor!.Goals!.Single().Fulfilled == 10,
                    $"[{tag}] Reopened actor did not fulfill duty-1.");
                active.Save();
                return CheckpointDigestHex(path);
            }

            string contPath = Path.Combine(directory, $"slw-cont-{tag}.sim");
            string reopPath = Path.Combine(directory, $"slw-reop-{tag}.sim");
            long batchC = 0;
            string dCont;
            using (var sc = CreateBaseWorld(contPath, world, encoding: enc))
            {
                sc.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                    [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                    Importance: 30, SafeToInterruptBeforeMin: true));
                sc.AdvanceAutonomy(new(0, 16, ++batchC));
                string occId = sc.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
                sc.ReportSustainedActivity(new(world, "ev-en", "a", occId, "nap", "entered", 0));
                sc.AdvanceAutonomy(new(1, 16, ++batchC));
                sc.AdvanceAutonomy(new(2, 16, ++batchC));
                sc.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
                sc.ReportDirection(new("a", "duty-1", 1, 1, 2, 14, "yard", "post", "scout", "reported"));
                sc.AdvanceAutonomy(new(2, 16, ++batchC));
                sc.Save();
                sc.AdvanceAutonomy(new(3, 16, ++batchC));
                sc.AdvanceAutonomy(new(4, 16, ++batchC));
                sc.AdvanceAutonomy(new(5, 16, ++batchC));
                var dec5 = sc.ReportSustainedActivity(new(world, "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
                Require(dec5.State == "releasing" && dec5.Reason == "obligation" && dec5.Resume.CommitmentGoalId == "duty-1",
                    $"[{tag}] Continuous actor failed wake/release at t=5: {dec5}.");
                sc.ReportSustainedActivity(new(world, "ev-rel-5", "a", occId, "nap", "released", 5, Elapsed: 5));
                PumpTick(sc, 5, ref batchC);
                for (int t = 6; t <= 12; t++)
                    PumpTick(sc, t, ref batchC);
                Require(sc.ReadAutonomy(new("a")).Actor!.Goals!.Single().Fulfilled == 10,
                    $"[{tag}] Continuous actor did not fulfill duty-1.");
                sc.Save();
                dCont = CheckpointDigestHex(contPath);
            }

            string dReop = RunReopenedFlow(reopPath);
            Require(dCont == dReop, $"[{tag}] Continuous vs reopen final checkpoint digest mismatch.");
        }
    }

    private static void TestAssignedOrderWaitingAndAssetFloorParity(string directory)
    {
        // Subcase A: Assigned low-importance order + deferred high-value waitingNeed (> lead.Value) must NOT release/re-enter loop!
        using (var s = EngineSession.Connect(MakeManifest("slw-wait-floor"), Path.Combine(directory, "slw-wf.sim")))
        {
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineNeed(new("food", 100, 16, Weight: 1));
            s.DefineNeed(new("duty", 100, 0, Weight: 1));
            s.DefineResource(new("slot", 10));
            s.DefineResource(new("bread", 10));
            s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
            s.DefineAction(new("deskWork", 1, "slot", 1, 1, [new("duty", 10)]));
            s.DefineAction(new("eat", 1, "bread", 1, 5, [new("food", 60)]));
            s.SupplyTarget(new("post", "slot", 5, 1));
            s.SupplyTarget(new("desk", "slot", 5, 1));
            s.SupplyTarget(new("loaf", "bread", 5, 1));
            s.SupplyTarget(new("bench", "slot", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["yard"], ["desk", "loaf", "bench"]),
                new("yard", ["home"], ["post"])
            ], Execution: "host", Retention: 200));
            s.BindActor(new("hk-a", "a", "unit"));
            s.BindActor(new("hk-ops", "ops", "unit"));
            s.AddNeed(new("a", "energy", 10)); // bestSus ~= 24,000
            s.AddNeed(new("a", "food", 90));   // food=90>=75 at t=0; drops to 10 (>0) at t=5 -> eat Duration=5 can't finish before bigLater=7 -> waitingNeed ~= 7,200
            s.AddNeed(new("a", "duty", 80));
            s.EnrollActor(new("a", "home", 75));
            s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1, Resource: "slot", Units: 1)]));
            s.OpenOrder(new("ord-1", "a", "subj-1", 1, "raw", "p", 1, "done", "home", "ops", 100, Importance: 10, Source: "ops"));
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                [new("energy", 80)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));
            s.SetCommitment(new("a", "bigLater", "ops", 1, "deskWork", 7, 10, Importance: 99, TargetId: "desk"));
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 6, 9, Importance: 60, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 0, 9, "yard", "post", "scout", "reported"));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-wait-floor", "ev-en", "a", occId, "nap", "entered", 0));

            s.AdvanceAutonomy(new(5, 16, ++batch));
            var dec5 = s.ReportSustainedActivity(new("slw-wait-floor", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
            Require(dec5.State == "occupied" && dec5.Decision == "continue" && dec5.PendingReleaseReason == null,
                $"waitingNeed (> lead.Value) must suppress lead release and prevent release/re-enter loop, got {dec5}.");
        }

        // Subcase B: Due borrowedAsset with higher assetValue beats lower-valued obligation lead (Reason="borrowedAsset", NOT "obligation").
        using (var s = EngineSession.Connect(MakeManifest("slw-asset"), Path.Combine(directory, "slw-asset.sim")))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineNeed(new("duty", 100, 0, Weight: 1));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
            s.SupplyTarget(new("post", "slot", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["yard"], []),
                new("yard", ["home"], ["post"])
            ], Execution: "host", Retention: 200));
            s.ReviseHabitat(new(1, "connect", "home", "yard", 5));
            s.ReviseHabitat(new(2, "connect", "yard", "home", 5));
            s.BindActor(new("hk-a", "a", "unit"));
            s.BindActor(new("hk-ops", "ops", "unit"));
            s.AddNeed(new("a", "energy", 20));
            s.AddNeed(new("a", "duty", 80));
            s.AddNeed(new("ops", "energy", 95));
            s.EnrollActor(new("a", "home", 75));
            s.EnrollActor(new("ops", "home", 75));
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));

            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 40, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 0, 14, "yard", "post", "scout", "reported"));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-asset", "ev-en", "a", occId, "nap", "entered", 0));

            s.AdvanceAutonomy(new(5, 16, ++batch));
            s.ReportFacility(new("a", "home", "ops", 1, 5, true, true, []));
            s.BorrowAsset(new("rig-1", "rig", "ops", "ops", "a", "ops", "ev-brw", 5, "home", "good", 5, [new("home", 1)], ["ops"], Importance: 90, Source: "ops"));
            s.AdvanceAutonomy(new(5, 16, ++batch));
            var dec5 = s.ReportSustainedActivity(new("slw-asset", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
            Require(dec5.State == "releasing" && dec5.Decision == "endEarly" && dec5.Reason == "borrowedAsset" &&
                dec5.Resume.BorrowedAssetId == "rig-1",
                $"Higher-valued due borrowedAsset must take precedence over lower-valued obligation lead, got {dec5}.");
        }
    }

    private static void TestBorrowedAssetDueNotifiedNullCheckpointPurity(string directory)
    {
        // SustainedActivityStatus with Directions/Goals populated & DueNotifiedAt == null must route through FindBestAssetReturnOffer without mutating DueNotifiedAt.
        string RunAssetPurity(string slot, bool queryStatusBeforeSave)
        {
            using var s = EngineSession.Connect(MakeManifest("slw-asset-pure", "br2"), slot);
            s.DefineNeed(new("energy", 100, 0));
            s.DefineNeed(new("duty", 100, 0, Weight: 1));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
            s.SupplyTarget(new("post", "slot", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["yard"], []),
                new("yard", ["home"], ["post"])
            ], Execution: "host", Retention: 200));
            s.ReviseHabitat(new(1, "connect", "home", "yard", 5));
            s.ReviseHabitat(new(2, "connect", "yard", "home", 5));
            s.BindActor(new("hk-a", "a", "unit"));
            s.BindActor(new("hk-ops", "ops", "unit"));
            s.AddNeed(new("a", "energy", 20));
            s.AddNeed(new("a", "duty", 80));
            s.AddNeed(new("ops", "energy", 95));
            s.EnrollActor(new("a", "home", 75));
            s.EnrollActor(new("ops", "home", 75));
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-asset-pure", "ev-en", "a", occId, "nap", "entered", 0));

            s.AdvanceAutonomy(new(5, 16, ++batch));
            s.ReportFacility(new("a", "home", "ops", 1, 5, true, true, []));
            s.BorrowAsset(new("rig-1", "rig", "ops", "ops", "a", "ops", "ev-brw", 5, "home", "good", 5, [new("home", 1)], ["ops"], Importance: 90, Source: "ops"));
            // Populate Directions & future non-due Goals so BuildSustainedResume routes into FindActionableSustainedObligation -> FindBestAssetReturnOffer.
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 40, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 5, 14, "yard", "post", "scout", "reported"));
            // Note: do NOT call AdvanceAutonomy(5) here so DueNotifiedAt remains null while SustainedActivityStatus inspects.
            if (queryStatusBeforeSave)
            {
                for (int i = 0; i < 3; i++)
                {
                    var st = s.SustainedActivityStatus(new("a")).Active.Single();
                    Require(st.Resume.CommitmentGoalId == null &&
                            st.Resume.BorrowedAssetId == "rig-1" &&
                            st.Resume.Reason == "borrowedAsset",
                        $"SustainedActivityStatus with DueNotifiedAt == null must detect due asset cleanly, got {st}.");
                }
            }
            s.Save();
            string digest = CheckpointDigestHex(slot);
            if (!queryStatusBeforeSave)
            {
                var dec = s.ReportSustainedActivity(new("slw-asset-pure", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
                Require(dec.State == "releasing" && dec.Decision == "endEarly" && dec.Reason == "borrowedAsset" &&
                        dec.Resume.BorrowedAssetId == "rig-1",
                    $"Due borrowedAsset must still preempt sustained occupancy when DueNotifiedAt == null, got {dec}.");
            }
            return digest;
        }

        Require(RunAssetPurity(Path.Combine(directory, "slw-ap-clean.sim"), false) ==
                RunAssetPurity(Path.Combine(directory, "slw-ap-query.sim"), true),
            "SustainedActivityStatus before DueNotifiedAt must be purely read-only across br2 checkpoints.");
    }

    private static void TestBuildSustainedResumeMinImportanceAndStormReadOnlyPurity(string directory)
    {
        // Subcase A: Lower-importance due commitment must NOT shadow high-importance ready lead in Resume.CommitmentGoalId.
        using (var s = EngineSession.Connect(MakeManifest("slw-minimp"), Path.Combine(directory, "slw-minimp.sim")))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineNeed(new("duty", 100, 0, Weight: 1));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
            s.DefineAction(new("chore", 1, "slot", 1, 1, [new("duty", 10)]));
            s.SupplyTarget(new("post", "slot", 5, 1));
            s.SupplyTarget(new("desk", "slot", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["yard"], ["desk"]),
                new("yard", ["home"], ["post"])
            ], Execution: "host", Retention: 200));
            s.ReviseHabitat(new(1, "connect", "home", "yard", 5));
            s.ReviseHabitat(new(2, "connect", "yard", "home", 5));
            s.BindActor(new("hk-a", "a", "unit"));
            s.AddNeed(new("a", "energy", 50));
            s.AddNeed(new("a", "duty", 80));
            s.EnrollActor(new("a", "home", 75));
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 50, SafeToInterruptBeforeMin: true));
            s.SetCommitment(new("a", "chore-due", "ops", 1, "chore", 0, 20, Importance: 10, TargetId: "desk"));
            s.SetCommitment(new("a", "duty-lead", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
            s.ReportDirection(new("a", "duty-lead", 1, 1, 0, 14, "yard", "post", "scout", "reported"));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-minimp", "ev-en", "a", occId, "nap", "entered", 0));

            s.AdvanceAutonomy(new(5, 16, ++batch));
            var dec5 = s.ReportSustainedActivity(new("slw-minimp", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
            Require(dec5.State == "releasing" && dec5.Reason == "obligation" && dec5.Resume.CommitmentGoalId == "duty-lead",
                $"Low-importance due commitment must not shadow high-importance triggering lead duty-lead, got {dec5}.");
        }

        // Subcase B: m.Storm != null read-only parity when SustainedActivityStatus is queried repeatedly vs not queried.
        string RunStormRun(string slot, bool queryStatusMidRun)
        {
            using var s = EngineSession.Connect(MakeManifest("slw-storm", "br2"), slot);
            s.DefineNeed(new("energy", 100, 0));
            s.DefineNeed(new("duty", 100, 0, Weight: 1));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
            s.SupplyTarget(new("post", "slot", 5, 1));
            s.SupplyTarget(new("marker", "slot", 5, 1));
            s.SetupAutonomy(new([
                new("road", ["home"], ["marker"]),
                new("home", ["road", "yard"], []) { Sheltered = true },
                new("yard", ["home"], ["post"])
            ], Execution: "host", Retention: 200));
            s.ReviseHabitat(new(1, "connect", "home", "yard", 5));
            s.ReviseHabitat(new(2, "connect", "yard", "home", 5));
            s.BindActor(new("hk-a", "a", "unit"));
            s.AddNeed(new("a", "energy", 60)); // high enough that pre (Importance=90) beats nap at t=0, low enough (< 75) to start nap upon shelter return!
            s.AddNeed(new("a", "duty", 80));
            s.EnrollActor(new("a", "home", 75));
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 2, MaxDuration: 40,
                [new("energy", 20)], StopThreshold: 95, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));

            long batch = 0;
            // t=0: errand takes actor out to unsheltered road (home shelter becomes known).
            s.SetCommitment(new("a", "pre", "ops", 1, "patrol", 0, 3, Importance: 90, TargetId: "marker"));
            s.ReportDirection(new("a", "pre", 1, 1, 0, 3, "road", "marker", "scout", "reported"));
            s.AdvanceAutonomy(new(0, 16, ++batch));

            // t=1: advance clock to 1 (seek awaiting), report global storm (50 > pre value), then complete arrival at road -> DrivenBack sets m.Storm != null!
            var advWait = s.AdvanceAutonomy(new(1, 16, ++batch));
            var seekStep = advWait.Events.Single(e => e.Kind == "awaiting").Step!;
            s.ReportHazard(new("storm-1", "global", 50, "storm", 1, 40, 1, "env"));
            s.RespondAutonomy(new("a", seekStep.Token, true));
            PumpTick(s, 1, ref batch);
            Require(s.ReadAutonomy(new("a")).Actor!.Storm != null, "Expected active FeltStorm on actor during shelter retreat.");

            // t=2: arrives back at sheltered home and starts nap (Storm != null remains active).
            PumpTick(s, 2, ref batch);
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("slw-storm", "ev-en", "a", occId, "nap", "entered", 2));

            // t=3: storm weakens (records Wind gust in m.Storm); t=4: lead duty-1 arrives while occupied.
            s.AdvanceAutonomy(new(3, 16, ++batch));
            s.ReportHazard(new("storm-1", "global", 20, "storm", 3, 40, 2, "env"));
            s.AdvanceAutonomy(new(4, 16, ++batch));
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 12, 16, Importance: 80, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 4, 16, "yard", "post", "scout", "reported"));

            for (int t = 4; t <= 7; t++)
            {
                s.AdvanceAutonomy(new(t, 16, ++batch));
                if (queryStatusMidRun)
                    _ = s.SustainedActivityStatus(new("a"));
            }
            s.Save();
            return CheckpointDigestHex(slot);
        }

        string dNoQuery = RunStormRun(Path.Combine(directory, "slw-st-clean.sim"), false);
        string dWithQuery = RunStormRun(Path.Combine(directory, "slw-st-query.sim"), true);
        Require(dNoQuery == dWithQuery, "SustainedActivityStatus during active storm must not perturb simulation state.");
    }

    // They get up for the more important one, but it takes them until that's over. Then they get up for the other one, and nobody has told them about any place.
    // Somebody has been told about a place and has promised to be there from 30 on. They're asleep, and their next share for the group is due at the same time or a little earlier. It's more important, but it can wait. So they get up in time for the promise,
    // just as they'd leave for it if they were awake, and do their share afterwards.
    private static void WorkThatCanWait(string directory)
    {
        foreach (int first in new[] { 30, 28 }) foreach (bool works in new[] { false, true }) foreach (bool asks in new[] { false, true })
        {
            using var s = EngineSession.Connect(new(1, "slw-share", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), Path.Combine(directory, $"slw-share-{first}-{works}-{asks}.sim"));
            s.DefineNeed(new("energy", 100, 0)); s.DefineNeed(new("duty", 100, 0)); s.DefineResource(new("slot", 1_000)); s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 1)])); s.DefineAction(new("sweep", 1, "slot", 1, 1, [new("duty", 1)]));
            s.SupplyTarget(new("post", "slot", 900, 1)); s.SupplyTarget(new("yard broom", "slot", 900, 1));
            s.SetupAutonomy(new([new("home", ["yard"], ["yard broom"]) { Attributes = new() { ["clean"] = 0 } }, new("yard", ["home"], ["post"])], Retention: 500)); s.ReviseHabitat(new(1, "connect", "home", "yard", 5)); s.ReviseHabitat(new(2, "connect", "yard", "home", 5));
            s.BindActor(new("a", "a", "unit", Affiliations: ["north"])); s.AddNeed(new("a", "energy", 90)); s.AddNeed(new("a", "duty", 90)); s.EnrollActor(new("a", "home", 50));
            if (works) Require(s.SetGroupPlan(new("north", 1, "home", [new("order", "clean", 60) { Enough = 9 }]) { Importance = 60, Stay = 0 }) && s.OfferProject(new("north", "tidy", 1, ["order"]) { ActionId = "sweep", TargetId = "yard broom", Within = first }), "Setup: work for the group.");
            long batch = 0; void To(long tick) => s.AdvanceAutonomy(new(tick, 64, ++batch)); To(0); To(2);
            Require(!works || s.ReadAutonomy(new("a")).Actor!.Goals is [{ Fulfilled: 0 }], $"Setup: the first share isn't done. {System.Text.Json.JsonSerializer.Serialize(works ? s.GroupPlanStatus(new("north")) : null)}");
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 1, MaxDuration: 200, [new("energy", 1)], StopThreshold: 100, CheckInterval: 1, SafeInterruptInterval: 1, Importance: 30, SafeToInterruptBeforeMin: true));
            s.ReportNeedDelta(new("slw-share", "tired", "a", "energy", -80, 2, "test", "test"));
            s.SetCommitment(new("a", "guard", "ops", 1, "patrol", 30, 34, Importance: 40, TargetId: "post")); s.ReportDirection(new("a", "guard", 1, 1, 2, 34, "yard", "post", "scout", "reported"));
            To(3); string nap = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId; s.ReportSustainedActivity(new("slw-share", "in", "a", nap, "nap", "entered", 3)); long up = 0;
            for (int t = 4; t <= 60; t++)
            {
                To(t); if (up > 0) continue;
                // Either the game asks in every tick, or they have to wake up by themselves.
                if (!asks && s.SustainedActivityStatus(new("a")).Active.Single().PendingReleaseReason == null) continue;
                var rest = s.ReportSustainedActivity(new("slw-share", $"asleep-{t}", "a", nap, "nap", "occupied", t, Elapsed: t - 3, SafeInterrupt: true));
                if (rest.Decision == "continue") continue;
                up = t; Require(rest.Resume.CommitmentGoalId == "guard", $"First share after {first}: they get up at {t} for {rest.Resume}."); s.ReportSustainedActivity(new("slw-share", "out", "a", nap, "nap", "released", t, Elapsed: t - 3)); To(t);
            }
            var goals = s.ReadAutonomy(new("a")).Actor!.Goals!; long? kept = goals.Single(g => g.Rule.GoalId == "guard").Fulfilled;
            Require(up == 25 && kept == 30, $"Share every {first} ticks {works}, asked {asks}: up at {up}, kept {kept}.");
            Require(!works || goals.Single(g => g.Rule.GoalId != "guard").Fulfilled >= first, $"The share comes afterwards. {string.Join(" ", goals.Select(g => g.ToString()))}");
        }
    }

    private sealed record Word(string Goal, string Place, int Start, int End, int Importance, int Takes = 1, int Period = 0, int? Told = 3, string Heard = "reported");
    private sealed record Share(string Place, int Importance, int Within, int From = 0, int? Told = null, string Heard = "observed", int Takes = 1);

    // Somebody is asleep, has promised something and has work for their group. What they've promised is kept whenever they'd keep it awake, and what can wait is done afterwards.
    // It doesn't matter whether the game asks in every tick or they have to wake up by themselves.
    private static void PromisesAndShares(string directory)
    {
        void Case(string what, bool rested, (string Place, int Ticks)[] places, Word[] words, Share? share, int until, long up, string done, int duty = 100)
        {
            foreach (bool asks in new[] { false, true })
            {
                string got = Sleep(directory, asks, rested, places, words, share, until, duty), wanted = $"up at {up}, {done}";
                Require(got == wanted, $"{what}, asked {asks}: {got} instead of {wanted}");
            }
        }
        (string, int)[] yard = [("yard", 5)];
        // A small promise at home doesn't keep them in bed. They're up early enough for both.
        Case("a small promise at home", false, yard, [new("chore", "home", 28, 31, 20)], new("yard", 60, 200, From: 10, Told: 23), 60, 24, "chore 28, share 34", duty: 90);
        // They don't know where the promise is to be kept, and it doesn't keep them from getting up either.
        Case("a promise somewhere", true, [("yard", 5), ("den", 3)], [new("chore", "den", 28, 40, 40, Told: null)], new("yard", 100, 200, From: 10, Told: 23), 90, 28, "chore 31, share 40", duty: 90);
        // A promise at home that they'd get up for anyway comes first. So they don't get up earlier for the share, and least of all to sit around tired for a long time.
        Case("a promise at home", false, yard, [new("chore", "home", 28, 31, 40)], new("yard", 100, 200, From: 10, Told: 23), 60, 28, "chore 28, share 34", duty: 90);
        Case("a promise much later", false, [("yard", 40)], [new("chore", "home", 100, 103, 40)], new("yard", 60, 200, From: 10, Told: 22), 160, 100, "chore 100, share 141", duty: 90);
        // The share at home comes before the long job far away. So that job can't keep them from the promise nearby.
        Case("a job that has to wait anyway", false, [("near", 2), ("far", 10)], [new("job", "far", 50, 95, 56, Takes: 45), new("visit", "near", 38, 39, 46)], new("home", 60, 40), 50, 36, "share 41, visit 38");
        // They'd have to look for the place of their share. That can wait until they've kept their promise.
        Case("a share to look for", true, [("den", 3), ("yard", 5)], [new("guard", "yard", 30, 31, 40)], new("den", 29, 200, From: 10), 60, 25, "guard 30, share 39");
        // A small share is open all the time. They still get up for the promise.
        Case("a small share at home", false, yard, [new("guard", "yard", 60, 61, 40)], new("home", 29, 40, From: 10), 70, 55, "guard 60");
        // The promise is long over. The share takes most of its time, so they have to be there as soon as it can be done again.
        Case("a promise that's over", false, yard, [new("chore", "home", 20, 22, 20)], new("yard", 60, 60, From: 10, Told: 14, Takes: 57), 140, 65, "share 70", duty: 90);
        // It's far away and never open for long. They have to leave as soon as the last time is over.
        Case("far away", false, [("far", 9)], [new("guard", "far", 20, 21, 40, Period: 10, Told: 15)], null, 45, 21, "guard 30", duty: 90);
        // They hear about it when it's too late for this time. The next time they're there. They could do the same at home for themselves, so they don't go and look for it before.
        Case("told just in time", false, yard, [new("guard", "yard", 20, 30, 40, Period: 60, Told: 23)], null, 85, 24, "guard 29", duty: 90);
        foreach (int told in new[] { 25, 26, 27, 29, 30, 31 }) Case($"told at {told}", false, yard, [new("guard", "yard", 20, 30, 40, Period: 60, Told: told)], null, 85, 75, "guard 80", duty: 90);
    }

    private static string Sleep(string directory, bool asks, bool rested, (string Place, int Ticks)[] places, Word[] words, Share? share, int until, int duty)
    {
        string slot = Path.Combine(directory, "slw-sleep.sim"); foreach (string old in Directory.GetFiles(directory, "slw-sleep.sim*")) File.Delete(old);
        string[] all = ["home", .. places.Select(p => p.Place)];
        using var s = EngineSession.Connect(new(1, "slw-sleep", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        s.DefineNeed(new("energy", 100, 0)); s.DefineNeed(new("duty", 100, 0)); s.DefineResource(new("slot", 1_000)); foreach (var w in words) s.DefineAction(new(w.Goal, 1, "slot", 1, w.Takes, [new("duty", 1)])); s.DefineAction(new("share", 1, "slot", 1, share?.Takes ?? 1, [new("duty", 1)]));
        var actions = words.ToDictionary(w => w.Goal, w => w.Takes, StringComparer.Ordinal); actions["share"] = share?.Takes ?? 1; var where = words.ToDictionary(w => w.Goal, w => w.Place, StringComparer.Ordinal); where["share"] = share?.Place ?? "";
        foreach (string place in all) s.SupplyTarget(new("t-" + place, "slot", 900, 1));
        s.SetupAutonomy(new([new("home", [.. places.Select(p => p.Place)], ["t-home"]) { Attributes = new() { ["order"] = 0 } }, .. places.Select(p => new Site(p.Place, ["home"], ["t-" + p.Place]))], Retention: 500));
        int map = 0; foreach (var (place, ticks) in places) { s.ReviseHabitat(new(++map, "connect", "home", place, ticks)); s.ReviseHabitat(new(++map, "connect", place, "home", ticks)); }
        s.BindActor(new("a", "a", "unit", Affiliations: ["north"])); s.AddNeed(new("a", "energy", 90)); s.AddNeed(new("a", "duty", duty)); s.EnrollActor(new("a", "home", 50));
        void Offer() => Require(s.SetGroupPlan(new("north", 1, "home", [new("order", "order", 60) { Enough = 9 }]) { Importance = share!.Importance, Stay = 0 }) && s.OfferProject(new("north", "tidy", 1, ["order"]) { ActionId = "share", TargetId = "t-" + share.Place, Within = share.Within }), "Setup: work for the group.");
        GoalState? Mine() => s.ReadAutonomy(new("a")).Actor!.Goals?.FirstOrDefault(g => g.Rule.ProjectId != null);
        long batch = 0; var done = new SortedDictionary<string, long>(StringComparer.Ordinal); void To(long tick) { foreach (var e in s.AdvanceAutonomy(new(tick, 64, ++batch)).Events) if (tick > 3 && e.Kind == "completed" && e.SiteId == where[e.Step!.ActionId!]) done.TryAdd(e.Step!.ActionId!, e.Tick - actions[e.Step.ActionId!]); }
        if (share is { From: 0 }) Offer(); To(0); To(2);
        s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 1, MaxDuration: 200, [new("energy", 1)], StopThreshold: 100, CheckInterval: 1, SafeInterruptInterval: 1, Importance: 30, SafeToInterruptBeforeMin: true));
        s.ReportNeedDelta(new("slw-sleep", "tired", "a", "energy", -80, 2, "test", "test")); To(3);
        string nap = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId; s.ReportSustainedActivity(new("slw-sleep", "in", "a", nap, "nap", "entered", 3)); if (rested) s.ReportNeedDelta(new("slw-sleep", "rested", "a", "energy", 70, 3, "test", "test"));
        foreach (var w in words) s.SetCommitment(new("a", w.Goal, "ops", 1, w.Goal, w.Start, w.End, Importance: w.Importance, TargetId: "t-" + w.Place, Period: w.Period)); long up = 0;
        for (int t = 3; t <= until; t++)
        {
            if (t > 3) To(t);
            if (up == 0 && (asks || s.SustainedActivityStatus(new("a")).Active.Single().PendingReleaseReason != null) && s.ReportSustainedActivity(new("slw-sleep", $"asleep-{t}", "a", nap, "nap", "occupied", t, Elapsed: t - 3, SafeInterrupt: true)).Decision != "continue")
            {
                up = t; s.ReportSustainedActivity(new("slw-sleep", "out", "a", nap, "nap", "released", t, Elapsed: t - 3)); To(t);
            }
            // What they hear in this tick, they know in the next one, whoever wakes them.
            if (t == share?.From) Offer();
            foreach (var w in words) if (t == w.Told && w.Place != "home") s.ReportDirection(new("a", w.Goal, 1, 1, t, 200, w.Place, "t-" + w.Place, "scout", w.Heard));
            if (t == share?.Told) s.ReportDirection(new("a", Mine()!.Rule.GoalId, 1, 1, t, 200, share.Place, "t-" + share.Place, "scout", share.Heard));
        }
        return $"up at {up}" + string.Concat(done.Select(d => $", {d.Key} {d.Value}"));
    }

    private static void TheOtherCommitmentIsNamed(string directory)
    {
        using var s = CreateBaseWorld(Path.Combine(directory, "slw-other.sim"), "slw-other");
        s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 90, [new("energy", 5)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1, Importance: 50, SafeToInterruptBeforeMin: true));
        s.SetCommitment(new("a", "big", "ops", 1, "patrol", 10, 20, Importance: 60, TargetId: "post"));
        s.SetCommitment(new("a", "small", "ops", 1, "patrol", 5, 60, Importance: 10, TargetId: "post"));
        long batch = 0;
        s.AdvanceAutonomy(new(0, 16, ++batch));
        string nap = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new("slw-other", "in", "a", nap, "nap", "entered", 0));
        s.AdvanceAutonomy(new(12, 16, ++batch));
        var first = s.ReportSustainedActivity(new("slw-other", "asleep", "a", nap, "nap", "occupied", 12, Elapsed: 12, SafeInterrupt: false));
        s.AdvanceAutonomy(new(22, 16, ++batch));
        var later = s.SustainedActivityStatus(new("a")).Active.Single();
        Require(first.Resume.CommitmentGoalId == "big" && later.Resume.CommitmentGoalId == "small", $"First {first}, then {later}.");
    }

    private static void TestUncoveredNeedExplorationSuppressesLeadWake(string directory)
    {
        using var s = EngineSession.Connect(MakeManifest("slw-unmet"), Path.Combine(directory, "slw-unmet.sim"));
        s.DefineNeed(new("energy", 100, 0, Weight: 1));
        s.DefineNeed(new("thirst", 100, 20, Weight: 30)); // 90 at t=0 -> 0 at t=5 (uncovered -> huge explore score!)
        s.DefineNeed(new("duty", 100, 0, Weight: 1));
        s.DefineResource(new("slot", 10));
        s.DefineResource(new("water", 10));
        s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
        s.DefineAction(new("drink", 1, "water", 1, 1, [new("thirst", 80)]));
        s.SupplyTarget(new("post", "slot", 5, 1));
        s.SupplyTarget(new("well", "water", 5, 1));
        s.SetupAutonomy(new([
            new("home", ["yard", "spring"], []),
            new("spring", ["home"], ["well"]),
            new("yard", ["home"], ["post"])
        ], Execution: "host", Retention: 200));
        s.ReviseHabitat(new(1, "connect", "home", "yard", 5));
        s.ReviseHabitat(new(2, "connect", "yard", "home", 5));
        s.BindActor(new("hk-a", "a", "unit"));
        s.AddNeed(new("a", "energy", 20));
        s.AddNeed(new("a", "thirst", 90));
        s.AddNeed(new("a", "duty", 80));
        s.EnrollActor(new("a", "home", 75));
        s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 40,
            [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
            Importance: 30, SafeToInterruptBeforeMin: true));
        s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 10, 14, Importance: 80, TargetId: "post"));
        s.ReportDirection(new("a", "duty-1", 1, 1, 0, 14, "yard", "post", "scout", "reported"));

        long batch = 0;
        s.AdvanceAutonomy(new(0, 16, ++batch));
        string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new("slw-unmet", "ev-en", "a", occId, "nap", "entered", 0));

        s.AdvanceAutonomy(new(5, 16, ++batch));
        var dec5 = s.ReportSustainedActivity(new("slw-unmet", "ev-occ-5", "a", occId, "nap", "occupied", 5, Elapsed: 5, SafeInterrupt: true));
        Require(dec5.State == "occupied" && dec5.Decision == "continue" && dec5.PendingReleaseReason == null,
            $"Uncovered urgent need exploration (>= lead.Value) must suppress false obligation release, got {dec5}.");
    }

    private static void TestCrossActorFledFromAndHereNowIsolationOutsideThink(string directory)
    {
        using var s = EngineSession.Connect(MakeManifest("slw-fled"), Path.Combine(directory, "slw-fled.sim"));
        s.DefineNeed(new("energy", 100, 0, Weight: 1));
        s.DefineNeed(new("duty", 100, 0, Weight: 1));
        s.DefineResource(new("slot", 10));
        s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
        s.SupplyTarget(new("post", "slot", 5, 1));
        s.SupplyTarget(new("marker", "slot", 5, 1));
        s.SupplyTarget(new("restpost", "slot", 5, 1));
        s.SupplyTarget(new("flag", "slot", 5, 1));
        s.SetupAutonomy(new([
            new("home", ["road", "yard"], []) { Sheltered = true },
            new("road", ["home"], ["marker"]),
            new("yard", ["home"], ["post"]),
            new("refuge", ["midRoad"], ["restpost"]) { Sheltered = true },
            new("midRoad", ["refuge", "fleeRoad"], []),
            new("fleeRoad", ["midRoad"], ["flag"])
        ], Execution: "host", Retention: 200));
        s.BindActor(new("hk-slp", "sleeper", "unit"));
        s.BindActor(new("hk-fle", "flee", "unit"));
        s.AddNeed(new("sleeper", "energy", 60));
        s.AddNeed(new("sleeper", "duty", 80));
        s.AddNeed(new("flee", "energy", 95));
        s.AddNeed(new("flee", "duty", 85));
        s.EnrollActor(new("sleeper", "home", 75));
        s.EnrollActor(new("flee", "midRoad", 75));
        s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 2, MaxDuration: 40,
            [new("energy", 20)], StopThreshold: 95, CheckInterval: 1, SafeInterruptInterval: 1,
            Importance: 10, SafeToInterruptBeforeMin: true));

        long batch = 0;
        // t=0..2: sleeper walks to unsheltered road, gets driven back by storm-1 (m.Storm != null), and enters nap at home.
        // In parallel, flee visits refuge (learning refuge is Sheltered=true) so it knows midRoad<->refuge<->fleeRoad.
        s.SetCommitment(new("sleeper", "pre-slp", "ops", 1, "patrol", 0, 3, Importance: 20, TargetId: "marker"));
        s.ReportDirection(new("sleeper", "pre-slp", 1, 1, 0, 3, "road", "marker", "scout", "reported"));
        s.SetCommitment(new("flee", "learn-refuge", "ops", 1, "patrol", 0, 3, Importance: 20, TargetId: "restpost"));
        s.ReportDirection(new("flee", "learn-refuge", 1, 1, 0, 3, "refuge", "restpost", "scout", "reported"));
        s.AdvanceAutonomy(new(0, 16, ++batch));

        var adv1 = s.AdvanceAutonomy(new(1, 16, ++batch));
        s.ReportHazard(new("storm-1", "global", 15, "storm", 1, 40, 1, "env"));
        foreach (var e in adv1.Events.Where(x => x.Kind == "awaiting"))
            s.RespondAutonomy(new(e.ActorId!, e.Step!.Token, true));
        PumpTickFor(s, "sleeper", 1, ref batch);
        Require(s.ReadAutonomy(new("sleeper")).Actor!.Storm != null, "Expected FeltStorm on sleeper during shelter return.");

        // t=2: sleeper arrives home and enters nap; storm weakens to 1 so flee walks refuge -> midRoad -> fleeRoad (t=2..4).
        PumpTickFor(s, "sleeper", 2, ref batch);
        string occId = s.SustainedActivityStatus(new("sleeper")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new("slw-fled", "ev-en", "sleeper", occId, "nap", "entered", 2));
        s.ReportHazard(new("storm-1", "global", 1, "storm", 2, 40, 2, "env"));
        s.SetCommitment(new("flee", "errand-flee", "ops", 1, "patrol", 2, 10, Importance: 5, TargetId: "flag"));
        s.ReportDirection(new("flee", "errand-flee", 1, 1, 2, 10, "fleeRoad", "flag", "scout", "reported"));
        PumpTickFor(s, "flee", 2, ref batch);
        PumpTickFor(s, "flee", 3, ref batch);

        // t=4: flee arrives at fleeRoad, seeks flag, storm rises to 10 -> flee runs back toward refuge (Shelter=seeking).
        var adv4 = s.AdvanceAutonomy(new(4, 16, ++batch));
        var seek4 = adv4.Events.Single(e => e.ActorId == "flee" && e.Kind == "awaiting").Step!;
        s.ReportHazard(new("storm-1", "global", 10, "storm", 4, 40, 3, "env"));
        s.RespondAutonomy(new("flee", seek4.Token, true));
        PumpTickFor(s, "flee", 4, ref batch);

        // t=5: flee thinks mid-route at midRoad (hereSeverity=10, Shelter.TargetSiteId=refuge), leaving fledFrom>0, hereNow=HazardScore(10)=2000.
        PumpTickFor(s, "flee", 5, ref batch);
        var fleeState = s.ReadAutonomy(new("flee")).Actor!;
        Require(fleeState.Place == "midRoad" && fleeState.Shelter?.Status == "seeking",
            $"Expected flee seeking refuge through midRoad at t=5, got {fleeState}.");

        // Now add high local hazard at home (Severity=90 -> hereHazardScore=18_000 > duty-1 lead value (~8298) > hereNow=2_000) and attach lead to sleeper.
        // Without ReadOnlyStormProbe resetting fledFrom/hereNow, sleeper's SustainedActivityStatus inherits flee's stale fledFrom/hereNow and leaks duty-1!
        s.ReportHazard(new("smoke-home", "site", 90, "smoke", 5, 40, 1, "env", ["home"]));
        s.SetCommitment(new("sleeper", "duty-1", "ops", 1, "patrol", 6, 10, Importance: 80, TargetId: "post"));
        s.ReportDirection(new("sleeper", "duty-1", 1, 1, 5, 10, "yard", "post", "scout", "reported"));
        var st = s.SustainedActivityStatus(new("sleeper")).Active.Single();
        Require(st.Resume.CommitmentGoalId == null,
            $"Sleeper's SustainedActivityStatus must isolate cross-actor fledFrom/hereNow when hereHazardScore blocks lead, got {st.Resume}.");
    }

    private static void TestEnteringStateAndDepartPastTickEdgeCases(string directory)
    {
        // Subcase A: while State=="entering" (before ReportSustainedActivity("entered")), lead must not pull Due or start occupancy early.
        using (var s = CreateBaseWorld(Path.Combine(directory, "slw-enter.sim"), "slw-enter"))
        {
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 20,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: false));
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 12, 16, Importance: 80, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 0, 16, "yard", "post", "scout", "reported"));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            var entering = s.SustainedActivityStatus(new("a")).Active.Single();
            Require(entering.State == "entering", $"Expected entering state before host entered report, got {entering}.");
            long? enteredDue = s.ReadAutonomy(new("a")).Actor!.Due;
            Require(enteredDue > 7, $"Expected Due while still entering to stay at window cap (>7), got {enteredDue}.");

            s.ReportSustainedActivity(new("slw-enter", "ev-en", "a", entering.OccurrenceId, "nap", "entered", 0));
            long? occupiedDue = s.ReadAutonomy(new("a")).Actor!.Due;
            Require(occupiedDue == 7, $"Expected Due after entering with SafeToInterruptBeforeMin=false and MinDuration=4 to schedule at depart=7, got {occupiedDue}.");
        }

        // Subcase B: when depart <= tick on "entered" (SafeToInterruptBeforeMin: true), SafeInterrupt=false sets PendingReleaseReason and SafeInterrupt=true releases immediately.
        foreach (bool safeInt in new[] { false, true })
        {
            using var s = CreateBaseWorld(Path.Combine(directory, $"slw-dep-{safeInt}.sim"), $"slw-dep-{safeInt}");
            s.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 4, MaxDuration: 20,
                [new("energy", 20)], StopThreshold: 90, CheckInterval: 1, SafeInterruptInterval: 1,
                Importance: 30, SafeToInterruptBeforeMin: true));

            long batch = 0;
            s.AdvanceAutonomy(new(0, 16, ++batch));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.AdvanceAutonomy(new(2, 16, ++batch));
            s.SetCommitment(new("a", "duty-1", "ops", 1, "patrol", 6, 9, Importance: 80, TargetId: "post"));
            s.ReportDirection(new("a", "duty-1", 1, 1, 2, 9, "yard", "post", "scout", "reported"));

            var dec = s.ReportSustainedActivity(new($"slw-dep-{safeInt}", "ev-en", "a", occId, "nap", "entered", 2, SafeInterrupt: safeInt));
            if (!safeInt)
            {
                Require(dec.State == "occupied" && dec.Decision == "continue" &&
                        dec.PendingReleaseReason == "obligation" && dec.Resume.CommitmentGoalId == "duty-1",
                    $"depart <= tick on unsafe entered must defer via PendingReleaseReason='obligation', got {dec}.");
            }
            else
            {
                Require(dec.State == "releasing" && dec.Decision == "endEarly" &&
                        dec.Reason == "obligation" && dec.Resume.CommitmentGoalId == "duty-1",
                    $"depart <= tick on safe entered must immediately endEarly for obligation lead, got {dec}.");
            }
        }
    }

    public static void Check(string directory)
    {
        TestScenarioA_PreExistingLeadWakesAndFulfills(directory);
        TestScenarioB_LeadReportedWhileOccupied(directory);
        TestLowerImportanceLeadDoesNotWakeOccupiedActor(directory);
        TestHigherValuedNeedOrLaterCommitmentSuppressesLeadWake(directory);
        TestHazardousExpiredOrAccessDeniedLeadDoesNotWake(directory);
        TestSafeInterruptAndMinDurationGatedOnPreDepartureLead(directory);
        TestReopenParityAndNoSpinAcrossFormats(directory);
        TestAssignedOrderWaitingAndAssetFloorParity(directory);
        TestBorrowedAssetDueNotifiedNullCheckpointPurity(directory);
        TestBuildSustainedResumeMinImportanceAndStormReadOnlyPurity(directory);
        TheOtherCommitmentIsNamed(directory);
        WorkThatCanWait(directory);
        PromisesAndShares(directory);
        TestUncoveredNeedExplorationSuppressesLeadWake(directory);
        TestCrossActorFledFromAndHereNowIsolationOutsideThink(directory);
        TestEnteringStateAndDepartPastTickEdgeCases(directory);
    }
}
