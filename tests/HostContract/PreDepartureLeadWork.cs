#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>
/// #696: Permit safe local/detour work before leaving for an unvisited commitment lead when return
/// routes fit safely, while preserving conservative departure when they cannot.
/// </summary>
internal static class PreDepartureLeadWorkContract
{
    public static void Check(string directory)
    {
        SevenOpUnvisitedLeadStartsBeforeDeparture();
        PairedEvidenceDiscriminator();
        DetourStayDurationEnforced();
        HazardousReturnBlocksLowValueDetour();
        ResumedOperationUsesRemainingDuration();
        OrderVsSustainedPrecedenceAtCallSite1();
        TheyLieDownInsteadOfExploring();
        HostAndSimReopenParity(directory);
        Console.WriteLine("PASS: #696 pre-departure lead work fits safe return detours and preserves conservative departures");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void StepHostTick(EngineSession game, long tick, Action<Mind, PendingStep, long>? onStep = null, string? sessionId = null)
    {
        for (int guard = 0; guard < 16; guard++)
        {
            long batch = game.ReadAutonomy(new("ada")).Batch + 1;
            var res = game.AdvanceAutonomy(new(tick, 64, batch) { SessionId = sessionId });
            var ada = game.ReadAutonomy(new("ada")).Actor!;
            if (ada is { Waiting: true, Step: { } step })
            {
                WorkProof? wp = step.Work is { } w
                    ? new(w.OrderId, w.SubjectId, w.Quantity, w.Output, ada.Place, w.Source)
                    : null;
                long ackTick = sessionId != null
                    ? game.RespondExecution(new(sessionId, "ada", 1, step.Token, true) { Work = wp }).Tick
                    : game.RespondAutonomy(new("ada", step.Token, true) { Work = wp }).Tick;
                onStep?.Invoke(ada, step, ackTick);
                continue;
            }
            if (res.CaughtUp) return;
        }
        throw new Exception($"Autonomy loop stalled at tick {tick}.");
    }

    private static (int CompletedAtRestEnd, long FulfilledAt, long DeliveredAt, string? Tick0Reason) RunSevenOpScenario(
        string execution = "host",
        string? slot = null,
        string? encoding = null)
    {
        var mf = new HostManifest(1, "predep696", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = encoding
        };
        EngineSession? game = EngineSession.Connect(mf, slot);
        try
        {
            game.DefineNeed(new("energy", 100, 0, Weight: 3));
            game.DefineResource(new("bed", 10));
            game.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 40)]));
            game.SupplyTarget(new("cot", "bed", 1, 1));
            game.SetupAutonomy(new([
                new("start", ["yard", "home"], []),
                new("yard", ["start"], []),
                new("home", ["start"], ["cot"])
            ], Execution: execution));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "energy", 90));
            game.EnrollActor(new("ada", "start"));
            string? sessionId = execution == "mixed" ? game.ReadExecution(new()).SessionId : null;
            if (execution == "mixed")
                Require(game.SetExecutor(new(sessionId!, "ada", "host", 1, 0, 0)), "Setup mixed host executor.");

            Require(game.SetCommitment(new("ada", "duty", "ops", 1, "rest", 6, 12, 80, "cot", Urgency: 20)), "Setup duty.");
            Require(game.ReportDirection(new("ada", "duty", 1, 1, 0, 12, "home", "cot", "ops", "reported")), "Setup direction.");
            game.DefineProcedure(new("p7", 1, [
                new("op1", "c0", "c1", 1, Tool: "bench"),
                new("op2", "c1", "c2", 1, Tool: "bench"),
                new("op3", "c2", "c3", 1, Tool: "bench"),
                new("op4", "c3", "c4", 1, Tool: "bench"),
                new("op5", "c4", "c5", 1, Tool: "bench"),
                new("op6", "c5", "c6", 1, Tool: "bench"),
                new("op7", "c6", "final", 1, Tool: "bench"),
            ]));
            Require(game.OpenOrder(new("job", "ada", "item", 1, "c0", "p7", 1, "final", "start", "ops", 96, Importance: 20)), "Setup order.");
            Require(game.ReportFacility(new("ada", "yard", "ops", 1, 0, true, true, ["bench"], [])), "Setup yard facility.");
            Require(game.ReportFacility(new("ada", "start", "ops", 1, 0, true, true, [], [])), "Setup start facility.");

            int completedAtRestEnd = -1;
            long fulfilledAt = -1;
            long deliveredAt = -1;
            string? tick0Reason = null;

            for (int t = 0; t <= 40; t++)
            {
                if (t == 0)
                {
                    long b = game.ReadAutonomy(new("ada")).Batch + 1;
                    game.AdvanceAutonomy(new(0, 64, b) { SessionId = sessionId });
                    tick0Reason = game.ReadAutonomy(new("ada")).Actor!.Choice?.Reason;
                }
                StepHostTick(game, t, (_, step, ackTick) =>
                {
                    if (step.ActionId == "rest")
                        completedAtRestEnd = game.OrderStatus(new("job")).Completed;
                    if (step.Purpose == "deliver")
                        deliveredAt = ackTick;
                }, sessionId);

                var g = game.ReadAutonomy(new("ada")).Actor!.Goals!.Single();
                if (fulfilledAt < 0 && g.Fulfilled != null)
                    fulfilledAt = g.Fulfilled.Value;
                if (game.OrderStatus(new("job")).Status == "delivered")
                    break;

                if (slot != null)
                {
                    game.Save();
                    game.Dispose();
                    game = EngineSession.Connect(mf, slot);
                    if (execution == "mixed")
                        sessionId = game.ReadExecution(new()).SessionId;
                }
            }

            Require(game.OrderStatus(new("job")).Status == "delivered", "Expected job delivered.");
            return (completedAtRestEnd, fulfilledAt, deliveredAt, tick0Reason);
        }
        finally
        {
            game?.Dispose();
        }
    }

    private static long ScoutYardAndReturn(EngineSession game, string siteId, long untilTick, long startTick = 0, string goalId = "scout")
    {
        Require(game.SetCommitment(new("ada", goalId, "ops", 1, "rest", startTick, untilTick, 100, "cot")), "Setup scout goal.");
        Require(game.ReportDirection(new("ada", goalId, 1, 1, startTick, untilTick, siteId, "cot", "ops", "observed")), "Setup scout lead.");
        bool revoked = false;
        for (long t = startTick; t <= untilTick; t++)
        {
            StepHostTick(game, t, (_, step, _) =>
            {
                if (!revoked && step.Destination == siteId)
                {
                    revoked = true;
                    Require(game.SetCommitment(new("ada", goalId, "ops", 2, "rest", startTick, untilTick, 100, "cot") { Active = false }), "Revoke scout.");
                }
            });
            var st = game.ReadAutonomy(new("ada")).Actor!;
            if (revoked && st.Place == "start" && st.Step == null && st.Sightings.Any(s => s.SiteId == siteId))
                return t;
        }
        throw new Exception($"Failed to scout {siteId} and return to start by tick {untilTick}.");
    }

    private static void SevenOpUnvisitedLeadStartsBeforeDeparture()
    {
        var r = RunSevenOpScenario("host");
        Require(r.Tick0Reason == "order", $"Expected immediate pre-departure 'order' work at tick 0, got {r.Tick0Reason}.");
        Require(r.CompletedAtRestEnd > 0 && r.CompletedAtRestEnd < 7,
            $"Expected 0 < completed < 7 when rest completes, got {r.CompletedAtRestEnd}/7.");
        Require(r.FulfilledAt >= 6 && r.FulfilledAt < 12,
            $"Expected duty fulfilled in [6, 12), got {r.FulfilledAt}.");
        Require(r.DeliveredAt > 0, "Expected order delivery.");
    }

    private static void PairedEvidenceDiscriminator()
    {
        static Mind Decide(
            Site[] sites,
            (string From, string To, int Cost)[]? edges = null,
            Func<EngineSession, long>? prepare = null,
            long windowOffset = 6,
            bool gateStartTransit = false,
            string orderDestination = "start")
        {
            string[] enable = gateStartTransit ? ["identity", "behavior", "regions"] : ["identity", "behavior"];
            var mf = new HostManifest(1, $"pair-{Guid.NewGuid():N}", ["actorIds", "opportunities", "actionOutcomes"], enable);
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("energy", 100, 0, Weight: 3));
            game.DefineResource(new("bed", 10));
            game.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 40)]));
            game.SupplyTarget(new("cot", "bed", 1, 1));
            game.SetupAutonomy(new(sites, Execution: "host"));
            if (edges != null)
            {
                int rev = 0;
                foreach (var (from, to, cost) in edges)
                    game.ReviseHabitat(new(++rev, "connect", from, to, cost));
            }
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "energy", 90));
            game.EnrollActor(new("ada", "start"));

            long t0 = prepare?.Invoke(game) ?? 0;
            var mid = game.ReadAutonomy(new("ada")).Actor!;
            Require(mid.Place == "start" && mid.Step == null && !mid.Sightings.Any(s => s.SiteId == "home"),
                $"Setup invalid before t0={t0}: place={mid.Place}, homeSeen={mid.Sightings.Any(s => s.SiteId == "home")}.");

            if (gateStartTransit)
                Require(game.DefineRegion(new("reg-s", t0, "reg-start", Weight: 100,
                    GateTransit: true, AllowNeutralAccess: false,
                    InitialControllerId: "red", InitialInfluence: 90, SiteIds: ["start"])), "Setup region gate.");

            Require(game.SetCommitment(new("ada", "duty", "ops", 1, "rest", t0 + windowOffset, t0 + windowOffset + 6, 80, "cot", Urgency: 20)), "Setup duty.");
            Require(game.ReportDirection(new("ada", "duty", 1, 1, t0, t0 + windowOffset + 6, "home", "cot", "ops", "reported")), "Setup direction.");
            game.DefineProcedure(new("p1", 1, [new("op1", "c0", "final", 1, Tool: "bench")]));
            Require(game.OpenOrder(new("job", "ada", "item", 1, "c0", "p1", 1, "final", orderDestination, "ops", 96, Importance: 20)), "Setup order.");
            Require(game.ReportFacility(new("ada", "yard", "ops", 1, t0, true, true, ["bench"], [])), "Setup yard.");
            Require(game.ReportFacility(new("ada", "start", "ops", 1, t0, true, true, [], [])), "Setup start.");

            game.AdvanceAutonomy(new(t0, 64, Math.Max(1, game.ReadAutonomy(new("ada")).Batch + 1)));
            return game.ReadAutonomy(new("ada")).Actor!;
        }

        // Positive A: unseen yard assumes reversible return road -> departs start -> yard.
        var posUnseen = Decide([
            new("start", ["yard", "home"], []),
            new("yard", ["start"], []),
            new("home", ["start"], ["cot"])
        ]);
        Require(posUnseen.Choice?.Reason == "order" && posUnseen.Step?.Destination == "yard",
            $"Positive A (unseen yard) expected order->yard, got {posUnseen.Choice}/{posUnseen.Step}.");

        // Positive B: seen yard with fast return yard -> start (cost 1) -> departs start -> yard.
        var posSeenFast = Decide(
            [new("start", ["yard", "home"], []), new("yard", ["start"], []), new("home", ["start"], ["cot"])],
            prepare: g => ScoutYardAndReturn(g, "yard", 10));
        Require(posSeenFast.Choice?.Reason == "order" && posSeenFast.Step?.Destination == "yard",
            $"Positive B (seen fast return) expected order->yard, got {posSeenFast.Choice}/{posSeenFast.Step}.");

        // Positive C: seen yard with slow yard -> start (10) vs direct shortcut yard -> home (1) -> departs start -> yard.
        var posShortcut = Decide(
            [new("start", ["yard", "home"], []), new("yard", ["start", "home"], []), new("home", ["start"], ["cot"])],
            edges: [("yard", "start", 10), ("home", "start", 20)],
            prepare: g => ScoutYardAndReturn(g, "yard", 20));
        Require(posShortcut.Choice?.Reason == "order" && posShortcut.Step?.Destination == "yard",
            $"Positive C (direct yard->home shortcut) expected order->yard, got {posShortcut.Choice}/{posShortcut.Step}.");

        // Negative A: seen yard whose only exit was retired ("bridge") -> dead end -> awaitDeparture.
        var negDeadEnd = Decide(
            [new("start", ["yard", "home", "bridge"], []), new("yard", ["bridge"], []), new("bridge", ["start"], []), new("home", ["start"], ["cot"])],
            prepare: g =>
            {
                long t1 = ScoutYardAndReturn(g, "bridge", 10, startTick: 0, goalId: "scout-b");
                long t2 = ScoutYardAndReturn(g, "yard", t1 + 10, startTick: t1, goalId: "scout-y");
                Require(g.ReviseHabitat(new(1, "retire", "bridge")), "Retire bridge.");
                return t2;
            },
            orderDestination: "yard");
        Require(negDeadEnd.Choice?.Reason == "awaitDeparture" && negDeadEnd.Step == null,
            $"Negative A (retired bridge dead-end) expected awaitDeparture, got {negDeadEnd.Choice}/{negDeadEnd.Step}.");

        // Negative B: seen yard with slow return yard -> start (cost 5) -> 1+1+5+1=8 > 6 -> awaitDeparture.
        var negSlowReturn = Decide(
            [new("start", ["yard", "home"], []), new("yard", ["start"], []), new("home", ["start"], ["cot"])],
            edges: [("yard", "start", 5)],
            prepare: g => ScoutYardAndReturn(g, "yard", 15));
        Require(negSlowReturn.Choice?.Reason == "awaitDeparture" && negSlowReturn.Step == null,
            $"Negative B (seen slow return) expected awaitDeparture, got {negSlowReturn.Choice}/{negSlowReturn.Step}.");

        // Negative C: unseen yard, but GateTransit region on start blocks returning yard -> start -> awaitDeparture.
        var negRegionBlocked = Decide(
            [new("start", ["yard", "home"], []), new("yard", ["start"], []), new("home", ["start"], ["cot"])],
            gateStartTransit: true,
            orderDestination: "yard");
        Require(negRegionBlocked.Choice?.Reason == "awaitDeparture" && negRegionBlocked.Step == null,
            $"Negative C (region transit block) expected awaitDeparture, got {negRegionBlocked.Choice}/{negRegionBlocked.Step}.");
    }

    private static void DetourStayDurationEnforced()
    {
        static Mind RunOneHop(int opDuration)
        {
            var mf = new HostManifest(1, $"stay1-{opDuration}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("energy", 100, 0, Weight: 3));
            game.DefineResource(new("bed", 10));
            game.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 40)]));
            game.SupplyTarget(new("cot", "bed", 1, 1));
            game.SetupAutonomy(new([new("start", ["yard", "home"], []), new("yard", ["start"], []), new("home", ["start"], ["cot"])], Execution: "host"));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "energy", 90));
            game.EnrollActor(new("ada", "start"));
            Require(game.SetCommitment(new("ada", "duty", "ops", 1, "rest", 6, 12, 80, "cot", Urgency: 20)), "Setup duty.");
            Require(game.ReportDirection(new("ada", "duty", 1, 1, 0, 12, "home", "cot", "ops", "reported")), "Setup direction.");
            game.DefineProcedure(new("p1", 1, [new("op1", "c0", "final", opDuration, Tool: "bench")]));
            game.OpenOrder(new("job", "ada", "item", 1, "c0", "p1", 1, "final", "start", "ops", 96, Importance: 20));
            game.ReportFacility(new("ada", "yard", "ops", 1, 0, true, true, ["bench"], []));
            Require(game.ReportFacility(new("ada", "start", "ops", 1, 0, true, true, [], [])), "Setup start.");
            game.AdvanceAutonomy(new(0, 64, 1));
            return game.ReadAutonomy(new("ada")).Actor!;
        }

        // 1 + 3 + 2 = 6 <= 6 (fits) vs 1 + 4 + 2 = 7 > 6 (awaitDeparture)
        Require(RunOneHop(3) is { Choice.Reason: "order", Step.Destination: "yard" }, "Duration 3 should fit 1+3+2<=6.");
        Require(RunOneHop(4) is { Choice.Reason: "awaitDeparture", Step: null }, "Duration 4 should pause 1+4+2>6.");

        // 2-hop: start -> mid -> yard (mid seen, yard unseen, back=3: yard -> mid -> start -> home).
        // With opDuration=1 and detour.Distance=2: 2 + 1 + 3 = 6 fits startOffset=6, pauses startOffset=5.
        static Mind RunTwoHop(long startOffset)
        {
            var mf = new HostManifest(1, $"stay2-{startOffset}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("energy", 100, 0, Weight: 3));
            game.DefineResource(new("bed", 10));
            game.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 40)]));
            game.SupplyTarget(new("cot", "bed", 1, 1));
            game.SetupAutonomy(new([
                new("start", ["mid", "home"], []),
                new("mid", ["start", "yard"], []),
                new("yard", ["mid"], []),
                new("home", ["start"], ["cot"])
            ], Execution: "host"));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "energy", 90));
            game.EnrollActor(new("ada", "start"));
            long t0 = ScoutYardAndReturn(game, "mid", 10);
            Require(t0 > 0 && !game.ReadAutonomy(new("ada")).Actor!.Sightings.Any(x => x.SiteId is "yard" or "home"),
                "Setup: expected mid seen and yard/home unseen.");

            Require(game.SetCommitment(new("ada", "duty", "ops", 1, "rest", t0 + startOffset, t0 + startOffset + 6, 80, "cot", Urgency: 20)), "Setup duty.");
            Require(game.ReportDirection(new("ada", "duty", 1, 1, t0, t0 + startOffset + 6, "home", "cot", "ops", "reported")), "Setup dir.");
            game.DefineProcedure(new("p1", 1, [new("op1", "c0", "final", 1, Tool: "bench")]));
            game.OpenOrder(new("job", "ada", "item", 1, "c0", "p1", 1, "final", "start", "ops", 96, Importance: 20));
            game.ReportFacility(new("ada", "yard", "ops", 1, t0, true, true, ["bench"], []));
            Require(game.ReportFacility(new("ada", "start", "ops", 1, t0, true, true, [], [])), "Setup start.");
            game.AdvanceAutonomy(new(t0, 64, game.ReadAutonomy(new("ada")).Batch + 1));
            return game.ReadAutonomy(new("ada")).Actor!;
        }

        Require(RunTwoHop(6) is { Choice.Reason: "order", Step.Destination: "mid" }, "2-hop (2+1+3=6 <= 6) should depart start->mid.");
        Require(RunTwoHop(5) is { Choice.Reason: "awaitDeparture", Step: null }, "2-hop (2+1+3=6 > 5) should pause at start.");

        // Shared first hop: start <-> mid <-> home (mid seen, home unvisited, route.First == "mid").
        // Duty at home [t0+4, t0+10), bench at mid (detour.Distance=1, back=1): 1+2+1=4 fits vs 1+3+1=5 pauses.
        static Mind RunSharedFirstHop(int opDuration)
        {
            var mf = new HostManifest(1, $"shared-{opDuration}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("energy", 100, 0, Weight: 3));
            game.DefineResource(new("bed", 10));
            game.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 40)]));
            game.SupplyTarget(new("cot", "bed", 1, 1));
            game.SetupAutonomy(new([
                new("start", ["mid"], []),
                new("mid", ["start", "home"], []),
                new("home", ["mid"], ["cot"])
            ], Execution: "host"));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "energy", 90));
            game.EnrollActor(new("ada", "start"));
            long t0 = ScoutYardAndReturn(game, "mid", 10);
            Require(t0 > 0 && !game.ReadAutonomy(new("ada")).Actor!.Sightings.Any(x => x.SiteId == "home"),
                "Setup: expected mid seen and home unseen.");

            Require(game.SetCommitment(new("ada", "duty", "ops", 1, "rest", t0 + 4, t0 + 10, 80, "cot", Urgency: 20)), "Setup duty.");
            Require(game.ReportDirection(new("ada", "duty", 1, 1, t0, t0 + 10, "home", "cot", "ops", "reported")), "Setup dir.");
            game.DefineProcedure(new("p1", 1, [new("op1", "c0", "final", opDuration, Tool: "bench")]));
            game.OpenOrder(new("job", "ada", "item", 1, "c0", "p1", 1, "final", "start", "ops", 96, Importance: 20));
            game.ReportFacility(new("ada", "mid", "ops", 1, t0, true, true, ["bench"], []));
            Require(game.ReportFacility(new("ada", "start", "ops", 1, t0, true, true, [], [])), "Setup start.");
            game.AdvanceAutonomy(new(t0, 64, game.ReadAutonomy(new("ada")).Batch + 1));
            return game.ReadAutonomy(new("ada")).Actor!;
        }

        Require(RunSharedFirstHop(2) is { Choice.Reason: "order", Step.Destination: "mid" }, "Shared first hop (1+2+1=4 <= 4) should depart start->mid.");
        Require(RunSharedFirstHop(3) is { Choice.Reason: "awaitDeparture", Step: null }, "Shared first hop (1+3+1=5 > 4) should pause at start.");
    }

    private static void HazardousReturnBlocksLowValueDetour()
    {
        static Mind Run(int orderImportance)
        {
            var mf = new HostManifest(1, $"haz-{orderImportance}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("energy", 100, 0, Weight: 3));
            game.DefineResource(new("bed", 10));
            game.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 40)]));
            game.SupplyTarget(new("cot", "bed", 1, 1));
            // Scout loop start->yard->gate->start without reaching home (home->gate and home->start are cost 10).
            game.SetupAutonomy(new([
                new("start", ["yard", "gate", "home"], []),
                new("yard", ["start", "gate"], []),
                new("gate", ["start", "yard", "home"], []),
                new("home", ["start", "gate"], ["cot"])
            ], Execution: "host"));
            game.ReviseHabitat(new(1, "connect", "yard", "start", 5));
            game.ReviseHabitat(new(2, "connect", "home", "start", 10));
            game.ReviseHabitat(new(3, "connect", "home", "gate", 10));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "energy", 90));
            game.EnrollActor(new("ada", "start"));

            Require(game.SetCommitment(new("ada", "sYard", "ops", 1, "rest", 0, 10, 100, "cot")), "Setup scout yard.");
            Require(game.ReportDirection(new("ada", "sYard", 1, 1, 0, 10, "yard", "cot", "ops", "observed")), "Setup dir yard.");
            bool yardDone = false, gateDone = false;
            long t0 = -1;
            for (long t = 0; t <= 12; t++)
            {
                StepHostTick(game, t, (_, step, ackTick) =>
                {
                    if (!yardDone && step.Destination == "yard")
                    {
                        yardDone = true;
                        Require(game.SetCommitment(new("ada", "sYard", "ops", 2, "rest", 0, 10, 100, "cot") { Active = false }), "Revoke sYard.");
                        Require(game.SetCommitment(new("ada", "sGate", "ops", 1, "rest", 0, 12, 100, "cot")), "Setup scout gate.");
                        Require(game.ReportDirection(new("ada", "sGate", 1, 1, ackTick, 12, "gate", "cot", "ops", "observed")), "Setup dir gate.");
                    }
                    else if (yardDone && !gateDone && step.Destination == "gate")
                    {
                        gateDone = true;
                        Require(game.SetCommitment(new("ada", "sGate", "ops", 2, "rest", 0, 12, 100, "cot") { Active = false }), "Revoke sGate.");
                    }
                });
                var s = game.ReadAutonomy(new("ada")).Actor!;
                if (gateDone && s.Place == "start" && s.Step == null &&
                    s.Sightings.Any(x => x.SiteId == "yard") && s.Sightings.Any(x => x.SiteId == "gate"))
                {
                    t0 = t;
                    break;
                }
            }
            Require(t0 >= 0 && !game.ReadAutonomy(new("ada")).Actor!.Sightings.Any(x => x.SiteId == "home"),
                "Setup: expected yard & gate seen and home still unseen.");

            // Hazard severity=15 -> HazardScore=3000 (< lead.Value ~5799): blocks 2000 order returning via gate, allows 4000 order.
            Require(game.ReportHazard(new("fire-g", "site", 15, "fire", t0, t0 + 20, 1, "ops", ["gate"])), "Setup gate fire.");
            Require(game.SetCommitment(new("ada", "duty", "ops", 1, "rest", t0 + 6, t0 + 12, 80, "cot", Urgency: 20)), "Setup duty.");
            Require(game.ReportDirection(new("ada", "duty", 1, 1, t0, t0 + 12, "home", "cot", "ops", "reported")), "Setup dir home.");
            game.DefineProcedure(new("p1", 1, [new("op1", "c0", "final", 1, Tool: "bench")]));
            game.OpenOrder(new("job", "ada", "item", 1, "c0", "p1", 1, "final", "start", "ops", 96, Importance: orderImportance));
            game.ReportFacility(new("ada", "yard", "ops", 1, t0, true, true, ["bench"], []));
            Require(game.ReportFacility(new("ada", "start", "ops", 1, t0, true, true, [], [])), "Setup start.");
            game.AdvanceAutonomy(new(t0, 64, game.ReadAutonomy(new("ada")).Batch + 1));
            return game.ReadAutonomy(new("ada")).Actor!;
        }

        // Importance 20 -> orderValue=2000 < gateDanger=3000 -> must pause at start (safe return via start takes 8 > 6).
        Require(Run(20) is { Choice.Reason: "awaitDeparture", Step: null }, "Order value 2000 must not take 3000-danger gate return.");
        // Importance 40 -> orderValue=4000 > gateDanger=3000 -> departs start -> yard cleanly.
        Require(Run(40) is { Choice.Reason: "order", Step.Destination: "yard" }, "Order value 4000 outweighs 3000-danger gate return.");
    }

    private static void ResumedOperationUsesRemainingDuration()
    {
        static Mind RunResumed(int remainingDuration)
        {
            var mf = new HostManifest(1, $"res-{remainingDuration}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("energy", 100, 0, Weight: 3));
            game.DefineResource(new("bed", 10));
            game.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 40)]));
            game.SupplyTarget(new("cot", "bed", 1, 1));
            game.SetupAutonomy(new([
                new("start", ["yard", "home"], []),
                new("yard", ["start"], []),
                new("home", ["start"], ["cot"])
            ], Execution: "host"));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "energy", 90));
            game.EnrollActor(new("ada", "start"));
            game.DefineProcedure(new("p5", 1, [new("op1", "c0", "final", 5, Tool: "bench") { Resumable = true }]));
            Require(game.OpenOrder(new("ord-res", "ada", "item", 1, "c0", "p5", 1, "final", "start", "ops", 96, Importance: 20)), "Setup order.");
            Require(game.ReportFacility(new("ada", "yard", "ops", 1, 0, true, true, ["bench"], [])), "Setup yard.");
            Require(game.ReportFacility(new("ada", "start", "ops", 1, 0, true, true, [], [])), "Setup start.");
            long batch = 0;
            // Tick 0: depart start->yard; Tick 1: arrive at yard and start op1 (Duration=5, Resumable=true).
            game.AdvanceAutonomy(new(0, 64, ++batch));
            var walk = game.ReadAutonomy(new("ada")).Actor!.Step!;
            Require(walk.Destination == "yard", $"Expected walk to yard at tick 0, got {walk}.");
            game.AdvanceAutonomy(new(1, 64, ++batch));
            var arrive = game.ReadAutonomy(new("ada")).Actor!.Step!;
            game.RespondAutonomy(new("ada", arrive.Token, true));
            game.AdvanceAutonomy(new(1, 64, ++batch));
            var opStep = game.ReadAutonomy(new("ada")).Actor!.Step!;
            Require(opStep.Purpose == "operate", $"Expected operate step at yard at tick 1, got {opStep}.");

            long idRev = game.ResolveActor(new(ActorId: "ada"))!.Revision;
            var cpEv = game.CheckpointOperation(new(
                "ada", "ord-res", "item", "ops", 0, idRev, opStep.Token, "cp-1",
                1, "yard", "ops", "p5", 1, "op1", 50, remainingDuration, "mid", "pause"));
            Require(cpEv.Kind == "checkpointed", "Expected checkpointed.");
            Require(game.ContinueOperation(new("ada", "ord-res", "ops", 0, "cp-1", "resume", 1)), "Expected resume.");

            // Commitment at home [5, 11): from yard (dist=2), last departure is depart=3.
            Require(game.SetCommitment(new("ada", "duty", "ops", 1, "rest", 5, 11, 80, "cot", Urgency: 20)), "Setup duty.");
            Require(game.ReportDirection(new("ada", "duty", 1, 1, 1, 11, "home", "cot", "ops", "reported")), "Setup dir.");
            game.AdvanceAutonomy(new(1, 64, ++batch));
            return game.ReadAutonomy(new("ada")).Actor!;
        }

        // At tick 1, depart=3: remainingDuration=2 -> 1+2=3 <= 3 (resumes op1 cleanly); remainingDuration=3 -> 1+3=4 > 3 (awaitDeparture).
        Require(RunResumed(2) is { Choice.Reason: "order", Step.Purpose: "operate" },
            "Resumed operation with RemainingDuration=2 must resume at tick 1 before depart=3.");
        Require(RunResumed(3) is { Choice.Reason: "awaitDeparture", Step: null },
            "Resumed operation with RemainingDuration=3 must pause with awaitDeparture before depart=3.");

        // Remote detour (choice.Path.Distance == 1) with resumed operation returned to start before ContinueOperation.
        static Mind RunResumedRemote(int remainingDuration)
        {
            var mf = new HostManifest(1, $"res-rem-{remainingDuration}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("energy", 100, 0, Weight: 3));
            game.DefineResource(new("bed", 10));
            game.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 40)]));
            game.SupplyTarget(new("cot", "bed", 1, 1));
            game.SupplyTarget(new("cot-s", "bed", 1, 1));
            game.SetupAutonomy(new([
                new("start", ["yard", "home"], ["cot-s"]),
                new("yard", ["start"], []),
                new("home", ["start"], ["cot"])
            ], Execution: "host"));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "energy", 90));
            game.EnrollActor(new("ada", "start"));
            game.DefineProcedure(new("p5", 1, [new("op1", "c0", "final", 5, Tool: "bench") { Resumable = true }]));
            Require(game.OpenOrder(new("ord-res", "ada", "item", 1, "c0", "p5", 1, "final", "start", "ops", 96, Importance: 20)), "Setup order.");
            Require(game.ReportFacility(new("ada", "yard", "ops", 1, 0, true, true, ["bench"], [])), "Setup yard.");
            Require(game.ReportFacility(new("ada", "start", "ops", 1, 0, true, true, [], [])), "Setup start.");
            long batch = 0;
            game.AdvanceAutonomy(new(0, 64, ++batch));
            var walk = game.ReadAutonomy(new("ada")).Actor!.Step!;
            Require(walk.Destination == "yard", $"Expected walk to yard at tick 0, got {walk}.");
            game.AdvanceAutonomy(new(1, 64, ++batch));
            var arrive = game.ReadAutonomy(new("ada")).Actor!.Step!;
            game.RespondAutonomy(new("ada", arrive.Token, true));
            game.AdvanceAutonomy(new(1, 64, ++batch));
            var opStep = game.ReadAutonomy(new("ada")).Actor!.Step!;
            Require(opStep.Purpose == "operate", $"Expected operate step at yard at tick 1, got {opStep}.");

            long idRev = game.ResolveActor(new(ActorId: "ada"))!.Revision;
            var cpEv = game.CheckpointOperation(new(
                "ada", "ord-res", "item", "ops", 0, idRev, opStep.Token, "cp-1",
                1, "yard", "ops", "p5", 1, "op1", 50, remainingDuration, "mid", "pause"));
            Require(cpEv.Kind == "checkpointed", "Expected checkpointed.");

            // While paused, bring ada back to start so choice.Path is start->yard (Distance=1).
            Require(game.SetCommitment(new("ada", "goStart", "ops", 1, "rest", 1, 10, 100, "cot-s")), "Setup goStart.");
            bool leftYard = false;
            for (long t = 1; t <= 4; t++)
            {
                StepHostTick(game, t, (_, step, _) =>
                {
                    if (!leftYard && step.Destination == "start")
                    {
                        leftYard = true;
                        Require(game.SetCommitment(new("ada", "goStart", "ops", 2, "rest", 1, 10, 100, "cot-s") { Active = false }), "Revoke goStart.");
                    }
                });
                var mid = game.ReadAutonomy(new("ada")).Actor!;
                if (leftYard && mid.Place == "start" && mid.Step == null)
                {
                    Require(t == 2, $"Expected back at start at tick 2, got {t}.");
                    break;
                }
            }
            Require(leftYard && game.ReadAutonomy(new("ada")).Actor!.Place == "start", "Expected ada at start.");
            Require(game.ContinueOperation(new("ada", "ord-res", "ops", 0, "cp-1", "resume", 2)), "Expected resume at start.");

            // Duty at home [7, 13): detour=1, back=2 -> 2+1+remainingDuration+2 <= 7 fits for 2, pauses for 3.
            Require(game.SetCommitment(new("ada", "duty", "ops", 1, "rest", 7, 13, 80, "cot", Urgency: 20)), "Setup duty.");
            Require(game.ReportDirection(new("ada", "duty", 1, 1, 2, 13, "home", "cot", "ops", "reported")), "Setup dir.");
            game.AdvanceAutonomy(new(2, 64, game.ReadAutonomy(new("ada")).Batch + 1));
            return game.ReadAutonomy(new("ada")).Actor!;
        }

        Require(RunResumedRemote(2) is { Choice.Reason: "order", Step.Destination: "yard" },
            "Remote resumed op (2+1+2+2=7 <= 7) must depart start->yard.");
        Require(RunResumedRemote(3) is { Choice.Reason: "awaitDeparture", Step: null },
            "Remote resumed op (2+1+3+2=8 > 7) must pause at start.");
    }

    private static void OrderVsSustainedPrecedenceAtCallSite1()
    {
        static Mind Run(int orderImportance)
        {
            var mf = new HostManifest(1, $"sus-{orderImportance}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("energy", 100, 0, Weight: 3));
            game.DefineNeed(new("calm", 60, 0, Weight: 1));
            game.DefineResource(new("bed", 10));
            game.DefineAction(new("rest", 1, "bed", 1, 2, [new("energy", 40)]));
            game.SupplyTarget(new("cot", "bed", 1, 1));
            game.SetupAutonomy(new([
                new("start", ["yard", "home"], []),
                new("yard", ["start"], []),
                new("home", ["start"], ["cot"])
            ], Execution: "host"));
            game.DefineSustainedActivity(new("nap", 1, "start", 1, 1, 10, [new("calm", 20)], Importance: 25));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "energy", 90));
            game.AddNeed(new("ada", "calm", 0));
            game.EnrollActor(new("ada", "start"));
            Require(game.SetCommitment(new("ada", "duty", "ops", 1, "rest", 6, 12, 80, "cot", Urgency: 20)), "Setup duty.");
            Require(game.ReportDirection(new("ada", "duty", 1, 1, 0, 12, "home", "cot", "ops", "reported")), "Setup dir.");
            game.DefineProcedure(new("p4", 1, [new("op1", "c0", "final", 4, Tool: "bench")]));
            Require(game.OpenOrder(new("job", "ada", "item", 1, "c0", "p4", 1, "final", "start", "ops", 96, Importance: orderImportance)), "Setup order.");
            Require(game.ReportFacility(new("ada", "yard", "ops", 1, 0, true, true, ["bench"], [])), "Setup yard.");
            Require(game.ReportFacility(new("ada", "start", "ops", 1, 0, true, true, [], [])), "Setup start.");
            game.AdvanceAutonomy(new(0, 64, 1));
            return game.ReadAutonomy(new("ada")).Actor!;
        }

        // sustained nap scores 3600 (calm 0->60), Importance 25; duty ~5799.
        // orderImportance=20 (value=2000 < 3600, Importance 20 < 25): sustained wins; choice must not trigger awaitDeparture.
        Require(Run(20) is { Choice.Reason: "sustainedStart", Step: null },
            "Lower-importance/lower-score order must yield to sustainedStart without awaitDeparture.");
        // orderImportance=30 (value=3000 < 3600, Importance 30 >= 25): order preempts sustained and pauses at awaitDeparture (1+4+2=7>6).
        Require(Run(30) is { Choice.Reason: "awaitDeparture", Step: null },
            "Higher-importance order preempts sustained and pauses at awaitDeparture before departure.");
    }

    // They have no fun left and don't know what would help. Without an order they go exploring for it. With one that they could work on right here they don't, even if a nap comes first.
    // Nobody has told them about any place, so it's the same as before.
    private static void TheyLieDownInsteadOfExploring()
    {
        foreach (bool order in new[] { true, false })
        {
            using var game = EngineSession.Connect(new(1, "tired", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), null);
            game.DefineNeed(new("rest", 100, 0)); game.DefineNeed(new("fun", 100, 0));
            game.DefineResource(new("kite", 10)); game.DefineAction(new("play", 1, "kite", 1, 2, [new("fun", 40)])); game.SupplyTarget(new("kites", "kite", 5, 1));
            game.SetupAutonomy(new([new("home", ["hill"], []), new("hill", ["home"], ["kites"])], Execution: "host"));
            game.ReviseHabitat(new(1, "connect", "home", "hill", 5)); game.ReviseHabitat(new(2, "connect", "hill", "home", 5));
            game.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 10, [new("rest", 20)], Importance: 50));
            game.BindActor(new("ada", "ada", "person")); game.AddNeed(new("ada", "rest", 20)); game.AddNeed(new("ada", "fun", 0)); game.EnrollActor(new("ada", "home"));
            if (order)
            {
                game.DefineProcedure(new("carve", 1, [new("cut", "wood", "spoon", 4)]));
                Require(game.OpenOrder(new("spoons", "ada", "spoon", 1, "wood", "carve", 1, "spoon", "home", "guild", 96, Importance: 20)), "The order is there.");
                Require(game.ReportFacility(new("ada", "home", "guild", 1, 0, true, true, [], [])), "The workshop is open.");
            }
            game.AdvanceAutonomy(new(0, 64, 1));
            var ada = game.ReadAutonomy(new("ada")).Actor!;
            Require(order ? ada is { Choice.Reason: "sustainedStart", Step: null } : ada.Step is { Purpose: "explore", Destination: "hill" }, $"order {order}: {ada.Choice} {ada.Step}");
        }
    }

    private static void HostAndSimReopenParity(string directory)
    {
        var baseHost = RunSevenOpScenario("host");
        var baseMixed = RunSevenOpScenario("mixed");
        Require(baseHost == baseMixed && baseHost.CompletedAtRestEnd > 0 && baseHost.CompletedAtRestEnd < 7,
            $"Host vs mixed parity mismatch: host={baseHost}, mixed={baseMixed}");

        foreach (string? enc in new[] { null, "br1", "br2" })
        {
            string hostSlot = Path.Combine(directory, $"predep-host-{enc ?? "plain"}-{Guid.NewGuid():N}.sim");
            string mixedSlot = Path.Combine(directory, $"predep-mixed-{enc ?? "plain"}-{Guid.NewGuid():N}.sim");
            var rHost = RunSevenOpScenario("host", hostSlot, enc);
            var rMixed = RunSevenOpScenario("mixed", mixedSlot, enc);
            Require(rHost == baseHost && rMixed == baseMixed,
                $"Reopen parity mismatch ({enc ?? "plain"}): host={rHost} (expected {baseHost}), mixed={rMixed} (expected {baseMixed})");
        }
    }
}
