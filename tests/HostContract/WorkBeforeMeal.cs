#nullable enable
using System;
using System.IO;
using System.Linq;
using SocietySim.Hosting;
using static ExploreInTimeContract;

/// <summary>
/// Someone who goes to eat at a place they know comes back in time for a commitment that is worth more (#427).
/// </summary>
internal static class WorkBeforeMealContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    /// <summary>The bench is next door, the inn some ticks away. They know both, are at home and get hungry now.</summary>
    private static EngineSession Hungry(string slot, int way, int food = 40, Site[]? more = null, Action<EngineSession>? setup = null, int decay = 0)
    {
        var game = World(slot, [new("home", ["yard", "inn", .. (more ?? []).Select(s => s.SiteId)], []), new("yard", ["home"], ["bench", "desk"]), new("inn", ["home"], ["table", "broom"]), .. more ?? []],
            way == 1 ? null : [("home", "inn", way)], decay: decay);
        setup?.Invoke(game);
        Learn(game, "yard", "bench");
        To(game, 20);
        Learn(game, "inn", "broom");
        To(game, 80);
        foreach (var site in more ?? [])
        {
            Learn(game, site.SiteId, site.Targets.Last());
            To(game, Now(game) + 40);
        }
        Require(Who(game) is { Place: "home", Step: null } mind && mind.Sightings.Length == 3 + (more?.Length ?? 0), "Setup: at home, and they know every place.");
        game.AddNeed(new("w0", "food", food));
        return game;
    }

    private static void OnTime(string root)
    {
        // Bored people have nothing left of another need that nothing here helps. That makes no difference.
        foreach (var (importance, bored) in new[] { (37, false), (100, false), (100, true) })
            foreach (int way in new[] { 1, 3, 6, 12 })
                for (int late = 1; late <= 2 * way + 8; late++)
                {
                    using var game = Hungry(Path.Combine(root, $"time-{importance}-{bored}-{way}-{late}.sim"), way);
                    if (bored) game.AddNeed(new("w0", "fun", 0));
                    long now = Now(game);
                    game.SetCommitment(Job(now + late - 1, importance));
                    var log = To(game, now + late + 5 + 2 * way + 10);
                    string all = $"importance {importance}, bored {bored}, {way} to the inn, start by {late}: {Text(log)}";
                    Require(Done(game) == now + late - 1, $"On time, {all}");
                    // There, two ticks to eat, back home, and one to the yard.
                    var meals = log.Where(e => e.Kind == "act" && e.SiteId == "inn").ToArray();
                    Require(meals.Length == 1 && meals[0].Tick < now + late == 2 * way + 3 <= late, $"They eat first if there's time, otherwise afterwards, {all}");
                    Require(2 * way + 3 > late || meals[0].Tick == now + way, $"They go to eat at once, {all}");
                }
    }

    private static void NextBest(string root)
    {
        // There is also a ball in the pantry, for a need they don't have. A snack is worth less, but it's close. Eating at the inn takes 15 ticks until they are at work, the snack takes 4.
        foreach (int late in new[] { 2, 3, 4, 5, 9, 14, 15, 20 })
        {
            using var game = Hungry(Path.Combine(root, $"near-{late}.sim"), 6, more: [new("pantry", ["home"], ["ball", "snack", "mop"])]);
            long now = Now(game);
            game.SetCommitment(Job(now + late - 1, 100));
            var log = To(game, now + late + 5);
            Require(log.First(e => e.Kind == "act").SiteId == (late < 4 ? "yard" : late < 15 ? "pantry" : "inn"), $"Start by {late}: {Text(log)}");
            Require(Done(game) == now + late - 1, $"On time, start by {late}: {Text(log)}");
        }
        // Both at the same place, three ticks away. A meal takes two ticks, a snack one.
        foreach (int late in new[] { 7, 8, 9 })
        {
            using var game = Hungry(Path.Combine(root, $"short-{late}.sim"), 20, more: [new("hall", ["home"], ["buffet", "snack", "mop"])],
                setup: g => Require(g.ReviseHabitat(new(3, "connect", "home", "hall", 3)) && g.ReviseHabitat(new(4, "connect", "hall", "home", 3)), "Setup: the way to the hall."));
            long now = Now(game);
            game.SetCommitment(Job(now + late - 1, 100));
            var log = To(game, now + late + 5);
            var first = log.First(e => e.Kind == "act");
            Require(first.Step!.ActionId == (late == 7 ? "work" : late == 8 ? "nibble" : "eat"), $"Start by {late}: {Text(log)}");
            Require(Done(game) == now + late - 1, $"On time, start by {late}: {Text(log)}");
        }
    }

    private static void NeedFirst(string root)
    {
        // Worth less than the hunger, or not possible: they eat as if there were no job.
        foreach (int way in new[] { 1, 6 })
            foreach (int late in new[] { 2, 5, 14 })
            {
                string? without = null;
                foreach (var (importance, action) in new[] { (1, ""), (35, "work"), (100, "haul") })
                {
                    using var game = Hungry(Path.Combine(root, $"need-{way}-{late}-{action}.sim"), way);
                    long now = Now(game);
                    game.SetCommitment(action == "" ? Job(now + 10_000, 1) : Job(now + late - 1, importance, action: action));
                    string log = Text(To(game, now + way + 1));
                    without ??= log;
                    Require(log == without && log.Contains("act@inn"), $"{action} {importance}, {way} to the inn, start by {late}:\n{log}\n{without}");
                }
            }
    }

    private static void FoodFirst(string root)
    {
        // Digging takes 50 food and they have 40. So they have to eat first, even if they may be late.
        for (int late = 1; late <= 20; late++)
        {
            using var game = Hungry(Path.Combine(root, $"dig-{late}.sim"), 6, setup: g => g.DefineAction(new("dig", 1, "shift", 1, 4, [new("pay", 1), new("food", -50)])));
            long now = Now(game);
            game.SetCommitment(Job(now + late - 1, 100, action: "dig"));
            var log = To(game, now + 40);
            Require(log.First(e => e.Kind == "act") is { SiteId: "inn" } meal && meal.Tick == now + 6, $"They eat first, start by {late}: {Text(log)}");
            Require(Done(game) == (late < 15 ? null : now + late - 1), $"Start by {late}: {Text(log)}");
        }
    }

    private static void NeverStuck(string root)
    {
        // Work is next door every 20 ticks, takes four and is worth more than any hunger. The meal takes two. An inn more than seven ticks
        // from work never fits in between. They wait as long as they have anything left, and go once they have nothing.
        foreach (int way in new[] { 3, 6, 7, 8, 20 })
            foreach (var (food, decay) in new[] { (0, 0), (1, 0), (40, 0), (40, 1) })
            {
                using var game = Hungry(Path.Combine(root, $"inn-{way}-{food}-{decay}.sim"), way, food, decay: decay);
                long now = Now(game);
                game.SetCommitment(Job(now + 2, 100) with { Period = 20 });
                var log = To(game, now + 200);
                long? meal = log.FirstOrDefault(e => e.Kind == "act" && e.SiteId == "inn")?.Tick - now;
                string all = $"{way} to the inn, food {food}, decay {decay}: {Text(log)}";
                Require(food > 0 || meal == way, $"Someone starving goes at once, {all}");
                Require(food == 0 || way > 6 || meal == 8 + way, $"They eat after work if it fits, {all}");
                Require(food == 0 || way <= 6 || (decay == 0 ? meal == null : meal is > 40 and < 140), $"If it never fits, they wait until they have nothing left, {all}");
            }
        // There is water close by that leaves time. It's worth less, so someone starving still goes to the inn at once.
        // Eating and drinking together are worth less than the job, or it wouldn't hold them back at all.
        using var thirsty = Hungry(Path.Combine(root, "thirsty.sim"), 20, 0, [new("well", ["home"], ["water", "mop"])], g =>
        {
            g.DefineNeed(new("drink", 100, 0));
            g.DefineAction(new("sip", 1, "crumb", 1, 1, [new("drink", 10)]));
        });
        thirsty.AddNeed(new("w0", "drink", 60));
        thirsty.SetCommitment(Job(Now(thirsty) + 4, 100) with { Period = 20 });
        var life = To(thirsty, Now(thirsty) + 400);
        Require(life.First(e => e.Kind == "act").SiteId == "inn" && life.Any(e => e.Step?.ActionId == "sip"), $"They eat, then they drink: {Text(life)}");
    }

    private static void EndsNap(string root)
    {
        // They nap. Eating is worth more than the job that is open, but takes too long for the one that opens soon.
        // Then the open job is next, so it ends the nap. Without the second job they'd go to eat, so the first one is no reason to get up.
        foreach (bool second in new[] { true, false })
        {
            using var game = Hungry(Path.Combine(root, $"nap-{second}.sim"), 12, food: 5, setup: g =>
            {
                g.DefineNeed(new("rest", 100, 0));
                g.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 60, [new("rest", 1)], Importance: 50));
            });
            game.AddNeed(new("w0", "rest", 0));
            while (game.SustainedActivityStatus(new("w0")).Active.Length == 0 && Now(game) < 200) To(game, Now(game) + 1);
            long now = Now(game) - 1;
            Require(game.SustainedActivityStatus(new("w0")).Active.Length == 1, "Setup: they nap.");
            var nap = game.SustainedActivityStatus(new("w0")).Active.Single();
            game.ReportSustainedActivity(new("explore", "in", "w0", nap.OccurrenceId, "nap", "entered", now + 1));
            game.SetCommitment(Job(now + 2, 50) with { End = now + 30 });
            if (second) game.SetCommitment(Job(now + 20, 100, "desk", "later"));
            To(game, now + 3);
            var report = game.ReportSustainedActivity(new("explore", "on", "w0", nap.OccurrenceId, "nap", "occupied", now + 3, Elapsed: 2));
            Require((report.Decision, report.Reason) == (second ? ("endEarly", "obligation") : ("continue", "continuing")), $"Second job {second}: {report.Decision} {report.Reason}");
            if (!second) continue;
            game.ReportSustainedActivity(new("explore", "out", "w0", nap.OccurrenceId, "nap", "released", now + 3, Elapsed: 2));
            var log = To(game, now + 9);
            Require(Done(game) == now + 2, $"They do the open job: {Text(log)}");
        }
    }

    private static void SamePace(string root) => AtAnyPace(root, (slot, format) =>
    {
        var game = World(slot, [new("home", ["yard", "inn", "pantry"], []), new("yard", ["home"], ["bench"]), new("inn", ["home"], ["table", "broom"]), new("pantry", ["home"], ["snack", "mop"])],
            [("home", "inn", 6), ("home", "pantry", 2)], format, 5);
        game.DefineAction(new("toil", 1, "shift", 1, 4, [new("pay", 1), new("food", -30)]));
        for (int i = 0; i < 5; i++)
        {
            Learn(game, "yard", "bench", $"w{i}");
            Learn(game, "inn", "broom", $"w{i}");
            Learn(game, "pantry", "mop", $"w{i}");
            game.AddNeed(new($"w{i}", "food", 5 + 12 * i));
            game.SetCommitment(new($"w{i}", "job", "guild", 1, "toil", 60 + 3 * i, 66 + 4 * i, 30 + 15 * i, "bench", 16));
        }
        return game;
    }, e => e.Kind == "act" && e.SiteId == "pantry" && e.Step?.ActionId == "nibble");

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("on time", OnTime), ("next best", NextBest), ("need first", NeedFirst), ("food first", FoodFirst), ("never stuck", NeverStuck), ("ends nap", EndsNap), ("same at any pace", SamePace)
    ];

    public static void Check(string directory)
    {
        System.Threading.Tasks.Parallel.ForEach(Sections, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, section =>
        {
            string root = Path.Combine(directory, "meal-" + section.Name.Replace(' ', '-'));
            Directory.CreateDirectory(root);
            section.Run(root);
        });
        Console.WriteLine("PASS: WorkBeforeMeal (#427)");
    }
}
