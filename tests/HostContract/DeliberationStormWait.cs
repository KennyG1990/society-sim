#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

internal static class DeliberationStormWaitContract
{
    private const string Me = "w0";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Pump(EngineSession s, long tick, ref long batch, List<LifeEvent>? log = null, string? sessionId = null, Action? onRespondExecution = null)
    {
        for (int i = 0; i < 32; i++)
        {
            var req = sessionId != null
                ? new AdvanceRequest(tick, 16, ++batch) { SessionId = sessionId }
                : new AdvanceRequest(tick, 16, ++batch);
            var a = s.AdvanceAutonomy(req);
            log?.AddRange(a.Events);
            bool any = false;
            foreach (var e in a.Events)
            {
                if (e.Kind == "awaiting" && e.Step != null)
                {
                    var reply = sessionId != null
                        ? s.RespondExecution(new(sessionId, e.ActorId!, s.ReadAutonomy(new(e.ActorId)).Actor!.Owner?.Revision ?? 0, e.Step.Token, true))
                        : s.RespondAutonomy(new(e.ActorId!, e.Step.Token, true));
                    if (sessionId != null) onRespondExecution?.Invoke();
                    log?.Add(reply);
                    any = true;
                }
            }
            if (!any && a.CaughtUp) return;
        }
        throw new Exception($"Pump did not converge at tick {tick}");
    }

    private static long TourAndReturnHome(EngineSession s, string[] pingTargets, long startTick, ref long batch, int maxTicks, string? sessionId = null)
    {
        for (int i = 0; i < pingTargets.Length; i++)
        {
            long w0 = startTick + i * 25L;
            Require(s.SetCommitment(new(Me, $"tour-{i}", "ops", 1, "ping", w0, w0 + 25, Importance: 90, TargetId: pingTargets[i])),
                $"Setup: tour-{i}");
        }
        long t = startTick;
        for (int step = 0; step < maxTicks; step++)
        {
            Pump(s, t, ref batch, sessionId: sessionId);
            var act = s.ReadAutonomy(new(Me)).Actor!;
            bool allDone = pingTargets.Length == 0 || act.Goals!.Where(g => g.Rule.GoalId.StartsWith("tour-", StringComparison.Ordinal)).All(g => g.Fulfilled != null);
            if (act.Place == "home" && act.Step == null && allDone) return t;
            t++;
        }
        var stuck = s.ReadAutonomy(new(Me)).Actor!;
        throw new Exception($"Actor did not return idle to home by t={t}: place={stuck.Place}, step={stuck.Step}");
    }

    // Seed Mind.Storm (!= null) via DrivenBack on an unsheltered step toward expectedDest before recording calm/gust cycles at sheltered home.
    private static void SeedStormMemory(EngineSession s, string worldId, ref int rev, ref long cur, ref long batch, string? sessionId = null, string expectedDest = "shop")
    {
        s.ReportNeedDelta(new(worldId, $"drain-patrol-{cur}", Me, "patrol", -100, cur, "ops", "patrol"));
        s.ReportHazard(new("gale", "global", 1, "storm", cur, cur + 30, ++rev, "weather", []));
        Pump(s, ++cur, ref batch, sessionId: sessionId);
        var stepped = s.ReadAutonomy(new(Me)).Actor!;
        Require(stepped.Step?.Destination == expectedDest, $"Setup: expected step toward {expectedDest}; place={stepped.Place}, step={stepped.Step}");
        s.ReportHazard(new("gale", "global", 80, "storm", cur, cur + 30, ++rev, "weather", []));
        for (int k = 0; k < 20; k++)
        {
            Pump(s, ++cur, ref batch, sessionId: sessionId);
            var act = s.ReadAutonomy(new(Me)).Actor!;
            if (act.Place == "home" && act.Step == null && act.Storm != null)
            {
                int patrolLvl = s.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!.Single(l => l.NeedId == "patrol").Level;
                if (patrolLvl < 100) s.ReportNeedDelta(new(worldId, $"fill-patrol-{cur}", Me, "patrol", 100 - patrolLvl, cur, "ops", "patrol"));
                Require(act.Storm.Losses == 0, $"Setup: expected 0 storm losses from DrivenBack seed; losses={act.Storm.Losses}");
                return;
            }
        }
        var stuck = s.ReadAutonomy(new(Me)).Actor!;
        throw new Exception($"SeedStormMemory did not converge at home with Storm != null; place={stuck.Place}, step={stuck.Step}, storm={stuck.Storm}");
    }

    private static void Blow(EngineSession s, int severity, int ticks, ref int rev, ref long cur, ref long batch, List<LifeEvent>? log = null, string? sessionId = null, Action? onRespondExecution = null)
    {
        s.ReportHazard(new("gale", "global", severity, "storm", cur, cur + Math.Max(ticks + 5, 20), ++rev, "weather", []));
        for (int i = 1; i <= ticks; i++)
            Pump(s, cur + i, ref batch, log, sessionId, onRespondExecution);
        cur += ticks;
    }

    public static void Check(string directory)
    {
        StormWaitingPrefixExtensionDoesNotBypassCalmWait(directory);
        LosingDeeperExtensionAtFreshCalmDoesNotPolluteRisky(directory);
        FallbackLikelyPlanNotPollutedByLosingExtensionRisky(directory);
        GustProofExtensionStillExecutesThroughStorm(directory);
        FreshCalmPrepWithPastLossesStillAllowsFewLongCalmsTryIt(directory);
        InTimeBlockedPrefixDoesNotBlockLongerInTimeExtension(directory);
        WaitingHigherValueExtensionPreservesWaitsForAgainstStepBack(directory);
        SmokyShortcutInMultiWayExploreDoesNotBypassSafeRoadStormWait(directory);
        ExtensionRiskReflectsWinningPlanNotPrefix(directory);
        ShelteredShortcutNotBlockedByUnusedOpenRoadStormWait(directory);
        Console.WriteLine("PASS: #693 deliberation storm-wait prefix checks");
    }

    // 1. A storm-waiting Deliberation prefix (walked <= max(calms)) must prevent deeper > max(calms)
    // extensions from triggering tryIt mid-calm across sim/host/mixed x plain/br1/br2 and Save/Reopen.
    private static void StormWaitingPrefixExtensionDoesNotBypassCalmWait(string directory)
    {
        foreach (string execution in new[] { "sim", "host", "mixed" })
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string label = $"{execution}-{encoding ?? "plain"}";
            var slot = Path.Combine(directory, $"prefix-wait-{label}.sim");
            var manifest = new HostManifest(1, $"pw-{label}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"])
            {
                CheckpointEncoding = encoding
            };
            long b = 0;
            long cur;
            int rev = 0;
            int mixedReplies = 0;
            string? sessionId = null;

