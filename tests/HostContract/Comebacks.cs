#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>What was gone when they looked can be there again. They wonder about it, and learn how long it takes (#784, #779).</summary>
internal static class ComebacksContract
{
    private const string Who = "ann";

    internal static void Check(string directory)
    {
        Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 2 }, TheRoadOpens, TheRoadStaysClosed, TheGateAtNight, TheOtherWayRound, FullAgain, TooLittleIsLikeNothing, WhenToComeBack, NeverAgain, OneOfMany, NotForNothing, KnownFromElsewhere, () => OldSave(directory), () => SameLife(directory), () => BrokenSaves(directory));
        Console.WriteLine("PASS: #784 what was gone can be there again");
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    /// <summary>Home with a well, then a road of some places, then the inn. Food and water fall by 1 a tick.</summary>
    private static EngineSession Road(int keeps, string who = Who, int between = 1, string? slot = null)
    {
        var game = EngineSession.Connect(new(1, "road", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "regions"]), slot);
        foreach (var (does, need, gives) in new[] { ("drink", "water", 40), ("eat", "food", 50) }) { game.DefineNeed(new(need, 100, 1)); game.DefineResource(new(does, 1_000_000)); game.DefineAction(new(does, 1, does, 1, 1, [new(need, gives)])); game.SupplyTarget(new(does, does, 900_000, 1)); }
        string[] row = ["home", .. Enumerable.Range(1, between).Select(i => "gate" + i), "inn"];
        game.SetupAutonomy(new([.. row.Select((s, i) => new Site(s, [.. new[] { i - 1, i + 1 }.Where(n => n >= 0 && n < row.Length).Select(n => row[n])], s == "home" ? ["drink"] : s == "inn" ? ["eat"] : []))], Retention: keeps));
        Join(game, who); return game;
    }

    private static void Join(EngineSession game, string who)
    {
        game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "food", 70)); game.AddNeed(new(who, "water", 70)); game.EnrollActor(new(who, "home", 70));
    }

    private static List<LifeEvent> Play(EngineSession game, long until, Action<long>? each = null)
    {
        var log = new List<LifeEvent>();
        while (game.ReadAutonomy(new()) is var now && now.Tick < until) { each?.Invoke(now.Tick); log.AddRange(game.AdvanceAutonomy(new(now.Tick + 1, 256, now.Batch + 1)).Events); }
        return log;
    }

    private static int Did(IEnumerable<LifeEvent> log, string action) => log.Count(e => e.Kind == "completed" && e.Step?.ActionId == action);

    // The four ways in which a way can close: a passage, the map, a border, and a border on a map that has changed.
    private static Action<long, bool> Gate(EngineSession game, string how, string gate = "gate1")
    {
        int revision = 0; if (how == "border") game.DefineRegion(new("def", 0, "inn land", SiteIds: ["inn"]));
        return (t, open) =>
        {
            revision++;
            if (how == "passage") Require(game.SetPassage(new(gate, "inn", open, revision)), "Setup"); else if (how == "map") Require(game.ReviseHabitat(new(revision, open ? "connect" : "disconnect", gate, "inn")), "Setup");
            else game.SetRegionPolicy(new($"pol{revision}", t, "inn land", GateTransit: !open, AllowNeutralAccess: false));
        };
    }

    private static long[] Knocks(IEnumerable<LifeEvent> log, string gate = "gate1", long after = 30) => [.. log.Where(e => e.Kind == "arrived" && e.Step?.Destination == gate && e.Tick > after).Select(e => e.Tick)];

    // They see for themselves that the road to the inn is closed. When it opens again, they find out, however good their memory is (#779).
    private static void TheRoadOpens()
    {
        foreach (string how in new[] { "passage", "map", "border" }) foreach (int keeps in new[] { 60, 5_000 }) for (int p = 0; p < 6; p++)
        {
            using var game = Road(keeps, "p" + p); var set = Gate(game, how); var log = Play(game, 700, t => { if (t is 43 or 200) set(t, t == 200); }); var meals = log.Where(e => e.Kind == "completed" && e.Step?.ActionId == "eat").Select(e => e.Tick).ToArray();
            Require(meals.Count(t => t > 200) > 5, $"{how}, they remember for {keeps}: meals at {string.Join(" ", meals)}, at the gate at {string.Join(" ", Knocks(log))}");
        }
    }

    // It never opens again. They look less and less often, and still drink in between.
    private static void TheRoadStaysClosed()
    {
        using var game = Road(5_000); var set = Gate(game, "passage"); var log = Play(game, 2_000, t => { if (t == 30) set(t, false); }); var at = Knocks(log, after: 40); var waits = at.Zip(at.Skip(1), (a, b) => b - a).ToArray();
        Require(at.Length is > 5 and < 12 && waits.Skip(1).Zip(waits.Skip(2)).All(w => w.Second >= 2 * w.First - 6) && Did(log.Where(e => e.Tick > 1_900), "drink") > 0, $"At the gate at {string.Join(" ", at)}.");
        Require(game.ReadAutonomy(new(Who)).Actor!.Sightings.Single(s => s.SiteId == "gate1").Missing is [{ To: "inn", TargetId: null, Since: < 50 }], "They know since when.");
    }

    // It closes every night. They find out how long that takes at most, and no longer go there earlier than that.
    private static void TheGateAtNight()
    {
        int early = 0, meals = 0;
        for (int p = 0; p < 6; p++)
        {
            using var game = Road(5_000, "p" + p); var set = Gate(game, "passage"); var log = Play(game, 1_200, t => { if (t % 100 is 60 or 0 && t > 0) set(t, t % 100 == 0); }); meals += Did(log, "eat");
            Require(game.ReadAutonomy(new("p" + p)).Actor!.Comebacks is [{ ResourceId: null, Within: > 0 and <= 70, Units: 1 }], "They know how long the gate is closed at most."); early += Knocks(log, after: 600).Count(t => t % 100 > 60);
        }
        Require(meals > 6 * 20 && early < 6 * 16, $"{meals} meals, {early} times at the gate at night.");
    }

    // There's another way to the inn, so they've no reason to look at the closed one.
    private static void TheOtherWayRound()
    {
        using var game = Road(5_000); var set = Gate(game, "passage"); int map = 0; Require(game.ReviseHabitat(new(++map, "add", "path")), "Setup"); foreach (var (from, to) in new[] { ("home", "path"), ("path", "home"), ("path", "inn"), ("inn", "path") }) Require(game.ReviseHabitat(new(++map, "connect", from, to, 6)), "Setup");
        var log = Play(game, 1_000, t => { if (t != 30) return; set(t, false); Require(game.SetPassage(new("inn", "gate1", false, 1)), "Setup"); }); Require(Did(log, "eat") > 12 && Knocks(log, after: 120).Length == 0, $"{Did(log, "eat")} meals, at the gate at {string.Join(" ", Knocks(log))}.");
    }

    /// <summary>Home with nothing, and bushes around it, one tick away each. Food falls by 1 a tick, and one berry is 45. The bushes in Empty have nothing when they start.</summary>
    private static EngineSession Bushes(int count, int keeps = 5_000, string who = Who, int[]? empty = null, int food = 60, int units = 1, string? slot = null, string name = "bushes", int far = 1)
    {
        var game = EngineSession.Connect(new(1, name, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot); game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("berry", 1_000)); game.DefineAction(new("eat", 1, "berry", units, 1, [new("food", 45)]));
        for (int i = 0; i < count; i++) game.SupplyTarget(new("b" + i, "berry", empty?.Contains(i) == true ? 0 : units, 1));
        game.SetupAutonomy(new([new("home", [.. Enumerable.Range(0, count).Select(i => "s" + i)], []), .. Enumerable.Range(0, count).Select(i => new Site("s" + i, ["home"], ["b" + i]))], Retention: keeps));
        if (far > 1) for (int i = 0; i < count; i++) { game.ReviseHabitat(new(2 * i + 1, "connect", "home", "s" + i, far)); game.ReviseHabitat(new(2 * i + 2, "connect", "s" + i, "home", far)); }
        game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "food", food)); game.EnrollActor(new(who, "home", 70)); return game;
    }

    /// <summary>Each bush has berries again so long after somebody has eaten there.</summary>
    private static List<LifeEvent> Seasons(EngineSession game, long until, Func<int, long> back, int units = 1)
    {
        var log = new List<LifeEvent>(); var again = new List<(long At, int Bush)>(); var revision = new Dictionary<int, int>();
        for (long t = game.ReadAutonomy(new()).Tick + 1; t <= until; t++)
        {
            foreach (var x in again.Where(x => x.At <= t).ToArray()) { again.Remove(x); revision[x.Bush] = revision.GetValueOrDefault(x.Bush, 1) + 1; game.SupplyTarget(new("b" + x.Bush, "berry", units, revision[x.Bush])); }
            var now = Play(game, t); log.AddRange(now); foreach (var e in now) if (e.Kind == "completed" && e.Step?.TargetId is { } at) { int bush = int.Parse(at[1..]); if (back(bush) is > 0 and var time) again.Add((t + time, bush)); }
        }
        return log;
    }

    // Three bushes, and each takes 80 ticks. Whoever thinks that empty once is empty for good starves next to them.
    private static void FullAgain()
    {
        foreach (int keeps in new[] { 50, 5_000 }) for (int p = 0; p < 6; p++)
        {
            using var game = Bushes(3, keeps, "p" + p); var log = Seasons(game, 900, _ => 80); Require(Did(log, "eat") >= 17 && log.Any(e => e.Kind == "completed" && e.Tick > 780), $"They remember for {keeps}: {Did(log, "eat")} berries.");
        }
    }

    // A meal takes two berries. Whether there's one left or none is the same to them.
    private static void TooLittleIsLikeNothing()
    {
        using var game = Bushes(2, units: 2); Play(game, 60); int eaten = 0; for (int i = 0; i < 2; i++) if (game.ReadAutonomy(new(Who)).Actor!.Sightings.Any(s => s.SiteId == "s" + i)) { eaten++; game.SupplyTarget(new("b" + i, "berry", 1, 2)); }
        Require(eaten == 2, "Setup: they know both."); Play(game, 260); Require(game.ReadAutonomy(new(Who)).Actor!.Comebacks == null, "One berry is no meal."); for (int i = 0; i < 2; i++) game.SupplyTarget(new("b" + i, "berry", 2, 3)); long since = game.ReadAutonomy(new()).Tick; var log = Play(game, since + 400);
        Require(Did(log, "eat") > 0 && game.ReadAutonomy(new(Who)).Actor!.Comebacks is [{ ResourceId: "berry", Units: 3 }], $"They notice that there are two again: {Did(log, "eat")} {string.Join(" ", game.ReadAutonomy(new(Who)).Actor!.Comebacks?.Select(c => c.ToString()) ?? [])}");
    }

    // One bush, a long way off. They learn how long it takes, and then they're there soon after it's full and not every few ticks before.
    private static void WhenToComeBack()
    {
        using var game = Bushes(1, far: 5, food: 100); var log = Seasons(game, 3_000, _ => 70); var eats = log.Where(e => e.Kind == "completed").Select(e => e.Tick).ToArray(); int vain = Knocks(log, "s0", 600).Length - eats.Count(t => t > 600);
        Require(eats.Length > 25 && eats.Zip(eats.Skip(1), (a, b) => b - a).Skip(5).All(w => w is >= 70 and < 100) && vain * 4 < eats.Length, $"{eats.Length} berries, {vain} ways in vain after the first 600 ticks.");
        Require(game.ReadAutonomy(new(Who)).Actor!.Comebacks is [{ Within: >= 69 and < 100 }], "They know about how long it takes.");
    }

    // Nothing ever grows again. They don't walk back and forth between the bushes for good.
    private static void NeverAgain()
    {
        using var game = Bushes(4); var log = Seasons(game, 4_000, _ => 0); Require(Did(log, "eat") == 4 && log.Count(e => e.Kind == "arrived" && e.Tick is > 1_000 and <= 2_000) is var early && log.Count(e => e.Kind == "arrived" && e.Tick > 3_000) is var late && late <= early && early < 100, $"Steps: {log.Count(e => e.Kind == "arrived" && e.Tick is > 1_000 and <= 2_000)} at first, {log.Count(e => e.Kind == "arrived" && e.Tick > 3_000)} later.");
    }

    // Every other bush never has berries again. They go by the ones that do, and that doesn't fool them for long with the others.
    private static void OneOfMany()
    {
        using var game = Bushes(8); var log = Seasons(game, 2_000, b => b % 2 == 0 ? 60 : 0); // If they're hungry and nothing is due, they do look at the others. But they no longer count on them.
        int dead = log.Count(e => e.Kind == "arrived" && e.Tick > 1_000 && e.Step is { Purpose: "seek", Destination: "s1" or "s3" or "s5" or "s7" }); Require(Did(log, "eat") > 38 && dead <= 1, $"{Did(log, "eat")} berries. {dead} times they count on a bush that never has any.");
    }

    // The empty well is no use for somebody who's hungry, so they don't look whether it's full again.
    private static void NotForNothing()
    {
        using var game = EngineSession.Connect(new(1, "yard", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); foreach (var (does, need) in new[] { ("drink", "water"), ("eat", "food") }) { game.DefineNeed(new(need, 100, need == "food" ? 1 : 0)); game.DefineResource(new(does, 1_000)); game.DefineAction(new(does, 1, does, 1, 1, [new(need, 40)])); game.SupplyTarget(new(does, does, 1, 1)); }
        game.SetupAutonomy(new([new("home", ["well", "stall"], []), new("well", ["home"], ["drink"]), new("stall", ["home"], ["eat"])], Retention: 5_000)); game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, "food", 40)); game.AddNeed(new(Who, "water", 100)); game.EnrollActor(new(Who, "home", 70));
        Play(game, 1); game.SetCommitment(new(Who, "sip", "guild", 1, "drink", 1, 20, 90, "drink")); Play(game, 60); Require(game.ReadAutonomy(new(Who)).Actor!.Sightings.Count(s => s.Targets.Any(t => t.Available == 0)) == 2, "Setup: they've used up both.");
        var log = Play(game, 1_000); Require(Knocks(log, "well", 20).Length == 0 && Knocks(log, "stall", 20).Length > 4, $"{Knocks(log, "well", 20).Length} times at the well, {Knocks(log, "stall", 20).Length} times at the stall.");
    }

    // What they've seen at one bush they expect of every bush. The second one was empty when they came, and it's full again just when the first would be.
    private static void KnownFromElsewhere()
    {
        using var game = Bushes(2, far: 5, food: 100); long t = 0; void To(long until) { Play(game, t = until); } To(120); Require(Did([], "eat") == 0 && game.ReadAutonomy(new(Who)).Actor!.Sightings.Count(s => s.SiteId != "home") == 2, "Setup: they know both.");
        game.SupplyTarget(new("b0", "berry", 1, 2)); To(500); var known = game.ReadAutonomy(new(Who)).Actor!; Require(known.Comebacks is [{ ResourceId: "berry" }], "Setup: they've seen one come back."); game.SupplyTarget(new("b1", "berry", 1, 2)); long wait = known.Comebacks[0].Within; var log = Play(game, 500 + 2 * wait + 20);
        Require(Did(log, "eat") == 1 && log.Where(e => e.Kind == "completed").All(e => e.Step!.TargetId == "b1"), $"They look at the other one within {wait} ticks or so.");
    }

    // Saves from before don't say since when something has been missing. They open, and then people begin to wonder.
    private static void OldSave(string directory)
    {
        string slot = Path.Combine(directory, "old.sim"); var world = new HostManifest(1, "bushes", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]); using (var game = Bushes(3, slot: slot)) { Play(game, 300); game.Save(); }
        SaveEdits.Open(world, slot, x => { foreach (var s in x["behavior"]!["autonomy"]!["minds"]![0]!["sightings"]!.AsArray()) s!.AsObject().Remove("missing"); }, game => { for (int i = 0; i < 3; i++) game.SupplyTarget(new("b" + i, "berry", 1, 2)); Require(Did(Play(game, 700), "eat") > 0, "They look again."); });
    }

    // However big the steps are, however little is done at once, and whether it's saved in between: it's the same life.
    private static void SameLife(string directory)
    {
        var lives = new List<string>();
        foreach (var (step, budget, save) in new[] { (1, 256, false), (7, 1, false), (1, 1, true), (40, 3, true) })
        {
            string slot = Path.Combine(directory, $"same-{step}-{budget}-{save}.sim"); var game = Bushes(3, slot: slot); long batch = 0, t = 0; var log = new List<string>(); int revision = 1;
            while (t < 480)
            {
                long next = Math.Min(t + step, (t / 80 + 1) * 80); for (bool caught = false; !caught;) { var r = game.AdvanceAutonomy(new(next, budget, ++batch)); caught = r.CaughtUp; log.AddRange(r.Events.Select(e => $"{e.Tick}{e.Kind}{e.Step?.Destination}{e.Step?.TargetId}")); }
                t = next; if (t % 80 == 0) { revision++; for (int i = 0; i < 3; i++) game.SupplyTarget(new("b" + i, "berry", 1, revision)); }
                if (save && t % 80 == 0) { game.Save(); game.Dispose(); game = EngineSession.Connect(new(1, "bushes", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot); }
            }
            lives.Add(string.Join(" ", log) + System.Text.Json.JsonSerializer.Serialize(game.ReadAutonomy(new(Who)).Actor, EngineSession.Json)); Require(game.ReadAutonomy(new(Who)).Actor!.Comebacks != null, "Setup: they've seen something come back."); game.Dispose();
        }
        Require(lives.Distinct().Count() == 1, "The same life each time.");
    }

    private static void BrokenSaves(string directory)
    {
        const string Gone = "Invalid memory of what was missing.", Back = "Invalid memory of what came back.";
        static JsonNode Mind(JsonObject save) => save["behavior"]!["autonomy"]!["minds"]![0]!; static JsonObject Known(JsonObject save, int i = 0) => Mind(save)["comebacks"]![i]!.AsObject(); static JsonNode Seen(JsonObject save, string site) => Mind(save)["sightings"]!.AsArray().Single(s => (string)s!["siteId"]! == site)!;
        // A way that was closed, opened and closed again. A bush that was empty, had berries again and is empty again.
        string road = Path.Combine(directory, "road.sim"), bush = Path.Combine(directory, "bush.sim"); HostManifest World(string name, params string[] more) => new(1, name, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", .. more]);
        using (var game = Road(5_000, slot: road)) { var set = Gate(game, "passage"); Play(game, 700, t => { if (t is 43 or 200 or 400) set(t, t == 200); }); game.Save(); }
        using (var game = Bushes(1, slot: bush)) { Seasons(game, 100, _ => 60); Play(game, 400); game.Save(); }
        foreach (var (slot, world, site) in new[] { (road, World("road", "regions"), "gate1"), (bush, World("bushes"), "s0") })
        {
            bool way = slot == road; void Refuse(Action<JsonObject> edit, string why = Back) => SaveEdits.Refuse(world, slot, why, edit);
            var x = SaveEdits.Read(slot); Require(Mind(x)["comebacks"]!.AsArray().Count == 1 && (Known(x)["resourceId"] == null) == way && Seen(x, site)["missing"]!.AsArray().Count == 1 && (Seen(x, site)["missing"]![0]!["to"] != null) == way, "Setup: one thing came back, and is gone again."); using (var again = EngineSession.Connect(world, slot)) Require(again.ReadAutonomy(new(Who)).Actor!.Comebacks is [_], "It opens as it is.");
            Refuse(e => Mind(e)["comebacks"] = new JsonArray()); Refuse(e => Known(e)["within"] = 0); Refuse(e => Known(e)["units"] = 0); Refuse(e => Known(e)["at"] = 701); Refuse(e => Known(e)["at"] = -1); Refuse(e => Known(e)["within"] = (long)Known(e)["at"]! + 1); Refuse(e => Known(e)["resourceId"] = "moon"); Refuse(e => Mind(e)["comebacks"]!.AsArray().Add(Known(e).DeepClone()));
            if (way) Refuse(e => Known(e)["units"] = 2); JsonObject Missing(JsonObject x) => Seen(x, site)["missing"]![0]!.AsObject();
            Refuse(e => Seen(e, site)["missing"] = new JsonArray(), Gone); Refuse(e => Missing(e)["since"] = -1, Gone); Refuse(e => Missing(e)["since"] = (long)Seen(e, site)["tick"]! + 1, Gone); Refuse(e => Seen(e, site)["missing"]!.AsArray().Add(Missing(e).DeepClone()), Gone);
            Refuse(e => Missing(e)[way ? "to" : "targetId"] = "nowhere", Gone); Refuse(e => Missing(e)[way ? "targetId" : "to"] = "home", Gone); Refuse(e => Missing(e).Remove(way ? "to" : "targetId"), Gone);
        }
    }

    internal static void Show()
    {
        foreach (string how in new[] { "passage", "border", "map", "danger" }) foreach (int between in new[] { 1 }) foreach (int keeps in new[] { 60, 5_000 }) foreach (string kind in new[] { "opens", "stays closed", "every night" })
        {
            int meals = 0, drinks = 0, knocks = 0, first = 0, fed = 0, empty = 0; string tale = "";
            for (int p = 0; p < 20; p++)
            {
                string who = "p" + p; using var game = Road(keeps, who, between); int revision = 0; string gate = "gate" + between; var zero = 0; if (how == "border") { game.DefineRegion(new("def", 0, "inn land", SiteIds: ["inn"])); }
                var log = Play(game, 1_200, t =>
                {
                    if (game.ReadBehavior(new(who)).Levels!.Single(l => l.NeedId == "food").Level == 0) zero++;
                    bool? open = kind switch { "opens" => t == 30 ? false : t == 200 ? true : null, "stays closed" => t == 30 ? false : null, _ => t % 100 == 60 ? false : t % 100 == 0 && t > 0 ? true : null };
                    if (open is not { } now) return; revision++;
                    if (how == "passage") Require(game.SetPassage(new(gate, "inn", now, revision)), "Setup");
                    else if (how == "border") game.SetRegionPolicy(new($"pol{revision}", t, "inn land", GateTransit: !now, AllowNeutralAccess: false));
                    else if (how == "map") Require(game.ReviseHabitat(new(revision, now ? "connect" : "disconnect", gate, "inn")), "Setup");
                    else Require(game.ReportHazard(new("inn", "site", now ? 0 : 90, "fire", t, revision, "game", ["inn"], !now)), "Setup");
                });
                meals += Did(log, "eat"); drinks += Did(log, "drink"); empty += zero; knocks += log.Count(e => e.Kind == "arrived" && e.Step?.Destination == gate && e.Tick > 30);
                var next = log.FirstOrDefault(e => e.Kind == "completed" && e.Step?.ActionId == "eat" && e.Tick > 200); if (next != null) { fed++; first += (int)next.Tick - 200; }
                if (p == 0) tale = string.Join(" ", log.Where(e => e.Kind == "arrived" && e.Step?.Destination == gate && e.Tick > 30).Take(14).Select(e => e.Tick)) + " | " + System.Text.Json.JsonSerializer.SerializeToNode(game.ReadAutonomy(new(who)).Actor, EngineSession.Json)?["comebacks"]?.ToJsonString() + " | " + string.Join(" ", log.Where(e => e.Kind == "completed" && e.Tick is > 90 and < 200).Take(12).Select(e => e.Tick + e.Step!.ActionId));
            }
            Console.WriteLine($"{how}, remember {keeps}, {kind}: {meals} meals, {drinks} drinks, {knocks} times at the gate, food at 0 for {empty}, {fed} ate after 200, on average {first / Math.Max(1, fed)} later. {tale}");
        }
    }
}
