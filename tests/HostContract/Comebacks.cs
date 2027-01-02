#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>What was gone when they looked can be there again. They wonder about it, and learn how long it takes (#784, #779).</summary>
internal static class ComebacksContract
{
    private const string Who = "ann";

    internal static void Check(string directory)
    {
        Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 2 }, TheRoadOpens, TheRoadStaysClosed, TheGateAtNight, TheOtherWayRound, ALongWayToAnEmptyBush, AllTheWay, OnlyQuickOnce, WhatTheyCanDoWithIt, WhatTheySee, NotForThem, HowLongTheRoadWas, OnToTheNextStall, BetterThanCrumbs, FullAgain, TooLittleIsLikeNothing, WhenToComeBack, NeverAgain, OneOfMany, NotForNothing, KnownFromElsewhere, EachKindByItself, ManyKinds, OnlyACopy, () => OldSave(directory), () => SameLife(directory), () => BrokenSaves(directory));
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
        Require(at.Length is > 8 and < 20 && waits.Skip(1).Zip(waits.Skip(2)).All(w => 2 * w.Second >= 3 * w.First - 8) && Did(log.Where(e => e.Tick > 1_900), "drink") > 0, $"At the gate at {string.Join(" ", at)}.");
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
        // They'd like some music as well, and there's none anywhere. That's no reason to look at the gate either.
        game.DefineNeed(new("music", 100, 1)); game.DefineResource(new("harp", 10)); game.DefineAction(new("play", 1, "harp", 1, 1, [new("music", 50)])); game.AddNeed(new(Who, "music", 60));
        var log = Play(game, 1_000, t => { if (t != 30) return; set(t, false); Require(game.SetPassage(new("inn", "gate1", false, 1)), "Setup"); }); Require(Did(log, "eat") > 12 && Knocks(log, after: 120).Length == 0, $"{Did(log, "eat")} meals, at the gate at {string.Join(" ", Knocks(log))}.");
    }

    /// <summary>Home with nothing, and bushes around it, one tick away each. Food falls by 1 a tick, and one berry is 45. The bushes in empty have one too few for a meal when they start.</summary>
    private static EngineSession Bushes(int count, int keeps = 5_000, string who = Who, int[]? empty = null, int food = 60, int units = 1, string? slot = null, string name = "bushes", int far = 1)
    {
        var game = EngineSession.Connect(new(1, name, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot); game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("berry", 1_000)); game.DefineAction(new("eat", 1, "berry", units, 1, [new("food", 45)]));
        for (int i = 0; i < count; i++) game.SupplyTarget(new("b" + i, "berry", empty?.Contains(i) == true ? units - 1 : units, 1));
        game.SetupAutonomy(new([new("home", [.. Enumerable.Range(0, count).Select(i => "s" + i)], []), .. Enumerable.Range(0, count).Select(i => new Site("s" + i, ["home"], ["b" + i]))], Retention: keeps));
        if (far > 1) for (int i = 0; i < count; i++) { game.ReviseHabitat(new(2 * i + 1, "connect", "home", "s" + i, far)); game.ReviseHabitat(new(2 * i + 2, "connect", "s" + i, "home", far)); }
        game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "food", food)); game.EnrollActor(new(who, "home", 70)); return game;
    }

    /// <summary>Each bush has berries again so long after somebody has eaten there.</summary>
    private static List<LifeEvent> Seasons(EngineSession game, long until, Func<int, long> back, int units = 1, Action<long>? each = null)
    {
        var log = new List<LifeEvent>(); var again = new List<(long At, int Bush)>(); var revision = new Dictionary<int, int>();
        for (long t = game.ReadAutonomy(new()).Tick + 1; t <= until; t++)
        {
            foreach (var x in again.Where(x => x.At <= t).ToArray()) { again.Remove(x); revision[x.Bush] = revision.GetValueOrDefault(x.Bush, 1) + 1; game.SupplyTarget(new("b" + x.Bush, "berry", units, revision[x.Bush])); }
            each?.Invoke(t); var now = Play(game, t); log.AddRange(now); foreach (var e in now) if (e.Kind == "completed" && e.Step?.TargetId is ['b', ..] and { } at) { int bush = int.Parse(at[1..]); if (back(bush) is > 0 and var time) again.Add((t + time, bush)); }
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
        Require(eats.Length > 22 && eats.Zip(eats.Skip(1), (a, b) => b - a).Skip(5).All(w => w is >= 70 and < 130) && vain * 4 < eats.Length, $"{eats.Length} berries, {vain} ways in vain after the first 600 ticks.");
        Require(game.ReadAutonomy(new(Who)).Actor!.Comebacks is [{ Within: >= 69 and < 130 }], "They know about how long it takes.");
    }

    // Nothing ever grows again. They don't walk back and forth between the bushes for good.
    private static void NeverAgain()
    {
        using var game = Bushes(4); var log = Seasons(game, 4_000, _ => 0); Require(Did(log, "eat") == 4 && log.Count(e => e.Kind == "arrived" && e.Tick is > 1_000 and <= 2_000) is var early && log.Count(e => e.Kind == "arrived" && e.Tick > 3_000) is var late && late <= early && early < 100, $"Steps: {log.Count(e => e.Kind == "arrived" && e.Tick is > 1_000 and <= 2_000)} at first, {log.Count(e => e.Kind == "arrived" && e.Tick > 3_000)} later.");
    }

    // They found it empty the first time, and it's 20 ticks away. They don't turn around at the door to look again.
    private static void ALongWayToAnEmptyBush()
    {
        using var game = Bushes(1, empty: [0], far: 20, units: 2); var at = Knocks(Play(game, 400), "s0", 0); Require(at.Length > 2 && at[1] - at[0] >= 60, $"At the bush at {string.Join(" ", at)}.");
    }

    // There are always crumbs at home, and they aren't much. When there should be two berries again, as many as a meal takes, they go and get them.
    private static void BetterThanCrumbs()
    {
        using var game = Bushes(1, far: 3, units: 2); game.DefineResource(new("crumb", 1_000_000)); game.DefineAction(new("nibble", 1, "crumb", 1, 1, [new("food", 4)])); game.SupplyTarget(new("crumbs", "crumb", 900_000, 1));
        var log = Seasons(game, 2_000, _ => 60, units: 2, each: t => { if (t == 400) Require(game.ReadAutonomy(new(Who)).Actor!.Comebacks != null && game.ReviseHabitat(new(3, "attach", "home", "crumbs")), "Setup: they've seen it come back, and now there are crumbs."); });
        int eaten = log.Count(e => e.Kind == "completed" && e.Step!.ActionId == "eat" && e.Tick > 400); Require(eaten > 12 && Did(log, "nibble") > 0, $"{eaten} berries, {Did(log, "nibble")} crumbs.");
    }

    // Every other bush never has berries again. They go by the ones that do, and that doesn't fool them for long with the others.
    private static void OneOfMany()
    {
        using var game = Bushes(8); var log = Seasons(game, 2_000, b => b % 2 == 0 ? 60 : 0); // If they're hungry and nothing is due, they do look at the others. But they no longer count on them.
        int dead = log.Count(e => e.Kind == "arrived" && e.Tick > 1_000 && e.Step is { Purpose: "seek", Destination: "s1" or "s3" or "s5" or "s7" }); Require(Did(log, "eat") > 30 && dead <= 12, $"{Did(log, "eat")} berries. {dead} times they count on a bush that never has any.");
    }

    // The bushes at the ends of three long arms may all have berries again. They go all the way to one of them. If they chose again at every step, they'd take one step to this one and one back to that one.
    private static void AllTheWay()
    {
        for (int p = 0; p < 6; p++)
        {
            string who = "p" + p; int[] arms = [10, 15, 16]; string At(int arm, int i) => i == 0 ? "home" : $"a{arm}n{i:00}";
            using var game = EngineSession.Connect(new(1, "arms", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.DefineNeed(new("food", 1_000, 1)); foreach (string thing in new[] { "berry", "feast" }) game.DefineResource(new(thing, 1_000));
            game.DefineAction(new("eat", 1, "berry", 2, 1, [new("food", 250)])); game.DefineAction(new("dine", 1, "feast", 1, 1, [new("food", 1_000)])); game.SupplyTarget(new("table", "feast", 1, 1)); for (int a = 0; a < 3; a++) game.SupplyTarget(new("b" + a, "berry", 1, 1));
            game.SetupAutonomy(new([new("home", [.. arms.Select((_, a) => At(a, 1))], ["table"]), .. arms.SelectMany((far, a) => Enumerable.Range(1, far).Select(i => new Site(At(a, i), i == far ? [At(a, i - 1)] : [At(a, i - 1), At(a, i + 1)], i == far ? ["b" + a] : [])))], Retention: 5_000));
            game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "food", 600)); game.EnrollActor(new(who, "home", 70)); int revision = 1; var log = Play(game, 5_000, t => { if (t is 400 or 1_200 or 2_000) game.SupplyTarget(new("table", "feast", 1, ++revision)); });
            string[] went = [.. log.Where(e => e.Kind == "arrived").Select(e => e.SiteId)]; int most = 0, row = 0; for (int i = 2; i < went.Length; i++) { row = went[i] == went[i - 2] && went[i - 1][^1] != went[i][^1] && !arms.Select((far, a) => At(a, far)).Contains(went[i - 1]) && went[i - 1] != "home" ? row + 1 : 0; most = Math.Max(most, row); }
            Require(went.Length > 200 && most <= 2, $"{who} turns around {most} times in a row on {went.Length} ways.");
        }
    }

    // The gate was only closed for a moment once. Then it closes for good. That it was quick the first time doesn't bring them there for the rest of their lives.
    private static void OnlyQuickOnce()
    {
        using var game = Road(5_000); var set = Gate(game, "passage"); bool shut = false; long open = -1; var log = Play(game, 3_000, t =>
        {
            if (!shut && t > 100 && game.ReadAutonomy(new(Who)).Actor!.Step is { Destination: "gate1" }) { shut = true; set(t, false); open = t + 4; } else if (t == open) set(t, true); if (t == 600) { Require(game.ReadAutonomy(new(Who)).Actor!.Comebacks is [{ Within: < 12 }], "Setup: it was quick."); set(t, false); }
        });
        Require(Knocks(log, after: 1_500).Length is > 0 and < 6, $"At the gate at {string.Join(" ", Knocks(log, after: 600))}.");
    }

    // A meal takes three, and one is left. Somebody else could do something with that, or they could play with it, but they can't eat it. So it's as good as gone, and they come back for more. If there's also a snack for one, they eat that and still look for a meal.
    private static void WhatTheyCanDoWithIt()
    {
        int Meals(string also)
        {
            using var game = EngineSession.Connect(new(1, "shop", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("fun", 100, 0)); game.DefineResource(new("flour", 1_000)); game.DefineAction(new("eat", 1, "flour", 3, 1, [new("food", 50)])); game.SupplyTarget(new("bin", "flour", 4, 1));
            if (also == "tag") game.DefineAction(new("taste", 1, "flour", 1, 1, [new("food", 5)], RequiredTag: "cook")); if (also == "free time") game.DefineAction(new("play", 1, "flour", 1, 1, [new("fun", 5)]) { Discretionary = true }); if (also == "right") game.DefineAction(new("buy", 1, "flour", 1, 1, [new("fun", 5)]) { AgreementOnly = true }); if (also == "snack") game.DefineAction(new("snack", 1, "flour", 1, 1, [new("food", 5)]));
            game.SetupAutonomy(new([new("home", ["shop"], []), new("shop", ["home"], ["bin"])], Retention: 5_000)); game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, "food", 60)); game.AddNeed(new(Who, "fun", 100)); game.EnrollActor(new(Who, "home", 70)); int revision = 1;
            return Did(Play(game, 2_000, t => { if (t % 100 == 99) game.SupplyTarget(new("bin", "flour", 4, ++revision)); }), "eat");
        }
        int alone = Meals("nothing"); Require(alone > 15, $"{alone} meals."); foreach (string also in new[] { "tag", "free time", "right" }) Require(Meals(also) == alone, $"{also}: {Meals(also)} meals instead of {alone}."); Require(Meals("snack") > 12, $"{Meals("snack")} meals next to the snacks.");
    }

    // Once there was new bread on the table a tick after they'd eaten the last of it. When they stand in front of the empty table, they see that it's empty, and don't try to eat from it.
    private static void WhatTheySee()
    {
        foreach (string execution in new[] { "sim", "host" })
        {
            using var game = EngineSession.Connect(new(1, "table", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("bread", 1_000)); game.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 10)])); game.SupplyTarget(new("table", "bread", 2, 1)); bool again = false;
            game.SetupAutonomy(new([new("home", [], ["table"])], Execution: execution, Retention: 5_000)); game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, "food", 40)); game.EnrollActor(new(Who, "home", 95)); int ate = 0;
            for (long t = 1; t <= 60; t++)
            {
                int there = game.ReadAutonomy(new(Who)).Actor!.Sightings.SingleOrDefault()?.Targets[0].Available ?? 2; if (there == 0 && !again) { game.SupplyTarget(new("table", "bread", 2, 2)); there = 2; again = true; }
                void Check(IEnumerable<LifeEvent> evs)
                {
                    foreach (var e in evs)
                    {
                        Require(e.Kind != "failed", $"{execution}, tick {t}: they tried an empty table.");
                        if (e.Kind == "completed") ate++;
                    }
                }
                Check(Play(game, t));
                if (game.ReadAutonomy(new(Who)).Actor is { Step: { ActionId: "eat" } step } she)
                {
                    Require(there >= 2, $"{execution}, tick {t}: they eat from an empty table.");
                    if (she.Waiting == true && step.DueTick <= t && game.RespondAutonomy(new(Who, step.Token, true)).Kind == "completed")
                    {
                        ate++;
                        Check(game.AdvanceAutonomy(new(t, 256, game.ReadAutonomy(new()).Batch + 1)).Events);
                    }
                }
            }
            Require(ate == 2 && game.ReadAutonomy(new(Who)).Actor!.Comebacks is [{ Within: 1 }], $"{execution}: {ate} meals, {string.Join(" ", game.ReadAutonomy(new(Who)).Actor!.Comebacks ?? [])} {string.Join(" ", game.ReadAutonomy(new(Who)).Actor!.Sightings[0].Missing ?? [])}");
        }
    }

    // There's too little flour at the mill. It's only good for a cook, for somebody with a right to it, or for somebody's free time. Whoever can't use it for what they need doesn't go and see whether there's enough again.
    private static void NotForThem()
    {
        int Mill(string how)
        {
            using var game = EngineSession.Connect(new(1, "cooks", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("flour", 1_000)); game.DefineResource(new("bread", 1_000)); game.DefineAction(new("bake", 1, "flour", 2, 1, [new("food", 50)], RequiredTag: how is "cook" or "no cook" ? "cook" : null) { AgreementOnly = how == "no right" ? true : null, Discretionary = how == "free time" ? true : null }); game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 50)])); game.SupplyTarget(new("bin", "flour", 1, 1)); game.SupplyTarget(new("shelf", "bread", 1, 1));
            game.SetupAutonomy(new([new("home", ["mill", "shop"], []), new("mill", ["home"], ["bin"]), new("shop", ["home"], ["shelf"])], Retention: 5_000)); game.BindActor(new(Who, Who, "person", Tags: how == "cook" ? ["cook"] : [])); game.AddNeed(new(Who, "food", 60)); game.EnrollActor(new(Who, "home", 70)); return Knocks(Play(game, 1_500), "mill", 0).Length;
        }
        Require(Mill("cook") > 6, $"A cook is at the mill {Mill("cook")} times."); foreach (string how in new[] { "no cook", "no right", "free time" }) Require(Mill(how) <= 1, $"{how}: {Mill(how)} times at the mill.");
    }

    // They drink at the gate. Behind it an inn is 60 ticks away, and they've eaten there often. Now there's also a shop, 25 ticks from home. Just when they count on the gate being open again, without having seen it, they get hungry. They still know how long that road is, and go to the shop.
    private static void HowLongTheRoadWas()
    {
        using var game = EngineSession.Connect(new(1, "fork", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" }); foreach (var (does, need, gives) in new[] { ("eat", "food", 190), ("drink", "water", 60) }) { game.DefineNeed(new(need, 200, 1)); game.DefineResource(new(does, 1_000_000)); game.DefineAction(new(does, 1, does, 1, 1, [new(need, gives)])); }
        foreach (var (target, what) in new[] { ("a", "eat"), ("b", "eat"), ("w", "drink") }) game.SupplyTarget(new(target, what, 900_000, 1)); game.SetupAutonomy(new([new("home", ["gate"], []), new("gate", ["home", "inn"], ["w"]), new("inn", ["gate"], ["a"]), new("shop", ["home"], ["b"])], Retention: 5_000)); int map = 0;
        void Path(string a, string b, int ticks) { game.ReviseHabitat(new(++map, "connect", a, b, ticks)); game.ReviseHabitat(new(++map, "connect", b, a, ticks)); }
        Path("home", "gate", 5); Path("gate", "inn", 60); game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, "food", 130)); game.AddNeed(new(Who, "water", 150)); game.EnrollActor(new(Who, "home", 70)); int revision = 0, told = 0; string? went = null; bool asked = false;
        void Set(string need, int level) { int now = game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == need).Level; if (now != level) game.ReportNeedDelta(new("fork", $"set-{++told}", Who, need, level - now, game.ReadAutonomy(new()).Tick, "game", "a day")); }
        Play(game, 2_050); Path("home", "shop", 25);
        for (long t = 2_050; t < 5_000 && went == null; t++)
        {
            if (t % 260 is 0 or 230) game.SetPassage(new("gate", "inn", t % 260 == 0, ++revision)); var she = game.ReadAutonomy(new(Who)).Actor!; var gate = she.Sightings.SingleOrDefault(s => s.SiteId == "gate");
            // Until then they have all they need, so they stay at home.
            if (she is { Comebacks: [var back], Step: null or { Purpose: not "act" } } && gate?.Closed != null) { long since = gate.Missing?[0].Since ?? gate.Tick; asked = she is { Place: "home", Step: null } && t - since > back.Within && t - gate.Tick > (gate.Tick - since) / 2 + 1; Set("water", 190); Set("food", asked ? 100 : 190); }
            var log = Play(game, t + 1); if (asked) went = log.Find(e => e.Kind == "seek")?.Step!.Destination;
        }
        Require(went == "shop", $"They go to {went}.");
    }

    // A big market where nothing ever comes back. Here and there is one more bite than they eat, and at the far end is enough for good. They go on to what they haven't seen before they look again at the empty stalls around them.
    private static void OnToTheNextStall()
    {
        int hungry = 0; const int Stalls = 120; string At(int i) => $"q{i:000}";
        for (int p = 0; p < 8; p++)
        {
            using var game = EngineSession.Connect(new(1, "market", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); string who = "p" + p; game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("bread", 1_000_000)); game.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 40)])); for (int i = 0; i < Stalls; i++) game.SupplyTarget(new("s" + i, "bread", i == Stalls - 1 ? 900_000 : i % 20 == 5 ? 2 : 1, 1));
            game.SetupAutonomy(new([.. Enumerable.Range(0, Stalls).Select(i => new Site(At(i), [.. new[] { i - 1, i + 1, i - 10, i + 10 }.Where(o => o >= 0 && o < Stalls && (Math.Abs(o - i) == 10 || o / 10 == i / 10)).Select(At)], ["s" + i]))], Retention: 1_000_000)); game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "food", 60)); game.EnrollActor(new(who, At(0), 70));
            Play(game, 600, _ => { if (game.ReadBehavior(new(who)).Levels![0].Level == 0) hungry++; });
        }
        Require(hungry < 40, $"They've nothing left for {hungry} ticks.");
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
        game.SupplyTarget(new("b0", "berry", 1, 2)); To(500); var known = game.ReadAutonomy(new(Who)).Actor!; Require(known.Comebacks is [{ ResourceId: "berry" }], "Setup: they've seen one come back."); game.SupplyTarget(new("b1", "berry", 1, 2)); long wait = known.Comebacks![0].Within; var log = Play(game, 500 + 2 * wait + 20);
        Require(Did(log, "eat") == 1 && log.Where(e => e.Kind == "completed").All(e => e.Step!.TargetId == "b1"), $"They look at the other one within {wait} ticks or so.");
    }

    // Berries take 60 ticks and water 200. They learn both, and one says nothing about the other.
    private static void EachKindByItself()
    {
        using var game = Bushes(1, food: 60); game.DefineNeed(new("water", 100, 1)); game.DefineResource(new("water", 1_000)); game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 90)])); game.SupplyTarget(new("w", "water", 1, 1)); game.ReviseHabitat(new(1, "add", "well")); game.ReviseHabitat(new(2, "connect", "home", "well")); game.ReviseHabitat(new(3, "connect", "well", "home")); game.ReviseHabitat(new(4, "attach", "well", "w")); game.AddNeed(new(Who, "water", 60));
        int berry = 1, water = 1; long full = 0, wet = 0;
        for (long t = 1; t <= 1_500; t++)
        {
            foreach (var e in Play(game, t)) if (e.Kind == "completed") { if (e.Step!.ActionId == "eat") full = t + 60; else wet = t + 200; }
            if (t == full) game.SupplyTarget(new("b0", "berry", 1, ++berry)); if (t == wet) game.SupplyTarget(new("w", "water", 1, ++water));
        }
        var known = game.ReadAutonomy(new(Who)).Actor!.Comebacks!.ToDictionary(c => c.ResourceId!); Require(known.Count == 2 && known["berry"].Within is >= 59 and < 120 && known["water"].Within is >= 199 and < 400, string.Join(" ", known.Values.Select(c => c.ToString())));
    }

    // They keep the latest 64 kinds in mind.
    private static void ManyKinds()
    {
        using var game = EngineSession.Connect(new(1, "shed", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.DefineNeed(new("food", 100, 1)); string[] kinds = [.. Enumerable.Range(0, 70).Select(i => $"k{i:00}")];
        foreach (string kind in kinds) { game.DefineResource(new(kind, 10)); game.DefineAction(new(kind, 1, kind, 2, 1, [new("food", 1)])); game.SupplyTarget(new(kind, kind, 1, 1)); }
        game.SetupAutonomy(new([new("home", [], kinds)], Retention: 5_000)); game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, "food", 40)); game.EnrollActor(new(Who, "home", 70)); Play(game, 5); for (int i = 0; i < 70; i++) { game.SupplyTarget(new(kinds[i], kinds[i], 1, 2)); Play(game, 6 + i); }
        var known = game.ReadAutonomy(new(Who)).Actor!.Comebacks!; Require(known.Length == 64 && known.Select(c => c.ResourceId).Order(StringComparer.Ordinal).SequenceEqual(kinds[6..]), $"{known.Length}: {string.Join(" ", known.Select(c => c.ResourceId))}");
    }

    private static void OnlyACopy()
    {
        using var game = Bushes(1); Seasons(game, 100, _ => 60); Play(game, 400); string Says() => System.Text.Json.JsonSerializer.Serialize(game.ReadAutonomy(new(Who)).Actor, EngineSession.Json); string before = Says(); var mine = game.ReadAutonomy(new(Who)).Actor!;
        mine.Comebacks![0] = mine.Comebacks[0] with { Within = 1 }; var seen = mine.Sightings.Single(s => s.SiteId == "s0"); seen.Missing![0] = new(1) { TargetId = "other" }; Require(Says() == before, "Changing an answer changes nothing in the game.");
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
            if (way) Refuse(e => Known(e)["units"] = 2); else Refuse(e => Known(e)["units"] = 1_001); JsonObject Missing(JsonObject x) => Seen(x, site)["missing"]![0]!.AsObject();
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

    /// <summary>Not a test: random maps on which things run out and grow again, and gates close and open. LANDS=0-500 says which ones. To compare two versions, run it with each.</summary>
    internal static void Lands()
    {
        int[] which = [.. (Environment.GetEnvironmentVariable("LANDS") ?? "0-100").Split('-').Select(int.Parse)];
        for (int land = which[0]; land < which[1]; land++)
        {
            var dice = new Random(land); int places = dice.Next(4, 10), people = dice.Next(1, 4), keeps = dice.Next(2) == 0 ? 100 : 5_000; string At(int i) => "p" + i;
            using var game = EngineSession.Connect(new(1, "land" + land, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
            foreach (var (need, brings) in new[] { ("food", 50), ("water", 70) }) { game.DefineNeed(new(need, 100, 1)); game.DefineResource(new(need, 1_000)); game.DefineAction(new(need, 1, need, 1, dice.Next(1, 4), [new(need, brings)])); }
            var things = new List<(string Id, string Kind, int Place, int Units)>(); foreach (string kind in new[] { "food", "water" }) for (int i = dice.Next(1, 4) + (kind == "food" ? 1 : 0); i > 0; i--) things.Add(($"{kind}{i}", kind, dice.Next(places), dice.Next(1, 4)));
            foreach (var t in things) game.SupplyTarget(new(t.Id, t.Kind, t.Units, 1)); var grows = new Dictionary<string, int> { ["food"] = dice.Next(30, 200), ["water"] = dice.Next(10, 80) };
            game.SetupAutonomy(new([.. Enumerable.Range(0, places).Select(i => new Site(At(i), [], [.. things.Where(t => t.Place == i).Select(t => t.Id)]))], Retention: keeps)); int map = 0; void Way(int a, int b, int far) { game.ReviseHabitat(new(++map, "connect", At(a), At(b), far)); game.ReviseHabitat(new(++map, "connect", At(b), At(a), far)); }
            var ways = new HashSet<(int, int)>(); for (int i = 1; i < places; i++) { int to = dice.Next(i); ways.Add((to, i)); Way(to, i, dice.Next(1, 9)); } for (int i = dice.Next(3); i > 0; i--) { int a = dice.Next(places), b = dice.Next(places); if (a < b && ways.Add((a, b))) Way(a, b, dice.Next(1, 9)); }
            for (int i = 0; i < people; i++) { string who = $"{land}n{i}"; game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "food", dice.Next(40, 100))); game.AddNeed(new(who, "water", dice.Next(40, 100))); game.EnrollActor(new(who, At(dice.Next(places)), 70)); }
            var gate = ways.ElementAt(dice.Next(ways.Count)); int shut = dice.Next(3) * dice.Next(20, 90), round = shut + dice.Next(30, 200), gates = 0; bool open = true;
            var revision = things.ToDictionary(t => t.Id, _ => 1); var again = new List<(long At, string Id)>(); int[] empty = new int[people * 2]; var told = new System.Text.StringBuilder(); int meals = 0, steps = 0;
            for (long t = 1; t <= 2_500; t++)
            {
                if (shut > 0 && open == t % round < shut) { open = !open; gates++; game.SetPassage(new(At(gate.Item1), At(gate.Item2), open, gates)); game.SetPassage(new(At(gate.Item2), At(gate.Item1), open, gates)); }
                foreach (var x in again.Where(x => x.At <= t).ToArray()) { again.Remove(x); game.SupplyTarget(new(x.Id, things.Single(h => h.Id == x.Id).Kind, 1, ++revision[x.Id])); }
                foreach (var e in Play(game, t)) { if (e.Kind is "arrived" or "completed" && t is > 900 and < 1_300) told.Append($"{e.Tick}{e.ActorId[^1]}{(e.Kind == "arrived" ? $"{e.Step?.Purpose[0]}>{e.SiteId}" : e.Step?.ActionId)} "); if (e.Kind == "arrived") steps++; if (e.Kind != "completed") continue; meals++; again.Add((t + grows[e.Step!.ActionId!], e.Step.TargetId!)); }
                for (int i = 0; i < people; i++) { var levels = game.ReadBehavior(new($"{land}n{i}")).Levels!; for (int n = 0; n < 2; n++) if (levels.Single(l => l.NeedId == (n == 0 ? "food" : "water")).Level == 0) empty[i * 2 + n]++; }
            }
            if (Environment.GetEnvironmentVariable("TALK") != null) { Console.WriteLine($"grows {string.Join(" ", grows)}, ways {string.Join(" ", ways)} closed {gate}, {string.Join(" ", things)}"); Console.WriteLine(told.ToString()); }
            Console.WriteLine($"{land} keeps {keeps} gate {shut}/{round} meals {meals} steps {steps} empty {string.Join(" ", empty)}");
        }
    }
}
