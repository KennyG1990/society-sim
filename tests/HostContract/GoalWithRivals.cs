#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>
/// #651: A goal with Rivals must not starve uncovered needs through a fallback-plan protection trap
/// or a paused-search guard blocking exploration while a plan is already chosen.
/// </summary>
internal static class GoalWithRivalsContract
{
    private const string Me = "ann";

    public static void Check(string directory)
    {
        RivalsWorldsEat();
        FullBudgetUnseenFood();
        HighValueGoalWinsFirst();
        OpenCommitmentStillProtected();
        AgreementRightStillProtected();
        IdleThinkingKeepsCursor();
        SustainedActivityWithPausedSearchAllowsUncoveredFood();
        HostAndReopenParity(directory);
        Console.WriteLine("PASS: #651 goal with Rivals uncovers food without breaking goal priority, open commitments, or idle thinking");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static (int Nibbles, int Drinks, int Chops, int Crafts, string Trace) RunRoadWorld(
        string? rivalsKind,
        int budget,
        int importance,
        int retention,
        int thirstDecay,
        int fameDecay,
        bool woodAtP1 = false,
        int initFood = 40,
        int initWater = 95,
        int ticks = 120,
        string execution = "sim",
        string? slot = null,
        string? encoding = null)
    {
        var manifest = new HostManifest(1, "rivals-goal", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"])
        {
            CheckpointEncoding = encoding
        };
        EngineSession? game = EngineSession.Connect(manifest, slot);
        try
        {
            game.DefineNeed(new("food", 100, 1, 1));
            game.DefineNeed(new("water", 100, thirstDecay, 3));
            game.DefineNeed(new("log", 2, 0, 1));
            game.DefineNeed(new("fame", 100, fameDecay, 1));
            game.DefineNeed(new("pay", 100, 1, 1));

            game.DefineResource(new("snack", 1_000_000));
            game.DefineResource(new("water", 1_000_000));
            game.DefineResource(new("tree", 1_000_000));
            game.DefineResource(new("bench", 1_000_000));

            game.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 30)]));
            game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
            game.DefineAction(new("chop", 1, "tree", 1, 1, [new("log", 1)]));
            game.DefineAction(new("craft", 1, "bench", 1, 1, [new("log", -1), new("fame", 50)]));

            game.SupplyTarget(new("well", "water", 900_000, 1));
            game.SupplyTarget(new("tree", "tree", 900_000, 1));
            game.SupplyTarget(new("bench", "bench", 900_000, 1));
            game.SupplyTarget(new("snack", "snack", 900_000, 1));

            var sites = new[]
            {
                new Site("p0", ["p1"], woodAtP1 ? ["well", "bench"] : ["well", "tree", "bench"]),
                new Site("p1", ["p0", "p2"], woodAtP1 ? ["tree"] : []),
                new Site("p2", ["p1", "p3"], []),
                new Site("p3", ["p2"], ["snack"]),
            };
            game.SetupAutonomy(new(sites, Execution: execution, Retention: retention));
            game.BindActor(new(Me, Me, "person"));
            game.AddNeed(new(Me, "food", initFood));
            game.AddNeed(new(Me, "water", initWater));
            game.AddNeed(new(Me, "log", 0));
            game.AddNeed(new(Me, "fame", 50));
            game.AddNeed(new(Me, "pay", 100));
            game.EnrollActor(new(Me, "p0", Threshold: 50));

            Objective[]? rivals = rivalsKind switch
            {
                null => null,
                "empty" => [],
                "pay" => [new("pay", ticks + 500)],
                "water" => [new("water", ticks + 500)],
                _ => throw new ArgumentException(rivalsKind),
            };
            game.SetAmbition(new(Me, "fame", 1, ticks + 500, importance, Depth: 3, Budget: budget) { Rivals = rivals });

