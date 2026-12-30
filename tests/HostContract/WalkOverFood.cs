#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>#650: looking for something nobody can find does not make people walk over their food forever without eating.</summary>
internal static class WalkOverFoodContract
{
    private const string Who = "ann";

    public static void Check(string directory)
    {
        WalksOverBiteExactRepro();
        FarBiteTurnBackAtP11();
        SideBranchBite();
        ShortRetentionWalkOver();
        ThirdNeedStillFound();
        NothingKnownStillLooks();
        SlowMealAndUrgentThirstNotBroken();
        SameNeedBetterMealElsewhere();
        ChallengerYShapeNoLockout();
        HazardAndSustainedControls();
        SaveReopenParity(directory);
        ManyWorlds(4);
        Console.WriteLine("PASS: #650 whoever walks past a bite takes it");
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private sealed class WalkWorld : IDisposable
    {
        private readonly HostManifest world;
        private readonly string? slot;
        internal EngineSession Game { get; private set; }
        internal List<LifeEvent> Log { get; } = [];
        internal int FoodZeroTicks { get; private set; }
        internal int WaterZeroTicks { get; private set; }
        internal HashSet<string> Visited { get; } = [];
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Ann => Game.ReadAutonomy(new(Who)).Actor!;

        internal WalkWorld(
            int bite,
            int away,
            int tail,
            int thirst,
            int waterW = 3,
            int thirdW = 1,
            int thirdDecay = 1,
            int retention = 1_000,
            bool hasFood = true,
            bool hasWater = true,
            int realToyAt = -1,
            int toyUnits = 900_000,
            bool sideBranch = false,
            int snackDuration = 1,
            string? slot = null,
            string? encoding = null)
        {
            this.slot = slot;
            world = new(1, "walkover", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };
            Game = EngineSession.Connect(world, slot);
            Game.DefineNeed(new("food", 100, 1, 1));
            if (hasWater) Game.DefineNeed(new("water", 100, thirst, waterW));
            Game.DefineNeed(new("fun", 100, thirdDecay, thirdW));
            if (hasFood) Game.DefineResource(new("snack", 1_000_000));
            if (hasWater) Game.DefineResource(new("water", 1_000_000));
            Game.DefineResource(new("toy", 1_000_000));
            if (hasFood) Game.DefineAction(new("nibble", 1, "snack", 1, snackDuration, [new("food", bite)]));
            if (hasWater) Game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
            Game.DefineAction(new("play", 1, "toy", 2, 1, [new("fun", 100)]));
            if (hasFood) Game.SupplyTarget(new("snack", "snack", 900_000, 1));
            if (hasWater) Game.SupplyTarget(new("well", "water", 900_000, 1));
            Game.SupplyTarget(new("toy", "toy", toyUnits, 1));

            var sites = new List<Site>();
            if (!sideBranch)
            {
                int last = away + tail;
                for (int i = 0; i <= last; i++)
                {
                    string[] exits = [.. new[] { i - 1, i + 1 }.Where(n => n >= 0 && n <= last).Select(n => "p" + n)];
                    List<string> tgts = [];
                    if (hasWater && i == 0) tgts.Add("well");
                    if (hasFood && i == away) tgts.Add("snack");
                    if (i == realToyAt) tgts.Add("toy");
                    sites.Add(new("p" + i, exits, [.. tgts]));
                }
            }
            else
            {
                sites.Add(new("p0", ["s1", "q1"], hasWater ? ["well"] : []));
                for (int i = 1; i <= away; i++)
                    sites.Add(new("s" + i, [.. new[] { i == 1 ? "p0" : "s" + (i - 1), i < away ? "s" + (i + 1) : null }.OfType<string>()], hasFood && i == away ? ["snack"] : []));
                for (int i = 1; i <= tail; i++)
                    sites.Add(new("q" + i, [.. new[] { i == 1 ? "p0" : "q" + (i - 1), i < tail ? "q" + (i + 1) : null }.OfType<string>()], []));
            }
            if (realToyAt < 0) sites.Add(new("nowhere", [], ["toy"]));
            Game.SetupAutonomy(new([.. sites], Retention: retention));
            Game.BindActor(new(Who, Who, "person"));
            Game.AddNeed(new(Who, "food", 40));
            if (hasWater) Game.AddNeed(new(Who, "water", 100));
            Game.AddNeed(new(Who, "fun", thirdDecay > 0 ? 40 : 0));
            Game.EnrollActor(new(Who, "p0"));
            Visited.Add("p0");
        }

        internal WalkWorld To(long until, bool reopen = false, Func<bool>? stop = null)
        {
            while (Now < until && stop?.Invoke() != true)
            {
                var res = Game.AdvanceAutonomy(new(Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1));
                Log.AddRange(res.Events);
                Visited.Add(Ann.Place);
                var lvls = Game.ReadBehavior(new(Who)).Levels!;
                if (lvls.First(l => l.NeedId == "food").Level == 0) FoodZeroTicks++;
                if (lvls.FirstOrDefault(l => l.NeedId == "water")?.Level == 0) WaterZeroTicks++;
                if (reopen && slot != null) { Game.Save(); Game.Dispose(); Game = EngineSession.Connect(world, slot); }
            }
            return this;
        }

        internal void Set(string need, int targetLevel)
        {
            int cur = Game.ReadBehavior(new(Who)).Levels!.First(l => l.NeedId == need).Level;
            if (cur != targetLevel)
                Require(Game.ReportNeedDelta(new("walkover", $"{need}-{Now}-{targetLevel}", Who, need, targetLevel - cur, Now, "host", "set")), $"Setup: set {need}");
        }

        internal int Did(string action, long from = 0) => Log.Count(e => e.Tick >= from && e.Kind == "act" && e.Step?.ActionId == action);
        internal string Summary => string.Join(" ", Log.Where(e => e.Kind is "arrived" or "act").Select(e => e.Kind == "act" ? $"{e.Tick}:{e.Step!.ActionId}" : $"{e.Tick}>{e.SiteId}"));
        public void Dispose() => Game.Dispose();
    }

    // Exact #650 bug scenario: bite of 8 at p6, water at p0, thirst 4/tick (weight 3), unfindable third need (weight 1 and 2).
    private static void WalksOverBiteExactRepro()
    {
        foreach (int thirdW in new[] { 1, 2 })
        {
            using var w = new WalkWorld(bite: 8, away: 6, tail: 20, thirst: 4, waterW: 3, thirdW: thirdW, retention: 1_000).To(2_500);
            int bites = w.Did("nibble"), drinks = w.Did("drink");
            Require(bites >= (thirdW == 1 ? 40 : 20) && drinks >= 40 && w.FoodZeroTicks < 2_000,
                $"#650 exact repro (thirdW={thirdW}): expected regular eating and drinking, got bites={bites}, drinks={drinks}, food0={w.FoodZeroTicks}");
        }
    }

    // Farther bite (at p12, including bite=8) where baseline kept turning back at p11/p12 without ever reaching p12 or learning from turn-backs.
    /// <summary>People who miss a third thing that's nowhere, in 432 worlds: how many never take a bite, and for how long food and water are at 0.</summary>
    internal static void Grid() => ManyWorlds(1);

    private static void ManyWorlds(int every)
    {
        var all = (from bite in new[] { 8, 15, 30 } from away in new[] { 3, 6, 12 } from thirst in new[] { 1, 2, 4 } from waterW in new[] { 1, 2, 3 } from thirdW in new[] { 1, 2 } from decay in new[] { 0, 1 } from keeps in new[] { 100, 1_000 }
                   where decay == 1 || waterW > 1 where waterW != 2 || keeps == 1_000 select (bite, away, thirst, waterW, thirdW, decay, keeps)).Where((_, i) => i % every == 0).ToArray();
        var done = new (int Bites, int Food, int Water)[all.Length];
        Parallel.For(0, all.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => { var w = all[i]; using var world = new WalkWorld(w.bite, w.away, 12, w.thirst, w.waterW, w.thirdW, w.decay, w.keeps).To(1_500); done[i] = (world.Did("nibble"), world.FoodZeroTicks, world.WaterZeroTicks); });
        Require(done.All(d => d.Bites > 0) || every == 1, $"{done.Count(d => d.Bites == 0)} of {all.Length} worlds without a bite.");
        Console.WriteLine($"{all.Length} worlds: {done.Count(d => d.Bites == 0)} without a bite, {done.Sum(d => (long)d.Bites)} bites, food at 0 for {done.Sum(d => (long)d.Food)}, water for {done.Sum(d => (long)d.Water)} ticks"); if (Environment.GetEnvironmentVariable("OUT") is { } file) File.WriteAllLines(file, all.Zip(done, (w, d) => $"{w}\t{d.Bites}\t{d.Food}\t{d.Water}"));
    }

    private static void FarBiteTurnBackAtP11()
    {
        foreach (int bite in new[] { 15, 30 })
        {
            using var w = new WalkWorld(bite: bite, away: 12, tail: 20, thirst: 4, waterW: 3, thirdW: 1, retention: 1_000).To(2_500);
            Require(w.Did("nibble") >= 20 && w.Did("drink") >= 40,
                $"Far bite at p12 (bite={bite}): expected bites >= 20, got bites={w.Did("nibble")}, drinks={w.Did("drink")}, food0={w.FoodZeroTicks}");
        }
        using (var tight = new WalkWorld(bite: 8, away: 12, tail: 20, thirst: 4, waterW: 3, thirdW: 1, retention: 1_000).To(2_500))
        {
            Require(tight.Did("nibble") >= 3 && tight.Did("drink") >= 40,
                $"Far bite at p12 (bite=8, thirst=4): expected bites >= 3, got bites={tight.Did("nibble")}, drinks={tight.Did("drink")}, food0={tight.FoodZeroTicks}");
        }
        using (var calm = new WalkWorld(bite: 8, away: 12, tail: 20, thirst: 2, waterW: 3, thirdW: 1, retention: 1_000).To(2_500))
        {
            Require(calm.Did("nibble") >= 20 && calm.Did("drink") >= 20,
                $"Far bite at p12 (bite=8, thirst=2): expected bites >= 20, got bites={calm.Did("nibble")}, drinks={calm.Did("drink")}, food0={calm.FoodZeroTicks}");
        }
    }

    // Food on a side branch from p0 while an empty branch stretches 20 steps away.
    private static void SideBranchBite()
    {
        foreach (int bite in new[] { 8, 15 })
        {
            using var w = new WalkWorld(bite: bite, away: 6, tail: 20, thirst: 4, waterW: 3, thirdW: 1, retention: 1_000, sideBranch: true).To(2_500);
            Require(w.Did("nibble") >= (bite == 8 ? 10 : 20) && w.Did("drink") >= 40,
                $"Side-branch bite (bite={bite}): expected bites >= 10/20, got bites={w.Did("nibble")}, drinks={w.Did("drink")}");
        }
    }

    // Short memory retention where p7 is continually forgotten from p6 -> must still preserve Vain across drinks and eat.
    private static void ShortRetentionWalkOver()
    {
        using var w = new WalkWorld(bite: 8, away: 6, tail: 20, thirst: 4, waterW: 3, thirdW: 1, retention: 10).To(2_500);
        Require(w.Did("nibble") >= 20 && w.Did("drink") >= 30,
            $"Short retention (10): expected bites >= 20, got bites={w.Did("nibble")}, drinks={w.Did("drink")}");
    }

    // Positive control: when the third need IS somewhere reachable (or opens later), people still explore, find it, and use it alongside eating & drinking.
    private static void ThirdNeedStillFound()
    {
        foreach (var (thirst, atP, openAt) in new[] { (4, 10, 0), (4, 10, 400), (4, 12, 0), (2, 15, 0), (2, 15, 600), (2, 20, 0) })
        {
            using var w = new WalkWorld(bite: 8, away: 6, tail: 20, thirst: thirst, waterW: 3, thirdW: 1, retention: 1_000,
                realToyAt: atP, toyUnits: openAt > 0 ? 1 : 900_000);
            if (openAt > 0)
            {
                w.To(openAt - 1);
                w.Game.SupplyTarget(new("toy", "toy", 900_000, 2));
            }
            w.To(2_500);
            Require(w.Did("nibble") >= 20 && w.Did("play") >= 10,
                $"Reachable 3rd need (thirst={thirst}, p{atP}, open={openAt}): bites={w.Did("nibble")}, plays={w.Did("play")}, drinks={w.Did("drink")}");
        }
    }

    // Negative control: when nothing they know of helps, they keep exploring endlessly and visit every place.
    private static void NothingKnownStillLooks()
    {
        using var w = new WalkWorld(bite: 8, away: 2, tail: 3, thirst: 1, hasFood: false, hasWater: false, retention: 5).To(400);
        Require(w.Ann.Lookout is { Vain: > 30, Toward: not null } && w.Visited.Count == 6,
            $"Nothing known helps: expected tireless exploration across all 6 sites, visited={w.Visited.Count}, lookout={JsonSerializer.Serialize(w.Ann.Lookout)}");
    }

    // Controls when standing right at p6 (food=0) arrived via explore toward p7:
    // 1) A slow 20-tick meal (+60) must NOT preempt a faster-per-tick drink at p0.
    // 2) When water is at 0 as well, they take one bite in passing and then go straight for water.
    // 3) Positive control: a quick 1-tick bite (+20, score 3,600) that loses in total score to drink (water=36 at t=5 -> water=35 at t=6, drink score 12,669) still stops them at p6 because it wins per tick (3,600 vs 1,809).
    private static void SlowMealAndUrgentThirstNotBroken()
    {
        // Set needs at t=5 while exploring p5 -> p6, then inspect the exact decision on arriving at p6 at t=6.
        using (var slow = new WalkWorld(bite: 60, away: 6, tail: 10, thirst: 1, waterW: 3, thirdW: 1, thirdDecay: 0, retention: 1_000, snackDuration: 20))
        {
            slow.To(5);
            Require(slow.Ann is { Place: "p5", Step: { Purpose: "explore", Destination: "p6" } }, $"Setup slow t=5: {slow.Ann.Place} {slow.Ann.Step}");
            slow.Set("food", 0);
            slow.Set("water", 20);
            slow.To(6);
            Require(slow.Ann is { Place: "p6", Step: { Purpose: "seek", Destination: "p5", TargetId: "well", NextAction: "drink" } },
                $"Slow meal at p6 must not preempt faster-per-tick drink: place={slow.Ann.Place}, step={slow.Ann.Step}");
            slow.To(20);
            string firstDone = slow.Log.First(e => e.Tick >= 6 && e.Kind == "act").Step!.ActionId!;
            Require(firstDone == "drink", $"Slow meal must finish drink first: firstDone={firstDone}");
        }

        // Water is at 0, too, and worth much more. But they're standing next to the bite.
        using (var urgent = new WalkWorld(bite: 8, away: 6, tail: 10, thirst: 1, waterW: 3, thirdW: 1, thirdDecay: 0, retention: 1_000))
        {
            urgent.To(5);
            Require(urgent.Ann is { Place: "p5", Step: { Purpose: "explore", Destination: "p6" } }, $"Setup urgent t=5: {urgent.Ann.Place} {urgent.Ann.Step}");
            urgent.Set("food", 0);
            urgent.Set("water", 0);
            urgent.To(6);
            Require(urgent.Ann is { Place: "p6", Step: { Purpose: "act", ActionId: "nibble" } }, $"A bite in passing takes one tick, and the well is six away: place={urgent.Ann.Place}, step={urgent.Ann.Step}");
            urgent.To(7);
            Require(urgent.Ann is { Place: "p6", Step: { Purpose: "seek", Destination: "p5", TargetId: "well" } }, $"After one bite they go to the well: place={urgent.Ann.Place}, step={urgent.Ann.Step}");
        }

        // Quick 1-tick bite (+20 -> 3,600/tick) beats water=36 at t=5 (water=35 at t=6 -> 12,669 / 7 = 1,809/tick) per tick even though total score of drink is higher.
        using (var quick = new WalkWorld(bite: 20, away: 6, tail: 10, thirst: 1, waterW: 3, thirdW: 1, thirdDecay: 0, retention: 1_000))
        {
            quick.To(5);
            Require(quick.Ann is { Place: "p5", Step: { Purpose: "explore", Destination: "p6" } }, $"Setup quick t=5: {quick.Ann.Place} {quick.Ann.Step}");
            quick.Set("food", 0);
            quick.Set("water", 36);
            quick.To(6);
            Require(quick.Ann is { Place: "p6", Step: { Purpose: "act", ActionId: "nibble" } },
                $"Quick bite at p6 must win per tick right on arrival: place={quick.Ann.Place}, step={quick.Ann.Step}");
            quick.To(8);
            string firstDone = quick.Log.First(e => e.Tick >= 6 && e.Kind == "act").Step!.ActionId!;
            Require(firstDone == "nibble", $"Quick bite must complete first: firstDone={firstDone}");
        }
    }

    // Same-need boundary control (guards HelpsOtherAtZero vs HelpsAtZero):
    // Standing at p0 (food=0, not already on a seek trip) with local bite (+20, distance 0) and distant feast (+100, distance 3),
    // both helping food: must walk to the distant better meal instead of taking the local small bite every time.
    private static void SameNeedBetterMealElsewhere()
    {
        using var game = EngineSession.Connect(new(1, "same-need", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        game.DefineNeed(new("food", 100, 1));
        game.DefineResource(new("stew", 1_000));
        game.DefineResource(new("bread", 1_000));
        game.DefineAction(new("eat", 1, "stew", 2, 1, [new("food", 20)]));
        game.DefineAction(new("snack", 1, "bread", 1, 1, [new("food", 100)]));
        // Stew starts with 1 unit (below eat's cost 2) so she explores out to p3, sees & eats bread, and returns home to p0 first.
        game.SupplyTarget(new("stew", "stew", 1, 1));
        game.SupplyTarget(new("bread", "bread", 500, 1));
        game.SetupAutonomy(new([
            new("p0", ["p1"], ["stew"]),
            new("p1", ["p0", "p2"], []),
            new("p2", ["p1", "p3"], []),
            new("p3", ["p2"], ["bread"]),
        ], Retention: 1_000));
        game.BindActor(new(Who, Who, "person"));
        game.AddNeed(new(Who, "food", 40));
        game.EnrollActor(new(Who, "p0"));

        var log = new List<LifeEvent>();
        for (long t = 1; t <= 20; t++)
        {
            log.AddRange(game.AdvanceAutonomy(new(t, 512, t)).Events);
            if (t >= 6 && game.ReadAutonomy(new(Who)).Actor!.Place == "p0") break;
        }
        long now = game.ReadAutonomy(new()).Tick;
        Require(game.ReadAutonomy(new(Who)).Actor!.Place == "p0", "Setup: back at p0 after seeing p3.");
        game.SupplyTarget(new("stew", "stew", 500, 2));
        int cur = game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "food").Level;
        Require(game.ReportNeedDelta(new("same-need", "drop", Who, "food", -cur, now, "host", "drop")), "Setup: drop food to 0 at p0.");
        log.Clear();
        for (long t = now + 1; t <= now + 8; t++) log.AddRange(game.AdvanceAutonomy(new(t, 512, t)).Events);
        string? firstAct = log.FirstOrDefault(e => e.Kind == "act")?.Step?.ActionId;
        Require(firstAct == "snack", $"Same-need better meal at p3 must beat local small stew at p0: firstAct={firstAct}");
    }

    // Challenger Y-shape test (#650 Round 1): known option far away (w11 at way=11) preserves Vain across breaks;
    // an unseen reachable third need at r.Distance = 6 (< way + 1 = 12) must still halve with Breaks down to 1 rather than locking out once Vain >= 3.
    private static void ChallengerYShapeNoLockout()
    {
        using var g = EngineSession.Connect(new(1, "yshape", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        g.DefineNeed(new("food", 100, 7, 1));
        g.DefineNeed(new("water", 100, 10, 3));
        g.DefineNeed(new("fun", 100, 1, 2));
        g.DefineResource(new("snack", 1_000_000));
        g.DefineResource(new("water", 1_000_000));
        g.DefineResource(new("toy", 1_000_000));
        g.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 65)]));
        g.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
        g.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 100)]));
        g.SupplyTarget(new("snack", "snack", 900_000, 1));
        g.SupplyTarget(new("well", "water", 900_000, 1));
        g.SupplyTarget(new("toy", "toy", 900_000, 1));
        var sites = new List<Site>
        {
            new("p0", ["w11", "v1", "z1", "u6"], ["well"]),
            new("w11", ["p0"], ["snack"]),
            new("u6", ["p0"], ["toy"]),
            new("v1", ["p0", "v2"], []), new("v2", ["v1", "v3"], []), new("v3", ["v2", "v4"], []), new("v4", ["v3"], []),
            new("z1", ["p0", "z2"], []), new("z2", ["z1", "z3"], []), new("z3", ["z2", "z4"], []), new("z4", ["z3"], []),
        };
        g.SetupAutonomy(new([.. sites], Retention: 1_000));
        int rev = 0;
        foreach (var (a, b, d) in new[] { ("p0", "w11", 11), ("p0", "u6", 6) })
            Require(g.ReviseHabitat(new(++rev, "connect", a, b, d)) && g.ReviseHabitat(new(++rev, "connect", b, a, d)), "Setup: Y-shape roads");
        g.BindActor(new(Who, Who, "person"));
        g.AddNeed(new(Who, "food", 100));
        g.AddNeed(new(Who, "water", 1));
        g.AddNeed(new(Who, "fun", 100));
        // Start at w11 so she walks 11 ticks to well at p0 first, learning both w11 (snack, way=11) and p0 (well) cleanly with Lookout==null.
        g.EnrollActor(new(Who, "w11"));

        long t = 0;
        bool drankAtP0 = false;
        while (t < 30 && !drankAtP0)
        {
            t++;
            var res = g.AdvanceAutonomy(new(t, 512, g.ReadAutonomy(new()).Batch + 1));
            drankAtP0 = g.ReadAutonomy(new(Who)).Actor!.Place == "p0" && res.Events.Any(e => e.Kind == "completed" && e.Step?.ActionId == "drink");
        }
        Require(drankAtP0 && g.ReadAutonomy(new(Who)).Actor!.Lookout == null, $"Setup Y-shape drink at p0: drank={drankAtP0}, t={t}");
        var lvls = g.ReadBehavior(new(Who)).Levels!;
        int curFood = lvls.First(l => l.NeedId == "food").Level;
        int curFun = lvls.First(l => l.NeedId == "fun").Level;
        if (curFood > 0) Require(g.ReportNeedDelta(new("yshape", "hungry", Who, "food", -curFood, t, "host", "drop")), "Setup food=0");
        if (curFun > 0) Require(g.ReportNeedDelta(new("yshape", "bored", Who, "fun", -curFun, t, "host", "drop")), "Setup fun=0");

        int plays = 0, drinks = 0, maxBreaks = 0;
        while (t < 1_500)
        {
            t++;
            var res = g.AdvanceAutonomy(new(t, 512, g.ReadAutonomy(new()).Batch + 1));
            plays += res.Events.Count(e => e.Kind == "act" && e.Step?.ActionId == "play");
            drinks += res.Events.Count(e => e.Kind == "act" && e.Step?.ActionId == "drink");
            maxBreaks = Math.Max(maxBreaks, g.ReadAutonomy(new(Who)).Actor!.Lookout?.Breaks ?? 0);
        }
        Require(plays >= 5 && drinks >= 20 && maxBreaks >= 2,
            $"Y-shape must break out to u6 (r=6 < way+1=12): plays={plays}, drinks={drinks}, maxBreaks={maxBreaks}");
    }

    // Round 2 boundary controls (#650):
    // 1) Turning back for storm shelter must NOT increment Vain.
    // 2) Entering a sustained activity preserves Vain ONLY when another need at 0 (not covered by the activity) still has known viable relief.
    // 3) Completing drink preserves Vain when food=0 still has a known 2-step enabling plan (earn -> buy).
    // 4) Local food that NeverWorked does not preserve Vain across drink and is not retried via HelpsOtherAtZero.
    private static void HazardAndSustainedControls()
    {
        // (1) Hazard turn-back preserves Vain without incrementing it.
        using (var storm = EngineSession.Connect(new(1, "stormvain", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])))
        {
            storm.DefineNeed(new("water", 100, 1, 1));
            storm.DefineNeed(new("fun", 100, 0, 1));
            storm.DefineResource(new("water", 1_000_000));
            storm.DefineResource(new("toy", 1_000_000));
            storm.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
            storm.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 100)]));
            storm.SupplyTarget(new("well", "water", 900_000, 1));
            storm.SupplyTarget(new("toy", "toy", 900_000, 1));
            storm.SetupAutonomy(new([
                new("p0", ["p1"], ["well"]) { Sheltered = true },
                new("p1", ["p0", "p2"], []),
                new("p2", ["p1", "p3"], []),
                new("p3", ["p2"], []),
                new("nowhere", [], ["toy"]),
            ], Retention: 1_000));
            storm.BindActor(new(Who, Who, "person"));
            storm.AddNeed(new(Who, "water", 100));
            storm.AddNeed(new(Who, "fun", 0));
            storm.EnrollActor(new(Who, "p1"));
            storm.AdvanceAutonomy(new(1, 64, 1)); // tick 1 walks p1 -> p0 (Toward="p0"); loop waits until arriving at p0 and setting Toward="p2" before reporting global rain.
            for (long t = 2; t <= 10 && storm.ReadAutonomy(new(Who)).Actor is not { Place: "p0", Lookout.Toward: "p2" }; t++)
                storm.AdvanceAutonomy(new(t, 64, storm.ReadAutonomy(new()).Batch + 1));
            var before = storm.ReadAutonomy(new(Who)).Actor!;
            Require(before is { Place: "p0", Lookout.Toward: "p2" }, $"Setup hazard: {before.Place} toward={before.Lookout?.Toward}");
            int? vainBefore = before.Lookout!.Vain;
            long now = storm.ReadAutonomy(new()).Tick;
            Require(storm.ReportHazard(new("rain", "global", 100, "rain", now, now + 40, 1, "watch")), "Setup rain");
            var res = storm.AdvanceAutonomy(new(now + 1, 64, storm.ReadAutonomy(new()).Batch + 1));
            var after = storm.ReadAutonomy(new(Who)).Actor!;
            Require(after.Place == "p1" && (res.Events.Any(e => e.Step?.Purpose == "shelter") || after.Step?.Purpose == "shelter") && after.Lookout?.Vain == vainBefore,
                $"Shelter must not increment Vain: before={vainBefore}, after={after.Lookout?.Vain}, place={after.Place}, step={after.Step?.Purpose}");
        }

        // (2) Sustained activity entry: resets Vain when no other need at 0 has relief, preserves Vain when food=0 does.
        foreach (bool hasFoodRelief in new[] { false, true })
        {
            using var sus = EngineSession.Connect(new(1, "susvain", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
            sus.DefineNeed(new("rest", 100, 1, 5));
            sus.DefineNeed(new("food", 100, 0, 1));
            sus.DefineNeed(new("fun", 100, 0, 1));
            sus.DefineResource(new("snack", 1_000_000));
            sus.DefineResource(new("toy", 1_000_000));
            sus.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 40)]));
            sus.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 100)]));
            sus.SupplyTarget(new("snack", "snack", 900_000, 1));
            sus.SupplyTarget(new("toy", "toy", 900_000, 1));
            sus.SetupAutonomy(new([
                new("bay", ["s1"], hasFoodRelief ? ["snack"] : []),
                new("s1", ["bay", "s2"], []),
                new("s2", ["s1", "s3"], []),
                new("s3", ["s2", "s4"], []),
                new("s4", ["s3"], []),
                new("nowhere", [], ["toy"]),
            ], Retention: 1_000));
            sus.DefineSustainedActivity(new("nap", 1, "bay", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20, [new("rest", 20)], StopThreshold: 90));
            sus.BindActor(new(Who, Who, "person"));
            sus.AddNeed(new(Who, "rest", 98));
            sus.AddNeed(new(Who, "food", 80));
            sus.AddNeed(new(Who, "fun", 0));
            sus.EnrollActor(new(Who, "bay"));
            long t = 0;
            for (; t < 6; t++) sus.AdvanceAutonomy(new(t + 1, 64, sus.ReadAutonomy(new()).Batch + 1));
            // Explored s1..s4 with Vain > 0; now drop rest=0 (and food=0 when hasFoodRelief) so Ann returns to bay to nap.
            int curRest = sus.ReadBehavior(new(Who)).Levels!.First(l => l.NeedId == "rest").Level;
            Require(sus.ReportNeedDelta(new("susvain", "tired", Who, "rest", -curRest, t, "host", "tired")), "Setup rest=0");
            if (hasFoodRelief)
            {
                int curFood = sus.ReadBehavior(new(Who)).Levels!.First(l => l.NeedId == "food").Level;
                Require(sus.ReportNeedDelta(new("susvain", "hungry", Who, "food", -curFood, t, "host", "hungry")), "Setup food=0");
            }
            SustainedActivityDecision? nap = null;
            for (int step = 0; step < 30 && nap == null; step++)
            {
                t++;
                sus.AdvanceAutonomy(new(t, 64, sus.ReadAutonomy(new()).Batch + 1));
                nap = sus.SustainedActivityStatus(new(Who)).Active.SingleOrDefault();
            }
            int? vainBeforeNap = sus.ReadAutonomy(new(Who)).Actor!.Lookout?.Vain;
            Require(nap != null && (vainBeforeNap ?? 0) > 0, $"Setup nap: nap={nap != null}, vainBefore={vainBeforeNap}");
            int breaksBefore = sus.ReadAutonomy(new(Who)).Actor!.Lookout?.Breaks ?? 0;
            sus.ReportSustainedActivity(new("susvain", "enter-nap", Who, nap!.OccurrenceId, "nap", "entered", t));
            var lookAfter = sus.ReadAutonomy(new(Who)).Actor!.Lookout!;
            if (hasFoodRelief)
                Require(lookAfter.Vain == vainBeforeNap && lookAfter.Breaks == breaksBefore + 1,
                    $"Sustained entry with food=0 must preserve Vain: before={vainBeforeNap}, after={lookAfter.Vain}, breaks={lookAfter.Breaks}");
            else
                Require(lookAfter.Vain == null && lookAfter.Breaks == breaksBefore + 1,
                    $"Sustained entry without other relief at 0 must reset Vain: after={lookAfter.Vain}, breaks={lookAfter.Breaks}");
        }

        // (3) 2-step enabling plan (earn -> buy) for food=0 preserves Vain when completing drink at p0.
        using (var pair = EngineSession.Connect(new(1, "pairvain", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])))
        {
            pair.DefineNeed(new("water", 100, 1, 3));
            pair.DefineNeed(new("food", 100, 0, 1));
            pair.DefineNeed(new("coin", 100, 0, 1));
            pair.DefineNeed(new("fun", 100, 0, 1));
            pair.DefineResource(new("water", 1_000_000));
            pair.DefineResource(new("stall", 1_000_000));
            pair.DefineResource(new("counter", 1_000_000));
            pair.DefineResource(new("toy", 1_000_000));
            pair.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
            pair.DefineAction(new("earn", 1, "stall", 1, 1, [new("coin", 5)], Cost: 1_000));
            pair.DefineAction(new("buy", 1, "counter", 1, 1, [new("coin", -5), new("food", 80)]));
            pair.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 100)]));
            pair.SupplyTarget(new("well", "water", 900_000, 1));
            pair.SupplyTarget(new("stall", "stall", 900_000, 1));
            pair.SupplyTarget(new("counter", "counter", 900_000, 1));
            pair.SupplyTarget(new("toy", "toy", 900_000, 1));
            pair.SetupAutonomy(new([
                new("p0", ["p1"], ["well", "stall", "counter"]),
                new("p1", ["p0", "p2"], []),
                new("p2", ["p1", "p3"], []),
                new("p3", ["p2"], []),
                new("nowhere", [], ["toy"]),
            ], Retention: 1_000));
            pair.BindActor(new(Who, Who, "person"));
            pair.AddNeed(new(Who, "water", 100));
            pair.AddNeed(new(Who, "food", 80));
            pair.AddNeed(new(Who, "coin", 0));
            pair.AddNeed(new(Who, "fun", 0));
            pair.EnrollActor(new(Who, "p0"));
            long t = 0;
            for (; t < 5; t++) pair.AdvanceAutonomy(new(t + 1, 64, pair.ReadAutonomy(new()).Batch + 1)); // visits p1..p3 -> Vain >= 2
            int? vainBefore = pair.ReadAutonomy(new(Who)).Actor!.Lookout?.Vain;
            Require((vainBefore ?? 0) >= 2, $"Setup pair vain: {vainBefore}");
            int curW = pair.ReadBehavior(new(Who)).Levels!.First(l => l.NeedId == "water").Level;
            pair.ReportNeedDelta(new("pairvain", "dry", Who, "water", -curW, t, "host", "thirst"));
            pair.ReportNeedDelta(new("pairvain", "hungry", Who, "food", -80, t, "host", "hunger"));
            bool drank = false;
            int? vainAfterDrink = null;
            int? breaksAfterDrink = null;
            for (int step = 0; step < 20 && !drank; step++)
            {
                t++;
                var res = pair.AdvanceAutonomy(new(t, 64, pair.ReadAutonomy(new()).Batch + 1));
                if (res.Events.Any(e => e.Kind == "completed" && e.Step?.ActionId == "drink"))
                {
                    drank = true;
                    var look = pair.ReadAutonomy(new(Who)).Actor!.Lookout;
                    vainAfterDrink = look?.Vain;
                    breaksAfterDrink = look?.Breaks;
                }
            }
            Require(drank && vainAfterDrink is > 0 && breaksAfterDrink >= 1,
                $"2-step earn->buy must preserve Vain across drink: drank={drank}, vainBefore={vainBefore}, vainAfter={vainAfterDrink}, breaks={breaksAfterDrink}");
        }

        // (4a) NeverWorked local food does NOT preserve Vain on drink completion (#650).
        using (var nw = EngineSession.Connect(new(1, "nwvain", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])))
        {
            nw.DefineNeed(new("food", 100, 1, 1));
            nw.DefineNeed(new("water", 100, 5, 3));
            nw.DefineNeed(new("fun", 100, 0, 1));
            nw.DefineResource(new("snack", 1_000_000));
            nw.DefineResource(new("water", 1_000_000));
            nw.DefineResource(new("toy", 1_000_000));
            nw.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 8)]));
            nw.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
            nw.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 100)]));
            nw.SupplyTarget(new("snack", "snack", 900_000, 1));
            nw.SupplyTarget(new("well", "water", 900_000, 1));
            nw.SupplyTarget(new("toy", "toy", 900_000, 1));
            nw.SetupAutonomy(new([
                new("p0", ["p1"], ["snack"]),
                new("p1", ["p0", "p2"], []),
                new("p2", ["p1", "p3"], []),
                new("p3", ["p2", "p4"], []),
                new("p4", ["p3"], ["well"]),
                new("nowhere", [], ["toy"]),
            ], Execution: "host", Retention: 1_000));
            nw.BindActor(new(Who, Who, "person"));
            nw.AddNeed(new(Who, "food", 0));
            nw.AddNeed(new(Who, "water", 95));
            nw.AddNeed(new(Who, "fun", 100));
            nw.EnrollActor(new(Who, "p0"));
            int drinks = 0;
            bool startedExplore = false, droppedWater = false, drank = false;
            int? vainAfterDrink = -1;
            for (int guard = 0; guard < 2_000; guard++)
            {
                var snap = nw.ReadAutonomy(new(Who));
                bool nwSnack = snap.Actor!.Experience.Any(e => e.TargetId == "snack" && e.Losses > 2 && e.FailedAt != null);
                if (snap.Actor.Waiting)
                {
                    var st = snap.Actor.Step!;
                    bool isDrink = st.ActionId == "drink";
                    bool worked = isDrink || st.ActionId != "nibble";
                    nw.RespondAutonomy(new(Who, st.Token, worked));
                    if (isDrink)
                    {
                        drinks++;
                        if (!drank && (snap.Actor.Lookout?.Vain ?? 0) > 0)
                        {
                            drank = true;
                            nw.AdvanceAutonomy(new(snap.Tick, 64, snap.Batch + 1));
                            vainAfterDrink = nw.ReadAutonomy(new(Who)).Actor!.Lookout?.Vain;
                            break;
                        }
                    }
                    continue;
                }
                if (!startedExplore && nwSnack)
                {
                    startedExplore = true;
                    nw.ReportNeedDelta(new("nwvain", "nofun", Who, "fun", -100, snap.Tick, "host", "bored"));
                }
                if (startedExplore && !droppedWater && (snap.Actor.Lookout?.Vain ?? 0) >= 3)
                {
                    droppedWater = true;
                    int curW = nw.ReadBehavior(new(Who)).Levels!.First(l => l.NeedId == "water").Level;
                    if (curW > 10) nw.ReportNeedDelta(new("nwvain", "thirsty", Who, "water", -(curW - 10), snap.Tick, "host", "thirst"));
                }
                if (snap.Tick >= 80) break;
                nw.AdvanceAutonomy(new(Math.Min(80, Math.Max(snap.Tick, snap.NextTick ?? snap.Tick + 1)), 64, snap.Batch + 1));
            }
            Require(startedExplore && drank && drinks >= 1 && vainAfterDrink == null,
                $"NeverWorked local food control 4a failed: startedExplore={startedExplore}, drank={drank}, drinks={drinks}, vainAfterDrink={vainAfterDrink}");
        }

        // (4b) HelpsOtherAtZero ignores NeverWorked local food even when Expected(nibble)/tick beats drink/tick (#650).
        using (var nwHelp = EngineSession.Connect(new(1, "nwhelp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])))
        {
            nwHelp.DefineNeed(new("food", 100, 1, 4));
            nwHelp.DefineNeed(new("water", 100, 1, 3));
            nwHelp.DefineResource(new("snack", 1_000_000));
            nwHelp.DefineResource(new("crumb", 1_000));
            nwHelp.DefineResource(new("water", 1_000_000));
            nwHelp.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 8)]));
            nwHelp.DefineAction(new("taste", 1, "crumb", 1, 1, [new("food", 100)]));
            nwHelp.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
            nwHelp.SupplyTarget(new("snack", "snack", 900_000, 1));
            nwHelp.SupplyTarget(new("crumb", "crumb", 1, 1));
            nwHelp.SupplyTarget(new("well", "water", 900_000, 1));
            nwHelp.SetupAutonomy(new([
                new("p0", ["p1"], ["snack", "crumb"]),
                new("p1", ["p0", "p2"], []),
                new("p2", ["p1", "p3"], []),
                new("p3", ["p2", "p4"], []),
                new("p4", ["p3"], ["well"]),
            ], Execution: "host", Retention: 1_000));
            nwHelp.BindActor(new(Who, Who, "person"));
            nwHelp.AddNeed(new(Who, "food", 0));
            nwHelp.AddNeed(new(Who, "water", 100));
            nwHelp.EnrollActor(new(Who, "p4"));
            bool droppedFood = false;
            Mind? decided = null;
            for (int guard = 0; guard < 200; guard++)
            {
                var snap = nwHelp.ReadAutonomy(new(Who));
                if (snap.Actor!.Waiting)
                {
                    var st = snap.Actor.Step!;
                    nwHelp.RespondAutonomy(new(Who, st.Token, st.ActionId != "nibble"));
                    if (st.ActionId == "taste" && !droppedFood)
                    {
                        nwHelp.AdvanceAutonomy(new(Math.Max(snap.Tick, snap.NextTick ?? snap.Tick), 64, snap.Batch + 1));
                        var afterTaste = nwHelp.ReadAutonomy(new(Who));
                        droppedFood = true;
                        int curF = nwHelp.ReadBehavior(new(Who)).Levels!.First(l => l.NeedId == "food").Level;
                        if (curF > 0) nwHelp.ReportNeedDelta(new("nwhelp", "hungry", Who, "food", -curF, afterTaste.Tick, "host", "hunger"));
                        continue;
                    }
                    // After responding false to the 3rd nibble at p0 (Losses was 2 -> becomes 3 in Finish before next Think),
                    // drop water to 45 before advancing so the very next Think sees NeverWorked(snack)==true and water=45.
                    if (st.ActionId == "nibble" && snap.Actor.Place == "p0" &&
                        snap.Actor.Experience.Any(e => e.TargetId == "snack" && e.Losses >= 2 && e.Wins == 0))
                    {
                        int curW = nwHelp.ReadBehavior(new(Who)).Levels!.First(l => l.NeedId == "water").Level;
                        nwHelp.ReportNeedDelta(new("nwhelp", "dry", Who, "water", -(curW - 45), snap.Tick, "host", "thirst"));
                        nwHelp.AdvanceAutonomy(new(Math.Max(snap.Tick, snap.NextTick ?? snap.Tick), 64, snap.Batch + 1));
                        decided = nwHelp.ReadAutonomy(new(Who)).Actor;
                        break;
                    }
                    continue;
                }
                if (snap.Tick >= 60) break;
                nwHelp.AdvanceAutonomy(new(Math.Min(60, Math.Max(snap.Tick, snap.NextTick ?? snap.Tick + 1)), 64, snap.Batch + 1));
            }
            Require(decided is { Place: "p0", Step: { Purpose: "seek", Destination: "p1", TargetId: "well", NextAction: "drink" } } &&
                    decided.Experience.Any(e => e.TargetId == "snack" && e.Losses > 2 && e.FailedAt != null),
                $"HelpsOtherAtZero must ignore NeverWorked nibble at p0: place={decided?.Place}, step={decided?.Step}, exp={decided?.Experience.FirstOrDefault()}");
        }
    }

    // Save/reopen parity across plain (null), br1, and br2 encodings on the #650 scenario, including serialized Lookout state.
    private static void SaveReopenParity(string directory)
    {
        using var steady = new WalkWorld(bite: 8, away: 6, tail: 20, thirst: 4, waterW: 3, thirdW: 1, retention: 1_000).To(250);
        string baseline = steady.Summary;
        string expectedLookout = JsonSerializer.Serialize(steady.Ann.Lookout);
        int bites = steady.Did("nibble");
        Require(bites >= 5 && steady.Ann.Lookout != null, $"Save parity baseline should eat and keep Lookout in 250 ticks: bites={bites}, lookout={expectedLookout}");
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string slot = Path.Combine(directory, $"walkover-{encoding ?? "plain"}.sim");
            using var reopened = new WalkWorld(bite: 8, away: 6, tail: 20, thirst: 4, waterW: 3, thirdW: 1, retention: 1_000, slot: slot, encoding: encoding).To(250, reopen: true);
            string actualLookout = JsonSerializer.Serialize(reopened.Ann.Lookout);
            Require(reopened.Summary == baseline && actualLookout == expectedLookout,
                $"Save/reopen parity mismatch ({encoding ?? "plain"}): summaryEq={reopened.Summary == baseline}, lookout={actualLookout} vs {expectedLookout}");
        }
    }
}