            using (var s = EngineSession.Connect(manifest, slot))
            {
                s.DefineNeed(new("food", 100, 0, Weight: 1));
                s.DefineNeed(new("heat", 10, 1, Weight: 1));
                s.DefineNeed(new("tour", 100, 0, Weight: 1));
                s.DefineNeed(new("patrol", 100, 0, Weight: 1));
                s.DefineResource(new("leaf", 100));
                s.DefineResource(new("counter", 100));
                s.DefineResource(new("flag", 100));
                s.DefineResource(new("step_r", 100));
                s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 10)], Cost: 110));
                s.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -5), new("food", 60)]));
                s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
                s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
                s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
                s.SupplyTarget(new("counter_t", "counter", 50, 1));
                s.SupplyTarget(new("step_t", "step_r", 50, 1));
                s.SupplyTarget(new("shop_m", "flag", 50, 1));
                s.SupplyTarget(new("market_m", "flag", 50, 1));
                s.SupplyTarget(new("home_m", "flag", 50, 1));
                s.SetupAutonomy(new([
                    new("home", ["shop"], ["home_m"]) { Sheltered = true },
                    new("shop", ["home", "market"], ["leaf_t", "shop_m", "step_t"]),
                    new("market", ["shop"], ["counter_t", "market_m"])
                ], Execution: execution, Retention: 5_000));
                s.ReviseHabitat(new(1, "connect", "home", "shop", 2));
                s.ReviseHabitat(new(2, "connect", "shop", "home", 2));
                s.ReviseHabitat(new(3, "connect", "shop", "market", 3));
                s.ReviseHabitat(new(4, "connect", "market", "shop", 3));
                s.BindActor(new("hk-w0", Me, "person"));
                s.AddNeed(new(Me, "food", 100));
                s.AddNeed(new(Me, "heat", 0));
                s.AddNeed(new(Me, "tour", 100));
                s.AddNeed(new(Me, "patrol", 100));
                s.EnrollActor(new(Me, "home", 80));
                if (execution == "mixed")
                    sessionId = s.ReadExecution(new()).SessionId;

                TourAndReturnHome(s, ["shop_m", "market_m", "home_m"], 0, ref b, 100, sessionId);
                cur = s.ReadAutonomy(new()).Tick;
                SeedStormMemory(s, $"pw-{label}", ref rev, ref cur, ref b, sessionId);

                for (int cycle = 0; cycle < 3; cycle++)
                {
                    Blow(s, 80, 4, ref rev, ref cur, ref b, sessionId: sessionId);
                    Blow(s, 10, 8, ref rev, ref cur, ref b, sessionId: sessionId);
                }
                Blow(s, 80, 4, ref rev, ref cur, ref b, sessionId: sessionId);
                Blow(s, 10, 3, ref rev, ref cur, ref b, sessionId: sessionId);

                var preCheck = s.ReadAutonomy(new(Me)).Actor!;
                Require(preCheck.Storm != null && preCheck.Storm.Wind.Length >= 4,
                    $"[{label}] Setup: expected seeded Storm wind history; storm={preCheck.Storm}");

                if (execution == "mixed")
                {
                    Require(s.SetExecutor(new(sessionId!, Me, "host", 1, s.ReadAutonomy(new()).Batch, preCheck.Turns)),
                        $"Setup: SetExecutor {label}");
                }

                s.ReportNeedDelta(new($"pw-{label}", "hungry", Me, "food", -32, cur, "ops", "hungry"));
                Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 3, Depth: 4, Budget: 128)), $"Setup: ambition {label}");

                var midBefore = new List<LifeEvent>();
                // Calm has 5 ticks left (2 before Save/Reopen, 3 after Save/Reopen); depth-2 walked=6 waits so depth-3 walked=10 must not bypass.
                s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 20, ++rev, "weather", []));
                for (int i = 1; i <= 2; i++)
                    Pump(s, cur + i, ref b, midBefore, sessionId, () => mixedReplies++);
                cur += 2;

                Require(!midBefore.Any(e => e.Kind == "arrived"),
                    $"[{label}] Actor must wait under shelter before Save/Reopen; events={string.Join(',', midBefore.Select(e => $"{e.Tick}:{e.Kind}:{e.SiteId}:{e.Step?.Destination ?? e.Step?.ActionId}"))}");
                s.Save();
            }

            using (var s = EngineSession.Connect(manifest, slot))
            {
                if (execution == "mixed")
                    sessionId = s.ReadExecution(new()).SessionId;

                var recoverLog = new List<LifeEvent>();
                for (int i = 1; i <= 3; i++)
                    Pump(s, cur + i, ref b, recoverLog, sessionId, () => mixedReplies++);
                cur += 3;
                Require(!recoverLog.Any(e => e.Kind == "arrived"),
                    $"[{label}] Actor must remain under shelter for rest of mid-calm after Save/Reopen; events={string.Join(',', recoverLog.Select(e => $"{e.Tick}:{e.Kind}:{e.SiteId}:{e.Step?.Destination ?? e.Step?.ActionId}"))}");

                // Next gust (80, 4) then fresh calm (10, 8) -> actor completes boil -> dine safely.
                Blow(s, 80, 4, ref rev, ref cur, ref b, recoverLog, sessionId, () => mixedReplies++);
                Blow(s, 10, 8, ref rev, ref cur, ref b, recoverLog, sessionId, () => mixedReplies++);

                var act = s.ReadAutonomy(new(Me)).Actor!;
                bool didDine = recoverLog.Any(e => e.Kind == "completed" && e.Step?.ActionId == "dine");
                Require(didDine && act.Storm != null && act.Storm.Losses == 0,
                    $"[{label}] Expected dine on fresh calm with 0 storm losses; didDine={didDine}, losses={act.Storm?.Losses}, events={string.Join(',', recoverLog.Select(e => $"{e.Tick}:{e.Kind}:{e.SiteId}:{e.Step?.ActionId ?? e.Step?.Destination}"))}");
                if (execution == "mixed")
                    Require(mixedReplies > 0, $"[{label}] Expected RespondExecution callbacks on mixed execution.");
            }
        }
    }

    // 2. When a shorter prefix (boil -> dine, walked=6) succeeds via likely at a fresh 8-tick calm,
    // a non-improving depth-3 extension (boil -> dine -> boil, walked=10) must not pollute Storm.Risky.
    private static void LosingDeeperExtensionAtFreshCalmDoesNotPolluteRisky(string directory)
    {
        var slot = Path.Combine(directory, "fresh-calm-risky-clean.sim");
        using var s = EngineSession.Connect(new(1, "no-risky", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("heat", 10, 1, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineNeed(new("patrol", 100, 0, Weight: 1));
        s.DefineResource(new("leaf", 100));
        s.DefineResource(new("counter", 100));
        s.DefineResource(new("flag", 100));
        s.DefineResource(new("step_r", 100));
        s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 10)], Cost: 110));
        s.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -5), new("food", 60)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
        s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
        s.SupplyTarget(new("counter_t", "counter", 50, 1));
        s.SupplyTarget(new("step_t", "step_r", 50, 1));
        s.SupplyTarget(new("shop_m", "flag", 50, 1));
        s.SupplyTarget(new("market_m", "flag", 50, 1));
        s.SupplyTarget(new("home_m", "flag", 50, 1));
        s.SetupAutonomy(new([
            new("home", ["shop"], ["home_m"]) { Sheltered = true },
            new("shop", ["home", "market"], ["leaf_t", "shop_m", "step_t"]),
            new("market", ["shop"], ["counter_t", "market_m"])
        ], Execution: "sim", Retention: 5_000));
        s.ReviseHabitat(new(1, "connect", "home", "shop", 2));
        s.ReviseHabitat(new(2, "connect", "shop", "home", 2));
        s.ReviseHabitat(new(3, "connect", "shop", "market", 3));
        s.ReviseHabitat(new(4, "connect", "market", "shop", 3));
        s.BindActor(new("hk-w0", Me, "person"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "heat", 0));
        s.AddNeed(new(Me, "tour", 100));
        s.AddNeed(new(Me, "patrol", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        TourAndReturnHome(s, ["shop_m", "market_m", "home_m"], 0, ref b, 100);
        long cur = s.ReadAutonomy(new()).Tick;
        int rev = 0;
        SeedStormMemory(s, "no-risky", ref rev, ref cur, ref b);

        for (int cycle = 0; cycle < 3; cycle++)
        {
            Blow(s, 80, 4, ref rev, ref cur, ref b);
            Blow(s, 10, 8, ref rev, ref cur, ref b);
        }
        Blow(s, 80, 4, ref rev, ref cur, ref b);
        var preCheck = s.ReadAutonomy(new(Me)).Actor!;
        Require(preCheck.Storm != null && preCheck.Storm.Wind.Length >= 4, "Setup: expected seeded storm wind.");

        // Start of fresh calm (calm == 0).
        s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 30, ++rev, "weather", []));
        s.ReportNeedDelta(new("no-risky", "hungry", Me, "food", -32, cur, "ops", "hungry"));
        Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 3, Depth: 4, Budget: 128)), "Setup: ambition");

        Pump(s, cur + 1, ref b);
        var act = s.ReadAutonomy(new(Me)).Actor!;
        Require(act.Step?.Purpose == "seek" && act.Step.Destination == "shop" && act.Storm!.Risky == null && act.Storm.Arrives == null,
            $"Non-improving depth-3 extension must not pollute Storm.Risky when depth-2 likely fits; step={act.Step}, risky={act.Storm?.Risky}, arrives={act.Storm?.Arrives}");
    }

    // 2b. When PlanForNeeds selects a likely fallback (boil, best == null in Explore) and Explore inspects
    // a lower-rate tryIt 3-step extension (boil -> sip -> dine, walked=12 > max(calms)), eager risky writes must not leak onto fallback.
    private static void FallbackLikelyPlanNotPollutedByLosingExtensionRisky(string directory)
    {
        var slot = Path.Combine(directory, "fallback-likely-risky-clean.sim");
        using var s = EngineSession.Connect(new(1, "fb-no-risky", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("heat", 100, 0, Weight: 1));
        s.DefineNeed(new("token", 10, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineNeed(new("patrol", 100, 0, Weight: 1));
        s.DefineResource(new("leaf", 100));
        s.DefineResource(new("tap", 100));
        s.DefineResource(new("counter", 100));
        s.DefineResource(new("flag", 100));
        s.DefineResource(new("step_r", 100));
        s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 80)]));
        s.DefineAction(new("sip", 1, "tap", 1, 1, [new("heat", -5), new("token", 10)], Cost: 200));
        s.DefineAction(new("dine", 1, "counter", 1, 1, [new("token", -10), new("food", 30)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
        s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
        s.SupplyTarget(new("tap_t", "tap", 50, 1));
        s.SupplyTarget(new("counter_t", "counter", 50, 1));
        s.SupplyTarget(new("step_t", "step_r", 50, 1));
        s.SupplyTarget(new("shop_m", "flag", 50, 1));
        s.SupplyTarget(new("bar_m", "flag", 50, 1));
        s.SupplyTarget(new("market_m", "flag", 50, 1));
        s.SupplyTarget(new("home_m", "flag", 50, 1));
        s.SetupAutonomy(new([
            new("home", ["shop"], ["home_m"]) { Sheltered = true },
            new("shop", ["home", "bar"], ["leaf_t", "shop_m", "step_t"]),
            new("bar", ["shop", "market"], ["tap_t", "bar_m"]),
            new("market", ["bar"], ["counter_t", "market_m"])
        ], Execution: "sim", Retention: 5_000));
        s.ReviseHabitat(new(1, "connect", "home", "shop", 2));
        s.ReviseHabitat(new(2, "connect", "shop", "home", 2));
        s.ReviseHabitat(new(3, "connect", "shop", "bar", 2));
        s.ReviseHabitat(new(4, "connect", "bar", "shop", 2));
        s.ReviseHabitat(new(5, "connect", "bar", "market", 6));
        s.ReviseHabitat(new(6, "connect", "market", "bar", 6));
        s.BindActor(new("hk-w0", Me, "person"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "heat", 100));
        s.AddNeed(new(Me, "token", 10));
        s.AddNeed(new(Me, "tour", 100));
        s.AddNeed(new(Me, "patrol", 100));
        s.EnrollActor(new(Me, "home", 80));

        long b = 0;
        TourAndReturnHome(s, ["shop_m", "bar_m", "market_m", "home_m"], 0, ref b, 200);
        long cur = s.ReadAutonomy(new()).Tick;
        int rev = 0;
        SeedStormMemory(s, "fb-no-risky", ref rev, ref cur, ref b);

        for (int cycle = 0; cycle < 3; cycle++)
        {
            Blow(s, 80, 4, ref rev, ref cur, ref b);
            Blow(s, 10, 8, ref rev, ref cur, ref b);
        }
        Blow(s, 80, 4, ref rev, ref cur, ref b);
        var preCheck = s.ReadAutonomy(new(Me)).Actor!;
        Require(preCheck.Storm != null && preCheck.Storm.Wind.Length >= 4, "Setup: expected seeded storm wind.");

        s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 30, ++rev, "weather", []));
        s.ReportNeedDelta(new("fb-no-risky", "cold", Me, "heat", -80, cur, "ops", "cold"));
        s.ReportNeedDelta(new("fb-no-risky", "spend", Me, "token", -10, cur, "ops", "spend"));
        s.ReportNeedDelta(new("fb-no-risky", "hungry", Me, "food", -30, cur, "ops", "hungry"));
        Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 1, Depth: 3, Budget: 128)), "Setup: ambition");

        Pump(s, cur + 1, ref b);
        var act = s.ReadAutonomy(new(Me)).Actor!;
        Require(act.Step?.Purpose == "seek" && act.Step.Destination == "shop" && act.Step.NextAction == "boil" && act.Search?.Depth == 0 && act.Storm!.Risky == null && act.Storm.Arrives == null,
            $"Lower-rate tryIt extension must not pollute Storm.Risky when PlanForNeeds likely fallback wins; step={act.Step}, search={act.Search}, risky={act.Storm?.Risky}, arrives={act.Storm?.Arrives}");
    }

    // 3. Even when depth-2 boil->dine sets StormWaits=true, exploring depth-3 gust-proof extension boil->dine->feast
    // (exceeding all remembered gusts) must still succeed and depart immediately rather than over-pruning recursion.
    private static void GustProofExtensionStillExecutesThroughStorm(string directory)
    {
        var slot = Path.Combine(directory, "gust-proof-extension.sim");
        using var s = EngineSession.Connect(new(1, "gust-proof", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("heat", 20, 1, Weight: 1));
        s.DefineNeed(new("token", 10, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineNeed(new("patrol", 100, 0, Weight: 1));
        s.DefineResource(new("leaf", 100));
        s.DefineResource(new("counter", 100));
        s.DefineResource(new("altar", 100));
        s.DefineResource(new("flag", 100));
        s.DefineResource(new("step_r", 100));
        s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 20)], Cost: 410));
        s.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -5), new("token", 5), new("food", 5)]));
        s.DefineAction(new("feast", 1, "altar", 1, 1, [new("heat", -5), new("token", -5), new("food", 95)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
        s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
        s.SupplyTarget(new("counter_t", "counter", 50, 1));
        s.SupplyTarget(new("altar_t", "altar", 50, 1));
        s.SupplyTarget(new("step_t", "step_r", 50, 1));
        s.SupplyTarget(new("shop_m", "flag", 50, 1));
        s.SupplyTarget(new("market_m", "flag", 50, 1));
        s.SupplyTarget(new("shrine_m", "flag", 50, 1));
        s.SupplyTarget(new("home_m", "flag", 50, 1));
        s.SetupAutonomy(new([
            new("home", ["shop"], ["home_m"]) { Sheltered = true },
            new("shop", ["home", "market"], ["leaf_t", "shop_m", "step_t"]),
            new("market", ["shop", "shrine"], ["counter_t", "market_m"]),
            new("shrine", ["market"], ["altar_t", "shrine_m"])
        ], Execution: "sim", Retention: 5_000));
        s.ReviseHabitat(new(1, "connect", "home", "shop", 2));
        s.ReviseHabitat(new(2, "connect", "shop", "home", 2));
        s.ReviseHabitat(new(3, "connect", "shop", "market", 3));
        s.ReviseHabitat(new(4, "connect", "market", "shop", 3));
        s.ReviseHabitat(new(5, "connect", "market", "shrine", 4));
        s.ReviseHabitat(new(6, "connect", "shrine", "market", 4));
        s.BindActor(new("hk-w0", Me, "person"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "heat", 0));
        s.AddNeed(new(Me, "token", 10));
        s.AddNeed(new(Me, "tour", 100));
        s.AddNeed(new(Me, "patrol", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        TourAndReturnHome(s, ["shop_m", "market_m", "shrine_m", "home_m"], 0, ref b, 150);
        long cur = s.ReadAutonomy(new()).Tick;
        int rev = 0;
        SeedStormMemory(s, "gust-proof", ref rev, ref cur, ref b);

        for (int cycle = 0; cycle < 3; cycle++)
        {
            Blow(s, 80, 4, ref rev, ref cur, ref b);
            Blow(s, 10, 8, ref rev, ref cur, ref b);
        }
        Blow(s, 80, 4, ref rev, ref cur, ref b);
        Blow(s, 10, 3, ref rev, ref cur, ref b);
        var preCheck = s.ReadAutonomy(new(Me)).Actor!;
        Require(preCheck.Storm != null && preCheck.Storm.Wind.Length >= 4, "Setup: expected seeded storm wind.");

        // At calm=3: boil->dine (~9,700) waits, while boil->dine->feast (~100,000 > 16,000 gust) goes immediately.
        s.ReportNeedDelta(new("gust-proof", "starve", Me, "food", -100, cur, "ops", "starve"));
        s.ReportNeedDelta(new("gust-proof", "empty-token", Me, "token", -10, cur, "ops", "empty"));
        Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 10, Depth: 4, Budget: 256)), "Setup: ambition");

        s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 20, ++rev, "weather", []));
        Pump(s, cur + 1, ref b);
        var act = s.ReadAutonomy(new(Me)).Actor!;
        Require(act.Step?.Purpose == "seek" && act.Step.Destination == "shop" && act.Search?.Depth == 3,
            $"Gust-proof depth-3 extension must still execute when depth-2 waits; place={act.Place}, step={act.Step}, search={act.Search}");
    }

    // 4. When step-1 prep (boil, walked=2) hits just==true (calms=[2], calm=0) and fails WouldTry due to past Losses,
    // StormWaits must remain false so deeper 3-step boil->sip->dine (walked=8 > 2) can still tryIt on FewLongCalms.
    private static void FreshCalmPrepWithPastLossesStillAllowsFewLongCalmsTryIt(string directory)
    {
        var slot = Path.Combine(directory, "few-long-calms-losses.sim");
        using var s = EngineSession.Connect(new(1, "few-losses", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("heat", 18, 0, Weight: 1));
        s.DefineNeed(new("token", 10, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineNeed(new("patrol", 100, 0, Weight: 1));
        s.DefineResource(new("leaf", 100));
        s.DefineResource(new("tap", 100));
        s.DefineResource(new("counter", 100));
        s.DefineResource(new("flag", 100));
        s.DefineResource(new("step_r", 100));
        s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 18)]));
        s.DefineAction(new("sip", 1, "tap", 1, 1, [new("heat", -9), new("token", 10)]));
        s.DefineAction(new("dine", 1, "counter", 1, 1, [new("token", -10), new("food", 60)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
        s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
        s.SupplyTarget(new("tap_t", "tap", 50, 1));
        s.SupplyTarget(new("counter_t", "counter", 50, 1));
        s.SupplyTarget(new("step_t", "step_r", 50, 1));
        s.SupplyTarget(new("shop_m", "flag", 50, 1));
        s.SupplyTarget(new("bar_m", "flag", 50, 1));
        s.SupplyTarget(new("market_m", "flag", 50, 1));
        s.SupplyTarget(new("home_m", "flag", 50, 1));
        s.SetupAutonomy(new([
            new("home", ["shop"], ["home_m"]) { Sheltered = true },
            new("shop", ["home", "bar"], ["leaf_t", "shop_m", "step_t"]),
            new("bar", ["shop", "market"], ["tap_t", "bar_m"]),
            new("market", ["bar"], ["counter_t", "market_m"])
        ], Execution: "sim", Retention: 5_000));
        s.ReviseHabitat(new(1, "connect", "home", "shop", 2));
        s.ReviseHabitat(new(2, "connect", "shop", "home", 2));
        s.ReviseHabitat(new(3, "connect", "shop", "bar", 2));
        s.ReviseHabitat(new(4, "connect", "bar", "shop", 2));
        s.ReviseHabitat(new(5, "connect", "bar", "market", 2));
        s.ReviseHabitat(new(6, "connect", "market", "bar", 2));
        s.BindActor(new("hk-w0", Me, "person"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "heat", 18));
        s.AddNeed(new(Me, "token", 10));
        s.AddNeed(new(Me, "tour", 100));
        s.AddNeed(new(Me, "patrol", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        TourAndReturnHome(s, ["shop_m", "bar_m", "market_m", "home_m"], 0, ref b, 150);
        long cur = s.ReadAutonomy(new()).Tick;
        int rev = 0;
        SeedStormMemory(s, "few-losses", ref rev, ref cur, ref b);

        void ResetNeedsZero()
        {
            var lvls = s.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!;
            foreach (string id in new[] { "heat", "token", "food" })
            {
                int v = lvls.Single(l => l.NeedId == id).Level;
                if (v > 0) s.ReportNeedDelta(new("few-losses", $"z-{id}-{cur}", Me, id, -v, cur, "ops", "reset"));
            }
        }

        void RestoreNeedsFull()
        {
            var lvls = s.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!;
            foreach (var (id, cap) in new[] { ("heat", 18), ("token", 10), ("food", 100) })
            {
                int v = lvls.Single(l => l.NeedId == id).Level;
                if (v < cap) s.ReportNeedDelta(new("few-losses", $"r-{id}-{cur}", Me, id, cap - v, cur, "ops", "restore"));
            }
        }

        // Seed an initial 2-tick calm, induce Losses >= 2 on 1-tick calm attempts, then record trailing 2-tick calms (calms=[2,1,1,2,2]).
        Blow(s, 80, 4, ref rev, ref cur, ref b);
        Blow(s, 1, 2, ref rev, ref cur, ref b);
        Blow(s, 80, 4, ref rev, ref cur, ref b);

        // Induce Losses >= 2 across two failed 1-tick calm attempts on boil->sip->dine.
        Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 1, Depth: 3, Budget: 128)), "Setup: ambition");
        for (int attempt = 0; attempt < 2; attempt++)
        {
            ResetNeedsZero();
            Blow(s, 1, 1, ref rev, ref cur, ref b);
            Blow(s, 80, 4, ref rev, ref cur, ref b);
            for (int k = 0; k < 20; k++)
            {
                var m0 = s.ReadAutonomy(new(Me)).Actor!;
                if (m0.Place == "home" && m0.Step == null && m0.Storm is { Losses: var l } && l > attempt) break;
                Blow(s, 80, 1, ref rev, ref cur, ref b);
            }
        }
        RestoreNeedsFull();
        for (int cycle = 0; cycle < 2; cycle++)
        {
            Blow(s, 1, 2, ref rev, ref cur, ref b);
            Blow(s, 80, 4, ref rev, ref cur, ref b);
        }
        var pre = s.ReadAutonomy(new(Me)).Actor!;
        Require(pre.Place == "home" && pre.Storm != null && pre.Storm.Losses >= 2 && pre.Storm.Wind.Length >= 4,
            $"Setup: expected sheltered at home with Losses >= 2 and Wind >= 4; place={pre.Place}, storm={pre.Storm}");

        // With heat=token=food=0 on fresh calm (sev=1, now=200), boil (walked=2, just==true) and boil->sip fail WouldTry,
        // but must NOT set StormWaits=true so 3-step boil->sip->dine (walked=8 > 2) still executes tryIt and completes dine.
        ResetNeedsZero();
        var log = new List<LifeEvent>();
        long startTick = cur;
        Blow(s, 1, 11, ref rev, ref cur, ref b, log);
        Require(log.Any(e => e.Kind == "seek" && e.Tick == startTick) && log.Any(e => e.Kind == "completed" && e.Step?.ActionId == "dine"),
            $"Depth-1 boil failing WouldTry with just==true must not block immediate boil->sip->dine tryIt; events={string.Join(',', log.Select(e => $"{e.Tick}:{e.Kind}:{e.SiteId}:{e.Step?.ActionId ?? e.Step?.Destination}"))}");
    }

    // 5. A prefix rejected by InTime returns before HazardAllows so StormWaits remains false and cannot block
    // a deeper InTime-valid extension from executing.
    private static void InTimeBlockedPrefixDoesNotBlockLongerInTimeExtension(string directory)
    {
        var slot = Path.Combine(directory, "intime-blocked-prefix.sim");
        using var s = EngineSession.Connect(new(1, "intime-prefix", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("heat", 20, 0, Weight: 1));
        s.DefineNeed(new("token", 10, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineNeed(new("patrol", 100, 0, Weight: 1));
        s.DefineResource(new("leaf", 100));
        s.DefineResource(new("counter", 100));
        s.DefineResource(new("altar", 100));
        s.DefineResource(new("flag", 100));
        s.DefineResource(new("step_r", 100));
        s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 20)], Cost: 410));
        s.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -5), new("token", 5), new("food", 10)]));
        s.DefineAction(new("feast", 1, "altar", 1, 1, [new("heat", -5), new("token", -5), new("food", 50)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
        s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
        s.SupplyTarget(new("counter_t", "counter", 50, 1));
        s.SupplyTarget(new("altar_t", "altar", 50, 1));
        s.SupplyTarget(new("step_t", "step_r", 50, 1));
        s.SupplyTarget(new("shop_m", "flag", 50, 1));
        s.SupplyTarget(new("market_m", "flag", 50, 1));
        s.SupplyTarget(new("shrine_m", "flag", 50, 1));
        s.SupplyTarget(new("home_m", "flag", 50, 1));
        s.SetupAutonomy(new([
            new("home", ["shop"], ["home_m"]) { Sheltered = true },
            new("shop", ["home", "market"], ["leaf_t", "shop_m", "step_t"]),
            new("market", ["shop", "shrine"], ["counter_t", "market_m"]),
            new("shrine", ["market"], ["altar_t", "shrine_m"])
        ], Execution: "sim", Retention: 5_000));
        s.ReviseHabitat(new(1, "connect", "home", "shop", 2));
        s.ReviseHabitat(new(2, "connect", "shop", "home", 2));
        s.ReviseHabitat(new(3, "connect", "shop", "market", 3));
        s.ReviseHabitat(new(4, "connect", "market", "shop", 3));
        s.ReviseHabitat(new(5, "connect", "market", "shrine", 4));
        s.ReviseHabitat(new(6, "connect", "shrine", "market", 4));
        s.BindActor(new("hk-w0", Me, "person"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "heat", 20));
        s.AddNeed(new(Me, "token", 10));
        s.AddNeed(new(Me, "tour", 100));
        s.AddNeed(new(Me, "patrol", 100));
        s.EnrollActor(new(Me, "home", 80));

        long b = 0;
        TourAndReturnHome(s, ["shop_m", "market_m", "shrine_m", "home_m"], 0, ref b, 150);
        long cur = s.ReadAutonomy(new()).Tick;
        int rev = 0;
        SeedStormMemory(s, "intime-prefix", ref rev, ref cur, ref b);

        for (int cycle = 0; cycle < 3; cycle++)
        {
            Blow(s, 80, 4, ref rev, ref cur, ref b);
            Blow(s, 10, 8, ref rev, ref cur, ref b);
        }
        Blow(s, 80, 4, ref rev, ref cur, ref b);
        Blow(s, 10, 3, ref rev, ref cur, ref b);
        var preCheck = s.ReadAutonomy(new(Me)).Actor!;
        Require(preCheck.Storm != null && preCheck.Storm.Wind.Length >= 4, "Setup: expected seeded storm wind.");

        // Food=10 (HelpsAtZero==false). Duty (~5,000) beats boil->dine (~3,300 -> !InTime) and loses to boil->dine->feast (~14,000 < 16,000 gust).
        s.ReportNeedDelta(new("intime-prefix", "starve", Me, "food", -90, cur, "ops", "starve"));
        s.ReportNeedDelta(new("intime-prefix", "cool", Me, "heat", -18, cur, "ops", "cool"));
        s.ReportNeedDelta(new("intime-prefix", "spend", Me, "token", -8, cur, "ops", "spend"));
        Require(s.SetCommitment(new(Me, "duty", "ops", 1, "ping", cur + 3, cur + 5, Importance: 50, TargetId: "home_m")), "Setup: duty");
        Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 2, Depth: 4, Budget: 256)), "Setup: ambition");

        s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 20, ++rev, "weather", []));
        Pump(s, cur + 1, ref b);
        var act = s.ReadAutonomy(new(Me)).Actor!;
        Require(act.Step?.Purpose == "seek" && act.Step.Destination == "shop" && act.Search?.Depth == 3 && act.Storm?.Risky == "shrine",
            $"InTime-blocked prefix must not set StormWaits or block deeper InTime-valid extension; place={act.Place}, step={act.Step}, search={act.Search}, storm={act.Storm}");
    }

    // 6. A waiting depth>1 extension after a waiting prefix must still update waitsFor when calm exists so a sheltered non-home actor waits rather than stepping back to home.
    private static void WaitingHigherValueExtensionPreservesWaitsForAgainstStepBack(string directory)
    {
        var slot = Path.Combine(directory, "waitsfor-extension.sim");
        using var s = EngineSession.Connect(new(1, "waitsfor-ext", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("heat", 55, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineNeed(new("patrol", 100, 0, Weight: 1));
        s.DefineResource(new("leaf", 100));
        s.DefineResource(new("counter", 100));
        s.DefineResource(new("flag", 100));
        s.DefineResource(new("step_r", 100));
        s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 55)]));
        s.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -10), new("food", 55)]));
        s.DefineAction(new("ping", 1, "flag", 1, 2, [new("tour", 10)]));
        s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
        s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
        s.SupplyTarget(new("counter_t", "counter", 50, 1));
        s.SupplyTarget(new("step_t", "step_r", 50, 1));
        s.SupplyTarget(new("side_m", "flag", 50, 1));
        s.SupplyTarget(new("shrine_m", "flag", 50, 1));
        s.SupplyTarget(new("shop_m", "flag", 50, 1));
        s.SupplyTarget(new("home_m", "flag", 50, 1));
        s.SetupAutonomy(new([
            new("home", ["shop", "side"], ["home_m"]) { Sheltered = true },
            new("shop", ["home", "side", "shrine"], ["shop_m"]) { Sheltered = true },
            new("side", ["home", "shop", "shrine"], ["leaf_t", "step_t", "side_m"]),
            new("shrine", ["shop", "side"], ["counter_t", "shrine_m"])
        ], Execution: "sim", Retention: 5_000));
        int mapRev = 0;
        foreach (var (a, bSite, dist) in new[] { ("home", "shop", 3), ("home", "side", 5), ("shop", "side", 5), ("shop", "shrine", 6), ("side", "shrine", 2) })
        {
            s.ReviseHabitat(new(++mapRev, "connect", a, bSite, dist));
            s.ReviseHabitat(new(++mapRev, "connect", bSite, a, dist));
        }
        s.BindActor(new("hk-w0", Me, "person"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "heat", 55));
        s.AddNeed(new(Me, "tour", 100));
        s.AddNeed(new(Me, "patrol", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        TourAndReturnHome(s, ["side_m", "shrine_m", "shop_m", "home_m"], 0, ref b, 150);
        long cur = s.ReadAutonomy(new()).Tick;
        int rev = 0;
        SeedStormMemory(s, "waitsfor-ext", ref rev, ref cur, ref b, expectedDest: "side");

        for (int cycle = 0; cycle < 3; cycle++)
        {
            Blow(s, 80, 4, ref rev, ref cur, ref b);
            Blow(s, 10, 9, ref rev, ref cur, ref b);
        }
        Blow(s, 80, 4, ref rev, ref cur, ref b);

        s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 30, ++rev, "weather", []));
        Require(s.SetCommitment(new(Me, "visit-shop", "ops", 1, "ping", cur, cur + 15, Importance: 90, TargetId: "shop_m")), "Setup: visit-shop");
        for (int k = 0; k < 12; k++)
        {
            Pump(s, ++cur, ref b);
            var mid = s.ReadAutonomy(new(Me)).Actor!;
            if (mid.Place == "shop" && mid.Step?.ActionId == "ping") break;
        }
        var atShop = s.ReadAutonomy(new(Me)).Actor!;
        Require(atShop.Place == "shop" && atShop.Step?.ActionId == "ping", $"Setup: expected pinging at shop; place={atShop.Place}, step={atShop.Step}");

        s.ReportNeedDelta(new("waitsfor-ext", "cool", Me, "heat", -55, cur, "ops", "cool"));
        s.ReportNeedDelta(new("waitsfor-ext", "hunger", Me, "food", -55, cur, "ops", "hunger"));
        Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 2, Depth: 3, Budget: 256)), "Setup: ambition");

        for (int k = 0; k < 6; k++)
        {
            Pump(s, ++cur, ref b);
            var done = s.ReadAutonomy(new(Me)).Actor!;
            if (done.Goals!.Single(g => g.Rule.GoalId == "visit-shop").Fulfilled != null) break;
        }
        var waited = s.ReadAutonomy(new(Me)).Actor!;
        Require(waited.Place == "shop" && waited.Step == null && waited.Storm != null && cur - waited.Storm.Since == 5,
            $"Waiting higher-value extension must keep actor waiting at sheltered shop instead of returning home; place={waited.Place}, step={waited.Step}, calm={cur - waited.Storm?.Since}");

        Blow(s, 10, 4, ref rev, ref cur, ref b);
        Blow(s, 80, 4, ref rev, ref cur, ref b);
        s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 20, ++rev, "weather", []));
        Pump(s, ++cur, ref b);
        var departed = s.ReadAutonomy(new(Me)).Actor!;
        Require(departed.Step?.Purpose == "seek" && departed.Step.Destination == "side",
            $"Expected actor to depart from shop toward side in fresh calm; place={departed.Place}, step={departed.Step}");
    }

    // 7. A shorter smoky shortcut across Ways (rounds == 2) where required >= value must not bypass a safer road's storm wait.
    private static void SmokyShortcutInMultiWayExploreDoesNotBypassSafeRoadStormWait(string directory)
    {
        var slot = Path.Combine(directory, "smoky-shortcut.sim");
        using var s = EngineSession.Connect(new(1, "smoky-way", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("heat", 50, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineNeed(new("patrol", 100, 0, Weight: 1));
        s.DefineResource(new("leaf", 100));
        s.DefineResource(new("counter", 100));
        s.DefineResource(new("flag", 100));
        s.DefineResource(new("step_r", 100));
        s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 50)]));
        s.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -10), new("food", 50)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
        s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
        s.SupplyTarget(new("counter_t", "counter", 50, 1));
        s.SupplyTarget(new("step_t", "step_r", 50, 1));
        s.SupplyTarget(new("long_m", "flag", 50, 1));
        s.SupplyTarget(new("smoke_m", "flag", 50, 1));
        s.SupplyTarget(new("shop_m", "flag", 50, 1));
        s.SupplyTarget(new("market_m", "flag", 50, 1));
        s.SupplyTarget(new("home_m", "flag", 50, 1));
        s.SetupAutonomy(new([
            new("home", ["long_rd", "smoke_rd"], ["home_m"]) { Sheltered = true },
            new("long_rd", ["home", "shop"], ["long_m"]),
            new("smoke_rd", ["home", "shop"], ["smoke_m"]),
            new("shop", ["long_rd", "smoke_rd", "market"], ["leaf_t", "step_t", "shop_m"]),
            new("market", ["shop"], ["counter_t", "market_m"])
        ], Execution: "sim", Retention: 5_000));
        int mapRev = 0;
        foreach (var (a, bSite, dist) in new[] { ("home", "long_rd", 3), ("long_rd", "shop", 3), ("home", "smoke_rd", 2), ("smoke_rd", "shop", 3), ("shop", "market", 5) })
        {
            s.ReviseHabitat(new(++mapRev, "connect", a, bSite, dist));
            s.ReviseHabitat(new(++mapRev, "connect", bSite, a, dist));
        }
        s.BindActor(new("hk-w0", Me, "person"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "heat", 50));
        s.AddNeed(new(Me, "tour", 100));
        s.AddNeed(new(Me, "patrol", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        TourAndReturnHome(s, ["long_m", "smoke_m", "shop_m", "market_m", "home_m"], 0, ref b, 180);
        long cur = s.ReadAutonomy(new()).Tick;
        int rev = 0;
        SeedStormMemory(s, "smoky-way", ref rev, ref cur, ref b, expectedDest: "smoke_rd");

        for (int cycle = 0; cycle < 3; cycle++)
        {
            Blow(s, 80, 4, ref rev, ref cur, ref b);
            Blow(s, 10, 8, ref rev, ref cur, ref b);
        }
        Blow(s, 80, 4, ref rev, ref cur, ref b);
        Blow(s, 10, 4, ref rev, ref cur, ref b);

        var calmCheck = s.ReadAutonomy(new(Me)).Actor!;
        Require(calmCheck.Storm != null && cur - calmCheck.Storm.Since == 4,
            $"Setup: expected elapsed calm=4 before final wait tick; since={calmCheck.Storm?.Since}, cur={cur}");

        Require(s.ReportHazard(new("smoke", "site", 15, "smoke", cur, cur + 100, ++rev, "watch", ["smoke_rd"])), "Setup: smoke");
        s.ReportNeedDelta(new("smoky-way", "cool", Me, "heat", -50, cur, "ops", "cool"));
        s.ReportNeedDelta(new("smoky-way", "hunger", Me, "food", -50, cur, "ops", "hunger"));
        Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 2, Depth: 3, Budget: 256)), "Setup: ambition");

        s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 30, ++rev, "weather", []));
        Pump(s, cur, ref b);
        var held = s.ReadAutonomy(new(Me)).Actor!;
        Require(held.Place == "home" && held.Step == null && cur - held.Storm!.Since == 4,
            $"Smoky shortcut in multi-way Explore must not bypass safe road storm wait; place={held.Place}, step={held.Step}, calm={cur - held.Storm?.Since}");

        Blow(s, 10, 4, ref rev, ref cur, ref b);
        Blow(s, 80, 4, ref rev, ref cur, ref b);
        s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 20, ++rev, "weather", []));
        Pump(s, cur, ref b);
        var safeGo = s.ReadAutonomy(new(Me)).Actor!;
        Require(safeGo.Step?.Purpose == "seek" && safeGo.Step.Destination == "long_rd",
            $"Expected actor to depart via safe long_rd in fresh calm; place={safeGo.Place}, step={safeGo.Step}");
    }

    // 8. Storm.Risky and Arrives on a winning multi-step plan must reflect the winning extension (likely clears Risky; tryIt sets final target), never a stale prefix tryIt tag.
    private static void ExtensionRiskReflectsWinningPlanNotPrefix(string directory)
    {
        foreach (bool likelyExtension in new[] { true, false })
        {
            string tag = likelyExtension ? "likely" : "tryit";
            int foodGain = likelyExtension ? 40 : 35;
            var slot = Path.Combine(directory, $"ext-risk-{tag}.sim");
            using var s = EngineSession.Connect(new(1, $"ext-risk-{tag}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]), slot);
            s.DefineNeed(new("food", 100, 0, Weight: 1));
            s.DefineNeed(new("heat", 50, 0, Weight: 1));
            s.DefineNeed(new("tour", 100, 0, Weight: 1));
            s.DefineNeed(new("patrol", 100, 0, Weight: 1));
            s.DefineResource(new("leaf", 100));
            s.DefineResource(new("counter", 100));
            s.DefineResource(new("flag", 100));
            s.DefineResource(new("step_r", 100));
            s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 50)]));
            s.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -10), new("food", foodGain)]));
            s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
            s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
            s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
            s.SupplyTarget(new("counter_t", "counter", 50, 1));
            s.SupplyTarget(new("step_t", "step_r", 50, 1));
            s.SupplyTarget(new("shop_m", "flag", 50, 1));
            s.SupplyTarget(new("market_m", "flag", 50, 1));
            s.SupplyTarget(new("home_m", "flag", 50, 1));
            s.SetupAutonomy(new([
                new("home", ["shop"], ["home_m"]) { Sheltered = true },
                new("shop", ["home", "market"], ["leaf_t", "step_t", "shop_m"]),
                new("market", ["shop"], ["counter_t", "market_m"])
            ], Execution: "sim", Retention: 5_000));
            int mapRev = 0;
            foreach (var (a, bSite, dist) in new[] { ("home", "shop", 4), ("shop", "market", 2) })
            {
                s.ReviseHabitat(new(++mapRev, "connect", a, bSite, dist));
                s.ReviseHabitat(new(++mapRev, "connect", bSite, a, dist));
            }
            s.BindActor(new("hk-w0", Me, "person"));
            s.AddNeed(new(Me, "food", 100));
            s.AddNeed(new(Me, "heat", 50));
            s.AddNeed(new(Me, "tour", 100));
            s.AddNeed(new(Me, "patrol", 100));
            s.EnrollActor(new(Me, "home", 10));

            long b = 0;
            TourAndReturnHome(s, ["shop_m", "market_m", "home_m"], 0, ref b, 150);
            long cur = s.ReadAutonomy(new()).Tick;
            int rev = 0;
            SeedStormMemory(s, $"ext-risk-{tag}", ref rev, ref cur, ref b);

            for (int cycle = 0; cycle < 3; cycle++)
            {
                Blow(s, 80, 4, ref rev, ref cur, ref b);
                Blow(s, 10, 3, ref rev, ref cur, ref b);
            }
            Blow(s, 80, 4, ref rev, ref cur, ref b);
            Blow(s, 10, 9, ref rev, ref cur, ref b);
            Blow(s, 80, 4, ref rev, ref cur, ref b);

            s.ReportNeedDelta(new($"ext-risk-{tag}", "cool", Me, "heat", -50, cur, "ops", "cool"));
            s.ReportNeedDelta(new($"ext-risk-{tag}", "hunger", Me, "food", -foodGain, cur, "ops", "hunger"));
            Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 4, Depth: 3, Budget: 256)), "Setup: ambition");

            s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 20, ++rev, "weather", []));
            Pump(s, cur, ref b);
            var act = s.ReadAutonomy(new(Me)).Actor!;
            Require(act.Step?.Purpose == "seek" && act.Step.Destination == "shop" && act.Search?.Depth == 2,
                $"[{tag}] Expected depth-2 seek toward shop; place={act.Place}, step={act.Step}, search={act.Search}");
            if (likelyExtension)
                Require(act.Storm?.Risky == null && act.Storm?.Arrives == null,
                    $"[{tag}] Likely depth-2 winning plan must clear prefix tryIt Risky tag; storm={act.Storm}");
            else
                Require(act.Storm?.Risky == "market" && act.Storm?.Arrives == cur + 7,
                    $"[{tag}] TryIt depth-2 winning plan must set Risky=market and Arrives={cur + 7}, not prefix shop; storm={act.Storm}");
        }
    }

    // 9. An unused open road setting StormWaits must not block a completely sheltered (!Open) prefix in multi-way Explore.
    private static void ShelteredShortcutNotBlockedByUnusedOpenRoadStormWait(string directory)
    {
        var slot = Path.Combine(directory, "sheltered-shortcut.sim");
        using var s = EngineSession.Connect(new(1, "shelter-way", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("heat", 46, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineNeed(new("patrol", 100, 0, Weight: 1));
        s.DefineResource(new("leaf", 100));
        s.DefineResource(new("counter", 100));
        s.DefineResource(new("flag", 100));
        s.DefineResource(new("step_r", 100));
        s.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 46)]));
        s.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -10), new("food", 25)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.DefineAction(new("signal", 1, "step_r", 1, 1, [new("patrol", 100)]));
        s.SupplyTarget(new("leaf_t", "leaf", 50, 1));
        s.SupplyTarget(new("counter_t", "counter", 50, 1));
        s.SupplyTarget(new("step_t", "step_r", 50, 1));
        s.SupplyTarget(new("open_m", "flag", 50, 1));
        s.SupplyTarget(new("tunnel_m", "flag", 50, 1));
        s.SupplyTarget(new("shop_m", "flag", 50, 1));
        s.SupplyTarget(new("market_m", "flag", 50, 1));
        s.SupplyTarget(new("home_m", "flag", 50, 1));
        s.SetupAutonomy(new([
            new("home", ["open_rd", "tunnel"], ["home_m"]) { Sheltered = true },
            new("open_rd", ["home", "shop"], ["open_m", "step_t"]),
            new("tunnel", ["home", "shop"], ["tunnel_m"]) { Sheltered = true },
            new("shop", ["open_rd", "tunnel", "market"], ["leaf_t", "shop_m"]) { Sheltered = true },
            new("market", ["shop"], ["counter_t", "market_m"])
        ], Execution: "sim", Retention: 5_000));
        int mapRev = 0;
        foreach (var (a, bSite, dist) in new[] { ("home", "open_rd", 3), ("open_rd", "shop", 3), ("home", "tunnel", 1), ("tunnel", "shop", 2), ("shop", "market", 10) })
        {
            s.ReviseHabitat(new(++mapRev, "connect", a, bSite, dist));
            s.ReviseHabitat(new(++mapRev, "connect", bSite, a, dist));
        }
        s.BindActor(new("hk-w0", Me, "person"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "heat", 46));
        s.AddNeed(new(Me, "tour", 100));
        s.AddNeed(new(Me, "patrol", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        TourAndReturnHome(s, ["open_m", "tunnel_m", "shop_m", "market_m", "home_m"], 0, ref b, 180);
        long cur = s.ReadAutonomy(new()).Tick;
        int rev = 0;
        SeedStormMemory(s, "shelter-way", ref rev, ref cur, ref b, expectedDest: "open_rd");

        for (int cycle = 0; cycle < 3; cycle++)
        {
            Blow(s, 80, 4, ref rev, ref cur, ref b);
            Blow(s, 10, 8, ref rev, ref cur, ref b);
        }
        Blow(s, 80, 4, ref rev, ref cur, ref b);
        Blow(s, 10, 4, ref rev, ref cur, ref b);

        var calmCheck = s.ReadAutonomy(new(Me)).Actor!;
        Require(calmCheck.Storm != null && cur - calmCheck.Storm.Since == 4,
            $"Setup: expected elapsed calm=4 before check; since={calmCheck.Storm?.Since}, cur={cur}");

        Require(s.ReportHazard(new("smoke", "site", 15, "smoke", cur, cur + 100, ++rev, "watch", ["tunnel"])), "Setup: smoke");
        s.ReportNeedDelta(new("shelter-way", "cool", Me, "heat", -46, cur, "ops", "cool"));
        s.ReportNeedDelta(new("shelter-way", "hunger", Me, "food", -25, cur, "ops", "hunger"));
        Require(s.SetAmbition(new(Me, "food", 1, cur + 5_000, Importance: 4, Depth: 3, Budget: 256)), "Setup: ambition");

        s.ReportHazard(new("gale", "global", 10, "storm", cur, cur + 30, ++rev, "weather", []));
        Pump(s, cur, ref b);
        var act = s.ReadAutonomy(new(Me)).Actor!;
        Require(act.Step?.Purpose == "seek" && act.Step.Destination == "tunnel" && act.Search?.Depth == 2,
            $"Sheltered shortcut must not be blocked by unused open road storm wait; place={act.Place}, step={act.Step}, search={act.Search}");
    }
}
