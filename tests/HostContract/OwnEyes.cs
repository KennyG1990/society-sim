#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>People don't all decide alike, but they don't do anything foolish either (docs/judgment.md).</summary>
internal static class OwnEyesContract
{
    internal static void Check(string directory)
    {
        Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 2 }, ThirtyLives, ClearlyBetter, NothingLeft, HowPicky, FreeTime, InDanger, OwnMoment, AlwaysTheSame, () => Kept(directory), Refused);
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private static HostManifest World(string name, string? how) => new(1, name, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = how };

    private sealed record Life(string Place, int Far, string[] Has);
    private static readonly (string Action, string Need, int Gives)[] Ways = [("bread", "food", 60), ("stew", "food", 60), ("fish", "food", 60), ("dance", "fun", 50), ("fire", "fun", 50), ("walk", "fun", 50), ("sweep", "tidy", 50), ("mend", "tidy", 50)];
    private static readonly Life[] Village = [new("mill", 3, ["bread", "stew"]), new("inn", 4, ["bread", "stew", "fire"]), new("quay", 4, ["fish", "walk"]), new("green", 5, ["dance", "fire"]), new("yard", 3, ["sweep", "mend"]), new("far", 14, ["bread", "fish", "dance", "mend"])];
    private static readonly Life[] Hills = [new("cave", 5, ["fish", "sweep"]), new("camp", 4, ["stew", "fire"]), new("spring", 5, ["bread", "walk"]), new("rock", 6, ["mend", "dance"])];

    /// <summary>Everybody lives at home, has the same needs and knows the same.</summary>
    private static EngineSession Settle(HostManifest world, Life[] places, string[] who, string? slot = null, int start = 60, int threshold = 70)
    {
        var game = EngineSession.Connect(world, slot); int map = 0;
        foreach (string need in new[] { "food", "fun", "tidy" }) game.DefineNeed(new(need, 100, 1));
        foreach (var (a, need, gives) in Ways) { game.DefineResource(new(a, 1_000_000)); game.DefineAction(new(a, 1, a, 1, 3, [new(need, gives)])); }
        foreach (var p in places) foreach (string a in p.Has) game.SupplyTarget(new($"{a}@{p.Place}", a, 900_000, 1));
        game.SetupAutonomy(new([new("home", [.. places.Select(p => p.Place)], []), .. places.Select(p => new Site(p.Place, ["home"], [.. p.Has.Select(a => $"{a}@{p.Place}")]))], Retention: 5_000));
        foreach (var p in places) { game.ReviseHabitat(new(++map, "connect", "home", p.Place, p.Far)); game.ReviseHabitat(new(++map, "connect", p.Place, "home", p.Far)); }
        foreach (string w in who) { game.BindActor(new(w, w, "person")); foreach (string n in new[] { "food", "fun", "tidy" }) game.AddNeed(new(w, n, start)); game.EnrollActor(new(w, "home", threshold)); }
        return game;
    }

    private static List<LifeEvent> Play(EngineSession game, long until, int budget = 256, int step = 1)
    {
        var all = new List<LifeEvent>(); long batch = game.ReadAutonomy(new()).Batch, now = game.ReadAutonomy(new()).Tick;
        while (now < until) { now = Math.Min(until, now + step); bool caught; do { var r = game.AdvanceAutonomy(new(now, budget, ++batch)); all.AddRange(r.Events); caught = r.CaughtUp; } while (!caught); }
        return all;
    }

    private static string[] People(string name, int many) => [.. Enumerable.Range(0, many).Select(i => name + i)];

    // Thirty people in the same village with the same needs. If they weigh everything exactly, they all live one and the same life. With an eye of their own they don't, and nobody goes hungrier for it.
    private static void ThirtyLives()
    {
        foreach (var (places, name) in new[] { (Village, "p"), (Hills, "ann-") })
            foreach (string how in new[] { "exact", "own" })
            {
                string[] who = People(name, 30); using var game = Settle(World("village", how), places, who); long together = 0, looks = 0, hungry = 0; var log = new List<LifeEvent>();
                for (long t = 10; t <= 900; t += 10)
                {
                    log.AddRange(Play(game, t)); looks++; together += who.GroupBy(w => game.ReadAutonomy(new(w)).Actor!.Place).Max(g => g.Count()); hungry += who.Count(w => game.ReadBehavior(new(w)).Levels!.Any(l => l.NeedId == "food" && l.Level == 0));
                }
                var did = log.Where(e => e.Kind == "completed").ToArray(); int lives = did.GroupBy(e => e.ActorId).Select(g => string.Join(" ", g.Take(12).Select(e => e.Step!.TargetId))).Distinct().Count();
                long percent = 100 * together / looks / 30, alike = 100 * did.GroupBy(e => (e.Tick, e.Step!.ActionId)).Where(g => g.Count() > 1).Sum(g => g.Count()) / did.Length;
                string told = $"{how}, {places.Length} places: {lives} lives, {percent} % in one place, {alike} % at the same tick, {hungry} times hungry, {did.Length / 30} things each."; Console.WriteLine(told);
                Require(hungry == 0 && did.Length > 30 * 40 && (how == "exact" ? lives == 1 && percent == 100 && alike == 100 : lives >= 10 && percent < 75 && alike < 60), told);
            }
    }

    // Somebody at home who gets hungry and has been to every place where there's food.
    private static EngineSession Fed(string who, (string Place, int Far, int Gives)[] food, int level, bool storm = false)
    {
        var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0)); int map = 0; game.DefineNeed(new("use", 100, 0)); game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "food", 100)); game.AddNeed(new(who, "use", 90));
        foreach (var (place, _, gives) in food) { game.DefineResource(new(place, 1_000)); game.DefineAction(new("eat-" + place, 1, place, 1, 1, [new("food", gives)])); game.SupplyTarget(new(place, place, 900, 1)); game.DefineResource(new("view-" + place, 1_000)); game.DefineAction(new("look-" + place, 1, "view-" + place, 1, 1, [new("use", 1)])); game.SupplyTarget(new("view-" + place, "view-" + place, 900, 1)); }
        game.SetupAutonomy(new([new("home", [.. food.Select(f => f.Place + "-yard")], []), .. food.Select(f => new Site(f.Place + "-yard", ["home"], [f.Place, "view-" + f.Place]))], Retention: 5_000)); foreach (var (place, far, _) in food) { game.ReviseHabitat(new(++map, "connect", "home", place + "-yard", far)); game.ReviseHabitat(new(++map, "connect", place + "-yard", "home", far)); }
        // They've been everywhere and are at home again before they get hungry, so they choose between all of them.
        game.EnrollActor(new(who, "home", 80)); long now = 0;
        foreach (var (place, _, _) in food) { game.SetCommitment(new(who, "look-" + place, "guild", 1, "look-" + place, now, now + 60, 90, "view-" + place)); game.ReportDirection(new(who, "look-" + place, 1, 1, now, now + 60, place + "-yard", "view-" + place, "town", "reported")); Require(Play(game, now += 60).Any(e => e.Kind == "completed"), $"Setup: {who} looks at {place}."); }
        Require(game.ReadAutonomy(new(who)).Actor!.Place == "home", "Setup: at home again."); game.ReportNeedDelta(new("taste", "hungry", who, "food", level - 100, now, "test", "test"));
        if (storm) { foreach (string roof in (string[])["home", .. food.Select(f => f.Place + "-yard")]) game.ReviseHabitat(new(++map, "shelter", roof)); game.ReportHazard(new("storm", "global", 1, "storm", now, 1, "sky")); }
        return game;
    }

    // Taste only decides between things that are about as good. Everybody takes what's clearly better, and nobody goes twice as far for the same.
    private static void ClearlyBetter()
    {
        static string First(string who, (string Place, int Far, int Gives)[] food, int level) { using var game = Fed(who, food, level); return Play(game, game.ReadAutonomy(new()).Tick + 60).First(e => e.Kind == "completed").Step!.TargetId!; }
        var near = People("p", 40).Select(w => First(w, [("a", 4, 60), ("b", 5, 60)], 50)).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        Require(near.Count == 2 && near["a"] > near["b"] && near["b"] > 3, $"Two that are about as far: {JsonSerializer.Serialize(near)}");
        foreach (int level in new[] { 0, 50 }) foreach (string w in People("p", 40))
        {
            Require(First(w, [("a", 3, 60), ("b", 8, 60)], level) == "a", $"{w} goes much farther for the same.");
            Require(First(w, [("a", 4, 20), ("b", 4, 60)], level) == "b", $"{w} takes the small one.");
        }
    }

    // What somebody likes counts less, the more they need it. With nothing left, a slightly bigger meal is better for everybody. If they only miss a little, some of them would rather have the other one.
    private static void NothingLeft()
    {
        foreach (var (level, all) in new[] { (0, true), (60, false) })
        {
            using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0)); foreach (var (a, gives) in new[] { ("stew", 32), ("bread", 30) }) { game.DefineResource(new(a, 1_000)); game.DefineAction(new(a, 1, a, 1, 1, [new("food", gives)])); game.SupplyTarget(new(a, a, 900, 1)); }
            var took = People("p", 40).Select(w => { game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "food", level)); return game.ChooseAction(new(w, 1, 0, [new("stew"), new("bread")])).Intent!.ActionId; }).ToArray();
            Require(took.All(t => t == "stew") == all && took.Count(t => t == "stew") > 20, $"At {level}, {took.Count(t => t == "stew")} of 40 take the bigger meal.");
        }
    }

    // With half of it left, something may be worth 7.5 % less, and it may take half as long again. What helps with two things is as urgent as the more urgent one.
    private static void HowPicky()
    {
        foreach (var (level, fun, big, small, ticks, some) in new[] { (50, 80, 30, 28, 2, true), (50, 80, 30, 27, 2, true), (50, 80, 30, 26, 2, false), (80, 80, 20, 13, 2, true), (80, 80, 20, 12, 2, false), (0, 80, 30, 29, 2, false), (50, 80, 30, 30, 3, true), (50, 80, 30, 30, 4, false), (80, 0, 20, 19, 2, false) })
        {
            using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0)); game.DefineNeed(new("fun", 100, 0));
            foreach (var (a, gives, takes) in new[] { ("big", big, 2), ("small", small, ticks) }) { game.DefineResource(new(a, 1_000)); game.DefineAction(new(a, 1, a, 1, takes, [new("food", gives), new("fun", 1)])); game.SupplyTarget(new(a, a, 900, 1)); }
            int took = People("p", 60).Count(w => { game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "food", level)); game.AddNeed(new(w, "fun", fun)); return game.ChooseAction(new(w, 1, 0, [new("small"), new("big")])).Intent!.ActionId == "small"; });
            Require(some ? took is > 10 and < 50 : took == 0, $"With {level} and {fun} left, {took} of 60 take {small} in {ticks} instead of {big} in 2.");
        }
    }

    // In their free time everybody does what they like, but still nothing that's much worse or takes much longer.
    private static void FreeTime()
    {
        foreach (string how in new[] { "exact", "own" })
        {
            var did = new Dictionary<string, int>(); (string Does, int Gives, int Takes)[] ideas = [("carve", 40, 2), ("hum", 20, 2), ("knit", 40, 2), ("nap", 40, 4), ("sing", 40, 3)];
            foreach (string w in People("p", 60))
            {
                using var game = EngineSession.Connect(World("taste", how)); game.DefineNeed(new("fun", 100, 0, 8));
                foreach (var (does, gives, takes) in ideas) { game.DefineResource(new(does, 1_000)); game.DefineAction(new(does, 1, does, 1, takes, [new("fun", gives)]) { Discretionary = true }); game.SupplyTarget(new(does, does, 900, 1)); }
                game.SetupAutonomy(new([new("home", [], [.. ideas.Select(i => i.Does)])])); game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "fun", 60)); game.EnrollActor(new(w, "home", 40)); game.SetDiscretionaryPolicy(new(w, 1, new(true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 10)));
                string first = Play(game, 8).First(e => e.Kind == "completed").Step!.TargetId!; did[first] = did.GetValueOrDefault(first) + 1;
            }
            string told = $"{how}: {JsonSerializer.Serialize(did)}";
            Require(did.Values.Sum() == 60 && (how == "exact" ? did.Count == 1 : did.Count == 3 && !did.ContainsKey("hum") && !did.ContainsKey("nap") && did.Values.Min() > 8), told);
        }
    }

    // Whoever is in danger takes the best. A danger that's somewhere else changes nothing, and nobody takes the more dangerous way because they like what's there.
    private static void InDanger()
    {
        foreach (var (at, stew, some) in new[] { ("nowhere", "home", true), ("far", "home", true), ("home", "home", false) })
        {
            int took = 0; foreach (string w in People("p", 40))
            {
                using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0)); foreach (var (a, gives) in new[] { ("bread", 30), ("stew", 29) }) { game.DefineResource(new(a, 1_000)); game.DefineAction(new(a, 1, a, 1, 1, [new("food", gives)])); game.SupplyTarget(new(a, a, 900, 1)); }
                game.SetupAutonomy(new([new("home", [], stew == "home" ? ["bread", "stew"] : ["bread"]), new("far", [], [])])); game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "food", 50)); game.EnrollActor(new(w, "home", 80));
                if (at is "far" or "home") game.ReportHazard(new("fire", "site", 5, "fire", 0, 1, "sky", [at]));
                if (Play(game, 9).First(e => e.Kind == "completed").Step!.TargetId == "stew") took++;
            }
            Require(some ? took is > 8 and < 32 : took == 0, $"Danger {at}: {took} of 40 take the stew.");
        }
        foreach (bool storm in new[] { false, true })
        {
            int far = 0; foreach (string w in People("p", 40)) { using var game = Fed(w, [("a", 4, 60), ("b", 5, 60)], 50, storm); far += Play(game, game.ReadAutonomy(new()).Tick + 60).First(e => e.Kind == "completed").Step!.TargetId == "b" ? 1 : 0; }
            Require(storm ? far == 0 : far > 3, $"{(storm ? "In a storm" : "On a calm day")}, {far} of 40 take the longer way.");
        }
    }

    // Everybody gets up at a moment of their own, but never far from what the game says. At 100 it's always.
    private static void OwnMoment()
    {
        foreach (var (threshold, low, high) in new[] { (70, 62, 78), (5, 1, 13), (100, 99, 100) })
        {
            using var game = Settle(World("village", "own"), Village, People("p", 40), start: 100, threshold: threshold); var left = Play(game, 100).Where(e => e.Kind == "explore").GroupBy(e => e.ActorId).Select(g => 100 - (int)g.First().Tick).ToArray();
            Require(left.Length == 40 && left.Min() >= low - 1 && left.Max() <= high && (threshold == 100 || left.Distinct().Count() > 4), $"At {threshold} they leave between {left.Min()} and {left.Max()}, {left.Distinct().Count()} different moments.");
        }
    }

    // It's no chance: the same world gives the same lives, in steps of any size and with little time to think, and another world has other people in it.
    private static void AlwaysTheSame()
    {
        string Lives(string world, int budget, int step) { using var game = Settle(World(world, null), Village, People("p", 12)); return string.Join(" ", Play(game, 300, budget, step).Where(e => e.Kind == "completed").Select(e => $"{e.Tick}:{e.ActorId}:{e.Step!.TargetId}")); }
        string once = Lives("village", 256, 1); foreach (var (budget, step) in new[] { (256, 1), (1, 1), (7, 50), (256, 300) }) Require(Lives("village", budget, step) == once, $"Budget {budget} and steps of {step} give other lives.");
        Require(Lives("valley", 256, 1) != once, "Another world has the same people.");
    }

    // New worlds begin with it, and it's in the save. A save from before goes on as it was until a game switches it on, and one that says exact stays exact.
    private static void Kept(string directory)
    {
        string slot = Path.Combine(directory, "last.sim"); string[] who = People("p", 8);
        string Rest(string from, string? how, string copy) { File.Copy(from, copy, true); using var game = EngineSession.Connect(World("village", how), copy); string rest = Lived(Play(game, 400)); game.Save(); return rest; }
        static string Lived(List<LifeEvent> log) => string.Join(" ", log.Where(e => e.Kind == "completed").Select(e => $"{e.Tick}:{e.ActorId}:{e.Step!.TargetId}")); static int? Says(string save) => (int?)SaveEdits.Read(save)["behavior"]!["judgment"];
        foreach (string? how in new[] { null, "own", "exact" })
        {
            string save = Path.Combine(directory, $"{how ?? "new"}.sim"), copy = Path.Combine(directory, "copy.sim"); using (var game = Settle(World("village", how), Village, who, save)) { Play(game, 200); game.Save(); }
            Require(Says(save) == (how == "exact" ? null : 1), $"{how}: the save says {Says(save)}."); string rest = Rest(save, null, copy); Require(Says(copy) == Says(save), $"{how}: it's {Says(copy)} after opening it again.");
            using (var whole = Settle(World("village", how), Village, who)) { Play(whole, 200); Require(Lived(Play(whole, 400)) == rest, $"{how}: saving changes how they go on."); using var fork = whole.Fork(); Require(Lived(Play(fork, 600)) == Lived(Play(whole, 600)), $"{how}: a try-out goes on in another way."); }
            string other = how == "exact" ? "own" : "exact"; Require(Rest(save, other, copy) != rest && Says(copy) == (other == "own" ? 1 : null), $"{how}: switching to {other} changes nothing."); File.Copy(save, slot, true);
        }
        SaveEdits.Refuse(World("village", null), slot, "judgment", x => x["behavior"]!["judgment"] = 2);
    }

    private static void Refused()
    {
        try { using var game = EngineSession.Connect(World("village", "wise")); } catch (ArgumentException e) when (e.Message.Contains("unsupportedJudgment")) { return; }
        throw new Exception("There's no such judgment.");
    }
}
