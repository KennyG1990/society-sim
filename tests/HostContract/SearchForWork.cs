#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Someone with an open commitment who doesn't know where to do it goes looking (#382). They look where they haven't
/// been, once per window, and never longer than they remember a place.
/// </summary>
internal static class SearchForWorkContract
{
    private const int Day = 96;
    private static readonly string?[] Formats = [null, "br1", "br2"];

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(string? encoding = null, bool social = false) =>
        new(1, "work", ["actorIds", "opportunities", "actionOutcomes", .. social ? new[] { "witnesses" } : []],
            ["identity", "behavior", .. social ? new[] { "social" } : []]) { CheckpointEncoding = encoding };

    /// <summary>
    /// Everyone lives at home. The square leads to all places p00, p01 and so on, and one of them has the job.
    /// Nobody needs anything, except for food if asked. A job at null is at no place at all.
    /// </summary>
    private static EngineSession Town(string slot, int places, string? job, int retention = 100, string? encoding = null, int people = 1,
        int food = 0, int stock = 90_000, bool behind = false, string? tag = null, bool social = false, string execution = "sim", int threshold = 75)
    {
        var game = EngineSession.Connect(Manifest(encoding, social), slot);
        game.DefineNeed(new("pay", 100, 0));
        game.DefineNeed(new("food", 100, 0));
        game.DefineResource(new("shift", 100_000));
        game.DefineResource(new("bread", 100_000));
        game.DefineAction(new("work", 1, "shift", 1, 10, [new("pay", 1)]) { RequiredTag = tag });
        game.DefineAction(new("haul", 1, "shift", 1, 2, [new("pay", -90), new("food", 1)]));
        game.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 60)]));
        game.DefineNeed(new("fame", 100, 0));
        game.DefineAction(new("sing", 1, "shift", 1, 2, [new("fame", 5)]));
        game.SupplyTarget(new("desk", "shift", stock, 1));
        game.SupplyTarget(new("loaf", "bread", 90_000, 1));
        game.SupplyTarget(new("bench", "shift", 90_000, 1));
        string[] all = [.. Enumerable.Range(0, places).Select(Place)];
        game.SetupAutonomy(new([
            new("home", ["square", "yard"], ["loaf"]), new("yard", ["home"], ["bench"]), new("square", ["home", .. all], []),
            .. all.Select(p => new Site(p, behind && p == job ? ["square", "back"] : ["square"], !behind && p == job ? ["desk"] : [])),
            .. behind ? new[] { new Site("back", [job!], ["desk"]) } : []], Execution: execution, Retention: retention) { AttributeCauses = true });
        for (int i = 0; i < people; i++)
        {
            string who = $"w{i}";
            game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
            game.AddNeed(new(who, "pay", 80));
            game.AddNeed(new(who, "food", 100 - food));
            game.EnrollActor(new(who, "home", Threshold: threshold));
        }
        return game;
    }

    private static string Place(int i) => $"p{i:D2}";

    private static Commitment Job(long start, long end, int period = Day, int importance = 50, string? target = "desk", string who = "w0",
        string id = "job", string action = "work") => new(who, id, "guild", 1, action, start, end, importance, target, period);

    private static long Now(EngineSession game) => game.ReadAutonomy(new()).Tick;

    private static GoalState Goal(EngineSession game, string who = "w0", string id = "job") =>
        game.ReadAutonomy(new(who)).Actor!.Goals!.Single(g => g.Rule.GoalId == id);

    private static List<LifeEvent> To(EngineSession game, long tick)
    {
        var log = new List<LifeEvent>();
        while (Now(game) < tick)
            log.AddRange(game.AdvanceAutonomy(new(tick, 512, game.ReadAutonomy(new()).Batch + 1)).Events);
        return log;
    }

    private static bool Looks(LifeEvent e) => e.Kind == "explore";

    /// <summary>One look at the world per tick: where someone went to look, and since when they were looking.</summary>
    private static List<(long Tick, string Place, long Since)> Watch(EngineSession game, long until, string who = "w0", string id = "job")
    {
        var found = new List<(long, string, long)>();
        for (long t = Now(game) + 1; t <= until; t++)
            foreach (var e in To(game, t).Where(e => e.ActorId == who && Looks(e)))
            {
                var mind = game.ReadAutonomy(new(who)).Actor!;
                Require(mind.Choice is { Reason: "search" } c && c.GoalId == id && Goal(game, who, id).SearchedAt is not null,
                    $"Tick {t}: {who} explores for {JsonSerializer.Serialize(mind.Choice)}.");
                found.Add((e.Tick, e.Step!.Destination, Goal(game, who, id).SearchedAt!.Value));
            }
        return found;
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("finds the job", FindsTheJob), ("too late today", TooLateToday), ("no such place", NoSuchPlace), ("many places", ManyPlaces),
        ("stronger need", StrongerNeed), ("need without a place", NeedWithoutAPlace), ("tomorrow in time", TomorrowInTime), ("knows a place", KnowsAPlace), ("can't do it", CannotDoIt), ("told the way", ToldTheWay),
        ("back in time", BackInTime), ("on time elsewhere", OnTimeElsewhere), ("two ways", TwoWays), ("sets off once", SetsOffOnce), ("impossible appointment", ImpossibleAppointment),
        ("two jobs", TwoJobs), ("hazards", Hazards), ("rumour", Rumour), ("work order", HoldsAnOrder),
        ("same at any pace", SameAtAnyPace), ("saves", Saves)
    ];

    public static void Check(string directory)
    {
        System.Threading.Tasks.Parallel.ForEach(Sections, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, section =>
        {
            string root = Path.Combine(directory, "search-" + section.Name.Replace(' ', '-').Replace("'", ""));
            Directory.CreateDirectory(root);
            section.Run(root);
        });
        Console.WriteLine("PASS: SearchForWork (#382)");
    }

    private static void FindsTheJob(string root)
    {
        foreach (string? format in Formats)
        {
            using var game = Town(Path.Combine(root, $"find-{format}.sim"), 6, Place(5), encoding: format);
            Require(game.SetCommitment(Job(8, 48)), "Setup: job.");
            Require(!To(game, 7).Any(Looks), "They look before the window opens.");
            var walks = Watch(game, 30);
            Require(walks.Count > 0 && walks.All(w => w.Since == 8) && walks[0].Tick == 8, $"First search: {string.Join(" ", walks)}");
            Require(walks.Where(w => w.Place != "square").Select(w => w.Place) is var seen && seen.Distinct().Count() == seen.Count() &&
                seen.Last() == Place(5), $"They should see each place once and stop at the job: {string.Join(" ", walks)}");
            To(game, 60);
            Require(Goal(game) is { Fulfilled: 8, SearchedAt: null }, $"Day 1: {JsonSerializer.Serialize(Goal(game))}");
            Require(!To(game, 10 * Day).Any(Looks) && Goal(game).Fulfilled == 8 + 9 * Day, "Once they know the place, they go straight there every day.");
        }
        // What a host sees while they look.
        using var seenBy = Town(Path.Combine(root, "cause.sim"), 6, Place(5));
        seenBy.SetCommitment(Job(8, 48) with { Urgency = 100, EstimatedCost = 71 });
        var step = To(seenBy, 8).Single(Looks).Step!;
        Require(step.Attribution is { PrimaryKind: "explore" } why && why.Causes.Any(c => c is { Kind: "goal", ReferenceId: "job", SubjectId: "search" }),
            $"Cause of the walk: {JsonSerializer.Serialize(step.Attribution)}");
        // 50 importance, 333 for urgency with 29 ticks to spare, 38 for the pay, minus the cost.
        Require(seenBy.ReadAutonomy(new("w0")).Actor!.Choice is { Reason: "search", GoalId: "job", WindowEnd: 48, Value: 5_000 + 333 + 38 - 71 },
            $"Reason for the walk: {JsonSerializer.Serialize(seenBy.ReadAutonomy(new("w0")).Actor!.Choice)}");
    }

    private static void TooLateToday(string root)
    {
        // Only two ticks to spare, so a search takes longer than there is time for the job itself.
        using (var game = Town(Path.Combine(root, "late.sim"), 8, Place(7)))
        {
            game.SetCommitment(Job(0, 13, importance: 40));
            var walks = Watch(game, Day - 1);
            Require(walks.Count > 6 && walks.All(w => w.Tick < 13), $"They keep looking until the window closes: {string.Join(" ", walks)}");
            To(game, 4 * Day);
            Require(Goal(game).Fulfilled >= Day, "What they found too late on one day helps on the next.");
        }
        // Looking for tomorrow can wait. Small things that can be done today come first.
        using (var game = Town(Path.Combine(root, "waits.sim"), 30, null))
        {
            game.SetCommitment(Job(0, 13, target: "ghost", id: "ghost", importance: 90));
            To(game, 5);
            Require(game.ReadAutonomy(new("w0")).Actor!.Choice is { Reason: "search", Value: 1 }, "Setup: they look for tomorrow.");
            Require(game.SetCommitment(Job(5, 40, target: "bench", id: "bench", period: 0) with { Importance = 1 }), "Setup: bench.");
            Require(game.ReportDirection(new("w0", "bench", 1, 1, 5, 100, "yard", "bench", "guild", "observed")), "Setup: a lead.");
            Require(!To(game, 25).Any(e => Looks(e) && e.Tick > 6) && Goal(game, id: "bench").Fulfilled == 5, "They break off a search that only helps tomorrow.");
        }
        // They would have forgotten it by the next day.
        using (var game = Town(Path.Combine(root, "forgets.sim"), 8, Place(7), retention: 80))
        {
            game.SetCommitment(Job(0, 13, importance: 40));
            for (int day = 0; day < 3; day++)
            {
                var walks = Watch(game, (day + 1) * Day - 1);
                Require(walks.All(w => w.Tick % Day <= 2), $"Too late for today and useless for tomorrow: {string.Join(" ", walks)}");
                if (Goal(game).Fulfilled != null) break;
            }
        }
        // A one-off has no next time.
        using (var game = Town(Path.Combine(root, "once.sim"), 8, null))
        {
            game.SetCommitment(Job(0, 13, period: 0));
            Require(Watch(game, Day) is { Count: > 0 } walks && walks.All(w => w.Tick <= 2), "A one-off is over once there's no time left for it.");
        }
    }

    private static void NoSuchPlace(string root)
    {
        // More places than fit into one search.
        using (var game = Town(Path.Combine(root, "once.sim"), 60, null, retention: 30))
        {
            game.SetCommitment(Job(5, 50_000, period: 0));
            var walks = Watch(game, 2_000);
            Require(walks.Count is > 20 and <= 30 && walks.All(w => w.Since == 5 && w.Tick < 35), $"One search, no longer than they remember: {string.Join(" ", walks)}");
            Require(game.ReadAutonomy(new("w0")).Actor!.Place == "home", "Afterwards they go home.");
            Require(Goal(game).SearchedAt == 5, "The search stays on record.");
            // A new revision is a new try.
            Require(game.SetCommitment(Job(5, 50_000, period: 0) with { Revision = 2, Importance = 60 }) && Goal(game).SearchedAt == null, "Setup: revision.");
            walks = Watch(game, 4_000);
            Require(walks.Count is > 20 and <= 30 && walks.All(w => w.Since == walks[0].Since) && walks[0].Since >= 2_000, "A revised commitment gets one more search.");
        }
        using (var game = Town(Path.Combine(root, "daily.sim"), 60, null, retention: 30))
        {
            game.SetCommitment(Job(5, 65));
            var walks = Watch(game, 10 * Day);
            Require(walks.Select(w => w.Since).Distinct().Count() == 10 && walks.All(w => w.Since % Day == 5 && w.Tick - w.Since is >= 0 and < 30),
                "One search per window.");
        }
        // Once they've seen everything there is, they stop.
        using (var game = Town(Path.Combine(root, "small.sim"), 4, null))
        {
            game.SetCommitment(Job(5, 50_000, period: 0));
            var walks = Watch(game, 2_000);
            Require(walks.Select(w => w.Place).Where(p => p is not ("square" or "home")).Order().SequenceEqual(["p00", "p01", "p02", "p03", "yard"]),
                $"Every place once: {string.Join(" ", walks)}");
        }
    }

    private static void ManyPlaces(string root)
    {
        // About a third of the places fit into one day, and by the next day they are forgotten.
        const int People = 6;
        using var game = Town(Path.Combine(root, "many.sim"), 60, Place(59), retention: 60, people: People);
        for (int i = 0; i < People; i++) game.SetCommitment(Job(0, 50, who: $"w{i}"));
        var first = new Dictionary<string, List<string>>();
        string? bound = null;
        foreach (var e in To(game, 40).Where(Looks))
        {
            if (e.ActorId == "w0")
            {
                string aim = e.Step!.Attribution!.Causes[0].ReferenceId;
                Require(bound == null || bound == aim, $"Tick {e.Tick}: w0 set out for {bound} and turned to {aim}.");
                bound = aim == e.Step.Destination ? null : aim;
            }
            if (e.Step!.Destination is "square" or "yard") continue;
            (first.TryGetValue(e.ActorId, out var list) ? list : first[e.ActorId] = []).Add(e.Step!.Destination);
        }
        Require(first.Count == People && first.Values.Select(v => string.Join(" ", v.Take(4))).Distinct().Count() == People, "People don't all look in the same order.");
        To(game, 40 * Day);
        for (int i = 0; i < People; i++) Require(Goal(game, $"w{i}").Fulfilled != null, $"w{i} didn't find the job in 40 days.");
    }

    private static void StrongerNeed(string root)
    {
        // 80 missing, 60 of them restored: 6,400 - 400 = 6,000. The job counts 100 per point of importance.
        foreach (var (importance, first) in new[] { (55, "eat"), (65, "search") })
        {
            using var game = Town(Path.Combine(root, $"need-{importance}.sim"), 6, Place(5), food: 80);
            game.SetCommitment(Job(0, 60, importance: importance));
            var log = To(game, 30);
            var start = log.First(e => e.Kind is "act" or "explore");
            Require((start.Kind == "act" ? "eat" : "search") == first, $"Importance {importance}: {start.Kind} came first.");
            Require(log.Any(e => e.Kind == "act" && e.Step!.ActionId == "work"), $"Importance {importance}: they still find the job.");
        }
        // Costs count as well.
        using (var game = Town(Path.Combine(root, "cost.sim"), 6, Place(5)))
        {
            game.SetCommitment(Job(0, 60, importance: 10) with { EstimatedCost = 5_000 });
            Require(!To(game, 60).Any(Looks), "Nobody looks for work that costs more than it's worth.");
        }
    }

    /// <summary>Food, drink and work are at places nobody knows. Home and four places are next to the square, and every place has one thing.</summary>
    private static EngineSession Hungry(string slot, int food, int drink, bool knowsDrink)
    {
        var game = EngineSession.Connect(Manifest(), slot);
        foreach (string need in new[] { "pay", "food", "drink" }) game.DefineNeed(new(need, 100, 0));
        foreach (string thing in new[] { "shift", "bread", "water" }) game.DefineResource(new(thing, 100_000));
        game.DefineAction(new("work", 1, "shift", 1, 10, [new("pay", 1)]));
        game.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 100)]));
        game.DefineAction(new("drink", 1, "water", 1, 2, [new("drink", 30)]));
        foreach (var (target, thing) in new[] { ("desk", "shift"), ("loaf", "bread"), ("well", "water") }) game.SupplyTarget(new(target, thing, 90_000, 1));
        game.SetupAutonomy(new([new("home", ["square"], knowsDrink ? ["well"] : []), new("square", ["home", "p00", "p01", "p02", "p03"], []),
            new("p00", ["square"], []), new("p01", ["square"], ["loaf"]), new("p02", ["square"], knowsDrink ? [] : ["well"]), new("p03", ["square"], ["desk"])], Retention: 500) { AttributeCauses = true });
        game.BindActor(new("w0", "w0", "person"));
        foreach (var (need, level) in new[] { ("pay", 80), ("food", food), ("drink", drink) }) game.AddNeed(new("w0", need, level));
        game.EnrollActor(new("w0", "home", Threshold: 75));
        return game;
    }

    private static void NeedWithoutAPlace(string root)
    {
        // Nobody knows where there is food. Missing all of it counts 10,000 minus the way, the job 100 per point of importance and 38 for the pay.
        foreach (bool knowsDrink in new[] { false, true })
            foreach (var (food, importance, cost, jobFirst) in new[] { (0, 99, 0, false), (0, 100, 0, true), (0, 100, 38, true), (0, 100, 39, false), (29, 50, 0, false), (30, 50, 0, true), (80, 1, 0, true) })
            {
                if (food == 80 && knowsDrink) continue; // They'd drink first.
                using var game = Hungry(Path.Combine(root, $"open-{knowsDrink}-{food}-{importance}-{cost}.sim"), food, knowsDrink ? 70 : 100, knowsDrink);
                game.SetCommitment(Job(0, 90, importance: importance, target: "ghost") with { EstimatedCost = cost });
                var step = To(game, 1).First(e => e.Step != null).Step!;
                string why = $"Food {food}, importance {importance}, knows a well {knowsDrink}: {JsonSerializer.Serialize(step)}";
                Require(step.Purpose == "explore" && Goal(game).SearchedAt == (jobFirst ? 0 : null), why);
                Require(step.Attribution!.PrimaryKind == (jobFirst ? "explore" : "need") || step.Attribution.Causes.Any(c => c.Kind == (jobFirst ? "goal" : "need") && c.ReferenceId == (jobFirst ? "job" : "food")), why);
                // Once they have eaten, they look for the job.
                To(game, 60);
                Require(Goal(game).SearchedAt != null && game.ReadBehavior(new(ActorId: "w0")).Levels!.First(l => l.NeedId == "food").Level >= (food < 75 ? 100 : 0), $"Later they do both. {why}");
            }
        // They know where to drink. One drink helps from 30 to 60, which counts 3,300. All that is missing would count 4,900, but that's not what it's about.
        foreach (int importance in new[] { 32, 40 })
        {
            using var game = Hungry(Path.Combine(root, $"known-{importance}.sim"), 100, 30, true);
            game.SetCommitment(Job(0, 90, importance: importance, target: "ghost"));
            var step = To(game, 1).First(e => e.Step != null).Step!;
            Require(step.Purpose == (importance == 40 ? "explore" : "act"), $"Importance {importance}: {JsonSerializer.Serialize(step)}");
        }
        // It's too late for today's job. Looking for tomorrow's can wait until they have eaten.
        using (var game = Hungry(Path.Combine(root, "late.sim"), 0, 100, false))
        {
            game.SetCommitment(Job(0, 13, target: "ghost"));
            To(game, 5);
            while (game.ReadBehavior(new(ActorId: "w0")).Levels!.First(l => l.NeedId == "food").Level == 0)
            {
                Require(Goal(game).SearchedAt == null && Now(game) < 40, $"Tick {Now(game)}: they look for tomorrow's job on an empty stomach.");
                To(game, Now(game) + 1);
            }
        }
    }

    private static void TomorrowInTime(string root)
    {
        // The window is open for 13 of every 20 ticks and the work takes 10. They only set off if they can still work in the next window.
        int went = 0;
        foreach (int road in new[] { 2, 9, 15, 17, 18, 19, 20, 23 })
            for (int late = 4; late <= 7; late++)
            {
                using var game = Town(Path.Combine(root, $"road-{road}-{late}.sim"), 1, null, retention: 1_000);
                Require(game.ReviseHabitat(new(1, "connect", "square", Place(0), road)), "Setup: a long road.");
                To(game, late);
                Require(game.SetCommitment(Job(0, 13, period: 20)), "Setup: job.");
                var log = To(game, 100);
                foreach (var e in log.Where(e => Looks(e) && e.Step!.Destination == Place(0)))
                {
                    long window = e.Tick / 20 * 20, arrival = e.Tick + road;
                    Require(arrival + 10 <= window + 13 || Math.Max(window + 20, arrival) + 10 <= window + 33, $"Road {road}: they set off at {e.Tick} and are there at {arrival}.");
                    went++;
                }
                Require(road >= 18 || log.Any(e => e.Kind == "arrived" && e.SiteId == Place(0)), $"Road {road}, from {late}: they never look there.");
            }
        Require(went > 0, "Setup: nobody went.");
        // Time itself ends. Nobody sets off for work that would end after that.
        const long end = 1_000_000_000_000;
        foreach (long left in new long[] { 24, 32, 33, 40 })
        {
            using var game = Town(Path.Combine(root, $"end-{left}.sim"), 1, null, retention: 100_000, people: 0);
            Require(game.ReviseHabitat(new(1, "connect", "square", Place(0), 20)), "Setup: a long road.");
            To(game, end - left);
            game.BindActor(new("w0", "w0", "person"));
            game.AddNeed(new("w0", "pay", 80));
            game.EnrollActor(new("w0", "home"));
            Require(game.SetCommitment(Job(end - left - 5, end - left + 8, period: 20)), "Setup: job.");
            var log = To(game, end);
            Require(log.Where(Looks).All(e => e.Step!.Destination != Place(0) || e.Tick + 20 + 10 <= end), $"{left} ticks before the end: {string.Join(" ", log.Where(Looks).Select(e => $"{end - e.Tick}>{e.Step!.Destination}"))}");
        }
    }

    private static void KnowsAPlace(string root)
    {
        // The yard next door has shifts as well, so a job without a target needs no search.
        using (var game = Town(Path.Combine(root, "any.sim"), 6, Place(5)))
        {
            game.SetCommitment(Job(0, 60));
            var walk = Watch(game, 1);
            Require(walk.Count > 0, "Setup: the desk is unknown.");
        }
        using (var game = Town(Path.Combine(root, "yard.sim"), 6, Place(5)))
        {
            game.SetCommitment(Job(0, 2, target: "bench", action: "haul", id: "look", period: 0) with { Importance = 1 });
            game.SetCommitment(Job(0, 90, target: "bench", id: "first", period: 0));
            To(game, 40);
            Require(Goal(game, id: "first").Fulfilled == 0, "Setup: they know the yard now.");
            game.SetCommitment(Job(40, 90, target: null, period: 0));
            Require(!To(game, 80).Any(Looks) && Goal(game).Fulfilled == 40, "Any place with a shift will do.");
        }
        // A place they know but that has nothing left today is still the place.
        using (var game = Town(Path.Combine(root, "empty.sim"), 6, Place(5), retention: 1_000, stock: 1))
        {
            game.SetCommitment(Job(0, 60));
            To(game, 60);
            Require(Goal(game).Fulfilled == 0, "Setup: the only shift is taken.");
            Require(!To(game, Day + 60).Any(Looks) && Goal(game).Fulfilled == 0, "They don't look for a place they know.");
            game.SetCommitment(Job(Day + 60, 2 * Day, target: null, period: 0, id: "any"));
            Require(!To(game, 2 * Day).Any(Looks), "The empty desk is a place for any shift too.");
        }
    }

    private static void CannotDoIt(string root)
    {
        using (var game = Town(Path.Combine(root, "tag.sim"), 6, Place(5), tag: "smith"))
        {
            game.SetCommitment(Job(0, 60));
            Require(!To(game, 60).Any(Looks), "Nobody looks for work they may not do.");
        }
        using (var game = Town(Path.Combine(root, "tired.sim"), 6, Place(5)))
        {
            game.SetCommitment(Job(0, 60, action: "haul", period: 0));
            Require(!To(game, 60).Any(Looks), "Nobody looks for work they have no strength for.");
        }
        using (var game = Town(Path.Combine(root, "need.sim"), 6, Place(5)))
        {
            game.SetCommitment(Job(0, 60, action: "sing"));
            Require(!To(game, 60).Any(Looks), "Nobody looks for work that affects a need they don't have.");
        }
    }

    private static void ToldTheWay(string root)
    {
        DirectionReport Told(string site, long tick) => new("w0", "job", 1, 1, tick, 500, site, "desk", "guild", "observed");
        // They know the square leads to p05, so there is nothing to look for.
        using (var game = Town(Path.Combine(root, "known.sim"), 6, Place(5)))
        {
            game.SetCommitment(Job(20, 90, period: 0));
            Require(game.ReportDirection(Told("yard", 0)), "Setup: a wrong lead.");
            var log = To(game, 30);
            Require(log.First(Looks) is { } e && e.Tick >= 20 && log.Any(x => x.Kind == "arrived" && x.SiteId == "yard" && x.Tick <= e.Tick), $"They first check what they were told, then look: {string.Join(" ", log.Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}"))}");
            To(game, 60);
            Require(Goal(game).Fulfilled == 20, "And they find it.");
        }
        // A lead that has ended or was taken back is no lead.
        foreach (bool withdrawn in new[] { false, true })
        {
            using var game = Town(Path.Combine(root, $"ended-{withdrawn}.sim"), 6, Place(5));
            game.SetCommitment(Job(20, 90, period: 0));
            var lead = Told("yard", 0) with { Until = withdrawn ? 500 : 10 };
            Require(game.ReportDirection(lead), "Setup: a lead.");
            if (withdrawn) Require(game.ReportDirection(lead with { Revision = 2, Active = false }), "Setup: taken back.");
            Require(To(game, 20).Any(Looks), "Without a lead they look.");
        }
        // They were told a name, but have never seen a way there.
        using (var game = Town(Path.Combine(root, "name.sim"), 6, Place(3), behind: true))
        {
            game.SetCommitment(Job(0, 90, period: 0));
            Require(game.ReportDirection(Told("back", 0)), "Setup: a lead.");
            var log = To(game, 60);
            long sees = log.First(x => x.Kind == "arrived" && x.SiteId == Place(3)).Tick;
            Require(log.Any(Looks) && log.Where(Looks).All(x => x.Tick < sees) && log.Any(x => x.Kind == "seek" && x.Tick == sees) && Goal(game).Fulfilled == 0,
                "They look until they see the way to the place they were told about.");
        }
    }

    private static void BackInTime(string root)
    {
        // They have to be at the bench by 20, one step from home, and they know where it is.
        foreach (int bench in new[] { 30, 90 })
        {
            using var game = Town(Path.Combine(root, $"back-{bench}.sim"), 30, null);
            game.SetCommitment(Job(20, 30, period: 0, id: "bench", target: "bench", importance: bench));
            Require(game.ReportDirection(new("w0", "bench", 1, 1, 0, 400, "yard", "bench", "guild", "observed")), "Setup: a lead.");
            game.SetCommitment(Job(0, 60, importance: 60));
            var log = To(game, 59);
            string all = string.Join(" ", log.Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}"));
            Require(log.Count(x => Looks(x) && x.Tick < 20) > 12, $"They use the time until then: {all}");
            Require(Goal(game, id: "bench").Fulfilled == (bench == 90 ? 20 : null), $"The more important one comes first, and in time: {all}");
            Require(bench == 90 || log.All(e => e.Kind is "explore" or "arrived"), $"The bench doesn't interrupt a more important search: {all}");
        }
    }

    private static void OnTimeElsewhere(string root)
    {
        // They remember the bench next door and could start there at 21 at the latest. Without a search they'd wait at home.
        foreach (int bench in new[] { 30, 90 })
        {
            using var game = Town(Path.Combine(root, $"known-{bench}.sim"), 30, null);
            game.SetCommitment(Job(0, 12, target: "bench", id: "first", period: 0) with { Importance = 100 });
            game.ReportDirection(new("w0", "first", 1, 1, 0, 400, "yard", "bench", "guild", "observed"));
            To(game, 14);
            Require(Goal(game, id: "first").Fulfilled == 0, "Setup: they know the bench now.");
            game.SetCommitment(Job(40, 51, period: 0, id: "bench", target: "bench", importance: bench));
            game.SetCommitment(Job(14, 90, importance: 60));
            var log = To(game, 70);
            string all = string.Join(" ", log.Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}"));
            Require(log.Count(x => Looks(x) && x.Tick < 40) > 16, $"They look until then: {all}");
            Require(bench == 90 || log.All(e => e.Kind is "explore" or "arrived"), $"Something less important doesn't stop them: {all}");
            Require(Goal(game, id: "bench").Fulfilled == (bench == 90 ? 40 : null), $"Importance {bench}: {all}");
        }
        // They come across a desk two ticks from home that opens later. If it's open for long, they wait at home until then.
        foreach (long end in new long[] { 41, 50 })
        {
            using var game = Town(Path.Combine(root, $"near-{end}.sim"), 6, Place(5));
            game.SetCommitment(Job(0, 20, period: 0, id: "ghost", target: "ghost", importance: 60));
            game.SetCommitment(Job(30, end, period: 0, importance: 10));
            var log = To(game, 60);
            string all = string.Join(" ", log.Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}"));
            Require(log.Last(Looks).Tick < 20 && Goal(game).Fulfilled == 30, $"Until {end}: {all}");
            Require(log.Count(e => e.Kind == "return" && e.Tick < 30) > 0 && log.Count(e => e.Kind == "arrived" && e.SiteId == "home" && e.Tick is > 20 and < 30) == 0, $"They go home once: {all}");
            Require(log.Single(e => e.Kind == "act").Tick == (end == 50 ? 32 : 30), $"They start at once: {all}");
            Require(log.First(e => e.Kind == "seek").Tick == (end == 50 ? 30 : 28), $"They leave in time: {all}");
        }
        // They remember that the desk has nothing left. So there's nothing to be on time for.
        using (var game = Town(Path.Combine(root, "nothing-left.sim"), 30, Place(5), retention: 1_000, stock: 1))
        {
            game.SetCommitment(Job(0, 90, period: 0));
            while (Goal(game).Fulfilled == null && Now(game) < 90) To(game, Now(game) + 1);
            long now = Now(game);
            game.SetCommitment(Job(now + 8, now + 19, period: 0, id: "again", importance: 90));
            game.SetCommitment(Job(now, now + 90, period: 0, id: "ghost", target: "ghost", importance: 60));
            var log = To(game, now + 18);
            Require(log.Count(Looks) >= 17, $"From {now}: {string.Join(" ", log.Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}"))}");
        }
    }

    /// <summary>
    /// Two unseen places are six ticks away. One is behind the bench next door, the other in the opposite direction. Someone
    /// who has to be at the bench can go farther on that side.
    /// </summary>
    private static void TwoWays(string root)
    {
        foreach (bool swap in new[] { false, true })
            for (int late = 2; late <= 16; late++)
                foreach (int wait in new[] { 0, 1, 2 })
                {
                    string at = $"swap {swap}, start by {late}, wait {wait}", near = swap ? "right" : "left", off = swap ? "left" : "right";
                    using var game = EngineSession.Connect(Manifest(), Path.Combine(root, $"ways-{swap}-{late}-{wait}.sim"));
                    game.DefineNeed(new("pay", 100, 0));
                    game.DefineResource(new("shift", 100_000));
                    game.DefineAction(new("work", 1, "shift", 1, 1, [new("pay", 1)]));
                    foreach (string target in new[] { "bench", "desk" }) game.SupplyTarget(new(target, "shift", 90_000, 1));
                    game.SetupAutonomy(new([new("home", ["left", "right"], []), new("left", ["home", "far-left"], [swap ? "desk" : "bench"]),
                        new("right", ["home", "far-right"], [swap ? "bench" : "desk"]), new("far-left", ["left"], []), new("far-right", ["right"], [])], Retention: 1_000));
                    int revision = 0;
                    foreach (string side in new[] { "left", "right" })
                        Require(game.ReviseHabitat(new(++revision, "connect", side, "far-" + side, 5)) && game.ReviseHabitat(new(++revision, "connect", "far-" + side, side, 5)), "Setup: long roads.");
                    game.BindActor(new("w0", "w0", "person"));
                    game.AddNeed(new("w0", "pay", 80));
                    game.EnrollActor(new("w0", "home"));
                    // They work once on each side, so they know both places next door and the roads that leave from there.
                    foreach (var (site, target) in new[] { (near, "bench"), (off, "desk") })
                    {
                        long day = Now(game);
                        game.SetCommitment(Job(day, day + 40, period: 0, id: "see-" + site, target: target));
                        Require(game.ReportDirection(new("w0", "see-" + site, 1, 1, day, day + 40, site, target, "guild", "observed")), "Setup: directions.");
                        To(game, day + 20);
                        Require(Goal(game, id: "see-" + site).Fulfilled == day, "Setup: they went there.");
                    }
                    long now = Now(game) + wait;
                    To(game, now);
                    var mind = game.ReadAutonomy(new("w0")).Actor!;
                    Require(mind.Place == "home" && mind.Step == null && mind.Sightings.Length == 3, $"Setup: at home, knows {mind.Sightings.Length} places.");
                    game.SetCommitment(Job(now + late - 1, now + late + 1, period: 0, id: "bench", target: "bench", importance: 90));
                    game.SetCommitment(Job(now, now + 60, period: 0, id: "ghost", target: "ghost", importance: 60));
                    var log = To(game, now + 40);
                    string all = string.Join(" ", log.Select(e => $"{e.Tick - now}:{e.Kind}@{e.SiteId}>{e.Step?.Destination}"));
                    Require(Goal(game, id: "bench").Fulfilled == now + late - 1, $"They are at the bench in time ({at}): {all}");
                    // Six ticks there. From there it's five to the bench on its side and seven on the other.
                    string[] seen = [.. log.Where(e => e.Kind == "arrived" && e.SiteId!.StartsWith("far") && e.Tick < now + late).Select(e => e.SiteId!)];
                    Require(late >= 13 ? seen.Length > 0 : seen.SequenceEqual(late >= 11 ? ["far-" + near] : []), $"They look where there is time for it ({at}): {all}");
                    Require(log.Any(e => Looks(e) && e.Tick < now + late) == late >= 11, $"They don't set off for nothing ({at}): {all}");
                }
    }

    private static void SetsOffOnce(string root)
    {
        // It's one step to the square and a long road from there to every place. They have to be at the bench by 61.
        foreach (int road in new[] { 3, 5, 9, 15, 22, 23 })
        {
            using var game = Town(Path.Combine(root, $"road-{road}.sim"), 20, null, retention: 1_000);
            int revision = 0;
            for (int i = 0; i < 20; i++)
                Require(game.ReviseHabitat(new(++revision, "connect", "square", Place(i), road)) && game.ReviseHabitat(new(++revision, "connect", Place(i), "square", road)), "Setup: long roads.");
            game.SetCommitment(Job(0, 12, target: "bench", id: "first", period: 0) with { Importance = 100 });
            game.ReportDirection(new("w0", "first", 1, 1, 0, 400, "yard", "bench", "guild", "observed"));
            To(game, 14);
            Require(Goal(game, id: "first").Fulfilled == 0, "Setup: they know the bench now.");
            game.SetCommitment(Job(60, 71, period: 0, id: "bench", target: "bench", importance: 90));
            game.SetCommitment(Job(14, 200, period: 0, importance: 60));
            var log = To(game, 71).Where(e => e.Tick <= 61).ToList();
            string all = string.Join(" ", log.Where(e => e.Kind == "arrived").Select(e => $"{e.Tick}:{e.SiteId}"));
            Require(Goal(game, id: "bench").Fulfilled == 60, $"In time, road {road}: {all}");
            // They are at the square at 15 and have to leave it at 59. If that isn't enough for one place, they only see the square.
            int visits = log.Count(e => e.Kind == "arrived" && e.SiteId!.StartsWith('p'));
            Require(visits == (59 - 15) / (2 * road), $"They use the time, road {road}, {visits} places: {all}");
            Require(log.Count(e => e.Kind == "arrived" && e.SiteId == "square") == visits + 1, $"They set off once, road {road}: {all}");
        }
    }

    private static void ImpossibleAppointment(string root)
    {
        // The bench opens later and they know where it is. What they do from 14 to 90, and when they worked at the bench.
        (string Log, long? Done) Run(int places, string? action, int energy = 0)
        {
            using var game = Town(Path.Combine(root, $"no-{places}-{action}-{energy}.sim"), places, null, retention: 1_000, threshold: energy > 0 ? 1 : 75);
            if (energy > 0)
            {
                game.DefineNeed(new("energy", 100, 1));
                game.DefineAction(new("dig", 1, "shift", 1, 3, [new("pay", 1), new("energy", -30)]));
                game.AddNeed(new("w0", "energy", energy));
            }
            game.SetCommitment(Job(0, 12, target: "bench", id: "first", period: 0) with { Importance = 100 });
            game.ReportDirection(new("w0", "first", 1, 1, 0, 400, "yard", "bench", "guild", "observed"));
            To(game, 14);
            Require(Goal(game, id: "first").Fulfilled == 0, "Setup: they know the bench now.");
            // Whatever it is, they would have to start by 41, or by 40 to dig.
            if (action != null) game.SetCommitment(Job(40, action == "work" ? 51 : 43, period: 0, id: "bench", target: "bench", importance: 90, action: action));
            // Digging is worth less than its importance, because of the energy it takes.
            game.SetCommitment(Job(14, 90, importance: energy > 0 ? 10 : 60));
            string log = string.Join(" ", To(game, 90).Where(e => e.Kind != "idle").Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}>{e.Step?.Destination}"));
            return (log, action == null ? null : Goal(game, id: "bench").Fulfilled);
        }
        // They have no strength for the work there, or it affects a need they don't have. So they look for the other job as if
        // there were no bench, and don't wait for it afterwards.
        foreach (int places in new[] { 6, 30 })
        {
            string without = Run(places, null).Log;
            foreach (string action in new[] { "haul", "sing", "work" })
            {
                var (log, done) = Run(places, action);
                Require((log == without) == (action != "work"), $"Bench for {action}, {places} places:\n{log}\n{without}");
                Require(done == (action == "work" ? 40 : null), $"Bench for {action}: {log}");
            }
        }
        // They get weaker every tick, but not so weak that they would look around for something to help. What counts is what they have left when the work is done, at 43.
        foreach (int energy in new[] { 50, 65, 71, 72, 73, 74, 90 })
        {
            string without = Run(30, null, energy).Log;
            var (log, done) = Run(30, "dig", energy);
            Require((log == without) == energy < 73, $"Energy {energy}:\n{log}\n{without}");
            Require(done == (energy < 73 ? null : 40), $"Energy {energy}: {log}");
        }
    }

    private static void TwoJobs(string root)
    {
        using var game = Town(Path.Combine(root, "two.sim"), 60, null, retention: 30);
        game.SetCommitment(Job(5, 50_000, period: 0, id: "a", target: "ghost", importance: 20));
        game.SetCommitment(Job(5, 50_000, period: 0, id: "b", target: "phantom", importance: 60));
        var log = Watch(game, 1_000, id: "b");
        Require(log.Count is > 20 and <= 30 && Goal(game, id: "a").SearchedAt == 5 && Goal(game, id: "b").SearchedAt == 5, "One walk looks for both.");
    }

    private static void Hazards(string root)
    {
        using (var game = Town(Path.Combine(root, "site.sim"), 6, Place(5)))
        {
            game.SetCommitment(Job(1, 90, period: 0));
            Require(game.ReportHazard(new("fire", "site", 50, "fire", 0, 60, 1, "watch", [Place(5)])), "Setup: fire.");
            var log = To(game, 59);
            Require(log.Any(Looks) && !log.Any(e => e.SiteId == Place(5)), "Nobody looks where it burns.");
            To(game, 90);
            Require(Goal(game).Fulfilled == 1, "After the fire they look there too.");
        }
        using (var game = Town(Path.Combine(root, "storm.sim"), 6, Place(5)))
        {
            game.SetCommitment(Job(1, 90, period: 0));
            Require(game.ReportHazard(new("storm", "global", 50, "storm", 0, 40, 1, "watch")), "Setup: storm.");
            Require(!To(game, 39).Any(Looks) && Goal(game).SearchedAt == null, "Nobody looks for work in a storm.");
            To(game, 90);
            Require(Goal(game).Fulfilled == 1, "After the storm they do.");
        }
        // Where it's dangerous to stay, getting away comes before a small job, and a big one comes before that.
        foreach (int importance in new[] { 1, 100 })
        {
            using var game = Town(Path.Combine(root, $"here-{importance}.sim"), 6, Place(5));
            To(game, 1);
            game.SetCommitment(Job(1, 90, period: 0, importance: importance));
            Require(game.ReportHazard(new("gas", "site", 50, "gas", 1, 40, 1, "watch", ["home"])), "Setup: gas.");
            var step = To(game, 2).First(e => e.Step != null).Step!;
            Require((step.Purpose == "explore") == (importance == 100), $"Importance {importance}: {step.Purpose}.");
        }
    }

    private static void Rumour(string root)
    {
        // Heard to be empty: they go there last.
        for (int i = 0; i < 5; i++)
        {
            string bad = Place(i);
            using var game = Town(Path.Combine(root, $"rumour-{i}.sim"), 5, null, social: true);
            game.RecordSocial(new("rumour", 0, "w0", "see", Subject: bad, Predicate: "availability", Value: "empty", Until: 500));
            game.SetCommitment(Job(1, 400, period: 0));
            var walks = Watch(game, 60).Select(w => w.Place).Where(p => p.StartsWith('p')).ToArray();
            Require(walks.Length == 5 && walks[^1] == bad, $"Without {bad} until the end: {string.Join(" ", walks)}");
        }
    }

    private static void HoldsAnOrder(string root)
    {
        foreach (bool order in new[] { false, true })
        {
            using var game = Town(Path.Combine(root, $"order-{order}.sim"), 6, Place(5), food: 40, execution: "host");
            game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Start: 50)]));
            if (order) Require(game.OpenOrder(new("o1", "w0", "log", 1, "raw", "carve", 1, "done", "home", "guild", 80)), "Setup: order.");
            game.SetCommitment(Job(0, 400, period: 0));
            var log = new List<LifeEvent>();
            for (long t = 1; t <= 40; t++)
            {
                AdvanceResult now;
                do
                {
                    now = game.AdvanceAutonomy(new(t, 64, game.ReadAutonomy(new()).Batch + 1));
                    log.AddRange(now.Events);
                    if (game.ReadAutonomy(new("w0")).Actor is { Waiting: true } m) game.RespondAutonomy(new("w0", m.Step!.Token, true));
                } while (!now.CaughtUp);
            }
            // The order can't start before 50, so they have time to eat.
            Require(!order || log.Any(e => e.Step?.ActionId == "eat"), "Setup: they eat.");
            Require(log.Any(Looks) != order, order ? "Someone with a work order finishes it first." : "Setup: without an order they look.");
        }
    }

    private static string Text(IEnumerable<LifeEvent> log) => string.Join("\n", log.Select(e => $"{e.ActorId} {e.Tick} {e.Kind} {e.SiteId} {e.Step?.Token}"));

    private static void SameAtAnyPace(string root)
    {
        foreach (string? format in Formats)
        {
            string Run(string name, int stride, bool reopen)
            {
                string slot = Path.Combine(root, $"{name}-{format}.sim");
                var game = Town(slot, 20, Place(17), retention: 60, encoding: format, people: 5, food: 30);
                for (int i = 0; i < 5; i++)
                {
                    game.SetCommitment(Job(i, 40 + i, who: $"w{i}", importance: 20 + 15 * i));
                    game.SetCommitment(Job(50 + i, 80, who: $"w{i}", id: "ghost", target: "ghost", importance: 40));
                    if (i % 2 == 1) game.ReportDirection(new($"w{i}", "job", 1, 1, 0, 300, "yard", "desk", "guild", "reported"));
                }
                var log = new List<LifeEvent>();
                for (long t = stride; t <= 6 * Day; t += stride)
                {
                    log.AddRange(To(game, t));
                    if (!reopen) continue;
                    game.Save();
                    game.Dispose();
                    game = EngineSession.Connect(Manifest(format), slot);
                }
                string goals = string.Join("\n", Enumerable.Range(0, 5).Select(i => JsonSerializer.Serialize(game.ReadAutonomy(new($"w{i}")).Actor!.Goals)));
                game.Dispose();
                Require(log.Any(Looks), "Setup: someone looks.");
                return Text(log) + "\n" + goals;
            }
            string whole = Run("whole", 6 * Day, false);
            Require(whole == Run("steps", 1, false), $"{format}: one call and one call per tick differ.");
            Require(whole == Run("reopened", 1, true), $"{format}: closing the game in the middle of a search changes it.");
        }
    }

    private static void Saves(string root)
    {
        static JsonObject Saved(JsonObject save) => save["behavior"]!["autonomy"]!["minds"]!.AsArray()
            .Single(m => (string)m!["profile"]!["actorId"]! == "w0")!["goals"]!.AsArray().Single(g => (string)g!["rule"]!["goalId"]! == "job")!.AsObject();
        foreach (string? format in Formats)
        {
            string slot = Path.Combine(root, $"save-{format}.sim");
            using (var game = Town(slot, 60, null, encoding: format))
            {
                game.SetCommitment(Job(5, 45));
                To(game, 4);
                game.Save();
            }
            SaveEdits.Open(Manifest(format), slot, save =>
            {
                Require(!Saved(save).ContainsKey("searchedAt"), "Nothing is saved before someone looks.");
                Saved(save)["issuedTurn"] = 0;
                Saved(save)["rule"]!["urgency"] = 1;
            });
            using (var game = EngineSession.Connect(Manifest(format), slot))
            {
                To(game, Day + 10);
                game.Save();
                Require(Goal(game).SearchedAt == Day + 5, "Setup: second search.");
            }
            const string Refused = "Invalid commitment search.";
            SaveEdits.Refuse(Manifest(format), slot, Refused, save => Saved(save)["searchedAt"] = 4);
            SaveEdits.Refuse(Manifest(format), slot, Refused, save => Saved(save)["searchedAt"] = 45);
            SaveEdits.Refuse(Manifest(format), slot, Refused, save => Saved(save)["searchedAt"] = Day + 11);
            SaveEdits.Refuse(Manifest(format), slot, Refused, save => Saved(save)["fulfilled"] = Day + 5);
            SaveEdits.Refuse(Manifest(format), slot, Refused, save =>
            {
                Saved(save)["rule"]!["active"] = false;
                Saved(save)["revokedAt"] = Day + 6;
            });
            SaveEdits.Open(Manifest(format), slot, save => Saved(save)["searchedAt"] = 44);
            SaveEdits.Open(Manifest(format), slot, save => Saved(save)["fulfilled"] = 5);
            // A save from before this rule has no such tick. The search starts now.
            SaveEdits.Open(Manifest(format), slot, save => Saved(save).Remove("searchedAt"), game =>
            {
                To(game, Day + 12);
                Require(Goal(game).SearchedAt > Day + 5, "An older save starts a search.");
            });
        }
    }
}
