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
    private static EngineSession Hungry(string slot, int way, int food = 40, Site[]? more = null, Action<EngineSession>? setup = null)
    {
        var game = World(slot, [new("home", ["yard", "inn", .. (more ?? []).Select(s => s.SiteId)], []), new("yard", ["home"], ["bench", "desk"]), new("inn", ["home"], ["table", "broom"]), .. more ?? []],
            way == 1 ? null : [("home", "inn", way)]);
        setup?.Invoke(game);
        Learn(game, "yard", "bench");
        To(game, 20);
        Learn(game, "inn", "broom");
        To(game, 60);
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
        foreach (int importance in new[] { 37, 100 })
            foreach (int way in new[] { 1, 3, 6, 12 })
                for (int late = 1; late <= 2 * way + 8; late++)
                {
                    using var game = Hungry(Path.Combine(root, $"time-{importance}-{way}-{late}.sim"), way);
                    long now = Now(game);
                    game.SetCommitment(Job(now + late - 1, importance));
                    var log = To(game, now + late + 5 + 2 * way + 10);
                    string all = $"importance {importance}, {way} to the inn, start by {late}: {Text(log)}";
                    Require(Done(game) == now + late - 1, $"On time, {all}");
                    // There, two ticks to eat, back home, and one to the yard.
                    var meals = log.Where(e => e.Kind == "act" && e.SiteId == "inn").ToArray();
                    Require(meals.Length == 1 && meals[0].Tick < now + late == 2 * way + 3 <= late, $"They eat first if there's time, otherwise afterwards, {all}");
                    Require(2 * way + 3 > late || meals[0].Tick == now + way, $"They go to eat at once, {all}");
                }
    }

    private static void NextBest(string root)
    {
        // A snack is worth less, but it's close. Eating at the inn takes 15 ticks until they are at work, the snack takes 4.
        foreach (int late in new[] { 2, 3, 4, 5, 9, 14, 15, 20 })
        {
            using var game = Hungry(Path.Combine(root, $"near-{late}.sim"), 6, more: [new("pantry", ["home"], ["snack", "mop"])]);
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
        // Work is next door every 20 or 21 ticks, takes four and is worth more than any hunger. The inn and back, from work, and the
        // meal must fit into 16 or 17. That's an inn six ticks from home. One farther away costs them a shift, but they don't starve.
        foreach (var (period, window) in new[] { (20, 5), (21, 4) })
            foreach (int way in new[] { 3, 6, 7, 8, 20 })
                foreach (int food in new[] { 0, 40 })
                {
                    using var game = Hungry(Path.Combine(root, $"inn-{period}-{way}-{food}.sim"), way, food);
                    long start = Now(game) + 2;
                    game.SetCommitment(Job(start, 100) with { End = start + window, Period = period });
                    int shifts = 0;
                    for (int day = 0; day < 10; day++)
                    {
                        To(game, start - 1 + period * (day + 1));
                        if (Done(game) == start + period * day) shifts++;
                    }
                    int left = game.ReadBehavior(new(ActorId: "w0")).Levels!.Single(l => l.NeedId == "food").Level;
                    Require(left == 100, $"They eat until they are full, {way} to the inn, period {period}, food {food}: {left}, {shifts} shifts.");
                    Require(way > 6 ? shifts is > 5 and < 10 : shifts == 10, $"They only miss work if it never fits, {way} to the inn, period {period}, food {food}, {shifts} shifts.");
                }
        // There is always a sip of water at home that leaves time. It doesn't keep them from the inn.
        using var thirsty = Hungry(Path.Combine(root, "thirsty.sim"), 20, 0, [new("well", ["home"], ["water", "mop"])], g =>
        {
            g.DefineNeed(new("drink", 100, 1));
            g.DefineAction(new("sip", 1, "crumb", 1, 1, [new("drink", 30)]));
        });
        thirsty.AddNeed(new("w0", "drink", 60));
        thirsty.SetCommitment(Job(Now(thirsty) + 2, 100) with { Period = 20 });
        var log = To(thirsty, Now(thirsty) + 400);
        Require(log.Any(e => e.Step?.ActionId == "sip") && log.Any(e => e.Kind == "act" && e.SiteId == "inn"), $"They drink and they eat: {Text(log)}");
        // They live ten ticks from work and set out when it opens, so they start ten ticks late. A meal that fits only after an early start would never fit.
        using var late = World(Path.Combine(root, "late.sim"), [new("home", ["yard", "inn"], []), new("yard", ["home"], ["bench"]), new("inn", ["home"], ["table", "broom"])], [("home", "yard", 10), ("home", "inn", 22)]);
        Learn(late, "yard", "bench");
        To(late, 40);
        Learn(late, "inn", "broom");
        To(late, 100);
        late.AddNeed(new("w0", "food", 0));
        late.SetCommitment(Job(105, 100) with { End = 121, Period = 60 });
        Require(To(late, 500).Any(e => e.Kind == "act" && e.SiteId == "inn"), "They eat although they always start late.");
    }

    private static void EndsNap(string root)
    {
        // They nap. Eating is worth more than the job that is open, but takes too long for the one that opens soon.
        // Then the open job is next, so it ends the nap. Without the second job they'd go to eat, so the first one is no reason to get up.
        foreach (bool second in new[] { true, false })
        {
            using var game = Hungry(Path.Combine(root, $"nap-{second}.sim"), 12, food: 0, setup: g =>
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
