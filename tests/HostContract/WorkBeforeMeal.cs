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
        foreach (var (importance, bored) in new[] { (27, false), (100, false), (100, true) })
            foreach (int way in new[] { 1, 3, 6, 12 })
                for (int late = 1; late <= 2 * way + 8; late++)
                {
                    using var game = Hungry(Path.Combine(root, $"time-{importance}-{bored}-{way}-{late}.sim"), way);
                    // They have all the pay they need, so work helps nothing either.
                    if (bored) { game.AddNeed(new("w0", "fun", 0)); game.ReportNeedDelta(new("explore", "rich", "w0", "pay", 20, Now(game), "host", "rich")); }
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

    private static void SameWorth(string root)
    {
        // Two places to eat, both 6 ticks away and worth the same. From one of them it's one tick to the yard, from the other one 7.
        foreach (string near in new[] { "cafe", "tavern" })
        {
            string[] both = ["cafe", "tavern"];
            using var game = World(Path.Combine(root, $"same-{near}.sim"), [new("home", ["yard", .. both], []), new("yard", ["home"], ["bench"]), new("cafe", near == "cafe" ? ["home", "yard"] : ["home"], ["table", "broom"]), new("tavern", near == "tavern" ? ["home", "yard"] : ["home"], ["buffet", "mop"])],
                [("home", "cafe", 6), ("home", "tavern", 6)]);
            foreach (var (site, target) in new[] { ("yard", "bench"), ("cafe", "broom"), ("tavern", "mop") })
            {
                Learn(game, site, target);
                To(game, Now(game) + 40);
            }
            Require(Who(game) is { Place: "home", Step: null, Sightings.Length: 4 }, "Setup: at home, and they know every place.");
            game.AddNeed(new("w0", "food", 40));
            long now = Now(game);
            game.SetCommitment(Job(now + 10, 100));
            var log = To(game, now + 15);
            Require(log.First(e => e.Kind == "act").SiteId == near && Done(game) == now + 10, $"They eat in the {near} and are on time: {Text(log)}");
        }
    }

    private static void NeedFirst(string root)
    {
        // Worth less than the hunger, or not possible: they eat as if there were no job.
        foreach (int way in new[] { 1, 6 })
            foreach (int late in new[] { 2, 5, 14 })
            {
                string? without = null;
                foreach (var (importance, action) in new[] { (1, ""), (26, "work"), (100, "haul") })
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
            var log = To(game, now + 14);
            Require(Done(game) == now + 2, $"They do the open job: {Text(log)}");
        }
    }

    private static void StaysInBed(string root)
    {
        // A job at the mill is open, 10 ticks away. If they couldn't be back for the better one, they don't get up for it.
        foreach (bool better in new[] { true, false })
        {
            using var game = Hungry(Path.Combine(root, $"mill-{better}.sim"), 12, food: 100, more: [new("mill", ["home"], ["loom"])], setup: g =>
            {
                Road(g, 3, "home", "mill", 10);
                Road(g, 4, "mill", "home", 10);
                g.DefineNeed(new("rest", 100, 0));
                g.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 60, [new("rest", 1)], Importance: 50));
            });
            game.AddNeed(new("w0", "rest", 0));
            while (game.SustainedActivityStatus(new("w0")).Active.Length == 0 && Now(game) < 300) To(game, Now(game) + 1);
            long now = Now(game) - 1;
            var nap = game.SustainedActivityStatus(new("w0")).Active.Single();
            game.ReportSustainedActivity(new("explore", "in", "w0", nap.OccurrenceId, "nap", "entered", now + 1));
            game.SetCommitment(Job(now + 2, 50, "loom") with { End = now + 60 });
            if (better) game.SetCommitment(Job(now + 12, 100, "desk", "better"));
            To(game, now + 3);
            var report = game.ReportSustainedActivity(new("explore", "on", "w0", nap.OccurrenceId, "nap", "occupied", now + 3, Elapsed: 2));
            Require((report.Decision, report.Reason) == (better ? ("continue", "continuing") : ("endEarly", "obligation")), $"Better job {better}: {report.Decision} {report.Reason}");
        }
        // They nap. A job is open, but they don't know where. When nothing they know of helps, they get up to look around. While a meal waits for a later job, there's no reason to.
        foreach (bool hungry in new[] { true, false })
        {
            using var game = Hungry(Path.Combine(root, $"bed-{hungry}.sim"), 12, food: hungry ? 5 : 100, setup: g =>
            {
                Attic(g);
                g.ReportNeedDelta(new("explore", "rich", "w0", "pay", 20, 0, "host", "rich"));
                g.SupplyTarget(new("loom", "shift", 100, 1));
                g.DefineNeed(new("rest", 100, 0));
                g.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 60, [new("rest", 1)], Importance: 50));
            });
            game.AddNeed(new("w0", "fun", 100));
            game.AddNeed(new("w0", "rest", 0));
            while (game.SustainedActivityStatus(new("w0")).Active.Length == 0 && Now(game) < 200) To(game, Now(game) + 1);
            long now = Now(game) - 1;
            var nap = game.SustainedActivityStatus(new("w0")).Active.Single();
            Require(Who(game).Sightings.Length == 3, "Setup: they haven't seen the attic.");
            game.ReportSustainedActivity(new("explore", "in", "w0", nap.OccurrenceId, "nap", "entered", now + 1));
            if (!hungry) game.ReportNeedDelta(new("explore", "bored", "w0", "fun", -95, now + 1, "host", "bored"));
            game.SetCommitment(Job(now + 2, 50, "loom") with { End = now + 30 });
            game.SetCommitment(Job(now + 5, 100, "desk", "later"));
            To(game, now + 3);
            var report = game.ReportSustainedActivity(new("explore", "on", "w0", nap.OccurrenceId, "nap", "occupied", now + 3, Elapsed: 2));
            Require((report.Decision, report.Reason) == (hungry ? ("continue", "continuing") : ("endEarly", "obligation")), $"Hungry {hungry}: {report.Decision} {report.Reason}");
        }
    }

    /// <summary>A door at home to a place they haven't seen.</summary>
    private static void Attic(EngineSession game)
    {
        Require(game.ReviseHabitat(new(3, "add", "attic")), "Setup: an attic.");
        Road(game, 4, "home", "attic", 1);
        Road(game, 5, "attic", "home", 1);
    }

    private static void Road(EngineSession game, int revision, string from, string to, int ticks) =>
        Require(game.ReviseHabitat(new(revision, "connect", from, to, ticks)), $"Setup: from {from} to {to}.");

    /// <summary>They know every place, are at home and get hungry now. Roads are one way, one tick if nothing else is said.</summary>
    private static EngineSession OneWay(string slot, Site[] sites, (string From, string To, int Ticks)[] roads, string[] seen)
    {
        var game = World(slot, sites);
        for (int i = 0; i < roads.Length; i++) Road(game, i + 1, roads[i].From, roads[i].To, roads[i].Ticks);
        foreach (string target in seen)
        {
            Learn(game, sites.Single(s => s.Targets.Contains(target)).SiteId, target);
            To(game, Now(game) + 60);
        }
        Require(Who(game) is { Place: "home", Step: null } mind && mind.Sightings.Length == sites.Length, "Setup: at home, and they know every place.");
        game.AddNeed(new("w0", "food", 40));
        return game;
    }

    private static void OneWayRoads(string root)
    {
        for (int late = 8; late <= 20; late++)
        {
            // Dinner is at home. It takes 10 ticks to work and only one back. They may start one tick after it opens.
            using var uphill = OneWay(Path.Combine(root, $"uphill-{late}.sim"), [new("home", ["yard"], ["table"]), new("yard", ["home"], ["bench"])], [("home", "yard", 10)], ["bench"]);
            long now = Now(uphill);
            uphill.SetCommitment(Job(now + late, 100));
            var log = To(uphill, now + late + 10);
            Require(late < 9 || Done(uphill) == now + late, $"On time, 10 ticks to work, it opens in {late}: {Text(log)}");
            Require(late is < 9 or > 10 || log.First(e => e.Kind == "act").SiteId == "yard", $"No time to eat first, it opens in {late}: {Text(log)}");
            Require(late < 11 || log.First(e => e.Kind == "act") is { SiteId: "home" } meal && meal.Tick == now, $"Time to eat first, it opens in {late}: {Text(log)}");
        }
        for (int late = 2; late <= 6; late++)
        {
            // The inn is on the way to work. There is no road back from there.
            using var along = OneWay(Path.Combine(root, $"along-{late}.sim"), [new("home", ["inn", "yard"], []), new("inn", ["yard"], ["table", "broom"]), new("yard", ["home"], ["bench"])], [], ["bench", "broom"]);
            long now = Now(along);
            along.SetCommitment(Job(now + late, 100));
            var log = To(along, now + late + 5);
            Require(Done(along) == now + late, $"On time, the inn is on the way, it opens in {late}: {Text(log)}");
            Require(log.First(e => e.Kind == "act").SiteId == (late < 3 ? "yard" : "inn"), $"They eat on the way if there's time, it opens in {late}: {Text(log)}");
        }
        foreach (int late in new[] { 5, 10, 21, 22, 23, 30 })
        {
            // The inn is next to home and to work, but it takes 20 ticks to get home from there.
            using var trap = OneWay(Path.Combine(root, $"trap-{late}.sim"), [new("home", ["inn", "yard"], []), new("inn", ["home"], ["table", "broom"]), new("yard", ["home", "inn"], ["bench"])], [("inn", "home", 20)], ["bench", "broom"]);
            long now = Now(trap);
            trap.SetCommitment(Job(now + late, 100));
            var log = To(trap, now + late + 5);
            Require(Done(trap) == now + late, $"On time, 20 ticks back from the inn, it opens in {late}: {Text(log)}");
            Require(log.First(e => e.Kind == "act").SiteId == (late < 23 ? "yard" : "inn"), $"They only eat if they can be back, it opens in {late}: {Text(log)}");
        }
    }

    private static void TwoJobs(string root)
    {
        // The snack leaves time for the better job, but not for the smaller one, which is worth more than the snack and less than a meal.
        foreach (int small in new[] { 10, 20 })
        {
            using var game = Hungry(Path.Combine(root, $"small-{small}.sim"), 6, more: [new("pantry", ["home"], ["ball", "snack", "mop"])],
                setup: g => { Road(g, 3, "home", "pantry", 2); Road(g, 4, "pantry", "home", 2); });
            long now = Now(game);
            game.SetCommitment(Job(now + 4, small, id: "small") with { End = now + 8 });
            game.SetCommitment(Job(now + 8, 100, "desk", "large"));
            var log = To(game, now + 13);
            Require(Done(game, "large") == now + 8, $"The better job, small one {small}: {Text(log)}");
            Require(Done(game, "small") == (small == 10 ? null : now + 4), $"The small job {small}: {Text(log)}");
            Require(log.Any(e => e.SiteId == "pantry") == (small == 10), $"The snack, small job {small}: {Text(log)}");
        }
        // The inn is close to the mill and far from the yard. They'd have to leave for the mill sooner, but the job in the yard is worth more.
        using var apart = OneWay(Path.Combine(root, "apart.sim"), [new("home", ["yard", "inn", "mill"], []), new("yard", ["home"], ["bench"]), new("inn", ["home", "mill"], ["table", "broom"]), new("mill", ["home", "inn"], ["loom"])],
            [("home", "inn", 3), ("inn", "home", 3), ("home", "mill", 5), ("mill", "home", 5)], ["bench", "broom", "loom"]);
        long then = Now(apart);
        apart.SetCommitment(Job(then + 7, 90, "loom", "mill"));
        apart.SetCommitment(Job(then + 7, 100));
        var day = To(apart, then + 12);
        Require(Done(apart) == then + 7, $"The better job, although the other one is farther: {Text(day)}");
    }

    private static void OpenJob(string root)
    {
        // Eating doesn't fit before the later job. A job at the mill is open. If it's worth less than the later one, it has to fit in as well.
        foreach (var (late, way, importance, first) in new[] { (20, 12, 50, "yard"), (30, 12, 50, "mill"), (20, 2, 50, "mill"), (20, 12, 100, "mill") })
        {
            using var game = Hungry(Path.Combine(root, $"open-{late}-{way}-{importance}.sim"), 30, food: 5, more: [new("mill", ["home"], ["loom"])],
                setup: g => { Road(g, 3, "home", "mill", way); Road(g, 4, "mill", "home", way); });
            long now = Now(game);
            game.SetCommitment(Job(now, importance, "loom", "open") with { End = now + 60 });
            game.SetCommitment(Job(now + late, importance == 100 ? 60 : 100));
            var log = To(game, now + late + 40);
            Require(log.First(e => e.Kind == "act").SiteId == first, $"First to the {first}, job in {late}, mill {way} away, worth {importance}: {Text(log)}");
            Require(importance == 100 || Done(game) == now + late, $"On time, job in {late}, mill {way} away: {Text(log)}");
        }
    }

    private static void Waits(string root)
    {
        // Eating doesn't fit before the job. They know where to eat, so there is nothing to look for in places they haven't seen.
        foreach (bool job in new[] { true, false })
        {
            using var game = Hungry(Path.Combine(root, $"wait-{job}.sim"), 12, setup: Attic);
            long now = Now(game);
            if (job) game.SetCommitment(Job(now + 2, 100));
            var log = To(game, job ? now + 1 : now + 20);
            Require(job ? log.All(e => e.Kind == "idle") : log.Any(e => e.Step?.Destination == "inn"), $"Job {job}: {Text(log)}");
        }
    }

    /// <summary>At home with a kit, an order, a goal or a tired body. The thing to do for it is at the mill, 12 ticks away, or lasts 30 ticks at home.</summary>
    private static EngineSession Office(string slot, string pull, int food, int yard = 1, int inn = 12, int tired = 50, bool shortcut = false, int decay = 0, bool nap = false)
    {
        var game = EngineSession.Connect(Manifest() with { Enable = ["identity", "behavior", "deliberation"] }, slot);
        foreach (string need in new[] { "pay", "food", "joy", "rest" }) game.DefineNeed(new(need, 100, need == "food" ? decay : 0));
        foreach (string resource in new[] { "shift", "bread", "wood" }) game.DefineResource(new(resource, 1_000));
        game.DefineAction(new("work", 1, "shift", 1, 4, [new("pay", 1)]));
        game.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 60)]));
        game.DefineAction(new("carve", 1, "wood", 1, 1, [new("joy", 20)]));
        foreach (var (target, resource) in new[] { ("bench", "shift"), ("broom", "shift"), ("loom", "shift"), ("table", "bread"), ("log", "wood") })
            game.SupplyTarget(new(target, resource, 900, 1));
        game.SetupAutonomy(new([new("home", ["yard", "inn", "mill"], []), new("yard", ["home"], ["bench"]), new("inn", ["home"], ["table", "broom"]), new("mill", ["home"], ["loom", "log"])], Execution: "mixed", Retention: 1_000));
        if (pull == "nap" || nap) game.DefineSustainedActivity(new("nap", 1, "home", 1, nap ? 1 : 30, 40, [new("rest", 1)], Importance: 40));
        string session = game.ReadExecution(new()).SessionId;
        int revision = 0;
        foreach (var (far, ticks) in new[] { ("inn", inn), ("mill", 12), ("yard", yard) })
        {
            if (ticks == 1) continue;
            Road(game, ++revision, "home", far, ticks);
            Road(game, ++revision, far, "home", ticks);
        }
        if (shortcut) Road(game, ++revision, "mill", "yard", 1);
        game.BindActor(new("w0", "w0", "person", Tags: ["craft"]));
        game.BindActor(new("house", "house", "institution"));
        foreach (string need in new[] { "pay", "joy", "rest" }) game.AddNeed(new("w0", need, need == "joy" ? 80 : 100));
        game.EnrollActor(new("w0", "home"));
        foreach (var (site, target) in new[] { ("yard", "bench"), ("inn", "broom"), ("mill", "loom") })
        {
            Learn(game, site, target);
            Run(game, session, Now(game) + 40);
        }
        Require(Who(game) is { Place: "home", Step: null } mind && mind.Sightings.Length == 4, "Setup: at home, and they know every place.");
        game.AddNeed(new("w0", "food", food));
        if (nap || pull is "order" or "ticket" or "kit")
            Require(game.SetExecutor(new(session, "w0", "host", 1, game.ReadAutonomy(new()).Batch, Who(game).Turns)), "Setup: the host runs them.");
        Give(game, pull);
        if (pull == "nap" || nap) game.ReportNeedDelta(new("explore", "tired", "w0", "rest", -tired, Now(game), "host", "tired"));
        return game;
    }

    private static void Give(EngineSession game, string pull, int importance = 60)
    {
        string session = game.ReadExecution(new()).SessionId;
        long now = Now(game);
        if (pull is "order" or "ticket" or "kit")
        {
            game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            game.ReportFacility(new("w0", "mill", "guild", 1, now, true, true, []));
        }
        if (pull == "order") game.OpenOrder(new("coat-order", "w0", "coat", 1, "torn", "mending", 1, "whole", "mill", "guild", now + 200, Importance: 60));
        if (pull == "ticket") Require(game.PostShortageOrder(new("ticket", "coat-order", "coat", 1, "torn", "mending", 1, "whole", "mill", "guild", now + 200, Importance: 60)), "Setup: a ticket.");
        if (pull == "kit") Require(game.BorrowAsset(new("kit", "tool", "house", "house", "w0", "guild", "lent", now, "home", "good", now + 1, [new("mill")], ["house"], Importance: importance, SessionId: session, Revision: 1)), "Setup: a kit.");
        if (pull == "goal") Require(game.SetAmbition(new("w0", "joy", 1, now + 100, Depth: 3) { Rivals = [new("rest", now + 100)] }), "Setup: a goal.");
    }

    private static void Run(EngineSession game, string session, long tick)
    {
        while (Now(game) < tick) game.AdvanceAutonomy(new(tick, 512, game.ReadAutonomy(new()).Batch + 1) { SessionId = session });
    }

    private static void OtherThings(string root)
    {
        // Each of these is worth less than eating and takes too long before the job. Only a goal checks that itself. While eating waits, the others still have to be worth more than eating.
        foreach (string pull in new[] { "order", "ticket", "kit", "goal", "nap" })
            foreach (bool hungry in new[] { true, false })
            {
                using var game = Office(Path.Combine(root, $"{pull}-{hungry}.sim"), pull, hungry ? 5 : 100);
                long now = Now(game);
                game.SetCommitment(Job(now + 6, 100));
                Run(game, game.ReadExecution(new()).SessionId, now + 3);
                var mind = Who(game);
                bool starts = mind.Step != null || mind.Choice?.Reason == "sustainedStart";
                Require(starts == (!hungry && pull != "goal"), $"{pull}, hungry {hungry}: {mind.Choice?.Reason} {mind.Step?.Purpose} {mind.Step?.Destination}");
                if (pull == "ticket") Require(game.ShortageStatus(new("ticket")).Tickets.Single().Claimant == null == hungry, $"Hungry {hungry}: they leave the ticket to others while eating waits.");
                if (starts) continue;
                Run(game, game.ReadExecution(new()).SessionId, now + 6);
                Require(Who(game) is { Place: "yard" } or { Step.Destination: "yard" }, $"{pull}, hungry {hungry}: they go to work when it opens.");
            }
    }

    // An order or a return is worth less than eating, and eating has to wait. So neither keeps them from lying down, nor gets them up.
    private static void NapAnyway(string root)
    {
        foreach (string pull in new[] { "order", "kit" })
        {
            foreach (bool hungry in new[] { true, false })
            {
                string all = $"{pull}, hungry {hungry}";
                using (var game = Office(Path.Combine(root, $"down-{pull}-{hungry}.sim"), pull, hungry ? 5 : 100, tired: pull == "kit" ? 1 : 100, nap: true))
                {
                    string session = game.ReadExecution(new()).SessionId;
                    long now = Now(game);
                    game.SetCommitment(Job(now + 6, 100));
                    Run(game, session, now + 1);
                    // The kit is only due now.
                    if (pull == "kit") game.ReportNeedDelta(new("explore", "weak", "w0", "rest", -99, now + 1, "host", "weak"));
                    Run(game, session, now + 3);
                    var mind = Who(game);
                    Require(mind.Choice?.Reason == "sustainedStart" == hungry && mind.Step != null == !hungry, $"No strength left, {all}: {mind.Choice?.Reason} {mind.Step?.Destination}");
                }
            }
            // Without the job eating doesn't wait. Someone who isn't really hungry or tired wouldn't go to eat, so then nothing waits either.
            foreach (var (food, job, importance) in new[] { (5, true, 60), (100, true, 60), (5, false, 60), (80, true, 3) })
            {
                if (pull == "order" && importance < 60) continue;
                string all = $"{pull}, food {food}, job {job}, importance {importance}";
                using (var game = Office(Path.Combine(root, $"up-{pull}-{food}-{job}.sim"), "", 100, tired: 60, nap: true))
                {
                    string session = game.ReadExecution(new()).SessionId;
                    while (game.SustainedActivityStatus(new("w0")).Active.Length == 0 && Now(game) < 300) Run(game, session, Now(game) + 1);
                    long now = Now(game) - 1;
                    var nap = game.SustainedActivityStatus(new("w0")).Active.Single();
                    game.ReportSustainedActivity(new("explore", "in", "w0", nap.OccurrenceId, "nap", "entered", now + 1) { SessionId = session, Revision = 1 });
                    if (food == 80) game.ReportNeedDelta(new("explore", "rested", "w0", "rest", 45, now + 1, "host", "rested"));
                    if (food < 100) game.ReportNeedDelta(new("explore", "hungry", "w0", "food", food - 100, now + 1, "host", "hungry"));
                    Give(game, pull, importance);
                    if (job) game.SetCommitment(Job(now + 8, 100));
                    Run(game, session, now + 3);
                    var report = game.ReportSustainedActivity(new("explore", "on", "w0", nap.OccurrenceId, "nap", "occupied", now + 3, Elapsed: 2) { SessionId = session, Revision = 1 });
                    Require((report.Decision, report.Reason) == (food == 5 && job ? ("continue", "continuing") : ("endEarly", pull == "kit" ? "borrowedAsset" : "order")), $"Asleep, {all}: {report.Decision} {report.Reason}");
                }
            }
        }
    }

    // They have an order for the yard and directions to a better job at the barn, five ticks away.
    // If they couldn't be back for the best job, they do the order.
    private static void LeadWithOrder(string root)
    {
        foreach (int late in new[] { 6, 13, 14, 30 })
        {
            using var game = EngineSession.Connect(Manifest(), Path.Combine(root, $"lead-{late}.sim"));
            foreach (string need in new[] { "pay", "joy" }) game.DefineNeed(new(need, 100, 0));
            game.DefineResource(new("shift", 1_000));
            game.DefineAction(new("work", 1, "shift", 1, 4, [new("pay", 1)]));
            foreach (string target in new[] { "bench", "loom" }) game.SupplyTarget(new(target, "shift", 900, 1));
            game.SetupAutonomy(new([new("home", ["yard", "barn"], []), new("yard", ["home"], ["bench"]), new("barn", ["home"], ["loom"])], Execution: "mixed", Retention: 1_000));
            string session = game.ReadExecution(new()).SessionId;
            Road(game, 1, "home", "barn", 5);
            Road(game, 2, "barn", "home", 5);
            game.BindActor(new("w0", "w0", "person", Tags: ["craft"]));
            foreach (string need in new[] { "pay", "joy" }) game.AddNeed(new("w0", need, 100));
            game.EnrollActor(new("w0", "home"));
            Learn(game, "yard", "bench");
            Run(game, session, 20);
            Require(Who(game) is { Place: "home", Step: null, Sightings.Length: 2 }, "Setup: at home, and they know the yard.");
            long now = Now(game);
            Require(game.SetExecutor(new(session, "w0", "host", 1, game.ReadAutonomy(new()).Batch, Who(game).Turns)), "Setup: the host runs them.");
            game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            game.ReportFacility(new("w0", "yard", "guild", 1, now, true, true, []));
            game.OpenOrder(new("coat-order", "w0", "coat", 1, "torn", "mending", 1, "whole", "yard", "guild", now + 200, Importance: 40));
            game.SetCommitment(Job(now, 60, "loom", "better") with { End = now + 60 });
            Require(game.ReportDirection(new("w0", "better", 1, 1, now, now + 60, "barn", "loom", "guild", "observed")), "Setup: directions.");
            game.SetCommitment(Job(now + late, 100, "bench", "best"));
            Run(game, session, now + 1);
            // Five ticks to the barn, four of work and six back to the yard. They can start there one tick after it opens.
            Require(Who(game).Step?.Destination == (late < 14 ? "yard" : "barn"), $"The best job opens in {late}: {Who(game).Choice?.Reason} {Who(game).Step?.Destination}");
        }
    }

    // They are bored and don't know what helps. A job is open, but they don't know where. The only place they haven't seen is the attic.
    // Whether that gets them up from a nap, or keeps them up, depends on whether they'd really go there. A known job opens later.
    private static void AtticInTime(string root)
    {
        foreach (var (attic, need, left, open, late, extra, goes) in new[]
        {
            (1, "fun", 5, 50, 100, "", true), (5, "fun", 5, 50, 100, "", false), (5, "fun", 0, 50, 100, "", true), (5, "fun", 5, 50, 60, "", true),
            // Nothing helps faith, so they'd only go for the job. The hall is worth so little that the way counts for more, but a need at 0 doesn't wait.
            (5, "faith", 5, 90, 80, "", true), (5, "faith", 5, 70, 80, "", false), (5, "faith", 0, 50, 100, "", false), (5, "whim", 0, 50, 100, "", true), (5, "whim", 1, 50, 100, "", false),
            // They can't afford the open job, so they don't look for it. If there's time, they look around anyway.
            (1, "faith", 5, 50, 100, "poor", true), (5, "faith", 5, 90, 80, "poor", false)
        })
            foreach (bool asleep in new[] { true, false })
            {
                string all = $"attic {attic}, {need} {left}, open job {open}, later job {late}, {extra} asleep {asleep}";
                using var game = Hungry(Path.Combine(root, $"attic-{attic}-{need}-{left}-{open}-{late}-{extra}-{asleep}.sim"), 12, food: 100, setup: g =>
                {
                    Require(g.ReviseHabitat(new(3, "add", "attic")), "Setup: an attic.");
                    Road(g, 4, "home", "attic", attic);
                    Road(g, 5, "attic", "home", attic);
                    g.ReportNeedDelta(new("explore", "rich", "w0", "pay", 20, 0, "host", "rich"));
                    g.DefineNeed(new("luck", 100, 0));
                    g.AddNeed(new("w0", "luck", 80));
                    g.DefineAction(new("gamble", 1, "shift", 1, 4, [new("luck", -90), new("joy", 1)]));
                    g.SupplyTarget(new("loom", "shift", 100, 1));
                    g.DefineNeed(new("rest", 100, 0));
                    g.DefineNeed(new("faith", 100, 0));
                    g.DefineNeed(new("whim", 2, 0));
                    g.DefineAction(new("dance", 1, "toy", 1, 1, [new("whim", 1)]));
                    g.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 60, [new("rest", 1)], Importance: 50));
                });
                int full = need == "whim" ? 2 : 100;
                game.AddNeed(new("w0", need, asleep ? full : left));
                void Jobs(long at)
                {
                    game.SetCommitment(Job(at, open, "loom", action: extra == "poor" ? "gamble" : "work") with { End = at + 30 });
                    game.SetCommitment(Job(at + 3, late, "desk", "later"));
                }
                if (!asleep)
                {
                    game.AddNeed(new("w0", "rest", 1));
                    Jobs(Now(game));
                    var log = To(game, Now(game) + 1);
                    Require(log.Any(e => e.Step?.Destination == "attic") == goes && Who(game).Choice?.Reason == "sustainedStart" == !goes, $"{all}: {Who(game).Choice?.Reason} {Text(log)}");
                    continue;
                }
                game.AddNeed(new("w0", "rest", 0));
                while (game.SustainedActivityStatus(new("w0")).Active.Length == 0 && Now(game) < 200) To(game, Now(game) + 1);
                long now = Now(game) - 1;
                var nap = game.SustainedActivityStatus(new("w0")).Active.Single();
                Require(Who(game).Sightings.Length == 3, "Setup: they haven't seen the attic.");
                game.ReportSustainedActivity(new("explore", "in", "w0", nap.OccurrenceId, "nap", "entered", now + 1));
                game.ReportNeedDelta(new("explore", "bored", "w0", need, left - full, now + 1, "host", "bored"));
                Jobs(now + 2);
                To(game, now + 3);
                var report = game.ReportSustainedActivity(new("explore", "on", "w0", nap.OccurrenceId, "nap", "occupied", now + 3, Elapsed: 2));
                Require((report.Decision, report.Reason) == (goes ? ("endEarly", "obligation") : ("continue", "continuing")), $"{all}: {report.Decision} {report.Reason}");
            }
    }

    // A job is open, but they don't know where, and nothing helps their faith. Without an order they get up to look in the attic, or don't
    // lie down. The same if they can start on their order. An order that can't go on keeps them here, so they lie down, also while it's
    // dangerous somewhere else. Once they've handed it in, they don't stand and wait for it. But nobody with an order looks for a place to work, so then the attic must leave time for the later job.
    private static void OrderStuck(string root)
    {
        foreach (var (order, attic, goes) in new[] { ("", 1, true), ("stuck", 1, false), ("stuck, danger", 1, false), ("can start", 1, true), ("handed in", 1, true), ("", 5, true), ("handed in", 5, false) })
            foreach (bool asleep in new[] { true, false })
            {
                string all = $"order {order}, attic {attic}, asleep {asleep}";
                using var game = Office(Path.Combine(root, $"stuck-{order}-{attic}-{asleep}.sim"), "", 100, tired: 60, nap: true);
                string session = game.ReadExecution(new()).SessionId;
                game.ReportNeedDelta(new("explore", "glad", "w0", "joy", 20, Now(game), "host", "glad"));
                game.DefineNeed(new("faith", 100, 0));
                game.SupplyTarget(new("wheel", "shift", 900, 1));
                Require(game.ReviseHabitat(new(5, "add", "attic")), "Setup: an attic.");
                Road(game, 6, "home", "attic", attic);
                Road(game, 7, "attic", "home", attic);
                game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
                void Start(long at)
                {
                    game.AddNeed(new("w0", "faith", 5));
                    game.SetCommitment(Job(at, 90, "wheel") with { End = at + 60 });
                    if (attic > 1) game.SetCommitment(Job(at + 6, 60, "bench", "later"));
                    if (order != "") game.OpenOrder(new("coat-order", "w0", "coat", 1, "torn", "mending", 1, "whole", "mill", "guild", at + 200, Importance: 10));
                    if (order == "stuck, danger") Require(game.ReportHazard(new("fire", "site", 1, "fire", at, at + 60, 1, "watch", ["mill"])), "Setup: fire.");
                    if (order is not ("can start" or "handed in")) return;
                    game.ReportFacility(new("w0", "home", "guild", 1, at, true, true, []));
                    if (order == "handed in") game.DepositOrder(new("coat-order", "w0", "coat", 1, "torn", "home", "guild", 0, 1, at, at + 90, 1));
                }
                if (!asleep)
                {
                    Start(Now(game));
                    Run(game, session, Now(game) + 1);
                    Require(Who(game).Choice?.Reason == "sustainedStart" == !goes && Who(game).Step?.Destination == (order == "can start" ? "home" : goes ? "attic" : null), $"{all}: {Who(game).Choice?.Reason} {Who(game).Step?.Destination}");
                    continue;
                }
                while (game.SustainedActivityStatus(new("w0")).Active.Length == 0 && Now(game) < 300) Run(game, session, Now(game) + 1);
                long now = Now(game) - 1;
                var nap = game.SustainedActivityStatus(new("w0")).Active.Single();
                game.ReportSustainedActivity(new("explore", "in", "w0", nap.OccurrenceId, "nap", "entered", now + 1) { SessionId = session, Revision = 1 });
                Start(now + 1);
                Run(game, session, now + 3);
                var report = game.ReportSustainedActivity(new("explore", "on", "w0", nap.OccurrenceId, "nap", "occupied", now + 3, Elapsed: 2) { SessionId = session, Revision = 1 });
                Require((report.Decision, report.Reason) == (goes ? ("endEarly", "obligation") : ("continue", "continuing")), $"{all}: {report.Decision} {report.Reason}");
            }
    }

    private static void NoStrengthLeft(string root)
    {
        // Eating is worth more than a nap and has to wait. But someone with no strength at all doesn't wait to lie down.
        foreach (int tired in new[] { 99, 100 })
        {
            using var game = Office(Path.Combine(root, $"tired-{tired}.sim"), "nap", 5, tired: tired);
            long now = Now(game);
            game.SetCommitment(Job(now + 6, 100));
            Run(game, game.ReadExecution(new()).SessionId, now + 3);
            Require(Who(game).Choice?.Reason == "sustainedStart" == (tired == 100), $"Tired {tired}: {Who(game).Choice?.Reason}");
        }
    }

    private static void LeavesWithOrder(string root)
    {
        // The yard is 7 ticks away and they have to start within one tick. With an order in hand they wait at home as well, and leave in time.
        foreach (string pull in new[] { "order", "" })
        {
            using var game = Office(Path.Combine(root, $"far-{pull}.sim"), pull, 5, yard: 7);
            long now = Now(game);
            game.SetCommitment(Job(now + 10, 100));
            Run(game, game.ReadExecution(new()).SessionId, now + 2);
            Require(Who(game) is { Place: "home", Step: null }, $"{pull}: they wait at home.");
            Run(game, game.ReadExecution(new()).SessionId, now + 4);
            Require(Who(game).Step is { Destination: "yard" }, $"{pull}: they leave in time: {Who(game).Choice?.Reason} {Who(game).Step?.Destination}");
        }
    }

    private static void GoalInTime(string root)
    {
        // On the way to the goal they'd run out of food. The inn is closer, but only from the mill they can still be on time.
        foreach (int late in new[] { 14, 30 })
        {
            using var game = Office(Path.Combine(root, $"urgent-{late}.sim"), "goal", 10, inn: 11, shortcut: true, decay: 1);
            string session = game.ReadExecution(new()).SessionId;
            long now = Now(game);
            game.SetCommitment(Job(now + late, 100));
            Run(game, session, now + 1);
            string? to = Who(game).Step?.Destination;
            Run(game, session, now + late + 5);
            Require(to == (late == 14 ? "mill" : "inn") && Done(game) == now + late, $"The job opens in {late}, they go to {to ?? "nothing"}, done {Done(game) - now}");
        }

        // The goal is at the mill, 12 ticks away. They go if they can be back for the job, whether eating waits or not. Eating takes one tick longer.
        foreach (int food in new[] { 5, 100 })
            foreach (int late in new[] { 24, 25, 26, 40 })
            {
                using var game = Office(Path.Combine(root, $"goal-{food}-{late}.sim"), "goal", food);
                string session = game.ReadExecution(new()).SessionId;
                long now = Now(game);
                game.SetCommitment(Job(now + late, 100));
                Run(game, session, now + 1);
                string? to = Who(game).Step?.Destination;
                Run(game, session, now + late + 5);
                string all = $"food {food}, the job opens in {late}, they go to {to ?? "nothing"}, job done {Done(game) - now}";
                Require(Done(game) == now + late, $"On time, {all}");
                Require(to == (late < 25 ? null : late == 25 || food == 100 ? "mill" : "inn"), $"They use the time, {all}");
            }
    }

    private static void Broke(string root)
    {
        // They have no money at all. The job next door pays and opens soon, but nobody with nothing left waits for a job, not even for one that would help. Something could keep them from it each time.
        using var game = World(Path.Combine(root, "broke.sim"), [new("home", ["yard", "inn"], []), new("yard", ["home"], ["bench"]), new("inn", ["home"], ["chess", "broom"])], [("home", "inn", 12)]);
        game.DefineAction(new("beg", 1, "board", 1, 1, [new("pay", 10)]));
        Learn(game, "yard", "bench");
        To(game, 20);
        Learn(game, "inn", "broom");
        To(game, 80);
        Require(Who(game) is { Place: "home", Step: null, Sightings.Length: 3 }, "Setup: at home, and they know every place.");
        long now = Now(game);
        game.ReportNeedDelta(new("explore", "robbed", "w0", "pay", -100, now, "host", "robbed"));
        game.SetCommitment(Job(now + 8, 100));
        var log = To(game, now + 14);
        Require(log.Any(e => e.Step?.ActionId == "beg"), $"They go begging at once: {Text(log)}");
    }

    private static void TwoSteps(string root)
    {
        // Eating costs strength they don't have. Resting takes 10 ticks, and work leaves only 8 free. Resting alone is worth little.
        foreach (int food in new[] { 0, 40 })
        {
            using var game = Weak(Path.Combine(root, $"weak-{food}.sim"), food);
            game.SetCommitment(Job(Now(game) + 2, 100) with { Period = 12 });
            var log = To(game, Now(game) + 60);
            Require(log.Any(e => e.Step?.ActionId == "eat") == (food == 0), $"Someone starving rests, then eats, food {food}: {Text(log)}");
        }
        // Rest here, two ticks to the inn, eat for two, two back and one to work: 17 ticks. The second step counts as well.
        for (int late = 9; late <= 22; late++)
        {
            using var game = Weak(Path.Combine(root, $"both-{late}.sim"), 40);
            long now = Now(game);
            game.SetCommitment(Job(now + late, 100));
            var log = To(game, now + late + 5);
            Require(Done(game) == now + late, $"On time, it opens in {late}: {Text(log)}");
            Require(log.Any(e => e.Step?.ActionId == "eat" && e.Tick < now + late) == late >= 16, $"They eat if both steps fit, it opens in {late}: {Text(log)}");
        }
    }

    private static void SnackOrRest(string root)
    {
        // A snack next door is worth less than resting and eating together, and more than resting alone. They rest first if both steps leave time for the job.
        // Without any strength they rest first anyway, although only the first step helps that.
        foreach (var (strength, late) in new[] { (2, 12), (2, 15), (2, 16), (2, 20), (0, 8), (0, 12) })
        {
            using var game = Weak(Path.Combine(root, $"snack-{strength}-{late}.sim"), 40, strength, snack: true);
            long now = Now(game);
            game.SetCommitment(Job(now + late, 100));
            var log = To(game, now + late + 5);
            string? first = log.FirstOrDefault(e => e.Kind == "act")?.Step?.ActionId;
            Require(first == (strength == 0 || late >= 16 ? "rest" : "nibble"), $"Strength {strength}, it opens in {late}: {first}, {Text(log)}");
            Require(strength == 0 || Done(game) == now + late, $"On time, it opens in {late}: {Text(log)}");
        }
    }

    /// <summary>They can rest at home for 10 ticks. Eating at the inn, two ticks away, takes strength they only have after that.</summary>
    private static EngineSession Weak(string slot, int food, int strength = 2, bool snack = false)
    {
        var game = World(slot, [new("home", snack ? ["yard", "inn", "pantry"] : ["yard", "inn"], ["chess"]), new("yard", ["home"], ["bench"]), new("inn", ["home"], ["table", "broom"]), .. snack ? [new Site("pantry", ["home"], ["snack", "mop"])] : Array.Empty<Site>()],
            [("home", "inn", 2)], food: false);
        game.DefineNeed(new("strength", 20, 0));
        game.DefineAction(new("rest", 1, "board", 1, 10, [new("strength", 12)]));
        game.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 60), new("strength", -10)]));
        Learn(game, "yard", "bench");
        To(game, 20);
        Learn(game, "inn", "broom");
        To(game, 80);
        if (snack) Learn(game, "pantry", "mop");
        To(game, 100);
        Require(Who(game) is { Place: "home", Step: null } mind && mind.Sightings.Length == (snack ? 4 : 3), "Setup: at home, and they know every place.");
        game.AddNeed(new("w0", "strength", strength));
        game.AddNeed(new("w0", "food", food));
        return game;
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
        ("on time", OnTime), ("next best", NextBest), ("same worth", SameWorth), ("need first", NeedFirst), ("food first", FoodFirst), ("never stuck", NeverStuck), ("ends nap", EndsNap), ("stays in bed", StaysInBed), ("nap anyway", NapAnyway), ("lead with order", LeadWithOrder), ("attic in time", AtticInTime), ("order stuck", OrderStuck), ("one way", OneWayRoads), ("two jobs", TwoJobs), ("open job", OpenJob), ("waits", Waits), ("other things", OtherThings), ("no strength left", NoStrengthLeft), ("leaves with order", LeavesWithOrder), ("snack or rest", SnackOrRest), ("goal in time", GoalInTime), ("two steps", TwoSteps), ("broke", Broke), ("same at any pace", SamePace)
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
