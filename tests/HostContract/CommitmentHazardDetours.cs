#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>
/// Origin hazards and per-route detour distances/hazards stay consistent across WhenItHelps,
/// Earliest/SoonFor, PromisedSoon, and Options (#689).
/// </summary>
internal static class CommitmentHazardDetoursContract
{
    private const string Me = "a";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        OriginHazardDoesNotLetBlockedPromiseSuppressLocalFeast(directory);
        BlockedShortcutDetourMissesPromiseInWhenItHelpsAndPromisedSoon(directory);
        BlockedShortcutDetourDoesNotBeatCloserHomePromiseInOptions(directory);
        AllowedHazardousShortcutReachesPromiseAndBeatsSlowDetour(directory);
        KeptForPromiseUsesAllowedDetourWhenShortcutBlocked(directory);
        ReachableDetourParityAcrossExecutionAndEncodings(directory);
        OptionsAllowedDistancePreservesStormScratchState(directory);
        StormBlockedFutureCommitmentWaitsInShelterInsteadOfSteppingBackHome(directory);
        SecondaryHazardousShortcutDoesNotOverwriteAllowedPrimaryRouteInWhenItHelps(directory);
        SecondaryFasterRouteDoesNotEmitPhantomFallbackWhenPrimaryRouteIsAllowed(directory);
        SecondaryRouteSkippingAlreadyMatchedWindowDoesNotEmitPhantomFallback(directory);
        RecurringGoalWorthThenUsesArrivalWindowNotEarlierStillToCome(directory);
        Console.WriteLine("PASS: #689 commitment origin-hazard and per-route detour checks");
    }

    private static void Pump(EngineSession s, long tick, ref long batch, List<LifeEvent>? log = null, string? execution = null, Action? onRespondExecution = null)
    {
        string? session = execution == "mixed" ? s.ReadExecution(new()).SessionId : null;
        for (int i = 0; i < 16; i++)
        {
            var req = session != null
                ? new AdvanceRequest(tick, 16, ++batch) { SessionId = session }
                : new AdvanceRequest(tick, 16, ++batch);
            var a = s.AdvanceAutonomy(req);
            log?.AddRange(a.Events);
            bool any = false;
            foreach (var e in a.Events)
            {
                if (e.Kind == "awaiting" && e.Step != null)
                {
                    var reply = session != null
                        ? s.RespondExecution(new(session, e.ActorId!, s.ReadAutonomy(new(e.ActorId)).Actor!.Owner?.Revision ?? 0, e.Step.Token, true))
                        : s.RespondAutonomy(new(e.ActorId!, e.Step.Token, true));
                    if (session != null) onRespondExecution?.Invoke();
                    log?.Add(reply);
                    any = true;
                }
            }
            if (!any && a.CaughtUp) return;
        }
        throw new Exception($"Pump did not converge at tick {tick}");
    }

    private static long TourAndReturnHome(EngineSession s, string[] pingTargets, long startTick, ref long batch, int maxTicks, string? execution = null)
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
            Pump(s, t, ref batch, execution: execution);
            var act = s.ReadAutonomy(new(Me)).Actor!;
            bool allDone = pingTargets.Length == 0 || act.Goals!.Where(g => g.Rule.GoalId.StartsWith("tour-", StringComparison.Ordinal)).All(g => g.Fulfilled != null);
            if (act.Place == "home" && act.Step == null && allDone) return t;
            t++;
        }
        var stuck = s.ReadAutonomy(new(Me)).Actor!;
        throw new Exception($"Actor did not return idle to home by t={t}: place={stuck.Place}, step={stuck.Step}");
    }

    // 1. Origin hazard in WhenItHelps: high origin danger suppresses unworthily dangerous promised lunch so local high-value feast runs;
    // low origin danger below lunch value still lets lunch suppress the slower feast.
    private static void OriginHazardDoesNotLetBlockedPromiseSuppressLocalFeast(string directory)
    {
        foreach (int severity in new[] { 50, 20 })
        {
            string worldId = $"origin-{severity}";
            var slot = Path.Combine(directory, $"{worldId}.sim");
            using var s = EngineSession.Connect(new(1, worldId, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
            s.DefineNeed(new("food", 100, 0, Weight: 2));
            s.DefineNeed(new("tour", 100, 0, Weight: 1));
            s.DefineResource(new("feast_r", 10));
            s.DefineResource(new("plate", 10));
            s.DefineResource(new("flag", 10));
            s.DefineAction(new("eat_feast", 1, "feast_r", 1, 20, [new("food", 100)]));
            s.DefineAction(new("eat_lunch", 1, "plate", 1, 10, [new("food", 5)]));
            s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
            s.SupplyTarget(new("feast_t", "feast_r", 5, 1));
            s.SupplyTarget(new("lunch_t", "plate", 5, 1));
            s.SupplyTarget(new("inn_m", "flag", 5, 1));
            s.SupplyTarget(new("home_m", "flag", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["inn"], ["feast_t", "home_m"]),
                new("inn", ["home"], ["lunch_t", "inn_m"])
            ], Execution: "sim", Retention: 200));
            s.BindActor(new("hk-a", Me, "unit"));
            s.AddNeed(new(Me, "food", 100));
            s.AddNeed(new(Me, "tour", 100));
            s.EnrollActor(new(Me, "home", 10));

            long b = 0;
            long tNow = TourAndReturnHome(s, ["inn_m", "home_m"], 0, ref b, 40);
            s.ReportNeedDelta(new(worldId, "starve", Me, "food", -100, tNow, "ops", "starve"));
            s.ReportHazard(new("smoke-home", "site", severity, "smoke", tNow, tNow + 50, 1, "env", ["home"]));
            Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tNow + 3, tNow + 13, Importance: 50, TargetId: "lunch_t")),
                "Setup: lunch");

            var log = new List<LifeEvent>();
            for (long t = tNow + 1; t <= tNow + 25; t++)
                Pump(s, t, ref b, log);

            bool ateFeastEarly = log.Any(e => e.Kind == "act" && e.Step?.ActionId == "eat_feast" && e.Tick <= tNow + 13);
            bool keptLunch = s.ReadAutonomy(new(Me)).Actor!.Goals!.Single(g => g.Rule.GoalId == "lunch").Fulfilled != null;
            if (severity == 50)
                Require(ateFeastEarly && log.Any(e => e.Kind == "completed" && e.Step?.ActionId == "eat_feast"),
                    $"sev=50 (10,000 > lunch~6,949) should eat local feast (20,000) immediately; events={string.Join(",", log.Select(e => e.Tick + ":" + e.Kind + ":" + e.Step?.ActionId))}");
            else
                Require(!ateFeastEarly && keptLunch,
                    $"sev=20 (4,000 < lunch~6,949) should wait for and keep lunch before any slow feast; ateFeastEarly={ateFeastEarly}, keptLunch={keptLunch}");
        }
    }

    // 2a. Blocked fast route vs slow allowed detour where the promise misses on the allowed detour:
    // neither WhenItHelps (local fallback) nor PromisedSoon (exploration) may witness the unreachable promise.
    private static void BlockedShortcutDetourMissesPromiseInWhenItHelpsAndPromisedSoon(string directory)
    {
        foreach (bool withLocal in new[] { true, false })
        {
            var slot = Path.Combine(directory, withLocal ? "detour-local.sim" : "detour-explore.sim");
            using var s = EngineSession.Connect(new(1, "detour-split", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
            s.DefineNeed(new("food", 100, 0, Weight: 1));
            s.DefineNeed(new("tour", 100, 0, Weight: 1));
            s.DefineResource(new("snack_r", 10));
            s.DefineResource(new("plate", 10));
            s.DefineResource(new("flag", 10));
            s.DefineAction(new("eat_local", 1, "snack_r", 1, 20, [new("food", 20)]));
            s.DefineAction(new("eat_lunch", 1, "plate", 1, 10, [new("food", withLocal ? 8 : 5)]));
            s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
            if (withLocal) s.SupplyTarget(new("local_t", "snack_r", 5, 1));
            s.SupplyTarget(new("lunch_t", "plate", 5, 1));
            s.SupplyTarget(new("bad_m", "flag", 5, 1));
            s.SupplyTarget(new("m1_m", "flag", 5, 1));
            s.SupplyTarget(new("m2_m", "flag", 5, 1));
            s.SupplyTarget(new("inn_m", "flag", 5, 1));
            s.SupplyTarget(new("home_m", "flag", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["bad1", "mild1"], withLocal ? ["local_t", "home_m"] : ["home_m"]),
                new("bad1", ["home", "inn"], ["bad_m"]),
                new("mild1", ["home", "mild2"], ["m1_m"]),
                new("mild2", ["mild1", "inn"], ["m2_m"]),
                new("inn", ["bad1", "mild2"], ["lunch_t", "inn_m"])
            ], Execution: "sim", Retention: 400));
            s.ReviseHabitat(new(1, "connect", "home", "mild1", 4));
            s.ReviseHabitat(new(2, "connect", "mild1", "home", 4));
            s.ReviseHabitat(new(3, "connect", "mild1", "mild2", 4));
            s.ReviseHabitat(new(4, "connect", "mild2", "mild1", 4));
            s.ReviseHabitat(new(5, "connect", "mild2", "inn", 4));
            s.ReviseHabitat(new(6, "connect", "inn", "mild2", 4));
            s.BindActor(new("hk-a", Me, "unit"));
            s.AddNeed(new(Me, "food", 100));
            s.AddNeed(new(Me, "tour", 100));
            s.EnrollActor(new(Me, "home", 10));

            long b = 0;
            long tNow = TourAndReturnHome(s, ["bad_m", "inn_m", "m2_m", "m1_m", "home_m"], 0, ref b, 150);
            if (!withLocal)
            {
                s.ReviseHabitat(new(7, "add", "wild"));
                s.ReviseHabitat(new(8, "connect", "home", "wild", 1));
                s.ReviseHabitat(new(9, "connect", "wild", "home", 1));
            }
            s.ReportNeedDelta(new("detour-split", "starve", Me, "food", -100, tNow, "ops", "starve"));
            s.ReportHazard(new("h-bad", "site", withLocal ? 10 : 12, "fire", tNow, tNow + 100, 1, "env", ["bad1"]));
            s.ReportHazard(new("h-mild", "site", 6, "smoke", tNow, tNow + 100, 1, "env", ["mild1", "mild2"]));
            Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", withLocal ? tNow + 5 : tNow + 2, withLocal ? tNow + 15 : tNow + 13, Importance: withLocal ? 1 : 10, TargetId: "lunch_t")),
                "Setup: lunch");

            var log = new List<LifeEvent>();
            Pump(s, tNow + 1, ref b, log);
            var act = s.ReadAutonomy(new(Me)).Actor!;
            if (withLocal)
                Require(act.Step?.ActionId == "eat_local" || log.Any(e => e.Kind == "act" && e.Step?.ActionId == "eat_local"),
                    $"WhenItHelps split-route should allow eat_local; got choice={act.Choice}, step={act.Step}, log={string.Join(",", log.Select(e => e.Kind + ":" + e.SiteId + ":" + e.Step?.ActionId))}");
            else
                Require(log.Any(e => e.Kind == "arrived" && e.SiteId == "wild") || act.Step is { Purpose: "explore", Destination: "wild" },
                    $"PromisedSoon split-route should explore wild; got choice={act.Choice}, step={act.Step}, log={string.Join(",", log.Select(e => e.Kind + ":" + e.SiteId + ":" + e.Step?.Purpose + ":" + e.Step?.Destination))}");
        }

        // Allowed-shortcut control for withLocal = false: when bad1 is passable (sev=1, hazard 200 < lunch ~1,975),
        // PromisedSoon/WhenItHelps keep lunch covered and the actor sets off through bad1 instead of exploring wild.
        {
            var slot = Path.Combine(directory, "detour-explore-allowed.sim");
            using var s = EngineSession.Connect(new(1, "detour-allowed", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
            s.DefineNeed(new("food", 100, 0, Weight: 1));
            s.DefineNeed(new("tour", 100, 0, Weight: 1));
            s.DefineResource(new("plate", 10));
            s.DefineResource(new("flag", 10));
            s.DefineAction(new("eat_lunch", 1, "plate", 1, 10, [new("food", 5)]));
            s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
            s.SupplyTarget(new("lunch_t", "plate", 5, 1));
            s.SupplyTarget(new("bad_m", "flag", 5, 1));
            s.SupplyTarget(new("m1_m", "flag", 5, 1));
            s.SupplyTarget(new("m2_m", "flag", 5, 1));
            s.SupplyTarget(new("inn_m", "flag", 5, 1));
            s.SupplyTarget(new("home_m", "flag", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["bad1", "mild1"], ["home_m"]),
                new("bad1", ["home", "inn"], ["bad_m"]),
                new("mild1", ["home", "mild2"], ["m1_m"]),
                new("mild2", ["mild1", "inn"], ["m2_m"]),
                new("inn", ["bad1", "mild2"], ["lunch_t", "inn_m"])
            ], Execution: "sim", Retention: 400));
            s.ReviseHabitat(new(1, "connect", "home", "mild1", 4));
            s.ReviseHabitat(new(2, "connect", "mild1", "home", 4));
            s.ReviseHabitat(new(3, "connect", "mild1", "mild2", 4));
            s.ReviseHabitat(new(4, "connect", "mild2", "mild1", 4));
            s.ReviseHabitat(new(5, "connect", "mild2", "inn", 4));
            s.ReviseHabitat(new(6, "connect", "inn", "mild2", 4));
            s.BindActor(new("hk-a", Me, "unit"));
            s.AddNeed(new(Me, "food", 100));
            s.AddNeed(new(Me, "tour", 100));
            s.EnrollActor(new(Me, "home", 10));

            long b = 0;
            long tNow = TourAndReturnHome(s, ["bad_m", "inn_m", "m2_m", "m1_m", "home_m"], 0, ref b, 150);
            s.ReviseHabitat(new(7, "add", "wild"));
            s.ReviseHabitat(new(8, "connect", "home", "wild", 1));
            s.ReviseHabitat(new(9, "connect", "wild", "home", 1));
            s.ReportNeedDelta(new("detour-allowed", "starve", Me, "food", -100, tNow, "ops", "starve"));
            s.ReportHazard(new("h-bad", "site", 1, "fire", tNow, tNow + 100, 1, "env", ["bad1"]));
            s.ReportHazard(new("h-mild", "site", 6, "smoke", tNow, tNow + 100, 1, "env", ["mild1", "mild2"]));
            Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tNow + 2, tNow + 13, Importance: 10, TargetId: "lunch_t")),
                "Setup: lunch");

            var log = new List<LifeEvent>();
            for (long t = tNow + 1; t <= tNow + 14; t++)
                Pump(s, t, ref b, log);

            Require(!log.Any(e => e.SiteId == "wild" && e.Tick > tNow) &&
                    log.Any(e => e.Kind == "arrived" && e.SiteId == "bad1" && e.Tick > tNow) &&
                    s.ReadAutonomy(new(Me)).Actor!.Goals!.Single(g => g.Rule.GoalId == "lunch").Fulfilled != null,
                $"Allowed shortcut should keep lunch without exploring wild; log={string.Join(",", log.Select(e => e.Tick + ":" + e.Kind + ":" + e.SiteId + ":" + e.Step?.ActionId))}");
        }
    }

    // 2b. Options FirstAllowedDistance matches Search.Alone's first allowed route when shortest route is hazard-blocked,
    // so a slow allowed detour does not prematurely finish before a closer home commitment.
    private static void BlockedShortcutDetourDoesNotBeatCloserHomePromiseInOptions(string directory)
    {
        var slot = Path.Combine(directory, "options-detour.sim");
        using var s = EngineSession.Connect(new(1, "options-detour", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineResource(new("snack_r", 10));
        s.DefineResource(new("plate", 10));
        s.DefineResource(new("flag", 10));
        s.DefineAction(new("eat_snack", 1, "snack_r", 1, 1, [new("food", 8)]));
        s.DefineAction(new("eat_lunch", 1, "plate", 1, 6, [new("food", 8)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.SupplyTarget(new("snack_t", "snack_r", 5, 1));
        s.SupplyTarget(new("lunch_t", "plate", 5, 1));
        s.SupplyTarget(new("bad_m", "flag", 5, 1));
        s.SupplyTarget(new("m1_m", "flag", 5, 1));
        s.SupplyTarget(new("m2_m", "flag", 5, 1));
        s.SupplyTarget(new("inn_m", "flag", 5, 1));
        s.SupplyTarget(new("home_m", "flag", 5, 1));
        s.SetupAutonomy(new([
            new("home", ["bad1", "mild1"], ["lunch_t", "home_m"]),
            new("bad1", ["home", "inn"], ["bad_m"]),
            new("mild1", ["home", "mild2"], ["m1_m"]),
            new("mild2", ["mild1", "inn"], ["m2_m"]),
            new("inn", ["bad1", "mild2"], ["snack_t", "inn_m"])
        ], Execution: "sim", Retention: 400));
        s.ReviseHabitat(new(1, "connect", "home", "mild1", 4));
        s.ReviseHabitat(new(2, "connect", "mild1", "home", 4));
        s.ReviseHabitat(new(3, "connect", "mild1", "mild2", 4));
        s.ReviseHabitat(new(4, "connect", "mild2", "mild1", 4));
        s.ReviseHabitat(new(5, "connect", "mild2", "inn", 4));
        s.ReviseHabitat(new(6, "connect", "inn", "mild2", 4));
        s.BindActor(new("hk-a", Me, "unit"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "tour", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        long tNow = TourAndReturnHome(s, ["bad_m", "inn_m", "m2_m", "m1_m", "home_m"], 0, ref b, 150);
        s.ReportNeedDelta(new("options-detour", "starve", Me, "food", -100, tNow, "ops", "starve"));
        s.ReportHazard(new("h-bad", "site", 10, "fire", tNow, tNow + 100, 1, "env", ["bad1"]));
        s.ReportHazard(new("h-mild", "site", 6, "smoke", tNow, tNow + 100, 1, "env", ["mild1", "mild2"]));
        Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tNow + 5, tNow + 11, Importance: 1, TargetId: "lunch_t")),
            "Setup: lunch");

        var log = new List<LifeEvent>();
        for (long t = tNow + 1; t <= tNow + 12; t++)
            Pump(s, t, ref b, log);

        var act = s.ReadAutonomy(new(Me)).Actor!;
        Require(act.Goals!.Single(g => g.Rule.GoalId == "lunch").Fulfilled != null && !log.Any(e => e.Kind == "arrived"),
            $"Actor should wait at home and keep lunch rather than taking slow detour; place={act.Place}, events={string.Join(",", log.Select(e => e.Kind + ":" + e.SiteId + ":" + e.Step?.ActionId))}");
    }

    // Direction 1: o.Route is slow safe detour (dist=15).
    // Subcase A: WhenItHelps sees allowed hazardous shortcut (dist=2) for promised lunch at inn and avoids slow local meal.
    // Subcase B: Options FirstAllowedDistance matches Search.Alone's first allowed route (detour dist=15) rather than taking min (2),
    // so home lunch stays protected against a detour trip.
    private static void AllowedHazardousShortcutReachesPromiseAndBeatsSlowDetour(string directory)
    {
        // Subcase A: WhenItHelps sees fast allowed shortcut for promised lunch at inn and avoids slow local meal.
        {
            var slot = Path.Combine(directory, "dir1-when.sim");
            using var s = EngineSession.Connect(new(1, "dir1-when", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
            s.DefineNeed(new("food", 100, 0, Weight: 1));
            s.DefineNeed(new("tour", 100, 0, Weight: 1));
            s.DefineResource(new("slow_r", 10));
            s.DefineResource(new("plate", 10));
            s.DefineResource(new("flag", 10));
            s.DefineAction(new("eat_slow", 1, "slow_r", 1, 25, [new("food", 60)]));
            s.DefineAction(new("eat_lunch", 1, "plate", 1, 10, [new("food", 50)]));
            s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
            s.SupplyTarget(new("slow_t", "slow_r", 5, 1));
            s.SupplyTarget(new("lunch_t", "plate", 5, 1));
            s.SupplyTarget(new("fire_m", "flag", 5, 1));
            s.SupplyTarget(new("det_m", "flag", 5, 1));
            s.SupplyTarget(new("inn_m", "flag", 5, 1));
            s.SupplyTarget(new("home_m", "flag", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["fireRoad", "detour"], ["slow_t", "home_m"]),
                new("fireRoad", ["home", "inn"], ["fire_m"]),
                new("detour", ["home", "inn"], ["det_m"]),
                new("inn", ["fireRoad", "detour"], ["lunch_t", "inn_m"])
            ], Execution: "sim", Retention: 400));
            s.ReviseHabitat(new(1, "connect", "home", "detour", 7));
            s.ReviseHabitat(new(2, "connect", "detour", "home", 7));
            s.ReviseHabitat(new(3, "connect", "detour", "inn", 8));
            s.ReviseHabitat(new(4, "connect", "inn", "detour", 8));
            s.BindActor(new("hk-a", Me, "unit"));
            s.AddNeed(new(Me, "food", 100));
            s.AddNeed(new(Me, "tour", 100));
            s.EnrollActor(new(Me, "home", 10));

            long b = 0;
            long tNow = TourAndReturnHome(s, ["fire_m", "inn_m", "det_m", "home_m"], 0, ref b, 150);
            s.ReportNeedDelta(new("dir1-when", "starve", Me, "food", -100, tNow, "ops", "starve"));
            s.ReportHazard(new("fire", "site", 10, "fire", tNow, tNow + 100, 1, "env", ["fireRoad"]));
            Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tNow + 5, tNow + 15, Importance: 50, TargetId: "lunch_t")),
                "Setup: lunch");

            var log = new List<LifeEvent>();
            for (long t = tNow + 1; t <= tNow + 16; t++)
                Pump(s, t, ref b, log);

            Require(!log.Any(e => e.Kind == "act" && e.Step?.ActionId == "eat_slow") &&
                    s.ReadAutonomy(new(Me)).Actor!.Goals!.Single(g => g.Rule.GoalId == "lunch").Fulfilled != null,
                $"Actor should wait for and take shortcut to keep lunch; events={string.Join(",", log.Select(e => e.Kind + ":" + e.SiteId + ":" + e.Step?.ActionId))}");
        }

        // Subcase B: Options FirstAllowedDistance matches Search.Alone's first allowed route (detour dist=15),
        // so it protects closer home lunch against a detour trip instead of using blocked/skipped shortcut distance.
        {
            var slot = Path.Combine(directory, "dir1-options.sim");
            using var s = EngineSession.Connect(new(1, "dir1-options", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
            s.DefineNeed(new("food", 100, 0, Weight: 2));
            s.DefineNeed(new("tour", 100, 0, Weight: 1));
            s.DefineResource(new("snack_r", 10));
            s.DefineResource(new("plate", 10));
            s.DefineResource(new("flag", 10));
            s.DefineAction(new("eat_snack", 1, "snack_r", 1, 1, [new("food", 50)]));
            s.DefineAction(new("eat_lunch", 1, "plate", 1, 10, [new("food", 15)]));
            s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
            s.SupplyTarget(new("snack_t", "snack_r", 5, 1));
            s.SupplyTarget(new("lunch_t", "plate", 5, 1));
            s.SupplyTarget(new("fire_m", "flag", 5, 1));
            s.SupplyTarget(new("det_m", "flag", 5, 1));
            s.SupplyTarget(new("inn_m", "flag", 5, 1));
            s.SupplyTarget(new("home_m", "flag", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["fireRoad", "detour"], ["lunch_t", "home_m"]),
                new("fireRoad", ["home", "inn"], ["fire_m"]),
                new("detour", ["home", "inn"], ["det_m"]),
                new("inn", ["fireRoad", "detour"], ["snack_t", "inn_m"])
            ], Execution: "sim", Retention: 400));
            s.ReviseHabitat(new(1, "connect", "home", "detour", 7));
            s.ReviseHabitat(new(2, "connect", "detour", "home", 7));
            s.ReviseHabitat(new(3, "connect", "detour", "inn", 8));
            s.ReviseHabitat(new(4, "connect", "inn", "detour", 8));
            s.BindActor(new("hk-a", Me, "unit"));
            s.AddNeed(new(Me, "food", 100));
            s.AddNeed(new(Me, "tour", 100));
            s.EnrollActor(new(Me, "home", 10));

            long b = 0;
            long tNow = TourAndReturnHome(s, ["fire_m", "inn_m", "det_m", "home_m"], 0, ref b, 150);
            s.ReportNeedDelta(new("dir1-options", "starve", Me, "food", -100, tNow, "ops", "starve"));
            s.ReportHazard(new("fire", "site", 10, "fire", tNow, tNow + 100, 1, "env", ["fireRoad"]));
            Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tNow + 4, tNow + 14, Importance: 1, TargetId: "lunch_t")),
                "Setup: lunch");

            var log = new List<LifeEvent>();
            for (long t = tNow + 1; t <= tNow + 15; t++)
                Pump(s, t, ref b, log);

            var act = s.ReadAutonomy(new(Me)).Actor!;
            Require(act.Goals!.Single(g => g.Rule.GoalId == "lunch").Fulfilled != null && !log.Any(e => e.Kind == "arrived"),
                $"FirstAllowedDistance should use Search.Alone's detour (dist=15) and stay home for lunch; events={string.Join(",", log.Select(e => e.Kind + ":" + e.SiteId + ":" + e.Step?.ActionId))}");
        }
    }

    // 5. KeptForPromise / Earliest: when shortcut is hazard-blocked and safe detour arrives too late for the promised window,
    // actor does not hold the target unproductively and takes the safe detour as an ordinary action.
    private static void KeptForPromiseUsesAllowedDetourWhenShortcutBlocked(string directory)
    {
        var slot = Path.Combine(directory, "earliest-detour.sim");
        using var s = EngineSession.Connect(new(1, "earliest-detour", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineResource(new("plate", 10));
        s.DefineResource(new("flag", 10));
        s.DefineAction(new("eat_lunch", 1, "plate", 1, 10, [new("food", 50)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.SupplyTarget(new("lunch_t", "plate", 5, 1));
        s.SupplyTarget(new("bad_m", "flag", 5, 1));
        s.SupplyTarget(new("m1_m", "flag", 5, 1));
        s.SupplyTarget(new("m2_m", "flag", 5, 1));
        s.SupplyTarget(new("m3_m", "flag", 5, 1));
        s.SupplyTarget(new("inn_m", "flag", 5, 1));
        s.SupplyTarget(new("home_m", "flag", 5, 1));
        s.SetupAutonomy(new([
            new("home", ["bad1", "m1"], ["home_m"]),
            new("bad1", ["home", "inn"], ["bad_m"]),
            new("m1", ["home", "m2"], ["m1_m"]),
            new("m2", ["m1", "m3"], ["m2_m"]),
            new("m3", ["m2", "inn"], ["m3_m"]),
            new("inn", ["bad1", "m3"], ["lunch_t", "inn_m"])
        ], Execution: "sim", Retention: 500));
        s.ReviseHabitat(new(1, "connect", "home", "m1", 4));
        s.ReviseHabitat(new(2, "connect", "m1", "home", 4));
        s.ReviseHabitat(new(3, "connect", "m1", "m2", 4));
        s.ReviseHabitat(new(4, "connect", "m2", "m1", 4));
        s.ReviseHabitat(new(5, "connect", "m2", "m3", 4));
        s.ReviseHabitat(new(6, "connect", "m3", "m2", 4));
        s.ReviseHabitat(new(7, "connect", "m3", "inn", 3));
        s.ReviseHabitat(new(8, "connect", "inn", "m3", 3));
        s.BindActor(new("hk-a", Me, "unit"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "tour", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        long tNow = TourAndReturnHome(s, ["bad_m", "inn_m", "m3_m", "m2_m", "m1_m", "home_m"], 0, ref b, 200);
        s.ReportNeedDelta(new("earliest-detour", "starve", Me, "food", -100, tNow, "ops", "starve"));
        // bad1 (dist 2): Danger = 9,000 > WorthThen (~7,600); WeightedRoutes rank = 900,200.
        // m1->m2->m3->inn (dist 15): Danger = 4,000 < Score (7,485); WeightedRoutes rank = 1,201,500 > 900,200.
        s.ReportHazard(new("h-bad", "site", 45, "fire", tNow, tNow + 100, 1, "env", ["bad1"]));
        s.ReportHazard(new("h-mild", "site", 20, "smoke", tNow, tNow + 100, 1, "env", ["m1", "m2", "m3"]));
        Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tNow + 12, tNow + 22, Importance: 1, TargetId: "lunch_t")),
            "Setup: lunch");

        var log = new List<LifeEvent>();
        for (long t = tNow + 1; t <= tNow + 21; t++)
            Pump(s, t, ref b, log);

        Require(log.Any(e => e.Kind == "act" && e.Step?.ActionId == "eat_lunch" && e.Tick < tNow + 22) &&
                !log.Any(e => e.SiteId == "bad1" && e.Tick > tNow),
            $"Actor should not wait past window for blocked bad1 or walk into bad1; events={string.Join(",", log.Select(e => e.Tick + ":" + e.Kind + ":" + e.SiteId + ":" + e.Step?.ActionId))}");
    }

    // 6. Reachable safe detour parity across sim/host/mixed and plain/br1/br2 with Save + Reopen mid-run.
    private static void ReachableDetourParityAcrossExecutionAndEncodings(string directory)
    {
        string? baseline = null;
        foreach (string execution in new[] { "sim", "host", "mixed" })
            foreach (string? encoding in new[] { null, "br1", "br2" })
            {
                var slot = Path.Combine(directory, $"parity-{execution}-{encoding ?? "plain"}.sim");
                HostManifest manifest = new(1, "parity", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
                {
                    CheckpointEncoding = encoding
                };
                var s = EngineSession.Connect(manifest, slot);
                var trace = new List<string>();
                try
                {
                    s.DefineNeed(new("food", 100, 0, Weight: 1));
                    s.DefineNeed(new("tour", 100, 0, Weight: 1));
                    s.DefineResource(new("slow_r", 10));
                    s.DefineResource(new("plate", 10));
                    s.DefineResource(new("flag", 10));
                    s.DefineAction(new("eat_slow", 1, "slow_r", 1, 20, [new("food", 60)]));
                    s.DefineAction(new("eat_lunch", 1, "plate", 1, 8, [new("food", 8)]));
                    s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
                    s.SupplyTarget(new("slow_t", "slow_r", 5, 1));
                    s.SupplyTarget(new("lunch_t", "plate", 5, 1));
                    s.SupplyTarget(new("fire_m", "flag", 5, 1));
                    s.SupplyTarget(new("det_m", "flag", 5, 1));
                    s.SupplyTarget(new("inn_m", "flag", 5, 1));
                    s.SupplyTarget(new("home_m", "flag", 5, 1));
                    s.SetupAutonomy(new([
                        new("home", ["fireRoad", "detour"], ["slow_t", "home_m"]),
                        new("fireRoad", ["home", "inn"], ["fire_m"]),
                        new("detour", ["home", "inn"], ["det_m"]),
                        new("inn", ["fireRoad", "detour"], ["lunch_t", "inn_m"])
                    ], Execution: execution, Retention: 400));
                    s.ReviseHabitat(new(1, "connect", "home", "detour", 3));
                    s.ReviseHabitat(new(2, "connect", "detour", "home", 3));
                    s.ReviseHabitat(new(3, "connect", "detour", "inn", 3));
                    s.ReviseHabitat(new(4, "connect", "inn", "detour", 3));
                    s.BindActor(new("hk-a", Me, "unit"));
                    s.AddNeed(new(Me, "food", 100));
                    s.AddNeed(new(Me, "tour", 100));
                    s.EnrollActor(new(Me, "home", 10));

                    long b = 0;
                    long tNow = TourAndReturnHome(s, ["fire_m", "inn_m", "det_m", "home_m"], 0, ref b, 150, execution: execution);
                    if (execution == "mixed")
                    {
                        var ex = s.ReadExecution(new(Me));
                        Require(s.SetExecutor(new(ex.SessionId, Me, "host", ex.Revision!.Value + 1, ex.Batch, ex.Turns!.Value)),
                            "Setup: mixed mode handoff to host");
                    }
                    s.ReportNeedDelta(new("parity", "starve", Me, "food", -100, tNow, "ops", "starve"));
                    s.ReportHazard(new("fire", "site", 80, "fire", tNow, tNow + 100, 1, "env", ["fireRoad"]));
                    Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tNow + 10, tNow + 20, Importance: 1, TargetId: "lunch_t")),
                        "Setup: lunch");

                    int respondExecutionCalls = 0;
                    for (long t = tNow + 1; t <= tNow + 20; t++)
                    {
                        var tickEvents = new List<LifeEvent>();
                        Pump(s, t, ref b, tickEvents, execution: execution, onRespondExecution: () => respondExecutionCalls++);
                        foreach (var e in tickEvents)
                        {
                            if (e.Kind is "arrived" or "act" or "completed")
                                trace.Add($"{t - tNow}:{e.Kind}:{e.SiteId}:{e.Step?.ActionId}");
                        }
                        if (t == tNow + 2 || t == tNow + 6)
                        {
                            s.Save();
                            s.Dispose();
                            s = EngineSession.Connect(manifest, slot);
                        }
                    }

                    if (execution == "mixed")
                        Require(respondExecutionCalls > 0, "mixed mode must execute steps via RespondExecution");

                    Require(s.ReadAutonomy(new(Me)).Actor!.Goals!.Single(g => g.Rule.GoalId == "lunch").Fulfilled != null,
                        $"{execution}/{encoding ?? "plain"} failed to keep lunch via detour");
                    string sig = string.Join("|", trace);
                    Require(trace.Any(x => x.Contains(":arrived:detour:", StringComparison.Ordinal)) &&
                            !trace.Any(x => x.Contains(":arrived:fireRoad:", StringComparison.Ordinal)) &&
                            !trace.Any(x => x.EndsWith(":eat_slow", StringComparison.Ordinal)),
                        $"{execution}/{encoding ?? "plain"} unexpected trace: {sig}");
                    baseline ??= sig;
                    Require(sig == baseline, $"{execution}/{encoding ?? "plain"} diverged from baseline:\n{sig}\nvs\n{baseline}");
                }
                finally
                {
                    s.Dispose();
                }
            }
    }

    // 7. PureHazardProbe in FirstAllowedDistance and WhenItHelps isolates waitsFor (StepBack) and risky
    // (SetsOff / Storm.Risky / Storm.Wins); lookAgain is also saved/restored defensively (clamped by ComputeSleepDelay when wants && !blockedForShelter).
    private static void OptionsAllowedDistancePreservesStormScratchState(string directory)
    {
        (string Place, string? StepPurpose, string? StepDest, string? StepAction, string? ChoiceReason, long? StormSince, int StormLosses, string? StormRisky) RunStormCase(bool withDecoy)
        {
            var slot = Path.Combine(directory, withDecoy ? "storm-decoy.sim" : "storm-base.sim");
            using var s = EngineSession.Connect(new(1, "storm-probe", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
            s.DefineNeed(new("food", 100, 0, Weight: 1));
            s.DefineNeed(new("warmth", 100, 0, Weight: 1));
            s.DefineNeed(new("tour", 100, 0, Weight: 1));
            s.DefineResource(new("feast_r", 10));
            s.DefineResource(new("plate", 10));
            s.DefineResource(new("tea_r", 10));
            s.DefineResource(new("flag", 10));
            s.DefineAction(new("eat_decoy", 1, "feast_r", 1, 20, [new("food", 60)]));
            s.DefineAction(new("eat_lunch", 1, "plate", 1, 6, [new("food", 40)]));
            s.DefineAction(new("drink_tea", 1, "tea_r", 1, 1, [new("warmth", 40)]));
            s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
            if (withDecoy) s.SupplyTarget(new("decoy_t", "feast_r", 5, 1));
            s.SupplyTarget(new("lunch_t", "plate", 5, 1));
            s.SupplyTarget(new("tea_t", "tea_r", 5, 1));
            s.SupplyTarget(new("open_m", "flag", 5, 1));
            s.SupplyTarget(new("field_m", "flag", 5, 1));
            s.SupplyTarget(new("inn_m", "flag", 5, 1));
            s.SupplyTarget(new("home_m", "flag", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["inn"], ["tea_t", "home_m"]),
                new("inn", ["home", "field", "open"], ["lunch_t", "inn_m"]) { Sheltered = true },
                new("field", ["inn"], withDecoy ? ["decoy_t", "field_m"] : ["field_m"]),
                new("open", ["inn"], ["open_m"])
            ], Execution: "sim", Retention: 400));
            s.ReviseHabitat(new(1, "connect", "home", "inn", 1));
            s.ReviseHabitat(new(2, "connect", "inn", "home", 1));
            s.ReviseHabitat(new(3, "connect", "inn", "field", 4));
            s.ReviseHabitat(new(4, "connect", "field", "inn", 4));
            s.ReviseHabitat(new(5, "connect", "inn", "open", 2));
            s.ReviseHabitat(new(6, "connect", "open", "inn", 2));
            s.BindActor(new("hk-a", Me, "unit"));
            s.AddNeed(new(Me, "food", 100));
            s.AddNeed(new(Me, "warmth", 100));
            s.AddNeed(new(Me, "tour", 100));
            s.EnrollActor(new(Me, "home", 10));

            long b = 0;
            long tOpen = TourAndReturnHome(s, ["field_m", "open_m", "home_m"], 0, ref b, 100);
            s.ReportNeedDelta(new("storm-probe", "tour", Me, "tour", -90, tOpen, "ops", "tour"));
            s.ReportHazard(new("gale", "global", 1, "storm", tOpen, tOpen + 12, 1, "weather", []));
            Require(s.SetCommitment(new(Me, "step-out", "ops", 1, "ping", tOpen + 4, tOpen + 6, Importance: 5, TargetId: "open_m")),
                "Setup: step-out");
            for (long t = tOpen + 1; t <= tOpen + 2; t++) Pump(s, t, ref b);
            s.ReportHazard(new("gale", "global", 80, "storm", tOpen + 2, tOpen + 12, 2, "weather", []));
            for (long t = tOpen + 3; t <= tOpen + 6; t++) Pump(s, t, ref b);
            s.ReportNeedDelta(new("storm-probe", "tour-fix", Me, "tour", 90, tOpen + 6, "ops", "tour"));

            long cur = tOpen + 6;
            int rev = 3;
            void Hold(int sev, int ticks, long until)
            {
                s.ReportHazard(new("gale", "global", sev, "storm", cur, until, rev++, "weather", []));
                for (int i = 1; i <= ticks; i++) Pump(s, cur + i, ref b);
                cur += ticks;
            }
            Hold(1, 6, cur + 10);
            Hold(80, 2, cur + 10);
            Hold(1, 3, cur + 10);
            Hold(80, 2, cur + 10);
            Hold(1, 3, cur + 10);
            Hold(80, 2, cur + 10);
            long calmAt = cur;
            s.ReportHazard(new("gale", "global", 5, "storm", calmAt, calmAt + 100, rev++, "weather", []));
            Pump(s, calmAt + 1, ref b);

            var act0 = s.ReadAutonomy(new(Me)).Actor!;
            Require(act0.Place == "inn" && act0.Storm != null && act0.Storm.Severity == 5 && act0.Storm.Since == calmAt,
                $"Setup: expected sheltered inn at Severity=5, Since={calmAt}; place={act0.Place}, storm={act0.Storm}");

            long tCheck = s.ReadAutonomy(new()).Tick;
            s.ReportNeedDelta(new("storm-probe", "starve", Me, "food", -100, tCheck, "ops", "starve"));
            s.ReportNeedDelta(new("storm-probe", "chill", Me, "warmth", -80, tCheck, "ops", "chill"));
            Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tCheck + 5, tCheck + 11, Importance: 1, TargetId: "lunch_t")),
                "Setup: lunch");
            Pump(s, tCheck + 1, ref b);
            var act = s.ReadAutonomy(new(Me)).Actor!;
            Require(act.Storm != null,
                $"Setup: expected FeltStorm; place={act.Place}, storm={act.Storm}");
            if (!withDecoy)
                Require(act.Place == "home" && act.Step is { Purpose: "act", ActionId: "drink_tea" } && act.Choice?.Reason == "need",
                    $"Expected base case to arrive at home and drink_tea; place={act.Place}, step={act.Step}, choice={act.Choice}");
            return (act.Place, act.Step?.Purpose, act.Step?.Destination, act.Step?.ActionId, act.Choice?.Reason, act.Storm!.Since, act.Storm.Losses, act.Storm.Risky);
        }

        (string? Risky, long? Arrives, int Wins) RunRiskyStormCase(bool withDecoy)
        {
            var slot = Path.Combine(directory, withDecoy ? "storm-risky-decoy.sim" : "storm-risky-base.sim");
            using var s = EngineSession.Connect(new(1, "storm-risky", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
            s.DefineNeed(new("food", 100, 0, Weight: 1));
            s.DefineNeed(new("warmth", 100, 0, Weight: 1));
            s.DefineNeed(new("tour", 100, 0, Weight: 1));
            s.DefineResource(new("feast_r", 10));
            s.DefineResource(new("plate", 10));
            s.DefineResource(new("tea_r", 10));
            s.DefineResource(new("flag", 10));
            s.DefineAction(new("eat_decoy", 1, "feast_r", 1, 20, [new("food", 10)]));
            s.DefineAction(new("eat_lunch", 1, "plate", 1, 6, [new("food", 40)]));
            s.DefineAction(new("drink_tea", 1, "tea_r", 1, 1, [new("warmth", 40)]));
            s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
            if (withDecoy) s.SupplyTarget(new("decoy_t", "feast_r", 5, 1));
            s.SupplyTarget(new("lunch_t", "plate", 5, 1));
            s.SupplyTarget(new("tea_t", "tea_r", 5, 1));
            s.SupplyTarget(new("open_m", "flag", 5, 1));
            s.SupplyTarget(new("field_m", "flag", 5, 1));
            s.SupplyTarget(new("inn_m", "flag", 5, 1));
            s.SupplyTarget(new("home_m", "flag", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["inn"], withDecoy ? ["tea_t", "decoy_t", "home_m"] : ["tea_t", "home_m"]),
                new("inn", ["home", "field", "open"], ["lunch_t", "inn_m"]) { Sheltered = true },
                new("field", ["inn"], ["field_m"]),
                new("open", ["inn"], ["open_m"])
            ], Execution: "sim", Retention: 400));
            s.ReviseHabitat(new(1, "connect", "home", "inn", 1));
            s.ReviseHabitat(new(2, "connect", "inn", "home", 1));
            s.ReviseHabitat(new(3, "connect", "inn", "field", 4));
            s.ReviseHabitat(new(4, "connect", "field", "inn", 4));
            s.ReviseHabitat(new(5, "connect", "inn", "open", 2));
            s.ReviseHabitat(new(6, "connect", "open", "inn", 2));
            s.BindActor(new("hk-a", Me, "unit"));
            s.AddNeed(new(Me, "food", 100));
            s.AddNeed(new(Me, "warmth", 100));
            s.AddNeed(new(Me, "tour", 100));
            s.EnrollActor(new(Me, "home", 10));

            long b = 0;
            long tOpen = TourAndReturnHome(s, ["field_m", "open_m", "home_m"], 0, ref b, 100);
            s.ReportNeedDelta(new("storm-risky", "tour", Me, "tour", -90, tOpen, "ops", "tour"));
            s.ReportHazard(new("gale", "global", 1, "storm", tOpen, tOpen + 12, 1, "weather", []));
            Require(s.SetCommitment(new(Me, "step-out", "ops", 1, "ping", tOpen + 4, tOpen + 6, Importance: 5, TargetId: "open_m")),
                "Setup: step-out");
            for (long t = tOpen + 1; t <= tOpen + 2; t++) Pump(s, t, ref b);
            s.ReportHazard(new("gale", "global", 80, "storm", tOpen + 2, tOpen + 12, 2, "weather", []));
            for (long t = tOpen + 3; t <= tOpen + 6; t++) Pump(s, t, ref b);
            s.ReportNeedDelta(new("storm-risky", "tour-fix", Me, "tour", 90, tOpen + 6, "ops", "tour"));

            long cur = tOpen + 6;
            int rev = 3;
            void Hold(int sev, int ticks, long until)
            {
                s.ReportHazard(new("gale", "global", sev, "storm", cur, until, rev++, "weather", []));
                for (int i = 1; i <= ticks; i++) Pump(s, cur + i, ref b);
                cur += ticks;
            }
            Hold(1, 5, cur + 10);
            Hold(80, 2, cur + 10);
            Hold(1, 2, cur + 10);
            Hold(80, 2, cur + 10);
            long calmAt = cur;
            s.ReportHazard(new("gale", "global", 5, "storm", calmAt, calmAt + 100, rev++, "weather", []));
            Pump(s, calmAt + 1, ref b);

            var act0 = s.ReadAutonomy(new(Me)).Actor!;
            Require(act0.Place == "inn" && act0.Storm != null && act0.Storm.Severity == 5 && act0.Storm.Since == calmAt,
                $"Setup: expected sheltered inn at Severity=5, Since={calmAt}; place={act0.Place}, storm={act0.Storm}");

            long tCheck = s.ReadAutonomy(new()).Tick;
            s.ReportNeedDelta(new("storm-risky", "starve", Me, "food", -100, tCheck, "ops", "starve"));
            s.ReportNeedDelta(new("storm-risky", "chill", Me, "warmth", -80, tCheck, "ops", "chill"));
            Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tCheck + 5, tCheck + 11, Importance: 1, TargetId: "lunch_t")),
                "Setup: lunch");
            Pump(s, tCheck + 1, ref b);
            var act = s.ReadAutonomy(new(Me)).Actor!;
            Require(act.Place == "home" && act.Step is { Purpose: "act", ActionId: "drink_tea" } && act.Storm != null,
                $"Expected arrival at home acting drink_tea; place={act.Place}, step={act.Step}, storm={act.Storm}");
            var (risky, arrives) = (act.Storm!.Risky, act.Storm.Arrives);
            Pump(s, tCheck + 2, ref b);
            var act2 = s.ReadAutonomy(new(Me)).Actor!;
            if (!withDecoy)
                Require(risky == null && arrives == null && act2.Storm!.Wins == 0,
                    $"Expected non-risky base drink_tea; risky={risky}, arrives={arrives}, wins={act2.Storm?.Wins}");
            return (risky, arrives, act2.Storm!.Wins);
        }

        var baseState = RunStormCase(withDecoy: false);
        var decoyState = RunStormCase(withDecoy: true);
        Require(baseState == decoyState,
            $"Filtered decoy leaked storm scratch state into waitsFor/StepBack: base={baseState} vs decoy={decoyState}");
        var baseRisky = RunRiskyStormCase(withDecoy: false);
        var decoyRisky = RunRiskyStormCase(withDecoy: true);
        Require(baseRisky == decoyRisky,
            $"Filtered decoy leaked storm scratch state into risky/Wins: base={baseRisky} vs decoy={decoyRisky}");
    }

    // 8. When sheltered away from home with no urgent need (wants == false) and a future commitment whose
    // WorthThen passes OnlyTheStorm but fails StaysCalm, calling Later() before waitsFor/StepBack
    // lets Ahead record waitsFor so the actor stays in shelter waiting for calm instead of stepping back home.
    private static void StormBlockedFutureCommitmentWaitsInShelterInsteadOfSteppingBackHome(string directory)
    {
        var slot = Path.Combine(directory, "storm-future-wait.sim");
        using var s = EngineSession.Connect(new(1, "storm-future", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineResource(new("feast_r", 10));
        s.DefineResource(new("flag", 10));
        s.DefineAction(new("eat_decoy", 1, "feast_r", 1, 10, [new("tour", 10)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.SupplyTarget(new("decoy_t", "feast_r", 5, 1));
        s.SupplyTarget(new("open_m", "flag", 5, 1));
        s.SupplyTarget(new("field_m", "flag", 5, 1));
        s.SupplyTarget(new("inn_m", "flag", 5, 1));
        s.SupplyTarget(new("home_m", "flag", 5, 1));
        s.SetupAutonomy(new([
            new("home", ["inn"], ["home_m"]) { Sheltered = true },
            new("inn", ["home", "field", "open"], ["inn_m"]) { Sheltered = true },
            new("field", ["inn"], ["decoy_t", "field_m"]),
            new("open", ["inn"], ["open_m"])
        ], Execution: "sim", Retention: 400));
        s.ReviseHabitat(new(1, "connect", "home", "inn", 1));
        s.ReviseHabitat(new(2, "connect", "inn", "home", 1));
        s.ReviseHabitat(new(3, "connect", "inn", "field", 4));
        s.ReviseHabitat(new(4, "connect", "field", "inn", 4));
        s.ReviseHabitat(new(5, "connect", "inn", "open", 2));
        s.ReviseHabitat(new(6, "connect", "open", "inn", 2));
        s.BindActor(new("hk-a", Me, "unit"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "tour", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        long tOpen = TourAndReturnHome(s, ["field_m", "open_m", "home_m"], 0, ref b, 100);
        s.ReportNeedDelta(new("storm-future", "tour", Me, "tour", -90, tOpen, "ops", "tour"));
        s.ReportHazard(new("gale", "global", 1, "storm", tOpen, tOpen + 12, 1, "weather", []));
        Require(s.SetCommitment(new(Me, "step-out", "ops", 1, "ping", tOpen + 4, tOpen + 6, Importance: 5, TargetId: "open_m")),
            "Setup: step-out");
        for (long t = tOpen + 1; t <= tOpen + 2; t++) Pump(s, t, ref b);
        s.ReportHazard(new("gale", "global", 80, "storm", tOpen + 2, tOpen + 12, 2, "weather", []));
        for (long t = tOpen + 3; t <= tOpen + 6; t++) Pump(s, t, ref b);
        s.ReportNeedDelta(new("storm-future", "tour-fix", Me, "tour", 90, tOpen + 6, "ops", "tour"));

        long cur = tOpen + 6;
        int rev = 3;
        s.ReportHazard(new("home-block", "site", 50, "smoke", cur, cur + 20, 1, "env", ["home"]));
        void Hold(int sev, int ticks, long until)
        {
            s.ReportHazard(new("gale", "global", sev, "storm", cur, until, rev++, "weather", []));
            for (int i = 1; i <= ticks; i++) Pump(s, cur + i, ref b);
            cur += ticks;
        }
        Hold(1, 6, cur + 10);
        Hold(80, 2, cur + 10);
        Hold(1, 3, cur + 10);
        Hold(80, 2, cur + 10);
        Hold(1, 3, cur + 10);
        Hold(80, 2, cur + 10);

        long calmAt = cur;
        s.ReportHazard(new("gale", "global", 10, "storm", calmAt, calmAt + 100, rev++, "weather", []));
        Pump(s, calmAt + 1, ref b);

        var act0 = s.ReadAutonomy(new(Me)).Actor!;
        Require(act0.Place == "inn" && act0.Step == null && act0.Storm != null && act0.Storm.Severity == 10 && act0.Storm.Since == calmAt,
            $"Setup: expected sheltered inn at Severity=10, Since={calmAt}; place={act0.Place}, step={act0.Step}, storm={act0.Storm}");

        long tCheck = s.ReadAutonomy(new()).Tick;
        Require(s.SetCommitment(new(Me, "feast_goal", "ops", 1, "eat_decoy", tCheck + 6, tCheck + 30, Importance: 40, TargetId: "decoy_t")),
            "Setup: feast_goal");
        Pump(s, tCheck + 1, ref b);

        var act = s.ReadAutonomy(new(Me)).Actor!;
        Require(act.Place == "inn" && act.Step == null && act.Choice?.Reason == "sheltered",
            $"Actor should wait in inn shelter for storm-blocked future commitment rather than stepping back home; place={act.Place}, step={act.Step}, choice={act.Choice}");
    }

    // 9. When o.Route (safe detour) already satisfies an open goal and passes HazardAllows, a later faster
    // hazardous shortcut must not overwrite soon.Done in WhenItHelps, because Arbitrate picks o.Route first.
    private static void SecondaryHazardousShortcutDoesNotOverwriteAllowedPrimaryRouteInWhenItHelps(string directory)
    {
        var slot = Path.Combine(directory, "secondary-open-route.sim");
        using var s = EngineSession.Connect(new(1, "sec-open", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineResource(new("snack_r", 10));
        s.DefineResource(new("lunch_r", 10));
        s.DefineResource(new("flag", 10));
        s.DefineAction(new("eat_snack", 1, "snack_r", 1, 10, [new("food", 100)]));
        s.DefineAction(new("eat_lunch", 1, "lunch_r", 1, 4, [new("food", 5)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.SupplyTarget(new("snack_t", "snack_r", 5, 1));
        s.SupplyTarget(new("lunch_t", "lunch_r", 5, 1));
        s.SupplyTarget(new("safe1_m", "flag", 5, 1));
        s.SupplyTarget(new("mild1_m", "flag", 5, 1));
        s.SupplyTarget(new("inn_m", "flag", 5, 1));
        s.SupplyTarget(new("home_m", "flag", 5, 1));
        s.SetupAutonomy(new([
            new("home", ["safe1", "mild1"], ["snack_t", "home_m"]),
            new("safe1", ["home", "inn"], ["safe1_m"]),
            new("mild1", ["home", "inn"], ["mild1_m"]),
            new("inn", ["safe1", "mild1"], ["lunch_t", "inn_m"])
        ], Execution: "sim", Retention: 400));
        s.ReviseHabitat(new(1, "connect", "home", "safe1", 8));
        s.ReviseHabitat(new(2, "connect", "safe1", "home", 8));
        s.ReviseHabitat(new(3, "connect", "safe1", "inn", 7));
        s.ReviseHabitat(new(4, "connect", "inn", "safe1", 7));
        s.ReviseHabitat(new(5, "connect", "home", "mild1", 1));
        s.ReviseHabitat(new(6, "connect", "mild1", "home", 1));
        s.ReviseHabitat(new(7, "connect", "mild1", "inn", 1));
        s.ReviseHabitat(new(8, "connect", "inn", "mild1", 1));
        s.BindActor(new("hk-a", Me, "unit"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "tour", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        TourAndReturnHome(s, ["safe1_m", "mild1_m", "inn_m", "home_m"], 0, ref b, 150);
        long tCheck = s.ReadAutonomy(new()).Tick;
        s.ReportNeedDelta(new("sec-open", "starve", Me, "food", -100, tCheck, "ops", "starve"));
        s.ReportHazard(new("mild-smoke", "site", 1, "smoke", tCheck, tCheck + 100, 1, "env", ["mild1"]));
        Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tCheck, tCheck + 20, Importance: 1, Urgency: 0, TargetId: "lunch_t")),
            "Setup: lunch");

        var log = new List<LifeEvent>();
        for (long t = tCheck; t <= tCheck + 15; t++)
            Pump(s, t, ref b, log);

        bool startedSnackImmediately = log.Any(e => e.Kind == "act" && e.SiteId == "home" && e.Step?.ActionId == "eat_snack" && e.Tick == tCheck);
        bool completedSnack = log.Any(e => e.Kind == "completed" && e.Step?.ActionId == "eat_snack");
        bool soughtBeforeSnack = log.Any(e => e.Step?.Purpose == "seek" && e.Tick < tCheck + 10);
        Require(startedSnackImmediately && completedSnack && !soughtBeforeSnack,
            $"Secondary faster shortcut must not overwrite primary safe detour soon.Done; started={startedSnackImmediately}, completed={completedSnack}, soughtEarly={soughtBeforeSnack}, events={string.Join(',', log.Select(e => $"{e.Tick}:{e.Kind}:{e.SiteId}:{e.Step?.ActionId ?? e.Step?.Destination}"))}");
    }

    // 10. When o.Route already satisfies waySoon and passes HazardAllows/InTimeForRight, a later faster
    // non-promised route must not emit a phantom bestElseDone fallback that defeats soon.Done.
    private static void SecondaryFasterRouteDoesNotEmitPhantomFallbackWhenPrimaryRouteIsAllowed(string directory)
    {
        var slot = Path.Combine(directory, "secondary-phantom-else.sim");
        using var s = EngineSession.Connect(new(1, "sec-else", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineResource(new("other_r", 10));
        s.DefineResource(new("lunch_r", 10));
        s.DefineResource(new("flag", 10));
        s.DefineAction(new("eat_other", 1, "other_r", 1, 25, [new("food", 50)]));
        s.DefineAction(new("eat_lunch", 1, "lunch_r", 1, 4, [new("food", 5)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.SupplyTarget(new("other_t", "other_r", 5, 1));
        s.SupplyTarget(new("lunch_t", "lunch_r", 5, 1));
        s.SupplyTarget(new("safe1_m", "flag", 5, 1));
        s.SupplyTarget(new("mild1_m", "flag", 5, 1));
        s.SupplyTarget(new("inn_m", "flag", 5, 1));
        s.SupplyTarget(new("home_m", "flag", 5, 1));
        s.SetupAutonomy(new([
            new("home", ["safe1", "mild1"], ["other_t", "home_m"]),
            new("safe1", ["home", "inn"], ["safe1_m"]),
            new("mild1", ["home", "inn"], ["mild1_m"]),
            new("inn", ["safe1", "mild1"], ["lunch_t", "inn_m"])
        ], Execution: "sim", Retention: 400));
        s.ReviseHabitat(new(1, "connect", "home", "safe1", 8));
        s.ReviseHabitat(new(2, "connect", "safe1", "home", 8));
        s.ReviseHabitat(new(3, "connect", "safe1", "inn", 7));
        s.ReviseHabitat(new(4, "connect", "inn", "safe1", 7));
        s.ReviseHabitat(new(5, "connect", "home", "mild1", 1));
        s.ReviseHabitat(new(6, "connect", "mild1", "home", 1));
        s.ReviseHabitat(new(7, "connect", "mild1", "inn", 1));
        s.ReviseHabitat(new(8, "connect", "inn", "mild1", 1));
        s.BindActor(new("hk-a", Me, "unit"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "tour", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        TourAndReturnHome(s, ["safe1_m", "mild1_m", "inn_m", "home_m"], 0, ref b, 150);
        long tCheck = s.ReadAutonomy(new()).Tick;
        s.ReportNeedDelta(new("sec-else", "starve", Me, "food", -100, tCheck, "ops", "starve"));
        s.ReportHazard(new("mild-smoke", "site", 1, "smoke", tCheck, tCheck + 100, 1, "env", ["mild1"]));
        Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tCheck + 10, tCheck + 20, Importance: 1, Urgency: 0, TargetId: "lunch_t")),
            "Setup: lunch");

        var log = new List<LifeEvent>();
        for (long t = tCheck; t <= tCheck + 25; t++)
            Pump(s, t, ref b, log);

        bool startedOther = log.Any(e => e.Kind == "act" && e.Step?.ActionId == "eat_other");
        bool walkedSafe = log.Any(e => e.Kind == "arrived" && e.SiteId == "safe1" && e.Tick >= tCheck);
        bool walkedMild = log.Any(e => e.SiteId == "mild1" && e.Tick >= tCheck);
        bool keptLunch = s.ReadAutonomy(new(Me)).Actor!.Goals!.Single(g => g.Rule.GoalId == "lunch").Fulfilled != null;
        Require(!startedOther && walkedSafe && !walkedMild && keptLunch,
            $"Secondary faster route must not emit phantom bestElseDone; startedOther={startedOther}, safe={walkedSafe}, mild={walkedMild}, keptLunch={keptLunch}, events={string.Join(',', log.Select(e => $"{e.Tick}:{e.Kind}:{e.SiteId}:{e.Step?.ActionId ?? e.Step?.Destination}"))}");
    }

    // 11. When o.Route matches a goal window in matchedWindows while failing ordinary HazardAllows (firstAllowedSeen == false),
    // a faster secondary route skipping that matched window (via SoonFor for lunchOffset=14 or open for lunchOffset=2)
    // must set waySoon = true so it does not emit a phantom bestElseDone.
    private static void SecondaryRouteSkippingAlreadyMatchedWindowDoesNotEmitPhantomFallback(string directory)
    {
        foreach (long lunchOffset in new[] { 14L, 2L })
        {
            string worldId = $"sec-skip-{lunchOffset}";
            var slot = Path.Combine(directory, $"{worldId}.sim");
            using var s = EngineSession.Connect(new(1, worldId, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
            s.DefineNeed(new("food", 100, 0, Weight: 1));
            s.DefineNeed(new("tour", 100, 0, Weight: 1));
            s.DefineResource(new("lunch_r", 10));
            s.DefineResource(new("big_r", 10));
            s.DefineResource(new("flag", 10));
            s.DefineAction(new("eat_lunch", 1, "lunch_r", 1, 14, [new("food", 11)], Cost: 65));
            s.DefineAction(new("eat_big", 1, "big_r", 1, 20, [new("food", 12)]));
            s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
            s.SupplyTarget(new("lunch_t", "lunch_r", 5, 1));
            s.SupplyTarget(new("big_t", "big_r", 5, 1));
            s.SupplyTarget(new("safe1_m", "flag", 5, 1));
            s.SupplyTarget(new("mild1_m", "flag", 5, 1));
            s.SupplyTarget(new("inn_m", "flag", 5, 1));
            s.SupplyTarget(new("home_m", "flag", 5, 1));
            s.SetupAutonomy(new([
                new("home", ["safe1", "mild1"], ["big_t", "home_m"]),
                new("safe1", ["home", "inn"], ["safe1_m"]),
                new("mild1", ["home", "inn"], ["mild1_m"]),
                new("inn", ["safe1", "mild1"], ["lunch_t", "inn_m"])
            ], Execution: "sim", Retention: 400));
            s.ReviseHabitat(new(1, "connect", "home", "safe1", 8));
            s.ReviseHabitat(new(2, "connect", "safe1", "home", 8));
            s.ReviseHabitat(new(3, "connect", "safe1", "inn", 7));
            s.ReviseHabitat(new(4, "connect", "inn", "safe1", 7));
            s.ReviseHabitat(new(5, "connect", "home", "mild1", 1));
            s.ReviseHabitat(new(6, "connect", "mild1", "home", 1));
            s.ReviseHabitat(new(7, "connect", "mild1", "inn", 1));
            s.ReviseHabitat(new(8, "connect", "inn", "mild1", 1));
            s.BindActor(new("hk-a", Me, "unit"));
            s.AddNeed(new(Me, "food", 100));
            s.AddNeed(new(Me, "tour", 100));
            s.EnrollActor(new(Me, "home", 10));

            long b = 0;
            TourAndReturnHome(s, ["safe1_m", "mild1_m", "inn_m", "home_m"], 0, ref b, 150);
            long tCheck = s.ReadAutonomy(new()).Tick;
            s.ReportNeedDelta(new(worldId, "starve", Me, "food", -100, tCheck, "ops", "starve"));
            s.ReportHazard(new("home-smoke", "site", 10, "smoke", tCheck, tCheck + 100, 1, "env", ["home"]));
            s.ReportHazard(new("mild-smoke", "site", 1, "smoke", tCheck, tCheck + 100, 1, "env", ["mild1"]));
            Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tCheck + lunchOffset, tCheck + 29, Importance: 1, Urgency: 0, TargetId: "lunch_t")),
                "Setup: lunch");
            Require(s.SetCommitment(new(Me, "big", "ops", 1, "eat_big", tCheck + 50, tCheck + 80, Importance: 1, Urgency: 0, TargetId: "big_t")),
                "Setup: big");

            var log = new List<LifeEvent>();
            for (long t = tCheck; t <= tCheck + 22; t++)
                Pump(s, t, ref b, log);

            bool startedBigImmediately = log.Any(e => e.Kind == "act" && e.SiteId == "home" && e.Step?.ActionId == "eat_big" && e.Tick == tCheck);
            bool completedBig = log.Any(e => e.Kind == "completed" && e.Step?.ActionId == "eat_big");
            Require(startedBigImmediately && completedBig,
                $"Secondary route skipping matched window (offset={lunchOffset}) must set waySoon = true and not suppress eat_big via phantom fallback; started={startedBigImmediately}, completed={completedBig}, events={string.Join(',', log.Select(e => $"{e.Tick}:{e.Kind}:{e.SiteId}:{e.Step?.ActionId ?? e.Step?.Destination}"))}");
        }
    }

    // 12. Recurring commitment WorthThen must use the arrival period window (Window(c, start)), not an earlier StillToCome(g),
    // so landing in period 1 does not clamp urgency slack to 0 and falsely let a blocked hazardous lunch suppress local eat_feast.
    private static void RecurringGoalWorthThenUsesArrivalWindowNotEarlierStillToCome(string directory)
    {
        var slot = Path.Combine(directory, "recurring-worththen-window.sim");
        using var s = EngineSession.Connect(new(1, "rec-wt", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        s.DefineNeed(new("food", 100, 0, Weight: 1));
        s.DefineNeed(new("tour", 100, 0, Weight: 1));
        s.DefineResource(new("feast_r", 10));
        s.DefineResource(new("lunch_r", 10));
        s.DefineResource(new("flag", 10));
        s.DefineAction(new("eat_feast", 1, "feast_r", 1, 20, [new("food", 100)]));
        s.DefineAction(new("eat_lunch", 1, "lunch_r", 1, 4, [new("food", 5)]));
        s.DefineAction(new("ping", 1, "flag", 1, 1, [new("tour", 10)]));
        s.SupplyTarget(new("feast_t", "feast_r", 5, 1));
        s.SupplyTarget(new("lunch_t", "lunch_r", 5, 1));
        s.SupplyTarget(new("inn_m", "flag", 5, 1));
        s.SupplyTarget(new("home_m", "flag", 5, 1));
        s.SetupAutonomy(new([
            new("home", ["inn"], ["feast_t", "home_m"]),
            new("inn", ["home"], ["lunch_t", "inn_m"])
        ], Execution: "sim", Retention: 400));
        s.ReviseHabitat(new(1, "connect", "home", "inn", 11));
        s.ReviseHabitat(new(2, "connect", "inn", "home", 11));
        s.BindActor(new("hk-a", Me, "unit"));
        s.AddNeed(new(Me, "food", 100));
        s.AddNeed(new(Me, "tour", 100));
        s.EnrollActor(new(Me, "home", 10));

        long b = 0;
        TourAndReturnHome(s, ["inn_m", "home_m"], 0, ref b, 100);
        long tCheck = s.ReadAutonomy(new()).Tick;
        s.ReportNeedDelta(new("rec-wt", "starve", Me, "food", -100, tCheck, "ops", "starve"));
        s.ReportHazard(new("inn-danger", "site", 25, "fire", tCheck, tCheck + 100, 1, "env", ["inn"]));
        Require(s.SetCommitment(new(Me, "lunch", "ops", 1, "eat_lunch", tCheck, tCheck + 10, Period: 10, Importance: 1, Urgency: 100, TargetId: "lunch_t")),
            "Setup: recurring lunch");

        var log = new List<LifeEvent>();
        for (long t = tCheck; t <= tCheck + 22; t++)
            Pump(s, t, ref b, log);

        bool startedFeastImmediately = log.Any(e => e.Kind == "act" && e.SiteId == "home" && e.Step?.ActionId == "eat_feast" && e.Tick == tCheck);
        bool completedFeast = log.Any(e => e.Kind == "completed" && e.Step?.ActionId == "eat_feast");
        Require(startedFeastImmediately && completedFeast,
            $"Recurring goal WorthThen must use arrival window instead of inflating urgency from StillToCome; started={startedFeastImmediately}, completed={completedFeast}, events={string.Join(',', log.Select(e => $"{e.Tick}:{e.Kind}:{e.SiteId}:{e.Step?.ActionId ?? e.Step?.Destination}"))}");
    }
}
