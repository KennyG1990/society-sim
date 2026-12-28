#nullable enable
using SocietySim.Hosting;

/// <summary>With nothing left, they do not wait for a promised meal that they can no longer reach in time (#660).</summary>
internal static class UnreachablePromiseContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private sealed class Scene : IDisposable
    {
        private readonly HostManifest manifest;
        private readonly string slot;
        private readonly string execution;
        private readonly List<LifeEvent> log = [];

        internal EngineSession Game { get; private set; }
        internal long Zero { get; private set; }
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Ada => Game.ReadAutonomy(new("ada")).Actor!;
        internal int Level(string need) => Game.ReadBehavior(new("ada")).Levels!.Single(l => l.NeedId == need).Level;
        internal long? Kept(string promise) => Ada.Goals!.Single(g => g.Rule.GoalId == promise).Fulfilled;

        internal Scene(
            string directory,
            int meal,
            string places,
            string roads,
            string execution = "sim",
            string? encoding = null,
            int importance = 50)
        {
            this.execution = execution;
            slot = Path.Combine(directory, $"scene660-{Guid.NewGuid():N}.sim");
            manifest = new(1, "scene660", ["actorIds", "opportunities", "actionOutcomes"],
                ["identity", "behavior", "deliberation"])
            {
                CheckpointEncoding = encoding
            };
            Game = EngineSession.Connect(manifest, slot);
            foreach (string need in new[] { "food", "pay" })
                Game.DefineNeed(new(need, 100, 0));
            foreach (string what in new[] { "stew", "bread", "crumb" })
                Game.DefineResource(new(what, 1_000));
            Game.DefineAction(new("eat", 1, "stew", 1, meal, [new("food", 50)]));
            Game.DefineAction(new("snack", 1, "bread", 1, 1, [new("food", 30)]));
            Game.DefineAction(new("nibble", 1, "crumb", 1, 1, [new("food", 30)]));

            var ways = roads.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split('-', ':')).ToArray();
            string[] Next(string place) =>
                [.. ways.Where(w => w[0] == place).Select(w => w[1]).Concat(ways.Where(w => w[1] == place).Select(w => w[0]))];
            var sites = places.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split('='))
                .Select(p => new Site(p[0], Next(p[0]), p[1] == "" ? [] : p[1].Split(',')))
                .ToArray();
            foreach (string target in sites.SelectMany(s => s.Targets))
                Game.SupplyTarget(new(target, target.Split('/')[0], 900, 1));

            Game.SetupAutonomy(new(sites, Execution: execution, Retention: 5_000));
            int revision = 0;
            foreach (var w in ways)
            {
                foreach (var (from, to) in new[] { (w[0], w[1]), (w[1], w[0]) })
                    Game.ReviseHabitat(new(++revision, "connect", from, to, int.Parse(w[2])));
            }
            Game.BindActor(new("ada", "ada", "person"));
            foreach (string need in new[] { "food", "pay" })
                Game.AddNeed(new("ada", need, 100));
            Game.EnrollActor(new("ada", "home", Importance: importance));
        }

        internal Scene Promise(string id, string action, long start, long end, int importance = 50, string? target = null)
        {
            Require(Game.SetCommitment(new("ada", id, "guild", 1, action, start, end, importance, target)),
                $"Setup: promise '{id}' failed.");
            return this;
        }

        internal Scene SetFood(int level)
        {
            int cur = Level("food");
            if (cur != level)
                Game.ReportNeedDelta(new("scene660", $"food-{Now}-{level}", "ada", "food", level - cur, Now, "guild", "set"));
            return this;
        }

        internal Scene See(string place, string action, string target)
        {
            Promise("see-" + place, action, Now, Now + 80, importance: 100, target: target);
            Game.ReportDirection(new("ada", "see-" + place, 1, 1, Now, Now + 80, place, target, "guild", "observed"));
            for (int i = 0; i < 150 && !(Ada.Sightings.Any(s => s.SiteId == place) && Ada is { Place: "home", Step: null }); i++)
                To(Now + 1);
            Require(Ada.Sightings.Any(s => s.SiteId == place), $"Setup: never discovered '{place}'.");
            return this;
        }

        internal Scene To(long until, bool reopen = false)
        {
            while (Now < until)
            {
                log.AddRange(Game.AdvanceAutonomy(new(Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1)).Events);
                if (execution == "host" && Ada is { Waiting: true, Step: { } step })
                {
                    log.Add(Game.RespondAutonomy(new("ada", step.Token, true)
                    {
                        Elapsed = step.ActionId == null ? step.TravelTicks : null
                    }));
                }
                if (Level("food") == 0)
                    Zero++;
                if (!reopen) continue;
                Game.Save();
                Game.Dispose();
                Game = EngineSession.Connect(manifest, slot);
            }
            return this;
        }

        internal string Life(long from) =>
            string.Join(" ", log
                .Where(e => e.Tick >= from && e.Kind is "act" or "arrived")
                .Select(e => e.Kind == "act" ? $"{e.Tick}:{e.Step!.ActionId}" : $"{e.Tick}>{e.SiteId}"));

        public void Dispose() => Game.Dispose();
    }

    private static void ExactUnreachableSceneAndFreeBread(string directory)
    {
        // 1. Exact #660 scene: stew 8 ticks away (dur 10, lunch [305, 315]), bread 20 ticks away (promised for much later).
        // Baseline without lunch leaves immediately at 300 -> 17 ticks at 0. With unreachable lunch, must match 17 ticks.
        foreach (bool withTea in new[] { true, false })
        {
            using var baseline = new Scene(directory, 10, "home= inn=stew barn=bread", "home-inn:8 home-barn:20");
            baseline.See("inn", "eat", "stew").See("barn", "snack", "bread").To(300).SetFood(0);
            if (withTea) baseline.Promise("tea", "snack", 1_000, 1_010);
            baseline.To(330);

            using var s = new Scene(directory, 10, "home= inn=stew barn=bread", "home-inn:8 home-barn:20");
            s.See("inn", "eat", "stew").See("barn", "snack", "bread").To(300).SetFood(0);
            if (withTea) s.Promise("tea", "snack", 1_000, 1_010);
            s.Promise("lunch", "eat", 305, 315);
            s.To(330);

            Require(s.Life(300).StartsWith("308>inn 308:eat") && s.Zero == 17 && s.Kept("lunch") == null &&
                s.Zero == baseline.Zero && s.Life(300) == baseline.Life(300),
                $"withTea={withTea}: expected immediate departure (308>inn 308:eat, Zero=17), got Zero={s.Zero}, baseZero={baseline.Zero}, life={s.Life(300)}.");
        }
    }

    private static void UnexploredNearbyFoodNotBlocked(string directory)
    {
        // 3. Unreachable lunch at inn + promised bread at barn + unexplored nearby shed with crumb 1 tick away:
        // leaves immediately at 300 rather than sitting idle until 306 (walks to known reachable stew at inn).
        using var s = new Scene(directory, 10, "home= shed=crumb inn=stew barn=bread", "home-shed:1 home-inn:8 home-barn:20");
        s.See("inn", "eat", "stew").See("barn", "snack", "bread").To(300).SetFood(0);
        s.Promise("lunch", "eat", 305, 315).Promise("tea", "snack", 1_000, 1_010);
        var ev300 = s.Game.AdvanceAutonomy(new(300, 512, s.Game.ReadAutonomy(new()).Batch + 1));
        var ada300 = s.Ada;
        Require(ada300.Step is { Purpose: "seek", Destination: "inn" },
            $"Expected immediate seek to inn at tick 300 despite unreachable lunch + promised bread, got Step={ada300.Step}, Choice={ada300.Choice}, Events={ev300.Events.Length}.");
        s.To(330);
        Require(s.Zero <= 17 && s.Kept("lunch") == null,
            $"Expected Zero <= 17 and lunch missed, got Zero={s.Zero}, kept={s.Kept("lunch")}, life={s.Life(300)}.");
    }

    private static void ReachabilityBoundarySweep(string directory)
    {
        // 4. Exact arrival boundary on home-inn:8, meal 10, at tick 300 (there = 308, done = 318):
        // [307, 317]: 1 tick too late -> leaves at 300, misses lunch (Zero == 17).
        // [308, 318]: opens right at arrival (308) -> leaves at 300, arrives 308, keeps lunch (Zero == 17).
        // [309, 319]: opens 1 tick after arrival (309) -> reachable wait! Waits at 300, leaves at 301, keeps lunch at 309 (Zero == 18).
        foreach (var (start, expectedKeep, expectedZero, expectedLifePrefix) in new (long, long?, long, string)[]
        {
            (307, null, 17, "308>inn 308:eat"),
            (308, 308L, 17, "308>inn 308:eat"),
            (309, 309L, 18, "309>inn 309:eat")
        })
        {
            using var s = new Scene(directory, 10, "home= inn=stew barn=bread", "home-inn:8 home-barn:20");
            s.See("inn", "eat", "stew").See("barn", "snack", "bread").To(300).SetFood(0);
            s.Promise("tea", "snack", 1_000, 1_010).Promise("lunch", "eat", start, start + 10);
            s.To(330);
            Require(s.Kept("lunch") == expectedKeep && s.Zero == expectedZero && s.Life(300).StartsWith(expectedLifePrefix),
                $"Boundary start={start}: expected kept={expectedKeep}, zero={expectedZero}, prefix='{expectedLifePrefix}', got kept={s.Kept("lunch")}, zero={s.Zero}, life='{s.Life(300)}'.");
        }
    }

    private static Scene CreateTwoTablesScene(string directory) =>
        new Scene(directory, 10, "home= cafe=stew/a inn=stew/b barn=bread", "home-cafe:1 home-inn:8 home-barn:20")
            .See("cafe", "eat", "stew/a")
            .See("inn", "eat", "stew/b")
            .See("barn", "snack", "bread")
            .To(300)
            .SetFood(0)
            .Promise("tea", "snack", 1_000, 1_010)
            .Promise("lunch", "eat", 305, 315, importance: 10);

    private static void TwoTablesHazardAndSafeControl(string directory)
    {
        // 5a. Two tables: stew/a at cafe (1 tick away) is on fire (cannot safely wait for it), stew/b at inn is unreachable for [305, 315].
        // With target: null and tea promised later, must leave home immediately at 300 to seek safe stew/b at inn instead of idle waiting.
        using (var hot = CreateTwoTablesScene(directory))
        {
            hot.Game.ReportHazard(new("fire", "site", 100, "fire", 300, 1_000, 1, "watch", ["cafe"]));
            var ev300 = hot.Game.AdvanceAutonomy(new(300, 512, hot.Game.ReadAutonomy(new()).Batch + 1));
            Require(hot.Ada.Step is { Purpose: "seek", Destination: "inn" },
                $"Two tables with fire at cafe: expected seek to inn at tick 300, got Step={hot.Ada.Step}, Choice={hot.Ada.Choice}, Events={ev300.Events.Length}.");
            hot.To(330);
            Require(hot.Life(300).StartsWith("308>inn 308:eat") && hot.Zero == 17 && hot.Kept("lunch") == null,
                $"Two tables with fire at cafe: expected 308>inn 308:eat and Zero=17, got Zero={hot.Zero}, kept={hot.Kept("lunch")}, life={hot.Life(300)}.");
        }

        // 5b. Control (catches PromiseHelpsSooner bypass M4): stew/a at cafe is SAFE -> PromiseHelpsSooner holds -> waits at home, leaves for cafe, and keeps lunch at 305!
        using (var safe = CreateTwoTablesScene(directory))
        {
            safe.To(330);
            Require(safe.Life(300).StartsWith("305>cafe 305:eat") && safe.Kept("lunch") == 305,
                $"Two safe tables control: expected 305>cafe 305:eat, got kept={safe.Kept("lunch")}, life={safe.Life(300)}.");
        }
    }

    private static void ExecutionAndSaveReopenParity(string directory)
    {
        // 6. Parity across sim, host, plain tick-by-tick save/reopen, and br2 tick-by-tick save/reopen.
        foreach (var (exec, enc, reopen) in new (string, string?, bool)[]
        {
            ("sim", null, false),
            ("host", null, false),
            ("host", null, true),
            ("host", "br2", true)
        })
        {
            using var s = new Scene(directory, 10, "home= inn=stew barn=bread", "home-inn:8 home-barn:20", execution: exec, encoding: enc);
            s.See("inn", "eat", "stew").See("barn", "snack", "bread").To(300).SetFood(0);
            s.Promise("tea", "snack", 1_000, 1_010).Promise("lunch", "eat", 305, 315);
            s.To(330, reopen: reopen);
            Require(s.Life(300).StartsWith("308>inn 308:eat") && s.Zero == 17 && s.Kept("lunch") == null,
                $"Parity {exec}/{enc ?? "plain"}/reopen={reopen}: expected 308>inn 308:eat Zero=17, got Zero={s.Zero}, life={s.Life(300)}.");
        }
    }

    public static void Check(string directory)
    {
        ExactUnreachableSceneAndFreeBread(directory);
        UnexploredNearbyFoodNotBlocked(directory);
        ReachabilityBoundarySweep(directory);
        TwoTablesHazardAndSafeControl(directory);
        ExecutionAndSaveReopenParity(directory);
        Console.WriteLine("PASS: #660 do not wait for an unreachable promised meal (6 scenarios + sim/host/plain/br2 parity).");
    }
}
