#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>What somebody has promised to do once, they still do for themselves afterwards (#579).</summary>
internal static partial class PromisedOnceContract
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
        JustBefore(directory);
        MeanwhileTheyLive(directory);
        SeveralPlaces(directory);
        TwoPromises(directory);
        ManyTables(directory);
        WhileTheyWait(directory);
        HelpsSooner(directory);
        EatsWhatTheyWaitedFor(directory);
        AnyKindOfLunch(directory);
        NothingInBetween(directory);
        GetsUpForLunch(directory);
        SmallAndBig(directory);
        InFrontOfTheBread(directory);
        TheyStay(directory);
        Agreed(directory);
        OtherThingsStay(directory);
        AsksForHelp(directory);
        CarriesOutChoices(directory);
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

        internal House(string directory, int level, int decay = 5, bool bread = false, string? encoding = null, int duration = 1, bool away = false, int threshold = 75)
        {
            slot = Path.Combine(directory, $"house-{Guid.NewGuid():N}.sim");
            manifest = new(1, "house", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact", CheckpointEncoding = encoding };
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("food", 100, decay));
            Game.DefineResource(new("meal", 1_000));
            Game.DefineAction(new("eat", 1, "meal", 1, duration, [new("food", 50)]));
            Game.SupplyTarget(new("stew", "meal", 900, 1));
            Game.SupplyTarget(new("bread", "meal", 900, 1));
            string[] food = bread ? ["bread", "stew"] : ["stew"];
            Game.SetupAutonomy(new(away ? [new("home", ["hall"], []), new("hall", ["home"], food)] : [new("home", [], food)]));
            Game.BindActor(new("ada", "ada", "person"));
            Game.AddNeed(new("ada", "food", level));
            Game.EnrollActor(new("ada", "home", Threshold: threshold));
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

    // Lunch comes up again every day. With enough stock for both, they eat between lunches instead of going hungry; with one share left, they still keep it for lunch.
    private static void EveryDay(string directory)
    {
        foreach (string? target in new[] { "stew", null })
        {
            using var house = new House(directory, 100, decay: 4);
            Require(house.Promise(10, 12, period: 40, target: target), "Setup: lunch every day.");
            long[] kept = house.Meals(92);
            Require(house.Promise(10, 12, period: 40, target: target, revision: 2, active: false), "Setup: no more lunch.");
            long[] meals = house.Meals(200);
            Require(house.Least(0) > 0 && new[] { 10L, 50L, 90L }.All(kept.Contains),
                $"Abundant daily stock keeps all lunches without starving in between: least={house.Least(0)}, kept={string.Join(" ", kept)}.");
            Require(house.Least(96) >= 50, $"Afterwards they eat at {string.Join(" ", meals.Where(m => m >= 92))}.");

            using var scarce = new House(directory, 60, decay: 2);
            scarce.Game.ReconcileTarget(new("house", "stew", 1, 1, scarce.Now, "guild", "one share"));
            Require(scarce.Promise(10, 12, period: 20, target: target), "Setup: scarce daily lunch.");
            Require(scarce.Meals(9).Length == 0 && scarce.Meals(11).Contains(10),
                $"Scarce lone share stays kept until lunch at 10: {string.Join(" ", scarce.Meals(11))}.");
            scarce.Game.ReconcileTarget(new("house", "stew", 1, 2, scarce.Now, "guild", "next share"));
            Require(scarce.Meals(25).All(m => m <= 12),
                $"Replenished lone share stays kept for the next window while food > 0: {string.Join(" ", scarce.Meals(25))}.");
            Require(scarce.Promise(10, 12, period: 20, target: target, revision: 2, active: false), "Setup: scarce lunch ended.");
            Require(scarce.Meals(28).Contains(25), $"Once revoked, they take the remaining share: {string.Join(" ", scarce.Meals(28))}.");
        }
    }

    // They run out just before lunch. A meal takes longer than that, so whoever began at once would still be eating when lunch begins, and miss it every time.
    private static void JustBefore(string directory)
    {
        foreach (var (duration, start, length, period, keep) in new[] { (2, 9, 2, 12, true), (3, 9, 3, 13, true), (3, 10, 3, 13, true), (3, 10, 4, 13, false), (2, 10, 2, 12, false), (3, 9, 2, 13, false) })
        {
            using var house = new House(directory, 100, duration: duration);
            Require(house.Promise(start, start + length, period), "Setup: lunch.");
            house.Meals(4);
            house.Game.ReportNeedDelta(new("house", "topup", "ada", "food", 100 - house.Level, 4, "guild", "full"));
            Require(house.Meals(8).Length == 0, "Setup: full before dropping to 0 at tick 8.");
            house.Game.ReportNeedDelta(new("house", "empty", "ada", "food", -house.Level, 8, "guild", "empty"));
            long[] meals = house.Meals(start + 10 * period);
            long[] lunches = [.. Enumerable.Range(0, 10).Select(i => (long)start + i * period)];
            // They have nothing left from 8 on. They don't wait if they're done before lunch begins, if there's still time for it afterwards, or if it's over too soon anyway.
            Require(keep ? lunches.All(meals.Contains) && meals[0] == start : meals[0] == 8,
                $"A meal of {duration}, lunch at {start} for {length}, every {period}: they eat at {string.Join(" ", meals)}.");
            Require(house.Least(0) == 0, "Setup: they run out.");
        }
        // One lunch with too little time and one with enough, at the next two ticks. They wait for the second.
        using var two = new House(directory, 40, duration: 3);
        Require(two.Game.SetCommitment(new("ada", "short", "guild", 1, "eat", 9, 11, 50, "stew")) && two.Promise(10, 13), "Setup: two lunches.");
        Require(two.Meals(12)[0] == 10, $"They eat at {string.Join(" ", two.Meals(12))}.");
        // The first lunch is missed, because there's no stew until it's over. That's no reason to miss the next one, two ticks later.
        using var empty = new House(directory, 40, duration: 3);
        empty.Game.ReconcileTarget(new("house", "stew", 0, 1, empty.Now, "guild", "eaten up"));
        Require(empty.Promise(9, 12, period: 5), "Setup: lunch every five ticks.");
        Require(empty.Meals(11).Length == 0, "Setup: they miss it.");
        empty.Game.ReconcileTarget(new("house", "stew", 900, 2, empty.Now, "guild", "cooked"));
        Require(empty.Meals(20)[0] == 14, $"They wait for the next one: {string.Join(" ", empty.Meals(20))}.");
        // They've had lunch early in its window, and run out again before it's over. The next one is a tick away, and there'd be no time for it afterwards.
        using var early = new House(directory, 100, decay: 50, duration: 4, threshold: 50);
        Require(early.Promise(2, 8, period: 6) && early.Meals(9) is [2, 8], $"They eat at {string.Join(" ", early.Meals(9))}.");
        // Two lunches, and there's time for both, one after the other. They don't wait for the second, before the first and not while it's on either.
        foreach (int first in new[] { 8, 9 })
        {
            using var both = new House(directory, 40, duration: 3);
            Require(both.Game.SetCommitment(new("ada", "early", "guild", 1, "eat", first, first + 3, 50, "stew")) && both.Promise(first + 1, first + 6), "Setup: two lunches.");
            Require(both.Meals(20).Take(2).SequenceEqual([first, first + 3L]), $"Lunch at {first}: they eat at {string.Join(" ", both.Meals(20))}.");
        }
        // The table is in the next room. Once empty just before lunch, they go there and wait for it, then keep every recurring lunch.
        using var far = new House(directory, 100, duration: 3, away: true);
        Require(far.Promise(10, 13, 14), "Setup: lunch next door.");
        far.Meals(4);
        far.Game.ReportNeedDelta(new("house", "topup", "ada", "food", 100 - far.Level, 4, "guild", "full"));
        Require(far.Meals(8).Length == 0, "Setup: full before dropping to 0 at tick 8.");
        far.Game.ReportNeedDelta(new("house", "empty", "ada", "food", -far.Level, 8, "guild", "empty"));
        long[] farMeals = far.Meals(10 + 14 * 9);
        Require(farMeals[0] == 10 &&
            Enumerable.Range(0, 10).All(i => farMeals.Contains(10L + 14 * i)),
            $"Next door they keep every recurring lunch: {string.Join(" ", farMeals)}. {string.Join(" ", far.Log.Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}"))}");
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
        // Lunch is in five ticks, and she only waits for it. She needs no help for that.
        using var soon = new House(directory, 0, duration: 10);
        soon.Game.BindActor(new("bob", "bob", "person")); soon.Game.AddNeed(new("bob", "food", 100)); soon.Game.EnrollActor(new("bob", "home"));
        Require(soon.Promise(5, 15) && soon.Game.SetHelpPolicy(new("ada", 1, 0, 100, "food", 60, 1, "meal", [new("bob", "meal", true)], 0)), "Setup: lunch soon.");
        Require(soon.Meals(3).Length == 0 && soon.Game.ReadHelpIntent(new("ada")) == null && soon.Meals(6)[0] == 5, "She waits for lunch without asking for help.");
    }

    // The recipe in docs/decision-packet.md: a one-off commitment to the chosen action itself.
    private static void CarriesOutChoices(string directory)
    {
        using var game = EngineSession.Connect(new(1, "choices", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]) { Judgment = "exact" }, Path.Combine(directory, "choices.sim"));
        foreach (string need in new[] { "food", "fun" }) game.DefineNeed(new(need, 100, need == "food" ? 10 : 15));
        game.DefineResource(new("stew", 1_000)); game.DefineResource(new("ball", 1_000));
        game.DefineAction(new("eat", 1, "stew", 1, 1, [new("food", 50)])); game.DefineAction(new("play", 1, "ball", 1, 1, [new("fun", 30)]));
        game.SupplyTarget(new("pot", "stew", 900, 1)); game.SupplyTarget(new("yard", "ball", 900, 1));
        game.SetupAutonomy(new([new("home", [], ["pot", "yard"])]));
        game.BindActor(new("ada", "ada", "person"));
        game.AddNeed(new("ada", "food", 40)); game.AddNeed(new("ada", "fun", 50));
        game.EnrollActor(new("ada", "home"));
        long Now() => game.ReadAutonomy(new()).Tick;
        List<LifeEvent> To(long until)
        {
            var log = new List<LifeEvent>();
            while (Now() < until) log.AddRange(game.AdvanceAutonomy(new(Now() + 1, 512, game.ReadAutonomy(new()).Batch + 1)).Events);
            return [.. log.Where(e => e.Kind == "act")];
        }
        DecisionPacket Menu() => game.PrepareDecision(new("ada", Now()));
        bool Offers(string action) => Menu().LegalMoves.Any(m => m.ActionId == action);
        To(1);
        // More choices than an actor can hold commitments. Often they'd rather eat, but they play, because that was chosen.
        int rather = 0;
        for (int i = 0; i < 40; i++)
        {
            var menu = Menu();
            if (menu.LegalMoves[0].ActionId == "eat") rather++;
            if (menu.LegalMoves.FirstOrDefault(m => m.ActionId == "play") is not { } play) throw new Exception($"Choice {i}: playing isn't on the menu.");
            var receipt = game.ResolveDecision(new(menu.PacketId, $"{{\"choice\":{play.Choice}}}"));
            Require(receipt.Status == "accepted" && receipt.Selected!.ActionId == "play", "Setup: they choose to play.");
            Require(game.SetCommitment(new("ada", menu.PacketId, "host", 1, play.ActionId, Now(), Now() + 5, 100, play.TargetId)), $"Choice {i}: a commitment.");
            Require(!Offers("play") && Offers("eat"), $"Choice {i}: it's kept until they've done it.");
            Require(To(Now() + 1) is [{ Step.ActionId: "play" }], $"Choice {i}: they do it at once.");
            To(Now() + 1);
        }
        Require(rather > 5, $"Setup: they'd rather eat {rather} times.");
        // Without a choice they do what their needs say. One that's taken back is on the menu again, and so is one that's too late.
        To(Now() + 20);
        Require(Offers("play"), "Setup: they could play.");
        Require(game.SetCommitment(new("ada", "later", "host", 1, "play", Now() + 50, Now() + 55, 100, "yard")) && !Offers("play"), "Setup: they'll play later.");
        Require(game.SetCommitment(new("ada", "later", "host", 2, "play", Now() + 50, Now() + 55, 100, "yard") { Active = false }) && Offers("play"), "Taken back.");
        game.ReconcileTarget(new("choices", "yard", 0, 1, Now(), "host", "rain"));
        To(Now() + 1);
        Require(game.SetCommitment(new("ada", "rain", "host", 1, "play", Now(), Now() + 5, 100, "yard")), "Setup: it rains.");
        To(Now() + 5);
        game.ReconcileTarget(new("choices", "yard", 900, 2, Now(), "host", "sun"));
        To(Now() + 2);
        Require(Offers("play") || To(Now() + 1).Any(e => e.Step!.ActionId == "play"), "Too late, so they can choose it again.");
        // With nothing left of a need, the menu offers what helps it, also if it's kept for later. Then they do it by themselves.
        Require(game.SetCommitment(new("ada", "dinner", "host", 1, "eat", Now() + 50, Now() + 55, 100, "pot")), "Setup: dinner.");
        int Food() => game.ReadBehavior(new("ada")).Levels!.Single(l => l.NeedId == "food").Level;
        bool eats = false;
        while (!eats && Food() > 0)
        {
            eats = To(Now() + 1).Any(e => e.Step!.ActionId == "eat");
            Require(Food() > 0 ? !eats && !Offers("eat") : Offers("eat"), $"With {Food()} left.");
        }
        Require(eats || To(Now() + 1).Any(e => e.Step!.ActionId == "eat"), "They eat now.");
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
