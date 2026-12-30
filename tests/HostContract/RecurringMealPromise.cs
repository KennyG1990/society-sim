#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>
/// #679: A recurring commitment for an actor's only meal must not starve them when abundant stock
/// and strength remain for both eating now and fulfilling future scheduled shares.
/// </summary>
internal static class RecurringMealPromiseContract
{
    public static void Check(string directory)
    {
        Issue679ReproMatrix();
        ScarceStockStillKept();
        StrengthCostStillKept();
        TightWindowStillWaits();
        UnreachableTargetSpecificWindowNotKept();
        SinglePromiseStillKept();
        AFewNutsNow();
        TheNearTableInTime(); ASharedTable(); NothingToWaitFor();
        RecurringHelpSeekingSelfRelievesWhenAbundant();
        HostAndReopenParity(directory);
        Console.WriteLine("PASS: #679 recurring meal commitments keep stock and strength without starving abundant worlds");
    }

    // They've got nothing left. The stew is promised for later, a few nuts help sooner. There are plenty of nuts, so a share of them now and then changes nothing: they eat nuts, and the stew stays kept.
    // Only if just these nuts are promised for later as well, it's one promise against the other, and the stew gives more for the time it takes.
    private static void AFewNutsNow()
    {
        foreach (var (nuts, eats) in new[] { ("free", "nuts"), ("again and again", "nuts"), ("once", "stew") })
        {
            using var game = EngineSession.Connect(new(1, "nuts", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" });
            game.DefineNeed(new("food", 100, 0));
            foreach (string what in new[] { "stew", "nuts" })
            {
                game.DefineResource(new(what, 1000)); game.SupplyTarget(new("the " + what, what, 900, 1));
                game.DefineAction(new(what, 1, what, 1, what == "stew" ? 10 : 5, [new("food", what == "stew" ? 60 : 5)]));
            }
            game.SetupAutonomy(new([new("home", [], ["the nuts", "the stew"])]));
            game.BindActor(new("ada", "ada", "person")); game.AddNeed(new("ada", "food", 0)); game.EnrollActor(new("ada", "home"));
            game.SetCommitment(new("ada", "supper", "guild", 1, "stew", 100, 120, 50));
            if (nuts != "free") game.SetCommitment(new("ada", "snack", "guild", 1, "nuts", 200, 210, 50, Period: nuts == "once" ? 0 : 200));
            var act = game.AdvanceAutonomy(new(1, 64, 1)).Events.First(e => e.Kind == "act");
            Require(act.Step!.ActionId == eats, $"Nuts are promised {nuts}: {act}");
        }
    }

    // They like the far table better, because they've eaten there before. The near one they've only seen. But from there they'd be too late for the meal they've promised, and at the near one they're in time.
    // If they'd be too late there as well, or if it burns there, nothing keeps them from the far one. Neither does it if they're in time at the far one, or if there's still time left after they've eaten there.
    private static void TheNearTableInTime()
    {
        foreach (var (period, near, from, to, fire, table, keeps, food) in new[] { (23, 5, 11, 14, false, "near", true, 25), (60, 5, 11, 14, false, "near", true, 25), (23, 12, 11, 14, false, "far", false, 25), (23, 5, 11, 14, true, "far", false, 25),
            (60, 5, 11, 22, false, "far", true, 25), (60, 12, 20, 45, false, "far", true, 25), (23, 5, 11, 14, false, "near", true, 0), (60, 5, 11, 14, false, "near", true, 0) }) foreach (bool share in new[] { false, true })
        {
            using var game = EngineSession.Connect(new(1, "tables", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" });
            game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("bread", 100_000));
            game.DefineAction(new("eat", 1, "bread", 1, 3, [new("food", 50)], Cost: 10));
            foreach (string at in new[] { "far", "near" }) game.SupplyTarget(new($"{at} table", "bread", 90_000, 1));
            game.DefineNeed(new("calm", 100, 0)); game.DefineResource(new("bench", 100_000)); game.DefineAction(new("sit", 1, "bench", 1, 1, [new("calm", 1)])); game.SupplyTarget(new("near bench", "bench", 90_000, 1));
            game.SetupAutonomy(new([new("far", ["home"], ["far table"]), new("home", ["far", "near"], []) { Attributes = new() { ["meals"] = 0 } }, new("near", ["home"], ["near bench", "near table"])], Retention: 5_000));
            int map = 0; foreach (var (at, way) in new[] { ("far", 19), ("near", near) }) { game.ReviseHabitat(new(++map, "connect", "home", at, way)); game.ReviseHabitat(new(++map, "connect", at, "home", way)); }
            game.BindActor(new("ada", "ada", "person", Affiliations: ["north"])); game.AddNeed(new("ada", "food", 100)); game.AddNeed(new("ada", "calm", 99)); game.EnrollActor(new("ada", "home"));
            long batch = 0; var acts = new List<string>();
            void To(long tick) { foreach (var e in game.AdvanceAutonomy(new(tick, 512, ++batch)).Events) if (e.Kind is "act" or "completed") acts.Add($"{e.Tick} {e.Kind} {e.Step?.TargetId}"); }
            for (int i = 0; i < 3; i++) game.SetCommitment(new("ada", $"far-{i}", "camp", 1, "eat", 1 + 80 * i, 70 + 80 * i, 90, TargetId: "far table"));
            game.SetCommitment(new("ada", "look", "camp", 1, "sit", 241, 300, 90, TargetId: "near bench"));
            Mind Ada() => game.ReadAutonomy(new("ada")).Actor!;
            int Food() => game.ReadBehavior(new("ada")).Levels!.Single(l => l.NeedId == "food").Level;
            void Feed(int food) { if (food != Food()) game.ReportNeedDelta(new("tables", $"food-{batch}-{food}", "ada", "food", food - Food(), batch == 0 ? 0 : game.ReadAutonomy(new()).Tick, "camp", "test")); }
            // She's nearly full, so that until then she only eats because she has promised to.
            long now = 0; do { if (now > 0) Feed(98); To(++now); } while (now < 300 || Ada() is not { Place: "home", Step: null });
            Require(Ada().Experience.Where(e => e.ActionId == "eat").Select(e => $"{e.Wins} {e.TargetId}").SequenceEqual(["3 far table"]), $"Setup: she has eaten at {string.Join(" ", Ada().Experience)}");
            Require(now < 400, $"Setup: she isn't at home. {Ada()}");
            Feed(food);
            game.SetCommitment(new("ada", "supper", "guild", 1, "eat", now + from, now + to, 20, Period: period));
            // Her group wants the same done at the far table at some point. That's no promise of hers, so it changes nothing.
            if (share) Require(game.SetGroupPlan(new("north", 1, "home", [new("meals", "meals", 60) { Enough = 9 }]) { Importance = 1 }) && game.OfferProject(new("north", "cook", 1, ["meals"]) { ActionId = "eat", TargetId = "far table", Within = 200 }), "Setup: a share.");
            if (fire) Require(game.ReportHazard(new("fire", "site", 90, "fire", now, 1, "watch", ["near"])), "Setup: a fire.");
            acts.Clear(); To(now + to + 11);
            var supper = Ada().Goals!.Single(g => g.Rule.GoalId == "supper"); bool first = acts.FirstOrDefault()?.EndsWith($"{table} table", StringComparison.Ordinal) == true;
            Require(first && supper.Fulfilled == (keeps ? now + from : null), $"Every {period} ticks from {from} to {to}, the near table {near} ticks away, fire {fire}, food {food}, share {share}: at {now} {string.Join(", ", acts)}, kept {supper.Fulfilled}");
        }
    }

    // Ada's group wants the same action done at the same table. A share isn't kept like a promise, and it doesn't make one worth less either.
    private static void ASharedTable()
    {
        foreach (bool share in new[] { false, true })
        {
            // She's at the table with nothing left. Supper is soon, and if she ate now, she'd still be busy when it's over.
            using (var game = Table(5, 50, 0, share))
            {
                game.SetCommitment(new("ada", "supper", "guild", 1, "eat", 3, 8, 90, TargetId: "table")); long batch = 0; for (int t = 0; t <= 9; t++) game.AdvanceAutonomy(new(t, 64, ++batch));
                Require(game.ReadAutonomy(new("ada")).Actor!.Goals!.Single(g => g.Rule.GoalId == "supper").Fulfilled == 3, $"With a share {share}: supper is missed. {string.Join(" ", game.ReadAutonomy(new("ada")).Actor!.Goals!.Select(g => g.ToString()))}");
            }
            // Three meals are left, and one of them is promised for later. The two others are free, also if somebody has a share there.
            using (var game = Table(1, 3, 20, share))
            {
                game.SetCommitment(new("ada", "supper", "guild", 1, "eat", 300, 310, 90, TargetId: "table", Period: 1_000)); long batch = 0; int eaten = 0; for (int t = 0; t <= 10; t++) eaten += game.AdvanceAutonomy(new(t, 64, ++batch)).Events.Count(e => e.Kind == "completed" && e.Step?.ActionId == "eat");
                Require(eaten == 2, $"With a share {share}: {eaten} of the two free meals are eaten.");
            }
        }
    }

    private static EngineSession Table(int takes, int meals, int food, bool share)
    {
        var game = EngineSession.Connect(new(1, "table", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" });
        game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("bread", 1_000)); game.DefineAction(new("eat", 1, "bread", 1, takes, [new("food", 30)])); game.SupplyTarget(new("table", "bread", meals, 1));
        game.SetupAutonomy(new([new("home", [], ["table"]) { Attributes = new() { ["meals"] = 0 } }], Retention: 5_000)); game.BindActor(new("ada", "ada", "person", Affiliations: ["north"])); game.AddNeed(new("ada", "food", food)); game.EnrollActor(new("ada", "home", 60));
        if (share) Require(game.SetGroupPlan(new("north", 1, "home", [new("meals", "meals", 60) { Enough = 9 }]) { Importance = 1 }) && game.OfferProject(new("north", "cook", 1, ["meals"]) { ActionId = "eat", TargetId = "table", Within = 500 }), "Setup: a share.");
        return game;
    }

    // Two cases in which there's no point in waiting for a promise. In the first, Ada wouldn't have the strength for supper any more once it's time, so she eats now. In the second, she can't make it to the first supper anywhere,
    // so she eats at the first table that she comes to, and doesn't walk past it because she'd be in time for the one after next at the other.
    private static void NothingToWaitFor()
    {
        foreach (var (what, tables, takes, costs, strength, food, from, to, period, until) in new[] {
            ("not enough strength by then", new[] { ("near", 2) }, 5, 6, 14, 20, 4, 9, 40, 60), ("just not enough", [("near", 2)], 5, 6, 13, 20, 4, 9, 40, 60),
            ("only a later supper", [("near", 20), ("far", 45)], 3, 0, 100, 40, 3, 20, 40, 60), ("too late at both", [("near", 19), ("far", 34)], 3, 0, 100, 30, 11, 14, 23, 60), ("a short one", [("near", 12), ("far", 24)], 3, 0, 100, 25, 2, 12, 20, 60) })
        {
            using var game = EngineSession.Connect(new(1, "supper", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" });
            game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("strength", 100, 1)); game.DefineNeed(new("calm", 1_000, 0)); game.DefineResource(new("bread", 100_000)); game.DefineResource(new("bench", 100_000));
            game.DefineAction(new("eat", 1, "bread", 1, takes, costs == 0 ? [new("food", 60)] : [new("food", 60), new("strength", -costs)])); game.DefineAction(new("sit", 1, "bench", 1, 1, [new("calm", 1)]));
            foreach (var (at, _) in tables) { game.SupplyTarget(new(at + " table", "bread", 90_000, 1)); game.SupplyTarget(new(at + " bench", "bench", 90_000, 1)); }
            game.SetupAutonomy(new([new("home", [.. tables.Select(x => x.Item1).Order(StringComparer.Ordinal)], []), .. tables.Select(x => new Site(x.Item1, ["home"], [x.Item1 + " bench", x.Item1 + " table"]))], Retention: 5_000));
            int map = 0; foreach (var (at, way) in tables) { game.ReviseHabitat(new(++map, "connect", "home", at, way)); game.ReviseHabitat(new(++map, "connect", at, "home", way)); }
            game.BindActor(new("ada", "ada", "person")); foreach (string need in new[] { "food", "strength", "calm" }) game.AddNeed(new("ada", need, need == "calm" ? 900 : 100)); game.EnrollActor(new("ada", "home", 50));
            long batch = 0, now = 0; int reports = 0; var acts = new List<string>(); int Level(string need) => game.ReadBehavior(new("ada")).Levels!.Single(l => l.NeedId == need).Level;
            void To(long tick) { foreach (var e in game.AdvanceAutonomy(new(tick, 512, ++batch)).Events) if (e.Kind is "act" or "completed") acts.Add($"{e.Tick} {e.Kind} {e.Step?.TargetId}"); now = tick; }
            void Set(string need, int level) { if (level != Level(need)) game.ReportNeedDelta(new("supper", $"{need}-{++reports}", "ada", need, level - Level(need), now, "camp", "test")); }
            // She gets to know the tables, with plenty of everything. Then she's at home again.
            for (int i = 0; i < tables.Length; i++) game.SetCommitment(new("ada", $"look-{i}", "camp", 1, "sit", 1 + 100 * i, 95 + 100 * i, 90, TargetId: tables[i].Item1 + " bench"));
            while (now < 100 * tables.Length + 60) { To(now + 1); Set("food", 99); Set("strength", 99); }
            Require(game.ReadAutonomy(new("ada")).Actor is { Place: "home", Step: null } ada && ada.Sightings.Length == tables.Length + 1, $"{what}: setup, she's at home and knows the tables. {string.Join(", ", acts)}");
            // Nothing but the meal draws her to a table now.
            Set("food", food); Set("strength", strength); Set("calm", 1_000); acts.Clear(); long start = now; int empty = 0;
            game.SetCommitment(new("ada", "supper", "guild", 1, "eat", start + from, start + to, 20, Period: period));
            while (now < start + until) { To(now + 1); if (Level("food") == 0) empty++; }
            Require(empty == 0 && acts.FirstOrDefault() == $"{start + tables[0].Item2} act near table", $"{what}: at {start} with nothing left for {empty} ticks, {string.Join(", ", acts)}");
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static (double AvgFood, int AtZero, int PickActs, List<long> PickTicks) RunBerryScenario(
        int threshold,
        int period,
        string? targetId,
        string execution = "sim",
        string? slot = null,
        string? encoding = null,
        int ticks = 900)
    {
        var manifest = new HostManifest(1, "berries679", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        { Judgment = "exact",
            CheckpointEncoding = encoding
        };
        EngineSession? game = EngineSession.Connect(manifest, slot);
        try
        {
            game.DefineNeed(new("food", 100, 2));
            game.DefineResource(new("berry", 1000));
            game.DefineAction(new("pick", 1, "berry", 1, 2, [new("food", 30)]));
            game.SupplyTarget(new("berries", "berry", 900, 1));
            game.SetupAutonomy(new([new("grove", [], ["berries"])], Execution: execution));
            foreach (string aid in new[] { "ada", "bob" })
            {
                game.BindActor(new(aid, aid, "person"));
                game.AddNeed(new(aid, "food", 100));
                game.EnrollActor(new(aid, "grove", Threshold: threshold));
            }
            if (period > 0)
                game.SetCommitment(new("ada", "share", "guild", 1, "pick", period / 2, period / 2 + 4, 50, targetId, Period: period));

            long sum = 0;
            int atZero = 0;
            int pickActs = 0;
            var pickTicks = new List<long>();
            for (int t = 1; t <= ticks; t++)
            {
                for (int guard = 0; ; guard++)
                {
                    Require(guard < 16, $"Autonomy loop stalled at t={t}");
                    var cur = game.ReadAutonomy(new("ada"));
                    var res = game.AdvanceAutonomy(new(t, 512, cur.Batch + 1));
                    foreach (var ev in res.Events)
                    {
                        if (ev.ActorId == "ada" && ev.Kind == "act" && ev.Step?.ActionId == "pick")
                        {
                            pickActs++;
                            pickTicks.Add(ev.Tick);
                        }
                    }
                    if (execution == "host")
                    {
                        bool responded = false;
                        foreach (string aid in new[] { "ada", "bob" })
                        {
                            if (game.ReadAutonomy(new(aid)).Actor is { Waiting: true, Step: { } pending })
                            {
                                game.RespondAutonomy(new(aid, pending.Token, true));
                                responded = true;
                            }
                        }
                        if (responded) continue;
                    }
                    if (res.CaughtUp) break;
                }

                int food = game.ReadBehavior(new("ada")).Levels!.Single(l => l.NeedId == "food").Level;
                sum += food;
                if (food == 0) atZero++;

                if (slot != null && t % 20 == 0)
                {
                    game.Save();
                    game.Dispose();
                    game = EngineSession.Connect(manifest, slot);
                }
            }
            return (sum / (double)ticks, atZero, pickActs, pickTicks);
        }
        finally
        {
            game?.Dispose();
        }
    }

    private static void Issue679ReproMatrix()
    {
        foreach (int threshold in new[] { 75, 50 })
        {
            var baseline = RunBerryScenario(threshold, period: 0, targetId: "berries");
            Require(baseline.AtZero == 0, $"Baseline th={threshold} must not starve: {baseline}");

            foreach (int period in new[] { 20, 60 })
            foreach (string? targetId in new[] { "berries", null })
            {
                var r = RunBerryScenario(threshold, period, targetId);
                Require(r.AtZero == 0,
                    $"th={threshold} period={period} target={targetId ?? "null"} starved {r.AtZero}/900 ticks (avgFood={r.AvgFood:F1})");
                Require(r.AvgFood >= baseline.AvgFood - 5.0,
                    $"th={threshold} period={period} target={targetId ?? "null"} avgFood={r.AvgFood:F1} lagged baseline={baseline.AvgFood:F1}");

                int expectedWindows = (900 - (period / 2) - 4) / period + 1;
                for (int k = 0; k < expectedWindows; k++)
                {
                    long winStart = period / 2L + k * (long)period;
                    Require(r.PickTicks.Any(pt => pt >= winStart && pt < winStart + 4),
                        $"th={threshold} period={period} missed window [{winStart},{winStart + 4})");
                }
            }
        }
    }

    private static void ScarceStockStillKept()
    {
        static string Decide(int stockUnits, int recurringCount)
        {
            var mf = new HostManifest(1, $"scarce-{stockUnits}-{recurringCount}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("food", 100, 0));
            game.DefineResource(new("berry", 10));
            game.DefineAction(new("pick", 1, "berry", 1, 1, [new("food", 30)]));
            game.SupplyTarget(new("berries", "berry", stockUnits, 1));
            game.SetupAutonomy(new([new("grove", [], ["berries"])], Execution: "sim"));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "food", 40));
            game.EnrollActor(new("ada", "grove", Threshold: 50));
            for (int i = 0; i < recurringCount; i++)
                Require(game.SetCommitment(new("ada", $"share-{i}", "guild", 1, "pick", 20 + i * 5, 22 + i * 5, 50, "berries", Period: 20)),
                    $"Setup commitment {i}");

            game.AdvanceAutonomy(new(0, 512, 1));
            return game.ReadAutonomy(new("ada")).Actor!.Step?.ActionId ?? "";
        }

        Require(Decide(stockUnits: 1, recurringCount: 1) == "", "1 unit with 1 recurring commitment must stay kept at food=40.");
        Require(Decide(stockUnits: 2, recurringCount: 1) == "pick", "2 units with 1 recurring commitment leaves enough for now and next share.");
        Require(Decide(stockUnits: 2, recurringCount: 2) == "", "2 units with 2 overlapping recurring commitments must stay kept at food=40.");
        Require(Decide(stockUnits: 3, recurringCount: 2) == "pick", "3 units with 2 recurring commitments leaves enough for now and both next shares.");
    }

    private static void StrengthCostStillKept()
    {
        static string Decide(int energyLevel, int energyDecay = 0, int energyDelta = -25, int recurringCount = 1)
        {
            var mf = new HostManifest(1, $"strength-{energyLevel}-{energyDecay}-{recurringCount}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("food", 100, 0, Weight: 10));
            game.DefineNeed(new("energy", 100, energyDecay, Weight: 1));
            game.DefineResource(new("berry", 100));
            game.DefineAction(new("pick", 1, "berry", 1, 2, [new("food", 30), new("energy", energyDelta)]));
            game.SupplyTarget(new("berries", "berry", 100, 1));
            game.SetupAutonomy(new([new("grove", [], ["berries"])], Execution: "sim"));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "food", 40));
            game.AddNeed(new("ada", "energy", energyLevel));
            game.EnrollActor(new("ada", "grove", Threshold: 50));
            for (int i = 0; i < recurringCount; i++)
                Require(game.SetCommitment(new("ada", $"share-{i}", "guild", 1, "pick", 20 + i * 5, 24 + i * 5, 50, "berries", Period: 20)),
                    $"Setup strength promise {i}.");

            game.AdvanceAutonomy(new(0, 512, 1));
            return game.ReadAutonomy(new("ada")).Actor!.Step?.ActionId ?? "";
        }

        // food Weight=10 vs energy Weight=1 gives Score>0 even at energy=35, so only CostsStrengthForNext keeps 25 energy for tick 20.
        Require(Decide(35) == "", "Recurring pick must stay kept when doing it now would leave too little energy for tick 20.");
        // energy=60: 60-25=35 left (>=25 needed at tick 20) -> free to eat now.
        Require(Decide(60) == "pick", "Recurring pick must be free when enough energy remains for both now and tick 20.");
        // Two overlapping recurring commitments: 60 is enough for both future shares (60-25-25=10), not after eating now (-15).
        Require(Decide(60, recurringCount: 2) == "", "Two overlapping recurring commitments must stay kept at energy=60.");
        Require(Decide(75, recurringCount: 2) == "pick", "Two overlapping recurring commitments must be free at energy=75.");
        // Decaying energy (decay=1, delta=-30): 60-22-30=8 without eating now, 58-30-20-30=-22 with eating now.
        Require(Decide(60, energyDecay: 1, energyDelta: -30) == "", "Decaying energy=60 must stay kept for [20, 24).");
        Require(Decide(90, energyDecay: 1, energyDelta: -30) == "pick", "Decaying energy=90 must be free for both now and [20, 24).");
    }

    private static void TightWindowStillWaits()
    {
        // Even with 900 units and food=0 (which outscores an importance=1 commitment in LeavesTimeFor),
        // starting at t=19 (duration=2 -> done=21 > opens=20) would miss [20, 22), so MeantForSoon waits 1 tick.
        static (long FirstEatTick, long SecondEatTick) RunWithInitialFood(int initialFood)
        {
            var mf = new HostManifest(1, $"tight-{initialFood}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("food", 100, 1));
            game.DefineResource(new("berry", 1000));
            game.DefineAction(new("pick", 1, "berry", 1, 2, [new("food", 30)]));
            game.SupplyTarget(new("berries", "berry", 900, 1));
            game.SetupAutonomy(new([new("grove", [], ["berries"])], Execution: "sim"));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "food", initialFood));
            game.EnrollActor(new("ada", "grove", Threshold: 1));
            Require(game.SetCommitment(new("ada", "share", "guild", 1, "pick", 20, 22, 1, "berries", Period: 20)), "Setup tight window.");

            var acts = new List<long>();
            for (int t = 1; t <= 22; t++)
            {
                var evs = game.AdvanceAutonomy(new(t, 512, t)).Events;
                acts.AddRange(evs.Where(e => e.Kind == "act").Select(e => e.Tick));
            }
            return (acts.ElementAtOrDefault(0), acts.ElementAtOrDefault(1));
        }

        // Wait at t=18 (food=1) or t=19 (food=0): start at t=19 (initialFood=19 -> food hits 0 at t=19, done=21 > 20).
        // Use Threshold: 1 so food only becomes unmet at 0 (t=19 for 19, t=18 for 18).
        var wait = RunWithInitialFood(19);
        Require(wait.FirstEatTick == 20, $"Food=0 at t=19 (done=21 > opens=20) must wait for [20, 22), got {wait.FirstEatTick}");

        var fitsBefore = RunWithInitialFood(18);
        Require(fitsBefore.FirstEatTick == 18 && fitsBefore.SecondEatTick == 20,
            $"Food=0 at t=18 (done=20 <= opens=20) must eat at 18 and still keep 20, got {fitsBefore}");
    }

    private static void UnreachableTargetSpecificWindowNotKept()
    {
        static string Decide(string? commitTarget, string[] homeTargets)
        {
            var mf = new HostManifest(1, $"unreach-{commitTarget ?? "null"}-{homeTargets.Length}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("food", 100, 0, Weight: 10));
            game.DefineNeed(new("energy", 100, 1, Weight: 1));
            game.DefineResource(new("berry", 1000));
            game.DefineAction(new("pick", 1, "berry", 1, 2, [new("food", 30), new("energy", -20)]));
            game.SupplyTarget(new("berries", "berry", 900, 1));
            if (homeTargets.Contains("homeBerries"))
                game.SupplyTarget(new("homeBerries", "berry", 900, 1));
            game.SetupAutonomy(new([new("home", ["barn"], homeTargets), new("barn", ["home"], ["berries"])], Execution: "sim"));
            game.ReviseHabitat(new(1, "connect", "home", "barn", 10));
            game.ReviseHabitat(new(2, "connect", "barn", "home", 10));
            game.BindActor(new("ada", "ada", "person"));
            game.AddNeed(new("ada", "food", 100));
            game.AddNeed(new("ada", "energy", 100));
            game.EnrollActor(new("ada", "home", Threshold: 75));
            // Scout barn at [0, 20) and walk back home by t=22 so Ada knows the 10-tick distance to barn.
            Require(game.SetCommitment(new("ada", "scout", "guild", 1, "pick", 0, 20, 100, "berries")), "Setup scout.");
            Require(game.ReportDirection(new("ada", "scout", 1, 1, 0, 20, "barn", "berries", "guild", "observed")), "Setup scout direction.");
            for (int t = 1; t <= 22; t++)
                game.AdvanceAutonomy(new(t, 512, t));
            var mid = game.ReadAutonomy(new("ada")).Actor!;
            Require(mid.Place == "home" && mid.Step == null && mid.Sightings.Any(s => s.SiteId == "barn"),
                $"Setup: expected Ada back at home after seeing barn (place={mid.Place}, step={mid.Step}).");

            var levels = game.ReadBehavior(new("ada")).Levels!.ToDictionary(l => l.NeedId, l => l.Level);
            if (levels["food"] != 40)
                game.ReportNeedDelta(new(mf.World, "set-food", "ada", "food", 40 - levels["food"], 22, "guild", "set food"));
            if (levels["energy"] != 40)
                game.ReportNeedDelta(new(mf.World, "set-energy", "ada", "energy", 40 - levels["energy"], 22, "guild", "set energy"));

            // Window [27, 30) is unreachable at distance 10 (32+2 > 30); next window [47, 50) finishes at 49 (40-27-20 < 0).
            Require(game.SetCommitment(new("ada", "share", "guild", 1, "pick", 27, 30, 50, commitTarget, Period: 20)), "Setup share.");
            game.AdvanceAutonomy(new(22, 512, 23));
            return game.ReadAutonomy(new("ada")).Actor!.Step?.Destination ?? "";
        }

        // Target-specific unreachable [27, 30) must not hold berries at barn when [47, 50) also lacks strength.
        Require(Decide("berries", []) == "barn", "Unreachable target-specific recurring window must not keep berries.");
        // Targetless (targetId=null) when [27, 30) IS reachable at homeBerries still keeps energy for [27, 30).
        Require(Decide(null, ["homeBerries"]) == "", "Targetless recurring window reachable at home must still stay kept.");
    }

    private static void SinglePromiseStillKept()
    {
        var mf = new HostManifest(1, "single-kept", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
        using var game = EngineSession.Connect(mf, null);
        game.DefineNeed(new("food", 100, 0));
        game.DefineResource(new("berry", 1000));
        game.DefineAction(new("pick", 1, "berry", 1, 1, [new("food", 30)]));
        game.SupplyTarget(new("berries", "berry", 900, 1));
        game.SetupAutonomy(new([new("grove", [], ["berries"])], Execution: "sim"));
        game.BindActor(new("ada", "ada", "person"));
        game.AddNeed(new("ada", "food", 40));
        game.EnrollActor(new("ada", "grove", Threshold: 50));
        Require(game.SetCommitment(new("ada", "once", "guild", 1, "pick", 20, 25, 50, "berries", Period: 0)), "Setup single promise.");

        game.AdvanceAutonomy(new(0, 512, 1));
        Require(game.ReadAutonomy(new("ada")).Actor!.Step == null, "Single (Period=0) promise must still stay kept at food=40 even with 900 units.");
    }

    private static void RecurringHelpSeekingSelfRelievesWhenAbundant()
    {
        static string? HelpRecipientAfterRestock(int stockUnits)
        {
            var mf = new HostManifest(1, $"help-{stockUnits}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
            using var game = EngineSession.Connect(mf, null);
            game.DefineNeed(new("food", 100, 0));
            game.DefineResource(new("berry", 1000));
            game.DefineAction(new("pick", 1, "berry", 1, 1, [new("food", 30)]));
            game.SupplyTarget(new("berries", "berry", 900, 1));
            game.SetupAutonomy(new([new("grove", [], ["berries"])], Execution: "sim"));
            foreach (string aid in new[] { "ada", "bob" })
            {
                game.BindActor(new(aid, aid, "person"));
                game.AddNeed(new(aid, "food", aid == "ada" ? 40 : 100));
                game.EnrollActor(new(aid, "grove", Threshold: 50));
            }
            Require(game.SetCommitment(new("ada", "share", "guild", 1, "pick", 50, 60, 50, "berries", Period: 60)), "Setup help promise.");
            Require(game.SetHelpPolicy(new("ada", 1, 0, 100, "food", 60, 1, "berry", [new("bob", "berry", true)], 0)), "Setup help policy.");
            // At t=0..3 with 0 berries, Ada raises pending help to Bob.
            Require(game.ReconcileTarget(new($"help-{stockUnits}", "berries", 0, 1, 0, "guild", "empty")), "Setup: empty berries.");
            game.AdvanceAutonomy(new(3, 512, 1));
            Require(game.ReadHelpIntent(new("ada"))?.Recipient == "bob", "Setup: expected help request to Bob when empty.");
            // Restock mid-poll; ReadHelpIntent checks LocalRemedy synchronously without advancing decisions.
            Require(game.ReconcileTarget(new($"help-{stockUnits}", "berries", stockUnits, 2, 3, "guild", "restocked")), "Setup: restock.");
            return game.ReadHelpIntent(new("ada"))?.Recipient;
        }

        Require(HelpRecipientAfterRestock(900) == null, "Abundant recurring target restock must clear HelpIntent via LocalRemedy.");
        Require(HelpRecipientAfterRestock(1) == "bob", "Scarce (1 unit) recurring target restock must stay kept and keep asking Bob.");
    }

    private static void HostAndReopenParity(string directory)
    {
        var steady = RunBerryScenario(75, period: 20, targetId: "berries", execution: "sim", ticks: 120);
        Require(steady.AtZero == 0 && steady.PickActs > 0, $"Steady expected no starvation and picks: {steady}");
        foreach (string? enc in new[] { null, "br1", "br2" })
        {
            string simSlot = Path.Combine(directory, $"rec-sim-{enc ?? "plain"}-{Guid.NewGuid():N}.sim");
            var simReopen = RunBerryScenario(75, period: 20, targetId: "berries", execution: "sim", slot: simSlot, encoding: enc, ticks: 120);
            string hostSlot = Path.Combine(directory, $"rec-host-{enc ?? "plain"}-{Guid.NewGuid():N}.sim");
            var hostReopen = RunBerryScenario(75, period: 20, targetId: "berries", execution: "host", slot: hostSlot, encoding: enc, ticks: 120);
            Require(simReopen.AtZero == 0 && simReopen.AvgFood == steady.AvgFood && simReopen.PickTicks.SequenceEqual(steady.PickTicks),
                $"Sim reopen parity mismatch ({enc ?? "plain"}): steady={steady.AvgFood}, sim={simReopen.AvgFood}");
            Require(hostReopen.AtZero == 0 && hostReopen.AvgFood == steady.AvgFood && hostReopen.PickTicks.SequenceEqual(steady.PickTicks),
                $"Host reopen parity mismatch ({enc ?? "plain"}): steady={steady.AvgFood}, host={hostReopen.AvgFood}");
        }

        var steady60Null = RunBerryScenario(75, period: 60, targetId: null, execution: "sim", ticks: 180);
        Require(steady60Null.AtZero == 0 && steady60Null.PickActs > 0, $"Steady p60/null expected no starvation: {steady60Null}");
        foreach (string? enc in new[] { null, "br2" })
        {
            string simSlot = Path.Combine(directory, $"rec60-sim-{enc ?? "plain"}-{Guid.NewGuid():N}.sim");
            var simReopen = RunBerryScenario(75, period: 60, targetId: null, execution: "sim", slot: simSlot, encoding: enc, ticks: 180);
            string hostSlot = Path.Combine(directory, $"rec60-host-{enc ?? "plain"}-{Guid.NewGuid():N}.sim");
            var hostReopen = RunBerryScenario(75, period: 60, targetId: null, execution: "host", slot: hostSlot, encoding: enc, ticks: 180);
            Require(simReopen.AtZero == 0 && simReopen.AvgFood == steady60Null.AvgFood && simReopen.PickTicks.SequenceEqual(steady60Null.PickTicks),
                $"Sim p60/null reopen parity mismatch ({enc ?? "plain"}): steady={steady60Null.AvgFood}, sim={simReopen.AvgFood}");
            Require(hostReopen.AtZero == 0 && hostReopen.AvgFood == steady60Null.AvgFood && hostReopen.PickTicks.SequenceEqual(steady60Null.PickTicks),
                $"Host p60/null reopen parity mismatch ({enc ?? "plain"}): steady={steady60Null.AvgFood}, host={hostReopen.AvgFood}");
        }
    }
}
