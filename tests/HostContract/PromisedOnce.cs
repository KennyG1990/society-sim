#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>What somebody has promised to do once, they still do for themselves afterwards (#579).</summary>
internal static class PromisedOnceContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        Afterwards(directory);
        Beforehand(directory);
        EveryDay(directory);
        Agreed(directory);
        OtherThingsStay(directory);
        AsksForHelp(directory);
        Console.WriteLine("PASS: #579 a promise that's over keeps nobody from doing the same for themselves");
    }

    /// <summary>One person, a table with stew and one with bread on request. A meal fills half, and they lose 5 in each tick.</summary>
    private sealed class House : IDisposable
    {
        private readonly HostManifest manifest;
        private readonly string slot;
        internal readonly List<LifeEvent> Log = [];
        /// <summary>How little they had at some time, from this tick on.</summary>
        internal int Least(long from) => levels.Where(l => l.Tick >= from).Min(l => l.Level);
        private readonly List<(long Tick, int Level)> levels = [];
        internal EngineSession Game { get; private set; }
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal int Level => Game.ReadBehavior(new("ada")).Levels!.Single(l => l.NeedId == "food").Level;

        internal House(string directory, int level, int decay = 5, bool bread = false, string? encoding = null)
        {
            slot = Path.Combine(directory, $"house-{Guid.NewGuid():N}.sim");
            manifest = new(1, "house", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("food", 100, decay));
            Game.DefineResource(new("meal", 1_000));
            Game.DefineAction(new("eat", 1, "meal", 1, 1, [new("food", 50)]));
            Game.SupplyTarget(new("stew", "meal", 900, 1));
            Game.SupplyTarget(new("bread", "meal", 900, 1));
            Game.SetupAutonomy(new([new("home", [], bread ? ["bread", "stew"] : ["stew"])]));
            Game.BindActor(new("ada", "ada", "person"));
            Game.AddNeed(new("ada", "food", level));
            Game.EnrollActor(new("ada", "home"));
        }

        internal bool Promise(long start, long end, int period = 0, string? target = "stew", int revision = 1, bool active = true, int cost = 0) =>
            Game.SetCommitment(new("ada", "lunch", "guild", revision, "eat", start, end, 50, target, period) { Active = active, EstimatedCost = cost });

        /// <summary>The ticks in which they begin a meal, up to this one.</summary>
        internal long[] Meals(long until, bool reopen = false)
        {
            while (Now < until)
            {
                Log.AddRange(Game.AdvanceAutonomy(new(Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1)).Events);
                levels.Add((Now, Level));
                if (!reopen) continue;
                Game.Save();
                Game.Dispose();
                Game = EngineSession.Connect(manifest, slot);
            }
            return [.. Log.Where(e => e.Kind == "act").Select(e => e.Tick)];
        }

        public void Dispose() => Game.Dispose();
    }

    // They've had the lunch they promised, or missed it, or it was called off. After that they eat the same as somebody who never promised anything.
    private static void Afterwards(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
            foreach (string what in new[] { "had", "missed", "called off" })
                foreach (string? target in new[] { "stew", null })
                {
                    using var house = new House(directory, what == "missed" ? 100 : 60, encoding: encoding);
                    // There's nothing to eat while the lunch is on.
                    if (what == "missed") house.Game.ReconcileTarget(new("house", "stew", 0, 1, house.Now, "guild", "eaten up"));
                    // Whoever has had it eats again before it's over.
                    long end = what == "had" ? 60 : 9;
                    Require(house.Promise(1, end, target: target), "Setup: lunch.");
                    if (what == "called off") Require(house.Promise(1, end, target: target, revision: 2, active: false), "Setup: no lunch.");
                    house.Meals(10);
                    if (what == "missed") house.Game.ReconcileTarget(new("house", "stew", 900, 2, house.Now, "guild", "cooked"));
                    long[] meals = house.Meals(100, reopen: true);
                    Require(house.Least(14) >= 50, $"{encoding ?? "plain"}, {what}, target {target ?? "any"}: they eat at {string.Join(" ", meals)}, and have {house.Least(14)} left at times.");
                }
    }

    // Until lunch they keep the stew for it, as long as they have something left. Then they don't wait.
    private static void Beforehand(string directory)
    {
        foreach (int level in new[] { 30, 10 })
        {
            using var house = new House(directory, level, decay: 1);
            Require(house.Promise(20, 25), "Setup: lunch.");
            long[] meals = house.Meals(20);
            long[] expected = level == 30 ? [20] : [10, 20];
            Require(meals.SequenceEqual(expected), $"With {level} left they eat at {string.Join(" ", meals)}, not {string.Join(" ", expected)}.");
        }
        // Lunch has begun, but it costs them so much that they put it off. It's still to come.
        using var dear = new House(directory, 30, decay: 1);
        Require(dear.Promise(5, 28, cost: 1_000_000), "Setup: an expensive lunch.");
        Require(dear.Meals(27).Length == 0 && dear.Meals(28) is [28], $"They keep the stew until 28: {string.Join(" ", dear.Meals(28))}.");
        // Other food isn't kept.
        using var both = new House(directory, 30, decay: 1, bread: true);
        Require(both.Promise(20, 25), "Setup: lunch.");
        Require(both.Meals(5) is [0, ..] && both.Log.First(e => e.Kind == "act").Step!.TargetId == "bread", $"They eat the bread at once: {string.Join(" ", both.Meals(5))}.");
    }

    // Lunch comes up again every day. Between two of them they only eat with nothing left, and after the last one whenever they like.
    private static void EveryDay(string directory)
    {
        foreach (string? target in new[] { "stew", null })
        {
            using var house = new House(directory, 100, decay: 4);
            Require(house.Promise(10, 12, period: 40, target: target), "Setup: lunch every day.");
            house.Meals(92);
            Require(house.Promise(10, 12, period: 40, target: target, revision: 2, active: false), "Setup: no more lunch.");
            long[] meals = house.Meals(200);
            // Lunch is at 10, 50 and 90. A meal lasts for 13 ticks, except for the first one, which fills them up.
            long[] kept = [.. meals.Where(m => m < 92)];
            Require(kept.SequenceEqual(new long[] { 10, 36, 50, 64, 78, 90 }), $"While it goes on, they eat at {string.Join(" ", kept)}.");
            Require(house.Least(96) >= 50, $"Afterwards they eat at {string.Join(" ", meals.Where(m => m >= 92))}.");
        }
    }

    // Something people only do by agreement stays that way, also with nothing left.
    private static void Agreed(string directory)
    {
        using var house = new House(directory, 50);
        house.Game.DefineAction(new("feast", 1, "meal", 1, 1, [new("food", 100)]) { AgreementOnly = true });
        house.Game.ReconcileTarget(new("house", "stew", 0, 1, house.Now, "guild", "eaten up"));
        Require(house.Meals(60).Length == 0 && house.Level == 0, "Setup: nothing to eat.");
        house.Game.ReconcileTarget(new("house", "stew", 900, 2, house.Now, "guild", "cooked"));
        house.Meals(80);
        Require(house.Log.All(e => e.Step?.ActionId != "feast"), "Nobody feasts without an agreement.");
    }

    // They have too little, and keep the stew for lunch. So they ask Bob for help. Once lunch is called off they can help themselves.
    private static void AsksForHelp(string directory)
    {
        using var house = new House(directory, 40, decay: 0);
        house.Game.BindActor(new("bob", "bob", "person"));
        house.Game.AddNeed(new("bob", "food", 100));
        house.Game.EnrollActor(new("bob", "home"));
        Require(house.Promise(50, 60), "Setup: lunch.");
        Require(house.Game.SetHelpPolicy(new("ada", 1, 0, 100, "food", 60, 1, "meal", [new("bob", "meal", true)], 0)), "Setup: Ada may ask.");
        house.Meals(3);
        Require(house.Game.ReadHelpIntent(new("ada")) is { Recipient: "bob" }, "Until lunch she asks for help.");
        Require(house.Promise(50, 60, revision: 2, active: false), "Setup: no lunch.");
        Require(house.Game.ReadHelpIntent(new("ada")) == null, "Now she can eat the stew herself.");
    }

    // Whoever has promised nothing, or something else, lives as before.
    private static void OtherThingsStay(string directory)
    {
        using var free = new House(directory, 60, bread: true);
        using var other = new House(directory, 60, bread: true);
        foreach (var house in new[] { free, other })
        {
            house.Game.DefineNeed(new("fame", 100, 0));
            house.Game.AddNeed(new("ada", "fame", 100));
            house.Game.DefineResource(new("wood", 100));
            house.Game.DefineAction(new("chop", 1, "wood", 1, 1, [new("fame", 1)]));
        }
        Require(other.Game.SetCommitment(new("ada", "chop", "guild", 1, "chop", 500, 510, 50)), "Setup: a promise for much later.");
        Require(free.Meals(100).SequenceEqual(other.Meals(100)), "They eat at other times.");
    }
}
