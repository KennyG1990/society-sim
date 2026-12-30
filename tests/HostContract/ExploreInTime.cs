#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>
/// Someone who explores because of a need comes back in time for a commitment that is worth more (#425).
/// </summary>
internal static class ExploreInTimeContract
{
    private const int Hunger = 3_600;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static HostManifest Manifest(string? encoding = null) =>
        new(1, "explore", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact", CheckpointEncoding = encoding };

    private static string Place(int i) => $"p{i:D2}";

    /// <summary>Roads that aren't given take one tick. Nobody is hungry before <see cref="Hungry"/>, and there is no food anywhere.</summary>
    internal static EngineSession World(string slot, Site[] sites, (string A, string B, int Ticks)[]? roads = null, string? encoding = null, int people = 1, bool food = true, int decay = 0)
    {
        var game = EngineSession.Connect(Manifest(encoding), slot);
        foreach (string need in new[] { "pay", "food", "fun", "joy" }) game.DefineNeed(new(need, 100, need == "food" ? decay : 0));
        foreach (string resource in new[] { "shift", "bread", "toy", "crumb", "board" }) game.DefineResource(new(resource, 100_000));
        game.DefineAction(new("work", 1, "shift", 1, 4, [new("pay", 1)]));
        game.DefineAction(new("haul", 1, "shift", 1, 4, [new("pay", -90), new("joy", 1)]));
        game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 60)]));
        if (food) game.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 60)]));
        if (sites.Any(s => s.Targets.Contains("snack"))) game.DefineAction(new("nibble", 1, "crumb", 1, 1, [new("food", 20)]));
        foreach (string target in sites.SelectMany(s => s.Targets).Distinct())
            game.SupplyTarget(new(target, target switch { "ball" => "toy", "table" or "buffet" => "bread", "snack" or "water" => "crumb", "chess" => "board", _ => "shift" }, 90_000, 1));
        game.SetupAutonomy(new(sites, Retention: 1_000));
        int revision = 0;
        foreach (var (a, b, ticks) in roads ?? [])
            Require(game.ReviseHabitat(new(++revision, "connect", a, b, ticks)) && game.ReviseHabitat(new(++revision, "connect", b, a, ticks)), "Setup: a long road.");
        for (int i = 0; i < people; i++)
        {
            game.BindActor(new($"w{i}", $"w{i}", "person"));
            game.AddNeed(new($"w{i}", "pay", 80));
            game.AddNeed(new($"w{i}", "joy", 100));
            game.EnrollActor(new($"w{i}", "home"));
        }
        return game;
    }

    /// <summary>The bench is next door. The square leads to places nobody has seen.</summary>
    private static EngineSession Town(string slot, int places, int road, bool food = true, string? encoding = null, int people = 1)
    {
        string[] all = [.. Enumerable.Range(0, places).Select(Place)];
        return World(slot, [new("home", ["square", "yard"], []), new("yard", ["home"], ["bench"]), new("square", ["home", .. all], []), .. all.Select(p => new Site(p, ["square"], []))],
            road == 1 ? null : [.. all.Select(p => ("square", p, road))], encoding, people, food);
    }

    internal static long Now(EngineSession game) => game.ReadAutonomy(new()).Tick;

    internal static Mind Who(EngineSession game, string who = "w0") => game.ReadAutonomy(new(who)).Actor!;

    internal static long? Done(EngineSession game, string id = "job") => Who(game).Goals!.Single(g => g.Rule.GoalId == id).Fulfilled;

    internal static List<LifeEvent> To(EngineSession game, long tick)
    {
        var log = new List<LifeEvent>();
        while (Now(game) < tick) log.AddRange(game.AdvanceAutonomy(new(tick, 512, game.ReadAutonomy(new()).Batch + 1)).Events);
        return log;
    }

    internal static string Text(IEnumerable<LifeEvent> log) =>
        string.Join(" ", log.Where(e => e.Kind != "idle").Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}>{e.Step?.Destination}"));

    internal static Commitment Job(long start, int importance, string target = "bench", string id = "job", string action = "work", string who = "w0") =>
        new(who, id, "guild", 1, action, start, start + 5, importance, target, 0);

    /// <summary>They work once at a place, so they know it and the roads that leave from there.</summary>
    internal static void Learn(EngineSession game, string site, string target, string who = "w0")
    {
        long now = Now(game);
        string id = $"see-{site}";
        game.SetCommitment(new(who, id, "guild", 1, "work", now, now + 60, 100, target, 0));
        Require(game.ReportDirection(new(who, id, 1, 1, now, now + 60, site, target, "guild", "observed")), "Setup: directions.");
    }

    /// <summary>They know the bench, are at home and get hungry now.</summary>
    private static long Hungry(EngineSession game)
    {
        Learn(game, "yard", "bench");
        To(game, 10);
        Require(Done(game, "see-yard") == 0 && Who(game) is { Place: "home", Step: null, Sightings.Length: 2 }, "Setup: at home, and they know the bench.");
        game.AddNeed(new("w0", "food", 40));
        return Now(game);
    }

    private static void OnTime(string root) => Explores(root, "time", true, [27, 100]);

    // There is no food in this world at all, so exploring isn't for anything they know of. Then every job comes first.
    private static void NothingHelps(string root) => Explores(root, "nothing", false, [1]);

    private static void Explores(string root, string name, bool food, int[] importances)
    {
        foreach (int importance in importances)
            foreach (int road in new[] { 1, 4, 9 })
                for (int late = 1; late <= 41; late += road == 1 ? 4 : 1)
                {
                    using var game = Town(Path.Combine(root, $"{name}-{importance}-{road}-{late}.sim"), 25, road, food);
                    long now = Hungry(game);
                    game.SetCommitment(Job(now + late - 1, importance));
                    var log = To(game, now + late);
                    string all = $"importance {importance}, road {road}, start by {late}: {Text(log)}";
                    To(game, now + late + 5);
                    Require(Done(game) == now + late - 1, $"On time, {all}");
                    // One tick to the square, two from there to the bench. Each place is there and back.
                    int visits = log.Count(e => e.Kind == "arrived" && e.SiteId!.StartsWith('p'));
                    Require(visits == Math.Max(0, late - 3) / (2 * road), $"They use the time, {visits} places, {all}");
                    Require(log.Count(e => e.Kind == "arrived" && e.SiteId == "square") == (late < 3 ? 0 : visits + 1), $"They don't set off just to turn back, {all}");
                }
    }

    private static void NeedFirst(string root)
    {
        // Worth less than the hunger, or not possible: they explore as if there were no job.
        foreach (int road in new[] { 1, 4 })
            foreach (int late in new[] { 6, 17, 30 })
            {
                string? without = null;
                foreach (var (importance, action) in new[] { (1, ""), (26, "work"), (100, "haul") })
                {
                    using var game = Town(Path.Combine(root, $"need-{road}-{late}-{action}.sim"), 25, road);
                    long now = Hungry(game);
                    // Work went well there once, so it counts a third more. It also pays a little.
                    Require((26 * 100 + 39) * 4 / 3 < Hunger - 12 && (27 * 100 + 39 - 12) * 4 / 3 > Hunger, "Setup: 26 is less than the hunger, 27 is more.");
                    game.SetCommitment(action == "" ? Job(now + 10_000, 1) : Job(now + late - 1, importance, action: action));
                    string log = Text(To(game, now + late - 2));
                    without ??= log;
                    Require(log == without && log.Contains("explore"), $"{action} {importance}, road {road}, start by {late}:\n{log}\n{without}");
                }
            }
    }

    private static void OtherSide(string root)
    {
        // The nearest unseen place is five ticks away. There is one at six, behind the bench. From there it's three to the bench, from the other one it's eight.
        for (int late = 5; late <= 18; late++)
        {
            using var game = World(Path.Combine(root, $"side-{late}.sim"), [new("home", ["yard", "lane"], []), new("yard", ["home", "behind"], ["bench"]), new("lane", ["home", "far"], ["stall"]),
                new("behind", ["yard"], []), new("far", ["lane"], [])], [("home", "yard", 3), ("yard", "behind", 3), ("lane", "far", 4)]);
            Learn(game, "yard", "bench");
            To(game, 20);
            Learn(game, "lane", "stall");
            To(game, 40);
            Require(Done(game, "see-yard") == 0 && Done(game, "see-lane") == 20 && Who(game) is { Place: "home", Step: null, Sightings.Length: 3 }, "Setup: they know both sides.");
            game.AddNeed(new("w0", "food", 40));
            game.SetCommitment(Job(40 + late - 1, 100));
            var log = To(game, 40 + late);
            string? first = log.FirstOrDefault(e => e.Kind == "arrived" && e.SiteId is "far" or "behind")?.SiteId;
            To(game, 40 + late + 5);
            Require(Done(game) == 40 + late - 1, $"On time, start by {late}: {Text(log)}");
            Require(first == (late < 9 ? null : late < 13 ? "behind" : "far"), $"Start by {late}, first {first}: {Text(log)}");
        }
    }

    private static void FartherCounts(string root)
    {
        // The nearest unseen place is five ticks away, but only the one at six leaves time for work. So looking there is worth 3,594.
        // Playing in the hut next door is worth 3,599 minus what it costs.
        foreach (int cost in new[] { 4, 5, 6, 10 })
        {
            using var game = World(Path.Combine(root, $"cost-{cost}.sim"), [new("home", ["yard", "lane", "hut"], []), new("yard", ["home", "behind"], ["bench"]), new("lane", ["home", "far"], ["stall"]),
                new("behind", ["yard"], []), new("far", ["lane"], []), new("hut", ["home"], ["chess", "mat"])], [("home", "yard", 3), ("yard", "behind", 3), ("lane", "far", 4)]);
            game.DefineAction(new("match", 1, "board", 1, 1, [new("fun", 60)]) { Cost = cost });
            Learn(game, "yard", "bench");
            To(game, 40);
            Learn(game, "lane", "stall");
            To(game, 80);
            Learn(game, "hut", "mat");
            To(game, 120);
            Require(Who(game) is { Place: "home", Step: null, Sightings.Length: 4 }, "Setup: they know both sides and the hut.");
            game.AddNeed(new("w0", "food", 40));
            game.AddNeed(new("w0", "fun", 40));
            game.SetCommitment(Job(129, 100));
            var log = To(game, 135);
            Require(log.First(e => e.Kind != "idle").Step!.Destination == (cost <= 5 ? "hut" : "yard"), $"Playing costs {cost}: {Text(log)}");
            Require(Done(game) == 129, $"On time, playing costs {cost}: {Text(log)}");
        }
    }

    private static void NeverStuck(string root)
    {
        // The only place nobody has seen is a farm. Work is next door every 20 ticks, takes four and is worth more than any hunger.
        // A farm more than eight ticks from work never fits in between. They wait as long as they have anything left, and go once they have nothing.
        foreach (int way in new[] { 3, 7, 8, 9, 30 })
            foreach (var (food, decay) in new[] { (0, 0), (1, 0), (40, 0), (40, 1) })
            {
                using var game = World(Path.Combine(root, $"farm-{way}-{food}-{decay}.sim"), [new("home", ["yard", "farm"], []), new("yard", ["home"], ["bench"]), new("farm", ["home"], [])], [("home", "farm", way)], decay: decay);
                Learn(game, "yard", "bench");
                To(game, 10);
                game.AddNeed(new("w0", "food", food));
                game.SetCommitment(Job(12, 100) with { Period = 20 });
                var log = To(game, 210);
                long? gone = log.FirstOrDefault(e => e.Kind == "arrived" && e.SiteId == "farm")?.Tick;
                string all = $"{way} to the farm, food {food}, decay {decay}: {Text(log)}";
                Require(food > 0 || gone == 10 + way, $"Someone starving goes at once, {all}");
                Require(food == 0 || way > 7 || gone == 18 + way, $"They go after work if it fits, {all}");
                Require(food == 0 || way <= 7 || (decay == 0 ? gone == null : gone is > 50 and < 150), $"If it never fits, they wait until they have nothing left, {all}");
            }
    }

    private static void SmallNeedAtZero(string root)
    {
        // They're hungry, and have nothing left of a second need that matters less. Nothing they know helps either of them.
        // With a third one nothing in the world helps, so having nothing left of it makes no difference.
        foreach (string need in new[] { "none", "tea", "gold" })
        {
            using var game = World(Path.Combine(root, $"small-{need}.sim"), [new("home", ["yard", "farm"], []), new("yard", ["home"], ["bench"]), new("farm", ["home"], [])], [("home", "farm", 9)]);
            game.DefineNeed(new("tea", 50, 0));
            game.DefineNeed(new("gold", 50, 0));
            game.DefineAction(new("brew", 1, "bread", 1, 1, [new("tea", 20)]));
            Learn(game, "yard", "bench");
            To(game, 10);
            game.AddNeed(new("w0", "food", 40));
            if (need != "none") game.AddNeed(new("w0", need, 0));
            game.SetCommitment(Job(12, 100) with { Period = 20 });
            var log = To(game, 210);
            long? gone = log.FirstOrDefault(e => e.Kind == "arrived" && e.SiteId == "farm")?.Tick;
            Require(gone == (need == "tea" ? 19 : null), $"They only go at once for tea, {need}: {Text(log)}");
        }
    }

    private static void SmallerNeed(string root)
    {
        // They could play at home. Looking for food is worth more, but there's no time for it before work.
        foreach (int late in new[] { 2, 3 })
        {
            using var game = World(Path.Combine(root, $"play-{late}.sim"), [new("home", ["square", "yard"], ["ball"]), new("yard", ["home"], ["bench"]), new("square", ["home", "p00"], []), new("p00", ["square"], [])]);
            long now = Hungry(game);
            game.AddNeed(new("w0", "fun", 60));
            game.SetCommitment(Job(now + late - 1, 100));
            var log = To(game, now + late + 5);
            Require(log.First(e => e.Kind != "idle").Kind == (late == 2 ? "act" : "explore"), $"Start by {late}: {Text(log)}");
            Require(Done(game) == now + late - 1, $"On time, start by {late}: {Text(log)}");
        }
    }

    private static void GoingHome(string root)
    {
        // They finish at the mill, six ticks from home. The next job is at the gate, one tick from the mill and seven from home.
        // Going home and back takes 13. If they can start at most one tick late, they leave home seven ticks before the window opens.
        // They only go home if they get there before that.
        foreach (int slack in new[] { 1, 8 })
            for (int late = 9; late <= 40; late += late < 16 ? 1 : 8)
                {
                    using var game = World(Path.Combine(root, $"home-{slack}-{late}.sim"), [new("home", ["mill"], []), new("mill", ["home", "gate"], ["wheel"]), new("gate", ["mill"], ["bench"])], [("home", "mill", 6)]);
                    Learn(game, "mill", "wheel");
                    To(game, 20);
                    Learn(game, "gate", "bench");
                    To(game, 50);
                    Require(Done(game, "see-mill") == 0 && Done(game, "see-gate") == 20 && Who(game) is { Place: "home", Step: null }, "Setup: they know the way.");
                    game.SetCommitment(Job(50, 100, "wheel", "first") with { End = 60 });
                    game.SetCommitment(Job(60 + late - slack, 10) with { End = 60 + late + 4 });
                    var log = To(game, 60 + late + 5);
                    Require(log.Any(e => e.Tick == 60 && e.SiteId == "mill") && Done(game, "first") == 50, $"Setup: done at the mill at 60: {Text(log)}");
                    Require(Done(game) == 60 + late - slack, $"On time, slack {slack}, start by {late}: {Text(log)}");
                    Require(log.Any(e => e.Kind == "arrived" && e.SiteId == "home" && e.Tick is > 60 && e.Tick < 60 + late) == late >= 14, $"Home only if there is time, slack {slack}, start by {late}: {Text(log)}");
                    Require(late < 14 || log.Last(e => e.Kind == "seek" && e.SiteId == "home").Tick == Math.Max(66, 60 + late - slack - (slack < 7 ? 7 : 0)), $"They leave home when they have to, slack {slack}, start by {late}: {Text(log)}");
                }
    }

    private static void SameAtAnyPace(string root) => AtAnyPace(root, (slot, format) =>
    {
        var game = Town(slot, 12, 3, encoding: format, people: 5);
        for (int i = 0; i < 5; i++)
        {
            Learn(game, "yard", "bench", $"w{i}");
            game.AddNeed(new($"w{i}", "food", 10 + 15 * i));
            game.SetCommitment(new($"w{i}", "job", "guild", 1, "work", 20 + 3 * i, 26 + 4 * i, 30 + 15 * i, "bench", 40));
        }
        return game;
    }, e => e.Kind == "explore");

    /// <summary>Five people for 240 ticks: in one call, in one call per tick, and closed and opened again after every tick.</summary>
    internal static void AtAnyPace(string root, Func<string, string?, EngineSession> make, Func<LifeEvent, bool> needed)
    {
        foreach (string? format in new[] { null, "br1", "br2" })
        {
            string Run(string name, int stride, bool reopen)
            {
                string slot = Path.Combine(root, $"{name}-{format}.sim");
                var game = make(slot, format);
                var log = new List<LifeEvent>();
                for (long t = stride; t <= 240; t += stride)
                {
                    log.AddRange(To(game, t));
                    if (!reopen) continue;
                    game.Save();
                    game.Dispose();
                    game = EngineSession.Connect(Manifest(format), slot);
                }
                string goals = string.Join("\n", Enumerable.Range(0, 5).Select(i => JsonSerializer.Serialize(Who(game, $"w{i}").Goals)));
                game.Dispose();
                Require(log.Any(needed), "Setup: it never happens.");
                return string.Join(" ", log.Select(e => $"{e.Tick}:{e.ActorId}:{e.Kind}@{e.SiteId}>{e.Step?.Destination}")) + "\n" + goals;
            }
            string whole = Run("whole", 240, false);
            Require(whole == Run("steps", 1, false), $"{format}: one call and one call per tick differ.");
            Require(whole == Run("reopened", 1, true), $"{format}: closing the game changes it.");
        }
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("on time", OnTime), ("nothing helps", NothingHelps), ("need first", NeedFirst), ("other side", OtherSide),
        ("farther counts", FartherCounts), ("never stuck", NeverStuck), ("small need at zero", SmallNeedAtZero), ("smaller need", SmallerNeed), ("going home", GoingHome), ("same at any pace", SameAtAnyPace)
    ];

    public static void Check(string directory)
    {
        System.Threading.Tasks.Parallel.ForEach(Sections, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, section =>
        {
            string root = Path.Combine(directory, "explore-" + section.Name.Replace(' ', '-'));
            Directory.CreateDirectory(root);
            section.Run(root);
        });
        Console.WriteLine("PASS: ExploreInTime (#425)");
    }
}