            int nibbles = 0, drinks = 0, chops = 0, crafts = 0;
            var actions = new List<string>();
            void Record(LifeEvent ev)
            {
                if (ev.Kind == "completed" && ev.Step?.ActionId is string act)
                {
                    actions.Add($"{ev.Tick}:{act}");
                    if (act == "nibble") nibbles++;
                    else if (act == "drink") drinks++;
                    else if (act == "chop") chops++;
                    else if (act == "craft") crafts++;
                }
            }
            for (int t = 1; t <= ticks; t++)
            {
                for (int guard = 0; ; guard++)
                {
                    Require(guard < 64, $"Autonomy loop stalled at t={t}");
                    var cur = game.ReadAutonomy(new(Me));
                    var res = game.AdvanceAutonomy(new(t, 512, cur.Batch + 1));
                    foreach (var ev in res.Events) Record(ev);
                    if (execution == "host" && game.ReadAutonomy(new(Me)).Actor is { Waiting: true, Step: { } pending })
                    {
                        Record(game.RespondAutonomy(new(Me, pending.Token, true)));
                        continue;
                    }
                    if (res.CaughtUp) break;
                }

                if (slot != null)
                {
                    game.Save();
                    game.Dispose();
                    game = EngineSession.Connect(manifest, slot);
                }
            }
            return (nibbles, drinks, chops, crafts, string.Join(" ", actions));
        }
        finally
        {
            game?.Dispose();
        }
    }

    private static void RivalsWorldsEat()
    {
        foreach (string rivalsKind in new[] { "empty", "pay", "water" })
        foreach (int budget in new[] { 1, 12, 128 })
        foreach (int importance in new[] { 1, 5 })
        foreach (int retention in new[] { 12, 1000 })
        foreach (int thirst in new[] { 1, 2 })
        foreach (int fameDecay in new[] { 0, 1 })
        {
            var r = RunRoadWorld(rivalsKind, budget, importance, retention, thirst, fameDecay, ticks: 120);
            Require(r.Nibbles > 0, $"Starved in riv={rivalsKind},b={budget},imp={importance},ret={retention},th={thirst},fdec={fameDecay}: trace={r.Trace}");
        }

        // Exact traced loop and additional woodAtP1 budget/initFood variants.
        var h1 = RunRoadWorld("pay", budget: 1, importance: 2, retention: 20, thirstDecay: 1, fameDecay: 1,
            woodAtP1: true, initFood: 10, initWater: 95, ticks: 80);
        Require(h1.Nibbles > 0 && h1.Drinks <= 6, $"Budget=1 fallback loop should uncover food instead of looping drink: {h1}");
        foreach (int b in new[] { 1, 12, 128 })
        foreach (int f in new[] { 10, 40 })
        {
            var w = RunRoadWorld("pay", budget: b, importance: 2, retention: 20, thirstDecay: 1, fameDecay: 1,
                woodAtP1: true, initFood: f, initWater: 95, ticks: 80);
            Require(w.Nibbles > 0, $"Starved in woodAtP1 b={b},f={f}: {w}");
        }
    }

    private static void FullBudgetUnseenFood()
    {
        // High-value chop+craft runs while fame < 100; once fame reaches 100 with pay < 100 (Outstanding=true)
        // and fallback=drink (water=95..99), full-budget goal must not shield drink from exploring unseen p3 for food=0.
        var h2 = RunRoadWorld("pay", budget: 128, importance: 5, retention: 1000, thirstDecay: 1, fameDecay: 1,
            woodAtP1: false, initFood: 0, initWater: 95, ticks: 60);
        Require(h2.Nibbles > 0, $"H2 must uncover p3 and eat even when Outstanding=true and fallback=drink: {h2}");
    }

    private static void HighValueGoalWinsFirst()
    {
        // Uncovered food=40 is worth 3,599 at p1, while Importance=5 fame=50->100 via chop+craft scores >10,000.
        // Actor must execute the higher-valued goal first, then explore for food once fame=100.
        var r = RunRoadWorld("pay", budget: 128, importance: 5, retention: 1000, thirstDecay: 1, fameDecay: 0,
            woodAtP1: false, initFood: 40, initWater: 100, ticks: 60);
        Require(r.Chops >= 1 && r.Crafts >= 1 && r.Nibbles >= 1, $"High-value goal and food must both complete: {r}");
        string[] steps = r.Trace.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Require(steps.Length >= 3 && steps[0].EndsWith(":chop") && steps[1].EndsWith(":craft") && steps[2].EndsWith(":nibble"),
            $"Goal chop+craft must happen before exploring for lower-value food: {r.Trace}");
    }

    private static void OpenCommitmentStillProtected()
    {
        // An open commitment (Reason="commitment", Value~1,000) still blocks uncovered-need exploration (worth 3,599).
        var manifest = new HostManifest(1, "commit-protected", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]);
        using var game = EngineSession.Connect(manifest, null);
        game.DefineNeed(new("food", 100, 1, 1));
        game.DefineNeed(new("water", 100, 0, 1));
        game.DefineNeed(new("pay", 100, 0, 1));
        game.DefineResource(new("snack", 1_000_000));
        game.DefineResource(new("water", 1_000_000));
        game.DefineResource(new("desk", 1_000_000));
        game.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 30)]));
        game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
        game.DefineAction(new("work", 1, "desk", 1, 1, [new("pay", 1)]));
        game.SupplyTarget(new("well", "water", 900_000, 1));
        game.SupplyTarget(new("desk", "desk", 900_000, 1));
        game.SupplyTarget(new("snack", "snack", 900_000, 1));
        game.SetupAutonomy(new([new("p0", ["p1"], ["well", "desk"]), new("p1", ["p0"], ["snack"])]));
        game.BindActor(new(Me, Me, "person"));
        game.AddNeed(new(Me, "food", 40));
        game.AddNeed(new(Me, "water", 100));
        game.AddNeed(new(Me, "pay", 100));
        game.EnrollActor(new(Me, "p0", Threshold: 50));
        Require(game.SetCommitment(new(Me, "duty", "guild", 1, "work", 0, 60, 10, "desk")), "Setup: commitment.");

        var ev = game.AdvanceAutonomy(new(1, 512, 1)).Events;
        var mind = game.ReadAutonomy(new(Me)).Actor!;
        Require(ev.Any(e => e.Kind == "completed" && e.Step?.ActionId == "work") && mind.Place == "p0",
            $"Open commitment must stay protected over lower-priority uncovered food exploration: place={mind.Place}, choice={mind.Choice}");
    }

    private static void AgreementRightStillProtected()
    {
        // An AgreementOnly right chosen without a time-window commitment stays protected against lower-priority exploration.
        var manifest = new HostManifest(1, "right-protected", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]);
        using var game = EngineSession.Connect(manifest, null);
        game.DefineNeed(new("food", 100, 0, 1));
        game.DefineNeed(new("access", 100, 0, 1));
        game.DefineResource(new("snack", 1_000_000));
        game.DefineResource(new("slot", 50));
        game.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 30)]));
        game.DefineAction(new("useLab", 1, "slot", 1, 1, [new("access", 30)]) { AgreementOnly = true, Family = "study" });
        game.SupplyTarget(new("labBay", "slot", 20, 1));
        game.SupplyTarget(new("snack", "snack", 900_000, 1));
        game.SetupAutonomy(new([new("p0", ["p1"], ["labBay"]), new("p1", ["p0"], ["snack"])]));
        game.BindActor(new("hk-ann", Me, "person"));
        game.BindActor(new("hk-dir", "dir", "director"));
        foreach (string aid in new[] { Me, "dir" })
        {
            game.AddNeed(new(aid, "food", aid == Me ? 40 : 100));
            game.AddNeed(new(aid, "access", aid == Me ? 30 : 100));
            game.EnrollActor(new(aid, "p0", Threshold: 50));
        }

        Require(game.ReportEntitlement(new("right-protected", "ent-lab", "board", 1, 0, 20, true, Exclusive: false, SiteId: "p0", TargetId: "labBay")),
            "Setup: ReportEntitlement.");

        var proposal = new Proposal("p-right", 1, Me, "dir", "board", 5,
            [new OfferTerm("accessOnly")
            {
                Rights = [new LinkedRight("r-lab", "ent-lab", 0, 15, Exclusive: false, ActionId: "useLab", Version: 1, TargetId: "labBay", MaxUses: 1)],
                ValidUntil = 20
            }]);
        Require(game.SubmitOffer(proposal), "Setup: SubmitOffer.");
        var dec = game.ConsiderOffer(new("p-right", 1, Me, "board"));
        Require(dec.Decision == "accept" && dec.Token != null, $"Setup: ConsiderOffer {dec}.");
        Require(game.AuthorizeOffer(new("p-right", 1, Me, "board", dec.TermId!, dec.Token!, true)), "Setup: AuthorizeOffer.");

        var ev0 = game.AdvanceAutonomy(new(0, 512, 1)).Events;
        var mind = game.ReadAutonomy(new(Me)).Actor!;
        Require(ev0.Any(e => e.Kind == "act" && e.Step?.ActionId == "useLab") && mind.Place == "p0" && mind.Choice?.Reason != "commitment",
            $"AgreementOnly right must stay protected without window commitment: place={mind.Place}, choice={mind.Choice}, events={string.Join(",", ev0.Select(e => $"{e.Kind}:{e.Step?.ActionId}"))}");
        var ev1 = game.AdvanceAutonomy(new(1, 512, 2)).Events;
        Require(ev1.Any(e => e.Kind == "completed" && e.Step?.ActionId == "useLab"),
            $"AgreementOnly right must complete at tick 1: events={string.Join(",", ev1.Select(e => $"{e.Kind}:{e.Step?.ActionId}"))}");
    }

    private static void IdleThinkingKeepsCursor()
    {
        // When Extend stops on budget with fallback == null, Cursor stays non-null (Thinking() == true) and suppresses exploration.
        var manifest = new HostManifest(1, "idle-think", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]);
        using var game = EngineSession.Connect(manifest, null);
        game.DefineNeed(new("food", 100, 1, 1));
        game.DefineNeed(new("water", 100, 0, 10));
        game.DefineNeed(new("log", 2, 0, 1));
        game.DefineNeed(new("fame", 100, 0, 1));
        game.DefineNeed(new("pay", 100, 1, 1));
        game.DefineResource(new("snack", 1_000_000));
        game.DefineResource(new("tree", 1_000_000));
        game.DefineResource(new("bench", 1_000_000));
        game.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 30)]));
        game.DefineAction(new("chop", 1, "tree", 1, 1, [new("log", 1), new("water", -50)]));
        game.DefineAction(new("craft", 1, "bench", 1, 1, [new("log", -1), new("fame", 50)]));
        game.SupplyTarget(new("tree", "tree", 900_000, 1));
        game.SupplyTarget(new("bench", "bench", 900_000, 1));
        game.SupplyTarget(new("snack", "snack", 900_000, 1));
        game.SetupAutonomy(new([new("p0", ["p1"], ["tree", "bench"]), new("p1", ["p0"], ["snack"])]));
        game.BindActor(new(Me, Me, "person"));
        // Start food=100 so tick 0 hits a clean idle budget stop with fallback=null before food drops to 0.
        game.AddNeed(new(Me, "food", 100));
        game.AddNeed(new(Me, "water", 100));
        game.AddNeed(new(Me, "log", 0));
        game.AddNeed(new(Me, "fame", 50));
        game.AddNeed(new(Me, "pay", 90));
        game.EnrollActor(new(Me, "p0", Threshold: 50));
        // chop hurts water more than log helps so fallback=null; craft is depth 2, so Budget=1 stops at depth 0 with plan=null.
        game.SetAmbition(new(Me, "fame", 1, 200, 2, Depth: 3, Budget: 1) { Rivals = [new("pay", 200)] });

        game.AdvanceAutonomy(new(0, 512, 1));
        var m0 = game.ReadAutonomy(new(Me)).Actor!;
        Require(m0.Search is { Reason: "budget", Cursor: > 0 } && m0.Step == null && m0.Place == "p0",
            $"Tick 0 budget stop without fallback must retain Cursor and pause: step={m0.Step}, search={m0.Search}");
        int c0 = m0.Search!.Cursor!.Value;

        // Drop food to 0 once Search.Cursor is non-null; tick 1 must resume cursor and pause instead of walking to p1.
        int foodLevel = game.ReadBehavior(new(Me)).Levels!.Single(l => l.NeedId == "food").Level;
        game.ReportNeedDelta(new("idle-think", "drop-food", Me, "food", -foodLevel, 0, "guild", "hunger"));
        game.AdvanceAutonomy(new(1, 512, 2));
        var m = game.ReadAutonomy(new(Me)).Actor!;
        Require(m.Search is { Reason: "budget", Cursor: int c1 } && c1 > c0 && m.Search.Frontier == m0.Search.Frontier && m.Step == null && m.Place == "p0",
            $"Idle budget stop without fallback must advance Cursor and pause before exploring: m0={m0.Search}, step={m.Step}, search={m.Search}");
    }

    private static void SustainedActivityWithPausedSearchAllowsUncoveredFood()
    {
        // When Extend stops on budget with plan=null but bestSus != null is chosen, Thinking() must be false
        // so uncovered food=0 at unseen p1 beats the lower-value sustained nap instead of starting nap at p0.
        var manifest = new HostManifest(1, "sus-paused-cursor", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]);
        using var game = EngineSession.Connect(manifest, null);
        game.DefineNeed(new("food", 100, 1, 1));
        game.DefineNeed(new("water", 100, 0, 10));
        game.DefineNeed(new("rest", 100, 0, 1));
        game.DefineNeed(new("log", 2, 0, 1));
        game.DefineNeed(new("fame", 100, 0, 1));
        game.DefineNeed(new("pay", 100, 1, 1));
        game.DefineResource(new("snack", 1_000_000));
        game.DefineResource(new("tree", 1_000_000));
        game.DefineResource(new("bench", 1_000_000));
        game.DefineResource(new("cot", 10));
        game.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 30)]));
        game.DefineAction(new("chop", 1, "tree", 1, 1, [new("log", 1), new("water", -50)]));
        game.DefineAction(new("craft", 1, "bench", 1, 1, [new("log", -1), new("fame", 50)]));
        game.SupplyTarget(new("tree", "tree", 900_000, 1));
        game.SupplyTarget(new("bench", "bench", 900_000, 1));
        game.SupplyTarget(new("cot", "cot", 10, 1));
        game.SupplyTarget(new("snack", "snack", 900_000, 1));
        game.SetupAutonomy(new([new("p0", ["p1"], ["tree", "bench", "cot"]), new("p1", ["p0"], ["snack"])], Execution: "host"));
        game.BindActor(new(Me, Me, "person"));
        // Keep food=100 and rest=100 on tick 0 so tick 0 stops idle on budget with plan=null and bestSus=null.
        game.AddNeed(new(Me, "food", 100));
        game.AddNeed(new(Me, "water", 100));
        game.AddNeed(new(Me, "rest", 100));
        game.AddNeed(new(Me, "log", 0));
        game.AddNeed(new(Me, "fame", 50));
        game.AddNeed(new(Me, "pay", 90));
        game.EnrollActor(new(Me, "p0", Threshold: 50));
        Require(game.DefineSustainedActivity(new("nap", 1, "p0", IntervalTicks: 1, MinDuration: 1, MaxDuration: 10,
            [new("rest", 5)], TargetId: "cot", StopThreshold: 95)), "Setup: sustained nap.");
        game.SetAmbition(new(Me, "fame", 1, 200, 2, Depth: 3, Budget: 1) { Rivals = [new("pay", 200)] });

        game.AdvanceAutonomy(new(0, 512, 1));
        var m0 = game.ReadAutonomy(new(Me)).Actor!;
        Require(m0.Search is { Reason: "budget", Cursor: > 0 } && m0.Step == null && m0.Place == "p0",
            $"Tick 0 expected idle paused cursor before rest/food drop: step={m0.Step}, search={m0.Search}");

        // Drop rest=49 (activating bestSus=nap at p0) and food=0 (worth 9,999 at unseen p1).
        int foodLevel = game.ReadBehavior(new(Me)).Levels!.Single(l => l.NeedId == "food").Level;
        game.ReportNeedDelta(new("sus-paused-cursor", "drop-rest", Me, "rest", -51, 0, "guild", "tired"));
        game.ReportNeedDelta(new("sus-paused-cursor", "drop-food", Me, "food", -foodLevel, 0, "guild", "hunger"));

        var ev1 = game.AdvanceAutonomy(new(1, 512, 2)).Events;
        var m1 = game.ReadAutonomy(new(Me)).Actor!;
        Require(ev1.All(e => e.Kind != "sustainedStart") && m1.Step is { Purpose: "explore", Destination: "p1" },
            $"Sustained candidate + paused search must allow uncovered food exploration instead of napping: events={string.Join(",", ev1.Select(e => e.Kind))}, step={m1.Step}");
    }

    private static void HostAndReopenParity(string directory)
    {
        foreach (string riv in new[] { "empty", "pay" })
        foreach (string? enc in new[] { null, "br1", "br2" })
        {
            var steadySim = RunRoadWorld(riv, budget: 1, importance: 1, retention: 12, thirstDecay: 1, fameDecay: 1, ticks: 60, execution: "sim");
            string slotSim = Path.Combine(directory, $"rivals-{riv}-sim-{enc ?? "plain"}.sim");
            var reopenedSim = RunRoadWorld(riv, budget: 1, importance: 1, retention: 12, thirstDecay: 1, fameDecay: 1, ticks: 60, execution: "sim", slot: slotSim, encoding: enc);
            string slotHost = Path.Combine(directory, $"rivals-{riv}-host-{enc ?? "plain"}.sim");
            var reopenedHost = RunRoadWorld(riv, budget: 1, importance: 1, retention: 12, thirstDecay: 1, fameDecay: 1, ticks: 60, execution: "host", slot: slotHost, encoding: enc);
            Require(steadySim.Nibbles > 0 && reopenedSim.Trace == steadySim.Trace && reopenedHost.Trace == steadySim.Trace,
                $"Parity/reopen mismatch ({riv}/{enc ?? "plain"}):\nsim={steadySim.Trace}\nreopenSim={reopenedSim.Trace}\nreopenHost={reopenedHost.Trace}");
        }
    }
}
